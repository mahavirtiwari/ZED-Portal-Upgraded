using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Zed.Core.Http;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-19 (security audit M-09, I-05): the security headers of every response and the pages' CSP.</summary>
public sealed class SecurityHeadersTests : IDisposable
{
    private readonly TestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static string Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) ? string.Join(",", v)
        : r.Content.Headers.TryGetValues(name, out var c) ? string.Join(",", c) : "";

    /// <summary>A bare app with the middleware: /page answers HTML, /json JSON.</summary>
    private static async Task<WebApplication> AppAsync(params (string Key, string Value)[] settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        foreach (var (k, v) in settings) builder.Configuration[k] = v;
        builder.Services.AddRouting();
        var app = builder.Build();
        app.UseZedSecurityHeaders();
        app.MapGet("/page", () => Results.Content("<html></html>", "text/html; charset=utf-8"));
        app.MapGet("/json", () => Results.Json(new { ok = true }));
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task Every_portal_answer_carries_the_headers_and_json_no_page_policy()
    {
        var r = await _host.CreateClient().GetAsync("/api/config");
        Assert.Equal("nosniff", Header(r, "X-Content-Type-Options"));
        Assert.Equal("SAMEORIGIN", Header(r, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Header(r, "Referrer-Policy"));
        Assert.Contains("camera=()", Header(r, "Permissions-Policy"));
        Assert.Contains("geolocation=(self)", Header(r, "Permissions-Policy"));
        Assert.Contains("microphone=(self)", Header(r, "Permissions-Policy"));   // 2026-12-30: voice typing on the web pages
        Assert.Equal("", Header(r, "Content-Security-Policy"));
        Assert.Equal("", Header(r, "Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public async Task Pages_get_a_report_only_policy_by_default()
    {
        await using var app = await AppAsync();
        var client = app.GetTestClient();
        var page = await client.GetAsync("/page");
        Assert.Equal("", Header(page, "Content-Security-Policy"));
        var policy = Header(page, "Content-Security-Policy-Report-Only");
        Assert.Contains("default-src 'self'", policy);
        Assert.Contains("frame-ancestors 'self'", policy);
        Assert.Contains("object-src 'none'", policy);
        Assert.Contains("https://www.google.com/recaptcha/", policy);
        Assert.Contains("https://translation-plugin.bhashini.co.in", policy);
        Assert.Contains("form-action 'self' https://secure.ccavenue.com", policy);
        Assert.Contains("report-uri /api/security/csp-report", policy);
        Assert.Equal("", Header(await client.GetAsync("/json"), "Content-Security-Policy-Report-Only"));
    }

    [Theory]
    [InlineData("Enforce", "Content-Security-Policy")]
    [InlineData("enforce", "Content-Security-Policy")]
    [InlineData("Report-Only", "Content-Security-Policy-Report-Only")]
    [InlineData("nonsense", "Content-Security-Policy-Report-Only")]
    public async Task The_setting_picks_the_header(string mode, string header)
    {
        await using var app = await AppAsync((SecurityHeaders.CspSetting, mode));
        var page = await app.GetTestClient().GetAsync("/page");
        Assert.Contains("default-src 'self'", Header(page, header));
    }

    [Fact]
    public async Task Off_sends_no_policy_and_enforce_limits_framing_of_other_answers()
    {
        await using (var off = await AppAsync((SecurityHeaders.CspSetting, "Off")))
        {
            var page = await off.GetTestClient().GetAsync("/page");
            Assert.Equal("", Header(page, "Content-Security-Policy") + Header(page, "Content-Security-Policy-Report-Only"));
            Assert.Equal("nosniff", Header(page, "X-Content-Type-Options"));
        }
        await using var enforce = await AppAsync((SecurityHeaders.CspSetting, "Enforce"));
        Assert.Equal("frame-ancestors 'self'", Header(await enforce.GetTestClient().GetAsync("/json"), "Content-Security-Policy"));
    }

    [Fact]
    public async Task Other_framing_sites_replace_x_frame_options_with_frame_ancestors()
    {
        await using var app = await AppAsync((SecurityHeaders.FrameAncestorsSetting, "https://zed.msme.gov.in/page, http://plain.example, junk"),
            (SecurityHeaders.ReferrerPolicySetting, "same-origin"));
        var page = await app.GetTestClient().GetAsync("/page");
        Assert.Equal("", Header(page, "X-Frame-Options"));
        Assert.Contains("frame-ancestors 'self' https://zed.msme.gov.in;", Header(page, "Content-Security-Policy-Report-Only"));
        Assert.Equal("same-origin", Header(page, "Referrer-Policy"));
    }

    [Fact]
    public void Inline_scripts_are_allowed_by_hash_and_the_gateway_by_origin()
    {
        const string html = "<head><script src=\"main.js\" type=\"module\"></script><script>document.title='x'</script></head>";
        var hashes = SecurityHeaders.InlineScriptHashes(html);
        var expected = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("document.title='x'")));
        Assert.Equal([expected], hashes);
        var policy = SecurityHeaders.Policy(hashes, [], "https://pay.example.in/transaction.do?command=x", null);
        Assert.Contains($"'sha256-{expected}'", policy);
        Assert.Contains("https://pay.example.in", policy);
        Assert.DoesNotContain("report-uri", policy);
    }

    [Fact]
    public void Hsts_keeps_30_days_until_the_settings_say_otherwise()
    {
        HstsOptions Options(params (string, string)[] s)
        {
            var services = new ServiceCollection();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(s.Select(x => new KeyValuePair<string, string?>(x.Item1, x.Item2))).Build();
            services.AddZedSecurityHeaders(config);
            return services.BuildServiceProvider().GetRequiredService<IOptions<HstsOptions>>().Value;
        }
        var today = Options();
        Assert.Equal(TimeSpan.FromDays(30), today.MaxAge);
        Assert.False(today.IncludeSubDomains);
        var year = Options((SecurityHeaders.HstsMaxAgeDaysSetting, "365"), (SecurityHeaders.HstsIncludeSubDomainsSetting, "true"));
        Assert.Equal(TimeSpan.FromDays(365), year.MaxAge);
        Assert.True(year.IncludeSubDomains);
    }

    [Fact]
    public async Task Reports_are_taken_without_sign_in_and_big_ones_refused()
    {
        var client = _host.CreateClient();
        const string report = """{"csp-report":{"document-uri":"https://zed.example/report/link?t=SECRET","violated-directive":"script-src-elem","blocked-uri":"https://evil.example/x.js?k=1"}}""";
        var ok = await client.PostAsync(SecurityHeaders.ReportPath, new StringContent(report, Encoding.UTF8, "application/csp-report"));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var big = await client.PostAsync(SecurityHeaders.ReportPath, new StringContent(new string('x', SecurityHeaders.MaxReportBytes + 10), Encoding.UTF8, "application/csp-report"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.StatusCode);
    }

    [Fact]
    public void Reports_lose_query_strings_and_both_formats_are_read()
    {
        var old = SecurityHeaders.ReadReports(Encoding.UTF8.GetBytes(
            """{"csp-report":{"document-uri":"https://zed.example/report/link?t=SECRET","effective-directive":"img-src","blocked-uri":"data","source-file":"https://zed.example/main.js","line-number":12}}"""));
        var v = Assert.Single(old);
        Assert.Equal("img-src", v.Directive);
        Assert.Equal("https://zed.example/report/link", v.Page);
        Assert.Equal("data", v.Blocked);
        Assert.Equal("https://zed.example/main.js:12", v.Source);
        var api = SecurityHeaders.ReadReports(Encoding.UTF8.GetBytes(
            """[{"type":"csp-violation","body":{"documentURL":"https://zed.example/a?x=1#f","effectiveDirective":"script-src-elem","blockedURL":"https://cdn.example/s.js?v=2","disposition":"report"}}]"""));
        var a = Assert.Single(api);
        Assert.Equal("https://cdn.example/s.js", a.Blocked);
        Assert.Equal("report", a.Disposition);
        Assert.Empty(SecurityHeaders.ReadReports(Encoding.UTF8.GetBytes("not json")));
    }
}
