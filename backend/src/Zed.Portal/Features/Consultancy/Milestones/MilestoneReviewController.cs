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
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// The handholding milestone page of ZEDCS_CONSULTANCY and the decisions on it. Port of Assessment/SaDetails (reads
/// SP_ASSESSMENT_DA_DETAILS / SP_ASSESSMENT_SA_DETAILS with the milestone), Assessment/UpdateColumnData and InsertBullet
/// (the consultant's and the CO's edits), Remote/ConfirmFinalSubmit and Remote/FinalSubmit (consultant and co-consultant
/// final submit, SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT / SP_ASSESSMENT_RA_FINAL_SUBMIT with @UserId), and the CO's
/// Monitoring/RaFinalSubmit, SendBackToAssessor and RejectFinalSubmit (CONSULTANCY-ANALYSIS 1.2 steps 5–6).
/// <para>
/// The old actions had no filter at all (UpdateColumnData: SQL injection into any table, #86; Monitoring decisions:
/// #87; the procedures check no state, #84; co-consultants were matched with LIKE, #93). Here: the unit's lead
/// consultant, co-consultants (exact ids in AllotedCoAssessors) and CO act, the master admin, super admin and ministry
/// only read; every write is checked against the unit, its current milestone, the user and the status; edits go
/// through allow-listed, parameterised statements (<see cref="MilestoneFields"/>).
/// </para>
/// <para>
/// 2026-12-04 (one case open in several windows; <see cref="EditConflicts"/>): every edit and decision needs the window's edit
/// lease (<see cref="Lease"/>; a co-consultant's own lease on its allotment row, <see cref="MilestoneContext.LeaseSlot"/>), the
/// checkpoint and plan-field saves send the versions of the details and the submits the digest of their confirm step's summary.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Consultancy)]
[Route("api/consultancy/milestones/{zedId}/{certification}")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor, UserRole.SuperAdmin, UserRole.Ministry)]
[EditConflicts]
public sealed class MilestoneReviewController(
    ISqlExecutor db,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    IConfiguration config,
    ILogger<MilestoneReviewController> log) : StaffApiController
{
    private const int MaxRemarks = 2000;
    /// <summary>The "add more" placeholder rows of SP_ASSESSMENT_SA_DETAILS set 18.</summary>
    private const long PlaceholderBulletId = 999999999;

    /// <summary>One decision at a time: the procedures read and write the status without locks.</summary>
    private const string DecisionLock = "milestone-decision";
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();
    private static readonly string[] Levels = [.. Zed.Core.Data.LevelRegistry.Handholding];

    // ------------------------------------------------------------------ columns shown

    private static readonly string[] MilestoneRowFields =
    [
        "NcCount", "CertificationStatus", "CertificationStatusDate", "ZedId", "Certification", "EnterpriseName", "PUnitName", "UdyogAadharNo",
        "PlantAddress", "CertificationBodyUserId", "AgencyName", "SiteAssessorId", "SiteAssessorName", "CoAssessorId", "CoAssessorName", "TechExpert", "TechExpertName",
        "BdsFromDate", "BdsToDate", "HapFromDate", "HapToDate", "ModeOfAssessment", "LastestCertification", "SendBackStatus", "SaAssessorRemarks",
    ];

    private static readonly string[] SectionFields = ["Id", "SectionCode", "SectionName", "SectionsOrder", "iButton", "IsAssessmentExcempted", "NcCount"];

    private static readonly string[] RequirementFields =
    [
        "Id", "SectionCode", "RequirementCode", "RequirementId", "QuestionName", "RequirementName", "SaConformance", "SaAssessorRemarks", "SaUpdatedDate",
        "EstimatedTimeInDays", "Intervention", "BaselineRemarks", "BaselineDate", "InterventionRemarks", "InterventionDate",
        "HActionPlanRemarks", "HActionPlanDate", "IntConformance",
        "IsProposedActivityCompleted", "ProgressReviewRemarks", "ProgressReviewDate",
        "IsProposedActivityCompleted2", "ProgressReviewRemarks2", "ProgressReviewDate2",
    ];

    private static readonly string[] OptionFields = ["SectionCode", "RequirementCode", "OptionCode", "OptionName"];
    private static readonly string[] SubOptionFields = ["SectionCode", "RequirementCode", "OptionCode", "SubOptionCode", "SubOptionName"];
    private static readonly string[] AllotmentFields = ["SectionCode", "AllotedAssessorId", "AllotedAssessorName", "NcCount", "AssessorRank"];
    private static readonly string[] TrainingFields = ["Id", "TrainingType", "TrainingTopic", "TrainingDate", "TrainingTime", "Remarks", "NcCount", "AssessorId", "AssessorRank", "CreatedDate"];

    /// <summary>ConsultancyBasicInformation, one row per milestone ("Basic Information" tab).</summary>
    private static readonly string[] BasicInfoFields =
    [
        "NcCount",
        "NumOfAccedents", "NumOfNearMisses", "ManHoursLast", "LosttimeInjuryfreqRate",
        "NumOfDeliveries", "NumOfDeliveriesOntimeFull",
        "MeanTimeToRepair", "MeanTimeBetweenFailure",
        "ElectriUnit", "ElectriTotConsumpPer", "SolarUnit", "SolarTotConsumpPer", "WindUnit", "WindTotConsumpPer",
        "FossilUnit", "FossilTotConsumpPer", "GasUnit", "GasTotConsumpPer", "OthersUnit", "OthersTotConsumpPer",
        "TotalCost", "EnergyMgmtMeasuresTaken",
        "Cox", "Nox", "Sox", "SuspPertiMaterial", "TotSuspenSolid", "BioChemOxyDemand",
        "SolidWaste", "PlasticWaste", "Ewaste", "hazardWaste", "NoiseLevel", "EnviMgmtMeasuresTaken",
        "EmpEngagedInActivities", "NumOfSuggestions", "HrmMeasuresTaken",
        "Defects", "ReWork", "CustRejections", "NumOfCustComplaints", "NumOfComplaintsResolved", "CustSatisLevel", "CostOfPoorQuality",
        "Water", "Minarals", "Wood", "NrmOthers", "WaterRecycling", "Waterreuse", "RainWaterHarvest", "NumofTreesPlanted", "NrmMeasuresTaken",
        "TurnOver", "GrossProfit",
    ];

    // ------------------------------------------------------------------ response

    /// <summary>A photo; <c>AssessorId</c>: the consultant who took it (handholding training photos are shown per consultant).</summary>
    public sealed record Photo(long? Id, string? Name, string? Url, string? CreatedDate, int? NcCount, string? AssessorId)
    {
        /// <summary>2026-12-01: where the photo was taken (site tour photos; the app's coordinates).</summary>
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }

        /// <summary>2026-12-01: when the photo was taken (the app's time stamp, else when it arrived; site tour photos).</summary>
        public string? TakenAt { get; init; }

        /// <summary>2026-12-01: the consultant who took it, by name (site tour photos).</summary>
        public string? AssessorName { get; init; }

        /// <summary>2026-12-30: an outside picture the app let through without confirming it as real (OutsidePictures).</summary>
        public bool NotConfirmed { get; init; }
    }

    /// <summary>
    /// 2026-12-01 (approved): a site tour section of the unit (Admin → Site Tour Sections of the Consultancy system, the unit's
    /// level and NIC sector) in the Admin's order: what to capture, the photos needed, who it is asked of and the ids of the
    /// site tour photos filed under it (every milestone's; each photo carries its milestone, <see cref="Photo.NcCount"/>).
    /// </summary>
    public sealed record TourSection(string Id, int Number, string Title, string? Hint, int Min, int Max,
        IReadOnlyList<string> Levels, IReadOnlyList<string> NicSectors, IReadOnlyList<long> PhotoIds);

    /// <summary>An opening or closing meeting; <c>Editable</c>: the user may change its remarks ("Edit Remarks").</summary>
    /// <remarks>2026-12-14 (approved meeting redesign): when it was held and where (Meetings.CreatedDate, Latitude, Longitude).</remarks>
    public sealed record Meeting(long? Id, int? NcCount, string? Comments, IReadOnlyList<Photo> Photos, IReadOnlyList<Dictionary<string, object?>> Participants, bool Editable,
        string? HeldOn = null, string? Latitude = null, string? Longitude = null);

    public sealed record Bullet(long Id, string? RequirementId, string? ReqType, string? Text, int? NcCount, bool Editable);

    public sealed record CoConsultant(string UserId, bool Submitted, string? SubmittedOn);

    public sealed record Permissions(
        bool CanEdit,
        IReadOnlyList<string> EditableFields,
        bool CanEditBullets,
        bool CanConsultantFinalSubmit,
        bool CanCoFinalSubmit,
        bool CanSendBack,
        bool CanEditFinalComments);

    public sealed record MilestoneDetails(
        string ZedId,
        string Certification,
        int Milestone,
        int Status,
        string Party,
        string Role,
        IReadOnlyList<Dictionary<string, object?>> Milestones,
        IReadOnlyList<CoConsultant> CoConsultants,
        IReadOnlyList<Dictionary<string, object?>> Allotments,
        IReadOnlyList<Dictionary<string, object?>> Sections,
        IReadOnlyList<Dictionary<string, object?>> Requirements,
        IReadOnlyList<Dictionary<string, object?>> Options,
        IReadOnlyList<Dictionary<string, object?>> SubOptions,
        IReadOnlyList<Bullet> Bullets,
        IReadOnlyList<Dictionary<string, object?>> ZedTrainings,
        IReadOnlyList<Photo> ZedTrainingPhotos,
        IReadOnlyList<Dictionary<string, object?>> HandholdingTrainings,
        IReadOnlyList<Photo> HandholdingTrainingPhotos,
        IReadOnlyList<Dictionary<string, object?>> BasicInformation,
        IReadOnlyList<Meeting> OpenMeetings,
        IReadOnlyList<Meeting> CloseMeetings,
        IReadOnlyList<Photo> SiteExterior,
        IReadOnlyList<Photo> SiteTour,
        IReadOnlyList<Photo> Selfies,
        IReadOnlyList<Dictionary<string, object?>> Attendance,
        IReadOnlyList<Dictionary<string, object?>> AttendanceConsultants,
        IReadOnlyList<Dictionary<string, object?>> Locations,
        Dictionary<string, object?>? ZedLocation,
        Permissions Permissions)
    {
        /// <summary>The checkpoints of the plan rows, by MsmeRequirements.Id, with the baseline and review answers (migration 0039).</summary>
        public IReadOnlyList<CheckpointAnswers.Checkpoint> Checkpoints { get; init; } = [];

        /// <summary>The answer the user gives in this milestone: "Baseline", "Review1", "Review2", or null (none, or read-only).</summary>
        public string? CheckpointStage { get; init; }

        /// <summary>2026-11-16: the CO's remark while the milestone is back with the consultants (<see cref="MilestoneSendBack"/>).</summary>
        public MilestoneSendBack.Info? SentBack { get; init; }

        /// <summary>2026-12-16: the unit's rejection (reasons, remark) while the milestone is reworked (<see cref="MilestoneApplicantRejection"/>).</summary>
        public MilestoneApplicantRejection.Info? ApplicantRejection { get; init; }

        /// <summary>2026-12-01: the unit's site tour sections with their photos (the Site tour tab; milestones 1 and 3 have the tour).</summary>
        public IReadOnlyList<TourSection> SiteTourSections { get; init; } = [];

        /// <summary>
        /// 2026-12-23: the Basic Information form as this case was paid with it: which sections are on, the names the Admin gave them
        /// and the Admin's own fields with their answers (<see cref="HandholdingBasicForm"/>); empty for a co-consultant.
        /// </summary>
        public IReadOnlyList<HandholdingBasicForm.Section> BasicForm { get; init; } = [];

        /// <summary>2026-12-01: milestone 3's owner video byte (the Owner video bytes tab), or null while nothing has been sent.</summary>
        public MilestoneOwnerVideo.Info? OwnerVideo { get; init; }

        /// <summary>
        /// 2026-12-04 (migration 0135): the ZED Consultant app's answers of <see cref="CheckpointStage"/> by checkpoint (MsmeOptions.Id):
        /// the page cannot raise an app Partial / No to Yes (<see cref="HandholdingAppAnswers"/>). Empty when nothing is answered now.
        /// </summary>
        public IReadOnlyDictionary<long, string> AppAnswers { get; init; } = new Dictionary<long, string>();

        /// <summary>2026-12-04 (the user): the lead's final submit waits for these co-consultants' web final submit (names, else ids).</summary>
        public IReadOnlyList<string> PendingCoConsultants { get; init; } = [];

        /// <summary>
        /// 2026-12-04: for a user who may edit, the version of each plan row ("R{id}") and checkpoint ("C{id}")
        /// (<see cref="AnswerVersions"/>), sent back with a save.
        /// </summary>
        public IReadOnlyDictionary<string, string> Versions { get; init; } = new Dictionary<string, string>();
    }

    /// <param name="Version">2026-12-04: the plan row's version the page shows.</param>
    public sealed record FieldRequest(string? Field, string? Value, string? Version = null);

    public sealed record BulletRequest(long RequirementId, string? ReqType, string? Text);

    public sealed record TextRequest(string? Text);

    public sealed record RemarksRequest(string? Remarks);

    /// <param name="Checklist">2026-11-17 (approved): the ids of the ticked items of the Admin's consultant final submit checklist.</param>
    /// <param name="Digest">2026-12-04: the digest of the confirm step's summary (<see cref="CheckResponse.Summary"/>).</param>
    public sealed record ConsultantSubmitRequest(string? Remarks, IReadOnlyList<string>? Checklist = null, string? Digest = null);

    /// <param name="Checklist">2026-11-17 (approved): the ids of the ticked items of the consultant organisation quality-check
    /// checklist (it replaced the fixed confirmation box; the box is asked only while the checklist has no item).</param>
    /// <param name="Digest">2026-12-04: the digest of the confirm step's summary (<see cref="CoSummary"/>).</param>
    public sealed record CoFinalSubmitRequest(bool Confirmed, IReadOnlyList<string>? Checklist = null, string? Digest = null);

    private IPortalSettings Settings => HttpContext.RequestServices.GetRequiredService<IPortalSettings>();

    public sealed record CheckResponse(bool Allowed, string Message)
    {
        /// <summary>2026-12-04: every item still missing (<see cref="MilestoneCompleteness"/>, and the procedure's refusal), one per line.</summary>
        public IReadOnlyList<string> Missing { get; init; } = [];

        /// <summary>2026-12-04: what the submit sends (the plan rows' checkpoint answers) and the digest, shown by the confirm step.</summary>
        public SubmitSummary? Summary { get; init; }
    }

    // ================================================================== page

    [HttpGet]
    public async Task<ActionResult<MilestoneDetails>> Get(string zedId, string certification, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return error;
        var (z, level) = (ctx!.ZedId, ctx.Level);

        var role = RoleId.ToString(CultureInfo.InvariantCulture);
        var daTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS",
            new { UserId, RoleId = role, ZedId = z, Certification = level, Milestone = ctx.Milestone }, ct);
        var saTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS",
            new { UserId, RoleId = role, ZedId = z, Certification = level, MileStone = ctx.Milestone }, ct);
        var ownTask = OwnSectionsAsync(ctx, ct);
        await Task.WhenAll(daTask, saTask, ownTask);
        var (da, sa, own) = (daTask.Result, saTask.Result, ownTask.Result);
        // The procedures answer with ZED ID '000' when they do not show the record to this user.
        if (da[0].FirstOrDefault() is not { } first || !MilestoneContext.Same(first.Text("ZedId"), z)) return NotFound();

        var fields = ctx.CanEdit
            ? MilestoneFields.Requirements.Values.Where(f => f.Milestone == ctx.Milestone).Select(f => f.Column).ToList()
            : [];
        bool RequirementEditable(IDictionary<string, object?> r) => ctx.CanEdit && CanTouchSection(ctx, own, r.Text("SectionCode"));

        // 2026-12-04 (the user: "Co-consultant can see only his parameter and assessment in his web login, while the lead assessor
        // can see both"): a co-consultant gets the parameters allotted to it at this milestone and its own work only (its
        // attendance, photos, trainings); the lead, the CO and the viewers get everything.
        var co = ctx.Party == MilestoneParty.CoConsultant;
        bool OwnSection(IDictionary<string, object?> r) => !co || CanTouchSection(ctx, own, r.Text("SectionCode"));
        bool Mine(IDictionary<string, object?> r) => !co || MilestoneContext.Same(r.Text("AssessorId"), UserId);
        var ownRequirementIds = da[4].Where(OwnSection).Select(r => r.Text("Id").Trim()).ToHashSet(StringComparer.Ordinal);

        var reqPhotos = sa[7];
        var videos = await RequirementVideos.LoadAsync(db, Master, level, log, ct);
        // 2026-12-03 (migration 0126): the number each parameter is shown as (the Consultancy questionnaire's own Shown as).
        var numbers = await ParameterNumbers.LoadAsync(db, Master, level, log, ct);
        var requirements = numbers.Numbered(da[4].Where(OwnSection).Select(r =>
        {
            var d = Pick(r, RequirementFields);
            d["VideoUrl"] = videos.For(r.Text("SectionCode"), r.Text("RequirementCode"));
            d["Editable"] = RequirementEditable(r);
            d["Photos"] = Photos(reqPhotos.Where(p => SameText(p, "RequirementId", r, "RequirementId")), z, level, "src", "Photo");
            return d;
        }));

        var editableRequirementIds = da[4].Where(RequirementEditable).Select(r => r.Text("Id")).ToHashSet(StringComparer.Ordinal);
        var bulletsEditable = ctx.CanEdit && ctx.Milestone == MilestoneFields.BulletMilestone;
        var bullets = sa[18]
            .Where(b => Long(b, "Id") is { } id && id != PlaceholderBulletId && (!co || ownRequirementIds.Contains(b.Text("RequirementId").Trim())))
            .Select(b => new Bullet(Long(b, "Id")!.Value, Str(b, "RequirementId"), Str(b, "ReqType"), Str(b, "BulletPoints"), Int(b, "NcCount"),
                bulletsEditable && Int(b, "NcCount") == MilestoneFields.BulletMilestone && editableRequirementIds.Contains(b.Text("RequirementId").Trim())))
            .ToList();

        var trainingEditable = TrainingEditor(ctx);
        List<Dictionary<string, object?>> Trainings(IEnumerable<IDictionary<string, object?>> rows) => rows.Select(t =>
        {
            var d = Pick(t, TrainingFields);
            d["Editable"] = trainingEditable && Int(t, "NcCount") == ctx.Milestone;
            return d;
        }).ToList();

        // 2026-11-21 (UI audit): the punches paired here (each punch-out with the latest punch-in before it), not the procedure's
        // n-th punch-in with n-th punch-out (MilestoneAttendance); the headings carry the consultants' names.
        // 2026-12-04: the Admin and the Master Admin also see the selfies' face check and the registered photos.
        var faces = Staff.Users.FacePhotos.Reviews(CurrentUser.RoleId);
        var punches = (await MilestoneAttendance.ReadAsync(db, z, level, log, ct)).Where(p => !co || MilestoneContext.Same(p.ConsultantId, UserId)).ToList();
        var attendance = MilestoneAttendance.Build(punches,
            photoId => MilestoneFiles.Url(z, level, $"{MilestoneFiles.AttendanceFolder}/{z}/{level}/{photoId}.jpg"), faces, ClosingTimes(sa[3]));
        var attendanceConsultants = Pick(da[21].Where(r => !co || MilestoneContext.Same(r.Text("ConsultantId"), UserId)), ["ConsultantId", "AssessorType"]);
        foreach (var id in attendance.Select(a => a["ConsultantId"]?.ToString()).Distinct(StringComparer.OrdinalIgnoreCase))
            if (id is { Length: > 0 } && !attendanceConsultants.Any(c => string.Equals(c["ConsultantId"]?.ToString()?.Trim(), id, StringComparison.OrdinalIgnoreCase)))
                attendanceConsultants.Add(new() { ["ConsultantId"] = id, ["AssessorType"] = "Consultant" });
        attendanceConsultants = await MilestoneAttendance.WithNamesAsync(db, attendanceConsultants, log, ct);
        if (faces) await Staff.Users.FacePhotos.AttachAsync(db, attendanceConsultants, log, ct);

        var checkpoints = (await CheckpointAnswers.LoadAsync(db, z, level, null, Master, log, ct))
            .Where(c => !co || ownRequirementIds.Contains(c.RequirementId.ToString(CultureInfo.InvariantCulture))).ToList();
        // 2026-12-15 (migration 0181): the items the consultant app marked completed at each progress review.
        var reviewDone = await HandholdingCheckpoints.LoadReviewDoneAsync(db, z, level, log, ct);
        if (reviewDone.Count > 0)
            checkpoints = checkpoints.Select(c => reviewDone.TryGetValue(c.Id, out var d)
                ? c with { Review1Done = c.Review1 is null ? null : d.Review1, Review2Done = c.Review2 is null ? null : d.Review2 } : c).ToList();
        var siteTour = await TourPhotosAsync(sa[6].Where(Mine).ToList(), z, level, ct);
        // 2026-12-14 (the user: "Assessment agency can only amend comments. Not the conformance"): the CO reviews the consultants'
        // checkpoint answers and does not answer them (Checkpoints refuses it).
        // 2026-12-14 (the user): milestones 2 and 3 are answered in the consultant app (2026-12-15: per checkpoint again, with the
        // actionable items), not on the page (HandholdingCheckpoints.AnswersCheckpoints): only the baseline is answered on the page.
        var answerStage = ctx.CanEdit && ctx.Party != MilestoneParty.Co && StageOf(ctx.Milestone) is { } st && HandholdingCheckpoints.AnswersCheckpoints(st) ? st : (CheckpointAnswers.Stage?)null;
        var tourSections = await Zed.Core.Assessment.SiteTourSections.UnitAsync(Settings, db, z, level, ct);
        var tourGroups = Zed.Core.Assessment.SiteTourSections.Groups(tourSections, siteTour.Where(p => p.Id is not null).Select(p => (p.Id!.Value, p.Name)));
        // 2026-12-17 (the user: "Fix this"): "Existing Level of Certification" is the unit's certificate when this round started,
        // as on the reports (HandholdingExistingLevel); ZED_CONSULTANT's LastestCertification is written once and goes stale.
        var milestoneRows = Pick(da[0], MilestoneRowFields);
        if (milestoneRows.Count > 0 && await Documents.HandholdingExistingLevel.ReadAsync(db, z, level, log, ct) is { } startedAt)
            foreach (var row in milestoneRows) row["LastestCertification"] = startedAt;
        var siteExterior = await WithOutsideMarksAsync(Placed(sa[0].Where(Mine).ToList(), z, level), z, level, ct);
        var permissions = new Permissions(
            ctx.CanEdit, fields, bulletsEditable,
            ctx.CanConsultantFinalSubmit, ctx.CoCanReview, ctx.CoCanReview, ctx.CoCanReview);

        return new MilestoneDetails(
            z, level, ctx.Milestone, ctx.Status, ctx.Party.ToString(), CurrentUser.RoleName,
            milestoneRows,
            ctx.CoConsultants.Where(c => !string.IsNullOrWhiteSpace(c.CoAssessorId) && (!co || MilestoneContext.Same(c.CoAssessorId, UserId)))
                .Select(c => new CoConsultant(c.CoAssessorId!.Trim(), c.WebFinalSubmitStatus == 1, Display(c.WebFinalSubmitDate)?.ToString())).ToList(),
            Staff.SiteReview.SectionAllotment.Clean(Pick(sa[19].Where(OwnSection), AllotmentFields)),   // 2026-12-03: no "Exempted" for not allotted
            numbers.Numbered(Pick(da[3].Where(OwnSection), SectionFields)),
            requirements,
            numbers.Numbered(Pick(da[5].Where(OwnSection), OptionFields)),
            numbers.Numbered(Pick(da[6].Where(OwnSection), SubOptionFields)),
            bullets,
            Trainings(sa[13].Where(Mine)),
            Placed(sa[14].Where(Mine).ToList(), z, level),
            Trainings(sa[15].Where(Mine)),
            Placed(sa[16].Where(Mine).ToList(), z, level),
            co ? [] : Pick(sa[17], BasicInfoFields),   // the lead's (the unit's figures)
            // The meetings are the lead's (their AssessorId); a co-consultant's own final submit is not among them.
            Meetings(sa[1].Where(Mine), sa[2], sa[5], z, level, MeetingEditor(ctx, OpenMeeting) ? ctx.Milestone : null),
            Meetings(sa[3].Where(Mine), sa[4], sa[8], z, level, MeetingEditor(ctx, CloseMeeting) ? ctx.Milestone : null),
            siteExterior,
            siteTour,
            Photos(sa[12].Where(Mine), z, level, "PhotoPath", "src"),
            attendance,
            attendanceConsultants,
            // The overview's locations: the consultants' per milestone (set 9) and the unit's ZED certification (set 22).
            // 2026-12-30 (the user): the consultant's site exterior picture is the milestone's place, and the unit's own the unit's.
            da[9].Select(l => sa[0].FirstOrDefault(p => SameText(p, "NcCount", l, "NcCount") && p.Text("name").Contains("Exterior", StringComparison.OrdinalIgnoreCase)
                    && UnitLocation.Coordinate(p.Text("Latitude")) && UnitLocation.Coordinate(p.Text("Longitude"))) is { } exterior
                ? new Dictionary<string, object?> { ["SaLatitude"] = Str(exterior, "Latitude"), ["SaLongitude"] = Str(exterior, "Longitude") }
                : Pick(l, ["SaLatitude", "SaLongitude"])).ToList(),
            da[22].FirstOrDefault() is { } zedLocation ? Pick(zedLocation, ["ZedLatitude", "ZedLongitude", "ZedSaLatitude", "ZedSaLongitude"]) : null,
            permissions)
        {
            Checkpoints = checkpoints,
            CheckpointStage = answerStage?.ToString(),
            SentBack = await MilestoneSendBack.ReadAsync(db, ctx.Record.Id, log, ct),
            ApplicantRejection = await MilestoneApplicantRejection.ReadAsync(db, ctx.Record.Id, log, ct),
            SiteTourSections = tourSections.Zip(tourGroups, (s, g) =>
                new TourSection(s.Id, g.Number, s.Title, s.Hint, s.Min, s.Max, s.Levels, s.NicSectors, g.PhotoIds)).ToList(),
            BasicForm = co ? [] : await HandholdingBasicForm.ReadAsync(db, z, level, log, ct),
            OwnerVideo = co ? null : await MilestoneOwnerVideo.ReadAsync(db, z, level, log, ct),
            // 2026-12-04 (the user: "In consultant web login"): the consultants only; the CO's review is not limited.
            AppAnswers = answerStage is { } s && ctx.Party != MilestoneParty.Co
                ? (await HandholdingAppAnswers.LoadAsync(db, z, level, s, log, ct)).Where(a => checkpoints.Any(c => c.Id == a.Key)).ToDictionary(a => a.Key, a => a.Value)
                : new Dictionary<long, string>(),
            PendingCoConsultants = ctx.Party == MilestoneParty.Lead && ctx.CanConsultantFinalSubmit ? await PendingCoConsultantsAsync(ctx, ct) : [],
            Versions = ctx.CanEdit ? await AnswerVersions.ReadAsync(db, z, level, true, ct) : new Dictionary<string, string>(),
        };
    }

    /// <summary>
    /// 2026-12-01: the site tour photos (SP_ASSESSMENT_SA_DETAILS set 6, every milestone's) with where and when each was taken
    /// and the consultant's name (a name that cannot be read is left out).
    /// </summary>
    private async Task<List<Photo>> TourPhotosAsync(IReadOnlyList<IDictionary<string, object?>> rows, string zedId, string level, CancellationToken ct)
    {
        var photos = Photos(rows, zedId, level, "src", "PhotoPath");
        var ids = photos.Select(p => p.AssessorId?.Trim()).Where(i => !string.IsNullOrEmpty(i)).Select(i => new Dictionary<string, object?> { ["ConsultantId"] = i })
            .DistinctBy(d => d["ConsultantId"]?.ToString(), StringComparer.OrdinalIgnoreCase).ToList();
        var names = (await MilestoneAttendance.WithNamesAsync(db, ids, log, ct))
            .Where(d => d.GetValueOrDefault("AssessorName") is string)
            .ToDictionary(d => d["ConsultantId"]!.ToString()!, d => (string?)d["AssessorName"], StringComparer.OrdinalIgnoreCase);
        return photos.Select((p, i) => p with
        {
            Latitude = NullIfBlank(Str(rows[i], "Latitude")),
            Longitude = NullIfBlank(Str(rows[i], "Longitude")),
            TakenAt = NullIfBlank(Str(rows[i], "TimeStamp")) ?? p.CreatedDate,
            AssessorName = p.AssessorId?.Trim() is { Length: > 0 } id ? names.GetValueOrDefault(id) : null,
        }).ToList();
    }

    /// <summary>
    /// 2026-12-15 (the user: "show lat long for captured picture", "Location is there on picture, then why it is showing location
    /// not recorded?"): the basic information's site exterior / interior photos and the training photos with where and when the
    /// app took them (the rows' Latitude, Longitude and TimeStamp; left empty where a set has none).
    /// </summary>
    internal static List<Photo> Placed(IReadOnlyList<IDictionary<string, object?>> rows, string zedId, string level) =>
        Photos(rows, zedId, level, "src");

    /// <summary>2026-12-30: "Not confirmed as real" on the outside pictures the app let through (migration 0318); without it when it cannot be read.</summary>
    private async Task<List<Photo>> WithOutsideMarksAsync(List<Photo> photos, string zedId, string level, CancellationToken ct)
    {
        if (photos.Count == 0) return photos;
        try
        {
            var marked = await Zed.Core.Assessment.OutsidePictures.MarkedAsync(db, zedId, level, ct);
            return marked.Count == 0 ? photos : photos.Select(p => p.Id is { } id && marked.Contains(id) ? p with { NotConfirmed = true } : p).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Marks of the outside pictures of {ZedId} {Level} not readable", zedId, level);
            return photos;
        }
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Handholding reads main's questionnaire (the payment copies ZEDCS_V2_LIVE's parameters).</summary>
    private const string Master = HandholdingCheckpoints.Master;

    /// <summary>Milestone 1 answers the baseline, milestones 2 and 3 the progress reviews.</summary>
    internal static CheckpointAnswers.Stage? StageOf(int milestone) => HandholdingCheckpoints.StageOf(milestone);

    internal const string PhotoCountSql = HandholdingCheckpoints.PhotoCountSql;

    internal const string ActionPlanSql = HandholdingCheckpoints.ActionPlanSql;

    /// <summary>
    /// Yes / Partial / No for each checkpoint of a parameter's requirement (migration 0039): the baseline in milestone 1, whose
    /// No / Partial actions are added to the requirement's Handholding Action Plan (once; they stay editable there), and the
    /// progress reviews in milestones 2 and 3. A Yes on a checkpoint with mandatory evidence needs a photo on the requirement.
    /// </summary>
    [HttpPost("requirements/{id:long}/checkpoints")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<SavedResponse>> Checkpoints(string zedId, string certification, long id, CheckpointAnswers.SaveRequest req, CancellationToken ct)
    {
        var (ctx, error) = await ForEdit(zedId, certification, ct);
        if (error is not null) return error;
        // 2026-12-14 (the user): the conformance is the consultant's (the assessor's); the CO amends only its comments.
        if (ctx!.Party == MilestoneParty.Co) return Forbidden("Only the consultant answers the checkpoints. You can edit the remarks.");
        if (StageOf(ctx.Milestone) is not { } stage) return Forbidden("The checkpoints are answered in milestones 1 to 3.");
        if (!HandholdingCheckpoints.AnswersCheckpoints(stage)) return Forbidden(HandholdingCheckpoints.ReviewAnswersRequirement);
        var row = await Item(MilestoneFields.RequirementSql, id, ctx, ct);
        if (row is null || row.NcCount != 1) return NotFound();
        if (!CanTouchSection(ctx, await OwnSectionsAsync(ctx, ct), row.SectionCode)) return Forbidden("This parameter is not allotted to you.");

        if (CheckpointAnswers.TypedProblem(req.Answers) is { } unsaved) return this.Problem400(unsaved);   // 2026-12-30 (rule 57)
        // 2026-11-16: shared with the consultant app (Zed.Core HandholdingCheckpoints).
        // 2026-12-04 (fromWeb): an answer the ZED Consultant app gave Partial / No cannot be raised to Yes here (migration 0135).
        var result = await HandholdingCheckpoints.SaveAsync(db, ctx.ZedId, ctx.Level, ctx.Milestone, id, req, UserId, log, ct, fromWeb: true);
        if (result.Problem is not null) return this.Problem400(result.Problem);
        var added = result.Added;
        log.LogInformation("{UserId} ({Party}) answered the {Stage} checkpoints of requirement {Id} of {ZedId} {Level}; {Added} action plan item(s) added",
            UserId, ctx.Party, stage, id, ctx.ZedId, ctx.Level, added);
        return new SavedResponse(HandholdingCheckpoints.Message(added), await AnswerVersions.ReadAsync(db, ctx.ZedId, ctx.Level, true, ct, id));
    }

    /// <summary>GET .../files/consultancymobileapi/SaPhotos/{ZedId}/Silver/SiteTour/1.jpg (and .../OwnerVideo/{PhotoId}.mp4, video/mp4, seekable)</summary>
    [HttpGet("files/{**path}")]
    public async Task<IActionResult> File(string zedId, string certification, string? path, CancellationToken ct)
    {
        var requested = MilestoneFiles.Normalise(path);
        if (requested is null || !AssessmentInput.IsId(zedId) || !MilestoneFiles.BelongsTo(requested, zedId)) return NotFound();
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null || ctx is null) return NotFound();
        // 2026-12-04: a co-consultant opens only its own files (its photos and selfies, its parameters' photos), as its page shows.
        if (ctx.Party == MilestoneParty.CoConsultant && !await CoConsultantFileAsync(ctx, requested, ct)) return NotFound();

        // 2026-11-21 (UI audit: every consultant-app photo answered 404): the portal's storage root, then the consultant mobile
        // API's own folder (Consultancy:AppStorageRoot), where the app writes Attendance/… and SaPhotos/… (MilestoneFiles.Find).
        var fullPath = MilestoneFiles.Find(MilestoneFiles.Roots(env.ContentRootPath, portal.Value.StorageRoot, config[MilestoneFiles.AppRootSetting]),
            requested, ctx.ZedId);
        if (fullPath is null)
        {
            log.LogWarning("Milestone file {Path} of {ZedId} not found in the storage roots (set {Setting} to the consultant mobile API's Mobile:StorageRoot)",
                requested, ctx.ZedId, MilestoneFiles.AppRootSetting);
            return NotFound();
        }

        var fileName = Path.GetFileName(fullPath);
        var contentType = ContentTypes.TryGetContentType(fileName, out var t) ? t : "application/octet-stream";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = fileName }.ToString();
        return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
    }

    // ================================================================== edits (replace UpdateColumnData / InsertBullet)

    /// <summary>One allow-listed column of a milestone plan row (MsmeRequirements).</summary>
    [HttpPost("requirements/{id:long}")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<SavedResponse>> Requirement(string zedId, string certification, long id, FieldRequest req, CancellationToken ct)
    {
        var (ctx, error) = await ForEdit(zedId, certification, ct);
        if (error is not null) return error;
        if (req.Field is null || !MilestoneFields.Requirements.TryGetValue(req.Field.Trim(), out var field)) return this.Problem400("Invalid field.");
        if (field.Milestone != ctx!.Milestone) return Forbidden("This field is not edited in the current milestone.");
        var value = AssessmentInput.Text(req.Value);
        if (value is null) return this.Problem400("Please enter a value.");
        if (value.Length > field.MaxLength) return this.Problem400($"The value must be at most {field.MaxLength} characters.");
        if (Zed.Core.Data.LegacyText.Problem(value, "text") is { } unsaved) return this.Problem400(unsaved);
        // 2026-12-24 (consultant organisation audit): the app takes digits only; the web page accepted "abc" and "-5".
        if (field.Column == "EstimatedTimeInDays" && MilestoneFields.Days(value) is null) return this.Problem400(MilestoneFields.DaysMessage);

        var row = await Item(MilestoneFields.RequirementSql, id, ctx, ct);
        if (row is null || row.NcCount != 1) return NotFound();
        if (!CanTouchSection(ctx, await OwnSectionsAsync(ctx, ct), row.SectionCode)) return Forbidden("This parameter is not allotted to you.");

        // 2026-12-04: after the guard of the plan row's version the page sent, in one transaction.
        var p = new Dapper.DynamicParameters();
        p.Add("Value", AssessmentInput.Ansi(value, 5000));
        p.Add("Id", id);
        p.Add("ZedId", AssessmentInput.Ansi(ctx.ZedId));
        p.Add("Certification", AssessmentInput.Ansi(ctx.Level));
        await AnswerVersions.ExecuteAsync(db, ctx.ZedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Handholding, id, req.Version)),
            field.Sql, p, ct);
        log.LogInformation("{UserId} ({Party}) set MsmeRequirements {Id}.{Column} of {ZedId} {Level} milestone {Milestone}",
            UserId, ctx.Party, id, field.Column, ctx.ZedId, ctx.Level, ctx.Milestone);
        return new SavedResponse("Updated.", await AnswerVersions.ReadAsync(db, ctx.ZedId, ctx.Level, true, ct, id));
    }

    /// <summary>Adds a bullet to a requirement's baseline diagnostic, action plan or technology intervention list (SP_CONSULTANCY_INSERT_BULLETS).</summary>
    [HttpPost("bullets")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> AddBullet(string zedId, string certification, BulletRequest req, CancellationToken ct)
    {
        var (ctx, error) = await ForEdit(zedId, certification, ct);
        if (error is not null) return error;
        if (ctx!.Milestone != MilestoneFields.BulletMilestone) return Forbidden("These lists are edited in milestone 1 only.");
        if (MilestoneFields.BulletType(req.ReqType) is not { } type) return this.Problem400("Invalid list.");
        var text = BulletText(req.Text, out var problem);
        if (text is null) return this.Problem400(problem!);

        var row = await Item(MilestoneFields.RequirementSql, req.RequirementId, ctx, ct);
        if (row is null || row.NcCount != 1) return NotFound();
        if (!CanTouchSection(ctx, await OwnSectionsAsync(ctx, ct), row.SectionCode)) return Forbidden("This parameter is not allotted to you.");

        await db.ExecuteProcAsync("SP_CONSULTANCY_INSERT_BULLETS", new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            RequirementId = AssessmentInput.Ansi(row.Id.ToString(CultureInfo.InvariantCulture)),
            ReqType = AssessmentInput.Ansi(type, 200),
            BulletPoints = AssessmentInput.Ansi(text, 2000),
            UserId = AssessmentInput.Ansi(UserId),
        }, ct);
        log.LogInformation("{UserId} ({Party}) added a {Type} bullet to requirement {Id} of {ZedId} {Level}", UserId, ctx.Party, type, row.Id, ctx.ZedId, ctx.Level);
        return new MessageResponse("Added.");
    }

    [HttpPut("bullets/{id:long}")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> EditBullet(string zedId, string certification, long id, TextRequest req, CancellationToken ct)
    {
        var (ctx, bullet, error) = await ForBullet(zedId, certification, id, ct);
        if (error is not null) return error;
        var text = BulletText(req.Text, out var problem);
        if (text is null) return this.Problem400(problem!);
        await db.ExecuteSqlAsync(MilestoneFields.UpdateBulletSql, Args(ctx!, bullet!.Id, text), ct);
        log.LogInformation("{UserId} ({Party}) edited bullet {Id} of {ZedId} {Level}", UserId, ctx!.Party, id, ctx.ZedId, ctx.Level);
        return new MessageResponse("Updated.");
    }

    /// <summary>Soft delete, as SP_CONSULTANCY_UPDATE_COLUMN_VALUE did ('DELETED' appended to the ZED ID and requirement).</summary>
    [HttpDelete("bullets/{id:long}")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> DeleteBullet(string zedId, string certification, long id, CancellationToken ct)
    {
        var (ctx, bullet, error) = await ForBullet(zedId, certification, id, ct);
        if (error is not null) return error;
        // 2026-12-24 (the user: "the organisation can delete the last one and still submit. Should I block that? Yes."): the plan, the gaps
        // and the technology intervention are required for a requirement answered Partial or No, and the consultant's final submit is the
        // only one that lists what is missing; once it is with the organisation, the last item of a list is edited, not deleted.
        if (ctx!.CoCanReview && await IsLastRequiredAsync(ctx, bullet!, ct))
            return this.Problem400("This requirement is answered Partial or No, so at least one entry must stay in this list. Edit this entry, or add another one first.");
        await db.ExecuteSqlAsync(MilestoneFields.DeleteBulletSql, Args(ctx!, bullet!.Id, null), ct);
        log.LogInformation("{UserId} ({Party}) deleted bullet {Id} of {ZedId} {Level}", UserId, ctx!.Party, id, ctx.ZedId, ctx.Level);
        return new MessageResponse("Deleted.");
    }

    private async Task<bool> IsLastRequiredAsync(MilestoneContext ctx, MilestoneItem bullet, CancellationToken ct)
    {
        if (!long.TryParse(bullet.RequirementId?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var requirementId)) return false;
        var rest = (await db.QuerySqlAsync<MilestoneFields.OtherBullets>(MilestoneFields.OtherBulletsSql, new
        {
            bullet.Id,
            RequirementId = requirementId,
            ReqType = AssessmentInput.Ansi(bullet.ReqType?.Trim()),
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
        }, ct)).FirstOrDefault();
        return rest is { Others: 0 } && MilestoneCompleteness.IsGap(new MilestoneCompleteness.RequirementRow { SaConformance = rest.SaConformance });
    }

    /// <summary>Remarks of a ZED / handholding training of the current milestone (TrainingInfo.Remarks).</summary>
    [HttpPost("trainings/{id:long}/remarks")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> TrainingRemarks(string zedId, string certification, long id, RemarksRequest req, CancellationToken ct)
    {
        var (ctx, error) = await ForEdit(zedId, certification, ct);
        if (error is not null) return error;
        if (!TrainingEditor(ctx!)) return Forbidden("Training remarks are edited by the lead consultant or the Consultant Organisation.");
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks.Length > MilestoneFields.TrainingRemarksMaxLength) return this.Problem400($"Remarks must be at most {MilestoneFields.TrainingRemarksMaxLength} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);

        var row = await Item(MilestoneFields.TrainingSql, id, ctx!, ct);
        if (row is null || row.NcCount != ctx!.Milestone) return NotFound();
        await db.ExecuteSqlAsync(MilestoneFields.UpdateTrainingSql, Args(ctx, id, remarks), ct);
        log.LogInformation("{UserId} ({Party}) edited TrainingInfo {Id} remarks of {ZedId} {Level}", UserId, ctx.Party, id, ctx.ZedId, ctx.Level);
        return new MessageResponse("Remarks updated.");
    }

    /// <summary>
    /// Remarks of an opening or closing meeting of the current milestone ("Edit Remarks": Remote/UpdateRemarks with TableName
    /// Meetings, SP_MONITORING_RA_UPDATE_AGENCY_REMARKS). The old page offered it to the lead consultant (opening meeting at
    /// status 9–13, closing meeting at 13) and to the CO in its review.
    /// </summary>
    [HttpPost("meetings/{id:long}/remarks")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> MeetingRemarks(string zedId, string certification, long id, RemarksRequest req, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return error;
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks.Length > MilestoneFields.MeetingRemarksMaxLength) return this.Problem400($"Remarks must be at most {MilestoneFields.MeetingRemarksMaxLength} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);

        var meeting = await Item(MilestoneFields.MeetingSql, id, ctx!, ct);
        if (meeting is null || meeting.NcCount != ctx!.Milestone) return NotFound();
        if (!MeetingEditor(ctx, meeting.MeetingType?.Trim())) return Forbidden("The meeting remarks cannot be edited in the current status.");
        await RequireLease(ctx, ct);

        await db.ExecuteProcAsync("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS", new
        {
            UserId = AssessmentInput.Ansi(UserId),
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            CertificationType = AssessmentInput.Ansi(ctx.Level),
            TableName = AssessmentInput.Ansi("Meetings"),
            Id = AssessmentInput.Ansi(id.ToString(CultureInfo.InvariantCulture)),
            Remarks = AssessmentInput.Ansi(remarks, 5000),
        }, ct);
        log.LogInformation("{UserId} ({Party}) edited the remarks of meeting {Id} of {ZedId} {Level}", UserId, ctx.Party, id, ctx.ZedId, ctx.Level);
        return new MessageResponse("Remarks updated.");
    }

    /// <summary>
    /// The CO's "Edit Remarks" of the consultant's final comments in its review (status 15; Remote/UpdateRemarks,
    /// SP_MONITORING_RA_UPDATE_AGENCY_REMARKS). The old page sent TableName MsmeCertifications, whose branch updates the
    /// NcCount 0 row of AssessorComments and so never the milestone's comments the page shows; here the shown row (the
    /// milestone's latest 'SA' row) is updated through the procedure's AssessorComments branch.
    /// </summary>
    [HttpPost("final-comments")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> FinalComments(string zedId, string certification, RemarksRequest req, CancellationToken ct)
    {
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks.Length > MaxRemarks) return this.Problem400($"Remarks must be at most {MaxRemarks} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        var (ctx, error) = await ForDecision(zedId, certification, ct);
        if (error is not null) return error;

        var row = (await db.QuerySqlAsync<MilestoneItem>(MilestoneFields.FinalCommentsSql, new
        {
            ZedId = AssessmentInput.Ansi(ctx!.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            NcCount = ctx.Milestone,
        }, ct)).FirstOrDefault();
        if (row is null) return NotFound();

        await db.ExecuteProcAsync("SP_MONITORING_RA_UPDATE_AGENCY_REMARKS", new
        {
            UserId = AssessmentInput.Ansi(UserId),
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            CertificationType = AssessmentInput.Ansi(ctx.Level),
            TableName = AssessmentInput.Ansi("AssessorComments"),
            Id = AssessmentInput.Ansi(row.Id.ToString(CultureInfo.InvariantCulture)),
            Remarks = AssessmentInput.Ansi(remarks, 5000),
        }, ct);
        log.LogInformation("CO {UserId} edited the consultant's final comments of milestone {Milestone} of {ZedId} {Level}", UserId, ctx.Milestone, ctx.ZedId, ctx.Level);
        return new MessageResponse("Remarks updated.");
    }

    // ================================================================== consultant final submit (Remote/ConfirmFinalSubmit, FinalSubmit)

    /// <summary>The completeness checks of SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT (bullets, estimated time, rationale, co-consultants).</summary>
    [HttpPost("consultant/check")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<ActionResult<CheckResponse>> ConsultantCheck(string zedId, string certification, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return error;
        if (!ctx!.CanConsultantFinalSubmit) return Forbidden("Final submit is not available for this milestone in its current status.");
        await RequireLease(ctx, ct);
        return await CheckAsync(ctx, ct) with { Summary = await SummaryAsync(ctx, ct) };
    }

    /// <summary>
    /// 2026-12-04: the summary of what a submit sends: the plan rows' checkpoint answers of the milestone (a co-consultant's own
    /// sections only); the lead's submit goes to the CO's review, a co-consultant's to the lead, the CO's completes the milestone.
    /// </summary>
    private async Task<SubmitSummary> SummaryAsync(MilestoneContext ctx, CancellationToken ct)
    {
        var sections = ctx.Party == MilestoneParty.CoConsultant ? (await OwnSectionsAsync(ctx, ct)).ToHashSet(StringComparer.Ordinal) : null;
        var outcome = ctx.Party switch { MilestoneParty.Co => "Approved", MilestoneParty.CoConsultant => "Lead", _ => "CO" };
        return await SubmitSummaries.HandholdingAsync(db, ctx.ZedId, ctx.Level, ctx.Milestone, sections, outcome, log, ct);
    }

    /// <summary>2026-12-04: POST .../final-submit/summary — the CO's confirm step: the summary and digest of the milestone.</summary>
    [HttpPost("final-submit/summary")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<SubmitSummary>> CoSummary(string zedId, string certification, CancellationToken ct)
    {
        var (ctx, error) = await ForDecision(zedId, certification, ct);
        if (error is not null) return error;
        return await SummaryAsync(ctx!, ct);
    }

    [HttpPost("consultant/final-submit")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<ActionResult<MessageResponse>> ConsultantFinalSubmit(string zedId, string certification, ConsultantSubmitRequest req, CancellationToken ct)
    {
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter your final comments.");
        if (remarks.Length > MaxRemarks) return this.Problem400($"Comments must be at most {MaxRemarks} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        var kind = SubmissionChecklists.ConsultantSubmitKind;

        await using (await db.LockAsync(DecisionLock, ct))
        {
            var (ctx, error) = await Context(zedId, certification, ct);
            if (error is not null) return error;
            if (!ctx!.CanConsultantFinalSubmit) return Forbidden("Final submit is not available for this milestone in its current status.");
            await RequireLease(ctx, ct);
            var (asked, unticked) = await SubmissionChecklists.CheckAsync(Settings, kind, null, req.Checklist, ct);
            if (unticked is not null) return this.Problem400(unticked);
            var check = await CheckAsync(ctx, ct);
            if (!check.Allowed) return this.Problem400(check.Message);
            // 2026-12-04: the answers are still the ones the confirm step summarised (else 409 "digest" with the new summary).
            if (!string.IsNullOrWhiteSpace(req.Digest)) SubmitSummaries.Check(req.Digest, await SummaryAsync(ctx, ct));

            // 2026-12-26: the comments, the status and the history together, or none of them.
            await db.InTransactionAsync(tx => tx.ExecuteProcAsync("SP_ASSESSMENT_RA_FINAL_SUBMIT", new
            {
                ZedId = AssessmentInput.Ansi(ctx.ZedId),
                CertificationType = AssessmentInput.Ansi(ctx.Level),
                AssessorRemarks = AssessmentInput.Ansi(remarks, 5000),
                UserId = AssessmentInput.Ansi(UserId),
            }, ct), ct);
            log.LogInformation("{UserId} ({Party}) final-submitted milestone {Milestone} of {ZedId} {Level}", UserId, ctx.Party, ctx.Milestone, ctx.ZedId, ctx.Level);
            await SubmissionChecklists.TryRecordAsync(db, log, ctx.ZedId, ctx.Level, kind, $"Milestone {ctx.Milestone}", ctx.Milestone, asked,
                ctx.Party == MilestoneParty.Lead ? "Lead consultant" : "Co-consultant", null, ActorId, ActorName, ct);
            // 2026-12-24 (the user): the organisation is mailed that the milestone waits for its check.
            if (ctx.Party == MilestoneParty.Lead)
                await MilestoneSendBack.MailSubmittedAsync(HttpContext.RequestServices, db, ctx.Record.CertificationBodyUserId, ActorName, ctx.ZedId, ctx.Level, ctx.Milestone, log, ct);
            return new MessageResponse(ctx.Party == MilestoneParty.Lead
                ? "Milestone submitted to the Consultant Organisation."
                : "Your part of the milestone is submitted. The lead consultant submits the milestone.");
        }
    }

    // ================================================================== CO decisions (Monitoring/RaFinalSubmit, SendBackToAssessor; no Reject since 2026-12-07)

    /// <summary>Completes the milestone (15 → 16) and mails the milestone report to the MSME, who accepts it on main.</summary>
    [HttpPost("final-submit")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> FinalSubmit(string zedId, string certification, CoFinalSubmitRequest req, CancellationToken ct)
    {
        var kind = SubmissionChecklists.CoQcKind;
        // 2026-11-16 (approved): the ZED team's open major / critical observations wait for the CO's reply.
        if (AssessmentInput.IsId(zedId) && Level(certification) is { } qoLevel)
        {
            var blocking = await Staff.Quality.QualityObservations.BlockingAsync(db, zedId, qoLevel, log, ct);
            if (blocking is null) return this.Problem400(Staff.Quality.QualityObservations.NotChecked);
            if (blocking > 0) return this.Problem400(Staff.Quality.QualityObservations.BlockingMessage(blocking.Value));
        }
        MilestoneContext ctx;
        IReadOnlyList<ChecklistItem> asked;
        await using (await db.LockAsync(DecisionLock, ct))
        {
            var (c, error) = await ForDecision(zedId, certification, ct);
            if (error is not null) return error;
            ctx = c!;
            (asked, var unticked) = await SubmissionChecklists.CheckAsync(Settings, kind, null, req.Checklist, ct);
            if (asked.Count == 0 && !req.Confirmed) return this.Problem400("Please confirm the review of the milestone before final submit.");
            if (unticked is not null) return this.Problem400(unticked);
            // 2026-12-04: the answers are still the ones the confirm step summarised (else 409 "digest" with the new summary).
            if (!string.IsNullOrWhiteSpace(req.Digest)) SubmitSummaries.Check(req.Digest, await SummaryAsync(ctx, ct));
            await db.InTransactionAsync(tx => tx.ExecuteProcAsync("SP_MONITORING_RA_FINAL_SUBMIT", new
            {
                UserId = AssessmentInput.Ansi(UserId),
                ZedId = AssessmentInput.Ansi(ctx.ZedId),
                CertificationType = AssessmentInput.Ansi(ctx.Level),
                // 2026-12-19 (security review L-02): 12 random characters (was 4), see VerifyCodes.
                QrCodeSeqNo = AssessmentInput.Ansi(Documents.VerifyCodes.Random()),
            }, ct), ct);
            log.LogInformation("CO {UserId} completed milestone {Milestone} of {ZedId} {Level}", UserId, ctx.Milestone, ctx.ZedId, ctx.Level);
        }
        await SubmissionChecklists.TryRecordAsync(db, log, ctx.ZedId, ctx.Level, kind, $"Milestone {ctx.Milestone}", ctx.Milestone, asked,
            "Consultant organisation", UserId, ActorId, ActorName, ct);

        var outcome = await MilestoneCompletion.Create(HttpContext.RequestServices).CompletedAsync(ctx.ZedId, ctx.Level, ctx.Milestone, ct);
        return new MessageResponse(
            outcome.MailSent && outcome.ReportAttached ? $"Milestone {ctx.Milestone} completed. The MSME has been mailed a link to the milestone report."
            : outcome.MailSent ? $"Milestone {ctx.Milestone} completed. The MSME has been informed; the report could not be generated now."
            : $"Milestone {ctx.Milestone} completed. The mail to the MSME could not be sent.");
    }

    /// <summary>Back to the consultants (15 → 13).</summary>
    [HttpPost("send-back")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> SendBack(string zedId, string certification, RemarksRequest req, CancellationToken ct)
    {
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter the send back remarks.");
        if (remarks.Length > MaxRemarks) return this.Problem400($"Remarks must be at most {MaxRemarks} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);
        await using (await db.LockAsync(DecisionLock, ct))
        {
            var (ctx, error) = await ForDecision(zedId, certification, ct);
            if (error is not null) return error;
            var since = await Staff.Monitoring.CaseHistory.MarkAsync(db, log, ct);
            // 2026-12-26: the send back and the reopening together (one without the other left the co-consultants locked).
            await db.InTransactionAsync(async tx =>
            {
                await tx.ExecuteProcAsync("SP_MONITORING_SEND_BACK_TO_ASSESSOR", new
                {
                    ZedId = AssessmentInput.Ansi(ctx!.ZedId, 100),
                    UserId = AssessmentInput.Ansi(UserId),
                    RoleId = AssessmentInput.Ansi(RoleId.ToString(CultureInfo.InvariantCulture)),
                    CertificationType = AssessmentInput.Ansi(ctx.Level),
                    SendBackRemarks = AssessmentInput.Ansi(remarks, 2000),
                }, ct);
                // 2026-12-17 (the user): the co-consultants' web parts reopen too; they submit again before the lead.
                await tx.ExecuteSqlAsync(MilestoneSendBack.ReopenCoConsultantsSql, new
                {
                    ZedId = AssessmentInput.Ansi(ctx.ZedId, 100), Certification = AssessmentInput.Ansi(ctx.Level), NcCount = ctx.Milestone,
                }, ct);
            }, ct);
            log.LogInformation("CO {UserId} sent milestone {Milestone} of {ZedId} {Level} back to the consultant", UserId, ctx!.Milestone, ctx.ZedId, ctx.Level);
            // 2026-12-01 (the user): who sent it back and the remarks in the unit's history (the procedure's line had neither).
            await Staff.Monitoring.CaseHistory.RecordAsync(db, log, since, ctx.ZedId, ctx.Level, Staff.Monitoring.CaseHistory.CoSendBack,
                $"Milestone {ctx.Milestone} sent back to the consultant by {Staff.Monitoring.CaseHistory.Who("Consultant Organisation", ActorName, ActorId)}."
                + Staff.Monitoring.CaseHistory.Remarks(remarks), Staff.Monitoring.CaseHistory.CoSendBackLines, ct);
            // 2026-11-16: the lead and the co-consultants are told what to fix.
            var mailed = await MilestoneSendBack.MailAsync(HttpContext.RequestServices, db,
                [ctx.Record.SiteAssessorId, .. ctx.CoConsultants.Select(c => c.CoAssessorId)], ctx.ZedId, ctx.Level, ctx.Milestone, remarks, log, ct);
            return new MessageResponse(mailed ? "Sent back to the consultant. The consultants have been mailed the remarks." : "Sent back to the consultant.");
        }
    }

    // 2026-12-07 (the user): no Reject in the handholding quality check, for any user (CO: send back or final submit only);
    // migration 0148 put the cases the old Reject had archived back into the CO quality check.

    // ================================================================== helpers

    private ObjectResult Forbidden(string message) => Problem(title: message, statusCode: StatusCodes.Status403Forbidden);

    private static string? Level(string? value) => Levels.FirstOrDefault(l => string.Equals(l, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>400 for malformed input, 404 when the unit is unknown or the user has no part in its current milestone.</summary>
    private async Task<(MilestoneContext? Ctx, ActionResult? Error)> Context(string zedId, string certification, CancellationToken ct)
    {
        var level = Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return (null, this.Problem400("Invalid request."));
        var ctx = await MilestoneContext.LoadAsync(db, CurrentUser, zedId, level, ct);
        if (ctx is null || ctx.Party == MilestoneParty.None) return (null, NotFound());
        return (ctx, null);
    }

    /// <summary>2026-12-04: also this window's edit lease (renewed), else 409 "lease".</summary>
    private async Task<(MilestoneContext? Ctx, ActionResult? Error)> ForEdit(string zedId, string certification, CancellationToken ct, bool lease = true)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return (null, error);
        if (!ctx!.CanEdit) return (null, Forbidden("The milestone cannot be edited in its current status."));
        if (lease) await RequireLease(ctx, ct);
        return (ctx, null);
    }

    /// <summary>2026-12-04: also this window's edit lease (renewed), else 409 "lease".</summary>
    private async Task<(MilestoneContext? Ctx, ActionResult? Error)> ForDecision(string zedId, string certification, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return (null, error);
        if (!ctx!.CoCanReview) return (null, Forbidden("This action is not available for the milestone in its current status."));
        await RequireLease(ctx, ct);
        return (ctx, null);
    }

    /// <summary>2026-12-04: this window must hold the user's edit lease of the milestone (<see cref="MilestoneContext.LeaseSlot"/>).</summary>
    private async Task RequireLease(MilestoneContext ctx, CancellationToken ct)
    {
        if (ctx.LeaseSlot is not { } slot) throw EditConflictException.Lease();
        await EditLease.RequireAsync(db, slot, UserId, Request, ct);
    }

    /// <summary>
    /// 2026-12-04: POST .../lease — takes, renews or (<c>takeover</c>) takes over this window's edit lease (the lead consultant and
    /// a co-consultant while they edit, the CO in its review). <c>editing</c> false = another window edits, this one is read-only.
    /// </summary>
    [HttpPost("lease")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<ActionResult<EditLease.LeaseResponse>> Lease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return error;
        if (!(ctx!.CanEdit || ctx.CanConsultantFinalSubmit) || ctx.LeaseSlot is not { } slot)
            return Forbidden("The milestone cannot be edited in its current status.");
        return await EditLease.RequestAsync(db, slot, UserId, req, ct);
    }

    /// <summary>2026-12-04: POST .../lease/release — the window closes: its lease ends now (only its own token's).</summary>
    [HttpPost("lease/release")]
    [StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
    public async Task<IActionResult> ReleaseLease(string zedId, string certification, EditLease.LeaseRequest req, CancellationToken ct)
    {
        var (ctx, error) = await Context(zedId, certification, ct);
        if (error is not null) return error;
        if (ctx!.LeaseSlot is { } slot) await EditLease.ReleaseAsync(db, slot, req.Token, ct);
        return NoContent();
    }

    private async Task<(MilestoneContext? Ctx, MilestoneItem? Bullet, ActionResult? Error)> ForBullet(string zedId, string certification, long id, CancellationToken ct)
    {
        var (ctx, error) = await ForEdit(zedId, certification, ct);
        if (error is not null) return (null, null, error);
        if (ctx!.Milestone != MilestoneFields.BulletMilestone) return (null, null, Forbidden("These lists are edited in milestone 1 only."));
        if (id == PlaceholderBulletId) return (null, null, NotFound());
        var bullet = await Item(MilestoneFields.BulletSql, id, ctx, ct);
        if (bullet is null || bullet.NcCount != MilestoneFields.BulletMilestone || MilestoneFields.BulletType(bullet.ReqType) is null) return (null, null, NotFound());
        if (!long.TryParse(bullet.RequirementId?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var reqId)) return (null, null, NotFound());
        var requirement = await Item(MilestoneFields.RequirementSql, reqId, ctx, ct);
        if (requirement is null || requirement.NcCount != 1) return (null, null, NotFound());
        if (!CanTouchSection(ctx, await OwnSectionsAsync(ctx, ct), requirement.SectionCode))
            return (null, null, Forbidden("This parameter is not allotted to you."));
        return (ctx, bullet, null);
    }

    private const string OpenMeeting = "Open Meeting";
    private const string CloseMeeting = "Close Meeting";

    /// <summary>The lead consultant (opening meeting while editing is open, closing meeting at 13) or the CO in its review.</summary>
    private static bool MeetingEditor(MilestoneContext ctx, string? meetingType) =>
        ctx.CoCanReview ||
        (ctx.ConsultantCanEdit && ctx.Party == MilestoneParty.Lead &&
         (meetingType == OpenMeeting || (meetingType == CloseMeeting && ctx.Status == MilestoneStatus.InProgress)));

    /// <summary>Lead consultant (while editing is open) or the CO in its review; co-consultants did not edit trainings on the old page.</summary>
    private static bool TrainingEditor(MilestoneContext ctx) =>
        (ctx.ConsultantCanEdit && ctx.Party == MilestoneParty.Lead) || ctx.CoCanReview;

    /// <summary>A co-consultant edits the parameters of its own sections only; the lead and the CO edit all of them.</summary>
    private static bool CanTouchSection(MilestoneContext ctx, IReadOnlySet<string> own, string? sectionCode) =>
        ctx.Party != MilestoneParty.CoConsultant || (sectionCode is not null && own.Contains(sectionCode.Trim()));

    private async Task<IReadOnlySet<string>> AllottedCoConsultantsAsync(MilestoneContext ctx, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<MilestoneContext.AssessorRow>(MilestoneContext.AllottedConsultantsSql, new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            NcCount = ctx.Milestone,
        }, ct);
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.AssessorId)).Select(r => r.AssessorId!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlySet<string>> OwnSectionsAsync(MilestoneContext ctx, CancellationToken ct)
    {
        if (ctx.Party != MilestoneParty.CoConsultant) return new HashSet<string>();
        var rows = await db.QuerySqlAsync<MilestoneItem>(MilestoneContext.OwnSectionsSql, new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            NcCount = ctx.Milestone,
            UserId = AssessmentInput.Ansi(ctx.User.UserId),
        }, ct);
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.SectionCode)).Select(r => r.SectionCode!.Trim()).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<MilestoneItem?> Item(string sql, long id, MilestoneContext ctx, CancellationToken ct) =>
        (await db.QuerySqlAsync<MilestoneItem>(sql, new { Id = id, ZedId = AssessmentInput.Ansi(ctx.ZedId), Certification = AssessmentInput.Ansi(ctx.Level) }, ct)).FirstOrDefault();

    private static object Args(MilestoneContext ctx, long id, string? value) => new
    {
        Value = AssessmentInput.Ansi(value, 5000),
        Id = id,
        ZedId = AssessmentInput.Ansi(ctx.ZedId),
        Certification = AssessmentInput.Ansi(ctx.Level),
    };

    private async Task<CheckResponse> CheckAsync(MilestoneContext ctx, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT", new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            CertificationType = AssessmentInput.Ansi(ctx.Level),
            UserId = AssessmentInput.Ansi(UserId),
        }, ct);
        var row = sets[0].FirstOrDefault();
        var allowed = row?.Text("AllowFinalSubmit") == "1";
        var message = row?.Text("ErrorMessage") is { Length: > 0 } m ? m : allowed ? "" : "Final submit is not possible yet. Please review the milestone.";

        // 2026-12-04 (the user: "All sections are completed fully before the submission and all data should be there"): every
        // section of the milestone for the user's role, listed in full; the procedure's refusal is kept unless an item repeats it.
        var items = await CompletenessAsync(ctx, ct);
        var lines = new List<string>();
        if (!allowed && (MilestoneCompleteness.KindOf(message) is not { } kind || items.All(i => i.Kind != kind))) lines.Add(message);
        lines.AddRange(items.Select(i => i.Text));
        if (lines.Count == 0) return new CheckResponse(true, "");
        if (items.Count > 0)
            log.LogInformation("{UserId} ({Party}) web final submit of milestone {Milestone} of {ZedId} {Level} refused: {Count} item(s) missing",
                UserId, ctx.Party, ctx.Milestone, ctx.ZedId, ctx.Level, items.Count);
        return new CheckResponse(false, MilestoneCompleteness.Message(lines)) { Missing = lines };
    }

    /// <summary>What the user's part of the milestone still lacks on the server (<see cref="MilestoneCompleteness"/>).</summary>
    private async Task<IReadOnlyList<MilestoneCompleteness.Item>> CompletenessAsync(MilestoneContext ctx, CancellationToken ct)
    {
        var lead = ctx.Party == MilestoneParty.Lead;
        var args = new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            Milestone = ctx.Milestone,
            UserId = AssessmentInput.Ansi(UserId),
        };
        var facts = (await db.QuerySqlAsync<MilestoneCompleteness.Facts>(MilestoneCompleteness.FactsSql, args, ct)).FirstOrDefault() ?? new();
        var requirements = await db.QuerySqlAsync<MilestoneCompleteness.RequirementRow>(MilestoneCompleteness.RequirementsSql, args, ct);
        IReadOnlyList<MilestoneCompleteness.BulletRow> bullets = ctx.Milestone == MilestoneFields.BulletMilestone && requirements.Count > 0
            ? await db.QuerySqlAsync<MilestoneCompleteness.BulletRow>(MilestoneCompleteness.BulletsSql, args, ct) : [];
        var checkpoints = requirements.Count > 0 ? await CheckpointAnswers.LoadAsync(db, ctx.ZedId, ctx.Level, null, Master, log, ct) : [];
        IReadOnlyList<SiteTourSection> tourSections = [];
        var tourCounts = new Dictionary<string, int>();
        if (lead && MilestoneCompleteness.IsSiteTourMilestone(ctx.Milestone))
        {
            tourSections = await Zed.Core.Assessment.SiteTourSections.UnitAsync(Settings, db, ctx.ZedId, ctx.Level, ct);
            var photos = await db.QuerySqlAsync<Zed.Core.Assessment.SiteTourSections.PhotoRow>(MilestoneCompleteness.TourPhotosSql, args, ct);
            tourCounts = Zed.Core.Assessment.SiteTourSections.Count(tourSections, photos.Select(p => (p.PhotoId, p.Name)));
        }
        var pending = lead ? await PendingCoConsultantsAsync(ctx, ct) : [];
        var numbers = await ParameterNumbers.LoadAsync(db, Master, ctx.Level, log, ct);
        return MilestoneCompleteness.Missing(new MilestoneCompleteness.Input(ctx.Milestone, lead, facts, requirements, bullets, checkpoints,
            tourSections, tourCounts, pending, r => numbers.Requirement(r.SectionCode, r.RequirementCode)));
    }

    /// <summary>
    /// 2026-12-04 (the user): the co-consultants of the milestone whose web final submit is not done yet (AllotedCoAssessors), by
    /// name and id; the lead's final submit waits for them.
    /// </summary>
    private async Task<IReadOnlyList<string>> PendingCoConsultantsAsync(MilestoneContext ctx, CancellationToken ct)
    {
        // As SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT: only co-consultants with parameters allotted at this milestone wait.
        var allotted = await AllottedCoConsultantsAsync(ctx, ct);
        var ids = ctx.CoConsultants.Where(c => !string.IsNullOrWhiteSpace(c.CoAssessorId) && c.WebFinalSubmitStatus != 1 && allotted.Contains(c.CoAssessorId.Trim()))
            .Select(c => c.CoAssessorId!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return [];
        var named = await MilestoneAttendance.WithNamesAsync(db, ids.Select(i => new Dictionary<string, object?> { ["ConsultantId"] = i }).ToList(), log, ct);
        return named.Select(d => d.GetValueOrDefault("AssessorName") is string { Length: > 0 } name ? $"{name} ({d["ConsultantId"]})" : d["ConsultantId"]!.ToString()!).ToList();
    }

    /// <summary>A co-consultant's file: one of its photos, training photos or selfies, or a photo of a parameter allotted to it.</summary>
    private async Task<bool> CoConsultantFileAsync(MilestoneContext ctx, string relative, CancellationToken ct)
    {
        var stem = Path.GetFileNameWithoutExtension(relative);
        var after = stem.LastIndexOf('_') is var i and >= 0 ? stem[(i + 1)..] : stem;
        if (stem.Length == 0) return false;
        var row = (await db.QuerySqlAsync<MilestoneFiles.AllowedRow>(MilestoneFiles.CoConsultantFileSql, new
        {
            ZedId = AssessmentInput.Ansi(ctx.ZedId),
            Certification = AssessmentInput.Ansi(ctx.Level),
            Milestone = ctx.Milestone,
            UserId = AssessmentInput.Ansi(UserId),
            Photo = AssessmentInput.Ansi(stem, 200),
            PhotoAfter = AssessmentInput.Ansi(after, 200),
        }, ct)).FirstOrDefault();
        return row?.Allowed == 1;
    }

    private static string? BulletText(string? value, out string? problem)
    {
        problem = null;
        var text = AssessmentInput.Text(value);
        if (text is null) problem = "Please enter the text.";
        else if (text.Length > MilestoneFields.BulletMaxLength) problem = $"The text must be at most {MilestoneFields.BulletMaxLength} characters.";
        else problem = Zed.Core.Data.LegacyText.Problem(text, "text");
        return problem is null ? text : null;
    }

    /// <summary>The meetings of one type; the remarks of <paramref name="editableMilestone"/>'s meeting are the user's to edit.</summary>
    /// <summary>2026-12-17: when each milestone's closing meeting was held (its first row's CreatedDate), by milestone number.</summary>
    internal static Dictionary<string, DateTime> ClosingTimes(IEnumerable<IDictionary<string, object?>> closeMeetings)
    {
        var times = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var m in closeMeetings)
        {
            var raw = m.TryGetValue("CreatedDate", out var v) ? v : null;
            DateTime? when = raw is DateTime d ? d
                : DateTime.TryParse(raw?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var p) ? p : null;
            if (when is null || Int(m, "NcCount") is not { } n || n <= 0) continue;
            var key = n.ToString(CultureInfo.InvariantCulture);
            if (!times.TryGetValue(key, out var seen) || when < seen) times[key] = when.Value;
        }
        return times;
    }

    private static List<Meeting> Meetings(IEnumerable<IDictionary<string, object?>> meetings, IReadOnlyList<IDictionary<string, object?>> participants,
        IReadOnlyList<IDictionary<string, object?>> photos, string zedId, string level, int? editableMilestone) =>
        meetings.Select(m => new Meeting(Long(m, "Id"), Int(m, "NcCount"), Str(m, "Comments"),
            Photos(photos.Where(p => SameText(p, "NcCount", m, "NcCount")), zedId, level, "src", "PhotoPath"),
            Pick(participants.Where(p => SameText(p, "NcCount", m, "NcCount")), ["Name", "Designation"]),
            editableMilestone is not null && Long(m, "Id") is not null && Int(m, "NcCount") == editableMilestone,
            Str(m, "CreatedDate"), Str(m, "Latitude"), Str(m, "Longitude"))).ToList();

    /// <summary>
    /// The photos of a set. 2026-12-15 (the user: the fixes in every screen of the module): each with where and when the app took
    /// it (the row's Latitude, Longitude and TimeStamp, which every photo set of SP_ASSESSMENT_SA_DETAILS carries), so the
    /// parameters' evidences and the product photos show their location as the site and training photos do.
    /// </summary>
    private static List<Photo> Photos(IEnumerable<IDictionary<string, object?>> rows, string zedId, string level, params string[] columns) =>
        rows.Select(r => new Photo(Long(r, "Id"), Str(r, "name") ?? Str(r, "Name"),
            columns.Select(c => MilestoneFiles.Url(zedId, level, r.Text(c))).FirstOrDefault(u => u is not null),
            Str(r, "CreatedDate"), Int(r, "NcCount"), Str(r, "AssessorId"))
        {
            Latitude = NullIfBlank(Str(r, "Latitude")),
            Longitude = NullIfBlank(Str(r, "Longitude")),
            TakenAt = NullIfBlank(Str(r, "TimeStamp")) ?? Str(r, "CreatedDate"),
        }).ToList();

    private static bool SameText(IDictionary<string, object?> a, string columnA, IDictionary<string, object?> b, string columnB)
    {
        var x = a.Text(columnA).Trim();
        return x.Length > 0 && string.Equals(x, b.Text(columnB).Trim(), StringComparison.Ordinal);
    }

    private static long? Long(IDictionary<string, object?> row, string column) =>
        long.TryParse(row.Text(column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static int? Int(IDictionary<string, object?> row, string column) =>
        int.TryParse(row.Text(column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static string? Str(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) ? Display(v)?.ToString() : null;

    private static Dictionary<string, object?> Pick(IDictionary<string, object?> row, string[] fields) =>
        fields.ToDictionary(f => f, f => row.TryGetValue(f, out var v) ? Display(v) : null);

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
