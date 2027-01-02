using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Data;
using SAC = Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// Staff accounts for the site-assessment and monitoring tests: SP_GET_USER_DETAILS gives the role,
/// SP_GET_SUB_ROLE the sub-roles (as in StaffAuthTests).
/// </summary>
internal static class SiteAssessmentTestUsers
{
    // UserId → (RoleId, Desktop, Site, Financial)
    public static readonly Dictionary<string, (int Role, int Da, int Sa, int Fa)> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AGENCY1"] = (2, 1, 1, 0),
        ["AGENCY2"] = (2, 0, 1, 0),
        ["AGENCYDA"] = (2, 1, 0, 0),
        ["AGENCYFA"] = (2, 0, 0, 1),
        ["ASSESSOR1"] = (3, 0, 1, 0),
        ["ASSESSORDA"] = (3, 1, 0, 0),
        ["ADMIN1"] = (7, 1, 1, 1),
        ["SUPER1"] = (10, 1, 1, 1),
    };

    public static void Register(TestHost host)
    {
        host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
            FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var u)
                ? FakeSql.Sets([new { UserId = id, UserName = id + " name", RoleId = u.Role, Email = "x@y.test" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        host.Sql.Procs["SP_GET_SUB_ROLE"] = args =>
        {
            var u = Users[FakeSql.Arg(args, "UserId")!];
            return FakeSql.Sets([new { DesktopVerification = u.Da, SiteVerification = u.Sa, FinancialVerification = u.Fa }]);
        };
    }

    public static async Task<HttpClient> SignInAsync(TestHost host, string userId)
    {
        var client = await host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }
}

public sealed class SiteAssessmentTests : IDisposable
{
    private readonly TestHost _host = new();
    private static readonly string Tomorrow = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");

    public SiteAssessmentTests()
    {
        SiteAssessmentTestUsers.Register(_host);
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args =>
        {
            var user = FakeSql.Arg(args, "UserId");
            var zed = FakeSql.Arg(args, "ZedId");
            if (FakeSql.Arg(args, "RoleId") == "3")
                return FakeSql.Sets(user == "ASSESSOR1"
                    ? [new { ZedId = "ZEDMSME000001", Certification = "Silver", EnterpriseName = "Acme", ModeOfAssessment = "Onsite Assessment", AssessmentDate = "October 21, 2026", AgencyEmail = "agency@x.test", MobileNo = "9999999999" }]
                    : []);

            var units = new List<object>();
            if (user == "AGENCY1")
                units.Add(new { ZedId = "ZEDMSME000001", Certification = "Silver", PUnitName = "Acme Unit", UnitAddress = "Plot 4", SiteAssessorId = (string?)null, ReasonForRejection = (string?)null, AgencyEmail = "agency@x.test", MobileNo = "9999999999", OwnerName = "A Kumar" });
            if (user == "AGENCY2")
                units.Add(new { ZedId = "ZEDMSME000002", Certification = "Gold", PUnitName = "Other Unit", UnitAddress = "Plot 9", SiteAssessorId = (string?)null, ReasonForRejection = (string?)null, AgencyEmail = "a2@x.test", MobileNo = "8888888888", OwnerName = "B" });
            if (zed is not null) units = units.Where(u => (string)u.GetType().GetProperty("ZedId")!.GetValue(u)! == zed).ToList();

            object[] assessors = user switch
            {
                "AGENCY1" => [new { UserId = "ASR1", UserName = "Lead One" }, new { UserId = "ASR2", UserName = "Co Two" }],
                "AGENCY2" => [new { UserId = "ASR9", UserName = "Nine" }],
                _ => [],
            };
            return FakeSql.Sets(units, assessors, []);
        };
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@acme.test", EnterpriseName = "Acme <b>Castings</b>", Address = "Plot 4", AgencyName = "<script>alert(1)</script>",
            SpocName = "Spoc", AgencyEmailId = "agency@x.test", AgencyMobileNo = "9000000000", FinalSaDate = "October 21, 2026",
            AssessorEmailId = "lead@x.test", AssessorUserId = "ASR1", Password = "LeadSecret#1",
            CoAssessorUserId = "ASR2", CoAssessorEmailId = "co@x.test", CoAssessorPassword = "CoSecret#2", MsmePassword = "MsmeSecret#3",
            ModeOfAssessment = "Onsite Assessment",
        }]);
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> SignIn(string user) => SiteAssessmentTestUsers.SignInAsync(_host, user);

    private static object Allotment(string zedId = "ZEDMSME000001", string certification = "Silver", string lead = "ASR1", string? co = "ASR2",
        string? date = null, string mode = "Onsite Assessment") =>
        new { zedId, certification, siteAssessorId = lead, coAssessorId = co, assessmentDate = date ?? Tomorrow, modeOfAssessment = mode };

    private IEnumerable<object?> CallsTo(string proc) => _host.Sql.Calls.Where(c => c.Name == proc).Select(c => c.Args);

    // ----- access -----

    [Fact]
    public async Task Endpoints_require_sign_in()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/site-assessment/allotments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/site-assessment/remote-assessments")).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
    }

    [Theory]
    [InlineData("ADMIN1", "/api/staff/site-assessment/allotments")]
    [InlineData("ASSESSOR1", "/api/staff/site-assessment/allotments")]
    [InlineData("SUPER1", "/api/staff/site-assessment/allotments")]
    [InlineData("AGENCY1", "/api/staff/site-assessment/remote-assessments")]
    [InlineData("ADMIN1", "/api/staff/site-assessment/remote-assessments")]
    public async Task Other_roles_are_forbidden(string user, string url)
    {
        var client = await SignIn(user);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
    }

    [Fact]
    public async Task Agency_without_site_verification_cannot_allot()
    {
        var client = await SignIn("AGENCYDA");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/site-assessment/allotments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment())).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    [Fact]
    public async Task Assessor_without_site_verification_cannot_list_remote_assessments()
    {
        var client = await SignIn("ASSESSORDA");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/site-assessment/remote-assessments")).StatusCode);
    }

    // ----- lists -----

    [Fact]
    public async Task Agency_list_is_the_agencys_own_and_omits_other_columns()
    {
        var client = await SignIn("AGENCY1");
        var body = await client.GetFromJsonAsync<JsonElement>("/api/staff/site-assessment/allotments?userId=AGENCY2&roleId=7");

        var call = Assert.Single(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
        Assert.Equal("AGENCY1", FakeSql.Arg(call, "UserId"));
        Assert.Equal("2", FakeSql.Arg(call, "RoleId"));
        Assert.Equal("SA", FakeSql.Arg(call, "AllotmentType"));

        var unit = Assert.Single(body.GetProperty("units").EnumerateArray());
        Assert.Equal("ZEDMSME000001", unit.GetProperty("ZedId").GetString());
        Assert.False(unit.TryGetProperty("AgencyEmail", out _));
        Assert.False(unit.TryGetProperty("MobileNo", out _));
        Assert.Equal(["ASR1", "ASR2"], body.GetProperty("assessors").EnumerateArray().Select(a => a.GetProperty("userId").GetString()));
    }

    /// <summary>
    /// 2026-11-30 (zedv3): an assessor ticked for Bronze onsite only (a Bronze Assessor, the procedure's third list) was never
    /// offered; and the assessors are offered and allotted by the states and NIC sectors the agency set on them.
    /// </summary>
    [Fact]
    public async Task Bronze_assessors_are_offered_and_assessors_are_limited_to_their_states_and_sectors()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args => FakeSql.Sets(
            [new { ZedId = "ZEDM000016", Certification = "Bronze", PUnitName = "Ferro Metals", UnitAddress = "Durg", SiteAssessorId = (string?)null,
                   ReasonForRejection = (string?)null, PStateName = "CHHATTISGARH", TwoDigitActivity = "24", Activity = "Manufacturing" }],
            [new { UserId = "ASR1", UserName = "Lead One" }],
            [new { UserId = "ZEDAS3658", UserName = "Assessor 2" }, new { UserId = "ASR1", UserName = "Lead One" }]);
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.AssessorScope.ByRoleSql] = _ =>
            [new { UserId = "ZEDAS3658", AssessmentModes = "Bronze=O", AssessorType = "BronzeAssessor" },
             new { UserId = "ASR1", AssessmentModes = "Bronze=O;Silver=D,O", AssessorType = "Assessor" }];
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.AssessorScope.OfUserSql] = args => FakeSql.Arg(args, "UserId") == "ZEDAS3658"
            ? [new { UserId = "ZEDAS3658", AssessmentModes = "Bronze=O", AssessorType = "BronzeAssessor" }]
            : [new { UserId = "ASR1", AssessmentModes = "Bronze=O;Silver=D,O", AssessorType = "Assessor" }];
        // The unit's Bronze case has an onsite visit (its own flow, migration 0117).
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CaseFlows.ReadSql] = _ => [new { AssessmentFlow = "DesktopOnsite" }];
        // ASR1 covers Karnataka only; Assessor 2 has no states set (every one) and sector 24.
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.AssessorAreas.Sql] = _ =>
            [new { UserId = "ASR1", Kind = "S", Value = "KARNATAKA" }, new { UserId = "ZEDAS3658", Kind = "N", Value = "24" }];

        var client = await SignIn("AGENCY1");
        var body = await client.GetFromJsonAsync<JsonElement>("/api/staff/site-assessment/allotments");
        var assessors = body.GetProperty("assessors").EnumerateArray().ToList();
        Assert.Equal(["ASR1", "ZEDAS3658"], assessors.Select(a => a.GetProperty("userId").GetString()));   // once each
        Assert.Equal(["KARNATAKA"], assessors[0].GetProperty("states").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(["24"], assessors[1].GetProperty("nicSectors").EnumerateArray().Select(s => s.GetString()));
        var unit = Assert.Single(body.GetProperty("units").EnumerateArray());
        Assert.Equal("CHHATTISGARH", unit.GetProperty("PlantState").GetString());
        Assert.Equal("24", unit.GetProperty("NicSector").GetString());

        var outside = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment("ZEDM000016", "Bronze", "ASR1", null));
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal("ASR1 does not cover CHHATTISGARH. The agency can add the state on the assessor's page.", await outside.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment("ZEDM000016", "Bronze", "ZEDAS3658", null))).StatusCode);
        Assert.Equal("ZEDAS3658", FakeSql.Arg(Assert.Single(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA")), "SiteAssessorId"));
    }

    [Fact]
    public void An_assessor_covers_a_unit_by_its_states_and_sectors()
    {
        var areas = new Zed.Portal.Features.Staff.Users.AssessorAreas.Areas(["Karnataka"], ["24", "25"]);
        Assert.True(Zed.Portal.Features.Staff.Users.AssessorAreas.Covers(areas, " KARNATAKA ", "24"));
        Assert.False(Zed.Portal.Features.Staff.Users.AssessorAreas.Covers(areas, "Goa", "24"));
        Assert.False(Zed.Portal.Features.Staff.Users.AssessorAreas.Covers(areas, "Karnataka", "10"));
        Assert.True(Zed.Portal.Features.Staff.Users.AssessorAreas.Covers(Zed.Portal.Features.Staff.Users.AssessorAreas.Areas.None, "Goa", "10"));
        Assert.True(Zed.Portal.Features.Staff.Users.AssessorAreas.Covers(areas, null, null));   // the unit's not known: no limit
        Assert.Equal("24", Zed.Portal.Features.Staff.Users.AssessorAreas.UnitSector(" 24 - Manufacture of basic metals"));
    }

    [Fact]
    public async Task Assessor_list_is_scoped_to_the_signed_in_assessor()
    {
        var client = await SignIn("ASSESSOR1");
        var rows = await client.GetFromJsonAsync<JsonElement>("/api/staff/site-assessment/remote-assessments");

        var call = Assert.Single(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
        Assert.Equal("ASSESSOR1", FakeSql.Arg(call, "UserId"));
        Assert.Equal("3", FakeSql.Arg(call, "RoleId"));
        Assert.Equal("RA", FakeSql.Arg(call, "AllotmentType"));
        var row = Assert.Single(rows.EnumerateArray());
        Assert.Equal("Onsite Assessment", row.GetProperty("ModeOfAssessment").GetString());
        Assert.False(row.TryGetProperty("AgencyEmail", out _));
    }

    // ----- allotment -----

    /// <summary>
    /// 2026-11-21 (the product owner): one onsite assessment at a time. The new allotment's days (the date and the level's man-days)
    /// must be free for both assessors; a re-allotment of the same unit does not clash with itself.
    /// </summary>
    /// <summary>2026-11-21 (the product owner): "Bronze onsite assessment can be done multiple in a day": Bronze cases block nobody.</summary>
    [Fact]
    public void Bronze_onsite_assessments_are_not_counted_as_busy_days()
    {
        var sql = Zed.Core.Assessment.AssessorBusyDays.Sql;
        Assert.Equal(2, sql.Split("C.Certification <> 'Bronze'").Length - 1); // main and surveillance
    }

    /// <summary>2026-12-17 (certification test): an assessor whose earlier visit is done (13 and on, certified, rejected) is free.</summary>
    [Fact]
    public void Only_visits_not_yet_done_keep_an_assessor_busy()
    {
        var sql = Zed.Core.Assessment.AssessorBusyDays.Sql;
        Assert.Contains("C.CertificationStatus BETWEEN 8 AND 12", sql);
        Assert.Contains("ISNULL(C.CertificationStatus, 0) < 13", sql);
        Assert.DoesNotContain("C.CertificationStatus >= 8", sql);
    }

    // ----- visit date (2026-12-17, certification test: the agency could not move an allotted visit) -----

    private DateTime? _visitDate = DateTime.Today.AddDays(3);

    private void Visit(int status = 8, int openMeetings = 0, string mode = "Onsite Assessment")
    {
        _host.Sql.Queries[SAC.VisitSql] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001" && FakeSql.Arg(args, "UserId") == "AGENCY1"
            ? [new { CertificationStatus = status, AssessmentDate = _visitDate, ModeOfAssessment = mode, SiteAssessorId = "ASR1", CoAssessorId = "ASR2", OpenMeetings = openMeetings }]
            : [];
        _host.Sql.Queries[SAC.VisitDateSql] = _ => [1];
    }

    private static object NewDate(string date, string? reason = "Unit closed for a festival") =>
        new { zedId = "ZEDMSME000001", certification = "Silver", assessmentDate = date, reason };

    [Fact]
    public async Task Agency_changes_an_allotted_visit_date_and_the_unit_and_assessors_are_mailed()
    {
        Visit(status: 9);
        var newDay = DateTime.Today.AddDays(5);
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(newDay.ToString("yyyy-MM-dd")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var update = Assert.Single(CallsTo(SAC.VisitDateSql));
        Assert.Equal(("ZEDMSME000001", "Silver", "AGENCY1"), (FakeSql.Arg(update, "ZedId"), FakeSql.Arg(update, "Certification"), FakeSql.Arg(update, "UserId")));
        // Both assessors checked for the new days, this visit left out.
        var busy = CallsTo(Zed.Core.Assessment.AssessorBusyDays.Sql).ToList();
        Assert.Equal(["ASR1", "ASR2"], busy.Select(b => FakeSql.Arg(b, "UserId")));
        var line = Assert.Single(CallsTo(Zed.Portal.Features.Staff.Monitoring.CaseHistory.RecordSql));
        Assert.Equal(Zed.Portal.Features.Staff.Monitoring.CaseHistory.VisitDateChanged, FakeSql.Arg(line, "StatusType"));
        var oldText = _visitDate!.Value.ToString("MMMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var newText = newDay.ToString("MMMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"Onsite assessment date changed from {oldText} to {newText} by Agency ", FakeSql.Arg(line, "Descrip"));
        Assert.EndsWith("Reason: Unit closed for a festival", FakeSql.Arg(line, "Descrip"));
        var mails = _host.Email.Sent.ToList();
        Assert.Equal(["unit@acme.test", "lead@x.test", "co@x.test"], mails.Select(m => m.To));
        Assert.All(mails, m =>
        {
            Assert.Contains(newText, m.HtmlBody);
            Assert.DoesNotContain("Secret#", m.HtmlBody);
            Assert.EndsWith("ZEDMSME000001", m.Subject);
        });
    }

    [Fact]
    public async Task Visit_date_is_not_changed_after_the_opening_meeting_or_outside_8_and_9()
    {
        var client = await SignIn("AGENCY1");
        var date = DateTime.Today.AddDays(5).ToString("yyyy-MM-dd");
        Visit(openMeetings: 1);
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(date));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(Zed.Portal.Features.Staff.SiteAssessment.SiteAssessmentController.VisitDateClosed, await r.ProblemTitle());
        Visit(status: 13);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(date))).StatusCode);
        // Another agency's unit.
        Visit();
        var other = await SignIn("AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(date))).StatusCode);
        // Same date, past date.
        Assert.Equal("The visit is already on this date.", await (await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date",
            NewDate(_visitDate!.Value.ToString("yyyy-MM-dd")))).ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date",
            NewDate(DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")))).StatusCode);
        Assert.Equal("Please select a date within 2 months from today.", await (await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date",
            NewDate(DateTime.Today.AddMonths(2).AddDays(1).ToString("yyyy-MM-dd")))).ProblemTitle());
        // Desktop-only sub-role.
        var desk = await SignIn("AGENCYDA");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(date))).StatusCode);
        Assert.Empty(CallsTo(SAC.VisitDateSql));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Visit_date_is_refused_when_an_assessor_is_busy_on_the_new_days()
    {
        Visit();
        _host.Sql.Queries[Zed.Core.Assessment.AssessorBusyDays.DaysSql] = _ => [2];
        _host.Sql.Queries[Zed.Core.Assessment.AssessorBusyDays.Sql] = args => FakeSql.Arg(args, "UserId") == "ASR2"
            ? [new { Source = "Assessment", ZedId = "ZEDMSME000777", Certification = "Gold", AssessmentDate = DateTime.Today.AddDays(6), Days = 2 }]
            : [];
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(DateTime.Today.AddDays(5).ToString("yyyy-MM-dd")));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith("ASR2 already has the onsite assessment of ZEDMSME000777", await r.ProblemTitle());
        Assert.Empty(CallsTo(SAC.VisitDateSql));

        // A remote visit blocks nobody.
        Visit(mode: Zed.Portal.Features.Remote.RemoteAssessmentController.RemoteMode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/site-assessment/visit-date", NewDate(DateTime.Today.AddDays(5).ToString("yyyy-MM-dd")))).StatusCode);
        Assert.Contains("Remote assessment date changed", FakeSql.Arg(Assert.Single(CallsTo(Zed.Portal.Features.Staff.Monitoring.CaseHistory.RecordSql)), "Descrip"));
    }

    [Fact]
    public async Task Allotment_list_offers_the_date_change_for_an_allotted_visit()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = "ZEDMSME000001", Certification = "Silver", PUnitName = "Acme Unit", UnitAddress = "Plot 4", SiteAssessorId = "ASR1", CertificationStatus = 8 }],
            [new { UserId = "ASR1", UserName = "Lead One" }], []);
        _host.Sql.Queries[SAC.AllocatedVisitsSql] = _ =>
            [new { ZedId = "ZEDMSME000003", Certification = "Gold", PUnitName = "Third Unit", SiteAssessorId = "ASR1", CertificationStatus = 9 }];
        _host.Sql.Queries[SAC.VisitDatesSql] = _ =>
        [
            new { ZedId = "ZEDMSME000001", Certification = "Silver", CertificationStatus = 8, AssessmentDate = (DateTime?)DateTime.Today.AddDays(3), OpenMeetings = 0 },
            new { ZedId = "ZEDMSME000003", Certification = "Gold", CertificationStatus = 9, AssessmentDate = (DateTime?)DateTime.Today.AddDays(4), OpenMeetings = 0 },
        ];
        var client = await SignIn("AGENCY1");
        var rows = (await client.GetFromJsonAsync<JsonElement>("/api/staff/site-assessment/allotments")).GetProperty("units").EnumerateArray().ToList();
        Assert.Equal(["ZEDMSME000001", "ZEDMSME000003"], rows.Select(r => r.GetProperty("ZedId").GetString()));
        Assert.All(rows, r => Assert.True(r.GetProperty("CanChangeDate").GetBoolean()));
        Assert.Equal(DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"), rows[0].GetProperty("AssessmentDate").GetString());
    }

    [Fact]
    public async Task Allotment_is_refused_when_an_assessor_has_another_onsite_assessment_on_those_days()
    {
        _host.Sql.Queries[Zed.Core.Assessment.AssessorBusyDays.DaysSql] = _ => [2];
        _host.Sql.Queries[Zed.Core.Assessment.AssessorBusyDays.Sql] = args => FakeSql.Arg(args, "UserId") == "ASR2"
            ? [new { Source = "Surveillance", ZedId = "ZEDMSME000555", Certification = "Gold", AssessmentDate = DateTime.Today.AddDays(2), Days = 2 }]
            : [];
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment());
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith("ASR2 already has the onsite assessment of ZEDMSME000555 (Gold onsite surveillance visit,", await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        var asked = _host.Sql.Calls.Where(c => c.Name == Zed.Core.Assessment.AssessorBusyDays.Sql).Select(c => c.Args).ToList();
        Assert.Equal(DateTime.Today.AddDays(1), FakeSql.Arg(asked[0], "From") is { } f ? DateTime.Parse(f, System.Globalization.CultureInfo.CurrentCulture) : default);
        Assert.Equal(DateTime.Today.AddDays(2), FakeSql.Arg(asked[0], "To") is { } t ? DateTime.Parse(t, System.Globalization.CultureInfo.CurrentCulture) : default);

        // Free: the unit's own allotment (a re-allotment) is left out.
        _host.Sql.Queries[Zed.Core.Assessment.AssessorBusyDays.Sql] = _ => [new { Source = "Assessment", ZedId = "ZEDMSME000001", Certification = "Silver", AssessmentDate = DateTime.Today.AddDays(1), Days = 1 }];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment())).StatusCode);
        Assert.Single(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    [Fact]
    public async Task Agency_allots_its_unit_and_mails_go_out_without_passwords()
    {
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var call = Assert.Single(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call, "Certification"));
        Assert.Equal("ASR1", FakeSql.Arg(call, "SiteAssessorId"));
        Assert.Equal("ASR2", FakeSql.Arg(call, "CoAssessorId"));
        Assert.Equal(Tomorrow, FakeSql.Arg(call, "AssessmentDate"));
        Assert.Equal("Onsite Assessment", FakeSql.Arg(call, "ModeOfAssessment"));

        var mails = _host.Email.Sent.ToList();
        Assert.Equal(["unit@acme.test", "lead@x.test", "co@x.test"], mails.Select(m => m.To));
        Assert.All(mails, m =>
        {
            Assert.DoesNotContain("Secret#", m.HtmlBody);
            Assert.DoesNotContain("<script>", m.HtmlBody);
            Assert.EndsWith("ZEDMSME000001", m.Subject);
        });
        Assert.Contains("&lt;script&gt;", mails[0].HtmlBody);
        Assert.Contains("Acme &lt;b&gt;Castings&lt;/b&gt;", mails[1].HtmlBody);
    }

    [Fact]
    public async Task Agency_cannot_allot_another_agencys_unit()
    {
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments",
            new { zedId = "ZEDMSME000002", certification = "Gold", siteAssessorId = "ASR1", assessmentDate = Tomorrow, modeOfAssessment = "Onsite Assessment", userId = "AGENCY2" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.All(CallsTo("SP_ASSESSMENT_ALLOT_LIST"), c => Assert.Equal("AGENCY1", FakeSql.Arg(c, "UserId")));
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        Assert.Empty(_host.Email.Sent);
    }

    [Theory]
    [InlineData("ASR9", null)]   // lead assessor of another agency
    [InlineData("ASR1", "ASR9")] // co-assessor of another agency
    public async Task Agency_cannot_allot_another_agencys_assessor(string lead, string? co)
    {
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment(lead: lead, co: co));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    [Fact]
    public async Task A_visit_is_at_most_two_months_ahead()
    {
        // 2027-01-02 (the user, rule 89: "Restrict it to 2 months only").
        var day = new DateOnly(2026, 12, 31);
        Assert.Equal(new DateOnly(2027, 2, 28), Zed.Portal.Features.Staff.SiteAssessment.VisitDates.LastDay(day));
        Assert.Null(Zed.Portal.Features.Staff.SiteAssessment.VisitDates.Problem(new DateOnly(2027, 2, 28), day));
        Assert.Equal("Please select a date within 2 months from today.", Zed.Portal.Features.Staff.SiteAssessment.VisitDates.Problem(new DateOnly(2027, 3, 1), day));
        Assert.Equal("Please select a valid assessment date.", Zed.Portal.Features.Staff.SiteAssessment.VisitDates.Problem(new DateOnly(2026, 12, 30), day));
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment(date: DateTime.Today.AddMonths(2).AddDays(1).ToString("yyyy-MM-dd")));
        Assert.Equal("Please select a date within 2 months from today.", await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", Allotment(date: DateTime.Today.AddMonths(2).ToString("yyyy-MM-dd")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    public static TheoryData<object> InvalidAllotments => new()
    {
        Allotment(date: DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")),
        Allotment(date: "21/10/2026"),
        Allotment(mode: "Remote Assessment"),
        Allotment(co: "ASR1"),
        Allotment(zedId: "ZED'; DROP TABLE Msme;--"),
        Allotment(certification: "Bronze"),
        Allotment(lead: ""),
    };

    [Theory]
    [MemberData(nameof(InvalidAllotments))]
    public async Task Invalid_allotments_are_refused(object request)
    {
        var client = await SignIn("AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/site-assessment/allotments", request);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }
}
