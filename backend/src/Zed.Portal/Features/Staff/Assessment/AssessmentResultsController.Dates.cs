using System.Globalization;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-15 (the user: "Please provide the date range filter … in Assessment completed section too … in all users"): the Completed
/// and Rejected lists (and their counts and export) of every login keep the rows whose "Completed on" / "Rejected on" date is in the
/// chosen range, both ends included. That is the record's status date (CertificationStatusDate); an assessor's own Completed rows use
/// the date it finished its part (the desktop or site final submit), as its list shows.
/// </summary>
public sealed partial class AssessmentResultsController
{
    /// <summary>A from / to day range; either end may be open.</summary>
    internal readonly record struct DateRange(DateOnly? From, DateOnly? To)
    {
        public bool Set => From is not null || To is not null;

        public bool Has(DateTime? d) => Has(d is { } v ? DateOnly.FromDateTime(v) : null);

        public bool Has(DateOnly? d) => d is { } v && (From is null || v >= From) && (To is null || v <= To);
    }

    /// <summary>The query string's from / to (yyyy-MM-dd, each optional); false for another format or from after to.</summary>
    internal static bool TryRange(string? from, string? to, out DateRange range)
    {
        range = default;
        if (!ParseDay(from, out var f) || !ParseDay(to, out var t) || (f is not null && t is not null && f > t)) return false;
        range = new DateRange(f, t);
        return true;

        static bool ParseDay(string? s, out DateOnly? d)
        {
            d = null;
            if (string.IsNullOrWhiteSpace(s)) return true;
            if (!DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v)) return false;
            d = v;
            return true;
        }
    }

    /// <summary>The day an assessor finished its part of the record (its list's "completed on"), else the record's status date.</summary>
    internal static DateTime? AssessorDate(AssessorRow r, string completedAs, string userId)
    {
        var desk = completedAs is "DA" or "Both" ? r.DaSubmittedAt : null;
        var site = completedAs is "SA" or "Both"
            ? (Same(r.SiteAssessorId, userId) ? r.SaSubmittedAt ?? r.OwnSaSubmittedAt : r.OwnSaSubmittedAt ?? r.SaSubmittedAt) : null;
        var done = desk is null ? site : site is null ? desk : (desk > site ? desk : site);
        return done ?? r.CertificationStatusDate;
    }
}
