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
        Assert.Equal(("27/06/2026", "27/06/2028", "27/06/2030", "26/06/2031"), DocumentRenderer.NewDesignDates("June 27, 2026", silver));
        // One surveillance: the 2nd is a dash; no surveillance: both; nothing readable: all empty.
        Assert.Equal(("27/06/2026", "27/06/2028", "—", "26/06/2029"), DocumentRenderer.NewDesignDates("June 27, 2026", silver with { ValidityMonths = 36, SurveillanceCount = 1 }));
        Assert.Equal("—", DocumentRenderer.NewDesignDates("June 27, 2026", silver with { SurveillanceEnabled = false }).Surveillance1);
        Assert.Equal(("", "", "", ""), DocumentRenderer.NewDesignDates("", silver));
        Assert.Equal(("Manufacturing", "Service", ""), (DocumentRenderer.CategoryText("Manufacturing"), DocumentRenderer.CategoryText("Services"), DocumentRenderer.CategoryText(null)));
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
