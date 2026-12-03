using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-03 (the product owner, migration 0126): the number a questionnaire parameter is SHOWN as (Admin → Masters →
/// Parameters → "Shown as", dbo.Sections.ShownAs of the level's questionnaire). A parameter limited to a few NIC sectors may
/// replace another one for those sectors (Leadership is code 1 for every sector but a few, code 26 for those); the unit then
/// sees it as 1, first, with requirements 1.1, 1.2, while its code stays 26: the unit's answers, checkpoints, actions,
/// evidence samples, videos and texts are matched to the master by SectionType + SectionCode, so the code is the key and
/// "Shown as" is display only. Read like <see cref="RequirementVideos"/>: by level, from the questionnaire's schema ("dbo" for
/// main and surveillance, the handholding questionnaire's for consultancy); none before migration 0126.
/// </summary>
public static class ParameterNumbers
{
    /// <summary>The column a unit's parameter, requirement, checkpoint ... row gets (null = shown as its code).</summary>
    public const string Column = "ShownAs";

    /// <param name="master">The questionnaire's schema: "dbo" (main, surveillance) or the handholding one (consultancy).</param>
    public static string Sql(string master) =>
        $"SELECT LTRIM(RTRIM(SectionCode)) AS SectionCode, LTRIM(RTRIM(ShownAs)) AS ShownAs " +
        $"FROM {master}.Sections WHERE SectionType = @SectionType AND NULLIF(LTRIM(RTRIM(ShownAs)), '') IS NOT NULL;";

    public sealed record Row(string? SectionCode, string? ShownAs);

    /// <summary>The level's "Shown as" numbers by parameter code.</summary>
    public sealed class Map(IReadOnlyDictionary<string, string> numbers)
    {
        public static readonly Map Empty = new(new Dictionary<string, string>());

        public int Count => numbers.Count;

        /// <summary>The number the parameter is shown as, or null (shown as its code).</summary>
        public string? For(object? sectionCode) => numbers.TryGetValue(Key(sectionCode), out var n) ? n : null;

        /// <summary>The parameter's number on screen: its "Shown as", else its code.</summary>
        public string Number(object? sectionCode) => For(sectionCode) ?? Key(sectionCode);

        /// <summary>A requirement's number on screen: {parameter number}.{requirement code}.</summary>
        public string Requirement(object? sectionCode, object? requirementCode) => $"{Number(sectionCode)}.{Key(requirementCode)}";

        /// <summary>Adds "ShownAs" (null = the code) to each row from its SectionCode.</summary>
        public T AttachTo<T>(T rows, string sectionColumn = "SectionCode") where T : IEnumerable<IDictionary<string, object?>>
        {
            foreach (var row in rows)
                row[Column] = For(row.TryGetValue(sectionColumn, out var s) ? s : null);
            return rows;
        }

        /// <summary>Adds "ShownAs" to the rows of several lists (parameters, requirements, checkpoints ...).</summary>
        public void AttachTo(params IEnumerable<IDictionary<string, object?>>?[] lists)
        {
            foreach (var list in lists)
                if (list is not null) AttachTo(list);
        }

        /// <summary>
        /// The rows in the order of their parameter's number on screen (numeric, then the code), as the legacy procedures sort by
        /// CAST(SectionCode AS int). Stable: rows of the same parameter (its requirements, checkpoints) keep their order.
        /// </summary>
        public List<T> Sort<T>(IEnumerable<T> rows, Func<T, object?> sectionCode) =>
            rows.OrderBy(r => SortKey(Number(sectionCode(r)))).ThenBy(r => SortKey(Key(sectionCode(r)))).ToList();

        /// <summary>The dictionary rows sorted by their SectionCode's number on screen (see <see cref="Sort{T}(IEnumerable{T}, Func{T, object?})"/>).</summary>
        public List<T> Sort<T>(IEnumerable<T> rows, string sectionColumn = "SectionCode") where T : IDictionary<string, object?> =>
            Sort(rows, r => r.TryGetValue(sectionColumn, out var s) ? s : null);

        /// <summary>
        /// A unit's parameter (or requirement, checkpoint ...) rows with their "ShownAs", in the order of the numbers on screen:
        /// what every list of a unit's questionnaire goes through.
        /// </summary>
        public List<T> Numbered<T>(IEnumerable<T> rows, string sectionColumn = "SectionCode") where T : IDictionary<string, object?>
        {
            var list = rows.ToList();
            foreach (var row in list) row[Column] = For(row.TryGetValue(sectionColumn, out var s) ? s : null);
            return Count == 0 ? list : Sort(list, sectionColumn);
        }
    }

    public static async Task<Map> LoadAsync(ISqlExecutor db, string master, string? level, ILogger? log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(level)) return Map.Empty;
        try
        {
            var rows = await db.QuerySqlAsync<Row>(Sql(master), new { SectionType = level.Trim() }, ct);
            return From(rows);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "Parameter numbers not readable (is migration 0126 applied?)");
            return Map.Empty;
        }
    }

    public static Map From(IEnumerable<Row> rows)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
            if (Valid(r.ShownAs) is { } n && Key(r.SectionCode) is { Length: > 0 } code)
                map.TryAdd(code, n);
        return new Map(map);
    }

    /// <summary>A "Shown as" as stored: a number without leading zeros (up to 9 digits), or null when empty or not a number.</summary>
    public static string? Valid(string? text) =>
        text?.Trim() is { Length: > 0 and <= 9 } t && t.All(char.IsAsciiDigit)
            ? int.Parse(t, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
            : null;

    /// <summary>Numbers first in numeric order, anything else after them in text order.</summary>
    private static (int, long, string) SortKey(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (0, n, "") : (1, 0, value);

    private static string Key(object? code) => (code is DBNull ? null : code)?.ToString()?.Trim() ?? "";
}
