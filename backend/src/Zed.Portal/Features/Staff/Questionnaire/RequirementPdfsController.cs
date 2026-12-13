using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Content;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Questionnaire;

/// <summary>
/// 2026-12-03: Admin → Masters → Parameters → Certification Requirements PDF (main portal; the ZED MSME app is main's). The
/// Admin uploads a PDF for one or more certification levels and NIC sectors (none = every sector); the app's "Open PDF" on
/// the Certification Requirements screen opens the newest upload for the unit's level and sector, else the PDF the portal
/// draws from the questionnaire (<see cref="QuestionnaireController.DesignedPdfAsync"/>). See <see cref="RequirementPdfs"/>.
/// </summary>
[Route("api/staff/requirement-pdfs")]
[PortalSystems(PortalSystem.Main)]
[StaffRoles(UserRole.Admin)]
public sealed class RequirementPdfsController(
    ISqlExecutor db,
    IPortalSettings settings,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<RequirementPdfsController> log) : StaffApiController
{
    private static readonly MasterUploads.FileType[] PdfOnly = [MasterUploads.DocumentTypes[0]];

    private string StorageRoot => Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));

    public sealed record PdfRow(string Id, string Title, string FileName, IReadOnlyList<string> Levels, IReadOnlyList<string> NicSectors,
        string? UploadedBy, DateTime UploadedOn, bool FileFound);

    [HttpGet]
    public async Task<IReadOnlyList<PdfRow>> List(CancellationToken ct) =>
        (await RequirementPdfs.LoadAsync(settings, ct))
            .Select(p => new PdfRow(p.Id, p.Title, p.FileName, p.Levels, p.NicSectors, p.UploadedBy, p.UploadedOn, FullPath(p) is not null)).ToList();

    /// <summary>Uploads a PDF (multipart: file, title, levels, nicSectors).</summary>
    [HttpPost]
    [RequestSizeLimit(RequirementPdfs.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequirementPdfs.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> Upload([FromForm] IFormFile? file, [FromForm] string? title, [FromForm] List<string>? levels,
        [FromForm] List<string>? nicSectors, CancellationToken ct)
    {
        var current = await RequirementPdfs.LoadAsync(settings, ct);
        if (current.Count >= RequirementPdfs.MaxUploads) return this.Problem400($"At most {RequirementPdfs.MaxUploads} PDFs: please remove an old one first.");
        var (values, problem) = await ValidateAsync(title, levels, nicSectors, ct);
        if (values is null) return this.Problem400(problem!);
        var (_, error) = await MasterUploads.CheckAsync(file, PdfOnly, RequirementPdfs.MaxBytes, ct);
        if (error is not null) return this.Problem400(error);

        var fileName = MasterUploads.NewFileName("Requirements", ".pdf");
        await MasterUploads.SaveAsync(file!, StorageRoot, RequirementPdfs.Folder, fileName, ct);
        var pdf = new RequirementPdf(RequirementPdfs.NewId(), values.Title, fileName, values.Levels, values.NicSectors, UserId, DateTime.Now);
        // 2026-12-13 (Admin audit follow-up): listed under a lock, the limit counted again there (two uploads at once).
        if (!await RequirementPdfs.AddAsync(settings, pdf, UserId, ct))
        {
            if (FullPath(pdf) is { } saved)
            {
                try { System.IO.File.Delete(saved); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning(ex, "Refused requirements PDF {File} could not be deleted", fileName); }
            }
            return this.Problem400($"At most {RequirementPdfs.MaxUploads} PDFs: please remove an old one first.");
        }
        log.LogInformation("Certification Requirements PDF {File} uploaded for {Levels} / {Sectors} by {Actor}", fileName,
            string.Join(",", pdf.Levels), pdf.NicSectors.Count == 0 ? "all sectors" : string.Join(",", pdf.NicSectors), UserId);
        return new MessageResponse("PDF uploaded.");
    }

    public sealed record UpdateRequest(string? Title, List<string>? Levels, List<string>? NicSectors);

    /// <summary>Changes an upload's title, levels and sectors (the file stays).</summary>
    [HttpPut("{id}")]
    public async Task<ActionResult<MessageResponse>> Update(string id, UpdateRequest req, CancellationToken ct)
    {
        var pdf = (await RequirementPdfs.LoadAsync(settings, ct)).FirstOrDefault(p => p.Id == id);
        if (pdf is null) return NotFound();
        var (values, problem) = await ValidateAsync(req.Title, req.Levels, req.NicSectors, ct);
        if (values is null) return this.Problem400(problem!);
        await RequirementPdfs.SaveAsync(settings, pdf with { Title = values.Title, Levels = values.Levels, NicSectors = values.NicSectors }, UserId, ct);
        log.LogInformation("Certification Requirements PDF {Id} changed to {Levels} / {Sectors} by {Actor}", id, string.Join(",", values.Levels),
            values.NicSectors.Count == 0 ? "all sectors" : string.Join(",", values.NicSectors), UserId);
        return new MessageResponse("PDF saved.");
    }

    /// <summary>Removes an upload from the list; the file is kept on the server (as the other Admin uploads).</summary>
    [HttpDelete("{id}")]
    public async Task<ActionResult<MessageResponse>> Remove(string id, CancellationToken ct)
    {
        var pdf = (await RequirementPdfs.LoadAsync(settings, ct)).FirstOrDefault(p => p.Id == id);
        if (pdf is null) return NotFound();
        await RequirementPdfs.RemoveAsync(settings, id, UserId, ct);
        log.LogInformation("Certification Requirements PDF {Id} ({File}) removed by {Actor}", id, pdf.FileName, UserId);
        return new MessageResponse("PDF removed. Units of its levels now get the next matching PDF, or the one drawn from the questionnaire.");
    }

    [HttpGet("{id}/file")]
    public async Task<ActionResult> FileOf(string id, CancellationToken ct)
    {
        var pdf = (await RequirementPdfs.LoadAsync(settings, ct)).FirstOrDefault(p => p.Id == id);
        if (pdf is null || FullPath(pdf) is not { } full) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = SafeName(pdf.Title) + ".pdf" }.ToString();
        return PhysicalFile(full, "application/pdf");
    }

    private string? FullPath(RequirementPdf pdf) => FullPath(StorageRoot, pdf);

    /// <summary>The upload's file on the server, or null when it is missing.</summary>
    internal static string? FullPath(string storageRoot, RequirementPdf pdf) =>
        MsmeFilePaths.Resolve(storageRoot, $"{RequirementPdfs.Folder}/{pdf.FileName}") is { } full && System.IO.File.Exists(full) ? full : null;

    internal static string SafeName(string title) => new string(title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_').ToArray()).Trim();

    private sealed record Values(string Title, List<string> Levels, List<string> NicSectors);

    private async Task<(Values? Values, string? Problem)> ValidateAsync(string? title, List<string>? levels, List<string>? nicSectors, CancellationToken ct)
    {
        if (!StaffUserRules.TryText(title, RequirementPdfs.MaxTitle, true, false, out var name))
            return (null, $"Please give the PDF a title (up to {RequirementPdfs.MaxTitle} characters).");
        var known = (await CertificationLevels.AllAsync(db, log, ct)).Select(l => l.Code).ToList();
        var chosen = (levels ?? []).Select(l => l?.Trim() ?? "").Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (chosen.Count == 0) return (null, "Please choose at least one certification level.");
        var canonical = new List<string>();
        foreach (var l in chosen)
        {
            if (known.FirstOrDefault(k => string.Equals(k, l, StringComparison.OrdinalIgnoreCase)) is not { } code) return (null, $"\"{l}\" is not a certification level.");
            canonical.Add(code);
        }
        var sectors = (nicSectors ?? []).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (sectors.Count > 0)
        {
            var codes = (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct))[0].Select(r => r.Text("SectorCode").Trim()).ToHashSet(StringComparer.Ordinal);
            if (sectors.FirstOrDefault(s => !codes.Contains(s)) is { } bad) return (null, $"\"{bad}\" is not a NIC sector.");
        }
        return (new Values(name!, canonical, sectors), null);
    }
}
