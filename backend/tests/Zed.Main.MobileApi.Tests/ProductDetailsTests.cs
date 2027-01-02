using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-29 (migration 0303, the user: "Applicant and assessor will capture details for each product"): the customers, the monthly
/// capacity and its utilisation are asked of each product, for applications paid from then on.
/// </summary>
public sealed class ProductDetailsTests
{
    private const string List = AppFormProducts.List;
    private static readonly string[] Moved = [.. AppFormProducts.Keys];

    private static AppFormFieldRow Row(string form, string key, bool custom = false, bool enabled = true, string? label = null, bool? required = null) =>
        new(form, key, custom, label, null, null, required, enabled, null, null, null, "ADMIN1", null);

    private static EffectiveAppForm Form(string key, bool productWise, params AppFormFieldRow[] more) =>
        EffectiveAppForm.Build(AppFormCatalogue.All.Single(f => f.Key == key), PortalSystem.Main,
            [.. productWise ? [Row(key, AppFormProducts.Marker)] : Array.Empty<AppFormFieldRow>(), .. more], null);

    [Theory]
    [InlineData(AppFormCatalogue.MsmeBasicInfo)]
    [InlineData(AppFormCatalogue.AssessorBasicInfo)]
    public void The_six_questions_are_asked_of_each_product_or_once_for_the_unit_never_both(string key)
    {
        var now = Form(key, true);
        var before = Form(key, false);
        static string[] Columns(EffectiveAppForm f) => [.. f.Find(List)!.Columns!.Select(c => c.Key.Split(AppFormCatalogue.ColumnSeparator)[^1])];
        Assert.All(Moved, k =>
        {
            Assert.Null(now.Find(k));
            Assert.Contains(k, Columns(now));
            Assert.NotNull(before.Find(k));
            Assert.DoesNotContain(k, Columns(before));
        });
        // The marker is never a question, and the app is told which form it is (without a new version of the form before).
        Assert.DoesNotContain(now.Fields, f => f.Key == AppFormProducts.Marker);
        Assert.True((bool)now.ToAppJson()["productWise"]!);
        Assert.False(before.ToAppJson().ContainsKey("productWise"));
        Assert.NotEqual(before.Version, now.Version);
        // Raw materials, outsourced processes and energy sources stay on the main form.
        Assert.All(new[] { "rawMaterialsList", "outsourcedProcesses", "energySources" }, k => Assert.NotNull(now.Find(k)));
    }

    [Fact]
    public void The_admin_switches_renames_and_makes_a_detail_optional_like_any_column()
    {
        const string F = AppFormCatalogue.MsmeBasicInfo;
        var f = Form(F, true, Row(F, $"{List}/{AppFormProducts.Domestic}", label: "Main buyers", required: false), Row(F, $"{List}/{AppFormProducts.UtilizationValue}", enabled: false));
        Assert.Equal(("Main buyers", false), (f.Find($"{List}/{AppFormProducts.Domestic}")!.Label, f.Find($"{List}/{AppFormProducts.Domestic}")!.Required));
        Assert.False(f.Find($"{List}/{AppFormProducts.UtilizationValue}")!.Active);
    }

    [Theory]
    [InlineData("Number", "2000", "Number", "2000", null)]
    [InlineData("Number", "2000", "Number", "2001", "Bolt: the utilisation cannot be more than the capacity (2000 Number).")]
    [InlineData("Number", "2000", "Kg", "10", "Bolt: the utilisation must be in the unit of the capacity (Number).")]
    [InlineData(null, null, null, "10", null)]
    public void The_utilisation_is_in_the_capacitys_unit_and_never_above_it(string? cu, string? cv, string? uu, string? uv, string? error) =>
        Assert.Equal(error, AppFormProducts.CapacityError("Bolt", cu, cv, uu, uv));

    // ---------------------------------------------------------------- The whole chain on a real database

    private const string Unit = "ZEDMSME992503", Old = "ZEDMSME992504", Assessor = "ZEDSA992503", Password = "Test#Pass1";

    private const string Cleanup =
        "DELETE FROM dbo.MsmeProducts WHERE ZedId IN (@Unit, @Old); DELETE FROM dbo.SaProducts WHERE ZedId IN (@Unit, @Old); " +
        "DELETE FROM dbo.MsmeRawMaterials WHERE ZedId IN (@Unit, @Old); DELETE FROM dbo.SaRawMaterials WHERE ZedId IN (@Unit, @Old); " +
        "DELETE FROM dbo.MsmePhotos WHERE ZedId IN (@Unit, @Old); DELETE FROM dbo.SaPhotos WHERE ZedId IN (@Unit, @Old); " +
        "DELETE FROM dbo.Meetings WHERE ZedId IN (@Unit, @Old); DELETE FROM dbo.MsmeCertifications WHERE ZedId IN (@Unit, @Old); " +
        "DELETE FROM dbo.MsmeBasicInformation WHERE ZedId IN (@Unit, @Old); DELETE FROM dbo.Msme WHERE ZedId IN (@Unit, @Old); " +
        "DELETE FROM dbo.Users WHERE UserId IN (@Unit, @Old, @Assessor);";

    private static object Photo(string id) => new { photoId = id, photo = "/9j/4AAQSkZJRg==", name = id, timeStamp = "t", latitude = "1", longitude = "1" };

    private static Dictionary<string, object?> Product(string name, string exported, string domestic, string? international, string unit, string capacity, string used) => new()
    {
        ["productName"] = name, ["exported"] = exported, ["productPhoto"] = Photo("p" + name), ["productDescriptionPhoto"] = Photo("d" + name),
        [AppFormProducts.Domestic] = domestic, [AppFormProducts.International] = international,
        [AppFormProducts.CapacityUnits] = unit, [AppFormProducts.CapacityValue] = capacity,
        [AppFormProducts.UtilizationUnits] = unit, [AppFormProducts.UtilizationValue] = used,
    };

    private static Dictionary<string, object?> Info(params Dictionary<string, object?>[] products) => new()
    {
        ["auditsConducted"] = "Yes", ["rawMaterialImported"] = "No", ["energySources"] = new[] { "Solar" }, ["outsourcedProcesses"] = "Painting",
        ["siteExteriorPhotos"] = new[] { new { photoId = "s1", photo = "/9j/4AAQSkZJRg==", name = "s", timeStamp = "t" } }, ["productDetailsList"] = products,
    };

    [Fact]
    public async Task Both_apps_answer_for_each_product_side_by_side_and_a_case_paid_before_stays_as_it_was()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);
        // The copy a payment makes, without what an Admin of this database added to the form.
        Assert.Contains(AppFormProducts.Marker, (await db.QuerySqlAsync<string>("SELECT dbo.FN_V4_PAID_APP_FORMS()")).Single());
        const string Marked = """[{"FormKey":"msme.basicInfo","FieldKey":"layout:productDetails","Custom":false,"Enabled":true},{"FormKey":"assessor.basicInfo","FieldKey":"layout:productDetails","Custom":false,"Enabled":true}]""";
        var ids = new { Unit, Old, Assessor, Password, Marked };
        await db.ExecuteSqlAsync(Cleanup, ids);
        using var host = new MobileTestHost();
        await using var real = host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton<ISqlExecutor>(db);
        }));
        try
        {
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.Users (UserId, UserName, Password, RoleId, IsActive) VALUES (@Unit, 'New unit', @Password, 5, 1), (@Old, 'Old unit', @Password, 5, 1); " +
                "INSERT INTO dbo.Users (UserId, UserName, Password, RoleId, IsActive, SiteVerification) VALUES (@Assessor, 'Test assessor', @Password, 3, 1, 1); " +
                "INSERT INTO dbo.Msme (ZedId, IsSilverPaymentDone) VALUES (@Unit, 1), (@Old, 1); " +
                "INSERT INTO dbo.MsmeBasicInformation (ZedId, EnterpriseName) VALUES (@Unit, 'New unit'), (@Old, 'Old unit'); " +
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, NcCount, PaidAppForms) " +
                "VALUES (@Unit, 'Silver', 1, @Assessor, 0, @Marked), (@Old, 'Silver', 1, @Assessor, 0, '[]');", ids);
            var client = real.CreateClient();

            async Task<JsonElement> Post(string url, object body, string? token = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
                if (token is { Length: > 0 }) request.Headers.Add(AppTokens.Header, token);
                return JsonDocument.Parse(await (await client.SendAsync(request)).Content.ReadAsStringAsync()).RootElement;
            }
            async Task<JsonElement> Definition(string form, string? zedId = null) => JsonDocument.Parse(await client.GetStringAsync(
                $"/Forms/Definition?form={form}" + (zedId is null ? "" : $"&zedId={zedId}&certificationType=Silver"))).RootElement;
            static bool Wise(JsonElement d) => d.TryGetProperty("productWise", out var v) && v.GetBoolean();
            static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ToString() : null;
            void Ok(JsonElement e) => Assert.True(Text(e, "status") == "1", e.ToString());

            // The form of each case; an app that does not name the case gets the form before.
            const string M = AppFormCatalogue.MsmeBasicInfo, A = AppFormCatalogue.AssessorBasicInfo;
            var (msme, site) = (await Definition(M, Unit), await Definition(A, Unit));
            Assert.True(Wise(msme) && Wise(site));
            Assert.False(Wise(await Definition(M, Old)) || Wise(await Definition(A, Old)) || Wise(await Definition(M)) || Wise(await Definition(A)));

            // The applicant: two products, one exported.
            var bolt = Product("Bolt", "Yes", "\u2022 Tata\n\u2022 Bajaj", "\u2022 Bosch", "Number", "2000", "1500");
            var nut = Product("Nut", "No", "\u2022 Ashok", "left over", "Litre", "500", "500");
            object Msme(Dictionary<string, object?> info, string unit = Unit, string? version = null, bool? productWise = true) =>
                new { userName = unit, certificationType = "Silver", basicInformation = info, customFields = new { }, formVersion = version ?? Text(msme, "version"), productWise };

            var refused = await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt, nut), productWise: null));
            Assert.Equal(("0", "Please update the ZED MSME app to fill in the details of each product of this application."), (Text(refused, "status"), Text(refused, "errorMessage")));
            refused = await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt, Product("Nut", "No", "", null, "Litre", "500", "500"))));
            Assert.Contains("Key Domestic Customers", Text(refused, "errorMessage"));
            refused = await Post("/Msme/SubmitBasicInformation", Msme(Info(Product("Bolt", "Yes", "x", null, "Litre", "500", "500"))));
            Assert.Contains("Key International Customers", Text(refused, "errorMessage"));
            refused = await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt, Product("Nut", "No", "x", null, "Litre", "500", "501"))));
            Assert.Contains("cannot be more than the capacity (500 Litre)", Text(refused, "errorMessage"));
            Assert.Empty(await ProductBlocks.RowsAsync(db, Unit, "Silver", default));

            Ok(await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt, nut))));
            Ok(await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt, nut))));   // sent again (offline sync): the same rows
            // The product photos come in a call of their own, as the app sends them.
            Ok(await Post("/Msme/SubmitPhotos", new { userName = Unit, certificationType = "Silver", photos = new[] { Photo("pBolt"), Photo("dBolt"), Photo("pNut"), Photo("dNut") } }));

            // The assessor at the visit: their own answers, a third product of their own.
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationStatus = 10 WHERE ZedId IN (@Unit, @Old); " +
                "INSERT INTO dbo.Meetings (ZedId, CertificationType, AssessorId, MeetingType) VALUES (@Unit, 'Silver', @Assessor, 'Open Meeting'), (@Old, 'Silver', @Assessor, 'Open Meeting');", ids);
            async Task<string?> SignIn(string unit)
            {
                var login = await Post("/SA/Login", new { assessorId = Assessor, zedId = unit, password = Password, version = "9.0.0", deviceInfo = new { deviceId = "d2" } });
                Ok(login);
                return Text(login, "appToken");
            }
            object Site(string unit, Dictionary<string, object?> info, bool? productWise, string? version) =>
                new { saId = Assessor, zedId = unit, certificationType = "Silver", basicInformation = info, customFields = new { }, formVersion = version, productWise };
            var token = await SignIn(Unit);
            refused = await Post("/SA/SubmitBasicInformation", Site(Unit, Info(bolt), null, Text(site, "version")), token);
            Assert.Equal("Please update the ZED SA app to fill in the details of each product of this application.", Text(refused, "errorMessage"));
            Ok(await Post("/SA/SubmitBasicInformation", Site(Unit, Info(Product("Bolt", "No", "\u2022 Hero", null, "Number", "1800", "900"),
                Product("Washer", "No", "\u2022 Local", null, "Litre", "10", "5")), true, Text(site, "version")), token));

            // 2027-01-02 (rule 73): "Unit Details" of the ZED SA app, what the unit filled, for its lead assessor to read only.
            var details = await Post("/SA/UnitDetails", new { saId = Assessor, zedId = Unit, certificationType = "Silver" }, token);
            Ok(details);
            static (string?, string?)[] Lines(JsonElement e) => [.. e.EnumerateArray().Select(a => (Text(a, "label"), Text(a, "value")?.ReplaceLineEndings("\n")))];
            Assert.Equal(["Bolt", "Nut"], details.GetProperty("products").EnumerateArray().Select(p => Text(p, "name")));
            var first = details.GetProperty("products")[0];
            Assert.Equal(("Yes", 4), (Text(first, "exported"), first.GetProperty("answers").GetArrayLength()));
            Assert.Equal(["\u2022 Tata\n\u2022 Bajaj", "\u2022 Bosch", "2000 Number", "1500 Number"], Lines(first.GetProperty("answers")).Select(l => l.Item2));
            // Not exported: no line about international customers.
            Assert.Equal(["\u2022 Ashok", "500 Litre", "500 Litre"], Lines(details.GetProperty("products")[1].GetProperty("answers")).Select(l => l.Item2));
            Assert.Equal("No", Text(details.GetProperty("rawMaterial"), "value"));
            Assert.Contains("Painting", Lines(details.GetProperty("answers")).Select(l => l.Item2));
            Assert.Contains("Solar", details.GetProperty("answers").EnumerateArray().Where(a => a.GetProperty("items").ValueKind == JsonValueKind.Array)
                .SelectMany(a => a.GetProperty("items").EnumerateArray()).Select(i => i.GetString()));
            Assert.Equal(1, details.GetProperty("sitePhotos").GetArrayLength());
            async Task<HttpResponseMessage> PhotoOf(string name, string unit = Unit, string saId = Assessor)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"/SA/UnitPhoto?saId={saId}&zedId={unit}&certificationType=Silver&name={Uri.EscapeDataString(name)}");
                request.Headers.Add(AppTokens.Header, token);
                return await client.SendAsync(request);
            }
            foreach (var name in new[] { Text(first, "photo")!, Text(first, "descriptionPhoto")!, details.GetProperty("sitePhotos")[0].GetString()! })
            {
                var photo = await PhotoOf(name);
                Assert.Equal((System.Net.HttpStatusCode.OK, "image/jpeg"), (photo.StatusCode, photo.Content.Headers.ContentType?.MediaType));
                Assert.True(photo.Headers.CacheControl is { NoStore: true, Private: true });
            }
            // Only the case's own files, and only its lead.
            foreach (var other in new[] { "other.jpg", "../" + Text(first, "photo"), "..\\..\\web.config" })
                Assert.Equal(System.Net.HttpStatusCode.NotFound, (await PhotoOf(other)).StatusCode);
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET SiteAssessorId = 'SOMEONE', CoAssessorId = @Assessor WHERE ZedId = @Unit;", ids);
            var coRefused = await Post("/SA/UnitDetails", new { saId = Assessor, zedId = Unit, certificationType = "Silver" }, token);
            Assert.Equal(("0", "This step is done by the Lead Assessor only."), (Text(coRefused, "status"), Text(coRefused, "errorMessage")));
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await PhotoOf(Text(first, "photo")!)).StatusCode);
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CoAssessorId = NULL WHERE ZedId = @Unit;", ids);
            Assert.Equal("0", Text(await Post("/SA/UnitDetails", new { saId = Assessor, zedId = Unit, certificationType = "Silver" }, token), "status"));
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET SiteAssessorId = @Assessor WHERE ZedId = @Unit;", ids);

            // The web tab and the report: one block per product, each side its own answers.
            var forms = new AppForms(new SqlAppFormStore(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlAppFormStore>.Instance));
            var form = await AppFormUnit.ForAsync(db, Unit, "Silver", default);
            var blocks = await ProductBlocks.ReadAsync(db, await forms.GetAsync(PortalSystem.Main, M, default, form), await forms.GetAsync(PortalSystem.Main, A, default, form), Unit, "Silver", default);
            Assert.Equal(["Bolt", "Nut", "Washer"], blocks!.Select(b => b.Name));
            Assert.Equal([(true, true), (true, false), (false, true)], blocks!.Select(b => (b.Da is not null, b.Sa is not null)));
            Assert.Equal(("\u2022 Tata\n\u2022 Bajaj", "\u2022 Hero"), (blocks![0].Da!.Values[AppFormProducts.Domestic].ReplaceLineEndings("\n"), blocks[0].Sa!.Values[AppFormProducts.Domestic]));
            Assert.Equal(("\u2022 Bosch", ""), (blocks[0].Da!.Values[AppFormProducts.International], blocks[0].Sa!.Values[AppFormProducts.International]));
            Assert.Equal(("2000", "1800"), (blocks[0].Da!.Values[AppFormProducts.CapacityValue], blocks[0].Sa!.Values[AppFormProducts.CapacityValue]));
            // Not exported: what an app still sends about international customers is not stored.
            Assert.Equal("", blocks[1].Da!.Values[AppFormProducts.International]);

            // A case paid before: the installed app (which names neither the case nor the kind of form) goes on as it did.
            var old = Info(new Dictionary<string, object?> { ["productName"] = "Gear", ["exported"] = "No", ["productPhoto"] = Photo("g1"), ["productDescriptionPhoto"] = Photo("g2") });
            foreach (var (k, v) in new[] { (AppFormProducts.Domestic, "Old customer"), (AppFormProducts.CapacityUnits, "Litre"), (AppFormProducts.CapacityValue, "70"), (AppFormProducts.UtilizationUnits, "Litre"), (AppFormProducts.UtilizationValue, "60") }) old[k] = v;
            token = await SignIn(Old);
            Ok(await Post("/SA/SubmitBasicInformation", Site(Old, old, null, Text(await Definition(A), "version")), token));
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationStatus = 1 WHERE ZedId = @Old;", ids);
            Ok(await Post("/Msme/SubmitBasicInformation", Msme(old, Old, Text(await Definition(M), "version"), null)));
            var kept = (await db.QuerySqlAsync<OldAnswers>("SELECT DomesticCustomers AS Da, SaDomesticCustomers AS Sa, ManufacturingCapacityValue AS Capacity, MonthlyUtilizationValue AS Used, " +
                "(SELECT COUNT(*) FROM dbo.MsmeProducts p WHERE p.ZedId = c.ZedId AND p.DomesticCustomers IS NOT NULL) AS Filled FROM dbo.MsmeCertifications c WHERE ZedId = @Old", ids)).Single();
            Assert.Equal(new OldAnswers { Da = "Old customer", Sa = "Old customer", Capacity = "70", Used = "60" }, kept);
            // Unit Details of a case paid before: its products, and the customers and capacity once for the unit.
            details = await Post("/SA/UnitDetails", new { saId = Assessor, zedId = Old, certificationType = "Silver" }, token);
            Ok(details);
            Assert.Equal(0, details.GetProperty("products")[0].GetProperty("answers").GetArrayLength());
            Assert.Contains("Old customer", Lines(details.GetProperty("answers")).Select(l => l.Item2));
            Assert.Contains("70 Litre", Lines(details.GetProperty("answers")).Select(l => l.Item2));
            // A new app that shows the other form by mistake is told to load the case's own.
            refused = await Post("/Msme/SubmitBasicInformation", Msme(Info(bolt), Old));
            Assert.EndsWith("(The form was changed on the server; please refresh it.)", Text(refused, "errorMessage"));
            var oldForm = await AppFormUnit.ForAsync(db, Old, "Silver", default);
            Assert.Null(await ProductBlocks.ReadAsync(db, await forms.GetAsync(PortalSystem.Main, M, default, oldForm), await forms.GetAsync(PortalSystem.Main, A, default, oldForm), Old, "Silver", default));
        }
        finally
        {
            await db.ExecuteSqlAsync(Cleanup, ids);
        }
    }

    private sealed record OldAnswers
    {
        public string? Da { get; init; }
        public string? Sa { get; init; }
        public string? Capacity { get; init; }
        public string? Used { get; init; }
        public int Filled { get; init; }
    }
}
