using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.PasswordReset;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// Assessors. Port of UserController Assessors (agency's own list), AssessorList / GeAssessorList
/// (MasterAdmin, all agencies), Assessor (form/view), GeProfessionalDetailsByCertNo, CreateUser
/// (RoleId 3), Block, UnBlock and ResetMobileNo.
/// <para>
/// An agency only sees and manages the assessors it created (Users.CreatedBy = the signed-in agency).
/// Legacy holes closed: GeAssessorList and GeProfessionalDetailsByCertNo needed no sign-in, and
/// GeAssessorList returned whole Users rows including passwords; Assessor?id= showed any user (by
/// sequential Users.Id) to any agency; CreateUser trusted the name, e-mail and mobile that the page
/// filled in from the professional lookup — they are now taken from the lookup on the server.
/// </para>
/// <para>
/// Also served by the Consultancy host: the CO's consultants (RoleId 3, from the professional lookup, certificate numbers starting
/// with CO); no technical experts since 2026-12-24; see <see cref="ConsultancyUsers"/>.
/// </para>
/// </summary>
[Route("api/staff/users/assessors")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
public sealed class StaffAssessorsController(
    ISqlExecutor db,
    PortalHost host,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    IProfessionalApiClient professionalApi,
    ILogger<StaffAssessorsController> log) : StaffApiController
{
    private StaffUserMail Mail => new(email, templates, portal, HttpContext.RequestServices.GetRequiredService<EmailAddresses>(), log);
    private const string Assessor = "3";

    private static readonly string[] AllColumns =
    [
        "RowNumber", "Id", "UserId", "UserName", "MobileNo", "Email", "Address", "IdStatus", "IsActive", "AssessorType",
        "AgencyUserId", "AgencyUserName",
    ];

    private static readonly string[] OwnColumns =
    [
        "Id", "UserId", "UserName", "Address", "MobileNo", "Email", "IdStatus", "IsActive", "AssessorType", "IsCertAttached",
    ];

    private static readonly HashSet<string> VerificationTypes = new(StringComparer.Ordinal) { "DA", "SA", "FA" };

    /// <summary>All assessors, optionally of one agency and verification type (SP_GET_ASSESSORS). MasterAdmin only.</summary>
    [HttpGet]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<IReadOnlyList<Dictionary<string, object?>>>> All(string? agencyId, string? type, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(agencyId) && !StaffUserRules.IsUserId(agencyId)) return this.Problem400("Invalid agency.");
        if (!string.IsNullOrEmpty(type) && !VerificationTypes.Contains(type)) return this.Problem400("Invalid assessor type.");
        var sets = await db.QueryProcMultipleAsync("SP_GET_ASSESSORS", new { UserId, AssessorType = type ?? "", CertificationBodyUserId = agencyId ?? "" }, ct);
        var activities = host.IsConsultancy() ? [] : await UserSectorActivity.ByRoleAsync(db, (int)UserRole.DesktopAssessor, log, ct);
        var blocks = await UserBlockHistory.LatestBlocksAsync(db, log, ct);
        var blockEnds = await StaffBlockStore.UntilAsync(db, log, ct);
        var pans = await ProfessionalVerification.PansAsync(db, log, ct);
        var scopes = host.IsConsultancy() ? [] : await AssessorScope.ByRoleAsync(db, log, ct);
        // 2026-11-16: an operation admin limited to some agencies sees only their assessors. 2026-12-21 (the user: "If it is service
        // sector, only show service sector number"): a login with a sector or states sees the assessors of the agencies serving inside
        // them (and of its sector), and counts only the cases inside them (LoginUserScope, UserLevelCounts.ScopeFilter).
        var login = await LoginUserScope.ForAsync(HttpContext, ct);
        // 2026-11-18 (the user): assessments allotted per level (UserLevelCounts has the rule), one grouped query.
        var allotted = host.IsConsultancy() ? null : await UserLevelCounts.AssessorsAsync(db, agencyId, log, ct, login.IsLimited ? login.Scope : null);
        IEnumerable<IDictionary<string, object?>> people = sets[0];
        var number = 0;
        return people.Where(r => login.AllowsPerson(r.Text("UserId"), r.Text("AgencyUserId"))).Select(r =>
        {
            var row = StaffUserRules.Pick(r, AllColumns);
            if (host.IsConsultancy())
            {
                row["RowNumber"] = ++number;
                row["RoleId"] = r.Text("RoleId");
                row["UserType"] = ConsultancyUsers.Consultant;
            }
            row["IsActive"] = StaffUserRules.Bool(r, "IsActive");
            row["PanNo"] = pans.GetValueOrDefault(r.Text("UserId").Trim());
            if (scopes.TryGetValue(r.Text("UserId").Trim(), out var scope)) row["Assessments"] = AssessorScope.Items(scope);
            row["SectorActivity"] = activities.GetValueOrDefault(r.Text("UserId"));
            if (!host.IsConsultancy()) row["LevelCounts"] = allotted?.Of(r.Text("UserId"));
            AddBlock(row, blocks, blockEnds);
            return row;
        }).ToList();
    }

    /// <summary>The signed-in agency's assessors (SP_GET_USERS_BY_ROLE RoleId 3, CreatedBy = the agency).</summary>
    [HttpGet("mine")]
    [StaffRoles(UserRole.Agency)]
    public async Task<IReadOnlyList<Dictionary<string, object?>>> Mine(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_GET_USERS_BY_ROLE", new { UserId, RoleId = Assessor }, ct);
        var blocks = await UserBlockHistory.LatestBlocksAsync(db, log, ct);
        var blockEnds = await StaffBlockStore.UntilAsync(db, log, ct);
        var activities = host.IsConsultancy() ? [] : await UserSectorActivity.ByRoleAsync(db, (int)UserRole.DesktopAssessor, log, ct);
        var pans = await ProfessionalVerification.PansAsync(db, log, ct);
        var scopes = host.IsConsultancy() ? [] : await AssessorScope.ByRoleAsync(db, log, ct);
        // 2026-11-18 (the user): per level, only this agency's assessors are counted.
        var allotted = host.IsConsultancy() ? null : await UserLevelCounts.AssessorsAsync(db, UserId, log, ct);
        // 2026-12-24 (the user: "No need of technical expert"): the procedure returns the old technical experts (RoleId 33) too; left out.
        return sets[0].Where(r => !host.IsConsultancy() || !ConsultancyUsers.IsTechnicalExpert(r)).Select(r =>
        {
            var row = StaffUserRules.Pick(r, OwnColumns);
            row["IsActive"] = StaffUserRules.Bool(r, "IsActive");
            row["PanNo"] = pans.GetValueOrDefault(r.Text("UserId").Trim());
            if (scopes.TryGetValue(r.Text("UserId").Trim(), out var scope)) row["Assessments"] = AssessorScope.Items(scope);
            row["SectorActivity"] = activities.GetValueOrDefault(r.Text("UserId"));
            if (!host.IsConsultancy()) row["LevelCounts"] = allotted?.Of(r.Text("UserId"));
            AddBlock(row, blocks, blockEnds);
            if (host.IsConsultancy())
            {
                row["RoleId"] = r.Text("RoleId");
                row["UserType"] = ConsultancyUsers.Consultant;
            }
            row["IsCertAttached"] = int.TryParse(r.Text("IsCertAttached"), out var n) ? n : 0;
            row["IdProofNumber"] = StaffUserRules.ShowIdProof(r.Text("IdProofType"), r.Text("IdProofNumber"));
            row["PhotoPath"] = StaffUserRules.PhotoUrl(r.Text("PhotoPath"));
            return row;
        }).ToList();
    }

    /// <summary>
    /// 2026-11-18 (the user: "same logic in the assessment agency login"): the signed-in agency's own units allotted per level,
    /// as its row of the Master Admin's Assessment Agencies list (<see cref="UserLevelCounts"/>), for the tiles of its
    /// Assessors page. Only its own: the agency is the sign-in, never a parameter. Main only (empty on Consultancy).
    /// </summary>
    [HttpGet("mine/level-counts")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<IReadOnlyList<UserLevelCounts.LevelCount>>> MyLevelCounts(CancellationToken ct)
    {
        if (host.IsConsultancy()) return new List<UserLevelCounts.LevelCount>();
        var counts = await UserLevelCounts.AgenciesAsync(db, UserId, log, ct);
        if (counts is null) return Problem(title: "The allotment counts could not be read. Please try again.", statusCode: StatusCodes.Status503ServiceUnavailable);
        return counts.Of(UserId).ToList();
    }

    /// <summary>A blocked assessor: the reason and date of its latest block (2026-11-08).</summary>
    /// <remarks>2026-12-10: and when the block ends (Users.BlockedUntil; null = for life).</remarks>
    private static void AddBlock(Dictionary<string, object?> row, Dictionary<string, UserBlockHistory.LatestRow> blocks, Dictionary<string, DateTime> blockEnds)
    {
        if (row["IsActive"] is not true) row["BlockedUntil"] = StaffBlockStore.Of(blockEnds, row.Text("UserId"));
        if (row["IsActive"] is true || !blocks.TryGetValue(row.Text("UserId").Trim(), out var b)) return;
        row["BlockReason"] = b.Reason;
        row["BlockedOn"] = b.ActionDate;
    }

    /// <summary>
    /// The assessor's / consultant's history, latest first (MasterAdmin, or the agency that manages it): blocks and unblocks, and since
    /// 2026-11-21 its creation, profile edits, password links and mobile changes, with its allotments merged in (<see cref="UserBlockHistory"/>).
    /// </summary>
    [HttpGet("{userId}/history")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<IReadOnlyList<UserBlockHistory.Entry>>> History(string userId, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        return (await UserBlockHistory.ListAsync(db, a.UserId, log, ct, UserBlockHistory.Allotments.Assessor)).ToList();
    }

    /// <summary>
    /// Assessments allotted to the assessor that are not certified yet (main): a case certified at the desktop below 6, one with a
    /// visit below 16, by the case's own flow (migration 0117; else its level's flow in Admin), never by the level's name
    /// (2026-12-18, Admin review: production's Bronze is Desktop+Onsite, so its open visits were not counted).
    /// </summary>
    internal const string OpenAssessmentsSql =
        "SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE (DesktopAssessorId = @UserId OR SiteAssessorId = @UserId) AND CertificationStatus > 0 " +
        "AND CertificationStatus < CASE WHEN dbo.FN_V4_FLOW_DESKTOP(AssessmentFlow, Certification) = 1 THEN 6 ELSE 16 END;";

    /// <summary>
    /// 2026-11-21 (Consultancy audit: main's statuses were used on the Consultancy database): a consultant's open cases are the
    /// allotted handholdings not completed (100) and not closed or rejected (99 and above).
    /// </summary>
    internal const string OpenConsultancyCasesSql =
        "SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE (DesktopAssessorId = @UserId OR SiteAssessorId = @UserId) " +
        "AND CertificationStatus BETWEEN 1 AND 98;";

    public sealed record OpenAssessments(int? Count);

    /// <summary>For the Block pop-up: how many open assessments the agency will have to re-allot (null when not known).</summary>
    [HttpGet("{userId}/open-assessments")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<OpenAssessments>> Open(string userId, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        try
        {
            return new OpenAssessments((await db.QuerySqlAsync<int>(host.IsConsultancy() ? OpenConsultancyCasesSql : OpenAssessmentsSql, new { a.UserId }, ct)).FirstOrDefault());
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Open assessments of {UserId} not counted", a.UserId);
            return new OpenAssessments(null);
        }
    }

    /// <param name="Disabled">Masters → Sectors "Disable" (0090): not offered or accepted as a new pick (Admin review 2026-12-18:
    /// the assessor / consultant form still offered disabled sectors); a sector the person already has stays.</param>
    public sealed record Sector(string SectorCode, string SectorName, [property: System.Text.Json.Serialization.JsonIgnore] bool Disabled = false);
    /// <param name="Mode">How the Add form verifies the professional (<see cref="ProfessionalVerificationMode"/>): Off, TrainingPortal or Api.</param>
    /// <param name="NeedsPan">The Add form asks for the PAN (Off and Api).</param>
    public sealed record VerificationInfo(string Mode, bool NeedsPan);

    /// <summary>2026-11-14: a level of the assessor form's grid and the modes its flow has (Desktop, Remote, Onsite).</summary>
    public sealed record LevelModes(string Code, string Name, IReadOnlyList<string> Modes);

    public sealed record AssessorOptions(IReadOnlyList<string> States, IReadOnlyList<Sector> Sectors, IReadOnlyList<string> AreasOfKnowledge,
        VerificationInfo? Verification = null, IReadOnlyList<LevelModes>? Levels = null);

    [HttpGet("options")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<AssessorOptions> Options(CancellationToken ct)
    {
        var (sectors, areas) = await LoadOptionsAsync(ct);
        var mode = (await ProfessionalVerification.ReadAsync(db, ct)).Mode;
        // The enabled levels with the modes of their flows (Administration → Certification Levels).
        IReadOnlyList<LevelModes>? levels = null;
        if (!host.IsConsultancy())
        {
            var flows = await AssessorScope.FlowsAsync(db, log, ct);
            levels = LevelRegistry.All.Where(l => l.IsEnabled)
                .Select(l => new LevelModes(l.Code, l.Name, CertLevels.LevelFlows.ModesOf(flows.GetValueOrDefault(l.Code) ?? CertLevels.LevelFlows.DesktopOnsite)
                    .Select(AssessorScope.ModeName).ToList())).ToList();
        }
        return new AssessorOptions(StaffUserRules.States, sectors.Where(s => !s.Disabled).ToList(), areas,
            new VerificationInfo(mode.ToString(), mode != ProfessionalVerificationMode.TrainingPortal), levels);
    }

    public sealed record AssessorDetails(
        string UserId, string UserName, string? EmailId, string? MobileNo, string? Address, string? PinCode, string? AssessorType,
        string? CertificateNo, string? IdProofType, string? IdProofNumberMasked, IReadOnlyList<string> States,
        IReadOnlyList<string> NicSectors, IReadOnlyList<string> AreasOfKnowledge, string? ReasonForRejection, bool IsActive,
        string? AgencyUserId, bool CanEdit, string? UserType = null, string? SectorActivity = null, string? AgencySectorActivity = null,
        string? PanNo = null, IReadOnlyList<AssessorScope.Item>? Assessments = null, DateTime? BlockedUntil = null,
        IReadOnlyList<string>? Locked = null, bool Officer = false);

    /// <summary>
    /// One assessor (SP_GET_USER_DETAILS_BY_USER_ID). An agency only gets its own; the MasterAdmin any. 2027-01-02 (rule 90): Locked
    /// are the details the edit page may not change now (<see cref="FetchedDetails"/>); Officer: an incentive agency's officer.
    /// </summary>
    [HttpGet("{userId}")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<AssessorDetails>> Get(string userId, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        var r = a.Row;
        string? T(string c) => r.Text(c) is { Length: > 0 } v ? v : null;
        var details = new AssessorDetails(a.UserId, r.Text("UserName"), T("Email"), T("MobileNo"), T("Address"), T("Pincode"),
            host.IsConsultancy() ? null : T("AssessorType"),
            T("CertificateNo"), T("IdProofType"), StaffUserRules.ShowIdProof(T("IdProofType"), T("IdProofNumber")), a.States, a.NicSectors, a.AreasOfKnowledge,
            T("ReasonForRejection"), a.IsActive, T("CreatedBy"), CanEdit: true,
            UserType: host.IsConsultancy() ? (ConsultancyUsers.IsTechnicalExpert(r) ? ConsultancyUsers.TechnicalExpert : ConsultancyUsers.Consultant) : null,
            PanNo: T("PanNo") ?? await ProfessionalVerification.PanOfAsync(db, a.UserId, log, ct));
        if (!a.IsActive) details = details with { BlockedUntil = StaffBlockStore.Of(await StaffBlockStore.UntilAsync(db, log, ct), a.UserId) };
        var typedPerson = await IsTypedPersonAsync(a, ct);
        var mode = (await ProfessionalVerification.ReadAsync(db, ct)).Mode;
        details = details with
        {
            Officer = typedPerson && !host.IsConsultancy(),
            Locked = FetchedDetails.Locked(mode, typedPerson, await FetchedDetails.OfUserAsync(db, a.UserId, log, ct)),
        };
        if (host.IsConsultancy()) return details;
        return details with
        {
            SectorActivity = T("SectorActivity") ?? await UserSectorActivity.OfUserAsync(db, a.UserId, log, ct),
            Assessments = AssessorScope.Items(await AssessorScope.OfUserAsync(db, a.UserId, log, ct)),
            AgencySectorActivity = T("CreatedBy") is { } agency ? await UserSectorActivity.OfUserAsync(db, agency, log, ct) : null,
        };
    }

    /// <summary>The signed-in agency's sector type, for the new-assessor form (which may not cover more).</summary>
    [HttpGet("agency-sector-activity")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> AgencySectorActivity(CancellationToken ct) =>
        new MessageResponse(host.IsConsultancy() ? "" : await UserSectorActivity.OfUserAsync(db, UserId, log, ct) ?? "");

    /// <summary>Main: Manufacturing, Services or Both is required (V4) and may not cover more than the agency's.</summary>
    /// <param name="of">The assessor's agency when the Master Admin edits it; null = the signed-in agency.</param>
    private async Task<(string? Activity, string? Error)> ActivityAsync(string? value, CancellationToken ct, string? of = null)
    {
        if (host.IsConsultancy()) return (null, null);
        if (UserSectorActivity.Canonical(value) is not { } activity)
            return (null, "Please select whether the assessor assesses Manufacturing, Services or Both.");
        var agency = await UserSectorActivity.OfUserAsync(db, of ?? UserId, log, ct);
        return UserSectorActivity.Covers(agency, activity)
            ? (activity, null)
            : (null, $"{(of is null ? "Your" : "The")} agency assesses {agency} only, so its assessors cannot be set to {activity}.");
    }

    /// <param name="Verification">The mode the page was opened with (<see cref="Changed"/>); none = not checked.</param>
    public sealed record LookupRequest(string? AssessorType, string? CertificateNo, string? Email, string? Pan = null, string? Verification = null);

    /// <summary>
    /// 2027-01-02 (rule 80): the page shows the fields of another mode than the Admin's setting now: 409, and the page reads the
    /// setting again. Without it, typed details would silently be replaced, or a field asked for that the page does not show.
    /// </summary>
    private ObjectResult? Changed(string? shown, ProfessionalVerificationMode now) =>
        string.IsNullOrWhiteSpace(shown) || ProfessionalVerification.ParseMode(shown) == now ? null
            : Problem(title: ProfessionalVerification.ChangedMessage, statusCode: StatusCodes.Status409Conflict);

    /// <summary>
    /// Certified professional for a certificate number and, by the portal's verification mode, the registered e-mail (the
    /// training portal: legacy GeProfessionalDetailsByCertNo) or the PAN (another portal's API). With verification off there
    /// is nothing to look up. Rate-limited: it reads another system's registry.
    /// </summary>
    [HttpPost("lookup")]
    [StaffRoles(UserRole.Agency)]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<StaffUserRules.Professional>> Lookup(LookupRequest req, CancellationToken ct)
    {
        var verification = await ProfessionalVerification.ReadAsync(db, ct);
        var mode = verification.Mode;
        if (Changed(req.Verification, mode) is { } changed) return changed;
        if (mode == ProfessionalVerificationMode.Off) return this.Problem400(ProfessionalVerification.OffLookupMessage);
        var (type, cert, error) = TypeAndCertificate(req.AssessorType, req.CertificateNo);
        if (error is not null) return this.Problem400(error);
        if (mode == ProfessionalVerificationMode.Api)
        {
            if (ProfessionalVerification.NormalizePan(req.Pan) is not { } pan) return this.Problem400(PanError);
            if ((await PersonAsync(cert!, pan, type == StaffUserRules.AssessorTypeBronze, ct)).Error is { } inUse) return this.Problem400(inUse);
            var (p, apiError) = await ApiProfessionalAsync(verification.Api, cert!, pan, ct);
            return p is null ? this.Problem400(apiError!) : p;
        }
        var mail = req.Email?.Trim();
        if (!StaffUserRules.IsEmail(mail)) return this.Problem400("Please enter the registered Email Id.");
        if (!host.IsConsultancy() && (await PersonAsync(cert!, null, type == StaffUserRules.AssessorTypeBronze, ct)).Error is { } used) return this.Problem400(used);
        var (found, message) = await StaffUserRules.LookupProfessionalAsync(db, CurrentUser, LookupType(type!), cert!, mail!, ct);
        return found is null ? this.Problem400(message!) : found;
    }

    private const string PanError = "Please enter a valid PAN (e.g. ABCDE1234F).";

    /// <summary>
    /// 2027-01-02 (rule 81): why the person may not be added to this agency, else the person's logins with other agencies (their
    /// e-mail address and mobile number are the person's own). Consultants: a certificate in use is refused, as before.
    /// </summary>
    private async Task<(string? Error, IReadOnlySet<string>? SamePerson)> PersonAsync(string cert, string? pan, bool bronze, CancellationToken ct)
    {
        if (host.IsConsultancy()) return (await ProfessionalVerification.CertificateInUseAsync(db, cert, ct) ? ProfessionalVerification.AlreadyMapped : null, null);
        var person = new AssessorPeople.Person(cert, pan, bronze, UserId);
        var others = await AssessorPeople.OthersAsync(db, person, null, log, ct);
        return (AssessorPeople.AddRefusal(person, others), AssessorPeople.Ids(AssessorPeople.Elsewhere(person, others)));
    }

    /// <summary>The same for an assessor already added: the user ids of the person's logins with other agencies (none for a consultant).</summary>
    private async Task<IReadOnlySet<string>?> SamePersonAsync(ManagedUser a, CancellationToken ct) =>
        host.IsConsultancy() || IncentiveAgency || await AssessorPeople.OfLoginAsync(db, a.UserId, ct) is not { } person ? null
            : AssessorPeople.Ids(AssessorPeople.Elsewhere(person, await AssessorPeople.OthersAsync(db, person, a.UserId, log, ct)));

    /// <summary>
    /// 2027-01-02 (rule 81): an edit that ticks Bronze, or that gives a login its first PAN, must not make somebody a Bronze assessor
    /// of two agencies. Nothing else of the edit is checked: people already added stay as they are.
    /// </summary>
    /// <remarks>2027-01-02 (rule 90): a changed certificate number or PAN is checked as on the Add form (<see cref="ChangedPersonAsync"/>).</remarks>
    private async Task<string?> BronzeErrorAsync(ManagedUser a, string? scope, string? idProofType, string? idProofNumber, CancellationToken ct)
    {
        if (host.IsConsultancy() || IncentiveAgency || await AssessorPeople.OfLoginAsync(db, a.UserId, ct) is not { } was) return null;
        var bronze = scope is null ? was.Bronze : AssessorScope.Parse(scope).ContainsKey("Bronze");
        var pan = was.Pan ?? (idProofType == StaffUserRules.IdProofPan ? ProfessionalVerification.NormalizePan(idProofNumber) : null);
        if ((!bronze || was.Bronze) && pan == was.Pan) return null;
        var person = was with { Bronze = bronze, Pan = pan };
        var others = await AssessorPeople.OthersAsync(db, person, a.UserId, log, ct);
        if (!bronze || was.Bronze)
        {
            var known = AssessorPeople.Ids(AssessorPeople.Elsewhere(was, others.Where(o => o.SameCertificate).ToList()));
            others = others.Where(o => !known.Contains(o.UserId?.Trim() ?? "")).ToList();
        }
        return AssessorPeople.ElsewhereRefusal(person, others);
    }

    /// <summary>
    /// 2027-01-02 (rule 90): an edit that changes the certificate number or the PAN: the one-person rules of the Add form
    /// (<see cref="AssessorPeople"/>; a consultant's certificate in use is refused), and the person's logins with other agencies.
    /// </summary>
    private async Task<(string? Error, IReadOnlySet<string>? SamePerson)> ChangedPersonAsync(ManagedUser a, Identity now, string? scope, string idProofType,
        string idProofNumber, CancellationToken ct)
    {
        if (host.IsConsultancy())
            return (now.Certificate.Length > 0 && StaffContacts.Changed(a.Row.Text("CertificateNo"), now.Certificate) is not null
                && await ProfessionalVerification.CertificateInUseAsync(db, now.Certificate, ct) ? ProfessionalVerification.AlreadyMapped : null, null);
        var was = await AssessorPeople.OfLoginAsync(db, a.UserId, ct);
        var person = new AssessorPeople.Person(now.Certificate.Length > 0 ? now.Certificate : null,
            now.Pan ?? (idProofType == StaffUserRules.IdProofPan ? ProfessionalVerification.NormalizePan(idProofNumber) : null),
            scope is null ? was?.Bronze == true : AssessorScope.Parse(scope).ContainsKey("Bronze"), a.Row.Text("CreatedBy").Trim());
        var others = await AssessorPeople.OthersAsync(db, person, a.UserId, log, ct);
        return (AssessorPeople.AddRefusal(person, others), AssessorPeople.Ids(AssessorPeople.Elsewhere(person, others)));
    }

    /// <summary>The details that say who the person is, as an edit leaves them. Pan: as stored, or the new one in capitals; null = none.</summary>
    private sealed record Identity(string Name, string Email, string Certificate, string? Pan, IReadOnlyList<string> Changed)
    {
        public bool Has(string detail) => Changed.Contains(detail);
    }

    /// <summary>
    /// 2027-01-02 (rule 90): the name, e-mail, certificate number and PAN of an edit. What the request leaves out, or sends as it is
    /// saved, stays without a check (people already added stay as they are). A locked one that differs, or is emptied, is refused.
    /// </summary>
    private static (Identity? Values, string? Error) IdentityOf(ManagedUser a, string? savedPan, UpdateRequest req, IReadOnlyList<string> locked,
        ProfessionalVerificationMode mode, bool known)
    {
        var changed = new List<string>();
        string? error = null;
        string Take(string detail, string? sent, string was, Func<string, string?> check)
        {
            var now = sent?.Trim();
            if (error is not null || now is null || now == was) return was;
            error = locked.Contains(detail) ? FetchedDetails.LockedMessage(detail, mode, known) : check(now);
            changed.Add(detail);
            return now;
        }
        var cert = Take(FetchedDetails.Certificate, req.CertificateNo, a.Row.Text("CertificateNo").Trim(),
            v => StaffUserRules.CertificateNoPattern().IsMatch(v) ? null : "Please enter a valid Certificate Number.");
        var pan = Take(FetchedDetails.Pan, req.Pan?.ToUpperInvariant(), savedPan?.Trim().ToUpperInvariant() ?? "",
            v => ProfessionalVerification.NormalizePan(v) is null ? PanError : null);
        var name = Take(FetchedDetails.Name, req.UserName, a.Row.Text("UserName").Trim(),
            v => StaffUserRules.TryName(v, 100, true, out _) ? Zed.Core.Data.LegacyText.Problem(v, "name") : "Please enter the name (up to 100 characters).");
        var mail = Take(FetchedDetails.Email, req.EmailId, a.Row.Text("Email").Trim(), v => StaffUserRules.IsEmail(v) ? null : "Please enter a valid Email ID.");
        return error is null ? (new Identity(name, mail, cert, pan.Length > 0 ? pan : null, changed), null) : (null, error);
    }

    internal const string SaveCertificateSql = "UPDATE dbo.Users SET CertificateNo = @CertificateNo WHERE UserId = @UserId;";

    /// <summary>Api mode: the other portal's answer (name, e-mail, mobile).</summary>
    private async Task<(StaffUserRules.Professional? Found, string? Error)> ApiProfessionalAsync(ProfessionalApiConfig config, string cert, string pan, CancellationToken ct)
    {
        var r = await professionalApi.LookupAsync(config, cert, pan, ct);
        return r.Ok ? (new StaffUserRules.Professional(r.Name!, r.Email!, r.MobileNo!, null, null, null), null) : (null, r.Error);
    }

    public sealed record CreateRequest(
        string? AssessorType, string? CertificateNo, string? ProfessionalEmail, string? Address, string? PinCode,
        string? IdProofType, string? IdProofNumber, List<string>? States, List<string>? NicSectors, List<string>? AreasOfKnowledge,
        string? UserName = null, string? EmailId = null, string? MobileNo = null, string? SectorActivity = null, string? Pan = null,
        List<AssessorScope.Item>? Assessments = null, string? Verification = null);

    /// <summary>
    /// Creates an assessor under the signed-in agency (SP_INSERT_USER RoleId 3, CreatedBy = the agency; the
    /// procedure copies the agency's verification types). Agencies can only create assessors. Name, e-mail and
    /// mobile come from the professional lookup of the portal's verification mode (<see cref="ProfessionalVerification"/>:
    /// the training portal or another portal's API), or are typed by the agency when verification is off (the default;
    /// certificate number and PAN required); who may be added by more than one agency: <see cref="AssessorPeople"/>. The PAN is kept in
    /// Users.PanNo. The assessor is mailed a one-time link to set its password
    /// (<see cref="StaffWelcomeLogin"/>), and the generated password is never returned.
    /// </summary>
    /// <summary>2026-11-26: signed in as an incentive verification agency (desktop / onsite) or one of its sub-users.</summary>
    private bool IncentiveAgency => IsRole(UserRole.Agency) && (CurrentUser.SubRoles ?? []).Any(r =>
        r is global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.DesktopSubRole or global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.OnsiteSubRole);

    [HttpPost]
    [StaffRoles(UserRole.Agency)]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<StaffAgenciesController.CreatedUserResponse>> Create(CreateRequest req, CancellationToken ct)
    {
        if (host.IsConsultancy() && req.AssessorType == ConsultancyUsers.TechnicalExpert) return this.Problem400(ConsultancyUsers.NoTechnicalExperts);
        // 2026-11-26 (the user: "There is no certificate issuance" for an incentive scheme officer): typed, as a technical expert.
        if (IncentiveAgency) return await CreateOfficerAsync(req, ct);
        var verification = await ProfessionalVerification.ReadAsync(db, ct);
        var mode = verification.Mode;
        if (Changed(req.Verification, mode) is { } changed) return changed;
        // 2026-11-14: one kind of assessor; the agency ticks the levels and modes, and the old type follows them.
        (string Stored, string Type)? scope = null;
        // 2026-11-26: an incentive verification agency's assessor verifies schemes, never a certification level (the form sends none).
        if (IncentiveAgency) req = req with { Assessments = null, AssessorType = "Assessor" };
        if (!host.IsConsultancy() && req.Assessments is not null)
        {
            var (scopeText, map, scopeError) = AssessorScope.Validate(req.Assessments, await AssessorScope.FlowsAsync(db, log, ct));
            if (scopeError is not null) return this.Problem400(scopeError);
            scope = (scopeText!, AssessorScope.TypeOf(map!));
            req = req with { AssessorType = scope.Value.Type };
        }
        var (type, cert, error) = TypeAndCertificate(req.AssessorType, req.CertificateNo);
        if (error is not null) return this.Problem400(error);
        // The PAN: required with verification off and with the API, optional (checked when given) with the training portal.
        var pan = ProfessionalVerification.NormalizePan(req.Pan);
        if (pan is null && (mode != ProfessionalVerificationMode.TrainingPortal || !string.IsNullOrWhiteSpace(req.Pan))) return this.Problem400(PanError);
        string? mail = null, typedName = null, typedMobile = null;
        if (mode == ProfessionalVerificationMode.TrainingPortal)
        {
            mail = req.ProfessionalEmail?.Trim();
            if (!StaffUserRules.IsEmail(mail)) return this.Problem400("Please enter the registered Email Id.");
        }
        else if (mode == ProfessionalVerificationMode.Off)
        {
            if (!StaffUserRules.TryName(req.UserName, 100, true, out typedName)) return this.Problem400("Please enter the name (up to 100 characters).");
            if (Zed.Core.Data.LegacyText.Problem(typedName, "name") is { } unsavedName) return this.Problem400(unsavedName);
            mail = req.EmailId?.Trim();
            if (!StaffUserRules.IsEmail(mail)) return this.Problem400("Please enter a valid Email ID.");
            typedMobile = req.MobileNo?.Trim();
            if (typedMobile is null || !StaffUserRules.MobilePattern().IsMatch(typedMobile)) return this.Problem400("Please enter a valid 10 digit mobile number.");
        }
        var (sectors, areas) = await LoadOptionsAsync(ct);
        // 2026-11-21 (audit item 5): with a PAN card as ID proof the PAN is not asked twice; the PAN above is its number.
        var (values, valuesError) = ValidateCommon(req.Address, req.PinCode, req.IdProofType, req.IdProofNumber, null,
            req.States, req.NicSectors, req.AreasOfKnowledge, sectors, areas, existing: null, pan: pan, panMustMatch: true);
        if (valuesError is not null) return this.Problem400(valuesError);
        var (activity, activityError) = await ActivityAsync(req.SectorActivity, ct);
        if (activityError is not null) return this.Problem400(activityError);

        // 2027-01-02 (rule 81): a Silver/Gold assessor may work for several agencies, a Bronze assessor for one. A consultant's
        // certificate in use is refused except with the training portal, as before.
        IReadOnlySet<string>? samePerson = null;
        if (!host.IsConsultancy() || mode != ProfessionalVerificationMode.TrainingPortal)
        {
            var bronze = scope is { } ticked ? AssessorScope.Parse(ticked.Stored).ContainsKey("Bronze") : type == StaffUserRules.AssessorTypeBronze;
            (var personError, samePerson) = await PersonAsync(cert!, pan, bronze, ct);
            if (personError is not null) return this.Problem400(personError);
        }

        StaffUserRules.Professional? professional;
        string? message;
        switch (mode)
        {
            case ProfessionalVerificationMode.TrainingPortal:
                (professional, message) = await StaffUserRules.LookupProfessionalAsync(db, CurrentUser, LookupType(type!), cert!, mail!, ct);
                break;
            case ProfessionalVerificationMode.Api:
                (professional, message) = await ApiProfessionalAsync(verification.Api, cert!, pan!, ct);
                mail = professional?.Email;
                break;
            default:
                // Verification off: the agency's typed details.
                professional = new StaffUserRules.Professional(typedName!, mail!, typedMobile!, null, null, null);
                message = null;
                break;
        }
        if (professional is null) return this.Problem400(message!);
        if (await StaffContacts.TakenAsync(db, UserRole.DesktopAssessor, professional.Email, professional.MobileNo, null, log, ct, samePerson) is { } taken) return this.Problem400(taken);

        var password = SecureRandom.Password();
        var stored = Passwords.StoredValueFor(password);
        var parameters = host.IsConsultancy()
            ? ConsultancyParameters(values!, null, ConsultancyUsers.ConsultantRole, professional.Name, professional.Email, professional.MobileNo, stored, cert, mail)
            : Parameters(values!, null, professional.Name, professional.Email, professional.MobileNo, stored, type, cert, mail);
        log.LogInformation("Assessor being added with professional verification {Mode} by {Actor}", mode, UserId);
        // 2026-11-21: what the account is created with, for its History.
        var history = Profile(professional.Name, professional.Email, professional.MobileNo, values!, sectors, cert, host.IsConsultancy() ? ConsultancyUsers.Consultant : type,
            mail, pan, activity, scope is null ? null : AssessorScope.Parse(scope.Value.Stored));
        return await InsertAsync(parameters, professional.Name, professional.Email, professional.MobileNo, password,
            type == StaffUserRules.AssessorTypeBronze, type!, ct, activity, pan, scope?.Stored, history, fetched: FetchedDetails.Of(mode));
    }

    /// <summary>
    /// 2026-11-26: an incentive verification agency's Verification Officer (RoleId 3): not a certified professional, so the agency
    /// types the name, e-mail and mobile number; no certificate, PAN, lookup or certification levels.
    /// </summary>
    private async Task<ActionResult<StaffAgenciesController.CreatedUserResponse>> CreateOfficerAsync(CreateRequest req, CancellationToken ct)
    {
        if (!StaffUserRules.TryName(req.UserName, 100, true, out var name)) return this.Problem400("Please enter the name (up to 100 characters).");
        if (Zed.Core.Data.LegacyText.Problem(name, "name") is { } unsaved) return this.Problem400(unsaved);
        var mail = req.EmailId?.Trim();
        if (!StaffUserRules.IsEmail(mail)) return this.Problem400("Please enter a valid Email ID.");
        var mobile = req.MobileNo?.Trim();
        if (mobile is null || !StaffUserRules.MobilePattern().IsMatch(mobile)) return this.Problem400("Please enter a valid 10 digit mobile number.");
        var (sectors, areas) = await LoadOptionsAsync(ct);
        var (values, valuesError) = ValidateCommon(req.Address, req.PinCode, req.IdProofType, req.IdProofNumber, null,
            req.States, req.NicSectors, req.AreasOfKnowledge, sectors, areas, existing: null);
        if (valuesError is not null) return this.Problem400(valuesError);
        var (activity, activityError) = await ActivityAsync(req.SectorActivity, ct);
        if (activityError is not null) return this.Problem400(activityError);

        var password = SecureRandom.Password();
        const string type = StaffUserRules.AssessorTypeAssessor;
        return await InsertAsync(Parameters(values!, null, name!, mail!, mobile, Passwords.StoredValueFor(password), type, null, null),
            name!, mail!, mobile, password, bronze: false, type, ct, activity,
            history: Profile(name!, mail!, mobile, values!, sectors, null, type, null, null, activity, null), officer: true);
    }

    /// <summary>Hashes for the passwords set here (docs/PASSWORDS.md); <c>password</c> below is the generated one (mailed only when set-password links are off), the procedure gets its stored value.</summary>
    private PasswordStore Passwords => PasswordStore.For(db, HttpContext.RequestServices);

    /// <summary>SP_INSERT_USER, then the new id (selected first by main's procedure, looked up by name otherwise) and the welcome mail.</summary>
    private async Task<ActionResult<StaffAgenciesController.CreatedUserResponse>> InsertAsync(
        object parameters, string name, string email, string mobile, string password, bool bronze, string type, CancellationToken ct,
        string? activity = null, string? pan = null, string? scope = null, AccountProfile? history = null, bool officer = false,
        IReadOnlyList<string>? fetched = null)
    {
        var result = await db.QueryProcMultipleAsync("SP_INSERT_USER", parameters, ct);
        var newId = result.Scalar(0);
        if (!StaffUserRules.IsUserId(newId))
        {
            // ZED_CONSULTANT's SP_INSERT_USER does not select the new consultant id.
            var found = (await db.QueryProcMultipleAsync("SP_GET_USER_DETAILS_BY_NAME",
                new { UserName = name, MobileNo = mobile, EmailId = email }, ct))[0].FirstOrDefault();
            newId = found?.Text("UserId");
        }
        if (!StaffUserRules.IsUserId(newId))
        {
            log.LogError("SP_INSERT_USER did not return the id of the new assessor created by {Actor}", UserId);
            return this.Problem400("The assessor could not be created. Please try again.");
        }
        log.LogInformation("Assessor {NewUserId} ({Type}) created by agency {Actor}", newId, type, UserId);
        // 2026-12-10 (the user: the consultant organisation saw an error pop-up although "the consultant is added in the system" and
        // no login mail came): from here on the account exists, so no step may answer an error; one that fails is logged and named
        // in the answer, and the list's "Send reset link" gives the login (StaffPasswordResets).
        async Task<bool> AfterInsert(string what, Func<Task<bool>> step)
        {
            try { return await step(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Assessor {NewUserId} created by {Actor}, but {Step} failed", newId, UserId, what);
                return false;
            }
        }
        var passwordSet = await AfterInsert("setting the password", async () => { await Passwords.SetAsync(newId!, password, ct); return true; });
        var activitySaved = activity is null || await AfterInsert("saving the sector activity", () => UserSectorActivity.SaveAsync(db, newId!, activity, log, ct));
        // The legacy procedure does not know Users.PanNo (migration 0068), so it is written after it.
        var panSaved = pan is null || await AfterInsert("saving the PAN", () => ProfessionalVerification.SavePanAsync(db, newId!, pan, log, ct));
        if (panSaved && pan is not null && host.System == PortalSystem.Main)
            await AfterInsert("copying the PAN to surveillance", async () => { await ProfessionalVerification.CopyPanToSurveillanceAsync(db, newId!, pan, log, ct); return true; });
        // 2027-01-02 (rule 90): what the edit page may not change while a check is on.
        await AfterInsert("keeping which details were fetched", () => FetchedDetails.SaveAsync(db, newId!, fetched ?? [], log, ct));
        var scopeSaved = scope is null || await AfterInsert("saving the levels and modes", () => AssessorScope.SaveAsync(db, newId!, scope, type, log, ct));
        if (history is not null)
            await AfterInsert("recording the History", async () =>
            {
                await StaffUserActions.RecordChangesAsync(this, db, newId!, (int)UserRole.DesktopAssessor, UserBlockHistory.Created, null, history, log, ct);
                return true;
            });

        var subject = host.IsConsultancy()
            ? "Consultant Login Details under “MSME Sustainable (ZED) Certification” - " + newId
            : officer ? "Verification Officer Login Details for the ZED incentive schemes - " + newId
            : (bronze ? "Bronze Assessor" : "Assessor") + " Login Details for “MSME Sustainable (ZED) Certification” - " + newId;
        // A one-time link to set the password, not the password (StaffWelcomeLogin); the office's copy has neither.
        // Without the password set, a mailed password would not work: the mail then carries no password (a set-password link only).
        var sent = await AfterInsert("sending the login mail", async () =>
        {
            var login = await StaffWelcomeLogin.ForAsync(HttpContext, newId!, (int)UserRole.DesktopAssessor, password, UserId, ct);
            if (!passwordSet && login.SetPasswordUrl is null) return false;
            return await Mail.SendWelcomeAsync<StaffAssessorRegisteredEmail>(email, subject, login.AddTo(new()
                {
                    [nameof(StaffAssessorRegisteredEmail.UserId)] = newId,
                    [nameof(StaffAssessorRegisteredEmail.AgencyName)] = CurrentUser.UserName,
                    [nameof(StaffAssessorRegisteredEmail.IsBronzeAssessor)] = bronze,
                    [nameof(StaffAssessorRegisteredEmail.LoginUrl)] = Mail.LoginUrl,
                    [nameof(StaffAssessorRegisteredEmail.Consultancy)] = host.IsConsultancy(),
                }), ct);
        });
        return new StaffAgenciesController.CreatedUserResponse((sent
            ? $"User created successfully. The login details have been sent to {email}."
            : NotMailed)
            + (activitySaved ? "" : UserSectorActivity.NotSaved) + (panSaved ? "" : ProfessionalVerification.PanNotSaved)
            + (scopeSaved ? "" : AssessorScope.NotSaved), newId);
    }

    /// <summary>The answer of a created account whose login mail did not go (the list's "Send reset link" sends the login).</summary>
    public const string NotMailed = "User created, but the e-mail with the login details could not be sent. Please use \u201cSend reset link\u201d in the list to send the login, or contact the ZED support team.";

    public sealed record UpdateRequest(
        string? Address, string? PinCode, string? IdProofType, string? IdProofNumber, List<string>? States, List<string>? NicSectors,
        List<string>? AreasOfKnowledge, string? ReasonForRejection, string? SectorActivity = null, string? MobileNo = null,
        List<AssessorScope.Item>? Assessments = null, string? UserName = null, string? EmailId = null, string? CertificateNo = null, string? Pan = null);

    /// <summary>
    /// Updates an assessor (SP_UPDATE_USER RoleId 3; on main the procedure also writes the ZED_SURVEILLANCE copy). An empty ID proof
    /// number keeps the stored one. 2027-01-02 (rule 90, the user: "If button is off, anything can be changed with history"): also the
    /// name, e-mail, certificate number and PAN, by the agency or the Master Admin; with a check on, what was fetched for the person
    /// stays (<see cref="FetchedDetails"/>). The user id never changes, so neither does the sign-in.
    /// 2027-01-02 (rule 80): with a check on (<see cref="ProfessionalVerification"/>) the edit does not get round it: a new mobile
    /// number must be the register's, levels beyond Bronze need a certificate the training portal has for them, and a PAN card
    /// must be the PAN saved.
    /// </summary>
    [HttpPut("{userId}")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Update(string userId, UpdateRequest req, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        var (sectors, areas) = await LoadOptionsAsync(ct);
        var verification = await ProfessionalVerification.ReadAsync(db, ct);
        var typedPerson = await IsTypedPersonAsync(a, ct);
        var fetched = await FetchedDetails.OfUserAsync(db, a.UserId, log, ct);
        var locked = FetchedDetails.Locked(verification.Mode, typedPerson, fetched);
        var storedPan = a.Row.Text("PanNo") is { Length: > 0 } p ? p : await ProfessionalVerification.PanOfAsync(db, a.UserId, log, ct);
        var (identity, identityError) = IdentityOf(a, storedPan, req, locked, verification.Mode, fetched is not null);
        if (identityError is not null) return this.Problem400(identityError);
        // A PAN card without a number: the assessor's PAN (Users.PanNo), as the form shows it. A new PAN is the card's number too.
        var panCard = string.Equals(req.IdProofType?.Trim(), StaffUserRules.IdProofPan, StringComparison.OrdinalIgnoreCase);
        var newPan = panCard && identity!.Has(FetchedDetails.Pan) ? identity.Pan : null;
        if (newPan is not null && string.IsNullOrWhiteSpace(req.IdProofNumber)) req = req with { IdProofNumber = newPan };
        var savedPan = newPan ?? (panCard && string.IsNullOrWhiteSpace(req.IdProofNumber) ? ProfessionalVerification.NormalizePan(storedPan) : null);
        var (values, error) = ValidateCommon(req.Address, req.PinCode, req.IdProofType, req.IdProofNumber, req.ReasonForRejection,
            req.States, req.NicSectors, req.AreasOfKnowledge, sectors, areas, existing: a, pan: savedPan, panMustMatch: newPan is not null);
        if (error is not null) return this.Problem400(error);
        var (activity, activityError) = await ActivityAsync(req.SectorActivity, ct, IsRole(UserRole.MasterAdmin) ? a.Row.Text("CreatedBy").Trim() : null);
        if (activityError is not null) return this.Problem400(activityError);
        (string Stored, string Type)? scope = null;
        if (!host.IsConsultancy() && req.Assessments is not null && !typedPerson)
        {
            var (scopeText, map, scopeError) = AssessorScope.Validate(req.Assessments, await AssessorScope.FlowsAsync(db, log, ct));
            if (scopeError is not null) return this.Problem400(scopeError);
            scope = (scopeText!, AssessorScope.TypeOf(map!));
        }
        var verified = verification.Mode != ProfessionalVerificationMode.Off && !typedPerson;
        if (verified && newPan is null && await PanCardErrorAsync(a, req.IdProofType, req.IdProofNumber, ct) is { } panError) return this.Problem400(panError);
        // Bronze only so far (a Bronze assessor's certificate is enough), now other levels too.
        if (verified && verification.Mode == ProfessionalVerificationMode.TrainingPortal && scope?.Type == StaffUserRules.AssessorTypeAssessor
            && a.Row.Text("AssessorType") == StaffUserRules.AssessorTypeBronze && await OtherLevelsErrorAsync(a, ct) is { } levelsError)
            return this.Problem400(levelsError);
        IReadOnlySet<string>? samePerson = null;
        if (!typedPerson && (identity!.Has(FetchedDetails.Certificate) || identity.Has(FetchedDetails.Pan)))
        {
            (var personError, samePerson) = await ChangedPersonAsync(a, identity, scope?.Stored, values!.IdProofType, values.IdProofNumber, ct);
            if (personError is not null) return this.Problem400(personError);
        }
        else if (await BronzeErrorAsync(a, scope?.Stored, values!.IdProofType, values.IdProofNumber, ct) is { } bronzeError) return this.Problem400(bronzeError);
        // 2026-12-05 (the product owner, after Data health): the assessor type is mandatory. An assessor saved before without one
        // (Data health lists them) gets it on this save: its levels and modes must be ticked (they decide the type).
        if (!host.IsConsultancy() && !typedPerson && scope is null && string.IsNullOrWhiteSpace(a.Row.Text("AssessorType")))
            return this.Problem400(TypeRequiredMessage);

        var r = a.Row;
        var mobile = r.Text("MobileNo");
        var newMobile = StaffContacts.Changed(mobile, req.MobileNo ?? mobile) is not null;
        if (newMobile)
        {
            mobile = req.MobileNo!.Trim();
            if (locked.Contains(FetchedDetails.Mobile))
            {
                // Not typed, but the number the register has now may be taken over (rule 80).
                if (await MobileErrorAsync(verification, a, mobile, ct) is { } mobileError) return this.Problem400(mobileError);
            }
            else if (!StaffUserRules.MobilePattern().IsMatch(mobile)) return this.Problem400("Please enter a valid 10 digit mobile number.");
        }
        var (name, mail) = (identity!.Has(FetchedDetails.Name) ? identity.Name : r.Text("UserName"), identity.Has(FetchedDetails.Email) ? identity.Email : r.Text("Email"));
        if (await StaffContacts.TakenAsync(db, UserRole.DesktopAssessor, StaffContacts.Changed(r.Text("Email"), mail), StaffContacts.Changed(r.Text("MobileNo"), mobile),
            a.UserId, log, ct, newMobile || identity.Has(FetchedDetails.Email) ? samePerson ?? await SamePersonAsync(a, ct) : null) is { } taken)
            return this.Problem400(taken);
        // 2026-11-21 (the product owner: profile edits in the History): the profile before the save, for the change list.
        var before = await StaffUserActions.HistoryProfileAsync(async () => Profile(r.Text("UserName"), r.Text("Email"), r.Text("MobileNo"),
            new AssessorValues(r.Text("Address"), r.Text("Pincode"), r.Text("IdProofType"), r.Text("IdProofNumber"), null, a.States, a.NicSectors, a.AreasOfKnowledge),
            sectors, r.Text("CertificateNo"), null, null, storedPan ?? "",
            host.IsConsultancy() ? null : r.Text("SectorActivity") is { Length: > 0 } sa ? sa : await UserSectorActivity.OfUserAsync(db, a.UserId, log, ct),
            scope is null ? null : await AssessorScope.OfUserAsync(db, a.UserId, log, ct)), a.UserId, log);
        await db.ExecuteProcAsync("SP_UPDATE_USER", host.IsConsultancy()
            ? ConsultancyParameters(values!, a.UserId, int.Parse(r.Text("RoleId")), name, mail, mobile, null, null, null)
            : Parameters(values!, a.UserId, name, mail, mobile, null, null, null, null), ct);
        // The procedure writes neither the certificate number nor the PAN.
        if (identity.Has(FetchedDetails.Certificate)) await db.ExecuteSqlAsync(SaveCertificateSql, new { a.UserId, CertificateNo = identity.Certificate }, ct);
        var panSaved = !identity.Has(FetchedDetails.Pan) || await ProfessionalVerification.SavePanAsync(db, a.UserId, identity.Pan!, log, ct);
        if (panSaved && identity.Has(FetchedDetails.Pan) && host.System == PortalSystem.Main)
            await ProfessionalVerification.CopyPanToSurveillanceAsync(db, a.UserId, identity.Pan!, log, ct);
        // A fetched detail changed by hand (the setting is off) is a typed one from now on.
        var typedNow = identity.Changed.Concat(newMobile && !locked.Contains(FetchedDetails.Mobile) ? [FetchedDetails.Mobile] : []).ToList();
        if (fetched is not null && fetched.Intersect(typedNow).Any()) await FetchedDetails.SaveAsync(db, a.UserId, fetched.Except(typedNow), log, ct);
        if (mobile != r.Text("MobileNo")) log.LogInformation("Mobile number of {UserId} changed by {Actor}", a.UserId, UserId);
        var activitySaved = activity is null || await UserSectorActivity.SaveAsync(db, a.UserId, activity, log, ct);
        var scopeSaved = scope is null || await AssessorScope.SaveAsync(db, a.UserId, scope.Value.Stored, scope.Value.Type, log, ct);
        log.LogInformation("Assessor {UserId} updated by {Actor}", a.UserId, UserId);
        if (before is not null)
            await StaffUserActions.RecordChangesAsync(this, db, a.UserId, int.TryParse(r.Text("RoleId"), out var roleId) ? roleId : (int)UserRole.DesktopAssessor,
                UserBlockHistory.Edited, before, Profile(name, mail, mobile, values!, sectors, identity.Certificate, null, null, identity.Pan ?? "",
                    host.IsConsultancy() ? null : activity, scope is null ? null : AssessorScope.Parse(scope.Value.Stored)), log, ct);
        // M12: a staff user's edit ends its sessions; the next sign-in reads the account as it is now.
        await SessionStamps.EndSessionsAsync(db, host.System, a.UserId, log, ct);
        return new MessageResponse("User updated successfully." + (activitySaved ? "" : UserSectorActivity.NotSaved) + (panSaved ? "" : ProfessionalVerification.PanNotSaved) + (scopeSaved ? "" : AssessorScope.NotSaved));
    }

    /// <summary>An edit of an assessor without an assessor type that does not tick its levels and modes (the form's own wording: staff.assessorForm.error.noScope).</summary>
    public const string TypeRequiredMessage = "Please tick at least one certification level and mode the assessor may assess: the assessor type is required.";

    /// <param name="Period">2026-12-10: a block's duration (7d, 15d, 1m, 3m, 6m, 1y, date, lifetime; empty = lifetime).</param>
    /// <param name="Until">2026-12-10: the yyyy-MM-dd of Period "date".</param>
    public sealed record ReasonRequest(string? Reason, string? Period = null, string? Until = null);

    [HttpPost("{userId}/block")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Block(string userId, ReasonRequest req, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        if (!StaffUserRules.TryText(req.Reason, 2000, required: true, multiline: true, out var reason))
            return this.Problem400("Please enter the reason for blocking (up to 2000 characters).");
        if (StaffUserActions.PeriodError(req.Period, req.Until, out var period) is { } periodError) return this.Problem400(periodError);
        return await StaffUserActions.BlockAsync(this, db, host, Mail, a, reason!, UserId, log, ct, period);
    }

    /// <summary>
    /// Unblocks an assessor, unless its certificate is now attached to another active Bronze Assessor
    /// (the old page hid the button in that case; this is now also checked on the server). 2027-01-02 (rule 81): by person, and also
    /// when this login is the one ticked for Bronze; two Silver/Gold logins with two agencies may both be active.
    /// </summary>
    [HttpPost("{userId}/unblock")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Unblock(string userId, ReasonRequest? req, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        if (StaffUserActions.ReasonError(req?.Reason, block: false, out var reason) is { } reasonError) return this.Problem400(reasonError);
        // Main only: consultants have no Bronze.
        if (!host.IsConsultancy() && await AssessorPeople.UnblockRefusalAsync(db, a.UserId, log, ct) is { } elsewhere) return this.Problem400(elsewhere);
        return await StaffUserActions.UnblockAsync(this, db, host, Mail, a, reason!, UserId, log, ct);
    }

    /// <summary>E-mails the assessor a link to set a new password (MasterAdmin, or the agency that manages the assessor).</summary>
    [HttpPost("{userId}/password-reset")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> PasswordReset(string userId, [FromServices] StaffPasswordResets resets, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        return this.ToResponse(await resets.SendByAdminAsync(a.UserId, CurrentUser, HttpContext.Connection.RemoteIpAddress?.ToString(), ct));
    }

    public sealed record MobileRequest(string? MobileNo);

    [HttpPost("{userId}/mobile")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> ResetMobile(string userId, MobileRequest req, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        var role = host.IsConsultancy() && a.Row.Text("RoleId") == "33" ? (UserRole)ConsultancyUsers.TechnicalExpertRole : UserRole.DesktopAssessor;
        // 2027-01-02 (rule 80): with a check on, a new number must be the register's here too.
        var verification = await ProfessionalVerification.ReadAsync(db, ct);
        if (verification.Mode != ProfessionalVerificationMode.Off && StaffContacts.Changed(a.Row.Text("MobileNo"), req.MobileNo) is { } mobile
            && await MobileLockedAsync(verification.Mode, a, ct) && await MobileErrorAsync(verification, a, mobile.Trim(), ct) is { } error) return this.Problem400(error);
        return await StaffUserActions.ResetMobileAsync(this, db, a, role, req.MobileNo, UserId, log, ct, await SamePersonAsync(a, ct));
    }

    public sealed record RegisteredMobile(string MobileNo);

    /// <summary>
    /// 2027-01-02 (rule 80): with a check on, the mobile number is not typed on the edit page either: this reads the one the
    /// training portal (or the other portal's API) has now for the person, and the save checks it again.
    /// </summary>
    [HttpPost("{userId}/registered-mobile")]
    [StaffRoles(UserRole.Agency)]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<RegisteredMobile>> MobileOfRegister(string userId, CancellationToken ct)
    {
        var a = await FindAsync(userId, ct);
        if (a is null) return NotFound();
        var verification = await ProfessionalVerification.ReadAsync(db, ct);
        if (!await MobileLockedAsync(verification.Mode, a, ct)) return this.Problem400(ProfessionalVerification.OffLookupMessage);
        var r = await RegisterAsync(verification, a, ct);
        return r.Ok ? new RegisteredMobile(r.MobileNo!) : this.Problem400(r.Error!);
    }

    /// <summary>2027-01-02 (rule 90): the mobile number was fetched (or that is not known) and a check is on: only the register's number is taken.</summary>
    private async Task<bool> MobileLockedAsync(ProfessionalVerificationMode mode, ManagedUser a, CancellationToken ct) =>
        mode != ProfessionalVerificationMode.Off
        && FetchedDetails.Locked(mode, await IsTypedPersonAsync(a, ct), await FetchedDetails.OfUserAsync(db, a.UserId, log, ct)).Contains(FetchedDetails.Mobile);

    /// <summary>A person who is no certified professional and is always typed: an incentive agency's verification officer, an old technical expert.</summary>
    private async Task<bool> IsTypedPersonAsync(ManagedUser a, CancellationToken ct) =>
        IncentiveAgency || a.Row.Text("RoleId") == ConsultancyUsers.TechnicalExpertRole.ToString()
        || (!host.IsConsultancy() && a.Row.Text("CertificateNo").Trim().Length == 0
            && (await global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.IdsAsync(db, log, ct)).Contains(a.Row.Text("CreatedBy").Trim()));

    /// <summary>What the register of the Admin's mode has now for a person already added.</summary>
    private async Task<ProfessionalApiResult> RegisterAsync(ProfessionalVerification.Current verification, ManagedUser a, CancellationToken ct)
    {
        static ProfessionalApiResult Fail(string error) => new(null, null, null, error);
        var cert = a.Row.Text("CertificateNo").Trim();
        if (cert.Length == 0) return Fail("No certificate number is saved for this login, so its details cannot be checked.");
        if (verification.Mode == ProfessionalVerificationMode.TrainingPortal)
            return await ProfessionalVerification.TrainingRecordAsync(db, host.IsConsultancy(), cert, a.Row.Text("ProfessionalEmailId"), a.Row.Text("Email"), log, ct);
        return await PanOfAsync(a, ct) is { } pan
            ? await professionalApi.LookupAsync(verification.Api, cert, pan, ct)
            : Fail("No PAN is saved for this login, so its details cannot be checked with the other portal.");
    }

    /// <summary>The person's PAN: Users.PanNo, else its PAN card.</summary>
    private async Task<string?> PanOfAsync(ManagedUser a, CancellationToken ct) =>
        ProfessionalVerification.NormalizePan(a.Row.Text("PanNo") is { Length: > 0 } p ? p : await ProfessionalVerification.PanOfAsync(db, a.UserId, log, ct))
        ?? (a.Row.Text("IdProofType") == StaffUserRules.IdProofPan ? ProfessionalVerification.NormalizePan(a.Row.Text("IdProofNumber")) : null);

    private async Task<string?> MobileErrorAsync(ProfessionalVerification.Current verification, ManagedUser a, string mobile, CancellationToken ct)
    {
        var r = await RegisterAsync(verification, a, ct);
        if (!r.Ok) return "The mobile number was not changed. " + r.Error;
        return r.MobileNo == mobile ? null : verification.Mode == ProfessionalVerificationMode.Api
            ? "The mobile number comes from the other portal and cannot be typed here. Please have it changed there first."
            : "The mobile number comes from the training portal and cannot be typed here. Please have it changed there first.";
    }

    private async Task<string?> OtherLevelsErrorAsync(ManagedUser a, CancellationToken ct)
    {
        var cert = a.Row.Text("CertificateNo").Trim();
        if (!cert.StartsWith(ProfessionalVerification.AssessorCertificate, StringComparison.OrdinalIgnoreCase))
            return "This assessor's certificate is for Bronze only. To assess other levels, please add the person again with an assessor certificate (it starts with AS).";
        var r = await ProfessionalVerification.TrainingRecordAsync(db, false, cert, a.Row.Text("ProfessionalEmailId"), a.Row.Text("Email"), log, ct);
        // The certificate is what counts here; a missing mobile number in the record does not matter.
        return r.Ok || r.Error == ProfessionalVerification.TrainingNoMobile ? null : "The new levels were not saved. " + r.Error;
    }

    /// <summary>A PAN card number typed on the edit must be the PAN saved (as on the Add form); the number already stored stays.</summary>
    private async Task<string?> PanCardErrorAsync(ManagedUser a, string? type, string? number, CancellationToken ct)
    {
        var typed = number?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(typed) || type?.Trim() != StaffUserRules.IdProofPan) return null;
        if (a.Row.Text("IdProofType") == StaffUserRules.IdProofPan && a.Row.Text("IdProofNumber").Trim().ToUpperInvariant() == typed) return null;
        return await PanOfAsync(a, ct) is { } pan && pan != typed ? "The PAN Card number must be the PAN saved for this login." : null;
    }

    private async Task<ManagedUser?> FindAsync(string userId, CancellationToken ct)
    {
        var a = host.IsConsultancy()
            ? await StaffUserRules.LoadAnyAsync(db, userId, ConsultancyUsers.AssessorRoles, ct)
            : await StaffUserRules.LoadAsync(db, userId, UserRole.DesktopAssessor, ct);
        // 2026-12-19 (security review M-06): an operation admin only the assessors of its agencies.
        return a is not null && StaffUserRules.CanManage(CurrentUser, a, UserRole.DesktopAssessor)
            && await StaffUserRules.InLoginScopeAsync(HttpContext, a, UserRole.DesktopAssessor, ct) ? a : null;
    }

    /// <summary>
    /// 2026-11-21: the assessor's / consultant's profile as its History records it (NIC sectors by name, the ID proof number as the
    /// pages show it, the levels and modes as "Silver: Remote"). The fields given as null (certificate, type, professional e-mail,
    /// PAN on an edit; activity and levels where not saved) are left out.
    /// </summary>
    private static AccountProfile Profile(string name, string? email, string? mobile, AssessorValues v, IReadOnlyList<Sector> sectors, string? certificateNo,
        string? type, string? professionalEmail, string? pan, string? activity, IReadOnlyDictionary<string, HashSet<char>>? assessments)
    {
        var sectorNames = sectors.GroupBy(s => s.SectorCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SectorName, StringComparer.OrdinalIgnoreCase);
        var p = new AccountProfile().Add("name", name).Add("email", email).Add("mobile", mobile);
        if (certificateNo is not null) p.Add("certificateNo", certificateNo);
        if (type is not null) p.Add("assessorType", type);
        if (professionalEmail is not null) p.Add("professionalEmail", professionalEmail);
        if (pan is not null) p.Add("pan", pan);
        p.Add("address", v.Address).Add("pin", v.PinCode).Add("idProofType", v.IdProofType)
            .Add("idProofNumber", StaffUserRules.ShowIdProof(v.IdProofType, v.IdProofNumber))
            .Add("states", v.States)
            .Add("nicSectors", v.NicSectors.Select(c => sectorNames.GetValueOrDefault(c.Trim()) is { Length: > 0 } n ? n : c))
            .Add("areasOfKnowledge", v.Areas);
        if (activity is not null) p.Add("activity", activity);
        if (assessments is not null)
            p.Add("assessments", AssessorScope.Items(assessments).SelectMany(i => i.Modes.Select(m => $"{LevelRegistry.NameOf(i.Level)}: {m}")));
        return p;
    }

    private async Task<(List<Sector> Sectors, List<string> Areas)> LoadOptionsAsync(CancellationToken ct)
    {
        var sectors = (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct))[0]
            .Select(r => new Sector(r.Text("SectorCode"), r.Text("SectorName"), Zed.Portal.Features.Staff.Masters.StaffMastersController.SectorDisabled(r))).Where(s => s.SectorCode.Length > 0).ToList();
        var areas = (await db.QueryProcMultipleAsync("SP_MASTER_GET_AREA_OF_KNOWLEDGE", null, ct))[0]
            .Select(r => r.Text("AreaOfknowledge")).Where(s => s.Length > 0).Distinct().ToList();
        return (sectors, areas);
    }

    /// <summary>@AssessorType of the professional lookup: Main's assessor type, or "3" (consultant) on Consultancy.</summary>
    private string LookupType(string type) => host.IsConsultancy() ? ConsultancyUsers.LookupAssessorType : type;

    private (string? Type, string? Cert, string? Error) TypeAndCertificate(string? type, string? cert)
    {
        if (host.IsConsultancy()) type ??= ConsultancyUsers.Consultant;
        if (type is null || !(host.IsConsultancy() ? type == ConsultancyUsers.Consultant : StaffUserRules.AssessorTypes.Contains(type)))
            return (null, null, "Assessor Type required.");
        var c = cert?.Trim();
        if (c is null || !StaffUserRules.CertificateNoPattern().IsMatch(c)) return (null, null, "Please enter a valid Certificate Number.");
        return (type, c, null);
    }

    private sealed record AssessorValues(
        string Address, string PinCode, string IdProofType, string IdProofNumber, string? ReasonForRejection,
        List<string> States, List<string> NicSectors, List<string> Areas);

    private static (AssessorValues? Values, string? Error) ValidateCommon(
        string? address, string? pinCode, string? idProofType, string? idProofNumber, string? reasonForRejection,
        List<string>? states, List<string>? nicSectors, List<string>? areasOfKnowledge, List<Sector> sectors, List<string> areas,
        ManagedUser? existing, string? pan = null, bool panMustMatch = false)
    {
        // On update, values already stored on the assessor stay allowed even if the lists changed since.
        if (!StaffUserRules.TryText(address, 2000, true, true, out var addr)) return (null, "Please enter the assessor address (up to 2000 characters).");
        if (Zed.Core.Data.LegacyText.Problem(addr, "address") is { } unsaved) return (null, unsaved);
        var pin = pinCode?.Trim();
        if (pin is null || !StaffUserRules.PinCodePattern().IsMatch(pin)) return (null, "Please enter a valid 6 digit PinCode.");
        var number = idProofNumber?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(number) && existing is not null && existing.Row.Text("IdProofType") == idProofType &&
            existing.Row.Text("IdProofNumber").Length > 0)
            number = existing.Row.Text("IdProofNumber");
        // The PAN card's number is the PAN (2026-11-21): taken from it when empty; a different number is refused on create.
        if (string.Equals(idProofType?.Trim(), StaffUserRules.IdProofPan, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(pan))
        {
            if (string.IsNullOrEmpty(number)) number = pan;
            else if (panMustMatch && number != pan) return (null, "The PAN Card number must be the PAN entered above.");
        }
        if (StaffUserRules.IdProofError(idProofType, number) is { } idError) return (null, idError);
        var st = StaffUserRules.OnlyAllowed(states, StaffUserRules.States.Concat(existing?.States ?? []));
        if (st is null) return (null, "Please select valid states.");
        var nic = StaffUserRules.OnlyAllowed(nicSectors, sectors.Where(s => !s.Disabled).Select(s => s.SectorCode).Concat(existing?.NicSectors ?? []));
        if (nic is null) return (null, "Please select valid NIC sectors.");
        var ak = StaffUserRules.OnlyAllowed(areasOfKnowledge, areas.Concat(existing?.AreasOfKnowledge ?? []));
        if (ak is null) return (null, "Please select valid areas of knowledge and expertise.");
        if (!StaffUserRules.TryText(reasonForRejection, 2000, false, true, out var reason)) return (null, "The reason for block can be up to 2000 characters.");
        return (new AssessorValues(addr!, pin, idProofType!, number!, reason, st, nic, ak), null);
    }

    /// <summary>ZED_CONSULTANT's SP_INSERT_USER / SP_UPDATE_USER for a consultant (3) or technical expert (33).</summary>
    private object ConsultancyParameters(AssessorValues v, string? existingUserId, int roleId, string name, string emailId, string mobile,
        string? password, string? certificateNo, string? professionalEmail) =>
        ConsultancyUsers.Parameters(existingUserId, name, password, roleId, emailId, mobile, UserId, null, v.Address, v.PinCode,
            v.States, v.NicSectors, v.Areas, v.IdProofType, v.IdProofNumber, null, false, false, false, v.ReasonForRejection,
            null, [], certificateNo, professionalEmail);

    /// <summary>Parameters of SP_INSERT_USER / SP_UPDATE_USER for RoleId 3 (as UserHelper.AddAssessors).</summary>
    private object Parameters(AssessorValues v, string? existingUserId, string name, string emailId, string mobile, string? password,
        string? assessorType, string? certificateNo, string? professionalEmail) => new
    {
        UserId = existingUserId,
        UserName = name,
        SpocName = (string?)null,
        RoleId = (int)UserRole.DesktopAssessor,
        Email = emailId,
        MobileNo = mobile,
        CreatedBy = UserId,
        v.Address,
        v.PinCode,
        GstNumber = (string?)null,
        v.IdProofType,
        DesktopVerification = false,
        SiteVerification = false,
        FinancialVerification = false,
        v.IdProofNumber,
        Password = password,
        v.ReasonForRejection,
        AssessorType = assessorType,
        CertificateNo = certificateNo,
        ProfessionalEmail = professionalEmail,
        OrgPartnerId = (string?)null,
        PreferredStates = StaffUserRules.Csv(v.States),
        NicSectors = StaffUserRules.Csv(v.NicSectors),
        AreaOfknowledge = StaffUserRules.Csv(v.Areas),
    };
}
