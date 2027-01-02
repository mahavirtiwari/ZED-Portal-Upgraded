using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using IComponent = Microsoft.AspNetCore.Components.IComponent;
using ParameterAttribute = Microsoft.AspNetCore.Components.ParameterAttribute;
using Microsoft.Data.SqlClient;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.SiteAssessment;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → Email Templates (new in V4): every e-mail of this portal (its Razor templates) and of its database procedures
/// (sent by Zed.Jobs): switch it off, or give it the Admin's own subject and HTML body with {{Placeholder}} fields
/// (<see cref="IEmailTemplateStore"/>, dbo.V4EmailTemplates, migration 0015). Reset goes back to the standard e-mail.
/// </summary>
[Route("api/staff/settings/email-templates")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed partial class EmailTemplatesController(
    IEmailTemplateStore store, IHtmlTemplateRenderer renderer, PortalHost host, Zed.Core.Data.ISqlExecutor db, ILogger<EmailTemplatesController> log)
    : StaffApiController
{
    public const string DbPrefix = "db:";

    /// <summary>The procedures that send mail (dbo.SP_V4_SEND_DBMAIL, migration 0003), per system's database.</summary>
    public static readonly IReadOnlyDictionary<PortalSystem, string[]> DbMailers = new Dictionary<PortalSystem, string[]>
    {
        [PortalSystem.Main] =
        [
            "SP_JOB_TO_SEND_APPLY_FOR_BRONZE_SURVEILLANCE_MAIL", "SP_JOB_TO_SEND_APPLY_FOR_BRONZE_SURVEILLANCE_MAIL_REM1",
            "SP_JOB_TO_SEND_APPLY_FOR_BRONZE_SURVEILLANCE_MAIL_REM2_BACKUP", "SP_JOB_TO_SEND_APPLY_FOR_SECOND_SURVEILLANCE_MAIL",
            "SP_JOB_TO_SEND_APPLY_FOR_SECOND_SURVEILLANCE_MAIL_REM1", "SP_JOB_TO_SEND_APPLY_FOR_SECOND_SURVEILLANCE_MAIL_REM2",
            "SP_JOB_TO_SEND_APPLY_FOR_SECOND_SURVEILLANCE_MAIL_manually", "SP_JOB_TO_SEND_APPLY_FOR_SURVEILLANCE_MAIL",
            "SP_JOB_TO_SEND_APPLY_FOR_SURVEILLANCE_MAIL_REM1", "SP_JOB_TO_SEND_APPLY_FOR_SURVEILLANCE_MAIL_REM2",
            "SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION", "SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION",
            "SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW", "SP_SEND_MAIL_AUTO_ALLOT_AGENCY",   // 2026-12-18 (0251): SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN left out: the portal sends that mail (AllotmentMails, DesktopAssessment.AllottedToAgency)
            "SP_SEND_MAIL_STATUS_COUNTS_AGENCY",   // 2026-12-15: SP_SEND_MAIL_AUTO_REJECT_NC_FROM_PARTIAL_REJECTION left out: the portal sends that mail (StaffMonitoringRejectionEmail.System)
            "SP_V4_LEVEL_SURVEILLANCE_SCHEDULE",
        ],
        [PortalSystem.Consultancy] =
        [
            "SP_SEND_AUTO_MAIL_TO_CONSULTANT_WHEN_CO_REJECT_QC", "SP_SEND_AUTO_MAIL_TO_MSME_FOR_CONSULTANT_REJECTION",
            "SP_SEND_AUTO_MAIL_TO_MSME_FOR_CO_ACCEPT_QC", "SP_SEND_AUTO_MAIL_TO_UNIT_FOR_TECHNOLOGY_UPGRADATIONS",
            "SP_SEND_MAIL_AUTO_ALLOT_CONSULTING_ORGANISATION_TU",
        ],
        [PortalSystem.Surveillance] =
        // The second procedure's name has a space in it (as in the database; the outbox records it so).
        ["SP_SEND_AUTO_MAIL_FOR_AUTO_ALLOT_AGENCY", "SP_SEND_AUTO_MAIL_TO UNIT_FOR_ASSESSOR_ALLOCATION", "SP_SEND_MAIL_AUTO_REJECT_NC_FROM_PARTIAL_REJECTION"],
    };

    /// <summary>
    /// Mails whose text is built in code (inside EmailLayout), and the MSME app's own mails (sent by the mobile host from
    /// the same database, so the same choice applies).
    /// </summary>
    private static readonly (string Key, string Name, string Group, PortalSystem[] Systems, string[] Placeholders)[] OtherMails =
    [
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.AllottedToAgency), "Assessment allotted to the agency", Staff, [PortalSystem.Main, PortalSystem.Surveillance], DesktopAssessmentEmails.AllottedToAgencyPlaceholders),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.AllottedToAssessor), "Desktop verification allotted to the assessor", Staff, [PortalSystem.Main, PortalSystem.Surveillance], ["ZedId", "Certification"]),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.RejectedByAgency), "Allotment rejected by the agency", Staff, [PortalSystem.Main, PortalSystem.Surveillance], ["ZedId", "Certification"]),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.RejectedByAssessor), "Desktop verification rejected by the assessor", Staff, [PortalSystem.Main, PortalSystem.Surveillance], ["ZedId", "Certification"]),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.NcRaised), "Non-conformances raised", General, [PortalSystem.Main, PortalSystem.Surveillance], ["ZedId", "Certification"]),
        // 2026-12-04 (agency acceptance window): the reminders to the agency and the mails when its time limit lapsed; since
        // 2026-12-15 (0179) also Consultancy's, for the Consultant Organisation of a handholding milestone.
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.AcceptReminder), "Acceptance reminder to the agency (after day 1)", Staff, [PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy], DesktopAssessmentEmails.AcceptancePlaceholders),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.AcceptLastDay), "Acceptance reminder to the agency (last day)", Staff, [PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy], DesktopAssessmentEmails.AcceptancePlaceholders),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.NotAcceptedUnit), "Allotment not accepted in time (to the unit)", General, [PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy], DesktopAssessmentEmails.AcceptancePlaceholders),
        (DesktopAssessmentEmails.TemplateKey(DesktopAssessmentEmails.Kind.NotAcceptedTeam), "Allotment not accepted in time (to the ZED team)", Staff, [PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy], DesktopAssessmentEmails.AcceptancePlaceholders),
        (SiteAllotmentEmails.OnsiteUnitKey, "Onsite assessment allotted (to the unit)", General, [PortalSystem.Main], ["ZedId"]),
        (SiteAllotmentEmails.OnsiteAssessorKey, "Onsite assessment allotted (to the assessors)", Staff, [PortalSystem.Main], ["ZedId"]),
        ("MsmeFinancialAssistanceEmail", "Financial assistance applied", App, [PortalSystem.Main], ["EnterpriseName", "ZedId", "PublicBaseUrl"]),
        ("MsmePasswordChangedEmail", "Password changed", App, [PortalSystem.Main], ["UserName", "UserId", "PublicBaseUrl"]),
        ("MsmeResetPasswordEmail", "Reset password", App, [PortalSystem.Main], ["EnterpriseName", "ZedId", "ResetUrl", "ValidMinutes", "PublicBaseUrl"]),
        ("MsmeSubmissionEmail", "Assessment submitted", App, [PortalSystem.Main, PortalSystem.Surveillance], ["EnterpriseName", "ZedId", "Certification", "NcCount", "PublicBaseUrl"]),
        // 2026-12-03 (approved MIS module): the monthly summary to the indicators' owners (sent by Zed.Jobs after the month's snapshot).
        (Zed.Core.Mis.MisMonthlyMail.TemplateKey, "MIS monthly summary to the owners", Mis, MainOnly, Zed.Core.Mis.MisMonthlyMail.Placeholders),
        // 2026-12-05 (MIS owner e-mail links): the monthly link to the owners without a portal login, to enter their own figures.
        (Features.Staff.Mis.MisOwnerLinkMailer.TemplateKey, "MIS monthly link to the owners without a login", Mis, MainOnly, Features.Staff.Mis.MisOwnerLinkMailer.Placeholders),
    ];

    private const string General = "MSME and general", Staff = "Staff and agencies", App = "MSME app";
    /// <summary>2026-11-20 (the user): the incentive mails (FA, TU and the Admin's schemes) kept apart from certification, consultancy and surveillance.</summary>
    public const string Incentives = "Incentives";
    /// <summary>2026-12-03 (Feedback module): the feedback mails (one request per step, ticket received, ticket reply), as the incentives' own group.</summary>
    public const string Feedback = "Feedback";

    /// <summary>2026-12-03 (approved MIS module): the MIS mails in their own group, as the incentive mails.</summary>
    public const string Mis = "MIS";

    /// <summary>2026-12-15 (invoice flow fixes): the monthly invoice mails (submitted, returned, approved) in their own group.</summary>
    public const string Expenditure = "Expenditure";

    private static readonly PortalSystem[] MainOnly = [PortalSystem.Main];

    /// <summary>
    /// The portals whose host sends each Razor template (2026-11-08; the others are every portal). An edit is read from the
    /// sending host's database, so a template is listed only there: e.g. the handholding and surveillance payment mails are
    /// sent by the main host (the MSME pays on main) and edited under ZED Certification.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, PortalSystem[]> TemplateSystems = new Dictionary<string, PortalSystem[]>
    {
        ["ConsultancyCoAllotmentUnitEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyCoAllotmentConsultantEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyCoAllotmentRejectionEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyMilestoneReportEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyMilestoneRejectionEmail"] = [PortalSystem.Consultancy],
        // 2026-12-17: the CO's send-back to the consultants (was a fixed mail).
        ["ConsultancyMilestoneSendBackEmail"] = [PortalSystem.Consultancy],
        // 2026-12-24: the submitted work waiting for the organisation's or the agency's check.
        ["ConsultancyMilestoneSubmittedEmail"] = [PortalSystem.Consultancy],
        ["StaffAssessmentSubmittedEmail"] = [PortalSystem.Main, PortalSystem.Surveillance],
        ["ConsultancyTuAllotAgencyEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyTuAllotDfoEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyTuAllotDfoMsmeEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyTuAgencyRejectedEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyTuRejectedEmail"] = [PortalSystem.Consultancy],
        ["ConsultancyPaymentConfirmationEmail"] = MainOnly,
        // 2026-12-16: the unit accepts or rejects a handholding milestone with an OTP (main sends both mails).
        ["ConsultancyMilestoneOtpEmail"] = MainOnly,
        ["ConsultancyMilestoneRejectedEmail"] = MainOnly,
        // 2026-12-17: the case study is ready when the unit accepts milestone 3 (main sends it; Admin → Case Study Settings switches it).
        ["ConsultancyCaseStudyEmail"] = MainOnly,
        ["ConsultancyAllocationEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        // 2026-11-21: handholding milestone 1 with no eligible organisation (sent by main after the payment; by Consultancy after the
        // staff "update payment status").
        ["ConsultancyNoEligibleCoEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        ["SurveillanceSiteAllotmentUnitEmail"] = [PortalSystem.Surveillance],
        ["SurveillanceSiteAllotmentAssessorEmail"] = [PortalSystem.Surveillance],
        ["StaffPasswordResetMainPortalEmail"] = [PortalSystem.Surveillance],
        ["SurveillancePaymentConfirmationEmail"] = MainOnly,
        ["ContactQueryEmail"] = MainOnly,
        ["EmailChangeOtpEmail"] = MainOnly,
        ["EmailChangedEmail"] = MainOnly,
        ["RegistrationOtpEmail"] = MainOnly,
        ["ResetPasswordEmail"] = MainOnly,
        ["PledgeCertificateEmail"] = MainOnly,
        ["PanCorrectedEmail"] = MainOnly,
        ["PaymentConfirmationEmail"] = MainOnly,
        ["MsmeWebSubmissionEmail"] = MainOnly,
        ["MsmeSchemeFaSubmittedEmail"] = MainOnly,
        ["MsmeSchemeTuSubmittedEmail"] = MainOnly,
        ["StaffBronzeAssessmentEmail"] = MainOnly,
        ["StaffSchemeFaAllotAgencyEmail"] = MainOnly,
        ["StaffSchemeFaAllotAssessorEmail"] = MainOnly,
        ["StaffSchemeFaAgencyRejectedEmail"] = MainOnly,
        ["StaffSchemeFaApprovedEmail"] = MainOnly,
        ["StaffSchemeFaRejectedEmail"] = MainOnly,
        // 2026-11-20: the incentive schemes framework (phases 1–2) runs on main only.
        ["MsmeSchemeSubmittedEmail"] = MainOnly,
        ["MsmeSchemeCorrectionEmail"] = MainOnly,
        ["MsmeSchemeRejectedEmail"] = MainOnly,
        ["MsmeSchemeApprovedEmail"] = MainOnly,
        ["MsmeSchemeVisitDueEmail"] = MainOnly,
        ["MsmeSchemeOnHoldEmail"] = MainOnly,
        ["MsmeSchemeResumedEmail"] = MainOnly,
        ["StaffSchemeAllotAgencyEmail"] = MainOnly,
        ["StaffSchemeAllotAssessorEmail"] = MainOnly,
        ["StaffSchemeOnsiteAllotAgencyEmail"] = MainOnly,
        ["StaffSchemeOnsiteAllotAssessorEmail"] = MainOnly,
        ["StaffSchemeQcDueEmail"] = MainOnly,
        ["StaffSchemeOnsiteSubmittedEmail"] = MainOnly,
        ["StaffSchemeManualAllotEmail"] = MainOnly,
        ["StaffSchemeOnHoldEmail"] = MainOnly,
        ["StaffSchemeReturnedByAssessorEmail"] = MainOnly,
        ["StaffSchemeCorrectionReceivedEmail"] = MainOnly,
        ["StaffSchemeQcSentBackEmail"] = MainOnly,
        ["StaffSchemeOnsiteQcSentBackEmail"] = MainOnly,
        ["StaffMonitoringCertificateEmail"] = [PortalSystem.Main, PortalSystem.Surveillance],
        ["StaffMonitoringRejectionEmail"] = [PortalSystem.Main, PortalSystem.Surveillance],
        // 2026-12-17 (certification test): the send back to the assessor (main and surveillance review it the same way), the unit's
        // desktop-verified mail and the visit date change (main).
        ["StaffDesktopSentBackEmail"] = [PortalSystem.Main, PortalSystem.Surveillance],
        ["StaffSiteSentBackEmail"] = [PortalSystem.Main, PortalSystem.Surveillance],
        ["MsmeDesktopVerifiedEmail"] = MainOnly,
        ["MsmeVisitDateChangedEmail"] = MainOnly,
        ["MsmeRemoteStartedEmail"] = MainOnly,
        ["StaffVisitDateChangedEmail"] = MainOnly,
        ["StaffPartialRejectionEmail"] = MainOnly,
        ["MsmePartialRejectionEmail"] = MainOnly,
        ["StaffAgencyRegisteredEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        ["StaffAssessorRegisteredEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        ["StaffNeftReimbursementEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        // 2026-12-03 (Feedback module): every feedback mail is sent by the main portal (the feedback sweep and Admin -> Feedback).
        ["FeedbackAssessmentRequestEmail"] = MainOnly,
        ["FeedbackCertificateRequestEmail"] = MainOnly,
        ["FeedbackMilestoneRequestEmail"] = MainOnly,
        ["FeedbackSurveillanceRequestEmail"] = MainOnly,
        ["FeedbackIncentiveRequestEmail"] = MainOnly,
        ["FeedbackFormRequestEmail"] = MainOnly,
        // 2026-12-05 (daily overdue mail): each portal sends its own module's digest (its own copy here); the incentive one from main.
        ["StaffSchemeTatOverdueEmail"] = MainOnly,
        // 2026-12-15 (invoice flow fixes): the agencies' invoices on main, the consultant organisations' on Consultancy.
        ["ExpenditureInvoiceSubmittedEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        ["ExpenditureInvoiceReturnedEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
        ["ExpenditureInvoiceApprovedEmail"] = [PortalSystem.Main, PortalSystem.Consultancy],
    };

    /// <summary>Names clearer than the class names (2026-11-08).</summary>
    private static readonly IReadOnlyDictionary<string, string> DisplayNames = new Dictionary<string, string>
    {
        ["StaffBronzeAssessmentEmail"] = "Agency level allocation (a level enabled or disabled)",
        // 2026-12-21 (option B): a single-sector Master Admin stops (or resumes) new cases of its sector for an agency.
        ["StaffSectorStopEmail"] = "Agency sector stop (new cases of one sector stopped or resumed)",
        ["StaffMonitoringRejectionEmail"] = "Rejection confirmed by the agency or the Master Admin (to the unit)",
        ["StaffAssessmentSubmittedEmail"] = "Assessment submitted, waiting for the agency's check (to the assessment agency)",
        ["ConsultancyMilestoneSubmittedEmail"] = "Handholding milestone submitted, waiting for the organisation's check (to the Consultant Organisation)",
        ["StaffDesktopSentBackEmail"] = "Desktop verification sent back (to the desktop assessor)",
        ["StaffSiteSentBackEmail"] = "Site assessment sent back (to the lead assessor)",
        ["MsmeDesktopVerifiedEmail"] = "Desktop verification completed, visit next (to the unit)",
        ["MsmeVisitDateChangedEmail"] = "Visit date changed by the agency (to the unit)",
        ["MsmeRemoteStartedEmail"] = "Remote assessment started: proceed in the app (to the unit)",
        ["StaffVisitDateChangedEmail"] = "Visit date changed by the agency (to the assessors)",
        ["StaffPartialRejectionEmail"] = "Partial rejection: review by a date (to the assessment agency)",
        ["MsmePartialRejectionEmail"] = "Partial rejection: the agency reviews the case (to the unit)",
        ["ConsultancyNoEligibleCoEmail"] = "Handholding milestone 1: no eligible Consultant Organisation (to the ZED team)",
        ["ConsultancyMilestoneOtpEmail"] = "Handholding milestone: OTP to accept or reject (to the unit's contact e-mail)",
        ["ConsultancyMilestoneRejectedEmail"] = "Handholding milestone rejected by the unit (to the Consultant Organisation)",
        ["ConsultancyMilestoneSendBackEmail"] = "Handholding milestone sent back by the Consultant Organisation (to the consultants)",
        ["MsmeSchemeSubmittedEmail"] = "Scheme: application submitted (to the unit)",
        ["MsmeSchemeCorrectionEmail"] = "Scheme: correction needed (to the unit)",
        ["MsmeSchemeRejectedEmail"] = "Scheme: application rejected (to the unit)",
        ["MsmeSchemeApprovedEmail"] = "Scheme: application approved (to the unit)",
        ["MsmeSchemeVisitDueEmail"] = "Scheme: onsite visit due (to the unit)",
        ["MsmeSchemeOnHoldEmail"] = "Scheme: application on hold (to the unit)",
        ["MsmeSchemeResumedEmail"] = "Scheme: application resumed (to the unit)",
        ["StaffSchemeAllotAgencyEmail"] = "Scheme: allotted to the desktop agency",
        ["StaffSchemeAllotAssessorEmail"] = "Scheme: allotted to the desktop verification officer",
        ["StaffSchemeOnsiteAllotAgencyEmail"] = "Scheme: allotted to the onsite agency",
        ["StaffSchemeOnsiteAllotAssessorEmail"] = "Scheme: allotted to the onsite verification officer",
        ["StaffSchemeQcDueEmail"] = "Scheme: recommended, QC due (to the desktop agency)",
        ["StaffSchemeOnsiteSubmittedEmail"] = "Scheme: onsite verification submitted, final QC due (to the onsite agency)",
        ["StaffSchemeManualAllotEmail"] = "Scheme: waiting for the Master Admin's allotment (to the ZED team)",
        ["StaffSchemeOnHoldEmail"] = "Scheme: application on hold (to the ZED team)",
        ["StaffSchemeReturnedByAssessorEmail"] = "Scheme: returned by the verification officer (to the desktop agency)",
        ["StaffSchemeCorrectionReceivedEmail"] = "Scheme: correction received (to the desktop verification officer)",
        ["StaffSchemeQcSentBackEmail"] = "Scheme: sent back from QC (to the desktop verification officer)",
        ["StaffSchemeOnsiteQcSentBackEmail"] = "Scheme: sent back from the onsite QC (to the onsite verification officer)",
        ["StaffLoginDetailsEmail"] = "Login details: new login (staff, NEFT Admin, MSME DFO, Dashboard Admin)",
        ["PasswordChangedEmail"] = "Password changed: staff",
        ["FeedbackAssessmentRequestEmail"] = "Feedback request: assessment completed (to the unit)",
        ["FeedbackCertificateRequestEmail"] = "Feedback request: certificate issued (to the unit)",
        ["FeedbackMilestoneRequestEmail"] = "Feedback request: handholding milestone completed (to the unit)",
        ["FeedbackSurveillanceRequestEmail"] = "Feedback request: surveillance done (to the unit)",
        ["FeedbackIncentiveRequestEmail"] = "Feedback request: incentive paid (to the unit)",
        ["FeedbackFormRequestEmail"] = "Feedback request: a feedback form the Admin added (to the unit)",
        ["StaffTatOverdueEmail"] = "Daily overdue mail: cases past the TAT (to each agency, assessor, organisation or consultant holding them)",
        ["StaffSchemeTatOverdueEmail"] = "Scheme: daily overdue mail, applications past the incentive TAT (to each agency or verification officer)",
        // 2026-12-14 (the user: follow-ups on quality observations): a template per step, sent by every portal (agency or consultant organisation).
        ["StaffQualityObservationEmail"] = "Quality observation raised (to whom it is about: the agency or assessor, consultant organisation or consultant)",
        ["StaffQualityObservationFollowUpEmail"] = "Quality observation follow-up (to whom it is about: the agency or assessor, consultant organisation or consultant)",
        ["ExpenditureInvoiceSubmittedEmail"] = "Monthly invoice uploaded (to the master admin who manages the agency or consultant organisation)",
        ["ExpenditureInvoiceReturnedEmail"] = "Monthly invoice returned (to the agency or consultant organisation)",
        ["ExpenditureInvoiceApprovedEmail"] = "Monthly invoice approved (to the agency or consultant organisation)",
    };

    /// <summary>
    /// The cases of a template that are their own entries (2026-11-08, <see cref="Templates.EmailTemplateVariants"/>): key, name,
    /// the Razor template, and its portals (null = those of the template).
    /// </summary>
    private static readonly (string Key, string Name, Type Component, PortalSystem[]? Systems)[] Variants =
    [
        (Templates.EmailTemplateVariants.LoginDetailsReset, "Login details: new password or link sent again", typeof(Templates.StaffLoginDetailsEmail), null),
        (Templates.EmailTemplateVariants.LoginDetailsSubUser, "Login details: sub-user", typeof(Templates.StaffLoginDetailsEmail), null),
        (Templates.EmailTemplateVariants.PasswordChangedMsme, "Password changed: MSME", typeof(Templates.PasswordChangedEmail), MainOnly),
        // 2026-12-15 (the user): the rejection the system sends when the agency did not review a partial rejection in time (main only).
        (Templates.EmailTemplateVariants.RejectionBySystem, "Rejection by the system: partial rejection not reviewed in time (to the unit)",
            typeof(Templates.StaffMonitoringRejectionEmail), MainOnly),
    ];

    /// <summary>
    /// The fields a database mail offers (2026-11-08): its recipients, and the ZED ID its subject or text names. The rest of
    /// the text is the procedure's own ({{StandardBody}}).
    /// </summary>
    public static readonly string[] DbPlaceholders = ["To", "ZedId"];

    /// <summary>The last mail of a database procedure, for the editor (what {{StandardBody}} looks like).</summary>
    public sealed record ExampleMail(string? Subject, string? BodyHtml, DateTime? CreatedAt);

    internal const string ExampleSql =
        "SELECT TOP (1) Subject, Body, BodyFormat, CreatedAt FROM dbo.V4MailOutbox WHERE Source = @Source ORDER BY Id DESC;";

    private sealed class ExampleRow
    {
        public string? Subject { get; init; }
        public string? Body { get; init; }
        public string? BodyFormat { get; init; }
        public DateTime? CreatedAt { get; init; }
    }

    /// <summary>Fields never offered in a subject: a password or a one-time link must not be in a subject line.</summary>
    private static readonly HashSet<string> NotInSubject = new(StringComparer.OrdinalIgnoreCase) { "Password", "SetPasswordUrl", "ResetUrl", "Otp" };

    /// <summary>Razor components that are parts of other e-mails, not e-mails.</summary>
    private static readonly HashSet<string> NotEmails = ["EmailLayout", "StaffSchemeDetailTable", "ConsultancyCoAllotmentDates", "StaffSetPasswordNote", "FeedbackButton", "TatOverdueTable", "_Imports"];

    public sealed record TemplateItem(string Key, string Name, string Group, bool Database, bool Enabled, bool Customised, string? Subject,
        IReadOnlyList<string> Placeholders, string? UpdatedBy, DateTime? UpdatedOn);

    public sealed record TemplateDetails(TemplateItem Item, string BodyHtml, bool StandardBody)
    {
        /// <summary>Database mails: the procedure's last mail (2026-11-08); null when none was sent yet.</summary>
        public ExampleMail? Example { get; init; }
    }

    public sealed record TemplateRequest(bool Enabled, string? Subject, string? BodyHtml);

    [HttpGet]
    public async Task<IReadOnlyList<TemplateItem>> List(CancellationToken ct)
    {
        var saved = (await store.ListAsync(ct)).ToDictionary(o => o.TemplateKey, StringComparer.OrdinalIgnoreCase);
        return Catalogue().Select(c => Item(c, saved.GetValueOrDefault(c.Key))).ToList();
    }

    [HttpGet("{key}")]
    public async Task<ActionResult<TemplateDetails>> Get(string key, CancellationToken ct)
    {
        if (Catalogue().FirstOrDefault(c => c.Key == key) is not { } c) return NotFound();
        var saved = await store.GetAsync(key, ct);
        var custom = saved?.BodyHtml is { Length: > 0 };
        return new TemplateDetails(Item(c, saved), custom ? saved!.BodyHtml! : await DefaultBodyAsync(c), !custom)
        {
            Example = c.Database ? await ExampleAsync(c.Key[DbPrefix.Length..], ct) : null,
        };
    }

    private async Task<ExampleMail?> ExampleAsync(string procedure, CancellationToken ct)
    {
        try
        {
            if ((await db.QuerySqlAsync<ExampleRow>(ExampleSql, new { Source = procedure }, ct)).FirstOrDefault() is not { } r) return null;
            var html = string.Equals(r.BodyFormat, "HTML", StringComparison.OrdinalIgnoreCase)
                ? r.Body
                : "<pre style=\"font-family: inherit; white-space: pre-wrap\">" + System.Net.WebUtility.HtmlEncode(r.Body ?? "") + "</pre>";
            // Shown in the editor's preview frame: scripts are taken out as for an edit.
            return new ExampleMail(r.Subject, html is null ? null : ScriptPattern().Replace(html, "<!-- -->"), r.CreatedAt);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            log.LogInformation(ex, "No example of the database mail {Procedure}", procedure);
            return null;
        }
    }

    [HttpPut("{key}")]
    public async Task<ActionResult<MessageResponse>> Save(string key, TemplateRequest req, CancellationToken ct)
    {
        if (Catalogue().FirstOrDefault(c => c.Key == key) is not { } c) return NotFound();
        if (req.Subject is { Length: > 400 }) return this.Problem400("The subject can have at most 400 characters.");
        if (req.BodyHtml is { Length: > 200_000 }) return this.Problem400("The e-mail text is too long.");
        var known = c.Placeholders.Concat([EmailPlaceholders.StandardBody, EmailPlaceholders.StandardSubject]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = EmailPlaceholders.Used(req.Subject).Concat(EmailPlaceholders.Used(req.BodyHtml)).FirstOrDefault(p => !known.Contains(p));
        if (unknown is not null) return this.Problem400($"{{{{{unknown}}}}} is not a field of this e-mail.");
        if (EmailPlaceholders.Used(req.Subject).FirstOrDefault(NotInSubject.Contains) is { } secret)
            return this.Problem400($"{{{{{secret}}}}} cannot be used in the subject.");
        if (req.BodyHtml is { } body && ScriptPattern().IsMatch(body)) return this.Problem400("Scripts are not allowed in e-mails.");

        // The standard body as it was offered is not stored: only a changed body is.
        // 2026-12-13 (Admin audit follow-up): a database mail's editor starts from {{StandardBody}}, its standard body too.
        var standard = await DefaultBodyAsync(c);
        var bodyToSave = string.IsNullOrWhiteSpace(req.BodyHtml) || req.BodyHtml.Trim() == standard.Trim() ? null : req.BodyHtml;
        // The standard e-mail, sent, is the standard state: removed as Reset does, not stored as "Changed by Admin".
        if (bodyToSave is null && req.Enabled && string.IsNullOrWhiteSpace(req.Subject)) return await Reset(key, ct);
        try
        {
            await store.SaveAsync(key, req.Enabled, req.Subject, bodyToSave, UserId, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            // 2026-12-13 (Admin audit follow-up): a clear answer, not a generic 500.
            log.LogError(ex, "Could not save the e-mail template {Key}", key);
            return this.Problem400("The e-mail template could not be saved (database error). Please try again, or report it with the time.");
        }
        log.LogInformation("E-mail template {Key} saved by {UserId}: enabled {Enabled}, own subject {Subject}, own body {Body}",
            key, UserId, req.Enabled, !string.IsNullOrWhiteSpace(req.Subject), bodyToSave is not null);
        return new MessageResponse(req.Enabled ? "E-mail template saved." : "E-mail template saved. This e-mail will not be sent.");
    }

    [HttpDelete("{key}")]
    public async Task<ActionResult<MessageResponse>> Reset(string key, CancellationToken ct)
    {
        if (Catalogue().All(c => c.Key != key)) return NotFound();
        try
        {
            await store.ResetAsync(key, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "Could not reset the e-mail template {Key} (is migration 0015 applied?)", key);
            return this.Problem400("The template could not be reset. Please ask the administrator to apply database migration 0015.");
        }
        log.LogInformation("E-mail template {Key} reset to the standard e-mail by {UserId}", key, UserId);
        return new MessageResponse("The standard e-mail is used again.");
    }

    private sealed record Entry(string Key, string Name, string Group, bool Database, string[] Placeholders, Type? Component);

    private IReadOnlyList<Entry> Catalogue()
    {
        var portal = typeof(EmailTemplatesController).Assembly.GetTypes()
            .Where(t => t.Namespace == "Zed.Portal.Templates" && typeof(IComponent).IsAssignableFrom(t) && !t.IsAbstract && !NotEmails.Contains(t.Name))
            .Where(t => !TemplateSystems.TryGetValue(t.Name, out var systems) || systems.Contains(host.System))
            .Select(t => new Entry(t.Name, DisplayNames.GetValueOrDefault(t.Name) ?? Words(t.Name.EndsWith("Email", StringComparison.Ordinal) ? t.Name[..^5] : t.Name), GroupOf(t.Name), false,
                // A list (e.g. payment lines) cannot be a {{field}}.
                Parameters(t).Where(p => p.PropertyType == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType)).Select(p => p.Name).ToArray(), t))
            .Concat(OtherMails.Where(m => m.Systems.Contains(host.System)).Select(m => new Entry(m.Key, m.Name, m.Group, false, m.Placeholders, null)))
            .Concat(Variants
                .Where(v => (v.Systems ?? TemplateSystems.GetValueOrDefault(v.Component.Name) ?? [host.System]).Contains(host.System))
                .Select(v => new Entry(v.Key, v.Name, GroupOf(v.Component.Name), false,
                    Parameters(v.Component).Where(p => p.PropertyType == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType)).Select(p => p.Name).ToArray(),
                    v.Component)));
        var database = DbMailers.GetValueOrDefault(host.System, []).Select(p =>
            new Entry(DbPrefix + p, Words(p.Replace("SP_", "", StringComparison.Ordinal).Replace('_', ' ').ToLowerInvariant()), "Database mails", true, DbPlaceholders, null));
        return portal.OrderBy(e => e.Group).ThenBy(e => e.Name).Concat(database).ToList();
    }

    private static TemplateItem Item(Entry c, EmailTemplateOverride? saved) =>
        new(c.Key, c.Name, c.Group, c.Database, saved?.Enabled ?? true, saved is not null, saved?.Subject,
            [.. c.Placeholders, EmailPlaceholders.StandardSubject, EmailPlaceholders.StandardBody],
            saved?.UpdatedBy, saved?.UpdatedOn);

    /// <summary>
    /// The text to start editing from: the standard e-mail rendered with {{Placeholder}} in place of each text field, or
    /// {{StandardBody}} where that is not possible (database mails, mails built in code, the app's mails, templates that
    /// need lists or tables).
    /// </summary>
    private async Task<string> DefaultBodyAsync(Entry c)
    {
        if (c.Component is null || renderer is not HtmlTemplateRenderer html) return "{{" + EmailPlaceholders.StandardBody + "}}";
        // A template with variants (yes/no, a number, a list, or a password vs a set-password link) starts from {{StandardBody}}:
        // drawn with placeholders it would keep one variant only, and a saved edit would lose the others (2026-11-08).
        var parameters = Parameters(c.Component).ToList();
        if (parameters.Any(p => p.PropertyType != typeof(string)) || parameters.Any(p => p.Name == "SetPasswordUrl"))
            return "{{" + EmailPlaceholders.StandardBody + "}}";
        var values = new Dictionary<string, object?>();
        foreach (var p in Parameters(c.Component))
            values[p.Name] = p.PropertyType == typeof(string) ? "{{" + p.Name + "}}" : p.PropertyType.IsValueType ? Activator.CreateInstance(p.PropertyType) : null;
        try
        {
            var method = typeof(HtmlTemplateRenderer).GetMethod(nameof(HtmlTemplateRenderer.RenderStandardAsync))!.MakeGenericMethod(c.Component);
            return await (Task<string>)method.Invoke(html, [values])!;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogInformation(ex, "Template {Key} cannot be drawn with placeholders; the editor starts from {{{{StandardBody}}}}", c.Key);
            return "{{" + EmailPlaceholders.StandardBody + "}}";
        }
    }

    private static IEnumerable<PropertyInfo> Parameters(Type component) =>
        component.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetCustomAttribute<ParameterAttribute>() is not null);

    /// <summary>An incentive mail: the schemes' (Msme/StaffScheme*: FA, the Admin's schemes), the consultancy portal's TU and the NEFT payment.</summary>
    public static bool IsIncentive(string name) =>
        name.Contains("Scheme", StringComparison.Ordinal) || name.StartsWith("ConsultancyTu", StringComparison.Ordinal) || name == "StaffNeftReimbursementEmail";

    /// <summary>A feedback mail (2026-12-03): the Feedback* templates.</summary>
    public static bool IsFeedback(string name) => name.StartsWith("Feedback", StringComparison.Ordinal);

    private static string GroupOf(string name) =>
        IsFeedback(name) ? Feedback
        : name.StartsWith("Expenditure", StringComparison.Ordinal) ? Expenditure
        : IsIncentive(name) ? Incentives
        : name.StartsWith("Consultancy", StringComparison.Ordinal) ? "Handholding (consultancy)"
        : name.StartsWith("Surveillance", StringComparison.Ordinal) ? "Surveillance"
        : name.StartsWith("Staff", StringComparison.Ordinal) ? Staff
        : General;

    private static string Words(string name)
    {
        var s = WordBreak().Replace(name, " $1").Trim();
        return s.Length == 0 ? name : char.ToUpperInvariant(s[0]) + s[1..];
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")] private static partial Regex WordBreak();

    [GeneratedRegex(@"<\s*script|javascript:|\son[a-z]+\s*=", RegexOptions.IgnoreCase)] private static partial Regex ScriptPattern();
}
