using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Core.Assessment;
using Zed.Portal.Features.Remote;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Staff accounts of the remote-assessment tests (role and site-verification sub-role).</summary>
internal static class RemoteTestUsers
{
    // UserId → (RoleId, SiteVerification)
    public static readonly Dictionary<string, (int Role, int Sa)> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ASSESSOR1"] = (3, 1),   // lead assessor of ZEDMSME000001 Silver
        ["ASSESSOR2"] = (3, 1),   // co-assessor
        ["ASSESSOR3"] = (3, 1),   // not allotted
        ["ASSESSORDA"] = (3, 0),  // desktop verification only
        ["AGENCY1"] = (2, 1),
        ["ADMIN1"] = (1, 1),
    };

    public static void Register(TestHost host)
    {
        host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
            FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var u)
                ? FakeSql.Sets([new { UserId = id.ToUpperInvariant(), UserName = id + " name", RoleId = u.Role, Email = "x@y.test" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        host.Sql.Procs["SP_GET_SUB_ROLE"] = args =>
        {
            var u = Users[FakeSql.Arg(args, "UserId")!];
            return FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = u.Sa, FinancialVerification = 0 }]);
        };
    }

    /// <summary>A browser-like client (cookies + XSRF header) for any factory of the test host.</summary>
    public static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string? userId)
    {
        var cookies = new CookieContainer();
        var client = factory.CreateDefaultClient(new Xsrf(cookies, factory.Server.BaseAddress));
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        if (userId is not null)
            (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    private sealed class Xsrf(CookieContainer cookies, Uri baseAddress) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!.IsAbsoluteUri ? request.RequestUri : new Uri(baseAddress, request.RequestUri);
            var header = cookies.GetCookieHeader(uri);
            if (header.Length > 0) request.Headers.Add("Cookie", header);
            if (request.Method != HttpMethod.Get && cookies.GetCookies(uri)["XSRF-TOKEN"] is { } x)
                request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(x.Value));
            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var c in set) cookies.SetCookies(uri, c);
            return response;
        }
    }
}

public sealed class RemoteAssessmentTests : IDisposable
{
    private static readonly string[] AssessorTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private const string Base = "/api/staff/remote/" + Zed + "/Silver";

    private readonly TestHost _host = new();
    private int _status = 9;
    private int _joinRoomStatus;
    private bool _confirmAllowed = true;
    private bool _raisesNc;
    private readonly List<Dictionary<string, object?>> _photos = [];
    private long _nextPhotoId = 1000;
    // Set 8 of SP_ASSESSMENT_DA_DETAILS (the unit's photos, first round).
    private object[] _daPhotoRows = [new { Id = 91L, PhotoType = "Selfie", PhotoId = "7", Latitude = "1.1" }, new { Id = 92L, PhotoType = "ProductPhotos", PhotoId = "8" }];

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
    private static string JpegDataUrl => "data:image/jpeg;base64," + Convert.ToBase64String(Jpeg);

    private int? _coRound;
    private int _onsiteStatus = 9;
    private int _onsiteNc;
    private int _onsiteNc1Status;
    private int _onsiteNc2Status;
    private int _onsiteNc5Status;

    public RemoteAssessmentTests()
    {
        RemoteTestUsers.Register(_host);
        _host.Sql.Queries[RemoteAssessmentController.RecordSql[..60]] = args => (FakeSql.Arg(args, "ZedId"), FakeSql.Arg(args, "Certification")) switch
        {
            (Zed, "Silver") => [new { Id = 5L, ZedId = Zed, Certification = "Silver", CertificationStatus = _status, NcCount = 0, SiteAssessorId = "ASSESSOR1", CoAssessorId = "ASSESSOR2", CoSubmittedRound = _coRound, CoSubmittedBy = "ASSESSOR2", CoSubmittedRemarks = "Mine done", ModeOfAssessment = "Remote Assessment", JoinRoomStatus = _joinRoomStatus }],
            ("ZEDMSME000002", "Silver") => [new { Id = 6L, ZedId = "ZEDMSME000002", Certification = "Silver", CertificationStatus = _onsiteStatus, NcCount = _onsiteNc, SiteAssessorId = "ASSESSOR1", CoAssessorId = (string?)null, ModeOfAssessment = "Onsite Assessment", Nc1Status = _onsiteNc1Status, Nc2Status = _onsiteNc2Status, Nc5Status = _onsiteNc5Status }],
            _ => [],
        };
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "Id") == "51" && FakeSql.Arg(args, "ZedId") == Zed ? [new { Id = 51L, NcCount = 0 }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeProducts"] = args =>
            FakeSql.Arg(args, "Id") == "31" && FakeSql.Arg(args, "ZedId") == Zed ? [new { Id = 31L, NcCount = 0 }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount, IsAssessmentExcempted, SectionCode FROM MsmeSections"] = args =>
            FakeSql.Arg(args, "Id") == "41" && FakeSql.Arg(args, "ZedId") == Zed ? [new { Id = 41L, NcCount = 0 }] : [];
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, MeetingType FROM Meetings"] = args => FakeSql.Arg(args, "ZedId") != Zed ? [] : FakeSql.Arg(args, "Id") switch
        {
            "71" => [new { Id = 71L, MeetingType = "Open Meeting" }],
            "72" => [new { Id = 72L, MeetingType = "Close Meeting" }],
            _ => [],
        };

        _host.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Silver", EnterpriseName = "Acme", PlantAddress = "Plot 4", CertificationStatus = _status, NcCount = 0,
                   SiteAssessorId = "ASSESSOR1", PhotosPath = (string?)null, SaAuditsConducted = "Yes", UserName = "Agency A" }],
            [new { Id = 31L, ProductName = "Valve", Exported = "No", ProductPhoto = "p1.jpg", ProductDescriptionPhoto = "d1.pdf", IsSaVerified = (string?)null }],
            [new { ModeOfAssessment = "DA", RawMaterialName = "Steel", Percentage = "10", CountryName = "X", Id = 3 }],
            [new { Id = 41L, SectionCode = "1", SectionName = "Leadership", iButton = "<b>i</b>", IsAssessmentExcempted = "No", OfiComments = (string?)null, AllotedAssessorId = "ASSESSOR1" }],
            [new { Id = 51L, RequirementId = "R1", SectionCode = "1", RequirementCode = "1", Conformance = "Yes", SaConformance = (string?)null }],
            [new { SectionCode = "1", RequirementCode = "1", OptionCode = "1", OptionName = "Point" }],
            [],
            [new { Id = 81L, SectionCode = "1", RequirementCode = "1", EvidenceName = "Policy", EvidenceId = "E9", SyncedDate = DateTime.Today }],
            [.. _daPhotoRows],
            [new { Latitude = "26.1", Longitude = "80.2" }]);
        _host.Sql.Procs["SP_ASSESSMENT_SA_DETAILS"] = _ => FakeSql.Sets(
            [new { Id = 61L, Name = "Site Exterior Photo", src = @"https://old.example/SaPhotos\ZEDMSME000001\Silver\a.jpg", AssessorId = "ASSESSOR1" }],
            [new { Id = 71L, MeetingType = "Open Meeting", Comments = "Introductions", AssessorId = "ASSESSOR1" }],
            [new { Name = "R Sharma", Designation = "Owner", ZedId = Zed }],
            [new { Id = 72L, MeetingType = "Close Meeting", Comments = (string?)null }],
            [],
            [],
            [
                new { Id = 85L, name = "Shop floor", Photo = "https://old.example/SaPhotos/ZEDMSME000001/Silver/t.jpg", src = "https://old.example/SaPhotos/ZEDMSME000001/Silver/t.jpg", AssessorId = "ASSESSOR1",
                    Latitude = "28.5685772", Longitude = "77.2198576", CreatedDate = (object)new DateTime(2026, 12, 2, 17, 57, 0) },
                new { Id = 86L, name = "Foreign", Photo = "https://old.example/SaPhotos/ZEDMSME000002/Silver/x.jpg", src = "https://old.example/SaPhotos/ZEDMSME000002/Silver/x.jpg", AssessorId = "ASSESSOR1",
                    Latitude = "0", Longitude = "", CreatedDate = (object)"December 02, 2026 17:57 PM" },
            ],
            [new { Id = 95L, RequirementId = "R1", src = "https://old.example/SaPhotos/ZEDMSME000001/Silver/r.jpg", AssessorId = (string?)null }],
            [],
            [],
            [],
            [new { Id = 96L, ProductId = 31L, name = "Product Photo", src = "https://old.example/SaPhotos/ZEDMSME000001/Silver/p.jpg", AssessorId = "ASSESSOR1" }],
            [new { PhotoPath = @"https://old.example/mobileapi//Photos\ZEDMSME000001\Silver\RA\Selfe.jpg", RepresentativeName = "Rep", Designation = "Owner" }]);

        _host.Sql.Procs["SP_ASSESSMENT_RA_UPDATE_PHOTOS"] = args =>
        {
            _photos.Add(new()
            {
                ["Id"] = ++_nextPhotoId, ["Name"] = FakeSql.Arg(args, "Name"), ["Photo"] = "https://old.example" + FakeSql.Arg(args, "Url"),
                ["AssessorId"] = FakeSql.Arg(args, "UserId"), ["TableName"] = FakeSql.Arg(args, "TableName"), ["TargetId"] = FakeSql.Arg(args, "Id"),
            });
            return FakeSql.Sets();
        };
        _host.Sql.Procs["SP_ASSESSMENT_RA_GET_UPDATED_PHOTOS"] = args =>
        {
            var table = FakeSql.Arg(args, "TableName");
            var rows = _photos.Where(p => (string?)p["TableName"] == table && (string?)p["TargetId"] == FakeSql.Arg(args, "Id")).Cast<object>().ToList();
            if (table == "MsmeCertifications")
                rows.Insert(0, new { Id = 85L, Name = "Shop floor", Photo = "https://old.example/SaPhotos/ZEDMSME000001/Silver/t.jpg", AssessorId = "ASSESSOR1" });
            return FakeSql.Sets(rows);
        };
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = _confirmAllowed ? 1 : 0, ErrorMessage = _confirmAllowed ? "" : "You may have missed one or more OFI comments. Please review." }],
            [new { RaisedForNc = _raisesNc ? 1 : 0 }]);
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "owner@acme.test", EnterpriseName = "Acme", PUnitName = "Acme Unit", NcCount = "1", MsmePassword = "msme-secret-pw",
            Password = "agency-secret-pw", CoAssessorPassword = "co-secret-pw", AssessorName = "Lead", AgencyName = "Agency A",
        }]);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private Task<HttpClient> As(string? user) => RemoteTestUsers.SignInAsync(_host, user);

    private (string Name, object? Args) Call(string proc) => _host.Sql.Calls.Last(c => c.Name == proc);

    private bool Called(string proc) => _host.Sql.Calls.Any(c => c.Name == proc);

    [Fact]
    public async Task Anonymous_401_and_wrong_role_or_sub_role_403()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await As(null)).GetAsync(Base)).StatusCode);
        foreach (var user in new[] { "AGENCY1", "ADMIN1", "ASSESSORDA" })
        {
            var client = await As(user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Base)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        }
        Assert.False(Called(RemoteAssessmentController.StartSql));
    }

    [Fact]
    public async Task Only_the_units_assessors_and_remote_mode_units_are_found()
    {
        var other = await As("ASSESSOR3");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Base)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);

        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync("/api/staff/remote/ZEDMSME000002/Silver")).StatusCode); // on-site unit
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/staff/remote/" + Zed + "/Bronze")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync("/api/staff/remote/ZED..%5C..%5Cx/Silver")).StatusCode);
        Assert.False(Called("SP_ASSESSMENT_DA_DETAILS"));
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
    }

    [Fact]
    public async Task Details_return_shown_columns_and_checked_photo_addresses()
    {
        var lead = await As("ASSESSOR1");
        // 2026-11-28 (migration 0120): the Remote Assessment form's site photo, stored as RA/SubmitSelfie writes it.
        _host.Sql.Queries[RemoteAssessmentController.SitePhotoSql] = _ => [new { SitePhotoPath = @"/Photos\ZEDMSME000001\Silver\RA\SiteExterior.jpg" }];
        var body = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal(Base + "/files/mobileapi/Photos/ZEDMSME000001/Silver/RA/SiteExterior.jpg", body.GetProperty("selfies")[0].GetProperty("sitePhotoUrl").GetString());
        var msme = body.GetProperty("msme");
        Assert.Equal("Acme", msme.GetProperty("EnterpriseName").GetString());
        Assert.False(msme.TryGetProperty("SiteAssessorId", out _));
        Assert.False(msme.TryGetProperty("PhotosPath", out _));
        Assert.Equal("ASSESSOR1", FakeSql.Arg(Call("SP_ASSESSMENT_SA_DETAILS").Args, "UserId"));
        Assert.Equal("3", FakeSql.Arg(Call("SP_ASSESSMENT_DA_DETAILS").Args, "RoleId"));

        Assert.Equal(Base + "/files/SaPhotos/ZEDMSME000001/Silver/a.jpg", body.GetProperty("siteExteriorPhotos")[0].GetProperty("url").GetString());
        Assert.False(body.GetProperty("siteExteriorPhotos")[0].TryGetProperty("deletable", out _));   // 2026-12-14: no photo is deleted on the web
        var tour = body.GetProperty("siteTourPhotos");
        Assert.Equal(Base + "/files/SaPhotos/ZEDMSME000001/Silver/t.jpg", tour[0].GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Null, tour[1].GetProperty("url").ValueKind); // another unit's folder
        // 2026-12-03 (the owner): when and where each photo was taken, for the one-line caption; no fix: none.
        Assert.Equal(("28.5685772", "77.2198576", "December 02, 2026 05:57 PM"),
            (tour[0].GetProperty("latitude").GetString(), tour[0].GetProperty("longitude").GetString(), tour[0].GetProperty("createdDate").GetString()));
        Assert.Equal(JsonValueKind.Null, tour[1].GetProperty("latitude").ValueKind);
        Assert.Equal("December 02, 2026 05:57 PM", tour[1].GetProperty("createdDate").GetString());
        Assert.Equal(Base + "/files/mobileapi/Photos/ZEDMSME000001/Silver/RA/Selfe.jpg", body.GetProperty("selfies")[0].GetProperty("url").GetString());

        var product = body.GetProperty("products")[0];
        Assert.Equal("/api/staff/assessment/da/ZEDMSME000001/Silver/files/mobileapi/Photos/ZEDMSME000001/Silver/BasicInfo/p1.jpg", product.GetProperty("PhotoUrl").GetString());
        Assert.Equal("pdf", product.GetProperty("DescriptionKind").GetString());
        Assert.Equal(JsonValueKind.Null, product.GetProperty("ProductDescOpenedTime").ValueKind);
        Assert.Equal(96, product.GetProperty("RemotePhotos")[0].GetProperty("id").GetInt64());
        var requirement = body.GetProperty("requirements")[0];
        Assert.False(requirement.TryGetProperty("RequirementId", out _));
        Assert.False(requirement.GetProperty("RemotePhotos")[0].TryGetProperty("deletable", out _));
        Assert.Equal(1, body.GetProperty("daPhotos").GetArrayLength()); // product photos are shown with the products
        Assert.Equal("Introductions", body.GetProperty("openMeeting").GetProperty("comments").GetString());
        Assert.Equal("R Sharma", body.GetProperty("openMeeting").GetProperty("participants")[0].GetProperty("Name").GetString());
        Assert.False(body.GetProperty("openMeeting").GetProperty("participants")[0].TryGetProperty("ZedId", out _));
        var permissions = body.GetProperty("permissions");
        Assert.True(permissions.GetProperty("canAssess").GetBoolean());
        Assert.False(permissions.TryGetProperty("videoConfigured", out _)); // no video call any more
    }

    /// <summary>
    /// 2026-12-01 (the owner, ZEDM000023 Bronze): the location is the unit's Site Exterior photo coordinates, as the desktop
    /// assessor saw them, not set 9 (the product photo once the case is remote); set 9 only when that photo has none.
    /// </summary>
    [Fact]
    public async Task Location_is_the_site_exterior_photo_coordinates_seen_at_desktop_assessment()
    {
        var lead = await As("ASSESSOR1");
        var fallback = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("location");
        Assert.Equal("26.1", fallback.GetProperty("Latitude").GetString());
        Assert.Equal("80.2", fallback.GetProperty("Longitude").GetString());

        _daPhotoRows =
        [
            new { Id = 90L, PhotoType = "SiteExteriorPhotos", PhotoId = "5", Latitude = "0", Longitude = "0", NcCount = 0 },
            new { Id = 91L, PhotoType = "SiteExteriorPhotos", PhotoId = "6", Latitude = "28.6139", Longitude = "77.2090", NcCount = 0 },
            new { Id = 92L, PhotoType = "ProductPhotos", PhotoId = "8", Latitude = "26.1", Longitude = "80.2", NcCount = 0 },
        ];
        var location = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("location");
        Assert.Equal("28.6139", location.GetProperty("Latitude").GetString());
        Assert.Equal("77.2090", location.GetProperty("Longitude").GetString());
    }

    [Fact]
    public async Task Lead_records_opened_evidences_through_the_desktop_opened_call_as_the_old_page_did()
    {
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount, SectionCode, RequirementCode, EvidenceCode"] = args =>
            FakeSql.Arg(args, "Id") == "81" && FakeSql.Arg(args, "ZedId") == Zed ? [new { Id = 81L, NcCount = 0 }] : [];
        const string Opened = "/api/staff/assessment/da/" + Zed + "/Silver/opened";

        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Opened, new { type = "Evidence", id = 81 })).StatusCode);
        var call = Call("SP_ASSESSMENT_DA_UPDATE_TIMESTAMP").Args;
        Assert.Equal("81", FakeSql.Arg(call, "Id"));
        Assert.Null(FakeSql.Arg(call, "PhotoType"));

        // The old remote page recorded nothing else; closed assessments record nothing. 2026-12-29: the co-assessor's views count too.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Opened, new { type = "ProductDescriptionPhoto", id = 31 })).StatusCode);
        _status = 10;
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Opened, new { type = "Evidence", id = 81 })).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_DA_UPDATE_TIMESTAMP");
        _status = 9;
        Assert.Equal(HttpStatusCode.OK, (await (await As("ASSESSOR2")).PostAsJsonAsync(Opened, new { type = "Evidence", id = 81 })).StatusCode);
    }

    [Fact]
    public async Task Co_assessor_can_view_but_not_assess_and_closed_assessments_are_read_only()
    {
        var co = await As("ASSESSOR2");
        var body = await co.GetFromJsonAsync<JsonElement>(Base);
        Assert.False(body.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        Assert.False(body.GetProperty("siteExteriorPhotos")[0].TryGetProperty("deletable", out _));
        var r = await co.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);

        _status = 15;
        var lead = await As("ASSESSOR1");
        Assert.False((await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        Assert.Equal("This remote assessment is not open.", await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "x" })).ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
    }

    [Fact]
    public async Task There_is_no_video_room_and_the_first_change_starts_the_assessment()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsync(Base + "/join", null)).StatusCode);
        Assert.False(Called(RemoteAssessmentController.StartSql));

        // Viewing does not start it; the lead assessor's first change does (the lists then show the unit as under assessment).
        Assert.Equal(HttpStatusCode.OK, (await lead.GetAsync(Base)).StatusCode);
        Assert.False(Called(RemoteAssessmentController.StartSql));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal("5", FakeSql.Arg(Call(RemoteAssessmentController.StartSql).Args, "Id"));

        // Once started, it is not marked again.
        _joinRoomStatus = 1;
        var before = _host.Sql.Calls.Count(c => c.Name == RemoteAssessmentController.StartSql);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal(before, _host.Sql.Calls.Count(c => c.Name == RemoteAssessmentController.StartSql));
    }

    private List<string> StartLines() => _host.Sql.Calls.Where(c => c.Name == CaseHistory.RecordSql && FakeSql.Arg(c.Args, "StatusType") == CaseHistory.RemoteStarted)
        .Select(c => FakeSql.Arg(c.Args, "Descrip")!).ToList();

    private int StartMails() => _host.Email.Sent.Count(m => m.Subject.StartsWith("Your Remote Assessment has started", StringComparison.Ordinal));

    /// <summary>2026-12-29 (the user, rule 33): "Start Assessment" opens Proceed for the unit, tells it by e-mail and leaves a history line, once.</summary>
    [Fact]
    public async Task Start_assessment_opens_proceed_and_tells_the_unit_once()
    {
        _host.Sql.Executes[RemoteAssessmentController.StartSql] = (_, _) => _joinRoomStatus == 1 ? 0 : _joinRoomStatus = 1;
        var lead = await As("ASSESSOR1");
        var before = (await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("start");
        Assert.False(before.GetProperty("started").GetBoolean());

        var r = await lead.PostAsync(Base + "/start", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Assessment started. The unit can now proceed in the ZED MSME app.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.True((await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("start").GetProperty("started").GetBoolean());
        var mail = Assert.Single(_host.Email.Sent, m => m.Subject.StartsWith("Your Remote Assessment has started", StringComparison.Ordinal));
        Assert.Equal("owner@acme.test", mail.To);
        Assert.Contains("press Proceed", mail.HtmlBody);
        Assert.DoesNotContain("-secret-pw", mail.HtmlBody);
        Assert.StartsWith("Remote assessment started by Lead assessor", Assert.Single(StartLines()));

        // Again, "Join meeting" and the first answer: nothing more is sent or written.
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsync(Base + "/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsync(Base + "/joined", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal((1, 1), (StartMails(), StartLines().Count));
    }

    [Fact]
    public async Task The_first_answer_tells_the_unit_too_when_the_start_was_skipped()
    {
        Assert.Equal(HttpStatusCode.OK, (await (await As("ASSESSOR1")).PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal((1, 1), (StartMails(), StartLines().Count));
    }

    /// <summary>Two calls that both read "not started": only the one whose update changed the row tells the unit.</summary>
    [Fact]
    public async Task A_start_that_lost_the_race_sends_nothing()
    {
        _host.Sql.Executes[RemoteAssessmentController.StartSql] = (_, _) => 0;
        Assert.Equal(HttpStatusCode.OK, (await (await As("ASSESSOR1")).PostAsync(Base + "/start", null)).StatusCode);
        Assert.Equal((0, 0), (StartMails(), StartLines().Count));
    }

    [Fact]
    public async Task Only_the_lead_starts_and_only_an_open_remote_case()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await As(null)).PostAsync(Base + "/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("ASSESSOR2")).PostAsync(Base + "/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR3")).PostAsync(Base + "/start", null)).StatusCode);
        var lead = await As("ASSESSOR1");

        // An onsite case: the app's while it is assessed, not a remote one after it; its page shows no start.
        const string onsite = "/api/staff/remote/ZEDMSME000002/Silver";
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsync(onsite + "/start", null)).StatusCode);
        _onsiteStatus = 13;
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsync(onsite + "/start", null)).StatusCode);
        Assert.False((await lead.GetFromJsonAsync<JsonElement>(onsite)).TryGetProperty("start", out _));
        Assert.False((await lead.GetFromJsonAsync<JsonElement>(onsite + "/unit")).TryGetProperty("start", out _));

        // Past the first assessment nothing is started again; a closed case is refused.
        _status = 13;
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsync(Base + "/start", null)).StatusCode);
        Assert.True((await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("start").GetProperty("started").GetBoolean());
        _status = 15;
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync(Base + "/start", null)).StatusCode);
        Assert.False((await lead.GetFromJsonAsync<JsonElement>(Base)).TryGetProperty("start", out _));
        Assert.False(Called(RemoteAssessmentController.StartSql));
        Assert.Equal((0, 0), (StartMails(), StartLines().Count));
    }

    /// <summary>What the unit sent from the app, for the page that waits for it (the co-assessor sees it too).</summary>
    [Fact]
    public async Task The_page_shows_which_details_of_the_unit_have_arrived()
    {
        static (string?, bool)[] Of(JsonElement start) => [.. start.GetProperty("details").EnumerateArray().Select(d => (d.GetProperty("label").GetString(), d.GetProperty("received").GetBoolean()))];
        var lead = await As("ASSESSOR1");
        var none = await lead.GetFromJsonAsync<JsonElement>(Base + "/unit");
        Assert.Equal([("Representative Name", false), ("Representative Designation", false), ("Representative Selfie", false), ("Site Exterior Photo", false)], Of(none.GetProperty("start")));
        Assert.Equal(0, none.GetProperty("selfies").GetArrayLength());

        _host.Sql.Queries[RemoteAssessmentController.UnitRowSql] = _ => [new { RepresentativeName = "Rep", Designation = "Owner", PhotoPath = @"/Photos\ZEDMSME000001\Silver\RA\Selfe.jpg", SitePhotoPath = (string?)null }];
        var some = await (await As("ASSESSOR2")).GetFromJsonAsync<JsonElement>(Base + "/unit");
        Assert.Equal([true, true, true, false], Of(some.GetProperty("start")).Select(x => x.Item2));
        var selfie = some.GetProperty("selfies")[0];
        Assert.Equal("Rep", selfie.GetProperty("representativeName").GetString());
        Assert.EndsWith("/files/mobileapi/Photos/ZEDMSME000001/Silver/RA/Selfe.jpg", selfie.GetProperty("url").GetString());
    }

    /// <summary>
    /// 2026-12-17 (certification test: a 404 in the browser after the site Final Submit): the window's lease is released once the
    /// onsite case has moved on to the agency (15), for its lead assessor; an assessor not on the case still gets 404.
    /// </summary>
    [Fact]
    public async Task The_lease_is_released_after_the_site_final_submit()
    {
        _onsiteStatus = 15;
        var released = new List<string?>();
        _host.Sql.Executes[global::Zed.Core.Assessment.EditLease.ReleaseSql(global::Zed.Core.Assessment.EditLease.Table.Case)] =
            (_, args) => { released.Add(FakeSql.Arg(args, "Token")); return 1; };
        const string onsite = "/api/staff/remote/ZEDMSME000002/Silver/lease/release";
        var token = TestHost.EditLeaseToken.ToString();
        Assert.Equal(HttpStatusCode.NoContent, (await (await As("ASSESSOR1")).PostAsJsonAsync(onsite, new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR3")).PostAsJsonAsync(onsite, new { token })).StatusCode);
        Assert.Single(released);
    }

    /// <summary>
    /// 2026-12-04 (multi-window protection): a window without the case's edit lease is refused before anything is written, the
    /// start of the assessment included; a stale version is refused with the reload message.
    /// </summary>
    [Fact]
    public async Task A_window_without_the_edit_lease_or_with_a_stale_answer_changes_nothing()
    {
        _host.Sql.Executes[global::Zed.Core.Assessment.EditLease.ClaimSql(global::Zed.Core.Assessment.EditLease.Table.Case)] =
            (_, args) => FakeSql.Arg(args, "Token") == TestHost.EditLeaseToken.ToString() ? 1 : 0;
        var lead = await As("ASSESSOR1");
        var lease = await (await lead.PostAsJsonAsync(Base + "/lease", new { token = TestHost.EditLeaseToken.ToString() })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(lease.GetProperty("editing").GetBoolean());
        Assert.False(Called(RemoteAssessmentController.StartSql));   // taking the lease does not start the assessment

        var other = await As("ASSESSOR1");
        other.DefaultRequestHeaders.Remove(global::Zed.Core.Assessment.EditLease.Header);
        other.DefaultRequestHeaders.Add(global::Zed.Core.Assessment.EditLease.Header, Guid.NewGuid().ToString());
        var refused = await other.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("lease", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.False(Called(RemoteAssessmentController.StartSql));
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "x" })).StatusCode);
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        _host.Sql.Executes[global::Zed.Core.Assessment.AnswerVersions.BatchStart] = (_, _) => throw global::Zed.Core.Assessment.EditConflictException.Stale();
        var stale = await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes", version = "OLD" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(global::Zed.Core.Assessment.EditConflicts.StaleMessage, await stale.ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));   // the procedure runs inside the refused batch only
    }

    /// <summary>2026-11-16 (approved): "Join meeting" by the lead assessor starts the assessment, so the unit's PROCEED opens.</summary>
    [Fact]
    public async Task Joining_the_meeting_starts_the_assessment_for_the_lead_only()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("ASSESSOR2")).PostAsync(Base + "/joined", null)).StatusCode);
        Assert.False(Called(RemoteAssessmentController.StartSql));

        Assert.Equal(HttpStatusCode.OK, (await (await As("ASSESSOR1")).PostAsync(Base + "/joined", null)).StatusCode);
        Assert.Equal("5", FakeSql.Arg(Call(RemoteAssessmentController.StartSql).Args, "Id"));
    }

    [Fact]
    public async Task The_lead_assessor_answers_the_checkpoints_and_the_site_conformance_follows()
    {
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 51L, Id = 701L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy", DaAnswer = "Yes" }]
            : [];
        var lead = await As("ASSESSOR1");
        var page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.Equal("Yes", page.GetProperty("checkpoints")[0].GetProperty("desktop").GetProperty("value").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/requirements/52/checkpoints", new { answers = Array.Empty<object>() })).StatusCode);
        var r = await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints",
            new { answers = new[] { new { id = 701, answer = "Partial", actions = new[] { "Display the policy" } } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var save = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.Contains(CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Site, 0), save.Name);
        Assert.Contains("EXEC dbo.SP_ASSESSMENT_RA_UPDATE_REQUIREMENT ", save.Name);
        Assert.Equal("Partial", FakeSql.Arg(save.Args, "Answer0"));
        Assert.Equal(("51", "No", "1. Partial: Display the policy.", "Silver"),
            (FakeSql.Arg(save.Args, "cId"), FakeSql.Arg(save.Args, "cConformance"), FakeSql.Arg(save.Args, "cAssessorRemark"), FakeSql.Arg(save.Args, "cCertificationType")));
        // The old Yes / No conformance is refused for a requirement with checkpoints.
        Assert.Contains("checkpoint by checkpoint", await (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
    }

    /// <summary>2026-12-02: the lead assessor answers a checkpoint on its row; the last one sets the site conformance, own remarks kept.</summary>
    [Fact]
    public async Task The_lead_assessor_answers_checkpoint_by_checkpoint_and_the_site_remarks_are_required()
    {
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { RequirementRowId = 51L, Id = 701L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy", DaAnswer = "Yes" }]
            : [];
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: true)] = _ => ["Seen at the gate"];
        var lead = await As("ASSESSOR1");
        var r = await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints/701", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Yes", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("conformance").GetString());
        var save = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));
        Assert.Contains(CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Site, 0), save.Name);
        Assert.Equal(("51", "Yes", "Seen at the gate"), (FakeSql.Arg(save.Args, "cId"), FakeSql.Arg(save.Args, "cConformance"), FakeSql.Arg(save.Args, "cAssessorRemark")));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("ASSESSOR2")).PostAsJsonAsync(Base + "/requirements/51/checkpoints/701", new { answer = "Yes" })).StatusCode);

        var remarks = await lead.PostAsJsonAsync(Base + "/requirements/51/assessor-remarks", new { remarks = "• Policy on display\n• Staff aware" });
        Assert.Equal(HttpStatusCode.OK, remarks.StatusCode);
        Assert.Equal("Policy on display\nStaff aware", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == RequirementRemarks.UpdateSql(site: true)).Args, "Remarks"));

        _host.Sql.Queries[RequirementRemarks.MissingSql(site: true)] = _ => ["2.1"];
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal("Assessor remarks are needed for requirement 2.1. Please add them before the final submit.", check.GetProperty("message").GetString());
        Assert.Contains("Assessor remarks are needed", await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
    }

    /// <summary>An onsite unit reviewed on the web after the ZED SA app's closing meeting (status 13).</summary>
    private const string OnsiteUnit = "/api/staff/remote/ZEDMSME000002/Silver";

    /// <summary>
    /// Requirement 51 with checkpoints 701 (site answer Yes) and 702 (site answer No), requirement 54 without checkpoints; the
    /// ZED SA app's own answers (migration 0133) as given, for both units.
    /// </summary>
    private void AppAnswers(string? app701, string? app702, string? app54)
    {
        _onsiteStatus = 13;
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "ZedId") is Zed or "ZEDMSME000002" && FakeSql.Arg(args, "Id") is "51" or "54"
                ? [new { Id = long.Parse(FakeSql.Arg(args, "Id")!), NcCount = 0 }] : [];
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "RequirementId") is null or "51"
            ? [new { RequirementRowId = 51L, Id = 701L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy", SaAnswer = "Yes" },
               new { RequirementRowId = 51L, Id = 702L, OptionCode = "2", OptionName = "Staff trained", ActionsNeeded = "Train the staff", SaAnswer = "No", SaActions = "Train the staff" }]
            : [];
        _host.Sql.Queries[SiteAppAnswers.CheckpointsSql] = _ =>
            new[] { (Id: 701L, Answer: app701), (Id: 702L, Answer: app702) }.Where(a => a.Answer is not null).Select(a => (object)new { a.Id, a.Answer });
        _host.Sql.Queries[SiteAppAnswers.RequirementsSql] = _ => app54 is null ? [] : [new { Id = 54L, Answer = app54 }];
    }

    private bool Saved() => _host.Sql.Calls.Any(c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal) ||
        c.Name == CheckpointAnswers.UpdateSql(CheckpointAnswers.Stage.Site, 0)) || Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT");

    /// <summary>
    /// 2026-12-04 (the product owner: "If yes selected then only he can change in web to partial or no. In case if partial or no
    /// selected he can not make it yes."): the onsite review checks each change against the ZED SA app's own answer.
    /// </summary>
    [Fact]
    public async Task The_onsite_review_lowers_an_app_yes_but_never_raises_an_app_partial_or_no_to_yes()
    {
        AppAnswers(app701: "Yes", app702: "No", app54: "No");
        var lead = await As("ASSESSOR1");
        var page = await lead.GetFromJsonAsync<JsonElement>(OnsiteUnit);
        var shown = page.GetProperty("checkpoints").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetInt64(), c => c.GetProperty("siteApp").GetString());
        Assert.Equal(("Yes", "No"), (shown[701], shown[702]));

        // App No: never Yes, on its row or in the dialog; Partial is allowed.
        var refused = await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints/702", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("Checkpoint 2: the site assessor answered No in the ZED SA app, so it cannot be changed to Yes on the web. It can be Partial or No.",
            await refused.ProblemTitle());
        refused = await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints",
            new { answers = new object[] { new { id = 701, answer = "Yes" }, new { id = 702, answer = "Yes" } } });
        Assert.StartsWith("Checkpoint 2: the site assessor answered No", await refused.ProblemTitle());
        Assert.False(Saved());
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints/702",
            new { answer = "Partial", actions = new[] { "Train the staff" } })).StatusCode);

        // App Yes: lowered to No, then back to Yes.
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints/701",
            new { answer = "No", actions = new[] { "Display the policy" } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints/701", new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints",
            new { answers = new object[] { new { id = 701, answer = "Yes" }, new { id = 702, answer = "No", actions = new[] { "Train the staff" } } } })).StatusCode);

        // A requirement without checkpoints: the app's No cannot be made Yes.
        var requirement = await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/54/conformance", new { conformance = "Yes" });
        Assert.Equal("The site assessor's conformance in the ZED SA app was No, so it cannot be changed to Yes on the web.", await requirement.ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/54/conformance", new { conformance = "No", remarks = "Missing" })).StatusCode);
        Assert.Equal(("54", "No"), (FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT").Args, "Id"), FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT").Args, "Conformance")));
    }

    [Fact]
    public async Task An_app_yes_requirement_is_lowered_and_raised_again_and_no_app_answer_leaves_the_web_free()
    {
        AppAnswers(app701: null, app702: null, app54: "Yes");
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/54/conformance", new { conformance = "No", remarks = "Missing" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/54/conformance", new { conformance = "Yes" })).StatusCode);
        // No app answer for checkpoint 702 (stored No): the web may answer Yes.
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(OnsiteUnit + "/requirements/51/checkpoints/702", new { answer = "Yes" })).StatusCode);
    }

    /// <summary>A remote assessment has no ZED SA app stage: nothing is read and nothing is restricted.</summary>
    [Fact]
    public async Task A_remote_assessment_is_not_restricted_by_app_answers()
    {
        AppAnswers(app701: "No", app702: "No", app54: "No");
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/checkpoints/702", new { answer = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/54/conformance", new { conformance = "Yes" })).StatusCode);
        var page = await lead.GetFromJsonAsync<JsonElement>(Base);
        Assert.All(page.GetProperty("checkpoints").EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("siteApp").ValueKind));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == SiteAppAnswers.CheckpointsSql || c.Name == SiteAppAnswers.RequirementsSql);
    }

    [Fact]
    public async Task Conformance_product_and_site_exterior_are_checked()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/requirements/52/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal("Please enter remarks.", await (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "No" })).ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Maybe" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "no", remarks = " Missing " })).StatusCode);
        var args = Call("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT").Args;
        Assert.Equal(("51", "No", "Missing", "Silver"), (FakeSql.Arg(args, "Id"), FakeSql.Arg(args, "Conformance"), FakeSql.Arg(args, "AssessorRemark"), FakeSql.Arg(args, "CertificationType")));

        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/products/99/validate", new { isVerified = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/products/31/validate", new { isVerified = "Yes" })).StatusCode);
        Assert.Equal("31", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_PRODUCT").Args, "Id"));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/site-exterior/validate", new { isVerified = "No", remarks = "Blurred" })).StatusCode);
        Assert.Equal("No", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR").Args, "IsSaVerified"));
    }

    [Fact]
    public async Task Basic_info_columns_are_allow_listed_and_the_row_id_comes_from_the_record()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "CertificationStatus", value = "15" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaAuditsConducted", value = "Perhaps" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaAuditsConducted", value = "yes", id = 999 })).StatusCode);
        var args = Call("SP_ASSESSMENT_RA_UPDATE_BASIC_INFO").Args;
        Assert.Equal(("5", "Yes", "SaAuditsConducted"), (FakeSql.Arg(args, "Id"), FakeSql.Arg(args, "Response"), FakeSql.Arg(args, "ColumnName")));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaEnergySources", value = "Solar, grid" })).StatusCode);

        // 2026-12-25 (assessor audit): 51 characters in a varchar(50) column was a server error; Hindi was saved as "?".
        var saved = Count("SP_ASSESSMENT_RA_UPDATE_BASIC_INFO");
        Assert.Equal("The value can be at most 50 characters.",
            await (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaManufacturingCapacityUnits", value = new string('x', 51) })).ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaEnergySources", value = "\u0938\u094c\u0930" })).StatusCode);
        Assert.Equal(saved, Count("SP_ASSESSMENT_RA_UPDATE_BASIC_INFO"));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/basic-info", new { column = "SaManufacturingCapacityUnits", value = new string('x', 50) })).StatusCode);
    }

    private int Count(string proc) => _host.Sql.Calls.Count(c => c.Name == proc);

    /// <summary>2026-12-30 (rule 57): Hindi letters are refused in the lead assessor's remarks and comments; nothing is saved.</summary>
    [Theory]
    [InlineData("/requirements/51/conformance", "{\"conformance\":\"No\",\"remarks\":\"#\"}")]
    [InlineData("/requirements/51/assessor-remarks", "{\"remarks\":\"#\"}")]
    [InlineData("/sections/41/ofi", "{\"comments\":\"#\"}")]
    [InlineData("/site-exterior/validate", "{\"isVerified\":\"No\",\"remarks\":\"#\"}")]
    [InlineData("/final-submit", "{\"comments\":\"#\"}")]
    public async Task Hindi_letters_are_refused_in_the_lead_assessors_texts(string path, string body)
    {
        var lead = await As("ASSESSOR1");
        var r = await lead.PostAsync(Base + path, new StringContent(body.Replace("#", "\u092e\u0947\u0930\u093e \u0928\u093e\u092e"), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Please use English letters", await r.ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"));
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
    }

    [Fact]
    public async Task Comments_and_participants_need_ids_of_the_unit()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/sections/42/ofi", new { comments = "x" })).StatusCode);
        Assert.Equal("Please enter comments.", await (await lead.PostAsJsonAsync(Base + "/sections/41/ofi", new { comments = " " })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/sections/41/ofi", new { comments = "Improve records" })).StatusCode);
        Assert.Equal("MsmeSections", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_COMMENTS").Args, "TableName"));
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/meetings/73/comments", new { comments = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/meetings/72/comments", new { comments = "Closed" })).StatusCode);
        Assert.Equal("Meetings", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_COMMENTS").Args, "TableName"));

        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/71/participants", new { name = "A" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/meetings/72/participants", new { name = "A Kumar", designation = "Manager", type = "Open Meeting" })).StatusCode);
        Assert.Equal("Close Meeting", FakeSql.Arg(Call("SP_ASSESSMENT_RA_ADD_PARTICIPANT").Args, "Type"));

        // 2026-12-25 (assessor audit): a name that cannot be stored, and the same person a second time (a double click).
        var added = Count("SP_ASSESSMENT_RA_ADD_PARTICIPANT");
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/meetings/72/participants", new { name = "\u0930\u0935\u093f", designation = "Manager" })).StatusCode);
        _host.Sql.Queries["SELECT COUNT(*) FROM dbo.MeetingParticipants"] = args => [FakeSql.Arg(args, "Name") == "A Kumar" ? 1 : 0];
        Assert.Equal("This person is already in the list.",
            await (await lead.PostAsJsonAsync(Base + "/meetings/72/participants", new { name = "A Kumar", designation = "Manager" })).ProblemTitle());
        Assert.Equal(added, Count("SP_ASSESSMENT_RA_ADD_PARTICIPANT"));
    }

    [Fact]
    public async Task Captured_photos_are_checked_and_stored_under_server_chosen_names()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "SiteTour", image = "data:image/gif;base64,R0lGODlh" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos",
            new { target = "SiteTour", image = "data:image/jpeg;base64," + Convert.ToBase64String("<%@ Page %>"u8.ToArray()) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "Elsewhere", image = JpegDataUrl })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 52, image = JpegDataUrl })).StatusCode);
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_PHOTOS"));

        var r = await lead.PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 51, name = "Fire extinguisher", image = JpegDataUrl, zedId = "../../web" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Call("SP_ASSESSMENT_RA_UPDATE_PHOTOS").Args;
        Assert.Equal(("MsmeRequirements", "51", "Fire extinguisher", "ASSESSOR1"), (FakeSql.Arg(args, "TableName"), FakeSql.Arg(args, "Id"), FakeSql.Arg(args, "Name"), FakeSql.Arg(args, "UserId")));
        var url = FakeSql.Arg(args, "Url")!;
        Assert.Matches(@"^/SaPhotos/ZEDMSME000001/Silver/\d{17}_[0-9a-f]{6}\.jpg$", url);
        var file = Path.Combine(_host.StorageRoot, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(Jpeg, await File.ReadAllBytesAsync(file));
        var photos = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("photos");
        var photoUrl = photos[0].GetProperty("url").GetString()!;
        Assert.Equal(Base + "/files" + url, photoUrl);

        // Served to the unit's assessors only.
        Assert.Equal(Jpeg, await lead.GetByteArrayAsync(photoUrl));
        Assert.Equal(HttpStatusCode.OK, (await (await As("ASSESSOR2")).GetAsync(photoUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR3")).GetAsync(photoUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync(Base + "/files/SaPhotos/ZEDMSME000002/Silver/x.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.GetAsync(Base + "/files/SaPhotos/ZEDMSME000001/Silver/..%2F..%2F..%2Fappsettings.json")).StatusCode);
    }

    // 2026-12-03 (the owner: "restrict evidence Name maximum by 100 character everywhere"; it was 50 here).
    [Fact]
    public async Task A_photo_name_is_at_most_100_characters()
    {
        var lead = await As("ASSESSOR1");
        var refused = await lead.PostAsJsonAsync(Base + "/photos", new { target = "SiteTour", name = new string('n', 101), image = JpegDataUrl });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(EvidenceNames.TooLong, await refused.Content.ReadAsStringAsync());
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_PHOTOS"));

        var ok = await lead.PostAsJsonAsync(Base + "/photos", new { target = "SiteTour", name = " " + new string('n', 100) + " ", image = JpegDataUrl });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(new string('n', 100), FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_PHOTOS").Args, "Name"));
    }

    [Fact]
    public async Task Photo_limits_fixed_names_and_site_tour_reuse()
    {
        var lead = await As("ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "CloseMeeting", targetId = 72, name = "Anything", image = JpegDataUrl })).StatusCode);
        Assert.Equal("Closing Meeting Photo", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_PHOTOS").Args, "Name"));
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "CloseMeeting", targetId = 72, image = JpegDataUrl })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "OpenMeeting", targetId = 72, image = JpegDataUrl })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "ProductDescriptionPhoto", targetId = 31, name = "x", image = JpegDataUrl })).StatusCode);
        Assert.Equal("Product Description Photo", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_PHOTOS").Args, "Name"));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "ProductPhoto", targetId = 31, image = JpegDataUrl })).StatusCode);

        var before = Directory.GetFiles(_host.StorageRoot, "*", SearchOption.AllDirectories).Length;
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 51, fromPhotoId = 999 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "Requirement", targetId = 51, fromPhotoId = 85 })).StatusCode);
        var args = Call("SP_ASSESSMENT_RA_UPDATE_PHOTOS").Args;
        Assert.Equal(("/SaPhotos/ZEDMSME000001/Silver/t.jpg", "Shop floor"), (FakeSql.Arg(args, "Url"), FakeSql.Arg(args, "Name")));
        Assert.Equal(before, Directory.GetFiles(_host.StorageRoot, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostAsJsonAsync(Base + "/photos", new { target = "SiteTour", fromPhotoId = 85 })).StatusCode);
    }

    /// <summary>2026-12-14 (the user): "Assessor also cannot delete the pictures from web login": there is no remove endpoint.</summary>
    [Fact]
    public async Task No_photo_is_removed_on_the_web()
    {
        var lead = await As("ASSESSOR1");
        var r = await lead.DeleteAsync(Base + "/photos/61");
        Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, r.StatusCode.ToString());
        Assert.False(Called("SP_ASSESSMENT_RA_DELETE_PHOTOS"));
    }

    [Fact]
    public async Task An_onsite_unit_is_reviewed_and_submitted_here_after_the_apps_closing_meeting()
    {
        var lead = await As("ASSESSOR1");
        const string onsite = "/api/staff/remote/ZEDMSME000002/Silver";
        // During the app's assessment (status 9) the unit is the app's.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(onsite + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).StatusCode);

        // After the closing meeting (status 13): reviewed and submitted on the web, as on the old SaDetails page; no video room.
        _onsiteStatus = 13;
        Assert.Equal(HttpStatusCode.OK, (await lead.GetAsync(onsite)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(onsite + "/final-submit", new { checklist = AssessorTicks, comments = "Site assessment complete" })).StatusCode);
        Assert.Equal("ZEDMSME000002", FakeSql.Arg(Call("SP_ASSESSMENT_RA_FINAL_SUBMIT").Args, "ZedId"));
        Assert.False(Called(RemoteAssessmentController.StartSql));
    }

    /// <summary>
    /// 2026-11-30 (the owner): an onsite assessment done with the SA app keeps its evidence. Reviewing it, the lead assessor can
    /// change conformance, remarks and comments, but adds, uploads or removes no participant or photo in any section.
    /// </summary>
    [Fact]
    public async Task An_onsite_review_changes_no_evidence()
    {
        var lead = await As("ASSESSOR1");
        const string onsite = "/api/staff/remote/ZEDMSME000002/Silver";
        _onsiteStatus = 13;
        const string reason = "This site assessment was done onsite with the SA app: its evidence cannot be added or removed here. You can change the conformance and remarks.";
        foreach (var r in new[]
                 {
                     await lead.PostAsJsonAsync(onsite + "/photos", new { target = "SiteTour", image = JpegDataUrl }),
                     await lead.PostAsJsonAsync(onsite + "/photos", new { target = "Requirement", targetId = 51, fromPhotoId = 85 }),
                     await lead.PostAsJsonAsync(onsite + "/meetings/72/participants", new { name = "A Kumar", designation = "Manager" }),
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal(reason, await r.ProblemTitle());
        }
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_PHOTOS"));
        Assert.False(Called("SP_ASSESSMENT_RA_ADD_PARTICIPANT"));
        // The review itself stays open, and no photo is offered for removal.
        var body = await lead.GetFromJsonAsync<JsonElement>(onsite);
        Assert.True(body.GetProperty("onsiteReview").GetBoolean());
        Assert.DoesNotContain("\"deletable\":true", body.GetRawText());
        // 2026-11-30 (option A): the site tour by the Admin's sections (the ten defaults here), in order.
        var tour = body.GetProperty("siteTourSections");
        Assert.Equal(SiteTourSections.Defaults.Count, tour.GetArrayLength());
        Assert.Equal("Unit Entrance & Signage", tour[0].GetProperty("title").GetString());
        Assert.Equal(1, tour[0].GetProperty("number").GetInt32());
    }

    [Fact]
    public void Site_tour_photos_are_grouped_by_section_name_whatever_the_number()
    {
        var sections = SiteTourSections.Defaults;
        (long, string?)[] photos =
        [
            (1, "2. Raw Material Inward & Store - 3"),
            (2, "7. Unit Entrance & Signage"),   // renumbered since
            (3, "Hh"),
            (4, "9. Safety & Fire - 2"),
        ];
        var groups = SiteTourSections.Groups(sections, photos);
        Assert.Equal(sections.Select(s => s.Id), groups.Select(g => g.Id));
        Assert.Equal([2L], groups.Single(g => g.Id == "entrance").PhotoIds);
        Assert.Equal([1L], groups.Single(g => g.Id == "inward").PhotoIds);
        Assert.Equal([4L], groups.Single(g => g.Id == "safety").PhotoIds);
        Assert.DoesNotContain(groups, g => g.PhotoIds.Contains(3));
        Assert.Equal(Enumerable.Range(1, sections.Count), groups.Select(g => g.Number));
    }

    [Fact]
    public async Task A_remote_assessment_sends_no_site_tour_sections()
    {
        var body = await (await As("ASSESSOR1")).GetFromJsonAsync<JsonElement>(Base);
        Assert.False(body.TryGetProperty("siteTourSections", out _));
    }

    [Fact]
    public async Task Final_submit_rechecks_the_procedure_and_sends_the_nc_mail_without_passwords()
    {
        _joinRoomStatus = 1;   // started long before its final submit
        var lead = await As("ASSESSOR1");
        Assert.Equal("Please enter comments.", await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "" })).ProblemTitle());

        _confirmAllowed = false;
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        var refused = await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done", isNcRaised = "0" });
        Assert.Equal("You may have missed one or more OFI comments. Please review.", await refused.ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        _confirmAllowed = true;
        _raisesNc = true;
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "NCs raised", isNcRaised = "0" })).StatusCode);
        Assert.Equal("NCs raised", FakeSql.Arg(Call("SP_ASSESSMENT_RA_FINAL_SUBMIT").Args, "AssessorRemarks"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Contains("owner@acme.test", mail.To);
        Assert.DoesNotContain("secret-pw", mail.HtmlBody);
    }

    [Fact]
    public async Task Final_submit_needs_both_meetings_complete_when_the_procedure_allows_it()
    {
        // 2026-12-01: ZEDM000023 Bronze remote closed without its closing meeting (the procedure checks Silver only).
        var lead = await As("ASSESSOR1");
        const string missing = "Please capture the closing meeting photo.";
        _host.Sql.Queries[RemoteAssessmentController.MeetingsCompleteSql] = _ => [missing];
        var check = await (await lead.PostAsync(Base + "/final-submit/check", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal(missing, check.GetProperty("message").GetString());
        Assert.Equal(missing, await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        _host.Sql.Queries[RemoteAssessmentController.MeetingsCompleteSql] = _ => [];
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).StatusCode);
    }

    [Fact]
    public async Task Lead_punches_in_then_out_once_a_day_and_the_final_submit_needs_both()
    {
        // 2026-12-01 (the owner): remote attendance is recorded on the web page.
        var lead = await As("ASSESSOR1");
        Assert.Equal("Invalid request.", await (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LUNCH" })).ProblemTitle());
        Assert.Equal("Please punch in first.", await (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGOUT" })).ProblemTitle());

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "login" })).StatusCode);
        var insert = _host.Sql.Calls.Last(c => c.Name == RemoteAssessmentController.InsertPunchSql);
        Assert.Equal("LOGIN", FakeSql.Arg(insert.Args, "Type"));
        Assert.Equal("ASSESSOR1", FakeSql.Arg(insert.Args, "UserId"));
        Assert.Equal("Remote assessment (web)", FakeSql.Arg(insert.Args, "Comments"));

        _host.Sql.Queries[RemoteAssessmentController.TodayPunchesSql] = _ => ["LOGIN"];
        Assert.Equal("You have already punched in today.", await (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGIN" })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGOUT" })).StatusCode);
        _host.Sql.Queries[RemoteAssessmentController.TodayPunchesSql] = _ => ["LOGIN", "LOGOUT"];
        Assert.Equal("You have already punched out today.", await (await lead.PostAsJsonAsync(Base + "/attendance", new { type = "LOGOUT" })).ProblemTitle());

        const string missing = "Please punch out on the Attendance tab before the final submit.";
        _host.Sql.Queries[RemoteAssessmentController.AttendanceCompleteSql] = _ => [missing];
        Assert.Equal(missing, await (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR3")).PostAsJsonAsync(Base + "/attendance", new { type = "LOGIN" })).StatusCode); // not this unit's
    }

    /// <summary>An onsite Silver unit in NC round 1: requirement 52 and product 32 are the round's, requirement 53 the first assessment's.</summary>
    private const string NcUnit = "/api/staff/remote/ZEDMSME000002/Silver";

    private void NcRound(int nc1Status, int openProducts = 0, int photosSent = 0, int photosUnanswered = 0)
    {
        (_onsiteStatus, _onsiteNc, _onsiteNc1Status) = (14, 1, nc1Status);
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeRequirements"] = args =>
            FakeSql.Arg(args, "ZedId") != "ZEDMSME000002" ? [] : FakeSql.Arg(args, "Id") switch
            {
                "52" => [new { Id = 52L, NcCount = 1 }],
                "53" => [new { Id = 53L, NcCount = 0 }],
                _ => [],
            };
        _host.Sql.Queries["SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmeProducts"] = args =>
            FakeSql.Arg(args, "Id") == "32" && FakeSql.Arg(args, "ZedId") == "ZEDMSME000002" ? [new { Id = 32L, NcCount = 1 }] : [];
        _host.Sql.Queries[RemoteAssessmentController.RoundProductsOpenSql] = _ => [openProducts];
        _host.Sql.Queries[RemoteAssessmentController.RoundSitePhotosSql] = _ => [new { Sent = photosSent, Unanswered = photosUnanswered }];
    }

    [Fact]
    public async Task An_nc_round_opens_once_the_msme_has_answered_it_and_only_its_own_rows_change()
    {
        var lead = await As("ASSESSOR1");

        // NC 1 raised, the MSME has not answered yet: the page shows the round, nothing can change.
        NcRound(nc1Status: 1);
        var details = await (await lead.GetAsync(NcUnit)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, details.GetProperty("nc").GetProperty("round").GetInt32());
        Assert.False(details.GetProperty("nc").GetProperty("submitted").GetBoolean());
        Assert.False(details.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        var early = await lead.PostAsJsonAsync(NcUnit + "/requirements/52/conformance", new { conformance = "Yes" });
        Assert.Equal(HttpStatusCode.Forbidden, early.StatusCode);
        Assert.Equal("The MSME has not submitted its answers to this NC round yet.", await early.ProblemTitle());

        // Answered (Nc1Status 2): the round's requirement and product can be assessed.
        NcRound(nc1Status: 2, photosSent: 2);
        details = await (await lead.GetAsync(NcUnit)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(details.GetProperty("nc").GetProperty("submitted").GetBoolean());
        Assert.True(details.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/requirements/52/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal("52", FakeSql.Arg(Call("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT").Args, "Id"));
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/products/32/validate", new { isVerified = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/site-exterior/validate", new { isVerified = "Yes" })).StatusCode);

        // The first assessment's rows, answers, meetings and photos stay as they are.
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(NcUnit + "/requirements/53/conformance", new { conformance = "No", remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lead.PostAsJsonAsync(NcUnit + "/requirements/53/checkpoints", new { answers = Array.Empty<object>() })).StatusCode);
        var basic = await lead.PostAsJsonAsync(NcUnit + "/basic-info", new { column = "SaEnergySources", value = "Solar" });
        Assert.Equal(HttpStatusCode.Forbidden, basic.StatusCode);
        Assert.Equal("In an NC round only the NC answers can be assessed.", await basic.ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsJsonAsync(NcUnit + "/photos", new { target = "SiteTour", image = JpegDataUrl })).StatusCode);
        Assert.False(Called("SP_ASSESSMENT_RA_UPDATE_BASIC_INFO"));
    }

    /// <summary>
    /// 2026-12-22 (migration 0264; approved NC review design): the lead assessor answers an NC round's checkpoint only after opening
    /// every file of its reply (1 of 3 opened: refused; 3 of 3: saved).
    /// </summary>
    [Fact]
    public async Task An_nc_checkpoint_on_site_is_answered_only_after_every_file_of_its_reply_was_opened()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2, photosSent: 2);
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000002"
            ? [new { RequirementRowId = 52L, Id = 801L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy", DaAnswer = "Yes" }]
            : [];
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: true)] = _ => ["Seen in the reply"];
        var viewed = new HashSet<long>();
        _host.Sql.Queries[NcReplyViews.FilesSql] = args => FakeSql.Arg(args, "Id") == "52" && FakeSql.Arg(args, "Certification") == "Silver"
            ? new (string Kind, long Id, string? Option, string File, string? Ext)[]
              { ("evidence", 91, null, "EV91", null), ("photo", 92, "1", "p92", "jpg"), ("photo", 93, "1", "p93", "png") }
                .Select(f => (object)new { Kind = f.Kind, Id = f.Id, OptionCode = f.Option, FileName = f.File, Extension = f.Ext, Viewed = viewed.Contains(f.Id) })
            : [];
        _host.Sql.Executes[NcReplyViews.MarkSql] = (_, args) => viewed.Add(long.Parse(FakeSql.Arg(args, "Id")!, CultureInfo.InvariantCulture)) ? 1 : 1;

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/nc-viewed", new { kind = "evidence", id = 91 })).StatusCode);
        var refused = await lead.PostAsJsonAsync(NcUnit + "/requirements/52/checkpoints/801", new { answer = "Yes" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("Open all evidences of the unit's reply to answer conformance (1 of 3 opened).", await refused.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(CheckpointAnswers.SaveBatchStart, StringComparison.Ordinal));

        foreach (var id in new[] { 92, 93 })
            Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/nc-viewed", new { kind = "photo", id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/requirements/52/checkpoints/801", new { answer = "Yes" })).StatusCode);
        Assert.Equal("Silver", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == NcReplyViews.MarkSql).Args, "Certification"));
        // Only the unit's lead assessor records a view (another assessor does not even see the unit).
        Assert.Equal(HttpStatusCode.NotFound, (await (await As("ASSESSOR2")).PostAsJsonAsync(NcUnit + "/nc-viewed", new { kind = "photo", id = 92 })).StatusCode);
    }

    /// <summary>2026-12-22 (migration 0264): a checkpoint reply without a file (text only) has nothing to open and is not held.</summary>
    [Fact]
    public async Task An_nc_checkpoint_with_a_text_only_reply_is_not_held()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2, photosSent: 2);
        _host.Sql.Queries[CheckpointAnswers.CheckpointSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000002"
            ? [new { RequirementRowId = 52L, Id = 801L, OptionCode = "1", OptionName = "Policy on display", ActionsNeeded = "Display the policy", DaAnswer = "Yes" }]
            : [];
        _host.Sql.Queries[RequirementRemarks.ReadSql(site: true)] = _ => ["Seen in the reply"];
        _host.Sql.Queries[NcReplyViews.FilesSql] = _ => [];
        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(NcUnit + "/requirements/52/checkpoints/801", new { answer = "Yes" })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == NcReplyViews.FilesSql && FakeSql.Arg(c.Args, "UserId") == "ASSESSOR1");
    }

    [Fact]
    public async Task An_nc_round_needs_its_products_and_site_photos_answered_before_final_submit()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2, openProducts: 1);
        var refused = await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "Reviewed" });
        Assert.Equal("You may have missed assessment of one or more products of this NC round. Please review.", await refused.ProblemTitle());

        NcRound(nc1Status: 2, photosSent: 2, photosUnanswered: 2);
        refused = await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "Reviewed" });
        Assert.Equal("You may have missed assessment of the site exterior photos of this NC round. Please review.", await refused.ProblemTitle());
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));

        // No site exterior photos in this round: the button refuses rather than answer nothing.
        NcRound(nc1Status: 2);
        Assert.Equal("The MSME sent no site exterior photos in this NC round.",
            await (await lead.PostAsJsonAsync(NcUnit + "/site-exterior/validate", new { isVerified = "Yes" })).ProblemTitle());

        // All answered and conforming: the NCs close (status 15) and (2026-12-24, the user) the agency is mailed that it waits for its check.
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "owner@acme.test", PUnitName = "Acme Unit", AgencyName = "Agency A", AgencyEmailId = "agency@a.test", AssessorEmailId = "lead@a.test",
        }]);
        _host.Sql.Procs["SP_ASSESSMENT_RA_FINAL_SUBMIT"] = _ => { _onsiteStatus = 15; return FakeSql.Sets(); };
        var closed = await (await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "NCs closed" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Assessment submitted. The NCs are closed and the assessment goes to the agency.", closed.GetProperty("message").GetString());
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("agency@a.test", mail.To);
        Assert.Matches("^Silver (remote|onsite) assessment submitted, waiting for your check - ZEDMSME000002$", mail.Subject);
        Assert.Contains("Acme Unit (ZED ID ZEDMSME000002)", mail.HtmlBody);
        Assert.Contains("It is waiting for your quality check.", mail.HtmlBody);
    }

    /// <summary>
    /// 2026-12-17 (certification test, NC 5 of Bronze ZEDMSME998371): the last NC round with items still No said "not raised to the
    /// unit ... goes to the agency's quality check" and, after the submit, "the certification is rejected", and mailed nobody. It is a
    /// partial rejection: the confirm step says so with the review days, the answer gives the dates, the agency and the unit are mailed.
    /// </summary>
    [Fact]
    public async Task The_last_nc_round_with_items_still_no_is_a_partial_rejection()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2);
        (_onsiteNc, _onsiteNc5Status) = (5, 2);
        // The procedure's extra "0" answer marks the last round; its real answer (the last set) says items are still No.
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }], [new { RaisedForNc = 1 }]);
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Monitoring.PartialRejection.LevelDaysSql] = _ => [new { Code = "Silver", PartialRejectDays = (int?)10 }];
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "owner@acme.test", PUnitName = "Acme Unit", AgencyName = "Agency A", AgencyEmailId = "agency@a.test", AssessorEmailId = "lead@a.test",
        }]);

        var check = await (await lead.PostAsJsonAsync(NcUnit + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("raisesNc").GetBoolean());
        Assert.True(check.GetProperty("partialRejection").GetBoolean());
        Assert.Equal("Partial", check.GetProperty("summary").GetProperty("outcome").GetString());
        Assert.Equal(10, check.GetProperty("summary").GetProperty("reviewDays").GetInt32());

        // The procedure writes NcCount 6, the legacy "past the NC rounds" marker (migration 0198): the round reviewed is NC 5.
        _host.Sql.Procs["SP_ASSESSMENT_RA_FINAL_SUBMIT"] = _ => { (_onsiteStatus, _onsiteNc) = (17, 6); return FakeSql.Sets(); };
        var done = await (await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "NC 5 reviewed" })).Content.ReadFromJsonAsync<JsonElement>();
        var by = DateTime.Today.AddDays(10).ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        var on = DateTime.Today.AddDays(11).ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        Assert.Equal($"Assessment submitted. The NCs were not closed in NC 5, the last NC round: the case is partially rejected. The agency reviews it by {by}; if it does not, the case is rejected on {on}.",
            done.GetProperty("message").GetString());
        // No NC raised: the agency (review by) and the unit are mailed, nobody else.
        Assert.Equal(["agency@a.test", "owner@acme.test"], _host.Email.Sent.Select(m => m.To).Order().ToArray());
        var agency = _host.Email.Sent.Single(m => m.To == "agency@a.test");
        Assert.Equal($"Silver partial rejection: review by {by} - ZEDMSME000002", agency.Subject);
        Assert.Contains("the non-conformities were not closed in NC 5, the last NC round.", agency.HtmlBody);
        Assert.Contains("site assessment", agency.HtmlBody);
    }

    /// <summary>
    /// 2026-12-22 (the user: "Till the clearance of the case, it could not be rejected"): the site final submit that would partially
    /// reject the case waits while the ZED team's open major / critical observation holds it, then goes through.
    /// </summary>
    [Fact]
    public async Task A_site_partial_rejection_waits_for_an_open_quality_observation()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2);
        (_onsiteNc, _onsiteNc5Status) = (5, 2);
        _host.Sql.Procs["SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets(
            [new { AllowFinalSubmit = 1, ErrorMessage = "" }], [new { RaisedForNc = 0 }], [new { RaisedForNc = 1 }]);
        var open = 1;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Quality.QualityObservations.BlockingSql] = _ => [open];
        var held = global::Zed.Portal.Features.Staff.Quality.QualityObservations.RejectionHeldMessage(1);

        var check = await (await lead.PostAsJsonAsync(NcUnit + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(check.GetProperty("allowed").GetBoolean());
        Assert.Equal(held, check.GetProperty("message").GetString());
        var r = await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "NC 5 reviewed" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(held, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_RA_FINAL_SUBMIT");

        open = 0;
        _host.Sql.Procs["SP_ASSESSMENT_RA_FINAL_SUBMIT"] = _ => { (_onsiteStatus, _onsiteNc) = (17, 6); return FakeSql.Sets(); };
        r = await lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "NC 5 reviewed" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_RA_FINAL_SUBMIT");
    }

    [Fact]
    public async Task Two_final_submits_at_once_run_the_procedure_once()
    {
        var lead = await As("ASSESSOR1");
        NcRound(nc1Status: 2);
        _raisesNc = true;
        var runs = 0;
        _host.Sql.Procs["SP_ASSESSMENT_RA_FINAL_SUBMIT"] = _ =>
        {
            Interlocked.Increment(ref runs);
            Thread.Sleep(300);
            // NC 2 raised: the second submit must not run on the fresh round.
            (_onsiteNc, _onsiteNc2Status) = (2, 1);
            return FakeSql.Sets();
        };
        var answers = await Task.WhenAll(
            lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "First" }),
            lead.PostAsJsonAsync(NcUnit + "/final-submit", new { checklist = AssessorTicks, comments = "Second" }));

        Assert.Equal(1, runs);
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Single(answers, a => a.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden);
    }

    [Fact]
    public void Decoding_refuses_oversized_and_non_image_data()
    {
        Assert.NotNull(RemoteFiles.DecodeImage(new string('A', 8 * 1024 * 1024)).Error);
        Assert.NotNull(RemoteFiles.DecodeImage("not base64!").Error);
        var (bytes, ext, error) = RemoteFiles.DecodeImage("data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Null(error);
        Assert.Equal(".png", ext);
        Assert.Equal(9, bytes!.Length);
        Assert.False(RemoteFiles.BelongsTo("SaPhotos/ZEDMSME000001/Gold/a.jpg", "ZEDMSME000001", "Silver"));
        Assert.True(RemoteFiles.BelongsTo("mobileapi/SaCertifiedPhotos/ZEDMSME000001/Silver/a.jpg", "ZEDMSME000001", "Silver"));
        Assert.Null(RemoteFiles.Normalise("SaPhotos/ZEDMSME000001/Silver/../../x.jpg"));
        Assert.Null(RemoteFiles.Normalise("SaPhotos/ZEDMSME000001/Silver/a.aspx"));
    }

    /// <summary>Requirement 51's parameter is allotted to the co-assessor (one requirement, answered or not).</summary>
    private void CoPart(Func<int> open)
    {
        _host.Sql.Queries[RemoteAssessmentController.CoPartSql] = args => FakeSql.Arg(args, "CoAssessorId") == "ASSESSOR2"
            ? [new { SectionCode = "1", RequirementId = 51L, IsOpen = open() }] : [];
        _host.Sql.Queries[RemoteAssessmentController.RequirementOwnerSql] = _ => ["ASSESSOR2"];
        _host.Sql.Queries[RemoteAssessmentController.SectionOwnerSql] = _ => ["ASSESSOR2"];
        _host.Sql.Queries[RemoteAssessmentController.AssessorNameSql] = _ => ["C Two"];
        _host.Sql.Executes[RemoteAssessmentController.CoSubmitSql] = (_, args) => { _coRound = int.Parse(FakeSql.Arg(args, "Round")!, CultureInfo.InvariantCulture); return 1; };
        _host.Sql.Executes[RemoteAssessmentController.CoReopenSql] = (_, _) => { _coRound = null; return 1; };
    }

    /// <summary>
    /// 2026-12-29 (the user): the co-assessor edits the own parameters on the web (not the lead's part, and the lead not the
    /// co-assessor's), final submits them, and only then the lead's final submit goes through.
    /// </summary>
    [Fact]
    public async Task Co_assessor_edits_and_submits_the_own_parameters_and_the_lead_submits_after()
    {
        var open = 1;
        CoPart(() => open);
        var co = await As("ASSESSOR2");
        var lead = await As("ASSESSOR1");

        var page = await co.GetFromJsonAsync<JsonElement>(Base);
        Assert.True(page.GetProperty("permissions").GetProperty("canAssess").GetBoolean());
        Assert.False(page.GetProperty("permissions").GetProperty("isLeadAssessor").GetBoolean());
        var part = page.GetProperty("coAssessor");
        Assert.Equal("1", Assert.Single(part.GetProperty("sections").EnumerateArray()).GetString());
        Assert.True(part.GetProperty("required").GetBoolean());
        Assert.False(part.GetProperty("submitted").GetBoolean());

        // The own parameter: the co-assessor's only.
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/sections/41/ofi", new { comments = "Label the racks" })).StatusCode);
        var others = await lead.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "No", remarks = "x" });
        Assert.Equal((HttpStatusCode.Forbidden, RemoteAssessmentController.NotYours), (others.StatusCode, await others.ProblemTitle()));
        // The rest of the assessment: the lead's only.
        foreach (var (path, body) in new (string, object)[]
        {
            ("/products/31/validate", new { isVerified = "Yes" }), ("/site-exterior/validate", new { isVerified = "Yes" }),
            ("/basic-info", new { column = "SaEnergySources", value = "Solar" }), ("/photos", new { target = "SiteTour", image = JpegDataUrl }),
        })
            Assert.Equal((HttpStatusCode.Forbidden, path), ((await co.PostAsJsonAsync(Base + path, body)).StatusCode, path));

        // Not finished, then the lead before the co-assessor: both are refused.
        async Task<JsonElement> Check(HttpClient c) => await (await c.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("1 requirement of your parameters is not answered yet. Please review.", (await Check(co)).GetProperty("message").GetString());
        const string Waits = "The co-assessor C Two has not final submitted their parameters on the portal yet. You can final submit after that.";
        Assert.Equal(Waits, (await Check(lead)).GetProperty("message").GetString());
        var early = await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" });
        Assert.Equal((HttpStatusCode.BadRequest, Waits), (early.StatusCode, await early.ProblemTitle()));

        open = 0;
        Assert.True((await Check(co)).GetProperty("allowed").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await co.PostAsJsonAsync(Base + "/final-submit", new { comments = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/final-submit", new { comments = "Mine done" })).StatusCode);
        Assert.False(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
        Assert.True((await lead.GetFromJsonAsync<JsonElement>(Base)).GetProperty("coAssessor").GetProperty("submitted").GetBoolean());

        // Submitted: read-only until it is opened again, which holds the lead again.
        var late = await co.PostAsJsonAsync(Base + "/requirements/51/conformance", new { conformance = "Yes" });
        Assert.Equal((HttpStatusCode.Forbidden, RemoteAssessmentController.CoDone), (late.StatusCode, await late.ProblemTitle()));
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync(Base + "/final-submit/reopen", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsync(Base + "/final-submit/reopen", null)).StatusCode);
        Assert.Equal(Waits, (await Check(lead)).GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.OK, (await co.PostAsJsonAsync(Base + "/final-submit", new { comments = "Mine done" })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await lead.PostAsJsonAsync(Base + "/final-submit", new { checklist = AssessorTicks, comments = "Done" })).StatusCode);
        Assert.True(Called("SP_ASSESSMENT_RA_FINAL_SUBMIT"));
        Assert.Null(_coRound);   // the next round needs the co-assessor's submission again
    }

    /// <summary>2026-12-29: a co-assessor's submission of an earlier round does not count, and a co-assessor without parameters holds nobody.</summary>
    [Fact]
    public async Task The_lead_is_held_only_by_a_co_assessor_with_parameters_in_this_round()
    {
        var lead = await As("ASSESSOR1");
        CoPart(() => 0);
        _coRound = 1;
        Assert.False((await (await lead.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("allowed").GetBoolean());

        _host.Sql.Queries[RemoteAssessmentController.CoPartSql] = _ => [];
        Assert.True((await (await lead.PostAsJsonAsync(Base + "/final-submit/check", new { })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("allowed").GetBoolean());
        var co = await As("ASSESSOR2");
        Assert.Equal(RemoteAssessmentController.NothingForCo, await (await co.PostAsJsonAsync(Base + "/final-submit", new { comments = "x" })).ProblemTitle());
    }
}
