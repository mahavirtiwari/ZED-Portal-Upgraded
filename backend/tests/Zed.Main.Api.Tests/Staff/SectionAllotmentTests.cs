using Zed.Portal.Features.Staff.SiteReview;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-03 (ZEDM000032 / Bronze, "Parameters are not allocated. It is showing exempted from Assessment"): the procedures'
/// ISNULL(AssessorId, 'Exempted from Asssessment') is "not allocated yet", not an exemption.
/// </summary>
public sealed class SectionAllotmentTests
{
    [Theory]
    [InlineData("Exempted from Asssessment")]
    [InlineData("Exempted from Assessment")]
    [InlineData(" exempted from assessment ")]
    public void The_procedures_placeholder_is_no_assessor(string value)
    {
        Assert.True(SectionAllotment.IsPlaceholder(value));
        Assert.Null(SectionAllotment.AssessorId(value));
    }

    [Fact]
    public void A_real_assessor_id_is_kept_and_rows_are_cleaned()
    {
        Assert.Equal("ZEDAS3658", SectionAllotment.AssessorId("ZEDAS3658"));
        Assert.Null(SectionAllotment.AssessorId(null));
        var rows = SectionAllotment.Clean([
            new() { ["SectionCode"] = "1", ["AllotedAssessorId"] = "Exempted from Asssessment", ["AllotedAssessorName"] = null },
            new() { ["SectionCode"] = "2", ["AllotedAssessorId"] = "ZEDAS3658", ["AllotedAssessorName"] = "Assessor 2" },
        ]);
        Assert.Null(rows[0]["AllotedAssessorId"]);
        Assert.Equal("ZEDAS3658", rows[1]["AllotedAssessorId"]);
    }
}
