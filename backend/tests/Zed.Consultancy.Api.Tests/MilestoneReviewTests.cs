using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Core.Assessment;
using Zed.Core.Security;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Consultancy.Api.Tests;

/// <summary>The handholding milestone page and its decisions (Consultancy/Milestones) against fakes of the ZED_CONSULTANT procedures.</summary>
public sealed class MilestoneReviewTests : IDisposable
{
    private static readonly string[] CoTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.CoQcKind.Defaults.Select(i => i.Id)];
    private static readonly string[] ConsultantTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.ConsultantSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000836";
    private const string Base = "/api/consultancy/milestones/ZEDMSME000836/Silver";
    private const string Lead = "ZEDCC0015";
    private const string CoConsultant = "ZEDCC1019";
    /// <summary>A prefix of the co-consultant's id: the old LIKE match let it in (#93).</summary>
    private const string Prefix = "ZEDCC101";
    private const string Co = "ZEDCO0001";

    private readonly TestHost _host = new();
    private readonly MilestoneFakeDocuments _docs = new();
    private readonly WebApplicationFactory<Program> _app;

    private int _status = 13;
    private int _milestone = 1;
    private int? _coSubmitted;
    private int? _otherCoSubmitted = 1;
    /// <summary>2026-12-04: the counts of MilestoneCompleteness.FactsSql (every section done by default).</summary>
    private int _facts = 1;

    public MilestoneReviewTests()
    {
        _app = MilestoneTestHost.With(_host, _docs);
        var q = _host.Sql.Queries;
        q[MilestoneContext.RecordSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver"
            ? [new { Id = 7L, ZedId = Zed, Certification = "Silver", CertificationStatus = _status, NcCount = _milestone,
                CertificationBodyUserId = Co, SiteAssessorId = Lead, CoAssessorId = CoConsultant + ",ZEDCC2000", TechExpert = "ZEDTE01" }]
            : [];
        q[MilestoneContext.CoConsultantsSql] = _ =>
            [new { CoAssessorId = CoConsultant, WebFinalSubmitStatus = _coSubmitted, Id = 71L }, new { CoAssessorId = "ZEDCC2000", WebFinalSubmitStatus = _otherCoSubmitted, Id = 72L }];
        q[MilestoneContext.OwnSectionsSql] = args => FakeSql.Arg(args, "UserId") == CoConsultant ? [new { SectionCode = "2" }] : [];
        q[MilestoneContext.AllottedConsultantsSql] = _ => [new { AssessorId = Lead }, new { AssessorId = CoConsultant }, new { AssessorId = "ZEDCC2000" }];
        // Requirement 11 is in section 1, 12 in section 2 (the co-consultant's); 13 belongs to another unit.
        q[MilestoneFields.RequirementSql] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] : FakeSql.Arg(args, "Id") switch
        {
            "11" => [new { Id = 11L, NcCount = 1, SectionCode = "1" }],
            "12" => [new { Id = 12L, NcCount = 1, SectionCode = "2" }],
            _ => [],
        };
        q[MilestoneFields.BulletSql] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] : FakeSql.Arg(args, "Id") switch
        {
            "501" => [new { Id = 501L, NcCount = 1, RequirementId = "11", ReqType = "BaselineDiagnostic" }],
            "502" => [new { Id = 502L, NcCount = 1, RequirementId = "12", ReqType = "TechnologyIntervention" }],
            _ => [],
        };
        q[MilestoneFields.TrainingSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Id") == "31"
            ? [new { Id = 31L, NcCount = 1, TrainingType = "ZedTraining", AssessorId = Lead }] : [];
        // Meeting 1 is milestone 1's opening meeting, 2 its closing meeting, 3 an opening meeting of milestone 2.
        q[MilestoneFields.MeetingSql] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] : FakeSql.Arg(args, "Id") switch
        {
            "1" => [new { Id = 1L, NcCount = 1, MeetingType = "Open Meeting" }],
            "2" => [new { Id = 2L, NcCount = 1, MeetingType = "Close Meeting" }],
            "3" => [new { Id = 3L, NcCount = 2, MeetingType = "Open Meeting" }],
            _ => [],
        };

        // The consultant's final comments of milestone 1 (AssessorComments row 61).
        q[MilestoneFields.FinalCommentsSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "NcCount") == "1"
            ? [new { Id = 61L, NcCount = 1 }] : [];

        // 2026-11-21: the attendance is read from ConsultantDailyAttendance and paired in the portal (MilestoneAttendance).
        q[MilestoneAttendance.Sql] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] :
            [new { ConsultantId = Lead, MileStoneNo = "1", AttendanceType = "LOGIN", Stamp = "Nov 17, 2026 9:00 AM", PhotoId = "77" }];
        // 2026-12-04: a complete milestone for the web final submit (MilestoneCompleteness): every count, the user's own plan rows
        // answered with their bullets, every site tour section's minimum of photos.
        q[MilestoneCompleteness.FactsSql] = _ =>
            [new { PunchIns = _facts, PunchOuts = _facts, SiteExterior = _facts, SiteInterior = _facts, OpenMeetings = _facts, CloseMeetings = _facts,
                AppFinalSubmits = _facts, ZedTrainings = _facts, HandholdingTrainings = _facts, BasicInformation = _facts, OwnerVideos = _facts, OwnerPhotos = _facts }];
        q[MilestoneCompleteness.RequirementsSql] = args => FakeSql.Arg(args, "UserId") switch
        {
            Lead => [new { Id = 11L, SectionCode = "1", RequirementCode = "1", SaConformance = "Yes", EstimatedTimeInDays = "5", Intervention = "why",
                IsProposedActivityCompleted = "Yes", IsProposedActivityCompleted2 = "Yes" }],
            CoConsultant => [new { Id = 12L, SectionCode = "2", RequirementCode = "1", SaConformance = "Yes", EstimatedTimeInDays = "5", Intervention = "why",
                IsProposedActivityCompleted = "Yes", IsProposedActivityCompleted2 = "Yes" }],
            _ => [],
        };
        q[MilestoneCompleteness.BulletsSql] = _ => new[] { "11", "12" }.SelectMany(id => new object[]
        {
            new { RequirementId = id, ReqType = "HandholdingActionPlan", Total = 1 }, new { RequirementId = id, ReqType = "TechnologyIntervention", Total = 1 },
        });
        q[MilestoneCompleteness.TourPhotosSql] = _ => SiteTourSections.Defaults.SelectMany((s, i) =>
            Enumerable.Range(0, s.Min).Select(n => (object)new { PhotoId = $"T{i}_{n}", Name = $"{i + 1}. {s.Title}" }));
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Silver", NcCount = 1, CertificationStatus = _status, PUnitName = "ACME", Password = "secret", BdsFromDate = "May 1, 2025", CoAssessorName = "CO-CONSULTANT", LastestCertification = "Bronze" }],
            [], [],
            [new { Id = 41L, SectionCode = "1", SectionName = "Leadership", NcCount = 1 }, new { Id = 42L, SectionCode = "2", SectionName = "Quality", NcCount = 1 }],
            [new { Id = 11L, SectionCode = "1", RequirementCode = "1", RequirementId = "101", BaselineRemarks = "old", ProgressReviewRemarks2 = (string?)null },
             new { Id = 12L, SectionCode = "2", RequirementCode = "1", RequirementId = "102", BaselineRemarks = "b" }],
            [], [], [], [],
            [new { SaLatitude = "28.6", SaLongitude = "77.2", Latitude = "1" }],
            [], [], [], [], [], [], [], [], [], [],
            [new { ConsultantId = Lead, MileStoneNo = 1, LoginPhotoId1 = "77", LoginPhotoId = "https://loginzed.msme.gov.in/consultancymobileapi/Attendance/" + Zed + "/Silver/77.jpg" }],
            [new { ConsultantId = Lead, AssessorType = "Consultant" }]);
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ => FakeSql.Sets(
            [], [new { Id = 1L, NcCount = 1, Comments = "open" }], [new { Name = "Owner", Designation = "MD", NcCount = 1, MobileNo = "999" }], [], [],
            [new { Id = 5L, NcCount = 1, name = "Opening Meeting Photo", src = "https://loginzed.msme.gov.in/consultancymobileapi/SaPhotos/" + Zed + "/Silver/Opening Meeting Photo_1.jpg" }],
            [new { Id = 6L, src = "https://loginzed.msme.gov.in/consultancymobileapi/SaPhotos/ZEDMSME999999/Silver/SiteTour/1.jpg" }],
            [], [], [], [], [], [],
            [new { Id = 31L, TrainingType = "ZedTraining", TrainingTopic = "ZED", Remarks = "r", NcCount = 1, AssessorId = Lead }],
            [], [], [],
            [new { NcCount = 1, TurnOver = "10" }],
            [new { Id = 501L, RequirementId = "11", ReqType = "BaselineDiagnostic", BulletPoints = "gap", NcCount = 1 },
             new { Id = 502L, RequirementId = "12", ReqType = "TechnologyIntervention", BulletPoints = "tech", NcCount = 1 },
             new { Id = 999999999L, RequirementId = "11", ReqType = "HandholdingActionPlan", BulletPoints = (string?)null, NcCount = 1 }],
            [new { SectionCode = "1", AllotedAssessorId = Lead, AllotedAssessorName = "LEAD", NcCount = 1, AssessorRank = "Lead Consultant" }]);
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        _host.Sql.Procs["SP_RA_GET_CERTIFICATE_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Udyam Enterprise Ltd", EstablishmentName = "Udyam Enterprise Ltd", PUnitName = "Acme <Castings>", NcCount = _milestone, MobileNo = "9" }]);
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private Task<HttpClient> As(string user, UserRole role = UserRole.DesktopAssessor, string[]? subRoles = null) =>
        MilestoneTestHost.SignInAsync(_app, user, role, subRoles);

    private IEnumerable<object?> CallsTo(string name) => _host.Sql.Calls.Where(c => c.Name == name).Select(c => c.Args);

    private static readonly string[] Writes =
    [
        "SP_ASSESSMENT_RA_FINAL_SUBMIT", "SP_MONITORING_RA_FINAL_SUBMIT", "SP_MONITORING_SEND_BACK_TO_ASSESSOR", "SP_MONITORING_REJECT_FINAL_SUBMIT",
        "SP_MONITORING_REJECT_CERTIFICATION", "SP_CONSULTANCY_INSERT_BULLETS", "SP_CONSULTANCY_UPDATE_COLUMN_VALUE",
        "SP_MONITORING_RA_UPDATE_AGENCY_REMARKS",
    ];

    /// <summary>An answer UPDATE (not the edit lease's claim, 2026-12-04).</summary>
    private static bool IsUpdate(string sql) =>
        sql.StartsWith("UPDATE ", StringComparison.Ordinal) && !sql.Contains("EditLease", StringComparison.Ordinal);

    private bool NothingWritten() =>
        !_host.Sql.Calls.Any(c => Writes.Contains(c.Name) || IsUpdate(c.Name));

    // ------------------------------------------------------------------ page

    [Fact]
    public async Task The_existing_level_is_the_units_certificate_when_the_round_started()
    {
        // 2026-12-17 (the user: "Fix this"): ZED_CONSULTANT's LastestCertification is written once (Bronze) and the unit has since
        // been Silver certified; the round's rows keep the level it was paid at (HandholdingExistingLevel), as on the reports.
        _host.Sql.Queries[global::Zed.Portal.Features.Documents.HandholdingExistingLevel.Sql] = _ => [new { CertificationLevel = "Silver" }];
        var json = await (await As(Lead)).GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal("Silver", json.GetProperty("milestones")[0].GetProperty("LastestCertification").GetString());
        var read = _host.Sql.Calls.Last(c => c.Name == global::Zed.Portal.Features.Documents.HandholdingExistingLevel.Sql);
        Assert.Equal(("ZEDMSME000836", "Silver"), (FakeSql.Arg(read.Args, "ZedId"), FakeSql.Arg(read.Args, "Level")));
    }

    [Fact]
    public async Task The_lead_consultant_gets_the_milestone_page_with_only_shown_columns()
    {
        var client = await As(Lead);
        var res = await client.GetAsync(Base);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret", body);
        Assert.DoesNotContain("999", body.Replace("999999", "")); // participant mobile numbers are not sent
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal(1, json.GetProperty("milestone").GetInt32());
        Assert.Equal("Lead", json.GetProperty("party").GetString());
        // The "add more" placeholder rows of the procedure are not bullets.
        Assert.Equal(2, json.GetProperty("bullets").GetArrayLength());
        Assert.True(json.GetProperty("permissions").GetProperty("canEdit").GetBoolean());
        var fields = json.GetProperty("permissions").GetProperty("editableFields").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("BaselineRemarks", fields);
        Assert.DoesNotContain("ProgressReviewRemarks", fields);
        // Photos are served by the API; a photo of another unit's folder is not.
        Assert.StartsWith("/api/consultancy/milestones/ZEDMSME000836/Silver/files/consultancymobileapi/Attendance/",
            json.GetProperty("attendance")[0].GetProperty("LoginPhotoUrl").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("siteTour")[0].GetProperty("url").ValueKind);
        // The overview: the co-consultant's name and the consultants' location (the unit's ZED location set is absent here).
        Assert.Equal("CO-CONSULTANT", json.GetProperty("milestones")[0].GetProperty("CoAssessorName").GetString());
        // 2026-12-17: no level kept on the round's rows: the unit's level as the procedure gives it.
        Assert.Equal("Bronze", json.GetProperty("milestones")[0].GetProperty("LastestCertification").GetString());
        var location = json.GetProperty("locations")[0];
        Assert.Equal("28.6", location.GetProperty("SaLatitude").GetString());
        Assert.False(location.TryGetProperty("Latitude", out _));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("zedLocation").ValueKind);
        // The lead edits the opening meeting's remarks of the current milestone.
        Assert.True(json.GetProperty("openMeetings")[0].GetProperty("editable").GetBoolean());

        // The procedures get the milestone (DA: @Milestone, SA: @MileStone, as declared in ZED_CONSULTANT).
        Assert.Equal("1", FakeSql.Arg(CallsTo("SP_ASSESSMENT_DA_DETAILS").Single(), "Milestone"));
        Assert.Equal("1", FakeSql.Arg(CallsTo("SP_ASSESSMENT_SA_DETAILS").Single(), "MileStone"));
        Assert.Equal(Lead, FakeSql.Arg(CallsTo("SP_ASSESSMENT_SA_DETAILS").Single(), "UserId"));
    }

    [Fact]
    public async Task The_site_tour_tab_gets_each_section_with_its_photos_of_milestones_1_and_3()
    {
        // 2026-12-01 (approved): the unit's sections (Admin defaults here) in order, with the ids of the photos filed under each;
        // every photo carries its milestone, where and when it was taken and the consultant's name.
        var procs = _host.Sql.Procs;
        var sa = procs["SP_ASSESSMENT_SA_DETAILS"];
        procs["SP_ASSESSMENT_SA_DETAILS"] = args =>
        {
            var sets = sa(args);
            var tour = new List<IDictionary<string, object?>>
            {
                new Dictionary<string, object?> { ["Id"] = 21L, ["NcCount"] = 1, ["name"] = "1. Unit Entrance & Signage - gate", ["AssessorId"] = Lead,
                    ["Latitude"] = "28.61", ["Longitude"] = "77.20", ["TimeStamp"] = "Nov 17, 2026 9:05 AM", ["PhotoPath"] = "x" },
                new Dictionary<string, object?> { ["Id"] = 22L, ["NcCount"] = 3, ["name"] = "1. Unit Entrance & Signage", ["AssessorId"] = CoConsultant },
                new Dictionary<string, object?> { ["Id"] = 23L, ["NcCount"] = 3, ["name"] = "3. Production / Machine Shop - CNC", ["AssessorId"] = Lead },
                new Dictionary<string, object?> { ["Id"] = 24L, ["NcCount"] = 1, ["name"] = "old app photo", ["AssessorId"] = Lead },
            };
            var list = Enumerable.Range(0, sets.Count).Select(i => i == 6 ? tour : sets[i]).ToList();
            return new global::Zed.Core.Data.ResultSets(list);
        };
        _host.Sql.Queries[MilestoneAttendance.NamesSql] = _ => [new { UserId = Lead, UserName = "Lead Consultant" }];

        var json = await (await As(Lead)).GetFromJsonAsync<JsonElement>(Base);
        var sections = json.GetProperty("siteTourSections").EnumerateArray().ToList();
        Assert.Equal(SiteTourSections.Defaults.Select(s => s.Id), sections.Select(s => s.GetProperty("id").GetString()));
        Assert.Equal(1, sections[0].GetProperty("number").GetInt32());
        Assert.Equal("Gate, unit name board, premises", sections[0].GetProperty("hint").GetString());
        Assert.Equal(2, sections[0].GetProperty("max").GetInt32());
        Assert.Equal([21L, 22L], sections[0].GetProperty("photoIds").EnumerateArray().Select(e => e.GetInt64()));
        Assert.Equal([23L], sections[2].GetProperty("photoIds").EnumerateArray().Select(e => e.GetInt64()));
        Assert.Equal(0, sections[0].GetProperty("levels").GetArrayLength());

        var photos = json.GetProperty("siteTour").EnumerateArray().ToList();
        Assert.Equal(4, photos.Count);
        Assert.Equal(1, photos[0].GetProperty("ncCount").GetInt32());
        Assert.Equal(3, photos[1].GetProperty("ncCount").GetInt32());
        Assert.Equal("28.61", photos[0].GetProperty("latitude").GetString());
        Assert.Equal("Nov 17, 2026 9:05 AM", photos[0].GetProperty("takenAt").GetString());
        Assert.Equal("Lead Consultant", photos[0].GetProperty("assessorName").GetString());
        Assert.Equal(JsonValueKind.Null, photos[1].GetProperty("assessorName").ValueKind);
    }

    [Fact]
    public async Task A_consultant_whose_id_only_prefixes_a_co_consultant_gets_nothing()
    {
        var client = await As(Prefix);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_DA_DETAILS"));
        Assert.True(NothingWritten());
    }

    [Fact]
    public async Task Another_CO_and_unknown_units_get_404_and_bad_input_400()
    {
        var other = await As("ZEDCO0002", UserRole.Agency);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base)).StatusCode);
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync("/api/consultancy/milestones/ZEDMSME000999/Silver")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/consultancy/milestones/ZEDMSME000836/Bronze")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/consultancy/milestones/ZED'1/Silver")).StatusCode);
    }

    [Fact]
    public async Task The_master_admin_reads_but_cannot_decide_or_edit()
    {
        _status = 15;
        var admin = await As("MADMIN", UserRole.MasterAdmin);
        var res = await admin.GetFromJsonAsync<JsonElement>(Base);
        Assert.False(res.GetProperty("permissions").GetProperty("canEdit").GetBoolean());
        Assert.False(res.GetProperty("permissions").GetProperty("canCoFinalSubmit").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        Assert.True(NothingWritten());
    }

    // ------------------------------------------------------------------ edits

    /// <summary>2026-12-30 (rule 57): Hindi letters are refused in every text the consultant types; nothing is saved.</summary>
    [Fact]
    public async Task Hindi_letters_are_refused_in_the_consultants_texts()
    {
        const string hindi = "\u092e\u0947\u0930\u093e \u0928\u093e\u092e";
        var lead = await As(Lead);
        foreach (var (path, body) in new (string, object)[]
        {
            ("/requirements/11", new { field = "BaselineRemarks", value = hindi }),
            ("/bullets", new { requirementId = 11, reqType = "BaselineDiagnostic", text = hindi }),
            ("/requirements/11/checkpoints", new { answers = new[] { new { id = 801, answer = "No", remarks = hindi } } }),
            ("/trainings/31/remarks", new { remarks = hindi }),
            ("/meetings/1/remarks", new { remarks = hindi }),
            ("/consultant/final-submit", new { remarks = hindi, checklist = ConsultantTicks }),
        })
        {
            var r = await lead.PostAsJsonAsync(Base + path, body);
            Assert.True(r.StatusCode == HttpStatusCode.BadRequest, path + " " + r.StatusCode);
            Assert.Contains("Please use English letters", await r.ProblemTitle());
        }
        // The final comments of a milestone are edited by the Consultant Organisation.
        var co = await (await As(Co, UserRole.Agency)).PostAsJsonAsync(Base + "/final-comments", new { remarks = hindi });
        Assert.Contains("Please use English letters", await co.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => IsUpdate(c.Name));
    }

    [Fact]
    public async Task Requirement_edits_use_a_constant_statement_for_an_allow_listed_column()
    {
        var lead = await As(Lead);
        var res = await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "baselineremarks", value = "  New'; DROP TABLE Users;--  " });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var (sql, args) = _host.Sql.Calls.Single(c => IsUpdate(c.Name));
        Assert.Equal(MilestoneFields.Requirements["BaselineRemarks"].Sql, sql);
        Assert.Equal("New'; DROP TABLE Users;--", FakeSql.Arg(args, "Value"));
        Assert.Equal("11", FakeSql.Arg(args, "Id"));
        Assert.Equal(Zed, FakeSql.Arg(args, "ZedId"));

        foreach (var field in new[] { "Password", "CertificationStatus", "BaselineRemarks]=1--", "" })
            Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field, value = "x" })).StatusCode);
        // Progress review 1 belongs to milestone 2.
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "ProgressReviewRemarks", value = "x" })).StatusCode);
        // A requirement of another unit.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/requirements/13", new { field = "Intervention", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "EstimatedTimeInDays", value = new string('9', 51) })).StatusCode);
        // 2026-12-24: the estimated time is a whole number of days, as in the app.
        foreach (var value in new[] { "abc", "-5", "0", "1.5", "10 days", "10000" })
            Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "EstimatedTimeInDays", value })).StatusCode);
        Assert.Single(_host.Sql.Calls, c => IsUpdate(c.Name));
        Assert.Empty(CallsTo("SP_CONSULTANCY_UPDATE_COLUMN_VALUE"));
    }

    [Fact]
    public async Task Milestone_three_edits_progress_review_2_only()
    {
        _milestone = 3;
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "ProgressReviewRemarks2", value = "done" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/bullets", new { requirementId = 11, reqType = "BaselineDiagnostic", text = "x" })).StatusCode);
    }

    [Fact]
    public async Task A_co_consultant_edits_its_own_sections_until_its_final_submit()
    {
        var co = await As(CoConsultant);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/requirements/12", new { field = "Intervention", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/requirements/11", new { field = "Intervention", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.DeleteAsync(Base + "/bullets/501")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.DeleteAsync(Base + "/bullets/502")).StatusCode);
        // Trainings are the lead's.
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/trainings/31/remarks", new { remarks = "x" })).StatusCode);

        _coSubmitted = 1;
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/requirements/12", new { field = "Intervention", value = "y" })).StatusCode);
        Assert.Equal(2, _host.Sql.Calls.Count(c => IsUpdate(c.Name)));
    }

    [Fact]
    public async Task The_baseline_checkpoints_add_their_actions_to_the_action_plan_once()
    {
        var q = _host.Sql.Queries;
        q[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy\nDisplay it" },
               new { RequirementRowId = 11L, Id = 802L, OptionCode = "2", OptionName = "Staff know it", ActionsNeeded = "Train the staff" }]
            : [];
        q[CheckpointAnswers.EvidenceSql(HandholdingCheckpoints.Master)] = _ =>
            [new { RequirementRowId = 11L, Id = 91L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = false, IsVerified = (string?)null }];
        var photos = 0;
        q[MilestoneReviewController.PhotoCountSql] = _ => [new { Total = photos }];
        q[MilestoneReviewController.ActionPlanSql] = _ => [new { BulletPoints = "Display it" }];

        var lead = await As(Lead);
        var page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal("Baseline", page.GetProperty("checkpointStage").GetString());
        Assert.Equal(2, page.GetProperty("checkpoints").GetArrayLength());

        // A Yes on a checkpoint with mandatory evidence needs a photo on the parameter.
        var yes = await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 801, answer = "Yes" }, new { id = 802, answer = "Yes" } } });
        Assert.Contains("add a photo", await yes.ProblemTitle());
        photos = 1;
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 801, answer = "Yes" }, new { id = 802, answer = "Yes" } } })).StatusCode);
        Assert.Empty(CallsTo("SP_CONSULTANCY_INSERT_BULLETS"));
        // 2026-12-26: the requirement's result follows the answers given on the page.
        Assert.Equal("Yes", FakeSql.Arg(CallsTo(HandholdingCheckpoints.ConformanceSql).Single(), "Conformance"));

        var r = await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints", new
        {
            answers = new object[]
            {
                new { id = 801, answer = "No", actions = new[] { "Write the policy", "Display it" } },
                new { id = 802, answer = "Partial", actions = new[] { "Train the staff" } },
            },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("2 actions added", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        // "Display it" is already in the plan.
        Assert.Equal(["Write the policy", "Train the staff"], CallsTo("SP_CONSULTANCY_INSERT_BULLETS").Select(a => FakeSql.Arg(a, "BulletPoints")));
        Assert.All(CallsTo("SP_CONSULTANCY_INSERT_BULLETS"), a => Assert.Equal("HandholdingActionPlan", FakeSql.Arg(a, "ReqType")));
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains(CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Baseline, 1)) && FakeSql.Arg(c.Args, "Id1") == "802");
        // A No and a Partial: Partial, so the action plan and the technology intervention are asked at the final submit.
        Assert.Equal("Partial", FakeSql.Arg(CallsTo(HandholdingCheckpoints.ConformanceSql).Last(), "Conformance"));
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));

        // 2026-12-14 (the user: "In milestone 2 and 3 ... Keep only each proposed activity completed section. The above yes partial no
        // is not required."): the progress reviews answer no checkpoints, on the page or in the app; nor do later milestones.
        Assert.Equal(2, CallsTo("SP_CONSULTANCY_INSERT_BULLETS").Count());
        var calls = _host.Sql.Calls.Count;
        foreach (var m in new[] { 2, 3 })
        {
            _milestone = m;
            Assert.Null((await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("checkpointStage").GetString());
            var review = await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
                new { answers = new object[] { new { id = 801, answer = "Partial" }, new { id = 802, answer = "Yes" } } });
            Assert.Equal(HttpStatusCode.Forbidden, review.StatusCode);
            // 2026-12-15: they are answered in the ZED Consultant app (with their actionable items), not on the page.
            Assert.Contains("answered in the ZED Consultant app", await review.Content.ReadAsStringAsync());
        }
        Assert.DoesNotContain(_host.Sql.Calls.Skip(calls), c => c.Name.Contains("UPDATE dbo.MsmeOptions", StringComparison.Ordinal));
        var direct = await HandholdingCheckpoints.SaveAsync(_host.Sql, Zed, "Silver", 2, 11,
            new CheckpointAnswers.SaveRequest([new(801, "Yes", null, null), new(802, "Yes", null, null)], null), Lead,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None, photoInRequest: true, fromWeb: true);
        Assert.Equal(HandholdingCheckpoints.ReviewAnswersRequirement, direct.Problem);
        // 2026-12-15 (approved design): the app's save (not from the web) answers them, with the completed items.
        var app = await HandholdingCheckpoints.SaveAsync(_host.Sql, Zed, "Silver", 2, 11,
            new CheckpointAnswers.SaveRequest([new(801, "Partial", null, null), new(802, "No", null, null)], null), Lead,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None, photoInRequest: true);
        Assert.Null(app.Problem);
        Assert.Contains(_host.Sql.Calls.Skip(calls), c => c.Name.Contains(CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Review1, 0), StringComparison.Ordinal));
        _milestone = 4;
        calls = _host.Sql.Calls.Count;
        Assert.NotEqual(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 801, answer = "Yes" }, new { id = 802, answer = "Yes" } } })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls.Skip(calls), c => c.Name.Contains("UPDATE dbo.MsmeOptions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Bullets_are_added_through_the_procedure_and_soft_deleted()
    {
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/bullets", new { requirementId = 11, reqType = "handholdingactionplan", text = " Plan A " })).StatusCode);
        var add = CallsTo("SP_CONSULTANCY_INSERT_BULLETS").Single();
        Assert.Equal("HandholdingActionPlan", FakeSql.Arg(add, "ReqType"));
        Assert.Equal("11", FakeSql.Arg(add, "RequirementId"));
        Assert.Equal("Plan A", FakeSql.Arg(add, "BulletPoints"));
        Assert.Equal(Lead, FakeSql.Arg(add, "UserId"));

        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/bullets", new { requirementId = 11, reqType = "Users", text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/bullets", new { requirementId = 13, reqType = "BaselineDiagnostic", text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/bullets", new { requirementId = 11, reqType = "BaselineDiagnostic", text = new string('x', 501) })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await lead.PutAsJsonAsync(Base + "/bullets/501", new { text = "gap 2" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.DeleteAsync(Base + "/bullets/501")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.DeleteAsync(Base + "/bullets/999999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.DeleteAsync(Base + "/bullets/503")).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == MilestoneFields.UpdateBulletSql && FakeSql.Arg(c.Args, "Value") == "gap 2");
        Assert.Single(_host.Sql.Calls, c => c.Name == MilestoneFields.DeleteBulletSql);
    }

    [Fact]
    public async Task Edits_follow_the_status_consultants_at_13_the_co_at_15()
    {
        var co = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        _status = 15;
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/trainings/31/remarks", new { remarks = "ok" })).StatusCode);
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "y" })).StatusCode);
        // A CO without the site verification sub-role does not review.
        var finOnly = await As(Co, UserRole.Agency, [SubRoles.FinancialVerification]);
        Assert.Equal(HttpStatusCode.Forbidden, (await finOnly.PostAsJsonAsync(Base + "/send-back", new { remarks = "x" })).StatusCode);
    }

    [Fact]
    public async Task Meeting_remarks_go_through_the_remarks_procedure_for_the_lead_and_the_co()
    {
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = " Opening done " })).StatusCode);
        var call = CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS").Single();
        Assert.Equal("Meetings", FakeSql.Arg(call, "TableName"));
        Assert.Equal("1", FakeSql.Arg(call, "Id"));
        Assert.Equal("Opening done", FakeSql.Arg(call, "Remarks"));
        Assert.Equal(Zed, FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call, "CertificationType"));

        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = new string('x', 2001) })).StatusCode);
        // Another milestone's meeting, another unit's meeting.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/meetings/3/remarks", new { remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/meetings/4/remarks", new { remarks = "x" })).StatusCode);
        // Co-consultants did not edit meetings.
        var coConsultant = await As(CoConsultant);
        Assert.Equal(HttpStatusCode.Forbidden, (await coConsultant.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = "x" })).StatusCode);
        // 2026-12-04: the meetings are the lead's; a co-consultant's page has none.
        var page = await coConsultant.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(0, page.GetProperty("openMeetings").GetArrayLength());
        Assert.Single(CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS"));
    }

    [Fact]
    public async Task The_closing_meeting_remarks_are_the_leads_at_13_and_the_cos_at_15()
    {
        _status = 9;
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = "open" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/meetings/2/remarks", new { remarks = "close" })).StatusCode);
        _status = 13;
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/meetings/2/remarks", new { remarks = "close" })).StatusCode);

        var co = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/meetings/2/remarks", new { remarks = "co" })).StatusCode);
        _status = 15;
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/meetings/2/remarks", new { remarks = "co" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = "late" })).StatusCode);
        var admin = await As("MADMIN", UserRole.MasterAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Base + "/meetings/1/remarks", new { remarks = "x" })).StatusCode);
        Assert.Equal(3, CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS").Count());
    }

    [Fact]
    public async Task The_co_edits_the_consultants_final_comments_at_15_only()
    {
        var co = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/final-comments", new { remarks = "x" })).StatusCode);
        Assert.False((await co.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canEditFinalComments").GetBoolean());

        _status = 15;
        Assert.True((await co.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canEditFinalComments").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await co.PostAsJsonAsync(Base + "/final-comments", new { remarks = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await co.PostAsJsonAsync(Base + "/final-comments", new { remarks = new string('x', 2001) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/final-comments", new { remarks = " Reviewed and corrected " })).StatusCode);
        var call = CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS").Single();
        Assert.Equal("AssessorComments", FakeSql.Arg(call, "TableName"));
        Assert.Equal("61", FakeSql.Arg(call, "Id"));
        Assert.Equal("Reviewed and corrected", FakeSql.Arg(call, "Remarks"));
        Assert.Equal(Zed, FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call, "CertificationType"));

        // Not the consultants', not the master admin's; nothing to edit when the milestone has no final comments.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As(Lead)).PostAsJsonAsync(Base + "/final-comments", new { remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("MADMIN", UserRole.MasterAdmin)).PostAsJsonAsync(Base + "/final-comments", new { remarks = "x" })).StatusCode);
        _milestone = 2;
        Assert.Equal(HttpStatusCode.NotFound, (await co.PostAsJsonAsync(Base + "/final-comments", new { remarks = "x" })).StatusCode);
        Assert.Single(CallsTo("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS"));
    }

    // ------------------------------------------------------------------ consultant final submit

    [Fact]
    public async Task Consultant_final_submit_runs_the_procedure_checks_with_the_user_id()
    {
        _coSubmitted = 1;   // 2026-12-04: the lead waits for every co-consultant's web final submit
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ =>
            FakeSql.Sets([new { AllowFinalSubmit = 0, ErrorMessage = "You may have missed one or more estimated time. Please review." }], [new { RaisedForNc = 0 }]);
        var lead = await As(Lead);
        var check = await (await lead.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        var res = await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "done", checklist = ConsultantTicks });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("estimated time", await res.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "Milestone done", checklist = ConsultantTicks })).StatusCode);
        var call = CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT").Single();
        Assert.Equal(Lead, FakeSql.Arg(call, "UserId"));
        Assert.Equal("Milestone done", FakeSql.Arg(call, "AssessorRemarks"));
        Assert.All(CallsTo("SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"), a => Assert.Equal(Lead, FakeSql.Arg(a, "UserId")));
    }

    /// <summary>2026-12-24 (the user: "Yes" to a mail when work waits for the organisation's check): the lead's submit mails the organisation.</summary>
    [Fact]
    public async Task The_leads_final_submit_mails_the_consultant_organisation()
    {
        _coSubmitted = 1;
        _host.Sql.Queries[MilestoneSendBack.ConsultantsSql] = args => FakeSql.Arg(args, "Ids") == Co ? [new { Email = "co@org.test", UserName = "Org One" }] : [];
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "Milestone done", checklist = ConsultantTicks })).StatusCode);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("co@org.test", mail.To);
        Assert.Contains("handholding milestone 1 submitted, waiting for your check - ", mail.Subject);
        Assert.Contains("Dear Org One", mail.HtmlBody);
        Assert.Contains("It is waiting for your quality check.", mail.HtmlBody);
    }

    [Fact]
    public async Task A_co_consultants_final_submit_mails_nobody()
    {
        _host.Sql.Queries[MilestoneSendBack.ConsultantsSql] = _ => [new { Email = "co@org.test", UserName = "Org One" }];
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        var co = await As(CoConsultant);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "My part", checklist = ConsultantTicks })).StatusCode);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Consultant_final_submit_is_refused_outside_status_13_and_after_the_co_consultants_own_submit()
    {
        var co = await As(CoConsultant);
        _coSubmitted = 1;
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "x" })).StatusCode);
        _coSubmitted = null;
        _status = 15;
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "x" })).StatusCode);
        var coOrg = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await coOrg.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "x" })).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"));
        Assert.True(NothingWritten());
    }

    [Fact]
    public async Task The_leads_final_submit_lists_every_missing_section_and_the_co_consultants_still_to_submit()
    {
        // 2026-12-04 (the user): every section of the milestone on the server, all listed; the co-consultants named.
        _facts = 0;
        _host.Sql.Queries[MilestoneCompleteness.RequirementsSql] = _ =>
            [new { Id = 11L, SectionCode = "1", RequirementCode = "1", SaConformance = (string?)null, EstimatedTimeInDays = "", Intervention = (string?)null },
             // 2026-12-17 (the user): the action plan, days, technology intervention and rationale only for Partial / No.
             new { Id = 12L, SectionCode = "1", RequirementCode = "2", SaConformance = (string?)"No", EstimatedTimeInDays = "", Intervention = (string?)null }];
        _host.Sql.Queries[MilestoneCompleteness.TourPhotosSql] = _ => [new { PhotoId = "T1", Name = "1. Unit Entrance & Signage" }];
        _host.Sql.Queries[MilestoneCompleteness.BulletsSql] = _ => [];
        _host.Sql.Queries[MilestoneAttendance.NamesSql] = _ => [new { UserId = CoConsultant, UserName = "Co One" }];
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ =>
            FakeSql.Sets([new { AllowFinalSubmit = 0, ErrorMessage = "Final Submit is not yet done by one of the Co-Assessors. Please check." }], [new { RaisedForNc = 0 }]);
        _otherCoSubmitted = 1;
        var lead = await As(Lead);

        var page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(["Co One (ZEDCC1019)"], page.GetProperty("pendingCoConsultants").EnumerateArray().Select(e => e.GetString()));

        var check = await (await lead.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        var missing = check.GetProperty("missing").EnumerateArray().Select(e => e.GetString()!).ToList();
        foreach (var part in new[] { "Attendance", "Site Photos", "Opening Meeting", "Site Tour", "Training on ZED", "Basic Information",
                     "Baseline Diagnostic Study: answer requirement 1.1", "planned activities for requirement 1.2", "estimated time", "rationale",
                     "Training on Handholding", "Closing Meeting", "Web final submit of the co-consultant: Co One (ZEDCC1019)" })
            Assert.Contains(missing, m => m.Contains(part, StringComparison.Ordinal));
        // The procedure's own refusal is named by the co-consultants' line, not repeated.
        Assert.DoesNotContain(missing, m => m.Contains("Co-Assessors", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, m => m.Contains("Owner Video", StringComparison.Ordinal) || m.Contains("Progress Review", StringComparison.Ordinal));
        Assert.Contains("\"Raw Material Inward & Store\" (0 of 2 photos)", check.GetProperty("message").GetString());

        var res = await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "done", checklist = ConsultantTicks });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("Co One (ZEDCC1019)", await res.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        // A co-consultant without parameters at the milestone does not hold the lead back (as SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT).
        _otherCoSubmitted = 0;
        _host.Sql.Queries[MilestoneContext.AllottedConsultantsSql] = _ => [new { AssessorId = Lead }, new { AssessorId = CoConsultant }];
        page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(["Co One (ZEDCC1019)"], page.GetProperty("pendingCoConsultants").EnumerateArray().Select(e => e.GetString()));

        // Milestone 3: progress review 2 and the owner video byte instead of the milestone 1 sections.
        _milestone = 3;
        missing = (await (await lead.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("missing").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Contains(missing, m => m.StartsWith("Progress Review 2: answer requirement 1.1", StringComparison.Ordinal));
        Assert.Contains(missing, m => m.StartsWith("Owner Video Byte", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, m => m.Contains("Training", StringComparison.Ordinal) || m.Contains("Baseline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_co_consultants_final_submit_needs_its_attendance_its_parameters_and_its_app_final_submission_only()
    {
        _facts = 0;
        _milestone = 2;
        var co = await As(CoConsultant);
        var check = await (await co.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        var missing = check.GetProperty("missing").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(2, missing.Count);
        Assert.StartsWith("Attendance: no punch-in of milestone 2", missing[0]);
        Assert.StartsWith("Final Submission of milestone 2 in the ZED Consultant app", missing[1]);
        Assert.All(CallsTo(MilestoneCompleteness.FactsSql), a => Assert.Equal(CoConsultant, FakeSql.Arg(a, "UserId")));

        // Its own parameter's progress review: 2026-12-14, "Is proposed activity completed" per requirement, not the checkpoints.
        _facts = 1;
        string? review1 = null;
        _host.Sql.Queries[MilestoneCompleteness.RequirementsSql] = _ =>
            [new { Id = 12L, SectionCode = "2", RequirementCode = "1", SaConformance = "No", EstimatedTimeInDays = "5", Intervention = "why",
                IsProposedActivityCompleted = review1, IsProposedActivityCompleted2 = (string?)null }];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = _ =>
            [new { RequirementRowId = 12L, Id = 901L, OptionCode = "1", OptionName = "a", HhAnswer = "Yes" },
             new { RequirementRowId = 12L, Id = 902L, OptionCode = "2", OptionName = "b", HhAnswer = "No", HhReview1 = "Yes" }];
        async Task<List<string>> Missing() => (await (await co.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("missing").EnumerateArray().Select(e => e.GetString()!).ToList();
        // A checkpoint answered Yes at review 1 does not answer the requirement any more.
        Assert.Equal(["Progress Review 1: answer requirement 2.1."], await Missing());
        review1 = "Partial";
        Assert.Empty(await Missing());
        // Review 2: asked again after a Partial (902 answered No at review 1 per checkpoint, before 2026-12-14); not asked after a
        // Yes at review 1, nor when every checkpoint was confirmed Yes before.
        _milestone = 3;
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = _ =>
            [new { RequirementRowId = 12L, Id = 901L, OptionCode = "1", OptionName = "a", HhAnswer = "Yes" },
             new { RequirementRowId = 12L, Id = 902L, OptionCode = "2", OptionName = "b", HhAnswer = "No", HhReview1 = "No" }];
        Assert.Equal(["Progress Review 2: answer requirement 2.1."], await Missing());
        review1 = "Yes";
        Assert.Empty(await Missing());
        review1 = null;
        _milestone = 2;
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = _ =>
            [new { RequirementRowId = 12L, Id = 901L, OptionCode = "1", OptionName = "a", HhAnswer = "Yes" },
             new { RequirementRowId = 12L, Id = 902L, OptionCode = "2", OptionName = "b", HhAnswer = "Yes" }];
        Assert.True((await (await co.PostAsync(Base + "/consultant/check", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task The_page_cannot_raise_the_consultant_apps_Partial_or_No_to_Yes()
    {
        // 2026-12-04 (the user, migration 0135): as the site assessment (SiteAppAnswers): an app Partial / No never becomes Yes
        // on the web; Partial and No swap; an app Yes can be lowered.
        var q = _host.Sql.Queries;
        q[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy", HhAnswer = "Partial" },
               new { RequirementRowId = 11L, Id = 802L, OptionCode = "2", OptionName = "Staff know it", ActionsNeeded = "Train the staff", HhAnswer = "Yes" }]
            : [];
        q[HandholdingAppAnswers.LoadSql(CheckpointAnswers.Stage.Baseline)] = _ => [new { Id = 801L, Answer = "Partial" }, new { Id = 802L, Answer = "Yes" }];
        q[MilestoneReviewController.PhotoCountSql] = _ => [new { Total = 1 }];
        var lead = await As(Lead);

        var page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal("Partial", page.GetProperty("appAnswers").GetProperty("801").GetString());

        var raised = await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 801, answer = "Yes" }, new { id = 802, answer = "Yes" } } });
        Assert.Equal(HttpStatusCode.BadRequest, raised.StatusCode);
        Assert.Contains("Checkpoint 1: the consultant answered Partial in the ZED Consultant app", await raised.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("UPDATE dbo.MsmeOptions", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/11/checkpoints", new
        {
            answers = new object[] { new { id = 801, answer = "No", actions = new[] { "Write the policy" } }, new { id = 802, answer = "Partial", actions = new[] { "Train the staff" } } },
        })).StatusCode);
        // The page never writes the app's copy.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("HhAppAnswer =", StringComparison.Ordinal));

        // The consultant app's save keeps its answers as the reference (Zed.Core, as SA/SubmitBaselineDiagnostic calls it).
        var result = await HandholdingCheckpoints.SaveAsync(_host.Sql, Zed, "Silver", 1, 11,
            new CheckpointAnswers.SaveRequest([new(801, "Yes", null, null), new(802, "No", ["Train the staff"], null)], null), Lead,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None, photoInRequest: true);
        Assert.Null(result.Problem);
        var copy = _host.Sql.Calls.Single(c => c.Name.Contains("HhAppAnswer =", StringComparison.Ordinal));
        Assert.Equal("Yes", FakeSql.Arg(copy.Args, "Answer0"));
        Assert.Equal("No", FakeSql.Arg(copy.Args, "Answer1"));
    }

    [Fact]
    public async Task The_co_does_not_answer_the_checkpoints()
    {
        // 2026-12-14 (the user: "Assessment agency can only amend comments. Not the conformance"): the CO's review shows the
        // consultants' answers read-only and the save is refused; it still edits the remarks.
        var q = _host.Sql.Queries;
        q[CheckpointAnswers.CheckpointSql(HandholdingCheckpoints.Master)] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 801L, OptionCode = "1", OptionName = "Written policy", ActionsNeeded = "Write the policy", HhAnswer = "Partial" }]
            : [];
        q[MilestoneReviewController.PhotoCountSql] = _ => [new { Total = 1 }];
        _status = 15;
        var co = await As(Co, UserRole.Agency);

        var page = await co.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("checkpointStage").ValueKind);
        Assert.Empty(page.GetProperty("appAnswers").EnumerateObject());
        Assert.Single(page.GetProperty("checkpoints").EnumerateArray());   // still shown, read-only
        var res = await co.PostAsJsonAsync(Base + "/requirements/11/checkpoints", new { answers = new object[] { new { id = 801, answer = "Yes" } } });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("HhAnswer", StringComparison.Ordinal) && c.Name.Contains("UPDATE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_co_consultant_sees_only_its_own_parameters_and_work_and_the_lead_sees_all()
    {
        // 2026-12-04 (the user: "Co-consultant can see only his parameter and assessment in his web login, while the lead assessor can see both").
        var procs = _host.Sql.Procs;
        var sa = procs["SP_ASSESSMENT_SA_DETAILS"];
        procs["SP_ASSESSMENT_SA_DETAILS"] = args =>
        {
            var src = sa(args);
            var sets = Enumerable.Range(0, Math.Max(src.Count, 20)).Select(i => src[i]).ToList();
            IReadOnlyList<IDictionary<string, object?>> Rows(params object[] rows) => FakeSql.Sets(rows)[0];
            sets[0] = Rows(new { Id = 1L, NcCount = 1, name = "Site Exterior Photo", AssessorId = Lead, src = "x", Latitude = "28.5686397", Longitude = "77.1913931", TimeStamp = "Dec 5, 2026 7:54 PM" });
            sets[16] = Rows(new { Id = 41L, NcCount = 2, name = "Training photo", AssessorId = Lead, src = "x", Latitude = "28.56", Longitude = "77.19", TimeStamp = "Dec 9, 2026 2:24 PM" });
            sets[6] = Rows(new { Id = 21L, NcCount = 1, name = "1. Unit Entrance & Signage", AssessorId = Lead, src = "x" },
                new { Id = 22L, NcCount = 1, name = "1. Unit Entrance & Signage", AssessorId = CoConsultant, src = "x" });
            sets[15] = Rows(new { Id = 32L, TrainingType = "HouseholdingTraining", NcCount = 1, AssessorId = Lead },
                new { Id = 33L, TrainingType = "HouseholdingTraining", NcCount = 1, AssessorId = CoConsultant });
            sets[19] = Rows(new { SectionCode = "1", AllotedAssessorId = Lead, NcCount = 1 }, new { SectionCode = "2", AllotedAssessorId = CoConsultant, NcCount = 1 });
            return new global::Zed.Core.Data.ResultSets(sets);
        };
        _host.Sql.Queries[MilestoneAttendance.Sql] = _ =>
            [new { ConsultantId = Lead, MileStoneNo = "1", AttendanceType = "LOGIN", Stamp = "Nov 17, 2026 9:00 AM", PhotoId = "77" },
             new { ConsultantId = CoConsultant, MileStoneNo = "1", AttendanceType = "LOGIN", Stamp = "Nov 17, 2026 9:10 AM", PhotoId = "78" }];

        var co = await (await As(CoConsultant)).GetFromJsonAsync<JsonElement>(Base);
        static List<string?> Values(JsonElement page, string list, string field) =>
            page.GetProperty(list).EnumerateArray().Select(e => e.GetProperty(field).ToString()).ToList();
        Assert.Equal(["2"], Values(co, "sections", "SectionCode"));
        Assert.Equal(["12"], Values(co, "requirements", "Id"));
        Assert.Equal(["502"], Values(co, "bullets", "id"));
        Assert.Equal(["2"], Values(co, "allotments", "SectionCode"));
        Assert.Equal([CoConsultant], Values(co, "attendance", "ConsultantId"));
        Assert.Equal(["33"], Values(co, "handholdingTrainings", "Id"));
        Assert.Equal(0, co.GetProperty("zedTrainings").GetArrayLength());
        Assert.Equal(["22"], Values(co, "siteTour", "id"));
        Assert.Equal(0, co.GetProperty("siteExterior").GetArrayLength());
        Assert.Equal(0, co.GetProperty("basicInformation").GetArrayLength());
        Assert.Equal([CoConsultant], Values(co, "coConsultants", "userId"));

        var lead = await (await As(Lead)).GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(["1", "2"], Values(lead, "sections", "SectionCode"));
        Assert.Equal(["11", "12"], Values(lead, "requirements", "Id"));
        Assert.Equal(2, lead.GetProperty("attendance").GetArrayLength());
        Assert.Equal(2, lead.GetProperty("handholdingTrainings").GetArrayLength());
        Assert.Equal(2, lead.GetProperty("siteTour").GetArrayLength());
        Assert.Equal(1, lead.GetProperty("basicInformation").GetArrayLength());
        Assert.Equal(2, lead.GetProperty("coConsultants").GetArrayLength());
        // 2026-12-15 (the user): the site exterior and training photos carry where and when the app took them.
        var exterior = lead.GetProperty("siteExterior")[0];
        Assert.Equal(("28.5686397", "77.1913931", "Dec 5, 2026 7:54 PM"),
            (exterior.GetProperty("latitude").GetString(), exterior.GetProperty("longitude").GetString(), exterior.GetProperty("takenAt").GetString()));
        Assert.Equal("28.56", lead.GetProperty("handholdingTrainingPhotos")[0].GetProperty("latitude").GetString());
        // 2026-12-30: "Not confirmed as real" on the outside picture the app let through (dbo.SaPhotos.NotConfirmedReal).
        Assert.False(exterior.GetProperty("notConfirmed").GetBoolean());
        _host.Sql.Queries[OutsidePictures.MarkedSql] = _ => [exterior.GetProperty("id").GetInt64()];
        var marked = await (await As(Lead)).GetFromJsonAsync<JsonElement>(Base);
        Assert.True(marked.GetProperty("siteExterior")[0].GetProperty("notConfirmed").GetBoolean());
    }

    [Fact]
    public async Task A_co_consultant_opens_only_its_own_files()
    {
        var folder = Path.Combine(_host.StorageRoot, "consultancymobileapi", "SaPhotos", Zed, "Silver", "SiteTour");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "LEAD1.jpg"), [0xFF, 0xD8, 0xFF]);
        await File.WriteAllBytesAsync(Path.Combine(folder, "CO1.jpg"), [0xFF, 0xD8, 0xFF]);
        _host.Sql.Queries[MilestoneFiles.CoConsultantFileSql] = args =>
            [new { Allowed = FakeSql.Arg(args, "UserId") == CoConsultant && FakeSql.Arg(args, "Photo") == "CO1" ? 1 : 0 }];
        var path = Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/SiteTour/";

        var co = await As(CoConsultant);
        Assert.Equal(HttpStatusCode.OK, (await co.GetAsync(path + "CO1.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await co.GetAsync(path + "LEAD1.jpg")).StatusCode);
        var call = CallsTo(MilestoneFiles.CoConsultantFileSql).Last();
        Assert.Equal("1", FakeSql.Arg(call, "Milestone"));
        // The lead opens every file of the unit without the check.
        var lead = await As(Lead);
        Assert.Equal(HttpStatusCode.OK, (await lead.GetAsync(path + "LEAD1.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.GetAsync(path + "CO1.jpg")).StatusCode);
        Assert.Equal(2, CallsTo(MilestoneFiles.CoConsultantFileSql).Count());
    }

    // ------------------------------------------------------------------ CO decisions

    [Fact]
    public async Task CO_final_submit_only_at_15_completes_and_mails_the_milestone_report()
    {
        _milestone = 2;
        var co = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true })).StatusCode);
        Assert.True(NothingWritten());

        _status = 15;
        Assert.Equal(HttpStatusCode.BadRequest, (await co.PostAsJsonAsync(Base + "/final-submit", new { confirmed = false })).StatusCode);
        var res = await co.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true, checklist = CoTicks });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var call = CallsTo("SP_MONITORING_RA_FINAL_SUBMIT").Single();
        Assert.Equal(Co, FakeSql.Arg(call, "UserId"));
        Assert.Matches("^[1-9a-z]{12}$", FakeSql.Arg(call, "QrCodeSeqNo")); // 2026-12-19 (security review L-02): 12 characters
        // 2026-11-15: the milestone report is a page, linked from the mail ("View report", on main's MSME sign-in); nothing drawn or stored.
        Assert.DoesNotContain(_docs.Calls, c => c.Kind == "report");
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.Contains("Handholding Support (Milestone 2) Report", mail.Subject);
        // 2026-12-12 (deb44876): the unit is named by its plant name (PUnitName), HTML-encoded; not the Udyam enterprise name.
        Assert.Contains("Acme &lt;Castings&gt;", mail.HtmlBody);
        Assert.DoesNotContain("Udyam Enterprise Ltd", mail.HtmlBody);
        Assert.Null(mail.Attachments);
        Assert.Contains("/msme/report/milestone/Silver?milestone=2", mail.HtmlBody);
        Assert.DoesNotContain("/Consultancy/msme/report", mail.HtmlBody);
        Assert.Contains("mailed a link to the milestone report", (await res.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("No", 0, false)]
    [InlineData("Partial", 0, false)]
    [InlineData("Partial", 1, true)]
    [InlineData("Yes", 0, true)]
    public async Task The_CO_cannot_delete_the_last_required_entry_of_a_gap_in_its_check(string conformance, int others, bool deleted)
    {
        // 2026-12-24 (the user): the organisation could delete the last action item and still submit.
        _status = 15;
        _host.Sql.Queries[MilestoneFields.OtherBulletsSql] = _ => [new MilestoneFields.OtherBullets { SaConformance = conformance, Others = others }];
        var co = await As(Co, UserRole.Agency);
        var r = await co.DeleteAsync(Base + "/bullets/501");
        Assert.Equal(deleted ? HttpStatusCode.OK : HttpStatusCode.BadRequest, r.StatusCode);
        if (!deleted) Assert.Contains("at least one entry must stay", await r.Content.ReadAsStringAsync());
        Assert.Equal(deleted ? 1 : 0, _host.Sql.Calls.Count(c => c.Name == MilestoneFields.DeleteBulletSql));
    }

    [Fact]
    public async Task CO_final_submit_does_not_draw_the_report()
    {
        _status = 15;
        _docs.FailReports = true;
        var co = await As(Co, UserRole.Agency);
        var res = await co.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true, checklist = CoTicks });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Null(mail.Attachments);
        Assert.Contains("View report", mail.HtmlBody);
    }

    [Fact]
    public async Task CO_sends_back_only_at_15_and_has_no_reject()
    {
        var co = await As(Co, UserRole.Agency);
        Assert.Equal(HttpStatusCode.Forbidden, (await co.PostAsJsonAsync(Base + "/send-back", new { remarks = "x" })).StatusCode);
        Assert.True(NothingWritten());

        _status = 15;
        // 2026-11-16: the lead and the co-consultants are mailed the remarks.
        _host.Sql.Queries[MilestoneSendBack.ConsultantsSql] = args =>
            FakeSql.Arg(args, "Ids")!.Split(',').Contains(Lead) ? [new { Email = "lead@x.test", UserName = "Lead One" }] : [];
        Assert.Equal(HttpStatusCode.BadRequest, (await co.PostAsJsonAsync(Base + "/send-back", new { remarks = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/send-back", new { remarks = "Please add bullets" })).StatusCode);
        Assert.Equal("Please add bullets", FakeSql.Arg(CallsTo("SP_MONITORING_SEND_BACK_TO_ASSESSOR").Single(), "SendBackRemarks"));
        // 2026-12-01 (the user): the procedure's history line gets who sent it back and the remarks.
        var sentBack = Assert.Single(CallsTo(CaseHistory.RecordSql));
        Assert.Equal("CO Send back to Consultant", FakeSql.Arg(sentBack, "StatusType"));
        Assert.Equal("%Send back to Consultant%", FakeSql.Arg(sentBack, "ProcLines"));
        Assert.StartsWith("Milestone 1 sent back to the consultant by Consultant Organisation ", FakeSql.Arg(sentBack, "Descrip"));
        Assert.EndsWith(" Remarks: Please add bullets", FakeSql.Arg(sentBack, "Descrip"));
        var back = Assert.Single(_host.Email.Sent);
        Assert.Equal("lead@x.test", back.To);
        Assert.StartsWith("Silver handholding milestone 1 sent back by the Consultant Organisation", back.Subject);
        Assert.Contains("Please add bullets", back.HtmlBody);
        // 2026-12-17 (the user): Admin's template, the changes made on the portal, a link to the sign-in.
        Assert.Contains("Dear Lead One", back.HtmlBody);
        Assert.Contains("make the changes on the milestone page", back.HtmlBody);
        Assert.DoesNotContain("Consultant app", back.HtmlBody);
        Assert.Contains("/login\"", back.HtmlBody);
        // The co-consultants' web parts reopen (they submit again before the lead).
        var reopened = Assert.Single(CallsTo(MilestoneSendBack.ReopenCoConsultantsSql));
        Assert.Equal("1", FakeSql.Arg(reopened, "NcCount"));
        _host.Email.Sent.Clear();

        // 2026-12-07 (the user): no Reject in the handholding quality check, for any user.
        Assert.Equal(HttpStatusCode.NotFound, (await co.PostAsJsonAsync(Base + "/reject", new { confirmed = true })).StatusCode);
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_FINAL_SUBMIT"));
        Assert.Empty(CallsTo("SP_MONITORING_REJECT_CERTIFICATION"));
        var page = await co.GetFromJsonAsync<JsonElement>(Base);
        Assert.False(page.GetProperty("permissions").TryGetProperty("canReject", out _));
    }

    /// <summary>2026-11-16 (approved): the ZED team's open major / critical observations hold the CO's final submit; handholding has its own categories.</summary>
    [Fact]
    public async Task Open_major_quality_observations_hold_the_COs_final_submit()
    {
        _status = 15;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [1];
        var co = await As(Co, UserRole.Agency);
        var r = await co.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true });
        Assert.Equal(global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingMessage(1), await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_MONITORING_RA_FINAL_SUBMIT"));
        Assert.Contains(global::Zed.Portal.Features.Staff.Quality.ObservationReasons.DefaultsFor(handholding: true), x => x.Text == "Action plan not adequate");
    }

    /// <summary>2026-11-16 (approved): the CO's send-back remark is shown on the page while the milestone is back with the consultants.</summary>
    [Fact]
    public async Task The_page_shows_the_COs_send_back_remark()
    {
        var lead = await As(Lead);
        Assert.Equal(JsonValueKind.Null, (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("sentBack").ValueKind);

        _host.Sql.Queries[MilestoneSendBack.Sql] = _ => [new { Remarks = " Add the HAP bullets ", SentOn = new DateTime(2026, 11, 16) }];
        var sentBack = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("sentBack");
        Assert.Equal("Add the HAP bullets", sentBack.GetProperty("remarks").GetString());
    }

    /// <summary>2026-12-16 (the user): the unit's rejection (reasons and remark, migration 0192) reaches the CO's quality check.</summary>
    [Fact]
    public async Task The_page_shows_the_units_rejection_reasons_and_remark()
    {
        _status = 15;
        var co = await As(Co, UserRole.Agency);
        Assert.Equal(JsonValueKind.Null, (await co.GetFromJsonAsync<JsonElement>(Base)).GetProperty("applicantRejection").ValueKind);

        _host.Sql.Queries[MilestoneApplicantRejection.Sql] = _ =>
            [new { Reasons = "Activities in the plan were not carried out; Other ", Remarks = " 5S training not held ", RejectedOn = new DateTime(2026, 12, 16) }];
        var rejection = (await co.GetFromJsonAsync<JsonElement>(Base)).GetProperty("applicantRejection");
        Assert.Equal("Activities in the plan were not carried out; Other", rejection.GetProperty("reasons").GetString());
        Assert.Equal("5S training not held", rejection.GetProperty("remarks").GetString());
        Assert.StartsWith("2026-12-16", rejection.GetProperty("rejectedOn").GetString());
    }

    /// <summary>2026-12-01 (migration 0123): milestone 3's owner video byte on the Owner video bytes tab, whatever the current milestone.</summary>
    [Fact]
    public async Task The_page_carries_milestone_3s_owner_video_byte()
    {
        var lead = await As(Lead);
        // Nothing sent yet: no owner video (the tab's empty state).
        Assert.Equal(JsonValueKind.Null, (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("ownerVideo").ValueKind);
        var call = CallsTo(MilestoneOwnerVideo.Sql).Last();
        Assert.Equal("3", FakeSql.Arg(call, "NcCount"));
        Assert.Equal(Zed, FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call, "Certification"));

        _host.Sql.Queries[MilestoneOwnerVideo.Sql] = _ =>
        [
            new { OwnerName = " R. Sharma ", OwnerDesignation = "Proprietor", VideoId = "OV-1", VideoSeconds = "58", VideoTimeStamp = "Dec 01, 2026 10:15 AM",
                VideoCreatedDate = (DateTime?)new DateTime(2026, 12, 1), VideoLatitude = "28.61", VideoLongitude = "77.20", PhotoId = "OP-1" },
        ];
        var ov = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("ownerVideo");
        Assert.Equal(Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/OwnerVideo/OV-1.mp4", ov.GetProperty("videoUrl").GetString());
        Assert.Equal(Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/OwnerPhoto/OP-1.jpg", ov.GetProperty("photoUrl").GetString());
        Assert.Equal("R. Sharma", ov.GetProperty("name").GetString());
        Assert.Equal("Proprietor", ov.GetProperty("designation").GetString());
        Assert.Equal(58, ov.GetProperty("durationSeconds").GetInt32());
        Assert.Equal("Dec 01, 2026 10:15 AM", ov.GetProperty("recordedAt").GetString());
        Assert.Equal("28.61", ov.GetProperty("latitude").GetString());

        // Only the photo and the details so far: no video address, the arrival time is not invented.
        _host.Sql.Queries[MilestoneOwnerVideo.Sql] = _ => [new { OwnerName = "R. Sharma", OwnerDesignation = (string?)null, VideoId = (string?)null, PhotoId = "OP-1" }];
        ov = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("ownerVideo");
        Assert.Equal(JsonValueKind.Null, ov.GetProperty("videoUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, ov.GetProperty("recordedAt").ValueKind);
        Assert.EndsWith("/OwnerPhoto/OP-1.jpg", ov.GetProperty("photoUrl").GetString());

        // A row with nothing in it is "nothing sent".
        _host.Sql.Queries[MilestoneOwnerVideo.Sql] = _ => [new { OwnerName = (string?)null }];
        Assert.Equal(JsonValueKind.Null, (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("ownerVideo").ValueKind);
    }

    [Fact]
    public void An_owner_video_id_that_leaves_the_units_folder_gets_no_address()
    {
        var row = new MilestoneOwnerVideo.Row { VideoId = "../x", PhotoId = "../../ZEDMSME000999/Silver/OwnerPhoto/1", OwnerName = "X" };
        var info = MilestoneOwnerVideo.From(row, Zed, "Silver")!;
        Assert.Null(info.VideoUrl);
        Assert.Null(info.PhotoUrl);
    }

    // ------------------------------------------------------------------ files

    /// <summary>2026-12-01: the owner video is served as video/mp4 with range requests (the player seeks), to the page's users only.</summary>
    [Fact]
    public async Task The_owner_video_is_served_as_seekable_mp4()
    {
        var folder = Path.Combine(_host.StorageRoot, "consultancymobileapi", "SaPhotos", Zed, "Silver", "OwnerVideo");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "OV-1.mp4"), [.. Enumerable.Range(0, 100).Select(i => (byte)i)]);
        var url = Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/OwnerVideo/OV-1.mp4";
        var lead = await As(Lead);

        var all = await lead.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        Assert.Equal("video/mp4", all.Content.Headers.ContentType!.MediaType);
        Assert.Equal("bytes", all.Headers.AcceptRanges.Single());

        using var ranged = new HttpRequestMessage(HttpMethod.Get, url);
        ranged.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(10, 19);
        var part = await lead.SendAsync(ranged);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(Enumerable.Range(10, 10).Select(i => (byte)i), await part.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await (await As(Prefix)).GetAsync(url)).StatusCode);
        // Other video types stay refused.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync(url.Replace(".mp4", ".avi", StringComparison.Ordinal))).StatusCode);
    }

    [Fact]
    public async Task Files_are_served_only_from_the_units_consultant_app_folders()
    {
        var folder = Path.Combine(_host.StorageRoot, "consultancymobileapi", "SaPhotos", Zed, "Silver", "SiteTour");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "1.jpg"), [0xFF, 0xD8, 0xFF]);
        var lead = await As(Lead);
        var ok = await lead.GetAsync(Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/SiteTour/1.jpg");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("nosniff", ok.Headers.GetValues("X-Content-Type-Options").Single());
        foreach (var path in new[]
                 {
                     "consultancymobileapi/SaPhotos/ZEDMSME000999/Silver/SiteTour/1.jpg",
                     "consultancymobileapi/SaPhotos/" + Zed + "/../ZEDMSME000999/1.jpg",
                     "mobileapi/SaPhotos/" + Zed + "/Silver/SiteTour/1.jpg",
                     "consultancymobileapi/SaPhotos/" + Zed + "/Silver/SiteTour/1.aspx",
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync(Base + "/files/" + path)).StatusCode);
        var stranger = await As(Prefix);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(Base + "/files/consultancymobileapi/SaPhotos/" + Zed + "/Silver/SiteTour/1.jpg")).StatusCode);
    }

    // ------------------------------------------------------------------ two windows (2026-12-04)

    /// <summary>The lease columns per table and row, claimed by compare-and-set as EditLease.ClaimSql does.</summary>
    private readonly Dictionary<(EditLease.Table, string), (string User, Guid Token)> _leases = [];

    private void Leases()
    {
        foreach (var table in new[] { EditLease.Table.Case, EditLease.Table.CoConsultant })
            _host.Sql.Executes[EditLease.ClaimSql(table)] = (_, args) =>
            {
                lock (_leases)
                {
                    var key = (table, FakeSql.Arg(args, "Id")!);
                    var (user, token) = (FakeSql.Arg(args, "UserId")!, Guid.Parse(FakeSql.Arg(args, "Token")!));
                    if (FakeSql.Arg(args, "Takeover") != "True" && _leases.TryGetValue(key, out var held) && held.Token != token && held.User == user) return 0;
                    _leases[key] = (user, token);
                    return 1;
                }
            };
    }

    private static async Task<HttpClient> InWindow(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Remove(EditLease.Header);
        client.DefaultRequestHeaders.Add(EditLease.Header, token);
        var r = await client.PostAsJsonAsync(Base + "/lease", new { token });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return client;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task A_second_window_of_the_milestone_is_read_only_until_it_takes_over_and_a_co_consultant_has_its_own_lease()
    {
        Leases();
        var first = await InWindow(await As(Lead), "11111111-1111-1111-1111-111111111111");
        var second = await InWindow(await As(Lead), "22222222-2222-2222-2222-222222222222");
        Assert.Equal((Lead, Guid.Parse("11111111-1111-1111-1111-111111111111")), _leases[(EditLease.Table.Case, "7")]);

        var refused = await second.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(EditConflicts.Lease, (await Body(refused)).GetProperty("code").GetString());
        Assert.True(NothingWritten());

        var takeover = await Body(await second.PostAsJsonAsync(Base + "/lease", new { token = "22222222-2222-2222-2222-222222222222", takeover = true }));
        Assert.True(takeover.GetProperty("editing").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await second.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await first.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "y" })).StatusCode);

        // The co-consultant's lease is on its own allotment row (AllotedCoAssessors 71), not the lead's case row.
        var co = await InWindow(await As(CoConsultant), "33333333-3333-3333-3333-333333333333");
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/requirements/12", new { field = "Intervention", value = "x" })).StatusCode);
        Assert.Equal(CoConsultant, _leases[(EditLease.Table.CoConsultant, "71")].User);
        Assert.Equal(Lead, _leases[(EditLease.Table.Case, "7")].User);
    }

    [Fact]
    public async Task A_plan_field_changed_in_another_window_is_refused()
    {
        _host.Sql.Executes[AnswerVersions.BatchStart] = (_, args) =>
            FakeSql.Arg(args, "gV0") == "CURRENT" ? 1 : throw EditConflictException.Stale();
        var lead = await As(Lead);
        var stale = await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x", version = "old" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var problem = await Body(stale);
        Assert.Equal(EditConflicts.Stale, problem.GetProperty("code").GetString());
        Assert.Equal(EditConflicts.StaleMessage, problem.GetProperty("title").GetString());

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/11", new { field = "BaselineRemarks", value = "x", version = "current" })).StatusCode);
        var (sql, args) = _host.Sql.Calls.Last(c => c.Name.StartsWith(AnswerVersions.BatchStart, StringComparison.Ordinal));
        Assert.Contains(MilestoneFields.Requirements["BaselineRemarks"].Sql.TrimEnd(), sql);
        Assert.Equal(("11", "x"), (FakeSql.Arg(args, "gId0"), FakeSql.Arg(args, "Value")));
    }

    [Fact]
    public async Task The_consultants_submit_is_refused_when_the_plan_changed_after_its_summary()
    {
        _coSubmitted = 1;   // the lead waits for every co-consultant's web final submit (2026-12-04)
        var version = "A1";
        _host.Sql.Queries[AnswerVersions.VersionsSql(handholding: true)] = _ => [new { Key = "R11", Version = version, Section = "1" }, new { Key = "R12", Version = "B1", Section = "2" }];
        var lead = await As(Lead);
        var check = await Body(await lead.PostAsync(Base + "/consultant/check", null));
        var summary = check.GetProperty("summary");
        Assert.Equal("CO", summary.GetProperty("outcome").GetString());
        Assert.Equal(1, summary.GetProperty("round").GetInt32());

        version = "A2";   // the co-consultant (or another window) changed requirement 11
        var refused = await lead.PostAsJsonAsync(Base + "/consultant/final-submit", new { remarks = "done", checklist = ConsultantTicks, digest = summary.GetProperty("digest").GetString() });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var now = (await Body(refused)).GetProperty("summary");
        Assert.NotEqual(summary.GetProperty("digest").GetString(), now.GetProperty("digest").GetString());
        Assert.Empty(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/consultant/final-submit",
            new { remarks = "done", checklist = ConsultantTicks, digest = now.GetProperty("digest").GetString() })).StatusCode);
        Assert.Single(CallsTo("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        // A co-consultant's summary has its own sections only (section 2: requirement 12), before its own submit.
        _coSubmitted = null;
        var co = await As(CoConsultant);
        var mine = (await Body(await co.PostAsync(Base + "/consultant/check", null))).GetProperty("summary");
        Assert.Equal("Lead", mine.GetProperty("outcome").GetString());
        Assert.Equal(SubmitSummaries.Digest([new("R12", "B1")]), mine.GetProperty("digest").GetString());
    }

    /// <summary>
    /// 2026-12-17 (handholding test): the CO's milestone 3 confirm said "pending 3, not answered 3": the requirements done at an
    /// earlier stage were counted, and the baseline's checkpoint counts shown. At a progress review each requirement still asked
    /// counts by its answer; those done before are counted apart.
    /// </summary>
    [Fact]
    public async Task A_progress_review_summary_counts_the_requirements_asked_and_those_done_before_apart()
    {
        _status = 15;
        _milestone = 3;
        _host.Sql.Queries[AnswerVersions.VersionsSql(handholding: true)] = _ =>
            [new { Key = "R43", Version = "1", Section = "1" }, new { Key = "R44", Version = "1", Section = "1" },
             new { Key = "R45", Version = "1", Section = "1" }, new { Key = "R46", Version = "1", Section = "2" }];
        _host.Sql.Queries[SubmitSummaries.ReviewAnswersSql] = _ =>
            [new { Id = 43L, Review1 = "No", Review2 = (string?)null }, new { Id = 44L, Review1 = "Yes", Review2 = (string?)null },
             new { Id = 45L, Review1 = "Partial", Review2 = "Yes" }, new { Id = 46L, Review1 = "No", Review2 = "Partial" },
             new { Id = 99L, Review1 = "No", Review2 = (string?)null }];
        var co = await As(Co, UserRole.Agency);
        var s = await Body(await co.PostAsync(Base + "/final-submit/summary", null));
        Assert.Equal(3, s.GetProperty("requirements").GetInt32());
        Assert.Equal(1, s.GetProperty("conforming").GetInt32());
        Assert.Equal(1, s.GetProperty("notConforming").GetInt32());
        Assert.Equal(1, s.GetProperty("pending").GetInt32());
        Assert.Equal(1, s.GetProperty("carried").GetInt32());
        Assert.Equal(0, s.GetProperty("checkpointsOpen").GetInt32() + s.GetProperty("checkpointsYes").GetInt32());
        Assert.Equal(3, s.GetProperty("round").GetInt32());
    }

    [Fact]
    public async Task The_milestone_endpoints_need_a_signed_in_staff_user()
    {
        var anonymous = await MilestoneTestHost.SignInAsync(_app, null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Base + "/final-submit", new { confirmed = true })).StatusCode);
    }
}
