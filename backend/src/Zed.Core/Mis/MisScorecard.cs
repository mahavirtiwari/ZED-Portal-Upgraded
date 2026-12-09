namespace Zed.Core.Mis;

/// <summary>
/// RAG of a percentage of the target. Higher is better: green at or above the indicator's GreenAt, amber at or above AmberAt, red
/// below. 2026-12-09 (migration 0155), lower is better (NC raised, rejections, expenditure, days, cases pending): green at or under
/// GreenAt, amber up to AmberAt, red beyond.
/// </summary>
public static class MisRag
{
    public const string Green = "green";
    public const string Amber = "amber";
    public const string Red = "red";

    public const string Higher = "Higher";
    public const string Lower = "Lower";

    public const decimal DefaultGreen = 100;
    public const decimal DefaultAmber = 80;

    /// <summary>The starting amber limit of a lower-is-better indicator (20 % above the target).</summary>
    public const decimal DefaultLowerAmber = 120;

    public static string? Of(decimal? percent, decimal greenAt, decimal amberAt, string? direction = Higher) =>
        percent is not { } p ? null
        : direction == Lower ? (p <= greenAt ? Green : p <= amberAt ? Amber : Red)
        : p >= greenAt ? Green : p >= amberAt ? Amber : Red;

    /// <summary>
    /// The RAG of an achieved number against a target: by the percentage, and for a lower-is-better indicator with a target of 0
    /// (none wanted) green at 0 and red above it.
    /// </summary>
    public static string? Of(decimal? achieved, decimal? target, decimal greenAt, decimal amberAt, string? direction)
    {
        if (direction == Lower && target == 0 && achieved is { } a) return a <= 0 ? Green : Red;
        return Of(Percent(achieved, target), greenAt, amberAt, direction);
    }

    /// <summary>A direction as stored ("Lower" or else "Higher").</summary>
    public static string Direction(string? value) => string.Equals(value?.Trim(), Lower, StringComparison.OrdinalIgnoreCase) ? Lower : Higher;

    /// <summary>Achieved as a percentage of the target (one decimal); null without a positive target or an achieved number.</summary>
    public static decimal? Percent(decimal? achieved, decimal? target) =>
        achieved is { } a && target is > 0 ? decimal.Round(100m * a / target.Value, 1) : null;
}

/// <summary>
/// 2026-12-09 (MIS improvements): how an indicator's months add up (<see cref="MisAggregation"/>): a system indicator by its
/// measure, an owner-entered one always a total. A ratio's month and period values are Σ value ÷ Σ base × scale (null without a
/// base); a level's period value is its last month's.
/// </summary>
public static class MisAggregates
{
    public static MisAggregation Of(MisStore.IndicatorRow ind) =>
        ind.Kind == MisKinds.System ? MisMeasures.Find(ind.Measure)?.Aggregate ?? MisAggregation.Sum : MisAggregation.Sum;

    private static decimal ScaleOf(MisStore.IndicatorRow ind) => MisMeasures.Find(ind.Measure)?.Scale ?? 1;

    private static decimal? Ratio(MisStore.IndicatorRow ind, decimal value, decimal @base) =>
        @base > 0 ? decimal.Round(ScaleOf(ind) * value / @base, 2) : null;

    /// <summary>One month's figure for the user's states (null = all India).</summary>
    public static decimal? Month(MisStore.IndicatorRow ind, MisCell cell, IReadOnlyCollection<string>? scope)
    {
        var value = cell.For(scope, ind.Kind == MisKinds.System);
        return Of(ind) == MisAggregation.Ratio ? value is { } v ? Ratio(ind, v, cell.BaseFor(scope)) : null : value;
    }

    /// <summary>The figure of some months (in order; those reached only): a total, a ratio over them, or the last month's level.</summary>
    public static decimal? Over(MisStore.IndicatorRow ind, IReadOnlyList<MisCell> cells, IReadOnlyCollection<string>? scope)
    {
        if (cells.Count == 0) return null;
        var system = ind.Kind == MisKinds.System;
        switch (Of(ind))
        {
            case MisAggregation.Latest:
                return cells[^1].For(scope, system);
            case MisAggregation.Ratio:
                return Ratio(ind, cells.Sum(c => c.For(scope, system) ?? 0), cells.Sum(c => c.BaseFor(scope)));
            default:
                var known = cells.Select(c => c.For(scope, system)).Where(v => v is not null).Select(v => v!.Value).ToList();
                return known.Count > 0 ? known.Sum() : system ? 0 : null;
        }
    }

    /// <summary>Targets of consecutive periods as one (a year of its quarters): added up, averaged (a ratio) or the last (a level).</summary>
    public static decimal? OverTime(MisAggregation aggregate, IEnumerable<decimal?> targets)
    {
        var list = targets.Where(t => t is not null).Select(t => t!.Value).ToList();
        if (list.Count == 0) return null;
        return aggregate switch
        {
            MisAggregation.Ratio => decimal.Round(list.Average(), 2),
            MisAggregation.Latest => list[^1],
            _ => list.Sum(),
        };
    }

    /// <summary>Targets of several states as one: averaged for a ratio (a share or an average), else added up.</summary>
    public static decimal? OverStates(MisAggregation aggregate, IEnumerable<decimal?> targets)
    {
        var list = targets.Where(t => t is not null).Select(t => t!.Value).ToList();
        if (list.Count == 0) return null;
        return aggregate == MisAggregation.Ratio ? decimal.Round(list.Average(), 2) : list.Sum();
    }
}

/// <summary>
/// The targets of the indicators (dbo.MisTargets): the year's, its quarters' and months'. Without a quarter or month split the
/// year is spread evenly (a quarter a fourth, a month a twelfth; a month of a quarter split a third of its quarter). A national
/// indicator's target is its national row and is shown only to all-India viewers; a state indicator's national target is its
/// states' targets added up, and a state-scoped viewer's is the targets of its states. 2026-12-09: a ratio's or a level's target
/// is not divided (each quarter and month has the year's target) and its states' targets are averaged (a ratio).
/// </summary>
public sealed class MisTargetBook(IEnumerable<MisStore.TargetRow> rows, IEnumerable<MisStore.IndicatorRow>? indicators = null)
{
    private readonly ILookup<(int Indicator, int Fy, string State), MisStore.TargetRow> byKey =
        rows.ToLookup(r => (r.IndicatorId, (int)r.FyStart, r.StateCode ?? ""));

    private readonly Dictionary<int, MisAggregation> aggregates =
        (indicators ?? []).GroupBy(i => i.IndicatorId).ToDictionary(g => g.Key, g => MisAggregates.Of(g.First()));

    public MisAggregation AggregateOf(int indicatorId) => aggregates.GetValueOrDefault(indicatorId, MisAggregation.Sum);

    /// <summary>The target of one state ("" = national) for a period; null when none was set.</summary>
    public decimal? Of(int indicatorId, MisPeriod period, string state)
    {
        var rows = byKey[(indicatorId, period.FyStart, state)].ToList();
        if (rows.Count == 0) return null;
        var aggregate = AggregateOf(indicatorId);
        var sum = aggregate == MisAggregation.Sum;
        decimal? Row(string type, int no) => rows.FirstOrDefault(r => r.PeriodType == type && r.PeriodNo == no)?.Target;
        var year = Row(MisPeriod.Year, 0);
        var quarters = rows.Any(r => r.PeriodType == MisPeriod.Quarter);
        var months = rows.Any(r => r.PeriodType == MisPeriod.Month);
        decimal? Quarter(int q) => Row(MisPeriod.Quarter, q)
            ?? (months
                ? sum ? Enumerable.Range(3 * (q - 1) + 1, 3).Sum(m => Row(MisPeriod.Month, m) ?? 0)
                      : MisAggregates.OverTime(aggregate, Enumerable.Range(3 * (q - 1) + 1, 3).Select(m => Row(MisPeriod.Month, m)))
                : sum ? year / 4 : year);
        decimal? Month(int m) => Row(MisPeriod.Month, m)
            ?? (quarters ? sum ? Quarter(MisPeriod.QuarterOf(m)) / 3 : Quarter(MisPeriod.QuarterOf(m)) : sum ? year / 12 : year);
        var value = period.Type switch
        {
            MisPeriod.Quarter => Quarter(period.No),
            MisPeriod.Month => Month(period.No),
            _ => year ?? (quarters
                ? sum ? Enumerable.Range(1, 4).Sum(q => Row(MisPeriod.Quarter, q) ?? 0) : MisAggregates.OverTime(aggregate, Enumerable.Range(1, 4).Select(q => Row(MisPeriod.Quarter, q)))
                : null),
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
        return MisAggregates.OverStates(MisAggregates.Of(indicator), states.Select(s => Of(indicator.IndicatorId, period, s)));
    }
}

/// <summary>One indicator on the scorecard.</summary>
public sealed record MisScoreRow(
    int IndicatorId, string Code, string Name, int GoalId, string GoalName, string Kind, string Unit, string? Measure, string TargetScope,
    int? OwnerId, string? OwnerName, decimal GreenAt, decimal AmberAt,
    decimal? Target, decimal? Achieved, decimal? Percent, string? Rag,
    IReadOnlyList<MisTrendPoint> Trend, decimal? Projected, decimal? ProjectedPercent, string? ProjectedRag, bool Frozen, bool Unavailable,
    string Direction = MisRag.Higher, string Aggregate = nameof(MisAggregation.Sum));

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
            var aggregate = MisAggregates.Of(ind);
            var direction = MisRag.Direction(ind.Direction);
            var trend = period.Months.Select(m => m > current
                ? new MisTrendPoint(m, null, false)
                : new MisTrendPoint(m, MisAggregates.Month(ind, figures[ind.IndicatorId, m], scope), figures[ind.IndicatorId, m].Frozen)).ToList();
            var reached = trend.Where(p => p.Month <= current).ToList();
            var known = reached.Where(p => p.Achieved is not null).ToList();
            var achieved = MisAggregates.Over(ind, reached.Select(p => figures[ind.IndicatorId, p.Month]).ToList(), scope);
            var target = TargetOf(ind, targets, figures, period, scope);
            var percent = MisRag.Percent(achieved, target);
            var projected = aggregate == MisAggregation.Sum ? Projection(period, today, achieved, system, known.Count)
                : today.Date < period.From ? null : achieved;
            var projectedPercent = MisRag.Percent(projected, target);
            var owner = ind.OwnerId is { } oid && owners.TryGetValue(oid, out var o) ? o : null;
            rows.Add(new MisScoreRow(ind.IndicatorId, ind.Code, ind.Name, ind.GoalId, goals[ind.GoalId].Name, ind.Kind, ind.Unit, ind.Measure, ind.TargetScope,
                owner?.OwnerId, owner?.Name, ind.GreenAt, ind.AmberAt, target, achieved, percent, MisRag.Of(achieved, target, ind.GreenAt, ind.AmberAt, direction),
                trend, projected, projectedPercent, MisRag.Of(projected, target, ind.GreenAt, ind.AmberAt, direction),
                reached.Count > 0 && reached.All(p => p.Frozen), system && figures.Unavailable.Contains(ind.Measure ?? "", StringComparer.OrdinalIgnoreCase),
                direction, aggregate.ToString()));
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
            return MisAggregates.OverStates(MisAggregates.Of(ind), frozen.Where(kv => kv.Key.Length > 0 && scope.Contains(kv.Key)).Select(kv => kv.Value));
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
            var direction = MisRag.Direction(ind.Direction);
            var monthCells = months.Select(m => figures[ind.IndicatorId, m]).ToList();
            foreach (var state in states)
            {
                var achieved = MisAggregates.Over(ind, monthCells, [state]);
                var target = ind.TargetScope == MisKinds.State ? targets.Of(ind.IndicatorId, period, state) : null;
                var percent = MisRag.Percent(achieved, target);
                cells.Add(new MisHeatCell(ind.IndicatorId, state, achieved, target, percent, MisRag.Of(achieved, target, ind.GreenAt, ind.AmberAt, direction)));
            }
        }
        return cells;
    }
}
