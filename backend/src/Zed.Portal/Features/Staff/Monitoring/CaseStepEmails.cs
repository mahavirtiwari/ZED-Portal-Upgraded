using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-12-17 (certification test, "fix all the issues"): the case steps that mailed nobody. Each has its own template in
/// Admin → Email Templates (the renderer applies the Admin's edit or switch-off by the template's name):
/// <list type="bullet">
/// <item>the agency's (or, from a rejection, the Master Admin's) send back to the assessor: the desktop assessor
/// (<see cref="StaffDesktopSentBackEmail"/>) or the lead site assessor (<see cref="StaffSiteSentBackEmail"/>), with the remarks;</item>
/// <item>the agency's desktop sign-off of a case with a visit after it (status 6): the unit (<see cref="MsmeDesktopVerifiedEmail"/>);</item>
/// <item>the agency's change of an allotted visit's date: the unit (<see cref="MsmeVisitDateChangedEmail"/>) and the lead and
/// co-assessor (<see cref="StaffVisitDateChangedEmail"/>).</item>
/// </list>
/// The addresses come from SP_EMAIL_GET_DETAILS (as the allotment mails): the unit's EmailId, the agency, and the assessor of the
/// case's stage (the desktop assessor up to status 6, the lead site assessor after it) and the co-assessor. The step is saved
/// before a mail is sent, so a failure is logged, never thrown.
/// </summary>
public sealed class CaseStepEmails(
    ISqlExecutor db,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    PortalHost host,
    ILogger<CaseStepEmails> log)
{
    private const string Scheme = "“MSME Sustainable (ZED) Certification” Scheme";

    public static CaseStepEmails Create(IServiceProvider sp) => ActivatorUtilities.CreateInstance<CaseStepEmails>(sp);

    private string BaseUrl => portal.Value.PublicBaseUrl.TrimEnd('/');

    /// <summary>The staff sign-in of this portal.</summary>
    private string StaffLogin => BaseUrl + "/login";

    private async Task<IDictionary<string, object?>?> DetailsAsync(string zedId, string level, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_EMAIL_GET_DETAILS", new { ZedId = zedId, Certification = level }, ct))[0].FirstOrDefault();

    /// <summary>
    /// The send back to the assessor of the case's stage (desktop, or the lead site assessor), after the procedure moved it.
    /// False when nobody could be mailed.
    /// </summary>
    public async Task<bool> SentBackAsync(string zedId, string level, bool desktop, string sentBy, string remarks, CancellationToken ct)
    {
        try
        {
            var row = await DetailsAsync(zedId, level, ct);
            var to = row?.Text("AssessorEmailId").Trim() ?? "";
            if (to.Length == 0)
            {
                log.LogWarning("No assessor e-mail for {ZedId} {Level}; the send back mail is not sent", zedId, level);
                return false;
            }
            var values = new Dictionary<string, object?>
            {
                ["AssessorName"] = Or(row!.Text("AssessorName"), "Assessor"),
                ["UnitName"] = Or(row.UnitName(), zedId),
                ["ZedId"] = zedId,
                ["Level"] = LevelRegistry.NameOf(level),
                ["SentBy"] = sentBy,
                ["Remarks"] = remarks,
                ["LoginUrl"] = StaffLogin,
                ["PublicBaseUrl"] = portal.Value.PublicBaseUrl,
            };
            var html = desktop
                ? await templates.RenderAsync<StaffDesktopSentBackEmail>(values)
                : await templates.RenderAsync<StaffSiteSentBackEmail>(values);
            await email.SendAsync(new EmailMessage(to, $"{LevelRegistry.NameOf(level)} {(desktop ? "desktop verification" : "site assessment")} sent back to you - {zedId}",
                html, EmailProfiles.Certification, null, null), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Send back mail of {ZedId} {Level} failed", zedId, level);
            return false;
        }
    }

    /// <summary>The agency signed off the desktop verification of a case whose visit comes next (main).</summary>
    public async Task<bool> DesktopVerifiedAsync(string zedId, string level, bool remote, CancellationToken ct)
    {
        try
        {
            var row = await DetailsAsync(zedId, level, ct);
            var to = row?.Text("EmailId").Trim() ?? "";
            if (to.Length == 0)
            {
                log.LogWarning("No unit e-mail for {ZedId} {Level}; the desktop verification mail is not sent", zedId, level);
                return false;
            }
            var html = await templates.RenderAsync<MsmeDesktopVerifiedEmail>(new Dictionary<string, object?>
            {
                [nameof(MsmeDesktopVerifiedEmail.UnitName)] = Or(row!.UnitName(), zedId),
                [nameof(MsmeDesktopVerifiedEmail.ZedId)] = zedId,
                [nameof(MsmeDesktopVerifiedEmail.Level)] = LevelRegistry.NameOf(level),
                [nameof(MsmeDesktopVerifiedEmail.AgencyName)] = row.Text("AgencyName"),
                [nameof(MsmeDesktopVerifiedEmail.VisitKind)] = remote ? "remote assessment" : "onsite assessment",
                [nameof(MsmeDesktopVerifiedEmail.LoginUrl)] = CertificationCompletion.MsmeLoginUrl(portal.Value, host),
                [nameof(MsmeDesktopVerifiedEmail.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
            });
            await email.SendAsync(new EmailMessage(to, $"Desktop verification completed under {Scheme} - {zedId}", html, EmailProfiles.Certification, null, null), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Desktop verification mail of {ZedId} {Level} failed", zedId, level);
            return false;
        }
    }

    /// <summary>The visit's new date, to the unit and both assessors. Dates as "December 20, 2026".</summary>
    public async Task<bool> VisitDateChangedAsync(string zedId, string level, bool remote, string oldDate, string newDate, string? reason, CancellationToken ct)
    {
        try
        {
            var row = await DetailsAsync(zedId, level, ct);
            if (row is null)
            {
                log.LogWarning("No e-mail details for {ZedId} {Level}; the visit date mails are not sent", zedId, level);
                return false;
            }
            var mode = remote ? "remote assessment" : "onsite assessment";
            var subject = $"Change of {(remote ? "Remote" : "Onsite")} Assessment date under {Scheme} - {zedId}";
            var unit = Or(row.UnitName(), zedId);
            var sent = false;
            var to = row.Text("EmailId").Trim();
            if (to.Length > 0)
            {
                var spoc = string.Join(", ", new[] { row.Text("SpocName"), row.Text("AgencyEmailId"), row.Text("AgencyMobileNo") }
                    .Select(s => s.Trim()).Where(s => s.Length > 0));
                var html = await templates.RenderAsync<MsmeVisitDateChangedEmail>(new Dictionary<string, object?>
                {
                    [nameof(MsmeVisitDateChangedEmail.UnitName)] = unit,
                    [nameof(MsmeVisitDateChangedEmail.ZedId)] = zedId,
                    [nameof(MsmeVisitDateChangedEmail.Level)] = LevelRegistry.NameOf(level),
                    [nameof(MsmeVisitDateChangedEmail.Mode)] = mode,
                    [nameof(MsmeVisitDateChangedEmail.OldDate)] = oldDate,
                    [nameof(MsmeVisitDateChangedEmail.NewDate)] = newDate,
                    [nameof(MsmeVisitDateChangedEmail.AgencyName)] = row.Text("AgencyName"),
                    [nameof(MsmeVisitDateChangedEmail.AgencySpoc)] = spoc,
                    [nameof(MsmeVisitDateChangedEmail.Reason)] = reason ?? "",
                    [nameof(MsmeVisitDateChangedEmail.LoginUrl)] = CertificationCompletion.MsmeLoginUrl(portal.Value, host),
                    [nameof(MsmeVisitDateChangedEmail.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
                });
                await email.SendAsync(new EmailMessage(to, subject, html, EmailProfiles.Allocation, null, null), ct);
                sent = true;
            }

            async Task Assessor(string address, string name, string role)
            {
                if (address.Trim().Length == 0) return;
                var html = await templates.RenderAsync<StaffVisitDateChangedEmail>(new Dictionary<string, object?>
                {
                    [nameof(StaffVisitDateChangedEmail.AssessorName)] = Or(name, "Assessor"),
                    [nameof(StaffVisitDateChangedEmail.Role)] = role,
                    [nameof(StaffVisitDateChangedEmail.ZedId)] = zedId,
                    [nameof(StaffVisitDateChangedEmail.UnitName)] = unit,
                    [nameof(StaffVisitDateChangedEmail.UnitAddress)] = row.Text("Address"),
                    [nameof(StaffVisitDateChangedEmail.Level)] = LevelRegistry.NameOf(level),
                    [nameof(StaffVisitDateChangedEmail.Mode)] = mode,
                    [nameof(StaffVisitDateChangedEmail.OldDate)] = oldDate,
                    [nameof(StaffVisitDateChangedEmail.NewDate)] = newDate,
                    [nameof(StaffVisitDateChangedEmail.Reason)] = reason ?? "",
                    [nameof(StaffVisitDateChangedEmail.LoginUrl)] = StaffLogin,
                    [nameof(StaffVisitDateChangedEmail.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
                });
                await email.SendAsync(new EmailMessage(address.Trim(), subject, html, EmailProfiles.Allocation, null, null), ct);
                sent = true;
            }

            // Status 8 / 9 (past 6): the procedure's assessor columns are the lead site assessor's.
            await Assessor(row.Text("AssessorEmailId"), row.Text("AssessorName"), "Lead Assessor");
            if (row.Text("CoAssessorUserId").Length > 0) await Assessor(row.Text("CoAssessorEmailId"), row.Text("CoAssessorName"), "Co-assessor");
            return sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Visit date mails of {ZedId} {Level} failed", zedId, level);
            return false;
        }
    }

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
