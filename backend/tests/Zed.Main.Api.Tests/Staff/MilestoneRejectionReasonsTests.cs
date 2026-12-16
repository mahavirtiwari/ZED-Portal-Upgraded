using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-16: Admin → Masters → Milestone rejection reasons (the reasons a unit ticks when it rejects a handholding milestone).</summary>
public sealed class MilestoneRejectionReasonsTests : IDisposable
{
    private const string Url = "/api/staff/settings/milestone-rejection-reasons";
    private readonly TestHost _host = new();

    public MilestoneRejectionReasonsTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private List<(string Name, object? Args)> SettingWrites() =>
        _host.Sql.Calls.Where(c => c.Name.StartsWith("MERGE dbo.V4Settings") || c.Name.StartsWith("DELETE FROM dbo.V4Settings")).ToList();

    [Fact]
    public async Task The_admin_sees_saves_and_resets_the_reasons()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var body = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.False(body.GetProperty("customised").GetBoolean());
        Assert.Equal(MilestoneRejectionReasons.Defaults.Count, body.GetProperty("reasons").GetArrayLength());

        var ok = await client.PutAsJsonAsync(Url, new { reasons = new object[] { new { id = "plan", text = "Plan not followed", active = true }, new { id = "other", text = "Other", active = false } } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var args = SettingWrites().Last().Args!;
        Assert.Equal(MilestoneRejectionReasons.Key, (string)args.GetType().GetProperty("SettingKey")!.GetValue(args)!);
        Assert.Contains("Plan not followed", (string)args.GetType().GetProperty("SettingValue")!.GetValue(args)!);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(Url)).StatusCode);
        Assert.StartsWith("DELETE FROM dbo.V4Settings", SettingWrites().Last().Name);
    }

    [Theory]
    [InlineData("", true, "Every reason needs its wording.")]
    [InlineData("Busy", false, "At least one reason must be in use.")]
    [InlineData("Busy; late", true, "\"Busy; late\": the wording cannot contain a semicolon.")]
    public async Task Bad_lists_are_refused(string text, bool active, string message)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url, new { reasons = new[] { new { id = "busy", text, active } } });
        Assert.Equal(message, await r.ProblemTitle());
        Assert.Empty(SettingWrites());
    }
}
