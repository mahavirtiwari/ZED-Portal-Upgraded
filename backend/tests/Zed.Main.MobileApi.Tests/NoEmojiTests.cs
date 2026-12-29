using System.Net;
using System.Text;
using System.Text.Json;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-01: the apps' text never carries emoji; this API refuses any that come (NoEmoji.cs).</summary>
public sealed class NoEmojiTests : IDisposable
{
    private readonly MobileTestHost _host = new();
    private readonly HttpClient _client;

    public NoEmojiTests() => _client = _host.CreateClient();

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("Lock 🔐")]
    [InlineData("🖤")]
    [InlineData("ok👍🏽")]
    [InlineData("family 👨‍👩‍👧")]
    [InlineData("India 🇮🇳")]
    [InlineData("1️⃣")]
    [InlineData("❤ love")]
    [InlineData("☀ sunny")]
    [InlineData("⭐")]
    [InlineData("🃏")]
    public void Emoji_are_found(string text) => Assert.True(NoEmoji.HasEmoji(text));

    [Theory]
    [InlineData("नमस्ते, यह परीक्षण है।")]
    [InlineData("क्‍ष")]
    [InlineData("வணக்கம் தமிழ்")]
    [InlineData("ബാങ്ക്‍")]
    [InlineData("ಕನ್ನಡ తెలుగు বাংলা ગુજરાતી ਪੰਜਾਬੀ ଓଡ଼ିଆ اردو")]
    [InlineData("Cost ₹ 1,25,000.50 (approx.) – 8% @ 2 kg/m² · #12; “quoted” & ‘done’!?")]
    [InlineData("© ® ™ ↔ ↩ ✓ ° ± × ÷ € £ $ § • …")]
    [InlineData("")]
    [InlineData(null)]
    public void Indian_scripts_rupee_and_symbols_are_text(string? text) => Assert.False(NoEmoji.HasEmoji(text));

    [Fact]
    public void Nested_models_lists_dictionaries_and_json_are_searched()
    {
        Assert.True(NoEmoji.AnyEmoji(new ProbeRequest { tags = ["ok", "bad 😀"] }));
        Assert.True(NoEmoji.AnyEmoji(new ProbeRequest { deviceInfo = new DeviceInfo { deviceId = "x🔥" } }));
        Assert.True(NoEmoji.AnyEmoji(new Dictionary<string, JsonElement> { ["a"] = JsonDocument.Parse("""{"b":["c","d ✅"]}""").RootElement }));
        Assert.True(NoEmoji.AnyEmoji(new List<KeyValuePair<string, string>> { new("k", "v 🙏") }));
        Assert.False(NoEmoji.AnyEmoji(new ProbeRequest { userName = "ठीक", tags = ["₹ 10"], amount = 5m, when = DateTime.Today }));
        Assert.False(NoEmoji.AnyEmoji(null));
    }

    [Fact]
    public async Task Json_body_with_emoji_is_refused_with_the_message()
    {
        var r = await _client.PostAsync("/probe/echo", Json("""{"userName":"ZEDM000017","tags":["Others: Unit 🔐"]}"""));
        await AssertRefused(r);
    }

    [Fact]
    public async Task Hindi_tamil_and_rupee_pass()
    {
        var r = await _client.PostAsync("/probe/echo", Json("""{"userName":"नमस्ते வணக்கம்","tags":["₹ 1,000"]}"""));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("namaste வணக்கம்", e.GetProperty("userName").GetString()); // 2026-12-24: Hindi in English letters
    }

    [Fact]
    public async Task Form_fields_and_multipart_text_with_emoji_are_refused()
    {
        await AssertRefused(await _client.PostAsync("/probe/simple", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "U1 🖤" })));
        var form = new MultipartFormDataContent
        {
            { new StringContent("U2 🙂"), "userName" },
            { new ByteArrayContent([1, 2, 3]), "files", "a.jpg" },
        };
        await AssertRefused(await _client.PostAsync("/probe/files", form));
    }

    [Fact]
    public async Task A_real_action_saves_nothing_when_refused()
    {
        var r = await _client.PostAsync("/Msme/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = "ZEDMSME000001😀" }));
        await AssertRefused(r);
        // Only the maintenance check's settings read; the reset procedure never ran.
        Assert.DoesNotContain(_host.Sql.Calls, c => !c.Name.Contains("V4Setting", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task AssertRefused(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode); // 2026-12-30: the apps show the message of a "0" answer, not of an HTTP error
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(NoEmoji.Message, e.GetProperty("errorMessage").GetString());
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");
}
