using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Feedback;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Ratings;

/// <summary>
/// 2026-12-11 (the user: the feedback and ratings "for the respective users linked with the master admin ... They can see only the
/// permission granted for them", approved mock-up): whether a rated entity is inside a login's view of the ratings
/// (<see cref="FeedbackViewAccess.ScopeAsync"/>): its type and portal belong to one of the login's modules, it is one of the login's
/// people (an agency and its team, an assessor itself), its state is within the login's states, and an operation admin belongs to
/// the module (main: the Master Admin's or the Incentives Master Admin's) and, for a Master Admin, to that Master Admin.
/// </summary>
public static class RatingsViewScope
{
    /// <summary>The operation admins of a portal with their owner and whether the owner is the Incentives Master Admin.</summary>
    public const string OperationAdminsSql = """
        SELECT LTRIM(RTRIM(s.UserId)) AS UserId, LTRIM(RTRIM(s.OwnerUserId)) AS OwnerUserId,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Users o WHERE o.UserId = s.OwnerUserId AND o.ScreenAccess = 'incentives') THEN 1 ELSE 0 END AS bit) AS IncentivesAdmin
        FROM dbo.V4SubUsers s
        WHERE s.OwnerRoleId = 7 AND NULLIF(LTRIM(s.UserId), '') IS NOT NULL;
        """;

    public sealed record OperationAdminRow(string UserId, string? OwnerUserId, bool IncentivesAdmin);

    /// <summary>The operation admins of the portal whose people a module rates (empty when its database cannot be read).</summary>
    public static async Task<IReadOnlyDictionary<string, OperationAdminRow>> OperationAdminsAsync(IServiceProvider services, string system, ILogger log, CancellationToken ct)
    {
        var portal = system switch
        {
            RatingCatalog.Consultancy => PortalSystem.Consultancy,
            RatingCatalog.Surveillance => PortalSystem.Surveillance,
            _ => PortalSystem.Main,
        };
        try
        {
            if (SystemDatabases.Open(services, portal) is { } pdb)
                return (await pdb.QuerySqlAsync<OperationAdminRow>(OperationAdminsSql, null, ct))
                    .GroupBy(r => r.UserId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Ratings views: the operation admins of {System} could not be read", system);
        }
        return new Dictionary<string, OperationAdminRow>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The state names of a login's state codes (empty = all India).</summary>
    public static IReadOnlySet<string> StateNames(IReadOnlyList<string> codes) =>
        codes.Select(c => StateMaster.NameOf(c)?.Trim() ?? "-").ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a rated entity (with its stored state) is inside the module scope.</summary>
    public static bool Allows(FeedbackViewAccess.ModuleScope ms, string type, string system, string id, string? stateName,
        IReadOnlyDictionary<string, OperationAdminRow> operationAdmins)
    {
        if (!FeedbackViewAccess.RatingTypesOf(ms.Module).Contains(type) || !string.Equals(system, ms.System, StringComparison.OrdinalIgnoreCase)) return false;
        if (type == RatingCatalog.OperationAdmin)
        {
            if (!ms.OperationAdmins || !operationAdmins.TryGetValue(id.Trim(), out var op)) return false;
            if (FeedbackViewAccess.ModuleOfRated(type, system, op.IncentivesAdmin) != ms.Module) return false;
            if (ms.OwnerOfOperationAdmins is { } owner && !string.Equals(op.OwnerUserId, owner, StringComparison.OrdinalIgnoreCase)) return false;
        }
        else if (!ms.Lists(system, id)) return false;
        if (ms.StateCodes.Count > 0 && type != RatingCatalog.OperationAdmin
            && !(stateName is { } st && StateNames(ms.StateCodes).Contains(st.Trim()))) return false;
        return true;
    }

    /// <summary>The module scope that lets the login see a rated entity, or null (its stored state read from its latest month).</summary>
    public static async Task<FeedbackViewAccess.ModuleScope?> FindAsync(HttpContext http, ZedUser user, string type, string system, string id, CancellationToken ct)
    {
        var scope = await FeedbackViewAccess.ScopeAsync(http, user, FeedbackViewAccess.KindRatings, ct);
        var candidates = scope.Modules.Where(m => FeedbackViewAccess.RatingTypesOf(m.Module).Contains(type) && string.Equals(m.System, system, StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Count == 0) return null;
        var services = http.RequestServices;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RatingsViewScope));
        var ops = type == RatingCatalog.OperationAdmin
            ? await OperationAdminsAsync(services, system, log, ct)
            : new Dictionary<string, OperationAdminRow>(StringComparer.OrdinalIgnoreCase);
        string? state = null;
        if (candidates.Any(m => m.StateCodes.Count > 0))
            state = (await services.GetRequiredService<ISqlExecutor>().QuerySqlAsync<RatingScoreRow>(RatingStore.EntitySql,
                new { Type = type, System = system, EntityId = id.Trim(), From = RatingMath.MonthOf(DateTime.Now).AddMonths(-11) }, ct))
                .OrderByDescending(r => r.RatingMonth).FirstOrDefault()?.StateName;
        return candidates.FirstOrDefault(m => Allows(m, type, system, id, state, ops));
    }
}

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): the leaderboard per type (state and month filters; the page exports it to Excel) and the
/// comments about an entity (never which unit wrote it). 2026-12-11 (approved mock-up): one module tab at a time, on every portal,
/// narrowed to the login's people (<see cref="RatingsViewScope"/>). The weights, the allotment and the recalculation stay the
/// Admin's (RatingsAdminController, main).
/// </summary>
[Route("api/staff/ratings/admin")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor)]
public sealed class RatingsViewController(ISqlExecutor db, PortalHost host, IServiceProvider services, ILogger<RatingsViewController> log) : StaffApiController
{
    private static DateTime ThisMonth => RatingMath.MonthOf(DateTime.Now);

    public sealed record LeaderRow(int Rank, string Type, string System, string Id, string Name, string? StateName, decimal? Overall, decimal? Feedback,
        int FeedbackCount, decimal? Performance, decimal? Supervisor, bool Frozen, IReadOnlyList<MeasureResult> Measures, int? CaseCount = null);

    /// <param name="Module">2026-12-11: the tab shown.</param>
    /// <param name="Modules">2026-12-11: the login's tabs, in order.</param>
    /// <param name="Types">2026-12-11: the tab's types the login sees (agencies and their people: no operation admins).</param>
    /// <param name="From">2026-12-15: the first month of the range shown (= Month for one month).</param>
    /// <param name="HideNames">2026-12-16 (Dashboard Admin audit): the login is set to hide agency and assessor names: rows carry no name
    /// or user ID (the page says "Name hidden") and their cards and comments are not opened.</param>
    public sealed record LeaderboardResponse(string Type, string Month, bool Frozen, IReadOnlyList<string> States, IReadOnlyList<LeaderRow> Rows,
        string? Module = null, IReadOnlyList<string>? Modules = null, IReadOnlyList<string>? Types = null, string? From = null, bool HideNames = false);

    /// <summary>GET api/staff/ratings/admin/leaderboard?module=&amp;type=&amp;month=yyyy-MM&amp;state= — the tab's type's month, best first ("not enough data" last).</summary>
    [HttpGet("leaderboard")]
    [Staff.Users.OwnAgenciesFirst]
    public async Task<ActionResult<LeaderboardResponse>> Leaderboard([FromQuery] string? module, [FromQuery] string? type, [FromQuery] string? month, [FromQuery] string? state,
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        if (!RatingMath.TryRange(month, from, to, ThisMonth, out var first, out var last))
            return this.Problem400("Please choose a range of at most 12 months, the first month before the last.");
        var scope = await FeedbackViewAccess.ScopeAsync(HttpContext, CurrentUser, FeedbackViewAccess.KindRatings, ct);
        if (!scope.Any || scope.Of(module) is not { } ms) return FeedbackViewAccess.Refused();
        var types = FeedbackViewAccess.RatingTypesOf(ms.Module).Where(t => t != RatingCatalog.OperationAdmin || ms.OperationAdmins).ToList();
        type = types.Contains(type ?? "") ? type! : types[0];
        var ops = type == RatingCatalog.OperationAdmin
            ? await RatingsViewScope.OperationAdminsAsync(services, ms.System, log, ct)
            : new Dictionary<string, RatingsViewScope.OperationAdminRow>(StringComparer.OrdinalIgnoreCase);
        // 2026-12-15: a range of months shows each entity's months combined (averaged), as its card does.
        var rows = (await db.QuerySqlAsync<RatingScoreRow>(RatingStore.RangeSql, new { From = first, To = last, Types = new[] { type } }, ct))
            .Where(r => RatingsViewScope.Allows(ms, r.EntityType, r.EntitySystem, r.EntityId, r.StateName, ops))
            .GroupBy(r => (r.EntityType, r.EntitySystem, Id: r.EntityId.Trim().ToUpperInvariant()))
            .Select(g => RatingStore.Combine(g.OrderBy(r => r.RatingMonth).ToList())!).ToList();
        var states = rows.Select(r => r.StateName?.Trim()).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!string.IsNullOrWhiteSpace(state))
            rows = rows.Where(r => string.Equals(r.StateName?.Trim(), state.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var ordered = rows.OrderBy(r => r.Overall is null).ThenByDescending(r => r.Overall).ThenByDescending(r => r.FeedbackCount)
            .ThenBy(r => r.EntityName ?? r.EntityId, StringComparer.OrdinalIgnoreCase).ToList();
        var result = new List<LeaderRow>();
        int rank = 0, position = 0;
        decimal? previous = null;
        foreach (var r in ordered)
        {
            position++;
            if (r.Overall is not null && r.Overall != previous) rank = position;
            previous = r.Overall;
            result.Add(new LeaderRow(r.Overall is null ? 0 : rank, r.EntityType, r.EntitySystem, r.EntityId.Trim(), r.EntityName ?? r.EntityId.Trim(), r.StateName,
                r.Overall, r.FeedbackScore, r.FeedbackCount, r.PerformanceScore, r.SupervisorScore, r.Frozen, RatingStore.ParseMeasures(r.Measures), r.CaseCount));
        }
        var hide = DashboardScreens.HidesNames(CurrentUser, host.System);
        if (hide) result = result.Select((r, i) => r with { Id = "#" + (i + 1), Name = "" }).ToList();
        return new LeaderboardResponse(type, RatingMath.MonthKey(last), rows.Count > 0 && rows.All(r => r.Frozen), states, result,
            ms.Module, scope.Modules.Select(x => x.Module).ToList(), types, RatingMath.MonthKey(first), hide);
    }

    public sealed record FeedbackComment(int? Stars, string Comment, DateTime AnsweredOn);

    public sealed record SupervisorComment(string Month, int Stars, string? Comment, string? RatedByName, DateTime RatedOn);

    public sealed record CommentsResponse(IReadOnlyList<FeedbackComment> Feedback, IReadOnlyList<SupervisorComment> Supervisor);

    /// <summary>GET api/staff/ratings/admin/comments?type=&amp;system=&amp;id= — the last 12 months' comments about an entity in the login's view (no unit named).</summary>
    [HttpGet("comments")]
    [Staff.Users.OwnAgenciesFirst]
    public async Task<ActionResult<CommentsResponse>> Comments([FromQuery] string? type, [FromQuery] string? system, [FromQuery] string? id, CancellationToken ct)
    {
        if (!(await FeedbackViewAccess.ScopeAsync(HttpContext, CurrentUser, FeedbackViewAccess.KindRatings, ct)).Any) return FeedbackViewAccess.Refused();
        if (DashboardScreens.HidesNames(CurrentUser, host.System)) return NotFound();
        if (!RatingCatalog.IsType(type) || !RatingCatalog.IsSystem(system) || string.IsNullOrWhiteSpace(id) || id.Length > 50) return NotFound();
        if (await RatingsViewScope.FindAsync(HttpContext, CurrentUser, type!, system!, id, ct) is null) return NotFound();
        var from = ThisMonth.AddMonths(-11);
        var feedback = new List<FeedbackComment>();
        if (RatingCatalog.FeedbackKind(type!, system!) is { } kind)
            feedback = (await db.QuerySqlAsync<RatingStore.FeedbackCommentRow>(RatingStore.FeedbackCommentsSql,
                    new { Kind = kind, System = system, UserId = id.Trim(), From = from.AddMinutes(-RatingEngine.IstMinutes) }, ct))
                .Select(r => new FeedbackComment(r.Stars, r.Comment!.Trim(), r.AnsweredOn.AddMinutes(RatingEngine.IstMinutes))).ToList();
        var supervisor = (await db.QuerySqlAsync<RatingSupervisorRow>(RatingStore.SupervisorEntitySql, new { Type = type, System = system, EntityId = id.Trim(), From = from }, ct))
            .Select(r => new SupervisorComment(RatingMath.MonthKey(r.RatingMonth), r.Stars, r.Comment, r.RatedByName, r.RatedOn)).ToList();
        return new CommentsResponse(feedback, supervisor);
    }
}
