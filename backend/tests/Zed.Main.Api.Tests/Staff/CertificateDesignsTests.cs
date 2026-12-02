using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-02 (the user: "provision to upload the design in admin login for all flow type"): a certificate design per level and
/// assessment flow, uploaded by the Admin on Administration → Certification Levels, for every level; a case is certified on the
/// design of its level and its own flow, else the level's own upload, else the bundled artwork.
/// </summary>
public sealed class CertificateDesignsTests : IDisposable
{
    private const string Url = "/api/staff/settings/levels";
    private readonly TestHost _host = new();

    private static readonly CertificationLevel[] Stored =
    [
        new("Bronze", "Bronze", 10, null, null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null),
        new("Silver", "Silver", 20, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, null),
        new("Gold", "Gold", 30, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, null),
        new("ZEDX", "ZED-X", 40, null, null, null, true, "Site", 36, true, 12, "ZEDX/{YYYY}/{ZEDNO}", null, null, null),
        new(AddedLevel.Code, "Titanium", 50, null, null, null, false, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, null),
    ];

    public CertificateDesignsTests()
    {
        DocumentsTestData.Register(_host);
        UsersMastersLogin.Setup(_host); // ADMIN1 the Admin (RoleId 1), AGENCY1 an agency
        _host.Sql.Queries[CertificationLevels.Sql] = _ => Stored.Cast<object>().ToList();
    }

    public void Dispose() => _host.Dispose();

    private static string Assets => CertificationLevelsController.DocumentAssets;

    private static (int Width, int Height) A4()
    {
        using var codec = SKCodec.Create(LevelArtwork.SizeReference(Assets, desktop: true));
        return (codec.Info.Width, codec.Info.Height);
    }

    private static byte[] Picture((int Width, int Height) size, SKColor colour, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(size.Width, size.Height);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(colour);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    private static MultipartFormDataContent Form(byte[] picture, string type = "image/png", string name = "design.png") => new()
    {
        { new ByteArrayContent(picture) { Headers = { ContentType = new MediaTypeHeaderValue(type) } }, "file", name },
    };

    private async Task<HttpClient> AdminAsync() => await UsersMastersLogin.SignInAsync(_host, "ADMIN1");

    [Fact]
    public void The_flows_are_the_systems_own_and_the_layout_is_todays()
    {
        Assert.Equal(["Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite"], LevelFlows.Flows);
        // Bronze, Silver and Gold keep their artwork's layout whatever the flow; the other levels follow the flow.
        foreach (var flow in LevelFlows.Flows)
        {
            Assert.True(LevelArtwork.LayoutDesktop(Assets, "Bronze", flow));
            Assert.False(LevelArtwork.LayoutDesktop(Assets, "Silver", flow));
            Assert.False(LevelArtwork.LayoutDesktop(Assets, "Gold", flow));
            Assert.Equal(flow == LevelFlows.Desktop, LevelArtwork.LayoutDesktop(Assets, "ZEDX", flow));
        }
        Assert.Equal("Uploads/Levels/Artwork/Gold_DesktopOnsite_certificate.png", LevelArtwork.FlowRelative("Gold", "DesktopOnsite", ".png"));
        Assert.Null(LevelArtwork.Flow("Hybrid"));
        Assert.Equal(LevelFlows.DesktopRemote, LevelArtwork.Flow("desktopremote"));
    }

    [Fact]
    public void The_design_comes_from_the_flow_then_the_level_then_the_bundled_artwork()
    {
        var root = _host.StorageRoot;
        void Write(string relative)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Picture((10, 10), SKColors.Red));
        }

        // Nothing uploaded: the bundled artwork (ZED-X: its site artwork for every flow, as before; Titanium: none).
        foreach (var flow in LevelFlows.Flows)
        {
            var bronze = LevelArtwork.Design(root, Assets, "Bronze", flow);
            Assert.Equal((LevelArtwork.FromBuiltIn, "DaBronze.jpg", true), (bronze.Source, Path.GetFileName(bronze.Path), bronze.Desktop));
            Assert.Equal("SaGold.jpg", Path.GetFileName(LevelArtwork.Design(root, Assets, "Gold", flow).Path));
            var zedx = LevelArtwork.Design(root, Assets, "ZEDX", flow);
            Assert.Equal((LevelArtwork.FromBuiltIn, "SaZEDX.jpg", false), (zedx.Source, Path.GetFileName(zedx.Path), zedx.Desktop));
            Assert.Equal(LevelArtwork.FromNone, LevelArtwork.Design(root, Assets, AddedLevel.Code, flow).Source);
        }

        // The level's own upload (V4 levels) comes before the bundled artwork, for every flow.
        Write($"Uploads/Levels/Artwork/{AddedLevel.Code}_certificate.png");
        Assert.All(LevelFlows.Flows, f => Assert.Equal(LevelArtwork.FromLevel, LevelArtwork.Design(root, Assets, AddedLevel.Code, f).Source));

        // A flow's design comes first, for that flow only; Bronze, Silver and Gold may have one too.
        Write($"Uploads/Levels/Artwork/{AddedLevel.Code}_Remote_certificate.jpg");
        Write("Uploads/Levels/Artwork/Bronze_DesktopOnsite_certificate.png");
        var remote = LevelArtwork.Design(root, Assets, AddedLevel.Code, LevelFlows.Remote);
        Assert.Equal((LevelArtwork.FromFlow, $"{AddedLevel.Code}_Remote_certificate.jpg", false), (remote.Source, Path.GetFileName(remote.Path), remote.Desktop));
        Assert.Equal(LevelArtwork.FromLevel, LevelArtwork.Design(root, Assets, AddedLevel.Code, LevelFlows.Onsite).Source);
        var bronzeOnsite = LevelArtwork.Design(root, Assets, "Bronze", LevelFlows.DesktopOnsite);
        Assert.Equal((LevelArtwork.FromFlow, true), (bronzeOnsite.Source, bronzeOnsite.Desktop));
        Assert.Equal(LevelArtwork.FromBuiltIn, LevelArtwork.Design(root, Assets, "Bronze", LevelFlows.Desktop).Source);
        Assert.True(LevelArtwork.HasFlowDesigns(root, "Bronze"));
        Assert.False(LevelArtwork.HasFlowDesigns(root, "Silver"));
        // A flow's design does not count as the level's own upload (the old per-level reading is unchanged).
        Assert.Null(LevelArtwork.Uploaded(root, "Bronze", LevelArtwork.Certificate));
    }

    [Fact]
    public async Task Every_level_takes_a_design_for_every_flow_and_use_built_in_removes_it()
    {
        var admin = await AdminAsync();
        foreach (var (code, flow) in new[] { ("Bronze", "Desktop"), ("Silver", "DesktopOnsite"), ("Gold", "Remote"), ("ZEDX", "Onsite"), (AddedLevel.Code, "DesktopRemote") })
        {
            var saved = await admin.PostAsync($"{Url}/{code}/designs/{flow}", Form(Picture(A4(), SKColors.Beige)));
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork", $"{code}_{flow}_certificate.png")));
        }

        var list = await admin.GetFromJsonAsync<JsonElement>($"{Url}/Silver/designs");
        Assert.Equal("Silver", list.GetProperty("code").GetString());
        Assert.Equal(2 * 1024 * 1024, list.GetProperty("maxBytes").GetInt64());
        var flows = list.GetProperty("flows").EnumerateArray().ToList();
        Assert.Equal(LevelFlows.Flows, flows.Select(f => f.GetProperty("flow").GetString()));
        var onsite = flows.Single(f => f.GetProperty("flow").GetString() == "DesktopOnsite");
        Assert.Equal("flow", onsite.GetProperty("source").GetString());
        Assert.Equal("site", onsite.GetProperty("layout").GetString());
        Assert.Equal((A4().Width, A4().Height), (onsite.GetProperty("width").GetInt32(), onsite.GetProperty("height").GetInt32()));
        Assert.NotEqual(JsonValueKind.Null, onsite.GetProperty("uploadedOn").ValueKind);
        Assert.True(onsite.GetProperty("current").GetBoolean()); // Silver's flow when none is stored: Desktop + Onsite
        Assert.All(flows.Where(f => f.GetProperty("flow").GetString() != "DesktopOnsite"), f => Assert.Equal("builtin", f.GetProperty("source").GetString()));

        // The design, its thumbnail and the file to download.
        var view = await admin.GetAsync($"{Url}/Silver/designs/DesktopOnsite");
        Assert.Equal("image/png", view.Content.Headers.ContentType?.MediaType);
        var thumb = await admin.GetByteArrayAsync($"{Url}/Silver/designs/DesktopOnsite?thumb=true");
        using (var codec = SKCodec.Create(new MemoryStream(thumb))) Assert.Equal(240, codec.Info.Width);
        var download = await admin.GetAsync($"{Url}/Silver/designs/Remote?download=true");
        Assert.Equal("image/jpeg", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Silver_Remote_built-in.jpg", download.Content.Headers.ContentDisposition?.FileNameStar ?? download.Content.Headers.ContentDisposition?.FileName);

        // Use built-in: the upload goes, the bundled artwork applies again.
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{Url}/Silver/designs/DesktopOnsite")).StatusCode);
        Assert.False(File.Exists(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork", "Silver_DesktopOnsite_certificate.png")));
        list = await admin.GetFromJsonAsync<JsonElement>($"{Url}/Silver/designs");
        Assert.All(list.GetProperty("flows").EnumerateArray(), f => Assert.Equal("builtin", f.GetProperty("source").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{Url}/Silver/designs/DesktopOnsite")).StatusCode); // already built-in

        // Titanium: removing the flow's design falls back on the level's own upload.
        File.WriteAllBytes(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork", $"{AddedLevel.Code}_certificate.png"), Picture(A4(), SKColors.White));
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{Url}/{AddedLevel.Code}/designs/DesktopRemote")).StatusCode);
        list = await admin.GetFromJsonAsync<JsonElement>($"{Url}/{AddedLevel.Code}/designs");
        Assert.Equal("level", list.GetProperty("flows").EnumerateArray().Single(f => f.GetProperty("flow").GetString() == "DesktopRemote").GetProperty("source").GetString());
    }

    [Fact]
    public async Task A_design_of_another_size_or_an_unknown_flow_is_refused()
    {
        var admin = await AdminAsync();
        var wrong = await admin.PostAsync($"{Url}/Gold/designs/DesktopOnsite", Form(Picture((1200, 1700), SKColors.Beige)));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var why = await wrong.ProblemTitle();
        Assert.Contains($"{A4().Width} x {A4().Height} pixels", why);
        Assert.Contains("1200 x 1700", why);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork")));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"{Url}/Gold/designs/Hybrid", Form(Picture(A4(), SKColors.Beige)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"{Url}/Gold/designs/Remote", Form([1, 2, 3, 4], "application/pdf", "design.pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Url}/Platinum/designs")).StatusCode);
        // A design that is not the right size is refused for the preview too.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"{Url}/Gold/designs/Remote/preview", Form(Picture((600, 600), SKColors.Beige)))).StatusCode);
    }

    [Fact]
    public async Task Only_the_admin_manages_the_designs()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.True((await agency.GetAsync($"{Url}/Gold/designs")).StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound);
        Assert.True((await agency.PostAsync($"{Url}/Gold/designs/Remote", Form(Picture(A4(), SKColors.Beige)))).StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork")));
    }

    [Fact]
    public async Task The_preview_draws_a_sample_certificate_on_the_picture_before_it_is_saved()
    {
        var admin = await AdminAsync();
        var sent = await admin.PostAsync($"{Url}/Gold/designs/Onsite/preview", Form(Picture(A4(), SKColors.LightYellow, SKEncodedImageFormat.Jpeg), "image/jpeg", "design.jpg"));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("image/png", sent.Content.Headers.ContentType?.MediaType);
        var png = await sent.Content.ReadAsByteArrayAsync();
        using (var bitmap = SKBitmap.Decode(png))
        {
            Assert.Equal(1241, bitmap.Width);
            Assert.Equal((int)Math.Round(A4().Height * (1241.0 / A4().Width)), bitmap.Height);
            // The sample's QR (black modules on its white square) is drawn on the design.
            Assert.Contains(Enumerable.Range(0, bitmap.Height / 4).SelectMany(y => Enumerable.Range(0, bitmap.Width / 4).Select(x => bitmap.GetPixel(x * 4, y * 4))),
                p => p.Red < 40 && p.Green < 40 && p.Blue < 40);
        }
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork"))); // nothing saved

        // Without a picture: the design in force (here the bundled Gold artwork).
        var current = await admin.GetAsync($"{Url}/Gold/designs/Onsite/preview");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal("image/png", current.Content.Headers.ContentType?.MediaType);
        // Titanium has no design at all yet.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Url}/{AddedLevel.Code}/designs/Onsite/preview")).StatusCode);

        var samples = Environment.GetEnvironmentVariable("ZED_DOC_SAMPLES");
        if (!string.IsNullOrEmpty(samples))
        {
            Directory.CreateDirectory(samples);
            await File.WriteAllBytesAsync(Path.Combine(samples, "Gold_Onsite_design_preview.png"), png);
        }
    }

    private async Task<DocumentFile> IssueAsync(string level)
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAssessmentDocuments>().IssueCertificateAsync(DocumentsTestData.Me, level, default);
    }

    private void Design(string level, string flow, SKColor colour)
    {
        var path = Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork", $"{level}_{flow}_certificate.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Picture(A4(), colour));
    }

    [Fact]
    public async Task A_certificate_is_drawn_on_the_design_of_its_level_and_its_own_flow()
    {
        // The Silver case was taken on Desktop + Remote (its stored flow, migration 0117).
        _host.Sql.Queries[CaseFlows.ReadSql] = _ => [new { AssessmentFlow = "DesktopRemote" }];
        var builtIn = await IssueAsync("Silver");
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CaseFlows.ReadSql); // no design uploaded: the flow is not read

        // A design for another flow of Silver, or for Gold's Desktop + Remote, leaves this case on the bundled artwork.
        Design("Silver", "Remote", SKColors.LightBlue);
        Design("Gold", "DesktopRemote", SKColors.LightGreen);
        var other = await IssueAsync("Silver");
        Assert.Contains(_host.Sql.Calls, c => c.Name == CaseFlows.ReadSql);
        Assert.Equal(builtIn.Content.Length, other.Content.Length);

        // Its own flow's design is used.
        Design("Silver", "DesktopRemote", SKColors.MistyRose);
        var own = await IssueAsync("Silver");
        Assert.NotEqual(builtIn.Content.Length, own.Content.Length);
        Assert.Equal($"Certificates/SA/{DocumentsTestData.Me}/Silver.pdf", own.RelativePath);

        // Use built-in: the bundled artwork again.
        File.Delete(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "Artwork", "Silver_DesktopRemote_certificate.png"));
        Assert.Equal(builtIn.Content.Length, (await IssueAsync("Silver")).Content.Length);
    }

    [Fact]
    public async Task A_case_without_a_stored_flow_takes_its_levels_flow_design()
    {
        // No flow stored on the Bronze case: Bronze's flow (Desktop only when none is stored).
        var builtIn = await IssueAsync("Bronze");
        Design("Bronze", "Desktop", SKColors.Lavender);
        var own = await IssueAsync("Bronze");
        Assert.NotEqual(builtIn.Content.Length, own.Content.Length);
        Assert.Equal($"Certificates/DA/{DocumentsTestData.Me}/Bronze.pdf", own.RelativePath);
    }
}
