using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-20 (the user, on the ZED MSME app's NC screens: "only show the relevant NC section on which NC raised. All checkpoints are
/// not need to show"): the checkpoints an NC round raised, per requirement of that round. The rule is the NC help's
/// (Zed.Portal MsmeNcHelp, 2026-12-15): the answers that raised round n are those of round n - 1's checkpoint rows (the site /
/// remote final submit copies them into each round), else of the first copy (round 0, the desktop's); a requirement the visit
/// answered is the visit's NC, else the desktop's (never mixed, "Both are different assessment, do not link"); its checkpoints
/// answered No or Partial are the raised ones. A requirement with no such answer (an old round, a database before 0039) has
/// none: the app then shows all its checkpoints. Read only.
/// </summary>
public static class NcRaisedCheckpoints
{
    /// <param name="db">The schema of the unit's rows: "dbo" (main, or surveillance on its own database).</param>
    public static string Sql(string db) => $"""
        WITH R AS (
            SELECT CAST(r.Id AS bigint) AS RequirementRowId, LTRIM(RTRIM(r.SectionCode)) AS Sc, LTRIM(RTRIM(r.RequirementCode)) AS Rc, ISNULL(r.NcCount, 0) AS Nc
            FROM {db}.MsmeRequirements r
            WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND @NcCount > 0 AND ISNULL(r.NcCount, 0) = @NcCount
        ), X AS (
            SELECT x.OptionCode, x.DaAnswer, x.SaAnswer, x.DaRemarks, x.SaRemarks, LTRIM(RTRIM(x.SectionCode)) AS Sc, LTRIM(RTRIM(x.RequirementCode)) AS Rc, ISNULL(x.NcCount, 0) AS Nc
            FROM {db}.MsmeOptions x WHERE x.ZedId = @ZedId AND x.SectionType = @Certification
        )
        SELECT R.RequirementRowId, CAST(R.Sc AS varchar(50)) AS SectionCode, CAST(R.Rc AS varchar(50)) AS RequirementCode,
            CAST(LTRIM(RTRIM(X.OptionCode)) AS varchar(50)) AS OptionCode, X.DaAnswer, X.SaAnswer,
            CAST(X.DaRemarks AS nvarchar(2000)) AS DaRemarks, CAST(X.SaRemarks AS nvarchar(2000)) AS SaRemarks
        FROM R JOIN X ON X.Sc = R.Sc AND X.Rc = R.Rc
            AND X.Nc = CASE WHEN EXISTS (SELECT 1 FROM X y WHERE y.Sc = R.Sc AND y.Rc = R.Rc AND y.Nc = R.Nc - 1) THEN R.Nc - 1 ELSE 0 END
        ORDER BY R.RequirementRowId, TRY_CAST(X.OptionCode AS int), X.OptionCode;
        """;

    public sealed class Row
    {
        public long RequirementRowId { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? OptionCode { get; init; }
        public string? DaAnswer { get; init; }
        public string? SaAnswer { get; init; }
        /// <summary>2026-12-21: the assessor's remark on the checkpoint (the desktop's or the visit's, as the answer).</summary>
        public string? DaRemarks { get; init; }
        public string? SaRemarks { get; init; }
    }

    /// <summary>
    /// A requirement the visit (site / remote) answered is the visit's NC: its answers only; else the desktop's. Shared with the
    /// NC help so both show the same checkpoints.
    /// </summary>
    public static bool FromVisit(IEnumerable<string?> siteAnswers) => siteAnswers.Any(a => CheckpointAnswers.Normalise(a) is not null);

    /// <summary>The raised checkpoints, by parameter code, requirement code and checkpoint (option) code.</summary>
    public sealed class Map
    {
        private readonly Dictionary<string, (string Answer, string? Remarks)> _raised = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _byRequirement = new(StringComparer.OrdinalIgnoreCase);

        public static readonly Map None = new();

        public int Count => _raised.Count;

        internal void Add(string? section, string? requirement, string? option, string answer = CheckpointAnswers.No, string? remarks = null)
        {
            if (!_raised.TryAdd(Key(section, requirement, option), (answer, string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()))) return;
            var r = RequirementKey(section, requirement);
            if (!_byRequirement.TryGetValue(r, out var list)) _byRequirement[r] = list = [];
            list.Add(option?.Trim() ?? "");
        }

        public bool IsRaised(string? section, string? requirement, string? option) => _raised.ContainsKey(Key(section, requirement, option));

        /// <summary>2026-12-21: "No" or "Partial", the answer that raised the checkpoint; null when not raised.</summary>
        public string? Answer(string? section, string? requirement, string? option) =>
            _raised.TryGetValue(Key(section, requirement, option), out var e) ? e.Answer : null;

        /// <summary>2026-12-21: the assessor's remark on the raised checkpoint (its own; null when none or not raised).</summary>
        public string? Remarks(string? section, string? requirement, string? option) =>
            _raised.TryGetValue(Key(section, requirement, option), out var e) ? e.Remarks : null;

        /// <summary>2026-12-21: the raised checkpoints (option codes) of one requirement; empty when none is known.</summary>
        public IReadOnlyList<string> Of(string? section, string? requirement) =>
            _byRequirement.TryGetValue(RequirementKey(section, requirement), out var list) ? list : [];

        private static string Key(string? s, string? r, string? o) => $"{s?.Trim()}|{r?.Trim()}|{Code(o)}";

        private static string RequirementKey(string? s, string? r) => $"{s?.Trim()}|{r?.Trim()}";

        /// <summary>A checkpoint code as compared: trimmed, a number without leading zeros ("01" = "1").</summary>
        private static string Code(string? o)
        {
            var c = o?.Trim() ?? "";
            return c.Length > 0 && c.All(char.IsAsciiDigit) ? c.TrimStart('0') is { Length: > 0 } n ? n : "0" : c;
        }
    }

    /// <summary>The rule on rows read by <see cref="Sql"/> (one requirement row's checkpoints together).</summary>
    public static Map Build(IEnumerable<Row> rows)
    {
        var map = new Map();
        foreach (var requirement in rows.GroupBy(r => r.RequirementRowId))
        {
            var visit = FromVisit(requirement.Select(c => c.SaAnswer));
            foreach (var c in requirement)
            {
                var answer = CheckpointAnswers.Normalise(visit ? c.SaAnswer : c.DaAnswer);
                if (answer is CheckpointAnswers.No or CheckpointAnswers.Partial)
                    map.Add(c.SectionCode, c.RequirementCode, c.OptionCode, answer, visit ? c.SaRemarks : c.DaRemarks);
            }
        }
        return map;
    }

    /// <summary>The raised checkpoints of NC round <paramref name="ncCount"/>; none when it cannot be read (logged).</summary>
    public static async Task<Map> LoadAsync(ISqlExecutor db, string schema, string zedId, string level, int ncCount, ILogger? log, CancellationToken ct)
    {
        if (ncCount <= 0 || string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return Map.None;
        try
        {
            var rows = await db.QuerySqlAsync<Row>(Sql(schema), new { ZedId = Ansi(zedId.Trim()), Certification = Ansi(level.Trim()), NcCount = ncCount }, ct);
            return Build(rows);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log?.LogWarning(ex, "NC-raised checkpoints of {ZedId} {Level} round {NcCount} not read; every checkpoint is shown", zedId, level, ncCount);
            return Map.None;
        }
    }

    private static DbString Ansi(string value) => new() { Value = value, IsAnsi = true, Length = 50 };
}
