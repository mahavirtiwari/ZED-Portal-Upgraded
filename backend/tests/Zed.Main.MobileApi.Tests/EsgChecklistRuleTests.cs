using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Forms;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (rule 47, the user: "This is fine. Hope you have checked this"): the Admin edits the ESG / Social-OHS questions, switches them
/// off or limits them; every question shown must be answered. The server's side of it, for the MSME app and for surveillance.
/// </summary>
public sealed class EsgChecklistRuleTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private readonly SurveillanceAppHost _surveillance = new();
    private readonly MobileTestHost _main = new();
    private readonly FakeEsgChecklistStore _store = new();

    public void Dispose()
    {
        _surveillance.Dispose();
        _main.Dispose();
    }

    private sealed record Side(HttpClient Client, FakeSql Sql, string Url, string Procedure);

    private Side For(string system)
    {
        var surveillance = system == "Surveillance";
        var host = surveillance ? _surveillance.Host : _main;
        if (surveillance) _surveillance.Sql.Unit(Zed, "Silver", "ZEDBAS0001");
        else _main.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?> { ["BronzeStatus"] = 0, ["SilverStatus"] = 1, ["GoldStatus"] = 0, ["SilverStatusOfNc"] = 0 }]);
        var procedure = surveillance ? "SP_APP_SURVEILLANCE_INSERT_ESG_CHECKLIST" : "SP_APP_MSME_INSERT_ESG_CHECKLIST";
        host.Sql.Procs[procedure] = _ => FakeSql.Sets([new { Status = 1, ErrorMessage = "Data submitted Successfully." }]);
        var client = host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IEsgChecklistStore>();
            s.AddSingleton<IEsgChecklistStore>(_store);
            if (!surveillance) return;
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton<ISqlExecutor>(_surveillance.Sql);
        })).CreateClient();
        return new Side(client, host.Sql, surveillance ? "/Surveillance/SubmitEsgChecklist" : "/Msme/SubmitEsgChecklist", procedure);
    }

    private static async Task<(string? Status, string? Message)> SendAsync(Side s, object esg, object social)
    {
        var body = JsonSerializer.Serialize(new { userName = Zed, certificationType = "Silver", deviceInfo = new { deviceId = "dev-1" }, esgChecklist = esg, socialOhsChecklist = social });
        var r = await s.Client.PostAsync(s.Url, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        return (e.GetProperty("status").GetString(), e.GetProperty("errorMessage").GetString());
    }

    private static bool Saved(Side s) => s.Sql.Calls.Any(c => c.Name == s.Procedure);

    private static readonly object[] Good = [new { code = "16", question = "Minimum wage?", answer = "Yes" }];

    [Theory]
    [InlineData("Main")]
    [InlineData("Surveillance")]
    public async Task A_blank_answer_is_refused_and_nothing_is_saved(string system)
    {
        var s = For(system);
        object[] blanks =
        [
            new { code = "1", question = "Q1" },                       // as the app sends an unanswered question: no "answer" at all
            new { code = "1", question = "Q1", answer = "" },
            new { code = "1", question = "Q1", answer = "  " },
            new { code = "2", question = "Q2", answer = "Yes", ifYesQuestion = "Which?", ifYesAnswer = "" },
            new { code = "2", question = "Q2", answer = "No", ifNoQuestion = "Why not?" },
        ];
        foreach (var blank in blanks)
        {
            Assert.Equal(("0", "Please answer to all the questions."), await SendAsync(s, new[] { blank }, Good));
            Assert.Equal(("0", "Please answer to all the questions."), await SendAsync(s, Good, new[] { blank }));
        }
        // No answers at all, while the unit has questions.
        Assert.Equal(("0", "Please answer to all the questions."), await SendAsync(s, Array.Empty<object>(), Array.Empty<object>()));
        Assert.False(Saved(s));

        // The follow-up of the other answer is not shown, so it is not demanded.
        Assert.Equal("1", (await SendAsync(s, new[] { new { code = "2", question = "Q2", answer = "Not Applicable", ifYesQuestion = "", ifYesAnswer = "", ifNoQuestion = "", ifNoAnswer = "" } }, Good)).Status);
        Assert.True(Saved(s));
    }

    [Theory]
    [InlineData("Main")]
    [InlineData("Surveillance")]
    public async Task With_every_question_switched_off_or_for_others_the_unit_goes_on(string system)
    {
        var std = EsgChecklistFormat.Standard;
        _store.Row = new EsgChecklistRow(2, EsgChecklistFormat.ToStore(new EsgChecklistDefinition([
            std.Sections[0] with { Questions = [.. std.Sections[0].Questions.Select(q => q with { Disabled = true })] },
            std.Sections[1] with { Questions = [.. std.Sections[1].Questions.Select(q => q with { Levels = ["Gold"] })] },
        ])), "ADMIN1", null);
        var s = For(system);
        Assert.Equal("1", (await SendAsync(s, Array.Empty<object>(), Array.Empty<object>())).Status);
        Assert.True(Saved(s));
    }
}
