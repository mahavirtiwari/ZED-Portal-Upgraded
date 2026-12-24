using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Linkage;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-05 (people / organisation linkage panel): every statement of <see cref="LinkageSql"/> on a real database of each portal, as
/// <see cref="RowMappingDbTests"/> does: ZED_TEST_SQL names the main check database (e.g. ZEDV4CHK_ZEDCS_V2_LIVE); the consultancy and
/// surveillance ones are its siblings (ZEDV4CHK_ZED_CONSULTANT, ZEDV4CHK_ZED_SURVEILLANCE). Each column's declared type
/// (sys.dm_exec_describe_first_result_set, read-only) must be its row property's type, and the controller's endpoints run end to end
/// on each database (no signed-in scope: the Master Admin's view).
/// </summary>
public sealed class LinkageDbTests
{
    private static string? MainConnection => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    /// <summary>The check databases of the three portals that exist on this server.</summary>
    private static async Task<List<(PortalSystem System, SqlExecutor Db, string Prefix)>> DatabasesAsync()
    {
        var list = new List<(PortalSystem, SqlExecutor, string)>();
        if (MainConnection is not { } cs) return list;
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        var main = builder.InitialCatalog;
        var prefix = main.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? main[..^"ZEDCS_V2_LIVE".Length] : "";
        foreach (var (system, logical) in new[] { (PortalSystem.Main, "ZEDCS_V2_LIVE"), (PortalSystem.Consultancy, "ZED_CONSULTANT"), (PortalSystem.Surveillance, "ZED_SURVEILLANCE") })
        {
            var db = new SqlExecutor(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = prefix + logical }.ConnectionString);
            try
            {
                await db.QuerySqlAsync<int>("SELECT 1;");
                list.Add((system, db, prefix));
            }
            catch (System.Data.Common.DbException)
            {
                // That portal's database is not on this server.
            }
        }
        return list;
    }

    private sealed record IdRow(string? Id);

    private sealed record DescribedColumn(string? Name, string? SystemTypeName);

    private static readonly int[] Final = [7, 16, 17, 99, 100];

    /// <summary>The CLR type Dapper reads a declared column type as (null: not used by the panel).</summary>
    private static Type? ClrOf(string systemType) => systemType.Split('(')[0] switch
    {
        "bigint" => typeof(long),
        "int" => typeof(int),
        "bit" => typeof(bool),
        "decimal" or "numeric" => typeof(decimal),
        "datetime" or "datetime2" or "date" or "smalldatetime" => typeof(DateTime),
        "varchar" or "nvarchar" or "char" or "nchar" => typeof(string),
        _ => null,
    };

    /// <summary>Each column's declared type is its property's (nullable or not), and every column has a property.</summary>
    private static async Task AssertColumnsMapAsync(SqlExecutor db, string sql, Type row, string where)
    {
        // The list parameters as one value each (Dapper expands them when the statement runs).
        var described = sql.Replace("IN @Ids", "IN (@Id)").Replace("IN @Final", "IN (@F)");
        var columns = await db.QuerySqlAsync<DescribedColumn>(
            "SELECT name AS Name, system_type_name AS SystemTypeName FROM sys.dm_exec_describe_first_result_set(@Sql, " +
            "N'@UserId varchar(50), @ZedId varchar(50), @Like varchar(110), @Text varchar(100), @Id varchar(50), @F int, @System varchar(20), @From datetime', 0);",
            new { Sql = described });
        Assert.NotEmpty(columns);
        foreach (var c in columns)
        {
            var p = row.GetProperty(c.Name!);
            Assert.True(p is not null, $"{where} {row.Name}: no property for column {c.Name}");
            var expected = ClrOf(c.SystemTypeName!);
            var actual = Nullable.GetUnderlyingType(p!.PropertyType) ?? p.PropertyType;
            Assert.True(expected == actual, $"{where} {row.Name}.{c.Name}: column {c.SystemTypeName}, property {p.PropertyType.Name}");
        }
    }

    [Fact]
    public async Task The_linkage_rows_map_on_each_portal_database()
    {
        var databases = await DatabasesAsync();
        if (MainConnection is not null) Assert.Contains(databases, d => d.System == PortalSystem.Main);
        foreach (var (system, db, prefix) in databases)
        {
            var where = system.ToString();
            var consultancy = system == PortalSystem.Consultancy;
            foreach (var (sql, row) in new (string, Type)[]
                     {
                         (LinkageSql.UserSql, typeof(LinkageSql.UserRow)),
                         (LinkageSql.MembersSql, typeof(LinkageSql.UserRow)),
                         (LinkageSql.TreeSql, typeof(LinkageSql.UserRow)),
                         (LinkageSql.SearchUsersSql, typeof(LinkageSql.UserRow)),
                         (LinkageSql.SearchMsmesSql, typeof(LinkageSql.MsmeRow)),
                         (LinkageSql.MsmeSql, typeof(LinkageSql.MsmeRow)),
                         (LinkageSql.PersonCasesSql(consultancy), typeof(LinkageSql.CaseRow)),
                         (LinkageSql.OrganisationCasesSql, typeof(LinkageSql.CaseRow)),
                         (LinkageSql.OrganisationCaseSearchSql, typeof(LinkageSql.CaseRow)),
                         (LinkageSql.MsmeCasesSql, typeof(LinkageSql.CaseRow)),
                         (LinkageSql.OpenCountsSql(consultancy), typeof(LinkageSql.CountRow)),
                         (LinkageSql.AllottedRowsSql(consultancy), typeof(LinkageSql.CountRow)),
                         (LoginUserScope.EveryoneSql, typeof(LoginUserScope.LoginRow)),
                         (Zed.Portal.Features.Staff.PasswordReset.StaffPasswordResetAdminController.TargetSql, typeof(LoginUserScope.LoginRow)),
                         (LinkageSql.NamesSql, typeof(LinkageSql.NameRow)),
                         (LinkageSql.AreasSql, typeof(LinkageSql.AreaRow)),
                         (LinkageSql.TreeAreasSql, typeof(LinkageSql.AreaRow)),
                         (ZedDatabaseNames.Map(LinkageSql.RatingSql, prefix), typeof(LinkageSql.RatingRow)),
                     })
                await AssertColumnsMapAsync(db, sql, row, where);
            if (system == PortalSystem.Main) await AssertColumnsMapAsync(db, LinkageSql.BronzeSql, typeof(LinkageSql.AllowRow), where);
            if (consultancy) await AssertColumnsMapAsync(db, LinkageSql.MsmeCoConsultantsSql, typeof(LinkageSql.CoConsultantRow), where);
            // 2026-12-10 (agency panel redesign): the Workload strip and "All states".
            await AssertColumnsMapAsync(db, consultancy ? LinkageSql.AllottedFromLinesSql : LinkageSql.AllottedFromTableSql, typeof(LinkageSql.CountRow), where);
            await AssertColumnsMapAsync(db, LinkageSql.StateNamesSql, typeof(LinkageSql.ValueRow), where);
            if (!consultancy) await AssertColumnsMapAsync(db, LinkageSql.LapsesSql, typeof(LinkageSql.CountRow), where);

            // The statements run for real logins and units of this database.
            var orgs = (await db.QuerySqlAsync<IdRow>("SELECT TOP (3) LTRIM(RTRIM(UserId)) AS Id FROM dbo.Users WHERE RoleId = 2 ORDER BY Id DESC;")).Select(r => r.Id!).ToList();
            var people = (await db.QuerySqlAsync<IdRow>("SELECT TOP (3) LTRIM(RTRIM(UserId)) AS Id FROM dbo.Users WHERE RoleId IN (3, 33) ORDER BY Id DESC;")).Select(r => r.Id!).ToList();
            var units = (await db.QuerySqlAsync<IdRow>("SELECT TOP (3) LTRIM(RTRIM(ZedId)) AS Id FROM dbo.MsmeCertifications WHERE CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;")).Select(r => r.Id!).ToList();
            foreach (var id in orgs.Concat(people))
            {
                await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.UserSql, new { UserId = id });
                await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.MembersSql, new { UserId = id });
                await db.QuerySqlAsync<LinkageSql.CaseRow>(LinkageSql.PersonCasesSql(consultancy), new { UserId = id, Final });
                await db.QuerySqlAsync<LinkageSql.CaseRow>(LinkageSql.OrganisationCasesSql, new { UserId = id, Final });
                await db.QuerySqlAsync<LinkageSql.CaseRow>(LinkageSql.OrganisationCaseSearchSql, new { UserId = id, Final, Like = LinkageSql.Like("ZED"), Text = "ZED" });
                await db.QuerySqlAsync<LinkageSql.CountRow>(consultancy ? LinkageSql.AllottedFromLinesSql : LinkageSql.AllottedFromTableSql,
                    new { UserId = id, From = new DateTime(2026, 1, 1) });
                if (!consultancy) await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.LapsesSql, new { UserId = id });
            }
            await db.QuerySqlAsync<LinkageSql.ValueRow>(LinkageSql.StateNamesSql);
            await db.QuerySqlAsync<LinkageSql.AreaRow>(LinkageSql.AreasSql, new { Ids = orgs.Concat(people).DefaultIfEmpty("NONE").ToArray() });
            await db.QuerySqlAsync<LinkageSql.NameRow>(LinkageSql.NamesSql, new { Ids = orgs.Concat(people).DefaultIfEmpty("NONE").ToArray() });
            foreach (var zedId in units)
            {
                await db.QuerySqlAsync<LinkageSql.MsmeRow>(LinkageSql.MsmeSql, new { ZedId = zedId });
                await db.QuerySqlAsync<LinkageSql.CaseRow>(LinkageSql.MsmeCasesSql, new { ZedId = zedId });
                if (consultancy) await db.QuerySqlAsync<LinkageSql.CoConsultantRow>(LinkageSql.MsmeCoConsultantsSql, new { ZedId = zedId });
            }
            await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.OpenCountsSql(consultancy), new { Final });
            // 2026-12-24: the duplicate check runs on this portal's Users too (nobody has this address).
            Assert.Null(await StaffContacts.TakenAsync(db, Zed.Core.Security.UserRole.Agency, "nobody@nowhere.invalid", "0000000001", null, NullLogger.Instance, default));
            Assert.Null(await StaffContacts.TakenAsync(db, Zed.Core.Security.UserRole.DesktopAssessor, "nobody@nowhere.invalid", null, "ZEDX", NullLogger.Instance, default));
            // 2026-12-24: a one-sector login's counts: both sectors together never exceed everyone's.
            var all = (await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.OpenCountsSql(consultancy), new { Final })).Sum(r => r.Cases);
            var parts = 0;
            foreach (var sector in new[] { "Manufacturing", "Services" })
            {
                var p = new Dapper.DynamicParameters(UserLevelCounts.Parameters(null, LoginScope.None with { Sector = sector }));
                p.Add("Final", Final);
                parts += (await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.OpenCountsSql(consultancy, scoped: true), p)).Sum(r => r.Cases);
            }
            Assert.True(parts >= all, $"{parts} of {all}"); // a unit without a sector is in both
            foreach (var id in orgs)
                await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.AllottedRowsSql(consultancy), new { UserId = id, From = new DateTime(2026, 1, 1) });
            await db.QuerySqlAsync<LinkageSql.AreaRow>(LinkageSql.TreeAreasSql);
            await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.SearchUsersSql, new { Like = LinkageSql.Like("ZED"), Text = "ZED" });
            await db.QuerySqlAsync<LinkageSql.MsmeRow>(LinkageSql.SearchMsmesSql, new { Like = LinkageSql.Like("ZED"), Text = "ZED" });
            await db.QuerySqlAsync<LinkageSql.RatingRow>(ZedDatabaseNames.Map(LinkageSql.RatingSql, prefix), new { System = "Main", UserId = people.FirstOrDefault() ?? "NONE" });
        }
    }

    private static StaffLinkageController Controller(SqlExecutor db, PortalSystem system) =>
        new(db, new PortalHost(system), new Zed.Core.Content.SqlContentBlockStore(db, new PortalHost(system),
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), NullLogger<Zed.Core.Content.SqlContentBlockStore>.Instance),
            NullLogger<StaffLinkageController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    [Fact]
    public async Task The_endpoints_answer_on_each_portal_database()
    {
        foreach (var (system, db, _) in await DatabasesAsync())
        {
            var controller = Controller(db, system);
            var tree = await controller.Tree(default);
            Assert.All(tree.Organisations, o => Assert.False(string.IsNullOrWhiteSpace(o.Name)));

            var search = await controller.Search("ZED", default);
            Assert.False(search.TooShort);

            var org = tree.Organisations.FirstOrDefault();
            if (org is not null)
            {
                var view = (await controller.UserOf(org.Id, default)).Value!;
                Assert.Equal("organisation", view.Kind);
                Assert.Equal(view.OpenCases, view.ByStatus.Sum(s => s.Cases));
                // 2026-12-22: each status with at most 5 of its newest cases, all in that status.
                Assert.All(view.ByStatus, s => Assert.Equal(Math.Min(StaffLinkageController.StatusCasesShown, s.Cases), s.Latest!.Count));
                Assert.All(view.ByStatus, s => Assert.All(s.Latest!, c => Assert.Equal(s.Status, c.Status)));
                var found = (await controller.OrganisationCases(org.Id, "ZED", default)).Value!;
                Assert.False(found.TooShort);
                Assert.True(found.Cases.Count <= StaffLinkageController.CaseSearchShown);
                Assert.All(found.Cases, c => Assert.True(c.Open));
                Assert.All(view.Members, m => Assert.Contains(tree.Organisations.Single(o => o.Id == org.Id).Members, x => x.Id == m.Id));
            }
            var person = tree.Organisations.SelectMany(o => o.Members).Concat(tree.Unlinked).FirstOrDefault();
            if (person is not null)
            {
                var view = (await controller.UserOf(person.Id, default)).Value!;
                Assert.Equal("person", view.Kind);
                Assert.All(view.Cases, c => Assert.True(c.Open));
                Assert.All(view.Cases, c => Assert.Contains(c.People, p => string.Equals(p.Id, person.Id, StringComparison.OrdinalIgnoreCase)));
            }
            var unit = (await db.QuerySqlAsync<IdRow>("SELECT TOP (1) LTRIM(RTRIM(C.ZedId)) AS Id FROM dbo.MsmeCertifications C INNER JOIN dbo.Msme M ON M.ZedId = C.ZedId WHERE CHARINDEX('_', C.ZedId) = 0 ORDER BY C.Id DESC;"))
                .FirstOrDefault()?.Id;
            if (unit is not null)
            {
                var view = (await controller.Msme(unit, default)).Value!;
                Assert.NotEmpty(view.Cases);
            }
            Assert.IsType<NotFoundResult>((await controller.UserOf("NOSUCHUSER9", default)).Result);
        }
    }
}
