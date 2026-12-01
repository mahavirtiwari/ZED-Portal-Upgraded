using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-12-01 ("Owner Video Byte", migration 0123): at the end of handholding (milestone 3) the lead consultant records the unit
/// owner (at most a minute) with one photograph of the owner, the owner's name and designation (ZED Consultant app, Consultancy
/// Mobile API SA/SubmitOwnerVideo). The files are the milestone's like the others (dbo.SaPhotos PhotoType 'OwnerVideo' / 'OwnerPhoto',
/// NcCount 3, files SaPhotos/{zed}/{level}/OwnerVideo/{PhotoId}.mp4 and .../OwnerPhoto/{PhotoId}.jpg); a retake renames the
/// earlier rows' type (…Replaced), so the latest remaining row of each type is the one shown. The name and designation are columns
/// of the milestone 3 row of dbo.MsmeCertifications. Shown on the milestone page's "Owner video bytes" tab.
/// </summary>
public static class MilestoneOwnerVideo
{
    /// <summary>The milestone the owner is recorded in.</summary>
    public const int Milestone = 3;

    /// <param name="VideoUrl">The page's address of the video (served by <see cref="MilestoneReviewController.File"/>), or null.</param>
    /// <param name="DurationSeconds">The recording's length as the app sent it (the video row's Name), or null.</param>
    /// <param name="RecordedAt">When the video was recorded (the app's time stamp, else when it arrived), or null.</param>
    /// <param name="PhotoUrl">The page's address of the owner's photograph, or null.</param>
    public sealed record Info(string? VideoUrl, int? DurationSeconds, string? RecordedAt, string? Latitude, string? Longitude,
        string? PhotoUrl, string? Name, string? Designation);

    /// <summary>One row: the milestone 3 row's owner columns and the latest owner video and photo rows (each may be absent).</summary>
    internal const string Sql =
        "SELECT C.OwnerName, C.OwnerDesignation, " +
        "V.PhotoId AS VideoId, V.Name AS VideoSeconds, V.[TimeStamp] AS VideoTimeStamp, V.CreatedDate AS VideoCreatedDate, " +
        "V.Latitude AS VideoLatitude, V.Longitude AS VideoLongitude, P.PhotoId AS PhotoId " +
        "FROM (SELECT 1 AS One) AS X " +
        "OUTER APPLY (SELECT TOP (1) OwnerName, OwnerDesignation FROM dbo.MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount ORDER BY Id DESC) AS C " +
        "OUTER APPLY (SELECT TOP (1) PhotoId, Name, [TimeStamp], CreatedDate, Latitude, Longitude FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount AND PhotoType = 'OwnerVideo' ORDER BY Id DESC) AS V " +
        "OUTER APPLY (SELECT TOP (1) PhotoId FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount AND PhotoType = 'OwnerPhoto' ORDER BY Id DESC) AS P;";

    /// <summary>The columns of <see cref="Sql"/> as their ZED_CONSULTANT types (nvarchar(200), varchar(50) and datetime).</summary>
    public sealed class Row
    {
        public string? OwnerName { get; init; }
        public string? OwnerDesignation { get; init; }
        public string? VideoId { get; init; }
        public string? VideoSeconds { get; init; }
        public string? VideoTimeStamp { get; init; }
        public DateTime? VideoCreatedDate { get; init; }
        public string? VideoLatitude { get; init; }
        public string? VideoLongitude { get; init; }
        public string? PhotoId { get; init; }
    }

    /// <summary>
    /// The owner video byte of the unit's milestone 3, or null when nothing has been sent (or it cannot be read, e.g. before
    /// migration 0123: the page then shows its empty state).
    /// </summary>
    public static async Task<Info?> ReadAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<Row>(Sql, new
            {
                ZedId = AssessmentInput.Ansi(zedId),
                Certification = AssessmentInput.Ansi(level),
                NcCount = Milestone,
            }, ct)).FirstOrDefault();
            return row is null ? null : From(row, zedId, level);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Owner video byte of {ZedId} {Level} not readable", zedId, level);
            return null;
        }
    }

    internal static Info? From(Row row, string zedId, string level)
    {
        var video = File(zedId, level, "OwnerVideo", row.VideoId, ".mp4");
        var photo = File(zedId, level, "OwnerPhoto", row.PhotoId, ".jpg");
        var name = Blank(row.OwnerName);
        var designation = Blank(row.OwnerDesignation);
        var hasVideo = Blank(row.VideoId) is not null;
        if (!hasVideo && Blank(row.PhotoId) is null && name is null && designation is null) return null;
        return new Info(
            video,
            hasVideo && int.TryParse(Blank(row.VideoSeconds), NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : null,
            hasVideo ? Blank(row.VideoTimeStamp) ?? row.VideoCreatedDate?.ToString("MMMM dd, yyyy hh:mm tt", CultureInfo.InvariantCulture) : null,
            hasVideo ? Blank(row.VideoLatitude) : null,
            hasVideo ? Blank(row.VideoLongitude) : null,
            photo, name, designation);
    }

    /// <summary>The page's address of a stored file of the consultant app (null when the id is not a plain file name).</summary>
    private static string? File(string zedId, string level, string folder, string? photoId, string extension) =>
        Blank(photoId) is { } id ? MilestoneFiles.Url(zedId, level, $"consultancymobileapi/SaPhotos/{zedId}/{level}/{folder}/{id}{extension}") : null;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
