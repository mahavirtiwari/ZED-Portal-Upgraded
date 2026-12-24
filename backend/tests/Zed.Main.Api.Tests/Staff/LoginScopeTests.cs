using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>The scope of Master Admin and Ministry logins (2026-11-07, migration 0057).</summary>
public sealed class LoginScopeTests : IDisposable
{
    private readonly TestHost _host = new();

    public LoginScopeTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT UserId, UserName, RoleId"] = _ =>
            [new { UserId = "MASTER2", UserName = "Master North", RoleId = 7, Email = "m@zed.test", MobileNo = "9999999999", StateCode = (string?)null, IsActive = (bool?)true, CreatedBy = "ADMIN1", CreatedDate = (DateTime?)null }];
        _host.Sql.Queries["SELECT TOP (1) UserId, UserName, RoleId"] = args => FakeSql.Arg(args, "UserId") == "MASTER2"
            ? [new { UserId = "MASTER2", UserName = "Master North", RoleId = 7, Email = "m@zed.test", MobileNo = "9999999999", StateCode = (string?)null, IsActive = (bool?)true, CreatedBy = "ADMIN1", CreatedDate = (DateTime?)null }]
            : [];
        _host.Sql.Queries["SELECT TOP (1) UserId FROM Users"] = _ => [];
        _host.Sql.Queries[StaffAccountsController.ScopesSql] = _ => [new StaffAccountsController.ScopeRow("MASTER2", "Manufacturing", "Bronze,Silver", "9,7")];
    }

    public void Dispose() => _host.Dispose();

    private List<(string Name, object? Args)> Calls(string start) => _host.Sql.Calls.Where(c => c.Name.StartsWith(start, StringComparison.Ordinal)).ToList();

    /// <summary>MASTER1 limited to Manufacturing, Bronze and Silver, in Uttar Pradesh: ZEDM1 (Manufacturing, UP) only.</summary>
    private void ScopeMaster1()
    {
        _host.Sql.Queries[LoginScopes.Sql] = args => FakeSql.Arg(args, "UserId") == "MASTER1"
            ? [new { SectorActivity = "Manufacturing", ScopeLevels = "Bronze,Silver", ScopeStates = "9" }]
            : [];
        _host.Sql.Queries[ScopedUnits.StateUnitsSql] = _ =>
            [new { ZedId = "ZEDM1", Activity = "Manufacturing", TwoDigitActivity = "10" }, new { ZedId = "ZEDS2", Activity = "Services", TwoDigitActivity = "62" }];
    }

    [Fact]
    public async Task The_Admin_gives_a_Master_Admin_its_category_levels_and_states_and_sees_them_listed()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts");
        // Every level of Administration → Certification Levels (2026-11-08: also the one the tests added, AddedLevel).
        Assert.Equal(["Bronze", "Silver", "Gold", "ZEDX", AddedLevel.Code], list.GetProperty("levels").EnumerateArray().Select(l => l.GetProperty("code").GetString()));
        var master = list.GetProperty("types").EnumerateArray().First(t => t.GetProperty("roleId").GetInt32() == 7);
        Assert.True(master.GetProperty("hasStateScope").GetBoolean());
        var ministry = list.GetProperty("types").EnumerateArray().First(t => t.GetProperty("roleId").GetInt32() == 8);
        Assert.True(ministry.GetProperty("hasScope").GetBoolean());
        Assert.False(ministry.GetProperty("hasStateScope").GetBoolean());
        var row = list.GetProperty("accounts")[0];
        Assert.Equal("Manufacturing", row.GetProperty("sectorActivity").GetString());
        Assert.Equal(["Bronze", "Silver"], row.GetProperty("levels").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal(["9", "7"], row.GetProperty("states").EnumerateArray().Select(l => l.GetString()));

        var created = await admin.PostAsJsonAsync("/api/staff/accounts", new
        {
            userId = "MASTER07", roleId = 7, userName = "Master UP", email = "up@zed.test", mobileNo = "9876543210",
            sectorActivity = "Services", levels = new[] { "Gold", "ZEDX" }, states = new[] { "9" },
        });
        created.EnsureSuccessStatusCode();
        var save = Assert.Single(Calls(StaffAccountsController.SaveScopeSql));
        Assert.Equal(("MASTER07", "Services", "Gold,ZEDX", "9"),
            (FakeSql.Arg(save.Args, "UserId"), FakeSql.Arg(save.Args, "SectorActivity"), FakeSql.Arg(save.Args, "ScopeLevels"), FakeSql.Arg(save.Args, "ScopeStates")));
    }

    [Fact]
    public async Task Both_every_level_and_a_Ministry_state_are_no_limit_and_bad_choices_are_refused()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/accounts/MASTER2", new
        {
            roleId = 7, userName = "Master North", email = "m@zed.test", mobileNo = "9876543210",
            sectorActivity = "Both", levels = new[] { "Bronze", "Silver", "Gold", "ZEDX", AddedLevel.Code }, states = Array.Empty<string>(),
        });
        r.EnsureSuccessStatusCode();
        var save = Assert.Single(Calls(StaffAccountsController.SaveScopeSql));
        Assert.Null(FakeSql.Arg(save.Args, "SectorActivity"));
        Assert.Null(FakeSql.Arg(save.Args, "ScopeLevels"));
        Assert.Null(FakeSql.Arg(save.Args, "ScopeStates"));

        foreach (var (body, message) in new (object Body, string Message)[]
        {
            (new { roleId = 7, userName = "M", email = "m@zed.test", mobileNo = "9876543210", levels = new[] { "Platinum" } }, "Please choose the certification levels from the list."),
            (new { roleId = 7, userName = "M", email = "m@zed.test", mobileNo = "9876543210", states = new[] { "99" } }, "Please choose the applicable states from the list."),
            (new { roleId = 7, userName = "M", email = "m@zed.test", mobileNo = "9876543210", sectorActivity = "Mining" }, "Please choose Manufacturing, Services or Both."),
            // 2026-12-13 (Admin audit follow-up): no level ticked was saved as "every level"; the page already refused it.
            (new { roleId = 7, userName = "M", email = "m@zed.test", mobileNo = "9876543210", levels = Array.Empty<string>() }, "Please choose at least one certification level."),
        })
        {
            var bad = await admin.PutAsJsonAsync("/api/staff/accounts/MASTER2", body);
            Assert.Equal(message, await bad.ProblemTitle());
        }
        Assert.Single(Calls(StaffAccountsController.SaveScopeSql));
    }

    [Fact]
    public async Task A_scoped_Master_Admin_sees_only_its_units_and_levels_in_the_allot_list()
    {
        ScopeMaster1();
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
        [
            new { ZedId = "ZEDM1", Certification = "Bronze", PUnitName = "In scope" },
            new { ZedId = "ZEDM1", Certification = "Gold", PUnitName = "Level outside" },
            new { ZedId = "ZEDS2", Certification = "Bronze", PUnitName = "Services unit" },
            new { ZedId = "ZEDX9", Certification = "Bronze", PUnitName = "Other state" },
        ]);
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = await master.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot");
        var row = Assert.Single(list.GetProperty("rows").EnumerateArray());
        Assert.Equal("In scope", row.GetProperty("PUnitName").GetString());
    }

    [Fact]
    public async Task Units_outside_the_scope_answer_404_by_route_or_by_request_body()
    {
        ScopeMaster1();
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/assessment/da/ZEDS2/Bronze")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/assessment/da/ZEDM1/Gold")).StatusCode);
        Assert.Empty(Calls("SP_ASSESSMENT_DA_DETAILS"));
        var allot = await master.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = "ZEDS2", certification = "Bronze", agencyUserId = "ZEDAA0001" });
        Assert.Equal(HttpStatusCode.NotFound, allot.StatusCode);
        Assert.Empty(Calls("SP_ASSESSMENT_ALLOT_LIST"));
    }

    [Fact]
    public async Task A_login_without_a_scope_sees_everything()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = "ZEDM1", Certification = "Bronze" }, new { ZedId = "ZEDS2", Certification = "Gold" }]);
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = await master.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot");
        Assert.Equal(2, list.GetProperty("rows").GetArrayLength());
        Assert.Empty(Calls(ScopedUnits.StateUnitsSql));
    }

    [Fact]
    public void Scope_rules()
    {
        var scope = new LoginScope("Services", ["Gold"], ["9"]);
        Assert.True(scope.AllowsLevel("GoldSurveillance"));
        Assert.False(scope.AllowsLevel("Bronze"));
        Assert.True(scope.AllowsSector("Services"));
        Assert.False(scope.AllowsSector("Manufacturing"));
        Assert.True(scope.AllowsSector(null));
        Assert.True(scope.AllowsState("UTTAR PRADESH"));
        Assert.True(scope.AllowsState("9"));
        Assert.False(scope.AllowsState("DELHI"));
        Assert.True(scope.Contains(new LoginScope("Services", ["Gold"], ["9"])));
        Assert.False(scope.Contains(new LoginScope(null, ["Gold"], ["9"])));
        Assert.False(scope.Contains(new LoginScope("Services", ["Gold", "Silver"], ["9"])));
        Assert.False(LoginScope.None.IsLimited);
        Assert.True(new LoginScope("Both", [], []) is { IsLimited: false, OneSector: null });
    }
    /// <summary>2026-12-12: the filter bars read the login's own states and levels (api/staff/login-scope); no limit answers empty lists.</summary>
    [Fact]
    public async Task The_filter_bars_read_the_logins_own_states_and_levels()
    {
        ScopeMaster1();
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var scope = await master.GetFromJsonAsync<JsonElement>("/api/staff/login-scope");
        Assert.Equal(["9"], scope.GetProperty("states").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(["Bronze", "Silver"], scope.GetProperty("levels").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal("Manufacturing", scope.GetProperty("sector").GetString());

        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var none = await admin.GetFromJsonAsync<JsonElement>("/api/staff/login-scope");
        Assert.Empty(none.GetProperty("states").EnumerateArray());
        Assert.Empty(none.GetProperty("levels").EnumerateArray());

        // A milestone or surveillance name counts as its level; a level is listed once.
        var view = LoginScopeController.View(new LoginScope(null, ["SilverMilestone1", "Silver", "BronzeSurveillance"], [" 9 ", "9"]));
        Assert.Equal(["Silver", "Bronze"], view.Levels);
        Assert.Equal(["9"], view.States);
    }
    [Fact]
    public void Operation_admins_limited_dashboard_admins_and_incentive_admins_may_read_their_scope()
    {
        Assert.True(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions.AlwaysReadable("GET", "/api/staff/login-scope"));
        var dashboardAdmin = new Zed.Core.Security.ZedUser("SUPER1", "Super", (int)Zed.Core.Security.UserRole.SuperAdmin, null, null, null, null, Screens: "main:dash-registered");
        Assert.True(Zed.Core.Security.DashboardScreens.Allows(dashboardAdmin, Zed.Core.Http.PortalSystem.Main, "/api/staff/login-scope"));
        Assert.True(IncentivesAdmins.Allows("GET", "/api/staff/login-scope", subUser: true, Zed.Core.Http.PortalSystem.Main));
    }

    /// <summary>2026-12-24 (Master Admin audit): AGM and ASM are Manufacturing, AGS and ASS Services.</summary>
    private void TwoSectorPeople()
    {
        ScopeMaster1();
        _host.Sql.Queries[UserSectorActivity.AgenciesSql] = _ =>
            [new { UserId = "AGM", SectorActivity = "Manufacturing", Effective = "Manufacturing" }, new { UserId = "AGS", SectorActivity = "Services", Effective = "Services" }];
        object[] people =
        [
            new { UserId = "AGM", RoleId = 2, CreatedBy = "MASTER1", SectorActivity = "Manufacturing" },
            new { UserId = "AGS", RoleId = 2, CreatedBy = "MASTER1", SectorActivity = "Services" },
            new { UserId = "ASM", RoleId = 3, CreatedBy = "AGM", SectorActivity = "Manufacturing" },
            new { UserId = "ASS", RoleId = 3, CreatedBy = "AGS", SectorActivity = "Services" },
        ];
        _host.Sql.Queries[LoginUserScope.EveryoneSql] = _ => people;
        _host.Sql.Queries[Zed.Portal.Features.Staff.PasswordReset.StaffPasswordResetAdminController.TargetSql] = args =>
            people.Where(p => FakeSql.Arg(p, "UserId") == FakeSql.Arg(args, "UserId")?.ToUpperInvariant());
    }

    [Theory]
    [InlineData("AGS")]
    [InlineData("ASS")]
    public async Task A_one_sector_Master_Admin_neither_finds_nor_mails_a_login_of_the_other_sector(string id)
    {
        TwoSectorPeople();
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync($"/api/staff/password-reset/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.PostAsJsonAsync($"/api/staff/password-reset/{id}", new { })).StatusCode);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Everyone_of_a_one_sector_login_is_its_sectors_agencies_and_their_people_only()
    {
        TwoSectorPeople();
        using var services = _host.Services.CreateScope();
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = services.ServiceProvider,
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new(Zed.Core.Security.ZedClaims.UserId, "MASTER1"), new(Zed.Core.Security.ZedClaims.RoleId, "7")], "test")),
        };
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        var mine = await (await LoginUserScope.ForAsync(http, default)).EveryoneAsync(_host.Sql, log, default);
        Assert.Equal(["AGM", "ASM"], mine!.Order());
    }
}
