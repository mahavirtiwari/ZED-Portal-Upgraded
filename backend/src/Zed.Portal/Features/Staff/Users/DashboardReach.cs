using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-25 (the user: "Master admin ... can view only their Users dashboard only. There will be one button tick to see the all"):
/// marks a dashboard's reading endpoint. There a Master Admin sees the agencies it created (and their people) unless it asks for every
/// agency (<c>?all=true</c>) and the Admin allowed its type to (User Management → Dashboards, <see cref="DashboardTypeAccess.All"/>).
/// Never on an endpoint that changes something: the work itself keeps the login's own limits (sector, levels, states).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OwnAgenciesFirstAttribute : Attribute;

/// <summary>What the "Show all" tick of a dashboard does for the signed-in login.</summary>
/// <param name="Kind"><see cref="Agencies"/> (a Master Admin: its own agencies first), <see cref="Steps"/> (an agency: its own and its
/// people's steps first) or <see cref="None"/> (no tick).</param>
/// <param name="CanShowAll">The Admin allowed the login's type to tick "Show all".</param>
/// <param name="Own">A Master Admin's own agencies (Users.CreatedBy), empty for the others.</param>
/// <param name="NotLinked">Active agencies of the module another login (or nobody known) created.</param>
public sealed record DashboardReach(string Kind, bool CanShowAll, IReadOnlyList<string> Own, int NotLinked)
{
    public const string Agencies = "agencies";
    public const string Steps = "steps";
    public const string None = "none";

    /// <summary>The query value of the tick.</summary>
    public const string Query = "all";

    /// <summary>The agencies of the portal and who created each; main also which kind (an incentive agency has an AgencyKind of its own).</summary>
    internal const string MainAgenciesSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(CreatedBy)) AS CreatedBy, CAST(ISNULL(IsActive, 0) AS bit) AS IsActive, " +
        "CAST(CASE WHEN AgencyKind IN ('SchemeDesktop', 'SchemeOnsite') THEN 1 ELSE 0 END AS bit) AS Incentive " +
        "FROM dbo.Users WHERE RoleId = 2 AND NULLIF(LTRIM(RTRIM(UserId)), '') IS NOT NULL;";

    internal const string AgenciesSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(CreatedBy)) AS CreatedBy, CAST(ISNULL(IsActive, 0) AS bit) AS IsActive, CAST(0 AS bit) AS Incentive " +
        "FROM dbo.Users WHERE RoleId = 2 AND NULLIF(LTRIM(RTRIM(UserId)), '') IS NOT NULL;";

    public sealed class AgencyRow
    {
        public string? UserId { get; init; }
        public string? CreatedBy { get; init; }
        public bool IsActive { get; init; }
        public bool Incentive { get; init; }
    }

    private const string ItemKey = "dashboard-reach";

    /// <summary>The tick is on in this request.</summary>
    public static bool Asked(HttpContext http) => bool.TryParse(http.Request.Query[Query].ToString(), out var all) && all;

    /// <summary>The tick is on and allowed.</summary>
    public static async Task<bool> ShowsAllAsync(HttpContext http, CancellationToken ct) => Asked(http) && (await ForAsync(http, ct)).CanShowAll;

    /// <summary>The signed-in login's reach (read once per request; the Admin's tick live, so taking it away counts at once).</summary>
    public static async Task<DashboardReach> ForAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Items.TryGetValue(ItemKey, out var kept) && kept is DashboardReach k) return k;
        var reach = await ReadAsync(http, ct);
        http.Items[ItemKey] = reach;
        return reach;
    }

    private static readonly DashboardReach Nothing = new(None, false, [], 0);

    private static async Task<DashboardReach> ReadAsync(HttpContext http, CancellationToken ct)
    {
        if (ZedUser.FromPrincipal(http.User) is not { } user || http.RequestServices.GetService<PortalHost>()?.System is not { } system) return Nothing;
        var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger<DashboardReach>();
        var type = DashboardTypeAccess.TypeOf(user, system);
        var master = user.RoleId == (int)UserRole.MasterAdmin;
        if (type is null || !(master || DashboardTypeAccess.IsOrganisation(type))) return Nothing;
        var allowed = (await DashboardTypeAccess.ReadAsync(http.RequestServices, system, log, ct)).Has(type, DashboardTypeAccess.All);
        if (!master) return new(Steps, allowed, [], 0);

        var incentives = type == DashboardTypeAccess.IncentivesMasterAdmin;
        IReadOnlyList<AgencyRow> rows;
        try
        {
            var db = http.RequestServices.GetRequiredService<ISqlExecutor>();
            rows = await db.QuerySqlAsync<AgencyRow>(system == PortalSystem.Main ? MainAgenciesSql : AgenciesSql, null, ct);
        }
        catch (DbException ex)
        {
            // Not readable: its own agencies are unknown, so nothing rather than everybody's.
            log.LogError(ex, "The agencies of Master Admin {UserId} not read", user.UserId);
            return new(Agencies, allowed, [], 0);
        }
        var mine = rows.Where(r => !string.IsNullOrWhiteSpace(r.UserId) && r.Incentive == incentives).ToList();
        bool Made(AgencyRow r) => string.Equals(r.CreatedBy, user.UserId.Trim(), StringComparison.OrdinalIgnoreCase);
        return new(Agencies, allowed, mine.Where(Made).Select(r => r.UserId!).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            mine.Count(r => r.IsActive && !Made(r)));
    }

    /// <summary>
    /// The scope of a Master Admin on a dashboard (<see cref="OwnAgenciesFirstAttribute"/>): its own agencies, unless every agency is asked
    /// for and allowed. An Operation Admin limited to some agencies keeps exactly those.
    /// </summary>
    internal static async Task<LoginScope> NarrowAsync(HttpContext http, ZedUser user, LoginScope scope, CancellationToken ct)
    {
        if (user.RoleId != (int)UserRole.MasterAdmin || scope.Agencies.Count > 0
            || http.GetEndpoint()?.Metadata.GetMetadata<OwnAgenciesFirstAttribute>() is null) return scope;
        var reach = await ForAsync(http, ct);
        if (reach.Kind != Agencies || (reach.CanShowAll && Asked(http))) return scope;
        return scope with { Agencies = reach.Own.Count == 0 ? ["-"] : reach.Own, OwnAgenciesOnly = true };
    }
}

/// <summary>GET api/staff/dashboard-reach: whether the dashboards show the "Show all" tick to the signed-in login, and what it does.</summary>
[Route("api/staff/dashboard-reach")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator, UserRole.Agency, UserRole.DesktopAssessor)]
public sealed class DashboardReachController : StaffApiController
{
    public sealed record ReachResponse(string Kind, bool CanShowAll, int OwnAgencies, int NotLinked);

    [HttpGet]
    public async Task<ReachResponse> Get(CancellationToken ct)
    {
        var reach = await DashboardReach.ForAsync(HttpContext, ct);
        // An Operation Admin limited to some agencies: those are its limit, there is nothing more to show.
        if (reach.Kind == DashboardReach.Agencies && (await HttpContext.LoginScopeAsync(ct)).Agencies.Count > 0)
            return new(DashboardReach.None, false, 0, 0);
        return new(reach.Kind, reach.CanShowAll, reach.Own.Count, reach.NotLinked);
    }
}
