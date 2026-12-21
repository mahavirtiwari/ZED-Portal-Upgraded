using System.Text.Json;
using Zed.Core.Assessment;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-21 (migration 0263; approved design msme-app-nc-reply-design.html): the unit replies to an NC round per raised checkpoint
/// (Msme/SubmitNcCheckpoint: live camera photos, one per request, and a comment), the requirement's own reply follows for the staff
/// pages and the legacy procedures, and the close (FinalSubmit) waits until every raised checkpoint has its reply, never holding an
/// old case whose raised checkpoints are not known.
/// </summary>
public sealed class MsmeAppNcCheckpointTests : MsmeAppTestBase
{
    private const string Level = "Silver";

    /// <summary>NC 1 open on requirement 1.2 (row 220, evidence 88001); <paramref name="raised"/>: option code → answer of round 0.</summary>
    private void OpenRound(params (string Option, string Answer)[] raised)
    {
        Stage(Level, 2, ncCount: 1, ncStatus: 1);
        Host.Sql.Queries[NcCheckpointReplies.RequirementSql] = _ => [new { SectionCode = "1", RequirementCode = "2", NcCount = 1 }];
        Host.Sql.Procs["SP_APP_MSME_GET_EVIDENCE_ID"] = _ => FakeSql.Sets([new { EvidenceId = "88001" }]);
        Host.Sql.Queries[NcRaisedCheckpoints.Sql("dbo")] = _ => raised
            .Select(r => (object)new { RequirementRowId = 220L, SectionCode = "1", RequirementCode = "2", OptionCode = r.Option, DaAnswer = r.Answer,
                SaAnswer = (string?)null, DaRemarks = $"remark {r.Option}", SaRemarks = (string?)null })
            .ToList();
    }

    /// <summary>The open round's checkpoint rows of the requirement: options 1 and 2, with the replies saved so far.</summary>
    private readonly Dictionary<string, string> _replies = [];

    private void RoundRows(bool requirementReplied = false) =>
        Host.Sql.Queries[NcCheckpointReplies.RoundSql] = _ => new[] { "1", "2" }
            .Select(o => (object)new
            {
                RequirementId = 220, SectionCode = "1", RequirementCode = "2", OptionCode = o,
                Comment = _replies.GetValueOrDefault(o), Replied = _replies.ContainsKey(o), RequirementReplied = requirementReplied,
            })
            .ToList();

    private MultipartFormDataContent Form(string option, string photoJson, bool isFirst = true, bool isLast = true, string? comment = "Register started")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "userName" },
            { new StringContent(Level), "certificationType" },
            { new StringContent("220"), "requirementId" },
            { new StringContent(option), "optionCode" },
            { new StringContent(isFirst ? "true" : "false"), "isFirst" },
            { new StringContent(isLast ? "true" : "false"), "isLast" },
            { new StringContent(photoJson), "photo" },
        };
        if (comment is not null) form.Add(new StringContent(comment), "msmeRemarks");
        return form;
    }

    private void SaveCommentsAsTheDatabaseWould() =>
        Host.Sql.Procs[NcCheckpointReplies.CommentSql] = args =>
        {
            _replies[FakeSql.Arg(args, "OptionCode")!] = FakeSql.Arg(args, "Comment")!;
            return FakeSql.Sets();
        };

    private void ThePhotosOfTheRequirement(params string[] files) =>
        Host.Sql.Procs["SP_APP_MSME_GET_REQUIREMENT_PHOTOS"] = _ => FakeSql.Sets(files.Select(f => (object)new { PhotoPath = f }).ToArray());

    [Fact]
    public async Task A_checkpoint_reply_stores_its_photo_and_comment_and_completes_the_requirements_reply()
    {
        OpenRound(("1", "No"), ("2", "Yes"));
        RoundRows();
        SaveCommentsAsTheDatabaseWould();
        ThePhotosOfTheRequirement("c1.jpg");

        AssertOk(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c1","photo":"{{PngBase64}}","timeStamp":"Dec 21, 2026 4:05 PM","latitude":"22.3","longitude":"70.8"}""")));

        Assert.True(File.Exists(StoragePath("Photos", ZedId, Level, "Evidences", "c1.jpg")));
        Assert.True(IsPdf(StoragePath("Photos", ZedId, Level, "Evidences", "88001.pdf")));
        var photo = Args(NcCheckpointReplies.PhotoSql);
        Assert.Equal(("1", "True", "c1", "jpg", "1", Level, "220"),
            (FakeSql.Arg(photo, "OptionCode"), FakeSql.Arg(photo, "IsFirst"), FakeSql.Arg(photo, "PhotoId"), FakeSql.Arg(photo, "Extension"),
             FakeSql.Arg(photo, "NcCount"), FakeSql.Arg(photo, "Certification"), FakeSql.Arg(photo, "RequirementId")));
        Assert.Equal("22.3", FakeSql.Arg(photo, "Latitude"));
        Assert.Equal("Register started", FakeSql.Arg(Args(NcCheckpointReplies.CommentSql), "Comment"));
        var requirement = Args(NcCheckpointReplies.RequirementReplySql);
        Assert.Equal("Checkpoint 1: Register started", FakeSql.Arg(requirement, "Remarks"));
        // The only raised checkpoint has its reply: the requirement's evidence counts as synced.
        Assert.Equal("True", FakeSql.Arg(requirement, "Complete"));
        // The old requirement procedure is not used.
        Assert.Empty(CallsTo("SP_APP_MSME_INSERT_REQUIREMENT"));
    }

    [Fact]
    public async Task The_requirement_waits_for_its_other_raised_checkpoint_and_a_photo_before_the_last_writes_no_comment()
    {
        OpenRound(("1", "No"), ("2", "Partial"));
        RoundRows();
        SaveCommentsAsTheDatabaseWould();
        ThePhotosOfTheRequirement("c1.jpg", "c2.jpg");

        AssertOk(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c1","photo":"{{PngBase64}}"}""", isFirst: true, isLast: false)));
        Assert.Empty(CallsTo(NcCheckpointReplies.CommentSql));
        AssertOk(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c2","photo":"{{PngBase64}}"}""", isFirst: false, isLast: true)));

        Assert.Equal(["True", "False"], CallsTo(NcCheckpointReplies.PhotoSql).Select(c => FakeSql.Arg(c.Args, "IsFirst")));
        Assert.True(IsPdf(StoragePath("Photos", ZedId, Level, "Evidences", "88001.pdf")));
        Assert.Equal("False", FakeSql.Arg(Args(NcCheckpointReplies.RequirementReplySql), "Complete"));
    }

    [Fact]
    public async Task A_checkpoint_the_round_did_not_raise_a_pdf_or_a_last_photo_without_comment_is_refused()
    {
        OpenRound(("1", "No"), ("2", "Yes"));
        RoundRows();

        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("2", $$"""{"photoId":"c9","photo":"{{PngBase64}}"}""")), "This checkpoint has no open non-conformance.");
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("7", $$"""{"photoId":"c9","photo":"{{PngBase64}}"}""")), "This checkpoint has no open non-conformance.");
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c9","photo":"{{PngBase64}}","isPdf":true}""")), "Please take the photos with the camera.");
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c9","photo":"{{PngBase64}}"}""", comment: " ")),
            "Please write your comment on this non-conformance.");
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c9","photo":"{{PngBase64}}"}""", comment: new string('x', 501))),
            "The comment can have at most 500 characters.");

        Assert.Empty(CallsTo(NcCheckpointReplies.PhotoSql));
        Assert.False(File.Exists(StoragePath("Photos", ZedId, Level, "Evidences", "c9.jpg")));
    }

    [Fact]
    public async Task A_reply_is_refused_when_the_nc_is_not_open_or_the_requirement_is_not_in_the_round()
    {
        Stage(Level, 2, ncCount: 1, ncStatus: 2);
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c1","photo":"{{PngBase64}}"}""")), "Invalid Details.");

        OpenRound(("1", "No"));
        Host.Sql.Queries[NcCheckpointReplies.RequirementSql] = _ => [];
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Form("1", $$"""{"photoId":"c1","photo":"{{PngBase64}}"}""")), "This requirement has no open non-conformance.");
        Assert.Empty(CallsTo(NcCheckpointReplies.PhotoSql));
    }

    private void CloseProcs()
    {
        Host.Sql.Procs["SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }]);
        Host.Sql.Procs["SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY"] = _ => FakeSql.Sets([], [], []);
        Host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["EmailId"] = "unit@example.com", ["EnterpriseName"] = "Acme", ["NcCount"] = 1, ["AssessorEmailId"] = "assessor@example.com",
        }]);
    }

    private Task<JsonElement> Close() => Post("/Msme/FinalSubmit", Json($$"""{"userName":"{{ZedId}}","certificationType":"{{Level}}"}"""));

    [Fact]
    public async Task The_close_waits_for_every_raised_checkpoints_reply()
    {
        OpenRound(("1", "No"), ("2", "Partial"));
        RoundRows();
        CloseProcs();
        AssertFail(await Close(), "Please reply to all 2 non-conformances before you close them (1.2 checkpoint 1, 1.2 checkpoint 2).");
        Assert.Empty(CallsTo("SP_APP_MSME_FINAL_SUBMIT"));
        var round = Host.Sql.Calls.First(c => c.Name == NcCheckpointReplies.RoundSql);
        Assert.Equal((ZedId, Level), (FakeSql.Arg(round.Args, "ZedId"), FakeSql.Arg(round.Args, "Certification")));

        _replies["1"] = "fixed";
        AssertFail(await Close(), "Please reply to the non-conformance on 1.2 checkpoint 2 before you close the non-conformances.");

        _replies["2"] = "fixed too";
        AssertOk(await Close());
        Assert.Single(CallsTo("SP_APP_MSME_FINAL_SUBMIT"));
    }

    [Fact]
    public async Task The_close_does_not_hold_an_old_case_or_a_requirement_answered_as_a_whole()
    {
        // Raised checkpoints not known (an old round): the legacy checks only.
        OpenRound();
        RoundRows();
        CloseProcs();
        AssertOk(await Close());

        // An older app answered the requirement as a whole (reply photos without a checkpoint).
        OpenRound(("1", "No"));
        RoundRows(requirementReplied: true);
        AssertOk(await Close());

        // The check cannot run (a database before 0263): the close is not held.
        RoundRows();
        Host.Sql.Queries[NcCheckpointReplies.RoundSql] = _ => throw new FakeDbException("Invalid column name 'MsmeRepliedOn'.");
        AssertOk(await Close());
        Assert.Equal(3, CallsTo("SP_APP_MSME_FINAL_SUBMIT").Count);
    }

    [Fact]
    public async Task Nc_details_carry_each_raised_checkpoints_answer_remark_and_reply_and_the_last_day()
    {
        Stage(Level, 2, ncCount: 1, ncStatus: 1);
        Host.Sql.Procs["SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"] = _ => FakeSql.Sets(
            [], [],
            [new { Id = 1, SectionCode = "1", SectionName = "Leadership" }],
            [new { Id = 220, SectionCode = "1", RequirementCode = "2", RequirementName = "Roles", AssessorRemarks = "chart" }],
            [new { Id = 30, SectionCode = "1", RequirementCode = "2", OptionCode = "1", OptionName = "Chart approved" },
             new { Id = 31, SectionCode = "1", RequirementCode = "2", OptionCode = "2", OptionName = "Roles communicated" }],
            []);
        Host.Sql.Queries[NcRaisedCheckpoints.Sql("dbo")] = _ =>
        [
            new { RequirementRowId = 220L, SectionCode = "1", RequirementCode = "2", OptionCode = "1", DaAnswer = "Partial", SaAnswer = (string?)null, DaRemarks = "Chart not signed", SaRemarks = (string?)null },
            new { RequirementRowId = 220L, SectionCode = "1", RequirementCode = "2", OptionCode = "2", DaAnswer = "Yes", SaAnswer = (string?)null, DaRemarks = (string?)null, SaRemarks = (string?)null },
        ];
        Host.Sql.Queries[NcCheckpointReplies.RepliesSql] = _ =>
        [
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "1", Comment = "Signed now", RepliedOn = (DateTime?)new DateTime(2026, 12, 21) },
            // Another round's reply: not this round's.
            new { NcCount = 0, SectionCode = "1", RequirementCode = "2", OptionCode = "2", Comment = "old", RepliedOn = (DateTime?)new DateTime(2026, 11, 1) },
        ];
        Host.Sql.Queries[NcCheckpointReplies.PhotosSql] = _ =>
        [
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "1", PhotoId = "c1", Extension = "jpg", TimeStamp = "t", Latitude = "22.3", Longitude = "70.8", Id = 5L },
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "1", PhotoId = "c2", Extension = "jpg", TimeStamp = "t", Latitude = (string?)null, Longitude = (string?)null, Id = 6L },
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "1", PhotoId = "../evil", Extension = "jpg", TimeStamp = "t", Latitude = (string?)null, Longitude = (string?)null, Id = 7L },
        ];
        Host.Sql.Queries["SELECT TOP (1) NcFinalClosureDt"] = _ => [(DateTime?)new DateTime(2027, 2, 19, 23, 59, 0)];

        var e = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"{{Level}}","ncCount":"1"}"""));
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal("2027-02-19", e.GetProperty("ncDueDate").GetString());
        var options = e.GetProperty("parameters")[0].GetProperty("requirements")[0].GetProperty("options");
        var one = options[0];
        Assert.True(one.GetProperty("ncRaised").GetBoolean());
        Assert.Equal("Partial", one.GetProperty("ncAnswer").GetString());
        Assert.Equal("Chart not signed", one.GetProperty("ncRemarks").GetString());
        Assert.Equal("Signed now", one.GetProperty("ncReply").GetString());
        Assert.Equal(2, one.GetProperty("ncReplyPhotos").GetInt32());
        var two = options[1];
        foreach (var name in new[] { "ncRaised", "ncAnswer", "ncRemarks", "ncReply", "ncReplyPhotos" }) Assert.False(two.TryGetProperty(name, out _), name);
    }

    [Fact]
    public void The_requirements_remarks_and_the_missing_list_follow_the_checkpoints_order()
    {
        NcCheckpointReplies.RoundRow Row(string o, string? comment, bool requirementReplied = false) => new()
        {
            RequirementId = 220, SectionCode = "1", RequirementCode = "2", OptionCode = o, Comment = comment, Replied = comment is not null,
            RequirementReplied = requirementReplied,
        };
        Assert.Equal("Checkpoint 1: a\nCheckpoint 3: c", NcCheckpointReplies.RequirementRemarks([Row("1", "a"), Row("2", null), Row("3", "c")]));
        Assert.Null(NcCheckpointReplies.RequirementRemarks([Row("1", null)]));
        var raised = NcRaisedCheckpoints.Build(
        [
            new() { RequirementRowId = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "01", DaAnswer = "No" },
            new() { RequirementRowId = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", DaAnswer = "partial", DaRemarks = " see " },
        ]);
        Assert.Equal("Partial", raised.Answer("1", "2", "3"));
        Assert.Equal("see", raised.Remarks("1", "2", "3"));
        Assert.True(raised.IsRaised("1", "2", "1"));
        Assert.Equal([new NcCheckpointReplies.Missing("1", "2", 3)], NcCheckpointReplies.Unanswered([Row("1", "a"), Row("2", null), Row("3", null)], raised));
        Assert.Empty(NcCheckpointReplies.Unanswered([Row("1", null, requirementReplied: true), Row("3", null, requirementReplied: true)], raised));
    }
}
