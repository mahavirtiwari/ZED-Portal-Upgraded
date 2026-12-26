using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Consultancy;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

/// <summary>
/// 2026-12-01 (the user's milestone 3 list and the approved Consultant app designs, "Owner Video Byte"): at the end of
/// handholding the lead consultant records the unit owner (at most 1 minute) with one geo-tagged photograph of the owner and
/// the owner's name and designation; the app sends it during Sync Data, and milestone 3's closing meeting waits for it.
/// Stored with the milestone's other files: SaPhotos/{zed}/{level}/OwnerVideo/{videoId}.mp4 and .../OwnerPhoto/{photoId}.jpg,
/// rows of dbo.SaPhotos (PhotoType 'OwnerVideo', Name = the length in seconds; PhotoType 'OwnerPhoto', Name = the owner's
/// name; NcCount = the milestone, as SP_APP_SA_SAVE_PHOTOS sets it), the owner's name and designation on the milestone's
/// dbo.MsmeCertifications row (migration 0123). Sent again (a retake), the earlier rows become 'OwnerVideoReplaced' /
/// 'OwnerPhotoReplaced'.
/// </summary>
public sealed partial class ConsultancySAController
{
    /// <summary>The milestone with the Owner Video Byte: 3, the end of handholding.</summary>
    public const int OwnerVideoMilestone = 3;

    /// <summary>The longest recording accepted, in seconds (the design: "Maximum duration 1 minute"; a second of slack).</summary>
    public const int OwnerVideoMaxSeconds = 61;

    /// <summary>The request limit of SA/SubmitOwnerVideo: the largest video and photograph with room for the form.</summary>
    public const long OwnerVideoRequestBytes = 230L * 1024 * 1024;

    public const string OwnerVideoNotThisMilestone = "The owner video byte is taken at milestone 3 only.";
    public const string OwnerVideoMissing = "Please record the owner video.";
    public const string OwnerPhotoMissing = "Please capture the photograph of the owner.";
    public const string OwnerDetailsMissing = "Please enter the owner's name and designation.";
    public const string OwnerVideoTooLong = "The owner video can be at most 1 minute long.";
    public const string OwnerVideoTooLarge = "The owner video is too large to upload.";
    public const string OwnerVideoNotMp4 = "The owner video must be an MP4 video.";
    public const string OwnerVideoPending = "Please sync the Owner Video Byte before the closing meeting.";

    /// <summary>The milestone's owner video and photograph are both on the server.</summary>
    public const string HasOwnerVideoSql =
        "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone " +
        "AND PhotoType = 'OwnerVideo') AND EXISTS (SELECT 1 FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND NcCount = @Milestone AND PhotoType = 'OwnerPhoto') THEN 1 ELSE 0 END;";

    /// <summary>A retake: the milestone's earlier owner video and photograph rows leave the page (their files stay).</summary>
    public const string ReplaceOwnerVideoSql =
        "UPDATE dbo.SaPhotos SET PhotoType = PhotoType + 'Replaced', UpdatedDate = GETDATE() WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND NcCount = @Milestone AND PhotoType IN ('OwnerVideo', 'OwnerPhoto');";

    /// <summary>The owner's name and designation on the milestone's row (migration 0123).</summary>
    public const string OwnerDetailsSql =
        "UPDATE dbo.MsmeCertifications SET OwnerName = @Name, OwnerDesignation = @Designation WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND NcCount = @Milestone;";

    private static readonly HashSet<string> Mp4ContentTypes = new(StringComparer.OrdinalIgnoreCase) { "video/mp4", "application/mp4" };

    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Zed.Core.Http.RateLimitPolicies.MobileOwnerVideo)]
    [RequestSizeLimit(OwnerVideoRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = OwnerVideoRequestBytes)]
    public Task<IActionResult> SubmitOwnerVideo(SubmitOwnerVideoRequest request, IFormFile? Video, IFormFile? Photo, CancellationToken ct) =>
        Guarded(nameof(SubmitOwnerVideo), async () =>
        {
            var certification = RequireCertification(request.certificationType);
            // The lead only (the design: "Lead only").
            if (await RefuseAsync(nameof(SubmitOwnerVideo), request.saId, request.zedId, certification, Role.Lead, ct) is { } refused) return refused;
            var zedId = request.zedId!.Trim();
            if (await CurrentMilestoneAsync(zedId, certification, ct) != OwnerVideoMilestone) return Fail(OwnerVideoNotThisMilestone);
            if (await RequireOpenAsync(zedId, certification, request.saId, ct) is { } stage) return stage;

            if (Video is not { Length: > 0 }) return Fail(OwnerVideoMissing);
            if (Photo is not { Length: > 0 }) return Fail(OwnerPhotoMissing);
            var name = request.ownerName?.Trim() ?? "";
            var designation = request.ownerDesignation?.Trim() ?? "";
            if (name.Length is 0 or > 200 || designation.Length is 0 or > 200) return Fail(OwnerDetailsMissing);
            if (request.durationSeconds is <= 0 or > OwnerVideoMaxSeconds) return Fail(OwnerVideoTooLong);
            // Checked by the declared type and by the bytes (an MP4's first box is "ftyp").
            if (Video.Length > storage.MaxVideoBytes) return Fail(OwnerVideoTooLarge);
            if (!Mp4ContentTypes.Contains(Video.ContentType ?? "") || !MobileStorage.IsMp4(await MobileStorage.HeadAsync(Video, ct)))
                return Fail(OwnerVideoNotMp4);

            var videoName = MobileStorage.FileName(request.videoId, ".mp4");
            var photoName = MobileStorage.FileName(request.photoId, ".jpg");
            await KeepEarlierRoundAsync(zedId, certification, ct);
            await storage.SaveAsync(Photo, storage.Folder("SaPhotos", zedId, certification, "OwnerPhoto"), photoName, ct);
            await storage.SaveVideoAsync(Video, storage.Folder("SaPhotos", zedId, certification, "OwnerVideo"), videoName, ct);

            var key = new { ZedId = Ansi(zedId), Certification = Ansi(certification), Milestone = OwnerVideoMilestone };
            var video = PhotoTable();
            AddPhoto(video, request.videoId, Invariant(request.durationSeconds), request.timeStamp, request.latitude, request.longitude, ".mp4");
            var photo = PhotoTable();
            AddPhoto(photo, request.photoId, name, request.timeStamp, request.latitude, request.longitude, ".jpg");
            // 2026-12-26: all of it or nothing: a retake that failed part way had already put the earlier video aside.
            try
            {
                await db.InTransactionAsync(async tx =>
                {
                    await tx.ExecuteSqlAsync(ReplaceOwnerVideoSql, key, ct);
                    await tx.ExecuteProcAsync("SP_APP_SA_SAVE_PHOTOS", PhotoArgs(request.saId, zedId, certification, "OwnerVideo", video), ct);
                    await tx.ExecuteProcAsync("SP_APP_SA_SAVE_PHOTOS", PhotoArgs(request.saId, zedId, certification, "OwnerPhoto", photo), ct);
                    await tx.ExecuteSqlAsync(OwnerDetailsSql, new
                    {
                        key.ZedId, key.Certification, key.Milestone,
                        Name = new DbString { Value = name, IsAnsi = false, Length = 200 },
                        Designation = new DbString { Value = designation, IsAnsi = false, Length = 200 },
                    }, ct);
                }, ct);
            }
            catch (System.Data.Common.DbException ex)
            {
                log.LogError(ex, "Consultancy SA/SubmitOwnerVideo: the owner video of {ZedId} {Certification} was not saved", zedId, certification);
                return Fail(ErrorText);
            }
            log.LogInformation("Consultancy SA/SubmitOwnerVideo: {ZedId} {Certification} owner video {Bytes} bytes, {Seconds} s", zedId, certification,
                Video.Length, request.durationSeconds);
            return LegacyJson(new ServiceResponse { status = "1" });
        });

    private async Task<bool> HasOwnerVideoAsync(string zedId, string certification, int milestone, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(HasOwnerVideoSql, new { ZedId = Ansi(zedId), Certification = Ansi(certification), Milestone = milestone }, ct))
        .FirstOrDefault() == 1;
}
