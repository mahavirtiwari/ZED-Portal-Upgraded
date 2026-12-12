using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using T = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// 2026-12-09 (approved Financial dashboard): who may open it and what it shows them (read only for everyone). 2026-12-11 (approved
/// design; the user: "Split the dashboard as per the roles and modules"): each login sees only its module tabs (<see cref="FinancialDashboardTabs"/>).
/// <list type="bullet">
/// <item>The Admin (main portal): every tab, all India.</item>
/// <item>A Dashboard Admin (RoleId 10, main portal): the tabs ticked in User Management (dbo.Users.ScreenAccess 'main:financial-{tab}';
/// NULL = every screen; the single 'main:financial' of before the split = every tab); its dashboard states within its login scope, as
/// the TAT dashboard; "Hide agency and assessor names" hides the payouts' agencies.</item>
/// <item>A Ministry login and an MSME DFO (main portal): the tabs the Admin ticked for its type (2026-12-12, User Management → Dashboards,
/// Users/DashboardTypeAccess; before, per login), their own states only.</item>
/// <item>2026-12-12: an assessment agency or a consultant organisation the Admin ticked: its own payouts on its module's tab.</item>
/// <item>A Master Admin (RoleId 7): when the Admin ticked "Financial dashboard" for it (dbo.Users.DashboardAccess 'main:financial'), the tab
/// of its module only: on main the certification Master Admin Certification, the Incentives Master Admin Incentives and schemes; the
/// Consultancy portal's Master Admin Handholding, the Surveillance portal's Surveillance (on their own portals). The sign-in then carries
/// <see cref="SubRole"/>; its Operation Admins when it ticked the screen for them.</item>
/// </list>
/// Everyone else, and a login with no tab: 403.
/// </summary>
public static class FinancialDashboardAccess
{
    public const string SubRole = "FinancialDashboard";
    public const string Route = "/staff/financial-dashboard";
    public const string SettingsRoute = "/staff/settings/financial-dashboard";
    public const string Api = "/api/staff/financial-dashboard";

    /// <summary>"main:financial" in dbo.Users.DashboardAccess (a Master Admin's one tick: the tab of its module).</summary>
    public static readonly string Stored = DashboardScreens.LegacyFinancial;

    public static bool HasTick(string? dashboardAccess) => DashboardScreens.Parse(dashboardAccess)?.Contains(Stored) ?? false;

    /// <summary>The Ministry and MSME DFO logins, whose tabs the Admin ticks (dbo.Users.DashboardAccess).</summary>
    public static bool HasTabTicks(int roleId) => roleId is (int)UserRole.Ministry or (int)UserRole.StateCoordinator;

    private static bool HasSubRole(ZedUser user) =>
        (user.SubRoles ?? []).Contains(SubRole, StringComparer.OrdinalIgnoreCase)
        && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(Route, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The module tabs the login may see on this portal, in their fixed order (empty = refused). <paramref name="storedTicks"/>: a Ministry
    /// login's or an MSME DFO's dbo.Users.DashboardAccess (<see cref="StoredTicksAsync"/>).
    /// </summary>
    public static IReadOnlyList<string> Tabs(ZedUser user, PortalSystem system, string? storedTicks = null) => user.RoleId switch
    {
        (int)UserRole.Admin => system == PortalSystem.Main ? T.All : [],
        (int)UserRole.SuperAdmin => system == PortalSystem.Main ? T.FromStored(user.Screens) : [],
        (int)UserRole.Ministry or (int)UserRole.StateCoordinator => system == PortalSystem.Main && HasSubRole(user) ? T.FromStored(storedTicks) : [],
        // 2026-12-12 (approved Dashboards panel): an assessment agency (Certification; on the Surveillance portal, Surveillance) or a
        // consultant organisation (Handholding), its own payouts only (FinancialDashboardController.ScopeAsync).
        (int)UserRole.Agency when HasSubRole(user) && !user.IsSubUser => system switch
        {
            PortalSystem.Main => [T.Certification],
            PortalSystem.Consultancy => [T.Handholding],
            PortalSystem.Surveillance => [T.Surveillance],
            _ => [],
        },
        (int)UserRole.MasterAdmin when HasSubRole(user) => system switch
        {
            PortalSystem.Main => IncentivesAdmins.Is(user) ? [T.Incentives] : [T.Certification],
            PortalSystem.Consultancy => [T.Handholding],
            PortalSystem.Surveillance => [T.Surveillance],
            _ => [],
        },
        _ => [],
    };

    public static bool HidesNames(ZedUser user) => DashboardScreens.HidesNames(user, PortalSystem.Main);

    /// <summary>The pages of a Master Admin's sub-roles (an Incentives Master Admin's page list).</summary>
    public static IEnumerable<string> Routes(IReadOnlyCollection<string> subRoles)
    {
        if (subRoles.Contains(SubRole, StringComparer.OrdinalIgnoreCase)) yield return Route;
    }
}
