namespace Zed.Portal.Features.Ratings;

/// <summary>One performance measure of a month: its 0-5 sub-score (null = no data), the Admin's weight and the counts behind it.</summary>
/// <param name="Count">The measure's own count (cases within TAT, rejections, send-backs, quality points; NC: NCs raised).</param>
/// <param name="Of">What it is counted against (cases with a TAT, allotments, active cases; NC: assessments).</param>
/// <param name="Average">2026-12-15: operation admins' waiting measure: the average days past the TAT of the cases counted.</param>
public sealed record MeasureResult(string Key, decimal? Score, int Weight, bool Enabled, int Count, int Of, decimal? Average = null);

/// <summary>The weights of the three sources of a type (dbo.RatingWeights, 0-100 each).</summary>
public sealed record SourceWeights(int Feedback, int Performance, int Supervisor)
{
    public static readonly SourceWeights Default = new(40, 40, 20);
}

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): the formulas, each giving a 0-5 sub-score, and how the sources combine. A measure with no
/// data is null ("not enough data") and is left out: the weights of the others are re-normalised, never counted as zero.
/// <list type="bullet">
/// <item>tat: 5 × within ÷ (within + delayed), over the open cases the entity holds that have a TAT (the TAT dashboard's owner).</item>
/// <item>nc: 5 − the average number of NCs raised per assessment of the month (desktop and site), not below 0.</item>
/// <item>rejection: 5 × (1 − rejected ÷ allotted), the allotments and rejections of the month (rejected never above allotted).</item>
/// <item>sentback: 5 × (1 − sent back ÷ active cases), send-backs to the entity in the month against the cases it worked on.</item>
/// <item>quality: 5 − quality points ÷ active cases (Minor 1, Major 3, Critical 5), not below 0.</item>
/// <item>2026-12-15 ncreview: as tat, over the unit's NC replies reviewed within the Admin's days; acceptance, ncoverturned, punch:
/// <see cref="Share"/>; waiting: <see cref="Waiting"/>.</item>
/// </list>
/// </summary>
public static class RatingMath
{
    public const decimal Max = 5m;

    public static decimal Clamp(decimal v) => Math.Round(Math.Min(Max, Math.Max(0m, v)), 2, MidpointRounding.AwayFromZero);

    public static decimal? Tat(int within, int delayed)
    {
        var total = within + delayed;
        return total <= 0 ? null : Clamp(Max * within / total);
    }

    public static decimal? Nc(int ncRaised, int assessments) =>
        assessments <= 0 ? null : Clamp(Max - (decimal)ncRaised / assessments);

    public static decimal? Rejection(int rejected, int allotted)
    {
        if (rejected <= 0 && allotted <= 0) return null;
        return Clamp(Max * (1m - (decimal)rejected / Math.Max(allotted, rejected)));
    }

    public static decimal? SentBack(int sentBack, int active)
    {
        if (sentBack <= 0 && active <= 0) return null;
        return Clamp(Max * (1m - (decimal)sentBack / Math.Max(active, sentBack)));
    }

    /// <summary>2026-12-15: a share that should stay low (lapses, NC rounds withdrawn, flagged punches): 5 × (1 − bad ÷ total).</summary>
    public static decimal? Share(int bad, int total)
    {
        if (bad <= 0 && total <= 0) return null;
        return Clamp(Max * (1m - (decimal)bad / Math.Max(total, bad)));
    }

    /// <summary>2026-12-15: operation admins: 5 − ½ point per day the cases waited past the TAT on average (on-time cases count 0 days).</summary>
    public static decimal? Waiting(decimal lateDays, int cases) => cases <= 0 ? null : Clamp(Max - 0.5m * lateDays / cases);

    public static decimal? Quality(int points, int active)
    {
        if (points <= 0 && active <= 0) return null;
        return Clamp(Max - (decimal)points / Math.Max(active, 1));
    }

    public static int QualityPoints(string? severity) => severity?.Trim().ToLowerInvariant() switch
    {
        "critical" => 5,
        "major" => 3,
        _ => 1,
    };

    /// <summary>The weighted mean of the parts that have a score and a weight above 0; null when none has.</summary>
    public static decimal? WeightedMean(IEnumerable<(decimal? Score, int Weight)> parts)
    {
        decimal sum = 0, weights = 0;
        foreach (var (score, weight) in parts)
        {
            if (score is not { } s || weight <= 0) continue;
            sum += s * weight;
            weights += weight;
        }
        return weights == 0 ? null : Clamp(sum / weights);
    }

    /// <summary>Performance: the enabled measures that have data, by their weights.</summary>
    public static decimal? Performance(IEnumerable<MeasureResult> measures) =>
        WeightedMean(measures.Where(m => m.Enabled).Select(m => (m.Score, m.Weight)));

    /// <summary>The month's score: the sources that have data, by the type's weights.</summary>
    public static decimal? Overall(decimal? feedback, decimal? performance, decimal? supervisor, SourceWeights w) =>
        WeightedMean([(feedback, w.Feedback), (performance, w.Performance), (supervisor, w.Supervisor)]);

    /// <summary>The first day of the month of <paramref name="day"/>.</summary>
    public static DateTime MonthOf(DateTime day) => new(day.Year, day.Month, 1);

    /// <summary>"2026-12" (the pages' month) to its first day; null when not a month.</summary>
    public static DateTime? ParseMonth(string? month)
    {
        if (string.IsNullOrWhiteSpace(month)) return null;
        return DateTime.TryParseExact(month.Trim(), "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>The longest "From – To" range the pages ask for (2026-12-15).</summary>
    public const int MaxRangeMonths = 12;

    /// <summary>
    /// 2026-12-15 (the user: "the date range filter in all modules, all users"): the months of a page's range: "from" and "to"
    /// (yyyy-MM), else the one "month", else this month; never after this month, at most <see cref="MaxRangeMonths"/> months.
    /// False when the range is reversed or longer.
    /// </summary>
    public static bool TryRange(string? month, string? from, string? to, DateTime thisMonth, out DateTime first, out DateTime last)
    {
        var single = ParseMonth(month) ?? thisMonth;
        last = ParseMonth(to) ?? (string.IsNullOrWhiteSpace(from) ? single : thisMonth);
        first = ParseMonth(from) ?? (string.IsNullOrWhiteSpace(to) ? single : last);
        if (last > thisMonth) last = thisMonth;
        if (first > last) return false;
        return first.AddMonths(MaxRangeMonths) > last;
    }

    public static string MonthKey(DateTime month) => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
}
