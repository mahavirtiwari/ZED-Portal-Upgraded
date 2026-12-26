using System.Net.Http.Headers;
using System.Text.Json;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers.Consultancy;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-04 (security review of the ZED Consultant app's API): the app token on every write, the SubmitPhotos sections and
/// photo owners, the milestone stage on uploads, training and attendance, allocation only at status 8 (9: re-allocation), the
/// lead's own screens, a co-consultant's own parameters and its work ending with its Final Submit, the role from the allotment.
/// </summary>
public sealed class ConsultancySecurityReviewTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDCC0001";
    private const string Co = "ZEDCC1019";
    private readonly ConsultancyAppHost _t = new();
    private readonly Dictionary<string, object?> _flags = new()
    {
        ["SaStatus"] = 1, ["OpenMeetingSubmitted"] = true, ["AllParametersSyncedByLead"] = true, ["AllParametersSyncedByCo"] = true,
        ["FinalSubmissionDone"] = false, ["ClosingMeetingSubmitted"] = false, ["LeadAssessor"] = true,
    };
    private bool _coFinalSubmitted;
    private bool _punchedIn;

    public ConsultancySecurityReviewTests()
    {
        _t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        _t.Sql.Allot(Zed, "Silver", "Co", Co);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(_flags)]);
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "ATTENDANCE SUBMITTED SUCCESSFULLY" }]);
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => [8];
        _t.Fake.Queries[ConsultancySAController.ParameterOwnerSql] = _ => [Co];
        // 2026-12-17: a training's uploads are on the server (each id sent is answered).
        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = args => FakeSql.Arg(args, "Ids")!.Split(',');
        _t.Fake.Queries[ConsultancySAController.ParameterRequirementsSql] = _ => [210L, 11L];
        _t.Fake.Queries[ConsultancySAController.MeetingRecordedSql] = args =>
            [_coFinalSubmitted && FakeSql.Arg(args, "AssessorId") == Co && FakeSql.Arg(args, "MeetingType") == "Final Submit" ? 1 : 0];
        _t.Fake.Queries[ConsultancySAController.PunchInsSql] = _ => _punchedIn ? [new { MileStoneNo = (int?)1, TakenAt = "t", CreatedDate = (DateTime?)DateTime.Now }] : [];
    }

    public void Dispose() => _t.Dispose();

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    private static void AssertOk(JsonElement e) => Assert.True(e.GetProperty("status").GetString() == "1", e.GetRawText());

    private static object Photo(string photoId) => new
    {
        photoId, name = "p", photo = AssessorTestHost.JpegBase64, timeStamp = "t", latitude = "1", longitude = "2", comment = "c", isPdf = false,
    };

    private static object Parameter(string saId, string code = "1", int requirementId = 210, long? planRequirementId = null) => new
    {
        saId, zedId = Zed, certificationType = "Silver",
        allottedParameterObj = new
        {
            Id = "7", parameterId = "1", parameterCode = code,
            requirements = new[] { new { id = requirementId, planRequirementId, code = "R1", conformance = "True", comments = "r", gapsIdentified = new[] { "Gap" }, isProposedActivityCompleted = "No" } },
        },
    };

    private static object Training(string saId) => new
    {
        saId, zedId = Zed, certificationType = "Silver",
        trainingInfo = new { trainingTopic = "t", trainingPhoto = new[] { new { photoId = "tp1", isPdf = false } }, attendanceSheet = new[] { new { photoId = "as1", isPdf = true } } },
    };

    private static MultipartFormDataContent PhotoForm(string userName, string section, string photoId = "ph1")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(userName), "userName" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
            { new StringContent(section), "sectionName" }, { new StringContent(photoId), "photoId" }, { new StringContent("false"), "isPdf" },
            { new StringContent("Gate"), "name" }, { new StringContent("ts"), "timeStamp" }, { new StringContent("11"), "latitude" }, { new StringContent("22"), "longitude" },
        };
        var file = new ByteArrayContent(AssessorTestHost.Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "FormFile", "shot.jpg");
        return form;
    }

    private static MultipartFormDataContent AttendanceForm(string saId, string type = "LOGIN") => new()
    {
        { new StringContent(saId), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
        { new StringContent(type), "attendanceType" }, { new StringContent("on site"), "comments" },
        { new StringContent("""{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}"""), "selfieMetadata" },
        { new ByteArrayContent(AssessorTestHost.Jpeg), "files", "selfie.jpg" },
    };

    // ---------------------------------------------------------------- 1. The app token on every write

    public static TheoryData<string> Writes =>
    [
        "SubmitAllocation", "SubmitSelfie", "SubmitSiteTour", "SubmitParameter", "SubmitOfiComments", "SubmitStartAssessment", "SubmitEndAssessment",
        "CheckParameterSyncStatus", "SubmitBasicInformation", "SubmitBasicInfoPhotos", "SubmitEvidences", "SubmitZedTrainingInfo",
        "SubmitHouseholdingTrainingInfo", "SubmitBaselineDiagnostic", "SubmitHandholdingActionPlan", "SubmitTechnologyIntervention", "SubmitProgressReview",
    ];

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task A_write_without_the_consultants_token_is_refused(string action)
    {
        _t.AutoToken = false;
        var e = await _t.Json("/SA/" + action, new
        {
            saId = Lead, userName = Lead, zedId = Zed, certificationType = "Silver", userType = 1,
            selfie = Photo("s1"), siteTourPhotos = new[] { Photo("t1") }, addedEvidences = new[] { Photo("e1") }, photos = new[] { Photo("b1") },
            allottedParameterObj = new { parameterId = "1", parameterCode = "1", requirements = new[] { new { id = 210 } } },
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
            trainingInfo = new { trainingTopic = "x" }, basicInformation = new { }, parameterCode = "1", ofiComments = "x",
        });
        AssertFail(e, AppTokens.ExpiredMessage);
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name.StartsWith("SP_", StringComparison.Ordinal));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task A_write_with_another_consultants_token_is_refused()
    {
        _t.AutoToken = false;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/SA/SubmitBaselineDiagnostic")
        {
            Content = new StringContent(JsonSerializer.Serialize(Parameter(Lead)), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(AppTokens.Header, await _t.TokenAsync(Co));
        var e = JsonDocument.Parse(await (await _t.Client.SendAsync(request)).Content.ReadAsStringAsync()).RootElement;
        AssertFail(e, AppTokens.ExpiredMessage);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task Multipart_writes_without_the_token_are_refused()
    {
        _t.AutoToken = false;
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview")), AppTokens.ExpiredMessage);
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead)), AppTokens.ExpiredMessage);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));
    }

    // ---------------------------------------------------------------- 2. SubmitPhotos

    [Theory]
    [InlineData("OwnerVideo")]
    [InlineData("OwnerPhoto")]
    [InlineData("SiteTour")]
    [InlineData("sitetour")]
    public async Task SubmitPhotos_refuses_the_site_tour_and_the_owner_video_byte(string section)
    {
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, section)), ConsultancySAController.PhotoSectionOwnCall);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Theory]
    [InlineData("Evidences")]
    [InlineData("BasicInfo")]
    [InlineData("TU Evidence")]
    public async Task SubmitPhotos_refuses_a_section_the_app_does_not_send(string section)
    {
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, section)), ConsultancySAController.UnknownPhotoSection);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task SubmitEvidences_refuses_the_owner_video_byte_section()
    {
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { saId = Lead, zedId = Zed, certificationType = "Silver", sectionName = "OwnerVideo", addedEvidences = new[] { Photo("e1") } }),
            ConsultancySAController.PhotoSectionOwnCall);
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task SubmitPhotos_stores_a_co_consultants_progress_photo_under_the_apps_spelling()
    {
        AssertOk(await _t.Form("/SA/SubmitPhotos", PhotoForm(Co, "progressreview")));
        Assert.Equal("ProgressReview", ConsultancyAppHost.Arg(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoType"));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "ProgressReview", "ph1.jpg")));
        // Training on ZED is the lead's.
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Co, "Training on ZED", "tz1")), ConsultancySAController.LeadOnly + Zed);
        // 2026-12-17: so is the Training on Handholding Implementation Plan.
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Co, "Training on Handholding Implementation Plan", "th1")), ConsultancySAController.LeadOnly + Zed);
    }

    [Fact]
    public async Task A_photo_of_another_consultant_is_never_overwritten()
    {
        Directory.CreateDirectory(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "ProgressReview"));
        File.WriteAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "ProgressReview", "ph1.jpg"), [1, 2, 3]);
        _t.Fake.Queries[ConsultancySAController.PhotoOwnerSql] = _ => [new { AssessorId = Lead, PhotoType = "ProgressReview" }];
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Co, "ProgressReview")), ConsultancySAController.PhotoOfAnotherRecord);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "ProgressReview", "ph1.jpg")));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task The_consultants_own_photo_sent_again_replaces_the_file_and_is_recorded_once()
    {
        _t.Fake.Queries[ConsultancySAController.PhotoOwnerSql] = _ => [new { AssessorId = Lead.ToLowerInvariant() + " ", PhotoType = "BaselineDiagnosticStudy" }];
        var e = await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "BaselineDiagnosticStudy"));
        AssertOk(e);
        Assert.Equal("ph1.jpg", e.GetProperty("fileName").GetString());
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BaselineDiagnosticStudy", "ph1.jpg")));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Equal("ph1", ConsultancyAppHost.Arg(_t.CallsTo(ConsultancySAController.PhotoOwnerSql).Last().Args, "PhotoId"));

        // The same photo id of the consultant in another section is its own file there: recorded.
        AssertOk(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview")));
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    // ---------------------------------------------------------------- 3. Allocation at status 8 (9: re-allocation) only

    [Theory]
    [InlineData(13)]
    [InlineData(100)]
    [InlineData(0)]
    public async Task Allocation_outside_status_8_is_refused(int status)
    {
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => status == 0 ? [] : [status];
        AssertFail(await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
        }), ConsultancySAController.AllocationClosed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
    }

    // ---------------------------------------------------------------- 4. Roles

    [Fact]
    public async Task A_co_consultant_cannot_hold_the_opening_meeting_or_send_basic_information_or_zed_training()
    {
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", inputComment = "x" }),
            ConsultancySAController.LeadOnly + Zed);
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { saId = Co, zedId = Zed, certificationType = "Silver", basicInformation = new { } }),
            ConsultancySAController.LeadOnly + Zed);
        AssertFail(await _t.Json("/SA/SubmitZedTrainingInfo", Training(Co)), ConsultancySAController.LeadOnly + Zed);
        // 2026-12-17 (the user): the Training on Handholding Implementation Plan is the lead's only too.
        AssertFail(await _t.Json("/SA/SubmitHouseholdingTrainingInfo", Training(Co)), ConsultancySAController.LeadOnly + Zed);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_CONSULTANCY_TRAINING_INFO"));
        AssertOk(await _t.Json("/SA/SubmitHouseholdingTrainingInfo", Training(Lead)));
    }

    [Fact]
    public async Task A_co_consultant_saves_only_its_own_parameters()
    {
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Co)));
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        Assert.Equal("1", ConsultancyAppHost.Arg(_t.CallsTo(ConsultancySAController.ParameterOwnerSql).Last().Args, "Code"));

        // Another consultant's parameter.
        _t.Fake.Queries[ConsultancySAController.ParameterOwnerSql] = _ => [Lead];
        AssertFail(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Co)), ConsultancySAController.NotYourParameter);
        AssertFail(await _t.Json("/SA/SubmitOfiComments", new { saId = Co, zedId = Zed, certificationType = "Silver", parameterId = "1", parameterCode = "1", ofiComments = "x" }),
            ConsultancySAController.NotYourParameter);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_OFI_COMMENTS"));

        // Its own parameter code with a requirement (or plan requirement) of another parameter.
        _t.Fake.Queries[ConsultancySAController.ParameterOwnerSql] = _ => [Co];
        AssertFail(await _t.Json("/SA/SubmitHandholdingActionPlan", Parameter(Co, requirementId: 999)), ConsultancySAController.NotYourParameter);
        AssertFail(await _t.Json("/SA/SubmitProgressReview", Parameter(Co, requirementId: 210, planRequirementId: 998)), ConsultancySAController.NotYourParameter);
        AssertOk(await _t.Json("/SA/SubmitProgressReview", Parameter(Co, requirementId: 210, planRequirementId: 11)));
        Assert.Equal(2, _t.CallsTo("SP_APP_SA_SAVE_PARAMETER").Count());
    }

    [Fact]
    public async Task The_lead_saves_any_parameter_as_before()
    {
        _t.Fake.Queries[ConsultancySAController.ParameterOwnerSql] = _ => [Co];
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, requirementId: 999)));
        Assert.Empty(_t.CallsTo(ConsultancySAController.ParameterOwnerSql));
    }

    [Fact]
    public async Task A_co_consultants_work_ends_with_its_own_final_submit()
    {
        _coFinalSubmitted = true;
        var done = ConsultancySAController.FinalSubmitDone + Zed;
        AssertFail(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Co)), done);
        AssertFail(await _t.Json("/SA/SubmitSelfie", new { saId = Co, zedId = Zed, certificationType = "Silver", selfie = Photo("s1") }), done);
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Co, "ProgressReview")), done);
        AssertFail(await _t.Json("/SA/SubmitOfiComments", new { saId = Co, zedId = Zed, certificationType = "Silver", parameterCode = "1", ofiComments = "x" }), done);
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Co)), done);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
        // The lead goes on.
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead)));
    }

    [Fact]
    public async Task SubmitEvidences_takes_the_role_from_the_allotment_not_the_user_type_sent()
    {
        // The co-consultant claiming to be the lead is still held to its own Final Submit.
        _coFinalSubmitted = true;
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { saId = Co, userType = 1, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1") } }),
            ConsultancySAController.FinalSubmitDone + Zed);
        // The lead sending userType 2 is not taken for a co-consultant.
        AssertOk(await _t.Json("/SA/SubmitEvidences", new { saId = Lead, userType = 2, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1") } }));
        Assert.Equal(Lead, ConsultancyAppHost.Arg(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "AssessorId"));
    }

    // ---------------------------------------------------------------- 5. The milestone stage

    [Fact]
    public async Task Uploads_and_training_are_refused_once_the_closing_meeting_is_submitted()
    {
        _flags["ClosingMeetingSubmitted"] = true;
        var closed = ConsultancySAController.Closed + Zed;
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "Training on ZED")), closed);
        AssertFail(await _t.Json("/SA/SubmitZedTrainingInfo", Training(Lead)), closed);
        AssertFail(await _t.Json("/SA/SubmitHouseholdingTrainingInfo", Training(Lead)), closed);
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_CONSULTANCY_TRAINING_INFO"));
    }

    [Fact]
    public async Task Uploads_wait_for_the_opening_meeting()
    {
        _flags["OpenMeetingSubmitted"] = false;
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "BaselineDiagnosticStudy")), ConsultancySAController.OpenNotSubmitted + Zed);
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task After_the_closing_meeting_only_the_punch_out_of_a_day_punched_in_is_taken()
    {
        // Before: a punch-in before the opening meeting is fine.
        _flags["OpenMeetingSubmitted"] = false;
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead)));

        _flags["OpenMeetingSubmitted"] = true;
        _flags["ClosingMeetingSubmitted"] = true;
        var closed = ConsultancySAController.Closed + Zed;
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, "LOGIN")), closed);
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, "LOGOUT")), closed);   // not punched in today
        Assert.Single(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));

        _punchedIn = true;
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, "LOGOUT")));
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, "LOGIN")), closed);
        var args = _t.CallsTo(ConsultancySAController.PunchInsSql).Last().Args;
        Assert.Equal(Lead, ConsultancyAppHost.Arg(args, "ConsultantId"));
        Assert.Equal("Silver", ConsultancyAppHost.Arg(args, "Certification"));
        Assert.Equal(2, _t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE").Count());
    }

    [Fact]
    public async Task A_co_consultant_after_its_final_submit_may_only_punch_out_of_a_day_punched_in()
    {
        _coFinalSubmitted = true;
        _punchedIn = true;
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Co, "LOGOUT")));
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Co, "LOGIN")), ConsultancySAController.FinalSubmitDone + Zed);
    }

    // ---------------------------------------------------------------- The new queries on a real database

    [Fact]
    public async Task The_new_queries_read_their_rows_on_a_real_database()
    {
        // ZED_TEST_SQL = a migrated ZED_CONSULTANT database (e.g. the local ZEDV4CHK_ZED_CONSULTANT); skipped without it. A unit of
        // its own is written and removed again.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        const string unit = "ZEDSECREVIEW01";
        const string cleanup =
            "DELETE FROM dbo.MsmeCertifications WHERE ZedId = @ZedId; DELETE FROM dbo.MsmeSections WHERE ZedId = @ZedId; " +
            "DELETE FROM dbo.MsmeRequirements WHERE ZedId = @ZedId; DELETE FROM dbo.SaPhotos WHERE ZedId = @ZedId; " +
            "DELETE FROM dbo.ConsultantDailyAttendance WHERE ZedId = @ZedId;";
        await db.ExecuteSqlAsync(cleanup, new { ZedId = unit });
        try
        {
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, NcCount, SiteAssessorId) VALUES (@ZedId, 'Silver', 2, 'ZEDCC0001');" +
                "INSERT INTO dbo.MsmeSections (ZedId, SectionCode, SectionType, NcCount, AssessorId) VALUES (@ZedId, '1', 'Silver', 1, 'ZEDCC0001'), (@ZedId, '1', 'Silver', 2, 'ZEDCC1019');" +
                "INSERT INTO dbo.MsmeRequirements (ZedId, SectionCode, SectionType, NcCount) VALUES (@ZedId, '1', 'Silver', 1), (@ZedId, '2', 'Silver', 2);" +
                "INSERT INTO dbo.SaPhotos (ZedId, Certification, PhotoId, PhotoType, AssessorId, NcCount) VALUES (@ZedId, 'Silver', 'ph1', 'ProgressReview', 'ZEDCC1019', 2);" +
                "INSERT INTO dbo.ConsultantDailyAttendance (ZedId, Certification, ConsultantId, AttendanceType, CreatedDate, MileStoneNo, Timestamp) VALUES (@ZedId, 'Silver', 'ZEDCC0001', 'LOGIN', GETDATE(), 2, 'Dec 24, 2026 6:10 PM'), " +
                "(@ZedId, 'Silver', 'ZEDCC1019', 'LOGIN', DATEADD(day, -1, GETDATE()), 2, NULL);",
                new { ZedId = unit });

            var section = new { ZedId = unit, Level = "Silver", Code = "1" };
            Assert.Equal(["ZEDCC1019"], await db.QuerySqlAsync<string?>(ConsultancySAController.ParameterOwnerSql, section));   // the current milestone's only
            var ids = await db.QuerySqlAsync<long>(ConsultancySAController.ParameterRequirementsSql, section);
            Assert.Single(ids);
            Assert.True(ids[0] > 0);

            var photo = Assert.Single(await db.QuerySqlAsync<ConsultancySAController.PhotoOwnerRow>(ConsultancySAController.PhotoOwnerSql,
                new { ZedId = unit, Certification = "Silver", PhotoId = "ph1" }));
            Assert.Equal(("ZEDCC1019", "ProgressReview"), (photo.AssessorId, photo.PhotoType));

            // 2026-12-26: the punches in with their milestone and time; the caller takes the day's.
            var punch = Assert.Single(await db.QuerySqlAsync<ConsultancySAController.PunchInRow>(ConsultancySAController.PunchInsSql,
                new { ZedId = unit, Certification = "Silver", ConsultantId = "ZEDCC0001" }));
            Assert.Equal((2, "Dec 24, 2026 6:10 PM"), (punch.MileStoneNo, punch.TakenAt));

            // The rows of the case's current milestone (and milestone 1's as the plan's) are its own; any other is not.
            var first = (await db.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND NcCount = 1", new { ZedId = unit })).Single();
            object Of(string plans, params long[] sent) => new { ZedId = unit, Level = "Silver", Code = "1", Ids = JsonSerializer.Serialize(sent), Plans = plans };
            await db.ExecuteSqlAsync("UPDATE dbo.MsmeRequirements SET SectionCode = '1' WHERE ZedId = @ZedId", new { ZedId = unit });
            var now = (await db.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND NcCount = 2", new { ZedId = unit })).Single();
            Assert.Empty(await db.QuerySqlAsync<long>(ConsultancySAController.OtherRequirementsSql, Of($"[{first}]", now)));
            Assert.Equal([first], await db.QuerySqlAsync<long>(ConsultancySAController.OtherRequirementsSql, Of("[]", first, now)));
            Assert.Equal([now], await db.QuerySqlAsync<long>(ConsultancySAController.OtherRequirementsSql, Of($"[{now}]", now)));
        }
        finally
        {
            await db.ExecuteSqlAsync(cleanup, new { ZedId = unit });
        }
    }

    // ---------------------------------------------------------------- 6. Upload rate limits

    [Fact]
    public async Task The_owner_video_byte_takes_at_most_5_uploads_a_minute()
    {
        // Refused before anything is stored (the milestone is not 3), but each counts.
        for (var i = 0; i < 5; i++)
            Assert.NotEqual(global::Zed.Main.MobileApi.LoginThrottle.TooManyRequests,
                (await _t.Form("/SA/SubmitOwnerVideo", new MultipartFormDataContent { { new StringContent(Lead), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" } }))
                .GetProperty("errorMessage").GetString());
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", new MultipartFormDataContent { { new StringContent(Lead), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" } }),
            global::Zed.Main.MobileApi.LoginThrottle.TooManyRequests);
        // Per consultant: the co-consultant's own limit is untouched.
        Assert.NotEqual(global::Zed.Main.MobileApi.LoginThrottle.TooManyRequests,
            (await _t.Form("/SA/SubmitOwnerVideo", new MultipartFormDataContent { { new StringContent(Co), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" } }))
            .GetProperty("errorMessage").GetString());
    }
}
