using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-15 (the user: the assessor's first remarks and the agency's send back remarks were gone after a resubmit): the desktop
/// remarks history keeps every final remarks and every send back, newest first.
/// </summary>
public class RemarksTrailTests
{
    private static SentBackNote.TrailRow Row(int id, string kind, string? remarks, int status, string? byName = null) =>
        new() { Id = id, Kind = kind, Remarks = remarks, Status = status, ByName = byName, At = new DateTime(2026, 12, 15, 11, id, 0),
                AgencyId = "ZEDAA0082", AgencyName = "QCI Agency" };

    [Fact]
    public void Every_final_remarks_and_send_back_is_kept_newest_first()
    {
        var trail = SentBackNote.Trail([
            Row(3, "DA", "Second remarks", 5),
            Row(2, "SB", "Please recheck 2.3", 5, "QCI Agency (ZEDAA0082)"),
            Row(1, "DA", "First remarks", 5),
        ]);

        Assert.Equal(["Assessor", "SentBack", "Assessor"], trail.Select(t => t.Kind));
        Assert.Equal(["Second remarks", "Please recheck 2.3", "First remarks"], trail.Select(t => t.Remarks));
        Assert.Equal("QCI Agency (ZEDAA0082)", trail[1].By);
    }

    [Fact]
    public void An_open_send_back_shows_and_a_site_send_back_does_not()
    {
        var open = SentBackNote.Trail([Row(2, "SB", "Recheck", 3), Row(1, "DA", "First", 3)]);
        Assert.Equal(["SentBack", "Assessor"], open.Select(t => t.Kind));

        var site = SentBackNote.Trail([Row(2, "SB", "Site recheck", 13), Row(1, "DA", "First", 13)]);
        Assert.Equal(["Assessor"], site.Select(t => t.Kind));
    }

    [Fact]
    public void A_send_back_without_a_stamp_reads_as_the_agency_and_a_rejection_is_marked()
    {
        var trail = SentBackNote.Trail([Row(2, "RJ", "Reopened", 4), Row(1, "DA", "First", 4)]);
        Assert.Equal("Rejection", trail[0].Kind);
        Assert.Contains("QCI Agency", trail[0].By);
    }
}
