using System.Net;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// Notifications of the desktop-assessment workflow. Port of AssessmentController.SendMail with
/// Views/Shared/_DaAllotCbTemplate, _DaAllotAssessorTemplate, _DaRejectionTemplate,
/// _DaVerificationRejectUnitTemplate and _DaNcRaisedTemplate (details from SP_EMAIL_GET_DETAILS).
/// The old assessor and NC mails contained the assessor's and the MSME's portal passwords in plain
/// text (the procedure selects Users.Password); these do not. Every value is HTML-encoded. A failed
/// mail is logged and never fails the request: the workflow step is already saved.
/// <para>
/// Per system (the legacy SendMail of each portal): Surveillance uses the same bodies with the surveillance subjects
/// ("Allocation of MSME for ZED Surveillance Assessment", "Allocation of Surveillance Assessment", "Non-conformance(s)
/// raised for Surveillance Assessment") and copies every mail to the cc address; its NC mail has no MSME sign-in (the
/// assessor answers the NCs in the Surveillance app). Consultancy sends only the allotment to the Consultant
/// Organisation: "Allocation of MSME for Handholding Support (Milestone n)" (<see cref="ConsultancyAllocationEmail"/>), copied.
/// </para>
/// </summary>
public sealed class DesktopAssessmentEmails(
    ISqlExecutor db,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    EmailAddresses addresses,
    PortalHost host,
    ILogger<DesktopAssessmentEmails> log)
{
    private const string Scheme = "“MSME Sustainable (ZED) Certification” Scheme";

    /// <summary>2026-12-04 (agency acceptance window, <see cref="AgencyAcceptance"/>): AcceptReminder and AcceptLastDay to the agency,
    /// NotAcceptedUnit to the unit and NotAcceptedTeam to the ZED team when the window lapsed.</summary>
    public enum Kind { AllottedToAgency, AllottedToAssessor, RejectedByAgency, RejectedByAssessor, NcRaised, AcceptReminder, AcceptLastDay, NotAcceptedUnit, NotAcceptedTeam }

    /// <summary>The acceptance window's details of a mail (<see cref="SendAcceptanceAsync"/>).</summary>
    /// <param name="NewAgencyId">The agency the unit was re-allotted to; null when it waits for the Master Admin.</param>
    /// <param name="TakenBackBy">The Master Admin who pressed "Re-allot now"; null when the window lapsed on its own.</param>
    /// <param name="Milestone">Consultancy (0179): the handholding milestone allotted to the Consultant Organisation.</param>
    public sealed record AcceptanceMail(string AgencyId, string? AgencyName, DateTime AllottedOn, DateTime DueOn, int Days,
        string? NewAgencyId, string? NewAgencyName, string? TakenBackBy, int? Milestone = null);

    /// <summary>The {{Placeholder}} fields of the acceptance window's mails (Admin → Email Templates).</summary>
    public static readonly string[] AcceptancePlaceholders = ["ZedId", "Certification", "UnitName", "AgencyId", "AgencyName", "AllottedOn", "DueOn", "Days", "NewAgency", "Milestone"];

    public static DesktopAssessmentEmails Create(IServiceProvider sp) => ActivatorUtilities.CreateInstance<DesktopAssessmentEmails>(sp);

    /// <summary>
    /// The mails of another system's allotment (2026-11-21: the handholding milestone 1 allotment, run on main after the payment):
    /// that system's database, host and portal address instead of this host's.
    /// </summary>
    public static DesktopAssessmentEmails Create(IServiceProvider sp, ISqlExecutor db, PortalHost host, IOptions<PortalOptions> portal) =>
        ActivatorUtilities.CreateInstance<DesktopAssessmentEmails>(sp, db, host, portal);

    public async Task SendAsync(Kind kind, string zedId, string certification, string? reason, CancellationToken ct)
    {
        try
        {
            var row = (await db.QueryProcMultipleAsync("SP_EMAIL_GET_DETAILS",
                new { ZedId = AssessmentInput.Ansi(zedId, 100), Certification = AssessmentInput.Ansi(certification, 100) }, ct))[0].FirstOrDefault();
            if (row is null)
            {
                log.LogWarning("No e-mail details for {ZedId} {Certification}; {Kind} mail not sent", zedId, certification, kind);
                return;
            }

            var cc = await addresses.CopyAsync(EmailAddresses.RegistrationCc, ct);
            var surveillance = host.System == PortalSystem.Surveillance;
            if (host.System == PortalSystem.Consultancy)
            {
                if (kind == Kind.AllottedToAgency) await ConsultancyAllottedAsync(row, zedId, certification, cc, ct);
                else log.LogWarning("{Kind} mail is not used on the consultancy portal ({ZedId})", kind, zedId);
                return;
            }
            switch (kind)
            {
                case Kind.AllottedToAgency:
                    // 2026-12-18 (settings review): the level's acceptance window (Admin -> TAT -> Agency acceptance), not "48 hrs".
                    var days = await AgencyAcceptance.WindowDaysAsync(db, certification, ct);
                    await SendAsync(kind, zedId, certification, row.Text("AgencyEmailId"),
                        surveillance ? $"Allocation of MSME for ZED Surveillance Assessment under {Scheme} - {zedId}" : $"Allocation of MSME for Assessment under {Scheme} - {zedId}",
                        // 2026-12-18 (Admin review): a surveillance round by its own steps (0215), not the level's flow.
                        AgencyAllotted(row, zedId, days, surveillance ? Zed.Portal.Features.CertLevels.SurveillanceRounds.IsDesktop(await Zed.Portal.Features.CertLevels.CaseFlows.StoredAsync(db, zedId, certification, log, ct))
                            : await Zed.Portal.Features.CertLevels.CaseFlows.IsDesktopAsync(db, zedId, certification, log, ct)), surveillance ? cc : null, ct,
                        new Dictionary<string, object?>
                        {
                            ["ZedId"] = zedId, ["Certification"] = Zed.Core.Data.LevelRegistry.NameOf(certification), ["UnitName"] = row.UnitName(),
                            ["Days"] = days,
                        });
                    break;
                case Kind.AllottedToAssessor:
                    await SendAsync(kind, zedId, certification, row.Text("AssessorEmailId"),
                        surveillance ? $"Allocation of Surveillance Assessment under {Scheme} - {zedId}" : $"Allocation of Desktop Verification under {Scheme} - {zedId}",
                        AssessorAllotted(row, zedId), cc, ct);
                    break;
                case Kind.RejectedByAgency:
                    await SendAsync(kind, zedId, certification, await addresses.GetAsync(EmailAddresses.ZedTeamInbox, ct) ?? EmailAddresses.LegacyTeamInbox,
                        $"Rejection by Agency under {Scheme} - {zedId}", AgencyRejected(row, zedId, reason), cc, ct);
                    break;
                case Kind.RejectedByAssessor:
                    await SendAsync(kind, zedId, certification, row.Text("AgencyEmailId"),
                        $"Rejection by Assessor for Desktop Verification under {Scheme} - {zedId}", AssessorRejected(row, zedId, reason), cc, ct);
                    break;
                case Kind.NcRaised:
                    var rules = await Zed.Portal.Features.CertLevels.LevelNcRules.ForAsync(db, certification, log, ct, zedId);
                    var level = row.Text("NcCount") switch { "1" => "First ", "2" => "Second ", "3" => "Third ", "4" => "Fourth ", "5" => "Fifth ", _ => "" };
                    await SendAsync(kind, zedId, certification, row.Text("EmailId"),
                        surveillance ? $"{level}Non-conformance(s) raised for Surveillance Assessment under {Scheme} - {zedId}" : $"{level}Non-conformance(s) raised under {Scheme} - {zedId}",
                        NcRaised(row, zedId, rules.Rounds, rules.Days, surveillance), surveillance ? cc : null, ct);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Desktop assessment step saved for {ZedId} {Certification} but the {Kind} mail failed", zedId, certification, kind);
        }
    }

    /// <summary>Email Templates key of each mail (Admin → Email Templates).</summary>
    public static string TemplateKey(Kind kind) => "DesktopAssessment." + kind;

    /// <summary>
    /// 2026-12-04: the acceptance window's mails (<see cref="AgencyAcceptance"/>): the reminders to the agency the unit is allotted to,
    /// and after a lapse the unit's and the ZED team's (the Master Admin's inbox, "ZED team: allotment rejections"). Main and Surveillance.
    /// </summary>
    public async Task SendAcceptanceAsync(Kind kind, string zedId, string certification, AcceptanceMail info, CancellationToken ct)
    {
        try
        {
            var row = (await db.QueryProcMultipleAsync("SP_EMAIL_GET_DETAILS",
                new { ZedId = AssessmentInput.Ansi(zedId, 100), Certification = AssessmentInput.Ansi(certification, 100) }, ct))[0].FirstOrDefault()
                ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            var surveillance = host.System == PortalSystem.Surveillance;
            var cc = surveillance ? await addresses.CopyAsync(EmailAddresses.RegistrationCc, ct) : null;
            var level = Zed.Core.Data.LevelRegistry.NameOf(certification);
            // 2026-12-15 (0179): on Consultancy the window is the Consultant Organisation's, for a handholding milestone.
            var co = host.System == PortalSystem.Consultancy;
            var m = co ? info.Milestone?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? row.Text("NcCount") : null;
            var work = co ? $" for Handholding Support (Milestone {m})" : "";
            var values = new Dictionary<string, object?>
            {
                ["ZedId"] = zedId, ["Certification"] = level, ["UnitName"] = row.UnitName(), ["AgencyId"] = info.AgencyId,
                ["AgencyName"] = info.AgencyName ?? info.AgencyId, ["AllottedOn"] = When(info.AllottedOn), ["DueOn"] = When(info.DueOn),
                ["Days"] = info.Days, ["NewAgency"] = NewAgency(info), ["Milestone"] = m,
            };
            switch (kind)
            {
                case Kind.AcceptReminder:
                case Kind.AcceptLastDay:
                    // The agency the unit is allotted to (the procedure's AgencyEmailId: the current one).
                    await SendAsync(kind, zedId, certification, row.Text("AgencyEmailId"),
                        (kind == Kind.AcceptLastDay ? "Last day to accept or reject the allocation of MSME" : "Reminder: accept or reject the allocation of MSME") +
                        $"{work} under {Scheme} - {zedId}", AcceptReminder(row, zedId, level, info, kind == Kind.AcceptLastDay, m), cc, ct, values);
                    break;
                case Kind.NotAcceptedUnit:
                    await SendAsync(kind, zedId, certification, row.Text("EmailId"),
                        co ? $"Your handholding support (Milestone {m}) is being allotted to another Consultant Organisation under {Scheme} - {zedId}"
                           : $"Your ZED assessment is being allotted to another agency under {Scheme} - {zedId}", NotAcceptedUnit(row, zedId, level, info, m), cc, ct, values);
                    break;
                case Kind.NotAcceptedTeam:
                    await SendAsync(kind, zedId, certification,
                        await addresses.GetAsync(EmailAddresses.ZedTeamInbox, ct) ?? EmailAddresses.LegacyTeamInbox,
                        $"Allocation{work} not accepted within the time limit under {Scheme} - {zedId}", NotAcceptedTeam(row, zedId, level, info, m),
                        await addresses.CopyAsync(EmailAddresses.RegistrationCc, ct), ct, values);
                    break;
                default:
                    log.LogWarning("{Kind} is not an acceptance window mail ({ZedId})", kind, zedId);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Acceptance window step done for {ZedId} {Certification} but the {Kind} mail failed", zedId, certification, kind);
        }
    }

    private static string When(DateTime d) => d.ToString("MMMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    private static string NewAgency(AcceptanceMail info) => info.NewAgencyId is null ? ""
        : string.IsNullOrWhiteSpace(info.NewAgencyName) ? info.NewAgencyId : $"{info.NewAgencyName.Trim()} ({info.NewAgencyId})";

    private async Task SendAsync(Kind kind, string zedId, string certification, string to, string subject, string body, IReadOnlyList<string>? cc, CancellationToken ct,
        IReadOnlyDictionary<string, object?>? values = null)
    {
        if (string.IsNullOrWhiteSpace(to)) return;
        RenderFragment content = b => b.AddMarkupContent(0, body);
        var html = await templates.RenderAsync<EmailLayout>(TemplateKey(kind), new Dictionary<string, object?>
        {
            [nameof(EmailLayout.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
            [nameof(EmailLayout.ChildContent)] = content,
        }, values is not null ? new Dictionary<string, object?>(values) : new Dictionary<string, object?> { ["ZedId"] = zedId, ["Certification"] = Zed.Core.Data.LevelRegistry.NameOf(certification) });
        await email.SendAsync(new EmailMessage(to.Trim(), subject, html, EmailProfiles.Allocation, cc), ct);
    }

    /// <param name="milestone">Consultancy: the handholding milestone (the Consultant Organisation's wording); null elsewhere.</param>
    private string AcceptReminder(IDictionary<string, object?> row, string zedId, string level, AcceptanceMail info, bool lastDay, string? milestone)
    {
        var co = milestone is not null;
        var whose = co ? "organisation" : "agency";
        var work = co ? $"Handholding Support (Milestone {milestone})" : "ZED Assessment";
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, lastDay
            ? $"Today is the last day for your {whose} to accept or reject the MSME unit allocated to you for {work}. The details are as follows:"
            : $"The MSME unit allocated to your {whose} for {work} has not been accepted or rejected yet. The details are as follows:");
        var rows = new List<(string, string?)> { ("MSME ZED ID", zedId), ("Unit Name", row.UnitName()), ("Certification Level", level) };
        if (co) rows.Add(("Milestone", milestone));
        rows.Add(("Allocated on", When(info.AllottedOn)));
        rows.Add(("Accept or reject by", When(info.DueOn)));
        Table(sb, [.. rows]);
        P(sb, $"Please log-in to your account to accept (by allotting {(co ? "a lead consultant" : "an assessor")}) or reject this allocation within the time limit of {info.Days} day{(info.Days == 1 ? "" : "s")}. " +
              $"If it is not accepted or rejected by then, it will be taken back and allotted to another {(co ? "Consultant Organisation" : "agency")}.");
        Button(sb, StaffLogin, "Click here to Login");
        P(sb, "In case of any query, please mail us at: zed.support@qcin.org. Please mention your Agency ID in all your correspondence.");
        Closing(sb);
        return sb.ToString();
    }

    private static string NotAcceptedUnit(IDictionary<string, object?> row, string zedId, string level, AcceptanceMail info, string? milestone)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "Greetings of the day!");
        if (milestone is not null)
        {
            P(sb, $"The Consultant Organisation allocated for your ZED {level} handholding support (Milestone {milestone}) did not take it up within the time limit.");
            P(sb, info.NewAgencyId is not null
                ? "Your handholding support has been allotted to another Consultant Organisation, which will contact you shortly."
                : "The ZED team will allot your handholding support to another Consultant Organisation shortly.");
            Table(sb, ("Unit Name", row.UnitName()), ("ZED ID", zedId), ("Certification Level", level), ("Milestone", milestone));
        }
        else
        {
            P(sb, $"The assessment agency allocated for your ZED {level} assessment did not take it up within the time limit.");
            P(sb, info.NewAgencyId is not null
                ? "Your assessment has been allotted to another assessment agency, which will contact you shortly."
                : "The ZED team will allot your assessment to another assessment agency shortly.");
            Table(sb, ("Unit Name", row.UnitName()), ("ZED ID", zedId), ("Certification Level", level));
        }
        P(sb, "No action is needed from you. In case of any query, please mail us at: zed.support@qcin.org.");
        Closing(sb);
        return sb.ToString();
    }

    private static string NotAcceptedTeam(IDictionary<string, object?> row, string zedId, string level, AcceptanceMail info, string? milestone)
    {
        var co = milestone is not null;
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, $"The allocation below was not accepted or rejected by the {(co ? "Consultant Organisation" : "agency")} within the time limit and has been taken back from it. The details are as follows:");
        var agency = string.IsNullOrWhiteSpace(info.AgencyName) ? info.AgencyId : $"{info.AgencyName.Trim()} ({info.AgencyId})";
        var rows = new List<(string, string?)> { ("MSME ZED ID", zedId), ("Unit Name", row.UnitName()), ("Certification Level", level) };
        if (co) rows.Add(("Milestone", milestone));
        rows.Add((co ? "Consultant Organisation" : "Registered Assessment Agency", agency));
        rows.Add(("Allocated on", When(info.AllottedOn)));
        rows.Add(("Time limit", $"{info.Days} day{(info.Days == 1 ? "" : "s")} (until {When(info.DueOn)})"));
        rows.Add(("Taken back", info.TakenBackBy is null ? "Automatically, when the time limit lapsed" : $"By {info.TakenBackBy}"));
        rows.Add(("Now", info.NewAgencyId is not null ? $"Re-allotted by round robin to {NewAgency(info)}"
            : co ? "Waiting on the Allot Consultancy list for the Master Admin" : "Waiting on the Allot list for the Master Admin"));
        Table(sb, [.. rows]);
        Closing(sb);
        return sb.ToString();
    }

    /// <summary>Consultancy: the Consultant Organisation is told of the milestone allotted to it.</summary>
    private async Task ConsultancyAllottedAsync(IDictionary<string, object?> row, string zedId, string certification, IReadOnlyList<string>? cc, CancellationToken ct)
    {
        var to = row.Text("AgencyEmailId");
        if (string.IsNullOrWhiteSpace(to)) return;
        var milestone = row.Text("NcCount");
        var html = await templates.RenderAsync<ConsultancyAllocationEmail>(new Dictionary<string, object?>
        {
            [nameof(ConsultancyAllocationEmail.ZedId)] = zedId,
            // 2026-12-18 (settings review): the organisation's acceptance window of the level, not "48 hrs".
            [nameof(ConsultancyAllocationEmail.Days)] = await AgencyAcceptance.WindowDaysAsync(db, certification, ct),
            [nameof(ConsultancyAllocationEmail.Milestone)] = milestone,
            [nameof(ConsultancyAllocationEmail.UnitName)] = row.UnitName(),
            [nameof(ConsultancyAllocationEmail.UnitAddress)] = row.Text("Address"),
            [nameof(ConsultancyAllocationEmail.LoginUrl)] = StaffLogin,
            [nameof(ConsultancyAllocationEmail.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
        });
        await email.SendAsync(new EmailMessage(to.Trim(),
            $"Allocation of MSME for Handholding Support (Milestone {milestone}) under {Scheme} - {zedId}", html, EmailProfiles.Allocation, cc), ct);
    }

    private string StaffLogin => portal.Value.PublicBaseUrl.TrimEnd('/') + "/login";
    private string MsmeLogin => portal.Value.PublicBaseUrl.TrimEnd('/') + "/msme/login";

    /// <summary>All allotment placeholders of "Assessment allotted to the agency" (Admin -> Email Templates).</summary>
    public static readonly string[] AllottedToAgencyPlaceholders = ["ZedId", "Certification", "UnitName", "Days"];

    /// <param name="desktop">2026-12-18 (Admin review, F10): the case is certified at the desktop (its own flow, migration 0117).</param>
    private string AgencyAllotted(IDictionary<string, object?> row, string zedId, int days, bool desktop)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "Greetings of the day!");
        P(sb, "An MSME Unit has been allocated to you for ZED Assessment. The details are as follows:");
        Table(sb,
            ("MSME ZED ID", zedId),
            ("Unit Name", row.UnitName()),
            ("Unit Address", row.Text("Address")),
            ("Mode of Assessment", desktop ? "Desktop Verification" : "Desktop or/and Remote/Site Verification"));
        P(sb, $"Please log-in to your account in order to Accept or Reject this allocation within {AgencyAcceptance.DaysText(days)}.");
        Button(sb, StaffLogin, "Click here to Login");
        P(sb, "In case of any query, please mail us at: zed.support@qcin.org. Please mention your Agency ID in all your correspondence.");
        Closing(sb);
        return sb.ToString();
    }

    private string AssessorAllotted(IDictionary<string, object?> row, string zedId)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "Greetings of the day!");
        P(sb, "You have been allocated a Desktop Verification under \"MSME Sustainable (ZED) Certification\" Scheme. The details of the MSME are as follows:");
        Table(sb,
            ("MSME ZED ID", zedId),
            ("Unit Name", row.UnitName()),
            ("Unit Address", row.Text("Address")),
            ("Mode of Assessment", "Desktop Verification"),
            ("Assessor ID", row.Text("AssessorUserId")));
        // 2026-12-18 (settings review): no fixed "within 48 hrs" (no rule holds the assessor to it).
        P(sb, "Please log-in to your account to Accept or Reject this allocation. Sign in with your Assessor ID and your existing ZED password; " +
              "if you do not remember it, use \"Forgot Password\" on the login page.");
        Button(sb, StaffLogin, "Click here to Login");
        Closing(sb);
        return sb.ToString();
    }

    private static string AgencyRejected(IDictionary<string, object?> row, string zedId, string? reason)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "The assessment allocated to this Agency is being returned as rejected. The details are as follows:");
        Table(sb,
            ("MSME ZED ID", zedId),
            ("Unit Name", row.UnitName()),
            ("Registered Assessment Agency Name", row.Text("AgencyName")),
            ("Registered Assessment Agency ID", row.Text("AgencyUserId")),
            ("Reason for Rejection", reason));
        Closing(sb);
        return sb.ToString();
    }

    private static string AssessorRejected(IDictionary<string, object?> row, string zedId, string? reason)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "The assessment allocated to this Assessor is being returned as rejected. The details are as follows:");
        Table(sb,
            ("MSME ZED ID", zedId),
            ("Unit Name", row.UnitName()),
            ("Assessor Name", row.Text("AssessorName")),
            ("Assessor ID", row.Text("AssessorUserId")),
            ("Reason for Rejection", reason));
        Closing(sb);
        return sb.ToString();
    }

    /// <param name="rounds">2026-11-16: the level's NC rounds and <paramref name="days"/> to close them (Admin, migration 0086).</param>
    internal string NcRaised(IDictionary<string, object?> row, string zedId, int rounds, int days, bool surveillance)
    {
        var sb = new StringBuilder();
        P(sb, "Dear Madam/Sir,");
        P(sb, "Greetings of the day!");
        P(sb, "This is with reference to your application for Certification under \"MSME Sustainable (ZED) Certification\" Scheme.");
        P(sb, "After review of the documents, the list of Non-conformance(s) along with the comments of the assessor can be viewed online in your dashboard. " +
              $"You are requested to close all the Non-conformance(s) through the mobile application latest by {row.Text("NcFinalClosureDt")} (NC Closure Date).");
        var n = int.TryParse(row.Text("NcCount"), out var count) ? count : 0;
        var attempt = n switch { 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", 5 => "fifth", _ => null };
        if (attempt is not null && n <= rounds)
        {
            if (n == rounds) attempt += " and last";
            var all = rounds == 1 ? "the 1 attempt" : $"all {rounds} attempts";
            P(sb, $"Note: This is your {attempt} attempt out of total {rounds} attempt{(rounds == 1 ? "" : "s")} to close your Non-conformance(s). All the Non-Conformances ({all}) " +
                  $"must be closed within a period of {days} days from the date of first Non-Conformance raised. In case you are unable to close the " +
                  $"Non-conformance(s) in {(rounds == 1 ? "this attempt" : $"these {rounds} attempts")} or within {days} days, your application for the applied Certification shall stand as Rejected " +
                  "and no Certificate will be awarded.");
        }
        if (surveillance)
        {
            // No MSME accounts on the surveillance portal: the assessor answers the NCs with the unit in the Surveillance app.
            Table(sb, ("Unit Name", row.UnitName()), ("ZED ID", zedId));
            P(sb, "(Remember to use your ZED ID in all future correspondence with the ZED Team at QCI)");
        }
        else
        {
            P(sb, "Your login details are as follows:");
            Table(sb, ("Unit Name", row.UnitName()), ("ZED ID", zedId));
            P(sb, "Sign in with your ZED ID and your existing password. (Remember to use your ZED ID in all future correspondence with the ZED Team at QCI)");
            Button(sb, MsmeLogin, "Go to Login");
        }
        P(sb, "In case of any query, please mail us at: zed.support@qcin.org.");
        Closing(sb);
        return sb.ToString();
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    private static void Table(StringBuilder sb, params (string Label, string? Value)[] rows)
    {
        sb.Append("<table style=\"width: 100%; table-layout: fixed; font-size: 13px;padding: 15px; background: #F0F0F0;\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tbody bgcolor=\"#ffffff\">");
        foreach (var (label, value) in rows)
            sb.Append("<tr><td style=\"border-bottom:2px solid #f0f0f0;padding: 15px; width: 30%; font-size: 13px; text-align: left; padding-right: 20px;\">")
              .Append(E(label))
              .Append("</td><td style=\"border-bottom:2px solid #f0f0f0;font-weight: 700;\">")
              .Append(E(value))
              .Append("</td></tr>");
        sb.Append("</tbody></table>");
    }

    private static void P(StringBuilder sb, string text) =>
        sb.Append("<p style=\"font-size: 13px; margin-bottom: 0;\">").Append(E(text)).Append("</p>");

    private static void Button(StringBuilder sb, string href, string text) =>
        sb.Append("<div style=\"text-align: center; padding: 30px 0;\"><a href=\"").Append(E(href))
          .Append("\" target=\"_blank\" style=\"display: block; margin: 0 auto; width: 300px; line-height: 42px; color: #ffffff; background-color: #45A5AD; text-decoration: none; border-radius: 4px; text-align: center;\">")
          .Append(E(text)).Append("</a></div>");

    private static void Closing(StringBuilder sb) =>
        sb.Append("<p style=\"font-size: 13px; margin-bottom: 0px;\">Thanks and Regards,</p><p style=\"font-size: 13px; margin-bottom: 20px;\">ZED Team</p>");
}
