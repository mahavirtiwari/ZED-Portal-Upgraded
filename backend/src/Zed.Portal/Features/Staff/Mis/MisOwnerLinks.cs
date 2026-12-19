using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Mis;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (owner e-mail links, migration 0141): the monthly secure link of an owner without a portal login, so that it enters
/// its own values (and notes, and the ATR of its action items) of that month without a sign-in and without a PIN. The token names
/// only the link (dbo.MisOwnerLinks.LinkId: one per owner and month); it is protected with the main portal's Data Protection keys
/// (authenticated encryption, as the feedback links) and expires after Mis.OwnerLinkDays (default 14). The link row's own expiry,
/// the owner still active and still without a login, are checked on every call.
/// </summary>
public sealed class MisOwnerLinks(IDataProtectionProvider protection, IOptions<PortalOptions> portal)
{
    public const string EnabledSetting = "Mis.OwnerLinks";
    public const string DaySetting = "Mis.OwnerLinkDay";
    public const string DaysSetting = "Mis.OwnerLinkDays";
    public const int DefaultDay = 25;
    public const int DefaultDays = 14;
    public const int MaxDays = 60;
    private const int MaxToken = 2048;

    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Zed.MisOwnerLink.v1").ToTimeLimitedDataProtector();

    public static bool Enabled(string? setting) => setting == "1";

    /// <summary>The day of the month from which the month's links are sent (1 to 28), else the default.</summary>
    public static int Day(string? setting) =>
        int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 28 ? d : DefaultDay;

    /// <summary>How many days a link is valid (1 to 60), else the default.</summary>
    public static int Days(string? setting) =>
        int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= MaxDays ? d : DefaultDays;

    public string Token(int linkId, int days) =>
        Protector.Protect("1|" + linkId.ToString(CultureInfo.InvariantCulture), TimeSpan.FromDays(days));

    /// <summary>The page address ({PublicBaseUrl}/mis/enter#t=...; 2026-12-19, audit L-10: the fragment never reaches a server log or Referer, ?t= links sent before still work).</summary>
    public string PageUrl(int linkId, int days) =>
        LinkTokens.PageUrl(portal.Value.PublicBaseUrl.TrimEnd('/') + MisAccess.LinkRoute, Token(linkId, days));

    /// <summary>The link of a genuine, unexpired token, else null.</summary>
    public int? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxToken) return null;
        string payload;
        try
        {
            payload = Protector.Unprotect(token.Trim(), out _);
        }
        catch (CryptographicException)
        {
            return null;   // tampered, expired or from another host's keys
        }
        catch (FormatException)
        {
            return null;
        }
        var parts = payload.Split('|');
        return parts.Length == 2 && parts[0] == "1" && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }

    // ------------------------------------------------------------------ the link rows

    public sealed class LinkRow
    {
        public int LinkId { get; init; }
        public int OwnerId { get; init; }
        public DateTime MonthStart { get; init; }
        public string Email { get; init; } = "";
        public DateTime SentOn { get; init; }
        public string SentBy { get; init; } = "";
        public DateTime ExpiresOn { get; init; }
        public DateTime? UsedOn { get; init; }
    }

    private const string Columns = "LinkId, OwnerId, MonthStart, Email, SentOn, SentBy, ExpiresOn, UsedOn";

    public const string LinksSql = "SELECT TOP (500) " + Columns + " FROM dbo.MisOwnerLinks ORDER BY MonthStart DESC, SentOn DESC;";

    public const string LinkSql = "SELECT " + Columns + " FROM dbo.MisOwnerLinks WHERE LinkId = @LinkId;";

    public const string MonthLinksSql = "SELECT " + Columns + " FROM dbo.MisOwnerLinks WHERE MonthStart = @MonthStart;";

    /// <summary>The owner's link of the month, new or sent again (a new expiry; the earlier mail's link keeps working until then).</summary>
    public const string SaveLinkSql =
        "MERGE dbo.MisOwnerLinks WITH (HOLDLOCK) AS T USING (SELECT @OwnerId AS OwnerId, @MonthStart AS MonthStart) AS S " +
        "ON T.OwnerId = S.OwnerId AND T.MonthStart = S.MonthStart " +
        "WHEN MATCHED THEN UPDATE SET Email = @Email, SentOn = SYSDATETIME(), SentBy = @SentBy, ExpiresOn = @ExpiresOn " +
        "WHEN NOT MATCHED THEN INSERT (OwnerId, MonthStart, Email, SentOn, SentBy, ExpiresOn) VALUES (@OwnerId, @MonthStart, @Email, SYSDATETIME(), @SentBy, @ExpiresOn) " +
        "OUTPUT inserted.LinkId AS Id;";

    public const string MarkUsedSql = "UPDATE dbo.MisOwnerLinks SET UsedOn = SYSDATETIME() WHERE LinkId = @LinkId;";

    public static async Task<IReadOnlyList<LinkRow>> ListAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try { return await db.QuerySqlAsync<LinkRow>(LinksSql, null, ct); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS owner links not read (is migration 0141 applied?)");
            return [];
        }
    }

    /// <summary>The owners a month's link goes to: active, without a login, with an e-mail, with an active owner-entered indicator or an open action item.</summary>
    public static IReadOnlyList<MisStore.OwnerRow> Eligible(MisStore.Definitions defs, MisMeetings.All meetings)
    {
        var withItems = meetings.Owners.Where(o => meetings.Actions.Any(a => a.ActionId == o.ActionId && a.Status != MisMeetings.Closed)).Select(o => o.OwnerId).ToHashSet();
        return defs.Owners.Where(o => o.IsActive && string.IsNullOrWhiteSpace(o.UserId) && MisMonthlyMail.IsEmail(o.Email)
                && (defs.Indicators.Any(i => i.IsActive && i.Kind == MisKinds.Owner && i.OwnerId == o.OwnerId) || withItems.Contains(o.OwnerId)))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>
/// 2026-12-05 (owner e-mail links): queues the month's link mails (template <see cref="TemplateKey"/> in Admin → Email Templates →
/// MIS; switched off there = not sent) in dbo.V4MailOutbox, as the monthly summary.
/// </summary>
public sealed class MisOwnerLinkMailer(ISqlExecutor db, IPortalSettings settings, MisOwnerLinks links, ILogger<MisOwnerLinkMailer> log)
{
    public const string TemplateKey = "MisOwnerLinkEmail";
    public const string Source = "MIS_OWNER_LINK";
    public static readonly string[] Placeholders = ["OwnerName", "Month", "LinkUrl", "LinkDays", "ExpiresOn", "IndicatorCount", "OpenActions"];

    public sealed record SendResult(int Sent, string Message);

    /// <summary>
    /// Sends the month's link to every eligible owner (or only <paramref name="ownerId"/>). <paramref name="again"/>: also to the owners
    /// whose link of the month was sent before (the Admin's "Send now"); otherwise they are left out (the monthly sweep).
    /// </summary>
    public async Task<SendResult> SendAsync(DateTime month, int? ownerId, bool again, string by, CancellationToken ct)
    {
        month = MisPeriod.MonthStart(month);
        EmailTemplateOverride? template = null;
        try { template = (await db.QuerySqlAsync<EmailTemplateOverride>(MisMonthlyMail.TemplateSql, new { TemplateKey }, ct)).FirstOrDefault(); }
        catch (DbException ex) { log.LogWarning(ex, "Email Templates not read: the standard MIS link mail is sent"); }
        if (template is { Enabled: false }) return new SendResult(0, "The MIS link mail is switched off in Email Templates: nothing was sent.");

        var defs = await MisStore.DefinitionsAsync(db, ct);
        var meetings = await MisMeetings.ReadAsync(db, log, ct);
        var owners = MisOwnerLinks.Eligible(defs, meetings).Where(o => ownerId is null || o.OwnerId == ownerId).ToList();
        if (ownerId is not null && owners.Count == 0)
            return new SendResult(0, "This owner gets no link: it must be active, without a portal login, with an e-mail and with an indicator to enter or an open action item.");
        var sentBefore = (await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.MonthLinksSql, new { MonthStart = month }, ct)).Select(l => l.OwnerId).ToHashSet();
        var days = MisOwnerLinks.Days(await settings.GetAsync(MisOwnerLinks.DaysSetting, ct));
        var expires = DateTime.Now.AddDays(days);
        var label = month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        var sent = 0;
        foreach (var o in owners)
        {
            if (!again && sentBefore.Contains(o.OwnerId)) continue;
            var email = o.Email!.Trim();
            var linkId = (await db.QuerySqlAsync<MisTargetsController.IdRow>(MisOwnerLinks.SaveLinkSql, new
            {
                o.OwnerId, MonthStart = month, Email = email, SentBy = MisMeetings.Cut(by, 50), ExpiresOn = expires,
            }, ct)).First().Id;
            var indicators = defs.Indicators.Count(i => i.IsActive && i.Kind == MisKinds.Owner && i.OwnerId == o.OwnerId);
            var open = MisMeetings.Mine(meetings, defs.Owners, o.OwnerId, DateTime.Today).Count(a => a.Item.Status != MisMeetings.Closed);
            var (subject, body) = Compose(template, o.Name, label, links.PageUrl(linkId, days), days, expires, indicators, open);
            await db.ExecuteSqlAsync(MisMonthlyMail.QueueSql, new { Recipients = email, Subject = subject, Body = body, Source }, ct);
            sent++;
        }
        log.LogInformation("MIS owner links of {Month:yyyy-MM}: {Count} mail(s) queued by {By}", month, sent, by);
        return new SendResult(sent, sent == 0 ? "No link was sent: every owner has this month's link already." : $"{sent} link(s) sent for {label}.");
    }

    public static (string Subject, string Body) Compose(EmailTemplateOverride? template, string owner, string month, string url, int days, DateTime expires,
        int indicators, int openActions)
    {
        var subject = $"ZED MIS: please enter your figures for {month}";
        var body = StandardBody(owner, month, url, expires, indicators, openActions);
        if (template is not { Enabled: true }) return (subject, body);
        var fields = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["OwnerName"] = owner, ["Month"] = month, ["LinkUrl"] = url, ["LinkDays"] = days, ["ExpiresOn"] = expires.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            ["IndicatorCount"] = indicators, ["OpenActions"] = openActions,
        };
        var raw = new Dictionary<string, string> { [EmailPlaceholders.StandardSubject] = subject, [EmailPlaceholders.StandardBody] = body };
        if (!string.IsNullOrWhiteSpace(template.Subject)) subject = EmailPlaceholders.Fill(template.Subject, fields, html: false, raw);
        if (!string.IsNullOrWhiteSpace(template.BodyHtml)) body = EmailPlaceholders.Fill(template.BodyHtml, fields, html: true, raw);
        return (subject, body);
    }

    private static string StandardBody(string owner, string month, string url, DateTime expires, int indicators, int openActions)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var what = new List<string>();
        if (indicators > 0) what.Add(indicators == 1 ? "the value of your indicator" : $"the values of your {indicators} indicators");
        if (openActions > 0) what.Add(openActions == 1 ? "the Action Taken Report of your open action item" : $"the Action Taken Reports of your {openActions} open action items");
        return new StringBuilder()
            .Append("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#17373b\">")
            .Append($"<p>Dear {E(owner)},</p><p>Please enter {E(string.Join(" and ", what))} for <b>{E(month)}</b> on the ZED MIS page:</p>")
            .Append($"<p><a href=\"{E(url)}\" style=\"display:inline-block;padding:10px 18px;background:#24666b;color:#fff;text-decoration:none;border-radius:6px\">Enter my figures</a></p>")
            .Append($"<p>The link is for you only and works until {E(expires.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture))}; no sign-in is needed. ")
            .Append("Please do not forward this mail.</p><p>Regards,<br>ZED team</p></div>").ToString();
    }
}

/// <summary>
/// 2026-12-05 (owner e-mail links): main portal only. Every hour (Mis:LinkSweepMinutes; 0 = off) from the Admin's day of the month
/// (Mis.OwnerLinkDay), while the links are switched on (Mis.OwnerLinks), sends the month's link to the owners who have none yet.
/// </summary>
public sealed class MisOwnerLinkSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<MisOwnerLinkSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("Mis:LinkSweepMinutes", 60);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 3)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "MIS owner link sweep", stoppingToken))
                        await RunAsync(scope.ServiceProvider, DateTime.Today, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "MIS owner link sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }

    /// <summary>One pass: the number of mails sent (0 when switched off or before the day).</summary>
    public static async Task<int> RunAsync(IServiceProvider services, DateTime today, CancellationToken ct)
    {
        var settings = services.GetRequiredService<IPortalSettings>();
        if (!MisOwnerLinks.Enabled(await settings.GetAsync(MisOwnerLinks.EnabledSetting, ct))) return 0;
        if (today.Day < MisOwnerLinks.Day(await settings.GetAsync(MisOwnerLinks.DaySetting, ct))) return 0;
        var db = services.GetRequiredService<ISqlExecutor>();
        await using var _ = await db.LockAsync("mis-owner-links", ct);
        return (await services.GetRequiredService<MisOwnerLinkMailer>().SendAsync(today, null, again: false, "SYSTEM", ct)).Sent;
    }
}
