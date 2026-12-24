using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Http;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>The document (certificate or report) cannot be produced: no such record, or it is not certified.</summary>
public sealed class DocumentNotAvailableException(string message) : Exception(message);

/// <summary>Certification levels, statuses and legacy file locations of the generated documents.</summary>
public static class DocumentLevels
{
    /// <summary>MsmeCertifications.CertificationStatus once SP_MONITORING_DA_FINAL_SUBMIT certified a Bronze record.</summary>
    public const int BronzeCertified = 6;

    /// <summary>MsmeCertifications.CertificationStatus once SP_MONITORING_RA_FINAL_SUBMIT certified a Silver/Gold record.</summary>
    public const int SiteCertified = 16;

    /// <summary>MsmeCertifications.CertificationStatus of a rejected record (SP_MONITORING_REJECT_CERTIFICATION).</summary>
    public const int Rejected = 99;

    /// <summary>"bronze" → "Bronze"; null for anything else (surveillance and milestones are other systems).</summary>
    public static string? Level(string? certification) => AssessmentInput.Level(certification);

    /// <summary>Assessed at the desktop only: Bronze, and a V4 level whose assessment mode is Desktop (2026-11-08, generic levels).</summary>
    public static bool IsDesktop(string level) => Zed.Core.Data.LevelRegistry.IsDesktop(level);

    /// <summary>Bronze, Silver and Gold have their own artwork and texts; V4 levels (ZED-X) take theirs from the Admin.</summary>
    public static bool IsBuiltIn(string level) => level is "Bronze" or "Silver" or "Gold";

    /// <summary>Validity printed when the level's settings cannot be read (the Silver/Gold artwork's three years).</summary>
    public const int DefaultValidityMonths = 36;

    private static readonly string[] Numbers = ["", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"];

    /// <summary>
    /// "Three years from the date of issue" (36 months), "18 months from the date of issue", as the artwork words it.
    /// <paramref name="withFigure"/> (2026-12-17, the new design's wording): "Three (3) years from the date of issue".
    /// </summary>
    public static string ValidityText(int months, bool withFigure = false)
    {
        if (months > 0 && months % 12 == 0)
        {
            var years = months / 12;
            return $"{Count(years, withFigure)} year{(years == 1 ? "" : "s")} from the date of issue";
        }
        return $"{months} month{(months == 1 ? "" : "s")} from the date of issue";
    }

    /// <summary>"Three" or "Three (3)"; the figure alone past ten.</summary>
    private static string Count(int n, bool withFigure)
    {
        var figure = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return n > 0 && n < Numbers.Length ? withFigure ? $"{Numbers[n]} ({figure})" : Numbers[n] : figure;
    }

    /// <summary>The bold start of the new design's footer (<see cref="ValidityNote"/>).</summary>
    public const string ValidityNoteLead = "Surveillance:";

    /// <summary>
    /// 2026-12-17: the new design's footer after "Surveillance:", with the level's validity and number of surveillance audits
    /// (Administration → Certification Levels): "This certificate is valid for three (3) years from the date of issue and is
    /// subject to two (2) surveillance audits during this period. Continued validity depends on the successful completion of
    /// both surveillance audits." One audit: "... one (1) surveillance audit ... of the surveillance audit."; none: the validity only.
    /// </summary>
    public static string ValidityNote(int months, int surveillances)
    {
        var validity = ValidityText(months, withFigure: true);
        var valid = $"This certificate is valid for {char.ToLowerInvariant(validity[0])}{validity[1..]}";
        if (surveillances <= 0) return valid + ".";
        var audits = $"{Count(surveillances, withFigure: true).ToLowerInvariant()} surveillance audit{(surveillances == 1 ? "" : "s")}";
        var completion = surveillances switch { 1 => "the surveillance audit", 2 => "both surveillance audits", _ => "all the surveillance audits" };
        return $"{valid} and is subject to {audits} during this period. Continued validity depends on the successful completion of {completion}.";
    }


    /// <summary>
    /// 2026-11-15: a main certification record is certified whatever its level's flow (migrations 0078, 0079, 0084): 16
    /// (only reached by certification), or 6 with its desktop certificate number or a certification phase
    /// (<see cref="IsCertificationPhase"/>: ACTIVE, UPGRADED, EXPIRED ...; only certification sets one, so an old record without
    /// its number still counts). A 6 with neither (phase PENDING, the column's default) is waiting for its visit. Never by the
    /// level's current flow: the Admin may change it while units are on the way.
    /// </summary>
    public static bool IsCertifiedRecord(int? status, string? daCertificateNo, string? certificationPhase) =>
        status == SiteCertified
        || (status == BronzeCertified && (!string.IsNullOrWhiteSpace(daCertificateNo) || IsCertificationPhase(certificationPhase)));

    /// <summary>
    /// A phase that only certification gives (migration 0084): not empty, not PENDING (MsmeCertifications.CertificationPhase's
    /// default, kept until certified) and not REJECTED (the rejection's, at 99). SQL: ISNULL(phase, 'PENDING') NOT IN
    /// ('PENDING', 'REJECTED').
    /// </summary>
    public static bool IsCertificationPhase(string? certificationPhase) =>
        certificationPhase?.Trim() is { Length: > 0 } p
        && !p.Equals("PENDING", StringComparison.OrdinalIgnoreCase) && !p.Equals("REJECTED", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Certificates/DA/{ZedId}/Bronze.pdf (certified at the desktop), Certificates/SA/{ZedId}/Silver.pdf (after a visit)
    /// (MonitoringController.GenerateCertificate). Without the record: by the level's flow.
    /// </summary>
    public static string CertificatePath(string zedId, string level, bool? atDesktop = null) =>
        $"Certificates/{(atDesktop ?? IsDesktop(level) ? "DA" : "SA")}/{zedId}/{level}.pdf";

    /// <summary>Both places a level's certificate can be (a unit has one certificate per level): the flow's first.</summary>
    public static string[] CertificatePaths(string zedId, string level) =>
        [CertificatePath(zedId, level), CertificatePath(zedId, level, !IsDesktop(level))];

    /// <summary>
    /// Surveillance certificates: Surveillance/Certificates/DA/{ZedId}/Bronze.pdf, .../SA/{ZedId}/{Level}.pdf. Written by the
    /// surveillance host (and by main when it draws a missing one from ZED_SURVEILLANCE); the storage root is shared.
    /// 2026-11-15: the folder is the surveillance round's, not the level's current main flow nor the route of the main certificate.
    /// 2026-12-18 (Admin review): by the round itself (certified at the desktop on the old Bronze steps, else after its visit), not
    /// by the level's name.
    /// </summary>
    public static string SurveillanceCertificatePath(string zedId, string level, bool atDesktop) =>
        $"Surveillance/{CertificatePath(zedId, level, atDesktop)}";

    /// <summary>PDFs/SA/{ZedId}/{Level}_Report.pdf (MonitoringController.GenerateSaRepory).</summary>
    public static string ReportPath(string zedId, string level) => $"PDFs/SA/{zedId}/{level}_Report.pdf";

    /// <summary>
    /// Surveillance/PDFs/SA/{ZedId}/{Level}_Report.pdf. The surveillance application never stored its report (the page was
    /// public and drawn on each visit); V4 keeps the drawn copy beside main's under the Surveillance folder of the shared root.
    /// </summary>
    public static string SurveillanceReportPath(string zedId, string level) => $"Surveillance/{ReportPath(zedId, level)}";

    /// <summary>
    /// Handholding milestone report, GenerateSaRepory's names under the consultancy application's PDFs/SA folder
    /// (/consultancy/PDFs/SA/...): {Level}_Report.pdf (milestone 1), _Report_PR1 (milestone 2), _Report_PR2 (milestone 3),
    /// {Level}_Reject_Report.pdf for a rejected milestone (GenerateRejectRepory). Kept under Consultancy/ in the shared root,
    /// because main's own Silver/Gold report has the same name.
    /// </summary>
    public static string MilestoneReportPath(string zedId, string level, int milestone, bool rejected) =>
        $"Consultancy/PDFs/SA/{zedId}/{level}" + (rejected ? "_Reject_Report" : milestone switch
        {
            2 => "_Report_PR1",
            3 => "_Report_PR2",
            _ => "_Report",
        }) + ".pdf";

    /// <summary>Handholding milestones of ZED_CONSULTANT (MsmeCertifications.NcCount).</summary>
    public const int Milestones = 3;

    /// <summary>"SilverMilestone2" → ("Silver", 2). Handholding is towards Silver, Gold or ZED-X (ZEDXMilestone1).</summary>
    public static bool TryMilestone(string? certification, out string level, out int milestone)
    {
        level = "";
        milestone = 0;
        var m = System.Text.RegularExpressions.Regex.Match(certification ?? "", "^(Silver|Gold|ZEDX)Milestone([1-3])$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!m.Success) return false;
        level = Level(m.Groups[1].Value)!;
        milestone = m.Groups[2].Value[0] - '0';
        return true;
    }

    /// <summary>"BronzeSurveillance" → "Bronze" (the certification names of main's Certification details page).</summary>
    public static string? SurveillanceLevel(string? certification) =>
        certification is { Length: > 12 } c && c.EndsWith("Surveillance", StringComparison.OrdinalIgnoreCase)
            ? Level(c[..^"Surveillance".Length])
            : null;

    /// <summary>MsmeCertifications.CertificationStatus of a completed milestone (CO final submit) and after the MSME accepted it on main.</summary>
    public static bool IsMilestoneCompleted(int? status) => status is SiteCertified or 100;

    /// <summary>Certificates/{ZedId}/Pledge.pdf (MsmeController.GenerateCertificate).</summary>
    public static string PledgePath(string zedId) => $"Certificates/{zedId}/Pledge.pdf";
}

/// <summary>Reads and writes generated documents under Portal:StorageRoot, in the legacy layout.</summary>
public sealed class DocumentStorage(IWebHostEnvironment env, IOptions<PortalOptions> portal)
{
    public string Root { get; } = Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));

    /// <summary>
    /// Where a report looks for the apps' photos, in order: Portal:AssessmentStorageRoot when set, then <see cref="Root"/>, as
    /// every other page (<see cref="MsmeFilePaths.AppFileRoots"/>). 2026-12-24 (full application run): the reports read
    /// <see cref="Root"/> only, so with the live layout they had no product and site photos.
    /// </summary>
    public IReadOnlyList<string> PhotoRoots { get; } =
    [
        .. new[] { portal.Value.AssessmentStorageRoot, portal.Value.StorageRoot }
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => Path.GetFullPath(Path.Combine(env.ContentRootPath, r!)))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Folder of the bundled templates (certificate backgrounds, report images).</summary>
    public string AssetsFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "Documents");

    /// <summary>
    /// Full path of an existing file: the path itself, then the same path with Certificates ⇄ Certifications
    /// swapped (the old server moved older certificates to Certifications).
    /// </summary>
    public string? Find(string relative) =>
        MsmeFilePaths.Normalise(relative) is not { } normalised ? null
        : MsmeFilePaths.StorageCandidates(normalised)
            .Select(c => MsmeFilePaths.Resolve(Root, c))
            .FirstOrDefault(p => p is not null && File.Exists(p));

    /// <summary>Full path of a relative path inside the storage root (null when the path is not acceptable).</summary>
    public string? Resolve(string relative) =>
        MsmeFilePaths.Normalise(relative) is { } normalised ? MsmeFilePaths.Resolve(Root, normalised) : null;

    /// <summary>Writes the file through a temporary file, so a half-written PDF is never served.</summary>
    public async Task WriteAsync(string relative, byte[] content, CancellationToken ct)
    {
        var full = Resolve(relative) ?? throw new ArgumentException("Invalid document path.", nameof(relative));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, content, ct);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}

/// <summary>Sends a PDF the way the old static files opened: inline in a new tab, with its file name for saving.</summary>
public static class DocumentResults
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    public static IActionResult Pdf(ControllerBase c, byte[] content, string fileName)
    {
        SetHeaders(c, fileName);
        return c.File(content, "application/pdf");
    }

    public static IActionResult PhysicalFile(ControllerBase c, string fullPath)
    {
        var fileName = Path.GetFileName(fullPath);
        SetHeaders(c, fileName);
        var type = ContentTypes.TryGetContentType(fileName, out var t) ? t : "application/octet-stream";
        return c.PhysicalFile(fullPath, type, enableRangeProcessing: true);
    }

    private static void SetHeaders(ControllerBase c, string fileName)
    {
        c.Response.Headers.XContentTypeOptions = "nosniff";
        c.Response.Headers.CacheControl = "private, no-store";
        c.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
    }
}
