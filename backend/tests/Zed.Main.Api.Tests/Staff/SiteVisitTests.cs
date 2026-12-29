using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.SiteReview;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-30 (the user): the hours on site, a faked closing time and a punch dated ahead.</summary>
public sealed class SiteVisitTests
{
    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0);

    [Fact]
    public void A_visit_lasts_from_the_opening_to_the_closing_meeting()
    {
        Assert.Equal(new SiteVisit(360, 1, 5m, false), SiteVisit.Of([At(30, 10)], [At(30, 16)], [], 5m));
        Assert.Equal(new SiteVisit(360, 1, 6.5m, true), SiteVisit.Of([At(30, 10)], [At(30, 16)], [], 6.5m));
        Assert.False(SiteVisit.Of([At(30, 10)], [At(30, 11)], [], null)!.Short);   // no least hours set by the Admin
        Assert.Null(SiteVisit.Of([At(30, 10)], [], [], 5m));                       // not closed yet
        Assert.Null(SiteVisit.Of([At(30, 10)], [At(30, 9)], [], 5m));
    }

    [Fact]
    public void A_visit_of_two_days_counts_each_days_own_hours_not_the_night()
    {
        var visit = SiteVisit.Of([At(29, 10)], [At(30, 13)], [At(29, 17), At(30, 9), At(28, 8), At(31, 8)], 8m);
        Assert.Equal(new SiteVisit(7 * 60 + 4 * 60, 2, 8m, false), visit);
    }

    /// <summary>The user's case: opened at 10 AM, the closing picture shows 7 PM but was received at 4 PM.</summary>
    [Fact]
    public void A_picture_never_counts_later_than_it_was_received()
    {
        var closing = SiteVisit.When(new Dictionary<string, object?> { ["TimeStamp"] = "Dec 30, 2026 7:00 PM", ["CreatedDate"] = "December 30, 2026 16:00 PM" });
        Assert.Equal(At(30, 16), closing);
        Assert.Equal(At(30, 11), SiteVisit.When("Dec 30, 2026 11:00 AM", At(30, 20)));   // taken without internet, sent in the evening
        Assert.Equal(At(30, 20), SiteVisit.When(null, At(30, 20)));
        Assert.Null(SiteVisit.When("t", null));
    }

    [Fact]
    public void A_punch_shows_when_it_was_received_only_when_the_times_differ()
    {
        var row = new Dictionary<string, object?>();
        SiteAttendance.ReceivedFields(row, "Login", At(30, 19), At(30, 16));
        SiteAttendance.ReceivedFields(row, "Logout", At(30, 16), At(30, 16, 9));
        Assert.Equal(("30 Dec 2026, 04:00 PM", true, null, false), (row["LoginReceived"], row["LoginAhead"], row["LogoutReceived"], row["LogoutAhead"]));
        SiteAttendance.ReceivedFields(row, "Login", At(30, 11), At(30, 16));
        Assert.Equal(("30 Dec 2026, 04:00 PM", false), (row["LoginReceived"], row["LoginAhead"]));
    }

    [Fact]
    public void The_least_hours_are_half_hours_from_half_to_a_hundred()
    {
        Assert.Null(LevelSiteHours.Problem(null, 6.5m));
        Assert.NotNull(LevelSiteHours.Problem(0.2m, null));
        Assert.NotNull(LevelSiteHours.Problem(null, 6.3m));
        Assert.NotNull(LevelSiteHours.Problem(101m, null));
    }
}
