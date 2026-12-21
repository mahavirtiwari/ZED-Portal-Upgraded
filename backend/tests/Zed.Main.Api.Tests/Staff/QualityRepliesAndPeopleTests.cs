using System.Net;
using System.Net.Http.Json;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Quality;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-22 (the user): "Sub-users of any assessment agency or consultant organization cannot reply. Only the main agency…" and "inside
/// panel, please also add name of assessment agency and assessors".
/// </summary>
public sealed class QualityRepliesAndPeopleTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/quality-observations";
    private const string SubUserSql = "SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId";
    private readonly TestHost _host = new();
    private readonly List<QualityObservations.Row> _rows = [];
    private string _flow = "DesktopOnsite";

    public QualityRepliesAndPeopleTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 9, NcCount = 0, CertificationBodyUserId = "AGENCY1",
                DesktopAssessorId = "ASSESSOR9", SiteAssessorId = "ASSESSOR1", CoAssessorId = "ASSESSOR2,ASSESSOR3", AssessmentFlow = _flow }]
            : [];
        _host.Sql.Queries[QualityObservations.UnitSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.AllSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.OneSql] = args => _rows.Where(r => r.Id.ToString() == FakeSql.Arg(args, "Id"));
        _host.Sql.Queries[QualityObservations.InsertSql] = _ => [999L];
        _host.Sql.Queries[QualityObservations.NamesSql] = _ =>
        [
            new { UserId = "AGENCY1", UserName = "Acme Assessors", Email = "a@zed.test" }, new { UserId = "ASSESSOR1", UserName = "R Sharma", Email = (string?)null },
            new { UserId = "ASSESSOR9", UserName = "D Verma", Email = (string?)null }, new { UserId = "ASSESSOR2", UserName = "K Iyer", Email = (string?)null },
        ];
        _rows.Add(Obs(101, "ASSESSOR1", "Lead"));
        _rows.Add(Obs(102, "ASSESSOR9", "Desktop"));
    }

    public void Dispose() => _host.Dispose();

    private static QualityObservations.Row Obs(long id, string about, string part) => new()
    {
        Id = id, ZedId = Zed, Certification = "Silver", AssessmentType = QualityObservations.ObservationType, Text = "Photo unclear",
        At = DateTime.Now.AddHours(-2), QoStatus = "Open", QoSeverity = "Major", QoCategory = "Evidence", QoAbout = part,
        QoAboutUserId = about, QoAgencyId = "AGENCY1", QoBy = "MASTER1",
    };

    private bool Replied(long id) => _host.Sql.Calls.Any(c => c.Name == QualityObservations.StatusSql && FakeSql.Arg(c.Args, "Id") == id.ToString());

    private async Task<HttpClient> AgencySubUserAsync()
    {
        var row = new
        {
            UserId = "AGENCY1S01", OwnerUserId = "AGENCY1", OwnerRoleId = 2, UserName = "Haryana Sub-User", Email = "sub@zed.test", MobileNo = (string?)null,
            Permissions = "monitoring", IsActive = true, PasswordHash = PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "AGENCY1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = (string?)null,
        };
        _host.Sql.Queries[SubUserSql] = args => string.Equals(FakeSql.Arg(args, "UserId"), "AGENCY1S01", StringComparison.OrdinalIgnoreCase) ? [row] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") == "AGENCY1"
            ? FakeSql.Sets([new { UserId = "AGENCY1", UserName = "Acme Assessors", RoleId = 2, IsActive = true, Email = "a@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "AGENCY1S01", password = "Sub#Pass123" })).EnsureSuccessStatusCode();
        return client;
    }

    [Fact]
    public async Task The_agencys_own_login_replies()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.True((await agency.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!.CanRespond);
        Assert.True((await agency.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!.CanRespond);
        (await agency.PostAsJsonAsync($"{Base}/items/101/respond", new { text = "Photo replaced." })).EnsureSuccessStatusCode();
        Assert.True(Replied(101));
    }

    [Fact]
    public async Task An_agency_sub_user_reads_only_and_its_reply_is_refused()
    {
        var sub = await AgencySubUserAsync();
        var unit = (await sub.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.False(unit.CanRespond);
        Assert.Equal(2, unit.Items.Count);
        Assert.False((await sub.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!.CanRespond);
        var r = await sub.PostAsJsonAsync($"{Base}/items/101/respond", new { text = "Photo replaced." });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(QualityObservationsController.SubUserNoReply, await r.ProblemTitle());
        Assert.False(Replied(101));
    }

    [Fact]
    public async Task Assessors_and_another_agency_cannot_reply()
    {
        // The assessor the observation is about reads it (its agency replies), as approved 2026-12-14.
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var mine = (await assessor.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.False(mine.CanRespond);
        Assert.Equal([101L], mine.Items.Select(o => o.Id));
        Assert.False((await assessor.PostAsJsonAsync($"{Base}/items/101/respond", new { text = "x" })).IsSuccessStatusCode);
        // Another assessor's observation: not listed for it, and no reply either.
        Assert.False((await assessor.PostAsJsonAsync($"{Base}/items/102/respond", new { text = "x" })).IsSuccessStatusCode);
        var other = await UsersMastersLogin.SignInAsync(_host, "AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"{Base}/items/101/respond", new { text = "x" })).StatusCode);
        Assert.False(Replied(101) || Replied(102));
    }

    private static string[] Parts(QualityObservationsController.UnitView v) =>
        [.. v.People!.Assessors.Select(p => $"{p.Part} {p.UserId} {p.Name}")];

    [Fact]
    public async Task The_panel_names_the_agency_and_each_assessor_with_its_part()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var v = (await master.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.Equal(("Agency", "AGENCY1", "Acme Assessors"), (v.People!.Agency!.Part, v.People.Agency.UserId, v.People.Agency.Name));
        Assert.Equal("DesktopOnsite", v.People.Flow);
        // Every co-assessor of the comma-separated list; one with no Users row keeps its ID.
        Assert.Equal(["Desktop ASSESSOR9 D Verma", "Lead ASSESSOR1 R Sharma", "Co ASSESSOR2 K Iyer", "Co ASSESSOR3 "], Parts(v));

        // The flow's own parts: no visit on a desktop-only case, no desktop on a remote-only one.
        _flow = "Desktop";
        Assert.Equal(["Desktop ASSESSOR9 D Verma"], Parts((await master.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!));
        _flow = "Remote";
        Assert.Equal(["Lead ASSESSOR1 R Sharma", "Co ASSESSOR2 K Iyer", "Co ASSESSOR3 "],
            Parts((await master.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!));

        // The agency and the assessor see them too (as on their own lists).
        _flow = "DesktopOnsite";
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(4, (await agency.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!.People!.Assessors.Count);
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal("Acme Assessors", (await assessor.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!.People!.Agency!.Name);
    }
}
