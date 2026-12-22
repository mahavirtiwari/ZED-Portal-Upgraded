using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-21 (migration 0263; the user's approved design "ZED MSME app – closing NCs, one checkpoint at a time": "only show those
/// checkpoints where NC is raised and applicant will upload the relevant document and provide the comment against the same"): the
/// unit's reply to an NC round per raised checkpoint (<see cref="NcRaisedCheckpoints"/>): live camera photos and a comment.
/// <list type="bullet">
/// <item>The photos are reply photos of the requirement as before (Bronze dbo.MsmePhotos, other levels dbo.SaRequirementPhotos,
/// PhotoType 'EvidencePhotos', the round's NcCount) with the checkpoint's code in their new OptionCode column.</item>
/// <item>The comment is on the round's own checkpoint row (dbo.MsmeOptions, NcCount = the round): MsmeReply, and MsmeRepliedOn once
/// the reply is complete (its photos stored and the requirement's evidence PDF written again with every photo of the requirement).</item>
/// <item>The requirement's own reply, which the staff pages, the legacy procedures and the NC close read, follows: its MsmeRemarks are
/// the checkpoints' comments ("Checkpoint 1: …", one per line), its review is reset as the legacy procedure did, and its evidence
/// counts as synced (MsmeEvidences.SyncedDate) only when every raised checkpoint has its reply.</item>
/// </list>
/// A requirement answered as a whole by an older app (photos without OptionCode) keeps that reply; nothing here changes it.
/// The statements run on the unit's own database (main, or surveillance for a surveillance round), schema dbo.
/// </summary>
public static class NcCheckpointReplies
{
    /// <summary>The longest comment (the app's box takes 500 characters).</summary>
    public const int CommentMax = 500;

    // ------------------------------------------------------------------ the open round

    /// <summary>The unit's requirement row of the open round: its codes (the reply never trusts the app's). @ZedId, @Certification, @RequirementId.</summary>
    public const string RequirementSql = """
        SELECT TOP (1) CAST(LTRIM(RTRIM(r.SectionCode)) AS varchar(50)) AS SectionCode, CAST(LTRIM(RTRIM(r.RequirementCode)) AS varchar(50)) AS RequirementCode,
            CAST(ISNULL(r.NcCount, 0) AS int) AS NcCount
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeCertifications c ON c.ZedId = r.ZedId AND c.Certification = r.SectionType
        WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND r.RequirementId = @RequirementId
          AND ISNULL(c.NcCount, 0) > 0 AND ISNULL(r.NcCount, 0) = ISNULL(c.NcCount, 0)
        ORDER BY r.Id DESC;
        """;

    public sealed class RequirementRow
    {
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public int NcCount { get; init; }
    }

    /// <summary>
    /// One reply photo of a checkpoint (one request per photo, as the requirement's reply). The first photo of a reply removes the
    /// checkpoint's earlier photos of the round and marks it (and its requirement's evidence) not replied until the last one.
    /// @ZedId, @Certification, @RequirementId, @NcCount, @OptionCode, @IsFirst, @PhotoId, @Name, @TimeStamp, @Latitude, @Longitude, @Extension.
    /// </summary>
    public const string PhotoSql = """
        SET XACT_ABORT ON; SET NOCOUNT ON;
        DECLARE @EvidenceId varchar(50) = (SELECT TOP (1) EvidenceId FROM dbo.MsmeEvidences
            WHERE ZedId = @ZedId AND SectionType = @Certification AND RequirementId = @RequirementId AND NcCount = @NcCount);
        BEGIN TRAN;
        IF @IsFirst = 1
        BEGIN
            IF @Certification = 'Bronze'
                DELETE FROM dbo.MsmePhotos WHERE ZedId = @ZedId AND Certification = @Certification AND RequirementId = @RequirementId
                    AND NcCount = @NcCount AND PhotoType = 'EvidencePhotos' AND OptionCode = @OptionCode;
            ELSE
                DELETE FROM dbo.SaRequirementPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND RequirementId = @RequirementId
                    AND NcCount = @NcCount AND PhotoType = 'EvidencePhotos' AND OptionCode = @OptionCode;
            UPDATE dbo.MsmeOptions SET MsmeRepliedOn = NULL
                WHERE ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = @NcCount
                  AND LTRIM(RTRIM(SectionCode)) = @SectionCode AND LTRIM(RTRIM(RequirementCode)) = @RequirementCode AND LTRIM(RTRIM(OptionCode)) = @OptionCode;
            UPDATE dbo.MsmeEvidences SET SyncedDate = NULL
                WHERE ZedId = @ZedId AND SectionType = @Certification AND RequirementId = @RequirementId AND NcCount = @NcCount;
        END
        IF @Certification = 'Bronze'
            INSERT INTO dbo.MsmePhotos (ZedId, RequirementId, Certification, PhotoType, PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoExtension, NcCount, EvidenceId, OptionCode)
            VALUES (@ZedId, @RequirementId, @Certification, 'EvidencePhotos', @PhotoId, @Name, @TimeStamp, @Latitude, @Longitude, @Extension, @NcCount, @EvidenceId, @OptionCode);
        ELSE
            INSERT INTO dbo.SaRequirementPhotos (ZedId, RequirementId, Certification, PhotoType, PhotoId, Name, TimeStamp, Latitude, Longitude, SaPhotoExtension, NcCount, OptionCode)
            VALUES (@ZedId, @RequirementId, @Certification, 'EvidencePhotos', @PhotoId, @Name, @TimeStamp, @Latitude, @Longitude, @Extension, @NcCount, @OptionCode);
        COMMIT;
        """;

    /// <summary>The checkpoint's comment, after its last photo and the evidence PDF. @ZedId, @Certification, @NcCount, @SectionCode, @RequirementCode, @OptionCode, @Comment.</summary>
    public const string CommentSql = """
        UPDATE dbo.MsmeOptions SET MsmeReply = @Comment, MsmeRepliedOn = GETDATE()
        WHERE ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = @NcCount
          AND LTRIM(RTRIM(SectionCode)) = @SectionCode AND LTRIM(RTRIM(RequirementCode)) = @RequirementCode AND LTRIM(RTRIM(OptionCode)) = @OptionCode;
        """;

    /// <summary>
    /// The requirement's own reply after a checkpoint's: its remarks (the checkpoints' comments), its review reset as the legacy
    /// procedure did (Bronze: the desktop's columns, else the visit's), and its evidence synced when <c>@Complete</c>.
    /// @ZedId, @Certification, @RequirementId, @NcCount, @Remarks, @Complete.
    /// </summary>
    public const string RequirementReplySql = """
        SET XACT_ABORT ON; SET NOCOUNT ON;
        BEGIN TRAN;
        IF @Certification = 'Bronze'
            UPDATE dbo.MsmeRequirements SET MsmeRemarks = @Remarks, MsmeUpdatedDate = GETDATE(), AssessorRemarks = NULL, Conformance = NULL, OpenedFlag = NULL
            WHERE ZedId = @ZedId AND RequirementId = @RequirementId AND NcCount = @NcCount AND SectionType = @Certification;
        ELSE
            UPDATE dbo.MsmeRequirements SET MsmeRemarks = @Remarks, MsmeUpdatedDate = GETDATE(), SaAssessorRemarks = NULL, SaConformance = NULL, OpenedFlag = NULL
            WHERE ZedId = @ZedId AND RequirementId = @RequirementId AND NcCount = @NcCount AND SectionType = @Certification;
        IF @Complete = 1
            UPDATE dbo.MsmeEvidences SET SyncedDate = GETDATE(), DocumentOpenedTime = NULL
            WHERE ZedId = @ZedId AND RequirementId = @RequirementId AND NcCount = @NcCount AND SectionType = @Certification;
        COMMIT;
        """;

    /// <summary>
    /// The checkpoints of the open round's requirements (all, or one with @RequirementId), in their order, with the unit's replies and
    /// whether the requirement was answered as a whole by an older app (reply photos without a checkpoint). @ZedId, @Certification, @RequirementId.
    /// </summary>
    public const string RoundSql = """
        SELECT CAST(r.RequirementId AS int) AS RequirementId, CAST(LTRIM(RTRIM(r.SectionCode)) AS varchar(50)) AS SectionCode,
            CAST(LTRIM(RTRIM(r.RequirementCode)) AS varchar(50)) AS RequirementCode, CAST(LTRIM(RTRIM(o.OptionCode)) AS varchar(50)) AS OptionCode,
            CAST(o.MsmeReply AS nvarchar(500)) AS Comment, CAST(CASE WHEN o.MsmeRepliedOn IS NULL THEN 0 ELSE 1 END AS bit) AS Replied,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.MsmePhotos p WHERE p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.RequirementId = r.RequirementId
                                     AND p.NcCount = r.NcCount AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NULL AND r.SectionType = 'Bronze')
                        OR EXISTS (SELECT 1 FROM dbo.SaRequirementPhotos p WHERE p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.RequirementId = r.RequirementId
                                     AND p.NcCount = r.NcCount AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NULL AND r.SectionType <> 'Bronze')
                      THEN 1 ELSE 0 END AS bit) AS RequirementReplied
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeCertifications c ON c.ZedId = r.ZedId AND c.Certification = r.SectionType
        JOIN dbo.MsmeOptions o ON o.ZedId = r.ZedId AND o.SectionType = r.SectionType AND ISNULL(o.NcCount, 0) = ISNULL(r.NcCount, 0)
            AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
        WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(c.NcCount, 0) > 0 AND ISNULL(r.NcCount, 0) = ISNULL(c.NcCount, 0)
          AND (@RequirementId IS NULL OR r.RequirementId = @RequirementId)
        ORDER BY TRY_CAST(r.SectionCode AS int), r.SectionCode, TRY_CAST(r.RequirementCode AS int), r.RequirementCode, TRY_CAST(o.OptionCode AS int), o.OptionCode;
        """;

    public sealed class RoundRow
    {
        public int RequirementId { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? OptionCode { get; init; }
        public string? Comment { get; init; }
        public bool Replied { get; init; }
        public bool RequirementReplied { get; init; }
    }

    // ------------------------------------------------------------------ every round (staff pages, the app's NC details)

    /// <summary>The unit's checkpoint replies of a level, every round. @ZedId, @Certification.</summary>
    public const string RepliesSql = """
        SELECT CAST(ISNULL(o.NcCount, 0) AS int) AS NcCount, CAST(LTRIM(RTRIM(o.SectionCode)) AS varchar(50)) AS SectionCode,
            CAST(LTRIM(RTRIM(o.RequirementCode)) AS varchar(50)) AS RequirementCode, CAST(LTRIM(RTRIM(o.OptionCode)) AS varchar(50)) AS OptionCode,
            CAST(o.MsmeReply AS nvarchar(500)) AS Comment, o.MsmeRepliedOn AS RepliedOn
        FROM dbo.MsmeOptions o
        WHERE o.ZedId = @ZedId AND o.SectionType = @Certification AND o.MsmeRepliedOn IS NOT NULL
        ORDER BY ISNULL(o.NcCount, 0), o.Id;
        """;

    /// <summary>The reply photos of those checkpoints. @ZedId, @Certification.</summary>
    public const string PhotosSql = """
        SELECT CAST(ISNULL(p.NcCount, 0) AS int) AS NcCount, CAST(LTRIM(RTRIM(r.SectionCode)) AS varchar(50)) AS SectionCode,
            CAST(LTRIM(RTRIM(r.RequirementCode)) AS varchar(50)) AS RequirementCode, CAST(LTRIM(RTRIM(p.OptionCode)) AS varchar(50)) AS OptionCode,
            CAST(p.PhotoId AS varchar(50)) AS PhotoId, CAST(p.PhotoExtension AS varchar(50)) AS Extension, CAST(p.TimeStamp AS varchar(50)) AS TimeStamp,
            CAST(p.Latitude AS varchar(50)) AS Latitude, CAST(p.Longitude AS varchar(50)) AS Longitude, CAST(p.Id AS bigint) AS Id
        FROM dbo.MsmePhotos p
        JOIN dbo.MsmeRequirements r ON r.ZedId = p.ZedId AND r.SectionType = p.Certification AND r.RequirementId = p.RequirementId AND ISNULL(r.NcCount, 0) = ISNULL(p.NcCount, 0)
        WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NOT NULL
        UNION ALL
        SELECT CAST(ISNULL(p.NcCount, 0) AS int), CAST(LTRIM(RTRIM(r.SectionCode)) AS varchar(50)), CAST(LTRIM(RTRIM(r.RequirementCode)) AS varchar(50)),
            CAST(LTRIM(RTRIM(p.OptionCode)) AS varchar(50)), CAST(p.PhotoId AS varchar(50)), CAST(p.SaPhotoExtension AS varchar(50)), CAST(p.TimeStamp AS varchar(50)),
            CAST(p.Latitude AS varchar(50)), CAST(p.Longitude AS varchar(50)), CAST(p.Id AS bigint)
        FROM dbo.SaRequirementPhotos p
        JOIN dbo.MsmeRequirements r ON r.ZedId = p.ZedId AND r.SectionType = p.Certification AND r.RequirementId = p.RequirementId AND ISNULL(r.NcCount, 0) = ISNULL(p.NcCount, 0)
        WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NOT NULL
        ORDER BY NcCount, Id;
        """;

    public sealed class ReplyRow
    {
        public int NcCount { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? OptionCode { get; init; }
        public string? Comment { get; init; }
        public DateTime? RepliedOn { get; init; }
    }

    public sealed class PhotoRow
    {
        public int NcCount { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? OptionCode { get; init; }
        public string? PhotoId { get; init; }
        public string? Extension { get; init; }
        public string? TimeStamp { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        public long Id { get; init; }
    }

    /// <summary>A reply photo: its file is Photos/{ZedId}/{level}/Evidences/{PhotoId}.{Extension} of the apps' storage.</summary>
    public sealed record Photo(string PhotoId, string Extension, string? TimeStamp, double? Latitude, double? Longitude, long Id = 0)
    {
        public string FileName => PhotoId + "." + Extension;
    }

    /// <summary>A checkpoint's complete reply in a round.</summary>
    public sealed record Reply(int NcCount, string SectionCode, string RequirementCode, string OptionCode, string? Comment, DateTime? RepliedOn, IReadOnlyList<Photo> Photos);

    private static readonly Regex SafeId = new("^[A-Za-z0-9_-]{1,50}$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase) { "jpg", "jpeg", "png" };

    /// <summary>2026-12-22: a reply photo the staff pages show: a plain id and a picture extension (<see cref="NcReplyViews"/>).</summary>
    public static bool IsReplyPhoto(string? photoId, string? extension) =>
        photoId is { } id && SafeId.IsMatch(id.Trim()) && PictureExtensions.Contains(extension?.Trim() ?? "");

    /// <summary>
    /// 2026-12-22: a statement of this class on another schema: the main portal reads a surveillance level's replies from
    /// "ZED_SURVEILLANCE.dbo" (the applicant's web NC page). "dbo" leaves it as it is.
    /// </summary>
    public static string In(string sql, string schema) =>
        string.IsNullOrWhiteSpace(schema) || schema == "dbo" ? sql : sql.Replace("dbo.", schema.Trim() + ".", StringComparison.Ordinal);

    /// <summary>The replies with their photos (only photos with a plain id and a picture extension); empty when they cannot be read (logged).</summary>
    /// <param name="schema">2026-12-22: the schema of the unit's rows ("dbo", or "ZED_SURVEILLANCE.dbo" read from the main portal).</param>
    public static async Task<IReadOnlyList<Reply>> LoadAsync(ISqlExecutor db, string zedId, string level, ILogger? log, CancellationToken ct, string schema = "dbo")
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return [];
        try
        {
            var args = new { ZedId = Ansi(zedId.Trim()), Certification = Ansi(level.Trim()) };
            var replies = await db.QuerySqlAsync<ReplyRow>(In(RepliesSql, schema), args, ct);
            if (replies.Count == 0) return [];
            var photos = await db.QuerySqlAsync<PhotoRow>(In(PhotosSql, schema), args, ct);
            return Combine(replies, photos);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log?.LogWarning(ex, "NC checkpoint replies of {ZedId} {Level} not read (migration 0263?)", zedId, level);
            return [];
        }
    }

    /// <summary>The rule of <see cref="LoadAsync"/> on rows already read.</summary>
    public static IReadOnlyList<Reply> Combine(IEnumerable<ReplyRow> replies, IEnumerable<PhotoRow> photos)
    {
        var byKey = photos
            .Where(p => IsReplyPhoto(p.PhotoId, p.Extension))
            .GroupBy(p => Key(p.NcCount, p.SectionCode, p.RequirementCode, p.OptionCode))
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id)
                .Select(p => new Photo(p.PhotoId!.Trim(), p.Extension!.Trim().ToLowerInvariant(), Blank(p.TimeStamp), Number(p.Latitude), Number(p.Longitude), p.Id))
                .ToList());
        return replies
            .Select(r => new Reply(r.NcCount, r.SectionCode?.Trim() ?? "", r.RequirementCode?.Trim() ?? "", r.OptionCode?.Trim() ?? "", Blank(r.Comment), r.RepliedOn,
                byKey.TryGetValue(Key(r.NcCount, r.SectionCode, r.RequirementCode, r.OptionCode), out var list) ? list : []))
            .ToList();
    }

    // ------------------------------------------------------------------ the requirement's reply, the close

    /// <summary>
    /// The requirement's remarks from its checkpoints' comments: "Checkpoint N: comment", one per line, N the checkpoint's number in
    /// the requirement (its position, as the app numbers it). Cut to the column's 5000 characters.
    /// </summary>
    public static string? RequirementRemarks(IEnumerable<RoundRow> requirementRows)
    {
        var sb = new StringBuilder();
        var n = 0;
        foreach (var row in requirementRows)
        {
            n++;
            if (!row.Replied || Blank(row.Comment) is not { } comment) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(CultureInfo.InvariantCulture, $"Checkpoint {n}: {comment}");
        }
        var text = sb.ToString();
        return text.Length == 0 ? null : text.Length > 5000 ? text[..5000] : text;
    }

    /// <summary>A raised checkpoint still waiting for the unit's reply: the requirement ("1.2" by its codes) and the checkpoint's number.</summary>
    public sealed record Missing(string SectionCode, string RequirementCode, int CheckpointNo);

    /// <summary>
    /// The raised checkpoints of the open round without a reply. Only requirements whose raised checkpoints are known (<paramref name="raised"/>)
    /// and that were not answered as a whole by an older app are checked: an old case that cannot be checked is never held.
    /// </summary>
    public static IReadOnlyList<Missing> Unanswered(IEnumerable<RoundRow> round, NcRaisedCheckpoints.Map raised)
    {
        var missing = new List<Missing>();
        foreach (var requirement in round.GroupBy(r => (r.SectionCode?.Trim() ?? "", r.RequirementCode?.Trim() ?? "", r.RequirementId)))
        {
            var rows = requirement.ToList();
            if (rows.Any(r => r.RequirementReplied)) continue;
            for (var i = 0; i < rows.Count; i++)
                if (!rows[i].Replied && raised.IsRaised(requirement.Key.Item1, requirement.Key.Item2, rows[i].OptionCode))
                    missing.Add(new Missing(requirement.Key.Item1, requirement.Key.Item2, i + 1));
        }
        return missing;
    }

    /// <summary>Every raised checkpoint of the requirement has its reply (true when none is known: the old rule, its photos alone).</summary>
    public static bool Complete(IReadOnlyList<RoundRow> requirementRows, NcRaisedCheckpoints.Map raised) =>
        requirementRows.Count == 0 || Unanswered(requirementRows, raised).Count == 0;

    /// <summary>The app's message when the close waits for replies.</summary>
    public static string MissingMessage(IReadOnlyList<Missing> missing)
    {
        var list = string.Join(", ", missing.Take(5).Select(m => $"{m.SectionCode}.{m.RequirementCode} checkpoint {m.CheckpointNo}"));
        if (missing.Count > 5) list += ", …";
        return missing.Count == 1
            ? $"Please reply to the non-conformance on {list} before you close the non-conformances."
            : $"Please reply to all {missing.Count} non-conformances before you close them ({list}).";
    }

    private static string Key(int nc, string? s, string? r, string? o) => $"{nc}|{s?.Trim()}|{r?.Trim()}|{o?.Trim()}".ToUpperInvariant();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static double? Number(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    public static DbString Ansi(string value) => new() { Value = value, IsAnsi = true, Length = 50 };
}
