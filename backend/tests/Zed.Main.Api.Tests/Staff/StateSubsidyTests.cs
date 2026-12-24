using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-24 (the user): Fees &amp; Finance → State Subsidies, on or off per state and level, certification and handholding.</summary>
public sealed class StateSubsidyTests : IDisposable
{
    private const string Url = "/api/staff/fees/state-subsidies";
    private readonly TestHost _host = new();

    public StateSubsidyTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private List<(string Name, object? Args)> Saves() =>
        _host.Sql.Calls.Where(c => c.Name.Contains("StateAssessmentFee S WITH", StringComparison.Ordinal)).ToList();

    private static object Row(string level, string type, decimal share, bool on, string? by = null) => new
    {
        StateCode = "28", StateName = "ANDHRA PRADESH", EnterpriseTypee = type, Certification = level, Share = (decimal?)share, SubsidyOn = on,
        UpdatedBy = by, UpdatedOn = by is null ? (DateTime?)null : new DateTime(2026, 12, 24, 5, 0, 0),
    };

    [Fact]
    public async Task Only_the_admin_sees_and_changes_the_state_subsidies()
    {
        foreach (var user in new[] { "MASTER1", "AGENCY1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await client.PutAsJsonAsync(Url + "/28/certification/Silver", new { on = false, micro = 100, small = 100, medium = 100 })).StatusCode);
        }
        Assert.Empty(Saves());
    }

    [Fact]
    public async Task Each_state_lists_every_certification_and_handholding_level()
    {
        _host.Sql.Queries[StateSubsidyController.RowsSql("ZEDCS_V2_LIVE")] = _ =>
            [Row("Silver", "Micro", 100, true, "ADMIN1"), Row("Silver", "Small", 50, true, "ADMIN1"), Row("Bronze", "Micro", 100, false)];
        _host.Sql.Queries[StateSubsidyController.RowsSql("ZED_CONSULTANT")] = _ => [Row("ZEDX", "Micro", 80, true)];
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var body = await client.GetFromJsonAsync<JsonElement>(Url);

        Assert.True(body.GetProperty("ready").GetBoolean());
        var state = Assert.Single(body.GetProperty("states").EnumerateArray());
        Assert.Equal("Andhra Pradesh", state.GetProperty("name").GetString());
        var certification = state.GetProperty("certification").EnumerateArray().ToList();
        Assert.Equal(["Bronze", "Silver", "Gold", "ZEDX"], certification.Take(4).Select(l => l.GetProperty("level").GetString()));
        Assert.Equal([false, true, false, false], certification.Take(4).Select(l => l.GetProperty("on").GetBoolean()));
        Assert.Equal((100m, 50m, 0m, "ADMIN1"), (certification[1].GetProperty("micro").GetDecimal(), certification[1].GetProperty("small").GetDecimal(),
            certification[1].GetProperty("medium").GetDecimal(), certification[1].GetProperty("updatedBy").GetString()));
        var handholding = state.GetProperty("handholding").EnumerateArray().ToList();
        Assert.Equal(["Silver", "Gold", "ZEDX"], handholding.Select(l => l.GetProperty("level").GetString()));
        Assert.Equal([false, false, true], handholding.Select(l => l.GetProperty("on").GetBoolean()));
        var others = body.GetProperty("others").EnumerateArray().Select(o => o.GetProperty("name").GetString()).ToList();
        Assert.Contains("Karnataka", others);
        Assert.DoesNotContain("Andhra Pradesh", others);
    }

    [Fact]
    public async Task One_level_of_one_state_is_switched_in_its_own_database()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/28/certification/bronze", new { on = false, micro = 100, small = 100, medium = 50 });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Andhra Pradesh's subsidy for Bronze certification is off.",
            (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var save = Assert.Single(Saves());
        Assert.Equal(StateSubsidyController.SaveSql("ZEDCS_V2_LIVE"), save.Name);
        Assert.Equal(("28", "Bronze", "False", "ADMIN1"), (FakeSql.Arg(save.Args, "StateCode"), FakeSql.Arg(save.Args, "Level"),
            FakeSql.Arg(save.Args, "On"), FakeSql.Arg(save.Args, "Actor")));

        // Another state, for handholding.
        _host.Sql.Calls.Clear();
        r = await client.PutAsJsonAsync(Url + "/29/handholding/ZEDX", new { on = true, micro = 60, small = 0, medium = 0 });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        save = Assert.Single(Saves());
        Assert.Equal(StateSubsidyController.SaveSql("ZED_CONSULTANT"), save.Name);
        Assert.Equal(("29", "KARNATAKA", "ZEDX", "True"), (FakeSql.Arg(save.Args, "StateCode"), FakeSql.Arg(save.Args, "StateName"),
            FakeSql.Arg(save.Args, "Level"), FakeSql.Arg(save.Args, "On")));
    }

    [Theory]
    [InlineData("/99/certification/Silver", 100, "Please select a valid state.")]
    [InlineData("/28/handholding/Bronze", 100, "Please select a valid level.")]
    [InlineData("/28/certification/Silver", 101, "Please enter the state's share for Micro units: 0 to 100, up to two decimals.")]
    [InlineData("/28/certification/Silver", null, "Please enter the state's share for Micro units: 0 to 100, up to two decimals.")]
    [InlineData("/28/certification/Silver", 0, "Please enter the state's share before switching the subsidy on.")]
    public async Task A_wrong_setting_is_refused(string path, int? micro, string message)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + path, new { on = true, micro, small = 0, medium = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(message, await r.ProblemTitle());
        Assert.Empty(Saves());
    }

    [Fact]
    public async Task Surveillance_has_no_state_subsidy()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync(Url + "/28/surveillance/Silver", new { on = true, micro = 1, small = 1, medium = 1 })).StatusCode);
    }
}
