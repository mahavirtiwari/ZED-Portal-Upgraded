using System.Data.Common;
using System.Globalization;
using System.Text;
using Zed.Core.Data;

namespace Zed.Portal.Features.Ratings;

/// <summary>The Admin's choice for an allotment kind (V4Settings 'Ratings.Allot.{kind}'): off, skip below a rating, or weighted.</summary>
public sealed record RatingAllotMode(string Mode, decimal Threshold)
{
    public const string Off = "off", Skip = "skip", Weighted = "weighted";

    public static readonly RatingAllotMode None = new(Off, 0);

    public bool IsOff => Mode == Off;

    /// <summary>'skip:3.00' or 'weighted'; anything else (unset, not understood) is off, as FN_V4_RATING_MODE.</summary>
    public static RatingAllotMode Parse(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v == Weighted) return new(Weighted, 0);
        if (v.StartsWith("skip:", StringComparison.Ordinal)
            && decimal.TryParse(v[5..], NumberStyles.Number, CultureInfo.InvariantCulture, out var x) && x is >= 0 and <= 5)
            return new(Skip, Math.Round(x, 2));
        return None;
    }

    /// <summary>The stored value of a choice; null = off (the row is removed).</summary>
    public string? Stored() => Mode switch
    {
        Skip => "skip:" + Threshold.ToString("0.00", CultureInfo.InvariantCulture),
        Weighted => Weighted,
        _ => null,
    };
}

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): the ratings in the round robins written in C# (handholding CO at milestone 1, the incentive
/// desktop and onsite agencies). The caller's own rotation is untouched: it picks as before, then this pass, when the Admin turned the
/// kind on, walks the rotation from that pick and passes over an organisation whose turn the rating skips (no frozen rating = never
/// skipped); when every candidate would be skipped the plain pick stands. Off (the default), an unreadable setting or rating: the plain
/// pick and no note, exactly as before. The SQL round robins (assessment, surveillance) do the same in FN_V4_RATING_SKIP.
/// <list type="bullet">
/// <item>skip:x: skipped when the last frozen overall rating is below x.</item>
/// <item>weighted: a fixed draw 0-99 per case and organisation; it takes its turn when the draw is below its share (20 × rating,
/// at least 20, so 5.00 always and 1.00 one time in five).</item>
/// </list>
/// </summary>
public static class RatingAllotment
{
    internal const string ModeSql = "SELECT TOP (1) SettingValue FROM ZEDCS_V2_LIVE.dbo.V4Settings WHERE SettingKey = @Key;";

    /// <summary>The last frozen overall rating of each entity of a type (as FN_V4_RATING_LAST).</summary>
    internal const string LastSql =
        "SELECT r.EntityId, r.Overall FROM ZEDCS_V2_LIVE.dbo.RatingScores r " +
        "WHERE r.EntityType = @Type AND r.EntitySystem = @System AND r.Frozen = 1 AND r.Overall IS NOT NULL " +
        "AND r.RatingMonth = (SELECT MAX(x.RatingMonth) FROM ZEDCS_V2_LIVE.dbo.RatingScores x WHERE x.EntityType = r.EntityType " +
        "AND x.EntitySystem = r.EntitySystem AND x.EntityId = r.EntityId AND x.Frozen = 1 AND x.Overall IS NOT NULL);";

    public sealed record LastRow(string EntityId, decimal Overall);

    /// <summary>
    /// The rated pick: <paramref name="plain"/> when off, else the first of the rotation from it whose turn is not skipped.
    /// </summary>
    /// <param name="ordered">The candidates in the rotation's order (the caller's list).</param>
    /// <param name="plain">The caller's own pick (one of <paramref name="ordered"/>).</param>
    /// <param name="caseKey">The case (for the weighted draw).</param>
    public static async Task<(T Pick, string? Note)> ApplyAsync<T>(ISqlExecutor db, ILogger log, string kind, string entityType, string system,
        IReadOnlyList<T> ordered, T plain, Func<T, string?> userId, string caseKey, CancellationToken ct)
    {
        RatingAllotMode mode;
        IReadOnlyDictionary<string, decimal> ratings;
        try
        {
            mode = RatingAllotMode.Parse((await db.QuerySqlAsync<string>(ModeSql, new { Key = RatingCatalog.AllotKey(kind) }, ct)).FirstOrDefault());
            if (mode.IsOff) return (plain, null);
            ratings = (await db.QuerySqlAsync<LastRow>(LastSql, new { Type = entityType, System = system }, ct))
                .Where(r => !string.IsNullOrWhiteSpace(r.EntityId))
                .GroupBy(r => r.EntityId.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Overall, StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Ratings in the {Kind} round robin: the setting or the ratings could not be read; the plain round robin is used", kind);
            return (plain, null);
        }
        return Choose(mode, ratings, ordered, plain, userId, caseKey);
    }

    /// <summary>The rated pick for known settings and ratings (the logic of <see cref="ApplyAsync{T}"/>, for the tests).</summary>
    public static (T Pick, string? Note) Choose<T>(RatingAllotMode mode, IReadOnlyDictionary<string, decimal> ratings, IReadOnlyList<T> ordered,
        T plain, Func<T, string?> userId, string caseKey)
    {
        if (mode.IsOff || ordered.Count == 0) return (plain, null);
        var plainId = userId(plain)?.Trim() ?? "";
        if (!Skipped(mode, ratings, plainId, caseKey)) return (plain, null);

        var start = Math.Max(0, ordered.ToList().FindIndex(o => string.Equals(userId(o)?.Trim(), plainId, StringComparison.OrdinalIgnoreCase)));
        for (var i = 1; i < ordered.Count; i++)
        {
            var candidate = ordered[(start + i) % ordered.Count];
            var id = userId(candidate)?.Trim() ?? "";
            if (string.Equals(id, plainId, StringComparison.OrdinalIgnoreCase) || Skipped(mode, ratings, id, caseKey)) continue;
            return (candidate, Note(mode, ratings.GetValueOrDefault(plainId), plainId, id));
        }
        return (plain, null);
    }

    public static bool Skipped(RatingAllotMode mode, IReadOnlyDictionary<string, decimal> ratings, string userId, string caseKey)
    {
        if (mode.IsOff || !ratings.TryGetValue(userId.Trim(), out var r)) return false;
        if (mode.Mode == RatingAllotMode.Skip) return r < mode.Threshold;
        return Draw(caseKey, userId) >= Share(r);
    }

    /// <summary>The weighted share of a rating, 0-100 (20 × rating, at least 20).</summary>
    public static int Share(decimal rating) => (int)Math.Round(20m * Math.Max(1m, rating), 0, MidpointRounding.AwayFromZero);

    /// <summary>A fixed draw 0-99 for a case and an organisation (FNV-1a of the upper-case texts).</summary>
    public static int Draw(string caseKey, string userId)
    {
        var bytes = Encoding.UTF8.GetBytes((caseKey ?? "").Trim().ToUpperInvariant() + "|" + (userId ?? "").Trim().ToUpperInvariant());
        uint hash = 2166136261;
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= 16777619;
        }
        return (int)(hash % 100);
    }

    /// <summary>The history note (as FN_V4_RATING_NOTE).</summary>
    public static string Note(RatingAllotMode mode, decimal rating, string skipped, string chosen) =>
        $"Ratings: the turn of {skipped} (rating {rating.ToString("0.00", CultureInfo.InvariantCulture)}) was skipped" +
        (mode.Mode == RatingAllotMode.Skip ? $" (below {mode.Threshold.ToString("0.00", CultureInfo.InvariantCulture)})" : " (weighted)") +
        $"; allotted to {chosen}";
}
