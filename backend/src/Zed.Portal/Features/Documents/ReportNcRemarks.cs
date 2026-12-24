using Zed.Core.Assessment;
using Zed.Core.Data;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-24 (full application run): the assessor's remarks of an NC kept open. The web page answers a round checkpoint by
/// checkpoint and keeps the remarks on the checkpoints (MsmeOptions); the requirement's own remark, which the report prints, stays
/// empty, so the report said "Not closed" without the reason. An open requirement without a remark gets its checkpoints' ones.
/// </summary>
internal static class ReportNcRemarks
{
    /// <summary>The NC rounds' requirement rows answered No (desktop or visit) without any remark.</summary>
    public static IReadOnlyList<IDictionary<string, object?>> Missing(ResultSets sets) =>
        Enumerable.Range(1, AssessmentReportData.MaxNcRounds).SelectMany(n => sets[10 + 7 * (n - 1) + 2])
            .Where(r => (Is(r, "SaConformance") || Is(r, "Conformance")) && r.Text("SaAssessorRemarks").Trim().Length == 0 && r.Text("AssessorRemarks").Trim().Length == 0)
            .ToList();

    public static void Fill(ResultSets sets, IReadOnlyList<CheckpointAnswers.Checkpoint> answers)
    {
        foreach (var row in Missing(sets))
        {
            if (!long.TryParse(row.Text("Id"), out var id)) continue;
            var own = answers.Where(a => a.RequirementId == id).ToList();
            var visit = own.Any(a => a.Site is not null);
            var given = own.Select(c => (Checkpoint: c, Answer: visit ? c.Site : c.Desktop)).Where(x => x.Answer is not null)
                .Select(x => (x.Checkpoint, x.Answer!)).ToList();
            var text = CheckpointAnswers.Summary(given);
            // The column of the answer: main's two-step rows have both, the procedure's other rows give the visit's as AssessorRemarks.
            if (text.Length > 0) row[Is(row, "SaConformance") ? "SaAssessorRemarks" : "AssessorRemarks"] = text;
        }
    }

    private static bool Is(IDictionary<string, object?> row, string column) =>
        string.Equals(row.Text(column).Trim(), CheckpointAnswers.No, StringComparison.OrdinalIgnoreCase);
}
