using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-22 (migration 0264; the user's approved NC review design "nc-review-view-first-design.html": "This conformance button
/// should only be active after picture has been viewed by the assessor"; then: "In a particular checkpoint, till all evidences are
/// not being opened, their respective conformance level should not be visible"): which file of the unit's NC reply the reviewing
/// assessor opened, kept per file on the file's own legacy row (NcViewedBy / NcViewedOn).
/// <list type="bullet">
/// <item>The files of a checkpoint's reply in a round are the requirement's reply document of the round (dbo.MsmeEvidences with a
/// synced file, the "File sent by the unit" every checkpoint card of the requirement shows) and, when the checkpoint has its own
/// reply (ZED MSME app, migration 0263), its photos (Bronze dbo.MsmePhotos, other levels dbo.SaRequirementPhotos) — exactly the
/// files the staff pages show with View.</item>
/// <item>A checkpoint (or a requirement without checkpoints) of an NC round is answered only when every one of those files was
/// opened by the assessor answering; a reply without files (text only) is never held, nor is the first assessment.</item>
/// <item>A file opened by another user counts as not opened: the view is the last assessor's who opened it.</item>
/// </list>
/// The statements run on the unit's own database (main, or surveillance for a surveillance round), schema dbo.
/// </summary>
public static class NcReplyViews
{
    /// <summary>A reply document (dbo.MsmeEvidences row).</summary>
    public const string Evidence = "evidence";

    /// <summary>A checkpoint's reply photo (dbo.MsmePhotos for Bronze, else dbo.SaRequirementPhotos).</summary>
    public const string Photo = "photo";

    /// <summary>The refusal of a conformance answered before every file of the reply was opened.</summary>
    public static string Message(int opened, int total) => total <= 1
        ? "View the unit's reply first to answer conformance."
        : $"Open all evidences of the unit's reply to answer conformance ({opened} of {total} opened).";

    /// <summary>
    /// The files of the NC reply of a requirement row (@Id = its dbo.MsmeRequirements.Id; nothing for the first assessment), with
    /// whether @UserId opened each. Photos only of checkpoints whose reply is complete (MsmeRepliedOn), as the pages show them.
    /// @Id, @ZedId, @Certification, @UserId.
    /// </summary>
    public const string FilesSql = """
        SELECT CAST('evidence' AS varchar(10)) AS Kind, CAST(e.Id AS bigint) AS Id, CAST(NULL AS varchar(50)) AS OptionCode,
            CAST(LTRIM(RTRIM(e.EvidenceId)) AS varchar(100)) AS FileName, CAST(NULL AS varchar(50)) AS Extension,
            CAST(CASE WHEN e.NcViewedBy = @UserId THEN 1 ELSE 0 END AS bit) AS Viewed
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeEvidences e ON e.ZedId = r.ZedId AND e.SectionType = r.SectionType AND e.RequirementId = r.RequirementId
            AND ISNULL(e.NcCount, 0) = ISNULL(r.NcCount, 0)
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) > 0
          AND e.SyncedDate IS NOT NULL AND LEN(LTRIM(RTRIM(ISNULL(e.EvidenceId, '')))) > 0
        UNION ALL
        SELECT 'photo', CAST(p.Id AS bigint), CAST(LTRIM(RTRIM(p.OptionCode)) AS varchar(50)), CAST(p.PhotoId AS varchar(100)),
            CAST(p.PhotoExtension AS varchar(50)), CAST(CASE WHEN p.NcViewedBy = @UserId THEN 1 ELSE 0 END AS bit)
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmePhotos p ON p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.RequirementId = r.RequirementId
            AND ISNULL(p.NcCount, 0) = ISNULL(r.NcCount, 0)
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND r.SectionType = 'Bronze' AND ISNULL(r.NcCount, 0) > 0
          AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NOT NULL
          AND EXISTS (SELECT 1 FROM dbo.MsmeOptions o WHERE o.ZedId = r.ZedId AND o.SectionType = r.SectionType AND ISNULL(o.NcCount, 0) = ISNULL(r.NcCount, 0)
              AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
              AND LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(p.OptionCode)) AND o.MsmeRepliedOn IS NOT NULL)
        UNION ALL
        SELECT 'photo', CAST(p.Id AS bigint), CAST(LTRIM(RTRIM(p.OptionCode)) AS varchar(50)), CAST(p.PhotoId AS varchar(100)),
            CAST(p.SaPhotoExtension AS varchar(50)), CAST(CASE WHEN p.NcViewedBy = @UserId THEN 1 ELSE 0 END AS bit)
        FROM dbo.MsmeRequirements r
        JOIN dbo.SaRequirementPhotos p ON p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.RequirementId = r.RequirementId
            AND ISNULL(p.NcCount, 0) = ISNULL(r.NcCount, 0)
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND r.SectionType <> 'Bronze' AND ISNULL(r.NcCount, 0) > 0
          AND p.PhotoType = 'EvidencePhotos' AND p.OptionCode IS NOT NULL
          AND EXISTS (SELECT 1 FROM dbo.MsmeOptions o WHERE o.ZedId = r.ZedId AND o.SectionType = r.SectionType AND ISNULL(o.NcCount, 0) = ISNULL(r.NcCount, 0)
              AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
              AND LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(p.OptionCode)) AND o.MsmeRepliedOn IS NOT NULL);
        """;

    public sealed class FileRow
    {
        public string? Kind { get; init; }
        public long Id { get; init; }
        public string? OptionCode { get; init; }
        public string? FileName { get; init; }
        public string? Extension { get; init; }
        public bool Viewed { get; init; }
    }

    /// <summary>A file of the reply: its kind and row id, the checkpoint it answers (null: the requirement's document), opened or not.</summary>
    public sealed record File(string Kind, long Id, string? OptionCode, bool Viewed);

    /// <summary>The files of a checkpoint's reply still to open and all of them.</summary>
    public sealed record Gate(int Opened, int Total)
    {
        public bool Locked => Opened < Total;
        public string Message => NcReplyViews.Message(Opened, Total);
    }

    /// <summary>
    /// The files of a requirement row's NC reply with this user's views (only those the pages show: a document with a plain file id,
    /// a photo with a plain id and a picture extension). Empty when they cannot be read (logged; nothing is held then).
    /// </summary>
    public static async Task<IReadOnlyList<File>> FilesAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, string userId,
        ILogger? log, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<FileRow>(FilesSql, new
            {
                Id = requirementRowId, ZedId = NcCheckpointReplies.Ansi(zedId.Trim()), Certification = NcCheckpointReplies.Ansi(level.Trim()),
                UserId = NcCheckpointReplies.Ansi(userId.Trim()),
            }, ct);
            return Shown(rows);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log?.LogWarning(ex, "NC reply views of requirement {Id} of {ZedId} {Level} not read (migration 0264?)", requirementRowId, zedId, level);
            return [];
        }
    }

    /// <summary>The rule of <see cref="FilesAsync"/> on rows already read: the files the pages show.</summary>
    public static IReadOnlyList<File> Shown(IEnumerable<FileRow> rows) =>
        rows.Where(r => r.Kind == Evidence
                ? r.FileName is { Length: > 0 } f && !f.Contains('/') && !f.Contains('\\')
                : r.Kind == Photo && NcCheckpointReplies.IsReplyPhoto(r.FileName, r.Extension))
            .Select(r => new File(r.Kind!, r.Id, Blank(r.OptionCode), r.Viewed))
            .ToList();

    /// <summary>
    /// The gate of one checkpoint (<paramref name="optionCode"/>; null for a requirement without checkpoints): the requirement's
    /// documents and the checkpoint's own photos.
    /// </summary>
    public static Gate For(IReadOnlyList<File> files, string? optionCode)
    {
        var mine = files.Where(f => f.OptionCode is null || (optionCode is not null && SameCode(f.OptionCode, optionCode))).ToList();
        return new Gate(mine.Count(f => f.Viewed), mine.Count);
    }

    /// <summary>The first checkpoint among <paramref name="optionCodes"/> whose reply is not opened yet, else null.</summary>
    public static Gate? FirstLocked(IReadOnlyList<File> files, IEnumerable<string?> optionCodes) =>
        optionCodes.Select(o => For(files, o)).FirstOrDefault(g => g.Locked);

    /// <summary>
    /// Records that @UserId opened a reply file of the unit's NC round (a row of an NC round of this unit and level only; the photo's
    /// table by the level, as the reply stores it). @Kind, @Id, @ZedId, @Certification, @UserId. Returns the rows changed (0: not its file).
    /// </summary>
    public const string MarkSql = """
        SET NOCOUNT OFF;
        IF @Kind = 'evidence'
            UPDATE dbo.MsmeEvidences SET NcViewedBy = @UserId, NcViewedOn = GETDATE()
            WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) > 0;
        ELSE IF @Certification = 'Bronze'
            UPDATE dbo.MsmePhotos SET NcViewedBy = @UserId, NcViewedOn = GETDATE()
            WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'EvidencePhotos' AND ISNULL(NcCount, 0) > 0;
        ELSE
            UPDATE dbo.SaRequirementPhotos SET NcViewedBy = @UserId, NcViewedOn = GETDATE()
            WHERE Id = @Id AND ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'EvidencePhotos' AND ISNULL(NcCount, 0) > 0;
        """;

    /// <summary>Records the view (<see cref="MarkSql"/>); false when the kind is unknown or the row is not a reply file of the unit's NC round.</summary>
    public static async Task<bool> MarkAsync(ISqlExecutor db, string zedId, string level, string? kind, long id, string userId, CancellationToken ct)
    {
        if (kind is not (Evidence or Photo) || id <= 0) return false;
        var changed = await db.ExecuteSqlAsync(MarkSql, new
        {
            Kind = NcCheckpointReplies.Ansi(kind), Id = id, ZedId = NcCheckpointReplies.Ansi(zedId.Trim()),
            Certification = NcCheckpointReplies.Ansi(level.Trim()), UserId = NcCheckpointReplies.Ansi(userId.Trim()),
        }, ct);
        return changed > 0;
    }

    /// <summary>The NC reply files of a level @UserId opened (every round). @ZedId, @Certification, @UserId.</summary>
    public const string ViewedSql = """
        SELECT CAST('evidence' AS varchar(10)) AS Kind, CAST(Id AS bigint) AS Id FROM dbo.MsmeEvidences
        WHERE ZedId = @ZedId AND SectionType = @Certification AND NcViewedBy = @UserId
        UNION ALL
        SELECT 'photo', CAST(Id AS bigint) FROM dbo.MsmePhotos
        WHERE ZedId = @ZedId AND Certification = @Certification AND @Certification = 'Bronze' AND PhotoType = 'EvidencePhotos' AND NcViewedBy = @UserId
        UNION ALL
        SELECT 'photo', CAST(Id AS bigint) FROM dbo.SaRequirementPhotos
        WHERE ZedId = @ZedId AND Certification = @Certification AND @Certification <> 'Bronze' AND PhotoType = 'EvidencePhotos' AND NcViewedBy = @UserId;
        """;

    public sealed class ViewedRow
    {
        public string? Kind { get; init; }
        public long Id { get; init; }
    }

    /// <summary>The reply files a user opened, by kind, for the page to show each one's "Viewed" chip after a reload.</summary>
    public sealed record Viewed(IReadOnlyList<long> Evidences, IReadOnlyList<long> Photos)
    {
        public static readonly Viewed None = new([], []);
    }

    /// <summary>The files @UserId opened (<see cref="ViewedSql"/>); none when they cannot be read (logged).</summary>
    public static async Task<Viewed> ViewedAsync(ISqlExecutor db, string zedId, string level, string userId, ILogger? log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level) || string.IsNullOrWhiteSpace(userId)) return Viewed.None;
        try
        {
            var rows = await db.QuerySqlAsync<ViewedRow>(ViewedSql, new
            {
                ZedId = NcCheckpointReplies.Ansi(zedId.Trim()), Certification = NcCheckpointReplies.Ansi(level.Trim()), UserId = NcCheckpointReplies.Ansi(userId.Trim()),
            }, ct);
            return new Viewed(rows.Where(r => r.Kind == Evidence).Select(r => r.Id).Distinct().ToList(),
                rows.Where(r => r.Kind == Photo).Select(r => r.Id).Distinct().ToList());
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log?.LogWarning(ex, "NC reply views of {ZedId} {Level} not read (migration 0264?)", zedId, level);
            return Viewed.None;
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Codes compared as the pages do: trimmed, case ignored, "01" the same as "1".</summary>
    private static bool SameCode(string a, string b)
    {
        static string Key(string s)
        {
            var t = s.Trim().ToLowerInvariant();
            return t.Length > 0 && t.All(char.IsAsciiDigit) && long.TryParse(t, out var n) ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : t;
        }
        return Key(a) == Key(b);
    }
}
