using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.SiteReview;

namespace Zed.Main.Api.Tests.Staff;

public sealed class SiteReviewTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/site-review/ZEDMSME000001/Silver";
    private const string Host = "https://loginzed.msme.gov.in";
    private readonly TestHost _host = new();

    private object _record = Record(15, 1);

    private static object Record(int status, int nc, string? flow = null) => new
    {
        ZedId = Zed, Certification = "Silver", CertificationStatus = status, NcCount = nc, NcStatus = 0, AssessmentFlow = flow,
        Nc1Status = 2, Nc2Status = 0, Nc3Status = 0, Nc4Status = 0, Nc5Status = 0,
        DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null,
        CertificationBodyUserId = "AGENCYSV", SiteAssessorId = "ASSESSORSV", CoAssessorId = (string?)null, IsAutoReject = (bool?)null,
    };

    public SiteReviewTests()
    {
        DaTestUsers.Install(_host.Sql);
        _host.Sql.Queries[AssessmentRecords.CertificationSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver" ? [_record] : [];

        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = args =>
        {
            if (FakeSql.Arg(args, "ZedId") != Zed) return FakeSql.Sets([]);
            var sets = new List<IEnumerable<object>>
            {
                new[] { new { ZedId = Zed, Certification = "Silver", PUnitName = "Unit 1", CertificationStatus = 15, NcCount = 1, PhotosPath = (string?)null,
                    AgencyName = "Agency SV", CertificationBodyUserId = "AGENCYSV", SiteAssessorId = "ASSESSORSV", SiteAssessorName = "Site One",
                    SaAssessorRemarks = "All good", ModeOfAssessment = "Onsite Assessment", Password = "Secret#1", UnitSpocMobileNo = "9999999999" } },
                new[] { new { Id = 21, ProductName = "Bolt", Exported = "No", ProductPhoto = "p1.jpg", ProductDescriptionPhoto = "d1.pdf", IsSaVerified = "Yes", SaAssessorRemarks = "ok" } },
                new[] { new { ModeOfAssessment = "SA", RawMaterialName = "Steel", Percentage = "10", CountryName = "X", Id = 1 } },
                new[] { new { Id = 41, SectionCode = "1", SectionName = "Leadership", IsAssessmentExcempted = "No", OfiComments = "ofi", AllotedAssessorId = "ASSESSORSV", AllotedAssessorName = "Site One", AssessorRank = "Lead Assessor" } },
                new[] { new { Id = 11, SectionCode = "1", RequirementCode = "2", RequirementId = "R12", SaConformance = "Yes", SaAssessorRemarks = "fine" } },
                Array.Empty<object>(), Array.Empty<object>(),
                new[] { new { Id = 31, SectionCode = "1", RequirementCode = "2", EvidenceId = 5551, EvidenceName = "Policy", SyncedDate = "May 01, 2024" } },
                new[] { new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos", IsVerified = "Yes", AssessorRemarks = "ok", Latitude = "28.6" } },
                new[] { new { Latitude = "28.6", Longitude = "77.2", SaLatitude = "28.7", SaLongitude = "77.3" } },
            };
            while (sets.Count < 22) sets.Add([]);
            // Set 22: the ESG check list (after the screenshots, set 21, for a level with a visit).
            sets.Add([new { Code = "E1", Question = "Waste policy?", Answer = "Yes", IfYesQuestion = "Since when?", IfYesAnswer = "2024", CheckListType = "ESG", Secret = "x" },
                      new { Code = "S1", Question = "Safety gear?", Answer = "No", IfYesQuestion = (string?)null, IfYesAnswer = (string?)null, CheckListType = "SOCIAL/OHS", Secret = "x" }]);
            sets.Add([new { ConsultantId = "ASSESSORSV", RowNumber = 1, TimeStamps = new DateTime(2026, 10, 1), LoginTime = "10:00:00", LogoutTime = "18:00:00", NoOfHours = 8, NoOfMinutes = 0,
                LoginPhotoId1 = "55", LoginPhotoId = $"{Host}/mobileapi/Attendance/{Zed}/Silver/55.jpg", LogoutPhotoId1 = (string?)null, LogoutPhotoId = $"{Host}/mobileapi/Attendance/{Zed}/Silver/.jpg" }]);
            sets.Add([new { ConsultantId = "ASSESSORSV", AssessorType = "Assessor" }]);
            return FakeSql.Sets([.. sets]);
        };
        // 2026-11-16: the attendance comes from the table itself (set 23 above is no longer read: it dropped every punch after an NC).
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.SiteReview.SiteAttendance.Sql] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] :
        [
            new global::Zed.Portal.Features.Staff.SiteReview.SiteAttendance.Punch { ConsultantId = "ASSESSORSV", AttendanceType = "LOGIN", Stamp = "Oct 01, 2026 10:00 AM", PhotoId = "55", AssessorName = "Site One" },
        ];

        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = args =>
        {
            if (FakeSql.Arg(args, "ZedId") != Zed || FakeSql.Arg(args, "RoleId") == "17") return FakeSql.Sets([]);
            return FakeSql.Sets(
                [new { Id = 1, name = "Site Exterior Photo", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/ext.jpg", Latitude = "1" }],
                [new { Id = 71, Comments = "Opening", MeetingType = "Open Meeting", Latitude = "1" }],
                [new { Name = "Owner", Designation = "MD", MobileNo = "9999999999" }],
                [], [],
                [new { Id = 2, src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/open.jpg" }],
                [new { Id = 3, name = "Shop floor", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/SiteTour/9.jpg" },
                 new { Id = 4, name = "Foreign", src = $"{Host}/mobileapi/SaPhotos/ZEDMSME000002/Silver/SiteTour/9.jpg" }],
                [new { Id = 5, name = "Evidence", RequirementId = "R12", SectionCode = "1", RequirementCode = "2", Photo = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/SiteTour/10.jpg", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/SiteTour/10.jpg" }],
                [],
                [new { Id = 22, ProductName = "New nut", Exported = "Yes" }],
                [],
                [new { Id = 6, ProductId = 21, name = "Product", PhotoType = "ProductPhotos", PhotoExtension = "jpg", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/BasicInfo/6.jpg" },
                 new { Id = 8, ProductId = 21, name = "Product Description Photo", PhotoType = "ProductDescriptionPhotos", PhotoExtension = "pdf", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/BasicInfo/8.pdf" }],
                [new { Id = 7, PhotoPath = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/ASSESSORSV.jpg", src = "javascript:alert(1)" }]);
        };

        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS_NC"] = _ => FakeSql.Sets(
            [new { Id = 23, ProductName = "Bolt", NcCount = 1, ProductParentId = "21", SaProductPhoto = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/BasicInfo/n.jpg", SaProductDescriptionPhoto = "x.pdf", IsSaVerified = "No" }],
            [new { Id = 42, SectionCode = "1", SectionName = "Leadership" }],
            [new { Id = 12, SectionCode = "1", RequirementCode = "2", SaConformance = "No", MsmeComments = "Fixed" }],
            [], [],
            [new { Id = 32, SectionCode = "1", RequirementCode = "2", EvidenceId = 6661, EvidenceName = "Proof", NcCount = 1, SyncedDate = "May 02, 2024" }],
            [new { Id = 91, PhotoId = "888", PhotoType = "SiteExteriorPhotos", IsVerified = "Yes" }],
            [new { Id = 81, SaAssessorRemarks = "NC comments" }]);
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> As(string user) => DaTestUsers.SignInAsync(_host, user);

    // ------------------------------------------------------------------ access

    [Fact]
    public async Task Review_page_needs_a_signed_in_user()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/site-review/site-verification")).StatusCode);
    }

    [Fact]
    public async Task Roles_without_the_page_are_forbidden()
    {
        var admin = await As("ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(Base)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_ASSESSMENT_"));
    }

    [Fact]
    public async Task Another_agency_cannot_open_the_record()
    {
        var other = await As("AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_SA_DETAILS");
    }

    [Fact]
    public async Task Bronze_has_no_site_assessment_page()
    {
        var client = await As("MADMIN");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/site-review/ZEDMSME000001/Bronze")).StatusCode);
    }

    [Fact]
    public async Task Procedures_get_the_user_from_the_cookie()
    {
        var client = await As("AGENCYSV");
        (await client.GetAsync(Base + "?userId=MADMIN&roleId=7")).EnsureSuccessStatusCode();
        var call = _host.Sql.Calls.Single(c => c.Name == "SP_ASSESSMENT_SA_DETAILS");
        Assert.Equal("AGENCYSV", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("2", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "Certification"));
    }

    // ------------------------------------------------------------------ data

    /// <summary>2026-11-30 (the owner, option A): an onsite assessment's site tour by the Admin's sections (the ten defaults here).</summary>
    [Fact]
    public async Task An_onsite_assessments_site_tour_comes_with_its_sections()
    {
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        var sections = json.GetProperty("siteTourSections");
        Assert.Equal(SiteTourSections.Defaults.Count, sections.GetArrayLength());
        Assert.Equal("Unit Entrance & Signage", sections[0].GetProperty("title").GetString());
        // "Shop floor" and "Foreign" name no section: the page lists them under "Other photos".
        Assert.All(sections.EnumerateArray(), s => Assert.Empty(s.GetProperty("photoIds").EnumerateArray()));
    }

    /// <summary>2026-12-11 (the user: "ESG section is also missing. The data captured during DA should be visible here").</summary>
    [Fact]
    public async Task The_desktop_assessments_esg_check_list_comes_with_the_page()
    {
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        var esg = json.GetProperty("esgCheckList");
        Assert.Equal(2, esg.GetArrayLength());
        Assert.Equal("Waste policy?", esg[0].GetProperty("Question").GetString());
        Assert.Equal("2024", esg[0].GetProperty("IfYesAnswer").GetString());
        Assert.Equal("SOCIAL/OHS", esg[1].GetProperty("CheckListType").GetString());
        Assert.False(esg[0].TryGetProperty("Secret", out _));
    }

    /// <summary>2026-12-11 (approved NC design): the NC final closure date comes with the record, for the open round's "Reply due".</summary>
    [Fact]
    public async Task The_nc_final_closure_date_comes_with_the_record()
    {
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("msme").GetProperty("NcFinalClosureDt").ValueKind);

        _host.Sql.Queries[SiteReviewController.NcClosureSql] = _ => [new { NcFinalClosureDt = (DateTime?)new DateTime(2027, 2, 2) }];
        json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        Assert.StartsWith("2027-02-02", json.GetProperty("msme").GetProperty("NcFinalClosureDt").GetString());
    }

    /// <summary>2026-12-15 (the user): a partial rejection comes with its review window (15 days, then the system rejects it).</summary>
    [Fact]
    public async Task A_partial_rejection_comes_with_its_review_window()
    {
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        Assert.False(json.TryGetProperty("partialRejection", out _));

        _record = Record(17, 6);
        _host.Sql.Queries[PartialRejection.DateSql] = _ => [new { CertificationStatusDate = (DateTime?)new DateTime(2027, 3, 1, 10, 30, 0) }];
        json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        var w = json.GetProperty("partialRejection");
        Assert.StartsWith("2027-03-01T10:30", w.GetProperty("on").GetString());
        Assert.StartsWith("2027-03-16T00:00", w.GetProperty("reviewBy").GetString());
        Assert.StartsWith("2027-03-17T00:00", w.GetProperty("rejectsOn").GetString());
    }

    /// <summary>
    /// 2026-12-15 (the user: "I have not raised any NC for site tour and not provided any comment"): SP_ASSESSMENT_RA_FINAL_SUBMIT
    /// copies the final-submit comment into the site exterior photos' remark column; that comment is not sent as their remark.
    /// </summary>
    [Fact]
    public async Task Review_page_does_not_show_the_final_submit_comment_as_the_site_exterior_remark()
    {
        _host.Sql.Queries[SiteReviewController.SiteFinalCommentSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Remark") == "All good" ? new object[] { 1 } : new object[] { 0 };
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("msme").GetProperty("SaAssessorRemarks").ValueKind);
    }

    /// <summary>
    /// 2026-12-21 (migration 0263): the unit's reply to each raised checkpoint of the round (comment, camera photos with their stamp)
    /// for the page to show under that checkpoint; a photo name that is not a plain file name is dropped.
    /// </summary>
    [Fact]
    public async Task Review_page_returns_the_units_reply_to_each_raised_checkpoint()
    {
        _host.Sql.Queries[NcCheckpointReplies.RepliesSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", Comment = "Chart signed", RepliedOn = (DateTime?)new DateTime(2026, 12, 21, 16, 5, 0) }]
            : [];
        _host.Sql.Queries[NcCheckpointReplies.PhotosSql] = _ =>
        [
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", PhotoId = "c1", Extension = "jpg", TimeStamp = "Dec 21, 2026 4:05 PM",
                Latitude = "22.3", Longitude = "70.8", Id = 5L },
            new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", PhotoId = "../x", Extension = "jpg", TimeStamp = (string?)null,
                Latitude = (string?)null, Longitude = (string?)null, Id = 6L },
        ];

        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);

        var reply = Assert.Single(json.GetProperty("ncCheckpointReplies").EnumerateArray());
        Assert.Equal((1, "1", "2", "3", "Chart signed"), (reply.GetProperty("ncCount").GetInt32(), reply.GetProperty("sectionCode").GetString(),
            reply.GetProperty("requirementCode").GetString(), reply.GetProperty("optionCode").GetString(), reply.GetProperty("comment").GetString()));
        var photo = Assert.Single(reply.GetProperty("photos").EnumerateArray());
        Assert.Equal(Base + "/files/mobileapi/Photos/ZEDMSME000001/Silver/Evidences/c1.jpg", photo.GetProperty("url").GetString());
        Assert.Equal(("Dec 21, 2026 4:05 PM", 22.3), (photo.GetProperty("takenAt").GetString(), photo.GetProperty("latitude").GetDouble()));
    }

    /// <summary>
    /// 2026-12-22 (migration 0264): the NC reply files the signed-in user opened, so after a reload a checkpoint whose files were all
    /// opened stays open; each reply photo carries its row id for the "viewed" call.
    /// </summary>
    [Fact]
    public async Task Review_page_returns_the_reply_files_the_user_opened()
    {
        _host.Sql.Queries[NcCheckpointReplies.RepliesSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", Comment = "Chart signed", RepliedOn = (DateTime?)new DateTime(2026, 12, 21, 16, 5, 0) }]
            : [];
        _host.Sql.Queries[NcCheckpointReplies.PhotosSql] = _ =>
            [new { NcCount = 1, SectionCode = "1", RequirementCode = "2", OptionCode = "3", PhotoId = "c1", Extension = "jpg", TimeStamp = (string?)null,
                Latitude = (string?)null, Longitude = (string?)null, Id = 5L }];
        _host.Sql.Queries[NcReplyViews.ViewedSql] = args => FakeSql.Arg(args, "UserId") == "AGENCYSV"
            ? [new { Kind = "evidence", Id = 71L }, new { Kind = "photo", Id = 5L }, new { Kind = "photo", Id = 5L }]
            : [];

        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);

        var seen = json.GetProperty("ncViewed");
        Assert.Equal([71L], seen.GetProperty("evidences").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Equal([5L], seen.GetProperty("photos").EnumerateArray().Select(x => x.GetInt64()));
        Assert.Equal(5L, json.GetProperty("ncCheckpointReplies")[0].GetProperty("photos")[0].GetProperty("id").GetInt64());
    }

    /// <summary>2026-12-30: the outside picture the app let through carries the mark; without the migration the pictures show as before.</summary>
    [Fact]
    public async Task The_outside_picture_not_confirmed_as_real_is_marked()
    {
        _host.Sql.Queries[SiteReviewController.AppSitePhotosSql] = _ =>
            [new { Id = 71L, Name = "Site Exterior Photo 1", PhotoFileName = "sx1" }, new { Id = 72L, Name = "Site Exterior Photo 2", PhotoFileName = "sx2" }];
        _host.Sql.Queries[OutsidePictures.MarkedSql] = _ => [72L];
        var client = await As("AGENCYSV");
        async Task<List<(long, bool)>> Shown() => (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("saSiteExterior").EnumerateArray()
            .Where(p => p.GetProperty("name").GetString()!.StartsWith("Site Exterior Photo ")).Select(p => (p.GetProperty("id").GetInt64(), p.GetProperty("notConfirmed").GetBoolean())).ToList();
        Assert.Equal([(71L, false), (72L, true)], await Shown());
        _host.Sql.Queries.TryRemove(OutsidePictures.MarkedSql, out _);
        Assert.Equal([(71L, false), (72L, false)], await Shown());
    }

    [Fact]
    public async Task Review_page_returns_shown_columns_and_authorised_addresses()
    {
        var client = await As("AGENCYSV");
        var json = await client.GetFromJsonAsync<JsonElement>(Base);
        var prefix = Base + "/files/";

        var msme = json.GetProperty("msme");
        Assert.Equal("Agency SV", msme.GetProperty("AgencyName").GetString());
        Assert.Equal("All good", msme.GetProperty("SaAssessorRemarks").GetString());
        Assert.False(msme.TryGetProperty("Password", out _));
        Assert.False(msme.TryGetProperty("PhotosPath", out _));
        Assert.False(msme.TryGetProperty("UnitSpocMobileNo", out _));

        Assert.Equal(prefix + "mobileapi/Photos/ZEDMSME000001/Silver/SiteExteriorPhotos/777.jpg", json.GetProperty("daSiteExterior")[0].GetProperty("url").GetString());
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/ext.jpg", json.GetProperty("saSiteExterior")[0].GetProperty("url").GetString());
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/ASSESSORSV.jpg", json.GetProperty("saSelfies")[0].GetProperty("url").GetString());

        // A site tour photo of another MSME, and a script address, are not passed on.
        var tour = json.GetProperty("siteTour");
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg", tour[0].GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Null, tour[1].GetProperty("url").ValueKind);

        var products = json.GetProperty("products");
        Assert.Equal("da", products[0].GetProperty("source").GetString());
        Assert.Equal(prefix + "mobileapi/Photos/ZEDMSME000001/Silver/BasicInfo/p1.jpg", products[0].GetProperty("photoUrl").GetString());
        Assert.Equal("pdf", products[0].GetProperty("descriptionKind").GetString());
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/6.jpg", products[0].GetProperty("photos")[0].GetProperty("url").GetString());
        // 2026-12-15 (the user): the app's description file is in its own column, not among the product photos; a PDF is marked.
        Assert.Equal(1, products[0].GetProperty("photos").GetArrayLength());
        Assert.False(products[0].GetProperty("photos")[0].GetProperty("pdf").GetBoolean());
        var described = products[0].GetProperty("descriptionPhotos");
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/8.pdf", described[0].GetProperty("url").GetString());
        Assert.True(described[0].GetProperty("pdf").GetBoolean());
        Assert.Equal("sa", products[1].GetProperty("source").GetString());

        var requirement = json.GetProperty("requirements")[0];
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/10.jpg", requirement.GetProperty("Photos")[0].GetProperty("url").GetString());
        Assert.Equal(prefix + "mobileapi/Photos/ZEDMSME000001/Silver/Evidences/5551.pdf", json.GetProperty("evidences")[0].GetProperty("FileUrl").GetString());

        var open = json.GetProperty("openMeeting");
        Assert.Equal(71, open.GetProperty("id").GetInt64());
        Assert.Equal("Opening", open.GetProperty("comments").GetString());
        Assert.False(open.GetProperty("participants")[0].TryGetProperty("MobileNo", out _));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("closeMeeting").ValueKind);

        var attendance = json.GetProperty("attendance")[0];
        Assert.Equal(prefix + "mobileapi/Attendance/ZEDMSME000001/Silver/55.jpg", attendance.GetProperty("LoginPhotoUrl").GetString());
        Assert.Equal(JsonValueKind.Null, attendance.GetProperty("LogoutPhotoUrl").ValueKind);
        Assert.Equal(("10:00 AM", "Site One"), (attendance.GetProperty("LoginTime").GetString(), attendance.GetProperty("AssessorName").GetString()));
        Assert.Equal("Site One", json.GetProperty("consultants")[0].GetProperty("AssessorName").GetString());

        var round = json.GetProperty("ncRounds")[0];
        Assert.Equal(1, round.GetProperty("ncCount").GetInt32());
        Assert.Equal(81, round.GetProperty("commentsId").GetInt64());
        Assert.Equal("NC comments", round.GetProperty("assessorComments").GetString());
        Assert.Equal(prefix + "mobileapi/Photos/ZEDMSME000001/Silver/SiteExteriorPhotos/888.jpg", round.GetProperty("photos")[0].GetProperty("url").GetString());
        Assert.Equal(prefix + "mobileapi/SaPhotos/ZEDMSME000001/Silver/BasicInfo/n.jpg", round.GetProperty("products")[0].GetProperty("photoUrl").GetString());
        Assert.Equal(prefix + "mobileapi/Photos/ZEDMSME000001/Silver/Evidences/6661.pdf", round.GetProperty("evidences")[0].GetProperty("FileUrl").GetString());

        var review = json.GetProperty("permissions").GetProperty("review");
        Assert.True(review.GetProperty("finalSubmit").GetBoolean());
        Assert.True(review.GetProperty("editRemarks").GetBoolean());
        Assert.False(json.GetProperty("permissions").GetProperty("assessorOnCurrentPortal").GetBoolean());
    }

    /// <summary>2026-11-17 (staff redesign): the page says "Certified" only for a certified record (status 16 here).</summary>
    [Fact]
    public async Task Review_page_says_whether_the_record_is_certified()
    {
        var client = await As("AGENCYSV");
        Assert.False((await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme").GetProperty("IsCertified").GetBoolean());
        _record = Record(16, 1);
        Assert.True((await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme").GetProperty("IsCertified").GetBoolean());
    }

    /// <summary>2026-11-30: the stage tracker follows the case's own flow (an Onsite only case has no "Desktop verified").</summary>
    [Fact]
    public async Task Review_page_sends_the_cases_flow()
    {
        var client = await As("AGENCYSV");
        _record = Record(15, 0, "Onsite");
        var msme = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme");
        Assert.Equal("Onsite", msme.GetProperty("AssessmentFlow").GetString());
        // 2026-12-19 (approved checkpoint rows design): the checkpoints' parts follow the same flow (site only here).
        Assert.Equal("Onsite", msme.GetProperty("ParametersFlow").GetString());
        // No flow of its own (taken before migration 0117): the level's (Silver: Desktop + Onsite by default).
        _record = Record(15, 0);
        msme = (await client.GetFromJsonAsync<JsonElement>(Base)).GetProperty("msme");
        Assert.Equal("DesktopOnsite", msme.GetProperty("AssessmentFlow").GetString());
        Assert.Equal("DesktopOnsite", msme.GetProperty("ParametersFlow").GetString());
    }

    [Fact]
    public async Task Qc_sees_no_names_and_no_site_data()
    {
        var qc = await As("QC1");
        var json = await qc.GetFromJsonAsync<JsonElement>(Base);
        Assert.False(json.GetProperty("msme").TryGetProperty("AgencyName", out _));
        Assert.False(json.GetProperty("sections")[0].TryGetProperty("AllotedAssessorName", out _));
        Assert.Empty(json.GetProperty("siteTour").EnumerateArray());
        Assert.False(json.GetProperty("permissions").GetProperty("review").GetProperty("any").GetBoolean());
    }

    [Fact]
    public async Task Site_assessor_is_sent_to_the_current_portal_for_its_own_actions()
    {
        _record = Record(14, 1);
        var assessor = await As("ASSESSORSV");
        var json = await assessor.GetFromJsonAsync<JsonElement>(Base);
        Assert.True(json.GetProperty("permissions").GetProperty("assessorOnCurrentPortal").GetBoolean());
        Assert.False(json.GetProperty("permissions").GetProperty("review").GetProperty("any").GetBoolean());
    }

    /// <summary>
    /// 2026-12-03 (the owner: "Show the details checkpoint wise as in assessor mobile app"): every viewer gets the checkpoints with
    /// the desktop and site answers, the ticked action items and remarks; the site assessor's actions stay those of the remote API.
    /// </summary>
    [Fact]
    public async Task Review_page_sends_the_checkpoint_answers_with_their_action_items()
    {
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 11L, Id = 701L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy\nTrain the staff",
                DaAnswer = "Yes", SaAnswer = "Partial", SaActions = "Display the policy", SaRemarks = "Not on the gate" }]
            : [];
        foreach (var user in new[] { "AGENCYSV", "ASSESSORSV" })
        {
            if (user == "ASSESSORSV") _record = Record(13, 0);
            var json = await (await As(user)).GetFromJsonAsync<JsonElement>(Base);
            var cp = Assert.Single(json.GetProperty("checkpoints").EnumerateArray());
            Assert.Equal(11, cp.GetProperty("requirementId").GetInt64());
            Assert.Equal("Yes", cp.GetProperty("desktop").GetProperty("value").GetString());
            Assert.Equal("Partial", cp.GetProperty("site").GetProperty("value").GetString());
            Assert.Equal(["Display the policy"], cp.GetProperty("site").GetProperty("actions").EnumerateArray().Select(a => a.GetString()));
            Assert.Equal("Not on the gate", cp.GetProperty("site").GetProperty("remarks").GetString());
            Assert.Equal(2, cp.GetProperty("actions").GetArrayLength());
        }
        // The assessor of the open onsite case is told so (the page then loads its actions from api/staff/remote).
        Assert.True((await (await As("ASSESSORSV")).GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("assessorOnCurrentPortal").GetBoolean());
    }

    /// <summary>Before migration 0039 (or when the answers cannot be read) the page still opens, without checkpoints.</summary>
    [Fact]
    public async Task Review_page_opens_without_checkpoints_when_they_cannot_be_read()
    {
        var json = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        Assert.Empty(json.GetProperty("checkpoints").EnumerateArray());
    }

    [Fact]
    public async Task Master_admin_may_withdraw_exemptions_while_the_site_assessment_is_scheduled()
    {
        _record = Record(8, 0);
        var master = await As("MADMIN");
        var json = await master.GetFromJsonAsync<JsonElement>(Base);
        Assert.True(json.GetProperty("permissions").GetProperty("canWithdrawExemption").GetBoolean());
        Assert.Empty(json.GetProperty("ncRounds").EnumerateArray());
    }

    [Fact]
    public async Task Record_hidden_by_the_procedure_is_not_found()
    {
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets([new { ZedId = "000" }]);
        var client = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base)).StatusCode);
    }

    // ------------------------------------------------------------------ files

    [Fact]
    public async Task App_files_are_found_in_the_assessment_storage_root_of_the_live_layout()
    {
        // Live layout: the apps' files are in the old services folder (Portal:AssessmentStorageRoot), not the site root.
        _host.AssessmentStorageRoot = _host.StorageRoot + "-services";
        var file = Path.Combine(_host.AssessmentStorageRoot, "mobileapi", "SaPhotos", Zed, "Silver", "SiteTour", "9.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [0xFF, 0xD8, 0xFF]);

        var client = await As("AGENCYSV");
        var r = await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/8.jpg")).StatusCode);
    }

    [Fact]
    public async Task Files_are_served_from_the_records_folders_only()
    {
        var file = Path.Combine(_host.StorageRoot, "mobileapi", "SaCertifiedPhotos", Zed, "Silver", "SiteTour", "9.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [0xFF, 0xD8, 0xFF]);
        var foreign = Path.Combine(_host.StorageRoot, "mobileapi", "SaPhotos", "ZEDMSME000002", "Silver", "x.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(foreign)!);
        await File.WriteAllBytesAsync(foreign, [0xFF, 0xD8, 0xFF]);

        var client = await As("AGENCYSV");
        // Not moved yet in the procedure's address, moved on disk: the counterpart folder is tried.
        var r = await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/SiteTour/9.jpg");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("image/jpeg", r.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000002/Silver/x.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/../ZEDMSME000002/Silver/x.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/Web.config")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/files/mobileapi/SaPhotos/ZEDMSME000001/Silver/missing.jpg")).StatusCode);
    }

    // ------------------------------------------------------------------ SA Verification list

    [Fact]
    public async Task Site_verification_lists_the_assessors_units_with_shown_columns()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([new
        {
            ZedId = Zed, Certification = "Silver", CertificationBodyUserId = "AGENCYSV", EnterpriseName = "Acme", UnitAddress = "Plot 4", StateName = "Delhi",
            DesktopReasonForRejection = (string?)null, MobileNo = "9999999999", EmailId = "owner@x.test",
        }]);
        var assessor = await As("ASSESSORSV");
        var json = await assessor.GetFromJsonAsync<JsonElement>("/api/staff/site-review/site-verification?userId=OTHER");
        var call = _host.Sql.Calls.Single(c => c.Name == "SP_ASSESSMENT_ALLOT_LIST");
        Assert.Equal("ASSESSORSV", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("3", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("SA", FakeSql.Arg(call.Args, "AllotmentType"));
        var row = json.GetProperty("rows")[0];
        Assert.Equal("Acme", row.GetProperty("EnterpriseName").GetString());
        Assert.False(row.TryGetProperty("MobileNo", out _));
        Assert.False(row.TryGetProperty("EmailId", out _));

        var agency = await As("AGENCYSV");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/site-review/site-verification")).StatusCode);
    }

    /// <summary>2026-12-14 (the user): the agency's open send back to the site assessor, on the list row and the review page.</summary>
    [Fact]
    public async Task The_agencys_send_back_shows_on_the_site_list_and_page()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([new { ZedId = Zed, Certification = "Silver", CertificationBodyUserId = "AGENCYSV" }]);
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Monitoring.SentBackNote.OpenSql] = _ =>
        [
            new { ZedId = Zed, Certification = "Silver", Id = 7, At = new DateTime(2026, 12, 14), Remarks = "Site tour photos missing",
                  Kind = "SB", ByName = "Master Admin (walkthrough) (MADMINX)", AgencyId = "AGENCYSV", AgencyName = "Agency SV" },
        ];
        var row = (await (await As("ASSESSORSV")).GetFromJsonAsync<JsonElement>("/api/staff/site-review/site-verification")).GetProperty("rows")[0];
        Assert.Equal("Master Admin (walkthrough) (MADMINX)", row.GetProperty("SentBackBy").GetString());
        Assert.Equal("Site tour photos missing", row.GetProperty("SentBackRemarks").GetString());

        var note = (await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base)).GetProperty("sentBack");
        Assert.Equal("Site tour photos missing", note.GetProperty("remarks").GetString());
    }

    [Fact]
    public async Task Site_verification_names_the_agency_the_procedure_only_gives_the_id_of()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([
            new { ZedId = Zed, Certification = "Silver", CertificationBodyUserId = "AGENCYSV" },
            new { ZedId = "ZEDMSME000002", Certification = "Gold", CertificationBodyUserId = "agencysv " },
            new { ZedId = "ZEDMSME000003", Certification = "Gold", CertificationBodyUserId = "GONE" },
        ]);
        _host.Sql.Queries[SiteReviewController.AgencyNamesSql] = _ => [new { UserId = "AGENCYSV", UserName = "Agency SV" }];
        var rows = (await (await As("ASSESSORSV")).GetFromJsonAsync<JsonElement>("/api/staff/site-review/site-verification")).GetProperty("rows");
        Assert.Equal("Agency SV", rows[0].GetProperty("AssessorName").GetString());
        Assert.Equal("Agency SV", rows[1].GetProperty("AssessorName").GetString());
        Assert.Equal(JsonValueKind.Null, rows[2].GetProperty("AssessorName").ValueKind);

        // One query for the distinct agency ids of the list.
        var lookup = Assert.Single(_host.Sql.Calls, c => c.Name == SiteReviewController.AgencyNamesSql);
        Assert.Equal(["AGENCYSV", "GONE"], (IEnumerable<string>)lookup.Args!.GetType().GetProperty("UserIds")!.GetValue(lookup.Args)!);
    }

    /// <summary>The first fifteen result sets as rows that can be replaced.</summary>
    private static List<IEnumerable<object>> Rows(global::Zed.Core.Data.ResultSets sets) => [.. Enumerable.Range(0, 15).Select(i => sets[i].Cast<object>())];

    /// <summary>
    /// 2026-12-30 (the user): the pictures are measured from the site exterior pictures, the unit's own and the assessor's; a meeting
    /// shows the time its picture was taken and the time it was received, and the hours count the earlier of the two.
    /// </summary>
    [Fact]
    public async Task The_site_exterior_pictures_are_the_location_and_the_visit_counts_the_time_received()
    {
        var da = _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"];
        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = args =>
        {
            var sets = Rows(da(args));
            sets[8] = [new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos", Latitude = "28.61", Longitude = "77.21" }];
            sets[9] = [new { Latitude = "20.1", Longitude = "70.1" }];
            return FakeSql.Sets([.. sets]);
        };
        var sa = _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"];
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = args =>
        {
            var sets = Rows(sa(args));
            sets[0] = [new { Id = 9, name = "Site Interior Photo", src = "", Latitude = "1", Longitude = "1" },
                       new { Id = 1, name = "Site Exterior Photo", src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/ext.jpg", Latitude = "28.62", Longitude = "77.22" }];
            sets[3] = [new { Id = 72, Comments = "Closing", MeetingType = "Close Meeting", CreatedDate = "December 30, 2026 16:00 PM" }];
            sets[5] = [new { Id = 2, src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/open.jpg", TimeStamp = "Dec 30, 2026 10:00 AM", CreatedDate = "December 30, 2026 16:00 PM" }];
            sets[8] = [new { Id = 3, src = $"{Host}/mobileapi/SaPhotos/{Zed}/Silver/close.jpg", TimeStamp = "Dec 30, 2026 7:00 PM", CreatedDate = "December 30, 2026 16:00 PM" }];
            return FakeSql.Sets([.. sets]);
        };
        _host.Sql.Queries[global::Zed.Portal.Features.CertLevels.LevelSiteHours.ReadSql] = _ => [new { Code = "Silver", LeastSiteHours = (decimal?)8m, SurveillanceLeastSiteHours = (decimal?)null }];

        var details = await (await As("AGENCYSV")).GetFromJsonAsync<JsonElement>(Base);
        var location = details.GetProperty("location");
        Assert.Equal(("28.61", "77.21", "28.62", "77.22"), (location.GetProperty("Latitude").GetString(), location.GetProperty("Longitude").GetString(),
            location.GetProperty("SaLatitude").GetString(), location.GetProperty("SaLongitude").GetString()));
        var photo = details.GetProperty("closeMeeting").GetProperty("photos")[0];
        Assert.Equal(("Dec 30, 2026 7:00 PM", "December 30, 2026 04:00 PM"), (photo.GetProperty("takenAt").GetString(), photo.GetProperty("createdDate").GetString()));
        var visit = details.GetProperty("visit");
        Assert.Equal((360, 8m, true), (visit.GetProperty("minutes").GetInt32(), visit.GetProperty("leastHours").GetDecimal(), visit.GetProperty("short").GetBoolean()));
    }
}
