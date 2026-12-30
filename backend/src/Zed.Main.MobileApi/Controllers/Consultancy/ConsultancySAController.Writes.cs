using System.Data;
using System.Data.Common;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Consultancy;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

/// <summary>
/// The consultant app's writes. Every one checks the allotment first, then the old stage checks.
/// <para>
/// 2026-12-04 (security review): every write and upload needs the app token of the consultant (or DFO) named in it
/// (<c>TokenRequired</c>: whatever <c>Mobile:AppTokens</c> says; only the ZED Consultant app 2.0, which sends the token on every
/// JSON and multipart call, makes them); the lead-only screens of the app (opening meeting, site tour, Training on ZED, basic
/// information, closing meeting, Owner Video Byte, allocation) are the lead's on the server too; a co-consultant writes only its
/// own parameters and nothing after its own final submit; the role is taken from the allotment, never from the request's userType.
/// </para>
/// </summary>
public sealed partial class ConsultancySAController
{
    // ------------------------------------------------------------------ Actions also in the main SA app

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitAllocation(SubmitAllocationRequest request, CancellationToken ct) => Guarded(nameof(SubmitAllocation), async () =>
    {
        // Only the lead consultant allots parameters, and only to the unit's lead or co-consultants.
        var allotments = await AllotmentsAsync(request.zedId, request.certificationType, ct);
        if (!allotments.Any(a => a.Role == "Lead" && Same(a.UserId, request.saId)))
            return NotAllotted(nameof(SubmitAllocation), request.saId, request.zedId);

        var list = Table("Id", "SectionId", "SectionCode", "AssessorId");
        foreach (var p in request.allocatedParameters ?? [])
        {
            if (string.IsNullOrEmpty(p.assigneeId)) continue;
            if (!allotments.Any(a => a.Role is "Lead" or "Co" && Same(a.UserId, p.assigneeId)))
                return NotAllotted(nameof(SubmitAllocation), p.assigneeId, request.zedId);
            AddRow(list, "0", p.parameterId, p.parameterCode, p.assigneeId);
        }
        if (list.Rows.Count == 0) return EmptyList(nameof(SubmitAllocation));

        // 2026-12-04 (the user, as in ZED SA): allocated already (status 9): the lead may allocate again until the opening
        // meeting of the milestone is submitted (also after Clear data of the allocation on the phone).
        var status = (await db.QuerySqlAsync<int?>(AllocationStatusSql, new { ZedId = Ansi(request.zedId?.Trim()), Level = Ansi(request.certificationType?.Trim()) }, ct)).FirstOrDefault();
        if (status == 9) return LegacyJson(await ReallocateAsync(request, list, ct));
        // 2026-12-04 (security review): the legacy procedure sets the status to 9 whatever it was: only the first allocation
        // (status 8) uses it; a milestone past its allocation (closing meeting submitted and later, 13 and up) is refused.
        if (status != 8)
        {
            log.LogInformation("Consultancy SA/SubmitAllocation: {ZedId} {Level} at status {Status}; refused", request.zedId, request.certificationType, status);
            return Fail(AllocationClosed);
        }

        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("CertificationType", request.certificationType);
        args.Add("AllotList", list.AsTableValuedParameter("DynamicSectionAllot"));
        return LegacyJson(await ExecAsync("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR", args, ct, whole: true));
    });

    public const string ReallocateAfterMeeting = "Parameters cannot be re-allocated after the opening meeting";

    /// <summary>The current milestone's row of the unit (SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR reads the same one).</summary>
    private const string CurrentNcCount =
        "(SELECT TOP (1) NcCount FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL)";

    /// <summary>The unit's certification status for the level in its current milestone (8: to allocate, 9: allocated).</summary>
    public const string AllocationStatusSql =
        "SELECT TOP (1) CertificationStatus FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level " +
        "AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL;";

    /// <summary>Every parameter of the unit's level in the current milestone with its consultant (the lead's re-allocation).</summary>
    public const string AllocatedSectionsSql =
        "SELECT SectionId, SectionName, SectionCode, IsAssessmentExcempted, AssessorId FROM dbo.MsmeSections " +
        "WHERE ZedId = @ZedId AND SectionType = @Level AND NcCount = " + CurrentNcCount + " ORDER BY SectionId;";

    /// <summary>
    /// The new allocation in one transaction, only while the milestone is still allocated (status 9), recorded in MsmeHistory as
    /// the first allocation is. Answers the parameters changed.
    /// </summary>
    public const string ReallocateSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE S SET S.AssessorId = J.AssessorId FROM dbo.MsmeSections S " +
        "INNER JOIN OPENJSON(@List) WITH (SectionId int '$.SectionId', SectionCode varchar(50) '$.SectionCode', AssessorId varchar(100) '$.AssessorId') J " +
        "ON S.SectionId = J.SectionId AND S.SectionCode = J.SectionCode " +
        "WHERE S.ZedId = @ZedId AND S.SectionType = @Level AND S.NcCount = " + CurrentNcCount + " " +
        "AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId AND C.Certification = @Level AND C.CertificationStatus = 9 " +
        "AND C.SiteAssessorId IS NOT NULL AND C.SaCertificateNo IS NULL);\n" +
        "DECLARE @Changed int = @@ROWCOUNT;\n" +
        "IF @Changed > 0 INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType) " +
        "VALUES (@ZedId, 'Sections re-allocated by Lead consultant before the opening meeting', GETDATE(), @Level, NULL);\n" +
        "COMMIT;\nSELECT @Changed;";

    public sealed class AllocatedSectionRow
    {
        public int SectionId { get; init; }
        public string? SectionName { get; init; }
        public string? SectionCode { get; init; }
        public string? IsAssessmentExcempted { get; init; }
        public string? AssessorId { get; init; }
    }

    /// <summary>
    /// 2026-12-04: the lead's new allocation before the opening meeting (the legacy procedure allocates once, at status 8, and
    /// would set the status again). Refused once the opening meeting is submitted. Parameters carry no synced answers before
    /// it (every parameter write needs the opening meeting), so nothing is checked for that.
    /// </summary>
    private async Task<ServiceResponse> ReallocateAsync(SubmitAllocationRequest request, DataTable list, CancellationToken ct)
    {
        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.OpenMeetingSubmitted)
        {
            log.LogInformation("Consultancy SA/SubmitAllocation: re-allocation of {ZedId} refused, the opening meeting is submitted", request.zedId);
            return ServiceResponse.Fail(ReallocateAfterMeeting);
        }
        var wanted = list.Rows.Cast<DataRow>().Select(r => new
        {
            SectionId = int.TryParse(Convert.ToString(r["SectionId"], System.Globalization.CultureInfo.InvariantCulture), out var id) ? id : 0,
            SectionCode = Convert.ToString(r["SectionCode"], System.Globalization.CultureInfo.InvariantCulture)?.Trim(),
            AssessorId = Convert.ToString(r["AssessorId"], System.Globalization.CultureInfo.InvariantCulture)?.Trim(),
        }).ToList();
        try
        {
            await db.QuerySqlAsync<int>(ReallocateSql, new
            {
                ZedId = Ansi(request.zedId?.Trim()),
                Level = Ansi(request.certificationType?.Trim()),
                List = new DbString { Value = System.Text.Json.JsonSerializer.Serialize(wanted), IsAnsi = false, Length = -1 },
            }, ct);
            log.LogInformation("Consultancy SA/SubmitAllocation: {ZedId} re-allocated by {SaId}", request.zedId, request.saId);
            return new ServiceResponse { status = "1" };
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "Consultancy SA/SubmitAllocation: re-allocation of {ZedId} failed", request.zedId);
            return ServiceResponse.Fail(ErrorText);
        }
    }

    /// <summary>Changed in the consultancy code: only the database row is saved (from <c>selfie</c>); no file.</summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitSelfie(SubmitSelfieImageRequest request, CancellationToken ct) => Guarded(nameof(SubmitSelfie), async () =>
    {
        if (await RefuseTeamWriteAsync(nameof(SubmitSelfie), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        if (request.selfie is not { } selfie) return Fail(ErrorText);

        var photos = PhotoTable();
        AddPhoto(photos, selfie.photoId, selfie.name, selfie.timeStamp, selfie.latitude, selfie.longitude);
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSelfie), request.saId, request.zedId, request.certificationType, "Selfie", photos, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RateLimitPolicies.MobileSiteTour)]
    public Task<IActionResult> SubmitSiteTour(SubmitSiteTourRequest request, CancellationToken ct) => Guarded(nameof(SubmitSiteTour), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        // 2026-12-04 (security review): the site tour is the lead's only (the app's milestone sections since 2026-12-01).
        if (await RefuseAsync(nameof(SubmitSiteTour), request.saId, request.zedId, certification, Role.Lead, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        // 2026-12-03 (the owner): a site tour photo's remark (its name on the web) is at most 100 characters (EvidenceNames).
        if (EvidenceNames.Problem((request.siteTourPhotos ?? []).Select(p => p.comment)) is { } nameProblem)
        {
            log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} {SaId} sent a site tour remark over {Max} characters; refused", request.zedId, request.saId, EvidenceNames.MaxLength);
            return Fail(nameProblem);
        }

        // V4 (redesigned app), as the site assessor app's SA/SubmitSiteTour: a photo may name its site tour section (Admin →
        // Site Tour Sections of the Consultancy system, the unit's level and NIC sector); the name stored (SaPhotos.Name) is
        // then "3. Production / Machine Shop - remark", cut to 200 characters. Without one, the comment as before. A section
        // takes at most its maximum of photos, the team's photos of the milestone already stored included.
        // 2026-11-28: at a site tour milestone (1, and 3 since 2026-12-01), the lead consultant's site tour is refused unless, with the team's photos
        // of the milestone already stored, every section has its minimum (as SA/SubmitSiteTour; the whole tour comes with every
        // chunk). Co-consultants' photos stored before 2026-12-04 (when they could still send them) count with the team's.
        var zedId = request.zedId!.Trim();
        var sent = (request.siteTourPhotos ?? []).Where(p => !string.IsNullOrEmpty(p.photo)).ToList();
        var tour = SAController.SiteTourOf(sent.Select(p => (p.photoId, p.section)), request.siteTour?.Select(p => (p.photoId, p.section)));
        var milestone = await CurrentMilestoneAsync(zedId, certification, ct) ?? 0;
        var fullTour = IsSiteTourMilestone(milestone);
        var sections = fullTour || tour.Any(p => !string.IsNullOrWhiteSpace(p.Section)) ? await UnitSiteTourSectionsAsync(zedId, certification, ct) : [];
        // 2026-12-18 (the user): at a site tour milestone, no section for the unit's level = no site tour (the app offers none).
        if (fullTour && sections.Count == 0)
        {
            log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} ({Level}) has no site tour sections; refused", zedId, certification);
            return Fail(SAController.SiteTourNotRequired);
        }
        foreach (var p in tour)
            if (!string.IsNullOrWhiteSpace(p.Section) && SiteTourSections.Find(sections, p.Section) is null)
                return Fail(SAController.UnknownSiteTourSection);
        if (fullTour && request.siteTour is null)
        {
            log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} lead {SaId} sent the site tour without its photo list (older app)", zedId, request.saId);
            return Fail(SiteTourNeedsUpdate);
        }
        // 2026-12-01: a site tour taken again after Clear data (replaceOwn, with the whole tour) replaces the consultant's earlier
        // photos of the milestone: those not in the tour count nowhere, and are set aside once the tour passes the checks.
        var replaced = request.replaceOwn == true && request.siteTour is not null
            ? (await OwnSiteTourPhotosAsync(zedId, certification, milestone, request.saId ?? "", ct))
                .Select(r => r.PhotoId).Where(id => !string.IsNullOrEmpty(id) && !tour.Any(p => p.PhotoId == id)).Select(id => id!).Distinct().ToList()
            : [];
        if (sections.Count > 0)
        {
            var stored = (await SiteTourPhotosAsync(zedId, certification, milestone, ct)).Where(r => !replaced.Contains(r.PhotoId ?? "")).ToList();
            var counts = SiteTourSections.CountSubmitted(sections, stored, tour);
            if (sections.FirstOrDefault(t => counts[t.Id] > t.Max) is { } over)
            {
                log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} section {Section} over its maximum of {Max}", zedId, over.Id, over.Max);
                return Fail(SAController.TooManySiteTourPhotos(over));
            }
            if (fullTour && SiteTourSections.SubmitShortfall(sections, counts) is { } shortfall)
            {
                log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} refused, sections short of their photos: {Sections}", zedId,
                    string.Join(", ", SiteTourSections.Missing(sections, counts).Select(s => s.Id)));
                return Fail(shortfall);
            }
        }

        foreach (var id in replaced)
            await db.ExecuteSqlAsync(ReplaceSiteTourPhotoSql, new { AssessorId = Ansi(request.saId!.Trim()), ZedId = Ansi(zedId), Certification = Ansi(certification), PhotoId = Ansi(id) }, ct);
        if (replaced.Count > 0)
            log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} {SaId} took the site tour again; {Count} earlier photos replaced", zedId, request.saId, replaced.Count);

        // 2026-12-04 (audit M8): a chunk sent again (its answer was lost, or a later chunk was refused) is not stored twice: the
        // consultant's photos of the milestone already on the server are left out; a chunk of those alone is answered as saved.
        var already = (await OwnSiteTourPhotosAsync(zedId, certification, milestone, request.saId ?? "", ct))
            .Select(r => r.PhotoId).Where(id => !string.IsNullOrEmpty(id) && !replaced.Contains(id!)).Select(id => id!).ToHashSet(StringComparer.Ordinal);
        var resent = 0;
        var photos = PhotoTable();
        foreach (var p in request.siteTourPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            if (!string.IsNullOrEmpty(p.photoId) && already.Contains(p.photoId))
            {
                resent++;
                continue;
            }
            await KeepEarlierRoundAsync(request.zedId, certification, ct);
            var folder = storage.Folder("SaPhotos", request.zedId, certification, "SiteTour");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, ".jpg"), ct);
            var name = SiteTourSections.Find(sections, p.section) is { } section
                ? SiteTourSections.Name(SiteTourSections.Label(sections, section), p.comment) : p.comment;
            AddPhoto(photos, p.photoId, name, p.timeStamp, p.latitude, p.longitude);
        }
        if (resent > 0)
        {
            log.LogInformation("Consultancy SA/SubmitSiteTour: {ZedId} {SaId} sent {Count} site tour photo(s) already stored; left out", zedId, request.saId, resent);
            if (photos.Rows.Count == 0) return LegacyJson(new ServiceResponse { status = "1" });
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSiteTour), request.saId, request.zedId, request.certificationType, "SiteTour", photos, ct));
    });

    /// <summary>
    /// A no-op in the consultancy code (its save call is commented out): the stage checks run and success is returned.
    /// The milestone screens use SubmitBaselineDiagnostic and the three actions after it.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitParameter(SubmitParameterRequest request, CancellationToken ct) => Guarded(nameof(SubmitParameter), async () =>
    {
        if (await RefuseTeamWriteAsync(nameof(SubmitParameter), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        // The old code walked the requirements before doing nothing, and failed when there were none.
        if (request.allottedParameterObj?.requirements is null) return Fail(ErrorText);
        log.LogInformation("Consultancy SA/SubmitParameter for {ZedId} by {SaId}: no-op, as in the old service", request.zedId, request.saId);
        return LegacyJson(new ServiceResponse { status = "1" });
    });

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitOfiComments(SubmitOfiCommentsRequest request, CancellationToken ct) => Guarded(nameof(SubmitOfiComments), async () =>
    {
        if (await RefuseTeamWriteAsync(nameof(SubmitOfiComments), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        // 2026-12-04 (security review): a co-consultant comments on its own parameters only.
        if (await RefuseOthersParameterAsync(nameof(SubmitOfiComments), request.saId, request.zedId, request.certificationType, request.parameterCode, null, ct) is { } others)
            return others;

        return LegacyJson(await ExecAsync("SP_APP_SA_SAVE_OFI_COMMENTS", new
        {
            ZedId = request.zedId,
            AssessorId = request.saId,
            CertificationType = request.certificationType,
            ParameterId = request.parameterId,
            ParameterCode = request.parameterCode,
            OfiComments = request.ofiComments,
        }, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitStartAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitStartAssessment), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        // 2026-12-04 (security review): the opening meeting is the lead's (the app shows it to the lead only).
        if (await RefuseAsync(nameof(SubmitStartAssessment), request.saId, request.zedId, certification, Role.Lead, ct) is { } refused) return refused;
        // 2026-12-04: a retry (the app's queue sends the meeting again when the first answer was lost) succeeds when this
        // consultant's opening meeting of the current milestone is already recorded; nothing is saved twice.
        if (await MeetingRecordedAsync(nameof(SubmitStartAssessment), request, certification, "Open Meeting", ct)) return LegacyJson(new ServiceResponse { status = "1" });

        // 2026-12-14: no opening meeting before the milestone's scheduled date (ScheduledStart).
        if (await ScheduledStart.RefusalAsync(db, request.zedId, certification, ct) is { } early) return Fail(early);
        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (st.OpenMeetingSubmitted) return Fail(OpenSubmitted + request.zedId);
        // 2026-12-04: photo, remarks and a participant from the unit; the team always among the participants (ConsultancySAController.OpenMeeting.cs).
        var team = await MeetingTeamAsync(request.zedId!, certification, ct);
        if (CheckOpenMeeting(request, team, out var attended) is { } incomplete) return Fail(incomplete);

        var participants = Participants(attended);
        var photos = await SaveMeetingPhotosAsync(request, certification, ct);
        return LegacyJson(await SaveMeetingAsync(request, participants, photos, "Open Meeting", request.inputComment, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitEndAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEndAssessment), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        // userType 2 (co-consultant) records its final submit; anything else is the lead's closing meeting, which
        // completes the milestone (status 13), so the role sent must be the real one.
        var coConsultant = request.userType == 2;
        if (await RefuseAsync(nameof(SubmitEndAssessment), request.saId, request.zedId, certification, coConsultant ? Role.Co : Role.Lead, ct) is { } refused)
            return refused;
        // 2026-12-04: a retried final submit (co-consultant) or closing meeting (lead) succeeds when this consultant's row of
        // the current milestone is already recorded; nothing is saved twice.
        if (await MeetingRecordedAsync(nameof(SubmitEndAssessment), request, certification, coConsultant ? "Final Submit" : "Close Meeting", ct))
            return LegacyJson(new ServiceResponse { status = "1" });

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (coConsultant)
        {
            if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
            if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
            if (st.FinalSubmissionDone) return Fail(FinalDone + request.zedId);
            if (!st.AllParametersSyncedByCo) return Fail(NotSynced + request.zedId);
            if (SAController.CheckEndComment(request.endComment, co: true) is { } noComment) return Fail(noComment);
            return LegacyJson(await SaveMeetingAsync(request, null, null, "Final Submit", request.endComment, ct));
        }

        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (!st.AllParametersSyncedByLead) return Fail(NotSynced + request.zedId);
        if (!st.AllParametersSyncedByCo) return Fail(NotSynced + request.zedId);
        if (!st.FinalSubmissionDone) return Fail(FinalNotSynced + request.zedId);

        // V4: the closing meeting of a site tour milestone (1, and 3 since 2026-12-01) waits until every site tour section of the
        // unit has its minimum of photos (the team's, as stored for that milestone: milestone 1's never count at milestone 3).
        // The team's photos (since 2026-12-01 the site tour is the lead's only at milestones 1 and 3; a co-consultant's earlier
        // photos still count, none are needed).
        var zedId = request.zedId!.Trim();
        var milestone = await CurrentMilestoneAsync(zedId, certification, ct);
        if (IsSiteTourMilestone(milestone))
        {
            var sections = await UnitSiteTourSectionsAsync(zedId, certification, ct);
            var counts = SiteTourSections.Count(sections, (await SiteTourPhotosAsync(zedId, certification, milestone!.Value, ct)).Select(r => (r.PhotoId, r.Name)));
            if (SiteTourSections.Shortfall(sections, counts) is { } shortfall) return Fail(shortfall);
        }
        // 2026-12-01: milestone 3's closing meeting waits for the Owner Video Byte (video and owner photograph on the server).
        if (milestone == OwnerVideoMilestone && !await HasOwnerVideoAsync(zedId, certification, OwnerVideoMilestone, ct)) return Fail(OwnerVideoPending);
        if (SAController.CheckEndComment(request.endComment, co: false) is { } missing) return Fail(missing);

        var participants = Participants(request.endParticipants);
        var photos = await SaveMeetingPhotosAsync(request, certification, ct);
        return LegacyJson(await SaveMeetingAsync(request, participants, photos, "Close Meeting", request.endComment, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> CheckParameterSyncStatus(CheckParameterSyncStatusRequest request, CancellationToken ct) => Guarded(nameof(CheckParameterSyncStatus), async () =>
    {
        if (await RefuseAsync(nameof(CheckParameterSyncStatus), request.saId, request.zedId, request.certificationType, Role.TeamOrDfo, ct) is { } refused)
            return refused;
        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        return LegacyJson(new CheckParameterSyncStatusResponse
        {
            status = "1",
            AllParametersSynced = request.userType == 2 ? st.AllParametersSyncedByCo : st.AllParametersSyncedByLead,
        });
    });

    /// <summary>Changed in the consultancy code: the handholding baseline figures (SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO).</summary>
    [HttpPost]
    [DeviceBound(App, "saId", "userName", TokenRequired = true)]
    public Task<IActionResult> SubmitBasicInformation(BasicInfoConsultancyRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInformation), async () =>
    {
        // The procedure does not record who sent the figures; the sender named in the request must be on the unit.
        // 2026-12-04 (security review): basic information is the lead's (the app shows it to the lead only).
        if (await RefuseAsync(nameof(SubmitBasicInformation), First(request.saId, request.userName), request.zedId, request.certificationType, Role.Lead, ct) is { } refused)
            return refused;
        if (request.basicInformation is not { } info) return Fail("No data found.");
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;

        // Admin → App Forms: the Admin's fields (customFields) and, for builds that name the formVersion, the required fields.
        var appForm = await AppFormSubmission.CheckAsync(HttpContext, AppFormCatalogue.ConsultantBasicInfo, PortalSystem.Consultancy,
            request.customFields, request.formVersion, AppFormSubmission.Answers(info), ct, request.zedId, request.certificationType);
        if (appForm.Error is { } formError) return Fail(formError);
        appForm.FillOptionalGroups(info);

        // The old code read every group without a null check and failed (exception text) when one was missing; a group is
        // only required while one of its fields is (Admin → App Forms).
        if (info is not
            {
                occupationalSafety: { } safety, measurementOfTimelyDelivery: { } delivery, plannedMaintenanceCalibration: { } maintenance,
                energyManagement: { electrical: { } electrical, solar: { } solar, wind: { } wind, fossilFuel: { } fossil, gas: { } gas, others: { } others } energy,
                environmentManagement: { } env, humanResourceManagement: { } hr, measurementAnalysis: { } ma,
                naturalResourcesManagement: { } nrm, financialPerformance: { } fin,
            })
            return Fail(ErrorText);

        var result = await ExecAsync("SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO", new
        {
            RefId = RefId(),
            ZedId = request.zedId,
            CertificationType = request.certificationType,
            NumOfAccidents = safety.numOfAccidents,
            NumOfNearMisses = safety.numOfNearMisses,
            ManHoursLast = safety.manHoursLast,
            LostTimeInjuryFrequencyRate = safety.lostTimeInjuryFrequencyRate,
            NumOfDeliveries = delivery.numOfDeliveries,
            NumOfDeliveriesOnTimeInFull = delivery.numOfDeliveriesOnTimeInFull,
            MeanTimeToRepair = maintenance.meanTimeToRepair,
            MeanTimeBetweenFailure = maintenance.meanTimeBetweenFailure,
            Electrical_Unit = electrical.unit,
            Electrical_TotalConsumptionPercentage = electrical.totalConsumptionPercentage,
            Solar_Unit = solar.unit,
            Solar_TotalConsumptionPercentage = solar.totalConsumptionPercentage,
            Wind_Unit = wind.unit,
            Wind_TotalConsumptionPercentage = wind.totalConsumptionPercentage,
            FossilFuel_Unit = fossil.unit,
            FossilFuel_TotalConsumptionPercentage = fossil.totalConsumptionPercentage,
            Gas_Unit = gas.unit,
            Gas_TotalConsumptionPercentage = gas.totalConsumptionPercentage,
            Others_unit = others.unit,
            Others_TotalConsumptionPercentage = others.totalConsumptionPercentage,
            TotalCost = energy.totalCost,
            EnergyMgmtMeasuresTaken = energy.measuresTaken,
            Cox = env.cox,
            Nox = env.nox,
            Sox = env.sox,
            SuspendedParticulateMaterial = env.suspendedParticulateMaterial,
            TotalSuspendedSolid = env.totalSuspendedSolid,
            BiochemicalOxygenDemand = env.biochemicalOxygenDemand,
            SolidWaste = env.solidWaste,
            PlasticWaste = env.plasticWaste,
            EWaste = env.eWaste,
            HazardousWaste = env.hazardousWaste,
            NoiseLevel = env.noiseLevel,
            EnviMgmtMeasuresTaken = env.measuresTaken,
            EmployeesEngagedInActivities = hr.employeesEngagedInActivities,
            NoOfSuggestions = hr.noOfSuggestions,
            HrmMeasuresTaken = hr.measuresTaken,
            Defects = ma.defects,
            Rework = ma.rework,
            CustomerRejections = ma.customerRejections,
            NumberOfCustomerComplaints = ma.numberOfCustomerComplaints,
            NumberOfComplaintsResolved = ma.numberOfComplaintsResolved,
            CustomerSatisfactionLevel = ma.customerSatisfactionLevel,
            CostOfPoorQuality = ma.costOfPoorQuality,
            Water = nrm.water,
            Minerals = nrm.minerals,
            Wood = nrm.wood,
            Others = nrm.others,
            WaterRecycling = nrm.waterRecycling,
            WaterReuse = nrm.waterReuse,
            RainWaterHarvesting = nrm.rainWaterHarvesting,
            NoOfTreePlanted = nrm.noOfTreePlanted,
            NrmMeasuresTaken = nrm.measuresTaken,
            Turnover = fin.turnover,
            GrossProfit = fin.grossProfit,
        }, ct, whole: true); // it deletes the milestone's row, then writes the new one
        if (result.status == "1" && !await appForm.SaveAsync(request.zedId ?? "", request.certificationType ?? "", First(request.saId, request.userName) ?? "", log, ct))
            result = ServiceResponse.Fail(ErrorText);
        return LegacyJson(result);
    });

    /// <summary>The app names the consultant in saId (the old model read userName); either is taken.</summary>
    [HttpPost]
    [DeviceBound(App, "saId", "userName", TokenRequired = true)]
    public Task<IActionResult> SubmitBasicInfoPhotos(SubmitPhotosRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInfoPhotos), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(SubmitBasicInfoPhotos), First(request.saId, request.userName), request.zedId, certification, Role.Lead, ct) is { } refused) return refused;
        if (request.photos is null) return Fail("No photos found.");
        if (await RequireOpenAsync(request.zedId, request.certificationType, null, ct) is { } stage) return stage;

        foreach (var p in request.photos)
        {
            if (p?.photo is null) continue;
            await KeepEarlierRoundAsync(request.zedId, certification, ct);
            var folder = storage.Folder("SaPhotos", request.zedId, certification, "BasicInfo");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, p.isPdf ? ".pdf" : ".jpg"), ct);
        }
        return LegacyJson(new ServiceResponse { status = "1" });
    });

    /// <summary>Changed in the consultancy code: files go to SaPhotos/{zed}/{cert}/{sectionName} ("SiteTour" when empty).</summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitEvidences(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEvidences), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        var section = Section(string.IsNullOrEmpty(request.sectionName) ? "SiteTour" : request.sectionName);
        // 2026-12-04 (security review): the Owner Video Byte has its own call (SubmitOwnerVideo), which checks the milestone.
        if (section.StartsWith("Owner", StringComparison.OrdinalIgnoreCase) && OwnSectionCalls.Contains(section))
        {
            log.LogInformation("Consultancy SA/SubmitEvidences: {ZedId} {SaId} sent section {Section}; refused", request.zedId, request.saId, section);
            return Fail(PhotoSectionOwnCall);
        }
        // 2026-12-04 (security review): lead or co-consultant is read from the allotment, never from the userType sent. A
        // co-consultant is refused once its own Final Submit is recorded (RefuseTeamWriteAsync).
        if (await RefuseTeamWriteAsync(nameof(SubmitEvidences), request.saId, request.zedId, certification, Role.Team, ct) is { } refused)
            return refused;

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);

        if (request.addedEvidences is not { Count: > 0 } evidences) return LegacyJson(new ServiceResponse { status = "1" });
        // 2026-12-03 (the owner): an evidence name is at most 100 characters (EvidenceNames); nothing is stored otherwise.
        if (EvidenceNames.Problem(evidences.Where(p => !string.IsNullOrEmpty(p.photo)).Select(p => p.name)) is { } nameProblem)
        {
            log.LogInformation("Consultancy SA/SubmitEvidences: {ZedId} {SaId} sent an evidence name over {Max} characters; refused", request.zedId, request.saId, EvidenceNames.MaxLength);
            return Fail(nameProblem);
        }
        var photos = PhotoTable();
        foreach (var p in evidences)
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            await KeepEarlierRoundAsync(request.zedId, certification, ct);
            var folder = storage.Folder("SaPhotos", request.zedId, certification, section);
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, ".jpg"), ct);
            AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude);
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitEvidences), request.saId, request.zedId, request.certificationType, "Evidences", photos, ct));
    });

    // ------------------------------------------------------------------ New in the consultancy code

    /// <summary>
    /// One multipart file (form part <c>FormFile</c>) with its details as form fields, saved as
    /// SaPhotos/{zed}/{cert}/{sectionName}/{photoId}.jpg (.pdf when isPdf) and recorded with PhotoType = sectionName.
    /// 2026-12-04 (security review): only the sections the app sends here are taken (<see cref="PhotoSections"/>); the site
    /// tour and the Owner Video Byte have their own calls, which check the milestone. The milestone must be open (the old
    /// action had no stage check). A photo already recorded for another consultant is refused (its file is never
    /// overwritten); the caller's own photo sent again for the same section is a retry: the file is replaced and nothing is
    /// recorded twice.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "userName", TokenRequired = true)]
    public Task<IActionResult> SubmitPhotos(SubmitFileUploadRequest request, IFormFile? FormFile, CancellationToken ct) => Guarded(nameof(SubmitPhotos), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        var sent = Section(request.sectionName);
        if (OwnSectionCalls.Contains(sent))
        {
            log.LogInformation("Consultancy SA/SubmitPhotos: {ZedId} {User} sent section {Section}; refused", request.zedId, request.userName, sent);
            return Fail(PhotoSectionOwnCall);
        }
        // The stored name as the app spells it (PhotoType and folder), whatever the case sent.
        var section = PhotoSections.Keys.FirstOrDefault(k => string.Equals(k, sent, StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            log.LogInformation("Consultancy SA/SubmitPhotos: {ZedId} {User} sent unknown section {Section}; refused", request.zedId, request.userName, sent);
            return Fail(UnknownPhotoSection);
        }
        // The two trainings are the lead's (Training on Handholding since 2026-12-17); the milestone sections are the team's (a
        // co-consultant until its own Final Submit).
        if (await RefuseTeamWriteAsync(nameof(SubmitPhotos), request.userName, request.zedId, certification, PhotoSections[section] ? Role.Lead : Role.Team, ct) is { } refused)
            return refused;
        if (FormFile is null) return LegacyJson(new FileUploadResponse { status = "0", errorMessage = "No photos found." });
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.userName, ct) is { } stage) return stage;

        var response = new FileUploadResponse { status = "1" };
        if (FormFile.Length > 0)
        {
            var fileName = MobileStorage.FileName(request.photoId, request.isPdf ? ".pdf" : ".jpg");
            var retry = false;
            foreach (var row in await PhotoOwnersAsync(request.zedId!, certification, request.photoId, ct))
            {
                if (!Same(row.AssessorId, request.userName))
                {
                    log.LogWarning("Consultancy SA/SubmitPhotos: {ZedId} {User} sent photo {PhotoId}, already recorded for {Owner}; refused",
                        request.zedId, request.userName, request.photoId, row.AssessorId);
                    return Fail(PhotoOfAnotherRecord);
                }
                if (string.Equals(row.PhotoType?.Trim(), section, StringComparison.OrdinalIgnoreCase)) retry = true;
            }

            await KeepEarlierRoundAsync(request.zedId, certification, ct);
            var folder = storage.Folder("SaPhotos", request.zedId, certification, section);
            await storage.SaveAsync(FormFile, folder, fileName, ct);
            response.fileName = fileName;
            // Path.Combine on the old Windows server.
            response.filePath = string.Join('\\', MobileStorage.Segment(request.zedId), certification, section, fileName);
            if (retry)
            {
                log.LogInformation("Consultancy SA/SubmitPhotos: {ZedId} {User} sent photo {PhotoId} again; file replaced, not recorded twice",
                    request.zedId, request.userName, request.photoId);
                return LegacyJson(response);
            }

            var photos = PhotoTable();
            AddPhoto(photos, request.photoId, request.name, request.timeStamp, request.latitude, request.longitude);
            var saved = await SavePhotosAsync(nameof(SubmitPhotos), request.userName, request.zedId, request.certificationType, section, photos, ct);
            if (saved.status == "0") return LegacyJson(saved);
        }
        return LegacyJson(response);
    });

    /// <summary>The consultants who already have this photo id on the unit (SubmitPhotos), with the section stored.</summary>
    public const string PhotoOwnerSql =
        "SELECT AssessorId, PhotoType FROM dbo.SaPhotos WHERE ZedId=@ZedId AND Certification=@Certification AND PhotoId=@PhotoId;";

    public sealed class PhotoOwnerRow
    {
        public string? AssessorId { get; set; }
        public string? PhotoType { get; set; }
    }

    private async Task<IReadOnlyList<PhotoOwnerRow>> PhotoOwnersAsync(string zedId, string certification, string? photoId, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(photoId) ? [] :
        (await db.QuerySqlAsync<PhotoOwnerRow>(PhotoOwnerSql,
            new { ZedId = Ansi(zedId.Trim()), Certification = Ansi(certification.Trim()), PhotoId = Ansi(photoId.Trim()) }, ct)).ToList();

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitZedTrainingInfo(ZedTrainingInfoSubmissionRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitZedTrainingInfo), () => SaveTrainingAsync(nameof(SubmitZedTrainingInfo), request, "ZedTraining", Role.Lead, ct));

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitHouseholdingTrainingInfo(ZedTrainingInfoSubmissionRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitHouseholdingTrainingInfo), () => SaveTrainingAsync(nameof(SubmitHouseholdingTrainingInfo), request, "HouseholdingTraining", Role.Lead, ct));

    /// <summary>
    /// Old SubmitZedTrainingInfo helper. The old actions had their stage checks commented out; 2026-12-04 (security review):
    /// the milestone must be open, Training on ZED is the lead's (the app shows it to the lead only) and training on the
    /// handholding plan is the team's (a co-consultant until its own Final Submit).
    /// </summary>
    private async Task<IActionResult> SaveTrainingAsync(string action, ZedTrainingInfoSubmissionRequest request, string trainingType, Role role, CancellationToken ct)
    {
        if (await RefuseTeamWriteAsync(action, request.saId, request.zedId, request.certificationType, role, ct) is { } refused) return refused;
        if (request.trainingInfo is not { } info) return Fail("No data found.");
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        if (await MissingTrainingUploadsAsync(action, request, info, trainingType, ct) is { } missing) return Fail(missing);

        // Only the details are recorded; the files come through SubmitPhotos.
        var photos = PhotoTable();
        foreach (var p in info.trainingPhoto ?? [])
            AddPhoto(photos, p.photoId, "Training Photo", p.timeStamp, p.latitude, p.longitude, p.isPdf ? "pdf" : "jpg");
        foreach (var p in info.attendanceSheet ?? [])
            AddPhoto(photos, p.photoId, "Attendance Sheet", p.timeStamp, p.latitude, p.longitude, p.isPdf ? "pdf" : "jpg");

        var args = new DynamicParameters();
        args.Add("RefId", RefId());
        args.Add("AssessorId", request.saId);
        args.Add("ZedId", request.zedId);
        args.Add("CertificationType", request.certificationType);
        args.Add("TrainingTopic", info.trainingTopic);
        args.Add("TrainingDate", info.trainingDate);
        args.Add("TrainingTime", info.trainingTime);
        args.Add("Remarks", info.remarks);
        args.Add("TrainingType", trainingType);
        if (photos.Rows.Count > 0) args.Add("TrainingPhotos", photos.AsTableValuedParameter("DynamicPhotoList2"));
        return LegacyJson(await ExecAsync("SP_APP_SA_CONSULTANCY_TRAINING_INFO", args, ct, whole: true));
    }

    public const string TrainingPhotosMissing = "Please add the training photos and the attendance sheets.";
    public const string TrainingUploadsMissing = "Some training photos or attendance sheets have not reached the server. Please sync again.";

    /// <summary>
    /// The uploads of a training (SubmitPhotos, section = the screen's title), recorded in dbo.SaPhotos for this consultant.
    /// </summary>
    public const string TrainingUploadsSql =
        "SELECT DISTINCT LTRIM(RTRIM(PhotoId)) FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND AssessorId = @AssessorId " +
        "AND PhotoType = @Section AND LTRIM(RTRIM(PhotoId)) IN (SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(@Ids, ','));";

    /// <summary>
    /// 2026-12-17 (handholding test): a training was saved with an attendance sheet whose upload had been refused, so the record named
    /// a file the server never had. The app asks for a photo and an attendance sheet (isTrainingValid) and uploads them first; each
    /// must now be recorded for this consultant in the training's section. Null when all are there.
    /// </summary>
    private async Task<string?> MissingTrainingUploadsAsync(string action, ZedTrainingInfoSubmissionRequest request, ZedTrainingInfo info,
        string trainingType, CancellationToken ct)
    {
        static List<string> Ids(IEnumerable<PhotoInformation>? photos) =>
            (photos ?? []).Select(p => p.photoId?.Trim()).Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).ToList();
        var taken = Ids(info.trainingPhoto);
        var sheets = Ids(info.attendanceSheet);
        if (taken.Count == 0 || sheets.Count == 0) return TrainingPhotosMissing;
        var ids = taken.Concat(sheets).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var section = trainingType == "HouseholdingTraining" ? "Training on Handholding Implementation Plan" : "Training on ZED";
        var found = (await db.QuerySqlAsync<string>(TrainingUploadsSql, new
        {
            ZedId = Ansi(request.zedId!.Trim()), Certification = Ansi(request.certificationType!.Trim()), AssessorId = Ansi(request.saId!.Trim()),
            Section = Ansi(section),
            // 2026-12-26: the whole list. Ansi() cuts at 50 characters, one photo id is 36: every training was refused.
            Ids = new DbString { Value = string.Join(',', ids), IsAnsi = true, Length = -1 },
        }, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var absent = ids.Where(id => !found.Contains(id)).ToList();
        if (absent.Count == 0) return null;
        log.LogInformation("Consultancy SA/{Action}: {ZedId} {User} sent a training naming {Count} upload(s) not received ({Ids}); refused",
            action, request.zedId, request.saId, absent.Count, string.Join(',', absent));
        return TrainingUploadsMissing;
    }

    /// <summary>Gaps identified: conformance and remarks, bullets per requirement, photos from capturedEvidences.</summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitBaselineDiagnostic(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitBaselineDiagnostic), () => SaveParameterAsync(nameof(SubmitBaselineDiagnostic), request, "BaselineDiagnostic",
            r => (r.code, r.conformance), r => r.gapsIdentified, r => r.capturedEvidences, ct, checkpoints: true));

    /// <summary>
    /// Planned activities: Conformance carries estimatedTimeInDays; photos from addedEvidences and capturedEvidences.
    /// The procedure replaces a requirement's whole plan, but the web edits the same plan (milestone page; the baseline's
    /// checkpoint actions are added there): when the app sends the plan it started from (plannedActivitiesBase), what the web
    /// added or removed since is kept (<see cref="MergePlan"/>). Without it (older apps) the app's plan replaces it, as before.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitHandholdingActionPlan(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitHandholdingActionPlan), () => SaveParameterAsync(nameof(SubmitHandholdingActionPlan), request, "HandholdingActionPlan",
            r => (r.code, r.estimatedTimeInDays), r => r.plannedActivities, r => [.. r.addedEvidences ?? [], .. r.capturedEvidences ?? []], ct,
            prepare: MergeWebPlanAsync));

    /// <summary>
    /// 2026-11-16 (approved): the checkpoint answers of the baseline (milestone 1), checked and saved as on the milestone page
    /// (<see cref="HandholdingCheckpoints"/>; a baseline Partial / No adds its ticked actions to the action plan). Saved before the
    /// parameter, so a refused answer changes nothing; null when saved (or nothing to save). 2026-12-15: the progress reviews (2, 3)
    /// too (<see cref="SubmitProgressReview"/>), the actions being the actionable items completed.
    /// </summary>
    private async Task<string?> SaveCheckpointsAsync(SubmitParameterRequest request, IReadOnlyList<RequirementDetails> requirements, CancellationToken ct)
    {
        // An answer without a checkpoint id (an older app's shape) names nothing and is not kept.
        foreach (var r in requirements) r.checkpointAnswers = r.checkpointAnswers?.Where(a => a.id > 0).ToList();
        var answered = requirements.Where(r => r.checkpointAnswers is { Count: > 0 }).ToList();
        // 2026-12-30 (rule 59): a requirement without checkpoints answered Yes needs a photo too (sent now, or stored before).
        foreach (var r in requirements.Where(r => r.checkpointAnswers is not { Count: > 0 } && r.capturedEvidences is not { Count: > 0 }
            && CheckpointAnswers.Normalise(r.conformance) == CheckpointAnswers.Yes))
        {
            if (!await YesEvidenceRule.AppliesAsync(db, request.zedId!, request.certificationType!, log, ct, handholding: true)) break;
            if ((await db.QuerySqlAsync<HandholdingCheckpoints.CountRow>(HandholdingCheckpoints.PhotoCountSql,
                new { Id = (long)r.id, ZedId = Ansi(request.zedId!.Trim()), Certification = Ansi(request.certificationType!.Trim()) }, ct)).FirstOrDefault()?.Total is null or 0
                && !await YesEvidenceRule.HandholdingPhotoFreeAsync(db, request.zedId!, request.certificationType!, r.planRequirementId ?? r.id, [], log, ct))
                return $"Requirement {r.code}: Yes needs at least one evidence photo.";
        }
        if (answered.Count == 0) return null;
        var milestone = await CurrentMilestoneAsync(request.zedId!, request.certificationType!, ct) ?? 0;
        foreach (var r in answered)
        {
            var req = new CheckpointAnswers.SaveRequest(
                r.checkpointAnswers!.Select(a => new CheckpointAnswers.AnswerRequest(a.id, a.answer, a.actions, a.remarks) { PhotoIds = a.photoIds }).ToList(), null);
            var result = await HandholdingCheckpoints.SaveAsync(db, request.zedId!, request.certificationType!, milestone, r.planRequirementId ?? r.id, req,
                request.saId ?? "", log, ct, photoInRequest: r.capturedEvidences is { Count: > 0 },
                sent: r.capturedEvidences?.Where(p => !string.IsNullOrWhiteSpace(p.photoId)).Select(p => new HandholdingPhotos.Photo { PhotoId = p.photoId, Name = p.name }).ToList(),
                photoRowId: r.id);
            if (result.Problem is not null) return $"Requirement {r.code}: {result.Problem}";
            log.LogInformation("Consultant {SaId} answered the checkpoints of requirement {Id} of {ZedId} {Level} (milestone {Milestone}); {Added} action plan item(s) added",
                request.saId, r.planRequirementId ?? r.id, request.zedId, request.certificationType, milestone, result.Added);
        }
        return null;
    }

    /// <summary>The plan of a requirement in the current milestone (the rows SP_APP_SA_SAVE_PARAMETER replaces).</summary>
    public const string PlanSql =
        "SELECT BulletPoints FROM MsmeRequirementBullets WHERE ZedId = @ZedId AND CertificationType = @Certification " +
        "AND RequirementId = @RequirementId AND ReqType = 'HandholdingActionPlan' AND NcCount = (SELECT TOP 1 NcCount FROM MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL)";

    private sealed class PlanRow { public string? BulletPoints { get; init; } }

    /// <summary>The estimated days of a requirement's plan as they are now (set on the web, or sent before).</summary>
    public const string PlanDaysSql = "SELECT EstimatedTimeInDays FROM dbo.MsmeRequirements WHERE Id = @RequirementId AND ZedId = @ZedId;";

    private async Task MergeWebPlanAsync(SubmitParameterRequest request, IReadOnlyList<RequirementDetails> requirements, CancellationToken ct)
    {
        foreach (var r in requirements)
        {
            // 2026-12-26: a plan only begun on the phone comes with the closing; its blank days do not clear those given on the web.
            if (string.IsNullOrWhiteSpace(r.estimatedTimeInDays))
                r.estimatedTimeInDays = (await db.QuerySqlAsync<string?>(PlanDaysSql, new { RequirementId = (long)r.id, ZedId = Ansi(request.zedId!.Trim()) }, ct)).FirstOrDefault();
            if (r.plannedActivitiesBase is null) continue;
            var current = (await db.QuerySqlAsync<PlanRow>(PlanSql, new
            {
                ZedId = request.zedId, Certification = request.certificationType, RequirementId = Invariant(r.id),
            }, ct)).Select(p => p.BulletPoints ?? "").ToList();
            var merged = MergePlan(r.plannedActivities ?? [], r.plannedActivitiesBase, current);
            if (merged.Count != (r.plannedActivities?.Count ?? 0))
                log.LogInformation("Action plan of requirement {Id} of {ZedId}: {App} from the app, {Merged} kept with the web's changes",
                    r.id, request.zedId, r.plannedActivities?.Count ?? 0, merged.Count);
            r.plannedActivities = merged;
        }
    }

    /// <summary>
    /// Three-way merge of a requirement's plan (texts compared trimmed, ignoring case): the app's items, less those the web
    /// removed since the app's copy (in <paramref name="baseline"/>, gone from <paramref name="current"/>), then the items the
    /// web added since (in <paramref name="current"/>, not in <paramref name="baseline"/>). Items the consultant removed in the
    /// app stay removed; duplicates and blanks are dropped.
    /// </summary>
    public static List<string> MergePlan(IReadOnlyList<string?> app, IReadOnlyList<string?> baseline, IReadOnlyList<string?> current)
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        static string Key(string? s) => s?.Trim() ?? "";
        var baseSet = baseline.Select(Key).ToHashSet(cmp);
        var currentSet = current.Select(Key).ToHashSet(cmp);
        var seen = new HashSet<string>(cmp);
        var merged = new List<string>();
        foreach (var item in app.Select(Key))
            if (item.Length > 0 && !(baseSet.Contains(item) && !currentSet.Contains(item)) && seen.Add(item)) merged.Add(item);
        foreach (var item in current.Select(Key))
            if (item.Length > 0 && !baseSet.Contains(item) && seen.Add(item)) merged.Add(item);
        return merged;
    }

    /// <summary>RequirementCode carries the rationale and Conformance the fixed text "Conformance"; photos from addedEvidences.</summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitTechnologyIntervention(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitTechnologyIntervention), () => SaveParameterAsync(nameof(SubmitTechnologyIntervention), request, "TechnologyIntervention",
            r => (r.technologyInterventionRationale, "Conformance"), r => r.suggestedTechnologyIntervention, r => r.addedEvidences, ct));

    /// <summary>
    /// Conformance carries isProposedActivityCompleted; no bullets; photos from capturedEvidences.
    /// 2026-12-15 (the user, approved design): each checkpoint is answered again ("Is proposed activity completed", with its
    /// actionable items Completed / Pending; <see cref="CheckpointAnswers.Check"/>) and saved before the parameter, as the baseline;
    /// the requirement's answer follows them in the app (all Yes = Yes, all No = No, else Partial). A Yes needs a photo with it.
    /// An older app (2026-12-14 to 15) sends the requirement's answer only, which is still taken.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitProgressReview(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitProgressReview), () => SaveParameterAsync(nameof(SubmitProgressReview), request, "ProgressReview",
            r => (r.code, CheckpointAnswers.Normalise(r.isProposedActivityCompleted) ?? r.isProposedActivityCompleted), _ => null, r => r.capturedEvidences, ct,
            checkpoints: true, validate: async (rs, parameterCode) =>
            {
                if (ProgressReviewProblem(rs, parameterCode) is null) return null;
                // 2026-12-30 (rule 63): a requirement with only optional evidences may be Yes without a photo, in a handholding begun since.
                var free = new HashSet<int>();
                foreach (var r in rs.Where(r => !HasEvidencePhoto(r) && CheckpointAnswers.Normalise(r.isProposedActivityCompleted) == CheckpointAnswers.Yes))
                    if (await YesEvidenceRule.HandholdingPhotoFreeAsync(db, request.zedId!, request.certificationType!, r.planRequirementId ?? r.id,
                        (r.checkpointAnswers ?? []).Select(a => a.id).ToList(), log, ct)) free.Add(r.id);
                return ProgressReviewProblem(rs, parameterCode, free);
            }));

    private static bool HasEvidencePhoto(RequirementDetails r) => r.capturedEvidences?.Any(p => !string.IsNullOrEmpty(p.photoId)) == true;

    /// <summary>The first requirement of a progress review that may not be saved (<see cref="HandholdingCheckpoints.ProposedActivityProblem"/>), else null.</summary>
    public static string? ProgressReviewProblem(IReadOnlyList<RequirementDetails> requirements, string? parameterCode = null,
        IReadOnlySet<int>? photoFree = null) => requirements
        .Select(r => HandholdingCheckpoints.ProposedActivityProblem(RequirementLabel(parameterCode, r.code), r.isProposedActivityCompleted,
            HasEvidencePhoto(r) || photoFree?.Contains(r.id) == true))
        .FirstOrDefault(p => p is not null);

    /// <summary>
    /// 2026-12-17 (handholding test: "Requirement 1" named no requirement): the requirement as the app and the page show it, the
    /// parameter's code before the requirement's ("1.1"); a code already in that form is kept.
    /// </summary>
    public static string? RequirementLabel(string? parameterCode, string? requirementCode)
    {
        var code = requirementCode?.Trim();
        var parameter = parameterCode?.Trim();
        return string.IsNullOrEmpty(code) || code.Contains('.') || string.IsNullOrEmpty(parameter) ? code : parameter + "." + code;
    }

    /// <summary>The consultant each section row of a parameter is allotted to, at the unit's current milestone.</summary>
    public const string ParameterOwnerSql =
        "SELECT AssessorId FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Level AND SectionCode = @Code AND NcCount = " + CurrentNcCount + ";";

    /// <summary>The requirement rows of a parameter (every milestone: a plan requirement id names an earlier milestone's row).</summary>
    public const string ParameterRequirementsSql =
        "SELECT Id FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @Level AND SectionCode = @Code;";

    /// <summary>
    /// 2026-12-04 (security review): null for the lead (it may save any parameter, as today); for a co-consultant, refused
    /// (<see cref="NotYourParameter"/>) unless the parameter is allotted to it at the current milestone (MsmeSections.AssessorId)
    /// and every requirement id sent belongs to that parameter.
    /// </summary>
    private async Task<IActionResult?> RefuseOthersParameterAsync(string action, string? userId, string? zedId, string? certification, string? parameterCode,
        IEnumerable<long>? requirementIds, CancellationToken ct)
    {
        if (!CoOnly(await RolesAsync(userId, zedId, certification, ct))) return null;
        var code = parameterCode?.Trim() ?? "";
        var args = new { ZedId = Ansi(zedId!.Trim()), Level = Ansi(certification!.Trim()), Code = Ansi(code) };
        var owners = await db.QuerySqlAsync<string?>(ParameterOwnerSql, args, ct);
        if (code.Length == 0 || !owners.Any(o => Same(o, userId)))
        {
            log.LogWarning("Consultancy SA/{Action}: co-consultant {User} sent parameter {Code} of {ZedId} {Level}, allotted to another consultant; refused",
                action, userId, code, zedId, certification);
            return Fail(NotYourParameter);
        }
        if (requirementIds is null) return null;
        var ids = requirementIds.Where(i => i > 0).ToHashSet();
        if (ids.Count == 0) return null;
        var own = (await db.QuerySqlAsync<long>(ParameterRequirementsSql, args, ct)).ToHashSet();
        if (ids.All(own.Contains)) return null;
        log.LogWarning("Consultancy SA/{Action}: co-consultant {User} sent requirements of {ZedId} {Level} outside parameter {Code}; refused",
            action, userId, zedId, certification, code);
        return Fail(NotYourParameter);
    }

    /// <summary>
    /// SP_APP_SA_SAVE_PARAMETER with @Phototype naming the milestone screen: @RequirementsList (DynamicRequirementsList1)
    /// always, @PhotoList (photo ids only; the files came through SubmitPhotos) and @BulletList (DynamicParticipants:
    /// Name = requirement id, Designation = bullet text) only when they have rows, as before.
    /// </summary>
    private async Task<IActionResult> SaveParameterAsync(string action, SubmitParameterRequest request, string type,
        Func<RequirementDetails, (string? Code, string? Conformance)> fields, Func<RequirementDetails, List<string>?> bullets,
        Func<RequirementDetails, List<PhotoInformation>?> evidences, CancellationToken ct,
        Func<SubmitParameterRequest, IReadOnlyList<RequirementDetails>, CancellationToken, Task>? prepare = null, bool checkpoints = false,
        Func<IReadOnlyList<RequirementDetails>, string?, Task<string?>>? validate = null)
    {
        if (await RefuseTeamWriteAsync(action, request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        if (request.allottedParameterObj is not { requirements: { } requirements } parameter) return Fail(ErrorText);
        // 2026-12-04 (security review): a co-consultant saves only the parameters allotted to it, and only their requirements
        // (the lead saves any parameter, as ZED SA's SAController).
        var requirementIds = requirements.SelectMany(r => r.planRequirementId is { } plan ? new[] { (long)r.id, plan } : [(long)r.id]);
        if (await RefuseOthersParameterAsync(action, request.saId, request.zedId, request.certificationType, parameter.parameterCode, requirementIds, ct) is { } others)
            return others;
        if (await OtherMilestoneAsync(action, request, type, parameter.parameterCode, requirements, ct)) return Fail(OtherMilestoneAnswers);
        if (validate is not null && await validate(requirements, parameter.parameterCode) is { } invalid)
        {
            log.LogWarning("Consultancy SA/{Action}: {Problem} ({ZedId} {Level}, parameter {Code}); refused", action, invalid, request.zedId, request.certificationType, parameter.parameterCode);
            return Fail(invalid);
        }
        if (prepare is not null) await prepare(request, requirements, ct);
        if (checkpoints && await SaveCheckpointsAsync(request, requirements, ct) is { } problem) return Fail(problem);

        var reqs = Table("RequirementId", "RequirementCode", "Conformance", "AssessorRemarks");
        var photos = PhotoTable();
        var bulletRows = ParticipantTable();
        foreach (var r in requirements)
        {
            var id = Invariant(r.id);
            var (code, conformance) = fields(r);
            AddRow(reqs, id, code ?? "", conformance, r.comments ?? "");
            foreach (var b in bullets(r) ?? []) AddRow(bulletRows, id, b ?? "");
            foreach (var p in evidences(r) ?? [])
                if (!string.IsNullOrEmpty(p.photoId))
                    AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude, id);
        }
        if (reqs.Rows.Count == 0) return EmptyList(action);

        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("AssessorId", request.saId);
        args.Add("CertificationType", request.certificationType);
        args.Add("ParameterId", parameter.parameterId);
        args.Add("ParameterCode", parameter.parameterCode);
        args.Add("PhotoType", type);
        args.Add("RequirementsList", reqs.AsTableValuedParameter("DynamicRequirementsList1"));
        if (photos.Rows.Count > 0) args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        if (bulletRows.Rows.Count > 0) args.Add("BulletList", bulletRows.AsTableValuedParameter("DynamicParticipants"));
        // 2026-12-26: the procedure replaces only the lists and photos sent; those the consultant removed go here, in one transaction with it.
        var noPhotos = requirements.Where(r => type is "BaselineDiagnostic" or "ProgressReview" && (evidences(r)?.Count ?? -1) == 0
            && fields(r).Conformance is { } given && CheckpointAnswers.Normalise(given) == CheckpointAnswers.No).Select(r => (long)r.id).ToList();
        var noItems = requirements.Where(r => (bullets(r) ?? []).Count == 0
            && (type == "BaselineDiagnostic" && CheckpointAnswers.Normalise(r.conformance) == CheckpointAnswers.Yes
                || type == HandholdingCheckpoints.HandholdingActionPlan && r.plannedActivitiesBase is not null)).Select(r => (long)r.id).ToList();
        if (noPhotos.Count == 0 && noItems.Count == 0) return LegacyJson(await ExecAsync("SP_APP_SA_SAVE_PARAMETER", args, ct, whole: true));
        try
        {
            await db.InTransactionAsync(async tx =>
            {
                await tx.ExecuteSqlAsync(RemovedItemsSql, new
                {
                    ZedId = Ansi(request.zedId!.Trim()), Level = Ansi(request.certificationType!.Trim()), Type = Ansi(type),
                    Photos = JsonSerializer.Serialize(noPhotos), Items = JsonSerializer.Serialize(noItems),
                }, ct);
                await tx.ExecuteProcAsync("SP_APP_SA_SAVE_PARAMETER", args, ct);
            }, ct);
            return LegacyJson(new ServiceResponse { status = "1" });
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "SP_APP_SA_SAVE_PARAMETER failed");
            return Fail(ErrorText);
        }
    }

    /// <summary>
    /// 2026-12-26: a requirement's items removed on the phone. Photos: the answer changed to No, where none is asked, and none was
    /// sent (any other answer without photos may have them on the server only, after a reinstall, so those stay). List items: the gaps
    /// of a baseline now answered Yes, and an action plan emptied (merged with the web's first).
    /// </summary>
    public const string RemovedItemsSql =
        "DECLARE @Nc int = " + CurrentNcCount + ";\n" +
        "DELETE P FROM dbo.SaRequirementPhotos P INNER JOIN dbo.MsmeRequirements R ON R.Id = P.RequirementId AND R.ZedId = P.ZedId " +
        "LEFT JOIN dbo.MsmeRequirements L ON L.ZedId = R.ZedId AND L.SectionType = R.SectionType AND L.SectionCode = R.SectionCode AND L.RequirementId = R.RequirementId AND L.NcCount = 1 " +
        "WHERE P.ZedId = @ZedId AND P.Certification = @Level AND P.PhotoType = @Type AND P.NcCount = @Nc AND R.Id IN (SELECT CAST(value AS int) FROM OPENJSON(@Photos)) " +
        "AND CASE WHEN @Type = 'BaselineDiagnostic' THEN R.SaConformance WHEN @Nc = 2 THEN L.IsProposedActivityCompleted ELSE L.IsProposedActivityCompleted2 END IN ('Yes', 'Partial', 'True');\n" +
        "DELETE FROM dbo.MsmeRequirementBullets WHERE ZedId = @ZedId AND CertificationType = @Level AND ReqType = @Type AND NcCount = @Nc " +
        "AND RequirementId IN (SELECT CAST(value AS varchar(20)) FROM OPENJSON(@Items));";

    /// <summary>SA/Submit... of a parameter: the answers are of another milestone or application of the unit.</summary>
    public const string OtherMilestoneAnswers =
        "These answers belong to another milestone of this unit, so they are not saved. Please remove this unit from the phone with Clear data, " +
        "open it again and answer the parameter again.";

    /// <summary>
    /// The requirement ids of a save that are not the parameter's rows for this unit, level and current milestone (the rows
    /// SA/Assessment sends), and the plan ids that are not its milestone 1 rows.
    /// </summary>
    public const string OtherRequirementsSql =
        "SELECT CAST(J.value AS bigint) FROM OPENJSON(@Ids) J WHERE NOT EXISTS (SELECT 1 FROM dbo.MsmeRequirements R WHERE R.Id = CAST(J.value AS bigint) " +
        "AND R.ZedId = @ZedId AND R.SectionType = @Level AND R.SectionCode = @Code AND R.NcCount = " + CurrentNcCount + ") " +
        "UNION SELECT CAST(J.value AS bigint) FROM OPENJSON(@Plans) J WHERE NOT EXISTS (SELECT 1 FROM dbo.MsmeRequirements R WHERE R.Id = CAST(J.value AS bigint) " +
        "AND R.ZedId = @ZedId AND R.SectionType = @Level AND R.SectionCode = @Code AND R.NcCount = 1);";

    /// <summary>
    /// 2026-12-26 (as ZED SA): answers kept on the phone from another milestone or application are refused; the procedure saved none
    /// of them (or filed their photos and gaps under the current milestone), and the app took its "1" as saved. The baseline, the
    /// action plan and the technology intervention belong to milestone 1, the progress reviews to 2 and 3.
    /// </summary>
    private async Task<bool> OtherMilestoneAsync(string action, SubmitParameterRequest request, string type, string? parameterCode,
        IReadOnlyList<RequirementDetails> requirements, CancellationToken ct)
    {
        var (zedId, level) = (request.zedId!.Trim(), request.certificationType!.Trim());
        var milestone = await CurrentMilestoneAsync(zedId, level, ct);
        var wrong = milestone is { } m && (type == "ProgressReview") == (m == 1);
        IReadOnlyList<long> unknown = wrong ? [] : await db.QuerySqlAsync<long>(OtherRequirementsSql, new
        {
            ZedId = Ansi(zedId), Level = Ansi(level), Code = Ansi(parameterCode?.Trim()),
            Ids = JsonSerializer.Serialize(requirements.Select(r => (long)r.id).Distinct()),
            Plans = JsonSerializer.Serialize(requirements.Where(r => r.planRequirementId is > 0 && r.planRequirementId != r.id).Select(r => r.planRequirementId!.Value).Distinct()),
        }, ct);
        if (!wrong && unknown.Count == 0) return false;
        log.LogWarning("Consultancy SA/{Action}: {User} sent parameter {Code} of {ZedId} {Level} for another milestone (now {Milestone}; requirements {Ids}); refused",
            action, request.saId, parameterCode, zedId, level, milestone, string.Join(", ", unknown));
        return true;
    }

    /// <summary>
    /// Daily attendance: the selfie is the multipart part <c>files</c>, its details the JSON text in <c>selfieMetadata</c>.
    /// Saved as Attendance/{zed}/{cert}/{photoId}.jpg (the portal reads .jpg; the old code kept the client's extension,
    /// finding #91). Used by consultants and by the TU verifier (the procedure links the row to the TU application).
    /// 2026-12-04 (security review): once the closing meeting is submitted (for a co-consultant: once its own Final Submit is
    /// recorded) only the punch-out of a day already punched in is taken; the app punches out after the closing meeting of the
    /// same day. The TU verifier (DFO only) is not checked here: its visit is after the milestones.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitAttendance(SubmitAttendanceRequest request, IFormFile? files, IFormFile? turned, CancellationToken ct) => Guarded(nameof(SubmitAttendance), async () =>
    {
        // 2026-12-14: an app below the Admin's minimum version is asked to update (it keeps the punch and sends it once updated).
        if (await AppVersionGate.PunchRefusalAsync(HttpContext, AppVersionGate.Consultant, ct) is { } update)
            return LegacyJson(new ServiceResponse { status = "2", errorMessage = update });
        var certification = RequireCertification(request.certificationType);
        var roles = await RolesAsync(request.saId, request.zedId, certification, ct);
        if (!Has(roles, Role.TeamOrDfo)) return NotAllotted(nameof(SubmitAttendance), request.saId, request.zedId);
        PhotoInformation? selfie = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(request.selfieMetadata))
                selfie = JsonSerializer.Deserialize<PhotoInformation>(request.selfieMetadata, Zed.Core.Mobile.LegacyJson.Read);
        }
        catch (JsonException)
        {
            selfie = null;
        }
        // 2026-12-26: a punch out goes with its punch in of the same day, also when it reaches the server later.
        var punchIn = Has(roles, Role.Team) && !ScheduledStart.IsPunchIn(request.attendanceType)
            ? await PunchInOfAsync(request, certification, selfie?.timeStamp, ct) : null;
        if (Has(roles, Role.Team) && await RefuseClosedAttendanceAsync(request, certification, CoOnly(roles), punchIn is not null, ct) is { } closed) return closed;
        // 2026-12-14: no punch-in before the milestone's scheduled date (ScheduledStart); the TU verifier's visit is not held.
        if (Has(roles, Role.Team) && ScheduledStart.IsPunchIn(request.attendanceType)
            && await ScheduledStart.RefusalAsync(db, request.zedId, certification, ct) is { } early) return Fail(early);
        if (files is null || files.Length <= 0) return Fail("Consultant selfie data not found.");

        // The old code failed on a missing or unreadable selfieMetadata (exception text).
        if (selfie is null || string.IsNullOrWhiteSpace(selfie.photoId)) return Fail(ErrorText);
        // 2026-12-19 (security audit M-01): the phone's time within the server's window, when set (PunchClock).
        if (PunchClock.Refusal(HttpContext.RequestServices.GetService<IConfiguration>(), selfie.timeStamp, PunchClock.IndiaNow, log) is { } clock)
            return Fail(clock);

        await KeepEarlierRoundAsync(request.zedId, certification, ct);
        var folder = storage.Folder("Attendance", request.zedId, certification);
        await storage.SaveAsync(files, folder, MobileStorage.FileName(selfie.photoId, ".jpg"), ct);

        ResultSets sets;
        try
        {
            var args = new DynamicParameters();
            args.Add("RefId", RefId());
            args.Add("ZedId", request.zedId);
            args.Add("AssessorId", request.saId);
            args.Add("CertificationType", request.certificationType);
            args.Add("AttendanceType", request.attendanceType);
            args.Add("Comments", request.comments);
            args.Add("PhotoId", selfie.photoId);
            args.Add("Latitude", selfie.latitude);
            args.Add("Longitude", selfie.longitude);
            args.Add("TimeStamp", selfie.timeStamp);
            // The punch in's milestone when another one has started since (migration 0289).
            if (punchIn?.MileStoneNo is { } day && day != await CurrentMilestoneAsync(request.zedId!.Trim(), certification, ct)) args.Add("MileStone", day);
            sets = await db.QueryProcMultipleAsync("SP_APP_SA_INSERT_DAILY_ATTENDANCE", args, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_APP_SA_INSERT_DAILY_ATTENDANCE failed");
            return Fail(ErrorText);
        }
        // The procedure answers one row: Status, Message (read by position in the old code).
        if (sets.Count == 0 || sets[0].Count == 0) return Fail(ErrorText);
        var values = sets[0][0].Values.ToList();
        var answer = new ServiceResponse
        {
            status = values.Count > 0 ? Convert.ToString(values[0], System.Globalization.CultureInfo.InvariantCulture) : null,
            errorMessage = values.Count > 1 ? Convert.ToString(values[1], System.Globalization.CultureInfo.InvariantCulture) : null,
        };
        // 2026-12-04: the selfie's face check stored on the punch (never refuses it; see FaceChecks). The attempts are the higher
        // of the app's number and the server's count of this consultant's CheckFace calls (security review), counted afresh after.
        if (answer.status == "1")
        {
            var attempts = Math.Max(request.faceAttempts ?? 0, FaceChecksCounted(request.saId));
            await FaceChecks.RecordPunchAsync(HttpContext, db, Zed.Core.Faces.FacePunch.ConsultantTable, files, turned, storage.MaxFileBytes, request.zedId,
                request.certificationType, request.saId?.Trim(), selfie.photoId, attempts > 0 ? attempts : request.faceAttempts, log, ct);
            ResetFaceChecks(request.saId);
        }
        return LegacyJson(answer);
    });

    /// <summary>The consultant's punches in (LOGIN) on the unit, every milestone, newest first.</summary>
    public const string PunchInsSql =
        "SELECT MileStoneNo, Timestamp AS TakenAt, CreatedDate FROM dbo.ConsultantDailyAttendance WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND ConsultantId = @ConsultantId AND AttendanceType = 'LOGIN' ORDER BY Id DESC;";

    public sealed class PunchInRow
    {
        public int? MileStoneNo { get; init; }
        public string? TakenAt { get; init; }
        public DateTime? CreatedDate { get; init; }
    }

    /// <summary>
    /// The latest punch in of the day the punch out was taken (its own time, not the server's: 2026-12-26, one taken offline and sent
    /// after midnight, or after the next milestone started, belongs to that day and its milestone). Null when there is none.
    /// </summary>
    private async Task<PunchInRow?> PunchInOfAsync(SubmitAttendanceRequest request, string certification, string? timeStamp, CancellationToken ct)
    {
        var day = (PunchClock.Taken(timeStamp) ?? DateTime.Now).Date;
        var rows = await db.QuerySqlAsync<PunchInRow>(PunchInsSql, new
        {
            ZedId = Ansi(request.zedId!.Trim()), Certification = Ansi(certification.Trim()), ConsultantId = Ansi(request.saId!.Trim()),
        }, ct);
        return rows.FirstOrDefault(r => (PunchClock.Taken(r.TakenAt) ?? r.CreatedDate)?.Date == day);
    }

    /// <summary>
    /// Null while the milestone is open for the consultant's attendance; after the closing meeting (a co-consultant: after its
    /// own Final Submit) only a LOGOUT of a day already punched in is taken, anything else refused with the file's texts.
    /// </summary>
    private async Task<IActionResult?> RefuseClosedAttendanceAsync(SubmitAttendanceRequest request, string certification, bool coOnly, bool punchedIn, CancellationToken ct)
    {
        string? refusal = null;
        if ((await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct)).ClosingMeetingSubmitted) refusal = Closed + request.zedId;
        else if (coOnly && await OwnMeetingRecordedAsync(request.zedId!, certification, request.saId!, "Final Submit", ct)) refusal = FinalSubmitDone + request.zedId;
        if (refusal is null) return null;

        var punchOut = string.Equals(request.attendanceType?.Trim(), "LOGOUT", StringComparison.OrdinalIgnoreCase);
        if (punchOut && punchedIn) return null;
        log.LogInformation("Consultancy SA/SubmitAttendance: {ZedId} {SaId} {Type} after the milestone's work ended; refused",
            request.zedId, request.saId, request.attendanceType);
        return Fail(refusal);
    }

    // ------------------------------------------------------------------ Meeting helpers

    /// <summary>
    /// 1 when the consultant's meeting row of a type (Open Meeting, Close Meeting, Final Submit) is already recorded for the
    /// unit's current milestone (the NcCount SP_SA_APP_INSERT_OPEN_MEETING writes: SiteAssessorId set, SaCertificateNo empty).
    /// </summary>
    public const string MeetingRecordedSql =
        "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Meetings WHERE ZedId = @ZedId AND CertificationType = @Certification " +
        "AND AssessorId = @AssessorId AND MeetingType = @MeetingType AND NcCount = (SELECT TOP (1) NcCount FROM dbo.MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL)) THEN 1 ELSE 0 END;";

    private async Task<bool> MeetingRecordedAsync(string action, SubmitAssessmentRequest request, string certification, string meetingType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.zedId) || string.IsNullOrWhiteSpace(request.saId)) return false;
        var recorded = (await db.QuerySqlAsync<int>(MeetingRecordedSql, new
        {
            ZedId = Ansi(request.zedId.Trim()), Certification = Ansi(certification), AssessorId = Ansi(request.saId.Trim()), MeetingType = Ansi(meetingType),
        }, ct)).FirstOrDefault() == 1;
        if (recorded)
            log.LogInformation("Consultancy SA/{Action}: {ZedId} {SaId} sent the {MeetingType} again; already recorded, answered as saved",
                action, request.zedId, request.saId, meetingType);
        return recorded;
    }

    private async Task<DataTable> SaveMeetingPhotosAsync(SubmitAssessmentRequest request, string certification, CancellationToken ct)
    {
        var photos = PhotoTable();
        foreach (var p in request.assessmentPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            await KeepEarlierRoundAsync(request.zedId, certification, ct);
            var folder = storage.Folder("SaPhotos", request.zedId, certification);
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.name + "_" + p.photoId, ".jpg"), ct);
            AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude);
        }
        return photos;
    }

    private Task<ServiceResponse> SaveMeetingAsync(SubmitAssessmentRequest request, DataTable? participants, DataTable? photos,
        string photoType, string? comments, CancellationToken ct)
    {
        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("AssessorId", request.saId);
        args.Add("CertificationType", request.certificationType);
        args.Add("PhotoType", photoType);
        args.Add("Latitude", request.latitude);
        args.Add("Longitude", request.longitude);
        args.Add("Comments", comments);
        if (participants is { Rows.Count: > 0 }) args.Add("ParticipantsList", participants.AsTableValuedParameter("DynamicParticipants"));
        if (photos is { Rows.Count: > 0 }) args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        // 2026-12-26 (as ZED SA): all of the meeting or nothing. The meeting's row is the procedure's first write; when a later one
        // failed, the app's retry was answered as saved (MeetingRecordedAsync) without the participants, the photos or the new status.
        // 2026-12-30: with it, the mark of an outside picture the app could not confirm as real (OutsidePictures).
        return ExecAsync("SP_SA_APP_INSERT_OPEN_MEETING", args, ct, whole: true, also: async tx =>
        {
            foreach (var p in request.assessmentPhotos ?? [])
                if (p.notConfirmedReal == true && photoType == "Open Meeting" && OutsidePictures.IsOutside(p.name) && !string.IsNullOrWhiteSpace(p.photoId))
                    await tx.ExecuteSqlAsync(OutsidePictures.MarkSql, new { ZedId = request.zedId, PhotoId = p.photoId }, ct);
        });
    }

    private static DataTable Participants(List<Participant>? participants)
    {
        var table = ParticipantTable();
        foreach (var p in participants ?? []) AddRow(table, p.name, p.designation ?? "");
        return table;
    }
}
