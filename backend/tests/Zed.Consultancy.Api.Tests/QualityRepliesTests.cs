using System.Net;
using System.Net.Http.Json;
using Zed.Core.Security;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Quality;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-22 (the user: "Sub-users of any assessment agency or consultant organization cannot reply"): on the Consultancy portal the
/// consultant organisation's own login replies to the ZED team's observations; its sub-users read them only.
/// </summary>
public sealed class QualityRepliesTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/quality-observations";
    private const string SubUserSql = "SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId";
    private readonly TestHost _host = new();
    private readonly List<QualityObservations.Row> _rows = [];

    public QualityRepliesTests()
    {
        ConsultancyLogin.Setup(_host);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 9, NcCount = 1, CertificationBodyUserId = "CO1",
                SiteAssessorId = "CONS1", CoAssessorId = "CONS2" }]
            : [];
        _host.Sql.Queries[QualityObservations.UnitSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.AllSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.OneSql] = args => _rows.Where(r => r.Id.ToString() == FakeSql.Arg(args, "Id"));
        _host.Sql.Queries[QualityObservations.InsertSql] = _ => [999L];
        _host.Sql.Queries[QualityObservations.NamesSql] = _ =>
            [new { UserId = "CO1", UserName = "Bright Consultants", Email = "co1@zed.test" }, new { UserId = "CONS1", UserName = "A Rao", Email = (string?)null }];
        _rows.Add(new QualityObservations.Row
        {
            Id = 201, ZedId = Zed, Certification = "Silver", AssessmentType = QualityObservations.ObservationType, Text = "Training photo missing",
            At = DateTime.Now.AddHours(-2), QoStatus = "Open", QoSeverity = "Minor", QoCategory = "Evidence", QoAbout = "Lead",
            QoAboutUserId = "CONS1", QoAgencyId = "CO1", QoBy = "MASTER1",
        });
        // 2026-12-22: one about the consultant organisation itself.
        _rows.Add(new QualityObservations.Row
        {
            Id = 202, ZedId = Zed, Certification = "Silver", AssessmentType = QualityObservations.ObservationType, Text = "Late allotment of the consultant",
            At = DateTime.Now.AddHours(-1), QoStatus = "Open", QoSeverity = "Minor", QoCategory = "Other", QoAbout = "Agency",
            QoAboutUserId = "CO1", QoAgencyId = "CO1", QoBy = "MASTER1",
        });
    }

    public void Dispose() => _host.Dispose();

    private bool Replied => _host.Sql.Calls.Any(c => c.Name == QualityObservations.StatusSql);

    private bool RepliedTo(long id) => _host.Sql.Calls.Any(c => c.Name == QualityObservations.StatusSql && FakeSql.Arg(c.Args, "Id") == id.ToString());

    [Fact]
    public async Task The_organisations_own_login_replies_to_what_is_about_it_and_sees_who_is_on_the_milestone()
    {
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var unit = (await co.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.True(unit.CanRespond);
        Assert.Equal([202L], unit.ReplyIds);
        Assert.Equal(("CO1", "Bright Consultants"), (unit.People!.Agency!.UserId, unit.People.Agency.Name));
        Assert.Equal(["Lead CONS1", "Co CONS2"], unit.People.Assessors.Select(p => $"{p.Part} {p.UserId}"));
        Assert.Null(unit.People.Flow);
        (await co.PostAsJsonAsync($"{Base}/items/202/respond", new { text = "Allotted now." })).EnsureSuccessStatusCode();
        Assert.True(RepliedTo(202));
        // 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]"): the one about the lead consultant is its.
        var r = await co.PostAsJsonAsync($"{Base}/items/201/respond", new { text = "Photo added." });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(QualityObservationsController.AboutConsultantNoReply, await r.ProblemTitle());
        Assert.False(RepliedTo(201));
    }

    [Fact]
    public async Task The_consultant_it_is_about_replies_and_not_for_the_organisation()
    {
        var consultant = await ConsultancyLogin.SignInAsync(_host, "CONS1");
        var unit = (await consultant.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.Equal([201L], unit.Items.Select(o => o.Id));
        Assert.Equal([201L], unit.ReplyIds);
        (await consultant.PostAsJsonAsync($"{Base}/items/201/respond", new { text = "Photo added." })).EnsureSuccessStatusCode();
        Assert.True(RepliedTo(201));
        var r = await consultant.PostAsJsonAsync($"{Base}/items/202/respond", new { text = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(QualityObservationsController.AboutOrganisationNoReply, await r.ProblemTitle());
        Assert.False(RepliedTo(202));
    }

    [Fact]
    public async Task An_organisations_sub_user_reads_only_and_its_reply_is_refused()
    {
        var row = new
        {
            UserId = "CO1S01", OwnerUserId = "CO1", OwnerRoleId = 2, UserName = "Sub-User", Email = "sub@zed.test", MobileNo = (string?)null,
            Permissions = "monitoring", IsActive = true, PasswordHash = PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "CO1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = (string?)null,
        };
        _host.Sql.Queries[SubUserSql] = args => string.Equals(FakeSql.Arg(args, "UserId"), "CO1S01", StringComparison.OrdinalIgnoreCase) ? [row] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") == "CO1"
            ? FakeSql.Sets([new { UserId = "CO1", UserName = "Bright Consultants", RoleId = 2, IsActive = true, Email = "co1@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);
        var sub = await _host.CreateBrowserAsync();
        (await sub.PostAsJsonAsync("/api/staff/auth/login", new { userId = "CO1S01", password = "Sub#Pass123" })).EnsureSuccessStatusCode();

        Assert.False((await sub.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!.CanRespond);
        Assert.False((await sub.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!.CanRespond);
        var r = await sub.PostAsJsonAsync($"{Base}/items/202/respond", new { text = "Allotted now." });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(QualityObservationsController.SubUserNoReplyConsultancy, await r.ProblemTitle());
        Assert.False(Replied);
    }
}
