using System.Net.Http.Json;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Quality;
using Zed.Portal.Features.Staff.SubUsers;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-22 (the user, on Quality Observations: the listed case's assessment details; operation admins and agencies too; an assessor
/// while its case is open, never once completed): the details pages each case of the list links to, per login.
/// </summary>
public sealed class QualityCaseLinksTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/quality-observations";
    private const string SubUserSql = "SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId";
    private readonly TestHost _host = new();
    private readonly List<object> _rows = [];
    private Dictionary<string, object?> _record = Record(15, "DesktopOnsite");
    private readonly List<object> _ownSubmits = [];

    public QualityCaseLinksTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed ? [_record] : [];
        _host.Sql.Queries[QualityObservations.UnitSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.AllSql] = _ => _rows;
        _host.Sql.Queries[AssessmentResultsController.OwnSurveillanceSubmitsSql] = _ => _ownSubmits;
        // One observation about the lead assessor's work, raised to AGENCY1.
        _rows.Add(new QualityObservations.Row
        {
            Id = 101, ZedId = Zed, Certification = "Silver", AssessmentType = QualityObservations.ObservationType, Text = "Photo unclear",
            At = DateTime.Now.AddHours(-2), QoStatus = "Open", QoSeverity = "Major", QoCategory = "Evidence", QoAbout = "Lead",
            QoAboutUserId = "ASSESSOR1", QoAgencyId = "AGENCY1", QoBy = "MASTER1",
        });
    }

    public void Dispose() => _host.Dispose();

    private static Dictionary<string, object?> Record(int status, string? flow, string desktop = "ASSESSOR9", string lead = "ASSESSOR1",
        string co = "ASSESSOR2", string agency = "AGENCY1") => new()
    {
        ["ZedId"] = Zed, ["Certification"] = "Silver", ["CertificationStatus"] = status, ["NcCount"] = 0, ["CertificationBodyUserId"] = agency,
        ["DesktopAssessorId"] = desktop, ["SiteAssessorId"] = lead, ["CoAssessorId"] = co, ["AssessmentFlow"] = flow,
    };

    private async Task<string[]> LinksOf(HttpClient client)
    {
        var list = (await client.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!;
        Assert.NotNull(list.Cases);
        return list.Cases!.TryGetValue($"{Zed}|Silver", out var c) ? [.. c.Links.Select(l => $"{l.Kind} {l.Route}")] : [];
    }

    private static readonly string Desktop = $"Desktop /staff/assessment/da-details/{Zed}/Silver";
    private static readonly string Site = $"Site /staff/assessment/sa-details/{Zed}/Silver";

    [Fact]
    public async Task The_master_admin_gets_the_desktop_and_site_details_of_a_case_with_both_parts()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal([Desktop, Site], await LinksOf(master));
        var list = (await master.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!;
        Assert.Equal(("DesktopOnsite", 15), (list.Cases![$"{Zed}|Silver"].Flow, list.Cases[$"{Zed}|Silver"].Status));

        // Before the visit: the desktop details only; a desktop-only case never the site page; a remote-only case only the site page.
        _record = Record(3, "DesktopOnsite");
        Assert.Equal([Desktop], await LinksOf(master));
        _record = Record(6, "Desktop");
        Assert.Equal([Desktop], await LinksOf(master));
        _record = Record(9, "Remote");
        Assert.Equal([Site], await LinksOf(master));
    }

    [Fact]
    public async Task An_agency_gets_the_links_of_its_own_cases_only()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal([Desktop, Site], await LinksOf(agency));
        // Re-allotted to another agency since the observation: the old agency may no longer open the details.
        _record = Record(15, "DesktopOnsite", agency: "AGENCY2");
        Assert.Empty(await LinksOf(agency));
    }

    [Fact]
    public async Task An_assessor_gets_the_details_while_its_part_is_open_and_none_once_completed()
    {
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        // Lead assessor, the visit final-submitted to the agency (15): on its Completed list, no details.
        Assert.Empty(await LinksOf(assessor));
        _record = Record(16, "DesktopOnsite");
        Assert.Empty(await LinksOf(assessor));
        // The visit open (in progress, submitted, its NC round): the site details only (it is not the desktop assessor).
        foreach (var status in new[] { 8, 9, 13, 14 })
        {
            _record = Record(status, "DesktopOnsite");
            Assert.Equal([Site], await LinksOf(assessor));
        }
        // Desktop assessor: while the desktop verification or its NC is open; not after its final submit.
        _record = Record(4, "DesktopOnsite", desktop: "ASSESSOR1", lead: "LEAD9");
        Assert.Equal([Desktop], await LinksOf(assessor));
        _record = Record(5, "DesktopOnsite", desktop: "ASSESSOR1", lead: "LEAD9");
        Assert.Empty(await LinksOf(assessor));
        // Co-assessor: open until its own final submit in the app (again in the site NC round).
        _record = Record(13, "DesktopOnsite", lead: "LEAD9", co: "ASSESSOR1");
        Assert.Equal([Site], await LinksOf(assessor));
        _ownSubmits.Add(new { ZedId = Zed, Certification = "Silver" });
        Assert.Empty(await LinksOf(assessor));
        _record = Record(14, "DesktopOnsite", lead: "LEAD9", co: "ASSESSOR1");
        Assert.Equal([Site], await LinksOf(assessor));
    }

    [Fact]
    public async Task An_operation_admin_gets_the_links_only_with_a_tick_that_opens_the_details()
    {
        var sub = await SubUserAsync("MASTER1S01", "quality-observations");
        Assert.Empty(await LinksOf(sub));
        var withMonitoring = await SubUserAsync("MASTER1S02", "quality-observations,monitoring");
        Assert.Equal([Desktop, Site], await LinksOf(withMonitoring));
    }

    private async Task<HttpClient> SubUserAsync(string id, string permissions)
    {
        var row = new
        {
            UserId = id, OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ops", Email = "ops@zed.test", MobileNo = (string?)null,
            Permissions = permissions, IsActive = true, PasswordHash = PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = (string?)null,
        };
        var previous = _host.Sql.Queries.GetValueOrDefault(SubUserSql);
        _host.Sql.Queries[SubUserSql] = args => string.Equals(FakeSql.Arg(args, "UserId"), id, StringComparison.OrdinalIgnoreCase) ? [row]
            : previous?.Invoke(args) ?? [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") == "MASTER1"
            ? FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "m@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = id, password = "Sub#Pass123" })).EnsureSuccessStatusCode();
        return client;
    }

    // ------------------------------------------------------------------ the rule itself

    private static CertificationRecord Rec(int status, string? flow = "DesktopOnsite", string? surveillanceFlow = null) => new()
    {
        ZedId = Zed, Certification = "Silver", CertificationStatus = status, CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASSESSOR9",
        SiteAssessorId = "ASSESSOR1", CoAssessorId = "ASSESSOR2,ASSESSOR3", AssessmentFlow = surveillanceFlow ?? flow,
    };

    private static ZedUser User(int role, string id = "X") => new(id, id, role, null, null, null, null);

    private static string[] Kinds(PortalSystem system, ZedUser user, CertificationRecord r, string flow, bool coSubmitted = false) =>
        [.. QualityCaseLinks.For(system, user, r, "Silver", flow, coSubmitted, _ => true).Select(l => l.Kind)];

    [Fact]
    public void Consultancy_links_the_milestone_page_for_the_zed_team_and_the_organisation_but_not_the_consultant()
    {
        var r = Rec(9);
        Assert.Equal(["Milestone"], Kinds(PortalSystem.Consultancy, User(7), r, ""));
        Assert.Equal(["Milestone"], Kinds(PortalSystem.Consultancy, User(2, "AGENCY1"), r, ""));
        Assert.Empty(Kinds(PortalSystem.Consultancy, User(3, "ASSESSOR1"), r, ""));
        Assert.Equal($"/staff/consultancy/milestones/{Zed}/Silver",
            QualityCaseLinks.For(PortalSystem.Consultancy, User(7), r, "Silver", "", false, _ => true).Single().Route);
    }

    [Fact]
    public void Surveillance_rounds_link_by_their_own_steps()
    {
        Assert.Equal(["Site"], Kinds(PortalSystem.Surveillance, User(7), Rec(9, surveillanceFlow: "Onsite"), "Onsite"));
        Assert.Equal(["Desktop"], Kinds(PortalSystem.Surveillance, User(7), Rec(3, surveillanceFlow: "Desktop"), "Desktop"));
    }

    [Fact]
    public void Other_logins_and_a_refused_api_get_no_link()
    {
        Assert.Empty(Kinds(PortalSystem.Main, User(10), Rec(15), "DesktopOnsite"));   // super admin: not on this page
        Assert.Empty(Kinds(PortalSystem.Main, User(2, "AGENCY2"), Rec(15), "DesktopOnsite"));
        Assert.Empty(Kinds(PortalSystem.Main, User(3, "SOMEONE"), Rec(9), "DesktopOnsite"));
        Assert.Empty(QualityCaseLinks.For(PortalSystem.Main, User(7), Rec(15), "Silver", "DesktopOnsite", false, _ => false));
        // A co-assessor among several, its site part open; a rejected copy (99) is past the visit.
        Assert.Equal(["Site"], Kinds(PortalSystem.Main, User(3, "ASSESSOR3"), Rec(9), "DesktopOnsite"));
        Assert.Equal(["Desktop"], Kinds(PortalSystem.Main, User(7), Rec(99), "DesktopOnsite"));
    }

    [Fact]
    public void A_sub_users_filter_follows_its_ticks()
    {
        var sub = new ZedUser("MASTER1", "Master", 7, null, null, null, null, ActingUserId: "MASTER1S01");
        var onlyQo = QualityCaseLinks.ApiFilter(sub, "quality-observations", PortalSystem.Main);
        Assert.False(onlyQo($"/api/staff/assessment/da/{Zed}/Silver"));
        var results = QualityCaseLinks.ApiFilter(sub, "quality-observations,results", PortalSystem.Main);
        Assert.True(results($"/api/staff/assessment/da/{Zed}/Silver"));
        Assert.True(results($"/api/staff/site-review/{Zed}/Silver"));
        Assert.True(QualityCaseLinks.ApiFilter(User(7), null, PortalSystem.Main)("/anything"));
        Assert.Contains(SubUserPermissions.Catalogue, p => p.Key == "results");
    }
}
