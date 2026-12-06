using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Reports;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (agency audit, approved): the agency's own TAT view (api/staff/agency-tat) and its three reports worked out by the
/// portal (assessor workload and performance, cases past TAT or with NCs, Expenditure invoices), on the TAT dashboard's set.
/// </summary>
public sealed class AgencyTatTests : IDisposable
{
    private const string Url = "/api/staff/agency-tat";
    private readonly TestHost _host = new();

    public AgencyTatTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatStore.StatusDaysSql] = _ => [new { Certification = "Silver", StatusCode = "3", Days = 5 }, new { Certification = "Silver", StatusCode = "9", Days = 10 },
            new { Certification = "Silver", StatusCode = "14", Days = 30 }];
        q[TatStore.RelationsSql] = _ => Array.Empty<object>();
        q[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            // Desktop assessment with ASR1 for 12 days (5 allowed): past TAT.
            new { Id = 1L, ZedId = "ZEDM1", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-12), CreatedDate = DateTime.Now.AddDays(-40),
                  CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASR1", DesktopAssessorName = "A Assessor", StateCode = "9", StateName = "UTTAR PRADESH",
                  UnitName = "Acme Unit", ApplicationReceived = DateTime.Now.AddDays(-40), BasicInfoStatus = DateTime.Now.AddDays(-35) },
            // Site NC waiting on the unit, one round.
            new { Id = 2L, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 14, CertificationStatusDate = DateTime.Now.AddDays(-3), CreatedDate = DateTime.Now.AddDays(-60),
                  CertificationBodyUserId = "AGENCY1", SiteAssessorId = "ASR2", SiteAssessorName = "B Assessor", NcCount = 1, NcRoundStatus = 1, StateCode = "27",
                  StateName = "MAHARASHTRA", ApplicationReceived = DateTime.Now.AddDays(-60), BasicInfoStatus = DateTime.Now.AddDays(-58) },
            // Site assessment with ASR2 for 9 days (10 allowed): due within 2 days.
            new { Id = 3L, ZedId = "ZEDM3", Certification = "Silver", CertificationStatus = 9, CertificationStatusDate = DateTime.Now.AddDays(-9), CreatedDate = DateTime.Now.AddDays(-50),
                  CertificationBodyUserId = "AGENCY1", SiteAssessorId = "ASR2", SiteAssessorName = "B Assessor", StateCode = "9",
                  ApplicationReceived = DateTime.Now.AddDays(-50), BasicInfoStatus = DateTime.Now.AddDays(-48) },
            // Another agency's case: never shown.
            new { Id = 4L, ZedId = "ZEDM4", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-20), CreatedDate = DateTime.Now.AddDays(-40),
                  CertificationBodyUserId = "OTHERAGY", DesktopAssessorId = "ASR9", StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-40), BasicInfoStatus = DateTime.Now.AddDays(-35) },
            // Certified, with ASR1 at the desktop.
            new { Id = 5L, ZedId = "ZEDM5", Certification = "Silver", CertificationStatus = 16, CertificationStatusDate = DateTime.Now.AddDays(-1), CreatedDate = DateTime.Now.AddDays(-30),
                  CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASR1", DesktopAssessorName = "A Assessor", StateCode = "9",
                  ApplicationReceived = DateTime.Now.AddDays(-30), GetCertified = DateTime.Now.AddDays(-1) },
        ];
        q[IncentiveTatStore.StatusDaysSql] = _ => Array.Empty<object>();
        q[TatDashboardData.IncentivesSql] = _ => Array.Empty<object>();
        q[SchemeStore.AllSql] = _ => Array.Empty<object>();
        q[ReportsController.PresentSql] = args => ((IEnumerable<string>)args!.GetType().GetProperty("Names")!.GetValue(args)!).Select(n => (object)n);
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task The_agency_sees_its_own_open_cases_by_band()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var json = await client.GetFromJsonAsync<JsonElement>(Url);
        var counts = json.GetProperty("counts");
        Assert.Equal(3, counts.GetProperty("open").GetInt32());
        Assert.Equal(1, counts.GetProperty("late").GetInt32());
        Assert.Equal(1, counts.GetProperty("dueSoon").GetInt32());
        Assert.Equal(1, counts.GetProperty("unit").GetInt32());
        var rows = json.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ZEDM1", "ZEDM3", "ZEDM2"], rows.Select(r => r.GetProperty("zedId").GetString()));   // most late first
        Assert.Equal("late", rows[0].GetProperty("band").GetString());
        Assert.Equal("A Assessor", rows[0].GetProperty("ownerName").GetString());
        Assert.Equal(1, rows[2].GetProperty("ncCount").GetInt32());

        var late = await client.GetFromJsonAsync<JsonElement>(Url + "?band=late");
        Assert.Equal(["ZEDM1"], late.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("zedId").GetString()));
        Assert.Equal(3, late.GetProperty("counts").GetProperty("open").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?band=nonsense")).StatusCode);
    }

    [Fact]
    public async Task Only_agencies_open_it()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public void The_agency_can_give_the_screen_to_its_sub_users_on_every_portal()
    {
        Assert.Contains(SubUserPermissions.For((int)UserRole.Agency, [SubRoles.DesktopVerification], PortalSystem.Main), p => p.Key == "agency-tat");
        // 2026-12-06 (the product owner, after the Surveillance audit): a surveillance agency's own cases too.
        Assert.Contains(SubUserPermissions.For((int)UserRole.Agency, [SubRoles.DesktopVerification], PortalSystem.Surveillance), p => p.Key == "agency-tat");
    }

    [Fact]
    public async Task The_agency_reports_list_and_download_its_own_cases()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var names = (await client.GetFromJsonAsync<JsonElement>("/api/staff/reports")).EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();
        Assert.Contains("Assessor Workload and Performance", names);
        Assert.Contains("Cases Past TAT or With NCs", names);
        Assert.Contains("Expenditure Invoices", names);

        var late = SheetText(await client.GetByteArrayAsync("/api/staff/reports/agency-late-or-nc-cases/download"));
        Assert.Contains("ZEDM1", late);   // past TAT
        Assert.Contains("ZEDM2", late);   // with an NC
        Assert.DoesNotContain("ZEDM3", late);
        Assert.DoesNotContain("ZEDM4", late);

        var workload = SheetText(await client.GetByteArrayAsync("/api/staff/reports/agency-assessor-workload/download"));
        Assert.Contains("A Assessor", workload);
        Assert.Contains("B Assessor", workload);
        Assert.DoesNotContain("ASR9", workload);
    }

    [Fact]
    public async Task The_invoices_report_reads_the_agencys_own_invoices()
    {
        _host.Sql.Queries[ExpenditureInvoices.ListSql] = args => FakeSql.Arg(args, "PartyId") == "AGENCY1"
            ? [new ExpenditureInvoices.Row { Id = 1, PartyId = "AGENCY1", InvoiceMonth = new DateTime(2026, 11, 1), InvoiceNo = "INV-11", InvoiceDate = new DateTime(2026, 12, 2),
                InvoiceAmount = 35400, PortalCompleted = 10, PortalAmount = 30000, GstPercent = 18, PortalTotal = 35400, Status = "Submitted" }]
            : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var sheet = SheetText(await client.GetByteArrayAsync("/api/staff/reports/agency-invoices/download"));
        Assert.Contains("INV-11", sheet);
        Assert.Contains("Nov 2026", sheet);
    }

    [Fact]
    public void Each_assessor_gets_its_cases_holding_and_certified()
    {
        TatDashboardCase Case(long id, bool open, string status, string? desk, string? site, double? late, string owner = TatDashboardOwners.Assessor, string? ownerId = null, int nc = 0) =>
            new("Assessment", id, "Z" + id, null, "9", null, "Silver", "Silver", status, "S", 1, open ? owner : "", ownerId, null, null, open, 3, 5, 5, late,
                People: new TatCasePeople(desk, desk + " name", site, site + " name", nc), AgencyId: "AG");
        var lines = AgencyTat.Assessors([Case(1, true, "3", "D1", null, 2, ownerId: "D1"), Case(2, false, "16", "D1", "S1", null, nc: 1), Case(3, true, "9", "D2", "S1", -4, ownerId: "S1")]);
        var d1 = Assert.Single(lines, l => l.AssessorId == "D1");
        Assert.Equal((2, 1, 1, 1, 1), (d1.Cases, d1.OpenNow, d1.PastTatNow, d1.Certified, d1.CasesWithNcs));
        var s1 = Assert.Single(lines, l => l.AssessorId == "S1");
        Assert.Equal(("Site / Remote", 2, 1, 0), (s1.Role, s1.Cases, s1.OpenNow, s1.PastTatNow));
        Assert.Equal(0, Assert.Single(lines, l => l.AssessorId == "D2").OpenNow);
    }

    private static string SheetText(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx));
        var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ToString();
        var shared = zip.GetEntry("xl/sharedStrings.xml") is { } s ? XDocument.Load(s.Open()).ToString() : "";
        return sheet + shared;
    }
}
