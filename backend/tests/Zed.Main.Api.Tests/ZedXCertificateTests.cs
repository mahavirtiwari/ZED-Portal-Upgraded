using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Zed.Core.Data;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>The ZED-X (Export) certificate: artwork, the Admin's validity, number format and logo, the QR address, My Documents.</summary>
public sealed class ZedXCertificateTests : IDisposable
{
    private const string Me = DocumentsTestData.Me;
    private readonly TestHost _host = new();
    private string? _logoPath = "Uploads/Levels/ZEDX.png";

    public ZedXCertificateTests()
    {
        DocumentsTestData.Register(_host);
        _host.Sql.Procs["SP_RA_GET_CERTIFICATE_DETAILS"] = args => FakeSql.Arg(args, "CertificationType") != "ZEDX"
            ? FakeSql.Sets([])
            : FakeSql.Sets([new Dictionary<string, object?>
            {
                ["EnterpriseName"] = "ACME PRECISION CASTINGS UNIT 1", ["SaCertificateNo"] = "ZEDX/M/2026/000001", ["DateOfCertification"] = "October 29, 2026",
                ["Address"] = "Plot No. 4, Sector 7, Industrial Area, Kanpur Nagar, Uttar Pradesh-208020", ["UdyogAadharNo"] = "UDYAM-UP-29-0003915",
                ["NicCode"] = "24 - Manufacture of basic metals", ["AssessmentAgency"] = "Quality Assessors Private Limited",
                ["QrCodeSeqNo"] = "https://loginzed.msme.gov.in/Verify/GC/P115AB12",
            }]);
        _host.Sql.Queries[CertificationLevels.Sql] = _ => [Level()];
    }

    public void Dispose() => _host.Dispose();

    private object Level(int validity = 24) => new
    {
        Code = "ZEDX", Name = "ZED-X (Export)", OrderNo = 40, Description = (string?)null, Comment = (string?)null, LogoPath = _logoPath, IsEnabled = true,
        AssessmentMode = "Site", ValidityMonths = validity, SurveillanceEnabled = true, FirstSurveillanceMonths = 18,
        CertNoFormat = "ZEDX/{YYYY}/{ZEDNO}", CertNoFormatManufacturing = "ZEDX/M/{YYYY}/{ZEDNO}", CertNoFormatService = (string?)null, Fee = 75000m,
    };

    private static byte[] Logo()
    {
        using var bmp = new SKBitmap(300, 300);
        bmp.Erase(new SKColor(0x2E, 0xCA, 0xD0));
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private async Task<DocumentFile> IssueAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAssessmentDocuments>().IssueCertificateAsync(Me, "ZEDX", default);
    }

    [Fact]
    public async Task The_certificate_is_drawn_on_the_new_zedx_design_without_the_admins_logo()
    {
        var withoutLogo = await IssueAsync();
        Assert.Equal($"Certificates/SA/{Me}/ZEDX.pdf", withoutLogo.RelativePath);
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "Certificates", "SA", Me, "ZEDX.pdf")));

        var logo = Path.Combine(_host.StorageRoot, "Uploads", "Levels", "ZEDX.png");
        Directory.CreateDirectory(Path.GetDirectoryName(logo)!);
        await File.WriteAllBytesAsync(logo, Logo());
        var withLogo = await IssueAsync();
        // 2026-12-03: ZED-X is drawn in the new design, whose artwork has its own ZED-X badge: the Admin's logo is not drawn
        // over it (the levels the Admin adds still get theirs).
        Assert.Equal(withoutLogo.Content.Length, withLogo.Content.Length);

        var samples = Environment.GetEnvironmentVariable("ZED_DOC_SAMPLES");
        if (!string.IsNullOrEmpty(samples))
        {
            Directory.CreateDirectory(samples);
            await File.WriteAllBytesAsync(Path.Combine(samples, "ZEDX.pdf"), withoutLogo.Content);
            await File.WriteAllBytesAsync(Path.Combine(samples, "ZEDX_with_logo.pdf"), withLogo.Content);
        }
    }

    [Fact]
    public void Validity_and_qr_address_follow_the_admin_and_this_portal()
    {
        Assert.Equal("Three years from the date of issue", DocumentLevels.ValidityText(36));
        Assert.Equal("One year from the date of issue", DocumentLevels.ValidityText(12));
        Assert.Equal("18 months from the date of issue", DocumentLevels.ValidityText(18));
        Assert.Equal("https://zedv3.qci.org.in/Verify/XC/P115AB12",
            DocumentRenderer.VerifyUrl("https://zedv3.qci.org.in/", "ZEDX", "https://loginzed.msme.gov.in/Verify/GC/P115AB12"));
        Assert.Equal("GC", VerifyController.CodeOf("Gold"));
        // Every level points at this site's Verify page (the procedures name the live portal); surveillance at the site root.
        Assert.Equal("https://zedv3.qci.org.in/Verify/SC/P13abcd",
            DocumentRenderer.VerifyUrl("https://zedv3.qci.org.in", "Silver", "https://loginzed.msme.gov.in/Verify/SC/P13abcd"));
        Assert.Equal("https://zedv3.qci.org.in/Verify/BC/P12abcd",
            DocumentRenderer.VerifyUrl("https://zedv3.qci.org.in/surveillance", "Bronze", "https://loginzed.msme.gov.in/Verify/BC/P12abcd"));
        Assert.Equal("", DocumentRenderer.VerifyUrl("https://zedv3.qci.org.in", "Gold", ""));
    }

    [Fact]
    public async Task Bronze_silver_and_gold_print_the_admins_validity_in_the_artworks_place()
    {
        // The artwork's "Three years from the date of issue" line is blank now: the layouts print the level's validity
        // there, in the artwork's font (all four layouts, as Surveillance draws Bronze and Gold too).
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets", "Documents");
        foreach (var layout in new[] { "SaCertification.json", "DaCertification.json", "Surveillance/SaCertification.json", "Surveillance/DaCertification.json" })
        {
            var field = Zed.Core.Certificates.CertificateComposer.LoadLayout(Path.Combine(assets, layout))["ArtworkValidity"];
            Assert.Equal("Times New Roman", field.Family);
            Assert.Equal(398, field.X);
        }

        // The certificate changes with the Admin's validity of the level (36 months reads as the artwork did).
        DocumentsTestData.Register(_host);
        object Silver(int months) => new
        {
            Code = "Silver", Name = "Silver", OrderNo = 20, Description = (string?)null, Comment = (string?)null, LogoPath = (string?)null, IsEnabled = true,
            AssessmentMode = "Site", ValidityMonths = months, SurveillanceEnabled = true, FirstSurveillanceMonths = 15,
            CertNoFormat = (string?)null, CertNoFormatManufacturing = (string?)null, CertNoFormatService = (string?)null, Fee = 0m,
        };
        async Task<byte[]> SilverPdf(int months)
        {
            _host.Sql.Queries[CertificationLevels.Sql] = _ => [Silver(months)];
            using var scope = _host.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<IAssessmentDocuments>().IssueCertificateAsync(Me, "Silver", default)).Content;
        }
        Assert.NotEqual(await SilverPdf(36), await SilverPdf(48));

        Assert.Contains("valid only for a period of 3 years from the date of issue", string.Join(" ", Zed.Portal.Features.Documents.AssessmentReport.Disclaimer(36)));
        Assert.Contains("valid only for a period of 4 years from the date of issue", string.Join(" ", Zed.Portal.Features.Documents.AssessmentReport.Disclaimer(48)));
        Assert.Contains("valid only for a period of 18 months from the date of issue", string.Join(" ", Zed.Portal.Features.Documents.AssessmentReport.Disclaimer(18)));
    }

    [Fact]
    public async Task The_number_and_first_surveillance_come_from_the_admins_settings()
    {
        var certified = new DateTime(2026, 10, 29, 11, 0, 0);
        _host.Sql.Queries[LevelCertification.RowSql] = _ => [new { SaCertificateNo = "29102026_000001", CertificationStatusDate = certified }];
        _host.Sql.Queries[UserSectorActivity.UnitSql] = _ => [new { Activity = "Manufacturing", TwoDigitActivity = "24 - Metals" }];

        var number = await LevelCertification.ApplyAsync(_host.Sql, Me, "ZEDX", NullLogger.Instance, default);
        Assert.Equal("ZEDX/M/2026/000001", number);
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == LevelCertification.UpdateSql).Args;
        Assert.Equal("ZEDX/M/2026/000001", FakeSql.Arg(update, "CertificateNo"));
        Assert.Equal(certified.AddMonths(18).ToString(), FakeSql.Arg(update, "FirstSurveDueDate"));
        Assert.Equal("29102026_000001", FakeSql.Arg(update, "ProcedureNo"));

        // A number given earlier is kept.
        _host.Sql.Queries[LevelCertification.RowSql] = _ => [new { SaCertificateNo = "ZEDX/M/2026/000001", CertificationStatusDate = certified }];
        Assert.Equal("ZEDX/M/2026/000001", await LevelCertification.ApplyAsync(_host.Sql, Me, "ZEDX", NullLogger.Instance, default));
        Assert.Single(_host.Sql.Calls, c => c.Name == LevelCertification.UpdateSql);
    }

    [Fact]
    public async Task Bronze_gets_the_admins_format_too_and_a_repeated_number_stays_unique()
    {
        // 2026-12-18 (Admin review, F1/F2): every level, a new ZED ID's procedure number (ddMMyyyy_M000123) recognised, and a
        // number another certificate holds (a renewal under a format without a date) gets "-2".
        var certified = new DateTime(2026, 12, 18, 11, 0, 0);
        _host.Sql.Queries[CertificationLevels.Sql] = _ => [new
        {
            Code = "Bronze", Name = "Bronze", OrderNo = 10, Description = (string?)null, Comment = (string?)null, LogoPath = (string?)null, IsEnabled = true,
            AssessmentMode = "Site", ValidityMonths = 60, SurveillanceEnabled = true, FirstSurveillanceMonths = 1,
            CertNoFormat = "BRZ-{ZEDNO}", CertNoFormatManufacturing = (string?)null, CertNoFormatService = (string?)null, Fee = 0m,
        }];
        _host.Sql.Queries[LevelCertification.RowSql] = _ => [new { SaCertificateNo = "18122026_M000123", CertificationStatusDate = certified }];
        _host.Sql.Queries[LevelCertification.DesktopRowSql] = _ => [new { SaCertificateNo = "18122026_M000123", CertificationStatusDate = certified }];
        _host.Sql.Queries[LevelCertification.TakenSql] = a => [FakeSql.Arg(a, "No") == "BRZ-000001" ? 1 : 0];

        var number = await LevelCertification.ApplyAsync(_host.Sql, Me, "Bronze", NullLogger.Instance, default);
        Assert.Equal("BRZ-000001-2", number);
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == LevelCertification.UpdateSql || c.Name == LevelCertification.DesktopUpdateSql).Args;
        Assert.Equal("BRZ-000001-2", FakeSql.Arg(update, "CertificateNo"));
        Assert.Equal("18122026_M000123", FakeSql.Arg(update, "ProcedureNo"));
        Assert.Matches(LevelCertification.ProcedureNumber(), "18122026_000001");
        Assert.DoesNotMatch(LevelCertification.ProcedureNumber(), "BRZ-000001");
    }

    [Fact]
    public void A_format_that_can_make_a_number_longer_than_the_column_is_refused()
    {
        Assert.Null(CertificateNumbers.Problem("ZEDX/{CAT}/{YYYY}/{ZEDNO}"));
        Assert.Contains("at most 50 characters", CertificateNumbers.Problem("{LEVEL}-{ZEDID}-{DDMMYYYY}"));
        Assert.Equal(50, CertificateNumbers.MaxLength);
    }

    [Fact]
    public async Task The_qr_code_opens_the_verify_page()
    {
        _host.Sql.Procs["SP_VERIFY_QR_CODE"] = args => FakeSql.Arg(args, "CertificationType") == "ZEDX" && FakeSql.Arg(args, "QrCodeNo") == "P115AB12"
            ? FakeSql.Sets([new Dictionary<string, object?> { ["EnterpriseName"] = "ACME", ["CertificateNo"] = "ZEDX/M/2026/000001", ["CertificationPhase"] = "ACTIVE" }])
            : FakeSql.Sets([]);
        var client = _host.CreateClient();
        var r = await client.GetFromJsonAsync<JsonElement>("/api/verify/XC/P115AB12");
        Assert.Equal("ZEDX", r.GetProperty("certification").GetString());
        Assert.Equal("ZEDX/M/2026/000001", r.GetProperty("details").GetProperty("CertificateNo").GetString());
    }

    [Fact]
    public async Task My_documents_list_the_zedx_certificate_once_certified()
    {
        var sets = FakeSql.Sets([], [new Dictionary<string, object?> { ["Pledge"] = null, ["Bronze"] = null, ["Silver"] = null, ["Gold"] = null }], [], []);
        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [new { Certification = "ZEDX" }];
        await MsmeMyDocuments.AddV4LevelsAsync(_host.Sql, sets, Me, default);
        var client = MsmeMyDocuments.ToClient(sets, Me);
        Assert.Equal($"/api/msme/files/Certificates/SA/{Me}/ZEDX.pdf", client["Certificates"][0]["ZEDX"]);

        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [];
        await MsmeMyDocuments.AddV4LevelsAsync(_host.Sql, sets, Me, default);
        Assert.Null(MsmeMyDocuments.ToClient(sets, Me)["Certificates"][0]["ZEDX"]);
    }

    /// <summary>2026-12-24: Bronze (now after a visit) and ZED-X listed the first certificate after a passed surveillance.</summary>
    [Fact]
    public async Task My_documents_list_the_surveillance_certificate_of_bronze_and_zedx()
    {
        var sets = FakeSql.Sets([], [new Dictionary<string, object?> { ["Pledge"] = null, ["Bronze"] = $"Certificates/SA/{Me}/Bronze.pdf", ["Silver"] = null, ["Gold"] = null }], [], []);
        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [new { Certification = "ZEDX" }];
        _host.Sql.Queries[Zed.Core.Assessment.SurveillanceCertificates.Sql] = _ =>
            [new { Certification = "ZEDX", AtDesktop = false }, new { Certification = "Bronze", AtDesktop = false }];
        await MsmeMyDocuments.AddV4LevelsAsync(_host.Sql, sets, Me, default);
        var row = MsmeMyDocuments.ToClient(sets, Me)["Certificates"][0];
        Assert.Equal($"/api/msme/files/Surveillance/Certificates/SA/{Me}/ZEDX.pdf", row["ZEDX"]);
        Assert.Equal($"/api/msme/files/Surveillance/Certificates/SA/{Me}/Bronze.pdf", row["Bronze"]);

        // Not certified on main (any more): a passed surveillance alone lists nothing.
        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [];
        await MsmeMyDocuments.AddV4LevelsAsync(_host.Sql, sets, Me, default);
        Assert.Null(MsmeMyDocuments.ToClient(sets, Me)["Certificates"][0]["ZEDX"]);
    }

    [Fact]
    public async Task The_msme_downloads_its_zedx_certificate_from_my_documents()
    {
        _host.Sql.Procs["SP_MSME_GET_MY_DOCUMENTS"] = _ => FakeSql.Sets([],
            [new Dictionary<string, object?> { ["ZedId"] = Me, ["Pledge"] = null, ["Bronze"] = null, ["Silver"] = null, ["Gold"] = null }], [], []);
        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [new { Certification = "ZEDX" }];
        var file = Path.Combine(_host.StorageRoot, "Certificates", "SA", Me, "ZEDX.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, "%PDF-1.4 zedx"u8.ToArray());

        var client = await DocumentsTestData.SignInAsync(_host, Me);
        var r = await client.GetAsync($"/api/msme/files/Certificates/SA/{Me}/ZEDX.pdf");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("%PDF-1.4 zedx", await r.Content.ReadAsStringAsync());

        // Not certified: not listed, not served.
        _host.Sql.Queries[MsmeMyDocuments.V4CertificatesSql] = _ => [];
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/msme/files/Certificates/SA/{Me}/ZEDX.pdf")).StatusCode);
    }

    [Fact]
    public async Task A_level_the_admin_added_without_a_picture_gets_a_blank_badge_not_an_error()
    {
        // 2026-12-18 (Admin review): an added level with no logo and no LevelX.png of its own made the report a 500.
        _host.Sql.Queries[CertificationLevels.Sql] = _ => [new
        {
            Code = "EXPORT2", Name = "Export Plus", OrderNo = 50, Description = (string?)null, Comment = (string?)null, LogoPath = (string?)null, IsEnabled = true,
            AssessmentMode = "Site", ValidityMonths = 36, SurveillanceEnabled = false, FirstSurveillanceMonths = (int?)null,
            CertNoFormat = "{DDMMYYYY}_{ZEDNO}", CertNoFormatManufacturing = (string?)null, CertNoFormatService = (string?)null, Fee = (decimal?)null,
        }];
        var renderer = new DocumentRenderer(_host.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
            _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Zed.Core.Http.PortalOptions>>(), NullLogger.Instance);
        using var badge = await renderer.BadgeAsync(_host.Sql, "EXPORT2", default);
        Assert.Equal((1, 1), (badge.Width, badge.Height));
    }
}
