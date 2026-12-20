using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.SiteAssessment;

namespace Zed.Consultancy.Api.Tests;

/// <summary>CO allotment of a handholding milestone and the consultants' milestone lists on the Consultancy host.</summary>
public sealed class ConsultancyAllotmentTests : IDisposable
{
    private const string Base = "/api/staff/site-assessment/consultancy";
    private const string Zed = "ZEDMSME000001";
    private static readonly string Tomorrow = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
    private static readonly string InAWeek = DateTime.Today.AddDays(7).ToString("yyyy-MM-dd");

    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private int _milestone = 1;
    private string? _siteAssessor;
    private string? _rejected;
    private string? _coCsv = "CC2,CC3";

    public ConsultancyAllotmentTests()
    {
        _app = _host.WithTestSignIn();
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args =>
        {
            var user = FakeSql.Arg(args, "UserId");
            if (FakeSql.Arg(args, "RoleId") == "3")
                return FakeSql.Sets(
                [
                    new { ZedId = Zed, Certification = "Silver", NcCount = 2, EnterpriseName = "Acme", ModeOfAssessment = "Onsite Assessment", BdsToDate = "October 30, 2026", AgencyEmail = "co@x.test" },
                    new { ZedId = "ZEDMSME000009", Certification = "Gold", NcCount = 2, EnterpriseName = "Other", ModeOfAssessment = "Onsite Assessment", BdsToDate = "", AgencyEmail = "co@x.test" },
                ]);
            object[] units = user == "CO1"
                ? [new { ZedId = Zed, Certification = "Silver", NcCount = _milestone, PUnitName = "Acme Unit", UnitAddress = "Plot 4", SiteAssessorId = _siteAssessor, CoAssessorId = _siteAssessor is null ? null : _coCsv,
                         TechExpert = _siteAssessor is null ? null : "TE1", ReasonForRejection = _rejected, OwnerName = "A Kumar", AgencyEmail = "co@x.test" }]
                : [];
            if (FakeSql.Arg(args, "ZedId") is { } z && z != Zed) units = [];
            object[] consultants = user == "CO1"
                ? [new { UserId = "CC1", UserName = "Lead One" }, new { UserId = "CC2", UserName = "Co Two" }, new { UserId = "CC3", UserName = "Co Three" }]
                : [new { UserId = "CC9", UserName = "Other" }];
            object[] experts = user == "CO1" ? [new { UserId = "TE1", UserName = "Expert One" }, new { UserId = "TE2", UserName = "Expert Two" }] : [];
            return FakeSql.Sets(units, consultants, experts);
        };
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets(
            [new
            {
                EmailId = "unit@acme.test", EnterpriseName = "Acme <b>Castings</b>", Address = "Plot 4", AgencyName = "<script>CO</script>", AgencyUserId = "CO1",
                SpocName = "Spoc", AgencyEmailId = "co@x.test", AgencyMobileNo = "9000000000", NcCount = _milestone,
                AssessorEmailId = "lead@x.test", AssessorUserId = "CC1", Password = "LeadSecret#1", MsmePassword = "MsmeSecret#3",
                BdsFromDate = "October 22, 2026", BdsToDate = "October 28, 2026", HapFromDate = "October 22, 2026", HapToDate = "October 28, 2026",
            }],
            [new { CoAssessorUserId = "CC2", CoAssessorEmailId = "co2@x.test", CoAssessorPassword = "CoSecret#2" },
             new { CoAssessorUserId = "CC3", CoAssessorEmailId = "co3@x.test", CoAssessorPassword = "CoSecret#3" }]);
        _host.Sql.Queries[ConsultancyAllotmentController.MilestoneMembershipSql[..40]] = _ =>
        [
            new { ZedId = Zed, Certification = "Silver", SiteAssessorId = "CC1", CoAssessorId = "CC10,CC2" },
            // Matched by the procedure's LIKE '%CC1%' only: CC1 is not on this unit.
            new { ZedId = "ZEDMSME000009", Certification = "Gold", SiteAssessorId = "CC19", CoAssessorId = "CC10,CC11" },
        ];
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private Task<HttpClient> Co(string user = "CO1") => StaffTestSignIn.BrowserAsync(_app, user, 2, "SiteVerification");
    private Task<HttpClient> Consultant(string user = "CC1") => StaffTestSignIn.BrowserAsync(_app, user, 3, "SiteVerification");

    private IEnumerable<object?> CallsTo(string proc) => _host.Sql.Calls.Where(c => c.Name == proc).Select(c => c.Args);

    private static object Allot(string lead = "CC1", string[]? co = null, string[]? experts = null, string? bdsFrom = null, string? bdsTo = null,
        string? hapFrom = null, string? hapTo = null, string zedId = Zed) =>
        new
        {
            zedId, certification = "Silver", leadConsultantId = lead, coConsultantIds = co ?? ["CC2", "CC3"], technicalExpertIds = experts ?? ["TE1"],
            bdsFromDate = bdsFrom ?? Tomorrow, bdsToDate = bdsTo ?? InAWeek, hapFromDate = hapFrom ?? Tomorrow, hapToDate = hapTo ?? InAWeek,
        };

    // ----- access -----

    [Fact]
    public async Task Requires_sign_in_and_the_CO_role()
    {
        var anonymous = await StaffTestSignIn.BrowserAsync(_app, null, 0);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Base + "/allotments")).StatusCode);
        var consultant = await Consultant();
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync(Base + "/allotments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync(Base + "/allotments", Allot())).StatusCode);
        var tuOnly = await StaffTestSignIn.BrowserAsync(_app, "CO1", 2, "FinancialVerification");
        Assert.Equal(HttpStatusCode.Forbidden, (await tuOnly.GetAsync(Base + "/allotments")).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    [Fact]
    public async Task Main_and_surveillance_site_allotment_is_not_served_here()
    {
        var client = await Co();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/site-assessment/allotments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/site-assessment/remote-assessments")).StatusCode);
    }

    // ----- list -----

    [Fact]
    public async Task Lists_the_COs_units_with_its_consultants_and_technical_experts()
    {
        _siteAssessor = "CC1";
        var client = await Co();
        var json = await client.GetFromJsonAsync<JsonElement>(Base + "/allotments");
        var unit = json.GetProperty("units")[0];
        Assert.Equal(Zed, unit.GetProperty("ZedId").GetString());
        Assert.Equal(1, unit.GetProperty("NcCount").GetInt32());
        Assert.Equal(["CC2", "CC3"], unit.GetProperty("CoConsultantIds").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Co Two, Co Three", unit.GetProperty("CoConsultantNames").GetString());
        Assert.Equal("Expert One", unit.GetProperty("TechnicalExpertNames").GetString());
        Assert.False(unit.TryGetProperty("OwnerName", out _));
        Assert.False(unit.TryGetProperty("AgencyEmail", out _));
        Assert.Equal(3, json.GetProperty("consultants").GetArrayLength());
        Assert.Equal(2, json.GetProperty("technicalExperts").GetArrayLength());

        var args = Assert.Single(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
        Assert.Equal("CO1", FakeSql.Arg(args, "UserId"));
        Assert.Equal("2", FakeSql.Arg(args, "RoleId"));
        Assert.Equal("SA", FakeSql.Arg(args, "AllotmentType"));
    }

    /// <summary>
    /// 2026-12-20 (migration 0260): a consultant covers no more than its Consultant Organisation, nor the organisation more than the
    /// Consultancy Master Admin above it (ZED_CONSULTANT's FN_V4_AGENCY_COVERS): the unit is flagged and its team cannot be named.
    /// </summary>
    [Fact]
    public async Task A_CO_its_master_admin_no_longer_covers_cannot_name_a_team_for_the_unit()
    {
        var client = await Co();
        Assert.False((await client.GetFromJsonAsync<JsonElement>(Base + "/allotments")).GetProperty("units")[0].GetProperty("OwnerBlocked").GetBoolean());

        object? asked = null;
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Users.OwnerChain.AgencyCoversSql] = args => { asked = args; return [new { Covers = false }]; };
        var json = await client.GetFromJsonAsync<JsonElement>(Base + "/allotments");
        Assert.True(json.GetProperty("units")[0].GetProperty("OwnerBlocked").GetBoolean());
        Assert.Equal("CO1", FakeSql.Arg(asked, "AgencyId"));
        Assert.Equal(Zed, FakeSql.Arg(asked, "ZedId"));

        var r = await client.PostAsJsonAsync(Base + "/allotments", Allot(co: ["CC2"], experts: []));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Master Admin above it", await r.Content.ReadAsStringAsync());
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    // ----- allot -----

    [Fact]
    public async Task Allots_milestone_1_with_the_team_and_both_date_ranges()
    {
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments", Allot(co: ["CC2", "cc3", "CC2"], experts: ["TE1", "TE2"]));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var args = Assert.Single(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"))!;
        var names = args.GetType().GetProperties().Select(p => p.Name).OrderBy(n => n).ToList();
        // Exactly the ZED_CONSULTANT parameters used (AssessmentDate is derived by the procedure from BdsFromDate).
        Assert.Equal(["BdsFromDate", "BdsToDate", "Certification", "CoAssessorId", "HapFromDate", "HapToDate", "ModeOfAssessment", "SiteAssessorId", "TechnicalExperts", "ZedId"], names);
        Assert.Equal(Zed, FakeSql.Arg(args, "ZedId"));
        Assert.Equal("CC1", FakeSql.Arg(args, "SiteAssessorId"));
        Assert.Equal("CC2,CC3", FakeSql.Arg(args, "CoAssessorId"));
        Assert.Equal("TE1,TE2", FakeSql.Arg(args, "TechnicalExperts"));
        Assert.Equal(Tomorrow, FakeSql.Arg(args, "BdsFromDate"));
        Assert.Equal(InAWeek, FakeSql.Arg(args, "HapToDate"));
        Assert.Equal("Onsite Assessment", FakeSql.Arg(args, "ModeOfAssessment"));

        // Unit, lead and one mail per co-consultant; never a password; values encoded.
        var mails = _host.Email.Sent.ToList();
        Assert.Equal(["co2@x.test", "co3@x.test", "lead@x.test", "unit@acme.test"], mails.Select(m => m.To).OrderBy(t => t));
        Assert.All(mails, m => Assert.Contains("Allocation of Handholding Support (Milestone 1)", m.Subject));
        Assert.All(mails, m => Assert.DoesNotContain("Secret#", m.HtmlBody));
        Assert.All(mails, m => Assert.DoesNotContain("<script>", m.HtmlBody));
        Assert.Contains("HAP From Date", mails.Single(m => m.To == "unit@acme.test").HtmlBody);
        Assert.Contains("as Co-consultant", mails.Single(m => m.To == "co3@x.test").HtmlBody);
        Assert.Contains("CC3", mails.Single(m => m.To == "co3@x.test").HtmlBody);
        Assert.Contains("as Lead Consultant", mails.Single(m => m.To == "lead@x.test").HtmlBody);
    }

    [Fact]
    public async Task Later_milestones_need_no_HAP_dates_and_do_not_pass_them()
    {
        _milestone = 2;
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments", new
        {
            zedId = Zed, certification = "Silver", leadConsultantId = "CC1", coConsultantIds = Array.Empty<string>(), technicalExpertIds = Array.Empty<string>(),
            bdsFromDate = Tomorrow, bdsToDate = Tomorrow,
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Assert.Single(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        Assert.Null(FakeSql.Arg(args, "HapFromDate"));
        Assert.Null(FakeSql.Arg(args, "HapToDate"));
        Assert.Null(FakeSql.Arg(args, "CoAssessorId"));
        Assert.Null(FakeSql.Arg(args, "TechnicalExperts"));
        Assert.Contains(_host.Email.Sent, m => m.Subject.Contains("(Milestone 2)"));
        Assert.DoesNotContain("HAP From Date", _host.Email.Sent.Single(m => m.To == "unit@acme.test").HtmlBody);
    }

    public static TheoryData<string, object> Invalid => new()
    {
        { "lead also co", Allot(co: ["CC1"]) },
        { "foreign lead", Allot(lead: "CC9") },
        { "foreign co", Allot(co: ["CC9"]) },
        { "foreign expert", Allot(experts: ["CC2"]) },
        { "bad id", Allot(co: ["CC2'--"]) },
        { "no HAP for milestone 1", Allot(hapFrom: "", hapTo: "") },
        { "BDS reversed", Allot(bdsFrom: InAWeek, bdsTo: Tomorrow) },
        { "HAP reversed", Allot(hapFrom: InAWeek, hapTo: Tomorrow) },
        { "past", Allot(bdsFrom: DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")) },
        { "too far", Allot(bdsTo: DateTime.Today.AddYears(2).ToString("yyyy-MM-dd")) },
        { "not ISO", Allot(bdsFrom: "10/22/2026") },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task Invalid_allotments_are_refused_before_the_procedure(string because, object body)
    {
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments", body);
        Assert.True(r.StatusCode == HttpStatusCode.BadRequest, because);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Technical_experts_must_fit_the_TechExpert_column()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Silver", NcCount = 1 }],
            [new { UserId = "CC1", UserName = "Lead" }],
            Enumerable.Range(1, 12).Select(i => (object)new { UserId = "TECHEXPERT" + i, UserName = "E" + i }));
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments", Allot(co: [], experts: Enumerable.Range(1, 12).Select(i => "TECHEXPERT" + i).ToArray()));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("technical experts", await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    [Fact]
    public async Task Units_of_other_COs_and_rejected_units_cannot_be_allotted()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await (await Co("CO2")).PostAsJsonAsync(Base + "/allotments", Allot())).StatusCode);
        _rejected = "Not our area";
        Assert.Equal(HttpStatusCode.BadRequest, (await (await Co()).PostAsJsonAsync(Base + "/allotments", Allot())).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA"));
    }

    // ----- reject -----

    /// <summary>2026-12-01: a reason of Admin → Rejection Reasons (Consultancy; "other": the Master Admin allots) and optional remarks.</summary>
    private static object RejectBody(string reasonId = "other", string? remarks = "Outside <b>our</b> state", string certification = "silver") =>
        new { zedId = Zed, certification, reasonId, remarks };

    [Fact]
    public async Task Rejects_an_unallotted_unit_with_its_reason_and_mails_the_ZED_team()
    {
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("reallotted").GetBoolean());
        Assert.Contains("ZED team", body.GetProperty("message").GetString());
        var args = Assert.Single(CallsTo("SP_ASSESSMENT_REJECT_UNIT_FOR_SA"));
        Assert.Equal("Silver", FakeSql.Arg(args, "Certification"));
        Assert.Equal("Other – Outside <b>our</b> state", FakeSql.Arg(args, "ReasonForRejection"));
        // The reason, the remarks and the organisation on the milestone's row (migration 0122); no automatic re-allotment.
        var record = Assert.Single(_host.Sql.Calls, c => c.Name == AgencyRejections.RecordSql);
        Assert.Equal("other", FakeSql.Arg(record.Args, "ReasonId"));
        Assert.Equal("Outside <b>our</b> state", FakeSql.Arg(record.Args, "Remarks"));
        Assert.Equal("CO1", FakeSql.Arg(record.Args, "Agency"));
        Assert.Equal("1", FakeSql.Arg(record.Args, "Milestone"));
        Assert.Empty(CallsTo("SP_ASSESSMENT_ALLOT_TO_AGENCY"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("zed@qcin.org", mail.To);
        Assert.Contains("Rejection by Consultant Organization", mail.Subject);
        Assert.Contains("Outside &lt;b&gt;our&lt;/b&gt; state", mail.HtmlBody);
    }

    [Fact]
    public async Task Allotted_or_already_rejected_units_cannot_be_rejected_and_a_listed_reason_is_needed()
    {
        var client = await Co();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody(remarks: new string('x', 1001)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody(reasonId: " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody(reasonId: "no-such-reason"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/allotments/reject",
            new { zedId = Zed, certification = "Silver", reasonForRejection = "Free text as before" })).StatusCode);
        _siteAssessor = "CC1";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody())).StatusCode);
        Assert.Empty(CallsTo("SP_ASSESSMENT_REJECT_UNIT_FOR_SA"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task The_CO_gets_the_reasons_of_the_Consultancy_portal()
    {
        // 2026-12-10: the Consultancy's own standard reasons (not the agencies'); location mismatch waits on the Master Admin.
        var reasons = await (await Co()).GetFromJsonAsync<JsonElement>("/api/staff/assessment/rejection-reasons");
        Assert.Equal(RejectionReasons.ConsultancyDefaults.Count, reasons.GetArrayLength());
        Assert.Equal("location-mismatch", reasons[0].GetProperty("id").GetString());
        Assert.False(reasons[0].GetProperty("autoReallot").GetBoolean());
        Assert.True(reasons[1].GetProperty("autoReallot").GetBoolean());
        Assert.Equal("other", reasons[reasons.GetArrayLength() - 1].GetProperty("id").GetString());
        Assert.True(reasons[reasons.GetArrayLength() - 1].GetProperty("remarksRequired").GetBoolean());
        Assert.False(reasons[0].GetProperty("remarksRequired").GetBoolean());
    }

    [Fact]
    public async Task Other_needs_the_remarks()
    {
        var client = await Co();
        var r = await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody(remarks: "  "));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Please enter the remarks for this reason.", await r.ProblemTitle());
        Assert.Empty(CallsTo("SP_ASSESSMENT_REJECT_UNIT_FOR_SA"));
        // Location mismatch: no remarks needed; the milestone waits on the Master Admin with the reason's wording.
        var ok = await client.PostAsJsonAsync(Base + "/allotments/reject", RejectBody(reasonId: "location-mismatch", remarks: null));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.False((await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reallotted").GetBoolean());
        Assert.Equal("Location mismatch", FakeSql.Arg(Assert.Single(CallsTo("SP_ASSESSMENT_REJECT_UNIT_FOR_SA")), "ReasonForRejection"));
    }

    // ----- milestone lists -----

    [Fact]
    public async Task Milestone_list_passes_the_milestone_and_keeps_only_exact_lead_or_co_consultant_units()
    {
        var client = await Consultant();
        var rows = await client.GetFromJsonAsync<JsonElement>(Base + "/milestones/2");
        var row = Assert.Single(rows.EnumerateArray());
        Assert.Equal(Zed, row.GetProperty("ZedId").GetString());
        Assert.Equal("Lead Consultant", row.GetProperty("ConsultantRole").GetString());
        Assert.False(row.TryGetProperty("AgencyEmail", out _));

        var args = Assert.Single(CallsTo("SP_ASSESSMENT_ALLOT_LIST"));
        Assert.Equal("RA", FakeSql.Arg(args, "AllotmentType"));
        Assert.Equal("3", FakeSql.Arg(args, "RoleId"));
        Assert.Equal("2", FakeSql.Arg(args, "Milestone"));
    }

    [Fact]
    public async Task Co_consultants_see_their_units()
    {
        var client = await Consultant("CC2");
        var rows = await client.GetFromJsonAsync<JsonElement>(Base + "/milestones/2");
        Assert.Equal("Co-consultant", Assert.Single(rows.EnumerateArray()).GetProperty("ConsultantRole").GetString());
    }

    [Fact]
    public async Task Milestone_lists_are_for_consultants_and_milestones_1_to_3()
    {
        var client = await Consultant();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/milestones/4")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Base + "/milestones/0")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Co()).GetAsync(Base + "/milestones/1")).StatusCode);
        var noSite = await StaffTestSignIn.BrowserAsync(_app, "CC1", 3, "FinancialVerification");
        Assert.Equal(HttpStatusCode.Forbidden, (await noSite.GetAsync(Base + "/milestones/1")).StatusCode);
    }
}

/// <summary>
/// 2026-12-01 (the user: "Put the same flow of allocation as in certification"): a reason marked "Auto re-allot" sends the milestone
/// a Consultant Organisation rejected at once to the next organisation by round robin, never one that rejected it.
/// </summary>
public sealed class ConsultancyRejectionReallotTests : IDisposable
{
    private const string Url = "/api/staff/site-assessment/consultancy/allotments/reject";
    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private object[] _organisations =
    [
        new { UserId = "CO1", UserName = "Org One", SiteVerification = true },
        new { UserId = "COX", UserName = "Rejected before", SiteVerification = true },
        new { UserId = "CO2", UserName = "Org Two", SiteVerification = true },
        new { UserId = "CO3", UserName = "Org Three", SiteVerification = true },
    ];
    private string? _last = "CO2";

    public ConsultancyRejectionReallotTests()
    {
        _app = _host.WithTestSignIn();
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args =>
            FakeSql.Arg(args, "UserId") == "CO1" && FakeSql.Arg(args, "RoleId") == "2"
                ? FakeSql.Sets([new { ZedId = "ZEDMSME000001", Certification = "Silver", NcCount = 2, PUnitName = "Acme Unit", CertificationStatus = 6 }], [], [])
                : FakeSql.Sets([], [], []);
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EnterpriseName = "Acme", AgencyEmailId = "co@x.test", AgencyName = "Org", NcCount = 2 }]);
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets(_organisations);
        _host.Sql.Queries[AgencyRejections.RejectedSql] = _ => [new { RejectedAgencies = "COX,CO1" }];
        var ids = new Dictionary<string, long> { ["CO1"] = 10, ["COX"] = 11, ["CO2"] = 12, ["CO3"] = 13 };
        _host.Sql.Queries[AgencyRejections.AgencyIdsSql] = args =>
            ((string[])args!.GetType().GetProperty("Ids")!.GetValue(args)!).Where(ids.ContainsKey).Select(i => (object)new { UserId = i, Id = ids[i] });
        _host.Sql.Queries[AgencyRejections.ConsultancyLastSql] = _ => _last is null ? [] : [new { AgencyId = _last }];
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private async Task<HttpResponseMessage> Reject(string reasonId = "capacity-full") =>
        await (await StaffTestSignIn.BrowserAsync(_app, "CO1", 2, "SiteVerification")).PostAsJsonAsync(Url,
            new { zedId = "ZEDMSME000001", certification = "Silver", reasonId, remarks = "Consultants on another project" });

    private IEnumerable<object?> Allotments() => _host.Sql.Calls.Where(c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY").Select(c => c.Args);

    [Fact]
    public async Task An_auto_reason_allots_the_next_organisation_by_round_robin_and_records_it()
    {
        var r = await Reject();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("reallotted").GetBoolean());
        Assert.Contains("another Consultant Organisation", body.GetProperty("message").GetString());
        // After CO2 (the last re-allotment) comes CO3; CO1 and COX rejected the milestone.
        var allot = Assert.Single(Allotments());
        Assert.Equal("CO3", FakeSql.Arg(allot, "CertificationBodyUserId"));
        Assert.Equal("2", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == AgencyRejections.RecordSql).Args, "Milestone"));
        var mark = Assert.Single(_host.Sql.Calls, c => c.Name == AgencyRejections.ConsultancyMarkSql).Args;
        Assert.Equal("CO3", FakeSql.Arg(mark, "Agency"));
        Assert.Equal("2", FakeSql.Arg(mark, "Milestone"));
        Assert.Contains("Milestone 2 re-allotted by round robin to Org Three (CO3)", FakeSql.Arg(mark, "Descrip"));
        Assert.Equal("CO3", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == AgencyRejections.ConsultancyHistorySql).Args, "Agency"));
        // Main's history is not used on the Consultancy host.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == AgencyRejections.MarkSql || c.Name == AgencyRejections.LastSql);
    }

    [Fact]
    public async Task The_rotation_wraps_round_and_with_no_other_organisation_it_waits_for_the_master_admin()
    {
        _last = "CO3";
        await Reject();
        Assert.Equal("CO2", FakeSql.Arg(Assert.Single(Allotments()), "CertificationBodyUserId"));

        _host.Sql.Calls.Clear();
        _organisations = [new { UserId = "CO1", UserName = "Org One", SiteVerification = true }, new { UserId = "COX", UserName = "Rejected before", SiteVerification = true }];
        var r = await Reject();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reallotted").GetBoolean());
        Assert.Empty(Allotments());
    }
}
