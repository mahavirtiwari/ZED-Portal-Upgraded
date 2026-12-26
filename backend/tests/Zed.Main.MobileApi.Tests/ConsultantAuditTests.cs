using System.Data;
using System.Text.Json;
using Dapper;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Main.MobileApi.Controllers.Consultancy;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-26 (consultant audit): what the ZED Consultant app sends is stored whole, once, and under its own milestone.</summary>
public sealed class ConsultantAuditTests : IDisposable
{
    private const string Zed = "ZEDCON900001", Lead = "ZEDCC1", Co = "ZEDCC2";
    private readonly ConsultancyAppHost _t = new();
    private readonly Dictionary<string, object?> _flags = new()
    {
        ["OpenMeetingSubmitted"] = true, ["SectionsAllocated"] = true, ["BasicInformationSubmitted"] = true, ["ClosingMeetingSubmitted"] = false, ["FinalSubmissionDone"] = false,
    };
    private int? _milestone = 1;

    public ConsultantAuditTests()
    {
        _t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        _t.Sql.Allot(Zed, "Silver", "Co", Co);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(_flags)]);
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "ok" }]);
        _t.Fake.Queries[ConsultancySAController.CurrentMilestoneSql] = _ => _milestone is { } m ? [m] : [];
        _t.Fake.Queries[ConsultancySAController.TrainingUploadsSql] = args => FakeSql.Arg(args, "Ids")!.Split(',');
        _t.Fake.Queries[ConsultancySAController.MeetingTeamSql] = _ => [new { Lead = 1, UserName = "Ravi Kumar" }];
    }

    public void Dispose() => _t.Dispose();

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    private static void AssertOk(JsonElement e) => Assert.True(e.GetProperty("status").GetString() == "1", e.GetRawText());

    private static object Photo(string id, string name) => new
    {
        photoId = id, name, photo = AssessorTestHost.JpegBase64, timeStamp = "t", latitude = "1", longitude = "2", comment = "c", isPdf = false,
    };

    private static object OpenMeeting() => new
    {
        userType = 1, saId = Lead, zedId = Zed, certificationType = "Silver", latitude = "1", longitude = "2", inputComment = "start",
        assessmentPhotos = new[] { Photo("om1", "Opening Meeting Photo"), Photo("se1", "Site Exterior Photo"), Photo("si1", "Site Interior Photo") },
        startParticipants = new[] { new { name = "Unit Head", designation = "Manager" } },
    };

    private static object Parameter(params object[] requirements) => new
    {
        saId = Lead, zedId = Zed, certificationType = "Silver", allottedParameterObj = new { Id = "7", parameterId = "1", parameterCode = "1", requirements },
    };

    // ---------------------------------------------------------------- Whole or not at all

    [Fact]
    public async Task A_meeting_is_saved_whole_and_one_that_fails_part_way_is_undone()
    {
        _flags["OpenMeetingSubmitted"] = false;
        AssertOk(await _t.Json("/SA/SubmitStartAssessment", OpenMeeting()));
        Assert.Equal(["SP_SA_APP_INSERT_OPEN_MEETING"], _t.Fake.Transacted);
        Assert.Equal(0, _t.Fake.RolledBack);

        _t.Sql.Failing["SP_SA_APP_INSERT_OPEN_MEETING"] = true;
        AssertFail(await _t.Json("/SA/SubmitStartAssessment", OpenMeeting()), ConsultancySAController.ErrorText);
        Assert.Equal(1, _t.Fake.RolledBack);
    }

    [Fact]
    public async Task A_training_and_a_parameter_are_saved_in_one_transaction()
    {
        AssertOk(await _t.Json("/SA/SubmitZedTrainingInfo", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            trainingInfo = new { trainingTopic = "t", trainingPhoto = new[] { new { photoId = "tp1", isPdf = false } }, attendanceSheet = new[] { new { photoId = "as1", isPdf = true } } },
        }));
        AssertOk(await _t.Json("/SA/SubmitTechnologyIntervention", Parameter(new { id = 210, code = "R1", technologyInterventionRationale = "IoT" })));
        Assert.Equal(["SP_APP_SA_CONSULTANCY_TRAINING_INFO", "SP_APP_SA_SAVE_PARAMETER"], _t.Fake.Transacted);
    }

    // ---------------------------------------------------------------- The case's own milestone

    [Theory]
    [InlineData("SubmitBaselineDiagnostic", 2, false)]
    [InlineData("SubmitHandholdingActionPlan", 3, false)]
    [InlineData("SubmitTechnologyIntervention", 2, false)]
    [InlineData("SubmitProgressReview", 1, false)]
    [InlineData("SubmitBaselineDiagnostic", 1, true)]
    [InlineData("SubmitProgressReview", 2, true)]
    public async Task A_section_is_taken_at_its_own_milestone_only(string action, int milestone, bool taken)
    {
        _milestone = milestone;
        var e = await _t.Json("/SA/" + action, Parameter(new { id = 210, code = "R1", conformance = "No", isProposedActivityCompleted = "No", gapsIdentified = new[] { "G" } }));
        if (taken) AssertOk(e);
        else AssertFail(e, ConsultancySAController.OtherMilestoneAnswers);
        Assert.Equal(taken ? 1 : 0, _t.CallsTo("SP_APP_SA_SAVE_PARAMETER").Count());
    }

    [Fact]
    public async Task Answers_of_another_milestone_or_application_of_the_unit_are_refused()
    {
        _milestone = 2;
        _t.Fake.Queries[ConsultancySAController.OtherRequirementsSql] = args =>
            JsonSerializer.Deserialize<long[]>(FakeSql.Arg(args, "Ids")!)!.Where(id => id >= 900).Cast<object?>();
        object Of(int id) => Parameter(new { id, planRequirementId = 11, code = "R1", isProposedActivityCompleted = "No" });
        AssertFail(await _t.Json("/SA/SubmitProgressReview", Of(900)), ConsultancySAController.OtherMilestoneAnswers);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PARAMETER"));
        var args = _t.LastArgs(ConsultancySAController.OtherRequirementsSql);
        Assert.Equal((Zed, "Silver", "1", "[11]"), (FakeSql.Arg(args, "ZedId"), FakeSql.Arg(args, "Level"), FakeSql.Arg(args, "Code"), FakeSql.Arg(args, "Plans")));
        AssertOk(await _t.Json("/SA/SubmitProgressReview", Of(210)));
    }

    // ---------------------------------------------------------------- Removed on the phone

    [Fact]
    public async Task What_the_consultant_removed_leaves_the_server_too()
    {
        object Baseline(string conformance, object[]? photos, params string[] gaps) =>
            Parameter(new { id = 210, code = "R1", conformance, gapsIdentified = gaps, capturedEvidences = photos });
        (string?, string?) Removed()
        {
            var args = _t.LastArgs(ConsultancySAController.RemovedItemsSql);
            return (FakeSql.Arg(args, "Photos"), FakeSql.Arg(args, "Items"));
        }

        // Now Yes: its gaps go; its photos stay (after a reinstall they may be on the server only).
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Parameter(new { id = 210, code = "R1", conformance = "Yes", capturedEvidences = Array.Empty<object>() })));
        Assert.Equal(("[]", "[210]"), Removed());
        // Now No, no photo sent: its photos go (the SQL checks it was not No before).
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Baseline("No", [], "Gap")));
        Assert.Equal(("[210]", "[]"), Removed());
        Assert.Equal([ConsultancySAController.RemovedItemsSql, "SP_APP_SA_SAVE_PARAMETER"], _t.Fake.Transacted.TakeLast(2));

        // An app that sends no photo list, or a Partial without photos: nothing is removed.
        _t.Fake.Calls.Clear();
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Baseline("No", null, "Gap")));
        AssertOk(await _t.Json("/SA/SubmitBaselineDiagnostic", Baseline("Partial", [], "Gap")));
        Assert.Empty(_t.CallsTo(ConsultancySAController.RemovedItemsSql));
    }

    // ---------------------------------------------------------------- Punches

    private static MultipartFormDataContent Punch(string type, string timeStamp) => new()
    {
        { new StringContent(Lead), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
        { new StringContent(type), "attendanceType" }, { new StringContent("on site"), "comments" },
        { new StringContent(JsonSerializer.Serialize(new { photoId = "att1", latitude = "1", longitude = "2", timeStamp })), "selfieMetadata" },
        { new ByteArrayContent(AssessorTestHost.Jpeg), "files", "selfie.jpg" },
    };

    [Fact]
    public async Task A_punch_out_sent_later_goes_with_the_punch_in_of_its_own_day_and_milestone()
    {
        const string format = "MMM dd, yyyy h:mm tt";
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var yesterday = DateTime.Now.Date.AddDays(-1);
        _t.Fake.Queries[ConsultancySAController.PunchInsSql] = _ =>
            [new { MileStoneNo = (int?)1, TakenAt = yesterday.AddHours(9).ToString(format, culture), CreatedDate = (DateTime?)yesterday.AddHours(9) }];
        var closed = ConsultancySAController.Closed + Zed;

        // Milestone 1 is closed; yesterday's punch out was offline until today.
        _flags["ClosingMeetingSubmitted"] = true;
        AssertOk(await _t.Form("/SA/SubmitAttendance", Punch("LOGOUT", yesterday.AddHours(18).ToString(format, culture))));
        Assert.Null(ConsultancyAppHost.Arg(_t.LastArgs("SP_APP_SA_INSERT_DAILY_ATTENDANCE"), "MileStone"));
        // Today has no punch in; a punch in is not taken either.
        AssertFail(await _t.Form("/SA/SubmitAttendance", Punch("LOGOUT", DateTime.Now.ToString(format, culture))), closed);
        AssertFail(await _t.Form("/SA/SubmitAttendance", Punch("LOGIN", yesterday.AddHours(18).ToString(format, culture))), closed);

        // Milestone 2 has started since: the punch out still belongs to milestone 1.
        _milestone = 2;
        _flags["ClosingMeetingSubmitted"] = false;
        AssertOk(await _t.Form("/SA/SubmitAttendance", Punch("LOGOUT", yesterday.AddHours(18).ToString(format, culture))));
        Assert.Equal("1", ConsultancyAppHost.Arg(_t.LastArgs("SP_APP_SA_INSERT_DAILY_ATTENDANCE"), "MileStone"));
    }

    // ---------------------------------------------------------------- On a real database

    /// <summary>ZED_TEST_SQL = a ZED_CONSULTANT database with migration 0289. A unit of its own is written and removed again.</summary>
    [Fact]
    public async Task The_saves_store_the_right_rows_once_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);
        const string unit = "ZEDCONAUDIT01", other = "ZEDCONAUDIT02";
        const string cleanup =
            "DELETE FROM dbo.MsmeCertifications WHERE ZedId IN (@A, @B); DELETE FROM dbo.MsmeRequirements WHERE ZedId IN (@A, @B); DELETE FROM dbo.SaPhotos WHERE ZedId IN (@A, @B); " +
            "DELETE FROM dbo.SaRequirementPhotos WHERE ZedId IN (@A, @B); DELETE FROM dbo.MsmeRequirementBullets WHERE ZedId IN (@A, @B); DELETE FROM dbo.Meetings WHERE ZedId IN (@A, @B); " +
            "DELETE FROM dbo.MeetingParticipants WHERE ZedId IN (@A, @B); DELETE FROM dbo.MsmeHistory WHERE ZedId IN (@A, @B); DELETE FROM dbo.ConsultantDailyAttendance WHERE ZedId IN (@A, @B); " +
            "DELETE FROM dbo.ConsultancyBasicInformation WHERE ZedId IN (@A, @B);";
        var units = new { A = unit, B = other };
        async Task<int> Count(string sql) => (await db.QuerySqlAsync<int>("SELECT COUNT(*) FROM dbo." + sql, units)).Single();
        await db.ExecuteSqlAsync(cleanup, units);
        try
        {
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, NcCount, SiteAssessorId, CertificationStatus) VALUES (@A, 'Silver', 1, 'ZEDCC0001', 9);" +
                "INSERT INTO dbo.MsmeRequirements (ZedId, SectionCode, SectionType, RequirementId, RequirementCode, NcCount, SaConformance) VALUES (@A, '1', 'Silver', 501, '1', 1, 'Yes'), (@A, '1', 'Silver', 502, '2', 1, 'Yes');" +
                "INSERT INTO dbo.MeetingParticipants (ZedId, Name, Designation, MeetingType, CertificationType, NcCount) VALUES (@B, 'X', 'Quality Assessor', 'Open Meeting', 'Silver', 1);", units);
            var ids = await db.QuerySqlAsync<int>("SELECT Id FROM dbo.MsmeRequirements WHERE ZedId = @A ORDER BY RequirementId", units);

            // Another unit's participants are not renamed by this unit's meeting.
            var people = new DataTable();
            foreach (var c in new[] { "Name", "Designation" }) people.Columns.Add(c);
            people.Rows.Add("Lead", "Lead Assessor");
            await db.ExecuteProcAsync("SP_SA_APP_INSERT_OPEN_MEETING", new
            {
                ZedId = unit, AssessorId = "ZEDCC0001", CertificationType = "Silver", PhotoType = "Open Meeting", ParticipantsList = people.AsTableValuedParameter("DynamicParticipants"),
            });
            Assert.Equal(1, await Count("MeetingParticipants WHERE ZedId = @A AND Designation = 'Lead Consultant'"));
            Assert.Equal(1, await Count("MeetingParticipants WHERE ZedId = @B AND Designation = 'Quality Assessor'"));

            // A punch sent twice is stored once; a given milestone is used.
            object PunchOf(string photo, string type) => new { ZedId = unit, AssessorId = "ZEDCC0001", CertificationType = "Silver", AttendanceType = type, PhotoId = photo, TimeStamp = "Dec 24, 2026 6:10 PM" };
            for (var i = 0; i < 2; i++)
                Assert.Equal("1", (await db.QueryProcMultipleAsync("SP_APP_SA_INSERT_DAILY_ATTENDANCE", PunchOf("p1", "LOGIN")))[0][0]["Status"]!.ToString());
            Assert.Equal(1, await Count("ConsultantDailyAttendance WHERE ZedId = @A AND MileStoneNo = 1"));
            await db.ExecuteProcAsync("SP_APP_SA_INSERT_DAILY_ATTENDANCE",
                new { ZedId = unit, AssessorId = "ZEDCC0001", CertificationType = "Silver", AttendanceType = "LOGOUT", PhotoId = "p2", TimeStamp = "t", MileStone = 3 });
            Assert.Equal(1, await Count("ConsultantDailyAttendance WHERE ZedId = @A AND MileStoneNo = 3 AND AttendanceType = 'LOGOUT'"));

            // 500 characters of a "Measures taken" text are kept.
            await db.ExecuteProcAsync("SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO", new
            {
                ZedId = unit, CertificationType = "Silver", EnergyMgmtMeasuresTaken = new string('e', 500), EnviMgmtMeasuresTaken = new string('v', 500),
                HrmMeasuresTaken = new string('h', 500), NrmMeasuresTaken = new string('n', 500),
            });
            Assert.Equal(1, await Count("ConsultancyBasicInformation WHERE ZedId = @A AND LEN(EnergyMgmtMeasuresTaken) = 500 AND LEN(EnviMgmtMeasuresTaken) = 500 AND LEN(HrmMeasuresTaken) = 500 AND LEN(NrmMeasuresTaken) = 500"));

            // Photos and gaps are stored under the row's own id; the page's count finds them.
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.SaRequirementPhotos (ZedId, Certification, RequirementId, PhotoType, PhotoId, NcCount) SELECT ZedId, 'Silver', Id, 'BaselineDiagnostic', 'ph' + RequirementCode, 1 FROM dbo.MsmeRequirements WHERE ZedId = @A;" +
                "INSERT INTO dbo.MsmeRequirementBullets (ZedId, CertificationType, RequirementId, BulletPoints, ReqType, NcCount) SELECT ZedId, 'Silver', CAST(Id AS varchar(20)), 'Gap', 'BaselineDiagnostic', 1 FROM dbo.MsmeRequirements WHERE ZedId = @A;", units);
            Assert.Equal(1, (await db.QuerySqlAsync<int>(HandholdingCheckpoints.PhotoCountSql, new { ZedId = unit, Certification = "Silver", Id = (long)ids[0] })).Single());

            // The first is lowered to No (its photo goes), the second's gaps are emptied; nothing else is touched.
            await db.ExecuteSqlAsync(ConsultancySAController.RemovedItemsSql,
                new { ZedId = unit, Level = "Silver", Type = "BaselineDiagnostic", Photos = $"[{ids[0]}]", Items = $"[{ids[1]}]" });
            Assert.Equal(["ph2"], await db.QuerySqlAsync<string>("SELECT PhotoId FROM dbo.SaRequirementPhotos WHERE ZedId = @A", units));
            Assert.Equal([ids[0].ToString()], await db.QuerySqlAsync<string>("SELECT RequirementId FROM dbo.MsmeRequirementBullets WHERE ZedId = @A", units));

            // The requirement's result follows the checkpoints answered on the web.
            await db.ExecuteSqlAsync(HandholdingCheckpoints.ConformanceSql, new { Id = (long)ids[0], ZedId = unit, Certification = "Silver", Conformance = "Partial" });
            Assert.Equal(["Partial", "Yes"], await db.QuerySqlAsync<string>("SELECT SaConformance FROM dbo.MsmeRequirements WHERE ZedId = @A ORDER BY RequirementId", units));
        }
        finally
        {
            await db.ExecuteSqlAsync(cleanup, units);
        }
    }

    [Theory]
    [InlineData("Yes|Yes", "Yes")]
    [InlineData("No|No", "No")]
    [InlineData("Yes|No", "Partial")]
    [InlineData("Partial", "Partial")]
    [InlineData("Yes|", "Partial")]
    public void The_requirements_result_follows_its_checkpoints(string answers, string expected) =>
        Assert.Equal(expected, HandholdingCheckpoints.ConformanceOf(answers.Split('|')));
}
