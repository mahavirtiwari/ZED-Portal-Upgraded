using System.Text.Json;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

public sealed class SaLoginTests : IDisposable
{
    private const string Password = "Assessor#1";
    private readonly AssessorTestHost _t = new();
    private int _status = 9;
    private bool _meeting = true;
    private int _userType = 1;
    private string _role = "3";

    public SaLoginTests()
    {
        // SP_APP_SA_CHECK_LOGIN: Users row (accepts its master password too), unit, sections,
        // products, raw materials, requirements, options, sub-options, flags.
        _t.Fake.Procs["SP_APP_SA_CHECK_LOGIN"] = args =>
        {
            var pw = FakeSql.Arg(args, "Password");
            var user = FakeSql.Arg(args, "UserId");
            if (pw is not (Password or "MASTER")) return FakeSql.Sets([], [], [], [], [], [], [], [], []);
            var users = new[] { new Dictionary<string, object?> { ["UserId"] = "ZEDAS0001", ["Password"] = Password, ["RoleId"] = _role } };
            if (FakeSql.Arg(args, "ZedId") != "ZEDMSME000001") return FakeSql.Sets(users, [], [], [], [], [], [], [], []);
            return FakeSql.Sets(
                users,
                [new Dictionary<string, object?>
                {
                    ["AssessmentDate"] = "05/01/2024 10:00:00 AM", ["EnterpriseName"] = "Acme", ["Sector"] = "24", ["UnitAddress"] = "Agra",
                    ["Email"] = "u@x.in", ["PhoneNumber"] = "999", ["UserType"] = _userType, ["CertificationStatus"] = _status,
                    ["LeadAssessorId"] = "ZEDAS0001", ["LeadAssessorName"] = "Lead", ["CoAssessorId"] = "ZEDAS0002", ["CoAssessorName"] = "Co",
                    ["ZedId"] = "ZEDMSME000001", ["CertificationType"] = "Silver", ["AuditsConducted"] = "Yes", ["DomesticCustomers"] = "D",
                    ["InternationalCustomers"] = "I", ["RawMaterialImported"] = "No", ["OutsourcedProcesses"] = "O", ["EnergySources"] = "Solar,Grid",
                    ["IsSurveillance"] = false, ["MinimumParameters"] = 3,
                }],
                [new { Id = 7, SectionId = "1", SectionName = "Leadership", SectionCode = "A1", IsAssessmentExcempted = "Yes" }],
                [new { Id = 11, ProductName = "Bolt", Exported = "No" }],
                [new { Id = 12, RawMaterialName = "Steel", RawMaterialPercentage = "80", CountryName = "India" }],
                [new { Id = 21, SectionCode = "A1", RequirementCode = "R1", RequirementName = "Trained safety staff", AssessorRemarks = "ok" }, new { Id = 22, SectionCode = "B2", RequirementCode = "R9", RequirementName = (string?)null, AssessorRemarks = "" }],
                [new { Id = 31, SectionCode = "A1", RequirementCode = "R1", OptionCode = "O1", OptionName = "Yes" }],
                [new { Id = 41, SectionCode = "A1", RequirementCode = "R1", OptionCode = "O1", SubOptionCode = "S1", SubOptionName = "Fully" }],
                [new Dictionary<string, object?> { ["OpenMeetingSubmitted"] = _meeting, ["SelfieSubmitted"] = false, ["AllowFinalSubmitManual"] = DBNull.Value }]);
        };
    }

    public void Dispose() => _t.Dispose();

    private Task<JsonElement> Login(string password, string zedId = "ZEDMSME000001", string? version = "1.0") =>
        _t.Json("/SA/Login", new { zedId, assessorId = "ZEDAS0001", password, version, deviceInfo = new { deviceId = "sa-phone" } });

    [Fact]
    public async Task The_company_profile_names_the_unit_chosen_at_registration()
    {
        // 2026-12-12: the plant (unit) name of dbo.Msme, not the procedure's enterprise name.
        _t.Fake.Queries[Zed.Core.Data.UnitNames.ByZedIdSql] = _ => [new { UnitName = "Acme Unit 2" }];
        var e = await Login(Password);
        Assert.Equal("Acme Unit 2", e.GetProperty("companyProfile").GetProperty("msmeName").GetString());
        Assert.Contains(_t.Fake.Calls, c => c.Name == Zed.Core.Data.UnitNames.ByZedIdSql);
    }

    [Fact]
    public async Task Successful_login_returns_the_legacy_shape_and_remembers_the_device()
    {
        var e = await Login(Password);
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(1, e.GetProperty("userType").GetInt32());
        Assert.Equal("Silver", e.GetProperty("certificationType").GetString());
        Assert.True(e.GetProperty("isOpenMeetingSubmitted").GetBoolean());
        Assert.False(e.GetProperty("isSelfieSubmitted").GetBoolean());
        Assert.False(e.GetProperty("allowFinalSubmit").GetBoolean());
        Assert.Equal(3, e.GetProperty("minimumParameters").GetInt32());
        // V4: the app sign-in token (sent back in X-Zed-App-Token).
        Assert.False(string.IsNullOrEmpty(e.GetProperty("appToken").GetString()));
        Assert.Equal(JsonValueKind.Null, e.GetProperty("products").ValueKind);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("inputParameters").ValueKind);

        var profile = e.GetProperty("companyProfile");
        Assert.Equal("ZEDMSME000001", profile.GetProperty("zedId").GetString());
        Assert.Equal("Acme", profile.GetProperty("msmeName").GetString());
        // Without the sector master's name, the code as before.
        Assert.Equal("24", profile.GetProperty("sectorName").GetString());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("sectorId").ValueKind);

        var info = e.GetProperty("basicInformation");
        Assert.Equal(["Solar", "Grid"], info.GetProperty("energySources").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Bolt", info.GetProperty("productDetailsList")[0].GetProperty("productName").GetString());
        Assert.Equal(11, info.GetProperty("productDetailsList")[0].GetProperty("productId").GetInt32());
        Assert.Equal("80", info.GetProperty("rawMaterialsList")[0].GetProperty("rawMaterialPercentage").GetString());

        var assessors = e.GetProperty("assessors");
        Assert.Equal(2, assessors.GetArrayLength());
        Assert.Equal("2", assessors[1].GetProperty("userType").GetString());
        Assert.Equal("ZEDAS0002", assessors[1].GetProperty("assessorId").GetString());

        var p = e.GetProperty("allottedParameters")[0];
        Assert.Equal("7", p.GetProperty("Id").GetString());
        Assert.Equal("A1", p.GetProperty("parameterCode").GetString());
        Assert.Equal("Mandatory", p.GetProperty("parameterType").GetString());
        var req = Assert.Single(p.GetProperty("requirements").EnumerateArray());
        Assert.Equal(21, req.GetProperty("id").GetInt32());
        Assert.Equal("Trained safety staff", req.GetProperty("questionDescription").GetString());
        Assert.Equal(0, req.GetProperty("evidences").GetArrayLength());
        var opt = Assert.Single(req.GetProperty("options").EnumerateArray());
        Assert.Equal("Yes", opt.GetProperty("label").GetString());
        Assert.Equal("Fully", opt.GetProperty("subOptions")[0].GetProperty("label").GetString());

        Assert.Contains("sa-phone", _t.Devices.Known[(MobileApps.SiteAssessor, "ZEDAS0001")]);
        // Without checkpoint rows (a database before 0039) the option stays plain.
        Assert.False(opt.TryGetProperty("checkpoint", out _));
    }

    [Fact]
    public async Task The_unit_profile_has_the_nic_sector_name_with_its_code()
    {
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.SectorNameSql] = args => FakeSql.Arg(args, "Code") == "24" ? ["Manufacture of basic metals"] : [];
        var profile = (await Login(Password)).GetProperty("companyProfile");
        Assert.Equal("24", profile.GetProperty("sectorId").GetString());
        Assert.Equal("Manufacture of basic metals", profile.GetProperty("sectorName").GetString());
    }

    [Fact]
    public async Task The_options_carry_their_checkpoint_with_actions_evidence_and_earlier_answers()
    {
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001"
            ? [new { RequirementRowId = 21L, Id = 31L, OptionCode = "O1", OptionName = "Yes", ActionsNeeded = "Write the policy\nDisplay it", DaAnswer = "Partial",
                     SaAnswer = "No", SaActions = "Display it", SaRemarks = (string?)null }]
            : [];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 51L, OptionCode = "O1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" }];

        var e = await Login(Password);
        var c = e.GetProperty("allottedParameters")[0].GetProperty("requirements")[0].GetProperty("options")[0].GetProperty("checkpoint");
        Assert.Equal(["Write the policy", "Display it"], c.GetProperty("actions").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Partial", c.GetProperty("desktopAnswer").GetString());
        Assert.Equal("No", c.GetProperty("siteAnswer").GetString());
        Assert.Equal(["Display it"], c.GetProperty("siteActions").EnumerateArray().Select(x => x.GetString()));
        var ev = Assert.Single(c.GetProperty("evidences").EnumerateArray());
        Assert.True(ev.GetProperty("mandatory").GetBoolean());
        Assert.Equal("Yes", ev.GetProperty("verified").GetString());
    }

    [Fact]
    public async Task An_evidence_of_the_whole_requirement_comes_on_a_checkpoint()
    {
        // 2026-12-14 (approved, option A): an untied evidence is sent with the checkpoint it matches best, not left for the last one.
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001"
            ? [new { RequirementRowId = 21L, Id = 31L, OptionCode = "O1", OptionName = "Yes" }]
            : [];
        _t.Fake.Queries[global::Zed.Core.Assessment.SiteEvidenceChecks.Sql("dbo")] = _ =>
            [new { RequirementRowId = 21L, Id = 61L, OptionCode = (string?)null, EvidenceName = "Training register", Mandatory = false, Uploaded = true, IsVerified = "Yes" }];

        var e = await Login(Password);
        var listed = Assert.Single(e.GetProperty("allottedParameters")[0].GetProperty("requirements")[0].GetProperty("listedEvidences").EnumerateArray());
        Assert.Equal("O1", listed.GetProperty("checkpoint").GetString());
        Assert.True(listed.GetProperty("uploaded").GetBoolean());
    }

    [Fact]
    public void Untied_evidences_go_to_the_checkpoint_sharing_most_words_else_by_their_place()
    {
        var checkpoints = new List<(string Code, string? Text)>
        {
            ("1", "A quality policy is written, signed by the owner and displayed."),
            ("2", "Quality objectives are measurable and reviewed every month."),
            ("3", "Employees know the quality policy and are trained on it."),
        };
        var codes = global::Zed.Core.Assessment.EvidenceCheckpointMatch.Assign(checkpoints,
            ["Monthly objectives review record", "Training certificates", "Signed policy", "Photo", "Register", "Stock list"]);
        // "objectives" is checkpoint 2's word; "signed" and "policy" are checkpoint 1's (two shared beat checkpoint 3's one).
        Assert.Equal("2", codes[0]);
        Assert.Equal("1", codes[2]);
        // Nothing shared: the evidence's place among the untied ones (4th, 5th, 6th -> the last checkpoint).
        Assert.Equal(["3", "3", "3"], codes.Skip(3));
        // "Training certificates" shares no word ("trained" is another word): its place, the 2nd untied, gives checkpoint 2.
        Assert.Equal("2", codes[1]);
        Assert.All(global::Zed.Core.Assessment.EvidenceCheckpointMatch.Assign([], ["x"]), c => Assert.Null(c));
    }

    [Fact]
    public async Task The_untied_evidences_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var rows = await global::Zed.Core.Assessment.CheckpointAnswers.LoadUntiedEvidencesAsync(db, "NOBODY", "Silver", "dbo",
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default);
        Assert.Empty(rows);
        // The statement itself runs (LoadUntiedEvidencesAsync logs and answers empty on an error).
        await db.QuerySqlAsync<global::Zed.Core.Assessment.CheckpointAnswers.EvidenceRow>(global::Zed.Core.Assessment.CheckpointAnswers.UntiedEvidenceSql("dbo"),
            new { ZedId = "NOBODY", Certification = "Silver", RequirementId = (long?)null });
    }

    [Fact]
    public async Task The_details_carry_the_case_totals_of_its_questionnaire()
    {
        // 2026-12-02: the app's "Assessment progress" before allocation ("0 of 56 requirements · 14 parameters").
        _status = 8;
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.CaseTotalsSql] = args =>
            FakeSql.Arg(args, "ZedId") == "ZEDMSME000001" && FakeSql.Arg(args, "Level") == "Silver" ? [new { Parameters = 14, Requirements = 56 }] : [];
        var e = await Login(Password);
        Assert.Equal(14, e.GetProperty("caseParameters").GetInt32());
        Assert.Equal(56, e.GetProperty("caseRequirements").GetInt32());
    }

    [Fact]
    public async Task The_case_totals_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var row = Assert.Single(await db.QuerySqlAsync<Zed.Main.MobileApi.Controllers.SAController.CaseTotalsRow>(
            Zed.Main.MobileApi.Controllers.SAController.CaseTotalsSql, new { ZedId = "NOBODY", Level = "Silver" }));
        Assert.Equal(0, row.Parameters);
    }

    [Fact]
    public async Task The_parameters_carry_the_number_they_are_shown_as_and_come_in_that_order()
    {
        // 2026-12-03 (migration 0126): the sector-specific Leadership parameter coded 26 is shown as 1, before parameter 2; the
        // app shows that number on the parameter band and posts the code back.
        _meeting = false;
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.AllocatedSectionsSql] = _ =>
            [new { SectionId = 1, SectionName = "Safety", SectionCode = "2", IsAssessmentExcempted = "No", AssessorId = "ZEDAS0002" },
             new { SectionId = 2, SectionName = "Leadership", SectionCode = "26", IsAssessmentExcempted = "No", AssessorId = (string?)null }];
        _t.Fake.Queries[global::Zed.Core.Assessment.ParameterNumbers.Sql("dbo")] = args =>
            FakeSql.Arg(args, "SectionType") == "Silver" ? [new { SectionCode = "26", ShownAs = "1" }] : [];
        var e = await Login(Password);
        var all = e.GetProperty("inputParameters");
        Assert.Equal(["26", "2"], all.EnumerateArray().Select(p => p.GetProperty("parameterCode").GetString()));
        Assert.Equal("1", all[0].GetProperty("shownAs").GetString());
        Assert.False(all[1].TryGetProperty("shownAs", out _));
        // A parameter without a number: no field (older apps never see it).
        Assert.All(e.GetProperty("allottedParameters").EnumerateArray(), p => Assert.False(p.TryGetProperty("shownAs", out _)));
    }

    [Fact]
    public async Task Without_any_shown_as_number_the_parameters_still_come_in_code_order()
    {
        // 2026-12-18 (Admin review): code 3 added after 4 and 7 existed came last (the procedures' creation order); the web shows 3, 4, 7.
        _meeting = false;
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.AllocatedSectionsSql] = _ =>
            [new { SectionId = 1, SectionName = "Safety", SectionCode = "4", IsAssessmentExcempted = "No", AssessorId = "ZEDAS0002" },
             new { SectionId = 2, SectionName = "Quality", SectionCode = "7", IsAssessmentExcempted = "No", AssessorId = "ZEDAS0002" },
             new { SectionId = 3, SectionName = "Leadership", SectionCode = "3", IsAssessmentExcempted = "No", AssessorId = "ZEDAS0002" }];
        var e = await Login(Password);
        Assert.Equal(["3", "4", "7"], e.GetProperty("inputParameters").EnumerateArray().Select(p => p.GetProperty("parameterCode").GetString()));
    }

    [Fact]
    public async Task Before_the_opening_meeting_the_lead_gets_every_parameter_with_its_assessor()
    {
        // 2026-12-02: re-allocation before the opening meeting; the app preloads the current assignees.
        _meeting = false;
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.AllocatedSectionsSql] = _ =>
            [new { SectionId = 1, SectionName = "Leadership", SectionCode = "A1", IsAssessmentExcempted = "No", AssessorId = "ZEDAS0002" },
             new { SectionId = 2, SectionName = "Safety", SectionCode = "B2", IsAssessmentExcempted = "Yes", AssessorId = (string?)null }];
        var e = await Login(Password);
        Assert.Equal(JsonValueKind.Array, e.GetProperty("allottedParameters").ValueKind);
        var all = e.GetProperty("inputParameters");
        Assert.Equal(2, all.GetArrayLength());
        Assert.Equal("ZEDAS0002", all[0].GetProperty("assigneeId").GetString());
        Assert.Equal("Co", all[0].GetProperty("assigneeName").GetString());
        Assert.True(all[1].GetProperty("isExcemptedFromSa").GetBoolean());
        Assert.Equal(JsonValueKind.Null, all[1].GetProperty("assigneeId").ValueKind);

        // After the opening meeting, or for a co-assessor: none.
        _meeting = true;
        Assert.Equal(JsonValueKind.Null, (await Login(Password)).GetProperty("inputParameters").ValueKind);
        _meeting = false;
        _userType = 2;
        Assert.Equal(JsonValueKind.Null, (await Login(Password)).GetProperty("inputParameters").ValueKind);
    }

    [Fact]
    public async Task After_the_opening_meeting_the_details_carry_its_participants()
    {
        // 2026-12-02: the closing meeting starts from them, also on a phone that no longer has them.
        _t.Fake.Queries[Zed.Main.MobileApi.Controllers.SAController.OpenMeetingParticipantsSql] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001"
            ? [new { Name = "Lead", Designation = "Lead Assessor" }, new { Name = "Unit Head ", Designation = "Director" }]
            : [];
        var people = (await Login(Password)).GetProperty("openMeetingParticipants");
        Assert.Equal(["Lead", "Unit Head"], people.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal("Director", people[1].GetProperty("designation").GetString());
        _meeting = false;
        Assert.Equal(JsonValueKind.Null, (await Login(Password)).GetProperty("openMeetingParticipants").ValueKind);
    }

    [Fact]
    public void The_opening_meeting_participants_are_found_without_a_RefId()
    {
        // 2026-12-25: SP_SA_APP_INSERT_OPEN_MEETING gets no RefId from the app, so both rows hold NULL, which "=" never matches.
        Assert.Contains("P.RefId IS NULL AND M.RefId IS NULL", Zed.Main.MobileApi.Controllers.SAController.OpenMeetingParticipantsSql);
        Assert.Contains("M.MeetCertId IS NULL", Zed.Main.MobileApi.Controllers.SAController.OpenMeetingParticipantsSql);
    }

    [Fact]
    public async Task The_opening_meeting_participants_read_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        Assert.Empty(await db.QuerySqlAsync<Zed.Main.MobileApi.Controllers.SAController.MeetingPersonRow>(
            Zed.Main.MobileApi.Controllers.SAController.OpenMeetingParticipantsSql, new { ZedId = "NOBODY", Level = "Silver" }));
    }

    [Fact]
    public async Task The_allocated_sections_read_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        Assert.Empty(await db.QuerySqlAsync<Zed.Main.MobileApi.Controllers.SAController.AllocatedSectionRow>(
            Zed.Main.MobileApi.Controllers.SAController.AllocatedSectionsSql, new { ZedId = "NOBODY", Level = "Silver" }));
    }

    [Fact]
    public async Task Before_allotment_the_lead_gets_input_parameters()
    {
        _status = 8;
        var e = await Login(Password);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("allottedParameters").ValueKind);
        var p = e.GetProperty("inputParameters")[0];
        Assert.Equal("1", p.GetProperty("parameterId").GetString());
        Assert.True(p.GetProperty("isExcemptedFromSa").GetBoolean());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("assigneeId").ValueKind);
    }

    [Fact]
    public async Task Wrong_password_gets_the_old_text_in_the_full_shape()
    {
        var e = await Login("nope");
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal("Invalid credetials.", e.GetProperty("errorMessage").GetString());
        Assert.Equal(0, e.GetProperty("userType").GetInt32());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("companyProfile").ValueKind);
    }

    [Fact]
    public async Task The_procedures_master_password_is_refused()
    {
        var e = await Login("MASTER");
        Assert.Equal("Invalid credetials.", e.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.Devices.Known);
    }

    [Fact]
    public async Task A_user_row_with_another_role_is_refused()
    {
        _role = "5";
        Assert.Equal("Invalid credetials.", (await Login(Password)).GetProperty("errorMessage").GetString());
    }

    [Fact]
    public async Task Five_failures_lock_the_assessor()
    {
        for (var i = 0; i < 5; i++) await Login("nope");
        var e = await Login(Password);
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Contains("Too many failed attempts", e.GetProperty("errorMessage").GetString());
    }

    [Fact]
    public async Task A_unit_the_assessor_is_not_allotted_to_gets_the_old_message()
    {
        var e = await Login(Password, "ZEDMSME000099");
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal("Site Assessment data not yet allocated for the ZEDID: ZEDMSME000099", e.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.Devices.Known);
    }

    /// <summary>Rule 66 (the user, 2026-12-30: "fine. No change is required."): a remote assessment is filled in on the web only, an onsite one opens.</summary>
    [Theory]
    [InlineData("Remote Assessment", false)]
    [InlineData(" remote assessment ", false)]
    [InlineData("Onsite Assessment", true)]
    [InlineData(null, true)]
    public async Task A_remote_assessment_does_not_open_in_the_app(string? mode, bool opens)
    {
        _t.Fake.Queries["SELECT TOP 1 ModeOfAssessment FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification;"] =
            _ => [new { ModeOfAssessment = mode }];
        var e = await Login(Password);
        Assert.Equal(opens ? "1" : "0", e.GetProperty("status").GetString());
        if (opens) return;
        Assert.Equal("This assessment is held remotely: please fill it in on the ZED web portal (Remote Assessments). ZED ID: ZEDMSME000001", e.GetProperty("errorMessage").GetString());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("allottedParameters").ValueKind);
    }

    [Fact]
    public async Task A_closed_assessment_gets_the_old_message()
    {
        _status = 13;
        var e = await Login(Password);
        Assert.Equal("SA Closing Meeting Submitted, hence SA is deemed completed for the ZEDID: ZEDMSME000001", e.GetProperty("errorMessage").GetString());
    }

    [Fact]
    public async Task Old_app_versions_are_told_to_update_when_the_check_is_on()
    {
        _t.Settings["Mobile:CheckSaVersion"] = "true";
        _t.Settings["Mobile:SaVersion"] = "2.0";
        var e = await Login(Password);
        Assert.Equal("2", e.GetProperty("status").GetString());
        Assert.Equal("Download new app from store.", e.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.CallsTo("SP_APP_SA_CHECK_LOGIN"));
    }
    [Fact]
    public async Task Sa_login_records_a_hash_under_Dual()
    {
        var passwords = new global::Zed.TestSupport.FakePasswords().Attach(_t.Fake.Procs);
        AssertOkStatus(await Login(Password));
        Assert.True(passwords.HashMatches("ZEDAS0001", Password));
    }

    [Fact]
    public async Task Sa_login_under_Migrate_moves_an_account_without_a_hash_and_then_needs_the_hash()
    {
        var passwords = new global::Zed.TestSupport.FakePasswords().Attach(_t.Fake.Procs);
        _t.Settings[global::Zed.Core.Security.PasswordStore.Setting] = "Migrate";
        passwords.Add("ZEDAS0001", "3", Password);
        AssertOkStatus(await Login(Password));
        var write = Assert.Single(passwords.Writes);
        Assert.True(global::Zed.Core.Security.PasswordStore.IsReplacement(write.Replace));
        Assert.True(passwords.HashMatches("ZEDAS0001", Password));
        // The master value the procedure accepts is no longer sent to it.
        Assert.Equal("0", (await Login("MASTER")).GetProperty("status").GetString());
        Assert.Equal(global::Zed.Core.Security.PasswordStore.RefusedValue, FakeSql.Arg(_t.Fake.Calls.Last(c => c.Name == "SP_APP_SA_CHECK_LOGIN").Args, "Password"));
    }

    private static void AssertOkStatus(JsonElement e) => Assert.Equal("1", e.GetProperty("status").GetString());
}
