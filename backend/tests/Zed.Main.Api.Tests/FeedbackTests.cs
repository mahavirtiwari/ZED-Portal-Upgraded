using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Main.Api.Tests.Staff;
using Zed.Core.Security;
using Zed.Portal.Features.Feedback;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (the product owner approved the Feedback module): step feedback, the e-mail link, Admin -> Feedback. 2026-12-09 (the user):
/// process feedback only (no tickets), one Admin form per step, the "Feedback" view tick of a Master Admin.
/// </summary>
public sealed class FeedbackTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private readonly TestHost _host = new();

    private static readonly object AssessmentStep = new
    {
        StepKey = "assessment", Enabled = true, Question = "How was your assessment?", Reasons = "Clear communication\nOn time\nProfessional assessor",
        SortOrder = 1, UpdatedBy = (string?)null, UpdatedOn = (DateTime?)null,
    };

    /// <summary>The assessment step's form: stars (required), Yes / No, one choice, several choices, a comment; and one field switched off.</summary>
    private static object[] AssessmentFields() =>
    [
        Field(1, "overall", "How was your assessment?", "rating", null, true),
        Field(2, "on_time", "Did the assessor come on time?", "yesno", null, false),
        Field(3, "best", "What was best?", "choice", "Communication\nKnowledge", false),
        Field(4, "reasons", "What stood out?", "multichoice", "Clear communication\nOn time\nProfessional assessor", false),
        Field(5, "comment", "Anything else?", "comment", null, false),
        Field(6, "old", "An old question", "yesno", null, true, enabled: false),
    ];

    private static object Field(int id, string key, string label, string type, string? options, bool required, bool enabled = true, string step = "assessment") => new
    {
        Id = id, StepKey = step, FieldKey = key, Label = label, FieldType = type, Options = options, Required = required, Enabled = enabled, SortOrder = id,
    };

    private string? _masterAccess;

    private static object Due(int id, string zedId, string status = "Pending", string step = "assessment") => new
    {
        Id = id, ZedId = zedId, StepKey = step, SourceSystem = "Main", SourceId = 40 + id, Level = "Silver", Milestone = (int?)null,
        SchemeCode = (string?)null, Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 3, 9, 0, 0), MailedOn = (DateTime?)null, Status = status,
    };

    public FeedbackTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
        {
            var id = FakeSql.Arg(args, "UserId") ?? "";
            if (string.Equals(id, Me, StringComparison.OrdinalIgnoreCase))
                return FakeSql.Sets([new { UserId = Me, UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]);
            return UsersMastersLogin.Users.TryGetValue(id, out var role)
                ? FakeSql.Sets([new { UserId = id.ToUpperInvariant(), UserName = id + " name", RoleId = role, Email = id.ToLowerInvariant() + "@zed.test" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        };
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 1 }]);
        _host.Sql.Queries[FeedbackStore.StepsSql] = _ => [AssessmentStep];
        _host.Sql.Queries[FeedbackStore.PendingSql] = _ => [Due(7, Me)];
        _host.Sql.Queries[FeedbackStore.DueSql] = args => FakeSql.Arg(args, "Id") switch
        {
            "7" => [Due(7, Me)],
            "8" => [Due(8, "ZEDOTHER00001")],
            "9" => [Due(9, Me, "Answered")],
            _ => [],
        };
        _host.Sql.Queries[FeedbackStore.AnswerSql] = _ => [1];
        _host.Sql.Queries[FeedbackForms.FieldsSql] = _ => AssessmentFields();
        _host.Sql.Queries[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = (string?)null }]
            : [];
        _host.Sql.Queries[FeedbackMailer.UnitSql] = _ => [new { UnitName = "Acme Unit", EmailId = "unit@acme.test", MobileNo = "9876543210", StateName = "Delhi" }];
    }

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> MsmeAsync()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    // ------------------------------------------------------------------ MSME: step cards

    [Fact]
    public async Task The_dashboard_cards_are_the_signed_in_unit_s_with_the_step_s_form()
    {
        var client = await MsmeAsync();
        var cards = await client.GetFromJsonAsync<JsonElement>("/api/msme/feedback/pending");
        var card = Assert.Single(cards.EnumerateArray());
        Assert.Equal((7, "assessment", "How was your assessment?"),
            (card.GetProperty("id").GetInt32(), card.GetProperty("step").GetString(), card.GetProperty("question").GetString()));
        // The fields that are on, in order, with their choices.
        var fields = card.GetProperty("fields").EnumerateArray().ToList();
        Assert.Equal(["rating", "yesno", "choice", "multichoice", "comment"], fields.Select(f => f.GetProperty("type").GetString()));
        Assert.Equal(3, fields[3].GetProperty("options").GetArrayLength());
        Assert.True(fields[0].GetProperty("required").GetBoolean());
        // Nothing about who handled the case, nor the unit's own details.
        Assert.False(card.TryGetProperty("zedId", out _));
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.PendingSql).Args, "ZedId"));
    }

    /// <summary>
    /// 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given ... note at
    /// what stage"; approved design): the Feedback page lists the unit's cards still to answer, a skipped one too, and the feedback
    /// it gave with the stage, the dates (UTC) and its answers as asked; an answer of the first form shows its stars, reasons and comment.
    /// </summary>
    [Fact]
    public async Task The_feedback_page_lists_the_unit_s_waiting_and_given_feedback_with_their_stage()
    {
        _host.Sql.Queries[FeedbackStore.WaitingSql] = _ => [Due(7, Me), Due(10, Me, "Skipped")];
        var answers = FeedbackForms.Serialize([new FeedbackAnswer("overall", "How was your assessment?", "rating", "4"), new FeedbackAnswer("on_time", "Did the assessor come on time?", "yesno", "Yes")]);
        _host.Sql.Queries[FeedbackStore.GivenSql] = _ =>
        [
            new GivenFeedbackRow(11, "assessment", "Bronze", null, null, null, new DateTime(2026, 12, 4, 6, 0, 0), "Submitted by the assessor",
                new DateTime(2026, 12, 5, 10, 30, 0), "App", 4, null, null, answers),
            new GivenFeedbackRow(12, "assessment", "Bronze", null, null, null, new DateTime(2026, 12, 3, 6, 0, 0), null,
                new DateTime(2026, 12, 3, 8, 0, 0), "Web", 3, "On time\nProfessional assessor", "Fine", null),
        ];
        var client = await MsmeAsync();
        var page = await client.GetFromJsonAsync<JsonElement>("/api/msme/feedback/mine");
        Assert.Equal([("Pending", 7), ("Skipped", 10)], page.GetProperty("waiting").EnumerateArray().Select(w => (w.GetProperty("status").GetString(), w.GetProperty("id").GetInt32())));
        var given = page.GetProperty("given").EnumerateArray().ToList();
        Assert.Equal(2, given.Count);
        Assert.Equal(("Submitted by the assessor", "Certification", "App", 4, "2026-12-05T10:30:00Z"),
            (given[0].GetProperty("stageName").GetString(), given[0].GetProperty("module").GetString(), given[0].GetProperty("channel").GetString(),
             given[0].GetProperty("stars").GetInt32(), given[0].GetProperty("givenOn").GetString()));
        Assert.Equal(["Yes"], given[0].GetProperty("answers").EnumerateArray().Where(a => a.GetProperty("key").GetString() == "on_time").Select(a => a.GetProperty("value").GetString()));
        // The first form's answer (no Answers JSON): its stars under the form's question, then the reasons and the comment.
        var old = given[1].GetProperty("answers").EnumerateArray().ToList();
        Assert.Equal(["overall", "reasons", "comment"], old.Select(a => a.GetProperty("key").GetString()));
        Assert.Equal(("How was your assessment?", "3", 2, "Fine"),
            (old[0].GetProperty("label").GetString(), old[0].GetProperty("value").GetString(), old[1].GetProperty("values").GetArrayLength(), old[2].GetProperty("value").GetString()));
        Assert.Equal(JsonValueKind.Null, given[1].GetProperty("stageName").ValueKind);
        // The signed-in unit's only.
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.GivenSql).Args, "ZedId"));
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.WaitingSql).Args, "ZedId"));
        // A card the unit put off can still be answered.
        _host.Sql.Queries[FeedbackStore.DueSql] = _ => [Due(10, Me, "Skipped")];
        (await client.PostAsJsonAsync("/api/msme/feedback/pending/10", Answers(new { overall = 5 }))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task The_feedback_page_needs_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/feedback/mine")).StatusCode);
    }

    [Fact]
    public async Task A_step_whose_fields_are_all_off_shows_no_card()
    {
        _host.Sql.Queries[FeedbackForms.FieldsSql] = _ => [Field(6, "old", "An old question", "yesno", null, true, enabled: false)];
        var client = await MsmeAsync();
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/msme/feedback/pending")).EnumerateArray());
    }

    private static object Answers(object answers) => new { answers };

    [Fact]
    public async Task An_answer_is_checked_against_the_form_and_saved_once_for_the_unit_s_own_item()
    {
        var client = await MsmeAsync();
        async Task<string?> Problem(object answers) => await (await client.PostAsJsonAsync("/api/msme/feedback/pending/7", Answers(answers))).ProblemTitle();
        Assert.Equal("\"How was your assessment?\": please choose from 1 to 5 stars.", await Problem(new { on_time = "Yes" }));
        Assert.Equal("\"How was your assessment?\": please choose from 1 to 5 stars.", await Problem(new { overall = 6 }));
        Assert.Equal("\"Did the assessor come on time?\": please answer Yes or No.", await Problem(new { overall = 4, on_time = "Maybe" }));
        Assert.Equal("\"What was best?\": please choose from the list.", await Problem(new { overall = 4, best = "Invented" }));
        Assert.Equal("\"What stood out?\": please choose from the list.", await Problem(new { overall = 4, reasons = new[] { "Invented reason" } }));
        Assert.Equal(FeedbackRules.EmojiMessage, await Problem(new { overall = 4, comment = "Great \U0001F600" }));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/msme/feedback/pending/8", Answers(new { overall = 4 }))).StatusCode);
        Assert.Equal("Thank you, this feedback was already given.", await (await client.PostAsJsonAsync("/api/msme/feedback/pending/9", Answers(new { overall = 4 }))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackStore.AnswerSql);

        var ok = await client.PostAsJsonAsync("/api/msme/feedback/pending/7", Answers(new
        {
            overall = 4, on_time = "no", best = "Knowledge", reasons = new[] { "On time", "On time", "Clear communication" }, comment = "  Smooth visit  ",
            old = "Yes", invented = "x",
        }));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.AnswerSql).Args;
        Assert.Equal(("7", "4", "On time\nClear communication", "Smooth visit", "Web"),
            (FakeSql.Arg(saved, "Id"), FakeSql.Arg(saved, "Stars"), FakeSql.Arg(saved, "Reasons"), FakeSql.Arg(saved, "Comment"), FakeSql.Arg(saved, "Channel")));
        var answers = FeedbackForms.Parse(FakeSql.Arg(saved, "Answers"));
        // Every field as asked (an off field and an unknown key are not kept), Yes / No in its own spelling.
        Assert.Equal(["overall", "on_time", "best", "reasons", "comment"], answers.Select(a => a.Key));
        Assert.Equal(("No", "Did the assessor come on time?"), (answers[1].Value, answers[1].Label));
        Assert.Equal(["On time", "Clear communication"], answers[3].Values!);
    }

    [Fact]
    public async Task Not_now_no_longer_hides_a_card()
    {
        // 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login. Whenever he will get time, he will
        // reply."): a page opened before may still call it; it answers OK (another unit's item: 404) and changes nothing.
        var client = await MsmeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/msme/feedback/pending/8/skip", null)).StatusCode);
        var r = await client.PostAsync("/api/msme/feedback/pending/7/skip", null);
        r.EnsureSuccessStatusCode();
        Assert.Contains("stays in your list", await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("UPDATE dbo.FeedbackDue", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Needs_a_signed_in_msme_and_takes_no_tickets()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/feedback/pending")).StatusCode);
        // 2026-12-09: feedback on the processes only; the ticket endpoints are gone.
        var msme = await MsmeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await msme.GetAsync("/api/msme/feedback/tickets")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await msme.GetAsync("/api/msme/feedback/categories")).StatusCode);
    }

    // ------------------------------------------------------------------ e-mail link

    [Fact]
    public async Task The_mail_link_answers_its_one_item_without_a_sign_in()
    {
        var links = _host.Services.GetRequiredService<FeedbackLinks>();
        var token = links.Token(7, 30);
        Assert.DoesNotContain(Me, links.PageUrl(7, 30));
        var client = await _host.CreateBrowserAsync();
        var item = await client.GetFromJsonAsync<JsonElement>("/api/feedback-link?t=" + Uri.EscapeDataString(token));
        Assert.Equal((7, false), (item.GetProperty("item").GetProperty("id").GetInt32(), item.GetProperty("answered").GetBoolean()));
        Assert.Equal(FeedbackLinkController.ExpiredMessage, await (await client.GetAsync("/api/feedback-link?t=forged")).ProblemTitle());
        // 2026-12-19 (security audit L-10): new links carry the token in the fragment; the page sends it in a header.
        Assert.Contains("/feedback/answer#t=", links.PageUrl(7, 30));
        using (var byHeader = new HttpRequestMessage(HttpMethod.Get, "/api/feedback-link"))
        {
            byHeader.Headers.Add(Zed.Core.Http.LinkTokens.Header, token);
            var viaHeader = await (await client.SendAsync(byHeader)).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(7, viaHeader.GetProperty("item").GetProperty("id").GetInt32());
        }
        Assert.Equal(5, item.GetProperty("item").GetProperty("fields").GetArrayLength());
        Assert.Equal(FeedbackLinkController.ExpiredMessage, await (await client.PostAsJsonAsync("/api/feedback-link", new { t = token + "x", answers = new { overall = 5 } })).ProblemTitle());

        (await client.PostAsJsonAsync("/api/feedback-link", new { t = token, answers = new { overall = 5, reasons = new[] { "On time" } } })).EnsureSuccessStatusCode();
        Assert.Equal("Email", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.AnswerSql).Args, "Channel"));
    }

    // ------------------------------------------------------------------ the sweep and the recorder

    private static FeedbackSweep.CaseRow Case(string level, int status, string? flow = null, string? da = null, string? sa = null) =>
        new(41, Me, level, status, da, sa, flow, new DateTime(2026, 12, 3), 1, "AGENCY1", "Acme Assessors", "ASSESSOR1", "Desk A", "ASSESSOR2", "Site B", "ASSESSOR3", "Co C");

    [Fact]
    public void The_steps_of_a_main_case_follow_its_flow()
    {
        var on = FeedbackSteps.All.ToHashSet();
        var list = new List<(FeedbackEvent, FeedbackSubject[])>();
        FeedbackSweep.MainEvents(Case("Bronze", 6, da: "B-1"), on, list);
        Assert.Equal(["assessment", "certificate"], list.Select(e => e.Item1.StepKey));
        // Desktop only: the desktop assessor only.
        Assert.Equal(["AGENCY1", "ASSESSOR1"], list[0].Item2.Where(s => s.UserId is not null).Select(s => s.UserId));

        list.Clear();
        FeedbackSweep.MainEvents(Case("Silver", 13), on, list);
        var e = Assert.Single(list);
        Assert.Equal(("assessment", "Silver"), (e.Item1.StepKey, e.Item1.Level));
        Assert.Equal(["AGENCY1", "ASSESSOR1", "ASSESSOR2", "ASSESSOR3"], e.Item2.Where(s => s.UserId is not null).Select(s => s.UserId));

        list.Clear();
        FeedbackSweep.MainEvents(Case("Silver", 6, flow: "DesktopOnsite", da: "X"), on, list);
        Assert.Empty(list);   // a desktop result of a case with a visit is not the end of its assessment

        list.Clear();
        FeedbackSweep.MainEvents(Case("Silver", 16, sa: "S-1"), new HashSet<string> { "certificate" }, list);
        Assert.Equal("certificate", Assert.Single(list).Item1.StepKey);
    }

    [Fact]
    public void Milestones_and_surveillance_rounds_name_their_people()
    {
        var list = new List<(FeedbackEvent, FeedbackSubject[])>();
        FeedbackSweep.MilestoneEvents(Case("Gold", 100) with { NcCount = 2 }, list);
        var m = Assert.Single(list);
        Assert.Equal(("milestone", 2, "Consultancy"), (m.Item1.StepKey, m.Item1.Milestone, m.Item1.SourceSystem));
        Assert.Equal([FeedbackSubjectKinds.ConsultantOrganisation, FeedbackSubjectKinds.Consultant], m.Item2.Select(s => s.Kind));

        // 2026-12-18 (Admin review): by the round's record, not the level's name. 6 without the desktop number is a desktop step
        // done with the visit still to come (SP_MONITORING_DA_FINAL_SUBMIT); 6 with it is a round certified at the desktop (the old
        // Bronze steps); 16 is a round certified after its visit, Bronze too (the Admin's Remote / Onsite).
        list.Clear();
        FeedbackSweep.SurveillanceEvents(Case("Silver", 6), list);
        Assert.Empty(list);
        FeedbackSweep.SurveillanceEvents(Case("Bronze", 6, da: "X"), list);
        Assert.Equal("surveillance", Assert.Single(list).Item1.StepKey);
        list.Clear();
        FeedbackSweep.SurveillanceEvents(Case("Bronze", 16, sa: "Y"), list);
        Assert.Equal("surveillance", Assert.Single(list).Item1.StepKey);
    }

    [Fact]
    public async Task The_sweep_records_new_events_and_mails_the_request_with_a_signed_link()
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings;"] = _ => [new { SettingKey = FeedbackSweep.StartedSetting, SettingValue = "2026-12-01 00:00:00" }];
        _host.Sql.Queries[FeedbackSweep.MainCasesSql] = _ => [Case("Silver", 13)];
        _host.Sql.Queries[FeedbackRecorder.InsertDueSql] = _ => [55];
        _host.Sql.Queries[FeedbackMailer.UnmailedSql] = _ => [Due(55, Me)];
        using var scope = _host.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<FeedbackSweep>().RunAsync(CancellationToken.None);

        Assert.Equal((1, 1), (result.Recorded, result.Requests));
        var insert = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackRecorder.InsertDueSql).Args;
        Assert.Equal((Me, "assessment", "Main", "41"), (FakeSql.Arg(insert, "ZedId"), FakeSql.Arg(insert, "StepKey"), FakeSql.Arg(insert, "SourceSystem"), FakeSql.Arg(insert, "SourceId")));
        // 2026-12-22 (migration 0266): the stage it is asked at, the case's status and its name (the standard one: no Admin text here).
        Assert.Equal(("13", Zed.Portal.Features.Staff.Tat.CaseStatusNames.Standard(13, null)), (FakeSql.Arg(insert, "StageStatus"), FakeSql.Arg(insert, "StageName")));
        Assert.False(string.IsNullOrWhiteSpace(FakeSql.Arg(insert, "StageName")));
        var since = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackSweep.MainCasesSql).Args;
        Assert.Equal(new DateTime(2026, 12, 1), DateTime.Parse(FakeSql.Arg(since, "Since")!, System.Globalization.CultureInfo.CurrentCulture));
        Assert.Contains(_host.Sql.Calls, c => c.Name == FeedbackRecorder.InsertSubjectSql);
        // Milestone and surveillance steps are off here (only the assessment step is listed): their databases are not read.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackSweep.MilestonesSql);
        Assert.Contains(_host.Sql.Calls, c => c.Name == FeedbackMailer.MarkMailedSql);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(("unit@acme.test", "Your feedback: assessment completed - " + Me), (mail.To, mail.Subject));
        Assert.Contains("/feedback/answer#t=", mail.HtmlBody);
        Assert.DoesNotContain("t=" + Me, mail.HtmlBody);
    }

    [Fact]
    public async Task An_incentive_payment_records_its_agency_and_officers()
    {
        var sql = new FakeSql();
        sql.Queries[FeedbackRecorder.StepEnabledSql] = _ => [true];
        sql.Queries[FeedbackRecorder.MainPaymentSql] = _ =>
        [
            new
            {
                Id = 12, ZedId = Me, CertificationType = "Silver", SchemeCode = "FA", SchemeLevel = "Silver", AgencyId = "AGENCY1", AgencyName = "Acme",
                OfficerId = "ASSESSOR1", OfficerName = "Desk A", OnsiteAgencyId = (string?)null, OnsiteAgencyName = (string?)null, OnsiteOfficerId = (string?)null, OnsiteOfficerName = (string?)null,
            },
        ];
        sql.Queries[FeedbackRecorder.InsertDueSql] = _ => [3];
        await FeedbackRecorder.IncentivePaidAsync(sql, PortalSystem.Main, 12, "Financial Assistance", NullLogger.Instance, CancellationToken.None);
        var insert = Assert.Single(sql.Calls, c => c.Name == FeedbackRecorder.InsertDueSql).Args;
        Assert.Equal(("incentive", "12", "FA", "Financial Assistance"), (FakeSql.Arg(insert, "StepKey"), FakeSql.Arg(insert, "SourceId"), FakeSql.Arg(insert, "SchemeCode"), FakeSql.Arg(insert, "Topic")));
        Assert.Equal(("Paid", "Paid"), (FakeSql.Arg(insert, "StageStatus"), FakeSql.Arg(insert, "StageName")));
        var subjects = (System.Collections.IEnumerable)Assert.Single(sql.Calls, c => c.Name == FeedbackRecorder.InsertSubjectSql).Args!;
        Assert.Equal(["AGENCY1", "ASSESSOR1"], subjects.Cast<object>().Select(s => FakeSql.Arg(s, "UserId")));

        // Step off: nothing is read or written.
        var off = new FakeSql();
        await FeedbackRecorder.IncentivePaidAsync(off, PortalSystem.Main, 12, null, NullLogger.Instance, CancellationToken.None);
        Assert.DoesNotContain(off.Calls, c => c.Name == FeedbackRecorder.InsertDueSql);
    }

    // ------------------------------------------------------------------ Admin -> Feedback

    [Fact]
    public async Task Only_the_admin_and_the_feedback_tick_open_the_answers()
    {
        foreach (var user in new[] { "AGENCY1", "ASSESSOR1", "MASTER1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/feedback/responses")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/feedback/settings")).StatusCode);
        }
        var msme = await MsmeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await msme.GetAsync("/api/staff/feedback/responses")).StatusCode);

        // A Master Admin the Admin gave "Feedback": the answers and their filters, never the forms or settings.
        _masterAccess = "main:tat-dashboard,main:feedback";
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/feedback/responses")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/feedback/responses/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/feedback/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync("/api/staff/feedback/settings/steps/assessment", new { enabled = false, fields = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/feedback/tickets")).StatusCode);
        var me = await master.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Contains(me.GetProperty("subRoles").EnumerateArray(), r => r.GetString() == FeedbackViewAccess.FeedbackSubRole);
    }

    [Fact]
    public async Task The_responses_are_filtered_with_fixed_conditions_and_parameters()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Unknown step.", await (await admin.GetAsync("/api/staff/feedback/responses?step=x")).ProblemTitle());
        (await admin.GetAsync("/api/staff/feedback/responses?step=assessment&stars=2&from=2026-12-01&to=2026-12-03&state=Delhi&level=Silver&entity=Main|AGENCY1")).EnsureSuccessStatusCode();
        var call = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal));
        // 2026-12-11: always one module's forms (no tab chosen: the login's first, the Admin's Certification).
        Assert.Equal(FeedbackViewController.ResponsesHead + FeedbackViewController.ModuleFilter + FeedbackViewController.StepFilter + FeedbackViewController.StarsFilter +
            FeedbackViewController.FromFilter + FeedbackViewController.ToFilter + FeedbackViewController.StateFilter + FeedbackViewController.LevelFilter +
            FeedbackViewController.EntityFilter + FeedbackViewController.ResponsesTail, call.Name);
        Assert.Equal(["assessment"], ((Dapper.DynamicParameters)call.Args!).Get<List<string>>("Steps"));
        Assert.Equal(("AGENCY1", "Main", "Delhi"), (FakeSql.Arg(call.Args, "Entity"), FakeSql.Arg(call.Args, "EntitySystem"), FakeSql.Arg(call.Args, "State")));
    }

    [Fact]
    public async Task The_settings_give_each_step_its_form_and_keep_it_clean()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/staff/feedback/settings");
        var step = Assert.Single(settings.GetProperty("steps").EnumerateArray());
        Assert.Equal(6, step.GetProperty("fields").GetArrayLength());
        Assert.False(settings.TryGetProperty("categories", out _));

        object F(string? key, string label, string type, string[]? options = null, bool required = false, bool enabled = true) =>
            new { key, label, type, options = options ?? [], required, enabled };
        async Task<HttpResponseMessage> Save(string stepKey, bool enabled, params object[] fields) =>
            await admin.PostAsJsonAsync($"/api/staff/feedback/settings/steps/{stepKey}", new { enabled, fields });

        Assert.Equal(HttpStatusCode.NotFound, (await Save("other", true, F(null, "Q", "rating"))).StatusCode);
        Assert.Equal("Please add at least one question that is on, or switch the form off.", await (await Save("milestone", true)).ProblemTitle());
        Assert.Equal("Please add at least one question that is on, or switch the form off.", await (await Save("milestone", true, F(null, "Q", "rating", enabled: false))).ProblemTitle());
        Assert.StartsWith("Every field needs its question", await (await Save("milestone", true, F(null, " ", "rating"))).ProblemTitle());
        Assert.Equal("\"Pick\": choose the type of the answer.", await (await Save("milestone", true, F(null, "Pick", "dropdown"))).ProblemTitle());
        Assert.Equal("\"Pick\": add 2 to 12 choices.", await (await Save("milestone", true, F(null, "Pick", "choice", ["Only one", " "]))).ProblemTitle());
        Assert.Equal("\"Pick\": the choice \"a\" is listed twice.", await (await Save("milestone", true, F(null, "Pick", "multichoice", ["A", "a"]))).ProblemTitle());

        (await Save("milestone", true,
            F(null, "How helpful was the consultant?", "rating", required: true),
            F(null, "How helpful was the consultant?", "comment"),
            F("kept_key", " Timely? ", "yesno", ["ignored"]),
            F(null, "Best part", "choice", ["Visits", " Guidance "]))).EnsureSuccessStatusCode();
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAdminController.UpdateStepSql).Args;
        Assert.Equal(("milestone", "True", "How helpful was the consultant?", "ADMIN1"),
            (FakeSql.Arg(update, "Step"), FakeSql.Arg(update, "Enabled"), FakeSql.Arg(update, "Question"), FakeSql.Arg(update, "By")));
        var saved = JsonDocument.Parse(FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackForms.SaveSql).Args, "Fields")!).RootElement.EnumerateArray().ToList();
        // Keys made from the question (the second made different), a key kept, choices only for choice fields, order 1..n.
        Assert.Equal(["how_helpful_was_the_consultant", "how_helpful_was_the_consultant_2", "kept_key", "best_part"], saved.Select(f => f.GetProperty("k").GetString()));
        Assert.Equal(JsonValueKind.Null, saved[2].GetProperty("o").ValueKind);
        Assert.Equal("Visits\nGuidance", saved[3].GetProperty("o").GetString());
        Assert.Equal([1, 2, 3, 4], saved.Select(f => f.GetProperty("s").GetInt32()));

        // Switched off: may be saved without a field.
        (await Save("surveillance", false)).EnsureSuccessStatusCode();
        Assert.Equal("Please enter from 1 to 90 days.", await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/link-days", new { days = 0 })).ProblemTitle());
    }

    [Fact]
    public void The_feedback_and_ratings_ticks_are_stored_read_and_given_to_operation_admins_only_from_an_owner_that_has_them()
    {
        // 2026-12-09 (the user: "Feedback and rating is missing" in User Management's Dashboards ticks).
        Assert.True(FeedbackViewAccess.HasTick("main:tat-dashboard,main:feedback", DashboardScreens.Feedback));
        Assert.False(FeedbackViewAccess.HasTick("main:tat-dashboard,main:feedback", DashboardScreens.Ratings));
        Assert.False(FeedbackViewAccess.HasTick(null, DashboardScreens.Feedback));
        static string[] Keys(params string[] subRoles) =>
            [.. SubUserPermissions.For((int)UserRole.MasterAdmin, subRoles, PortalSystem.Main).Select(p => p.Key).Where(k => k is "feedback" or "ratings")];
        Assert.Empty(Keys());
        Assert.Equal(["ratings"], Keys(FeedbackViewAccess.RatingsSubRole));
        Assert.Equal(["feedback", "ratings"], Keys(FeedbackViewAccess.FeedbackSubRole, FeedbackViewAccess.RatingsSubRole));
        // 2026-12-11: the Consultancy and Surveillance Master Admins have the views too (their own module), and give them on.
        Assert.Single(SubUserPermissions.For((int)UserRole.MasterAdmin, [FeedbackViewAccess.FeedbackSubRole], PortalSystem.Consultancy).Where(p => p.Key == "feedback"));
        Assert.Single(SubUserPermissions.For((int)UserRole.MasterAdmin, [FeedbackViewAccess.RatingsSubRole], PortalSystem.Surveillance).Where(p => p.Key == "ratings"));
        Assert.Equal([FeedbackViewAccess.FeedbackRoute], FeedbackViewAccess.Routes([FeedbackViewAccess.FeedbackSubRole]));
    }
}
