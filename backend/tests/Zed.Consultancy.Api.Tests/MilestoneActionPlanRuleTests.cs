using Zed.Core.Assessment;
using Zed.Portal.Features.Consultancy.Milestones;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-17 (the user, handholding test finding B5): at milestone 1 the Handholding Action Plan is needed for every requirement
/// answered Partial or No, and the technology intervention, its rationale and the estimated days follow the same rule; a Yes
/// requirement needs none of them (the web final submit; the app keeps them optional).
/// </summary>
public sealed class MilestoneActionPlanRuleTests
{
    private static readonly MilestoneCompleteness.Facts Done = new()
    {
        PunchIns = 1, PunchOuts = 1, SiteExterior = 1, SiteInterior = 1, OpenMeetings = 1, CloseMeetings = 1, AppFinalSubmits = 1,
        ZedTrainings = 1, HandholdingTrainings = 1, BasicInformation = 1, OwnerVideos = 1, OwnerPhotos = 1,
    };

    private static MilestoneCompleteness.RequirementRow Row(long id, string answer, bool filled) => new()
    {
        Id = id, SectionCode = "1", RequirementCode = id.ToString(System.Globalization.CultureInfo.InvariantCulture), SaConformance = answer,
        EstimatedTimeInDays = filled ? "5" : null, Intervention = filled ? "why" : null,
    };

    private static IEnumerable<MilestoneCompleteness.BulletRow> Bullets(long id) =>
        new[] { "BaselineDiagnostic", "HandholdingActionPlan", "TechnologyIntervention" }
            .Select(t => new MilestoneCompleteness.BulletRow { RequirementId = id.ToString(System.Globalization.CultureInfo.InvariantCulture), ReqType = t, Total = 1 });

    private static IReadOnlyList<string> Missing(IReadOnlyList<MilestoneCompleteness.RequirementRow> rows, IEnumerable<MilestoneCompleteness.BulletRow> bullets) =>
        MilestoneCompleteness.Missing(new MilestoneCompleteness.Input(1, Lead: false, Done, rows, bullets.ToList(), [], [], new Dictionary<string, int>(), [],
            r => "1." + r.RequirementCode)).Select(i => i.Text).ToList();

    [Fact]
    public void A_yes_requirement_needs_no_plan_days_intervention_or_rationale()
    {
        Assert.Empty(Missing([Row(1, "Yes", filled: false)], []));
        Assert.Empty(Missing([Row(1, "yes", filled: false), Row(2, "Partial", filled: true)], Bullets(2)));
    }

    [Theory]
    [InlineData("Partial")]
    [InlineData("No")]
    public void A_partial_or_no_requirement_needs_all_of_them(string answer)
    {
        Assert.Equal(
        [
            "Baseline Diagnostic Study: gaps identified for requirement 1.2.",
            "Handholding Action Plan: planned activities for requirement 1.2.",
            "Handholding Action Plan: estimated time (in days) for requirement 1.2.",
            "Technology Intervention: suggested technology intervention for requirement 1.2.",
            "Technology Intervention: rationale for requirement 1.2.",
        ], Missing([Row(1, "Yes", filled: false), Row(2, answer, filled: false)], []));
        Assert.Empty(Missing([Row(2, answer, filled: true)], Bullets(2)));
    }

    [Fact]
    public void An_unanswered_requirement_is_asked_for_its_answer_first()
    {
        Assert.Equal(["Baseline Diagnostic Study: answer requirement 1.3."], Missing([Row(3, "", filled: false)], []));
        Assert.True(MilestoneCompleteness.IsGap(Row(4, " No ", filled: false)));
        Assert.False(MilestoneCompleteness.IsGap(Row(4, "Yes", filled: false)));
    }
}
