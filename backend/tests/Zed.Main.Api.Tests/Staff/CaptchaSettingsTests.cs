using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Options;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff;
using Zed.Portal.Features.Staff.Settings;

namespace Zed.Main.Api.Tests.Staff;

public sealed class CaptchaSettingsTests : IDisposable
{
    private readonly TestHost _host = new();

    public CaptchaSettingsTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private void Stored(string mode) => _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [new { SettingKey = "CaptchaMode", SettingValue = mode }];

    private sealed record Challenge(string Id, string Image);

    private async Task<string> AnswerAsync(string id) =>
        Encoding.ASCII.GetString((await _host.Services.GetRequiredService<IDistributedCache>().GetAsync("captcha:" + id))!);

    [Fact]
    public async Task Without_a_stored_setting_the_configuration_decides()
    {
        var client = await _host.CreateBrowserAsync();
        var config = await client.GetFromJsonAsync<SessionController.ClientConfig>("/api/config");
        Assert.False(config!.CaptchaEnabled);
        Assert.Equal("off", config.CaptchaMode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/captcha")).StatusCode);
    }

    [Fact]
    public async Task Text_captcha_is_asked_for_checked_once_and_case_insensitive()
    {
        Stored("Text");
        var client = await _host.CreateBrowserAsync();
        var config = await client.GetFromJsonAsync<SessionController.ClientConfig>("/api/config");
        Assert.True(config!.CaptchaEnabled);
        Assert.Equal("text", config.CaptchaMode);
        Assert.Equal("", config.CaptchaSiteKey);

        // No captcha, or a wrong one: refused before the password is checked.
        var r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1" });
        Assert.Equal("Invalid Captcha.", await r.ProblemTitle());
        var wrong = (await client.GetFromJsonAsync<Challenge>("/api/captcha"))!;
        r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1", captchaToken = wrong.Id + ".AAAAAA" });
        Assert.Equal("Invalid Captcha.", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_GET_USER_DETAILS");

        var c = await client.GetAsync("/api/captcha");
        Assert.Equal("no-store", c.Headers.CacheControl?.ToString());
        var challenge = (await c.Content.ReadFromJsonAsync<Challenge>())!;
        Assert.StartsWith("data:image/png;base64,", challenge.Image);
        var answer = await AnswerAsync(challenge.Id);
        Assert.Matches("^[A-HJKMNP-Z2-9]{6}$", answer);

        r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1", captchaToken = challenge.Id + "." + answer.ToLowerInvariant() });
        r.EnsureSuccessStatusCode();
        // The same captcha does not work twice.
        r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1", captchaToken = challenge.Id + "." + answer });
        Assert.Equal("Invalid Captcha.", await r.ProblemTitle());
    }

    [Fact]
    public async Task Google_without_keys_is_served_as_text()
    {
        Stored("Google");
        var client = await _host.CreateBrowserAsync();
        var config = await client.GetFromJsonAsync<SessionController.ClientConfig>("/api/config");
        Assert.Equal("text", config!.CaptchaMode);
    }

    [Fact]
    public async Task Only_the_Admin_changes_the_setting()
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/staff/settings/captcha")).StatusCode);
        foreach (var user in new[] { "MASTER1", "AGENCY1", "ASSESSOR1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync("/api/staff/settings/captcha", new { mode = "off" })).StatusCode);
        }

        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var current = await admin.GetFromJsonAsync<CaptchaSettingsController.CaptchaSettingsResponse>("/api/staff/settings/captcha");
        Assert.Equal(new CaptchaSettingsController.CaptchaSettingsResponse("off", false), current);

        Assert.Equal("Please select a captcha option.", await (await admin.PutAsJsonAsync("/api/staff/settings/captcha", new { mode = "7" })).ProblemTitle());
        Assert.Equal("Google reCAPTCHA keys are not configured on this server.",
            await (await admin.PutAsJsonAsync("/api/staff/settings/captcha", new { mode = "google" })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && Equals(FakeSql.Arg(c.Args, "SettingKey"), "CaptchaMode"));

        var r = await admin.PutAsJsonAsync("/api/staff/settings/captcha", new { mode = "text" });
        r.EnsureSuccessStatusCode();
        var merge = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && Equals(FakeSql.Arg(c.Args, "SettingKey"), "CaptchaMode"));
        Assert.Equal("Text", FakeSql.Arg(merge.Args, "SettingValue"));
        Assert.Equal("ADMIN1", FakeSql.Arg(merge.Args, "UpdatedBy"));
        // In force at once on this server (the saved row is read again, not the cached "off").
        Stored("Text");
        Assert.Equal("text", (await anonymous.GetFromJsonAsync<SessionController.ClientConfig>("/api/config"))!.CaptchaMode);
    }

    [Fact]
    public async Task Picture_is_a_png_and_unknown_or_malformed_tokens_fail()
    {
        var text = new TextCaptcha(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], TextCaptcha.Render("AB23CD")[..4]);
        foreach (var token in new[] { null, "", "nodot", "XYZ.ABCDEF", new string('a', 32) + ".ABCDEF" })
            Assert.False(await text.VerifyAsync(token));
    }

    // ------------------------------------------------------------------ 2027-01-02 (rule 102: captcha on every staff sign-in)

    private sealed class Clock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    /// <summary>A cache whose reads take a moment, as the SQL Server one: requests of the same moment all read before one removes.</summary>
    private sealed class SlowReads(IDistributedCache inner) : IDistributedCache
    {
        public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            var value = await inner.GetAsync(key, token);
            await Task.Delay(50, token);
            return value;
        }

        public byte[]? Get(string key) => inner.Get(key);
        public void Refresh(string key) => inner.Refresh(key);
        public Task RefreshAsync(string key, CancellationToken token = default) => inner.RefreshAsync(key, token);
        public void Remove(string key) => inner.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) => inner.RemoveAsync(key, token);
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => inner.Set(key, value, options);
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => inner.SetAsync(key, value, options, token);
    }

    [Theory]
    [InlineData(4.9, true)]
    [InlineData(5.1, false)]
    public async Task The_right_answer_is_taken_for_five_minutes(double minutes, bool passes)
    {
        var clock = new Clock();
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions { Clock = clock }));
        var text = new TextCaptcha(cache);
        var c = await text.CreateAsync();
        var answer = Encoding.ASCII.GetString((await cache.GetAsync("captcha:" + c.Id))!);
        clock.UtcNow += TimeSpan.FromMinutes(minutes);
        Assert.Equal(passes, await text.VerifyAsync(c.Id + "." + answer));
    }

    [Fact]
    public async Task The_same_answer_sent_several_times_at_one_moment_passes_once()
    {
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var text = new TextCaptcha(new SlowReads(cache));
        var c = await text.CreateAsync();
        var answer = Encoding.ASCII.GetString((await cache.GetAsync("captcha:" + c.Id))!);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => text.VerifyAsync(c.Id + "." + answer)));
        Assert.Single(results, r => r);
    }

    [Fact]
    public async Task After_a_wrong_password_a_new_captcha_is_needed()
    {
        Stored("Text");
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        var client = await _host.CreateBrowserAsync();
        var c = (await client.GetFromJsonAsync<Challenge>("/api/captcha"))!;
        var token = c.Id + "." + await AnswerAsync(c.Id);
        var r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Wrong#Pass1", captchaToken = token });
        Assert.Equal(StaffAuthController.InvalidCredentials, await r.ProblemTitle());
        r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1", captchaToken = token });
        Assert.Equal("Invalid Captcha.", await r.ProblemTitle());
    }

    // ------------------------------------------------------------------ 2027-01-02 (the user): the keys are tested before Google is saved

    private const string GoogleSays = """{"success":true,"hostname":"localhost"}""";

    /// <summary>Saves Google as the Admin, with Google (a fake) answering as <paramref name="respond"/> does.</summary>
    private async Task<(HttpResponseMessage Response, FakeHttp Google)> SaveGoogleAsync(string? token, Func<HttpResponseMessage> respond)
    {
        var google = new FakeHttp { Respond = _ => respond() };
        _host.Settings["Recaptcha:SiteKey"] = "site-key";
        _host.Settings["Recaptcha:SecretKey"] = "secret-key";
        _host.ExtraServices = s => s.AddHttpClient<RecaptchaVerifier>().ConfigurePrimaryHttpMessageHandler(() => new FakeHttp.Handler(google));
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(new CaptchaSettingsController.CaptchaSettingsResponse("off", true, "site-key"),
            await admin.GetFromJsonAsync<CaptchaSettingsController.CaptchaSettingsResponse>("/api/staff/settings/captcha"));
        return (await admin.PutAsJsonAsync("/api/staff/settings/captcha", new { mode = "google", googleToken = token }), google);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private int Saved() => _host.Sql.Calls.Count(c => c.Name.StartsWith("MERGE dbo.V4Settings") && Equals(FakeSql.Arg(c.Args, "SettingKey"), "CaptchaMode"));

    [Fact]
    public async Task Google_is_saved_after_its_box_passed_with_the_servers_keys()
    {
        var (r, google) = await SaveGoogleAsync("ticked", () => Json(GoogleSays));
        r.EnsureSuccessStatusCode();
        var asked = Assert.Single(google.Requests);
        Assert.Contains("secret=secret-key", asked.Body);
        Assert.Contains("response=ticked", asked.Body);
        Assert.Equal(1, Saved());
    }

    [Theory]
    [InlineData(null, "Please tick the Google box first.")]
    [InlineData("wrong-keys", "Google did not accept the test.")]
    [InlineData("firewall", "could not reach Google")]
    [InlineData("offline", "could not reach Google")]
    public async Task Google_is_not_saved_when_its_keys_do_not_work(string? token, string says)
    {
        var (r, google) = await SaveGoogleAsync(token, () => token switch
        {
            "wrong-keys" => Json("""{"success":false,"error-codes":["invalid-input-response"]}"""),
            "firewall" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Blocked</html>", Encoding.UTF8, "text/html") },
            _ => throw new HttpRequestException("No route to host"),
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(says, await r.ProblemTitle());
        Assert.Equal(token is null ? 0 : 1, google.Requests.Count);
        Assert.Equal(0, Saved());
    }
}
