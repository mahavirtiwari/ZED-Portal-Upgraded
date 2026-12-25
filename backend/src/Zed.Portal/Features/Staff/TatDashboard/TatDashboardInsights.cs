using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.Neft;
using Bands = Zed.Portal.Features.Staff.TatDashboard.TatAgencyBands.Bands;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (TAT console views, after the product owner's sample "ZED TAT Console"): the historical side of the TAT dashboard,
/// computed live from the kept cases (<see cref="TatDashboardData"/>) and the Admin's TAT rules, never from an uploaded sheet:
/// <list type="bullet">
/// <item><b>Areas of concern</b>: flagged automatically, red = act, amber = watch, green = on track (<see cref="Concerns"/>).</item>
/// <item><b>Completed-step performance</b>: per timed status and relation, average days against the TAT days, finished in time
/// against late, % late and a verdict (<see cref="StepRow"/>).</item>
/// <item><b>Stage review</b>: one status or relation in detail, with its duration histogram and the worst agencies at it
/// (<see cref="Stage"/>), and the <b>agency risk ranking</b> in the Admin's bands (<see cref="TatAgencyBands"/>).</item>
/// </list>
/// The page's owner filter is about who holds an open case now, so it does not narrow these views; the user's states, the module,
/// level, state and dates do.
/// </summary>
public static class TatDashboardInsights
{
    public const string Red = "red";
    public const string Amber = "amber";
    public const string Green = "green";

    public const string OnTime = "on-time";
    public const string SomeDelays = "some-delays";
    public const string MostlyLate = "mostly-late";
    public const string NoTat = "no-tat";

    /// <summary>A status or relation with more of its steps finished late than this (%) is an area of concern (amber).</summary>
    public const double LateShareWatch = 25;
    /// <summary>... and red from this share (%), as "Mostly late".</summary>
    public const double LateShareAct = 50;
    /// <summary>"Mostly on time" up to this share (%) of late steps.</summary>
    public const double OnTimeUpTo = 20;
    /// <summary>Fewest finished steps for a status or relation to be judged (fewer: listed, not flagged).</summary>
    public const int MinSteps = 5;
    /// <summary>An open case allotted this many days ago with no site assessment yet is a concern.</summary>
    public const int NoSiteDays = 90;
    /// <summary>States with fewer certified cases are not compared for allotment to certificate.</summary>
    public const int MinCertified = 10;
    public const int TopStates = 3;
    public const int TopAgencies = 5;
    /// <summary>The worst agencies the stage review lists.</summary>
    public const int StageAgencies = 12;
    public const int HistogramBins = 10;

    public const string KindLateStage = "late-stage";
    public const string KindAgencyBreach = "agency-breach";
    /// <summary>Names hidden: the breaching agencies counted, not named.</summary>
    public const string KindAgenciesBreach = "agencies-breach";
    public const string KindNoSite = "no-site";
    public const string KindNoSiteHidden = "no-site-all";
    public const string KindSlowState = "slow-state";
    public const string KindPendingState = "pending-state";
    public const string KindTrend = "trend";
    public const string KindClear = "clear";

    /// <summary>One flagged area. What the numbers mean depends on <see cref="Kind"/> (the page words each kind).</summary>
    /// <param name="Tone"><see cref="Red"/>, <see cref="Amber"/> or <see cref="Green"/>.</param>
    /// <param name="Subject">The status / relation, agency or state name; the quarter's first month (trend).</param>
    /// <param name="SubjectId">The stage key, the agency id (null when names are hidden), the state code; the previous quarter (trend).</param>
    /// <param name="Compare">The all-India average (slow state); the previous quarter's on-time % (trend).</param>
    public sealed record Concern(string Kind, string Tone, string? Module, string? Subject, string? SubjectId, int Count, int Total, double? Percent,
        double? Days, double? Compare, string? StageKind = null);

    /// <param name="Steps">Finished steps (with or without a TAT).</param>
    /// <param name="TatDays">The TAT days (their average when it differs by level); null = no TAT set.</param>
    /// <param name="LatePercent">Of the finished steps that have a TAT.</param>
    public sealed record StepRow(string Module, string Kind, string Key, string Name, int Steps, int Within, int Late, double AverageDays, double? TatDays,
        double? LatePercent, string Verdict);

    public sealed record StageOption(string Module, string Kind, string Key, string Name);

    /// <param name="Id">Null when names are hidden.</param>
    /// <param name="Checks">Stage checks with a TAT: finished ones and running ones already past it.</param>
    /// <param name="Breaching">Finished late or running past the TAT.</param>
    /// <param name="AverageDays">Of its finished steps.</param>
    public sealed record AgencyRow(string Module, string? Id, string? Name, int Checks, int Within, int Breaching, double? BreachPercent, string Band,
        double? AverageDays);

    /// <summary>The fixed limits of the concerns, for the page's wording.</summary>
    public sealed record Limits(double LateShare, int MinSteps, int NoSiteDays, int MinCertified);

    public sealed record Insights(IReadOnlyList<Concern> Concerns, IReadOnlyList<StepRow> Steps, IReadOnlyList<StageOption> Stages,
        IReadOnlyList<AgencyRow> Agencies, Bands Bands, Limits Limits)
    {
        /// <summary>2026-12-15 (approved TAT dashboard v3): the organisation scorecards (<see cref="TatDashboardPeople.Organisations"/>).</summary>
        public IReadOnlyList<TatDashboardPeople.OrgCard> Organisations { get; init; } = [];

        /// <summary>2026-12-15: the people on the cases (<see cref="TatDashboardPeople.People"/>); none when names are hidden.</summary>
        public IReadOnlyList<TatDashboardPeople.PersonRow> People { get; init; } = [];
    }

    /// <param name="To">Null for the last bin ("and more").</param>
    /// <param name="Over">The bin starts at or after the TAT.</param>
    public sealed record Bin(double From, double? To, int Count, bool Over);

    /// <param name="Within">Finished within the TAT.</param>
    /// <param name="Breaching">Finished late, or still running past the TAT.</param>
    /// <param name="Running">Still running, within the TAT so far.</param>
    public sealed record StageReview(string Module, string Kind, string Key, string Name, double? TatDays, int? TatMin, int? TatMax, int Completed,
        double? AverageDays, double? LongestDays, int Within, int Breaching, int Running, double BinWidth, IReadOnlyList<Bin> Histogram,
        IReadOnlyList<AgencyRow> Agencies);

    private static readonly IReadOnlyList<string> ModuleOrder = TatDashboardData.Modules;

    private static double? Percent(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    private static double? Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }

    /// <summary>The cases these views read: the page's filters without the owner (who holds an open case now).</summary>
    public static List<TatDashboardCase> CasesOf(TatDashboardSet set, TatDashboardFilter filter) =>
        set.Cases.Where((filter with { Owner = null }).Matches).ToList();

    private static IEnumerable<(TatDashboardCase Case, TatDashboardStep Step)> Steps(IEnumerable<TatDashboardCase> cases) =>
        cases.SelectMany(c => (c.Steps ?? []).Select(s => (c, s)));

    private static (string Module, string Kind, string Key) StageOf(TatDashboardCase c, TatDashboardStep s) =>
        (c.Module, s.Kind, s.Key.ToUpperInvariant());

    private static int KindOrder(string kind) => kind == TatDashboardStep.StatusKind ? 0 : 1;

    public static string VerdictOf(double? latePercent) => latePercent switch
    {
        null => NoTat,
        <= OnTimeUpTo => OnTime,
        >= LateShareAct => MostlyLate,
        _ => SomeDelays,
    };

    public static Insights Build(TatDashboardSet set, TatDashboardFilter filter, Bands bands, bool hideNames, DateTime now)
    {
        var cases = CasesOf(set, filter);
        var all = Steps(cases).ToList();

        var steps = all.Where(x => x.Step.Done).GroupBy(x => StageOf(x.Case, x.Step))
            .OrderBy(g => ModuleOrder.ToList().IndexOf(g.Key.Module)).ThenBy(g => KindOrder(g.Key.Kind)).ThenBy(g => g.Min(x => x.Step.Order))
            .Select(g =>
            {
                var late = g.Count(x => x.Step.Late);
                var within = g.Count(x => x.Step.TatDays is not null && !x.Step.Late);
                var pct = Percent(late, late + within);
                return new StepRow(g.Key.Module, g.Key.Kind, g.First().Step.Key, g.First().Step.Name, g.Count(), within, late,
                    Average(g.Select(x => x.Step.Days)) ?? 0, Average(g.Where(x => x.Step.TatDays is not null).Select(x => (double)x.Step.TatDays!.Value)), pct,
                    VerdictOf(pct));
            }).ToList();

        var stages = all.GroupBy(x => StageOf(x.Case, x.Step))
            .OrderBy(g => ModuleOrder.ToList().IndexOf(g.Key.Module)).ThenBy(g => KindOrder(g.Key.Kind)).ThenBy(g => g.Min(x => x.Step.Order))
            .Select(g => new StageOption(g.Key.Module, g.Key.Kind, g.First().Step.Key, g.First().Step.Name)).ToList();

        var agencies = Agencies(all, bands, hideNames);
        var named = Agencies(all, bands, false);
        var concerns = Concerns(cases, steps, named, bands, hideNames, now);
        return new Insights(concerns, steps, stages, agencies, bands, new Limits(LateShareWatch, MinSteps, NoSiteDays, MinCertified))
        {
            Organisations = TatDashboardPeople.Organisations(cases, named, bands, hideNames),
            People = TatDashboardPeople.People(cases, bands, hideNames, now),
        };
    }

    /// <summary>
    /// The agencies ranked by their stage checks (a stage with a TAT, finished or running past it, that the agency is answerable for;
    /// the unit's own reply time is not counted): worst band first, then the highest breach share. Public so that the Ratings module
    /// can rank agencies the same way.
    /// </summary>
    public static IReadOnlyList<AgencyRow> Agencies(IEnumerable<(TatDashboardCase Case, TatDashboardStep Step)> steps, Bands bands, bool hideNames)
    {
        var order = TatAgencyBands.All.ToList();
        return steps.Where(x => x.Step.AgencyHeld && x.Step.AgencyId is not null && x.Step.TatDays is not null && (x.Step.Done || x.Step.Late))
            .GroupBy(x => (x.Case.Module, Id: x.Step.AgencyId!.ToUpperInvariant()))
            .Select(g => Row(g.Key.Module, g.First().Step.AgencyId, g.Select(x => x.Step.AgencyName).FirstOrDefault(n => n is not null), g.Select(x => x.Step).ToList(),
                bands, hideNames))
            .OrderBy(a => order.IndexOf(a.Band)).ThenByDescending(a => a.BreachPercent ?? 0).ThenByDescending(a => a.Checks)
            .ThenBy(a => a.Name ?? a.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static AgencyRow Row(string module, string? id, string? name, IReadOnlyCollection<TatDashboardStep> checks, Bands bands, bool hideNames)
    {
        var breaching = checks.Count(s => s.Late);
        return new AgencyRow(module, hideNames ? null : id, hideNames ? null : name, checks.Count, checks.Count - breaching, breaching,
            Percent(breaching, checks.Count), bands.Of(checks.Count, breaching), Average(checks.Where(s => s.Done).Select(s => s.Days)));
    }

    // ------------------------------------------------------------------ areas of concern

    private static string? StateKey(TatDashboardCase c) =>
        NeftController.NormaliseState(c.StateCode) ?? (string.IsNullOrWhiteSpace(c.StateName) ? null : c.StateName.Trim().ToUpperInvariant());

    private static string StateName(string key, TatDashboardCase sample) =>
        DashboardFilters.States.TryGetValue(key, out var n) ? n : sample.StateName?.Trim() ?? key;

    /// <summary>The first day of the calendar quarter of <paramref name="d"/>.</summary>
    public static DateTime QuarterOf(DateTime d) => new(d.Year, (d.Month - 1) / 3 * 3 + 1, 1);

    private static string Month(DateTime d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    internal static IReadOnlyList<Concern> Concerns(List<TatDashboardCase> cases, IReadOnlyList<StepRow> steps, IReadOnlyList<AgencyRow> agencies,
        Bands bands, bool hideNames, DateTime now)
    {
        var list = new List<Concern>();

        // Statuses and relations where more than a quarter of the finished steps were late.
        foreach (var s in steps.Where(s => s.Within + s.Late >= MinSteps && s.LatePercent > LateShareWatch).OrderByDescending(s => s.LatePercent))
            list.Add(new Concern(KindLateStage, s.LatePercent >= LateShareAct ? Red : Amber, s.Module, s.Name, s.Key, s.Late, s.Within + s.Late, s.LatePercent,
                s.AverageDays, s.TatDays, s.Kind));

        // Agencies in the Admin's "Breaching" band.
        var breaching = agencies.Where(a => a.Band == TatAgencyBands.Breaching).ToList();
        if (hideNames)
        {
            if (breaching.Count > 0)
                list.Add(new Concern(KindAgenciesBreach, Red, null, null, null, breaching.Count, agencies.Count(a => a.Band != TatAgencyBands.LowVolume),
                    null, null, bands.BreachingFrom));
        }
        else
        {
            foreach (var a in breaching.Take(TopAgencies))
                list.Add(new Concern(KindAgencyBreach, Red, a.Module, a.Name ?? a.Id, a.Id, a.Breaching, a.Checks, a.BreachPercent, null, bands.BreachingFrom));
        }

        // Open cases allotted over 90 days ago with no site assessment yet (levels with a site assessment), by agency.
        var since = now.AddDays(-NoSiteDays);
        var waiting = cases.Where(c => c.Open && c.Module is TatDashboardData.Assessment or TatDashboardData.Surveillance && !c.SiteStarted
                && c.AllottedOn is { } on && on <= since && c.AgencyId is not null
                && LevelRegistry.Find(c.Level)?.AssessmentMode == LevelRegistry.Site)
            .GroupBy(c => (c.Module, Id: c.AgencyId!.ToUpperInvariant())).OrderByDescending(g => g.Count()).ToList();
        if (hideNames)
        {
            var total = waiting.Sum(g => g.Count());
            if (total > 0) list.Add(new Concern(KindNoSiteHidden, total >= 10 ? Red : Amber, null, null, null, total, waiting.Count, null, NoSiteDays, null));
        }
        else
        {
            foreach (var g in waiting.Take(TopAgencies))
                list.Add(new Concern(KindNoSite, g.Count() >= 10 ? Red : Amber, g.Key.Module, g.Select(c => c.AgencyName).FirstOrDefault(n => n is not null) ?? g.First().AgencyId,
                    g.First().AgencyId, g.Count(), g.Count(), null, NoSiteDays, null));
        }

        // States slowest from allotment to certificate (states with at least 10 certified), against the all-India average.
        var certified = cases.Where(c => !c.Open && !c.Partial && c.Module == TatDashboardData.Assessment && c.Status == TatDashboardData.DoneCode(TatDashboardData.Assessment)
                && c.AllottedOn is { } a && c.ClosedOn is { } d && d >= a && StateKey(c) is not null)
            .Select(c => (Case: c, Days: (c.ClosedOn!.Value - c.AllottedOn!.Value).TotalDays)).ToList();
        if (certified.Count > 0)
        {
            var india = certified.Average(x => x.Days);
            var slow = certified.GroupBy(x => StateKey(x.Case)!).Where(g => g.Count() >= MinCertified)
                .Select(g => (Key: g.Key, Sample: g.First().Case, Count: g.Count(), Days: g.Average(x => x.Days)))
                .Where(s => s.Days > india).OrderByDescending(s => s.Days).Take(TopStates);
            foreach (var s in slow)
                list.Add(new Concern(KindSlowState, s.Days >= 1.5 * india ? Red : Amber, TatDashboardData.Assessment, StateName(s.Key, s.Sample), s.Key, s.Count,
                    s.Count, null, Math.Round(s.Days, 1), Math.Round(india, 1)));
        }

        // States with the most pending cases, and how many of them are past the TAT.
        var pending = cases.Where(c => c.Open && StateKey(c) is not null).GroupBy(c => StateKey(c)!)
            .Select(g => (Key: g.Key, Sample: g.First(), Open: g.Count(), Late: g.Count(c => c.Delayed)))
            .OrderByDescending(s => s.Open).ThenByDescending(s => s.Late).Take(TopStates);
        foreach (var s in pending)
        {
            var pct = Percent(s.Late, s.Open) ?? 0;
            list.Add(new Concern(KindPendingState, pct >= LateShareAct ? Red : pct >= LateShareWatch ? Amber : Green, null, StateName(s.Key, s.Sample), s.Key, s.Late,
                s.Open, pct, null, null));
        }

        // Quarter on quarter: the share of finished steps (with a TAT) on time, this quarter so far against the last one.
        var thisQuarter = QuarterOf(now);
        var lastQuarter = thisQuarter.AddMonths(-3);
        var timed = Steps(cases).Where(x => x.Step.Done && x.Step.TatDays is not null && x.Step.EndedOn is not null).Select(x => x.Step).ToList();
        var cur = timed.Where(s => s.EndedOn >= thisQuarter && s.EndedOn < thisQuarter.AddMonths(3)).ToList();
        var prev = timed.Where(s => s.EndedOn >= lastQuarter && s.EndedOn < thisQuarter).ToList();
        if (cur.Count >= MinSteps && prev.Count >= MinSteps)
        {
            var c = Percent(cur.Count(s => !s.Late), cur.Count)!.Value;
            var p = Percent(prev.Count(s => !s.Late), prev.Count)!.Value;
            var delta = c - p;
            list.Add(new Concern(KindTrend, delta >= 1 ? Green : delta <= -5 ? Red : Amber, null, Month(thisQuarter), Month(lastQuarter), cur.Count(s => !s.Late),
                cur.Count, c, Math.Round(delta, 1), p));
        }

        var tones = new[] { Red, Amber, Green };
        var ordered = list.Select((x, i) => (x, i)).OrderBy(p => Array.IndexOf(tones, p.x.Tone)).ThenBy(p => p.i).Select(p => p.x).ToList();
        if (!ordered.Any(x => x.Tone is Red or Amber)) ordered.Insert(0, new Concern(KindClear, Green, null, null, null, 0, 0, null, null, null));
        return ordered;
    }

    // ------------------------------------------------------------------ stage review

    /// <summary>One status or relation of a module in detail; null when no case has that stage under the filters.</summary>
    public static StageReview? Stage(TatDashboardSet set, TatDashboardFilter filter, Bands bands, bool hideNames, string module, string kind, string key)
    {
        var steps = Steps(CasesOf(set, filter))
            .Where(x => x.Case.Module == module && x.Step.Kind == kind && string.Equals(x.Step.Key, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (steps.Count == 0) return null;
        var done = steps.Where(x => x.Step.Done).Select(x => x.Step.Days).Order().ToList();
        var tats = steps.Where(x => x.Step.TatDays is not null).Select(x => x.Step.TatDays!.Value).ToList();
        double? tat = tats.Count == 0 ? null : Math.Round(tats.Average(), 1);
        var (width, bins) = Histogram(done, tat);

        // The worst agencies at this stage: most breaches, then the highest share (every agency, whoever holds the stage).
        var agencies = steps.Where(x => x.Step.AgencyId is not null && x.Step.TatDays is not null && (x.Step.Done || x.Step.Late))
            .GroupBy(x => x.Step.AgencyId!.ToUpperInvariant())
            .Select(g => Row(module, g.First().Step.AgencyId, g.Select(x => x.Step.AgencyName).FirstOrDefault(n => n is not null), g.Select(x => x.Step).ToList(),
                bands, hideNames))
            .Where(a => a.Breaching > 0)
            .OrderByDescending(a => a.Breaching).ThenByDescending(a => a.BreachPercent ?? 0).ThenBy(a => a.Name ?? a.Id, StringComparer.OrdinalIgnoreCase)
            .Take(StageAgencies).ToList();

        var first = steps[0].Step;
        return new StageReview(module, kind, first.Key, first.Name, tat, tats.Count == 0 ? null : tats.Min(), tats.Count == 0 ? null : tats.Max(), done.Count,
            done.Count == 0 ? null : Math.Round(done.Average(), 1), done.Count == 0 ? null : Math.Round(done[^1], 1),
            steps.Count(x => x.Step.Done && x.Step.TatDays is not null && !x.Step.Late), steps.Count(x => x.Step.Late),
            steps.Count(x => !x.Step.Done && !x.Step.Late), width, bins, agencies);
    }

    /// <summary>
    /// The finished durations in <see cref="HistogramBins"/> bins of whole days, wide enough to show twice the TAT (or the 95th
    /// percentile, whichever is longer); the last bin takes everything longer.
    /// </summary>
    public static (double Width, IReadOnlyList<Bin> Bins) Histogram(IReadOnlyList<double> sorted, double? tat)
    {
        if (sorted.Count == 0) return (1, []);
        var p95 = sorted[Math.Max(0, (int)Math.Ceiling(0.95 * sorted.Count) - 1)];
        var upper = Math.Max(Math.Max((tat ?? 0) * 2, p95), 1);
        var width = Math.Max(1, Math.Ceiling(upper / (HistogramBins - 1)));
        var bins = Enumerable.Range(0, HistogramBins).Select(i =>
        {
            var from = i * width;
            double? to = i == HistogramBins - 1 ? null : from + width;
            var count = sorted.Count(d => d >= from && (to is null || d < to));
            return new Bin(from, to, count, tat is { } t && from >= t);
        }).ToList();
        return (width, bins);
    }
}
