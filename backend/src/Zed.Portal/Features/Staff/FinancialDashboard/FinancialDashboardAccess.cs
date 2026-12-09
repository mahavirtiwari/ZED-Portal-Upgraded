using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// 2026-12-09 (approved Financial dashboard): who may open it and what it shows them (main portal only; read only for everyone).
/// <list type="bullet">
/// <item>The Admin: always, all India, every module switched on.</item>
/// <item>A Dashboard Admin (RoleId 10): with the "Financial dashboard" tick of User Management (dbo.Users.ScreenAccess 'main:financial';
/// NULL = every screen); its dashboard states within its login scope, as the TAT dashboard; "Hide agency and assessor names" hides the
/// payouts' agencies.</item>
/// <item>A Master Admin (RoleId 7): when the Admin ticked "Financial dashboard" for it (dbo.Users.DashboardAccess 'main:financial'); the
/// sign-in then carries <see cref="SubRole"/>. Its Operation Admins when it ticked the screen for them. An Incentives Master Admin (and
/// its Operation Admins) the same way, but only the reimbursement and incentive modules (Financial Assistance, TU, the schemes).</item>
/// <item>A Ministry login and an MSME DFO: always, their own states only (the login scope: a state-bound Ministry login's state, the
/// MSME DFO's states).</item>
/// </list>
/// Everyone else: 403.
/// </summary>
public static class FinancialDashboardAccess
{
    public const string SubRole = "FinancialDashboard";
    public const string Route = "/staff/financial-dashboard";
    public const string SettingsRoute = "/staff/settings/financial-dashboard";
    public const string Api = "/api/staff/financial-dashboard";

    /// <summary>"main:financial" in dbo.Users.ScreenAccess (Dashboard Admin) and dbo.Users.DashboardAccess (Master Admins).</summary>
    public static readonly string Stored = DashboardScreens.KeyOf(PortalSystem.Main) + ":" + DashboardScreens.Financial;

    public static bool HasTick(string? dashboardAccess) => DashboardScreens.Parse(dashboardAccess)?.Contains(Stored) ?? false;

    /// <summary>The sign-in's sub-role of a Master Admin the Admin gave the dashboard (main portal).</summary>
    public static async Task<IReadOnlyList<string>> SubRolesAsync(ISqlExecutor db, PortalSystem system, string userId, int roleId, ILogger log, CancellationToken ct)
    {
        if (system != PortalSystem.Main || roleId != (int)UserRole.MasterAdmin || string.IsNullOrWhiteSpace(userId)) return [];
        return HasTick((await TatDashboardAccess.ReadAsync(db, userId, roleId, log, ct))?.DashboardAccess) ? [SubRole] : [];
    }

    public static bool CanView(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.Financial),
        (int)UserRole.MasterAdmin => (user.SubRoles ?? []).Contains(SubRole, StringComparer.OrdinalIgnoreCase)
            && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(Route, StringComparer.OrdinalIgnoreCase)),
        (int)UserRole.Ministry or (int)UserRole.StateCoordinator => true,
        _ => false,
    };

    /// <summary>The kinds of module the login sees: the Incentives Master Admin only the reimbursements and incentives.</summary>
    public static IReadOnlyList<string> Kinds(ZedUser user) =>
        IncentivesAdmins.Is(user)
            ? [FinancialDashboardSettings.Reimbursement, FinancialDashboardSettings.Incentive]
            : FinancialDashboardSettings.Kinds;

    public static bool HidesNames(ZedUser user) => DashboardScreens.HidesNames(user, PortalSystem.Main);

    /// <summary>The pages of a Master Admin's sub-roles (an Incentives Master Admin's page list).</summary>
    public static IEnumerable<string> Routes(IReadOnlyCollection<string> subRoles)
    {
        if (subRoles.Contains(SubRole, StringComparer.OrdinalIgnoreCase)) yield return Route;
    }
}
