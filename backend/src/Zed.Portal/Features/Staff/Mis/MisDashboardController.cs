using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): the MIS dashboard (and its printable report, which reads the same answer): the scorecard of a
/// period (financial year, quarter or month: indicator, owner, target, achieved, %, RAG, the month-by-month trend and the projection at
/// the current pace), the state × indicator heat-map, and each indicator's latest owner's note and action. A month whose snapshot was
/// taken is read from it; the others are counted live (kept a few minutes, <see cref="MisData"/>). Who may open it and which states
/// it covers: <see cref="MisAccess"/>.
/// </summary>
[Route(MisAccess.DashboardApi)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator)]
// 2026-12-06 (Consultancy Master Admin audit): on the Consultancy portal too, its Master Admin's MIS dashboard (read only): the MIS tables are
// read from the main database (MisData.Main); `db` is this portal's (the login's own dashboard states).
// 2026-12-06 (Surveillance audit): and its Master Admin's on the Surveillance portal.
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class MisDashboardController(ISqlExecutor db, MisData data, ILogger<MisDashboardController> log) : StaffApiController
{
    private ISqlExecutor Mis => data.RequireMain();

    public sealed record Option(string Code, string Name);

    public sealed record PeriodView(string Type, int FyStart, int No, string Label, DateTime From, DateTime To, IReadOnlyList<DateTime> Months);

    public sealed record HeatIndicator(int IndicatorId, string Code, string Name, string Unit, string TargetScope, int GoalId);

    public sealed record HeatView(IReadOnlyList<Option> States, IReadOnlyList<HeatIndicator> Indicators, IReadOnlyList<MisHeatCell> Cells);

    public sealed record OptionsView(IReadOnlyList<int> Fys, int CurrentFy, IReadOnlyList<Option> Goals, IReadOnlyList<Option> Owners, IReadOnlyList<Option> States);

    /// <param name="Part">2026-12-25: a Master Admin's own part (its agencies, sector or levels): achieved figures, no targets.</param>
    /// <param name="ScopeStates">The state names the user's dashboard covers; null = all India.</param>
    /// <param name="Unavailable">Measures that could not be counted now (their database not reachable).</param>
    public sealed record DashboardResponse(DateTime GeneratedAt, PeriodView Period, IReadOnlyList<MisScoreRow> Rows, HeatView Heat,
        IReadOnlyList<MisWrites.NoteView> Notes, OptionsView Options, IReadOnlyList<string>? ScopeStates, IReadOnlyList<string> Unavailable,
        IReadOnlyList<DateTime> FrozenMonths, bool CanEdit, bool IsAdmin, IReadOnlyList<MisMeetings.OpenActionView>? OpenActions = null, bool Part = false);

    public sealed record NotesResponse(int IndicatorId, string Name, IReadOnlyList<MisWrites.NoteView> Notes);

    /// <param name="AsOf">The last month counted year to date (null before the year starts).</param>
    /// <param name="Goals">The category chips: the goals of the cards, in their order.</param>
    public sealed record CardsResponse(int FyStart, string FyLabel, DateTime? AsOf, IReadOnlyList<Option> Goals, IReadOnlyList<MisCardView> Cards,
        IReadOnlyList<string> Unavailable, IReadOnlyList<int> Fys, int CurrentFy, IReadOnlyList<Option> States, IReadOnlyList<string>? ScopeStates, bool Part = false);

    private ObjectResult Refused()
    {
        log.LogInformation("MIS dashboard refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    /// <summary>The indicators the login sees (<see cref="MisReach"/>).</summary>
    private async Task<MisStore.Definitions> DefinitionsAsync(MisReach? reach, CancellationToken ct)
    {
        var defs = await MisStore.DefinitionsAsync(Mis, ct);
        return reach?.Of(defs) ?? defs;
    }

    private async Task<MisTargetBook> TargetsAsync(MisStore.Definitions defs, MisReach? reach, int fyStart, CancellationToken ct)
    {
        var rows = await MisStore.TargetsAsync(Mis, [fyStart], ct);
        return new MisTargetBook(reach?.Targets(rows, defs) ?? rows, defs.Indicators);
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static string StateName(string code) => StateMaster.ByCode.TryGetValue(code, out var n) ? n : code;

    /// <summary>The period of the query (default: the current financial year); null when not valid.</summary>
    internal static MisPeriod? PeriodOf(string? type, int? fy, int? no, DateTime today) =>
        Blank(type) is null && fy is null ? new MisPeriod(MisPeriod.Year, MisPeriod.FyOf(today), 0) : MisPeriod.Parse(type ?? MisPeriod.Year, fy ?? MisPeriod.FyOf(today), no);

    /// <summary>The states of the page: the user's, narrowed by the state picked (which must be one of them).</summary>
    internal static (IReadOnlyList<string>? Scope, string? Problem) Narrow(IReadOnlyList<string>? scope, string? state)
    {
        if (Blank(state) is not { } s) return (scope, null);
        var code = MisMeasures.NormaliseState(s);
        if (code.Length == 0 || !StateMaster.ByCode.ContainsKey(code)) return (null, "Invalid state.");
        if (scope is not null && !scope.Contains(code)) return (null, "This state is not in your dashboard's states.");
        return ([code], null);
    }

    /// <summary>GET api/staff/mis-dashboard?type=&amp;fy=&amp;no=&amp;state=&amp;goal=&amp;owner=&amp;fresh=</summary>
    [HttpGet]
    [OwnAgenciesFirst]
    public async Task<ActionResult<DashboardResponse>> Get([FromQuery] string? type, [FromQuery] int? fy, [FromQuery] int? no, [FromQuery] string? state,
        [FromQuery] int? goal, [FromQuery] int? owner, [FromQuery] bool fresh, CancellationToken ct)
    {
        if (!MisAccess.CanView(CurrentUser)) return Refused();
        var today = DateTime.Today;
        if (PeriodOf(type, fy, no, today) is not { } period) return this.Problem400("Invalid period.");
        var userScope = await MisAccess.ScopeAsync(HttpContext, db, CurrentUser, log, ct);
        var (scope, problem) = Narrow(userScope, state);
        if (problem is not null) return this.Problem400(problem);

        var reach = await MisReach.ForAsync(HttpContext, CurrentUser, ct);
        var defs = await DefinitionsAsync(reach, ct);
        var targets = await TargetsAsync(defs, reach, period.FyStart, ct);
        var active = defs.Indicators.Where(i => i.IsActive).ToList();
        var figures = await data.FiguresAsync(active, period.Months, today, fresh, reach, ct);
        var rows = MisScorecard.Build(defs, targets, figures, period, scope, today)
            .Where(r => (goal is null || r.GoalId == goal) && (owner is null || r.OwnerId == owner)).ToList();
        var shown = rows.Select(r => r.IndicatorId).ToHashSet();

        var heatStates = (scope ?? StateMaster.ByCode.Keys.ToList()).Where(s => s != "-").ToList();
        var heatDefs = defs with { Indicators = defs.Indicators.Where(i => shown.Contains(i.IndicatorId)).ToList() };
        var cells = MisScorecard.Heat(heatDefs, targets, figures, period, heatStates, today);
        var heat = new HeatView(
            heatStates.Select(s => new Option(s, StateName(s))).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            rows.Select(r => new HeatIndicator(r.IndicatorId, r.Code, r.Name, r.Unit, r.TargetScope, r.GoalId)).ToList(), cells);

        var notes = (await Mis.QuerySqlAsync<MisStore.NoteRow>(MisStore.LatestNotesSql, new { period.To }, ct))
            .Where(n => shown.Contains(n.IndicatorId)).Select(MisWrites.View).ToList();
        // 2026-12-09: the Goal filter lists the goals that have an active indicator (an empty goal stays in MIS Targets → Goals).
        var activeGoals = defs.Goals.Where(g => g.IsActive && defs.Indicators.Any(i => i.IsActive && i.GoalId == g.GoalId)).ToList();
        // 2026-12-09: the MoM / ATR items linked to the indicators shown that are not closed yet ("n open actions" on the scorecard).
        var openActions = MisMeetings.OpenLinked(await MisMeetings.ReadAsync(Mis, log, ct), defs.Owners, shown, today);
        var mineStates = (userScope ?? StateMaster.ByCode.Keys.ToList()).Where(s => s != "-").Select(s => new Option(s, StateName(s)))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var options = new OptionsView(MisTargetsController.FysAround(today), MisPeriod.FyOf(today),
            activeGoals.Select(g => new Option(g.GoalId.ToString(CultureInfo.InvariantCulture), g.Name)).ToList(),
            // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): with a goal chosen, the
            // owners of its indicators only.
            defs.Owners.Where(o => o.IsActive && defs.Indicators.Any(i => i.IsActive && i.OwnerId == o.OwnerId && (goal is null || i.GoalId == goal)))
                .Select(o => new Option(o.OwnerId.ToString(CultureInfo.InvariantCulture), o.Name)).ToList(),
            mineStates);
        return new DashboardResponse(DateTime.Now, new PeriodView(period.Type, period.FyStart, period.No, period.Label, period.From, period.To, period.Months),
            rows, heat, notes, options, userScope?.Where(c => c != "-").Select(StateName).Order(StringComparer.Ordinal).ToList(), figures.Unavailable,
            figures.FrozenMonths.Order().ToList(), MisAccess.CanEdit(CurrentUser), MisAccess.IsAdmin(CurrentUser), openActions, reach?.Partial ?? false);
    }

    /// <summary>
    /// GET api/staff/mis-dashboard/cards?fy=&amp;state=&amp;fresh=: the programme cards (2026-12-05, migration 0141): each card's indicators
    /// with their year-to-date achieved, year-to-date target, annual target and status, for the user's states.
    /// </summary>
    [HttpGet("cards")]
    [OwnAgenciesFirst]
    public async Task<ActionResult<CardsResponse>> Cards([FromQuery] int? fy, [FromQuery] string? state, [FromQuery] bool fresh, CancellationToken ct)
    {
        if (!MisAccess.CanView(CurrentUser)) return Refused();
        var today = DateTime.Today;
        var fyStart = fy ?? MisPeriod.FyOf(today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var userScope = await MisAccess.ScopeAsync(HttpContext, db, CurrentUser, log, ct);
        var (scope, problem) = Narrow(userScope, state);
        if (problem is not null) return this.Problem400(problem);
        var reach = await MisReach.ForAsync(HttpContext, CurrentUser, ct);
        var defs = await DefinitionsAsync(reach, ct);
        var cards = await MisCardStore.ReadAsync(Mis, log, ct);
        var targets = await TargetsAsync(defs, reach, fyStart, ct);
        var months = MisCards.YtdMonths(fyStart, today);
        var figures = await data.FiguresAsync(defs.Indicators.Where(i => i.IsActive).ToList(), months, today, fresh, reach, ct);
        var list = MisCards.Build(defs, cards, targets, figures, fyStart, scope, today);
        var goals = list.Select(c => new Option(c.GoalId.ToString(CultureInfo.InvariantCulture), c.GoalName)).DistinctBy(o => o.Code).ToList();
        var states = (userScope ?? StateMaster.ByCode.Keys.ToList()).Where(s => s != "-").Select(s => new Option(s, StateName(s)))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // "Year to date on": today in the current year, the last day of an ended one; none for a year not begun.
        DateTime? asOf = months.Count == 0 ? null : months[^1] == MisPeriod.MonthStart(today) ? today : months[^1].AddMonths(1).AddDays(-1);
        return new CardsResponse(fyStart, MisPeriod.FyLabel(fyStart), asOf, goals, list, figures.Unavailable,
            MisTargetsController.FysAround(today), MisPeriod.FyOf(today), states, userScope?.Where(c => c != "-").Select(StateName).Order(StringComparer.Ordinal).ToList(),
            reach?.Partial ?? false);
    }

    /// <summary>GET api/staff/mis-dashboard/notes/{indicatorId}?type=&amp;fy=&amp;no=: the owner's note and action of each month of the period.</summary>
    [HttpGet("notes/{id:int}")]
    [OwnAgenciesFirst]
    public async Task<ActionResult<NotesResponse>> Notes(int id, [FromQuery] string? type, [FromQuery] int? fy, [FromQuery] int? no, CancellationToken ct)
    {
        if (!MisAccess.CanView(CurrentUser)) return Refused();
        if (PeriodOf(type, fy, no, DateTime.Today) is not { } period) return this.Problem400("Invalid period.");
        var ind = (await DefinitionsAsync(await MisReach.ForAsync(HttpContext, CurrentUser, ct), ct)).Indicators.FirstOrDefault(i => i.IndicatorId == id);
        if (ind is null) return NotFound();
        var notes = await Mis.QuerySqlAsync<MisStore.NoteRow>(MisWrites.IndicatorNotesSql, new { IndicatorId = id, period.From, period.To }, ct);
        return new NotesResponse(id, ind.Name, notes.OrderByDescending(n => n.MonthStart).Select(MisWrites.View).ToList());
    }
}
