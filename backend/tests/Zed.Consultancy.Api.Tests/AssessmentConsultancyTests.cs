using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Msme.Handholding;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Consultancy.Api.Tests;

/// <summary>Allot to Consultant Organisation, Consultancy Completed and Consultancy Monitoring on the Consultancy host.</summary>
public sealed class AssessmentConsultancyTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private readonly AssessmentStaff _s = new();

    public AssessmentConsultancyTests()
    {
        _s.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? FakeSql.Sets([new { ZedId = Zed, Certification = "Silver", PUnitName = "Unit 1", CertificationStatus = 6, NcCount = 2, CertId = 9 }])
            : FakeSql.Sets([]);
        _s.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "CO1", UserName = "Consultant Org", DesktopVerification = false, SiteVerification = true, FinancialVerification = false },
            new { UserId = "CO2", UserName = "Other", DesktopVerification = true, SiteVerification = false, FinancialVerification = true },
        ]);
        _s.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EnterpriseName = "Acme", Address = "Plot 4", AgencyEmailId = "co@x.test", NcCount = 2, Password = "Secret#1", CoAssessorPassword = "Secret#2",
        }]);
    }

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Allot_list_shows_the_milestone()
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        var row = (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot")).GetProperty("rows")[0];
        Assert.Equal(2, row.GetProperty("NcCount").GetInt32());
        Assert.False(row.TryGetProperty("CertId", out _));
        // The procedure's parameters in ZED_CONSULTANT: no @Milestone needed for the master admin list.
        Assert.Null(_s.Sql.Calls.First(c => c.Name == "SP_ASSESSMENT_ALLOT_LIST").Args!.GetType().GetProperty("Milestone"));
    }

    [Fact]
    public async Task Allot_to_consultant_organisation_sends_the_handholding_mail()
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        var agencies = await client.GetFromJsonAsync<JsonElement>($"/api/staff/assessment/allot/agencies?zedId={Zed}&certification=Silver");
        Assert.Equal(["CO1"], agencies.EnumerateArray().Select(a => a.GetProperty("userId").GetString()));

        var res = await client.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = Zed, certification = "Silver", agencyUserId = "CO1" });
        res.EnsureSuccessStatusCode();
        var mail = Assert.Single(_s.Email.Sent);
        Assert.Equal("co@x.test", mail.To);
        Assert.StartsWith("Allocation of MSME for Handholding Support (Milestone 2) under", mail.Subject);
        Assert.Contains("Milestone 2", mail.HtmlBody);
        Assert.DoesNotContain("Secret#", mail.HtmlBody);
    }

    [Fact]
    public async Task Allot_list_says_how_a_milestone_was_allotted_and_the_master_admins_allotment_becomes_manual()
    {
        // 2026-11-21 (the product owner's milestone 1 rule): CoAllotType of the row's milestone (migration 0111).
        _s.Sql.Queries[AssessmentAllotmentController.CoAllotTypeSql] = _ =>
            [new { ZedId = Zed, Certification = "Silver", Milestone = "2", CoAllotType = "NoEligible" }, new { ZedId = Zed, Certification = "Silver", Milestone = "1", CoAllotType = "Chosen" }];
        var client = await _s.SignInAsync("MADMIN", 7);

        var row = (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot")).GetProperty("rows")[0];
        Assert.Equal("NoEligible", row.GetProperty("CoAllotType").GetString());   // milestone 2's row, not milestone 1's

        (await client.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = Zed, certification = "Silver", agencyUserId = "CO1" })).EnsureSuccessStatusCode();
        var manual = Assert.Single(_s.Sql.Calls, c => c.Name == AssessmentAllotmentController.ManualSql);
        Assert.Equal(Zed, FakeSql.Arg(manual.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(manual.Args, "Certification"));
    }

    [Theory]
    [InlineData("/api/staff/assessment/da-allotment")]
    [InlineData("/api/staff/assessment/da-verification")]
    [InlineData("/api/staff/assessment/non-conformances")]
    [InlineData("/api/staff/assessment/da/ZEDMSME000001/Silver")]
    [InlineData("/api/staff/assessment/rejected")]
    public async Task Desktop_assessment_screens_and_rejected_are_not_served(string url)
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Completed_list_reads_the_monitoring_list_with_milestone_columns()
    {
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { RowNumber = 1, ZedId = Zed, Certification = "Silver", NcCount = 3, DisplayRecTech = 1, TuStatus = 1, CertificationStatus = 100, PUnitName = "Acme", UdyogAadharNo = "UDYAM-1",
                  ReasonForRejection = "Disabled by admin" },
        ]);
        var client = await _s.SignInAsync("CO1", 2, "SiteVerification");
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?searchBy=Unit%20Name&search=acme");
        var row = json.GetProperty("rows")[0];
        Assert.Equal(3, row.GetProperty("NcCount").GetInt32());
        Assert.Equal(1, row.GetProperty("DisplayRecTech").GetInt32());
        Assert.Equal("Disabled by admin", row.GetProperty("ReasonForRejection").GetString());
        var args = _s.Sql.Calls.Single(c => c.Name == "SP_MONITORING_GET_LIST").Args!;
        Assert.Null(args.GetType().GetProperty("NcClosingDate"));
        Assert.Equal("6", FakeSql.Arg(args, "Status"));
    }

    /// <summary>2026-12-10 (the user: "milestone-wise filters"): Consultancy Completed keeps one milestone's rows; the count follows.</summary>
    [Fact]
    public async Task Completed_list_filters_by_milestone()
    {
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { RowNumber = 1, ZedId = Zed, Certification = "Silver", NcCount = 1, CertificationStatus = 100, PUnitName = "Acme" },
            new { RowNumber = 2, ZedId = "ZEDMSME000002", Certification = "Gold", NcCount = 2, CertificationStatus = 100, PUnitName = "Beta" },
            new { RowNumber = 3, ZedId = "ZEDMSME000003", Certification = "Silver", NcCount = 2, CertificationStatus = 100, PUnitName = "Gamma" },
        ]);
        var client = await _s.SignInAsync("MADMIN", 7);
        var two = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?milestone=2");
        Assert.Equal(2, two.GetProperty("totalCount").GetInt32());
        Assert.All(two.GetProperty("rows").EnumerateArray(), r => Assert.Equal(2, r.GetProperty("NcCount").GetInt32()));
        var one = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?milestone=1&pageSize=10");
        Assert.Equal(Zed, Assert.Single(one.GetProperty("rows").EnumerateArray()).GetProperty("ZedId").GetString());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts?milestone=1")).GetProperty("total").GetInt32());
        Assert.Equal(3, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed")).GetProperty("totalCount").GetInt32());
        foreach (var bad in new[] { "0", "4", "x" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?milestone=" + bad)).StatusCode);
    }

    /// <summary>
    /// 2026-12-21 (the user: a milestone the applicant rejected "is back to the consultant organization under the quality check ...
    /// It should not be visible in completed section."): the consultant's Completed (the procedure lists 15, 16 and 100 for a
    /// consultant) leaves out the milestone the unit rejected until the Consultant Organisation completes it again; a milestone
    /// in the quality check that was never rejected, one waiting for the unit's acceptance (16) and an accepted one (100) stay.
    /// </summary>
    [Fact]
    public async Task Consultant_completed_leaves_out_a_milestone_the_unit_rejected_until_it_is_completed_again()
    {
        int[]? asked = null;
        _s.Sql.Queries[HandholdingRejection.ReworkIdsSql] = args =>
        {
            asked = ((IEnumerable<int>)args!.GetType().GetProperty("Ids")!.GetValue(args)!).ToArray();
            return asked.Where(id => id == 11).Cast<object>();
        };
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { Id = 11, RowNumber = 1, ZedId = Zed, Certification = "Silver", NcCount = 1, CertificationStatus = 15, PUnitName = "Rejected by the unit" },
            new { Id = 12, RowNumber = 2, ZedId = "ZEDMSME000002", Certification = "Silver", NcCount = 1, CertificationStatus = 15, PUnitName = "In quality check" },
            new { Id = 13, RowNumber = 3, ZedId = "ZEDMSME000003", Certification = "Gold", NcCount = 2, CertificationStatus = 16, PUnitName = "Awaiting acceptance" },
            new { Id = 14, RowNumber = 4, ZedId = "ZEDMSME000004", Certification = "Gold", NcCount = 3, CertificationStatus = 100, PUnitName = "Accepted" },
        ]);
        var client = await _s.SignInAsync("HCL1", 3);
        var page = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed");
        Assert.Equal(["ZEDMSME000002", "ZEDMSME000003", "ZEDMSME000004"], page.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()));
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts")).GetProperty("total").GetInt32());
        // Only the rows below 16 are looked up.
        Assert.Equal([11, 12], asked!);

        // Completed again (16): back in the list.
        _s.Sql.Queries[HandholdingRejection.ReworkIdsSql] = _ => [];
        Assert.Equal(4, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Monitoring_list_has_no_nc_closing_date_and_no_nc_actions()
    {
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 8, NcCount = 1, TechExpert = "EXP1", TechExpertName = "Expert", BdsFromDate = "May 1, 2026" }],
            [new { NotStarted = 1, InProgress = 0, Qc = 0, Nc = 0, Rj = 0 }]);
        OwnAgencies.Are(_s.Sql, "MADMIN", ["CO1"], Zed + "|Silver");
        var client = await _s.SignInAsync("MADMIN", 7);
        var row = (await client.GetFromJsonAsync<JsonElement>("/api/staff/monitoring?certification=Silver&status=2")).GetProperty("units")[0];
        Assert.Equal("Expert", row.GetProperty("TechExpertName").GetString());
        Assert.Equal("May 1, 2026", row.GetProperty("BdsFromDate").GetString());
        Assert.Null(_s.Sql.Calls.Single(c => c.Name == "SP_MONITORING_GET_LIST").Args!.GetType().GetProperty("NcClosingDate"));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/monitoring?certification=Bronze")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/monitoring?certification=Silver&status=4")).StatusCode);
        foreach (var action in new[] { "extend-nc-closure", "step-back-nc", "send-back-to-agency" })
        {
            var res = await client.PostAsJsonAsync("/api/staff/monitoring/" + action, new { zedId = Zed, certification = "Silver", noOfDays = 3 });
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        }
        Assert.DoesNotContain(_s.Sql.Calls, c => c.Name is "SP_MOVING_ONE_STEP_BACK_OF_NC" or "SP_EXTEND_NC_CLOSURE_DATE");
    }
}
