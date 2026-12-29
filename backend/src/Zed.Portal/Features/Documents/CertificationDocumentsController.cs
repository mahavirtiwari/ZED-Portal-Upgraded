using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// The signed-in MSME's certificates and assessment reports ("Download Certificate" / "Download Report" on
/// Certification details). On the old site the certificate was a public static file
/// (<c>/Certificates/DA/{ZedId}/Bronze.pdf</c>) and the report a public page (<c>/SA/ReportSummary/{ZedId}</c>),
/// readable by anyone with a ZED ID (SECURITY-FINDINGS #18). Here the ZED ID comes from the sign-in cookie.
/// <para>
/// Surveillance certificates and reports ("{Level}Surveillance") and handholding milestone reports (<c>?milestone=n</c>)
/// were public pages of the ZEDCS_SURVEILLANCE and ZEDCS_CONSULTANCY applications
/// (<c>/surveillance/SA/ReportSummary/{ZedId}</c>, <c>/consultancy/SA/ReportSummary/{ZedId}?milestone=n</c>). Main
/// serves them to the owning MSME from those databases through read-only connections (<see cref="SystemDatabases"/>);
/// without the connection they answer 404.
/// </para>
/// </summary>
[Route("api/msme/certification-documents")]
public sealed class MsmeCertificationDocumentsController(
    ISqlExecutor db,
    IAssessmentDocuments documents,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ReportPages pages,
    ILogger<DocumentRenderer> log) : MsmeApiController
{
    /// <summary>
    /// GET api/msme/certification-documents/{Bronze|Silver|Gold}/certificate: the stored certificate, or a
    /// newly drawn one when the record is certified but the file is missing (as RegenerateCertificate did).
    /// {Level}Surveillance: the certificate the surveillance host stored, or drawn from ZED_SURVEILLANCE when the
    /// surveillance record is certified and the file is missing.
    /// 2026-12-29 (the user: "whatever the current certificate, it will be available only"): only the unit's current certificate
    /// (<see cref="CurrentCertificates"/>); a lower level's, or one a renewal or a surveillance replaced, is not served any more.
    /// A level's address gives its current certificate, the surveillance's when that is the newest.
    /// </summary>
    [HttpGet("{certification}/certificate")]
    public async Task<IActionResult> Certificate(string certification, CancellationToken ct)
    {
        var renderer = new DocumentRenderer(env, portal, log);
        var askedSurveillance = DocumentLevels.SurveillanceLevel(certification);
        if ((askedSurveillance ?? DocumentLevels.Level(certification)) is not { } asked) return this.Problem400("Invalid certification.");
        var current = await CurrentCertificates.FindAsync(db, ZedId, log, ct);
        if (current is not null && (!string.Equals(current.Level, asked, StringComparison.OrdinalIgnoreCase) || (askedSurveillance is not null && !current.Surveillance)))
            return Problem(title: "This certificate was replaced by a newer one. Your current certificate is in My Documents.", statusCode: StatusCodes.Status404NotFound);

        if ((askedSurveillance ?? (current is { Surveillance: true } ? asked : null)) is { } surveillanceLevel)
        {
            // 2026-12-18 (Admin review): the stored certificate is in its round's route folder (desktop / visit, not the level's
            // name): the certified round's, else whichever was stored (the visit's first).
            var surveillanceDb = SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Surveillance);
            var surveillanceRecord = surveillanceDb is null ? null : await AssessmentRecords.CertificationAsync(surveillanceDb, ZedId, surveillanceLevel, ct);
            bool[] routes = surveillanceRecord is { IsCertified: true } ? [DocumentRenderer.SurveillanceAtDesktop(surveillanceRecord)] : [false, true];
            foreach (var atDesktop in routes)
                if (renderer.Storage.Find(DocumentLevels.SurveillanceCertificatePath(ZedId, surveillanceLevel, atDesktop)) is { } path)
                    return DocumentResults.PhysicalFile(this, path);
            if (surveillanceDb is null || surveillanceRecord is null || !surveillanceRecord.IsCertified) return NotFound();
            return await CertificationDownloads.PdfAsync(this, () => renderer.IssueSurveillanceCertificateAsync(surveillanceDb, ZedId, surveillanceLevel, ct));
        }

        // While the level is renewed its certificate is the record kept aside: its stored file (a new one is drawn for the live record only).
        if (current is not null && !string.Equals(current.RecordId, ZedId, StringComparison.OrdinalIgnoreCase))
            return renderer.Storage.Find(current.Path(ZedId)) is { } kept ? DocumentResults.PhysicalFile(this, kept) : NotFound();
        var record = await AssessmentRecords.CertificationAsync(db, ZedId, asked, ct);
        return await CertificationDownloads.CertificateAsync(this, renderer.Storage, documents, record, ZedId, asked, ct);
    }

    /// <summary>
    /// GET api/msme/certification-documents/{Bronze|Silver|Gold}/report[?record=ZEDMSME000123_D_45]: the
    /// assessment report of the MSME's certified record, or of one of its rejected records (the rejection
    /// e-mail links to it). Drawn from the current data each time, as the old page was.
    /// {Level}Surveillance/report: the surveillance report (ZED_SURVEILLANCE), same rules.
    /// {Silver|Gold}/report?milestone=1..3: the handholding milestone report (ZED_CONSULTANT).
    /// </summary>
    [HttpGet("{certification}/report")]
    public async Task<IActionResult> Report(string certification, string? record, int? milestone, CancellationToken ct)
    {
        var surveillanceLevel = DocumentLevels.SurveillanceLevel(certification);
        if ((surveillanceLevel ?? DocumentLevels.Level(certification)) is not { } level) return this.Problem400("Invalid certification.");
        var renderer = new DocumentRenderer(env, portal, log, forms: HttpContext.RequestServices.GetService<Zed.Core.Forms.AppForms>());

        if (milestone is not null)
        {
            if (surveillanceLevel is not null || level == "Bronze" || milestone is < 1 or > DocumentLevels.Milestones || !string.IsNullOrEmpty(record))
                return this.Problem400("Invalid milestone.");
            if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return NotFound();
            var milestoneRecord = await AssessmentRecords.CertificationAsync(consultancyDb, ZedId, level, ct);
            return await MilestoneDownloads.ReportAsync(this, renderer, consultancyDb, milestoneRecord, ZedId, level, milestone.Value, preview: false, ct);
        }

        var recordId = string.IsNullOrEmpty(record) ? ZedId : record;
        // Another MSME's record answers 404 like a missing one.
        if (!AssessmentInput.IsId(recordId) ||
            !string.Equals(AssessmentInput.BaseZedId(recordId), ZedId, StringComparison.OrdinalIgnoreCase))
            return NotFound();

        if (surveillanceLevel is not null)
        {
            if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Surveillance) is not { } surveillanceDb) return NotFound();
            var surveillanceRow = await AssessmentRecords.CertificationAsync(surveillanceDb, recordId, level, ct);
            if (!CertificationDownloads.HasReport(level, surveillanceRow)) return NotFound();
            return await CertificationDownloads.PdfAsync(this, () => renderer.RenderSurveillanceReportAsync(surveillanceDb, recordId, level, ct));
        }

        var row = await AssessmentRecords.CertificationAsync(db, recordId, level, ct);
        return await CertificationDownloads.ReportAsync(this, documents, row, recordId, level, ct);
    }

    /// <summary>
    /// GET api/msme/certification-documents/{certification}/report/page[?record=…|?milestone=n] (2026-11-15): the same report
    /// as page data (<see cref="ReportPageView"/>, the portal's /msme/report/... page), under the same rules as
    /// <see cref="Report"/>. An earlier milestone stored as a PDF answers only the address of that file.
    /// </summary>
    [HttpGet("{certification}/report/page")]
    public async Task<ActionResult<ReportPageView>> ReportPage(string certification, string? record, int? milestone, int? round, CancellationToken ct)
    {
        var surveillanceLevel = DocumentLevels.SurveillanceLevel(certification);
        if ((surveillanceLevel ?? DocumentLevels.Level(certification)) is not { } level) return this.Problem400("Invalid certification.");

        if (milestone is not null)
        {
            if (surveillanceLevel is not null || level == "Bronze" || milestone is < 1 or > DocumentLevels.Milestones || !string.IsNullOrEmpty(record))
                return this.Problem400("Invalid milestone.");
            if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return NotFound();
            // 2026-12-17: ?round=n, an earlier round of the level kept aside under its label (HandholdingRounds).
            if (round is < 0 or > 99) return this.Problem400("Invalid round.");
            var stored = Zed.Core.Handholding.HandholdingRounds.Stored(level, round);
            var milestoneRecord = await AssessmentRecords.CertificationAsync(consultancyDb, ZedId, stored, ct);
            return await ReportPageAccess.MilestoneAsync(this, pages, new DocumentStorage(env, portal), consultancyDb, milestoneRecord, ZedId, stored,
                milestone.Value, staff: false, $"/api/msme/certification-documents/{level}/report?milestone={milestone.Value}", ct);
        }

        var recordId = string.IsNullOrEmpty(record) ? ZedId : record;
        if (!AssessmentInput.IsId(recordId) ||
            !string.Equals(AssessmentInput.BaseZedId(recordId), ZedId, StringComparison.OrdinalIgnoreCase))
            return NotFound();

        if (surveillanceLevel is not null)
        {
            if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Surveillance) is not { } surveillanceDb) return NotFound();
            var surveillanceRow = await AssessmentRecords.CertificationAsync(surveillanceDb, recordId, level, ct);
            return await ReportPageAccess.AssessmentAsync(this, pages, surveillanceDb, surveillanceRow, recordId, level, surveillance: true, staff: false, ct);
        }

        var row = await AssessmentRecords.CertificationAsync(db, recordId, level, ct);
        return await ReportPageAccess.AssessmentAsync(this, pages, db, row, recordId, level, surveillance: false, staff: false, ct);
    }
}

/// <summary>
/// Certificates and reports for staff, with the visibility rule of the desktop-assessment review page
/// (<see cref="CertificationRecord.CanView"/>: master admin, super admin, ministry, citizen feedback and QC
/// see every record; an agency its allotted records; an assessor the records it assessed). Replaces the
/// public links of Assessment/Completed ("Download Pledge Certificate / Certificate / Report").
/// </summary>
[Route("api/staff/certification-documents/{zedId}")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC)]
public sealed class StaffCertificationDocumentsController(
    ISqlExecutor db,
    IAssessmentDocuments documents,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    PledgeCertificateService pledges,
    ReportPages pages) : StaffApiController
{
    [HttpGet("{certification}/certificate")]
    public async Task<IActionResult> Certificate(string zedId, string certification, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(certification) is not { } level) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();
        return await CertificationDownloads.CertificateAsync(this, new DocumentStorage(env, portal), documents, record, zedId, level, ct);
    }

    /// <summary>Report of a certified record or of a rejected one (zedId may be the rejected copy, ZEDMSME000123_D_45).</summary>
    [HttpGet("{certification}/report")]
    public async Task<IActionResult> Report(string zedId, string certification, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(certification) is not { } level) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();
        return await CertificationDownloads.ReportAsync(this, documents, record, zedId, level, ct);
    }

    /// <summary>
    /// The report as page data (/staff/report/assessment/{level}/{zedId}), 2026-11-15. Staff may also open it while it waits
    /// for review before the final submit (status 15): a draft, marked DRAFT.
    /// </summary>
    [HttpGet("{certification}/report/page")]
    public async Task<ActionResult<ReportPageView>> ReportPage(string zedId, string certification, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(certification) is not { } level) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();
        return await ReportPageAccess.AssessmentAsync(this, pages, db, record, zedId, level, surveillance: false, staff: true, ct);
    }

    /// <summary>
    /// The MSME's pledge certificate PDF, for users who may see at least one of its certification records. V4: drawn now
    /// from the registration (not stored); <paramref name="inline"/> opens it in the browser instead of downloading it.
    /// </summary>
    [HttpGet("pledge-certificate")]
    public async Task<IActionResult> Pledge(string zedId, bool inline, CancellationToken ct)
    {
        if (!PledgeId(zedId)) return this.Problem400("Invalid request.");
        return await VisiblePledgeAsync(zedId, ct) is { } d ? PledgePdf.Result(this, pledges, d, inline) : NotFound();
    }

    /// <summary>The same certificate as page data, for /staff/pledge-certificate/{zedId}.</summary>
    [HttpGet("pledge-certificate/view")]
    public async Task<ActionResult<PledgeCertificateView>> PledgeView(string zedId, CancellationToken ct)
    {
        if (!PledgeId(zedId)) return this.Problem400("Invalid request.");
        return await VisiblePledgeAsync(zedId, ct) is { } d ? pledges.View(d) : NotFound();
    }

    /// <summary>A plain ZED ID (not a rejected copy, ZEDMSME000123_D_45).</summary>
    private static bool PledgeId(string zedId) => AssessmentInput.IsId(zedId) && !zedId.Contains('_');

    private async Task<PledgeCertificateData?> VisiblePledgeAsync(string zedId, CancellationToken ct)
    {
        var user = CurrentUser;
        var visible = false;
        foreach (var level in AssessmentInput.Levels)
        {
            if (await AssessmentRecords.CertificationAsync(db, zedId, level, ct) is { } r && r.CanView(user)) { visible = true; break; }
        }
        return visible ? await pledges.LoadAsync(db, zedId, ct) : null;
    }
}

/// <summary>
/// Port of MonitoringController.RegenerateCertificate (a maintenance address, not in any menu): draws the
/// missing certificates of SP_GET_RE_GENERATE_CERTIFICATE_LIST (Bronze records certified since the
/// cut-over date without a CertificateGenerationStatus row). The old GET action was open to any signed-in
/// user; here it is a master-admin POST.
/// </summary>
[Route("api/staff/certification-documents")]
[StaffRoles(UserRole.MasterAdmin)]
public sealed class StaffCertificateRegenerationController(
    ISqlExecutor db,
    IAssessmentDocuments documents,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<StaffCertificateRegenerationController> log) : StaffApiController
{
    public sealed record RegenerateResponse(IReadOnlyList<string> Generated, IReadOnlyList<string> Failed);

    [HttpPost("regenerate")]
    public async Task<RegenerateResponse> Regenerate(CancellationToken ct)
    {
        var storage = new DocumentStorage(env, portal);
        var list = await db.QueryProcMultipleAsync("SP_GET_RE_GENERATE_CERTIFICATE_LIST",
            new { UserId, RoleId = RoleId.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct);
        var generated = new List<string>();
        var failed = new List<string>();
        foreach (var row in list[0].Take(200))
        {
            var zedId = row.Text("ZedId");
            if (!AssessmentInput.IsId(zedId) || DocumentLevels.Level(row.Text("Certification")) is not { } level) continue;
            if (DocumentLevels.CertificatePaths(zedId, level).Any(p => storage.Find(p) is not null)) continue;
            try
            {
                await documents.IssueCertificateAsync(zedId, level, ct);
                generated.Add($"{zedId}_{level}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Regeneration of {ZedId} {Level} failed", zedId, level);
                failed.Add($"{zedId}_{level}");
            }
        }
        return new RegenerateResponse(generated, failed);
    }
}

/// <summary>
/// Staff downloads on the surveillance and consultancy hosts, with the same roles and visibility rule as main's
/// <see cref="StaffCertificationDocumentsController"/> (the record of the host's own database).
/// <list type="bullet">
/// <item>Surveillance: GET .../{Level}/certificate (the stored surveillance certificate, drawn when missing) and
/// .../{Level}/report (the surveillance report), for certified records and rejected copies.</item>
/// <item>Consultancy: GET .../{Silver|Gold}/report?milestone=1..3 (default: the current milestone), the handholding
/// milestone report the milestone review page links to; also while the milestone waits for the CO's review (status 15,
/// not stored then). Milestones have no certificate.</item>
/// </list>
/// </summary>
[Route("api/staff/certification-documents/{zedId}")]
[PortalSystems(PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC)]
public sealed class StaffSystemDocumentsController(
    ISqlExecutor db,
    PortalHost host,
    IAssessmentDocuments documents,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ReportPages pages,
    ILogger<DocumentRenderer> log) : StaffApiController
{
    [HttpGet("{certification}/certificate")]
    public async Task<IActionResult> Certificate(string zedId, string certification, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || Level(certification) is not { } level) return this.Problem400("Invalid request.");
        if (host.System != PortalSystem.Surveillance) return NotFound();
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser) || !record.IsCertified) return NotFound();
        var storage = new DocumentStorage(env, portal);
        if (storage.Find(DocumentLevels.SurveillanceCertificatePath(zedId, level, DocumentRenderer.SurveillanceAtDesktop(record))) is { } path)
            return DocumentResults.PhysicalFile(this, path);
        return await CertificationDownloads.PdfAsync(this, () => documents.IssueCertificateAsync(zedId, level, ct));
    }

    [HttpGet("{certification}/report")]
    public async Task<IActionResult> Report(string zedId, string certification, int? milestone, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || Level(certification) is not { } level) return this.Problem400("Invalid request.");
        if (host.System == PortalSystem.Surveillance)
        {
            if (milestone is not null) return this.Problem400("Invalid request.");
            var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
            if (record is null || !record.CanView(CurrentUser)) return NotFound();
            return await CertificationDownloads.ReportAsync(this, documents, record, zedId, level, ct);
        }

        if (level == "Bronze" || milestone is < 1 or > DocumentLevels.Milestones) return this.Problem400("Invalid milestone.");
        var unit = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (unit is null || !unit.CanView(CurrentUser)) return NotFound();
        return await MilestoneDownloads.ReportAsync(this, new DocumentRenderer(env, portal, log), db, unit, zedId, level,
            milestone ?? unit.Nc, preview: true, ct);
    }

    /// <summary>
    /// The report as page data (2026-11-15): surveillance /staff/report/surveillance/{level}/{zedId}; consultancy
    /// /staff/report/milestone/{level}/{zedId}?milestone=n (an earlier milestone stored as a PDF answers that file's address).
    /// Staff may open the current one while it waits for review (status 15): a draft, marked DRAFT.
    /// </summary>
    [HttpGet("{certification}/report/page")]
    public async Task<ActionResult<ReportPageView>> ReportPage(string zedId, string certification, int? milestone, int? round, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || Level(certification) is not { } level || round is < 0 or > 99) return this.Problem400("Invalid request.");
        if (host.System == PortalSystem.Surveillance)
        {
            if (milestone is not null) return this.Problem400("Invalid request.");
            var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
            if (record is null || !record.CanView(CurrentUser)) return NotFound();
            return await ReportPageAccess.AssessmentAsync(this, pages, db, record, zedId, level, surveillance: true, staff: true, ct);
        }

        if (level == "Bronze" || milestone is < 1 or > DocumentLevels.Milestones) return this.Problem400("Invalid milestone.");
        // 2026-12-17: ?round=n, an earlier round of the level kept aside under its label (HandholdingRounds).
        var stored = Zed.Core.Handholding.HandholdingRounds.Stored(level, round);
        var unit = await AssessmentRecords.CertificationAsync(db, zedId, stored, ct);
        if (unit is null || !unit.CanView(CurrentUser)) return NotFound();
        var number = milestone ?? unit.Nc;
        return await ReportPageAccess.MilestoneAsync(this, pages, new DocumentStorage(env, portal), db, unit, zedId, stored, number, staff: true,
            $"/api/staff/certification-documents/{Uri.EscapeDataString(zedId)}/{level}/report?milestone={number}", ct);
    }

    /// <summary>"Gold", or "GoldSurveillance" as main names it.</summary>
    private static string? Level(string certification) =>
        DocumentLevels.Level(certification) ?? DocumentLevels.SurveillanceLevel(certification);
}

internal static class CertificationDownloads
{
    public static async Task<IActionResult> CertificateAsync(ControllerBase c, DocumentStorage storage, IAssessmentDocuments documents,
        CertificationRecord? record, string zedId, string level, CancellationToken ct)
    {
        // 2026-11-15: certified and where (desktop or after a visit) from the record, whatever the level's flow is now.
        if (record is null || !record.IsCertified) return c.NotFound();
        if (storage.Find(DocumentLevels.CertificatePath(zedId, level, record.CertifiedAtDesktop)) is { } path) return DocumentResults.PhysicalFile(c, path);
        return await PdfAsync(c, () => documents.IssueCertificateAsync(zedId, level, ct));
    }

    /// <summary>A certified record, or a rejected one (the rejection e-mail links to its report).</summary>
    public static bool HasReport(string level, CertificationRecord? record) =>
        record is not null &&
        (record.IsCertified || record.CertificationStatus == DocumentLevels.Rejected);

    public static async Task<IActionResult> ReportAsync(ControllerBase c, IAssessmentDocuments documents,
        CertificationRecord? record, string zedId, string level, CancellationToken ct)
    {
        if (!HasReport(level, record)) return c.NotFound();
        return await PdfAsync(c, () => documents.RenderReportAsync(zedId, level, ct));
    }

    /// <summary>Sends a generated document under its legacy file name; 404 when it cannot be produced.</summary>
    public static async Task<IActionResult> PdfAsync(ControllerBase c, Func<Task<DocumentFile>> generate)
    {
        try
        {
            var file = await generate();
            return DocumentResults.Pdf(c, file.Content, Path.GetFileName(file.RelativePath));
        }
        catch (DocumentNotAvailableException)
        {
            return c.NotFound();
        }
    }
}

/// <summary>
/// Handholding milestone reports (ZED_CONSULTANT). MsmeCertifications keeps one row per unit and level whose NcCount is
/// the current milestone, and SP_REPORT_GET_DETAILS only answers for that milestone (C.NcCount = @NcCount); earlier
/// milestones exist only as the files stored when they were completed (GenerateSaRepory), so they are served from storage.
/// The current milestone is drawn from the data once the CO completed it (16), the MSME accepted it (100) or it was
/// rejected (99), and stored under its legacy name; staff may also preview it while it waits for review (15).
/// </summary>
internal static class MilestoneDownloads
{
    /// <summary>MsmeCertifications.CertificationStatus after the consultant's final submit (CO review pending).</summary>
    private const int Submitted = 15;

    public static async Task<IActionResult> ReportAsync(ControllerBase c, DocumentRenderer renderer, ISqlExecutor consultancyDb,
        CertificationRecord? record, string zedId, string level, int milestone, bool preview, CancellationToken ct)
    {
        if (record is null || milestone < 1 || milestone > record.Nc) return c.NotFound();
        if (milestone < record.Nc)
        {
            return renderer.Storage.Find(DocumentLevels.MilestoneReportPath(zedId, level, milestone, rejected: false)) is { } stored
                ? DocumentResults.PhysicalFile(c, stored)
                : c.NotFound();
        }

        var final = DocumentLevels.IsMilestoneCompleted(record.CertificationStatus) || record.CertificationStatus == DocumentLevels.Rejected;
        if (!final && !(preview && record.CertificationStatus == Submitted)) return c.NotFound();
        return await CertificationDownloads.PdfAsync(c, () => renderer.RenderMilestoneReportAsync(consultancyDb, zedId, level, milestone, save: false, ct));
    }
}

/// <summary>
/// Who may open a report page (2026-11-15), as the PDF downloads: a certified record or a rejected copy; a handholding
/// milestone once completed, accepted or rejected (an earlier one: the PDF stored when it was completed, else drawn from its
/// own rows). Staff (<paramref name="staff"/>) may also open the current one as a draft, as before, only while it waits for
/// review before the final submit (status 15).
/// </summary>
internal static class ReportPageAccess
{
    /// <summary>MsmeCertifications.CertificationStatus while the submitted assessment / milestone waits for review.</summary>
    private const int UnderReview = 15;

    public static async Task<ActionResult<ReportPageView>> AssessmentAsync(ControllerBase c, ReportPages pages, ISqlExecutor db,
        CertificationRecord? record, string recordId, string level, bool surveillance, bool staff, CancellationToken ct)
    {
        if (record is null) return c.NotFound();
        var final = CertificationDownloads.HasReport(level, record);
        if (!final && !(staff && record.CertificationStatus == UnderReview)) return c.NotFound();
        return await BuildAsync(c, () => pages.AssessmentAsync(db, recordId, level, surveillance, draft: !final, ct));
    }

    public static async Task<ActionResult<ReportPageView>> MilestoneAsync(ControllerBase c, ReportPages pages, DocumentStorage storage, ISqlExecutor db,
        CertificationRecord? record, string zedId, string level, int milestone, bool staff, string storedPdfUrl, CancellationToken ct)
    {
        if (record is null || Zed.Core.Data.LevelRegistry.HandholdingLevel(Zed.Core.Handholding.HandholdingRounds.LevelOf(level)) is null
            || milestone < 1 || milestone > record.Nc) return c.NotFound();
        if (milestone < record.Nc)
        {
            NoStore(c);
            if (storage.Find(DocumentLevels.MilestoneReportPath(zedId, level, milestone, rejected: false)) is not null)
                return ReportPageView.Stored(zedId, level, milestone, storedPdfUrl);
            return await BuildAsync(c, () => pages.MilestoneAsync(db, zedId, level, milestone, record, draft: false, ct, Sources(c)));
        }
        var final = DocumentLevels.IsMilestoneCompleted(record.CertificationStatus) || record.CertificationStatus == DocumentLevels.Rejected;
        if (!final && !(staff && record.CertificationStatus == UnderReview)) return c.NotFound();
        return await BuildAsync(c, () => pages.MilestoneAsync(db, zedId, level, milestone, record, draft: !final, ct, Sources(c)));
    }

    /// <summary>2026-12-23: what the milestone report reads beside ZED_CONSULTANT, as the case study does.</summary>
    private static MilestoneSources Sources(ControllerBase c)
    {
        var services = c.HttpContext.RequestServices;
        var portal = services.GetRequiredService<IOptions<PortalOptions>>().Value;
        return new MilestoneSources(SystemDatabases.Open(services, PortalSystem.Main),
            Consultancy.Milestones.MilestoneFiles.Roots(services.GetRequiredService<IWebHostEnvironment>().ContentRootPath, portal.StorageRoot,
                services.GetRequiredService<IConfiguration>()[Consultancy.Milestones.MilestoneFiles.AppRootSetting]),
            portal.PublicBaseUrl);
    }

    private static async Task<ActionResult<ReportPageView>> BuildAsync(ControllerBase c, Func<Task<ReportPageView>> build)
    {
        NoStore(c);
        try
        {
            return await build();
        }
        catch (DocumentNotAvailableException)
        {
            return c.NotFound();
        }
    }

    private static void NoStore(ControllerBase c) => c.Response.Headers.CacheControl = "private, no-store";
}
