using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// Read-only assessment pages of the signed-in MSME: "Basic Information &amp; Documents Upload"
/// (Views/Msme/BasicInfo.cshtml) and the Non-Conformance(s) pages (Views/Msme/NonConformances.cshtml
/// for Bronze, NonConformancesSa.cshtml for Silver/Gold).
/// <para>
/// The old views were copies of the desktop assessor's review page. Their scripts also wired up the
/// assessor and agency actions (Assessment/UpdateConfirmance, ValidateEvidence, ValidateProduct,
/// ValidateSiteExterior, SaveTimestamp, ExemptedFromAssessment, ConfirmFinalSubmit, FinalSubmit,
/// Monitoring/UpdateRemarks, UpdateOfiComments, UpdateMeetingComments, FinalSubmit) and only the Razor
/// role checks hid the buttons. None of that exists here: this API only reads, always for the ZED ID
/// in the sign-in cookie.
/// </para>
/// <para>
/// Procedures (each sends surveillance types to ZED_SURVEILLANCE itself):
/// SP_ASSESSMENT_DA_DETAILS (MsmeController.GetBasicInfo), SP_ASSESSMENT_DA_DETAILS_NC
/// (MsmeController.GetNonConformances) and, for Silver/Gold, SP_ASSESSMENT_SA_DETAILS
/// (Assessment/GetSaDetails, which the old Silver/Gold page called with the MSME's own ZED ID).
/// File columns are replaced by api/msme/assessment/.../files URLs (see MsmeEvidenceFilesController).
/// </para>
/// </summary>
[Route("api/msme/assessment")]
public sealed class MsmeAssessmentReportController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    Microsoft.Extensions.Options.IOptions<PortalOptions> portal,
    ILogger<MsmeAssessmentReportController> log) : MsmeApiController
{
    /// <summary>
    /// 2026-12-04: the help on the open NC of the NC section (read-only: the unit closes the NC in the ZED MSME app): per requirement
    /// its purpose and video, per checkpoint answered No / Partial the remark, what to do and the suggested templates (<see cref="MsmeNcHelp"/>).
    /// </summary>
    [HttpGet("{certification}/nc-help")]
    public async Task<ActionResult<MsmeNcHelp.Report>> NcHelp(string certification, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type))
            return this.Problem400("Invalid certification.");
        return await MsmeNcHelp.LoadAsync(db, ZedId, type, log, ct, Request.Host.Host);
    }

    /// <summary>A suggested template of the open NC (download); 404 for any evidence outside the unit's own open NC.</summary>
    [HttpGet("{certification}/nc-help/samples/{evidenceId:long}")]
    public async Task<IActionResult> NcHelpSample(string certification, long evidenceId, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type)) return NotFound();
        return await MsmeNcHelp.SampleAsync(this, db, MsmeFilePaths.Root(env, portal.Value), ZedId, type, evidenceId, log, ct);
    }

    [HttpGet("{certification}/basic-info")]
    public async Task<ActionResult<AssessmentReport>> BasicInfo(string certification, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type))
            return this.Problem400("Invalid certification.");

        var sets = await MsmeAssessment.LoadDesktopAsync(db, ZedId, type, ct);
        if (sets[0].FirstOrDefault() is null) return NotAvailable();
        var report = Numbered(MsmeAssessment.Desktop(sets, new AssessmentFileLinks(ZedId, type, MsmeAssessment.DesktopSource)), await NumbersAsync(type, ct));
        return report with { ProductDetails = await ProductDetailsAsync(type, ct) };
    }

    /// <summary>2026-12-29 (migration 0303): the unit's own products with the details of each; null on a case paid before.</summary>
    private async Task<IReadOnlyList<ProductBlock>?> ProductDetailsAsync(string type, CancellationToken ct)
    {
        var form = await HttpContext.RequestServices.GetRequiredService<AppForms>()
            .GetAsync(PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, ct, await AppFormUnit.ForAsync(db, ZedId, type, ct));
        return form is { ProductWise: true }
            ? ProductBlocks.Build((await ProductBlocks.RowsAsync(db, ZedId, type, ct)).Where(r => r.Source == "da" && !r.AssessorOnly).ToList(), form, null)
            : null;
    }

    [HttpGet("{certification}/non-conformances")]
    public async Task<ActionResult<NonConformanceReport>> NonConformances(string certification, CancellationToken ct)
    {
        if (!MsmeAssessment.TryCertification(certification, out var type))
            return this.Problem400("Invalid certification.");

        var desktopSets = await MsmeAssessment.LoadDesktopAsync(db, ZedId, type, ct);
        if (desktopSets[0].FirstOrDefault() is not { } main) return NotAvailable();

        var numbers = await NumbersAsync(type, ct);
        var desktop = Numbered(MsmeAssessment.Desktop(desktopSets, new AssessmentFileLinks(ZedId, type, MsmeAssessment.DesktopSource)), numbers);
        var photosBase = MsmeAssessment.PhotosBase(main);
        var ncCount = MsmeAssessment.NcCount(main);

        // One call per raised NC, like the old page (NC1 ... NC5 tabs).
        var rounds = new List<NonConformanceRound>();
        var raised = new List<MsmeNcReplies.RaisedCheckpoint>();
        for (var n = 1; n <= ncCount; n++)
        {
            var ncSets = await MsmeAssessment.LoadRoundAsync(db, ZedId, RoleId, type, n, ct);
            var round = MsmeAssessment.Round(ncSets, n, photosBase, new AssessmentFileLinks(ZedId, type, MsmeAssessment.RoundSource(n)));
            rounds.Add(round with
            {
                Sections = numbers.Numbered(round.Sections), Requirements = numbers.Numbered(round.Requirements),
                Options = numbers.Numbered(round.Options), SubOptions = numbers.Numbered(round.SubOptions), Evidences = numbers.Numbered(round.Evidences),
            });
            // 2026-12-22 (approved design msme-web-nc-design.html): the checkpoints the round raised, as the ZED MSME app shows them.
            raised.AddRange(await MsmeNcReplies.RaisedAsync(db, ZedId, type, n, round.Requirements, log, ct));
        }
        // 2026-12-22: the unit's replies per checkpoint (ZED MSME app, migration 0263), photos through this MSME's files endpoint.
        var replies = ncCount > 0
            ? await MsmeNcReplies.RepliesAsync(db, ZedId, type, ncCount, photosBase, n => new AssessmentFileLinks(ZedId, type, MsmeAssessment.RoundSource(n)), log, ct)
            : [];
        var due = ncCount > 0 ? await MsmeNcReplies.DueDateAsync(db, ZedId, type, log, ct) : null;

        var variant = await MsmeAssessment.VariantAsync(db, ZedId, type, log, ct);
        List<Dictionary<string, object?>> saEvidence = [];
        if (variant == MsmeAssessment.SiteVariant)
        {
            var saSets = await MsmeAssessment.LoadSiteAsync(db, ZedId, RoleId, type, ct);
            saEvidence = MsmeAssessment.SiteEvidencePhotos(saSets, new AssessmentFileLinks(ZedId, type, MsmeAssessment.SiteSource));
        }

        return new NonConformanceReport(type, variant, ncCount, desktop, rounds, saEvidence, raised, replies, due);
    }

    /// <summary>
    /// 2026-12-03 (migration 0126): the number each parameter of the level is shown as ("BronzeSurveillance" → Bronze). A
    /// surveillance type is answered from ZED_SURVEILLANCE by the procedures, so its numbers are the surveillance questionnaire's.
    /// </summary>
    private Task<Zed.Core.Assessment.ParameterNumbers.Map> NumbersAsync(string type, CancellationToken ct) =>
        Zed.Core.Assessment.ParameterNumbers.LoadAsync(db, NumbersMaster(type), type.Replace("Surveillance", "", StringComparison.Ordinal), null, ct);

    /// <summary>The questionnaire whose "Shown as" numbers a report of this type uses.</summary>
    internal static string NumbersMaster(string type) =>
        type.Contains("Surveillance", StringComparison.OrdinalIgnoreCase) ? SurveillanceMaster : "dbo";

    internal const string SurveillanceMaster = "ZED_SURVEILLANCE.dbo";

    /// <summary>The rows with their "ShownAs", the parameters in the order of those numbers.</summary>
    private static AssessmentReport Numbered(AssessmentReport r, Zed.Core.Assessment.ParameterNumbers.Map numbers) => r with
    {
        Sections = numbers.Numbered(r.Sections), Requirements = numbers.Numbered(r.Requirements),
        Options = numbers.Numbered(r.Options), SubOptions = numbers.Numbered(r.SubOptions), Evidences = numbers.Numbered(r.Evidences),
    };

    private ObjectResult NotAvailable() =>
        Problem(title: "No assessment details are available for this certification yet.", statusCode: StatusCodes.Status404NotFound);
}

public sealed record AssessmentReport(
    string Certification,
    // Answers of the unit (customers, energy sources, capacity, ...) and NcCount.
    Dictionary<string, object?> Assessment,
    List<Dictionary<string, object?>> Products,
    List<Dictionary<string, object?>> RawMaterials,
    List<Dictionary<string, object?>> Sections,
    List<Dictionary<string, object?>> Requirements,
    List<Dictionary<string, object?>> Options,
    List<Dictionary<string, object?>> SubOptions,
    List<Dictionary<string, object?>> Evidences,
    List<Dictionary<string, object?>> Photos,
    List<Dictionary<string, object?>> EsgCheckList)
{
    public IReadOnlyList<ProductBlock>? ProductDetails { get; init; }
}

public sealed record NonConformanceRound(
    int Number,
    List<Dictionary<string, object?>> Products,
    List<Dictionary<string, object?>> Sections,
    List<Dictionary<string, object?>> Requirements,
    List<Dictionary<string, object?>> Options,
    List<Dictionary<string, object?>> SubOptions,
    List<Dictionary<string, object?>> Evidences,
    List<Dictionary<string, object?>> Photos,
    // Silver/Gold only: product photos the MSME uploaded in reply (SaPhotos).
    List<Dictionary<string, object?>> ProductPhotos);

public sealed record NonConformanceReport(
    string Certification,
    // "da" (Bronze page) or "sa" (Silver/Gold page).
    string Variant,
    int NcCount,
    AssessmentReport Assessment,
    List<NonConformanceRound> Rounds,
    // Silver/Gold only: evidence photos of the site assessment, shown as the NC1 starting point.
    List<Dictionary<string, object?>> SaEvidencePhotos,
    // 2026-12-22: the checkpoints each round raised, the unit's reply per checkpoint (ZED MSME app) and the replies' last day (yyyy-MM-dd).
    List<MsmeNcReplies.RaisedCheckpoint>? RaisedCheckpoints = null,
    List<MsmeNcReplies.CheckpointReply>? CheckpointReplies = null,
    string? NcDueDate = null);

/// <summary>
/// Builds api URLs for the files a procedure row names and remembers them, so that the file
/// endpoint can serve exactly the files the same procedure lists for the signed-in ZED ID.
/// </summary>
public sealed class AssessmentFileLinks(string zedId, string certification, string source)
{
    public string Certification => certification;

    /// <summary>Top folders of the mobile app's upload areas (relative to the storage root).</summary>
    private static readonly string[] Roots = ["mobileapi/", "surveillancemobileapi/"];

    public HashSet<string> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The api URL for a legacy file URL (as the old page built it, or as the procedure stored it),
    /// or null when it is not an image/PDF of this ZED ID inside the mobile app folders.
    /// </summary>
    public string? Url(string? legacyUrl)
    {
        var path = Servable(legacyUrl, zedId);
        if (path is null) return null;
        Paths.Add(path);
        return $"/api/msme/assessment/{Uri.EscapeDataString(certification)}/files/{source}/" +
               string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
    }

    public static string? Servable(string? legacyUrl, string zedId)
    {
        var path = MsmeFilePaths.FromLegacy(legacyUrl);
        if (path is null || !MsmeFilePaths.IsInline(path)) return null;
        if (!Roots.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return null;
        return MsmeFilePaths.BelongsTo(path, zedId) ? path : null;
    }
}

/// <summary>Procedure calls and the columns of their rows that the two pages show.</summary>
public static class MsmeAssessment
{
    public const string DesktopProcedure = "SP_ASSESSMENT_DA_DETAILS";
    public const string RoundProcedure = "SP_ASSESSMENT_DA_DETAILS_NC";
    public const string SiteProcedure = "SP_ASSESSMENT_SA_DETAILS";

    public const string DesktopSource = "da";
    public const string SiteSource = "sa";
    public const string DesktopVariant = "da";
    public const string SiteVariant = "sa";
    public const int MaxRounds = 5;

    /// <summary>
    /// Types the old pages were opened with. CertificationDetails linked Bronze/Silver/Gold (and their
    /// surveillance, which the procedures route to ZED_SURVEILLANCE). Handholding milestones used the
    /// site assessment page instead and are not accepted here.
    /// </summary>
    /// 2026-11-08: every level of Administration → Certification Levels and its surveillance.
    private static string[] Types =>
        [.. Zed.Core.Data.LevelRegistry.Codes, .. Zed.Core.Data.LevelRegistry.Codes.Select(c => c + "Surveillance")];

    public static bool TryCertification(string? value, out string type)
    {
        type = Types.FirstOrDefault(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase)) ?? "";
        return type.Length > 0;
    }

    /// <summary>Bronze used NonConformances.cshtml, Silver and Gold NonConformancesSa.cshtml (still so for a surveillance).</summary>
    public static string Variant(string type) => type.StartsWith("Bronze", StringComparison.Ordinal) ? DesktopVariant : SiteVariant;

    /// <summary>
    /// 2026-12-18 (the user: "whatever Admin said … if desktop plus on-site, desktop plus on-site"): a level's page by its case's own
    /// flow (migration 0117), Bronze included: Desktop only gets the desktop page, a flow with a visit the site page and its photos.
    /// A surveillance keeps <see cref="Variant(string)"/>.
    /// </summary>
    public static async Task<string> VariantAsync(ISqlExecutor db, string zedId, string type, ILogger log, CancellationToken ct) =>
        type.EndsWith("Surveillance", StringComparison.Ordinal) ? Variant(type)
        : await CertLevels.CaseFlows.IsDesktopAsync(db, zedId, type, log, ct) ? DesktopVariant : SiteVariant;

    public static string RoundSource(int n) => "nc" + n.ToString(CultureInfo.InvariantCulture);

    // ----- procedure calls (parameters as the legacy actions sent them, ZED ID from the cookie) -----

    /// <summary>MsmeController.GetBasicInfo: ZedId and Certification only (the procedure then treats the caller as the MSME).</summary>
    public static Task<ResultSets> LoadDesktopAsync(ISqlExecutor db, string zedId, string type, CancellationToken ct) =>
        db.QueryProcMultipleAsync(DesktopProcedure, new { ZedId = zedId, Certification = type }, ct);

    /// <summary>MsmeController.GetNonConformances: the MSME as UserId with RoleId 5 (only that round's own evidences).</summary>
    public static Task<ResultSets> LoadRoundAsync(ISqlExecutor db, string zedId, string roleId, string type, int n, CancellationToken ct) =>
        db.QueryProcMultipleAsync(RoundProcedure, new { ZedId = zedId, Certification = type, NcCount = n, UserId = zedId, RoleId = roleId }, ct);

    /// <summary>Assessment/GetSaDetails as the Silver/Gold NC page called it (its own ZED ID, UserId and RoleId).</summary>
    public static Task<ResultSets> LoadSiteAsync(ISqlExecutor db, string zedId, string roleId, string type, CancellationToken ct) =>
        db.QueryProcMultipleAsync(SiteProcedure, new { ZedId = zedId, Certification = type, UserId = zedId, RoleId = roleId }, ct);

    // ----- shaping -----

    private static readonly string[] AssessmentFields =
    [
        "Certification", "NcCount", "AuditsConducted", "DomesticCustomers", "InternationalCustomers",
        "RawMaterialImported", "OutsourcedProcesses", "EnergySources",
        "ManufacturingCapacityValue", "ManufacturingCapacityUnits", "MonthlyUtilizationValue", "MonthlyUtilizationUnits",
    ];
    private static readonly string[] ProductFields = ["Id", "ProductName", "Exported"];
    private static readonly string[] RawMaterialFields = ["RawMaterialName", "Percentage", "CountryName"];
    private static readonly string[] SectionFields = ["SectionCode", "SectionName", "iButton"];
    // RequirementName (2026-11-12): the requirement card's title.
    private static readonly string[] RequirementFields = ["SectionCode", "RequirementCode", "RequirementName"];
    private static readonly string[] OptionFields = ["SectionCode", "RequirementCode", "OptionCode", "OptionName"];
    private static readonly string[] SubOptionFields = ["SectionCode", "RequirementCode", "OptionCode", "SubOptionName"];
    private static readonly string[] EvidenceFields = ["SectionCode", "RequirementCode", "EvidenceName", "GeneratedTime"];
    private static readonly string[] PhotoFields = ["PhotoType", "ProductId", "PhotoExtension", "TimeStamp", "CreatedDate", "UpdatedDate", "AssessorRemarks"];
    private static readonly string[] EsgFields = ["Code", "Question", "Answer", "IfYesQuestion", "IfYesAnswer", "IfNoQuestion", "IfNoAnswer", "CheckListType"];

    private static readonly string[] RoundProductFields =
        ["Id", "ProductName", "ProductParentId", "PreviousAssessorRemarks", "PreviousAssessorUpdatedDate", "MsmeRemarks", "MsmeUpdatedDate"];
    private static readonly string[] RoundRequirementFields =
        ["SectionCode", "RequirementCode", "RequirementName", "PreviousAssessorRemarks", "PreviousAssessorUpdatedDate", "MsmeComments", "MsmeUpdatedDate"];
    private static readonly string[] RoundPhotoFields = [.. PhotoFields, "MsmeRemarks"];
    private static readonly string[] RoundProductPhotoFields = ["ProductId", "ProductParentId", "TimeStamp", "CreatedDate"];
    private static readonly string[] SiteEvidenceFields = ["Name", "SectionCode", "RequirementCode", "GeneratedTime"];

    /// <summary>
    /// SP_ASSESSMENT_DA_DETAILS: 0 assessment, 1 products, 2 raw materials, 3 sections, 4 requirements,
    /// 5 options, 6 sub-options, 7 evidences, 8 photos. The ESG checklist set moves with the
    /// certification and database (the old page read Table11 or Table22), so it is found by its columns.
    /// </summary>
    public static AssessmentReport Desktop(ResultSets sets, AssessmentFileLinks links)
    {
        var main = sets[0].FirstOrDefault();
        var photosBase = PhotosBase(main);

        var products = sets[1].Select(r =>
        {
            var row = Pick(r, ProductFields);
            var description = r.Text("ProductDescriptionPhoto");
            row["PhotoUrl"] = links.Url(File(photosBase, r, "BasicInfo", r.Text("ProductPhoto")));
            // The old page showed the label photo as a PDF link or an image depending on its name.
            row["DescriptionType"] = description.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf"
                : description.Contains(".jpg", StringComparison.OrdinalIgnoreCase) ? "image" : null;
            row["DescriptionUrl"] = row["DescriptionType"] is null ? null : links.Url(File(photosBase, r, "BasicInfo", description));
            return row;
        }).ToList();

        return new AssessmentReport(
            links.Certification,
            Pick(main, AssessmentFields),
            products,
            Rows(sets[2], RawMaterialFields),
            Rows(sets[3], SectionFields),
            Rows(sets[4], RequirementFields),
            Rows(sets[5], OptionFields),
            Rows(sets[6], SubOptionFields),
            Evidences(sets[7], photosBase, links),
            Photos(sets[8], PhotoFields, photosBase, links),
            Rows(FindSet(sets, 10, "CheckListType", "Question"), EsgFields));
    }

    /// <summary>
    /// SP_ASSESSMENT_DA_DETAILS_NC: 0 products, 1 sections, 2 requirements, 3 options, 4 sub-options,
    /// 5 evidences, 6 site exterior photos, 7 assessor remarks (not shown), 8 earlier products,
    /// 9 (Silver/Gold) product photos. File addresses use the assessment's PhotosBasePath like the old page.
    /// </summary>
    public static NonConformanceRound Round(ResultSets sets, int number, string photosBase, AssessmentFileLinks links) =>
        new(number,
            Rows(sets[0], RoundProductFields),
            Rows(sets[1], SectionFields),
            Rows(sets[2], RoundRequirementFields),
            Rows(sets[3], OptionFields),
            Rows(sets[4], SubOptionFields),
            Evidences(sets[5], photosBase, links),
            Photos(sets[6], RoundPhotoFields, photosBase, links),
            sets[9].Count > 0
                ? sets[9].Select(r =>
                {
                    var row = Pick(r, RoundProductPhotoFields);
                    row["IsPdf"] = r.Text("Photo").Contains("pdf", StringComparison.OrdinalIgnoreCase);
                    row["FileUrl"] = links.Url(r.Text("Photo"));
                    return row;
                }).ToList()
                : ReplyProductPhotos(sets[0], photosBase, links));

    /// <summary>
    /// 2026-12-23: the new product photos of a round without set 9 (Bronze, and every Desktop only case): the products' own file
    /// names (SP_APP_MSME_INSERT_PRODUCT_INFO), which the page did not show.
    /// </summary>
    private static List<Dictionary<string, object?>> ReplyProductPhotos(IReadOnlyList<IDictionary<string, object?>> products, string photosBase, AssessmentFileLinks links) =>
        products.SelectMany(r => new[] { r.Text("ProductPhoto"), r.Text("ProductDescriptionPhoto") }.Where(f => f.Length > 0).Select(f =>
            new Dictionary<string, object?>
            {
                ["ProductId"] = r.TryGetValue("Id", out var id) ? id : null,
                ["ProductParentId"] = r.TryGetValue("ProductParentId", out var parent) ? parent : null,
                ["TimeStamp"] = null,
                ["CreatedDate"] = r.TryGetValue("MsmeUpdatedDate", out var sent) ? sent : null,
                ["IsPdf"] = f.Contains(".pdf", StringComparison.OrdinalIgnoreCase),
                ["FileUrl"] = links.Url(File(photosBase, r, "BasicInfo", f)),
            })).ToList();

    /// <summary>SP_ASSESSMENT_SA_DETAILS set 7: evidence photos linked to requirements (Photo holds the full address).</summary>
    public static List<Dictionary<string, object?>> SiteEvidencePhotos(ResultSets sets, AssessmentFileLinks links) =>
        sets[7].Select(r =>
        {
            var row = Pick(r, SiteEvidenceFields);
            row["IsPdf"] = r.Text("Photo").Contains("pdf", StringComparison.OrdinalIgnoreCase);
            row["FileUrl"] = links.Url(r.Text("Photo"));
            return row;
        }).ToList();

    /// <summary>
    /// The files one source lists for the ZED ID (what the page can link to), or null for an unknown source.
    /// </summary>
    public static async Task<HashSet<string>?> ListFilesAsync(ISqlExecutor db, string zedId, string roleId, string type, string source, CancellationToken ct)
    {
        var links = new AssessmentFileLinks(zedId, type, source);
        if (source == DesktopSource)
        {
            Desktop(await LoadDesktopAsync(db, zedId, type, ct), links);
            return links.Paths;
        }
        if (source == SiteSource)
        {
            if (await VariantAsync(db, zedId, type, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct) != SiteVariant) return null;
            SiteEvidencePhotos(await LoadSiteAsync(db, zedId, roleId, type, ct), links);
            return links.Paths;
        }
        if (source.Length == 3 && source.StartsWith("nc", StringComparison.Ordinal) &&
            int.TryParse(source.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxRounds)
        {
            var main = (await LoadDesktopAsync(db, zedId, type, ct))[0].FirstOrDefault();
            if (main is null || n > NcCount(main)) return [];
            Round(await LoadRoundAsync(db, zedId, roleId, type, n, ct), n, PhotosBase(main), links);
            // 2026-12-22: and the round's checkpoint reply photos (ZED MSME app, migration 0263) the NC page shows.
            await MsmeNcReplies.AddPhotosAsync(db, zedId, type, n, PhotosBase(main), links, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct);
            return links.Paths;
        }
        return null;
    }

    /// <summary>MsmeCertifications.NcCount, limited to the five rounds the page has tabs for.</summary>
    public static int NcCount(IDictionary<string, object?>? main) =>
        int.TryParse(main?.Text("NcCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 0, MaxRounds) : 0;

    /// <summary>
    /// "https://…/mobileapi/Photos/" or ".../CertifiedPhotos/" (surveillance: /surveillancemobileapi/),
    /// chosen by the procedure from MsmeCertifications.PhotosPath.
    /// </summary>
    public static string PhotosBase(IDictionary<string, object?>? main) => main?.Text("PhotosBasePath") ?? "";

    private static List<Dictionary<string, object?>> Evidences(IReadOnlyList<IDictionary<string, object?>> rows, string photosBase, AssessmentFileLinks links) =>
        rows.Select(r =>
        {
            var row = Pick(r, EvidenceFields);
            row["FileUrl"] = links.Url(File(photosBase, r, "Evidences", r.Text("EvidenceId") + ".pdf"));
            return row;
        }).ToList();

    /// <summary>Selfie and site exterior photos are {PhotoId}.jpg in their folder; product photos BasicInfo/{PhotoId}.{PhotoExtension}.</summary>
    private static List<Dictionary<string, object?>> Photos(IReadOnlyList<IDictionary<string, object?>> rows, string[] fields, string photosBase, AssessmentFileLinks links) =>
        rows.Select(r =>
        {
            var row = Pick(r, fields);
            var type = r.Text("PhotoType");
            row["FileUrl"] = type switch
            {
                "Selfie" or "SiteExteriorPhotos" => links.Url(File(photosBase, r, type, r.Text("PhotoId") + ".jpg")),
                "ProductPhotos" or "ProductDescriptionPhotos" => links.Url(File(photosBase, r, "BasicInfo", r.Text("PhotoId") + "." + r.Text("PhotoExtension"))),
                _ => null,
            };
            return row;
        }).ToList();

    /// <summary>
    /// {PhotosBasePath}{ZedId}/{Certification}/{folder}/{name}, as the old page concatenated it. Each part
    /// from a row must be one plain segment (no separators or dot segments, which a URL parser would resolve).
    /// </summary>
    private static string? File(string photosBase, IDictionary<string, object?> row, string folder, string name)
    {
        string[] parts = [row.Text("ZedId"), row.Text("Certification"), name];
        if (photosBase.Length == 0 || parts.Any(p => p.Length == 0 || p.Contains("..", StringComparison.Ordinal) ||
                p.IndexOfAny(['/', '\\', '?', '#', '%']) >= 0))
            return null;
        return $"{photosBase}{parts[0]}/{parts[1]}/{folder}/{name}";
    }

    private static IReadOnlyList<IDictionary<string, object?>> FindSet(ResultSets sets, int from, params string[] columns)
    {
        for (var i = from; i < sets.Count; i++)
            if (sets[i].FirstOrDefault() is { } first && columns.All(first.ContainsKey))
                return sets[i];
        return [];
    }

    private static List<Dictionary<string, object?>> Rows(IReadOnlyList<IDictionary<string, object?>> rows, string[] fields) =>
        rows.Select(r => Pick(r, fields)).ToList();

    /// <summary>Copies the listed columns (null when the procedure did not return them).</summary>
    private static Dictionary<string, object?> Pick(IDictionary<string, object?>? row, string[] fields) =>
        fields.ToDictionary(f => f, f => row is not null && row.TryGetValue(f, out var v) && v is not DBNull ? v : null);
}
