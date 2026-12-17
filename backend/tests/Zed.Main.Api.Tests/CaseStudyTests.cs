using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-17 (handholding case study): the Admin's settings (Case Study Settings on main) and the before/after figures of
/// ConsultancyBasicInformation milestone 1 against milestone 3.
/// </summary>
public sealed class CaseStudyTests
{
    private static ReportPages.BasicRow Row(params (string K, string V)[] values)
    {
        var row = new ReportPages.BasicRow();
        foreach (var (k, v) in values) typeof(ReportPages.BasicRow).GetProperty(k)!.SetValue(row, v);
        return row;
    }

    [Fact]
    public void The_defaults_round_trip_and_fit_the_settings_row()
    {
        var text = CaseStudySettings.Serialize(CaseStudySettings.Defaults);
        Assert.True(text.Length <= 2000, text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var back = CaseStudySettings.Parse(text);
        Assert.Equal(CaseStudySettings.Catalogue.Select(g => g.Key), back.Groups.Select(g => g.Key));
        Assert.Null(CaseStudySettings.Problem(back));
        Assert.True(back.Groups.Count(g => g.Headline is not null) <= CaseStudySettings.MaxHeadlines);
    }

    [Fact]
    public void Broken_or_empty_settings_read_as_the_defaults()
    {
        Assert.Same(CaseStudySettings.Defaults, CaseStudySettings.Parse(null));
        Assert.Same(CaseStudySettings.Defaults, CaseStudySettings.Parse("{not json"));
    }

    [Fact]
    public void Normalise_drops_unknown_figures_and_keeps_every_group_once_in_order()
    {
        var o = CaseStudySettings.Defaults with
        {
            Groups = [new CaseStudyGroup("SAFETY", ["NumOfAccedents", "Nonsense"], "pie", "Nonsense")],
            PhotoCompare = "x", PhotosPerSection = 7, JourneyShows = "x", Email = true, Unit = false,
        };
        var n = CaseStudySettings.Normalise(o);
        Assert.Equal(CaseStudySettings.Catalogue.Select(g => g.Key), n.Groups.Select(g => g.Key));
        var safety = n.Groups[0];
        Assert.Equal(["NumOfAccedents"], safety.Fields);
        Assert.Equal(CaseStudySettings.Catalogue[0].Charts[0], safety.Chart);
        Assert.Null(safety.Headline);
        Assert.Equal(CaseStudySettings.CompareM1M3, n.PhotoCompare);
        Assert.Equal(1, n.PhotosPerSection);
        Assert.Equal(CaseStudySettings.JourneyGaps, n.JourneyShows);
        Assert.False(n.Email); // no e-mail of a page the unit cannot open
    }

    [Fact]
    public void Problems_are_named_before_saving()
    {
        var d = CaseStudySettings.Defaults;
        Assert.Equal("Please send the settings.", CaseStudySettings.Problem(null));
        Assert.Equal("Switch on at least one section.",
            CaseStudySettings.Problem(d with { Results = false, Journey = false, Photos = false, Owner = false, Team = false }));
        Assert.Equal("Unknown group of figures.", CaseStudySettings.Problem(d with { Groups = [new CaseStudyGroup("nope", [], "bars", null)] }));
        var safety = d.Groups.First(g => g.Key == "safety");
        Assert.Equal("Unknown figure.", CaseStudySettings.Problem(d with { Groups = [safety with { Fields = ["Nonsense"] }] }));
        Assert.Equal("That chart cannot be used for this group.", CaseStudySettings.Problem(d with { Groups = [safety with { Chart = "pie" }] }));
        Assert.Equal("A headline tile must be one of the group's ticked figures.",
            CaseStudySettings.Problem(d with { Groups = [safety with { Fields = [], Headline = "NumOfAccedents" }] }));
        var energy = d.Groups.First(g => g.Key == "energy");
        Assert.Equal("The energy mix cannot be a headline tile.",
            CaseStudySettings.Problem(d with { Groups = [energy with { Fields = [CaseStudySettings.EnergyMix], Headline = CaseStudySettings.EnergyMix }] }));
        var six = CaseStudySettings.Catalogue.Take(6).Select(g => new CaseStudyGroup(g.Key, [g.Fields.First(f => f.Key != CaseStudySettings.EnergyMix).Key],
            g.Charts[0], g.Fields.First(f => f.Key != CaseStudySettings.EnergyMix).Key)).ToList();
        Assert.Equal($"At most {CaseStudySettings.MaxHeadlines} headline tiles.", CaseStudySettings.Problem(d with { Groups = six }));
        Assert.Equal("Photos per section: 1, 2 or all.", CaseStudySettings.Problem(d with { PhotosPerSection = 3 }));
    }

    [Theory]
    [InlineData("1,85,000", "185000")]
    [InlineData("₹ 2,40,000", "240000")]
    [InlineData("4.6 %", "4.6")]
    [InlineData("10 Cr", "10")]
    [InlineData("Nil", null)]
    [InlineData("", null)]
    public void Numbers_are_read_from_the_answers_as_entered(string text, string? expected) =>
        Assert.Equal(expected is null ? null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ReportPages.Number(text));

    [Fact]
    public void A_count_changes_by_per_cent_of_the_baseline_and_is_good_when_it_moves_the_better_way()
    {
        var accidents = CaseStudySettings.Field("NumOfAccedents")!;
        var f = ReportPages.Figure(accidents, Row(("NumOfAccedents", "6")), Row(("NumOfAccedents", "1")))!;
        Assert.Equal(-83.3m, f.Change);
        Assert.Equal("pct", f.ChangeKind);
        Assert.Equal("good", f.Tone);
        Assert.Equal("bad", ReportPages.Tone("lower", 1, 6));
        Assert.Equal("flat", ReportPages.Tone("higher", 3, 3));
        // From a baseline of 0 there is no per cent change; blank at both milestones is no figure at all.
        Assert.Equal((null, null), ReportPages.Change(accidents, 0, 4));
        Assert.Null(ReportPages.Figure(accidents, Row(), Row()));
    }

    [Fact]
    public void On_time_in_full_changes_by_points_of_its_share_of_all_deliveries()
    {
        var otif = CaseStudySettings.Field("NumOfDeliveriesOntimeFull")!;
        var f = ReportPages.Figure(otif,
            Row(("NumOfDeliveriesOntimeFull", "178"), ("NumOfDeliveries", "240")),
            Row(("NumOfDeliveriesOntimeFull", "226"), ("NumOfDeliveries", "240")))!;
        Assert.Equal("pts", f.ChangeKind);
        Assert.Equal(20.0m, f.Change); // 74.2 % → 94.2 %
        Assert.Equal(240m, f.BeforeOf);
    }

    [Fact]
    public void The_energy_mix_lists_only_the_sources_used_at_either_milestone()
    {
        var mix = ReportPages.Mix(Row(("ElectriTotConsumpPer", "90"), ("FossilTotConsumpPer", "10")),
            Row(("ElectriTotConsumpPer", "70"), ("SolarTotConsumpPer", "30")))!;
        Assert.Equal(["Electri", "Solar", "Fossil"], mix.Before.Select(s => s.Source));
        Assert.Equal([70m, 30m, 0m], mix.After.Select(s => s.Share));
        Assert.Null(ReportPages.Mix(Row(), Row()));
    }

    [Fact]
    public void Groups_leave_out_figures_blank_at_both_milestones_and_groups_with_nothing_to_show()
    {
        var groups = ReportPages.Groups(CaseStudySettings.Defaults, Row(("NumOfAccedents", "6")), Row(("NumOfAccedents", "1")));
        var safety = Assert.Single(groups);
        Assert.Equal("safety", safety.Key);
        Assert.Equal(["NumOfAccedents"], safety.Figures.Select(f => f.Key));
    }
}
