using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Mis;

/// <summary>An indicator's achieved number of one month: per state, and the national total.</summary>
/// <param name="States">Per normalised state code.</param>
/// <param name="Total">The national figure: every unit (a system measure, also those without a state), the national entry (an
/// owner-entered indicator; else its states added up), the frozen national value; null = nothing entered.</param>
/// <param name="Frozen">From the month's snapshot.</param>
/// <param name="FrozenTargets">The month's targets as frozen with it (per state, "" = national); null when not frozen.</param>
/// <param name="StateBases">2026-12-09: a ratio measure's denominators per state (<see cref="MisCount.Base"/>).</param>
/// <param name="BaseTotal">A ratio measure's national denominator.</param>
public sealed record MisCell(IReadOnlyDictionary<string, decimal> States, decimal? Total, bool Frozen, IReadOnlyDictionary<string, decimal?>? FrozenTargets = null,
    IReadOnlyDictionary<string, decimal>? StateBases = null, decimal? BaseTotal = null)
{
    /// <summary>A ratio's denominator for the user's states (null = all India); 0 when none.</summary>
    public decimal BaseFor(IReadOnlyCollection<string>? scope) =>
        scope is null ? BaseTotal ?? 0 : StateBases?.Where(kv => scope.Contains(kv.Key)).Sum(kv => kv.Value) ?? 0;

    public static readonly MisCell Empty = new(new Dictionary<string, decimal>(), null, false);

    /// <summary>
    /// The figure for the user's states (null = all India): the total, or the states added up. A system measure without any row
    /// counts 0; an owner-entered indicator without an entry for those states is null (not entered, or entered nationally only).
    /// </summary>
    public decimal? For(IReadOnlyCollection<string>? scope, bool system)
    {
        if (scope is null) return Total ?? (system ? 0 : null);
        var mine = States.Where(kv => scope.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        return mine.Count > 0 ? mine.Sum() : system ? 0 : null;
    }
}

/// <summary>
/// 2026-12-03 (approved MIS module): the achieved numbers of the indicators for a range of months. A month with a snapshot
/// (dbo.MisSnapshots) is read from it, so a report of a past month never changes; the other months (the current one, and a past
/// month not frozen yet) are counted live: the system measures from the three databases (<see cref="MisMeasures"/>), the
/// owner-entered ones from dbo.MisEntries. An indicator added after a month was frozen is counted live for that month.
/// </summary>
public sealed class MisFigures
{
    private readonly Dictionary<(int Indicator, DateTime Month), MisCell> cells = new();

    /// <summary>Measures whose database could not be read now (codes).</summary>
    public IReadOnlyList<string> Unavailable { get; private set; } = [];

    /// <summary>The frozen months among those read.</summary>
    public IReadOnlySet<DateTime> FrozenMonths { get; private set; } = new HashSet<DateTime>();

    public MisCell this[int indicatorId, DateTime month] => cells.GetValueOrDefault((indicatorId, month.Date)) ?? MisCell.Empty;

    /// <summary>Every state code that has a figure.</summary>
    public IEnumerable<string> States => cells.Values.SelectMany(c => c.States.Keys).Where(s => s.Length > 0).Distinct();

    /// <summary>2026-12-25: the figures of two sets of indicators as one.</summary>
    public MisFigures With(MisFigures other)
    {
        var all = new MisFigures { Unavailable = Unavailable.Union(other.Unavailable, StringComparer.OrdinalIgnoreCase).ToList(), FrozenMonths = FrozenMonths.Union(other.FrozenMonths).ToHashSet() };
        foreach (var (key, cell) in cells.Concat(other.cells)) all.cells[key] = cell;
        return all;
    }

    /// <param name="snapshots">2026-12-25: false = every month counted live (a part of the units: a snapshot has the whole programme's).</param>
    /// <param name="live">The live counts of the system measures from a month (inclusive) to a month (exclusive) (the portal keeps them a few minutes).</param>
    public static async Task<MisFigures> LoadAsync(ISqlExecutor main, IReadOnlyList<MisStore.IndicatorRow> indicators, IReadOnlyList<DateTime> months,
        DateTime today, Func<IReadOnlyList<MisMeasure>, DateTime, DateTime, Task<MisMeasures.Result>> live, ILogger log, CancellationToken ct, bool snapshots = true)
    {
        var wanted = months.Select(m => MisPeriod.MonthStart(m)).Where(m => m <= MisPeriod.MonthStart(today)).Distinct().Order().ToList();
        var figures = new MisFigures();
        if (wanted.Count == 0 || indicators.Count == 0) return figures;
        var from = wanted[0];
        var to = wanted[^1].AddMonths(1);

        var taken = snapshots ? (await MisStore.SnapshotsAsync(main, log, ct)).Where(s => wanted.Contains(s.MonthStart.Date)).ToList() : [];
        var frozen = taken.Select(s => s.MonthStart.Date).ToHashSet();
        var values = taken.Count == 0 ? [] : await main.QuerySqlAsync<MisStore.SnapshotValueRow>(MisStore.SnapshotValuesSql, new { From = from, To = to }, ct);
        var monthOf = taken.ToDictionary(s => s.SnapshotId, s => s.MonthStart.Date);
        foreach (var g in values.GroupBy(v => (v.IndicatorId, Month: monthOf.GetValueOrDefault(v.SnapshotId))))
        {
            if (g.Key.Month == default) continue;
            var states = g.Where(v => v.StateCode.Length > 0).ToDictionary(v => v.StateCode, v => v.Achieved);
            var national = g.FirstOrDefault(v => v.StateCode.Length == 0);
            var bases = g.Where(v => v.StateCode.Length > 0 && v.Base is not null).ToDictionary(v => v.StateCode, v => v.Base!.Value);
            figures.cells[(g.Key.IndicatorId, g.Key.Month)] = new MisCell(states, national?.Achieved, true, g.ToDictionary(v => v.StateCode, v => v.Target),
                bases, national?.Base);
        }

        // What is counted live: per indicator, its months without a frozen value.
        var liveNeeds = indicators.SelectMany(i => wanted.Where(m => !figures.cells.ContainsKey((i.IndicatorId, m))).Select(m => (Indicator: i, Month: m))).ToList();
        var unavailable = new List<string>();
        if (liveNeeds.Count > 0)
        {
            var liveFrom = liveNeeds.Min(n => n.Month);
            var liveTo = liveNeeds.Max(n => n.Month).AddMonths(1);
            var measures = liveNeeds.Where(n => n.Indicator.Kind == MisKinds.System).Select(n => MisMeasures.Find(n.Indicator.Measure))
                .Where(m => m is not null).Select(m => m!).DistinctBy(m => m.Code).ToList();
            var counted = measures.Count == 0 ? new MisMeasures.Result(new Dictionary<string, IReadOnlyList<MisCount>>(), []) : await live(measures, liveFrom, liveTo);
            unavailable.AddRange(counted.Unavailable);
            var entries = liveNeeds.Any(n => n.Indicator.Kind == MisKinds.Owner)
                ? await main.QuerySqlAsync<MisStore.EntryRow>(MisStore.EntriesSql, new { From = liveFrom, To = liveTo }, ct)
                : [];
            foreach (var (ind, month) in liveNeeds)
                figures.cells[(ind.IndicatorId, month)] = ind.Kind == MisKinds.System
                    ? SystemCell(counted.Counts.GetValueOrDefault(ind.Measure ?? "") ?? [], month)
                    : OwnerCell(entries.Where(e => e.IndicatorId == ind.IndicatorId && e.MonthStart.Date == month));
        }
        figures.Unavailable = unavailable;
        figures.FrozenMonths = frozen;
        return figures;
    }

    /// <summary>A measure's month: per state, and every row (those without a state too) as the national figure.</summary>
    public static MisCell SystemCell(IEnumerable<MisCount> counts, DateTime month)
    {
        var mine = counts.Where(c => c.MonthStart.Date == month.Date).ToList();
        var byState = mine.Where(c => c.StateCode.Length > 0).GroupBy(c => c.StateCode).ToList();
        var states = byState.ToDictionary(g => g.Key, g => g.Sum(c => c.Value));
        var bases = byState.ToDictionary(g => g.Key, g => g.Sum(c => c.Base));
        return new MisCell(states, mine.Sum(c => c.Value), false, null, bases, mine.Sum(c => c.Base));
    }

    /// <summary>An owner-entered month: per state, and the national entry (else the states added up; none entered = null).</summary>
    public static MisCell OwnerCell(IEnumerable<MisStore.EntryRow> entries)
    {
        var list = entries.ToList();
        var states = list.Where(e => e.StateCode.Length > 0).GroupBy(e => e.StateCode).ToDictionary(g => g.Key, g => g.Sum(e => e.Achieved));
        var national = list.FirstOrDefault(e => e.StateCode.Length == 0)?.Achieved ?? (states.Count > 0 ? states.Values.Sum() : null);
        return new MisCell(states, national, false);
    }

    /// <summary>For tests and the snapshot: figures from cells.</summary>
    public static MisFigures Of(IEnumerable<((int Indicator, DateTime Month) Key, MisCell Cell)> all, IEnumerable<string>? unavailable = null)
    {
        var f = new MisFigures { Unavailable = (unavailable ?? []).ToList() };
        foreach (var (key, cell) in all) f.cells[(key.Indicator, key.Month.Date)] = cell;
        return f;
    }
}

public static class MisKinds
{
    public const string System = "System";
    public const string Owner = "Owner";
    public const string National = "National";
    public const string State = "State";
}
