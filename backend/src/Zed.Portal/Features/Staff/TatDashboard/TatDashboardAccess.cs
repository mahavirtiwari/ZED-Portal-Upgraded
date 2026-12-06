using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Neft;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-03 (approved TAT dashboard): who may open the TAT dashboard and which states' cases it shows.
/// <list type="bullet">
/// <item>The Admin: always, all India.</item>
/// <item>A Dashboard Admin (RoleId 10): with the "TAT dashboard" tick of User Management (dbo.Users.ScreenAccess 'main:tat-dashboard';
/// NULL = every screen, as for its other screens); its "Hide agency and assessor names" tick hides the named owners.</item>
/// <item>A Master Admin or an Incentives Master Admin (RoleId 7): when the Admin ticked "TAT dashboard" for it (dbo.Users.DashboardAccess,
/// migration 0127). The sign-in then carries the pseudo sub-role <see cref="SubRole"/> (the staff menu shows the page by it).</item>
/// <item>An Operation Admin (sub-user of a Master Admin): when its owner has it and the owner ticked the "TAT dashboard" screen for it
/// (the Operation Admins' catalogue, SubUserPermissions "tat-dashboard"; checked by SubUserAccessFilter).</item>
/// </list>
/// The data scope: dbo.Users.DashboardStates of the owner login (NULL = all India), narrowed by the login's own state scope (Master
/// Admin / Dashboard Admin ScopeStates, an Operation Admin's states), always on the server.
/// </summary>
public static class TatDashboardAccess
{
    /// <summary>The pseudo sub-role of a Master Admin's sign-in that has the TAT dashboard (staff-menu.ts).</summary>
    public const string SubRole = "TatDashboard";

    public const string Route = "/staff/tat-dashboard";
    public const string Api = "/api/staff/tat-dashboard";

    /// <summary>The stored "{portal}:{key}" of the tick (dbo.Users.DashboardAccess, as ScreenAccess).</summary>
    public static readonly string Stored = DashboardScreens.KeyOf(PortalSystem.Main) + ":" + DashboardScreens.TatDashboard;

    internal const string AccessSql =
        "SELECT TOP (1) DashboardAccess, DashboardStates FROM dbo.Users WHERE UserId = @UserId AND RoleId = @RoleId ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;";

    public sealed class AccessRow
    {
        public string? DashboardAccess { get; init; }
        public string? DashboardStates { get; init; }
    }

    public static bool HasTick(string? dashboardAccess) => DashboardScreens.Parse(dashboardAccess)?.Contains(Stored) ?? false;

    /// <summary>The login's row of 0127's columns (null before the migration or when the row is missing). Never fails.</summary>
    public static async Task<AccessRow?> ReadAsync(ISqlExecutor db, string userId, int roleId, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || roleId is not ((int)UserRole.MasterAdmin or (int)UserRole.SuperAdmin)) return null;
        try
        {
            return (await db.QuerySqlAsync<AccessRow>(AccessSql, new { UserId = userId.Trim(), RoleId = roleId }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "TAT dashboard access of {UserId} not read (is migration 0127 applied?)", userId);
            return null;
        }
    }

    /// <summary>
    /// The sign-in's extra sub-role of a Master Admin the Admin gave the TAT dashboard (main portal; 2026-12-06 the Consultancy portal
    /// too, its handholding cases; the Surveillance portal, its surveillance cases). The tick is stored as <see cref="Stored"/> on every portal: it names the dashboard, not the portal.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SubRolesAsync(ISqlExecutor db, PortalSystem system, string userId, int roleId, ILogger log, CancellationToken ct)
    {
        if (system is not (PortalSystem.Main or PortalSystem.Consultancy or PortalSystem.Surveillance) || roleId != (int)UserRole.MasterAdmin) return [];
        return HasTick((await ReadAsync(db, userId, roleId, log, ct))?.DashboardAccess) ? [SubRole] : [];
    }

    /// <summary>Whether the signed-in user may open the page (and call its API).</summary>
    public static bool CanView(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.TatDashboard),
        (int)UserRole.MasterAdmin => (user.SubRoles ?? []).Contains(SubRole, StringComparer.OrdinalIgnoreCase)
            && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(Route, StringComparer.OrdinalIgnoreCase)),
        _ => false,
    };

    /// <summary>The Dashboard Admin's "Hide agency and assessor names".</summary>
    public static bool HidesNames(ZedUser user) => DashboardScreens.HidesNames(user, PortalSystem.Main);

    /// <summary>
    /// The state codes (normalised LGD codes, Msme.StateId) the user's dashboard covers; null = all India. The owner login's
    /// DashboardStates, narrowed by its login scope (an Operation Admin's: its owner's narrowed by its own states).
    /// </summary>
    public static IReadOnlyList<string>? States(int roleId, string? dashboardStates, IReadOnlyList<string> scopeStates)
    {
        if (roleId == (int)UserRole.Admin) return null;
        var own = Normalised(LoginScope.Split(dashboardStates));
        var scope = Normalised(scopeStates);
        if (own.Count == 0) return scope.Count == 0 ? null : scope;
        if (scope.Count == 0) return own;
        var both = own.Where(scope.Contains).ToList();
        return both.Count == 0 ? ["-"] : both;   // nothing in common: no state at all
    }

    /// <summary>"09" → "9"; a code that is not a number is dropped.</summary>
    public static List<string> Normalised(IEnumerable<string> codes) =>
        codes.Select(NeftController.NormaliseState).Where(c => c is not null).Select(c => c!).Distinct().ToList();
}
