using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Search;
using Zed.Portal.Features.Staff.SubUsers;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-10 (the user: "search with email ID … only in master admin and operation admin logins and in dashboard logins … not in
/// consultant organization, assessment agency, consultant, assessor logins"): the staff lists' "E-mail ID" search.
/// </summary>
public sealed class UnitEmailSearchTests : IDisposable
{
    private readonly TestHost _host = new();

    public UnitEmailSearchTests()
    {
        DashboardStaffLogin.Register(_host);
        // The units whose registered e-mail contains the text: ZEDM000001 only.
        _host.Sql.Queries[UnitEmailSearch.Sql] = args =>
            FakeSql.Arg(args, "Pattern") == "%rahul@acme%" ? [new { ZedId = "ZEDM000001 " }] : [];
    }

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("MASTER1")]
    [InlineData("SUPER1")]
    [InlineData("CFB1")]
    [InlineData("QC1")]
    [InlineData("MINISTRY1")]
    [InlineData("STATE1")]
    [InlineData("ADMIN1")]
    public async Task The_allowed_logins_find_the_units_of_an_email(string userId)
    {
        var client = await _host.SignInAsync(userId);
        var ids = await client.GetFromJsonAsync<string[]>("/api/staff/unit-email-search?q=%20Rahul@Acme%20");
        Assert.Equal(["ZEDM000001"], ids!);
    }

    [Theory]
    [InlineData("AGENCY1")]
    [InlineData("ASSESSOR1")]
    public async Task Agencies_and_assessors_are_refused_the_lookup(string userId)
    {
        var client = await _host.SignInAsync(userId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/unit-email-search?q=rahul@acme")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == UnitEmailSearch.Sql);
    }

    [Fact]
    public async Task A_short_text_looks_nothing_up()
    {
        var client = await _host.SignInAsync("MASTER1");
        Assert.Empty((await client.GetFromJsonAsync<string[]>("/api/staff/unit-email-search?q=ra"))!);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == UnitEmailSearch.Sql);
    }

    [Fact]
    public void The_pattern_is_contains_lower_case_with_wildcards_escaped()
    {
        Assert.Equal("%rahul@acme.in%", UnitEmailSearch.Pattern("  Rahul@ACME.in "));
        Assert.Equal(@"%a\_b\%c\[d%", UnitEmailSearch.Pattern("A_b%c[d"));
    }

    [Fact]
    public void A_rejected_copy_matches_by_its_own_zed_id()
    {
        var units = new HashSet<string>(["ZEDM000001"], StringComparer.OrdinalIgnoreCase);
        Assert.True(UnitEmailSearch.Matches(units, "zedm000001"));
        Assert.True(UnitEmailSearch.Matches(units, "ZEDM000001_R_4"));
        Assert.False(UnitEmailSearch.Matches(units, "ZEDM0000010"));
    }

    [Fact]
    public void Operation_admins_and_limited_dashboard_admins_may_call_the_lookup()
    {
        Assert.True(SubUserPermissions.AlwaysReadable("GET", "/api/staff/unit-email-search"));
        var dashboardAdmin = new ZedUser("SUPER1", "Super", (int)UserRole.SuperAdmin, null, null, null, null, Screens: "main:dash-registered");
        Assert.True(DashboardScreens.Allows(dashboardAdmin, PortalSystem.Main, "/api/staff/unit-email-search"));
    }

    private void CompletedRows() =>
        _host.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { ZedId = "ZEDM000001", Certification = "Bronze", PUnitName = "Acme", CertificationStatus = 6 },
            new { ZedId = "ZEDM000002", Certification = "Bronze", PUnitName = "Rahul Acme Works", CertificationStatus = 6 },
        ]);

    [Fact]
    public async Task The_master_admin_finds_a_completed_record_by_email()
    {
        CompletedRows();
        var client = await _host.SignInAsync("MASTER1");
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?searchBy=Email&search=rahul@acme");
        var rows = json.GetProperty("rows");
        Assert.Equal(1, json.GetProperty("totalCount").GetInt32());
        Assert.Equal("ZEDM000001", rows[0].GetProperty("ZedId").GetString());
        // The paginated procedure cannot search by e-mail.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_GET_LIST_PAGINATION");
    }

    [Theory]
    [InlineData("AGENCY1")]
    [InlineData("ASSESSOR1")]
    public async Task Agencies_and_assessors_are_refused_the_email_search_on_the_lists(string userId)
    {
        CompletedRows();
        var client = await _host.SignInAsync(userId);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?searchBy=Email&search=rahul@acme")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/rejected?searchBy=Email&search=rahul@acme")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed/counts?searchBy=Email&search=rahul@acme")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == UnitEmailSearch.Sql);
    }

    [Fact]
    public async Task The_dashboard_admin_finds_a_registered_unit_by_email()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = args => FakeSql.Arg(args, "ZedId") == "ZEDM000001"
            ? FakeSql.Sets([new { ZedId = "ZEDM000001", PUnitName = "Acme" }, new { ZedId = "ZEDM0000011", PUnitName = "Other" }],
                [new { TotalCounts = 2 }])
            : FakeSql.Sets([], [new { TotalCounts = 0 }]);
        var client = await _host.SignInAsync("SUPER1");
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?searchBy=Email&search=Rahul@Acme");
        Assert.Equal(1, json.GetProperty("totalCounts").GetInt32());
        Assert.Equal("ZEDM000001", json.GetProperty("rows")[0].GetProperty("ZedId").GetString());
        Assert.Equal("Zed Id", FakeSql.Arg(_host.LastCall("SP_DASHBOARD_REGISTERED_MSME").Args, "Status"));
    }
}
