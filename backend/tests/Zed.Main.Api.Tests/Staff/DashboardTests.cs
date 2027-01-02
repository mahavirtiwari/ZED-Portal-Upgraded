using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Signs staff users in through the real login endpoint (SP_GET_USER_DETAILS faked).</summary>
internal static class DashboardStaffLogin
{
    public static void Register(TestHost host)
    {
        host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") switch
        {
            "SUPER1" => User("SUPER1", 10),
            "MASTER1" => User("MASTER1", 7),
            "MINISTRY1" => User("MINISTRY1", 8),
            "MINSTATE1" => User("MINSTATE1", 8, stateCode: "9"),
            "AGENCY1" => User("AGENCY1", 2),
            "ASSESSOR1" => User("ASSESSOR1", 3),
            "CFB1" => User("CFB1", 11),
            "QC1" => User("QC1", 17),
            "ADMIN1" => User("ADMIN1", 1),
            "STATE1" => User("STATE1", 6),
            "STATE9" => User("STATE9", 6, stateCode: "9"),
            _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]),
        };
        host.Sql.Procs["SP_GET_SUB_ROLE"] = _ =>
            FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 1 }]);
    }

    private static ResultSets User(string id, int role, string? stateCode = null) =>
        FakeSql.Sets([new { UserId = id, UserName = id + " name", RoleId = role, Email = "x@y.test", StateCode = stateCode }], [new { ERRORMSG = "SUCCESS" }]);

    public static async Task<HttpClient> SignInAsync(this TestHost host, string userId)
    {
        var client = await host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    public static (string Name, object? Args) LastCall(this TestHost host, string proc) =>
        host.Sql.Calls.Last(c => string.Equals(c.Name, proc, StringComparison.OrdinalIgnoreCase));
}

public sealed class DashboardTests : IDisposable
{
    private readonly TestHost _host = new();

    public DashboardTests() => DashboardStaffLogin.Register(_host);

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("/api/staff/dashboard")]
    [InlineData("/api/staff/dashboard/counts")]
    [InlineData("/api/staff/dashboard/registered-msme")]
    [InlineData("/api/staff/dashboard/failed-transactions")]
    [InlineData("/api/staff/dashboard/payments-received")]
    [InlineData("/api/staff/dashboard/financial-support")]
    [InlineData("/api/staff/history/ZEDMSME000001")]
    public async Task Anonymous_requests_get_401(string url)
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
    }

    [Theory]
    [InlineData("STATE1", "/api/staff/dashboard")]
    [InlineData("STATE1", "/api/staff/dashboard/counts")]
    [InlineData("AGENCY1", "/api/staff/dashboard/registered-msme")]
    [InlineData("MASTER1", "/api/staff/dashboard/registered-msme")]
    [InlineData("CFB1", "/api/staff/dashboard/failed-transactions")]
    [InlineData("SUPER1", "/api/staff/dashboard/payments-received")]
    [InlineData("QC1", "/api/staff/dashboard/financial-support")]
    [InlineData("AGENCY1", "/api/staff/history/ZEDMSME000001")]
    [InlineData("MINISTRY1", "/api/staff/history/ZEDMSME000001")]
    public async Task Roles_outside_the_legacy_menu_get_403(string userId, string url)
    {
        var client = await _host.SignInAsync(userId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Summary_is_scoped_to_the_signed_in_agency_and_returns_only_the_card_columns()
    {
        _host.Sql.Procs["SP_DASHBOARD_GET_DETAILS"] = _ => FakeSql.Sets([new { BronzeTotal = 12, SaGoldCompleted = 3, AssessmentAgencies = 99, FaTotal = 4 }]);
        _host.Sql.Procs["SP_V4_DASHBOARD_ANALYTICS"] = _ => FakeSql.Sets([], [], [], [], [], [], [], [], [], [new { BronzeTotal = 11, SaGoldCompleted = 3 }], []);
        var client = await _host.SignInAsync("AGENCY1");

        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/dashboard");
        // The level cards are the Dashboard page's (2026-12-17); Financial Assistance stays the procedure's.
        Assert.Equal(11, json.GetProperty("BronzeTotal").GetInt32());
        Assert.Equal(3, json.GetProperty("SaGoldCompleted").GetInt32());
        Assert.Equal(4, json.GetProperty("FaTotal").GetInt32());
        Assert.False(json.TryGetProperty("AssessmentAgencies", out _));

        var call = _host.LastCall("SP_DASHBOARD_GET_DETAILS");
        Assert.Equal("AGENCY1", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("2", FakeSql.Arg(call.Args, "RoleId"));
    }

    /// <summary>
    /// 2026-12-17 (end-to-end test): the main summary's level cards are the dashboard's figures of the same login: ZED-X too, and
    /// Bronze's NC raised case is not also counted as pending (the legacy procedure counted it in both).
    /// </summary>
    [Fact]
    public async Task Summary_has_the_zedx_cards_of_the_agency()
    {
        _host.Sql.Procs["SP_DASHBOARD_GET_DETAILS"] = _ => FakeSql.Sets([new { BronzeTotal = 3, BronzePending = 1, BronzeNcRaised = 1, SaGoldCompleted = 2 }]);
        _host.Sql.Procs["SP_V4_DASHBOARD_ANALYTICS"] = _ => FakeSql.Sets(
            [new { Registered = 8, Certified = 7, Bronze = 2, Silver = 2, Gold = 2, Zedx = 1 }], [], [], [], [], [], [], [], [],
            [new { BronzeTotal = 3, BronzePending = 0, BronzeNcRaised = 1, BronzeCompleted = 2, SaGoldCompleted = 2,
                   ZedxTotal = 1, SaZedxPending = 0, ZedxNcRaised = 0, SaZedxCompleted = 1, ZedxRejected = 0 }], []);
        var client = await _host.SignInAsync("AGENCY1");

        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/dashboard");
        Assert.Equal((3, 0, 1, 2), (json.GetProperty("BronzeTotal").GetInt32(), json.GetProperty("BronzePending").GetInt32(),
            json.GetProperty("BronzeNcRaised").GetInt32(), json.GetProperty("BronzeCompleted").GetInt32()));
        Assert.Equal((1, 0, 1), (json.GetProperty("ZedxTotal").GetInt32(), json.GetProperty("SaZedxPending").GetInt32(), json.GetProperty("SaZedxCompleted").GetInt32()));
        var call = _host.LastCall("SP_V4_DASHBOARD_ANALYTICS");
        Assert.Equal(("AGENCY1", "2"), (FakeSql.Arg(call.Args, "UserId"), FakeSql.Arg(call.Args, "RoleId")));
    }

    [Fact]
    public async Task Counts_accept_only_the_page_filters()
    {
        _host.Sql.Procs["SP_DASHBOARD_COUNTS_BY_FILTERS"] = _ => FakeSql.Sets([new { Total = 40000, Bronze = 2000, Silver = 1000, Gold = 500 }]);
        var client = await _host.SignInAsync("SUPER1");

        var counts = await client.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/counts?state=assam&size=Micro&gender=female");
        Assert.Equal(40000, counts.GetProperty("total").GetInt32());
        var call = _host.LastCall("SP_DASHBOARD_COUNTS_BY_FILTERS");
        Assert.Equal("ASSAM", FakeSql.Arg(call.Args, "State"));
        Assert.Equal("female", FakeSql.Arg(call.Args, "Gender"));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/dashboard/counts?state=x' OR 1=1--")).StatusCode);
    }

    [Fact]
    public async Task State_bound_ministry_users_always_get_their_own_state()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([], [new { TotalCounts = 0, PageNo = 1, PageSize = 10 }]);
        var client = await _host.SignInAsync("MINSTATE1");

        (await client.GetAsync("/api/staff/dashboard/registered-msme?state=27")).EnsureSuccessStatusCode();
        Assert.Equal("9", FakeSql.Arg(_host.LastCall("SP_DASHBOARD_REGISTERED_MSME").Args, "State"));

        (await client.GetAsync("/api/staff/dashboard/counts?state=MAHARASHTRA")).EnsureSuccessStatusCode();
        Assert.Equal("UTTAR PRADESH", FakeSql.Arg(_host.LastCall("SP_DASHBOARD_COUNTS_BY_FILTERS").Args, "State"));
    }

    private static object RegisteredRow => new
    {
        RowNumber = 1, ZedId = "ZEDMSME000001", Certification = "Bronze", CertificationPhase = "Certification", PUnitName = "Acme",
        RegisteredDate = new DateTime(2024, 1, 2), AssessmentStatus = "DA Verification in progress", FirstSurveDueDate = (string?)null,
        UnitAddress = "Plot 4", PStateName = "UTTAR PRADESH", CertificationStatus = 3,
        CertificationBodyUserId = "AGENCY1", UserName = "Agency One", UdyogAadharNo = "UDYAM-UP-29-0003915",
        DesktopReasonForRejection = "internal note", EnterpriseName = "Acme Pvt Ltd",
    };

    [Fact]
    public async Task Registered_msme_sends_agency_and_udyam_only_to_super_admin()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([RegisteredRow], [new { TotalCounts = 31, PageNo = 2, PageSize = 10 }]);

        var super = await _host.SignInAsync("SUPER1");
        var list = await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?pageNo=2&searchBy=Udyam%20Number&search=UDYAM-UP");
        Assert.Equal(31, list.GetProperty("totalCounts").GetInt32());
        var row = list.GetProperty("rows")[0];
        Assert.Equal("UDYAM-UP-29-0003915", row.GetProperty("UdyogAadharNo").GetString());
        Assert.False(row.TryGetProperty("DesktopReasonForRejection", out _));
        var call = _host.LastCall("SP_DASHBOARD_REGISTERED_MSME");
        Assert.Equal("Udyam Number", FakeSql.Arg(call.Args, "Status"));
        Assert.Equal("UDYAM-UP", FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("10", FakeSql.Arg(call.Args, "RoleId"));

        var qc = await _host.SignInAsync("QC1");
        var qcRow = (await qc.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme")).GetProperty("rows")[0];
        Assert.Equal("ZEDMSME000001", qcRow.GetProperty("ZedId").GetString());
        Assert.False(qcRow.TryGetProperty("UdyogAadharNo", out _));
        Assert.False(qcRow.TryGetProperty("CertificationBodyUserId", out _));
        Assert.Equal("17", FakeSql.Arg(_host.LastCall("SP_DASHBOARD_REGISTERED_MSME").Args, "RoleId"));
    }

    [Fact]
    public async Task Registered_msme_filters_by_status_and_marks_duplicates()
    {
        // 2026-12-09 (the user: "Add status filter also", "Please also highlight the duplicate cases").
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([
            new { RowNumber = 7, ZedId = "ZEDMSME000001", Certification = "Bronze", CertificationStatus = 16, PUnitName = "A" },
            new { RowNumber = 8, ZedId = "ZEDMSME000002", Certification = "Bronze", CertificationStatus = 3, PUnitName = "B" },
            new { RowNumber = 9, ZedId = "ZEDMSME000003", Certification = "Silver", CertificationStatus = 16, PUnitName = "C" },
        ], [new { TotalCounts = 3, PageNo = 1, PageSize = 1000 }]);
        _host.Sql.Queries["SELECT LTRIM(RTRIM(ZedId)) AS ZedId, SameUdyamAddress FROM dbo.Msme"] = _ => [new { ZedId = "ZEDMSME000003", SameUdyamAddress = 1 }];
        try
        {
            var super = await _host.SignInAsync("SUPER1");
            var list = await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?status=certified");
            Assert.Equal(2, list.GetProperty("totalCounts").GetInt32());
            var rows = list.GetProperty("rows");
            Assert.Equal(["ZEDMSME000001", "ZEDMSME000003"], rows.EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()).ToArray());
            Assert.Equal(1, rows[0].GetProperty("RowNumber").GetInt32());
            Assert.Equal(1000, int.Parse(FakeSql.Arg(_host.LastCall("SP_DASHBOARD_REGISTERED_MSME").Args, "PageSize")!));
            Assert.Equal(0, rows[0].GetProperty("SameUdyamAddress").GetInt32());
            Assert.Equal(1, rows[1].GetProperty("SameUdyamAddress").GetInt32());

            var dup = await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?duplicates=udyam");
            Assert.Equal("ZEDMSME000003", Assert.Single(dup.GetProperty("rows").EnumerateArray()).GetProperty("ZedId").GetString());

            // Without the filters the page is the procedure's, with the marks.
            var plain = (await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme")).GetProperty("rows");
            Assert.Equal(3, plain.GetArrayLength());
            Assert.Equal(1, plain[2].GetProperty("SameUdyamAddress").GetInt32());

            Assert.Equal(HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/dashboard/registered-msme?status=bogus")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/dashboard/registered-msme?duplicates=x")).StatusCode);
        }
        finally
        {
            _host.Sql.Queries.TryRemove("SELECT LTRIM(RTRIM(ZedId)) AS ZedId, SameUdyamAddress FROM dbo.Msme", out _);
        }
    }

    [Fact]
    public async Task Financial_support_lists_handholding_milestones_from_the_report_procedure()
    {
        // 2026-11-26 (the user: "Why consultancy is not here?").
        _host.Sql.Procs[Zed.Portal.Features.Staff.Dashboard.FinancialSupportController.HandholdingProcedure] = _ => FakeSql.Sets([
            new { ZedId = "ZEDM000005", PUnitName = "Pump Engineers", Certification = "Silver", EnterpriseType = "Micro", Gender = "male", PStateName = "DELHI",
                  ZedIdStatus = "Milestone 1 - In Progress", UnitAddress = "C2, 44", HandholdingFee = 80000, ApplicantContributionAfterSubsidy = 8000, GoIContribution = 72000, StateGovtContribution = 0 },
            new { ZedId = "ZEDM000009", PUnitName = "Gold Unit", Certification = "Gold", EnterpriseType = "Small", Gender = "female", PStateName = "GOA",
                  ZedIdStatus = "Milestone 2 - Completed", UnitAddress = "Panaji", HandholdingFee = 60000, ApplicantContributionAfterSubsidy = 12000, GoIContribution = 40000, StateGovtContribution = 8000 },
        ]);
        var super = await _host.SignInAsync("SUPER1");
        var rows = await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/financial-support/handholding?certification=Silver");
        Assert.Equal(1, rows.GetArrayLength());
        var r = rows[0];
        Assert.Equal("ZEDM000005", r.GetProperty("ZedId").GetString());
        Assert.Equal(80000, r.GetProperty("CertificationFee").GetInt32());
        Assert.Equal(8000, r.GetProperty("Amount").GetInt32());
        Assert.Equal(72000, r.GetProperty("FinancialSupport").GetInt32());
        Assert.Equal("Milestone 1 - In Progress", r.GetProperty("ZedIdStatus").GetString());
        // The procedure answers RoleId 10 / 11 only.
        Assert.Equal("10", FakeSql.Arg(_host.LastCall(Zed.Portal.Features.Staff.Dashboard.FinancialSupportController.HandholdingProcedure).Args, "RoleId"));
        Assert.Equal(1, (await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/financial-support/handholding?state=30")).GetArrayLength());
    }

    [Fact]
    public async Task Registered_msme_marks_a_unit_without_a_desktop_step_waiting_at_its_agency()
    {
        // 2026-11-26 (the user): an Onsite only Bronze unit at status 6 read "Agency Final submit done for DA".
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([
            new { RowNumber = 1, ZedId = "ZEDM000016", Certification = "Bronze", CertificationStatus = 6, AssessmentStatus = "Agency Final submit done for DA" },
            new { RowNumber = 2, ZedId = "ZEDM000005", Certification = "Silver", CertificationStatus = 6, AssessmentStatus = "Agency Final submit done for DA" },
        ], [new { TotalCounts = 2 }]);
        _host.Sql.Queries[Zed.Portal.Features.Staff.Assessment.DesktopSkip.WaitingSql] = _ => [new { ZedId = "ZEDM000016", Certification = "Bronze", Flow = "Onsite" }];

        var super = await _host.SignInAsync("SUPER1");
        var rows = (await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme")).GetProperty("rows");
        Assert.Equal("Onsite", rows[0].GetProperty("DesktopSkipped").GetString());
        // A unit whose desktop step was done keeps the procedure's status.
        Assert.False(rows[1].TryGetProperty("DesktopSkipped", out _));
    }

    [Theory]
    [InlineData("?pageSize=5000")]
    [InlineData("?pageNo=0")]
    [InlineData("?searchBy=Password")]
    [InlineData("?certification=Platinum")]
    public async Task Registered_msme_refuses_values_the_page_never_sent(string query)
    {
        var client = await _host.SignInAsync("CFB1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/dashboard/registered-msme" + query)).StatusCode);
    }

    [Fact]
    public async Task Resend_mails_a_reset_link_instead_of_the_stored_password()
    {
        var resets = new Zed.TestSupport.FakeStaffResets().Attach(_host.Sql.Procs);
        resets.Users["ZEDMSME000001"] = new Zed.TestSupport.FakeStaffResets.User("ZEDMSME000001", 5, true, "owner@acme.test", "Acme");

        var qc = await _host.SignInAsync("QC1");
        Assert.Equal(HttpStatusCode.Forbidden, (await qc.PostAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/resend", null)).StatusCode);

        var super = await _host.SignInAsync("SUPER1");
        (await super.PostAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/resend", null)).EnsureSuccessStatusCode();
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("owner@acme.test", mail.To);
        var token = System.Text.RegularExpressions.Regex.Match(mail.HtmlBody, "/msme/reset-password#token=([A-Za-z0-9_-]{43})").Groups[1].Value;
        var row = Assert.Single(resets.Rows);
        Assert.Equal(Zed.Core.Security.PasswordResetTokens.Hash(token), row.TokenHash);
        Assert.Equal("SUPER1", row.RequestedBy);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_PWD_UPDATE_TOKEN" or "SP_RESEND_REGISTRATION_DETAILS");

        // An unknown or inactive unit gets no mail.
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsync("/api/staff/dashboard/registered-msme/ZEDMSME000009/resend", null)).StatusCode);
    }

    [Fact]
    public async Task Disable_is_for_super_admin_and_needs_a_reason()
    {
        var cfb = await _host.SignInAsync("CFB1");
        var denied = await cfb.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/disable", new { disableRemarks = "dup" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var super = await _host.SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await super.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/disable", new { disableRemarks = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await super.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZED%25/disable", new { disableRemarks = "dup" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_DISABLE_PLANT");

        (await super.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/disable", new { disableRemarks = "Duplicate unit" })).EnsureSuccessStatusCode();
        var call = _host.LastCall("SP_MSME_DISABLE_PLANT");
        Assert.Equal("SUPER1", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("10", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("Duplicate unit", FakeSql.Arg(call.Args, "DisableRemarks"));
    }

    [Fact]
    public async Task Disable_warns_about_running_cases_and_needs_the_confirmation()
    {
        // 2027-01-02 (rule 110): handholding at milestone 2, an accepted milestone 1, an archived handholding, a certified Bronze; the
        // surveillance of the unit is completed.
        var day = new DateTime(2026, 12, 18, 10, 0, 0);
        _host.Sql.Queries[DeactivatedUnits.AssessmentSql] = _ => [new { Level = "Bronze", Status = 6, NcCount = 0, Flow = "Desktop", Since = day }, new { Level = "Gold", Status = 99, NcCount = 0, Flow = "", Since = day }];
        _host.Sql.Queries[DeactivatedUnits.HandholdingSql] = _ =>
        [
            new { Level = "GoldR1", Status = 9, NcCount = 1, Flow = (string?)null, Since = day },
            new { Level = "Silver", Status = 100, NcCount = 1, Flow = (string?)null, Since = day }, new { Level = "Silver", Status = 9, NcCount = 2, Flow = (string?)null, Since = day },
        ];
        _host.Sql.Queries[DeactivatedUnits.SurveillanceSql] = _ => [new { Level = "Bronze", Status = 16, NcCount = 0, Flow = "DesktopOnsite", Since = day }];

        var super = await _host.SignInAsync("SUPER1");
        var running = await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme/ZEDMSME000001/running");
        Assert.Equal(0, running.GetProperty("notChecked").GetArrayLength());
        var only = Assert.Single(running.GetProperty("cases").EnumerateArray());
        Assert.Equal("Handholding", only.GetProperty("module").GetString());
        Assert.Equal("Silver", only.GetProperty("level").GetString());
        Assert.Equal(2, only.GetProperty("milestone").GetInt32());
        Assert.Equal("Consultants allotted", only.GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.BadRequest,
            (await super.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/disable", new { disableRemarks = "Closed" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_DISABLE_PLANT");
        (await super.PostAsJsonAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/disable", new { disableRemarks = "Closed", confirmRunning = true })).EnsureSuccessStatusCode();
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_MSME_DISABLE_PLANT");

        var cfb = await _host.SignInAsync("CFB1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.GetAsync("/api/staff/dashboard/registered-msme/ZEDMSME000001/running")).StatusCode);
    }

    [Theory]
    [InlineData(null, 1, false)]
    [InlineData(1, 1, true)]
    [InlineData(100, 1, true)] // the next milestone is not paid yet
    [InlineData(16, 3, false)]
    [InlineData(100, 3, false)]
    [InlineData(15, 3, true)]
    [InlineData(99, 2, false)]
    public void A_handholding_runs_until_its_last_milestone(int? status, int milestone, bool runs) =>
        Assert.Equal(runs, DeactivatedUnits.HandholdingRuns(status, milestone, 3));

    [Theory]
    [InlineData(null, "Desktop", false)]
    [InlineData(0, "DesktopOnsite", false)]
    [InlineData(1, "DesktopOnsite", true)]
    [InlineData(6, "Desktop", false)]
    [InlineData(6, "DesktopRemote", true)]
    [InlineData(17, "DesktopOnsite", true)] // partly rejected: the rejection is not final yet
    [InlineData(16, "DesktopOnsite", false)]
    [InlineData(99, "Desktop", false)]
    public void An_assessment_runs_from_the_payment_to_the_certificate(int? status, string flow, bool runs) =>
        Assert.Equal(runs, DeactivatedUnits.AssessmentRuns(status, flow));

    [Fact]
    public async Task A_paid_unit_is_blocked_with_its_new_zed_id_and_never_deactivated()
    {
        // 2027-01-02 (the user on rules 103 / 110).
        const string unit = "/api/staff/dashboard/registered-msme/ZEDMSME000001/";
        _host.Sql.Queries[UnitBlocks.KeptSql] = _ => ["ZEDMSME000001"];
        var cfb = await _host.SignInAsync("CFB1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.PostAsJsonAsync(unit + "block", new { reason = "CLOSED", remarks = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.PostAsJsonAsync(unit + "unblock", new { remarks = "x" })).StatusCode);

        var super = await _host.SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(unit + "disable", new { disableRemarks = "x", confirmRunning = true })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_DISABLE_PLANT");

        foreach (var bad in new object[] { new { reason = "", remarks = "x" }, new { reason = "CLOSED", remarks = " " }, new { reason = "SHIFTED", remarks = "x" },
            new { reason = "SHIFTED", remarks = "x", newZedId = "ZEDMSME000001" }, new { reason = "SHIFTED", remarks = "x", newZedId = "ZEDMSME000002" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(unit + "block", bad)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == UnitBlocks.BlockSql);

        object New(bool same, bool blocked) => new { ZedId = "ZEDMSME000002", UnitName = "Acme 2", Address = "Plot 9", State = "ASSAM", Blocked = blocked, SameEnterprise = same };
        foreach (var (same, blocked) in new[] { (false, false), (true, true) })
        {
            _host.Sql.Queries[UnitBlocks.NewUnitSql] = _ => [New(same, blocked)];
            Assert.Equal(HttpStatusCode.BadRequest, (await super.GetAsync(unit + "new-unit?newZedId=ZEDMSME000002")).StatusCode);
        }
        _host.Sql.Queries[UnitBlocks.NewUnitSql] = _ => [New(true, false)];
        Assert.Equal("Acme 2", (await super.GetFromJsonAsync<JsonElement>(unit + "new-unit?newZedId=ZEDMSME000002")).GetProperty("unitName").GetString());
        (await super.PostAsJsonAsync(unit + "block", new { reason = "SHIFTED", remarks = "Moved", newZedId = "ZEDMSME000002" })).EnsureSuccessStatusCode();
        var call = _host.LastCall(UnitBlocks.BlockSql);
        Assert.Equal(("ZEDMSME000001", "ZEDMSME000002", "SHIFTED", "SUPER1"),
            (FakeSql.Arg(call.Args, "ZedId"), FakeSql.Arg(call.Args, "NewZedId"), FakeSql.Arg(call.Args, "Reason"), FakeSql.Arg(call.Args, "UserId")));

        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(unit + "unblock", new { remarks = "" })).StatusCode);
        (await super.PostAsJsonAsync(unit + "unblock", new { remarks = "By mistake" })).EnsureSuccessStatusCode();
        Assert.Equal("By mistake", FakeSql.Arg(_host.LastCall(UnitBlocks.UnblockSql).Args, "Remarks"));
    }

    [Fact]
    public async Task Bring_back_is_for_super_admin_needs_a_reason_and_a_deactivated_unit()
    {
        const string list = "/api/staff/dashboard/registered-msme/deactivated";
        var cfb = await _host.SignInAsync("CFB1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.PostAsJsonAsync(list + "/ZEDMSME000009/bring-back", new { remarks = "x" })).StatusCode);

        var super = await _host.SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(list + "/ZEDMSME000009/bring-back", new { remarks = "By mistake" })).StatusCode);
        _host.Sql.Queries[DeactivatedUnits.ListSql] = _ => [new { ZedId = "ZEDMSME000009", UnitName = "Beta", State = "ASSAM", Levels = "Bronze, Silver", Reason = "Duplicate",
            DeactivatedBy = "SUPER1", DeactivatedOn = new DateTime(2026, 12, 18), Complete = true }];
        _host.Sql.Queries[DeactivatedUnits.OtherUnitsSql] = _ => [new { ZedId = "ZEDMSME000009", Other = "ZEDMSME000001" }];
        var page = await super.GetFromJsonAsync<JsonElement>(list + "?search=Beta");
        Assert.Equal(1, page.GetProperty("totalCounts").GetInt32());
        Assert.Equal("ZEDMSME000001", page.GetProperty("rows")[0].GetProperty("otherUnits").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(list + "/ZEDMSME000009/bring-back", new { remarks = " " })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_REVERT_DISABLED_PLANT");
        (await super.PostAsJsonAsync(list + "/ZEDMSME000009/bring-back", new { remarks = "By mistake" })).EnsureSuccessStatusCode();
        var call = _host.LastCall("SP_MSME_REVERT_DISABLED_PLANT");
        Assert.Equal("ZEDMSME000009", FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("By mistake", FakeSql.Arg(call.Args, "DisableRemarks"));
        Assert.Equal("SUPER1", FakeSql.Arg(call.Args, "UserId"));
    }

    private static object FailedRow(int allow = 1, int coupon = 0, string? tanNo = null, string? gstin = null, string? pan = "ABCDE1234F") => new
    {
        RowNumber = 1, ZedId = "ZEDMSME000001", Certification = "Silver", TransactionDate = "Mar  4 2026 10:00:00:000AM",
        PUnitName = "Acme", TransactionId = "TX123", EnterpriseTypee = "Micro", Gender = "male", SocialCategoryName = "General",
        IsCouponUsed = coupon, UseCoupon = coupon == 1 ? "Yes" : "No", AllowManualUpdate = allow, PStateId = 18, StateId = 18, PStateName = "ASSAM", PDistrictName = "KAMRUP",
        FinalAmountPaid = 21240, Tds = 2, SubsidyPercentage = 80, GstinNumber = (string?)null, TanNumber = (string?)null,
        Gstin = gstin, PanNo = pan, TanNo = tanNo, MobileNo = "9999999999", EmailId = "owner@acme.test",
    };

    [Fact]
    public async Task Failed_transactions_return_the_shown_columns_only()
    {
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => FakeSql.Sets([FailedRow()]);
        var super = await _host.SignInAsync("SUPER1");
        var row = (await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/failed-transactions?certification=Silver"))[0];
        Assert.Equal("TX123", row.GetProperty("TransactionId").GetString());
        Assert.Equal("ABCDE1234F", row.GetProperty("PanNo").GetString());
        Assert.False(row.TryGetProperty("MobileNo", out _));
        Assert.False(row.TryGetProperty("EmailId", out _));
    }

    private static object UpdateBody(string trackingId = "123456789012", string transactionId = "TX123") => new
    {
        zedId = "ZEDMSME000001", transactionId, certification = "Silver", pgType = "Unified Payments", trackingId,
        bankRefNumber = "BR1", bankCode = "", paymentReceivedDate = "2026-03-04", gstNumber = "18ABCDE1234F1Z5", paymentRemarks = "Bank confirmed",
    };

    /// <summary>
    /// 2026-12-16 (the old portal's rule; the user: a TAN is corrected only where one already existed; migration 0186): the TAN
    /// goes to the procedure only when the transaction has one and it changed; a wrong format or a transaction without a TAN is refused.
    /// </summary>
    [Fact]
    public async Task Update_payment_corrects_a_tan_only_where_one_was_given()
    {
        string? tanNo = "DELA12345B";
        var recorded = false;
        _host.Sql.Procs["SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO"] = _ => { recorded = true; return FakeSql.Sets(); };
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => recorded ? FakeSql.Sets(Array.Empty<object>()) : FakeSql.Sets([FailedRow(tanNo: tanNo)]);
        const string url = "/api/staff/dashboard/failed-transactions/update-payment";
        var super = await _host.SignInAsync("SUPER1");
        object Body(string tan) => new
        {
            zedId = "ZEDMSME000001", transactionId = "TX123", certification = "Silver", pgType = "Unified Payments", trackingId = "123456789012",
            bankRefNumber = "BR1", bankCode = "", paymentReceivedDate = "2026-03-04", gstNumber = "", noGst = true, paymentRemarks = "TAN corrected", tanNumber = tan,
        };

        var bad = await super.PostAsJsonAsync(url, Body("DEL1"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("Invalid TAN format", await bad.Content.ReadAsStringAsync());
        tanNo = null;
        var none = await super.PostAsJsonAsync(url, Body("DELA12345C"));
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("no TAN", await none.Content.ReadAsStringAsync());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");

        tanNo = "DELA12345B";
        (await super.PostAsJsonAsync(url, Body(" dela12345c "))).EnsureSuccessStatusCode();
        var call = _host.LastCall("SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");
        Assert.Equal("DELA12345C", FakeSql.Arg(call.Args, "TanNumber"));
        Assert.Equal("10", FakeSql.Arg(call.Args, "RoleId"));

        // The same TAN again: nothing to correct, so no @TanNumber.
        recorded = false;
        (await super.PostAsJsonAsync(url, Body("DELA12345B"))).EnsureSuccessStatusCode();
        Assert.Null(FakeSql.Arg(_host.LastCall("SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO").Args, "TanNumber"));
    }

    /// <summary>2027-01-02 (rule 93, the user): the GST number is asked and must match the PAN; the unit's own, when right, is kept.</summary>
    [Theory]
    [InlineData(null, "", false, "tick that the unit has no GST number")]
    [InlineData(null, "", true, null)]
    [InlineData(null, "18AAAAA0000A1Z5", false, "does not match the unit's PAN")]
    [InlineData(null, "22ABCDE1234F1Z5", false, "starts with 18")]
    [InlineData(null, "18abcde1234f1z5", false, null)]
    [InlineData("18ABCDE1234F1Z5", "", false, null)]
    [InlineData("18ZZZZZ1234F1Z5", "", true, "does not have the unit's PAN ABCDE1234F")]
    [InlineData("18ZZZZZ1234F1Z5", "18ABCDE1234F1Z5", false, null)]
    public async Task Update_payment_asks_a_gst_number_that_matches_the_pan(string? own, string entered, bool none, string? refusal)
    {
        const string proc = "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO";
        var recorded = false;
        _host.Sql.Procs[proc] = _ => { recorded = true; return FakeSql.Sets(); };
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => recorded ? FakeSql.Sets(Array.Empty<object>()) : FakeSql.Sets([FailedRow(gstin: own)]);
        var super = await _host.SignInAsync("SUPER1");
        var r = await super.PostAsJsonAsync("/api/staff/dashboard/failed-transactions/update-payment", new
        {
            zedId = "ZEDMSME000001", transactionId = "TX123", certification = "Silver", pgType = "Unified Payments", trackingId = "123456789012",
            bankRefNumber = "BR1", bankCode = "", paymentReceivedDate = "2026-03-04", gstNumber = entered, noGst = none, paymentRemarks = "Bank confirmed",
        });
        if (refusal is not null)
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains(refusal, await r.ProblemTitle());
            Assert.False(recorded);
            return;
        }
        r.EnsureSuccessStatusCode();
        var expected = entered.Length == 0 ? null : "18ABCDE1234F1Z5";
        Assert.Equal(expected, FakeSql.Arg(_host.LastCall(proc).Args, "GstNumber"));
        // The number is the payment's own, before the procedure copies it (UnitGstin 'Yes').
        Assert.Equal(expected is null ? 0 : 1, _host.Sql.Calls.Count(c => c.Name == PaymentsDashboardController.SaveGstSql));
    }

    /// <summary>2027-01-02 (rule 93): the GST number, TAN and TDS percentage of the transaction itself (the columns were always empty).</summary>
    [Fact]
    public async Task The_main_master_admin_sees_failed_transactions_with_their_tax_details()
    {
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => FakeSql.Sets([FailedRow(tanNo: "DELA12345B", gstin: "18ABCDE1234F1Z5")]);
        _host.Sql.Queries[PaymentsDashboardController.FailedTaxSql] = _ =>
            [new { ZedId = "ZEDMSME000001", TransactionId = "TX123", Gstin = "18ABCDE1234F1Z5", TdsDeductible = "Yes", Tds = "7.5", TanNumber = "DELA12345B" }];
        var master = await _host.SignInAsync("MASTER1");
        var row = (await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/failed-transactions"))[0];
        Assert.Equal(("10%", "18ABCDE1234F1Z5", "DELA12345B", "18"), (row.GetProperty("Tds").GetString(), row.GetProperty("GstinNumber").GetString(),
            row.GetProperty("TanNumber").GetString(), row.GetProperty("GstStateCode").GetString()));
        Assert.Equal(("2%", null, null), (PaymentsDashboardController.TdsPercent("Yes", "1.5"), PaymentsDashboardController.TdsPercent("No", "1.5"),
            PaymentsDashboardController.TdsPercent(null, null)));
    }

    [Fact]
    public async Task Update_payment_is_validated_against_the_failed_list()
    {
        var allow = 1;
        var coupon = 0;
        var records = false;   // whether the update procedure records the payment (it then leaves the failed list)
        var recorded = false;
        _host.Sql.Procs["SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO"] = _ => { recorded |= records; return FakeSql.Sets(); };
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => recorded ? FakeSql.Sets(Array.Empty<object>()) : FakeSql.Sets([FailedRow(allow, coupon)]);
        const string url = "/api/staff/dashboard/failed-transactions/update-payment";

        var cfb = await _host.SignInAsync("CFB1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cfb.PostAsJsonAsync(url, UpdateBody())).StatusCode);

        var super = await _host.SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(url, UpdateBody(trackingId: "12345"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(url, UpdateBody(transactionId: "OTHER"))).StatusCode);
        allow = 0;
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(url, UpdateBody())).StatusCode);
        allow = 1; coupon = 1;
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(url, UpdateBody())).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");

        coupon = 0;
        // 2026-12-13 (code review): a payment the procedure did not record is not reported as updated.
        Assert.Equal(HttpStatusCode.BadRequest, (await super.PostAsJsonAsync(url, UpdateBody())).StatusCode);
        records = true;
        (await super.PostAsJsonAsync(url, UpdateBody())).EnsureSuccessStatusCode();
        var call = _host.LastCall("SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");
        Assert.Equal("10", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("SUPER1", FakeSql.Arg(call.Args, "Userid"));
        Assert.Equal("TX123", FakeSql.Arg(call.Args, "TransactionId"));
        Assert.Equal("18ABCDE1234F1Z5", FakeSql.Arg(call.Args, "GstNumber"));
        // 4 March 00:00 IST, sent as UTC because the procedure adds 5h30.
        Assert.Equal(new DateTime(2026, 3, 3, 18, 30, 0).ToString(), FakeSql.Arg(call.Args, "PaymentReceivedDate"));
    }

    // 2026-12-10 (approved redesign of Payments Received): the payments read from MsmePaymentInfo (one row each, no 5,000 cap), one page
    // with the totals of every matching payment, the amount the unit paid (a NEFT payment counted 0 before).
    private const string ReceivedSql = "SELECT P.Id, LTRIM(RTRIM(P.ZedId))";

    private static readonly object[] ReceivedRows =
    [
        new
        {
            Id = 13, ZedId = "ZEDMSME000003", Certification = "Gold", PaidOn = (DateTime?)new DateTime(2026, 12, 9, 16, 12, 0), PaymentType = "PaymentGateway",
            UseCoupon = "No", TdsDeductible = "No", Total = 94400m, AssessmentFee = 80000m, Gst = 14400m, SubsidyPercentage = 60m, UnitShare = 37760m,
            GatewayAmount = 37760m, OrderId = "8812045531", BankRefNumber = "634218876602", PgType = "Unified Payments", UnitName = "Kaveri Polymers",
            StateName = "Karnataka", District = "Mysuru", Size = "Small", Gender = "Female", Category = "OBC", GstinNumber = "29AAKFK4471M1Z3",
            PledgeEmailId = "accounts@kaveri.test", MobileNo = "9822014537",
        },
        new
        {
            Id = 12, ZedId = "ZEDMSME000002", Certification = "Silver", PaidOn = (DateTime?)new DateTime(2026, 12, 8, 11, 5, 0), PaymentType = "NEFT",
            UseCoupon = "Yes", Coupon = 10000m, TotalAfterCoupon = 37200m, TdsDeductible = "Yes", TdsRate = "1.5", Tds15 = 120m, Total = 47200m,
            AssessmentFee = 40000m, Gst = 7200m, SubsidyPercentage = 80m, UnitFee = 6304m, UnitGst = 1136m, UnitShare = 7440m, AmountPaid = 7320m,
            UtrNumber = "SBIN26342887710", UnitName = "Rathi Castings", StateName = "Gujarat", Size = "Micro", Gender = "Male",
        },
        new
        {
            Id = 11, ZedId = "ZEDMSME000001", Certification = "Bronze", PaidOn = (DateTime?)new DateTime(2026, 12, 8, 9, 40, 0), PaymentType = "ZeroAmount",
            UseCoupon = "No", TdsDeductible = "No", Total = 11800m, SubsidyPercentage = 100m, UnitShare = 0m, AmountPaid = 0m, UnitName = "Annapurna Foods",
            StateName = "Uttar Pradesh", Size = "Micro", Gender = "Female",
        },
    ];

    private void ServeReceived() =>
        _host.Sql.Queries[ReceivedSql] = args => FakeSql.Arg(args, "Id") is { } id
            ? ReceivedRows.Where(r => r.GetType().GetProperty("Id")!.GetValue(r)!.ToString() == id)
            : ReceivedRows;

    [Fact]
    public async Task Payments_received_is_a_page_with_the_totals_of_every_matching_payment()
    {
        ServeReceived();
        var master = await _host.SignInAsync("MASTER1");
        var page = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?gender=female&pageSize=2");

        Assert.Equal(3, page.GetProperty("total").GetInt32());
        var rows = page.GetProperty("rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.Equal(37760m, rows[0].GetProperty("paid").GetDecimal());
        Assert.Equal("8812045531", rows[0].GetProperty("reference").GetString());
        Assert.Equal("PaymentGateway", rows[0].GetProperty("mode").GetString());
        // NEFT: the amount recorded with it; the reward and the TDS (1.5, shown 2% as on the receipt).
        Assert.Equal(7320m, rows[1].GetProperty("paid").GetDecimal());
        Assert.Equal("SBIN26342887710", rows[1].GetProperty("reference").GetString());
        Assert.True(rows[1].GetProperty("reward").GetBoolean());
        Assert.Equal(10000m, rows[1].GetProperty("rewardAmount").GetDecimal());
        Assert.Equal(120m, rows[1].GetProperty("tds").GetDecimal());
        Assert.Equal("2%", rows[1].GetProperty("tdsLabel").GetString());
        // The subsidy: the fee after the reward less the unit's share.
        Assert.Equal(29760m, rows[1].GetProperty("subsidy").GetDecimal());
        // The list carries no contacts: they are in the side panel.
        Assert.False(rows[0].TryGetProperty("email", out _));
        Assert.False(rows[0].TryGetProperty("mobileNo", out _));

        var s = page.GetProperty("summary");
        Assert.Equal(45080m, s.GetProperty("amount").GetDecimal());
        Assert.Equal(3, s.GetProperty("count").GetInt32());
        Assert.Equal(1, s.GetProperty("online").GetInt32());
        Assert.Equal(1, s.GetProperty("neft").GetInt32());
        Assert.Equal(1, s.GetProperty("zero").GetInt32());
        Assert.Equal(120m, s.GetProperty("tds").GetDecimal());
        Assert.Equal(1, s.GetProperty("tdsCount").GetInt32());
        Assert.Equal(1, s.GetProperty("rewardCount").GetInt32());
        Assert.Equal(56640m + 29760m + 11800m, s.GetProperty("subsidy").GetDecimal());
        Assert.Equal(["Bronze", "Silver", "Gold"], s.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("key").GetString()!).ToArray());

        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith(ReceivedSql, StringComparison.Ordinal));
        Assert.Equal("female", FakeSql.Arg(call.Args, "Gender"));
        Assert.Null(FakeSql.Arg(call.Args, "From"));

        var second = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?pageSize=2&page=2");
        Assert.Equal("ZEDMSME000001", Assert.Single(second.GetProperty("rows").EnumerateArray()).GetProperty("zedId").GetString());
    }

    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the "Paid between" filter, now in SQL (both days kept).
    [Fact]
    public async Task Payments_received_filters_the_period_in_sql_and_by_mode_reward_and_search()
    {
        ServeReceived();
        var master = await _host.SignInAsync("MASTER1");

        await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?paidFrom=2026-11-01&paidTo=2026-11-13&state=9");
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith(ReceivedSql, StringComparison.Ordinal));
        Assert.Equal(new DateTime(2026, 11, 1).ToString(), FakeSql.Arg(call.Args, "From"));
        Assert.Equal(new DateTime(2026, 11, 14).ToString(), FakeSql.Arg(call.Args, "To"));
        Assert.Equal("9", FakeSql.Arg(call.Args, "State"));

        async Task<string[]> Ids(string query) => (await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?" + query))
            .GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("zedId").GetString()!).ToArray();
        Assert.Equal(["ZEDMSME000002"], await Ids("mode=neft"));
        Assert.Equal(["ZEDMSME000001"], await Ids("mode=zero"));
        Assert.Equal(["ZEDMSME000003", "ZEDMSME000001"], await Ids("reward=no"));
        // The order number, the UTR, the GSTIN and the unit.
        Assert.Equal(["ZEDMSME000003"], await Ids("search=8812045"));
        Assert.Equal(["ZEDMSME000002"], await Ids("search=sbin2634"));
        Assert.Equal(["ZEDMSME000003"], await Ids("search=29AAKFK"));
        Assert.Equal(["ZEDMSME000001"], await Ids("search=annapurna"));
        // The unit's e-mail for the Master Admin (dbo.Msme's pledge or profile e-mail).
        _host.Sql.Queries[Zed.Portal.Features.Staff.Search.UnitEmailSearch.Sql] = _ => [new { ZedId = "ZEDMSME000002" }];
        Assert.Equal(["ZEDMSME000002"], await Ids("search=rathi.accounts@"));

        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?mode=cash")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?reward=maybe")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?pageSize=500")).StatusCode);
    }

    [Theory]
    [InlineData("paidFrom=13-11-2026")]
    [InlineData("paidTo=2026-13-01")]
    [InlineData("paidFrom=2026-11-10&paidTo=2026-11-01")]
    public async Task Payments_received_refuses_invalid_payment_dates(string query)
    {
        ServeReceived();
        var master = await _host.SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?" + query)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received/export?" + query)).StatusCode);
    }

    [Fact]
    public async Task A_payment_received_opens_with_its_breakdown_order_and_contacts_in_full()
    {
        ServeReceived();
        var master = await _host.SignInAsync("MASTER1");
        var d = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received/12");

        Assert.Equal("Rathi Castings", d.GetProperty("payment").GetProperty("unitName").GetString());
        var lines = d.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("key").GetString()!, l => l.GetProperty("amount").GetDecimal());
        Assert.Equal(47200m, lines["total"]);
        Assert.Equal(-10000m, lines["reward"]);
        Assert.Equal(37200m, lines["feeAfterReward"]);
        Assert.Equal(-29760m, lines["subsidy"]);
        Assert.Equal(7440m, lines["unitShare"]);
        Assert.Equal(-120m, lines["tds"]);
        Assert.Equal(7320m, lines["paid"]);
        Assert.False(lines.ContainsKey("stateShare"));
        Assert.Equal("SBIN26342887710", d.GetProperty("utrNumber").GetString());
        // No receipt file and no invoice in the test host.
        Assert.Equal(JsonValueKind.Null, d.GetProperty("receiptUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, d.GetProperty("invoiceUrl").ValueKind);

        var online = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received/13");
        Assert.Equal("accounts@kaveri.test", online.GetProperty("email").GetString());
        Assert.Equal("9822014537", online.GetProperty("mobileNo").GetString());
        Assert.Equal("634218876602", online.GetProperty("bankRefNumber").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/dashboard/payments-received/99")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/dashboard/payments-received/12/receipt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/dashboard/payments-received/12/invoice")).StatusCode);
        var super = await _host.SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await super.GetAsync("/api/staff/dashboard/payments-received/12")).StatusCode);
    }

    [Fact]
    public async Task Payments_received_export_has_every_matching_payment()
    {
        ServeReceived();
        var master = await _host.SignInAsync("MASTER1");
        var rows = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received/export?mode=zero");
        Assert.Equal("ZEDMSME000001", Assert.Single(rows.EnumerateArray()).GetProperty("zedId").GetString());
        var all = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received/export");
        Assert.Equal(3, all.GetArrayLength());
    }

    [Fact]
    public async Task Financial_support_sends_show_all_as_null()
    {
        _host.Sql.Procs["SP_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001", Certification = "Bronze", FinancialSupport = 8000, Gender = "male" }]);
        var cfb = await _host.SignInAsync("CFB1");
        var row = (await cfb.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/financial-support?certification="))[0];
        Assert.Equal(8000, row.GetProperty("FinancialSupport").GetInt32());
        var call = _host.LastCall("SP_LIST_OF_FINANCIAL_SUPPORT_ZEDIDS");
        Assert.Null(FakeSql.Arg(call.Args, "CertificationType"));
        Assert.Equal("11", FakeSql.Arg(call.Args, "RoleId"));
    }

    [Theory]
    [InlineData("MASTER1")]
    [InlineData("SUPER1")]
    [InlineData("CFB1")]
    [InlineData("QC1")]
    public async Task Customer_history_is_for_the_master_admin_and_dashboard_logins_and_takes_plain_zed_ids(string userId)
    {
        _host.Sql.Queries["SELECT Source_DB, ZedId"] = _ => [new
        {
            Source_DB = "CERTIFICATION", ZedId = "ZEDMSME000001", Description = "Registered",
            CreatedDate = new DateTime(2024, 1, 2), CertificationType = (string?)null, StatusType = (string?)null, MiletoneNo = "",
        }];
        var client = await _host.SignInAsync(userId);

        var rows = await client.GetFromJsonAsync<JsonElement>("/api/staff/history/ZEDMSME000001");
        Assert.Equal("Registered", rows[0].GetProperty("Description").GetString());
        Assert.Equal("CERTIFICATION", rows[0].GetProperty("Source_DB").GetString());
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT Source_DB, ZedId"));
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(call.Args, "ZedId"));
        // The three systems' history, without the procedure's MasterAdmin-only gate.
        Assert.Contains("ZEDCS_V2_LIVE.dbo.MsmeHistory", call.Name);
        Assert.Contains("ZED_CONSULTANT.dbo.MsmeHistory", call.Name);
        Assert.Contains("ZED_SURVEILLANCE.dbo.MsmeHistory", call.Name);

        var calls = _host.Sql.Calls.Count(c => c.Name.StartsWith("SELECT Source_DB"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/history/ZED%25")).StatusCode);
        Assert.Equal(calls, _host.Sql.Calls.Count(c => c.Name.StartsWith("SELECT Source_DB")));
    }
}
