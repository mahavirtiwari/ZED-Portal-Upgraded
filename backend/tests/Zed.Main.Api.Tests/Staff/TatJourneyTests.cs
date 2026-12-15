using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;
using Bands = Zed.Portal.Features.Staff.TatDashboard.TatAgencyBands.Bands;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-15 (approved TAT dashboard v3): each module's journey (open cases per stage, per handholding milestone, the unit's time
/// apart), the milestone-wise TAT, the late cases, the milestone filter, and the organisation scorecards and people rows.
/// </summary>
public sealed class TatJourneyTests
{
    private const string Hh = TatDashboardData.Handholding;
    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0);
    private static readonly TatDashboardFilter All = new(null, null, null, null, null, null, null);
    private static readonly Bands Bands = new(10, 20, 50);

    private static TatDashboardStep Step(string key, int order, double days, int? tat, bool done, string agency = "CO1") =>
        new(TatDashboardStep.StatusKind, key, $"Stage {key}", order, days, tat, done, done ? Now.AddDays(-1) : null, agency, "Gamma Consultants");

    /// <summary>A handholding case at <paramref name="status"/>, in milestone <paramref name="milestone"/>, <paramref name="late"/> days past its TAT.</summary>
    private static TatDashboardCase Case(long id, string status, int milestone, double? late, string owner, string? consultant = "C1",
        bool open = true, IReadOnlyList<TatDashboardStep>? steps = null) =>
        new(Hh, id, $"ZEDH{id}", $"Unit {id}", "9", "UTTAR PRADESH", "Bronze", "Bronze", status, $"Stage {status}", 1, owner,
            owner == TatDashboardOwners.Consultant ? consultant : null, owner == TatDashboardOwners.Consultant ? "Ravi" : null, Now.AddDays(-30), open,
            late is null ? 4 : 15 + late.Value, late is null ? null : 15, late is null ? null : 15, late, Steps: steps ?? [], AgencyId: "CO1", AgencyName: "Gamma Consultants",
            People: new TatCasePeople(null, null, consultant, consultant is null ? null : "Ravi", milestone, milestone))
        {
            EndTatDays = 45,
            EndFrom = Now.AddDays(-30),
        };

    private static TatDashboardSet Set(params TatDashboardCase[] cases) => new(Now, cases, [])
    {
        StatusTats = [new(Hh, "Bronze", "8", 3), new(Hh, "Bronze", "8", 5, Milestone: 2), new(Hh, "Bronze", "9", 15)],
    };

    private static TatDashboardCase[] Sample() =>
    [
        Case(1, "9", 1, 3, TatDashboardOwners.Consultant, steps: [Step("1", 1, 2, 3, true), Step("8", 2, 4, 3, true), Step("9", 3, 18, 15, false)]),
        Case(2, "9", 2, -5, TatDashboardOwners.Consultant, steps: [Step("9", 3, 10, 15, false)]),
        Case(3, "16", 1, 2, TatDashboardOwners.Msme),
        Case(4, "100", 1, null, TatDashboardOwners.Msme, open: false, steps: [Step("9", 3, 12, 15, true)]) with { ClosedOn = Now.AddDays(-2), ClosedWithin = true },
    ];

    [Fact]
    public void The_journey_counts_the_open_cases_per_stage_and_milestone_and_keeps_the_units_time_apart()
    {
        var s = TatDashboardSummary.Build(Set(Sample()), All with { Module = Hh }, false, Now);
        var stages = s.Journey.ToDictionary(x => x.Status);
        Assert.Equal(["1", "8", "9", "13", "15", "16"], s.Journey.Select(x => x.Status));

        var nine = stages["9"];
        Assert.Equal((TatDashboardOwners.Consultant, false), (nine.Owner, nine.UnitHeld));
        Assert.Equal([0, 1, 2, 3], nine.Counts.Select(c => c.Milestone));
        Assert.Equal((2, 1, 1, 15.0), (nine.Counts[0].Cases, nine.Counts[0].Within, nine.Counts[0].Delayed, nine.Counts[0].TatDays));
        Assert.Equal((1, 1), (nine.Counts[1].Cases, nine.Counts[1].Delayed));
        Assert.Equal((1, 1), (nine.Counts[2].Cases, nine.Counts[2].Within));
        Assert.Equal(0, nine.Counts[3].Cases);

        // No case at stage 8: its TAT from Administration → TAT, the milestone's own days where set.
        Assert.Equal((0, 3.0), (stages["8"].Counts[0].Cases, stages["8"].Counts[0].TatDays));
        Assert.Equal(5.0, stages["8"].Counts[2].TatDays);
        Assert.Equal(3.0, stages["8"].Counts[3].TatDays);

        // The unit's acceptance: its own time, not a team's late case.
        Assert.True(stages["16"].UnitHeld);
        Assert.Equal(1, stages["16"].Counts[0].Delayed);
        Assert.Equal(["ZEDH1"], s.LateCases.Select(c => c.ZedId));
        Assert.Equal(1, s.LateCases[0].Milestone);
    }

    [Fact]
    public void The_milestone_filter_keeps_that_milestones_handholding_cases_only()
    {
        var other = new TatDashboardCase(TatDashboardData.Assessment, 9, "ZEDA9", null, "9", null, "Silver", "Silver", "3", "Desktop", 1, TatDashboardOwners.Assessor,
            null, null, Now.AddDays(-5), true, 5, 3, 3, 2);
        var s = TatDashboardSummary.Build(Set([.. Sample(), other]), All with { Milestone = 2 }, false, Now);
        Assert.All(s.Journey, x => Assert.Equal(Hh, x.Module));
        Assert.All(s.Journey, x => Assert.Equal([0], x.Counts.Select(c => c.Milestone)));
        Assert.Equal((1, 1), (s.Journey.Single(x => x.Status == "9").Counts[0].Cases, s.Journey.Single(x => x.Status == "9").Counts[0].Within));
        Assert.Equal(5.0, s.Journey.Single(x => x.Status == "8").Counts[0].TatDays);
        Assert.Empty(s.LateCases);
    }

    [Fact]
    public void The_milestones_show_open_late_and_completed_against_the_end_to_end_TAT()
    {
        var rows = TatDashboardJourney.Milestones(Sample(), Now);
        Assert.Equal([1, 2, 3], rows.Select(r => r.Milestone));
        var m1 = rows[0];
        // Case 3 waits on the unit: open, but neither late nor on time.
        Assert.Equal((2, 1, 0, 0.0), (m1.Open, m1.Late, m1.Within, m1.OnTimePercent));
        Assert.Equal((1, 1), (m1.Completed, m1.CompletedWithin));
        Assert.Equal((30.0, 45.0), (m1.OpenDays, m1.EndTatDays));
        Assert.Equal(["1", "8", "9"], m1.OpenStages.Select(x => x.Status));
        Assert.Equal(["9"], m1.CompletedStages.Select(x => x.Status));
        Assert.Equal((1, 0, 1, 100.0), (rows[1].Open, rows[1].Late, rows[1].Within, rows[1].OnTimePercent));
        Assert.Equal((0, 0, null), (rows[2].Open, rows[2].Completed, rows[2].OnTimePercent));
    }

    [Fact]
    public void The_organisations_and_their_consultants_are_scored_and_names_hidden_where_the_login_hides_them()
    {
        var cases = Sample();
        var orgs = TatDashboardPeople.Organisations(cases, [], Bands, false);
        var co = Assert.Single(orgs);
        Assert.Equal(("CO1", "Gamma Consultants", 3, 1), (co.Id, co.Name, co.Open, co.LateNow));   // case 3 is the unit's: not the organisation's late
        // Stages its people hold: the consultant's site visit (8 is the CO's quality check; 1 is the operation admin's).
        Assert.Contains(co.Stages, s => s.Key == "9" && s.Owner == TatDashboardOwners.Consultant && s.Steps == 3 && s.Late == 1);
        Assert.DoesNotContain(co.Stages, s => s.Key == "1");
        Assert.Equal(["Ravi"], co.People);
        Assert.Equal(1, co.PeopleCount);

        var person = Assert.Single(TatDashboardPeople.People(cases, Bands, false));
        Assert.Equal(("C1", TatDashboardOwners.Consultant, "CO1"), (person.Id, person.Type, person.AgencyId));
        Assert.Equal((3, 1, 1), (person.Open, person.LateNow, person.Finished));   // case 3 (the unit's acceptance) names him too
        Assert.Equal([2, 1, 0], person.Milestones);
        Assert.Equal((2, 1), (person.Checks, person.Within));   // his site visits: one past the TAT now, one finished within

        Assert.Empty(TatDashboardPeople.People(cases, Bands, true));
        var hidden = Assert.Single(TatDashboardPeople.Organisations(cases, [], Bands, true));
        Assert.Equal((null, null, 0), (hidden.Id, hidden.Name, hidden.People.Count));
    }

    [Fact]
    public void The_status_days_carry_the_handholding_milestones_own_days_from_Administration()
    {
        var rules = new TatRules([new("Bronze", "8", 3), new("Bronze", "8", 5, Milestone: 2)], []);
        var tats = TatDashboardData.StatusTatsOf(Hh, TatCatalog.TimedStatuses(Zed.Core.Http.PortalSystem.Consultancy), rules, Sample());
        Assert.Equal([(0, 3), (1, 3), (2, 5), (3, 3)], tats.Where(t => t.Status == "8").OrderBy(t => t.Milestone).Select(t => (t.Milestone, t.Days)));
        // Other modules have no milestones.
        Assert.All(TatDashboardData.StatusTatsOf(TatDashboardData.Assessment, TatCatalog.TimedStatuses(Zed.Core.Http.PortalSystem.Main), rules, Sample()),
            t => Assert.Equal(0, t.Milestone));
    }

    // ---- 2026-12-15 (approved Assessment mock-up) ----

    private const string As = TatDashboardData.Assessment;

    /// <summary>An assessment case at <paramref name="status"/> held by <paramref name="owner"/>, <paramref name="late"/> days past its TAT.</summary>
    private static TatDashboardCase Assess(long id, string level, string status, string owner, double? late, bool open = true,
        IReadOnlyList<TatDashboardStep>? steps = null, string? desk = "DA1", string? site = null) =>
        new(As, id, $"ZEDA{id}", $"Unit {id}", "9", "UTTAR PRADESH", level, level, status, $"Stage {status}", 1, owner, null, null, Now.AddDays(-40), open,
            late is null ? 2 : 5 + late.Value, 5, 5, late, Steps: steps ?? [], AgencyId: "AG1", AgencyName: "Quality Assessors",
            People: new TatCasePeople(desk, desk is null ? null : "Asha", site, site is null ? null : "Vikram", 1))
        {
            EndTatDays = 90,
            EndFrom = Now.AddDays(-40),
        };

    [Fact]
    public void The_assessment_journey_splits_the_first_status_by_owner_and_the_non_conformance_into_the_units_time_and_the_review()
    {
        TatDashboardCase[] cases =
        [
            Assess(1, "SILVER", "1", TatDashboardOwners.Msme, 4),
            Assess(2, "SILVER", "1", TatDashboardOwners.OperationAdmin, 2),
            Assess(3, "SILVER", "1", TatDashboardOwners.Agency, -1),
            Assess(4, "SILVER", "4", TatDashboardOwners.Msme, 6),
            Assess(5, "SILVER", "4", TatDashboardOwners.Assessor, 1),
            Assess(6, "SILVER", "4", TatDashboardOwners.Assessor, -2),
        ];
        var s = TatDashboardSummary.Build(new TatDashboardSet(Now, cases, []), All with { Module = As }, false, Now);

        var first = s.Journey.Where(x => x.Status == "1").ToList();
        Assert.Equal([TatDashboardOwners.Msme, TatDashboardOwners.OperationAdmin, TatDashboardOwners.Agency], first.Select(x => x.Part));
        Assert.Equal([true, false, false], first.Select(x => x.UnitHeld));
        Assert.Equal([1, 1, 1], first.Select(x => x.Counts[0].Cases));
        Assert.Equal((0, 1), (first[2].Counts[0].Delayed, first[2].Counts[0].Within));
        Assert.All(first, x => Assert.Equal("allotment", x.Phase));

        var nc = s.Journey.Single(x => x.Status == "4");
        Assert.True(nc.Shared);
        Assert.False(nc.UnitHeld);
        Assert.Equal(("desktop", TatDashboardOwners.Assessor), (nc.Phase, nc.Owner));
        // Three cases: one with the unit (its time, never late against the assessor), two in review (one late).
        Assert.Equal((3, 1, 1, 1), (nc.Counts[0].Cases, nc.Counts[0].WithUnit, nc.Counts[0].Delayed, nc.Counts[0].Within));
        Assert.Equal(4.5, nc.Counts[0].AverageDays);   // the review's days (6 and 3), not the unit's 11
        Assert.Equal("site", s.Journey.Single(x => x.Status == "14").Phase);

        // The late list leaves the unit's time out.
        Assert.DoesNotContain(s.LateCases, c => c.ZedId is "ZEDA1" or "ZEDA4");
    }

    [Fact]
    public void The_levels_show_open_late_and_certified_against_the_end_to_end_TAT_with_where_the_days_go()
    {
        TatDashboardCase[] cases =
        [
            Assess(1, "SILVER", "3", TatDashboardOwners.Assessor, 2, steps: [Step("1", 1, 6, 5, true), Step("3", 3, 7, 5, false)]),
            Assess(2, "SILVER", "8", TatDashboardOwners.Assessor, -1),
            Assess(3, "SILVER", "16", TatDashboardOwners.Msme, null, open: false, steps: [Step("1", 1, 4, 5, true), Step("9", 9, 20, 15, true)])
                with { ClosedOn = Now.AddDays(-10), ClosedWithin = true },
            Assess(4, "BRONZE", "5", TatDashboardOwners.Agency, -3),
        ];
        var rows = TatDashboardJourney.Levels(cases, Now);
        Assert.Equal(["BRONZE", "SILVER"], rows.Select(r => r.Level));
        Assert.True(rows[0].DesktopOnly);
        Assert.False(rows[1].DesktopOnly);

        var silver = rows[1];
        Assert.Equal((2, 1, 1, 50.0), (silver.Open, silver.Late, silver.Within, silver.OnTimePercent));
        Assert.Equal((1, 1), (silver.Certified, silver.CertifiedWithin));
        Assert.Equal((40.0, 30.0, 90.0), (silver.OpenDays, silver.CertifiedDays, silver.EndTatDays));
        Assert.Equal(["1", "3"], silver.OpenStages.Select(x => x.Status));
        Assert.Equal([("1", 4.0), ("9", 20.0)], silver.CertifiedStages.Select(x => (x.Status, x.Days)));

        // Shown only with the Assessment module.
        var s = TatDashboardSummary.Build(new TatDashboardSet(Now, [.. cases, .. Sample()], []), All with { Module = Hh }, false, Now);
        Assert.Empty(s.Levels);
        Assert.Equal(2, TatDashboardSummary.Build(new TatDashboardSet(Now, cases, []), All, false, Now).Levels.Count);

        // A level card opens that level's open cases.
        var (rows2, total) = TatDashboardSummary.Cases(new TatDashboardSet(Now, cases, []), All, new TatDashboardPick("open", As, null, null, null, null, null, Level: "silver"));
        Assert.Equal(2, total);
        Assert.Equal(["ZEDA1", "ZEDA2"], rows2.Select(r => r.ZedId).OrderBy(z => z, StringComparer.Ordinal));
    }

    [Fact]
    public void The_assessors_carry_their_role_desktop_site_or_both()
    {
        TatDashboardCase[] cases =
        [
            Assess(1, "SILVER", "3", TatDashboardOwners.Assessor, 1, desk: "DA1"),
            Assess(2, "SILVER", "9", TatDashboardOwners.Assessor, 1, desk: "DA2", site: "DA1"),
            Assess(3, "SILVER", "9", TatDashboardOwners.Assessor, 1, desk: null, site: "SA1"),
        ];
        var people = TatDashboardPeople.People(cases, Bands, false).ToDictionary(p => p.Id);
        Assert.Equal(("both", "desktop", "site"), (people["DA1"].Role, people["DA2"].Role, people["SA1"].Role));
        Assert.Null(Assert.Single(TatDashboardPeople.People(Sample(), Bands, false)).Role);
    }
}
