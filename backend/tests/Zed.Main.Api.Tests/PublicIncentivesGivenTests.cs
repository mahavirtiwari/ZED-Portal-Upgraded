using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.PublicWebsite;
using S = Zed.Portal.Features.PublicWebsite.PublicIncentiveSettings;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (rule 101): the public page of the incentives given. Closed at the start; one line for each unit with its total, the split by
/// level only in the unit's own answer; a detail the Admin hides is never sent; one unit is found by its full number only.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]
public sealed class PublicIncentivesGivenTests : IDisposable
{
    private const string Url = "/api/public/incentives-given";
    private const string AdminUrl = "/api/staff/public-website/incentives-given";
    private readonly TestHost _host = new();
    private readonly FakeSql _consultancy = new();
    private readonly Dictionary<string, string> _settings = [];

    public PublicIncentivesGivenTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.ExtraServices = s => s.AddKeyedSingleton<ISqlExecutor>("Consultancy", _consultancy);
        var q = _host.Sql.Queries;
        q["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => _settings.Select(kv => (object)new PortalSettings.SettingRow(kv.Key, kv.Value)).ToList();
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, args) => { _settings[FakeSql.Arg(args, "SettingKey")!] = FakeSql.Arg(args, "SettingValue")!; return 1; };
        q[SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = "SCH2", SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = "SCH2", Name = "Stock market listing support" }), Active = true, OrderNo = (int?)1 }];
        q[PublicIncentiveData.ClaimsSql] = _ =>
        [
            Claim("ZED1", "FA", "Bronze", 20000, new(2024, 5, 3)), Claim("ZED1", null, "Silver", 30000, new(2025, 7, 1)), Claim("ZED1", "SCH2", "Gold", 150000, new(2026, 2, 9)),
            Claim("ZED2", "FA", "Bronze", 0, null), Claim("ZED3", "FA", "Gold", 45000, new(2026, 1, 5)),
            Claim("ZED4", "SCH2", "Registration", 5000, new(2026, 1, 5)),   // never certified: not listed
            Claim("ZED9", "FA", "Bronze", 9000, new(2026, 1, 5)),           // a test unit of the old portal
        ];
        q[PublicIncentiveData.ReportedSql] = _ =>
        [
            new { UdyamNo = "UDYAM-GJ-24-0000001", CertificateNo = "15102025_500002", ApplicationId = "APP-77", ApprovalId = "APR-88", ServiceName = "Single window", IncentiveName = "Power  tariff subsidy",
                DisbursedDate = new DateTime(2026, 6, 30), DisbursedAmount = 70000m },
            new { UdyamNo = "UDYAM-XX-00-0000000", CertificateNo = "1", ApplicationId = (string?)null, ApprovalId = (string?)null, ServiceName = "S", IncentiveName = "Unit not known", DisbursedDate = new DateTime(2026, 6, 30), DisbursedAmount = 1m },
        ];
        _consultancy.Queries[PublicIncentiveData.RecommendedTuSql] = _ => [Claim("ZED3", null, "Gold", 240000, new(2026, 3, 3))];
        q[PublicIncentiveData.UnitsSql] = _ =>
        [
            Unit("ZED1", "ZED1", 11, "Velmora  Flow Controls", 24, "RAJKOT", "Small", "Female", "UDYAM-GJ-24-0000001"),
            Unit("ZED1", "ZED1_R_7", 99, "Velmora (old record)", 24, "SURAT", "Micro", "Female", "UDYAM-GJ-24-0000001"),
            Unit("ZED2", "ZED2", 12, "Ashvika Castings", 27, "PUNE", "Micro", "Male", "UDYAM-MH-26-0000002"), Unit("ZED3", "ZED3", 13, "Ombrel Polymers", 24, "SURAT", "Medium", "Male", "UDYAM-GJ-24-0000003"),
            Unit("ZED4", "ZED4", 14, "Nilgora Weaves", 24, "SURAT", "Micro", "Male", "UDYAM-GJ-24-0000004"), Unit("ZED9", "ZED9", 19, "Test unit", 9, "NOIDA", "Micro", "Male", "UDYAM-UP-29-0003915"),
        ];
        q[PublicIncentiveData.CertificatesSql] = _ =>
        [
            new { Unit = "ZED1", Level = "Bronze", DaCertificateNo = "01052024_500001", SaCertificateNo = (string?)null }, new { Unit = "ZED1", Level = "Silver", DaCertificateNo = (string?)null, SaCertificateNo = "15102025_500002" },
            new { Unit = "ZED3", Level = "Gold", DaCertificateNo = (string?)null, SaCertificateNo = "02012026_500003" },
        ];
    }

    public void Dispose() => _host.Dispose();

    private static object Claim(string unit, string? scheme, string level, decimal amount, DateTime? on) => new { Unit = unit, SchemeCode = scheme, Level = level, PaidOn = on, Amount = amount };

    private static object Unit(string unit, string zedId, int id, string name, int state, string district, string size, string gender, string udyam) => new
    {
        Unit = unit, ZedId = zedId, Id = id, Name = name, PlantUnit = (string?)null, PlantCode = state, PlantState = (string?)null, OwnCode = (int?)null, OwnState = (string?)null, PlantDistrict = district,
        OwnDistrict = (string?)null, Size = size, Gender = gender, Udyam = udyam,
    };

    private static async Task<JsonElement> JsonAsync(HttpClient client, string url) => JsonDocument.Parse(await client.GetStringAsync(url)).RootElement;

    /// <param name="flipped">The details with the other choice than at the start.</param>
    private async Task<HttpClient> SaveAsync(bool on, params string[] flipped)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsJsonAsync(AdminUrl, new { on, items = S.Details.Select(d => new { key = d.Key, on = d.ShownAtFirst != flipped.Contains(d.Key) }) })).EnsureSuccessStatusCode();
        return admin;
    }

    private static string[] Texts(JsonElement json, string list, string property) => [.. json.GetProperty(list).EnumerateArray().Select(x => x.GetProperty(property).ToString())];
    private static string[] Lines(JsonElement json) =>
        [.. json.GetProperty("units").EnumerateArray().Select(u => $"{u.GetProperty("name")} | {u.GetProperty("place")} | {u.GetProperty("size")} | {u.GetProperty("incentives")} | {u.GetProperty("amount")}")];
    private static string[] Boxes(JsonElement json) =>
        [.. json.GetProperty("boxes").EnumerateArray().Select(b => $"{b.GetProperty("name")}: {b.GetProperty("amount")} {b.GetProperty("units")}/{b.GetProperty("incentives")}")];

    [Fact]
    public async Task The_page_is_closed_until_the_admin_opens_it_and_the_admin_can_preview_it()
    {
        var visitor = await _host.CreateBrowserAsync();
        var closed = await JsonAsync(visitor, Url + "/page");
        Assert.False(closed.GetProperty("open").GetBoolean());
        Assert.All(closed.EnumerateObject().Where(p => p.Name != "open"), p => Assert.Equal(JsonValueKind.Null, p.Value.ValueKind));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url + "/11")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsJsonAsync(Url + "/check", new { number = "UDYAM-GJ-24-0000001" })).StatusCode);
        // The list of before, open to everybody, is gone.
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/public/incentives/submissions")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("FinancialAssistance") || c.Name.Contains("ApiIncentives"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(AdminUrl)).StatusCode);

        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(3, (await JsonAsync(admin, AdminUrl + "/preview")).GetProperty("total").GetInt32());
        Assert.Equal("Velmora Flow Controls", (await JsonAsync(admin, AdminUrl + "/preview/11")).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(AdminUrl + "/preview/check", new { number = "UDYAM-GJ-24-0000001" })).StatusCode);

        await SaveAsync(true);
        Assert.True((await JsonAsync(visitor, Url + "/page")).GetProperty("open").GetBoolean());
        await SaveAsync(false);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task A_unit_is_one_line_with_its_total_and_the_boxes_split_by_level()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        var page = await JsonAsync(visitor, Url + "/page");
        Assert.Equal(["fa", "Power tariff subsidy", "Stock market listing support", "tu"], page.GetProperty("incentives").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["Gujarat", "Maharashtra"], Texts(page, "states", "name"));
        Assert.Equal(["Rajkot", "Surat"], page.GetProperty("states")[0].GetProperty("districts").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["Micro", "Small", "Medium"], page.GetProperty("sizes").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["2026", "2025", "2024"], page.GetProperty("years").EnumerateArray().Select(x => x.GetString()));
        Assert.Empty(page.GetProperty("genders").EnumerateArray());   // hidden at first

        var list = await JsonAsync(visitor, Url);
        Assert.Equal(["Ashvika Castings | Pune, Maharashtra | Micro | 1 | ", "Ombrel Polymers | Surat, Gujarat | Medium | 2 | 285000", "Velmora Flow Controls | Rajkot, Gujarat | Small | 4 | 270000"], Lines(list));
        // The split by level of a unit is not in the list.
        Assert.Equal(["id", "name", "place", "size", "incentives", "amount"], list.GetProperty("units")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal([": 555000 3/7", "Bronze: 20000 2/2", "Silver: 100000 1/2", "Gold: 435000 2/3", "ZED-X: 0 0/0"], Boxes(list));
        Assert.Equal("Ombrel Polymers", Texts(await JsonAsync(visitor, Url + "?sort=amount"), "units", "name")[0]);
        Assert.Equal("Velmora Flow Controls", Texts(await JsonAsync(visitor, Url + "?sort=date"), "units", "name")[0]);

        // Only the incentives that match are counted, and the answer says so.
        var gold = await JsonAsync(visitor, Url + "?level=gold");
        Assert.True(gold.GetProperty("partly").GetBoolean());
        Assert.Equal(["Ombrel Polymers | Surat, Gujarat | Medium | 2 | 285000", "Velmora Flow Controls | Rajkot, Gujarat | Small | 1 | 150000"], Lines(gold));
        Assert.Equal(": 555000 3/7", Boxes(gold)[0]);
        Assert.Equal(["Velmora Flow Controls"], Texts(await JsonAsync(visitor, Url + "?q=flow%20VELMORA&state=24&district=rajkot&size=Small&incentive=fa&year=2025"), "units", "name"));
        Assert.Equal(0, (await JsonAsync(visitor, Url + "?q=velmora&year=2023")).GetProperty("total").GetInt32());
        Assert.Equal(3, (await JsonAsync(visitor, Url + "?gender=Female")).GetProperty("total").GetInt32());   // a hidden filter is ignored
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.GetAsync(Url + "?q=" + new string('x', 51))).StatusCode);
        // Read once, whatever the visitors search.
        Assert.Single(_host.Sql.Calls, c => c.Name == PublicIncentiveData.ClaimsSql);
    }

    [Fact]
    public async Task A_unit_shows_everything_it_got_without_its_private_numbers()
    {
        await SaveAsync(true);
        var visitor = _host.CreateClient();
        var body = await visitor.GetStringAsync(Url + "/11");
        var unit = JsonDocument.Parse(body).RootElement;
        Assert.Equal(["Bronze", "Silver", "Gold"], Texts(unit, "levels", "name"));
        Assert.Equal(270000, unit.GetProperty("amount").GetDecimal());
        Assert.Equal(["2026-06-30 dep Power tariff subsidy Single window Silver 70000", "2026-02-09 oth Stock market listing support  Gold 150000", "2025-07-01 fa   Silver 30000", "2024-05-03 fa   Bronze 20000"],
            unit.GetProperty("items").EnumerateArray().Select(i => string.Join(' ', new[] { "date", "source", "name", "service", "level", "amount" }.Select(k => i.GetProperty(k).ToString()))));
        foreach (var hidden in new[] { "UDYAM", "Female", "APP-77", "APR-88", "500002", "ZED1" }) Assert.DoesNotContain(hidden, body);
        foreach (var id in new[] { 14, 19, 99, 1 }) Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"{Url}/{id}")).StatusCode);

        await SaveAsync(true, S.Gender, S.Udyam, S.Application, S.Approval, S.Certificate);
        body = await visitor.GetStringAsync(Url + "/11");
        foreach (var shown in new[] { "UDYAM-GJ-24-0000001", "Female", "APP-77", "APR-88", "15102025_500002", "01052024_500001" }) Assert.Contains(shown, body);
        // The numbers are never in the list.
        body = await visitor.GetStringAsync(Url);
        foreach (var hidden in new[] { "UDYAM", "Female", "APP-77", "500002" }) Assert.DoesNotContain(hidden, body);
        Assert.Equal(1, (await JsonAsync(visitor, Url + "?gender=Female")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_hidden_detail_is_not_sent_and_its_filter_does_nothing()
    {
        await SaveAsync(true, S.State, S.Size, S.Level, S.Amount, S.Date, S.Service, PublicIncentive.Tu, PublicIncentive.Reported);
        var visitor = _host.CreateClient();
        var page = await JsonAsync(visitor, Url + "/page");
        foreach (var list in new[] { "states", "sizes", "genders", "years" }) Assert.Empty(page.GetProperty(list).EnumerateArray());
        Assert.Equal(["fa", "Stock market listing support"], page.GetProperty("incentives").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("district", page.GetProperty("show").EnumerateArray().Select(x => x.GetString()));   // hidden with its state

        var result = await JsonAsync(visitor, Url + "?state=27&size=Micro&level=Gold&year=2024&sort=amount");
        Assert.Equal(["Ashvika Castings |  |  | 1 | ", "Ombrel Polymers |  |  | 1 | ", "Velmora Flow Controls |  |  | 3 | "], Lines(result));
        Assert.Equal([":  3/5"], Boxes(result));
        Assert.False(result.GetProperty("partly").GetBoolean());
        var unit = await JsonAsync(visitor, Url + "/11");
        Assert.Equal(JsonValueKind.Null, unit.GetProperty("levels").ValueKind);
        Assert.Equal(JsonValueKind.Null, unit.GetProperty("amount").ValueKind);
        Assert.All(unit.GetProperty("items").EnumerateArray(), i => Assert.All(new[] { "level", "date", "amount", "service" }, k => Assert.Equal(JsonValueKind.Null, i.GetProperty(k).ValueKind)));

        await SaveAsync(true, S.Level, S.Totals);
        Assert.Empty((await JsonAsync(visitor, Url)).GetProperty("boxes").EnumerateArray());
        await SaveAsync(true, S.Totals);
        Assert.Equal([":  /", "Bronze:  /", "Silver:  /", "Gold:  /", "ZED-X:  /"], Boxes(await JsonAsync(visitor, Url)));
    }

    [Fact]
    public async Task One_unit_is_found_by_its_full_number_only()
    {
        await SaveAsync(true);
        var visitor = await _host.CreateBrowserAsync();
        Task<HttpResponseMessage> Check(string? number) => visitor.PostAsJsonAsync(Url + "/check", new { number });
        foreach (var number in new[] { " udyam-gj-24-0000001 ", "15102025_500002", "01052024_500001" })
        {
            var r = await Check(number);
            Assert.Equal("Velmora Flow Controls", JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("name").GetString());
        }
        foreach (var part in new[] { null, "", "UDYAM-GJ-24", "UDYAM-GJ-24-000000%", "500002", "Velmora Flow" }) Assert.Equal(HttpStatusCode.BadRequest, (await Check(part)).StatusCode);
        // A registered unit that got nothing is not told apart from a number that does not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await Check("UDYAM-GJ-24-0000004")).StatusCode);
        // The 11th number in a minute.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Check("UDYAM-GJ-24-0000001")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task The_admin_allows_each_kind_of_number()
    {
        await SaveAsync(true, S.ByUdyam);
        var visitor = await _host.CreateBrowserAsync();
        async Task<HttpStatusCode> Check(string number) => (await visitor.PostAsJsonAsync(Url + "/check", new { number })).StatusCode;
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.OK), (await Check("UDYAM-GJ-24-0000001"), await Check("15102025_500002")));
        await SaveAsync(true, S.ByCertificate);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (await Check("UDYAM-GJ-24-0000001"), await Check("15102025_500002")));
    }

    [Fact]
    public async Task Only_the_admin_changes_it_and_an_unknown_detail_is_refused()
    {
        var admin = await SaveAsync(false, S.Gender);
        var items = (await JsonAsync(admin, AdminUrl)).GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("key").GetString()!, i => i.GetProperty("on").GetBoolean());
        Assert.Equal([S.Udyam, S.Application, S.Approval, S.Certificate], items.Where(i => !i.Value).Select(i => i.Key));
        Assert.Equal("""{"on":false,"changed":{"gender":true}}""", _settings[S.Key]);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(AdminUrl, new { on = true, items = new[] { new { key = "pan", on = true } } })).StatusCode);
        Assert.False(S.Parse(_settings[S.Key]).On);
        Assert.Equal(S.Default, S.Parse("not json"));
    }
}
