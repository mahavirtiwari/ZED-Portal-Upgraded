using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Maintenance;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Staff;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.Quality;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-18 (Admin settings review, the user: "Fix it"): the agency's allotment mail of a round-robin allotment (0251) with the
/// level's window, main's reasons on Surveillance, a dashboard untick ending the sessions, the incentives dashboard for incentive
/// agencies only, Monitoring timing the cases not accepted yet and those at 6, and an NC in the site part counted as the site's.
/// </summary>
public sealed class SettingsReviewFixesTests : IDisposable
{
    private readonly TestHost _host = new();
    private int _stillAllotted = 1;

    public SettingsReviewFixesTests()
    {
        _host.Sql.Queries[AllotmentMails.ClaimSql] = _ =>
            [new { Id = 7, ZedId = "ZEDMSME000001", Certification = "Silver", AgencyId = "AGENCY1" }];
        _host.Sql.Queries[AllotmentMails.StillAllottedSql] = _ => [new { N = _stillAllotted }];
        _host.Sql.Queries[AgencyAcceptance.LevelWindowSql] = _ => [new { Days = (int?)5 }];
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@x.test", EnterpriseName = "Acme", AgencyEmailId = "agency@x.test", AgencyName = "Agency One", AgencyUserId = "AGENCY1",
            PUnitName = "Acme Unit 1",
        }]);
    }

    public void Dispose() => _host.Dispose();

    private async Task<int> RunMailsAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AllotmentMails>().RunAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_round_robin_allotment_mails_the_agency_with_the_levels_window()
    {
        Assert.Equal(1, await RunMailsAsync());
        var mail = Assert.Single(_host.Email.Sent, m => m.To == "agency@x.test");
        Assert.Contains("within 5 days", mail.HtmlBody);
        Assert.DoesNotContain("48 hrs", mail.HtmlBody);
        Assert.DoesNotContain("loginzed", mail.HtmlBody);
    }

    [Fact]
    public async Task No_mail_when_the_unit_went_to_another_agency_meanwhile()
    {
        _stillAllotted = 0;
        Assert.Equal(0, await RunMailsAsync());
        Assert.DoesNotContain(_host.Email.Sent, m => m.To == "agency@x.test");
    }

    [Theory]
    [InlineData(1, "1 day")]
    [InlineData(3, "3 days")]
    public void The_window_reads_in_days(int days, string text) => Assert.Equal(text, AgencyAcceptance.DaysText(days));

    private sealed class Own(string? value) : IPortalSettings
    {
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(value);
        public Task SetAsync(string key, string? v, string userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Main(string? value) : IMainSettings
    {
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(value);
    }

    [Fact]
    public async Task Surveillance_uses_mains_reasons_until_it_saves_its_own()
    {
        const string main = """[{"id":"conflict","text":"Conflict","action":"Auto","active":true}]""";
        const string own = """[{"id":"own","text":"Own","action":"Auto","active":true}]""";
        Assert.Equal(main, await RejectionReasons.SavedAsync(new Own(null), default, PortalSystem.Surveillance, new Main(main)));
        Assert.Equal(own, await RejectionReasons.SavedAsync(new Own(own), default, PortalSystem.Surveillance, new Main(main)));
        // Consultancy keeps its own (a Consultant Organisation's) list.
        Assert.Null(await RejectionReasons.SavedAsync(new Own(null), default, PortalSystem.Consultancy, new Main(main)));
        Assert.Equal(main, await ObservationReasons.SavedAsync(new Own(null), false, default, new Main(main)));
        Assert.Null(await ObservationReasons.SavedAsync(new Own(null), true, default, new Main(main)));
    }

    [Fact]
    public void An_untick_ends_the_sessions_of_that_type_and_a_new_tick_does_not()
    {
        var before = DashboardTypeAccess.Ticks.Parse("MasterAdmin:tat,MasterAdmin:mis=view,Ministry:tat");
        var after = DashboardTypeAccess.Ticks.Parse("MasterAdmin:mis=view,Ministry:tat,Dfo:tat");
        Assert.Equal([(int)UserRole.MasterAdmin], DashboardTypeAccess.RolesLosing(PortalSystem.Main, before, after));
        Assert.Empty(DashboardTypeAccess.RolesLosing(PortalSystem.Main, after, DashboardTypeAccess.Ticks.Parse("MasterAdmin:mis=view,Ministry:tat,Dfo:tat,MasterAdmin:tat")));
        // An option taken away (MIS edit → view) counts as a loss.
        Assert.Equal([(int)UserRole.MasterAdmin], DashboardTypeAccess.RolesLosing(PortalSystem.Main,
            DashboardTypeAccess.Ticks.Parse("MasterAdmin:mis=edit"), DashboardTypeAccess.Ticks.Parse("MasterAdmin:mis=view")));
    }

    [Fact]
    public void The_incentives_dashboard_lets_in_incentive_agencies_only()
    {
        ZedUser Agency(params string[] subRoles) => new("AGENCY1", "Agency", (int)UserRole.Agency, null, null, null, null, SubRoles: subRoles);
        Assert.False(IncentivesDashboardController.CanView(Agency()));
        Assert.True(IncentivesDashboardController.CanView(Agency(Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.DesktopSubRole)));
        Assert.False(IncentivesDashboardController.CanView(new ZedUser("X", "X", (int)UserRole.DesktopAssessor, null, null, null, null)));
    }

    [Fact]
    public void Monitoring_times_the_cases_not_accepted_and_those_waiting_for_the_site_allotment()
    {
        var waiting = new MonitoringInsights.Fact { Id = 1, CertificationStatus = 2, DesktopAccepted = false, Certification = "Silver" };
        var site = new MonitoringInsights.Fact { Id = 2, CertificationStatus = 6, DesktopAccepted = true, Certification = "Silver" };
        var accepted = new MonitoringInsights.Fact { Id = 3, CertificationStatus = 2, DesktopAccepted = true, Certification = "Silver" };
        Assert.True(MonitoringInsights.Waiting(PortalSystem.Main, waiting));
        Assert.True(MonitoringInsights.Waiting(PortalSystem.Main, site));
        Assert.False(MonitoringInsights.Waiting(PortalSystem.Main, accepted));
        Assert.Equal(2, MonitoringInsights.StageOf(PortalSystem.Main, site));
        Assert.Equal(MonitoringInsights.Site, MonitoringInsights.TrackOf(PortalSystem.Main, 6, 0));
        Assert.True(MonitoringInsights.Waiting(PortalSystem.Surveillance, new MonitoringInsights.Fact { CertificationStatus = 1 }));
        Assert.Equal(2, MonitoringInsights.StageOf(PortalSystem.Surveillance, new MonitoringInsights.Fact { CertificationStatus = 1 }));
        Assert.Contains("OR C.CertificationStatus = 6) AND NOT (C.CertificationStatus = 6 AND ISNULL(C.DaCertificateNo, '') <> '')", MonitoringInsights.FactsSql(PortalSystem.Main));
        Assert.DoesNotContain("DaCertificateNo", MonitoringInsights.FactsSql(PortalSystem.Consultancy));
    }

    [Fact]
    public void An_nc_in_the_site_part_counts_as_the_sites_without_a_schedule_line()
    {
        var nc = new DateTime(2026, 12, 10);
        var sources = new Dictionary<string, DateTime?> { ["Nc1Raised"] = nc };
        var site = TatEvaluator.BuildCase(PortalSystem.Main, "Silver", 14, nc, sources);
        Assert.True(site.Reached.ContainsKey("14"));
        Assert.False(site.Reached.ContainsKey("4"));
        var desk = TatEvaluator.BuildCase(PortalSystem.Main, "Bronze", 4, nc, sources);
        Assert.True(desk.Reached.ContainsKey("4"));
    }
}
