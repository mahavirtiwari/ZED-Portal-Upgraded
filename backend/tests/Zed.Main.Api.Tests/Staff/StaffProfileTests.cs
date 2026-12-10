using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Zed.Core.Http;
using Zed.Portal;
using Zed.Portal.Features.Staff.Profile;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): GET api/staff/profile/me, the signed-in
/// staff user's own profile (account, organisation, scope), on every portal, never another user's.
/// </summary>
public sealed class StaffProfileTests : IDisposable
{
    private const string Url = "/api/staff/profile/me";
    private readonly TestHost _host = new();

    public StaffProfileTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[StaffProfileController.AccountSql] = args => FakeSql.Arg(args, "UserId") switch
        {
            "ASSESSOR1" => [Account("ASSESSOR1", 3, createdBy: "ZEDAA0001")],
            "AGENCY1" => [Account("AGENCY1", 2, createdBy: "MASTER1")],
            "MASTER1" => [Account("MASTER1", 7, createdBy: null)],
            _ => [],
        };
        _host.Sql.Queries[StaffProfileController.AreasSql] = args => FakeSql.Arg(args, "UserId") switch
        {
            "ASSESSOR1" => [new { Kind = "S", Value = "Uttar Pradesh" }, new { Kind = "S", Value = "Delhi" }, new { Kind = "N", Value = "28" }],
            "AGENCY1" => [new { Kind = "S", Value = "Kerala" }],
            _ => [],
        };
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets([new { SectorCode = "28", SectorName = "Machinery and equipment" }]);
    }

    public void Dispose() => _host.Dispose();

    private static object Account(string id, int role, string? createdBy, string? pan = "abcde1234f") => new
    {
        UserId = id, UserName = id + " name", RoleId = role, IsActive = (bool?)true, Email = id.ToLowerInvariant() + "@zed.test",
        MobileNo = "9876543210", PanNo = pan, SpocName = role == 2 ? "Agency Spoc" : null, Address = "Plot 4", Pincode = "110092",
        CreatedDate = (DateTime?)new DateTime(2026, 11, 1, 10, 0, 0), CreatedBy = createdBy,
        DesktopVerification = (bool?)true, SiteVerification = (bool?)false, FinancialVerification = (bool?)null, SectorActivity = "Manufacturing",
        OrgUserId = createdBy, OrgName = createdBy is null ? null : "Mahavir Agency", OrgRoleId = createdBy is null ? null : (int?)2,
        OrgSpocName = createdBy is null ? null : "Org Spoc", OrgEmail = createdBy is null ? null : "org@zed.test", OrgMobileNo = createdBy is null ? null : "9123456780",
        PreviousSignIn = (DateTime?)new DateTime(2026, 12, 1, 9, 30, 0),
    };

    private List<string?> AccountQueryUsers() =>
        _host.Sql.Calls.Where(c => c.Name == StaffProfileController.AccountSql).Select(c => FakeSql.Arg(c.Args, "UserId")).ToList();

    [Fact]
    public async Task Signed_out_is_401()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task An_assessor_sees_its_own_id_contacts_in_full_its_agency_and_its_scope()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);

        Assert.Equal("ASSESSOR1", p.GetProperty("userId").GetString());
        Assert.Equal(3, p.GetProperty("roleId").GetInt32());
        Assert.Equal("main", p.GetProperty("portal").GetString());
        // Signed-in screen: nothing masked.
        Assert.Equal("assessor1@zed.test", p.GetProperty("email").GetString());
        Assert.Equal("9876543210", p.GetProperty("mobileNo").GetString());
        Assert.Equal("ABCDE1234F", p.GetProperty("panNo").GetString());
        Assert.True(p.GetProperty("isActive").GetBoolean());
        Assert.StartsWith("2026-12-01T09:30", p.GetProperty("previousSignIn").GetString());

        var org = p.GetProperty("organisation");
        Assert.Equal("ZEDAA0001", org.GetProperty("userId").GetString());
        Assert.Equal("Mahavir Agency", org.GetProperty("name").GetString());
        Assert.Equal("9123456780", org.GetProperty("mobileNo").GetString());

        var scope = p.GetProperty("assessor");
        Assert.Equal(["Delhi", "Uttar Pradesh"], scope.GetProperty("states").EnumerateArray().Select(s => s.GetString()).ToArray());
        var sector = Assert.Single(scope.GetProperty("nicSectors").EnumerateArray());
        Assert.Equal("28", sector.GetProperty("code").GetString());
        Assert.Equal("Machinery and equipment", sector.GetProperty("name").GetString());
        Assert.Equal("Manufacturing", scope.GetProperty("sectorActivity").GetString());
        Assert.NotEqual(JsonValueKind.Null, scope.GetProperty("levels").ValueKind);
        Assert.Equal(JsonValueKind.Null, p.GetProperty("agency").ValueKind);
    }

    [Fact]
    public async Task An_agency_sees_its_verification_types_levels_and_states_and_no_organisation()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);

        Assert.Equal("AGENCY1", p.GetProperty("userId").GetString());
        Assert.Equal("Agency Spoc", p.GetProperty("spocName").GetString());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("organisation").ValueKind);
        Assert.Equal(JsonValueKind.Null, p.GetProperty("assessor").ValueKind);
        var agency = p.GetProperty("agency");
        Assert.True(agency.GetProperty("desktopVerification").GetBoolean());
        Assert.False(agency.GetProperty("siteVerification").GetBoolean());
        Assert.False(agency.GetProperty("financialVerification").GetBoolean());
        Assert.Equal(["Kerala"], agency.GetProperty("states").EnumerateArray().Select(s => s.GetString()).ToArray());
        // Main: every enabled level, allowed unless disabled for it.
        var levels = agency.GetProperty("levels").EnumerateArray().ToList();
        Assert.Contains(levels, l => l.GetProperty("level").GetString() == "Bronze" && l.GetProperty("allowed").GetBoolean());
        Assert.Empty(agency.GetProperty("purchaseOrders").EnumerateArray());
    }

    [Fact]
    public async Task A_blank_pan_shows_the_expenditure_tax_details_pan_2026_12_05()
    {
        _host.Sql.Queries[StaffProfileController.AccountSql] = _ => [Account("AGENCY1", 2, "MASTER1", pan: " ")];
        _host.Sql.Queries[StaffProfileController.TaxPanSql] = args => FakeSql.Arg(args, "UserId") == "AGENCY1" ? ["pqrst6789k"] : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal("PQRST6789K", p.GetProperty("panNo").GetString());
    }

    [Fact]
    public async Task The_account_pan_wins_and_the_tax_pan_is_not_read()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal("ABCDE1234F", p.GetProperty("panNo").GetString());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffProfileController.TaxPanSql);
    }

    [Fact]
    public async Task Other_staff_get_their_account_without_organisation_or_scope()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);

        Assert.Equal("MASTER1", p.GetProperty("userId").GetString());
        Assert.Equal(7, p.GetProperty("roleId").GetInt32());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("organisation").ValueKind);
        Assert.Equal(JsonValueKind.Null, p.GetProperty("assessor").ValueKind);
        Assert.Equal(JsonValueKind.Null, p.GetProperty("agency").ValueKind);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffProfileController.AreasSql);
    }

    [Fact]
    public async Task Only_the_signed_in_user_is_read_whatever_the_request_names()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url + "?userId=AGENCY1&roleId=2");

        Assert.Equal("ASSESSOR1", p.GetProperty("userId").GetString());
        Assert.All(AccountQueryUsers(), u => Assert.Equal("ASSESSOR1", u));
        Assert.All(_host.Sql.Calls.Where(c => c.Name == StaffProfileController.AccountSql), c => Assert.Equal("3", FakeSql.Arg(c.Args, "RoleId")));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/profile/AGENCY1")).StatusCode);
    }

    [Fact]
    public async Task A_user_whose_row_is_gone_is_404()
    {
        _host.Sql.Queries[StaffProfileController.AccountSql] = _ => [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task Without_the_sign_ins_table_the_profile_is_shown_without_the_last_sign_in()
    {
        _host.Sql.Queries[StaffProfileController.AccountSql] = _ => throw new MissingTable();
        _host.Sql.Queries[StaffProfileController.AccountSqlWithoutSignIns] = _ => [Account("MASTER1", 7, null)];
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var p = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal("MASTER1", p.GetProperty("userId").GetString());
    }

    [Fact]
    public async Task A_sub_user_sees_its_own_login_and_the_account_it_works_for_whatever_screens_it_was_given()
    {
        var subRow = new
        {
            UserId = "MASTER1S01", OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ops", Email = "ops@zed.test", MobileNo = (string?)null,
            Permissions = "allot", IsActive = true, PasswordHash = Zed.Core.Security.PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = (string?)null,
        };
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            args => string.Equals(FakeSql.Arg(args, "UserId"), "MASTER1S01", StringComparison.OrdinalIgnoreCase) ? [subRow] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") == "MASTER1"
            ? FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "m@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);

        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "MASTER1S01", password = "Sub#Pass123" })).EnsureSuccessStatusCode();
        var p = await client.GetFromJsonAsync<JsonElement>(Url);
        // 2026-12-05 (Operation Admin audit): its own ID, name and e-mail (it saw the Master Admin's as its own), the owner beside them.
        Assert.Equal("MASTER1S01", p.GetProperty("userId").GetString());
        Assert.Equal("Ops", p.GetProperty("userName").GetString());
        Assert.Equal("ops@zed.test", p.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("mobileNo").ValueKind);
        Assert.Equal("MASTER1S01", p.GetProperty("actingUserId").GetString());
        Assert.Equal("Ops", p.GetProperty("actingUserName").GetString());
        Assert.Equal("MASTER1", p.GetProperty("ownerUserId").GetString());
        Assert.False(string.IsNullOrEmpty(p.GetProperty("ownerUserName").GetString()));
    }

    private sealed class MissingTable() : System.Data.Common.DbException("Invalid object name 'dbo.UserLoginsWeb'.");

    [Theory]
    [InlineData(PortalSystem.Main)]
    [InlineData(PortalSystem.Consultancy)]
    [InlineData(PortalSystem.Surveillance)]
    public void Every_portal_serves_the_profile(PortalSystem system)
    {
        var feature = new ControllerFeature();
        feature.Controllers.Add(typeof(StaffProfileController).GetTypeInfo());
        new PortalControllerFilter(system, typeof(PortalSetup).Assembly).PopulateFeature([], feature);
        Assert.Single(feature.Controllers);
    }
}
