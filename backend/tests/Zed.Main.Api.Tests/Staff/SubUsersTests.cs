using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.PasswordReset;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.TestSupport;

namespace Zed.Main.Api.Tests.Staff;

public sealed class SubUsersTests : IDisposable
{
    private readonly TestHost _host = new();
    private const string SubPassword = "Sub#Pass123";

    /// <summary>The sub-user rows the fake database returns, by UserId.</summary>
    private readonly Dictionary<string, object> _subUsers = new(StringComparer.OrdinalIgnoreCase);

    public SubUsersTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            args => _subUsers.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var row) ? [row] : [];
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE OwnerUserId"] =
            args => _subUsers.Values.Where(r => (string)r.GetType().GetProperty("OwnerUserId")!.GetValue(r)! == FakeSql.Arg(args, "OwnerUserId"));
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") switch
        {
            "AGENCY1" => FakeSql.Sets([new { UserId = "AGENCY1", UserName = "Acme Assessors", RoleId = 2, IsActive = true, Email = "agency1@zed.test", MobileNo = "9999999999" }]),
            "AGENCY2" => FakeSql.Sets([new { UserId = "AGENCY2", UserName = "Blocked Agency", RoleId = 2, IsActive = false }]),
            "MASTER1" => FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "master1@zed.test", MobileNo = "9999999998" }]),
            _ => FakeSql.Sets([]),
        };
    }

    public void Dispose() => _host.Dispose();

    private void SubUser(string id, string owner, string permissions, bool active = true, int ownerRole = 2, string? states = null, string? agencies = null,
        string? sector = null, string? levels = null) =>
        _subUsers[id] = new
        {
            UserId = id, OwnerUserId = owner, OwnerRoleId = ownerRole, UserName = "Ravi " + id, Email = "ravi@zed.test", MobileNo = (string?)null,
            Permissions = permissions, IsActive = active, PasswordHash = PasswordStore.Hash(SubPassword), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = owner, CreatedAt = DateTime.UtcNow,
            ScopeStates = states, ScopeAgencies = agencies, ScopeSector = sector, ScopeLevels = levels,
        };

    private async Task<(HttpClient Client, CurrentUserResponse User)> SignInSubUserAsync(string id)
    {
        var client = await _host.CreateBrowserAsync();
        var r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = id, password = SubPassword });
        r.EnsureSuccessStatusCode();
        return (client, (await r.Content.ReadFromJsonAsync<CurrentUserResponse>())!);
    }

    private List<(string Name, object? Args)> Sql(string start) => _host.Sql.Calls.Where(c => c.Name.StartsWith(start)).ToList();

    [Fact]
    public void Consultancy_milestone_calls_need_monitoring_or_results()
    {
        // The milestone pages (Consultancy) are checked as the staff APIs are, and only Monitoring / Completed and rejected open them.
        Assert.Contains("/api/consultancy", SubUserPermissions.CheckedRoots);
        const string milestone = "/api/consultancy/milestones/ZEDMSME000001/Silver/final-submit";
        var co = SubUserPermissions.For((int)UserRole.Agency, [SubRoles.SiteVerification], PortalSystem.Consultancy);
        Assert.False(SubUserPermissions.Covers(co.Where(p => p.Key == "reports"), milestone));
        Assert.True(SubUserPermissions.Covers(co.Where(p => p.Key == "monitoring"), milestone));
        Assert.True(SubUserPermissions.Covers(co.Where(p => p.Key == "results"), milestone));
    }

    [Fact]
    public void Monitoring_results_and_allotment_screens_cover_the_calls_their_pages_make()
    {
        // 2026-11-27 (permissions review): sa-details (site review), the App Forms panel, the Reject pop-up's reasons and the
        // surveillance assessors' level counts answered 403 to a sub-user who had the screen.
        var both = new[] { SubRoles.DesktopVerification, SubRoles.SiteVerification };
        var agency = SubUserPermissions.For((int)UserRole.Agency, both, PortalSystem.Main);
        foreach (var key in new[] { "monitoring", "results" })
        {
            Assert.True(SubUserPermissions.Covers(agency.Where(p => p.Key == key), "/api/staff/site-review/ZEDM1/Silver"));
            Assert.True(SubUserPermissions.Covers(agency.Where(p => p.Key == key), "/api/staff/app-form-values/ZEDM1/Silver"));
        }
        Assert.True(SubUserPermissions.Covers(agency.Where(p => p.Key == "da-allotment"), "/api/staff/assessment/rejection-reasons"));
        Assert.True(SubUserPermissions.Covers(agency.Where(p => p.Key == "sa-allotment"), "/api/staff/assessment/rejection-reasons"));
        Assert.False(SubUserPermissions.Covers(agency.Where(p => p.Key == "reports"), "/api/staff/site-review/ZEDM1/Silver"));
        var surveillance = SubUserPermissions.For((int)UserRole.Agency, both, PortalSystem.Surveillance);
        Assert.True(SubUserPermissions.Covers(surveillance.Where(p => p.Key == "assessors"), "/api/staff/surveillance-users/level-counts"));
        var operationAdmin = SubUserPermissions.For((int)UserRole.MasterAdmin, [], PortalSystem.Main);
        Assert.True(SubUserPermissions.Covers(operationAdmin.Where(p => p.Key == "monitoring"), "/api/staff/site-review/ZEDM1/Gold"));
    }

    [Fact]
    public void Screen_names_are_worded_for_each_portal()
    {
        // 2026-11-21 (Assessment Agency UI audit, item 6): "Assessors / consultants" and "Site / consultancy allotment" on every portal.
        var site = new[] { SubRoles.SiteVerification };
        string Name(PortalSystem system, string key) => SubUserPermissions.For((int)UserRole.Agency, site, system).Single(p => p.Key == key).LabelFor(system);
        Assert.Equal("Assessors", Name(PortalSystem.Main, "assessors"));
        Assert.Equal("Site assessment allotment", Name(PortalSystem.Main, "sa-allotment"));
        Assert.Equal("Assessors", Name(PortalSystem.Surveillance, "assessors"));
        Assert.Equal("Consultants", Name(PortalSystem.Consultancy, "assessors"));
        Assert.Equal("Consultancy allotment", Name(PortalSystem.Consultancy, "sa-allotment"));
        Assert.Equal("Monitoring", Name(PortalSystem.Consultancy, "monitoring"));
    }

    [Fact]
    public async Task An_agency_creates_a_sub_user_with_screens_of_its_own_menu()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var list = (await agency.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.Equal("Sub-User", list.AccountType);
        // 2026-11-20: an assessment agency no longer verifies incentive schemes (the desktop verification agencies do: "scheme-verification").
        Assert.Equal(["monitoring", "assessors", "da-allotment", "sa-allotment", "results", "reports", "agency-tat", "financial-assistance", "invoices"], list.Permissions.Select(p => p.Key));

        var refused = await agency.PostAsJsonAsync("/api/staff/sub-users", new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "allot" } });
        Assert.Equal("Please select only the screens of your own login.", await refused.ProblemTitle());
        Assert.Equal("Please select at least one screen.",
            await (await agency.PostAsJsonAsync("/api/staff/sub-users", new { userName = "Ravi", email = "ravi@zed.test", permissions = Array.Empty<string>() })).ProblemTitle());

        var r = await agency.PostAsJsonAsync("/api/staff/sub-users", new { userName = "Ravi", email = "ravi@zed.test", mobileNo = "9876543210", permissions = new[] { "reports", "monitoring" } });
        r.EnsureSuccessStatusCode();
        var created = (await r.Content.ReadFromJsonAsync<SubUsersController.CreatedSubUserResponse>())!;
        Assert.Equal("AGENCY1S01", created.UserId);
        var insert = Assert.Single(Sql("INSERT INTO dbo.V4SubUsers"));
        Assert.Equal("AGENCY1", FakeSql.Arg(insert.Args, "OwnerUserId"));
        Assert.Equal("2", FakeSql.Arg(insert.Args, "OwnerRoleId"));
        Assert.Equal("monitoring,reports", FakeSql.Arg(insert.Args, "Permissions"));
        Assert.StartsWith("u1$", FakeSql.Arg(insert.Args, "PasswordHash"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("ravi@zed.test", mail.To);
        Assert.Contains("AGENCY1S01", mail.HtmlBody);
        Assert.Contains("AGENCY1 name (AGENCY1)", mail.HtmlBody);
        Assert.Null(mail.Cc);
    }

    /// <summary>2026-12-24 (Services Master Admin audit): the agencies of the other sector are neither offered nor accepted.</summary>
    [Fact]
    public async Task A_one_sector_master_admin_limits_to_its_own_agencies_only()
    {
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.LoginScopes.Sql] = args => FakeSql.Arg(args, "UserId") == "MASTER1"
            ? [new { SectorActivity = "Services", ScopeLevels = (string?)null, ScopeStates = (string?)null }]
            : [];
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.UserSectorActivity.AgenciesSql] = _ =>
            [new { UserId = "AGENCYM", SectorActivity = "Manufacturing", Effective = "Manufacturing" },
             new { UserId = "AGENCYS", SectorActivity = "Services", Effective = "Services" },
             new { UserId = "AGENCYB", SectorActivity = "Both", Effective = "Both" }];
        _host.Sql.Queries[SubUsersController.MainAgenciesSql] = _ =>
            [new { Code = "AGENCYM", Name = "Makers" }, new { Code = "AGENCYS", Name = "Servers" }, new { Code = "AGENCYB", Name = "Both" }];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = (await master.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.Equal(["AGENCYS", "AGENCYB"], list.Agencies!.Select(x => x.Code));
        Assert.Equal("Please select only the assessment agencies shown.", await (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops", email = "ops@zed.test", permissions = new[] { "allot" }, agencies = new[] { "AGENCYM" } })).ProblemTitle());
    }

    /// <summary>2026-11-16 (approved): an operation admin's states and assessment agencies; an agency sub-user's states.</summary>
    [Fact]
    public async Task Owners_give_states_and_a_master_admin_also_agencies()
    {
        // 2026-11-26: on main, the assessment agencies only (MainAgenciesSql leaves out the incentive verification agencies).
        Assert.Contains("NOT IN ('SchemeDesktop', 'SchemeOnsite')", SubUsersController.MainAgenciesSql);
        _host.Sql.Queries[SubUsersController.MainAgenciesSql] = _ => [new { Code = "AGENCY1", Name = "Acme Assessors" }, new { Code = "AGENCY2", Name = "Beta" }];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = (await master.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.Contains(list.States, s => s.Code == "28");
        Assert.Equal(["AGENCY1", "AGENCY2"], list.Agencies!.Select(a => a.Code));

        Assert.Equal("Please select only the states shown.", await (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops", email = "ops@zed.test", permissions = new[] { "allot" }, states = new[] { "999" } })).ProblemTitle());
        Assert.Equal("Please select only the assessment agencies shown.", await (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops", email = "ops@zed.test", permissions = new[] { "allot" }, agencies = new[] { "OTHER" } })).ProblemTitle());
        (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops", email = "ops@zed.test", permissions = new[] { "allot" }, states = new[] { "28", "36" }, agencies = new[] { "agency1" } })).EnsureSuccessStatusCode();
        var scope = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET ScopeStates"));
        Assert.Equal(("28,36", "agency1"), (FakeSql.Arg(scope.Args, "ScopeStates"), FakeSql.Arg(scope.Args, "ScopeAgencies")));
        // 2026-11-26: every agency ticked is no limit (an agency added later is seen too).
        (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops2", email = "ops2@zed.test", permissions = new[] { "allot" }, agencies = new[] { "AGENCY1", "AGENCY2" } })).EnsureSuccessStatusCode();
        Assert.Null(FakeSql.Arg(Sql("UPDATE dbo.V4SubUsers SET ScopeStates").Last().Args, "ScopeAgencies"));

        // An agency gives states only.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Null((await agency.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!.Agencies);
        Assert.Equal("Only an operation admin can be limited to assessment agencies.", await (await agency.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, agencies = new[] { "AGENCY1" } })).ProblemTitle());

        // The list shows each one's scope.
        SubUser("AGENCY1S01", "AGENCY1", "monitoring", states: "29");
        var item = Assert.Single((await agency.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!.Users);
        Assert.Equal(["29"], item.States);
    }

    [Fact]
    public void A_sub_users_states_narrow_its_owners_and_agencies_limit_the_applications()
    {
        var owner = new Zed.Portal.Features.Staff.Users.LoginScope(null, [], ["28", "36"]);
        Assert.Equal(["28", "36"], owner.Narrow(null, null, agencies: true).StateCodes);
        Assert.Equal(["36"], owner.Narrow("36", null, agencies: true).StateCodes);
        Assert.Equal(["-"], owner.Narrow("29", null, agencies: true).StateCodes);   // outside the owner's: nothing
        Assert.Equal(["29"], Zed.Portal.Features.Staff.Users.LoginScope.None.Narrow("29", "A1", agencies: false).StateCodes);
        Assert.Empty(Zed.Portal.Features.Staff.Users.LoginScope.None.Narrow("29", "A1", agencies: false).Agencies);

        var ops = Zed.Portal.Features.Staff.Users.LoginScope.None.Narrow(null, "A1", agencies: true);
        Assert.True(ops.IsLimited);
        Assert.True(ops.AllowsAgency("a1"));
        Assert.False(ops.AllowsAgency("A2"));
        var assessed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ZEDMSME000001", "ZEDMSME000001|Silver" };
        Assert.True(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(ops, null, "ZEDMSME000001", "Silver", assessed));
        Assert.True(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(ops, null, "ZEDMSME000001_D_45", "SilverSurveillance", assessed));
        Assert.False(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(ops, null, "ZEDMSME000001", "Gold", assessed));   // another agency's level
        Assert.True(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(ops, null, "ZEDMSME000001", null, assessed));
        Assert.False(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(ops, null, "ZEDMSME000002", null, assessed));
    }

    /// <summary>2026-11-16: an agency sub-user with its states cannot open a unit outside them.</summary>
    [Fact]
    public async Task An_agency_sub_user_with_states_gets_404_for_a_unit_outside_them()
    {
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.ScopedUnits.StateUnitsSql] = _ => [new { ZedId = "ZEDMSME000001", Activity = (string?)null, TwoDigitActivity = (string?)null }];
        SubUser("AGENCY1S01", "AGENCY1", "monitoring", states: "28");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");
        // Outside its states the page is never reached (no unit is looked up); inside, the page reads the unit.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/assessment/da/ZEDMSME000099/Silver")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "ZedId") == "ZEDMSME000099");
        await client.GetAsync("/api/staff/assessment/da/ZEDMSME000001/Silver");
        Assert.Contains(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "ZedId") == "ZEDMSME000001");
    }

    [Fact]
    public async Task Only_masters_and_agencies_have_sub_users()
    {
        foreach (var user in new[] { "ADMIN1", "ASSESSOR1", "SUPER1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/sub-users")).StatusCode);
        }
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = (await master.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.Equal("Operation Admin", list.AccountType);
        Assert.Contains(list.Permissions, p => p.Key == "allot");
    }

    [Fact]
    public async Task A_sub_user_works_as_its_owner_on_its_screens_only()
    {
        SubUser("AGENCY1S01", "AGENCY1", "reports");
        var (client, me) = await SignInSubUserAsync("agency1s01");
        Assert.Equal("AGENCY1", me.UserId);
        Assert.Equal(2, me.RoleId);
        Assert.Equal("AGENCY1S01", me.ActingUserId);
        Assert.Equal("Ravi AGENCY1S01", me.ActingUserName);
        Assert.Equal(["/staff/reports"], me.PermissionRoutes!);
        Assert.Contains(SubRoles.DesktopVerification, me.SubRoles);
        Assert.Contains(Sql("UPDATE dbo.V4SubUsers SET FailedLogins = 0"), c => FakeSql.Arg(c.Args, "UserId") == "AGENCY1S01");

        Assert.NotEqual(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/dashboard/counts")).StatusCode);
        var monitoring = await client.GetAsync("/api/staff/monitoring");
        Assert.Equal(HttpStatusCode.Forbidden, monitoring.StatusCode);
        Assert.Equal(SubUserAccessFilter.NoAccess, await monitoring.ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/sub-users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot", new { })).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_blocked_sub_user_or_inactive_owner_cannot_sign_in()
    {
        SubUser("AGENCY1S01", "AGENCY1", "reports");
        SubUser("AGENCY1S02", "AGENCY1", "reports", active: false);
        SubUser("AGENCY2S01", "AGENCY2", "reports");
        var client = await _host.CreateBrowserAsync();

        var wrong = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "AGENCY1S01", password = "Wrong#Pass1" });
        Assert.Equal("Invalid credentials.", await wrong.ProblemTitle());
        Assert.Single(Sql("UPDATE dbo.V4SubUsers SET FailedLogins = CASE"));
        // 2026-12-10: a blocked sub-user with the right password is told it is blocked (here for life: no BlockedUntil).
        Assert.Equal(Zed.Core.Security.BlockExpiry.Message(null),
            await (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "AGENCY1S02", password = SubPassword })).ProblemTitle());
        Assert.Equal("The account you work for is not active. Please contact your administrator.",
            await (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "AGENCY2S01", password = SubPassword })).ProblemTitle());
        // The legacy login procedure is never asked for a sub-user's ID.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_GET_USER_DETAILS");
    }

    [Fact]
    public async Task A_sub_user_changes_its_own_password_not_the_owners()
    {
        SubUser("AGENCY1S01", "AGENCY1", "reports");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");
        var r = await client.PostAsJsonAsync("/api/account/change-password", new { oldPassword = SubPassword, newPassword = "New#Pass456", confirmPassword = "New#Pass456" });
        r.EnsureSuccessStatusCode();
        var update = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET PasswordHash"));
        Assert.Equal("AGENCY1S01", FakeSql.Arg(update.Args, "UserId"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("UPDATE Users SET Password"));
    }

    [Fact]
    public async Task Owners_change_block_and_reset_only_their_own_sub_users()
    {
        SubUser("AGENCY1S01", "AGENCY1", "reports");
        SubUser("MASTER1S01", "MASTER1", "allot", ownerRole: 7);
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.NotFound, (await agency.PostAsync("/api/staff/sub-users/MASTER1S01/reset-password", null)).StatusCode);

        var r = await agency.PutAsJsonAsync("/api/staff/sub-users/AGENCY1S01", new { userName = "Ravi K", email = "ravi@zed.test", permissions = new[] { "results" }, isActive = false });
        r.EnsureSuccessStatusCode();
        var update = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET UserName"));
        Assert.Equal("results", FakeSql.Arg(update.Args, "Permissions"));
        Assert.Equal("False", FakeSql.Arg(update.Args, "IsActive"));

        (await agency.PostAsync("/api/staff/sub-users/AGENCY1S01/reset-password", null)).EnsureSuccessStatusCode();
        Assert.Single(Sql("UPDATE dbo.V4SubUsers SET PasswordHash"));
        Assert.Equal("ravi@zed.test", Assert.Single(_host.Email.Sent).To);

        // 2026-12-24: no new password to a blocked sub-user.
        SubUser("AGENCY1S01", "AGENCY1", "reports", active: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsync("/api/staff/sub-users/AGENCY1S01/reset-password", null)).StatusCode);
        Assert.Single(_host.Email.Sent);
    }

    [Fact]
    public async Task A_new_password_or_other_screens_end_the_sub_users_session()
    {
        SubUser("AGENCY1S01", "AGENCY1", "reports");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/dashboard/counts")).StatusCode);

        // The owner reset the password (the row's hash changed; the store forgets its cached row).
        _subUsers["AGENCY1S01"] = new
        {
            UserId = "AGENCY1S01", OwnerUserId = "AGENCY1", OwnerRoleId = 2, UserName = "Ravi", Email = "ravi@zed.test", MobileNo = (string?)null,
            Permissions = "reports", IsActive = true, PasswordHash = PasswordStore.Hash("Other#Pass789"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "AGENCY1", CreatedAt = DateTime.UtcNow,
        };
        _host.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove("subuser:AGENCY1S01");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/dashboard/counts")).StatusCode);

        // Other screens: the same.
        SubUser("AGENCY1S02", "AGENCY1", "reports");
        var (second, _) = await SignInSubUserAsync("AGENCY1S02");
        SubUser("AGENCY1S02", "AGENCY1", "reports,monitoring");
        _host.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove("subuser:AGENCY1S02");
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/staff/dashboard/counts")).StatusCode);
    }

    [Fact]
    public async Task A_new_sub_user_gets_a_set_password_link_that_sets_its_own_hash()
    {
        var resets = new Zed.TestSupport.FakeStaffResets().Attach(_host.Sql.Procs);
        // dbo.V4PasswordResets joined to dbo.V4SubUsers, as the two statements of StaffPasswordResets see them.
        FakeStaffResets.Row? Open(object? args) => resets.Rows.FirstOrDefault(r =>
            r.TokenHash.AsSpan().SequenceEqual((byte[])args!.GetType().GetProperty("TokenHash")!.GetValue(args)!) && r.IsOpen(DateTime.UtcNow));
        _host.Sql.Queries[StaffPasswordResets.FindSubUserSql] = args =>
            Open(args) is { } row && _subUsers.ContainsKey(row.UserId) ? [new { UserId = row.UserId, UserName = "Ravi", Email = "ravi@zed.test" }] : [];
        _host.Sql.Queries[StaffPasswordResets.UseSubUserSql] = args =>
        {
            if (Open(args) is not { } row) return [];
            row.UsedAt = DateTime.UtcNow;
            return [row.UserId];
        };

        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        (await agency.PostAsJsonAsync("/api/staff/sub-users", new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "reports" } })).EnsureSuccessStatusCode();
        Assert.Single(Sql("INSERT INTO dbo.V4SubUsers"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.DoesNotContain(">Password<", mail.HtmlBody);
        Assert.Contains("within 24 hours", mail.HtmlBody);
        // After the link: ask the owner ("Forgot password?" is for Users accounts only).
        Assert.Contains("please ask AGENCY1 name (AGENCY1) to reset your password", mail.HtmlBody);
        var link = Assert.Single(resets.Rows);
        Assert.Equal(("AGENCY1S01", "AGENCY1"), (link.UserId, link.RequestedBy));
        SubUser("AGENCY1S01", "AGENCY1", "reports");

        var token = System.Text.RegularExpressions.Regex.Match(mail.HtmlBody, "reset-password#token=([A-Za-z0-9_-]{43})").Groups[1].Value;
        var browser = await _host.CreateBrowserAsync();
        (await browser.PostAsJsonAsync("/api/staff/auth/password-reset/check", new { token })).EnsureSuccessStatusCode();
        var r = await browser.PostAsJsonAsync("/api/staff/auth/password-reset/reset", new { token, newPassword = "Own#Pass789", confirmPassword = "Own#Pass789" });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var update = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET PasswordHash"));
        Assert.Equal("AGENCY1S01", FakeSql.Arg(update.Args, "UserId"));
        Assert.NotEqual(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed,
            PasswordStore.Verify(FakeSql.Arg(update.Args, "PasswordHash")!, "Own#Pass789"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("UPDATE Users SET Password"));

        // Once only.
        var again = await browser.PostAsJsonAsync("/api/staff/auth/password-reset/reset", new { token, newPassword = "Own#Pass790", confirmPassword = "Own#Pass790" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public void Permission_paths_match_whole_segments()
    {
        Assert.True(SubUserPermissions.Under("/api/staff/reports/list", "/api/staff/reports"));
        Assert.True(SubUserPermissions.Under("/api/staff/reports", "/api/staff/reports"));
        Assert.False(SubUserPermissions.Under("/api/staff/reportsx", "/api/staff/reports"));
        Assert.True(SubUserPermissions.Under("/api/staff/assessment/da/Z1/Bronze", "/api/staff/assessment/da/"));
        Assert.False(SubUserPermissions.Under("/api/staff/assessment/da-allotment", "/api/staff/assessment/da/"));
    }

    [Fact]
    public void Every_sub_user_reads_the_home_dashboard_and_the_msme_views()
    {
        // 2026-11-21 (production: an Operation Admin given only Expenditure saw "You do not have access" on the dashboard).
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/dashboard/analytics"));
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/msme-edit-history/ZEDM000005"));
        // 2026-12-25: whose agencies its dashboards show, and the home page's own work.
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/dashboard-reach"));
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/dashboard/my-work"));
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/msme-profile/ZEDM000005"));
        Assert.False(SubUserPermissions.AlwaysReadable("POST", "/api/staff/dashboard/analytics"));
        Assert.False(SubUserPermissions.AlwaysReadable("GET", "/api/staff/monitoring"));
        Assert.False(SubUserPermissions.AlwaysReadable("GET", "/api/staff/dashboard/analyticsx"));
        // 2026-11-22: a milestone / case page's submission checklist (read-only).
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/submission-checklists/ZEDM000005/Silver"));
        Assert.False(SubUserPermissions.AlwaysReadable("POST", "/api/staff/submission-checklists/ZEDM000005/Silver"));
        // The ZED team's documents (Documents page).
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/documents"));
        Assert.False(SubUserPermissions.AlwaysReadable("DELETE", "/api/staff/documents/5"));
    }

    [Fact]
    public void An_operation_admin_with_the_users_screen_gets_the_consultants_phones_and_milestone_counts()
    {
        // 2026-11-22 (Consultancy Operation Admin audit): both answered 403, so every consultant showed "Not registered" and 0.
        var users = SubUserPermissions.Granted("users", (int)UserRole.MasterAdmin, [], PortalSystem.Consultancy);
        Assert.True(SubUserPermissions.Covers(users, "/api/staff/assessor-mobile"));
        Assert.True(SubUserPermissions.Covers(users, "/api/staff/assessor-mobile/ZEDCC4631/release"));
        Assert.True(SubUserPermissions.Covers(users, "/api/staff/dashboard/consultant-milestones"));
        Assert.False(SubUserPermissions.Covers(users, "/api/staff/dashboard/payments-received"));
        // An organisation's sub-user with its Consultants screen gets its consultants' counts too.
        var assessors = SubUserPermissions.Granted("assessors", (int)UserRole.Agency, [], PortalSystem.Consultancy);
        Assert.True(SubUserPermissions.Covers(assessors, "/api/staff/dashboard/consultant-milestones"));
        Assert.False(SubUserPermissions.Covers(assessors, "/api/staff/assessor-mobile"));
    }

    // ------------------------------------------------------------------ 2026-12-10: sub-user permissions review

    /// <summary>2026-12-10 (the user: "sub-user is able to see all the states, sectors, etc."): the sector and levels narrow the owner's too.</summary>
    [Fact]
    public void A_sub_users_sector_and_levels_narrow_its_owners()
    {
        var none = Zed.Portal.Features.Staff.Users.LoginScope.None;
        var sub = none.Narrow("28", null, agencies: false, "services", "Silver,Gold");
        Assert.Equal("Services", sub.OneSector);
        Assert.Equal(["Silver", "Gold"], sub.Levels);
        Assert.Equal(["28"], sub.StateCodes);
        Assert.True(sub.AllowsSector("Services"));
        Assert.False(sub.AllowsSector("Manufacturing"));
        Assert.False(sub.AllowsLevel("Bronze"));
        Assert.True(sub.AllowsLevel("SilverSurveillance"));
        Assert.False(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(sub, new HashSet<string> { "ZEDMSME000001" }, "ZEDMSME000001", "Bronze"));
        Assert.True(Zed.Portal.Features.Staff.Users.ScopeFilter.Allows(sub, new HashSet<string> { "ZEDMSME000001" }, "ZEDMSME000001", "Gold"));

        // A scoped owner (Master Admin: Manufacturing, Bronze and Silver): the sub-user stays inside; outside leaves nothing.
        var owner = new Zed.Portal.Features.Staff.Users.LoginScope("Manufacturing", ["Bronze", "Silver"], []);
        Assert.Equal(["Silver"], owner.Narrow(null, null, false, null, "Silver,Gold").Levels);
        Assert.Equal(["-"], owner.Narrow(null, null, false, null, "Gold").Levels);
        Assert.Equal(["Bronze", "Silver"], owner.Narrow(null, null, false).Levels);
        Assert.Equal("Manufacturing", owner.Narrow(null, null, false, null, null).OneSector);
        Assert.Equal(["-"], owner.Narrow(null, null, false, "Services", null).StateCodes);   // another sector: nothing
        // No scope of its own: the owner's, unchanged.
        Assert.Same(owner.Sector, owner.Narrow(null, null, false).Sector);
    }

    /// <summary>2026-12-10: an agency offers its sub-users only its own states, sector and levels, and the API refuses others.</summary>
    [Fact]
    public async Task An_agency_gives_only_its_own_states_sector_and_levels()
    {
        _host.Sql.Queries[SubUserScopeBounds.AgencyStatesSql] = args => FakeSql.Arg(args, "UserId") == "AGENCY1" ? ["ANDHRA PRADESH", "Telangana"] : [];
        _host.Sql.Queries["SELECT UserId, SectorActivity FROM dbo.Users WHERE UserId"] = _ => [new { UserId = "AGENCY1", SectorActivity = "Manufacturing" }];
        // Gold is disabled for the agency (Admin → Agency Level Allocation).
        _host.Sql.Queries["SELECT UserId FROM dbo.Users WHERE RoleId = 2 AND AllowGoldAssessments = 0"] = _ => [new { UserId = "AGENCY1" }];
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var list = (await agency.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.Equal(["28", "36"], list.States.Select(o => o.Code).Order());
        Assert.Equal(["Manufacturing"], list.Sectors.Select(o => o.Code));
        Assert.DoesNotContain(list.Levels, l => l.Code == "Gold");
        Assert.Contains(list.Levels, l => l.Code == "Silver");

        async Task<string?> Refused(object body) => await (await agency.PostAsJsonAsync("/api/staff/sub-users", body)).ProblemTitle();
        Assert.Equal("Please select only the states shown.", await Refused(new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, states = new[] { "9" } }));
        Assert.Equal("Please select only the sectors shown.", await Refused(new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, sector = "Services" }));
        Assert.Equal("Please select only the levels shown.", await Refused(new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, levels = new[] { "Gold" } }));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO dbo.V4SubUsers"));

        (await agency.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, states = new[] { "36" }, levels = new[] { "silver" } })).EnsureSuccessStatusCode();
        var scope = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET ScopeSector"));
        // The agency's only sector is no narrower than the agency: not stored. The level as the portal spells it.
        Assert.Equal(((string?)null, "Silver"), (FakeSql.Arg(scope.Args, "ScopeSector"), FakeSql.Arg(scope.Args, "ScopeLevels")));
        Assert.Equal("36", FakeSql.Arg(Assert.Single(Sql("UPDATE dbo.V4SubUsers SET ScopeStates")).Args, "ScopeStates"));
    }

    /// <summary>2026-12-10: an agency with no states set offers every state; a Master Admin with both sectors offers both.</summary>
    [Fact]
    public async Task An_owner_without_limits_offers_every_state_and_both_sectors()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var list = (await master.GetFromJsonAsync<SubUsersController.SubUsersResponse>("/api/staff/sub-users"))!;
        Assert.True(list.States.Count > 30);
        Assert.Equal(["Manufacturing", "Services"], list.Sectors.Select(o => o.Code));
        Assert.Equal(["Bronze", "Silver", "Gold", "ZEDX"], list.Levels.Select(o => o.Code).Take(4));
        (await master.PostAsJsonAsync("/api/staff/sub-users",
            new { userName = "Ops", email = "ops@zed.test", permissions = new[] { "allot" }, sector = "services", levels = new[] { "Bronze", "Silver", "Gold", "ZEDX" } })).EnsureSuccessStatusCode();
        var scope = Assert.Single(Sql("UPDATE dbo.V4SubUsers SET ScopeSector"));
        // Every level ticked is no limit (a level added later is seen too).
        Assert.Equal(("Services", (string?)null), (FakeSql.Arg(scope.Args, "ScopeSector"), FakeSql.Arg(scope.Args, "ScopeLevels")));
    }

    /// <summary>2026-12-10: one login per person, and an Indian mobile number.</summary>
    [Fact]
    public async Task The_form_refuses_a_taken_e_mail_or_mobile_and_a_mobile_not_starting_6_to_9()
    {
        _host.Sql.Queries["SELECT TOP (1) CASE WHEN Email = @Email"] = args => FakeSql.Arg(args, "Email") == "taken@zed.test" ? ["E"]
            : FakeSql.Arg(args, "MobileNo") == "9000000001" ? ["M"] : [];
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        async Task<string?> Refused(object body) => await (await agency.PostAsJsonAsync("/api/staff/sub-users", body)).ProblemTitle();
        Assert.Equal("Please enter a valid 10 digit mobile number starting with 6, 7, 8 or 9.",
            await Refused(new { userName = "Ravi", email = "ravi@zed.test", mobileNo = "5876543210", permissions = new[] { "monitoring" } }));
        Assert.StartsWith("This e-mail address is already used",
            await Refused(new { userName = "Ravi", email = "taken@zed.test", permissions = new[] { "monitoring" } }));
        Assert.StartsWith("This mobile number is already used",
            await Refused(new { userName = "Ravi", email = "ravi@zed.test", mobileNo = "9000000001", permissions = new[] { "monitoring" } }));
        Assert.Equal("Please enter the name (up to 100 characters).", await Refused(new { email = "ravi@zed.test", permissions = new[] { "monitoring" } }));
        Assert.Equal("Please enter a valid e-mail address.", await Refused(new { userName = "Ravi", email = "ravi@", permissions = new[] { "monitoring" } }));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO dbo.V4SubUsers"));

        // Its own e-mail is not "another login's" when it is edited (the sub-user itself is left out).
        SubUser("AGENCY1S01", "AGENCY1", "monitoring");
        (await agency.PutAsJsonAsync("/api/staff/sub-users/AGENCY1S01", new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, isActive = false }))
            .EnsureSuccessStatusCode();
        Assert.Equal("AGENCY1S01", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT TOP (1) CASE WHEN Email")).Args, "ExceptUserId"));
    }

    /// <summary>2026-12-10: Block / Unblock keeps the states a sub-user had before its agency's own were enforced (nothing widens).</summary>
    [Fact]
    public async Task Editing_keeps_a_sub_users_saved_states_outside_the_agencys()
    {
        _host.Sql.Queries[SubUserScopeBounds.AgencyStatesSql] = _ => ["TELANGANA"];
        SubUser("AGENCY1S01", "AGENCY1", "monitoring", states: "29");
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        (await agency.PutAsJsonAsync("/api/staff/sub-users/AGENCY1S01",
            new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, isActive = false, states = new[] { "29" } })).EnsureSuccessStatusCode();
        Assert.Equal("29", FakeSql.Arg(Sql("UPDATE dbo.V4SubUsers SET ScopeStates").Last().Args, "ScopeStates"));
        Assert.Equal("Please select only the states shown.", await (await agency.PutAsJsonAsync("/api/staff/sub-users/AGENCY1S01",
            new { userName = "Ravi", email = "ravi@zed.test", permissions = new[] { "monitoring" }, states = new[] { "9" } })).ProblemTitle());
    }

    /// <summary>
    /// 2026-12-10 (the user: a sub-user saw every state): the agency's desktop allotment list (and the site / consultancy allotment and
    /// TAT lists, through the same ScopeFilter) shows a sub-user only the units of its states and levels.
    /// </summary>
    [Fact]
    public async Task An_agency_sub_users_allotment_list_shows_only_its_states_and_levels()
    {
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.ScopedUnits.StateUnitsSql] = _ =>
            [new { ZedId = "ZEDMSME000001", Activity = (string?)null, TwoDigitActivity = (string?)null }, new { ZedId = "ZEDMSME000003", Activity = (string?)null, TwoDigitActivity = (string?)null }];
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = "ZEDMSME000001", Certification = "Silver" }, new { ZedId = "ZEDMSME000002", Certification = "Silver" }, new { ZedId = "ZEDMSME000003", Certification = "Gold" }],
            [], []);
        SubUser("AGENCY1S01", "AGENCY1", "da-allotment", states: "28", levels: "Silver");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");
        var r = await client.GetAsync("/api/staff/assessment/da-allotment");
        r.EnsureSuccessStatusCode();
        var rows = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("rows").EnumerateArray()
            .Select(x => x.GetProperty("ZedId").GetString()).ToList();
        Assert.Equal(["ZEDMSME000001"], rows);   // 000002: another state; 000003: Gold

        // Its owner sees all of them.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var all = (await (await agency.GetAsync("/api/staff/assessment/da-allotment")).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("rows");
        Assert.Equal(3, all.GetArrayLength());

        // An out-of-scope unit by API: refused before the allotment runs.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot",
            new { zedId = "ZEDMSME000002", certification = "Silver", desktopAssessorId = "ASSESSOR1" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/reject",
            new { zedId = "ZEDMSME000003", certification = "Gold", reasonId = "R1" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA" || c.Name == "SP_ASSESSMENT_REJECT_UNIT_FOR_DA");
    }

    /// <summary>
    /// 2026-12-10: the legacy dashboard counts and summary count the whole portal (or the agency's allotments); a sub-user with
    /// its own states, sector or levels gets the scoped analytics figures instead, and the owner keeps the procedure's.
    /// </summary>
    [Fact]
    public async Task A_scoped_sub_users_dashboard_counts_stay_within_its_scope()
    {
        _host.Sql.Procs["SP_DASHBOARD_COUNTS_BY_FILTERS"] = _ => FakeSql.Sets([new { Total = 900, Bronze = 500, Silver = 300, Gold = 100 }]);
        _host.Sql.Procs["SP_DASHBOARD_GET_DETAILS"] = _ => FakeSql.Sets([new { BronzeTotal = 500, SilverTotal = 300, GoldTotal = 100 }]);
        _host.Sql.Procs["SP_V4_DASHBOARD_ANALYTICS"] = _ => FakeSql.Sets(
            [new { Registered = 12, Certified = 5, Bronze = 4, Silver = 1, Gold = 0 }], [], [], [], [], [], [], [], [],
            [new { BronzeTotal = 4, SilverTotal = 1 }], []);
        SubUser("AGENCY1S01", "AGENCY1", "reports", states: "28", levels: "Bronze,Silver");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");

        var counts = (await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/staff/dashboard/counts"));
        Assert.Equal((12, 4, 1, 0), (counts.GetProperty("total").GetInt32(), counts.GetProperty("bronze").GetInt32(),
            counts.GetProperty("silver").GetInt32(), counts.GetProperty("gold").GetInt32()));
        var summary = (await client.GetFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>("/api/staff/dashboard"))!;
        Assert.Equal(4, summary["BronzeTotal"].GetInt32());
        Assert.Equal(0, summary["GoldTotal"].GetInt32());
        var analytics = Assert.Single(_host.Sql.Calls.Where(c => c.Name == "SP_V4_DASHBOARD_ANALYTICS").Take(1));
        Assert.Equal(("28", "Bronze,Silver"), (FakeSql.Arg(analytics.Args, "ScopeStates"), FakeSql.Arg(analytics.Args, "ScopeLevels")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_DASHBOARD_COUNTS_BY_FILTERS");

        // The owner (no scope of its own): 2026-12-25, its own cases' counts too (the count procedure counts the whole portal), read
        // without the sub-user's scope.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(12, (await agency.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/staff/dashboard/counts")).GetProperty("total").GetInt32());
        Assert.Equal(4, (await agency.GetFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>("/api/staff/dashboard"))!["BronzeTotal"].GetInt32());
        var owner = _host.LastCall("SP_V4_DASHBOARD_ANALYTICS");
        Assert.Equal(("AGENCY1", null), (FakeSql.Arg(owner.Args, "UserId"), FakeSql.Arg(owner.Args, "ScopeStates")));
    }

    /// <summary>2026-12-10: an operation admin's bulk allotment allots only the units of its scope (the global check reads one ZED ID).</summary>
    [Fact]
    public async Task An_operation_admins_bulk_allotment_refuses_units_outside_its_states()
    {
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.ScopedUnits.StateUnitsSql] = _ => [new { ZedId = "ZEDMSME000001", Activity = (string?)null, TwoDigitActivity = (string?)null }];
        SubUser("MASTER1S01", "MASTER1", "allot", ownerRole: 7, states: "28");
        var (client, _) = await SignInSubUserAsync("MASTER1S01");
        var r = await client.PostAsJsonAsync("/api/staff/assessment/allot/bulk",
            new { units = new[] { new { zedId = "ZEDMSME000002", certification = "Silver" } }, agencyUserId = "AGENCY1" });
        r.EnsureSuccessStatusCode();
        var result = (await r.Content.ReadFromJsonAsync<Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.BulkAllotResponse>())!;
        Assert.Equal((0, 1), (result.Allotted, result.Refused));
        Assert.Equal("This assessment can no longer be allotted.", Assert.Single(result.Results).Message);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ALLOT_LIST" && FakeSql.Arg(c.Args, "ZedId") == "ZEDMSME000002");
    }

    /// <summary>2026-12-10: History names the sub-user on the lines its decision wrote (the procedures name the owner or nobody).</summary>
    [Fact]
    public async Task A_sub_users_decision_names_it_on_the_history_lines()
    {
        _host.Sql.Queries[Zed.Portal.Features.Staff.Monitoring.CaseHistory.LastIdSql] = _ => [(object)41L];
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = "ZEDMSME000001", Certification = "Bronze", Activity = (string?)null, TwoDigitActivity = (string?)null }],
            [], [new { UserId = "ASSESSOR1", UserName = "Asha" }]);
        // ASSESSOR1 is a Bronze assessor (Bronze at the desktop).
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.AssessorScope.OfUserSql] = _ => [new { UserId = "ASSESSOR1", AssessmentModes = (string?)null, AssessorType = "BronzeAssessor" }];
        SubUser("AGENCY1S01", "AGENCY1", "da-allotment");
        var (client, _) = await SignInSubUserAsync("AGENCY1S01");
        await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot", new { zedId = "ZEDMSME000001", certification = "Bronze", desktopAssessorId = "ASSESSOR1" });
        var append = _host.Sql.Calls.Where(c => c.Name.StartsWith("UPDATE dbo.MsmeHistory SET Descrip = LEFT(ISNULL(Descrip, '') + @By")).ToList();
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA");
        var a = Assert.Single(append);
        Assert.Equal(("41", "ZEDMSME000001", "AGENCY1S01"), (FakeSql.Arg(a.Args, "Since"), FakeSql.Arg(a.Args, "ZedId"), FakeSql.Arg(a.Args, "ActingUserId")));
        Assert.Equal(" - by sub-user Ravi AGENCY1S01 (AGENCY1S01) of Acme Assessors (AGENCY1)", FakeSql.Arg(a.Args, "By"));
        Assert.Contains("CHARINDEX(@ActingUserId", SubUserHistoryFilter.AppendSql);   // a line that names it already is left alone

        // A sub-user's refused decision, and the owner's own, add nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot",
            new { zedId = "ZEDMSME000001", certification = "Bronze", desktopAssessorId = "NOBODY" })).StatusCode);
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        await agency.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot", new { zedId = "ZEDMSME000001", certification = "Bronze", desktopAssessorId = "ASSESSOR1" });
        Assert.Equal(1, _host.Sql.Calls.Count(c => c.Name.StartsWith("UPDATE dbo.MsmeHistory SET Descrip = LEFT(ISNULL(Descrip, '') + @By")));
    }
}
