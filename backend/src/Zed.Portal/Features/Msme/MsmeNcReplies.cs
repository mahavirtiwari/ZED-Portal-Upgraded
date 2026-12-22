using System.Data.Common;
using System.Globalization;
using Zed.Core.Assessment;
using Zed.Core.Data;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-22 (the user's approved design msme-web-nc-design.html: the applicant's web NC section "is not aligned with the mobile app
/// changes in NC section"): what the read-only web NC page needs to show the ZED MSME app's NC screen checkpoint by checkpoint.
/// <list type="bullet">
/// <item>The checkpoints each round raised (<see cref="NcRaisedCheckpoints"/>, the app's rule): only those hang under their requirement.</item>
/// <item>The unit's reply per checkpoint (<see cref="NcCheckpointReplies"/>, migration 0263): the comment, when it was sent, and the
/// live camera photos, served by the MSME's own files endpoint (<see cref="MsmeEvidenceFilesController"/>, source ncN) for the
/// ZED ID of the sign-in cookie only.</item>
/// <item>The round's last day for the replies (MsmeCertifications.NcFinalClosureDt).</item>
/// </list>
/// Surveillance types read ZED_SURVEILLANCE with the level's code, as the NC help does (<see cref="MsmeNcHelp.Source"/>). Read only.
/// </summary>
public static class MsmeNcReplies
{
    /// <param name="Url">The photo's address on the MSME's files endpoint.</param>
    /// <param name="TakenAt">The app's stamp of when the photo was taken.</param>
    public sealed record ReplyPhoto(string Url, string? TakenAt);

    /// <param name="Round">The NC round (1 … 5) the reply answers.</param>
    public sealed record CheckpointReply(int Round, string SectionCode, string RequirementCode, string OptionCode, string? Comment, DateTime? RepliedOn,
        List<ReplyPhoto> Photos);

    /// <param name="Answer">"No" or "Partial": the answer that raised it.</param>
    /// <param name="Remarks">The assessor's remark on the checkpoint.</param>
    public sealed record RaisedCheckpoint(int Round, string SectionCode, string RequirementCode, string OptionCode, string Answer, string? Remarks);

    /// <summary>The replies' last day of the unit's level. @ZedId, @Certification.</summary>
    public static string DueSql(string schema) =>
        $"SELECT TOP (1) c.NcFinalClosureDt FROM {schema}.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification ORDER BY c.Id DESC;";

    public sealed class DueRow
    {
        public DateTime? NcFinalClosureDt { get; init; }
    }

    /// <summary>The schema a type's rows are on and its level code there ("SilverSurveillance" → ZED_SURVEILLANCE.dbo, "Silver").</summary>
    public static (string Schema, string Level) Source(string type) => MsmeNcHelp.Source(type);

    /// <summary>
    /// The unit's checkpoint replies of every round up to <paramref name="ncCount"/>, each photo as the files endpoint's address of its
    /// round (<paramref name="links"/>: the round's file links; a photo it cannot serve is left out).
    /// </summary>
    public static async Task<List<CheckpointReply>> RepliesAsync(ISqlExecutor db, string zedId, string type, int ncCount, string photosBase,
        Func<int, AssessmentFileLinks> links, ILogger log, CancellationToken ct)
    {
        var (schema, level) = Source(type);
        var replies = await NcCheckpointReplies.LoadAsync(db, zedId, level, log, ct, schema);
        return replies
            .Where(r => r.NcCount >= 1 && r.NcCount <= ncCount)
            .Select(r =>
            {
                var roundLinks = links(r.NcCount);
                var photos = r.Photos
                    .Select(p => (Url: roundLinks.Url(PhotoAddress(photosBase, zedId, level, p.FileName)), p.TimeStamp))
                    .Where(p => p.Url is not null)
                    .Select(p => new ReplyPhoto(p.Url!, p.TimeStamp))
                    .ToList();
                return new CheckpointReply(r.NcCount, r.SectionCode, r.RequirementCode, r.OptionCode, r.Comment, r.RepliedOn, photos);
            })
            .ToList();
    }

    /// <summary>Lists round <paramref name="round"/>'s reply photos in <paramref name="links"/> (what the files endpoint may serve).</summary>
    public static async Task AddPhotosAsync(ISqlExecutor db, string zedId, string type, int round, string photosBase, AssessmentFileLinks links,
        ILogger log, CancellationToken ct)
    {
        // Only the round's own photos are listed; the earlier rounds' go to links nobody keeps.
        var others = new AssessmentFileLinks(zedId, links.Certification, "none");
        await RepliesAsync(db, zedId, type, round, photosBase, n => n == round ? links : others, log, ct);
    }

    /// <summary>
    /// The checkpoints round <paramref name="round"/> raised on its requirements (the round report's rows: SectionCode, RequirementCode),
    /// in their order; none when they are not known (an old round).
    /// </summary>
    public static async Task<List<RaisedCheckpoint>> RaisedAsync(ISqlExecutor db, string zedId, string type, int round,
        IEnumerable<IDictionary<string, object?>> requirements, ILogger log, CancellationToken ct)
    {
        var (schema, level) = Source(type);
        var map = await NcRaisedCheckpoints.LoadAsync(db, schema, zedId, level, round, log, ct);
        if (map.Count == 0) return [];
        var list = new List<RaisedCheckpoint>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in requirements)
        {
            var sc = r.Text("SectionCode").Trim();
            var rc = r.Text("RequirementCode").Trim();
            if (!seen.Add(sc + "|" + rc)) continue;
            foreach (var option in map.Of(sc, rc))
                if (map.Answer(sc, rc, option) is { } answer)
                    list.Add(new RaisedCheckpoint(round, sc, rc, option, answer, map.Remarks(sc, rc, option)));
        }
        return list;
    }

    /// <summary>The replies' last day as yyyy-MM-dd; null when not set or not read.</summary>
    public static async Task<string?> DueDateAsync(ISqlExecutor db, string zedId, string type, ILogger log, CancellationToken ct)
    {
        var (schema, level) = Source(type);
        try
        {
            var row = (await db.QuerySqlAsync<DueRow>(DueSql(schema), new { ZedId = NcCheckpointReplies.Ansi(zedId), Certification = NcCheckpointReplies.Ansi(level) }, ct))
                .FirstOrDefault();
            return row?.NcFinalClosureDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log.LogDebug(ex, "NC last day of {ZedId} {Type} not read", zedId, type);
            return null;
        }
    }

    /// <summary>
    /// {PhotosBasePath}{ZedId}/{level}/Evidences/{PhotoId}.{ext}, where the apps keep the reply photos (as the round's evidence
    /// documents); null when a part is not one plain segment.
    /// </summary>
    internal static string? PhotoAddress(string photosBase, string zedId, string level, string fileName)
    {
        string[] parts = [zedId.Trim(), level.Trim(), fileName.Trim()];
        if (photosBase.Length == 0 || parts.Any(p => p.Length == 0 || p.Contains("..", StringComparison.Ordinal) || p.IndexOfAny(['/', '\\', '?', '#', '%']) >= 0))
            return null;
        return $"{photosBase}{parts[0]}/{parts[1]}/Evidences/{parts[2]}";
    }
}
