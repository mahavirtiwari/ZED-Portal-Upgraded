using System.Data.Common;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;
using D = Zed.Portal.Features.Staff.Users.DashboardTypeAccess;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-12 (approved design docs/design/dashboard-access-2026-12-12.html): Admin → User Management → Dashboards: the TAT,
/// Financial, MIS and Incentives dashboards per user type, starting from the ticks the logins have today.
/// </summary>
public sealed class DashboardTypeAccessTests : IDisposable
{
    private const string Url = "/api/staff/accounts/dashboard-access";
    private readonly TestHost _host = new();
    private string? _stored;

    public DashboardTypeAccessTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            _stored is null ? [] : [new { SettingKey = D.Setting, SettingValue = _stored }];
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == D.Setting) _stored = FakeSql.Arg(a, "SettingValue");
            return 1;
        };
        _host.Sql.Queries[D.StartSql] = _ =>
        [
            new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = (string?)"main:tat-dashboard,main:mis-edit" },
            new { RoleId = 8, ScreenAccess = (string?)null, DashboardAccess = (string?)null },
        ];
    }

    public void Dispose() => _host.Dispose();

    private static D.StartRow Row(int role, string? screens, string? access) => new() { RoleId = role, ScreenAccess = screens, DashboardAccess = access };

    /// <summary>2026-12-12 and 2026-12-24: a Dashboard Admin may have no screen of its own only while its type has a dashboard here.</summary>
    [Fact]
    public async Task A_dashboard_admin_without_screens_needs_a_dashboard_of_its_type()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        object Login(string id) => new { userId = id, roleId = 10, userName = "D", email = "d@zed.test", mobileNo = "9876543210", screens = Array.Empty<string>() };
        var refused = await admin.PostAsJsonAsync("/api/staff/accounts", Login("DASH08"));
        Assert.Equal("Please tick at least one screen: this login would have nothing to open.", await refused.ProblemTitle());
        (await admin.PutAsJsonAsync(Url, new { types = new[] { new { type = D.DashboardAdmin, cells = new[] { new { dashboard = D.Tat, on = true, chosen = Array.Empty<string>() } } } } })).EnsureSuccessStatusCode();
        var saved = await admin.PostAsJsonAsync("/api/staff/accounts", Login("DASH09"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
    }

    [Fact]
    public void The_ticks_are_stored_as_type_dashboard_and_options()
    {
        var t = D.Ticks.Parse("MasterAdmin:tat, Ministry:financial=certification+incentives,AssessmentAgency:tat=own");
        Assert.True(t.Has("MasterAdmin", D.Tat));
        Assert.False(t.Has("MasterAdmin", D.Mis));
        Assert.Equal(["certification", "incentives"], t.Options("Ministry", D.Financial));
        Assert.Equal("MasterAdmin:tat,Ministry:financial=certification+incentives,AssessmentAgency:tat=own", t.Store());
        Assert.Equal(D.Nothing, D.Ticks.Parse(D.Nothing).Store());
        // A choice stored without its option: its default (an agency: the whole team).
        Assert.Equal(D.Team, D.OptionOf(D.Ticks.Parse("AssessmentAgency:tat"), PortalSystem.Main, "AssessmentAgency", D.Tat));
        Assert.Equal(D.Own, D.OptionOf(t, PortalSystem.Main, "AssessmentAgency", D.Tat));
    }

    [Fact]
    public void The_start_is_any_login_of_the_type_having_it_today()
    {
        var t = D.Start(
        [
            Row(7, null, "main:tat-dashboard"), Row(7, null, "main:mis-edit,main:financial"),
            Row(7, "incentives", "main:mis-dashboard"),
            Row(8, null, null),                                   // never set: every Financial tab
            Row(6, null, "main:financial-none"),                  // none ticked
            Row(10, "main:tat-dashboard,main:financial-incentives,main:hide-names", null),
        ], PortalSystem.Main);
        Assert.Equal(
            "MasterAdmin:tat,MasterAdmin:financial,MasterAdmin:mis=edit,IncentivesMasterAdmin:mis,"
            + "DashboardAdmin:tat,DashboardAdmin:financial=incentives,Ministry:financial=certification+handholding+surveillance+incentives",
            t.Store());
        Assert.False(t.Has(D.Dfo, D.Financial));
        // A Dashboard Admin of before (every screen): every dashboard.
        Assert.True(D.Start([Row(10, null, null)], PortalSystem.Main) is var all && all.Has(D.DashboardAdmin, D.Incentives) && D.OptionOf(all, PortalSystem.Main, D.DashboardAdmin, D.Mis) == D.Edit);
        // Another portal: its Master Admin only.
        Assert.Equal("MasterAdmin:tat", D.Start([Row(7, null, "main:tat-dashboard"), Row(8, null, null)], PortalSystem.Consultancy).Store());
    }

    [Fact]
    public void The_sign_in_gets_its_types_dashboards()
    {
        var t = D.Ticks.Parse("MasterAdmin:tat,MasterAdmin:mis=edit,Ministry:financial,Dfo:financial=incentives,Dfo:incentives,Assessor:tat,AssessmentAgency:financial,VerificationOfficer:incentives");
        Assert.Equal(["TatDashboard", "MisDashboard", "MisEdit"], D.SubRoles(t, D.MasterAdmin, PortalSystem.Main));
        // A Financial cell with tabs needs one tab at least.
        Assert.Empty(D.SubRoles(t, D.Ministry, PortalSystem.Main));
        Assert.Equal(["FinancialDashboard", D.IncentivesSubRole], D.SubRoles(t, D.Dfo, PortalSystem.Main));
        Assert.Equal(["TatDashboard"], D.SubRoles(t, "Assessor", PortalSystem.Main));
        Assert.Equal(["FinancialDashboard"], D.SubRoles(t, "AssessmentAgency", PortalSystem.Main));
        // "Not for this type", and the Dashboard Admin (its screens instead).
        Assert.Empty(D.SubRoles(t, "VerificationOfficer", PortalSystem.Main));
        Assert.Empty(D.SubRoles(t, D.DashboardAdmin, PortalSystem.Main));
        // An agency's sub-users are no type; a consultancy Master Admin's MIS is view only.
        Assert.Null(D.TypeOf((int)UserRole.Agency, [], PortalSystem.Main, subUser: true));
        // 2026-12-13 (Admin audit follow-up): a NEFT Admin (role 6, state ALL) is no MSME DFO: no dashboards.
        Assert.Equal(D.Dfo, D.TypeOf((int)UserRole.StateCoordinator, [], PortalSystem.Main, stateCode: "9"));
        Assert.Null(D.TypeOf((int)UserRole.StateCoordinator, [], PortalSystem.Main, stateCode: "ALL"));
        Assert.Null(D.TypeOf((int)UserRole.StateCoordinator, [], PortalSystem.Main, stateCode: " all "));
        Assert.Equal(["MisDashboard"], D.SubRoles(D.Ticks.Parse("MasterAdmin:mis=edit"), D.MasterAdmin, PortalSystem.Consultancy));
    }

    [Fact]
    public void A_dashboard_admin_keeps_its_own_screens_and_gets_its_types_dashboards()
    {
        var t = D.Ticks.Parse("DashboardAdmin:tat,DashboardAdmin:financial=certification");
        Assert.Equal("main:dash-registered,main:hide-names,main:tat-dashboard,main:financial-certification",
            D.ScreensOf("main:dash-registered,main:mis-dashboard,main:financial-incentives,main:hide-names", t));
        // Every screen of before (NULL): all but the panel's and "Hide names".
        var all = D.ScreensOf(null, D.Ticks.Parse(D.Nothing));
        Assert.DoesNotContain("main:tat-dashboard", all);
        Assert.DoesNotContain("hide-names", all);
        Assert.Contains("main:dash-registered", all);
    }

    [Fact]
    public async Task The_admin_sets_each_type_and_bad_choices_are_refused()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = await admin.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal("main", json.GetProperty("portal").GetString());
        Assert.Equal(["tat", "financial", "mis", "incentives", "all"], json.GetProperty("dashboards").EnumerateArray().Select(d => d.GetString()));
        // Started from today's ticks and stored.
        Assert.Equal("MasterAdmin:tat,MasterAdmin:mis=edit,Ministry:financial=certification+handholding+surveillance+incentives", _stored);
        var master = json.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("type").GetString() == D.MasterAdmin);
        Assert.Equal("admin", master.GetProperty("group").GetString());
        var mis = master.GetProperty("cells").EnumerateArray().Single(c => c.GetProperty("dashboard").GetString() == D.Mis);
        Assert.True(mis.GetProperty("on").GetBoolean());
        Assert.Equal(["edit"], mis.GetProperty("chosen").EnumerateArray().Select(c => c.GetString()));

        object Cell(string dashboard, bool on, params string[] chosen) => new { dashboard, on, chosen };
        Assert.Equal("Unknown user type.", await (await admin.PutAsJsonAsync(Url, new { types = new[] { new { type = "Consultant", cells = new[] { Cell("tat", true) } } } })).ProblemTitle());
        Assert.Equal("Unknown dashboard.", await (await admin.PutAsJsonAsync(Url, new { types = new[] { new { type = "Assessor", cells = new[] { Cell("reports", true) } } } })).ProblemTitle());
        Assert.Equal("Please choose from the list.", await (await admin.PutAsJsonAsync(Url, new { types = new[] { new { type = "AssessmentAgency", cells = new[] { Cell("tat", true, "everyone") } } } })).ProblemTitle());

        (await admin.PutAsJsonAsync(Url, new
        {
            types = new object[]
            {
                new { type = "AssessmentAgency", cells = new[] { Cell("tat", true, "own"), Cell("financial", true) } },
                new { type = "Ministry", cells = new[] { Cell("financial", true, "incentives"), Cell("mis", false) } },
            },
        })).EnsureSuccessStatusCode();
        Assert.Equal("AssessmentAgency:tat=own,AssessmentAgency:financial,Ministry:financial=incentives", _stored);

        // Only the Admin.
        foreach (var user in new[] { "MASTER1", "AGENCY1", "SUPER1" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, user)).GetAsync(Url)).StatusCode);
    }

    private sealed class BrokenDb() : DbException("Timeout expired.");

    /// <summary>2026-12-13 (code review): a failed settings read must not put the start over the Admin's saved ticks.</summary>
    [Fact]
    public async Task A_failed_settings_read_keeps_the_saved_ticks()
    {
        // The settings' cached read gives nothing (as when dbo.V4Settings could not be read); the row itself is there.
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [];
        _host.Sql.Queries[D.RowSql] = a => FakeSql.Arg(a, "Key") == D.Setting ? ["AssessmentAgency:tat=own"] : FakeSql.PoRuleOff(a);
        var ticks = await D.ReadAsync(_host.Services, PortalSystem.Main, NullLogger.Instance, default);
        Assert.True(ticks.Has("AssessmentAgency", D.Tat));
        Assert.False(ticks.Has(D.MasterAdmin, D.Tat));
        Assert.Null(_stored);   // nothing written
    }

    /// <summary>2026-12-13 (code review): the logins' ticks not read: no dashboards on this request, and nothing stored (tried again).</summary>
    [Fact]
    public async Task A_failed_start_is_not_stored()
    {
        _host.Sql.Queries[D.StartSql] = _ => throw new BrokenDb();
        var ticks = await D.ReadAsync(_host.Services, PortalSystem.Main, NullLogger.Instance, default);
        Assert.Equal("-", ticks.Store());
        Assert.Null(_stored);

        _host.Sql.Queries[D.StartSql] = _ => [new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = (string?)"main:tat-dashboard" }];
        ticks = await D.ReadAsync(_host.Services, PortalSystem.Main, NullLogger.Instance, default);
        Assert.True(ticks.Has(D.MasterAdmin, D.Tat));
        Assert.Equal("MasterAdmin:tat", _stored);
    }
}
