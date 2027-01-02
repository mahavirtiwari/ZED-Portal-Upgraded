using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.PublicWebsite;
using Zed.Portal.Features.Staff.FinancialDashboard;
using static Zed.Portal.Features.PublicWebsite.PublicCounterCatalogue;
using Counting = Zed.Portal.Features.PublicWebsite.PublicCounterCounting;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (rule 108): the public counters. Closed at the start; only what the Admin shows is sent; a count adds up by state and by
/// manufacturing / services; the page never counts by itself.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]
public sealed class PublicCountersTests : IDisposable
{
    private const string Url = "/api/public/counters";
    private const string AdminUrl = "/api/staff/public-website/counters";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, string> _settings = [];

    public PublicCountersTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[PortalSettingsSql] = _ => _settings.Select(kv => (object)new PortalSettings.SettingRow(kv.Key, kv.Value)).ToList();
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, args) => { _settings[FakeSql.Arg(args, "SettingKey")!] = FakeSql.Arg(args, "SettingValue")!; return 1; };
        q[SchemeStore.AllSql] = _ =>
        [
            new { Id = 1L, SchemeCode = "FA", SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = "FA", Name = "Financial Assistance" }), Active = true, OrderNo = (int?)1 },
            new { Id = 2L, SchemeCode = "SCH2", SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = "SCH2", Name = "Stock Market" }), Active = true, OrderNo = (int?)2 },
            new { Id = 3L, SchemeCode = "PLANTUP", SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = "PLANTUP", Name = "Plant upgrade" }), Active = true, OrderNo = (int?)3 },
        ];
        q[Counting.MainSql] = _ =>
        [
            Row(Registered, 9, "Manufacturing", 100), Row(Registered, 9, "Services", 40), Row(Registered, 27, "Manufacturing", 30), Row(Registered, null, null, 2),
            Row("level:Bronze", 9, "Manufacturing", 20), Row("level:Bronze", 27, "Services", 5), Row("level:Gold", 9, "Manufacturing", 3), Row("level:ZED-X", 27, "Manufacturing", 1),
            Row(FeeCertification, 9, "Manufacturing", 4, 40000), Row(FeeCertification, 27, "Services", 1, 10000), Row(JoiningReward, 9, "Services", 1, 10000),
            Row("claim:", 9, "Manufacturing", 1, 45000), Row("claim:FA", 27, "Manufacturing", 1, 5000), Row("claim:SCH2", 9, "Manufacturing", 1, 700), Row("claim:PLANTUP", 9, "Services", 1, 90000),
        ];
    }

    private const string PortalSettingsSql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings";

    public void Dispose() => _host.Dispose();

    private static object Row(string key, int? state, string? kind, long units, decimal amount = 0) =>
        new { Key = key, PlantCode = state, PlantName = (string?)null, OwnCode = (int?)null, OwnName = (string?)null, Kind = kind, Units = units, Amount = amount };

    private async Task CountAsync()
    {
        using var scope = _host.Services.CreateScope();
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<Counting>().CountAsync(CancellationToken.None));
    }

    private static async Task<JsonElement> JsonAsync(HttpClient client, string url) => JsonDocument.Parse(await client.GetStringAsync(url)).RootElement;

    private static JsonElement Number(JsonElement json, string key, string list = "counters") => json.GetProperty(list).EnumerateArray().Single(n => n.GetProperty("key").GetString() == key);

    private static string[] Keys(JsonElement json, string list = "counters") => [.. json.GetProperty(list).EnumerateArray().Select(n => n.GetProperty("key").GetString()!)];

    private static object Save(bool on = true, bool split = true, bool states = true, params (string Key, bool On)[] items) =>
        new { on, split, states, items = items.Select(i => new { key = i.Key, on = i.On }) };

    [Fact]
    public async Task The_page_is_closed_until_the_admin_opens_it_and_a_visitor_never_starts_a_count()
    {
        await CountAsync();
        var visitor = _host.CreateClient();
        var closed = await visitor.GetStringAsync(Url);
        Assert.Equal("""{"open":false,"at":null,"counters":null,"benefits":null}""", closed);

        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(142 + 30, Number(await JsonAsync(admin, AdminUrl + "/preview"), Registered).GetProperty("total").GetDecimal());   // the Admin can preview it
        (await admin.PutAsJsonAsync(AdminUrl, Save())).EnsureSuccessStatusCode();

        var counts = _host.Sql.Calls.Count(c => c.Name.Contains("#U"));
        var open = await JsonAsync(visitor, Url);
        Assert.True(open.GetProperty("open").GetBoolean());
        Assert.Equal([Registered, Benefits, Bronze, Silver, Gold, ZedX], Keys(open));
        Assert.Equal(counts, _host.Sql.Calls.Count(c => c.Name.Contains("#U")));
    }

    [Fact]
    public async Task Every_number_is_the_sum_of_its_states_and_the_money_of_the_benefits_shown()
    {
        await CountAsync();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var page = await JsonAsync(admin, AdminUrl + "/preview");
        foreach (var n in page.GetProperty("counters").EnumerateArray().Concat(page.GetProperty("benefits").EnumerateArray()))
        {
            var states = n.GetProperty("states").EnumerateArray().ToList();
            foreach (var part in new[] { "total", "manufacturing", "services" })
                Assert.Equal(n.GetProperty(part).GetDecimal(), states.Sum(s => s.GetProperty(part).GetDecimal()));
        }
        var registered = Number(page, Registered);
        Assert.Equal((172m, 130m, 40m), (registered.GetProperty("total").GetDecimal(), registered.GetProperty("manufacturing").GetDecimal(), registered.GetProperty("services").GetDecimal()));
        Assert.Equal(2m, registered.GetProperty("states").EnumerateArray().Single(s => s.GetProperty("state").GetString() == "").GetProperty("total").GetDecimal());
        // The claims of before the schemes and the FA scheme are one benefit; stock market is shown from the start, another scheme is not.
        Assert.Equal(50000m, Number(page, Fa, "benefits").GetProperty("total").GetDecimal());
        Assert.Equal([FeeCertification, FeeHandholding, FeeSurveillance, JoiningReward, Fa, Tu, "scheme:SCH2"], Keys(page, "benefits"));
        Assert.Equal(40000m + 10000 + 10000 + 50000 + 700, Number(page, Benefits).GetProperty("total").GetDecimal());

        (await admin.PutAsJsonAsync(AdminUrl, Save(false, true, true, ("scheme:PLANTUP", true), (Fa, false)))).EnsureSuccessStatusCode();
        page = await JsonAsync(admin, AdminUrl + "/preview");
        Assert.DoesNotContain(Fa, Keys(page, "benefits"));
        Assert.Equal(40000m + 10000 + 10000 + 700 + 90000, Number(page, Benefits).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task What_the_admin_hides_is_not_sent_at_all()
    {
        await CountAsync();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsJsonAsync(AdminUrl, Save(true, false, false, (Benefits, false), (Gold, false)))).EnsureSuccessStatusCode();
        var visitor = _host.CreateClient();
        var page = await JsonAsync(visitor, Url);
        Assert.Equal([Registered, Bronze, Silver, ZedX], Keys(page));
        Assert.Empty(Keys(page, "benefits"));
        Assert.All(page.GetProperty("counters").EnumerateArray(), n =>
            Assert.All(new[] { "manufacturing", "services", "states" }, p => Assert.Equal(JsonValueKind.Null, n.GetProperty(p).ValueKind)));

        // Shown again: the choice goes back to the start and is not kept.
        (await admin.PutAsJsonAsync(AdminUrl, Save(true, true, true, (Benefits, true), (Gold, true)))).EnsureSuccessStatusCode();
        Assert.Empty(PublicCounterSettings.Parse(_settings[PublicCounterSettings.Key]).Shown);
        Assert.Contains(Gold, Keys(await JsonAsync(visitor, Url)));
    }

    [Fact]
    public async Task Only_the_admin_sees_and_changes_the_switches()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = await JsonAsync(admin, AdminUrl);
        Assert.False(json.GetProperty("on").GetBoolean());
        Assert.False(json.GetProperty("benefits").EnumerateArray().Single(b => b.GetProperty("key").GetString() == "scheme:PLANTUP").GetProperty("on").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(AdminUrl, Save(true, true, true, ("scheme:GONE", true)))).StatusCode);
        Assert.DoesNotContain(PublicCounterSettings.Key, _settings.Keys);

        foreach (var user in new[] { "MASTER1", "AGENCY1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(AdminUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(AdminUrl + "/preview")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync(AdminUrl, Save())).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.CreateClient().GetAsync(AdminUrl + "/preview")).StatusCode);
    }

    [Fact]
    public async Task The_public_address_is_limited_per_address()
    {
        var visitor = _host.CreateClient();
        for (var i = 0; i < 60; i++) Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await visitor.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task A_database_that_cannot_be_read_keeps_its_earlier_numbers_and_their_time()
    {
        var earlier = new DateTime(2027, 1, 1, 9, 0, 0);
        _settings[PublicCounterNumbers.Key] = new PublicCounterNumbers(
            new Dictionary<string, DateTime> { [Counting.Main] = earlier, [Counting.Consultancy] = earlier },
            [new(Counting.Main, Registered, "9", 1, 1, 0), new(Counting.Consultancy, FeeHandholding, "9", 500.5m, 0, 0)]).Serialize();
        await CountAsync();   // only the main database is configured on the test host
        var now = PublicCounterNumbers.Parse(_settings[PublicCounterNumbers.Key])!;
        Assert.Equal(earlier, now.At);
        Assert.Equal(500.5m, now.Cells.Single(c => c.Source == Counting.Consultancy).Total);
        Assert.Equal(172, now.Cells.Where(c => c.Key == Registered).Sum(c => c.Total));

        _host.Sql.Queries[Counting.MainSql] = _ => throw new TestDbException("Timeout");
        using var scope = _host.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<Counting>().CountAsync(CancellationToken.None));
        Assert.Equal(172, PublicCounterNumbers.Parse(_settings[PublicCounterNumbers.Key])!.Cells.Where(c => c.Key == Registered).Sum(c => c.Total));
    }

    [Theory]
    [InlineData(9, null, "9")]
    [InlineData(25, null, "38")]
    [InlineData(26, "DADRA AND NAGAR HAVELI", "38")]
    [InlineData(null, "Dadar and Nagar Haveli", "38")]
    [InlineData(null, "The Dadra & Nagar Haveli and Daman & Diu", "38")]
    [InlineData(null, "JAMMU  & KASHMIR", "1")]
    [InlineData(null, "Orissa", "21")]
    [InlineData(99, "TELANGANA", "36")]
    [InlineData(null, "ATLANTIS", null)]
    [InlineData(null, null, null)]
    public void A_state_is_known_by_its_code_or_name(int? code, string? name, string? expected) => Assert.Equal(expected, Counting.StateCode(code, name));

    [Theory]
    [InlineData("2027-01-02T05:10", "2027-01-02T06:00")]
    [InlineData("2027-01-02T06:00", "2027-01-02T07:00")]
    [InlineData("2027-01-02T21:59", "2027-01-02T22:00")]
    [InlineData("2027-01-02T22:00", "2027-01-03T06:00")]
    [InlineData("2027-01-02T23:30", "2027-01-03T06:00")]
    [InlineData("2027-01-02T00:00", "2027-01-02T06:00")]
    public void Counted_every_hour_from_6_to_10_in_the_evening(string now, string next) =>
        Assert.Equal(DateTime.Parse(next), PublicCountersService.Next(DateTime.Parse(now)));

    [Fact]
    public void A_value_that_cannot_be_read_opens_nothing()
    {
        foreach (var bad in new[] { null, "", "{", "[]", "\"x\"" })
        {
            Assert.False(PublicCounterSettings.Parse(bad).On);
            Assert.Null(PublicCounterNumbers.Parse(bad));
        }
    }

    // ------------------------------------------------------------------ the real local databases (ZED_TEST_SQL)

    private sealed class Memory : IPortalSettings
    {
        public Dictionary<string, string?> Values { get; } = [];
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Values.GetValueOrDefault(key));
        public Task SetAsync(string key, string? value, string userId, CancellationToken ct = default) { Values[key] = value; return Task.CompletedTask; }
    }

    private sealed class TestDbException(string message) : System.Data.Common.DbException(message);

    private sealed class CountRow { public string? K { get; init; } public decimal N { get; init; } }

    /// <summary>Counts the three local databases and checks every counter against its own plain count, and its states against its total.</summary>
    [Fact]
    public async Task On_the_real_databases_the_states_add_up_to_every_counter()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var name = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs).InitialCatalog;
        var prefix = name.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? name[..^"ZEDCS_V2_LIVE".Length] : "";
        string On(string db) => new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + db }.ConnectionString;
        SqlExecutor main = new(cs), consultancy = new(On("ZED_CONSULTANT")), surveillance = new(On("ZED_SURVEILLANCE"));
        var services = new ServiceCollection().AddSingleton(new PortalHost(PortalSystem.Main)).AddSingleton<ISqlExecutor>(main)
            .AddKeyedSingleton<ISqlExecutor>(ZedDatabases.Consultancy, consultancy).AddKeyedSingleton<ISqlExecutor>(ZedDatabases.Surveillance, surveillance)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).BuildServiceProvider();
        var memory = new Memory();
        var counted = await new Counting(services, memory, NullLogger<Counting>.Instance).CountAsync(CancellationToken.None);
        Assert.Equal(3, counted!.Sources.Count);
        var kept = PublicCounterNumbers.Parse(memory.Values[PublicCounterNumbers.Key])!;
        Assert.Equal(counted.Cells, kept.Cells);

        // Plain counts, without states or types.
        const string test = "(SELECT ZedId FROM dbo.MsmeBasicInformation WHERE UdyogAadharNo IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915'))";
        var expected = (await main.QuerySqlAsync<CountRow>(
            "SELECT 'registered' AS K, CAST(COUNT(DISTINCT M.ZedId) AS decimal(18, 2)) AS N FROM dbo.Msme M JOIN dbo.MsmeBasicInformation B ON B.ZedId = M.ZedId " +
            $"WHERE M.ZedId NOT IN {test} UNION ALL " +
            "SELECT LOWER(REPLACE(C.Certification, '-', '')), CAST(COUNT(DISTINCT CASE WHEN CHARINDEX('_R_', C.ZedId) > 0 THEN LEFT(C.ZedId, CHARINDEX('_R_', C.ZedId) - 1) ELSE C.ZedId END) AS decimal(18, 2)) " +
            "FROM dbo.MsmeCertifications C WHERE C.ZedId NOT LIKE '%[_]D%' AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (NULLIF(C.DaCertificateNo, '') IS NOT NULL " +
            $"OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))) AND C.ZedId NOT IN {test} GROUP BY LOWER(REPLACE(C.Certification, '-', ''));"))
            .ToDictionary(r => r.K!, r => r.N);

        var settings = PublicCounterSettings.Default with { On = true };
        var page = PublicCounterView.Of(settings, BenefitsOf([]), kept);
        foreach (var n in page.Counters!.Concat(page.Benefits!))
        {
            Assert.Equal(n.Total, n.States!.Sum(s => s.Total));
            Assert.Equal(n.Manufacturing, n.States!.Sum(s => s.Manufacturing));
            Assert.Equal(n.Services, n.States!.Sum(s => s.Services));
            if (!n.Money) Assert.Equal(expected.GetValueOrDefault(n.Key), n.Total);
        }
        Assert.True(page.Counters!.Single(c => c.Key == Registered).Total > 0);
        Assert.Equal(page.Counters!.Single(c => c.Key == Benefits).Total, page.Benefits!.Sum(b => b.Total));

        // The fee subsidies are the Financial dashboard's own amounts (without the test units).
        foreach (var (db, system, key) in new[] { (main, PortalSystem.Main, FeeCertification), (consultancy, PortalSystem.Consultancy, FeeHandholding), (surveillance, PortalSystem.Surveillance, FeeSurveillance) })
        {
            var tests = (await db.QuerySqlAsync<string>("SELECT ZedId FROM dbo.MsmeBasicInformation WHERE UdyogAadharNo IN ('UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915');")).ToHashSet();
            var fees = (await db.QuerySqlAsync<FinancialDashboardData.FeeRow>(FinancialDashboardData.FeesSql(system)))
                .Where(r => !tests.Contains(r.ZedId!.Split('_')[0])).Sum(r => FinancialDashboardData.FromFee(key, r, system).SanctionedAmount);
            Assert.Equal(fees, page.Benefits!.Single(b => b.Key == key).Total);
        }
    }
}
