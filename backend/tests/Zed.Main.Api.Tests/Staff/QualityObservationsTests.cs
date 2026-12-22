using System.Net;
using System.Net.Http.Json;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Quality;
using Zed.TestSupport;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-11-16 (approved): the ZED team's quality observations, the agency's replies, close / reopen, their time history,
/// the ranking, and the hold on the agency's final submit.
/// </summary>
public sealed class QualityObservationsTests : IDisposable
{
    private static readonly string[] AgencyTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AgencyQcKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/quality-observations";
    private readonly TestHost _host = new();
    private readonly List<object> _rows = [];
    private long _nextId = 100;

    public QualityObservationsTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 15, NcCount = 0, CertificationBodyUserId = "AGENCY1",
                DesktopAssessorId = "ASSESSOR9", SiteAssessorId = "ASSESSOR1", CoAssessorId = "ASSESSOR2" }]
            : [];
        _host.Sql.Queries[QualityObservations.InsertSql] = args =>
        {
            var id = ++_nextId;
            _rows.Add(new QualityObservations.Row
            {
                Id = id, ZedId = FakeSql.Arg(args, "ZedId"), Certification = FakeSql.Arg(args, "Certification"), AssessmentType = FakeSql.Arg(args, "Type"),
                Text = FakeSql.Arg(args, "Text"), At = DateTime.Now.AddHours(_rows.Count), QoStatus = FakeSql.Arg(args, "Status"),
                QoParentId = long.TryParse(FakeSql.Arg(args, "ParentId"), out var p) ? p : null, QoSeverity = FakeSql.Arg(args, "Severity"),
                QoCategory = FakeSql.Arg(args, "Category"), QoAbout = FakeSql.Arg(args, "About"), QoAboutUserId = FakeSql.Arg(args, "AboutUserId"),
                QoAgencyId = FakeSql.Arg(args, "AgencyId"), QoBy = FakeSql.Arg(args, "By"), QoRefLabel = FakeSql.Arg(args, "RefLabel"),
                QoRefType = FakeSql.Arg(args, "RefType"), QoRefId = FakeSql.Arg(args, "RefId"),
            });
            return [id];
        };
        _host.Sql.Queries[QualityObservations.UnitSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.AllSql] = _ => _rows;
        _host.Sql.Queries[QualityObservations.OneSql] = args => _rows.OfType<QualityObservations.Row>()
            .Where(r => r.Id.ToString() == FakeSql.Arg(args, "Id") && r.AssessmentType == QualityObservations.ObservationType);
        // 2026-12-22: by the IDs asked (the mail goes to whom the observation is about).
        _host.Sql.Queries[QualityObservations.NamesSql] = args =>
            new object[] { new { UserId = "AGENCY1", UserName = "Acme Assessors", Email = "agency1@zed.test" }, new { UserId = "ASSESSOR1", UserName = "R Sharma", Email = "assessor1@zed.test" } }
                .Where(u => ((IEnumerable<string>)args!.GetType().GetProperty("Ids")!.GetValue(args)!).Contains((string)u.GetType().GetProperty("UserId")!.GetValue(u)!));
    }

    public void Dispose() => _host.Dispose();

    private QualityObservations.Row Obs(long id) => _rows.OfType<QualityObservations.Row>().Single(r => r.Id == id);

    [Fact]
    public async Task Master_admin_raises_the_assessor_it_is_about_replies_and_the_history_and_ranking_follow()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal("Please choose the reason.", await (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver",
            new { category = "No such reason", about = "Lead", text = "x" })).ProblemTitle());

        var r = await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new
        {
            refType = "Requirement", refId = "51", refLabel = "3.2 Process control", category = "Conformance not justified", severity = "Minor",
            about = "Lead", text = "Yes given, but the photo shows no process sheet.",
        });
        r.EnsureSuccessStatusCode();
        var obs = _rows.OfType<QualityObservations.Row>().Single(x => x.AssessmentType == QualityObservations.ObservationType);
        Assert.Equal(("ASSESSOR1", "AGENCY1", "Open"), (obs.QoAboutUserId, obs.QoAgencyId, obs.QoStatus));
        // 2026-11-17: the severity is the reason's (Admin → Observation reasons), whatever the page sends.
        Assert.Equal(("Conformance not justified", "Major"), (obs.QoCategory, obs.QoSeverity));
        Assert.Contains(_rows.OfType<QualityObservations.Row>(), x => x.AssessmentType == QualityObservations.EventType && x.QoStatus == "Raised" && x.QoParentId == obs.Id);
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO dbo.MsmeHistory", StringComparison.Ordinal));
        // 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]"): about the lead assessor, it is mailed.
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("assessor1@zed.test", mail.To);
        Assert.Contains("Dear R Sharma", mail.HtmlBody);
        Assert.Contains("final submit of this assessment waits until the ZED team closes this observation", mail.HtmlBody);
        Assert.Equal("Observation raised. The assessor has been mailed.", (await r.Content.ReadFromJsonAsync<MessageResponse>())!.Message);

        // The agency sees it on the unit, read only; the assessor it is about replies; the master admin cannot reply.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var view = (await agency.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.Empty(view.ReplyIds);
        Assert.False(view.CanRaise);
        Assert.Equal("R Sharma", view.Items.Single().AboutName);
        Assert.Equal(QualityObservationsController.AboutAssessorNoReply,
            await (await agency.PostAsJsonAsync($"{Base}/items/{obs.Id}/respond", new { text = "x" })).ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/respond", new { text = "x" })).StatusCode);
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal([obs.Id], (await assessor.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!.ReplyIds);
        (await assessor.PostAsJsonAsync($"{Base}/items/{obs.Id}/respond", new { text = "Re-checked in NC 1." })).EnsureSuccessStatusCode();
        Assert.Contains(_host.Sql.Calls, c => c.Name == QualityObservations.StatusSql && FakeSql.Arg(c.Args, "Status") == "Responded");

        // Close, then reopen (a note is needed), with each step kept.
        (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/close", new { text = (string?)null })).EnsureSuccessStatusCode();
        typeof(QualityObservations.Row).GetProperty(nameof(QualityObservations.Row.QoStatus))!.SetValue(obs, "Closed");   // as the UPDATE did
        Assert.Equal("Please write why it is reopened.", await (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/reopen", new { text = "" })).ProblemTitle());
        var steps = _rows.OfType<QualityObservations.Row>().Where(x => x.QoParentId == obs.Id).Select(x => x.QoStatus).ToList();
        Assert.Equal(["Raised", "Responded", "Closed"], steps);
    }

    private void SetStatus(QualityObservations.Row row, string status) =>
        typeof(QualityObservations.Row).GetProperty(nameof(QualityObservations.Row.QoStatus))!.SetValue(row, status);   // as the UPDATE did

    [Fact]
    public async Task Follow_ups_keep_the_observation_open_until_the_master_admin_closes_it()
    {
        // 2026-12-14 (the user: no reply, or the reply is not enough: "There could be two, three follow-ups also, and maybe it will remain open").
        _host.Sql.Executes[QualityObservations.StatusSql] = (_, args) =>
        {
            SetStatus(Obs(long.Parse(FakeSql.Arg(args, "Id")!)), FakeSql.Arg(args, "Status")!);
            return 1;
        };
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        // 2026-12-22: about the agency, so the agency replies (about an assessor, that assessor would).
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { category = "Evidence not checked properly", about = "Agency", text = "1.1 Trial." }))
            .EnsureSuccessStatusCode();
        var obs = _rows.OfType<QualityObservations.Row>().Single(x => x.AssessmentType == QualityObservations.ObservationType);
        _host.Email.Sent.Clear();

        // No reply yet: a follow-up (a reminder) is sent; a text is needed, and only the ZED team sends one.
        Assert.Equal("Please write the follow-up.", await (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/follow-up", new { text = " " })).ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync($"{Base}/items/{obs.Id}/follow-up", new { text = "x" })).StatusCode);
        var r = await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/follow-up", new { text = "No reply yet. Please reply by Monday." });
        r.EnsureSuccessStatusCode();
        Assert.Equal("Follow-up sent. The agency has been mailed.", (await r.Content.ReadFromJsonAsync<MessageResponse>())!.Message);
        Assert.Equal("Open", obs.QoStatus);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(("agency1@zed.test", "Follow-up 1: ZED quality observation (Major) - ZEDMSME000001 Silver"), (mail.To, mail.Subject));
        Assert.Contains("follow-up 1", mail.HtmlBody);
        Assert.Contains("No reply yet. Please reply by Monday.", mail.HtmlBody);
        Assert.Contains("1.1 Trial.", mail.HtmlBody);
        Assert.DoesNotContain("Your last reply", mail.HtmlBody);

        // The agency replies; the reply is not enough: follow-up 2 quotes it, and the observation waits for the agency again.
        (await agency.PostAsJsonAsync($"{Base}/items/{obs.Id}/respond", new { text = "Checked." })).EnsureSuccessStatusCode();
        Assert.Equal("Responded", obs.QoStatus);
        (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/follow-up", new { text = "Which evidence? Please name the documents." })).EnsureSuccessStatusCode();
        Assert.Equal("Open", obs.QoStatus);
        mail = _host.Email.Sent.Last();
        Assert.StartsWith("Follow-up 2:", mail.Subject);
        Assert.Contains("Your last reply", mail.HtmlBody);
        Assert.Contains("Checked.", mail.HtmlBody);
        // A major one holds the agency's final submit again.
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO dbo.MsmeHistory", StringComparison.Ordinal)
            && FakeSql.Arg(c.Args, "Descrip")!.Contains("follow-up 2", StringComparison.Ordinal));

        (await agency.PostAsJsonAsync($"{Base}/items/{obs.Id}/respond", new { text = "Quality policy photo and training record." })).EnsureSuccessStatusCode();
        (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/close", new { text = "Fine now." })).EnsureSuccessStatusCode();
        Assert.Equal("Closed", obs.QoStatus);
        Assert.Equal("This observation is closed. Reopen it first.",
            await (await master.PostAsJsonAsync($"{Base}/items/{obs.Id}/follow-up", new { text = "x" })).ProblemTitle());

        // The thread keeps every round, with the count of follow-ups.
        var view = (await agency.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        var item = view.Items.Single();
        Assert.Equal(["Raised", "FollowUp", "Responded", "FollowUp", "Responded", "Closed"], item.History.Select(h => h.Kind));
        Assert.Equal(2, item.FollowUps);
        Assert.Equal("Which evidence? Please name the documents.", item.History[3].Text);
    }

    [Fact]
    public async Task The_raise_mail_is_an_email_template()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { category = "Conduct", about = "Agency", text = "Late." })).EnsureSuccessStatusCode();
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("ZED quality observation (Critical) - ZEDMSME000001 Silver", mail.Subject);
        Assert.Contains("Dear Acme Assessors", mail.HtmlBody);
        Assert.Contains("Late.", mail.HtmlBody);
        Assert.Contains("The final submit of this assessment waits until the ZED team closes this observation.", mail.HtmlBody);
    }

    [Fact]
    public async Task An_assessor_sees_only_what_is_about_its_own_work()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { category = "Conduct", severity = "Minor", about = "Lead", text = "Late." })).EnsureSuccessStatusCode();
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { category = "Other", severity = "Minor", about = "Agency", text = "Slow allotment." })).EnsureSuccessStatusCode();
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var view = (await assessor.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.Equal(["Late."], view.Items.Select(i => i.Text));
        Assert.False(view.CanRaise || view.CanClose);
        // 2026-12-22 (the user: an assessor replies to what is about it): the reply box on its own observation.
        Assert.Equal(view.Items.Select(i => i.Id), view.ReplyIds);
        var list = (await assessor.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!;
        Assert.Equal(["Late."], list.Items.Select(i => i.Text));
        Assert.True(list.CanRespond);
        Assert.False(list.CanClose);
        Assert.Equal(list.Items.Select(i => i.Id), list.ReplyIds);
        // 2026-12-14 (one row per unit on the list page): the unit (plant) names of the listed ZED IDs.
        _host.Sql.Queries[QualityObservations.UnitNamesSql] = args =>
            ((IEnumerable<string>)args!.GetType().GetProperty("Ids")!.GetValue(args)!).Contains(Zed) ? [new { ZedId = Zed, UnitName = "Acme Castings Unit 2" }] : [];
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var mine = (await agency.GetFromJsonAsync<QualityObservationsController.ListView>(Base))!;
        Assert.Equal(2, mine.Items.Count);
        Assert.True(mine.CanRespond);
        Assert.Equal(mine.Items.Where(i => i.About == "Agency").Select(i => i.Id), mine.ReplyIds);   // 2026-12-22: the one about the agency only
        Assert.False(mine.CanClose);
        Assert.Equal("Acme Castings Unit 2", mine.Units![Zed]);
    }

    [Fact]
    public async Task An_observation_can_be_about_a_section_of_the_case()
    {
        // 2026-12-03 (the user: site tour, opening meeting, basic info, closing meeting… were missing): a section by its code.
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new
        {
            refType = "Section", refId = "SITETOUR", refLabel = "Site tour", category = "Conduct", about = "Lead", text = "Site tour photos are blurred.",
        })).EnsureSuccessStatusCode();
        var obs = _rows.OfType<QualityObservations.Row>().Single(x => x.AssessmentType == QualityObservations.ObservationType);
        Assert.Equal(("Section", "siteTour", "Site tour"), (obs.QoRefType, obs.QoRefId, obs.QoRefLabel));
        Assert.Contains("Site tour", Assert.Single(_host.Email.Sent).HtmlBody);

        // Without a wording the code is kept as the label; an unknown section is refused (nothing stored).
        (await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { refType = "Section", refId = "closing", category = "Conduct", about = "Agency", text = "No minutes." }))
            .EnsureSuccessStatusCode();
        Assert.Equal("closing", _rows.OfType<QualityObservations.Row>().Last(x => x.AssessmentType == QualityObservations.ObservationType).QoRefLabel);
        var before = _rows.Count;
        foreach (var refId in new[] { "kitchen", null })
        {
            var r = await master.PostAsJsonAsync($"{Base}/{Zed}/Silver", new { refType = "Section", refId, category = "Conduct", about = "Lead", text = "x" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal("Invalid item.", await r.ProblemTitle());
        }
        Assert.Equal(before, _rows.Count);

        // The unit's view gives the section back as stored.
        var view = (await master.GetFromJsonAsync<QualityObservationsController.UnitView>($"{Base}/{Zed}/Silver"))!;
        Assert.Contains(view.Items, i => i is { RefType: "Section", RefId: "siteTour", RefLabel: "Site tour" });
    }

    [Fact]
    public void Ranking_counts_weighted_observations_per_assessment_and_reply_times()
    {
        var t = new DateTime(2026, 11, 1, 10, 0, 0);
        QualityObservations.Row O(long id, string zed, string agency, string sev, string status) => new()
        {
            Id = id, ZedId = zed, Certification = "Silver", AssessmentType = "QualityObs", At = t, QoStatus = status, QoSeverity = sev,
            QoAgencyId = agency, QoAbout = "Lead", QoAboutUserId = agency + "-SA",
        };
        QualityObservations.Row E(long id, long parent, string kind, int hours) => new()
        { Id = id, AssessmentType = "QualityEvt", QoParentId = parent, QoStatus = kind, At = t.AddHours(hours) };
        var items = QualityObservations.Build(
        [
            O(1, "U1", "A", "Critical", "Closed"), E(11, 1, "Raised", 0), E(12, 1, "Responded", 10), E(13, 1, "Closed", 20), E(14, 1, "Reopened", 21),
            O(2, "U2", "B", "Minor", "Open"), E(21, 2, "Raised", 0),
            O(3, "U3", "B", "Minor", "Responded"), E(31, 3, "Raised", 0), E(32, 3, "Responded", 4),
        ], new Dictionary<string, string>());
        Assert.Equal(10, items.Single(i => i.Id == 1).ReplyHours);
        Assert.Equal(1, items.Single(i => i.Id == 1).Reopens);

        var agencies = QualityObservations.Rank(items, "Agency");
        Assert.Equal(["B", "A"], agencies.Select(a => a.UserId));   // 1 point per assessment beats 5
        Assert.Equal((1, 2, 1.0), (agencies[0].Rank, agencies[0].Assessments, agencies[0].Score));
        Assert.Equal(["B-SA", "A-SA"], QualityObservations.Rank(items, "Assessor").Select(a => a.UserId));
    }

    private static object? Raw(object? args, string name) =>
        args?.GetType().GetProperty(name)?.GetValue(args) switch { Dapper.DbString s => s.Value, var v => v };

    [Fact]
    public async Task The_date_range_and_the_certification_level_reach_the_query()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        (await master.GetAsync($"{Base}?from=2026-11-01&to=2026-11-15&level=gold")).EnsureSuccessStatusCode();
        var call = _host.Sql.Calls.Last(c => c.Name == QualityObservations.AllSql);
        // Raised on or after From, before the day after To; the level in its stored spelling.
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 16), "Gold"),
            ((DateTime)Raw(call.Args, "From")!, (DateTime?)Raw(call.Args, "Before"), (string?)Raw(call.Args, "Certification")));

        // The dashboard (counts, rankings, categories and the CSV made from them) takes the same filters; a preset has no end.
        (await master.GetAsync($"{Base}/dashboard?days=30&level=Silver")).EnsureSuccessStatusCode();
        call = _host.Sql.Calls.Last(c => c.Name == QualityObservations.AllSql);
        Assert.Equal((DateTime.Today.AddDays(-30), null, "Silver"),
            ((DateTime)Raw(call.Args, "From")!, (DateTime?)Raw(call.Args, "Before"), (string?)Raw(call.Args, "Certification")));

        // No level: every level (NULL); a From alone overrides the preset.
        (await master.GetAsync($"{Base}/dashboard?days=30&from=2026-10-05")).EnsureSuccessStatusCode();
        call = _host.Sql.Calls.Last(c => c.Name == QualityObservations.AllSql);
        Assert.Equal((new DateTime(2026, 10, 5), null, null),
            ((DateTime)Raw(call.Args, "From")!, (DateTime?)Raw(call.Args, "Before"), (string?)Raw(call.Args, "Certification")));
    }

    [Theory]
    [InlineData("from=2026-02-31", "Please enter valid dates (dd-mm-yyyy).")]
    [InlineData("to=yesterday", "Please enter valid dates (dd-mm-yyyy).")]
    [InlineData("from=0001-01-01", "Please enter valid dates (dd-mm-yyyy).")]
    [InlineData("from=2026-11-10&to=2026-11-01", "The To date cannot be before the From date.")]
    [InlineData("to=2999-01-01", "The dates cannot be after today.")]
    [InlineData("level=NoSuchLevel", "Invalid certification level.")]
    public async Task Bad_dates_and_levels_are_refused(string query, string message)
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        foreach (var path in new[] { $"{Base}?{query}", $"{Base}/dashboard?{query}" })
        {
            var r = await master.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal(message, await r.ProblemTitle());
        }
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == QualityObservations.AllSql);
    }

    [Fact]
    public async Task Open_major_observations_hold_the_agencys_final_submit()
    {
        _host.Sql.Queries[QualityObservations.BlockingSql] = _ => [2];
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = _ =>
            [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 15, NcCount = 0, CertificationBodyUserId = "AGENCY1" }];
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await agency.PostAsJsonAsync($"/api/staff/monitoring/review/{Zed}/Silver/final-submit", new { checklist = AgencyTicks });
        Assert.Equal(QualityObservations.BlockingMessage(2), await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("FINAL_SUBMIT", StringComparison.Ordinal));
    }
}
