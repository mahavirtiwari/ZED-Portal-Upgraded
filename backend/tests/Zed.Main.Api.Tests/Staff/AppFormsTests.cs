using System.Collections;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Forms;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Settings;

namespace Zed.Main.Api.Tests.Staff;

public sealed class AppFormsTests : IDisposable
{
    private const string Url = "/api/staff/settings/app-forms";
    private const string Msme = AppFormCatalogue.MsmeBasicInfo;
    private readonly TestHost _host = new();
    private readonly List<AppFormFieldRow> _rows = [];

    public AppFormsTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[SqlAppFormStore.FieldsSql] = args => _rows.Where(r => r.FormKey == Value(args, "FormKey")).ToList();
    }

    public void Dispose() => _host.Dispose();

    private static string? Value(object? args, string name) => args?.GetType().GetProperty(name)?.GetValue(args) switch
    {
        Dapper.DbString s => s.Value,
        var v => v?.ToString(),
    };

    private void Stored(string key, bool custom = false, string? label = null, string? type = null, bool? required = null, bool enabled = true,
        int? order = null, string? options = null) =>
        _rows.Add(new AppFormFieldRow(Msme, key, custom, label, null, type, required, enabled, order, custom ? "basic" : null, options, "ADMIN1",
            new DateTime(2026, 10, 1, 10, 0, 0)));

    private List<(string Name, object? Args)> Writes() =>
        _host.Sql.Calls.Where(c => c.Name.StartsWith("MERGE dbo.V4AppForm") || c.Name.StartsWith("DELETE FROM dbo.V4AppForm")).ToList();

    private (string Name, object? Args) LastWrite() => Writes().Last();

    private Task<HttpClient> Admin() => UsersMastersLogin.SignInAsync(_host, "ADMIN1");

    private static async Task AssertProblem(HttpResponseMessage r, string title)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(title, await r.ProblemTitle());
    }

    [Fact]
    public async Task Only_the_Admin_sees_and_changes_the_forms()
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url)).StatusCode);
        foreach (var user in new[] { "MASTER1", "AGENCY1", "SUPER1", "ASSESSOR1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(Url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"{Url}/{Msme}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "X", type = "text" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{Url}/{Msme}/enabled", new { key = "auditsConducted", enabled = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{Url}/{Msme}/reset", new { key = "auditsConducted" })).StatusCode);
        }
        Assert.Empty(Writes());
    }

    [Fact]
    public async Task Lists_this_systems_forms_and_the_fields_with_the_admins_changes()
    {
        Stored("auditsConducted", label: "Audited by a third party?");
        Stored("cf_sector", custom: true, label: "Sector", type: "dropdown", required: true, enabled: false, order: 35, options: """["Auto","Textile"]""");
        var admin = await Admin();

        var forms = (await admin.GetFromJsonAsync<List<AppFormsController.FormItem>>(Url))!;
        // 2026-11-28: the ZED MSME app's Remote Assessment screen is a form too.
        Assert.Equal([Msme, AppFormCatalogue.AssessorBasicInfo, AppFormCatalogue.MsmeRemoteAssessment], forms.Select(f => f.Key));
        Assert.Equal((1, 1), (forms[0].CustomFields, forms[0].Disabled));

        var form = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!;
        Assert.Equal(AppFieldTypes.Custom, form.CustomTypes);
        Assert.Equal("basic", Assert.Single(form.Sections).Key);
        // Main has no selfie (Bronze surveillance only).
        Assert.Equal(["siteExteriorPhotos", "auditsConducted", "cf_sector", "productDetailsList"], form.Fields.Take(4).Select(f => f.Key));
        var audits = form.Fields.Single(f => f.Key == "auditsConducted");
        Assert.Equal(("Audited by a third party?", "Whether 3rd Party Financial Audits are conducted?", true), (audits.Label, audits.StandardLabel, audits.Customised));
        var sector = form.Fields.Single(f => f.Key == "cf_sector");
        Assert.True(sector is { Custom: true, Enabled: false, Required: true, StandardLabel: null });
        Assert.Equal(["Auto", "Textile"], sector.Options!);
        var products = form.Fields.Single(f => f.Key == "productDetailsList");
        Assert.Equal("productDetailsList/productName", products.Columns![0].Key);
        Assert.Equal("Whether Exported? is Yes", form.Fields.Single(f => f.Key == "internationalCustomers").ShownWhen);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/{AppFormCatalogue.ConsultantBasicInfo}")).StatusCode);
    }

    [Fact]
    public async Task A_standard_field_keeps_its_type_and_only_what_differs_is_stored()
    {
        var admin = await Admin();
        (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "outsourcedProcesses", label = " Processes Outsourced, if any ", help = "List them", required = true, enabled = true })).EnsureSuccessStatusCode();
        var (sql, args) = LastWrite();
        Assert.StartsWith("MERGE dbo.V4AppFormFields", sql);
        Assert.Equal(("outsourcedProcesses", null, "List them", "True", "True", null), (Value(args, "FieldKey"), Value(args, "Label"), Value(args, "Help"),
            Value(args, "Required"), Value(args, "Enabled"), Value(args, "Type")));
        Assert.Equal("False", Value(args, "Custom"));

        // A column of a row field; nothing differs from the standard: the row is removed.
        (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "productDetailsList/productName", label = "Name of Product manufactured", required = true, enabled = true })).EnsureSuccessStatusCode();
        Assert.StartsWith("DELETE FROM dbo.V4AppFormFields", LastWrite().Name);
        Assert.Equal("productDetailsList/productName", Value(LastWrite().Args, "FieldKey"));

        var before = Writes().Count;
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "auditsConducted", label = "X", type = "text", required = true }),
            "The type of a standard field cannot be changed.");
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "auditsConducted", label = " ", required = true }), "Please enter the label.");
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "auditsConducted", label = new string('x', 201), required = true }),
            "The label is too long (200 characters at most).");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "assessorSelfie", label = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/unknown.form/fields", new { key = "x", label = "X" })).StatusCode);
        Assert.Equal(before, Writes().Count);
    }

    [Fact]
    public async Task A_field_is_limited_to_certification_levels_and_nic_sectors()
    {
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
        [
            new Zed.Portal.Features.CertLevels.CertificationLevel("Bronze", "Bronze", 10, null, null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null),
            new Zed.Portal.Features.CertLevels.CertificationLevel("ZEDX", "ZED-X", 40, null, null, null, false, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000),
        ];
        var admin = await Admin();
        var details = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>($"{Url}/{Msme}");
        Assert.Equal(["Bronze", "ZEDX"], details.GetProperty("levels").EnumerateArray().Select(l => l.GetProperty("code").GetString()));

        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "auditsConducted", label = "Audited?", required = true, enabled = true, levels = new[] { "Platinum" } }), "Unknown certification level Platinum.");
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "auditsConducted", label = "Audited?", required = true, enabled = true, nicSectors = new[] { "6" } }), "6 is not a NIC 2-digit sector.");

        // A standard field asked for ZED-X only, of units of NIC 62 and 24: stored even though nothing else differs.
        (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            key = "productDetailsList/productName", label = "Name of Product manufactured", required = true, enabled = true,
            levels = new[] { "zedx" }, nicSectors = new[] { "62", "24", "62" },
        })).EnsureSuccessStatusCode();
        var (sql, args) = LastWrite();
        Assert.StartsWith("MERGE dbo.V4AppFormFields", sql);
        Assert.Equal(("ZEDX", "24,62"), (Value(args, "Levels"), Value(args, "NicSectors")));
    }

    [Fact]
    public async Task Adds_a_field_of_the_admins_own_with_its_choices()
    {
        Stored("cf_sector_of_the_unit", custom: true, label: "Sector of the unit", type: "text", order: 500);
        var admin = await Admin();
        var r = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields",
            new { label = "Sector of the unit", help = "Main sector", type = "Dropdown", required = true, options = new[] { "Auto", " Textile ", "" } });
        r.EnsureSuccessStatusCode();
        var added = (await r.Content.ReadFromJsonAsync<AppFormsController.AddedResponse>())!;
        Assert.Equal("cf_sector_of_the_unit_2", added.Key);
        var args = LastWrite().Args;
        Assert.Equal(("True", "dropdown", "basic", "True", """["Auto","Textile"]""", "510"), (Value(args, "Custom"), Value(args, "Type"), Value(args, "Section"),
            Value(args, "Required"), Value(args, "OptionsJson"), Value(args, "SortOrder")));

        var before = Writes().Count;
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Sector", type = "checkboxes", options = Array.Empty<string>() }),
            "Please add at least one choice.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Sector", type = "multiselect", options = new[] { "A", "a" } }),
            "The choice \"a\" is listed twice.");
        // 2026-12-09: a photo field is allowed now; an unknown type is not.
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Sign", type = "signature" }), "Please choose the type of the field.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "X", type = "text", section = "energyManagement" }), "Unknown section.");
        Assert.Equal(before, Writes().Count);
    }

    [Fact]
    public async Task Disables_reorders_and_resets_fields()
    {
        Stored("cf_sector", custom: true, label: "Sector", type: "dropdown", required: true, order: 25, options: """["Auto"]""");
        Stored("auditsConducted", label: "Audited?");
        var admin = await Admin();

        (await admin.PutAsJsonAsync($"{Url}/{Msme}/enabled", new { key = "cf_sector", enabled = false })).EnsureSuccessStatusCode();
        var args = LastWrite().Args;
        Assert.Equal(("cf_sector", "False", "Sector", "dropdown", """["Auto"]"""), (Value(args, "FieldKey"), Value(args, "Enabled"), Value(args, "Label"),
            Value(args, "Type"), Value(args, "OptionsJson")));
        (await admin.PutAsJsonAsync($"{Url}/{Msme}/enabled", new { key = "auditsConducted", enabled = false })).EnsureSuccessStatusCode();
        Assert.Equal(("Audited?", "False"), (Value(LastWrite().Args, "Label"), Value(LastWrite().Args, "Enabled")));

        var form = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!;
        var keys = form.Fields.Select(f => f.Key).Reverse().ToList();
        (await admin.PutAsJsonAsync($"{Url}/{Msme}/order", new { section = "basic", keys })).EnsureSuccessStatusCode();
        var order = Assert.IsAssignableFrom<IEnumerable>(LastWrite().Args).Cast<object>().ToList();
        Assert.Equal(keys.Count, order.Count);
        Assert.Equal((keys[0], "10"), (Value(order[0], "FieldKey"), Value(order[0], "SortOrder")));
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/order", new { section = "basic", keys = keys.Skip(1) }),
            "The list of fields does not match the form. Please reload the page.");

        (await admin.PostAsJsonAsync($"{Url}/{Msme}/reset", new { key = "auditsConducted" })).EnsureSuccessStatusCode();
        Assert.StartsWith("DELETE FROM dbo.V4AppFormFields", LastWrite().Name);
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/reset", new { key = "cf_sector" }),
            "A field you added cannot be reset. Disable it instead; its answers are kept.");
    }

    // ---------------------------------------------------------------- answers on the desktop-assessment page

    [Fact]
    public async Task Staff_who_may_open_the_assessment_see_the_answers_to_the_admins_fields()
    {
        const string Zed = "ZEDMSME000001";
        Stored("cf_markets", custom: true, label: "Markets", type: "multiselect", order: 25, options: """["North","South"]""", enabled: false);
        Stored("cf_note", custom: true, label: "Note", type: "text", order: 26);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = _ => [new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 3, CertificationBodyUserId = "AGENCY2" }];
        _host.Sql.Queries[SqlAppFormStore.ValuesSql] = _ =>
        [
            new AppFormValueRow(Msme, Zed, "Bronze", "cf_note", "Exports soon", Zed, new DateTime(2026, 10, 2)),
            new AppFormValueRow(Msme, Zed, "Bronze", "cf_markets", """["South","North"]""", Zed, new DateTime(2026, 10, 2)),
            new AppFormValueRow(AppFormCatalogue.AssessorBasicInfo, Zed, "Bronze", "cf_gone", "", "ZEDAS0001", null),
        ];
        const string Values = "/api/staff/app-form-values/" + Zed + "/bronze";

        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var result = (await master.GetFromJsonAsync<List<AppFormValuesController.FormValues>>(Values))!;
        var form = Assert.Single(result);
        Assert.Equal(Msme, form.Form);
        Assert.Equal([("cf_markets", "Markets", "South, North", false), ("cf_note", "Note", "Exports soon", true)],
            form.Values.Select(v => (v.Key, v.Label, v.Value, v.Enabled)));

        Assert.Equal(HttpStatusCode.NotFound, (await (await UsersMastersLogin.SignInAsync(_host, "AGENCY1")).GetAsync(Values)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await UsersMastersLogin.SignInAsync(_host, "AGENCY2")).GetAsync(Values)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Admin()).GetAsync(Values)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/app-form-values/" + Zed + "/Platinum")).StatusCode);
    }

    /// <summary>
    /// 2026-12-02 (approved): the Basic information tab reads both apps' forms as they stand for the unit (the Admin's label,
    /// a disabled field left out, the When conditions kept) and the answers to the Admin's own fields.
    /// </summary>
    [Fact]
    public async Task The_basic_information_tab_gets_both_apps_forms_with_the_admins_changes()
    {
        const string Zed = "ZEDMSME000001";
        Stored("domesticCustomers", label: "Main buyers in India");
        Stored("outsourcedProcesses", enabled: false);
        Stored("cf_note", custom: true, label: "Note", type: "text", order: 26);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = _ => [new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 3, CertificationBodyUserId = "AGENCY2" }];
        _host.Sql.Queries[SqlAppFormStore.ValuesSql] = _ => [new AppFormValueRow(Msme, Zed, "Bronze", "cf_note", "Exports soon", Zed, new DateTime(2026, 10, 2))];
        const string Url = "/api/staff/app-form-values/" + Zed + "/bronze/basic-info";

        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var info = (await master.GetFromJsonAsync<AppFormValuesController.BasicInfo>(Url))!;
        Assert.Equal([Msme, AppFormCatalogue.AssessorBasicInfo], info.Forms.Select(f => f.Form));
        var msme = info.Forms[0];
        Assert.Equal("Basic Information", msme.Section);
        Assert.Equal("Site Exterior Photos (max. 2 photos)", msme.Fields[0].Label);
        Assert.Equal("Main buyers in India", msme.Fields.Single(f => f.Key == "domesticCustomers").Label);
        Assert.DoesNotContain(msme.Fields, f => f.Key == "outsourcedProcesses");
        Assert.Equal(new AppFieldCondition("rawMaterialImported", "Yes"), msme.Fields.Single(f => f.Key == "rawMaterialsList").When);
        Assert.Equal(["Name of Raw Material", "% of raw material imported", "Name of Country"],
            msme.Fields.Single(f => f.Key == "rawMaterialsList").Columns!.Select(c => c.Label));
        Assert.True(msme.Fields.Single(f => f.Key == "cf_note").Custom);
        Assert.Equal("Exports soon", info.Values[Msme]["cf_note"].Value);
        // The site assessment app's form: the same questions, no site exterior photos; the Admin's msme changes are not its own.
        var sa = info.Forms[1];
        Assert.DoesNotContain(sa.Fields, f => f.Key == "siteExteriorPhotos");
        Assert.Equal("Key Domestic Customers", sa.Fields.Single(f => f.Key == "domesticCustomers").Label);

        Assert.Equal(HttpStatusCode.NotFound, (await (await UsersMastersLogin.SignInAsync(_host, "AGENCY1")).GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Admin()).GetAsync(Url)).StatusCode);
    }

    /// <summary>2026-11-16 (approved): the Admin's repeating entries ("Add more") with columns of every own type and photo.</summary>
    [Fact]
    public async Task The_Admin_adds_repeating_entries_with_columns_and_edits_them()
    {
        var admin = await Admin();
        var form = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!;
        Assert.Contains("rows", form.CustomTypes);

        var noColumns = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Machines", type = "rows", required = true });
        await AssertProblem(noColumns, "Please add at least one column.");
        var validated = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            label = "Machines", type = "rows", validationRequired = true, columns = new[] { new { label = "Name", type = "text" } },
        });
        await AssertProblem(validated, "Repeating entries cannot be \"Validation required\".");
        var badPhoto = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            label = "Machines", type = "rows", columns = new object[] { new { label = "Photo", type = "photo", maxItems = 9 } },
        });
        await AssertProblem(badPhoto, "A photo column takes 1 to 5 photos.");

        var added = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            label = "Machines", type = "rows", required = true, maxItems = 10,
            columns = new object[]
            {
                new { label = "Machine name", type = "text", required = true },
                new { label = "Kind", type = "dropdown", options = new[] { "CNC", "Lathe" } },
                new { label = "Photo", type = "photo", maxItems = 2 },
            },
        });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var merges = Writes().Where(w => w.Name.StartsWith("MERGE")).Select(w => Value(w.Args, "FieldKey")).ToList();
        Assert.Equal(["cf_machines", "cf_machines/c_machine_name", "cf_machines/c_kind", "cf_machines/c_photo"], merges);
        var maxItems = _host.Sql.Calls.Where(c => c.Name == SqlAppFormStore.MaxItemsSql).Select(c => (Value(c.Args, "FieldKey"), Value(c.Args, "MaxItems"))).ToList();
        Assert.Contains(("cf_machines", "10"), maxItems);
        Assert.Contains(("cf_machines/c_photo", "2"), maxItems);

        // Stored: the field with its columns, as the apps get it.
        _rows.Add(new AppFormFieldRow(Msme, "cf_machines", true, "Machines", null, "rows", true, true, 200, "basic", null, "ADMIN1", null, null, null, null, 10));
        _rows.Add(new AppFormFieldRow(Msme, "cf_machines/c_machine_name", true, "Machine name", null, "text", true, true, 10, "basic", null, "ADMIN1", null));
        _rows.Add(new AppFormFieldRow(Msme, "cf_machines/c_photo", true, "Photo", null, "photo", false, true, 20, "basic", null, "ADMIN1", null, null, null, null, 2));
        var reloaded = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!;
        var machines = reloaded.Fields.Single(f => f.Key == "cf_machines");
        Assert.Equal(10, machines.MaxItems);
        Assert.Equal(["cf_machines/c_machine_name", "cf_machines/c_photo"], machines.Columns!.Select(c => c.Key));
        var appJson = (await _host.Services.GetRequiredService<AppForms>().GetAsync(Zed.Core.Http.PortalSystem.Main, Msme))!.ToAppJson();
        var appField = appJson["fields"]!.AsArray().Single(f => (string?)f!["key"] == "cf_machines")!;
        Assert.Equal(["c_machine_name", "c_photo"], appField["columns"]!.AsArray().Select(c => (string?)c!["key"]));
        Assert.Equal(2, (int)appField["columns"]![1]!["maxItems"]!);

        // Edit: the name column kept (its key), the photo column taken out, a new date column.
        _host.Sql.Calls.Clear();
        var saved = await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            key = "cf_machines", label = "Machines", type = "rows", required = true,
            columns = new object[] { new { key = "c_machine_name", label = "Machine", type = "text", required = true }, new { label = "Installed on", type = "date" } },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["cf_machines", "cf_machines/c_machine_name", "cf_machines/c_installed_on"],
            Writes().Where(w => w.Name.StartsWith("MERGE")).Select(w => Value(w.Args, "FieldKey")));
        Assert.Equal("cf_machines/c_photo", Value(_host.Sql.Calls.Single(c => c.Name.StartsWith("DELETE FROM dbo.V4AppFormFields")).Args, "FieldKey"));
        var toText = await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "cf_machines", label = "Machines", type = "text", required = true });
        await AssertProblem(toText, "A field's type cannot be changed to or from repeating entries: add a new field instead.");
    }

    [Fact]
    public void Repeating_entries_are_checked_and_stored_as_a_list()
    {
        var field = new AppField
        {
            Key = "cf_machines", Label = "Machines", Type = AppFieldTypes.Rows, Section = "basic", Custom = true, MaxItems = 2,
            Columns =
            [
                new AppField { Key = "c_name", Label = "Machine name", Type = AppFieldTypes.Text, Section = "basic", Required = true },
                new AppField { Key = "c_kind", Label = "Kind", Type = AppFieldTypes.MultiSelect, Section = "basic", Options = ["CNC", "Lathe"] },
                new AppField { Key = "c_photo", Label = "Photo", Type = AppFieldTypes.Photo, Section = "basic", MaxItems = 1 },
            ],
        };
        System.Text.Json.JsonElement J(object o) => System.Text.Json.JsonSerializer.SerializeToElement(o);
        var (value, error) = AppFormRules.Normalise(field, J(new object[] { new { c_name = " Press ", c_kind = new[] { "cnc" }, c_photo = "ph_1", other = "x" } }));
        Assert.Null(error);
        Assert.Equal("""[{"c_name":"Press","c_kind":["CNC"],"c_photo":["ph_1"]}]""", value);
        Assert.Equal("please fill in Machine name for every entry.", AppFormRules.Normalise(field, J(new object[] { new { c_kind = new[] { "CNC" } } })).Error);
        Assert.Equal("2 entries at most.", AppFormRules.Normalise(field, J(new object[] { new { c_name = "a" }, new { c_name = "b" }, new { c_name = "c" } })).Error);
        Assert.Equal("Photo: one photo at most.", AppFormRules.Normalise(field, J(new object[] { new { c_name = "a", c_photo = new[] { "p1", "p2" } } })).Error);
        Assert.Equal("Photo: the photo is not valid.", AppFormRules.Normalise(field, J(new object[] { new { c_name = "a", c_photo = "../x" } })).Error);
        Assert.Equal((null, null), AppFormRules.Normalise(field, J(Array.Empty<object>())));
        Assert.Equal("1 entry", AppFormRules.Display(AppFieldTypes.Rows, value));
        var cells = Assert.Single(AppFormRules.Entries(field, value));
        Assert.Equal(("Press", "CNC"), (cells[0].Text, cells[1].Text));
        Assert.Equal(["ph_1"], cells[2].Photos);
    }

    // ---------- 2026-12-09: photo fields of the Admin's own, Yes / No conditions, limits ----------

    private List<(string? Key, string? WhenField, string? WhenEquals)> Conditions() => _host.Sql.Calls.Where(c => c.Name == SqlAppFormStore.ConditionSql)
        .Select(c => (Value(c.Args, "FieldKey"), Value(c.Args, "WhenField"), Value(c.Args, "WhenEquals"))).ToList();

    private List<(string? Key, string? MaxItems)> Photos() => _host.Sql.Calls.Where(c => c.Name == SqlAppFormStore.MaxItemsSql)
        .Select(c => (Value(c.Args, "FieldKey"), Value(c.Args, "MaxItems"))).ToList();

    [Fact]
    public async Task The_Admin_adds_a_photo_field_asked_only_for_a_yes_and_sets_text_and_number_limits()
    {
        var admin = await Admin();
        Assert.Contains("photo", (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!.CustomTypes);

        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Bill", type = "photo", maxItems = 9 }), "A photo field takes 1 to 5 photos.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Bill", type = "photo", validationRequired = true }),
            "A photo field cannot be \"Validation required\".");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Bill", type = "photo", whenField = "siteExteriorPhotos", whenEquals = "Yes" }),
            "\"Site Exterior Photos (max. 2 photos)\" is not a Yes / No or choice question.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Bill", type = "photo", whenField = "auditsConducted", whenEquals = "Maybe" }),
            "Please choose the answer of \"Whether 3rd Party Financial Audits are conducted?\" it is asked for.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Bill", type = "photo", whenField = "nope", whenEquals = "Yes" }),
            "The question it depends on is not in this form.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Remarks", type = "text", maxLength = 5000 }),
            "The most characters must be between 1 and 4000.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Staff", type = "number", min = 5, max = 2 }),
            "The smallest answer must not be more than the largest.");
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Staff", type = "number", min = 1.5 }),
            "A whole number's smallest and largest answer must be whole numbers.");
        Assert.Empty(Writes());

        var added = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Audit report", type = "photo", maxItems = 3, whenField = "auditsConducted", whenEquals = "yes" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Equal([("cf_audit_report", "auditsConducted", "Yes")], Conditions());
        Assert.Contains(("cf_audit_report", "3"), Photos());

        // Stored, it reaches the apps as a photo field with its condition, and the page shows the condition.
        _rows.Add(new AppFormFieldRow(Msme, "cf_audit_report", true, "Audit report", null, "photo", true, true, 300, "basic", null, "ADMIN1", null,
            MaxItems: 3, WhenField: "auditsConducted", WhenEquals: "Yes"));
        _rows.Add(new AppFormFieldRow(Msme, "cf_staff", true, "Staff", null, "number", false, true, 310, "basic", null, "ADMIN1", null, MinValue: 1, MaxValue: 500));
        var page = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!;
        var report = page.Fields.Single(f => f.Key == "cf_audit_report");
        Assert.Equal(("photo", 3, "auditsConducted", "Yes"), (report.Type, report.MaxItems, report.WhenField, report.WhenEquals));
        Assert.Equal((1m, 500m), (page.Fields.Single(f => f.Key == "cf_staff").Min, page.Fields.Single(f => f.Key == "cf_staff").Max));
        var appJson = (await _host.Services.GetRequiredService<AppForms>().GetAsync(Zed.Core.Http.PortalSystem.Main, Msme))!.ToAppJson();
        var appField = appJson["fields"]!.AsArray().Single(f => (string?)f!["key"] == "cf_audit_report")!;
        Assert.Equal(("photo", 3, "auditsConducted", "Yes"),
            ((string?)appField["type"], (int)appField["maxItems"]!, (string?)appField["when"]!["field"], (string?)appField["when"]!["equals"]));

        // Switching it off keeps its number of photos and its condition.
        _host.Sql.Calls.Clear();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/enabled", new { key = "cf_audit_report", enabled = false })).StatusCode);
        Assert.Equal([("cf_audit_report", "auditsConducted", "Yes")], Conditions());
        Assert.Equal([("cf_audit_report", "3")], Photos());
        // A photo field stays a photo field.
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "cf_audit_report", label = "Audit report", type = "text" }),
            "A field's type cannot be changed to or from a photo: add a new field instead.");
    }

    [Fact]
    public async Task The_number_of_site_exterior_photos_can_be_changed_but_product_photos_stay_one()
    {
        var admin = await Admin();
        var site = (await admin.GetFromJsonAsync<AppFormsController.FormDetails>($"{Url}/{Msme}"))!.Fields.Single(f => f.Key == "siteExteriorPhotos");
        Assert.Equal((2, 5), (site.MaxItems, site.MaxItemsLimit));

        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "siteExteriorPhotos", label = site.Label, required = true, maxItems = 6 }),
            "Site Exterior Photos (max. 2 photos) takes 1 to 5 photos.");
        Assert.Equal(HttpStatusCode.OK,
            (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "siteExteriorPhotos", label = "Site Exterior Photos", required = true, maxItems = 4 })).StatusCode);
        Assert.Contains(("siteExteriorPhotos", "4"), Photos());

        _rows.Add(new AppFormFieldRow(Msme, "siteExteriorPhotos", false, "Site Exterior Photos", null, null, null, true, null, null, null, "ADMIN1", null, MaxItems: 4));
        var form = (await _host.Services.GetRequiredService<AppForms>().GetAsync(Zed.Core.Http.PortalSystem.Main, Msme))!;
        Assert.Equal(4, form.Find("siteExteriorPhotos")!.MaxItems);
        // The server keeps the limit: five photos are refused.
        var answers = new AppFormAnswers { ["siteExteriorPhotos"] = ["p1", "p2", "p3", "p4", "p5"] };
        Assert.Equal("Site Exterior Photos: 4 photos at most.", AppFormRules.Check(form, null, answers, strict: true).Error);

        // One photo per product in the records: no limit to change.
        var product = form.Find("productDetailsList/productPhoto")!;
        Assert.Null(product.Standard!.MaxItemsLimit);
        _host.Sql.Calls.Clear();
        await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "productDetailsList/productPhoto", label = "Product Photo", required = true, maxItems = 3 });
        Assert.DoesNotContain(Photos(), p => p.MaxItems == "3");
    }

    [Fact]
    public async Task A_column_of_the_admins_repeating_entries_is_saved_and_switched_under_its_own_key()
    {
        _rows.Add(new AppFormFieldRow(Msme, "cf_machines", true, "Machines", null, "rows", true, true, 200, "basic", null, "ADMIN1", null, MaxItems: 10));
        _rows.Add(new AppFormFieldRow(Msme, "cf_machines/c_photo", true, "Photo", "Front side", "photo", false, true, 20, "basic", null, "ADMIN1", null, MaxItems: 2));
        var admin = await Admin();

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_machines/c_photo", label = "Machine photo", type = "photo", maxItems = 3 })).StatusCode);
        var merge = Writes().Single(w => w.Name.StartsWith("MERGE"));
        Assert.Equal(("cf_machines/c_photo", "Machine photo", "photo"), (Value(merge.Args, "FieldKey"), Value(merge.Args, "Label"), Value(merge.Args, "Type")));
        Assert.Contains(("cf_machines/c_photo", "3"), Photos());

        _host.Sql.Calls.Clear();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/enabled", new { key = "cf_machines/c_photo", enabled = false })).StatusCode);
        Assert.Equal("cf_machines/c_photo", Value(Writes().Single().Args, "FieldKey"));
        Assert.Equal([("cf_machines/c_photo", "2")], Photos());
    }

    [Fact]
    public void A_field_asked_only_for_an_answer_is_required_only_then_and_limits_are_kept()
    {
        var spec = AppFormCatalogue.For(Zed.Core.Http.PortalSystem.Main).Single(s => s.Key == Msme);
        var rows = new[]
        {
            new AppFormFieldRow(Msme, "cf_bought", true, "Machine bought?", null, "yesno", true, true, 300, "basic", null, null, null),
            new AppFormFieldRow(Msme, "cf_bill", true, "Bill", null, "photo", true, true, 310, "basic", null, null, null, MaxItems: 1, WhenField: "cf_bought", WhenEquals: "Yes"),
            new AppFormFieldRow(Msme, "cf_auditor", true, "Auditor", null, "text", true, true, 320, "basic", null, null, null, WhenField: "auditsConducted", WhenEquals: "Yes", MaxLength: 5),
            new AppFormFieldRow(Msme, "cf_staff", true, "Staff", null, "number", false, true, 330, "basic", null, null, null, MinValue: 1, MaxValue: 50),
        };
        var form = EffectiveAppForm.Build(spec, Zed.Core.Http.PortalSystem.Main, rows);
        System.Text.Json.JsonElement J(object? o) => System.Text.Json.JsonSerializer.SerializeToElement(o);
        Dictionary<string, System.Text.Json.JsonElement> Sent(params (string Key, object? Value)[] items) => items.ToDictionary(i => i.Key, i => J(i.Value));
        var noAudit = new AppFormAnswers { ["auditsConducted"] = ["No"] };
        var audit = new AppFormAnswers { ["auditsConducted"] = ["Yes"] };

        // No: the bill is not asked (nothing stored); Yes: it must be there, one photo at most.
        var no = AppFormRules.Check(form, Sent(("cf_bought", "No")), noAudit, strict: true);
        Assert.Null(no.Error);
        Assert.True(no.CustomValues.ContainsKey("cf_bill") && no.CustomValues["cf_bill"] is null);
        Assert.Equal("Please fill in: Bill.", AppFormRules.Check(form, Sent(("cf_bought", "yes")), noAudit, strict: true).Error);
        Assert.Equal("Bill: one photo at most.", AppFormRules.Check(form, Sent(("cf_bought", "Yes"), ("cf_bill", new[] { "p1", "p2" })), noAudit, strict: true).Error);
        var yes = AppFormRules.Check(form, Sent(("cf_bought", "Yes"), ("cf_bill", new[] { "p1" })), noAudit, strict: true);
        Assert.Null(yes.Error);
        Assert.Equal("""["p1"]""", yes.CustomValues["cf_bill"]);

        // On a standard answer: asked only when audits are conducted; at most 5 characters.
        Assert.Equal("Please fill in: Auditor.", AppFormRules.Check(form, Sent(("cf_bought", "No")), audit, strict: true).Error);
        Assert.Equal("Auditor: the answer is too long (5 characters at most).",
            AppFormRules.Check(form, Sent(("cf_bought", "No"), ("cf_auditor", "Sharma & Co")), audit, strict: true).Error);
        // A number within 1 to 50.
        Assert.Equal("Staff: at most 50.", AppFormRules.Check(form, Sent(("cf_bought", "No"), ("cf_staff", 51)), noAudit, strict: true).Error);
        Assert.Equal("Staff: at least 1.", AppFormRules.Check(form, Sent(("cf_bought", "No"), ("cf_staff", "0")), noAudit, strict: true).Error);
    }

    // ---------- 2026-12-13 (Admin audit follow-up) ----------

    private static Microsoft.Data.SqlClient.SqlException SqlError() =>
        (Microsoft.Data.SqlClient.SqlException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Data.SqlClient.SqlException));

    [Fact]
    public async Task A_number_field_s_limits_are_checked_first_and_the_field_is_saved_with_them_in_one_transaction()
    {
        var admin = await Admin();
        // decimal(19,6): 13 digits before the point, either way; refused before anything is written.
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Turnover", type = "decimal", max = 10_000_000_000_000m }), AppFormsController.LimitMessage);
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Turnover", type = "number", min = -10_000_000_000_000m }), AppFormsController.LimitMessage);
        Assert.Empty(Writes());

        // The limits' write fails: the field's row goes with it (one transaction), and the page is not sent to a migration.
        _host.Sql.Executes[SqlAppFormStore.ConditionSql] = (_, _) => throw SqlError();
        await AssertProblem(await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Turnover", type = "decimal", min = 0, max = 9_999_999_999_999m }),
            "The form could not be saved, and nothing was changed. Please check the values and try again.");
        var failed = Assert.Single(_host.Sql.Transactions);
        Assert.False(failed.Committed);
        var calls = failed.Calls.Where(c => c.Contains("V4AppFormFields")).ToList();
        Assert.Equal(2, calls.Count);
        Assert.StartsWith("MERGE dbo.V4AppFormFields", calls[0]);
        Assert.Equal(SqlAppFormStore.ConditionSql, calls[1]);

        _host.Sql.Executes.TryRemove(SqlAppFormStore.ConditionSql, out _);
        var ok = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new { label = "Turnover", type = "decimal", min = 0, max = 9_999_999_999_999m });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("cf_turnover", (await ok.Content.ReadFromJsonAsync<AppFormsController.AddedResponse>())!.Key);
        Assert.True(_host.Sql.Transactions.Last().Committed);

        // Repeating entries: the field and its columns are one transaction too.
        var rows = await admin.PostAsJsonAsync($"{Url}/{Msme}/fields", new
        {
            label = "Machines", type = "rows", columns = new object[] { new { label = "Name", type = "text" }, new { label = "Photo", type = "photo", maxItems = 1 } },
        });
        Assert.Equal(HttpStatusCode.OK, rows.StatusCode);
        var together = _host.Sql.Transactions.Last();
        Assert.True(together.Committed);
        Assert.Equal(3, together.Calls.Count(c => c.StartsWith("MERGE dbo.V4AppFormFields", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_yes_no_or_choice_field_keeps_the_answers_another_field_is_asked_for()
    {
        _rows.Add(new AppFormFieldRow(Msme, "cf_bought", true, "Machine bought?", null, "yesno", true, true, 300, "basic", null, "ADMIN1", null));
        _rows.Add(new AppFormFieldRow(Msme, "cf_bill", true, "Bill", null, "photo", true, true, 310, "basic", null, "ADMIN1", null, MaxItems: 1, WhenField: "cf_bought", WhenEquals: "Yes"));
        _rows.Add(new AppFormFieldRow(Msme, "cf_kind", true, "Kind", null, "dropdown", true, true, 320, "basic", """["Own","Leased"]""", "ADMIN1", null));
        _rows.Add(new AppFormFieldRow(Msme, "cf_lessor", true, "Lessor", null, "text", false, true, 330, "basic", null, "ADMIN1", null, WhenField: "cf_kind", WhenEquals: "Leased"));
        var admin = await Admin();
        const string Bill = "\"Bill\" is asked only when this field is \"Yes\". Keep that answer, or change or remove the condition of \"Bill\" first.";
        const string Lessor = "\"Lessor\" is asked only when this field is \"Leased\". Keep that answer, or change or remove the condition of \"Lessor\" first.";

        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields", new { key = "cf_bought", label = "Machine bought?", type = "text", required = true, enabled = true }), Bill);
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_bought", label = "Machine bought?", type = "dropdown", options = new[] { "Bought", "Not yet" }, required = true, enabled = true }), Bill);
        await AssertProblem(await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_kind", label = "Kind", type = "dropdown", options = new[] { "Own", "Rented" }, required = true, enabled = true }), Lessor);
        Assert.Empty(Writes());

        // The answer kept (any case, other choices added or the type changed with it): saved.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_kind", label = "Kind", type = "multiselect", options = new[] { "Own", "leased", "Rented" }, required = true, enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_bought", label = "Bought a machine?", type = "yesno", required = true, enabled = true })).StatusCode);
        // A field depending on nothing changes freely.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{Msme}/fields",
            new { key = "cf_lessor", label = "Lessor", type = "number", required = false, enabled = true, whenField = "cf_kind", whenEquals = "Leased" })).StatusCode);
    }
}
