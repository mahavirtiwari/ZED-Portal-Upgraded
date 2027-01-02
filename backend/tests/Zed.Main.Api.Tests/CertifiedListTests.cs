using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SkiaSharp;
using Zed.Core.Data;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.PublicWebsite;
using S = Zed.Portal.Features.PublicWebsite.CertifiedListSettings;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (rule 107): the public list of certified units. Closed at the start; a detail the Admin hides is never sent, in the list, its
/// filters or the pop-up; the filters reach SQL as parameters only; a picture goes out as a small copy without its hidden place.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]
public sealed class CertifiedListTests : IDisposable
{
    private const string Url = "/api/public/certified-units";
    private const string AdminUrl = "/api/staff/public-website/certified-units";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, string> _settings = [];
    private object _case = Case();
    private List<object> _products = [Product(1, "Grey iron castings", "Yes", "castings.jpg"), Product(2, "Brass rods", "No", null)];

    public CertifiedListTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => _settings.Select(kv => (object)new PortalSettings.SettingRow(kv.Key, kv.Value)).ToList();
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, args) => { _settings[FakeSql.Arg(args, "SettingKey")!] = FakeSql.Arg(args, "SettingValue")!; return 1; };
        q[CertifiedList.PlacesSql] = _ =>
        [
            new { State = "GUJARAT", District = "RAJKOT" }, new { State = "ORISSA", District = "KHORDHA" }, new { State = "ODISHA", District = "CUTTACK" },
            new { State = "JAMMU AND KASHMIR", District = (string?)null },
        ];
        q[CertifiedList.SectorsSql] = _ => [new { Code = "24", Name = "Manufacture of basic metals" }, new { Code = "99", Name = (string?)null }];
        q[CertifiedList.SizesSql] = _ => ["Small", "Micro"];
        q["SELECT PublicLevel AS Level"] = _ => [new { Level = "Bronze", Units = 30L }, new { Level = "Gold", Units = 4L }];
        // Many units found: counted by their levels, as without a search.
        q["SELECT TOP (@Most) ZedId"] = _ => [.. Enumerable.Repeat((object)new { ZedId = "ZEDM000001", Level = "Gold" }, CertifiedList.MostKeys)];
        q["SELECT M.PublicCertificationId AS Id"] = _ =>
        [
            new { Id = 7, Name = "Velmora Castings", Address = "Plot 14, Phase II, RAJKOT,", Pin = "360003", State = "GUJARAT", District = "RAJKOT", Sector = "24", Size = "Small",
                Level = "Gold", Status = "Suspended", Reason = "completed" },
        ];
        q["SELECT TOP (1) C.Id, C.ZedId, C.Certification, C.CertificationStatus, C.CertificationStatusDate"] = args => FakeSql.Arg(args, "Id") == "7" ? [_case] : [];
        q[Zed.Core.Forms.ProductBlocks.Sql] = _ => _products;
    }

    public void Dispose() => _host.Dispose();

    private static object Case(int status = 16, string shown = "Active", string mode = "Onsite Assessment", string? capacity = null) => new
    {
        Id = 7, ZedId = "ZEDM000001", Certification = "Gold", CertificationStatus = status, CertifiedOn = new DateTime(2026, 7, 19), ValidityMonths = 36, AssessmentDate = new DateTime(2026, 6, 25),
        Mode = mode, Name = "Velmora Castings", Address = "Plot 14, Phase II", Pin = "360003", State = "GUJARAT", District = "RAJKOT", Size = "Small", Sector = "24",
        SectorName = "Manufacture of basic metals", Status = shown, Energy = "Electricity,Diesel", RawImported = "No", Outside = "Heat treatment", CapacityValue = capacity, CapacityUnits = "Metric Ton",
    };

    private static object Product(int id, string name, string exported, string? photo, string? capacity = "120", string source = "sa") => new
    {
        Source = source, Id = id, ProductName = name, Exported = exported, ProductPhoto = photo, DomesticCustomers = capacity is null ? null : "Kelwin Motors", InternationalCustomers = (string?)null,
        ManufacturingCapacityUnits = "Metric Ton", ManufacturingCapacityValue = capacity, MonthlyUtilizationUnits = "Metric Ton", MonthlyUtilizationValue = capacity is null ? null : "85",
    };

    private static async Task<JsonElement> JsonAsync(HttpClient client, string url) => JsonDocument.Parse(await client.GetStringAsync(url)).RootElement;

    private async Task<HttpClient> SaveAsync(bool on, params string[] hidden)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsJsonAsync(AdminUrl, new { on, items = S.Details.Select(d => new { key = d.Key, on = d.ShownAtFirst && !hidden.Contains(d.Key) }) })).EnsureSuccessStatusCode();
        return admin;
    }

    private string Picture(string relative, int width = 2000, int height = 1500)
    {
        var path = Path.Combine(_host.StorageRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SeaGreen);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = data.ToArray();
        // An EXIF block as a phone writes it (here only its name and a text to look for).
        var exif = "Exif\0\0GPS-PLACE"u8.ToArray();
        File.WriteAllBytes(path, [.. jpeg[..2], 0xFF, 0xE1, 0, (byte)(exif.Length + 2), .. exif, .. jpeg[2..]]);
        return path;
    }

    [Fact]
    public async Task The_page_is_closed_until_the_admin_opens_it_and_the_admin_can_preview_it()
    {
        var visitor = _host.CreateClient();
        var closed = await JsonAsync(visitor, Url + "/page");
        Assert.False(closed.GetProperty("open").GetBoolean());
        Assert.All(closed.EnumerateObject().Where(p => p.Name != "open"), p => Assert.Equal(JsonValueKind.Null, p.Value.ValueKind));
        foreach (var path in new[] { "", "/7", "/7/pictures/0" }) Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url + path)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("dbo.Msme"));

        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.True((await JsonAsync(admin, AdminUrl + "/preview/page")).GetProperty("open").GetBoolean());
        Assert.Equal(34, (await JsonAsync(admin, AdminUrl + "/preview")).GetProperty("total").GetInt64());
        Assert.Equal("Velmora Castings", (await JsonAsync(admin, AdminUrl + "/preview/7")).GetProperty("name").GetString());

        await SaveAsync(true);
        Assert.True((await JsonAsync(visitor, Url + "/page")).GetProperty("open").GetBoolean());
        Assert.Equal("Velmora Castings", (await JsonAsync(visitor, Url + "/7")).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url + "/8")).StatusCode);
        await SaveAsync(false);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task The_list_and_its_filters_as_people_see_them()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        var page = await JsonAsync(visitor, Url + "/page");
        // An older name of a state is today's state, with the districts of both.
        var states = page.GetProperty("states").EnumerateArray().ToList();
        Assert.Equal(["Gujarat", "Jammu and Kashmir", "Odisha"], states.Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(["Cuttack", "Khordha"], states[2].GetProperty("districts").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(["24 - Manufacture of basic metals", "99"], page.GetProperty("sectors").EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(["Micro", "Small"], page.GetProperty("sizes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(["Active", "Suspended", "Withdrawn"], page.GetProperty("statuses").EnumerateArray().Select(s => s.GetString()));

        var list = await JsonAsync(visitor, Url + "?per=25&page=99");
        Assert.Equal((34, 34, 2, 25), (list.GetProperty("total").GetInt32(), list.GetProperty("all").GetInt32(), list.GetProperty("page").GetInt32(), list.GetProperty("per").GetInt32()));
        Assert.Equal(["ZED-X 0", "Gold 4", "Silver 0", "Bronze 30"], list.GetProperty("levels").EnumerateArray().Select(l => $"{l.GetProperty("name").GetString()} {l.GetProperty("units")}"));
        var unit = list.GetProperty("units")[0];
        // The district the address already ends with is not written twice.
        Assert.Equal("Plot 14, Phase II, RAJKOT, Gujarat", unit.GetProperty("address").GetString());
        Assert.Equal(("360003", "24 - Manufacture of basic metals", "Suspended", "completed"),
            (unit.GetProperty("pin").GetString(), unit.GetProperty("sector").GetString(), unit.GetProperty("status").GetString(), unit.GetProperty("reason").GetString()));
        Assert.Equal(4, (await JsonAsync(visitor, Url + "?level=gold")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Every_filter_reaches_sql_as_a_parameter()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        await JsonAsync(visitor, Url + "?q=" + Uri.EscapeDataString("50%_[x] o'neil") + "&state=21&district=Khordha&size=Small&status=suspended&sector=24&level=Gold");
        var (sql, args) = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal));
        Assert.DoesNotContain("neil", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Khordha", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PublicStatus IN ('Suspended')", sql);
        Assert.Equal(["%50[%][_][[]X]%", "%O'NEIL%", "24", "Small", "Khordha", "Gold"], new[] { "Q0", "Q1", "Sector", "Size", "District", "Level" }.Select(n => FakeSql.Arg(args, n)));
        Assert.Equal(["ODISHA", "ORISSA"], new[] { FakeSql.Arg(args, "State0"), FakeSql.Arg(args, "State1") }.Order());
        // A status or a state nobody knows is no way around the switches.
        await JsonAsync(visitor, Url + "?status=Expired&state=zz");
        var (other, _) = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal));
        Assert.Contains("PublicStatus IN ('Active', 'Suspended', 'Withdrawn')", other);
        Assert.Contains("PublicState IN (@State0)", other);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.GetAsync(Url + "?q=" + new string('a', 51))).StatusCode);
    }

    [Fact]
    public async Task What_the_admin_hides_is_not_sent_at_all()
    {
        Picture("mobileapi/SaPhotos/ZEDM000001/Gold/BasicInfo/castings.jpg");
        await SaveAsync(true, [.. S.Details.Select(d => d.Key)]);
        var visitor = _host.CreateClient();
        var page = await visitor.GetStringAsync(Url + "/page");
        var list = await visitor.GetStringAsync(Url + "?q=rods&state=24&district=Rajkot&size=Small&sector=24");
        var unit = await visitor.GetStringAsync(Url + "/7");
        foreach (var secret in new[] { "Gujarat", "Rajkot", "Plot 14", "360003", "basic metals", "Small", "completed", "2026", "2029", "castings.jpg", "Grey iron", "Brass", "Kelwin", "120", "85", "Electricity", "Heat", "ZEDM000001" })
            Assert.DoesNotContain(secret, page + list + unit, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Velmora Castings", list);
        Assert.Contains("Gold", unit);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url + "/7/pictures/0")).StatusCode);
        // A hidden detail cannot be searched for either.
        var (sql, _) = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal));
        foreach (var column in new[] { "PublicWords", "PublicState IN", "PublicDistrict =", "PublicSize =", "PublicSector =" }) Assert.DoesNotContain(column, sql);
        Assert.Contains("PublicStatus IN ('Active')", sql);
        _case = Case(shown: "Withdrawn");
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url + "/7")).StatusCode);

        // The products a unit gave itself hidden: these units are found by their name only.
        _case = Case();
        await SaveAsync(true, S.Own);
        await JsonAsync(visitor, Url + "?q=valves");
        Assert.Contains("PublicWords LIKE @Q0 AND (PublicOwnProducts = 0 OR PublicName LIKE @Q0)", _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal)).Name);

        // Hiding the products hides all that is said about them; the switches of these stay as they are.
        _case = Case();
        var admin = await SaveAsync(true, S.Products);
        unit = await visitor.GetStringAsync(Url + "/7");
        Assert.DoesNotContain("Kelwin", unit);
        Assert.Contains("Electricity, Diesel", unit);
        Assert.True((await JsonAsync(admin, AdminUrl)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("key").GetString() == S.India).GetProperty("on").GetBoolean());
        // Shown again: back to the start, nothing is kept.
        await SaveAsync(true);
        Assert.Empty(S.Parse(_settings[S.Key]).Changed);
    }

    [Fact]
    public async Task The_details_follow_how_the_products_were_recorded()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        var d = await JsonAsync(visitor, Url + "/7");
        Assert.Equal(("onsite", "2026-06-25", "2026-07-19", "2029-07-19"), (d.GetProperty("source").GetString(), d.GetProperty("visitOn").GetString(), d.GetProperty("certifiedOn").GetString(), d.GetProperty("validUpto").GetString()));
        var products = d.GetProperty("products").EnumerateArray().ToList();
        Assert.Equal(["Grey iron castings", "Brass rods"], products.Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(("120", "Metric Ton", "Kelwin Motors"), (products[0].GetProperty("capacity").GetProperty("value").GetString(), products[0].GetProperty("capacity").GetProperty("unit").GetString(), products[0].GetProperty("india").GetString()));
        // Not exported: no customers abroad ("" = none); exported without an answer stays unknown.
        Assert.Equal("", products[1].GetProperty("abroad").GetString());
        Assert.Equal(JsonValueKind.Null, products[0].GetProperty("abroad").ValueKind);
        Assert.Equal(JsonValueKind.Null, d.GetProperty("together").ValueKind);

        // Before the product-wise questions: one answer for all the products. A withdrawn certificate has no "valid up to".
        _products = [Product(1, "Grey iron castings", "Yes", null, capacity: null)];
        _case = Case(shown: "Withdrawn", mode: "Remote Assessment", capacity: "4500");
        d = await JsonAsync(visitor, Url + "/7");
        Assert.Equal(("remote", "4500"), (d.GetProperty("source").GetString(), d.GetProperty("together").GetProperty("capacity").GetProperty("value").GetString()));
        Assert.Equal(JsonValueKind.Null, d.GetProperty("validUpto").ValueKind);

        // A level without a visit: the unit's own products, and nothing of a visit.
        _products = [Product(1, "Spice mix packs", "No", null, source: "da")];
        _case = Case(status: 6);
        d = await JsonAsync(visitor, Url + "/7");
        Assert.Equal(("own", "Spice mix packs"), (d.GetProperty("source").GetString(), d.GetProperty("products")[0].GetProperty("name").GetString()));
        foreach (var none in new[] { "visitOn", "energy", "rawImported", "outside", "together" }) Assert.Equal(JsonValueKind.Null, d.GetProperty(none).ValueKind);
        await SaveAsync(true, S.Own);
        d = await JsonAsync(visitor, Url + "/7");
        Assert.Equal(("none", JsonValueKind.Null), (d.GetProperty("source").GetString(), d.GetProperty("products").ValueKind));
    }

    [Theory]
    [InlineData("24", "Manufacture of basic metals", "24 - Manufacture of basic metals")]
    [InlineData("24", "24 - Manufacture of basic metals", "24 - Manufacture of basic metals")]
    [InlineData("24", "240 other things", "24 - 240 other things")]
    [InlineData("24", "24", "24")]
    [InlineData("99", null, "99")]
    public void A_sector_shows_its_code_once(string code, string? name, string shown) => Assert.Equal(shown, CertifiedListNames.Sector(code, name));

    [Fact]
    public async Task A_search_with_few_units_is_read_once_and_the_last_pages_are_read_from_the_end()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        _host.Sql.Queries["SELECT TOP (@Most) ZedId"] = _ => [new { ZedId = "ZEDM000002", Level = "Bronze" }, new { ZedId = "ZEDM000001", Level = "Gold" }, new { ZedId = "ZEDM000003", Level = "Gold" }];
        _host.Sql.Queries["SELECT M.ZedId, M.PublicCertificationId AS Id"] = _ =>
            [new { ZedId = "ZEDM000003", Id = 3, Name = "Three", Level = "Gold", Status = "Active" }, new { ZedId = "ZEDM000001", Id = 1, Name = "One", Level = "Gold", Status = "Active" }];
        var found = await JsonAsync(visitor, Url + "?q=castings&level=Gold");
        Assert.Equal((2, 3), (found.GetProperty("total").GetInt64(), found.GetProperty("all").GetInt64()));
        Assert.Equal(["One", "Three"], found.GetProperty("units").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.DoesNotContain("ZEDM", found.ToString());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal));

        // 34 units: the 4 of page 4 are the first 4 from the end.
        await JsonAsync(visitor, Url + "?page=4");
        var (sql, args) = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal));
        Assert.Contains("ORDER BY PublicName DESC, ZedId DESC", sql);
        Assert.Equal(("0", "4"), (FakeSql.Arg(args, "Skip"), FakeSql.Arg(args, "Take")));
        await JsonAsync(visitor, Url + "?page=2");
        Assert.DoesNotContain("DESC", _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT M.PublicCertificationId", StringComparison.Ordinal)).Name);
    }

    [Fact]
    public async Task Visitors_who_open_a_new_picture_at_the_same_moment_all_get_it()
    {
        Picture("mobileapi/SaPhotos/ZEDM000001/Gold/BasicInfo/castings.jpg");
        await SaveAsync(true);
        var visitors = Enumerable.Range(0, 12).Select(_ => _host.CreateClient()).ToList();
        var answers = await Task.WhenAll(visitors.Select(v => v.GetAsync(Url + "/7/pictures/0")));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.All(answers, a => Assert.Equal("image/jpeg", a.Content.Headers.ContentType?.MediaType));
    }

    [Fact]
    public async Task A_picture_goes_out_as_a_small_copy_without_its_hidden_place_and_is_made_once()
    {
        var original = Picture("mobileapi/SaPhotos/ZEDM000001/Gold/BasicInfo/castings.jpg");
        Assert.Contains("GPS-PLACE", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(original)));
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        Assert.Equal([true, false], (await JsonAsync(visitor, Url + "/7")).GetProperty("products").EnumerateArray().Select(p => p.GetProperty("picture").GetBoolean()));
        var answer = await visitor.GetAsync(Url + "/7/pictures/0");
        Assert.Equal("image/jpeg", answer.Content.Headers.ContentType!.MediaType);
        var bytes = await answer.Content.ReadAsByteArrayAsync();
        using (var small = SKBitmap.Decode(bytes)) Assert.Equal((720, 540), (small.Width, small.Height));
        Assert.DoesNotContain("GPS-PLACE", System.Text.Encoding.Latin1.GetString(bytes));
        var folder = Path.Combine(_host.StorageRoot, "PublicPictures");
        var copy = Assert.Single(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        var made = File.GetLastWriteTimeUtc(copy);
        Assert.Equal(bytes, await visitor.GetByteArrayAsync(Url + "/7/pictures/0"));
        Assert.Equal(made, File.GetLastWriteTimeUtc(Assert.Single(Directory.GetFiles(folder, "*", SearchOption.AllDirectories))));
        foreach (var none in new[] { "1", "2", "-1" }) Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{Url}/7/pictures/{none}")).StatusCode);

        // Another unit's file, or one outside the folders, is never opened.
        Picture("mobileapi/SaPhotos/ZEDM000002/Gold/BasicInfo/other.jpg");
        _products = [Product(1, "A", "No", "../../../ZEDM000002/Gold/BasicInfo/other.jpg"), Product(2, "B", "No", "mobileapi/SaPhotos/ZEDM000002/Gold/BasicInfo/other.jpg")];
        foreach (var no in new[] { 0, 1 }) Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{Url}/7/pictures/{no}")).StatusCode);
    }

    [Fact]
    public async Task Only_the_admin_sees_and_changes_the_switches()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.CreateClient().GetAsync(AdminUrl)).StatusCode);
        foreach (var path in new[] { AdminUrl, AdminUrl + "/preview", AdminUrl + "/preview/page", AdminUrl + "/preview/7" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1")).GetAsync(path)).StatusCode);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var s = await JsonAsync(admin, AdminUrl);
        Assert.False(s.GetProperty("on").GetBoolean());
        Assert.Equal([S.Expired], s.GetProperty("items").EnumerateArray().Where(i => !i.GetProperty("on").GetBoolean()).Select(i => i.GetProperty("key").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(AdminUrl, new { on = true, items = new[] { new { key = "email", on = true } } })).StatusCode);
        Assert.DoesNotContain(S.Key, _settings.Keys);
        // A value nobody can read closes the page.
        _settings[S.Key] = "{\"on\":tru";
        Assert.False(S.Parse(_settings[S.Key]).On);
    }

    [Fact]
    public async Task Too_many_questions_from_one_address_are_refused()
    {
        _host.Settings["RateLimits:PublicCertifiedList"] = "3";
        var visitor = _host.CreateClient();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(Url + "/page")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await visitor.GetAsync(Url + "/page")).StatusCode);
    }
}
