using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Faces;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models.Assessor;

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
    [EnableRateLimiting(RateLimitPolicies.MobileFaceCheck)] // 2026-12-19 (security audit L-12): as the consultancy copy
    public Task<IActionResult> CheckFace(CheckFaceRequest request, IFormFile? files, IFormFile? turned, CancellationToken ct) => Guarded(nameof(CheckFace), async () =>
    {
        // 2026-12-14: an app below the Admin's minimum version is asked to update.
        if (await AppVersionGate.PunchRefusalAsync(HttpContext, AppVersionGate.Assessor, ct) is { } update)
            return LegacyJson(new ServiceResponse { status = "2", errorMessage = update });
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(CheckFace), request.saId, request.zedId);
        if (await FaceChecks.BytesAsync(files, storage.MaxFileBytes, ct) is not { } selfie) return Fail("Assessor selfie data not found.");
        // 2026-12-13 (code review): the attempt is counted on the server too, per assessor per day, as in the consultant app.
        var counted = CountFaceCheck(request.saId!);
        var answer = await FaceChecks.CheckAsync(HttpContext, db, request.saId!.Trim(), selfie,
            await FaceChecks.BytesAsync(turned, storage.MaxFileBytes, ct), Math.Max(request.attempt ?? 1, counted), ct);
        if (answer.faceStatus != nameof(FaceStatus.Match))
            log.LogInformation("SA/CheckFace: {ZedId} {SaId} attempt {Attempt}: {Status} ({Score})", request.zedId, request.saId, answer.attempt, answer.faceStatus, answer.score);
        return LegacyJson(answer);
    });

    /// <summary>How long an assessor's count of face checks lives without a new check (a punch resets it).</summary>
    internal static readonly TimeSpan FaceCheckCountLife = TimeSpan.FromMinutes(30);

    private static string FaceCheckKey(string userId) =>
        "sa-face-checks|" + userId.Trim().ToUpperInvariant() + "|" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Counts the assessor's CheckFace calls of the day (in memory, per host); returns this call's number.</summary>
    private int CountFaceCheck(string userId)
    {
        var box = cache.GetOrCreate(FaceCheckKey(userId), e =>
        {
            e.SlidingExpiration = FaceCheckCountLife;
            return new StrongBox<int>(0);
        })!;
        return Interlocked.Increment(ref box.Value);
    }

    /// <summary>The assessor's face checks counted since its last punch (0 when none).</summary>
    private int FaceChecksCounted(string? userId) =>
        !string.IsNullOrWhiteSpace(userId) && cache.TryGetValue(FaceCheckKey(userId), out StrongBox<int>? box) && box is not null ? Volatile.Read(ref box.Value) : 0;

    /// <summary>A recorded punch starts the next punch's count afresh.</summary>
    private void ResetFaceChecks(string? userId)
    {
        if (!string.IsNullOrWhiteSpace(userId)) cache.Remove(FaceCheckKey(userId));
    }

    /// <summary>1 when the assessor's punch with this selfie is already stored for the unit (a retried upload).</summary>
    public const string PunchRecordedSql =
        "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ZedDailyAttendance WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND ConsultantId = @AssessorId AND PhotoId = @PhotoId AND AttendanceType = @AttendanceType) THEN 1 ELSE 0 END;";

    private async Task<bool> PunchRecordedAsync(SubmitAttendanceRequest request, string photoId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.zedId) || string.IsNullOrWhiteSpace(request.saId) || string.IsNullOrWhiteSpace(request.certificationType)
            || string.IsNullOrWhiteSpace(request.attendanceType) || photoId.Length > 200)
            return false;
        static Dapper.DbString Ansi(string v, int length) => new() { Value = v, IsAnsi = true, Length = length };
        var recorded = (await db.QuerySqlAsync<int>(PunchRecordedSql, new
        {
            ZedId = Ansi(request.zedId.Trim(), 50), Certification = Ansi(request.certificationType.Trim(), 50), AssessorId = Ansi(request.saId.Trim(), 50),
            PhotoId = Ansi(photoId, 200), AttendanceType = Ansi(request.attendanceType, 50),
        }, ct)).FirstOrDefault() == 1;
        if (recorded) log.LogInformation("SA/SubmitAttendance: {ZedId} {SaId} sent punch {PhotoId} again; already stored", request.zedId, request.saId, photoId);
        return recorded;
    }
}
