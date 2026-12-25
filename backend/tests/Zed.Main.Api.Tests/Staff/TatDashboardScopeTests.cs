using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using O = Zed.Portal.Features.Staff.TatDashboard.TatDashboardOwners;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-25 (the user: "respective users can see their respective analytics ... Assessor can see the TAT for his activities only ...
/// Master admin, assessment agency can view only their Users dashboard only. There will be one button tick to see the all" and "Keep
/// option to disable or enable any status that will not be the part of the TAT dashboard"): what each login gets.
/// </summary>
public sealed class TatDashboardScopeTests : IDisposable
{
    private const string Url = "/api/staff/tat-dashboard";
    private readonly TestHost _host = new();
    private string? _ticks = "AssessmentAgency:tat=team,Assessor:tat,MasterAdmin:tat";
    private string? _off;

    public TatDashboardScopeTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => _ticks is null ? [] : [new { SettingKey = DashboardTypeAccess.Setting, SettingValue = _ticks }];
        q[TatHiddenStatuses.Sql] = a => FakeSql.Arg(a, "Key") == TatHiddenStatuses.Setting && _off is not null ? [_off] : [];
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == TatHiddenStatuses.Setting) _off = FakeSql.Arg(a, "SettingValue");
            return 1;
        };
        _host.Sql.Executes["DELETE FROM dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == TatHiddenStatuses.Setting) _off = null;
            return 1;
        };
        q[DashboardTypeAccess.StartSql] = _ => [];
        q[IncentivesAdmins.ScreenAccessSql] = _ => [new IncentivesAdmins.ScreenRow(null)];
        q[DashboardReach.MainAgenciesSql] = _ =>
        [
            new { UserId = "AGENCY1", CreatedBy = "MASTER1", IsActive = true, Incentive = false },
            new { UserId = "AGENCY2", CreatedBy = "MASTER2", IsActive = true, Incentive = false },
            new { UserId = "INCAGY", CreatedBy = "INCADM", IsActive = true, Incentive = true },
        ];
        q[TatStore.StatusDaysSql] = _ => [new { Certification = "Silver", StatusCode = "2", Days = 2 }, new { Certification = "Silver", StatusCode = "3", Days = 5 },
            new { Certification = "Silver", StatusCode = "9", Days = 10 }];
        q[TatStore.RelationsSql] = _ => [new { Id = 1, Name = "Registration to certification", Certification = (string?)null, FromStatus = "registered", ToStatus = "16", Days = 90, IsActive = true, SortOrder = 1 }];
        q[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            // ASSESSOR1 at the desk, late.
            new { Id = 1L, ZedId = "ZEDM1", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-12), CreatedDate = DateTime.Now.AddDays(-40),
                  CertificationBodyUserId = "AGENCY1", AgencyName = "Agency One", DesktopAssessorId = "ASSESSOR1", StateCode = "9", UnitName = "Acme",
                  ApplicationReceived = DateTime.Now.AddDays(-40), BasicInfoStatus = DateTime.Now.AddDays(-35), AgencyAlloted = DateTime.Now.AddDays(-20), DocVerifiAllot = DateTime.Now.AddDays(-12) },
            // At the site with ASR2; ASSESSOR1 is its co-assessor.
            new { Id = 2L, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 9, CertificationStatusDate = DateTime.Now.AddDays(-3), CreatedDate = DateTime.Now.AddDays(-60),
                  CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASR3", SiteAssessorId = "ASR2", CoAssessorId = "ASSESSOR1", StateCode = "27",
                  ApplicationReceived = DateTime.Now.AddDays(-60), BasicInfoStatus = DateTime.Now.AddDays(-58), AgencyAlloted = DateTime.Now.AddDays(-50) },
            // With the agency itself, nobody of its people yet.
            new { Id = 3L, ZedId = "ZEDM3", Certification = "Silver", CertificationStatus = 2, CertificationStatusDate = DateTime.Now.AddDays(-4), CreatedDate = DateTime.Now.AddDays(-30),
                  CertificationBodyUserId = "AGENCY1", StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-30), BasicInfoStatus = DateTime.Now.AddDays(-9), AgencyAlloted = DateTime.Now.AddDays(-4) },
            // Another agency's.
            new { Id = 4L, ZedId = "ZEDM4", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-2), CreatedDate = DateTime.Now.AddDays(-20),
                  CertificationBodyUserId = "AGENCY2", AgencyName = "Agency Two", DesktopAssessorId = "ASR9", StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-20), BasicInfoStatus = DateTime.Now.AddDays(-19) },
        ];
    }

    public void Dispose() => _host.Dispose();

    private async Task<JsonElement> GetAsync(HttpClient client, string url) => JsonDocument.Parse(await client.GetStringAsync(url)).RootElement;

    private async Task<string[]> OpenAsync(HttpClient client, string more = "") =>
        (await GetAsync(client, Url + "/cases?kind=open&module=Assessment" + more)).GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("zedId").GetString()!).Order().ToArray();

    private static string[] Stages(JsonElement json) =>
        json.GetProperty("summary").GetProperty("journey").EnumerateArray().Select(s => s.GetProperty("status").GetString()!).Distinct().ToArray();

    [Fact]
    public async Task An_assessor_gets_its_own_steps_as_co_assessor_too_and_nothing_of_the_agency()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var json = await GetAsync(client, Url);
        Assert.Equal("person", json.GetProperty("view").GetString());
        Assert.Equal(["ZEDM1", "ZEDM2"], await OpenAsync(client));
        // No agency, no colleague, no other holder anywhere in the answer.
        var text = json.ToString();
        Assert.DoesNotContain("AGENCY1", text);
        Assert.DoesNotContain("Agency One", text);
        Assert.DoesNotContain("ASR2", text);
        Assert.All(json.GetProperty("summary").GetProperty("owners").EnumerateArray().Where(o => o.GetProperty("cases").GetInt32() > 0),
            o => Assert.Equal(O.Assessor, o.GetProperty("type").GetString()));
        Assert.DoesNotContain("5", Stages(json));   // the agency's quality check is not its step
        // "Show all" changes nothing for a person, asked or not.
        Assert.Equal(["ZEDM1", "ZEDM2"], await OpenAsync(client, "&all=true"));
        Assert.False((await GetAsync(client, Url + "?all=true")).GetProperty("showingAll").GetBoolean());
        var reach = await GetAsync(client, "/api/staff/dashboard-reach");
        Assert.Equal(("none", false), (reach.GetProperty("kind").GetString(), reach.GetProperty("canShowAll").GetBoolean()));
    }

    [Fact]
    public async Task An_agency_gets_its_own_and_its_peoples_steps_never_another_agencys()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal("agency", (await GetAsync(client, Url)).GetProperty("view").GetString());
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3"], await OpenAsync(client));
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3"], await OpenAsync(client, "&all=true"));
        Assert.DoesNotContain("Agency Two", (await GetAsync(client, Url + "?all=true")).ToString());
        // Who has the open cases: ASSESSOR1 at the desk, ASR2 at the site, the agency itself; the list behind each agrees.
        var holders = (await GetAsync(client, Url)).GetProperty("summary").GetProperty("holders").EnumerateArray()
            .Select(h => (h.GetProperty("holder").GetString(), h.GetProperty("cases").GetInt32())).ToArray();
        Assert.Equal([("agency", 1), ("desktop", 1), ("site", 1)], holders);
        Assert.Equal(["ZEDM2"], await OpenAsync(client, "&holder=site"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?holder=nobody")).StatusCode);
        var reach = await GetAsync(client, "/api/staff/dashboard-reach");
        Assert.Equal(("steps", false), (reach.GetProperty("kind").GetString(), reach.GetProperty("canShowAll").GetBoolean()));
    }

    [Fact]
    public async Task A_master_admin_gets_its_own_agencies_and_all_only_when_the_admin_allows_it()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal("admin", (await GetAsync(client, Url)).GetProperty("view").GetString());
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3"], await OpenAsync(client));
        // Asked for without the Admin's tick: the same.
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3"], await OpenAsync(client, "&all=true"));
        var reach = await GetAsync(client, "/api/staff/dashboard-reach");
        Assert.Equal(("agencies", false, 1, 1), (reach.GetProperty("kind").GetString(), reach.GetProperty("canShowAll").GetBoolean(),
            reach.GetProperty("ownAgencies").GetInt32(), reach.GetProperty("notLinked").GetInt32()));

        _ticks += ",MasterAdmin:all";
        await ForgetSettingsAsync();
        Assert.True((await GetAsync(client, "/api/staff/dashboard-reach")).GetProperty("canShowAll").GetBoolean());
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3"], await OpenAsync(client));
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3", "ZEDM4"], await OpenAsync(client, "&all=true"));
        var all = await GetAsync(client, Url + "?all=true");
        Assert.True(all.GetProperty("showingAll").GetBoolean());
        // The agency another login created is marked.
        Assert.Equal([("AGENCY1", false), ("AGENCY2", true)], all.GetProperty("insights").GetProperty("organisations").EnumerateArray()
            .Select(o => (o.GetProperty("id").GetString(), o.GetProperty("other").GetBoolean())).Order().ToArray());
    }

    /// <summary>2026-12-25: the home dashboard's own work: the same cases as the TAT dashboard, the times only with its tick.</summary>
    [Fact]
    public async Task The_home_dashboards_work_is_the_logins_own()
    {
        const string work = "/api/staff/dashboard/my-work";
        var assessor = await GetAsync(await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1"), work);
        Assert.Equal(("person", true, 2, 1), (assessor.GetProperty("kind").GetString(), assessor.GetProperty("times").GetBoolean(),
            assessor.GetProperty("open").GetInt32(), assessor.GetProperty("late").GetInt32()));
        Assert.Equal(["ZEDM1", "ZEDM2"], assessor.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("zedId").GetString()));   // the late one first
        Assert.All(assessor.GetProperty("cases").EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("holderName").ValueKind));
        Assert.DoesNotContain("AGENCY1", assessor.ToString());

        var agency = await GetAsync(await UsersMastersLogin.SignInAsync(_host, "AGENCY1"), work);
        Assert.Equal(("agency", 3), (agency.GetProperty("kind").GetString(), agency.GetProperty("open").GetInt32()));
        Assert.DoesNotContain("ZEDM4", agency.ToString());
        Assert.Equal(6, agency.GetProperty("months").GetArrayLength());

        // A status left out of the TAT dashboard is still work, without a time.
        _off = "3";
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsJsonAsync("/api/staff/settings/tat/dashboard-statuses", new { status = "3", shown = false })).EnsureSuccessStatusCode();
        assessor = await GetAsync(await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1"), work);
        Assert.Equal((2, 0), (assessor.GetProperty("open").GetInt32(), assessor.GetProperty("late").GetInt32()));

        // Without the TAT dashboard: the work, no times.
        _ticks = "AssessmentAgency:tat=team,MasterAdmin:tat";
        await ForgetSettingsAsync();
        assessor = await GetAsync(await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1"), work);
        Assert.False(assessor.GetProperty("times").GetBoolean());
        Assert.Equal(2, assessor.GetProperty("open").GetInt32());
        Assert.Equal(JsonValueKind.Null, assessor.GetProperty("late").ValueKind);
        Assert.All(assessor.GetProperty("cases").EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("left").ValueKind));

        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1")).GetAsync(work)).StatusCode);
    }

    [Fact]
    public async Task A_status_the_admin_switched_off_is_on_no_dashboard_and_comes_back()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3", "ZEDM4"], await OpenAsync(admin));
        Assert.Contains("3", Stages(await GetAsync(admin, Url + "?module=Assessment")));

        const string settings = "/api/staff/settings/tat/dashboard-statuses";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(settings, new { status = "16", shown = false })).StatusCode);   // final
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(settings, new { status = "3" })).StatusCode);
        var saved = await admin.PutAsJsonAsync(settings, new { status = "3", shown = false });
        Assert.Equal(["3"], (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("offDashboard").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(["ZEDM2", "ZEDM3"], await OpenAsync(admin));
        Assert.DoesNotContain("3", Stages(await GetAsync(admin, Url + "?module=Assessment")));
        // The same for the logins below.
        Assert.Equal(["ZEDM2"], await OpenAsync(await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1")));
        Assert.Equal(["ZEDM2", "ZEDM3"], await OpenAsync(await UsersMastersLogin.SignInAsync(_host, "AGENCY1")));

        (await admin.PutAsJsonAsync(settings, new { status = "3", shown = true })).EnsureSuccessStatusCode();
        Assert.Equal(["ZEDM1", "ZEDM2", "ZEDM3", "ZEDM4"], await OpenAsync(admin));
        // Only the Admin.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1")).PutAsJsonAsync(settings, new { status = "3", shown = false })).StatusCode);
    }

    /// <summary>An incentive application verified by two agencies: each sees its own part (the onsite one got no TAT at all before).</summary>
    [Fact]
    public void The_two_agencies_of_an_incentive_application_get_their_own_part()
    {
        var now = new DateTime(2026, 12, 25, 12, 0, 0);
        TatDashboardStep Step(string status, double days, bool done) => new(TatDashboardStep.StatusKind, status, status, 1, days, 3, done, done ? now.AddDays(-5) : null, null, null);
        var c = new TatDashboardCase("Incentives", 1, "ZEDI1", "Unit", "9", null, "PLANT", "Plant", "OnsiteVisit", "Onsite visit", 60, O.Officer, "OFF2", "Officer Two",
            now.AddDays(-20), true, 5, 3, 3, 2)
        {
            AgencyId = "DESK", AgencyName = "Desk agency", OnsiteAgencyId = "SITE", OnsiteAgencyName = "Site agency",
            Steps = [Step("Verifying", 4, true), Step("OnsiteVisit", 5, false)],
            People = new TatCasePeople("OFF1", "Officer One", "OFF2", "Officer Two", 0, null),
        };
        var set = new TatDashboardSet(now, [c], []);
        var site = Assert.Single(TatDashboardView.ForAgency(set, "SITE", heldOnly: false, all: false).Cases);
        Assert.True(site.Open);
        Assert.Equal(["OnsiteVisit"], site.Steps!.Select(s => s.Key));
        Assert.Null(site.People!.DesktopAssessorId);
        var desk = Assert.Single(TatDashboardView.ForAgency(set, "DESK", heldOnly: false, all: false).Cases);
        Assert.False(desk.Open);
        Assert.Equal(["Verifying"], desk.Steps!.Select(s => s.Key));
        Assert.Empty(TatDashboardView.ForAgency(set, "OTHER", heldOnly: false, all: true).Cases);
    }

    /// <summary>Empties the settings' 30-second cache.</summary>
    private Task ForgetSettingsAsync() =>
        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Zed.Core.Data.IPortalSettings>(_host.Services)
            .SetAsync("Test.Unused", null, "TEST");

    [Theory]
    [InlineData(18.0, 5.0)]     // 7 days with the agency against 2: 5 late (not the 18 since the unit's payment)
    [InlineData(null, null)]    // a case that had ended once and was opened again has no lateness: none for its holder either
    public void The_holders_own_time_is_judged_only_when_the_case_is(double? given, double? late)
    {
        var now = new DateTime(2026, 12, 25);
        var c = new TatDashboardCase("Assessment", 1, "ZEDM1", "Unit", "9", null, "Bronze", "Bronze", "1", "Payment done", 10, TatDashboardOwners.Agency, "AGENCY1", "Agency One",
            now.AddDays(-30), true, 20, 2, given is null ? null : 2, given) { AllottedOn = now.AddDays(-7) };
        var held = TatDashboardView.HeldSince(c, now);
        Assert.Equal((7.0, late), (held.Days, held.LateDays));
    }
}
