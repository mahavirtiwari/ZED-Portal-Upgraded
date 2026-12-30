using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Maintenance;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// SA/CheckFace (assessor and consultant apps): multipart form, the selfie as the part <c>files</c>; 2026-12-14 the head-turned
/// second shot as the part <c>turned</c> (<see cref="FaceLiveness"/>; an older app sends none).
/// </summary>
public sealed class CheckFaceRequest
{
    public string? saId { get; set; }
    public string? zedId { get; set; }
    public string? certificationType { get; set; }
    /// <summary>The attempt this selfie is (1 for the first selfie of the punch).</summary>
    public int? attempt { get; set; }
}

/// <summary>
/// SA/CheckFace's answer: status "1" (checked; never a refusal for the face), faceStatus (Match, Mismatch, NoFace, MultipleFaces,
/// NoReference, Error, NotLive), the attempt, the Admin's number of attempts, and retake (true: the app asks for another selfie).
/// 2026-12-19 (security audit L-12): the similarity score is no longer sent (no app shows it; it helped tune a spoof picture):
/// it is logged on the server only.
/// </summary>
public sealed class FaceCheckResponse : ServiceResponse
{
    public string? faceStatus { get; set; }
    /// <summary>For the server's log only; never sent.</summary>
    [JsonIgnore] public double? score { get; set; }
    public int attempt { get; set; }
    public int attemptsAllowed { get; set; }
    public bool retake { get; set; }
}

/// <summary>
/// 2026-12-04 (the user): the punch selfie face check of the ZED SA and ZED Consultant apps (<see cref="FacePunch"/>), shared by
/// <see cref="SAController"/> (main, surveillance: dbo.ZedDailyAttendance) and the consultancy controller (dbo.ConsultantDailyAttendance).
/// </summary>
internal static class FaceChecks
{
    /// <summary>The selfie's bytes (at most <paramref name="maxBytes"/>), or null.</summary>
    public static async Task<byte[]?> BytesAsync(IFormFile? file, long maxBytes, CancellationToken ct)
    {
        if (file is null || file.Length <= 0 || file.Length > maxBytes) return null;
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream((int)file.Length);
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    /// <summary>A selfie sent as base64 text (at most <paramref name="maxBytes"/>), or null.</summary>
    public static byte[]? Bytes(string? base64, long maxBytes)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        var comma = base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? base64.IndexOf(',') + 1 : 0;
        try { return Convert.FromBase64String(base64[comma..]) is { Length: > 0 } b && b.Length <= maxBytes ? b : null; }
        catch (FormatException) { return null; }
    }

    /// <summary>2026-12-30 (rule 64): the result of a scheme visit's punch, kept on the application; never fails the punch.</summary>
    public static async Task<string> StatusAsync(HttpContext http, ISqlExecutor db, string userId, string? selfie, string? turned, long maxBytes, ILogger log, CancellationToken ct)
    {
        try
        {
            return Bytes(selfie, maxBytes) is not { } s ? nameof(FaceStatus.Error) : (await RunAsync(http, db, userId, s, Bytes(turned, maxBytes), ct)).Result.Status.ToString();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Face check of the scheme visit's punch of {UserId} failed", userId);
            return nameof(FaceStatus.Error);
        }
    }

    private static async Task<(FaceCheckResult Result, FaceCheckSettings.Values Settings)> RunAsync(HttpContext http, ISqlExecutor db, string userId,
        byte[] selfie, byte[]? turned, CancellationToken ct)
    {
        var services = http.RequestServices;
        var settings = await FaceCheckSettings.ReadAsync(services.GetRequiredService<IMainSettings>(), ct);
        var result = await FacePunch.CheckAsync(services.GetRequiredService<IFaceMatcher>(), services.GetRequiredService<FaceReferences>(), db, userId,
            selfie, turned, settings, ct);
        // 2026-12-19 (security audit M-02): a matching selfie without the head-turned shot skipped the liveness check. With
        // Faces:RequireTurnedPhoto = true (set it once the Admin's minimum ZED SA / Consultant versions are apps that send the
        // shot, 2026-12-14 and later) it is "Not a live photo" instead. Default false: today's behaviour.
        if (turned is not { Length: > 0 } && result.Status == FaceStatus.Match &&
            services.GetService<IConfiguration>()?.GetValue("Faces:RequireTurnedPhoto", false) == true)
            result = result with { Status = FaceStatus.NotLive };
        return (result, settings);
    }

    /// <summary>SA/CheckFace: the selfie (and the head-turned shot) checked against the user's registered photo; nothing is stored.</summary>
    public static async Task<FaceCheckResponse> CheckAsync(HttpContext http, ISqlExecutor db, string userId, byte[] selfie, byte[]? turned, int? attempt,
        CancellationToken ct)
    {
        var (result, settings) = await RunAsync(http, db, userId, selfie, turned, ct);
        var n = Math.Clamp(attempt ?? 1, 1, FacePunch.MaxStoredAttempts);
        return new FaceCheckResponse
        {
            status = "1",
            faceStatus = result.Status.ToString(),
            score = result.Score,
            attempt = n,
            attemptsAllowed = settings.Attempts,
            retake = FacePunch.Retake(result.Status, n, settings.Attempts),
        };
    }

    /// <summary>
    /// After the punch is recorded: the selfie checked again and the result stored on the attendance row. Never fails the punch
    /// (an unreadable selfie or a database error is logged).
    /// </summary>
    public static async Task RecordPunchAsync(HttpContext http, ISqlExecutor db, string table, IFormFile files, IFormFile? turned, long maxBytes,
        string? zedId, string? certification, string? userId, string? photoId, int? faceAttempts, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        try
        {
            var selfie = await BytesAsync(files, maxBytes, ct);
            var result = selfie is null ? new FaceCheckResult(FaceStatus.Error)
                : (await RunAsync(http, db, userId, selfie, await BytesAsync(turned, maxBytes, ct), ct)).Result;
            await FacePunch.RecordAsync(db, table, zedId, certification, userId, photoId, result, FacePunch.Attempts(faceAttempts), log, ct);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException)
        {
            log.LogError(ex, "Face check of the punch of {UserId} {ZedId} failed", userId, zedId);
        }
    }
}
