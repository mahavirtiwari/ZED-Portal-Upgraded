using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Main.Api.Tests;

namespace Zed.Consultancy.Api.Tests;

/// <summary>The Consultancy host runs the shared platform and serves only the portal features marked for it.</summary>
public sealed class HostTests : IDisposable
{
    private readonly TestHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task The_shared_platform_endpoints_answer()
    {
        var client = _host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task The_public_levels_and_states_are_served_here_from_mains_tables()
    {
        // 2026-11-21 (UI audit): every Consultancy page asked for them and got 404.
        var client = _host.CreateClient();
        var levels = await client.GetAsync("/api/public/levels");
        Assert.Equal(HttpStatusCode.OK, levels.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/public/levels/all")).StatusCode);
        var states = await client.GetAsync("/api/public/states");
        Assert.Equal(HttpStatusCode.OK, states.StatusCode);
        Assert.Contains("ANDHRA PRADESH", await states.Content.ReadAsStringAsync());
        // The levels live in main's database: this host reads main's table by name.
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains("ZEDCS_V2_LIVE.dbo.SectionTypes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_pages_links_are_the_ones_the_admin_set_on_main()
    {
        // 2026-12-13 (Admin audit follow-up; the user: "Use main's links"): this portal read its own V4Settings, which no screen sets.
        var main = new MainLinks();
        main.Values["Portal.MinistryUrl"] = "https://msme.gov.in/ministry";
        main.Values["Portal.ContactEnabled"] = "0";
        var client = _host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<Zed.Core.Maintenance.IMainSettings>();
            s.AddSingleton<Zed.Core.Maintenance.IMainSettings>(main);
        })).CreateClient();
        var config = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/config");
        var links = config.GetProperty("links");
        Assert.Equal("https://msme.gov.in/ministry", links.GetProperty("ministry").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, links.GetProperty("contact").ValueKind);
    }

    private sealed class MainLinks : Zed.Core.Maintenance.IMainSettings
    {
        public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Values.GetValueOrDefault(key));
    }

    [Fact]
    public async Task Main_only_features_are_not_served_here()
    {
        var client = _host.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/handholding")).StatusCode);
    }
}
