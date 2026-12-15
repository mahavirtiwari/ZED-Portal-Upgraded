using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-12-14 (the user: "when the assessment agency sends a case back to the desktop assessor, the assessor cannot see the agency's
/// comment"). SP_MONITORING_SEND_BACK_TO_ASSESSOR keeps the remarks in dbo.AssessorComments: AssessmentType 'SB' from the quality
/// check (status 5 / 15, the usual send back) and 'RJ' from a rejection (7 / 17). The assessment pages read only the 'RJ' one
/// (SP_ASSESSMENT_DA_DETAILS' SendBackRemarks, shown in the fifth NC round only), so the assessor never saw a quality-check send back,
/// and the work lists showed nothing. This reads the open send back of a case for the assessor's lists and both details pages:
/// <list type="bullet">
/// <item>open: the case is with its assessor again (SendBackStatus 1, status 3 / 4 desktop, 13 / 14 remote / onsite) and the send
/// back is newer than the assessor's last final submit ('DA' / 'SA' comment, or the SA app's "Final Submit" meeting);</item>
/// <item>who: the sender stamped on the comment row by <see cref="StampAsync"/> (QoBy / QoByName, migration 0088's "who took the
/// step"); a send back saved before 2026-12-14 has none and reads as the case's agency.</item>
/// </list>
/// </summary>
public static class SentBackNote
{
    /// <summary>The send back shown to the assessor (the list rows carry the same as SentBackOn / SentBackBy / SentBackRemarks).</summary>
    public sealed record Note(DateTime? At, string By, string? Remarks, bool FromRejection);

    public const string LastIdSql = "SELECT CAST(ISNULL(MAX(Id), 0) AS bigint) FROM dbo.AssessorComments;";

    /// <summary>The comment row(s) the procedure just wrote for this send back get who sent it.</summary>
    public const string StampSql = """
        UPDATE dbo.AssessorComments SET QoBy = @By, QoByName = @ByName
        WHERE Id > @Since AND ZedId = @ZedId AND Certification = @Certification AND AssessmentType IN ('SB', 'RJ') AND QoBy IS NULL;
        """;

    internal const string OpenSql = """
        SELECT P.ZedId, P.Certification, C.Id, C.CertificationStatusDate AS At, C.AssessorRemarks AS Remarks, C.AssessmentType AS Kind,
            C.QoByName AS ByName, P.CertificationBodyUserId AS AgencyId, U.UserName AS AgencyName
        FROM dbo.MsmeCertifications P
        CROSS APPLY (SELECT TOP 1 K.Id, K.CertificationStatusDate, K.AssessorRemarks, K.AssessmentType, K.QoByName FROM dbo.AssessorComments K
                     WHERE K.ZedId = P.ZedId AND K.Certification = P.Certification AND K.AssessmentType IN ('SB', 'RJ') ORDER BY K.Id DESC) C
        LEFT JOIN dbo.Users U ON U.UserId = P.CertificationBodyUserId
        WHERE P.ZedId IN @ZedIds AND P.SendBackStatus = 1 AND P.CertificationStatus IN (3, 4, 13, 14)
            AND NOT EXISTS (SELECT 1 FROM dbo.AssessorComments F WHERE F.ZedId = P.ZedId AND F.Certification = P.Certification
                            AND F.AssessmentType IN ('DA', 'SA') AND F.Id > C.Id)
            AND NOT EXISTS (SELECT 1 FROM dbo.Meetings G WHERE G.ZedId = P.ZedId AND G.CertificationType = P.Certification
                            AND G.MeetingType = 'Final Submit' AND G.CreatedDate > C.CertificationStatusDate);
        """;

    /// <summary>A row of <see cref="OpenSql"/> (the column types as the tables have them).</summary>
    public sealed record OpenRow(string? ZedId, string? Certification, int Id, DateTime? At, string? Remarks, string? Kind, string? ByName,
        string? AgencyId, string? AgencyName);

    internal static Note ToNote(OpenRow r) => new(
        r.At,
        !string.IsNullOrWhiteSpace(r.ByName) ? r.ByName.Trim()
        : string.IsNullOrWhiteSpace(r.AgencyId) ? "Agency"
        : CaseHistory.Who("Agency", r.AgencyName, r.AgencyId),
        string.IsNullOrWhiteSpace(r.Remarks) ? null : r.Remarks.Trim(),
        string.Equals(r.Kind?.Trim(), "RJ", StringComparison.OrdinalIgnoreCase));

    /// <summary>The last comment Id before the procedure runs (long.MaxValue when unreadable: nothing is then stamped).</summary>
    public static async Task<long> MarkAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try { return (await db.QuerySqlAsync<long>(LastIdSql, null, ct)).FirstOrDefault(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Assessor comments mark not readable");
            return long.MaxValue;
        }
    }

    /// <summary>Who sent the case back, on the comment the procedure wrote (the send back is saved: a failure is logged only).</summary>
    public static async Task StampAsync(ISqlExecutor db, ILogger log, long since, string zedId, string level, string actorId, string who,
        CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(StampSql, new
            {
                Since = since,
                ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 100 },
                Certification = new Dapper.DbString { Value = level, IsAnsi = true, Length = 50 },
                By = new Dapper.DbString { Value = actorId.Length > 50 ? actorId[..50] : actorId, IsAnsi = true, Length = 50 },
                ByName = who.Length > 150 ? who[..150] : who,
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Who sent {ZedId} {Certification} back was not recorded", zedId, level);
        }
    }

    /// <summary>The open send back of the cases (by "ZedId|Certification"); empty when unreadable (logged).</summary>
    public static async Task<Dictionary<string, Note>> ReadAsync(ISqlExecutor db, ILogger log, IEnumerable<string> zedIds, CancellationToken ct)
    {
        var notes = new Dictionary<string, Note>(StringComparer.OrdinalIgnoreCase);
        var ids = zedIds.Select(z => z.Trim()).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return notes;
        try
        {
            foreach (var chunk in ids.Chunk(1000))
                foreach (var r in await db.QuerySqlAsync<OpenRow>(OpenSql, new { ZedIds = chunk }, ct))
                    notes[$"{r.ZedId?.Trim()}|{r.Certification?.Trim()}"] = ToNote(r);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The send back remarks could not be read");
        }
        return notes;
    }

    /// <summary>The open send back of one case, or null.</summary>
    public static async Task<Note?> ReadAsync(ISqlExecutor db, ILogger log, string zedId, string level, CancellationToken ct) =>
        (await ReadAsync(db, log, [zedId], ct)).GetValueOrDefault($"{zedId.Trim()}|{level.Trim()}");

    // ------------------------------------------------------------------ 2026-12-15: the remarks history of the desktop stage

    /// <summary>
    /// One entry of a case's desktop remarks history: the assessor's final remarks ("Assessor"), the quality check's send back
    /// ("SentBack") or a send back from a rejection ("Rejection").
    /// </summary>
    public sealed record TrailEntry(string Kind, DateTime? At, string? By, string? Remarks);

    internal const string TrailSql = """
        SELECT C.Id, C.CertificationStatusDate AS At, C.AssessorRemarks AS Remarks, C.AssessmentType AS Kind, C.QoByName AS ByName,
            P.CertificationBodyUserId AS AgencyId, U.UserName AS AgencyName, P.CertificationStatus AS Status
        FROM dbo.AssessorComments C
        JOIN dbo.MsmeCertifications P ON P.ZedId = C.ZedId AND P.Certification = C.Certification
        LEFT JOIN dbo.Users U ON U.UserId = P.CertificationBodyUserId
        WHERE C.ZedId = @ZedId AND C.Certification = @Certification AND C.AssessmentType IN ('DA', 'SB', 'RJ')
        ORDER BY C.Id DESC;
        """;

    /// <summary>A row of <see cref="TrailSql"/>.</summary>
    public sealed class TrailRow
    {
        public int Id { get; init; }
        public DateTime? At { get; init; }
        public string? Remarks { get; init; }
        public string? Kind { get; init; }
        public string? ByName { get; init; }
        public string? AgencyId { get; init; }
        public string? AgencyName { get; init; }
        public int? Status { get; init; }
    }

    /// <summary>
    /// 2026-12-15 (the user: "the assessor's first remark is not visible now, and the agency's send back remark is not visible
    /// either"). Each final submit overwrites MsmeCertifications.AssessorRemarks and the send back shows only while it is open,
    /// so after a resubmit both were gone from the page. Every one is kept in dbo.AssessorComments ('DA' at each final submit,
    /// 'SB' / 'RJ' at each send back): this reads them, newest first. A send back after the last desktop submit belongs to the
    /// desktop stage only while the case is still there (status 3 / 4 / 5 / 7); one to the site assessor (13 / 14) is left out.
    /// Empty when unreadable (logged).
    /// </summary>
    public static async Task<IReadOnlyList<TrailEntry>> ReadTrailAsync(ISqlExecutor db, ILogger log, string zedId, string level, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<TrailRow>(TrailSql, new
            {
                ZedId = new Dapper.DbString { Value = zedId.Trim(), IsAnsi = true, Length = 100 },
                Certification = new Dapper.DbString { Value = level.Trim(), IsAnsi = true, Length = 50 },
            }, ct);
            return Trail(rows);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The remarks history of {ZedId} {Certification} could not be read", zedId, level);
            return [];
        }
    }

    internal static IReadOnlyList<TrailEntry> Trail(IEnumerable<TrailRow> rows)
    {
        var list = rows.ToList();
        var lastSubmit = list.Where(r => Is(r.Kind, "DA")).Select(r => r.Id).DefaultIfEmpty(0).Max();
        var atDesktop = list.FirstOrDefault()?.Status is 3 or 4 or 5 or 7;
        var trail = new List<TrailEntry>();
        foreach (var r in list)
        {
            var remarks = string.IsNullOrWhiteSpace(r.Remarks) ? null : r.Remarks.Trim();
            if (Is(r.Kind, "DA"))
            {
                if (remarks is not null) trail.Add(new TrailEntry("Assessor", r.At, null, remarks));
                continue;
            }
            if (r.Id > lastSubmit && !atDesktop) continue;
            var note = ToNote(new OpenRow(null, null, r.Id, r.At, r.Remarks, r.Kind, r.ByName, r.AgencyId, r.AgencyName));
            trail.Add(new TrailEntry(note.FromRejection ? "Rejection" : "SentBack", r.At, note.By, note.Remarks));
        }
        return trail;
    }

    private static bool Is(string? kind, string value) => string.Equals(kind?.Trim(), value, StringComparison.OrdinalIgnoreCase);

    /// <summary>SentBackOn / SentBackBy / SentBackRemarks / SentBackFromRejection on the list rows of a case sent back to its assessor.</summary>
    public static async Task AddToRowsAsync(ISqlExecutor db, ILogger log, List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var notes = await ReadAsync(db, log, rows.Select(r => r.Text("ZedId")), ct);
        foreach (var r in rows)
        {
            if (!notes.TryGetValue($"{r.Text("ZedId").Trim()}|{r.Text("Certification").Trim()}", out var n)) continue;
            r["SentBackOn"] = n.At;
            r["SentBackBy"] = n.By;
            r["SentBackRemarks"] = n.Remarks;
            r["SentBackFromRejection"] = n.FromRejection;
        }
    }
}
