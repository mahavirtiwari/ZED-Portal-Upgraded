using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): who may open the MIS dashboard, edit its targets and enter an owner's own values, as the TAT
/// dashboard's viewers (<see cref="TatDashboardAccess"/>):
/// <list type="bullet">
/// <item>The Admin: always (dashboard and targets), all India.</item>
/// <item>A Dashboard Admin (RoleId 10): with the "MIS dashboard" / "Edit targets" ticks of User Management (dbo.Users.ScreenAccess
/// 'main:mis-dashboard' / 'main:mis-edit'; NULL = every screen).</item>
/// <item>A Master Admin or an Incentives Master Admin (RoleId 7): when the Admin ticked them (dbo.Users.DashboardAccess); the sign-in
/// then carries the pseudo sub-roles <see cref="ViewSubRole"/> / <see cref="EditSubRole"/>.</item>
/// <item>An Operation Admin: when its owner has it and ticked the "MIS dashboard" / "MIS targets" screen for it.</item>
/// <item>An owner of indicators with a portal login (dbo.MisOwners.UserId): "My Targets", for the roles in <see cref="OwnerRoles"/> (sub-role
/// <see cref="OwnerSubRole"/>, given at sign-in; not to Operation Admins, agencies or their people).</item>
/// </list>
/// The data scope is the TAT dashboard's: the owner login's DashboardStates within its login scope.
/// </summary>
public static class MisAccess
{
    public const string ViewSubRole = "MisDashboard";
    public const string EditSubRole = "MisEdit";
    public const string OwnerSubRole = "MisOwner";

    public const string DashboardRoute = "/staff/mis-dashboard";
    public const string ReportRoute = "/staff/mis-report";
    public const string TargetsRoute = "/staff/mis-targets";
    public const string MyRoute = "/staff/mis-my-targets";

    public const string DashboardApi = "/api/staff/mis-dashboard";
    public const string TargetsApi = "/api/staff/mis-targets";
    public const string MyApi = "/api/staff/mis-my";

    /// <summary>2026-12-05 (MoM / ATR): under the dashboard's API, so whoever has the dashboard (and its Operation Admins) reaches it.</summary>
    public const string MeetingsApi = DashboardApi + "/meetings";

    /// <summary>2026-12-05: the page of an owner's monthly e-mail link (no sign-in; the signed token is the permission).</summary>
    public const string LinkApi = "/api/mis-link";
    public const string LinkRoute = "/mis/enter";

    public static string StoredOf(string key) => DashboardScreens.KeyOf(PortalSystem.Main) + ":" + key;

    public static bool HasTick(string? dashboardAccess, string key) => DashboardScreens.Parse(dashboardAccess)?.Contains(StoredOf(key)) ?? false;

    /// <summary>The roles an indicator owner can sign in with (MisTargetsController.UsersSql, MisMyController's StaffRoles).</summary>
    public static readonly IReadOnlySet<int> OwnerRoles = new HashSet<int>
    {
        (int)UserRole.Admin, (int)UserRole.StateCoordinator, (int)UserRole.MasterAdmin, (int)UserRole.Ministry, (int)UserRole.SuperAdmin,
    };

    internal const string OwnerSql = "SELECT TOP (1) OwnerId FROM dbo.MisOwners WHERE UserId = @UserId AND IsActive = 1;";

    public sealed class OwnerIdRow
    {
        public int OwnerId { get; init; }
    }

    /// <summary>
    /// The sign-in's "My Targets" (main portal): an owner signing in with its own login. 2026-12-12 (approved Dashboards panel): the MIS
    /// dashboard and its targets come from the login's type (Users/DashboardTypeAccess), no longer from per-login ticks.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SubRolesAsync(ISqlExecutor db, PortalSystem system, string userId, int roleId, bool subUser,
        ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || system != PortalSystem.Main || subUser) return [];
        // 2026-12-13 (code review; approved 2026-12-12: no MIS for agencies and their people): only the logins the Admin can name as an
        // owner (MisTargetsController.UsersSql) and My Targets lets in get it, so an agency or assessor sign-in never sees a menu it cannot open.
        if (!OwnerRoles.Contains(roleId)) return [];
        return await OwnerIdAsync(db, userId, log, ct) is not null ? [OwnerSubRole] : [];
    }

    /// <summary>The login's active owner record (null when none, or before migration 0129).</summary>
    public static async Task<int?> OwnerIdAsync(ISqlExecutor db, string userId, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<OwnerIdRow>(OwnerSql, new { UserId = userId.Trim() }, ct)).FirstOrDefault()?.OwnerId;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS owner of {UserId} not read (is migration 0129 applied?)", userId);
            return null;
        }
    }

    private static bool Sub(ZedUser user, string subRole, string route) =>
        (user.SubRoles ?? []).Contains(subRole, StringComparer.OrdinalIgnoreCase)
        && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(route, StringComparer.OrdinalIgnoreCase));

    /// <summary>The dashboard (and its report).</summary>
    public static bool CanView(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.MisDashboard),
        (int)UserRole.MasterAdmin => Sub(user, ViewSubRole, DashboardRoute),
        // 2026-12-12 (approved Dashboards panel): a Ministry login and an MSME DFO, view only, their states.
        (int)UserRole.Ministry or (int)UserRole.StateCoordinator => !user.IsSubUser && user.HasSubRole(ViewSubRole),
        _ => false,
    };

    /// <summary>Admin → MIS Targets.</summary>
    public static bool CanEdit(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.MisEdit),
        (int)UserRole.MasterAdmin => Sub(user, EditSubRole, TargetsRoute),
        _ => false,
    };

    /// <summary>Only the Admin freezes a month by hand and changes the module's settings.</summary>
    public static bool IsAdmin(ZedUser user) => user.RoleId == (int)UserRole.Admin;

    /// <summary>My Targets: an owner signing in with its own login.</summary>
    public static bool IsOwner(ZedUser user) => !user.IsSubUser && (user.SubRoles ?? []).Contains(OwnerSubRole, StringComparer.OrdinalIgnoreCase);

    /// <summary>The menu's pages of a Master Admin's MIS sub-roles (for an Incentives Master Admin's page list).</summary>
    public static IEnumerable<string> Routes(IReadOnlyCollection<string> subRoles)
    {
        if (subRoles.Contains(ViewSubRole, StringComparer.OrdinalIgnoreCase)) { yield return DashboardRoute; yield return ReportRoute; }
        if (subRoles.Contains(EditSubRole, StringComparer.OrdinalIgnoreCase)) yield return TargetsRoute;
        if (subRoles.Contains(OwnerSubRole, StringComparer.OrdinalIgnoreCase)) yield return MyRoute;
    }

    /// <summary>The user's states (null = all India), as the TAT dashboard's.</summary>
    public static async Task<IReadOnlyList<string>?> ScopeAsync(HttpContext http, ISqlExecutor db, ZedUser user, ILogger log, CancellationToken ct)
    {
        if (user.RoleId == (int)UserRole.Admin) return null;
        var row = await TatDashboardAccess.ReadAsync(db, user.UserId, user.RoleId, log, ct);
        var scope = await http.LoginScopeAsync(ct);
        return TatDashboardAccess.States(user.RoleId, row?.DashboardStates, scope.StateCodes);
    }
}
