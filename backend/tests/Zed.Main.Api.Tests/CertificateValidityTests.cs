using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-18 (Admin review V1 / V8 / N3): one validity rule, by date; 2026-12-29 (the user's rule 31): upgraded for good.</summary>
public sealed class CertificateValidityTests
{
    private static readonly DateTime Certified = new(2021, 12, 18, 17, 45, 0);

    [Fact]
    public void Valid_till_is_the_certification_day_plus_the_level_months_without_the_time_of_day()
    {
        Assert.Equal(new DateTime(2026, 12, 18), CertificateValidity.ValidTill(Certified, 60));
        Assert.Equal(new DateTime(2024, 12, 18), CertificateValidity.ValidTill(Certified, 36));
    }

    [Theory]
    [InlineData("2026-12-18 23:59", false)]   // the last valid day, whatever the hour
    [InlineData("2026-12-19 00:01", true)]
    public void Expiry_goes_by_date(string now, bool past)
        => Assert.Equal(past, CertificateValidity.IsPast(CertificateValidity.ValidTill(Certified, 60), DateTime.Parse(now)));

    [Theory]
    [InlineData("EXPIRED", "2026-01-01", "ACTIVE")]       // a stale flag of the old 3-year job, still in its 60 months
    [InlineData("", "2026-01-01", "ACTIVE")]
    [InlineData(null, "2026-01-01", "ACTIVE")]
    [InlineData("ACTIVE", "2027-01-01", "EXPIRED")]       // the date passed, the job has not run yet
    [InlineData("SUSPENDED", "2026-01-01", "SUSPENDED")]
    [InlineData("SUSPENDED", "2027-01-01", "EXPIRED")]
    [InlineData("WITHDRAWN", "2026-01-01", "WITHDRAWN")]
    [InlineData("withdrawn ", "2027-01-01", "WITHDRAWN")] // withdrawn wins over expired
    [InlineData("UPGRADED", "2026-01-01", "UPGRADED")]
    [InlineData("UPGRADED", "2027-01-01", "UPGRADED")]    // replaced while it was valid: also after its own last day
    [InlineData(" upgraded", "2035-01-01", "UPGRADED")]
    [InlineData("Gold Certified", "2027-01-01", "UPGRADED")]  // the old portal's words for it
    [InlineData("Silver Certified", "2026-01-01", "UPGRADED")]
    [InlineData("EXPIRED", "2027-01-01", "EXPIRED")]
    [InlineData("ACTIVE", "2026-12-18", "ACTIVE")]
    public void Status_follows_one_order(string? phase, string today, string expected)
        => Assert.Equal(expected, CertificateValidity.Status(phase, CertificateValidity.ValidTill(Certified, 60), DateTime.Parse(today)));
}
