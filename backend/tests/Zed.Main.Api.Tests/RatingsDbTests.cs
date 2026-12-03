using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Core.Http;
using Zed.Portal.Features.Ratings;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): every query of the module read on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE with 0128 and 0130 applied) into its record, the measure queries on the three databases, the writes
/// (inside a transaction that is rolled back) and the SQL round robins' functions against the C# rules.
/// </summary>
public sealed class RatingsDbTests
{
    private static string? Cs => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    /// <summary>The three-part names with the test set's prefix, as the host's Database:Prefix does.</summary>
    private static string Prefixed(string sql, string catalog)
    {
        var prefix = catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? catalog[..^"ZEDCS_V2_LIVE".Length] : "";
        if (prefix.Length == 0) return sql;
        foreach (var name in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT", "ZED_SURVEILLANCE" })
            sql = sql.Replace(name + ".dbo.", prefix + name + ".dbo.", StringComparison.Ordinal);
        return sql;
    }

    private static string Other(string cs, string database)
    {
        var b = new SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog[..^"ZEDCS_V2_LIVE".Length] + database;
        return b.ConnectionString;
    }

    private static async Task<SqlConnection?> OpenAsync()
    {
        if (Cs is not { } cs) return null;
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.RatingScores', N'U') IS NULL THEN 0 ELSE 1 END;") != 1)
        {
            await conn.DisposeAsync();
            return null;
        }
        return conn;
    }

    [Fact]
    public async Task The_queries_map_on_the_three_databases()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        var catalog = conn.Database;
        var month = RatingMath.MonthOf(DateTime.Now);
        var range = new { From = month.AddMonths(-24), To = month.AddMonths(1) };

        await conn.QueryAsync<RatingWeightRow>(Prefixed(RatingStore.WeightsSql, catalog));
        await conn.QueryAsync<RatingMeasureRow>(Prefixed(RatingStore.MeasuresSql, catalog));
        await conn.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.MonthSql, catalog), new { Month = month });
        await conn.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.EntitySql, catalog), new { Type = "Assessor", System = "Main", EntityId = "X", From = month.AddMonths(-11) });
        await conn.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.TeamMonthSql, catalog), new { Month = month, Types = new[] { "Assessor", "Consultant" } });
        await conn.QueryAsync<RatingSupervisorRow>(Prefixed(RatingStore.SupervisorMonthSql, catalog), new { Month = month });
        await conn.QueryAsync<RatingSupervisorRow>(Prefixed(RatingStore.SupervisorEntitySql, catalog), new { Type = "Assessor", System = "Main", EntityId = "X", From = month });
        await conn.QueryAsync<RatingStore.FeedbackRow>(Prefixed(RatingStore.FeedbackSql, catalog), range);
        await conn.QueryAsync<RatingStore.FeedbackCommentRow>(Prefixed(RatingStore.FeedbackCommentsSql, catalog), new { Kind = "Assessor", System = "Main", UserId = "X", From = range.From });
        await conn.QueryAsync<RatingStore.ComplaintRow>(Prefixed(RatingStore.ComplaintsSql, catalog), range);
        await conn.QueryAsync<RatingStore.TicketRow>(Prefixed(RatingStore.TicketSql, catalog), new { Id = -1 });
        await conn.QueryAsync<RatingStore.TicketSubjectRow>(Prefixed(RatingStore.TicketSubjectsSql, catalog), new { ZedId = "X" });
        await conn.QueryAsync<string>(Prefixed(RatingAllotment.ModeSql, catalog), new { Key = "Ratings.Allot.assessment" });
        await conn.QueryAsync<RatingAllotment.LastRow>(Prefixed(RatingAllotment.LastSql, catalog), new { Type = "AssessmentAgency", System = "Main" });
        await conn.QueryAsync<RatingsController.KindRow>(RatingsController.OfficerSql, new { UserId = "X" });

        var mainUsers = (await conn.QueryAsync<RatingEngine.UserRow>(RatingEngine.MainUsersSql)).ToList();
        var mainOps = (await conn.QueryAsync<RatingEngine.OperationAdminRow>(RatingEngine.OperationAdminsSql)).ToList();
        Assert.NotEmpty(RatingEngine.Classify(PortalSystem.Main, mainUsers, mainOps));
        await conn.QueryAsync<RatingEngine.CountRow>(RatingEngine.CountsSql(PortalSystem.Main), range);
        await conn.QueryAsync<RatingEngine.CountRow>(RatingEngine.IncentiveCountsSql, range);
        if (mainUsers.FirstOrDefault(u => u.RoleId == 2) is { } agency)
            await conn.QueryAsync<RatingEngine.UserRow>(RatingsController.TeamSql, new { UserId = agency.UserId });

        foreach (var (db, system) in new[] { ("ZED_CONSULTANT", PortalSystem.Consultancy), ("ZED_SURVEILLANCE", PortalSystem.Surveillance) })
        {
            await using var other = new SqlConnection(Other(Cs!, db));
            await other.OpenAsync();
            var users = await other.QueryAsync<RatingEngine.UserRow>(RatingEngine.OtherUsersSql);
            var ops = await other.QueryAsync<RatingEngine.OperationAdminRow>(RatingEngine.OperationAdminsSql);
            _ = RatingEngine.Classify(system, users, ops).ToList();
            await other.QueryAsync<RatingEngine.CountRow>(RatingEngine.CountsSql(system), range);
            await other.QueryAsync<RatingEngine.UserRow>(RatingsController.TeamSql, new { UserId = "X" });
            // The card and "Rate my team" of these hosts read main's tables from their own connection.
            await other.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.EntitySql, catalog), new { Type = "Consultant", System = "Consultancy", EntityId = "X", From = month });
        }
    }

    [Fact]
    public async Task The_writes_keep_one_row_per_month_and_never_touch_a_frozen_month()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        var catalog = conn.Database;
        await using var tx = conn.BeginTransaction();
        var month = RatingMath.MonthOf(DateTime.Now);
        var last = month.AddMonths(-1);
        object Row(DateTime m, decimal? overall, string measures) => new
        {
            RatingMonth = m, EntityType = "AssessmentAgency", EntitySystem = "Main", EntityId = "ZZRATETEST1", EntityName = "Rating test", SupervisorId = (string?)null,
            StateName = "UTTAR PRADESH", Overall = overall, FeedbackScore = (decimal?)4.5m, FeedbackCount = 2, PerformanceScore = (decimal?)3m, SupervisorScore = (decimal?)null,
            Measures = measures,
        };
        var json = RatingStore.MeasuresJson([new MeasureResult("tat", 3m, 40, true, 3, 5)]);
        await conn.ExecuteAsync(Prefixed(RatingStore.UpsertSql, catalog), Row(last, 3.5m, json), tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.UpsertSql, catalog), Row(month, 3.5m, json), tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.UpsertSql, catalog), Row(month, 3.9m, json), tx);   // replaces the open month
        var rows = (await conn.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.EntitySql, catalog),
            new { Type = "AssessmentAgency", System = "Main", EntityId = "ZZRATETEST1", From = last }, tx)).ToList();
        Assert.Equal([(last, 3.5m), (month, 3.9m)], rows.Select(r => (r.RatingMonth, r.Overall!.Value)).ToList());
        Assert.Equal("tat", Assert.Single(RatingStore.ParseMeasures(rows[1].Measures)).Key);

        // Zed.Jobs: the months before this one are frozen; then the engine's write and a recombination leave them as they are.
        await conn.ExecuteAsync(RatingsSweepService.FreezeProcedure, transaction: tx, commandType: System.Data.CommandType.StoredProcedure);
        await conn.ExecuteAsync(Prefixed(RatingStore.UpsertSql, catalog), Row(last, 1m, json), tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.RecombineSql, catalog), new { rows[0].Id, Overall = 1m, PerformanceScore = 1m, SupervisorScore = (decimal?)1m, Measures = json }, tx);
        rows = (await conn.QueryAsync<RatingScoreRow>(Prefixed(RatingStore.EntitySql, catalog),
            new { Type = "AssessmentAgency", System = "Main", EntityId = "ZZRATETEST1", From = last }, tx)).ToList();
        Assert.Equal([(3.5m, true), (3.9m, false)], rows.Select(r => (r.Overall!.Value, r.Frozen)).ToList());

        // A supervisor's stars: one row per entity and month (the last save wins).
        object Stars(int s, string? c) => new
        {
            RatingMonth = month, EntityType = "AssessmentAgency", EntitySystem = "Main", EntityId = "ZZRATETEST1", Stars = (byte)s, Comment = c, RatedBy = "ADMIN1", RatedByName = "Admin",
        };
        await conn.ExecuteAsync(Prefixed(RatingStore.SaveSupervisorSql, catalog), Stars(3, "ok"), tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.SaveSupervisorSql, catalog), Stars(5, "Very good"), tx);
        var stars = Assert.Single(await conn.QueryAsync<RatingSupervisorRow>(Prefixed(RatingStore.SupervisorEntitySql, catalog),
            new { Type = "AssessmentAgency", System = "Main", EntityId = "ZZRATETEST1", From = month }, tx));
        Assert.Equal((5, "Very good"), ((int)stars.Stars, stars.Comment));

        // The Admin's weights (the CHECK keeps 0-100).
        await conn.ExecuteAsync(Prefixed(RatingStore.SaveWeightSql, catalog), new { Type = "Assessor", Feedback = 50, Performance = 30, Supervisor = 20, UserId = "ADMIN1" }, tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.SaveMeasureSql, catalog), new { Type = "Assessor", Measure = "nc", Enabled = false, Weight = 5, UserId = "ADMIN1" }, tx);
        var weights = (await conn.QueryAsync<RatingWeightRow>(Prefixed(RatingStore.WeightsSql, catalog), transaction: tx)).Single(w => w.EntityType == "Assessor");
        Assert.Equal((50, 30, 20), (weights.FeedbackWeight, weights.PerformanceWeight, weights.SupervisorWeight));
        await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(Prefixed(RatingStore.SaveWeightSql, catalog),
            new { Type = "Assessor", Feedback = 150, Performance = 0, Supervisor = 0, UserId = "ADMIN1" }, tx));
    }

    [Fact]
    public async Task A_complaint_is_linked_and_unlinked()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        var catalog = conn.Database;
        await using var tx = conn.BeginTransaction();
        var id = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO dbo.FeedbackTickets (ZedId, Category, Subject, Message, Channel) OUTPUT INSERTED.Id VALUES ('ZZRATETEST', 'Complaint', N'S', N'M', 'Web');", transaction: tx);
        await conn.ExecuteAsync(Prefixed(RatingStore.SetAboutSql, catalog), new { Id = id, Kind = "Assessor", System = "Main", UserId = "AS1", SetBy = "ADMIN1" }, tx);
        var t = Assert.Single(await conn.QueryAsync<RatingStore.TicketRow>(Prefixed(RatingStore.TicketSql, catalog), new { Id = id }, tx));
        Assert.Equal(("Assessor", "Main", "AS1"), (t.AboutKind, t.AboutSystem, t.AboutUserId));
        var month = RatingMath.MonthOf(DateTime.Now);
        var complaints = await conn.QueryAsync<RatingStore.ComplaintRow>(Prefixed(RatingStore.ComplaintsSql, catalog),
            new { From = month.AddMinutes(-RatingEngine.IstMinutes), To = month.AddMonths(1).AddMinutes(-RatingEngine.IstMinutes) }, tx);
        Assert.Contains(complaints, c => c.AboutUserId == "AS1" && c.N >= 1);
        await conn.ExecuteAsync(Prefixed(RatingStore.SetAboutSql, catalog), new { Id = id, Kind = (string?)null, System = (string?)null, UserId = (string?)null, SetBy = (string?)null }, tx);
        Assert.Null(Assert.Single(await conn.QueryAsync<RatingStore.TicketRow>(Prefixed(RatingStore.TicketSql, catalog), new { Id = id }, tx)).AboutUserId);
    }

    [Fact]
    public async Task The_sql_round_robins_skip_as_the_csharp_rules_do()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        var catalog = conn.Database;
        await using var tx = conn.BeginTransaction();
        var last = RatingMath.MonthOf(DateTime.Now).AddMonths(-1);
        await conn.ExecuteAsync(Prefixed(RatingStore.UpsertSql, catalog), new
        {
            RatingMonth = last, EntityType = "AssessmentAgency", EntitySystem = "Main", EntityId = "ZZRATETEST2", EntityName = "Low", SupervisorId = (string?)null,
            StateName = (string?)null, Overall = (decimal?)2.5m, FeedbackScore = (decimal?)null, FeedbackCount = 0, PerformanceScore = (decimal?)2.5m,
            SupervisorScore = (decimal?)null, Measures = (string?)null,
        }, tx);
        await conn.ExecuteAsync("UPDATE dbo.RatingScores SET Frozen = 1 WHERE EntityId = 'ZZRATETEST2';", transaction: tx);
        async Task<bool> SkipAsync(string agency) => await conn.ExecuteScalarAsync<bool>(
            "SELECT dbo.FN_V4_RATING_SKIP('assessment', 'AssessmentAgency', 'Main', @Agency, 'ZEDTEST|Silver');", new { Agency = agency }, tx);
        async Task SetAsync(string? value)
        {
            await conn.ExecuteAsync("DELETE FROM dbo.V4Settings WHERE SettingKey = 'Ratings.Allot.assessment';", transaction: tx);
            if (value is not null)
                await conn.ExecuteAsync("INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Ratings.Allot.assessment', @V, 'TEST');", new { V = value }, tx);
        }

        await SetAsync(null);
        Assert.False(await SkipAsync("ZZRATETEST2"));   // off
        Assert.Equal("off", await conn.ExecuteScalarAsync<string>("SELECT dbo.FN_V4_RATING_MODE('assessment');", transaction: tx));
        await SetAsync("skip:3.00");
        Assert.True(await SkipAsync("ZZRATETEST2"));
        Assert.False(await SkipAsync("ZZNORATING"));   // no frozen rating: never skipped
        Assert.Equal(2.5m, await conn.ExecuteScalarAsync<decimal>("SELECT dbo.FN_V4_RATING_LAST('AssessmentAgency', 'Main', ' ZZRATETEST2 ');", transaction: tx));
        Assert.Equal(RatingAllotment.Note(RatingAllotMode.Parse("skip:3.00"), 2.5m, "ZZRATETEST2", "AG9"),
            await conn.ExecuteScalarAsync<string>("SELECT dbo.FN_V4_RATING_NOTE('assessment', 'AssessmentAgency', 'Main', 'ZZRATETEST2', 'AG9');", transaction: tx));
        await SetAsync("skip:2.00");
        Assert.False(await SkipAsync("ZZRATETEST2"));
        await SetAsync("weighted");
        Assert.Equal("weighted", await conn.ExecuteScalarAsync<string>("SELECT dbo.FN_V4_RATING_MODE('assessment');", transaction: tx));
        // 2.50 takes part in about half of the cases (share 50), as the C# rule (the draw itself differs: CHECKSUM there, FNV here).
        var kept = 0;
        for (var i = 0; i < 200; i++)
            if (!await conn.ExecuteScalarAsync<bool>("SELECT dbo.FN_V4_RATING_SKIP('assessment', 'AssessmentAgency', 'Main', 'ZZRATETEST2', @K);", new { K = "ZED" + i }, tx)) kept++;
        Assert.Equal(50, RatingAllotment.Share(2.5m));
        Assert.InRange(kept, 60, 140);
        await SetAsync("nonsense");
        Assert.False(await SkipAsync("ZZRATETEST2"));
    }
}
