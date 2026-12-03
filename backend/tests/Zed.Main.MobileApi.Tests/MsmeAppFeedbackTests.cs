using System.Text.Json;
using Zed.Core.Feedback;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-03 (the product owner approved the Feedback module): the ZED MSME app's feedback card, answers and tickets.</summary>
public sealed class MsmeAppFeedbackTests : MsmeAppTestBase
{
    private static object Due(int id, string zedId, string status = "Pending") => new
    {
        Id = id, ZedId = zedId, StepKey = "milestone", SourceSystem = "Consultancy", SourceId = 40, Level = "Gold", Milestone = (int?)2,
        SchemeCode = (string?)null, Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 3, 4, 30, 0), MailedOn = (DateTime?)null, Status = status,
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
        Host.Sql.Queries[FeedbackStore.CategoriesSql] = _ => [new { Id = 4, Category = "Suggestion", Name = "App", Enabled = true, SortOrder = 1 }];
        Host.Sql.Queries[FeedbackStore.CreateTicketSql] = _ => [new { Id = 12, TicketNo = "FB000012" }];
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
        Assert.Equal("App", e.GetProperty("categories")[0].GetProperty("name").GetString());
        Assert.Equal(ZedId, FakeSql.Arg(Args(FeedbackStore.PendingSql), "ZedId"));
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
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":6,"stars":4}""")), "This feedback is no longer asked.");
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"stars":0}""")), "Please choose from 1 to 5 stars.");
        AssertFail(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"stars":3,"reasons":["Other"]}""")), "Please choose the reasons from the list.");
        Assert.Empty(CallsTo(FeedbackStore.AnswerSql));
        AssertOk(await Post("/Msme/SubmitFeedback", Json($$"""{"userName":"{{ZedId}}","id":5,"stars":5,"reasons":["Timely"],"comment":"Good"}""")));
        var saved = Args(FeedbackStore.AnswerSql);
        Assert.Equal(("5", "5", "Timely", "App"), (FakeSql.Arg(saved, "Id"), FakeSql.Arg(saved, "Stars"), FakeSql.Arg(saved, "Reasons"), FakeSql.Arg(saved, "Channel")));

        AssertOk(await Post("/Msme/SkipFeedback", Json($$"""{"userName":"{{ZedId}}","id":5}""")));
        Assert.Equal(ZedId, FakeSql.Arg(Args(FeedbackStore.SkipSql), "ZedId"));
    }

    [Fact]
    public async Task A_ticket_from_the_app_is_saved_with_its_file()
    {
        await UseAppTokenAsync();
        MultipartFormDataContent Form(byte[]? file = null)
        {
            var f = new MultipartFormDataContent
            {
                { new StringContent(ZedId), "userName" }, { new StringContent("Suggestion"), "category" }, { new StringContent("4"), "categoryId" },
                { new StringContent("Dark mode"), "subject" }, { new StringContent("Please add it."), "message" },
            };
            if (file is not null) f.Add(new ByteArrayContent(file), "file_data", "a.png");
            return f;
        }
        AssertFail(await Post("/Msme/SubmitFeedbackTicket", Form("GIF89a"u8.ToArray())), FeedbackAttachments.Problem);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        var e = await Post("/Msme/SubmitFeedbackTicket", Form(png));
        AssertOk(e);
        Assert.Equal("FB000012", e.GetProperty("ticketNo").GetString());
        var create = Args(FeedbackStore.CreateTicketSql);
        Assert.Equal((ZedId, "Suggestion", "4", "App"), (FakeSql.Arg(create, "ZedId"), FakeSql.Arg(create, "Category"), FakeSql.Arg(create, "CategoryId"), FakeSql.Arg(create, "Channel")));
        var name = FakeSql.Arg(create, "AttachmentName")!;
        Assert.Matches(@"^\d{17}[0-9a-f]{8}\.png$", name);
        Assert.True(File.Exists(Path.Combine(Host.StorageRoot, "Photos", ZedId, "Feedback", name)));
    }
}
