using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zed.Core.Payments;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-29 (rule 7): the real client of Udyami Bharat against a small HTTP server that answers as UBP did to the old portal.</summary>
public sealed class UdyamiBharatVerifierTests : IAsyncLifetime
{
    private WebApplication _server = null!;
    private string _base = "";
    private readonly List<string> _tokenForms = [];
    private readonly List<(string? Authorization, string Body)> _verifies = [];
    private string _tokenAnswer = """{"access_token":"T-{n}","expires_in":300,"token_type":"Bearer"}""";
    private int _tokens;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.MapPost("/token", async (HttpContext c) =>
        {
            var form = await c.Request.ReadFormAsync();
            _tokenForms.Add(string.Join("&", form.OrderBy(f => f.Key).Select(f => $"{f.Key}={f.Value}")));
            if (form["client_secret"] == "wrong") return Results.StatusCode(401);
            return Results.Content(_tokenAnswer.Replace("{n}", (++_tokens).ToString()), "application/json");
        });
        _server.MapPost("/verify", async (HttpContext c) =>
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            _verifies.Add((c.Request.Headers.Authorization, body));
            // As a strict server: the names exactly as the old portal sent them.
            var json = JsonDocument.Parse(body).RootElement;
            var ok = json.TryGetProperty("SecurityToken", out var token) && token.GetString() == "good" && json.TryGetProperty("ApplicationNo", out _);
            return Results.Content(JsonSerializer.Serialize(new { IsTokenVerifed = ok, UbpRedirectUrl = "https://ubp.ubputl.com/back" }), "application/json");
        });
        await _server.StartAsync();
        _base = _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    public async Task DisposeAsync() => await _server.DisposeAsync();

    private UdyamiBharatOptions Account(string secret = "s", string? client = null) =>
        new() { TokenUrl = _base + "/token", VerifyUrl = _base + "/verify", ClientId = client ?? Guid.NewGuid().ToString("N"), ClientSecret = secret };

    [Theory]
    [InlineData("""{"access_token":"T","expires_in":300}""")]
    [InlineData("""{"access_token":"T","expires_in":"300"}""")]
    [InlineData("""{"access_token":"T"}""")]
    public async Task The_answers_the_old_portal_understood_are_understood(string answer)
    {
        _tokenAnswer = answer;
        using var http = new HttpClient();
        var result = await new UdyamiBharatVerifier(http).VerifyAsync(Account(), "ZEDMSME000001", "good", default);
        Assert.True(result.Verified);
        Assert.Equal("https://ubp.ubputl.com/back", result.ReturnUrl);
        var (authorization, body) = Assert.Single(_verifies);
        Assert.Equal("Bearer T", authorization);
        Assert.Equal("""{"ApplicationIn":"ZEDMSME000001","ApplicationNo":"ZEDMSME000001","SecurityToken":"good"}""", body);
    }

    [Fact]
    public async Task A_wrong_token_is_not_verified_and_a_wrong_secret_is_an_error()
    {
        using var http = new HttpClient();
        var verifier = new UdyamiBharatVerifier(http);
        Assert.False((await verifier.VerifyAsync(Account(), "ZEDMSME000001", "forged", default)).Verified);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => verifier.VerifyAsync(Account("wrong"), "ZEDMSME000001", "good", default));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task The_access_token_is_kept_for_its_account_only()
    {
        using var http = new HttpClient();
        var verifier = new UdyamiBharatVerifier(http);
        var first = Account();
        await verifier.VerifyAsync(first, "ZEDMSME000001", "good", default);
        await verifier.VerifyAsync(first, "ZEDMSME000001", "good", default);
        Assert.Single(_tokenForms);
        // Other details saved by the Admin: a new access token at once.
        await verifier.VerifyAsync(Account(), "ZEDMSME000001", "good", default);
        Assert.Equal(2, _tokenForms.Count);
        Assert.NotEqual(_verifies[1].Authorization, _verifies[2].Authorization);
    }

    [Fact]
    public void Saved_details_are_used_whole_or_not_at_all()
    {
        var file = new UdyamiBharatOptions { TokenUrl = "https://file.test/token" };
        Assert.Equal(["verify address", "client ID", "client secret"], UdyamiBharatSettings.Missing(file));
        var part = UdyamiBharatSettings.Build(file, new Dictionary<string, string?> { [UdyamiBharatSettings.ClientId] = "c" });
        Assert.False(part.FromAdmin);
        var all = new Dictionary<string, string?>
        {
            [UdyamiBharatSettings.TokenUrl] = "https://a.test/token", [UdyamiBharatSettings.VerifyUrl] = "https://a.test/verify",
            [UdyamiBharatSettings.ClientId] = "c", [UdyamiBharatSettings.ClientSecret] = SettingSecret.Protect("k"),
        };
        var used = UdyamiBharatSettings.Build(file, all);
        Assert.True(used.FromAdmin && UdyamiBharatSettings.Ready(used.Options));
        Assert.Equal("k", used.Options.ClientSecret);
        Assert.Equal(["ubputl.com"], used.Options.ReturnHosts);
        all[UdyamiBharatSettings.ClientSecret] = "dpapi1:AAAA";
        var unreadable = UdyamiBharatSettings.Build(file, all);
        Assert.False(unreadable.FromAdmin);
        Assert.NotNull(unreadable.Problem);
    }
}
