using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-03 (the product owner, migration 0126): a parameter's "Shown as" number (dbo.Sections.ShownAs). The sector-specific
/// Leadership parameter coded 26 is shown as 1, first, with requirements 1.1, 1.2; the code stays the key.
/// </summary>
public sealed class ParameterShownAsTests : IDisposable
{
    private readonly TestHost _host = new();

    public ParameterShownAsTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets(
            [new { Id = 3, SectionType = "Bronze", SectionCode = "2", SectionName = "Safety", iButton = "", ShownAs = (string?)null },
             new { Id = 4, SectionType = "Bronze", SectionCode = "26", SectionName = "Leadership (sector)", iButton = "", ShownAs = (string?)"1" }]);
    }

    public void Dispose() => _host.Dispose();

    private sealed class MissingColumn() : DbException("Invalid column name 'ShownAs'.");

    // ----- ParameterNumbers -----

    [Theory]
    [InlineData("1", "1")]
    [InlineData(" 01 ", "1")]
    [InlineData("999999999", "999999999")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("1a", null)]
    [InlineData("-1", null)]
    [InlineData("1.5", null)]
    [InlineData("1234567890", null)]
    public void A_shown_as_is_a_number_of_up_to_nine_digits_stored_without_leading_zeros(string? text, string? stored) =>
        Assert.Equal(stored, ParameterNumbers.Valid(text));

    [Fact]
    public void The_map_numbers_parameters_and_requirements_and_sorts_by_the_number_on_screen()
    {
        var map = ParameterNumbers.From([new("26", "1"), new(" 27 ", " 02 "), new("5", "x"), new("", "3")]);
        Assert.Equal(2, map.Count);
        Assert.Equal("1", map.For("26"));
        Assert.Equal("2", map.For(27));
        Assert.Null(map.For("5"));
        Assert.Equal("5", map.Number("5"));
        Assert.Equal("1.2", map.Requirement("26", "2"));
        Assert.Equal("5.11", map.Requirement("5", 11));

        // Numbers in numeric order (10 after 2), rows of one parameter keep their order.
        Dictionary<string, object?> R(string code, string req) => new() { ["SectionCode"] = code, ["RequirementCode"] = req };
        var rows = map.Numbered([R("10", "1"), R("26", "1"), R("2", "1"), R("26", "2"), R("27", "1")]);
        Assert.Equal(["26.1", "26.2", "2.1", "27.1", "10.1"], rows.Select(r => $"{r["SectionCode"]}.{r["RequirementCode"]}"));
        Assert.Equal(["1", "1", null, "2", null], rows.Select(r => (string?)r[ParameterNumbers.Column]));

        // Without numbers: "ShownAs" is added (null) and the procedure's order is kept.
        var plain = ParameterNumbers.Map.Empty.Numbered([R("10", "1"), R("2", "1")]);
        Assert.Equal(["10", "2"], plain.Select(r => (string?)r["SectionCode"]));
        Assert.All(plain, r => Assert.Null(r[ParameterNumbers.Column]));
    }

    [Fact]
    public async Task The_numbers_are_read_by_level_and_none_before_migration_0126()
    {
        _host.Sql.Queries[ParameterNumbers.Sql("dbo")] = args => FakeSql.Arg(args, "SectionType") == "Gold" ? [new { SectionCode = "26", ShownAs = "1" }] : [];
        var map = await ParameterNumbers.LoadAsync(_host.Sql, "dbo", " Gold ", null, default);
        Assert.Equal("1", map.For("26"));
        Assert.Equal(0, (await ParameterNumbers.LoadAsync(_host.Sql, "dbo", "", null, default)).Count);
        Assert.Contains("FROM ZED_CONSULTANT.dbo.Sections WHERE SectionType = @SectionType", ParameterNumbers.Sql("ZED_CONSULTANT.dbo"));

        _host.Sql.Queries[ParameterNumbers.Sql("dbo")] = _ => throw new MissingColumn();
        Assert.Same(ParameterNumbers.Map.Empty, await ParameterNumbers.LoadAsync(_host.Sql, "dbo", "Gold", null, default));
    }

    [Fact]
    public async Task The_numbers_query_reads_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        var rows = await db.QuerySqlAsync<ParameterNumbers.Row>(ParameterNumbers.Sql("dbo"), new { SectionType = "Silver" });
        Assert.All(rows, r => Assert.NotNull(ParameterNumbers.Valid(r.ShownAs)));
    }

    // ----- Admin: Masters, Parameters -----

    [Fact]
    public async Task The_parameter_list_carries_the_shown_as_number()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/Bronze");
        Assert.Equal(JsonValueKind.Null, list[0].GetProperty("shownAs").ValueKind);
        Assert.Equal("1", list[1].GetProperty("shownAs").GetString());
    }

    [Fact]
    public async Task A_new_parameter_saves_its_shown_as_number_and_refuses_anything_but_a_number()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(StaffMastersController.ShownAsRule, await (await admin.PostAsJsonAsync("/api/staff/masters/parameters/Bronze",
            new { sectionCode = "27", sectionName = "Energy", shownAs = "1a" })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_SECTION");

        // Empty: shown as its code, nothing written.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/masters/parameters/Bronze",
            new { sectionCode = "27", sectionName = "Energy", shownAs = "" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffMastersController.ShownAsByCodeSql);

        var ok = await admin.PostAsJsonAsync("/api/staff/masters/parameters/Bronze", new { sectionCode = "28", sectionName = "Water", shownAs = " 03 " });
        Assert.Equal("Parameter saved.", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.ShownAsByCodeSql).Args;
        Assert.Equal(("Bronze", "28", "3"), (FakeSql.Arg(saved, "SectionType"), FakeSql.Arg(saved, "SectionCode"), FakeSql.Arg(saved, "ShownAs")));
    }

    [Fact]
    public async Task Editing_saves_the_shown_as_number_only_when_it_changes()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        // Not sent (an older page) or the same: nothing written.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/4", new { sectionName = "Leadership" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/4", new { sectionName = "Leadership", shownAs = "01" })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffMastersController.ShownAsByIdSql);
        Assert.Equal(StaffMastersController.ShownAsRule, await (await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/4",
            new { sectionName = "Leadership", shownAs = "one" })).ProblemTitle());

        // Emptied: shown as its code again (NULL).
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/4", new { sectionName = "Leadership", shownAs = " " })).StatusCode);
        var cleared = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.ShownAsByIdSql).Args;
        Assert.Equal(("4", null), (FakeSql.Arg(cleared, "Id"), FakeSql.Arg(cleared, "ShownAs")));

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/3", new { sectionName = "Safety", shownAs = "2" })).StatusCode);
        var set = _host.Sql.Calls.Last(c => c.Name == StaffMastersController.ShownAsByIdSql).Args;
        Assert.Equal(("3", "2"), (FakeSql.Arg(set, "Id"), FakeSql.Arg(set, "ShownAs")));
    }

    [Fact]
    public async Task Before_migration_0126_the_parameter_is_still_saved_and_the_admin_is_told()
    {
        _host.Sql.Procs[StaffMastersController.ShownAsByIdSql] = _ => throw new MissingColumn();
        _host.Sql.Procs[StaffMastersController.ShownAsByCodeSql] = _ => throw new MissingColumn();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");

        var edit = await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/3", new { sectionName = "Safety", shownAs = "2" });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Equal("Parameter data updated." + StaffMastersController.ShownAsNotSaved, (await edit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_MASTER_UPDATE_SECTION");

        var add = await admin.PostAsJsonAsync("/api/staff/masters/parameters/Bronze", new { sectionCode = "28", sectionName = "Water", shownAs = "3" });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        Assert.Equal("Parameter saved." + StaffMastersController.ShownAsNotSaved, (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_SECTION");

        // Left empty: the Admin is not told about the migration.
        var plain = await admin.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/3", new { sectionName = "Safety", shownAs = "" });
        Assert.Equal("Parameter data updated.", (await plain.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }
}
