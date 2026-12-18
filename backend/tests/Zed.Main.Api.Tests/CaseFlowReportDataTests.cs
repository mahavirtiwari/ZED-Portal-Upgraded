using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-18 (the user: "Whatever admin login said, you have to follow that"): the PDF report reads the desktop answers only
/// for a case taken as Desktop only (V4DesktopOnly, migration 0220), Bronze included; a surveillance row without it keeps the old rule.
/// </summary>
public sealed class CaseFlowReportDataTests
{
    private static Dictionary<string, object?> Row(string level, object? desktopOnly, bool withColumn = true)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Certification"] = level };
        if (withColumn) row["V4DesktopOnly"] = desktopOnly;
        return row;
    }

    [Theory]
    [InlineData("Bronze", false, false)]
    [InlineData("Bronze", true, true)]
    [InlineData("Silver", true, true)]
    [InlineData("Silver", false, false)]
    public void The_cases_flow_decides(string level, bool desktopOnly, bool desktop) =>
        Assert.Equal(desktop, AssessmentReportData.DesktopOf(Row(level, desktopOnly)));

    [Fact]
    public void A_bit_column_read_as_an_int_counts_too() => Assert.True(AssessmentReportData.DesktopOf(Row("Gold", 1)));

    [Theory]
    [InlineData("Bronze", true)]
    [InlineData("Silver", false)]
    public void Without_the_column_the_old_rule_stays(string level, bool desktop) =>
        Assert.Equal(desktop, AssessmentReportData.DesktopOf(Row(level, null, withColumn: false)));
}
