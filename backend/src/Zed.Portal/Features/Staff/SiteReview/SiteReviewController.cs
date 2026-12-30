using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Portal.Features.Staff.SiteReview;

/// <summary>
/// The staff review page of a Silver/Gold site (onsite/remote) assessment (Views/Assessment/SaDetails.cshtml)
/// and the site assessor's "SA Verification" list (Views/Assessment/SiteVerification.cshtml). Port of
/// AssessmentController.SaDetails/SiteVerification and the reads the page made: GetDaDetails
/// (SP_ASSESSMENT_DA_DETAILS), GetSaDetails (SP_ASSESSMENT_SA_DETAILS), GetDaDetailsByNc
/// (SP_ASSESSMENT_DA_DETAILS_NC) and GetList with allotment type SA (SP_ASSESSMENT_ALLOT_LIST).
/// <para>
/// The old reads had no sign-in and took the ZED ID from the request (SECURITY-FINDINGS #33), and the page
/// loaded photos from public addresses (#34). Here: the roles of the old page; the procedures get UserId/RoleId
/// from the cookie (they hide records not allotted to an agency or assessor, and SP_ASSESSMENT_SA_DETAILS shows
/// QC and the desktop-only assessor no site data, as before); the record must also pass
/// <see cref="CertificationRecord.CanView"/>; only the shown columns are returned; files are served by
/// <see cref="File"/> after the same check.
/// </para>
/// The agency and master-admin actions of the page are in <see cref="MonitoringReviewController"/> (and the
/// exemption change in <see cref="DesktopAssessmentController"/>). 2026-12-03 (the owner: "One page"): the site assessor's
/// own actions on an onsite case (validate, conformance, remarks, OFI, meeting comments, NC review, final submit) are made on
/// this page through <see cref="Remote.RemoteAssessmentController"/>'s endpoints, which keep their own checks.
/// <para>
/// Also served by the Surveillance host (SurveillanceWeb Assessment/SaDetails, ZED_SURVEILLANCE procedures with the
/// same parameters): the response then carries the meeting link and the recording links of the surveillance
/// (<see cref="SurveillanceInfo"/>), and <see cref="Original"/> shows the original certification assessment from
/// main (the old GetDaDetailsFromZedLive / GetSaDetailsFromZedLive, which had no role check: SECURITY-FINDINGS #112).
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[Route("api/staff/site-review")]
public sealed class SiteReviewController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    PortalHost host,
    ILogger<SiteReviewController> log) : StaffApiController
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    /// <summary>Levels with a site assessment.</summary>
    private static string[] SiteLevels => SiteAssessment.AssessmentInputs.SiteLevels;

    private static readonly string[] MsmeFields =
    [
        "ZedId", "Certification", "PUnitName", "UdyogAadharNo", "PlantAddress", "BasicInfoStatus", "DocVerifiAllot",
        "DesktopVerificationCompleted", "ModeOfAssessment", "AssessmentDate", "CompletedOn",
        "Nc1Raised", "Nc1Submitted", "Nc2Raised", "Nc2Submitted", "Nc3Raised", "Nc3Submitted", "Nc4Raised", "Nc4Submitted",
        "Nc5Raised", "Nc5Submitted", "NcClosed", "GetCertified",
        "CertificationStatus", "NcCount", "NcStatus", "Nc1Status", "Nc2Status", "Nc3Status", "Nc4Status", "Nc5Status",
        "IsAutoReject", "SendBackStatus", "SendBackRemarks", "SaAssessorRemarks", "IsSaVerified",
        "AuditsConducted", "SaAuditsConducted", "DomesticCustomers", "SaDomesticCustomers", "InternationalCustomers", "SaInternationalCustomers",
        "RawMaterialImported", "SaRawMaterialImported", "OutsourcedProcesses", "SaOutsourcedProcesses", "EnergySources", "SaEnergySources",
        "ManufacturingCapacityValue", "ManufacturingCapacityUnits", "SaManufacturingCapacityValue", "SaManufacturingCapacityUnits",
        "MonthlyUtilizationValue", "MonthlyUtilizationUnits", "SaMonthlyUtilizationValue", "SaMonthlyUtilizationUnits",
    ];

    /// <summary>Agency and assessor names; the old page hid them from QC users.</summary>
    private static readonly string[] StaffNameFields =
    [
        "CertificationBodyUserId", "AgencyName", "DesktopAssessorId", "DesktopAssessorName",
        "SiteAssessorId", "SiteAssessorName", "CoAssessorId", "CoAssessorName",
    ];

    private static readonly string[] RawMaterialFields = ["ModeOfAssessment", "RawMaterialName", "Percentage", "CountryName"];
    private static readonly string[] SectionFields = ["Id", "SectionCode", "SectionName", "iButton", "IsAssessmentExcempted", "OfiComments"];
    private static readonly string[] SectionAssessorFields = ["AllotedAssessorId", "AllotedAssessorName", "AssessorRank"];
    private static readonly string[] RequirementFields =
        ["Id", "SectionCode", "RequirementCode", "RequirementId", "RequirementName", "Conformance", "AssessorRemarks", "UpdatedDate", "SaConformance", "SaAssessorRemarks", "SaUpdatedDate"];
    private static readonly string[] NcRequirementFields = ["Id", "SectionCode", "RequirementCode", "RequirementName", "SaConformance", "SaAssessorRemarks", "MsmeComments", "PreviousAssessorRemarks"];
    private static readonly string[] OptionFields = ["SectionCode", "RequirementCode", "OptionCode", "OptionName"];
    private static readonly string[] SubOptionFields = ["SectionCode", "RequirementCode", "OptionCode", "SubOptionCode", "SubOptionName"];
    private static readonly string[] EvidenceFields = ["Id", "SectionCode", "RequirementCode", "EvidenceName", "NcCount", "SyncedDate"];
    private static readonly string[] SiteVerificationFields =
        ["ZedId", "Certification", "CertificationBodyUserId", "AssessorName", "PUnitName", "EnterpriseName", "UnitAddress", "StateName", "DesktopReasonForRejection"];

    /// <summary>
    /// The "Assessment Agency" column is CertificationBodyUserId and AssessorName (the agency's name). The SA branch of
    /// SP_ASSESSMENT_ALLOT_LIST (main and surveillance) returns the id only, so the old page's AssessorName was always blank;
    /// the names are read from Users here.
    /// </summary>
    internal const string AgencyNamesSql = "SELECT UserId, UserName FROM dbo.Users WHERE RoleId = 2 AND UserId IN @UserIds";

    private sealed record UserNameRow(string? UserId, string? UserName);
    private sealed record NcClosureRow(DateTime? NcFinalClosureDt);

    internal const string NcClosureSql = "SELECT NcFinalClosureDt FROM dbo.MsmeCertifications WHERE Id = @Id;";

    /// <summary>The case's NC final closure date (null without one, or on a database without the column).</summary>
    private async Task<DateTime?> NcClosureAsync(long id, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<NcClosureRow>(NcClosureSql, new { Id = id }, ct)).FirstOrDefault()?.NcFinalClosureDt;
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 207)
        {
            return null;
        }
    }

    public sealed record Photo(long? Id, string? Name, string? Url, string? CreatedDate, string? IsVerified, string? AssessorRemarks)
    {
        /// <summary>2026-12-03 (the owner: "show lat lon in single line on each picture"): where the app took it (null without a fix).</summary>
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        /// <summary>2026-12-15 (the user: a PDF uploaded from the app did not open): the file is a PDF (SaPhotos.PhotoExtension), shown as a link.</summary>
        public bool Pdf { get; init; }
        /// <summary>2026-12-30: when the phone says the picture was taken; <see cref="CreatedDate"/> is when it was received.</summary>
        public string? TakenAt { get; init; }
        /// <summary>2026-12-30: an outside picture the app let through without confirming it as real (OutsidePictures).</summary>
        public bool NotConfirmed { get; init; }
    }

    public sealed record Meeting(long? Id, string? Comments, IReadOnlyList<Photo> Photos, IReadOnlyList<Dictionary<string, object?>> Participants)
    {
        /// <summary>2026-12-03: when the meeting was held (Meetings.CreatedDate) and where the assessor stood (Meetings.Latitude/Longitude).</summary>
        public string? HeldOn { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
    }

    public sealed record Product(
        long? Id, string Source, string? ProductName, string? Exported,
        string? PhotoUrl, string? DescriptionUrl, string? DescriptionKind,
        string? IsVerified, string? AssessorRemarks, string? IsSaVerified, string? SaAssessorRemarks,
        IReadOnlyList<Photo> Photos)
    {
        /// <summary>
        /// 2026-12-15 (the user: "the product description picture is not in its place"): the Product Label/Description files the
        /// ZED SA app took (SaPhotos.PhotoType 'ProductDescriptionPhotos'); <see cref="Photos"/> keeps the product photos only.
        /// </summary>
        public IReadOnlyList<Photo> DescriptionPhotos { get; init; } = [];
    }

    public sealed record EvidencePhoto(string? SectionCode, string? RequirementCode, string? RequirementId, string? Name, string? Url, string? CreatedDate);

    public sealed record NcProduct(
        long? Id, string? ProductName, string? Exported, int NcCount, string? ProductParentId,
        string? PhotoUrl, string? DescriptionUrl, string? DescriptionKind, string? IsSaVerified, string? SaAssessorRemarks, string? MsmeRemarks);

    public sealed record NcRound(
        int NcCount,
        IReadOnlyList<NcProduct> Products,
        IReadOnlyList<NcProduct> OldProducts,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Dictionary<string, object?>> Evidences,
        IReadOnlyList<Photo> Photos,
        long? CommentsId,
        string? AssessorComments);

    public sealed record Permissions(
        ReviewActions Review,
        bool CanWithdrawExemption,     // master admin: exemption Yes -> No until the onsite opening meeting (2026-12-14)
        bool AssessorOnCurrentPortal); // the user is the site/co-assessor and the site assessment is open: the page loads the assessor's actions (api/staff/remote)

    public sealed record SaDetailsResponse(
        string ZedId,
        string Certification,
        string Role,
        Dictionary<string, object?> Msme,
        Dictionary<string, object?>? Location,
        IReadOnlyList<Photo> DaSelfies,
        IReadOnlyList<Photo> DaSiteExterior,
        IReadOnlyList<Photo> SaSelfies,
        IReadOnlyList<Photo> SaSiteExterior,
        IReadOnlyList<Product> Products,
        IReadOnlyList<Dictionary<string, object?>> RawMaterials,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Dictionary<string, object?>> Evidences,
        IReadOnlyList<EvidencePhoto> EvidencePhotos,
        IReadOnlyList<Photo> SiteTour,
        Meeting? OpenMeeting,
        Meeting? CloseMeeting,
        IReadOnlyList<Dictionary<string, object?>> Attendance,
        IReadOnlyList<Dictionary<string, object?>> Consultants,
        IReadOnlyList<NcRound> NcRounds,
        Permissions Permissions,
        SurveillanceInfo? Surveillance = null)
    {
        /// <summary>
        /// 2026-11-30 (the owner): an onsite assessment's site tour by section (Admin → Site Tour Sections, the unit's), in
        /// the Admin's order, with the ids of the photos in <see cref="SiteTour"/> filed under each; null otherwise.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<SiteTourSections.Group>? SiteTourSections { get; init; }

        /// <summary>2026-12-30: the hours on site between the opening and the closing meeting (<see cref="SiteVisit"/>); null until both are held.</summary>
        public SiteVisit? Visit { get; init; }

        /// <summary>
        /// 2026-12-15 (the user: after the last round an open NC goes to partial rejection): the level's NC rounds as the Admin set
        /// them (Certification Levels; 5 when not set), the rounds the final submits allow (<see cref="CertLevels.LevelNcRules"/>).
        /// </summary>
        public int NcRoundLimit { get; init; } = CertLevels.LevelNcRules.DefaultRounds;

        /// <summary>
        /// 2026-12-03 (the owner: "Show the details checkpoint wise as in assessor mobile app"): the checkpoints of the unit's
        /// requirement rows (first assessment and NC rounds, by MsmeRequirements.Id) with the desktop and the site answer, the
        /// ticked action items and remarks (<see cref="CheckpointAnswers"/>, as the site assessment page reads them). Empty
        /// before migration 0039.
        /// </summary>
        public IReadOnlyList<CheckpointAnswers.Checkpoint> Checkpoints { get; init; } = [];

        /// <summary>2026-12-11: the desktop assessment's ESG / Social-OHS check list (CheckListType "ESG" or "SOCIAL/OHS").</summary>
        public IReadOnlyList<Dictionary<string, object?>> EsgCheckList { get; init; } = [];

        /// <summary>2026-12-14: the agency's open send back to the site assessor (who, when, remarks; <see cref="SentBackNote"/>).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public SentBackNote.Note? SentBack { get; init; }

        /// <summary>
        /// 2026-12-15 (the user): a partial rejection (status 7 / 17): when it happened, the last day to review it and the day the
        /// system rejects it on its own (<see cref="Monitoring.PartialRejection"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Monitoring.PartialRejection.Window? PartialRejection { get; init; }

        /// <summary>2026-12-21 (migration 0263): the unit's replies per raised checkpoint, every round (shown next to the checkpoint).</summary>
        public IReadOnlyList<NcCheckpointReplyView> NcCheckpointReplies { get; init; } = [];

        /// <summary>
        /// 2026-12-22 (migration 0264, approved NC review design): the NC reply files the signed-in user opened (reply documents by
        /// MsmeEvidences.Id, checkpoint photos by their row id); the site assessor answers a round's checkpoint once every file of
        /// its reply is opened (recorded by the remote assessment's nc-viewed).
        /// </summary>
        public NcReplyViews.Viewed NcViewed { get; init; } = NcReplyViews.Viewed.None;
    }

    /// <summary>
    /// Surveillance only: the meeting link of the allotment, the recordings of the remote meeting and the sections of
    /// the surveillance with their assessors (SP_ASSESSMENT_SA_DETAILS set 14: the page's "SURVEILLANCE ASSESSMENT PLAN").
    /// </summary>
    public sealed record SurveillanceInfo(
        string? MeetingLink, IReadOnlyList<RecordingLink> RecordingLinks, bool HasOriginal,
        IReadOnlyList<Dictionary<string, object?>>? PlanSections = null);

    public sealed record RecordingLink(string Url, string? CreatedDate);

    /// <summary>The original certification assessment on main, shown read-only on the surveillance review page.</summary>
    public sealed record OriginalResponse(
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
        IReadOnlyList<Photo> SaSelfies,
        IReadOnlyList<Photo> SaSiteExterior,
        IReadOnlyList<Photo> SiteTour,
        Meeting? OpenMeeting,
        Meeting? CloseMeeting,
        Dictionary<string, object?>? Location = null);

    public const string SiteFinalCommentSql =
        "SELECT COUNT(*) FROM AssessorComments WHERE ZedId = @ZedId AND Certification = @Certification AND AssessmentType = 'SA' " +
        "AND LTRIM(RTRIM(SaAssessorRemarks)) = @Remark";

    /// <summary>
    /// 2026-12-16 (the user, approved Onsite assessment card): when the site (or remote) assessment was first submitted, the first
    /// final-submit comment SP_ASSESSMENT_RA_FINAL_SUBMIT writes (AssessorComments, 'SA', round 0).
    /// </summary>
    public const string SiteSubmittedSql =
        "SELECT TOP (1) FORMAT(CertificationStatusDate, 'MMMM d, yyyy hh:mm tt') FROM AssessorComments " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND AssessmentType = 'SA' AND ISNULL(NcCount, 0) = 0 " +
        "AND CertificationStatusDate IS NOT NULL ORDER BY CertificationStatusDate, Id";

    /// <summary>The text is a final-submit comment of the case's site assessment (any round).</summary>
    private async Task<bool> IsSiteFinalCommentAsync(string zedId, string level, string remark, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(SiteFinalCommentSql, new { ZedId = zedId, Certification = level, Remark = remark }, ct)).FirstOrDefault() > 0;

    /// <summary>Columns of main's certification row shown in the original-certification panel.</summary>
    private static readonly string[] OriginalMsmeFields =
    [
        "ZedId", "Certification", "PUnitName", "UdyogAadharNo", "PlantAddress", "ModeOfAssessment", "AssessmentDate", "CompletedOn",
        "CertificationStatus", "NcCount", "SaAssessorRemarks", "AgencyName", "CertificationBodyUserId", "SiteAssessorId", "SiteAssessorName",
        "CoAssessorId", "CoAssessorName",
    ];

    private static readonly string[] OriginalRequirementFields =
        ["Id", "SectionCode", "RequirementCode", "RequirementId", "RequirementName", "Conformance", "AssessorRemarks", "SaConformance", "SaAssessorRemarks", "SaUpdatedDate"];

    /// <summary>
    /// Main's sections as the surveillance page lists them: SurveMandatories (main's Sections master, sent with
    /// @FromSurveillance) decides which parameters other roles than MasterAdmin see; the assessors make the "ONSITE ASSESSMENT PLAN".
    /// </summary>
    private static readonly string[] OriginalSectionFields = [.. SectionFields, .. SectionAssessorFields, "SurveMandatories"];

    public sealed record ListResponse(IReadOnlyList<Dictionary<string, object?>> Rows);

    // ======================================================================== SA Verification list

    /// <summary>The site assessor's units in NC (14) or quality check (15) (SP_ASSESSMENT_ALLOT_LIST, type SA).</summary>
    [HttpGet("site-verification")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<ActionResult<ListResponse>> SiteVerification(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_ALLOT_LIST",
            new { UserId, RoleId = RoleText, AllotmentType = "SA" }, ct);
        var rows = Pick(sets[0], SiteVerificationFields);
        var agencies = rows.Where(r => r["AssessorName"] is null).Select(r => r.Text("CertificationBodyUserId").Trim())
            .Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (agencies.Count > 0)
        {
            var names = (await db.QuerySqlAsync<UserNameRow>(AgencyNamesSql, new { UserIds = agencies }, ct))
                .Where(u => u.UserId is not null).GroupBy(u => u.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().UserName, StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
                if (r["AssessorName"] is null && names.TryGetValue(r.Text("CertificationBodyUserId").Trim(), out var name)) r["AssessorName"] = name;
        }
        await SentBackNote.AddToRowsAsync(db, log, rows, ct);
        return new ListResponse(rows);
    }

    // ======================================================================== review page

    [HttpGet("{zedId}/{certification}")]
    [StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC)]
    public async Task<ActionResult<SaDetailsResponse>> Get(string zedId, string certification, CancellationToken ct)
    {
        var level = await SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");

        var user = CurrentUser;
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(user)) return NotFound();

        var args = new { UserId, RoleId = RoleText, ZedId = zedId, Certification = level };
        var daTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS", args, ct);
        var saTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS", args, ct);
        await Task.WhenAll(daTask, saTask);
        var (da, sa) = (daTask.Result, saTask.Result);
        // The procedures answer with an empty record (ZED ID '000') when the user may not see it.
        if (da[0].FirstOrDefault() is not { } main || !string.Equals(main.Text("ZedId").Trim(), zedId, StringComparison.OrdinalIgnoreCase)) return NotFound();

        var moved = main.Text("PhotosPath").Length > 0;
        var qc = DashboardScreens.HidesNames(user, HttpContext.RequestServices.GetRequiredService<PortalHost>().System);
        var msme = Pick(main, MsmeFields);
        // 2026-12-15 (the user: "I have not raised any NC for site tour and not provided any comment"): SP_ASSESSMENT_RA_FINAL_SUBMIT
        // copies the final-submit comment into MsmeCertifications.SaAssessorRemarks, the column of the site exterior photos' remark.
        // That comment is not shown as the photos' remark (it stays where the procedure keeps it, AssessorComments).
        if (msme.GetValueOrDefault("SaAssessorRemarks") is { } saRemark && saRemark.ToString()?.Trim() is { Length: > 0 } remark
            && await IsSiteFinalCommentAsync(zedId, level, remark, ct))
            msme["SaAssessorRemarks"] = null;
        // 2026-11-17 (staff redesign): the page's result and stage tracker show "Certified" only for a certified record.
        msme["IsCertified"] = record.IsCertified;
        // 2026-12-05 (agency audit): the day of certification (the procedure's DaVerificationDate is CertificationStatusDate, set when
        // the agency's quality check certified the unit), shown on the tracker's "Agency quality check" step.
        msme["CertificationStatusDate"] = record.IsCertified ? Value(main, "DaVerificationDate") : null;
        // 2026-11-30: the stage tracker follows the case's own flow (no "Desktop verified" for an Onsite or Remote only case).
        msme["AssessmentFlow"] = CertLevels.CaseFlows.Stored(record.AssessmentFlow) ?? await CertLevels.LevelFlows.FlowAsync(db, level, log, ct);
        // 2026-12-19 (approved checkpoint rows design): the parts each checkpoint shows (desktop, site), by the case's flow (a
        // surveillance round by its own steps).
        msme["ParametersFlow"] = await CertLevels.CaseFlows.ParametersFlowAsync(db, host.System, zedId, level, record.AssessmentFlow, log, ct);
        // 2026-12-11 (NC tab design): the day the unit's NC reply is due (the NC final closure date), on the open round's line.
        msme["NcFinalClosureDt"] = await NcClosureAsync(record.Id, ct);
        // 2026-12-16 (approved Onsite assessment card): the day and time the site assessment was submitted.
        if (host.System != PortalSystem.Surveillance)
            msme["SaSubmittedOn"] = (await db.QuerySqlAsync<string?>(SiteSubmittedSql, new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault();
        if (!qc)
        {
            foreach (var f in StaffNameFields) msme[f] = Value(main, f);
            msme["AgencyName"] ??= Value(main, "UserName");
        }

        // DA photos (MsmePhotos): selfie and site exterior uploaded by the MSME app.
        var daPhotos = da[8].Select(p =>
        {
            var type = p.Text("PhotoType");
            var url = type is "Selfie" or "SiteExteriorPhotos" && p.Text("PhotoId") is { Length: > 0 } id
                ? SiteReviewFiles.AppUpload(zedId, level, moved, type, id + ".jpg") : null;
            // 2026-12-17 (certification e2e): with where the MSME app took it (MsmePhotos.Latitude / Longitude), as the other photos.
            return (Type: type, Photo: new Photo(Long(p, "Id"), Str(p, "Name"), url, Str(p, "CreatedDate"), Str(p, "IsVerified"), Str(p, "AssessorRemarks"))
            {
                Latitude = Coordinate(p, "Latitude"), Longitude = Coordinate(p, "Longitude"),
            });
        }).ToList();

        var productPhotos = sa[11];
        // Set 11 has both kinds of product file (SaPhotos.PhotoType ProductPhotos / ProductDescriptionPhotos); each goes in its own column.
        static bool IsDescription(IDictionary<string, object?> ph) => string.Equals(ph.Text("PhotoType").Trim(), "ProductDescriptionPhotos", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<Photo> PhotosOf(IDictionary<string, object?> product) =>
            Photos(productPhotos.Where(ph => SameText(ph, "ProductId", product, "Id") && !IsDescription(ph)), zedId, level);
        IReadOnlyList<Photo> DescriptionsOf(IDictionary<string, object?> product) =>
            Photos(productPhotos.Where(ph => SameText(ph, "ProductId", product, "Id") && IsDescription(ph)), zedId, level);
        var products = da[1].Select(p =>
            {
                var description = p.Text("ProductDescriptionPhoto");
                var kind = Kind(description);
                return new Product(Long(p, "Id"), "da", Str(p, "ProductName"), Str(p, "Exported"),
                    SiteReviewFiles.AppUpload(zedId, level, moved, "BasicInfo", p.Text("ProductPhoto")),
                    kind is null ? null : SiteReviewFiles.AppUpload(zedId, level, moved, "BasicInfo", description), kind,
                    Str(p, "IsVerified"), Str(p, "AssessorRemarks"), Str(p, "IsSaVerified"), Str(p, "SaAssessorRemarks"), PhotosOf(p))
                { DescriptionPhotos = DescriptionsOf(p) };
            })
            // Products added during the site assessment (SaProducts): no DA files; their remarks could not be edited.
            .Concat(sa[9].Select(p => new Product(Long(p, "Id"), "sa", Str(p, "ProductName"), Str(p, "Exported"), null, null, null,
                Str(p, "IsVerified"), Str(p, "AssessorRemarks"), Str(p, "IsSaVerified"), Str(p, "SaAssessorRemarks"), PhotosOf(p))
                { DescriptionPhotos = DescriptionsOf(p) }))
            .ToList();

        var evidencePhotos = sa[7];
        var videos = await RequirementVideos.LoadAsync(db, "dbo", level, log, ct);
        // 2026-12-03 (migration 0126): the number each parameter is shown as (Masters → Parameters → Shown as).
        var numbers = await ParameterNumbers.LoadAsync(db, "dbo", level, log, ct);
        var requirements = numbers.Numbered(da[4].Select(r =>
        {
            var d = Pick(r, RequirementFields);
            d["VideoUrl"] = videos.For(r.Text("SectionCode"), r.Text("RequirementCode"));
            d["Photos"] = Photos(evidencePhotos.Where(p => SameText(p, "RequirementId", r, "RequirementId")), zedId, level);
            return d;
        }));

        var sections = numbers.Numbered(da[3].Select(s =>
        {
            var d = Pick(s, SectionFields);
            if (!qc) foreach (var f in SectionAssessorFields) d[f] = f == SectionAllotment.AssessorIdField ? SectionAllotment.AssessorId(Value(s, f)) : Value(s, f);
            return d;
        }));
        // 2026-12-09 (migration 0156): an exempted parameter's proof (verification URL, screenshots) from the desktop assessment.
        ExemptionProofs.AttachTo(sections, await ExemptionProofs.LoadAsync(db, zedId, level, log, ct), zedId, level, host.System);

        var evidences = numbers.Numbered(da[7].Select(e =>
        {
            var d = Pick(e, EvidenceFields);
            d["FileUrl"] = e.Text("EvidenceId") is { Length: > 0 } eid ? SiteReviewFiles.AppUpload(zedId, level, moved, "Evidences", eid + ".pdf") : null;
            return d;
        }));
        await YesEvidenceRule.MarkOptionalMissingAsync(db, zedId, level, da[7], evidences, log, ct);

        var surveillance = host.System == PortalSystem.Surveillance;

        // Selfies of the assessors: onsite rows carry PhotoPath ({store}/{ZedId}/{Cert}/{AssessorId}.jpg), remote ones MsmeSelfies.PhotoPath.
        // The surveillance page called a selfie taken by the unit itself (AssessorId = ZED ID) "Msme Representative Selfie".
        var saSelfies = sa[12].Select(s => new Photo(Long(s, "Id"),
            surveillance && s.Text("AssessorId").Trim() is { Length: > 0 } by && string.Equals(by, s.Text("ZedId").Trim(), StringComparison.OrdinalIgnoreCase)
                ? "Msme Representative Selfie" : "Assessor Selfie",
            SiteReviewFiles.Url(zedId, level, s.Text("PhotoPath")) ?? SiteReviewFiles.Url(zedId, level, s.Text("src")), Str(s, "CreatedDate"), null, null)).ToList();

        var ncCount = Math.Clamp(record.Nc, 0, 5);
        var rounds = ncCount > 0 ? await Task.WhenAll(Enumerable.Range(1, ncCount).Select(n => Round(zedId, level, n, moved, ct))) : [];

        // 2026-11-16: the assessors' punch-in / punch-out from the attendance table itself (main and surveillance).
        var allotted = surveillance
            ? new[] { (Id: record.SiteAssessorId, Type: "Lead Assessor"), (Id: record.CoAssessorId, Type: "Co-Assessor") }
                .Where(a => !string.IsNullOrWhiteSpace(a.Id))
                .Select(a => new Dictionary<string, object?> { ["ConsultantId"] = a.Id!.Trim(), ["AssessorType"] = a.Type }).ToList()
            : Pick(da[24], ["ConsultantId", "AssessorType"]);
        // 2026-12-04: the Admin and the Master Admin also see the selfies' face check and the registered photos.
        var faces = Staff.Users.FacePhotos.Reviews(user.RoleId);
        var punches = await SiteAttendance.ReadAsync(db, zedId, level, log, ct);
        var (attendance, attendanceAssessors) = SiteAttendance.Build(punches, allotted, zedId, level,
            surveillance ? "surveillancemobileapi" : "mobileapi", faces);
        if (faces) await Staff.Users.FacePhotos.AttachAsync(db, attendanceAssessors, log, ct);

        var permissions = new Permissions(
            // 2026-12-22: Reject shown disabled while the ZED team's observation holds it.
            await ReviewRules.For(user, record, ReviewStage.Site).WithRejectHoldAsync(db, zedId, level, log, ct),
            // 2026-12-14 (the user): until the onsite opening meeting (DesktopAssessmentController's rule, same endpoint).
            user.RoleId == (int)UserRole.MasterAdmin && record.Status is >= 1 and <= 9 and not 7 &&
            (await db.QuerySqlAsync<int>(Assessment.DesktopAssessmentController.OpeningMeetingSql,
                new { ZedId = Assessment.AssessmentInput.Ansi(zedId), Level = Assessment.AssessmentInput.Ansi(level) }, ct)).FirstOrDefault() == 0,
            user.RoleId == (int)UserRole.DesktopAssessor && record.Status is 13 or 14 &&
            (Is(record.SiteAssessorId, user.UserId) || Is(record.CoAssessorId, user.UserId)));

        // 2026-12-30 (rule 59): with what a Yes needs and the pictures there are, for a case paid since.
        var checkpoints = await SiteEvidenceChecks.MarkCapturedAsync(db, zedId, level,
            await YesEvidenceRule.MarkSiteAsync(db, zedId, level, await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct), log, ct), log, ct);
        var siteTour = Photos(sa[6], zedId, level);
        // The site tour of an onsite assessment (the SA app files its photos under the Admin's sections); a remote one's since
        // 2026-12-30 (rule 59), where the unit takes it by section in the ZED MSME app.
        var siteTourGroups = (!surveillance && string.Equals(main.Text("ModeOfAssessment").Trim(), Remote.RemoteAssessmentController.OnsiteMode, StringComparison.OrdinalIgnoreCase))
            || (siteTour.Count > 0 && await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct))
            ? Zed.Core.Assessment.SiteTourSections.Groups(
                await Zed.Core.Assessment.SiteTourSections.UnitAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), db, zedId, level, ct),
                siteTour.Where(p => p.Id is not null).Select(p => (p.Id!.Value, p.Name)))
            : null;

        List<Photo> siteExterior = [.. Photos(sa[0], zedId, level), .. await AppSitePhotosAsync(db, zedId, level, moved, surveillance, ct)];
        siteExterior = await WithOutsideMarksAsync(db, siteExterior, zedId, level, ct);
        // 2026-12-30 (the user): the hours on site of an onsite visit, marked when below the level's least hours.
        var visit = string.Equals(main.Text("ModeOfAssessment").Trim(), "Remote Assessment", StringComparison.OrdinalIgnoreCase) ? null
            : SiteVisit.Of(MeetingTimes(sa[5], sa[1]), MeetingTimes(sa[8], sa[3]),
                sa[0].Concat(sa[6]).Concat(evidencePhotos).Select(SiteVisit.When).Concat(punches.Select(p => SiteVisit.When(p.Stamp, p.CreatedDate))).OfType<DateTime>(),
                await CertLevels.LevelSiteHours.OfAsync(db, host.System, level, log, ct));

        return new SaDetailsResponse(
            // A Dashboard Admin set to hide names reads as the old QC login (the page hides the names and the original).
            zedId, level, qc ? nameof(UserRole.QC) : user.RoleName, msme,
            // Surveillance onsite (meeting link) rows: SurLatitude/SurLongitude of the first site tour photo.
            Locations(da, ["Latitude", "Longitude", "SaLatitude", "SaLongitude", "SurLatitude", "SurLongitude"], sa[1], sa[5], siteExterior),
            daPhotos.Where(p => p.Type == "Selfie").Select(p => p.Photo).ToList(),
            daPhotos.Where(p => p.Type == "SiteExteriorPhotos").Select(p => p.Photo).ToList(),
            saSelfies,
            siteExterior,
            products,
            Pick(da[2], RawMaterialFields),
            sections,
            requirements,
            numbers.Numbered(Pick(da[5], OptionFields)),
            numbers.Numbered(Pick(da[6], SubOptionFields)),
            evidences,
            evidencePhotos.Select(p => new EvidencePhoto(Str(p, "SectionCode"), Str(p, "RequirementCode"), Str(p, "RequirementId"), Str(p, "name"),
                SiteReviewFiles.Url(zedId, level, p.Text("Photo")) ?? SiteReviewFiles.Url(zedId, level, p.Text("src")), Str(p, "CreatedDate"))).ToList(),
            siteTour,
            MeetingOf(sa[1], sa[2], sa[5], zedId, level),
            MeetingOf(sa[3], sa[4], sa[8], zedId, level),
            attendance,
            attendanceAssessors,
            rounds,
            permissions,
            surveillance ? SurveillanceOf(main, sa, qc, numbers) : null)
        {
            SiteTourSections = siteTourGroups,
            Visit = visit,
            Checkpoints = checkpoints,
            EsgCheckList = EsgOf(da, level, surveillance),
            SentBack = await SentBackNote.ReadAsync(db, log, zedId, level, ct),
            PartialRejection = surveillance ? null : await PartialRejection.ForAsync(db, record, log, ct),
            NcRoundLimit = ncCount > 0 ? (await CertLevels.LevelNcRules.ForAsync(db, level, log, ct)).Rounds : CertLevels.LevelNcRules.DefaultRounds,
            NcCheckpointReplies = ncCount > 0
                ? await NcCheckpointReplyView.LoadAsync(db, zedId, level, f => SiteReviewFiles.AppUpload(zedId, level, moved, "Evidences", f), log, ct)
                : [],
            NcViewed = ncCount > 0 ? await NcReplyViews.ViewedAsync(db, zedId, level, UserId, log, ct) : NcReplyViews.Viewed.None,
        };
    }

    /// <summary>The ESG / Social-OHS answers of the desktop assessment (as on the desktop assessment page).</summary>
    private static readonly string[] EsgFields = ["Code", "Question", "Answer", "IfYesQuestion", "IfYesAnswer", "IfNoQuestion", "IfNoAnswer", "CheckListType"];

    /// <summary>
    /// 2026-12-11 (the user: "ESG section is also missing. The data captured during DA should be visible here"): the ESG check list
    /// of SP_ASSESSMENT_DA_DETAILS, found as the desktop assessment page finds it (after the screenshots set: 21 for a level with a
    /// visit, 10 for Bronze's sets; one more on Surveillance).
    /// </summary>
    internal static List<Dictionary<string, object?>> EsgOf(Zed.Core.Data.ResultSets da, string level, bool surveillance)
    {
        var visitSets = level != "Bronze" || da.Count > 21;
        var index = (visitSets ? 21 : 10) + (surveillance ? 2 : 1);
        return Pick(da[index], EsgFields);
    }

    private static List<Dictionary<string, object?>> WithVideos(List<Dictionary<string, object?>> rows, RequirementVideos.Map videos)
    {
        videos.AttachTo(rows);
        return rows;
    }

    private async Task<NcRound> Round(string zedId, string level, int n, bool moved, CancellationToken ct)
    {
        var nc = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS_NC",
            new { UserId, RoleId = RoleText, ZedId = zedId, Certification = level, NcCount = n }, ct);
        var comments = nc[7].FirstOrDefault();
        var numbers = await ParameterNumbers.LoadAsync(db, "dbo", level, log, ct);
        return new NcRound(
            n,
            NcProducts(nc[0], zedId, level, moved),
            NcProducts(nc[8], zedId, level, moved),
            numbers.Numbered(Pick(nc[1], SectionFields)),
            numbers.Numbered(WithVideos(Pick(nc[2], NcRequirementFields), await RequirementVideos.LoadAsync(db, "dbo", level, log, ct))),
            numbers.Numbered(Pick(nc[3], OptionFields)),
            numbers.Numbered(Pick(nc[4], SubOptionFields)),
            nc[5].Select(e =>
            {
                var d = Pick(e, EvidenceFields);
                d["FileUrl"] = e.Text("SyncedDate").Length > 0 && e.Text("EvidenceId") is { Length: > 0 } eid
                    ? SiteReviewFiles.AppUpload(zedId, level, moved, "Evidences", eid + ".pdf") : null;
                return d;
            }).ToList(),
            // The old page showed the NC round's site exterior photos from the MSME app's folder.
            nc[6].Where(p => p.Text("PhotoType") == "SiteExteriorPhotos").Select(p => new Photo(Long(p, "Id"), Str(p, "Name"),
                p.Text("PhotoId") is { Length: > 0 } id ? SiteReviewFiles.AppUpload(zedId, level, false, "SiteExteriorPhotos", id + ".jpg") : null,
                Str(p, "CreatedDate"), Str(p, "IsVerified"), Str(p, "AssessorRemarks"))
            {
                Latitude = Coordinate(p, "Latitude"), Longitude = Coordinate(p, "Longitude"),   // 2026-12-17: where the app took it
            }).ToList(),
            comments is null ? null : Long(comments, "Id"),
            comments?.Text("SaAssessorRemarks") is { Length: > 0 } c ? c : null);
    }

    // ======================================================================== surveillance: original certification

    /// <summary>
    /// Surveillance only: the assessment of the original certification on main (old Assessment/GetDaDetailsFromZedLive
    /// and GetSaDetailsFromZedLive: SP_ASSESSMENT_DA_DETAILS_FROM_ZEDCS_LIVE / SP_ASSESSMENT_SA_DETAILS_FROM_ZEDCS_LIVE,
    /// which run main's SP_ASSESSMENT_DA_DETAILS (@FromSurveillance = 'Surveillance', ZED ID cut to the MSME's own) and
    /// SP_ASSESSMENT_SA_DETAILS). The old actions had no role check (#112); here the page's roles and the
    /// surveillance allotment (<see cref="CertificationRecord.CanView"/>) are checked first. Main's procedures are read
    /// through the read-only main connection when it is configured (<see cref="SystemDatabases"/>), otherwise through
    /// the two cross-database wrappers in ZED_SURVEILLANCE.
    /// </summary>
    [HttpGet("{zedId}/{certification}/original")]
    [StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback)]
    public async Task<ActionResult<OriginalResponse>> Original(string zedId, string certification, CancellationToken ct)
    {
        if (host.System != PortalSystem.Surveillance) return NotFound();
        // The original certification shows its agency and assessors: not for a login that hides names (as the QC login).
        if (DashboardScreens.HidesNames(CurrentUser, host.System)) return NotFound();
        var level = SiteLevel(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();

        var mainId = AssessmentInput.BaseZedId(zedId);
        var role = RoleText;
        ResultSets da, sa;
        var mainDb = SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Main);
        if (mainDb is not null)
        {
            var daTask = mainDb.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS",
                new { UserId, RoleId = role, ZedId = mainId, Certification = level, FromSurveillance = "Surveillance" }, ct);
            var saTask = mainDb.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS",
                new { UserId, RoleId = role, ZedId = mainId, Certification = level }, ct);
            await Task.WhenAll(daTask, saTask);
            (da, sa) = (daTask.Result, saTask.Result);
        }
        else
        {
            var daTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS_FROM_ZEDCS_LIVE",
                new { UserId, RoleId = role, ZedId = mainId, Certification = level }, ct);
            var saTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS_FROM_ZEDCS_LIVE",
                new { UserId, RoleId = role, ZedId = mainId, Certification = level }, ct);
            await Task.WhenAll(daTask, saTask);
            (da, sa) = (daTask.Result, saTask.Result);
        }
        if (da[0].FirstOrDefault() is not { } main || !string.Equals(main.Text("ZedId").Trim(), mainId, StringComparison.OrdinalIgnoreCase)) return NotFound();

        var moved = main.Text("PhotosPath").Length > 0;
        var msme = Pick(main, OriginalMsmeFields);
        msme["AgencyName"] ??= Value(main, "UserName");
        var evidencePhotos = sa[7];
        var videos = await RequirementVideos.LoadAsync(db, "dbo", level, log, ct);
        // 2026-12-03 (migration 0126): the original certification was answered on main's questionnaire, so its parameters
        // carry main's "Shown as" numbers (through the main connection, else across databases), not the surveillance ones.
        var numbers = await ParameterNumbers.LoadAsync(mainDb ?? db, mainDb is null ? OriginalNumbersMaster : "dbo", level, log, ct);
        // 2026-12-30: also the two outside pictures of the ZED SA app, as main's own page shows them.
        var siteExterior = Photos(sa[0], zedId, level);
        if (mainDb is not null)
            siteExterior = await WithOutsideMarksAsync(mainDb, [.. siteExterior, .. await AppSitePhotosAsync(mainDb, mainId, level, moved, false, ct)], mainId, level, ct);
        return new OriginalResponse(
            mainId, level, msme,
            da[1].Select(p => Pick(p, ["Id", "ProductName", "Exported", "IsVerified", "AssessorRemarks", "IsSaVerified", "SaAssessorRemarks"]))
                .Concat(sa[9].Select(p => Pick(p, ["Id", "ProductName", "Exported", "IsSaVerified", "SaAssessorRemarks"]))).ToList(),
            Pick(da[2], RawMaterialFields),
            numbers.Numbered(Pick(da[3], OriginalSectionFields)),
            numbers.Numbered(da[4].Select(r =>
            {
                var d = Pick(r, OriginalRequirementFields);
                d["VideoUrl"] = videos.For(r.Text("SectionCode"), r.Text("RequirementCode"));
                d["Photos"] = Photos(evidencePhotos.Where(p => SameText(p, "RequirementId", r, "RequirementId")), zedId, level);
                return d;
            })),
            numbers.Numbered(Pick(da[5], OptionFields)),
            numbers.Numbered(Pick(da[6], SubOptionFields)),
            da[7].Select(e =>
            {
                var d = Pick(e, EvidenceFields);
                // Main's MSME app uploads, in the MSME's own folder (the storage root is shared with main).
                d["FileUrl"] = e.Text("EvidenceId") is { Length: > 0 } eid && !eid.Contains('/') && !eid.Contains('\\')
                    ? SiteReviewFiles.Url(zedId, level, $"mobileapi/{(moved ? "CertifiedPhotos" : "Photos")}/{mainId}/{level}/Evidences/{eid.Trim()}.pdf")
                    : null;
                return d;
            }).ToList(),
            sa[12].Select(s => new Photo(Long(s, "Id"), "Assessor Selfie",
                SiteReviewFiles.Url(zedId, level, s.Text("PhotoPath")) ?? SiteReviewFiles.Url(zedId, level, s.Text("src")), Str(s, "CreatedDate"), null, null)).ToList(),
            siteExterior,
            Photos(sa[6], zedId, level),
            MeetingOf(sa[1], sa[2], sa[5], zedId, level),
            MeetingOf(sa[3], sa[4], sa[8], zedId, level),
            Locations(da, ["Latitude", "Longitude", "SaLatitude", "SaLongitude"], sa[1], sa[5], siteExterior));
    }

    /// <summary>Main's questionnaire read from the surveillance database (no main connection configured).</summary>
    internal const string OriginalNumbersMaster = "ZEDCS_V2_LIVE.dbo";

    /// <summary>Meeting link of the surveillance allotment (MsmeCertifications.MeetingLink) and the recording links (MeetingRecordingLinks, set 15).</summary>
    private static SurveillanceInfo SurveillanceOf(IDictionary<string, object?> main, ResultSets sa, bool qc, ParameterNumbers.Map numbers)
    {
        var links = sa[15].Select(l => (Url: WebLink(l.Text("RecordingLink")), Created: Str(l, "CreatedDate")))
            .Concat(sa[3].Select(m => (Url: WebLink(m.Text("MeetingRecordingLink")), Created: (string?)null)))
            .Where(l => l.Url is not null)
            .DistinctBy(l => l.Url)
            .Select(l => new RecordingLink(l.Url!, l.Created))
            .ToList();
        var plan = numbers.Numbered(sa[14].Select(s =>
        {
            var d = Pick(s, ["Id", "SectionCode", "SectionName"]);
            if (!qc) foreach (var f in SectionAssessorFields) d[f] = f == SectionAllotment.AssessorIdField ? SectionAllotment.AssessorId(Value(s, f)) : Value(s, f);
            return d;
        }));
        return new SurveillanceInfo(WebLink(main.Text("MeetingLink")), links, true, plan);
    }

    /// <summary>An http(s) address entered by the agency or the assessor, or null (no javascript: or other schemes reach the page).</summary>
    private static string? WebLink(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri : null;

    // ======================================================================== files

    /// <summary>GET api/staff/site-review/{zedId}/{certification}/files/mobileapi/SaPhotos/{zedId}/Silver/SiteTour/1.jpg</summary>
    [HttpGet("{zedId}/{certification}/files/{**path}")]
    [StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC)]
    public async Task<IActionResult> File(string zedId, string certification, string? path, CancellationToken ct)
    {
        // Malformed, foreign and missing files all answer 404 so file existence is not revealed.
        var level = await SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        var requested = SiteReviewFiles.Normalise(path);
        if (!AssessmentInput.IsId(zedId) || level is null || requested is null || !SiteReviewFiles.BelongsTo(requested, zedId))
            return NotFound();

        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();

        var fullPath = MsmeFilePaths.AppFileRoots(HttpContext.RequestServices, env, portal.Value)
            .SelectMany(root => SiteReviewFiles.StorageCandidates(requested, zedId, host.System == PortalSystem.Surveillance).SelectMany(MsmeFilePaths.AppLayoutCandidates).Select(c => MsmeFilePaths.Resolve(root, c)))
            .FirstOrDefault(p => p is not null && System.IO.File.Exists(p));
        if (fullPath is null)
        {
            log.LogInformation("Site review file {Path} for {ZedId} is missing from storage", requested, zedId);
            return NotFound();
        }

        var fileName = Path.GetFileName(fullPath);
        var contentType = ContentTypes.TryGetContentType(fileName, out var t) ? t : "application/octet-stream";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }

    // ======================================================================== helpers

    private string RoleText => RoleId.ToString(CultureInfo.InvariantCulture);

    private static string? SiteLevel(string? value) =>
        SiteLevels.FirstOrDefault(l => string.Equals(l, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool Is(string? column, string userId) =>
        !string.IsNullOrEmpty(column) && string.Equals(column.Trim(), userId, StringComparison.OrdinalIgnoreCase);

    private static string? Kind(string file) =>
        file.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf"
        : file.Contains(".jpg", StringComparison.OrdinalIgnoreCase) || file.Contains(".jpeg", StringComparison.OrdinalIgnoreCase) ||
          file.Contains(".png", StringComparison.OrdinalIgnoreCase) ? "image" : null;

    private static Meeting? MeetingOf(IReadOnlyList<IDictionary<string, object?>> meetings, IEnumerable<IDictionary<string, object?>> participants,
        IEnumerable<IDictionary<string, object?>> photos, string zedId, string level) =>
        meetings.FirstOrDefault() is not { } m ? null
            : new Meeting(Long(m, "Id"), Str(m, "Comments"), Photos(photos, zedId, level), Pick(participants, ["Name", "Designation"]))
            {
                HeldOn = Str(m, "CreatedDate"), Latitude = Coordinate(m, "Latitude"), Longitude = Coordinate(m, "Longitude"),
            };

    /// <summary>When a meeting's pictures were taken; without a picture, when the meeting was saved.</summary>
    private static List<DateTime> MeetingTimes(IEnumerable<IDictionary<string, object?>> photos, IReadOnlyList<IDictionary<string, object?>> meeting)
    {
        var times = photos.Select(SiteVisit.When).OfType<DateTime>().ToList();
        return times.Count > 0 ? times : meeting.Take(1).Select(m => SiteVisit.Time(m, "CreatedDate")).OfType<DateTime>().ToList();
    }

    /// <summary>A latitude / longitude text, or null when blank or not a number (the apps sent "0" or "" without a fix).</summary>
    private static string? Coordinate(IDictionary<string, object?> row, string column) => Coordinate(row.Text(column));

    internal static string? Coordinate(string? text) =>
        text?.Trim() is { Length: > 0 } v && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n != 0 ? v : null;

    /// <summary>
    /// The page's locations: the unit's (the MSME app's site exterior photo) and the site assessment's. The procedure took the
    /// site location from an SA photo named "Site Exterior Photo"; the new ZED SA app names its two "Site Exterior Photo 1 / 2"
    /// and files them with the opening meeting, so 2026-12-03 the site location falls back to the opening meeting's own geo-tag
    /// (Meetings.Latitude/Longitude), then to the first geo-tagged opening meeting photo.
    /// </summary>
    /// <remarks>
    /// 2026-12-30 (the user: the site exterior picture "will be the default location for checking all the pictures"): the unit's is
    /// its Site Exterior photo on surveillance too (<see cref="UnitLocation"/>), and the site assessment's is the assessor's own
    /// site exterior picture before the opening meeting's place.
    /// </remarks>
    internal static Dictionary<string, object?>? Locations(ResultSets da, string[] fields,
        IReadOnlyList<IDictionary<string, object?>> openMeeting, IEnumerable<IDictionary<string, object?>> openMeetingPhotos, IEnumerable<Photo> siteExterior)
    {
        var location = da[9].FirstOrDefault() is { } ll ? Pick(ll, fields) : null;
        if (UnitLocation.Of(da) is { } unit)
        {
            location ??= [];
            foreach (var (k, v) in unit) location[k] = v;
        }
        if (location is not null && Coordinate(location, "SaLatitude") is not null && Coordinate(location, "SaLongitude") is not null) return location;
        if (siteExterior.FirstOrDefault(p => p.Latitude is not null && p.Longitude is not null && p.Name?.Contains("Interior", StringComparison.OrdinalIgnoreCase) != true) is { } exterior)
        {
            location ??= [];
            location["SaLatitude"] = exterior.Latitude;
            location["SaLongitude"] = exterior.Longitude;
            return location;
        }
        var tagged = openMeeting.Take(1).Concat(openMeetingPhotos)
            .FirstOrDefault(r => Coordinate(r, "Latitude") is not null && Coordinate(r, "Longitude") is not null);
        if (tagged is null) return location;
        location ??= new Dictionary<string, object?>();
        location["SaLatitude"] = Coordinate(tagged, "Latitude");
        location["SaLongitude"] = Coordinate(tagged, "Longitude");
        return location;
    }

    /// <summary>
    /// 2026-12-03: the new ZED SA app's two site exterior photos ("Site Exterior Photo 1 / 2"), which it sends with the opening
    /// meeting (SaPhotos, PhotoType 'Open Meeting', file {Name}_{PhotoId}.jpg). SP_ASSESSMENT_SA_DETAILS lists only the old
    /// app's "Site Exterior Photo", so the site column of Basic information said "Not asked".
    /// </summary>
    internal const string AppSitePhotosSql =
        "SELECT Id, Name, PhotoFileName, CreatedDate, IsVerified, AssessorRemarks, Latitude, Longitude, [TimeStamp] FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0 AND Name LIKE 'Site Exterior Photo [0-9]%' ORDER BY Name, Id;";

    /// <summary>
    /// 2026-12-30: the same on ZED_SURVEILLANCE, whose SaPhotos has no PhotoFileName: its app saves {Name}.jpg (SAController.MeetingPhotoName).
    /// The agency's surveillance page showed none of these pictures before (the query above failed there).
    /// </summary>
    internal const string SurveillanceSitePhotosSql =
        "SELECT Id, Name, Name AS PhotoFileName, CreatedDate, IsVerified, AssessorRemarks, Latitude, Longitude, [TimeStamp] FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND ISNULL(NcCount, 0) = 0 AND Name LIKE 'Site Exterior Photo [0-9]%' ORDER BY Name, Id;";

    internal sealed class AppSitePhotoRow
    {
        public long Id { get; init; }
        public string? Name { get; init; }
        public string? PhotoFileName { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? IsVerified { get; init; }
        public string? AssessorRemarks { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        public string? TimeStamp { get; init; }
    }

    private async Task<IReadOnlyList<Photo>> AppSitePhotosAsync(ISqlExecutor from, string zedId, string level, bool moved, bool surveillance, CancellationToken ct)
    {
        try
        {
            var rows = await from.QuerySqlAsync<AppSitePhotoRow>(surveillance ? SurveillanceSitePhotosSql : AppSitePhotosSql, new { ZedId = zedId, Certification = level }, ct);
            var folder = surveillance ? "surveillancemobileapi/SaPhotos" : $"mobileapi/{(moved ? "SaCertifiedPhotos" : "SaPhotos")}";
            return rows.Where(r => !string.IsNullOrWhiteSpace(r.PhotoFileName)).Select(r => new Photo(r.Id, r.Name,
                SiteReviewFiles.Url(zedId, level, $"{folder}/{zedId}/{level}/{r.PhotoFileName!.Trim()}.jpg"),
                Display(r.CreatedDate)?.ToString(), r.IsVerified, r.AssessorRemarks)
            {
                Latitude = Coordinate(r.Latitude), Longitude = Coordinate(r.Longitude), TakenAt = string.IsNullOrWhiteSpace(r.TimeStamp) ? null : r.TimeStamp.Trim(),
            }).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Site photos of {ZedId} {Level} not readable", zedId, level);
            return [];
        }
    }

    /// <summary>2026-12-30: "Not confirmed as real" on the outside pictures the app let through (migration 0318); the pictures show without it when it cannot be read.</summary>
    private async Task<List<Photo>> WithOutsideMarksAsync(ISqlExecutor from, List<Photo> photos, string zedId, string level, CancellationToken ct)
    {
        if (photos.Count == 0) return photos;
        try
        {
            var marked = await OutsidePictures.MarkedAsync(from, zedId, level, ct);
            return marked.Count == 0 ? photos : photos.Select(p => p.Id is { } id && marked.Contains(id) ? p with { NotConfirmed = true } : p).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Marks of the outside pictures of {ZedId} {Level} not readable", zedId, level);
            return photos;
        }
    }

    /// <summary>
    /// The round's products with the unit's new photos: the visit's columns (an address), else (2026-12-23: a Bronze unit's reply,
    /// SP_APP_MSME_INSERT_PRODUCT_INFO, whose photos this page did not show) the file names in ProductPhoto / ProductDescriptionPhoto.
    /// </summary>
    internal static List<NcProduct> NcProducts(IEnumerable<IDictionary<string, object?>> rows, string zedId, string level, bool moved) =>
        rows.Select(p =>
        {
            var visit = p.Text("SaProductPhoto").Length > 0 || p.Text("SaProductDescriptionPhoto").Length > 0;
            var description = p.Text(visit ? "SaProductDescriptionPhoto" : "ProductDescriptionPhoto");
            var kind = Kind(description);
            string? Address(string file) => file.Length == 0 ? null
                : visit ? SiteReviewFiles.Url(zedId, level, file) : SiteReviewFiles.AppUpload(zedId, level, moved, "BasicInfo", file);
            return new NcProduct(Long(p, "Id"), Str(p, "ProductName"), Str(p, "Exported"), (int)(Long(p, "NcCount") ?? 0), Str(p, "ProductParentId"),
                Address(p.Text(visit ? "SaProductPhoto" : "ProductPhoto")),
                kind is null ? null : Address(description), kind,
                Str(p, "IsSaVerified"), Str(p, "SaAssessorRemarks"), Str(p, "MsmeRemarks"));
        }).ToList();

    /// <summary>Photo rows of SP_ASSESSMENT_SA_DETAILS (name, src, CreatedDate) with src turned into an authorised address.</summary>
    private static List<Photo> Photos(IEnumerable<IDictionary<string, object?>> rows, string zedId, string level) =>
        rows.Select(r => new Photo(Long(r, "Id"), Str(r, "name"),
            SiteReviewFiles.Url(zedId, level, r.Text("src")) ?? SiteReviewFiles.Url(zedId, level, r.Text("Photo")),
            Str(r, "CreatedDate"), Str(r, "IsVerified"), Str(r, "AssessorRemarks"))
        {
            Latitude = Coordinate(r, "Latitude"), Longitude = Coordinate(r, "Longitude"),
            TakenAt = r.Text("TimeStamp").Trim() is { Length: > 0 } taken ? taken : null,
            Pdf = string.Equals(r.Text("PhotoExtension").Trim().TrimStart('.'), "pdf", StringComparison.OrdinalIgnoreCase)
                || (r.Text("src") is { Length: > 0 } src ? src : r.Text("Photo")).Trim().EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
        }).ToList();

    private static bool SameText(IDictionary<string, object?> a, string columnA, IDictionary<string, object?> b, string columnB)
    {
        var x = a.Text(columnA).Trim();
        return x.Length > 0 && string.Equals(x, b.Text(columnB).Trim(), StringComparison.Ordinal);
    }

    private static long? Long(IDictionary<string, object?> row, string column) =>
        long.TryParse(row.Text(column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static string? Str(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) ? Display(v)?.ToString() : null;

    private static object? Value(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) ? Display(v) : null;

    private static Dictionary<string, object?> Pick(IDictionary<string, object?> row, string[] fields) =>
        fields.ToDictionary(f => f, f => Value(row, f));

    private static List<Dictionary<string, object?>> Pick(IEnumerable<IDictionary<string, object?>> rows, string[] fields) =>
        rows.Select(r => Pick(r, fields)).ToList();

    private static object? Display(object? value) => value switch
    {
        null or DBNull => null,
        DateTime d => d.ToString("MMMM dd, yyyy hh:mm tt", CultureInfo.InvariantCulture),
        // 2026-11-22: a legacy "HH:mm tt" time text ("17:29 PM") on the 12-hour clock.
        string s => global::Zed.Core.Data.LegacyClock.Fix(s),
        TimeSpan t => t.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
        _ => value,
    };
}
