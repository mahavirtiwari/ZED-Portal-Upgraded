using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-27, review of the workflows and permissions of every login: the rules changed that day.</summary>
public sealed class WorkflowReviewTests
{
    private static ZedUser Agency(params string[] subRoles) => new("AG1", "Agency One", (int)UserRole.Agency, null, null, null, null, SubRoles: subRoles);

    private static CertificationRecord Record(string level, int status, int nc, bool auto = false) => new()
    {
        ZedId = "ZEDM000001", Certification = level, CertificationStatus = status, NcCount = nc, CertificationBodyUserId = "AG1", IsAutoReject = auto,
    };

    [Theory]
    [InlineData(1)]   // 2026-12-17: a partial rejection at NC 1 (the NC's date passed, or rows kept at their round): reviewable
    [InlineData(2)]   // 1 NC round set by the Admin: rejected with NcCount 2
    [InlineData(4)]   // 3 rounds
    [InlineData(6)]   // 5 rounds, or the closure job
    public void A_rejection_after_the_admins_rounds_can_be_rejected_or_sent_back_by_the_agency(int nc)
    {
        var actions = ReviewRules.For(Agency(SubRoles.SiteVerification), Record("Gold", ReviewRules.SiteRejected, nc), ReviewStage.Site);
        Assert.True(actions.Reject);
        Assert.True(actions.SendBack);
    }

    /// <summary>2027-01-02 (rule 84): the Master Admin rejects as the agency does; an automatic partial rejection both may send back.</summary>
    [Theory]
    [InlineData(ReviewStage.Desktop, ReviewRules.DesktopRejected, false)]
    [InlineData(ReviewStage.Desktop, ReviewRules.DesktopRejected, true)]
    [InlineData(ReviewStage.Site, ReviewRules.SiteRejected, false)]
    [InlineData(ReviewStage.Site, ReviewRules.SiteRejected, true)]
    public void A_partial_rejection_is_decided_by_the_agency_or_the_master_admin(ReviewStage stage, int status, bool auto)
    {
        var master = new ZedUser("MA1", "Master One", (int)UserRole.MasterAdmin, null, null, null, null);
        var record = Record(stage == ReviewStage.Desktop ? "Bronze" : "Gold", status, 6, auto);
        Assert.Equal(new ReviewActions(false, false, true, true),
            ReviewRules.For(Agency(stage == ReviewStage.Desktop ? SubRoles.DesktopVerification : SubRoles.SiteVerification), record, stage));
        Assert.Equal(new ReviewActions(false, false, auto, true), ReviewRules.For(master, record, stage));
        var other = new ZedUser("AG2", "Agency Two", (int)UserRole.Agency, null, null, null, null, SubRoles: [SubRoles.DesktopVerification, SubRoles.SiteVerification]);
        Assert.False(ReviewRules.For(other, record, stage).Any);
    }

    [Theory]
    [InlineData(0)]
    public void A_status_17_that_is_not_a_failed_nc_round_offers_nothing(int nc) =>
        Assert.False(ReviewRules.For(Agency(SubRoles.SiteVerification), Record("Gold", ReviewRules.SiteRejected, nc), ReviewStage.Site).Any);

    [Fact]
    public void The_master_admin_re_allots_only_stuck_cases()
    {
        Dictionary<string, object?> Row(string? agency, string? time = null, string? reason = null, string? daReason = null, string? assessor = "DA1",
            bool? accepted = true) => new()
        {
            ["CertificationBodyUserId"] = agency, ["TimeDuration"] = time, ["ReasonForRejection"] = reason, ["DesktopReasonForRejection"] = daReason,
            ["DesktopAssessorId"] = agency is null ? null : assessor, ["DesktopAccepted"] = accepted,
        };
        Assert.True(AssessmentAllotmentController.Allottable(Row(null)));                       // not allotted yet
        // 2026-11-30 (the owner): allotted, and the agency has not accepted it yet (no desktop assessor): listed, to re-allot.
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", assessor: null)));
        Assert.False(AssessmentAllotmentController.Allottable(Row("AG1")));                     // accepted by its assessor, on time
        // 2026-12-14 (the user, ZEDM000041): given to an assessor who has not accepted it yet: listed, to re-allot.
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", accepted: null)));
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", accepted: false)));
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", time: "Reallot")));     // no assessor accepted within 72 hours
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", reason: "No capacity")));
        Assert.True(AssessmentAllotmentController.Allottable(Row("AG1", daReason: "Conflict of interest")));
    }
}
