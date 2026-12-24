using System.Net;
using System.Text;
using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-24: Hindi that reaches this API is saved in English letters (HindiRoman, EnglishLetters.cs).</summary>
public sealed class HindiRomanTests : IDisposable
{
    private readonly MobileTestHost _host = new();
    private readonly HttpClient _client;

    public HindiRomanTests() => _client = _host.CreateClient();

    public void Dispose() => _host.Dispose();

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "mobile", "packages"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact]
    public void The_cases_and_words_of_the_apps_hold_here_too()
    {
        var shared = Path.Combine(Repo(), "mobile", "packages", "shared");
        var cases = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(shared, "__tests__", "hindiRoman.cases.json")))!;
        Assert.True(cases.Count > 20);
        foreach (var (hindi, roman) in cases) Assert.Equal(roman, HindiRoman.Convert(hindi));
        static string Text(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.Equal(Text(Path.Combine(shared, "src", "speech", "hindiWords.json")), Text(Path.Combine(Repo(), "backend", "src", "Zed.Core", "Data", "hindiWords.json")));
    }

    [Fact]
    public void No_hindi_letter_is_left_in_broken_or_rare_spellings()
    {
        for (var c = '\u0900'; c <= '\u097F'; c++)
            foreach (var text in new[] { $"{c}", $"क{c}", $"{c}क", $"अ{c}म {c}" })
                Assert.False(HindiRoman.Has(HindiRoman.Convert(text)), $"U+{(int)c:X4}");
    }

    [Fact]
    public void Nested_text_is_converted_and_passwords_stay()
    {
        var request = new ProbeRequest { userName = "मेरा", tags = ["ठीक है", "ok"], amount = 5m };
        EnglishLetters.Convert(request);
        Assert.Equal("mera", request.userName);
        Assert.Equal(["theek hai", "ok"], request.tags!);
        var fields = new Dictionary<string, JsonElement> { ["a"] = JsonDocument.Parse("""{"b":["काम",1.50,true,null],"password":"काम"}""").RootElement };
        EnglishLetters.Convert(fields);
        Assert.Equal("""{"b":["kaam",1.50,true,null],"password":"काम"}""", fields["a"].GetRawText().Replace("\\u0915\\u093E\\u092E", "काम"));
    }

    [Fact]
    public async Task Json_and_form_requests_reach_the_action_in_english_letters()
    {
        var r = await _client.PostAsync("/probe/echo", new StringContent("""{"userName":"मशीन ठीक है","tags":["₹ 500"]}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("machine theek hai", e.GetProperty("userName").GetString());
        var form = await _client.PostAsync("/probe/simple", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "मेरा" }));
        Assert.Contains("mera", await form.Content.ReadAsStringAsync());
    }
}
