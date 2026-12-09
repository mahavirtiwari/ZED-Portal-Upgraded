using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-09 (MIS improvements, approved by the product owner): the Targets grid of MIS Targets: every active indicator as a row,
/// grouped by goal, with the year's target and its split (the year, its quarters or its months), for all India or one state, saved
/// with one Save; and "Upload targets (Excel)" (<see cref="MisTargetUpload"/>). A national indicator is set with no state picked; a
/// state-wise one per state (with no state picked its states' targets are shown, read only).
/// </summary>
public sealed partial class MisTargetsController
{
    /// <param name="Editable">Set here for the state picked (a national indicator with no state, a state-wise one with a state).</param>
    /// <param name="Split">The stored split ("Year", "Quarter" or "Month"); null when none is stored.</param>
    /// <param name="Values">The stored split's values (1, 4 or 12).</param>
    /// <param name="Year">The year's target (a state-wise indicator with no state picked: its states' targets together).</param>
    public sealed record GridRow(int IndicatorId, string Code, string Name, int GoalId, string GoalName, string Unit, string TargetScope, string Direction,
        string Aggregate, bool Editable, string? Split, IReadOnlyList<decimal>? Values, decimal? Year);

    public sealed record GridResponse(int FyStart, string StateCode, IReadOnlyList<GridRow> Rows);

    /// <param name="Values">Empty: the target is removed; else 1, 4 or 12 values (the request's split).</param>
    public sealed record GridRowRequest(int IndicatorId, List<decimal?>? Values);

    /// <param name="Rows">The rows changed on the page (at most <see cref="GridMaxRows"/>).</param>
    public sealed record GridRequest(int FyStart, string? StateCode, string? Split, List<GridRowRequest>? Rows);

    public const int GridMaxRows = 500;

    /// <summary>A state of the grid ("" = all India); the problem when it is not a state.</summary>
    internal static (string? State, string? Problem) GridState(string? raw)
    {
        if (Blank(raw) is not { } s) return ("", null);
        var code = MisMeasures.NormaliseState(s);
        return code.Length > 0 && StateMaster.ByCode.ContainsKey(code) ? (code, null) : (null, "Please choose the state from the list.");
    }

    /// <summary>The active indicators of the active goals, in the scorecard's order.</summary>
    internal static IReadOnlyList<(MisStore.IndicatorRow Indicator, MisStore.GoalRow Goal)> GridIndicators(MisStore.Definitions defs)
    {
        var goals = defs.Goals.Where(g => g.IsActive).ToDictionary(g => g.GoalId);
        return defs.Indicators.Where(i => i.IsActive && goals.ContainsKey(i.GoalId))
            .OrderBy(i => goals[i.GoalId].SortOrder).ThenBy(i => goals[i.GoalId].Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.SortOrder)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(i => (i, goals[i.GoalId])).ToList();
    }

    internal static IReadOnlyList<GridRow> GridRows(MisStore.Definitions defs, IReadOnlyList<MisStore.TargetRow> targets, string state)
    {
        var rows = new List<GridRow>();
        foreach (var (ind, goal) in GridIndicators(defs))
        {
            var aggregate = MisAggregates.Of(ind);
            var stateWise = ind.TargetScope == MisKinds.State;
            var editable = stateWise == (state.Length > 0);
            var mine = targets.Where(t => t.IndicatorId == ind.IndicatorId).ToList();
            string? split = null;
            IReadOnlyList<decimal>? values = null;
            decimal? year;
            if (stateWise && state.Length == 0)
                year = MisAggregates.OverStates(aggregate, StatesOf(mine.Where(t => t.StateCode.Length > 0)).Select(s => (decimal?)s.Year));
            else
            {
                var stored = StatesOf(mine.Where(t => t.StateCode == (stateWise ? state : ""))).FirstOrDefault();
                split = stored?.Split;
                values = stored?.Values;
                year = stored?.Year;
            }
            rows.Add(new GridRow(ind.IndicatorId, ind.Code, ind.Name, goal.GoalId, goal.Name, ind.Unit, ind.TargetScope, MisRag.Direction(ind.Direction),
                aggregate.ToString(), editable, split, values, year));
        }
        return rows;
    }

    /// <summary>GET api/staff/mis-targets/grid?fy=&amp;state=: every active indicator's target of the year for all India or a state.</summary>
    [HttpGet("grid")]
    public async Task<ActionResult<GridResponse>> Grid([FromQuery] int? fy, [FromQuery] string? state, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var fyStart = fy ?? MisPeriod.FyOf(Today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var (code, problem) = GridState(state);
        if (problem is not null) return this.Problem400(problem);
        var defs = await MisStore.DefinitionsAsync(db, ct);
        return new GridResponse(fyStart, code!, GridRows(defs, await MisStore.TargetsAsync(db, [fyStart], ct), code!));
    }

    /// <summary>The statement of a checked grid save (every row in one transaction); the problem when a row is not valid.</summary>
    internal static (string? Sql, int Rows, string? Problem) GridSql(GridRequest req, MisStore.Definitions defs)
    {
        if (req.FyStart is < 2000 or > 2100) return (null, 0, "Invalid financial year.");
        var (state, sp) = GridState(req.StateCode);
        if (sp is not null) return (null, 0, sp);
        var split = MisPeriod.Types.FirstOrDefault(t => string.Equals(t, Blank(req.Split), StringComparison.OrdinalIgnoreCase));
        if (split is null) return (null, 0, "Please choose the split: the year, its quarters or its months.");
        var rows = req.Rows ?? [];
        if (rows.Count == 0) return (null, 0, "Nothing to save: no target was changed.");
        if (rows.Count > GridMaxRows) return (null, 0, $"At most {GridMaxRows} rows can be saved at once.");
        if (rows.Select(r => r.IndicatorId).Distinct().Count() != rows.Count) return (null, 0, "An indicator is listed twice.");
        var indicators = GridIndicators(defs).ToDictionary(x => x.Indicator.IndicatorId, x => x.Indicator);
        var count = split switch { MisPeriod.Quarter => 4, MisPeriod.Month => 12, _ => 1 };
        var sql = new System.Text.StringBuilder("SET XACT_ABORT ON; BEGIN TRAN; ");
        foreach (var row in rows)
        {
            if (!indicators.TryGetValue(row.IndicatorId, out var ind)) return (null, 0, "An indicator of the grid is not active any more. Please reload the page.");
            var stateWise = ind.TargetScope == MisKinds.State;
            if (stateWise && state!.Length == 0) return (null, 0, $"{ind.Name}: its target is set per state. Please choose a state.");
            if (!stateWise && state!.Length > 0) return (null, 0, $"{ind.Name}: its target is national. Please set it with no state chosen.");
            var values = row.Values ?? [];
            if (values.Count != 0 && values.Count != count) return (null, 0, $"{ind.Name}: please enter {count} value(s).");
            if (values.Any(v => v is null || v < 0 || v > 999_999_999_999m || decimal.Round(v.Value, 2) != v))
                return (null, 0, $"{ind.Name}: please enter each target as a number of 0 or more, with at most 2 decimals.");
            sql.Append(TargetRowsSql(ind.IndicatorId, req.FyStart, state!, split, values.Select(v => v!.Value).ToList(), MisAggregates.Of(ind)));
        }
        return (sql.Append("COMMIT;").ToString(), rows.Count, null);
    }

    /// <summary>PUT api/staff/mis-targets/grid: the changed rows of the grid, all saved or none.</summary>
    [HttpPut("grid")]
    public async Task<ActionResult<MessageResponse>> SaveGrid(GridRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var (sql, count, problem) = GridSql(req, await MisStore.DefinitionsAsync(db, ct));
        if (problem is not null) return this.Problem400(problem);
        await db.ExecuteSqlAsync(sql!, new { By = ActorId }, ct);
        log.LogInformation("MIS targets grid {Fy} {State} ({Split}) saved by {By}: {Count} indicator(s)", req.FyStart, Blank(req.StateCode) ?? "national",
            req.Split, ActorId, count);
        return new MessageResponse(count == 1 ? "1 target saved." : $"{count} targets saved.");
    }

    // ------------------------------------------------------------------ targets Excel upload

    [HttpGet("targets-upload/template")]
    public async Task<IActionResult> TargetsTemplate([FromQuery] int? fy, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var fyStart = fy ?? MisPeriod.FyOf(Today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var defs = await MisStore.DefinitionsAsync(db, ct);
        return MisTargetUpload.Template(GridIndicators(defs).Select(x => x.Indicator).ToList(), await MisStore.TargetsAsync(db, [fyStart], ct), fyStart);
    }

    [HttpPost("targets-upload/check")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisTargetUpload.UploadCheck>> TargetsCheck(IFormFile? file, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var allowed = GridIndicators(await MisStore.DefinitionsAsync(db, ct)).Select(x => x.Indicator).ToList();
        var (rows, error) = await MisTargetUpload.CheckAsync(db, file, allowed, ct);
        return error is not null ? this.Problem400(error) : MisTargetUpload.Report(rows!);
    }

    [HttpPost("targets-upload/apply")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisTargetUpload.UploadApplied>> TargetsApply(IFormFile? file, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var allowed = GridIndicators(await MisStore.DefinitionsAsync(db, ct)).Select(x => x.Indicator).ToList();
        var (result, error) = await MisTargetUpload.ApplyAsync(db, file, allowed, ActorId, log, ct);
        return error is not null ? this.Problem400(error) : result!;
    }
}
