using Zed.Core.Content;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-08 (STATUS-NAMESv2): main's status names per flow, from the staff pages' case-status.ts wording.</summary>
public sealed class CaseStatusNamesTests
{
    [Fact]
    public void Every_code_of_every_flow_has_its_page_wording()
    {
        foreach (var flow in LevelFlows.Flows)
            foreach (var code in CaseStatusNames.CodesOf(flow))
            {
                var key = CaseStatusNames.KeyOf(code, flow);
                Assert.NotNull(key);
                Assert.True(PageTextCatalogue.Find(PortalSystem.Main, key!) is not null, $"{flow} {code}: {key} is not in PageTexts.json (npm run texts)");
            }
    }

    [Theory]
    [InlineData(LevelFlows.Desktop, 6, "Certified")]
    [InlineData(LevelFlows.Desktop, 4, "NC raised")]
    [InlineData(LevelFlows.Desktop, 5, "Desktop assessment done")]
    [InlineData(LevelFlows.Desktop, 7, "Partial Rejected")]
    [InlineData(LevelFlows.DesktopOnsite, 6, "QC Completed (DV) – SA schedule is pending")]
    [InlineData(LevelFlows.DesktopRemote, 6, "QC Completed (DV) – RA schedule is pending")]
    [InlineData(LevelFlows.DesktopOnsite, 5, "Quality check (DV) pending")]
    [InlineData(LevelFlows.Onsite, 2, "Allocated to AA")]
    [InlineData(LevelFlows.Remote, 6, "RA schedule is pending")]
    [InlineData(LevelFlows.Onsite, 9, "SA in progress (parameter distributed)")]
    [InlineData(LevelFlows.DesktopRemote, 13, "RA submitted")]
    [InlineData(LevelFlows.DesktopOnsite, 13, "SA submitted through mobile app")]
    [InlineData(LevelFlows.Remote, 14, "NC raised (RA)")]
    [InlineData(LevelFlows.DesktopOnsite, 15, "Quality check (SA) pending")]
    [InlineData(LevelFlows.Onsite, 16, "Certified")]
    [InlineData(LevelFlows.DesktopOnsite, 0, "Registered")]
    [InlineData(LevelFlows.DesktopOnsite, 1, "Payment done")]
    [InlineData(LevelFlows.DesktopOnsite, 99, "Final Rejected")]
    public void Names_follow_the_flow(string flow, int code, string name) =>
        Assert.Equal(name, CaseStatusNames.Namer.Standards.Name(code, flow));

    [Fact]
    public void The_Admins_wording_wins_and_an_unknown_flow_reads_as_Desktop_plus_Onsite()
    {
        var namer = new CaseStatusNames.Namer(new Dictionary<string, string> { ["staff.caseStatus.onsiteScheduled.label"] = "Site visit fixed" });
        Assert.Equal("Site visit fixed", namer.Name(8, LevelFlows.Onsite));
        Assert.Equal("Site visit fixed", namer.Name(8, null));
        Assert.Equal("RA scheduled", namer.Name(8, LevelFlows.Remote));
        Assert.Equal("Status 12", namer.Name(12, LevelFlows.Onsite));
        var points = namer.Points(LevelFlows.Remote);
        Assert.Equal("RA scheduled", points.Single(p => p.Code == "8").Name);
        Assert.Equal("Opening meeting conducted", points.Single(p => p.Code == "opening-meeting").Name);
    }
}
