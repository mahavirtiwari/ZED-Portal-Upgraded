using Microsoft.AspNetCore.Mvc;
using Zed.Core.Faces;
using Zed.Core.Mobile;
using Zed.Core.Security;

namespace Zed.Main.MobileApi.Controllers;

public sealed partial class SAController
{
    /// <summary>
    /// 2026-12-04 (the user): the ZED SA app checks the punch selfie before it submits the punch (multipart: saId, zedId,
    /// certificationType, attempt, the selfie as <c>files</c>). The answer says whether to ask for a retake (a mismatch, no face
    /// or more than one face, while the Admin's attempts last); nothing is stored. The same checks as SA/SubmitAttendance: the
    /// lead or co-assessor allotted to the unit. A punch sent offline skips this and is checked when it arrives.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> CheckFace(CheckFaceRequest request, IFormFile? files, CancellationToken ct) => Guarded(nameof(CheckFace), async () =>
    {
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(CheckFace), request.saId, request.zedId);
        if (await FaceChecks.BytesAsync(files, storage.MaxFileBytes, ct) is not { } selfie) return Fail("Assessor selfie data not found.");
        var answer = await FaceChecks.CheckAsync(HttpContext, db, request.saId!.Trim(), selfie, request.attempt, ct);
        if (answer.faceStatus != nameof(FaceStatus.Match))
            log.LogInformation("SA/CheckFace: {ZedId} {SaId} attempt {Attempt}: {Status} ({Score})", request.zedId, request.saId, answer.attempt, answer.faceStatus, answer.score);
        return LegacyJson(answer);
    });
}
