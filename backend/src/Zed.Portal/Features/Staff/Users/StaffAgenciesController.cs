using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.PasswordReset;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// Assessment agencies (certification bodies), managed by the MasterAdmin. Port of UserController
/// AssessmentAgencies / BronzeAssessmentAgencies / CertificationBodies / CreateUser (RoleId 2) /
/// Block / UnBlock / BlockOrUnblockBronzeAssessment / ResetMobileNo.
/// <para>
/// Legacy holes closed here: CreateUser and ResetMobileNo had no sign-in check (anyone could create an
/// agency or overwrite any user — role included — through the hidden UserId/RoleId fields); Block and
/// UnBlock only required a sign-in, used GET and accepted any user id; ResetMobileNo also set the
/// password to the mobile number. The role created here is fixed by the route and the acting user
/// comes from the sign-in cookie.
/// </para>
/// <para>
/// Also served by the Consultancy host, where agencies are the Consultant Organisations (see <see cref="ConsultancyUsers"/>):
/// no organising partners and no Bronze assessments, a Technology Upgradation state/districts preference, its own
/// SP_INSERT_USER / SP_UPDATE_USER parameter list and an inline block / unblock.
/// </para>
/// </summary>
[Route("api/staff/users/agencies")]
[StaffRoles(UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
public sealed class StaffAgenciesController(
    ISqlExecutor db,
    PortalHost host,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    ILogger<StaffAgenciesController> log) : StaffApiController
{
    private StaffUserMail Mail => new(email, templates, portal, HttpContext.RequestServices.GetRequiredService<EmailAddresses>(), log);

    private static readonly string[] ListColumns =
    [
        "Id", "UserId", "UserName", "Address", "Pincode", "SpocName", "MobileNo", "Email", "IsActive", "IdStatus",
        "DesktopVerfi", "SiteVerifi", "FinanceVerfi", "NoOfUsers", "NoOfBronzeAssessors", "AllowBronzeAssessments",
    ];

    /// <summary>The creators of the agencies (SP_GET_USERS_BY_ROLE lists one creator's agencies at a time).</summary>
    internal const string AgencyCreatorsSql =
        "SELECT DISTINCT LTRIM(RTRIM(CreatedBy)) AS CreatedBy FROM dbo.Users WHERE RoleId = 2 AND NULLIF(LTRIM(RTRIM(CreatedBy)), '') IS NOT NULL;";

    private sealed record CreatorRow(string? CreatedBy);

    /// <summary>
    /// Every agency (SP_GET_USERS_BY_ROLE RoleId 2), for both the Assessment Agencies and the Bronze Assessment Agencies pages.
    /// 2026-11-21 (Consultancy audit: an organisation created by another login was missing while the dashboard counted it):
    /// the procedure lists only the agencies its @UserId created, so it is asked for the signed-in login and for each other
    /// creator, one list (one Master Admin per portal; an operation admin's scope still narrows it below).
    /// </summary>
    [HttpGet]
    public async Task<IReadOnlyList<Dictionary<string, object?>>> List(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_GET_USERS_BY_ROLE", new { UserId, RoleId = ((int)UserRole.Agency).ToString() }, ct);
        IReadOnlyList<IDictionary<string, object?>> listed = sets[0];
        try
        {
            var seen = sets[0].Select(r => r.Text("UserId").Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var creators = (await db.QuerySqlAsync<CreatorRow>(AgencyCreatorsSql, null, ct)).Select(c => c.CreatedBy?.Trim() ?? "")
                .Where(c => c.Length > 0 && !string.Equals(c, UserId, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase);
            var all = sets[0].ToList();
            foreach (var creator in creators)
                foreach (var row in (await db.QueryProcMultipleAsync("SP_GET_USERS_BY_ROLE", new { UserId = creator, RoleId = ((int)UserRole.Agency).ToString() }, ct))[0])
                    if (seen.Add(row.Text("UserId").Trim())) all.Add(row);
            listed = all;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Agencies of other creators not listed");
        }
        // 2026-12-20 (migration 0258): with the sector each agency really serves, narrowed by the Master Admin who created it.
        var activities = host.IsConsultancy() ? [] : await UserSectorActivity.AgencySectorsAsync(db, log, ct);
        var levels = host.IsConsultancy() ? new Dictionary<string, AgencyLevels.Row>() : await AgencyLevels.ListAsync(db, log, ct);
        IReadOnlyList<AgencyLevels.Level> addedLevels = [];
        var addedByUser = new Dictionary<string, Dictionary<string, AgencyLevels.AddedRow>>(StringComparer.OrdinalIgnoreCase);
        if (!host.IsConsultancy()) (addedLevels, addedByUser) = await AgencyLevels.AddedAsync(db, log, ct);
        // 2026-11-16: an operation admin limited to some agencies sees only those. 2026-12-21 (the user: "If it is service sector,
        // only show service sector number"): a login with a sector or states sees only the agencies serving inside them, and counts
        // only the cases inside them (LoginUserScope, UserLevelCounts.ScopeFilter).
        var scope = await LoginUserScope.ForAsync(HttpContext, ct);
        var counted = scope.IsLimited ? scope.Scope : null;
        // 2026-11-18 (the user): units allotted per level (UserLevelCounts has the rule), one grouped query for the whole list.
        var allotted = host.IsConsultancy() ? null : await UserLevelCounts.AgenciesAsync(db, null, log, ct, counted);
        // 2026-12-15 (the user): on the Consultancy portal, the cases allotted to each Consultant Organisation per milestone.
        var milestones = host.IsConsultancy() ? await UserLevelCounts.ConsultantOrganisationsAsync(db, log, ct, counted) : null;
        // 2026-12-21 (the user chose option B): the sectors stopped for each agency (AgencySectorStops).
        var stops = await AgencySectorStops.ListAsync(db, log, ct);
        // 2026-11-20: the incentive verification agencies (desktop and onsite) have their own page (not these lists).
        var onsite = host.IsConsultancy() ? new HashSet<string>() : await global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.IdsAsync(db, log, ct);
        // 2026-12-10: when a timed block ends ("Blocked until …"; a blocked row without one is blocked for life).
        var blockEnds = await StaffBlockStore.UntilAsync(db, log, ct);
        // 2026-12-22 (the user: "not able to see the date of blocking"): the day a blocked agency was blocked, and the day each level
        // that is off was turned off (both from the agency's History).
        var blocks = await UserBlockHistory.LatestBlocksAsync(db, log, ct);
        var offDates = host.IsConsultancy() ? new Dictionary<string, Dictionary<string, DateTime>>() : await AgencyLevels.OffDatesAsync(db, log, ct);
        return listed.Where(r => scope.AllowsAgency(r.Text("UserId")) && !onsite.Contains(r.Text("UserId").Trim())).Select(r =>
        {
            var row = StaffUserRules.Pick(r, ListColumns);
            row["IsActive"] = StaffUserRules.Bool(r, "IsActive");
            row["AllowBronzeAssessments"] = StaffUserRules.Bool(r, "AllowBronzeAssessments");
            // 2026-12-21: a sector-limited login counts the assessors of its sector only.
            if (scope.PeopleOf(r.Text("UserId")) is { } people) row["NoOfUsers"] = people;
            AgencySectorStops.AddTo(row, stops, scope, r.Text("UserId"));
            var sector = activities.GetValueOrDefault(r.Text("UserId").Trim());
            row["SectorActivity"] = sector?.SectorActivity;
            // The sector its creator leaves it (Manufacturing, Services or None) when that differs from its own; null otherwise.
            row["SectorLimitedTo"] = SectorLimit(sector);
            row["BlockedUntil"] = row["IsActive"] is true ? null : StaffBlockStore.Of(blockEnds, r.Text("UserId"));
            row["BlockedOn"] = row["IsActive"] is true ? null : blocks.GetValueOrDefault(r.Text("UserId").Trim())?.ActionDate;
            if (host.IsConsultancy()) row["MilestoneCounts"] = milestones is null ? null : UserLevelCounts.MilestonesOf(milestones, r.Text("UserId"));
            if (!host.IsConsultancy())
            {
                // The levels it may be allotted (2026-11-08): NULL = allowed.
                var l = levels.GetValueOrDefault(r.Text("UserId").Trim());
                row["AllowSilverAssessments"] = l?.AllowSilverAssessments != false;
                row["AllowGoldAssessments"] = l?.AllowGoldAssessments != false;
                row["AllowZedxAssessments"] = l?.AllowZedxAssessments != false;
                row["LevelReasons"] = new Dictionary<string, string?>
                {
                    ["Bronze"] = l?.ReasonForRejectionForBA, ["Silver"] = l?.ReasonForBlockSilver, ["Gold"] = l?.ReasonForBlockGold, ["ZEDX"] = l?.ReasonForBlockZedx,
                };
                // Every level, the added ones too (2026-11-08, generic levels): code, name, allowed, reason.
                var own = addedByUser.GetValueOrDefault(r.Text("UserId").Trim());
                var reasons = (Dictionary<string, string?>)row["LevelReasons"]!;
                List<AgencyLevels.AgencyLevel> all =
                [
                    new("Bronze", AgencyLevels.All[0].Name, StaffUserRules.Bool(r, "AllowBronzeAssessments"), l?.ReasonForRejectionForBA),
                    new("Silver", AgencyLevels.All[1].Name, l?.AllowSilverAssessments != false, l?.ReasonForBlockSilver),
                    new("Gold", AgencyLevels.All[2].Name, l?.AllowGoldAssessments != false, l?.ReasonForBlockGold),
                    new("ZEDX", AgencyLevels.All[3].Name, l?.AllowZedxAssessments != false, l?.ReasonForBlockZedx),
                ];
                foreach (var level in addedLevels)
                {
                    var v = own?.GetValueOrDefault(level.Code);
                    row[level.Column!] = v?.Allow != false;
                    reasons[level.Code] = v?.Reason;
                    all.Add(new(level.Code, level.Name, v?.Allow != false, v?.Reason));
                }
                // 2026-12-22: the day each level that is off was turned off (none recorded = the reason alone, as before).
                var dates = offDates.GetValueOrDefault(r.Text("UserId").Trim());
                all = [.. all.Select(l => !l.Allow && dates is not null && dates.TryGetValue(l.Code, out var on) ? l with { OffOn = on } : l)];
                row["LevelOffOn"] = all.Where(l => l.OffOn is not null).ToDictionary(l => l.Code, l => l.OffOn);
                row["Levels"] = all;
                // 2026-11-18: allotted / in progress / completed / rejected per enabled level; null when not readable.
                row["LevelCounts"] = allotted?.Of(r.Text("UserId"));
            }
            return row;
        }).ToList();
    }

    public sealed record OrgPartner(string UserId, string Name);
    public sealed record Sector(string SectorCode, string SectorName);
    public sealed record CodeName(string Code, string Name);
    public sealed record AgencyOptions(
        IReadOnlyList<string> States, IReadOnlyList<Sector> Sectors, IReadOnlyList<OrgPartner> OrgPartners, IReadOnlyList<CodeName>? TuStates = null)
    {
        /// <summary>The Master Admin's own category when its login is limited to one (migration 0057); the agency must match it.</summary>
        public string? ScopeSector { get; init; }
    }

    /// <summary>
    /// Choices of the agency form (SP_MASTER_GET_SECTORS: sectors and organising partners not yet linked to an agency).
    /// Consultancy: no organising partners; the Technology Upgradation states instead.
    /// </summary>
    [HttpGet("options")]
    public async Task<AgencyOptions> Options(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct);
        // A Master Admin with a scope (migration 0057) is offered its own states and category only.
        var scope = await HttpContext.LoginScopeAsync(ct);
        IReadOnlyList<string> states = scope.StateCodes.Count == 0
            ? StaffUserRules.States
            : StaffUserRules.States.Where(st => scope.StateNames.Contains(st, StringComparer.OrdinalIgnoreCase)).ToList();
        var options = host.IsConsultancy()
            ? new AgencyOptions(states, Sectors(sets), [], ConsultancyUsers.TuStates.Select(s => new CodeName(s.Key, s.Value)).ToList())
            : new AgencyOptions(states, Sectors(sets), Partners(sets[1]));
        return options with { ScopeSector = host.IsConsultancy() ? null : scope.OneSector };
    }

    /// <summary>Consultancy: districts of a Technology Upgradation state (Districts table).</summary>
    [HttpGet("districts")]
    public async Task<ActionResult<List<ConsultancyUsers.District>>> Districts(string? state, CancellationToken ct)
    {
        if (!host.IsConsultancy()) return NotFound();
        if (state is null || !Dashboard.DashboardFilters.States.ContainsKey(state)) return this.Problem400("Please select a valid state.");
        return await ConsultancyUsers.DistrictsAsync(db, state, ct);
    }

    public sealed record AgencyDetails(
        string UserId, string UserName, string? SpocName, string? EmailId, string? MobileNo, string? Address, string? PinCode,
        string? GstNumber, IReadOnlyList<string> States, IReadOnlyList<string> NicSectors, string? OrgPartnerId, string? OrgPartnerName,
        bool DesktopVerification, bool SiteVerification, bool FinancialVerification, string? ReasonForRejection, bool IsActive,
        string? TuPreferredState = null, IReadOnlyList<string>? TuPreferredDistricts = null, string? SectorActivity = null);

    /// <summary>One agency for the edit form (SP_GET_USER_DETAILS_BY_USER_ID; legacy CertificationBodies?id=).</summary>
    [HttpGet("{userId}")]
    public async Task<ActionResult<AgencyDetails>> Get(string userId, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        var r = agency.Row;
        string? T(string c) => r.Text(c) is { Length: > 0 } v ? v : null;
        var details = new AgencyDetails(agency.UserId, r.Text("UserName"), T("SpocName"), T("Email"), T("MobileNo"), T("Address"), T("Pincode"),
            T("AgencyGstNumber"), agency.States, agency.NicSectors, T("OrgPartnerId"), T("OrgPartnerName"),
            StaffUserRules.Bool(r, "DesktopVerification"), StaffUserRules.Bool(r, "SiteVerification"), StaffUserRules.Bool(r, "FinancialVerification"),
            T("ReasonForRejection"), agency.IsActive);
        return host.IsConsultancy()
            ? details with { TuPreferredState = T("TuPreferredState"), TuPreferredDistricts = await ConsultancyUsers.TuDistrictsAsync(db, agency.UserId, ct) }
            : details with { SectorActivity = T("SectorActivity") ?? await UserSectorActivity.OfUserAsync(db, agency.UserId, log, ct) };
    }

    public sealed record AgencyRequest(
        string? UserName, string? SpocName, string? EmailId, string? MobileNo, string? Address, string? PinCode, string? GstNumber,
        List<string>? States, List<string>? NicSectors, string? OrgPartnerId,
        bool DesktopVerification, bool SiteVerification, bool FinancialVerification, string? ReasonForRejection,
        string? TuPreferredState = null, List<string>? TuPreferredDistricts = null, string? SectorActivity = null);

    public sealed record CreatedUserResponse(string Message, string? UserId);

    /// <summary>2026-11-26: adds the new agency to the creating Operation Admin's agency list (when it has one).</summary>
    internal const string AddToScopeSql =
        "UPDATE dbo.V4SubUsers SET ScopeAgencies = ScopeAgencies + ',' + @AgencyId WHERE UserId = @SubUserId " +
        "AND NULLIF(LTRIM(RTRIM(ScopeAgencies)), '') IS NOT NULL;";

    /// <summary>
    /// 2026-11-26 (zedv3: an Operation Admin limited to some organisations added ZEDCO0208 and did not see it in its own list): an
    /// Operation Admin's new agency joins its agency list, so it sees what it created. Never fails the creation.
    /// </summary>
    private async Task AddToOwnScopeAsync(string agencyId, CancellationToken ct)
    {
        if (!CurrentUser.IsSubUser || string.IsNullOrWhiteSpace(CurrentUser.ActingUserId)) return;
        try
        {
            await db.ExecuteSqlAsync(AddToScopeSql, new { AgencyId = agencyId.Trim(), SubUserId = CurrentUser.ActingUserId.Trim() }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Agency {AgencyId} not added to the agency list of Operation Admin {SubUser}", agencyId, CurrentUser.ActingUserId);
        }
    }

    /// <summary>
    /// Creates an agency (SP_INSERT_USER, RoleId 2) with a generated password that nobody is told: the SPOC is mailed a
    /// one-time link to set its own (<see cref="StaffWelcomeLogin"/>).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<CreatedUserResponse>> Create(AgencyRequest req, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct);
        var (values, error) = Validate(req, Sectors(sets), host.IsConsultancy() ? [] : Partners(sets[1]).Select(p => p.UserId), existing: null);
        if (error is not null) return this.Problem400(error);
        if (ActivityError(req, out var activity) is { } activityError) return this.Problem400(activityError);
        if (await ScopeErrorAsync(req, activity, ct) is { } scopeError) return this.Problem400(scopeError);
        var (tuState, tuDistricts, tuError) = await TuPreferenceAsync(req, ct);
        if (tuError is not null) return this.Problem400(tuError);
        if (await StaffContacts.TakenAsync(db, UserRole.Agency, values!.EmailId, values.MobileNo, null, log, ct) is { } taken) return this.Problem400(taken);

        var password = SecureRandom.Password();
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        var result = await db.QueryProcMultipleAsync("SP_INSERT_USER", Parameters(values!, null, passwords.StoredValueFor(password), tuState, tuDistricts), ct);
        var newId = result.Scalar(0);
        if (!StaffUserRules.IsUserId(newId))
        {
            // SP_INSERT_USER selects the new id first; fall back to the lookup the legacy mail used.
            var found = (await db.QueryProcMultipleAsync("SP_GET_USER_DETAILS_BY_NAME",
                new { values!.UserName, values.MobileNo, EmailId = values.EmailId }, ct))[0].FirstOrDefault();
            newId = found?.Text("UserId");
        }
        if (!StaffUserRules.IsUserId(newId))
        {
            log.LogError("SP_INSERT_USER did not return the id of the new agency created by {Actor}", UserId);
            return this.Problem400("The agency could not be created. Please try again.");
        }
        log.LogInformation("Agency {NewUserId} created by {Actor}", newId, UserId);
        await passwords.SetAsync(newId!, password, ct);
        await AddToOwnScopeAsync(newId!, ct);
        var activitySaved = activity is null || await UserSectorActivity.SaveAsync(db, newId!, activity, log, ct);
        // 2026-11-21: the account's history starts with its creation and what it was created with.
        var partners = host.IsConsultancy() ? [] : Partners(sets[1]);
        if (await StaffUserActions.HistoryProfileAsync(() => ProfileAsync(values!, Sectors(sets),
                values!.OrgPartnerId is { } pid ? partners.FirstOrDefault(p => p.UserId == pid)?.Name ?? pid : null, activity, tuState, tuDistricts, ct), newId!, log) is { } created)
            await StaffUserActions.RecordChangesAsync(this, db, newId!, (int)UserRole.Agency, UserBlockHistory.Created, null, created, log, ct);

        // A one-time link to set the password, not the password (StaffWelcomeLogin); the office's copy has neither.
        var login = await StaffWelcomeLogin.ForAsync(HttpContext, newId!, (int)UserRole.Agency, password, UserId, ct);
        var sent = await Mail.SendWelcomeAsync<StaffAgencyRegisteredEmail>(values!.EmailId,
            (host.IsConsultancy() ? "Consultant Organisation" : "Assessment Agency") + " Login Details for “MSME Sustainable (ZED) Certification” - " + newId, login.AddTo(new()
            {
                [nameof(StaffAgencyRegisteredEmail.UserName)] = values.UserName,
                [nameof(StaffAgencyRegisteredEmail.UserId)] = newId,
                [nameof(StaffAgencyRegisteredEmail.SpocName)] = values.SpocName,
                [nameof(StaffAgencyRegisteredEmail.MobileNo)] = values.MobileNo,
                [nameof(StaffAgencyRegisteredEmail.EmailId)] = values.EmailId,
                [nameof(StaffAgencyRegisteredEmail.DesktopVerification)] = values.DesktopVerification,
                [nameof(StaffAgencyRegisteredEmail.SiteVerification)] = values.SiteVerification,
                [nameof(StaffAgencyRegisteredEmail.FinancialVerification)] = values.FinancialVerification,
                [nameof(StaffAgencyRegisteredEmail.LoginUrl)] = Mail.LoginUrl,
                [nameof(StaffAgencyRegisteredEmail.Consultancy)] = host.IsConsultancy(),
            }), ct);
        return new CreatedUserResponse((sent
            ? $"User created successfully. The login details have been sent to {values.EmailId}."
            : "User created, but the e-mail with the login details could not be sent. Please contact the ZED support team.")
            + (activitySaved ? "" : UserSectorActivity.NotSaved), newId);
    }

    /// <summary>Updates an agency (SP_UPDATE_USER, RoleId 2). The procedure also copies the verification types to its assessors.</summary>
    [HttpPut("{userId}")]
    public async Task<ActionResult<MessageResponse>> Update(string userId, AgencyRequest req, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();

        var sets = await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct);
        // As on the old form, the organising partner can be kept or cleared, not moved to another one.
        var current = agency.Row.Text("OrgPartnerId");
        var (values, error) = Validate(req, Sectors(sets), current.Length > 0 && !host.IsConsultancy() ? [current] : [], existing: agency);
        if (error is not null) return this.Problem400(error);
        var (tuState, tuDistricts, tuError) = await TuPreferenceAsync(req, ct);
        if (tuError is not null) return this.Problem400(tuError);
        if (host.IsConsultancy() && ConsultancyUsers.AgencyUpdateError(agency, values!.SiteVerification, values.FinancialVerification) is { } roleError)
            return this.Problem400(roleError);
        if (ActivityError(req, out var activity) is { } activityError) return this.Problem400(activityError);
        if (await ScopeErrorAsync(req, activity, ct) is { } scopeError) return this.Problem400(scopeError);

        var r = agency.Row;
        // 2026-12-24: only a changed address or number (agencies that share one from before stay editable).
        if (await StaffContacts.TakenAsync(db, UserRole.Agency, StaffContacts.Changed(r.Text("Email"), values!.EmailId), StaffContacts.Changed(r.Text("MobileNo"), values.MobileNo),
                agency.UserId, log, ct) is { } taken) return this.Problem400(taken);

        // 2026-11-21 (the product owner: profile edits in the History): the profile before the save, for the change list.
        var sectors = Sectors(sets);
        var before = await StaffUserActions.HistoryProfileAsync(async () => await ProfileAsync(
            new AgencyValues(r.Text("UserName"), r.Text("SpocName"), r.Text("Email"), r.Text("MobileNo"), r.Text("Address"), r.Text("Pincode"),
                r.Text("AgencyGstNumber"), agency.States, agency.NicSectors, current.Length > 0 ? current : null, StaffUserRules.Bool(r, "DesktopVerification"),
                StaffUserRules.Bool(r, "SiteVerification"), StaffUserRules.Bool(r, "FinancialVerification"), null),
            sectors, r.Text("OrgPartnerName") is { Length: > 0 } pn ? pn : current.Length > 0 ? current : null,
            host.IsConsultancy() ? null : r.Text("SectorActivity") is { Length: > 0 } a ? a : await UserSectorActivity.OfUserAsync(db, agency.UserId, log, ct),
            host.IsConsultancy() && r.Text("TuPreferredState") is { Length: > 0 } st ? st : null,
            host.IsConsultancy() ? await ConsultancyUsers.TuDistrictsAsync(db, agency.UserId, ct) : [], ct), agency.UserId, log);

        await db.ExecuteProcAsync("SP_UPDATE_USER", Parameters(values!, agency.UserId, null, tuState, tuDistricts), ct);
        var activitySaved = activity is null || await UserSectorActivity.SaveAsync(db, agency.UserId, activity, log, ct);
        log.LogInformation("Agency {UserId} updated by {Actor}", agency.UserId, UserId);
        if (before is not null && await StaffUserActions.HistoryProfileAsync(() => ProfileAsync(values!, sectors,
                values!.OrgPartnerId is null ? null : r.Text("OrgPartnerName") is { Length: > 0 } kept ? kept : values.OrgPartnerId,
                host.IsConsultancy() ? null : activity, tuState, tuDistricts, ct), agency.UserId, log) is { } after)
            await StaffUserActions.RecordChangesAsync(this, db, agency.UserId, (int)UserRole.Agency, UserBlockHistory.Edited, before, after, log, ct);
        // M12: the verification types (sub-roles) are in the sign-in cookies of the agency and of its assessors, to which
        // the procedure copies them: their sessions end, and the next sign-in has the new ones.
        await SessionStamps.EndSessionsAsync(db, host.System, agency.UserId, log, ct, withAssessors: true);
        return new MessageResponse("User updated successfully." + (activitySaved ? "" : UserSectorActivity.NotSaved));
    }

    /// <summary>
    /// 2026-11-21: the agency's profile as its History records it: NIC sectors by name, the verifications ticked, on main the
    /// organising partner and activity type, on Consultancy the Technology Upgradation state and districts (by name).
    /// </summary>
    private async Task<AccountProfile> ProfileAsync(AgencyValues v, IReadOnlyList<Sector> sectors, string? partnerName, string? activity,
        string? tuState, IReadOnlyList<string> tuDistricts, CancellationToken ct)
    {
        var sectorNames = sectors.GroupBy(s => s.SectorCode.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SectorName, StringComparer.OrdinalIgnoreCase);
        var p = new AccountProfile()
            .Add("name", v.UserName).Add("spoc", v.SpocName).Add("email", v.EmailId).Add("mobile", v.MobileNo).Add("address", v.Address)
            .Add("pin", v.PinCode).Add("gstin", v.GstNumber).Add("states", v.States)
            .Add("nicSectors", v.NicSectors.Select(c => sectorNames.GetValueOrDefault(c.Trim()) is { Length: > 0 } n ? n : c))
            .Add("verifications", new[] { v.DesktopVerification ? "Desktop" : null, v.SiteVerification ? "Site" : null, v.FinancialVerification ? "Financial" : null });
        if (!host.IsConsultancy()) return p.Add("organisingPartner", partnerName).Add("activity", activity);
        var state = string.IsNullOrWhiteSpace(tuState) ? null : tuState.Trim();
        var districtNames = state is null || tuDistricts.Count == 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : (await ConsultancyUsers.DistrictsAsync(db, state, ct)).GroupBy(d => d.DistrictCode.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().DistrictName, StringComparer.OrdinalIgnoreCase);
        return p.Add("tuState", state is null ? null : Dashboard.DashboardFilters.States.GetValueOrDefault(state) ?? state)
            .Add("tuDistricts", tuDistricts.Select(d => districtNames.GetValueOrDefault(d.Trim()) is { Length: > 0 } n ? n : d));
    }

    /// <summary>Main: Manufacturing, Services or Both is required (V4). Consultancy: not asked.</summary>
    private string? ActivityError(AgencyRequest req, out string? activity)
    {
        activity = null;
        if (host.IsConsultancy()) return null;
        activity = UserSectorActivity.Canonical(req.SectorActivity);
        return activity is null ? "Please select whether the agency assesses Manufacturing, Services or Both." : null;
    }

    /// <summary>
    /// A Master Admin with a scope (migration 0057) creates agencies inside it: the same category (Manufacturing or Services,
    /// not Both) and states among its own.
    /// </summary>
    /// <summary>
    /// 2026-12-20 (the user: a Master Admin switched to Manufacturing only, its agencies set to Both still got Services units;
    /// migration 0258): what the agency really serves when its creator's sector narrows its own: "Manufacturing", "Services" or
    /// "None" (no unit: the two do not overlap); null when its own sector stands.
    /// </summary>
    internal static string? SectorLimit(UserSectorActivity.AgencyRow? sector)
    {
        if (sector?.Effective?.Trim() is not { Length: > 0 } effective) return null;
        var own = UserSectorActivity.Canonical(sector.SectorActivity);
        if (UserSectorActivity.IsNone(effective)) return UserSectorActivity.None;
        return UserSectorActivity.Canonical(effective) is { } e && e != UserSectorActivity.Both && e != own ? e : null;
    }

    private async Task<string?> ScopeErrorAsync(AgencyRequest req, string? activity, CancellationToken ct)
    {
        var scope = await HttpContext.LoginScopeAsync(ct);
        if (!scope.IsLimited) return null;
        if (scope.OneSector is { } one && !host.IsConsultancy() && activity != one)
            return $"Your login covers {one} MSMEs only, so the agency can assess {one} only.";
        if (scope.StateCodes.Count > 0)
        {
            var names = scope.StateNames;
            var chosen = req.States ?? [];
            if (chosen.Count == 0) return "Please select the agency's states (from the states of your login).";
            var outside = chosen.Where(st => !names.Contains(st?.Trim() ?? "", StringComparer.OrdinalIgnoreCase)).ToList();
            if (outside.Count > 0) return "These states are outside your login's scope: " + string.Join(", ", outside) + ".";
        }
        return null;
    }

    /// <param name="Period">2026-12-10: a block's duration (7d, 15d, 1m, 3m, 6m, 1y, date, lifetime; empty = lifetime).</param>
    /// <param name="Until">2026-12-10: the yyyy-MM-dd of Period "date".</param>
    /// <param name="Sector">2026-12-21: an unblock by a login covering both sectors that resumes this stopped sector (<see cref="AgencySectorStops"/>).</param>
    public sealed record ReasonRequest(string? Reason, string? Period = null, string? Until = null, string? Sector = null);

    /// <summary>
    /// Blocks an agency (SP_BLOCK_UNBLOCK_USER, which also blocks it in ZED_SURVEILLANCE). 2026-12-21 (the user chose option B): a
    /// login limited to one sector stops only the new cases of its sector for an agency that serves both (<see cref="AgencySectorStops"/>).
    /// </summary>
    [HttpPost("{userId}/block")]
    public async Task<ActionResult<MessageResponse>> Block(string userId, ReasonRequest req, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        if (!StaffUserRules.TryText(req.Reason, 2000, required: true, multiline: true, out var reason))
            return this.Problem400("Please enter the reason for blocking (up to 2000 characters).");
        if (StaffUserActions.PeriodError(req.Period, req.Until, out var period) is { } periodError) return this.Problem400(periodError);
        if ((await LoginUserScope.ForAsync(HttpContext, ct)).StopSectorOf(agency.UserId) is { } sector)
            return await AgencySectorStops.StopAsync(this, db, host, Mail, agency, sector, reason!, period, UserId, log, ct);
        return await StaffUserActions.BlockAsync(this, db, host, Mail, agency, reason!, UserId, log, ct, period);
    }

    /// <summary>Unblocks an agency; 2026-12-21: or resumes a stopped sector (<see cref="AgencySectorStops.ResumeOf"/>).</summary>
    [HttpPost("{userId}/unblock")]
    public async Task<ActionResult<MessageResponse>> Unblock(string userId, ReasonRequest? req, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        if (StaffUserActions.ReasonError(req?.Reason, block: false, out var reason) is { } error) return this.Problem400(error);
        var (sector, sectorError) = AgencySectorStops.ResumeOf(await LoginUserScope.ForAsync(HttpContext, ct), agency.UserId, req?.Sector,
            AgencySectorStops.Of(await AgencySectorStops.ListAsync(db, log, ct), agency.UserId));
        if (sectorError is not null) return this.Problem400(sectorError);
        if (sector is not null) return await AgencySectorStops.ResumeAsync(this, db, host, Mail, agency, sector, reason!, UserId, log, ct);
        return await StaffUserActions.UnblockAsync(this, db, host, Mail, agency, reason!, UserId, log, ct);
    }

    /// <summary>E-mails the agency a link to set a new password (the MasterAdmin never sees or sets it).</summary>
    [HttpPost("{userId}/password-reset")]
    public async Task<ActionResult<MessageResponse>> PasswordReset(string userId, [FromServices] StaffPasswordResets resets, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        return this.ToResponse(await resets.SendByAdminAsync(agency.UserId, CurrentUser, HttpContext.Connection.RemoteIpAddress?.ToString(), ct));
    }

    public sealed record BronzeRequest(bool Allow, string? Reason);

    /// <summary>Enables or disables Bronze assessments for an agency (legacy route; see <see cref="LevelAssessments"/>).</summary>
    [HttpPost("{userId}/bronze-assessments")]
    public Task<ActionResult<MessageResponse>> BronzeAssessments(string userId, BronzeRequest req, CancellationToken ct) =>
        LevelAssessments(userId, new LevelRequest("Bronze", req.Allow, req.Reason), ct);

    public sealed record LevelRequest(string? Level, bool Allow, string? Reason);

    /// <summary>
    /// Enables or disables one certification level (Bronze, Silver, Gold, ZED-X) for an agency's allotment (2026-11-08; before,
    /// Bronze only) and informs it by e-mail. Work already allotted is not changed.
    /// </summary>
    [HttpPost("{userId}/level-assessments")]
    public async Task<ActionResult<MessageResponse>> LevelAssessments(string userId, LevelRequest req, CancellationToken ct)
    {
        // Certification levels are allotted on main (SP_BLOCK_UNBLOCK_BRONZE_AGENCY is not in ZED_CONSULTANT).
        if (host.IsConsultancy()) return NotFound();
        if (AgencyLevels.Find(req.Level) is not { } level) return this.Problem400("Please choose a valid certification level.");
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        // 2026-12-24: a login limited to some levels switches those only (as its purchase orders).
        if (!(await HttpContext.LoginScopeAsync(ct)).AllowsLevel(level.Code))
            return Problem(title: Expenditure.PurchaseOrdersController.LevelNotCovered(level.Code), statusCode: StatusCodes.Status403Forbidden);
        string? reason = null;
        if (!req.Allow && !StaffUserRules.TryText(req.Reason, 2000, required: true, multiline: true, out reason))
            return this.Problem400($"Please enter the reason for disabling {level.Name} assessments (up to 2000 characters).");

        if (level.Column is null)
        {
            var sets = await db.QueryProcMultipleAsync("SP_BLOCK_UNBLOCK_BRONZE_AGENCY",
                new { AllowBronzeAssessments = req.Allow, UserId = agency.UserId, ReasonForBlock = reason ?? "" }, ct);
            if (sets[0].FirstOrDefault()?.Text("StatusCode") != "200")
                return this.Problem400("The Bronze assessment setting could not be changed. Please try again.");
        }
        else
        {
            try
            {
                await db.ExecuteSqlAsync(AgencyLevels.SaveSql(level), new { Allow = req.Allow, Reason = req.Allow ? null : reason, UserId = agency.UserId }, ct);
            }
            catch (System.Data.Common.DbException ex)
            {
                log.LogError(ex, "{Level} assessments not saved for agency {UserId} (is migration 0060 applied?)", level.Name, agency.UserId);
                return this.Problem400($"The {level.Name} assessment setting could not be changed. Please try again.");
            }
        }
        log.LogInformation("{Level} assessments {State} for agency {UserId} by {Actor}", level.Name, req.Allow ? "enabled" : "disabled", agency.UserId, UserId);
        // 2026-11-21: in the agency's History as an edit of its certification levels, with the reason of a disabling.
        await UserBlockHistory.RecordAsync(db, agency.UserId, (int)UserRole.Agency, UserBlockHistory.Edited, reason, StaffUserActions.HistoryActor(this, UserId),
            RoleId, log, ct, AccountChanges.ToJson([req.Allow ? new AccountChange("levels", Added: [level.Name]) : new AccountChange("levels", Removed: [level.Name])]));

        var r = agency.Row;
        if (StaffUserRules.IsEmail(r.Text("Email")))
            await Mail.SendAsync<StaffBronzeAssessmentEmail>(r.Text("Email"),
                $"“MSME Sustainable (ZED) Certification” - Allocation of {level.Name} Assessment " + (req.Allow ? "Enabled: " : "Disabled: ") + agency.UserId, new()
                {
                    [nameof(StaffBronzeAssessmentEmail.Allowed)] = req.Allow,
                    [nameof(StaffBronzeAssessmentEmail.Level)] = level.Name,
                    [nameof(StaffBronzeAssessmentEmail.UserName)] = r.Text("UserName"),
                    [nameof(StaffBronzeAssessmentEmail.UserId)] = agency.UserId,
                    [nameof(StaffBronzeAssessmentEmail.Reason)] = reason,
                    [nameof(StaffBronzeAssessmentEmail.SpocName)] = StaffUserRules.SpocOrAgency(r.Text("SpocName"), r.Text("UserName")),
                    [nameof(StaffBronzeAssessmentEmail.MobileNo)] = r.Text("MobileNo"),
                    [nameof(StaffBronzeAssessmentEmail.EmailId)] = r.Text("Email"),
                    [nameof(StaffBronzeAssessmentEmail.LoginUrl)] = Mail.LoginUrl,
                }, ct);
        return new MessageResponse($"{level.Name} assessments " + (req.Allow ? "enabled successfully." : "disabled successfully."));
    }

    public sealed record MobileRequest(string? MobileNo);

    /// <summary>Changes the SPOC mobile number (legacy ResetMobileNo, which had no UI and no authorisation).</summary>
    [HttpPost("{userId}/mobile")]
    public async Task<ActionResult<MessageResponse>> ResetMobile(string userId, MobileRequest req, CancellationToken ct)
    {
        var agency = await FindAsync(userId, ct);
        if (agency is null) return NotFound();
        return await StaffUserActions.ResetMobileAsync(this, db, agency, UserRole.Agency, req.MobileNo, UserId, log, ct);
    }

    private async Task<ManagedUser?> FindAsync(string userId, CancellationToken ct)
    {
        var agency = await StaffUserRules.LoadAsync(db, userId, UserRole.Agency, ct);
        if (agency is null || !StaffUserRules.CanManage(CurrentUser, agency, UserRole.Agency)) return null;
        // 2026-12-19 (security review M-06): an operation admin only the agencies of its scope.
        if (!await StaffUserRules.InLoginScopeAsync(HttpContext, agency, UserRole.Agency, ct)) return null;
        // 2026-11-20: an incentive verification agency (desktop or onsite) is managed on its own page (Incentive Verification Agencies), never here.
        if (!host.IsConsultancy() && (await global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.IdsAsync(db, log, ct)).Contains(agency.UserId.Trim())) return null;
        return agency;
    }

    private static List<Sector> Sectors(ResultSets sets) =>
        // 2026-11-16: a disabled sector (Master → Sectors) is not offered.
        sets[0].Where(r => !Masters.StaffMastersController.SectorDisabled(r))
            .Select(r => new Sector(r.Text("SectorCode"), r.Text("SectorName"))).Where(s => s.SectorCode.Length > 0).ToList();

    private static List<OrgPartner> Partners(IReadOnlyList<IDictionary<string, object?>> set) =>
        set.Select(r => new OrgPartner(r.Text("UserId"), r.Text("FirstName"))).Where(p => p.UserId.Length > 0).ToList();

    private sealed record AgencyValues(
        string UserName, string SpocName, string EmailId, string MobileNo, string Address, string PinCode, string? GstNumber,
        List<string> States, List<string> NicSectors, string? OrgPartnerId, bool DesktopVerification, bool SiteVerification,
        bool FinancialVerification, string? ReasonForRejection);

    /// <summary>States and sectors must be in the current lists or already be on the agency being updated.</summary>
    private static (AgencyValues? Values, string? Error) Validate(AgencyRequest req, List<Sector> sectors, IEnumerable<string> partners, ManagedUser? existing)
    {
        var isUpdate = existing is not null;
        if (!StaffUserRules.TryName(req.UserName, 100, true, out var name)) return (null, "Please enter the agency name (up to 100 characters).");
        if (!StaffUserRules.TryName(req.SpocName, 100, true, out var spoc)) return (null, "Please enter the SPOC name (up to 100 characters).");
        var mail = req.EmailId?.Trim();
        if (!StaffUserRules.IsEmail(mail)) return (null, "Please enter a valid SPOC Email ID.");
        var mobile = req.MobileNo?.Trim();
        if (mobile is null || !StaffUserRules.MobilePattern().IsMatch(mobile)) return (null, "Please enter a valid 10 digit SPOC mobile number.");
        if (!StaffUserRules.TryText(req.Address, 2000, true, true, out var address)) return (null, "Please enter the registered address (up to 2000 characters).");
        if (Zed.Core.Data.LegacyText.Problem(address, "address") is { } unsaved) return (null, unsaved);
        var pin = req.PinCode?.Trim();
        if (pin is null || !StaffUserRules.PinCodePattern().IsMatch(pin)) return (null, "Please enter a valid 6 digit PinCode.");
        var gst = string.IsNullOrWhiteSpace(req.GstNumber) ? null : req.GstNumber.Trim().ToUpperInvariant();
        if (!StaffUserRules.IsGst(gst)) return (null, "Please enter a valid GSTIN.");
        var states = StaffUserRules.OnlyAllowed(req.States, StaffUserRules.States.Concat(existing?.States ?? []));
        if (states is null) return (null, "Please select valid states.");
        var nic = StaffUserRules.OnlyAllowed(req.NicSectors, sectors.Select(s => s.SectorCode).Concat(existing?.NicSectors ?? []));
        if (nic is null) return (null, "Please select valid NIC sectors.");
        string? partner = null;
        if (!string.IsNullOrWhiteSpace(req.OrgPartnerId))
        {
            partner = partners.FirstOrDefault(p => string.Equals(p, req.OrgPartnerId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (partner is null) return (null, "Please select a valid organising partner.");
        }
        if (!req.DesktopVerification && !req.SiteVerification && !req.FinancialVerification)
            return (null, "Please select atleast one verification.");
        string? reason = null;
        if (isUpdate && !StaffUserRules.TryText(req.ReasonForRejection, 2000, false, true, out reason))
            return (null, "The reason for block can be up to 2000 characters.");
        return (new AgencyValues(name!, spoc!, mail!, mobile, address!, pin, gst, states, nic, partner,
            req.DesktopVerification, req.SiteVerification, req.FinancialVerification, reason), null);
    }

    private async Task<(string? State, List<string> Districts, string? Error)> TuPreferenceAsync(AgencyRequest req, CancellationToken ct) =>
        host.IsConsultancy()
            ? await ConsultancyUsers.TuPreferenceAsync(db, req.FinancialVerification, req.TuPreferredState, req.TuPreferredDistricts, ct)
            : (null, [], null);

    /// <summary>Parameters of SP_INSERT_USER / SP_UPDATE_USER (per system); the role is always 2.</summary>
    private object Parameters(AgencyValues v, string? existingUserId, string? password, string? tuState, List<string> tuDistricts) =>
        host.IsConsultancy()
            ? ConsultancyUsers.Parameters(existingUserId, v.UserName, password, (int)UserRole.Agency, v.EmailId, v.MobileNo, UserId,
                v.SpocName, v.Address, v.PinCode, v.States, v.NicSectors, [], null, null, v.GstNumber,
                v.DesktopVerification, v.SiteVerification, v.FinancialVerification, v.ReasonForRejection, tuState, tuDistricts, null, null)
            : MainParameters(v, existingUserId, password);

    /// <summary>Main's SP_INSERT_USER / SP_UPDATE_USER as UserHelper.AddAssessors sent them.</summary>
    private object MainParameters(AgencyValues v, string? existingUserId, string? password) => new
    {
        UserId = existingUserId,
        v.UserName,
        v.SpocName,
        RoleId = (int)UserRole.Agency,
        Email = v.EmailId,
        v.MobileNo,
        CreatedBy = UserId,
        v.Address,
        v.PinCode,
        v.GstNumber,
        IdProofType = (string?)null,
        v.DesktopVerification,
        v.SiteVerification,
        v.FinancialVerification,
        IdProofNumber = (string?)null,
        Password = password,
        v.ReasonForRejection,
        AssessorType = (string?)null,
        CertificateNo = (string?)null,
        ProfessionalEmail = (string?)null,
        v.OrgPartnerId,
        PreferredStates = StaffUserRules.Csv(v.States),
        NicSectors = StaffUserRules.Csv(v.NicSectors),
        AreaOfknowledge = (string?)null,
    };
}
