using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// 2026-12-02 (the user: "Please also keep provision to upload the design in admin login for all flow type"): Administration →
/// Certification Levels → a level's "Certificate designs" panel, on the main portal only (one Admin on main). One certificate
/// background per level and assessment flow (<see cref="LevelFlows.Flows"/>), for every level, Bronze, Silver, Gold and ZED-X
/// included, kept as files (<see cref="LevelArtwork.FlowRelative"/>; no database change). A case is certified on the design of
/// its level and its own flow, else the level's own upload, else the bundled artwork (<see cref="LevelArtwork.Design"/>). The
/// texts are placed in pixels, so a design must have the size of the bundled background of its layout
/// (<see cref="LevelArtwork.SizeReference"/>). Uploads and removals are logged (the levels keep no history table).
/// </summary>
public sealed partial class CertificationLevelsController
{
    /// <param name="Flow">The flow's code (<see cref="LevelFlows.Flows"/>).</param>
    /// <param name="Source">Where the design in force comes from: flow, level, builtin, none (<see cref="LevelArtwork.FromFlow"/>).</param>
    /// <param name="Layout">"desktop" (DaCertification.json) or "site" (SaCertification.json).</param>
    /// <param name="Width">The pixel size a design of the flow must have.</param>
    /// <param name="UploadedOn">When the flow's own design was uploaded (null when none).</param>
    /// <param name="Current">The level's flow today (new applications take it).</param>
    public sealed record DesignItem(string Flow, string Source, string Layout, int Width, int Height, DateTime? UploadedOn, bool Current)
    {
        /// <summary>2026-12-18: an old design uploaded for the flow is kept on disk but not used (not in the new design's size).</summary>
        public DateTime? IgnoredUploadOn { get; init; }
    }

    public sealed record DesignsResponse(string Code, string Name, long MaxBytes, IReadOnlyList<DesignItem> Flows);

    private bool OnMain => host.System == PortalSystem.Main;

    [HttpGet("{code}/designs")]
    public async Task<ActionResult<DesignsResponse>> Designs(string code, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        var root = MsmeFilePaths.Root(env, portal.Value);
        var current = await LevelFlows.FlowAsync(db, level.Code, log, ct);
        var items = LevelFlows.Flows.Select(flow =>
        {
            var design = LevelArtwork.Design(root, DocumentAssets, level.Code, flow);
            // 2026-12-18 (the user: Admin still showed the old templates): Bronze, Silver, Gold and ZED-X show and take the new design.
            var size = ImageSize(LevelArtwork.SizeReferenceFor(DocumentAssets, level.Code, flow)) ?? (0, 0);
            DateTime? uploadedOn = design.Source == LevelArtwork.FromFlow ? System.IO.File.GetLastWriteTimeUtc(design.Path!) : null;
            var layout = design.NewLayout ? "zed" : design.Desktop ? "desktop" : "site";
            return new DesignItem(flow, design.Source, layout, size.Width, size.Height, uploadedOn, flow == current)
            {
                IgnoredUploadOn = design.IgnoredUpload is { } old ? System.IO.File.GetLastWriteTimeUtc(old) : null,
            };
        }).ToList();
        return new DesignsResponse(level.Code, level.Name, ArtworkMaxBytes, items);
    }

    /// <summary>The design in force for the flow: the picture (view), a small PNG (<paramref name="thumb"/>) or the file (<paramref name="download"/>).</summary>
    [HttpGet("{code}/designs/{flow}")]
    public async Task<IActionResult> Design(string code, string flow, [FromQuery] bool thumb, [FromQuery] bool download, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        if (LevelArtwork.Flow(flow) is not { } f) return this.Problem400("Please choose an assessment flow.");
        var design = LevelArtwork.Design(MsmeFilePaths.Root(env, portal.Value), DocumentAssets, level.Code, f);
        if (design.Path is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        if (thumb && Thumbnail(design.Path) is { } small) return File(small, "image/png");
        var png = design.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        var type = png ? "image/png" : "image/jpeg";
        if (!download) return PhysicalFile(design.Path, type);
        var name = $"{level.Code}_{f}_{(design.Source == LevelArtwork.FromFlow ? "certificate" : "built-in")}{(png ? ".png" : ".jpg")}";
        return PhysicalFile(design.Path, type, name);
    }

    /// <summary>Saves the flow's design (JPG or PNG, up to 2 MB, of the layout's pixel size).</summary>
    [HttpPost("{code}/designs/{flow}")]
    [RequestSizeLimit(ArtworkMaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ArtworkMaxBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> UploadDesign(string code, string flow, IFormFile? file, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        if (LevelArtwork.Flow(flow) is not { } f) return this.Problem400("Please choose an assessment flow.");
        var (content, extension, problem) = await DesignFileAsync(level, f, file, ct);
        if (problem is not null) return this.Problem400(problem);
        var root = MsmeFilePaths.Root(env, portal.Value);
        var full = MsmeFilePaths.Resolve(root, LevelArtwork.FlowRelative(level.Code, f, extension!)) ?? throw new InvalidOperationException("Invalid design path.");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await System.IO.File.WriteAllBytesAsync(temp, content!, ct);
        System.IO.File.Move(temp, full, overwrite: true);
        // The other picture type would be found first: remove it.
        foreach (var other in new[] { ".jpg", ".png" }.Where(e => e != extension))
            if (MsmeFilePaths.Resolve(root, LevelArtwork.FlowRelative(level.Code, f, other)) is { } old && System.IO.File.Exists(old)) System.IO.File.Delete(old);
        log.LogWarning("Certificate design of {Code} for the flow {Flow} uploaded by {Actor} ({Bytes} bytes)", level.Code, f, UserId, content!.Length);
        return new MessageResponse("Certificate design saved.");
    }

    /// <summary>"Use built-in": removes the flow's design; the level's own upload or the bundled artwork applies again.</summary>
    [HttpDelete("{code}/designs/{flow}")]
    public async Task<ActionResult<MessageResponse>> RemoveDesign(string code, string flow, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        if (LevelArtwork.Flow(flow) is not { } f) return this.Problem400("Please choose an assessment flow.");
        var root = MsmeFilePaths.Root(env, portal.Value);
        var removed = 0;
        foreach (var extension in new[] { ".jpg", ".png" })
            if (MsmeFilePaths.Resolve(root, LevelArtwork.FlowRelative(level.Code, f, extension)) is { } path && System.IO.File.Exists(path))
            {
                System.IO.File.Delete(path);
                removed++;
            }
        if (removed == 0) return new MessageResponse("This flow already uses the built-in design.");
        log.LogWarning("Certificate design of {Code} for the flow {Flow} removed by {Actor}: the built-in design applies", level.Code, f, UserId);
        return new MessageResponse("The built-in design applies again.");
    }

    /// <summary>A sample certificate (PNG) on the flow's design in force, so the Admin sees where the texts and the QR land.</summary>
    [HttpGet("{code}/designs/{flow}/preview")]
    public async Task<IActionResult> PreviewDesign(string code, string flow, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        if (LevelArtwork.Flow(flow) is not { } f) return this.Problem400("Please choose an assessment flow.");
        var design = LevelArtwork.Design(MsmeFilePaths.Root(env, portal.Value), DocumentAssets, level.Code, f);
        if (design.Path is null) return this.Problem400("There is no design for this flow yet. Please upload one.");
        return SamplePng(level, f, design.Path, design.Desktop);
    }

    /// <summary>A sample certificate (PNG) on the picture sent, before it is saved (checked as an upload; nothing is stored).</summary>
    [HttpPost("{code}/designs/{flow}/preview")]
    [RequestSizeLimit(ArtworkMaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ArtworkMaxBytes + 64 * 1024)]
    public async Task<IActionResult> PreviewUpload(string code, string flow, IFormFile? file, CancellationToken ct)
    {
        if (!OnMain || await StoredAsync(code, ct) is not { } level) return NotFound();
        if (LevelArtwork.Flow(flow) is not { } f) return this.Problem400("Please choose an assessment flow.");
        var (content, extension, problem) = await DesignFileAsync(level, f, file, ct);
        if (problem is not null) return this.Problem400(problem);
        var temp = Path.Combine(Path.GetTempPath(), "zed-design-" + Guid.NewGuid().ToString("N") + extension);
        try
        {
            await System.IO.File.WriteAllBytesAsync(temp, content!, ct);
            return SamplePng(level, f, temp, LevelArtwork.LayoutDesktop(DocumentAssets, level.Code, f));
        }
        finally
        {
            if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp);
        }
    }

    private FileContentResult SamplePng(CertificationLevel level, string flow, string designPath, bool desktop)
    {
        var png = new DocumentRenderer(env, portal, log).RenderSampleCertificate(level, designPath, desktop, atDesktop: flow == LevelFlows.Desktop);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(png, "image/png");
    }

    /// <summary>The picture of an upload and its extension, or why it is refused (type, 2 MB, pixel size of the flow's layout).</summary>
    private async Task<(byte[]? Content, string? Extension, string? Problem)> DesignFileAsync(CertificationLevel level, string flow, IFormFile? file, CancellationToken ct)
    {
        var (type, error) = await MasterUploads.CheckAsync(file, LogoTypes, ArtworkMaxBytes, ct);
        if (type is null) return (null, null, error);
        byte[] content;
        await using (var input = file!.OpenReadStream())
        using (var ms = new MemoryStream())
        {
            await input.CopyToAsync(ms, ct);
            content = ms.ToArray();
        }
        if (ImageSize(content) is not { } size) return (null, null, "The picture could not be read. Please upload a valid PNG or JPG file.");
        if (ImageSize(LevelArtwork.SizeReferenceFor(DocumentAssets, level.Code, flow)) is { } expected && expected != size)
            return (null, null, DesignSizeProblem(expected, size));
        return (content, type.Extension, null);
    }

    internal static string DesignSizeProblem((int Width, int Height) expected, (int Width, int Height) actual) =>
        $"The certificate design must be {expected.Width} x {expected.Height} pixels (A4 at 300 dpi, as the built-in certificate), " +
        $"so that the texts and the QR code land in their places; this picture is {actual.Width} x {actual.Height} pixels.";

    /// <summary>A PNG of the picture 240 pixels across (the panel's thumbnails); null when it cannot be read.</summary>
    private static byte[]? Thumbnail(string path)
    {
        using var image = SkiaSharp.SKImage.FromEncodedData(path);
        if (image is null) return null;
        const int width = 240;
        var height = Math.Max(1, (int)Math.Round(image.Height * (width / (double)image.Width)));
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, height));
        if (surface is null) return null;
        surface.Canvas.Clear(SkiaSharp.SKColors.White);
        surface.Canvas.DrawImage(image, SkiaSharp.SKRect.Create(width, height), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear));
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
