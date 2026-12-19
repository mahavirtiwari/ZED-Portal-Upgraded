using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid. It will be
/// applicable to the new ones"): a case's site tour sections and App Forms fields are the copies made when it was paid
/// (MsmeCertifications.PaidSiteTour, PaidAppForms); without a copy, the Admin's now.
/// </summary>
public sealed class PaidCopyTests
{
    private const string Zed = "ZEDMSME000001";

    private sealed class Settings(string? value) : IPortalSettings
    {
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(value);
        public Task SetAsync(string key, string? v, string userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private const string Now = """[{"id":"now","title":"Added later","min":1,"max":2,"levels":[],"nicSectors":[],"active":true}]""";
    private const string Paid = """[{"id":"paid","title":"At payment","min":1,"max":3,"levels":["Silver"],"nicSectors":[],"active":true},{"id":"gold","title":"Gold only","min":1,"max":3,"levels":["Gold"],"nicSectors":[],"active":true}]""";

    [Fact]
    public async Task The_site_tour_is_the_cases_copy_else_the_setting_now()
    {
        var sql = new FakeSql();
        sql.Queries[SiteTourSections.PaidSql] = args => FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Silver" ? [Paid] : [];
        var paid = await SiteTourSections.UnitAsync(new Settings(Now), sql, Zed, "Silver", default);
        Assert.Equal(new[] { "paid" }, paid.Select(s => s.Id));
        Assert.Equal(new[] { "paid", "gold" }, (await SiteTourSections.CaseAsync(new Settings(Now), sql, Zed, "Silver", default)).Select(s => s.Id));
        // No copy (not paid yet, or before 0253): the Admin's list now.
        Assert.Equal(new[] { "now" }, (await SiteTourSections.UnitAsync(new Settings(Now), sql, "ZEDMSME000002", "Silver", default)).Select(s => s.Id));
        // A copy of "no saved list" ('[]') is the standard sections, whatever the Admin saves later.
        sql.Queries[SiteTourSections.PaidSql] = _ => ["[]"];
        Assert.Equal(SiteTourSections.Defaults.Select(s => s.Id), (await SiteTourSections.CaseAsync(new Settings(Now), sql, Zed, "Silver", default)).Select(s => s.Id));
    }

    /// <summary>The copy as SQL Server writes it (dbo.FN_V4_PAID_APP_FORMS: FOR JSON PATH, bits as true / false, NULLs left out).</summary>
    private const string PaidForms = """
        [{"FormKey":"msme.basicInfo","FieldKey":"auditsConducted","Custom":false,"Label":"Audits at payment","Enabled":true},
         {"FormKey":"msme.basicInfo","FieldKey":"ownField","Custom":true,"Label":"Own at payment","Type":"number","Required":true,"Enabled":true,"SortOrder":500,
          "Section":"basic","Levels":"Silver","ValidationRequired":true,"MaxLength":20,"MinValue":1.500000,"MaxValue":10.000000},
         {"FormKey":"assessor.basicInfo","FieldKey":"x","Custom":true,"Label":"Other form","Type":"text","Enabled":true,"Section":"basic"}]
        """;

    [Fact]
    public void The_copy_reads_as_the_rows_of_the_table()
    {
        var rows = AppFormUnit.ParsePaidFields(PaidForms)!;
        Assert.Equal(3, rows.Count);
        var own = rows[1];
        Assert.Equal(("msme.basicInfo", "ownField", true, "Own at payment", "number", (bool?)true, true, (int?)500, "basic"),
            (own.FormKey, own.FieldKey, own.Custom, own.Label, own.Type, own.Required, own.Enabled, own.SortOrder, own.Section));
        Assert.Equal(("Silver", (bool?)true, (int?)20, (decimal?)1.5m, (decimal?)10m), (own.Levels, own.ValidationRequired, own.MaxLength, own.MinValue, own.MaxValue));
        Assert.Null(rows[0].Required);
        Assert.Empty(AppFormUnit.ParsePaidFields("[]")!);
        Assert.Null(AppFormUnit.ParsePaidFields(null));
        Assert.Null(AppFormUnit.ParsePaidFields("not json"));
    }

    [Fact]
    public async Task A_paid_case_gets_its_forms_from_its_copy()
    {
        var store = new FakeAppFormStore();
        store.Field(AppFormCatalogue.MsmeBasicInfo, "auditsConducted", label: "Audits now");
        store.Field(AppFormCatalogue.MsmeBasicInfo, "addedLater", custom: true, label: "Added later", type: "text");
        var forms = new AppForms(store);
        var sql = new FakeSql();
        sql.Queries[AppFormUnit.PaidFieldsSql] = args => FakeSql.Arg(args, "ZedId") == Zed ? [PaidForms] : [];

        var paid = await AppFormUnit.ForAsync(sql, Zed, "Silver", default);
        Assert.NotNull(paid.PaidFields);
        var form = (await forms.GetAsync(PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, default, paid))!;
        Assert.Equal("Audits at payment", form.Find("auditsConducted")!.Label);
        Assert.Equal("Own at payment", form.Find("ownField")!.Label);
        Assert.Null(form.Find("addedLater"));

        // A case not paid yet (no copy): the Admin's rows now.
        var fresh = await AppFormUnit.ForAsync(sql, "ZEDMSME000002", "Silver", default);
        Assert.Null(fresh.PaidFields);
        var now = (await forms.GetAsync(PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, default, fresh))!;
        Assert.Equal("Audits now", now.Find("auditsConducted")!.Label);
        Assert.NotNull(now.Find("addedLater"));
        Assert.Null(now.Find("ownField"));

        // Every level (NCs, corrections, the staff's lists): the copy too, without the level limits.
        var gold = await AppFormUnit.ForAsync(sql, Zed, "Gold", default);
        var goldForm = (await forms.GetAsync(PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, default, gold))!;
        Assert.True(goldForm.Find("ownField") is not { } asked || !asked.AppliesTo(gold));
        Assert.Equal("Own at payment", (await forms.GetEveryLevelAsync(PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, gold))!.Find("ownField")!.Label);
    }
}
