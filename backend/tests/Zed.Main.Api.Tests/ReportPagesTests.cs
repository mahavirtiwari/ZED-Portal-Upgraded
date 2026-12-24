using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-11-15: the reports as pages (docs/designs/reports-html.html): the page data of the assessment, surveillance and
/// handholding milestone reports, built from the live data and never stored; their photos and the apps' signed links.
/// </summary>
public sealed class ReportPagesTests : IDisposable
{
    private const string Me = DocumentsTestData.Me;
    private const string Other = DocumentsTestData.Other;
    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private readonly TestHost _host = new();
    private readonly FakeSql _surveillance = new();
    private readonly FakeSql _consultancy = new();
    private readonly WebApplicationFactory<Program> _factory;

    public ReportPagesTests()
    {
        DocumentsTestData.Register(_host);
        SystemDocumentsTestData.Surveillance(_surveillance);
        SystemDocumentsTestData.Consultancy(_consultancy);
        SystemDocumentsTestData.Photos(_host.StorageRoot);
        DocumentsTestData.WritePhoto(_host.StorageRoot, $"mobileapi/Photos/{Me}/Bronze/SiteExteriorPhotos/1.jpg", new SKColor(0x2E, 0x7D, 0x32), 3000, 2000);
        DocumentsTestData.WritePhoto(_host.StorageRoot, $"mobileapi/Photos/{Me}/Bronze/BasicInfo/p1.jpg", new SKColor(0x15, 0x65, 0xC0));
        DocumentsTestData.WritePhoto(_host.StorageRoot, $"mobileapi/Photos/{Other}/Bronze/BasicInfo/p1.jpg", SKColors.Red);
        _factory = _host.WithWebHostBuilder(b =>
        {
            b.UseSetting("Mobile:AppTokenKey", Key);
            b.ConfigureTestServices(s =>
            {
                s.AddKeyedSingleton<ISqlExecutor>("Surveillance", _surveillance);
                s.AddKeyedSingleton<ISqlExecutor>("Consultancy", _consultancy);
            });
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        _host.Dispose();
    }

    /// <summary>Signed in on the factory with the other systems' (fake) databases.</summary>
    private async Task<HttpClient> SignIn(string user)
    {
        var client = _factory.CreateDefaultClient(new DocumentsSystemsTests.CookieXsrfHandler());
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        var url = DocumentsTestData.Users[user].Role == 5 ? "/api/msme/auth/login" : "/api/staff/auth/login";
        (await client.PostAsJsonAsync(url, new { userId = user, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    private string Stored(string relative) => Path.Combine(_host.StorageRoot, relative.Replace('/', Path.DirectorySeparatorChar));

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("no-store", r.Headers.CacheControl?.ToString());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static IEnumerable<string?> Values(JsonElement array, string property) => array.EnumerateArray().Select(e => e.GetProperty(property).GetString());

    // ----- assessment report page

    [Fact]
    public async Task Msme_opens_the_assessment_report_page_built_from_the_live_data_and_nothing_is_stored()
    {
        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync("/api/msme/certification-documents/bronze/report/page?zedId=" + Other));

        Assert.Equal("assessment", page.GetProperty("kind").GetString());
        Assert.Equal("Assessment Report", page.GetProperty("title").GetString());
        Assert.Equal(Me, page.GetProperty("zedId").GetString());
        Assert.False(page.GetProperty("draft").GetBoolean());
        Assert.Equal("ACME PRECISION CASTINGS UNIT 1", page.GetProperty("unit").GetProperty("name").GetString());
        Assert.Equal("26.4499", page.GetProperty("unit").GetProperty("latitude").GetString());

        // Summary: certificate number and expiry (as the verification page), the key facts and the results by section.
        var result = page.GetProperty("result");
        Assert.Equal("ok", result.GetProperty("tone").GetString());
        Assert.Equal("Certified: ZED Bronze", result.GetProperty("heading").GetString());
        Assert.Equal("Certificate 21102026_1234 · valid till October 21, 2029", result.GetProperty("detail").GetString());
        // Five sections of three requirements, the fifth exempted; the second requirement of each is an NC.
        Assert.Equal(["12", "8", "4", "1"], Values(page.GetProperty("facts"), "value"));
        var sections = page.GetProperty("sectionResults").EnumerateArray().ToList();
        Assert.Equal(5, sections.Count);
        Assert.Equal(2, sections[0].GetProperty("conformed").GetInt32());
        Assert.Equal(3, sections[0].GetProperty("total").GetInt32());
        Assert.True(sections[4].GetProperty("exempted").GetBoolean());
        Assert.Contains("Certificate number", Values(page.GetProperty("journey"), "label"));
        Assert.Equal("Certified on", page.GetProperty("dated").GetProperty("label").GetString());

        // Findings with the assessor's remark and the chip; the checkpoints (options) of the requirement.
        var findings = page.GetProperty("findings").EnumerateArray().ToList();
        Assert.Equal(5, findings.Count);
        var nc = findings[0].GetProperty("requirements")[1];
        Assert.Equal("1.2", nc.GetProperty("code").GetString());
        Assert.Equal("NC raised", nc.GetProperty("result").GetString());
        Assert.Equal("n", nc.GetProperty("tone").GetString());
        Assert.StartsWith("Records of the last three months", nc.GetProperty("remarks").GetString());
        Assert.StartsWith("Requirement 1.2", nc.GetProperty("checkpoints")[0].GetProperty("text").GetString());
        Assert.Equal(2, nc.GetProperty("checkpoints")[0].GetProperty("subOptions").GetArrayLength());
        Assert.Equal(0, findings[4].GetProperty("requirements").GetArrayLength());
        // Bronze has no Opportunities for Improvement.
        Assert.Equal(JsonValueKind.Null, findings[0].GetProperty("ofi").ValueKind);

        // NC round 1: closed.
        var round = page.GetProperty("ncRounds")[0];
        Assert.Equal(1, round.GetProperty("round").GetInt32());
        Assert.Equal("Closed", round.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.True(page.GetProperty("ncClosed").GetBoolean());

        // Way forward from the verification data; the QR code of the certificate's verification page.
        Assert.Contains("Keep the certificate valid: surveillance is due by January 14, 2028.", page.GetProperty("wayForward").EnumerateArray().Select(w => w.GetString()));
        Assert.Contains(page.GetProperty("wayForward").EnumerateArray(), w => w.GetString()!.StartsWith("Apply for the ZED Silver level", StringComparison.Ordinal));
        Assert.EndsWith("/Verify/BC/P12abcd", page.GetProperty("verify").GetProperty("url").GetString());
        Assert.StartsWith("data:image/png;base64,", page.GetProperty("verify").GetProperty("qrImage").GetString());
        Assert.Contains(page.GetProperty("disclaimer").EnumerateArray(), d => d.GetString()!.Contains("3 years", StringComparison.Ordinal));

        // Only the photos of the record's own folder are addressed (the second product's photo is missing).
        Assert.Equal(1, page.GetProperty("sitePhotos").GetArrayLength());
        var products = page.GetProperty("products").EnumerateArray().ToList();
        Assert.StartsWith("/api/report-pages/photo?t=", products[0].GetProperty("photo").GetString());
        Assert.Equal("PDF document (on the ZED portal)", products[0].GetProperty("descriptionNote").GetString());
        Assert.Equal(JsonValueKind.Null, products[1].GetProperty("photo").ValueKind);
        Assert.StartsWith("/api/report-pages/photo?t=", products[1].GetProperty("descriptionPhoto").GetString());

        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_REPORT_GET_DETAILS").Args, "ZedId"));
        Assert.False(Directory.Exists(Stored("PDFs")));
    }

    [Fact]
    public async Task The_report_follows_the_case_own_flow_with_each_step_answers_the_nic_chain_and_the_assessor_basic_information()
    {
        // 2026-12-01 (report v3): a Desktop + Onsite case. The requirement rows carry both steps' answers and remarks; the
        // procedure's own Conformance (one assessment's, by the level's name) is not what the report shows.
        var report = (Func<object?, ResultSets>)_host.Sql.Procs["SP_REPORT_GET_DETAILS"];
        _host.Sql.Procs["SP_REPORT_GET_DETAILS"] = args =>
        {
            var sets = report(args);
            if (sets.Count > 4)
                foreach (var row in sets[4]) row["Id"] = row.Text("SectionCode") == "1" ? 10 + int.Parse(row.Text("RequirementCode"), System.Globalization.CultureInfo.InvariantCulture) : 0;
            return sets;
        };
        _host.Sql.Queries["SELECT TOP 1 AssessmentFlow FROM dbo.MsmeCertifications"] = _ => [new { AssessmentFlow = "DesktopOnsite" }];
        _host.Sql.Queries["SELECT TOP 1 C.*, DU.UserName"] = _ => [new
        {
            AuditsConducted = "Yes", SaAuditsConducted = "No", DomesticCustomers = "Tata Motors", SaDomesticCustomers = "Tata Motors",
            EnergySources = "Grid,Solar", SaEnergySources = "Solar, Grid", AssessorRemarks = "Documents adequate.", SaAssessorRemarks = "Unit well kept.",
            DesktopAssessorId = "DA1", V4DesktopName = "Desk Assessor", V4SiteName = "Lead Assessor", V4CoName = "Co Assessor",
            EvidenceSubmissionDate = "2026-10-01", DesktopVerificationDate = "2026-10-09", AssessmentDate = "2026-10-20",
        }];
        _host.Sql.Queries["SELECT TOP 1 M.Activity"] = _ => [new
        {
            Activity = "Manufacturing", TwoDigitActivity = "24 - Manufacture of basic metals", FourDigitActivity = "2431 - Casting of iron and steel",
            FiveDigitActivity = "24311", EnterpriseTypee = "Micro", MajorActivityName = (string?)null, V4SectorName = "Manufacture of basic metals",
        }];
        _host.Sql.Queries["SELECT Id, SectionCode, RequirementCode, NcCount"] = _ =>
        [
            new { Id = 11, SectionCode = "1", RequirementCode = "1", NcCount = 0, Conformance = "Yes", AssessorRemarks = "", SaConformance = "Yes", SaAssessorRemarks = "Seen.", MsmeRemarks = "" },
            new { Id = 12, SectionCode = "1", RequirementCode = "2", NcCount = 0, Conformance = "Yes", AssessorRemarks = "Plan uploaded.", SaConformance = "No", SaAssessorRemarks = "Records missing.", MsmeRemarks = "" },
            new { Id = 13, SectionCode = "1", RequirementCode = "3", NcCount = 0, Conformance = "No", AssessorRemarks = "Not uploaded.", SaConformance = "Yes", SaAssessorRemarks = "", MsmeRemarks = "" },
            new { Id = 21, SectionCode = "1", RequirementCode = "2", NcCount = 1, Conformance = "Yes", AssessorRemarks = "Records submitted.", SaConformance = "Yes", SaAssessorRemarks = "", MsmeRemarks = "Register started for all lines." },
        ];

        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync("/api/msme/certification-documents/bronze/report/page"));

        Assert.Equal(["Desktop", "Onsite"], page.GetProperty("flow").GetProperty("steps").EnumerateArray().Select(s => s.GetString()));
        // Unit profile: the NIC chain as saved (code and description split), Manufacturing.
        var profile = page.GetProperty("profile");
        Assert.Equal("Manufacturing", profile.GetProperty("activity").GetString());
        Assert.Equal(["24", "2431", "24311"], Values(profile.GetProperty("nic"), "code"));
        Assert.Equal(["Manufacture of basic metals", "Casting of iron and steel", ""], Values(profile.GetProperty("nic"), "description"));
        // Basic information: the unit's answer and the onsite assessor's.
        var basic = page.GetProperty("basicInfo").EnumerateArray().ToList();
        Assert.Equal("Whether 3rd Party Financial Audits are conducted?", basic[0].GetProperty("label").GetString());
        Assert.Equal(("Yes", "No"), (basic[0].GetProperty("unit").GetString(), basic[0].GetProperty("assessor").GetString()));
        Assert.Contains(basic, b => b.GetProperty("unit").GetString() == "Grid, Solar" && b.GetProperty("assessor").GetString() == "Solar, Grid");
        // Findings: the onsite answer decides the result; both steps' remarks.
        var first = page.GetProperty("findings")[0].GetProperty("requirements");
        Assert.Equal("Conforms", first[0].GetProperty("result").GetString());
        Assert.Equal("NC raised", first[1].GetProperty("result").GetString());
        Assert.Equal("Plan uploaded.", first[1].GetProperty("desktopRemarks").GetString());
        Assert.Equal("Records missing.", first[1].GetProperty("visitRemarks").GetString());
        Assert.Equal("Conforms", first[2].GetProperty("result").GetString());
        Assert.Equal("Document the review.", page.GetProperty("findings")[0].GetProperty("ofi").GetString());
        // The unit's corrective action of the NC round, as it typed it.
        Assert.Equal("Register started for all lines.", page.GetProperty("ncRounds")[0].GetProperty("items")[0].GetProperty("unitResponse").GetString());
        // Journey, team and final remarks by the steps the case had (roles as codes: the page words them).
        Assert.Equal(["submitted", "Desktop", "Onsite", "nc", "certified"], Values(page.GetProperty("steps"), "kind"));
        Assert.Equal("October 9, 2026", page.GetProperty("steps")[1].GetProperty("date").GetString());
        Assert.Equal(["Desktop", "Onsite", "co", "surveillanceDue"], Values(page.GetProperty("team"), "label"));
        Assert.Equal(["Documents adequate.", "Unit well kept."], Values(page.GetProperty("finalRemarks"), "text"));
        Assert.Equal("21102026_1234", page.GetProperty("certificate").GetProperty("number").GetString());
    }

    [Fact]
    public async Task Photos_are_served_downscaled_by_their_signed_address_only()
    {
        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync("/api/msme/certification-documents/Bronze/report/page"));
        var url = page.GetProperty("sitePhotos")[0].GetProperty("url").GetString()!;

        // No cookie needed: the address is the permission.
        var anonymous = _factory.CreateClient();
        var photo = await anonymous.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
        Assert.Contains("private", photo.Headers.CacheControl?.ToString());
        using (var image = SKBitmap.Decode(await photo.Content.ReadAsByteArrayAsync()))
            Assert.True(Math.Max(image.Width, image.Height) <= 1400);

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(url + "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/report-pages/photo?t=mobileapi%2FPhotos%2FZEDMSME000001%2FBronze%2FBasicInfo%2Fp1.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/report-pages/photo")).StatusCode);

        // A signed address of another record's file is refused when it is served, too.
        var links = _factory.Services.GetRequiredService<ReportLinks>();
        var forged = links.Photo(Me, $"mobileapi/Photos/{Other}/Bronze/BasicInfo/p1.jpg");
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(forged)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(links.Photo(Me, $"mobileapi/Photos/{Me}/Bronze/BasicInfo/p1.jpg"))).StatusCode);
    }

    [Fact]
    public async Task Rejected_copy_opens_as_a_rejected_report_for_its_own_msme_only()
    {
        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync($"/api/msme/certification-documents/Bronze/report/page?record={DocumentsTestData.MyRejected}"));
        Assert.True(page.GetProperty("rejected").GetBoolean());
        Assert.Equal("rej", page.GetProperty("result").GetProperty("tone").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("verify").ValueKind);
        Assert.Equal(Me, page.GetProperty("zedId").GetString());
        Assert.Equal(DocumentsTestData.MyRejected, page.GetProperty("recordId").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/msme/certification-documents/Bronze/report/page?record={Other}_D_45")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/certification-documents/Gold/report/page")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/msme/certification-documents/Platinum/report/page")).StatusCode);
    }

    [Fact]
    public async Task Staff_preview_a_draft_before_the_final_submit_and_see_only_their_records()
    {
        var anonymous = _factory.CreateDefaultClient(new DocumentsSystemsTests.CookieXsrfHandler());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/staff/certification-documents/{Me}/Gold/report/page")).StatusCode);

        // Gold at status 9 (not submitted for review): no report, not even a draft.
        var admin = await SignIn("ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/staff/certification-documents/{Me}/Gold/report/page")).StatusCode);

        // Gold waiting for review (status 15): staff see a DRAFT, the MSME nothing.
        const string recordQuery = "SELECT TOP 1 ZedId, Certification, CertificationStatus";
        var records = _host.Sql.Queries[recordQuery];
        _host.Sql.Queries[recordQuery] = args => FakeSql.Arg(args, "ZedId") == Me && FakeSql.Arg(args, "Certification") == "Gold"
            ? [new { ZedId = Me, Certification = "Gold", CertificationStatus = 15, NcCount = 0, CertificationBodyUserId = "AGENCY1",
                DesktopAssessorId = (string?)null, SiteAssessorId = (string?)null, CertificationPhase = (string?)null }]
            : records(args);
        var draft = await Json(await admin.GetAsync($"/api/staff/certification-documents/{Me}/Gold/report/page"));
        Assert.True(draft.GetProperty("draft").GetBoolean());
        Assert.Equal("draft", draft.GetProperty("result").GetProperty("tone").GetString());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("verify").ValueKind);
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("dated").ValueKind);
        Assert.Empty(draft.GetProperty("wayForward").EnumerateArray());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_RA_GET_CERTIFICATE_DETAILS");

        var msme = await SignIn(Me);
        Assert.Equal(HttpStatusCode.NotFound, (await msme.GetAsync("/api/msme/certification-documents/Gold/report/page")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await msme.GetAsync($"/api/staff/certification-documents/{Me}/Gold/report/page")).StatusCode);

        var agency = await SignIn("AGENCY1");
        var silver = await Json(await agency.GetAsync($"/api/staff/certification-documents/{Me}/Silver/report/page"));
        Assert.False(silver.GetProperty("draft").GetBoolean());
        // Silver has Opportunities for Improvement.
        Assert.Equal("Document the review.", silver.GetProperty("findings")[0].GetProperty("ofi").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync($"/api/staff/certification-documents/{Other}/Bronze/report/page")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.GetAsync($"/api/staff/certification-documents/{Me}/Diamond/report/page")).StatusCode);
    }

    // ----- other systems' reports, served by main to the MSME

    [Fact]
    public async Task Surveillance_report_page_comes_from_ZED_SURVEILLANCE()
    {
        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync("/api/msme/certification-documents/BronzeSurveillance/report/page"));
        Assert.Equal("surveillance", page.GetProperty("kind").GetString());
        Assert.Equal("Surveillance Assessment Report", page.GetProperty("title").GetString());
        Assert.StartsWith("Surveillance 1 completed on", page.GetProperty("result").GetProperty("heading").GetString());
        Assert.Equal("Round 1", page.GetProperty("facts")[3].GetProperty("value").GetString());
        Assert.Equal("Requirements checked", page.GetProperty("facts")[0].GetProperty("label").GetString());
        Assert.Single(_surveillance.Calls, c => c.Name == "SP_REPORT_GET_DETAILS");
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_REPORT_GET_DETAILS");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/certification-documents/GoldSurveillance/report/page")).StatusCode);
        Assert.False(Directory.Exists(Stored("Surveillance/PDFs")));
    }

    [Fact]
    public async Task Milestone_report_page_shows_the_progress_of_the_current_milestone_and_an_earlier_one_stored_as_a_pdf()
    {
        var client = await SignIn(Me);
        var page = await Json(await client.GetAsync("/api/msme/certification-documents/Silver/report/page?milestone=2"));
        Assert.Equal("milestone", page.GetProperty("kind").GetString());
        var m = page.GetProperty("milestone");
        Assert.Equal(2, m.GetProperty("number").GetInt32());
        Assert.Equal("Bronze", m.GetProperty("existing").GetString());
        Assert.Equal(["Done", "Done", "Later"], Values(m.GetProperty("steps"), "status"));
        Assert.Equal("PR1: October 1, 2026", m.GetProperty("steps")[1].GetProperty("date").GetString());
        var progress = m.GetProperty("progress");
        Assert.Equal(6, progress.GetProperty("total").GetInt32());
        Assert.Equal(6, progress.GetProperty("completed").GetInt32());
        Assert.Equal(2, m.GetProperty("meetings").GetArrayLength());
        Assert.StartsWith("/api/report-pages/photo?t=", m.GetProperty("meetings")[0].GetProperty("photo").GetString());
        Assert.Equal("Existing: Bronze · Target: Silver", page.GetProperty("result").GetProperty("heading").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("storedPdf").ValueKind);
        Assert.Equal("2", FakeSql.Arg(Assert.Single(_consultancy.Calls, c => c.Name == "SP_REPORT_GET_DETAILS").Args, "NcCount"));
        Assert.False(Directory.Exists(Stored("Consultancy/PDFs")));
        // 2026-12-23 (docs/designs/milestone-reports.html): the report's own pages: unit, meetings, every requirement.
        var detail = m.GetProperty("detail");
        Assert.Equal("UDYAM-UP-29-0003915", detail.GetProperty("unit").GetProperty("udyam").GetString());
        Assert.Equal("26.4499", detail.GetProperty("unit").GetProperty("latitude").GetString());
        Assert.Equal(["open", "close"], Values(detail.GetProperty("events"), "kind"));
        Assert.Equal("R K Sharma", detail.GetProperty("events")[0].GetProperty("people")[0].GetProperty("label").GetString());
        Assert.Equal(["Leadership", "Swachh Workplace", "Occupational Safety"], Values(detail.GetProperty("parameters"), "name"));
        var requirement = detail.GetProperty("parameters")[0].GetProperty("requirements")[0];
        Assert.Equal("1.1", requirement.GetProperty("number").GetString());
        Assert.Equal(["No", "Yes"], requirement.GetProperty("results").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal("30", requirement.GetProperty("days").GetString());

        // Milestone 1 is over: drawn from its own rows (the unit row is the current milestone's) ...
        var first = await Json(await client.GetAsync("/api/msme/certification-documents/Silver/report/page?milestone=1"));
        Assert.Equal(1, first.GetProperty("milestone").GetProperty("number").GetInt32());
        Assert.Equal(["Done", "Done", "Later"], Values(first.GetProperty("milestone").GetProperty("steps"), "status"));
        Assert.Equal("", first.GetProperty("milestone").GetProperty("dates").GetString());
        // ... or, once stored as a PDF when it was completed, that file.
        var stored = Stored($"Consultancy/PDFs/SA/{Me}/Silver_Report.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
        await File.WriteAllTextAsync(stored, "%PDF-1.4 milestone 1");
        var storedPage = await Json(await client.GetAsync("/api/msme/certification-documents/Silver/report/page?milestone=1"));
        Assert.Equal("/api/msme/certification-documents/Silver/report?milestone=1", storedPage.GetProperty("storedPdf").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/certification-documents/Silver/report/page?milestone=3")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/msme/certification-documents/Bronze/report/page?milestone=1")).StatusCode);
    }

    /// <summary>2026-12-17 (handholding test): the app's "17-12-2026 07:12:21" is shown as the report's other dates.</summary>
    [Theory]
    [InlineData("17-12-2026 07:12:21", "December 17, 2026, 7:12 AM")]
    [InlineData("01-10-2026", "October 1, 2026")]
    [InlineData("2026-10-01 18:30:00", "October 1, 2026, 6:30 PM")]
    [InlineData(" ", "")]
    [InlineData("later", "later")]
    public void A_progress_review_date_reads_as_the_other_report_dates(string stored, string shown) =>
        Assert.Equal(shown, ReportPages.ReviewDate(stored));

    [Fact]
    public async Task Milestone_under_review_is_not_shown_to_the_msme()
    {
        SystemDocumentsTestData.Consultancy(_consultancy, nc: 2, status: 15);
        var client = await SignIn(Me);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/certification-documents/Silver/report/page?milestone=2")).StatusCode);
        Assert.DoesNotContain(_consultancy.Calls, c => c.Name == "SP_REPORT_GET_DETAILS");
    }

    // ----- the ZED MSME app's signed link

    private async Task<HttpResponseMessage> AppLink(string query, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Msme/AppReportLink?" + query);
        if (token is not null) request.Headers.Add(AppTokens.Header, token);
        return await _factory.CreateClient().SendAsync(request);
    }

    [Fact]
    public async Task Msme_app_gets_a_signed_page_link_that_opens_the_report_without_a_cookie()
    {
        var token = await _factory.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.Msme, Me, Me);
        var json = JsonDocument.Parse(await (await AppLink("certification=bronze", token)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("1", json.GetProperty("status").GetString());
        var url = json.GetProperty("url").GetString()!;
        // 2026-12-19 (security audit L-10): the token in the fragment, never sent to a server.
        Assert.Contains("/report/link#t=", url);
        var t = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);

        // The page's API takes the token instead of the cookie (read-only): the unit of the app's token.
        var anonymous = _factory.CreateClient();
        var page = await Json(await anonymous.GetAsync("/api/report-pages/link?t=" + Uri.EscapeDataString(t)));
        Assert.Equal(Me, page.GetProperty("zedId").GetString());
        Assert.Equal("Bronze", page.GetProperty("level").GetString());
        Assert.False(page.GetProperty("draft").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/report-pages/link?t=" + Uri.EscapeDataString(t[..^2] + "xx"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/report-pages/link")).StatusCode);

        // Not certified yet; a refused token; another app's token.
        Assert.Equal("0", JsonDocument.Parse(await (await AppLink("certification=Gold", token)).Content.ReadAsStringAsync()).RootElement.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await AppLink("certification=Bronze", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AppLink("certification=Bronze", "h1.forged.token")).StatusCode);

        // The surveillance and milestone reports, from the other systems.
        var surveillance = JsonDocument.Parse(await (await AppLink("certification=BronzeSurveillance", token)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("1", surveillance.GetProperty("status").GetString());
        var milestone = JsonDocument.Parse(await (await AppLink("certification=Silver&milestone=2", token)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("1", milestone.GetProperty("status").GetString());
        var mt = Uri.UnescapeDataString(milestone.GetProperty("url").GetString()!.Split("#t=")[1]);
        // The page sends the token in a header (links opened before: ?t= above). Within the anonymous rate limit of 10 a minute.
        using var byHeader = new HttpRequestMessage(HttpMethod.Get, "/api/report-pages/link");
        byHeader.Headers.Add(Zed.Core.Http.LinkTokens.Header, mt);
        var milestonePage = await Json(await anonymous.SendAsync(byHeader));
        Assert.Equal(2, milestonePage.GetProperty("milestone").GetProperty("number").GetInt32());
    }

    [Fact]
    public void Link_tokens_are_bound_to_their_report_and_refuse_anything_else()
    {
        var links = _factory.Services.GetRequiredService<ReportLinks>();
        var target = new ReportLinkTarget(ReportLinks.Milestone, Me, "Silver", 2);
        var token = links.Link(target);
        Assert.Equal(target, links.ReadLink(token));
        Assert.Null(links.ReadLink(token + "a"));
        Assert.Null(links.ReadLink(null));
        Assert.Null(links.ReadLink(new string('a', 3000)));
        // A photo token is not a link token.
        var photo = links.Photo(Me, $"mobileapi/Photos/{Me}/Bronze/BasicInfo/p1.jpg");
        Assert.Null(links.ReadLink(Uri.UnescapeDataString(photo.Split("?t=")[1])));
        Assert.StartsWith("http", links.PageUrl(target));
        Assert.Contains("/report/link#t=", links.PageUrl(target));
    }

    /// <summary>
    /// 2026-11-16: ZED_CONSULTANT keeps a row per milestone (and ZED_SURVEILLANCE per round); TOP 1 without an order gave
    /// milestone 1's row, so milestone 2's report (and the final report) answered "not available". The live row added last wins.
    /// </summary>
    [Fact]
    public void The_consultancy_and_surveillance_record_is_the_live_row_added_last()
    {
        Assert.EndsWith("ORDER BY CASE WHEN IdDisabled IS NULL THEN 0 ELSE 1 END, Id DESC", Zed.Portal.Features.Staff.Assessment.AssessmentRecords.CertificationSqlWithoutPhase);
        Assert.DoesNotContain("ORDER BY", Zed.Portal.Features.Staff.Assessment.AssessmentRecords.CertificationSql);   // main: one row per level
    }

    [Fact]
    public void A_rejected_case_s_reason_comes_from_its_history()
    {
        // 2026-12-17 (e2e: ZEDMSME998371_D_48): NC 1 not answered by its date, then the system's rejection after the review days.
        static ReportPageRejection.HistoryRow H(long id, string type, string text, int day) => new(id, type, text, new DateTime(2026, 12, day, 13, 0, 0));
        var notAnswered = ReportPageRejection.From(
        [
            H(1, "Nc1Raised", "NC 1 Raised On December 1, 2026", 1),
            H(2, ReportPageRejection.AutoRejectedType, "Auto Rejected On December 16, 2026", 16),
            H(3, "Unit Rejected due to NCs", "Rejected by the system at the site assessment: the partial rejection was not reviewed within 15 days.", 31),
        ], new DateTime(2026, 12, 15, 18, 0, 0));
        Assert.Equal(("notAnswered", 1, "December 15, 2026", "December 16, 2026", "system", 15, "December 31, 2026"),
            (notAnswered.Cause, notAnswered.Round, notAnswered.AnswerBy, notAnswered.PartialOn, notAnswered.Decision, notAnswered.ReviewDays, notAnswered.RejectedOn));
        Assert.Equal("December 1, 2026", notAnswered.RaisedOn[1]);
        Assert.Equal("The reply to non-conformance round 1 was not submitted by December 15, 2026. "
            + "The assessment agency did not review the partial rejection within 15 days, so the application was rejected.", notAnswered.Sentence());

        // Still open after the last round: the procedures always write "NC 5"; the round is the last one raised.
        var open = ReportPageRejection.From([H(1, "Nc1Raised", "", 1), H(2, "Nc3Raised", "", 3), H(3, "Assessor Rejected in NC 5", "", 4)], null);
        Assert.Equal(("stillOpen", 3, "", ""), (open.Cause, open.Round, open.AnswerBy, open.Decision));
        Assert.Equal("Non-conformances were still open after round 3, the last round allowed.", open.Sentence());
        Assert.Equal("", ReportPageRejection.Unknown.Sentence());
    }

    [Theory]
    [InlineData(true, "No", "Still open")]       // Desktop + Onsite: the onsite lead's review of the round (rejected Bronze, 2026-12-17)
    [InlineData(false, "Yes", "Calibrated.")]    // desktop only: the desktop assessor's
    public void An_nc_round_shows_the_review_of_the_case_s_own_step(bool atVisit, string conformance, string remarks)
    {
        var row = new Dictionary<string, object?>
        {
            ["RequirementCode"] = "2", ["RequirementName"] = "Inspection register", ["Conformance"] = "Yes", ["AssessorRemarks"] = "Calibrated.",
            ["SaConformance"] = "No", ["SaAssessorRemarks"] = "Still open",
        };
        var r = AssessmentReportData.Requirement("1", row, [], []);
        Assert.Equal((conformance, remarks), ReportPages.NcReview(r, atVisit));

        // A round its own step left empty shows the other step's review (old rows), never nothing.
        row["SaConformance"] = null; row["SaAssessorRemarks"] = null;
        Assert.Equal(("Yes", "Calibrated."), ReportPages.NcReview(AssessmentReportData.Requirement("1", row, [], []), atVisit: true));
    }

    /// <summary>2026-12-24 (full application run): an NC kept open on the web has its remark on the checkpoint only; the report prints it.</summary>
    [Theory]
    [InlineData(false)]   // the procedure's visit rows: SaConformance given as Conformance
    [InlineData(true)]    // rows with both steps
    public void An_nc_kept_open_shows_the_checkpoints_remark(bool bothSteps)
    {
        object Row(int id, string conformance, string remark) => bothSteps
            ? new { Id = id, SectionCode = "2", RequirementCode = "1", Conformance = "", AssessorRemarks = "", SaConformance = conformance, SaAssessorRemarks = remark }
            : new { Id = id, SectionCode = "2", RequirementCode = "1", Conformance = conformance, AssessorRemarks = remark, SaConformance = "", SaAssessorRemarks = "" };
        var all = Enumerable.Range(0, 45).Select(_ => (IEnumerable<object>)Array.Empty<object>()).ToArray();
        all[12] = [Row(13, "No", "")];
        all[19] = [Row(17, "No", "The assessor's own words")];
        all[26] = [Row(21, "Yes", "")];
        var sets = FakeSql.Sets(all);
        Zed.Core.Assessment.CheckpointAnswers.Checkpoint Point(long requirement, string answer, string? remark) =>
            new(requirement * 10, requirement, "1", "Safety staff trained", [], [], null, new(answer, [], remark), null, null, null);

        ReportNcRemarks.Fill(sets, [Point(13, "No", "Still not maintained"), Point(17, "No", "x"), Point(21, "Yes", "Corrected")]);

        string Shown(int set) => ReportPages.NcReview(AssessmentReportData.Requirement("2", sets[set][0], [], []), atVisit: bothSteps).Remarks;
        Assert.Equal("1. No: Still not maintained.", Shown(12));
        Assert.Equal("The assessor's own words", Shown(19));
        Assert.Equal("", Shown(26));
        Assert.Empty(ReportNcRemarks.Missing(sets));
    }

    /// <summary>2026-12-24 (full application run): the products' Conformance was empty in every report with a visit.</summary>
    [Fact]
    public void Products_of_a_visit_show_the_answer_given_on_the_units_product()
    {
        object Product(string name) => new { ZedId = "Z1", Certification = "Gold", ProductName = name, Exported = "No", ProductPhoto = "", ProductDescriptionPhoto = "",
            IsVerified = "", AssessorRemarks = "", IsSaVerified = "", SaAssessorRemarks = "" };
        var all = Enumerable.Range(0, 45).Select(_ => (IEnumerable<object>)Array.Empty<object>()).ToArray();
        all[0] = [new { Certification = "Gold", ZedId = "Z1", V4DesktopOnly = 0 }];
        all[1] = [Product("Steel rods"), Product("Castings"), Product("Added at the visit")];
        all[10] = [new { ZedId = "Z1", Certification = "Gold", ProductName = "Castings", IsVerified = "Yes", AssessorRemarks = "Desktop", IsSaVerified = "No", SaAssessorRemarks = "Not seen" }];
        var sets = FakeSql.Sets(all);

        ReportProductAnswers.Fill(sets,
        [
            new() { ProductName = " steel rods ", IsVerified = "Yes", AssessorRemarks = "Papers seen" },
            new() { ProductName = "Castings", IsVerified = "Yes", AssessorRemarks = "Desktop", IsSaVerified = "No", SaAssessorRemarks = "Not seen" },
        ]);

        var data = AssessmentReportData.Parse(sets, surveillance: false);
        Assert.Equal([("Yes", "Papers seen"), ("No", "Not seen"), ("", "")], data.Products.Select(p => (p.Verified, p.Remarks)));
        Assert.Equal(("No", "Not seen"), (data.NcRounds[0].Products[0].Verified, data.NcRounds[0].Products[0].Remarks));
    }

    [Fact]
    public void The_disclaimer_names_zed_x() =>
        Assert.Contains(AssessmentReport.Disclaimer(60), d => d.Contains("(Bronze, Silver, Gold or ZED-X)", StringComparison.Ordinal));
}
