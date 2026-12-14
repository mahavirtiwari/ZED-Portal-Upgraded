using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Http;
using Zed.Core.Faces;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Consultancy;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

public sealed partial class ConsultancySAController
{
    /// <summary>
    /// 2026-12-04 (the user): the ZED Consultant app checks the punch selfie before it submits the punch (multipart: saId, zedId,
    /// certificationType, attempt, the selfie as <c>files</c>); see <see cref="SAController.CheckFace"/>. Nothing is stored; the
    /// same checks as SA/SubmitAttendance (the team or the TU verifier of the unit).
    /// </summary>
    /// 2026-12-04 (security review): the attempt is counted here too, per consultant per day (<see cref="CountFaceCheck"/>); the
    /// higher of the app's attempt and the count decides the retake and the flag, and at most 20 checks a minute are taken.
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    [EnableRateLimiting(RateLimitPolicies.MobileFaceCheck)]
    public Task<IActionResult> CheckFace(CheckFaceRequest request, IFormFile? files, IFormFile? turned, CancellationToken ct) => Guarded(nameof(CheckFace), async () =>
    {
        // 2026-12-14: an app below the Admin's minimum version is asked to update.
        if (await AppVersionGate.PunchRefusalAsync(HttpContext, AppVersionGate.Consultant, ct) is { } update)
            return LegacyJson(new ServiceResponse { status = "2", errorMessage = update });
        var certification = RequireCertification(request.certificationType);
        if (await RefuseAsync(nameof(CheckFace), request.saId, request.zedId, certification, Role.TeamOrDfo, ct) is { } refused) return refused;
        if (await FaceChecks.BytesAsync(files, storage.MaxFileBytes, ct) is not { } selfie) return Fail("Consultant selfie data not found.");
        var counted = CountFaceCheck(request.saId!);
        var answer = await FaceChecks.CheckAsync(HttpContext, db, request.saId!.Trim(), selfie,
            await FaceChecks.BytesAsync(turned, storage.MaxFileBytes, ct), Math.Max(request.attempt ?? 1, counted), ct);
        if (answer.faceStatus != nameof(FaceStatus.Match))
            log.LogInformation("SA/CheckFace: {ZedId} {SaId} attempt {Attempt}: {Status} ({Score})", request.zedId, request.saId, answer.attempt, answer.faceStatus, answer.score);
        return LegacyJson(answer);
    });

    /// <summary>How long a consultant's count of face checks lives without a new check (a punch resets it).</summary>
    internal static readonly TimeSpan FaceCheckCountLife = TimeSpan.FromMinutes(30);

    private static string FaceCheckKey(string userId) =>
        "consultancy-face-checks|" + userId.Trim().ToUpperInvariant() + "|" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 2026-12-04 (security review): the app sends the attempt; the server counts the consultant's CheckFace calls of the day too
    /// (in memory, per host), so an app that always sends attempt 1 is still flagged. Returns this call's number.
    /// </summary>
    private int CountFaceCheck(string userId)
    {
        var box = cache.GetOrCreate(FaceCheckKey(userId), e =>
        {
            e.SlidingExpiration = FaceCheckCountLife;
            return new StrongBox<int>(0);
        })!;
        return Interlocked.Increment(ref box.Value);
    }

    /// <summary>The consultant's face checks counted since its last punch (0 when none).</summary>
    private int FaceChecksCounted(string? userId) =>
        !string.IsNullOrWhiteSpace(userId) && cache.TryGetValue(FaceCheckKey(userId), out StrongBox<int>? box) && box is not null ? Volatile.Read(ref box.Value) : 0;

    /// <summary>A recorded punch starts the next punch's count afresh.</summary>
    private void ResetFaceChecks(string? userId)
    {
        if (!string.IsNullOrWhiteSpace(userId)) cache.Remove(FaceCheckKey(userId));
    }
}
