using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-15 (approved TAT dashboard v3, tat-dashboard-design.html): the open cases as a journey — every timed status of each module in
/// order with who holds it, its open cases (within / late) and their average days against the TAT, per handholding milestone too — the
/// milestone-wise TAT of the handholding (open now and completed, end to end and where the days go) and the cases most past their TAT.
/// </summary>
public static class TatDashboardJourney
{
    /// <summary>The open cases at one stage for one milestone (0 = every milestone; the other modules have only 0).</summary>
    /// <param name="TatDays">The average of the cases' TAT days at the status, else the days the Admin set for it; null = none.</param>
    /// <param name="Within">Within / late: the cases a team holds (the unit's own time is never late against a team).</param>
    /// <param name="WithUnit">The cases the unit holds there (its documents, its answer to a non-conformance).</param>
    public sealed record StageCount(int Milestone, int Cases, int Within, int Delayed, double? AverageDays, double? AverageLateDays, double? TatDays, int WithUnit = 0);

    /// <param name="Owner">Who holds the stage (the most frequent owner of its open cases, else <see cref="TatDashboardOwners.StageOwner"/>).</param>
    /// <param name="UnitHeld">The unit holds it (its time is not counted against any team).</param>
    /// <param name="Phase">The assessment's phase ("allotment", "desktop", "site"; Assessment and Surveillance); null elsewhere.</param>
    /// <param name="Part">The owner a status is split by (main "Payment done, documents pending": the unit, the Operation admin, the agency).</param>
    /// <param name="Shared">A non-conformance: the unit's answer (its time) and the assessor's review of it (the counted part).</param>
    public sealed record Stage(string Module, string Status, string Name, int Order, string Owner, bool UnitHeld, IReadOnlyList<StageCount> Counts,
        string? Phase = null, string? Part = null, bool Shared = false);

    /// <summary>The average days a milestone's cases spent at one status (the stacked bar "where the days go").</summary>
    public sealed record StageDays(string Status, string Name, int Order, bool UnitHeld, double Days, double? TatDays);

    /// <param name="OpenDays">Average days of the open milestones from their start (payment) until now.</param>
    /// <param name="CompletedDays">Average days of the completed ones from start to the unit's acceptance.</param>
    /// <param name="EndTatDays">The end-to-end relation's days (average over the cases that have one); null = none.</param>
    public sealed record MilestoneRow(int Milestone, int Open, int Late, int Within, double? OnTimePercent, int Completed, int CompletedWithin,
        double? OpenDays, double? CompletedDays, double? EndTatDays, IReadOnlyList<StageDays> OpenStages, IReadOnlyList<StageDays> CompletedStages);

    /// <summary>2026-12-15 (approved Assessment mock-up): one certification level, open now and certified in the 13 months read.</summary>
    /// <param name="DesktopOnly">The level has a desktop assessment only (Bronze).</param>
    public sealed record LevelRow(string Level, string Name, bool DesktopOnly, int Open, int Late, int Within, double? OnTimePercent, int Certified,
        int CertifiedWithin, double? OpenDays, double? CertifiedDays, double? EndTatDays, IReadOnlyList<StageDays> OpenStages, IReadOnlyList<StageDays> CertifiedStages);

    /// <param name="OwnerName">Null when names are hidden, or when a team or the unit holds the case.</param>
    public sealed record LateCase(string ZedId, string? Unit, string Module, string LevelName, string Status, string StatusName, string OwnerType,
        string? OwnerName, string? AgencyName, double LateDays, int? Milestone);

    /// <summary>The late cases listed (the rest open through the drill-down).</summary>
    public const int LateShown = 8;

    private static double? Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }

    private static double? Percent(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    /// <summary>The non-conformance statuses of the assessment portals: the unit answers, then the assessor reviews.</summary>
    public static bool SharedWithUnit(string module, string status) =>
        module is TatDashboardData.Assessment or TatDashboardData.Surveillance && status is "4" or "14";

    /// <summary>The owners main's status 1 is split by: the unit (documents pending), the Operation admin (to allot), the agency (to accept).</summary>
    public static readonly IReadOnlyList<string> AllotmentParts = [TatDashboardOwners.Msme, TatDashboardOwners.OperationAdmin, TatDashboardOwners.Agency];

    private static string? PhaseOf(string module, TatCatalog.Point p) =>
        module is TatDashboardData.Assessment or TatDashboardData.Surveillance
            ? p.Track switch { TatCatalog.Desktop => "desktop", TatCatalog.Site => "site", _ => "allotment" }
            : null;

    /// <summary>The timed statuses of each shown module, in order, with their open cases (all milestones, then 1-3 on the handholding).</summary>
    public static IReadOnlyList<Stage> Stages(TatDashboardSet set, IReadOnlyList<string> modules, TatDashboardFilter filter, IReadOnlyList<TatDashboardCase> open)
    {
        var list = new List<Stage>();
        foreach (var module in modules)
        {
            var points = module == TatDashboardData.Incentives
                ? TatCatalog.Incentives.Where(p => p.IsStatus && !p.Final)
                : TatCatalog.TimedStatuses(SystemOf(module));
            var milestones = module == TatDashboardData.Handholding && filter.Milestone is null ? new[] { 0, 1, 2, 3 } : [0];
            foreach (var p in points.OrderBy(p => p.Order))
            {
                if (set.Hidden.Contains((module, p.Code))) continue;   // 2026-12-25: left out of the dashboard by the Admin
                var here = open.Where(c => c.Module == module && c.Status == p.Code).ToList();
                var phase = PhaseOf(module, p);
                IReadOnlyList<StageCount> Counts(List<TatDashboardCase> cases, bool shared) => milestones.Select(m =>
                {
                    var mine = m == 0 ? cases : cases.Where(c => c.People?.Milestone == m).ToList();
                    var team = shared ? mine.Where(c => !c.WaitingOnMsme).ToList() : mine;
                    var tat = Average(mine.Where(c => c.StatusTatDays is not null).Select(c => (double)c.StatusTatDays!.Value))
                        ?? Configured(set, module, p.Code, filter.Level, m == 0 ? filter.Milestone ?? 0 : m);
                    // A non-conformance's days are the review's (the unit's answering time is apart).
                    var days = team.Count > 0 ? team : mine;
                    return new StageCount(m, mine.Count, team.Count(c => c.Within), team.Count(c => c.Delayed), Average(days.Select(c => c.Days)),
                        Average(team.Where(c => c.Delayed).Select(c => c.LateDays!.Value)), tat, mine.Count - team.Count);
                }).ToList();

                if (module == TatDashboardData.Assessment && p.Code == "1")
                {
                    // 2026-12-15 (approved Assessment mock-up): "Payment done, documents pending" by who holds it.
                    foreach (var part in AllotmentParts.Where(a => set.Shows(module, p.Code, a)))
                    {
                        var mine = here.Where(c => c.OwnerType == part || (part == TatDashboardOwners.Agency && !AllotmentParts.Contains(c.OwnerType))).ToList();
                        list.Add(new Stage(module, p.Code, p.Name, p.Order, part, part == TatDashboardOwners.Msme, Counts(mine, false), phase, part));
                    }
                    continue;
                }
                if (!set.Shows(module, p.Code)) continue;   // 2026-12-25: not a stage of this viewer
                var shared = SharedWithUnit(module, p.Code);
                var owner = shared ? TatDashboardOwners.Assessor
                    : here.Count == 0 ? TatDashboardOwners.StageOwner(module, p.Code)
                    : here.GroupBy(c => c.OwnerType).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
                list.Add(new Stage(module, p.Code, p.Name, p.Order, owner, !shared && owner == TatDashboardOwners.Msme, Counts(here, shared), phase, null, shared));
            }
        }
        return list;
    }

    /// <summary>The days the Admin set for a status (the level's, else the average over the levels; the milestone's, else every milestone's).</summary>
    private static double? Configured(TatDashboardSet set, string module, string status, string? level, int milestone)
    {
        var rows = set.StatusTats.Where(t => t.Module == module && t.Status == status
            && (level is null || string.Equals(t.Level, level, StringComparison.OrdinalIgnoreCase))).ToList();
        var own = rows.Where(t => t.Milestone == milestone).ToList();
        return Average((own.Count > 0 ? own : rows.Where(t => t.Milestone == 0)).Select(t => (double)t.Days));
    }

    private static Zed.Core.Http.PortalSystem SystemOf(string module) => module switch
    {
        TatDashboardData.Handholding => Zed.Core.Http.PortalSystem.Consultancy,
        TatDashboardData.Surveillance => Zed.Core.Http.PortalSystem.Surveillance,
        _ => Zed.Core.Http.PortalSystem.Main,
    };

    /// <summary>The open and finished figures of a group of cases (a milestone, a level), end to end and by stage.</summary>
    private static (int Open, int Late, int Within, double? Percent, int Done, int DoneWithin, double? OpenDays, double? DoneDays, double? EndTat,
        IReadOnlyList<StageDays> OpenStages, IReadOnlyList<StageDays> DoneStages) Group(string module, IReadOnlyList<TatDashboardCase> mine, DateTime now)
    {
        var open = mine.Where(c => c.Open).ToList();
        var done = mine.Where(c => !c.Open && c.Status == TatDashboardData.DoneCode(module)).ToList();
        var late = open.Count(c => c.Delayed && !c.WaitingOnMsme);
        var within = open.Count(c => c.Within && !c.WaitingOnMsme);
        // 2026-12-25: an agency's own part of its cases: the whole time from start to end is not only its own, so it is not shown.
        var partial = mine.Any(c => c.Partial);
        return (open.Count, late, within, Percent(within, within + late), done.Count, done.Count(c => c.ClosedWithin == true),
            partial ? null : Average(open.Where(c => (c.EndFrom ?? c.Started) is not null).Select(c => Math.Max(0, (now - (c.EndFrom ?? c.Started)!.Value).TotalDays))),
            partial ? null : Average(done.Where(c => (c.EndFrom ?? c.Started) is not null && c.ClosedOn is not null)
                .Select(c => Math.Max(0, (c.ClosedOn!.Value - (c.EndFrom ?? c.Started)!.Value).TotalDays))),
            Average(mine.Where(c => c.EndTatDays is not null).Select(c => (double)c.EndTatDays!.Value)),
            StagesOf(module, open), StagesOf(module, done));
    }

    /// <summary>The handholding milestones 1-3: open now (late, on time) and completed in the 13 months read, end to end and by stage.</summary>
    public static IReadOnlyList<MilestoneRow> Milestones(IReadOnlyList<TatDashboardCase> cases, DateTime now)
    {
        var hh = cases.Where(c => c.Module == TatDashboardData.Handholding).ToList();
        return Enumerable.Range(1, 3).Select(m =>
        {
            var g = Group(TatDashboardData.Handholding, hh.Where(c => (c.People?.Milestone ?? 1) == m).ToList(), now);
            return new MilestoneRow(m, g.Open, g.Late, g.Within, g.Percent, g.Done, g.DoneWithin, g.OpenDays, g.DoneDays, g.EndTat, g.OpenStages, g.DoneStages);
        }).ToList();
    }

    /// <summary>2026-12-15 (approved Assessment mock-up): the certification levels with cases, in the levels' order.</summary>
    public static IReadOnlyList<LevelRow> Levels(IReadOnlyList<TatDashboardCase> cases, DateTime now)
    {
        // 2026-12-18 (Admin review, F15): the Admin's level order (it was Bronze, Silver, Gold, ZED-X, then the rest by name).
        return cases.Where(c => c.Module == TatDashboardData.Assessment && c.Level.Trim().Length > 0)
            .GroupBy(c => c.Level.Trim().ToUpperInvariant())
            .OrderBy(g => Zed.Core.Data.LevelRegistry.Find(g.Key)?.OrderNo ?? int.MaxValue).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var r = Group(TatDashboardData.Assessment, g.ToList(), now);
                var level = g.First().Level.Trim();
                return new LevelRow(level, Zed.Core.Data.LevelRegistry.NameOf(level), Zed.Core.Data.LevelRegistry.IsDesktop(level), r.Open, r.Late, r.Within, r.Percent,
                    r.Done, r.DoneWithin, r.OpenDays, r.DoneDays, r.EndTat, r.OpenStages, r.DoneStages);
            })
            .Where(l => l.Open + l.Certified > 0).ToList();
    }

    /// <summary>The average days per status over the cases that went through it (finished or running); the final status is not a stage.</summary>
    private static IReadOnlyList<StageDays> StagesOf(string module, IReadOnlyList<TatDashboardCase> cases) =>
        cases.SelectMany(c => (c.Steps ?? []).Where(s => s.Kind == TatDashboardStep.StatusKind && s.Key != TatDashboardData.DoneCode(module)).Select(s => (Case: c, Step: s)))
            .GroupBy(x => x.Step.Key)
            .Select(g => new StageDays(g.Key, g.First().Step.Name, g.First().Step.Order, TatDashboardOwners.StageOwner(module, g.Key) == TatDashboardOwners.Msme,
                Average(g.Select(x => x.Step.Days)) ?? 0, Average(g.Where(x => x.Step.TatDays is not null).Select(x => (double)x.Step.TatDays!.Value))))
            .OrderBy(s => s.Order).ToList();

    /// <summary>The open cases most past their TAT (the unit's own time left out).</summary>
    public static IReadOnlyList<LateCase> LateRows(IReadOnlyList<TatDashboardCase> open, bool hideNames) =>
        open.Where(c => c.Delayed && !c.WaitingOnMsme).OrderByDescending(c => c.LateDays).ThenBy(c => c.ZedId, StringComparer.Ordinal).Take(LateShown)
            .Select(c => new LateCase(c.ZedId, c.Unit, c.Module, c.LevelName, c.Status, c.StatusName, c.OwnerType, hideNames ? null : c.OwnerName,
                hideNames ? null : c.AgencyName, Math.Round(c.LateDays!.Value, 1), c.People?.Milestone))
            .ToList();
}
