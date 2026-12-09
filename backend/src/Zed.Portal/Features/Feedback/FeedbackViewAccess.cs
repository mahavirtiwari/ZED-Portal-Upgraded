using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-09 (the user: "Feedback and rating is missing" in User Management's Dashboards ticks): who may <em>view</em> the feedback
/// answers and the ratings, as the TAT / MIS dashboards' viewers (<see cref="TatDashboardAccess"/>):
/// <list type="bullet">
/// <item>The Admin: always (and only the Admin edits the forms, settings, weights and allotment, and recalculates).</item>
/// <item>A Dashboard Admin (RoleId 10): with the "Feedback" / "Ratings" ticks (dbo.Users.ScreenAccess 'main:feedback' / 'main:ratings';
/// NULL = every screen).</item>
/// <item>A Master Admin or an Incentives Master Admin (RoleId 7): when the Admin ticked them (dbo.Users.DashboardAccess); the sign-in
/// then carries the pseudo sub-roles <see cref="FeedbackSubRole"/> / <see cref="RatingsSubRole"/>.</item>
/// <item>An Operation Admin: when its owner has it and ticked the "Feedback" / "Ratings" screen for it.</item>
/// </list>
/// Feedback: the answers, their summary and Excel. Ratings: the leaderboard, the rating cards and the comments. Main portal only.
/// </summary>
public static class FeedbackViewAccess
{
    public const string FeedbackSubRole = "FeedbackView";
    public const string RatingsSubRole = "RatingsView";

    public const string FeedbackRoute = "/staff/settings/feedback";
    public const string RatingsRoute = "/staff/settings/ratings";

    /// <summary>The view APIs (the controllers check the rest stays Admin only).</summary>
    public const string FeedbackApi = "/api/staff/feedback/responses";
    public const string RatingsApi = "/api/staff/ratings/admin";
    public const string RatingsCardApi = "/api/staff/ratings/card";

    public static string StoredOf(string key) => DashboardScreens.KeyOf(PortalSystem.Main) + ":" + key;

    public static bool HasTick(string? dashboardAccess, string key) => DashboardScreens.Parse(dashboardAccess)?.Contains(StoredOf(key)) ?? false;

    /// <summary>The sign-in's sub-roles of a Master Admin the Admin gave them (main portal only).</summary>
    public static async Task<IReadOnlyList<string>> SubRolesAsync(ISqlExecutor db, PortalSystem system, string userId, int roleId, ILogger log, CancellationToken ct)
    {
        if (system != PortalSystem.Main || roleId != (int)UserRole.MasterAdmin || string.IsNullOrWhiteSpace(userId)) return [];
        var access = (await TatDashboardAccess.ReadAsync(db, userId, roleId, log, ct))?.DashboardAccess;
        var roles = new List<string>();
        if (HasTick(access, DashboardScreens.Feedback)) roles.Add(FeedbackSubRole);
        if (HasTick(access, DashboardScreens.Ratings)) roles.Add(RatingsSubRole);
        return roles;
    }

    private static bool Sub(ZedUser user, string subRole, string route) =>
        (user.SubRoles ?? []).Contains(subRole, StringComparer.OrdinalIgnoreCase)
        && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(route, StringComparer.OrdinalIgnoreCase));

    /// <summary>The feedback answers (list, summary, Excel).</summary>
    public static bool CanViewFeedback(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.Feedback),
        (int)UserRole.MasterAdmin => Sub(user, FeedbackSubRole, FeedbackRoute),
        _ => false,
    };

    /// <summary>The ratings (leaderboard, cards, comments).</summary>
    public static bool CanViewRatings(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => DashboardScreens.Has(user, PortalSystem.Main, DashboardScreens.Ratings),
        (int)UserRole.MasterAdmin => Sub(user, RatingsSubRole, RatingsRoute),
        _ => false,
    };

    /// <summary>The pages of a Master Admin's sub-roles (for an Incentives Master Admin's page list).</summary>
    public static IEnumerable<string> Routes(IReadOnlyCollection<string> subRoles)
    {
        if (subRoles.Contains(FeedbackSubRole, StringComparer.OrdinalIgnoreCase)) yield return FeedbackRoute;
        if (subRoles.Contains(RatingsSubRole, StringComparer.OrdinalIgnoreCase)) yield return RatingsRoute;
    }

    /// <summary>The 403 of a view the login does not have.</summary>
    public static ObjectResult Refused() =>
        new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
}
