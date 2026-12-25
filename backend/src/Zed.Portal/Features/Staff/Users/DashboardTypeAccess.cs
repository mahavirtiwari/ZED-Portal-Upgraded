using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Feedback;
using RC = Zed.Portal.Features.Ratings.RatingCatalog;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-12 (approved design docs/design/dashboard-access-2026-12-12.html; the user: "This is okay ... go ahead"): Admin → User
/// Management → "Dashboards" decides, per user type of a portal, who opens the TAT, Financial, MIS and Incentives dashboards and what
/// they see. One value per portal (V4Settings <see cref="Setting"/>, comma-separated "Type:dashboard[=option+option]"); a login gets
/// its type's dashboards at its next sign-in (<see cref="SubRolesAsync"/>; a Dashboard Admin's ticks are merged into its screens,
/// <see cref="ScreensOf"/>). The dashboard ticks left the login forms; the forms keep the states, the feedback / ratings ticks and
/// "Hide agency and assessor names".
/// <list type="bullet">
/// <item>The admin logins (Master Admin, Incentives Master Admin, Ministry, MSME DFO, Dashboard Admin) see their states, as before.
/// Ministry, MSME DFO and Dashboard Admin sign in on ZED Certification, so only its panel lists them (every module there).</item>
/// <item>Agencies and organisations: TAT of their whole team's cases or only the cases they hold (<see cref="Team"/> / <see cref="Own"/>),
/// and their payouts on the Financial dashboard; assessors, consultants and verification officers TAT of their own cases. No MIS.</item>
/// </list>
/// Until the Admin first saves a portal's panel, it starts with a type ticked where any active login of the type had the dashboard on
/// its form (the user's choice: nobody loses a dashboard on the day of the change; <see cref="StartAsync"/>), and that start is kept.
/// </summary>
public static class DashboardTypeAccess
{
    public const string Setting = "Dashboards.TypeAccess";

    /// <summary>Stored when the Admin unticked everything (a missing value means "never set": the start is worked out).</summary>
    public const string Nothing = "-";

    // ---- the dashboards (columns) ----
    public const string Tat = "tat";
    public const string Financial = "financial";
    public const string Mis = "mis";
    public const string Incentives = "incentives";

    /// <summary>
    /// 2026-12-25 (the user: the tick "Show all" must not be there by itself, the Admin gives it): the type may tick "Show all" on its
    /// dashboards. A Master Admin: every agency inside its limits, not only the ones it created; an agency: the unit's and the ZED team's
    /// time on its own cases too (<see cref="DashboardReach"/>). Off until ticked.
    /// </summary>
    public const string All = "all";

    public static readonly IReadOnlyList<string> Dashboards = [Tat, Financial, Mis, Incentives, All];

    // ---- the options ----
    public const string Team = "team";
    public const string Own = "own";
    public const string View = "view";
    public const string Edit = "edit";

    // ---- the admin login types (the people types are RatingCatalog's) ----
    public const string MasterAdmin = "MasterAdmin";
    public const string IncentivesMasterAdmin = "IncentivesMasterAdmin";
    public const string Ministry = "Ministry";
    public const string Dfo = "Dfo";
    public const string DashboardAdmin = "DashboardAdmin";

    /// <summary>The incentives dashboard of a Ministry login or an MSME DFO (the Incentives Master Admin and the incentive agencies always have it).</summary>
    public const string IncentivesSubRole = "IncentivesDashboard";

    // ---- the cells ----
    /// <summary>A tick, the "what" fixed (shown as text).</summary>
    public const string KindTick = "tick";
    /// <summary>A tick and one of the options.</summary>
    public const string KindChoice = "choice";
    /// <summary>A tick per option (the Financial dashboard's tabs); none = off.</summary>
    public const string KindMulti = "multi";
    /// <summary>Always on (its home page), not changed here.</summary>
    public const string KindAlways = "always";
    /// <summary>Not for this type.</summary>
    public const string KindNone = "none";

    /// <param name="What">For a tick: what the login sees ("states", "all-india", "own-state", "certification", "payouts", "own", ...).</param>
    public sealed record Cell(string Dashboard, string Kind, IReadOnlyList<string> Options, string? What = null, string? Default = null);

    /// <param name="Group">"admin" (the admin logins) or "people" (the agencies and their people).</param>
    /// <param name="Module">The module the type works in ("all" for the logins of every module).</param>
    public sealed record Row(string Type, string Group, string Module, IReadOnlyList<Cell> Cells)
    {
        public Cell CellOf(string dashboard) => Cells.First(c => c.Dashboard == dashboard);
    }

    private static readonly IReadOnlyList<string> FinTabs = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs.All;

    private static Cell T(string d, string what) => new(d, KindTick, [], what);
    private static Cell C(string d, IReadOnlyList<string> options, string def) => new(d, KindChoice, options, null, def);
    private static Cell M(string d, IReadOnlyList<string> options) => new(d, KindMulti, options);
    private static Cell A(string d) => new(d, KindAlways, []);
    private static Cell N(string d) => new(d, KindNone, []);

    /// <summary>The rows of a portal's panel, in its order (the Incentives column on ZED Certification only).</summary>
    public static IReadOnlyList<Row> RowsOf(PortalSystem system)
    {
        if (system == PortalSystem.Main)
            return
            [
                new(MasterAdmin, "admin", "Certification", [T(Tat, "states"), T(Financial, "certification"), C(Mis, [View, Edit], View), N(Incentives), T(All, "all-agencies")]),
                new(IncentivesMasterAdmin, "admin", "Incentives", [T(Tat, "states"), T(Financial, "incentives"), C(Mis, [View, Edit], View), A(Incentives), T(All, "all-agencies")]),
                new(Ministry, "admin", "all", [T(Tat, "all-india"), M(Financial, FinTabs), T(Mis, View), T(Incentives, "all-india"), N(All)]),
                new(Dfo, "admin", "all", [T(Tat, "own-state"), M(Financial, FinTabs), T(Mis, View), T(Incentives, "own-state"), N(All)]),
                new(DashboardAdmin, "admin", "all", [T(Tat, "states"), M(Financial, FinTabs), C(Mis, [View, Edit], View), T(Incentives, "states"), N(All)]),
                new(RC.AssessmentAgency, "people", "Certification", [C(Tat, [Team, Own], Team), T(Financial, "payouts"), N(Mis), N(Incentives), T(All, "all-steps")]),
                new(RC.Assessor, "people", "Certification", [T(Tat, Own), N(Financial), N(Mis), N(Incentives), N(All)]),
                new(RC.IncentiveAgency, "people", "Incentives", [C(Tat, [Team, Own], Team), N(Financial), N(Mis), A(Incentives), T(All, "all-steps")]),
                new(RC.VerificationOfficer, "people", "Incentives", [T(Tat, Own), N(Financial), N(Mis), N(Incentives), N(All)]),
            ];
        var module = system == PortalSystem.Consultancy ? "Handholding" : "Surveillance";
        var agency = system == PortalSystem.Consultancy ? RC.ConsultantOrganisation : RC.AssessmentAgency;
        var person = system == PortalSystem.Consultancy ? RC.Consultant : RC.Assessor;
        return
        [
            new(MasterAdmin, "admin", module, [T(Tat, "states"), T(Financial, module.ToLowerInvariant()), T(Mis, View), T(All, "all-agencies")]),
            new(agency, "people", module, [C(Tat, [Team, Own], Team), T(Financial, "payouts"), N(Mis), T(All, "all-steps")]),
            new(person, "people", module, [T(Tat, Own), N(Financial), N(Mis), N(All)]),
        ];
    }

    /// <summary>The logins (RoleId) of a panel type: whose sessions end when it loses a dashboard.</summary>
    public static IReadOnlyList<int> RolesOf(string type) => type switch
    {
        MasterAdmin or IncentivesMasterAdmin => [(int)UserRole.MasterAdmin],
        DashboardAdmin => [(int)UserRole.SuperAdmin],
        Ministry => [(int)UserRole.Ministry],
        Dfo => [(int)UserRole.StateCoordinator],
        RC.AssessmentAgency or RC.IncentiveAgency or RC.ConsultantOrganisation => [(int)UserRole.Agency],
        RC.Assessor or RC.VerificationOfficer or RC.Consultant => [(int)UserRole.DesktopAssessor],
        _ => [],
    };

    /// <summary>
    /// 2026-12-18 (settings review: an untick reached a signed-in login only after it signed out): the logins (RoleId) of the types
    /// that lost a dashboard or one of its options between <paramref name="before"/> and <paramref name="after"/>.
    /// </summary>
    public static IReadOnlyList<int> RolesLosing(PortalSystem system, Ticks before, Ticks after) =>
        RowsOf(system).Where(r => r.Cells.Any(c => before.Has(r.Type, c.Dashboard)
                && (!after.Has(r.Type, c.Dashboard) || before.Options(r.Type, c.Dashboard).Except(after.Options(r.Type, c.Dashboard), StringComparer.OrdinalIgnoreCase).Any())))
            .SelectMany(r => RolesOf(r.Type)).Distinct().ToList();

    public static IReadOnlyList<string> DashboardsOf(PortalSystem system) => system == PortalSystem.Main ? Dashboards : [Tat, Financial, Mis, All];

    // ---- the stored value ----

    /// <summary>The ticks of a portal: type → dashboard → its options (empty for a plain tick).</summary>
    public sealed class Ticks
    {
        private readonly Dictionary<string, Dictionary<string, IReadOnlyList<string>>> map = new(StringComparer.OrdinalIgnoreCase);

        public bool Has(string? type, string dashboard) => type is not null && map.TryGetValue(type, out var d) && d.ContainsKey(dashboard);

        public IReadOnlyList<string> Options(string? type, string dashboard) =>
            type is not null && map.TryGetValue(type, out var d) && d.TryGetValue(dashboard, out var o) ? o : [];

        public void Set(string type, string dashboard, IReadOnlyList<string> options)
        {
            if (!map.TryGetValue(type, out var d)) map[type] = d = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            d[dashboard] = options;
        }

        public string Store()
        {
            var parts = map.SelectMany(t => t.Value.Select(d => t.Key + ":" + d.Key + (d.Value.Count > 0 ? "=" + string.Join('+', d.Value) : ""))).ToList();
            return parts.Count == 0 ? Nothing : string.Join(',', parts);
        }

        public static Ticks Parse(string? stored)
        {
            var t = new Ticks();
            foreach (var part in (stored ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = part.IndexOf(':');
                if (colon <= 0) continue;
                var type = part[..colon];
                var rest = part[(colon + 1)..];
                var eq = rest.IndexOf('=');
                var dash = (eq < 0 ? rest : rest[..eq]).Trim().ToLowerInvariant();
                var opts = eq < 0 ? [] : rest[(eq + 1)..].Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(o => o.ToLowerInvariant()).ToList();
                if (dash.Length > 0) t.Set(type, dash, opts);
            }
            return t;
        }
    }

    /// <summary>A type's option of a choice cell (its default when stored without one).</summary>
    public static string? OptionOf(Ticks ticks, PortalSystem system, string? type, string dashboard)
    {
        if (!ticks.Has(type, dashboard)) return null;
        var cell = RowsOf(system).FirstOrDefault(r => r.Type == type)?.Cells.FirstOrDefault(c => c.Dashboard == dashboard);
        var chosen = ticks.Options(type, dashboard).FirstOrDefault();
        return cell?.Kind == KindChoice ? (chosen is not null && cell.Options.Contains(chosen) ? chosen : cell.Default) : chosen ?? cell?.What;
    }

    /// <summary>
    /// The portal's ticks, read live (copied into the sign-in cookie; 2026-12-18: a removed tick ends the sessions of the login types
    /// that lost it, <see cref="RolesLosing"/>, so it applies at once; an added one at the next sign-in). Never set: the start
    /// (<see cref="StartAsync"/>), stored so it stays as it was on the day of the change. Never fails (no ticks on a database error).
    /// 2026-12-13 (code review): the start is stored only when the row itself is read and is not there. The settings' cached read
    /// gives nothing when dbo.V4Settings could not be read, and that must not put the start over the Admin's saved ticks; nor is a
    /// start stored when the logins' ticks could not be read (it would leave every type without its dashboards for good).
    /// </summary>
    public static async Task<Ticks> ReadAsync(IServiceProvider services, PortalSystem system, ILogger log, CancellationToken ct)
    {
        var settings = services.GetRequiredService<IPortalSettings>();
        if (await settings.GetAsync(Setting, ct) is { } stored) return Ticks.Parse(stored);
        var db = services.GetRequiredService<ISqlExecutor>();
        try
        {
            var row = await db.QuerySqlAsync<string?>(RowSql, new { Key = Setting }, ct);
            if (row.Count > 0) return Ticks.Parse(row[0]);
            var start = await StartAsync(db, system, ct);
            await settings.SetAsync(Setting, start.Store(), "system", ct);
            log.LogInformation("Dashboards panel of {System} started from the logins' own ticks: {Value}", system, start.Store());
            return start;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Dashboards panel of {System} not read; no dashboards for the types on this request", system);
            return new Ticks();
        }
    }

    /// <summary>The panel's own row, read past the settings' cache (an empty result = never set).</summary>
    internal const string RowSql = "SELECT SettingValue FROM dbo.V4Settings WHERE SettingKey = @Key;";

    internal const string StartSql =
        "SELECT RoleId, ScreenAccess, DashboardAccess FROM dbo.Users WHERE RoleId IN (6, 7, 8, 10) AND IsActive = 1;";

    public sealed class StartRow
    {
        public int RoleId { get; init; }
        public string? ScreenAccess { get; init; }
        public string? DashboardAccess { get; init; }
    }

    /// <summary>
    /// The start of a portal's panel: each admin login type ticked where any of its active logins had the dashboard on its form
    /// (dbo.Users.DashboardAccess; a Dashboard Admin's dbo.Users.ScreenAccess, NULL = every screen; a Ministry login's or a DFO's
    /// Financial tabs never set = every tab). Agencies and their people had no dashboards: they start off.
    /// </summary>
    public static async Task<Ticks> StartAsync(ISqlExecutor db, PortalSystem system, CancellationToken ct) =>
        Start(await db.QuerySqlAsync<StartRow>(StartSql, null, ct), system);   // a database error goes to ReadAsync: nothing stored

    public static Ticks Start(IEnumerable<StartRow> rows, PortalSystem system)
    {
        var t = new Ticks();
        var tabs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var edits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Tick(string type, string dash) { if (!t.Has(type, dash)) t.Set(type, dash, []); }
        void Tab(string type, IEnumerable<string> list) { if (!tabs.TryGetValue(type, out var s)) tabs[type] = s = []; s.UnionWith(list); }
        var main = system == PortalSystem.Main;
        foreach (var r in rows)
        {
            var access = DashboardScreens.Parse(r.DashboardAccess) ?? new HashSet<string>();
            bool Had(string key) => access.Contains("main:" + key);
            switch (r.RoleId)
            {
                case (int)UserRole.MasterAdmin:
                {
                    var type = main && IncentivesAdmins.IsStored(r.ScreenAccess) ? IncentivesMasterAdmin : MasterAdmin;
                    if (Had(DashboardScreens.TatDashboard)) Tick(type, Tat);
                    if (Had(DashboardScreens.Financial)) Tick(type, Financial);
                    if (Had(DashboardScreens.MisDashboard) || (main && Had(DashboardScreens.MisEdit))) Tick(type, Mis);
                    if (main && Had(DashboardScreens.MisEdit)) edits.Add(type);
                    break;
                }
                case (int)UserRole.Ministry or (int)UserRole.StateCoordinator when main:
                    Tab(r.RoleId == (int)UserRole.Ministry ? Ministry : Dfo, Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs.FromStored(r.DashboardAccess));
                    break;
                case (int)UserRole.SuperAdmin when main:
                {
                    var screens = DashboardScreens.Parse(r.ScreenAccess);
                    bool Has(string key) => screens is null || screens.Contains("main:" + key);
                    if (Has(DashboardScreens.TatDashboard)) Tick(DashboardAdmin, Tat);
                    if (Has(DashboardScreens.MisDashboard) || Has(DashboardScreens.MisEdit)) Tick(DashboardAdmin, Mis);
                    if (Has(DashboardScreens.MisEdit)) edits.Add(DashboardAdmin);
                    if (Has(DashboardScreens.IncentivesDashboard)) Tick(DashboardAdmin, Incentives);
                    Tab(DashboardAdmin, DashboardScreens.FinancialTabs.Where(f => Has(f.Key)).Select(f => f.Key["financial-".Length..]));
                    break;
                }
            }
        }
        foreach (var e in edits) if (t.Has(e, Mis)) t.Set(e, Mis, [Edit]);
        foreach (var (type, set) in tabs)
            if (set.Count > 0) t.Set(type, Financial, FinTabs.Where(set.Contains).ToList());
        return t;
    }

    // ---- who is which type ----

    /// <summary>The panel's type of a login on this portal (null: not in the panel; an agency's or assessor's sub-users neither).</summary>
    public static string? TypeOf(int roleId, IReadOnlyCollection<string> subRoles, PortalSystem system, bool subUser = false, string? stateCode = null) => roleId switch
    {
        (int)UserRole.MasterAdmin => system == PortalSystem.Main && subRoles.Contains(IncentivesAdmins.SubRole, StringComparer.OrdinalIgnoreCase)
            ? IncentivesMasterAdmin : MasterAdmin,
        (int)UserRole.Ministry when system == PortalSystem.Main => Ministry,
        // 2026-12-13 (Admin audit follow-up; the user: "No dashboards"): a NEFT Admin (role 6, state ALL) is not an MSME DFO; it had the
        // DFO's TAT, Financial and MIS dashboards for all India (its state is no state scope).
        (int)UserRole.StateCoordinator when system == PortalSystem.Main && !IsNeftAdmin(stateCode) => Dfo,
        (int)UserRole.SuperAdmin when system == PortalSystem.Main => DashboardAdmin,
        (int)UserRole.Agency or (int)UserRole.DesktopAssessor when !subUser => FeedbackViewAccess.PeopleTypeOf(roleId, subRoles, system),
        _ => null,
    };

    public static string? TypeOf(ZedUser user, PortalSystem system) => TypeOf(user.RoleId, user.SubRoles ?? [], system, user.IsSubUser, user.StateCode);

    /// <summary>A NEFT Admin's state (role 6 logins with state ALL are the NEFT Admins, managed by the Master Admin).</summary>
    public static bool IsNeftAdmin(string? stateCode) => string.Equals(stateCode?.Trim(), "ALL", StringComparison.OrdinalIgnoreCase);

    public static bool IsOrganisation(string? type) => type is not null && FeedbackViewAccess.IsOrganisation(type);

    // ---- the sign-in ----

    /// <summary>
    /// The sign-in's dashboard sub-roles of a login (an Operation Admin: its owner's, which it passes on by its screens): TAT, Financial,
    /// MIS (and its targets on ZED Certification), and a Ministry login's or a DFO's Incentives dashboard. A Dashboard Admin gets its
    /// dashboards in its screens instead (<see cref="ScreensOf"/>).
    /// </summary>
    public static IReadOnlyList<string> SubRoles(Ticks ticks, string? type, PortalSystem system)
    {
        if (type is null || type == DashboardAdmin) return [];
        var roles = new List<string>();
        if (ticks.Has(type, Tat) && CellOf(system, type, Tat) is { Kind: not KindNone }) roles.Add(TatDashboard.TatDashboardAccess.SubRole);
        if (ticks.Has(type, Financial) && CellOf(system, type, Financial) is { Kind: not KindNone }
            && (CellOf(system, type, Financial)!.Kind != KindMulti || ticks.Options(type, Financial).Count > 0))
            roles.Add(FinancialDashboard.FinancialDashboardAccess.SubRole);
        if (ticks.Has(type, Mis) && CellOf(system, type, Mis) is { Kind: not KindNone })
        {
            roles.Add(Zed.Portal.Features.Staff.Mis.MisAccess.ViewSubRole);
            if (system == PortalSystem.Main && OptionOf(ticks, system, type, Mis) == Edit) roles.Add(Zed.Portal.Features.Staff.Mis.MisAccess.EditSubRole);
        }
        if (ticks.Has(type, Incentives) && CellOf(system, type, Incentives) is { Kind: KindTick }) roles.Add(IncentivesSubRole);
        return roles;
    }

    private static Cell? CellOf(PortalSystem system, string type, string dashboard) =>
        RowsOf(system).FirstOrDefault(r => r.Type == type)?.Cells.FirstOrDefault(c => c.Dashboard == dashboard);

    public static async Task<IReadOnlyList<string>> SubRolesAsync(IServiceProvider services, PortalSystem system, int roleId, IReadOnlyCollection<string> subRoles,
        bool subUser, ILogger log, CancellationToken ct, string? stateCode = null)
    {
        var type = TypeOf(roleId, subRoles, system, subUser, stateCode);
        if (type is null || type == DashboardAdmin) return [];
        return SubRoles(await ReadAsync(services, system, log, ct), type, system);
    }

    /// <summary>The screens the panel decides for a Dashboard Admin (they are not ticked on its form any more).</summary>
    public static readonly IReadOnlyList<string> PanelScreens =
        [DashboardScreens.TatDashboard, DashboardScreens.MisDashboard, DashboardScreens.MisEdit, DashboardScreens.IncentivesDashboard, DashboardScreens.Financial,
         .. DashboardScreens.FinancialTabs.Select(f => f.Key)];

    public static bool IsPanelScreen(string stored) =>
        stored.StartsWith("main:", StringComparison.OrdinalIgnoreCase) && PanelScreens.Contains(stored[5..], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A Dashboard Admin's screens at sign-in: its form's screens (NULL = every screen of every portal, "Hide names" apart) without the
    /// panel's, with the panel's ticks of the Dashboard Admin type.
    /// </summary>
    public static string ScreensOf(string? screenAccess, Ticks ticks)
    {
        var list = screenAccess is null
            ? DashboardScreens.Screens.Where(s => s.Key != DashboardScreens.HideNames)
                .SelectMany(s => s.Systems.Select(p => DashboardScreens.KeyOf(p) + ":" + s.Key)).ToList()
            : screenAccess.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        list.RemoveAll(IsPanelScreen);
        if (ticks.Has(DashboardAdmin, Tat)) list.Add("main:" + DashboardScreens.TatDashboard);
        if (ticks.Has(DashboardAdmin, Mis))
        {
            list.Add("main:" + DashboardScreens.MisDashboard);
            if (OptionOf(ticks, PortalSystem.Main, DashboardAdmin, Mis) == Edit) list.Add("main:" + DashboardScreens.MisEdit);
        }
        if (ticks.Has(DashboardAdmin, Incentives)) list.Add("main:" + DashboardScreens.IncentivesDashboard);
        if (ticks.Has(DashboardAdmin, Financial))
            list.AddRange(ticks.Options(DashboardAdmin, Financial).Where(FinTabs.Contains).Select(tab => "main:financial-" + tab));
        return string.Join(',', list.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>A Ministry login's or a DFO's Financial dashboard tabs (stored as the old per-login ticks were, for FinancialDashboardAccess).</summary>
    public static string FinancialTicksOf(Ticks ticks, string? type) => ticks.Has(type, Financial)
        ? Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs.ToStored(ticks.Options(type, Financial))
        : Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs.StoredNone;
}
