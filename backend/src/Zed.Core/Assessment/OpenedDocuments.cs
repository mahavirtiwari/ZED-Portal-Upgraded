using Zed.Core.Data;
using Checkpoint = Zed.Core.Assessment.CheckpointAnswers.Checkpoint;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user on rule 56: "If there are 10 evidences, he has to open all, then only conformance marking will be visible"):
/// the desktop assessor answers a checkpoint of the first round after opening every document the unit sent for it; one without
/// documents is answered as usual. The page shows the answer only then (CpSide.answerable); here the server refuses it too. The NC
/// rounds have their own check (<see cref="NcReplyViews"/>).
/// </summary>
public static class OpenedDocuments
{
    /// <summary>The first-round documents of a requirement row sent by the unit and not opened yet. @Id, @ZedId, @Certification.</summary>
    public const string UnopenedSql = """
        SELECT CAST(e.Id AS bigint) AS Id, e.EvidenceName FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeEvidences e ON e.ZedId = r.ZedId AND e.SectionType = r.SectionType
            AND LTRIM(RTRIM(e.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(e.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = 0 AND ISNULL(e.NcCount, 0) = 0
            AND e.SyncedDate IS NOT NULL AND e.EvidenceId IS NOT NULL AND e.DocumentOpenedTime IS NULL
        ORDER BY e.Id;
        """;

    public sealed class Row
    {
        public long Id { get; init; }
        public string? EvidenceName { get; init; }
    }

    public static Task<IReadOnlyList<Row>> UnopenedAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, CancellationToken ct) =>
        db.QuerySqlAsync<Row>(UnopenedSql, new { Id = requirementRowId, ZedId = SourceValidation.Ansi(zedId), Certification = SourceValidation.Ansi(level) }, ct);

    /// <summary>
    /// The refusal while a document of one of the <paramref name="answered"/> checkpoints is not opened, else null. A document of no
    /// checkpoint belongs to those the page lists it on: the checkpoints without documents of their own, else the requirement's first.
    /// </summary>
    public static string? Problem(IReadOnlyList<Row> unopened, IReadOnlyList<Checkpoint> checkpoints, IEnumerable<long> answered)
    {
        if (unopened.Count == 0) return null;
        static bool Of(Checkpoint c, Row r) => c.Evidences.Any(e => e.Id == r.Id || Same(e.Name, r.EvidenceName));
        var asked = answered.ToHashSet();
        var allHaveOwn = checkpoints.All(c => c.Evidences.Count > 0);
        var waiting = unopened.Where(r => checkpoints.Any(c => Of(c, r))
            ? checkpoints.Any(c => asked.Contains(c.Id) && Of(c, r))
            : checkpoints.Any(c => asked.Contains(c.Id) && (c.Evidences.Count == 0 || (allHaveOwn && c.Id == checkpoints[0].Id)))).ToList();
        return Message(waiting);
    }

    public static string? Message(IReadOnlyList<Row> waiting) => waiting.Count == 0 ? null
        : $"Please open every document before answering: {string.Join(", ", waiting.Select(r => r.EvidenceName?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))}.";

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
