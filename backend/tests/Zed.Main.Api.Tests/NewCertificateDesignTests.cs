using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (the product owner's new certificate design, "ZED-blank-format"): Bronze, Silver, Gold and ZED-X certificates on
/// the new background with its layout (ZedCertificate.json), the enterprise category, the dates and the "ZED Benefits" QR.
/// </summary>
public sealed class NewCertificateDesignTests : IDisposable
{
    private const string Me = DocumentsTestData.Me;
    private readonly TestHost _host = new();

    public NewCertificateDesignTests()
    {
        DocumentsTestData.Register(_host);
        _host.Sql.Procs["SP_RA_GET_CERTIFICATE_DETAILS"] = args => FakeSql.Sets([new Dictionary<string, object?>
        {
            ["EnterpriseName"] = "ACME PRECISION CASTINGS AND FORGINGS PRIVATE LIMITED UNIT NUMBER ONE OF THE NORTHERN INDUSTRIAL REGION",
            ["SaCertificateNo"] = "ZED-S-80312975", ["DateOfCertification"] = "June 27, 2026",
            ["Address"] = "Plot No. 4, Sector 7, Phase II, Industrial Area, Near Railway Crossing, Kanpur Nagar, Kanpur, Uttar Pradesh-208020",
            ["UdyogAadharNo"] = "UDYAM-UP-29-0003915", ["NicCode"] = "29 - Manufacture of motor vehicles, trailers and semi-trailers",
            ["AssessmentAgency"] = "Quality Assessors Private Limited", ["QrCodeSeqNo"] = "https://loginzed.msme.gov.in/Verify/SC/P115AB12",
        }]);
        _host.Sql.Queries[UserSectorActivity.UnitSql] = _ => [new { Activity = "Manufacturing", TwoDigitActivity = "29 - Motor vehicles" }];
        _host.Sql.Queries[UserSectorActivity.SectorTypesSql] = _ => [new { SectorCode = "29", SectorType = "Manufacturing" }];
        _host.Sql.Queries[CertificationLevels.Sql] = _ => [new
        {
            Code = "Silver", Name = "Silver", OrderNo = 20, Description = (string?)null, Comment = (string?)null, LogoPath = (string?)null, IsEnabled = true,
            AssessmentMode = "Site", ValidityMonths = 60, SurveillanceEnabled = true, FirstSurveillanceMonths = 24,
            CertNoFormat = "{DDMMYYYY}_{ZEDNO}", CertNoFormatManufacturing = (string?)null, CertNoFormatService = (string?)null, Fee = (decimal?)null,
            SurveillanceCount = (int?)2, SurveillanceIntervalMonths = (int?)24,
        }];
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Silver_is_drawn_on_the_new_background_with_both_qr_codes()
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [new { SettingKey = "Portal.CertificateBenefitsUrl", SettingValue = "https://zed.msme.gov.in/benefits" }];
        using var scope = _host.Services.CreateScope();
        var file = await scope.ServiceProvider.GetRequiredService<IAssessmentDocuments>().IssueCertificateAsync(Me, "Silver", default);
        Assert.Equal($"Certificates/SA/{Me}/Silver.pdf", file.RelativePath);
        // The new background (about 700 KB) is embedded; the old Silver artwork is about 420 KB.
        Assert.True(file.Content.Length > 600_000, $"{file.Content.Length} bytes");
        if (Environment.GetEnvironmentVariable("ZED_CERT_PREVIEW") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, "new-design-silver.pdf"), file.Content);
    }

    [Fact]
    public void The_dates_follow_the_admins_validity_and_surveillance_schedule()
    {
        var silver = new CertificationLevel("Silver", "Silver", 20, null, null, null, true, "Site", 60, true, 24, "{DDMMYYYY}_{ZEDNO}", null, null, null,
            SurveillanceCount: 2, SurveillanceIntervalMonths: 24);
        Assert.Equal(("27/06/2026", "27/06/2028", "27/06/2030", "27/06/2031"), DocumentRenderer.NewDesignDates("June 27, 2026", silver));
        // One surveillance: the 2nd is a dash; no surveillance: both; nothing readable: all empty.
        Assert.Equal(("27/06/2026", "27/06/2028", "—", "27/06/2029"), DocumentRenderer.NewDesignDates("June 27, 2026", silver with { ValidityMonths = 36, SurveillanceCount = 1 }));
        Assert.Equal("—", DocumentRenderer.NewDesignDates("June 27, 2026", silver with { SurveillanceEnabled = false }).Surveillance1);
        Assert.Equal(("", "", "", ""), DocumentRenderer.NewDesignDates("", silver));
        // 2026-12-18 (S7): rounds 3 to 5 follow the second line's date with their numbers (Admin's first 20, every 20, 4 rounds).
        Assert.Equal("27/02/2030  |  3: 27/10/2031  |  4: 27/06/2033",
            DocumentRenderer.NewDesignDates("June 27, 2026", silver with { SurveillanceCount = 4, SurveillanceIntervalMonths = 20 }).Surveillance2);
        Assert.Equal(("Manufacturing", "Service", ""), (DocumentRenderer.CategoryText("Manufacturing"), DocumentRenderer.CategoryText("Services"), DocumentRenderer.CategoryText(null)));
    }

    [Fact]
    public void The_validity_texts_follow_the_admins_validity_and_surveillance_count()
    {
        Assert.Equal("Three (3) years from the date of issue", DocumentLevels.ValidityText(36, withFigure: true));
        Assert.Equal("Three years from the date of issue", DocumentLevels.ValidityText(36));
        Assert.Equal("This certificate is valid for three (3) years from the date of issue and is subject to two (2) surveillance audits "
            + "during this period. Continued validity depends on the successful completion of both surveillance audits.", DocumentLevels.ValidityNote(36, 2));
        Assert.Equal("This certificate is valid for three (3) years from the date of issue and is subject to one (1) surveillance audit "
            + "during this period. Continued validity depends on the successful completion of the surveillance audit.", DocumentLevels.ValidityNote(36, 1));
        Assert.Equal("This certificate is valid for 18 months from the date of issue.", DocumentLevels.ValidityNote(18, 0));
        Assert.Contains("five (5) years", DocumentLevels.ValidityNote(60, 3));
        Assert.Contains("all the surveillance audits", DocumentLevels.ValidityNote(60, 3));

        var bronze = new CertificationLevel("Bronze", "Bronze", 10, null, null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null,
            SurveillanceCount: 1);
        Assert.Equal(1, DocumentRenderer.SurveillanceCount("Bronze", bronze));
        Assert.Equal(0, DocumentRenderer.SurveillanceCount("Bronze", bronze with { SurveillanceEnabled = false }));
        Assert.Equal((1, 2), (DocumentRenderer.SurveillanceCount("Bronze", null), DocumentRenderer.SurveillanceCount("Gold", null)));
    }

    /// <summary>
    /// 2026-12-17: each level's certificate as a picture (ZED_CERT_PREVIEW = a folder: written there as certificate-{level}.png),
    /// with the level's validity and surveillance as the Admin's defaults (36 months; Bronze one surveillance, the others two).
    /// </summary>
    [Theory]
    [InlineData("Bronze", 1)]
    [InlineData("Silver", 2)]
    [InlineData("Gold", 2)]
    [InlineData("ZEDX", 2)]
    public void Each_level_draws_on_its_own_background(string level, int surveillances)
    {
        var settings = new CertificationLevel(level, level, 10, null, null, null, true, level == "Bronze" ? "Desktop" : "Site", 36, true, 15,
            "{DDMMYYYY}_{ZEDNO}", null, null, null, SurveillanceCount: surveillances, SurveillanceIntervalMonths: 12);
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["EnterpriseName"] = "ACME PRECISION CASTINGS AND FORGINGS PRIVATE LIMITED",
            ["DaCertificateNo"] = "ZED-B-80312975", ["SaCertificateNo"] = "ZED-S-80312975", ["DateOfCertification"] = "December 17, 2026",
            ["Address"] = "Plot No. 4, Sector 7, Phase II, Industrial Area, Kanpur Nagar, Kanpur, Uttar Pradesh-208020",
            ["UdyogAadharNo"] = "UDYAM-UP-29-0003915", ["NicCode"] = "29 - Manufacture of motor vehicles, trailers and semi-trailers",
            ["AssessmentAgency"] = "Quality Assessors Private Limited", ["QrCodeSeqNo"] = "https://loginzed.msme.gov.in/Verify/SC/P115AB12",
        };
        var renderer = new DocumentRenderer(_host.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
            _host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PortalOptions>>(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var png = renderer.RenderNewDesignPng(level, row, atDesktop: level == "Bronze", settings,
            new DocumentRenderer.NewDesignData("Manufacturing", "https://zed.msme.gov.in/benefits"));
        Assert.NotNull(png);
        Assert.True(png!.Length > 100_000, $"{png.Length} bytes");
        if (Environment.GetEnvironmentVariable("ZED_CERT_PREVIEW") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, $"certificate-{level}.png"), png);
    }

    [Fact]
    public void The_benefits_link_is_the_admins_default_or_off()
    {
        var link = PortalLinks.Find(PortalLinks.CertificateBenefitsKey)!;
        var portal = new PortalOptions();
        Assert.Equal("https://zed.msme.gov.in/", PortalLinks.UrlOf(link, new Dictionary<string, string>(), portal));
        Assert.Equal("https://x.example.org/b", PortalLinks.UrlOf(link, new Dictionary<string, string> { ["Portal.CertificateBenefitsUrl"] = "https://x.example.org/b" }, portal));
        Assert.Null(PortalLinks.UrlOf(link, new Dictionary<string, string> { ["Portal.CertificateBenefitsEnabled"] = "0" }, portal));
    }
}
