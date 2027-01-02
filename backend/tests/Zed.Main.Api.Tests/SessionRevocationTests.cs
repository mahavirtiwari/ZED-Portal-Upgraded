using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Zed.Core.Security;
using Zed.Main.Api.Tests.Staff;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-19 (security audit L-04): logout ends the sign-in on the server, and a sign-in lasts at most 12 hours.</summary>
public sealed class SessionRevocationTests : IDisposable
{
    private readonly TestHost _host = new();

    public SessionRevocationTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    /// <summary>A browser whose cookies the test can read and replay.</summary>
    private sealed class Jar(HttpClient client)
    {
        public readonly Dictionary<string, string> Cookies = new(StringComparer.Ordinal);

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, IDictionary<string, string>? cookies = null)
        {
            using var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body);
            var use = cookies ?? Cookies;
            if (use.Count > 0) request.Headers.Add("Cookie", string.Join("; ", use.Select(c => c.Key + "=" + c.Value)));
            if (method != HttpMethod.Get && use.TryGetValue("XSRF-TOKEN", out var xsrf)) request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
            var response = await client.SendAsync(request);
            if (cookies is null && response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var c in set)
                {
                    var pair = c.Split(';', 2)[0].Split('=', 2);
                    if (pair.Length < 2 || pair[1].Length == 0 || c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)) Cookies.Remove(pair[0]);
                    else Cookies[pair[0]] = pair[1];
                }
            return response;
        }
    }

    private async Task<Jar> SignInAsync()
    {
        var jar = new Jar(_host.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false }));
        (await jar.SendAsync(HttpMethod.Get, "/api/auth/me")).EnsureSuccessStatusCode();
        (await jar.SendAsync(HttpMethod.Post, "/api/staff/auth/login", new { userId = "ADMIN1", password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return jar;
    }

    [Fact]
    public async Task A_copy_of_the_cookie_no_longer_works_after_logout()
    {
        var jar = await SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await jar.SendAsync(HttpMethod.Get, "/api/staff/accounts")).StatusCode);
        var copy = new Dictionary<string, string>(jar.Cookies);
        Assert.True(copy.ContainsKey("zed.main"));

        Assert.Equal(HttpStatusCode.NoContent, (await jar.SendAsync(HttpMethod.Post, "/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await jar.SendAsync(HttpMethod.Get, "/api/staff/accounts", cookies: copy)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await jar.SendAsync(HttpMethod.Get, "/api/auth/me", cookies: copy)).StatusCode);

        // A new sign-in is a new session.
        var again = await SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await again.SendAsync(HttpMethod.Get, "/api/staff/accounts")).StatusCode);
    }

    [Fact]
    public async Task Another_sign_in_of_the_same_user_stays_when_one_logs_out()
    {
        var office = await SignInAsync();
        var home = await SignInAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await home.SendAsync(HttpMethod.Post, "/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await office.SendAsync(HttpMethod.Get, "/api/staff/accounts")).StatusCode);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>2027-01-02 (the user on rule 104): 30 minutes from the last action, however long the person has been working.</summary>
    [Fact]
    public async Task A_sign_in_ends_30_minutes_after_the_last_action()
    {
        var clock = new Clock();
        _host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieAuthenticationDefaults.AuthenticationScheme).TimeProvider = clock;
        var jar = await SignInAsync();
        for (var i = 0; i < 8; i++)
        {
            clock.Now += TimeSpan.FromMinutes(i % 2 == 0 ? 10 : 29);
            Assert.Equal(HttpStatusCode.OK, (await jar.SendAsync(HttpMethod.Get, "/api/staff/accounts")).StatusCode);
        }
        clock.Now += TimeSpan.FromMinutes(31);
        Assert.Equal(HttpStatusCode.Unauthorized, (await jar.SendAsync(HttpMethod.Get, "/api/staff/accounts")).StatusCode);
    }

    private static ClaimsPrincipal SignedIn(DateTimeOffset at) => new(new ClaimsIdentity(
        [new Claim(ZedClaims.UserId, "ADMIN1"), new Claim(ZedClaims.SignedInAt, at.ToUnixTimeSeconds().ToString())], "test"));

    [Fact]
    public void A_sign_in_lasts_12_hours_by_default_and_0_switches_the_limit_off()
    {
        var now = DateTimeOffset.UtcNow;
        var config = new ConfigurationBuilder().Build();
        var twelve = SessionRevocations.AbsoluteLifetime(config);
        Assert.Equal(TimeSpan.FromHours(12), twelve);
        Assert.False(SessionRevocations.TooOld(SignedIn(now.AddHours(-11)), twelve, now));
        Assert.True(SessionRevocations.TooOld(SignedIn(now.AddHours(-13)), twelve, now));
        // A cookie from before the change has no sign-in time: it keeps its sliding 120 minutes.
        Assert.False(SessionRevocations.TooOld(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ZedClaims.UserId, "ADMIN1")], "test")), twelve, now));

        var off = new ConfigurationBuilder().AddInMemoryCollection([new(SessionRevocations.AbsoluteHoursSetting, "0")]).Build();
        Assert.False(SessionRevocations.TooOld(SignedIn(now.AddDays(-3)), SessionRevocations.AbsoluteLifetime(off), now));
        var eight = new ConfigurationBuilder().AddInMemoryCollection([new(SessionRevocations.AbsoluteHoursSetting, "8")]).Build();
        Assert.True(SessionRevocations.TooOld(SignedIn(now.AddHours(-9)), SessionRevocations.AbsoluteLifetime(eight), now));
    }
}
