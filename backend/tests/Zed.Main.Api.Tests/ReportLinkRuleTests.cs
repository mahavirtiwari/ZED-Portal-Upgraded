using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-30 (the user, old-versus-new rule 49): View Report in the ZED MSME app opens the unit's own report only, by a link that
/// ends after 10 minutes, and says so while there is no report yet. (The link itself and its page: <see cref="ReportPagesTests"/>.)
/// </summary>
public sealed class ReportLinkRuleTests : IDisposable
{
    private const string Me = DocumentsTestData.Me;
    private const string Other = DocumentsTestData.Other;
    private const string RecordQuery = "SELECT TOP 1 ZedId, Certification, CertificationStatus";
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _factory;

    public ReportLinkRuleTests()
    {
        DocumentsTestData.Register(_host);
        _factory = _host.WithWebHostBuilder(b => b.UseSetting("Mobile:AppTokenKey", Key));
    }

    public void Dispose()
    {
        _factory.Dispose();
        _host.Dispose();
    }

    private Task<string> TokenAsync(string unit, DateTimeOffset? notAfter = null)
    {
        var tokens = _factory.Services.GetRequiredService<AppTokens>();
        return notAfter is { } end ? tokens.IssueAsync(MobileApps.Msme, unit, unit, default, notAfter: end) : tokens.IssueAsync(MobileApps.Msme, unit, unit);
    }

    private async Task<HttpResponseMessage> AskAsync(string query, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Msme/AppReportLink?" + query);
        request.Headers.Add(AppTokens.Header, token);
        return await _factory.CreateClient().SendAsync(request);
    }

    private async Task<(string Status, string? Error, string? Link)> LinkAsync(string query, string token)
    {
        var json = JsonDocument.Parse(await (await AskAsync(query, token)).Content.ReadAsStringAsync()).RootElement;
        return (json.GetProperty("status").GetString()!,
            json.TryGetProperty("errorMessage", out var e) ? e.GetString() : null,
            json.TryGetProperty("url", out var u) && u.GetString() is { } url ? Uri.UnescapeDataString(url.Split("#t=")[1]) : null);
    }

    private async Task<HttpResponseMessage> OpenAsync(string link)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/report-pages/link");
        request.Headers.Add(LinkTokens.Header, link);
        return await _factory.CreateClient().SendAsync(request);
    }

    /// <summary>The unit's own Silver record at a status; every other record as the test data has it.</summary>
    private void Silver(int status, string phase, string? copyStatusOf = null)
    {
        var records = _host.Sql.Queries[RecordQuery];
        _host.Sql.Queries[RecordQuery] = args =>
        {
            var zed = FakeSql.Arg(args, "ZedId");
            if (FakeSql.Arg(args, "Certification") != "Silver") return records(args);
            if (zed == Me) return [new { ZedId = Me, Certification = "Silver", CertificationStatus = status, NcCount = 0, CertificationPhase = phase }];
            if (zed == copyStatusOf) return [new { ZedId = zed, Certification = "Silver", CertificationStatus = 16, NcCount = 0, CertificationPhase = "ACTIVE" }];
            return [];
        };
    }

    [Fact]
    public async Task A_unit_gets_its_own_report_whatever_the_address_asks()
    {
        var (status, _, link) = await LinkAsync($"certification=Bronze&zedId={Other}&record={Other}_D_45", await TokenAsync(Me));
        Assert.Equal("1", status);
        Assert.Equal(Me, (await (await OpenAsync(link!)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("zedId").GetString());

        (status, _, link) = await LinkAsync("certification=Bronze", await TokenAsync(Other));
        Assert.Equal("1", status);
        Assert.Equal(new ReportLinkTarget(ReportLinks.Assessment, Other, "Bronze", null), _factory.Services.GetRequiredService<ReportLinks>().ReadLink(link));
        // The other unit has no Silver: this unit's Silver report is not given instead.
        Assert.Equal(("0", MsmeAppReportController.NotReady, null), await LinkAsync("certification=Silver", await TokenAsync(Other)));
    }

    [Fact]
    public async Task The_link_ends_after_ten_minutes_and_an_expired_one_opens_nothing()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), ReportLinks.LinkLifetime);
        var protector = _factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Zed.ReportLink.v1").ToTimeLimitedDataProtector();
        var payload = $"1|assessment|{Me}|Bronze|";
        Assert.Equal(HttpStatusCode.OK, (await OpenAsync(protector.Protect(payload, TimeSpan.FromMinutes(1)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(protector.Protect(payload, DateTimeOffset.UtcNow.AddSeconds(-1)))).StatusCode);
    }

    [Theory]
    [InlineData(16, "ACTIVE", true)]
    [InlineData(16, "UPGRADED", true)]
    [InlineData(6, "ACTIVE", true)]
    [InlineData(99, "REJECTED", true)]     // rejected: the rejection's report
    [InlineData(6, "PENDING", false)]      // desktop done, waiting for its visit
    [InlineData(7, "PENDING", false)]      // partly rejected (desktop)
    [InlineData(17, "PENDING", false)]     // partly rejected (visit)
    [InlineData(15, "PENDING", false)]     // waiting for the agency's review
    [InlineData(2, "PENDING", false)]      // submitted
    public async Task Before_the_certification_is_complete_the_app_is_told_so(int recordStatus, string phase, bool ready)
    {
        Silver(recordStatus, phase);
        var (status, error, link) = await LinkAsync("certification=Silver", await TokenAsync(Me));
        Assert.Equal(ready ? "1" : "0", status);
        Assert.Equal(ready, link is not null);
        if (!ready) Assert.Equal("The report is available once the certification is complete.", error);
    }

    [Fact]
    public async Task After_an_upgrade_each_level_opens_its_own_report()
    {
        var token = await TokenAsync(Me);   // Bronze certified, then Silver
        foreach (var level in new[] { "Bronze", "Silver" })
        {
            var page = await (await OpenAsync((await LinkAsync("certification=" + level, token)).Link!)).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((Me, level), (page.GetProperty("recordId").GetString(), page.GetProperty("level").GetString()));
        }
    }

    [Fact]
    public async Task A_renewal_opens_the_new_report_once_certified_and_an_earlier_link_never_shows_the_unfinished_one()
    {
        var token = await TokenAsync(Me);
        var before = (await LinkAsync("certification=Silver", token)).Link!;
        // The renewal starts: the certified record is kept aside as ..._R_7, the unit's own row starts again.
        var kept = Me + "_R_7";
        Silver(9, "PENDING", kept);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenAsync(before)).StatusCode);
        Assert.Equal("0", (await LinkAsync("certification=Silver", token)).Status);
        // Certified again: the unit's own (new) record, not the one kept aside.
        Silver(16, "ACTIVE", kept);
        var page = await (await OpenAsync((await LinkAsync("certification=Silver", token)).Link!)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Me, page.GetProperty("recordId").GetString());
    }

    [Fact]
    public async Task An_expired_sign_in_gets_no_link()
    {
        var r = await AskAsync("certification=Bronze", await TokenAsync(Me, DateTimeOffset.UtcNow.AddMinutes(-5)));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.True(r.Headers.Contains(MsmeAppToken.ReasonHeader));   // the app renews its sign-in on this header
        Assert.DoesNotContain("report/link", await r.Content.ReadAsStringAsync());
    }
}
