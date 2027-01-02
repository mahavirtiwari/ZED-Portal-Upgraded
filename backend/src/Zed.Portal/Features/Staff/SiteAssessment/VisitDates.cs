namespace Zed.Portal.Features.Staff.SiteAssessment;

/// <summary>
/// 2027-01-02 (the user, old-versus-new rule 89: "At present you are showing 1 year calendar. Restrict it to 2 months only."): how far
/// ahead the date of a visit may be chosen — certification (remote and onsite, also a changed date), surveillance and the handholding
/// milestones. The pages' calendars end on the same day (<c>lastVisitDayIso</c>, site-assessment.api.ts).
/// </summary>
public static class VisitDates
{
    public const int MonthsAhead = 2;

    /// <summary>The last day that may be chosen today (31 December: 28 or 29 February).</summary>
    public static DateOnly LastDay(DateOnly today) => today.AddMonths(MonthsAhead);

    public static bool InRange(DateOnly date, DateOnly today) => date >= today && date <= LastDay(today);

    /// <summary>What is wrong with a visit's date, or null.</summary>
    public static string? Problem(DateOnly date, DateOnly today) =>
        date < today ? "Please select a valid assessment date."
        : date > LastDay(today) ? $"Please select a date within {MonthsAhead} months from today."
        : null;
}
