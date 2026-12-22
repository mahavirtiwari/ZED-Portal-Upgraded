using System.Text.Json;
using Zed.Core.Feedback;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-03 (the product owner approved the Feedback module): the ZED MSME app's feedback card and answers. 2026-12-09: each card
/// carries its step's form; the answers come field by field (an older app's stars and reason ticks still work); no tickets.
/// </summary>
public sealed class MsmeAppFeedbackTests : MsmeAppTestBase
{
    private static object Due(int id, string zedId, string status = "Pending") => new
    {
        Id = id, ZedId = zedId, StepKey = "milestone", SourceSystem = "Consultancy", SourceId = 40, Level = "Gold", Milestone = (int?)2,
        SchemeCode = (string?)null, Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 3, 4, 30, 0), MailedOn = (DateTime?)null, Status = status,
    };

    private static object Field(int id, string key, string label, string type, string? options, bool required) => new
    {
        Id = id, StepKey = "milestone", FieldKey = key, Label = label, FieldType = type, Options = options, Required = required, Enabled = true, SortOrder = id,
    };

    public MsmeAppFeedbackTests()
    {
        Host.Sql.Queries[FeedbackStore.StepsSql] = _ =>
        [
            new { StepKey = "milestone", Enabled = true, Question = "How helpful was this milestone?", Reasons = "Helpful consultant\nTimely", SortOrder = 3, UpdatedBy = (string?)null, UpdatedOn = (DateTime?)null },
        ];
        Host.Sql.Queries[FeedbackStore.PendingSql] = _ => [Due(5, ZedId)];
        Host.Sql.Queries[FeedbackStore.DueSql] = args => FakeSql.Arg(args, "Id") switch { "5" => [Due(5, ZedId)], "6" => [Due(6, "ZEDOTHER00001")], _ => [] };
        Host.Sql.Queries[FeedbackStore.AnswerSql] = _ => [1];
        Host.Sql.Queries[FeedbackForms.FieldsSql] = _ =>
        [
            Field(1, "overall", "How helpful was this milestone?", "rating", null, true),
            Field(2, "reasons", "What stood out?", "multichoice", "Helpful consultant" + "\n" + "Timely", false),
            Field(3, "again", "Would you work with them again?", "yesno", null, true),
            Field(4, "comment", "Anything else?", "comment", null, false),
        ];
    }

    [Fact]
    public async Task The_home_card_gets_the_unit_s_items_in_indian_time()
    {
        await UseAppTokenAsync();
        var e = await Post("/Msme/GetFeedback", Json($$"""{"userName":"{{ZedId}}"}"""));
        AssertOk(e);
        var item = Assert.Single(e.GetProperty("pending").EnumerateArray());
        Assert.Equal((5, "milestone", 2, "03-12-2026 10:00", 2),
            (item.GetProperty("id").GetInt32(), item.GetProperty("step").GetString(), item.GetProperty("milestone").GetInt32(),
             item.GetProperty("createdOn").GetString(), item.GetProperty("reasons").GetArrayLength()));
        Assert.Equal(["rating", "multichoice", "yesno", "comment"], item.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("type").GetString()));
        Assert.Equal(("again", true), (item.GetProperty("fields")[2].GetProperty("key").GetString(), item.GetProperty("fields")[2].GetProperty("required").GetBoolean()));
        Assert.Equal(0, e.GetProperty("tickets").GetArrayLength());
        Assert.Equal(ZedId, FakeSql.Arg(Args(FeedbackStore.PendingSql), "ZedId"));
    }

    [Fact]
    public async Task An_added_form_s_card_sends_its_name_as_the_step_for_an_older_app()
    {
        // 2026-12-09 (migration 0153): a form the Admin added; an older app titles an unknown step by the step itself.
        Host.Sql.Queries[FeedbackStore.StepsSql] = _ =>
        [
            new FeedbackStepRow("form_3", true, "How was the visit?", null, 9, null, null, "Consultant visit", "Handholding", null, "13", true, true, DateTime.Now, null),
        ];
        Host.Sql.Queries[FeedbackStore.PendingSql] = _ =>
        [
            new
            {
            Id = 5, ZedId, StepKey = "form_3", SourceSystem = "Consultancy", SourceId = 45, Level = "Gold", Milestone = (int?)2,
            SchemeCode = (string?)null, Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 3, 4, 30, 0), MailedOn = (DateTime?)null, Status = "Pending",
            },
        ];
        Host.Sql.Queries[FeedbackForms.FieldsSql] = _ =>
        [
            new { Id = 1, StepKey = "form_3", FieldKey = "overall", Label = "How was the visit?", FieldType = "rating", Options = (string?)null, Required = true, Enabled = true, SortOrder = 1 },
        ];
        await UseAppTokenAsync();
        var e = await Post("/Msme/GetFeedback", Json($$"""{"userName":"{{ZedId}}"}"""));
        AssertOk(e);
        var item = Assert.Single(e.GetProperty("pending").EnumerateArray());
        Assert.Equal(("Consultant visit", "Consultant visit", "Handholding", 1),
            (item.GetProperty("step").GetString(), item.GetProperty("name").GetString(), item.GetProperty("module").GetString(), item.GetProperty("fields").GetArrayLength()));
    }

    /// <summary>
    /// 2026-12-22 (the user: "Please keep the same for the app also"; approved design): the "To give" tab's items, a skipped one too,
    /// and the "Given" tab's feedback with its stage, Indian times, where it was given and its answers; an older app reads only pending.
    /// </summary>
    [Fact]
    public async Task The_app_gets_the_waiting_and_the_given_feedback()
    {
        Host.Sql.Queries[FeedbackStore.WaitingSql] = _ => [Due(5, ZedId), Due(7, ZedId, "Skipped")];
        Host.Sql.Queries[FeedbackStore.GivenSql] = _ =>
        [
            new GivenFeedbackRow(9, "milestone", "Gold", 1, null, null, new DateTime(2026, 12, 1, 4, 30, 0), "Deliverables accepted by the MSME",
                new DateTime(2026, 12, 2, 6, 0, 0), "Web", 5, null, null,
                FeedbackForms.Serialize([new FeedbackAnswer("overall", "How helpful was this milestone?", "rating", "5"), new FeedbackAnswer("reasons", "What stood out?", "multichoice", null, ["Timely"])])),
        ];
        await UseAppTokenAsync();
        var e = await Post("/Msme/GetFeedback", Json($$"""{"userName":"{{ZedId}}"}"""));
        AssertOk(e);
        Assert.Equal(1, e.GetProperty("pending").GetArrayLength());
        Assert.Equal(["Pending", "Skipped"], e.GetProperty("waiting").EnumerateArray().Select(w => w.GetProperty("status").GetString()));
        var g = Assert.Single(e.GetProperty("given").EnumerateArray());
        Assert.Equal((9, "Handholding", "Deliverables accepted by the MSME", "01-12-2026 10:00", "02-12-2026 11:30", "Web", 5),
            (g.GetProperty("id").GetInt32(), g.GetProperty("module").GetString(), g.GetProperty("stageName").GetString(), g.GetProperty("askedOn").GetString(),
             g.GetProperty("givenOn").GetString(), g.GetProperty("channel").GetString(), g.GetProperty("stars").GetInt32()));
        var answers = g.GetProperty("answers").EnumerateArray().ToList();
        Assert.Equal(("rating", "5"), (answers[0].GetProperty("type").GetString(), answers[0].GetProperty("value").GetString()));
        Assert.Equal("Timely", answers[1].GetProperty("values")[0].GetString());
        Assert.Equal(ZedId, FakeSql.Arg(Args(FeedbackStore.GivenSql), "ZedId"));
    }

    [Fact]
    public async Task Needs_the_app_token()
    {
        var e = await Post("/Msme/GetFeedback", Json($$"""{"userName":"{{ZedId}}"}"""));
        Assert.NotEqual("1", e.GetProperty("status").GetString());
        Assert.Empty(CallsTo(FeedbackStore.PendingSql));
    }

    [Fact]
    public async Task An_answer_is_saved_for_the_unit_s_own_item_only()
    {
        await UseAppTokenAsync();
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":6,"answers":{"overall":4} }""")), "This feedback is no longer asked.");
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"answers":{"overall":0,"again":"Yes"} }""")),
            "\"How helpful was this milestone?\": please choose from 1 to 5 stars.");
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"answers":{"overall":3} }""")), "\"Would you work with them again?\": please answer Yes or No.");
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"answers":{"overall":3,"again":"Yes","reasons":["Other"]} }""")),
            "\"What stood out?\": please choose from the list.");
        Assert.Empty(CallsTo(FeedbackStore.AnswerSql));
        AssertOk(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"answers":{"overall":5,"again":"Yes","reasons":["Timely"],"comment":"Good"} }""")));
        var saved = Args(FeedbackStore.AnswerSql);
        Assert.Equal(("5", "5", "Timely", "App"), (FakeSql.Arg(saved, "Id"), FakeSql.Arg(saved, "Stars"), FakeSql.Arg(saved, "Reasons"), FakeSql.Arg(saved, "Channel")));
        Assert.Equal("Yes", FeedbackForms.Parse(FakeSql.Arg(saved, "Answers")).Single(a => a.Key == "again").Value);

        // 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login."): an older app's "Not now" answers
        // OK (no error on its screen) and changes nothing; the item comes back on its next load.
        var before = Host.Sql.Calls.Count;
        AssertOk(await Post("/Msme/SkipFeedback", Json($$"""{"userName":"{{ZedId}}","id":5}""")));
        Assert.DoesNotContain(Host.Sql.Calls.Skip(before), c => c.Name.Contains("UPDATE dbo.FeedbackDue", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task An_older_app_s_stars_and_reasons_are_mapped_onto_the_form()
    {
        // A form whose required fields an older app can fill: stars, reason ticks and a comment.
        Host.Sql.Queries[FeedbackForms.FieldsSql] = _ =>
        [
            Field(1, "overall", "How helpful was this milestone?", "rating", null, true),
            Field(2, "reasons", "What stood out?", "multichoice", "Helpful consultant" + "\n" + "Timely", false),
            Field(4, "comment", "Anything else?", "comment", null, false),
        ];
        await UseAppTokenAsync();
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"stars":0}""")), "\"How helpful was this milestone?\": please choose from 1 to 5 stars.");
        AssertOk(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"stars":4,"reasons":["Timely"],"comment":"Fine"}""")));
        var saved = Args(FeedbackStore.AnswerSql);
        Assert.Equal(("4", "Timely", "Fine"), (FakeSql.Arg(saved, "Stars"), FakeSql.Arg(saved, "Reasons"), FakeSql.Arg(saved, "Comment")));
    }

    [Fact]
    public async Task An_older_app_s_ticket_is_refused_with_a_message()
    {
        await UseAppTokenAsync();
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "userName" }, { new StringContent("Suggestion"), "category" }, { new StringContent("Dark mode"), "subject" }, { new StringContent("Please add it."), "message" },
        };
        AssertFail(await Post("/Msme/SubmitFeedbackTicket", form), "Feedback is now asked after each step of your case. Please answer the feedback cards on your home screen.");
    }
}
