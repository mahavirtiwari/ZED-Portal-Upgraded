using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Zed.Core.Certificates;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// <see cref="IAssessmentDocuments"/> of the running host, on the host's own database (<see cref="PortalHost"/>):
/// <list type="bullet">
/// <item>Main: Bronze/Silver/Gold certificates and assessment reports.</item>
/// <item>Surveillance: surveillance certificates (<c>IssueCertificateAsync(zedId, level)</c>, also "{Level}Surveillance")
/// and surveillance reports.</item>
/// <item>Consultancy: handholding milestone reports, <c>RenderReportAsync(zedId, "{Level}Milestone{n}")</c> (a plain level
/// takes the unit's current milestone). Milestones have no certificate (<see cref="DocumentNotAvailableException"/>).</item>
/// </list>
/// The drawing is in <see cref="DocumentRenderer"/>, which main also uses with the other systems' read-only connections.
/// </summary>
public sealed class AssessmentDocuments(
    ISqlExecutor db,
    PortalHost host,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<AssessmentDocuments> log,
    Zed.Core.Maintenance.IMainSettings mainSettings,
    Zed.Core.Forms.AppForms? forms = null) : IAssessmentDocuments
{
    private readonly DocumentRenderer _renderer = new(env, portal, log, mainSettings, forms);

    public Task<DocumentFile> IssueCertificateAsync(string zedId, string certification, CancellationToken ct)
    {
        switch (host.System)
        {
            case PortalSystem.Surveillance:
                return _renderer.IssueSurveillanceCertificateAsync(db, zedId, DocumentLevels.SurveillanceLevel(certification) ?? certification, ct);
            case PortalSystem.Consultancy:
                ValidMilestone(zedId, certification);
                throw new DocumentNotAvailableException("Handholding milestones have no certificate.");
            default:
                return _renderer.IssueCertificateAsync(db, zedId, certification, ct);
        }
    }

    public Task<DocumentFile> RenderReportAsync(string zedId, string certification, CancellationToken ct)
    {
        switch (host.System)
        {
            case PortalSystem.Surveillance:
                return _renderer.RenderSurveillanceReportAsync(db, zedId, DocumentLevels.SurveillanceLevel(certification) ?? certification, ct);
            case PortalSystem.Consultancy:
                var (level, milestone) = ValidMilestone(zedId, certification);
                return _renderer.RenderMilestoneReportAsync(db, zedId, level, milestone, save: true, ct);
            default:
                return _renderer.RenderReportAsync(db, zedId, certification, ct);
        }
    }

    private static (string Level, int? Milestone) ValidMilestone(string zedId, string certification)
    {
        if (!AssessmentInput.IsId(zedId)) throw new ArgumentException("Invalid ZED ID.", nameof(zedId));
        if (DocumentLevels.TryMilestone(certification, out var level, out var milestone)) return (level, milestone);
        return Zed.Core.Data.LevelRegistry.HandholdingLevel(DocumentLevels.Level(certification)) is { } handholding
            ? (handholding, null)
            : throw new ArgumentException("Invalid certification.", nameof(certification));
    }
}

/// <summary>
/// Certificates and reports, drawn with SkiaSharp instead of the old System.Drawing/iTextSharp (certificates) and
/// SelectPdf (reports) code, on the database it is given. Files are written where the old sites kept them under
/// Portal:StorageRoot (shared by the three hosts), so existing links, My Documents and the regenerate list find them.
/// <list type="bullet">
/// <item>Bronze: SP_DA_GET_CERTIFICATE_DETAILS, DaBronze.jpg + DaCertification.json → Certificates/DA/{ZedId}/Bronze.pdf
/// (MonitoringController.SaveDaCertificate).</item>
/// <item>Silver/Gold: SP_RA_GET_CERTIFICATE_DETAILS, Sa{Level}.jpg + SaCertification.json → Certificates/SA/{ZedId}/{Level}.pdf
/// (SaveSaCertificate).</item>
/// <item>QR code: this site's /Verify/BC|SC|GC|XC/{code} (the procedure's QrCodeSeqNo column names the live portal whatever the
/// server); version 4, error correction M, as before.</item>
/// <item>Each main generation is recorded with SP_INSERT_CERTIFICATE_GENERATION_STATUS (SUCCESS/FAILED), as
/// GenerateCertificate did; SP_GET_RE_GENERATE_CERTIFICATE_LIST relies on it. ZED_SURVEILLANCE has no such procedure.</item>
/// <item>Report: SP_REPORT_GET_DETAILS, drawn when asked for (2026-11-15: not stored; the report is a page,
/// <see cref="ReportPages"/>), under GenerateSaRepory's file name PDFs/SA/{ZedId}/{Level}_Report.pdf.</item>
/// <item>Surveillance (ZED_SURVEILLANCE, ZEDCS_SURVEILLANCE MonitoringController.SaveDaCertificate/SaveSaCertificate): the
/// same procedures with DateOfSurveillance and SurveillanceNo, the surveillance artwork (Assets/Documents/Surveillance:
/// its own Bronze and Gold backgrounds; Silver is main's) → Surveillance/Certificates/{DA|SA}/{ZedId}/{Level}.pdf. Report:
/// the surveillance variant of <see cref="AssessmentReport"/> (named Surveillance/PDFs/SA/{ZedId}/{Level}_Report.pdf, not stored).</item>
/// <item>Handholding milestone (ZED_CONSULTANT, SP_REPORT_GET_DETAILS @NcCount): <see cref="MilestoneReport"/> →
/// Consultancy/PDFs/SA/{ZedId}/{Level}_Report[_PR1|_PR2].pdf or _Reject_Report.pdf. 2026-11-15: only the rejection's copy is
/// still stored (the rows are archived after it, so the file is its only source); the files stored before stay served.</item>
/// </list>
/// </summary>
/// <param name="mainSettings">2026-12-13 (Admin audit follow-up): main's settings for the links (Admin → Links); without them the
/// links are read from the certificate's own database, as before.</param>
public sealed class DocumentRenderer(IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger log, Zed.Core.Maintenance.IMainSettings? mainSettings = null,
    Zed.Core.Forms.AppForms? forms = null)
{
    private readonly DocumentStorage _storage = new(env, portal);

    public DocumentStorage Storage => _storage;

    private string SurveillanceAssets => Path.Combine(_storage.AssetsFolder, "Surveillance");
    private string ConsultancyAssets => Path.Combine(_storage.AssetsFolder, "Consultancy");

    // ------------------------------------------------------------------ certificates

    public async Task<DocumentFile> IssueCertificateAsync(ISqlExecutor db, string zedId, string certification, CancellationToken ct)
    {
        var level = Validate(zedId, certification);
        var (row, atDesktop) = await CertificateRowAsync(db, zedId, level, surveillance: false, ct);
        var relative = DocumentLevels.CertificatePath(zedId, level, atDesktop);
        // Every level's validity is the Admin's (Certification Levels); V4 levels also take their logo from there.
        var settings = await CertificationLevels.FindAsync(db, level, log, ct);
        // 2026-12-02: the design the Admin uploaded for the level and the case's own flow comes first (LevelArtwork.Design).
        var design = await FlowDesignAsync(db, zedId, level, ct);
        // 2026-12-03: the new design's own data (the unit's category, the ZED Benefits QR), when it is the one drawn.
        var fresh = NewDesignTemplate(level) is not null ? await NewDesignDataAsync(db, zedId, ct) : null;
        try
        {
            var pdf = RenderCertificate(level, row, surveillance: false, atDesktop, settings, design: design, fresh: fresh);
            await _storage.WriteAsync(relative, pdf, ct);
            await RecordStatusAsync(db, zedId, level, "SUCCESS", "SUCCESS", ct);
            log.LogInformation("Certificate {Path} generated", relative);
            return new DocumentFile(relative, pdf);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Certificate generation failed for {ZedId} {Level}", zedId, level);
            await RecordStatusAsync(db, zedId, level, "FAILED", ex.GetType().Name + ": " + ex.Message, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Surveillance certificate from ZED_SURVEILLANCE (the surveillance host's own database or main's read-only connection).</summary>
    public async Task<DocumentFile> IssueSurveillanceCertificateAsync(ISqlExecutor surveillanceDb, string zedId, string certification, CancellationToken ct)
    {
        var level = Validate(zedId, certification);
        var (row, atDesktop) = await CertificateRowAsync(surveillanceDb, zedId, level, surveillance: true, ct);
        var relative = DocumentLevels.SurveillanceCertificatePath(zedId, level, atDesktop);
        // V4 levels: the Admin's settings are main's (dbo.SectionTypes), read by name from ZED_SURVEILLANCE's connection.
        var settings = await CertificationLevels.FindAsync(surveillanceDb, level, log, ct, fromOtherDatabase: true);
        var round = DocumentLevels.IsBuiltIn(level) ? null : await SurveillanceRoundAsync(surveillanceDb, zedId, level, ct);
        try
        {
            var pdf = RenderCertificate(level, row, surveillance: true, atDesktop, settings, round);
            await _storage.WriteAsync(relative, pdf, ct);
            log.LogInformation("Surveillance certificate {Path} generated", relative);
            return new DocumentFile(relative, pdf);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Surveillance certificate generation failed for {ZedId} {Level}", zedId, level);
            throw;
        }
    }

    /// <summary>
    /// The certificate's details and where the unit was certified: 2026-11-15, from the record (status 6 with its desktop
    /// number, 16 with its site number), whatever the level's flow is now; the level's flow when the record cannot tell.
    /// Surveillance keeps its levels' rule (Bronze desktop, others site): the procedure and column are the ROUND's own (a
    /// Bronze round ends at the desktop with its DaCertificateNo, a Silver / Gold round after its visit with its
    /// SaCertificateNo), and since migration 0082 that column holds main's number taken by main's record (16 its site number,
    /// 6 its desktop number), so a Bronze certified after a visit shows its site number on the Bronze surveillance artwork.
    /// Picking the procedure by main's route would read the round's other, empty column.
    /// </summary>
    /// <summary>The surveillance round is (or will be) certified at the desktop: its record (<see cref="CertificationRecord"/>).</summary>
    internal static async Task<bool> SurveillanceAtDesktopAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct) =>
        await AssessmentRecords.CertificationAsync(db, zedId, level, ct) is { } r && SurveillanceAtDesktop(r);

    /// <summary>Certified at the desktop (6 with its number) or after the visit (16); not yet: the round's own steps.</summary>
    public static bool SurveillanceAtDesktop(CertificationRecord r) => r.CertifiedAtDesktop ?? r.SurveillanceDesktop;

    internal static async Task<(IDictionary<string, object?> Row, bool AtDesktop)> CertificateRowAsync(
        ISqlExecutor db, string zedId, string level, bool surveillance, CancellationToken ct)
    {
        // 2026-12-18 (Admin review): a surveillance round by its own record (certified at 6 with its desktop number, or at 16
        // after its visit; before that its own steps, ZED_SURVEILLANCE 0215), not the level's name.
        var desktop = surveillance ? await SurveillanceAtDesktopAsync(db, zedId, level, ct)
            : await CertifiedAtDesktopAsync(db, zedId, level, ct) ?? DocumentLevels.IsDesktop(level);
        var sets = await db.QueryProcMultipleAsync(desktop ? "SP_DA_GET_CERTIFICATE_DETAILS" : "SP_RA_GET_CERTIFICATE_DETAILS",
            new { ZedId = AssessmentInput.Ansi(zedId, 100), CertificationType = AssessmentInput.Ansi(level, 100) }, ct);
        var row = sets[0].FirstOrDefault() ?? throw new DocumentNotAvailableException("No certification record.");
        if (row.Text(desktop ? "DaCertificateNo" : "SaCertificateNo").Length == 0)
            throw new DocumentNotAvailableException("The certification has not been issued.");
        return (row, desktop);
    }

    internal const string CertifiedSql =
        "SELECT TOP 1 CertificationStatus, DaCertificateNo, CertificationPhase FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    private sealed record CertifiedRow(int? CertificationStatus, string? DaCertificateNo, string? CertificationPhase);

    /// <summary>True when the record was certified at the desktop, false after a visit, null when not certified or unreadable.</summary>
    private static async Task<bool?> CertifiedAtDesktopAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct)
    {
        try
        {
            var r = (await db.QuerySqlAsync<CertifiedRow>(CertifiedSql, new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault();
            return r is not null && DocumentLevels.IsCertifiedRecord(r.CertificationStatus, r.DaCertificateNo, r.CertificationPhase)
                ? r.CertificationStatus == DocumentLevels.BronzeCertified : null;
        }
        catch (DbException)
        {
            return null;
        }
    }

    /// <summary>
    /// The surveillance round of a V4 level: main's EnableSurveillance1, which SP_V4_LEVEL_SURVEILLANCE_SCHEDULE sets when it
    /// opens a round (ZED_SURVEILLANCE's SurveillanceNo stops at 2). Null when it cannot be read.
    /// </summary>
    internal const string SurveillanceRoundSql =
        "SELECT TOP 1 EnableSurveillance1 FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level ORDER BY Id DESC;";

    private async Task<int?> SurveillanceRoundAsync(ISqlExecutor surveillanceDb, string zedId, string level, CancellationToken ct)
    {
        try
        {
            return (await surveillanceDb.QuerySqlAsync<int?>(SurveillanceRoundSql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault() is >= 1 and var r ? r : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Surveillance round of {ZedId} {Level} not read; the certificate shows the surveillance's own number", zedId, level);
            return null;
        }
    }

    /// <summary>
    /// The design uploaded for the level and the case's flow (stored on the case, else the level's: <see cref="CaseFlows"/>) and
    /// its text layout; null when the level has no design uploaded for that flow (the flow is read only when it has one).
    /// </summary>
    private async Task<(string Path, bool Desktop)?> FlowDesignAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct)
    {
        if (!LevelArtwork.HasFlowDesigns(_storage.Root, level)) return null;
        var flow = await CaseFlows.FlowAsync(db, zedId, level, log, ct);
        if (LevelArtwork.FlowUploaded(_storage.Root, level, flow) is not { } path) return null;
        // 2026-12-18: a level in the new design takes an upload only in the new design's size (LevelArtwork.Design).
        if (LevelArtwork.NewDesign(_storage.AssetsFolder, level) is { } fresh && LevelArtwork.PictureSize(path) != LevelArtwork.PictureSize(fresh))
        {
            log.LogWarning("Certificate of {ZedId} {Level}: the design uploaded for the flow {Flow} is not in the new design's size; the new design is used",
                zedId, level, flow);
            return null;
        }
        log.LogInformation("Certificate of {ZedId} {Level} drawn on the design uploaded for the flow {Flow}", zedId, level, flow);
        return (path, LevelArtwork.LayoutDesktop(_storage.AssetsFolder, level, flow));
    }

    /// <summary>
    /// 2026-12-02 (Administration → Certification Levels, certificate designs): a certificate of the level with sample texts on a
    /// design (<paramref name="designPath"/>, drawn with the layout <paramref name="desktop"/>), as a PNG picture, so the Admin can
    /// check where the texts and the QR land. The level's validity and logo are its own; nothing is stored.
    /// </summary>
    public byte[] RenderSampleCertificate(CertificationLevel level, string designPath, bool desktop, bool atDesktop)
    {
        const string category = "Manufacturing";
        var number = CertificateNumbers.Format(CertificateNumbers.FormatFor(level, category), DateTime.Today, "ZEDM000123", level.Code, category);
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["EnterpriseName"] = "SAMPLE ENTERPRISE PRIVATE LIMITED",
            [atDesktop ? "DaCertificateNo" : "SaCertificateNo"] = number,
            ["DateOfCertification"] = DateTime.Today.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture),
            ["Address"] = "Plot No. 1, Sample Industrial Area, Sample District, Sample State-110001",
            ["UdyogAadharNo"] = "UDYAM-XX-00-0000000",
            ["NicCode"] = "25 - Manufacture of fabricated metal products",
            ["AssessmentAgency"] = "Sample Assessment Agency",
            ["QrCodeSeqNo"] = "https://example.invalid/Verify/XX/SAMPLE",
        };
        // 2026-12-18: the new design's own texts (category, the ZED Benefits QR) on a level drawn in it.
        var fresh = NewDesignTemplate(level.Code) is not null ? new NewDesignData(category, "https://example.invalid/benefits") : null;
        return RenderCertificate(level.Code, row, surveillance: false, atDesktop, level, design: (designPath, desktop), png: true, fresh: fresh);
    }

    /// <summary>2026-12-03: the new design's data that is not in the certificate procedure's row.</summary>
    /// <param name="Category">"Manufacturing" or "Services" (the unit's sector type); null = not known.</param>
    /// <param name="BenefitsUrl">The "ZED Benefits" QR's address (Administration → Links); null = switched off.</param>
    internal sealed record NewDesignData(string? Category, string? BenefitsUrl);

    /// <summary>The file name of the new design's background of a level (Assets/Documents): Bronze, Silver, Gold and ZED-X.</summary>
    internal static string NewDesignFile(string level) => "Certificate" + level + ".jpg";

    /// <summary>
    /// 2026-12-03 (the product owner's new certificate design, "ZED-blank-format"): the background of the level's certificate in
    /// the new design, one for Bronze, Silver, Gold and ZED-X whatever the flow (desktop or visit); null for the other levels
    /// (the Admin's artwork, as before).
    /// </summary>
    internal string? NewDesignTemplate(string level)
    {
        var path = Path.Combine(_storage.AssetsFolder, NewDesignFile(level));
        return level is "Bronze" or "Silver" or "Gold" or "ZEDX" && File.Exists(path) ? path : null;
    }

    private async Task<NewDesignData> NewDesignDataAsync(ISqlExecutor db, string zedId, CancellationToken ct)
    {
        var category = await Staff.Users.UserSectorActivity.UnitCategoryAsync(db, zedId, log, ct);
        var link = PortalLinks.Find(PortalLinks.CertificateBenefitsKey)!;
        // 2026-12-13 (Admin audit follow-up): main's link (Admin → Links), whichever system's certificate this is.
        var benefits = mainSettings is not null ? await PortalLinks.UrlAsync(mainSettings, link, portal.Value, ct)
            : PortalLinks.UrlOf(link, await PortalSettings.ReadAsync(db, log, ct), portal.Value);
        return new NewDesignData(category, benefits);
    }

    /// <summary>
    /// The dates of the new design (dd/MM/yyyy), as the MSME dashboard shows them: valid up to the issue date + the level's
    /// validity (Administration → Certification Levels), not the day before (2026-12-18, as the QR page, My Documents and the
    /// dashboard give it); the 1st and 2nd surveillance when the level's schedule has
    /// them (issue + the first due months, then + the interval). Empty when the issue date cannot be read.
    /// </summary>
    internal static (string IssuedOn, string Surveillance1, string Surveillance2, string ValidUntil) NewDesignDates(string issued, CertificationLevel? settings)
    {
        if (!DateTime.TryParseExact(issued.Trim(), ["MMMM d, yyyy", "MMMM dd, yyyy", "dd/MM/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var on) && !DateTime.TryParse(issued, CultureInfo.InvariantCulture, DateTimeStyles.None, out on))
            return ("", "", "", "");
        static string Day(DateTime? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
        var months = settings?.ValidityMonths ?? DocumentLevels.DefaultValidityMonths;
        DateTime? first = null, second = null;
        var later = "";
        if (settings is { SurveillanceEnabled: true } && settings.Schedule is var s && s.FirstDueMonths > 0)
        {
            first = on.AddMonths(s.FirstDueMonths);
            if (s.Count >= 2 && s.IntervalMonths > 0) second = on.AddMonths(s.FirstDueMonths + s.IntervalMonths);
            // 2026-12-18 (Admin review S7): the artwork has two surveillance lines; rounds 3 to 5 (Admin's count) follow the
            // second one's date, each with its number.
            for (var r = 3; s.IntervalMonths > 0 && r <= Math.Min(s.Count, 5); r++)
                later += $"  |  {r}: {Day(on.AddMonths(s.FirstDueMonths + (r - 1) * s.IntervalMonths))}";
        }
        return (Day(on), Day(first), Day(second) + later, Day(on.AddMonths(months)));
    }

    private static int ValidityMonths(CertificationLevel? settings) => settings?.ValidityMonths ?? DocumentLevels.DefaultValidityMonths;

    /// <summary>
    /// The level's surveillance audits (Administration → Certification Levels): none when its surveillance is off; when the
    /// settings cannot be read, Bronze one and the others the Silver / Gold schedule's two.
    /// </summary>
    internal static int SurveillanceCount(string level, CertificationLevel? settings) =>
        settings is null ? level == "Bronze" ? 1 : SurveillanceSchedule.Default.Count
        : settings.SurveillanceEnabled ? settings.Schedule.Count : 0;

    /// <summary>"Manufacturing" or "Service", as the new design prints the enterprise category.</summary>
    internal static string CategoryText(string? category) =>
        string.Equals(category, "Manufacturing", StringComparison.OrdinalIgnoreCase) ? "Manufacturing"
        : string.Equals(category, "Services", StringComparison.OrdinalIgnoreCase) ? "Service" : "";

    /// <summary>A certificate of the level in the new design as a PNG picture (the design's own size); null when the level has none.</summary>
    internal byte[]? RenderNewDesignPng(string level, IDictionary<string, object?> row, bool atDesktop, CertificationLevel? settings, NewDesignData? fresh) =>
        NewDesignTemplate(level) is { } template ? RenderNewDesign(template, level, row, atDesktop, settings, fresh, png: true, width: 4000) : null;

    /// <summary>A certificate in the new design (<see cref="NewDesignTemplate"/>, layout ZedCertificate.json).</summary>
    private byte[] RenderNewDesign(string templatePath, string level, IDictionary<string, object?> row, bool atDesktop,
        CertificationLevel? settings, NewDesignData? fresh, bool png, int width = 1241)
    {
        var layout = CertificateComposer.LoadLayout(Path.Combine(_storage.AssetsFolder, "ZedCertificate.json"));
        var (issuedOn, surveillance1, surveillance2, validUntil) = NewDesignDates(row.Text("DateOfCertification"), settings);
        List<CertificateText> texts =
        [
            new("Name", row.UnitName(), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("Address", row.Text("Address"), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("Category", CategoryText(fresh?.Category), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("NicCode", row.Text("NicCode"), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("RegistrationNumber", row.Text("UdyogAadharNo"), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("AgencyName", row.Text("AssessmentAgency"), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("IssuedOn", issuedOn, Bold: true, Anchor: TextAnchor.TopLeft),
            new("Surveillance1", surveillance1, Bold: true, Anchor: TextAnchor.TopLeft),
            new("Surveillance2", surveillance2, Bold: true, Anchor: TextAnchor.TopLeft),
            new("ValidUntil", validUntil, Bold: true, Anchor: TextAnchor.TopLeft),
            new("CertificateNo", row.Text(atDesktop ? "DaCertificateNo" : "SaCertificateNo"), Anchor: TextAnchor.TopLeft),
            // 2026-12-17: the artwork printed "Five (5) years" under "Certificate Validity :" and in the footer, and two
            // surveillance audits; both texts are blank in it now (backend/tools/blank_certificate_validity.py) and come
            // from the level's validity and surveillance count.
            new("ArtworkValidity", DocumentLevels.ValidityText(ValidityMonths(settings), withFigure: true)),
            new("ValidityNote", DocumentLevels.ValidityNote(ValidityMonths(settings), SurveillanceCount(level, settings)),
                Anchor: TextAnchor.BoxTopCenter, Lead: DocumentLevels.ValidityNoteLead),
        ];
        var request = new CertificateRequest(
            TemplateImagePath: templatePath,
            Layout: layout,
            Texts: texts,
            QrField: "QrCode",
            QrContent: VerifyUrl(portal.Value.PublicBaseUrl, level, row.Text("QrCodeSeqNo")),
            SubsetFonts: true,
            MoreQrs: fresh?.BenefitsUrl is { Length: > 0 } benefits ? [new CertificateQr("BenefitsQr", benefits)] : null);
        return png ? CertificateComposer.RenderPng(request, width) : CertificateComposer.RenderPdf(request);
    }

    /// <summary>The surveillance background of a level and route: its own, else the Admin's upload, else main's bundled one.</summary>
    private string? SurveillanceTemplate(string level, bool desktop)
    {
        var template = (desktop ? "Da" : "Sa") + level + ".jpg";
        foreach (var path in new[] { Path.Combine(SurveillanceAssets, template),
                     LevelArtwork.CertificateTemplate(_storage.Root, _storage.AssetsFolder, level, desktop), Path.Combine(_storage.AssetsFolder, template) })
            if (path is not null && File.Exists(path)) return path;
        return null;
    }

    private byte[] RenderCertificate(string level, IDictionary<string, object?> row, bool surveillance, bool atDesktop,
        CertificationLevel? settings = null, int? surveillanceRound = null, (string Path, bool Desktop)? design = null, bool png = false,
        NewDesignData? fresh = null)
    {
        // 2026-12-03: Bronze, Silver, Gold and ZED-X in the new design. 2026-12-18: a design the Admin uploaded for the case's flow
        // (Administration → Certification Levels, certificate designs; in the new design's size, FlowDesignAsync) is drawn with
        // the new design's layout too. Surveillance certificates keep their own artwork.
        if (!surveillance && NewDesignTemplate(level) is { } fresh2026)
            return RenderNewDesign(design?.Path ?? fresh2026, level, row, atDesktop, settings, fresh, png);

        // 2026-11-15: the number is the record's (desktop or site); the background and its layout are the level's own artwork
        // (Bronze: DaBronze; Silver / Gold: SaSilver / SaGold; a V4 level: the one for how it was certified, else the other),
        // so a Bronze certified after a visit keeps the Bronze certificate and a Silver certified at the desktop the Silver one.
        var desktop = surveillance || !DocumentLevels.IsBuiltIn(level) ? atDesktop
            : File.Exists(Path.Combine(_storage.AssetsFolder, "Da" + level + ".jpg"));
        if (!surveillance && !DocumentLevels.IsBuiltIn(level)
            && LevelArtwork.CertificateTemplate(_storage.Root, _storage.AssetsFolder, level, desktop) is null
            && LevelArtwork.CertificateTemplate(_storage.Root, _storage.AssetsFolder, level, !desktop) is not null)
            desktop = !desktop;
        // 2026-12-18 (Admin review): a surveillance round of a level with one route's artwork only (Bronze: DaBronze) certified by
        // the other route (a Bronze round's visit, the Admin's mode) keeps the level's artwork, with the round's own number.
        if (surveillance && SurveillanceTemplate(level, desktop) is null && SurveillanceTemplate(level, !desktop) is not null)
            desktop = !desktop;
        // 2026-12-02: a design uploaded for the level and the case's flow, with that flow's layout (LevelArtwork.LayoutDesktop).
        if (!surveillance && design is { } d) desktop = d.Desktop;
        var folder = surveillance ? SurveillanceAssets : _storage.AssetsFolder;
        var layout = CertificateComposer.LoadLayout(Path.Combine(folder, desktop ? "DaCertification.json" : "SaCertification.json"));
        var template = (desktop ? "Da" : "Sa") + level + ".jpg";
        // Surveillance keeps its own Bronze and Gold backgrounds ("Surveillance ... Completed on :"); its Silver is main's.
        // 2026-11-08: a V4 level's background uploaded by the Admin (LevelArtwork) comes before the bundled one.
        var templatePath = Path.Combine(folder, template);
        if (!surveillance || !File.Exists(templatePath))
            templatePath = LevelArtwork.CertificateTemplate(_storage.Root, _storage.AssetsFolder, level, desktop) ?? Path.Combine(_storage.AssetsFolder, template);
        if (!surveillance && design is { } own) templatePath = own.Path;
        // 2026-12-18 (Admin review): a level the Admin added whose artwork is not uploaded has no certificate yet (it gave a 500).
        if (!File.Exists(templatePath))
            throw new DocumentNotAvailableException($"The certificate design of {LevelRegistry.NameOf(level)} has not been uploaded.");

        // Same fonts and alignment as the GDI+ code: DrawString at a point without a format is left aligned;
        // the address box is centred and top aligned, the NIC box centred and bottom aligned.
        List<CertificateText> texts =
        [
            new("Name", row.UnitName(), Bold: true),
            new("CertificateNo", row.Text(atDesktop ? "DaCertificateNo" : "SaCertificateNo"), Anchor: TextAnchor.TopLeft),
            new("DateOfPledge", row.Text("DateOfCertification"), Anchor: TextAnchor.TopLeft),
            new("Address", row.Text("Address"), Bold: true, Anchor: TextAnchor.BoxTopCenter),
            new("RegistrationNumber", row.Text("UdyogAadharNo"), Bold: !desktop),
            new("NicCode", row.Text("NicCode"), Bold: true, Anchor: TextAnchor.BoxBottomCenter),
            new("AgencyName", row.Text("AssessmentAgency"), Bold: !desktop),
        ];
        if (surveillance)
        {
            // The old code drew DateOfSurveillance under the "Surveillance Completed on :" label. SurveillanceNo went to
            // (0,0) in 2 pt on Bronze (invisible) and over the date on Silver/Gold (the Gold artwork prints "Surveillance 1");
            // V4 puts it in the gap of the Bronze label and leaves it out of the site layout.
            texts.Add(new("DateOfSurveillance", row.Text("DateOfSurveillance"), Anchor: TextAnchor.TopLeft));
            texts.Add(new("SurveillanceNo", row.Text("SurveillanceNo")));
        }
        // The Admin's validity (Administration → Certification Levels) under "Certificate Validity :". Bronze, Silver and
        // Gold: in the artwork's own font and place (their artwork printed "Three years from the date of issue"; the line
        // is now blank, so 36 months looks as before); V4 levels (ZED-X) as before. V4 levels also get the logo uploaded
        // there over the artwork's badge, and their surveillance artwork leaves out the "1" of "Surveillance 1 Completed
        // on :": the round goes there.
        var validity = DocumentLevels.ValidityText(settings?.ValidityMonths ?? DocumentLevels.DefaultValidityMonths);
        List<CertificateImage> images = [];
        if (DocumentLevels.IsBuiltIn(level)) texts.Add(new("ArtworkValidity", validity));
        else
        {
            texts.Add(new("Validity", validity));
            if (surveillance) texts.Add(new("SurveillanceRound", surveillanceRound?.ToString(CultureInfo.InvariantCulture) ?? SurveillanceRound(row.Text("SurveillanceNo"))));
            if (settings?.LogoPath is { Length: > 0 } logo && _storage.Find(logo) is { } logoPath)
                images.Add(new CertificateImage(File.ReadAllBytes(logoPath), BadgeCenterX, BadgeCenterY, BadgeSize, BadgeClearRadius));
        }
        var request = new CertificateRequest(
            TemplateImagePath: templatePath,
            Layout: layout,
            Texts: texts,
            QrField: "QrCode",
            QrContent: VerifyUrl(portal.Value.PublicBaseUrl, level, row.Text("QrCodeSeqNo")),
            SubsetFonts: true,
            Images: images);
        return png ? CertificateComposer.RenderPng(request) : CertificateComposer.RenderPdf(request);
    }

    /// <summary>
    /// The QR address of a certificate: this site's /Verify/{BC|SC|GC|XC}/{code}. The procedures (SP_DA/RA_GET_CERTIFICATE_DETAILS,
    /// main's and ZED_SURVEILLANCE's) write the live portal's address whatever server runs them, and /Verify/GC/ for ZED-X. The
    /// Verify page is on the main portal at the root of the site, so a /surveillance or /Consultancy base is cut to the site.
    /// The code is the last part of the procedure's address.
    /// </summary>
    internal static string VerifyUrl(string publicBaseUrl, string level, string procedureUrl)
    {
        var code = procedureUrl.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        if (code.Length == 0) return "";
        var site = Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : publicBaseUrl.TrimEnd('/');
        return $"{site}/Verify/{VerifyController.CodeOf(level)}/{code}";
    }

    /// <summary>"1" for the first surveillance: the procedures give SurveillanceNo as a number or as "Surveillance 2".</summary>
    internal static string SurveillanceRound(string surveillanceNo)
    {
        var digits = new string(surveillanceNo.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is > 0 and <= 2 ? digits.TrimStart('0') is { Length: > 0 } n ? n : "1" : "1";
    }

    /// <summary>The badge of the site artwork (Sa*.jpg, 2482 x 3508 px): its centre, the logo size and the white ring.</summary>
    private const float BadgeCenterX = 1900, BadgeCenterY = 645, BadgeSize = 610, BadgeClearRadius = 336;

    private async Task RecordStatusAsync(ISqlExecutor db, string zedId, string level, string status, string message, CancellationToken ct)
    {
        try
        {
            await db.ExecuteProcAsync("SP_INSERT_CERTIFICATE_GENERATION_STATUS", new
            {
                ZedId = AssessmentInput.Ansi(zedId),
                Certification = AssessmentInput.Ansi(level),
                GenerateStatus = AssessmentInput.Ansi(status, 100),
                ErrorMessage = AssessmentInput.Ansi(message.Length > 1000 ? message[..1000] : message, 5000),
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Could not record the certificate generation status of {ZedId} {Level}", zedId, level);
        }
    }

    // ------------------------------------------------------------------ reports

    /// <summary>
    /// The assessment report PDF, drawn from the current data each time (2026-11-15: no longer written to storage; the
    /// report is a page, <see cref="ReportPages"/>; this PDF is kept for the old links and the rejected copies). The relative
    /// path is the legacy name, used as the download's file name.
    /// </summary>
    public async Task<DocumentFile> RenderReportAsync(ISqlExecutor db, string zedId, string certification, CancellationToken ct)
    {
        var level = Validate(zedId, certification);
        var pdf = await AssessmentReportPdfAsync(db, zedId, level, surveillance: false, ct);
        return new DocumentFile(DocumentLevels.ReportPath(zedId, level), pdf);
    }

    /// <summary>The surveillance report (ZEDCS_SURVEILLANCE SA/ReportSummary) from ZED_SURVEILLANCE; not stored either.</summary>
    public async Task<DocumentFile> RenderSurveillanceReportAsync(ISqlExecutor surveillanceDb, string zedId, string certification, CancellationToken ct)
    {
        var level = Validate(zedId, certification);
        var pdf = await AssessmentReportPdfAsync(surveillanceDb, zedId, level, surveillance: true, ct);
        return new DocumentFile(DocumentLevels.SurveillanceReportPath(zedId, level), pdf);
    }

    /// <summary>
    /// SP_REPORT_GET_DETAILS of an assessment or surveillance report (the PDF and the page read the same sets).
    /// ZED_SURVEILLANCE's procedure also takes @UserId (unused for the report); main's is called as before.
    /// </summary>
    internal static async Task<ResultSets> AssessmentSetsAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_REPORT_GET_DETAILS",
            new { Certification = AssessmentInput.Ansi(level), ZedId = AssessmentInput.Ansi(zedId, 100) }, ct);
        if (sets[0].Count == 0) throw new DocumentNotAvailableException("No report data.");
        if (!AssessmentReportData.DesktopOf(sets[0][0]) && ReportProductAnswers.Missing(sets).Count > 0)
            ReportProductAnswers.Fill(sets, await db.QuerySqlAsync<ReportProductAnswers.Answer>(ReportProductAnswers.Sql,
                new { ZedId = AssessmentInput.Ansi(zedId, 100), Certification = AssessmentInput.Ansi(level) }, ct));
        if (ReportNcRemarks.Missing(sets).Count > 0)
            ReportNcRemarks.Fill(sets, await Zed.Core.Assessment.CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct));
        return sets;
    }

    /// <summary>ZED_CONSULTANT's SP_REPORT_GET_DETAILS of a milestone (null: the unit's current one).</summary>
    internal static Task<ResultSets> MilestoneSetsAsync(ISqlExecutor consultancyDb, string zedId, string level, int? milestone, CancellationToken ct) =>
        consultancyDb.QueryProcMultipleAsync("SP_REPORT_GET_DETAILS", new
        {
            Certification = AssessmentInput.Ansi(level),
            ZedId = AssessmentInput.Ansi(zedId, 100),
            NcCount = milestone,
        }, ct);

    /// <summary>2026-12-29 (migration 0303): the details of each product; null when the case's form asks them once for the unit.</summary>
    private async Task<IReadOnlyList<ReportPageProductDetails>?> ProductDetailsAsync(ISqlExecutor db, string zedId, string level, bool surveillance, CancellationToken ct)
    {
        if (forms is null) return null;
        try
        {
            return await ReportPages.ProductDetailsAsync(db, forms, zedId, level, surveillance, visit: true, ct);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            log.LogInformation("Report of {ZedId}: product details not read ({Reason})", zedId, ex.GetType().Name);
            return null;
        }
    }

    private async Task<byte[]> AssessmentReportPdfAsync(ISqlExecutor db, string zedId, string level, bool surveillance, CancellationToken ct)
    {
        var sets = await AssessmentSetsAsync(db, zedId, level, log, ct);

        var assets = _storage.AssetsFolder;
        using var cover = Image(assets, "ReportCover.jpg");
        using var header = Image(assets, "ReportHeader.jpg");
        using var about = Image(assets, "AboutZedAssessment.jpg");
        using var badge = await BadgeAsync(db, level, ct);
        using var lastPage = Image(assets, "ReportLastPage.jpg");
        // The old page showed ~/GoogleMaps/{ZedId}_{Level}.jpg when a static map had been downloaded earlier.
        using var map = Map(surveillance ? "Surveillance/" : "", zedId, level);
        using var photos = new ReportPhotos(_storage.PhotoRoots, zedId);
        // The disclaimer states the level's validity (Administration → Certification Levels; main's, also for surveillance).
        var settings = await CertificationLevels.FindAsync(db, level, log, ct, fromOtherDatabase: surveillance);

        // 2026-12-03 (migration 0126): parameters and requirements by the number they are shown as.
        var numbers = await Zed.Core.Assessment.ParameterNumbers.LoadAsync(db, "dbo", level, log, ct);
        return AssessmentReport.Render(sets, new AssessmentReport.Assets(cover, header, about, badge, lastPage, map), photos, surveillance,
            settings?.ValidityMonths ?? DocumentLevels.DefaultValidityMonths, numbers, await ProductDetailsAsync(db, zedId, level, surveillance, ct));
    }

    /// <summary>
    /// Handholding milestone report from ZED_CONSULTANT (SA/ReportSummary?milestone=n). A null milestone lets the
    /// procedure take the unit's current one. <paramref name="save"/>: keep a rejected milestone's report at its legacy name
    /// (_Reject_Report.pdf): the rejection archives the rows next, so the file is then its only source. 2026-11-15: a completed
    /// milestone's report is a page (<see cref="ReportPages"/>) and is never stored; the files stored before stay served.
    /// </summary>
    public async Task<DocumentFile> RenderMilestoneReportAsync(ISqlExecutor consultancyDb, string zedId, string level, int? milestone, bool save,
        CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId)) throw new ArgumentException("Invalid ZED ID.", nameof(zedId));
        if (Zed.Core.Data.LevelRegistry.HandholdingLevel(DocumentLevels.Level(level)) is null || milestone is < 1 or > DocumentLevels.Milestones)
            throw new ArgumentException("Invalid milestone.", nameof(milestone));
        level = DocumentLevels.Level(level)!;

        var sets = await MilestoneSetsAsync(consultancyDb, zedId, level, milestone, ct);
        var unit = sets[0].FirstOrDefault() ?? throw new DocumentNotAvailableException("No report data.");
        var number = milestone ?? (int.TryParse(unit.Text("NcCount"), out var n) && n is >= 1 and <= DocumentLevels.Milestones
            ? n
            : throw new DocumentNotAvailableException("No milestone."));
        var rejected = unit.Text("CertificationStatus") == DocumentLevels.Rejected.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var assets = _storage.AssetsFolder;
        using var cover = Image(ConsultancyAssets, $"ReportCover{number}.jpg");
        using var header = Image(ConsultancyAssets, "ReportHeader.jpg");
        // 2026-12-17: the unit's certificate when this round started (HandholdingExistingLevel), else the unit's.
        var startedAt = await HandholdingExistingLevel.ReadAsync(consultancyDb, zedId, level, log, ct) ?? unit.Text("LastestCertification");
        using var existing = DocumentLevels.Level(startedAt) is { } latest && File.Exists(Path.Combine(assets, $"Level{latest}.png"))
            ? Image(assets, $"Level{latest}.png") : null;
        using var desired = Image(assets, $"Level{level}.png");
        using var lastPage = Image(assets, "ReportLastPage.jpg");
        using var map = Map("Consultancy/", zedId, level);
        using var photos = new ReportPhotos(_storage.PhotoRoots, zedId);

        var numbers = await Zed.Core.Assessment.ParameterNumbers.LoadAsync(consultancyDb, "dbo", level, log, ct);   // ZED_CONSULTANT's own questionnaire
        var pdf = MilestoneReport.Render(sets, new MilestoneReport.Assets(cover, header, existing, desired, lastPage, map), photos, numbers);
        var relative = DocumentLevels.MilestoneReportPath(zedId, level, number, rejected);
        if (save && rejected) await _storage.WriteAsync(relative, pdf, ct);
        return new DocumentFile(relative, pdf);
    }

    /// <summary>A static map the old application downloaded (its own GoogleMaps folder first, then main's).</summary>
    private SKImage? Map(string systemFolder, string zedId, string level) =>
        MapPath(systemFolder, zedId, level) is { } relative && _storage.Find(relative) is { } path ? ReportPhotos.Downscale(path, 1000) : null;

    /// <summary>The storage path of that map, null when there is none.</summary>
    internal string? MapPath(string systemFolder, string zedId, string level) =>
        new[] { $"{systemFolder}GoogleMaps/{zedId}_{level}.jpg", $"GoogleMaps/{zedId}_{level}.jpg" }.FirstOrDefault(p => _storage.Find(p) is not null);

    /// <summary>
    /// The report's level badge: Level{Level}.png; for a V4 level (ZED-X) the report artwork the Admin uploaded (2026-11-08),
    /// else the logo the Admin uploaded, else the bundled picture.
    /// </summary>
    internal async Task<SKImage> BadgeAsync(ISqlExecutor db, string level, CancellationToken ct)
    {
        if (LevelArtwork.Uploaded(_storage.Root, level, LevelArtwork.Report) is { } artwork && SKImage.FromEncodedData(artwork) is { } own)
            return own;
        if (!DocumentLevels.IsBuiltIn(level) &&
            await CertificationLevels.FindAsync(db, level, log, ct) is { LogoPath: { Length: > 0 } logo } && _storage.Find(logo) is { } path &&
            SKImage.FromEncodedData(path) is { } uploaded)
            return uploaded;
        // 2026-12-18 (Admin review): a level the Admin added with no picture of its own: the report without a badge (it gave a 500).
        return File.Exists(Path.Combine(_storage.AssetsFolder, $"Level{level}.png")) ? Image(_storage.AssetsFolder, $"Level{level}.png") : NoBadge();
    }

    private static SKImage NoBadge()
    {
        using var bitmap = new SKBitmap(1, 1);
        bitmap.Erase(SKColors.Transparent);
        return SKImage.FromBitmap(bitmap);
    }

    private static string Validate(string zedId, string certification)
    {
        if (!AssessmentInput.IsId(zedId)) throw new ArgumentException("Invalid ZED ID.", nameof(zedId));
        return DocumentLevels.Level(certification) ?? throw new ArgumentException("Invalid certification.", nameof(certification));
    }

    private static SKImage Image(string folder, string name) =>
        SKImage.FromEncodedData(Path.Combine(folder, name)) ?? throw new FileNotFoundException("Document template missing.", name);
}
