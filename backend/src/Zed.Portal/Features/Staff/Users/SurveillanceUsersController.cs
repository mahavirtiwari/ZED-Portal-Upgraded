using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.PasswordReset;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// Surveillance agencies and assessors (ZEDCS_SURVEILLANCE User/AssessmentAgencies "Bronze Surveillance Agencies",
/// CertificationBodies, User/Assessors, Block / UnBlock). Accounts are mastered in main: main's SP_INSERT_USER /
/// SP_UPDATE_USER / SP_BLOCK_UNBLOCK_USER also write ZED_SURVEILLANCE.Users, so nothing is created or renamed here
/// (ZED_SURVEILLANCE's own SP_INSERT_USER is not called).
/// <para>
/// What is managed here, in this database only:
/// <list type="bullet">
/// <item>Bronze surveillance: Users.AllowBronzeSurveillance (+ ReasonForRejectionForBS when disabled) of an agency, with its
/// preferred state (Users.TuPreferredState, LGD code matched against Msme.StateId) and districts (AgencyUserDistricts),
/// which SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN uses to allot Bronze surveillance; and the flag of an assessor, which the
/// agency's assessor choice (SP_GET_USERS_BY_ROLE) requires. No legacy screen set these (they were set in the database).</item>
/// <item>Block / unblock: the legacy inline UPDATE (ZED_SURVEILLANCE has no SP_BLOCK_UNBLOCK_USER), limited to the role.</item>
/// </list>
/// Lists use explicit columns (the legacy procedures SELECT * on Users, password included). The MasterAdmin sees every
/// agency (SP_GET_USERS_BY_ROLE lists only agencies already allowed for Bronze surveillance, so none could be enabled);
/// an agency sees and manages only the assessors it created.
/// </para>
/// </summary>
[Route("api/staff/surveillance-users")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency)]
[PortalSystems(PortalSystem.Surveillance)]
public sealed class SurveillanceUsersController(
    ISqlExecutor db,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    ILogger<SurveillanceUsersController> log) : StaffApiController
{
    private StaffUserMail Mail => new(email, templates, portal, HttpContext.RequestServices.GetRequiredService<EmailAddresses>(), log);

    public sealed class AgencyRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public string? SpocName { get; init; }
        public string? Email { get; init; }
        public string? MobileNo { get; init; }
        public bool? IsActive { get; init; }
        public string? ReasonForRejection { get; init; }
        public bool? DesktopVerification { get; init; }
        public bool? SiteVerification { get; init; }
        public bool? AllowBronzeSurveillance { get; init; }
        public string? ReasonForRejectionForBS { get; init; }
        public string? TuPreferredState { get; init; }
        public string? Address { get; init; }
        public string? PinCode { get; init; }
        public int NoOfUsers { get; set; }
        /// <summary>2026-11-18: units allotted per level in this database (<see cref="UserLevelCounts"/>); list only, null when not read.</summary>
        public IReadOnlyList<UserLevelCounts.LevelCount>? LevelCounts { get; set; }
        /// <summary>2026-12-10: when the timed block of a blocked login ends (null = for life, or not blocked).</summary>
        public DateTime? BlockedUntil { get; set; }
        /// <summary>2026-12-21: the sectors stopped for the agency (<see cref="AgencySectorStops"/>; list only).</summary>
        public IReadOnlyList<AgencySectorStops.Stop>? SectorStops { get; set; }
        /// <summary>2026-12-21: the sector a Block of this login stops instead of blocking the login (null = a full block).</summary>
        public string? StopSector { get; set; }
        /// <summary>2026-12-21: the stopped sectors this login may resume.</summary>
        public IReadOnlyList<string>? ResumableSectors { get; set; }
    }

    public const string AgenciesSql =
        "SELECT U.UserId, U.UserName, U.SpocName, U.Email, U.MobileNo, U.IsActive, U.ReasonForRejection, U.DesktopVerification, " +
        "U.SiteVerification, U.AllowBronzeSurveillance, U.ReasonForRejectionForBS, U.TuPreferredState, U.Address, U.Pincode AS PinCode, " +
        "(SELECT COUNT(*) FROM Users A WHERE A.CreatedBy = U.UserId AND A.RoleId = 3) AS NoOfUsers " +
        "FROM Users U WHERE U.RoleId = 2 ORDER BY U.UserId";

    public sealed record StateOption(string Code, string Name);

    /// <summary>States offered for the Bronze surveillance preference (LGD codes).</summary>
    [HttpGet("states")]
    [StaffRoles(UserRole.MasterAdmin)]
    public IReadOnlyList<StateOption> States() => ConsultancyUsers.TuStates.Select(s => new StateOption(s.Key, s.Value)).ToList();

    [HttpGet("districts")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<List<ConsultancyUsers.District>>> Districts(string? state, CancellationToken ct)
    {
        if (state is null || !DashboardFilters.States.ContainsKey(state)) return this.Problem400("Please select a valid state.");
        return await ConsultancyUsers.DistrictsAsync(db, state, ct);
    }

    [HttpGet("agencies")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<IReadOnlyList<AgencyRow>> Agencies(CancellationToken ct)
    {
        // 2026-11-22 (Surveillance Operation Admin audit): an operation admin limited to some agencies sees only those (as
        // main's Assessment Agencies list). 2026-12-21 (the user: "If it is service sector, only show service sector number"): a login
        // with a sector or states only the agencies serving inside them, and only the cases inside them counted (LoginUserScope).
        var scope = await LoginUserScope.ForAsync(HttpContext, ct);
        var rows = (await db.QuerySqlAsync<AgencyRow>(AgenciesSql, null, ct)).Where(r => scope.AllowsAgency(r.UserId)).ToList();
        // 2026-11-18 (the user): units allotted per level, one grouped query for the whole list.
        var allotted = await UserLevelCounts.AgenciesAsync(db, null, log, ct, scope.IsLimited ? scope.Scope : null);
        var blockEnds = await StaffBlockStore.UntilAsync(db, log, ct);
        var stops = await AgencySectorStops.ListAsync(db, log, ct);
        foreach (var r in rows)
        {
            r.LevelCounts = allotted?.Of(r.UserId);
            r.BlockedUntil = StaffBlockStore.Of(blockEnds, r.UserId);
            if (scope.PeopleOf(r.UserId) is { } people) r.NoOfUsers = people;
            r.SectorStops = AgencySectorStops.Of(stops, r.UserId);
            r.StopSector = scope.StopSectorOf(r.UserId);
            r.ResumableSectors = AgencySectorStops.Resumable(r.SectorStops, scope);
        }
        return rows;
    }

    /// <summary>2026-11-18: the signed-in agency's own units allotted per level in surveillance (tiles of its assessors page).</summary>
    [HttpGet("level-counts")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<IReadOnlyList<UserLevelCounts.LevelCount>>> MyLevelCounts(CancellationToken ct)
    {
        var counts = await UserLevelCounts.AgenciesAsync(db, UserId, log, ct);
        if (counts is null) return Problem(title: "The allotment counts could not be read. Please try again.", statusCode: StatusCodes.Status503ServiceUnavailable);
        return counts.Of(UserId).ToList();
    }

    public sealed record AgencyDetails(AgencyRow Agency, IReadOnlyList<string> Districts);

    [HttpGet("agencies/{userId}")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<AgencyDetails>> Agency(string userId, CancellationToken ct)
    {
        if (!StaffUserRules.IsUserId(userId)) return NotFound();
        var row = (await db.QuerySqlAsync<AgencyRow>(AgenciesSql.Replace("WHERE U.RoleId = 2", "WHERE U.RoleId = 2 AND U.UserId = @UserId"),
            new { UserId = userId }, ct)).FirstOrDefault();
        if (row is null || !(await LoginUserScope.ForAsync(HttpContext, ct)).AllowsAgency(row.UserId)) return NotFound();
        return new AgencyDetails(row, await DistrictsOfAsync(userId, ct));
    }

    public sealed record BronzeSurveillanceRequest(bool Allow, string? Reason, string? PreferredState, List<string>? Districts);

    /// <summary>Enables or disables Bronze surveillance for an agency and sets the state and districts it is allotted from.</summary>
    [HttpPut("agencies/{userId}/bronze-surveillance")]
    [StaffRoles(UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> AgencyBronzeSurveillance(string userId, BronzeSurveillanceRequest req, CancellationToken ct)
    {
        var agency = await FindAsync(userId, UserRole.Agency, ct);
        if (agency is null) return NotFound();
        string? reason = null;
        if (!req.Allow && !StaffUserRules.TryText(req.Reason, 2000, required: true, multiline: true, out reason))
            return this.Problem400("Please enter the reason for disabling Bronze surveillance (up to 2000 characters).");
        var state = string.IsNullOrWhiteSpace(req.PreferredState) ? null : req.PreferredState.Trim();
        if (state is not null && !DashboardFilters.States.ContainsKey(state)) return this.Problem400("Please select a valid preferred state.");
        if (req.Allow && state is null) return this.Problem400("Please select the preferred state for Bronze surveillance.");
        List<string> districts = [];
        if (state is not null)
        {
            var picked = StaffUserRules.OnlyAllowed(req.Districts, (await ConsultancyUsers.DistrictsAsync(db, state, ct)).Select(d => d.DistrictCode));
            if (picked is null) return this.Problem400("Please select valid districts of the preferred state.");
            districts = picked;
        }
        else if (req.Districts?.Any(d => !string.IsNullOrWhiteSpace(d)) == true)
        {
            return this.Problem400("Please select the preferred state for the districts.");
        }

        // 2026-11-21 (the product owner: profile edits in the History): the settings before the save, for the change list.
        var r = agency.Row;
        var before = await StaffUserActions.HistoryProfileAsync(async () => await BronzeProfileAsync(StaffUserRules.Bool(r, "AllowBronzeSurveillance"),
            r.Text("TuPreferredState") is { Length: > 0 } was ? was : null, await DistrictsOfAsync(agency.UserId, ct), ct), agency.UserId, log);
        await db.ExecuteSqlAsync(
            "SET XACT_ABORT ON; BEGIN TRAN; " +
            "UPDATE Users SET AllowBronzeSurveillance = @Allow, ReasonForRejectionForBS = @Reason, TuPreferredState = @State WHERE UserId = @UserId AND RoleId = 2; " +
            "DELETE FROM AgencyUserDistricts WHERE UserId = @UserId; " +
            "INSERT INTO AgencyUserDistricts (UserId, RoleId, Districts, IsActive) SELECT @UserId, 2, value, 1 FROM STRING_SPLIT(@Districts, ',') WHERE value <> ''; " +
            "COMMIT;",
            new { Allow = req.Allow, Reason = req.Allow ? null : reason, State = state, UserId = agency.UserId, Districts = string.Join(",", districts) }, ct);
        log.LogInformation("Bronze surveillance {State} for agency {UserId} (state {PreferredState}, {Districts} districts) by {Actor}",
            req.Allow ? "enabled" : "disabled", agency.UserId, state, districts.Count, UserId);
        if (before is not null && await StaffUserActions.HistoryProfileAsync(() => BronzeProfileAsync(req.Allow, state, districts, ct), agency.UserId, log) is { } after)
            await StaffUserActions.RecordChangesAsync(this, db, agency.UserId, (int)UserRole.Agency, UserBlockHistory.Edited, before, after, log, ct);
        return new MessageResponse(req.Allow ? "Bronze surveillance enabled." : "Bronze surveillance disabled.");
    }

    public sealed class AssessorRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public string? Email { get; init; }
        public string? MobileNo { get; init; }
        public bool? IsActive { get; init; }
        public string? ReasonForRejection { get; init; }
        public bool? DesktopVerification { get; init; }
        public bool? SiteVerification { get; init; }
        public bool? AllowBronzeSurveillance { get; init; }
        public string? AgencyUserId { get; init; }
        public string? AgencyUserName { get; init; }
        public string? Address { get; init; }
        public string? IdProofNumber { get; init; }
        /// <summary>Users.PanNo (0068; copied from main when main creates the assessor, 0069 for older ones).</summary>
        public string? PanNo { get; set; }
        /// <summary>2026-11-18: assessments allotted per level in this database (<see cref="UserLevelCounts"/>); null when not read.</summary>
        public IReadOnlyList<UserLevelCounts.LevelCount>? LevelCounts { get; set; }
        /// <summary>2026-12-10: when the timed block of a blocked login ends (null = for life, or not blocked).</summary>
        public DateTime? BlockedUntil { get; set; }
    }

    /// <summary>Assessors: all of them for the MasterAdmin (optionally of one agency), the agency's own for an agency.</summary>
    [HttpGet("assessors")]
    public async Task<ActionResult<IReadOnlyList<AssessorRow>>> Assessors(string? agencyId, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(agencyId) && !StaffUserRules.IsUserId(agencyId)) return this.Problem400("Invalid agency.");
        var agency = IsRole(UserRole.Agency) ? UserId : string.IsNullOrEmpty(agencyId) ? null : agencyId;
        var rows = await db.QuerySqlAsync<AssessorRow>(
            "SELECT A.UserId, A.UserName, A.Email, A.MobileNo, A.IsActive, A.ReasonForRejection, A.DesktopVerification, A.SiteVerification, " +
            "A.AllowBronzeSurveillance, A.CreatedBy AS AgencyUserId, G.UserName AS AgencyUserName, A.Address, A.IdProofNumber " +
            "FROM Users A LEFT JOIN Users G ON G.UserId = A.CreatedBy AND G.RoleId = 2 " +
            "WHERE A.RoleId = 3 AND (@AgencyId IS NULL OR A.CreatedBy = @AgencyId) ORDER BY A.CreatedBy, A.UserId",
            new { AgencyId = agency }, ct);
        // 2026-11-22: an operation admin limited to some agencies sees only their assessors. 2026-12-21: a login with a sector or
        // states, the assessors of the agencies serving inside them (and of its sector), their cases inside them counted.
        var scope = await LoginUserScope.ForAsync(HttpContext, ct);
        rows = rows.Where(r => scope.AllowsPerson(r.UserId, r.AgencyUserId)).ToList();
        var pans = await ProfessionalVerification.PansAsync(db, log, ct);
        // 2026-11-18 (the user): per level, scoped as the list (an agency: only its own assessors).
        var allotted = await UserLevelCounts.AssessorsAsync(db, agency, log, ct, scope.IsLimited ? scope.Scope : null);
        var blockEnds = await StaffBlockStore.UntilAsync(db, log, ct);
        foreach (var r in rows)
        {
            r.PanNo = r.UserId is { } id ? pans.GetValueOrDefault(id.Trim()) : null;
            r.LevelCounts = allotted?.Of(r.UserId);
            r.BlockedUntil = StaffBlockStore.Of(blockEnds, r.UserId);
        }
        return Ok(rows);
    }

    public sealed record AssessorBronzeRequest(bool Allow);

    /// <summary>Allows an assessor to be assigned Bronze surveillance units (MasterAdmin, or the agency that created it).</summary>
    [HttpPut("assessors/{userId}/bronze-surveillance")]
    public async Task<ActionResult<MessageResponse>> AssessorBronzeSurveillance(string userId, AssessorBronzeRequest req, CancellationToken ct)
    {
        var assessor = await FindAsync(userId, UserRole.DesktopAssessor, ct);
        if (assessor is null) return NotFound();
        await db.ExecuteSqlAsync("UPDATE Users SET AllowBronzeSurveillance = @Allow WHERE UserId = @UserId AND RoleId = 3",
            new { Allow = req.Allow, UserId = assessor.UserId }, ct);
        log.LogInformation("Bronze surveillance {State} for assessor {UserId} by {Actor}", req.Allow ? "allowed" : "disallowed", assessor.UserId, UserId);
        await StaffUserActions.RecordChangesAsync(this, db, assessor.UserId, (int)UserRole.DesktopAssessor, UserBlockHistory.Edited,
            new AccountProfile().Add("bronzeSurveillance", StaffUserRules.Bool(assessor.Row, "AllowBronzeSurveillance")),
            new AccountProfile().Add("bronzeSurveillance", req.Allow), log, ct);
        return new MessageResponse(req.Allow ? "The assessor can now be assigned Bronze surveillance." : "The assessor can no longer be assigned Bronze surveillance.");
    }

    /// <param name="Period">2026-12-10: a block's duration (7d, 15d, 1m, 3m, 6m, 1y, date, lifetime; empty = lifetime).</param>
    /// <param name="Until">2026-12-10: the yyyy-MM-dd of Period "date".</param>
    /// <param name="Sector">2026-12-21: an agency's unblock by a login covering both sectors that resumes this stopped sector (<see cref="AgencySectorStops"/>).</param>
    public sealed record ReasonRequest(string? Reason, string? Period = null, string? Until = null, string? Sector = null);

    [HttpPost("agencies/{userId}/block")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<MessageResponse>> BlockAgency(string userId, ReasonRequest req, CancellationToken ct) => BlockAsync(userId, UserRole.Agency, req, ct);

    [HttpPost("agencies/{userId}/unblock")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<MessageResponse>> UnblockAgency(string userId, ReasonRequest? req, CancellationToken ct) => UnblockAsync(userId, UserRole.Agency, req, ct);

    [HttpPost("assessors/{userId}/block")]
    public Task<ActionResult<MessageResponse>> BlockAssessor(string userId, ReasonRequest req, CancellationToken ct) => BlockAsync(userId, UserRole.DesktopAssessor, req, ct);

    [HttpPost("assessors/{userId}/unblock")]
    public Task<ActionResult<MessageResponse>> UnblockAssessor(string userId, ReasonRequest? req, CancellationToken ct) => UnblockAsync(userId, UserRole.DesktopAssessor, req, ct);

    /// <summary>Every block and unblock of the login on Surveillance, latest first (2026-11-08).</summary>
    [HttpGet("agencies/{userId}/history")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<IReadOnlyList<UserBlockHistory.Entry>>> AgencyHistory(string userId, CancellationToken ct) => HistoryAsync(userId, UserRole.Agency, ct);

    [HttpGet("assessors/{userId}/history")]
    public Task<ActionResult<IReadOnlyList<UserBlockHistory.Entry>>> AssessorHistory(string userId, CancellationToken ct) => HistoryAsync(userId, UserRole.DesktopAssessor, ct);

    private async Task<ActionResult<IReadOnlyList<UserBlockHistory.Entry>>> HistoryAsync(string userId, UserRole role, CancellationToken ct)
    {
        var user = await FindAsync(userId, role, ct);
        if (user is null) return NotFound();
        // 2026-11-21: the account's whole history, its allotments in this database merged in (UserBlockHistory).
        return (await UserBlockHistory.ListAsync(db, user.UserId, log, ct,
            role == UserRole.Agency ? UserBlockHistory.Allotments.Agency : UserBlockHistory.Allotments.Assessor)).ToList();
    }

    [HttpPost("agencies/{userId}/password-reset")]
    [StaffRoles(UserRole.MasterAdmin)]
    public Task<ActionResult<MessageResponse>> AgencyPasswordReset(string userId, [FromServices] StaffPasswordResets resets, CancellationToken ct) =>
        PasswordResetAsync(userId, UserRole.Agency, resets, ct);

    [HttpPost("assessors/{userId}/password-reset")]
    public Task<ActionResult<MessageResponse>> AssessorPasswordReset(string userId, [FromServices] StaffPasswordResets resets, CancellationToken ct) =>
        PasswordResetAsync(userId, UserRole.DesktopAssessor, resets, ct);

    /// <summary>
    /// E-mails a link to set a new password. Accounts whose password main holds (after the switch to Migrate, #111) are
    /// refused with a pointer to the main portal.
    /// </summary>
    private async Task<ActionResult<MessageResponse>> PasswordResetAsync(string userId, UserRole role, StaffPasswordResets resets, CancellationToken ct)
    {
        var user = await FindAsync(userId, role, ct);
        if (user is null) return NotFound();
        return this.ToResponse(await resets.SendByAdminAsync(user.UserId, CurrentUser, HttpContext.Connection.RemoteIpAddress?.ToString(), ct));
    }

    private async Task<ActionResult<MessageResponse>> BlockAsync(string userId, UserRole role, ReasonRequest req, CancellationToken ct)
    {
        var user = await FindAsync(userId, role, ct);
        if (user is null) return NotFound();
        if (!StaffUserRules.TryText(req.Reason, 2000, required: true, multiline: true, out var reason))
            return this.Problem400("Please enter the reason for blocking (up to 2000 characters).");
        if (StaffUserActions.PeriodError(req.Period, req.Until, out var period) is { } periodError) return this.Problem400(periodError);
        // 2026-12-21 (the user chose option B): a login limited to one sector stops only its sector's new cases for an agency serving both.
        if (role == UserRole.Agency && (await LoginUserScope.ForAsync(HttpContext, ct)).StopSectorOf(user.UserId) is { } sector)
            return await AgencySectorStops.StopAsync(this, db, new PortalHost(PortalSystem.Surveillance), Mail, user, sector, reason!, period, UserId, log, ct);
        return await StaffUserActions.BlockAsync(this, db, new PortalHost(PortalSystem.Surveillance), Mail, user, reason!, UserId, log, ct, period);
    }

    private async Task<ActionResult<MessageResponse>> UnblockAsync(string userId, UserRole role, ReasonRequest? req, CancellationToken ct)
    {
        var user = await FindAsync(userId, role, ct);
        if (user is null) return NotFound();
        if (StaffUserActions.ReasonError(req?.Reason, block: false, out var reason) is { } error) return this.Problem400(error);
        if (role == UserRole.Agency)
        {
            var (sector, sectorError) = AgencySectorStops.ResumeOf(await LoginUserScope.ForAsync(HttpContext, ct), user.UserId, req?.Sector,
                AgencySectorStops.Of(await AgencySectorStops.ListAsync(db, log, ct), user.UserId));
            if (sectorError is not null) return this.Problem400(sectorError);
            if (sector is not null)
                return await AgencySectorStops.ResumeAsync(this, db, new PortalHost(PortalSystem.Surveillance), Mail, user, sector, reason!, UserId, log, ct);
        }
        // 2027-01-02 (rule 81): a Bronze assessor works for one agency only, here too (who it is: main's Users).
        if (role == UserRole.DesktopAssessor && await AssessorPeople.UnblockRefusalAsync(db, user.UserId, log, ct) is { } elsewhere) return this.Problem400(elsewhere);
        return await StaffUserActions.UnblockAsync(this, db, new PortalHost(PortalSystem.Surveillance), Mail, user, reason!, UserId, log, ct);
    }

    private async Task<ManagedUser?> FindAsync(string userId, UserRole role, CancellationToken ct)
    {
        var user = await StaffUserRules.LoadAsync(db, userId, role, ct);
        if (user is null || !StaffUserRules.CanManage(CurrentUser, user, role)) return null;
        // 2026-11-22: an operation admin manages only the agencies of its scope and their assessors. 2026-12-21: and a login with a
        // sector or states only the agencies serving inside them and their assessors (StaffUserRules.InLoginScopeAsync).
        return await StaffUserRules.InLoginScopeAsync(HttpContext, user, role, ct) ? user : null;
    }

    /// <summary>2026-11-21: an agency's Bronze surveillance settings as its History records them (the state and districts by name).</summary>
    private async Task<AccountProfile> BronzeProfileAsync(bool allow, string? state, IReadOnlyList<string> districts, CancellationToken ct)
    {
        var names = state is null || districts.Count == 0 ? [] : await ConsultancyUsers.DistrictsAsync(db, state, ct);
        return new AccountProfile().Add("bronzeSurveillance", allow)
            .Add("preferredState", state is null ? null : DashboardFilters.States.GetValueOrDefault(state) ?? state)
            .Add("districts", districts.Select(d => names.FirstOrDefault(n => string.Equals(n.DistrictCode.Trim(), d.Trim(), StringComparison.OrdinalIgnoreCase))?.DistrictName is { Length: > 0 } dn ? dn : d));
    }

    private async Task<List<string>> DistrictsOfAsync(string userId, CancellationToken ct) =>
        (await db.QuerySqlAsync<string>("SELECT Districts FROM AgencyUserDistricts WHERE UserId = @UserId AND IsActive = 1 ORDER BY Districts",
            new { UserId = userId }, ct)).Where(d => !string.IsNullOrEmpty(d)).ToList();
}
