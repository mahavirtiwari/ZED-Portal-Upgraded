using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets"): the assessor's remarks on a requirement
/// (MsmeRequirements.AssessorRemarks for the desktop stage, SaAssessorRemarks for the site stage) are points, one per line, at
/// least one; a requirement whose conformance is decided is not complete without them, so the final submit refuses it.
/// Old remarks written as one paragraph are one point.
/// </summary>
public static class RequirementRemarks
{
    /// <summary>The longest point; the whole is at most <see cref="CheckpointAnswers.MaxRequirementRemarks"/> (the column holds 5000).</summary>
    public const int MaxPoint = 500;

    /// <summary>The points of the remarks: each line trimmed (a typed "•" or "-" in front dropped), empty lines left out.</summary>
    public static IReadOnlyList<string> Points(string? raw) =>
        (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => l.Trim().TrimStart('•', '-', '*').Trim())
            .Where(l => l.Length > 0).ToList();

    /// <summary>The remarks as stored (points joined by new lines), or the problem.</summary>
    public static (string? Value, string? Problem) Normalise(string? raw)
    {
        var points = Points(raw);
        if (points.Count == 0) return (null, "Please enter at least one remark.");
        if (points.FirstOrDefault(p => p.Length > MaxPoint) is { } longPoint)
            return (null, $"A remark can be up to {MaxPoint} characters (\"{longPoint[..Math.Min(40, longPoint.Length)]}…\").");
        if (points.Any(p => p.Any(ch => char.IsControl(ch)))) return (null, "The remarks contain invalid characters.");
        var value = string.Join("\n", points);
        if (value.Length > CheckpointAnswers.MaxRequirementRemarks) return (null, $"The remarks can be up to {CheckpointAnswers.MaxRequirementRemarks} characters.");
        // 2026-12-25 (assessor audit): a varchar column; Hindi letters and ₹ were saved as "?".
        return LegacyText.Problem(value, "remarks") is { } unsaved ? (null, unsaved) : (value, null);
    }

    private static string Column(bool site) => site ? "SaAssessorRemarks" : "AssessorRemarks";
    private static string ConformanceColumn(bool site) => site ? "SaConformance" : "Conformance";

    /// <summary>The requirement row's remarks of the stage.</summary>
    public static string ReadSql(bool site) =>
        $"SELECT {Column(site)} FROM dbo.MsmeRequirements WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification;";

    /// <summary>
    /// Only the remarks (the conformance is the checkpoints'). 2026-12-04: the web pages run it after a version guard
    /// (<see cref="AnswerVersions.ExecuteAsync"/>) when they send the requirement's version.
    /// </summary>
    public static string UpdateSql(bool site) =>
        $"UPDATE dbo.MsmeRequirements SET {Column(site)} = @Remarks WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification;";

    /// <summary>
    /// "1.2" of the round's requirements whose conformance is decided but which have no remarks. 2026-12-11 (the user, Parameters
    /// redesign: "Drop the remarks check"): a requirement with checkpoints is complete with its checkpoints' answers, action items
    /// and remarks; only a requirement without checkpoints still needs its own remarks.
    /// </summary>
    public static string MissingSql(bool site) => $"""
        SELECT LTRIM(RTRIM(r.SectionCode)) + '.' + LTRIM(RTRIM(r.RequirementCode)) AS Code
        FROM dbo.MsmeRequirements r
        WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = @NcCount
          AND NULLIF(LTRIM(RTRIM(r.{ConformanceColumn(site)})), '') IS NOT NULL
          AND NULLIF(LTRIM(RTRIM(ISNULL(r.{Column(site)}, ''))), '') IS NULL
          AND NOT EXISTS (SELECT 1 FROM dbo.MsmeOptions o
              WHERE o.ZedId = r.ZedId AND o.SectionType = r.SectionType
                AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode)))
        ORDER BY TRY_CAST(r.SectionCode AS int), TRY_CAST(r.RequirementCode AS int), r.SectionCode, r.RequirementCode;
        """;

    public static async Task<string?> ReadAsync(ISqlExecutor db, long id, string zedId, string level, bool site, CancellationToken ct) =>
        (await db.QuerySqlAsync<string?>(ReadSql(site), new { Id = id, ZedId = zedId, Certification = level }, ct)).FirstOrDefault();

    public static async Task<IReadOnlyList<string>> MissingAsync(ISqlExecutor db, string zedId, string level, int ncCount, bool site, CancellationToken ct) =>
        (await db.QuerySqlAsync<string>(MissingSql(site), new { ZedId = zedId, Certification = level, NcCount = ncCount }, ct)).ToList();

    /// <summary>The final submit's refusal: "Assessor remarks are needed for 3 requirements: 1.1, 2.3, 4.1."</summary>
    public static string? MissingMessage(IReadOnlyList<string> codes) => codes.Count switch
    {
        0 => null,
        1 => $"Assessor remarks are needed for requirement {codes[0]}. Please add them before the final submit.",
        _ => $"Assessor remarks are needed for {codes.Count} requirements: {string.Join(", ", codes.Take(10))}{(codes.Count > 10 ? ", …" : "")}. Please add them before the final submit.",
    };
}
