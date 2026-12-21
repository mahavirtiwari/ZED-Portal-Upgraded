using Zed.Core.Assessment;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-21 (migration 0263): the unit's reply to one raised checkpoint of an NC round, as the staff NC review pages show it next
/// to that checkpoint (desktop assessment and site review; <see cref="NcCheckpointReplies"/>). Requirement-level replies of older
/// apps stay on the requirement as before.
/// </summary>
public sealed record NcCheckpointReplyView(int NcCount, string SectionCode, string RequirementCode, string OptionCode, string? Comment,
    DateTime? RepliedOn, IReadOnlyList<NcCheckpointReplyView.Photo> Photos)
{
    /// <summary>A live camera photo with its stamp (taken at, where); 2026-12-22: its row id, for the assessor's "viewed" (migration 0264).</summary>
    public sealed record Photo(string? Url, string? TakenAt, double? Latitude, double? Longitude, long Id = 0);

    /// <param name="url">The photo file's URL from its name in the level's Evidences folder (null hides the photo).</param>
    public static async Task<IReadOnlyList<NcCheckpointReplyView>> LoadAsync(ISqlExecutor db, string zedId, string level, Func<string, string?> url,
        ILogger log, CancellationToken ct) =>
        (await NcCheckpointReplies.LoadAsync(db, zedId, level, log, ct))
            .Select(r => new NcCheckpointReplyView(r.NcCount, r.SectionCode, r.RequirementCode, r.OptionCode, r.Comment, r.RepliedOn,
                r.Photos.Select(p => new Photo(url(p.FileName), p.TimeStamp, p.Latitude, p.Longitude, p.Id)).Where(p => p.Url is not null).ToList()))
            .ToList();
}
