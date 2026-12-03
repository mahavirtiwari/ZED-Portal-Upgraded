using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Mis;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (approved MIS module): on the local migrated databases (ZED_TEST_SQL = the main database's connection string, e.g.
/// ZEDV4CHK_ZEDCS_V2_LIVE; the consultancy and surveillance databases are found by the same prefix): every measure's SQL runs on its
/// database and maps, the 0129 tables' rows map to their record types, and the writes pass the constraints inside a rolled-back
/// transaction. Skipped without ZED_TEST_SQL.
/// </summary>
public sealed class MisDbTests
{
    private static string? Main => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    private static SqlExecutor Of(string main, MisDatabase d)
    {
        if (d == MisDatabase.Main) return new SqlExecutor(main);
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(main);
        var prefix = b.InitialCatalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? b.InitialCatalog[..^"ZEDCS_V2_LIVE".Length] : "";
        b.InitialCatalog = prefix + (d == MisDatabase.Consultancy ? "ZED_CONSULTANT" : "ZED_SURVEILLANCE");
        return new SqlExecutor(b.ConnectionString);
    }

    [Fact]
    public async Task Every_measure_counts_on_its_database()
    {
        if (Main is not { } cs) return;
        var dbs = Enum.GetValues<MisDatabase>().ToDictionary(d => d, d => (ISqlExecutor)Of(cs, d));
        foreach (var fy in new[] { 2024, 2025, MisPeriod.FyOf(DateTime.Today) })
        {
            var year = new MisPeriod(MisPeriod.Year, fy, 0);
            var r = await MisMeasures.ReadAsync(d => dbs[d], MisMeasures.All, year.From, year.To, NullLogger.Instance, default);
            Assert.Empty(r.Unavailable);
            Assert.Equal(MisMeasures.All.Count, r.Counts.Count);
            Assert.All(r.Counts.Values.SelectMany(v => v), c => Assert.True(c.MonthStart >= year.From && c.MonthStart < year.To && c.MonthStart.Day == 1));
        }
        // Each part on its own (a failing part would only show as "unavailable" above).
        var last = new MisPeriod(MisPeriod.Year, 2025, 0);
        foreach (var m in MisMeasures.All)
            foreach (var p in m.Parts)
                await dbs[p.Database].QuerySqlAsync<MisMeasures.Row>(p.Sql, new { last.From, last.To });
    }

    [Fact]
    public async Task The_mis_tables_rows_map()
    {
        if (Main is not { } cs) return;
        var db = new SqlExecutor(cs);
        var defs = await MisStore.DefinitionsAsync(db, default);
        Assert.Contains(defs.Goals, g => g.Code == "GROW");
        Assert.Contains(defs.Indicators, i => i.Code == "AWARENESS_EVENTS" && i.Kind == MisKinds.Owner && i.Measure is null);
        Assert.All(defs.Indicators.Where(i => i.Kind == MisKinds.System), i => Assert.NotNull(MisMeasures.Find(i.Measure)));
        var fy = MisPeriod.FyOf(DateTime.Today);
        var year = new MisPeriod(MisPeriod.Year, fy, 0);
        await MisStore.TargetsAsync(db, [fy], default);
        await db.QuerySqlAsync<MisStore.EntryRow>(MisStore.EntriesSql, new { year.From, year.To });
        await db.QuerySqlAsync<MisStore.NoteRow>(MisStore.LatestNotesSql, new { year.To });
        await db.QuerySqlAsync<MisStore.NoteRow>(MisStore.NotesSql, new { year.From, year.To });
        await db.QuerySqlAsync<MisStore.SnapshotRow>(MisStore.SnapshotsSql);
        await db.QuerySqlAsync<MisStore.SnapshotValueRow>(MisStore.SnapshotValuesSql, new { year.From, year.To });
        await db.QuerySqlAsync<MisAccess.OwnerIdRow>(MisAccess.OwnerSql, new { UserId = "ADMIN" });
        Assert.NotEmpty(await db.QuerySqlAsync<MisTargetsController.UserOption>(MisTargetsController.UsersSql));
        await db.QuerySqlAsync<MisStore.EntryRow>(MisWrites.EntrySql, new { EntryId = 1 });
        await db.QuerySqlAsync<MisStore.EntryRow>(MisWrites.IndicatorEntriesSql, new { IndicatorId = 1, year.From, year.To });
        await db.QuerySqlAsync<MisStore.NoteRow>(MisWrites.IndicatorNotesSql, new { IndicatorId = 1, year.From, year.To });
        await db.QuerySqlAsync<EmailTemplateOverride>(MisMonthlyMail.TemplateSql, new { MisMonthlyMail.TemplateKey });
        await PortalSettings.ReadAsync(db, NullLogger.Instance, default);
    }

    [Fact]
    public async Task The_writes_pass_the_constraints()
    {
        if (Main is not { } cs) return;
        var db = new SqlExecutor(cs);
        var defs = await MisStore.DefinitionsAsync(db, default);
        var goal = defs.Goals.First(g => g.Code == "GROW");
        var reg = defs.Indicators.First(i => i.Code == "REG");
        var events = defs.Indicators.First(i => i.Code == "AWARENESS_EVENTS");
        const string Begin = "BEGIN TRAN; ", End = " ROLLBACK;";

        Assert.True((await db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertGoalSql + End,
            new { Code = "TEST_GOAL", Name = "Test goal", SortOrder = 99, IsActive = true, By = "test" })).Single().Id > 0);
        await db.ExecuteSqlAsync(Begin + MisTargetsController.UpdateGoalSql + End, new { goal.GoalId, goal.Code, goal.Name, goal.SortOrder, goal.IsActive, By = "test" });
        var owner = await db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertOwnerSql + End,
            new { UserId = (string?)null, Name = "Test owner", Designation = "Officer", Email = "owner@zed.test", MobileNo = "9876543210", IsActive = true, By = "test" });
        Assert.Single(owner);
        await db.ExecuteSqlAsync(Begin + MisTargetsController.UpdateOwnerSql + End,
            new { OwnerId = 0, UserId = (string?)null, Name = "x", Designation = (string?)null, Email = (string?)null, MobileNo = (string?)null, IsActive = true, By = "test" });
        await db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertIndicatorSql + End, new
        {
            goal.GoalId, Code = "TEST_IND", Name = "Test", Kind = "Owner", Measure = (string?)null, Unit = "INR", TargetScope = "State", OwnerId = (int?)null,
            GreenAt = 95m, AmberAt = 70m, SortOrder = 1, IsActive = true, By = "test",
        });
        await db.ExecuteSqlAsync(Begin + MisTargetsController.UpdateIndicatorSql + End, new
        {
            reg.IndicatorId, reg.GoalId, reg.Code, reg.Name, reg.Kind, reg.Measure, reg.Unit, reg.TargetScope, reg.OwnerId, reg.GreenAt, reg.AmberAt, reg.SortOrder,
            reg.IsActive, By = "test",
        });
        var fy = MisPeriod.FyOf(DateTime.Today);
        await db.ExecuteSqlAsync(Begin + MisTargetsController.SaveTargetsSql(reg.IndicatorId, fy, "", MisPeriod.Month, Enumerable.Range(1, 12).Select(n => (decimal)n * 10).ToList()) + End,
            new { By = "test" });
        await db.ExecuteSqlAsync(Begin + MisTargetsController.SaveTargetsSql(reg.IndicatorId, fy, "9", MisPeriod.Year, [100.25m]) + End, new { By = "test" });

        var month = MisPeriod.MonthStart(DateTime.Today);
        await db.ExecuteSqlAsync(Begin + MisWrites.SaveEntrySql + " " + MisWrites.SaveEntrySql + End, new
        {
            events.IndicatorId, MonthStart = month, StateCode = "", Achieved = 12.5m, Remark = "Test", ProofPath = (string?)null, ProofName = (string?)null,
            EnteredBy = "test", EnteredByName = "Test user", OnBehalf = true,
        });
        await db.ExecuteSqlAsync(Begin + MisWrites.DeleteEntrySql + End, new { events.IndicatorId, MonthStart = month, StateCode = "" });
        await db.ExecuteSqlAsync(Begin + MisWrites.SaveNoteSql + " " + MisWrites.SaveNoteSql + End, new
        {
            events.IndicatorId, MonthStart = month, Note = "Slow month", Action = "Camps", EnteredBy = "test", EnteredByName = "Test user", OnBehalf = false,
        });

        // The snapshot of a past month from the real counts, then thrown away.
        var past = month.AddMonths(-1);
        var active = defs.Indicators.Where(i => i.IsActive).ToList();
        var counted = await MisMeasures.ReadAsync(d => Of(cs, d), active.Where(i => i.Kind == MisKinds.System).Select(i => MisMeasures.Find(i.Measure)!).ToList(),
            past, month, NullLogger.Instance, default);
        Assert.Empty(counted.Unavailable);
        var values = MisSnapshotter.Values(active, counted, [], new MisTargetBook(await MisStore.TargetsAsync(db, [MisPeriod.FyOf(past)], default)), past);
        Assert.Contains(values, v => v.IndicatorId == reg.IndicatorId && v.StateCode == "");
        var id = await db.QuerySqlAsync<MisStore.IdRow>(Begin + MisStore.SaveSnapshotSql(values).Replace("COMMIT; SELECT @Id AS SnapshotId;", "COMMIT; SELECT @Id AS SnapshotId;" + End),
            new { MonthStart = new DateTime(2001, 1, 1), FrozenBy = "test" });
        Assert.True(id.Single().SnapshotId > 0);
        await db.ExecuteSqlAsync(MisStore.MarkMailedSql, new { SnapshotId = -1 });
        Assert.DoesNotContain(await db.QuerySqlAsync<MisStore.SnapshotRow>(MisStore.SnapshotsSql), s => s.MonthStart.Year == 2001);
    }
}
