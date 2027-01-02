using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Stand-in for the certificate/report service (implemented by another feature).</summary>
public sealed class FakeAssessmentDocuments : IAssessmentDocuments
{
    public static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF");
    public ConcurrentQueue<(string Kind, string ZedId, string Certification)> Calls { get; } = new();
    public bool FailCertificates { get; set; }
    public bool FailReports { get; set; }

    public Task<DocumentFile> IssueCertificateAsync(string zedId, string certification, CancellationToken ct)
    {
        Calls.Enqueue(("certificate", zedId, certification));
        if (FailCertificates) throw new NotSupportedException("Certificate generation is not ported yet.");
        return Task.FromResult(new DocumentFile(CertificationCompletion.CertificatePath(zedId, certification), Pdf));
    }

    public Task<DocumentFile> RenderReportAsync(string zedId, string certification, CancellationToken ct)
    {
        Calls.Enqueue(("report", zedId, certification));
        if (FailReports) throw new NotSupportedException("Report generation is not ported yet.");
        return Task.FromResult(new DocumentFile($"PDFs/SA/{zedId}/{certification}_Report.pdf", Pdf));
    }
}

/// <summary>The real pipeline of <see cref="TestHost"/> with the documents service faked, and signed-in clients for it.</summary>
public static class ReviewTestHost
{
    public static WebApplicationFactory<Program> WithDocuments(TestHost host, FakeAssessmentDocuments documents) =>
        host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IAssessmentDocuments>();
            s.AddSingleton<IAssessmentDocuments>(documents);
        }));

    public static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string? userId)
    {
        var cookies = new CookieContainer();
        var client = app.CreateDefaultClient(new Xsrf(cookies, app.Server.BaseAddress));
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        if (userId is null) return client;
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private sealed class Xsrf(CookieContainer cookies, Uri baseAddress) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!.IsAbsoluteUri ? request.RequestUri : new Uri(baseAddress, request.RequestUri);
            var header = cookies.GetCookieHeader(uri);
            if (header.Length > 0) request.Headers.Add("Cookie", header);
            if (request.Method != HttpMethod.Get && cookies.GetCookies(uri)["XSRF-TOKEN"] is { } xsrf)
                request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf.Value));
            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
                foreach (var c in setCookies) cookies.SetCookies(uri, c);
            return response;
        }
    }
}

public sealed class MonitoringReviewTests : IDisposable
{
    private static readonly string[] AgencyTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AgencyQcKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Bronze = "/api/staff/monitoring/review/ZEDMSME000001/Bronze";
    private const string Silver = "/api/staff/monitoring/review/ZEDMSME000001/Silver";

    private readonly TestHost _host = new();
    private readonly FakeAssessmentDocuments _docs = new();
    private readonly WebApplicationFactory<Program> _app;

    /// <summary>MsmeCertifications rows by certification: allotted to AGENCY1 (DA) / AGENCYSV (SA).</summary>
    private readonly Dictionary<string, object> _records = new()
    {
        ["Bronze"] = Record("Bronze", 5, 0, "AGENCY1"),
        ["Silver"] = Record("Silver", 15, 1, "AGENCYSV"),
    };

    private static object Record(string level, int status, int nc, string agency, bool? auto = null) => new
    {
        ZedId = Zed, Certification = level, CertificationStatus = status, NcCount = nc, NcStatus = 0,
        Nc1Status = 0, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
        DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null,
        CertificationBodyUserId = agency, SiteAssessorId = "ASSESSORSV", CoAssessorId = (string?)null, IsAutoReject = auto,
    };

    public MonitoringReviewTests()
    {
        DaTestUsers.Install(_host.Sql);
        _app = ReviewTestHost.WithDocuments(_host, _docs);
        var q = _host.Sql.Queries;
        q[AssessmentRecords.CertificationSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && _records.TryGetValue(FakeSql.Arg(args, "Certification") ?? "", out var r) ? [r] : [];
        q[AssessmentRecords.ProductSql] = args => Mine(args, 21) ? [new { Id = 21L, NcCount = 0 }] : [];
        q[AssessmentRecords.RequirementSql] = args => Mine(args, 11) ? [new { Id = 11L, NcCount = 1 }] : [];
        q[AssessmentRecords.SectionSql] = args => Mine(args, 41) ? [new { Id = 41L, NcCount = 0 }] : [];
        q[MonitoringReviewController.AnyPhotoSql] = args => Mine(args, 61) ? [new { Id = 61L, NcCount = 0 }] : [];
        q[MonitoringReviewController.MeetingSql] = args => Mine(args, 71) ? [new { Id = 71L }] : [];
        q[MonitoringReviewController.AssessorCommentSql] = args => Mine(args, 81) ? [new { Id = 81L, NcCount = 1 }] : [];
        q[MonitoringReviewController.SaPhotoSql] = args => Mine(args, 91) ? [new { Id = 91L, NcCount = 1 }] : [];

        var details = (Func<object?, Zed.Core.Data.ResultSets>)(_ => FakeSql.Sets([new
        {
            EnterpriseName = "ACME ENTERPRISE", EmailId = "unit@x.test", EstablishmentName = "ACME ENTERPRISE", PUnitName = "Acme <Castings>",
            RejectedZedId = Zed + "_D_45", MobileNo = "9999999999", AgencyEmailId = "agency@x.test", Password = "Secret#1",
        }]));
        _host.Sql.Procs["SP_DA_GET_CERTIFICATE_DETAILS"] = details;
        _host.Sql.Procs["SP_RA_GET_CERTIFICATE_DETAILS"] = details;
    }

    private static bool Mine(object? args, long id) => FakeSql.Arg(args, "Id") == id.ToString() && FakeSql.Arg(args, "ZedId") == Zed;

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private Task<HttpClient> As(string? user) => ReviewTestHost.SignInAsync(_app, user);

    private IEnumerable<object?> CallsTo(string name) => _host.Sql.Calls.Where(c => c.Name == name).Select(c => c.Args);

    /// <summary>2026-11-16 (the user): the site assessor's "Validation required" answers, checked by the agency on its site review.</summary>
    [Fact]
    public async Task The_agency_checks_the_site_assessors_answers_and_a_not_valid_one_holds_the_final_submit()
    {
        const string Form = global::Zed.Core.Forms.AppFormCatalogue.AssessorBasicInfo;
        var answers = new List<global::Zed.Core.Forms.AppFormCheckRow> { new() { FormKey = Form, FieldKey = "cf_machines", Value = "12" } };
        _host.Sql.Queries[global::Zed.Core.Forms.SqlAppFormStore.FieldsSql] = args => FakeSql.Arg(args, "FormKey") == Form
            ? [new global::Zed.Core.Forms.AppFormFieldRow(Form, "cf_machines", true, "Machines on the floor", null, "number", true, true, 100, "basic", null, "ADMIN1", null, null, null, true)]
            : [];
        _host.Sql.Queries[global::Zed.Core.Forms.AppFormChecks.RowsSql] = _ => answers.ToList();
        var agency = await As("AGENCYSV");

        var checks = (await agency.GetFromJsonAsync<MonitoringReviewController.FormChecksResponse>(Silver + "/form-checks"))!;
        Assert.True(checks.Applies && checks.CanCheck);
        Assert.Equal(("cf_machines", "12"), (Assert.Single(checks.Items).Key, checks.Items[0].Value));

        // Not checked yet: no final submit.
        var unchecked_ = await agency.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks });
        Assert.Contains("not checked 1 answer", await unchecked_.ProblemTitle());

        // Not valid: stored for the agency stage, and the final submit waits for the site assessor's correction.
        var saved = await agency.PostAsJsonAsync(Silver + "/form-checks", new { form = Form, key = "cf_machines", status = "No", remarks = "Count again" });
        Assert.Contains("sent back to the site assessor", (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var check = _host.Sql.Calls.Last(c => c.Name == global::Zed.Core.Forms.AppFormChecks.CheckSql);
        Assert.Equal(("No", "AG", "0"), (FakeSql.Arg(check.Args, "Status"), FakeSql.Arg(check.Args, "Stage"), FakeSql.Arg(check.Args, "Round")));
        answers[0] = answers[0] with { ValidStatus = "No", ValidStage = "AG", ValidRound = 0, ValidRemarks = "Count again" };
        var held = await agency.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks });
        Assert.Contains("sent back for correction", await held.ProblemTitle());
        Assert.Empty(CallsTo("SP_V4_RA_FINAL_SUBMIT"));

        // Another agency cannot check.
        var other = await As("AGENCY1");
        Assert.NotEqual(HttpStatusCode.OK, (await other.PostAsJsonAsync(Silver + "/form-checks", new { form = Form, key = "cf_machines", status = "Yes" })).StatusCode);
    }

    private static readonly string[] ChangeProcs =
    [
        "SP_MONITORING_UPDATE_AGENCY_REMARKS", "SP_MONITORING_RA_UPDATE_AGENCY_REMARKS", "SP_ASSESSMENT_RA_UPDATE_COMMENTS",
        "SP_V4_DA_FINAL_SUBMIT", "SP_V4_RA_FINAL_SUBMIT", "SP_MONITORING_SEND_BACK_TO_ASSESSOR",
        "SP_MONITORING_REJECT_FINAL_SUBMIT", "SP_MONITORING_REJECT_CERTIFICATION",
    ];

    private void AssertNothingChanged()
    {
        Assert.DoesNotContain(_host.Sql.Calls, c => ChangeProcs.Contains(c.Name));
        Assert.Empty(_docs.Calls);
        Assert.Empty(_host.Email.Sent);
    }

    private static object Body => new { kind = "product", id = 21, remarks = "ok", checklist = AgencyTicks, confirmed = true, sectionId = 41, comments = "c" };

    // ------------------------------------------------------------------ access

    [Fact]
    public async Task Review_actions_need_a_signed_in_user()
    {
        var client = await As(null);
        foreach (var action in new[] { "/remarks", "/ofi-comments", "/final-submit", "/send-back", "/reject" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Bronze + action, Body)).StatusCode);
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("ASSESSOR1")]
    [InlineData("QC1")]
    [InlineData("ADMIN1")]
    [InlineData("MADMIN")]
    public async Task Only_the_agency_edits_remarks_final_submits_and_rejects(string user)
    {
        var client = await As(user);
        foreach (var action in new[] { "/remarks", "/final-submit", "/reject" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Bronze + action, Body)).StatusCode);
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("/remarks")]
    [InlineData("/send-back")]
    public async Task Text_the_database_cannot_keep_is_refused_not_saved_as_question_marks(string action)
    {
        var client = await As("AGENCY1");
        var answer = await client.PostAsJsonAsync(Bronze + action, new { kind = "product", id = 21, remarks = "कृपया ठीक करें ₹500" });
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.StartsWith("Some characters in the remarks cannot be saved", await answer.ProblemTitle());
        AssertNothingChanged();
    }

    [Fact]
    public async Task Another_agency_cannot_touch_the_record()
    {
        var client = await As("AGENCY2");
        foreach (var action in new[] { "/remarks", "/final-submit", "/send-back", "/reject" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Bronze + action, Body)).StatusCode);
        AssertNothingChanged();
    }

    [Fact]
    public async Task Agency_needs_the_sub_role_of_the_page()
    {
        // Desktop review needs DesktopVerification; AGENCYSV only has SiteVerification.
        _records["Bronze"] = Record("Bronze", 5, 0, "AGENCYSV");
        var sv = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.Forbidden, (await sv.PostAsJsonAsync(Bronze + "/final-submit", Body)).StatusCode);
        // Site review needs SiteVerification; AGENCY1 only has DesktopVerification.
        _records["Silver"] = Record("Silver", 15, 0, "AGENCY1");
        var da = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await da.PostAsJsonAsync(Silver + "/final-submit", Body)).StatusCode);
        AssertNothingChanged();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task Actions_are_refused_outside_the_quality_check(int status)
    {
        _records["Bronze"] = Record("Bronze", status, 0, "AGENCY1");
        var client = await As("AGENCY1");
        foreach (var action in new[] { "/remarks", "/final-submit", "/send-back", "/reject" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Bronze + action, Body)).StatusCode);
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("/api/staff/monitoring/review/ZED'1/Bronze/final-submit")]
    [InlineData("/api/staff/monitoring/review/ZEDMSME000001/Platinum/final-submit")]
    public async Task Malformed_requests_are_refused(string url)
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, Body)).StatusCode);
        AssertNothingChanged();
    }

    // ------------------------------------------------------------------ desktop review

    [Fact]
    public async Task Agency_edits_remarks_of_rows_of_the_record_only()
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "product", id = 21, remarks = " Fine " })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "photo", id = 61, remarks = "Clear" })).StatusCode);

        var calls = CallsTo("SP_MONITORING_UPDATE_AGENCY_REMARKS").ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal("MsmeProducts", FakeSql.Arg(calls[0], "TableName"));
        Assert.Equal("21", FakeSql.Arg(calls[0], "Id"));
        Assert.Equal("Fine", FakeSql.Arg(calls[0], "Remarks"));
        Assert.Equal("Bronze", FakeSql.Arg(calls[0], "CertificationType"));
        Assert.Equal("AGENCY1", FakeSql.Arg(calls[0], "UserId"));
        Assert.Equal("MsmePhotos", FakeSql.Arg(calls[1], "TableName"));

        // Another record's row, a table the desktop page does not edit, and empty or long remarks.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "product", id = 99, remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "meeting", id = 71, remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "Users", id = 1, remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "product", id = 21, remarks = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/remarks", new { kind = "product", id = 21, remarks = new string('x', 2001) })).StatusCode);
        Assert.Equal(2, CallsTo("SP_MONITORING_UPDATE_AGENCY_REMARKS").Count());
    }

    [Fact]
    public async Task Final_submit_needs_every_item_of_the_agency_checklist()
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/final-submit", new { checklist = new[] { "quality" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/final-submit", new { checklist = Array.Empty<string>() })).StatusCode);
        AssertNothingChanged();
    }

    [Fact]
    public async Task Bronze_final_submit_certifies_and_mails_certificate_and_report()
    {
        var client = await As("AGENCY1");
        var r = await client.PostAsJsonAsync(Bronze + "/final-submit", new { checklist = AgencyTicks, zedId = "ZEDMSME999999" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var call = Assert.Single(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
        Assert.Equal(Zed, FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Bronze", FakeSql.Arg(call, "CertificationType"));
        Assert.Equal("AGENCY1", FakeSql.Arg(call, "UserId"));
        Assert.Matches("^[1-9a-z]{12}$", FakeSql.Arg(call, "QrCodeSeqNo")); // 2026-12-19 (security review L-02): 12 characters
        // 2026-11-17: the agency's ticks recorded with the submission (the desktop items, as worded).
        var ticks = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO dbo.AssessorComments", StringComparison.Ordinal) && c.Name.Contains("'SubmitChk'"));
        Assert.Equal(("agency-qc", "Desktop", "Agency", "AGENCY1"),
            (FakeSql.Arg(ticks.Args, "Checklist"), FakeSql.Arg(ticks.Args, "Stage"), FakeSql.Arg(ticks.Args, "Role"), FakeSql.Arg(ticks.Args, "By")));
        Assert.StartsWith("1. I have reviewed all the exemptions", FakeSql.Arg(ticks.Args, "Text"));

        Assert.Contains(("certificate", Zed, "Bronze"), _docs.Calls);
        // The documents service records the generation status itself.
        Assert.Empty(CallsTo("SP_INSERT_CERTIFICATE_GENERATION_STATUS"));

        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.Contains("Certificate and Assessment Report", mail.Subject);
        Assert.EndsWith(Zed, mail.Subject);
        // 2026-11-15: the certificate is attached; the report is a "View report" link to its page (sign-in needed).
        Assert.Equal(["Bronze.pdf"], mail.Attachments!.Select(a => a.FileName));
        Assert.DoesNotContain(("report", Zed, "Bronze"), _docs.Calls);
        Assert.Contains("/msme/report/assessment/Bronze", mail.HtmlBody);
        Assert.Contains("View report", mail.HtmlBody);
        Assert.DoesNotContain("Secret#1", mail.HtmlBody);
        Assert.DoesNotContain("ReportSummary", mail.HtmlBody);
        Assert.Contains("/msme/login", mail.HtmlBody);
    }

    [Fact]
    public async Task Silver_desktop_final_submit_only_completes_the_desktop_verification()
    {
        _records["Silver"] = Record("Silver", 5, 0, "AGENCY1");
        var client = await As("AGENCY1");
        var r = await client.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Single(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
        Assert.Empty(CallsTo("SP_V4_RA_FINAL_SUBMIT"));
        Assert.Empty(_docs.Calls);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Final_submit_is_kept_when_the_certificate_cannot_be_generated()
    {
        _docs.FailCertificates = true;
        var client = await As("AGENCY1");
        var r = await client.PostAsJsonAsync(Bronze + "/final-submit", new { checklist = AgencyTicks });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("could not be generated", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Single(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
        // No mail without a certificate.
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Certificate_is_mailed_without_the_report_when_the_report_fails()
    {
        _docs.FailReports = true;
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/final-submit", new { checklist = AgencyTicks })).StatusCode);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal(["Bronze.pdf"], mail.Attachments!.Select(a => a.FileName));
    }

    [Fact]
    public async Task A_second_final_submit_that_waited_for_the_first_gets_already_decided()
    {
        using var submitting = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _host.Sql.Procs["SP_V4_DA_FINAL_SUBMIT"] = _ =>
        {
            submitting.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            _records["Bronze"] = Record("Bronze", 6, 0, "AGENCY1");   // certified
            return FakeSql.Sets();
        };
        var reads = 0;
        var records = _host.Sql.Queries[AssessmentRecords.CertificationSql];
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args =>
        {
            var rows = records(args).ToList();
            Interlocked.Increment(ref reads);
            return rows;
        };
        var client = await As("AGENCY1");
        var body = new { checklist = AgencyTicks };

        var first = Task.Run(() => client.PostAsJsonAsync(Bronze + "/final-submit", body));
        Assert.True(submitting.Wait(TimeSpan.FromSeconds(10)));
        var before = Volatile.Read(ref reads);
        // The double click: it passes the status check (still 5) while the first decision runs, and waits for it.
        var second = Task.Run(() => client.PostAsJsonAsync(Bronze + "/final-submit", body));
        for (var i = 0; i < 400 && Volatile.Read(ref reads) == before; i++) await Task.Delay(25);
        release.Set();

        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        var r = await second;
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(MonitoringReviewController.AlreadyDecided, await r.ProblemTitle());
        // One certification: one procedure call (one QR code) and one mail.
        Assert.Single(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
        Assert.Single(_host.Email.Sent);
    }

    [Fact]
    public async Task Agency_sends_back_from_the_quality_check_with_remarks()
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "Recheck 1.2" })).StatusCode);
        var call = Assert.Single(CallsTo("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        Assert.Equal("Recheck 1.2", FakeSql.Arg(call, "SendBackRemarks"));
        Assert.Equal("2", FakeSql.Arg(call, "RoleId"));
        Assert.Equal("AGENCY1", FakeSql.Arg(call, "UserId"));
        // 2026-12-01 (the user): the procedure writes this send back only to BackendChangesHistory; the history line is added
        // after it, with who sent it back and the remarks.
        var names = _host.Sql.Calls.Select(c => c.Name).ToList();
        Assert.True(names.IndexOf(CaseHistory.LastIdSql) < names.IndexOf("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        var line = Assert.Single(CallsTo(CaseHistory.RecordSql));
        Assert.True(names.IndexOf(CaseHistory.RecordSql) > names.IndexOf("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        Assert.Equal(CaseHistory.AgencySendBack, FakeSql.Arg(line, "StatusType"));
        Assert.Equal(CaseHistory.SendBackLines, FakeSql.Arg(line, "ProcLines"));
        Assert.Equal((Zed, "Bronze"), (FakeSql.Arg(line, "ZedId"), FakeSql.Arg(line, "Certification")));
        var text = FakeSql.Arg(line, "Descrip")!;
        Assert.StartsWith("Sent back to the desktop assessor from the agency's quality check by Agency ", text);
        Assert.Contains("AGENCY1", text);
        Assert.EndsWith(" Remarks: Recheck 1.2", text);

        // 2026-12-14 (the user: the assessor could not see the agency's comment): who sent it back, on the procedure's remarks row.
        var stamp = Assert.Single(CallsTo(SentBackNote.StampSql));
        Assert.True(names.IndexOf(SentBackNote.LastIdSql) < names.IndexOf("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        Assert.True(names.IndexOf(SentBackNote.StampSql) > names.IndexOf("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        Assert.Equal((Zed, "Bronze", "AGENCY1"), (FakeSql.Arg(stamp, "ZedId"), FakeSql.Arg(stamp, "Certification"), FakeSql.Arg(stamp, "By")));
        Assert.StartsWith("Agency ", FakeSql.Arg(stamp, "ByName"));
        Assert.Contains("AGENCY1", FakeSql.Arg(stamp, "ByName"));
    }

    private void MailDetails() => _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
    {
        EmailId = "unit@x.test", PUnitName = "Acme Castings", AgencyName = "Agency One", AssessorName = "Asha Assessor",
        AssessorEmailId = "assessor@x.test",
    }]);

    /// <summary>2026-12-17 (certification test): the send back mailed nobody and kept the first submit's status date.</summary>
    [Fact]
    public async Task Quality_check_send_back_mails_the_assessor_the_remarks_and_restarts_the_status_date()
    {
        MailDetails();
        var client = await As("AGENCY1");
        var r = await client.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "Recheck <1.2>" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("mailed the remarks", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var stamp = Assert.Single(CallsTo(MonitoringReviewController.RestampSql));
        Assert.Equal((Zed, "Bronze"), (FakeSql.Arg(stamp, "ZedId"), FakeSql.Arg(stamp, "Certification")));
        var names = _host.Sql.Calls.Select(c => c.Name).ToList();
        Assert.True(names.IndexOf(MonitoringReviewController.RestampSql) > names.IndexOf("SP_MONITORING_SEND_BACK_TO_ASSESSOR"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("assessor@x.test", mail.To);
        Assert.Contains("desktop verification sent back to you - " + Zed, mail.Subject);
        Assert.Contains("Recheck &lt;1.2&gt;", mail.HtmlBody);
        Assert.Contains("The assessment agency", mail.HtmlBody);
    }

    [Fact]
    public async Task Site_quality_check_send_back_mails_the_lead_assessor()
    {
        MailDetails();
        var client = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/send-back", new { remarks = "Photos" })).StatusCode);
        Assert.Single(CallsTo(MonitoringReviewController.RestampSql));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Contains("site assessment sent back to you", mail.Subject);
        Assert.Contains("Photos", mail.HtmlBody);
    }

    [Fact]
    public async Task Send_back_from_a_rejection_keeps_the_procedure_s_status_date()
    {
        MailDetails();
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: false);
        var agency = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await agency.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.Empty(CallsTo(MonitoringReviewController.RestampSql));
        Assert.Single(_host.Email.Sent);
    }

    [Fact]
    public async Task Send_back_without_an_assessor_e_mail_still_sends_back()
    {
        var client = await As("AGENCY1");
        var r = await client.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Sent back to the assessor.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Empty(_host.Email.Sent);
    }

    /// <summary>2026-12-17 (certification test): the unit heard nothing between the desktop sign-off and the visit allotment.</summary>
    [Fact]
    public async Task Desktop_sign_off_before_a_visit_mails_the_unit()
    {
        MailDetails();
        _records["Silver"] = Record("Silver", 5, 0, "AGENCY1");
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks })).StatusCode);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.StartsWith("Desktop verification completed", mail.Subject);
        Assert.Contains("onsite assessment", mail.HtmlBody);
        Assert.Empty(_docs.Calls);
    }

    [Fact]
    public void History_names_who_acted_once()
    {
        Assert.Equal("Agency AGENCY1 name (AGENCY1)", CaseHistory.Who("Agency", "AGENCY1 name", "AGENCY1"));
        Assert.Equal("Master Admin (walkthrough) (MADMINX)", CaseHistory.Who("Master Admin", "Master Admin (walkthrough)", "MADMINX"));
        Assert.Equal("Agency AG01", CaseHistory.Who("Agency", " ag01 ", "AG01"));
        Assert.Equal(" Remarks: Recheck 1.2 photo missing", CaseHistory.Remarks("Recheck 1.2" + Environment.NewLine + "photo missing"));
    }

    [Fact]
    public async Task Master_admin_sends_back_only_automatic_rejections()
    {
        var master = await As("MADMIN");
        // Quality check: agency only.
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" })).StatusCode);
        // Rejected by the assessor after NC5: agency only.
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" })).StatusCode);
        var agency = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await agency.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" })).StatusCode);
        // Rejected by the NC closure job: both (2027-01-02, rule 84: "Agency can send that. Also, master admin can also").
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: true);
        Assert.Equal(HttpStatusCode.OK, (await agency.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync(Bronze + "/send-back", new { remarks = "Extend" })).StatusCode);
        Assert.Equal(3, CallsTo("SP_MONITORING_SEND_BACK_TO_ASSESSOR").Count());
        Assert.Equal("7", FakeSql.Arg(CallsTo("SP_MONITORING_SEND_BACK_TO_ASSESSOR").Last(), "RoleId"));
        // 2026-12-01: each one in the history as who sent it back (the procedure chose the wording by the last round's status).
        var lines = CallsTo(CaseHistory.RecordSql).ToList();
        Assert.Equal([CaseHistory.AgencySendBack, CaseHistory.AgencySendBack, CaseHistory.MasterAdminSendBack], lines.Select(l => FakeSql.Arg(l, "StatusType")));
        Assert.StartsWith("Sent back from the rejection to the desktop assessor, into the last non-conformance round, by Master Admin ", FakeSql.Arg(lines[2], "Descrip"));
        Assert.EndsWith(" Remarks: Extend", FakeSql.Arg(lines[2], "Descrip"));
    }

    /// <summary>
    /// 2027-01-02 (rule 84, the user: "please also put reject option similar to the agency in master admin too"): the Master Admin
    /// confirms a partial rejection as the agency does, at the desktop and at the site, automatic or not; the history and the report
    /// say who; never a case still in quality check, and never while the ZED team's observation holds it.
    /// </summary>
    [Theory]
    [InlineData("Bronze", 7, "desktop", true)]
    [InlineData("Bronze", 7, "desktop", false)]
    [InlineData("Silver", 17, "site", true)]
    [InlineData("Silver", 17, "site", false)]
    public async Task Master_admin_rejects_as_the_agency_does(string level, int status, string stage, bool auto)
    {
        var url = $"/api/staff/monitoring/review/{Zed}/{level}/reject";
        var master = await As("MADMIN");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync(url, new { confirmed = true })).StatusCode);   // quality check
        _records[level] = Record(level, status, 6, level == "Bronze" ? "AGENCY1" : "AGENCYSV", auto: auto);
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [1];
        Assert.Equal(global::Zed.Portal.Features.Staff.Quality.QualityObservations.RejectionHeldMessage(1),
            await (await master.PostAsJsonAsync(url, new { confirmed = true })).ProblemTitle());
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [0];
        Assert.Equal(HttpStatusCode.BadRequest, (await master.PostAsJsonAsync(url, new { confirmed = false })).StatusCode);
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));

        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync(url, new { confirmed = true })).StatusCode);
        Assert.Single(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.Single(CallsTo("SP_MONITORING_REJECT_CERTIFICATION"));
        var line = FakeSql.Arg(Assert.Single(CallsTo(CaseHistory.RecordSql)), "Descrip")!;
        Assert.StartsWith("Rejection confirmed by Master Admin", line);
        Assert.Contains($"at the {stage} assessment", line);
        Assert.Equal("unit@x.test", Assert.Single(_host.Email.Sent).To);
        var why = global::Zed.Portal.Features.Documents.ReportPageRejection.From([new(1, CaseHistory.Rejected, line, new DateTime(2027, 1, 2))], null);
        Assert.Equal("masterAdmin", why.Decision);
        Assert.Equal("The ZED team confirmed the rejection.", why.Sentence());
    }

    [Fact]
    public async Task Agency_rejects_a_failed_unit_archives_it_and_tells_the_msme()
    {
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: true);
        // 2026-12-17 (e2e): the history of the archived copy says why (open after the last round, the agency confirmed).
        _host.Sql.Queries[global::Zed.Portal.Features.Documents.ReportPageRejection.HistorySql] = _ =>
        [
            new { Id = 1L, StatusType = "Nc2Raised", Descrip = "NC 2 Raised", CreatedDate = (DateTime?)new DateTime(2026, 12, 10) },
            new { Id = 2L, StatusType = "Assessor Rejected in NC 5", Descrip = "Assessor Rejected On December 12, 2026", CreatedDate = (DateTime?)new DateTime(2026, 12, 12) },
            new { Id = 3L, StatusType = CaseHistory.Rejected, Descrip = "Rejection confirmed by Agency A1 at the site assessment", CreatedDate = (DateTime?)new DateTime(2026, 12, 13) },
        ];
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = false })).StatusCode);
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = true })).StatusCode);
        var order = _host.Sql.Calls.Select(c => c.Name)
            .Where(n => n is "SP_MONITORING_REJECT_FINAL_SUBMIT" or "SP_RA_GET_CERTIFICATE_DETAILS" or "SP_MONITORING_REJECT_CERTIFICATION").ToList();
        Assert.Equal(["SP_MONITORING_REJECT_FINAL_SUBMIT", "SP_RA_GET_CERTIFICATE_DETAILS", "SP_MONITORING_REJECT_CERTIFICATION"], order);
        // 2026-12-01: who confirmed the rejection, on the procedure's line, before the archive renames the history.
        var all = _host.Sql.Calls.Select(c => c.Name).ToList();
        var line = Assert.Single(CallsTo(CaseHistory.RecordSql));
        Assert.True(all.IndexOf(CaseHistory.RecordSql) < all.IndexOf("SP_MONITORING_REJECT_CERTIFICATION"));
        Assert.Equal((CaseHistory.Rejected, CaseHistory.RejectedLines), (FakeSql.Arg(line, "StatusType"), FakeSql.Arg(line, "ProcLines")));
        Assert.StartsWith("Rejection confirmed by Agency ", FakeSql.Arg(line, "Descrip"));

        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.StartsWith("Rejection of your application", mail.Subject);
        Assert.Contains("Acme &lt;Castings&gt;", mail.HtmlBody);
        Assert.DoesNotContain("Secret#1", mail.HtmlBody);
        // 2026-11-15: the archived copy's report page is linked (sign-in needed), nothing attached.
        Assert.DoesNotContain(_docs.Calls, c => c.Kind == "report");
        Assert.Null(mail.Attachments);
        Assert.Contains($"/msme/report/assessment/Bronze?record={Zed}_D_45", mail.HtmlBody);
        // 2026-12-17 (e2e): the reason, read under the archived copy, instead of "responses uploaded against all the Non-conformances".
        var history = Assert.Single(CallsTo(global::Zed.Portal.Features.Documents.ReportPageRejection.HistorySql));
        Assert.Equal($"{Zed}_D_45", FakeSql.Arg(history, "ZedId"));
        Assert.Contains("Reason: Non-conformances were still open after round 2, the last round allowed. The assessment agency confirmed the rejection.", mail.HtmlBody);
        Assert.DoesNotContain("assessment of responses uploaded", mail.HtmlBody);
    }

    /// <summary>
    /// 2026-12-22 (the user, ZEDM000042_D_27: "If any observation raised, the case could not be certified. Similarly, the same rule will
    /// be applicable for the rejection also. Till the clearance of the case, it could not be rejected"): the agency's Reject waits while
    /// the ZED team's open major / critical observation holds it (the same observations as the final submit), then goes through.
    /// </summary>
    [Fact]
    public async Task Agency_reject_waits_for_an_open_quality_observation()
    {
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: true);
        var open = 1;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [open];
        var client = await As("AGENCY1");

        var r = await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = true });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(global::Zed.Portal.Features.Staff.Quality.QualityObservations.RejectionHeldMessage(1), await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.Empty(_host.Email.Sent);

        // Not counted (the table unreadable): refused, never let through.
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => throw new ObservationsUnreadable();
        r = await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = true });
        Assert.Equal(global::Zed.Portal.Features.Staff.Quality.QualityObservations.NotChecked, await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));

        open = 0;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [open];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = true })).StatusCode);
        Assert.Single(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        // Counted for this case.
        var args = CallsTo(global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql).Last();
        Assert.Equal((Zed, "Bronze"), (FakeSql.Arg(args, "ZedId"), FakeSql.Arg(args, "Certification")));
    }

    private sealed class ObservationsUnreadable : System.Data.Common.DbException;

    /// <summary>2026-12-22: the certification itself stays held by the same observations (unchanged).</summary>
    [Fact]
    public async Task Final_submit_still_waits_for_an_open_quality_observation()
    {
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [1];
        var r = await (await As("AGENCY1")).PostAsJsonAsync(Bronze + "/final-submit", new { checklist = AgencyTicks });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingMessage(1), await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
    }

    /// <summary>
    /// 2026-12-22: the sweep leaves a partial rejection an open observation holds (logged, no mail), and rejects it on a later run once
    /// the observation is answered or closed (its date still makes it due).
    /// </summary>
    [Fact]
    public async Task The_sweep_skips_a_case_an_open_quality_observation_holds()
    {
        _records["Silver"] = Record("Silver", 17, 6, "AGENCYSV", auto: true);
        _host.Sql.Queries[PartialRejection.DueSql] = _ =>
            [new { Id = 0L, ZedId = Zed, Certification = "Silver", CertificationStatus = (int?)17, CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 1) }];
        var open = 1;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [open];

        await SweepAsync(new DateTime(2027, 3, 20, 10, 0, 0));
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_CERTIFICATION"));
        Assert.Empty(_host.Email.Sent);

        open = 0;
        await SweepAsync(new DateTime(2027, 3, 20, 11, 0, 0));
        Assert.Equal(PartialRejection.SystemUser, FakeSql.Arg(Assert.Single(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT")), "UserId"));
        Assert.Single(_host.Email.Sent);
    }

    /// <summary>2026-12-22: the review page counts the observations holding Reject (the page shows it disabled with the reason).</summary>
    [Fact]
    public async Task Desktop_review_page_counts_the_observations_holding_reject()
    {
        _records["Bronze"] = Record("Bronze", 7, 6, "AGENCY1", auto: true);
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets([new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 7, NcCount = 6 }]);
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [2];
        var review = (await (await As("AGENCY1")).GetFromJsonAsync<JsonElement>("/api/staff/assessment/da/ZEDMSME000001/Bronze"))
            .GetProperty("permissions").GetProperty("review");
        Assert.True(review.GetProperty("reject").GetBoolean());
        Assert.Equal(2, review.GetProperty("rejectHeld").GetInt32());

        // Not counted where Reject is not offered (the quality check).
        _records["Bronze"] = Record("Bronze", 5, 0, "AGENCY1");
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets([new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 5, NcCount = 0 }]);
        var qc = (await (await As("AGENCY1")).GetFromJsonAsync<JsonElement>("/api/staff/assessment/da/ZEDMSME000001/Bronze"))
            .GetProperty("permissions").GetProperty("review");
        Assert.Equal(0, qc.GetProperty("rejectHeld").GetInt32());
    }

    /// <summary>
    /// 2026-12-15 (the user: "If agency or admin have not reviewed the case, it will be rejected after that stipulated time from partial
    /// rejection, and report will be generated and shared with the MSME"): the sweep puts the NCs past their date into partial rejection,
    /// then rejects a partial rejection older than 15 days with the agency's own steps and the live report link.
    /// </summary>
    [Fact]
    public async Task The_sweep_rejects_a_partial_rejection_not_reviewed_in_time()
    {
        _records["Silver"] = Record("Silver", 17, 6, "AGENCYSV", auto: true);
        var now = new DateTime(2027, 3, 20, 10, 0, 0);
        // Partially rejected 16 calendar days ago: due on the default 15 days.
        _host.Sql.Queries[PartialRejection.DueSql] = _ =>
            [new { Id = 0L, ZedId = Zed + " ", Certification = "Silver", CertificationStatus = (int?)17, CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 4, 23, 0, 0) }];
        // 2026-12-15 (the user: "the auto rejection email editable in admin login"): its own Email Templates entry.
        _host.Sql.Queries["SELECT TemplateKey, Enabled, Subject, BodyHtml, UpdatedBy, UpdatedOn FROM dbo.V4EmailTemplates"] = _ =>
            [new { TemplateKey = global::Zed.Portal.Templates.EmailTemplateVariants.RejectionBySystem, Enabled = true, Subject = (string?)null,
                BodyHtml = (string?)"<p>Not reviewed in time: {{ZedId}}</p>{{StandardBody}}", UpdatedBy = (string?)"ADMIN1", UpdatedOn = (DateTime?)DateTime.Now }];
        await SweepAsync(now);

        var all = _host.Sql.Calls.Select(c => c.Name).ToList();
        Assert.True(all.IndexOf(PartialRejection.NcExpiryProc) < all.IndexOf(PartialRejection.DueSql));
        Assert.Single(CallsTo(PartialRejection.DueSql));
        Assert.Equal(PartialRejection.SystemUser, FakeSql.Arg(Assert.Single(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT")), "UserId"));
        Assert.Single(CallsTo("SP_MONITORING_REJECT_CERTIFICATION"));
        var line = Assert.Single(CallsTo(CaseHistory.RecordSql));
        Assert.Equal("Rejected by the system at the site assessment: the partial rejection was not reviewed within 15 days.", FakeSql.Arg(line, "Descrip"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.Contains($"/msme/report/assessment/Silver?record={Zed}_D_45", mail.HtmlBody);
        Assert.Contains($"Not reviewed in time: {Zed}", mail.HtmlBody);
    }

    [Fact]
    public async Task The_sweep_leaves_a_case_the_agency_decided_meanwhile()
    {
        _records["Silver"] = Record("Silver", 99, 6, "AGENCYSV");
        _host.Sql.Queries[PartialRejection.DueSql] = _ =>
            [new { Id = 0L, ZedId = Zed, Certification = "Silver", CertificationStatus = (int?)17, CertificationStatusDate = (DateTime?)DateTime.Now.AddDays(-30) }];
        await SweepAsync(DateTime.Now);
        Assert.Single(CallsTo(PartialRejection.NcExpiryProc));
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.Empty(_host.Email.Sent);
    }

    /// <summary>2026-12-15 (the user: "Please make 15 days editable in admin"): the level's own days decide (Certification Levels).</summary>
    [Fact]
    public async Task The_sweep_waits_for_the_level_s_own_review_days()
    {
        _records["Silver"] = Record("Silver", 17, 6, "AGENCYSV", auto: true);
        _host.Sql.Queries[PartialRejection.LevelDaysSql] = _ => [new { Code = "Silver", PartialRejectDays = (int?)20 }, new { Code = "Bronze", PartialRejectDays = (int?)null }];
        _host.Sql.Queries[PartialRejection.DueSql] = _ =>
            [new { Id = 0L, ZedId = Zed, Certification = "Silver", CertificationStatus = (int?)17, CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 1, 9, 0, 0) }];
        await SweepAsync(new DateTime(2027, 3, 21, 8, 0, 0));   // 20 days: not yet
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        await SweepAsync(new DateTime(2027, 3, 22, 0, 30, 0));  // 21 days
        Assert.Single(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.EndsWith("not reviewed within 20 days.", FakeSql.Arg(Assert.Single(CallsTo(CaseHistory.RecordSql)), "Descrip"));
    }

    [Fact]
    public void The_review_window_is_fifteen_days_then_the_day_after()
    {
        var w = PartialRejection.Of(new DateTime(2027, 3, 1, 23, 59, 0))!;
        Assert.Equal((new DateTime(2027, 3, 16), new DateTime(2027, 3, 17)), (w.ReviewBy, w.RejectsOn));
        Assert.Null(PartialRejection.Of(null));
        Assert.Equal(new DateTime(2027, 3, 31), PartialRejection.Of(new DateTime(2027, 3, 1, 8, 0, 0), 30)!.RejectsOn.AddDays(-1));
        Assert.Equal((15, 20, 15), (PartialRejection.DaysOf(null), PartialRejection.DaysOf(20), PartialRejection.DaysOf(400)));
    }

    /// <summary>
    /// 2026-12-17 (certification test: "No mail at partial rejection"): an NC past its closure date that the job moves to partial
    /// rejection mails the agency (review by the level's days) and the unit; a case the job leaves alone is not mailed.
    /// </summary>
    [Fact]
    public async Task The_sweep_mails_the_agency_and_the_unit_of_an_nc_past_its_date()
    {
        var ran = false;
        _host.Sql.Queries[PartialRejectionMails.ExpiringSql] = _ => ran ? [] :
            [new { Id = 45L, ZedId = Zed, Certification = "Silver", CertificationStatus = (int?)14, NcCount = (int?)2 },
             new { Id = 46L, ZedId = "ZEDMSME000099", Certification = "Gold", CertificationStatus = (int?)14, NcCount = (int?)1 }];
        _host.Sql.Procs[PartialRejection.NcExpiryProc] = _ => { ran = true; return FakeSql.Sets(); };
        // The job moved 45 (17); 46 was answered meanwhile and stays at 14.
        _host.Sql.Queries[PartialRejectionMails.MovedSql] = _ =>
            [new { Id = 45L, CertificationStatus = (int?)17, CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 20, 1, 0, 0) },
             new { Id = 46L, CertificationStatus = (int?)14, CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 1) }];
        _host.Sql.Queries[PartialRejection.LevelDaysSql] = _ => [new { Code = "Silver", PartialRejectDays = (int?)10 }];
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@x.test", PUnitName = "Acme Castings", AgencyName = "Agency One", AgencyEmailId = "agency@x.test",
        }]);

        await SweepAsync(new DateTime(2027, 3, 20, 10, 0, 0));

        Assert.True(ran);
        Assert.Equal(2, _host.Email.Sent.Count);
        var agency = Assert.Single(_host.Email.Sent, m => m.To == "agency@x.test");
        Assert.Equal($"Silver partial rejection: review by March 30, 2027 - {Zed}", agency.Subject);
        Assert.Contains("the non-conformities of NC 2 were not answered by their closure date.", agency.HtmlBody);
        Assert.Contains("rejected automatically on March 31, 2027", agency.HtmlBody);
        var unit = Assert.Single(_host.Email.Sent, m => m.To == "unit@x.test");
        Assert.StartsWith("Silver certification partially rejected", unit.Subject);
        Assert.Contains("Agency One will review the case by March 30, 2027", unit.HtmlBody);
    }

    /// <summary>2026-12-17 (migration 0197): a partial rejection keeps its last NC round, so NC 1 to 6 (older rows) may be reviewed.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public void A_partial_rejection_is_reviewed_from_nc_1(int nc, bool reviewed) => Assert.Equal(reviewed, ReviewRules.IsRejectedRound(nc));

    private async Task SweepAsync(DateTime now)
    {
        using var scope = _app.Services.CreateScope();
        await PartialRejection.RunAsync(scope.ServiceProvider, now, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None);
    }

    [Fact]
    public async Task Rejection_is_not_offered_during_the_quality_check()
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Bronze + "/reject", new { confirmed = true })).StatusCode);
        AssertNothingChanged();
    }

    // ------------------------------------------------------------------ site review

    [Fact]
    public async Task Site_agency_edits_site_remarks_meetings_and_ofi_comments()
    {
        var client = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/remarks", new { kind = "meeting", id = 71, remarks = "Opening ok" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/remarks", new { kind = "summary", id = 0, remarks = "Summary" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/remarks", new { kind = "nc-comments", id = 81, remarks = "NC1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/remarks", new { kind = "photo", id = 91, remarks = "Photo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Silver + "/remarks", new { kind = "meeting", id = 72, remarks = "x" })).StatusCode);

        var calls = CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS").ToList();
        Assert.Equal(["Meetings", "MsmeCertifications", "AssessorComments", "SaPhotos"], calls.Select(c => FakeSql.Arg(c, "TableName")));
        Assert.Null(FakeSql.Arg(calls[1], "Id"));
        Assert.Empty(CallsTo("SP_MONITORING_UPDATE_AGENCY_REMARKS"));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/ofi-comments", new { sectionId = 41, comments = "Improve" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Silver + "/ofi-comments", new { sectionId = 42, comments = "Improve" })).StatusCode);
        var ofi = Assert.Single(CallsTo("SP_ASSESSMENT_RA_UPDATE_COMMENTS"));
        Assert.Equal("MsmeSections", FakeSql.Arg(ofi, "TableName"));
        Assert.Equal("41", FakeSql.Arg(ofi, "Id"));
    }

    [Fact]
    public async Task Ofi_comments_are_not_edited_on_the_desktop_review()
    {
        var client = await As("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Bronze + "/ofi-comments", new { sectionId = 41, comments = "x" })).StatusCode);
        AssertNothingChanged();
    }

    [Fact]
    public async Task Site_final_submit_certifies_silver()
    {
        var client = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Silver + "/final-submit", new { checklist = new[] { "quality" } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks })).StatusCode);
        var call = Assert.Single(CallsTo("SP_V4_RA_FINAL_SUBMIT"));
        Assert.Equal("Silver", FakeSql.Arg(call, "CertificationType"));
        Assert.Empty(CallsTo("SP_V4_DA_FINAL_SUBMIT"));
        Assert.Contains(("certificate", Zed, "Silver"), _docs.Calls);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("Silver.pdf", mail.Attachments![0].FileName);
        Assert.Contains("Your certificate details are as below", mail.HtmlBody);
    }

    [Fact]
    public async Task Site_rejection_send_back_follows_the_old_page()
    {
        _records["Silver"] = Record("Silver", 17, 6, "AGENCYSV", auto: true);
        var agency = await As("AGENCYSV");
        var master = await As("MADMIN");
        // The SA page offered the agency send back at 17 whatever the cause; the master admin sends back only automatic rejections.
        Assert.Equal(HttpStatusCode.OK, (await agency.PostAsJsonAsync(Silver + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync(Silver + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.All(CallsTo(CaseHistory.RecordSql), l => Assert.Contains("to the site assessor", FakeSql.Arg(l, "Descrip")));
        _records["Silver"] = Record("Silver", 17, 6, "AGENCYSV", auto: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync(Silver + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync(Silver + "/final-submit", new { checklist = AgencyTicks })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agency.PostAsJsonAsync(Silver + "/reject", new { confirmed = true })).StatusCode);
    }

    // ------------------------------------------------------------------ DA review page permissions

    [Fact]
    public async Task Desktop_review_page_lists_the_agency_actions()
    {
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets([new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 5, NcCount = 0 }]);
        var agency = await As("AGENCY1");
        var review = (await agency.GetFromJsonAsync<JsonElement>("/api/staff/assessment/da/ZEDMSME000001/Bronze")).GetProperty("permissions").GetProperty("review");
        Assert.True(review.GetProperty("editRemarks").GetBoolean());
        Assert.True(review.GetProperty("finalSubmit").GetBoolean());
        Assert.True(review.GetProperty("sendBack").GetBoolean());
        Assert.False(review.GetProperty("reject").GetBoolean());

        var master = await As("MADMIN");
        var none = (await master.GetFromJsonAsync<JsonElement>("/api/staff/assessment/da/ZEDMSME000001/Bronze")).GetProperty("permissions").GetProperty("review");
        Assert.False(none.GetProperty("any").GetBoolean());
    }
}
