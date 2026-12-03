namespace Zed.Core.Mis;

/// <summary>RAG of a percentage of the target: green at or above the indicator's GreenAt, amber at or above AmberAt, red below.</summary>
public static class MisRag
{
    public const string Green = "green";
    public const string Amber = "amber";
    public const string Red = "red";

    public const decimal DefaultGreen = 100;
    public const decimal DefaultAmber = 80;

    public static string? Of(decimal? percent, decimal greenAt, decimal amberAt) =>
        percent is not { } p ? null : p >= greenAt ? Green : p >= amberAt ? Amber : Red;

    /// <summary>Achieved as a percentage of the target (one decimal); null without a positive target or an achieved number.</summary>
    public static decimal? Percent(decimal? achieved, decimal? target) =>
        achieved is { } a && target is > 0 ? decimal.Round(100m * a / target.Value, 1) : null;
}

/// <summary>
/// The targets of the indicators (dbo.MisTargets): the year's, its quarters' and months'. Without a quarter or month split the
/// year is spread evenly (a quarter a fourth, a month a twelfth; a month of a quarter split a third of its quarter). A national
/// indicator's target is its national row and is shown only to all-India viewers; a state indicator's national target is its
/// states' targets added up, and a state-scoped viewer's is the targets of its states.
/// </summary>
public sealed class MisTargetBook(IEnumerable<MisStore.TargetRow> rows)
{
    private readonly ILookup<(int Indicator, int Fy, string State), MisStore.TargetRow> byKey =
        rows.ToLookup(r => (r.IndicatorId, (int)r.FyStart, r.StateCode ?? ""));

    /// <summary>The target of one state ("" = national) for a period; null when none was set.</summary>
    public decimal? Of(int indicatorId, MisPeriod period, string state)
    {
        var rows = byKey[(indicatorId, period.FyStart, state)].ToList();
        if (rows.Count == 0) return null;
        decimal? Row(string type, int no) => rows.FirstOrDefault(r => r.PeriodType == type && r.PeriodNo == no)?.Target;
        var year = Row(MisPeriod.Year, 0);
        var quarters = rows.Any(r => r.PeriodType == MisPeriod.Quarter);
        var months = rows.Any(r => r.PeriodType == MisPeriod.Month);
        decimal? Quarter(int q) => Row(MisPeriod.Quarter, q)
            ?? (months ? Enumerable.Range(3 * (q - 1) + 1, 3).Sum(m => Row(MisPeriod.Month, m) ?? 0) : year / 4);
        decimal? Month(int m) => Row(MisPeriod.Month, m) ?? (quarters ? Quarter(MisPeriod.QuarterOf(m)) / 3 : year / 12);
        var value = period.Type switch
        {
            MisPeriod.Quarter => Quarter(period.No),
            MisPeriod.Month => Month(period.No),
            _ => year ?? (quarters ? Enumerable.Range(1, 4).Sum(q => Row(MisPeriod.Quarter, q) ?? 0) : null),
        };
        return value is { } v ? decimal.Round(v, 2) : null;
    }

    /// <summary>The states with a target in a financial year.</summary>
    public IEnumerable<string> States(int indicatorId, int fyStart) =>
        byKey.Where(g => g.Key.Indicator == indicatorId && g.Key.Fy == fyStart && g.Key.State.Length > 0).Select(g => g.Key.State);

    /// <summary>The target for the viewer's states (null = all India).</summary>
    public decimal? For(MisStore.IndicatorRow indicator, MisPeriod period, IReadOnlyCollection<string>? scope)
    {
        if (indicator.TargetScope != MisKinds.State) return scope is null ? Of(indicator.IndicatorId, period, "") : null;
        var states = States(indicator.IndicatorId, period.FyStart).Where(s => scope is null || scope.Contains(s)).ToList();
        var values = states.Select(s => Of(indicator.IndicatorId, period, s)).Where(v => v is not null).Select(v => v!.Value).ToList();
        return values.Count > 0 ? values.Sum() : null;
    }
}

/// <summary>One indicator on the scorecard.</summary>
public sealed record MisScoreRow(
    int IndicatorId, string Code, string Name, int GoalId, string GoalName, string Kind, string Unit, string? Measure, string TargetScope,
    int? OwnerId, string? OwnerName, decimal GreenAt, decimal AmberAt,
    decimal? Target, decimal? Achieved, decimal? Percent, string? Rag,
    IReadOnlyList<MisTrendPoint> Trend, decimal? Projected, decimal? ProjectedPercent, string? ProjectedRag, bool Frozen, bool Unavailable);

/// <summary>A month of an indicator's trend (null = nothing entered, or not reached yet).</summary>
public sealed record MisTrendPoint(DateTime Month, decimal? Achieved, bool Frozen);

/// <summary>A cell of the state heat-map.</summary>
public sealed record MisHeatCell(int IndicatorId, string StateCode, decimal? Achieved, decimal? Target, decimal? Percent, string? Rag);

/// <summary>
/// 2026-12-03 (approved MIS module): the scorecard of a period (indicator, owner, target, achieved, %, RAG, the month-by-month trend
/// and the projection at the current pace) and the state heat-map, for the viewer's states. Shared by the dashboard, its exports
/// and the monthly mail to the owners.
/// </summary>
public static class MisScorecard
{
    public static IReadOnlyList<MisScoreRow> Build(MisStore.Definitions defs, MisTargetBook targets, MisFigures figures, MisPeriod period,
        IReadOnlyCollection<string>? scope, DateTime today)
    {
        var goals = defs.Goals.ToDictionary(g => g.GoalId);
        var owners = defs.Owners.ToDictionary(o => o.OwnerId);
        var current = MisPeriod.MonthStart(today);
        var rows = new List<MisScoreRow>();
        foreach (var ind in defs.Indicators.Where(i => i.IsActive && goals.TryGetValue(i.GoalId, out var g) && g.IsActive)
                     .OrderBy(i => goals[i.GoalId].SortOrder).ThenBy(i => goals[i.GoalId].Name).ThenBy(i => i.SortOrder).ThenBy(i => i.Name))
        {
            var system = ind.Kind == MisKinds.System;
            var trend = period.Months.Select(m => m > current
                ? new MisTrendPoint(m, null, false)
                : new MisTrendPoint(m, figures[ind.IndicatorId, m].For(scope, system), figures[ind.IndicatorId, m].Frozen)).ToList();
            var reached = trend.Where(p => p.Month <= current).ToList();
            var known = reached.Where(p => p.Achieved is not null).ToList();
            decimal? achieved = reached.Count == 0 ? null : known.Count > 0 ? known.Sum(p => p.Achieved!.Value) : system ? 0 : null;
            var target = TargetOf(ind, targets, figures, period, scope);
            var percent = MisRag.Percent(achieved, target);
            var projected = Projection(period, today, achieved, system, known.Count);
            var projectedPercent = MisRag.Percent(projected, target);
            var owner = ind.OwnerId is { } oid && owners.TryGetValue(oid, out var o) ? o : null;
            rows.Add(new MisScoreRow(ind.IndicatorId, ind.Code, ind.Name, ind.GoalId, goals[ind.GoalId].Name, ind.Kind, ind.Unit, ind.Measure, ind.TargetScope,
                owner?.OwnerId, owner?.Name, ind.GreenAt, ind.AmberAt, target, achieved, percent, MisRag.Of(percent, ind.GreenAt, ind.AmberAt),
                trend, projected, projectedPercent, MisRag.Of(projectedPercent, ind.GreenAt, ind.AmberAt),
                reached.Count > 0 && reached.All(p => p.Frozen), system && figures.Unavailable.Contains(ind.Measure ?? "", StringComparer.OrdinalIgnoreCase)));
        }
        return rows;
    }

    /// <summary>The period's target; a single frozen month keeps the target frozen with it.</summary>
    private static decimal? TargetOf(MisStore.IndicatorRow ind, MisTargetBook targets, MisFigures figures, MisPeriod period, IReadOnlyCollection<string>? scope)
    {
        if (period.Type == MisPeriod.Month && figures[ind.IndicatorId, period.From] is { Frozen: true, FrozenTargets: { } frozen })
        {
            if (scope is null) return frozen.GetValueOrDefault("");
            if (ind.TargetScope != MisKinds.State) return null;
            var mine = frozen.Where(kv => kv.Key.Length > 0 && scope.Contains(kv.Key) && kv.Value is not null).Select(kv => kv.Value!.Value).ToList();
            return mine.Count > 0 ? mine.Sum() : null;
        }
        return targets.For(ind, period, scope);
    }

    /// <summary>
    /// What the current pace gives by the period's end (a linear run-rate): a system measure by the days gone, an owner-entered one
    /// by the months entered. A period that has ended keeps its achieved number; one not started has none.
    /// </summary>
    public static decimal? Projection(MisPeriod period, DateTime today, decimal? achieved, bool system, int monthsEntered)
    {
        if (achieved is not { } a) return null;
        var day = today.Date;
        if (day < period.From) return null;
        if (day >= period.To) return a;
        if (system)
        {
            var total = (period.To - period.From).TotalDays;
            var gone = (day - period.From).TotalDays + 1;
            return decimal.Round(a * (decimal)(total / gone), 0);
        }
        return monthsEntered == 0 ? null : decimal.Round(a / monthsEntered * period.Months.Count, 0);
    }

    /// <summary>The heat-map: each state (of the viewer's) by each indicator: achieved in the period, and the state's target when it has one.</summary>
    public static IReadOnlyList<MisHeatCell> Heat(MisStore.Definitions defs, MisTargetBook targets, MisFigures figures, MisPeriod period,
        IEnumerable<string> states, DateTime today)
    {
        var current = MisPeriod.MonthStart(today);
        var cells = new List<MisHeatCell>();
        var months = period.Months.Where(m => m <= current).ToList();
        foreach (var ind in defs.Indicators.Where(i => i.IsActive))
        {
            var system = ind.Kind == MisKinds.System;
            foreach (var state in states)
            {
                var values = months.Select(m => figures[ind.IndicatorId, m].For([state], system)).Where(v => v is not null).Select(v => v!.Value).ToList();
                decimal? achieved = values.Count > 0 ? values.Sum() : system && months.Count > 0 ? 0 : null;
                var target = ind.TargetScope == MisKinds.State ? targets.Of(ind.IndicatorId, period, state) : null;
                var percent = MisRag.Percent(achieved, target);
                cells.Add(new MisHeatCell(ind.IndicatorId, state, achieved, target, percent, MisRag.Of(percent, ind.GreenAt, ind.AmberAt)));
            }
        }
        return cells;
    }
}
