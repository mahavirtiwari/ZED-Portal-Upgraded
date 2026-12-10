using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.SubUsers;

/// <summary>
/// 2026-12-10 (the user: "sub-user is able to see all the states, sectors, etc. ... the same thing you have to check for the assessment
/// agency consultant organization"): what an owner can give its sub-users, never more than it has itself.
/// <list type="bullet">
/// <item>A Master Admin (operation admins): its own login scope (Admin → User Management: category, levels, plant states; migration 0057).</item>
/// <item>An assessment agency, consultant organisation or surveillance agency: the states and the category the Admin set on it
/// (dbo.AgencyUserStates by state name, Users.SectorActivity) and its levels (main: the levels the Admin allows it,
/// <see cref="AgencyLevels"/>; Consultancy: the handholding levels; Surveillance: Bronze, Silver and Gold).</item>
/// </list>
/// An empty list (or a null sector) means the owner is not limited there: every state / both sectors / every level of the portal.
/// </summary>
public sealed record SubUserScopeBounds(
    IReadOnlyList<string> States, string? Sector, IReadOnlyList<string> Levels,
    bool StatesLimited, bool LevelsLimited)
{
    /// <summary>The sectors that can be chosen: the owner's one, or both.</summary>
    public IReadOnlyList<string> Sectors => Sector is { } one ? [one] : [LoginScope.Manufacturing, LoginScope.Services];

    /// <summary>The states (codes) of the owner's state names (dbo.AgencyUserStates holds names); unknown names are left out.</summary>
    internal static IReadOnlyList<string> StateCodes(IEnumerable<string> names)
    {
        var byName = Dashboard.DashboardFilters.States.GroupBy(s => s.Value.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);
        return names.Select(n => Masters.StateMaster.Canonical(n) ?? n?.Trim() ?? "")
            .Select(n => byName.TryGetValue(n, out var code) ? code : null).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The portal's levels a sub-user can be limited to (enabled levels on main).</summary>
    public static IReadOnlyList<string> PortalLevels(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => [.. LevelRegistry.Handholding],
        PortalSystem.Surveillance => [.. LevelRegistry.Legacy],
        _ => [.. LevelRegistry.All.Where(l => l.IsEnabled).OrderBy(l => l.OrderNo).Select(l => l.Code)],
    };

    /// <summary>The owner's own states of an agency (dbo.AgencyUserStates, RoleId 2, active rows).</summary>
    internal const string AgencyStatesSql =
        "SELECT LTRIM(RTRIM(States)) FROM dbo.AgencyUserStates WHERE UserId = @UserId AND RoleId = 2 AND ISNULL(IsActive, 1) = 1 AND ISNULL(States, '') <> '';";

    /// <summary>The bounds of the signed-in owner (not a sub-user: sub-users cannot manage sub-users).</summary>
    public static async Task<SubUserScopeBounds> ForAsync(HttpContext http, ISqlExecutor db, PortalSystem system, ILogger log, CancellationToken ct)
    {
        var user = ZedUser.FromPrincipal(http.User)!;
        var portalLevels = PortalLevels(system);
        if (user.RoleId != (int)UserRole.Agency)
        {
            var own = await http.LoginScopeAsync(ct);
            var levels = own.Levels.Count == 0 ? portalLevels
                : portalLevels.Where(l => own.Levels.Contains(l, StringComparer.OrdinalIgnoreCase)).ToList();
            return new SubUserScopeBounds(own.StateCodes, own.OneSector, levels, own.StateCodes.Count > 0, own.Levels.Count > 0);
        }

        IReadOnlyList<string> states = [];
        try
        {
            states = StateCodes(await db.QuerySqlAsync<string>(AgencyStatesSql, new { user.UserId }, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "States of {UserId} not read for its sub-users; every state is offered", user.UserId);
        }
        var sector = LoginScope.CanonicalSector(UserSectorActivity.Canonical(await UserSectorActivity.OfUserAsync(db, user.UserId, log, ct)));
        IReadOnlyList<string> allowed = portalLevels;
        if (system == PortalSystem.Main)
        {
            var list = new List<string>();
            foreach (var level in portalLevels)
                if (!(await AgencyLevels.DisabledAsync(db, level, log, ct)).Contains(user.UserId)) list.Add(level);
            allowed = list;
        }
        return new SubUserScopeBounds(states, sector, allowed, states.Count > 0, allowed.Count < portalLevels.Count);
    }
}
