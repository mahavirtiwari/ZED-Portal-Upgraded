using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Users;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Quality;

/// <summary>
/// 2026-11-16 (approved): the Master Admin's and its operation admins' quality observations on an assessment (desktop,
/// remote / onsite, NC rounds, after certification, handholding milestones), the assessment agency's replies, close and
/// reopen, with the full time history (<see cref="QualityObservations"/>), and the dashboard that ranks the agencies and
/// assessors. An operation admin needs the "Quality observations" screen and stays within its states and agencies
/// (<see cref="ScopeAccessFilter"/>, <see cref="ScopeFilter"/>). The assessor sees the observations about its own work,
/// read-only; the MSME never sees them. Major / critical ones hold the agency's final submit and any rejection until the ZED team closes them.
/// </summary>
[Route("api/staff/quality-observations")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class QualityObservationsController(
    ISqlExecutor db,
    PortalHost host,
    IEmailSender email,
    IPortalSettings settings,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    ILogger<QualityObservationsController> log) : StaffApiController
{
    public sealed record UnitView(bool CanRaise, bool CanRespond, bool CanClose, IReadOnlyList<QualityObservations.Observation> Items)
    {
        /// <summary>
        /// 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]… If I have selected agency, it will go to
        /// agency only"): the observations this login may reply to (<see cref="MayReply"/>); the others it reads only.
        /// </summary>
        public IReadOnlyList<long> ReplyIds { get; init; } = [];

        /// <summary>2026-11-17: the Admin's reasons in use on this portal, each with its severity (Admin → Observation reasons).</summary>
        public IReadOnlyList<ReasonOption> Reasons { get; init; } = [];

        /// <summary>
        /// 2026-12-22 (the user: "inside panel, please also add name of assessment agency and assessors"): who is on the case, for the side
        /// panel's case card; null for a login that may not see names.
        /// </summary>
        public CasePeople? People { get; init; }
    }

    /// <summary>The case's agency (consultant organisation) and its assessors (consultants), each with its part.</summary>
    /// <param name="Flow">The case's flow (Desktop, DesktopRemote, DesktopOnsite, Remote, Onsite; null on Consultancy).</param>
    public sealed record CasePeople(CasePerson? Agency, IReadOnlyList<CasePerson> Assessors, string? Flow);

    /// <param name="Part">Agency, Desktop, Lead or Co (the lead of a remote case assesses remotely).</param>
    public sealed record CasePerson(string Part, string UserId, string? Name);

    public sealed record ReasonOption(string Id, string Text, string Severity);

    /// <param name="Category">The reason's key (or its wording); the severity is the reason's (2026-11-17, the user).</param>
    public sealed record RaiseRequest(string? RefType, string? RefId, string? RefLabel, string? Category, string? About, string? Text);

    public sealed record TextRequest(string? Text);

    /// <param name="CanRespond">2026-12-14: the agency (or its sub-user) replies on the list page; an assessor only reads.</param>
    /// <param name="Units">2026-12-14 (the user: one row per unit with an Observations button): the unit (plant) name of each ZED ID.</param>
    /// <param name="Cases">2026-12-22 (the user: "I am not able to see the assessment detail of the listed case"): each case of the list
    /// ("ZEDID|Level") with its flow, status and the details pages this login may open (<see cref="QualityCaseLinks"/>).</param>
    public sealed record ListView(IReadOnlyList<QualityObservations.Observation> Items, bool CanClose, bool CanRespond = false,
        IReadOnlyDictionary<string, string>? Units = null, IReadOnlyDictionary<string, QualityCaseLinks.CaseDetails>? Cases = null)
    {
        /// <summary>2026-12-22: the observations of the list this login may reply to (<see cref="MayReply"/>).</summary>
        public IReadOnlyList<long> ReplyIds { get; init; } = [];
    }

    public sealed record DashboardView(
        IReadOnlyList<QualityObservations.Standing> Agencies, IReadOnlyList<QualityObservations.Standing> Assessors,
        int Total, int Open, int Responded, int Closed, double? AvgReplyHours, double? AvgCloseHours,
        IReadOnlyList<CategoryCount> Categories);

    public sealed record CategoryCount(string Category, int Total, int Major);

    private bool IsMaster => RoleId == (int)UserRole.MasterAdmin;

    /// <summary>2026-12-22: what a sub-user of an agency (consultant organisation) is told when it tries to reply.</summary>
    public const string SubUserNoReply = "Only the agency's own login can reply to the ZED team's observations. Sub-users can read them only.";
    public const string SubUserNoReplyConsultancy = "Only the consultant organisation's own login can reply to the ZED team's observations. Sub-users can read them only.";

    /// <summary>2026-12-22: an observation about an assessor (consultant) is answered by that assessor; one about the agency by the agency.</summary>
    public const string AboutAssessorNoReply = "This observation is about an assessor. Only that assessor can reply to it.";
    public const string AboutConsultantNoReply = "This observation is about a consultant. Only that consultant can reply to it.";
    public const string AboutAgencyNoReply = "This observation is about the agency. Only the agency can reply to it.";
    public const string AboutOrganisationNoReply = "This observation is about the consultant organisation. Only the organisation can reply to it.";
    public const string NotYoursNoReply = "This observation is about another assessor. Only that assessor can reply to it.";
    public const string NotYoursNoReplyConsultancy = "This observation is about another consultant. Only that consultant can reply to it.";

    /// <summary>An observation is about the agency (consultant organisation) when "About" says so (or, for an old row, says nothing).</summary>
    private static bool AboutAgency(string? about) => string.IsNullOrWhiteSpace(about) || Same(about, "Agency");

    /// <summary>
    /// 2026-12-22 (the user): who replies follows the "About" chosen when the observation was raised. About the agency: the agency's own
    /// login (never a sub-user). About an assessor (Desktop, Lead, Co; a consultant on the Consultancy portal): that assessor only. The
    /// Master Admin follows up and closes; everyone else reads.
    /// </summary>
    private bool MayReply(string? about, string? aboutUserId, string? agencyId) => (UserRole)RoleId switch
    {
        UserRole.Agency => !CurrentUser.IsSubUser && AboutAgency(about) && Same(agencyId, UserId),
        UserRole.DesktopAssessor => !AboutAgency(about) && Same(aboutUserId, UserId),
        _ => false,
    };

    /// <summary>Who may reply to an observation, as a login may be told.</summary>
    private bool CanReplyAtAll => RoleId == (int)UserRole.DesktopAssessor || (RoleId == (int)UserRole.Agency && !CurrentUser.IsSubUser);
    private bool Milestones => host.System == PortalSystem.Consultancy;
    private string By => CurrentUser.IsSubUser ? CurrentUser.ActingUserId! : UserId;
    private string ByName => (CurrentUser.IsSubUser ? CurrentUser.ActingUserName : CurrentUser.UserName) ?? By;

    // ------------------------------------------------------------------ one unit

    [HttpGet("{zedId}/{certification}")]
    public async Task<ActionResult<UnitView>> Unit(string zedId, string certification, CancellationToken ct)
    {
        var (level, record, error) = await RecordAsync(zedId, certification, ct);
        if (error is not null) return error;
        var rows = await db.QuerySqlAsync<QualityObservations.Row>(QualityObservations.UnitSql, Args(zedId, level!), ct);
        var items = QualityObservations.Build(rows, await NamesAsync(rows, ct));
        // An assessor sees what is about its own work.
        if (RoleId == (int)UserRole.DesktopAssessor)
            items = items.Where(o => o.About != "Agency" && string.Equals(o.AboutUserId, UserId, StringComparison.OrdinalIgnoreCase)).ToList();
        // 2026-12-14 (an agency sub-user scoped to Kerala got "Not Found" replying on a Tripura case): the reply box only where the reply
        // is allowed, the login's scope included (as Respond checks).
        // 2026-12-22 (the user: "Sub-users of any assessment agency or consultant organization cannot reply"): the agency's own login only.
        // 2026-12-22 (the user: an assessor replies too, following the observation's "About"): the observations this login may answer.
        var replier = CanReplyAtAll && (RoleId != (int)UserRole.Agency || Same(record!.CertificationBodyUserId, UserId))
            && await ScopeFilter.AllowsAsync(HttpContext, zedId, level, ct);
        var replyIds = replier ? items.Where(o => MayReply(o.About, o.AboutUserId, o.AgencyId)).Select(o => o.Id).ToList() : [];
        var reasons = IsMaster
            ? (await ObservationReasons.LoadAsync(settings, Milestones, ct, HttpContext.RequestServices.GetService<Zed.Core.Maintenance.IMainSettings>())).Where(r => r.Active).Select(r => new ReasonOption(r.Id, r.Text, r.Severity)).ToList()
            : [];
        return new UnitView(IsMaster, replier, IsMaster, items) { Reasons = reasons, ReplyIds = replyIds, People = await PeopleAsync(record!, level!, ct) };
    }

    [HttpPost("{zedId}/{certification}")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Raise(string zedId, string certification, RaiseRequest req, CancellationToken ct)
    {
        var (level, record, error) = await RecordAsync(zedId, certification, ct);
        if (error is not null) return error;
        var text = AssessmentInput.Text(req.Text);
        if (text is null) return this.Problem400("Please write the observation.");
        if (text.Length > QualityObservations.MaxText) return this.Problem400($"The observation can be up to {QualityObservations.MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(text, "text") is { } unsaved) return this.Problem400(unsaved);
        if (ObservationReasons.Find(await ObservationReasons.LoadAsync(settings, Milestones, ct, HttpContext.RequestServices.GetService<Zed.Core.Maintenance.IMainSettings>()), req.Category) is not { } reason)
            return this.Problem400("Please choose the reason.");
        var (category, severity) = (reason.Text, reason.Severity);
        if (Pick(req.About, QualityObservations.Abouts) is not { } about) return this.Problem400("Please choose whom the observation is about.");
        var refType = Pick(req.RefType ?? "Overall", QualityObservations.RefTypes);
        if (refType is null) return this.Problem400("Invalid item.");
        var refId = Short(req.RefId, 100);
        var refLabel = Short(req.RefLabel, 300);
        if (refType == "Section")
        {
            // 2026-12-03: a section by its code (as the pages know it); its wording defaults to the code.
            refId = Pick(req.RefId, QualityObservations.Sections);
            if (refId is null) return this.Problem400("Invalid item.");
            refLabel ??= refId;
        }
        var aboutUser = QualityObservations.AboutUserOf(record!, about);
        var (agencyWord, assessorWord) = Milestones ? ("consultant organisation", "consultant") : ("agency", "assessor");
        if (string.IsNullOrWhiteSpace(aboutUser))
            return this.Problem400(about == "Agency" ? $"No {agencyWord} is allotted yet." : $"No such {assessorWord} is allotted to this {(Milestones ? "milestone" : "assessment")}.");
        var agencyId = record!.CertificationBodyUserId?.Trim();
        if (string.IsNullOrWhiteSpace(agencyId)) return this.Problem400($"No {agencyWord} is allotted yet.");

        var id = (await db.QuerySqlAsync<long>(QualityObservations.InsertSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level!), Text = AssessmentInput.Ansi(text, 5000),
            Type = QualityObservations.ObservationType, Status = QualityObservations.Open, ParentId = (int?)null, Round = record.Nc,
            Stage = QualityObservations.StageOf(record, Milestones), RefType = refType, RefId = refId,
            RefLabel = refLabel, Category = category, Severity = severity, About = about, AboutUserId = aboutUser, AgencyId = agencyId,
            By, ByName = Short(ByName, 150),
        }, ct)).First();
        await StepAsync(id, zedId, level!, QualityObservations.Raised, null, ct);
        await HistoryAsync(zedId, level!, $"Quality observation ({severity}, {category}) raised by {ByName}", ct);
        log.LogInformation("{By} raised quality observation {Id} ({Severity}) on {ZedId} {Level}", By, id, severity, zedId, level);

        // 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]"): the mail goes to whom it is about.
        var mailed = await MailAboutAsync(about, aboutUser!, zedId, level!, severity, category, refLabel, text, null, ct);
        return new MessageResponse(mailed ? $"Observation raised. The {Whom(about)} has been mailed." : "Observation raised.");
    }

    [HttpPost("items/{id:long}/respond")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> Respond(long id, TextRequest req, CancellationToken ct)
    {
        var (row, error) = await ObservationAsync(id, ct);
        if (error is not null) return error;
        if (RoleId == (int)UserRole.Agency)
        {
            if (!Same(row!.QoAgencyId, UserId)) return NotFound();
            // 2026-12-22 (the user: "Sub-users of any assessment agency or consultant organization cannot reply. Only the main agency…"): a
            // sub-user reads the observations only, on every portal.
            if (CurrentUser.IsSubUser)
                return Problem(title: Milestones ? SubUserNoReplyConsultancy : SubUserNoReply, statusCode: StatusCodes.Status403Forbidden);
            // 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]"): the agency reads that one only.
            if (!AboutAgency(row.QoAbout))
                return Problem(title: Milestones ? AboutConsultantNoReply : AboutAssessorNoReply, statusCode: StatusCodes.Status403Forbidden);
        }
        else if (!MayReply(row!.QoAbout, row.QoAboutUserId, row.QoAgencyId))
            return Problem(title: AboutAgency(row.QoAbout) ? (Milestones ? AboutOrganisationNoReply : AboutAgencyNoReply)
                : Milestones ? NotYoursNoReplyConsultancy : NotYoursNoReply, statusCode: StatusCodes.Status403Forbidden);
        // 2026-11-27 (permissions review): an agency sub-user with its own states replies only on its units, as Close / Reopen check.
        if (!await ScopeFilter.AllowsAsync(HttpContext, row.ZedId, row.Certification, ct)) return NotFound();
        if (row.QoStatus == QualityObservations.Closed) return this.Problem400("This observation is closed.");
        var text = AssessmentInput.Text(req.Text);
        if (text is null) return this.Problem400("Please write your reply.");
        if (text.Length > QualityObservations.MaxText) return this.Problem400($"The reply can be up to {QualityObservations.MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(text, "text") is { } unsaved) return this.Problem400(unsaved);
        await db.ExecuteSqlAsync(QualityObservations.StatusSql, new { Id = id, Status = QualityObservations.Responded }, ct);
        await StepAsync(id, row.ZedId!, row.Certification!, QualityObservations.Responded, text, ct);
        var replier = RoleId == (int)UserRole.Agency ? (Milestones ? "Consultant organisation" : "Agency") : Milestones ? "Consultant" : "Assessor";
        await HistoryAsync(row.ZedId!, row.Certification!, $"{replier} replied to a quality observation ({ByName})", ct);
        return new MessageResponse("Reply sent.");
    }

    /// <summary>
    /// 2026-12-14 (the user: no reply from the agency, or the reply is not enough: "There could be two, three follow-ups also, and maybe it
    /// will remain open. In place of close"): the ZED team's follow-up. The observation stays (or goes back to) Open, waiting for the
    /// agency's reply again, the follow-up is a step of its history, and the agency is mailed (Email Templates: Quality observation
    /// follow-up). Any number of rounds; Close ends it.
    /// </summary>
    [HttpPost("items/{id:long}/follow-up")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> FollowUp(long id, TextRequest req, CancellationToken ct)
    {
        var (row, error) = await ObservationAsync(id, ct);
        if (error is not null) return error;
        if (!await ScopeFilter.AllowsAsync(HttpContext, row!.ZedId, row.Certification, ct)) return NotFound();
        if (row.QoStatus == QualityObservations.Closed) return this.Problem400("This observation is closed. Reopen it first.");
        var text = AssessmentInput.Text(req.Text);
        if (text is null) return this.Problem400("Please write the follow-up.");
        if (text.Length > QualityObservations.MaxText) return this.Problem400($"The follow-up can be up to {QualityObservations.MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(text, "text") is { } unsaved) return this.Problem400(unsaved);
        var rows = await db.QuerySqlAsync<QualityObservations.Row>(QualityObservations.UnitSql, Args(row.ZedId!.Trim(), row.Certification!.Trim()), ct);
        var steps = rows.Where(r => r.AssessmentType == QualityObservations.EventType && r.QoParentId == id).ToList();
        var round = steps.Count(r => r.QoStatus == QualityObservations.FollowUp) + 1;
        var lastReply = steps.Where(r => r.QoStatus == QualityObservations.Responded).OrderBy(r => r.At).ThenBy(r => r.Id).LastOrDefault()?.Text;

        await db.ExecuteSqlAsync(QualityObservations.StatusSql, new { Id = id, Status = QualityObservations.Open }, ct);
        await StepAsync(id, row.ZedId!, row.Certification!, QualityObservations.FollowUp, text, ct);
        await HistoryAsync(row.ZedId!, row.Certification!, $"Quality observation follow-up {round} sent by {ByName}", ct);
        log.LogInformation("{By} sent follow-up {Round} on quality observation {Id}", By, round, id);

        // 2026-12-22: the follow-up goes to whom the observation is about (the agency, or that assessor).
        var to = AboutAgency(row.QoAbout) ? row.QoAgencyId : row.QoAboutUserId;
        var mailed = !string.IsNullOrWhiteSpace(to) && await MailAboutAsync(row.QoAbout, to!.Trim(), row.ZedId!.Trim(), row.Certification!.Trim(),
            row.QoSeverity ?? "", row.QoCategory ?? "", row.QoRefLabel, text, new FollowUpMail(round, row.Text ?? "", lastReply), ct);
        return new MessageResponse(mailed ? $"Follow-up sent. The {Whom(row.QoAbout)} has been mailed." : "Follow-up sent.");
    }

    [HttpPost("items/{id:long}/close")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<MessageResponse>> Close(long id, TextRequest req, CancellationToken ct) =>
        ChangeAsync(id, req, QualityObservations.Closed, QualityObservations.Closed, noteRequired: false, "Observation closed.", ct);

    [HttpPost("items/{id:long}/reopen")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<MessageResponse>> Reopen(long id, TextRequest req, CancellationToken ct) =>
        ChangeAsync(id, req, QualityObservations.Open, QualityObservations.Reopened, noteRequired: true, "Observation reopened.", ct);

    private async Task<ActionResult<MessageResponse>> ChangeAsync(long id, TextRequest req, string status, string step, bool noteRequired, string done,
        CancellationToken ct)
    {
        var (row, error) = await ObservationAsync(id, ct);
        if (error is not null) return error;
        if (!await ScopeFilter.AllowsAsync(HttpContext, row!.ZedId, row.Certification, ct)) return NotFound();
        if ((status == QualityObservations.Closed) == (row.QoStatus == QualityObservations.Closed))
            return this.Problem400(status == QualityObservations.Closed ? "This observation is already closed." : "Only a closed observation can be reopened.");
        var note = AssessmentInput.Text(req.Text);
        if (noteRequired && note is null) return this.Problem400("Please write why it is reopened.");
        if (note?.Length > QualityObservations.MaxText) return this.Problem400($"The note can be up to {QualityObservations.MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(note, "note") is { } unsaved) return this.Problem400(unsaved);
        await db.ExecuteSqlAsync(QualityObservations.StatusSql, new { Id = id, Status = status }, ct);
        await StepAsync(id, row.ZedId!, row.Certification!, step, note, ct);
        await HistoryAsync(row.ZedId!, row.Certification!, $"Quality observation {step.ToLowerInvariant()} by {ByName}", ct);
        return new MessageResponse(done);
    }

    // ------------------------------------------------------------------ lists and dashboard

    /// <summary>
    /// The Master Admin's (within its scope), an agency's own, or an assessor's observations; status = Open / Responded / Closed.
    /// 2026-11-18 (the user): the period (days, or from / to as yyyy-MM-dd on the date raised) and the certification level.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ListView>> List(string? status, int? days, string? from, string? to, string? level, CancellationToken ct)
    {
        if (status is not null && Pick(status, [QualityObservations.Open, QualityObservations.Responded, QualityObservations.Closed]) is null)
            return this.Problem400("Invalid status.");
        if (Period(days, from, to, level, out var period) is { } bad) return bad;
        var items = await VisibleAsync(period, ct);
        if (status is not null) items = items.Where(o => string.Equals(o.Status, status, StringComparison.OrdinalIgnoreCase)).ToList();
        return new ListView(items, IsMaster, CanReplyAtAll, await UnitNamesAsync(items, ct), await CasesAsync(items, ct))
        {
            ReplyIds = items.Where(o => MayReply(o.About, o.AboutUserId, o.AgencyId)).Select(o => o.Id).ToList(),
        };
    }

    [HttpGet("dashboard")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<DashboardView>> Dashboard(int? days, string? from, string? to, string? level, CancellationToken ct)
    {
        if (Period(days, from, to, level, out var period) is { } bad) return bad;
        var items = await VisibleAsync(period, ct);
        var replies = items.Where(o => o.ReplyHours is not null).Select(o => o.ReplyHours!.Value).ToList();
        var closes = items.Where(o => o.CloseHours is not null).Select(o => o.CloseHours!.Value).ToList();
        return new DashboardView(
            QualityObservations.Rank(items, "Agency"), QualityObservations.Rank(items, "Assessor"),
            items.Count, items.Count(o => o.Status == QualityObservations.Open), items.Count(o => o.Status == QualityObservations.Responded),
            items.Count(o => o.Status == QualityObservations.Closed),
            replies.Count > 0 ? Math.Round(replies.Average(), 1) : null, closes.Count > 0 ? Math.Round(closes.Average(), 1) : null,
            items.GroupBy(o => o.Category ?? "Other").Select(g => new CategoryCount(g.Key, g.Count(), g.Count(o => o.Severity is "Major" or "Critical")))
                .OrderByDescending(c => c.Total).ToList());
    }

    /// <summary>The lists' and the dashboard's filter: raised on or after From, before Before (the day after "To"), of one level.</summary>
    public sealed record ObservationPeriod(DateTime From, DateTime? Before, string? Level);

    /// <summary>
    /// The period (a preset of days, or the custom From / To dates, each yyyy-MM-dd or dd-MM-yyyy, To not before From, neither
    /// after today) and the certification level (Administration → Certification Levels); null when valid, else the 400.
    /// </summary>
    private ActionResult? Period(int? days, string? from, string? to, string? level, out ObservationPeriod period)
    {
        period = null!;
        if (!TryDate(from, out var start) || !TryDate(to, out var end)) return this.Problem400("Please enter valid dates (dd-mm-yyyy).");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));   // India time
        if (start > today || end > today) return this.Problem400("The dates cannot be after today.");
        if (start is not null && end is not null && end < start) return this.Problem400("The To date cannot be before the From date.");
        string? code = null;
        if (!string.IsNullOrWhiteSpace(level) && (code = AssessmentInput.Level(level)) is null) return this.Problem400("Invalid certification level.");
        period = new ObservationPeriod(
            start?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today.AddDays(-Math.Clamp(days ?? 3650, 1, 3650)),
            end?.AddDays(1).ToDateTime(TimeOnly.MinValue), code);
        return null;
    }

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd-MM-yyyy"];

    private static bool TryDate(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!DateOnly.TryParseExact(value.Trim(), DateFormats, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d) || d.Year < 2000) return false;
        date = d;
        return true;
    }

    private async Task<List<QualityObservations.Observation>> VisibleAsync(ObservationPeriod period, CancellationToken ct)
    {
        IReadOnlyList<QualityObservations.Row> rows;
        try
        {
            rows = await db.QuerySqlAsync<QualityObservations.Row>(QualityObservations.AllSql,
                new { period.From, period.Before, Certification = AssessmentInput.Ansi(period.Level) }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Quality observations not readable (is migration 0088 applied?)");
            return [];
        }
        var items = QualityObservations.Build(rows, await NamesAsync(rows, ct));
        if (RoleId == (int)UserRole.Agency) items = items.Where(o => Same(o.AgencyId, UserId)).ToList();
        else if (RoleId == (int)UserRole.DesktopAssessor) items = items.Where(o => o.About != "Agency" && Same(o.AboutUserId, UserId)).ToList();
        // 2026-12-14: every login's scope, an agency sub-user's states included (it listed its agency's whole list, then its reply on a
        // unit outside its states answered "Not Found").
        return await ScopeFilter.ApplyAsync(HttpContext, items, o => o.ZedId, o => o.Certification, ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(string? Level, CertificationRecord? Record, ActionResult? Error)> RecordAsync(string zedId, string certification, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || AssessmentInput.Level(certification) is not { } level) return (null, null, this.Problem400("Invalid request."));
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return (level, null, NotFound());
        return (level, record, null);
    }

    private async Task<(QualityObservations.Row? Row, ActionResult? Error)> ObservationAsync(long id, CancellationToken ct)
    {
        var row = (await db.QuerySqlAsync<QualityObservations.Row>(QualityObservations.OneSql, new { Id = id }, ct)).FirstOrDefault();
        return row is null || string.IsNullOrWhiteSpace(row.ZedId) ? (null, NotFound()) : (row, null);
    }

    private Task StepAsync(long parentId, string zedId, string level, string step, string? text, CancellationToken ct) =>
        db.QuerySqlAsync<long>(QualityObservations.InsertSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), Text = AssessmentInput.Ansi(text, 5000),
            Type = QualityObservations.EventType, Status = step, ParentId = (int?)parentId, Round = (int?)null, Stage = (string?)null,
            RefType = (string?)null, RefId = (string?)null, RefLabel = (string?)null, Category = (string?)null, Severity = (string?)null,
            About = (string?)null, AboutUserId = (string?)null, AgencyId = (string?)null, By, ByName = Short(ByName, 150),
        }, ct);

    private async Task HistoryAsync(string zedId, string level, string text, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(QualityObservations.HistorySql,
                new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), Descrip = AssessmentInput.Ansi(text, 2000) }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "History line of {ZedId} {Level} not written", zedId, level);
        }
    }

    private async Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyList<QualityObservations.Row> rows, CancellationToken ct)
    {
        var ids = rows.SelectMany(r => new[] { r.QoAboutUserId, r.QoAgencyId }).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length == 0) return new Dictionary<string, string>();
        var users = await db.QuerySqlAsync<QualityObservations.UserRow>(QualityObservations.NamesSql, new { Ids = ids }, ct);
        return users.Where(u => !string.IsNullOrWhiteSpace(u.UserId) && !string.IsNullOrWhiteSpace(u.UserName))
            .GroupBy(u => u.UserId!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().UserName!.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The unit (plant) names of the listed ZED IDs (a copy's "_" suffix read as its base unit); none when the read fails.</summary>
    private async Task<IReadOnlyDictionary<string, string>> UnitNamesAsync(IReadOnlyList<QualityObservations.Observation> items, CancellationToken ct)
    {
        var ids = items.Select(o => o.ZedId).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ids.Length == 0) return result;
        var bases = ids.Select(AssessmentInput.BaseZedId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        try
        {
            var rows = await db.QuerySqlAsync<QualityObservations.UnitNameRow>(QualityObservations.UnitNamesSql, new { Ids = bases }, ct);
            var byBase = rows.Where(r => !string.IsNullOrWhiteSpace(r.ZedId) && !string.IsNullOrWhiteSpace(r.UnitName))
                .GroupBy(r => r.ZedId!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().UnitName!.Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
                if (byBase.TryGetValue(AssessmentInput.BaseZedId(id), out var name)) result[id] = name;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Quality observations: the unit names could not be read.");
        }
        return result;
    }

    /// <summary>
    /// 2026-12-22: the listed cases ("ZEDID|Level", as the page groups them) with the details pages this login may open. A case whose record
    /// cannot be read gets no link (never one the details page would refuse); the whole list stays when this fails.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, QualityCaseLinks.CaseDetails>> CasesAsync(IReadOnlyList<QualityObservations.Observation> items,
        CancellationToken ct)
    {
        var result = new Dictionary<string, QualityCaseLinks.CaseDetails>(StringComparer.OrdinalIgnoreCase);
        var cases = items.Where(o => AssessmentInput.IsId(o.ZedId) && AssessmentInput.Level(o.Certification) is not null)
            .Select(o => (o.ZedId, o.Certification)).Distinct().ToList();
        if (cases.Count == 0) return result;
        try
        {
            var user = CurrentUser;
            var permissions = user.IsSubUser && HttpContext.RequestServices.GetService<SubUsers.SubUserStore>() is { } store
                ? (await store.FindCachedAsync(user.ActingUserId!, ct))?.Permissions
                : null;
            var allowed = QualityCaseLinks.ApiFilter(user, permissions, host.System);
            // An assessor's co-assessments whose own app final submit is in (its site part is done, as its Completed list counts it).
            var coSubmitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (RoleId == (int)UserRole.DesktopAssessor)
            {
                try
                {
                    foreach (var s in await db.QuerySqlAsync<Assessment.AssessmentResultsController.OwnSubmit>(
                                 Assessment.AssessmentResultsController.OwnSurveillanceSubmitsSql, new { UserId = AssessmentInput.Ansi(UserId) }, ct))
                        coSubmitted.Add($"{s.ZedId?.Trim()}|{s.Certification?.Trim()}");
                }
                catch (System.Data.Common.DbException ex)
                {
                    log.LogWarning(ex, "Quality observations: the assessor's own final submits could not be read; its co-assessments count as open");
                }
            }
            var levelFlows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (zedId, certification) in cases)
            {
                var level = AssessmentInput.Level(certification)!;
                if (await AssessmentRecords.CertificationAsync(db, zedId, level, ct) is not { } record) continue;
                string? flow = null;
                if (host.System != PortalSystem.Consultancy)
                {
                    if (!levelFlows.TryGetValue(level, out var levelFlow))
                        levelFlows[level] = levelFlow = await CertLevels.LevelFlows.FlowAsync(db, level, log, ct);
                    flow = host.System == PortalSystem.Surveillance && record.SurveillanceDesktop
                        ? CertLevels.LevelFlows.Desktop
                        : CertLevels.CaseFlows.FlowOf(record.AssessmentFlow, levelFlow);
                }
                var links = QualityCaseLinks.For(host.System, user, record, level, flow ?? "", coSubmitted.Contains($"{zedId}|{level}"), allowed);
                result[$"{zedId}|{certification}"] = new QualityCaseLinks.CaseDetails(flow, record.Status, links);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Quality observations: the cases' details links could not be worked out");
        }
        return result;
    }

    /// <summary>
    /// 2026-12-22: the case's agency and assessors with their parts, named from dbo.Users. Every login of this page may already see them (the
    /// Master Admin everywhere, the agency on its own cases, the assessor on its own lists, Completed included); none for a login that
    /// hides names (DashboardScreens.HidesNames). A desktop assessor only where the case has a desktop part. Null when they cannot be read.
    /// </summary>
    private async Task<CasePeople?> PeopleAsync(CertificationRecord record, string level, CancellationToken ct)
    {
        if (Zed.Core.Security.DashboardScreens.HidesNames(CurrentUser, host.System)) return null;
        try
        {
            string? flow = null;
            if (host.System != PortalSystem.Consultancy)
                flow = host.System == PortalSystem.Surveillance && record.SurveillanceDesktop
                    ? CertLevels.LevelFlows.Desktop
                    : CertLevels.CaseFlows.FlowOf(record.AssessmentFlow, await CertLevels.LevelFlows.FlowAsync(db, level, log, ct));
            var parts = new List<(string Part, string Id)>();
            if (record.CertificationBodyUserId?.Trim() is { Length: > 0 } ag) parts.Add(("Agency", ag));
            if (flow is not null && QualityCaseLinks.HasDesktop(flow) && record.DesktopAssessorId?.Trim() is { Length: > 0 } da) parts.Add(("Desktop", da));
            if (flow != CertLevels.LevelFlows.Desktop)
            {
                if (record.SiteAssessorId?.Trim() is { Length: > 0 } lead) parts.Add(("Lead", lead));
                foreach (var co in (record.CoAssessorId ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                    parts.Add(("Co", co));
            }
            var ids = parts.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var names = ids.Length == 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : (await db.QuerySqlAsync<QualityObservations.UserRow>(QualityObservations.NamesSql, new { Ids = ids }, ct))
                    .Where(u => !string.IsNullOrWhiteSpace(u.UserId) && !string.IsNullOrWhiteSpace(u.UserName))
                    .GroupBy(u => u.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().UserName!.Trim(), StringComparer.OrdinalIgnoreCase);
            var people = parts.Select(p => new CasePerson(p.Part, p.Id, names.GetValueOrDefault(p.Id))).ToList();
            return new CasePeople(people.FirstOrDefault(p => p.Part == "Agency"), people.Where(p => p.Part != "Agency").ToList(), flow);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Quality observations: the people of {ZedId} {Level} could not be read", record.ZedId, level);
            return null;
        }
    }

    /// <summary>A follow-up mail's own parts: its number, the observation as raised and the agency's last reply.</summary>
    private sealed record FollowUpMail(int Round, string Observation, string? LastReply);

    /// <summary>The one the observation is about, as the ZED team is told it was mailed.</summary>
    private string Whom(string? about) => AboutAgency(about) ? (Milestones ? "consultant organisation" : "agency") : Milestones ? "consultant" : "assessor";

    /// <summary>
    /// The mail to whom the observation is about (2026-12-22: the agency, or the assessor it names) when it is raised, or (with
    /// <paramref name="followUp"/>) when a follow-up is sent; 2026-12-14 both are Razor templates editable in Admin → Email Templates.
    /// </summary>
    private async Task<bool> MailAboutAsync(string? aboutWhom, string agencyId, string zedId, string level, string severity, string category, string? about,
        string text, FollowUpMail? followUp, CancellationToken ct)
    {
        try
        {
            var agency = (await db.QuerySqlAsync<QualityObservations.UserRow>(QualityObservations.NamesSql, new { Ids = new[] { agencyId } }, ct)).FirstOrDefault();
            if (agency?.Email?.Trim() is not { Length: > 0 } to) return false;
            var assessor = !AboutAgency(aboutWhom);
            var what = Milestones ? "handholding (current milestone)" : host.System == PortalSystem.Surveillance ? "surveillance" : "assessment";
            var replyNote = QualityObservations.Blocking.Contains(severity)
                ? $"Please reply on the portal (Quality observations). The final submit of this {(Milestones ? "milestone" : what)} waits until the ZED team closes this observation."
                : "Please reply on the portal (Quality observations).";
            var values = new Dictionary<string, object?>
            {
                ["AgencyName"] = agency.UserName?.Trim() is { Length: > 0 } n ? n
                    : assessor ? (Milestones ? "Consultant" : "Assessor") : Milestones ? "Consultant Organisation" : "Agency",
                ["ZedId"] = zedId, ["Level"] = Zed.Core.Data.LevelRegistry.NameOf(level), ["What"] = what, ["Severity"] = severity, ["Category"] = category, ["About"] = about,
                ["ReplyNote"] = replyNote, ["PublicBaseUrl"] = portal.Value.PublicBaseUrl,
            };
            string html, subject;
            if (followUp is null)
            {
                values["Text"] = text;
                html = await templates.RenderAsync<StaffQualityObservationEmail>(values);
                subject = $"ZED quality observation ({severity}) - {zedId} {level}";
            }
            else
            {
                values["FollowUp"] = text;
                values["FollowUpNumber"] = followUp.Round.ToString(System.Globalization.CultureInfo.InvariantCulture);
                values["Observation"] = followUp.Observation;
                values["LastReply"] = followUp.LastReply;
                html = await templates.RenderAsync<StaffQualityObservationFollowUpEmail>(values);
                subject = $"Follow-up {followUp.Round}: ZED quality observation ({severity}) - {zedId} {level}";
            }
            await email.SendAsync(new EmailMessage(to, subject, html, EmailProfiles.Certification), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Quality observation mail to {User} failed", agencyId);
            return false;
        }
    }

    private static object Args(string zedId, string level) => new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) };

    private static string? Pick(string? value, IEnumerable<string> allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string? Short(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
