using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.PasswordReset;

namespace Zed.Portal.Features.AssessorApp;

/// <summary>
/// V4, for the redesigned site assessor app (SA app 2.0) on the Main and Surveillance portals; the app's other calls go to the
/// mobile host (SAController). Like the MSME app's documents (<c>MsmeAppFilesController</c>), the app has no web sign-in:
/// <list type="bullet">
/// <item><c>GET /SA/AppReport?zedId=…&amp;certificationType=…</c>: the site assessment report PDF, with the app's sign-in token
/// (<see cref="AppTokens.Header"/>, app SA, required whatever the SA token mode; the portal needs the mobile host's
/// <c>Mobile:AppTokenKey</c>), to the record's lead or co-assessor only, under the rules of the staff download (a certified
/// or a rejected record, <c>CertificationDownloads</c>).</item>
/// <item><c>POST /SA/AppForgotPassword {assessorId | email}</c>: the staff "Forgot password?" for site assessors, the same link
/// and mail as the web (<see cref="StaffPasswordResets"/>), without the web's captcha, which the app cannot show. The answer is
/// the same for every input and comes before the look-up; 10 calls a minute per address and 3 links an hour per account.</item>
/// </list>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
public sealed class AssessorAppController(
    ISqlExecutor db,
    IAssessmentDocuments documents,
    AppTokens tokens,
    StaffPasswordResets resets,
    IBackgroundWork background,
    PortalHost host,
    ReportLinks links,
    ILogger<AssessorAppController> log) : LegacyMobileController
{
    /// <summary>Users.RoleId of assessors (the site assessor app signs in RoleId 3 only).</summary>
    public const int AssessorRole = 3;

    public const string ForgotPasswordAnswer =
        "If the Assessor ID or e-mail address belongs to an active assessor account, a link to set a new password has been sent to its registered e-mail address.";

    public const string ForgotPasswordInput = "Please enter your Assessor ID or registered e-mail address.";

    /// <summary>The active assessors with this registered e-mail address (several accounts may share one).</summary>
    public const string AssessorsByEmailSql =
        "SELECT TOP (5) UserId FROM dbo.Users WHERE Email = @Email AND RoleId = 3 AND IsActive = 1;";

    [HttpGet("/SA/AppReport")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> AppReport(string? zedId, string? certificationType, CancellationToken ct)
    {
        var token = Request.Headers[AppTokens.Header].ToString();
        if (await tokens.ReadAsync(token, ct) is not { } t || await tokens.CheckAsync(token, MobileApps.SiteAssessor, t.User, null, ct) != AppTokenCheck.Valid)
            return Unauthorized();
        // 2026-12-03 (the user): assessors are not shown the report after the assessment.
        if (!AssessorsSeeReports)
        {
            log.LogInformation("SA app report of {ZedId} {Level} refused to {UserId}: assessors do not get the report", zedId, certificationType, t.User);
            return NotFound();
        }

        // Site levels only: Bronze has no site assessor. 2026-11-27: by the case's own flow (migration 0117), else its level's.
        if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(certificationType) is not { } level) return NotFound();
        var record = await AssessmentRecords.CertificationAsync(db, zedId!, level, ct);
        if (record is null || record.DesktopOnly || !(Is(record.SiteAssessorId, t.User) || Is(record.CoAssessorId, t.User)))
        {
            log.LogWarning("SA app report of {ZedId} {Level} refused to {UserId}: not the record's assessor", zedId, level, t.User);
            return NotFound();
        }
        return await CertificationDownloads.ReportAsync(this, documents, record, zedId!, level, ct);
    }

    /// <summary>
    /// <c>GET /SA/AppReportLink?zedId=…&amp;certificationType=…</c> (2026-11-15): the report as a page instead of the PDF. Same token
    /// and rules as <see cref="AppReport"/>; answers <c>{status: "1", url}</c>, the page address with a 10-minute signed token
    /// (<see cref="ReportLinks"/>) that the app opens in the browser (the app's token is no web sign-in).
    /// </summary>
    [HttpGet("/SA/AppReportLink")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> AppReportLink(string? zedId, string? certificationType, CancellationToken ct)
    {
        var token = Request.Headers[AppTokens.Header].ToString();
        if (await tokens.ReadAsync(token, ct) is not { } t || await tokens.CheckAsync(token, MobileApps.SiteAssessor, t.User, null, ct) != AppTokenCheck.Valid)
            return Unauthorized();
        if (!AssessorsSeeReports) return Fail(ReportNotForAssessors);

        if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(certificationType) is not { } level) return NotFound();
        var record = await AssessmentRecords.CertificationAsync(db, zedId!, level, ct);
        if (record is null || record.DesktopOnly || !(Is(record.SiteAssessorId, t.User) || Is(record.CoAssessorId, t.User)))
        {
            log.LogWarning("SA app report link of {ZedId} {Level} refused to {UserId}: not the record's assessor", zedId, level, t.User);
            return NotFound();
        }
        if (!CertificationDownloads.HasReport(level, record)) return Fail(ReportNotReady);
        var kind = host.System == PortalSystem.Surveillance ? ReportLinks.Surveillance : ReportLinks.Assessment;
        return LegacyJson(new { status = "1", url = links.PageUrl(new ReportLinkTarget(kind, zedId!, level, null)) });
    }

    public const string ReportNotReady = "The report is available once the assessment is complete.";

    /// <summary>
    /// 2026-12-03 (the user: "Hope you are not showing PDF reports to assessors after completion of assessment"): the ZED SA
    /// app's report and report link are closed; the code stays for the day the rule changes.
    /// </summary>
    internal static readonly bool AssessorsSeeReports = false;

    public const string ReportNotForAssessors = "Assessment reports are not shared with assessors.";

    public sealed class ForgotPasswordRequest
    {
        public string? assessorId { get; set; }
        public string? email { get; set; }
    }

    [HttpPost("/SA/AppForgotPassword")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public IActionResult AppForgotPassword(ForgotPasswordRequest request)
    {
        if (!resets.Options.Enabled) return Fail("Password reset is not available on this portal. Please contact the ZED team.");
        var assessorId = request.assessorId?.Trim();
        var email = request.email?.Trim();
        if (string.IsNullOrEmpty(assessorId) && string.IsNullOrEmpty(email)) return Fail(ForgotPasswordInput);
        if (assessorId is { Length: > 50 } || email is { Length: > 100 }) return Fail(ForgotPasswordInput);

        var ip = ClientIp;
        background.Enqueue("SA app password reset request", (sp, stop) => RequestAsync(sp, assessorId, email, ip, stop));
        return LegacyJson(ServiceResponse.Ok(ForgotPasswordAnswer));
    }

    /// <summary>The assessor named, or each active assessor with that e-mail address, through the web's self-service request.</summary>
    private static async Task RequestAsync(IServiceProvider sp, string? assessorId, string? email, string? ip, CancellationToken ct)
    {
        var resets = sp.GetRequiredService<StaffPasswordResets>();
        if (!string.IsNullOrEmpty(assessorId))
        {
            await resets.RequestAsync(assessorId, ip, ct, onlyRoleId: AssessorRole);
            return;
        }
        var ids = await sp.GetRequiredService<ISqlExecutor>().QuerySqlAsync<string>(AssessorsByEmailSql,
            new { Email = new DbString { Value = email, IsAnsi = true, Length = 100 } }, ct);
        if (ids.Count == 0)
            sp.GetRequiredService<ILoggerFactory>().CreateLogger(StaffPasswordResets.AuditCategory)
                .LogInformation("SA app password reset request from {Ip}: no active assessor with the e-mail address given", ip);
        foreach (var id in ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase))
            await resets.RequestAsync(id, ip, ct, onlyRoleId: AssessorRole);
    }

    private static bool Is(string? column, string userId) =>
        !string.IsNullOrWhiteSpace(column) && string.Equals(column.Trim(), userId.Trim(), StringComparison.OrdinalIgnoreCase);
}
