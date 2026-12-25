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

    private static object Level(string scheme, string level, bool on, decimal? micro, decimal small = 0, decimal medium = 0) => new { scheme, level, on, micro, small, medium };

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
                (await client.PutAsJsonAsync(Url + "/28", new { levels = new[] { Level("certification", "Silver", false, 20) } })).StatusCode);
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
    public async Task The_changed_levels_of_one_state_are_saved_together_each_in_its_own_database()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/28", new { levels = new[] { Level("certification", "bronze", false, 20, 40, 50), Level("handholding", "ZEDX", true, 20) } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("The subsidies of Andhra Pradesh were saved.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var save = Assert.Single(Saves());
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(save.Name, "BEGIN TRANSACTION"));
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.StateAssessmentFee S WITH (UPDLOCK, HOLDLOCK) JOIN @T0", save.Name);
        Assert.Contains("FROM ZED_CONSULTANT.dbo.StateAssessmentFee S WITH (UPDLOCK, HOLDLOCK) JOIN @T1", save.Name);
        string? Arg(string name) => Convert.ToString(((Dapper.DynamicParameters)save.Args!).Get<object?>(name), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(("28", "ANDHRA PRADESH", "ADMIN1"), (Arg("StateCode"), Arg("StateName"), Arg("Actor")));
        Assert.Equal(("Bronze", "False", "40"), (Arg("Level0"), Arg("On0"), Arg("Small0")));
        Assert.Equal(("ZEDX", "True", "20"), (Arg("Level1"), Arg("On1"), Arg("Micro1")));
    }

    [Theory]
    [InlineData("99", "certification", "Silver", 100, "Please select a valid state.")]
    [InlineData("28", "handholding", "Bronze", 100, "Please select a valid level.")]
    [InlineData("28", "surveillance", "Silver", 100, "Please select a valid level.")] // surveillance has no state subsidy
    [InlineData("28", "certification", "Silver", 101, "Please enter the state's share for Silver certification, Micro units: 0 to 100, up to two decimals.")]
    [InlineData("28", "certification", "Silver", null, "Please enter the state's share for Silver certification, Micro units: 0 to 100, up to two decimals.")]
    [InlineData("28", "certification", "Silver", 0, "Please enter the state's share for Silver certification, or switch it off.")]
    public async Task One_wrong_level_refuses_the_whole_save(string state, string scheme, string level, int? micro, string message)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync($"{Url}/{state}", new { levels = new[] { Level("certification", "Gold", true, 20), Level(scheme, level, true, micro) } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(message, await r.ProblemTitle());
        Assert.Empty(Saves());
    }

    [Fact]
    public async Task Nothing_to_save_or_a_level_twice_is_refused()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url + "/28", new { levels = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync(Url + "/28", new { levels = new[] { Level("certification", "Gold", true, 20), Level("certification", "gold", true, 30) } })).StatusCode);
        Assert.Empty(Saves());
    }
}
