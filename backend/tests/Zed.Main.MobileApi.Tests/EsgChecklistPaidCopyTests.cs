using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Forms;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-30 (migration 0307): the copy of the ESG checklist a unit keeps from its payment (MsmeCertifications.PaidEsgChecklist).</summary>
public sealed class EsgChecklistPaidCopyTests
{
    [Fact]
    public void The_copy_reads_as_sql_server_writes_it()
    {
        var row = Assert.Single(EsgUnit.ParsePaid("""[{"Revision":4,"ChecklistJson":"{\"sections\":[]}"}]""")!);
        Assert.Equal((4, """{"sections":[]}"""), (row.Revision, row.ChecklistJson));
        Assert.Empty(EsgUnit.ParsePaid("[]")!);
        Assert.Null(EsgUnit.ParsePaid(null));
        Assert.Null(EsgUnit.ParsePaid("not json"));
    }

    [Theory]
    [InlineData("Silver")]
    [InlineData("SilverSurveillance")]
    public async Task The_copy_is_read_for_the_units_level_and_without_one_the_checklist_now(string certificationType)
    {
        var std = EsgChecklistFormat.Standard;
        var now = new EsgChecklistDefinition([.. std.Sections.Select(s => s with { Title = "Now" })]);
        var checklists = new EsgChecklists(new FakeEsgChecklistStore { Row = new EsgChecklistRow(2, EsgChecklistFormat.ToStore(now), "ADMIN1", null) }, NullLogger<EsgChecklists>.Instance);
        var sql = new FakeSql();
        string? copy = "[]";
        sql.Queries[EsgUnit.PaidSql] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001" && FakeSql.Arg(args, "Certification") == "Silver" ? [copy] : [];

        async Task<EffectiveEsgChecklist> OfAsync(string zedId) =>
            await checklists.GetAsync(await EsgUnit.OfRequestAsync(sql, zedId, certificationType, NullLogger.Instance, default));

        Assert.Equal((std.Sections[0].Title, "1.7"), ((await OfAsync("ZEDMSME000001")).Definition.Sections[0].Title, (await OfAsync("ZEDMSME000001")).Version));
        Assert.Equal("Now", (await OfAsync("ZEDMSME000002")).Definition.Sections[0].Title);
        copy = null;
        Assert.Equal("Now", (await OfAsync("ZEDMSME000001")).Definition.Sections[0].Title);
    }
}
