using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Maintenance;

namespace Zed.Core.Faces;

/// <summary>
/// 2026-12-04 (the user): the Admin's settings of the punch selfie face check, on the main portal (Admin → Settings → Face
/// Check), in main's dbo.V4Settings; read by every app API through <see cref="IMainSettings"/> (prefix "FaceCheck.").
/// </summary>
public static class FaceCheckSettings
{
    public const string ThresholdKey = "FaceCheck.Threshold";
    public const string AttemptsKey = "FaceCheck.Attempts";
    /// <summary>2026-12-14: the least move of the nose in the head-turned shot (share of the eye distance) for a live face.</summary>
    public const string LivenessKey = "FaceCheck.Liveness";

    /// <summary>OpenCV's suggested cosine threshold for SFace.</summary>
    public const double DefaultThreshold = 0.363;
    public const double MinThreshold = 0.20;
    public const double MaxThreshold = 0.90;
    public const int DefaultAttempts = 3;
    public const int MinAttempts = 1;
    public const int MaxAttempts = 5;
    public const double DefaultLiveness = 0.08;
    public const double MinLiveness = 0.02;
    public const double MaxLiveness = 0.40;

    public sealed record Values(double Threshold, int Attempts, double Liveness = DefaultLiveness);

    public static double Threshold(string? stored) =>
        double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= MinThreshold && v <= MaxThreshold ? v : DefaultThreshold;

    public static int Attempts(string? stored) =>
        int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= MinAttempts && v <= MaxAttempts ? v : DefaultAttempts;

    public static double Liveness(string? stored) =>
        double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= MinLiveness && v <= MaxLiveness ? v : DefaultLiveness;

    public static async Task<Values> ReadAsync(IMainSettings settings, CancellationToken ct) =>
        new(Threshold(await settings.GetAsync(ThresholdKey, ct)), Attempts(await settings.GetAsync(AttemptsKey, ct)),
            Liveness(await settings.GetAsync(LivenessKey, ct)));
}

/// <summary>The registered photo's feature of a user, or the status to record without one (NoReference, Error).</summary>
public sealed record FaceReference(byte[]? Feature, FaceStatus Missing);

/// <summary>
/// The registered photo of an assessor or consultant (migration 0134, columns of dbo.Users of the database the app API serves):
/// <c>FaceFeature</c> (the SFace feature, written when the photo is uploaded on the portal), <c>FacePhotoPath</c> (the uploaded
/// file under the portal's storage, or the training portal's address), <c>FacePhotoSource</c> ('Upload' or 'Training') and
/// <c>FacePhotoDate</c>. Without an uploaded photo, the training portal's photo of the certificate number (the professional
/// lookup's SelfiePath, ZED_CENTER_AUDIT_PROFESSIONAL) is fetched once and its feature kept in the same columns; a training
/// photo without a usable face is remembered (Source 'Training', no feature), so it is not fetched at every punch.
/// </summary>
public sealed class FaceReferences(IFaceMatcher matcher, IHttpClientFactory http, ILogger<FaceReferences> log)
{
    public const string HttpClientName = "ZedFaceReference";
    public const string SourceUpload = "Upload";
    public const string SourceTraining = "Training";
    /// <summary>StaffUserRules.ProfessionalPhotoPrefix: the only host a training photo is fetched from.</summary>
    public const string TrainingPrefix = "https://training.zed.org.in/";
    private const long MaxDownloadBytes = 5 * 1024 * 1024;

    internal const string UserSql =
        "SELECT TOP (1) FaceFeature, FacePhotoPath, FacePhotoSource, CertificateNo FROM dbo.Users WHERE UserId = @UserId;";

    /// <summary>The newest training portal selfie of a certificate number (as SP_GET_USERS_BY_ROLE's PhotoPath).</summary>
    internal const string TrainingPhotoSql =
        "SELECT TOP (1) CONCAT('https://training.zed.org.in/professional', S.PhotoPath) AS PhotoUrl " +
        "FROM ZED_CENTER_AUDIT_PROFESSIONAL.dbo.SelfiePhotos S " +
        "JOIN ZED_CENTER_AUDIT_PROFESSIONAL.dbo.Candidates C ON S.CandidateId = C.CandidateId AND S.BatchNo = C.BatchNo " +
        "WHERE C.ZEDTAC = @CertificateNo COLLATE SQL_Latin1_General_CP1_CI_AS AND NULLIF(LTRIM(RTRIM(S.PhotoPath)), '') IS NOT NULL " +
        "ORDER BY S.CreatedDate DESC;";

    /// <summary>Keeps what the training photo gave; an uploaded photo is never replaced.</summary>
    internal const string SaveTrainingSql =
        "UPDATE dbo.Users SET FaceFeature = @FaceFeature, FacePhotoPath = @FacePhotoPath, FacePhotoSource = 'Training', FacePhotoDate = GETDATE() " +
        "WHERE UserId = @UserId AND ISNULL(FacePhotoSource, 'Training') = 'Training';";

    public sealed class UserRow
    {
        public byte[]? FaceFeature { get; init; }
        public string? FacePhotoPath { get; init; }
        public string? FacePhotoSource { get; init; }
        public string? CertificateNo { get; init; }
    }

    public async Task<FaceReference> OfUserAsync(ISqlExecutor db, string userId, CancellationToken ct)
    {
        UserRow? user;
        try
        {
            user = (await db.QuerySqlAsync<UserRow>(UserSql, new { UserId = userId }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Face check: the registered photo of {UserId} could not be read (is migration 0134 applied?)", userId);
            return new(null, FaceStatus.Error);
        }
        if (user is null) return new(null, FaceStatus.NoReference);
        if (OpenCvFaceMatcher.ToFloats(user.FaceFeature) is not null) return new(user.FaceFeature, FaceStatus.Match);
        // An uploaded photo always has a feature (refused otherwise); a training photo tried before had no usable face.
        if (!string.IsNullOrWhiteSpace(user.FacePhotoSource)) return new(null, FaceStatus.NoReference);
        if (string.IsNullOrWhiteSpace(user.CertificateNo)) return new(null, FaceStatus.NoReference);
        return await FromTrainingAsync(db, userId, user.CertificateNo.Trim(), ct);
    }

    private async Task<FaceReference> FromTrainingAsync(ISqlExecutor db, string userId, string certificateNo, CancellationToken ct)
    {
        string? url;
        try
        {
            url = (await db.QuerySqlAsync<string?>(TrainingPhotoSql, new { CertificateNo = certificateNo }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Face check: the training portal photo of {UserId} could not be looked up", userId);
            return new(null, FaceStatus.NoReference);
        }
        if (!IsTrainingUrl(url)) return new(null, FaceStatus.NoReference);

        byte[]? image = null;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode && (response.Content.Headers.ContentLength ?? 0) <= MaxDownloadBytes)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk, ct)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > MaxDownloadBytes) break;
                }
                if (buffer.Length is > 0 and <= MaxDownloadBytes) image = buffer.ToArray();
            }
            else log.LogWarning("Face check: the training portal photo of {UserId} answered HTTP {Status}", userId, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // Not remembered: the next punch tries again.
            log.LogWarning(ex, "Face check: the training portal photo of {UserId} could not be fetched", userId);
            return new(null, FaceStatus.NoReference);
        }
        if (image is null) return new(null, FaceStatus.NoReference);

        var found = matcher.Feature(image);
        if (found.Problem == FaceStatus.Error) return new(null, FaceStatus.Error);
        try
        {
            await db.ExecuteSqlAsync(SaveTrainingSql, new { UserId = userId, FaceFeature = found.Feature, FacePhotoPath = url }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Face check: the training portal photo of {UserId} could not be kept", userId);
        }
        log.LogInformation("Face check: training portal photo of {UserId} taken as the registered photo ({Result})", userId, found.Found ? "face found" : found.Problem);
        return found.Found ? new(found.Feature, FaceStatus.Match) : new(null, FaceStatus.NoReference);
    }

    public static bool IsTrainingUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith(TrainingPrefix, StringComparison.OrdinalIgnoreCase) &&
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !url.EndsWith('/');
}

/// <summary>
/// The face check of a punch (2026-12-04, the user): the app checks each selfie before it submits the punch (CheckFace) and asks
/// for a retake on a mismatch, no face or more than one face, up to the Admin's number of attempts; after the last attempt the
/// punch is submitted anyway. The server checks the submitted selfie again and stores the result on the attendance row
/// (migration 0134: FaceStatus, FaceScore, FaceAttempts) for the Admin's review; a punch is never refused for its face. A punch
/// queued offline is checked when it arrives (FaceAttempts 0: no check in the app).
/// </summary>
public static class FacePunch
{
    /// <summary>The main and surveillance attendance table (the assessor app).</summary>
    public const string AssessorTable = "ZedDailyAttendance";
    /// <summary>ZED_CONSULTANT's attendance table (the consultant app and the TU verifier).</summary>
    public const string ConsultantTable = "ConsultantDailyAttendance";
    public const int MaxStoredAttempts = 99;

    /// <summary>The statuses the app asks to retake for (2026-12-14: and a head-turned shot that showed no live face).</summary>
    public static bool AsksRetake(FaceStatus status) => status is FaceStatus.Mismatch or FaceStatus.NoFace or FaceStatus.MultipleFaces or FaceStatus.NotLive;

    /// <summary>A retake while attempts are left (<paramref name="attempt"/> is the one just checked, from 1).</summary>
    public static bool Retake(FaceStatus status, int attempt, int allowed) => AsksRetake(status) && attempt < allowed;

    /// <summary>The attempts the app reports with the punch, kept between 0 (no check in the app: offline, an older app) and 99.</summary>
    public static int Attempts(int? sent) => sent is > 0 ? Math.Min(sent.Value, MaxStoredAttempts) : 0;

    /// <summary>
    /// The selfie compared with the user's registered photo; never throws. 2026-12-14 (the user): with the head-turned second shot
    /// (<paramref name="turned"/>, apps from this date) a matching selfie must also show a live face (<see cref="FaceLiveness"/>),
    /// else <see cref="FaceStatus.NotLive"/>; an older app sends none and is checked as before.
    /// </summary>
    public static async Task<FaceCheckResult> CheckAsync(IFaceMatcher matcher, FaceReferences references, ISqlExecutor db, string userId,
        byte[] selfie, byte[]? turned, FaceCheckSettings.Values settings, CancellationToken ct)
    {
        var reference = await references.OfUserAsync(db, userId, ct);
        if (reference.Feature is null) return new(reference.Missing);
        if (turned is not { Length: > 0 }) return matcher.CompareWithFeature(reference.Feature, selfie, settings.Threshold);
        var front = matcher.Feature(selfie);
        if (!front.Found) return new(front.Problem!.Value);
        var score = Math.Round(OpenCvFaceMatcher.Cosine(OpenCvFaceMatcher.ToFloats(reference.Feature)!, OpenCvFaceMatcher.ToFloats(front.Feature)!), 4);
        if (score < settings.Threshold) return new(FaceStatus.Mismatch, score);
        return FaceLiveness.Check(front, matcher.Feature(turned), settings.Threshold, settings.Liveness, score);
    }

    internal static string UpdateSql(string table) =>
        $"UPDATE dbo.{table} SET FaceStatus = @FaceStatus, FaceScore = @FaceScore, FaceAttempts = @FaceAttempts " +
        $"WHERE Id = (SELECT TOP (1) Id FROM dbo.{table} WHERE ZedId = @ZedId AND Certification = @Certification AND ConsultantId = @UserId " +
        "AND PhotoId = @PhotoId ORDER BY Id DESC);";

    /// <summary>
    /// Stores the result on the punch just recorded (the newest row of the user, unit, level and selfie). A failure is logged and
    /// never fails the punch.
    /// </summary>
    public static async Task RecordAsync(ISqlExecutor db, string table, string? zedId, string? certification, string? userId, string? photoId,
        FaceCheckResult result, int attempts, ILogger log, CancellationToken ct)
    {
        if (table is not (AssessorTable or ConsultantTable)) throw new ArgumentException("Unknown attendance table.", nameof(table));
        try
        {
            var n = await db.ExecuteSqlAsync(UpdateSql(table), new
            {
                FaceStatus = result.Status.ToString(),
                FaceScore = result.Score is { } s ? (decimal?)Math.Round((decimal)Math.Clamp(s, -1, 1), 4) : null,
                FaceAttempts = attempts,
                ZedId = zedId, Certification = certification, UserId = userId, PhotoId = photoId,
            }, ct);
            if (n == 0) log.LogWarning("Face check: no punch of {UserId} {ZedId} {Photo} to record {Status} on", userId, zedId, photoId, result.Status);
            else if (result.Status != FaceStatus.Match)
                log.LogInformation("Face check: punch of {UserId} {ZedId} recorded {Status} (score {Score}, attempts {Attempts})", userId, zedId, result.Status, result.Score, attempts);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Face check: the result of the punch of {UserId} {ZedId} could not be stored (is migration 0134 applied?)", userId, zedId);
        }
    }
}
