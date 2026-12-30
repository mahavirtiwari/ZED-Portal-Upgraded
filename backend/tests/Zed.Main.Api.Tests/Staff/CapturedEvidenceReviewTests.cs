using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Remote;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-30 (rule 58 of the old-versus-new report; the user's rule of 2026-12-04: "an app Yes can go back to Yes"): the web review
/// of an onsite assessment where the unit uploaded none of the mandatory documents and the assessor photographed them in the ZED SA
/// app. A Yes lowered by mistake is put back, and the other checkpoints of the requirement can be changed. The answers are kept
/// between the calls, so each case is replayed as the page does it.
/// </summary>
public sealed class CapturedEvidenceReviewTests : IDisposable
{
    private const string Zed = "ZEDMSME000002";
    private const string Unit = "/api/staff/remote/" + Zed + "/Silver";
    private const string One = Unit + "/requirements/51/checkpoints/";
    private const string Whole = Unit + "/requirements/51/checkpoints";

    private readonly TestHost _host = new();
    private string _mode = "Onsite Assessment";
    private string? _co;
    private string? _owner;
    /// <summary>The site answers now, the ZED SA app's own, and the photographed evidences (51: of checkpoint 701, 52: of 702).</summary>
    private readonly Dictionary<long, string> _site = new() { [701] = "Yes", [702] = "Yes" };
    private readonly Dictionary<long, string> _app = new() { [701] = "Yes", [702] = "Yes" };
    private readonly HashSet<long> _captured = [51, 52];
    private string? _conformance = "Yes";

    public CapturedEvidenceReviewTests()
    {
        RemoteTestUsers.Register(_host);
        _host.Sql.Queries[RemoteAssessmentController.RecordSql[..60]] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver"
            ? [new { Id = 6L, ZedId = Zed, Certification = "Silver", CertificationStatus = _mode.StartsWith("Onsite", StringComparison.Ordinal) ? 13 : 9, NcCount = 0,
                     SiteAssessorId = "ASSESSOR1", CoAssessorId = _co, ModeOfAssessment = _mode }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "Id") == "51" ? [new { Id = 51L, NcCount = 0 }] : [];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = _ => _site.Select(s => (object)new
        {
            RequirementRowId = 51L, Id = s.Key, OptionCode = (s.Key - 700).ToString(CultureInfo.InvariantCulture), OptionName = "Point " + s.Key,
            ActionsNeeded = "Do it", SaAnswer = s.Value, SaActions = s.Value == "Yes" ? null : "Do it",
        });
        // The unit uploaded neither; the desktop assessor refused the second.
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
        [
            new { RequirementRowId = 51L, Id = 51L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = false, IsVerified = (string?)null },
            new { RequirementRowId = 51L, Id = 52L, OptionCode = "2", EvidenceName = "Register", Mandatory = true, Uploaded = true, IsVerified = "No" },
        ];
        _host.Sql.Queries[SiteEvidenceChecks.CapturedSql] = _ => _captured.Select(i => (object)new { Id = i });
        _host.Sql.Queries[SiteAppAnswers.CheckpointsSql] = _ => _app.Select(a => (object)new { Id = a.Key, Answer = a.Value });
        _host.Sql.Queries[RemoteAssessmentController.CoPartSql] = _ => [new { SectionCode = "1", RequirementId = 51L, IsOpen = 0 }];
        _host.Sql.Queries[RemoteAssessmentController.RequirementOwnerSql] = _ => _owner is null ? [] : [_owner];
        _host.Sql.Executes[CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Site, 0)] = Save;
        _host.Sql.Executes[CheckpointAnswers.SaveBatchStart] = Save;
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 10).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[0] = [new { ZedId = Zed, Certification = "Silver", EnterpriseName = "Acme", CertificationStatus = 13, NcCount = 0, SiteAssessorId = "ASSESSOR1" }];
            return FakeSql.Sets(sets);
        };
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ => FakeSql.Sets(Enumerable.Range(0, 16).Select(_ => (IEnumerable<object>)[]).ToArray());
    }

    public void Dispose() => _host.Dispose();

    private int Save(string sql, object? args)
    {
        for (var i = 0; FakeSql.Arg(args, "Id" + i) is { } id; i++) _site[long.Parse(id, CultureInfo.InvariantCulture)] = FakeSql.Arg(args, "Answer" + i)!;
        if (FakeSql.Arg(args, "cConformance") is { } c) _conformance = c;
        return 1;
    }

    private Task<HttpClient> As(string user) => RemoteTestUsers.SignInAsync(_host, user);

    private static object Low(string answer) => new { answer, actions = new[] { "Do it" } };

    private static async Task Ok(HttpClient c, string path, object body)
    {
        var r = await c.PostAsJsonAsync(path, body);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{path} {JsonSerializer.Serialize(body)}: {await r.ProblemTitle()}");
    }

    private static async Task Refused(HttpClient c, string path, object body, string title)
    {
        var r = await c.PostAsJsonAsync(path, body);
        Assert.Equal((HttpStatusCode.BadRequest, title), (r.StatusCode, await r.ProblemTitle()));
    }

    private void Both(string first, string second, string conformance) => Assert.Equal((first, second, conformance), (_site[701], _site[702], _conformance));

    [Theory]
    [InlineData("ASSESSOR1", null, "Partial")]
    [InlineData("ASSESSOR1", null, "No")]
    [InlineData("ASSESSOR1", "ASSESSOR1", "No")]   // the lead's own parameter in a team of two
    [InlineData("ASSESSOR2", "ASSESSOR2", "No")]   // the co-assessor's own parameter
    public async Task A_photographed_yes_lowered_by_mistake_goes_back_to_yes(string user, string? owner, string lowered)
    {
        (_co, _owner) = (owner is null ? null : "ASSESSOR2", owner);
        var c = await As(user);
        // One checkpoint on its row: lowered, the other checkpoint of the requirement changed too, both back to Yes.
        await Ok(c, One + "701", Low(lowered));
        Both(lowered, "Yes", "No");
        await Ok(c, One + "702", Low("Partial"));
        Both(lowered, "Partial", "No");
        await Ok(c, One + "701", new { answer = "Yes" });
        Both("Yes", "Partial", "No");
        await Ok(c, One + "702", new { answer = "Yes" });
        Both("Yes", "Yes", "Yes");
        // The whole requirement in one save.
        await Ok(c, Whole, new { answers = new object[] { new { id = 701, answer = lowered, actions = new[] { "Do it" } }, new { id = 702, answer = "Yes" } } });
        Both(lowered, "Yes", "No");
        await Ok(c, Whole, new { answers = new object[] { new { id = 701, answer = "Yes" }, new { id = 702, answer = "Yes" } } });
        Both("Yes", "Yes", "Yes");
    }

    /// <summary>The checks that stay: a document neither uploaded nor photographed, the app's own Partial / No, and a remote assessment.</summary>
    [Fact]
    public async Task A_yes_without_any_evidence_or_never_given_in_the_app_is_still_refused()
    {
        _captured.Clear();
        _site[701] = "No";
        _site[702] = "No";
        var lead = await As("ASSESSOR1");
        await Refused(lead, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs every mandatory evidence; \"Policy\" is not uploaded.");
        await Refused(lead, One + "702", new { answer = "Yes" }, "Checkpoint 2: Yes needs every mandatory evidence; \"Register\" was not verified.");
        // A photograph of the other checkpoint's document does not count for this one.
        _captured.Add(52);
        await Refused(lead, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs every mandatory evidence; \"Policy\" is not uploaded.");

        _captured.Add(51);
        _app[701] = "Partial";
        const string AppPartial = "Checkpoint 1: the site assessor answered Partial in the ZED SA app, so it cannot be changed to Yes on the web. It can be Partial or No.";
        await Refused(lead, One + "701", new { answer = "Yes" }, AppPartial);
        await Refused(lead, Whole, new { answers = new object[] { new { id = 701, answer = "Yes" }, new { id = 702, answer = "Yes" } } }, AppPartial);

        _mode = "Remote Assessment";
        _captured.Clear();
        await Refused(lead, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs every mandatory evidence; \"Policy\" is not uploaded.");
        Both("No", "No", "Yes");
    }

    [Fact]
    public async Task The_page_is_told_which_documents_were_photographed()
    {
        _captured.Remove(52);
        var page = await (await As("ASSESSOR1")).GetFromJsonAsync<JsonElement>(Unit);
        Assert.Equal([true, false], page.GetProperty("checkpoints").EnumerateArray().Select(c => c.GetProperty("evidences")[0].GetProperty("captured").GetBoolean()));
    }
}
