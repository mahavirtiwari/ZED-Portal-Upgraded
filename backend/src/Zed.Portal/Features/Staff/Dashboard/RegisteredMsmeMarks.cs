using System.Data.Common;
using Zed.Core.Data;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.MsmeProfile;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2026-12-09 (the user, Registered MSMEs: "Add status filter also", "Please also highlight the duplicate cases"): the stage of a
/// row for the status filter (by its status code and the case's flow, as case-status.ts names it) and the duplicate marks: the
/// old portal's duplicate (Msme.SameUdyamAddress: the same Udyam registration and plant address as another unit) and how many
/// other units share the unit's PAN (<see cref="SamePanUnits"/>). Main only.
/// </summary>
public static class RegisteredMsmeMarks
{
    public const string DuplicateField = "SameUdyamAddress";
    public const string SamePanField = "SamePanCount";

    /// <summary>The status filter's choices, in the order of the case.</summary>
    public static readonly string[] Stages =
    [
        "registered", "payment", "documents", "desktop", "nc", "quality", "schedule", "scheduled", "inprogress", "submitted",
        "certified", "rejected",
    ];

    /// <summary>The stage of a row: its CertificationStatus in the case's flow (CaseFlow); no code = registered or paid.</summary>
    public static string StageOf(IReadOnlyDictionary<string, object?> row)
    {
        var text = (string k) => row.TryGetValue(k, out var v) ? v?.ToString()?.Trim() ?? "" : "";
        var desktopOnly = string.Equals(text(CaseFlowField), LevelFlows.Desktop, StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(text("CertificationStatus"), out var code))
            return text("AssessmentStatus").Contains("pending", StringComparison.OrdinalIgnoreCase) ? "registered" : "payment";
        return code switch
        {
            0 => "registered",
            1 => "payment",
            2 => "documents",
            3 => "desktop",
            4 or 14 => "nc",
            5 or 15 => "quality",
            6 => desktopOnly ? "certified" : "schedule",
            8 => "scheduled",
            9 => "inprogress",
            13 => "submitted",
            16 => "certified",
            7 or 17 or 99 => "rejected",
            _ => "other",
        };
    }

    private const string CaseFlowField = Tat.CaseFlowRows.Field;

    private const string DuplicateSql =
        "SELECT LTRIM(RTRIM(ZedId)) AS ZedId, SameUdyamAddress FROM dbo.Msme WHERE ZedId IN @Ids AND SameUdyamAddress > 0;";

    private sealed class DuplicateRow
    {
        public string? ZedId { get; set; }
        public int? SameUdyamAddress { get; set; }
    }

    /// <summary>Adds SameUdyamAddress (other units of the same Udyam and address) and SamePanCount to each row; 0 when not readable.</summary>
    public static async Task MarkAsync(ISqlExecutor db, IReadOnlyList<Dictionary<string, object?>> rows, ILogger log, CancellationToken ct)
    {
        string Base(Dictionary<string, object?> r) =>
            AssessmentInput.BaseZedId((r.TryGetValue("ZedId", out var v) ? v?.ToString() : null)?.Trim() ?? "");
        var ids = rows.Select(Base).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var duplicates = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (ids.Count > 0)
        {
            try
            {
                foreach (var chunk in ids.Chunk(500))
                    foreach (var d in await db.QuerySqlAsync<DuplicateRow>(DuplicateSql, new { Ids = chunk }, ct))
                        if (d.ZedId is { Length: > 0 } z) duplicates[z] = d.SameUdyamAddress ?? 0;
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Registered MSMEs: duplicate marks not read");
            }
        }
        var samePan = await SamePanUnits.CountsAsync(db, ids, log, ct);
        foreach (var r in rows)
        {
            var id = Base(r);
            r[DuplicateField] = duplicates.GetValueOrDefault(id);
            r[SamePanField] = samePan.GetValueOrDefault(id);
        }
    }

    public static bool IsDuplicate(IReadOnlyDictionary<string, object?> row) =>
        row.TryGetValue(DuplicateField, out var v) && v is int n && n > 0;
}
