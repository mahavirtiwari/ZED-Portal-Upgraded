using System.Xml.Linq;
using Zed.Main.MobileApi.Controllers.Consultancy;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-21 (zedv3: the consultant app's Owner Video Byte "Failed to submit data"): a per-path &lt;location&gt; block in an
/// application's web.config made IIS answer its own "404 - File or directory not found" on that path (SA/SubmitOwnerVideo,
/// api/msme/entry, FinancialAssistance, api/staff/expenditure/po), so those uploads never reached the application. Every
/// web.config keeps one &lt;location path="."&gt; whose request limit covers the largest upload of the application.
/// </summary>
public sealed class IisWebConfigTests
{
    [Theory]
    [InlineData("Zed.Main.Api", 150L * 1024 * 1024)]
    [InlineData("Zed.Consultancy.Api", 150L * 1024 * 1024)]
    [InlineData("Zed.Surveillance.Api", 150L * 1024 * 1024)]
    [InlineData("Zed.Main.MobileApi", ConsultancySAController.OwnerVideoRequestBytes)]
    public void One_location_for_the_whole_application_with_room_for_its_largest_upload(string project, long largestUpload)
    {
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "backend", "src", project, "web.config"));
        var locations = doc.Root!.Elements("location").ToList();
        var only = Assert.Single(locations);
        Assert.Equal(".", (string?)only.Attribute("path"));
        Assert.NotNull(only.Descendants("handlers").Elements("add").SingleOrDefault(e => (string?)e.Attribute("name") == "aspNetCore"));
        var limit = long.Parse((string)only.Descendants("requestLimits").Single().Attribute("maxAllowedContentLength")!);
        Assert.True(limit >= largestUpload, $"{project}: IIS allows {limit} bytes, the largest upload needs {largestUpload}.");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "backend", "src"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
