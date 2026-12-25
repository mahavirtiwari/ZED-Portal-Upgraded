using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-06 (Consultancy Master Admin audit, compared with the main Master Admin): its operation admins limited to some consultant
/// organisations, the TAT and MIS dashboards the Admin gives it (migration 0145) and ZED ID History.
/// </summary>
public sealed class ConsultancyMasterAdminTests : IDisposable
{
    private readonly TestHost _host = new();

    public ConsultancyMasterAdminTests()
    {
        // The MIS tables are in the main database: on this host the read-only connection to it (the same fake here).
        _host.ExtraServices = s => s.AddKeyedSingleton<ISqlExecutor>(ZedDatabases.Main, _host.Sql);
        ConsultancyLogin.Setup(_host);
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = a => FakeSql.Arg(a, "UserId") == "MASTER1"
            ? FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "m@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);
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

    private async Task<HttpClient> OperationAdminAsync(string permissions, string? agencies)
    {
        var subRow = new
        {
            UserId = "MASTER1S01", OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ops", Email = "ops@zed.test", MobileNo = (string?)null,
            Permissions = permissions, IsActive = true, PasswordHash = Zed.Core.Security.PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = agencies,
        };
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            a => string.Equals(FakeSql.Arg(a, "UserId"), "MASTER1S01", StringComparison.OrdinalIgnoreCase) ? [subRow] : [];
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "MASTER1S01", password = "Sub#Pass123" })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task An_operation_admin_limited_to_some_organisations_counts_only_theirs_on_the_dashboard()
    {
        // Migration 0144: the dashboard counted every organisation's handholding while the lists showed only the chosen ones.
        _host.Sql.Procs["SP_V4_DASHBOARD_ANALYTICS"] = _ => FakeSql.Sets([new { Registered = 3 }], [], [], [], [], [], [], [], [], [], []);
        var ops = await OperationAdminAsync("monitoring", "ZEDCO0207,ZEDCO0209");
        Assert.Equal(HttpStatusCode.OK, (await ops.GetAsync("/api/staff/dashboard/analytics")).StatusCode);
        var args = _host.Sql.Calls.Last(c => c.Name == "SP_V4_DASHBOARD_ANALYTICS").Args;
        Assert.Equal("ZEDCO0207,ZEDCO0209", FakeSql.Arg(args, "ScopeAgencies"));

        // The Master Admin itself: the organisations it created (2026-12-25) and the cases none has yet (the closing comma).
        OwnAgencies.Are(_host, "MASTER1", ["ZEDCO0300"]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/dashboard/analytics?fresh=true")).StatusCode);
        Assert.Equal("ZEDCO0300,", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == "SP_V4_DASHBOARD_ANALYTICS").Args, "ScopeAgencies"));
        // The Admin: no limit (the procedure's older parameters only).
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/staff/dashboard/analytics?fresh=true")).StatusCode);
        Assert.False(ConsultancyLogin.Has(_host.Sql.Calls.Last(c => c.Name == "SP_V4_DASHBOARD_ANALYTICS").Args, "ScopeAgencies"));
    }

    [Fact]
    public async Task The_master_admin_the_admin_gave_the_dashboards_opens_its_handholding_tat_and_the_mis_dashboard()
    {
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/tat-dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/mis-dashboard")).StatusCode);

        GiveDashboards("main:tat-dashboard,main:mis-dashboard,main:mis-edit");
        master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var me = await master.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var subRoles = me.GetProperty("subRoles").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("TatDashboard", subRoles);
        Assert.Contains("MisDashboard", subRoles);
        // The MIS targets stay with main (no editing here, whatever was stored).
        Assert.DoesNotContain("MisEdit", subRoles);

        var tat = await master.GetFromJsonAsync<JsonElement>("/api/staff/tat-dashboard");
        Assert.Equal(["Handholding"], tat.GetProperty("options").GetProperty("modules").EnumerateArray().Select(e => e.GetString()));
        Assert.All(tat.GetProperty("summary").GetProperty("modules").EnumerateArray(), m => Assert.Equal("Handholding", m.GetProperty("module").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/tat-dashboard?module=Assessment")).StatusCode);

        var mis = await master.GetFromJsonAsync<JsonElement>("/api/staff/mis-dashboard");
        Assert.False(mis.GetProperty("canEdit").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/mis-dashboard/meetings")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await master.GetAsync("/api/staff/mis-targets")).StatusCode);

        // Its Operation Admins get the screens it ticks for them (and ZED ID History, as on main).
        var subUsers = await master.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        var keys = subUsers.GetProperty("permissions").EnumerateArray().Select(e => e.GetProperty("key").GetString()).ToList();
        Assert.Contains("history", keys);
        Assert.Contains("tat-dashboard", keys);
        Assert.Contains("mis-dashboard", keys);
        Assert.DoesNotContain("mis-targets", keys);
    }

    [Fact]
    public async Task The_admin_gives_the_consultancy_master_admin_the_tat_and_mis_dashboards_but_not_the_targets()
    {
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var body = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts");
        var master = body.GetProperty("types")[0];
        Assert.Equal("Master Admin", master.GetProperty("label").GetString());
        Assert.True(master.GetProperty("hasTatDashboard").GetBoolean());
        Assert.True(master.GetProperty("hasDashboardStates").GetBoolean());
        Assert.True(master.GetProperty("noMisEdit").GetBoolean());

        _host.Sql.Procs["SP_ADD_USER"] = _ => FakeSql.Sets([new { Result = 1 }]);
        var r = await admin.PostAsJsonAsync("/api/staff/accounts", new
        {
            userId = "MASTERC9", roleId = 7, userName = "Master Nine", email = "m9@zed.test", mobileNo = "9876543210",
            sectorActivity = "Both", levels = new[] { "Silver" }, states = new[] { "9" },
            tatDashboard = true, misDashboard = true, misEdit = true, dashboardStates = new[] { "9" },
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var save = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET DashboardAccess"));
        Assert.Equal("main:tat-dashboard,main:mis-dashboard", FakeSql.Arg(save.Args, "DashboardAccess"));
        Assert.Equal("9", FakeSql.Arg(save.Args, "DashboardStates"));
    }

    [Fact]
    public async Task A_consultant_organisation_sees_its_own_milestones_against_the_tat()
    {
        // 2026-12-06 (the product owner, after the Consultant Organisation audit): "My cases against TAT", as on main, for its handholding.
        var q = _host.Sql.Queries;
        q[Zed.Portal.Features.Staff.Tat.TatStore.StatusDaysSql] = _ =>
            [new { Certification = "Gold", StatusCode = "13", Days = 7 }, new { Certification = "Silver", StatusCode = "8", Days = 7 }];
        q[Zed.Portal.Features.Staff.Tat.TatStore.RelationsSql] = _ => Array.Empty<object>();
        q[TatDashboardData.CasesSql(Zed.Core.Http.PortalSystem.Consultancy)] = _ =>
        [
            // Milestone 1 with the lead consultant for 9 days (7 allowed): past TAT.
            new { Id = 1L, ZedId = "ZEDM22", Certification = "Gold", CertificationStatus = 13, NcCount = 1, CertificationStatusDate = DateTime.Now.AddDays(-9),
                  CreatedDate = DateTime.Now.AddDays(-20), CertificationBodyUserId = "CO1", AgencyName = "Acme Consultants", SiteAssessorId = "CONS1",
                  SiteAssessorName = "Harsha", StateCode = "24", StateName = "GUJARAT", UnitName = "Dipak Textile", ApplicationReceived = DateTime.Now.AddDays(-20) },
            // Milestone 2 waiting for the organisation's consultants for a day.
            new { Id = 2L, ZedId = "ZEDM5", Certification = "Silver", CertificationStatus = 8, NcCount = 2, CertificationStatusDate = DateTime.Now.AddDays(-1),
                  CreatedDate = DateTime.Now.AddDays(-30), CertificationBodyUserId = "CO1", AgencyName = "Acme Consultants", StateCode = "9",
                  ApplicationReceived = DateTime.Now.AddDays(-30), CoAlloted = DateTime.Now.AddDays(-1) },
            // Another organisation's milestone: never shown.
            new { Id = 3L, ZedId = "ZEDM9", Certification = "Gold", CertificationStatus = 13, NcCount = 1, CertificationStatusDate = DateTime.Now.AddDays(-30),
                  CreatedDate = DateTime.Now.AddDays(-40), CertificationBodyUserId = "CO2", SiteAssessorId = "CONS9", StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-40) },
        ];
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var json = await co.GetFromJsonAsync<JsonElement>("/api/staff/agency-tat");
        Assert.Equal(2, json.GetProperty("counts").GetProperty("open").GetInt32());
        Assert.Equal(1, json.GetProperty("counts").GetProperty("late").GetInt32());
        var rows = json.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ZEDM22", "ZEDM5"], rows.Select(r => r.GetProperty("zedId").GetString()));
        Assert.Equal(("consultant", "Harsha", 1), (rows[0].GetProperty("ownerType").GetString(), rows[0].GetProperty("ownerName").GetString(), rows[0].GetProperty("milestone").GetInt32()));
        Assert.Equal(("co", 2), (rows[1].GetProperty("ownerType").GetString(), rows[1].GetProperty("milestone").GetInt32()));

        // 2026-12-10 (the user: "milestone-wise filters"): one milestone's cases, the counts too.
        var second = await co.GetFromJsonAsync<JsonElement>("/api/staff/agency-tat?milestone=2");
        Assert.Equal((1, 0), (second.GetProperty("counts").GetProperty("open").GetInt32(), second.GetProperty("counts").GetProperty("late").GetInt32()));
        Assert.Equal("ZEDM5", Assert.Single(second.GetProperty("rows").EnumerateArray()).GetProperty("zedId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await co.GetAsync("/api/staff/agency-tat?milestone=4")).StatusCode);

        // Its sub-users can be given the screen; a consultant cannot open it.
        Assert.Contains(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions.For(2, [Zed.Core.Security.SubRoles.SiteVerification], Zed.Core.Http.PortalSystem.Consultancy),
            p => p.Key == "agency-tat");
        var consultant = await ConsultancyLogin.SignInAsync(_host, "CONS1");
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/staff/agency-tat")).StatusCode);
    }

    [Fact]
    public async Task The_master_admin_opens_zed_id_history()
    {
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/history/ZEDMSME000001")).StatusCode);
    }

    // 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): the Financial dashboard's handholding tab.
    [Fact]
    public async Task The_master_admin_the_admin_gave_the_financial_dashboard_sees_only_the_handholding_tab()
    {
        var thisFy = new DateTime(Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings.FyOf(DateTime.Today), 4, 1);
        _host.Sql.Queries[Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.FeesSql(Zed.Core.Http.PortalSystem.Consultancy)] = _ =>
        [
            new { Id = 1L, ZedId = "ZEDT1", Level = "Bronze", PaidOn = thisFy.AddDays(5), Fee = 30000m, UnitPaid = 5000m, StateShare = 10000m, Milestone = (int?)1,
                  StateCode = "9", UnitName = "Unit One" },
        ];
        const string url = "/api/staff/financial-dashboard";
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url)).StatusCode);

        GiveDashboards("main:financial");
        OwnAgencies.Are(_host, "MASTER1", ["CO1"], "ZEDT1|Bronze");
        master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var json = await master.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(["handholding"], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("handholding", json.GetProperty("tab").GetString());
        Assert.Equal(25000m, json.GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal());
        Assert.Equal(["fee-handholding"], json.GetProperty("summary").GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("key").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "?tab=certification")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "?tab=incentives")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync(url + "/cases?kind=total")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(url + "/settings")).StatusCode);
        // Only its own tab is read: no certification fee, no incentive claim.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.FeesSql(Zed.Core.Http.PortalSystem.Main));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardData.ClaimsSql);
        var me = (await master.GetFromJsonAsync<JsonElement>("/api/auth/me")).ToString();
        Assert.Contains(Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardAccess.SubRole, me);

        // The Admin gives it from User Management (the portal switch), as the TAT and MIS dashboards.
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        _host.Sql.Procs["SP_ADD_USER"] = _ => FakeSql.Sets([new { Result = 1 }]);
        var r = await admin.PostAsJsonAsync("/api/staff/accounts", new
        {
            userId = "MASTERC8", roleId = 7, userName = "Master Eight", email = "m8@zed.test", mobileNo = "9876543210",
            sectorActivity = "Both", levels = new[] { "Silver" }, states = new[] { "9" }, financialDashboard = true, dashboardStates = Array.Empty<string>(),
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.Equal("main:financial", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET DashboardAccess")).Args, "DashboardAccess"));
    }
}
