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

/// <summary>The consultant app's writes. Every one checks the allotment first, then the old stage checks.</summary>
public sealed partial class ConsultancySAController
{
    // ------------------------------------------------------------------ Actions also in the main SA app

    [HttpPost]
    [DeviceBound(App, "saId")]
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

        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("CertificationType", request.certificationType);
        args.Add("AllotList", list.AsTableValuedParameter("DynamicSectionAllot"));
        return LegacyJson(await ExecAsync("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR", args, ct));
    });

    /// <summary>Changed in the consultancy code: only the database row is saved (from <c>selfie</c>); no file.</summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitSelfie(SubmitSelfieImageRequest request, CancellationToken ct) => Guarded(nameof(SubmitSelfie), async () =>
    {
        if (await RefuseAsync(nameof(SubmitSelfie), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        if (request.selfie is not { } selfie) return Fail(ErrorText);

        var photos = PhotoTable();
        AddPhoto(photos, selfie.photoId, selfie.name, selfie.timeStamp, selfie.latitude, selfie.longitude);
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSelfie), request.saId, request.zedId, request.certificationType, "Selfie", photos, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitSiteTour(SubmitSiteTourRequest request, CancellationToken ct) => Guarded(nameof(SubmitSiteTour), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(SubmitSiteTour), request.saId, request.zedId, certification, Role.Team, ct) is { } refused) return refused;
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
        // chunk). The co-consultant's photos join the team's without that rule.
        var zedId = request.zedId!.Trim();
        var sent = (request.siteTourPhotos ?? []).Where(p => !string.IsNullOrEmpty(p.photo)).ToList();
        var tour = SAController.SiteTourOf(sent.Select(p => (p.photoId, p.section)), request.siteTour?.Select(p => (p.photoId, p.section)));
        var milestone = await CurrentMilestoneAsync(zedId, certification, ct) ?? 0;
        var lead = await IsAllottedAsync(request.saId, zedId, certification, Role.Lead, ct) && IsSiteTourMilestone(milestone);
        var sections = lead || tour.Any(p => !string.IsNullOrWhiteSpace(p.Section)) ? await UnitSiteTourSectionsAsync(zedId, certification, ct) : [];
        foreach (var p in tour)
            if (!string.IsNullOrWhiteSpace(p.Section) && SiteTourSections.Find(sections, p.Section) is null)
                return Fail(SAController.UnknownSiteTourSection);
        if (lead && request.siteTour is null)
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
            if (lead && SiteTourSections.SubmitShortfall(sections, counts) is { } shortfall)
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

        var photos = PhotoTable();
        foreach (var p in request.siteTourPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, certification, "SiteTour");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, ".jpg"), ct);
            var name = SiteTourSections.Find(sections, p.section) is { } section
                ? SiteTourSections.Name(SiteTourSections.Label(sections, section), p.comment) : p.comment;
            AddPhoto(photos, p.photoId, name, p.timeStamp, p.latitude, p.longitude);
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSiteTour), request.saId, request.zedId, request.certificationType, "SiteTour", photos, ct));
    });

    /// <summary>
    /// A no-op in the consultancy code (its save call is commented out): the stage checks run and success is returned.
    /// The milestone screens use SubmitBaselineDiagnostic and the three actions after it.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitParameter(SubmitParameterRequest request, CancellationToken ct) => Guarded(nameof(SubmitParameter), async () =>
    {
        if (await RefuseAsync(nameof(SubmitParameter), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        // The old code walked the requirements before doing nothing, and failed when there were none.
        if (request.allottedParameterObj?.requirements is null) return Fail(ErrorText);
        log.LogInformation("Consultancy SA/SubmitParameter for {ZedId} by {SaId}: no-op, as in the old service", request.zedId, request.saId);
        return LegacyJson(new ServiceResponse { status = "1" });
    });

    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitOfiComments(SubmitOfiCommentsRequest request, CancellationToken ct) => Guarded(nameof(SubmitOfiComments), async () =>
    {
        if (await RefuseAsync(nameof(SubmitOfiComments), request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;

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
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitStartAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitStartAssessment), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(SubmitStartAssessment), request.saId, request.zedId, certification, Role.Team, ct) is { } refused) return refused;

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (st.OpenMeetingSubmitted) return Fail(OpenSubmitted + request.zedId);

        var participants = Participants(request.startParticipants);
        var photos = await SaveMeetingPhotosAsync(request, certification, ct);
        return LegacyJson(await SaveMeetingAsync(request, participants, photos, "Open Meeting", request.inputComment, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitEndAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEndAssessment), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        // userType 2 (co-consultant) records its final submit; anything else is the lead's closing meeting, which
        // completes the milestone (status 13), so the role sent must be the real one.
        var coConsultant = request.userType == 2;
        if (await RefuseAsync(nameof(SubmitEndAssessment), request.saId, request.zedId, certification, coConsultant ? Role.Co : Role.Lead, ct) is { } refused)
            return refused;

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (coConsultant)
        {
            if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
            if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
            if (st.FinalSubmissionDone) return Fail(FinalDone + request.zedId);
            if (!st.AllParametersSyncedByCo) return Fail(NotSynced + request.zedId);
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

        var participants = Participants(request.endParticipants);
        var photos = await SaveMeetingPhotosAsync(request, certification, ct);
        return LegacyJson(await SaveMeetingAsync(request, participants, photos, "Close Meeting", request.endComment, ct));
    });

    [HttpPost]
    [DeviceBound(App, "saId")]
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
    [DeviceBound(App, "saId", "userName")]
    public Task<IActionResult> SubmitBasicInformation(BasicInfoConsultancyRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInformation), async () =>
    {
        // The procedure does not record who sent the figures; the sender named in the request must be on the unit.
        if (await RefuseAsync(nameof(SubmitBasicInformation), First(request.saId, request.userName), request.zedId, request.certificationType, Role.Team, ct) is { } refused)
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
        }, ct);
        if (result.status == "1" && !await appForm.SaveAsync(request.zedId ?? "", request.certificationType ?? "", First(request.saId, request.userName) ?? "", log, ct))
            result = ServiceResponse.Fail(ErrorText);
        return LegacyJson(result);
    });

    /// <summary>The app names the consultant in saId (the old model read userName); either is taken.</summary>
    [HttpPost]
    [DeviceBound(App, "saId", "userName")]
    public Task<IActionResult> SubmitBasicInfoPhotos(SubmitPhotosRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInfoPhotos), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(SubmitBasicInfoPhotos), First(request.saId, request.userName), request.zedId, certification, Role.Team, ct) is { } refused) return refused;
        if (request.photos is null) return Fail("No photos found.");
        if (await RequireOpenAsync(request.zedId, request.certificationType, null, ct) is { } stage) return stage;

        foreach (var p in request.photos)
        {
            if (p?.photo is null) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, certification, "BasicInfo");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, p.isPdf ? ".pdf" : ".jpg"), ct);
        }
        return LegacyJson(new ServiceResponse { status = "1" });
    });

    /// <summary>Changed in the consultancy code: files go to SaPhotos/{zed}/{cert}/{sectionName} ("SiteTour" when empty).</summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitEvidences(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEvidences), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        var section = Section(string.IsNullOrEmpty(request.sectionName) ? "SiteTour" : request.sectionName);
        var coConsultant = request.userType == 2;
        if (await RefuseAsync(nameof(SubmitEvidences), request.saId, request.zedId, certification, coConsultant ? Role.Co : Role.Team, ct) is { } refused)
            return refused;

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (coConsultant && st.FinalSubmissionDone) return Fail(FinalSubmitDone + request.zedId);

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
    /// The old action had no stage check; none is added.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "userName")]
    public Task<IActionResult> SubmitPhotos(SubmitFileUploadRequest request, IFormFile? FormFile, CancellationToken ct) => Guarded(nameof(SubmitPhotos), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        var section = Section(request.sectionName);
        if (await RefuseAsync(nameof(SubmitPhotos), request.userName, request.zedId, certification, Role.TeamOrDfo, ct) is { } refused) return refused;
        if (FormFile is null) return LegacyJson(new FileUploadResponse { status = "0", errorMessage = "No photos found." });

        var response = new FileUploadResponse { status = "1" };
        if (FormFile.Length > 0)
        {
            var fileName = MobileStorage.FileName(request.photoId, request.isPdf ? ".pdf" : ".jpg");
            var folder = storage.Folder("SaPhotos", request.zedId, certification, section);
            await storage.SaveAsync(FormFile, folder, fileName, ct);

            var photos = PhotoTable();
            AddPhoto(photos, request.photoId, request.name, request.timeStamp, request.latitude, request.longitude);
            response.fileName = fileName;
            // Path.Combine on the old Windows server.
            response.filePath = string.Join('\\', MobileStorage.Segment(request.zedId), certification, section, fileName);

            var saved = await SavePhotosAsync(nameof(SubmitPhotos), request.userName, request.zedId, request.certificationType, section, photos, ct);
            if (saved.status == "0") return LegacyJson(saved);
        }
        return LegacyJson(response);
    });

    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitZedTrainingInfo(ZedTrainingInfoSubmissionRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitZedTrainingInfo), () => SaveTrainingAsync(nameof(SubmitZedTrainingInfo), request, "ZedTraining", ct));

    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitHouseholdingTrainingInfo(ZedTrainingInfoSubmissionRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitHouseholdingTrainingInfo), () => SaveTrainingAsync(nameof(SubmitHouseholdingTrainingInfo), request, "HouseholdingTraining", ct));

    /// <summary>Old SubmitZedTrainingInfo helper. The old actions had their stage checks commented out; kept so.</summary>
    private async Task<IActionResult> SaveTrainingAsync(string action, ZedTrainingInfoSubmissionRequest request, string trainingType, CancellationToken ct)
    {
        if (await RefuseAsync(action, request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (request.trainingInfo is not { } info) return Fail("No data found.");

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
        return LegacyJson(await ExecAsync("SP_APP_SA_CONSULTANCY_TRAINING_INFO", args, ct));
    }

    /// <summary>Gaps identified: conformance and remarks, bullets per requirement, photos from capturedEvidences.</summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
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
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitHandholdingActionPlan(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitHandholdingActionPlan), () => SaveParameterAsync(nameof(SubmitHandholdingActionPlan), request, "HandholdingActionPlan",
            r => (r.code, r.estimatedTimeInDays), r => r.plannedActivities, r => [.. r.addedEvidences ?? [], .. r.capturedEvidences ?? []], ct,
            prepare: MergeWebPlanAsync));

    /// <summary>
    /// 2026-11-16 (approved): the checkpoint answers of the baseline (milestone 1) and the progress reviews (2, 3), checked and saved
    /// as on the milestone page (<see cref="HandholdingCheckpoints"/>; a baseline Partial / No adds its ticked actions to the action
    /// plan). Saved before the parameter, so a refused answer changes nothing; null when saved (or nothing to save).
    /// </summary>
    private async Task<string?> SaveCheckpointsAsync(SubmitParameterRequest request, IReadOnlyList<RequirementDetails> requirements, CancellationToken ct)
    {
        var answered = requirements.Where(r => r.checkpointAnswers is { Count: > 0 }).ToList();
        if (answered.Count == 0) return null;
        var milestone = await CurrentMilestoneAsync(request.zedId!, request.certificationType!, ct) ?? 0;
        foreach (var r in answered)
        {
            var req = new CheckpointAnswers.SaveRequest(
                r.checkpointAnswers!.Select(a => new CheckpointAnswers.AnswerRequest(a.id, a.answer, a.actions, a.remarks)).ToList(), null);
            var result = await HandholdingCheckpoints.SaveAsync(db, request.zedId!, request.certificationType!, milestone, r.planRequirementId ?? r.id, req,
                request.saId ?? "", log, ct, photoInRequest: r.capturedEvidences is { Count: > 0 });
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

    private async Task MergeWebPlanAsync(SubmitParameterRequest request, IReadOnlyList<RequirementDetails> requirements, CancellationToken ct)
    {
        foreach (var r in requirements)
        {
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
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitTechnologyIntervention(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitTechnologyIntervention), () => SaveParameterAsync(nameof(SubmitTechnologyIntervention), request, "TechnologyIntervention",
            r => (r.technologyInterventionRationale, "Conformance"), r => r.suggestedTechnologyIntervention, r => r.addedEvidences, ct));

    /// <summary>Conformance carries isProposedActivityCompleted; no bullets; photos from capturedEvidences.</summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitProgressReview(SubmitParameterRequest request, CancellationToken ct) =>
        Guarded(nameof(SubmitProgressReview), () => SaveParameterAsync(nameof(SubmitProgressReview), request, "ProgressReview",
            r => (r.code, r.isProposedActivityCompleted), _ => null, r => r.capturedEvidences, ct, checkpoints: true));

    /// <summary>
    /// SP_APP_SA_SAVE_PARAMETER with @Phototype naming the milestone screen: @RequirementsList (DynamicRequirementsList1)
    /// always, @PhotoList (photo ids only; the files came through SubmitPhotos) and @BulletList (DynamicParticipants:
    /// Name = requirement id, Designation = bullet text) only when they have rows, as before.
    /// </summary>
    private async Task<IActionResult> SaveParameterAsync(string action, SubmitParameterRequest request, string type,
        Func<RequirementDetails, (string? Code, string? Conformance)> fields, Func<RequirementDetails, List<string>?> bullets,
        Func<RequirementDetails, List<PhotoInformation>?> evidences, CancellationToken ct,
        Func<SubmitParameterRequest, IReadOnlyList<RequirementDetails>, CancellationToken, Task>? prepare = null, bool checkpoints = false)
    {
        if (await RefuseAsync(action, request.saId, request.zedId, request.certificationType, Role.Team, ct) is { } refused) return refused;
        if (await RequireOpenAsync(request.zedId, request.certificationType, request.saId, ct) is { } stage) return stage;
        if (request.allottedParameterObj is not { requirements: { } requirements } parameter) return Fail(ErrorText);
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
        return LegacyJson(await ExecAsync("SP_APP_SA_SAVE_PARAMETER", args, ct));
    }

    /// <summary>
    /// Daily attendance: the selfie is the multipart part <c>files</c>, its details the JSON text in <c>selfieMetadata</c>.
    /// Saved as Attendance/{zed}/{cert}/{photoId}.jpg (the portal reads .jpg; the old code kept the client's extension,
    /// finding #91). Used by consultants and by the TU verifier (the procedure links the row to the TU application).
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId")]
    public Task<IActionResult> SubmitAttendance(SubmitAttendanceRequest request, IFormFile? files, CancellationToken ct) => Guarded(nameof(SubmitAttendance), async () =>
    {
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(SubmitAttendance), request.saId, request.zedId, certification, Role.TeamOrDfo, ct) is { } refused) return refused;
        if (files is null || files.Length <= 0) return Fail("Consultant selfie data not found.");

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
        // The old code failed on a missing or unreadable selfieMetadata (exception text).
        if (selfie is null || string.IsNullOrWhiteSpace(selfie.photoId)) return Fail(ErrorText);

        var folder = storage.Folder("Attendance", request.zedId, certification);
        await storage.SaveAsync(files, folder, MobileStorage.FileName(selfie.photoId, ".jpg"), ct);

        ResultSets sets;
        try
        {
            sets = await db.QueryProcMultipleAsync("SP_APP_SA_INSERT_DAILY_ATTENDANCE", new
            {
                RefId = RefId(),
                ZedId = request.zedId,
                AssessorId = request.saId,
                CertificationType = request.certificationType,
                AttendanceType = request.attendanceType,
                Comments = request.comments,
                PhotoId = selfie.photoId,
                Latitude = selfie.latitude,
                Longitude = selfie.longitude,
                TimeStamp = selfie.timeStamp,
            }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_APP_SA_INSERT_DAILY_ATTENDANCE failed");
            return Fail(ErrorText);
        }
        // The procedure answers one row: Status, Message (read by position in the old code).
        if (sets.Count == 0 || sets[0].Count == 0) return Fail(ErrorText);
        var values = sets[0][0].Values.ToList();
        return LegacyJson(new ServiceResponse
        {
            status = values.Count > 0 ? Convert.ToString(values[0], System.Globalization.CultureInfo.InvariantCulture) : null,
            errorMessage = values.Count > 1 ? Convert.ToString(values[1], System.Globalization.CultureInfo.InvariantCulture) : null,
        });
    });

    // ------------------------------------------------------------------ Meeting helpers

    private async Task<DataTable> SaveMeetingPhotosAsync(SubmitAssessmentRequest request, string certification, CancellationToken ct)
    {
        var photos = PhotoTable();
        foreach (var p in request.assessmentPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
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
        return ExecAsync("SP_SA_APP_INSERT_OPEN_MEETING", args, ct);
    }

    private static DataTable Participants(List<Participant>? participants)
    {
        var table = ParticipantTable();
        foreach (var p in participants ?? []) AddRow(table, p.name, p.designation ?? "");
        return table;
    }
}
