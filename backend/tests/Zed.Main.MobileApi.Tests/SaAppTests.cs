using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zed.Core.Assessment;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Controllers;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// The redesigned site assessor app (SA app 2.0): SA/SignIn without a ZED ID, the dashboard reads (SA/Assessments,
/// SA/Assessment, SA/Notifications, SA/Reports) and site tour sections on SA/SubmitSiteTour.
/// </summary>
public sealed class SaAppTests : IDisposable
{
    private const string Password = "Assessor#1";
    private const string Lead = "ZEDAS0001";
    private const string Co = "ZEDAS0002";
    private const string Other = "ZEDAS0099";
    private const string Zed = "ZEDMSME000001";
    private readonly AssessorTestHost _t = new();
    private int _status = 9;
    private string _role = "3";
    private bool _active = true;
    private string _assessorType = "Assessor";
    private readonly DateTime _tomorrow = DateTime.Today.AddDays(1).AddHours(10);

    public SaAppTests()
    {
        _t.Settings["Mobile:AppTokenKey"] = AppTokenTests.Key;
        // SP_APP_SA_CHECK_LOGIN: the Users row for the right password (its master value too); the unit's sets for its lead or
        // co-assessor whatever the password (the procedure selects them without it).
        _t.Fake.Procs["SP_APP_SA_CHECK_LOGIN"] = args =>
        {
            var pw = FakeSql.Arg(args, "Password");
            var user = FakeSql.Arg(args, "UserId");
            IEnumerable<object> users = pw is Password or "MASTER"
                ? [new Dictionary<string, object?>
                {
                    ["UserId"] = Lead, ["Password"] = Password, ["RoleId"] = _role, ["UserName"] = "Mahavir Tiwari", ["Email"] = "lead@zed.test",
                    ["MobileNo"] = "9810011122", ["AssessorType"] = _assessorType, ["CertificateNo"] = "AS-123", ["SectorActivity"] = "Manufacturing",
                    ["CreatedBy"] = "ZEDAG0001", ["DesktopVerification"] = true, ["SiteVerification"] = true, ["IsActive"] = true,
                }]
                : [];
            if (FakeSql.Arg(args, "ZedId") != Zed || user is not (Lead or Co)) return FakeSql.Sets(users, [], [], [], [], [], [], [], []);
            return FakeSql.Sets(
                users,
                [new Dictionary<string, object?>
                {
                    ["AssessmentDate"] = "05/01/2024 10:00:00 AM", ["EnterpriseName"] = "Acme", ["Sector"] = "24", ["UnitAddress"] = "Agra",
                    ["Email"] = "u@x.in", ["PhoneNumber"] = "999", ["UserType"] = user == Lead ? 1 : 2, ["CertificationStatus"] = _status,
                    ["LeadAssessorId"] = Lead, ["LeadAssessorName"] = "Lead", ["CoAssessorId"] = Co, ["CoAssessorName"] = "Co",
                    ["ZedId"] = Zed, ["CertificationType"] = "Silver", ["AuditsConducted"] = "Yes", ["DomesticCustomers"] = "D",
                    ["InternationalCustomers"] = "I", ["RawMaterialImported"] = "No", ["OutsourcedProcesses"] = "O", ["EnergySources"] = "Solar,Grid",
                    ["IsSurveillance"] = false, ["MinimumParameters"] = 3,
                }],
                [new { Id = 7, SectionId = "1", SectionName = "Leadership", SectionCode = "A1", IsAssessmentExcempted = "Yes" }],
                [new { Id = 11, ProductName = "Bolt", Exported = "No" }],
                [new { Id = 12, RawMaterialName = "Steel", RawMaterialPercentage = "80", CountryName = "India" }],
                [new { Id = 21, SectionCode = "A1", RequirementCode = "R1", AssessorRemarks = "ok" }],
                [new { Id = 31, SectionCode = "A1", RequirementCode = "R1", OptionCode = "O1", OptionName = "Yes" }],
                [new { Id = 41, SectionCode = "A1", RequirementCode = "R1", OptionCode = "O1", SubOptionCode = "S1", SubOptionName = "Fully" }],
                [new Dictionary<string, object?> { ["OpenMeetingSubmitted"] = true, ["SelfieSubmitted"] = false, ["AllowFinalSubmitManual"] = DBNull.Value }]);
        };
        _t.Fake.Queries[SaAppData.AssessorSql] = args => FakeSql.Arg(args, "UserId") is Lead or Co
            ? [new { UserId = FakeSql.Arg(args, "UserId"), RoleId = 3, IsActive = _active, SiteVerification = true }]
            : [];
        _t.Fake.Queries[SaAppData.AgencySql] = args => FakeSql.Arg(args, "UserId") == "ZEDAG0001"
            ? [new { UserName = "Acme Certification Agency", Email = "help@acme.example", MobileNo = "9810000000" }] : [];
        _t.Fake.Queries[SaAppData.LevelsSql] = _ =>
        [
            new { SectionType = "Bronze", DisplayName = "Bronze", AssessmentMode = "Desktop" },
            new { SectionType = "Silver", DisplayName = "Silver", AssessmentMode = "Site" },
            new { SectionType = "Gold", DisplayName = "Gold", AssessmentMode = "Site" },
            new { SectionType = "ZEDX", DisplayName = "ZED-X", AssessmentMode = "Site" },
        ];
        _t.Fake.Queries[SaAppData.AssessmentsSql] = _ =>
        [
            Row(Zed, "Silver", 9, open: true, representative: "Rajeev Khanna", latitude: "18.52"),
            Row("ZEDMSME000002", "Gold", 8, lead: "ZEDAS0003", co: Lead, date: _tomorrow),
            Row("ZEDMSME000003", "ZEDX", 14, nc: 2, nc2: 2),
            Row("ZEDMSME000004", "Gold", 16, statusDate: DateTime.Now.AddDays(-3)),
            Row("ZEDMSME000005", "Silver", 9, mode: "Remote Assessment"),
        ];
        _t.Fake.Queries[SaAppData.HistorySql] = _ =>
        [
            History(105, "ZEDMSME000003", "ZEDX", "Nc2Raised", "NC 2 Raised On October 20, 2026", -14),
            History(104, Zed, "Silver", "Agency Send back to Assessor", "Agency send back to Assessor On November 1, 2026", -2),
            History(103, "ZEDMSME000004", "Gold", "GetCertified", "Certificate & Report generated on October 31, 2026", -3),
            History(102, "ZEDMSME000003", "ZEDX", "Nc2Submitted", "NC 2 Submitted On October 30, 2026", -4),
            History(101, "ZEDMSME000002", "Gold", "ScheduledOn", "Scheduled on  2026-11-04", -6),
        ];
        _t.Fake.Queries[SaAppData.ReportsSql] = _ =>
        [
            Row("ZEDMSME000004", "Gold", 16, statusDate: DateTime.Now.AddDays(-3)),
            Row("ZEDMSME000006_D_45", "Silver", 99, baseZedId: "ZEDMSME000006"),
            Row("ZEDMSME000007", "Gold", 13, lead: "ZEDAS0003", co: Lead),
        ];
    }

    public void Dispose() => _t.Dispose();

    private static object Row(string zedId, string level, int status, string lead = Lead, string? co = Co, DateTime? date = null, bool open = false,
        int nc = 0, int nc2 = 0, string? mode = "Onsite Assessment", DateTime? statusDate = null, string? representative = null, string? latitude = null,
        string? baseZedId = null) => new
    {
        ZedId = zedId, BaseZedId = baseZedId ?? zedId, Certification = level, CertificationStatus = status, CertificationStatusDate = statusDate,
        AssessmentDate = date ?? new DateTime(2026, 10, 1, 10, 0, 0), ModeOfAssessment = mode, NcCount = nc, Nc2Status = nc2, JoinRoomStatus = 0,
        SiteAssessorId = lead, LeadName = "Lead Name", LeadEmail = "lead@zed.test", LeadMobile = "9810011122",
        CoAssessorId = co, CoName = co is null ? null : "Co Name", CoEmail = co is null ? null : "co@zed.test", CoMobile = co is null ? null : "9850499001",
        EnterpriseName = "Unit " + zedId[^1], UnitName = "Plant 1", Address = "12, MG Road", District = "Pune", State = "Maharashtra", Pincode = "411001",
        OwnerName = "Owner Person", UnitMobile = "9876543210", UnitEmail = "unit@acme.test",
        RepresentativeName = representative, RepresentativeDesignation = representative is null ? null : "Quality Head",
        Latitude = latitude, Longitude = latitude is null ? null : "73.85", OpenMeetingSubmitted = open,
    };

    private static object History(long id, string zedId, string level, string type, string text, int days) => new
    {
        Id = id, ZedId = zedId, CertificationType = level, StatusType = type, Descrip = text, CreatedDate = DateTime.Now.AddDays(days),
    };

    private async Task<JsonElement> Call(string path, object body, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        if (token is not null) request.Headers.Add(AppTokens.Header, token);
        _t.AutoToken = false;   // exactly the token given, or none
        try
        {
            var r = await _t.Client.SendAsync(request);
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        finally
        {
            _t.AutoToken = true;
        }
    }

    private Task<JsonElement> SignIn(string password = Password, string? version = "1.0") =>
        _t.Json("/SA/SignIn", new { assessorId = Lead, password, version, deviceInfo = new { deviceId = "sa-phone" } });

    private async Task<string> TokenAsync() => (await SignIn()).GetProperty("appToken").GetString()!;

    private static void AssertExpired(JsonElement e)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(AppTokens.ExpiredMessage, e.GetProperty("errorMessage").GetString());
    }

    // ---------------------------------------------------------------- SA/SignIn

    [Fact]
    public async Task Sign_in_without_a_zed_id_answers_the_token_profile_assessments_and_sections()
    {
        var e = await SignIn();
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(e.GetProperty("appToken").GetString()));
        Assert.DoesNotContain(Password, e.GetRawText());

        // The login procedure is called without a unit.
        var call = _t.LastArgs("SP_APP_SA_CHECK_LOGIN");
        Assert.Null(FakeSql.Arg(call, "ZedId"));
        Assert.Equal(Lead, FakeSql.Arg(call, "UserId"));
        Assert.Contains("sa-phone", _t.Devices.Known[(MobileApps.SiteAssessor, Lead)]);

        var p = e.GetProperty("profile");
        Assert.Equal(Lead, p.GetProperty("assessorId").GetString());
        Assert.Equal("Mahavir Tiwari", p.GetProperty("name").GetString());
        Assert.Equal("lead@zed.test", p.GetProperty("email").GetString());
        Assert.Equal("9810011122", p.GetProperty("mobile").GetString());
        Assert.Equal("Assessor", p.GetProperty("assessorType").GetString());
        Assert.Equal("Manufacturing", p.GetProperty("sectorActivity").GetString());
        Assert.Equal("ZEDAG0001", p.GetProperty("agencyId").GetString());
        Assert.Equal("Acme Certification Agency", p.GetProperty("agencyName").GetString());
        Assert.Equal("help@acme.example", p.GetProperty("agencyEmail").GetString());
        Assert.Equal("9810000000", p.GetProperty("agencyMobile").GetString());
        Assert.True(p.GetProperty("siteVerification").GetBoolean());
        // Site levels only for an "Assessor" (Bronze is the Bronze assessors' desktop level).
        Assert.Equal(["Silver", "Gold", "ZEDX"], p.GetProperty("levels").EnumerateArray().Select(l => l.GetProperty("code").GetString()));
        Assert.Equal("ZED-X", p.GetProperty("levels")[2].GetProperty("name").GetString());

        var counts = e.GetProperty("counts");
        Assert.Equal(5, counts.GetProperty("total").GetInt32());
        Assert.Equal(2, counts.GetProperty("upcoming").GetInt32());
        Assert.Equal(1, counts.GetProperty("ongoing").GetInt32());
        Assert.Equal(1, counts.GetProperty("submitted").GetInt32());
        Assert.Equal(1, counts.GetProperty("certified").GetInt32());
        Assert.Equal(5, e.GetProperty("assessments").GetArrayLength());

        var sections = e.GetProperty("siteTourSections");
        Assert.Equal(10, sections.GetArrayLength());
        Assert.Equal(3, sections[2].GetProperty("no").GetInt32());
        Assert.Equal("Production / Machine Shop", sections[2].GetProperty("title").GetString());
    }

    [Fact]
    public async Task The_assessment_list_maps_stage_team_spoc_and_location()
    {
        var a = (await SignIn()).GetProperty("assessments");
        var first = a[0];
        Assert.Equal(Zed, first.GetProperty("zedId").GetString());
        Assert.Equal("Silver", first.GetProperty("certificationType").GetString());
        Assert.Equal("inProgress", first.GetProperty("stage").GetString());
        Assert.Equal("In Progress", first.GetProperty("statusLabel").GetString());
        Assert.Equal("2026-10-01T10:00:00", first.GetProperty("assessmentDate").GetString());
        Assert.True(first.GetProperty("canOpen").GetBoolean());
        // 2026-12-17 (certification test): the visit's start day, and whether it has come (older apps read canOpen only).
        Assert.Equal("2026-10-01", first.GetProperty("startsOn").GetString());
        Assert.True(first.GetProperty("canStart").GetBoolean());
        Assert.Equal("Lead", first.GetProperty("role").GetString());
        Assert.Equal(1, first.GetProperty("userType").GetInt32());
        Assert.Equal(["Lead", "Co"], first.GetProperty("team").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
        Assert.Equal(Co, first.GetProperty("team")[1].GetProperty("assessorId").GetString());
        var spoc = first.GetProperty("spoc");
        Assert.Equal("Rajeev Khanna", spoc.GetProperty("name").GetString());
        Assert.Equal("Quality Head", spoc.GetProperty("designation").GetString());
        Assert.Equal("unit@acme.test", spoc.GetProperty("email").GetString());
        Assert.Equal("9876543210", spoc.GetProperty("phone").GetString());
        Assert.Equal("representative", spoc.GetProperty("source").GetString());
        Assert.Equal("18.52", first.GetProperty("latitude").GetString());
        Assert.Equal("Pune", first.GetProperty("district").GetString());

        // The co-assessor's role; the owner as contact when no representative was named.
        Assert.Equal("Co", a[1].GetProperty("role").GetString());
        Assert.Equal(2, a[1].GetProperty("userType").GetInt32());
        Assert.Equal("scheduled", a[1].GetProperty("stage").GetString());
        Assert.True(a[1].GetProperty("canOpen").GetBoolean());   // the lead may allocate the parameters before the day
        Assert.False(a[1].GetProperty("canStart").GetBoolean());
        Assert.Equal(_tomorrow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), a[1].GetProperty("startsOn").GetString());
        Assert.Equal("Owner Person", a[1].GetProperty("spoc").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, a[1].GetProperty("spoc").GetProperty("designation").ValueKind);
        Assert.Equal("owner", a[1].GetProperty("spoc").GetProperty("source").GetString());

        Assert.Equal("ncRound", a[2].GetProperty("stage").GetString());
        Assert.Equal("NC Round 2 - Answered", a[2].GetProperty("statusLabel").GetString());
        Assert.Equal(2, a[2].GetProperty("ncRound").GetInt32());
        Assert.True(a[2].GetProperty("ncAnswered").GetBoolean());
        Assert.False(a[2].GetProperty("canOpen").GetBoolean());
        Assert.False(a[2].GetProperty("canStart").GetBoolean());
        Assert.Equal("ZED-X", a[2].GetProperty("levelName").GetString());
        Assert.Equal("certified", a[3].GetProperty("stage").GetString());
        // Remote mode: started only once the remote assessment was joined.
        Assert.Equal("scheduled", a[4].GetProperty("stage").GetString());
    }

    [Theory]
    [InlineData(8, false, null, 0, "scheduled")]
    [InlineData(9, false, null, 0, "scheduled")]
    [InlineData(9, true, null, 0, "inProgress")]
    [InlineData(9, false, "Remote Assessment", 1, "inProgress")]
    [InlineData(13, false, null, 0, "submitted")]
    [InlineData(15, false, null, 0, "underReview")]
    [InlineData(16, false, null, 0, "certified")]
    [InlineData(17, false, null, 0, "rejected")]
    [InlineData(99, false, null, 0, "rejected")]
    [InlineData(101, false, null, 0, "closed")]
    public void Stages_follow_the_certification_status(int status, bool open, string? mode, int joined, string stage) =>
        Assert.Equal(stage, SaAppData.StageOf(new SaAppData.AssessmentRow
        {
            CertificationStatus = status, OpenMeetingSubmitted = open, ModeOfAssessment = mode, JoinRoomStatus = joined,
        }).Stage);

    [Theory]
    // 2026-11-15: a Bronze assessor's desktop Bronze; once Bronze's flow has a visit, Bronze is a site level, listed once.
    [InlineData("Desktop", "Desktop")]
    [InlineData("Site", "Site")]
    public async Task A_Bronze_assessor_gets_Bronze_once_with_its_mode(string bronzeMode, string expectedMode)
    {
        _assessorType = "BronzeAssessor";
        _t.Fake.Queries[SaAppData.LevelsSql] = _ =>
        [
            new { SectionType = "Bronze", DisplayName = "Bronze", AssessmentMode = bronzeMode },
            new { SectionType = "Silver", DisplayName = "Silver", AssessmentMode = "Site" },
        ];
        var levels = (await SignIn()).GetProperty("profile").GetProperty("levels").EnumerateArray().ToList();
        Assert.Equal(["Bronze", "Silver"], levels.Select(l => l.GetProperty("code").GetString()));
        Assert.Equal(expectedMode, levels[0].GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Sign_in_makes_the_checks_of_login()
    {
        var wrong = await SignIn("nope");
        Assert.Equal("0", wrong.GetProperty("status").GetString());
        Assert.Equal("Invalid credetials.", wrong.GetProperty("errorMessage").GetString());
        Assert.False(wrong.TryGetProperty("appToken", out _));
        Assert.Equal(JsonValueKind.Null, wrong.GetProperty("assessments").ValueKind);

        // The procedure family's master password.
        Assert.Equal("Invalid credetials.", (await SignIn("MASTER")).GetProperty("errorMessage").GetString());
        Assert.Empty(_t.Devices.Known);

        _role = "5";
        Assert.Equal("Invalid credetials.", (await SignIn()).GetProperty("errorMessage").GetString());
        _role = "3";

        for (var i = 0; i < 3; i++) await SignIn("nope");
        Assert.Contains("Too many failed attempts", (await SignIn()).GetProperty("errorMessage").GetString());
    }

    [Fact]
    public async Task Sign_in_tells_old_versions_to_update()
    {
        _t.Settings["Mobile:CheckSaVersion"] = "true";
        _t.Settings["Mobile:SaVersion"] = "2.0";
        var e = await SignIn();
        Assert.Equal("2", e.GetProperty("status").GetString());
        Assert.Equal("Download new app from store.", e.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.CallsTo("SP_APP_SA_CHECK_LOGIN"));
    }

    [Fact]
    public async Task The_unit_free_token_works_for_the_existing_calls_which_still_check_the_allotment()
    {
        _t.Settings["Mobile:AppTokens:Apps:SA"] = "Enforce";
        _t.Sql.Allot(Zed, "Silver", Lead, Co);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?> { ["OpenMeetingSubmitted"] = true }]);
        var token = await TokenAsync();
        var photo = new { photoId = "t1", photo = AssessorTestHost.JpegBase64, comment = "gate", timeStamp = "t", latitude = "1", longitude = "2" };
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => SaWriteTests.FullTour();

        Assert.Equal("1", (await Call("/SA/SubmitSiteTour", new { saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { photo }, siteTour = Array.Empty<object>() }, token))
            .GetProperty("status").GetString());
        // Another unit: the call's own allotment check.
        var other = await Call("/SA/SubmitSiteTour", new { saId = Lead, zedId = "ZEDMSME000099", certificationType = "Silver", siteTourPhotos = new[] { photo } }, token);
        Assert.Equal("Site Assessment data not yet allocated for the ZEDID: ZEDMSME000099", other.GetProperty("errorMessage").GetString());
        // Another assessor's name with this token, and no token at all.
        AssertExpired(await Call("/SA/SubmitSiteTour", new { saId = Co, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { photo } }, token));
        AssertExpired(await Call("/SA/SubmitSiteTour", new { saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { photo } }, null));
    }

    // ---------------------------------------------------------------- Reads need the token

    [Theory]
    [InlineData("/SA/Assessments")]
    [InlineData("/SA/Assessment")]
    [InlineData("/SA/Notifications")]
    [InlineData("/SA/Reports")]
    public async Task The_reads_need_the_assessors_token_even_in_monitor_mode(string path)
    {
        var token = await TokenAsync();
        // Default mode (Monitor) for the installed app: the new calls are refused all the same.
        AssertExpired(await Call(path, new { saId = Lead, zedId = Zed }, null));
        AssertExpired(await Call(path, new { saId = Lead, zedId = Zed }, "h1.forged.token"));
        AssertExpired(await Call(path, new { saId = Co, zedId = Zed }, token));
        AssertExpired(await Call(path, new { zedId = Zed }, token));
        Assert.Equal("1", (await Call(path, new { saId = Lead, zedId = Zed }, token)).GetProperty("status").GetString());

        // A Users row that is no longer an active assessor signs the app out.
        _active = false;
        AssertExpired(await Call(path, new { saId = Lead, zedId = Zed }, token));
    }

    [Fact]
    public async Task Assessments_answers_the_list_and_counts()
    {
        var e = await Call("/SA/Assessments", new { saId = Lead }, await TokenAsync());
        Assert.Equal(5, e.GetProperty("assessments").GetArrayLength());
        Assert.Equal(5, e.GetProperty("counts").GetProperty("total").GetInt32());
        var args = _t.CallsTo(SaAppData.AssessmentsSql).Last().Args;
        Assert.Equal(Lead, FakeSql.Arg(args, "UserId"));
        Assert.True(DateTime.Parse(FakeSql.Arg(args, "Since")!, System.Globalization.CultureInfo.CurrentCulture) < DateTime.Now.AddMonths(-11));
    }

    // ---------------------------------------------------------------- SA/Assessment

    /// <summary>2026-12-17 (certification test: "KanpurKANPUR NAGARUTTAR PRADESH208001"): the address as on the certificate.</summary>
    [Fact]
    public async Task The_unit_address_has_its_separators()
    {
        _t.Fake.Queries[SAController.UnitAddressSql] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { PAddress = "12/4 Industrial Area ", PDistrictName = "KANPUR NAGAR", PStateName = "UTTAR PRADESH", PPin = "208001" }]
            : [];
        var login = await _t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "sa-phone" } });
        Assert.Equal("12/4 Industrial Area, KANPUR NAGAR, UTTAR PRADESH-208001", login.GetProperty("companyProfile").GetProperty("unitAddress").GetString());
    }

    [Theory]
    [InlineData("Plot 1", "Agra", "UP", "282001", "Plot 1, Agra, UP-282001")]
    [InlineData("Plot 1", "", " UP ", null, "Plot 1, UP")]
    [InlineData(null, null, null, "282001", "282001")]
    [InlineData(null, null, null, null, "")]
    public void Address_parts_are_joined_as_on_the_certificate(string? address, string? district, string? state, string? pin, string expected) =>
        Assert.Equal(expected, SAController.JoinAddress(address, district, state, pin));

    [Fact]
    public async Task Assessment_is_the_login_answer_for_the_unit_without_the_password()
    {
        var login = JsonNode.Parse((await _t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "sa-phone" } })).GetRawText())!.AsObject();
        Assert.Equal("1", login["status"]!.GetValue<string>());
        login.Remove("appToken");

        var e = await Call("/SA/Assessment", new { saId = Lead, zedId = Zed, certificationType = "silver" }, await TokenAsync());
        Assert.False(e.TryGetProperty("appToken", out _));
        Assert.Equal(login.ToJsonString(), JsonNode.Parse(e.GetRawText())!.ToJsonString());
        Assert.Equal(PasswordStore.RefusedValue, FakeSql.Arg(_t.LastArgs("SP_APP_SA_CHECK_LOGIN"), "Password"));
    }

    [Fact]
    public async Task An_assessor_signs_in_on_one_phone_until_the_admin_releases_it()
    {
        Assert.Equal("1", (await SignIn()).GetProperty("status").GetString());
        // 2026-11-18: the phone is registered with its app version and the sign-in's IP.
        var remembered = _t.Devices.Remembered.Last();
        Assert.Equal(("SA", Lead, "sa-phone", "1.0"), (remembered.App, remembered.User, remembered.Device!.deviceId, remembered.AppVersion));
        // Another phone: both sign-ins refuse it, and the refusal is recorded.
        var other = await _t.Json("/SA/SignIn", new { assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } });
        Assert.Equal("0", other.GetProperty("status").GetString());
        Assert.Equal(SAController.OtherPhone("Test Phone"), other.GetProperty("errorMessage").GetString());
        Assert.False(other.TryGetProperty("appToken", out _));
        var login = await _t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } });
        Assert.Equal(SAController.OtherPhone("Test Phone"), login.GetProperty("errorMessage").GetString());
        Assert.Equal("This account is registered on another phone (Test Phone). Ask your Master Admin to release it.", login.GetProperty("errorMessage").GetString());
        // The refused SA/Login (it names the unit too) is in the sign-in log under the assessor, where the portal's panel reads it.
        var logged = _t.Fake.Calls.Last(c => c.Name.StartsWith("INSERT INTO dbo.V4LoginEvents", StringComparison.Ordinal));
        Assert.Equal(Lead, FakeSql.Arg(logged.Args, "UserId"));
        Assert.Equal("Site assessment app", FakeSql.Arg(logged.Args, "App"));
        Assert.Equal("Failed", FakeSql.Arg(logged.Args, "Result"));
        Assert.Contains(_t.Devices.Events, e => e.Device == "new-phone" && e.Refused);
        // No device information: refused (it could not be told apart).
        var none = await _t.Json("/SA/SignIn", new { assessorId = Lead, password = Password, version = "1.0" });
        Assert.Equal(SAController.DeviceInfoMissing, none.GetProperty("errorMessage").GetString());

        // The Admin releases the phone: the next sign-in registers the new one, which is then the only one.
        _t.Devices.Known.Clear();
        Assert.Equal("1", (await _t.Json("/SA/SignIn", new { assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } }))
            .GetProperty("status").GetString());
        Assert.Equal("0", (await SignIn()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_emergency_setting_turns_the_rule_off_for_the_app_only()
    {
        _t.Settings["Mobile:DeviceBindingApps:SA"] = "Monitor";
        Assert.Equal("1", (await SignIn()).GetProperty("status").GetString());
        var other = await _t.Json("/SA/SignIn", new { assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } });
        Assert.Equal("1", other.GetProperty("status").GetString());
        // Recorded, not refused; both phones are kept, so the latest is the one kept when the rule is back on.
        Assert.Contains(_t.Devices.Events, e => e.Device == "new-phone" && !e.Refused);
        Assert.Equal(["sa-phone", "new-phone"], _t.Devices.Known[(MobileApps.SiteAssessor, Lead)]);
    }

    [Fact]
    public async Task Assessment_refuses_as_login_did()
    {
        var token = await TokenAsync();
        var e = await Call("/SA/Assessment", new { saId = Lead, zedId = "ZEDMSME000099" }, token);
        Assert.Equal("Site Assessment data not yet allocated for the ZEDID: ZEDMSME000099", e.GetProperty("errorMessage").GetString());
        // A level that is not the unit's open one.
        e = await Call("/SA/Assessment", new { saId = Lead, zedId = Zed, certificationType = "Gold" }, token);
        Assert.Equal("Site Assessment data not yet allocated for the ZEDID: " + Zed, e.GetProperty("errorMessage").GetString());
        _status = 13;
        e = await Call("/SA/Assessment", new { saId = Lead, zedId = Zed }, token);
        Assert.Equal("SA Closing Meeting Submitted, hence SA is deemed completed for the ZEDID: " + Zed, e.GetProperty("errorMessage").GetString());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("companyProfile").ValueKind);
    }

    // 2027-01-02 (rule 72, the user: "Co-assessor cannot log into the respective case after final submission").

    [Fact]
    public async Task A_co_assessor_cannot_open_the_case_after_the_own_final_submission()
    {
        var token = await TokenAsync();
        var done = 0;
        _t.Fake.Queries[SaAppData.CoDoneSql] = _ => [done];
        Assert.Equal("1", (await Call("/SA/Assessment", new { saId = Lead, zedId = Zed }, token)).GetProperty("status").GetString());
        done = 1;
        var e = await Call("/SA/Assessment", new { saId = Lead, zedId = Zed }, token);
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal("You have completed your final submission, so this case is closed for you. ZEDID: " + Zed, e.GetProperty("errorMessage").GetString());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("companyProfile").ValueKind);
        var args = _t.CallsTo(SaAppData.CoDoneSql).Last().Args;
        Assert.Equal((Lead, Zed, "Silver"), (FakeSql.Arg(args, "UserId"), FakeSql.Arg(args, "ZedId"), FakeSql.Arg(args, "Level")));
    }

    [Fact]
    public void A_case_finished_by_the_co_assessor_is_submitted_and_closed_in_the_list()
    {
        SaAppData.AssessmentRow Case(int status, bool done) => new()
        {
            ZedId = Zed, Certification = "Silver", CertificationStatus = status, OpenMeetingSubmitted = true, SiteAssessorId = Lead, CoAssessorId = Co, CoSubmitted = done,
        };
        var a = SaAppData.Assessment(Case(9, true), Co);
        Assert.Equal(("submitted", "Submitted", false, false), (a.stage, a.statusLabel, a.canOpen, a.canStart));
        Assert.Equal("submitted", SaAppData.Report(Case(9, true), Co).stage);
        var open = SaAppData.Assessment(Case(9, false), Co);
        Assert.Equal(("inProgress", true), (open.stage, open.canOpen));
        // From the closing meeting on, the case's own stage.
        Assert.Equal("underReview", SaAppData.Assessment(Case(15, false), Co).stage);
    }

    /// <summary>The co-assessor's own Final Submit row decides (ZED_TEST_SQL; rolled back): not the lead's list, not a replaced co-assessor's.</summary>
    [Fact]
    public async Task The_co_assessors_finished_case_moves_to_the_completed_ones_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        const string zed = "ZEDMCODONE72";
        Dapper.DbString A(string v) => new() { Value = v, IsAnsi = true, Length = 50 };
        object Args(string user) => new
        {
            UserId = A(user), Since = (DateTime?)DateTime.Today.AddYears(-1), ZedId = A(zed), Level = A("Gold"),
            Search = (string?)null, From = (DateTime?)null, Offset = 0, PageSize = 50,
        };
        async Task<(string? Stage, bool Open, int Reports, int Page, int Counted, int Done)> See(string user)
        {
            var row = (await Dapper.SqlMapper.QueryAsync<SaAppData.AssessmentRow>(conn, SaAppData.AssessmentsSql, Args(user), tx)).Single(r => r.ZedId == zed);
            var a = SaAppData.Assessment(row, user);
            return (a.stage, a.canOpen == true,
                (await Dapper.SqlMapper.QueryAsync<SaAppData.AssessmentRow>(conn, SaAppData.ReportsSql, Args(user), tx)).Count(r => r.ZedId == zed),
                (await Dapper.SqlMapper.QueryAsync<SaAppData.AssessmentRow>(conn, SaAppData.ReportsPageSql, Args(user), tx)).Count(r => r.ZedId == zed),
                (await Dapper.SqlMapper.QueryAsync<SaAppData.ReportCountRow>(conn, SaAppData.ReportsCountsSql, Args(user), tx)).Sum(r => r.AllCount),
                await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, SaAppData.CoDoneSql, Args(user), tx));
        }
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, ModeOfAssessment, SiteAssessorId, CoAssessorId, AssessmentDate, CreatedDate) " +
            "VALUES ('" + zed + "', 'Gold', 9, 'Onsite Assessment', 'LEAD72', 'CO72', GETDATE(), GETDATE()); " +
            "INSERT dbo.Meetings (ZedId, CertificationType, AssessorId, MeetingType) VALUES ('" + zed + "', 'Gold', 'LEAD72', 'Open Meeting');", transaction: tx);
        Assert.Equal(("inProgress", true, 0, 0, 0, 0), await See("CO72"));
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.Meetings (ZedId, CertificationType, AssessorId, MeetingType) VALUES ('" + zed + "', 'Gold', 'CO72', 'Final Submit');", transaction: tx);
        Assert.Equal(("submitted", false, 1, 1, 1, 1), await See("CO72"));
        Assert.Equal(("inProgress", true, 0, 0, 0, 0), await See("LEAD72"));
        // Another co-assessor in their place has the work still to do.
        await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE dbo.MsmeCertifications SET CoAssessorId = 'CO73' WHERE ZedId = '" + zed + "';", transaction: tx);
        Assert.Equal(("inProgress", true, 0, 0, 0, 0), await See("CO73"));
        // After the lead's closing the case is listed once.
        await Dapper.SqlMapper.ExecuteAsync(conn, "UPDATE dbo.MsmeCertifications SET CoAssessorId = 'CO72', CertificationStatus = 13 WHERE ZedId = '" + zed + "';", transaction: tx);
        Assert.Equal(("submitted", false, 1, 1, 1, 0), await See("CO72"));
    }

    // ---------------------------------------------------------------- SA/Notifications

    [Fact]
    public async Task Notifications_are_made_from_the_history_and_the_units_state()
    {
        var e = await Call("/SA/Notifications", new { saId = Lead }, await TokenAsync());
        var list = e.GetProperty("notifications").EnumerateArray().ToList();
        var types = list.Select(n => n.GetProperty("type").GetString()).ToList();
        Assert.Equal(6, list.Count);
        Assert.Equal(["allotted", "certified", "ncAnswered", "ncRaised", "reminder", "sentBack"], types.Order(StringComparer.Ordinal));

        // Newest first: the reminder is made now.
        Assert.Equal("reminder", types[0]);
        Assert.Equal("Site assessment tomorrow", list[0].GetProperty("title").GetString());
        Assert.Equal($"r-ZEDMSME000002-Gold-{_tomorrow:yyyyMMdd}", list[0].GetProperty("id").GetString());

        var allotted = list.Single(n => n.GetProperty("type").GetString() == "allotted");
        Assert.Equal("h101", allotted.GetProperty("id").GetString());
        Assert.StartsWith("Co-Assessor · Unit 2 (ZEDMSME000002) · ZED Gold.", allotted.GetProperty("text").GetString());
        Assert.Equal("ZEDMSME000002", allotted.GetProperty("zedId").GetString());

        // NC answered by the MSME (status 14, Nc2Status 2): dated by its history row.
        var nc = list.Single(n => n.GetProperty("type").GetString() == "ncAnswered");
        Assert.Equal("nc-ZEDMSME000003-ZEDX-2", nc.GetProperty("id").GetString());
        Assert.Contains("answered NC round 2", nc.GetProperty("text").GetString());
        Assert.Equal(DateTime.Now.AddDays(-4).Date, DateTime.Parse(nc.GetProperty("date").GetString()!, System.Globalization.CultureInfo.InvariantCulture).Date);

        Assert.Equal("NC round 2 raised", list.Single(n => n.GetProperty("type").GetString() == "ncRaised").GetProperty("title").GetString());
        Assert.Contains("Agency send back to Assessor On November 1, 2026", list.Single(n => n.GetProperty("type").GetString() == "sentBack").GetProperty("text").GetString());
        Assert.Equal("h103", list.Single(n => n.GetProperty("type").GetString() == "certified").GetProperty("id").GetString());
        Assert.Equal(Lead, FakeSql.Arg(_t.CallsTo(SaAppData.HistorySql).Last().Args, "UserId"));
    }

    // ---------------------------------------------------------------- SA/Reports

    [Fact]
    public async Task Reports_list_submitted_assessments_without_the_report()
    {
        var e = await Call("/SA/Reports", new { saId = Lead }, await TokenAsync());
        var reports = e.GetProperty("reports");
        Assert.Equal(3, reports.GetArrayLength());

        // 2026-12-03 (the user): assessors are not shown the report, even of a certified record.
        Assert.False(reports[0].GetProperty("reportAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, reports[0].GetProperty("reportPath").ValueKind);
        Assert.Equal(JsonValueKind.Null, reports[0].GetProperty("reportLinkPath").ValueKind);
        Assert.Equal("Certified", reports[0].GetProperty("statusLabel").GetString());

        // A rejected copy: its record id for the report, the unit's ZED ID beside it.
        Assert.Equal("ZEDMSME000006_D_45", reports[1].GetProperty("zedId").GetString());
        Assert.Equal("ZEDMSME000006", reports[1].GetProperty("baseZedId").GetString());
        Assert.False(reports[1].GetProperty("reportAvailable").GetBoolean());
        Assert.Equal("rejected", reports[1].GetProperty("stage").GetString());

        // Closing meeting done, not certified yet: no report.
        Assert.False(reports[2].GetProperty("reportAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, reports[2].GetProperty("reportPath").ValueKind);
        Assert.Equal(JsonValueKind.Null, reports[2].GetProperty("reportLinkPath").ValueKind);
        Assert.Equal("Co", reports[2].GetProperty("role").GetString());
    }

    /// <summary>2026-12-03: the installed apps send no page: the whole list as before, no counts and no paged query.</summary>
    [Fact]
    public async Task Reports_without_a_page_answer_the_whole_list_as_before()
    {
        var e = await Call("/SA/Reports", new { saId = Lead, search = "Unit 4", level = "Gold" }, await TokenAsync());
        Assert.Equal(3, e.GetProperty("reports").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("levelCounts").ValueKind);
        Assert.Empty(_t.CallsTo(SaAppData.ReportsPageSql));
        Assert.Empty(_t.CallsTo(SaAppData.ReportsCountsSql));
    }

    private void PagedReports()
    {
        _t.Fake.Queries[SaAppData.ReportsPageSql] = _ =>
        [
            Row("ZEDMSME000004", "Gold", 16, statusDate: DateTime.Now.AddDays(-3)),
            Row("ZEDMSME000006_D_45", "Gold", 99, baseZedId: "ZEDMSME000006"),
        ];
        // Per level and month: every report (AllCount) and those matching the search and the period (Count).
        _t.Fake.Queries[SaAppData.ReportsCountsSql] = _ =>
        [
            new { Certification = "Gold", Month = "2026-11", AllCount = 9, Count = 4 },
            new { Certification = "Gold", Month = "2026-12", AllCount = 3, Count = 3 },
            new { Certification = "ZEDX", Month = "2026-12", AllCount = 2, Count = 1 },
            new { Certification = "Silver", Month = "2026-10", AllCount = 5, Count = 2 },
            new { Certification = "Silver", Month = (string?)null, AllCount = 1, Count = 0 },
        ];
    }

    [Fact]
    public async Task Reports_page_is_filtered_and_paged_in_sql_with_the_counts()
    {
        PagedReports();
        var e = await Call("/SA/Reports",
            new { saId = Lead, page = 2, pageSize = 2, search = " Unit_6% ", level = "Gold", period = "last3Months" }, await TokenAsync());

        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(2, e.GetProperty("reports").GetArrayLength());
        Assert.Equal("ZEDMSME000006", e.GetProperty("reports")[1].GetProperty("baseZedId").GetString());
        Assert.Equal(2, e.GetProperty("page").GetInt32());
        Assert.Equal(2, e.GetProperty("pageSize").GetInt32());
        // Gold only: 4 + 3; the assessor's every report: 20.
        Assert.Equal(7, e.GetProperty("total").GetInt32());
        Assert.Equal(20, e.GetProperty("allTotal").GetInt32());

        // Levels in the registry's order, the level filter left out (Silver and ZED-X keep their counts).
        var levels = e.GetProperty("levelCounts").EnumerateArray()
            .Select(l => (l.GetProperty("code").GetString(), l.GetProperty("name").GetString(), l.GetProperty("count").GetInt32())).ToList();
        Assert.Equal([("Silver", "Silver", 2), ("Gold", "Gold", 7), ("ZEDX", "ZED-X", 1)], levels);
        // Months of the Gold reports, newest first.
        var months = e.GetProperty("monthCounts").EnumerateArray()
            .Select(m => (m.GetProperty("month").GetString(), m.GetProperty("count").GetInt32())).ToList();
        Assert.Equal([("2026-12", 3), ("2026-11", 4)], months);

        // The same filters on both queries: page 2 of 2 rows, the search as a LIKE pattern with its wildcards as text.
        foreach (var sql in new[] { SaAppData.ReportsPageSql, SaAppData.ReportsCountsSql })
        {
            var args = _t.CallsTo(sql).Single().Args;
            Assert.Equal(Lead, FakeSql.Arg(args, "UserId"));
            Assert.Equal("%Unit[_]6[%]%", FakeSql.Arg(args, "Search"));
            Assert.Equal("Gold", FakeSql.Arg(args, "Level"));
            Assert.Equal("2", FakeSql.Arg(args, "Offset"));
            Assert.Equal("2", FakeSql.Arg(args, "PageSize"));
            Assert.Equal(DateTime.Today.AddMonths(-3), DateTime.Parse(FakeSql.Arg(args, "From")!, System.Globalization.CultureInfo.CurrentCulture));
        }
    }

    [Fact]
    public async Task Reports_page_without_filters_counts_every_month()
    {
        PagedReports();
        var e = await Call("/SA/Reports", new { saId = Lead, page = 1, level = "All", period = "all" }, await TokenAsync());
        Assert.Equal(10, e.GetProperty("total").GetInt32());
        Assert.Equal(20, e.GetProperty("pageSize").GetInt32());
        Assert.Equal(["2026-12", "2026-11", "2026-10"], e.GetProperty("monthCounts").EnumerateArray().Select(m => m.GetProperty("month").GetString()));
        var args = _t.CallsTo(SaAppData.ReportsPageSql).Single().Args;
        Assert.Null(FakeSql.Arg(args, "Search"));
        Assert.Null(FakeSql.Arg(args, "Level"));
        Assert.Null(FakeSql.Arg(args, "From"));
        Assert.Equal("0", FakeSql.Arg(args, "Offset"));
    }

    [Theory]
    [InlineData(0, null, 1, 20)]
    [InlineData(3, 500, 3, 50)]
    [InlineData(1, 0, 1, 1)]
    public void Reports_paging_is_kept_in_bounds(int page, int? pageSize, int expectedPage, int expectedSize)
    {
        var q = SaAppData.ReportsQuery.Of(new Models.Assessor.SaReportsRequest { page = page, pageSize = pageSize }, new DateTime(2026, 12, 3));
        Assert.Equal(expectedPage, q.Page);
        Assert.Equal(expectedSize, q.PageSize);
    }

    [Theory]
    [InlineData("thisMonth", null, "2026-12-01")]
    [InlineData("last12Months", null, "2025-12-03")]
    [InlineData("all", null, null)]
    [InlineData("last3Months", "2026-01-15", "2026-01-15")]
    [InlineData(null, "15/01/2026", null)]
    public void Reports_period_gives_the_first_date(string? period, string? fromDate, string? expected)
    {
        var q = SaAppData.ReportsQuery.Of(new Models.Assessor.SaReportsRequest { page = 1, period = period, fromDate = fromDate }, new DateTime(2026, 12, 3));
        Assert.Equal(expected is null ? null : DateTime.ParseExact(expected, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), q.From);
    }

    /// <summary>
    /// 2026-12-24 (full application run): a remote surveillance round opens in the app only when it was begun there; the app's
    /// punches of the unit's earlier onsite round do not make it so. On ZED_SURVEILLANCE next to ZED_TEST_SQL's main database.
    /// </summary>
    [Fact]
    public async Task An_earlier_rounds_punch_does_not_open_a_remote_round_in_the_app()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var key = new { ZedId = "ZEDMPUNCHES2", Certification = "Silver" };
        const string punch = "INSERT dbo.ZedDailyAttendance (ZedId, Certification, ConsultantId, AttendanceType, CreatedDate) VALUES (@ZedId, @Certification, 'LEAD1', 'LOGIN', ";
        await Dapper.SqlMapper.ExecuteAsync(conn, punch + "DATEADD(MONTH, -20, GETDATE()))", key, tx);
        await Dapper.SqlMapper.ExecuteAsync(conn, "INSERT dbo.MsmeCertifications (ZedId, Certification, AssessmentVisit, CreatedDate) VALUES (@ZedId, @Certification, 'Remote', DATEADD(DAY, -1, GETDATE()))", key, tx);
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, SaAppData.SurveillanceOnsiteVisitSql, key, tx));
        await Dapper.SqlMapper.ExecuteAsync(conn, punch + "GETDATE())", key, tx);
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, SaAppData.SurveillanceOnsiteVisitSql, key, tx));
    }

    /// <summary>
    /// 2026-12-03: the paged reports and their counts on a real database (ZED_TEST_SQL = a connection string of a migrated
    /// database, e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE): the rows map, a page holds what the counts say, every filter runs.
    /// </summary>
    [Fact]
    public async Task Reports_page_and_counts_run_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var assessors = await db.QuerySqlAsync<SaAppData.UserRow>(
            "SELECT TOP (5) SiteAssessorId AS UserId FROM dbo.MsmeCertifications WHERE CertificationStatus >= 13 AND SiteAssessorId IS NOT NULL GROUP BY SiteAssessorId ORDER BY COUNT(*) DESC;");
        foreach (var a in assessors.Append(new SaAppData.UserRow { UserId = "NOBODY" }))
        {
            var userId = new Dapper.DbString { Value = a.UserId!.Trim(), IsAnsi = true, Length = 50 };
            object Args(string? search, string? level, DateTime? from, int offset = 0, int size = 50) => new
            {
                UserId = userId,
                Search = search,
                Level = new Dapper.DbString { Value = level, IsAnsi = true, Length = 50 },
                From = from,
                Offset = offset,
                PageSize = size,
            };
            var counts = await db.QuerySqlAsync<SaAppData.ReportCountRow>(SaAppData.ReportsCountsSql, Args(null, null, null));
            var page = await db.QuerySqlAsync<SaAppData.AssessmentRow>(SaAppData.ReportsPageSql, Args(null, null, null));
            var all = await db.QuerySqlAsync<SaAppData.AssessmentRow>(SaAppData.ReportsSql, new { UserId = userId, Since = (DateTime?)null });
            Assert.Equal(Math.Min(50, counts.Sum(c => c.Count)), page.Count);
            Assert.Equal(counts.Sum(c => c.AllCount), counts.Sum(c => c.Count));
            Assert.Equal(Math.Min(200, counts.Sum(c => c.AllCount)), all.Count);
            // Every filter at once, and a search with LIKE's wildcards as text.
            await db.QuerySqlAsync<SaAppData.ReportCountRow>(SaAppData.ReportsCountsSql, Args("%ZED[_]%", "Gold", DateTime.Today.AddMonths(-12)));
            await db.QuerySqlAsync<SaAppData.AssessmentRow>(SaAppData.ReportsPageSql, Args("%ZED[_]%", "Gold", DateTime.Today.AddMonths(-12), 20, 20));
        }
    }

    // ---------------------------------------------------------------- Site tour sections

    private void OpenSiteTour()
    {
        _t.Sql.Allot(Zed, "Silver", Lead, Co);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?> { ["OpenMeetingSubmitted"] = true }]);
        // The team's photos stored so far: every standard section has its minimum (the lead's site tour needs them all).
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => SaWriteTests.FullTour();
    }

    private static object TourPhoto(string photoId, string? section, string? comment) => new
    {
        photoId, photo = AssessorTestHost.JpegBase64, comment, section, timeStamp = "t", latitude = "1", longitude = "2",
    };

    [Fact]
    public async Task Site_tour_photos_carry_their_section_in_the_stored_name()
    {
        OpenSiteTour();
        var e = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            siteTourPhotos = new[]
            {
                TourPhoto("t1", "3", "CNC line"), TourPhoto("t2", "safety & fire", null), TourPhoto("t3", null, "old app"),
                TourPhoto("t4", "10", new string('x', 100)),   // the longest remark allowed (EvidenceNames, 100)
            },
            siteTour = Array.Empty<object>(),
        });
        Assert.Equal("1", e.GetProperty("status").GetString());
        var rows = AssessorTestHost.Tvp(_t.LastArgs("SP_APP_SA_SAVE_PHOTOS"), "PhotoList")!;
        Assert.Equal("3. Production / Machine Shop - CNC line", rows.Rows[0]["Name"]);
        Assert.Equal("9. Safety & Fire", rows.Rows[1]["Name"]);
        Assert.Equal("old app", rows.Rows[2]["Name"]);
        Assert.Equal("10. Environment & Housekeeping - " + new string('x', 100), rows.Rows[3]["Name"]);
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "t1.jpg")));
    }

    [Fact]
    public async Task An_unknown_section_is_refused_before_anything_is_stored()
    {
        OpenSiteTour();
        foreach (var section in new[] { "11", "0", "Canteen" })
        {
            var e = await _t.Json("/SA/SubmitSiteTour", new
            {
                saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("t1", "1", "ok"), TourPhoto("t2", section, "x") },
            });
            Assert.Equal("0", e.GetProperty("status").GetString());
            Assert.Equal(SAController.UnknownSiteTourSection, e.GetProperty("errorMessage").GetString());
        }
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task A_section_takes_at_most_its_maximum_counting_the_team_photos()
    {
        OpenSiteTour();
        // Unit Entrance & Signage takes 2: one stored (an earlier tour), one resent (counted once), one new is too many.
        // Every other section has its minimum stored.
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => StoredTour("entrance", 1)
            .Concat([new { PhotoId = "l1", Name = "1. Unit Entrance & Signage - gate" }, new { PhotoId = "t1", Name = "1. Unit Entrance & Signage - board" }]).ToList();
        var ok = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("t1", "entrance", "board") }, siteTour = new[] { Ref("t1", "entrance") },
        });
        Assert.Equal("1", ok.GetProperty("status").GetString());

        var e = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("t1", "entrance", "board"), TourPhoto("t2", "1", "name board") },
            siteTour = new[] { Ref("t1", "entrance"), Ref("t2", "1") },
        });
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal("Site Tour: \"Unit Entrance & Signage\" takes at most 2 photos. Please remove the extra photos.", e.GetProperty("errorMessage").GetString());
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    private static object Ref(string photoId, string section) => new { photoId, section };

    /// <summary>The team's photos stored: the minimum of every standard section but <paramref name="shortId"/>, which has <paramref name="shortBy"/> fewer.</summary>
    private static List<object> StoredTour(string shortId, int shortBy) => SiteTourSections.Defaults
        .SelectMany((s, i) => Enumerable.Range(1, s.Id == shortId ? s.Min - shortBy : s.Min)
            .Select(n => (object)new { PhotoId = $"{s.Id}-{n}", Name = $"{i + 1}. {s.Title} - co {n}" }))
        .ToList();

    [Fact]
    public async Task The_lead_site_tour_leaving_out_sections_is_refused_naming_each_of_them_before_anything_is_stored()
    {
        OpenSiteTour();
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => [];
        // The owner's case: photos of two sections only; the whole tour comes with the first chunk of three.
        var e = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver",
            siteTourPhotos = new[] { TourPhoto("t1", "entrance", "gate"), TourPhoto("t2", "inward", "GRN"), TourPhoto("t3", "inward", "racks") },
            siteTour = new[] { Ref("t1", "entrance"), Ref("t2", "inward"), Ref("t3", "inward") },
        });
        Assert.Equal("0", e.GetProperty("status").GetString());
        var message = e.GetProperty("errorMessage").GetString()!;
        Assert.StartsWith(
            "Site Tour cannot be submitted yet: every section needs its photos. Please capture: \"Production / Machine Shop\" (0 of 3 photos), \"In-process Inspection\" (0 of 2 photos), ",
            message);
        Assert.EndsWith("\"Environment & Housekeeping\" (0 of 2 photos).", message);
        Assert.DoesNotContain("Unit Entrance", message);
        Assert.DoesNotContain("Raw Material", message);
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task The_lead_site_tour_counts_the_team_photos_and_the_whole_tour_whichever_chunk_carries_the_image()
    {
        OpenSiteTour();
        // The co-assessor has sent every section's minimum but Production (2 of 3).
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => StoredTour("production", 1);

        // The lead's tour has a third Production photo in a later chunk: the first chunk (a Utilities photo) is accepted.
        var tour = new[] { Ref("u3", "utilities"), Ref("p3", "production") };
        var first = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("u3", "utilities", "compressor") }, siteTour = tour,
        });
        Assert.Equal("1", first.GetProperty("status").GetString());
        Assert.True(File.Exists(_t.FileUnderRoot("SaPhotos", Zed, "Silver", "SiteTour", "u3.jpg")));

        // Without that photo the section is named with what it has.
        var short_ = await _t.Json("/SA/SubmitSiteTour", new
        {
            saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("u3", "utilities", "compressor") },
            siteTour = new[] { Ref("u3", "utilities") },
        });
        Assert.Equal(
            "Site Tour cannot be submitted yet: every section needs its photos. Please capture: \"Production / Machine Shop\" (2 of 3 photos).",
            short_.GetProperty("errorMessage").GetString());
        Assert.Single(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
    }

    [Fact]
    public async Task An_older_app_of_the_lead_is_asked_to_update_and_the_co_assessor_is_refused_the_site_tour()
    {
        OpenSiteTour();
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => [];
        var older = await _t.Json("/SA/SubmitSiteTour", new { saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("t1", "entrance", "gate") } });
        Assert.Equal("0", older.GetProperty("status").GetString());
        Assert.Equal(SAController.SiteTourNeedsUpdate, older.GetProperty("errorMessage").GetString());
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));

        // 2026-12-03: the site tour is the lead's only; a co-assessor's photos (with or without the photo list, even with
        // every section already full) are refused before anything is stored.
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => SaWriteTests.FullTour();
        foreach (var co in new[]
        {
            await _t.Json("/SA/SubmitSiteTour", new { saId = Co, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("c1", "entrance", "gate") }, siteTour = new[] { Ref("c1", "entrance") } }),
            await _t.Json("/SA/SubmitSiteTour", new { saId = Co, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("c2", null, "old app") } }),
        })
        {
            Assert.Equal("0", co.GetProperty("status").GetString());
            Assert.Equal(SAController.SiteTourLeadOnly, co.GetProperty("errorMessage").GetString());
        }
        Assert.Empty(_t.CallsTo("SP_APP_SA_SAVE_PHOTOS"));
        Assert.Empty(_t.AllFiles());
    }

    [Fact]
    public async Task The_unit_gets_the_admin_sections_of_its_level_and_sector_with_the_photos_uploaded()
    {
        // Admin: a Gold-only section, one for NIC 24 (the unit's sector) and one switched off.
        var sections = new[]
        {
            new SiteTourSection("gate", "Gate", "Name board", 1, 2, [], []),
            new SiteTourSection("gold", "Gold only", null, 1, 2, ["Gold"], []),
            new SiteTourSection("forge", "Forge shop", "Furnaces", 2, 4, [], ["24"]),
            new SiteTourSection("off", "Old section", null, 1, 1, [], [], Active: false),
        };
        _t.Fake.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [new { SettingKey = SiteTourSections.Key, SettingValue = JsonSerializer.Serialize(sections, new JsonSerializerOptions(JsonSerializerDefaults.Web)) }];
        _t.Fake.Queries[global::Zed.Core.Forms.AppFormUnit.SectorSql] = _ => ["24 - Manufacture of basic metals"];
        _t.Fake.Queries[SiteTourSections.PhotosSql] = _ => [new { PhotoId = "a", Name = "2. Forge shop - furnace" }, new { PhotoId = "b", Name = "1. Gate" }];

        var d = await Call("/SA/Assessment", new { saId = Lead, zedId = Zed, certificationType = "Silver" }, await TokenAsync());
        var list = d.GetProperty("siteTourSections");
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal("gate", list[0].GetProperty("id").GetString());
        Assert.Equal(1, list[0].GetProperty("uploaded").GetInt32());
        Assert.Equal("Forge shop", list[1].GetProperty("title").GetString());
        Assert.Equal(2, list[1].GetProperty("no").GetInt32());
        Assert.Equal(4, list[1].GetProperty("max").GetInt32());
        Assert.Equal(1, list[1].GetProperty("uploaded").GetInt32());

        // A photo of a section not asked of the unit is refused.
        OpenSiteTour();
        var e = await _t.Json("/SA/SubmitSiteTour", new { saId = Lead, zedId = Zed, certificationType = "Silver", siteTourPhotos = new[] { TourPhoto("t9", "gold", "x") } });
        Assert.Equal(SAController.UnknownSiteTourSection, e.GetProperty("errorMessage").GetString());
    }

    [Theory]
    [InlineData("Bronze", 3)]
    [InlineData("Silver", 0)]
    [InlineData("Gold", 0)]
    [InlineData("ZEDX", 0)]
    public void Production_site_tour_setting_gives_bronze_its_three_sections_and_other_levels_none(string level, int count)
    {
        // 2026-12-18 (the user): the server's list is the app's only one; none = the level has no site tour (no built-in fallback).
        var all = SiteTourSections.Defaults.Select((s, i) => i < 3 ? s with { Levels = ["Bronze"] } : s with { Active = false }).ToList();
        var list = SiteTourSections.For(all, new global::Zed.Core.Forms.AppFormUnit(level, "24"));
        Assert.Equal(count, list.Count);
        if (count > 0) Assert.Equal(new[] { "entrance", "inward", "production" }, list.Select(s => s.Id).ToArray());
    }
}
