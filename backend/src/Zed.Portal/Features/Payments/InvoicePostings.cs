using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Finance;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Portal.Features.Documents;

namespace Zed.Portal.Features.Payments;

/// <summary>
/// 2026-12-29 (the user, rule 8: "if it is on, invoice number will be shared with the finance system, and if it is off, no need to
/// send"): which paid fees with an invoice number are not yet in the finance system (QCI ERP), for the three modules.
/// <list type="bullet">
/// <item>A payment is posted right after it is recorded (<see cref="IErpFinanceService"/>, in the background). One that was never
/// posted (the portal restarted, the ERP account was missing, or it was recorded by hand on the Consultancy or Surveillance portal,
/// which have no ERP account) is posted by <see cref="InvoicePostingSweepService"/>.</item>
/// <item>One the finance system refused is not repeated on its own, as it may have been received: the Admin sees it with the reason
/// and sends it again (Payment Gateway and Invoices).</item>
/// <item>A payment made while invoices were off has no invoice number and is never sent, also after switching on.</item>
/// </list>
/// Payments are read from each module's database, the answers from main's ApiFinanceUnitDetailsResponse.
/// </summary>
public sealed class InvoicePostings(
    IServiceProvider services, ISqlExecutor db, IPortalSettings settings, IOptions<ErpOptions> erp, IErpFinanceService finance, ILogger<InvoicePostings> log)
{
    /// <summary>When invoices were last switched on: only payments since then are sent without the Admin asking.</summary>
    public const string OnSinceKey = "Invoices.OnSince";
    /// <summary>When invoices were first switched on: older numbers (the old portal's) are never listed.</summary>
    public const string FirstOnKey = "Invoices.FirstOn";

    /// <summary>The posting after the payment itself is given this long before the sweep looks at it.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);
    internal const int MaxPerRun = 50;
    private const string Created = "Created";

    private sealed record Module(string Name, PortalSystem System, bool Milestones);

    private static readonly Module[] Modules =
    [
        new("ZED", PortalSystem.Main, false),
        new("CONSULTANCY", PortalSystem.Consultancy, true),
        new("SURVEILLANCE", PortalSystem.Surveillance, false),
    ];

    public sealed record PaymentRow(int Id, string ZedId, string? UnitName, string Certification, int? Milestone, string InvoiceNo, DateTime CreatedDate, string? Udyam);

    public sealed record ResponseRow(string ZedId, string Certification, string ModuleName, int? MileStoneNo, string? ApiType, string? StatusCode,
        string? SuccessResponse, string? ErrorResponse, DateTime CreatedDate);

    /// <param name="Module">ZED, CONSULTANCY or SURVEILLANCE.</param>
    /// <param name="InvoiceTried">The invoice was posted at least once for this payment (<paramref name="ReceiptTried"/>: the receipt).</param>
    /// <param name="Problem">The finance system's last answer when it refused; null while the payment only waits.</param>
    public sealed record Unsent(string Module, int PaymentId, string ZedId, string? UnitName, string Certification, int? Milestone, string InvoiceNo,
        DateTime PaidOn, bool InvoiceSent, bool ReceiptSent, bool InvoiceTried, bool ReceiptTried, string? Problem);

    /// <summary>
    /// Paid fees with an invoice number, the newest per unit and level (and milestone): the finance procedures always read that one.
    /// Zero amounts and milestones paid with milestone 1 have no payment to post. {0}: the milestone, {1}: the transaction's.
    /// </summary>
    internal const string PaymentsSql = """
        SELECT x.Id, x.ZedId, x.UnitName, x.Certification, x.Milestone, x.InvoiceNo, x.CreatedDate, x.Udyam FROM (
            SELECT P.Id, P.ZedId, COALESCE(NULLIF(LTRIM(RTRIM(M.PUnitName)), ''), M.EnterpriseName) AS UnitName, P.Certification, {0} AS Milestone,
                P.TadaInvoiceNo AS InvoiceNo, P.CreatedDate, P.PaymentType,
                (SELECT TOP (1) B.UdyogAadharNo FROM dbo.MsmeBasicInformation B WHERE B.ZedId = P.ZedId ORDER BY B.UdyogAadharNo) AS Udyam,
                ROW_NUMBER() OVER (PARTITION BY P.ZedId, P.Certification, {0} ORDER BY P.Id DESC) AS Newest
            FROM dbo.MsmePaymentInfo P INNER JOIN dbo.Msme M ON M.ZedId = P.ZedId
            WHERE P.CreatedDate >= @Since) x
        WHERE x.Newest = 1 AND NULLIF(LTRIM(RTRIM(x.InvoiceNo)), '') IS NOT NULL
            AND ISNULL(x.PaymentType, '') NOT IN ('ZeroAmount', 'PaidAtMilestone1')
            AND EXISTS (SELECT 1 FROM dbo.PaymentGateWayTransactions T
                WHERE T.ZedId = x.ZedId AND T.Certification = x.Certification AND T.PaymentStatus = 'SUCCESS'{1})
        ORDER BY x.CreatedDate, x.Id;
        """;

    internal const string ResponsesSql =
        "SELECT ZedId, Certification, ModuleName, MileStoneNo, ApiType, StatusCode, LEFT(SuccessResponse, 2000) AS SuccessResponse, " +
        "LEFT(ErrorResponse, 500) AS ErrorResponse, CreatedDate FROM dbo.ApiFinanceUnitDetailsResponse " +
        "WHERE CreatedDate >= @Since AND ApiType IN ('InvoiceData', 'ReceiptData') AND ZedId IS NOT NULL AND Certification IS NOT NULL AND ModuleName IS NOT NULL ORDER BY Id;";

    internal static string SqlOf(bool milestones) => string.Format(CultureInfo.InvariantCulture, PaymentsSql,
        milestones ? "P.MileStoneNum" : "CAST(NULL AS int)", milestones ? " AND T.MileStoneNumber = x.Milestone" : "");

    /// <summary>The payments with an invoice number whose invoice or receipt the finance system has not accepted, since <paramref name="since"/>.</summary>
    public async Task<IReadOnlyList<Unsent>> ListAsync(DateTime since, CancellationToken ct)
    {
        var excluded = await InvoiceSetup.LoadAsync(settings, ct);
        var responses = (await db.QuerySqlAsync<ResponseRow>(ResponsesSql, new { Since = since }, ct))
            .ToLookup(r => Key(r.ModuleName, r.ZedId, r.Certification, Same(r.ModuleName, "CONSULTANCY") ? r.MileStoneNo : null), StringComparer.OrdinalIgnoreCase);
        var list = new List<Unsent>();
        foreach (var module in Modules)
        {
            if (SystemDatabases.Open(services, module.System) is not { } source)
            {
                log.LogWarning("The payments of {Module} are not checked for the finance system: its database is not configured", module.Name);
                continue;
            }
            foreach (var p in await source.QuerySqlAsync<PaymentRow>(SqlOf(module.Milestones), new { Since = since }, ct))
            {
                if (InvoiceSetup.IsExcluded(excluded, p.Udyam)) continue;   // a test unit is never posted
                var answers = responses[Key(module.Name, p.ZedId, p.Certification, p.Milestone)].Where(r => r.CreatedDate >= p.CreatedDate).ToList();
                var invoice = answers.Where(r => r.ApiType == "InvoiceData").ToList();
                var receipt = answers.Where(r => r.ApiType == "ReceiptData").ToList();
                bool invoiceSent = invoice.Exists(r => r.StatusCode == Created), receiptSent = receipt.Exists(r => r.StatusCode == Created);
                if (invoiceSent && receiptSent) continue;
                var refused = invoiceSent ? receipt.LastOrDefault() : invoice.LastOrDefault() ?? receipt.LastOrDefault(r => r.StatusCode != Created);
                list.Add(new Unsent(module.Name, p.Id, p.ZedId, p.UnitName, p.Certification, p.Milestone, p.InvoiceNo.Trim(), p.CreatedDate,
                    invoiceSent, receiptSent, invoice.Count > 0, receipt.Count > 0, refused is null ? null : ProblemOf(refused)));
            }
        }
        return list.OrderByDescending(x => x.PaidOn).ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Key(string module, string zedId, string level, int? milestone) =>
        string.Join('|', module.Trim(), zedId.Trim(), level.Trim(), milestone?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>The refusal in words: the status, and the finance system's own message when it sent one.</summary>
    internal static string ProblemOf(ResponseRow r)
    {
        string? message = null;
        try
        {
            using var body = JsonDocument.Parse(string.IsNullOrWhiteSpace(r.SuccessResponse) ? "null" : r.SuccessResponse);
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m))
                message = m.GetString();
        }
        catch (JsonException) { /* not the finance system's error format */ }
        message ??= r.ErrorResponse;
        var text = string.IsNullOrWhiteSpace(message) ? r.StatusCode ?? "No answer" : r.StatusCode is null ? message : $"{r.StatusCode}: {message}";
        return text.Length <= 300 ? text : text[..300] + "…";
    }

    /// <summary>
    /// Posts the payments that were never posted, since invoices were last switched on. Nothing while they are off or the ERP
    /// account is not complete (the payments wait; the Admin page says so). Returns how many payments were posted.
    /// </summary>
    public async Task<int> SendWaitingAsync(DateTime now, CancellationToken ct)
    {
        if (!await InvoiceSettings.IsEnabledAsync(settings, ct)) return 0;
        if (await SinceAsync(settings, OnSinceKey, ct) is not { } since)
        {
            // Switched on before this was recorded: payments count from now, never the older ones.
            await MarkOnAsync(settings, now, "System", ct);
            return 0;
        }
        if (!ErpSettings.Ready((await ErpSettings.ResolveAsync(erp.Value, settings, ct)).Options))
        {
            log.LogWarning("Invoices are on but the QCI ERP account is not complete: payments wait for it");
            return 0;
        }
        var waiting = (await ListAsync(since, ct)).Where(x => (!x.InvoiceTried || !x.ReceiptTried) && x.PaidOn <= now - Settle)
            .OrderBy(x => x.PaidOn).Take(MaxPerRun).ToList();
        foreach (var x in waiting) await PostAsync(x, onlyUntried: true, ct);
        if (waiting.Count > 0) log.LogWarning("{Count} payments that had not reached the finance system were posted", waiting.Count);
        return waiting.Count;
    }

    /// <summary>The Admin's "Send again": the documents not accepted yet. Null when the payment is not (or no longer) in the list.</summary>
    public async Task<Unsent?> SendAgainAsync(string module, int paymentId, CancellationToken ct)
    {
        var since = await SinceAsync(settings, FirstOnKey, ct);
        if (since is null) return null;
        async Task<Unsent?> Find() => (await ListAsync(since.Value, ct)).FirstOrDefault(x => Same(x.Module, module) && x.PaymentId == paymentId);
        if (await Find() is not { } item) return null;
        await PostAsync(item, onlyUntried: false, ct);
        return await Find() ?? item with { InvoiceSent = true, ReceiptSent = true, Problem = null };
    }

    /// <summary>One payment at a time across servers: the procedures give no data once a document was accepted, so nothing is posted twice.</summary>
    private async Task PostAsync(Unsent x, bool onlyUntried, CancellationToken ct)
    {
        await using var held = await db.LockAsync($"ErpPosting:{x.Module}:{x.ZedId}:{x.Certification}:{x.Milestone}", ct);
        var milestone = x.Milestone?.ToString(CultureInfo.InvariantCulture);
        ErpPush Push(ErpDocument document) => new(x.ZedId, x.Certification, document, x.Module, milestone);
        // The certification payment also makes the customer (its procedure gives none that the finance system already has).
        if (x.Module == "ZED" && !x.InvoiceSent) await finance.PushAsync(Push(ErpDocument.Customer), ct);
        if (!x.InvoiceSent && !(onlyUntried && x.InvoiceTried)) await finance.PushAsync(Push(ErpDocument.Invoice), ct);
        if (!x.ReceiptSent && !(onlyUntried && x.ReceiptTried)) await finance.PushAsync(Push(ErpDocument.Receipt), ct);
    }

    public static async Task<DateTime?> SinceAsync(IPortalSettings settings, string key, CancellationToken ct) =>
        DateTime.TryParseExact(await settings.GetAsync(key, ct), "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Records that invoices are on from now (and the first time, for good).</summary>
    public static async Task MarkOnAsync(IPortalSettings settings, DateTime now, string userId, CancellationToken ct)
    {
        var text = now.ToString("s", CultureInfo.InvariantCulture);
        await settings.SetAsync(OnSinceKey, text, userId, ct);
        if (await SinceAsync(settings, FirstOnKey, ct) is null) await settings.SetAsync(FirstOnKey, text, userId, ct);
    }
}

/// <summary>
/// <see cref="InvoicePostings.SendWaitingAsync"/> every 10 minutes on the main portal (Erp:SweepMinutes; 0 = off). Does nothing
/// while the Admin's Invoices switch is off.
/// </summary>
public sealed class InvoicePostingSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<InvoicePostingSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("Erp:SweepMinutes", 10);
        if (minutes <= 0) return;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Invoice posting", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<InvoicePostings>().SendWaitingAsync(DateTime.Now, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Invoice posting check failed");
                }
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
