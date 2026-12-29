using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models;
using Zed.Main.MobileApi.Templates;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// The self-assessment part of the app: questionnaire, basic information, ESG checklist, evidence
/// uploads, photos, final submit and the facilitator selfie.
/// </summary>
public sealed partial class MsmeController
{
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    public async Task<IActionResult> GetParametersByType(string? userName, string? certificationType, string? version, CancellationToken ct)
    {
        if (VersionCheck(version) is { } update) return update;
        var sets = await db.QueryProcMultipleAsync("SP_APP_MSME_GET_QUESTIONS_BY_TYPE", new { ZedId = userName, CertificationType = certificationType }, ct);
        var parameters = BuildParameters(sets, 0, withEvidences: true, withAssessorRemarks: false);
        await AppRequirementVideos.FillAsync(db, "dbo", certificationType, parameters, log, ct);
        await AppParameterNumbers.FillAsync(db, "dbo", certificationType, parameters, log, ct);   // 2026-12-03 (migration 0126)
        // 2026-12-03 (migration 0132): the evidences the Admin does not ask in the app (Questionnaire → "Ask in MSME app") are
        // left out, so the app neither lists them nor waits for them before Final submit.
        HideNotAsked(await EvidenceAsk.LoadAsync(db, certificationType, log, ct), parameters);
        return LegacyJson(new ParametersResponse { status = "1", parameters = parameters });
    }

    /// <summary>Removes the evidences not asked in the app (<see cref="EvidenceAsk"/>) from each requirement.</summary>
    internal static void HideNotAsked(EvidenceAsk.Hidden hidden, List<ParameterDetails>? parameters)
    {
        if (hidden.Count == 0 || parameters is null) return;
        foreach (var p in parameters)
            foreach (var r in p.requirements ?? [])
                r.evidences?.RemoveAll(e => hidden.Contains(p.code, r.code, e.label));
    }

    /// <summary>
    /// SP_APP_MSME_INSERT_BASIC_INFO, which also creates the unit's MsmeCertifications row. Only
    /// while the level is paid and not yet final-submitted (status 1): the procedure deletes and
    /// re-inserts products and photos, which must not happen while the assessor reviews them.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: basic information submitted")]
    public async Task<IActionResult> SubmitBasicInformation(BasicInformationRequest request, CancellationToken ct)
    {
        var info = request.basicInformation;
        if (info is null) return Fail(NoDataFound);

        var zedId = request.userName ?? "";
        var stage = await StageAsync(zedId, request.certificationType, ct);
        if (stage is not { BeforeFinalSubmit: true }) return StageRefused(nameof(SubmitBasicInformation), zedId, request.certificationType, stage);
        var cert = CertificationSegment(request.certificationType);
        // Admin → App Forms: the Admin's fields (customFields) and, for builds that name the formVersion, the required fields.
        var appForm = await AppFormSubmission.CheckAsync(HttpContext, AppFormCatalogue.MsmeBasicInfo, PortalSystem.Main,
            request.customFields, request.formVersion, AppFormSubmission.Answers(info), ct, request.userName, request.certificationType, request.productWise);
        if (appForm.Error is { } formError) return Fail(formError);

        var uploads = new Uploads(Storage);
        var productPhotos = PhotoTable();
        var descriptionPhotos = PhotoTable();
        var sitePhotos = PhotoTable();
        var selfie = PhotoTable();
        var products = Table("ProductName", "Exported", "ProductPhoto", "ProductDescriptionPhoto");
        var details = new List<(IProductAnswers Product, string? Photo, string? DescriptionPhoto)>();
        var rawMaterials = Table("Name", "Percentage", "CountryName");

        if (info.assessorSelfie is not null) CollectPhotos(uploads, [info.assessorSelfie], zedId, cert, "Selfie", selfie);
        CollectPhotos(uploads, info.siteExteriorPhotos, zedId, cert, "SiteExteriorPhotos", sitePhotos);

        foreach (var p in info.productDetailsList ?? [])
        {
            if (p is null) continue;
            // Product photo files arrive separately (SubmitPhotos); only their rows are recorded here.
            if (p.productPhoto is { } pp)
                AddPhotoRow(productPhotos, pp.photoId, pp.name, pp.timeStamp, pp.latitude, pp.longitude, pp.isPdf ? "pdf" : "jpg");
            else p.productPhoto = new PhotoInformation();
            if (p.productDescriptionPhoto is { } dp)
                AddPhotoRow(descriptionPhotos, dp.photoId, dp.name, dp.timeStamp, dp.latitude, dp.longitude, dp.isPdf ? "pdf" : "jpg");
            else p.productDescriptionPhoto = new PhotoInformation();

            var photoFile = p.productPhoto.photoId + (p.productPhoto.isPdf ? ".pdf" : ".jpg");
            var descriptionFile = p.productDescriptionPhoto.photoId + (p.productDescriptionPhoto.isPdf ? ".pdf" : ".jpg");
            products.Rows.Add(p.productName, p.exported, photoFile, descriptionFile);
            details.Add((p, photoFile, descriptionFile));
        }
        foreach (var m in info.rawMaterialsList ?? [])
            if (m is not null) rawMaterials.Rows.Add(m.rawMaterialName, m.rawMaterialPercentage, m.countryName);

        await uploads.SaveAsync(ct);

        var args = new DynamicParameters();
        args.Add("RefId", NewRefId());
        args.Add("ZedId", zedId);
        args.Add("CertificationType", cert);
        args.Add("AuditsConducted", info.auditsConducted);
        // 2026-12-29: on a form with the details of each product these belong to the products (SaveProductsAsync), not to the unit.
        args.Add("DomesticCustomers", appForm.UnitDomesticCustomers(info.domesticCustomers));
        args.Add("InternationalCustomers", appForm.UnitAnswer(info.internationalCustomers));
        args.Add("RawMaterialImported", info.rawMaterialImported);
        args.Add("OutsourcedProcesses", info.outsourcedProcesses);
        args.Add("EnergySources", string.Join(",", info.energySources ?? []));
        args.Add("ManufacturingCapacityUnits", appForm.UnitAnswer(info.monthlyManufacturingCapacityUnits));
        args.Add("ManufacturingCapacityValue", appForm.UnitAnswer(info.monthlyManufacturingCapacityValue));
        // New (2026-11-07): the utilization is in the capacity's unit (the app sets both from the capacity unit).
        args.Add("MonthlyUtilizationUnits", appForm.UnitAnswer(string.IsNullOrWhiteSpace(info.monthlyManufacturingCapacityUnits) ? info.monthlyUtilizationUnits : info.monthlyManufacturingCapacityUnits));
        args.Add("MonthlyUtilizationValue", appForm.UnitAnswer(info.monthlyUtilizationValue));
        AddTable(args, "ProductPhotos", productPhotos, "DynamicPhotoList2");
        AddTable(args, "ProductDescriptionPhotos", descriptionPhotos, "DynamicPhotoList2");
        AddTable(args, "SiteExteriorPhotos", sitePhotos, "DynamicPhotoList2");
        AddTable(args, "Selfie", selfie, "DynamicPhotoList2");
        AddTable(args, "ProductList", products, "ProductDetails2");
        AddTable(args, "RawMaterialList", rawMaterials, "RawMaterial");

        var error = await TryExecuteAsync("SP_APP_MSME_INSERT_BASIC_INFO", args, ct);
        if (error is null && !await appForm.SaveProductsAsync(db, ProductAnswers.MsmeTable, zedId, cert, details, log, ct)) error = GenericError;
        if (error is null && !await appForm.SaveAsync(zedId, cert, zedId, log, ct)) error = GenericError;
        return LegacyJson(error is null ? new ServiceResponse { status = "1" } : ServiceResponse.Fail(error));
    }

    /// <summary>SP_APP_MSME_INSERT_ESG_CHECKLIST; the procedure itself refuses a level the unit has no row for ("Invalid Details.").</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: ESG checklist submitted")]
    public async Task<IActionResult> SubmitEsgChecklist(EsgChecklistRequest request, CancellationToken ct)
    {
        if (request.esgChecklist is null || request.socialOhsChecklist is null) return Fail(NoDataFound);
        // 2026-11-27 (permissions review): part of the basic information, so only before the final submit, as SubmitBasicInformation
        // (the procedure replaced the answers at any stage, also after the assessor had reviewed them).
        var esgStage = await StageAsync(request.userName, request.certificationType, ct);
        if (esgStage is not { BeforeFinalSubmit: true }) return StageRefused(nameof(SubmitEsgChecklist), request.userName, request.certificationType, esgStage);
        // 2026-12-30 (rule 47): every question shown must be answered; nothing is saved otherwise.
        if (await HttpContext.RequestServices.GetRequiredService<EsgChecklists>().RefusalAsync(db, request.userName, request.certificationType, request.Answers(), ct) is { } blank)
            return Fail(blank);

        static System.Data.DataTable Checklist(IEnumerable<EsgChecklist?> items)
        {
            var t = Table("Code", "Question", "Answer", "ifYesQuestion", "ifYesAnswer", "ifNoQuestion", "ifNoAnswer");
            foreach (var c in items)
                if (c is not null)
                    t.Rows.Add(c.code.ToString(System.Globalization.CultureInfo.InvariantCulture), c.question, c.answer,
                        c.ifYesQuestion ?? "", c.ifYesAnswer ?? "", c.ifNoQuestion ?? "", c.ifNoAnswer ?? "");
            return t;
        }

        var args = new DynamicParameters();
        args.Add("RefId", NewRefId());
        args.Add("ZedId", request.userName);
        args.Add("CertificationType", request.certificationType);
        AddTable(args, "EsgChecklist", Checklist(request.esgChecklist), "DynamicEsgCheckList");
        AddTable(args, "SocialOhsChecklist", Checklist(request.socialOhsChecklist), "DynamicEsgCheckList");

        ResultSets sets;
        try
        {
            sets = await db.QueryProcMultipleAsync("SP_APP_MSME_INSERT_ESG_CHECKLIST", args, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "SP_APP_MSME_INSERT_ESG_CHECKLIST failed for {ZedId}", request.userName);
            return Fail(GenericError);
        }
        var row = sets.FirstRow(0);
        if (row.Count == 0) return Fail(GenericError);
        return LegacyJson(new ServiceResponse { status = row.Text("Status"), errorMessage = row.Text("ErrorMessage") });
    }

    /// <summary>
    /// The ESG checklist form the app renders, any verb as before: the Admin's (Admin → ESG Checklist), else the standard one
    /// (2026-12-18: no App_Data/EnvironmentalChecklist.json file any more).
    /// 2026-12-04: the Admin's disabled questions are left out; with <paramref name="zedId"/> and
    /// <paramref name="certificationType"/> also those limited to other levels, sectors or NIC sectors (<see cref="EsgUnit"/>).
    /// </summary>
    [AcceptVerbs("GET", "POST")]
    public async Task<IActionResult> GetEsgChecklist(string? zedId, string? certificationType, CancellationToken ct)
    {
        var unit = await EsgUnit.OfRequestAsync(db, zedId, certificationType, log, ct);
        // 2026-12-18: the Admin's checklist or the standard one (no App_Data file).
        var json = await HttpContext.RequestServices.GetRequiredService<EsgChecklists>().AppJsonAsync(unit, ct);
        return LegacyContent(json, "application/json");
    }

    /// <summary>
    /// Old base64-only evidence upload (still routable, so kept): saves the photos and the
    /// evidence PDF ({evidenceId}.pdf, the first photo if it is a PDF, otherwise all photos).
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: evidence marked not used")]
    public async Task<IActionResult> SubmitEvidenceNotUsed(EvidenceRequest request, CancellationToken ct)
    {
        var zedId = request.userName ?? "";
        var stage = await StageAsync(zedId, request.certificationType, ct);
        if (stage is not ({ BeforeFinalSubmit: true } or { NcOpen: true }))
            return StageRefused(nameof(SubmitEvidenceNotUsed), zedId, request.certificationType, stage);
        if (stage.NcOpen && !await IsEvidenceOfNcAsync(db, zedId, request.certificationType, request.evidenceId, ct)) return Fail(DocumentNotSent);
        var cert = CertificationSegment(request.certificationType);
        var photos = request.photos?.Where(p => p is not null).ToList() ?? [];
        if (photos.Count == 0) return Fail(NoPhotosFound);

        var uploads = new Uploads(Storage);
        var table = PhotoTable();
        CollectPhotos(uploads, photos, zedId, cert, "Evidences", table);
        var pdfName = MobileStorage.FileName((request.evidenceId ?? "").Replace(".", "_"), ".pdf");
        string[] folderSegments = ["Photos", zedId, cert, "Evidences"];
        if (photos[0].isPdf && !string.IsNullOrEmpty(photos[0].photo))
            uploads.AddBase64(photos[0].photo!, pdfName, folderSegments);
        await uploads.SaveAsync(ct);

        if (!photos[0].isPdf)
        {
            List<byte[]> images;
            try
            {
                images = photos.Select(p => Convert.FromBase64String(p.photo ?? "")).ToList();
            }
            catch (FormatException)
            {
                return Fail(InvalidData);
            }
            if (!await WritePdfAsync(Storage.Folder(folderSegments), images, pdfName, ct)) return Fail(InvalidData);
        }

        return await SaveEvidenceAsync(request, table, ct);
    }

    /// <summary>
    /// Evidence upload, one photo per call (photo = PhotoInformation JSON, file in file_data or as
    /// base64). A PDF becomes the evidence PDF directly; on the last image the evidence PDF is
    /// rebuilt from all images of the evidence (SP_APP_MSME_GET_EVIDENCE_PHOTOS).
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    public async Task<IActionResult> SubmitEvidenceV2(EvidenceRequest request, IFormFile? file_data, CancellationToken ct)
    {
        var zedId = request.userName ?? "";
        var stage = await StageAsync(zedId, request.certificationType, ct);
        if (stage is not ({ BeforeFinalSubmit: true } or { NcOpen: true }))
            return StageRefused(nameof(SubmitEvidenceV2), zedId, request.certificationType, stage);
        if (stage.NcOpen && !await IsEvidenceOfNcAsync(db, zedId, request.certificationType, request.evidenceId, ct)) return Fail(DocumentNotSent);
        var cert = CertificationSegment(request.certificationType);
        request.photoObj = ParseEmbedded<PhotoInformation>(request.photo);
        if (request.photoObj is null) return Fail(InvalidData);

        var photos = request.photos?.Where(p => p is not null).ToList() ?? [];
        photos.Add(request.photoObj);

        var uploads = new Uploads(Storage);
        var table = PhotoTable();
        var stored = CollectPhotos(uploads, photos, zedId, cert, "Evidences", table, file_data);
        var pdfName = MobileStorage.FileName((request.evidenceId ?? "").Replace(".", "_"), ".pdf");
        string[] folderSegments = ["Photos", zedId, cert, "Evidences"];
        if (request.photoObj.isPdf)
        {
            if (file_data is { Length: > 0 })
            {
                MobileStorage.Extension(file_data.FileName, MobileStorage.DocumentExtensions);
                uploads.AddFile(file_data, pdfName, folderSegments);
            }
            else if (!string.IsNullOrEmpty(request.photoObj.photo))
                uploads.AddBase64(request.photoObj.photo, pdfName, folderSegments);
        }
        await uploads.SaveAsync(ct);

        if (!request.photoObj.isPdf && request.isLast)
        {
            var names = new List<string>();
            if (!request.isFirst)
            {
                var earlier = await db.QueryProcMultipleAsync("SP_APP_MSME_GET_EVIDENCE_PHOTOS",
                    new { EvidenceId = request.evidenceId, ZedId = zedId, CertificationType = cert }, ct);
                names.AddRange(earlier[0].Select(r => r.Text("PhotoPath")));
            }
            names.Add(stored[^1]);
            if (!await WriteEvidencePdfAsync(Storage.Folder(folderSegments), names, pdfName, ct)) return Fail(EvidenceNotSynced);
        }

        return await SaveEvidenceAsync(request, table, ct);
    }

    private async Task<IActionResult> SaveEvidenceAsync(EvidenceRequest request, System.Data.DataTable photos, CancellationToken ct)
    {
        var args = new DynamicParameters();
        args.Add("EvidenceId", request.evidenceId);
        args.Add("ZedId", request.userName);
        args.Add("IsFirst", request.isFirst);
        args.Add("IsLast", request.isLast);
        args.Add("RefId", NewRefId());
        args.Add("CertificationType", request.certificationType);
        AddTable(args, "PhotoList", photos, "DynamicPhotoList2");
        var error = await TryExecuteAsync("SP_APP_MSME_INSERT_EVIDENCE", args, ct);
        return LegacyJson(error is null ? new ServiceResponse { status = "1" } : ServiceResponse.Fail(error));
    }

    /// <summary>
    /// Product and other basic-information photos (Photos/{userName}/{cert}/BasicInfo). Files only,
    /// no database call, as before. Allowed before final submit and while an NC is open.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: photos submitted")]
    public async Task<IActionResult> SubmitPhotos(SubmitPhotosRequestFile request, List<IFormFile>? files, CancellationToken ct)
    {
        if (request.photos is null && files is not { Count: > 0 }) return Fail(NoPhotosFound);
        var zedId = request.userName ?? "";
        var stage = await StageAsync(zedId, request.certificationType, ct);
        if (stage is not ({ BeforeFinalSubmit: true } or { NcOpen: true }))
            return StageRefused(nameof(SubmitPhotos), zedId, request.certificationType, stage);
        var cert = CertificationSegment(request.certificationType);

        var uploads = new Uploads(Storage);
        CollectPhotoFiles(uploads, request.photos, files, "Photos", zedId, cert, "BasicInfo");
        await uploads.SaveAsync(ct);
        return LegacyJson(new ServiceResponse { status = "1" });
    }

    /// <summary>
    /// The photos of SubmitPhotos / SubmitFinancialPhotos: base64 as {photoId}.jpg/.pdf, a photo's
    /// file_data as {photoId}{extension}, and the files list under their own (plain) names.
    /// </summary>
    private static void CollectPhotoFiles(Uploads uploads, List<PhotoInformationFile>? photos, List<IFormFile>? files, params string[] folder)
    {
        foreach (var photo in photos ?? [])
        {
            if (photo is null) continue;
            if (!string.IsNullOrEmpty(photo.photo))
                uploads.AddBase64(photo.photo, MobileStorage.FileName(photo.photoId, photo.isPdf ? ".pdf" : ".jpg"), folder);
            else if (photo.file_data is { Length: > 0 } f)
                uploads.AddFile(f, MobileStorage.FileName(photo.photoId, MobileStorage.Extension(f.FileName, MobileStorage.DocumentExtensions)), folder);
        }
        foreach (var f in files ?? [])
            if (f is { Length: > 0 }) uploads.AddFile(f, MobileStorage.UploadedName(f, MobileStorage.DocumentExtensions), folder);
    }

    /// <summary>
    /// Left over from the Ganga town app: saved Videos/{ulbCode}/{ghatId}/{videoId}.mp4 and called
    /// SP_INSERT_GANGA_TOWN_VIDEO_DETAILS, which does not exist in any ZED database, so it always
    /// failed after writing the file. It now answers with the old failure shape without storing anything.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "username")]
    public IActionResult SubmitVideo(IFormFile? video_data, VideoSubmitRequest request)
    {
        if (request.videoId is null) return Fail("No video found.");
        if (string.IsNullOrEmpty(request.ulbCode)) return Fail(InvalidData);
        log.LogWarning("Msme/SubmitVideo called by {User}; SP_INSERT_GANGA_TOWN_VIDEO_DETAILS does not exist, nothing stored", request.username);
        return Fail(GenericError);
    }

    /// <summary>
    /// SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT (the procedure's own stage check), the photo check of
    /// SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY, SP_APP_MSME_FINAL_SUBMIT and a confirmation mail.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: final submit")]
    public async Task<IActionResult> FinalSubmit(FinalSubmitRequest request, CancellationToken ct)
    {
        // 2026-12-30 (rule 48): one Final Submit of a unit's level at a time, app and web: a second press waits, then finds it submitted.
        await using var gate = await db.LockAsync(FinalSubmitGate.Name(request.userName, request.certificationType), ct);
        var args = new { CertificationType = request.certificationType, ZedId = request.userName };
        // 2026-11-14: the agency chosen with a ZED Facilitator's help (first submission only), checked before anything is saved.
        FacilitatorAgency? chosen = null;
        if (!string.IsNullOrWhiteSpace(request.facilitatorAgencyId))
        {
            // 2026-11-27 (permissions review): only the rebuilt app names an agency, and it sends its token: a call naming one needs
            // a valid token for this unit whatever the MSME app's token mode (Monitor would let anyone pick another unit's agency).
            if (HttpContext.RequestServices.GetService<AppTokens>() is not { } tokens) return Fail(AppTokens.ExpiredMessage);
            if (await tokens.RequiredRefusalAsync(HttpContext, MobileApps.Msme, null, request.userName, ct) is { } refused) return refused;
            if (LevelRegistry.Canonical(request.certificationType?.Trim()) is not { } chosenLevel) return Fail(InvalidDetails);
            chosen = (await FacilitatorAgenciesAsync(request.userName ?? "", chosenLevel, ct))
                .FirstOrDefault(a => string.Equals(a.userId, request.facilitatorAgencyId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen is null) return Fail("The agency you chose cannot take this application. Please choose the agency again.");
            // Only the first submission is allotted (an NC answer keeps its agency).
            if ((await StageAsync(request.userName ?? "", request.certificationType, ct)) is not { BeforeFinalSubmit: true }) chosen = null;
        }

        // 2026-12-17 (certification test): past the NC date or partially rejected, the reason in words (the procedure's answer was
        // "Cannot allow final submit right now. Please check with Assessor Once.").
        var current = await StageAsync(request.userName ?? "", request.certificationType, ct);
        if (current is { LateReason: { } late }) return Fail(late);
        // 2026-12-30 (rule 48): the reply to an NC counts once (a second press wrote a second history line, moved the date and mailed again).
        if (current is { NcCount: >= 1 and <= 5, CurrentNcStatus: 2 }) return Fail(FinalSubmitGate.NcAnswered(current.NcCount));
        // 2026-12-21 (migration 0263): an NC round closes only once every checkpoint it raised has the unit's reply (the app replies
        // per checkpoint); an old case whose raised checkpoints are not known, or a requirement answered as a whole, is not held.
        if (current is { NcOpen: true } &&
            await NcCheckpointReplyFlow.UnansweredAsync(db, log, request.userName, LevelRegistry.Canonical(request.certificationType?.Trim()), current.NcCount, ct) is { } waiting)
            return Fail(waiting);
        var allow = (await db.QueryProcMultipleAsync("SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT", args, ct)).FirstRow(0);
        if (allow.Count == 0) return Fail(InvalidDetails);
        // 2026-12-03 (migration 0132): an evidence not asked in the app is not waited for (the procedure counts every evidence).
        if (allow.Text("AllowFinalSubmit") == "0" &&
            !await EvidenceAsk.OnlyHiddenMissingAsync(db, request.userName, request.certificationType, allow.Text("ErrorMessage"), log, ct))
            return Fail(allow.Text("ErrorMessage"));
        // V4 (migration 0080): an NC round is closed only once every NC on a Basic Information field is answered.
        if (await StageAsync(request.userName ?? "", request.certificationType, ct) is { NcOpen: true } open &&
            await HttpContext.RequestServices.GetRequiredService<AppFormChecks>().UnansweredAsync(PortalSystem.Main, request.userName ?? "",
                AppFormSubmission.Certification(request.certificationType), open.NcCount, ct) is > 0 and var unanswered)
            return Fail(unanswered == 1
                ? "Please answer the non-conformance under Basic Information before you close the non-conformances."
                : $"Please answer the {unanswered} non-conformances under Basic Information before you close the non-conformances.");

        var photos = await db.QueryProcMultipleAsync("SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY", args, ct);
        // Only the first non-empty list is checked, as before.
        foreach (var (index, message) in new[] { (0, "Site Exterior Photos not synced."), (1, "Product Photos not synced."), (2, "Evidence Photos not synced.") })
        {
            if (photos[index].Count == 0) continue;
            if (photos[index].Any(r => !LegacyPhotoExists(r.Values.FirstOrDefault()?.ToString())))
                return Fail(message);
            break;
        }

        ct = CancellationToken.None;   // 2026-12-30 (rule 48): the phone losing its connection does not leave it half submitted
        var error = await TryExecuteAsync("SP_APP_MSME_FINAL_SUBMIT", args, ct);
        if (error is not null) return Fail(error);
        log.LogInformation("App final submit for {ZedId} {Certification}", request.userName, request.certificationType);
        // SP_APP_MSME_FINAL_SUBMIT allots an agency for Bronze, Silver and Gold only: ZED-X's, by the unit's kind (migration 0031);
        // 2026-11-08: every V4 level's (the procedure reads the level's own agency column since migration 0065).
        if (LevelRegistry.IsV4(request.certificationType?.Trim()))
        {
            var level = LevelRegistry.Canonical(request.certificationType!.Trim())!;
            var allot = await TryExecuteAsync("SP_V4_AUTO_ALLOT_AGENCY", new { ZedId = request.userName, CertificationType = level }, ct);
            if (allot is not null) log.LogError("{Level} auto-allotment of {ZedId} failed: {Error} (is migration 0031 applied?)", level, request.userName, allot);
        }
        if (chosen is not null)
        {
            // The applicant's agency instead of the automatic one, as the Master Admin's Allot (history 'AgencyAlloted').
            var level = LevelRegistry.Canonical(request.certificationType!.Trim())!;
            var allotted = await TryExecuteAsync("SP_ASSESSMENT_ALLOT_TO_AGENCY", new { ZedId = request.userName, Certification = level, CertificationBodyUserId = chosen.userId }, ct);
            if (allotted is null) log.LogInformation("{ZedId} {Level} allotted to the applicant's agency {Agency} (ZED Facilitator)", request.userName, level, chosen.userId);
            else log.LogError("{ZedId} {Level}: allotment to the applicant's agency {Agency} failed: {Error}", request.userName, level, chosen.userId, allotted);
        }

        // 2026-11-14: Remote only / Onsite only levels go straight to the site assessment once the agency is set (migration 0074).
        if (LevelRegistry.Canonical(request.certificationType?.Trim()) is { } skipLevel)
        {
            var skip = await TryExecuteAsync("SP_V4_SKIP_DESKTOP", new { ZedId = request.userName, Certification = skipLevel }, ct);
            if (skip is not null) log.LogError("Desktop skip of {ZedId} {Level} failed: {Error} (is migration 0074 applied?)", request.userName, skipLevel, skip);
        }

        await gate.DisposeAsync();
        await SendSubmissionMailAsync(request.userName ?? "", request.certificationType ?? "", ct);
        return LegacyJson(new ServiceResponse { status = "1" });
    }

    /// <summary>
    /// SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY returns the old server's absolute paths
    /// (E:\Publish\...\Photos/{ZedId}/...). The part from "Photos/" on is looked up under the storage
    /// root; anything that does not map to a plain path there counts as missing.
    /// </summary>
    private bool LegacyPhotoExists(string? legacyPath)
    {
        if (string.IsNullOrWhiteSpace(legacyPath)) return false;
        var normalized = legacyPath.Replace('\\', '/');
        var at = normalized.StartsWith("Photos/", StringComparison.OrdinalIgnoreCase) ? 0
            : normalized.IndexOf("/Photos/", StringComparison.OrdinalIgnoreCase) is var i and >= 0 ? i + 1 : -1;
        if (at < 0) return false;
        try
        {
            var segments = normalized[at..].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(MobileStorage.Segment).ToArray();
            var full = Path.GetFullPath(Path.Combine([Storage.Root, .. segments]));
            var root = Storage.Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full);
        }
        catch (UnsafePathException)
        {
            return false;
        }
    }

    private async Task SendSubmissionMailAsync(string zedId, string certification, CancellationToken ct)
    {
        IDictionary<string, object?> row;
        try
        {
            row = (await db.QueryProcMultipleAsync("SP_EMAIL_GET_DETAILS", new { ZedId = zedId, Certification = certification }, ct)).FirstRow(0);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "No mail details for {ZedId} {Certification}", zedId, certification);
            return;
        }
        if (row.Count == 0) return;
        // Only these columns are read: the procedure also returns assessor and MSME passwords.
        var ncCount = row.Int("NcCount");
        var parameters = new Dictionary<string, object?>
        {
            [nameof(MsmeSubmissionEmail.EnterpriseName)] = row.UnitName(),
            [nameof(MsmeSubmissionEmail.ZedId)] = zedId,
            [nameof(MsmeSubmissionEmail.Certification)] = Zed.Core.Data.LevelRegistry.NameOf(certification),
            [nameof(MsmeSubmissionEmail.NcCount)] = ncCount,
        };
        if (row.Text("NcCount") is "0" or "")
            await SendMailAsync<MsmeSubmissionEmail>(row.Text("EmailId"), "ZED Basic information and Document Upload Confirmation – " + zedId, parameters, null, ct, copyOffice: true);
        else
            await SendMailAsync<MsmeSubmissionEmail>(row.Text("EmailId"),
                "Submission of response to Non-conformance(s) raised under “MSME Sustainable (ZED) Certification” Scheme  - " + zedId,
                parameters, [row.Text("AssessorEmailId"), row.Text("AgencyEmailId")], ct, copyOffice: true);
    }

    /// <summary>
    /// SP_INSERT_FACILITATOR_DETAILS with the facilitator's selfie (FacilitatorSelfies/{userName}/{cert}/{photoId}.jpg).
    /// Only for a level the unit has paid for.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: facilitator details submitted")]
    public async Task<IActionResult> SubmitFacilitatorDetails(FacilitatorDetails request, IFormFile? files, CancellationToken ct)
    {
        var zedId = request.userName ?? "";
        var stage = await StageAsync(zedId, request.certificationType, ct);
        // 2026-11-27 (permissions review): who helped with the application is given before the final submit, not after it.
        if (stage is not { BeforeFinalSubmit: true }) return StageRefused(nameof(SubmitFacilitatorDetails), zedId, request.certificationType, stage);

        if (files is not { Length: > 0 })
            request.selfieMetadataObj = new PhotoInformation();
        else
        {
            var cert = CertificationSegment(request.certificationType);
            request.selfieMetadataObj = ParseEmbedded<PhotoInformation>(request.selfieMetadata);
            if (request.selfieMetadataObj is null) return Fail(InvalidData);
            var uploads = new Uploads(Storage);
            uploads.AddFile(files, MobileStorage.FileName(request.selfieMetadataObj.photoId, MobileStorage.Extension(files.FileName, MobileStorage.ImageExtensions)),
                "FacilitatorSelfies", zedId, cert);
            await uploads.SaveAsync(ct);
        }

        var selfie = request.selfieMetadataObj;
        ResultSets sets;
        try
        {
            sets = await db.QueryProcMultipleAsync("SP_INSERT_FACILITATOR_DETAILS", new
            {
                ZedId = zedId,
                Certification = request.certificationType,
                EmailId = request.email,
                MobileNo = request.phoneNumber,
                PhotoId = selfie.photoId,
                Latitude = selfie.latitude,
                Longitude = selfie.longitude,
                TimeStamp = selfie.timeStamp,
                ReferenceId = NewRefId(),
            }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "SP_INSERT_FACILITATOR_DETAILS failed for {ZedId}", zedId);
            return Fail(GenericError);
        }
        var row = sets.FirstRow(0);
        if (row.Count == 0) return Fail(GenericError);
        return LegacyJson(new ServiceResponse { status = row.Text("Status"), errorMessage = row.Text("Message") });
    }
}
