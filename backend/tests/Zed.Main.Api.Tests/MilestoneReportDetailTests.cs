using Zed.Core.Assessment;
using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-23 (docs/designs/milestone-reports.html): what the handholding milestone report shows of a requirement.</summary>
public sealed class MilestoneReportDetailTests
{
    private static ReportMilestoneRequirement Requirement(Dictionary<string, object?>? row = null, params string[] options) =>
        new(new ReportRequirement(7, "1", "2", "Inspection records", "", "", options.Select((o, i) => new ReportOption((i + 1).ToString(), o, [])).ToList(),
            row ?? []), "Quality Management", [], [], []);

    private static CheckpointAnswers.Checkpoint Checkpoint(int no, string? baseline, string? review1 = null, string? review2 = null, string? remarks = null, params string[] actions) =>
        new(no, 7, no.ToString(), $"Checkpoint {no}", [], [], null, null, baseline is null ? null : new(baseline, actions, remarks), review1, review2);

    [Theory]
    [InlineData("Yes", "Yes", "Yes")]
    [InlineData("No", "No", "No")]
    [InlineData("Partial", "Yes", "No")]
    [InlineData("Yes", "Yes", "")]
    [InlineData("", "", "")]
    public void Conformance_is_yes_only_when_every_recorded_checkpoint_is_yes(string expected, string first, string second) =>
        Assert.Equal(expected, ReportPages.Conformance([first, second]));

    [Theory]
    [InlineData("2026-12-17", "2026-12-17")]
    [InlineData("17-12-2026", "2026-12-17")]
    [InlineData("17/12/2026", "2026-12-17")]
    [InlineData("last week", "last week")]
    [InlineData(null, "")]
    public void A_trainings_date_is_given_as_iso_or_as_recorded(string? recorded, string expected) => Assert.Equal(expected, ReportPages.IsoOf(recorded));

    [Fact]
    public void Milestone_1_gives_each_checkpoint_its_gap_and_plan_without_a_state()
    {
        var view = ReportPages.RequirementOf(Requirement(new() { ["EstimatedTimeInDays"] = "45", ["Intervention"] = "Paperless records" }, "A", "B"), 1,
            [Checkpoint(1, "Yes", remarks: "Seen in the store"), Checkpoint(2, "No", remarks: "• No register\n- No owner", actions: ["Open a register", "Name an owner"])],
            [], [], ["Digital inspection app"]);

        Assert.Equal("1.2", view.Number);
        Assert.Equal(["Partial"], view.Results);
        Assert.Equal(["1.2.1", "1.2.2"], view.Checkpoints.Select(c => c.Number));
        Assert.Equal(["Seen in the store"], view.Checkpoints[0].Remarks);
        Assert.Empty(view.Checkpoints[0].Gaps);
        Assert.Equal(["No register", "No owner"], view.Checkpoints[1].Gaps);
        Assert.Equal([new("Open a register", null), new("Name an owner", null)], view.Checkpoints[1].Actions);
        Assert.Equal(("45", "Paperless records"), (view.Days, view.Rationale));
        Assert.Equal(["Digital inspection app"], view.Technology);
    }

    [Fact]
    public void A_later_milestone_shows_the_answers_so_far_and_what_is_completed()
    {
        var view = ReportPages.RequirementOf(Requirement(null, "A", "B"), 3,
            [Checkpoint(1, "No", "Yes", null, null, "Open a register"),
             Checkpoint(2, "No", "No", "Partial", null, "Name an owner", "Train two people") with { Review1Done = ["Name an owner"], Review2Done = ["Name an owner"] }],
            [], [], []);

        // A checkpoint confirmed Yes earlier is not asked again: it stays Yes.
        Assert.Equal(["No", "Yes", "Yes"], view.Checkpoints[0].Results);
        Assert.Equal(["No", "No", "Partial"], view.Checkpoints[1].Results);
        Assert.Equal(["No", "Partial", "Partial"], view.Results);
        Assert.Equal([true], view.Checkpoints[0].Actions.Select(a => a.Done));
        Assert.Equal([true, false], view.Checkpoints[1].Actions.Select(a => a.Done));
    }

    [Fact]
    public void An_old_case_without_checkpoint_answers_shows_what_the_requirement_recorded()
    {
        var row = new Dictionary<string, object?> { ["SaConformance"] = "No", ["IsProposedActivityCompleted"] = "Yes" };
        var one = ReportPages.RequirementOf(Requirement(row, "Policy written"), 2, [], ["Not displayed"], ["Display it"], []);
        Assert.Equal(["No", "Yes"], one.Results);
        Assert.Equal(["Not displayed"], one.Checkpoints[0].Gaps);
        Assert.Equal([new ReportMilestoneAction("Display it", true)], one.Checkpoints[0].Actions);
        Assert.Empty(one.Gaps);

        // Two checkpoints: the requirement's gaps and plan belong to neither, so they stay with the requirement.
        var two = ReportPages.RequirementOf(Requirement(row, "Policy written", "Policy displayed"), 1, [], ["Not displayed"], ["Display it"], []);
        Assert.Equal(["No"], two.Results);
        Assert.All(two.Checkpoints, c => Assert.Equal([""], c.Results));
        Assert.Equal(["Not displayed"], two.Gaps);
        Assert.Equal([new ReportMilestoneAction("Display it", null)], two.Actions);
    }
}
