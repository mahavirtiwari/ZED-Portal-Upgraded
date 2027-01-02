using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Remote;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-30 (rule 59, the user: "if yes is selected, evidence upload will be mandatory ... in case of yes, remark is optional. Make
/// it mandatory"): the website's side of a remote assessment, an onsite one reviewed on the web and an NC round. The answers and the
/// pictures are kept between the calls, so a case is replayed as the page does it; the same case paid before the rule stays as it was.
/// </summary>
public sealed class YesEvidenceRuleTests : IDisposable
{
    private const string Zed = "ZEDMSME000002";
    private const string Unit = "/api/staff/remote/" + Zed + "/Silver";
    private const string One = Unit + "/requirements/51/checkpoints/";
    private const string Seen = "• Policy seen at the gate";

    private readonly TestHost _host = new();
    private bool _newCase = true;
    private string _mode = "Remote Assessment";
    private string? _co;
    private string? _owner;
    private int _nc;
    private int _unitReply;
    /// <summary>The site answers and remarks, the pictures of each evidence and those linked to each checkpoint.</summary>
    private readonly Dictionary<long, string> _site = [];
    private readonly Dictionary<long, string?> _remarks = [];
    private readonly Dictionary<long, string> _ofEvidence = [];
    private readonly Dictionary<string, List<string>> _linked = new() { ["1"] = [], ["2"] = [] };

    public YesEvidenceRuleTests()
    {
        RemoteTestUsers.Register(_host);
        _host.Sql.Queries[YesEvidenceRule.AppliesSql] = _ => [_newCase ? 1 : 0];
        _host.Sql.Queries[RemoteAssessmentController.RecordSql[..60]] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver"
            ? [new { Id = 6L, ZedId = Zed, Certification = "Silver", CertificationStatus = _nc > 0 ? 14 : _mode.StartsWith("Onsite", StringComparison.Ordinal) ? 13 : 9, NcCount = _nc,
                     SiteAssessorId = "ASSESSOR1", CoAssessorId = _co, ModeOfAssessment = _mode, Nc1Status = _nc > 0 ? 2 : 0 }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "Id") == "51" ? [new { Id = 51L, NcCount = _nc }] : [];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = _ => new[] { 701L, 702L }.Select(id => (object)new
        {
            RequirementRowId = 51L, Id = id, OptionCode = (id - 700).ToString(CultureInfo.InvariantCulture), OptionName = "Point " + id, ActionsNeeded = "Do it",
            SaAnswer = _site.GetValueOrDefault(id), SaRemarks = _remarks.GetValueOrDefault(id), SaActions = _site.GetValueOrDefault(id) is null or "Yes" ? null : "Do it",
        });
        // Checkpoint 1 has a mandatory document (uploaded and verified at the desktop), checkpoint 2 has none.
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 51L, Id = 81L, OptionCode = "1", EvidenceName = "Quality policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" }];
        _host.Sql.Queries[SiteEvidenceChecks.CapturedSql] = _ => _ofEvidence.Select(e => (object)new { Id = e.Key, SaPhotoIds = e.Value });
        _host.Sql.Queries[YesEvidenceRule.PicturesSql] = _ => _nc > 0
            ? [new { RequirementRowId = 51L, NcCount = _nc, OptionCode = "1", Pictures = _unitReply, Replied = false }]
            : _linked.Select(l => (object)new { RequirementRowId = 51L, NcCount = 0, OptionCode = l.Key, Pictures = l.Value.Count, Replied = false });
        _host.Sql.Queries[SitePictures.ReadSql] = _ => _linked.SelectMany(l => l.Value.Select(p => (object)new
        {
            RequirementRowId = 51L, OptionCode = l.Key, PhotoId = p, Name = "Policy board",
            Photo = $"https://old.example/mobileapi/SaPhotos/{Zed}/Silver/SiteTour/{p}.jpg", TimeStamp = "Dec 30, 2026 11:05 AM", Latitude = "28.5", Longitude = "77.2",
        }));
        // The unit's site tour: pictures 201 to 209.
        _host.Sql.Queries[SitePictures.TourSql] = args => JsonSerializer.Deserialize<long[]>(FakeSql.Arg(args, "Ids")!)!.Where(i => i is > 200 and < 210).Select(i => (object)i);
        _host.Sql.Executes[SitePictures.LinkSql] = (_, args) =>
        {
            _linked[FakeSql.Arg(args, "OptionCode")!] = [.. JsonSerializer.Deserialize<string[]>(FakeSql.Arg(args, "Keep")!)!];
            return 1;
        };
        _host.Sql.Executes[SiteEvidenceChecks.UpdateSql] = (_, args) =>
        {
            _ofEvidence[long.Parse(FakeSql.Arg(args, "Id")!, CultureInfo.InvariantCulture)] = FakeSql.Arg(args, "PhotoIds")!;
            return 1;
        };
        _host.Sql.Queries[RemoteAssessmentController.CoPartSql] = _ => [new { SectionCode = "1", RequirementId = 51L, IsOpen = 0 }];
        _host.Sql.Queries[RemoteAssessmentController.RequirementOwnerSql] = _ => _owner is null ? [] : [_owner];
        _host.Sql.Queries[RemoteAssessmentController.RoundRowsSql] = _ => [new { Id = 51L, Code = "1.1" }];
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: true)] = _ => ["Seen in the reply"];
        _host.Sql.Executes[CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Site, 0)] = Save;
        _host.Sql.Executes[CheckpointAnswers.SaveBatchStart] = Save;
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 10).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[0] = [new { ZedId = Zed, Certification = "Silver", EnterpriseName = "Acme", CertificationStatus = 9, NcCount = 0, SiteAssessorId = "ASSESSOR1" }];
            return FakeSql.Sets(sets);
        };
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ => FakeSql.Sets(Enumerable.Range(0, 16).Select(_ => (IEnumerable<object>)[]).ToArray());
    }

    public void Dispose() => _host.Dispose();

    private int Save(string sql, object? args)
    {
        for (var i = 0; FakeSql.Arg(args, "Id" + i) is { } id; i++)
        {
            var key = long.Parse(id, CultureInfo.InvariantCulture);
            _site[key] = FakeSql.Arg(args, "Answer" + i)!;
            _remarks[key] = FakeSql.Arg(args, "Remarks" + i);
        }
        return 1;
    }

    private Task<HttpClient> As(string user) => RemoteTestUsers.SignInAsync(_host, user);

    private static async Task Ok(HttpClient c, string path, object body)
    {
        var r = await c.PostAsJsonAsync(path, body);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{path} {JsonSerializer.Serialize(body)}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static async Task Refused(HttpClient c, string path, object body, string title)
    {
        var r = await c.PostAsJsonAsync(path, body);
        Assert.Equal((HttpStatusCode.BadRequest, title), (r.StatusCode, await r.ProblemTitle()));
    }

    [Theory]
    [InlineData("ASSESSOR1", null)]
    [InlineData("ASSESSOR1", "ASSESSOR1")]   // the lead's own parameter in a team of two
    [InlineData("ASSESSOR2", "ASSESSOR2")]   // the co-assessor's own parameter
    public async Task A_remote_yes_waits_for_the_picture_of_every_mandatory_evidence_and_a_remark(string user, string? owner)
    {
        (_co, _owner) = (owner is null ? null : "ASSESSOR2", owner);
        var c = await As(user);
        await Refused(c, One + "701", new { answer = "Yes", remarks = Seen }, "Checkpoint 1: Yes needs a picture of \"Quality policy\".");
        // An additional picture is not the mandatory evidence's.
        await Ok(c, One + "701/pictures", new { evidenceId = (long?)null, photoIds = new[] { 203 } });
        await Refused(c, One + "701", new { answer = "Yes", remarks = Seen }, "Checkpoint 1: Yes needs a picture of \"Quality policy\".");
        await Ok(c, One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } });
        Assert.Equal(["T201", "T203"], _linked["1"]);
        await Refused(c, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs at least one remark.");
        await Refused(c, One + "701", new { answer = "Yes", remarks = " • " }, "Checkpoint 1: Yes needs at least one remark.");
        Assert.Empty(_site);
        await Ok(c, One + "701", new { answer = "Yes", remarks = Seen });
        Assert.Equal("Yes", _site[701]);
        // A checkpoint with no evidence listed needs at least one picture.
        await Refused(c, One + "702", new { answer = "Yes", remarks = Seen }, "Checkpoint 2: Yes needs at least one picture.");
        await Ok(c, One + "702/pictures", new { evidenceId = (long?)null, photoIds = new[] { 202 } });
        await Ok(c, One + "702", new { answer = "Yes", remarks = Seen });
        // The whole requirement in one save follows the same rule.
        await Refused(c, Unit + "/requirements/51/checkpoints", new { answers = new object[] { new { id = 701, answer = "Yes", remarks = Seen }, new { id = 702, answer = "Yes" } } },
            "Checkpoint 2: Yes needs at least one remark.");
    }

    /// <summary>2027-01-02 (rule 77): as many pictures as the Admin had set when the case was paid.</summary>
    [Fact]
    public async Task The_admins_photo_limits_of_the_case_decide()
    {
        var c = await As("ASSESSOR1");
        long[] four = [201, 202, 203, 204], six = [201, 202, 203, 204, 205, 206];
        await Refused(c, One + "701/pictures", new { evidenceId = 81, photoIds = four }, "At most 3 pictures can be chosen here.");
        await Refused(c, One + "702/pictures", new { evidenceId = (long?)null, photoIds = six }, "At most 5 pictures can be chosen here.");
        _host.Sql.Queries[EvidencePhotoLimits.CaseSql] = _ => [new EvidencePhotoLimits.CaseRow
            { Value = "[{\"from\":\"2027-01-02T10:00:00\",\"listed\":4,\"free\":6}]", PaidOn = new DateTime(2027, 1, 3) }];
        await Ok(c, One + "701/pictures", new { evidenceId = 81, photoIds = four });
        await Ok(c, One + "702/pictures", new { evidenceId = (long?)null, photoIds = six });
        var rule = (await c.GetFromJsonAsync<JsonElement>(Unit)).GetProperty("evidenceRule");
        Assert.Equal((4, 6), (rule.GetProperty("maxPerEvidence").GetInt32(), rule.GetProperty("maxExtra").GetInt32()));
    }

    /// <summary>Rule 63 (the user: "Optional evidence: never blocks Yes, Partial or No"): only optional evidences listed, no picture taken.</summary>
    [Fact]
    public async Task Optional_evidences_never_hold_a_yes_back()
    {
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ => new[] { 81L, 82L }.Select(id => (object)new
            { RequirementRowId = 51L, Id = id, OptionCode = "1", EvidenceName = "Optional " + id, Mandatory = false, Uploaded = false, IsVerified = (string?)null });
        var c = await As("ASSESSOR1");
        await Refused(c, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs at least one remark.");
        await Ok(c, One + "701", new { answer = "Yes", remarks = Seen });
        // Checkpoint 2 has no evidence listed at all: one picture, as before.
        await Refused(c, One + "702", new { answer = "Yes", remarks = Seen }, "Checkpoint 2: Yes needs at least one picture.");
    }

    /// <summary>Rule 63: the picture of an optional evidence can be taken off a Yes again; a mandatory one's cannot be left empty.</summary>
    [Fact]
    public async Task An_optional_picture_can_be_taken_off_again()
    {
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 51L, Id = 81L, OptionCode = "1", EvidenceName = "Notice", Mandatory = false, Uploaded = false, IsVerified = (string?)null },
             new { RequirementRowId = 51L, Id = 82L, OptionCode = "2", EvidenceName = "Register", Mandatory = true, Uploaded = false, IsVerified = (string?)null }];
        var c = await As("ASSESSOR1");
        await Ok(c, One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } });
        await Ok(c, One + "701", new { answer = "Yes", remarks = Seen });
        _host.Sql.Executes[SiteEvidenceChecks.UpdateSql] = (_, args) =>
        {
            Assert.Equal(("81", "No", null), (FakeSql.Arg(args, "Id"), FakeSql.Arg(args, "Available"), FakeSql.Arg(args, "PhotoIds")));
            _ofEvidence.Remove(81);
            return 1;
        };
        await Ok(c, One + "701/pictures", new { evidenceId = 81, photoIds = Array.Empty<int>() });
        Assert.Empty(_linked["1"]);
        Assert.Empty(_ofEvidence);
        await Refused(c, One + "702/pictures", new { evidenceId = 82, photoIds = Array.Empty<int>() }, "Please choose a picture.");
    }

    /// <summary>Rule 63: the page is told which optional documents were not sent; a case paid before the rule is not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_page_is_told_which_optional_documents_are_missing(bool newCase)
    {
        _newCase = newCase;
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 10).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[0] = [new { ZedId = Zed, Certification = "Silver", EnterpriseName = "Acme", CertificationStatus = 9, NcCount = 0, SiteAssessorId = "ASSESSOR1" }];
            object Doc(int id, bool mandatory, string? sent) => new { Id = id, SectionCode = "1", RequirementCode = "1", EvidenceName = "Doc " + id, EvidenceType = mandatory, EvidenceId = 900 + id, SyncedDate = sent };
            sets[7] = [Doc(1, true, null), Doc(2, false, null), Doc(3, false, "May 01, 2026")];
            return FakeSql.Sets(sets);
        };
        var page = await (await As("ASSESSOR1")).GetFromJsonAsync<JsonElement>(Unit);
        var rows = page.GetProperty("evidences").EnumerateArray().ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(newCase ? ["2"] : Array.Empty<string>(),
            rows.Where(r => r.TryGetProperty("OptionalMissing", out var m) && m.GetBoolean()).Select(r => r.GetProperty("Id").ToString()));
    }

    [Theory]
    [InlineData("Partial")]
    [InlineData("No")]
    public async Task Partial_and_no_need_their_actions_but_no_picture(string answer)
    {
        var c = await As("ASSESSOR1");
        await Refused(c, One + "701", new { answer }, "Checkpoint 1: please tick the actions needed.");
        await Ok(c, One + "701", new { answer, actions = new[] { "Do it" } });
        Assert.Equal(answer, _site[701]);
    }

    [Fact]
    public async Task A_case_paid_before_the_rule_goes_on_as_it_was()
    {
        _newCase = false;
        var c = await As("ASSESSOR1");
        await Ok(c, One + "701", new { answer = "Yes" });
        await Ok(c, One + "702", new { answer = "Yes" });
        await Refused(c, One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } }, "Invalid request.");
        await Refused(c, Unit + "/tour-pictures", new { section = "", name = "Board", image = "data:image/jpeg;base64,/9j/4AAQSkZJRgAB" }, "Invalid request.");
        _host.Sql.Queries[SiteTourSections.PhotosSql] = _ => [];
        var check = await (await c.PostAsync(Unit + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean(), check.ToString());
        Assert.False((await c.GetFromJsonAsync<JsonElement>(Unit)).TryGetProperty("evidenceRule", out _));
    }

    /// <summary>The unit's phone may send a picture later: the page shows when it was taken. An earlier case is answered as before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_site_tour_picture_shows_the_time_it_was_taken(bool newCase)
    {
        _newCase = newCase;
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 16).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[6] = [new { Id = 201L, Name = "Board", Photo = $"https://old.example/mobileapi/SaPhotos/{Zed}/Silver/SiteTour/u1.jpg", TimeStamp = "Dec 30, 2026 11:05 AM", CreatedDate = new DateTime(2026, 12, 30, 12, 40, 0) }];
            return FakeSql.Sets(sets);
        };
        var picture = (await (await As("ASSESSOR1")).GetFromJsonAsync<JsonElement>(Unit)).GetProperty("siteTourPhotos")[0];
        Assert.EndsWith("/SiteTour/u1.jpg", picture.GetProperty("url").GetString());
        Assert.Equal(newCase ? "Dec 30, 2026 11:05 AM" : null, picture.TryGetProperty("takenAt", out var taken) ? taken.GetString() : null);
    }

    [Fact]
    public async Task Only_the_units_own_tour_pictures_and_the_checkpoints_own_evidence_are_taken()
    {
        var c = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync(One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 999 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync(One + "999/pictures", new { evidenceId = 81, photoIds = new[] { 201 } })).StatusCode);
        await Refused(c, One + "702/pictures", new { evidenceId = 81, photoIds = new[] { 201 } }, "Invalid request.");
        await Refused(c, One + "701/pictures", new { evidenceId = 81, photoIds = Array.Empty<int>() }, "Please choose a picture.");
        await Refused(c, One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201, 202, 203, 204 } }, "At most 3 pictures can be chosen here.");
        // The co-assessor's parameter is not the lead's to change, and another unit's assessor does not see it.
        (_co, _owner) = ("ASSESSOR2", "ASSESSOR2");
        Assert.NotEqual(HttpStatusCode.OK, (await c.PostAsJsonAsync(One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR3")).PostAsJsonAsync(One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } })).StatusCode);
        Assert.All(_linked.Values, Assert.Empty);
    }

    [Fact]
    public async Task The_page_gets_the_pictures_and_what_a_yes_needs()
    {
        var c = await As("ASSESSOR1");
        await Ok(c, One + "701/pictures", new { evidenceId = 81, photoIds = new[] { 201 } });
        var page = await c.GetFromJsonAsync<JsonElement>(Unit);
        var rule = page.GetProperty("evidenceRule");
        Assert.True(rule.GetProperty("fromTour").GetBoolean());
        var picture = Assert.Single(rule.GetProperty("pictures").EnumerateArray());
        Assert.Equal(("T201", "1"), (picture.GetProperty("id").GetString(), picture.GetProperty("optionCode").GetString()));
        Assert.StartsWith(Unit + "/files/", picture.GetProperty("url").GetString());
        var first = page.GetProperty("checkpoints")[0];
        Assert.True(first.GetProperty("yesNeeds").GetProperty("picture").GetBoolean());
        Assert.Equal("T201", first.GetProperty("evidences")[0].GetProperty("photoIds")[0].GetString());
    }

    /// <summary>The user: "Every minimum picture should be captured, then only the final submit will be done".</summary>
    [Fact]
    public async Task The_remote_final_submit_waits_for_the_evidence_and_the_minimum_pictures_of_the_tour()
    {
        var c = await As("ASSESSOR1");
        async Task<(bool Allowed, string? Message)> Check()
        {
            var e = await (await c.PostAsync(Unit + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
            return (e.GetProperty("allowed").GetBoolean(), e.GetProperty("message").GetString());
        }
        (_site[701], _remarks[701], _site[702]) = ("Yes", Seen, "Partial");
        _host.Sql.Queries[SiteTourSections.PhotosSql] = _ => [];
        Assert.Equal((false, "These checkpoints are Yes without their evidence or remark: 1.1.1. Please complete them before the final submit."), await Check());
        (_ofEvidence[81], _linked["1"]) = ("T201", ["T201"]);
        var (allowed, message) = await Check();
        Assert.False(allowed);
        Assert.StartsWith("The site tour needs more pictures before the final submit: ", message);
        var refused = await c.PostAsJsonAsync(Unit + "/final-submit", new
        {
            checklist = SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id).ToArray(), comments = "Done",
        });
        Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, x => x.Name == "SP_ASSESSMENT_RA_FINAL_SUBMIT");
        _host.Sql.Queries[SiteTourSections.PhotosSql] = _ => SiteTourSections.Defaults.SelectMany((s, i) => Enumerable.Range(1, s.Min)
            .Select(n => (object)new { PhotoId = $"{s.Id}-{n}", Name = $"{i + 1}. {s.Title} - photo {n}" }));
        Assert.True((await Check()).Allowed, (await Check()).Message);
    }

    [Fact]
    public async Task An_onsite_yes_reviewed_on_the_web_keeps_the_apps_pictures_and_needs_its_remark()
    {
        _mode = "Onsite Assessment";
        _host.Sql.Queries[SiteAppAnswers.CheckpointsSql] = _ => [new { Id = 701L, Answer = "Yes" }, new { Id = 702L, Answer = "Yes" }];
        var c = await As("ASSESSOR1");
        await Refused(c, One + "701", new { answer = "Yes", remarks = Seen }, "Checkpoint 1: Yes needs a picture of \"Quality policy\".");
        (_ofEvidence[81], _linked["1"]) = ("p1", ["p1"]);
        await Refused(c, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs at least one remark.");
        await Ok(c, One + "701", new { answer = "Yes", remarks = Seen });
        // No site tour to choose from: the pictures came with the app.
        Assert.False((await c.GetFromJsonAsync<JsonElement>(Unit)).GetProperty("evidenceRule").GetProperty("fromTour").GetBoolean());
    }

    [Theory]
    [InlineData("Remote Assessment")]
    [InlineData("Onsite Assessment")]
    public async Task In_an_nc_round_the_units_reply_is_the_evidence(string mode)
    {
        (_mode, _nc) = (mode, 1);
        var c = await As("ASSESSOR1");
        await Refused(c, One + "701", new { answer = "Yes", remarks = Seen }, "Checkpoint 1: Yes needs the unit's evidence for this NC; it has not sent any.");
        _unitReply = 1;
        await Refused(c, One + "701", new { answer = "Yes" }, "Checkpoint 1: Yes needs at least one remark.");
        await Ok(c, One + "701", new { answer = "Yes", remarks = Seen });
        _newCase = false;
        _unitReply = 0;
        await Ok(c, One + "701", new { answer = "Yes" });
    }

    [Fact]
    public void Handholding_needs_a_photo_only_and_a_desktop_only_case_a_remark_only()
    {
        var c = new CheckpointAnswers.Checkpoint(1, 51, "1", "Point", [], [], null, null, null, null, null);
        var handholding = c with { YesNeeds = new YesEvidenceRule.Needs(false, true) };
        Assert.Equal("Yes needs evidence; please add a photo of it to this requirement first.", YesEvidenceRule.Problem(handholding, CheckpointAnswers.Stage.Baseline, null, false, null));
        Assert.Null(YesEvidenceRule.Problem(handholding, CheckpointAnswers.Stage.Baseline, null, true, null));
        // Rule 63: evidence by evidence.
        CheckpointAnswers.Evidence E(long id, string name, bool mandatory) => new(id, name, mandatory, false, null);
        string? Of(IReadOnlyList<string>? photoIds, IReadOnlyList<HandholdingPhotos.Photo> photos, params CheckpointAnswers.Evidence[] evidences) =>
            YesEvidenceRule.Problem(HandholdingPhotos.Mark([handholding with { Evidences = evidences }], photos, _ => photoIds)[0],
                CheckpointAnswers.Stage.Review1, null, photos.Count > 0, null, photoIds);
        HandholdingPhotos.Photo P(string id, string? name) => new() { PhotoId = id, Name = name };
        const string needsPolicy = "Yes needs a picture of \"Policy\".";
        Assert.Equal(needsPolicy, Of(null, [], E(1, "Policy", true), E(2, "Notice", false)));
        Assert.Equal(needsPolicy, Of(null, [P("a", "Notice")], E(1, "Policy", true), E(2, "Notice", false)));
        Assert.Null(Of(null, [P("a", " policy ")], E(1, "Policy", true), E(2, "Notice", false)));
        Assert.Equal(needsPolicy, Of(["b"], [P("a", "Policy"), P("b", "Notice")], E(1, "Policy", true)));   // taken for another checkpoint
        Assert.Null(Of([], [], E(2, "Notice", false)));
        Assert.Null(Of(["a"], [P("a", new string('x', 200))], E(1, new string('x', 260), true)));           // the name as it is stored
        var desktop = c with { YesNeeds = new YesEvidenceRule.Needs(true, false) };
        Assert.Equal("Yes needs at least one remark.", YesEvidenceRule.Problem(desktop, CheckpointAnswers.Stage.Desktop, "", false, null));
        Assert.Null(YesEvidenceRule.Problem(desktop, CheckpointAnswers.Stage.Desktop, "Checked", false, null));
        Assert.Null(YesEvidenceRule.Problem(c, CheckpointAnswers.Stage.Desktop, null, false, null));
    }
}
