using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Feedback;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-09 (the user: "I want to add one new feedback form. There is no provision for the same. Please provide the same. During
/// creation I can decide the feedback form is for which status with other option"; migration 0153): the forms the Admin adds, each
/// asked at a status of its module (and level), one form per status, deleted with its answers kept.
/// </summary>
public sealed class FeedbackAddedFormsTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private readonly TestHost _host = new();

    private static readonly IReadOnlyList<FeedbackTriggers.Module> Catalogue =
        FeedbackTriggers.Catalogue(CaseStatusNames.Namer.Standards, level => LevelRegistry.IsDesktop(level) ? LevelFlows.Desktop : LevelFlows.DesktopOnsite);

    private static FeedbackStepRow Standard(string key) => new(key, true, "Q", null, 1, null, null, Module: FeedbackModules.Of(key));

    private static FeedbackStepRow Added(string key, string name, string module, string status, string? level = null, bool deleted = false, DateTime? created = null) =>
        new(key, true, "Q", null, 9, null, null, name, module, level, status, true, true, created ?? new DateTime(2026, 12, 5, 10, 0, 0), deleted ? DateTime.UtcNow : null);

    private static readonly FeedbackStepRow[] StandardFive = FeedbackSteps.All.Select(Standard).ToArray();

    private static readonly string Silver = FeedbackTriggers.LevelCode("silver")!;

    private List<FeedbackStepRow> _steps = [.. StandardFive, Added("form_1", "Site quality check", FeedbackModules.Certification, "15", Silver)];

    public FeedbackAddedFormsTests()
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
        _host.Sql.Queries[FeedbackStore.StepsSql] = _ => _steps.Cast<object>().ToArray();
        _host.Sql.Queries[FeedbackForms.FieldsSql] = _ =>
        [
            new { Id = 1, StepKey = "form_1", FieldKey = "overall", Label = "How was the quality check?", FieldType = "rating", Options = (string?)null, Required = true, Enabled = true, SortOrder = 1 },
        ];
        _host.Sql.Queries[FeedbackMailer.UnitSql] = _ => [new { EnterpriseName = "Acme Unit", EmailId = "unit@acme.test", MobileNo = "9876543210", StateName = "Delhi" }];
    }

    public void Dispose() => _host.Dispose();

    private static string? Check(string? name, string? module, string? level, string? status, IReadOnlyList<FeedbackStepRow> forms, string? self, out FeedbackAddedForms.Trigger trigger) =>
        FeedbackAddedForms.Problem(name, module, level, status, Catalogue, forms, self, out trigger);

    [Fact]
    public void An_added_form_needs_a_name_a_status_of_its_module_and_no_other_form_at_that_status()
    {
        var forms = _steps;
        Assert.StartsWith("Please enter the form's name", Check(" ", "Certification", null, "15", forms, null, out _));
        Assert.StartsWith("Please choose the module", Check("Visit", "Training", null, "15", forms, null, out _));
        Assert.Equal("A feedback form named \"site QUALITY check\" is already there. Please choose another name.", Check("site QUALITY check", "Certification", null, "14", forms, null, out _));
        Assert.Equal("Please choose the status that asks this form.", Check("Visit", "Certification", null, "", forms, null, out _));
        Assert.Equal("Please choose the status that asks this form.", Check("Visit", "Incentives", null, "WithAssessor", forms, null, out _));   // no date: not offered
        Assert.StartsWith("Please choose a level", Check("Visit", "Certification", "Platinum", "15", forms, null, out _));
        // A desktop-only level has no site statuses.
        var bronze = FeedbackTriggers.LevelCode("bronze")!;
        Assert.StartsWith("Please choose a status that", Check("Visit", "Certification", bronze, "8", forms, null, out _));

        // The standard five keep their own status.
        Assert.Equal("The standard form \"Certificate issued\" is already asked at this status. Only one form is asked at a status: please choose another status.",
            Check("Certified", "Certification", Silver, "16", forms, null, out _));
        Assert.StartsWith("The standard form \"Handholding milestone\"", Check("Accepted", "Handholding", null, "100", forms, null, out _));
        // An added form at a level meets the same status for every level, and the reverse.
        Assert.StartsWith("The form \"Site quality check\" is already asked at this status.", Check("QC", "Certification", null, "15", forms, null, out _));
        Assert.StartsWith("The form \"Site quality check\"", Check("QC", "Certification", Silver, "15", forms, null, out _));
        // Another level, the form itself, a deleted form: no clash.
        var gold = FeedbackTriggers.LevelCode("gold")!;
        Assert.Null(Check("Gold QC", "Certification", gold, "15", forms, null, out var t));
        Assert.Equal(new FeedbackAddedForms.Trigger("Gold QC", "Certification", gold, "15"), t);
        Assert.Null(Check("Site quality check", "Certification", null, "15", forms, "form_1", out t));
        Assert.Null(t.Level);
        Assert.Null(Check("QC", "Certification", null, "15", [.. StandardFive, Added("form_1", "Old", "Certification", "15", deleted: true)], null, out _));

        // Other modules: their own statuses; Certification's level is ignored elsewhere.
        Assert.Null(Check(" Agency allotted ", "surveillance", Silver, "8", forms, null, out t));
        Assert.Equal(new FeedbackAddedForms.Trigger("Agency allotted", "Surveillance", null, "8"), t);
        Assert.Null(Check("Approved", "Incentives", null, "Approved", forms, null, out _));
        Assert.Equal(FeedbackRules.EmojiMessage, Check("Visit \U0001F600", "Certification", null, "15", forms, null, out _));
    }

    [Fact]
    public void The_statuses_are_the_tat_statuses_of_each_module()
    {
        Assert.Equal(FeedbackModules.All, Catalogue.Select(m => m.Key));
        var certification = Catalogue[0];
        Assert.Contains(certification.Statuses, s => s.Code == "15");
        Assert.DoesNotContain(certification.Statuses, s => s.Code == "registered");   // milestones of the history are not statuses
        var bronze = certification.Levels!.Single(l => l.Code == FeedbackTriggers.LevelCode("bronze"));
        Assert.DoesNotContain(bronze.Statuses, s => s.Code == "8");
        Assert.Contains(certification.Levels!.Single(l => l.Code == Silver).Statuses, s => s.Code == "8");
        Assert.Contains(Catalogue[1].Statuses, s => s.Code == "100" && s.Name == "Deliverables accepted by the MSME");
        Assert.Null(Catalogue[1].Levels);
        Assert.Equal(["Submitted", "WithAgency", "Verifying", "OnsiteWithAgency", "OnsiteVisit", "Approved", "Rejected"], Catalogue[3].Statuses.Select(s => s.Code));
        Assert.Equal("Approved, payment pending", FeedbackTriggers.StatusName(Catalogue, "Incentives", null, "Approved"));
        Assert.Equal(("Certification", "13", (string?)null), FeedbackTriggers.TriggerOf(Standard("assessment")));
    }

    [Fact]
    public void The_sweep_reads_the_module_s_cases_at_the_form_s_status_and_names_the_module_s_people()
    {
        Assert.Contains("FROM ZED_CONSULTANT.dbo.MsmeCertifications c", FeedbackSweep.AddedCasesSql("Handholding"));
        Assert.Contains("FROM ZED_SURVEILLANCE.dbo.Users u", FeedbackSweep.AddedCasesSql("Surveillance"));
        Assert.Contains("c.AssessmentFlow", FeedbackSweep.AddedCasesSql("Certification"));
        Assert.Contains("c.CertificationStatus = @Status AND c.CertificationStatusDate >= @Since AND (@Level IS NULL OR c.Certification = @Level)", FeedbackSweep.AddedCasesSql("Certification"));
        Assert.Throws<ArgumentException>(() => FeedbackSweep.AddedCasesSql("Incentives"));
        Assert.Contains("f.DecidedOn >= @Since AND f.SchemeStatus = 'Rejected'", FeedbackSweep.AddedIncentivesSql("Rejected"));
        Assert.Contains("f.SubmittedOn >= @Since AND NOT EXISTS", FeedbackSweep.AddedIncentivesSql("Submitted"));
        Assert.Throws<ArgumentException>(() => FeedbackSweep.AddedIncentivesSql("Draft"));

        var c = new FeedbackSweep.CaseRow(41, " " + Me, "Gold", 13, null, null, null, new DateTime(2026, 12, 6), 2, "CO1", "Acme CO", null, null, "CONS1", "Lead", null, null);
        var (e, subjects) = FeedbackSweep.AddedEvent("form_2", "Handholding", c);
        Assert.Equal((Me, "form_2", "Consultancy", 41, 2), (e.ZedId, e.StepKey, e.SourceSystem, e.SourceId, e.Milestone));
        Assert.Equal([FeedbackSubjectKinds.ConsultantOrganisation, FeedbackSubjectKinds.Consultant], subjects.Select(s => s.Kind));
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0), FeedbackSweep.AddedSince(_steps[^1], new DateTime(2026, 12, 1)));
        Assert.Equal(new DateTime(2026, 12, 7), FeedbackSweep.AddedSince(_steps[^1], new DateTime(2026, 12, 7)));
    }

    [Fact]
    public async Task The_sweep_records_an_added_form_s_cases_and_mails_its_request()
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings;"] = _ => [new { SettingKey = FeedbackSweep.StartedSetting, SettingValue = "2026-12-01 00:00:00" }];
        _steps = [.. StandardFive.Select(s => s with { Enabled = false }), Added("form_1", "Site quality check", "Certification", "15", Silver),
            Added("form_2", "Old form", "Handholding", "13", deleted: true) with { Enabled = false }];
        var sql = FeedbackSweep.AddedCasesSql("Certification");
        _host.Sql.Queries[sql] = _ => [new FeedbackSweep.CaseRow(41, Me, Silver, 15, null, null, "DesktopOnsite", new DateTime(2026, 12, 6), null, "AGENCY1", "Acme", "ASSESSOR1", "Desk", "ASSESSOR2", "Site", null, null)];
        _host.Sql.Queries[FeedbackRecorder.InsertDueSql] = _ => [56];
        _host.Sql.Queries[FeedbackMailer.UnmailedSql] = _ =>
        [
            new
            {
                Id = 56, ZedId = Me, StepKey = "form_1", SourceSystem = "Main", SourceId = 41, Level = Silver, Milestone = (int?)null, SchemeCode = (string?)null,
                Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 6), MailedOn = (DateTime?)null, Status = "Pending",
            },
        ];
        using var scope = _host.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<FeedbackSweep>().RunAsync(CancellationToken.None);

        Assert.Equal((1, 1), (result.Recorded, result.Requests));
        var read = Assert.Single(_host.Sql.Calls, x => x.Name == sql).Args;
        Assert.Equal(("15", Silver, "form_1", "Main"), (FakeSql.Arg(read, "Status"), FakeSql.Arg(read, "Level"), FakeSql.Arg(read, "StepKey"), FakeSql.Arg(read, "System")));
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0), DateTime.Parse(FakeSql.Arg(read, "Since")!, System.Globalization.CultureInfo.CurrentCulture));
        Assert.Equal("form_1", FakeSql.Arg(Assert.Single(_host.Sql.Calls, x => x.Name == FeedbackRecorder.InsertDueSql).Args, "StepKey"));
        // The standard forms are off and the deleted form is not read.
        Assert.DoesNotContain(_host.Sql.Calls, x => x.Name == FeedbackSweep.MainCasesSql || x.Name == FeedbackSweep.AddedCasesSql("Handholding"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("Your feedback: Site quality check - " + Me, mail.Subject);
        Assert.Contains("Site quality check", mail.HtmlBody);
        Assert.Contains("/feedback/answer?t=", mail.HtmlBody);
    }

    [Fact]
    public async Task The_unit_s_card_of_an_added_form_carries_its_name_and_module()
    {
        _host.Sql.Queries[FeedbackStore.PendingSql] = _ =>
        [
            new
            {
                Id = 7, ZedId = Me, StepKey = "form_1", SourceSystem = "Main", SourceId = 41, Level = Silver, Milestone = (int?)null, SchemeCode = (string?)null,
                Topic = (string?)null, CreatedOn = new DateTime(2026, 12, 6), MailedOn = (DateTime?)null, Status = "Pending",
            },
        ];
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        var card = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/msme/feedback/pending")).EnumerateArray());
        Assert.Equal(("form_1", "Site quality check", "Certification", "How was the quality check?"),
            (card.GetProperty("step").GetString(), card.GetProperty("name").GetString(), card.GetProperty("module").GetString(), card.GetProperty("question").GetString()));
    }

    [Fact]
    public async Task The_admin_adds_changes_and_deletes_a_form()
    {
        _host.Sql.Queries[FeedbackAddedForms.InsertSql] = _ => ["form_2"];
        string? monthStart = null;
        _host.Sql.Queries[FeedbackAdminController.StatsSql] = args =>
        {
            monthStart = FakeSql.Arg(args, "MonthStart");
            return [new FeedbackAdminController.StepStats("form_1", 7, 6, 2, 1, 4.5m)];
        };
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");

        // The settings: every form with what asks it, and the modules' statuses.
        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/staff/feedback/settings");
        var added = settings.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("stepKey").GetString() == "form_1");
        Assert.Equal(("Site quality check", "15", true), (added.GetProperty("name").GetString(), added.GetProperty("triggerStatus").GetString(), added.GetProperty("custom").GetBoolean()));
        Assert.False(string.IsNullOrEmpty(added.GetProperty("triggerName").GetString()));
        var certificate = settings.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("stepKey").GetString() == "certificate");
        Assert.Equal(("16", false), (certificate.GetProperty("triggerStatus").GetString(), certificate.GetProperty("custom").GetBoolean()));
        Assert.Equal(4, settings.GetProperty("modules").GetArrayLength());
        // 2026-12-09 (redesign): each form's answers and average for the list and the summary strip, this Indian month's.
        var stat = Assert.Single(settings.GetProperty("stats").EnumerateArray());
        Assert.Equal(("form_1", 7, 6, 2, 1, 4.5m), (stat.GetProperty("stepKey").GetString(), stat.GetProperty("answered").GetInt32(), stat.GetProperty("rated").GetInt32(),
            stat.GetProperty("answeredThisMonth").GetInt32(), stat.GetProperty("pending").GetInt32(), stat.GetProperty("average").GetDecimal()));
        Assert.Equal(FeedbackAdminController.MonthStartUtc(DateTime.UtcNow).ToString(), monthStart);

        object Form(string name, string module, string? level, string status, bool sendMail = true) => new
        {
            name, module, level, status, enabled = true, sendMail,
            fields = new object[] { new { key = (string?)null, label = "How was it?", type = "rating", options = Array.Empty<string>(), required = true, enabled = true } },
        };
        Assert.StartsWith("The standard form \"Certificate issued\"", await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/forms", Form("Certified", "Certification", null, "16"))).ProblemTitle());
        Assert.StartsWith("The form \"Site quality check\"", await (await admin.PostAsJsonAsync("/api/staff/feedback/settings/forms", Form("QC", "Certification", null, "15"))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.InsertSql);

        var ok = await admin.PostAsJsonAsync("/api/staff/feedback/settings/forms", Form("Onsite visit", "Incentives", null, "OnsiteVisit", sendMail: false));
        ok.EnsureSuccessStatusCode();
        Assert.Equal("form_2", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stepKey").GetString());
        var insert = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.InsertSql).Args;
        Assert.Equal(("Onsite visit", "Incentives", null, "OnsiteVisit", "False", "How was it?"),
            (FakeSql.Arg(insert, "Name"), FakeSql.Arg(insert, "Module"), FakeSql.Arg(insert, "Level"), FakeSql.Arg(insert, "Status"), FakeSql.Arg(insert, "SendMail"), FakeSql.Arg(insert, "Question")));
        Assert.Equal("form_2", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackForms.SaveSql).Args, "StepKey"));

        // Changing the added form: its name and trigger; the list's switch (no name sent) keeps them.
        (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/form_1", Form("Site QC", "Certification", "", "14"))).EnsureSuccessStatusCode();
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.UpdateSql).Args;
        Assert.Equal(("form_1", "Site QC", null, "14"), (FakeSql.Arg(update, "Step"), FakeSql.Arg(update, "Name"), FakeSql.Arg(update, "Level"), FakeSql.Arg(update, "Status")));
        (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/form_1", new { enabled = false, fields = Array.Empty<object>(), sendMail = true })).EnsureSuccessStatusCode();
        Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.UpdateSql);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/staff/feedback/settings/steps/form_9", new { enabled = false, fields = Array.Empty<object>() })).StatusCode);

        // Deleting: an added form only.
        Assert.Equal("A standard form cannot be deleted: switch it off instead.", await (await admin.DeleteAsync("/api/staff/feedback/settings/forms/certificate")).ProblemTitle());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/staff/feedback/settings/forms/other")).StatusCode);
        _host.Sql.Executes[FeedbackAddedForms.DeleteSql] = (_, _) => 1;
        (await admin.DeleteAsync("/api/staff/feedback/settings/forms/form_1")).EnsureSuccessStatusCode();
        Assert.Equal(("form_1", "ADMIN1"), (FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.DeleteSql).Args, "Step"),
            FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == FeedbackAddedForms.DeleteSql).Args, "By")));

        // A login given the Feedback tick sees the forms' names, never adds one.
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Contains(options.GetProperty("forms").EnumerateArray(), f => f.GetProperty("stepKey").GetString() == "form_1" && f.GetProperty("name").GetString() == "Site quality check");
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync("/api/staff/feedback/settings/forms", Form("X", "Certification", null, "14"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.DeleteAsync("/api/staff/feedback/settings/forms/form_1")).StatusCode);
    }

    [Fact]
    public void The_step_keys_of_added_forms()
    {
        Assert.True(FeedbackSteps.IsAdded("form_1"));
        Assert.True(FeedbackSteps.IsAnyStep("form_12"));
        Assert.True(FeedbackSteps.IsAnyStep("assessment"));
        Assert.False(FeedbackSteps.IsAdded("form_0"));
        Assert.False(FeedbackSteps.IsAdded("form_"));
        Assert.False(FeedbackSteps.IsAdded("form_1x"));
        Assert.False(FeedbackSteps.IsAdded("assessment"));
        Assert.Equal("Handholding milestone 2 (Gold)", FeedbackMailer.About(
            new FeedbackDueRow(1, Me, "form_2", "Consultancy", 4, FeedbackTriggers.LevelCode("gold"), 2, null, null, DateTime.UtcNow, null, "Pending"),
            Added("form_2", "Visit", "Handholding", "13")));
    }

    [Fact]
    public void The_month_of_the_summary_is_the_indian_month()
    {
        // 31-12-2026 19:00 UTC is 01-01-2027 00:30 in India: January's answers count from 31-12-2026 18:30 UTC.
        Assert.Equal(new DateTime(2026, 12, 31, 18, 30, 0), FeedbackAdminController.MonthStartUtc(new DateTime(2026, 12, 31, 19, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 11, 30, 18, 30, 0), FeedbackAdminController.MonthStartUtc(new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc)));
    }
}
