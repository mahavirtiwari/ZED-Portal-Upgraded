using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// The agency and master-admin review actions of the desktop (DaDetails) and site (SaDetails)
/// assessment pages. Port of MonitoringController UpdateRemarks (SP_MONITORING_UPDATE_AGENCY_REMARKS),
/// FinalSubmit (SP_V4_DA_FINAL_SUBMIT / SP_V4_RA_FINAL_SUBMIT, migration 0078, over the legacy SP_MONITORING_DA/RA_FINAL_SUBMIT),
/// SendBackToAssessor (SP_MONITORING_SEND_BACK_TO_ASSESSOR), RejectFinalSubmit
/// (SP_MONITORING_REJECT_FINAL_SUBMIT + SP_MONITORING_REJECT_CERTIFICATION) and of the
/// two agency actions SaDetails called on RemoteController: UpdateRemarks
/// (SP_MONITORING_RA_UPDATE_AGENCY_REMARKS) and UpdateComments for OFI comments (SP_ASSESSMENT_RA_UPDATE_COMMENTS).
/// <para>
/// The old actions required only a sign-in (any role, MSMEs included: SECURITY-FINDINGS #32) and took the
/// ZED ID, table name and row id from the browser. Here the role, sub-role, allotment and record state
/// are checked with <see cref="ReviewRules"/>; the page (desktop or site) follows from the record's status;
/// the table is chosen on the server from the kind of item, and the row must belong to the ZED ID and
/// certification.
/// </para>
/// <para>
/// Also served by the Surveillance host (ZED_SURVEILLANCE): the procedures there have the same parameters and the
/// same review statuses (desktop 5/7, site 15/17, certified 6/16, rejected 99), so <see cref="ReviewRules"/> apply
/// unchanged. The surveillance procedures re-use main's certificate number and set main's certificate ACTIVE
/// (final submit) or WITHDRAWN with re-certification enabled (SP_MONITORING_REJECT_FINAL_SUBMIT) themselves;
/// <see cref="CertificationCompletion"/> sends the surveillance mails. Consultancy milestones have their own
/// controller (Consultancy/Milestones).
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[Route("api/staff/monitoring/review/{zedId}/{certification}")]
public sealed class MonitoringReviewController(ISqlExecutor db, ILogger<MonitoringReviewController> log) : StaffApiController
{
    private const int MaxText = 2000;

    /// <summary>
    /// One decision (final submit, send back, reject) at a time: the procedures read and write the status without locks, so
    /// a double click certified twice (a second QR code after the first mail). The status is checked again inside the lock.
    /// </summary>
    internal const string DecisionLock = "monitoring-decision";

    /// <summary>The answer to a decision whose record moved on while it waited (a second click, or another user).</summary>
    public const string AlreadyDecided = "This assessment has already been decided. Please reload the page.";

    // Look-ups of the rows the SA page edits that AssessmentRecords does not cover.
    public const string MeetingSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id FROM Meetings WHERE Id = @Id AND ZedId = @ZedId AND CertificationType = @Certification";
    public const string SaPhotoSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM SaPhotos WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification";
    // 2026-11-16: never a quality observation's row (migration 0088: they live on AssessorComments too).
    public const string AssessorCommentSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM AssessorComments WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification " +
        "AND ISNULL(AssessmentType, '') NOT IN ('QualityObs', 'QualityEvt')";
    public const string AnyPhotoSql =
        "SELECT TOP 1 CAST(Id AS bigint) AS Id, NcCount FROM MsmePhotos WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification";

    public sealed record RemarksRequest(string? Kind, long Id, string? Remarks);

    public sealed record OfiRequest(long SectionId, string? Comments);

    /// <param name="Checklist">2026-11-17 (approved): the ids of the ticked items of the Admin's agency quality-check checklist
    /// (it replaced the fixed exemptions and quality-check boxes).</param>
    public sealed record FinalSubmitRequest(IReadOnlyList<string>? Checklist);

    public sealed record SendBackRequest(string? Remarks);

    public sealed record RejectRequest(bool Confirmed);

    // ------------------------------------------------------------------ remarks

    /// <summary>
    /// Agency remarks on an assessor finding. Desktop page kinds: product, requirement, photo (site
    /// exterior). Site page kinds: product, requirement, photo (SA site exterior of an NC round), meeting,
    /// summary (assessor final remarks) and nc-comments (assessor comments of an NC round).
    /// </summary>
    [HttpPost("remarks")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> Remarks(string zedId, string certification, RemarksRequest req, CancellationToken ct)
    {
        var (level, record, stage, error) = await ForAction(zedId, certification, a => a.EditRemarks, ct);
        if (error is not null) return error;
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter remarks.");
        if (remarks.Length > MaxText) return this.Problem400($"Remarks must be at most {MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);

        var desktop = stage == ReviewStage.Desktop;
        var (table, sql) = (req.Kind?.Trim().ToLowerInvariant(), desktop) switch
        {
            ("product", _) => ("MsmeProducts", AssessmentRecords.ProductSql),
            ("requirement", _) => ("MsmeRequirements", AssessmentRecords.RequirementSql),
            ("photo", true) => ("MsmePhotos", AnyPhotoSql),
            ("photo", false) => ("SaPhotos", SaPhotoSql),
            ("meeting", false) => ("Meetings", MeetingSql),
            ("nc-comments", false) => ("AssessorComments", AssessorCommentSql),
            ("summary", false) => ("MsmeCertifications", (string?)null),
            _ => ((string?)null, (string?)null),
        };
        if (table is null) return this.Problem400("Invalid request.");
        if (sql is not null && await AssessmentRecords.ItemAsync(db, sql, req.Id, zedId, level!, ct) is null) return NotFound();

        await db.ExecuteProcAsync(desktop ? "SP_MONITORING_UPDATE_AGENCY_REMARKS" : "SP_MONITORING_RA_UPDATE_AGENCY_REMARKS", new
        {
            UserId,
            ZedId = zedId,
            CertificationType = level,
            TableName = table,
            Id = sql is null ? null : req.Id.ToString(CultureInfo.InvariantCulture),
            Remarks = remarks,
        }, ct);
        log.LogInformation("Agency {UserId} edited {Table} {Id} remarks of {ZedId} {Certification}", UserId, table, req.Id, zedId, level);
        return new MessageResponse("Remarks updated.");
    }

    /// <summary>OFI comments of a parameter on the site assessment page (RemoteController.UpdateComments, MsmeSections).</summary>
    [HttpPost("ofi-comments")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> OfiComments(string zedId, string certification, OfiRequest req, CancellationToken ct)
    {
        var (level, _, stage, error) = await ForAction(zedId, certification, a => a.EditRemarks, ct);
        if (error is not null) return error;
        if (stage != ReviewStage.Site) return Forbidden("OFI comments are edited on the site assessment only.");
        var comments = AssessmentInput.Text(req.Comments);
        if (comments is null) return this.Problem400("Please enter OFI comments.");
        if (comments.Length > MaxText) return this.Problem400($"OFI comments must be at most {MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(comments, "OFI comments") is { } unsaved) return this.Problem400(unsaved);
        var section = await AssessmentRecords.ItemAsync(db, AssessmentRecords.SectionSql, req.SectionId, zedId, level!, ct);
        if (section is null || (section.NcCount ?? 0) != 0) return NotFound();

        await db.ExecuteProcAsync("SP_ASSESSMENT_RA_UPDATE_COMMENTS", new
        {
            ZedId = zedId,
            Certification = level,
            Id = req.SectionId.ToString(CultureInfo.InvariantCulture),
            Comments = comments,
            TableName = "MsmeSections",
        }, ct);
        return new MessageResponse("OFI comments updated.");
    }

    // ------------------------------------------------------------------ final submit / send back / reject

    /// <summary>
    /// Agency final submit. Desktop (status 5): completes the desktop verification; Bronze is certified
    /// (certificate and mail). Site (status 15): certifies Silver/Gold (certificate and mail).
    /// </summary>
    [HttpPost("final-submit")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> FinalSubmit(string zedId, string certification, FinalSubmitRequest req, CancellationToken ct)
    {
        var (level, record, stage, error) = await ForAction(zedId, certification, a => a.FinalSubmit, ct);
        if (error is not null) return error;
        var desktop = stage == ReviewStage.Desktop;
        // 2026-11-17 (approved): every item of the Admin's agency quality-check checklist at this stage ticked.
        var settings = HttpContext.RequestServices.GetRequiredService<IPortalSettings>();
        var checklist = SubmissionChecklists.AgencyQcKind;
        var checkStage = desktop ? SubmissionChecklists.Desktop : SubmissionChecklists.Site;
        var (asked, unticked) = await SubmissionChecklists.CheckAsync(settings, checklist, checkStage, req.Checklist, ct);
        if (unticked is not null) return this.Problem400(unticked);
        // 2026-11-16 (approved), 2026-12-22 (the user): the ZED team's major / critical observations hold it until the ZED team closes them.
        var blocking = await Quality.QualityObservations.BlockingAsync(db, zedId, level!, log, ct);
        if (blocking is null) return this.Problem400(Quality.QualityObservations.NotChecked);
        if (blocking > 0) return this.Problem400(Quality.QualityObservations.BlockingMessage(blocking.Value));
        // 2026-11-16 (the user): the site assessor's "Validation required" answers checked, none sent back uncorrected.
        if (!desktop && AgencyChecks)
        {
            var (unchecked_, notValid) = await Checks.SummaryAsync(PortalSystem.Main, zedId, level!, AgencyRound(), ct);
            if (Zed.Core.Forms.AppFormChecks.UncheckedMessage(unchecked_) is { } uncheckedMessage) return this.Problem400(uncheckedMessage);
            if (notValid > 0) return this.Problem400(Zed.Core.Forms.AppFormChecks.SentBackMessage(notValid));
        }

        await using (await db.LockAsync(DecisionLock, ct))
        {
            if (await StillOpen(zedId, certification, a => a.FinalSubmit, stage, ct) is { } decided) return decided;
            // 2026-12-19 (security review L-02): 12 random characters (was 4), see VerifyCodes.
            var qr = await Documents.VerifyCodes.ForPlantAsync(db, zedId!, log, ct);
            // 2026-11-15: the V4 procedures route by the level's flow (migration 0078: a desktop-only Silver / Gold is
            // certified at the desktop, a Bronze with a visit after it) and run the legacy ones otherwise; before 0078 is
            // applied, the legacy ones.
            // The surveillance host (ZED_SURVEILLANCE) keeps its own legacy procedures (0078 is main's) and its rounds' flow
            // (Bronze desktop, others site); they copy main's certificate number by main's record (migration 0082).
            var args = new { UserId, ZedId = zedId, CertificationType = level, QrCodeSeqNo = qr };
            var surveillance = HttpContext.RequestServices.GetService<PortalHost>()?.System == PortalSystem.Surveillance;
            try
            {
                await db.ExecuteProcAsync(surveillance ? (desktop ? "SP_MONITORING_DA_FINAL_SUBMIT" : "SP_MONITORING_RA_FINAL_SUBMIT")
                    : desktop ? "SP_V4_DA_FINAL_SUBMIT" : "SP_V4_RA_FINAL_SUBMIT", args, ct);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 2812)
            {
                log.LogWarning("Migration 0078 not applied: the legacy final submit runs for {ZedId} {Certification}", zedId, level);
                await db.ExecuteProcAsync(desktop ? "SP_MONITORING_DA_FINAL_SUBMIT" : "SP_MONITORING_RA_FINAL_SUBMIT", args, ct);
            }
            log.LogInformation("Agency {UserId} final-submitted the {Stage} review of {ZedId} {Certification}", UserId, stage, zedId, level);
        }
        // 2026-12-05 (agency audit): a remote case's check is recorded as "Remote" (it read "Site"); the Admin's list is the site one.
        var recordStage = checkStage;
        if (!desktop)
        {
            try
            {
                if (await CertLevels.CaseFlows.FlowAsync(db, zedId, level!, log, ct) is CertLevels.LevelFlows.Remote or CertLevels.LevelFlows.DesktopRemote)
                    recordStage = SubmissionChecklists.Remote;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Flow of {ZedId} {Certification} not read; the quality check is recorded as Site", zedId, level);
            }
        }
        await SubmissionChecklists.TryRecordAsync(db, log, zedId, level!, checklist, recordStage, record!.Nc, asked, "Agency", UserId, ActorId, ActorName, ct);

        // Silver/Gold desktop verification only moves on to the site assessment (the old code mailed Bronze only).
        // 2026-11-08: a V4 level assessed at the desktop only is certified here, as Bronze (fix main/14 SP_MONITORING_DA_FINAL_SUBMIT).
        // 2026-11-15: every level by its flow (LevelRegistry.IsDesktop), as SP_V4_DA_FINAL_SUBMIT routes it.
        var surveillanceHost = HttpContext.RequestServices.GetService<PortalHost>()?.System == PortalSystem.Surveillance;
        // 2026-11-27: the case's own flow (migration 0117), else its level's, as SP_V4_DA_FINAL_SUBMIT routes it.
        // 2026-12-18 (Admin review): a surveillance round by its own steps (ZED_SURVEILLANCE 0215), not the level's name.
        if (desktop && !(surveillanceHost ? record!.SurveillanceDesktop : record!.DesktopOnly))
        {
            // 2026-12-17 (certification test): the unit is told that the desktop part is done and the visit comes next (main).
            if (!surveillanceHost)
            {
                var remote = false;
                try { remote = await CertLevels.CaseFlows.FlowAsync(db, zedId, level!, log, ct) is CertLevels.LevelFlows.DesktopRemote or CertLevels.LevelFlows.Remote; }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Flow of {ZedId} {Certification} not read; the mail names an onsite visit", zedId, level); }
                await CaseStepEmails.Create(HttpContext.RequestServices).DesktopVerifiedAsync(zedId, level!, remote, ct);
            }
            return new MessageResponse("Desktop verification completed.");
        }
        // The certificate number and first surveillance date from Administration → Certification Levels.
        // 2026-11-14: after the legacy final submit has committed, a failure here must not end in an error page that hides the
        // certificate step (the procedure's number then stays).
        // 2026-12-18 (Admin review): every level (Bronze / Silver / Gold too); main only, the surveillance portal copies main's number.
        if (!surveillanceHost)
        {
            try { await LevelCertification.ApplyAsync(db, zedId, level!, log, ct); }
            catch (System.Data.Common.DbException ex) { log.LogError(ex, "Admin certificate number not applied for {ZedId} {Level}", zedId, level); }
        }

        var outcome = await CertificationCompletion.Create(HttpContext.RequestServices).CertifyAsync(zedId, level!, ct);
        return new MessageResponse(
            !outcome.CertificateIssued ? "Certification completed. The certificate could not be generated now; please ask the ZED team to regenerate it."
            : outcome.MailSent ? "Certification completed. The certificate has been mailed to the MSME."
            : "Certification completed. The certificate is generated but could not be mailed.");
    }

    /// <summary>
    /// Send back to the assessor: from the quality check (status 5 / 15) to the assessor, or from a rejection
    /// (status 7 / 17) into the last NC round (SP_MONITORING_SEND_BACK_TO_ASSESSOR decides which).
    /// </summary>
    [HttpPost("send-back")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> SendBack(string zedId, string certification, SendBackRequest req, CancellationToken ct)
    {
        var (level, record, stage, error) = await ForAction(zedId, certification, a => a.SendBack, ct);
        if (error is not null) return error;
        var remarks = AssessmentInput.Text(req.Remarks);
        if (remarks is null) return this.Problem400("Please enter the send back remarks.");
        if (remarks.Length > MaxText) return this.Problem400($"Remarks must be at most {MaxText} characters.");
        if (Zed.Core.Data.LegacyText.Problem(remarks, "remarks") is { } unsaved) return this.Problem400(unsaved);

        await using (await db.LockAsync(DecisionLock, ct))
        {
            if (await StillOpen(zedId, certification, a => a.SendBack, stage, ct) is { } decided) return decided;
            var since = await CaseHistory.MarkAsync(db, log, ct);
            var commentsSince = await SentBackNote.MarkAsync(db, log, ct);
            await db.ExecuteProcAsync("SP_MONITORING_SEND_BACK_TO_ASSESSOR", new
            {
                ZedId = zedId,
                UserId,
                RoleId = RoleId.ToString(CultureInfo.InvariantCulture),
                CertificationType = level,
                SendBackRemarks = remarks,
            }, ct);
            log.LogInformation("{UserId} sent {ZedId} {Certification} back to the assessor", UserId, zedId, level);
            var fromQc = record!.Status is ReviewRules.DesktopQualityCheck or ReviewRules.SiteQualityCheck;
            // 2026-12-17 (certification test): a quality-check send back restarts the assessor's time (the procedure sets the status
            // date only from a rejection), so the re-review's TAT counts from the send back, not from the first submit.
            if (fromQc) await RestampAsync(zedId, level!, ct);
            // 2026-12-01 (the user): the send back in the unit's history, with who sent it back and the remarks.
            var master = IsRole(UserRole.MasterAdmin);
            var who = CaseHistory.Who(master ? "Master Admin" : "Agency", ActorName, ActorId);
            // 2026-12-14: who sent it back, on the remarks' row the assessor's pages read (SentBackNote).
            await SentBackNote.StampAsync(db, log, commentsSince, zedId, level!, ActorId, who, ct);
            var assessor = stage == ReviewStage.Desktop ? "desktop assessor" : "site assessor";
            await CaseHistory.RecordAsync(db, log, since, zedId, level!, master ? CaseHistory.MasterAdminSendBack : CaseHistory.AgencySendBack,
                (fromQc ? $"Sent back to the {assessor} from the agency's quality check by {who}."
                        : $"Sent back from the rejection to the {assessor}, into the last non-conformance round, by {who}.") + CaseHistory.Remarks(remarks),
                CaseHistory.SendBackLines, ct);
        }
        // 2026-12-17 (certification test): the assessor is mailed the remarks (Admin → Email Templates, a template per stage).
        var sentBy = IsRole(UserRole.MasterAdmin) ? "The Master Admin" : "The assessment agency";
        var mailed = await CaseStepEmails.Create(HttpContext.RequestServices).SentBackAsync(zedId, level!, stage == ReviewStage.Desktop, sentBy, remarks, ct);
        return new MessageResponse(mailed ? "Sent back to the assessor. The assessor has been mailed the remarks." : "Sent back to the assessor.");
    }

    /// <summary>The status date of a case the quality check sent back (now with its assessor: 3 / 4 desktop, 13 / 14 site).</summary>
    internal const string RestampSql =
        "UPDATE dbo.MsmeCertifications SET CertificationStatusDate = GETDATE() " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND SendBackStatus = 1 AND CertificationStatus IN (3, 4, 13, 14);";

    private async Task RestampAsync(string zedId, string level, CancellationToken ct)
    {
        try { await db.ExecuteSqlAsync(RestampSql, new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct); }
        catch (System.Data.Common.DbException ex) { log.LogError(ex, "Status date of {ZedId} {Level} not set at the send back", zedId, level); }
    }

    /// <summary>
    /// The agency, or the Master Admin (2027-01-02, rule 84), confirms the rejection of a unit that failed its NCs (status 7 / 17): the level becomes unpaid,
    /// the MSME is told, and the records are archived under the rejected ZED ID (ZedId_D_{Id}).
    /// </summary>
    [HttpPost("reject")]
    [StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Reject(string zedId, string certification, RejectRequest req, CancellationToken ct)
    {
        var (level, _, stage, error) = await ForAction(zedId, certification, a => a.Reject, ct);
        if (error is not null) return error;
        if (!req.Confirmed) return this.Problem400("Please confirm the rejection.");

        var completion = CertificationCompletion.Create(HttpContext.RequestServices);
        bool archived;
        IDictionary<string, object?>? details;
        await using (await db.LockAsync(DecisionLock, ct))
        {
            if (await StillOpen(zedId, certification, a => a.Reject, stage, ct) is { } decided) return decided;
            // 2026-12-22 (the user): no rejection while the ZED team's observation waits (QualityObservations.RejectionHeldMessage);
            // inside the lock, so an observation raised while this request waited holds it as well.
            if (await Quality.QualityObservations.RejectionHoldAsync(db, zedId, level!, log, ct) is { } held) return this.Problem400(held);
            log.LogInformation("{UserId} rejected {ZedId} {Certification}", UserId, zedId, level);
            // 2026-12-15: the same steps as the system's rejection of a partial rejection not reviewed in time (PartialRejection).
            (archived, details) = await PartialRejection.RejectAsync(db, log, completion, UserId, zedId, level!,
                $"Rejection confirmed by {CaseHistory.Who(IsRole(UserRole.MasterAdmin) ? CaseHistory.MasterAdminName : "Agency", ActorName, ActorId)} at the {(stage == ReviewStage.Desktop ? "desktop" : "site")} assessment: the non-conformances were not closed.",
                ct);
        }
        var mailed = await completion.SendRejectionAsync(zedId, level!, details, ct);

        if (!archived) return this.Problem400("The certification was rejected, but its records could not be archived. Please contact the ZED team.");
        return new MessageResponse(mailed ? "Certification rejected. The MSME has been informed." : "Certification rejected. The mail to the MSME could not be sent.");
    }

    // ------------------------------------------------------------------ helpers

    private ObjectResult Forbidden(string message) => Problem(title: message, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Inside <see cref="Decisions"/>: the decision is still available, on the same page, as checked before waiting. Null when
    /// it is; otherwise 409 <see cref="AlreadyDecided"/> (the record moved on while this request waited), so the procedure
    /// does not run a second time.
    /// </summary>
    private async Task<ActionResult?> StillOpen(string zedId, string certification, Func<ReviewActions, bool> action, ReviewStage stage, CancellationToken ct)
    {
        var (_, _, now, error) = await ForAction(zedId, certification, action, ct);
        if (error is null && now == stage) return null;
        log.LogWarning("{UserId}: decision on {ZedId} {Certification} not run, the record was decided meanwhile", UserId, zedId, certification);
        return Problem(title: AlreadyDecided, statusCode: StatusCodes.Status409Conflict);
    }

    // ---------- 2026-11-16 (the user): the site assessor's "Validation required" answers, checked by the agency ----------

    /// <param name="Applies">The site review of a main-portal record (the site assessor's form is checked here).</param>
    /// <param name="CanCheck">The signed-in agency may check now (the site review is open to it).</param>
    public sealed record FormChecksResponse(bool Applies, bool CanCheck, int Round, bool NcRound, IReadOnlyList<Zed.Core.Forms.AppFormCheckItem> Items);

    public sealed record FormCheckRequest(string? Form, string? Key, string? Status, string? Remarks);

    private Zed.Core.Forms.AppFormChecks Checks => HttpContext.RequestServices.GetRequiredService<Zed.Core.Forms.AppFormChecks>();

    private bool AgencyChecks => HttpContext.RequestServices.GetService<PortalHost>()?.System == PortalSystem.Main;

    /// <summary>The agency checks the answers as they stand on each review (round 0: not an NC round of the unit).</summary>
    private static Zed.Core.Forms.AppFormCheckRound AgencyRound() => new(Zed.Core.Forms.AppFormStages.Agency, 0, false);

    [HttpGet("form-checks")]
    public async Task<ActionResult<FormChecksResponse>> FormChecks(string zedId, string certification, CancellationToken ct)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return this.Problem400("Invalid request.");
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        if (record is null || !record.CanView(CurrentUser)) return NotFound();
        if (!AgencyChecks || record.DesktopOnlyOn(HttpContext.RequestServices.GetService<PortalHost>()?.System ?? PortalSystem.Main)) return new FormChecksResponse(false, false, 0, false, []);   // 2026-11-27: the case's flow (0117)
        var can = ReviewRules.StageOf(record) == ReviewStage.Site && ReviewRules.For(CurrentUser, record, ReviewStage.Site).FinalSubmit;
        return new FormChecksResponse(true, can, 0, false,
            AppFormValuesController.WithPhotoUrls(await Checks.ItemsAsync(PortalSystem.Main, zedId, level, AgencyRound(), ct), zedId, level));
    }

    /// <summary>Valid, or Not valid with a remark: the answer goes back to the site assessor, who corrects it in the assessor app.</summary>
    [HttpPost("form-checks")]
    [StaffRoles(UserRole.Agency)]
    public async Task<ActionResult<MessageResponse>> SaveFormCheck(string zedId, string certification, FormCheckRequest req, CancellationToken ct)
    {
        var (level, _, stage, error) = await ForAction(zedId, certification, a => a.FinalSubmit, ct);
        if (error is not null) return error;
        if (stage != ReviewStage.Site || !AgencyChecks) return this.Problem400("The site assessor's answers are checked on the site assessment review.");
        if (await Checks.SaveAsync(PortalSystem.Main, zedId, level!, AgencyRound(), req.Form, req.Key, req.Status, req.Remarks, UserId, ct) is { } invalid)
            return this.Problem400(invalid);
        return new MessageResponse(string.Equals(req.Status?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase) || string.Equals(req.Status?.Trim(), "Valid", StringComparison.OrdinalIgnoreCase)
            ? "Saved." : "Saved. The answer is sent back to the site assessor for correction in the assessor app.");
    }

    /// <summary>
    /// The record and its review page for an action: 400 for malformed input, 404 when the user may not see
    /// the record (another agency's), 403 when the action is not available to the user in the record's state.
    /// </summary>
    private async Task<(string? Level, CertificationRecord? Record, ReviewStage Stage, ActionResult? Error)> ForAction(
        string zedId, string certification, Func<ReviewActions, bool> action, CancellationToken ct)
    {
        var level = AssessmentInput.Level(certification);
        if (!AssessmentInput.IsId(zedId) || level is null) return (null, null, default, this.Problem400("Invalid request."));
        var record = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
        var user = CurrentUser;
        if (record is null || !record.CanView(user)) return (level, null, default, NotFound());
        if (ReviewRules.StageOf(record) is not { } stage || !action(ReviewRules.For(user, record, stage)))
            return (level, record, default, Forbidden("This action is not available for the assessment in its current status."));
        return (level, record, stage, null);
    }
}
