using System.Globalization;

namespace Zed.Core.Mis;

/// <summary>A period of the MIS: a financial year (April–March), one of its quarters, or one of its months.</summary>
/// <param name="Type">"Year", "Quarter" or "Month" (as dbo.MisTargets.PeriodType).</param>
/// <param name="FyStart">2026 = April 2026 to March 2027.</param>
/// <param name="No">0 for the year; 1–4 for a quarter (1 = April–June); 1–12 for a month (1 = April).</param>
public sealed record MisPeriod(string Type, int FyStart, int No)
{
    public const string Year = "Year";
    public const string Quarter = "Quarter";
    public const string Month = "Month";

    public static readonly IReadOnlyList<string> Types = [Year, Quarter, Month];

    /// <summary>The first day of the period.</summary>
    public DateTime From => Type switch
    {
        Quarter => new DateTime(FyStart, 4, 1).AddMonths(3 * (No - 1)),
        Month => new DateTime(FyStart, 4, 1).AddMonths(No - 1),
        _ => new DateTime(FyStart, 4, 1),
    };

    /// <summary>The day after the period.</summary>
    public DateTime To => From.AddMonths(Type switch { Quarter => 3, Month => 1, _ => 12 });

    /// <summary>The first day of each month of the period.</summary>
    public IReadOnlyList<DateTime> Months => Enumerable.Range(0, Type switch { Quarter => 3, Month => 1, _ => 12 }).Select(i => From.AddMonths(i)).ToList();

    /// <summary>"FY 2026-27", "Q1 FY 2026-27 (Apr–Jun 2026)", "Apr 2026".</summary>
    public string Label => Type switch
    {
        Quarter => $"Q{No} {FyLabel(FyStart)} ({Short(From)}–{Short(To.AddMonths(-1))} {To.AddMonths(-1).Year})",
        Month => From.ToString("MMM yyyy", CultureInfo.InvariantCulture),
        _ => FyLabel(FyStart),
    };

    private static string Short(DateTime d) => d.ToString("MMM", CultureInfo.InvariantCulture);

    public static string FyLabel(int fyStart) => $"FY {fyStart}-{(fyStart + 1) % 100:00}";

    /// <summary>The financial year a day belongs to (its April's year).</summary>
    public static int FyOf(DateTime day) => day.Month >= 4 ? day.Year : day.Year - 1;

    /// <summary>The month's number in its financial year (April = 1 … March = 12).</summary>
    public static int FyMonthNo(DateTime day) => (day.Month + 8) % 12 + 1;

    public static int QuarterOf(int fyMonthNo) => (fyMonthNo - 1) / 3 + 1;

    public static MisPeriod OfMonth(DateTime day) => new(Month, FyOf(day), FyMonthNo(day));

    public static DateTime MonthStart(DateTime day) => new(day.Year, day.Month, 1);

    /// <summary>A period from the page's query; null when it is not one.</summary>
    public static MisPeriod? Parse(string? type, int? fyStart, int? no)
    {
        var t = Types.FirstOrDefault(x => string.Equals(x, type?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (t is null || fyStart is not (>= 2000 and <= 2100)) return null;
        return t switch
        {
            Year => new MisPeriod(Year, fyStart.Value, 0),
            Quarter when no is >= 1 and <= 4 => new MisPeriod(Quarter, fyStart.Value, no.Value),
            Month when no is >= 1 and <= 12 => new MisPeriod(Month, fyStart.Value, no.Value),
            _ => null,
        };
    }
}
