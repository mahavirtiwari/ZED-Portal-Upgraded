using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Zed.Portal.Features.Staff.Reports;

namespace Zed.Main.Api.Tests.Staff;

public sealed class ReportsTests : IDisposable
{
    private readonly TestHost _host = new();

    public ReportsTests() => DashboardStaffLogin.Register(_host);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Anonymous_gets_401()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/reports/list-of-registered-msme/download")).StatusCode);
    }

    [Theory]
    [InlineData("QC1")]
    [InlineData("MASTER1")]
    [InlineData("ADMIN1")]
    [InlineData("ASSESSOR1")]
    public async Task Roles_without_the_reports_page_get_403(string userId)
    {
        var client = await _host.SignInAsync(userId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/reports/list-of-registered-msme/download")).StatusCode);
    }

    [Fact]
    public async Task A_report_whose_procedure_is_not_in_the_database_is_not_listed()
    {
        // 2026-11-22 (database check): three Citizen Feedback reports have no procedure in the databases.
        _host.Sql.Queries[Zed.Portal.Features.Staff.Reports.ReportsController.PresentSql] = args =>
            ((IEnumerable<string>)args!.GetType().GetProperty("Names")!.GetValue(args)!).Where(n => !n.Contains("_MINISTRY_UPTO_")).Select(n => (object)n);
        var super = await _host.SignInAsync("SUPER1");
        var names = (await super.GetFromJsonAsync<JsonElement>("/api/staff/reports")).EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();
        Assert.Equal(47, names.Count); // 49 before 2026-11-26 (one per name)
        Assert.DoesNotContain("Master Report Of Registered Units (Up to 2025-26)", names);
    }

    [Fact]
    public async Task Each_role_sees_its_own_report_list()
    {
        var agency = await _host.SignInAsync("AGENCY1");
        var list = await agency.GetFromJsonAsync<JsonElement>("/api/staff/reports");
        Assert.Equal(["List Of ZED Cases In-Progress", "List Of ZED Certified MSME", "List Of ZED Rejected MSME",
                "Assessor Workload and Performance", "Cases Past TAT or With NCs", "Expenditure Invoices"],
            list.EnumerateArray().Select(r => r.GetProperty("name").GetString()));
        Assert.False(list[0].TryGetProperty("procedure", out _));

        var state = await _host.SignInAsync("STATE1");
        Assert.Equal(2, (await state.GetFromJsonAsync<JsonElement>("/api/staff/reports")).GetArrayLength());
        var super = await _host.SignInAsync("SUPER1");
        // 43 before MSME KAWACH was removed (its five reports); 2026-11-08 the Dashboard Admin also has Citizen Feedback's 12.
        // 2026-11-26: one per name (the Citizen Feedback agency and assessor lists repeated the Super Admin's names).
        var superList = await super.GetFromJsonAsync<JsonElement>("/api/staff/reports");
        Assert.Equal(48, superList.GetArrayLength());
        var superNames = superList.EnumerateArray().Select(r => r.GetProperty("name").GetString()!).ToList();
        Assert.Equal(superNames.Count, superNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("List Of ZED Assessment Agencies", superNames);
        Assert.Equal("list-of-assessment-agencies", superList.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "List Of ZED Assessment Agencies").GetProperty("id").GetString());

        // A Citizen Feedback report runs as the old Citizen Feedback login (RoleId 11).
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED_PAID"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001" }]);
        (await super.GetAsync("/api/staff/reports/list-of-payment-received-paid/download")).EnsureSuccessStatusCode();
        Assert.Equal("11", FakeSql.Arg(_host.LastCall("SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED_PAID").Args, "RoleId"));
    }

    [Theory]
    [InlineData("list-of-assessment-agencies")] // SuperAdmin's report, not the agency's
    [InlineData("SP_MSME_DISABLE_PLANT")]
    [InlineData("does-not-exist")]
    public async Task Reports_outside_the_role_allow_list_are_not_run(string id)
    {
        var agency = await _host.SignInAsync("AGENCY1");
        var r = await agency.GetAsync($"/api/staff/reports/{Uri.EscapeDataString(id)}/download?spName=SP_MSME_DISABLE_PLANT");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_DYNAMIC_REPORT_") || c.Name == "SP_MSME_DISABLE_PLANT");
    }

    [Fact]
    public async Task Download_runs_the_allow_listed_procedure_with_the_cookie_user()
    {
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001", Amount = 21240 }]);
        var agency = await _host.SignInAsync("AGENCY1");

        var r = await agency.GetAsync("/api/staff/reports/list-of-registered-msme/download?roleId=10&userId=SUPER1");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(XlsxWriter.ContentType, r.Content.Headers.ContentType?.MediaType);
        Assert.Contains("List_Of_ZED_Cases_In-Progress.xlsx", r.Content.Headers.ContentDisposition?.ToString());

        var call = _host.LastCall("SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME");
        Assert.Equal("2", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("AGENCY1", FakeSql.Arg(call.Args, "Userid"));
        Assert.Null(FakeSql.Arg(call.Args, "UlbCode"));
    }

    [Fact]
    public async Task A_state_coordinator_gets_the_transactions_of_its_own_state_only()
    {
        // The procedure lists every state's financial-assistance transactions with their bank details.
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_NEW_TRANSACTIONS"] = _ => FakeSql.Sets(
            [new { ZedId = "ZEDMSME000009", AccountNo = "111" }, new { ZedId = "ZEDMSME000027", AccountNo = "222" }]);
        _host.Sql.Queries[ReportsController.AreaUnitsSql] = _ =>
            [new { ZedId = "ZEDMSME000009", StateId = (int?)9, PStateId = (int?)null, PLgDistrictCode = "162", PDistrictName = "LUCKNOW", Activity = (string?)null, TwoDigitActivity = (string?)null },
             new { ZedId = "ZEDMSME000027", StateId = (int?)27, PStateId = (int?)null, PLgDistrictCode = "500", PDistrictName = "PUNE", Activity = (string?)null, TwoDigitActivity = (string?)null }];
        var id = ReportCatalog.IdOf("SP_DYNAMIC_REPORT_LIST_OF_NEW_TRANSACTIONS");

        var own = await (await _host.SignInAsync("STATE9")).GetByteArrayAsync($"/api/staff/reports/{id}/download");
        var sheet = SheetText(own);
        Assert.Contains("111", sheet);
        Assert.DoesNotContain("222", sheet);
        Assert.DoesNotContain("ZEDMSME000027", sheet);

        // No state on the account: nothing.
        var none = SheetText(await (await _host.SignInAsync("STATE1")).GetByteArrayAsync($"/api/staff/reports/{id}/download"));
        Assert.DoesNotContain("111", none);
        Assert.DoesNotContain("222", none);
    }

    [Fact]
    public async Task The_page_filters_keep_the_matching_rows_and_say_where_they_applied()
    {
        // 2026-11-26 (the user: filters on Reports): state, level, size, gender, status and a date range, on the columns the report has.
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME"] = _ => FakeSql.Sets([
            new { ZedId = "ZEDM000001", PStateName = "DELHI", Certification = "Bronze", EnterpriseType = "Micro", Gender = "Male", UnitStatus = "Certified", RegistrationDate = new DateTime(2026, 11, 10) },
            new { ZedId = "ZEDM000002", PStateName = "DELHI", Certification = "Bronze", EnterpriseType = "Micro", Gender = "Female", UnitStatus = "Certified", RegistrationDate = new DateTime(2026, 11, 12) },
            new { ZedId = "ZEDM000003", PStateName = "GOA", Certification = "Silver", EnterpriseType = "Small", Gender = "Male", UnitStatus = "In progress", RegistrationDate = new DateTime(2026, 10, 1) },
            new { ZedId = "ZEDM000004", PStateName = "DELHI", Certification = "Bronze", EnterpriseType = "Micro", Gender = "Male", UnitStatus = "Certified", RegistrationDate = new DateTime(2026, 9, 1) },
        ]);
        var super = await _host.SignInAsync("SUPER1");
        var bytes = await super.GetByteArrayAsync("/api/staff/reports/list-of-registered-msme/download?state=7&certification=Bronze&size=Micro&gender=male&status=certified&from=2026-11-01&to=2026-11-30&dateOf=registration");
        var sheet = SheetText(bytes);
        Assert.Contains("ZEDM000001", sheet);
        Assert.DoesNotContain("ZEDM000002", sheet); // female
        Assert.DoesNotContain("ZEDM000003", sheet); // Goa, Silver, Small, in progress
        Assert.DoesNotContain("ZEDM000004", sheet); // registered in September

        using var zip = new ZipArchive(new MemoryStream(bytes));
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(["Table", "Filters"], XDocument.Load(zip.GetEntry("xl/workbook.xml")!.Open()).Descendants(m + "sheet").Select(x => (string)x.Attribute("name")!));
        var filters = XDocument.Load(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ToString();
        Assert.Contains("Applied on column RegistrationDate", filters);
        Assert.Contains("Applied on column UnitStatus", filters);
        Assert.Contains("1 of 4", filters);

        // A filter the report has no column for is said so, and keeps the rows.
        var noGender = await super.GetByteArrayAsync("/api/staff/reports/list-of-registered-msme/download?dateOf=payment&from=2026-01-01");
        using var zip2 = new ZipArchive(new MemoryStream(noGender));
        Assert.Contains("Not applied", XDocument.Load(zip2.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ToString());
        Assert.Contains("ZEDM000004", SheetText(noGender));
        // Without filters: no Filters sheet.
        using var zip3 = new ZipArchive(new MemoryStream(await super.GetByteArrayAsync("/api/staff/reports/list-of-registered-msme/download")));
        Assert.Null(zip3.GetEntry("xl/worksheets/sheet2.xml"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/reports/list-of-registered-msme/download?from=2026-12-01&to=2026-11-01")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/reports/list-of-registered-msme/download?status=%3Cscript%3E")).StatusCode);
    }

    [Theory]
    [InlineData(46336.0, 2026, 11, 10)]
    [InlineData("10-11-2026", 2026, 11, 10)]
    [InlineData("November 10, 2026", 2026, 11, 10)]
    [InlineData("2026-11-10T09:30:00", 2026, 11, 10)]
    [InlineData("Nov 10 2026  5:35:29:627PM", 2026, 11, 10)]
    [InlineData("10 Nov 2026", 2026, 11, 10)]
    public void Report_dates_are_read_from_day_numbers_and_text(object value, int y, int mo, int d) =>
        Assert.Equal(new DateOnly(y, mo, d), ReportFilters.DateOf(value));

    private static string SheetText(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx));
        return XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ToString();
    }

    [Fact]
    public async Task Export_neutralises_formulas_drops_secrets_and_keeps_numbers()
    {
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_ASSESSMENT_AGENCIES"] = _ => FakeSql.Sets(
            [new { UserId = "AG1", UserName = "=HYPERLINK(\"http://evil.test\",\"x\")", MobileNo = "+919999999999", Remarks = "@SUM(A1)", Password = "Secret#1", Amount = 1500.5m, Note = "-2+3" }],
            [new { Total = 1 }]);
        var super = await _host.SignInAsync("SUPER1");

        var bytes = await super.GetByteArrayAsync("/api/staff/reports/list-of-assessment-agencies/download");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
        var workbook = XDocument.Load(zip.GetEntry("xl/workbook.xml")!.Open());
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(["Table", "Table1"], workbook.Descendants(m + "sheet").Select(s => (string)s.Attribute("name")!));

        var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var rows = sheet.Descendants(m + "row").ToList();
        var header = rows[0].Descendants(m + "t").Select(t => t.Value).ToList();
        Assert.Equal(["UserId", "UserName", "MobileNo", "Remarks", "Amount", "Note"], header);
        Assert.DoesNotContain("Secret#1", sheet.ToString());
        Assert.Empty(sheet.Descendants(m + "f"));

        var cells = rows[1].Elements(m + "c").ToList();
        Assert.Equal("'=HYPERLINK(\"http://evil.test\",\"x\")", cells[1].Descendants(m + "t").Single().Value);
        Assert.Equal("'+919999999999", cells[2].Descendants(m + "t").Single().Value);
        Assert.Equal("'@SUM(A1)", cells[3].Descendants(m + "t").Single().Value);
        Assert.Equal("1500.5", cells[4].Element(m + "v")!.Value);
        Assert.Null(cells[4].Attribute("t"));
        Assert.Equal("'-2+3", cells[5].Descendants(m + "t").Single().Value);
        Assert.Equal("E2", (string)cells[4].Attribute("r")!);
    }

    [Fact]
    public void Catalog_has_only_report_procedures_and_unique_ids_per_role()
    {
        foreach (var proc in ReportCatalog.AllProcedures)
            Assert.Matches(new Regex("^SP_DYNAMIC_REPORT_[A-Z0-9_\\-]+$"), proc);
        foreach (var role in ReportCatalog.Roles)
        {
            var ids = ReportCatalog.For((int)role).Select(r => r.Id).ToList();
            Assert.NotEmpty(ids);
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
        Assert.Empty(ReportCatalog.For((int)Zed.Core.Security.UserRole.MasterAdmin));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Column_names_follow_excel(int index, string name) => Assert.Equal(name, XlsxWriter.ColumnName(index));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("ZEDMSME000001", "ZEDMSME000001")]
    [InlineData("", "")]
    public void Formula_prefixes_are_neutralised(string input, string expected) => Assert.Equal(expected, XlsxWriter.Neutralise(input));
}
