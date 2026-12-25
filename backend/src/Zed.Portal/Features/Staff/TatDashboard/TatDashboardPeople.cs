namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-15 (approved TAT dashboard v3, "Organisations and consultants"): a scorecard per agency / consulting organisation (open and
/// late now, its stage checks within the TAT, average days per stage, its band, how it does at each stage it or its people hold, and its
/// people) and a row per person (assessor, consultant, verification officer): open cases, late now, steps finished, on-time share of its
/// own stages, open handholding milestones, average days late and band. Built from the cases' measured steps and the people on them.
/// </summary>
public static class TatDashboardPeople
{
    /// <summary>One stage an organisation (or its people) held: steps finished or running, late, average days against the TAT.</summary>
    public sealed record OrgStage(string Key, string Name, int Order, string Owner, int Steps, int Late, double AverageDays, double? TatDays);

    /// <param name="Id">Null when names are hidden.</param>
    /// <param name="LateNow">Open cases past the TAT that the organisation or one of its people holds.</param>
    /// <param name="People">The names of its people on the cases read (at most <see cref="NamesShown"/>; none when names are hidden).</param>
    public sealed record OrgCard(string Module, string? Id, string? Name, int Open, int LateNow, int Checks, int Within, int Breaching,
        double? OnTimePercent, double? AverageDays, string Band, IReadOnlyList<OrgStage> Stages, IReadOnlyList<string> People, int PeopleCount)
    {
        /// <summary>2026-12-25: who holds its open cases now.</summary>
        public IReadOnlyList<TatDashboardSummary.HolderBar> Holders { get; init; } = [];

        /// <summary>2026-12-25: created by another login (a Master Admin's page with "Show all agencies" ticked).</summary>
        public bool Other { get; init; }
    }

    /// <param name="Type">assessor, consultant or verification-officer.</param>
    /// <param name="Finished">Steps of its own stages finished.</param>
    /// <param name="Checks">Its stages with a TAT, finished or running past it.</param>
    /// <param name="Milestones">Open handholding milestones 1-3 (three counts; empty on the other modules).</param>
    /// <param name="Role">2026-12-15 (approved Assessment mock-up): "desktop", "site" or "both" on Assessment and Surveillance; null elsewhere.</param>
    public sealed record PersonRow(string Module, string Type, string Id, string? Name, string? AgencyId, string? AgencyName, int Open, int LateNow,
        int Finished, int Checks, int Within, double? OnTimePercent, IReadOnlyList<int> Milestones, double? AverageLateDays, string Band, string? Role = null)
    {
        /// <summary>2026-12-25: the open cases it holds now (<see cref="Open"/>: every open case it is on).</summary>
        public int WithNow { get; init; }

        /// <summary>2026-12-25: its steps finished this month.</summary>
        public int FinishedMonth { get; init; }
    }

    public const int NamesShown = 5;

    private static double? Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : Math.Round(list.Average(), 1);
    }

    private static double? Percent(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string PersonType(string module) => module switch
    {
        TatDashboardData.Handholding => TatDashboardOwners.Consultant,
        TatDashboardData.Incentives => TatDashboardOwners.Officer,
        _ => TatDashboardOwners.Assessor,
    };

    /// <summary>The person of a case in a slot ("desk" / "site"; the handholding consultant is the site slot).</summary>
    private static (string? Id, string? Name) Person(TatDashboardCase c, string slot) =>
        slot == "desk" ? (c.People?.DesktopAssessorId, c.People?.DesktopAssessorName) : (c.People?.SiteAssessorId, c.People?.SiteAssessorName);

    private static IEnumerable<(string Id, string? Name)> PeopleOf(TatDashboardCase c) =>
        new[] { Person(c, "desk"), Person(c, "site") }
            .Where(p => !string.IsNullOrWhiteSpace(p.Id) && (c.Module != TatDashboardData.Handholding || p == Person(c, "site")))
            .Select(p => (p.Id!.Trim(), p.Name))
            // 2026-12-25: with the co-assessors (co-consultants), as the people's table counts them.
            .Concat((c.People?.CoAssessorIds ?? []).Where(co => !string.IsNullOrWhiteSpace(co))
                .Select(co => (co.Trim(), (string?)c.People!.CoAssessorNames.GetValueOrDefault(co.ToUpperInvariant()))));

    /// <summary>An open case held now by its agency's side (the agency or one of its people), past the TAT.</summary>
    private static bool LateOnAgencySide(TatDashboardCase c) =>
        c.Delayed && TatDashboardOwners.IsNamed(c.OwnerType);

    /// <summary>The organisation scorecards: worst band first (as the ranking), then the most late now.</summary>
    public static IReadOnlyList<OrgCard> Organisations(IReadOnlyList<TatDashboardCase> cases, IReadOnlyList<TatDashboardInsights.AgencyRow> ranking,
        TatAgencyBands.Bands bands, bool hideNames)
    {
        var order = TatAgencyBands.All.ToList();
        return cases.Where(c => !string.IsNullOrWhiteSpace(c.AgencyId))
            .GroupBy(c => (c.Module, Id: c.AgencyId!.Trim().ToUpperInvariant()))
            .Select(g =>
            {
                var list = g.ToList();
                var row = ranking.FirstOrDefault(r => r.Module == g.Key.Module && Same(r.Id, g.Key.Id));
                var stages = list.SelectMany(c => (c.Steps ?? []).Select(s => (Case: c, Step: s)))
                    .Where(x => x.Step.Kind == TatDashboardStep.StatusKind && x.Step.AgencyHeld && Same(x.Step.AgencyId, g.Key.Id)
                        && TatDashboardOwners.StageOwner(g.Key.Module, x.Step.Key) is not (TatDashboardOwners.OperationAdmin or TatDashboardOwners.Msme or TatDashboardOwners.Dfo))
                    .GroupBy(x => x.Step.Key)
                    .Select(s => new OrgStage(s.Key, s.First().Step.Name, s.First().Step.Order, TatDashboardOwners.StageOwner(g.Key.Module, s.Key), s.Count(),
                        s.Count(x => x.Step.Late), Average(s.Select(x => x.Step.Days)) ?? 0, Average(s.Where(x => x.Step.TatDays is not null).Select(x => (double)x.Step.TatDays!.Value))))
                    .OrderBy(s => s.Order).ToList();
                var people = list.SelectMany(PeopleOf).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(p => p.Select(x => x.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim() ?? p.Key).Order(StringComparer.OrdinalIgnoreCase).ToList();
                var checks = row?.Checks ?? 0;
                var breaching = row?.Breaching ?? 0;
                return new OrgCard(g.Key.Module, hideNames ? null : list[0].AgencyId!.Trim(), hideNames ? null : list.Select(c => c.AgencyName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim(),
                    list.Count(c => c.Open), list.Count(c => c.Open && LateOnAgencySide(c)), checks, checks - breaching, breaching,
                    checks == 0 ? null : Math.Round(100.0 - (row!.BreachPercent ?? 0), 1), row?.AverageDays, row?.Band ?? bands.Of(0, 0), stages,
                    hideNames ? [] : people.Take(NamesShown).ToList(), people.Count) { Holders = TatDashboardSummary.HoldersOf(list.Where(c => c.Open)) };
            })
            .OrderBy(o => order.IndexOf(o.Band)).ThenByDescending(o => o.LateNow).ThenByDescending(o => o.Open).ThenBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The people on the cases (none when names are hidden): most late now first.</summary>
    public static IReadOnlyList<PersonRow> People(IReadOnlyList<TatDashboardCase> cases, TatAgencyBands.Bands bands, bool hideNames, DateTime? now = null)
    {
        if (hideNames) return [];
        var month = now is { } n ? new DateTime(n.Year, n.Month, 1) : (DateTime?)null;
        var rows = new Dictionary<(string Module, string Id), Acc>();
        foreach (var c in cases)
        {
            // 2026-12-25: a co-assessor (co-consultant) shares the site part with the lead.
            var people = new[] { "desk", "site" }.Select(slot => (Slot: slot, Of: Person(c, slot)))
                .Concat((c.People?.CoAssessorIds ?? []).Where(co => !Same(co, c.People?.SiteAssessorId))
                    .Select(co => (Slot: "site", Of: ((string?)co, c.People!.CoAssessorNames.GetValueOrDefault(co.ToUpperInvariant())))));
            foreach (var (slot, (id, name)) in people)
            {
                if (string.IsNullOrWhiteSpace(id) || (c.Module == TatDashboardData.Handholding && slot == "desk")) continue;
                var key = (c.Module, id.Trim().ToUpperInvariant());
                if (!rows.TryGetValue(key, out var a)) rows[key] = a = new Acc(c.Module, id.Trim());
                a.Name ??= string.IsNullOrWhiteSpace(name) ? null : name.Trim();
                a.AgencyId ??= c.AgencyId?.Trim();
                if (slot == "desk") a.Desk = true; else a.Site = true;
                a.AgencyName ??= string.IsNullOrWhiteSpace(c.AgencyName) ? null : c.AgencyName.Trim();
                if (c.Open && a.Cases.Add(c.Id))
                {
                    if (c.People?.Milestone is { } m and >= 1 and <= 3) a.Milestones[m - 1]++;
                    // 2026-12-25: the lead holds it (its owner), and so does a co-assessor while the site part runs, as on their own dashboards.
                    var holds = Same(c.OwnerId, id) || (Same(c.OwnerId, c.People?.SiteAssessorId) && slot == "site" && TatDashboardOwners.PersonSlot(c.Module, c.Status) == "site");
                    if (holds) a.WithNow++;
                    if (c.Delayed && holds) a.LateDays.Add(c.LateDays!.Value);
                }
                foreach (var s in (c.Steps ?? []).Where(s => s.Kind == TatDashboardStep.StatusKind && TatDashboardOwners.PersonSlot(c.Module, s.Key) == slot))
                {
                    if (s.Done) a.Finished++;
                    if (s.Done && month is not null && s.EndedOn >= month) a.FinishedMonth++;
                    if (s.TatDays is not null && (s.Done || s.Late))
                    {
                        a.Checks++;
                        if (s.Late) a.Breaching++;
                    }
                }
            }
        }
        return rows.Values.Select(a => new PersonRow(a.Module, PersonType(a.Module), a.Id, a.Name, a.AgencyId, a.AgencyName, a.Cases.Count, a.LateDays.Count, a.Finished,
                a.Checks, a.Checks - a.Breaching, Percent(a.Checks - a.Breaching, a.Checks),
                a.Module == TatDashboardData.Handholding ? a.Milestones : [], Average(a.LateDays), bands.Of(a.Checks, a.Breaching),
                a.Module is TatDashboardData.Assessment or TatDashboardData.Surveillance ? (a.Desk && a.Site ? "both" : a.Desk ? "desktop" : "site") : null)
                { WithNow = a.WithNow, FinishedMonth = a.FinishedMonth })
            .OrderByDescending(p => p.LateNow).ThenByDescending(p => p.Open).ThenBy(p => p.Name ?? p.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private sealed class Acc(string module, string id)
    {
        public string Module { get; } = module;
        public string Id { get; } = id;
        public string? Name { get; set; }
        public string? AgencyId { get; set; }
        public string? AgencyName { get; set; }
        public HashSet<long> Cases { get; } = [];
        public int[] Milestones { get; } = new int[3];
        public List<double> LateDays { get; } = [];
        public int Finished { get; set; }
        public int FinishedMonth { get; set; }
        public int WithNow { get; set; }
        public int Checks { get; set; }
        public int Breaching { get; set; }
        public bool Desk { get; set; }
        public bool Site { get; set; }
    }
}
