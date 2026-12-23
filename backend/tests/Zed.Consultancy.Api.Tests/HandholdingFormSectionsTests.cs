using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Forms;
using Zed.Main.Api.Tests;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-23 (approved design app-forms-sections-design.html): Admin → App Forms, the handholding form: sections added, renamed,
/// moved, switched off and deleted; a field asked at one milestone; its use in the case study.
/// </summary>
public sealed class HandholdingFormSectionsTests : IDisposable
{
    private const string Form = AppFormCatalogue.ConsultantBasicInfo;
    private const string Url = $"/api/staff/settings/app-forms/{Form}";
    private readonly TestHost _host = new();
    private readonly List<AppFormFieldRow> _rows = [];
    private bool _answers;

    public HandholdingFormSectionsTests()
    {
        ConsultancyLogin.Setup(_host);
        _host.Sql.Queries[SqlAppFormStore.FieldsSql] = _ => _rows.ToList();
        _host.Sql.Queries["SELECT TOP (1) 1 FROM dbo.V4AppFormValues"] = _ => _answers ? [1] : [];
    }

    public void Dispose() => _host.Dispose();

    private static string? Value(object? args, string name) => args?.GetType().GetProperty(name)?.GetValue(args) switch
    {
        Dapper.DbString s => s.Value,
        var v => v?.ToString(),
    };

    private void Section(string key, string label, string? milestone = null, bool enabled = true, int order = 200) =>
        _rows.Add(new AppFormFieldRow(Form, AppFormSections.Prefix + key, true, label, null, AppFormSections.Type, null, enabled, order, null, null, "ADMIN1", DateTime.UtcNow, Milestones: milestone));

    private void Own(string key, string section, string? milestone = null, string? caseStudy = null, string type = "number") =>
        _rows.Add(new AppFormFieldRow(Form, key, true, key, null, type, false, true, 10, section, null, "ADMIN1", DateTime.UtcNow,
            Milestones: milestone, CaseStudy: caseStudy, CaseStudyBetter: caseStudy == "compare" ? "lower" : null));

    private List<(string Name, object? Args)> Writes(string start) =>
        _host.Sql.Calls.Where(c => c.Name.StartsWith(start, StringComparison.Ordinal)).Select(c => (c.Name, (object?)c.Args)).ToList();

    private (string Name, object? Args) Milestones() => Writes("UPDATE dbo.V4AppFormFields SET Milestones")[^1];

    private Task<HttpClient> Admin() => ConsultancyLogin.SignInAsync(_host, "ADMIN1");

    private static async Task Refused(HttpResponseMessage r, string title)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(title, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task The_form_lists_its_sections_with_the_ones_added_and_switched_off()
    {
        Section("sec_savings", "Savings", "3");
        Own("cf_energy", "sec_savings", caseStudy: "saving");
        _rows.Add(new AppFormFieldRow(Form, "section:environmentManagement", false, null, null, null, null, false, null, null, null, "ADMIN1", DateTime.UtcNow));
        var form = await (await Admin()).GetFromJsonAsync<JsonElement>(Url);
        Assert.True(form.GetProperty("canEditSections").GetBoolean());
        Assert.Equal((10, 1), (form.GetProperty("form").GetProperty("sections").GetInt32(), form.GetProperty("form").GetProperty("sectionsOff").GetInt32()));
        var sections = form.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal("sec_savings", sections[^1].GetProperty("key").GetString());
        Assert.Equal(3, sections[^1].GetProperty("milestone").GetInt32());
        Assert.False(sections.Single(s => s.GetProperty("key").GetString() == "environmentManagement").GetProperty("enabled").GetBoolean());
        // The field takes its section's milestone.
        var energy = form.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "cf_energy");
        Assert.Equal((3, "saving"), (energy.GetProperty("milestone").GetInt32(), energy.GetProperty("caseStudy").GetString()));
        Assert.Contains("TotalCost", form.GetProperty("caseStudyFigures").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("EnergyMix", form.GetProperty("caseStudyFigures").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task A_section_is_added_after_another_and_its_name_is_used_once()
    {
        var admin = await Admin();
        var r = await admin.PostAsJsonAsync($"{Url}/sections", new { label = " Savings ", help = "Rupees a year", milestone = 3, after = "occupationalSafety" });
        r.EnsureSuccessStatusCode();
        Assert.Equal("sec_savings", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetString());
        var added = Writes("MERGE dbo.V4AppFormFields").First(w => Value(w.Args, "FieldKey") == "section:sec_savings" && Value(w.Args, "Label") == "Savings");
        Assert.Equal(("section", "True"), (Value(added.Args, "Type"), Value(added.Args, "Custom")));
        Assert.Equal(("section:sec_savings", "3"), (Value(Milestones().Args, "FieldKey"), Value(Milestones().Args, "Milestones")));

        await Refused(await admin.PostAsJsonAsync($"{Url}/sections", new { label = " " }), "Please enter the name of the section.");
        await Refused(await admin.PostAsJsonAsync($"{Url}/sections", new { label = "X", milestone = 2 }), "Please choose the milestones it is asked at.");
        await Refused(await admin.PostAsJsonAsync($"{Url}/sections", new { label = "X", after = "nowhere" }), "Unknown section.");
        Section("sec_savings", "Savings");
        await Refused(await admin.PostAsJsonAsync($"{Url}/sections", new { label = "savings" }), "Another section already has this name.");
    }

    [Fact]
    public async Task A_standard_section_is_renamed_and_switched_off_but_never_deleted_or_limited_to_a_milestone()
    {
        var admin = await Admin();
        (await admin.PutAsJsonAsync($"{Url}/sections/enabled", new { key = "environmentManagement", enabled = false })).EnsureSuccessStatusCode();
        var off = Writes("MERGE dbo.V4AppFormFields")[^1];
        Assert.Equal(("section:environmentManagement", "False", "False"), (Value(off.Args, "FieldKey"), Value(off.Args, "Enabled"), Value(off.Args, "Custom")));
        (await admin.PutAsJsonAsync($"{Url}/sections", new { key = "energyManagement", label = "Energy and power" })).EnsureSuccessStatusCode();
        Assert.Equal("Energy and power", Value(Writes("MERGE dbo.V4AppFormFields")[^1].Args, "Label"));
        await Refused(await admin.PutAsJsonAsync($"{Url}/sections", new { key = "energyManagement", label = "Energy", milestone = 3 }), "A standard section is asked at Milestones 1 and 3.");
        await Refused(await admin.PostAsJsonAsync($"{Url}/sections/delete", new { key = "energyManagement" }), "A standard section cannot be deleted. Switch it off instead.");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/sections/enabled", new { key = "nowhere", enabled = false })).StatusCode);
    }

    [Fact]
    public async Task One_section_asked_at_both_milestones_stays_on()
    {
        foreach (var s in AppFormCatalogue.Find(Zed.Core.Http.PortalSystem.Consultancy, Form)!.Sections.Skip(1))
            _rows.Add(new AppFormFieldRow(Form, AppFormSections.Prefix + s.Key, false, null, null, null, null, false, null, null, null, "ADMIN1", DateTime.UtcNow));
        Section("sec_savings", "Savings", "3");
        Own("cf_energy", "sec_savings");
        await Refused(await (await Admin()).PutAsJsonAsync($"{Url}/sections/enabled", new { key = "occupationalSafety", enabled = false }),
            "At least one section asked at both milestones must stay on.");
    }

    [Fact]
    public async Task The_sections_are_reordered_only_as_a_whole()
    {
        var admin = await Admin();
        var keys = AppFormCatalogue.Find(Zed.Core.Http.PortalSystem.Consultancy, Form)!.Sections.Select(s => s.Key).Reverse().ToList();
        (await admin.PutAsJsonAsync($"{Url}/sections/order", new { keys })).EnsureSuccessStatusCode();
        await Refused(await admin.PutAsJsonAsync($"{Url}/sections/order", new { keys = keys.Skip(1) }), "The list of sections does not match the form. Please reload the page.");
    }

    [Fact]
    public async Task An_added_section_is_deleted_with_its_fields_only_while_it_has_no_answers()
    {
        Section("sec_savings", "Savings", "3");
        Own("cf_energy", "sec_savings");
        var admin = await Admin();
        _answers = true;
        await Refused(await admin.PostAsJsonAsync($"{Url}/sections/delete", new { key = "sec_savings" }),
            "\"Savings\" has answers, so it cannot be deleted. Switch it off instead; its answers are kept.");
        Assert.Empty(Writes("DELETE FROM dbo.V4AppFormFields"));
        _answers = false;
        (await admin.PostAsJsonAsync($"{Url}/sections/delete", new { key = "sec_savings" })).EnsureSuccessStatusCode();
        Assert.Equal(["cf_energy", "section:sec_savings"], Writes("DELETE FROM dbo.V4AppFormFields").Select(w => Value(w.Args, "FieldKey")));
    }

    [Fact]
    public async Task A_fields_use_in_the_case_study_fits_its_type_and_milestone()
    {
        Section("sec_savings", "Savings", "3");
        var admin = await Admin();
        Task<HttpResponseMessage> Add(string type, string? section, int? milestone, string? use, string? better = null, string? figure = null) =>
            admin.PostAsJsonAsync($"{Url}/fields", new { label = "Savings from energy", type, section, milestone, caseStudy = use, caseStudyBetter = better, caseStudyFigure = figure });
        await Refused(await Add("text", "sec_savings", 3, "saving"), "Only a number can be shown in the case study.");
        await Refused(await Add("number", "energyManagement", 1, "saving"), "A saving is asked at Milestone 3: choose Milestone 3 only, or both milestones.");
        await Refused(await Add("number", "sec_savings", 3, "compare", "lower"), "Before and after needs a field asked at both milestones.");
        await Refused(await Add("number", "energyManagement", null, "compare"), "Please choose if lower or higher is better.");
        await Refused(await Add("number", "sec_savings", 1, null), "The section \"Savings\" is asked at Milestone 3 only.");
        await Refused(await Add("number", "sec_savings", 3, "saving", figure: "Nonsense"), "Unknown figure.");
        (await Add("number", "sec_savings", null, "saving", figure: "TotalCost")).EnsureSuccessStatusCode();
        var saved = Milestones().Args;
        Assert.Equal(("3", "saving", null, "TotalCost"), (Value(saved, "Milestones"), Value(saved, "CaseStudy"), Value(saved, "CaseStudyBetter"), Value(saved, "CaseStudyFigure")));
    }

    [Fact]
    public async Task A_section_moved_to_one_milestone_takes_its_fields_along()
    {
        Section("sec_more", "More");
        Own("cf_energy", "sec_more", caseStudy: "saving");
        var admin = await Admin();
        await Refused(await admin.PutAsJsonAsync($"{Url}/sections", new { key = "sec_more", label = "More", milestone = 1 }), "\"cf_energy\" is a saving, which is asked at Milestone 3.");
        (await admin.PutAsJsonAsync($"{Url}/sections", new { key = "sec_more", label = "More", milestone = 3 })).EnsureSuccessStatusCode();
        Assert.Equal(("cf_energy", "3", "saving"), (Value(Milestones().Args, "FieldKey"), Value(Milestones().Args, "Milestones"), Value(Milestones().Args, "CaseStudy")));
        Own("cf_trees", "sec_more", caseStudy: "compare");
        await Refused(await admin.PutAsJsonAsync($"{Url}/sections", new { key = "sec_more", label = "More", milestone = 3 }),
            "\"cf_trees\" is shown before and after in the case study, so its section must be asked at both milestones.");
    }
}
