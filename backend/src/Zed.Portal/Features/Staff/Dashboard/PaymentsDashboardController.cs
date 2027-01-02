using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Finance;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// Payment lists of the staff dashboard. Port of DashboardController.FailedTransactions / GetFailedTransactions
/// (SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS) with its "Update payment status" pop-up
/// (SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO, then the ERP postings), and of
/// PaymentReceived / GetPaymentTransactions (since the 2026-12-10 redesign read from MsmePaymentInfo, see PaymentsReceivedList).
/// The pages page and search in the browser, as before; only the shown columns are sent.
/// <para>
/// Also served by Consultancy and Surveillance; the MasterAdmin opens the failed transactions on all three portals (legacy
/// filter "|SuperAdmin|MasterAdmin|"; main since 2027-01-02, rule 93). Consultancy adds the milestone column, and a manual update is NOT posted to the ERP:
/// the old Consultancy and Surveillance portals did not post either, and main's ERP module reads its invoice and receipt
/// data with procedures that exist only in ZEDCS_V2_LIVE (SP_API_FINANCE_CONSULTANCY_* / _SURVEILLANCE_*). The update is
/// logged so the finance team can post it from main.
/// </para>
/// </summary>
[Route("api/staff/dashboard")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed partial class PaymentsDashboardController(ISqlExecutor db, PortalHost host, IBackgroundWork background, ILogger<PaymentsDashboardController> log)
    : StaffApiController
{
    /// <summary>Columns of Views/Dashboard/FailedTransactions.cshtml, including its pop-up (GSTIN, PAN, TAN of the payer).</summary>
    public static readonly string[] FailedColumns =
    [
        "RowNumber", "ZedId", "Certification", "TransactionDate", "PUnitName", "TransactionId", "EnterpriseTypee", "Gender",
        "SocialCategoryName", "IsCouponUsed", "UseCoupon", "AllowManualUpdate", "PStateName", "PDistrictName", "FinalAmountPaid",
        "Tds", "SubsidyPercentage", "GstinNumber", "TanNumber", "Gstin", "PanNo", "TanNo", GstStateCode,
    ];

    /// <summary>PG Type drop-down of the pop-up (value stored in PaymentGatewayTransactions.PgType).</summary>
    public static readonly string[] PgTypes = ["Unified Payments", "Debit Card", "Credit Card", "Net Banking"];

    /// <summary>Consultancy: milestone of the payment (SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS / _TRANSACTIONS of ZED_CONSULTANT).</summary>
    public const string ConsultancyFailedMilestone = "MileStoneNumber";

    /// <summary>
    /// The Dashboard Admin and the Master Admin. 2027-01-02 (old-versus-new rule 93, the user: "You can add now in master admin both
    /// surveillance handholding and main system also"): on main too, for its own units (<see cref="ScopeFilter"/>).
    /// </summary>
    private bool MayUseFailedTransactions => IsRole(UserRole.SuperAdmin) || IsRole(UserRole.MasterAdmin);

    /// <param name="milestone">2026-12-10 (the user: "milestone-wise filters"): Consultancy, the payments of one handholding milestone (1-3).</param>
    [HttpGet("failed-transactions")]
    [StaffRoles(UserRole.SuperAdmin, UserRole.MasterAdmin)]
    public async Task<ActionResult<List<Dictionary<string, object?>>>> FailedTransactions(
        string? state, string? certification, string? size, string? gender, CancellationToken ct, int? milestone = null)
    {
        if (!MayUseFailedTransactions) return Forbid();
        if (Filters(state, certification, size, gender) is not { } f || !Assessment.AssessmentInput.Milestone(milestone))
            return this.Problem400("Invalid filter.");
        var consultancy = host.System == PortalSystem.Consultancy;
        var rows = await ScopeFilter.ApplyAsync(HttpContext, await LoadFailed(f, ct), ct);
        await AddTaxAsync(rows, ct);
        if (consultancy && milestone is not null)
            rows = rows.Where(r => Assessment.AssessmentInput.InMilestone(r, ConsultancyFailedMilestone, milestone)).ToList();
        return DashboardFilters.Pick(rows, consultancy ? [.. FailedColumns, ConsultancyFailedMilestone] : FailedColumns);
    }

    /// <summary>
    /// 2026-12-10 (approved redesign): one page of the portal's payments received with the totals of every matching payment
    /// (<see cref="PaymentsReceivedList"/>). Filters: the office state, level, size, gender, the period it was recorded in (paidFrom /
    /// paidTo, yyyy-MM-dd, both days kept), the payment mode, the joining reward (main), the milestone (Consultancy) and the search
    /// box (the unit's e-mail too for the logins of <see cref="Search.UnitEmailSearch.Roles"/>).
    /// </summary>
    [HttpGet("payments-received")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<PaymentsReceivedList.Page>> PaymentsReceived(
        string? state, string? certification, string? size, string? gender, string? paidFrom, string? paidTo, CancellationToken ct,
        int? milestone = null, string? mode = null, string? reward = null, string? search = null, int page = 1, int pageSize = 25)
    {
        if (pageSize is < 1 or > PaymentsReceivedList.MaxPageSize || page < 1) return this.Problem400("Invalid page.");
        var result = await ReceivedAsync(state, certification, size, gender, paidFrom, paidTo, milestone, mode, reward, search, ct);
        if (result.Error is { } error) return error;
        var rows = result.Rows!;
        var shown = rows.Skip((page - 1) * pageSize).Take(pageSize).Select(PaymentsReceivedList.ToList).ToList();
        return new PaymentsReceivedList.Page(rows.Count, page, pageSize,
            PaymentsReceivedList.Totals(rows, host.System == PortalSystem.Consultancy), shown);
    }

    /// <summary>Export Excel: every matching payment (the page's filters), at most <see cref="PaymentsReceivedList.MaxExport"/>.</summary>
    [HttpGet("payments-received/export")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<List<PaymentsReceivedList.ListRow>>> PaymentsReceivedExport(
        string? state, string? certification, string? size, string? gender, string? paidFrom, string? paidTo, CancellationToken ct,
        int? milestone = null, string? mode = null, string? reward = null, string? search = null)
    {
        var result = await ReceivedAsync(state, certification, size, gender, paidFrom, paidTo, milestone, mode, reward, search, ct);
        if (result.Error is { } error) return error;
        if (result.Rows!.Count > PaymentsReceivedList.MaxExport)
            return this.Problem400("More than 50,000 payments match. Choose a shorter period to export them.");
        return result.Rows.Select(PaymentsReceivedList.ToList).ToList();
    }

    /// <summary>The side panel: one payment's breakdown, order, the unit's contacts (in full) and its receipt and tax invoice.</summary>
    [HttpGet("payments-received/{id:int}")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<PaymentsReceivedList.Details>> PaymentReceived(int id, CancellationToken ct)
    {
        if (await OnePaymentAsync(id, ct) is not { } r) return NotFound();
        var files = await PaymentFilesAsync(r, ct);
        return new PaymentsReceivedList.Details(PaymentsReceivedList.ToList(r), PaymentsReceivedList.Breakdown(r), r.OrderId, r.BankRefNumber,
            r.PgType, r.UtrNumber, r.ApproverReferenceNo, r.ApprovedOn, r.Email, r.MobileNo,
            files.Receipt is null ? null : $"/api/staff/dashboard/payments-received/{id}/receipt",
            files.Invoice is null ? null : $"/api/staff/dashboard/payments-received/{id}/invoice", files.InvoiceNo);
    }

    [HttpGet("payments-received/{id:int}/receipt")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<IActionResult> PaymentReceipt(int id, CancellationToken ct)
    {
        if (await OnePaymentAsync(id, ct) is not { } r || (await PaymentFilesAsync(r, ct)).Receipt is not { } file) return NotFound();
        return Inline(file);
    }

    [HttpGet("payments-received/{id:int}/invoice")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<IActionResult> PaymentInvoice(int id, CancellationToken ct)
    {
        if (await OnePaymentAsync(id, ct) is not { } r || (await PaymentFilesAsync(r, ct)).Invoice is not { } file) return NotFound();
        return Inline(file);
    }

    private IActionResult Inline(string file)
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline")
            { FileNameStar = Path.GetFileName(file) }.ToString();
        var type = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "application/octet-stream",
        };
        return PhysicalFile(file, type, enableRangeProcessing: true);
    }

    private sealed record Received(List<PaymentsReceivedList.Row>? Rows, ActionResult? Error);

    private async Task<Received> ReceivedAsync(string? state, string? certification, string? size, string? gender, string? paidFrom,
        string? paidTo, int? milestone, string? mode, string? reward, string? search, CancellationToken ct)
    {
        if (Filters(state, certification, size, gender) is not { } f || !Assessment.AssessmentInput.Milestone(milestone))
            return new(null, this.Problem400("Invalid filter."));
        // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the design's "Paid between" filter (yyyy-MM-dd, both ends kept).
        if (!PaidDate(paidFrom, out var from) || !PaidDate(paidTo, out var to) || (from is { } a && to is { } b && a > b))
            return new(null, this.Problem400("Invalid payment dates."));
        var modeKey = mode?.Trim().ToLowerInvariant() ?? "";
        if (modeKey.Length > 0 && !PaymentsReceivedList.Modes.Contains(modeKey)) return new(null, this.Problem400("Invalid filter."));
        var rewardKey = reward?.Trim().ToLowerInvariant() ?? "";
        if (rewardKey is not ("" or "yes" or "no")) return new(null, this.Problem400("Invalid filter."));
        var text = search?.Trim() ?? "";
        if (text.Length > Search.UnitEmailSearch.MaxLength) return new(null, this.Problem400("Search text must be at most 100 characters."));

        var consultancy = host.System == PortalSystem.Consultancy;
        // Consultancy: the level filter is applied after the level is read from the milestone row (MapHandholdingAsync).
        var rows = (await db.QuerySqlAsync<PaymentsReceivedList.Row>(PaymentsReceivedList.Sql(host.System), new
        {
            Id = (int?)null,
            From = from?.ToDateTime(TimeOnly.MinValue),
            To = to?.AddDays(1).ToDateTime(TimeOnly.MinValue),
            State = f.State is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : (int?)null,
            Level = consultancy ? null : f.Certification,
            f.Size,
            f.Gender,
        }, ct)).ToList();
        rows = await ScopeFilter.ApplyAsync(HttpContext, rows, r => r.ZedId, r => r.Certification, ct);
        if (consultancy)
        {
            rows = await MapHandholdingAsync(rows, ct);
            if (f.Certification is { } level)
                rows = rows.Where(r => string.Equals(r.Certification, level, StringComparison.OrdinalIgnoreCase)).ToList();
            // 2026-12-10 (the user: "milestone-wise filters"): the milestone as mapped above.
            if (milestone is not null) rows = rows.Where(r => r.Milestone == milestone).ToList();
        }
        if (modeKey.Length > 0) rows = rows.Where(r => PaymentsReceivedList.InMode(r, modeKey)).ToList();
        if (rewardKey.Length > 0) rows = rows.Where(r => r.Reward == (rewardKey == "yes")).ToList();
        if (text.Length > 0)
        {
            IReadOnlySet<string>? emails = null;
            if (text.Length >= Search.UnitEmailSearch.MinLength && Search.UnitEmailSearch.Allowed(CurrentUser))
                emails = await Search.UnitEmailSearch.ZedIdsAsync(db, text, ct);
            rows = rows.Where(r => PaymentsReceivedList.Matches(r, text, emails)).ToList();
        }
        return new(await MarkUnverifiedAsync(rows, ct), null);
    }

    /// <summary>One payment of the portal, inside the login's scope (Consultancy: its level and milestone mapped); null when not found.</summary>
    private async Task<PaymentsReceivedList.Row?> OnePaymentAsync(int id, CancellationToken ct)
    {
        var rows = (await db.QuerySqlAsync<PaymentsReceivedList.Row>(PaymentsReceivedList.Sql(host.System), new
        {
            Id = (int?)id, From = (DateTime?)null, To = (DateTime?)null, State = (int?)null, Level = (string?)null, Size = (string?)null,
            Gender = (string?)null,
        }, ct)).ToList();
        rows = await ScopeFilter.ApplyAsync(HttpContext, rows, r => r.ZedId, r => r.Certification, ct);
        if (host.System == PortalSystem.Consultancy) rows = await MapHandholdingAsync(rows, ct);
        return (await MarkUnverifiedAsync(rows, ct)).FirstOrDefault();
    }

    private async Task<List<PaymentsReceivedList.Row>> MarkUnverifiedAsync(List<PaymentsReceivedList.Row> rows, CancellationToken ct) =>
        rows.Exists(r => r.GstinNumber is { Length: > 0 })
            ? PaymentsReceivedList.MarkUnverified(rows,
                await Payments.UncheckedGstins.LoadAsync(Documents.SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Main), log, ct))
            : rows;

    private sealed record PaymentFiles(string? Receipt, string? Invoice, string? InvoiceNo);

    /// <summary>
    /// The receipt written when the payment was recorded (PDFs/SA/{ZedId}/…, as the unit's payment page finds it) and the ERP's tax
    /// invoice (My Documents' invoice with the payment's TadaInvoiceNo, of this portal's module, level and milestone); null when missing.
    /// </summary>
    private async Task<PaymentFiles> PaymentFilesAsync(PaymentsReceivedList.Row r, CancellationToken ct)
    {
        var zedId = r.ZedId ?? "";
        var level = r.Certification ?? "";
        string? receipt = null, invoice = null, invoiceNo = null;
        var services = HttpContext.RequestServices;
        try
        {
            receipt = host.System switch
            {
                PortalSystem.Consultancy => Payments.Consultancy.ConsultancyPaymentCompletion.Create(services).ReceiptPath(zedId,
                    Payments.Consultancy.ConsultancyPaymentCompletion.ReceiptFileName(level, r.Milestone?.ToString(CultureInfo.InvariantCulture))),
                PortalSystem.Surveillance => await SurveillanceReceiptAsync(services.GetRequiredService<Payments.SurveillancePaymentCompletion>(), zedId, level, ct),
                _ => await MainReceiptAsync(services.GetRequiredService<Payments.PaymentCompletion>(), zedId, level, ct),
            };
            if (receipt is not null && !System.IO.File.Exists(receipt)) receipt = null;

            invoiceNo = await InvoiceNoAsync(r.Id, ct);
            if (invoiceNo is { Length: > 0 })
            {
                var module = host.System switch
                {
                    PortalSystem.Consultancy => Payments.Consultancy.ConsultancyConfirmationController.InvoiceModule,
                    PortalSystem.Surveillance => Payments.SurveillancePaymentCompletion.ModuleName,
                    _ => "ZED",
                };
                var root = Msme.MsmeFilePaths.Root(services.GetRequiredService<IWebHostEnvironment>(),
                    services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PortalOptions>>().Value);
                var docs = await Msme.MsmeMyDocuments.LoadAsync(db, zedId, ct);
                foreach (var row in docs[3])
                {
                    if (!string.Equals(row.Text("TadaInvoiceNo").Trim(), invoiceNo, StringComparison.OrdinalIgnoreCase)) continue;
                    if (row.Text("ModuleName") is { Length: > 0 } m && !string.Equals(m.Trim(), module, StringComparison.OrdinalIgnoreCase)) continue;
                    if (row.Text("Certification") is { Length: > 0 } c && !string.Equals(c.Trim(), level, StringComparison.OrdinalIgnoreCase)) continue;
                    if (row.Text("MileStoneNo") is { Length: > 0 } ms && r.Milestone is { } pm && ms.Trim() != pm.ToString(CultureInfo.InvariantCulture)) continue;
                    if (row.Text("DocumentType").Contains("receipt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Msme.MsmeFilePaths.FromLegacy(row.Text("InvoicePath")) is not { } path || !Msme.MsmeFilePaths.BelongsTo(path, zedId)) continue;
                    if (Msme.MsmeFilePaths.Find(root, path) is not { } full) continue;
                    invoice = full;
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or IOException)
        {
            log.LogWarning(ex, "Receipt or invoice of payment {Id} ({ZedId}) could not be found", r.Id, zedId);
        }
        return new PaymentFiles(receipt, invoice, invoiceNo is { Length: > 0 } ? invoiceNo : null);
    }

    private static async Task<string?> MainReceiptAsync(Payments.PaymentCompletion completion, string zedId, string level, CancellationToken ct)
    {
        var d = await completion.LoadAsync(zedId, level, ct);
        return completion.ReceiptPath(zedId, Payments.PaymentCompletion.ReceiptFileName(level, d.Basic));
    }

    private static async Task<string?> SurveillanceReceiptAsync(Payments.SurveillancePaymentCompletion completion, string zedId, string level, CancellationToken ct)
    {
        var d = await completion.LoadAsync(zedId, level, ct);
        return completion.ReceiptPath(zedId, Payments.SurveillancePaymentCompletion.ReceiptFileName(level, d.Msme, d.Basic));
    }

    /// <summary>The ERP's invoice number of a payment (TadaInvoiceNo; ZED_CONSULTANT and ZED_SURVEILLANCE spell it TaDaInvoiceNo).</summary>
    internal const string InvoiceNoSql = "SELECT LTRIM(RTRIM(TadaInvoiceNo)) FROM dbo.MsmePaymentInfo WHERE Id = @Id;";

    private async Task<string?> InvoiceNoAsync(int id, CancellationToken ct) =>
        (await db.QuerySqlAsync<string?>(InvoiceNoSql, new { Id = id }, ct)).FirstOrDefault();

    /// <summary>
    /// 2026-11-21 (UI audit: the only handholding payment showed Level "Bronze" and "MileStone 5" while Monitoring had the case
    /// at Silver, milestone 1): SP_DASHBOARD_PAYMENT_TRANSACTIONS of ZED_CONSULTANT prints the payment record's own
    /// Certification and MileStoneNum, which handholding never has as Bronze or beyond milestone 3. Each payment's level and
    /// milestone are read from the milestone row it opened: the row linked to the record (MsmePaymentInfo.MsmePmtCertId,
    /// set by the payment procedures), else, for a record whose level or milestone is not a handholding one, the unit's
    /// handholding milestone row written with it (created within 10 minutes of the record).
    /// </summary>
    // 2026-12-17: an earlier round of a level (GoldR1, HandholdingRounds) counts as its level.
    internal const string HandholdingMilestoneSql =
        "SELECT P.Id, (CASE WHEN H.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN H.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN H.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(H.Certification)) END) AS Level, H.NcCount AS MileStone " +
        "FROM dbo.MsmePaymentInfo P " +
        "CROSS APPLY (SELECT TOP (1) C.Certification, C.NcCount FROM dbo.MsmeCertifications C " +
        "WHERE C.ZedId = P.ZedId AND (CASE WHEN C.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN C.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN C.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(C.Certification)) END) IN ('Silver', 'Gold', 'ZEDX') AND C.NcCount BETWEEN 1 AND 3 " +
        "AND (C.Id = P.MsmePmtCertId OR ((P.MsmePmtCertId IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications L WHERE L.Id = P.MsmePmtCertId)) " +
        "AND (ISNULL((CASE WHEN P.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN P.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN P.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(P.Certification)) END), '') NOT IN ('Silver', 'Gold', 'ZEDX') OR ISNULL(P.MileStoneNum, 0) NOT BETWEEN 1 AND 3) " +
        "AND ABS(DATEDIFF(SECOND, C.CreatedDate, P.CreatedDate)) <= 600)) " +
        "ORDER BY CASE WHEN C.Id = P.MsmePmtCertId THEN 0 ELSE 1 END, ABS(DATEDIFF(SECOND, C.CreatedDate, P.CreatedDate))) H " +
        // 2026-11-21 (review): only records whose own level or milestone is not a handholding one are mapped. A unit has one
        // milestone row per level whose NcCount grows 1 -> 3, so a valid record (e.g. Silver milestone 1) keeps its own values.
        "WHERE P.Id IN @Ids AND (ISNULL((CASE WHEN P.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN P.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN P.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(P.Certification)) END), '') NOT IN ('Silver', 'Gold', 'ZEDX') OR ISNULL(P.MileStoneNum, 0) NOT BETWEEN 1 AND 3);";

    public sealed record HandholdingMilestoneRow(int Id, string? Level, int MileStone);

    /// <summary>Each handholding payment with the level and milestone of the milestone row it opened (see <see cref="HandholdingMilestoneSql"/>).</summary>
    private async Task<List<PaymentsReceivedList.Row>> MapHandholdingAsync(List<PaymentsReceivedList.Row> rows, CancellationToken ct)
    {
        var wanted = rows.Select(r => r.Id).Where(id => id > 0).Distinct().ToList();
        if (wanted.Count == 0) return rows;
        var found = new Dictionary<int, HandholdingMilestoneRow>();
        try
        {
            // In chunks: SQL Server takes at most 2,100 parameters.
            foreach (var chunk in wanted.Chunk(1000))
                foreach (var m in await db.QuerySqlAsync<HandholdingMilestoneRow>(HandholdingMilestoneSql, new { Ids = chunk }, ct))
                    found[m.Id] = m;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Milestone rows of the payments received list could not be read; the payment records' levels are shown");
            return rows;
        }
        return rows.Select(r =>
        {
            if (!found.TryGetValue(r.Id, out var m) || string.IsNullOrEmpty(m.Level)) return r;
            if (!string.Equals(r.Certification, m.Level, StringComparison.OrdinalIgnoreCase) || r.Milestone != m.MileStone)
                log.LogWarning("Payment record {Id} of {ZedId} says {Certification} milestone {Milestone}; its milestone row is {Level} milestone {MileStone}",
                    r.Id, r.ZedId, r.Certification, r.Milestone, m.Level, m.MileStone);
            return r with { Certification = m.Level, Milestone = m.MileStone };
        }).ToList();
    }

    private static bool PaidDate(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        date = d;
        return true;
    }

    public sealed record UpdatePaymentRequest(
        string? ZedId, string? TransactionId, string? Certification, string? PgType, string? TrackingId,
        string? BankRefNumber, string? BankCode, string? PaymentReceivedDate, string? GstNumber, string? PaymentRemarks,
        string? TanNumber = null, bool NoGst = false);

    /// <summary>
    /// "UPDATE PAYMENT STATUS": records a gateway payment that the bank confirmed but the portal never received.
    /// The page posted to Dashboard/UpdatePaymentDetailsWithInfo, which is missing from the legacy source
    /// (only UpdatePaymentDetails exists, without any authentication filter); this is rebuilt from the
    /// procedure the page's fields belong to. The transaction must be one the failed list offers for update.
    /// The module steps of a gateway payment apply too: the milestone check before a handholding payment is recorded, and
    /// the V4 paid steps after it (ZED-X certification on main, ZED-X surveillance on Surveillance, the consultancy parameters).
    /// </summary>
    [HttpPost("failed-transactions/update-payment")]
    [StaffRoles(UserRole.SuperAdmin, UserRole.MasterAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> UpdatePayment(UpdatePaymentRequest req, CancellationToken ct)
    {
        if (!MayUseFailedTransactions) return Forbid();
        if (ValidateUpdate(req) is { } error) return this.Problem400(error);
        var zedId = req.ZedId!.Trim();
        var transactionId = req.TransactionId!.Trim();
        var cert = DashboardFilters.Certifications.First(c => c.Equals(req.Certification, StringComparison.OrdinalIgnoreCase));

        var failed = await LoadFailed(new ListFilters(null, cert, null, null), ct);
        var row = failed.FirstOrDefault(r =>
            string.Equals(r.Text("ZedId"), zedId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.Text("TransactionId"), transactionId, StringComparison.Ordinal));
        if (row is null || !await ScopeFilter.AllowsAsync(HttpContext, zedId, cert, ct))
            return this.Problem400("This transaction is not in the list of failed transactions.");
        if (row.Text("AllowManualUpdate") != "1" || (IsTrue(row.Text("IsCouponUsed")) && row.Text("UseCoupon") == "Yes"))
            return this.Problem400("The payment status of this transaction cannot be updated.");

        // Consultancy: the gateway callback's milestone check (ConsultancyGateway). The procedure opens the next milestone for
        // whatever order it is given, so an old order of a milestone already paid would open the following one unpaid.
        if (host.System == PortalSystem.Consultancy &&
            await Payments.Consultancy.ConsultancyGateway.VerifyMilestoneAsync(db, transactionId, new Dictionary<string, string>(), ct) is not null)
        {
            log.LogWarning("{UserId}: manual payment update of {TransactionId} ({ZedId}/{Certification}) refused: not the milestone due, or that milestone is paid",
                UserId, transactionId, zedId, cert);
            return this.Problem400("This transaction is not for the milestone due now, or that milestone is already paid. Its status cannot be updated.");
        }

        var date = DateOnly.ParseExact(req.PaymentReceivedDate!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (gst, gstError) = GstOf(row, req.GstNumber, req.NoGst);
        if (gstError is not null) return this.Problem400(gstError);
        // 2026-12-16 (the old portal's rule, the user: "Yes" to a TAN corrected only where one already existed; migration 0186): on
        // the certification portal the TAN of a transaction that has one (TanNo) may be corrected; the procedure keeps the old one in
        // ManualUpdatePaymentDetails.OldTanNumber. The same on the consultancy portal (migration 0187, the user's "Go ahead" to the
        // consultancy gaps) and on the surveillance portal (migration 0189, the user's "Go ahead" to the surveillance gaps).
        var tan = string.IsNullOrWhiteSpace(req.TanNumber) ? null : req.TanNumber.Trim().ToUpperInvariant();
        if (tan is not null && string.IsNullOrWhiteSpace(row.Text("TanNo")))
            return this.Problem400("This transaction has no TAN. A TAN can be corrected only where one was given.");
        if (tan is not null && string.Equals(tan, row.Text("TanNo").Trim(), StringComparison.OrdinalIgnoreCase)) tan = null;

        // The procedure fills only an empty Gstin and copies "no GSTIN" to the payment: the number given here is the payment's.
        if (gst is not null)
            await db.ExecuteSqlAsync(SaveGstSql, new { ZedId = row.Text("ZedId"), TransactionId = transactionId, Certification = cert, Gstin = gst }, ct);

        var values = new Dictionary<string, object?>
        {
            ["ZedId"] = row.Text("ZedId"), ["TransactionId"] = transactionId, ["PgType"] = req.PgType, ["BankRefNumber"] = req.BankRefNumber!.Trim(),
            ["BankCode"] = string.IsNullOrWhiteSpace(req.BankCode) ? null : req.BankCode.Trim(),
            // The procedure adds 5h30 ("incoming UTC date to IST"), as the AngularJS page sent the date picker's
            // local midnight in UTC. Send the same instant so the stored date is the day that was picked.
            ["PaymentReceivedDate"] = date.ToDateTime(TimeOnly.MinValue).AddMinutes(-330),
            // 2026-12-13 (Admin audit): the procedure records the payment only for @RoleId = 10 (on all three databases); a Master
            // Admin (7) got "Payment status updated." with nothing updated (and, on main, the paid steps ran on an unpaid case). Who
            // may update is decided above (StaffRoles, MayUseFailedTransactions); the procedure gets its own gate value.
            ["Userid"] = UserId, ["RoleId"] = ((int)UserRole.SuperAdmin).ToString(CultureInfo.InvariantCulture), ["Certification"] = cert,
            ["PaymentRemarks"] = req.PaymentRemarks!.Trim(), ["TrackingId"] = req.TrackingId, ["GstNumber"] = gst,
        };
        if (tan is not null) values["TanNumber"] = tan;
        var args = new Dapper.DynamicParameters();
        args.AddDynamicParams(values);
        await db.ExecuteProcAsync("SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO", args, ct);
        if (tan is not null)
            log.LogWarning("{UserId} corrected the TAN of payment {TransactionId} of {ZedId}/{Certification}", UserId, transactionId, zedId, cert);
        // Only a payment the procedure really recorded (no longer a failed transaction) gets the paid steps and "updated".
        var still = (await LoadFailed(new ListFilters(null, cert, null, null), ct)).Any(r =>
            string.Equals(r.Text("ZedId"), zedId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.Text("TransactionId"), transactionId, StringComparison.Ordinal));
        if (still)
        {
            log.LogError("{UserId}: manual payment update of {TransactionId} ({ZedId}/{Certification}) was not recorded by the procedure",
                UserId, transactionId, zedId, cert);
            return this.Problem400("The payment status could not be updated. Please try again or contact the Admin.");
        }
        log.LogWarning("{UserId} manually marked payment {TransactionId} of {ZedId}/{Certification} as successful",
            UserId, transactionId, zedId, cert);
        if (host.System == PortalSystem.Main) await Payments.CertificationPaid.RunAsync(db, row.Text("ZedId"), cert, log, ct);
        if (host.System == PortalSystem.Consultancy)
        {
            await Payments.Consultancy.ConsultancyParameters.ApplyAsync(db, row.Text("ZedId"), cert, log, ct);
            // 2026-11-21: a milestone 1 recorded here is allotted as one paid online (the unit's organisation, else round robin).
            await Payments.Consultancy.HandholdingAutoAllotment.Create(HttpContext.RequestServices).RunAsync(row.Text("ZedId"), cert, ct);
        }
        // V4 levels (ZED-X): the surveillance paid steps the legacy procedures do not do (as SurveillancePaymentCompletion).
        if (host.System == PortalSystem.Surveillance) await Payments.LevelSurveillance.PaidAsync(db, row.Text("ZedId"), cert, log, ct);

        if (host.System != PortalSystem.Main)
        {
            // The main portal has the ERP account: it posts the payment within minutes while invoices are on (InvoicePostings).
            log.LogInformation("{System}: manual payment update of {ZedId}/{Certification} ({TransactionId}); the main portal posts it when it has an invoice number",
                host.System, zedId, cert, transactionId);
            return new MessageResponse("Payment status updated.");
        }

        // As PayController.SubmiCustomerDataToApi / SubmiInvoiceDataToApi / SubmiReceiptDataToApi after the update.
        var erpZedId = row.Text("ZedId");
        background.Enqueue($"ERP {erpZedId}/{cert} (manual payment update)", async (sp, token) =>
        {
            var erp = sp.GetRequiredService<IErpFinanceService>();
            foreach (var document in new[] { ErpDocument.Customer, ErpDocument.Invoice, ErpDocument.Receipt })
                await erp.PushAsync(new ErpPush(erpZedId, cert, document), token);
        });
        return new MessageResponse("Payment status updated.");
    }

    private static string? ValidateUpdate(UpdatePaymentRequest r)
    {
        if (!DashboardFilters.IsZedId(r.ZedId?.Trim())) return "Invalid ZED ID.";
        if (string.IsNullOrWhiteSpace(r.TransactionId) || r.TransactionId.Trim().Length > 50) return "Invalid transaction.";
        if (!DashboardFilters.Certifications.Contains(r.Certification ?? "", StringComparer.OrdinalIgnoreCase)) return "Invalid certification.";
        if (!PgTypes.Contains(r.PgType)) return "PG Type is required.";
        if (r.TrackingId is null || !TrackingIdPattern().IsMatch(r.TrackingId)) return "CC Avenue Ref No. must be exactly 12 numeric digits.";
        if (string.IsNullOrWhiteSpace(r.BankRefNumber) || r.BankRefNumber.Trim().Length > 50) return "Bank Ref Number is required.";
        if (r.BankCode?.Trim().Length > 50) return "Bank Code must be at most 50 characters.";
        if (!DateOnly.TryParseExact(r.PaymentReceivedDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return "Payment Received Date is required.";
        if (date > DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330)) || date.Year < 2020) return "Invalid Payment Received Date.";
        if (!string.IsNullOrWhiteSpace(r.GstNumber) && !GstinPattern().IsMatch(r.GstNumber.Trim()))
            return "Invalid GSTIN format (e.g., 22AAAAA0000A1Z5).";
        if (!string.IsNullOrWhiteSpace(r.TanNumber) && !TanPattern().IsMatch(r.TanNumber.Trim()))
            return "Invalid TAN format (e.g., DELA12345B).";
        if (string.IsNullOrWhiteSpace(r.PaymentRemarks)) return "Remarks are required.";
        if (r.PaymentRemarks.Trim().Length > 2000) return "Remarks must be at most 2000 characters.";
        return null;
    }

    private async Task<IReadOnlyList<IDictionary<string, object?>>> LoadFailed(ListFilters f, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS", new
        {
            State = f.State, UserId, RoleId = RoleId.ToString(), CertificationType = f.Certification, Gender = f.Gender, MsmeSize = f.Size,
        }, ct))[0];

    private sealed record ListFilters(string? State, string? Certification, string? Size, string? Gender);

    /// <summary>The page's filters; the level among this portal's levels (Consultancy: the handholding levels, 2026-11-21).</summary>
    private ListFilters? Filters(string? state, string? certification, string? size, string? gender)
    {
        var invalid = false;
        var f = new ListFilters(
            DashboardFilters.Pick(state, DashboardFilters.States.Keys, ref invalid),
            DashboardFilters.Pick(certification,
                host.System == PortalSystem.Consultancy ? [.. Zed.Core.Data.LevelRegistry.Handholding] : DashboardFilters.Certifications, ref invalid),
            DashboardFilters.Pick(size, DashboardFilters.Sizes, ref invalid),
            DashboardFilters.Pick(gender, DashboardFilters.Genders, ref invalid));
        return invalid ? null : f;
    }

    private static bool IsTrue(string v) => v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^\d{12}$")]
    private static partial Regex TrackingIdPattern();

    [GeneratedRegex("^[0-9]{2}[A-Za-z]{5}[0-9]{4}[A-Za-z]{1}[1-9A-Za-z]{1}[Zz][0-9A-Za-z]{1}$")]
    private static partial Regex GstinPattern();

    /// <summary>A TAN: four letters, five digits, one letter (e.g. DELA12345B).</summary>
    [GeneratedRegex("^[A-Za-z]{4}[0-9]{5}[A-Za-z]$")]
    private static partial Regex TanPattern();
}
