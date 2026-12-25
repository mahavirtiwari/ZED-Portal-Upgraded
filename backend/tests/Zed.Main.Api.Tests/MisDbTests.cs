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
            var r = await MisMeasures.ReadAsync(d => dbs[d], MisMeasures.All, year.From, year.To, NullLogger.Instance, default,
                (_, _, _, _) => Task.FromResult<IReadOnlyList<MisCount>?>([]));
            Assert.Empty(r.Unavailable);
            Assert.Equal(MisMeasures.All.Count, r.Counts.Count);
            Assert.All(r.Counts.Values.SelectMany(v => v), c => Assert.True(c.MonthStart >= year.From && c.MonthStart < year.To && c.MonthStart.Day == 1));
        }
        // Each part on its own (a failing part would only show as "unavailable" above).
        var last = new MisPeriod(MisPeriod.Year, 2025, 0);
        foreach (var m in MisMeasures.All)
            foreach (var p in m.Parts)
            {
                var totals = await dbs[p.Database].QuerySqlAsync<MisMeasures.Row>(p.Sql, new { last.From, last.To });
                // 2026-12-25: the same per unit; the certification's feedback only counts its own forms.
                var units = await dbs[p.Database].QuerySqlAsync<MisMeasures.UnitRow>(p.UnitSql, new { last.From, last.To });
                if (m.Code != "feedback-rating")
                    Assert.Equal((m.Code, totals.Sum(r => r.Value), totals.Sum(r => r.Base ?? 0)), (m.Code, units.Sum(r => r.Value), units.Sum(r => r.Base ?? 0)));
            }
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
            GreenAt = 95m, AmberAt = 70m, SortOrder = 1, IsActive = true, By = "test", Direction = MisRag.Higher,
        });
        await db.ExecuteSqlAsync(Begin + MisTargetsController.UpdateIndicatorSql + End, new
        {
            reg.IndicatorId, reg.GoalId, reg.Code, reg.Name, reg.Kind, reg.Measure, reg.Unit, reg.TargetScope, reg.OwnerId, reg.GreenAt, reg.AmberAt, reg.SortOrder,
            reg.IsActive, By = "test", reg.Direction,
        });
        // 2026-12-09 (0155): a lower-is-better indicator (amber above green) and the new units pass the constraints; a higher-is-better
        // one with amber above green does not.
        await db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertIndicatorSql + End, new
        {
            goal.GoalId, Code = "TEST_LOWER", Name = "Test", Kind = "System", Measure = "certificate-days", Unit = "Days", TargetScope = "National", OwnerId = (int?)null,
            GreenAt = 100m, AmberAt = 120m, SortOrder = 1, IsActive = true, By = "test", Direction = MisRag.Lower,
        });
        foreach (var unit in new[] { "Percent", "Rating" })
            await db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertIndicatorSql + End, new
            {
                goal.GoalId, Code = "TEST_" + unit.ToUpperInvariant(), Name = "Test", Kind = "System", Measure = "feedback-rating", Unit = unit, TargetScope = "State",
                OwnerId = (int?)null, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true, By = "test", Direction = MisRag.Higher,
            });
        await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.QuerySqlAsync<MisTargetsController.IdRow>(Begin + MisTargetsController.InsertIndicatorSql + End, new
        {
            goal.GoalId, Code = "TEST_BAD", Name = "Test", Kind = "Owner", Measure = (string?)null, Unit = "Count", TargetScope = "National", OwnerId = (int?)null,
            GreenAt = 100m, AmberAt = 120m, SortOrder = 1, IsActive = true, By = "test", Direction = MisRag.Higher,
        }));
        var fy = MisPeriod.FyOf(DateTime.Today);
        await db.ExecuteSqlAsync(Begin + MisTargetsController.SaveTargetsSql(reg.IndicatorId, fy, "", MisPeriod.Month, Enumerable.Range(1, 12).Select(n => (decimal)n * 10).ToList()) + End,
            new { By = "test" });
        await db.ExecuteSqlAsync(Begin + MisTargetsController.SaveTargetsSql(reg.IndicatorId, fy, "9", MisPeriod.Year, [100.25m]) + End, new { By = "test" });
        await db.QuerySqlAsync<MisTargetsController.TargetSetRow>(MisTargetsController.TargetsSetSql);
        await db.QuerySqlAsync<MisStore.TargetRow>(MisTargetUpload.AllTargetsSql);

        // 2026-12-09: the grid's one-transaction save (a national month split, another national row removed) and the targets upload's.
        var national = defs.Indicators.Where(i => i.IsActive && i.TargetScope == MisKinds.National && defs.Goals.Any(g => g.IsActive && g.GoalId == i.GoalId)).Take(2).ToList();
        var (grid, _, problem) = MisTargetsController.GridSql(new MisTargetsController.GridRequest(fy, null, MisPeriod.Quarter,
            [new(national[0].IndicatorId, [1m, 2m, 3m, 4m]), new(national[1].IndicatorId, [])]), defs);
        Assert.Null(problem);
        await db.ExecuteSqlAsync(grid!.Replace("COMMIT;", "ROLLBACK;", StringComparison.Ordinal), new { By = "test" });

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
        var counted = await MisMeasures.ReadAsync(d => Of(cs, d), active.Where(i => i.Kind == MisKinds.System).Select(i => MisMeasures.Find(i.Measure)!)
            .Where(m => !m.Computed).ToList(), past, month, NullLogger.Instance, default);
        Assert.Empty(counted.Unavailable);
        var values = MisSnapshotter.Values(active, counted, [], new MisTargetBook(await MisStore.TargetsAsync(db, [MisPeriod.FyOf(past)], default), active), past);
        Assert.Contains(values, v => v.IndicatorId == defs.Indicators.First(i => i.Code == "CERT_AVG_DAYS").IndicatorId && v.StateCode == "" && v.Base is not null);
        Assert.Contains(values, v => v.IndicatorId == reg.IndicatorId && v.StateCode == "");
        var id = await db.QuerySqlAsync<MisStore.IdRow>(Begin + MisStore.SaveSnapshotSql(values).Replace("COMMIT; SELECT @Id AS SnapshotId;", "COMMIT; SELECT @Id AS SnapshotId;" + End),
            new { MonthStart = new DateTime(2001, 1, 1), FrozenBy = "test" });
        Assert.True(id.Single().SnapshotId > 0);
        await db.ExecuteSqlAsync(MisStore.MarkMailedSql, new { SnapshotId = -1 });
        Assert.DoesNotContain(await db.QuerySqlAsync<MisStore.SnapshotRow>(MisStore.SnapshotsSql), s => s.MonthStart.Year == 2001);
    }

    [Fact]
    public async Task The_0155_indicators_cards_and_directions_are_seeded()
    {
        if (Main is not { } cs) return;
        var db = new SqlExecutor(cs);
        var defs = await MisStore.DefinitionsAsync(db, default);
        foreach (var code in new[] { "TAT_WITHIN", "CERT_AVG_DAYS", "BRONZE_CONVERSION", "SURV_PENDING", "HH_MILESTONES", "FEEDBACK_RATING", "INC_PENDING_INR" })
            Assert.NotNull(MisMeasures.Find(defs.Indicators.Single(i => i.Code == code).Measure));
        Assert.All(defs.Indicators.Where(i => i.Measure is "nc-raised-silver" or "rejected-gold" or "expenditure"), i => Assert.Equal(MisRag.Lower, i.Direction));
        var zed = defs.Goals.Single(g => g.Code == "ZED").GoalId;
        Assert.All(defs.Indicators.Where(i => i.Code is "CERT_SILVER" or "CERT_GOLD"), i => Assert.Equal(zed, i.GoalId));
        var cards = await MisCardStore.ReadAsync(db, NullLogger.Instance, default);
        foreach (var code in new[] { "ZED_BRONZE", "HANDHOLDING", "SURVEILLANCE", "INCENTIVES", "FINANCE" })
            Assert.Contains(cards.Members, m => m.CardId == cards.List.Single(c => c.Code == code).CardId);
    }

    [Fact]
    public async Task The_0141_tables_rows_map()
    {
        if (Main is not { } cs) return;
        var db = new SqlExecutor(cs);
        var cards = await MisCardStore.ReadAsync(db, NullLogger.Instance, default);
        Assert.Contains(cards.List, c => c.Code == "ZED_SILVER" && c.HeadlineIndicatorId is not null);
        Assert.Equal(6, cards.Members.Count(m => m.CardId == cards.List.First(c => c.Code == "ZED_SILVER").CardId));
        var defs = await MisStore.DefinitionsAsync(db, default);
        foreach (var code in new[] { "ZED", "LEAN", "SAMAR", "GP", "PARTNER", "CUSTOMER" })
            Assert.Contains(defs.Goals, g => g.Code == code || g.Name.Equals(code, StringComparison.OrdinalIgnoreCase));
        Assert.All(defs.Indicators.Where(i => i.Code.StartsWith("SILVER_", StringComparison.Ordinal) || i.Code.StartsWith("GOLD_", StringComparison.Ordinal)),
            i => Assert.NotNull(MisMeasures.Find(i.Measure)));
        await db.QuerySqlAsync<MisMeetings.MeetingRow>(MisMeetings.MeetingsSql);
        await db.QuerySqlAsync<MisMeetings.ActionRow>(MisMeetings.ActionsSql);
        await db.QuerySqlAsync<MisMeetings.ActionOwnerRow>(MisMeetings.ActionOwnersSql);
        await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.LinksSql);
        await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.LinkSql, new { LinkId = 1 });
        await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.MonthLinksSql, new { MonthStart = MisPeriod.MonthStart(DateTime.Today) });
        await db.QuerySqlAsync<MisStore.NoteRow>(MisLinkController.MonthNotesSql, new { MonthStart = MisPeriod.MonthStart(DateTime.Today) });
        await db.QuerySqlAsync<EmailTemplateOverride>(MisMonthlyMail.TemplateSql, new { MisOwnerLinkMailer.TemplateKey });
        await MisUpload.EntriesAsync(db, default);
    }

    [Fact]
    public async Task The_0141_writes_pass_the_constraints()
    {
        if (Main is not { } cs) return;
        var db = new SqlExecutor(cs);
        var defs = await MisStore.DefinitionsAsync(db, default);
        var cards = await MisCardStore.ReadAsync(db, NullLogger.Instance, default);
        var free = defs.Indicators.Where(i => cards.Members.All(m => m.IndicatorId != i.IndicatorId)).Take(2).Select(i => i.IndicatorId).ToList();
        var events = defs.Indicators.First(i => i.Code == "AWARENESS_EVENTS");
        const int OwnerMark = 987654321;
        // A test owner made in the same batch (the statements write owner ids as checked literals: the mark stands for it).
        var owner = MisTargetsController.InsertOwnerSql[..MisTargetsController.InsertOwnerSql.IndexOf("SELECT", StringComparison.Ordinal)] + " DECLARE @O int = SCOPE_IDENTITY(); ";
        string WithOwner(string sql) => sql.Replace(OwnerMark.ToString(System.Globalization.CultureInfo.InvariantCulture), "@O", StringComparison.Ordinal);
        var ownerArgs = new { UserId = (string?)null, Name = "Test owner", Designation = "Officer", Email = "owner@zed.test", MobileNo = "9876543210", IsActive = true };

        // Meetings and action items: add, change (owners replaced), ATR, remove.
        var meeting = "BEGIN TRAN; " + owner
            + MisMeetings.InsertMeetingSql.Replace("SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;", "DECLARE @MeetingId int = SCOPE_IDENTITY(); ", StringComparison.Ordinal)
            + WithOwner(MisMeetings.SaveActionSql(null, [OwnerMark])) + " DECLARE @ActionId int = @Id; "
            + WithOwner(MisMeetings.SaveActionSql(1, [OwnerMark])).Replace("DECLARE @Id int = @ActionId;", "SET @Id = @ActionId;", StringComparison.Ordinal) + " "
            + MisMeetings.SaveAtrSql + " " + MisMeetings.UpdateMeetingSql + " " + MisMeetings.DeleteActionSql + " " + MisMeetings.DeleteMeetingSql + " ROLLBACK;";
        await db.ExecuteSqlAsync(meeting, new
        {
            ownerArgs.UserId, ownerArgs.Name, ownerArgs.Designation, ownerArgs.Email, ownerArgs.MobileNo, ownerArgs.IsActive, By = "test", ByName = "Test user",
            MeetingDate = DateTime.Today, Title = "Review", Attendees = "A, B", Notes = "Notes", SortOrder = 1, Agenda = "Agenda", ActionText = "Act",
            Deadline = (DateTime?)DateTime.Today, Atr = "Done", Status = MisMeetings.Closed, IndicatorId = (int?)events.IndicatorId,
        });

        // A card with two indicators, changed, removed.
        var card = "BEGIN TRAN; " + MisCardsController.SaveSql(null, free) + " DECLARE @CardId int = @Id; "
            + MisCardsController.SaveSql(1, [free[0]]).Replace("DECLARE @Id int = @CardId;", "SET @Id = @CardId;", StringComparison.Ordinal) + " "
            + MisCardsController.DeleteSql + " ROLLBACK;";
        await db.ExecuteSqlAsync(card, new { GoalId = defs.Goals[0].GoalId, Code = "TEST_CARD", Name = "Test card", HeadlineIndicatorId = free[0], SortOrder = 1, IsActive = true, By = "test" });

        // The upload's one-statement save (new, then the same rows again: updated).
        var month = MisPeriod.MonthStart(DateTime.Today);
        var rows = System.Text.Json.JsonSerializer.Serialize(new[] { new { i = events.IndicatorId, m = month.ToString("yyyy-MM-dd"), s = "", a = 12.5m, r = (string?)"Test" } });
        await db.ExecuteSqlAsync("BEGIN TRAN; " + MisUpload.ApplySql + " " + MisUpload.ApplySql + " ROLLBACK;",
            new { Rows = rows, EnteredBy = "test", EnteredByName = "Test user", OnBehalf = true });

        // The owner's link of the month, sent again, used.
        var link = "BEGIN TRAN; " + owner + MisOwnerLinks.SaveLinkSql.Replace("@OwnerId", "@O", StringComparison.Ordinal) + " "
            + MisOwnerLinks.SaveLinkSql.Replace("@OwnerId", "@O", StringComparison.Ordinal) + " " + MisOwnerLinks.MarkUsedSql + " ROLLBACK;";
        await db.QuerySqlAsync<MisTargetsController.IdRow>(link, new
        {
            ownerArgs.UserId, ownerArgs.Name, ownerArgs.Designation, ownerArgs.Email, ownerArgs.MobileNo, ownerArgs.IsActive, By = "test",
            MonthStart = month, SentBy = "test", ExpiresOn = DateTime.Now.AddDays(14), LinkId = 0,
        });
        Assert.DoesNotContain(await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.LinksSql), l => l.SentBy == "test");
    }
}
