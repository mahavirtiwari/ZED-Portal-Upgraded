using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Templates;
using TatAccess = Zed.Portal.Features.Staff.TatDashboard.TatDashboardAccess;
using MisAccess = Zed.Portal.Features.Staff.Mis.MisAccess;
using FinTabs = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs;
using FinAccess = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardAccess;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// New in V4: Admin → User Management. The Admin creates and maintains the logins nobody could create on the old portals
/// (they were inserted in the database): Master Admins, Ministry, MSME DFOs (StateCoordinator, per state: the NEFT lists
/// show that state) and the dashboard logins (SuperAdmin, CitizenFeedback, QC). Plain Users rows, so the legacy login and
/// procedures treat them as before; the password is generated and hashed (PasswordStore). A new login is mailed a one-time
/// link to set its password; Master Admin and Super Admin logins get the generated password (<see cref="StaffWelcomeLogin"/>).
/// Block, unblock, an edit or a password reset ends the user's sessions (<see cref="SessionStamps"/>).
/// </summary>
[Route("api/staff/accounts")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StaffAccountsController(
    ISqlExecutor db,
    PortalHost host,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    EmailAddresses addresses,
    ILogger<StaffAccountsController> log) : StaffApiController
{
    /// <param name="HasScope">Master Admin and Ministry (2026-11-07): MSME category and certification levels.</param>
    /// <param name="HasStateScope">Master Admin: also the applicable states.</param>
    /// <param name="HasScreens">Dashboard Admin (2026-11-07): the screens the Admin ticks per portal (<see cref="DashboardScreens"/>).</param>
    /// <param name="CanAdd">False where existing logins are only listed (a Dashboard Admin is created on the main portal).</param>
    /// <param name="HasLevels">False for the MSME DFO (its scope is category, states and districts).</param>
    /// <param name="HasDistricts">MSME DFO (2026-11-07): the districts among its states.</param>
    /// <param name="HasNeftLists">MSME DFO: Financial Assistance (main) and / or Handholding (Technology Upgradation).</param>
    /// <param name="IncentivesOnly">2026-11-24: the Incentives Master Admin, a Master Admin with only the incentive screens
    /// (<see cref="IncentivesAdmins"/>; dbo.Users.ScreenAccess 'incentives').</param>
    /// <param name="HasTatDashboard">2026-12-03 (approved TAT dashboard): the Master Admin types on main: the "TAT dashboard" tick
    /// (dbo.Users.DashboardAccess, migration 0127). A Dashboard Admin has it among its screens.</param>
    /// <param name="HasDashboardStates">2026-12-03: the dashboards' states (dbo.Users.DashboardStates; none ticked = all India), on main.</param>
    /// <param name="NoMisEdit">2026-12-06: the Consultancy Master Admin: the TAT and MIS dashboards (migration 0145) but not the editing of
    /// the MIS targets (main's).</param>
    /// <param name="NoFeedbackViews">2026-12-09: the Consultancy / Surveillance Master Admin: no "Feedback" / "Ratings" view ticks (main's). 2026-12-11:
    /// it has them (its own module) and the Financial dashboard tick (its own tab): nothing is refused it any more.</param>
    /// <param name="HasFinancialTabs">2026-12-11 (the user: "In case of ministry, MSME DFO. The tabs clicked and ticked should be there, like
    /// dashboard admin"): the Ministry login and the MSME DFO on main: the Financial dashboard's tabs ticked (dbo.Users.DashboardAccess,
    /// <see cref="FinTabs"/>).</param>
    public sealed record AccountType(int RoleId, string Label, bool NeedsState, PortalSystem[] Systems, bool HasScope = false, bool HasStateScope = false,
        bool HasScreens = false, bool CanAdd = true, bool HasLevels = true, bool HasDistricts = false, bool HasNeftLists = false, bool IncentivesOnly = false,
        bool HasTatDashboard = false, bool HasDashboardStates = false, bool NoMisEdit = false, bool NoFeedbackViews = false, bool HasFinancialTabs = false)
    {
        /// <summary>The type's id in the page (the role, but <see cref="IncentivesAdmins.TypeId"/> for the Incentives Master Admin).</summary>
        public int TypeId => IncentivesOnly ? IncentivesAdmins.TypeId : RoleId;
    }

    private static readonly PortalSystem[] All = [PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance];

    /// <summary>The logins the Admin creates; MSME DFOs only where the NEFT screens are (main and consultancy).</summary>
    public static readonly IReadOnlyList<AccountType> Types =
    [
        new((int)UserRole.MasterAdmin, "Master Admin", false, All, HasScope: true, HasStateScope: true, HasTatDashboard: true, HasDashboardStates: true),
        // 2026-11-24 (approved design): a Master Admin of the incentive screens only; the incentives are on the main portal only.
        new((int)UserRole.MasterAdmin, IncentivesAdmins.Label, false, [PortalSystem.Main], HasScope: true, HasStateScope: true, IncentivesOnly: true,
            HasTatDashboard: true, HasDashboardStates: true),
        // 2026-12-12 (approved Dashboards panel): the Financial tabs of a Ministry login and an MSME DFO are given per type there.
        new((int)UserRole.Ministry, "Ministry", false, All, HasScope: true),
        // One MSME DFO for Financial Assistance and Handholding (2026-11-07): category, states and districts; added on main.
        new((int)UserRole.StateCoordinator, "MSME DFO", false, [PortalSystem.Main, PortalSystem.Consultancy],
            HasScope: true, HasStateScope: true, HasLevels: false, HasDistricts: true, HasNeftLists: true),
        // One Dashboard Admin (2026-11-07) instead of Super Admin, Citizen Feedback and QC (migration 0058 turned those into it).
        new((int)UserRole.SuperAdmin, "Dashboard Admin", false, All, HasScope: true, HasStateScope: true, HasScreens: true, HasDashboardStates: true),
    ];

    public sealed record StateOption(string Code, string Name);

    public sealed record AccountRow(
        string UserId, string? UserName, int RoleId, string? Email, string? MobileNo, string? StateCode, bool? IsActive, string? CreatedBy, DateTime? CreatedDate)
    {
        /// <summary>The scope (migration 0057): Manufacturing / Services / Both, level codes, state codes; empty = no limit.</summary>
        public string? SectorActivity { get; init; }
        public IReadOnlyList<string> Levels { get; init; } = [];
        public IReadOnlyList<string> States { get; init; } = [];
        /// <summary>MSME DFO: the district codes among its states; empty = every district.</summary>
        public IReadOnlyList<string> Districts { get; init; } = [];
        /// <summary>Dashboard Admin: the ticked "{portal}:{key}" screens; MSME DFO: its NEFT lists ("main:neft", ...); null = every one.</summary>
        public IReadOnlyList<string>? Screens { get; init; }

        /// <summary>2026-11-24: the login type (<see cref="AccountType.TypeId"/>): the role, or the Incentives Master Admin's.</summary>
        public int TypeId { get; init; } = RoleId;

        /// <summary>2026-12-03: a Master Admin / Incentives Master Admin given the TAT dashboard (dbo.Users.DashboardAccess).</summary>
        public bool TatDashboard { get; init; }

        /// <summary>2026-12-03: the dashboards' state codes (dbo.Users.DashboardStates); empty = all India.</summary>
        public IReadOnlyList<string> DashboardStates { get; init; } = [];

        /// <summary>2026-12-03 (approved MIS module): a Master Admin type given the MIS dashboard / the editing of its targets (dbo.Users.DashboardAccess).</summary>
        public bool MisDashboard { get; init; }
        public bool MisEdit { get; init; }

        /// <summary>2026-12-09: a Master Admin type given the feedback answers / the ratings, view only (dbo.Users.DashboardAccess).</summary>
        public bool FeedbackView { get; init; }
        public bool RatingsView { get; init; }

        /// <summary>2026-12-09 (approved Financial dashboard): a Master Admin type given the Financial dashboard (dbo.Users.DashboardAccess).</summary>
        public bool FinancialDashboard { get; init; }

        /// <summary>2026-12-11: a Ministry login's / an MSME DFO's Financial dashboard tabs (never set = every tab); null for other logins.</summary>
        public IReadOnlyList<string>? FinancialTabs { get; init; }
    }

    public sealed record LevelOption(string Code, string Name);

    /// <summary>A screen a Dashboard Admin can be given on a portal.</summary>
    public sealed record ScreenOption(string Portal, string PortalName, string Key, string Label, string Group, string? Hint);

    public sealed record AccountsResponse(IReadOnlyList<AccountType> Types, IReadOnlyList<StateOption> States, IReadOnlyList<AccountRow> Accounts)
    {
        public IReadOnlyList<LevelOption> Levels { get; init; } = [];
        public IReadOnlyList<ScreenOption> Screens { get; init; } = [];
        /// <summary>2026-12-10: user ID → when its timed block ends (a blocked login not listed is blocked for life).</summary>
        public IReadOnlyDictionary<string, DateTime> BlockEnds { get; init; } = new Dictionary<string, DateTime>();
    }

    /// <param name="SectorActivity">Master Admin / Ministry: Manufacturing, Services or Both (empty = Both).</param>
    /// <param name="Levels">Master Admin / Ministry: the level codes; empty = every level.</param>
    /// <param name="States">Master Admin: the state codes; empty = every state.</param>
    /// <param name="Screens">Dashboard Admin: the ticked "{portal}:{key}" screens.</param>
    /// <param name="Districts">MSME DFO: district codes among its states.</param>
    /// <param name="NeftLists">MSME DFO: "main" (Financial Assistance) and / or "consultancy" (Handholding).</param>
    /// <param name="TypeId">2026-11-24: the login type when it is not the role (<see cref="IncentivesAdmins.TypeId"/>).</param>
    /// <param name="TatDashboard">2026-12-03: a Master Admin type: the "TAT dashboard" tick (null = unchanged).</param>
    /// <param name="DashboardStates">2026-12-03: the dashboards' state codes; empty = all India (null with TatDashboard null = unchanged).</param>
    public sealed record AccountRequest(string? UserId, int RoleId, string? UserName, string? Email, string? MobileNo, string? StateCode,
        string? SectorActivity = null, List<string>? Levels = null, List<string>? States = null, List<string>? Screens = null,
        List<string>? Districts = null, List<string>? NeftLists = null, int? TypeId = null, bool? TatDashboard = null, List<string>? DashboardStates = null,
        bool? MisDashboard = null, bool? MisEdit = null, bool? FeedbackView = null, bool? RatingsView = null, bool? FinancialDashboard = null,
        List<string>? FinancialTabs = null);

    public sealed record CreatedAccountResponse(string Message, string UserId);

    /// <summary>This portal's login types; a Dashboard Admin is added only on main (it opens the other portals from there).</summary>
    private IReadOnlyList<AccountType> Mine =>
        Types.Where(t => t.Systems.Contains(host.System))
            .Select(t => (t.HasScreens || t.HasNeftLists) && host.System != PortalSystem.Main ? t with { CanAdd = false } : t)
            // 2026-12-11: the Ministry's / MSME DFO's Financial dashboard tabs are main's (the dashboard is served to them there).
            .Select(t => t.HasFinancialTabs && host.System != PortalSystem.Main ? t with { HasFinancialTabs = false } : t)
            // 2026-12-03: the TAT dashboard is the main portal's (it reads the other portals from there).
            // 2026-12-06 (the product owner): and the Consultancy Master Admin's (its handholding cases), with the MIS dashboard (read only).
            .Select(t => host.System == PortalSystem.Main ? t
                // The same day (Surveillance audit): the Surveillance Master Admin's (its surveillance cases, migration 0147).
                : host.System is PortalSystem.Consultancy or PortalSystem.Surveillance && t.RoleId == (int)UserRole.MasterAdmin && t.HasTatDashboard
                    ? t with { NoMisEdit = true, NoFeedbackViews = true }
                : t with { HasTatDashboard = false, HasDashboardStates = false }).ToList();

    private int[] MyRoles => Mine.Select(t => t.RoleId).Distinct().ToArray();

    [HttpGet]
    public async Task<AccountsResponse> List(CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<AccountRow>(
            "SELECT UserId, UserName, RoleId, Email, MobileNo, StateCode, IsActive, CreatedBy, CreatedDate FROM Users " +
            // NEFT Admins (state ALL) are managed by the Master Admin (Neft/NeftAdminsController, 2026-11-07).
            "WHERE RoleId IN @Roles AND NOT (RoleId = 6 AND ISNULL(StateCode, '') = 'ALL') ORDER BY RoleId, UserId;", new { Roles = MyRoles }, ct);
        var scopes = await ScopesAsync(ct);
        var screens = await ScreensAsync(ct);
        // 2026-12-06: the Consultancy portal's too (its Master Admin's TAT / MIS dashboard ticks, migration 0145).
        // 2026-12-06 (Surveillance audit): and the Surveillance portal's (migration 0147).
        var dashboards = host.System is PortalSystem.Main or PortalSystem.Consultancy or PortalSystem.Surveillance ? await DashboardsAsync(ct) : [];
        // 2026-12-12 (approved Dashboards panel): the panel starts from the logins' own dashboard ticks; work that out (once) before a
        // login form is saved again, which no longer keeps them.
        if (host.System is PortalSystem.Main or PortalSystem.Consultancy or PortalSystem.Surveillance)
            await DashboardTypeAccess.ReadAsync(HttpContext.RequestServices, host.System, log, ct);
        return new AccountsResponse(Mine, States, rows.Select(r => WithScope(r, scopes) with
        {
            TypeId = TypeIdOf(r.RoleId, screens.GetValueOrDefault(r.UserId)),
            // 2026-12-12 (approved Dashboards panel): the TAT, MIS and Financial dashboards are given per login type (DashboardTypeAccess).
            DashboardStates = LoginScope.Split(dashboards.GetValueOrDefault(r.UserId)?.DashboardStates),
            FeedbackView = r.RoleId == (int)UserRole.MasterAdmin && MisAccess.HasTick(dashboards.GetValueOrDefault(r.UserId)?.DashboardAccess, DashboardScreens.Feedback),
            RatingsView = r.RoleId == (int)UserRole.MasterAdmin && MisAccess.HasTick(dashboards.GetValueOrDefault(r.UserId)?.DashboardAccess, DashboardScreens.Ratings),
            Screens = r.RoleId is (int)UserRole.SuperAdmin or (int)UserRole.StateCoordinator && screens.TryGetValue(r.UserId, out var sc)
                ? DashboardScreens.Parse(sc)!.Where(k => !string.Equals(k, DashboardScreens.LegacyFinancial, StringComparison.OrdinalIgnoreCase) && !DashboardTypeAccess.IsPanelScreen(k)).ToList() : null,
            Districts = r.RoleId == (int)UserRole.StateCoordinator && scopes.TryGetValue(r.UserId, out var sd) ? LoginScope.Split(sd.ScopeDistricts) : [],
        }).ToList()) { Levels = LevelOptions, Screens = ScreenOptions, BlockEnds = await StaffBlockStore.UntilAsync(db, log, ct) };
    }

    // ---- Dashboard Admin screens (migration 0058) --------------------------------------------------

    // 2026-11-24: also a Master Admin's ('incentives': the Incentives Master Admin, IncentivesAdmins).
    internal const string ScreensListSql = "SELECT UserId, ScreenAccess FROM Users WHERE RoleId IN (6, 7, 10) AND ScreenAccess IS NOT NULL;";
    internal const string SaveScreensSql = "UPDATE Users SET ScreenAccess = @ScreenAccess WHERE UserId = @UserId AND RoleId IN (6, 7, 10);";
    internal const string ScreenOfSql = "SELECT TOP (1) UserId, ScreenAccess FROM Users WHERE UserId = @UserId AND RoleId = @RoleId;";

    /// <summary>The login type of a row: its role, or the Incentives Master Admin's for a Master Admin with ScreenAccess 'incentives'.</summary>
    internal static int TypeIdOf(int roleId, string? screenAccess) =>
        roleId == (int)UserRole.MasterAdmin && IncentivesAdmins.IsStored(screenAccess) ? IncentivesAdmins.TypeId : roleId;

    /// <summary>The login type of one row (its role when the screens cannot be read).</summary>
    private async Task<int> TypeIdOfAsync(AccountRow row, CancellationToken ct)
    {
        if (row.RoleId != (int)UserRole.MasterAdmin) return row.RoleId;
        try
        {
            var r = (await db.QuerySqlAsync<ScreenRow>(ScreenOfSql, new { row.UserId, row.RoleId }, ct)).FirstOrDefault();
            return TypeIdOf(row.RoleId, r?.ScreenAccess);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Screens of {UserId} not read (is migration 0058 applied?)", row.UserId);
            return row.RoleId;
        }
    }

    private string LabelOf(int typeId) => Types.FirstOrDefault(t => t.TypeId == typeId)?.Label ?? "Dashboard Admin";

    public sealed record ScreenRow(string UserId, string? ScreenAccess);

    private static readonly IReadOnlyDictionary<PortalSystem, string> PortalNames = new Dictionary<PortalSystem, string>
    {
        [PortalSystem.Main] = "ZED Certification", [PortalSystem.Consultancy] = "Handholding", [PortalSystem.Surveillance] = "Surveillance",
    };

    /// <summary>The screens of the portals a Dashboard Admin of this portal opens (main: all three; the others: their own).</summary>
    private IReadOnlyList<ScreenOption> ScreenOptions =>
        (host.System == PortalSystem.Main ? [PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance] : new[] { host.System })
        // 2026-12-12 (approved Dashboards panel): without the dashboards the panel gives per type (TAT, Financial tabs, MIS, Edit targets, Incentives).
        .SelectMany(p => DashboardScreens.Screens.Where(s => s.Systems.Contains(p) && !DashboardTypeAccess.IsPanelScreen("main:" + s.Key))
            .Select(s => new ScreenOption(DashboardScreens.KeyOf(p), PortalNames[p], s.Key, s.Label, s.Group, s.Hint)))
        .ToList();

    private async Task<Dictionary<string, string?>> ScreensAsync(CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<ScreenRow>(ScreensListSql, null, ct))
                .GroupBy(r => r.UserId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().ScreenAccess, StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Dashboard Admin screens not read (is migration 0058 applied?)");
            return [];
        }
    }

    /// <summary>The ticked screens as stored ("{portal}:{key}", only screens this portal offers); null when not a Dashboard Admin.</summary>
    private (string? Value, string? Error) ValidateScreens(AccountType type, AccountRequest req)
    {
        if (!type.HasScreens) return (null, null);
        var offered = ScreenOptions.Select(o => o.Portal + ":" + o.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = new List<string>();
        foreach (var raw in req.Screens ?? [])
        {
            var key = raw?.Trim().ToLowerInvariant() ?? "";
            if (!offered.Contains(key)) return (null, "Please choose the screens from the list.");
            if (!chosen.Contains(key)) chosen.Add(key);
        }
        // 2026-12-12: no screen is allowed when its type has dashboards (User Management → Dashboards); else NothingToOpenAsync refuses it.
        return (string.Join(',', chosen), null);
    }

    /// <summary>
    /// 2026-12-24 (Admin audit): a Dashboard Admin with no screen ticked, while its type has no dashboard in the Dashboards panel either,
    /// signed in to an empty page. Refused with the reason; the privacy and edit ticks open nothing themselves.
    /// </summary>
    private async Task<string?> NothingToOpenAsync(AccountType type, string? screens, CancellationToken ct)
    {
        if (!type.HasScreens) return null;
        if ((DashboardScreens.Parse(screens) ?? new HashSet<string>()).Any(s => !DashboardScreens.IsSetting(s[(s.IndexOf(':') + 1)..]))) return null;
        var ticks = await DashboardTypeAccess.ReadAsync(HttpContext.RequestServices, PortalSystem.Main, log, ct);
        return DashboardTypeAccess.Dashboards.Any(d => ticks.Has(DashboardTypeAccess.DashboardAdmin, d)) ? null
            : "Please tick at least one screen: this login would have nothing to open.";
    }

    private async Task SaveScreensAsync(string userId, string? screens, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(SaveScreensSql, new { UserId = userId, ScreenAccess = screens }, ct);
    }

    // ---- the TAT dashboard and the dashboards' states (migration 0127, main portal) ---------------------------------

    internal const string DashboardsSql =
        "SELECT UserId, DashboardAccess, DashboardStates FROM Users WHERE RoleId IN (6, 7, 8, 10) AND (DashboardAccess IS NOT NULL OR DashboardStates IS NOT NULL);";
    internal const string SaveDashboardsSql =
        "UPDATE Users SET DashboardAccess = @DashboardAccess, DashboardStates = @DashboardStates WHERE UserId = @UserId AND RoleId = @RoleId;";

    public sealed record DashboardRow(string UserId, string? DashboardAccess, string? DashboardStates);

    private async Task<Dictionary<string, DashboardRow>> DashboardsAsync(CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<DashboardRow>(DashboardsSql, null, ct))
                .GroupBy(r => r.UserId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Dashboard access not read (is migration 0127 applied?)");
            return [];
        }
    }

    /// <summary>
    /// The stored DashboardAccess and DashboardStates of a request; Skip when the type has neither or the request sends neither (an
    /// older page: unchanged). Every state ticked = all India (NULL), so a state added later is included.
    /// </summary>
    internal static (bool Skip, string? Access, string? States, string? Error) ValidateDashboards(AccountType type, AccountRequest req)
    {
        // 2026-12-03 (approved MIS module): the same box has the "MIS dashboard" and "Edit MIS targets" ticks, stored in DashboardAccess
        // with the TAT dashboard's (comma-separated "main:{key}").
        // 2026-12-11: a Ministry login's / an MSME DFO's Financial dashboard tabs (null = unchanged; none ticked is stored as none).
        if (type.HasFinancialTabs)
        {
            if (req.FinancialTabs is null) return (true, null, null, null);
            var tabs = req.FinancialTabs.Select(x => x?.Trim().ToLowerInvariant() ?? "").ToList();
            if (tabs.Any(x => !FinTabs.All.Contains(x))) return (false, null, null, "Please choose the Financial dashboard tabs from the list.");
            return (false, FinTabs.ToStored(tabs), null, null);
        }
        if (!(type.HasTatDashboard || type.HasDashboardStates)
            || (req.TatDashboard is null && req.DashboardStates is null && req.MisDashboard is null && req.MisEdit is null
                && req.FeedbackView is null && req.RatingsView is null && req.FinancialDashboard is null)) return (true, null, null, null);
        var states = new List<string>();
        foreach (var st in type.HasDashboardStates ? req.DashboardStates ?? [] : [])
        {
            var code = st?.Trim() ?? "";
            if (!DashboardFilters.States.ContainsKey(code)) return (false, null, null, "Please choose the dashboard states from the list.");
            if (!states.Contains(code, StringComparer.OrdinalIgnoreCase)) states.Add(code);
        }
        if (states.Count == DashboardFilters.States.Count) states.Clear();
        var ticks = new List<string>();
        if (type.HasTatDashboard && req.TatDashboard == true) ticks.Add(TatAccess.Stored);
        if (type.HasTatDashboard && req.MisDashboard == true) ticks.Add(MisAccess.StoredOf(DashboardScreens.MisDashboard));
        if (type.HasTatDashboard && !type.NoMisEdit && req.MisEdit == true) ticks.Add(MisAccess.StoredOf(DashboardScreens.MisEdit));
        // 2026-12-09: the feedback answers and the ratings, view only. 2026-12-11 (approved mock-up): the Consultancy / Surveillance
        // Master Admin's too (its own module's tab; FeedbackViewAccess).
        if (type.HasTatDashboard && req.FeedbackView == true) ticks.Add(MisAccess.StoredOf(DashboardScreens.Feedback));
        if (type.HasTatDashboard && req.RatingsView == true) ticks.Add(MisAccess.StoredOf(DashboardScreens.Ratings));
        // 2026-12-09 (approved Financial dashboard). 2026-12-11 (module tabs): the Consultancy / Surveillance Master Admin's too (its
        // Handholding / Surveillance tab, served on its own portal).
        if (type.HasTatDashboard && req.FinancialDashboard == true) ticks.Add(MisAccess.StoredOf(DashboardScreens.Financial));
        var access = ticks.Count > 0 ? string.Join(',', ticks) : null;
        return (false, access, LoginScope.Join(states), null);
    }

    public const string DashboardsNotSaved = " The TAT dashboard settings could not be saved: please ask the administrator to apply database migration 0127.";

    /// <summary>False when the columns are not there (before migration 0127) and something was to be stored.</summary>
    private async Task<bool> SaveDashboardsAsync(string userId, int roleId, string? access, string? states, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveDashboardsSql, new { UserId = userId, RoleId = roleId, DashboardAccess = access, DashboardStates = states }, ct);
            return true;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Dashboard access of {UserId} not saved (is migration 0127 applied?)", userId);
            return access is null && states is null;
        }
    }

    // ---- scope (migration 0057) ------------------------------------------------------------------

    internal const string ScopesSql =
        "SELECT UserId, SectorActivity, ScopeLevels, ScopeStates, ScopeDistricts FROM Users WHERE RoleId IN (6, 7, 8, 10) " +
        "AND (SectorActivity IS NOT NULL OR ScopeLevels IS NOT NULL OR ScopeStates IS NOT NULL OR ScopeDistricts IS NOT NULL);";
    internal const string SaveScopeSql =
        "UPDATE Users SET SectorActivity = @SectorActivity, ScopeLevels = @ScopeLevels, ScopeStates = @ScopeStates, ScopeDistricts = @ScopeDistricts " +
        "WHERE UserId = @UserId AND RoleId = @RoleId;";

    public sealed record ScopeRow(string UserId, string? SectorActivity, string? ScopeLevels, string? ScopeStates, string? ScopeDistricts = null);

    /// <summary>Every level of Administration → Certification Levels (2026-11-08: also the levels the Admin adds).</summary>
    private static IReadOnlyList<LevelOption> AllLevelOptions =>
        [.. Zed.Core.Data.LevelRegistry.All.Select(l => new LevelOption(l.Code, l.Name))];

    /// <summary>This portal's levels: the Consultancy portal's handholding is for Silver, Gold and (2026-11-16) ZED-X.</summary>
    private IReadOnlyList<LevelOption> LevelOptions =>
        host.System == PortalSystem.Consultancy ? [.. AllLevelOptions.Where(l => Zed.Core.Data.LevelRegistry.HandholdingLevel(l.Code) is not null)] : AllLevelOptions;

    // ---- MSME DFO districts and NEFT lists (2026-11-07) -------------------------------------------

    public sealed record DistrictOption(string Code, string Name);

    public sealed record StateDistricts(string StateCode, string StateName, IReadOnlyList<DistrictOption> Districts);

    internal const string DistrictsSql =
        "SELECT StateCode, DistrictCode, DistrictName FROM Districts WHERE StateCode IN @States AND ISNULL(IsActive, 1) = 1 ORDER BY DistrictName;";

    public sealed record DistrictRow(string? StateCode, string? DistrictCode, string? DistrictName);

    /// <summary>GET api/staff/accounts/districts?states=9,10: the districts of the chosen states (an MSME DFO's).</summary>
    [HttpGet("districts")]
    public async Task<IReadOnlyList<StateDistricts>> Districts(string? states, CancellationToken ct)
    {
        var codes = (states ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(DashboardFilters.States.ContainsKey).Distinct().ToList();
        if (codes.Count == 0) return [];
        var rows = await DistrictsOfAsync(codes, ct);
        return codes.Select(c => new StateDistricts(c, DashboardFilters.States[c],
            rows.Where(r => SameState(r.StateCode, c)).Select(r => new DistrictOption(r.DistrictCode!.Trim(), r.DistrictName?.Trim() ?? r.DistrictCode!.Trim())).ToList())).ToList();
    }

    private async Task<IReadOnlyList<DistrictRow>> DistrictsOfAsync(IReadOnlyCollection<string> states, CancellationToken ct)
    {
        // Districts.StateCode may be "9" or "09".
        var keys = states.SelectMany(c => new[] { c, c.PadLeft(2, '0') }).Distinct().ToArray();
        return (await db.QuerySqlAsync<DistrictRow>(DistrictsSql, new { States = keys }, ct))
            .Where(r => !string.IsNullOrWhiteSpace(r.DistrictCode) && states.Any(st => SameState(r.StateCode, st))).ToList();
    }

    private static bool SameState(string? a, string b) => Neft.NeftController.NormaliseState(a) == Neft.NeftController.NormaliseState(b);

    /// <summary>An MSME DFO: its districts (among its states) and its NEFT lists, as stored.</summary>
    private async Task<(string? Districts, string? Lists, string? Error)> ValidateDfoAsync(AccountType type, AccountRequest req, IReadOnlyList<string> states, CancellationToken ct)
    {
        if (!type.HasNeftLists) return (null, null, null);
        if (states.Count == 0) return (null, null, "Please choose the MSME DFO's states.");
        var known = await DistrictsOfAsync(states, ct);
        var districts = new List<string>();
        foreach (var d in req.Districts ?? [])
        {
            var code = d?.Trim() ?? "";
            if (!known.Any(k => string.Equals(k.DistrictCode!.Trim(), code, StringComparison.OrdinalIgnoreCase)))
                return (null, null, "Please choose the districts of the chosen states.");
            if (!districts.Contains(code, StringComparer.OrdinalIgnoreCase)) districts.Add(code);
        }
        var lists = (req.NeftLists ?? []).Select(l => l?.Trim().ToLowerInvariant()).Where(l => l is "main" or "consultancy").Distinct().ToList();
        if (lists.Count == 0) return (null, null, "Please tick Financial Assistance and / or Handholding.");
        return (LoginScope.Join(districts), string.Join(',', lists.Select(l => l + ":neft")), null);
    }

    private async Task<Dictionary<string, ScopeRow>> ScopesAsync(CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<ScopeRow>(ScopesSql, null, ct))
                .GroupBy(r => r.UserId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Login scopes not read (is migration 0057 applied?)");
            return [];
        }
    }

    private static AccountRow WithScope(AccountRow r, Dictionary<string, ScopeRow> scopes) =>
        LoginScopes.CanHaveScope(r.RoleId) && scopes.TryGetValue(r.UserId, out var s)
            ? r with { SectorActivity = s.SectorActivity, Levels = LoginScope.Split(s.ScopeLevels), States = LoginScope.Split(s.ScopeStates) }
            : r;

    private sealed record ScopeValues(string? SectorActivity, string? Levels, string? States, string? Districts = null);

    private (ScopeValues? Values, string? Error) ValidateScope(AccountType type, AccountRequest req)
    {
        if (!type.HasScope) return (new ScopeValues(null, null, null), null);
        string? sector = null;
        if (!string.IsNullOrWhiteSpace(req.SectorActivity))
        {
            sector = UserSectorActivity.Canonical(req.SectorActivity);
            if (sector is null) return (null, "Please choose Manufacturing, Services or Both.");
        }
        // 2026-12-13 (Admin audit follow-up): as the page, at least one level; none ticked was saved as every level. (No list at
        // all, from a caller that does not send the levels, still means every level.)
        if (type.HasLevels && req.Levels is { Count: 0 } && LevelOptions.Count > 0) return (null, "Please choose at least one certification level.");
        var levels = new List<string>();
        foreach (var l in type.HasLevels ? req.Levels ?? [] : [])
        {
            var code = LevelOptions.FirstOrDefault(o => string.Equals(o.Code, l?.Trim(), StringComparison.OrdinalIgnoreCase))?.Code;
            if (code is null) return (null, "Please choose the certification levels from the list.");
            if (!levels.Contains(code)) levels.Add(code);
        }
        var states = new List<string>();
        if (type.HasStateScope)
        {
            foreach (var st in req.States ?? [])
            {
                var code = st?.Trim() ?? "";
                if (!DashboardFilters.States.ContainsKey(code)) return (null, "Please choose the applicable states from the list.");
                if (!states.Contains(code, StringComparer.OrdinalIgnoreCase)) states.Add(code);
            }
        }
        // Every level / every state = no limit (stored as NULL), so a level or state added later is included.
        if (levels.Count == LevelOptions.Count) levels.Clear();
        // An MSME DFO keeps its states as chosen (its first one is also its Users.StateCode).
        if (states.Count == DashboardFilters.States.Count && !type.HasNeftLists) states.Clear();
        return (new ScopeValues(sector == UserSectorActivity.Both ? null : sector, LoginScope.Join(levels), LoginScope.Join(states)), null);
    }

    private async Task SaveScopeAsync(string userId, AccountType type, ScopeValues scope, CancellationToken ct)
    {
        if (!type.HasScope) return;
        try
        {
            await db.ExecuteSqlAsync(SaveScopeSql, new { UserId = userId, type.RoleId, scope.SectorActivity, ScopeLevels = scope.Levels, ScopeStates = scope.States, ScopeDistricts = scope.Districts }, ct);
        }
        catch (System.Data.Common.DbException ex) when (scope.SectorActivity is null && scope.Levels is null && scope.States is null)
        {
            log.LogWarning(ex, "Login scope of {UserId} not saved (is migration 0057 applied?)", userId);
        }
        HttpContext.RequestServices.GetRequiredService<LoginScopes>().Forget(userId);
    }

    [HttpPost]
    public async Task<ActionResult<CreatedAccountResponse>> Create(AccountRequest req, CancellationToken ct)
    {
        var userId = req.UserId?.Trim() ?? "";
        if (userId.Length < 4 || !StaffUserRules.IsUserId(userId)) return this.Problem400("Please enter a User ID of 4 to 50 letters and digits.");
        var (type, values, error) = Validate(req, req.TypeId ?? req.RoleId);
        if (error is not null) return this.Problem400(error);
        if (!type!.CanAdd) return this.Problem400("A Dashboard Admin is created on the main ZED portal: it opens this portal from there.");
        var (scope, scopeError) = ValidateScope(type!, req);
        if (scopeError is not null) return this.Problem400(scopeError);
        var (screens, screensError) = ValidateScreens(type!, req);
        if (screensError is not null) return this.Problem400(screensError);
        if (await NothingToOpenAsync(type!, screens, ct) is { } nothing) return this.Problem400(nothing);
        var (districts, lists, dfoError) = await ValidateDfoAsync(type!, req, LoginScope.Split(scope!.States), ct);
        if (dfoError is not null) return this.Problem400(dfoError);
        if (type!.HasNeftLists) { scope = scope! with { Districts = districts }; screens = lists; values = values! with { StateCode = LoginScope.Split(scope.States)[0] }; }
        var dashboards = ValidateDashboards(type!, req);
        if (dashboards.Error is not null) return this.Problem400(dashboards.Error);
        var store = HttpContext.RequestServices.GetRequiredService<SubUserStore>();
        if (await store.IdTakenAsync(userId, ct)) return this.Problem400("This User ID is already in use. Please choose another.");

        var password = SecureRandom.Password();
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        await db.ExecuteSqlAsync(
            "INSERT INTO Users (UserId, Password, UserName, RoleId, IsActive, Email, MobileNo, StateCode, CreatedBy, CreatedDate) " +
            "VALUES (@UserId, @Password, @UserName, @RoleId, 1, @Email, @MobileNo, @StateCode, @CreatedBy, GETDATE());",
            new { UserId = userId, Password = passwords.StoredValueFor(password), values!.UserName, type!.RoleId, values.Email, values.MobileNo, values.StateCode, CreatedBy = UserId }, ct);
        await passwords.SetAsync(userId, password, ct);
        await SaveScopeAsync(userId, type, scope!, ct);
        if (type.HasScreens || type.HasNeftLists) await SaveScreensAsync(userId, screens, ct);
        if (type.IncentivesOnly) await SaveScreensAsync(userId, IncentivesAdmins.ScreenAccess, ct);
        var dashboardsSaved = dashboards.Skip || await SaveDashboardsAsync(userId, type.RoleId, dashboards.Access, dashboards.States, ct);
        log.LogInformation("{Type} login {NewUserId} created by {Actor}", type.Label, userId, UserId);
        // 2026-11-21: the account's history starts with its creation and what it was created with.
        if (await StaffUserActions.HistoryProfileAsync(() => ProfileAsync(values.UserName, values.Email, values.MobileNo, values.StateCode, type,
                new ScopeRow(userId, scope!.SectorActivity, scope.Levels, scope.States, scope.Districts), ct), userId, log) is { } created)
            await StaffUserActions.RecordChangesAsync(this, db, userId, type.RoleId, UserBlockHistory.Created, null, created, log, ct);

        // A one-time link to set the password; Master Admin and Super Admin logins still get the password (StaffWelcomeLogin).
        var login = await StaffWelcomeLogin.ForAsync(HttpContext, userId, type.RoleId, password, UserId, ct);
        var sent = await SendLoginAsync(userId, values.UserName, values.Email, type.Label, login, reset: false, ct);
        return new CreatedAccountResponse((sent
            ? $"{type.Label} login {userId} created. The login details have been sent to {values.Email}."
            : $"{type.Label} login {userId} created, but the e-mail with the login details could not be sent. Please use Reset Password to send them again.")
            + (dashboardsSaved ? "" : DashboardsNotSaved), userId);
    }

    [HttpPut("{userId}")]
    public async Task<ActionResult<MessageResponse>> Update(string userId, AccountRequest req, CancellationToken ct)
    {
        if (await FindAsync(userId, ct) is not { } row) return NotFound();
        if (DashboardAdminOffMain(row) is { } offMain) return offMain;
        // The type is kept (a Master Admin and an Incentives Master Admin are not changed into each other).
        var (type, values, error) = Validate(req, await TypeIdOfAsync(row, ct));
        if (error is not null) return this.Problem400(error);
        var (scope, scopeError) = ValidateScope(type!, req);
        if (scopeError is not null) return this.Problem400(scopeError);
        var (screens, screensError) = ValidateScreens(type!, req);
        if (screensError is not null) return this.Problem400(screensError);
        if (await NothingToOpenAsync(type!, screens, ct) is { } nothing) return this.Problem400(nothing);
        var (districts, lists, dfoError) = await ValidateDfoAsync(type!, req, LoginScope.Split(scope!.States), ct);
        if (dfoError is not null) return this.Problem400(dfoError);
        if (type!.HasNeftLists) { scope = scope! with { Districts = districts }; screens = lists; values = values! with { StateCode = LoginScope.Split(scope.States)[0] }; }
        var dashboards = ValidateDashboards(type!, req);
        if (dashboards.Error is not null) return this.Problem400(dashboards.Error);
        // 2026-11-21 (the product owner: profile edits in the History): the profile before the save, for the change list.
        var before = await StaffUserActions.HistoryProfileAsync(async () => await ProfileAsync(row.UserName, row.Email, row.MobileNo, row.StateCode, type!,
            type!.HasScope ? (await ScopesAsync(ct)).GetValueOrDefault(row.UserId) : null, ct), row.UserId, log);
        await db.ExecuteSqlAsync(
            "UPDATE Users SET UserName = @UserName, Email = @Email, MobileNo = @MobileNo, StateCode = @StateCode WHERE UserId = @UserId AND RoleId = @RoleId;",
            new { row.UserId, values!.UserName, values.Email, values.MobileNo, values.StateCode, row.RoleId }, ct);
        await SaveScopeAsync(row.UserId, type!, scope!, ct);
        if (type!.HasScreens || type.HasNeftLists) await SaveScreensAsync(row.UserId, screens, ct);
        var dashboardsSaved = dashboards.Skip || await SaveDashboardsAsync(row.UserId, row.RoleId, dashboards.Access, dashboards.States, ct);
        log.LogInformation("{Type} login {UserId} updated by {Actor}", type!.Label, row.UserId, UserId);
        if (before is not null && await StaffUserActions.HistoryProfileAsync(() => ProfileAsync(values.UserName, values.Email, values.MobileNo, values.StateCode,
                type, new ScopeRow(row.UserId, scope!.SectorActivity, scope.Levels, scope.States, scope.Districts), ct), row.UserId, log) is { } after)
            await StaffUserActions.RecordChangesAsync(this, db, row.UserId, row.RoleId, UserBlockHistory.Edited, before, after, log, ct);
        // M12: the state (an MSME DFO's lists) is in the sign-in cookie: the user's sessions end and the next sign-in has the new one.
        await SessionStamps.EndSessionsAsync(db, host.System, row.UserId, log, ct);
        return new MessageResponse("Login updated. The user is signed out and the change applies at the next sign-in." + (dashboardsSaved ? "" : DashboardsNotSaved));
    }

    /// <param name="Period">2026-12-10: a block's duration (7d, 15d, 1m, 3m, 6m, 1y, date, lifetime; empty = lifetime).</param>
    /// <param name="Until">2026-12-10: the yyyy-MM-dd of Period "date".</param>
    public sealed record ReasonRequest(string? Reason, string? Period = null, string? Until = null);

    /// <summary>2026-11-16 (the user): a block and an unblock ask for the reason, recorded and mailed to the login.</summary>
    [HttpPost("{userId}/block")]
    public Task<ActionResult<MessageResponse>> Block(string userId, ReasonRequest? req, CancellationToken ct) => SetActiveAsync(userId, false, req?.Reason, ct, req);

    [HttpPost("{userId}/unblock")]
    public Task<ActionResult<MessageResponse>> Unblock(string userId, ReasonRequest? req, CancellationToken ct) => SetActiveAsync(userId, true, req?.Reason, ct);

    /// <summary>A new password, mailed to the login's e-mail address.</summary>
    [HttpPost("{userId}/reset-password")]
    public async Task<ActionResult<MessageResponse>> ResetPassword(string userId, CancellationToken ct)
    {
        if (await FindAsync(userId, ct) is not { } row) return NotFound();
        if (DashboardAdminOffMain(row) is { } offMain) return offMain;
        if (row.Email is not { Length: > 0 } to) return this.Problem400("Please add the e-mail address first.");
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        if (await passwords.IsManagedByMainAsync(row.UserId, ct))
            return this.Problem400("This login's password is managed on the main ZED portal. Please reset it there.");
        var password = SecureRandom.Password();
        await passwords.SetAsync(row.UserId, password, ct);
        await db.ExecuteSqlAsync("UPDATE Users SET Password = @Password WHERE UserId = @UserId AND RoleId = @RoleId;",
            new { Password = passwords.StoredValueFor(password), row.UserId, row.RoleId }, ct);
        log.LogInformation("Password of {UserId} reset by {Actor}", row.UserId, UserId);
        await SessionStamps.EndSessionsAsync(db, host.System, row.UserId, log, ct);
        var label = LabelOf(await TypeIdOfAsync(row, ct));
        var sent = await SendLoginAsync(row.UserId, row.UserName ?? row.UserId, to, label, new StaffWelcomeLogin(password, null), reset: true, ct);
        // 2026-11-21: in the account's history (where it was sent; never the password).
        if (sent)
            await UserBlockHistory.RecordAsync(db, row.UserId, row.RoleId, UserBlockHistory.PasswordLink, UserBlockHistory.NewPassword,
                StaffUserActions.HistoryActor(this, UserId), RoleId, log, ct, AccountChanges.ToJson([new AccountChange("sentTo", New: to)]));
        return sent
            ? new MessageResponse($"A new password has been sent to {to}.")
            : this.Problem400("The password was reset, but the e-mail could not be sent. Please try again.");
    }

    private static IReadOnlyList<StateOption> States =>
        DashboardFilters.States.OrderBy(s => s.Value, StringComparer.Ordinal).Select(s => new StateOption(s.Key, s.Value)).ToList();

    public const string DashboardAdminOnMainMessage =
        "A Dashboard Admin signs in on the main ZED portal and its screens are kept there: please edit, block or reset it in " +
        "User Management on the main portal.";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): a Dashboard Admin's sign-in and screens are main's (StaffAuthController.AdminOnMain), so
    /// an edit, block or password reset on the Consultancy / Surveillance portal changed a row nobody reads while saying it was
    /// done. Refused there with the way to the main portal (the main portal's own row is the one used).
    /// </summary>
    private ObjectResult? DashboardAdminOffMain(AccountRow row) =>
        row.RoleId == (int)UserRole.SuperAdmin && host.System != PortalSystem.Main ? this.Problem400(DashboardAdminOnMainMessage) : null;

    private async Task<AccountRow?> FindAsync(string userId, CancellationToken ct)
    {
        if (!StaffUserRules.IsUserId(userId)) return null;
        var rows = await db.QuerySqlAsync<AccountRow>(
            "SELECT TOP (1) UserId, UserName, RoleId, Email, MobileNo, StateCode, IsActive, CreatedBy, CreatedDate FROM Users " +
            "WHERE UserId = @UserId AND RoleId IN @Roles AND NOT (RoleId = 6 AND ISNULL(StateCode, '') = 'ALL') ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END, Id DESC;",
            new { UserId = userId, Roles = MyRoles }, ct);
        return rows.Count > 0 ? rows[0] : null;
    }

    private async Task<ActionResult<MessageResponse>> SetActiveAsync(string userId, bool active, string? rawReason, CancellationToken ct, ReasonRequest? req = null)
    {
        if (await FindAsync(userId, ct) is not { } row) return NotFound();
        if (DashboardAdminOffMain(row) is { } offMain) return offMain;
        if (StaffUserActions.ReasonError(rawReason, block: !active, out var reason) is { } error) return this.Problem400(error);
        if (StaffUserActions.PeriodError(active ? null : req?.Period, req?.Until, out var period) is { } periodError) return this.Problem400(periodError);
        await db.ExecuteSqlAsync("UPDATE Users SET IsActive = @IsActive WHERE UserId = @UserId AND RoleId = @RoleId;",
            new { IsActive = active, row.UserId, row.RoleId }, ct);
        log.LogInformation("Login {UserId} {Action} by {Actor}", row.UserId, active ? "unblocked" : "blocked", UserId);
        await SessionStamps.EndSessionsAsync(db, host.System, row.UserId, log, ct);
        var label = LabelOf(await TypeIdOfAsync(row, ct));
        await StaffUserActions.RecordAndMailLoginAsync(this, db, host, new StaffUserMail(email, templates, portal, addresses, log), row.UserId, row.RoleId,
            row.UserName, row.Email, label, blocked: !active, reason!, UserId, log, ct, active ? null : period);
        return new MessageResponse(active ? "Login unblocked." : "Login blocked.");
    }

    private sealed record Values(string UserName, string Email, string MobileNo, string? StateCode);

    /// <summary>
    /// 2026-11-21: the login's profile as its History records it: the state, and for the logins with a scope its category, levels,
    /// states and (an MSME DFO's) districts by name. Empty levels / states mean "every one".
    /// </summary>
    private async Task<AccountProfile> ProfileAsync(string? name, string? email, string? mobile, string? stateCode, AccountType type, ScopeRow? scope,
        CancellationToken ct)
    {
        string StateName(string code) => DashboardFilters.States.GetValueOrDefault(code.Trim()) ?? code;
        var p = new AccountProfile().Add("name", name).Add("email", email).Add("mobile", mobile);
        if (type.NeedsState || !string.IsNullOrWhiteSpace(stateCode)) p.Add("state", string.IsNullOrWhiteSpace(stateCode) ? null : StateName(stateCode));
        if (!type.HasScope) return p;
        p.Add("activity", scope?.SectorActivity ?? UserSectorActivity.Both);
        if (type.HasLevels) p.Add("levels", LoginScope.Split(scope?.ScopeLevels).Select(Zed.Core.Data.LevelRegistry.NameOf));
        if (type.HasStateScope || type.HasNeftLists) p.Add("scopeStates", LoginScope.Split(scope?.ScopeStates).Select(StateName));
        if (type.HasNeftLists)
        {
            var codes = LoginScope.Split(scope?.ScopeDistricts);
            var names = codes.Count == 0 ? [] : await DistrictsOfAsync(LoginScope.Split(scope?.ScopeStates), ct);
            p.Add("districts", codes.Select(c => names.FirstOrDefault(n => string.Equals(n.DistrictCode?.Trim(), c.Trim(), StringComparison.OrdinalIgnoreCase))?.DistrictName?.Trim() is { Length: > 0 } dn ? dn : c));
        }
        return p;
    }

    private (AccountType? Type, Values? Values, string? Error) Validate(AccountRequest req, int typeId)
    {
        var type = Mine.FirstOrDefault(t => t.TypeId == typeId);
        if (type is null) return (null, null, "Please select the login type.");
        if (!StaffUserRules.TryName(req.UserName, 100, required: true, out var name)) return (null, null, "Please enter the name (up to 100 characters).");
        if (Zed.Core.Data.LegacyText.Problem(name, "name") is { } unsaved) return (null, null, unsaved);
        var mail = req.Email?.Trim();
        if (!StaffUserRules.IsEmail(mail)) return (null, null, "Please enter a valid e-mail address.");
        var mobile = req.MobileNo?.Trim() ?? "";
        if (!StaffUserRules.MobilePattern().IsMatch(mobile)) return (null, null, "Please enter a valid 10 digit mobile number.");
        string? state = null;
        if (type.NeedsState)
        {
            state = req.StateCode?.Trim();
            if (state is null || !DashboardFilters.States.ContainsKey(state)) return (null, null, "Please select the state of the MSME DFO.");
        }
        return (type, new Values(name!, mail!, mobile, state), null);
    }

    private async Task<bool> SendLoginAsync(string userId, string name, string to, string label, StaffWelcomeLogin login, bool reset, CancellationToken ct)
    {
        // No office copy: the mail carries a password or a set-password link.
        var mail = new StaffUserMail(email, templates, portal, addresses, log);
        return await mail.SendAsync<StaffLoginDetailsEmail>(to,
            (reset ? "New Password" : "Login Details") + " for “MSME Sustainable (ZED) Certification” - " + userId, login.AddTo(new()
            {
                [nameof(StaffLoginDetailsEmail.UserName)] = name,
                [nameof(StaffLoginDetailsEmail.UserId)] = userId,
                [nameof(StaffLoginDetailsEmail.AccountType)] = label,
                [nameof(StaffLoginDetailsEmail.Reset)] = reset,
                [nameof(StaffLoginDetailsEmail.LoginUrl)] = mail.LoginUrl,
            }), ct, copyOffice: false, key: EmailTemplateVariants.LoginDetails(reset, subUser: false));
    }
}
