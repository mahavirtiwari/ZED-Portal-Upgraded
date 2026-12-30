using Zed.Core.Assessment;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;
using Zed.Main.MobileApi.Controllers.Consultancy;

namespace Zed.Main.MobileApi.Tests;

public sealed class ConsultancyAppWriteTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDCC0001";
    private const string Co = "ZEDCC1019";
    private const string Expert = "ZEDCC0500";
    private const string Dfo = "ZEDCC0756";
    private const string Other = "ZEDCC0099";
    private readonly ConsultancyAppHost _t = new();
    private readonly Dictionary<string, object?> _flags = new()
    {
        ["SaStatus"] = 1, ["OpenMeetingSubmitted"] = true, ["AllParametersSyncedByLead"] = true, ["AllParametersSyncedByCo"] = false,
        ["FinalSubmissionDone"] = false, ["ClosingMeetingSubmitted"] = false, ["LeadAssessor"] = true,
    };

    public ConsultancyAppWriteTests()
    {
        _t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        _t.Sql.Allot(Zed, "Silver", "Co", Co);
        _t.Sql.Allot(Zed, "Silver", "Expert", Expert);
        _t.Sql.Allot(Zed, "Silver", "Dfo", Dfo);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(_flags)]);
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY" }]);
        // 2026-12-04 (security review): allocation is taken at status 8 (9: re-allocation); parameter 1 is the co-consultant's,
        // with requirements 210 and 11.
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => [8];
        _t.Fake.Queries[ConsultancySAController.ParameterOwnerSql] = _ => [Co];
        // 2026-12-17: a training's uploads are on the server (each id sent is answered).
        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = args => FakeSql.Arg(args, "Ids")!.Split(',');
        _t.Fake.Queries[ConsultancySAController.ParameterRequirementsSql] = _ => [210L, 11L];
    }

    public void Dispose() => _t.Dispose();

    private static object Photo(string photoId, string? name = "p", string? data = null, bool isPdf = false) =>
        new
        {
            photoId, name, photo = data ?? (isPdf ? AssessorTestHost.PdfBase64 : AssessorTestHost.JpegBase64), timeStamp = "t", latitude = "1", longitude = "2",
            comment = "c-" + photoId, isPdf,
        };

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    private static void AssertOk(JsonElement e) => Assert.True(e.GetProperty("status").GetString() == "1", e.GetRawText());

    private void AssertNotAllotted(JsonElement e, params string[] procs) => AssertRefused(e, ConsultancySAController.NotAllocated + Zed, procs);

    /// <summary>2026-12-17: a co-consultant asking for the lead's work is told it is the lead's, not "not yet allocated".</summary>
    private void AssertLeadOnly(JsonElement e, params string[] procs) => AssertRefused(e, ConsultancySAController.LeadOnly + Zed, procs);

    private void AssertRefused(JsonElement e, string message, string[] procs)
    {
        AssertFail(e, message);
        foreach (var proc in procs) Assert.Empty(_t.CallsTo(proc));
        Assert.Empty(_t.AllFiles());
    }

    private static object Parameter(string saId, object requirement) => new
    {
        saId, zedId = Zed, certificationType = "Silver",
        allottedParameterObj = new { Id = "7", parameterId = "1", parameterCode = "1", requirements = new[] { requirement } },
    };

    private static object Requirement() => new
    {
        id = 210, code = "R1", conformance = "True", comments = "remark", estimatedTimeInDays = "30", technologyInterventionRationale = "Use IoT",
        isProposedActivityCompleted = "Yes",
        gapsIdentified = new[] { "Gap A", "Gap B" }, plannedActivities = new[] { "Train" }, suggestedTechnologyIntervention = new[] { "Sensors" },
        addedEvidences = new[] { new { photoId = "a1", name = "added" } },
        capturedEvidences = new[] { new { photoId = "c1", name = "captured" } },
    };

    private static MultipartFormDataContent PhotoForm(string userName, string section, string photoId = "ph1", bool isPdf = false, string fileName = "shot.aspx",
        byte[]? bytes = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(userName), "userName" },
            { new StringContent(Zed), "zedId" },
            { new StringContent("Silver"), "certificationType" },
            { new StringContent(section), "sectionName" },
            { new StringContent(photoId), "photoId" },
            { new StringContent(isPdf ? "true" : "false"), "isPdf" },
            { new StringContent("Gate"), "name" },
            { new StringContent("ts"), "timeStamp" },
            { new StringContent("11"), "latitude" },
            { new StringContent("22"), "longitude" },
        };
        var file = new ByteArrayContent(bytes ?? (isPdf ? AssessorTestHost.Pdf : AssessorTestHost.Jpeg));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "FormFile", fileName);
        return form;
    }

    private static MultipartFormDataContent AttendanceForm(string saId, string? metadata = """{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}""", bool withFile = true)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" },
            { new StringContent(Zed), "zedId" },
            { new StringContent("Silver"), "certificationType" },
            { new StringContent("LOGIN"), "attendanceType" },
            { new StringContent("on site"), "comments" },
        };
        if (metadata is not null) form.Add(new StringContent(metadata), "selfieMetadata");
        if (withFile) form.Add(new ByteArrayContent(AssessorTestHost.Jpeg), "files", "selfie.aspx");
        return form;
    }

    // ---------------------------------------------------------------- Allotment on every call

    public static TheoryData<string> JsonActions =>
    [
        "SubmitAllocation", "SubmitSelfie", "SubmitSiteTour", "SubmitParameter", "SubmitOfiComments", "SubmitStartAssessment",
        "SubmitEndAssessment", "CheckParameterSyncStatus", "SubmitBasicInformation", "SubmitBasicInfoPhotos", "SubmitEvidences",
        "SubmitZedTrainingInfo", "SubmitHouseholdingTrainingInfo", "SubmitBaselineDiagnostic", "SubmitHandholdingActionPlan",
        "SubmitTechnologyIntervention", "SubmitProgressReview",
    ];

    [Theory]
    [MemberData(nameof(JsonActions))]
    public async Task Every_action_refuses_a_user_not_allotted_to_the_unit(string action)
    {
        var e = await _t.Json("/SA/" + action, new
        {
            saId = Other, userName = Other, zedId = Zed, certificationType = "Silver", userType = 1,
            selfie = Photo("s1"), siteTourPhotos = new[] { Photo("t1") }, assessmentPhotos = new[] { Photo("m1", "Opening Meeting Photo") },
            addedEvidences = new[] { Photo("e1") }, photos = new[] { Photo("b1") },
            allottedParameterObj = new { parameterId = "1", parameterCode = "1", requirements = new[] { Requirement() } },
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
            trainingInfo = new { trainingTopic = "x" }, basicInformation = new { },
        });
        AssertNotAllotted(e, "SP_SA_APP_CHECK_STATUS", "SP_APP_SA_SAVE_PHOTOS", "SP_APP_SA_SAVE_PARAMETER", "SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR",
            "SP_SA_APP_INSERT_OPEN_MEETING", "SP_APP_SA_SAVE_OFI_COMMENTS", "SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO", "SP_APP_SA_CONSULTANCY_TRAINING_INFO");
    }

    [Fact]
    public async Task Multipart_actions_refuse_a_user_not_allotted_to_the_unit()
    {
        AssertNotAllotted(await _t.Form("/SA/SubmitPhotos", PhotoForm(Other, "BaselineDiagnosticStudy")), "SP_APP_SA_SAVE_PHOTOS");
        AssertNotAllotted(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Other)), "SP_APP_SA_INSERT_DAILY_ATTENDANCE");
    }

    [Fact]
    public async Task An_id_that_only_contains_an_allotted_id_is_refused()
    {
        // ZEDCC101 is a prefix of the allotted co-consultant ZEDCC1019 (the old CoAssessorId LIKE, #93).
        var e = await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter("ZEDCC101", Requirement()));
        AssertNotAllotted(e, "SP_APP_SA_SAVE_PARAMETER");
    }

    [Fact]
    public async Task Another_certification_of_the_unit_is_not_an_allotment()
    {
        var e = await _t.Json("/SA/SubmitOfiComments", new { saId = Lead, zedId = Zed, certificationType = "Gold", parameterCode = "1", ofiComments = "x" });
        AssertNotAllotted(e, "SP_APP_SA_SAVE_OFI_COMMENTS");
    }

    [Fact]
    public async Task A_technical_expert_cannot_sign_in_to_the_app_so_nothing_in_their_name_is_accepted()
    {
        // Login lets only the lead and co-consultants in: no device is ever bound to an expert (M14).
        AssertNotAllotted(await _t.Json("/SA/SubmitProgressReview", Parameter(Expert, Requirement())), "SP_APP_SA_SAVE_PARAMETER");
        AssertNotAllotted(await _t.Json("/SA/SubmitEvidences", new
        {
            saId = Expert, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1") },
        }), "SP_APP_SA_SAVE_PHOTOS");
        AssertNotAllotted(await _t.Form("/SA/SubmitPhotos", PhotoForm(Expert, "BaselineDiagnosticStudy")), "SP_APP_SA_SAVE_PHOTOS");
        AssertNotAllotted(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Expert)), "SP_APP_SA_INSERT_DAILY_ATTENDANCE");
        AssertNotAllotted(await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Expert, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
        }), "SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR");
        AssertNotAllotted(await _t.Json("/SA/SubmitEndAssessment", new { saId = Expert, zedId = Zed, certificationType = "Silver", userType = 1 }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    /// <summary>
    /// 2026-12-14 (the user: a milestone allotted to start tomorrow could be started today): no punch-in and no opening meeting
    /// before the milestone's scheduled date; the punch-out and the DFO (TU verifier) are not held.
    /// </summary>
    [Fact]
    public async Task Punch_in_and_opening_meeting_wait_for_the_scheduled_date()
    {
        const string early = "This visit is scheduled for 15 Dec 2026. You can start it on that day.";
        _t.Fake.Queries[ScheduledStart.AheadSql] = _ => [new { ScheduledFor = (DateTime?)new DateTime(2026, 12, 15) }];

        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead)), early);
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));
        var args = _t.LastArgs(ScheduledStart.AheadSql);
        Assert.Equal([Zed, "Silver"], new[] { "ZedId", "Certification" }.Select(n => FakeSql.Arg(args, n)));

        _flags["OpenMeetingSubmitted"] = false;
        _t.Fake.Queries[ConsultancySAController.MeetingTeamSql] = _ => [new { Lead = 1, UserName = "Ravi Kumar" }];
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Photo("om1", "Opening Meeting Photo") },
            startParticipants = new[] { new { name = "Unit Head", designation = "Manager" } },
        }), early);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));

        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Dfo)));

        // On the day (no row: the date is not ahead) the punch-in goes through.
        _t.Fake.Queries[ScheduledStart.AheadSql] = _ => [];
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead)));
    }

    [Fact]
    public async Task The_DFO_may_send_attendance_but_not_consultant_work_or_files()
    {
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Dfo)));
        // 2026-12-04 (security review): SubmitPhotos takes only the consultant app's sections, from the team.
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Dfo, "TU Evidence")), ConsultancySAController.UnknownPhotoSection);
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Dfo, "BaselineDiagnosticStudy")), ConsultancySAController.NotAllocated + Zed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        var e = await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Dfo, Requirement()));
        AssertFail(e, ConsultancySAController.NotAllocated + Zed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task An_unknown_device_is_refused_in_enforce_mode()
    {
        using var t = new ConsultancyAppHost();
        t.Settings["Mobile:DeviceBinding"] = "Enforce";
        t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        t.Devices.Known[(MobileApps.SiteAssessor, Lead)] = ["known-phone"];
        var e = await t.Json("/SA/SubmitOfiComments", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", ofiComments = "x", deviceInfo = new { deviceId = "other-phone" },
        });
        AssertFail(e, "This device is not registered for your account. Please login again.");
        Assert.Empty(t.CallsTo("SP_APP_SA_SAVE_OFI_COMMENTS"));
    }

    // ---------------------------------------------------------------- Changed actions

    [Fact]
    public async Task Selfie_records_only_the_database_row()
    {
        var e = await _t.Json("/SA/SubmitSelfie", new { saId = Co, zedId = Zed, certificationType = "Silver", selfie = Photo("s1", "Selfie") });
        AssertOk(e);
        Assert.Empty(_t.AllFiles());
        var args = _t.LastArgs("SP_APP_SA_SAVE_PHOTOS");
        Assert.Equal("Selfie", ConsultancyAppHost.Arg(args, "PhotoType"));
        Assert.Equal(Co, ConsultancyAppHost.Arg(args, "AssessorId"));
        Assert.Equal("s1", AssessorTestHost.Tvp(args, "PhotoList")!.Rows[0]["PhotoId"]);
    }

    [Fact]
    public async Task Stage_checks_use_the_consultancy_texts()
    {
        _flags["ClosingMeetingSubmitted"] = true;
        AssertFail(await _t.Json("/SA/SubmitSelfie", new { saId = Lead, zedId = Zed, certificationType = "Silver", selfie = Photo("s1") }),
            "Closing Meeting Submitted for the ZEDID: " + Zed);
        _flags["ClosingMeetingSubmitted"] = false;
        _flags["OpenMeetingSubmitted"] = false;
        AssertFail(await _t.Json("/SA/SubmitTechnologyIntervention", Parameter(Lead, Requirement())), "Open Meeting not Submitted for the ZEDID: " + Zed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task SubmitParameter_is_a_no_op_success()
    {
        AssertOk(await _t.Json("/SA/SubmitParameter", Parameter(Lead, Requirement())));
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        Assert.Single(_t.CallsTo("SP_SA_APP_CHECK_STATUS"));
    }

    [Fact]
    public async Task Evidences_go_to_the_section_folder_named_in_the_request()
    {
        AssertOk(await _t.Json("/SA/SubmitEvidences", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", sectionName = "Baseline Diagnostic Selfie", addedEvidences = new[] { Photo("e1") },
        }));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Baseline Diagnostic Selfie", "e1.jpg")));
        Assert.Equal("Evidences", ConsultancyAppHost.Arg(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoType"));

        AssertOk(await _t.Json("/SA/SubmitEvidences", new { saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e2") } }));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "e2.jpg")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../../Views")]
    [InlineData("a\\b")]
    [InlineData("x:y")]
    public async Task A_section_name_that_is_not_a_plain_name_is_refused(string section)
    {
        var e = await _t.Json("/SA/SubmitEvidences", new { saId = Lead, zedId = Zed, certificationType = "Silver", sectionName = section, addedEvidences = new[] { Photo("e1") } });
        AssertFail(e, "Invalid Data.");
        Assert.Empty(_t.AllFiles());
        Assert.Equal("Invalid Data.", (await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, section))).GetProperty("errorMessage").GetString());
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task Co_consultant_evidences_after_final_submit_are_refused()
    {
        // 2026-12-04 (security review): the co-consultant's own Final Submit row, whatever userType it sends.
        _t.Fake.Queries[ConsultancySAController.MeetingRecordedSql] = args =>
            [FakeSql.Arg(args, "AssessorId") == Co && FakeSql.Arg(args, "MeetingType") == "Final Submit" ? 1 : 0];
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { saId = Co, userType = 2, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1") } }),
            "MSME SA Final Submit done for the ZEDID: " + Zed);
        AssertFail(await _t.Json("/SA/SubmitEvidences", new { saId = Co, userType = 1, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1") } }),
            "MSME SA Final Submit done for the ZEDID: " + Zed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task Basic_information_passes_the_handholding_figures()
    {
        var p = new { unit = "kWh", totalConsumptionPercentage = "10" };
        var e = await _t.Json("/SA/SubmitBasicInformation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            basicInformation = new
            {
                occupationalSafety = new { numOfAccidents = "1", numOfNearMisses = "2", manHoursLast = "3", lostTimeInjuryFrequencyRate = "4" },
                measurementOfTimelyDelivery = new { numOfDeliveries = "5", numOfDeliveriesOnTimeInFull = "6" },
                plannedMaintenanceCalibration = new { meanTimeToRepair = "7", meanTimeBetweenFailure = "8" },
                energyManagement = new { electrical = p, solar = p, wind = p, fossilFuel = p, gas = p, others = new { unit = "L", totalConsumptionPercentage = "9" }, totalCost = "100", measuresTaken = "LED" },
                environmentManagement = new { cox = "c", nox = "n", sox = "s", noiseLevel = "60", measuresTaken = "env" },
                humanResourceManagement = new { employeesEngagedInActivities = "50", noOfSuggestions = "3", measuresTaken = "hr" },
                measurementAnalysis = new { defects = "1", costOfPoorQuality = "2" },
                naturalResourcesManagement = new { water = "w", noOfTreePlanted = "12", measuresTaken = "nrm" },
                financialPerformance = new { turnover = "1000", grossProfit = "100" },
            },
        });
        AssertOk(e);
        var args = _t.LastArgs("SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO");
        Assert.Equal("1", ConsultancyAppHost.Arg(args, "NumOfAccidents"));
        Assert.Equal("6", ConsultancyAppHost.Arg(args, "NumOfDeliveriesOnTimeInFull"));
        Assert.Equal("L", ConsultancyAppHost.Arg(args, "Others_unit"));
        Assert.Equal("9", ConsultancyAppHost.Arg(args, "Others_TotalConsumptionPercentage"));
        Assert.Equal("LED", ConsultancyAppHost.Arg(args, "EnergyMgmtMeasuresTaken"));
        Assert.Equal("env", ConsultancyAppHost.Arg(args, "EnviMgmtMeasuresTaken"));
        Assert.Equal("hr", ConsultancyAppHost.Arg(args, "HrmMeasuresTaken"));
        Assert.Equal("nrm", ConsultancyAppHost.Arg(args, "NrmMeasuresTaken"));
        Assert.Equal("12", ConsultancyAppHost.Arg(args, "NoOfTreePlanted"));
        Assert.Equal("100", ConsultancyAppHost.Arg(args, "GrossProfit"));
        Assert.Matches("^[0-9]{14}$", ConsultancyAppHost.Arg(args, "RefId")!);
    }

    [Fact]
    public async Task Basic_information_with_a_missing_group_fails_as_before_and_without_a_sender_is_refused()
    {
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { saId = Lead, zedId = Zed, certificationType = "Silver", basicInformation = new { } }),
            ConsultancySAController.ErrorText);
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { saId = Lead, zedId = Zed, certificationType = "Silver" }), "No data found.");
        // No sender: no token can be the sender's (2026-12-04, every write needs the app token).
        AssertFail(await _t.Json("/SA/SubmitBasicInformation", new { zedId = Zed, certificationType = "Silver", basicInformation = new { } }),
            AppTokens.ExpiredMessage);
        Assert.Empty(_t.CallsTo("SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO"));
    }

    // ---------------------------------------------------------------- Milestone parameter screens

    [Fact]
    public async Task Baseline_diagnostic_sends_conformance_gaps_and_captured_photos()
    {
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, Requirement())));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        Assert.Equal("BaselineDiagnostic", ConsultancyAppHost.Arg(args, "PhotoType"));
        Assert.Equal("1", ConsultancyAppHost.Arg(args, "ParameterCode"));
        var req = AssessorTestHost.Tvp(args, "RequirementsList")!;
        Assert.Equal(["210", "R1", "True", "remark"], req.Rows[0].ItemArray.Select(x => x?.ToString()));
        var bullets = AssessorTestHost.Tvp(args, "BulletList")!;
        Assert.Equal([("210", "Gap A"), ("210", "Gap B")], bullets.Rows.Cast<System.Data.DataRow>().Select(r => (r[0].ToString(), r[1].ToString())));
        var photos = AssessorTestHost.Tvp(args, "PhotoList")!;
        Assert.Equal(["c1"], photos.Rows.Cast<System.Data.DataRow>().Select(r => r["PhotoId"].ToString()));
        Assert.Equal("210", photos.Rows[0]["PhotoType"]);
    }

    /// <summary>
    /// 2026-11-16 (approved): the baseline's checkpoint answers are checked and saved as on the milestone page (the plan row,
    /// PrevReqId), a Partial / No adds its ticked actions to the action plan once, and a refused answer saves nothing.
    /// </summary>
    [Fact]
    public async Task Baseline_checkpoints_are_saved_on_the_plan_row_and_their_actions_join_the_action_plan()
    {
        const string master = global::Zed.Core.Assessment.HandholdingCheckpoints.Master;
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql(master)] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy\nDisplay it" }]
            : [];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.EvidenceSql(master)] = _ =>
            [new { RequirementRowId = 11L, Id = 91L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = false, IsVerified = (string?)null }];
        _t.Fake.Queries[ConsultancySAController.CurrentMilestoneSql] = _ => [1];
        _t.Fake.Queries[global::Zed.Core.Assessment.HandholdingCheckpoints.PhotoCountSql] = _ => [new { Total = 0 }];
        _t.Fake.Queries[global::Zed.Core.Assessment.HandholdingCheckpoints.ActionPlanSql] = _ => [new { BulletPoints = "Display it" }];

        object Req(object answer, bool photo) => new
        {
            id = 210, planRequirementId = 11, code = "R1", conformance = "No", gapsIdentified = new[] { "Gap A" },
            capturedEvidences = photo ? new[] { new { photoId = "c1", name = "captured" } } : null,
            checkpointAnswers = new[] { answer },
        };

        // Partial without a ticked action is refused before anything is saved.
        AssertFail(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, Req(new { id = 801, answer = "Partial" }, photo: false))),
            "Requirement R1: Checkpoint 1: please tick the actions needed.");
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));

        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic",
            Parameter(Lead, Req(new { id = 801, answer = "No", actions = new[] { "Write the policy", "Display it" } }, photo: false))));
        // "Display it" is already in the plan: only the new action is added, on the plan row.
        var added = Assert.Single(_t.CallsTo("SP_CONSULTANCY_INSERT_BULLETS"));
        Assert.Equal(("Write the policy", "11", "HandholdingActionPlan"),
            (ConsultancyAppHost.Arg(added.Args, "BulletPoints"), ConsultancyAppHost.Arg(added.Args, "RequirementId"), ConsultancyAppHost.Arg(added.Args, "ReqType")));
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));

        // A Yes with mandatory evidence needs a photo: the one sent with the same submit counts.
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, Req(new { id = 801, answer = "Yes" }, photo: true))));
    }

    /// <summary>2026-12-30 (rule 59): handholding: any Yes needs a photo, also without a listed evidence; its remark stays optional.</summary>
    [Theory]
    [InlineData(1, false, "Requirement R1: Checkpoint 1: Yes needs evidence; please add a photo of it to this requirement first.")]
    [InlineData(1, true, null)]
    [InlineData(0, false, null)]   // the first milestone was paid before the rule
    public async Task A_handholding_yes_needs_a_photo_and_no_remark(int applies, bool photo, string? message)
    {
        const string master = global::Zed.Core.Assessment.HandholdingCheckpoints.Master;
        _t.Fake.Queries[global::Zed.Core.Assessment.YesEvidenceRule.HandholdingAppliesSql] = _ => [applies];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql(master)] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy" }]
            : [];
        _t.Fake.Queries[ConsultancySAController.CurrentMilestoneSql] = _ => [1];
        _t.Fake.Queries[global::Zed.Core.Assessment.HandholdingCheckpoints.PhotoCountSql] = _ => [new { Total = 0 }];
        var e = await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, new
        {
            id = 210, planRequirementId = 11, code = "R1", conformance = "Yes", gapsIdentified = new[] { "Gap A" },
            capturedEvidences = photo ? new[] { new { photoId = "c1", name = "captured" } } : null,
            checkpointAnswers = new[] { new { id = 801, answer = "Yes" } },
        }));
        if (message is null) AssertOk(e); else AssertFail(e, message);
    }

    /// <summary>2026-12-30 (rule 63): handholding evidence by evidence: a mandatory one holds the Yes, an optional one never does.</summary>
    [Theory]
    [InlineData("SubmitBaselineDiagnostic", true, "Yes", null, "Requirement R1: Checkpoint 1: Yes needs a picture of \"Policy\".")]
    [InlineData("SubmitBaselineDiagnostic", true, "Yes", "Notice", "Requirement R1: Checkpoint 1: Yes needs a picture of \"Policy\".")]
    [InlineData("SubmitBaselineDiagnostic", true, "Yes", "Policy", null)]
    [InlineData("SubmitBaselineDiagnostic", false, "Yes", null, null)]
    [InlineData("SubmitBaselineDiagnostic", true, "Partial", null, null)]
    [InlineData("SubmitBaselineDiagnostic", true, "No", null, null)]
    [InlineData("SubmitProgressReview", true, "Yes", null, "Requirement 1.R1: Yes needs at least one evidence photo.")]
    [InlineData("SubmitProgressReview", true, "Yes", "Notice", "Requirement R1: Checkpoint 1: Yes needs a picture of \"Policy\".")]
    [InlineData("SubmitProgressReview", true, "Yes", "Policy", null)]
    [InlineData("SubmitProgressReview", false, "Yes", null, null)]
    public async Task A_handholding_yes_waits_for_the_mandatory_evidence_only(string action, bool mandatory, string answer, string? photo, string? message)
    {
        HandholdingEvidences(applies: 1, action, mandatory);
        var e = await _t.Json("/SA/" + action, EvidenceAnswer(answer, photo));
        if (message is null) AssertOk(e); else AssertFail(e, message);
        Assert.Equal(message is null ? 1 : 0, _t.CallsTo("SP_APP_SA_SAVE_PARAMETER").Count());
    }

    /// <summary>A handholding begun before the rule: one photo for the mandatory evidences, whatever its name.</summary>
    [Fact]
    public async Task A_handholding_begun_before_the_rule_goes_on_as_it_was()
    {
        HandholdingEvidences(applies: 0, "SubmitBaselineDiagnostic", mandatory: true);
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", EvidenceAnswer("Yes", "Any photo")));
        HandholdingEvidences(applies: 0, "SubmitProgressReview", mandatory: false);
        AssertFail(await _t.Json("/SA/SubmitProgressReview", EvidenceAnswer("Yes", null)), "Requirement 1.R1: Yes needs at least one evidence photo.");
    }

    private void HandholdingEvidences(int applies, string action, bool mandatory)
    {
        const string master = global::Zed.Core.Assessment.HandholdingCheckpoints.Master;
        _t.Fake.Queries[global::Zed.Core.Assessment.YesEvidenceRule.HandholdingAppliesSql] = _ => [applies];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql(master)] = _ =>
            [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy" }];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.EvidenceSql(master)] = _ =>
            [new { RequirementRowId = 11L, Id = 91L, OptionCode = "1", EvidenceName = "Policy", Mandatory = mandatory, Uploaded = false, IsVerified = (string?)null },
             new { RequirementRowId = 11L, Id = 92L, OptionCode = "1", EvidenceName = "Notice", Mandatory = false, Uploaded = false, IsVerified = (string?)null }];
        _t.Fake.Queries[ConsultancySAController.CurrentMilestoneSql] = _ => [action == "SubmitProgressReview" ? 2 : 1];
        _t.Fake.Queries[global::Zed.Core.Assessment.HandholdingCheckpoints.PhotoCountSql] = _ => [new { Total = 0 }];
    }

    private static object EvidenceAnswer(string answer, string? photo) => Parameter(Lead, new
    {
        id = 210, planRequirementId = 11, code = "R1", conformance = answer, isProposedActivityCompleted = answer, gapsIdentified = new[] { "Gap A" },
        capturedEvidences = photo is null ? [] : new[] { new { photoId = "c1", name = photo } },
        checkpointAnswers = new[] { new { id = 801, answer, actions = answer == "Yes" ? [] : new[] { "Write the policy" }, remarks = "Seen", photoIds = photo is null ? null : new[] { "c1" } } },
    });

    [Fact]
    public async Task Handholding_action_plan_sends_days_activities_and_both_photo_lists()
    {
        AssertOk(await _t.Json("/SA/SubmitHandholdingActionPlan", Parameter(Co, Requirement())));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        Assert.Equal("HandholdingActionPlan", ConsultancyAppHost.Arg(args, "PhotoType"));
        Assert.Equal("30", AssessorTestHost.Tvp(args, "RequirementsList")!.Rows[0]["Conformance"]);
        Assert.Equal("Train", AssessorTestHost.Tvp(args, "BulletList")!.Rows[0]["Designation"]);
        Assert.Equal(["a1", "c1"], AssessorTestHost.Tvp(args, "PhotoList")!.Rows.Cast<System.Data.DataRow>().Select(r => r["PhotoId"].ToString()));
    }

    [Fact]
    public async Task Action_plan_keeps_what_the_web_added_or_removed_since_the_apps_copy()
    {
        // The app started from Train + Calibrate and added "Log readings"; meanwhile the web removed Calibrate and added
        // a checkpoint action.
        _t.Fake.Queries[global::Zed.Main.MobileApi.Controllers.Consultancy.ConsultancySAController.PlanSql[..60]] = args =>
            ConsultancyAppHost.Arg(args, "RequirementId") == "210"
                ? [new { BulletPoints = "Train" }, new { BulletPoints = "Display the policy in local language" }]
                : [];
        var requirement = new
        {
            id = 210, code = "R1", estimatedTimeInDays = "30",
            plannedActivities = new[] { "Train", "Calibrate", "Log readings" },
            plannedActivitiesBase = new[] { "Train", "Calibrate" },
        };
        AssertOk(await _t.Json("/SA/SubmitHandholdingActionPlan", Parameter(Co, requirement)));
        var bullets = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "BulletList")!;
        Assert.Equal(["Train", "Log readings", "Display the policy in local language"],
            bullets.Rows.Cast<System.Data.DataRow>().Select(r => r["Designation"].ToString()));
    }

    [Theory]
    [InlineData("", "45", "45")]    // only begun on the phone: the web's days stay (2026-12-26)
    [InlineData("30", "45", "30")]
    [InlineData("", null, null)]
    public async Task Action_plan_blank_days_do_not_clear_the_webs(string app, string? web, string? saved)
    {
        _t.Fake.Queries[global::Zed.Main.MobileApi.Controllers.Consultancy.ConsultancySAController.PlanDaysSql] = _ => [web!];
        AssertOk(await _t.Json("/SA/SubmitHandholdingActionPlan",
            Parameter(Co, new { id = 210, code = "R1", estimatedTimeInDays = app, plannedActivities = new[] { "Train" } })));
        var days = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "RequirementsList")!.Rows[0]["Conformance"];
        Assert.Equal(saved, days as string);
    }

    [Theory]
    // app, baseline, current (web) -> merged
    [InlineData("A|B", "A|B", "A|B", "A|B")]          // nothing changed on the web
    [InlineData("A", "A|B", "A|B", "A")]              // the consultant removed B in the app
    [InlineData("A|B", "A|B", "A", "A")]              // the web removed B
    [InlineData("A|B2", "A|B", "A|B|C", "A|B2|C")]    // edited in the app, added on the web
    [InlineData(" a |A", "", "A", "a")]               // blanks, case and duplicates
    public void Action_plan_merge(string app, string baseline, string current, string merged)
    {
        static string[] L(string s) => s.Length == 0 ? [] : s.Split('|');
        Assert.Equal(L(merged), global::Zed.Main.MobileApi.Controllers.Consultancy.ConsultancySAController.MergePlan(L(app), L(baseline), L(current)));
    }

    [Fact]
    public async Task Technology_intervention_sends_the_rationale_as_requirement_code()
    {
        AssertOk(await _t.Json("/SA/SubmitTechnologyIntervention", Parameter(Lead, Requirement())));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        var row = AssessorTestHost.Tvp(args, "RequirementsList")!.Rows[0];
        Assert.Equal("Use IoT", row["RequirementCode"]);
        Assert.Equal("Conformance", row["Conformance"]);
        Assert.Equal("Sensors", AssessorTestHost.Tvp(args, "BulletList")!.Rows[0]["Designation"]);
        Assert.Equal(["a1"], AssessorTestHost.Tvp(args, "PhotoList")!.Rows.Cast<System.Data.DataRow>().Select(r => r["PhotoId"].ToString()));
    }

    [Fact]
    public async Task Progress_review_sends_completion_and_no_bullets()
    {
        AssertOk(await _t.Json("/SA/SubmitProgressReview", Parameter(Lead, Requirement())));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        Assert.Equal("ProgressReview", ConsultancyAppHost.Arg(args, "PhotoType"));
        Assert.Equal("Yes", AssessorTestHost.Tvp(args, "RequirementsList")!.Rows[0]["Conformance"]);
        Assert.Null(AssessorTestHost.Tvp(args, "BulletList"));
        Assert.Equal(["c1"], AssessorTestHost.Tvp(args, "PhotoList")!.Rows.Cast<System.Data.DataRow>().Select(r => r["PhotoId"].ToString()));
    }

    private static object ReviewRequirement(string? proposed, bool photo, object? checkpointAnswers = null) => new
    {
        id = 210, code = "1.2", comments = "remark", isProposedActivityCompleted = proposed,
        capturedEvidences = photo ? new[] { new { photoId = "c1", name = "captured" } } : [],
        checkpointAnswers,
    };

    [Theory]
    [InlineData(null, true, "Requirement 1.2: please answer whether the proposed activity is completed (Yes, Partial or No).")]
    [InlineData("Maybe", true, "Requirement 1.2: please answer whether the proposed activity is completed (Yes, Partial or No).")]
    // 2026-12-15 (the user): only a Yes needs a photo; Partial and No may go without.
    [InlineData("Yes", false, "Requirement 1.2: Yes needs at least one evidence photo.")]
    public async Task A_progress_review_needs_the_proposed_activity_answer_and_a_photo_for_yes(string? proposed, bool photo, string message)
    {
        AssertFail(await _t.Json("/SA/SubmitProgressReview", Parameter(Lead, ReviewRequirement(proposed, photo))), message);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    /// <summary>2026-12-17 (handholding test): the app sends the requirement's own code ("1"); the message names "1.1", as shown.</summary>
    [Theory]
    [InlineData("1", "1", "1.1")]
    [InlineData("3", "1.2", "1.2")]
    [InlineData(null, "2", "2")]
    public void A_requirement_is_named_with_its_parameter(string? parameter, string code, string label)
    {
        Assert.Equal(label, ConsultancySAController.RequirementLabel(parameter, code));
        Assert.StartsWith($"Requirement {label}:", ConsultancySAController.ProgressReviewProblem(
            [new Zed.Main.MobileApi.Models.Consultancy.RequirementDetails { code = code }], parameter));
    }

    [Fact]
    public async Task A_progress_review_answered_No_or_Partial_needs_no_photo_and_ignores_checkpoint_answers_from_an_older_app()
    {
        var older = new[] { new { optionId = 901, answer = "Yes" } };
        AssertOk(await _t.Json("/SA/SubmitProgressReview", Parameter(Lead, ReviewRequirement("partial", photo: false, older))));
        Assert.Equal("Partial", AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PARAMETER"), "RequirementsList")!.Rows[0]["Conformance"]);
        AssertOk(await _t.Json("/SA/SubmitProgressReview", Parameter(Lead, ReviewRequirement("no", photo: false, older))));
        var args = _t.LastArgs("SP_APP_SA_SAVE_PARAMETER");
        Assert.Equal("No", AssessorTestHost.Tvp(args, "RequirementsList")!.Rows[0]["Conformance"]);
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name.Contains("MsmeOptions", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_parameter_screen_without_requirements_fails_as_before()
    {
        AssertFail(await _t.Json("/SA/SubmitBaselineDiagnostic", new { saId = Lead, zedId = Zed, certificationType = "Silver" }), ConsultancySAController.ErrorText);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
    }

    [Fact]
    public async Task A_failing_procedure_returns_the_fixed_text()
    {
        _t.Sql.Failing["SP_APP_SA_SAVE_PARAMETER"] = true;
        var e = await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, Requirement()));
        AssertFail(e, ConsultancySAController.ErrorText);
        Assert.DoesNotContain("internal detail", e.GetRawText());
    }

    // ---------------------------------------------------------------- Training, sync status, meetings

    [Fact]
    public async Task A_training_whose_photos_or_attendance_sheets_did_not_reach_the_server_is_refused()
    {
        object Training(object? photos, object? sheets) => new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            trainingInfo = new { trainingTopic = "t", trainingDate = "01/02/2024", trainingTime = "10:00", remarks = "r", trainingPhoto = photos, attendanceSheet = sheets },
        };
        var one = new[] { new { photoId = "tp1", isPdf = false } };
        var sheet = new[] { new { photoId = "as1", isPdf = true } };
        AssertFail(await _t.Json("/SA/SubmitZedTrainingInfo", Training(one, null)), ConsultancySAController.TrainingPhotosMissing);
        AssertFail(await _t.Json("/SA/SubmitZedTrainingInfo", Training(null, sheet)), ConsultancySAController.TrainingPhotosMissing);
        // The attendance sheet's upload was refused (2026-12-17 test): only the photo is recorded.
        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = _ => ["tp1"];
        AssertFail(await _t.Json("/SA/SubmitHouseholdingTrainingInfo", Training(one, sheet)), ConsultancySAController.TrainingUploadsMissing);
        Assert.Empty(_t.CallsTo("SP_APP_SA_CONSULTANCY_TRAINING_INFO"));
        var args = _t.LastArgs(ConsultancySAController.TrainingUploadsSql);
        Assert.Equal([Zed, "Silver", Lead, "Training on Handholding Implementation Plan", "tp1,as1"],
            new[] { "ZedId", "Certification", "AssessorId", "Section", "Ids" }.Select(n => FakeSql.Arg(args, n)));

        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = _ => ["tp1", "AS1"];
        AssertOk(await _t.Json("/SA/SubmitZedTrainingInfo", Training(one, sheet)));
        Assert.Equal("Training on ZED", FakeSql.Arg(_t.LastArgs(ConsultancySAController.TrainingUploadsSql), "Section"));

        // The ids the app makes (36 characters each), a photo and three sheets: none is cut on the way to the database (2026-12-26).
        var real = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid().ToString()).ToList();
        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = args => FakeSql.Arg(args, "Ids")!.Split(',');
        AssertOk(await _t.Json("/SA/SubmitZedTrainingInfo", Training(real.Take(1).Select(id => new { photoId = id }), real.Skip(1).Select(id => new { photoId = id }))));
        Assert.Equal(string.Join(',', real), FakeSql.Arg(_t.LastArgs(ConsultancySAController.TrainingUploadsSql), "Ids"));
    }

    [Theory]
    [InlineData("SubmitZedTrainingInfo", "ZedTraining", Lead)]
    [InlineData("SubmitHouseholdingTrainingInfo", "HouseholdingTraining", Lead)]
    public async Task Training_info_is_recorded_with_its_type(string action, string type, string by)
    {
        var e = await _t.Json("/SA/" + action, new
        {
            saId = by, zedId = Zed, certificationType = "Silver",
            trainingInfo = new
            {
                trainingTopic = "ZED basics", trainingDate = "01/02/2024", trainingTime = "10:00", remarks = "r",
                trainingPhoto = new[] { new { photoId = "tp1", isPdf = false } }, attendanceSheet = new[] { new { photoId = "as1", isPdf = true } },
            },
        });
        AssertOk(e);
        var args = _t.LastArgs("SP_APP_SA_CONSULTANCY_TRAINING_INFO");
        Assert.Equal(type, ConsultancyAppHost.Arg(args, "TrainingType"));
        Assert.Equal(by, ConsultancyAppHost.Arg(args, "AssessorId"));
        Assert.Equal("ZED basics", ConsultancyAppHost.Arg(args, "TrainingTopic"));
        var photos = AssessorTestHost.Tvp(args, "TrainingPhotos")!;
        Assert.Equal([("tp1", "Training Photo", "jpg"), ("as1", "Attendance Sheet", "pdf")],
            photos.Rows.Cast<System.Data.DataRow>().Select(r => (r["PhotoId"].ToString(), r["Name"].ToString(), r["PhotoType"].ToString())));
        // 2026-12-04 (security review): the milestone must be open (the old actions had no stage check).
        Assert.NotEmpty(_t.CallsTo("SP_SA_APP_CHECK_STATUS"));

        AssertFail(await _t.Json("/SA/" + action, new { saId = by, zedId = Zed, certificationType = "Silver" }), "No data found.");
    }

    [Fact]
    public async Task Sync_status_answers_for_the_role_sent()
    {
        var lead = await _t.Json("/SA/CheckParameterSyncStatus", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1 });
        AssertOk(lead);
        Assert.True(lead.GetProperty("AllParametersSynced").GetBoolean());
        var co = await _t.Json("/SA/CheckParameterSyncStatus", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2 });
        Assert.False(co.GetProperty("AllParametersSynced").GetBoolean());
    }

    [Fact]
    public async Task Closing_meeting_is_the_leads_and_final_submit_the_co_consultants()
    {
        _flags["AllParametersSyncedByCo"] = true;
        AssertLeadOnly(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 1 }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
        AssertNotAllotted(await _t.Json("/SA/SubmitEndAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 2 }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2 }), SAController.FinalSubmitNoComment);   // rule 54
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2, endComment = "done" }));
        Assert.Equal("Final Submit", ConsultancyAppHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));

        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1 }),
            "Final submissions not synced yet by Assessors for the ZEDID: " + Zed);
        _flags["FinalSubmissionDone"] = true;
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1 }), SAController.CloseMeetingNoComment);
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1, endComment = "closed", assessmentPhotos = new[] { Photo("cm1", "Closing Meeting Photo") },
        }));
        Assert.Equal("Close Meeting", ConsultancyAppHost.Arg(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "PhotoType"));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Closing Meeting Photo_cm1.jpg")));
    }

    [Fact]
    public async Task Open_meeting_held_by_someone_else_gets_the_old_text()
    {
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }),
            "MSME SA Open Meeting Submitted for the ZEDID: " + Zed);
    }

    /// <summary>
    /// 2026-12-04 (the product owner: the same rule as ZED SA): no opening meeting without its photo, its remarks and a
    /// participant from the unit; the lead and co-consultants are always participants (added in front when left out).
    /// </summary>
    [Fact]
    public async Task Open_meeting_needs_photo_remarks_and_a_unit_participant_and_keeps_the_team()
    {
        _flags["OpenMeetingSubmitted"] = false;
        _t.Fake.Queries[ConsultancySAController.MeetingTeamSql] = _ => [new { Lead = 1, UserName = "Ravi Kumar" }, new { Lead = 0, UserName = "Asha Rao" }];
        object Request(string? comment = "start", bool photo = true, params string[] names) => new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = comment,
            assessmentPhotos = photo ? new[] { Photo("om1", "Opening Meeting Photo"), Photo("se1", "Site Exterior Photo"), Photo("si1", "Site Interior Photo") } : [],
            startParticipants = names.Select(n => new { name = n, designation = "Manager" }).ToArray(),
        };

        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(photo: false, names: ["Unit Head"])), ConsultancySAController.OpenMeetingNoPhoto);
        // 2026-12-17: both site photos, as the app asks; the site photos alone are not the meeting's photo.
        object Photos(params string[] names) => new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = names.Select((n, i) => Photo("p" + i, n)).ToArray(),
            startParticipants = new[] { new { name = "Unit Head", designation = "Manager" } },
        };
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Photos("Opening Meeting Photo")), ConsultancySAController.OpenMeetingNoSitePhotos);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Photos("Opening Meeting Photo", "Site Exterior Photo")), ConsultancySAController.OpenMeetingNoSitePhotos);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Photos("Site Exterior Photo", "Site Interior Photo")), ConsultancySAController.OpenMeetingNoPhoto);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(comment: "  ", names: ["Unit Head"])), ConsultancySAController.OpenMeetingNoRemarks);
        // Only the consultants (any case or spacing of their names) is not enough.
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request(names: ["Ravi Kumar", " asha  rao "])), ConsultancySAController.OpenMeetingNoUnitParticipant);
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", Request()), ConsultancySAController.OpenMeetingNoUnitParticipant);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(_t.AllFiles());
        var teamArgs = _t.LastArgs(ConsultancySAController.MeetingTeamSql);
        Assert.Equal([Zed, "Silver"], new[] { "ZedId", "Certification" }.Select(n => FakeSql.Arg(teamArgs, n)));

        // The co-consultant was left out by the app: put back, in front of the unit's people.
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", Request(names: ["Ravi Kumar", "Unit Head"])));
        var list = AssessorTestHost.Tvp(_t.LastArgs("SP_SA_APP_INSERT_OPEN_MEETING"), "ParticipantsList")!;
        Assert.Equal(["Asha Rao", "Ravi Kumar", "Unit Head"], list.Rows.Cast<System.Data.DataRow>().Select(r => (string)r["Name"]));
        Assert.Equal("Consultant", list.Rows[0]["Designation"]);
        Assert.Empty(_t.CallsTo(OutsidePictures.MarkSql));
    }

    /// <summary>2026-12-30: the outside picture the app let through without confirming it as real is marked; the inside one never.</summary>
    [Fact]
    public async Task Only_the_exterior_picture_is_marked_not_confirmed_as_real()
    {
        _flags["OpenMeetingSubmitted"] = false;
        object Shot(string id, string name, bool? mark) => new { photoId = id, name, photo = AssessorTestHost.JpegBase64, timeStamp = "t", notConfirmedReal = mark };
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
            assessmentPhotos = new[] { Shot("om1", "Opening Meeting Photo", null), Shot("se1", "Site Exterior Photo", true), Shot("si1", "Site Interior Photo", true) },
            startParticipants = new[] { new { name = "Unit Head", designation = "Manager" } },
        }));
        Assert.Single(_t.CallsTo(OutsidePictures.MarkSql));
        Assert.Equal("se1", FakeSql.Arg(_t.LastArgs(OutsidePictures.MarkSql), "PhotoId"));
    }

    /// <summary>Answers MeetingRecordedSql: 1 for the (consultant, meeting type) pairs given.</summary>
    private void Recorded(params (string SaId, string Type)[] rows) =>
        _t.Fake.Queries[ConsultancySAController.MeetingRecordedSql] = args =>
            [rows.Any(r => r.SaId == FakeSql.Arg(args, "AssessorId") && r.Type == FakeSql.Arg(args, "MeetingType")) ? 1 : 0];

    [Fact]
    public async Task A_retried_open_meeting_already_recorded_for_the_consultant_succeeds_without_saving_again()
    {
        Recorded((Lead, "Open Meeting"));
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", assessmentPhotos = new[] { Photo("om1", "Open Meeting Photo") },
        }));
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(_t.AllFiles());
        var args = _t.LastArgs(ConsultancySAController.MeetingRecordedSql);
        Assert.Equal(["ZEDMSME000001", "Silver", Lead, "Open Meeting"],
            new[] { "ZedId", "Certification", "AssessorId", "MeetingType" }.Select(n => FakeSql.Arg(args, n)));
        // Still refused for someone who is not on the unit.
        AssertNotAllotted(await _t.Json("/SA/SubmitStartAssessment", new { saId = Other, zedId = Zed, certificationType = "Silver" }),
            "SP_SA_APP_INSERT_OPEN_MEETING");
    }

    [Fact]
    public async Task A_retried_closing_meeting_or_final_submit_already_recorded_succeeds_without_saving_again()
    {
        _flags["ClosingMeetingSubmitted"] = true;
        _flags["FinalSubmissionDone"] = true;
        // Not recorded yet for them: the old texts.
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1 }),
            ConsultancySAController.Closed + Zed);
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2 }),
            ConsultancySAController.Closed + Zed);

        Recorded((Lead, "Close Meeting"), (Co, "Final Submit"));
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1, assessmentPhotos = new[] { Photo("cm1", "Closing Meeting Photo") },
        }));
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2, endComment = "done" }));
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(_t.AllFiles());
        // A co-consultant's final submit never stands in for the lead's closing meeting.
        Recorded((Lead, "Final Submit"));
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1 }),
            ConsultancySAController.Closed + Zed);
    }

    [Fact]
    public async Task Allocation_by_the_lead_to_team_members_only()
    {
        AssertOk(await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
        }));
        Assert.Equal(Co, AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"), "AllotList")!.Rows[0]["AssessorId"]);
        AssertFail(await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Other } },
        }), ConsultancySAController.NotAllocated + Zed);
    }

    // ---------------------------------------------------------------- 2026-12-04: re-allocation before the opening meeting (as in ZED SA)

    private Task<JsonElement> Reallocate(string section1To) => _t.Json("/SA/SubmitAllocation", new
    {
        saId = Lead, zedId = Zed, certificationType = "Silver",
        allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = section1To }, new { parameterId = "2", parameterCode = "2", assigneeId = Co } },
    });

    [Fact]
    public async Task The_lead_re_allocates_before_the_opening_meeting_without_the_legacy_procedure()
    {
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => [9];
        _t.Fake.Queries[ConsultancySAController.ReallocateSql] = _ => [1];
        _flags["OpenMeetingSubmitted"] = false;
        AssertOk(await Reallocate(Co));
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
        var args = _t.LastArgs(ConsultancySAController.ReallocateSql);
        Assert.Equal(Zed, AssessorTestHost.Arg(args, "ZedId"));
        Assert.Equal("Silver", AssessorTestHost.Arg(args, "Level"));
        var list = JsonDocument.Parse(AssessorTestHost.Arg(args, "List")!).RootElement;
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(1, list[0].GetProperty("SectionId").GetInt32());
        Assert.Equal(Co, list[0].GetProperty("AssessorId").GetString());
    }

    [Fact]
    public async Task Re_allocation_is_refused_after_the_opening_meeting_and_the_first_allocation_still_uses_the_procedure()
    {
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => [9];
        _t.Fake.Queries[ConsultancySAController.ReallocateSql] = _ => [1];
        _flags["OpenMeetingSubmitted"] = true;
        AssertFail(await Reallocate(Co), ConsultancySAController.ReallocateAfterMeeting);
        Assert.Empty(_t.CallsTo(ConsultancySAController.ReallocateSql));
        Assert.Empty(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
        // Status 8 (not allocated yet): the legacy procedure as before.
        _t.Fake.Queries[ConsultancySAController.AllocationStatusSql] = _ => [8];
        AssertOk(await Reallocate(Co));
        Assert.Single(_t.CallsTo("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"));
        Assert.Empty(_t.CallsTo(ConsultancySAController.ReallocateSql));
    }

    /// <summary>
    /// Rule 343: on a real database the lead's allocation moves as often as needed while the unit is allocated (status 9), each time
    /// noted in the history, and no more once the status went on. Everything is rolled back.
    /// </summary>
    [Fact]
    public async Task The_lead_re_allocates_again_and_again_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        if (conn.Database.EndsWith("ZED_CONSULTANT", StringComparison.Ordinal) is false) return;
        await using var tx = conn.BeginTransaction();
        var key = new { ZedId = "ZEDMREALLOT65", Level = "Silver" };
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, CreatedDate) VALUES (@ZedId, @Level, 9, 'LEAD1', GETDATE());" +
            "INSERT dbo.MsmeSections (ZedId, SectionType, SectionId, SectionCode, SectionName, NcCount, AssessorId) VALUES (@ZedId, @Level, 1, '1', 'One', 0, 'LEAD1'), (@ZedId, @Level, 2, '2', 'Two', 0, 'LEAD1');", key, tx);
        async Task<int> Move(string to) => await Dapper.SqlMapper.QuerySingleAsync<int>(conn, ConsultancySAController.ReallocateSql,
            new { key.ZedId, key.Level, List = $$"""[{"SectionId":1,"SectionCode":"1","AssessorId":"{{to}}"}]""" }, tx);
        async Task<string> Now() => string.Join(",", await Dapper.SqlMapper.QueryAsync<string>(conn, "SELECT AssessorId FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Level ORDER BY SectionId;", key, tx));
        foreach (var to in new[] { "CO1", "LEAD1", "CO1" })
        {
            Assert.Equal(1, await Move(to));
            Assert.Equal(to + ",LEAD1", await Now());
        }
        Assert.Equal(3, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, "SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @ZedId AND CertificationType = @Level AND Descrip LIKE 'Sections re-allocated%';", key, tx));
        await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE dbo.MsmeCertifications SET CertificationStatus = 10 WHERE ZedId = @ZedId AND Certification = @Level;", key, tx);
        Assert.Equal(0, await Move("LEAD1"));
        Assert.Equal("CO1,LEAD1", await Now());
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task The_re_allocation_queries_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database with the legacy MsmeSections / MsmeCertifications tables
        // (e.g. the local ZEDV4CHK_ZED_CONSULTANT); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var args = new { ZedId = "NOBODY", Level = "Silver" };
        Assert.Empty(await db.QuerySqlAsync<int?>(ConsultancySAController.AllocationStatusSql, args));
        Assert.Empty(await db.QuerySqlAsync<ConsultancySAController.AllocatedSectionRow>(ConsultancySAController.AllocatedSectionsSql, args));
        Assert.Equal(0, Assert.Single(await db.QuerySqlAsync<int>(ConsultancySAController.ReallocateSql, new { ZedId = "NOBODY", Level = "Silver", List = "[]" })));
        // 2026-12-04: the opening meeting's team (names of the lead and co-consultants).
        Assert.Empty(await db.QuerySqlAsync<ConsultancySAController.MeetingTeamRow>(ConsultancySAController.MeetingTeamSql, new { ZedId = "NOBODY", Certification = "Silver" }));
    }

    // ---------------------------------------------------------------- Owner Video Byte (milestone 3, 2026-12-01)

    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0];

    private static MultipartFormDataContent OwnerVideoForm(string saId = Lead, byte[]? video = null, string videoType = "video/mp4", bool withVideo = true,
        bool withPhoto = true, string name = "M. R. Shah", string designation = "Proprietor", int seconds = 58)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" },
            { new StringContent(Zed), "zedId" },
            { new StringContent("Silver"), "certificationType" },
            { new StringContent("ov1"), "videoId" },
            { new StringContent("op1"), "photoId" },
            { new StringContent(name), "ownerName" },
            { new StringContent(designation), "ownerDesignation" },
            { new StringContent(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)), "durationSeconds" },
            { new StringContent("May 22, 2026 10:15 AM"), "timeStamp" },
            { new StringContent("18.6"), "latitude" },
            { new StringContent("73.8"), "longitude" },
        };
        if (withVideo)
        {
            var file = new ByteArrayContent(video ?? Mp4);
            file.Headers.ContentType = new MediaTypeHeaderValue(videoType);
            form.Add(file, "Video", "owner.mp4");
        }
        if (withPhoto)
        {
            var photo = new ByteArrayContent(AssessorTestHost.Jpeg);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(photo, "Photo", "owner.jpg");
        }
        return form;
    }

    private void AtMilestone(int milestone, bool ownerVideoSent = false)
    {
        _t.Fake.Queries[ConsultancySAController.CurrentMilestoneSql] = _ => [milestone];
        _t.Fake.Queries[ConsultancySAController.HasOwnerVideoSql] = _ => [ownerVideoSent ? 1 : 0];
        // The lead's full site tour of the milestone (the site tour is the lead's only since 2026-12-01).
        _t.Fake.Queries[ConsultancySAController.SiteTourPhotosSql] = _ => SaWriteTests.FullTour();
    }

    [Fact]
    public async Task SubmitOwnerVideo_saves_the_video_and_the_owner_photograph_with_the_milestone_and_the_owners_details()
    {
        AtMilestone(3);
        AssertOk(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm()));
        Assert.Equal(Mp4, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "OwnerVideo", "ov1.mp4")));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "OwnerPhoto", "op1.jpg")));

        // A retake leaves the earlier rows out first, then the two rows go in with their types.
        var names = _t.Fake.Calls.Select(c => c.Name).ToList();
        Assert.True(names.IndexOf(ConsultancySAController.ReplaceOwnerVideoSql) < names.IndexOf("SP_APP_SA_SAVE_PHOTOS"));
        var saves = _t.CallsTo("SP_APP_SA_SAVE_PHOTOS").Select(c => c.Args).ToList();
        Assert.Equal(["OwnerVideo", "OwnerPhoto"], saves.Select(a => ConsultancyAppHost.Arg(a, "PhotoType")));
        Assert.All(saves, a => Assert.Equal(Lead, ConsultancyAppHost.Arg(a, "AssessorId")));
        var video = AssessorTestHost.Tvp(saves[0], "PhotoList")!.Rows[0];
        Assert.Equal(["ov1", "58", ".mp4"], new[] { video["PhotoId"], video["Name"], video["PhotoType"] }.Select(x => x?.ToString()));
        var photo = AssessorTestHost.Tvp(saves[1], "PhotoList")!.Rows[0];
        Assert.Equal(["op1", "M. R. Shah", "18.6", "73.8", ".jpg"],
            new[] { photo["PhotoId"], photo["Name"], photo["Latitude"], photo["Longitude"], photo["PhotoType"] }.Select(x => x?.ToString()));
        var details = _t.LastArgs(ConsultancySAController.OwnerDetailsSql);
        Assert.Equal("M. R. Shah", FakeSql.Arg(details, "Name"));
        Assert.Equal("Proprietor", FakeSql.Arg(details, "Designation"));
        Assert.Equal("3", FakeSql.Arg(details, "Milestone"));
    }

    [Fact]
    public async Task SubmitOwnerVideo_is_the_leads_at_milestone_3_with_the_meeting_open()
    {
        AtMilestone(3);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(Co)), ConsultancySAController.LeadOnly + Zed);
        AtMilestone(2);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm()), ConsultancySAController.OwnerVideoNotThisMilestone);
        AtMilestone(3);
        _flags["ClosingMeetingSubmitted"] = true;
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm()), ConsultancySAController.Closed + Zed);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task SubmitOwnerVideo_needs_the_video_the_photograph_and_the_details_within_a_minute()
    {
        // More refusals than the 5 uploads a minute the Owner Video Byte takes (RateLimits:MobileOwnerVideo).
        _t.Settings["RateLimits:MobileOwnerVideo"] = "100";
        AtMilestone(3);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(withVideo: false)), ConsultancySAController.OwnerVideoMissing);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(withPhoto: false)), ConsultancySAController.OwnerPhotoMissing);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(name: " ")), ConsultancySAController.OwnerDetailsMissing);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(designation: "")), ConsultancySAController.OwnerDetailsMissing);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(seconds: 75)), ConsultancySAController.OwnerVideoTooLong);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(seconds: 0)), ConsultancySAController.OwnerVideoTooLong);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task SubmitOwnerVideo_takes_an_mp4_only_by_its_type_and_its_bytes()
    {
        AtMilestone(3);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(videoType: "video/quicktime")), ConsultancySAController.OwnerVideoNotMp4);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(video: AssessorTestHost.Jpeg)), ConsultancySAController.OwnerVideoNotMp4);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm(video: "<html>ftyp</html>"u8.ToArray())), ConsultancySAController.OwnerVideoNotMp4);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task SubmitOwnerVideo_refuses_a_video_over_the_size_limit()
    {
        _t.Settings["Mobile:MaxVideoBytes"] = "12";
        AtMilestone(3);
        AssertFail(await _t.Form("/SA/SubmitOwnerVideo", OwnerVideoForm()), ConsultancySAController.OwnerVideoTooLarge);
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task Milestone_3_closing_meeting_waits_for_the_owner_video()
    {
        _flags["AllParametersSyncedByCo"] = true;
        _flags["FinalSubmissionDone"] = true;
        var close = new { saId = Lead, zedId = Zed, certificationType = "Silver", userType = 1, endComment = "done" };
        AtMilestone(3);
        AssertFail(await _t.Json("/SA/SubmitEndAssessment", close), ConsultancySAController.OwnerVideoPending);
        Assert.Empty(_t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        AtMilestone(3, ownerVideoSent: true);
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", close));
        // Milestone 2 has none.
        AtMilestone(2);
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", close));
    }

    // ---------------------------------------------------------------- Multipart uploads

    [Fact]
    public async Task SubmitPhotos_saves_the_file_with_a_fixed_extension_and_records_it()
    {
        var e = await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "Training on ZED"));
        AssertOk(e);
        Assert.Equal("ph1.jpg", e.GetProperty("fileName").GetString());
        Assert.Equal($"{Zed}\\Silver\\Training on ZED\\ph1.jpg", e.GetProperty("filePath").GetString());
        Assert.Equal(["status", "errorMessage", "filePath", "fileName"], e.EnumerateObject().Select(p => p.Name));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Training on ZED", "ph1.jpg")));
        Assert.Single(_t.AllFiles());

        var args = _t.LastArgs("SP_APP_SA_SAVE_PHOTOS");
        Assert.Equal("Training on ZED", ConsultancyAppHost.Arg(args, "PhotoType"));
        Assert.Equal(Lead, ConsultancyAppHost.Arg(args, "AssessorId"));
        Assert.Equal("Gate", AssessorTestHost.Tvp(args, "PhotoList")!.Rows[0]["Name"]);

        AssertOk(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "Training on ZED", "doc1", isPdf: true)));
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "Training on ZED", "doc1.pdf")));
    }

    [Fact]
    public async Task SubmitPhotos_without_a_file_gets_the_old_text_and_a_bad_photo_id_is_refused()
    {
        var form = new MultipartFormDataContent { { new StringContent(Lead), "userName" }, { new StringContent(Zed), "zedId" },
            { new StringContent("Silver"), "certificationType" }, { new StringContent("ProgressReview"), "sectionName" } };
        AssertFail(await _t.Form("/SA/SubmitPhotos", form), "No photos found.");
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview", "../../web")), "Invalid Data.");
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task Attendance_selfie_is_saved_as_jpg_whatever_the_client_name()
    {
        var e = await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead));
        AssertOk(e);
        Assert.Equal("LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY", e.GetProperty("errorMessage").GetString());
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("Attendance", Zed, "Silver", "att1.jpg")));
        Assert.Single(_t.AllFiles());
        var args = _t.LastArgs("SP_APP_SA_INSERT_DAILY_ATTENDANCE");
        Assert.Equal("att1", ConsultancyAppHost.Arg(args, "PhotoId"));
        Assert.Equal("LOGIN", ConsultancyAppHost.Arg(args, "AttendanceType"));
        Assert.Equal("on site", ConsultancyAppHost.Arg(args, "Comments"));
        Assert.Equal(Lead, ConsultancyAppHost.Arg(args, "AssessorId"));
    }

    [Fact]
    public async Task Uploads_whose_bytes_are_not_what_they_claim_are_refused()
    {
        var html = Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>");
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview", bytes: html)), "Invalid Data.");
        // isPdf decides the extension: an image sent as a PDF, or a PDF as a photo, is refused too.
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview", isPdf: true, bytes: AssessorTestHost.Jpeg)), "Invalid Data.");
        AssertFail(await _t.Form("/SA/SubmitPhotos", PhotoForm(Lead, "ProgressReview", bytes: AssessorTestHost.Pdf)), "Invalid Data.");
        AssertFail(await _t.Json("/SA/SubmitEvidences", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", addedEvidences = new[] { Photo("e1", data: Convert.ToBase64String(html)) },
        }), "Invalid Data.");
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1", isPdf: true, data: AssessorTestHost.JpegBase64) },
        }), "Invalid Data.");
        var attendance = AttendanceForm(Lead, withFile: false);
        attendance.Add(new ByteArrayContent(html), "files", "selfie.jpg");
        AssertFail(await _t.Form("/SA/SubmitAttendance", attendance), "Invalid Data.");
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));
    }

    [Fact]
    public async Task Basic_info_photos_take_the_consultant_from_saId_as_the_app_sends_it()
    {
        AssertOk(await _t.Json("/SA/SubmitBasicInfoPhotos", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b1"), Photo("b2", isPdf: true) },
        }));
        Assert.Equal(AssessorTestHost.Jpeg, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b1.jpg")));
        Assert.Equal(AssessorTestHost.Pdf, File.ReadAllBytes(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b2.pdf")));
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Expert, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b3") } }),
            ConsultancySAController.NotAllocated + Zed);
        // 2026-12-04 (security review): basic information is the lead's; no sender means no token.
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { saId = Co, zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b3") } }),
            ConsultancySAController.LeadOnly + Zed);
        AssertFail(await _t.Json("/SA/SubmitBasicInfoPhotos", new { zedId = Zed, certificationType = "Silver", photos = new[] { Photo("b3") } }),
            AppTokens.ExpiredMessage);
        Assert.False(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "BasicInfo", "b3.jpg")));
    }

    [Fact]
    public async Task Attendance_without_selfie_or_metadata_fails_as_before()
    {
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, withFile: false)), "Consultant selfie data not found.");
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, metadata: "not json")), ConsultancySAController.ErrorText);
        AssertFail(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead, metadata: """{"photoId":"../x"}""")), "Invalid Data.");
        Assert.Empty(_t.AllFiles());
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));
    }

    // ---------------------------------------------------------------- Procedure contract (ZED_CONSULTANT)

    /// <summary>sys.parameters of ZED_CONSULTANT, checked when this port was written.</summary>
    private static readonly Dictionary<string, string[]> ConsultantProcedures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SP_SA_APP_CHECK_STATUS"] = ["ZedId", "Certification", "AssessorId"],
        ["SP_APP_SA_SAVE_PHOTOS"] = ["ZedId", "AssessorId", "PhotoType", "CertificationType", "RefId", "EvidenceId", "PhotoList"],
        ["SP_APP_SA_SAVE_PARAMETER"] = ["ZedId", "AssessorId", "ParameterId", "ParameterCode", "CertificationType", "Phototype", "PhotoList", "RequirementsList", "BulletList"],
        ["SP_APP_SA_CONSULTANCY_TRAINING_INFO"] = ["RefId", "ZedId", "CertificationType", "TrainingTopic", "TrainingDate", "TrainingTime", "Remarks", "TrainingType", "AssessorId", "TrainingPhotos"],
        ["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = ["RefId", "ZedId", "AssessorId", "CertificationType", "PhotoId", "TimeStamp", "Latitude", "Longitude", "PhotoPath", "AttendanceType", "Comments"],
        ["SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR"] = ["ZedId", "CertificationType", "AllotList"],
        ["SP_APP_SA_SAVE_OFI_COMMENTS"] = ["ZedId", "AssessorId", "ParameterId", "ParameterCode", "CertificationType", "OfiComments", "PhotoList", "RequirementsList"],
        ["SP_SA_APP_INSERT_OPEN_MEETING"] = ["RefId", "ZedId", "AssessorId", "CertificationType", "PhotoType", "Latitude", "Longitude", "Comments", "ParticipantsList", "PhotoList"],
    };

    [Fact]
    public async Task Every_procedure_call_uses_only_parameters_the_ZED_CONSULTANT_procedure_has()
    {
        _flags["AllParametersSyncedByCo"] = true;
        AssertOk(await _t.Json("/SA/SubmitSelfie", new { saId = Co, zedId = Zed, certificationType = "Silver", selfie = Photo("s1", "Selfie") }));
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(Lead, Requirement())));
        AssertOk(await _t.Json("/SA/SubmitZedTrainingInfo", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            trainingInfo = new { trainingTopic = "t", trainingPhoto = new[] { new { photoId = "tp1" } }, attendanceSheet = new[] { new { photoId = "as1" } } },
        }));
        AssertOk(await _t.Form("/SA/SubmitAttendance", AttendanceForm(Lead)));
        AssertOk(await _t.Json("/SA/SubmitAllocation", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            allocatedParameters = new[] { new { parameterId = "1", parameterCode = "1", assigneeId = Co } },
        }));
        AssertOk(await _t.Json("/SA/SubmitOfiComments", new { saId = Lead, zedId = Zed, certificationType = "Silver", parameterId = "1", parameterCode = "1", ofiComments = "x" }));
        AssertOk(await _t.Json("/SA/SubmitEndAssessment", new { saId = Co, zedId = Zed, certificationType = "Silver", userType = 2, endComment = "done" }));

        foreach (var (name, args) in _t.Fake.Calls)
        {
            if (!ConsultantProcedures.TryGetValue(name, out var allowed)) continue;
            var names = args is Dapper.DynamicParameters dp ? dp.ParameterNames : args!.GetType().GetProperties().Select(p => p.Name);
            foreach (var n in names) Assert.Contains(n, allowed, StringComparer.OrdinalIgnoreCase);
        }
        Assert.All(ConsultantProcedures.Keys, k => Assert.NotEmpty(_t.CallsTo(k)));
    }

    /// <summary>2026-12-30 (the user): a picture dated ahead of the server's time is refused before anything is saved; an earlier one is a visit without internet.</summary>
    [Fact]
    public async Task A_picture_dated_ahead_of_the_time_now_is_refused_and_nothing_is_saved()
    {
        object Tour(double minutes) => new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTour = Array.Empty<object>(),
            siteTourPhotos = new[] { Photo("ok"), PhotoTimes.At(minutes) },
        };
        var e = await _t.Json("/SA/SubmitSiteTour", Tour(180));
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.StartsWith("A picture shows ", e.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_APP_SA_SAVE_PHOTOS");
        Assert.False(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "ok.jpg")));
        AssertOk(await _t.Json("/SA/SubmitSiteTour", Tour(5)));
        AssertOk(await _t.Json("/SA/SubmitSiteTour", Tour(-9 * 60)));
    }
}
