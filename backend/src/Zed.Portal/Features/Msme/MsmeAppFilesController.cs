using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Content;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// V4, for the ZED MSME app 2.0 (React Native): the documents of its My Documents and the pledge certificate,
/// <c>GET /Msme/AppDocument?path=…</c> with the app's sign-in token (<see cref="AppTokens.Header"/>).
/// <para>
/// GetMyDocuments answers the old site's addresses (<c>…/Certificates/{ZedId}/Pledge.pdf</c>, <c>…/Uploads/Documents/…</c>),
/// which V4 no longer serves as public files (<see cref="MsmeFilesController"/> serves them to the signed-in web user).
/// The app has no web sign-in, so here the ZED ID is the token's unit, and the token must be valid whatever the MSME
/// app's token mode (the store app never calls this). Otherwise the same rules as the web: only a path that
/// SP_MSME_GET_MY_DOCUMENTS lists for that ZED ID, the pledge certificate drawn now (<c>path=pledge</c> or its old path).
/// </para>
/// </summary>
public sealed partial class MsmeAppFilesController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    IDocumentAccessStore access,
    PledgeCertificateService pledges,
    AppTokens tokens,
    IPortalSettings settings,
    ILogger<MsmeAppFilesController> log) : LegacyMobileController
{
    public const string PledgePath = "pledge";
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    [HttpGet("/Msme/AppDocument")]
    public async Task<IActionResult> AppDocument(string? path, CancellationToken ct)
    {
        // 2026-11-14: a refused token says why, so the app signs out and a new sign-in works (MsmeAppToken).
        var (unit, check) = await MsmeAppToken.UnitAsync(Request, tokens, ct);
        if (unit is not { } zedId) return MsmeAppToken.Refused(this, check);

        // 2026-12-03: the Certification Requirements PDF of a level (Requirements/{level}.pdf, listed first among the guidelines
        // by GetMyDocuments): the Admin's upload for the unit's level and NIC sector, else drawn from the questionnaire.
        if (RequirementPdfs.LevelOfPath(path) is { } requirementsLevel) return await RequirementsPdfAsync(zedId, requirementsLevel, ct);

        var requested = string.Equals(path?.Trim(), PledgePath, StringComparison.OrdinalIgnoreCase) ? null : MsmeFilePaths.FromLegacy(path);
        if (requested is null && !string.Equals(path?.Trim(), PledgePath, StringComparison.OrdinalIgnoreCase)) return NotFound();

        if (requested is null || MsmeFilePaths.IsPledge(requested, zedId))
            return await pledges.LoadAsync(db, zedId, ct) is { } d ? PledgePdf.Result(this, pledges, d, inline: true) : NotFound();

        var documents = await MsmeMyDocuments.LoadAsync(db, zedId, ct);
        await MsmeMyDocuments.AddV4LevelsAsync(db, documents, zedId, ct);
        var sets = MsmeGuidelines.ForMsme(documents, await access.AllAsync(ct));
        var entry = MsmeMyDocuments.Files(sets, zedId).FirstOrDefault(f => string.Equals(f.RelativePath, requested, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return NotFound();

        var fullPath = MsmeFilePaths.Find(MsmeFilePaths.Root(env, portal.Value), entry.RelativePath);
        if (fullPath is null)
        {
            log.LogInformation("Listed document {Path} for {ZedId} (app) is missing from storage", entry.RelativePath, zedId);
            return NotFound();
        }
        var fileName = Path.GetFileName(fullPath);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, ContentTypes.TryGetContentType(fileName, out var type) ? type : "application/octet-stream");
    }

    /// <summary>The paths the app asks about (its My Documents rows), at most <see cref="MaxChecked"/>.</summary>
    public sealed record DocumentsCheck(string[]? Paths);

    public const int MaxChecked = 100;

    /// <summary>
    /// 2026-12-15 (the user: "Why these documents are visible if it is not uploaded in backend?"): of the paths the app got from
    /// GetMyDocuments (the app's server cannot see the portal's storage), the ones <see cref="AppDocument"/> would not serve
    /// (not listed for the unit, or the file is not in storage), so the app leaves those rows out, as the web's My Documents
    /// lists such a file without a link. A link that is not a file (a guideline's video) is never reported; neither is the
    /// pledge (drawn) or a Certification Requirements PDF (drawn when no upload).
    /// </summary>
    [HttpPost("/Msme/AppDocumentsMissing")]
    public async Task<IActionResult> DocumentsMissing(DocumentsCheck? check, CancellationToken ct)
    {
        var (unit, refusal) = await MsmeAppToken.UnitAsync(Request, tokens, ct);
        if (unit is not { } zedId) return MsmeAppToken.Refused(this, refusal);
        var asked = (check?.Paths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.Ordinal).Take(MaxChecked).ToList();
        var missing = new List<string>();
        HashSet<string>? listed = null;
        var root = MsmeFilePaths.Root(env, portal.Value);
        foreach (var path in asked)
        {
            if (string.Equals(path, PledgePath, StringComparison.OrdinalIgnoreCase) || RequirementPdfs.LevelOfPath(path) is not null) continue;
            if (!IsFileLink(path)) continue;
            var requested = MsmeFilePaths.FromLegacy(path);
            if (requested is not null && MsmeFilePaths.IsPledge(requested, zedId)) continue;
            if (requested is null) { missing.Add(path); continue; }
            if (listed is null)
            {
                var documents = await MsmeMyDocuments.LoadAsync(db, zedId, ct);
                await MsmeMyDocuments.AddV4LevelsAsync(db, documents, zedId, ct);
                listed = MsmeMyDocuments.Files(MsmeGuidelines.ForMsme(documents, await access.AllAsync(ct)), zedId)
                    .Select(f => f.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            if (!listed.Contains(requested) || MsmeFilePaths.Find(root, requested) is null) missing.Add(path);
        }
        if (missing.Count > 0) log.LogInformation("App My Documents of {ZedId}: {Count} listed file(s) not available", zedId, missing.Count);
        return LegacyJson(new { status = "1", Missing = missing });
    }

    /// <summary>As the app (documents.ts FILE): a path ending in a file extension is a file; any other web address is a link it opens in the browser.</summary>
    private static bool IsFileLink(string path) =>
        FileLink().IsMatch(path.Split('?', '#')[0]) || !path.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    [System.Text.RegularExpressions.GeneratedRegex(@"\.(pdf|jpe?g|png|docx?|xlsx?|pptx?|csv|txt)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FileLink();

    private async Task<IActionResult> RequirementsPdfAsync(string zedId, string level, CancellationToken ct)
    {
        var known = await Zed.Portal.Features.CertLevels.CertificationLevels.FindAsync(db, level, log, ct);
        if (known is null) return NotFound();
        var unit = await Zed.Core.Forms.AppFormUnit.ForAsync(db, zedId, known.Code, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        var upload = RequirementPdfs.Pick(await RequirementPdfs.LoadAsync(settings, ct), known.Code, unit.NicSector);
        if (upload is not null && Staff.Questionnaire.RequirementPdfsController.FullPath(MsmeFilePaths.Root(env, portal.Value), upload) is { } full)
        {
            Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = Staff.Questionnaire.RequirementPdfsController.SafeName(upload.Title) + ".pdf" }.ToString();
            return PhysicalFile(full, "application/pdf");
        }
        if (upload is not null) log.LogWarning("Certification Requirements PDF {File} is missing from storage; drawing it for {ZedId}", upload.FileName, zedId);
        var questionnaire = ActivatorUtilities.CreateInstance<Staff.Questionnaire.QuestionnaireController>(HttpContext.RequestServices);
        questionnaire.ControllerContext = ControllerContext;
        if (await questionnaire.DesignedPdfAsync(known.Code, unit.NicSector, ct) is not { } pdf) return NotFound();
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = pdf.FileName }.ToString();
        return File(pdf.Bytes, "application/pdf");
    }
}
