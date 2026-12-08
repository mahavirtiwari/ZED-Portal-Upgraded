using System.Data.Common;
using Zed.Core.Data;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// 2026-12-08 (status names per flow, <see cref="CaseStatusNames"/>): gives the list rows of main's certification cases their flow
/// (<see cref="Field"/>): the case's stored one (MsmeCertifications.AssessmentFlow, migration 0117), else its level's
/// (dbo.SectionTypes.AssessmentFlow), else Desktop only / Desktop + Onsite by the level's mode. The page names the status by it.
/// </summary>
public static class CaseFlowRows
{
    public const string Field = "CaseFlow";

    internal const string FlowsSql =
        "SELECT P.ZedId, P.Certification, COALESCE(NULLIF(LTRIM(RTRIM(P.AssessmentFlow)), ''), ST.AssessmentFlow) AS Flow " +
        "FROM dbo.MsmeCertifications P LEFT JOIN dbo.SectionTypes ST ON ST.SectionType = P.Certification AND ST.IsCertificationLevel = 1 " +
        "WHERE P.ZedId IN @ZedIds ORDER BY P.Id;";

    // Ordered by Id: a unit's latest row of a level is read last and wins.
    private sealed record FlowRow(string? ZedId, string? Certification, string? Flow);

    /// <summary>The flow of a level with nothing stored (the case's flow when its row has none).</summary>
    public static string LevelFallback(string? level) => LevelRegistry.IsDesktop(level) ? LevelFlows.Desktop : LevelFlows.DesktopOnsite;

    /// <summary>The flows of these units' cases (main's database): a lookup by ZED ID and level, the level's fallback when unknown.</summary>
    public static async Task<Func<string?, string?, string>> LookupAsync(ISqlExecutor db, IEnumerable<string?> zedIds, ILogger log, CancellationToken ct)
    {
        var ids = zedIds.Select(z => z?.Trim() ?? "").Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var flows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ids.Count > 0)
        {
            try
            {
                // In pages of 1000 (SQL Server's parameter limit is 2100).
                foreach (var chunk in ids.Chunk(1000))
                    foreach (var r in await db.QuerySqlAsync<FlowRow>(FlowsSql, new { ZedIds = chunk }, ct))
                        if (CaseFlows.Stored(r.Flow) is { } f) flows[$"{r.ZedId?.Trim()}|{r.Certification?.Trim()}"] = f;
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "The cases' flows could not be read: the levels' modes apply");
            }
        }
        return (zedId, level) => flows.TryGetValue($"{zedId?.Trim()}|{level?.Trim()}", out var f) ? f : LevelFallback(level);
    }

    /// <summary>Marks each row (ZedId, Certification) with its case's flow; a failure leaves the level's fallback.</summary>
    public static async Task MarkAsync(ISqlExecutor db, IReadOnlyList<Dictionary<string, object?>> rows, ILogger log, CancellationToken ct)
    {
        static string Text(Dictionary<string, object?> r, string k) => r.TryGetValue(k, out var v) ? v?.ToString()?.Trim() ?? "" : "";
        var flowOf = await LookupAsync(db, rows.Select(r => Text(r, "ZedId")), log, ct);
        foreach (var r in rows) r[Field] = flowOf(Text(r, "ZedId"), Text(r, "Certification"));
    }
}
