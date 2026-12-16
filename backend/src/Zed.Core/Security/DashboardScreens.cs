using Zed.Core.Http;

namespace Zed.Core.Security;

/// <summary>A screen the Admin can give a Dashboard Admin, on the portals that have it.</summary>
/// <param name="Key">Stored as "{portal}:{key}" in dbo.Users.ScreenAccess (migration 0058), e.g. "consultancy:reports".</param>
/// <param name="ApiPrefixes">The staff APIs the screen uses (a call outside every granted screen's prefixes is refused).</param>
/// <param name="Routes">The pages (the menu shows them; Angular routes).</param>
public sealed record DashboardScreen(string Key, string Label, string Group, string? Hint, PortalSystem[] Systems, string[] ApiPrefixes, string[] Routes);

/// <summary>
/// One Dashboard Admin (2026-11-07, at the Admin's request): the three dashboard logins (Super Admin, Citizen Feedback, QC)
/// become one login type, "Dashboard Admin" (Users.RoleId 10), and the Admin ticks, per portal, the dashboard tabs and modules
/// it opens (dbo.Users.ScreenAccess, comma-separated "{portal}:{key}"; NULL = every screen, as a Super Admin had). It signs in
/// on the main portal and opens the Consultancy and Surveillance portals' screens from there (the hand-over of
/// Staff/AdminPortals). <see cref="HideNames"/> keeps the old QC login's rule: agency and assessor names are not shown.
/// </summary>
public static class DashboardScreens
{
    public const string HideNames = "hide-names";
    /// <summary>
    /// The Super Admin's changes (2026-11-08): resend an MSME's login details, deactivate an MSME, edit an MSME's profile, update a
    /// failed payment. Not a screen: a permission, ticked per portal (the old Citizen Feedback and QC logins did not have them).
    /// </summary>
    public const string Edits = "edits";

    /// <summary>
    /// 2026-12-09 (the user: "Incentive dashboard is missing"): the Incentives Master Admin's dashboard (applications, verification and
    /// payments of every incentive scheme and Financial Assistance; Incentives/Staff/IncentivesDashboardController), view only, served by
    /// the main portal; on the Dashboard Admin's dashboard it is the "Incentives" choice of the portal switch.
    /// </summary>
    public const string IncentivesDashboard = "incentives-dashboard";

    /// <summary>
    /// 2026-12-03 (approved TAT dashboard): the TAT dashboard of all modules (Assessment, Handholding, Surveillance, Incentives),
    /// served by the main portal only; the Admin can also give it to a Master Admin or an Incentives Master Admin (dbo.Users.DashboardAccess,
    /// migration 0127) and they to their Operation Admins.
    /// </summary>
    public const string TatDashboard = "tat-dashboard";

    /// <summary>
    /// 2026-12-03 (approved MIS module): the MIS dashboard (goals, indicators, targets and achievement), served by the main portal only;
    /// the Admin can also give it to a Master Admin or an Incentives Master Admin (dbo.Users.DashboardAccess) and they to their Operation Admins.
    /// </summary>
    public const string MisDashboard = "mis-dashboard";

    /// <summary>
    /// 2026-12-09 (the user: "Feedback and rating is missing"): the feedback answers (view only: list, summary, Excel) and the ratings
    /// (view only: leaderboard, cards, comments), served by the main portal; the forms, settings, weights and allotment stay the Admin's.
    /// </summary>
    public const string Feedback = "feedback";
    public const string Ratings = "ratings";

    /// <summary>
    /// 2026-12-09 (approved Financial dashboard): fee subsidies, reimbursements, incentives (and, when the Admin switches them on, the
    /// payouts) module by module, served by the main portal; the Admin can also give it to a Master Admin or an Incentives Master Admin
    /// (dbo.Users.DashboardAccess 'main:financial') and they to their Operation Admins (Staff/FinancialDashboard/FinancialDashboardAccess).
    /// </summary>
    public const string Financial = "financial";

    /// <summary>
    /// 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): a Dashboard Admin is given the Financial
    /// dashboard tab by tab ("main:financial-certification", ...). The single "main:financial" stored before the split means every tab
    /// (<see cref="Parse"/> reads it so). Staff/FinancialDashboard/FinancialDashboardTabs.
    /// </summary>
    public const string LegacyFinancial = "main:" + Financial;

    public static readonly IReadOnlyList<(string Key, string Label, string Hint)> FinancialTabs =
    [
        ("financial-certification", "Certification fees and subsidy", "ZED Certification fee subsidy (and agency payouts)"),
        ("financial-handholding", "Handholding fees and subsidy", "Handholding fee subsidy, central and state share"),
        ("financial-surveillance", "Surveillance", "Surveillance fee subsidy (and agency payouts)"),
        ("financial-incentives", "Incentives and schemes", "Financial Assistance, TU and every incentive scheme"),
    ];

    /// <summary>2026-12-03: a permission of the MIS dashboard (Admin → MIS Targets: goals, indicators, owners, targets, entries for owners without a login), not a dashboard screen.</summary>
    public const string MisEdit = "mis-edit";

    private static readonly PortalSystem[] All = [PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance];

    /// <summary>The pages a unit's details open from (registered MSMEs, history).</summary>
    private static readonly string[] UnitDetailApis =
    [
        "/api/staff/msme-profile", "/api/staff/msme-edit-history", "/api/staff/assessment/da", "/api/staff/site-review",
        "/api/staff/app-form-values", "/api/staff/certification-documents", "/api/staff/pledge-certificate",
        // 2026-11-27 (permissions review): the consultancy milestone pages the unit's details open (now checked by the filter).
        "/api/consultancy/milestones",
    ];

    public static readonly IReadOnlyList<DashboardScreen> Screens =
    [
        new("dash-registered", "ZED Dashboard", "Dashboard tabs", "Registered units, charts", All,
            ["/api/staff/dashboard/analytics", "/api/staff/dashboard/counts"], ["/staff/dashboard"]),
        new("dash-certified", "ZED Certification", "Dashboard tabs", "Certified units, status cards", All,
            ["/api/staff/dashboard/analytics", "/api/staff/dashboard/counts"], ["/staff/dashboard"]),
        new(IncentivesDashboard, "Incentives dashboard", "Dashboard tabs", "Applications, verification and payments of every incentive scheme", [PortalSystem.Main],
            ["/api/staff/incentives-dashboard"], ["/staff/incentives/dashboard"]),
        new("registered-msme", "Registered MSMEs", "Modules", null, All,
            ["/api/staff/dashboard/registered-msme", .. UnitDetailApis], ["/staff/registered-msme", "/staff/msme-profile", "/staff/assessment/da-details", "/staff/site-review", "/staff/pledge-certificate"]),
        new("failed-transactions", "Failed Transactions", "Modules", null, All,
            ["/api/staff/dashboard/failed-transactions"], ["/staff/failed-transactions"]),
        // 2026-11-26: Handholding too (served by main's API: FinancialSupportController.Handholding).
        new("financial-support", "Financial Support", "Modules", null, All,
            ["/api/staff/dashboard/financial-support"], ["/staff/financial-support"]),
        new("incentive-submissions", "Incentive Submissions", "Modules", null, [PortalSystem.Main],
            ["/api/staff/schemes/incentives/submissions"], ["/staff/incentives/submissions"]),
        new("reports", "Reports", "Modules", null, All, ["/api/staff/reports"], ["/staff/reports"]),
        new("history", "MSME / Customer History", "Modules", null, All,
            ["/api/staff/history", .. UnitDetailApis], ["/staff/history", "/staff/msme-profile"]),
        // Staff documents (Admin → Documents/Videos), on every portal since 2026-11-08.
        new("documents", "Documents", "Modules", null, All, ["/api/staff/documents"], ["/staff/documents"]),
        // 2026-12-03 (approved TAT dashboard): one page for the four modules, read from the main portal (it reads the other portals' databases).
        new(TatDashboard, "TAT dashboard", "Dashboards", "Open, delayed and on-time cases of every module", [PortalSystem.Main],
            ["/api/staff/tat-dashboard"], ["/staff/tat-dashboard"]),
        // 2026-12-03 (approved MIS module): the scorecard, heat-map and notes, and its printable report.
        new(MisDashboard, "MIS dashboard", "Dashboards", "Goals, targets and achievement by indicator and state", [PortalSystem.Main],
            ["/api/staff/mis-dashboard"], ["/staff/mis-dashboard", "/staff/mis-report"]),
        // 2026-12-09 (approved Financial dashboard): subsidies, reimbursements and incentives module by module (view only); 2026-12-11 one
        // tick per module tab.
        .. FinancialTabs.Select(t => new DashboardScreen(t.Key, t.Label, "Financial dashboard", t.Hint, [PortalSystem.Main],
            ["/api/staff/financial-dashboard"], ["/staff/financial-dashboard"])),
        // 2026-12-09: the feedback answers and the ratings, view only (Feedback/FeedbackViewAccess). 2026-12-11 (the user: "in dashboard
        // admin, give the option ... module wise"): one tick per module (the Certification ones keep the 2026-12-09 keys); the pages
        // show only the ticked modules' tabs.
        .. ModuleTicks(Feedback, "Feedback (view only)", ["/api/staff/feedback/responses"], ["/staff/settings/feedback"]),
        .. ModuleTicks(Ratings, "Ratings (view only)",
            ["/api/staff/ratings/admin/leaderboard", "/api/staff/ratings/admin/comments", "/api/staff/ratings/card"], ["/staff/settings/ratings"]),
        // Admin → MIS Targets (goals, indicators, owners, targets, values for owners without a login).
        new(MisEdit, "Edit targets", "Permissions", "MIS targets, owners and values", [PortalSystem.Main],
            ["/api/staff/mis-targets"], ["/staff/mis-targets"]),
        new(Edits, "Can make changes", "Permissions", "Resend login details, deactivate an MSME, edit a profile, update a failed payment", All, [], []),
        new(HideNames, "Hide agency and assessor names", "Privacy", "As the QC login did", All, [], []),
    ];

    /// <summary>2026-12-11: the module names of the Feedback and Ratings ticks (FeedbackModules), in the pages' order.</summary>
    /// <remarks>A property, not a field: <see cref="Screens"/> (above) is built from it while the fields are set in order.</remarks>
    public static IReadOnlyList<string> FeedbackModules => ["Certification", "Handholding", "Surveillance", "Incentives"];

    /// <summary>A page's tick of one module: "feedback" (Certification), "feedback-handholding", ...</summary>
    public static string ModuleKey(string page, string module) =>
        module == "Certification" ? page : page + "-" + module.ToLowerInvariant();

    private static IEnumerable<DashboardScreen> ModuleTicks(string page, string group, string[] apis, string[] routes) =>
        FeedbackModules.Select(m => new DashboardScreen(ModuleKey(page, m), m, group, null, [PortalSystem.Main], apis, routes));

    /// <summary>Calls every Dashboard Admin may make (sign-in, the hand-over, the dashboard's own tiles; an MIS owner's own targets).</summary>
    // 2026-12-10: the lists' "E-mail ID" search (Staff/Search/UnitEmailSearch; the controller checks the role and the login scope).
    private static readonly string[] Always = ["/api/staff/auth", "/api/staff/admin-portals", "/api/staff/mis-my", "/api/staff/unit-email-search",
        // 2026-12-12: the login's own states and levels, for the filter bars.
        "/api/staff/login-scope",
        // 2026-12-13: the header's bell asks on every page (a Dashboard Admin's is always empty); since the Dashboards panel a
        // Dashboard Admin with every screen is limited too, and the bell answered 403 on each page.
        "/api/staff/attention",
        // 2026-12-16 (Dashboard Admin audit): the menu's "My profile" (the login's own details) answered 403.
        "/api/staff/profile/me"];

    public static string KeyOf(PortalSystem system) => system.ToString().ToLowerInvariant();

    /// <summary>The ticked "{portal}:{key}" entries of a stored value (null = no limit).</summary>
    public static IReadOnlySet<string>? Parse(string? stored)
    {
        if (stored is null) return null;
        var set = stored.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // 2026-12-11: the Financial dashboard's single tick of before the split = every tab (a Dashboard Admin's; the tick itself is kept,
        // as a Master Admin's "main:financial" in dbo.Users.DashboardAccess is its one tick).
        if (set.Contains(LegacyFinancial)) foreach (var t in FinancialTabs) set.Add("main:" + t.Key);
        return set;
    }

    public static bool IsLimited(ZedUser user) => user.RoleId == (int)UserRole.SuperAdmin && user.Screens is not null;

    public static bool Has(ZedUser user, PortalSystem system, string key) =>
        !IsLimited(user) || Parse(user.Screens)!.Contains(KeyOf(system) + ":" + key);

    /// <summary>A permission or privacy setting, not a screen (it opens nothing by itself).</summary>
    public static bool IsSetting(string key) => key is HideNames or Edits or MisEdit;

    /// <summary>A Dashboard Admin's changes (<see cref="Edits"/>): every Dashboard Admin with every screen (NULL), else ticked.</summary>
    public static bool MayEdit(ZedUser user, PortalSystem system) => user.RoleId == (int)UserRole.SuperAdmin && Has(user, system, Edits);

    /// <summary>The old QC login, or a Dashboard Admin the Admin set to hide them.</summary>
    public static bool HidesNames(ZedUser user, PortalSystem system) =>
        user.RoleId == (int)UserRole.QC || (IsLimited(user) && Parse(user.Screens)!.Contains(KeyOf(system) + ":" + HideNames));

    /// <summary>Whether a limited Dashboard Admin may call a staff API on this portal.</summary>
    public static bool Allows(ZedUser user, PortalSystem system, string path)
    {
        if (!IsLimited(user)) return true;
        if (Always.Any(p => Under(path, p))) return true;
        var granted = Parse(user.Screens)!;
        var portal = KeyOf(system) + ":";
        var mine = Screens.Where(s => s.Systems.Contains(system) && granted.Contains(portal + s.Key)).ToList();
        // 2026-11-26: Handholding's Financial Support is served by main's API, for the Consultancy tick.
        if (system == PortalSystem.Main && Under(path, "/api/staff/dashboard/financial-support/handholding"))
            return granted.Contains(KeyOf(PortalSystem.Consultancy) + ":financial-support");
        // The dashboard's own summary (GET api/staff/dashboard) with any of its tabs.
        if (string.Equals(path.TrimEnd('/'), "/api/staff/dashboard", StringComparison.OrdinalIgnoreCase))
            return mine.Any(s => s.Key.StartsWith("dash-", StringComparison.Ordinal));
        return mine.Any(s => s.ApiPrefixes.Any(p => Under(path, p)));
    }

    /// <summary>The pages of a limited Dashboard Admin on any portal (the main portal's menu; null = every page).</summary>
    public static IReadOnlyList<string>? Routes(ZedUser user)
    {
        if (!IsLimited(user)) return null;
        var granted = Parse(user.Screens)!;
        return Screens.Where(s => granted.Any(g => g.EndsWith(":" + s.Key, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(s => s.Routes).Distinct().ToList();
    }

    /// <summary>Whether a limited Dashboard Admin has anything on a portal (it is handed over there only then).</summary>
    public static bool HasAny(ZedUser user, PortalSystem system) =>
        !IsLimited(user) || Parse(user.Screens)!.Any(g => g.StartsWith(KeyOf(system) + ":", StringComparison.OrdinalIgnoreCase) && !IsSetting(g[(g.IndexOf(':') + 1)..]));

    private static bool Under(string path, string prefix) =>
        path.Equals(prefix, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
}
