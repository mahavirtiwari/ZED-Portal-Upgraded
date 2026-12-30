using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Main.Api.Tests;
using Zed.Core.Assessment;
using Zed.Portal.Features.Remote;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Surveillance.Api.Tests;

/// <summary>The surveillance remote page: meeting link, recording links, uploaded meeting photos and selfie.</summary>
public sealed class SurveillanceRemoteTests : IDisposable
{
    private static readonly string[] AssessorTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/remote/" + Zed + "/Silver";
    private const string Link = "https://meet.example/abc-defg-hij";

    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private int _status = 9;
    private string _mode = "Onsite Assessment";
    private int _recordings = 1;
    private readonly List<string> _photoNames = [];

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00];
    private static string DataUrl(byte[] b, string type = "jpeg") => $"data:image/{type};base64," + Convert.ToBase64String(b);

    public SurveillanceRemoteTests()
    {
        _app = _host.WithTestSignIn();
        _host.Sql.Queries[RemoteAssessmentController.RecordSql[..60]] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver"
            ? [new { Id = 5L, ZedId = Zed, Certification = "Silver", CertificationStatus = _status, NcCount = 0, SiteAssessorId = "ASR1", CoAssessorId = "ASR2", ModeOfAssessment = _mode }]
            : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, MeetingType FROM Meetings"] = args => FakeSql.Arg(args, "Id") switch
        {
            "71" => [new { Id = 71L, MeetingType = "Open Meeting" }],
            "72" => [new { Id = 72L, MeetingType = "Close Meeting" }],
            _ => [],
        };
        _host.Sql.Queries[RemoteAssessmentController.RecordingLinksSql[..50]] = _ => Enumerable.Range(1, _recordings).Select(i => (object)new { Id = (long)i });
        _host.Sql.Queries[RemoteAssessmentController.SurveillancePhotosSql[..50]] = args =>
            _photoNames.Where(n => n.StartsWith(FakeSql.Arg(args, "Name")!.TrimEnd('%'), StringComparison.Ordinal)).Select(n => (object)new { Id = 1L });
        _host.Sql.Queries[RemoteAssessmentController.SurveillanceTourPhotoSql[..60]] = args =>
            FakeSql.Arg(args, "Id") == "85" && FakeSql.Arg(args, "ZedId") == Zed ? [new { Id = 85L, PhotoId = "20261021101010123", Name = "Shop floor" }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "Id") == "51" ? [new { Id = 51L, NcCount = 0 }] : [];

        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 23).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[0] = [new { ZedId = Zed, Certification = "Silver", EnterpriseName = "Acme", CertificationStatus = _status, MeetingLink = Link, PhotosPath = (string?)null,
                             SiteAssessorId = "ASR1", SiteAssessorName = "R Verma", CoAssessorId = "ASR2" }];
            sets[1] = [new { Id = 31L, ProductName = "Valve", ProductPhoto = "p1.jpg", ProductDescriptionPhoto = "d1.pdf", ProductDescOpenedTime = new DateTime(2026, 1, 2, 10, 0, 0) }];
            sets[9] = [new { SurLatitude = "26.5", SurLongitude = "80.3" }];   // the site-tour photo of the surveillance
            sets[22] = [new { ZedLatitude = "26.0", ZedLongitude = "80.0", ZedSaLatitude = "26.1", ZedSaLongitude = "80.2", NcCount = 0 }];
            return FakeSql.Sets(sets);
        };
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ =>
        {
            var sets = Enumerable.Range(0, 16).Select(_ => (IEnumerable<object>)[]).ToArray();
            sets[1] = [new { Id = 71L, MeetingType = "Open Meeting", Comments = "Hello" }];
            sets[3] = [new { Id = 72L, MeetingType = "Close Meeting", Comments = (string?)null }];
            sets[5] = [new { Id = 61L, name = "Opening Meeting Photo_1", AssessorId = "ASR1",
                             src = "https://loginzed.msme.gov.in/surveillancemobileapi/SaPhotos/ZEDMSME000001/Silver/Opening Meeting Photo_1.jpg" }];
            sets[6] = [new { Id = 85L, name = "Shop floor", AssessorId = (string?)null,
                             src = "https://loginzed.msme.gov.in/surveillancemobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/20261021101010123.jpg" }];
            sets[12] = [new { Id = 63L, AssessorId = "ASR1", src = (string?)null,
                              PhotoPath = "https://loginzed.msme.gov.in/surveillancemobileapi/SaPhotos/ZEDMSME000001/Silver/Selfie on Site_2.jpg" }];
            sets[15] = [new { Id = 1, RecordingLink = "https://rec.example/1" }, new { Id = 2, RecordingLink = "javascript:alert(1)" }];
            return FakeSql.Sets(sets);
        };
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private Task<HttpClient> Assessor(string user = "ASR1") => StaffTestSignIn.BrowserAsync(_app, user, 3, "SiteVerification");
    private IEnumerable<object?> CallsTo(string proc) => _host.Sql.Calls.Where(c => c.Name == proc).Select(c => c.Args);

    private static DataTable? Tvp(object? args, string name)
    {
        var tvp = args?.GetType().GetProperty(name)?.GetValue(args);
        return tvp?.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(f => f.GetValue(tvp)).OfType<DataTable>().FirstOrDefault();
    }

    // ----- page -----

    [Fact]
    public async Task Opens_for_onsite_units_with_the_meeting_link_and_safe_recording_links()
    {
        var json = await (await Assessor()).GetFromJsonAsync<JsonElement>(Base);
        Assert.True(json.GetProperty("usesMeetingLink").GetBoolean());
        Assert.Equal(Link, json.GetProperty("meetingLink").GetString());
        var links = json.GetProperty("recordingLinks");
        Assert.Equal("https://rec.example/1", Assert.Single(links.EnumerateArray()).GetProperty("url").GetString());
        Assert.True(json.GetProperty("permissions").GetProperty("canAssess").GetBoolean());

        // Photos of the surveillance app are served through the page's file endpoint.
        var photo = json.GetProperty("openMeeting").GetProperty("photos")[0];
        Assert.Equal(Base + "/files/surveillancemobileapi/SaPhotos/" + Zed + "/Silver/Opening%20Meeting%20Photo_1.jpg", photo.GetProperty("url").GetString());
        Assert.False(photo.TryGetProperty("deletable", out _));   // 2026-12-14: no photo is deleted on the web
        Assert.EndsWith("Selfie%20on%20Site_2.jpg", json.GetProperty("selfies")[0].GetProperty("url").GetString());
        Assert.NotNull(json.GetProperty("siteTourPhotos")[0].GetProperty("url").GetString());

        // 2026-12-25 (assessor audit): the unit's own product files open here too (their address answered "not found").
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Assessment.AssessmentRecords.CertificationSql] = _ =>
            [new { ZedId = Zed, Certification = "Silver", CertificationStatus = _status, NcCount = 0, SiteAssessorId = "ASR1" }];
        var client = await Assessor();
        var url = json.GetProperty("products")[0].GetProperty("PhotoUrl").GetString()!;
        var folder = Path.Combine(_host.StorageRoot, "mobileapi", "Photos", Zed, "Silver", "BasicInfo");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "p1.jpg"), [0xFF, 0xD8, 0xFF, 0xE0]);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task The_instructions_get_the_levels_surveillance_fee_and_settings()
    {
        // No fee row for the unit's type and level: nothing to show (the page says "as shown on the payment page").
        var none = await (await Assessor()).GetFromJsonAsync<JsonElement>(Base);
        Assert.False(none.TryGetProperty("surveillanceFee", out _));
        Assert.Equal(36, none.GetProperty("validityMonths").GetInt32());
        Assert.Equal(2, none.GetProperty("surveillanceCount").GetInt32());

        _host.Sql.Queries[RemoteAssessmentController.SurveillanceFeeSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "MainZedId") == AssessmentInput.BaseZedId(Zed) && FakeSql.Arg(args, "Level") == "Silver"
                ? [new { AssessmentFee = 10000m }] : [];
        var json = await (await Assessor()).GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(10000m, json.GetProperty("surveillanceFee").GetDecimal());
        Assert.Equal("Silver", json.GetProperty("levelName").GetString());
        // 2026-12-03 (migration 0125): the fee of the unit's own surveillance round first, else the every-round fee.
        Assert.Contains("F.SurveillanceNo = R.Round", RemoteAssessmentController.SurveillanceFeeSql);
        Assert.Contains("ORDER BY CASE WHEN F.SurveillanceNo IS NULL THEN 1 ELSE 0 END", RemoteAssessmentController.SurveillanceFeeSql);
    }

    [Fact]
    public async Task Overview_shows_the_surveillance_assessor_both_locations_and_opened_descriptions()
    {
        var json = await (await Assessor()).GetFromJsonAsync<JsonElement>(Base);
        var msme = json.GetProperty("msme");
        Assert.Equal("ASR1", msme.GetProperty("SiteAssessorId").GetString());
        Assert.Equal("R Verma", msme.GetProperty("SiteAssessorName").GetString());
        Assert.False(msme.TryGetProperty("CoAssessorId", out _));
        var location = json.GetProperty("location");
        Assert.Equal("26.5", location.GetProperty("SurLatitude").GetString());
        Assert.Equal("80.3", location.GetProperty("SurLongitude").GetString());
        Assert.Equal("26.1", location.GetProperty("ZedSaLatitude").GetString());
        Assert.Equal("80.2", location.GetProperty("ZedSaLongitude").GetString());
        Assert.False(location.TryGetProperty("ZedLatitude", out _));
        Assert.False(string.IsNullOrEmpty(json.GetProperty("products")[0].GetProperty("ProductDescOpenedTime").GetString()));
    }

    [Fact]
    public async Task Units_in_other_modes_or_of_other_assessors_are_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await (await Assessor("ASR3")).GetAsync(Base)).StatusCode);
        _mode = "Desktop";
        Assert.Equal(HttpStatusCode.NotFound, (await (await Assessor()).GetAsync(Base)).StatusCode);
    }

    [Fact]
    public async Task Photos_are_served_from_the_surveillance_app_folder()
    {
        var path = Path.Combine(_host.StorageRoot, "surveillancemobileapi", "SaPhotos", Zed, "Silver");
        Directory.CreateDirectory(path);
        await File.WriteAllBytesAsync(Path.Combine(path, "Opening Meeting Photo_1.jpg"), Jpeg);
        var client = await Assessor("ASR2");
        var r = await client.GetAsync(Base + "/files/surveillancemobileapi/SaPhotos/" + Zed + "/Silver/Opening%20Meeting%20Photo_1.jpg");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/surveillancemobileapi/SaPhotos/ZEDMSME000002/Silver/x.jpg")).StatusCode);
    }

    [Fact]
    public async Task There_is_no_video_room()
    {
        var r = await (await Assessor()).PostAsJsonAsync(Base + "/join", new { });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_UPDATE_JOIN_ROOM_STATUS"));
    }

    /// <summary>2026-12-29 (rule 33): a surveillance's unit sends nothing from its app (the assessor uploads the photos): there is nothing to start.</summary>
    [Fact]
    public async Task There_is_no_start_step_on_a_surveillance()
    {
        var lead = await Assessor();
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsync(Base + "/start", null)).StatusCode);
        Assert.False((await lead.GetFromJsonAsync<JsonElement>(Base)).TryGetProperty("start", out _));
        Assert.Empty(CallsTo(global::Zed.Portal.Features.Remote.RemoteAssessmentController.StartSql));
    }

    // ----- recording links -----

    [Fact]
    public async Task Lead_adds_a_recording_link_to_the_closing_meeting()
    {
        var r = await (await Assessor()).PostAsJsonAsync(Base + "/meetings/72/recording-links", new { link = "https://rec.example/2" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Assert.Single(CallsTo("SP_ASSESSMENT_RA_UPDATE_COMMENTS"));
        Assert.Equal("MeetingRecordingLink", FakeSql.Arg(args, "TableName"));
        Assert.Equal("72", FakeSql.Arg(args, "Id"));
        Assert.Equal("https://rec.example/2", FakeSql.Arg(args, "Comments"));
        Assert.Equal("Silver", FakeSql.Arg(args, "Certification"));
    }

    [Fact]
    public async Task An_onsite_visit_is_final_submitted_without_a_recording_link()
    {
        // 2026-11-14 (Onsite surveillance, migration 0075): after the app's closing meeting (13) the lead reviews on the web,
        // where an onsite visit has no recording links; the procedure's recording-link refusal is replaced by its last checks.
        _status = 13;
        _recordings = 0;
        _host.Sql.Queries["SELECT AssessmentVisit FROM dbo.MsmeCertifications"] = _ => [new { AssessmentVisit = "Onsite" }];
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 0, ErrorMessage = RemoteAssessmentController.RecordingLinkMissing }], [new { RaisedForNc = 0 }]);
        var tail = new List<object> { "Minimum two participants needed in closing meeting." };
        _host.Sql.Queries[RemoteAssessmentController.OnsiteVisitConfirmSql[..30]] = _ => tail;
        var lead = await Assessor();

        var view = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.True(view.GetProperty("onsiteReview").GetBoolean());
        Assert.False(view.TryGetProperty("usesMeetingLink", out var uses) && uses.ValueKind == JsonValueKind.True);
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Minimum two participants needed in closing meeting.", check.GetProperty("message").GetString());

        tail.Clear();
        check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean());
        // 2026-12-24 (the user): the surveillance agency is mailed that the visit waits for its check.
        _host.Sql.Procs["SP_ASSESSMENT_RA_FINAL_SUBMIT"] = _ => { _status = 15; return FakeSql.Sets(); };
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Acme", AgencyName = "Agency One", AgencyEmailId = "agency@x.test" }]);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Visit complete" })).StatusCode);
        Assert.Single(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("agency@x.test", mail.To);
        Assert.StartsWith("Silver surveillance onsite assessment submitted, waiting for your check - ", mail.Subject);
    }

    /// <summary>
    /// 2026-12-30 (rule 58): an onsite surveillance reviewed on the web after the app: a Yes whose document was only photographed in
    /// the ZED SA app is lowered and put back; without the photograph it is refused.
    /// </summary>
    [Fact]
    public async Task An_onsite_visits_photographed_yes_is_lowered_and_put_back()
    {
        _status = 13;
        _host.Sql.Queries["SELECT AssessmentVisit FROM dbo.MsmeCertifications"] = _ => [new { AssessmentVisit = "Onsite" }];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = _ =>
            [new { RequirementRowId = 51L, Id = 701L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display it", SaAnswer = "Yes" }];
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 51L, Id = 81L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = false }];
        _host.Sql.Queries[SiteAppAnswers.CheckpointsSql] = _ => [new { Id = 701L, Answer = "Yes" }];
        var captured = new List<object> { new { Id = 81L } };
        _host.Sql.Queries[SiteEvidenceChecks.CapturedSql] = _ => captured;
        var lead = await Assessor();
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints/701", new { answer = "No", actions = new[] { "Display it" } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints/701", new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints", new { answers = new[] { new { id = 701, answer = "Yes" } } })).StatusCode);
        captured.Clear();
        Assert.Equal("Checkpoint 1: Yes needs every mandatory evidence; \"Policy\" is not uploaded.",
            await (await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints/701", new { answer = "Yes" })).ProblemTitle());
    }

    [Fact]
    public async Task The_lead_punches_in_and_out_on_a_meeting_link_surveillance_and_the_final_submit_needs_both()
    {
        // 2026-12-01 (the user: "yes, same as main", 0dd48920): no app visit on the meeting link, so the lead punches on the page.
        var lead = await Assessor();
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGIN" })).StatusCode);
        var insert = _host.Sql.Calls.Last(c => c.Name == RemoteAssessmentController.InsertPunchSql);
        Assert.Equal("ASR1", FakeSql.Arg(insert.Args, "UserId"));
        Assert.Equal("LOGIN", FakeSql.Arg(insert.Args, "Type"));
        // the co-assessor: lead only
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Assessor("ASR2")).PostAsJsonAsync(Base + "/attendance", new { type = "LOGIN" })).StatusCode);

        _status = 13;
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        const string missing = "Please punch out on the Attendance tab before the final submit.";
        var punches = new List<object> { missing };
        _host.Sql.Queries[RemoteAssessmentController.AttendanceCompleteSql] = _ => punches;
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal(missing, check.GetProperty("message").GetString());
        Assert.Equal(missing, await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        punches.Clear();
        check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task An_onsite_visit_keeps_the_app_attendance()
    {
        _status = 13;
        _host.Sql.Queries["SELECT AssessmentVisit FROM dbo.MsmeCertifications"] = _ => [new { AssessmentVisit = "Onsite" }];
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        _host.Sql.Queries[RemoteAssessmentController.AttendanceCompleteSql] = _ => ["Please punch in on the Attendance tab."];
        var lead = await Assessor();
        Assert.Equal("Attendance of this assessment is recorded in the assessor app.",
            await (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGIN" })).ProblemTitle());
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == RemoteAssessmentController.AttendanceCompleteSql);
    }

    [Fact]
    public async Task A_meeting_link_surveillance_still_needs_its_recording_link()
    {
        _status = 13;
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 0, ErrorMessage = RemoteAssessmentController.RecordingLinkMissing }], [new { RaisedForNc = 0 }]);
        var check = await (await (await Assessor()).PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal(RemoteAssessmentController.RecordingLinkMissing, check.GetProperty("message").GetString());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == RemoteAssessmentController.OnsiteVisitConfirmSql);
    }

    [Fact]
    public async Task Recording_links_are_checked()
    {
        var lead = await Assessor();
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/72/recording-links", new { link = "javascript:alert(1)" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/meetings/71/recording-links", new { link = "https://rec.example/2" })).StatusCode);
        // the co-assessor: lead only
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Assessor("ASR2")).PostAsJsonAsync(Base + "/meetings/72/recording-links", new { link = "https://rec.example/2" })).StatusCode);
        _recordings = 6;
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/72/recording-links", new { link = "https://rec.example/7" })).StatusCode);
        _recordings = 1;
        _status = 14;
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/meetings/72/recording-links", new { link = "https://rec.example/2" })).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_UPDATE_COMMENTS"));
    }

    // ----- uploaded photos -----

    [Theory]
    [InlineData("OpenMeeting", 71, "Opening Meeting Photo_", "Open Meeting")]
    [InlineData("CloseMeeting", 72, "Closing Meeting Photo_", "Close Meeting")]
    [InlineData("Selfie", null, "Selfie on Site_", "Open Meeting")]
    public async Task Uploads_are_stored_with_the_legacy_names_through_the_SA_photo_procedure(string target, int? targetId, string prefix, string photoType)
    {
        var r = await (await Assessor()).PostAsJsonAsync(Base + "/photos", new { target, targetId, image = DataUrl(Jpeg) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var args = Assert.Single(CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Equal(Zed, FakeSql.Arg(args, "ZedId"));
        Assert.Equal("ASR1", FakeSql.Arg(args, "AssessorId"));
        Assert.Equal("Silver", FakeSql.Arg(args, "CertificationType"));
        Assert.Equal(photoType, FakeSql.Arg(args, "PhotoType"));
        var row = Assert.Single(Tvp(args, "PhotoList")!.Rows.Cast<DataRow>());
        var name = (string)row["Name"];
        Assert.StartsWith(prefix, name);
        Assert.Equal(name, prefix + (string)row["PhotoId"]);

        var file = Path.Combine(_host.StorageRoot, "surveillancemobileapi", "SaPhotos", Zed, "Silver", name + ".jpg");
        Assert.Equal(Jpeg, await File.ReadAllBytesAsync(file));
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_UPDATE_PHOTOS"));
    }

    [Fact]
    public async Task Uploads_are_checked()
    {
        var lead = await Assessor();
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "OpenMeeting", targetId = 71, image = DataUrl(Png, "png") })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "OpenMeeting", targetId = 71, image = "data:image/jpeg;base64,PHNjcmlwdD4=" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "OpenMeeting", targetId = 72, image = DataUrl(Jpeg) })).StatusCode);
        // Frame captures of the old video page do not exist here.
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "SiteTour", image = DataUrl(Jpeg) })).StatusCode);
        // the co-assessor: lead only
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Assessor("ASR2")).PostAsJsonAsync(Base + "/photos", new { target = "Selfie", image = DataUrl(Jpeg) })).StatusCode);
        _photoNames.Add("Selfie on Site_20261021");
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "Selfie", image = DataUrl(Jpeg) })).StatusCode);
        Assert.Empty(CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "surveillancemobileapi")));
    }

    [Fact]
    public async Task Site_tour_photo_as_evidence_uses_the_address_the_surveillance_procedure_expects()
    {
        var r = await (await Assessor()).PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 51, fromPhotoId = 85 });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Assert.Single(CallsTo("SP_ASSESSMENT_RA_UPDATE_PHOTOS"));
        Assert.Equal("MsmeRequirements", FakeSql.Arg(args, "TableName"));
        Assert.Equal("51", FakeSql.Arg(args, "Id"));
        Assert.Equal("mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/20261021101010123.jpg", FakeSql.Arg(args, "Url"));
        Assert.Equal("Shop floor", FakeSql.Arg(args, "Name"));

        Assert.Equal(HttpStatusCode.NotFound, (await (await Assessor()).PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 51, fromPhotoId = 99 })).StatusCode);
    }

    /// <summary>2026-12-14 (the user): no photo is deleted on the web.</summary>
    [Fact]
    public async Task No_photo_is_removed_on_the_web()
    {
        var r = await (await Assessor()).DeleteAsync(Base + "/photos/61");
        Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, r.StatusCode.ToString());
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_DELETE_PHOTOS"));
    }
}
