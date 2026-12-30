using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Main.Api.Tests.Staff;

public sealed class DesktopAssessmentTests : IDisposable
{
    private static readonly string[] AssessorTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/assessment/da/ZEDMSME000001/Bronze";
    private readonly TestHost _host = new();

    /// <summary>MsmeCertifications row of ZEDMSME000001/Bronze: allotted to AGENCY1 and its accepted desktop assessor ASSESSOR1.</summary>
    private object _record = Record(status: 3);

    /// <summary>2026-12-09: "Validation required" evidences of parameter 1, and the exemption proofs the details read (migration 0156).</summary>
    private int _validationRequired = 1;
    private int _openingMeetings;
    private object[] _proofs = [];
    private object[] _sourceRows = [SourceRow()];

    private static object SourceRow(bool uploaded = true, bool opened = true, string? verified = null, bool proof = false, bool exempted = false, string? source = null) => new
    {
        Id = 31L, RequirementRowId = 11L, SectionCode = "1", RequirementCode = "2", EvidenceCode = "3", EvidenceName = "Policy", Conformance = (string?)null,
        Mandatory = true, Uploaded = uploaded, Opened = opened, IsVerified = verified, SourceOfValidation = source, HasProof = proof, Exempted = exempted,
    };

    // Sets 8 (the unit's photos) and 9 (the procedure's lat/long row) of SP_ASSESSMENT_DA_DETAILS.
    private object[] _daPhotoRows = [new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos", Latitude = "28.6", Longitude = "77.2", DocumentOpenedTime = 0 }];
    private object[] _latLongRows = [new { Latitude = "28.6", Longitude = "77.2", SaLatitude = "1" }];

    private static object Record(int status, int nc = 0, int nc1 = 0) => new
    {
        ZedId = Zed, Certification = "Bronze", CertificationStatus = status, NcCount = nc, NcStatus = 0, Nc1Status = nc1, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
        DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
        SiteAssessorId = (string?)null, CoAssessorId = (string?)null,
    };

    public DesktopAssessmentTests()
    {
        DaTestUsers.Install(_host.Sql);
        var q = _host.Sql.Queries;
        q[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Bronze" ? [_record] : [];
        // Requirement 11 belongs to the record; 99 to another MSME.
        q[AssessmentRecords.RequirementSql] = args => Mine(args, 11) ? [new { Id = 11L, NcCount = 0 }] : [];
        q[AssessmentRecords.ProductSql] = args => Mine(args, 21) ? [new { Id = 21L, NcCount = 0 }] : [];
        q[AssessmentRecords.EvidenceSql] = args => Mine(args, 31)
            ? [new { Id = 31L, NcCount = 0, SectionCode = "1", RequirementCode = "2", EvidenceCode = "3", ValidationRequired = true }]
            : [];
        q[AssessmentRecords.SectionSql] = args => Mine(args, 41) ? [new { Id = 41L, NcCount = 0, IsAssessmentExcempted = "Yes", SectionCode = "1" }] : [];
        // 2026-12-09: parameter 1 has a "Validation required" evidence (it may be exempted); the proofs saved (none by default).
        q[DesktopAssessmentController.ValidationRequiredSql] = args => FakeSql.Arg(args, "SectionCode") == "1" ? [_validationRequired] : [0];
        q[ExemptionProofs.Sql] = _ => _proofs;
        // 2026-12-30 (rules 51 and 52): document 31 is checked at its source (an application under the rule).
        q[SourceValidation.RowsSql] = _ => _sourceRows;
        q[DesktopAssessmentController.OpeningMeetingSql] = _ => [_openingMeetings];

        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = args =>
        {
            // The procedure's own rule: an assessor sees the records it is allotted to (otherwise ZED ID '000').
            var user = FakeSql.Arg(args, "UserId");
            if (user is "ASSESSOR2" || FakeSql.Arg(args, "ZedId") != Zed) return FakeSql.Sets([]);
            return FakeSql.Sets(
                [new { ZedId = Zed, Certification = "Bronze", PUnitName = "Unit 1", CertificationStatus = 3, NcCount = 0, PhotosPath = (string?)null,
                       DesktopAssessorId = "ASSESSOR1", DesktopAssessorName = "Assessor One", CertificationBodyUserId = "AGENCY1", UserName = "Agency One", AssessorRemarks = "ok" }],
                [new { Id = 21, ZedId = Zed, Certification = "Bronze", ProductName = "Bolt", ProductPhoto = "p1.jpg", ProductDescriptionPhoto = "d1.pdf", ProductOpenedTime = DateTime.Now, NcCount = 0 }],
                [],
                [new { Id = 41, SectionCode = "1", SectionName = "Leadership", ValidationRequired = 1, IsAssessmentExcempted = "Yes", AllotedAssessorId = "X" }],
                [new { Id = 11, SectionCode = "1", RequirementCode = "2", Conformance = (string?)null, OpenedFlag = true }],
                [], [],
                [new { Id = 31, ZedId = Zed, SectionCode = "1", RequirementCode = "2", EvidenceId = 5551, EvidenceCode = "3", EvidenceName = "Policy", ValidationRequired = true, SyncedDate = "May 01, 2024" }],
                [.. _daPhotoRows],
                [.. _latLongRows],
                [new { RefEvidenceId = 31, FileName = "Screenshot_1.pdf" }],
                [new { Code = "E1", Question = "Q", Answer = "Yes", CheckListType = "ESG", SubmissionDate = DateTime.Now }]);
        };
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 1 }]);
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Acme", NcCount = 1, NcFinalClosureDt = "May 01, 2026", MsmePassword = "Msme#Secret1" }]);
    }

    private static bool Mine(object? args, long id) =>
        FakeSql.Arg(args, "Id") == id.ToString() && FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Bronze";

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> As(string user) => DaTestUsers.SignInAsync(_host, user);

    // ------------------------------------------------------------------ who may read

    [Fact]
    public async Task Review_page_needs_a_signed_in_user()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Base + "/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/5551.pdf")).StatusCode);
    }

    [Fact]
    public async Task Roles_without_the_review_page_are_forbidden()
    {
        var admin = await As("ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(Base)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_DETAILS");
    }

    [Fact]
    public async Task Assessor_cannot_open_a_record_not_allotted_to_it()
    {
        var other = await As("ASSESSOR2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base)).StatusCode);
        var call = DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_DETAILS").Single();
        Assert.Equal("ASSESSOR2", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("3", FakeSql.Arg(call.Args, "RoleId"));
    }

    /// <summary>2026-12-25 (assessor audit): a declined case left the assessor's list, but its page still opened by the address.</summary>
    [Fact]
    public async Task A_declined_case_no_longer_opens_for_the_assessor_and_stays_open_for_the_agency()
    {
        _record = new
        {
            ZedId = Zed, Certification = "Bronze", CertificationStatus = 3, NcCount = 0, NcStatus = 0, Nc1Status = 0, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
            DesktopAssessorId = "ASSESSOR1", DesktopAccepted = false, DesktopReasonForRejection = "On leave", CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = (string?)null, CoAssessorId = (string?)null,
        };
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR1")).GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await As("AGENCY1")).GetAsync(Base)).StatusCode);
    }

    [Fact]
    public async Task Agency_cannot_open_a_record_of_another_agency()
    {
        var other = await As("AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base)).StatusCode);
    }

    [Fact]
    public async Task Review_page_returns_shown_columns_and_authorised_file_addresses()
    {
        var client = await As("ASSESSOR1");
        var json = await client.GetFromJsonAsync<JsonElement>(Base);

        Assert.True(json.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        Assert.True(json.GetProperty("permissions").GetProperty("canFinalSubmit").GetBoolean());
        Assert.Equal("Agency One", json.GetProperty("msme").GetProperty("AgencyName").GetString());
        Assert.False(json.GetProperty("msme").TryGetProperty("PhotosPath", out _));

        var evidence = json.GetProperty("evidences")[0];
        Assert.Equal(Base + "/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/5551.pdf", evidence.GetProperty("FileUrl").GetString());
        Assert.Equal(Base + "/files/Uploads/DA/ZEDMSME000001/Bronze/1.2.3/Screenshot_1.pdf", evidence.GetProperty("Screenshots")[0].GetString());

        var photo = json.GetProperty("photos")[0];
        Assert.Equal(Base + "/files/mobileapi/Photos/ZEDMSME000001/Bronze/SiteExteriorPhotos/777.jpg", photo.GetProperty("Url").GetString());
        // 2026-12-17 (certification e2e: "Location not recorded"): each site exterior photo carries its own coordinates.
        Assert.True(photo.TryGetProperty("Latitude", out _));
        Assert.True(photo.TryGetProperty("Longitude", out _));

        var product = json.GetProperty("products")[0];
        Assert.True(product.GetProperty("ProductOpened").GetBoolean());
        Assert.False(product.GetProperty("DescriptionOpened").GetBoolean());
        Assert.Equal("pdf", product.GetProperty("DescriptionKind").GetString());
        Assert.False(json.GetProperty("sections")[0].TryGetProperty("AllotedAssessorId", out _));
        Assert.Equal("28.6", json.GetProperty("location").GetProperty("Latitude").GetString());
    }

    /// <summary>
    /// 2026-12-01 (the owner, ZEDM000023 Bronze): the location is the Site Exterior photo's coordinates, as at desktop assessment,
    /// even once the case is remote and the procedure's lat/long row (set 9) reads the product photo; set 9 when that photo has none.
    /// </summary>
    [Fact]
    public async Task Location_stays_the_site_exterior_photo_coordinates_once_the_case_is_remote()
    {
        var client = await As("ASSESSOR1");
        _latLongRows = [new { Latitude = "26.1", Longitude = "80.2", SaLatitude = (string?)null }];   // the product photo
        _daPhotoRows =
        [
            new { Id = 60, PhotoId = "776", PhotoType = "SiteExteriorPhotos", Latitude = "0", Longitude = "0", DocumentOpenedTime = 0 },
            new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos", Latitude = "28.6139", Longitude = "77.2090", DocumentOpenedTime = 0 },
        ];
        var location = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("location");
        Assert.Equal("28.6139", location.GetProperty("Latitude").GetString());
        Assert.Equal("77.2090", location.GetProperty("Longitude").GetString());

        _daPhotoRows = [new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos", Latitude = (string?)null, Longitude = (string?)null, DocumentOpenedTime = 0 }];
        location = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("location");
        Assert.Equal("26.1", location.GetProperty("Latitude").GetString());
    }

    /// <summary>
    /// 2026-11-15: Gold's flow is Site (built in), yet a Gold record in a desktop NC round (raised by an App Forms field while
    /// Gold was Desktop only) keeps its NC tab: no site assessor yet, so its rounds are the desktop ones. With a site assessor
    /// the NCs are the site assessment's, shown on the site review page.
    /// </summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData("SITE1", 0)]
    public async Task A_desktop_nc_round_shows_even_when_the_levels_flow_is_now_site(string? siteAssessor, int expectedRounds)
    {
        var gold = new
        {
            ZedId = Zed, Certification = "Gold", CertificationStatus = 4, NcCount = 1, NcStatus = 0, Nc1Status = 2, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
            DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = siteAssessor, CoAssessorId = (string?)null,
        };
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Gold" ? [gold] : [];
        // Silver's result sets (every level but Bronze): 23 sets, the screenshots at 21 and the ESG check list at 22.
        var sets = Enumerable.Range(0, 23).Select(_ => (IEnumerable<object>)Array.Empty<object>()).ToArray();
        sets[0] = [new { ZedId = Zed, Certification = "Gold", PUnitName = "Unit 1", CertificationStatus = 4, NcCount = 1, PhotosPath = (string?)null,
                         DesktopAssessorId = "ASSESSOR1", CertificationBodyUserId = "AGENCY1" }];
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets(sets);
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS_NC"] = _ => FakeSql.Sets([], [], [], [], [], [], [], [], []);
        Assert.False(LevelRegistry.IsDesktop("Gold"));

        var client = await As("ASSESSOR1");
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/da/ZEDMSME000001/Gold");

        Assert.Equal(expectedRounds, json.GetProperty("ncRounds").GetArrayLength());
        Assert.Equal(expectedRounds, DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_DETAILS_NC").Count());
    }

    /// <summary>
    /// 2026-12-01 (the owner: "NC 1 OPEN" on a remote Bronze and no NC to review): a round raised at the remote or onsite
    /// assessment (status 14) has no desktop NC tab, even on a Bronze whose flow reads Desktop; the page gets the round and,
    /// for the unit's site or co-assessor only, the link to the site assessment page.
    /// </summary>
    [Theory]
    [InlineData("ASSESSOR1", "ASSESSOR1", true)]    // the desktop assessor leads the remote assessment too
    [InlineData("ASSESSOR1", "SITE9", false)]       // only the desktop assessor
    [InlineData("AGENCY1", "ASSESSOR1", false)]
    public async Task A_site_nc_round_is_named_with_a_link_for_the_site_assessor(string user, string siteAssessor, bool link)
    {
        _record = new
        {
            ZedId = Zed, Certification = "Bronze", CertificationStatus = 14, NcCount = 1, NcStatus = 1, Nc1Status = 2, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0,
            Nc5Status = 0, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = siteAssessor, CoAssessorId = (string?)null,
        };
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS_NC"] = _ => FakeSql.Sets([], [], [], [], [], [], [], [], []);

        var json = await (await As(user)).GetFromJsonAsync<JsonElement>(Base);

        Assert.Equal(0, json.GetProperty("ncRounds").GetArrayLength());
        Assert.Empty(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_DETAILS_NC"));
        Assert.Equal(1, json.GetProperty("msme").GetProperty("SiteNcRound").GetInt32());
        Assert.Equal(link, json.GetProperty("msme").GetProperty("SiteNcLink").GetBoolean());
    }

    /// <summary>2026-12-14 (the user: the desktop assessor could not see the agency's comment): the open send back on the page.</summary>
    [Fact]
    public async Task Review_page_shows_the_agencys_open_send_back()
    {
        var client = await As("ASSESSOR1");
        Assert.False((await client.GetFromJsonAsync<JsonElement>(Base)).TryGetProperty("sentBack", out _));
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Monitoring.SentBackNote.OpenSql] = _ =>
        [
            new { ZedId = Zed, Certification = "Bronze", Id = 7, At = new DateTime(2026, 12, 14, 10, 30, 0), Remarks = "Recheck 2.3",
                  Kind = "SB", ByName = "Agency One (AGENCY1)", AgencyId = "AGENCY1", AgencyName = "Agency One" },
        ];
        var note = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("sentBack");
        Assert.Equal("Agency One (AGENCY1)", note.GetProperty("by").GetString());
        Assert.Equal("Recheck 2.3", note.GetProperty("remarks").GetString());
        Assert.False(note.GetProperty("fromRejection").GetBoolean());
    }

    /// <summary>2026-11-17 (staff redesign): "Certified" only for status 6 with its desktop certificate number.</summary>
    [Fact]
    public async Task Review_page_says_whether_the_record_is_certified()
    {
        var client = await As("AGENCY1");
        Assert.False((await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme").GetProperty("IsCertified").GetBoolean());
        _record = new
        {
            ZedId = Zed, Certification = "Bronze", CertificationStatus = 6, NcCount = 0, NcStatus = 0, Nc1Status = 0, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0,
            Nc5Status = 0, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = (string?)null, CoAssessorId = (string?)null, DaCertificateNo = "ZED/B/1",
        };
        Assert.True((await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme").GetProperty("IsCertified").GetBoolean());
    }

    [Fact]
    public async Task Qc_users_do_not_see_agency_and_assessor_names()
    {
        var qc = await As("QC1");
        var json = await qc.GetFromJsonAsync<JsonElement>(Base);
        Assert.False(json.GetProperty("msme").TryGetProperty("AgencyName", out _));
        Assert.False(json.GetProperty("msme").TryGetProperty("DesktopAssessorName", out _));
        Assert.False(json.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
    }

    // ------------------------------------------------------------------ who may change

    [Fact]
    public async Task Changes_need_a_signed_in_user()
    {
        var client = await _host.CreateBrowserAsync();
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT");
    }

    [Theory]
    [InlineData("QC1")]
    [InlineData("AGENCY1")]
    [InlineData("MADMIN")]
    public async Task Only_desktop_assessors_change_conformance(string user)
    {
        var client = await As(user);
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT");
    }

    [Fact]
    public async Task Assessor_without_desktop_verification_sub_role_is_forbidden()
    {
        var client = await As("ASSESSORSV");
        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Done", eligibleForHigherLevel = "Yes" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    [Theory]
    [InlineData("/requirements/11/conformance")]
    [InlineData("/products/21/validate")]
    [InlineData("/site-exterior/validate")]
    [InlineData("/final-submit")]
    public async Task Assessor_cannot_change_a_record_not_allotted_to_it(string action)
    {
        var other = await As("ASSESSOR2");
        var r = await other.PostAsJsonAsync(Base + action, new { conformance = "Yes", isVerified = "Yes", remarks = "x" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_ASSESSMENT_DA_UPDATE") || c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    [Fact]
    public async Task Ids_of_another_record_are_refused()
    {
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/requirements/99/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/products/99/validate", new { isVerified = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/opened", new { type = "Evidence", id = 99 })).StatusCode);
        // A requirement id of this record sent with another ZED ID.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/staff/assessment/da/ZEDMSME000002/Bronze/requirements/11/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_ASSESSMENT_DA_UPDATE"));
    }

    [Fact]
    public async Task Assessor_updates_conformance_of_its_record()
    {
        var client = await As("ASSESSOR1");
        var bad = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "No", remarks = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var r = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "No", remarks = "Policy missing" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var call = DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT").Single();
        Assert.Equal("11", FakeSql.Arg(call.Args, "Id"));
        Assert.Equal("No", FakeSql.Arg(call.Args, "Conformance"));
        Assert.Equal("Policy missing", FakeSql.Arg(call.Args, "AssessorRemark"));
    }

    /// <summary>Requirement 11's checkpoints: 1 with a mandatory evidence (uploaded, verified), 2 without evidence.</summary>
    private void Checkpoints()
    {
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", ActionsNeeded = "Write the policy\nDisplay it", DaAnswer = (string?)null },
               new { RequirementRowId = 11L, Id = 502L, OptionCode = "2", OptionName = "Staff know it", ActionsNeeded = "Train the staff", DaAnswer = "Partial", DaActions = "Train the staff" }]
            : [];
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 11L, Id = 31L, OptionCode = "1", EvidenceName = "Policy", Mandatory = true, Uploaded = true, IsVerified = "Yes" }];
    }

    [Fact]
    public async Task The_page_gets_the_checkpoints_with_their_evidence_and_actions()
    {
        Checkpoints();
        var json = await (await As("ASSESSOR1")).GetFromJsonAsync<JsonElement>(Base);
        var list = json.GetProperty("checkpoints");
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(11, list[0].GetProperty("requirementId").GetInt64());
        Assert.Equal(["Write the policy", "Display it"], list[0].GetProperty("actions").EnumerateArray().Select(a => a.GetString()));
        Assert.True(list[0].GetProperty("evidences")[0].GetProperty("mandatory").GetBoolean());
        Assert.Equal("Partial", list[1].GetProperty("desktop").GetProperty("value").GetString());
        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("desktop").ValueKind);
    }

    // 2026-12-07 (the product owner: "apply this for only desktop"): a mandatory document not asked in the ZED MSME app.
    [Fact]
    public async Task A_mandatory_document_not_asked_from_the_unit_does_not_stop_the_desktop_yes()
    {
        Checkpoints();
        _sourceRows = [];   // an application paid before the source rule (2026-12-30)
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
            [new { RequirementRowId = 11L, Id = 31L, OptionCode = "1", SectionCode = "1", RequirementCode = "2", EvidenceName = "Policy", Mandatory = true, Uploaded = false, IsVerified = (string?)null }];
        var client = await As("ASSESSOR1");
        var refused = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("\"Policy\" is not uploaded", await refused.ProblemTitle());

        _host.Sql.Queries[EvidenceAsk.HiddenSql] = _ => [new { SectionCode = "1", RequirementCode = "2", EvidenceName = "Policy" }];
        var ok = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    /// <summary>
    /// 2026-12-30 (rule 59): a case whose only step is the desktop assessment: a Yes needs a remark, never a picture; a document not
    /// asked in the ZED MSME app does not hold it. The desktop part of a case with a visit, and an earlier case, stay as they were.
    /// </summary>
    [Theory]
    [InlineData("Desktop", 1, true)]
    [InlineData("Desktop", 0, false)]          // paid before the rule
    [InlineData("DesktopOnsite", 1, false)]    // the final assessment is the visit
    [InlineData("DesktopRemote", 1, false)]
    public async Task A_yes_of_a_desktop_only_case_needs_a_remark(string flow, int applies, bool needsRemark)
    {
        Checkpoints();
        _sourceRows = [];
        _record = FlowRecord(3, flow);
        _host.Sql.Queries[YesEvidenceRule.AppliesSql] = _ => [applies];
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ => [];
        var client = await As("ASSESSOR1");
        const string first = Base + "/requirements/11/checkpoints/501";
        var bare = await client.PostAsJsonAsync(first, new { answer = "Yes" });
        Assert.Equal(needsRemark ? HttpStatusCode.BadRequest : HttpStatusCode.OK, bare.StatusCode);
        if (needsRemark) Assert.Equal("Checkpoint 1: Yes needs at least one remark.", await bare.ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(first, new { answer = "Yes", remarks = "\u2022 Policy checked" })).StatusCode);
        // Partial and No keep their own rule: the actions needed.
        Assert.Contains("please tick the actions needed", await (await client.PostAsJsonAsync(first, new { answer = "No" })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(first, new { answer = "No", actions = new[] { "Display it" } })).StatusCode);
        var page = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("checkpoints")[0];
        Assert.Equal(needsRemark, page.TryGetProperty("yesNeeds", out var needs) && needs.ValueKind == JsonValueKind.Object);
    }

    /// <summary>2026-12-30 (rule 59): the desktop-only final submit names a Yes left without its remark.</summary>
    [Theory]
    [InlineData("Desktop", 1, false)]
    [InlineData("Desktop", 0, true)]
    [InlineData("DesktopOnsite", 1, true)]
    public async Task The_final_submit_of_a_desktop_only_case_waits_for_the_remark_of_each_yes(string flow, int applies, bool allowed)
    {
        _sourceRows = [];
        _record = FlowRecord(3, flow);
        _host.Sql.Queries[YesEvidenceRule.AppliesSql] = _ => [applies];
        _host.Sql.Queries[global::Zed.Portal.Features.Remote.RemoteAssessmentController.RoundRowsSql] = _ => [new { Id = 11L, Code = "1.2" }];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = _ =>
            [new { RequirementRowId = 11L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", DaAnswer = "Yes", DaRemarks = (string?)null }];
        var check = await (await (await As("ASSESSOR1")).PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        const string open = "These checkpoints are Yes without their evidence or remark: 1.2.1. Please complete them before the final submit.";
        Assert.Equal(!allowed, check.GetProperty("message").GetString() == open);
    }

    [Fact]
    public async Task Assessor_answers_the_checkpoints_and_the_conformance_follows()
    {
        Checkpoints();
        _sourceRows = [];   // an application paid before the source rule (2026-12-30)
        var client = await As("ASSESSOR1");
        var missing = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints", new { answers = new[] { new { id = 501, answer = "Yes" } } });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("Checkpoint 2", await missing.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT");

        var r = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints", new
        {
            answers = new object[]
            {
                new { id = 501, answer = "Yes" },
                new { id = 502, answer = "Partial", actions = new[] { "Train the staff" } },
            },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // The answers and the requirement's conformance in one batch, one transaction.
        var save = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.Contains(CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Desktop, 1), save.Name);
        Assert.Contains("EXEC dbo.SP_ASSESSMENT_DA_UPDATE_REQUIREMENT @Id = @cId, @Conformance = @cConformance, @AssessorRemark = @cAssessorRemark;", save.Name);
        Assert.EndsWith("COMMIT;", save.Name);
        Assert.Equal(["501:Yes", "502:Partial"], new[] { 0, 1 }.Select(i => FakeSql.Arg(save.Args, "Id" + i) + ":" + FakeSql.Arg(save.Args, "Answer" + i)));
        Assert.Equal("Train the staff", FakeSql.Arg(save.Args, "Actions1"));
        Assert.Equal("ASSESSOR1", FakeSql.Arg(save.Args, "AnsweredBy"));
        Assert.Equal(("11", "No", "2. Partial: Train the staff."),
            (FakeSql.Arg(save.Args, "cId"), FakeSql.Arg(save.Args, "cConformance"), FakeSql.Arg(save.Args, "cAssessorRemark")));

        // The old Yes / No conformance is refused for a requirement with checkpoints.
        var direct = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" });
        Assert.Contains("checkpoint by checkpoint", await direct.ProblemTitle());

        // Another assessor's record, and a requirement of another unit, are refused.
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR2")).PostAsJsonAsync(Base + "/requirements/11/checkpoints", new { answers = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/requirements/99/checkpoints", new { answers = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("AGENCY1")).PostAsJsonAsync(Base + "/requirements/11/checkpoints", new { answers = Array.Empty<object>() })).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.Empty(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT"));
    }

    [Theory]
    [InlineData(5, 0, 0)]  // submitted to the agency
    [InlineData(4, 1, 1)]  // NC 1 raised, not yet answered by the MSME
    [InlineData(1, 0, 0)]  // MSME has not submitted yet
    public async Task Changes_are_refused_when_the_desktop_verification_is_closed(int status, int nc, int nc1)
    {
        _record = Record(status, nc, nc1);
        var client = await As("ASSESSOR1");
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Done", eligibleForHigherLevel = "Yes" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_ASSESSMENT_DA_UPDATE") || c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    [Fact]
    public async Task Nc_round_answered_by_the_msme_is_open_but_only_for_ids_of_that_round()
    {
        _record = Record(status: 4, nc: 1, nc1: 2);
        var client = await As("ASSESSOR1");
        // Requirement 11 is of round 0, so it can no longer be changed.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/site-exterior/validate", new { isVerified = "Yes" })).StatusCode);
    }

    [Fact]
    public async Task Final_submit_uses_the_procedures_nc_decision_and_mails_the_msme_without_a_password()
    {
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "" })).StatusCode);
        // 2026-12-14 (the user): the "eligible for higher level certification" Yes / No is required, and kept on the case (0166).
        var noAnswer = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "All checked" });
        Assert.Equal(HttpStatusCode.BadRequest, noAnswer.StatusCode);
        Assert.Equal("Please select whether the MSME is eligible for higher level certification.", await noAnswer.ProblemTitle());
        Assert.Empty(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT"));

        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "All checked", isNcRaised = "0", eligibleForHigherLevel = "Yes" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var saved = _host.Sql.Calls.Single(c => c.Name == DesktopAssessmentController.SaveEligibleSql);
        Assert.Equal("Yes", FakeSql.Arg(saved.Args, "Value"));
        var call = DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT").Single();
        Assert.Equal(Zed, FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("All checked", FakeSql.Arg(call.Args, "AssessorRemarks"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("unit@x.test", mail.To);
        Assert.StartsWith("First Non-conformance(s) raised", mail.Subject);
        Assert.DoesNotContain("Msme#Secret1", mail.HtmlBody);
        // 2026-11-16: the level's NC rounds and days (Bronze, Desktop only, nothing stored: 5 rounds, 30 days).
        Assert.Contains("first attempt out of total 5 attempts", mail.HtmlBody);
        Assert.Contains("within a period of 30 days", mail.HtmlBody);
    }

    /// <summary>
    /// 2026-12-17 (certification test): the desktop's last NC round with items still No goes to partial rejection (7): the confirm
    /// step and the answer say so (not "Data Updated"), and the agency and the unit are mailed instead of an NC mail.
    /// </summary>
    [Fact]
    public async Task The_desktop_s_last_nc_round_with_items_still_no_is_a_partial_rejection()
    {
        object Nc5(int status) => new
        {
            // At 7 the procedure writes NcCount 6, the legacy "past the NC rounds" marker (migration 0198).
            ZedId = Zed, Certification = "Bronze", CertificationStatus = status, NcCount = status == 7 ? 6 : 5, NcStatus = 2, Nc1Status = 2, Nc2Status = 2, Nc3Status = 2, Nc4Status = 2,
            Nc5Status = 2, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = (string?)null, CoAssessorId = (string?)null,
        };
        _record = Nc5(4);
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }], [new { RaisedForNc = 1 }]);
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Monitoring.PartialRejection.LevelDaysSql] = _ => [new { Code = "Bronze", PartialRejectDays = (int?)7 }];
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Acme", AgencyName = "Agency One", AgencyEmailId = "agency@x.test" }]);
        _host.Sql.Procs["SP_ASSESSMENT_DA_FINAL_SUBMIT"] = _ => { _record = Nc5(7); return FakeSql.Sets(); };
        var client = await As("ASSESSOR1");

        var check = await (await client.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("raisesNc").GetBoolean());
        Assert.Equal("Partial", check.GetProperty("summary").GetProperty("outcome").GetString());
        Assert.Equal(7, check.GetProperty("summary").GetProperty("reviewDays").GetInt32());

        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "NC 5 reviewed", eligibleForHigherLevel = "No" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var by = DateTime.Today.AddDays(7).ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        Assert.StartsWith($"Assessment submitted. The NCs were not closed in NC 5, the last NC round: the case is partially rejected. The agency reviews it by {by};",
            (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(["agency@x.test", "unit@x.test"], _host.Email.Sent.Select(m => m.To).Order().ToArray());
        Assert.Contains("desktop verification", _host.Email.Sent.Single(m => m.To == "unit@x.test").HtmlBody);
        Assert.DoesNotContain(_host.Email.Sent, m => m.Subject.Contains("Non-conformance"));
    }

    /// <summary>
    /// 2026-12-22 (the user: "Till the clearance of the case, it could not be rejected"): the final submit that would partially reject
    /// the case waits while the ZED team's open major / critical observation holds it (the confirm step says why), then goes through.
    /// </summary>
    [Fact]
    public async Task A_partial_rejection_waits_for_an_open_quality_observation()
    {
        object Nc5(int status) => new
        {
            ZedId = Zed, Certification = "Bronze", CertificationStatus = status, NcCount = status == 7 ? 6 : 5, NcStatus = 2, Nc1Status = 2, Nc2Status = 2, Nc3Status = 2, Nc4Status = 2,
            Nc5Status = 2, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
            SiteAssessorId = (string?)null, CoAssessorId = (string?)null,
        };
        _record = Nc5(4);
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }], [new { RaisedForNc = 1 }]);
        _host.Sql.Procs["SP_ASSESSMENT_DA_FINAL_SUBMIT"] = _ => { _record = Nc5(7); return FakeSql.Sets(); };
        var open = 1;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [open];
        var client = await As("ASSESSOR1");
        var held = global::Zed.Portal.Features.Staff.Quality.QualityObservations.RejectionHeldMessage(1);

        var check = await (await client.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal(held, check.GetProperty("message").GetString());
        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "NC 5 reviewed", eligibleForHigherLevel = "No" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(held, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");

        // Answered (or closed): the observation no longer holds it.
        open = 0;
        check = await (await client.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean());
        r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "NC 5 reviewed", eligibleForHigherLevel = "No" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    /// <summary>
    /// 2026-12-24 (the user: "Yes" to a mail when work waits for the agency's check): a final submit without an NC mails the agency,
    /// and a mail server that refuses does not undo the submit.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_final_submit_without_an_nc_mails_the_agency(bool mailFails)
    {
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }]);
        _host.Sql.Procs["SP_ASSESSMENT_DA_FINAL_SUBMIT"] = _ => { _record = Record(status: 5); return FakeSql.Sets(); };
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EmailId = "unit@x.test", EnterpriseName = "Acme", AgencyName = "Agency One", AgencyEmailId = "agency@x.test" }]);
        _host.Email.Fail = mailFails ? new InvalidOperationException("refused") : null;
        var client = await As("ASSESSOR1");
        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "All checked", eligibleForHigherLevel = "Yes" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        if (mailFails) { Assert.Empty(_host.Email.Sent); return; }
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("agency@x.test", mail.To);
        Assert.StartsWith("Bronze desktop verification submitted, waiting for your check - ", mail.Subject);
        Assert.Contains("Dear Agency One", mail.HtmlBody);
        Assert.Contains("It is waiting for your quality check.", mail.HtmlBody);
        Assert.DoesNotContain("Msme#", mail.HtmlBody);
    }

    /// <summary>2026-12-22: an observation does not hold a final submit that raises an NC or goes to the quality check (only rejections).</summary>
    [Fact]
    public async Task An_open_quality_observation_does_not_hold_an_nc_round()
    {
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [2];
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 1 }]);
        var client = await As("ASSESSOR1");
        var check = await (await client.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(check.GetProperty("allowed").GetBoolean());
        Assert.True(check.GetProperty("raisesNc").GetBoolean());
    }

    /// <summary>2026-11-16 (approved): the NC mail names the rounds and days the Admin set for the level (migration 0086).</summary>
    [Fact]
    public async Task The_nc_mail_names_the_levels_rounds_and_days()
    {
        _host.Sql.Queries[global::Zed.Portal.Features.CertLevels.LevelNcRules.ReadSql] = _ => [new global::Zed.Portal.Features.CertLevels.LevelNcRules.Row("Bronze", 3, 20)];
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "All checked", isNcRaised = "0", eligibleForHigherLevel = "Yes" })).StatusCode);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Contains("first attempt out of total 3 attempts", mail.HtmlBody);
        Assert.Contains("(all 3 attempts)", mail.HtmlBody);
        Assert.Contains("within a period of 20 days", mail.HtmlBody);
        Assert.DoesNotContain("5 attempts", mail.HtmlBody);
    }

    [Fact]
    public async Task Final_submit_is_refused_while_the_procedure_reports_missing_checks()
    {
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 0, ErrorMessage = "You may have missed assessment of one or more products. Please review." }], [new { RaisedForNc = 0 }]);
        var client = await As("ASSESSOR1");
        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Done", eligibleForHigherLevel = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("missed assessment of one or more products", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    /// <summary>
    /// 2026-12-15 (migration 0180): the legacy procedure's "missed ... Exemptions" check holds the submit only where the exemption is
    /// asked, a flow with a step after the desktop; a desktop-only case is never offered it, so it submits.
    /// </summary>
    [Theory]
    [InlineData("Desktop", true)]
    [InlineData("DesktopOnsite", false)]
    public async Task Missing_exemptions_hold_the_final_submit_only_where_the_exemption_is_asked(string flow, bool submits)
    {
        _record = FlowRecord(3, flow);
        _host.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 0, ErrorMessage = "You may have missed assessment of one or more Exemptions. Please review." }], [new { RaisedForNc = 0 }]);
        var client = await As("ASSESSOR1");
        var r = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Done", eligibleForHigherLevel = "Yes" });
        Assert.Equal(submits, _host.Sql.Calls.Any(c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT"));
        if (!submits) Assert.Contains("one or more Exemptions", await r.ProblemTitle());
    }

    /// <summary>
    /// 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): one checkpoint
    /// at a time; the requirement stays Pending until the last one, which sets the conformance with the dialog's procedure.
    /// </summary>
    [Fact]
    public async Task Assessor_answers_checkpoint_by_checkpoint_and_the_last_one_sets_the_conformance()
    {
        Checkpoints();
        _sourceRows = [];   // an application paid before the source rule (2026-12-30)
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: false)] = _ => ["Policy seen"];
        var client = await As("ASSESSOR1");

        // Partial without its actions: the dialog's rule.
        var bad = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/502", new { answer = "Partial" });
        Assert.Contains("please tick the actions needed", await bad.ProblemTitle());
        var notMine = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/999", new { answer = "Yes" });
        Assert.Equal("Invalid request.", await notMine.ProblemTitle());

        // Checkpoint 1 answered first; checkpoint 2 (stored Partial) makes the requirement complete only with a new answer for 1:
        // here 2 already has an answer, so answering 1 completes it.
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("No", body.GetProperty("conformance").GetString());
        var save = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.Equal(["501:Yes", "502:Partial"], new[] { 0, 1 }.Select(i => FakeSql.Arg(save.Args, "Id" + i) + ":" + FakeSql.Arg(save.Args, "Answer" + i)));
        Assert.Equal("Train the staff", FakeSql.Arg(save.Args, "Actions1"));
        // The assessor's own remarks are kept (no summary written over them).
        Assert.Equal(("11", "No", "Policy seen"), (FakeSql.Arg(save.Args, "cId"), FakeSql.Arg(save.Args, "cConformance"), FakeSql.Arg(save.Args, "cAssessorRemark")));

        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("AGENCY1")).PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/requirements/99/checkpoints/501", new { answer = "Yes" })).StatusCode);
    }

    /// <summary>
    /// 2026-12-30 (rule 56, the user: "If there are 10 evidences, he has to open all, then only conformance marking will be visible"):
    /// a checkpoint waits for its own documents only; one without documents is answered as usual.
    /// </summary>
    [Fact]
    public async Task A_checkpoint_is_answered_only_after_all_its_documents_were_opened()
    {
        Checkpoints();
        _sourceRows = [];
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: false)] = _ => ["Policy seen"];
        object[] unopened = [new { Id = 31L, EvidenceName = "Policy" }];
        _host.Sql.Queries[OpenedDocuments.UnopenedSql] = args => Mine(args, 11) ? unopened : [];
        var client = await As("ASSESSOR1");

        foreach (var answer in new object[] { new { answer = "Yes" }, new { answer = "No", actions = new[] { "Display it" } } })
        {
            var refused = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", answer);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("Please open every document before answering: Policy.", await refused.ProblemTitle());
        }
        Assert.Contains("Policy", await (await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 501, answer = "Yes" }, new { id = 502, answer = "Partial", actions = new[] { "Train the staff" } } } })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));

        // Checkpoint 2 has no document: not held by checkpoint 1's.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/502", new { answer = "Yes" })).StatusCode);
        unopened = [];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" })).StatusCode);
    }

    [Fact]
    public async Task A_requirement_without_checkpoints_waits_for_its_documents_too()
    {
        _sourceRows = [];
        object[] unopened = [new { Id = 31L, EvidenceName = "Policy" }];
        _host.Sql.Queries[OpenedDocuments.UnopenedSql] = args => Mine(args, 11) ? unopened : [];
        var client = await As("ASSESSOR1");
        Assert.Equal("Please open every document before answering: Policy.",
            await (await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" })).ProblemTitle());
        unopened = [];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/requirements/11/conformance", new { conformance = "Yes" })).StatusCode);
    }

    /// <summary>2026-12-30 (rule 57): Hindi letters and the rupee sign are refused in every text the desktop assessor types; nothing is saved.</summary>
    [Fact]
    public async Task Hindi_letters_are_refused_in_every_remark_of_the_desktop_assessor()
    {
        Checkpoints();
        _sourceRows = [];
        const string hindi = "\u092e\u0947\u0930\u093e \u0928\u093e\u092e";
        var client = await As("ASSESSOR1");
        foreach (var (path, body) in new (string, object)[]
        {
            ("/requirements/11/checkpoints/501", new { answer = "No", actions = new[] { "Display it" }, remarks = hindi }),
            ("/requirements/11/checkpoints", new { answers = new object[] { new { id = 501, answer = "Yes" }, new { id = 502, answer = "Partial", actions = new[] { "Train the staff" }, remarks = hindi } } }),
            ("/requirements/11/assessor-remarks", new { remarks = hindi }),
            ("/products/21/validate", new { isVerified = "No", remarks = hindi }),
            ("/site-exterior/validate", new { isVerified = "No", remarks = "Cost \u20b9500" }),
            ("/final-submit", new { remarks = hindi }),
        })
        {
            var r = await client.PostAsJsonAsync(Base + path, body);
            Assert.True(r.StatusCode == HttpStatusCode.BadRequest, path);
            Assert.Contains("Please use English letters", await r.ProblemTitle());
        }
        _record = FlowRecord(3, "DesktopOnsite");   // a desktop-only case has no exemption
        var exemption = await client.PostAsync(Base + "/sections/41/exemption", ExemptionForm("Yes", "https://www.bis.gov.in/1", hindi, ("shot.png", Png, "image/png")));
        Assert.Contains("Please use English letters", await exemption.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_ASSESSMENT_DA_UPDATE_PRODUCT" or "SP_ASSESSMENT_DA_UPDATE_SITE_EXTERIOR" or "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    /// <summary>
    /// 2026-12-22 (migration 0264; approved NC review design, the user: "In a particular checkpoint, till all evidences are not being
    /// opened, their respective conformance level should not be visible"): an NC round's checkpoint is answered only after the
    /// assessor opened every file of its reply (the requirement's document and the checkpoint's own photos), each recorded per file.
    /// </summary>
    [Fact]
    public async Task An_nc_checkpoint_is_answered_only_after_every_file_of_its_reply_was_opened()
    {
        Checkpoints();
        _sourceRows = [];   // an NC round has no source check (2026-12-30)
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: false)] = _ => ["Policy seen"];
        var viewed = new HashSet<(string, long)> { ("evidence", 71) };
        _host.Sql.Queries[NcReplyViews.FilesSql] = args => FakeSql.Arg(args, "Id") == "11" && FakeSql.Arg(args, "ZedId") == Zed
            ? new (string Kind, long Id, string? Option, string File, string? Ext)[]
              { ("evidence", 71, null, "EV71", null), ("photo", 81, "1", "p81", "jpg"), ("photo", 82, "1", "p82", "jpg"), ("photo", 83, "2", "p83", "jpg") }
                .Select(f => (object)new { Kind = f.Kind, Id = f.Id, OptionCode = f.Option, FileName = f.File, Extension = f.Ext,
                    Viewed = viewed.Contains((f.Kind, f.Id)) && FakeSql.Arg(args, "UserId") == "ASSESSOR1" })
            : [];
        _host.Sql.Executes[NcReplyViews.MarkSql] = (_, args) =>
        {
            var key = (FakeSql.Arg(args, "Kind")!, long.Parse(FakeSql.Arg(args, "Id")!, System.Globalization.CultureInfo.InvariantCulture));
            if (FakeSql.Arg(args, "ZedId") != Zed || key.Item2 is not (71 or 81 or 82 or 83)) return 0;
            viewed.Add(key);
            return 1;
        };
        var client = await As("ASSESSOR1");

        // 1 of 3 files of checkpoint 1 opened (its document; its two photos not yet): refused, nothing saved.
        var refused = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("Open all evidences of the unit's reply to answer conformance (1 of 3 opened).", await refused.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        // The whole-requirement save is held the same way.
        Assert.Contains("(1 of 3 opened)", await (await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints",
            new { answers = new object[] { new { id = 501, answer = "Yes" }, new { id = 502, answer = "Partial", actions = new[] { "Train the staff" } } } })).ProblemTitle());

        // 2 of 3: still refused.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/nc-viewed", new { kind = "photo", id = 81 })).StatusCode);
        Assert.Contains("(2 of 3 opened)", await (await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" })).ProblemTitle());

        // 3 of 3: answered. Checkpoint 2's photo is not checkpoint 1's.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/nc-viewed", new { kind = "photo", id = 82 })).StatusCode);
        var ok = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/501", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var mark = _host.Sql.Calls.Last(c => c.Name == NcReplyViews.MarkSql);
        Assert.Equal(("photo", "82", "ASSESSOR1", "Bronze"), (FakeSql.Arg(mark.Args, "Kind"), FakeSql.Arg(mark.Args, "Id"), FakeSql.Arg(mark.Args, "UserId"), FakeSql.Arg(mark.Args, "Certification")));

        // A file not of the unit's NC reply, an unknown kind, and another role: refused.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Base + "/nc-viewed", new { kind = "photo", id = 999 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/nc-viewed", new { kind = "selfie", id = 81 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("AGENCY1")).PostAsJsonAsync(Base + "/nc-viewed", new { kind = "photo", id = 83 })).StatusCode);
        Assert.DoesNotContain((NcReplyViews.Photo, 83L), viewed);
    }

    [Fact]
    public async Task A_checkpoint_answered_before_the_others_is_saved_alone_and_the_requirement_stays_pending()
    {
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 501L, OptionCode = "1", OptionName = "Has a quality policy", ActionsNeeded = "Write the policy", DaAnswer = (string?)null },
               new { RequirementRowId = 11L, Id = 502L, OptionCode = "2", OptionName = "Staff know it", ActionsNeeded = "Train the staff", DaAnswer = (string?)null }]
            : [];
        _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ => [];
        var client = await As("ASSESSOR1");
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/checkpoints/502", new { answer = "No", actions = new[] { "Train the staff" } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("conformance").ValueKind);
        var one = Assert.Single(_host.Sql.Calls, c => c.Name == CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Desktop, 0));
        Assert.Equal(("502", "No", "Train the staff"), (FakeSql.Arg(one.Args, "Id0"), FakeSql.Arg(one.Args, "Answer0"), FakeSql.Arg(one.Args, "Actions0")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
    }

    /// <summary>2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets").</summary>
    [Fact]
    public async Task Assessor_remarks_are_points_and_the_final_submit_needs_them_on_every_decided_requirement()
    {
        var client = await As("ASSESSOR1");
        Assert.Equal("Please enter at least one remark.", await (await client.PostAsJsonAsync(Base + "/requirements/11/assessor-remarks", new { remarks = " \n • \n" })).ProblemTitle());
        var r = await client.PostAsJsonAsync(Base + "/requirements/11/assessor-remarks", new { remarks = "• Policy displayed\n\n- Staff aware \n" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == RequirementRemarks.UpdateSql(site: false));
        Assert.Equal(("11", "Policy displayed\nStaff aware"), (FakeSql.Arg(update.Args, "Id"), FakeSql.Arg(update.Args, "Remarks")));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("AGENCY1")).PostAsJsonAsync(Base + "/requirements/11/assessor-remarks", new { remarks = "x" })).StatusCode);

        _host.Sql.Queries[RequirementRemarks.MissingSql(site: false)] = _ => ["1.2", "3.1"];
        var check = await (await client.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal("Assessor remarks are needed for 2 requirements: 1.2, 3.1. Please add them before the final submit.", check.GetProperty("message").GetString());
        var submit = await client.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, remarks = "Done", eligibleForHigherLevel = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, submit.StatusCode);
        Assert.Contains("Assessor remarks are needed", await submit.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_FINAL_SUBMIT");
    }

    [Fact]
    public async Task A_second_final_submit_that_waited_for_the_first_is_refused_and_the_procedure_runs_once()
    {
        using var submitting = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _host.Sql.Procs["SP_ASSESSMENT_DA_FINAL_SUBMIT"] = _ =>
        {
            submitting.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            _record = Record(status: 4, nc: 1, nc1: 1);   // NC 1 raised, waiting for the MSME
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
        var client = await As("ASSESSOR1");
        var body = new { checklist = AssessorTicks, remarks = "All checked", eligibleForHigherLevel = "No" };

        var first = Task.Run(() => client.PostAsJsonAsync(Base + "/final-submit", body));
        Assert.True(submitting.Wait(TimeSpan.FromSeconds(10)));
        var before = Volatile.Read(ref reads);
        // The double click: it passes the state check (still status 3) while the first submit runs, and waits for it.
        var second = Task.Run(() => client.PostAsJsonAsync(Base + "/final-submit", body));
        for (var i = 0; i < 400 && Volatile.Read(ref reads) == before; i++) await Task.Delay(25);
        release.Set();

        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        var r = await second;
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(DesktopAssessmentController.AlreadySubmitted, await r.ProblemTitle());
        // One submit: the procedure ran once (no second run in the fresh NC round) and one NC mail went out.
        Assert.Single(DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_FINAL_SUBMIT"));
        Assert.Single(_host.Email.Sent);
    }

    // ------------------------------------------------------------------ exemption from the remote / site assessment

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];

    /// <summary>The exemption form: Yes / No, the verification URL, remarks and screenshots (2026-12-09, migration 0156).</summary>
    private static MultipartFormDataContent ExemptionForm(string value, string? url = null, string? remarks = null, params (string Name, byte[] Content, string Type)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent(value), "IsAssessmentExcempted" } };
        if (url is not null) form.Add(new StringContent(url), "Url");
        if (remarks is not null) form.Add(new StringContent(remarks), "Remarks");
        foreach (var (name, content, type) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue(type);
            form.Add(part, "Files", name);
        }
        return form;
    }

    private static MultipartFormDataContent ProofForm() =>
        ExemptionForm("Yes", "https://www.bis.gov.in/certificate/123", "ISO certificate checked on the BIS site", ("shot.png", Png, "image/png"));

    private IEnumerable<object?> ExemptionSaves() => _host.Sql.Calls.Where(c => c.Name == ExemptionProofs.SaveSql).Select(c => c.Args);

    /// <summary>
    /// 2026-12-03 (the owner: "applicable for all flow with Desktop + Onsite"): a parameter can be exempted in every case whose flow
    /// has a remote or onsite step after the desktop, Bronze included; a Desktop-only case has nothing to be exempted from.
    /// </summary>
    [Fact]
    public async Task Exemption_is_for_cases_with_a_remote_or_onsite_step_on_every_level()
    {
        var assessor = await As("ASSESSOR1");
        // Bronze without a stored flow = Desktop only (the level's default).
        Assert.Equal(HttpStatusCode.Forbidden, (await assessor.PostAsync(Base + "/sections/41/exemption", ProofForm())).StatusCode);
        Assert.False((await assessor.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canExempt").GetBoolean());

        _record = FlowRecord(3, "DesktopOnsite");
        Assert.Equal(HttpStatusCode.OK, (await assessor.PostAsync(Base + "/sections/41/exemption", ProofForm())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await assessor.PostAsync(Base + "/sections/99/exemption", ExemptionForm("No"))).StatusCode);
        var call = ExemptionSaves().Single();
        Assert.Equal("41", FakeSql.Arg(call, "IdText"));
        Assert.Equal("Yes", FakeSql.Arg(call, "Value"));
        Assert.True((await assessor.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canExempt").GetBoolean());

        // The master admin only withdraws (Yes -> No); 2026-12-14 (the user): at any status until the onsite opening meeting
        // (during the desktop assessment too), never on a rejected case; on Bronze too.
        var admin = await As("MADMIN");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canWithdrawExemption").GetBoolean());
        _record = FlowRecord(9, "DesktopOnsite");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        _openingMeetings = 1;
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        _openingMeetings = 0;
        _record = FlowRecord(7, "DesktopOnsite");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        _record = FlowRecord(5, "DesktopRemote");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Base + "/sections/41/exemption", ProofForm())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        // Past the first final submit the assessor cannot change it.
        Assert.Equal(HttpStatusCode.Forbidden, (await assessor.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await assessor.PostAsync(Base + "/sections/41/exemption", ProofForm())).StatusCode);

        _record = FlowRecord(5, "Desktop");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
    }

    /// <summary>
    /// 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot for
    /// the same"): Yes without a valid http(s) URL or without a screenshot is refused, as are files that are not PDF / JPG / PNG.
    /// Nothing is saved or written then.
    /// </summary>
    [Fact]
    public async Task Exemption_yes_needs_a_verification_url_and_a_screenshot()
    {
        _record = FlowRecord(3, "DesktopOnsite");
        var assessor = await As("ASSESSOR1");
        var url = Base + "/sections/41/exemption";
        var shot = ("shot.png", Png, "image/png");

        async Task<string?> Refused(MultipartFormDataContent form)
        {
            var r = await assessor.PostAsync(url, form);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return await r.ProblemTitle();
        }

        Assert.Equal("Please enter the verification URL.", await Refused(ExemptionForm("Yes", null, null, shot)));
        Assert.Equal("Please enter the verification URL.", await Refused(ExemptionForm("Yes", "   ", null, shot)));
        foreach (var bad in new[] { "www.bis.gov.in", "ftp://bis.gov.in/x", "javascript:alert(1)", "https://", "https://bis.gov.in/a b" })
            Assert.StartsWith("Please enter a valid verification URL", await Refused(ExemptionForm("Yes", bad, null, shot)));
        Assert.StartsWith("The verification URL must be at most", await Refused(ExemptionForm("Yes", "https://bis.gov.in/" + new string('a', 500), null, shot)));
        Assert.Equal("Please upload at least one screenshot of the verification.", await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1")));
        Assert.StartsWith("Remarks must be at most", await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1", new string('r', 1001), shot)));
        // The evidence validation's file checks: the content must be a PDF / JPG / PNG, as its name says, under 2 MB, at most 5.
        Assert.NotNull(await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1", null, ("shot.png", Encoding.ASCII.GetBytes("MZ exe"), "image/png"))));
        Assert.NotNull(await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1", null, ("shot.html", Pdf, "application/pdf"))));
        var big = new byte[EvidenceUploads.MaxFileBytes + 1];
        Pdf.CopyTo(big, 0);
        Assert.NotNull(await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1", null, ("big.pdf", big, "application/pdf"))));
        Assert.NotNull(await Refused(ExemptionForm("Yes", "https://bis.gov.in/c/1", null, Enumerable.Range(1, 6).Select(i => ($"s{i}.png", Png, "image/png")).ToArray())));
        // No takes no screenshots.
        Assert.Equal("Screenshots are uploaded only when the parameter is exempted.", await Refused(ExemptionForm("No", null, null, shot)));

        Assert.Empty(ExemptionSaves());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_UPDATE_PARAMETER");
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads")));
    }

    /// <summary>2026-12-09: only a parameter with a "Validation required" evidence may be exempted, whatever the page sends.</summary>
    [Fact]
    public async Task Exemption_needs_a_validation_required_evidence()
    {
        _record = FlowRecord(3, "DesktopOnsite");
        _validationRequired = 0;
        var r = await (await As("ASSESSOR1")).PostAsync(Base + "/sections/41/exemption", ProofForm());
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("This parameter has no evidence that needs validation, so it cannot be exempted.", await r.ProblemTitle());
        Assert.Empty(ExemptionSaves());
    }

    /// <summary>
    /// 2026-12-09: Yes saves the URL, the remarks, who and the screenshots (generated names, beside the evidence screenshots, served
    /// only to users who may see the record) with the legacy exemption flag in one statement.
    /// </summary>
    [Fact]
    public async Task Exemption_yes_saves_the_proof()
    {
        _record = FlowRecord(3, "DesktopOnsite");
        var assessor = await As("ASSESSOR1");
        var r = await assessor.PostAsync(Base + "/sections/41/exemption",
            ExemptionForm("Yes", "  https://www.bis.gov.in/certificate/123  ", "Checked", ("..\\evil.png", Png, "image/png"), ("cert.pdf", Pdf, "application/pdf")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var folder = Path.Combine(_host.StorageRoot, "Uploads", "DA", Zed, "Bronze", "1.Exemption");
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(2, files.Count);
        Assert.Matches(@"^Screenshot_\d{17}_1\.png$", files[0]);
        Assert.Matches(@"^Screenshot_\d{17}_2\.pdf$", files[1]);

        var call = ExemptionSaves().Single();
        Assert.Equal("Yes", FakeSql.Arg(call, "Value"));
        Assert.Equal("41", FakeSql.Arg(call, "Id"));
        Assert.Equal("https://www.bis.gov.in/certificate/123", FakeSql.Arg(call, "Url"));
        Assert.Equal("Checked", FakeSql.Arg(call, "Remarks"));
        Assert.Equal("ASSESSOR1", FakeSql.Arg(call, "UserId"));
        Assert.Equal(string.Join('|', files), FakeSql.Arg(call, "Screenshots"));
        // The legacy procedure is called inside the statement, with the Id and value only (with the ZED ID it would reset the status).
        Assert.Contains("EXEC dbo.SP_ASSESSMENT_DA_UPDATE_PARAMETER @Id = @IdText, @IsAssessmentExcempted = @Value;", ExemptionProofs.SaveSql);

        var path = Base + "/files/Uploads/DA/ZEDMSME000001/Bronze/1.Exemption/" + files[0];
        Assert.Equal(HttpStatusCode.OK, (await assessor.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await As("AGENCY1")).GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR2")).GetAsync(path)).StatusCode);
    }

    /// <summary>
    /// 2026-12-09: going back to No (the Master Admin's withdrawal at status 8 here) keeps the proof and marks it withdrawn; the page
    /// shows the proof with the parameter, the withdrawn one too.
    /// </summary>
    [Fact]
    public async Task Withdrawing_an_exemption_keeps_the_proof_marked_withdrawn()
    {
        _record = FlowRecord(8, "DesktopOnsite");
        var admin = await As("MADMIN");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Base + "/sections/41/exemption", ExemptionForm("No"))).StatusCode);
        var call = ExemptionSaves().Single();
        Assert.Equal("No", FakeSql.Arg(call, "Value"));
        Assert.Equal("MADMIN", FakeSql.Arg(call, "UserId"));
        Assert.Null(FakeSql.Arg(call, "Url"));
        Assert.Null(FakeSql.Arg(call, "Screenshots"));
        // The No branch only stamps the withdrawal: the URL, remarks and screenshots stay.
        var no = ExemptionProofs.SaveSql[ExemptionProofs.SaveSql.IndexOf("ELSE", StringComparison.Ordinal)..];
        Assert.Contains("SET ExemptionWithdrawnBy = @UserId, ExemptionWithdrawnOn = GETDATE()", no);
        Assert.DoesNotContain("ExemptionUrl", no);
        Assert.DoesNotContain("ExemptionScreenshots", no);

        _proofs = [new
        {
            Id = 41L, SectionCode = "1", IsAssessmentExcempted = "No", ExemptionUrl = "https://www.bis.gov.in/certificate/123", ExemptionRemarks = "Checked",
            ExemptionScreenshots = "Screenshot_20261209101010101_1.png|Screenshot_20261209101010101_2.pdf", ExemptedBy = "ASSESSOR1",
            ExemptedOn = new DateTime(2026, 12, 9, 10, 10, 10), ExemptionWithdrawnBy = "MADMIN", ExemptionWithdrawnOn = new DateTime(2026, 12, 10, 9, 0, 0),
        }];
        var section = (await admin.GetFromJsonAsync<JsonElement>(Base)).GetProperty("sections")[0];
        var proof = section.GetProperty("Exemption");
        Assert.Equal("https://www.bis.gov.in/certificate/123", proof.GetProperty("Url").GetString());
        Assert.True(proof.GetProperty("Withdrawn").GetBoolean());
        Assert.Equal("MADMIN", proof.GetProperty("WithdrawnBy").GetString());
        var shots = proof.GetProperty("Screenshots");
        Assert.Equal(2, shots.GetArrayLength());
        Assert.Equal(Base + "/files/Uploads/DA/ZEDMSME000001/Bronze/1.Exemption/Screenshot_20261209101010101_1.png", shots[0].GetProperty("Url").GetString());
        Assert.True(shots[1].GetProperty("IsPdf").GetBoolean());
    }

    [Theory]
    [InlineData("https://www.bis.gov.in/certificate/123", true)]
    [InlineData("http://mca.gov.in/x?y=1", true)]
    [InlineData("HTTPS://GST.GOV.IN", true)]
    [InlineData("bis.gov.in", false)]
    [InlineData("mailto:a@b.in", false)]
    [InlineData("file:///c:/x.pdf", false)]
    [InlineData("", false)]
    public void Exemption_url_must_be_http_or_https(string url, bool ok) => Assert.Equal(ok, ExemptionProofs.CheckUrl(url).Error is null);

    private static object FlowRecord(int status, string flow) => new
    {
        ZedId = Zed, Certification = "Bronze", CertificationStatus = status, NcCount = 0, NcStatus = 0, Nc1Status = 0, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
        DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null, CertificationBodyUserId = "AGENCY1",
        SiteAssessorId = (string?)null, CoAssessorId = (string?)null, AssessmentFlow = flow,
    };

    [Fact]
    public async Task Opening_a_document_is_recorded_for_the_assessor_with_its_cookie_identity()
    {
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/opened", new { type = "Other", id = 31 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Base + "/opened", new { type = "Evidence", id = 31 })).StatusCode);
        var call = DaTestUsers.CallsTo(_host.Sql, "SP_ASSESSMENT_DA_UPDATE_TIMESTAMP").Single();
        Assert.Equal("ASSESSOR1", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("3", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Null(FakeSql.Arg(call.Args, "PhotoType"));
    }

    // ------------------------------------------------------------------ evidence upload

    private static MultipartFormDataContent EvidenceForm(string verified, string? source, string? remarks, params (string Name, byte[] Content)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent(verified), "IsVerified" } };
        if (source is not null) form.Add(new StringContent(source), "SourceOfValidation");
        if (remarks is not null) form.Add(new StringContent(remarks), "Remarks");
        foreach (var (name, content) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(part, "Files", name);
        }
        return form;
    }

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF");

    [Fact]
    public async Task Evidence_upload_accepts_only_pdf_and_images_up_to_2_mb()
    {
        var client = await As("ASSESSOR1");
        var url = Base + "/evidences/31/validate";

        var noFile = await client.PostAsync(url, EvidenceForm("Yes", "GST portal", null));
        Assert.Equal(HttpStatusCode.BadRequest, noFile.StatusCode);

        var fake = await client.PostAsync(url, EvidenceForm("Yes", "GST portal", null, ("report.pdf", Encoding.ASCII.GetBytes("MZ this is an exe"))));
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);

        var wrongName = await client.PostAsync(url, EvidenceForm("Yes", "GST portal", null, ("report.html", Pdf)));
        Assert.Equal(HttpStatusCode.BadRequest, wrongName.StatusCode);

        var big = new byte[EvidenceUploads.MaxFileBytes + 1];
        Pdf.CopyTo(big, 0);
        var tooBig = await client.PostAsync(url, EvidenceForm("Yes", "GST portal", null, ("big.pdf", big)));
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);

        var noSource = await client.PostAsync(url, EvidenceForm("Yes", null, null, ("report.pdf", Pdf)));
        Assert.Equal(HttpStatusCode.BadRequest, noSource.StatusCode);

        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == SourceValidation.SaveSql);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads")));
    }

    [Fact]
    public async Task Evidence_upload_is_stored_under_a_generated_name_in_the_legacy_folder()
    {
        var client = await As("ASSESSOR1");
        var r = await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("Yes", "GST portal", null, ("..\\..\\evil.pdf", Pdf)));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var folder = Path.Combine(_host.StorageRoot, "Uploads", "DA", Zed, "Bronze", "1.2.3");
        var file = Assert.Single(Directory.GetFiles(folder));
        Assert.Matches(@"^Screenshot_\d{17}_1\.pdf$", Path.GetFileName(file));
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(file));
        Assert.False(File.Exists(Path.Combine(_host.StorageRoot, "evil.pdf")));

        var call = Assert.Single(_host.Sql.Calls, c => c.Name == SourceValidation.SaveSql);
        Assert.Equal(("31", Zed, "Yes", "GST portal", Path.GetFileName(file)), (FakeSql.Arg(call.Args, "Id"), FakeSql.Arg(call.Args, "ZedId"),
            FakeSql.Arg(call.Args, "Value"), FakeSql.Arg(call.Args, "Source"), FakeSql.Arg(call.Args, "File0")));

        // The stored screenshot is served to users who may see the record, and only to them.
        var path = "/files/Uploads/DA/ZEDMSME000001/Bronze/1.2.3/" + Path.GetFileName(file);
        var get = await client.GetAsync(Base + path);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("nosniff", get.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR2")).GetAsync(Base + path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await As("AGENCY1")).GetAsync(Base + path)).StatusCode);
    }

    [Fact]
    public async Task Evidence_upload_of_an_evidence_of_another_record_is_refused()
    {
        var client = await As("ASSESSOR1");
        var r = await client.PostAsync(Base + "/evidences/99/validate", EvidenceForm("Yes", "GST portal", null, ("report.pdf", Pdf)));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads")));
    }

    [Theory]
    [InlineData("/files/mobileapi/Photos/ZEDMSME000002/Bronze/Evidences/1.pdf")]   // another MSME's folder
    [InlineData("/files/mobileapi/Photos/ZEDMSME000001/Silver/Evidences/1.pdf")]   // another certification
    [InlineData("/files/Uploads/Documents/ZEDMSME000001/Bronze/x/a.pdf")]          // not an assessment folder
    [InlineData("/files/mobileapi/Photos/ZEDMSME000001/Bronze/..%2F..%2F..%2Fweb.config")]
    [InlineData("/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/1.exe")]
    public async Task File_requests_outside_the_records_folders_are_not_found(string path)
    {
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + path)).StatusCode);
    }

    [Fact]
    public async Task Moved_photos_are_found_in_the_certified_folder()
    {
        var dir = Path.Combine(_host.StorageRoot, "mobileapi", "CertifiedPhotos", Zed, "Bronze", "Evidences");
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, "5551.pdf"), Pdf);
        var client = await As("ASSESSOR1");
        var r = await client.GetAsync(Base + "/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/5551.pdf");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
    }

    // ------------------------------------------------------------------ 2026-12-30: rules 51 and 52 (documents checked at their source)

    private void PolicyEvidence(bool uploaded, string? verified) => _host.Sql.Queries[CheckpointAnswers.EvidenceSql("dbo")] = _ =>
        [new { RequirementRowId = 11L, Id = 31L, OptionCode = "1", SectionCode = "1", RequirementCode = "2", EvidenceName = "Policy", Mandatory = true, Uploaded = uploaded, IsVerified = verified }];

    private const string FirstCheckpoint = Base + "/requirements/11/checkpoints/501";

    /// <summary>Rule 51: the unit did not upload the document; the assessor found it at its source, so Yes is allowed.</summary>
    [Fact]
    public async Task A_missing_document_checked_at_its_source_allows_yes()
    {
        Checkpoints();
        PolicyEvidence(uploaded: false, verified: null);
        _sourceRows = [SourceRow(uploaded: false, opened: false)];
        var client = await As("ASSESSOR1");
        var refused = await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" });
        Assert.Equal("Checkpoint 1: please check \"Policy\" at its source first (source and proof file).", await refused.ProblemTitle());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("Yes", "Fire department portal", null, ("noc.pdf", Pdf)))).StatusCode);
        PolicyEvidence(uploaded: false, verified: "Yes");
        _sourceRows = [SourceRow(uploaded: false, opened: false, verified: "Yes", proof: true, source: "Fire department portal")];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" })).StatusCode);
    }

    /// <summary>Rule 52: a sent document needs its source too, unless its parameter's exemption already has the proof; earlier applications go on as before.</summary>
    [Fact]
    public async Task A_sent_document_needs_its_source_or_the_exemptions_proof()
    {
        Checkpoints();
        PolicyEvidence(uploaded: true, verified: null);
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Partial", actions = new[] { "Display it" } })).StatusCode);

        _sourceRows = [SourceRow(exempted: true)];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" })).StatusCode);
        var shown = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("evidences").EnumerateArray().Single(e => e.GetProperty("Id").GetInt32() == 31);
        Assert.True(shown.GetProperty("CheckAtSource").GetBoolean() && shown.GetProperty("SourceGiven").GetBoolean() && shown.GetProperty("SourceFromExemption").GetBoolean());

        _sourceRows = [];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("Yes", "x", null, ("a.pdf", Pdf)))).StatusCode);
    }

    /// <summary>Rule 52: not valid needs remarks, makes the checkpoint No and the requirement non-conforming, and Yes is refused after it.</summary>
    [Fact]
    public async Task A_document_not_valid_makes_the_requirement_non_conforming()
    {
        Checkpoints();
        PolicyEvidence(uploaded: true, verified: null);
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("No", null, null))).StatusCode);
        _sourceRows = [SourceRow(opened: false)];
        Assert.Equal("Please open the document before you check it.",
            await (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("No", null, "Expired in 2025"))).ProblemTitle());

        // What the database holds once the verdict is written (read again in the same transaction).
        _sourceRows = [SourceRow(verified: "No")];
        PolicyEvidence(uploaded: true, verified: "No");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("No", null, "Expired in 2025"))).StatusCode);
        var answer = Assert.Single(_host.Sql.Calls, c => c.Name == CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Desktop, 0));
        Assert.Equal(("501", "No", "Expired in 2025"), (FakeSql.Arg(answer.Args, "Id0"), FakeSql.Arg(answer.Args, "Answer0"), FakeSql.Arg(answer.Args, "Remarks0")));
        var decision = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("EXEC dbo.SP_ASSESSMENT_DA_UPDATE_REQUIREMENT"));
        Assert.Equal("No", FakeSql.Arg(decision.Args, "cConformance"));
        Assert.Equal("Checkpoint 1: \"Policy\" was marked not valid, so the answer cannot be Yes.",
            await (await client.PostAsJsonAsync(FirstCheckpoint, new { answer = "Yes" })).ProblemTitle());
    }

    /// <summary>Rule 52, "nothing is entered twice": the exemption takes the source and the files of the document already checked.</summary>
    [Fact]
    public async Task The_exemption_can_use_the_proof_of_its_document()
    {
        _record = FlowRecord(3, "DesktopOnsite");
        var client = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Base + "/evidences/31/validate", EvidenceForm("Yes", "https://www.bis.gov.in/123", null, ("a.pdf", Pdf)))).StatusCode);
        var name = FakeSql.Arg(_host.Sql.Calls.Single(c => c.Name == SourceValidation.SaveSql).Args, "File0")!;
        MultipartFormDataContent Use() { var f = ExemptionForm("Yes"); f.Add(new StringContent("31"), "FromEvidence"); return f; }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Base + "/sections/41/exemption", Use())).StatusCode);   // not checked yet

        _sourceRows = [SourceRow(verified: "Yes", proof: true, source: "https://www.bis.gov.in/123")];
        _host.Sql.Queries[SourceValidation.FilesSql] = _ => [name];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Base + "/sections/41/exemption", Use())).StatusCode);
        var save = ExemptionSaves().Single();
        Assert.Equal(("https://www.bis.gov.in/123", name), (FakeSql.Arg(save, "Url"), FakeSql.Arg(save, "Screenshots")));
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(Path.Combine(_host.StorageRoot, "Uploads", "DA", Zed, "Bronze", "1.Exemption", name)));
    }
}
