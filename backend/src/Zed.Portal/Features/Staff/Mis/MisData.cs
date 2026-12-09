using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Portal.Features.Documents;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): the figures of the MIS pages. The live counts of the system measures (read from the main,
/// consultancy and surveillance databases, <see cref="MisMeasures"/>) are kept a few minutes per range of months, as the TAT
/// dashboard keeps its cases; a frozen month comes from its snapshot (<see cref="MisFigures"/>).
/// </summary>
public sealed class MisData(IServiceProvider services, IMemoryCache cache, ILogger<MisData> log)
{
    /// <summary>
    /// The main database, where the MIS tables are: this portal's own on main; 2026-12-06, on the Consultancy portal (its Master Admin's
    /// MIS dashboard) the read-only connection to it (ConnectionStrings:Main). Null when that is not configured.
    /// </summary>
    public ISqlExecutor? Main => SystemDatabases.Open(services, PortalSystem.Main);

    /// <summary>The main database, or an error when it is not configured on this portal.</summary>
    public ISqlExecutor RequireMain() => Main ?? throw new InvalidOperationException("ConnectionStrings:Main is not configured: the MIS tables are in the main database.");

    public static readonly TimeSpan Keep = TimeSpan.FromMinutes(3);

    public ISqlExecutor? Open(MisDatabase database) => database switch
    {
        MisDatabase.Main => Main,
        MisDatabase.Consultancy => SystemDatabases.Open(services, PortalSystem.Consultancy),
        MisDatabase.Surveillance => SystemDatabases.Open(services, PortalSystem.Surveillance),
        _ => null,
    };

    /// <summary>The live counts of every measure from a month to a month (exclusive), kept <see cref="Keep"/> (<paramref name="fresh"/>: read again).</summary>
    public async Task<MisMeasures.Result> CountsAsync(DateTime from, DateTime to, bool fresh, CancellationToken ct)
    {
        var key = $"mis:counts:{from:yyyyMM}:{to:yyyyMM}";
        if (!fresh && cache.TryGetValue(key, out MisMeasures.Result? kept) && kept is not null) return kept;
        var result = await MisMeasures.ReadAsync(Open, MisMeasures.All, from, to, log, ct, ComputedAsync);
        cache.Set(key, result, Keep);
        return result;
    }

    /// <summary>
    /// 2026-12-09 (MIS improvements): the measures the portal computes. "Cases closed within TAT": the TAT dashboard's closed cases
    /// (the last 13 months, every module, read on the main portal only) that have an end-to-end TAT, by the month they closed and the
    /// unit's state: value = closed within it, base = closed. Elsewhere, or a module not readable now, it is unavailable.
    /// </summary>
    private async Task<IReadOnlyList<MisCount>?> ComputedAsync(MisMeasure measure, DateTime from, DateTime to, CancellationToken ct)
    {
        if (measure.Code != MisMeasures.TatWithin || services.GetRequiredService<PortalHost>().System != PortalSystem.Main) return null;
        if (services.GetService<Features.Staff.TatDashboard.TatDashboardData>() is not { } tat) return null;
        var set = await tat.GetAsync(false, ct);
        if (set.Unavailable.Count > 0) return null;
        return set.Cases.Where(c => !c.Open && c.ClosedWithin is not null && c.ClosedOn is { } on && on >= from && on < to)
            .GroupBy(c => (Month: MisPeriod.MonthStart(c.ClosedOn!.Value), State: c.StateCode ?? ""))
            .Select(g => new MisCount(g.Key.Month, g.Key.State, g.Count(c => c.ClosedWithin == true), g.Count()))
            .ToList();
    }

    /// <summary>The figures of some months (the frozen ones from their snapshots).</summary>
    public Task<MisFigures> FiguresAsync(IReadOnlyList<MisStore.IndicatorRow> indicators, IReadOnlyList<DateTime> months, DateTime today, bool fresh,
        CancellationToken ct) =>
        MisFigures.LoadAsync(RequireMain(), indicators, months, today, async (measures, from, to) =>
        {
            var all = await CountsAsync(from, to, fresh, ct);
            var codes = measures.Select(m => m.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new MisMeasures.Result(all.Counts.Where(kv => codes.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                all.Unavailable.Where(codes.Contains).ToList());
        }, log, ct);

    /// <summary>Forgets the kept counts (after a freeze, so the next page reads the snapshot and the live month again).</summary>
    public void Forget(DateTime from, DateTime to) => cache.Remove($"mis:counts:{from:yyyyMM}:{to:yyyyMM}");
}
