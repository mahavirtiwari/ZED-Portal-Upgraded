using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Surveillance.Api.Tests;

/// <summary>
/// 2026-12-06 (the product owner, after the Surveillance audit): as the Consultancy Master Admin's, the TAT and MIS dashboards the Admin
/// gives the Surveillance Master Admin (migration 0147), ZED ID History and Failed Transactions in its menu, and a surveillance agency's
/// "My cases against TAT".
/// </summary>
public sealed class SurveillanceMasterAdminTests : IDisposable
{
    private readonly TestHost _host = new();

    public SurveillanceMasterAdminTests()
    {
        // The MIS tables are in the main database: on this host the read-only connection to it (the same fake here).
        _host.ExtraServices = s => s.AddKeyedSingleton<ISqlExecutor>(ZedDatabases.Main, _host.Sql);
        SurveillanceLogin.Setup(_host);
    }

    public void Dispose() => _host.Dispose();

    private void GiveDashboards(string? access)
    {
        _host.Sql.Queries[TatDashboardAccess.AccessSql] = a => FakeSql.Arg(a, "UserId") == "MASTER1" && access is not null
            ? [new { DashboardAccess = access, DashboardStates = (string?)null }]
            : [];
        // 2026-12-12 (approved Dashboards panel): the Master Admin type's dashboards, started from its logins' ticks.
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.DashboardTypeAccess.StartSql] = _ =>
            access is null ? [] : [new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = access }];
    }

    [Fact]
    public async Task The_master_admin_the_admin_gave_the_dashboards_opens_its_surveillance_tat_and_the_mis_dashboard()
    {
        var master = await SurveillanceLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/tat-dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/mis-dashboard")).StatusCode);

        GiveDashboards("main:tat-dashboard,main:mis-dashboard,main:mis-edit");
        master = await SurveillanceLogin.SignInAsync(_host, "MASTER1");
        var me = await master.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var subRoles = me.GetProperty("subRoles").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("TatDashboard", subRoles);
        Assert.Contains("MisDashboard", subRoles);
        // The MIS targets stay with main (no editing here, whatever was stored).
        Assert.DoesNotContain("MisEdit", subRoles);

        var tat = await master.GetFromJsonAsync<JsonElement>("/api/staff/tat-dashboard");
        Assert.Equal(["Surveillance"], tat.GetProperty("options").GetProperty("modules").EnumerateArray().Select(e => e.GetString()));
        Assert.All(tat.GetProperty("summary").GetProperty("modules").EnumerateArray(), m => Assert.Equal("Surveillance", m.GetProperty("module").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/tat-dashboard?module=Assessment")).StatusCode);
        // Its own database's surveillance cases, not main's.
        Assert.Contains(_host.Sql.Calls, c => c.Name == TatDashboardData.CasesSql(PortalSystem.Surveillance));

        var mis = await master.GetFromJsonAsync<JsonElement>("/api/staff/mis-dashboard");
        Assert.False(mis.GetProperty("canEdit").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/mis-dashboard/meetings")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await master.GetAsync("/api/staff/mis-targets")).StatusCode);

        // Its Operation Admins get the screens it ticks for them.
        var subUsers = await master.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        var keys = subUsers.GetProperty("permissions").EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToList();
        Assert.Contains("history", keys);
        Assert.Contains("failed-transactions", keys);
        Assert.Contains("tat-dashboard", keys);
        Assert.Contains("mis-dashboard", keys);
        Assert.DoesNotContain("mis-targets", keys);
    }

    [Fact]
    public async Task The_admin_gives_the_surveillance_master_admin_the_tat_and_mis_dashboards_but_not_the_targets()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        var body = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts");
        var master = body.GetProperty("types")[0];
        Assert.Equal("Master Admin", master.GetProperty("label").GetString());
        Assert.True(master.GetProperty("hasTatDashboard").GetBoolean());
        Assert.True(master.GetProperty("hasDashboardStates").GetBoolean());
        Assert.True(master.GetProperty("noMisEdit").GetBoolean());

        _host.Sql.Procs["SP_ADD_USER"] = _ => FakeSql.Sets([new { Result = 1 }]);
        var r = await admin.PostAsJsonAsync("/api/staff/accounts", new
        {
            userId = "MASTERS9", roleId = 7, userName = "Master Nine", email = "m9@zed.test", mobileNo = "9876543210",
            sectorActivity = "Both", levels = new[] { "Gold" }, states = new[] { "9" },
            tatDashboard = true, misDashboard = true, misEdit = true, dashboardStates = new[] { "9" },
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var save = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET DashboardAccess"));
        Assert.Equal("main:tat-dashboard,main:mis-dashboard", FakeSql.Arg(save.Args, "DashboardAccess"));
        Assert.Equal("9", FakeSql.Arg(save.Args, "DashboardStates"));
    }

    [Fact]
    public async Task The_master_admin_opens_zed_id_history_and_failed_transactions()
    {
        var master = await SurveillanceLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/history/ZEDMSME000001")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/dashboard/failed-transactions")).StatusCode);
    }

    [Fact]
    public async Task A_surveillance_agency_sees_its_own_cases_against_the_tat()
    {
        var q = _host.Sql.Queries;
        q[TatStore.StatusDaysSql] = _ => [new { Certification = "Gold", StatusCode = "3", Days = 7 }, new { Certification = "Silver", StatusCode = "8", Days = 7 }];
        q[TatStore.RelationsSql] = _ => Array.Empty<object>();
        q[TatDashboardData.CasesSql(PortalSystem.Surveillance)] = _ =>
        [
            // Desktop surveillance in progress for 9 days (7 allowed): past TAT, with the desktop assessor.
            new { Id = 1L, ZedId = "ZEDS22", Certification = "Gold", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-9),
                  CreatedDate = DateTime.Now.AddDays(-20), CertificationBodyUserId = "AGENCY1", AgencyName = "Acme Assessors", DesktopAssessorId = "ASSESSOR1",
                  DesktopAssessorName = "Harsha", StateCode = "24", StateName = "GUJARAT", UnitName = "Dipak Textile", ApplicationReceived = DateTime.Now.AddDays(-20) },
            // Site surveillance scheduled a day ago.
            new { Id = 2L, ZedId = "ZEDS5", Certification = "Silver", CertificationStatus = 8, CertificationStatusDate = DateTime.Now.AddDays(-1),
                  CreatedDate = DateTime.Now.AddDays(-30), CertificationBodyUserId = "AGENCY1", AgencyName = "Acme Assessors", SiteAssessorId = "ASSESSOR1",
                  StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-30) },
            // Another agency's case: never shown.
            new { Id = 3L, ZedId = "ZEDS9", Certification = "Gold", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-30),
                  CreatedDate = DateTime.Now.AddDays(-40), CertificationBodyUserId = "AGENCY2", StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-40) },
        ];
        var agency = await SurveillanceLogin.SignInAsync(_host, "AGENCY1");
        var json = await agency.GetFromJsonAsync<JsonElement>("/api/staff/agency-tat");
        Assert.Equal(2, json.GetProperty("counts").GetProperty("open").GetInt32());
        Assert.Equal(1, json.GetProperty("counts").GetProperty("late").GetInt32());
        var rows = json.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ZEDS22", "ZEDS5"], rows.Select(r => r.GetProperty("zedId").GetString()));

        // Its sub-users can be given the screen; an assessor cannot open it.
        Assert.Contains(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions.For(2, [Zed.Core.Security.SubRoles.SiteVerification], PortalSystem.Surveillance),
            p => p.Key == "agency-tat");
        var assessor = await SurveillanceLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal(HttpStatusCode.Forbidden, (await assessor.GetAsync("/api/staff/agency-tat")).StatusCode);
    }

    // 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): the Financial dashboard's surveillance tab.
    [Fact]
    public async Task The_master_admin_the_admin_gave_the_financial_dashboard_sees_only_the_surveillance_tab()
    {
        var thisFy = new DateTime(Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings.FyOf(DateTime.Today), 4, 1);
        _host.Sql.Queries[Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.FeesSql(Zed.Core.Http.PortalSystem.Surveillance)] = _ =>
        [
            new { Id = 1L, ZedId = "ZEDT1", Level = "Bronze", PaidOn = thisFy.AddDays(5), Fee = 30000m, UnitPaid = 5000m, StateShare = 10000m, Milestone = (int?)1,
                  StateCode = "9", UnitName = "Unit One" },
        ];
        const string url = "/api/staff/financial-dashboard";
        var master = await SurveillanceLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url)).StatusCode);

        GiveDashboards("main:financial");
        OwnAgencies.Are(_host, "MASTER1", ["ZEDAA0001"], "ZEDT1|Bronze");
        master = await SurveillanceLogin.SignInAsync(_host, "MASTER1");
        var json = await master.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(["surveillance"], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("surveillance", json.GetProperty("tab").GetString());
        Assert.Equal(15000m, json.GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal());
        Assert.Equal(["fee-surveillance"], json.GetProperty("summary").GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("key").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "?tab=certification")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "?tab=incentives")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync(url + "/cases?kind=total")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "/settings")).StatusCode);
        // Only its own tab is read: no certification fee, no incentive claim.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.FeesSql(Zed.Core.Http.PortalSystem.Main));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.ClaimsSql);
        var me = (await master.GetFromJsonAsync<JsonElement>("/api/auth/me")).ToString();
        Assert.Contains(Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardAccess.SubRole, me);
    }
}
