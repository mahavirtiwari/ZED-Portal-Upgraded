using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-04 (a case open in two windows: a stale save from the second turned an NC case into QC): one editing window per case
/// (the edit lease), stale saves refused (answer versions) and the final submit's summary digest, on the desktop assessment.
/// The fake keeps the answers, their versions and the lease as the database would (compare-and-set).
/// </summary>
public sealed class EditGuardTests : IDisposable
{
    private static readonly string[] AssessorTicks = [.. SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/assessment/da/ZEDMSME000001/Bronze";
    private readonly TestHost _host = new();
    private readonly object _gate = new();

    // The rows: checkpoints 501 and 502 of requirement 11, and their versions (a new one on every write).
    private readonly Dictionary<long, string?> _answers = new() { [501] = null, [502] = "Partial" };
    private string? _conformance;
    private readonly Dictionary<long, int> _writes = new() { [501] = 0, [502] = 0, [11] = 0 };

    // The lease columns of the case row.
    private string? _leaseUser;
    private Guid? _leaseToken;
    private DateTime? _leaseUntil;

    private string Version(long id) => "V" + id + "X" + _writes[id];

    public EditGuardTests()
    {
        DaTestUsers.Install(_host.Sql);
        var q = _host.Sql.Queries;
        q[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Bronze"
            ? [new
            {
                Id = 9L, ZedId = Zed, Certification = "Bronze", CertificationStatus = 3, NcCount = 0, NcStatus = 0, Nc1Status = 0, Nc2Status = 0, Nc3Status = 0,
                Nc4Status = 0, Nc5Status = 0, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, CertificationBodyUserId = "AGENCY1",
            }]
            : [];
        q[AssessmentRecords.RequirementSql] = args => FakeSql.Arg(args, "Id") == "11" ? [new { Id = 11L, NcCount = 0 }] : [];
        q[CheckpointAnswers.CheckpointSql("dbo")] = _ =>
        {
            lock (_gate)
                return
                [
                    new { RequirementRowId = 11L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", ActionsNeeded = "Write the policy", DaAnswer = _answers[501], DaActions = _answers[501] == "Yes" ? null : "Write the policy", Version = Version(501) },
                    new { RequirementRowId = 11L, Id = 502L, OptionCode = "2", OptionName = "Staff know it", ActionsNeeded = "Train the staff", DaAnswer = _answers[502], DaActions = _answers[502] == "Yes" ? null : "Train the staff", Version = Version(502) },
                ];
        };
        q[CheckpointAnswers.EvidenceSql("dbo")] = _ => [];
        q[RequirementRemarks.ReadSql(site: false)] = _ => ["Policy seen"];
        q[AnswerVersions.VersionsSql(handholding: false)] = _ =>
        {
            lock (_gate)
                return [new { Key = "R11", Version = Version(11) }, new { Key = "C501", Version = Version(501) }, new { Key = "C502", Version = Version(502) }];
        };
        q[AnswerVersions.ItemSql(AnswerVersions.Kind.Requirement)] = _ => { lock (_gate) return [new { Key = "R11", Version = Version(11) }]; };
        q[SubmitSummaries.CountsSql(site: false)] = _ =>
        {
            lock (_gate) return [new { Requirements = 1, Conforming = _conformance == "Yes" ? 1 : 0, NotConforming = _conformance == "No" ? 1 : 0 }];
        };
        q[SubmitSummaries.RoundRequirementsSql] = _ => [new { Id = 11L }];

        // The lease: one compare-and-set UPDATE (EditLease.ClaimSql), as the database runs it.
        _host.Sql.Executes[EditLease.ClaimSql(EditLease.Table.Case)] = (_, args) =>
        {
            lock (_gate)
            {
                var user = FakeSql.Arg(args, "UserId");
                var token = Guid.Parse(FakeSql.Arg(args, "Token")!);
                var takeover = FakeSql.Arg(args, "Takeover") == "True";
                if (!(takeover || _leaseToken is null || _leaseToken == token || _leaseUntil is null || _leaseUntil < DateTime.Now || _leaseUser != user)) return 0;
                (_leaseUser, _leaseToken, _leaseUntil) = (user, token, DateTime.Now.AddSeconds(EditLease.Seconds));
                return 1;
            }
        };
        // A guarded save: every guard's version must still be the row's, else the batch THROWs 51409 (EditConflictException) and
        // nothing is written; then the answers and the conformance are written, each a new version.
        _host.Sql.Executes[AnswerVersions.BatchStart] = (_, args) =>
        {
            lock (_gate)
            {
                for (var i = 0; FakeSql.Arg(args, "gId" + i) is { } id; i++)
                    if (FakeSql.Arg(args, "gV" + i) != Version(long.Parse(id))) throw EditConflictException.Stale();
                for (var i = 0; FakeSql.Arg(args, "Id" + i) is { } id; i++)
                {
                    _answers[long.Parse(id)] = FakeSql.Arg(args, "Answer" + i);
                    _writes[long.Parse(id)]++;
                }
                if (FakeSql.Arg(args, "cConformance") is { } conformance)
                {
                    _conformance = conformance;
                    _writes[11]++;
                }
                return 1;
            }
        };
        // The procedure's NC decision: the requirement answered No raises an NC.
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ =>
        {
            lock (_gate) return FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = _conformance == "No" ? 1 : 0 }]);
        };
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Acme", NcCount = 1, NcFinalClosureDt = "May 01, 2026" }]);
    }

    public void Dispose() => _host.Dispose();

    /// <summary>A browser window of ASSESSOR1 with its own lease token.</summary>
    private async Task<(HttpClient Client, string Token)> Window()
    {
        var client = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");
        var token = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Remove(EditLease.Header);
        client.DefaultRequestHeaders.Add(EditLease.Header, token);
        return (client, token);
    }

    private static async Task<bool> Lease(HttpClient client, string token, bool takeover = false)
    {
        var r = await client.PostAsJsonAsync(Base + "/lease", new { token, takeover });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(token, body.GetProperty("token").GetString());
        Assert.Equal(EditLease.HeartbeatSeconds, body.GetProperty("heartbeatSeconds").GetInt32());
        return body.GetProperty("editing").GetBoolean();
    }

    private Dictionary<string, string> PageVersions()
    {
        lock (_gate) return new() { ["R11"] = Version(11), ["C501"] = Version(501), ["C502"] = Version(502) };
    }

    private static async Task<string?> Code(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static Task<HttpResponseMessage> Answer(HttpClient client, long option, string answer, IReadOnlyDictionary<string, string> versions) =>
        client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/" + option, new
        {
            answer, actions = answer == "Yes" ? null : new[] { option == 501 ? "Write the policy" : "Train the staff" },
            version = versions["C" + option], requirementVersion = versions["R11"],
        });

    [Fact]
    public async Task A_second_window_is_read_only_until_it_takes_the_case_over()
    {
        var (a, tokenA) = await Window();
        var (b, tokenB) = await Window();
        Assert.True(await Lease(a, tokenA));
        Assert.True(await Lease(a, tokenA));           // the heartbeat renews it
        Assert.False(await Lease(b, tokenB));          // the second window: read-only

        var refused = await Answer(b, 501, "No", PageVersions());
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(EditConflicts.Lease, await Code(refused));
        Assert.Null(_answers[501]);

        // "Edit here instead": the second window takes the lease; the first turns read-only on its next save or heartbeat.
        Assert.True(await Lease(b, tokenB, takeover: true));
        Assert.Equal(HttpStatusCode.OK, (await Answer(b, 501, "No", PageVersions())).StatusCode);
        var old = await Answer(a, 501, "Yes", PageVersions());
        Assert.Equal(EditConflicts.Lease, await Code(old));
        Assert.False(await Lease(a, tokenA));
        Assert.Equal("No", _answers[501]);

        // A save without a lease token (an old page) is refused too.
        var none = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");
        none.DefaultRequestHeaders.Remove(EditLease.Header);
        Assert.Equal(EditConflicts.Lease, await Code(await Answer(none, 501, "Yes", PageVersions())));
        // The window closing releases only its own lease.
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync(Base + "/lease/release", new { token = tokenA })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == EditLease.ReleaseSql(EditLease.Table.Case) && FakeSql.Arg(c.Args, "Token") == tokenA);
    }

    [Fact]
    public async Task A_save_of_an_answer_changed_since_the_page_loaded_is_refused_and_writes_nothing()
    {
        var (a, tokenA) = await Window();
        Assert.True(await Lease(a, tokenA));
        var shown = PageVersions();
        var saved = await Answer(a, 501, "No", shown);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        // The save answers the new versions, which the page keeps for its next save.
        var versions = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("versions");
        Assert.Equal(PageVersions()["C501"], versions.GetProperty("C501").GetString());
        Assert.NotEqual(shown["C501"], PageVersions()["C501"]);

        // The same window still showing the old versions (a page not reloaded): refused with the reload message.
        var stale = await Answer(a, 501, "Yes", shown);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var problem = await stale.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(EditConflicts.Stale, problem.GetProperty("code").GetString());
        Assert.Equal(EditConflicts.StaleMessage, problem.GetProperty("title").GetString());
        Assert.Equal(("No", "No"), (_answers[501], _conformance));

        // With the versions it got back, the save goes through.
        Assert.Equal(HttpStatusCode.OK, (await Answer(a, 501, "Yes", PageVersions())).StatusCode);
        Assert.Equal("No", _conformance);   // 502 is still Partial
    }

    /// <summary>
    /// The production case: the assessor answers No in one window and the case raises an NC; a second window still showing the
    /// old answers took the case over and saved Yes, and the final submit went to QC. Now the stale Yes is refused and it stays NC.
    /// </summary>
    [Fact]
    public async Task The_two_window_race_that_gave_qc_now_ends_in_nc()
    {
        var (a, tokenA) = await Window();
        var (b, tokenB) = await Window();
        Assert.True(await Lease(a, tokenA));
        var shownA = PageVersions();
        var shownB = PageVersions();   // both windows loaded the case before any answer

        Assert.Equal(HttpStatusCode.OK, (await Answer(a, 501, "No", shownA)).StatusCode);
        Assert.Equal("No", _conformance);

        Assert.True(await Lease(b, tokenB, takeover: true));
        var stale = await Answer(b, 501, "Yes", shownB);
        Assert.Equal(EditConflicts.Stale, await Code(stale));
        Assert.Equal(("No", "No"), (_answers[501], _conformance));

        var check = await (await b.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        var summary = check.GetProperty("summary");
        Assert.Equal("NC", summary.GetProperty("outcome").GetString());
        Assert.Equal(1, summary.GetProperty("nonConformities").GetInt32());
        Assert.Equal(1, summary.GetProperty("checkpointsNo").GetInt32());
        Assert.Equal(1, summary.GetProperty("checkpointsPartial").GetInt32());

        var submit = await b.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Checked", eligibleForHigherLevel = "Yes", digest = summary.GetProperty("digest").GetString() });
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        Assert.Single(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT"));
        Assert.StartsWith("First Non-conformance(s) raised", Assert.Single(_host.Email.Sent).Subject);
    }

    [Fact]
    public async Task A_submit_whose_answers_changed_after_the_summary_is_refused_with_the_new_summary()
    {
        var (a, tokenA) = await Window();
        Assert.True(await Lease(a, tokenA));
        Assert.Equal(HttpStatusCode.OK, (await Answer(a, 501, "Yes", PageVersions())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Answer(a, 502, "Yes", PageVersions())).StatusCode);
        Assert.Equal("Yes", _conformance);
        var summary = (await (await a.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("summary");
        Assert.Equal("QC", summary.GetProperty("outcome").GetString());
        Assert.Equal(2, summary.GetProperty("checkpointsYes").GetInt32());

        // The answers change after the confirm step showed QC (another save, the app).
        lock (_gate) { _answers[502] = "No"; _conformance = "No"; _writes[502]++; _writes[11]++; }

        var refused = await a.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Checked", eligibleForHigherLevel = "Yes", digest = summary.GetProperty("digest").GetString() });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(EditConflicts.Digest, problem.GetProperty("code").GetString());
        var now = problem.GetProperty("summary");
        Assert.Equal("NC", now.GetProperty("outcome").GetString());
        Assert.NotEqual(summary.GetProperty("digest").GetString(), now.GetProperty("digest").GetString());
        Assert.Empty(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT"));

        // Confirmed again with the new summary: submitted, NC.
        Assert.Equal(HttpStatusCode.OK, (await a.PostAsJsonAsync(Base + "/final-submit",
            new { checklist = AssessorTicks, remarks = "Checked", eligibleForHigherLevel = "Yes", digest = now.GetProperty("digest").GetString() })).StatusCode);
        Assert.Single(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT"));
    }
}
