using System.Globalization;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.Neft;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>The page's filters (all optional) and the user's states (null = all India).</summary>
public sealed record TatDashboardFilter(string? Module, string? Level, string? State, string? Owner, DateOnly? From, DateOnly? To, IReadOnlyList<string>? ScopeStates)
{
    /// <summary>The case's state among <paramref name="codes"/> (normalised codes; by name when the unit has no code).</summary>
    private static bool InStates(TatDashboardCase c, IReadOnlyCollection<string> codes)
    {
        if (NeftController.NormaliseState(c.StateCode) is { } code) return codes.Contains(code);
        return c.StateName is { Length: > 0 } name
            && codes.Any(k => DashboardFilters.States.TryGetValue(k, out var n) && string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>2026-12-15 (approved TAT dashboard v3): a handholding milestone (1-3); the other modules' cases do not match one.</summary>
    public int? Milestone { get; init; }

    /// <summary>Inside the user's states and the page's module, level, state and dates (the owner applies to open cases).</summary>
    public bool Matches(TatDashboardCase c)
    {
        if (Milestone is { } ms && (c.Module != TatDashboardData.Handholding || c.People?.Milestone != ms)) return false;
        if (ScopeStates is not null && !InStates(c, ScopeStates)) return false;
        if (Module is not null && !string.Equals(c.Module, Module, StringComparison.OrdinalIgnoreCase)) return false;
        if (Level is not null && !string.Equals(c.Level, Level, StringComparison.OrdinalIgnoreCase)) return false;
        if (State is not null && !InStates(c, [State])) return false;
        if (From is not null && (c.Started is not { } s1 || DateOnly.FromDateTime(s1) < From)) return false;
        if (To is not null && (c.Started is not { } s2 || DateOnly.FromDateTime(s2) > To)) return false;
        if (Owner is not null && c.Open && !string.Equals(c.OwnerType, Owner, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}

/// <summary>What a number of the page stands for (the drill-down): one of these, with the module / status / owner / age / month it needs.</summary>
/// <param name="Agency">2026-12-15: the cases of one agency / consulting organisation (whoever holds them now).</param>
/// <param name="Person">2026-12-15: the cases naming one person (desktop or site assessor, consultant, verification officer).</param>
public sealed record TatDashboardPick(string? Kind, string? Module, string? Status, string? OwnerType, string? OwnerId, string? Age, string? Month,
    string? Agency = null, string? Person = null, string? Level = null, string? Holder = null);

/// <summary>2026-12-03 (approved TAT dashboard): the page's figures from the kept cases (<see cref="TatDashboardData"/>).</summary>
public static class TatDashboardSummary
{
    public const string KindOpen = "open";
    public const string KindWithin = "within";
    public const string KindDelayed = "delayed";
    public const string KindNoTat = "no-tat";
    public const string KindMsme = "msme";
    public const string KindClosed = "closed";
    /// <summary>2026-12-25: open cases whose TAT runs out by tomorrow.</summary>
    public const string KindDue = "due";
    public static readonly IReadOnlyList<string> Kinds = [KindOpen, KindWithin, KindDelayed, KindNoTat, KindMsme, KindClosed, KindDue];

    /// <summary>Days past the TAT, in the page's buckets.</summary>
    public static readonly IReadOnlyList<string> AgeBuckets = ["1-7", "8-15", "16-30", "30+"];

    /// <summary>Most rows a drill-down returns (sorted most late first).</summary>
    public const int MaxRows = 2000;

    /// <summary>Named owners per owner type ("Who is holding the case").</summary>
    public const int TopOwners = 10;

    public sealed record ModuleTile(string Module, int Open, int Within, int Delayed, int NoTat, int WaitingOnMsme, double? OnTimePercent, double? AverageDays,
        bool Available);

    /// <param name="TatDays">The average of the days the Admin gave the status (over its cases that have some); null = none.</param>
    /// <remarks>2026-12-09: Within added (the rest of the cases are delayed or have no TAT) for the stacked bars.</remarks>
    public sealed record StatusBar(string Module, string Status, string Name, int Cases, int Delayed, double AverageDays, double? TatDays, int Within);

    public sealed record OwnerBar(string Type, int Cases, int Delayed, double? AverageLateDays, int Within);

    public sealed record NamedOwner(string Type, string Id, string? Name, int Cases, int Delayed, double? AverageLateDays);

    public sealed record AgeBar(string Bucket, int Cases);

    public sealed record TrendPoint(string Month, int Closed, int Within, double? Percent);

    /// <summary>2026-12-25 (approved role dashboards): the steps finished in a month that have a TAT, in time and late.</summary>
    public sealed record StepMonth(string Month, int Finished, int Within, int Late);

    /// <summary>2026-12-25: an open case with its days used and allowed (most urgent first).</summary>
    /// <param name="Left">Days left (negative = late); null = no TAT.</param>
    public sealed record OpenCase(string ZedId, string? Unit, string Module, string LevelName, string Status, string StatusName, string? OwnerName, double Days, int? TatDays, double? Left);

    /// <summary>2026-12-25: the open cases one group of holders has now.</summary>
    public sealed record HolderBar(string Holder, int Cases, int Late);

    /// <summary>The open cases by who holds them, in the page's order.</summary>
    public static IReadOnlyList<HolderBar> HoldersOf(IEnumerable<TatDashboardCase> open)
    {
        var by = open.Select(c => (Case: c, Holder: TatDashboardOwners.HolderOf(c.Module, c.Status, c.OwnerType))).Where(x => x.Holder is not null).ToLookup(x => x.Holder!);
        return TatDashboardOwners.Holders.Where(by.Contains).Select(h => new HolderBar(h, by[h].Count(), by[h].Count(x => x.Case.Delayed && h != TatDashboardOwners.HeldByUnit))).ToList();
    }

    /// <summary>The months of <see cref="Summary.StepMonths"/>, this one last.</summary>
    public const int StepMonthsShown = 6;

    /// <summary>The open cases listed on the page (all of them open through the list behind the number).</summary>
    public const int OpenShown = 30;

    /// <summary>Due by tomorrow: at most this many days left.</summary>
    public const double DueSoonDays = 1;

    public sealed record Summary(IReadOnlyList<ModuleTile> Modules, IReadOnlyList<StatusBar> Statuses, IReadOnlyList<OwnerBar> Owners,
        IReadOnlyList<NamedOwner> NamedOwners, IReadOnlyList<AgeBar> Ageing, IReadOnlyList<TrendPoint> Trend)
    {
        /// <summary>2026-12-15 (approved TAT dashboard v3): every timed status of each module in order, with its open cases.</summary>
        public IReadOnlyList<TatDashboardJourney.Stage> Journey { get; init; } = [];

        /// <summary>2026-12-15: the handholding milestones (1-3), open now and completed.</summary>
        public IReadOnlyList<TatDashboardJourney.MilestoneRow> Milestones { get; init; } = [];
        /// <summary>2026-12-15 (approved Assessment mock-up): the certification levels (Assessment shown).</summary>
        public IReadOnlyList<TatDashboardJourney.LevelRow> Levels { get; init; } = [];

        /// <summary>2026-12-25: the steps finished in the last <see cref="StepMonthsShown"/> months, the unit's own time left out.</summary>
        public IReadOnlyList<StepMonth> StepMonths { get; init; } = [];

        /// <summary>2026-12-25: the open cases, most urgent first (at most <see cref="OpenShown"/>).</summary>
        public IReadOnlyList<OpenCase> OpenCases { get; init; } = [];

        /// <summary>2026-12-25: open cases within their TAT that run out by tomorrow (the unit's own time left out).</summary>
        public int DueSoon { get; init; }

        /// <summary>2026-12-25: who holds the open cases now (<see cref="TatDashboardOwners.HolderOf"/>), in the page's order.</summary>
        public IReadOnlyList<HolderBar> Holders { get; init; } = [];

        /// <summary>2026-12-15: the open cases most past their TAT (<see cref="TatDashboardJourney.LateRows"/>).</summary>
        public IReadOnlyList<TatDashboardJourney.LateCase> LateCases { get; init; } = [];
    }

    /// <summary>The bucket of a late case; the unit's own time is late against nobody (2026-12-25: as in every other late figure of the page).</summary>
    public static string? AgeOf(TatDashboardCase c)
    {
        if (!c.Delayed || c.WaitingOnMsme) return null;
        var days = Math.Max(1, (int)Math.Ceiling(c.LateDays!.Value));
        return days <= 7 ? "1-7" : days <= 15 ? "8-15" : days <= 30 ? "16-30" : "30+";
    }

    private static double? Percent(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    private static double? Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }

    public static Summary Build(TatDashboardSet set, TatDashboardFilter filter, bool hideNames, DateTime now)
    {
        var cases = set.Cases.Where(filter.Matches).ToList();
        var open = cases.Where(c => c.Open).ToList();

        var modules = TatDashboardData.Modules.Where(m => filter.Module is null || string.Equals(m, filter.Module, StringComparison.OrdinalIgnoreCase)).Select(m =>
        {
            var mine = open.Where(c => c.Module == m).ToList();
            var timed = mine.Count(c => c.LateDays is not null);
            var within = mine.Count(c => c.Within);
            return new ModuleTile(m, mine.Count, within, mine.Count(c => c.Delayed), mine.Count(c => c.NoTat), mine.Count(c => c.WaitingOnMsme),
                Percent(within, timed), Average(mine.Select(c => c.Days)), !set.Unavailable.Contains(m));
        }).ToList();

        var moduleOrder = TatDashboardData.Modules.ToList();
        var statuses = open.GroupBy(c => (c.Module, c.Status))
            .OrderBy(g => moduleOrder.IndexOf(g.Key.Module)).ThenBy(g => g.First().StatusOrder)
            .Select(g => new StatusBar(g.Key.Module, g.Key.Status, g.First().StatusName, g.Count(), g.Count(c => c.Delayed), Average(g.Select(c => c.Days)) ?? 0,
                Average(g.Where(c => c.StatusTatDays is not null).Select(c => (double)c.StatusTatDays!.Value)), g.Count(c => c.Within)))
            .ToList();

        var owners = TatDashboardOwners.Types.Select(t =>
        {
            var mine = open.Where(c => c.OwnerType == t).ToList();
            return new OwnerBar(t, mine.Count, mine.Count(c => c.Delayed), Average(mine.Where(c => c.Delayed).Select(c => c.LateDays!.Value)), mine.Count(c => c.Within));
        }).Where(o => o.Cases > 0).ToList();

        var named = hideNames ? [] : open.Where(c => TatDashboardOwners.IsNamed(c.OwnerType) && c.OwnerId is not null)
            .GroupBy(c => (c.OwnerType, Id: c.OwnerId!.ToUpperInvariant()))
            .Select(g => new NamedOwner(g.Key.OwnerType, g.First().OwnerId!, g.Select(c => c.OwnerName).FirstOrDefault(n => n is not null), g.Count(), g.Count(c => c.Delayed),
                Average(g.Where(c => c.Delayed).Select(c => c.LateDays!.Value))))
            .GroupBy(n => n.Type).SelectMany(g => g.OrderByDescending(n => n.Delayed).ThenByDescending(n => n.Cases).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Take(TopOwners))
            .ToList();

        var ageing = AgeBuckets.Select(b => new AgeBar(b, open.Count(c => AgeOf(c) == b))).ToList();

        var first = new DateTime(now.Year, now.Month, 1).AddMonths(-11);
        var closed = cases.Where(c => !c.Open && c.ClosedWithin is not null && c.ClosedOn is not null).ToList();
        var trend = Enumerable.Range(0, 12).Select(i => first.AddMonths(i)).Select(m =>
        {
            var inMonth = closed.Where(c => c.ClosedOn!.Value.Year == m.Year && c.ClosedOn.Value.Month == m.Month).ToList();
            var within = inMonth.Count(c => c.ClosedWithin == true);
            return new TrendPoint(m.ToString("yyyy-MM", CultureInfo.InvariantCulture), inMonth.Count, within, Percent(within, inMonth.Count));
        }).ToList();

        // A milestone is the handholding's: the other modules' journeys go with it.
        var shown = TatDashboardData.Modules.Where(m => (filter.Module is null || string.Equals(m, filter.Module, StringComparison.OrdinalIgnoreCase))
                && (filter.Milestone is null || m == TatDashboardData.Handholding))
            .Where(m => !set.Unavailable.Contains(m)).ToList();
        return new Summary(modules, statuses, owners, named, ageing, trend)
        {
            Journey = TatDashboardJourney.Stages(set, shown, filter, open),
            Milestones = shown.Contains(TatDashboardData.Handholding) ? TatDashboardJourney.Milestones(cases, now) : [],
            LateCases = TatDashboardJourney.LateRows(open, hideNames),
            StepMonths = StepMonthsOf(cases, now),
            OpenCases = open.Where(c => !c.WaitingOnMsme).OrderBy(c => c.LateDays is null).ThenByDescending(c => c.LateDays).ThenByDescending(c => c.Days)
                .ThenBy(c => c.ZedId, StringComparer.Ordinal).Take(OpenShown)
                .Select(c => new OpenCase(c.ZedId, c.Unit, c.Module, c.LevelName, c.Status, c.StatusName, hideNames ? null : c.OwnerName, c.Days, c.TatDays,
                    c.LateDays is { } late ? Math.Round(-late, 1) : null)).ToList(),
            DueSoon = open.Count(IsDueSoon),
            Holders = HoldersOf(open),
            Levels = shown.Contains(TatDashboardData.Assessment) ? TatDashboardJourney.Levels(cases, now) : [],
        };
    }

    private static bool IsDueSoon(TatDashboardCase c) => c.Within && !c.WaitingOnMsme && c.LateDays >= -DueSoonDays;

    /// <summary>The steps finished per month against their TAT (the unit's own steps and the end-to-end relations left out).</summary>
    private static IReadOnlyList<StepMonth> StepMonthsOf(IReadOnlyList<TatDashboardCase> cases, DateTime now)
    {
        var steps = cases.SelectMany(c => (c.Steps ?? []).Where(s => s.Kind == TatDashboardStep.StatusKind && s.Done && s.AgencyHeld && s.TatDays is not null && s.EndedOn is not null))
            .ToLookup(s => s.EndedOn!.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        var first = new DateTime(now.Year, now.Month, 1).AddMonths(-(StepMonthsShown - 1));
        return Enumerable.Range(0, StepMonthsShown).Select(i => first.AddMonths(i).ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .Select(m => new StepMonth(m, steps[m].Count(), steps[m].Count(s => !s.Late), steps[m].Count(s => s.Late))).ToList();
    }

    /// <summary>The cases behind one number of the page (most late first); the total before the cut at <see cref="MaxRows"/>.</summary>
    public static (IReadOnlyList<TatDashboardCase> Rows, int Total) Cases(TatDashboardSet set, TatDashboardFilter filter, TatDashboardPick pick)
    {
        var list = set.Cases.Where(filter.Matches).Where(c =>
            (pick.Module is null || string.Equals(c.Module, pick.Module, StringComparison.OrdinalIgnoreCase))
            && (pick.Status is null || string.Equals(c.Status, pick.Status, StringComparison.OrdinalIgnoreCase))
            && (pick.OwnerType is null || (c.Open && string.Equals(c.OwnerType, pick.OwnerType, StringComparison.OrdinalIgnoreCase)))
            && (pick.OwnerId is null || string.Equals(c.OwnerId, pick.OwnerId, StringComparison.OrdinalIgnoreCase))
            && (pick.Agency is null || string.Equals(c.AgencyId?.Trim(), pick.Agency, StringComparison.OrdinalIgnoreCase))
            && (pick.Person is null || string.Equals(c.People?.DesktopAssessorId?.Trim(), pick.Person, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.People?.SiteAssessorId?.Trim(), pick.Person, StringComparison.OrdinalIgnoreCase)
                || c.People?.CoAssessorIds.Contains(pick.Person, StringComparer.OrdinalIgnoreCase) == true)
            && (pick.Level is null || string.Equals(c.Level.Trim(), pick.Level, StringComparison.OrdinalIgnoreCase))
            && (pick.Holder is null || (c.Open && TatDashboardOwners.HolderOf(c.Module, c.Status, c.OwnerType) == pick.Holder))
            && (pick.Age is null || AgeOf(c) == pick.Age)
            && (pick.Month is null || (!c.Open && c.ClosedWithin is not null && c.ClosedOn?.ToString("yyyy-MM", CultureInfo.InvariantCulture) == pick.Month))
            && pick.Kind switch
            {
                KindWithin => c.Within && !c.WaitingOnMsme,
                KindDelayed => c.Delayed && !c.WaitingOnMsme,
                KindNoTat => c.NoTat && !c.WaitingOnMsme,
                KindDue => IsDueSoon(c),
                KindMsme => c.WaitingOnMsme,
                KindClosed => !c.Open && c.ClosedWithin is not null,
                _ => pick.Month is not null || c.Open,
            }).ToList();
        var rows = list.OrderByDescending(c => c.LateDays ?? double.MinValue).ThenByDescending(c => c.Days).ThenBy(c => c.ZedId, StringComparer.Ordinal)
            .Take(MaxRows).ToList();
        return (rows, list.Count);
    }
}
