using System.Data.Common;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// The scope of a Master Admin or Ministry login (2026-11-07, migration 0057; Admin → User Management): the MSME category
/// (Manufacturing, Services or both), the certification levels and, for a Master Admin, the plant states. The login sees only
/// the MSMEs and applications inside it, and the users it creates cannot be given more. Empty parts = no limit (today's
/// logins). A sub-user works as its owner (<see cref="Zed.Core.Security.ZedUser.UserId"/> is the owner's), so it has the
/// owner's scope.
/// </summary>
public sealed record LoginScope(string? Sector, IReadOnlyList<string> Levels, IReadOnlyList<string> StateCodes)
{
    public static readonly LoginScope None = new(null, [], []);

    /// <summary>An MSME DFO's districts among its states (dbo.Users.ScopeDistricts, migration 0059); empty = every district.</summary>
    public IReadOnlyList<string> Districts { get; init; } = [];

    /// <summary>
    /// 2026-11-16 (migration 0087): an operation admin's assessment agencies (Users.UserId, RoleId 2): only the applications
    /// those agencies assess (MsmeCertifications.CertificationBodyUserId) are seen; empty = every agency.
    /// </summary>
    public IReadOnlyList<string> Agencies { get; init; } = [];

    /// <summary>
    /// 2026-12-25 (own dashboards): <see cref="Agencies"/> are the ones a Master Admin created (<see cref="DashboardReach"/>), not a limit the
    /// Admin set: a case no agency has yet is still its own team's work (its Operation Admins allot it).
    /// </summary>
    public bool OwnAgenciesOnly { get; init; }

    /// <summary>2026-12-25: whether an application is the login's own agencies': one of them has a part of it, or no agency has it yet.</summary>
    public bool OwnsApplication(params string?[] agencies)
    {
        if (Agencies.Count == 0) return true;
        var named = agencies.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        return named.Count == 0 ? OwnAgenciesOnly : named.Any(AllowsAgency);
    }

    /// <summary>Whether an agency (Users.UserId) is inside the scope.</summary>
    public bool AllowsAgency(string? agencyId) =>
        Agencies.Count == 0 || (!string.IsNullOrWhiteSpace(agencyId) && Agencies.Contains(agencyId.Trim(), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// 2026-11-16 (approved): a sub-user's scope: its owner's, narrowed by the sub-user's own states (dbo.V4SubUsers.ScopeStates;
    /// within the owner's states, or all of the owner's when none) and, for an operation admin, its agencies. 2026-12-10 (the user:
    /// "sub-user is able to see all the states, sectors, etc.", migration 0160): and by its sector (Manufacturing / Services, when the
    /// owner sees both) and its levels (within the owner's). A part outside the owner's leaves nothing ("-"), never everything.
    /// </summary>
    public LoginScope Narrow(string? subStates, string? subAgencies, bool agencies, string? subSector = null, string? subLevels = null)
    {
        var own = CanonicalSector(subSector);
        // A sector other than the owner's one (never saved so: SubUserScopeBounds) sees nothing.
        var outside = own is not null && OneSector is { } ownerSector && own != ownerSector;
        return this with
        {
            Sector = OneSector ?? own ?? Sector,
            StateCodes = outside ? ["-"] : Within(StateCodes, Split(subStates)),
            Levels = Within(Levels, Split(subLevels)),
            Agencies = agencies ? Split(subAgencies) : [],
        };
    }

    /// <summary>The sub-user's own list within the owner's (none = the owner's; the owner's none = the sub-user's).</summary>
    private static IReadOnlyList<string> Within(IReadOnlyList<string> owner, IReadOnlyList<string> own) =>
        own.Count == 0 ? owner
        : owner.Count == 0 ? own
        : own.Where(s => owner.Contains(s, StringComparer.OrdinalIgnoreCase)).DefaultIfEmpty("-").ToList();

    /// <summary>"Manufacturing" or "Services" (any case); null for both / anything else.</summary>
    public static string? CanonicalSector(string? sector) =>
        string.Equals(sector?.Trim(), Manufacturing, StringComparison.OrdinalIgnoreCase) ? Manufacturing
        : string.Equals(sector?.Trim(), Services, StringComparison.OrdinalIgnoreCase) ? Services
        : null;

    public const string Manufacturing = "Manufacturing";
    public const string Services = "Services";

    /// <summary>The level codes a scope can name (dbo.SectionTypes codes; ZED-X is "ZEDX").</summary>
    public static string[] AllLevels => [.. Zed.Core.Data.LevelRegistry.Codes];

    /// <summary>Manufacturing or Services; null when both.</summary>
    public string? OneSector => Sector is Manufacturing or Services ? Sector : null;

    public bool IsLimited => OneSector is not null || Levels.Count > 0 || StateCodes.Count > 0 || Agencies.Count > 0;

    /// <summary>The state names (Msme.PStateName) of <see cref="StateCodes"/>.</summary>
    public IReadOnlyList<string> StateNames =>
        StateCodes.Select(c => DashboardFilters.States.TryGetValue(c, out var n) ? n : null).OfType<string>().ToList();

    /// <summary>A level inside the scope (an empty list = every level). Surveillance / milestone names count as their level.</summary>
    public bool AllowsLevel(string? certification)
    {
        if (Levels.Count == 0) return true;
        var level = BaseLevel(certification);
        return level is null || Levels.Contains(level, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A unit's category inside the scope; an unknown category is not hidden.</summary>
    public bool AllowsSector(string? category)
    {
        if (OneSector is not { } one || string.IsNullOrWhiteSpace(category)) return true;
        var c = category.Trim();
        var isService = c.StartsWith("Serv", StringComparison.OrdinalIgnoreCase);
        var isManufacturing = c.StartsWith("Manu", StringComparison.OrdinalIgnoreCase);
        if (!isService && !isManufacturing) return true;
        return one == Services ? isService : isManufacturing;
    }

    /// <summary>A plant state (name or code) inside the scope; an unknown state is hidden only when states are limited.</summary>
    public bool AllowsState(string? state)
    {
        if (StateCodes.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(state)) return false;
        var s = state.Trim();
        return StateCodes.Contains(s, StringComparer.OrdinalIgnoreCase) || StateNames.Contains(s, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="inner"/> stays within this scope (the users a scoped login creates).</summary>
    public bool Contains(LoginScope inner) =>
        (OneSector is null || inner.OneSector == OneSector)
        && (Levels.Count == 0 || (inner.Levels.Count > 0 && inner.Levels.All(l => Levels.Contains(l, StringComparer.OrdinalIgnoreCase))))
        && (StateCodes.Count == 0 || (inner.StateCodes.Count > 0 && inner.StateCodes.All(s => StateCodes.Contains(s, StringComparer.OrdinalIgnoreCase))));

    /// <summary>"Bronze" of "BronzeSurveillance", "SilverMilestone1", "Gold"; null when not a level name.</summary>
    public static string? BaseLevel(string? certification)
    {
        var c = certification?.Trim() ?? "";
        return AllLevels.OrderByDescending(l => l.Length).FirstOrDefault(l => c.StartsWith(l, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> Split(string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static string? Join(IEnumerable<string> values) => values.Any() ? string.Join(',', values) : null;
}

/// <summary>Reads the scope of a login (dbo.Users, migration 0057), kept for a minute; an edit forgets it at once.</summary>
public sealed class LoginScopes(ISqlExecutor db, IMemoryCache cache, ILogger<LoginScopes> log, IServiceProvider services)
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);

    internal const string Sql = "SELECT TOP (1) SectorActivity, ScopeLevels, ScopeStates, ScopeDistricts FROM dbo.Users WHERE UserId = @UserId ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END;";

    private sealed record Row(string? SectorActivity, string? ScopeLevels, string? ScopeStates, string? ScopeDistricts = null);

    /// <summary>The roles that can have a scope.</summary>
    public static bool CanHaveScope(int roleId) =>
        roleId is (int)Zed.Core.Security.UserRole.MasterAdmin or (int)Zed.Core.Security.UserRole.Ministry or (int)Zed.Core.Security.UserRole.SuperAdmin
            or (int)Zed.Core.Security.UserRole.StateCoordinator;

    /// <summary>Master Admin, Dashboard Admin and MSME DFO: also the plant states.</summary>
    public static bool HasStateScope(int roleId) =>
        roleId is (int)Zed.Core.Security.UserRole.MasterAdmin or (int)Zed.Core.Security.UserRole.SuperAdmin or (int)Zed.Core.Security.UserRole.StateCoordinator;

    public async Task<LoginScope> ForAsync(string userId, int roleId, CancellationToken ct)
    {
        if (!CanHaveScope(roleId) || string.IsNullOrEmpty(userId)) return LoginScope.None;
        var key = Key(userId);
        if (cache.TryGetValue(key, out LoginScope? kept) && kept is not null) return kept;
        LoginScope scope;
        try
        {
            // Dashboard Admin and MSME DFO are kept on main (2026-11-08: main first, so a copy of the row in this portal's
            // database cannot narrow or widen a handed-over login); a login of this portal only (an old DFO) has its own row.
            Row? row = null;
            if (roleId is (int)Zed.Core.Security.UserRole.SuperAdmin or (int)Zed.Core.Security.UserRole.StateCoordinator
                && Documents.SystemDatabases.Open(services, Zed.Core.Http.PortalSystem.Main) is { } main && !ReferenceEquals(main, db))
                row = (await main.QuerySqlAsync<Row>(Sql, new { UserId = userId }, ct)).FirstOrDefault();
            row ??= (await db.QuerySqlAsync<Row>(Sql, new { UserId = userId }, ct)).FirstOrDefault();
            scope = row is null ? LoginScope.None : new LoginScope(
                row.SectorActivity?.Trim() is { Length: > 0 } s ? s : null,
                LoginScope.Split(row.ScopeLevels),
                HasStateScope(roleId) ? LoginScope.Split(row.ScopeStates) : [])
            {
                Districts = roleId == (int)Zed.Core.Security.UserRole.StateCoordinator ? LoginScope.Split(row.ScopeDistricts) : [],
            };
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Login scope of {UserId} not read (is migration 0057 applied?)", userId);
            scope = LoginScope.None;
        }
        cache.Set(key, scope, Keep);
        return scope;
    }

    public void Forget(string userId) => cache.Remove(Key(userId));

    private static string Key(string userId) => "login-scope:" + userId.ToUpperInvariant();
}

public static class LoginScopeExtensions
{
    /// <summary>
    /// The scope of the signed-in login; none for other roles. A sub-user has its owner's, narrowed by its own states and (an
    /// operation admin) agencies (2026-11-16, migration 0087), also for an agency's sub-users.
    /// </summary>
    public static async Task<LoginScope> LoginScopeAsync(this HttpContext http, CancellationToken ct)
    {
        var user = Zed.Core.Security.ZedUser.FromPrincipal(http.User);
        if (user is null) return LoginScope.None;
        var scope = await http.RequestServices.GetRequiredService<LoginScopes>().ForAsync(user.UserId, user.RoleId, ct);
        // 2026-11-27 (permissions review): a state-bound Ministry login (Users.StateCode) sees its own state's units only, on the unit
        // pages too (profile, desktop and site details, certificates, milestones), as Registered MSMEs already forces it; a ZED ID of
        // another state answered with the unit's PAN, mobile and e-mail.
        if (user.RoleId == (int)Zed.Core.Security.UserRole.Ministry && user.StateCode?.Trim() is { Length: > 0 } own)
            scope = scope with
            {
                StateCodes = scope.StateCodes.Count == 0 ? [own] : scope.StateCodes.Where(s => string.Equals(s, own, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty("-").ToList(),
            };
        if (!user.IsSubUser) return await DashboardReach.NarrowAsync(http, user, scope, ct);
        var sub = await http.RequestServices.GetRequiredService<SubUsers.SubUserStore>().FindCachedAsync(user.ActingUserId!, ct);
        scope = sub is null || !sub.HasOwnScope
            ? scope
            // 2026-11-25: not the Incentives Master Admin's Operation Admins' agencies (assessment agencies do not verify incentives;
            // a stored list would only hide applications). 2026-12-10: its sector and levels too (migration 0160).
            : scope.Narrow(sub.ScopeStates, sub.ScopeAgencies, agencies: user.RoleId == (int)Zed.Core.Security.UserRole.MasterAdmin && !IncentivesAdmins.Is(user),
                sub.ScopeSector, sub.ScopeLevels);
        return await DashboardReach.NarrowAsync(http, user, scope, ct);
    }
}
