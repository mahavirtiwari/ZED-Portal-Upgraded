using System.Data;
using System.Globalization;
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

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// The desktop-assessment review page (Views/Assessment/DaDetails.cshtml). Port of AssessmentController
/// GetDaDetails (SP_ASSESSMENT_DA_DETAILS), GetDaDetailsByNc (SP_ASSESSMENT_DA_DETAILS_NC),
/// UpdateConfirmance (SP_ASSESSMENT_DA_UPDATE_REQUIREMENT), ValidateEvidence (SP_ASSESSMENT_DA_UPDATE_EVIDENCES),
/// ValidateProduct (SP_ASSESSMENT_DA_UPDATE_PRODUCT), ValidateSiteExterior (SP_ASSESSMENT_DA_UPDATE_SITE_EXTERIOR),
/// ExemptedFromAssessment (SP_ASSESSMENT_DA_UPDATE_PARAMETER), SaveTimestamp (SP_ASSESSMENT_DA_UPDATE_TIMESTAMP),
/// ConfirmFinalSubmit (SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT) and FinalSubmit (SP_ASSESSMENT_DA_FINAL_SUBMIT).
/// <para>
/// The legacy actions had no authorisation; the update procedures change rows by the Id the browser
/// sends and never check who calls them, so anyone could change conformance or final-submit any
/// assessment. Here:
/// </para>
/// <list type="bullet">
/// <item>reading is limited to the roles of the old page, and the procedures get UserId/RoleId from the
/// sign-in cookie (they hide records not allotted to an agency or assessor);</item>
/// <item>every change is made only by the desktop assessor the record is allotted to (and who accepted
/// it), only while the desktop verification is open (see <see cref="CertificationRecord.IsOpenForDesktopAssessment"/>),
/// and every requirement/evidence/product/section id must belong to that ZED ID, certification and current NC round;</item>
/// <item>"NC raised" is decided by the procedure on the server, not taken from the browser;</item>
/// <item>files are served through <see cref="File"/> after the same visibility check.</item>
/// </list>
/// The agency and master-admin review actions of the page (edit remarks, final submit, reject, send back:
/// the old MonitoringController) are in <see cref="Monitoring.MonitoringReviewController"/>; <see cref="Permissions.Review"/>
/// tells the page which of them apply (<see cref="Monitoring.ReviewRules"/>).
/// <para>
/// Surveillance (Bronze surveillance): the same procedures and state checks; the archived records of a 2nd
/// surveillance are <c>{ZedId}_S_{Id}</c>; SP_ASSESSMENT_DA_DETAILS has no <c>@FromSurveillance</c> there and returns
/// the location of the original ZED assessment (from main) between the screenshots and the ESG check list, then the
/// "financial support availed" and "additional support" answers, shown as <see cref="SurveillanceDetails"/>; app
/// uploads are under <c>surveillancemobileapi</c> (<see cref="DaFiles"/>). Not served on Consultancy (no desktop
/// assessment there).
/// </para>
/// <para>
/// 2026-12-04 (one case open in several windows; <see cref="EditConflicts"/>): the assessor's changes and the final submit need the
/// window's edit lease (<see cref="Lease"/>), the answer saves send the versions the page shows (<c>versions</c> of the details)
/// and the final submit the digest of its confirm step's summary; a refusal is 409 with its <c>code</c>.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[Route("api/staff/assessment/da/{zedId}/{certification}")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC)]
[EditConflicts]
public sealed partial class DesktopAssessmentController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    PortalHost host,
    ILogger<DesktopAssessmentController> log) : StaffApiController
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    // ----- columns the page shows (the procedures select whole rows: passwords are not among them, but
    // assessor/agency ids, photo paths, latitude/longitude of every photo, ...) -----

    private static readonly string[] MsmeFields =
    [
        "ZedId", "Certification", "PUnitName", "UdyogAadharNo", "PlantAddress", "BasicInfoStatus", "DocVerifiAllot",
        "Nc1Raised", "Nc1Submitted", "Nc2Raised", "Nc2Submitted", "Nc3Raised", "Nc3Submitted", "Nc4Raised", "Nc4Submitted",
        "Nc5Raised", "Nc5Submitted", "CompletedOn",
        // 2026-12-17 (certification e2e): the day the desktop step was signed off (the tracker's "Desktop verified" had no date).
        "DesktopVerificationCompleted",
        "AuditsConducted", "DomesticCustomers", "InternationalCustomers", "RawMaterialImported", "OutsourcedProcesses", "EnergySources",
        "ManufacturingCapacityValue", "ManufacturingCapacityUnits", "MonthlyUtilizationValue", "MonthlyUtilizationUnits",
        "CertificationStatus", "NcCount", "SecNcCount", "NcStatus", "Nc1Status", "Nc2Status", "Nc3Status", "Nc4Status", "Nc5Status",
        "AssessorRemarks", "SendBackStatus", "SendBackRemarks", "IsAutoReject",
        // 2026-12-02 (the Basic information tab beside the site answers): the site assessor's answers to the same questions.
        "AssessmentDate", "SaAuditsConducted", "SaDomesticCustomers", "SaInternationalCustomers", "SaRawMaterialImported", "SaOutsourcedProcesses",
        "SaEnergySources", "SaManufacturingCapacityValue", "SaManufacturingCapacityUnits", "SaMonthlyUtilizationValue", "SaMonthlyUtilizationUnits",
    ];

    /// <summary>Agency and assessor names; the old page hid them from QC users.</summary>
    private static readonly string[] StaffNameFields = ["CertificationBodyUserId", "AgencyName", "DesktopAssessorId", "DesktopAssessorName"];

    private static readonly string[] ProductFields =
        ["Id", "ProductName", "Exported", "IsVerified", "AssessorRemarks", "NcCount", "MsmeRemarks", "ProductParentId"];
    private static readonly string[] RawMaterialFields = ["ModeOfAssessment", "RawMaterialName", "Percentage", "CountryName"];
    private static readonly string[] SectionFields = ["Id", "SectionCode", "SectionName", "iButton", "ValidationRequired", "IsAssessmentExcempted"];
    // RequirementName (2026-11-12): the requirement card's title on the redesigned Parameters tab.
    private static readonly string[] RequirementFields = ["Id", "SectionCode", "RequirementCode", "RequirementName", "Conformance", "AssessorRemarks", "OpenedFlag", "MsmeComments"];
    private static readonly string[] OptionFields = ["SectionCode", "RequirementCode", "OptionCode", "OptionName"];
    private static readonly string[] SubOptionFields = ["SectionCode", "RequirementCode", "OptionCode", "SubOptionCode", "SubOptionName"];
    private static readonly string[] EvidenceFields =
    [
        "Id", "SectionCode", "RequirementCode", "EvidenceCode", "EvidenceName", "ValidationRequired", "IsVerified", "SourceOfValidation",
        "AssessorRemarks", "SyncedDate", "NcCount", "Conformance", "RequirementRemarks", "RequirementMsmeRemarks",
    ];
    // 2026-12-17: with where the MSME app took the photo (MsmePhotos.Latitude / Longitude).
    private static readonly string[] PhotoFields = ["Id", "PhotoId", "PhotoType", "IsVerified", "AssessorRemarks", "MsmeRemarks", "NcCount", "DocumentOpenedTime", "CreatedDate", "Latitude", "Longitude"];
    private static readonly string[] EsgFields = ["Code", "Question", "Answer", "IfYesQuestion", "IfYesAnswer", "IfNoQuestion", "IfNoAnswer", "CheckListType"];
    private static readonly string[] ZedLocationFields = ["ZedLatitude", "ZedLongitude"];
    private static readonly string[] FinancialSupportFields = ["FinancialAssistanceAvailed", "AnyDocuments", "DocumentTypes"];
    private static readonly string[] AdditionalSupportFields = ["SuitableForSilverUpgrade", "HandholdingSupport"];

    public sealed record NcRound(
        int NcCount,
        IReadOnlyList<Dictionary<string, object?>> Products,
        IReadOnlyList<Dictionary<string, object?>> OldProducts,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Dictionary<string, object?>> Evidences,
        IReadOnlyList<Dictionary<string, object?>> Photos,
        string? AssessorRemarks);

    public sealed record Permissions(
        bool CanAssess,              // the signed-in user is the accepted desktop assessor and the verification is open
        bool CanFinalSubmit,
        bool CanWithdrawExemption,   // master admin: exemption Yes -> No until the onsite opening meeting, case with a remote / onsite step (2026-12-14)
        Monitoring.ReviewActions Review, // agency / master-admin review actions open to the user now
        // 2026-12-03 (the owner: "applicable for all flow with Desktop + Onsite"): the desktop assessor may exempt a parameter from
        // the remote / site assessment: before the first final submit, in a case whose flow has a step after the desktop.
        bool CanExempt = false);

    /// <summary>Surveillance only: answers captured in the Bronze surveillance app, and where the original ZED assessment took place.</summary>
    public sealed record SurveillanceDetails(
        Dictionary<string, object?>? ZedLocation,
        Dictionary<string, object?>? FinancialSupport,
        Dictionary<string, object?>? AdditionalSupport);

    public sealed record DaDetailsResponse(
        string ZedId,
        string Certification,
        string Role,
        Dictionary<string, object?> Msme,
        IReadOnlyList<Dictionary<string, object?>> Products,
        IReadOnlyList<Dictionary<string, object?>> RawMaterials,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Dictionary<string, object?>> Evidences,
        IReadOnlyList<Dictionary<string, object?>> Photos,
        Dictionary<string, object?>? Location,
        IReadOnlyList<Dictionary<string, object?>> EsgCheckList,
        IReadOnlyList<NcRound> NcRounds,
        Permissions Permissions,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        SurveillanceDetails? Surveillance = null)
    {
        /// <summary>The checkpoints of every requirement row (initial and NC rounds), by MsmeRequirements.Id (migration 0039).</summary>
        public IReadOnlyList<CheckpointAnswers.Checkpoint> Checkpoints { get; init; } = [];

        /// <summary>
        /// 2026-11-18: set only for the agency of a unit waiting in its DA allotment list (not yet accepted): the page is then a
        /// read-only preview with the allotment banner (<see cref="AgencyAllotment"/>).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public AgencyAllotment? Allotment { get; init; }

        /// <summary>
        /// 2026-12-04: for the assessor who may change the case, the version of each answer row ("R{id}" requirement, "C{id}"
        /// checkpoint, "P{id}" product, "E{id}" evidence; <see cref="AnswerVersions"/>), sent back with a save.
        /// </summary>
        public IReadOnlyDictionary<string, string> Versions { get; init; } = new Dictionary<string, string>();

        /// <summary>2026-12-14: the agency's open send back to the assessor (who, when, remarks; <see cref="Monitoring.SentBackNote"/>).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Monitoring.SentBackNote.Note? SentBack { get; init; }

        /// <summary>
        /// 2026-12-15 (the user): every final remarks of the desktop assessor and every send back to them, newest first
        /// (<see cref="Monitoring.SentBackNote.ReadTrailAsync"/>); only the latest final remarks were kept on the case.
        /// </summary>
        public IReadOnlyList<Monitoring.SentBackNote.TrailEntry> RemarksTrail { get; init; } = [];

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
        /// MsmeEvidences.Id, checkpoint photos by their row id); a round's checkpoint is answered once every file of its reply is opened.
        /// </summary>
        public NcReplyViews.Viewed NcViewed { get; init; } = NcReplyViews.Viewed.None;
    }

    // ======================================================================== read

    [HttpGet]
    public async Task<ActionResult<DaDetailsResponse>> Get(string zedId, string certification, CancellationToken ct)
    {
        try
        {
            return await Details(zedId, certification, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 2026-11-07: the page answered a bare 500 for the first V4 unit and the cause was only in the server's event
            // log. The error is logged with the record, and the Master / Super Admin see its text on the page.
            log.LogError(ex, "Desktop assessment details of {ZedId} {Certification} could not be read for {UserId}", zedId, certification, UserId);
            var detail = IsRole(UserRole.MasterAdmin) || IsRole(UserRole.SuperAdmin)
                ? $" ({ex.GetType().Name}: {(ex.Message.Length > 400 ? ex.Message[..400] : ex.Message)})"
                : "";
            return Problem(title: "Assessment details could not be loaded. Please try again later." + detail,
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private async Task<ActionResult<DaDetailsResponse>> Details(string zedId, string certification, CancellationToken ct)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");

        var user = CurrentUser;
        var args = new { UserId, RoleId = RoleText, ZedId = zedId, Certification = level };
        var da = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS", args, ct);
        // The procedure answers with an empty record (ZED ID '000') when the user may not see it.
        if (da[0].FirstOrDefault() is not { } main || !AssessmentInput.IsId(main.Text("ZedId")))
            return NotFound();

        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(user)) return NotFound();

        var moved = main.Text("PhotosPath").Length > 0;
        var msme = Pick(main, MsmeFields);
        // 2026-11-17 (staff redesign): the page's result and stage tracker show "Certified" only for a certified record.
        msme["IsCertified"] = record.IsCertified;
        // 2026-12-02: the case's own flow (migration 0117), when stored: the Basic information tab leaves out the site column for a
        // desktop-only case (without it the page goes by the level).
        msme["AssessmentFlow"] = CertLevels.CaseFlows.Stored(record.AssessmentFlow);
        // 2026-12-14 (migration 0166): the desktop assessor's "eligible for higher level certification" at the final submit.
        msme["EligibleForHigherLevel"] = (await db.QuerySqlAsync<string?>(EligibleSql, new { record.Id }, ct)).FirstOrDefault()?.Trim();
        if (!DashboardScreens.HidesNames(user, host.System))
        {
            foreach (var f in StaffNameFields) msme[f] = Value(main, f);
            msme["AgencyName"] ??= Value(main, "UserName");
        }

        var bronze = level == "Bronze";
        var system = host.System;
        var surveillance = system == PortalSystem.Surveillance;
        // 2026-11-15: a level certified at the desktop (Bronze by default; any level whose flow is Desktop only). Bronze, Silver
        // and Gold may now have any flow (migration 0078). 2026-11-27: the case's flow (0117). 2026-12-18: a surveillance round by
        // its own steps (0215: the Admin's surveillance mode when it was paid), not the level's name.
        var desktopOnly = record.DesktopOnlyOn(system);
        var evidences = Evidences(da[7], zedId, level, moved, system);
        await YesEvidenceRule.MarkOptionalMissingAsync(db, zedId, level, da[7], evidences, log, ct);
        // 2026-12-03 (migration 0132): the documents the Admin does not ask from the unit in the ZED MSME app are labelled so.
        if (system == PortalSystem.Main && await EvidenceAsk.LoadAsync(db, level, log, ct) is { Count: > 0 } notAsked)
            foreach (var e in evidences)
                if (notAsked.Contains(e.Text("SectionCode"), e.Text("RequirementCode"), e.Text("EvidenceName"))) e["NotAsked"] = true;
        // 2026-12-30 (rules 51 and 52): the documents the assessor checks at their source, and those the exemption's proof covers.
        foreach (var r in await SourceValidation.LoadAsync(db, zedId, level, ct))
            if (evidences.FirstOrDefault(e => e.Text("Id") == r.Id.ToString(CultureInfo.InvariantCulture)) is { } e)
                (e["CheckAtSource"], e["SourceHolds"], e["SourceGiven"], e["SourceFromExemption"]) = (true, r.Holds, r.Given, r.Given && !r.OwnProof);
        // The procedure sends Silver's result sets for every level but Bronze, and (2026-11-15, migration 0079) for a Bronze
        // with a visit too: the screenshots are set 21 then, else set 10 (Bronze's sets).
        var visitSets = !bronze || da.Count > 21;
        var screenshots = da[visitSets ? 21 : 10];
        foreach (var e in evidences) e["Screenshots"] = Screenshots(screenshots, e, zedId, level, system);
        // Index of the ESG check list: right after the screenshots, or after the ZED-assessment location on Surveillance.
        var esg = (visitSets ? 21 : 10) + (surveillance ? 2 : 1);

        // NC rounds exist only for Bronze desktop verification (Silver/Gold NCs are raised at the site assessment).
        var ncCount = Math.Clamp(record.Nc, 0, 5);
        // The Admin's requirement videos (2026-11-08).
        var videos = await RequirementVideos.LoadAsync(db, "dbo", level, log, ct);
        // 2026-11-21 (UI audit W1): the requirement texts of the record's level, by parameter and requirement code.
        var texts = await RequirementTexts.LoadAsync(db, "dbo", level, log, ct);
        // 2026-12-03 (migration 0126): the number each parameter is shown as (Masters → Parameters → Shown as).
        var numbers = await ParameterNumbers.LoadAsync(db, "dbo", level, log, ct);
        // A record with NC rounds and no site assessor is in its desktop NC rounds whatever the level's flow says now (the Admin
        // may change a level's flow while records are under way; 2026-11-15, an App Forms NC on Gold Desktop only lost its tab).
        // 2026-12-01: a round at status 14 was raised at the remote or onsite assessment (reviewed on the site assessment page).
        var siteNcRound = !surveillance && record.Status == 14;
        var desktopNcs = !siteNcRound && (desktopOnly || (!surveillance && string.IsNullOrWhiteSpace(record.SiteAssessorId)));
        var rounds = desktopNcs && ncCount > 0
            ? await Task.WhenAll(Enumerable.Range(1, ncCount).Select(n => Round(zedId, level, n, moved, videos, texts, numbers, ct)))
            : [];

        var status = record.Status;
        // 2026-12-01 (the owner: "NC 1 OPEN" on ZEDM000023 Bronze, remote flow, and no NC to review): an NC round raised at the
        // remote or onsite assessment (status 14) is reviewed on the site assessment page (staff/remote), not here; the page
        // names the round and, for the unit's site or co-assessor (the remote page's viewers), links there.
        var siteNc = siteNcRound && ncCount > 0 ? ncCount : 0;
        msme["SiteNcRound"] = siteNc;
        msme["SiteNcLink"] = siteNc > 0 && IsRole(UserRole.DesktopAssessor) &&
            (SameUser(record.SiteAssessorId, user.UserId) || SameUser(record.CoAssessorId, user.UserId));
        var permissions = new Permissions(
            record.CanAssess(user),
            record.CanFinalSubmit(user),
            IsRole(UserRole.MasterAdmin) && !desktopOnly && await BeforeOpeningMeetingAsync(zedId, level, status, ct),
            // 2026-12-22: Reject shown disabled while the ZED team's observation holds it.
            await Monitoring.ReviewRules.For(user, record, Monitoring.ReviewStage.Desktop).WithRejectHoldAsync(db, zedId, level, log, ct),
            record.CanAssess(user) && status <= 3 && !desktopOnly);

        // 2026-11-21 (Assessment Agency UI audit, item 1): the checkpoint texts of the record's level as well.
        // The checkpoints of every round: their requirement rows are the record's (da[4]) and its NC rounds' ones.
        var checkpoints = texts.AttachTo(await YesEvidenceRule.MarkDesktopAsync(db, zedId, level, await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct), desktopOnly, log, ct),
            da[4].Concat(rounds.SelectMany(r => r.Requirements.Select(x => (IDictionary<string, object?>)x))));
        var allotment = await AgencyAllotmentAsync(zedId, level, record, user, ct);
        // 2026-12-09 (migration 0156): an exempted parameter's proof (verification URL, screenshots).
        var sections = numbers.Numbered(Pick(da[3], SectionFields));
        ExemptionProofs.AttachTo(sections, await ExemptionProofs.LoadAsync(db, zedId, level, log, ct), zedId, level, system);
        var versions = permissions.CanAssess || permissions.CanFinalSubmit
            ? await AnswerVersions.ReadAsync(db, zedId, level, false, ct)
            : new Dictionary<string, string>();
        return new DaDetailsResponse(
            zedId, level, user.RoleName, msme,
            Products(da[1], zedId, level, moved, system),
            Pick(da[2], RawMaterialFields),
            sections,
            numbers.Numbered(WithVideos(Pick(da[4], RequirementFields), videos, texts)),
            numbers.Numbered(WithCheckpointTexts(Pick(da[5], OptionFields), texts)),
            numbers.Numbered(WithSubPointTexts(Pick(da[6], SubOptionFields), texts)),
            numbers.Numbered(evidences),
            Photos(da[8], zedId, level, moved, system),
            UnitLocation.Of(da),
            Pick(da[esg], EsgFields),
            rounds,
            permissions,
            surveillance
                ? new SurveillanceDetails(
                    da[esg - 1].FirstOrDefault() is { } z ? Pick(z, ZedLocationFields) : null,
                    da[esg + 1].FirstOrDefault() is { } fs ? Pick(fs, FinancialSupportFields) : null,
                    da[esg + 2].FirstOrDefault() is { } aq ? Pick(aq, AdditionalSupportFields) : null)
                : null)
        { Checkpoints = checkpoints, Allotment = allotment, Versions = versions, SentBack = await Monitoring.SentBackNote.ReadAsync(db, log, zedId, level, ct),
          RemarksTrail = surveillance ? [] : await Monitoring.SentBackNote.ReadTrailAsync(db, log, zedId, level, ct),
          PartialRejection = surveillance ? null : await Monitoring.PartialRejection.ForAsync(db, record, log, ct),
          NcCheckpointReplies = ncCount > 0
              ? await NcCheckpointReplyView.LoadAsync(db, zedId, level, f => DaFiles.AppUpload(zedId, level, moved, "Evidences", f, system), log, ct)
              : [],
          NcViewed = ncCount > 0 && permissions.CanAssess ? await NcReplyViews.ViewedAsync(db, zedId, level, UserId, log, ct) : NcReplyViews.Viewed.None };
    }

    private static bool SameUser(string? column, string userId) =>
        !string.IsNullOrWhiteSpace(column) && string.Equals(column.Trim(), userId, StringComparison.OrdinalIgnoreCase);

    private static List<Dictionary<string, object?>> WithVideos(List<Dictionary<string, object?>> rows, RequirementVideos.Map videos, RequirementTexts.Map texts)
    {
        videos.AttachTo(rows);
        texts.AttachTo(rows);
        return rows;
    }

    private static List<Dictionary<string, object?>> WithCheckpointTexts(List<Dictionary<string, object?>> rows, RequirementTexts.Map texts)
    {
        texts.AttachToCheckpoints(rows);
        return rows;
    }

    private static List<Dictionary<string, object?>> WithSubPointTexts(List<Dictionary<string, object?>> rows, RequirementTexts.Map texts)
    {
        texts.AttachToSubPoints(rows);
        return rows;
    }

    private async Task<NcRound> Round(string zedId, string level, int n, bool moved, RequirementVideos.Map videos, RequirementTexts.Map texts,
        ParameterNumbers.Map numbers, CancellationToken ct)
    {
        var nc = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS_NC",
            new { UserId, RoleId = RoleText, ZedId = zedId, Certification = level, NcCount = n }, ct);
        return new NcRound(
            n,
            Products(nc[0], zedId, level, moved, host.System),
            Products(nc[8], zedId, level, moved, host.System),
            numbers.Numbered(Pick(nc[1], SectionFields)),
            numbers.Numbered(WithVideos(Pick(nc[2], RequirementFields), videos, texts)),
            numbers.Numbered(WithCheckpointTexts(Pick(nc[3], OptionFields), texts)),
            numbers.Numbered(WithSubPointTexts(Pick(nc[4], SubOptionFields), texts)),
            numbers.Numbered(Evidences(nc[5], zedId, level, moved, host.System)),
            Photos(nc[6], zedId, level, moved, host.System),
            nc[7].FirstOrDefault()?.Text("AssessorRemarksNc") is { Length: > 0 } r ? r : null);
    }

    /// <summary>
    /// GET api/staff/assessment/da/{zedId}/{certification}/files/mobileapi/Photos/{zedId}/{certification}/Evidences/123.pdf —
    /// photos, evidence PDFs and uploaded screenshots of a record the user may see (addresses as returned by <see cref="Get"/>).
    /// </summary>
    [HttpGet("files/{**path}")]
    public async Task<IActionResult> File(string zedId, string certification, string? path, CancellationToken ct)
    {
        // Malformed, foreign and missing files all answer 404 so file existence is not revealed.
        var level = AssessmentInput.Level(certification);
        var requested = DaFiles.Normalise(path);
        if (!AssessmentInput.IsId(zedId) || level is null || requested is null || !DaFiles.BelongsTo(requested, zedId, level, host.System))
            return NotFound();

        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();

        var fullPath = MsmeFilePaths.AppFileRoots(HttpContext.RequestServices, env, portal.Value)
            .SelectMany(root => DaFiles.StorageCandidates(requested, zedId, host.System).SelectMany(MsmeFilePaths.AppLayoutCandidates).Select(c => MsmeFilePaths.Resolve(root, c)))
            .FirstOrDefault(p => p is not null && System.IO.File.Exists(p));
        if (fullPath is null)
        {
            log.LogInformation("Assessment file {Path} for {ZedId} is missing from storage", requested, zedId);
            return NotFound();
        }

        var fileName = Path.GetFileName(fullPath);
        var contentType = ContentTypes.TryGetContentType(fileName, out var t) ? t : "application/octet-stream";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }

    // ======================================================================== desktop assessor actions

    /// <param name="Version">2026-12-04: the requirement's version the page shows (<see cref="DaDetailsResponse.Versions"/>).</param>
    public sealed record ConformanceRequest(string? Conformance, string? Remarks, string? Version = null);

    /// <summary>Conformance of a requirement (UpdateConfirmance).</summary>
    [HttpPost("requirements/{id:long}/conformance")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<SavedResponse>> Conformance(string zedId, string certification, long id, ConformanceRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        var conformance = AssessmentInput.YesNo(req.Conformance);
        var remarks = AssessmentInput.Text(req.Remarks);
        if (conformance is null) return this.Problem400("Please select the conformance.");
        if (conformance == "No" && remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks?.Length > 2000) return this.Problem400("Remarks must be at most 2000 characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        // A requirement with checkpoints takes its conformance from them (Checkpoints below), not a direct Yes / No.
        if ((await CheckpointAnswers.LoadAsync(db, zedId, level!, id, "dbo", log, ct)).Count > 0)
            return this.Problem400("This requirement is answered checkpoint by checkpoint. Please reload the page.");
        // 2026-12-30 (rule 56): after every document of the requirement is opened.
        if (OpenedDocuments.Message(await OpenedDocuments.UnopenedAsync(db, zedId, level!, id, ct)) is { } unopened) return this.Problem400(unopened);
        if (conformance == "Yes" && (await SourceValidation.LoadAsync(db, zedId, level!, ct)).FirstOrDefault(r => r.RequirementRowId == id && r.Holds && !r.Given) is { } open)
            return this.Problem400($"Please check \"{open.Name}\" at its source first (source and proof file).");
        // 2026-12-30 (rule 59): a desktop assessment that is the case's only step: a Yes needs a remark.
        if (conformance == "Yes" && remarks is null && record!.DesktopOnlyOn(host.System) && await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct))
            return this.Problem400("Yes needs at least one remark.");

        // As before only Id/Conformance/remark are passed: with the ZED ID the procedure would also reset
        // the certification status, which the old action never did.
        await AnswerVersions.ExecuteProcAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Requirement, id, req.Version)),
            "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["Conformance"] = conformance, ["AssessorRemark"] = remarks,
            }, ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    /// <summary>
    /// 2026-12-07 (migration 0132): the level's evidences not asked from the unit in the ZED MSME app (main portal only): a
    /// mandatory one does not stop the desktop assessor's Yes (CheckpointAnswers.Check).
    /// </summary>
    private async Task<EvidenceAsk.Hidden> NotAskedAsync(string level, CancellationToken ct) =>
        host.System == PortalSystem.Main ? await EvidenceAsk.LoadAsync(db, level, log, ct) : EvidenceAsk.Hidden.None;

    /// <summary>One checkpoint's answer from its own row on the web page (2026-12-02).</summary>
    /// <param name="Version">2026-12-04: the checkpoint's version the page shows; <paramref name="RequirementVersion"/> its requirement's.</param>
    public sealed record CheckpointOneRequest(string? Answer, List<string>? Actions, string? Remarks, string? Version = null, string? RequirementVersion = null);

    /// <param name="Conformance">The requirement's conformance once every checkpoint is answered (Yes / No), else null (Pending).</param>
    public sealed record CheckpointOneResponse(string Message, string? Conformance)
    {
        /// <summary>2026-12-04: the new versions of the requirement and its checkpoints.</summary>
        public IReadOnlyDictionary<string, string> Versions { get; init; } = new Dictionary<string, string>();
    }

    /// <summary>The assessor's remarks on a requirement, one point per line (2026-12-02).</summary>
    public sealed record AssessorRemarksRequest(string? Remarks, string? Version = null);

    /// <summary>
    /// 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): one checkpoint
    /// answered on its own row. The same rules as the whole-requirement save (<see cref="CheckpointAnswers.Check"/>); once every
    /// checkpoint is answered the requirement's conformance is set by the same procedure and transaction as <see cref="Checkpoints"/>
    /// (Yes only when every checkpoint is Yes), keeping the assessor's own remarks.
    /// </summary>
    [HttpPost("requirements/{id:long}/checkpoints/{optionId:long}")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<CheckpointOneResponse>> Checkpoint(string zedId, string certification, long id, long optionId, CheckpointOneRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        var checkpoints = await DeskCheckpointsAsync(db, zedId, level!, id, record!, ct);
        // 2026-12-22 (migration 0264, approved NC review design): every file of the checkpoint's NC reply is opened first.
        if (checkpoints.FirstOrDefault(c => c.Id == optionId) is { } answered &&
            await NcReplyLockAsync(zedId, level!, id, [answered.OptionCode], ct) is { } locked)
            return this.Problem400(locked);
        // 2026-12-30 (rule 56): in the first round after every document of the checkpoint is opened.
        if (OpenedDocuments.Problem(await OpenedDocuments.UnopenedAsync(db, zedId, level!, id, ct), checkpoints, [optionId]) is { } unopened)
            return this.Problem400(unopened);
        var remarks = await RequirementRemarks.ReadAsync(db, id, zedId, level!, site: false, ct);
        CheckpointAnswers.AnswerRequest answer = new(optionId, req.Answer, req.Actions, req.Remarks, req.Version);
        var (decision, one, problem) = CheckpointAnswers.DecideOne(checkpoints, answer, CheckpointAnswers.Stage.Desktop, remarks);
        if (problem is not null) return this.Problem400(problem);
        if (decision is null)
        {
            await CheckpointAnswers.SaveOneAsync(db, zedId, level!, CheckpointAnswers.Stage.Desktop, one!.Value.Checkpoint, one.Value.Answer, UserId, ct,
                AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Checkpoint, optionId, req.Version)));
            return new CheckpointOneResponse("Data Updated", null) { Versions = await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id) };
        }
        // The last checkpoint: every checkpoint and the requirement row are written, so none of them may have changed since.
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Requirement, id, decision.Answers.Select(a => a.Checkpoint),
            [answer], req.RequirementVersion, withRequirement: true, ct);
        await CheckpointAnswers.SaveAsync(db, zedId, level!, CheckpointAnswers.Stage.Desktop, decision, UserId, ct,
            new("SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["Conformance"] = decision.Conformance, ["AssessorRemark"] = decision.Remarks,
            }), guards);
        log.LogInformation("Desktop assessor {UserId} answered the last checkpoint of requirement {Id} of {ZedId} {Level}: {Conformance}",
            UserId, id, zedId, level, decision.Conformance);
        return new CheckpointOneResponse("Data Updated", decision.Conformance) { Versions = await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id) };
    }

    /// <summary>
    /// 2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets"): the assessor's remarks on a requirement,
    /// edited on its card (points, one per line); the conformance is left as the checkpoints set it.
    /// </summary>
    [HttpPost("requirements/{id:long}/assessor-remarks")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<SavedResponse>> AssessorRemarks(string zedId, string certification, long id, AssessorRemarksRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        var (value, problem) = RequirementRemarks.Normalise(req.Remarks);
        if (value is null) return this.Problem400(problem!);
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        await AnswerVersions.ExecuteAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Requirement, id, req.Version)),
            RequirementRemarks.UpdateSql(site: false), RemarksArgs(id, zedId, level!, value), ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    internal static DynamicParameters RemarksArgs(long id, string zedId, string level, string remarks)
    {
        var p = new DynamicParameters();
        p.Add("Id", id);
        p.Add("ZedId", zedId);
        p.Add("Certification", level);
        p.Add("Remarks", remarks);
        return p;
    }

    /// <summary>
    /// 2026-12-02: the final submit needs the assessor's remarks on every decided requirement of the first round (the NC rounds
    /// keep their own review), checked here as well as on the page.
    /// </summary>
    private async Task<FinalSubmitCheck> WithRemarks(FinalSubmitCheck check, string zedId, string level, CertificationRecord record, CancellationToken ct)
    {
        if (!check.Allowed || record.Nc > 0) return check;
        var missing = await RequirementRemarks.MissingAsync(db, zedId, level, record.Nc, site: false, ct);
        return RequirementRemarks.MissingMessage(missing) is { } message ? check with { Allowed = false, Message = message } : check;
    }

    /// <summary>
    /// Yes / Partial / No for each checkpoint of a requirement (migration 0039); the requirement's conformance follows (Yes only
    /// when every checkpoint is Yes) through the same procedure as <see cref="Conformance"/>.
    /// </summary>
    [HttpPost("requirements/{id:long}/checkpoints")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<SavedResponse>> Checkpoints(string zedId, string certification, long id, CheckpointAnswers.SaveRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (!await InCurrentRound(AssessmentRecords.RequirementSql, id, zedId, level!, record!, ct)) return NotFound();
        var checkpoints = await DeskCheckpointsAsync(db, zedId, level!, id, record!, ct);
        if (CheckpointAnswers.TypedProblem(req.Answers) is { } unsaved) return this.Problem400(unsaved);
        var (decision, problem) = CheckpointAnswers.Decide(checkpoints, req, CheckpointAnswers.Stage.Desktop);
        if (decision is null) return this.Problem400(problem!);
        // 2026-12-22 (migration 0264): every file of each answered checkpoint's NC reply is opened first.
        if (await NcReplyLockAsync(zedId, level!, id, decision.Answers.Select(a => (string?)a.Checkpoint.OptionCode), ct) is { } locked)
            return this.Problem400(locked);
        // 2026-12-30 (rule 56): in the first round after every document of the checkpoints is opened.
        if (OpenedDocuments.Problem(await OpenedDocuments.UnopenedAsync(db, zedId, level!, id, ct), checkpoints, decision.Answers.Select(a => a.Checkpoint.Id)) is { } unopened)
            return this.Problem400(unopened);

        // The answers and the conformance in one transaction (as Conformance: Id / Conformance / remark only), after the guards
        // of the versions the page sent (2026-12-04).
        var guards = await CheckpointAnswers.GuardsAsync(db, zedId, AnswerVersions.Kind.Requirement, id, decision.Answers.Select(a => a.Checkpoint),
            req.Answers ?? [], req.Version, withRequirement: true, ct);
        await CheckpointAnswers.SaveAsync(db, zedId, level!, CheckpointAnswers.Stage.Desktop, decision, UserId, ct,
            new("SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["Conformance"] = decision.Conformance, ["AssessorRemark"] = decision.Remarks,
            }), guards);
        log.LogInformation("Desktop assessor {UserId} answered the checkpoints of requirement {Id} of {ZedId} {Level}: {Conformance}",
            UserId, id, zedId, level, decision.Conformance);
        return new SavedResponse("Data Updated", await AnswerVersions.ReadAsync(db, zedId, level!, false, ct, id));
    }

    /// <param name="Version">2026-12-04: the product's (or evidence's) version the page shows.</param>
    public sealed record ValidationRequest(string? IsVerified, string? Remarks, string? Version = null);

    [HttpPost("products/{id:long}/validate")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<SavedResponse>> ValidateProduct(string zedId, string certification, long id, ValidationRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (Validation(req, out var verified, out var remarks) is { } message) return this.Problem400(message);
        if (!await InCurrentRound(AssessmentRecords.ProductSql, id, zedId, level!, record!, ct)) return NotFound();

        await AnswerVersions.ExecuteProcAsync(db, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Product, id, req.Version)),
            "SP_ASSESSMENT_DA_UPDATE_PRODUCT", new Dictionary<string, object?>
            {
                ["Id"] = id.ToString(CultureInfo.InvariantCulture), ["ZedId"] = zedId, ["CertificationType"] = level, ["IsVerified"] = verified, ["AssessorRemarks"] = remarks,
            }, ct);
        return new SavedResponse("Data Updated", await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Product, id, zedId, ct));
    }

    [HttpPost("site-exterior/validate")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> ValidateSiteExterior(string zedId, string certification, ValidationRequest req, CancellationToken ct)
    {
        var (level, _, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (Validation(req, out var verified, out var remarks) is { } message) return this.Problem400(message);

        // The procedure updates the site exterior photos of this ZED ID, certification and current NC round.
        await db.ExecuteProcAsync("SP_ASSESSMENT_DA_UPDATE_SITE_EXTERIOR",
            new { ZedId = zedId, CertificationType = level, IsVerified = verified, AssessorRemarks = remarks }, ct);
        return new MessageResponse("Data Updated");
    }

    public sealed class EvidenceForm
    {
        public string? IsVerified { get; set; }
        public string? SourceOfValidation { get; set; }
        public string? Remarks { get; set; }
        public List<IFormFile>? Files { get; set; }
        /// <summary>2026-12-04: the evidence's version the page shows.</summary>
        public string? Version { get; set; }
    }

    /// <summary>Validation of an evidence with optional screenshots (ValidateEvidence, multipart form).</summary>
    [HttpPost("evidences/{id:long}/validate")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(EvidenceUploads.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = EvidenceUploads.MaxRequestBytes)]
    public async Task<ActionResult<SavedResponse>> ValidateEvidence(string zedId, string certification, long id, [FromForm] EvidenceForm form, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;

        var verified = AssessmentInput.YesNo(form.IsVerified);
        var source = verified == "Yes" ? AssessmentInput.Text(form.SourceOfValidation) : null;
        var remarks = AssessmentInput.Text(form.Remarks);
        var files = form.Files ?? [];
        if (verified is null) return this.Problem400("Please select whether the evidence is verified.");
        if (verified == "Yes" && source is null) return this.Problem400("Please enter the source of validation.");
        if (source?.Length > 200) return this.Problem400("Source of validation must be at most 200 characters.");
        if (Zed.Core.Data.LegacyText.Problem(source, "source of validation") is { } unsavedSource) return this.Problem400(unsavedSource);
        if (verified == "No" && remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks?.Length > 1000) return this.Problem400("Remarks must be at most 1000 characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        if (verified == "Yes" && files.Count == 0) return this.Problem400("Please upload valid pdf document.");
        if (verified == "No" && files.Count > 0) return this.Problem400("Screenshots are uploaded only for verified evidences.");

        // Section/requirement/evidence codes come from the database row, never from the browser.
        var evidence = await AssessmentRecords.ItemAsync(db, AssessmentRecords.EvidenceSql, id, zedId, level!, ct);
        if (evidence is null || (evidence.NcCount ?? 0) != record!.Nc) return NotFound();
        // 2026-12-30 (rules 51 and 52): the documents under the rule (SourceValidation); one the unit did not send may be checked too.
        var rows = await SourceValidation.LoadAsync(db, zedId, level!, ct);
        if (rows.FirstOrDefault(r => r.Id == id) is not { } document) return this.Problem400("This evidence does not need validation.");
        if (document.Uploaded && !document.Opened) return this.Problem400("Please open the document before you check it.");
        if (!EvidenceUploads.IsCode(evidence.SectionCode) || !EvidenceUploads.IsCode(evidence.RequirementCode) || !EvidenceUploads.IsCode(evidence.EvidenceCode))
        {
            log.LogWarning("Evidence {Id} of {ZedId} has codes that cannot form a folder name", id, zedId);
            return this.Problem400("This evidence cannot be validated here.");
        }

        var (checkedFiles, fileError) = await EvidenceUploads.CheckAsync(files, ct);
        if (fileError is not null) return this.Problem400(fileError);

        var folder = DaFiles.ScreenshotFolder(zedId, level!, evidence.SectionCode!, evidence.RequirementCode!, evidence.EvidenceCode!, host.System);
        var saved = await EvidenceUploads.SaveAsync(StorageRoot, folder, checkedFiles, ct);
        try
        {
            // 2026-12-04: after the guard of the version the page sent, in one transaction.
            await db.InTransactionAsync(async tx =>
            {
                await AnswerVersions.ExecuteAsync(tx, zedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Evidence, id, form.Version)),
                    SourceValidation.SaveSql, SourceValidation.SaveArgs(id, zedId, level!, verified, source, remarks, saved.Select(f => f.FileName).ToList()), ct);
                if (verified == "No") await RefuseAsync(tx, zedId, level!, document, remarks!, ct);
            }, ct);
        }
        catch
        {
            EvidenceUploads.Delete(saved);
            throw;
        }
        log.LogInformation("Assessor {UserId} validated evidence {Id} of {ZedId} {Certification} ({Files} files)", UserId, id, zedId, level, saved.Count);
        return new SavedResponse("Data Updated", await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Evidence, id, zedId, ct));
    }

    /// <summary>
    /// 2026-12-30 (rule 52): a document marked not valid makes its requirement non-conforming by itself. The checkpoints that listed it
    /// become No with its remarks (a Partial / No already given stays), and the requirement follows its checkpoints as for any answer;
    /// one without checkpoints becomes No.
    /// </summary>
    private async Task RefuseAsync(ISqlExecutor tx, string zedId, string level, SourceValidation.Row document, string remarks, CancellationToken ct)
    {
        if (document.RequirementRowId is not { } requirementId) return;
        var checkpoints = await DeskCheckpointsAsync(tx, zedId, level, requirementId, null, ct);
        if (checkpoints.Count == 0)
        {
            await tx.ExecuteSqlAsync(SourceValidation.RefuseRequirementSql, new
            {
                Remarks = remarks, RequirementId = requirementId, ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level),
            }, ct);
            return;
        }
        var refused = new CheckpointAnswers.Answer(CheckpointAnswers.No, [], remarks);
        bool Changes(CheckpointAnswers.Checkpoint c) => c.Desktop?.Value is null or CheckpointAnswers.Yes && c.Evidences.Any(e => e.Id == document.Id);
        foreach (var c in checkpoints.Where(Changes))
            await CheckpointAnswers.SaveOneAsync(tx, zedId, level, CheckpointAnswers.Stage.Desktop, c, refused, UserId, ct);
        var now = checkpoints.Select(c => Changes(c) ? c with { Desktop = refused } : c).ToList();
        if (CheckpointAnswers.DecideStored(now, CheckpointAnswers.Stage.Desktop, await RequirementRemarks.ReadAsync(tx, requirementId, zedId, level, site: false, ct)) is { } decision)
            await CheckpointAnswers.SaveAsync(tx, zedId, level, CheckpointAnswers.Stage.Desktop, decision, UserId, ct,
                new("SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", new Dictionary<string, object?>
                {
                    ["Id"] = requirementId.ToString(CultureInfo.InvariantCulture), ["Conformance"] = decision.Conformance, ["AssessorRemark"] = decision.Remarks,
                }));
    }

    /// <summary>
    /// A requirement's checkpoints as the desktop answers them: the documents not asked, those to check at their source, and (rule 59)
    /// the remark a Yes needs when the desktop is the case's only step.
    /// </summary>
    private async Task<IReadOnlyList<CheckpointAnswers.Checkpoint>> DeskCheckpointsAsync(ISqlExecutor on, string zedId, string level, long? requirementId,
        CertificationRecord? record, CancellationToken ct) =>
        await YesEvidenceRule.MarkDesktopAsync(on, zedId, level,
            SourceValidation.Mark(await CheckpointAnswers.LoadAsync(on, zedId, level, requirementId, "dbo", log, ct, await NotAskedAsync(level, ct)),
                await SourceValidation.LoadAsync(on, zedId, level, ct)), record?.DesktopOnlyOn(host.System) == true, log, ct);

    /// <summary>2026-12-30 (rule 59): a desktop-only case's final submit waits for the remark of every Yes.</summary>
    private async Task<FinalSubmitCheck> WithYesRemarks(FinalSubmitCheck check, string zedId, string level, CertificationRecord record, CancellationToken ct)
    {
        if (!check.Allowed || record.Nc > 0 || !record.DesktopOnlyOn(host.System) || !await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct)) return check;
        var rows = (await db.QuerySqlAsync<Remote.RemoteAssessmentController.RoundRow>(Remote.RemoteAssessmentController.RoundRowsSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = 0 }, ct)).ToDictionary(r => r.Id, r => r.Code ?? "");
        var checkpoints = (await DeskCheckpointsAsync(db, zedId, level, null, record, ct)).Where(c => rows.ContainsKey(c.RequirementId));
        return YesEvidenceRule.SubmitProblem(checkpoints, CheckpointAnswers.Stage.Desktop, id => rows[id]) is { } message
            ? check with { Allowed = false, Message = message } : check;
    }

    /// <summary>2026-12-30 (rules 51 and 52): the final submit waits for the source of every document its Yes answers rest on.</summary>
    private async Task<FinalSubmitCheck> WithSources(FinalSubmitCheck check, string zedId, string level, CertificationRecord record, CancellationToken ct)
    {
        if (!check.Allowed || record.Nc > 0) return check;
        var rows = await SourceValidation.LoadAsync(db, zedId, level, ct);
        if (rows.Count == 0) return check;
        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct);
        return SourceValidation.SubmitProblem(checkpoints, rows) is { } message ? check with { Allowed = false, Message = message } : check;
    }

    /// <summary>
    /// The exemption of a parameter (multipart form). 2026-12-09 (migration 0156): Yes needs the proof — the verification
    /// <see cref="Url"/> and one to five <see cref="Files"/> (screenshots: PDF / JPG / PNG, the evidence validation's checks), with
    /// optional <see cref="Remarks"/>; No takes no files.
    /// </summary>
    public sealed class ExemptionForm
    {
        public string? IsAssessmentExcempted { get; set; }
        public string? Url { get; set; }
        public string? Remarks { get; set; }
        public List<IFormFile>? Files { get; set; }
        /// <summary>2026-12-30 (rule 52, nothing is entered twice): the document of the parameter whose source and proof files are used.</summary>
        public long? FromEvidence { get; set; }
    }

    /// <summary>Parameters with at least one "Validation required" evidence (first round) offer the exemption.</summary>
    internal const string ValidationRequiredSql =
        "SELECT COUNT(*) FROM dbo.MsmeEvidences WHERE ZedId = @ZedId AND SectionType = @Level AND SectionCode = @SectionCode " +
        "AND ValidationRequired = 1 AND ISNULL(NcCount, 0) = 0";

    /// <summary>
    /// "Exempted from Remote/Site Assessment" of a section (ExemptedFromAssessment): the desktop assessor
    /// before the first final submit, or the master admin withdrawing an exemption (Yes → No) until the onsite opening meeting (2026-12-14).
    /// 2026-12-03 (the owner): every case whose flow has a remote or onsite step after the desktop (Desktop + Onsite,
    /// Desktop + Remote), whatever its level; Bronze too (before, the withdrawal was Silver / Gold only). A Desktop-only case
    /// has nothing to be exempted from.
    /// <para>
    /// 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot
    /// for the same"; migration 0156, <see cref="ExemptionProofs"/>): Yes is saved only with the verification URL and at least one
    /// screenshot, and only for a parameter with a "Validation required" evidence; going back to No (the assessor, or the Master
    /// Admin's withdrawal) keeps the proof, marked withdrawn.
    /// </para>
    /// </summary>
    [HttpPost("sections/{id:long}/exemption")]
    [StaffRoles(UserRole.DesktopAssessor, UserRole.MasterAdmin)]
    [SubRole(SubRoles.DesktopVerification)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(EvidenceUploads.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = EvidenceUploads.MaxRequestBytes)]
    public async Task<ActionResult<MessageResponse>> Exemption(string zedId, string certification, long id, [FromForm] ExemptionForm form, CancellationToken ct)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");
        var value = AssessmentInput.YesNo(form.IsAssessmentExcempted);
        if (value is null) return this.Problem400("Please select Yes or No.");
        var files = form.Files ?? [];

        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        var user = CurrentUser;
        if (record is null || !record.CanView(user)) return NotFound();
        var section = await AssessmentRecords.ItemAsync(db, AssessmentRecords.SectionSql, id, zedId, level, ct);
        if (section is null || (section.NcCount ?? 0) != 0) return NotFound();

        var desktopOnly = record.DesktopOnlyOn(host.System);
        var allowed = !desktopOnly && (IsRole(UserRole.MasterAdmin)
            ? value == "No" && section.IsAssessmentExcempted == "Yes" && await BeforeOpeningMeetingAsync(zedId, level, record.Status, ct)
            : record.CanAssess(user) && record.Status <= 3);
        if (!allowed) return Forbidden("The exemption of this parameter cannot be changed now.");

        string? url = null, remarks = null;
        SourceValidation.Row? given = null;
        if (value == "Yes")
        {
            // Only a parameter with a certificate the desktop assessor validates from a source may be exempted.
            if (!EvidenceUploads.IsCode(section.SectionCode) ||
                (await db.QuerySqlAsync<int>(ValidationRequiredSql, new { ZedId = AssessmentInput.Ansi(zedId), Level = AssessmentInput.Ansi(level), SectionCode = section.SectionCode }, ct))
                    .FirstOrDefault() == 0)
                return this.Problem400("This parameter has no evidence that needs validation, so it cannot be exempted.");
            if (form.FromEvidence is { } from)
            {
                given = (await SourceValidation.LoadAsync(db, zedId, level, ct)).FirstOrDefault(r => r.Id == from && r.OwnProof
                    && string.Equals(r.SectionCode, section.SectionCode!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (given is null) return this.Problem400("This document has no proof to use. Please reload the page.");
            }
            (url, var urlError) = ExemptionProofs.CheckUrl(given?.SourceOfValidation ?? form.Url);
            if (urlError is not null) return this.Problem400(urlError);
            remarks = AssessmentInput.Text(form.Remarks);
            if (remarks?.Length > ExemptionProofs.MaxRemarksLength) return this.Problem400($"Remarks must be at most {ExemptionProofs.MaxRemarksLength} characters.");
            if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);   // 2026-12-30 (rule 57)
            if (files.Count == 0 && given is null) return this.Problem400("Please upload at least one screenshot of the verification.");
        }
        else if (files.Count > 0) return this.Problem400("Screenshots are uploaded only when the parameter is exempted.");

        // 2026-12-04: the assessor's change needs this window's edit lease (the Master Admin's withdrawal is not an assessment edit).
        if (!IsRole(UserRole.MasterAdmin)) await EditLease.RequireAsync(db, Slot(record), UserId, Request, ct);

        var (checkedFiles, fileError) = await EvidenceUploads.CheckAsync(files, ct);
        if (fileError is not null) return this.Problem400(fileError);
        var saved = given is not null ? await CopyProofAsync(zedId, level, given, ct) : checkedFiles.Count > 0
            ? await EvidenceUploads.SaveAsync(StorageRoot, ExemptionProofs.Folder(zedId, level, section.SectionCode!, host.System), checkedFiles, ct)
            : [];
        if (value == "Yes" && saved.Count == 0) return this.Problem400("Please upload at least one screenshot of the verification.");
        try
        {
            await db.ExecuteSqlAsync(ExemptionProofs.SaveSql, new
            {
                Id = id,
                IdText = id.ToString(CultureInfo.InvariantCulture),
                Value = value,
                Url = url,
                Remarks = remarks,
                Screenshots = saved.Count > 0 ? string.Join('|', saved.Select(f => f.FileName)) : null,
                UserId,
            }, ct);
        }
        catch
        {
            EvidenceUploads.Delete(saved);
            throw;
        }
        log.LogInformation("{UserId} set exemption of section {Id} of {ZedId} {Certification} to {Value} ({Files} screenshots)", UserId, id, zedId, level, value, saved.Count);
        return new MessageResponse(value == "Yes"
            ? "Parameter exempted from Remote/Site Assessment"
            : "Parameter not exempted from Remote/Site Assessment");
    }

    /// <summary>The proof files of a document copied to its parameter's exemption (the exemption keeps its own, as when they are uploaded).</summary>
    private async Task<List<(string FileName, string FullPath)>> CopyProofAsync(string zedId, string level, SourceValidation.Row document, CancellationToken ct)
    {
        var copied = new List<(string, string)>();
        if (!EvidenceUploads.IsCode(document.SectionCode) || !EvidenceUploads.IsCode(document.RequirementCode) || !EvidenceUploads.IsCode(document.EvidenceCode)) return copied;
        var from = DaFiles.ScreenshotFolder(zedId, level, document.SectionCode!, document.RequirementCode!, document.EvidenceCode!, host.System);
        var to = ExemptionProofs.Folder(zedId, level, document.SectionCode!, host.System);
        foreach (var name in await db.QuerySqlAsync<string>(SourceValidation.FilesSql,
            new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), document.Id }, ct))
        {
            if (name.Contains('/') || name.Contains('\\')) continue;
            if (MsmeFilePaths.Resolve(StorageRoot, $"{from}/{name.Trim()}") is not { } source || !System.IO.File.Exists(source)
                || MsmeFilePaths.Resolve(StorageRoot, $"{to}/{name.Trim()}") is not { } target) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            System.IO.File.Copy(source, target, overwrite: true);
            copied.Add((name.Trim(), target));
        }
        return copied;
    }

    public sealed record OpenedRequest(string? Type, long Id);

    /// <summary>2026-12-22 (migration 0264): a file of the unit's NC reply opened (<see cref="NcReplyViews"/>): "evidence" or "photo" and its row id.</summary>
    public sealed record NcViewedRequest(string? Kind, long Id);

    /// <summary>
    /// 2026-12-22 (migration 0264; the user's approved NC review design: the conformance of an NC reply is answered after its files
    /// were opened, every file of a checkpoint): the desktop assessor opened a file of the unit's NC reply (View on the round's
    /// card). Kept on the file's row for this assessor; a reload keeps the checkpoint open.
    /// </summary>
    [HttpPost("nc-viewed")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> NcViewed(string zedId, string certification, NcViewedRequest req, CancellationToken ct)
    {
        var (level, _, error) = await ForAssessor(zedId, certification, ct, lease: false);   // a view, not an answer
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
    /// Records that the assessor opened a document or photo (SaveTimestamp); the procedure then marks the
    /// requirement as ready to validate once all its documents were opened.
    /// <para>
    /// Also called by the remote-assessment page: the old Remote/Index recorded opened evidences through the same
    /// Assessment/SaveTimestamp (its product-description links called an UpdateTimestamp2 the page never defined, so
    /// nothing else was recorded there). So the lead assessor of an open remote assessment (site verification sub-role,
    /// see <see cref="Remote.RemoteAssessmentController"/>) may record "Evidence" only.
    /// </para>
    /// </summary>
    [HttpPost("opened")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> Opened(string zedId, string certification, OpenedRequest req, CancellationToken ct)
    {
        var user = CurrentUser;
        string? level = null;
        ActionResult? error = Forbid();
        if (user.HasSubRole(SubRoles.DesktopVerification))
            (level, _, error) = await ForAssessor(zedId, certification, ct, lease: false);   // a time stamp, not an answer
        if (error is not null && req.Type == "Evidence" && user.HasSubRole(SubRoles.SiteVerification) &&
            await Remote.RemoteAssessmentController.AssessorOfOpenAssessmentAsync(db, host.System, user.UserId, zedId, certification, ct) is { } remoteLevel)
            (level, error) = (remoteLevel, null);
        if (error is not null) return error;
        var (sql, photoType) = req.Type switch
        {
            "Evidence" => (AssessmentRecords.EvidenceSql, (string?)null),
            "SiteExteriorPhoto" => (AssessmentRecords.SiteExteriorPhotoSql, "SiteExteriorPhoto"),
            "ProductPhoto" => (AssessmentRecords.ProductSql, "ProductPhoto"),
            "ProductDescriptionPhoto" => (AssessmentRecords.ProductSql, "ProductDescriptionPhoto"),
            _ => (null, null),
        };
        if (sql is null) return this.Problem400("Invalid request.");
        if (await AssessmentRecords.ItemAsync(db, sql, req.Id, zedId, level!, ct) is null) return NotFound();

        await db.ExecuteProcAsync("SP_ASSESSMENT_DA_UPDATE_TIMESTAMP", new
        {
            UserId, RoleId = RoleText, ZedId = zedId, Id = req.Id.ToString(CultureInfo.InvariantCulture), PhotoType = photoType,
        }, ct);
        return new MessageResponse("Saved");
    }

    public sealed record FinalSubmitCheck(bool Allowed, string? Message, bool RaisesNc)
    {
        /// <summary>2026-11-17 (approved): the items of the Admin's assessor final submit checklist the pop-up asks (Desktop).</summary>
        public IReadOnlyList<Quality.SubmissionChecklistController.AskedItem> Checklist { get; init; } = [];

        /// <summary>2026-12-04: what the submit sends (counts, NC or QC) and the digest of the answers, shown by the confirm step.</summary>
        public SubmitSummary? Summary { get; init; }

        /// <summary>
        /// 2026-12-17 (certification test): the round is the level's last NC round (the procedure's extra "0" answer) and items still
        /// do not conform: the submit sends the case to partial rejection (status 7), not to the unit.
        /// </summary>
        public bool PartialRejection { get; init; }

        /// <summary>The round is the level's last NC round (no NC is raised after it).</summary>
        public bool LastRound { get; init; }
    }

    /// <summary>Checks before the final-submit pop-up (ConfirmFinalSubmit).</summary>
    [HttpPost("final-submit/check")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<FinalSubmitCheck>> CheckFinalSubmit(string zedId, string certification, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (!record!.CanFinalSubmit(CurrentUser)) return Forbidden("This assessment cannot be submitted now.");
        var check = await WithRejectionHold(await WithYesRemarks(await WithSources(await WithRemarks(await WithFormChecks(await Confirm(zedId, level!, ExemptionAsked(record!, level!), ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, ct);
        var asked = await SubmissionChecklists.AskedAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(),
            SubmissionChecklists.AssessorSubmitKind, SubmissionChecklists.Desktop, ct);
        return check with
        {
            Checklist = asked.Select(i => new Quality.SubmissionChecklistController.AskedItem(i.Id, i.Text)).ToList(),
            Summary = await Summary(zedId, level!, record, check, ct),
        };
    }

    /// <summary>
    /// 2026-12-22 (the user: "Till the clearance of the case, it could not be rejected"): a final submit that would partially reject
    /// the case (the last NC round with items still not conforming) waits while the ZED team's open major / critical observation holds it.
    /// </summary>
    private async Task<FinalSubmitCheck> WithRejectionHold(FinalSubmitCheck check, string zedId, string level, CancellationToken ct) =>
        check.Allowed && check.PartialRejection && await Quality.QualityObservations.RejectionHoldAsync(db, zedId, level, log, ct) is { } held
            ? check with { Allowed = false, Message = held }
            : check;

    /// <summary>
    /// The summary of the round: NC when the procedure says the submit raises non-conformities, Partial (2026-12-17) when the last NC
    /// round still has them (partial rejection, with the agency's review days on main), else QC (to the agency).
    /// </summary>
    private async Task<SubmitSummary> Summary(string zedId, string level, CertificationRecord record, FinalSubmitCheck check, CancellationToken ct)
    {
        var outcome = check.RaisesNc ? "NC" : check.PartialRejection ? "Partial" : "QC";
        var summary = await SubmitSummaries.AssessmentAsync(db, zedId, level, record.Nc, site: false, outcome, log, ct);
        return outcome == "Partial" && host.System == PortalSystem.Main
            ? summary with { ReviewDays = await Monitoring.PartialRejection.DaysForAsync(db, level, log, ct) }
            : summary;
    }

    /// <param name="Checklist">2026-11-17 (approved): the ids of the ticked items of the Admin's assessor final submit checklist (Desktop).</param>
    /// <param name="Digest">2026-12-04: the digest of the confirm step's summary; refused (409 "digest", with the new summary) when the answers changed since.</param>
    public sealed record FinalSubmitRequest(string? Remarks, IReadOnlyList<string>? Checklist = null, string? Digest = null, string? EligibleForHigherLevel = null);

    /// <summary>
    /// 2026-12-14 (the user: "Whether MSME is eligible for higher level certification, assessor will select yes and no. This
    /// information should be visible to master admin, operation admin, and assessment agency"; migration 0166).
    /// </summary>
    internal const string SaveEligibleSql =
        "UPDATE dbo.MsmeCertifications SET EligibleForHigherLevel = @Value WHERE Id = @Id";

    internal const string EligibleSql =
        "SELECT EligibleForHigherLevel FROM dbo.MsmeCertifications WITH (NOLOCK) WHERE Id = @Id";

    /// <summary>
    /// One desktop final submit at a time: SP_ASSESSMENT_DA_FINAL_SUBMIT reads and writes the status without locks, so a
    /// double click (or a retry) ran it twice: the first raised NC n, the second ran with the new NcCount, found nothing
    /// "No" in that fresh round and certified with the NC open. The record is read and checked again inside the lock
    /// (<see cref="StillSubmittable"/>), as <see cref="Monitoring.MonitoringReviewController"/> does for its decisions.
    /// </summary>
    private const string FinalSubmitLock = "desktop-final-submit";

    /// <summary>The answer to a final submit whose record moved on while it waited (a second click, a retry).</summary>
    public const string AlreadySubmitted = "This assessment has already been submitted. Please reload the page.";

    [HttpPost("final-submit")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> FinalSubmit(string zedId, string certification, FinalSubmitRequest req, CancellationToken ct)
    {
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter assessor final remarks.");
        if (remarks.Length > 2000) return this.Problem400("Remarks must be at most 2000 characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        var eligible = AssessmentInput.YesNo(req.EligibleForHigherLevel);
        if (eligible is null) return this.Problem400("Please select whether the MSME is eligible for higher level certification.");
        if (!record!.CanFinalSubmit(CurrentUser)) return Forbidden("This assessment cannot be submitted now.");
        // 2026-11-17 (approved): every item of the Admin's assessor final submit checklist (Desktop) ticked.
        var (asked, unticked) = await SubmissionChecklists.CheckAsync(HttpContext.RequestServices.GetRequiredService<IPortalSettings>(),
            SubmissionChecklists.AssessorSubmitKind, SubmissionChecklists.Desktop, req.Checklist, ct);
        if (unticked is not null) return this.Problem400(unticked);

        FinalSubmitCheck check;
        CertificationRecord? after;
        await using (await db.LockAsync(FinalSubmitLock, ct))
        {
            if (await StillSubmittable(zedId, certification, record, ct) is { } submitted) return submitted;
            // The old page sent "isNcRaised" from the browser; the procedure's own answer is used instead.
            check = await WithRejectionHold(await WithYesRemarks(await WithSources(await WithRemarks(await WithFormChecks(await Confirm(zedId, level!, ExemptionAsked(record!, level!), ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, record!, ct), zedId, level!, ct);
            if (!check.Allowed) return this.Problem400(check.Message ?? "Please complete the assessment before final submit.");
            // 2026-12-04: the answers are still the ones the confirm step summarised (else 409 "digest" with the new summary).
            if (!string.IsNullOrWhiteSpace(req.Digest)) SubmitSummaries.Check(req.Digest, await Summary(zedId, level!, record, check, ct));

            // 2026-12-25 (assessor audit): one transaction, so a failure part-way never leaves half an NC round.
            await db.InTransactionAsync(async tx =>
            {
                await tx.ExecuteProcAsync("SP_ASSESSMENT_DA_FINAL_SUBMIT", new { ZedId = zedId, CertificationType = level, AssessorRemarks = remarks }, ct);
                await tx.ExecuteSqlAsync(SaveEligibleSql, new { Value = AssessmentInput.Ansi(eligible), record.Id }, ct);
            }, ct);
            after = check.RaisesNc ? null : await AssessmentRecords.CertificationAsync(db, zedId, level!, ct);
        }
        log.LogInformation("Assessor {UserId} final-submitted {ZedId} {Certification} (NC raised: {Nc})", UserId, zedId, level, check.RaisesNc);
        await SubmissionChecklists.TryRecordAsync(db, log, zedId, level!, SubmissionChecklists.AssessorSubmitKind, SubmissionChecklists.Desktop, record.Nc,
            asked, "Desktop assessor", record.CertificationBodyUserId, ActorId, ActorName, ct);
        if (check.RaisesNc)
            await DesktopAssessmentEmails.Create(HttpContext.RequestServices)
                .SendAsync(DesktopAssessmentEmails.Kind.NcRaised, zedId, level!, null, ct);
        // 2026-12-24 (the user): the agency is mailed that the case waits for its check (a partial rejection on main has its own mail below).
        if (after is not null && (after.CertificationStatus != Monitoring.ReviewRules.DesktopRejected || host.System != PortalSystem.Main))
            await Monitoring.CaseStepEmails.Create(HttpContext.RequestServices)
                .SubmittedAsync(zedId, level!, "desktop verification", ActorName, after.CertificationStatus, ct);
        // 2026-12-17 (certification test): the last NC round with items still No is a partial rejection (7), reviewed by the agency
        // within the level's days; the agency and the unit are mailed (main), and the page says so.
        if (after?.CertificationStatus == Monitoring.ReviewRules.DesktopRejected)
        {
            // The round reviewed (before the submit): the row's NcCount becomes 6, the legacy "past the NC rounds" marker.
            var round = record.Nc;
            if (host.System != PortalSystem.Main)
                return new MessageResponse($"Assessment submitted. The NCs were not closed in NC {round}, the last NC round: the case is partially rejected and goes to the agency's review.");
            var window = Monitoring.PartialRejection.Of(DateTime.Now, await Monitoring.PartialRejection.DaysForAsync(db, level!, log, ct))!;
            await Monitoring.CaseStepEmails.Create(HttpContext.RequestServices).PartialRejectionAsync(zedId, level!, site: false, round,
                Monitoring.CaseStepEmails.PartialReason.LastRound, window, ct);
            return new MessageResponse(Remote.RemoteAssessmentController.PartialRejectionMessage(round, window));
        }
        return new MessageResponse("Assessment submitted.");
    }

    // ======================================================================== helpers

    private string RoleText => RoleId.ToString(CultureInfo.InvariantCulture);

    private string StorageRoot => Path.GetFullPath(Path.Combine(env.ContentRootPath, portal.Value.StorageRoot));

    private ObjectResult Forbidden(string message) => Problem(title: message, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// The record for a desktop-assessor change: 404 when the user may not see it, 403 when it is not the
    /// user's accepted desktop assessment or the verification is closed. 2026-12-04: with <paramref name="lease"/>, this window
    /// must hold the case's edit lease (renewed here); else 409 "lease" (<see cref="EditConflictException"/>).
    /// </summary>
    private async Task<(string? Level, CertificationRecord? Record, ActionResult? Error)> ForAssessor(string zedId, string certification, CancellationToken ct,
        bool lease = true)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return (null, null, this.Problem400("Invalid request."));
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        var user = CurrentUser;
        if (record is null || !record.CanView(user)) return (level, null, NotFound());
        if (!record.CanAssess(user)) return (level, record, Forbidden("This assessment is not open for your desktop verification."));
        if (lease) await EditLease.RequireAsync(db, Slot(record), UserId, Request, ct);
        return (level, record, null);
    }

    private static EditLease.Slot Slot(CertificationRecord record) => new(EditLease.Table.Case, record.Id);

    /// <summary>
    /// 2026-12-04: POST .../lease — takes, renews or (<c>takeover</c>) takes over this window's edit lease of the case. The page
    /// calls it when it opens and about every minute; <c>editing</c> false = another window edits, this one is read-only.
    /// </summary>
    [HttpPost("lease")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<EditLease.LeaseResponse>> Lease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        var (_, record, error) = await ForAssessor(zedId, certification, ct, lease: false);
        if (error is not null) return error;
        return await EditLease.RequestAsync(db, Slot(record!), UserId, req, ct);
    }

    /// <summary>2026-12-04: POST .../lease/release — the window closes: its lease ends now (only its own token's).</summary>
    [HttpPost("lease/release")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<IActionResult> ReleaseLease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();
        await EditLease.ReleaseAsync(db, Slot(record), req.Token, ct);
        return NoContent();
    }

    /// <summary>
    /// Inside <see cref="FinalSubmitLock"/>: the record read again is still open for this assessor's final submit, in the
    /// state (status and NC round) checked before waiting. Null when it is; otherwise 409 <see cref="AlreadySubmitted"/>,
    /// so the procedure does not run a second time.
    /// </summary>
    private async Task<ActionResult?> StillSubmittable(string zedId, string certification, CertificationRecord before, CancellationToken ct)
    {
        var (_, now, error) = await ForAssessor(zedId, certification, ct);
        if (error is null && now!.CanFinalSubmit(CurrentUser) && now.Status == before.Status && now.Nc == before.Nc) return null;
        log.LogWarning("{UserId}: desktop final submit of {ZedId} {Certification} not run, the record was submitted meanwhile", UserId, zedId, certification);
        return Problem(title: AlreadySubmitted, statusCode: StatusCodes.Status409Conflict);
    }

    /// <summary>The row exists for this ZED ID and certification, in the current NC round.</summary>
    private async Task<bool> InCurrentRound(string sql, long id, string zedId, string level, CertificationRecord record, CancellationToken ct) =>
        await AssessmentRecords.ItemAsync(db, sql, id, zedId, level, ct) is { } item && (item.NcCount ?? 0) == record.Nc;

    /// <summary>
    /// 2026-12-14 (the user: "Master admin can also remove the exemptions anytime before the start of on-site assessment. If on-site
    /// assessment is started, means opening meeting conducted, then master admin cannot change this"): the case is open (desktop
    /// statuses 1-6, site scheduled 8 or parameters distributed 9; not rejected) and the unit's opening meeting is not recorded.
    /// </summary>
    private async Task<bool> BeforeOpeningMeetingAsync(string zedId, string level, int status, CancellationToken ct) =>
        status is >= 1 and <= 9 and not 7 &&
        (await db.QuerySqlAsync<int>(OpeningMeetingSql, new { ZedId = AssessmentInput.Ansi(zedId), Level = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault() == 0;

    internal const string OpeningMeetingSql =
        "SELECT COUNT(*) FROM dbo.Meetings WITH (NOLOCK) WHERE ZedId = @ZedId AND CertificationType = @Level AND MeetingType = 'Open Meeting'";

    private async Task<FinalSubmitCheck> Confirm(string zedId, string level, bool exemptionAsked, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT", new { ZedId = zedId, CertificationType = level }, ct);
        var row = sets[0].FirstOrDefault();
        var allowed = row is not null && row.Text("AllowFinalSubmit") == "1";
        var message = row?.Text("ErrorMessage") is { Length: > 0 } m ? m : null;
        // 2026-12-15 (migration 0180): the legacy procedure wants every parameter with a "Validation required" evidence answered
        // Exempted Yes / No, its last check (every earlier one passed). A desktop-only flow offers no exemption (nothing after the
        // desktop to exempt from, 2026-12-03), so there it does not hold the submit.
        if (!allowed && !exemptionAsked && message is not null && message.Contains("one or more Exemptions", StringComparison.OrdinalIgnoreCase))
            (allowed, message) = (true, null);
        // With NcCount >= the level's rounds the procedure returns an extra "0" set before the real answer (the last set): 2026-12-17,
        // that round is the last one, and its real answer sends the case to partial rejection, not to the unit.
        var lastRound = sets.Count > 2;
        return new FinalSubmitCheck(allowed, allowed ? null : message ?? "Please complete the assessment before final submit.", sets[1].FirstOrDefault()?.Text("RaisedForNc") == "1")
        {
            LastRound = lastRound,
            PartialRejection = lastRound && sets[^1].FirstOrDefault()?.Text("RaisedForNc") == "1",
        };
    }

    /// <summary>The case's flow has a step after the desktop, so its parameters are answered Exempted Yes / No (2026-12-03).</summary>
    private bool ExemptionAsked(CertificationRecord record, string level) =>
        !record.DesktopOnlyOn(host.System);

    private static string? Validation(ValidationRequest req, out string? verified, out string? remarks)
    {
        verified = AssessmentInput.YesNo(req.IsVerified);
        remarks = AssessmentInput.Text(req.Remarks);
        if (verified is null) return "Please select the conformance.";
        if (verified == "No" && remarks is null) return "Please enter remarks.";
        if (remarks?.Length > 1000) return "Remarks must be at most 1000 characters.";
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return unsaved;
        return null;
    }

    private static List<Dictionary<string, object?>> Products(
        IEnumerable<IDictionary<string, object?>> rows, string zedId, string level, bool moved, PortalSystem system) =>
        rows.Select(p =>
        {
            var d = Pick(p, ProductFields);
            var description = p.Text("ProductDescriptionPhoto");
            var kind = description.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf"
                : description.Contains(".jpg", StringComparison.OrdinalIgnoreCase) || description.Contains(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                  description.Contains(".png", StringComparison.OrdinalIgnoreCase) ? "image" : null;
            d["PhotoUrl"] = DaFiles.AppUpload(zedId, level, moved, "BasicInfo", p.Text("ProductPhoto"), system);
            d["DescriptionUrl"] = kind is null ? null : DaFiles.AppUpload(zedId, level, moved, "BasicInfo", description, system);
            d["DescriptionKind"] = kind;
            d["ProductOpened"] = p.Text("ProductOpenedTime").Length > 0;
            d["DescriptionOpened"] = p.Text("ProductDescOpenedTime").Length > 0;
            return d;
        }).ToList();

    private static List<Dictionary<string, object?>> Evidences(
        IEnumerable<IDictionary<string, object?>> rows, string zedId, string level, bool moved, PortalSystem system) =>
        rows.Select(e =>
        {
            var d = Pick(e, EvidenceFields);
            d["Opened"] = e.Text("DocumentOpenedTime").Length > 0;
            d["FileUrl"] = e.Text("SyncedDate").Length > 0 && e.Text("EvidenceId") is { Length: > 0 } eid
                ? DaFiles.AppUpload(zedId, level, moved, "Evidences", eid + ".pdf", system)
                : null;
            return d;
        }).ToList();

    private static List<string> Screenshots(
        IEnumerable<IDictionary<string, object?>> rows, Dictionary<string, object?> evidence, string zedId, string level, PortalSystem system)
    {
        var id = Convert.ToString(evidence["Id"], CultureInfo.InvariantCulture);
        string Code(string column) => Convert.ToString(evidence[column], CultureInfo.InvariantCulture) ?? "";
        var (s, r, e) = (Code("SectionCode"), Code("RequirementCode"), Code("EvidenceCode"));
        if (string.IsNullOrEmpty(id) || !EvidenceUploads.IsCode(s) || !EvidenceUploads.IsCode(r) || !EvidenceUploads.IsCode(e)) return [];
        return rows.Where(x => x.Text("RefEvidenceId") == id && x.Text("FileName").Length > 0 && !x.Text("FileName").Contains('/'))
            .Select(x => DaFiles.Url(zedId, level, DaFiles.ScreenshotFolder(zedId, level, s, r, e, system) + "/" + x.Text("FileName").Trim(), system))
            .OfType<string>()
            .ToList();
    }

    private static List<Dictionary<string, object?>> Photos(
        IEnumerable<IDictionary<string, object?>> rows, string zedId, string level, bool moved, PortalSystem system) =>
        rows.Select(p =>
        {
            var d = Pick(p, PhotoFields);
            var type = p.Text("PhotoType");
            d["Url"] = type is "Selfie" or "SiteExteriorPhotos" && p.Text("PhotoId") is { Length: > 0 } photoId
                ? DaFiles.AppUpload(zedId, level, moved, type, photoId + ".jpg", system)
                : null;
            return d;
        }).ToList();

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
        _ => value,
    };
}
