using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-17 (handholding case study): the Admin's settings (Case Study Settings on main) and the before/after figures of
/// ConsultancyBasicInformation before (milestone 1) and after (the last milestone). 2026-12-23: the redesigned pages.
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
            PhotosPerSection = 7, Email = true, Unit = false,
        };
        var n = CaseStudySettings.Normalise(o);
        Assert.Equal(CaseStudySettings.Catalogue.Select(g => g.Key), n.Groups.Select(g => g.Key));
        var safety = n.Groups[0];
        Assert.Equal(["NumOfAccedents"], safety.Fields);
        Assert.Equal(CaseStudySettings.Catalogue[0].Charts[0], safety.Chart);
        Assert.Null(safety.Headline);
        Assert.Equal(1, n.PhotosPerSection);
        Assert.False(n.Email); // no e-mail of a page the unit cannot open
    }

    [Fact]
    public void Problems_are_named_before_saving()
    {
        var d = CaseStudySettings.Defaults;
        Assert.Equal("Please send the settings.", CaseStudySettings.Problem(null));
        Assert.Equal("Switch on at least one section.",
            CaseStudySettings.Problem(d with { Results = false, Photos = false, Owner = false, Savings = d.Savings with { Show = false } }));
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

    // ---------- 2026-12-23: the savings and the Admin's own fields ----------

    private static HandholdingBasicForm.Field Own(string key, string at1, string at3, string? use = null, string? better = null, string? figure = null, string type = "number") =>
        new(key, key + " name", type, null, use, better, figure, at1, at3);

    private static List<HandholdingBasicForm.Section> Form(params HandholdingBasicForm.Section[] more) => [.. HandholdingBasicForm.Standard, .. more];

    private static HandholdingBasicForm.Section SavingsSection(bool on = true) => new("sec_savings", true, on, 3, "Savings",
        [Own("cf_ot", "", "1,80,000", "saving"), Own("cf_energy", "", "420000", "saving", figure: "TotalCost"), Own("cf_none", "", "0", "saving"), Own("cf_text", "", "9", null)]);

    [Fact]
    public void The_savings_are_added_up_the_biggest_first_with_the_figure_behind_them()
    {
        var before = Row(("TotalCost", "1,90,000"));
        var after = Row(("TotalCost", "1,55,000"), ("TurnOver", "1,25,00,000"));
        var s = ReportPages.Savings(Form(SavingsSection()), CaseStudySavings.Standard, before, after)!;
        Assert.Equal(["cf_energy", "cf_ot"], s.Items.Select(i => i.Key));
        Assert.Equal((600000m, 50000m, 4.8m), (s.Total, s.Monthly, s.TurnoverShare));
        Assert.Equal("TotalCost", Assert.Single(s.Figures).Key);
        Assert.Equal("TotalCost", s.Items[0].Figure);

        // The Admin's ticks; a turnover that is not a plain amount gives no share; the figure of a section switched off is not shown.
        Assert.Equal(420000m, ReportPages.Savings(Form(SavingsSection()), CaseStudySavings.Standard with { Hidden = ["cf_ot"] }, before, after)!.Total);
        Assert.Null(ReportPages.Savings(Form(SavingsSection()), CaseStudySavings.Standard, before, Row(("TurnOver", "10 Cr")))!.TurnoverShare);
        var off = Form(SavingsSection()).Select(x => x.Key == "energyManagement" ? x with { On = false } : x).ToList();
        Assert.Empty(ReportPages.Savings(off, CaseStudySavings.Standard, before, after)!.Figures);
        Assert.Null(ReportPages.Savings(Form(SavingsSection(false)), CaseStudySavings.Standard, before, after));
        Assert.Null(ReportPages.Savings(Form(), CaseStudySavings.Standard, before, after));
    }

    [Fact]
    public void The_groups_follow_the_cases_form_names_order_sections_off_and_own_fields()
    {
        var groups = ReportPages.Groups(CaseStudySettings.Defaults, Row(("NumOfAccedents", "6"), ("TurnOver", "100")), Row(("NumOfAccedents", "1"), ("TurnOver", "120")));
        var form = new List<HandholdingBasicForm.Section>
        {
            new("financialPerformance", false, true, null, "Money", [Own("cf_orders", "10", "15", "compare", "higher")]),
            new("occupationalSafety", false, false, null, null, []),
            new("sec_green", true, true, null, "Green", [Own("cf_trees", "4", "2", "compare", "higher"), Own("cf_note", "a", "b", type: "text")]),
        };
        var shown = ReportPages.WithOwnFields(groups, form, 3, f => f.CaseStudy == "compare");
        Assert.Equal([("finance", "Money"), ("sec_green", "Green")], shown.Select(g => (g.Key, g.Label!)));
        var orders = shown[0].Figures.Single(f => f.Key == "cf_orders");
        Assert.Equal(("cf_orders name", 50m, "good"), (orders.Label, orders.Change, orders.Tone));
        Assert.Equal("bad", Assert.Single(shown[1].Figures).Tone);
        // Milestone 1's report: its own answers only.
        Assert.Equal("", ReportPages.WithOwnFields(groups, form, 1, _ => true).Single(g => g.Key == "finance").Figures.Single(f => f.Key == "cf_orders").After);
    }

    [Fact]
    public void Settings_saved_before_the_savings_page_have_it_as_standard()
    {
        var old = System.Text.Json.Nodes.JsonNode.Parse(CaseStudySettings.Serialize(CaseStudySettings.Defaults))!.AsObject();
        Assert.True(old.Remove("savings"));
        Assert.Equal((true, true, true), CaseStudySettings.Parse(old.ToJsonString()).Savings is var s ? (s.Show, s.Headline, s.Figures) : default);
    }

    [Fact]
    public void Groups_leave_out_figures_blank_at_both_milestones_and_groups_with_nothing_to_show()
    {
        var groups = ReportPages.Groups(CaseStudySettings.Defaults, Row(("NumOfAccedents", "6")), Row(("NumOfAccedents", "1")));
        var safety = Assert.Single(groups);
        Assert.Equal("safety", safety.Key);
        Assert.Equal(["NumOfAccedents"], safety.Figures.Select(f => f.Key));
    }

    /// <summary>2026-12-23: settings saved before the redesign (journey, technology, team, the milestones compared) keep every other choice.</summary>
    [Fact]
    public void Settings_saved_before_the_redesign_are_read_without_what_it_removed()
    {
        const string old = """
            {"results":true,"journey":true,"photos":false,"technology":true,"owner":true,"team":true,
             "groups":[{"key":"safety","fields":["NumOfNearMisses"],"chart":"table","headline":"NumOfNearMisses"}],
             "photoCompare":"m1m2m3","evidencePhotos":false,"photosPerSection":2,"journeyShows":"all","unit":true,"co":false,"admin":true,"email":false}
            """;
        var o = CaseStudySettings.Parse(old);
        Assert.Equal((true, false, true), (o.Results, o.Photos, o.Owner));
        Assert.Equal(("table", "NumOfNearMisses"), (o.Groups[0].Chart, o.Groups[0].Headline));
        Assert.Equal((false, 2), (o.EvidencePhotos, o.PhotosPerSection));
        Assert.Equal((true, false, true, false), (o.Unit, o.Co, o.Admin, o.Email));
        var text = CaseStudySettings.Serialize(o);
        Assert.DoesNotContain("journey", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("photoCompare", text, StringComparison.OrdinalIgnoreCase);
        Assert.Null(CaseStudySettings.Problem(o));
    }

    /// <summary>2026-12-23 (the user: "show only improvement after handholding"): a headline that did not improve has no tile.</summary>
    [Fact]
    public void Headline_tiles_are_only_figures_that_improved()
    {
        var o = CaseStudySettings.Defaults;
        var groups = ReportPages.Groups(o, Row(("NumOfAccedents", "6"), ("Defects", "2"), ("TurnOver", "100")), Row(("NumOfAccedents", "1"), ("Defects", "3"), ("TurnOver", "100")));
        Assert.Equal(["NumOfAccedents"], ReportPages.Headlines(o, groups).Select(f => f.Key));
    }

    [Fact]
    public void On_time_in_full_is_better_only_when_its_share_of_the_deliveries_is()
    {
        var otif = CaseStudySettings.Field("NumOfDeliveriesOntimeFull")!;
        var f = ReportPages.Figure(otif,
            Row(("NumOfDeliveriesOntimeFull", "180"), ("NumOfDeliveries", "200")),
            Row(("NumOfDeliveriesOntimeFull", "190"), ("NumOfDeliveries", "300")))!;
        Assert.Equal("bad", f.Tone); // 90 % → 63.3 %, though more were delivered on time
    }

    [Fact]
    public void The_plant_address_and_the_nic_codes_are_read_as_on_the_certificate()
    {
        var row = new ReportPages.CaseUnitRow
        {
            PAddress = "Plot 1, Panki, ", PDistrictName = "KANPUR NAGAR", PStateName = "UTTAR PRADESH", PPin = "208020",
            TwoDigitActivity = "24", SectorName = "Manufacture of basic metals", FourDigitActivity = "2431 - Casting of iron and steel", FiveDigitActivity = "24311",
        };
        Assert.Equal("Plot 1, Panki, KANPUR NAGAR, UTTAR PRADESH-208020", ReportPages.Address(row));
        Assert.Equal([("24", "Manufacture of basic metals"), ("2431", "Casting of iron and steel"), ("24311", "")],
            ReportPages.Nic(row).Select(n => (n.Code, n.Description)));
        Assert.Equal("", ReportPages.Address(new ReportPages.CaseUnitRow()));
        Assert.Empty(ReportPages.Nic(new ReportPages.CaseUnitRow()));
    }

    [Fact]
    public void The_site_exterior_photo_is_kept_by_its_name_and_the_others_under_their_type()
    {
        static ReportPages.PhotoRow Photo(string name, string type) => new() { PhotoId = "abc", Name = name, PhotoType = type };
        Assert.Equal("consultancymobileapi/SaPhotos/ZEDMSME1/Silver/Site Exterior Photo_abc.jpg",
            ReportPages.FileOf("ZEDMSME1", "Silver", Photo("Site Exterior Photo", "Open Meeting"), ".jpg"));
        Assert.Equal("consultancymobileapi/SaPhotos/ZEDMSME1/Silver/SiteTour/abc.jpg", ReportPages.FileOf("ZEDMSME1", "Silver", Photo("1. Gate - photo 1", "SiteTour"), ".jpg"));
    }
}
