using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Feedback;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-03 (the product owner approved the Feedback module): step feedback, tickets, the e-mail link, Admin -> Feedback.</summary>
public sealed class FeedbackTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private readonly TestHost _host = new();

    private static readonly object AssessmentStep = new
    {
        StepKey = "assessment", Enabled = true, Question = "How was your assessment?", Reasons = "Clear communication\nOn time\nProfessional assessor",
        SortOrder = 1, UpdatedBy = (string?)null, UpdatedOn = (DateTime?)null,
    };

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
        _host.Sql.Queries[FeedbackStore.CategoriesSql] = _ =>
        [
            new { Id = 1, Category = "Complaint", Name = "Payment", Enabled = true, SortOrder = 1 },
            new { Id = 2, Category = "Complaint", Name = "Old option", Enabled = false, SortOrder = 2 },
        ];
        _host.Sql.Queries[FeedbackStore.CreateTicketSql] = _ => [new { Id = 31, TicketNo = "FB000031" }];
        _host.Sql.Queries[FeedbackMailer.UnitSql] = _ => [new { EnterpriseName = "Acme Unit", EmailId = "unit@acme.test", MobileNo = "9876543210", StateName = "Delhi" }];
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
    public async Task The_dashboard_cards_are_the_signed_in_unit_s_with_the_admin_s_question_and_reasons()
    {
        var client = await MsmeAsync();
        var cards = await client.GetFromJsonAsync<JsonElement>("/api/msme/feedback/pending");
        var card = Assert.Single(cards.EnumerateArray());
        Assert.Equal((7, "assessment", "How was your assessment?", 3),
            (card.GetProperty("id").GetInt32(), card.GetProperty("step").GetString(), card.GetProperty("question").GetString(), card.GetProperty("reasons").GetArrayLength()));
        // Nothing about who handled the case, nor the unit's own details.
        Assert.False(card.TryGetProperty("zedId", out _));
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.PendingSql).Args, "ZedId"));
    }

    [Fact]
    public async Task An_answer_is_checked_and_saved_once_for_the_unit_s_own_item()
    {
        var client = await MsmeAsync();
        var bad = await client.PostAsJsonAsync("/api/msme/feedback/pending/7", new { stars = 6 });
        Assert.Equal("Please choose from 1 to 5 stars.", await bad.ProblemTitle());
        bad = await client.PostAsJsonAsync("/api/msme/feedback/pending/7", new { stars = 4, reasons = new[] { "Invented reason" } });
        Assert.Equal("Please choose the reasons from the list.", await bad.ProblemTitle());
        bad = await client.PostAsJsonAsync("/api/msme/feedback/pending/7", new { stars = 4, comment = "Great \U0001F600" });
        Assert.Equal(FeedbackRules.EmojiMessage, await bad.ProblemTitle());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/msme/feedback/pending/8", new { stars = 4 })).StatusCode);
        Assert.Equal("Thank you, this feedback was already given.", await (await client.PostAsJsonAsync("/api/msme/feedback/pending/9", new { stars = 4 })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackStore.AnswerSql);

        var ok = await client.PostAsJsonAsync("/api/msme/feedback/pending/7", new { stars = 4, reasons = new[] { "On time", "On time", "Clear communication" }, comment = "  Smooth visit  " });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.AnswerSql).Args;
        Assert.Equal(("7", "4", "On time\nClear communication", "Smooth visit", "Web"),
            (FakeSql.Arg(saved, "Id"), FakeSql.Arg(saved, "Stars"), FakeSql.Arg(saved, "Reasons"), FakeSql.Arg(saved, "Comment"), FakeSql.Arg(saved, "Channel")));
    }

    [Fact]
    public async Task A_card_is_skipped_for_the_unit_only()
    {
        var client = await MsmeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/msme/feedback/pending/8/skip", null)).StatusCode);
        (await client.PostAsync("/api/msme/feedback/pending/7/skip", null)).EnsureSuccessStatusCode();
        var skip = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.SkipSql).Args;
        Assert.Equal(("7", Me), (FakeSql.Arg(skip, "Id"), FakeSql.Arg(skip, "ZedId")));
    }

    [Fact]
    public async Task Needs_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/feedback/pending")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/feedback/tickets")).StatusCode);
    }

    // ------------------------------------------------------------------ MSME: tickets

    private static MultipartFormDataContent Ticket(string category = "Complaint", string? categoryId = "1", string subject = "Late refund",
        string message = "My refund has not come.", byte[]? file = null)
    {
        var form = new MultipartFormDataContent { { new StringContent(category), "category" }, { new StringContent(subject), "subject" }, { new StringContent(message), "message" } };
        if (categoryId is not null) form.Add(new StringContent(categoryId), "categoryId");
        if (file is not null) form.Add(new ByteArrayContent(file), "file", "proof.pdf");
        return form;
    }

    [Fact]
    public async Task A_ticket_gets_a_number_and_a_received_mail()
    {
        var client = await MsmeAsync();
        Assert.Equal("Please choose a sub-category.", await (await client.PostAsync("/api/msme/feedback/tickets", Ticket(categoryId: null))).ProblemTitle());
        Assert.Equal("Please choose a sub-category.", await (await client.PostAsync("/api/msme/feedback/tickets", Ticket(categoryId: "2"))).ProblemTitle());
        Assert.Equal("Please choose Feedback, Suggestion or Complaint.", await (await client.PostAsync("/api/msme/feedback/tickets", Ticket(category: "Praise"))).ProblemTitle());
        Assert.Equal(FeedbackAttachments.Problem, await (await client.PostAsync("/api/msme/feedback/tickets", Ticket(file: "MZ not a pdf"u8.ToArray()))).ProblemTitle());

        var r = await client.PostAsync("/api/msme/feedback/tickets", Ticket(file: "%PDF-1.4 test"u8.ToArray()));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FB000031", body.GetProperty("ticketNo").GetString());
        var create = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackStore.CreateTicketSql).Args;
        Assert.Equal((Me, "Complaint", "1", "Web"), (FakeSql.Arg(create, "ZedId"), FakeSql.Arg(create, "Category"), FakeSql.Arg(create, "CategoryId"), FakeSql.Arg(create, "Channel")));
        var stored = FakeSql.Arg(create, "AttachmentName")!;
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "mobileapi", "Photos", Me, "Feedback", stored)));
        Assert.Contains(_host.Sql.Calls, c => c.Name == FeedbackMailer.MarkReceiptedSql);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(("unit@acme.test", "Complaint received: FB000031"), (mail.To, mail.Subject));
        Assert.Contains("FB000031", mail.HtmlBody);
    }

    [Fact]
    public async Task My_feedback_lists_the_unit_s_tickets_with_replies_without_staff_names()
    {
        _host.Sql.Queries[FeedbackStore.UnitTicketsSql] = _ =>
        [
            new
            {
                Id = 31, TicketNo = "FB000031", ZedId = Me, Category = "Complaint", CategoryId = (int?)1, CategoryName = "Payment", Subject = "Late refund",
                Message = "Text", AttachmentName = (string?)null, Channel = "Web", Status = "Resolved", OwnerUserId = "ADMIN1",
                OpenedOn = new DateTime(2026, 12, 1), AssignedOn = (DateTime?)null, FirstReplyOn = (DateTime?)null, ResolvedOn = (DateTime?)new DateTime(2026, 12, 2), UpdatedOn = (DateTime?)null,
            },
        ];
        _host.Sql.Queries[FeedbackStore.UnitRepliesSql] = _ => [new { Id = 1, TicketId = 31, Reply = "Paid today.", RepliedBy = "ADMIN1", RepliedOn = new DateTime(2026, 12, 2), StatusAfter = "Resolved" }];
        var client = await MsmeAsync();
        var raw = await client.GetStringAsync("/api/msme/feedback/tickets");
        var t = Assert.Single(JsonDocument.Parse(raw).RootElement.EnumerateArray());
        Assert.Equal(("FB000031", "Payment", "Paid today."), (t.GetProperty("ticketNo").GetString(), t.GetProperty("subCategory").GetString(), t.GetProperty("replies")[0].GetProperty("reply").GetString()));
        Assert.DoesNotContain("ADMIN1", raw);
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
        Assert.Equal(FeedbackLinkController.ExpiredMessage, await (await client.PostAsJsonAsync("/api/feedback-link", new { t = token + "x", stars = 5 })).ProblemTitle());

        (await client.PostAsJsonAsync("/api/feedback-link", new { t = token, stars = 5, reasons = new[] { "On time" } })).EnsureSuccessStatusCode();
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

        list.Clear();
        FeedbackSweep.SurveillanceEvents(Case("Silver", 6, da: "X"), list);
        Assert.Empty(list);
        FeedbackSweep.SurveillanceEvents(Case("Bronze", 6, da: "X"), list);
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
        var since = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackSweep.MainCasesSql).Args;
        Assert.Equal(new DateTime(2026, 12, 1), DateTime.Parse(FakeSql.Arg(since, "Since")!, System.Globalization.CultureInfo.CurrentCulture));
        Assert.Contains(_host.Sql.Calls, c => c.Name == FeedbackRecorder.InsertSubjectSql);
        // Milestone and surveillance steps are off here (only the assessment step is listed): their databases are not read.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackSweep.MilestonesSql);
        Assert.Contains(_host.Sql.Calls, c => c.Name == FeedbackMailer.MarkMailedSql);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(("unit@acme.test", "Your feedback: assessment completed - " + Me), (mail.To, mail.Subject));
        Assert.Contains("/feedback/answer?t=", mail.HtmlBody);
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
        var subjects = (System.Collections.IEnumerable)Assert.Single(sql.Calls, c => c.Name == FeedbackRecorder.InsertSubjectSql).Args!;
        Assert.Equal(["AGENCY1", "ASSESSOR1"], subjects.Cast<object>().Select(s => FakeSql.Arg(s, "UserId")));

        // Step off: nothing is read or written.
        var off = new FakeSql();
        await FeedbackRecorder.IncentivePaidAsync(off, PortalSystem.Main, 12, null, NullLogger.Instance, CancellationToken.None);
        Assert.DoesNotContain(off.Calls, c => c.Name == FeedbackRecorder.InsertDueSql);
    }

    // ------------------------------------------------------------------ Admin -> Feedback

    [Fact]
    public async Task Only_the_admin_opens_admin_feedback()
    {
        foreach (var user in new[] { "AGENCY1", "ASSESSOR1", "MASTER1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/feedback/responses")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/feedback/tickets")).StatusCode);
        }
        var msme = await MsmeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await msme.GetAsync("/api/staff/feedback/responses")).StatusCode);
    }

    [Fact]
    public async Task The_responses_are_filtered_with_fixed_conditions_and_parameters()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Unknown step.", await (await admin.GetAsync("/api/staff/feedback/responses?step=x")).ProblemTitle());
        (await admin.GetAsync("/api/staff/feedback/responses?step=assessment&stars=2&from=2026-12-01&to=2026-12-03&state=Delhi&level=Silver&entity=Main|AGENCY1")).EnsureSuccessStatusCode();
        var call = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(FeedbackAdminController.ResponsesHead, StringComparison.Ordinal));
        Assert.Equal(FeedbackAdminController.ResponsesHead + FeedbackAdminController.StepFilter + FeedbackAdminController.StarsFilter + FeedbackAdminController.FromFilter +
            FeedbackAdminController.ToFilter + FeedbackAdminController.StateFilter + FeedbackAdminController.LevelFilter + FeedbackAdminController.EntityFilter +
            FeedbackAdminController.ResponsesTail, call.Name);
        Assert.Equal(("AGENCY1", "Main", "Delhi"), (FakeSql.Arg(call.Args, "Entity"), FakeSql.Arg(call.Args, "EntitySystem"), FakeSql.Arg(call.Args, "State")));
    }

    private void TicketRow(string status = "Open") =>
        _host.Sql.Queries[FeedbackAdminController.TicketSql] = _ =>
        [
            new
            {
                Id = 31, TicketNo = "FB000031", ZedId = Me, Category = "Complaint", CategoryId = (int?)1, CategoryName = "Payment", Subject = "Late refund",
                Message = "Text", AttachmentName = (string?)null, Channel = "App", Status = status, OwnerUserId = (string?)null,
                OpenedOn = new DateTime(2026, 12, 1), AssignedOn = (DateTime?)null, FirstReplyOn = (DateTime?)null, ResolvedOn = (DateTime?)null, UpdatedOn = (DateTime?)null,
            },
        ];

    [Fact]
    public async Task A_ticket_is_assigned_replied_and_resolved_with_the_reply_mailed()
    {
        TicketRow();
        _host.Sql.Queries[FeedbackAdminController.OwnersSql] = _ => [new { UserId = "ADMIN1", UserName = "Admin", RoleId = 1 }];
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");

        Assert.Equal("Please choose who handles this ticket.", await (await admin.PostAsJsonAsync("/api/staff/feedback/tickets/31/owner", new { ownerUserId = "AGENCY1" })).ProblemTitle());
        (await admin.PostAsJsonAsync("/api/staff/feedback/tickets/31/owner", new { ownerUserId = "admin1" })).EnsureSuccessStatusCode();
        Assert.Equal("ADMIN1", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAdminController.AssignSql).Args, "Owner"));

        Assert.Equal("Please write the reply that resolves this ticket.",
            await (await admin.PostAsJsonAsync("/api/staff/feedback/tickets/31/update", new { status = "Resolved" })).ProblemTitle());
        Assert.Equal("Please choose In progress or Resolved.",
            await (await admin.PostAsJsonAsync("/api/staff/feedback/tickets/31/update", new { status = "Open", reply = "x" })).ProblemTitle());
        Assert.Empty(_host.Email.Sent);

        (await admin.PostAsJsonAsync("/api/staff/feedback/tickets/31/update", new { status = "Resolved", reply = "The refund was paid today." })).EnsureSuccessStatusCode();
        var reply = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAdminController.ReplySql).Args;
        Assert.Equal(("ADMIN1", "Resolved"), (FakeSql.Arg(reply, "By"), FakeSql.Arg(reply, "Status")));
        Assert.Equal("1", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAdminController.StatusSql).Args, "Replied"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(("unit@acme.test", "Ticket resolved: FB000031"), (mail.To, mail.Subject));
        Assert.Contains("The refund was paid today.", mail.HtmlBody);
    }

    [Fact]
    public async Task The_settings_keep_the_step_wording_and_the_sub_categories_clean()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/other", new { enabled = true, question = "Q" })).StatusCode);
        Assert.StartsWith("Please enter the question", await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/milestone", new { enabled = true, question = " " })).ProblemTitle());
        (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/milestone", new { enabled = false, question = "How was the milestone?", reasons = new[] { "Helpful", " helpful ", "", "Timely" } }))
            .EnsureSuccessStatusCode();
        var step = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAdminController.UpdateStepSql).Args;
        Assert.Equal(("milestone", "False", "Helpful\nTimely", "ADMIN1"), (FakeSql.Arg(step, "Step"), FakeSql.Arg(step, "Enabled"), FakeSql.Arg(step, "Reasons"), FakeSql.Arg(step, "By")));

        Assert.Equal("This sub-category is already in the list.",
            await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/categories", new { category = "Complaint", name = "payment", enabled = true, sortOrder = 1 })).ProblemTitle());
        (await admin.PostAsJsonAsync("/api/staff/feedback/settings/categories", new { category = "Suggestion", name = "New idea", enabled = true, sortOrder = 1 })).EnsureSuccessStatusCode();
        Assert.Equal("Please enter from 1 to 90 days.", await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/link-days", new { days = 0 })).ProblemTitle());
    }
}
