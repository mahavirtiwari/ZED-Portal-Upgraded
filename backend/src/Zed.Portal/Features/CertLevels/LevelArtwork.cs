using Zed.Core.Data;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// The artwork of a level's documents (2026-11-08, generic levels): the certificate background (the built-in levels'
/// Assets/Documents/{Da|Sa}{Level}.jpg) and the report's level picture (Assets/Documents/Level{Level}.png). The Admin
/// uploads them for a V4 level on Administration → Certification Levels; they are kept as
/// Uploads/Levels/Artwork/{Code}_certificate.{jpg|png} and {Code}_report.{jpg|png} under Portal:StorageRoot (shared by the
/// hosts) and read before the bundled files. Bronze, Silver and Gold always use their bundled artwork.
/// 2026-12-02 (the user: "provision to upload the design in admin login for all flow type"): a certificate design per level and
/// assessment flow (<see cref="LevelFlows.Flows"/>), for every level, Bronze, Silver, Gold and ZED-X included, kept as
/// Uploads/Levels/Artwork/{Code}_{Flow}_certificate.{jpg|png}. A case is certified on the design of its level and its own flow
/// (<see cref="CaseFlows"/>), else the level's upload above, else the bundled artwork (<see cref="Design"/>). The texts keep the
/// layout of today's certificate of that level and flow (<see cref="LayoutDesktop"/>). Surveillance certificates keep their own
/// backgrounds (Assets/Documents/Surveillance).
/// </summary>
public static class LevelArtwork
{
    public const string Certificate = "certificate";
    public const string Report = "report";
    public static readonly string[] Kinds = [Certificate, Report];
    private static readonly string[] Extensions = [".jpg", ".png"];

    public static string? Kind(string? kind) => Kinds.FirstOrDefault(k => string.Equals(k, kind?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Relative(string code, string kind, string extension) => $"Uploads/Levels/Artwork/{code}_{kind}{extension}";

    /// <summary>The uploaded file of a V4 level (null for Bronze / Silver / Gold, or when none was uploaded).</summary>
    public static string? Uploaded(string storageRoot, string code, string kind)
    {
        if (LevelRegistry.IsLegacy(code) || !LevelRegistry.CodePattern().IsMatch(code)) return null;
        return Extensions.Select(e => Msme.MsmeFilePaths.Resolve(storageRoot, Relative(code, kind, e)))
            .FirstOrDefault(p => p is not null && File.Exists(p));
    }

    /// <summary>The bundled certificate background of the level for an assessment mode (null when there is none).</summary>
    public static string? BundledCertificate(string assetsFolder, string code, bool desktop) =>
        Path.Combine(assetsFolder, (desktop ? "Da" : "Sa") + code + ".jpg") is var p && File.Exists(p) ? p : null;

    /// <summary>The bundled report picture of the level (null when there is none).</summary>
    public static string? BundledReport(string assetsFolder, string code) =>
        Path.Combine(assetsFolder, $"Level{code}.png") is var p && File.Exists(p) ? p : null;

    /// <summary>The certificate background in force: the uploaded one, else the bundled one.</summary>
    public static string? CertificateTemplate(string storageRoot, string assetsFolder, string code, bool desktop) =>
        Uploaded(storageRoot, code, Certificate) ?? BundledCertificate(assetsFolder, code, desktop);

    /// <summary>The built-in background whose size (and layout) an uploaded certificate background must have.</summary>
    public static string SizeReference(string assetsFolder, bool desktop) => Path.Combine(assetsFolder, desktop ? "DaBronze.jpg" : "SaGold.jpg");

    /// <summary>Both pictures are there: the certificate background, and the report's picture (uploaded, bundled, or the level's logo).</summary>
    /// <param name="flow">The level's flow: a design uploaded for it counts too (2026-12-02).</param>
    public static bool Ready(string storageRoot, string assetsFolder, CertificationLevel level, string? flow = null)
    {
        var desktop = level.AssessmentMode == CertificationLevels.Desktop;
        var certificate = CertificateTemplate(storageRoot, assetsFolder, level.Code, desktop) is not null || FlowUploaded(storageRoot, level.Code, flow) is not null;
        var report = Uploaded(storageRoot, level.Code, Report) is not null || BundledReport(assetsFolder, level.Code) is not null
            || (level.LogoPath is { Length: > 0 } logo && Msme.MsmeFilePaths.Resolve(storageRoot, logo) is { } l && File.Exists(l));
        return certificate && report;
    }

    // ------------------------------------------------------------------ certificate designs per flow (2026-12-02)

    /// <summary>Where the design comes from: uploaded for the flow, the level's own upload (V4 levels), the portal's bundled artwork, or none.</summary>
    public const string FromFlow = "flow", FromLevel = "level", FromBuiltIn = "builtin", FromNone = "none";

    /// <summary>A flow in its canonical spelling (<see cref="LevelFlows.Flows"/>); null for anything else.</summary>
    public static string? Flow(string? flow) => LevelFlows.Flows.FirstOrDefault(f => string.Equals(f, flow?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string FlowRelative(string code, string flow, string extension) => $"Uploads/Levels/Artwork/{code}_{flow}_certificate{extension}";

    /// <summary>The design uploaded for the level and flow (any level, Bronze / Silver / Gold too); null when none.</summary>
    public static string? FlowUploaded(string storageRoot, string code, string? flow)
    {
        if (!LevelRegistry.CodePattern().IsMatch(code) || Flow(flow) is not { } f) return null;
        return Extensions.Select(e => Msme.MsmeFilePaths.Resolve(storageRoot, FlowRelative(code, f, e)))
            .FirstOrDefault(p => p is not null && File.Exists(p));
    }

    /// <summary>At least one flow of the level has an uploaded design (the certificate then reads the case's flow).</summary>
    public static bool HasFlowDesigns(string storageRoot, string code) => LevelFlows.Flows.Any(f => FlowUploaded(storageRoot, code, f) is not null);

    /// <summary>
    /// The text layout (DaCertification.json when true, SaCertification.json) of the level's certificate for a flow, as the
    /// certificate has picked it so far: Bronze, Silver and Gold by their own artwork whatever the flow (Bronze desktop, Silver and
    /// Gold site); the other levels by the flow (Desktop only = desktop).
    /// </summary>
    public static bool LayoutDesktop(string assetsFolder, string code, string flow) =>
        Documents.DocumentLevels.IsBuiltIn(code) ? File.Exists(Path.Combine(assetsFolder, "Da" + code + ".jpg")) : flow == LevelFlows.Desktop;

    /// <param name="Path">The picture (null when the level has none).</param>
    /// <param name="Source"><see cref="FromFlow"/>, <see cref="FromLevel"/>, <see cref="FromBuiltIn"/> or <see cref="FromNone"/>.</param>
    /// <param name="Desktop">The text layout the picture is drawn with (<see cref="LayoutDesktop"/>).</param>
    public sealed record FlowDesign(string? Path, string Source, bool Desktop);

    /// <summary>
    /// The certificate background of a case of the level certified on this flow: 1. the design uploaded for the level and flow;
    /// 2. the level's own upload (V4 levels); 3. the bundled artwork of the layout (a V4 level with only the other layout's
    /// bundled artwork takes that one, as before).
    /// </summary>
    public static FlowDesign Design(string storageRoot, string assetsFolder, string code, string flow)
    {
        var desktop = LayoutDesktop(assetsFolder, code, flow);
        if (FlowUploaded(storageRoot, code, flow) is { } own) return new(own, FromFlow, desktop);
        if (Uploaded(storageRoot, code, Certificate) is { } level) return new(level, FromLevel, desktop);
        if (BundledCertificate(assetsFolder, code, desktop) is { } bundled) return new(bundled, FromBuiltIn, desktop);
        if (!Documents.DocumentLevels.IsBuiltIn(code) && BundledCertificate(assetsFolder, code, !desktop) is { } other) return new(other, FromBuiltIn, !desktop);
        return new(null, FromNone, desktop);
    }
}
