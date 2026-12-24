using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-14: one kind of assessor, with the levels and modes the agency ticks (Users.AssessmentModes, migration 0072).</summary>
public sealed class AssessorScopeTests
{
    /// <summary>2026-12-24 (consultant organisation audit): a person's or an organisation's name has no angle brackets.</summary>
    [Theory]
    [InlineData("<b>x</b>", false)]
    [InlineData("A > B", false)]
    [InlineData("", false)]
    [InlineData(" M/s D'Souza & Sons (Pune) ", true)]
    [InlineData("\u0905\u092e\u093f\u0924", true)]
    public void A_name_has_no_tags(string typed, bool good)
    {
        Assert.Equal(good, Zed.Portal.Features.Staff.Users.StaffUserRules.TryName(typed, 100, required: true, out var name));
        if (good) Assert.Equal(typed.Trim(), name);
    }

    [Theory]
    [InlineData("SA for Silver Alotted toHCC1 and  and ", "SA for Silver allotted to HCC1")]
    [InlineData("SA for Bronze Alotted toSAX1 and ", "SA for Bronze allotted to SAX1")]
    [InlineData("SA for Silver Alotted toHCL1 and HCC1,ZEDCC4681 and ZEDCT4682", "SA for Silver allotted to HCL1, HCC1, ZEDCC4681, ZEDCT4682")]
    [InlineData("DA for Gold Alotted to Agency HCOX", "DA for Gold allotted to Agency HCOX")]
    [InlineData("SA for Silver Alotted toHCL1 and HCC1 and  - by sub-user A and B (HCOXS01) of X and Y Ltd (HCOX)", "SA for Silver allotted to HCL1, HCC1 - by sub-user A and B (HCOXS01) of X and Y Ltd (HCOX)")]
    [InlineData("Completed and closed", "Completed and closed")]
    [InlineData(null, null)]
    public void The_history_reads_the_allotment_lines_plainly(string? stored, string? shown) =>
        Assert.Equal(shown, Zed.Portal.Features.Staff.Dashboard.ZedIdHistoryController.Readable(stored));

    private static readonly Dictionary<string, string> Flows = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bronze"] = LevelFlows.Desktop, ["Silver"] = LevelFlows.DesktopOnsite, ["Gold"] = LevelFlows.DesktopOnsite,
    };

    [Fact]
    public void Ticks_are_checked_against_the_levels_flows_and_set_the_old_type()
    {
        var (stored, map, error) = AssessorScope.Validate(
            [new("bronze", ["Desktop"]), new("Silver", ["Desktop", "Onsite"])], Flows);
        Assert.Null(error);
        Assert.Equal("Bronze=D;Silver=D,O", stored);
        Assert.Equal(StaffUserRules.AssessorTypeAssessor, AssessorScope.TypeOf(map!));
        Assert.Equal(StaffUserRules.AssessorTypeBronze, AssessorScope.TypeOf(AssessorScope.Parse("Bronze=D")));

        Assert.Equal("Bronze has no onsite assessment.", AssessorScope.Validate([new("Bronze", ["Onsite"])], Flows).Error);
        Assert.Equal("Platinum is not a certification level.", AssessorScope.Validate([new("Platinum", ["Desktop"])], Flows).Error);
        Assert.Contains("at least one", AssessorScope.Validate([new("Silver", [])], Flows).Error);
    }

    [Fact]
    public void Without_ticks_an_assessor_follows_its_old_type()
    {
        var bronze = AssessorScope.Of(null, "BronzeAssessor", Flows);
        Assert.True(AssessorScope.Has(bronze, "Bronze", AssessorScope.DesktopMode));
        Assert.False(AssessorScope.Has(bronze, "Silver", AssessorScope.OnsiteMode));
        var assessor = AssessorScope.Of(null, "Assessor", Flows);
        Assert.False(AssessorScope.Has(assessor, "Bronze", AssessorScope.DesktopMode));
        Assert.True(AssessorScope.Has(assessor, "Gold", AssessorScope.DesktopMode));
        Assert.True(AssessorScope.Has(assessor, "Gold", AssessorScope.OnsiteMode));
        // Stored ticks win over the type.
        Assert.True(AssessorScope.Has(AssessorScope.Of("Bronze=D;Gold=O", "Assessor", Flows), "Bronze", AssessorScope.DesktopMode));
    }
}
