using Zed.Portal.Features.Msme;
using static Zed.Portal.Features.Msme.MilestoneProgress;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-16: a handholding milestone's steps with their dates (the milestone page's tracker and timeline).</summary>
public sealed class MilestoneProgressTests
{
    private static HistoryDate H(string type, int day) => new() { StatusType = type, CreatedDate = new DateTime(2026, 12, day) };

    [Fact]
    public void Parses_only_milestone_types()
    {
        Assert.Equal(("Silver", 2), Parse("SilverMilestone2"));
        Assert.Equal(("ZEDX", 1), Parse("ZEDXMilestone1"));
        Assert.Null(Parse("Silver"));
        Assert.Null(Parse("GoldSurveillance"));
    }

    [Fact]
    public void Round_robin_allotment_without_a_step_type_still_dates_the_allocation()
    {
        var row = new MilestoneRow { CertificationStatus = 6, CertificationBodyUserId = "CO1", CreatedDate = new DateTime(2026, 12, 1) };
        var s = Steps([H("ApplicationReceived", 2), H("AutoAllotted", 3)], row);
        Assert.Equal("Paid on 2 Dec 2026", s["MsPaid"]);
        Assert.Equal("Allocated on 3 Dec 2026", s["MsCoAllocated"]);
        Assert.Equal("In-progress", s["MsConsultant"]);
        Assert.Null(s["MsVisit"]);
        Assert.Null(s["MsQualityCheck"]);
        Assert.Null(s["MsAccepted"]);
    }

    [Fact]
    public void Quality_check_then_sent_then_accepted_each_with_its_date()
    {
        var history = new List<HistoryDate> { H("ApplicationReceived", 1), H("CoAlloted", 2), H("AllocationCompleted", 4), H("BdsScheduledOn", 5) };
        var inQc = Steps(history, new MilestoneRow { CertificationStatus = 15, CertificationBodyUserId = "CO1", SiteAssessorId = "C1" });
        Assert.Equal("Assigned on 4 Dec 2026", inQc["MsConsultant"]);
        Assert.Equal("Scheduled on 5 Dec 2026", inQc["MsVisit"]);
        Assert.Equal("Quality check in progress", inQc["MsQualityCheck"]);

        history.AddRange([H("SubmittedByConsultant", 9), H("ApplicantAcceptedOn", 11), H("ApplicantRejectedOn", 8)]);
        var accepted = Steps(history, new MilestoneRow { CertificationStatus = 100, CertificationBodyUserId = "CO1", SiteAssessorId = "C1" });
        Assert.Equal("Sent to you on 9 Dec 2026", accepted["MsQualityCheck"]);
        Assert.Equal("Accepted on 11 Dec 2026", accepted["MsAccepted"]);
        Assert.Equal("Rejected on 8 Dec 2026", accepted["MsRejected"]);
    }

    [Fact]
    public void No_record_no_steps() => Assert.All(Steps([], null).Values, Assert.Null);
}
