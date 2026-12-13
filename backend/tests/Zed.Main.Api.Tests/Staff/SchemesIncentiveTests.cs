using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security;
using System.Text;
using System.Text.Json;
using Zed.Portal.Features.Staff.Schemes;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Builds small .xlsx files: strings as inline strings, numbers as numbers (dates as Excel serials).</summary>
internal static class TestXlsx
{
    public static byte[] Build(IEnumerable<object?[]> rows, bool sharedStrings = false)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            Add("xl/workbook.xml", "<?xml version=\"1.0\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");

            var strings = new List<string>();
            var sheet = new StringBuilder("<?xml version=\"1.0\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            var r = 0;
            foreach (var row in rows)
            {
                r++;
                sheet.Append($"<row r=\"{r}\">");
                for (var c = 0; c < row.Length; c++)
                {
                    var cell = $"{(char)('A' + c)}{r}";
                    switch (row[c])
                    {
                        case null: break;
                        case string s when sharedStrings:
                            strings.Add(s);
                            sheet.Append($"<c r=\"{cell}\" t=\"s\"><v>{strings.Count - 1}</v></c>");
                            break;
                        case string s:
                            sheet.Append($"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(s)}</t></is></c>");
                            break;
                        case DateOnly d:
                            sheet.Append($"<c r=\"{cell}\" s=\"1\"><v>{d.ToDateTime(TimeOnly.MinValue).ToOADate()}</v></c>");
                            break;
                        default:
                            sheet.Append($"<c r=\"{cell}\"><v>{Convert.ToString(row[c], System.Globalization.CultureInfo.InvariantCulture)}</v></c>");
                            break;
                    }
                }
                sheet.Append("</row>");
            }
            sheet.Append("</sheetData></worksheet>");
            Add("xl/worksheets/sheet1.xml", sheet.ToString());
            if (sharedStrings)
                Add("xl/sharedStrings.xml", "<?xml version=\"1.0\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                    string.Concat(strings.Select(s => $"<si><t>{SecurityElement.Escape(s)}</t></si>")) + "</sst>");
        }
        return ms.ToArray();
    }
}

public sealed class SchemesIncentiveTests : IDisposable
{
    private readonly TestHost _host = new();

    private static readonly object?[] Header =
        ["UdyamNo", "Certificateno", "Pin", "ApplicationId", "UnitName", "District", "FCI", "ServiceName", "ApprovalId",
         "IncentiveName", "DisbursedAmount", "DisbursedDate", "DateOfProduction", "AppliedDate", "ApprovedDate"];

    private static object?[] Row(string udyam = "UDYAM-UP-29-0003915", object? amount = null, object? date = null, string service = "Capital subsidy", string app = "A1") =>
        [udyam, "ZEDCERT1", "208001", app, "Acme Unit", "Kanpur", "1200000", service, "AP1", "Interest subvention", amount ?? 25000.5,
         date ?? new DateOnly(2026, 1, 5), null, "05-01-2026", null];

    public SchemesIncentiveTests()
    {
        SchemesTestUsers.Register(_host);
        _host.Sql.Procs["SP_GET_API_INCENTIVES"] = _ => Zed.Main.Api.Tests.FakeSql.Sets(
            [new { PUnitName = "Acme", PStateName = "UP", UdyamNo = "UDYAM-UP-29-0003915", Token = "secret-api-token", DisbursedAmount = 1000m, DataFrom = "API" }]);
        _host.Sql.Procs["SP_MASTER_GET_INCENTIVES"] = args => FakeSql.Arg(args, "IncentiveType") == "Common"
            ? FakeSql.Sets([new { Id = 41L, IncentiveType = "Common", Incentive = "Scheme A", WebLink = "https://msme.gov.in", OrderNo = 1 }])
            : FakeSql.Sets([]);
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> SignIn(string user) => SchemesTestUsers.SignInAsync(_host, user);

    private IEnumerable<object?> Inserts => _host.Sql.Calls.Where(c => c.Name == "SP_API_SUBMIT_INCENTIVE_DETAILS_FROM_EXCEL").Select(c => c.Args);

    private static MultipartFormDataContent File(byte[] content, string name = "incentives.xlsx")
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return new MultipartFormDataContent { { part, "file", name } };
    }

    // ----- submissions (SuperAdmin) -----

    [Fact]
    public async Task Submissions_are_for_the_super_admin_only_and_filters_are_validated()
    {
        var anon = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/staff/schemes/incentives/submissions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("MADMIN")).GetAsync("/api/staff/schemes/incentives/submissions")).StatusCode);

        var super = await SignIn("SUPER1");
        var json = await super.GetFromJsonAsync<JsonElement>("/api/staff/schemes/incentives/submissions?state=9&certification=silver&gender=FEMALE&msmeSize=micro");
        Assert.Equal("Acme", json[0].GetProperty("PUnitName").GetString());
        Assert.False(json[0].TryGetProperty("Token", out _));
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_GET_API_INCENTIVES");
        Assert.Equal("9", FakeSql.Arg(call.Args, "State"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "CertificationType"));
        Assert.Equal("female", FakeSql.Arg(call.Args, "Gender"));
        Assert.Equal("Micro", FakeSql.Arg(call.Args, "MsmeSize"));

        Assert.Equal(HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/schemes/incentives/submissions?gender=x' OR 1=1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await super.GetAsync("/api/staff/schemes/incentives/submissions?sector=123")).StatusCode);
    }

    // ----- upload (MasterAdmin): check, then apply the valid rows (2026-11-17, approved) -----

    private const string CheckUrl = "/api/staff/schemes/incentives/upload/check";
    private const string ApplyUrl = "/api/staff/schemes/incentives/upload/apply";

    [Theory]
    [InlineData(CheckUrl)]
    [InlineData(ApplyUrl)]
    public async Task Upload_is_for_the_master_admin_only(string url)
    {
        var xlsx = TestXlsx.Build([Header, Row()]);
        var anon = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync(url, File(xlsx))).StatusCode);
        foreach (var user in new[] { "SUPER1", "ADMIN1", "AGENCY1", "SC_UP" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn(user)).PostAsync(url, File(xlsx))).StatusCode);
        Assert.Empty(Inserts);
    }

    [Fact]
    public async Task The_old_all_or_nothing_upload_is_gone()
    {
        var admin = await SignIn("MADMIN");
        var r = await admin.PostAsync("/api/staff/schemes/incentives/upload", File(TestXlsx.Build([Header, Row()])));
        Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, r.StatusCode.ToString());
        Assert.Empty(Inserts);
    }

    [Fact]
    public async Task Check_counts_the_valid_rows_and_lists_the_errors_by_row_without_saving()
    {
        var admin = await SignIn("MADMIN");
        var xlsx = TestXlsx.Build([Header, Row(udyam: "UDYAM-12"), Row(amount: "-5", app: "A9"), Row(date: "31-02-2026", app: "A8"), Row(), Row(), Row(app: "A7")]);
        var r = await admin.PostAsync(CheckUrl, File(xlsx));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("incentives.xlsx", json.GetProperty("fileName").GetString());
        Assert.Equal(6, json.GetProperty("total").GetInt32());
        Assert.Equal(2, json.GetProperty("valid").GetInt32());   // rows 5 and 7
        Assert.Equal(4, json.GetProperty("invalid").GetInt32()); // rows 2, 3, 4 and 6 (a second copy of row 5)
        Assert.Equal(0, json.GetProperty("alreadyUploaded").GetInt32());

        var errors = json.GetProperty("errors").EnumerateArray()
            .Select(e => (e.GetProperty("row").GetInt32(), e.GetProperty("column").GetString(), e.GetProperty("value").GetString())).ToList();
        Assert.Contains((2, "UdyamNo", "UDYAM-12"), errors);
        Assert.Contains((3, "DisbursedAmount", "-5"), errors);
        Assert.Contains((4, "DisbursedDate", "31-02-2026"), errors);
        Assert.Contains(errors, e => e.Item1 == 6 && e.Item2 == "");
        Assert.Equal(4, json.GetProperty("errorCount").GetInt32());

        // The rejected rows, as written, for the download.
        var rejected = json.GetProperty("rejected").EnumerateArray().ToList();
        Assert.Equal(new[] { 2, 3, 4, 6 }, rejected.Select(x => x.GetProperty("row").GetInt32()));
        Assert.Equal("UDYAM-12", rejected[0].GetProperty("cells")[0].GetString());
        Assert.Contains("UdyamNo:", rejected[0].GetProperty("problems").GetString());
        Assert.Equal(15, json.GetProperty("columns").GetArrayLength());

        Assert.Empty(Inserts);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Excels")));
    }

    [Fact]
    public async Task Check_counts_rows_already_uploaded_apart_from_the_rows_ready_to_save()
    {
        _host.Sql.Queries["SELECT j.RowNo"] = _ => [new { RowNo = 2, FirstUploaded = (DateTime?)new DateTime(2026, 1, 6, 10, 0, 0) }];
        var admin = await SignIn("MADMIN");
        var json = await (await admin.PostAsync(CheckUrl, File(TestXlsx.Build([Header, Row(), Row(udyam: "UDYAM-MH-23-0006117", app: "A2"), Row(udyam: "bad")]))))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, json.GetProperty("total").GetInt32());
        Assert.Equal(1, json.GetProperty("valid").GetInt32());
        Assert.Equal(1, json.GetProperty("alreadyUploaded").GetInt32());
        Assert.Equal(1, json.GetProperty("invalid").GetInt32());
        var skipped = Assert.Single(json.GetProperty("skipped").EnumerateArray());
        Assert.Equal(2, skipped.GetProperty("row").GetInt32());
        // Only the valid rows are looked up.
        var lookup = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("FROM OPENJSON(@Rows)"));
        Assert.Equal(2, JsonDocument.Parse(FakeSql.Arg(lookup.Args, "Rows")!).RootElement.GetArrayLength());
        Assert.Empty(Inserts);
    }

    [Fact]
    public async Task Apply_saves_only_the_valid_rows_with_normalised_values()
    {
        var admin = await SignIn("MADMIN");
        var xlsx = TestXlsx.Build([Header, Row(), Row(udyam: "bad", app: "A3"), Row(udyam: "udyam-mh-23-0006117", amount: "1200", app: "A2")], sharedStrings: true);
        var r = await admin.PostAsync(ApplyUrl, File(xlsx));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("inserted").GetInt32());
        Assert.Equal(1, json.GetProperty("rejected").GetInt32());
        Assert.Equal("2 row(s) saved. 1 row(s) with errors were not saved.", json.GetProperty("message").GetString());

        Assert.Equal(2, Inserts.Count());
        var first = Inserts.First();
        Assert.Equal("UDYAM-UP-29-0003915", FakeSql.Arg(first, "UdyamNo"));
        Assert.Equal("25000.50", FakeSql.Arg(first, "DisbursedAmount"));
        Assert.Equal("20260105", FakeSql.Arg(first, "DisbursedDate"));
        Assert.Equal("20260105", FakeSql.Arg(first, "AppliedDate"));
        Assert.Null(FakeSql.Arg(first, "DateOfProduction"));
        Assert.Equal("UDYAM-MH-23-0006117", FakeSql.Arg(Inserts.Last(), "UdyamNo"));
        // The workbook is kept under a server-generated name.
        Assert.Single(Directory.GetFiles(Path.Combine(_host.StorageRoot, "Excels"), "*.xlsx"));
    }

    [Fact]
    public async Task Apply_checks_the_file_again_and_refuses_one_without_a_valid_row()
    {
        var admin = await SignIn("MADMIN");
        var r = await admin.PostAsync(ApplyUrl, File(TestXlsx.Build([Header, Row(udyam: "UDYAM-12"), Row(service: "=HYPERLINK(\"http://evil\")", app: "A2")])));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("every row has errors", await r.ProblemTitle());
        Assert.Empty(Inserts);
    }

    [Fact]
    public async Task Apply_skips_rows_already_uploaded_so_a_file_can_be_uploaded_again()
    {
        // Sheet row 2 is already in ApiIncentives; row 3 is new.
        _host.Sql.Queries["SELECT j.RowNo"] = _ => [new { RowNo = 2, FirstUploaded = (DateTime?)new DateTime(2026, 1, 6, 10, 0, 0) }];
        var admin = await SignIn("MADMIN");
        var r = await admin.PostAsync(ApplyUrl, File(TestXlsx.Build([Header, Row(), Row(udyam: "UDYAM-MH-23-0006117", app: "A2")])));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, json.GetProperty("inserted").GetInt32());
        Assert.Contains("1 row(s) were uploaded before", json.GetProperty("message").GetString());
        var skipped = Assert.Single(json.GetProperty("skipped").EnumerateArray());
        Assert.Equal(2, skipped.GetProperty("row").GetInt32());
        Assert.Equal("UDYAM-UP-29-0003915", skipped.GetProperty("udyamNo").GetString());
        Assert.Equal("UDYAM-MH-23-0006117", FakeSql.Arg(Assert.Single(Inserts), "UdyamNo"));
        Assert.Single(json.GetProperty("rows").EnumerateArray());

        // The lookup gets every valid row's key, with the date and amount as the table stores them.
        var lookup = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("FROM OPENJSON(@Rows)"));
        var keys = JsonDocument.Parse(FakeSql.Arg(lookup.Args, "Rows")!).RootElement;
        Assert.Equal(2, keys.GetArrayLength());
        Assert.Equal(2, keys[0].GetProperty("r").GetInt32());
        Assert.Equal("2026-01-05", keys[0].GetProperty("d").GetString());
        Assert.Equal("25000.50", keys[0].GetProperty("m").GetString());
    }

    [Fact]
    public async Task A_file_whose_valid_rows_were_all_uploaded_before_inserts_nothing()
    {
        _host.Sql.Queries["SELECT j.RowNo"] = _ => [new { RowNo = 2, FirstUploaded = (DateTime?)null }, new { RowNo = 3, FirstUploaded = (DateTime?)null }];
        var admin = await SignIn("MADMIN");
        var r = await admin.PostAsync(ApplyUrl, File(TestXlsx.Build([Header, Row(), Row(udyam: "UDYAM-MH-23-0006117", app: "A2")])));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetProperty("inserted").GetInt32());
        Assert.Equal("Nothing new to upload: all 2 valid row(s) were uploaded before.", json.GetProperty("message").GetString());
        Assert.Empty(Inserts);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")")]  // formula injection
    [InlineData("+cmd|' /C calc'!A0")]
    [InlineData("@SUM(A1)")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("javascript:alert(1)")]
    public async Task Unsafe_cells_make_their_row_invalid_and_it_is_not_saved(string service)
    {
        var admin = await SignIn("MADMIN");
        var xlsx = TestXlsx.Build([Header, Row(app: "A0"), Row(service: service)]);
        var check = await (await admin.PostAsync(CheckUrl, File(xlsx))).Content.ReadFromJsonAsync<JsonElement>();
        var error = Assert.Single(check.GetProperty("errors").EnumerateArray());
        Assert.Equal(3, error.GetProperty("row").GetInt32());
        Assert.Equal("ServiceName", error.GetProperty("column").GetString());

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(ApplyUrl, File(xlsx))).StatusCode);
        Assert.Equal("A0", FakeSql.Arg(Assert.Single(Inserts), "ApplicationId"));
    }

    [Theory]
    [InlineData(CheckUrl)]
    [InlineData(ApplyUrl)]
    public async Task Wrong_files_are_refused(string url)
    {
        var admin = await SignIn("MADMIN");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(url, File(TestXlsx.Build([Header, Row()]), "a.xls"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(url, File("PK not a zip"u8.ToArray()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(url, File(TestXlsx.Build([Header])))).StatusCode);
        var missing = await admin.PostAsync(url, File(TestXlsx.Build([Header[..14], Row()[..14]])));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("ApprovedDate", await missing.ProblemTitle());
        var twice = await admin.PostAsync(url, File(TestXlsx.Build([[.. Header, "UdyamNo"], Row()])));
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        // Too many rows.
        var big = TestXlsx.Build(new[] { Header }.Concat(Enumerable.Range(0, 5001).Select(i => Row(app: "A" + i))));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(url, File(big))).StatusCode);
        Assert.Empty(Inserts);
    }

    [Fact]
    public void Reader_rejects_dtds_and_reads_shared_strings()
    {
        var ok = XlsxSheetReader.ReadFirstSheet(new MemoryStream(TestXlsx.Build([["a", "b"], ["c", null, 3]], sharedStrings: true)));
        Assert.Equal("a", ok[0][0]);
        Assert.Equal("c", ok[1][0]);
        Assert.Null(ok[1][1]);
        Assert.Equal("3", ok[1][2]);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open()))
            w.Write("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><worksheet><sheetData><row><c t=\"inlineStr\"><is><t>&e;</t></is></c></row></sheetData></worksheet>");
        ms.Position = 0;
        Assert.Throws<XlsxFormatException>(() => XlsxSheetReader.ReadFirstSheet(ms));
    }

    // ----- incentive catalogue (Admin) -----

    private static object Incentive(string webLink = "https://msme.gov.in/scheme", string type = "Common") => new
    {
        incentiveType = type, incentive = "Scheme B", details = "Details", ministryOrDepartment = "MoMSME", contactPerson = "Officer",
        webLink, email = "officer@msme.gov.in", mobileNo = "011-2306", videoLink = (string?)null,
        applicableForBronze = true, applicableForSilver = false, applicableForGold = false, activeStatus = true,
    };

    [Fact]
    public async Task Catalogue_is_for_the_admin_role_only()
    {
        var anon = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/staff/schemes/incentive-master", Incentive())).StatusCode);
        foreach (var user in new[] { "MADMIN", "SUPER1", "AGENCY1" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn(user)).PostAsJsonAsync("/api/staff/schemes/incentive-master", Incentive())).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_INCENTIVE");
    }

    [Theory]
    [InlineData("javascript:alert(document.cookie)")]
    [InlineData("msme.gov.in")]
    [InlineData("data:text/html,<b>x</b>")]
    public async Task Links_must_be_http_addresses(string link)
    {
        var admin = await SignIn("ADMIN1");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", Incentive(link))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_INCENTIVE");
    }

    [Fact]
    public async Task Admin_adds_and_updates_incentives_and_uploads_pdf_documents()
    {
        var admin = await SignIn("ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", Incentive("---"))).StatusCode);
        var insert = _host.Sql.Calls.First(c => c.Name == "SP_MASTER_INSERT_INCENTIVE");
        Assert.Equal("Common", FakeSql.Arg(insert.Args, "IncentiveType"));
        Assert.Equal("---", FakeSql.Arg(insert.Args, "WebLink"));

        // The new incentive's Id comes back (the newest of its type with that title), so its documents can be attached next.
        _host.Sql.Procs["SP_MASTER_GET_INCENTIVES"] = _ => FakeSql.Sets(
            [new { Id = 41L, Incentive = "Scheme A" }, new { Id = 57L, Incentive = "Scheme B" }, new { Id = 12L, Incentive = "Scheme B" }]);
        var created = await (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", Incentive())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Incentive saved.", 57L), (created.GetProperty("message").GetString(), created.GetProperty("id").GetInt64()));
        _host.Sql.Procs["SP_MASTER_GET_INCENTIVES"] = args => FakeSql.Arg(args, "IncentiveType") == "Common"
            ? FakeSql.Sets([new { Id = 41L, IncentiveType = "Common", Incentive = "Scheme A", WebLink = "https://msme.gov.in", OrderNo = 1 }])
            : FakeSql.Sets([]);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/99", Incentive())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/41", Incentive())).StatusCode);
        Assert.Equal("41", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MASTER_UPDATE_INCENTIVE").Args, "Id"));

        var notPdf = new MultipartFormDataContent { { new ByteArrayContent("<html>"u8.ToArray()), "file", "a.pdf" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/staff/schemes/incentive-master/41/documents/1?type=Common", notPdf)).StatusCode);
        var pdf = "%PDF-1.7 test"u8.ToArray();
        var upload = new MultipartFormDataContent { { new ByteArrayContent(pdf), "file", "../../evil.aspx" } };
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/staff/schemes/incentive-master/41/documents/2?type=Common", upload)).StatusCode);
        Assert.Equal(pdf, System.IO.File.ReadAllBytes(Path.Combine(_host.StorageRoot, "Uploads", "Incentives", "41File2.pdf")));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/staff/schemes/incentive-master/41/documents/3?type=Common", new MultipartFormDataContent { { new ByteArrayContent(pdf), "file", "a.pdf" } })).StatusCode);

        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/schemes/incentive-master?type=common");
        Assert.False(list[0].GetProperty("hasDocument1").GetBoolean());
        Assert.True(list[0].GetProperty("hasDocument2").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/staff/schemes/incentive-master?type=../x")).StatusCode);
    }

    [Fact]
    public async Task A_title_the_varchar_columns_cannot_keep_is_refused()
    {
        // 2026-12-13 (Admin audit follow-up): "₹" or Hindi became "?", so the new incentive was not found again by its title.
        var admin = await SignIn("ADMIN1");
        var body = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(System.Text.Json.JsonSerializer.Serialize(Incentive()))!;
        body["incentive"] = "₹ 5 लाख सहायता";
        var r = await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith("The Incentive has characters that cannot be saved", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_INCENTIVE");
        Assert.True(Zed.Core.Data.LegacyText.Fits("Rs 5 lakh – “ZED” €"));
    }

    [Fact]
    public async Task ZedX_and_the_activity_are_saved_with_the_levels_also_on_an_update()
    {
        var admin = await SignIn("ADMIN1");
        _host.Sql.Procs["SP_MASTER_GET_INCENTIVES"] = _ => FakeSql.Sets([new { Id = 57L, IncentiveType = "Common", Incentive = "Scheme B" }]);
        Dictionary<string, object?> Body(Action<Dictionary<string, object?>> change)
        {
            var b = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(System.Text.Json.JsonSerializer.Serialize(Incentive()))!;
            change(b);
            return b;
        }
        // ZED-X only, for Manufacturing units.
        var zedxOnly = Body(b => { b["applicableForBronze"] = false; b["applicableForSilver"] = false; b["applicableForGold"] = false;
            b["applicableForZEDX"] = true; b["applicableActivity"] = "manufacturing"; });
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", zedxOnly)).StatusCode);
        var scope = Assert.Single(_host.Sql.Calls, c => c.Name == IncentiveMasterController.ScopeSql);
        Assert.Equal(("57", "False", "True", "Manufacturing"),
            (FakeSql.Arg(scope.Args, "Id"), FakeSql.Arg(scope.Args, "Gold"), FakeSql.Arg(scope.Args, "Zedx"), FakeSql.Arg(scope.Args, "Activity")));

        // An update saves the levels too (the legacy procedure keeps them); Both is stored as NULL.
        var both = Body(b => { b["applicableForGold"] = true; b["applicableActivity"] = "Both"; });
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/57", both)).StatusCode);
        var updated = _host.Sql.Calls.Last(c => c.Name == IncentiveMasterController.ScopeSql);
        Assert.Equal(("True", "False", null), (FakeSql.Arg(updated.Args, "Gold"), FakeSql.Arg(updated.Args, "Zedx"), FakeSql.Arg(updated.Args, "Activity")));

        // No level at all, or an unknown activity: refused before anything is saved.
        var calls = _host.Sql.Calls.Count;
        var noLevel = Body(b => { b["applicableForBronze"] = false; b["applicableForSilver"] = false; b["applicableForGold"] = false; });
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/57", noLevel)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", Body(b => b["applicableActivity"] = "Trading"))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls.Skip(calls), c => c.Name is "SP_MASTER_INSERT_INCENTIVE" or "SP_MASTER_UPDATE_INCENTIVE");
    }

    [Theory]
    [InlineData(null, "Manufacturing", true)]
    [InlineData("Both", "Services", true)]
    [InlineData("Manufacturing", "Manufacturing", true)]
    [InlineData("Manufacturing", "Services", false)]
    [InlineData("Services", "Services ", true)]
    [InlineData("Services", "Manufacturing", false)]
    [InlineData("Services", null, true)]
    [InlineData("Services", "Trading", true)]
    public void An_incentive_reaches_the_MSMEs_of_its_activity(string? applicable, string? msme, bool shown) =>
        Assert.Equal(shown, IncentiveMasterController.AppliesToActivity(applicable, msme));

    [Fact]
    public async Task Where_an_incentive_appears_is_saved_with_it()
    {
        var admin = await SignIn("ADMIN1");
        _host.Sql.Procs["SP_MASTER_GET_INCENTIVES"] = _ => FakeSql.Sets([new { Id = 57L, IncentiveType = "Common", Incentive = "Scheme B" }]);
        var onDashboard = new Dictionary<string, object?>(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(
            System.Text.Json.JsonSerializer.Serialize(Incentive()))!) { ["displayOn"] = "Dashboard", ["cardHighlight"] = " Rs. 5,000/- " };
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master", onDashboard)).StatusCode);
        var placed = Assert.Single(_host.Sql.Calls, c => c.Name == IncentiveMasterController.PlacementSql);
        Assert.Equal(("57", "Dashboard", "Rs. 5,000/-"), (FakeSql.Arg(placed.Args, "Id"), FakeSql.Arg(placed.Args, "DisplayOn"), FakeSql.Arg(placed.Args, "CardHighlight")));

        // Without the choice (older pages): inside its stakeholder card, as before.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/57", Incentive())).StatusCode);
        var updated = _host.Sql.Calls.Last(c => c.Name == IncentiveMasterController.PlacementSql);
        Assert.Equal(("57", "Card"), (FakeSql.Arg(updated.Args, "Id"), FakeSql.Arg(updated.Args, "DisplayOn")));

        onDashboard["displayOn"] = "Somewhere";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/schemes/incentive-master/57", onDashboard)).StatusCode);
    }

    [Fact]
    public async Task The_admin_edits_and_hides_the_built_in_dashboard_cards()
    {
        _host.Sql.Queries[IncentiveMasterController.BuiltInSql] = _ =>
            [new { Id = 2L, Card = "JOINING_REWARD", Title = "Joining Reward", Highlight = "Rs. 10,000/-", Details = "Limited purpose reward", Active = true }];
        _host.Sql.Queries[IncentiveMasterController.DashboardIncentivesSql] = _ =>
            [new { Id = 57L, IncentiveType = "Common", Title = "Scheme B", Highlight = (string?)null, Active = true, ApplicableForBronze = true, ApplicableForSilver = false, ApplicableForGold = false }];
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("SUPER1")).GetAsync("/api/staff/schemes/incentive-master/dashboard")).StatusCode);

        var admin = await SignIn("ADMIN1");
        var cards = await admin.GetFromJsonAsync<IncentiveMasterController.DashboardCards>("/api/staff/schemes/incentive-master/dashboard");
        Assert.Equal("JOINING_REWARD", Assert.Single(cards!.BuiltIn).Card);
        Assert.Equal(57L, Assert.Single(cards.Incentives).Id);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/NOPE", new { title = "x", details = "y", active = true })).StatusCode);
        // MSME KAWACH was removed: its card can no longer be edited.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/KAWACH", new { title = "x", details = "y", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/HANDHOLDING", new { title = " ", details = "y", active = true })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == IncentiveMasterController.BuiltInUpdateSql);

        var r = await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/handholding", new { title = " Handholding Support ", highlight = "", details = "Systems", active = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("hidden from the MSME dashboard", await r.Content.ReadAsStringAsync());
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == IncentiveMasterController.BuiltInUpdateSql);
        Assert.Equal(("HANDHOLDING", "Handholding Support", null, "False"),
            (FakeSql.Arg(update.Args, "Card"), FakeSql.Arg(update.Args, "Title"), FakeSql.Arg(update.Args, "Highlight"), FakeSql.Arg(update.Args, "Active")));

        // 2026-12-13 (Admin audit follow-up): "Show" on the Joining Reward card while the joining reward is off says it stays hidden.
        var shown = await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/JOINING_REWARD", new { title = "Joining Reward", details = "D", active = true });
        Assert.Contains("MSMEs see it on their dashboard", await shown.Content.ReadAsStringAsync());
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new { SettingKey = Zed.Core.Payments.JoiningRewardSwitch.EnabledKey, SettingValue = "0" }];
        await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Zed.Core.Data.IPortalSettings>(_host.Services)
            .SetAsync("Test.Unused", null, "TEST");
        var hidden = await admin.PutAsJsonAsync("/api/staff/schemes/incentive-master/dashboard/JOINING_REWARD", new { title = "Joining Reward", details = "D", active = true });
        Assert.Equal(HttpStatusCode.OK, hidden.StatusCode);
        Assert.Contains("the card shows only while the joining reward is switched on", await hidden.Content.ReadAsStringAsync());
    }
}
