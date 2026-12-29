using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.SiteReview;

/// <summary>
/// 2026-12-30 (the user: an opening meeting at 10 AM and a closing meeting at "7 PM" that reached the server at 4 PM): the hours
/// an onsite visit took, from the opening to the closing meeting. Each picture counts at its own time or at the time it was
/// received, whichever is earlier: a picture cannot be taken after it was received. A visit of several days counts, for each day,
/// from its first to its last picture. Short: less than the level's least hours (Administration → Certification Levels).
/// </summary>
public sealed record SiteVisit(int Minutes, int Days, decimal? LeastHours, bool Short)
{
    public static SiteVisit? Of(IReadOnlyList<DateTime> opening, IReadOnlyList<DateTime> closing, IEnumerable<DateTime> others, decimal? leastHours)
    {
        if (opening.Count == 0 || closing.Count == 0) return null;
        var start = opening.Min();
        var end = closing.Max();
        if (end < start) return null;
        var days = others.Where(t => t > start && t < end).Append(start).Append(end).GroupBy(t => t.Date).ToList();
        var minutes = (int)days.Sum(d => (d.Max() - d.Min()).TotalMinutes);
        return new SiteVisit(minutes, days.Count, leastHours, leastHours is > 0 && minutes < leastHours * 60);
    }

    /// <summary>When the row's picture was taken, never later than when it was received; null when neither can be read.</summary>
    internal static DateTime? When(IDictionary<string, object?> row) => When(row.Text("TimeStamp"), Time(row, "CreatedDate"));

    internal static DateTime? When(string? stamp, DateTime? received) =>
        Parse(stamp) is not { } taken ? received : received is { } r && r < taken ? r : taken;

    internal static DateTime? Time(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) && v is DateTime d ? d : Parse(row.Text(column));

    private static DateTime? Parse(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d
        // The procedures' FORMAT(…, 'MMMM dd, yyyy HH:mm tt'): "December 02, 2026 17:50 PM".
        : DateTime.TryParseExact(text?.Trim(), "MMMM dd, yyyy HH:mm tt", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : null;
}
