using System.Data;
using System.Globalization;
using System.Text.Json.Serialization;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// The site assessor's remote assessment of a unit: Views/Remote/Index.cshtml, reached from the
/// "ASSESS" link of the Remote/Onsite Assessment list for units allotted in "Remote Assessment" mode. Port of
/// RemoteController Index (SP_ASSESSMENT_DA_DETAILS + SP_ASSESSMENT_SA_DETAILS through
/// Assessment/GetDaDetails and GetSaDetails), UpdateStartAssessmentStatus (SP_ASSESSMENT_RA_UPDATE_JOIN_ROOM_STATUS; now <see cref="Start"/>),
/// UpdateBasicInfo (SP_ASSESSMENT_RA_UPDATE_BASIC_INFO), UpdateConfirmance (SP_ASSESSMENT_RA_UPDATE_REQUIREMENT),
/// ValidateProduct (SP_ASSESSMENT_RA_UPDATE_PRODUCT), ValidateSiteExterior (SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR),
/// UpdateComments (SP_ASSESSMENT_RA_UPDATE_COMMENTS), AddParticipant (SP_ASSESSMENT_RA_ADD_PARTICIPANT),
/// SaveCapturedPhoto / GetUpdatedPhoto (SP_ASSESSMENT_RA_UPDATE_PHOTOS / _GET_UPDATED_PHOTOS; 2026-12-14 the user: the old
/// DeletePhoto is not ported, no photo is deleted on the web), ConfirmFinalSubmit (SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT) and FinalSubmit (SP_ASSESSMENT_RA_FINAL_SUBMIT).
/// <para>
/// The old controller had no sign-in check at all: anyone could mint a video token for any unit's room,
/// change its assessment and final-submit it (which issues the certification number when no NC is raised).
/// Here: desktop assessors with the site verification sub-role only; the unit must be allotted in remote
/// mode and the caller must be its lead assessor (the co-assessor can view); changes only while the remote
/// assessment is open (status 9 or 13, when the old page let it in); every id must belong to the unit;
/// uploaded photos are decoded, type-checked and stored under server-chosen names;
/// photos are served through <see cref="File"/>; the final submit re-runs the procedure's checks and the
/// NC decision comes from the procedure, not the browser.
/// </para>
/// <para>
/// There is no video call any more (the Twilio video room of the old "Start Assessment" was removed): the assessor uploads
/// the photos as JPEG files. The lead assessor's "Start Assessment" (<see cref="Start"/>), or the first change when it was skipped,
/// marks the assessment started (JoinRoomStatus, which opens Proceed for the unit and the assessment lists count by).
/// </para>
/// <para>
/// NC rounds (the old SaDetails page's NC tabs): once the MSME has answered the current NC round (status 14,
/// Nc{n}Status 2) the lead assessor reviews that round's products, site exterior photos and requirements here and
/// final-submits again: all conforming closes the NCs (status 15), anything not conforming raises the next round
/// (SP_ASSESSMENT_RA_FINAL_SUBMIT). Only the round's own rows can be changed then (<see cref="InCurrentRound"/>), nothing of
/// the first assessment. One final submit at a time (<see cref="FinalSubmitLock"/>): a second click must not run the procedure
/// on the round the first one just raised.
/// </para>
/// <para>
/// Surveillance (ZEDCS_SURVEILLANCE Remote/Index, Silver/Gold surveillance held on an external video meeting): the page
/// opens for units allotted as "Onsite Assessment" (shown as Remote), at status 9 or 13.
/// Instead the details carry the agency's meeting link (Join button) and the closing meeting's recording links (up to
/// 6, <see cref="AddRecordingLink"/>); the opening/closing meeting photos and the assessor's selfie are uploaded files,
/// stored with the legacy names under <c>surveillancemobileapi/SaPhotos/{ZedId}/{Certification}</c> and recorded
/// through the site-assessor photo procedure SP_APP_SA_SAVE_PHOTOS, as the old page did through the mobile
/// SA/SaveCapturedPhoto (no sign-in, paths from the request: S9). "From Site Tour" passes the app photo's address in
/// the form the surveillance SP_ASSESSMENT_RA_UPDATE_PHOTOS expects.
/// </para>
/// <para>
/// 2026-12-04 (one case open in several windows; <see cref="EditConflicts"/>): every change of the lead assessor and the final
/// submit need the window's edit lease (<see cref="Lease"/>, checked before the first-change side effect); the answer saves send
/// the versions of the details (<c>versions</c>) and the final submit the digest of its confirm step's summary.
/// </para>
/// </summary>
[Route("api/staff/remote/{zedId}/{certification}")]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[StaffRoles(UserRole.DesktopAssessor)]
[SubRole(SubRoles.SiteVerification)]
[EditConflicts]
public sealed partial class RemoteAssessmentController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    PortalHost host,
    ILogger<RemoteAssessmentController> log) : StaffApiController
{
    public const string RemoteMode = "Remote Assessment";
    public const string OnsiteMode = "Onsite Assessment";

    /// <summary>Surveillance: at most this many recording links (the old page hid "Add Recording Link" at 6).</summary>
    public const int MaxRecordingLinks = 6;

    /// <summary>Surveillance: the remote assessment runs on the agency's meeting link.</summary>
    private bool MeetingMode => host.System == PortalSystem.Surveillance;

    private sealed record LinkRow(string? MeetingLink);

    /// <summary>Main (migration 0073): the remote assessment's meeting link; null before the migration or when none.</summary>
    private async Task<string?> MainMeetingLinkAsync(string zedId, string level, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<LinkRow>("SELECT MeetingLink FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification;",
                new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault();
            return Staff.SiteAssessment.AssessmentInputs.WebLink(row?.MeetingLink, 5000);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Meeting link of {ZedId} {Level} not read (is migration 0073 applied?)", zedId, level);
            return null;
        }
    }

    public sealed record SitePhotoRow(string? SitePhotoPath);

    /// <summary>The address of the Remote Assessment form's site photo (stored as the selfie: <c>/Photos\{ZedId}\{level}\RA\…</c>).</summary>
    private async Task<string?> SitePhotoUrlAsync(string zedId, string level, CancellationToken ct)
    {
        try
        {
            var path = (await db.QuerySqlAsync<SitePhotoRow>(SitePhotoSql, new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault()?.SitePhotoPath;
            return string.IsNullOrWhiteSpace(path) ? null : RemoteFiles.Url(zedId, level, "/mobileapi/" + path.TrimStart('/', '\\'));
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Remote site photo of {ZedId} {Level} not read (is migration 0120 applied?)", zedId, level);
            return null;
        }
    }

    /// <summary>
    /// One final submit at a time: the procedure reads NcCount and the round's answers without locks, so two submits in a row
    /// raised NC n and then, on the fresh round with nothing answered "No", closed it and issued the certification number.
    /// The record is checked again inside the lock.
    /// </summary>
    private const string FinalSubmitLock = "remote-final-submit";
    public static string[] Levels => Staff.SiteAssessment.AssessmentInputs.SiteLevels;

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    // ----- columns the page shows (the procedures return whole rows) -----

    private static readonly string[] MsmeFields =
    [
        "ZedId", "Certification", "EnterpriseName", "PUnitName", "UdyogAadharNo", "PlantAddress", "DaAllocationDate", "DaVerificationDate",
        "DesktopAssessorId", "DesktopAssessorName", "AssessmentDate", "CertificationStatus", "NcCount", "AssessorRemarks", "SaAssessorRemarks", "IsSaVerified",
        "AuditsConducted", "DomesticCustomers", "InternationalCustomers", "RawMaterialImported", "OutsourcedProcesses", "EnergySources",
        "ManufacturingCapacityUnits", "ManufacturingCapacityValue", "MonthlyUtilizationUnits", "MonthlyUtilizationValue",
        "SaAuditsConducted", "SaDomesticCustomers", "SaInternationalCustomers", "SaOutsourcedProcesses", "SaEnergySources",
        "SaManufacturingCapacityUnits", "SaManufacturingCapacityValue", "SaMonthlyUtilizationUnits", "SaMonthlyUtilizationValue",
        // 2026-12-01: the site assessor's answer (SA app), shown beside the unit's; the remote page does not change it.
        "SaRawMaterialImported",
    ];

    /// <summary>Surveillance overview: "Surveillance Assessor Name" (the lead assessor; SiteAssessorName is Users.UserName).</summary>
    private static readonly string[] SurveillanceMsmeFields = ["SiteAssessorId", "SiteAssessorName"];

    /// <summary>ProductDescOpenedTime: the description was opened (SP_ASSESSMENT_DA_UPDATE_TIMESTAMP), the PDF icon turns blue.</summary>
    private static readonly string[] ProductFields =
        ["Id", "ProductName", "Exported", "IsVerified", "AssessorRemarks", "IsSaVerified", "SaAssessorRemarks", "ProductDescOpenedTime"];
    private static readonly string[] RawMaterialFields = ["ModeOfAssessment", "RawMaterialName", "Percentage", "CountryName"];
    private static readonly string[] SectionFields = ["Id", "SectionCode", "SectionName", "iButton", "IsAssessmentExcempted", "OfiComments"];
    private static readonly string[] RequirementFields = ["Id", "SectionCode", "RequirementCode", "RequirementName", "Conformance", "AssessorRemarks", "SaConformance", "SaAssessorRemarks"];
    private static readonly string[] OptionFields = ["SectionCode", "RequirementCode", "OptionCode", "OptionName"];
    private static readonly string[] SubOptionFields = ["SectionCode", "RequirementCode", "OptionCode", "SubOptionCode", "SubOptionName"];
    private static readonly string[] EvidenceFields = ["Id", "SectionCode", "RequirementCode", "EvidenceName", "IsVerified", "AssessorRemarks"];
    // 2026-12-17: with where the MSME app took the photo (MsmePhotos.Latitude / Longitude).
    private static readonly string[] DaPhotoFields = ["Id", "PhotoType", "IsVerified", "AssessorRemarks", "Latitude", "Longitude"];

    /// <summary>Remote answers of the Basic Info tab (SP_ASSESSMENT_RA_UPDATE_BASIC_INFO columns the page offers; Yes/No ones marked).</summary>
    public static readonly IReadOnlyDictionary<string, bool> BasicInfoColumns = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["SaAuditsConducted"] = true,
        ["SaDomesticCustomers"] = false,
        ["SaInternationalCustomers"] = false,
        ["SaOutsourcedProcesses"] = false,
        ["SaEnergySources"] = false,
        ["SaManufacturingCapacityUnits"] = false,
        ["SaManufacturingCapacityValue"] = false,
        ["SaMonthlyUtilizationUnits"] = false,
        ["SaMonthlyUtilizationValue"] = false,
    };

    /// <summary>The columns of <see cref="BasicInfoColumns"/> that hold 50 characters.</summary>
    internal static readonly IReadOnlySet<string> ShortBasicInfoColumns = new HashSet<string>(StringComparer.Ordinal)
    {
        "SaManufacturingCapacityUnits", "SaManufacturingCapacityValue", "SaMonthlyUtilizationUnits", "SaMonthlyUtilizationValue",
    };

    /// <summary>2026-12-14 (the user): no photo is deleted on the web, so a photo has no remove button (it had <c>Deletable</c>).</summary>
    public sealed record RemotePhoto(long Id, string? Name, string? Url)
    {
        /// <summary>2026-12-03 (the owner): when and where the photo was taken, shown on one line under it (null when unknown).</summary>
        public string? CreatedDate { get; init; }
        /// <summary>2026-12-30 (rule 59): the phone's own time of a site tour picture, which the unit may send later.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TakenAt { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
    }
    public sealed record Meeting(long Id, string? Comments, IReadOnlyList<Dictionary<string, object?>> Participants, IReadOnlyList<RemotePhoto> Photos);
    public sealed record Selfie(string? Url, string? RepresentativeName, string? Designation)
    {
        /// <summary>2026-11-28 (migration 0120): the site exterior photo the ZED MSME app's Remote Assessment form sent with the selfie.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SitePhotoUrl { get; init; }
    }

    /// <summary>The site photo on the unit's latest selfie row (MsmeSelfies.SitePhotoPath, migration 0120).</summary>
    internal const string SitePhotoSql =
        "SELECT TOP (1) SitePhotoPath FROM dbo.MsmeSelfies WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";
    /// <param name="CanAssess">The lead while the assessment is open; the co-assessor (2026-12-29) until the own part is submitted.</param>
    public sealed record Permissions(bool IsLeadAssessor, bool CanAssess);

    public sealed record RecordingLink(long Id, string Url);

    public sealed record RemoteDetails(
        string ZedId,
        string Certification,
        Dictionary<string, object?> Msme,
        IReadOnlyList<Dictionary<string, object?>> Products,
        IReadOnlyList<Dictionary<string, object?>> RawMaterials,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Dictionary<string, object?>> Evidences,
        IReadOnlyList<Dictionary<string, object?>> DaPhotos,
        Dictionary<string, object?>? Location,
        IReadOnlyList<RemotePhoto> SiteExteriorPhotos,
        IReadOnlyList<RemotePhoto> SiteTourPhotos,
        Meeting? OpenMeeting,
        Meeting? CloseMeeting,
        IReadOnlyList<Selfie> Selfies,
        Permissions Permissions)
    {
        /// <summary>Surveillance only: the remote assessment is held on <see cref="MeetingLink"/> (null on Main).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? UsesMeetingLink { get; init; }

        /// <summary>Main only: an onsite unit reviewed after the SA app's closing meeting (no video call).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OnsiteReview { get; init; }

        /// <summary>Surveillance only: the agency's meeting link, when it is an http/https address.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MeetingLink { get; init; }

        /// <summary>Surveillance only: recording links of the closing meeting (http/https only).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<RecordingLink>? RecordingLinks { get; init; }

        /// <summary>2026-12-29: a case with two assessors: the co-assessor's parameters of the round and whether that part is submitted.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CoAssessorPart? CoAssessor { get; init; }

        /// <summary>2026-12-29: a main remote assessment's start, and what the unit has sent from its app (null for every other case).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RemoteStart? Start { get; init; }

        /// <summary>The checkpoints of the requirements, by MsmeRequirements.Id, with the desktop and site answers (migration 0039).</summary>
        public IReadOnlyList<CheckpointAnswers.Checkpoint> Checkpoints { get; init; } = [];

        /// <summary>2026-12-30 (rule 59): what the checkpoint cards need of a case paid since; null on an earlier one.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public EvidenceRule? EvidenceRule { get; init; }

        /// <summary>
        /// An open NC round (status 14): its number and whether the MSME has submitted its answers. The round's rows come
        /// from the site details (api/staff/site-review, NcRounds); the changes are made through this controller.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NcReview? Nc { get; init; }

        /// <summary>The level's certificate validity in months (Administration → Certification Levels, main's): the Instructions tab says it.</summary>
        public int ValidityMonths { get; init; } = Documents.DocumentLevels.DefaultValidityMonths;

        /// <summary>The level's number of surveillances in a certification cycle (Administration → Certification Levels, main's).</summary>
        public int SurveillanceCount { get; init; } = CertLevels.SurveillanceSchedule.Default.Count;

        /// <summary>The level's name (Administration → Certification Levels; ZEDX is "ZED-X (Export)").</summary>
        public string? LevelName { get; init; }

        /// <summary>
        /// Surveillance only: the level's surveillance fee before GST for the unit's enterprise type (General, without a
        /// joining reward), from this portal's fee master (Admin → Master → Payments); null when none is set.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal? SurveillanceFee { get; init; }

        /// <summary>2026-11-16: the assessors' punch-in / punch-out by day (<see cref="Staff.SiteReview.SiteAttendance"/>), and the assessors.</summary>
        public IReadOnlyList<Dictionary<string, object?>> Attendance { get; init; } = [];
        public IReadOnlyList<Dictionary<string, object?>> AttendanceAssessors { get; init; } = [];

        /// <summary>
        /// 2026-11-30 (the owner): an onsite review's site tour by section, as Admin → Site Tour Sections asks them of the unit
        /// (level, NIC sector), in the Admin's order, each with the ids of its photos in <see cref="SiteTourPhotos"/>. A photo
        /// whose name matches no section is in none (the page shows it under "Other photos"). Null outside an onsite review.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<SiteTourSections.Group>? SiteTourSections { get; init; }

        /// <summary>2026-12-01: the Basic Info tab's rows, as Admin → App Forms sets the unit's form (<see cref="BasicFieldsOf"/>).</summary>
        public IReadOnlyList<BasicField> BasicFields { get; init; } = [];

        /// <summary>2026-12-29 (migration 0303): the details of each product; null on a case paid before (its form asks them once).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ProductDetailsView? ProductDetails { get; init; }

        /// <summary>
        /// 2026-12-04: for the lead assessor who may change the case, the version of each answer row of every round ("R{id}",
        /// "C{id}", "P{id}", "E{id}"; <see cref="AnswerVersions"/>; the NC round rows of the site details too), sent back with a save.
        /// </summary>
        public IReadOnlyDictionary<string, string> Versions { get; init; } = new Dictionary<string, string>();
    }

    public sealed record SurveillanceFeeRow(decimal? AssessmentFee);

    /// <summary>
    /// The surveillance fee of a unit's level and enterprise type (ZED_SURVEILLANCE AssessmentFee, the General row). 2026-12-03
    /// (migration 0125, fee per surveillance round): the fee of the unit's own round when the Admin set one, else the
    /// every-round fee (SurveillanceNo NULL). The round is main's MsmeCertifications.EnableSurveillance1 for the unit's level
    /// (0 or none = round 1), read as the payment procedures read it.
    /// </summary>
    public const string SurveillanceFeeSql =
        "SELECT TOP (1) F.AssessmentFee FROM dbo.AssessmentFee F JOIN dbo.Msme M ON M.EnterpriseTypee = F.EnterpriseTypee " +
        "OUTER APPLY (SELECT ISNULL((SELECT TOP (1) NULLIF(C.EnableSurveillance1, 0) FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications C " +
        "WHERE C.ZedId = @MainZedId AND C.Certification = @Level " +
        "ORDER BY CASE WHEN ISNULL(C.EnableSurveillance1, 0) > 0 THEN 0 ELSE 1 END, C.Id DESC), 1) AS Round) R " +
        "WHERE M.ZedId = @ZedId AND F.Certification = @Level AND F.Coupon IS NULL AND ISNULL(F.SpecialCategory, 0) = 0 " +
        "AND CAST(GETDATE() AS date) BETWEEN ISNULL(F.EffectiveFrom, '19000101') AND ISNULL(F.EffectiveTo, '99991231') " +
        "AND (F.SurveillanceNo IS NULL OR F.SurveillanceNo = R.Round) " +
        "ORDER BY CASE WHEN F.SurveillanceNo IS NULL THEN 1 ELSE 0 END, F.Id;";

    public sealed record NcReview(int Round, bool Submitted);

    // ======================================================================== read

    [HttpGet]
    public async Task<ActionResult<RemoteDetails>> Get(string zedId, string certification, CancellationToken ct)
    {
        var (level, record, error) = await ForViewer(zedId, certification, ct);
        if (error is not null) return error;
        var coPart = await CoPartAsync(zedId, level!, record!, ct);
        var canAssess = CanAssess(record!) || (IsCo(record!) && IsOpen(record!) && coPart is { Required: true, Submitted: false });

        var args = new { UserId, RoleId = ((int)UserRole.DesktopAssessor).ToString(CultureInfo.InvariantCulture), ZedId = zedId, Certification = level };
        var da = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS", args, ct);
        if (da[0].FirstOrDefault() is not { } main || !AssessmentInput.IsId(main.Text("ZedId"))) return NotFound();
        var sa = await db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS", args, ct);

        var moved = main.Text("PhotosPath").Length > 0;
        var attendance = Staff.SiteReview.SiteAttendance.Build(await Staff.SiteReview.SiteAttendance.ReadAsync(db, zedId, level!, log, ct),
            new[] { (Id: record!.SiteAssessorId, Type: "Lead Assessor"), (Id: record.CoAssessorId, Type: "Co-Assessor") }.Where(a => !string.IsNullOrWhiteSpace(a.Id))
                .Select(a => new Dictionary<string, object?> { ["ConsultantId"] = a.Id!.Trim(), ["AssessorType"] = a.Type }),
            zedId, level!, MeetingMode ? "surveillancemobileapi" : "mobileapi");
        RemotePhoto Photo(IDictionary<string, object?> p) => ToPhoto(p, zedId, level!, p.Text("src") is { Length: > 0 } s ? s : p.Text("Photo"));
        List<RemotePhoto> Photos(IEnumerable<IDictionary<string, object?>> rows) => rows.Select(Photo).ToList();

        // 2026-12-25 (assessor audit): on Surveillance these files open through the site review's address; the desktop one answered "not found".
        string? AppFile(string folder, string? file) => MeetingMode
            ? Staff.SiteReview.SiteReviewFiles.AppUpload(zedId, level!, moved, folder, file)
            : DaFiles.AppUpload(zedId, level!, moved, folder, file);

        var productPhotos = sa[11];
        var products = da[1].Select(p =>
        {
            var d = Pick(p, ProductFields);
            var description = p.Text("ProductDescriptionPhoto");
            var kind = description.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf"
                : description.Contains(".jpg", StringComparison.OrdinalIgnoreCase) || description.Contains(".png", StringComparison.OrdinalIgnoreCase) ? "image" : null;
            d["PhotoUrl"] = AppFile( "BasicInfo", p.Text("ProductPhoto"));
            d["DescriptionUrl"] = kind is null ? null : AppFile( "BasicInfo", description);
            d["DescriptionKind"] = kind;
            d["RemotePhotos"] = Photos(productPhotos.Where(x => x.Text("ProductId") == p.Text("Id")));
            return d;
        }).ToList();

        var requirementPhotos = sa[7];
        // 2026-12-04 (migration 0133): an onsite review shows the ZED SA app's own answers (an app Partial / No cannot be made Yes).
        var app = await AppAnswersAsync(zedId, level!, record!, ct);
        var videos = await RequirementVideos.LoadAsync(db, "dbo", level, log, ct);
        // 2026-12-03 (migration 0126): the number each parameter is shown as (Masters → Parameters → Shown as).
        var numbers = await ParameterNumbers.LoadAsync(db, "dbo", level, log, ct);
        var requirements = numbers.Numbered(da[4].Select(r =>
        {
            var d = Pick(r, RequirementFields);
            d["VideoUrl"] = videos.For(r.Text("SectionCode"), r.Text("RequirementCode"));
            d["SaAppConformance"] = long.TryParse(r.Text("Id"), out var rowId) ? app.Requirement(rowId) : null;
            var requirementId = r.Text("RequirementId");
            d["RemotePhotos"] = requirementId.Length == 0 ? [] : Photos(requirementPhotos.Where(x => x.Text("RequirementId") == requirementId));
            return d;
        }));

        var evidences = numbers.Numbered(da[7].Select(e =>
        {
            var d = Pick(e, EvidenceFields);
            d["FileUrl"] = e.Text("SyncedDate").Length > 0 && e.Text("EvidenceId") is { Length: > 0 } eid
                ? AppFile( "Evidences", eid + ".pdf")
                : null;
            return d;
        }));
        await YesEvidenceRule.MarkOptionalMissingAsync(db, zedId, level!, da[7], evidences, log, ct);

        var daPhotos = da[8].Where(p => p.Text("PhotoType") is "Selfie" or "SiteExteriorPhotos").Select(p =>
        {
            var d = Pick(p, DaPhotoFields);
            d["Url"] = p.Text("PhotoId") is { Length: > 0 } photoId ? AppFile( p.Text("PhotoType"), photoId + ".jpg") : null;
            return d;
        }).ToList();

        var checkpoints = (await WithEvidenceAsync(zedId, level!, await CheckpointAnswers.LoadAsync(db, zedId, level!, null, "dbo", log, ct), ct))
            .Select(c => app.Checkpoint(c.Id) is { } answer ? c with { SiteApp = answer } : c).ToList();
        var sitePhotoUrl = MeetingMode || sa[12].Count == 0 ? null : await SitePhotoUrlAsync(zedId, level!, ct);
        // Main's level settings, also on Surveillance (as its certificates read them).
        var settings = await CertLevels.CertificationLevels.FindAsync(db, level, log, ct, fromOtherDatabase: host.System == PortalSystem.Surveillance);
        var evidenceRule = await EvidenceRuleAsync(zedId, level!, record!, checkpoints, ct);
        IReadOnlyList<RemotePhoto> siteTourPhotos = evidenceRule is null ? Photos(sa[6]) : TourPhotos(sa[6], zedId, level!);
        // 2026-12-30 (rule 59): a remote assessment's too, once the unit takes the tour by section in the ZED MSME app.
        var siteTourGroups = OnsiteReview(record!) || evidenceRule is not null
            ? Zed.Core.Assessment.SiteTourSections.Groups(
                await Zed.Core.Assessment.SiteTourSections.UnitAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), db, zedId, level!, ct),
                siteTourPhotos.Select(p => (p.Id, p.Name)))
            : null;
        Meeting? MeetingOf(int meetingSet, int participantSet, int photoSet) =>
            sa[meetingSet].FirstOrDefault() is { } m && long.TryParse(m.Text("Id"), out var id)
                ? new Meeting(id, NullIfEmpty(m.Text("Comments")), Pick(sa[participantSet], ["Name", "Designation"]), Photos(sa[photoSet]))
                : null;

        // 2026-12-09 (migration 0156): an exempted parameter's proof (verification URL, screenshots) from the desktop assessment.
        var sections = numbers.Numbered(Pick(da[3], SectionFields));
        ExemptionProofs.AttachTo(sections, await ExemptionProofs.LoadAsync(db, zedId, level!, log, ct), zedId, level!, host.System);
        return new RemoteDetails(
            zedId, level!,
            Pick(main, MeetingMode ? [.. MsmeFields, .. SurveillanceMsmeFields] : MsmeFields),
            products,
            Pick(da[2], RawMaterialFields),
            sections,
            requirements,
            numbers.Numbered(Pick(da[5], OptionFields)),
            numbers.Numbered(Pick(da[6], SubOptionFields)),
            evidences,
            daPhotos,
            LocationOf(da),
            Photos(sa[0]),
            siteTourPhotos,
            MeetingOf(1, 2, 5),
            MeetingOf(3, 4, 8),
            sa[12].Select(s => new Selfie(RemoteFiles.Url(zedId, level!, s.Text("PhotoPath"), MeetingMode), NullIfEmpty(s.Text("RepresentativeName")), NullIfEmpty(s.Text("Designation")))
                { SitePhotoUrl = sitePhotoUrl }).ToList(),
            new Permissions(IsLead(record!), canAssess))
        {
            UsesMeetingLink = MeetingMode && !record!.OnsiteVisit ? true : null,
            OnsiteReview = OnsiteReview(record!) ? true : null,
            // 2026-11-14: a main remote assessment's link (migration 0073) too.
            MeetingLink = MeetingMode ? (record!.OnsiteVisit ? null : Staff.SiteAssessment.AssessmentInputs.WebLink(main.Text("MeetingLink"), 5000))
                : string.Equals(record!.ModeOfAssessment?.Trim(), RemoteMode, StringComparison.OrdinalIgnoreCase) ? await MainMeetingLinkAsync(zedId, level!, ct) : null,
            // Set 15 of the surveillance SP_ASSESSMENT_SA_DETAILS: MeetingRecordingLinks of the unit.
            RecordingLinks = MeetingMode
                ? sa[15].Select(r => (Id: long.TryParse(r.Text("Id"), out var rid) ? rid : 0, Url: Staff.SiteAssessment.AssessmentInputs.WebLink(r.Text("RecordingLink"), 5000)))
                    .Where(r => r.Url is not null).Select(r => new RecordingLink(r.Id, r.Url!)).ToList()
                : null,
            CoAssessor = coPart,
            EvidenceRule = evidenceRule,
            Start = IsRemoteCase(record!) ? await StartOfAsync(zedId, level!, record!, await UnitRowAsync(zedId, level!, ct), ct) : null,
            Checkpoints = checkpoints,
            Versions = canAssess ? await AnswerVersions.ReadAsync(db, zedId, level!, false, ct) : new Dictionary<string, string>(),
            Attendance = attendance.Rows,
            AttendanceAssessors = attendance.Assessors,
            SiteTourSections = siteTourGroups,
            BasicFields = await BasicFieldsAsync(zedId, level!, sa[12].Count > 0, sa[0].Count > 0 || daPhotos.Any(p => p.Text("PhotoType") == "SiteExteriorPhotos"),
                products.Count > 0, ct),
            ProductDetails = await ProductDetailsAsync(zedId, level!, record!, ct),
            Nc = InNcRound(record!) ? new NcReview(record!.NcCount!.Value, record.CurrentNcStatus == 2) : null,
            ValidityMonths = settings?.ValidityMonths ?? Documents.DocumentLevels.DefaultValidityMonths,
            SurveillanceCount = settings?.Schedule.Count ?? CertLevels.SurveillanceSchedule.Default.Count,
            LevelName = settings?.Name ?? level,
            SurveillanceFee = MeetingMode
                ? (await db.QuerySqlAsync<SurveillanceFeeRow>(SurveillanceFeeSql, new { ZedId = zedId, MainZedId = AssessmentInput.BaseZedId(zedId), Level = level }, ct)).FirstOrDefault()?.AssessmentFee
                : null,
        };
    }

    /// <summary>GET …/files/SaPhotos/{zedId}/{certification}/x.jpg — remote-assessment photos of the unit (addresses from <see cref="Get"/>).</summary>
    [HttpGet("files/{**path}")]
    public async Task<IActionResult> File(string zedId, string certification, string? path, CancellationToken ct)
    {
        // Malformed, foreign and missing files all answer 404 so file existence is not revealed.
        var level = await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        var requested = RemoteFiles.Normalise(path);
        if (!AssessmentInput.IsId(zedId) || level is null || requested is null || !RemoteFiles.BelongsTo(requested, zedId, level, MeetingMode))
            return NotFound();
        var (_, _, error) = await ForViewer(zedId, level, ct);
        if (error is not null) return NotFound();

        // The page's own photos are under the storage root; the apps' (selfie, site tour) under the assessment root.
        var fullPath = MsmeFilePaths.AppFileRoots(HttpContext.RequestServices, env, portal.Value)
            .SelectMany(root => RemoteFiles.StorageCandidates(requested).SelectMany(MsmeFilePaths.AppLayoutCandidates).Select(c => MsmeFilePaths.Resolve(root, c)))
            .FirstOrDefault(p => p is not null && System.IO.File.Exists(p));
        if (fullPath is null)
        {
            log.LogInformation("Remote assessment photo {Path} for {ZedId} is missing from storage", requested, zedId);
            return NotFound();
        }
        var fileName = Path.GetFileName(fullPath);
        var contentType = ContentTypes.TryGetContentType(fileName, out var t) ? t : "application/octet-stream";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }

    /// <summary>
    /// Set 9 of SP_ASSESSMENT_DA_DETAILS: Latitude/Longitude (Main, and Surveillance units allotted in remote mode) or, for an
    /// on-site Silver/Gold surveillance, SurLatitude/SurLongitude of its site-tour photo. Surveillance adds set 22, the location
    /// of the original ZED site assessment (ZedSaLatitude/ZedSaLongitude, from main), as the old page's Table22.
    /// </summary>
    private Dictionary<string, object?>? LocationOf(ResultSets da)
    {
        var lat = da[9].FirstOrDefault();
        var unit = UnitLocation.Of(da);
        if (!MeetingMode) return unit;
        var zed = da[22].FirstOrDefault();
        if (lat is null && zed is null) return unit;
        Dictionary<string, object?> location = lat is null ? [] : Pick(lat, ["Latitude", "Longitude", "SurLatitude", "SurLongitude"]);
        // 2026-12-30: the unit is where it took its Site Exterior photo, on surveillance too.
        if (unit is not null)
            foreach (var (k, v) in unit) location[k] = v;
    /// <remarks>2026-12-01: on Main, the Site Exterior photo coordinates as at desktop assessment (<see cref="UnitLocation"/>).</remarks>
        if (zed is not null)
            foreach (var (k, v) in Pick(zed, ["ZedSaLatitude", "ZedSaLongitude"])) location[k] = v;
        return location;
    }

    // ======================================================================== video

    /// <summary>
    /// 2026-11-16 (approved): the lead assessor clicked "Join meeting". It starts the remote assessment as the first change
    /// does (<see cref="ForAssessor"/>, <see cref="StartOnceAsync"/>), so the unit's PROCEED in the ZED MSME app
    /// opens without the assessor having to change anything on the page first.
    /// </summary>
    [HttpPost("joined")]
    public async Task<ActionResult<MessageResponse>> Joined(string zedId, string certification, CancellationToken ct)
    {
        var (_, _, error) = await ForAssessor(zedId, certification, ct, roundWork: true);
        if (error is not null) return error;
        return new MessageResponse("Remote assessment started.");
    }

    // ======================================================================== assessor actions

    public sealed record BasicInfoRequest(string? Column, string? Value);

    [HttpPost("basic-info")]
    public async Task<ActionResult<MessageResponse>> BasicInfo(string zedId, string certification, BasicInfoRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (req.Column is null || !BasicInfoColumns.TryGetValue(req.Column, out var yesNo)) return this.Problem400("Invalid request.");
        var value = yesNo ? AssessmentInput.YesNo(req.Value) : AssessmentInput.Text(req.Value);
        if (value is null) return this.Problem400(yesNo ? "Please select Yes or No." : "Please enter a value.");
        // 2026-12-25 (assessor audit): the capacity and utilisation columns hold 50 characters (more was a server error), and all are varchar.
        var max = ShortBasicInfoColumns.Contains(req.Column) ? 50 : 2000;
        if (value.Length > max) return this.Problem400($"The value can be at most {max} characters.");
        if (Zed.Core.Data.LegacyText.Problem(value, "value") is { } unsaved) return this.Problem400(unsaved);

        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_BASIC_INFO", new
        {
            UserId, ZedId = zedId, CertificationType = level, ColumnName = req.Column,
            // The row id comes from the record, not from the browser.
            Id = record!.Id.ToString(CultureInfo.InvariantCulture), Response = value,
        }, ct);
        return new MessageResponse("Data Updated");
    }

    /// <param name="Version">2026-12-04: the requirement's version the page shows (<see cref="RemoteDetails.Versions"/>).</param>
    public sealed record ConformanceRequest(string? Conformance, string? Remarks, string? Version = null);

    [HttpPost("requirements/{id:long}/conformance")]
    public async Task<ActionResult<SavedResponse>> Conformance(string zedId, string certification, long id, ConformanceRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        var conformance = AssessmentInput.YesNo(req.Conformance);
        var remarks = AssessmentInput.Text(req.Remarks);
        if (conformance is null) return this.Problem400("Please select the conformance.");
        if (conformance == "No" && remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks?.Length > 2000) return this.Problem400("Remarks must be at most 2000 characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        // SP_ASSESSMENT_RA_UPDATE_REQUIREMENT updates by Id alone.
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct) is { } others) return others;
        // A requirement with checkpoints takes its conformance from them (Checkpoints below), not a direct Yes / No.
        if ((await CheckpointAnswers.LoadAsync(db, zedId, level!, id, "dbo", log, ct)).Count > 0)
            return this.Problem400("This requirement is answered checkpoint by checkpoint. Please reload the page.");
        // 2026-12-04: an onsite review cannot raise the ZED SA app's No to Yes (SiteAppAnswers).
        if (SiteAppAnswers.RequirementProblem((await AppAnswersAsync(zedId, level!, record!, ct)).Requirement(id), conformance) is { } appProblem)
            return this.Problem400(appProblem);
        // 2026-12-30 (rule 59): a Yes needs its evidence and a remark here too.
        if (conformance == "Yes" && await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct) &&
            await YesEvidenceRule.RequirementProblemAsync(db, zedId, level!, id, conformance, remarks, 0, ct) is { } needed)
            return this.Problem400(needed);

        await AnswerVersions.ExecuteProcAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Requirement, id, req.Version)),
            "SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["Conformance"] = conformance, ["CertificationType"] = level, ["AssessorRemark"] = remarks,
            }, ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    /// <summary>One checkpoint's answer from its own row on the web page (2026-12-02).</summary>
    /// <param name="Version">2026-12-04: the checkpoint's version the page shows; <paramref name="RequirementVersion"/> its requirement's.</param>
    public sealed record CheckpointOneRequest(string? Answer, List<string>? Actions, string? Remarks, string? Version = null, string? RequirementVersion = null);

    /// <param name="Conformance">The requirement's site conformance once every checkpoint is answered (Yes / No), else null.</param>
    public sealed record CheckpointOneResponse(string Message, string? Conformance)
    {
        /// <summary>2026-12-04: the new versions of the requirement and its checkpoints.</summary>
        public IReadOnlyDictionary<string, string> Versions { get; init; } = new Dictionary<string, string>();
    }

    /// <summary>The lead assessor's remarks on a requirement, one point per line (2026-12-02).</summary>
    public sealed record AssessorRemarksRequest(string? Remarks, string? Version = null);

    /// <summary>
    /// 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): one checkpoint
    /// answered on its own row, with the rules of the whole-requirement save; once every checkpoint is answered the site
    /// conformance is set by the same procedure and transaction as <see cref="Checkpoints"/> (and as the ZED SA app's save).
    /// </summary>
    [HttpPost("requirements/{id:long}/checkpoints/{optionId:long}")]
    public async Task<ActionResult<CheckpointOneResponse>> Checkpoint(string zedId, string certification, long id, long optionId, CheckpointOneRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct) is { } others) return others;
        var checkpoints = await RoundCheckpointsAsync(zedId, level!, id, ct);
        // 2026-12-22 (migration 0264, approved NC review design): every file of the checkpoint's NC reply is opened first.
        if (checkpoints.FirstOrDefault(c => c.Id == optionId) is { } answered &&
            await NcReplyLockAsync(zedId, level!, id, [answered.OptionCode], ct) is { } locked)
            return this.Problem400(locked);
        // 2026-12-04: an onsite review cannot raise the ZED SA app's Partial / No to Yes (SiteAppAnswers).
        if (checkpoints.FirstOrDefault(c => c.Id == optionId) is { } changed &&
            SiteAppAnswers.CheckpointProblem(changed.OptionCode, (await AppAnswersAsync(zedId, level!, record!, ct)).Checkpoint(changed.Id), req.Answer) is { } appProblem)
            return this.Problem400(appProblem);
        var remarks = await RequirementRemarks.ReadAsync(db, id, zedId, level!, site: true, ct);
        CheckpointAnswers.AnswerRequest answer = new(optionId, req.Answer, req.Actions, req.Remarks, req.Version);
        var (decision, one, problem) = CheckpointAnswers.DecideOne(checkpoints, answer, CheckpointAnswers.Stage.Site, remarks);
        if (problem is not null) return this.Problem400(problem);
        if (decision is null)
        {
            await CheckpointAnswers.SaveOneAsync(db, zedId, level!, CheckpointAnswers.Stage.Site, one!.Value.Checkpoint, one.Value.Answer, UserId, ct,
                AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Checkpoint, optionId, req.Version)));
            return new CheckpointOneResponse("Data Updated", null) { Versions = await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id) };
        }
        // The last checkpoint: every checkpoint and the requirement row are written, so none of them may have changed since.
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Requirement, id, decision.Answers.Select(a => a.Checkpoint),
            [answer], req.RequirementVersion, withRequirement: true, ct);
        await CheckpointAnswers.SaveAsync(db, zedId, level!, CheckpointAnswers.Stage.Site, decision, UserId, ct,
            new("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["Conformance"] = decision.Conformance,
                ["CertificationType"] = level, ["AssessorRemark"] = decision.Remarks,
            }), guards);
        log.LogInformation("Site assessor {UserId} answered the last checkpoint of requirement {Id} of {ZedId} {Level}: {Conformance}",
            UserId, id, zedId, level, decision.Conformance);
        return new CheckpointOneResponse("Data Updated", decision.Conformance) { Versions = await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id) };
    }

    /// <summary>2026-12-22 (migration 0264): a file of the unit's NC reply opened (<see cref="NcReplyViews"/>): "evidence" or "photo" and its row id.</summary>
    public sealed record NcViewedRequest(string? Kind, long Id);

    /// <summary>
    /// 2026-12-22 (migration 0264; the user's approved NC review design: the conformance of an NC reply is answered after its files
    /// were opened, every file of a checkpoint): the lead assessor of an open NC round opened a file of the unit's reply (View on
    /// the round's card, here or on the site details page). Kept on the file's row for this assessor; a reload keeps it open.
    /// </summary>
    [HttpPost("nc-viewed")]
    public async Task<ActionResult<MessageResponse>> NcViewed(string zedId, string certification, NcViewedRequest req, CancellationToken ct)
    {
        var (level, _, error) = await ForAssessor(zedId, certification, ct, roundWork: true, lease: false, parameters: true);   // a view, not an answer
        if (error is not null) return error;
        if (req.Kind is not (NcReplyViews.Evidence or NcReplyViews.Photo)) return this.Problem400("Invalid request.");
        return await NcReplyViews.MarkAsync(db, zedId, level!, req.Kind, req.Id, UserId, ct) ? new MessageResponse("Saved") : NotFound();
    }

    /// <summary>
    /// 2026-12-22 (migration 0264): the refusal while a file of an answered checkpoint's NC reply is not opened by this assessor yet;
    /// null when every file is opened, the row is not an NC round's, or the reply has none (text only).
    /// </summary>
    private async Task<string?> NcReplyLockAsync(string zedId, string level, long id, IEnumerable<string?> optionCodes, CancellationToken ct)
    {
        var files = await NcReplyViews.FilesAsync(db, zedId, level, id, UserId, log, ct);
        return files.Count == 0 ? null : NcReplyViews.FirstLocked(files, optionCodes)?.Message;
    }

    /// <summary>
    /// The requirement's checkpoints; in an NC round those the round did not raise are not asked again (2026-12-16, ZEDM000041:
    /// the NC page shows only the Partial / No checkpoints, so the requirement never had every checkpoint answered).
    /// 2026-12-30 (rule 58): with the evidences photographed in the ZED SA app marked, so a Yes given there can be put back here.
    /// </summary>
    private async Task<IReadOnlyList<CheckpointAnswers.Checkpoint>> RoundCheckpointsAsync(string zedId, string level, long id, CancellationToken ct) =>
        await WithEvidenceAsync(zedId, level,
            await CheckpointAnswers.MarkNcRaisedAsync(db, zedId, level, id, await CheckpointAnswers.LoadAsync(db, zedId, level, id, "dbo", log, ct), log, ct), ct);

    /// <summary>The round's requirements without a site conformance yet.</summary>
    internal const string RoundRequirementsOpenSql = """
        SELECT CAST(Id AS bigint) FROM dbo.MsmeRequirements
        WHERE ZedId = @ZedId AND SectionType = @Certification AND NcCount = @NcCount AND SaConformance IS NULL;
        """;

    /// <summary>
    /// 2026-12-16 (ZEDM000041 Bronze: "You may have missed assessment of one or more parameters" with every NC checkpoint
    /// answered): before the final submit's checks, a round requirement whose raised checkpoints are all answered gets its site
    /// conformance from them, as the last checkpoint's save now gives it.
    /// </summary>
    /// <param name="only">2026-12-29: the co-assessor's own requirements; null = every requirement of the round.</param>
    private async Task SettleRoundRequirementsAsync(string zedId, string level, int round, CancellationToken ct, IReadOnlySet<long>? only = null)
    {
        var ids = await db.QuerySqlAsync<long>(RoundRequirementsOpenSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = round }, ct);
        foreach (var id in ids.Where(i => only is null || only.Contains(i)))
        {
            var checkpoints = await RoundCheckpointsAsync(zedId, level, id, ct);
            var remarks = await RequirementRemarks.ReadAsync(db, id, zedId, level, site: true, ct);
            if (CheckpointAnswers.DecideStored(checkpoints, CheckpointAnswers.Stage.Site, remarks) is not { } decision) continue;
            await CheckpointAnswers.SaveAsync(db, zedId, level, CheckpointAnswers.Stage.Site, decision, UserId, ct,
                new("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
                {
                    ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["Conformance"] = decision.Conformance,
                    ["CertificationType"] = level, ["AssessorRemark"] = decision.Remarks,
                }));
            log.LogInformation("Site assessor {UserId}: requirement {Id} of {ZedId} {Level} NC {Round} settled from its answered checkpoints: {Conformance}",
                UserId, id, zedId, level, round, decision.Conformance);
        }
    }

    /// <summary>2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets"): the site remarks of a requirement.</summary>
    [HttpPost("requirements/{id:long}/assessor-remarks")]
    public async Task<ActionResult<SavedResponse>> AssessorRemarks(string zedId, string certification, long id, AssessorRemarksRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        var (value, problem) = RequirementRemarks.Normalise(req.Remarks);
        if (value is null) return this.Problem400(problem!);
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct) is { } others) return others;
        await AnswerVersions.ExecuteAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Requirement, id, req.Version)),
            RequirementRemarks.UpdateSql(site: true), Staff.Assessment.DesktopAssessmentController.RemarksArgs(id, zedId, level!, value), ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    /// <summary>2026-12-02: the final submit needs the site remarks on every decided requirement (not in an NC round's review).</summary>
    private async Task<FinalSubmitCheck> WithRemarks(FinalSubmitCheck check, string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (!check.Allowed || InNcRound(record)) return check;
        var missing = await RequirementRemarks.MissingAsync(db, zedId, level, record.NcCount ?? 0, site: true, ct);
        return RequirementRemarks.MissingMessage(missing) is { } message ? check with { Allowed = false, Message = message } : check;
    }

    /// <summary>
    /// Yes / Partial / No for each checkpoint of a requirement (migration 0039); the site conformance follows (Yes only when
    /// every checkpoint is Yes) through the same procedure as <see cref="Conformance"/>.
    /// </summary>
    [HttpPost("requirements/{id:long}/checkpoints")]
    public async Task<ActionResult<SavedResponse>> Checkpoints(string zedId, string certification, long id, CheckpointAnswers.SaveRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct) is { } others) return others;
        var checkpoints = await RoundCheckpointsAsync(zedId, level!, id, ct);
        if (CheckpointAnswers.TypedProblem(req.Answers) is { } unsaved) return this.Problem400(unsaved);
        var (decision, problem) = CheckpointAnswers.Decide(checkpoints, req, CheckpointAnswers.Stage.Site);
        if (decision is null) return this.Problem400(problem!);
        // 2026-12-22 (migration 0264): every file of each answered checkpoint's NC reply is opened first.
        if (await NcReplyLockAsync(zedId, level!, id, decision.Answers.Select(a => (string?)a.Checkpoint.OptionCode), ct) is { } locked)
            return this.Problem400(locked);
        // 2026-12-04: an onsite review cannot raise the ZED SA app's Partial / No to Yes (SiteAppAnswers).
        if (SiteAppAnswers.Problem(await AppAnswersAsync(zedId, level!, record!, ct), decision.Answers) is { } appProblem)
            return this.Problem400(appProblem);

        // The answers and the site conformance in one transaction, after the guards of the versions the page sent (2026-12-04).
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Requirement, id, decision.Answers.Select(a => a.Checkpoint),
            req.Answers ?? [], req.Version, withRequirement: true, ct);
        await CheckpointAnswers.SaveAsync(db, zedId, level!, CheckpointAnswers.Stage.Site, decision, UserId, ct,
            new("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["Conformance"] = decision.Conformance,
                ["CertificationType"] = level, ["AssessorRemark"] = decision.Remarks,
            }), guards);
        log.LogInformation("Site assessor {UserId} answered the checkpoints of requirement {Id} of {ZedId} {Level}: {Conformance}",
            UserId, id, zedId, level, decision.Conformance);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    /// <param name="Version">2026-12-04: the product's version the page shows.</param>
    public sealed record ValidationRequest(string? IsVerified, string? Remarks, string? Version = null);

    [HttpPost("products/{id:long}/validate")]
    public async Task<ActionResult<SavedResponse>> ValidateProduct(string zedId, string certification, long id, ValidationRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true);
        if (error is not null) return error;
        if (Validation(req, out var verified, out var remarks) is { } invalid) return this.Problem400(invalid);
        // SP_ASSESSMENT_RA_UPDATE_PRODUCT updates by Id alone.
        if (!await InCurrentRound(AssessmentRecords.ProductSql, id, zedId, level!, record!, ct)) return NotFound();

        await AnswerVersions.ExecuteProcAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Product, id, req.Version)),
            "SP_ASSESSMENT_RA_UPDATE_PRODUCT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["CertificationType"] = level, ["IsVerified"] = verified, ["AssessorRemarks"] = remarks,
            }, ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Product, id, zedId, ct));
    }

    [HttpPost("site-exterior/validate")]
    public async Task<ActionResult<MessageResponse>> ValidateSiteExterior(string zedId, string certification, ValidationRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true);
        if (error is not null) return error;
        if (Validation(req, out var verified, out var remarks) is { } invalid) return this.Problem400(invalid);
        // In an NC round the procedure answers the round's new site exterior photos (SaPhotos); there must be some.
        if (InNcRound(record!) && (await RoundPhotosAsync(zedId, level!, record!.NcCount!.Value, ct)).Sent == 0)
            return this.Problem400("The MSME sent no site exterior photos in this NC round.");
        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR", new
        {
            ZedId = zedId, CertificationType = level, IsSaVerified = verified, SaAssessorRemarks = remarks,
        }, ct);
        return new MessageResponse("Data Updated");
    }

    public sealed record CommentsRequest(string? Comments);

    /// <summary>OFI comments of a parameter (UpdateComments, TableName MsmeSections).</summary>
    [HttpPost("sections/{id:long}/ofi")]
    public async Task<ActionResult<MessageResponse>> OfiComments(string zedId, string certification, long id, CommentsRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, parameters: true);
        if (error is not null) return error;
        if (Comments(req.Comments, out var comments) is { } invalid) return this.Problem400(invalid);
        if (await AssessmentRecords.ItemAsync(db, AssessmentRecords.SectionSql, id, zedId, level!, ct) is null) return NotFound();
        if (await NotOwnAsync(id, zedId, level!, record!, ct, section: true) is { } others) return others;
        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_COMMENTS", new
        {
            ZedId = zedId, Certification = level, Id = id.ToString(CultureInfo.InvariantCulture), Comments = comments, TableName = "MsmeSections",
        }, ct);
        return new MessageResponse("Data Updated");
    }

    /// <summary>Comments of the opening or closing meeting (UpdateComments, TableName Meetings).</summary>
    [HttpPost("meetings/{id:long}/comments")]
    public async Task<ActionResult<MessageResponse>> MeetingComments(string zedId, string certification, long id, CommentsRequest req, CancellationToken ct)
    {
        var (level, _, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (Comments(req.Comments, out var comments) is { } invalid) return this.Problem400(invalid);
        if (await MeetingAsync(id, zedId, level!, ct) is null) return NotFound();
        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_COMMENTS", new
        {
            ZedId = zedId, Certification = level, Id = id.ToString(CultureInfo.InvariantCulture), Comments = comments, TableName = "Meetings",
        }, ct);
        return new MessageResponse("Data Updated");
    }

    public sealed record ParticipantRequest(string? Name, string? Designation);

    [HttpPost("meetings/{id:long}/participants")]
    public async Task<ActionResult<MessageResponse>> AddParticipant(string zedId, string certification, long id, ParticipantRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (EvidenceLocked(record!) is { } locked) return locked;
        var name = AssessmentInput.Text(req.Name);
        var designation = AssessmentInput.Text(req.Designation);
        if (name is null || designation is null) return this.Problem400("Please enter the participant's name and designation.");
        if (name.Length > 200 || designation.Length > 200) return this.Problem400("Name and designation can be at most 200 characters.");
        if (Zed.Core.Data.LegacyText.Problem(name, "name") is { } unsavedName) return this.Problem400(unsavedName);
        if (Zed.Core.Data.LegacyText.Problem(designation, "designation") is { } unsavedDesignation) return this.Problem400(unsavedDesignation);
        if (await MeetingAsync(id, zedId, level!, ct) is not { } meeting) return NotFound();

        // 2026-12-25 (assessor audit): a double click added the person twice.
        await using (await db.LockAsync($"meeting-participants:{zedId}:{level}".ToUpperInvariant(), ct))
        {
            var there = await db.QuerySqlAsync<int>(ParticipantThereSql, new
            {
                ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), Type = AssessmentInput.Ansi(meeting.MeetingType),
                Name = AssessmentInput.Ansi(name, 500), Designation = AssessmentInput.Ansi(designation, 500),
            }, ct);
            if (there.FirstOrDefault() > 0) return this.Problem400("This person is already in the list.");
            await db.ExecuteProcAsync("SP_ASSESSMENT_RA_ADD_PARTICIPANT", new
            {
                ZedId = zedId, Certification = level, Name = name, Designation = designation, Type = meeting.MeetingType,
            }, ct);
        }
        return new MessageResponse("Participant added.");
    }

    /// <summary>The person (same name and designation) is already a participant of this meeting.</summary>
    private const string ParticipantThereSql = """
        SELECT COUNT(*) FROM dbo.MeetingParticipants
        WHERE ZedId = @ZedId AND CertificationType = @Certification AND MeetingType = @Type AND Name = @Name AND Designation = @Designation
        """;

    // ======================================================================== photos

    public sealed record PhotoRequest(string? Target, long? TargetId, string? Name, string? Image, long? FromPhotoId);
    public sealed record PhotosResponse(IReadOnlyList<RemotePhoto> Photos);

    private sealed record PhotoTarget(string TableName, string? Id, string? FixedName, string DefaultName, int Max, string? CountName);

    /// <summary>
    /// Saves a frame captured from the video (or, for a parameter, one of the site tour photos) against a
    /// part of the assessment, and returns that part's photos.
    /// </summary>
    [HttpPost("photos")]
    public async Task<ActionResult<PhotosResponse>> SavePhoto(string zedId, string certification, PhotoRequest req, CancellationToken ct)
    {
        var evidence = req.Target == "Requirement";
        var (level, record, error) = await ForAssessor(zedId, certification, ct, parameters: evidence);
        if (error is not null) return error;
        if (EvidenceLocked(record!) is { } locked) return locked;
        if (evidence && req.TargetId is { } own && await NotOwnAsync(own, zedId, level!, record!, ct) is { } others) return others;
        if (MeetingMode) return await SaveSurveillancePhotoAsync(req, zedId, level!, record!, ct);
        var (target, targetError) = await TargetAsync(req, zedId, level!, record!, ct);
        if (targetError is not null) return targetError;

        string? name;
        if (target!.FixedName is not null) name = target.FixedName;
        else
        {
            name = AssessmentInput.Text(req.Name) ?? target.DefaultName;
            // 2026-12-03 (the owner): at most 100 characters, as everywhere a picture is named (EvidenceNames; it was 50).
            if (EvidenceNames.Problem(name) is { } nameProblem) return this.Problem400(nameProblem);
            if (name.Any(char.IsControl)) return this.Problem400("The photo name contains invalid characters.");
            if (Zed.Core.Data.LegacyText.Problem(name, "photo name") is { } unsaved) return this.Problem400(unsaved);
        }

        var existing = await TargetPhotosAsync(target, zedId, level!, ct);
        if (existing.Count(p => target.CountName is null || p.Text("Name") == target.CountName) >= target.Max)
            return this.Problem400(target.Max == 1 ? "A photo has already been captured here." : $"At most {target.Max} photos can be captured here.");

        string sitePath;
        string? savedFile = null;
        if (req.FromPhotoId is { } fromId)
        {
            // "From Site Tour": reuse a site tour photo of this unit (the old page sent its URL).
            if (target.TableName != "MsmeRequirements") return this.Problem400("Invalid request.");
            var tour = (await db.QueryProcMultipleAsync("SP_ASSESSMENT_RA_GET_UPDATED_PHOTOS", new
            {
                UserId, ZedId = zedId, CertificationType = level, TableName = "MsmeCertifications", Id = record!.Id.ToString(CultureInfo.InvariantCulture), Name = (string?)null,
            }, ct))[0].FirstOrDefault(p => p.Text("Id") == fromId.ToString(CultureInfo.InvariantCulture));
            if (tour is null || RemoteFiles.Relative(tour.Text("Photo"), zedId, level!) is not { } relative) return NotFound();
            sitePath = "/" + relative;
            name = AssessmentInput.Text(tour.Text("Name")) is { Length: <= EvidenceNames.MaxLength } tourName ? tourName : target.DefaultName;
        }
        else
        {
            var (bytes, extension, imageError) = RemoteFiles.DecodeImage(req.Image);
            if (imageError is not null) return this.Problem400(imageError);
            (savedFile, sitePath) = await RemoteFiles.SaveCaptureAsync(StorageRoot, zedId, level!, bytes!, extension!, ct);
        }

        try
        {
            await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_PHOTOS", new
            {
                UserId, ZedId = zedId, CertificationType = level, target.TableName, target.Id, Name = name, Url = sitePath,
            }, ct);
        }
        catch
        {
            if (savedFile is not null) TryDelete(savedFile);
            throw;
        }
        log.LogInformation("Assessor {UserId} saved a remote photo ({Table}) for {ZedId} {Certification}", UserId, target.TableName, zedId, level);
        return new PhotosResponse((await TargetPhotosAsync(target, zedId, level!, ct))
            .Select(p => ToPhoto(p, zedId, level!, p.Text("Photo"))).ToList());
    }

    // ======================================================================== surveillance: meeting link mode

    public sealed record RecordingLinkRequest(string? Link);

    /// <summary>
    /// Surveillance: adds a recording link to the closing meeting (old Remote/UpdateComments with TableName
    /// "MeetingRecordingLink", which inserts into MeetingRecordingLinks). Lead assessor of an open assessment only.
    /// </summary>
    [HttpPost("meetings/{id:long}/recording-links")]
    public async Task<ActionResult<MessageResponse>> AddRecordingLink(string zedId, string certification, long id, RecordingLinkRequest req, CancellationToken ct)
    {
        if (!MeetingMode) return NotFound();
        var (level, _, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        var link = Staff.SiteAssessment.AssessmentInputs.WebLink(req.Link, 2000);
        if (link is null) return this.Problem400("Please enter a valid recording link (starting with https:// or http://).");
        if (await MeetingAsync(id, zedId, level!, ct) is not { MeetingType: "Close Meeting" }) return NotFound();
        var existing = await db.QuerySqlAsync<IdRow>(RecordingLinksSql, new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct);
        if (existing.Count >= MaxRecordingLinks) return this.Problem400($"At most {MaxRecordingLinks} recording links can be added.");

        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_COMMENTS", new
        {
            ZedId = zedId, Certification = level, Id = id.ToString(CultureInfo.InvariantCulture), Comments = link, TableName = "MeetingRecordingLink",
        }, ct);
        log.LogInformation("Assessor {UserId} added a recording link for {ZedId} {Certification}", UserId, zedId, level);
        return new MessageResponse("Recording link added.");
    }

    public const string RecordingLinksSql =
        "SELECT CAST(Id AS bigint) AS Id FROM MeetingRecordingLinks WHERE ZedId = @ZedId AND CertificationType = @Certification";

    /// <summary>Surveillance meeting photos and selfie of the unit by legacy name prefix.</summary>
    public const string SurveillancePhotosSql =
        "SELECT CAST(Id AS bigint) AS Id FROM SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND Name LIKE @Name";

    /// <summary>A site tour photo of the surveillance app (its PhotoId names the file).</summary>
    public const string SurveillanceTourPhotoSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, PhotoId, Name FROM SaPhotos WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'SiteTour'";

    private sealed class TourPhotoRow { public long Id { get; init; } public string? PhotoId { get; init; } public string? Name { get; init; } }

    /// <summary>The surveillance upload targets: legacy name prefix and SP_APP_SA_SAVE_PHOTOS @PhotoType (the selfie was filed as Open Meeting).</summary>
    private static readonly Dictionary<string, (string Prefix, string PhotoType)> SurveillanceUploads = new(StringComparer.Ordinal)
    {
        ["OpenMeeting"] = ("Opening Meeting Photo", "Open Meeting"),
        ["CloseMeeting"] = ("Closing Meeting Photo", "Close Meeting"),
        ["Selfie"] = ("Selfie on Site", "Open Meeting"),
    };

    private async Task<ActionResult<PhotosResponse>> SaveSurveillancePhotoAsync(PhotoRequest req, string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (req.Target == "Requirement" && req.FromPhotoId is { } fromId) return await SurveillanceFromTourAsync(req, fromId, zedId, level, record, ct);
        if (req.Target is null || !SurveillanceUploads.TryGetValue(req.Target, out var upload))
            return this.Problem400("In this assessment photos can be uploaded for the meetings and the selfie, and evidence can be taken from the site tour.");
        if (req.Target != "Selfie")
        {
            var meetingType = req.Target == "OpenMeeting" ? "Open Meeting" : "Close Meeting";
            if (req.TargetId is not { } meetingId || await MeetingAsync(meetingId, zedId, level, ct) is not { } meeting || meeting.MeetingType != meetingType)
                return NotFound();
        }

        var existing = await db.QuerySqlAsync<IdRow>(SurveillancePhotosSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), Name = AssessmentInput.Ansi(upload.Prefix + "%", 500) }, ct);
        if (existing.Count > 0) return this.Problem400("A photo has already been uploaded here. Remove it to upload another.");

        var (bytes, extension, imageError) = RemoteFiles.DecodeImage(req.Image);
        if (imageError is not null) return this.Problem400(imageError);
        // SP_ASSESSMENT_SA_DETAILS builds the address as {Name}.jpg.
        if (extension != ".jpg") return this.Problem400("Only JPEG photos can be uploaded.");

        var now = DateTime.Now;
        var photoId = now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        var name = upload.Prefix + "_" + photoId;
        string saved;
        try
        {
            saved = await RemoteFiles.SaveSurveillanceUploadAsync(StorageRoot, zedId, level, name, bytes!, ct);
        }
        catch (IOException ex)
        {
            log.LogWarning(ex, "Could not store the surveillance photo of {ZedId} {Certification}", zedId, level);
            return this.Problem400("Unable to save the photo. Please try again.");
        }

        var photos = new DataTable();
        foreach (var c in new[] { "PhotoId", "Name", "TimeStamp", "Latitude", "Longitude", "PhotoType" }) photos.Columns.Add(c, typeof(string));
        photos.Rows.Add(photoId, name, now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), "", "", "");
        try
        {
            await db.ExecuteProcAsync("SP_APP_SA_SAVE_PHOTOS", new
            {
                ZedId = zedId,
                AssessorId = UserId,
                CertificationType = level,
                PhotoType = upload.PhotoType,
                PhotoList = photos.AsTableValuedParameter("DynamicPhotoList2"),
            }, ct);
        }
        catch
        {
            TryDelete(saved);
            throw;
        }
        log.LogInformation("Assessor {UserId} uploaded the {Photo} of {ZedId} {Certification}", UserId, upload.Prefix, zedId, level);
        return new PhotosResponse(await SurveillancePhotosAsync(req.Target, zedId, level, record, ct));
    }

    /// <summary>
    /// Surveillance "From Site Tour": the surveillance SP_ASSESSMENT_RA_UPDATE_PHOTOS prefixes UrlsMasterData + "/surveillance"
    /// and takes the PhotoId out of ".../surveillancemobileapi/SaPhotos/{ZedId}/{Cert}/SiteTour/{PhotoId}.jpg", so the old page
    /// sent "mobileapi/SaPhotos/..." (its BaseUrl removed). The photo must be a site tour photo of this unit.
    /// </summary>
    private async Task<ActionResult<PhotosResponse>> SurveillanceFromTourAsync(PhotoRequest req, long fromId, string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (req.TargetId is not { } requirementId || await AssessmentRecords.ItemAsync(db, AssessmentRecords.RequirementSql, requirementId, zedId, level, ct) is null)
            return NotFound();
        var target = new PhotoTarget("MsmeRequirements", requirementId.ToString(CultureInfo.InvariantCulture), null, "Evidence Photo", 5, null);
        if ((await TargetPhotosAsync(target, zedId, level, ct)).Count >= target.Max) return this.Problem400($"At most {target.Max} photos can be captured here.");
        var tour = (await db.QuerySqlAsync<TourPhotoRow>(SurveillanceTourPhotoSql,
            new { Id = fromId, ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        if (tour is null || !AssessmentInput.IsId(tour.PhotoId?.Trim())) return NotFound();
        var name = AssessmentInput.Text(tour.Name) is { Length: <= EvidenceNames.MaxLength } n ? n : target.DefaultName;

        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_PHOTOS", new
        {
            UserId, ZedId = zedId, CertificationType = level, target.TableName, target.Id, Name = name,
            Url = $"mobileapi/SaPhotos/{zedId}/{level}/SiteTour/{tour.PhotoId!.Trim()}.jpg",
        }, ct);
        log.LogInformation("Assessor {UserId} used site tour photo {PhotoId} as evidence for {ZedId} {Certification}", UserId, fromId, zedId, level);
        return new PhotosResponse((await TargetPhotosAsync(target, zedId, level, ct)).Select(p => ToPhoto(p, zedId, level, p.Text("Photo"))).ToList());
    }

    /// <summary>The uploaded meeting photo or selfie as SP_ASSESSMENT_SA_DETAILS lists it (sets 5, 8 and 12).</summary>
    private async Task<IReadOnlyList<RemotePhoto>> SurveillancePhotosAsync(string target, string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        var sa = await db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS",
            new { UserId, RoleId = ((int)UserRole.DesktopAssessor).ToString(CultureInfo.InvariantCulture), ZedId = zedId, Certification = level }, ct);
        var rows = target switch { "OpenMeeting" => sa[5], "CloseMeeting" => sa[8], _ => sa[12] };
        return rows.Select(p => ToPhoto(p, zedId, level, p.Text("src") is { Length: > 0 } s ? s : p.Text("PhotoPath"))).ToList();
    }

    // ======================================================================== final submit

    public sealed record FinalSubmitCheck(bool Allowed, string? Message, bool RaisesNc)
    {
        /// <summary>2026-11-17 (approved): the items of the Admin's assessor final submit checklist the pop-up asks.</summary>
        public IReadOnlyList<Staff.Quality.SubmissionChecklistController.AskedItem> Checklist { get; init; } = [];

        /// <summary>2026-12-04: what the submit sends (counts, NC or QC) and the digest of the answers, shown by the confirm step.</summary>
        public SubmitSummary? Summary { get; init; }

        /// <summary>
        /// 2026-12-17 (certification test, NC 5 of Bronze ZEDMSME998371): the round is the level's last NC round (the procedure's
        /// extra "0" answer) and items still do not conform: the submit sends the case to partial rejection, not to the unit.
        /// </summary>
        public bool PartialRejection { get; init; }

        /// <summary>The round is the level's last NC round (no NC is raised after it).</summary>
        public bool LastRound { get; init; }
    }

    [HttpPost("final-submit/check")]
    public async Task<ActionResult<FinalSubmitCheck>> CheckFinalSubmit(string zedId, string certification, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        // 2026-12-29: the co-assessor submits the own part; the lead's submit waits for it.
        if (IsCo(record!)) return await CoCheckAsync(zedId, level!, record!, ct);
        if (await WaitsForCoAsync(zedId, level!, record!, ct) is { } waits) return waits;
        var check = await WithRejectionHold(await WithYesEvidence(await WithRemarks(await WithFormChecks(await Confirm(zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, ct);
        var (_, asked) = await ChecklistAsync(zedId, level!, record!, ct);
        return check with
        {
            Checklist = asked.Select(i => new Staff.Quality.SubmissionChecklistController.AskedItem(i.Id, i.Text)).ToList(),
            Summary = await Summary(zedId, level!, record!, check, ct),
        };
    }

    /// <summary>
    /// 2026-12-22 (the user: "Till the clearance of the case, it could not be rejected"): a final submit that would partially reject
    /// the case (the last NC round with items still not conforming) waits while the ZED team's open major / critical observation holds it.
    /// </summary>
    private async Task<FinalSubmitCheck> WithRejectionHold(FinalSubmitCheck check, string zedId, string level, CancellationToken ct) =>
        check.Allowed && check.PartialRejection && await Staff.Quality.QualityObservations.RejectionHoldAsync(db, zedId, level, log, ct) is { } held
            ? check with { Allowed = false, Message = held }
            : check;

    /// <summary>
    /// The summary of the round: NC when the procedure's check says the submit raises non-conformities, Partial (2026-12-17) when
    /// the last NC round still has them (partial rejection, with the agency's review days on main), else QC (the agency).
    /// </summary>
    private async Task<SubmitSummary> Summary(string zedId, string level, RemoteRecord record, FinalSubmitCheck check, CancellationToken ct)
    {
        var outcome = check.RaisesNc ? "NC" : check.PartialRejection ? "Partial" : "QC";
        var summary = await SubmitSummaries.AssessmentAsync(db, zedId, level, record.NcCount ?? 0, site: true, outcome, log, ct);
        return outcome == "Partial" && host.System == PortalSystem.Main
            ? summary with { ReviewDays = await Staff.Monitoring.PartialRejection.DaysForAsync(db, level, log, ct) }
            : summary;
    }

    /// <summary>
    /// 2026-11-17 (approved): the assessor final submit checklist of this page: Remote, or Onsite for a unit reviewed here after the
    /// app's closing meeting (none when the lead already ticked it in the app for this round).
    /// </summary>
    private async Task<(string Stage, IReadOnlyList<ChecklistItem> Asked)> ChecklistAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        var kind = SubmissionChecklists.AssessorSubmitKind;
        var stage = OnsiteReview(record) && !InNcRound(record) ? SubmissionChecklists.Onsite : SubmissionChecklists.Remote;
        if (stage == SubmissionChecklists.Onsite && await SubmissionChecklists.RecordedAsync(db, zedId, level, kind, stage, record.NcCount ?? 0, UserId, ct))
            return (stage, []);
        return (stage, await SubmissionChecklists.AskedAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), kind, stage, ct));
    }

    /// <param name="Checklist">2026-11-17 (approved): the ids of the ticked items of the assessor final submit checklist.</param>
    /// <param name="Digest">2026-12-04: the digest of the confirm step's summary; refused (409 "digest", with the new summary) when the answers changed since.</param>
    public sealed record FinalSubmitRequest(string? Comments, IReadOnlyList<string>? Checklist = null, string? Digest = null);

    [HttpPost("final-submit")]
    public async Task<ActionResult<MessageResponse>> FinalSubmit(string zedId, string certification, FinalSubmitRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, parameters: true);
        if (error is not null) return error;
        var comments = AssessmentInput.Text(req.Comments);
        if (comments is null) return this.Problem400("Please enter comments.");
        if (comments.Length > 2000) return this.Problem400("Comments must be at most 2000 characters.");
        if (Zed.Core.Data.LegacyText.Problem(comments, "comments") is { } unsaved) return this.Problem400(unsaved);
        if (IsCo(record!)) return await CoFinalSubmitAsync(zedId, level!, record!, comments, ct);
        var (checkStage, asked) = await ChecklistAsync(zedId, level!, record!, ct);
        if (SubmissionChecklists.Unticked(asked, req.Checklist) is { } unticked) return this.Problem400(unticked);

        FinalSubmitCheck check;
        RemoteRecord? after;
        await using (await db.LockAsync(FinalSubmitLock, ct))
        {
            // Still the same open assessment or NC round as checked before waiting (a second click finds it submitted).
            var now = await RecordAsync(zedId, level!, ct);
            if (now is null || !IsLead(now) || !IsOpen(now) || now.CertificationStatus != record!.CertificationStatus || now.NcCount != record.NcCount)
                return this.Problem400("This assessment has already been submitted. Please reload the page.");
            // 2026-12-04: still this window's lease, inside the lock.
            await EditLease.RequireAsync(db, Slot(now), UserId, Request, ct);

            // 2026-12-29: after the co-assessor's own final submit only (read again inside the lock).
            if (await WaitsForCoAsync(zedId, level!, now, ct) is { } waits) return this.Problem400(waits.Message!);

            // The old FinalSubmit ran without these checks and took "NC raised" from the browser.
            check = await WithRejectionHold(await WithYesEvidence(await WithRemarks(await WithFormChecks(await Confirm(zedId, level!, now, ct), zedId, level!, now, ct), zedId, level!, now, ct), zedId, level!, now, ct), zedId, level!, ct);
            if (!check.Allowed) return this.Problem400(check.Message ?? "Please complete the assessment before final submit.");
            // 2026-12-04: the answers are still the ones the confirm step summarised (else 409 "digest" with the new summary).
            if (!string.IsNullOrWhiteSpace(req.Digest)) SubmitSummaries.Check(req.Digest, await Summary(zedId, level!, now, check, ct));

            // 2026-12-25 (assessor audit): one transaction, so a failure part-way never leaves half an NC round.
            await db.InTransactionAsync(async tx =>
            {
                await tx.ExecuteProcAsync("SP_ASSESSMENT_RA_FINAL_SUBMIT", new { ZedId = zedId, CertificationType = level, AssessorRemarks = comments }, ct);
                // 2026-12-29: the next round, or a case sent back, needs the co-assessor's submission again.
                if (HasCo(now)) await tx.ExecuteSqlAsync(CoReopenSql, new { now.Id }, ct);
            }, ct);
            after = await RecordAsync(zedId, level!, ct);
        }
        log.LogInformation("Assessor {UserId} final-submitted the site assessment of {ZedId} {Certification} (NC round {Round}, now status {Status}, NC {Nc})",
            UserId, zedId, level, record!.NcCount ?? 0, after?.CertificationStatus, after?.NcCount);
        await SubmissionChecklists.TryRecordAsync(db, log, zedId, level!, SubmissionChecklists.AssessorSubmitKind, checkStage, record.NcCount ?? 0, asked,
            "Lead assessor", null, ActorId, ActorName, ct);
        if (check.RaisesNc)
            await DesktopAssessmentEmails.Create(HttpContext.RequestServices).SendAsync(DesktopAssessmentEmails.Kind.NcRaised, zedId, level!, comments, ct);
        // 2026-12-24 (the user): the agency is mailed that the case waits for its check (a partial rejection on main has its own mail below).
        if (after is not null && (after.CertificationStatus != Staff.Monitoring.ReviewRules.SiteRejected || host.System != PortalSystem.Main))
            await Staff.Monitoring.CaseStepEmails.Create(HttpContext.RequestServices)
                .SubmittedAsync(zedId, level!, OnsiteReview(record) ? "onsite assessment" : "remote assessment", ActorName, after.CertificationStatus, ct);
        // 2026-12-17 (certification test, NC 5 of Bronze ZEDMSME998371): the last round with items still No is a partial rejection
        // (17), reviewed by the agency within the level's days, not a rejection; the agency and the unit are mailed (main).
        if (after?.CertificationStatus == Staff.Monitoring.ReviewRules.SiteRejected)
        {
            // The round reviewed (before the submit): the row's NcCount becomes 6, the legacy "past the NC rounds" marker.
            var round = record.NcCount ?? 0;
            if (host.System != PortalSystem.Main)
                return new MessageResponse($"Assessment submitted. The NCs were not closed in NC {round}, the last NC round: the case is partially rejected and goes to the agency's review.");
            var window = Staff.Monitoring.PartialRejection.Of(DateTime.Now, await Staff.Monitoring.PartialRejection.DaysForAsync(db, level!, log, ct))!;
            await Staff.Monitoring.CaseStepEmails.Create(HttpContext.RequestServices).PartialRejectionAsync(zedId, level!, site: true, round,
                Staff.Monitoring.CaseStepEmails.PartialReason.LastRound, window, ct);
            return new MessageResponse(PartialRejectionMessage(round, window));
        }
        return new MessageResponse(after?.CertificationStatus switch
        {
            14 => $"Assessment submitted. NC {after.NcCount} was raised to the MSME.",
            15 => InNcRound(record) ? "Assessment submitted. The NCs are closed and the assessment goes to the agency." : "Assessment submitted.",
            _ => "Assessment submitted.",
        });
    }

    /// <summary>2026-12-17: the answer to a final submit that partially rejected the case (desktop and site).</summary>
    internal static string PartialRejectionMessage(int round, Staff.Monitoring.PartialRejection.Window window) =>
        $"Assessment submitted. The NCs were not closed in NC {round}, the last NC round: the case is partially rejected. " +
        $"The agency reviews it by {window.ReviewBy.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}; " +
        $"if it does not, the case is rejected on {window.RejectsOn.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}.";

    // ======================================================================== helpers

    /// <summary>Allotment columns of the MsmeCertifications row.</summary>
    public sealed class RemoteRecord
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public int? NcCount { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public string? ModeOfAssessment { get; init; }
        /// <summary>1 once the remote assessment was started (the old "Start Assessment"); the assessment lists count by it.</summary>
        public int? JoinRoomStatus { get; init; }
        /// <summary>Surveillance (2026-11-14, migration 0075): allotted for an onsite visit (MsmeCertifications.AssessmentVisit).</summary>
        public bool OnsiteVisit { get; set; }
        public int? Nc1Status { get; init; }
        public int? Nc2Status { get; init; }
        public int? Nc3Status { get; init; }
        public int? Nc4Status { get; init; }
        public int? Nc5Status { get; init; }
        /// <summary>2026-12-29 (migration 0290): the round the co-assessor final-submitted, by whom, when and the comments.</summary>
        public int? CoSubmittedRound { get; init; }
        public string? CoSubmittedBy { get; init; }
        public DateTime? CoSubmittedOn { get; init; }
        public string? CoSubmittedRemarks { get; init; }

        /// <summary>Status of the current NC round (Nc{NcCount}Status: 1 raised, 2 answered by the MSME).</summary>
        public int CurrentNcStatus => NcCount switch
        {
            1 => Nc1Status ?? 0, 2 => Nc2Status ?? 0, 3 => Nc3Status ?? 0, 4 => Nc4Status ?? 0, 5 => Nc5Status ?? 0, _ => 0,
        };
    }

    public const string RecordSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, ZedId, Certification, CertificationStatus, NcCount, SiteAssessorId, CoAssessorId, ModeOfAssessment, JoinRoomStatus, " +
        "Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status, CoSubmittedRound, CoSubmittedBy, CoSubmittedOn, CoSubmittedRemarks " +
        "FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification";

    /// <summary>Products of an NC round the assessor has not answered yet (the procedure checks them for remote units only).</summary>
    public const string RoundProductsOpenSql =
        "SELECT COUNT(*) FROM MsmeProducts WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount AND IsSaVerified IS NULL";

    /// <summary>
    /// The site exterior photos the MSME sent in an NC round (SP_APP_MSME_INSERT_SITE_EXTERIOR), and those not answered: a site
    /// level's in SaPhotos, a Bronze unit's in MsmePhotos (2026-12-16, ZEDM000041: a Bronze case with a visit; migration 0183).
    /// </summary>
    public const string RoundSitePhotosSql =
        "SELECT COUNT(*) AS Sent, ISNULL(SUM(CASE WHEN P.IsVerified IS NULL THEN 1 ELSE 0 END), 0) AS Unanswered FROM (" +
        "SELECT IsVerified FROM SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount AND PhotoType = 'SiteExteriorPhotos' " +
        "UNION ALL SELECT IsVerified FROM MsmePhotos WHERE @Certification = 'Bronze' AND ZedId = @ZedId AND Certification = @Certification " +
        "AND NcCount = @NcCount AND PhotoType = 'SiteExteriorPhotos') P";

    private sealed class RoundPhotos { public int Sent { get; init; } public int Unanswered { get; init; } }

    public const string MeetingSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, MeetingType FROM Meetings WHERE Id = @Id AND ZedId = @ZedId AND CertificationType = @Certification";

    private sealed class IdRow { public long Id { get; init; } }
    private sealed class MeetingRow { public long Id { get; init; } public string? MeetingType { get; init; } }

    private static string? Level(string? value) => Levels.FirstOrDefault(l => string.Equals(l, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool Is(string? column, string userId) =>
        !string.IsNullOrWhiteSpace(column) && string.Equals(column.Trim(), userId, StringComparison.OrdinalIgnoreCase);

    private bool IsLead(RemoteRecord r) => Is(r.SiteAssessorId, UserId);

    /// <summary>
    /// The old page let the assessor in at status 9 (remote assessment in progress) or 13, and its NC tabs once the MSME had
    /// answered the current round (status 14, Nc{n}Status 2).
    /// </summary>
    public static bool IsOpen(RemoteRecord r) => r.CertificationStatus is 9 or 13 || NcRoundAnswered(r);

    /// <summary>Status 14 with NC 1 to 5 raised (answered by the MSME or not).</summary>
    public static bool InNcRound(RemoteRecord r) => r.CertificationStatus == 14 && r.NcCount is >= 1 and <= 5;

    public static bool NcRoundAnswered(RemoteRecord r) => InNcRound(r) && r.CurrentNcStatus == 2;

    private bool CanAssess(RemoteRecord r) => IsLead(r) && IsOpen(r);

    private async Task<RemoteRecord?> RecordAsync(string zedId, string level, CancellationToken ct)
    {
        var record = (await db.QuerySqlAsync<RemoteRecord>(RecordSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        if (record is not null && MeetingMode) record.OnsiteVisit = await OnsiteVisitAsync(db, zedId, level, log, ct);
        return record;
    }

    private sealed record VisitRow(string? AssessmentVisit);

    /// <summary>Surveillance: the unit was allotted for an onsite visit (migration 0075); false before it.</summary>
    internal static async Task<bool> OnsiteVisitAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<VisitRow>("SELECT AssessmentVisit FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification;",
                new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault();
            return string.Equals(row?.AssessmentVisit?.Trim(), "Onsite", StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogDebug(ex, "AssessmentVisit not read (migration 0075 not applied)");
            return false;
        }
    }

    /// <summary>404 unless the unit is allotted in remote mode with the caller as lead or co-assessor.</summary>
    private async Task<(string? Level, RemoteRecord? Record, ActionResult? Error)> ForViewer(string zedId, string certification, CancellationToken ct)
    {
        var level = await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        if (!AssessmentInput.IsId(zedId) || level is null) return (null, null, this.Problem400("Invalid request."));
        var record = await RecordAsync(zedId, level, ct);
        if (record is null || !ModeAllowed(record) ||
            !(Is(record.SiteAssessorId, UserId) || Is(record.CoAssessorId, UserId)))
            return (level, null, NotFound());
        return (level, record, null);
    }

    /// <summary>
    /// As <see cref="ForViewer"/>, then 403 unless the caller is the lead assessor and the remote assessment is open. On Main
    /// the first change starts a remote-mode unit's assessment when "Start Assessment" was skipped (<see cref="StartOnceAsync"/>;
    /// the assessment lists then count the unit as under site assessment).
    /// In an NC round only <paramref name="roundWork"/> actions (the round's products, site exterior photos and requirements,
    /// and the final submit) are open, as on the old NC tabs; the first assessment's answers, meetings and photos stay as they are.
    /// 2026-12-29: <paramref name="parameters"/> actions (the answers of a parameter, the own final submit) are the co-assessor's
    /// too, until that part is submitted; the caller checks the parameter's owner (<see cref="NotOwnAsync"/>).
    /// 2026-12-04: with <paramref name="lease"/> this window must hold the case's edit lease (renewed here), checked before the
    /// first-change side effect; else 409 "lease" (<see cref="EditConflictException"/>).
    /// </summary>
    private async Task<(string? Level, RemoteRecord? Record, ActionResult? Error)> ForAssessor(string zedId, string certification, CancellationToken ct,
        bool roundWork = false, bool lease = true, bool parameters = false)
    {
        var (level, record, error) = await ForViewer(zedId, certification, ct);
        if (error is not null) return (level, record, error);
        if (!IsLead(record!) && !parameters) return (level, record, Forbidden(LeadsPart));
        if (!IsOpen(record!)) return (level, record, Forbidden(InNcRound(record!)
            ? "The MSME has not submitted its answers to this NC round yet."
            : "This remote assessment is not open."));
        if (InNcRound(record!) && !roundWork)
            return (level, record, Forbidden("In an NC round only the NC answers can be assessed."));
        if (!IsLead(record!))
        {
            if (CoSubmitted(record!)) return (level, record, Forbidden(CoDone));
            if (!await CoRequiredAsync(zedId, level!, record!, ct)) return (level, record, Forbidden(NothingForCo));
        }
        if (!lease) return (level, record, null);   // the lease endpoint: no change is made
        await EditLease.RequireAsync(db, Slot(record!), UserId, Request, ct);
        await StartOnceAsync(zedId, level!, record!, ct);
        return (level, record, null);
    }

    /// <remarks>2026-12-29: the co-assessor has an own editing window, so both assessors can work at the same time.</remarks>
    private EditLease.Slot Slot(RemoteRecord record) => new(IsCo(record) ? EditLease.Table.CoAssessor : EditLease.Table.Case, record.Id);

    /// <summary>
    /// 2026-12-04: POST .../lease — takes, renews or (<c>takeover</c>) takes over this window's edit lease of the case (the lead
    /// assessor of an open assessment or NC round). <c>editing</c> false = another window edits, this one is read-only.
    /// </summary>
    [HttpPost("lease")]
    public async Task<ActionResult<EditLease.LeaseResponse>> Lease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        var (_, record, error) = await ForAssessor(zedId, certification, ct, roundWork: true, lease: false, parameters: true);
        if (error is not null) return error;
        return await EditLease.RequestAsync(db, Slot(record!), UserId, req, ct);
    }

    /// <summary>2026-12-04: POST .../lease/release — the window closes: its lease ends now (only its own token's).</summary>
    [HttpPost("lease/release")]
    public async Task<IActionResult> ReleaseLease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        // 2026-12-17 (certification test: a 404 in the browser after the site Final Submit): the window closes once the case has
        // moved on (an onsite case at 15 is no longer one ForViewer lists), so the release only needs the case and its assessor.
        // It ends this window's own token only.
        var level = await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification, log, ct);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");
        var record = await RecordAsync(zedId, level, ct);
        if (record is null || !(Is(record.SiteAssessorId, UserId) || Is(record.CoAssessorId, UserId))) return NotFound();
        await EditLease.ReleaseAsync(db, Slot(record), req.Token, ct);
        return NoContent();
    }

    private bool ModeAllowed(RemoteRecord r) => ModeAllowed(r, host.System);

    /// <summary>
    /// Main: units allotted in remote mode, and onsite units once the SA app's closing meeting is in (status 13) or in an NC
    /// round (status 14): the lead assessor then reviews and final-submits the site assessment here, as the old
    /// Assessment/SaDetails page did through the same Remote actions. Surveillance: also "Onsite Assessment" (what its
    /// allotment stores; shown as Remote).
    /// </summary>
    private static bool ModeAllowed(RemoteRecord r, PortalSystem system)
    {
        var m = r.ModeOfAssessment?.Trim();
        return string.Equals(m, RemoteMode, StringComparison.OrdinalIgnoreCase) ||
               (string.Equals(m, OnsiteMode, StringComparison.OrdinalIgnoreCase) &&
                ((system == PortalSystem.Surveillance && !r.OnsiteVisit) || r.CertificationStatus == 13 || InNcRound(r)));
    }

    /// <summary>
    /// 2026-11-30 (the owner): a site assessment done onsite with the SA app (<see cref="OnsiteReview"/>) keeps the evidence the
    /// app recorded. Reviewing it here the lead assessor changes only the conformance, remarks, comments and answers: no meeting
    /// participant or photo is added, uploaded or removed in any section. 403 with the reason, else null.
    /// </summary>
    private ObjectResult? EvidenceLocked(RemoteRecord r) => OnsiteReview(r)
        ? Forbidden("This site assessment was done onsite with the SA app: its evidence cannot be added or removed here. You can change the conformance and remarks.")
        : null;

    /// <summary>Main onsite unit after the app's closing meeting: reviewed here, without the video room.</summary>
    private bool OnsiteReview(RemoteRecord r) =>
        (host.System != PortalSystem.Surveillance && string.Equals(r.ModeOfAssessment?.Trim(), OnsiteMode, StringComparison.OrdinalIgnoreCase))
        // 2026-11-14: a surveillance onsite visit, reviewed here after the assessor app's closing meeting as well.
        || (host.System == PortalSystem.Surveillance && r.OnsiteVisit);

    /// <summary>
    /// 2026-12-04 (migration 0133): the ZED SA app's own answers, the reference of an onsite review (<see cref="SiteAppAnswers"/>).
    /// A remote assessment has no app stage: nothing is read and nothing is restricted.
    /// </summary>
    private async Task<SiteAppAnswers.Snapshot> AppAnswersAsync(string zedId, string level, RemoteRecord record, CancellationToken ct) =>
        OnsiteReview(record) ? await SiteAppAnswers.LoadAsync(db, zedId, level, log, ct) : SiteAppAnswers.Snapshot.Empty;

    /// <summary>
    /// The certification level when <paramref name="userId"/> is an assessor (2026-12-29: lead or co-assessor) of the unit's open remote assessment
    /// (the checks of <see cref="ForAssessor"/>), else null. Used by the desktop assessment's "opened" call, which this page
    /// makes for evidences as the old page did (<see cref="DesktopAssessmentController.Opened"/>).
    /// </summary>
    public static async Task<string?> AssessorOfOpenAssessmentAsync(
        ISqlExecutor db, PortalSystem system, string userId, string zedId, string certification, CancellationToken ct)
    {
        var level = await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct);   // 2026-11-27: or the case's flow (0117)
        if (!AssessmentInput.IsId(zedId) || level is null) return null;
        var record = (await db.QuerySqlAsync<RemoteRecord>(RecordSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        return record is not null && ModeAllowed(record, system) && (Is(record.SiteAssessorId, userId) || Is(record.CoAssessorId, userId)) && IsOpen(record)
            ? level : null;
    }

    private ObjectResult Forbidden(string message) => Problem(title: message, statusCode: StatusCodes.Status403Forbidden);

    private async Task<MeetingRow?> MeetingAsync(long id, string zedId, string level, CancellationToken ct) =>
        (await db.QuerySqlAsync<MeetingRow>(MeetingSql,
            new { Id = id, ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct))
        .FirstOrDefault(m => m.MeetingType is "Open Meeting" or "Close Meeting");

    /// <summary>Maps the page's photo target to the procedure's TableName/Id/Name, after checking the id belongs to the unit.</summary>
    private async Task<(PhotoTarget? Target, ActionResult? Error)> TargetAsync(PhotoRequest req, string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        string Id(long v) => v.ToString(CultureInfo.InvariantCulture);
        switch (req.Target)
        {
            case "SiteExterior":
                return (new PhotoTarget("SiteExteriorPhotos", null, null, "Site Exterior Photo", 2, null), null);
            case "SiteTour":
                // The old page passed the certification row (TableName MsmeCertifications), which the procedure files as SiteTour.
                return (new PhotoTarget("MsmeCertifications", Id(record.Id), null, "Site Tour", 20, null), null);
            case "OpenMeeting" or "CloseMeeting":
                if (req.TargetId is not { } meetingId || await MeetingAsync(meetingId, zedId, level, ct) is not { } meeting ||
                    meeting.MeetingType != (req.Target == "OpenMeeting" ? "Open Meeting" : "Close Meeting"))
                    return (null, NotFound());
                // SP_ASSESSMENT_SA_DETAILS lists meeting photos by these exact names.
                var meetingName = req.Target == "OpenMeeting" ? "Opening Meeting Photo" : "Closing Meeting Photo";
                return (new PhotoTarget("Meetings", Id(meetingId), meetingName, meetingName, 1, null), null);
            case "ProductPhoto" or "ProductDescriptionPhoto":
                if (req.TargetId is not { } productId || await AssessmentRecords.ItemAsync(db, AssessmentRecords.ProductSql, productId, zedId, level, ct) is null)
                    return (null, NotFound());
                // The procedure picks the product column by these exact names.
                var productName = req.Target == "ProductPhoto" ? "Product Photo" : "Product Description Photo";
                return (new PhotoTarget("MsmeProducts", Id(productId), productName, productName, 1, productName), null);
            case "Requirement":
                if (req.TargetId is not { } requirementId || await AssessmentRecords.ItemAsync(db, AssessmentRecords.RequirementSql, requirementId, zedId, level, ct) is null)
                    return (null, NotFound());
                return (new PhotoTarget("MsmeRequirements", Id(requirementId), null, "Evidence Photo", 5, null), null);
            default:
                return (null, this.Problem400("Invalid request."));
        }
    }

    private async Task<IReadOnlyList<IDictionary<string, object?>>> TargetPhotosAsync(PhotoTarget target, string zedId, string level, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_ASSESSMENT_RA_GET_UPDATED_PHOTOS", new
        {
            UserId, ZedId = zedId, CertificationType = level, target.TableName, target.Id, Name = target.CountName,
        }, ct))[0];

    private RemotePhoto ToPhoto(IDictionary<string, object?> p, string zedId, string level, string? stored) =>
        new(long.TryParse(p.Text("Id"), out var id) ? id : 0,
            NullIfEmpty(p.Text("Name")),
            RemoteFiles.Url(zedId, level, stored, MeetingMode))
        {
            CreatedDate = p.TryGetValue("CreatedDate", out var created) ? created switch
            {
                DateTime d => d.ToString("MMMM dd, yyyy hh:mm tt", CultureInfo.InvariantCulture),
                string text => NullIfEmpty(LegacyClock.Fix(text)),
                _ => null,
            } : null,
            Latitude = Staff.SiteReview.SiteReviewController.Coordinate(p.Text("Latitude")),
            Longitude = Staff.SiteReview.SiteReviewController.Coordinate(p.Text("Longitude")),
        };

    /// <summary>The row exists for this ZED ID and certification, in the record's current round (0 before any NC).</summary>
    private async Task<bool> InCurrentRound(string sql, long id, string zedId, string level, RemoteRecord record, CancellationToken ct) =>
        await AssessmentRecords.ItemAsync(db, sql, id, zedId, level, ct) is { } item && (item.NcCount ?? 0) == (record.NcCount ?? 0);

    private async Task<int> CountAsync(string sql, string zedId, string level, int ncCount, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(sql, new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = ncCount }, ct))
        .FirstOrDefault();

    private async Task<RoundPhotos> RoundPhotosAsync(string zedId, string level, int ncCount, CancellationToken ct) =>
        (await db.QuerySqlAsync<RoundPhotos>(RoundSitePhotosSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = ncCount }, ct)).FirstOrDefault() ?? new RoundPhotos();

    /// <summary>SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT's texts for unanswered parameters: the co-assessor's, and anybody's.</summary>

    /// <summary>The surveillance SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT's refusal when no recording link was added.</summary>
    internal const string RecordingLinkMissing = "Please submit Meeting recording link.";

    /// <summary>
    /// The checks the surveillance procedure makes after the recording link (closing meeting comments and two participants,
    /// remarks for each "No"), with its texts; NULL when all pass. Used for an onsite visit only. 2026-12-24 (migration 0281): the
    /// remarks only of a requirement without checkpoints, as <see cref="RequirementRemarks.MissingSql"/> (the page has no box for the others).
    /// </summary>
    internal const string OnsiteVisitConfirmSql = """
        SELECT CASE
            WHEN EXISTS (SELECT 1 FROM Meetings WHERE CertificationType = @Certification AND ZedId = @ZedId AND MeetingType = 'Close Meeting' AND FieldComments IS NULL)
                THEN 'Please submit closing meeting comments.'
            WHEN (SELECT COUNT(*) FROM MeetingParticipants WHERE CertificationType = @Certification AND ZedId = @ZedId AND MeetingType = 'Close Meeting') < 2
                THEN 'Minimum two participants needed in closing meeting.'
            WHEN EXISTS (SELECT 1 FROM MsmeRequirements R WHERE R.SectionType = @Certification AND R.ZedId = @ZedId AND R.SaConformance = 'No' AND R.SaAssessorRemarks IS NULL
                         AND NOT EXISTS (SELECT 1 FROM MsmeOptions O WHERE O.ZedId = R.ZedId AND O.SectionType = R.SectionType
                             AND LTRIM(RTRIM(O.SectionCode)) = LTRIM(RTRIM(R.SectionCode)) AND LTRIM(RTRIM(O.RequirementCode)) = LTRIM(RTRIM(R.RequirementCode))))
                THEN 'Please provide remarks for the parameters with SaConformance as "No"'
        END AS ErrorMessage;
        """;

    /// <summary>
    /// 2026-12-01: the opening and closing meetings of a remote assessment, each with its photo (SaPhotos.PhotoType = the
    /// meeting type), its remarks (Meetings.FieldComments) and at least one participant from the unit (a name other than the
    /// allotted assessors'), as the SA app asks of the opening meeting (caa1ae6f). The first refusal, else no row.
    /// </summary>
    internal const string MeetingsCompleteSql = """
        DECLARE @Lead varchar(200), @Co varchar(200);
        SELECT TOP (1) @Lead = UPPER(LTRIM(RTRIM(L.UserName))), @Co = UPPER(LTRIM(RTRIM(O.UserName)))
        FROM dbo.MsmeCertifications C
        OUTER APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = C.SiteAssessorId) L
        OUTER APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE UserId = C.CoAssessorId) O
        WHERE C.ZedId = @ZedId AND C.Certification = @Certification;
        SELECT TOP (1) M.Msg FROM (VALUES
            (1, 'Open Meeting', 'P', 'Please capture the opening meeting photo.'),
            (2, 'Open Meeting', 'C', 'Please enter the opening meeting comments.'),
            (3, 'Open Meeting', 'U', 'Please add at least one participant from the unit (besides the assessors) in the opening meeting.'),
            (4, 'Close Meeting', 'P', 'Please capture the closing meeting photo.'),
            (5, 'Close Meeting', 'C', 'Please enter the closing meeting comments.'),
            (6, 'Close Meeting', 'U', 'Please add at least one participant from the unit (besides the assessors) in the closing meeting.')
        ) M(No, MeetingType, Kind, Msg)
        WHERE (M.Kind = 'P' AND NOT EXISTS (SELECT 1 FROM dbo.SaPhotos P WHERE P.ZedId = @ZedId AND P.Certification = @Certification AND P.PhotoType = M.MeetingType))
           OR (M.Kind = 'C' AND NOT EXISTS (SELECT 1 FROM dbo.Meetings G WHERE G.ZedId = @ZedId AND G.CertificationType = @Certification AND G.MeetingType = M.MeetingType
                                            AND LEN(LTRIM(RTRIM(ISNULL(G.FieldComments, '')))) > 0))
           OR (M.Kind = 'U' AND NOT EXISTS (SELECT 1 FROM dbo.MeetingParticipants R WHERE R.ZedId = @ZedId AND R.CertificationType = @Certification AND R.MeetingType = M.MeetingType
                                            AND LEN(LTRIM(RTRIM(ISNULL(R.Name, '')))) > 0
                                            AND UPPER(LTRIM(RTRIM(R.Name))) <> ISNULL(@Lead, '') AND UPPER(LTRIM(RTRIM(R.Name))) <> ISNULL(@Co, '')))
        ORDER BY M.No;
        """;

    private async Task<FinalSubmitCheck> Confirm(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        // An NC round: every product and site exterior photo set the MSME sent must be answered (the procedure checks the
        // products of remote units only, and an unanswered photo set would pass as conforming).
        if (InNcRound(record) && record.NcCount is { } round)
        {
            if (NcRoundAnswered(record)) await SettleRoundRequirementsAsync(zedId, level, round, ct);
            if (await CountAsync(RoundProductsOpenSql, zedId, level, round, ct) > 0)
                return new FinalSubmitCheck(false, "You may have missed assessment of one or more products of this NC round. Please review.", false);
            if ((await RoundPhotosAsync(zedId, level, round, ct)).Unanswered > 0)
                return new FinalSubmitCheck(false, "You may have missed assessment of the site exterior photos of this NC round. Please review.", false);
        }
        var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT", new { ZedId = zedId, CertificationType = level }, ct);
        var row = sets[0].FirstOrDefault();
        var allowed = row is not null && row.Text("AllowFinalSubmit") == "1";
        var message = row?.Text("ErrorMessage") is { Length: > 0 } m ? m : null;
        // 2026-12-29 (migration 0303): the details of each product, on a case whose form asks them.
        if (allowed && await ProductDetailsMissingAsync(zedId, level, record, ct) is { } details) (allowed, message) = (false, details);
        // 2026-11-14 (Onsite surveillance): an onsite visit has no meeting recording (the page offers none), but the
        // surveillance procedure asks for one before its last checks; for a visit those last checks are made here instead.
        if (!allowed && MeetingMode && record.OnsiteVisit && message == RecordingLinkMissing)
        {
            message = (await db.QuerySqlAsync<string?>(OnsiteVisitConfirmSql,
                new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
            allowed = message is null;
        }
        // 2026-12-01 (the owner, ZEDM000023 Bronze remote closed without a closing meeting): the procedure asks for the closing
        // meeting of Silver only (Bronze and Gold had no remote assessment on the old portal). Every level's first round done on
        // this page now needs both meetings complete; an onsite review keeps what the SA app recorded. Surveillance stores its
        // meeting photos through the app's procedure and its own confirm procedure checks the closing meeting.
        if (allowed && !MeetingMode && !InNcRound(record) && !OnsiteReview(record))
        {
            var unit = new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) };
            message = (await db.QuerySqlAsync<string?>(MeetingsCompleteSql, unit, ct)).FirstOrDefault()
                // 2026-12-01: and the lead's punch-in and punch-out of the Attendance tab (RemoteAssessmentController.Attendance).
                ?? (await db.QuerySqlAsync<string?>(AttendanceCompleteSql, unit, ct)).FirstOrDefault();
            allowed = message is null;
        }
        // 2026-12-01 (the user: "yes, same as main"): the surveillance assessment on the meeting link (its own procedure checks the
        // meetings) needs the lead's punch-in and punch-out of the Attendance tab too; an onsite visit keeps the app's attendance.
        if (allowed && MeetingMode && !record.OnsiteVisit && !InNcRound(record))
        {
            message = (await db.QuerySqlAsync<string?>(AttendanceCompleteSql,
                new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
            allowed = message is null;
        }
        // With NcCount >= 5 the procedure returns an extra "0" set before the real answer; the old action read the second set.
        // 2026-12-17: that extra set marks the level's last NC round (FN_V4_NC_ROUNDS): its real answer (the last set) sends the case
        // to partial rejection, not to the unit.
        var lastRound = sets.Count > 2;
        return new FinalSubmitCheck(allowed, allowed ? null : message ?? "Please complete the assessment before final submit.",
            sets[1].FirstOrDefault()?.Text("RaisedForNc") == "1")
        {
            LastRound = lastRound,
            PartialRejection = lastRound && sets[^1].FirstOrDefault()?.Text("RaisedForNc") == "1",
        };
    }

    private static string? Validation(ValidationRequest req, out string? verified, out string? remarks)
    {
        verified = AssessmentInput.YesNo(req.IsVerified);
        remarks = AssessmentInput.Text(req.Remarks);
        if (verified is null) return "Please select Yes or No.";
        if (verified == "No" && remarks is null) return "Please enter remarks.";
        if (remarks?.Length > 1000) return "Remarks must be at most 1000 characters.";
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return unsaved;
        return null;
    }

    private static string? Comments(string? value, out string? comments)
    {
        comments = AssessmentInput.Text(value);
        if (comments is null) return "Please enter comments.";
        if (comments.Length > 2000) return "Comments must be at most 2000 characters.";
        if (Zed.Core.Data.LegacyText.Problem(comments, "comments") is { } unsaved) return unsaved;
        return null;
    }

    private string StorageRoot => Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));

    private void TryDelete(string path)
    {
        try { System.IO.File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning(ex, "Could not remove {Path}", path); }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static object? Display(object? value) => value switch
    {
        null or DBNull => null,
        DateTime d => d.ToString("MMMM dd, yyyy hh:mm tt", CultureInfo.InvariantCulture),
        // 2026-11-22: a legacy "HH:mm tt" time text ("17:29 PM") on the 12-hour clock.
        string s => global::Zed.Core.Data.LegacyClock.Fix(s),
        _ => value,
    };

    private static Dictionary<string, object?> Pick(IDictionary<string, object?> row, string[] fields) =>
        fields.ToDictionary(f => f, f => row.TryGetValue(f, out var v) ? Display(v) : null);

    private static List<Dictionary<string, object?>> Pick(IEnumerable<IDictionary<string, object?>> rows, string[] fields) =>
        rows.Select(r => Pick(r, fields)).ToList();
}
