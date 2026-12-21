using System.Net;
using System.Net.Http.Json;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Staff.Linkage;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (people / organisation linkage panel): who may use the side panel, "Find anyone" and the Organisation tree (the Master
/// Admin; an operation admin only with the "Agencies and their assessors" screen; never an agency or assessor), the operation
/// admin's agency scope, the incentive verification agencies kept out, and the linkage history. The statements themselves run on
/// real databases in <see cref="Zed.Main.Api.Tests.LinkageDbTests"/>.
/// </summary>
public sealed class LinkageTests : IDisposable
{
    private const string SubPassword = "Sub#Pass123";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, object> _subUsers = new(StringComparer.OrdinalIgnoreCase);

    private static object User(string id, string name, int role, string? createdBy = null, bool active = true, string? org = null) => new
    {
        UserId = id, UserName = name, RoleId = role, IsActive = active, Email = id.ToLowerInvariant() + "@zed.test", MobileNo = "9876543210",
        SpocName = (string?)null, Address = "Plot 1", Pincode = "110001", CreatedBy = createdBy, CreatedDate = new DateTime(2026, 1, 2),
        PanNo = "ABCDE1234F", SectorActivity = "Both", ReasonForRejection = (string?)null, OrganisationName = org,
    };

    private readonly Dictionary<string, object> _users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AGENCYA"] = User("AGENCYA", "Acme Assessors", 2, "MASTER1"),
        ["AGENCYB"] = User("AGENCYB", "Bharat Certifiers", 2, "MASTER1"),
        ["SCHEMEAG"] = User("SCHEMEAG", "Scheme Onsite Agency", 2, "MASTER1"),
        ["ZEDASA1"] = User("ZEDASA1", "Asha Rao", 3, "AGENCYA", org: "Acme Assessors"),
        ["ZEDASB1"] = User("ZEDASB1", "Bala Iyer", 3, "AGENCYB", org: "Bharat Certifiers"),
        ["ZEDASS1"] = User("ZEDASS1", "Scheme Officer", 3, "SCHEMEAG", org: "Scheme Onsite Agency"),
    };

    public LinkageTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            args => _subUsers.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var row) ? [row] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") switch
        {
            "MASTER1" => FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "master1@zed.test", MobileNo = "9999999999" }]),
            _ => FakeSql.Sets([]),
        };
        _host.Sql.Queries[IncentiveAgencies.IdsSql] = _ => [new { UserId = "SCHEMEAG" }];
        _host.Sql.Queries[LinkageSql.UserSql] = args => _users.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var u) ? [u] : [];
        _host.Sql.Queries[LinkageSql.SearchUsersSql] = _ => _users.Values;
        _host.Sql.Queries[LinkageSql.TreeSql] = _ => _users.Values;
        _host.Sql.Queries[LinkageSql.MembersSql] = args => _users.Values.Where(u => (string?)u.GetType().GetProperty("CreatedBy")!.GetValue(u) == FakeSql.Arg(args, "UserId"));
        _host.Sql.Queries[LinkageSql.SearchMsmesSql] = _ =>
        [
            new { ZedId = "ZEDM000001", PUnitName = "Delhi Unit", EmailId = "unit@zed.test", MobileNo = "9123456780", PStateName = "DELHI", PanNo = "AAAAA1111A" },
        ];
        _host.Sql.Queries[LinkageSql.OrganisationCasesSql] = _ =>
        [
            Case("ZEDM000001", "Silver", 8, "AGENCYA", site: "ZEDASA1"),
            Case("ZEDM000002", "Gold", 8, "AGENCYA", site: "ZEDASA1"),
            Case("ZEDM000003", "Bronze", 3, "AGENCYA", desktop: "ZEDASA1"),
            // A desktop-only level certified at 6 is not open.
            Case("ZEDM000004", "Bronze", 6, "AGENCYA", desktop: "ZEDASA1", daCertificate: "ZED/B/1"),
        ];
        _host.Sql.Queries[LinkageSql.PersonCasesSql(false)] = _ => [Case("ZEDM000001", "Silver", 8, "AGENCYA", site: "ZEDASA1")];
        _host.Sql.Queries[LinkageSql.NamesSql] = _ => _users.Values;
    }

    public void Dispose() => _host.Dispose();

    private static object Case(string zedId, string level, int status, string agency, string? desktop = null, string? site = null, string? daCertificate = null) => new
    {
        Id = zedId.GetHashCode(), ZedId = zedId, Certification = level, CertificationStatus = status, CertificationBodyUserId = agency,
        DesktopAssessorId = desktop, SiteAssessorId = site, CoAssessorId = (string?)null, AssessmentDate = (DateTime?)null,
        CertificationStatusDate = new DateTime(2026, 12, 1), DaCertificateNo = daCertificate, PUnitName = "Unit " + zedId, PStateName = "DELHI",
    };

    private void SubUser(string id, string permissions, string? agencies = null) =>
        _subUsers[id] = new
        {
            UserId = id, OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ravi " + id, Email = "ravi@zed.test", MobileNo = (string?)null,
            Permissions = permissions, IsActive = true, PasswordHash = PasswordStore.Hash(SubPassword), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = agencies,
        };

    private async Task<HttpClient> SignInSubUserAsync(string id)
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = id, password = SubPassword })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task The_master_admin_finds_people_organisations_and_units_but_not_incentive_agencies()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = (await master.GetFromJsonAsync<StaffLinkageController.SearchResponse>("/api/staff/linkage/search?q=asha"))!;
        Assert.False(r.TooShort);
        Assert.Contains(r.Hits, h => h is { Type: "person", Id: "ZEDASA1", Email: "zedasa1@zed.test", Mobile: "9876543210", Pan: "ABCDE1234F" }
                                     && h.Organisation == new StaffLinkageController.Ref("AGENCYA", "Acme Assessors"));
        Assert.Contains(r.Hits, h => h is { Type: "organisation", Id: "AGENCYB" });
        Assert.Contains(r.Hits, h => h is { Type: "msme", Id: "ZEDM000001", Name: "Delhi Unit", Pan: "AAAAA1111A" });
        Assert.DoesNotContain(r.Hits, h => h.Id is "SCHEMEAG" or "ZEDASS1");
        // The text is a LIKE pattern, its wildcards escaped.
        var call = _host.Sql.Calls.Last(c => c.Name == LinkageSql.SearchUsersSql);
        Assert.Equal("%asha%", FakeSql.Arg(call.Args, "Like"));
    }

    [Fact]
    public async Task A_short_search_reads_nothing()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = (await master.GetFromJsonAsync<StaffLinkageController.SearchResponse>("/api/staff/linkage/search?q=ab"))!;
        Assert.True(r.TooShort);
        Assert.Empty(r.Hits);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == LinkageSql.SearchUsersSql);
    }

    [Theory]
    [InlineData("AGENCY1")]
    [InlineData("ASSESSOR1")]
    [InlineData("ADMIN1")]
    public async Task Other_roles_are_refused(string userId)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, userId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/linkage/search?q=asha")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/linkage/tree")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/linkage/users/ZEDASA1")).StatusCode);
    }

    [Fact]
    public async Task An_operation_admin_needs_the_agencies_screen()
    {
        SubUser("OPSMON", "monitoring");
        SubUser("OPSUSERS", "users");
        var monitoring = await SignInSubUserAsync("OPSMON");
        Assert.Equal(HttpStatusCode.Forbidden, (await monitoring.GetAsync("/api/staff/linkage/search?q=asha")).StatusCode);
        var users = await SignInSubUserAsync("OPSUSERS");
        Assert.Equal(HttpStatusCode.OK, (await users.GetAsync("/api/staff/linkage/search?q=asha")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await users.GetAsync("/api/staff/linkage/tree")).StatusCode);
        Assert.True(SubUserPermissions.Covers(SubUserPermissions.For((int)UserRole.MasterAdmin, [], PortalSystem.Surveillance).Where(p => p.Key == "users"), "/api/staff/linkage/users/X"));
    }

    [Fact]
    public async Task An_operation_admin_limited_to_agencies_sees_only_theirs()
    {
        SubUser("OPSA", "users", agencies: "AGENCYA");
        var client = await SignInSubUserAsync("OPSA");
        var r = (await client.GetFromJsonAsync<StaffLinkageController.SearchResponse>("/api/staff/linkage/search?q=zedas"))!;
        Assert.Contains(r.Hits, h => h.Id == "ZEDASA1");
        Assert.DoesNotContain(r.Hits, h => h.Id is "ZEDASB1" or "AGENCYB");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/linkage/users/ZEDASB1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/linkage/users/AGENCYB")).StatusCode);
        var tree = (await client.GetFromJsonAsync<StaffLinkageController.TreeResponse>("/api/staff/linkage/tree"))!;
        Assert.Equal(["AGENCYA"], tree.Organisations.Select(o => o.Id));
        Assert.Empty(tree.Unlinked);
    }

    [Fact]
    public async Task An_organisation_lists_its_people_and_its_open_cases_by_status()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var view = (await master.GetFromJsonAsync<StaffLinkageController.UserView>("/api/staff/linkage/users/AGENCYA"))!;
        Assert.Equal("organisation", view.Kind);
        Assert.Equal(["ZEDASA1"], view.Members.Select(m => m.Id));
        Assert.Equal(3, view.OpenCases);
        Assert.Equal([(3, 1), (8, 2)], view.ByStatus.Select(s => (s.Status, s.Cases)));
        // 2026-12-08 (STATUS-NAMESv2): named by the case's flow (Silver: Desktop + Onsite).
        Assert.Equal("SA scheduled", view.ByStatus.Single(s => s.Status == 8).Name);
        Assert.Equal("9876543210", view.Mobile);

        var person = (await master.GetFromJsonAsync<StaffLinkageController.UserView>("/api/staff/linkage/users/ZEDASA1"))!;
        Assert.Equal("person", person.Kind);
        Assert.Equal(new StaffLinkageController.Ref("AGENCYA", "Acme Assessors"), person.Organisation);
        var c = Assert.Single(person.Cases);
        Assert.Equal(new StaffLinkageController.PersonRef("ZEDASA1", "Asha Rao", "Lead"), Assert.Single(c.People));
        Assert.Equal(new StaffLinkageController.Ref("AGENCYA", "Acme Assessors"), c.Organisation);

        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/linkage/users/SCHEMEAG")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/linkage/users/ZEDASS1")).StatusCode);
    }

    [Fact]
    public async Task An_organisation_sends_each_status_with_its_five_newest_cases()
    {
        // 2026-12-22 (approved "Open cases by status" redesign): counts per status plus at most 5 newest cases each (rows come newest first).
        _host.Sql.Queries[LinkageSql.OrganisationCasesSql] = _ =>
            Enumerable.Range(1, 7).Select(i => Case($"ZEDM00010{i}", "Silver", 8, "AGENCYA", site: "ZEDASA1"))
                .Append(Case("ZEDM000201", "Silver", 3, "AGENCYA", desktop: "ZEDASA1")).ToList();
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var view = (await master.GetFromJsonAsync<StaffLinkageController.UserView>("/api/staff/linkage/users/AGENCYA"))!;
        Assert.Equal(8, view.OpenCases);
        var scheduled = view.ByStatus.Single(s => s.Status == 8);
        Assert.Equal(7, scheduled.Cases);
        Assert.Equal(["ZEDM000101", "ZEDM000102", "ZEDM000103", "ZEDM000104", "ZEDM000105"], scheduled.Latest!.Select(c => c.ZedId));
        Assert.Equal(new StaffLinkageController.PersonRef("ZEDASA1", "Asha Rao", "Lead"), Assert.Single(scheduled.Latest![0].People));
        Assert.Equal(["ZEDM000201"], view.ByStatus.Single(s => s.Status == 3).Latest!.Select(c => c.ZedId));
        // The older Cases list carries the same cases.
        Assert.Equal(6, view.Cases.Count);
    }

    [Fact]
    public async Task Find_a_case_searches_the_organisations_open_cases_within_the_panels_scope()
    {
        _host.Sql.Queries[LinkageSql.OrganisationCaseSearchSql] = args => FakeSql.Arg(args, "UserId") == "AGENCYA"
            ? Enumerable.Range(1, 12).Select(i => Case($"ZEDM0003{i:00}", "Silver", 8, "AGENCYA", site: "ZEDASA1"))
                .Prepend(Case("ZEDM000399", "Silver", 16, "AGENCYA"))
                .Prepend(Case("ZEDM000398", "Bronze", 6, "AGENCYA", daCertificate: "ZED/B/2")).ToList()
            : [Case("ZEDM000401", "Gold", 8, "AGENCYB")];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = (await master.GetFromJsonAsync<StaffLinkageController.CaseSearchResponse>("/api/staff/linkage/users/AGENCYA/cases?q=unit%20z"))!;
        Assert.False(r.TooShort);
        Assert.Equal(StaffLinkageController.CaseSearchShown, r.Cases.Count);
        Assert.All(r.Cases, c => Assert.True(c.Open));
        Assert.DoesNotContain(r.Cases, c => c.ZedId is "ZEDM000399" or "ZEDM000398");
        Assert.Equal("%unit z%", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == LinkageSql.OrganisationCaseSearchSql).Args, "Like"));

        var calls = _host.Sql.Calls.Count(c => c.Name == LinkageSql.OrganisationCaseSearchSql);
        var shortOne = (await master.GetFromJsonAsync<StaffLinkageController.CaseSearchResponse>("/api/staff/linkage/users/AGENCYA/cases?q=ze"))!;
        Assert.True(shortOne.TooShort);
        Assert.Equal(calls, _host.Sql.Calls.Count(c => c.Name == LinkageSql.OrganisationCaseSearchSql));
        // Organisations only, never an incentive verification agency.
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/linkage/users/ZEDASA1/cases?q=zedm")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/linkage/users/SCHEMEAG/cases?q=zedm")).StatusCode);

        // An operation admin limited to AGENCYA: not another agency's cases.
        SubUser("OPSA", "users", agencies: "AGENCYA");
        var scoped = await SignInSubUserAsync("OPSA");
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync("/api/staff/linkage/users/AGENCYB/cases?q=zedm")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scoped.GetAsync("/api/staff/linkage/users/AGENCYA/cases?q=zedm")).StatusCode);
        // Other roles are refused.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/linkage/users/AGENCYA/cases?q=zedm")).StatusCode);
    }

    [Fact]
    public async Task An_organisation_shows_its_workload_and_all_states_as_one()
    {
        // 2026-12-10 (agency panel redesign, approved): the Workload strip and "All states (n)".
        _host.Sql.Queries[LinkageSql.AllottedFromTableSql] = args => FakeSql.Arg(args, "UserId") == "AGENCYA" ? [new { UserId = (string?)null, Cases = 4 }] : [];
        _host.Sql.Queries[LinkageSql.LapsesSql] = _ => [new { UserId = (string?)null, Cases = 2 }];
        _host.Sql.Queries[LinkageSql.StateNamesSql] = _ => [new { Value = "DELHI" }, new { Value = "GOA" }];
        _host.Sql.Queries[LinkageSql.AreasSql] = _ =>
        [
            new { UserId = "AGENCYA", Kind = "S", Value = "Delhi", Name = (string?)null },
            new { UserId = "AGENCYA", Kind = "S", Value = "GOA", Name = (string?)null },
            new { UserId = "ZEDASA1", Kind = "S", Value = "DELHI", Name = (string?)null },
        ];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");

        var view = (await master.GetFromJsonAsync<StaffLinkageController.UserView>("/api/staff/linkage/users/AGENCYA"))!;
        Assert.True(view.AllStates);
        var w = Assert.IsType<StaffLinkageController.WorkloadView>(view.Workload);
        Assert.Equal(3, w.OpenCases);
        Assert.Equal(4, w.AllottedThisMonth);
        Assert.Equal(2, w.Lapses);

        var person = (await master.GetFromJsonAsync<StaffLinkageController.UserView>("/api/staff/linkage/users/ZEDASA1"))!;
        Assert.False(person.AllStates);
        Assert.Null(person.Workload);
    }

    [Fact]
    public async Task The_tree_groups_people_under_their_organisation()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var tree = (await master.GetFromJsonAsync<StaffLinkageController.TreeResponse>("/api/staff/linkage/tree"))!;
        Assert.Equal(["AGENCYA", "AGENCYB"], tree.Organisations.Select(o => o.Id));
        Assert.Equal(["ZEDASA1"], tree.Organisations[0].Members.Select(m => m.Id));
        Assert.Equal(["ZEDASB1"], tree.Organisations[1].Members.Select(m => m.Id));
        Assert.Empty(tree.Unlinked);
    }

    [Fact]
    public void The_linkage_history_keeps_creation_blocks_and_link_edits_only()
    {
        var edit = AccountChanges.ToJson([new AccountChange("mobile", "1", "2"), new AccountChange("states", Added: ["GOA"])]);
        var mobileOnly = AccountChanges.ToJson([new AccountChange("mobile", "1", "2")]);
        var list = StaffLinkageController.LinkHistory(
        [
            new UserBlockHistory.Entry(UserBlockHistory.Edited, null, "AGENCYA", 2, new DateTime(2026, 12, 3), Details: edit),
            new UserBlockHistory.Entry(UserBlockHistory.Edited, null, "AGENCYA", 2, new DateTime(2026, 12, 2), Details: mobileOnly),
            new UserBlockHistory.Entry(UserBlockHistory.PasswordLink, null, "MASTER1", 7, new DateTime(2026, 12, 1)),
            new UserBlockHistory.Entry(UserBlockHistory.Blocked, "Left", "AGENCYA", 2, new DateTime(2026, 11, 30)),
            new UserBlockHistory.Entry(UserBlockHistory.Created, null, "AGENCYA", 2, new DateTime(2026, 11, 1)),
        ]);
        Assert.Equal([UserBlockHistory.Edited, UserBlockHistory.Blocked, UserBlockHistory.Created], list.Select(e => e.Action));
        Assert.Equal(["states"], AccountChanges.FromJson(list[0].Details)!.Select(c => c.Field));
    }

    [Fact]
    public void Search_wildcards_are_escaped()
    {
        Assert.Equal("%50\\%\\_a\\[b%", LinkageSql.Like("50%_a[b"));
        Assert.Equal("%a\\\\b%", LinkageSql.Like("a\\b"));
    }

    [Fact]
    public void Open_counts_treat_a_main_case_with_its_certificate_at_status_6_as_done()
    {
        // As the case lists (StaffLinkageController.IsOpen): main and surveillance, not consultancy.
        Assert.Contains("C.CertificationStatus = 6 AND ISNULL(C.DaCertificateNo, '') <> ''", LinkageSql.OpenCountsSql(consultancy: false));
        Assert.DoesNotContain("DaCertificateNo", LinkageSql.OpenCountsSql(consultancy: true));
    }
}
