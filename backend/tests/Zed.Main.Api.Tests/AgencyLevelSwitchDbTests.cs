using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-22 (the user: "we have blocked one agency for allocation, but I am not able to see the date of blocking … check these
/// block buttons are working or not"): Agency Level Allocation's switches on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE), each inside a transaction that is rolled back: the level's save and its History entry give the day it was
/// turned off (cleared when turned on), a block keeps its day after later edits, and the SQL round robins skip an agency whose level
/// is off.
/// </summary>
/// <remarks>With <see cref="RowMappingDbTests"/>, never at the same time: both change dbo.Users in a transaction (deadlocks).</remarks>
[Collection(nameof(AgencyLevelSwitchDbTests))]
public sealed class AgencyLevelSwitchDbTests
{
    private static async Task<SqlConnection?> OpenAsync()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        return conn;
    }

    private sealed record AgencyIdRow(string UserId);

    private static Task RecordAsync(SqlConnection conn, SqlTransaction tx, string userId, string action, string? reason, AccountChange? change) =>
        conn.ExecuteAsync(change is null ? UserBlockHistory.InsertSql : UserBlockHistory.InsertDetailsSql, new
        {
            UserId = userId, RoleId = 2, Action = action, Reason = reason, ActionBy = "MADMINTEST", ActionByRole = 7,
            Details = change is null ? null : AccountChanges.ToJson([change]),
        }, tx);

    [Fact]
    public async Task A_level_turned_off_has_todays_date_until_it_is_turned_on_and_a_block_keeps_its_day()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        var agency = (await conn.QueryAsync<AgencyIdRow>("SELECT TOP (1) LTRIM(RTRIM(UserId)) AS UserId FROM dbo.Users WHERE RoleId = 2 ORDER BY Id;", transaction: tx))
            .FirstOrDefault()?.UserId;
        if (agency is null) return;
        var gold = AgencyLevels.Find("Gold")!;

        async Task<DateTime?> GoldOffOnAsync() =>
            AgencyLevels.OffDates(await conn.QueryAsync<AgencyLevels.SwitchRow>(AgencyLevels.OffDatesSql, transaction: tx), AgencyLevels.All)
                .GetValueOrDefault(agency) is { } map && map.TryGetValue("Gold", out var on) ? on : null;

        // Off: the level's columns, then its History entry (as StaffAgenciesController.LevelAssessments).
        await conn.ExecuteAsync(AgencyLevels.SaveSql(gold), new { Allow = false, Reason = "Audit pending", UserId = agency }, tx);
        await RecordAsync(conn, tx, agency, UserBlockHistory.Edited, "Audit pending", new AccountChange("levels", Removed: [gold.Name]));
        var row = (await conn.QueryAsync<AgencyLevels.Row>(AgencyLevels.ListSql, transaction: tx)).Single(r => r.UserId!.Trim() == agency);
        Assert.Equal((false, "Audit pending"), (row.AllowGoldAssessments, row.ReasonForBlockGold));
        Assert.Equal(DateTime.Today, (await GoldOffOnAsync())?.Date);

        // On again: cleared.
        await conn.ExecuteAsync(AgencyLevels.SaveSql(gold), new { Allow = true, Reason = (string?)null, UserId = agency }, tx);
        await RecordAsync(conn, tx, agency, UserBlockHistory.Edited, null, new AccountChange("levels", Added: [gold.Name]));
        row = (await conn.QueryAsync<AgencyLevels.Row>(AgencyLevels.ListSql, transaction: tx)).Single(r => r.UserId!.Trim() == agency);
        Assert.Equal((true, (string?)null), (row.AllowGoldAssessments, row.ReasonForBlockGold));
        Assert.Null(await GoldOffOnAsync());

        // A block, then an edit (a level switched): the block and its day are still read (before, only a block as the latest entry).
        await RecordAsync(conn, tx, agency, UserBlockHistory.Blocked, "Audit", null);
        await RecordAsync(conn, tx, agency, UserBlockHistory.Edited, "x", new AccountChange("levels", Removed: [gold.Name]));
        var block = (await conn.QueryAsync<UserBlockHistory.LatestRow>(UserBlockHistory.LatestBlocksSql, transaction: tx)).Single(r => r.UserId!.Trim() == agency);
        Assert.Equal(("Audit", DateTime.Today), (block.Reason, block.ActionDate!.Value.Date));
        await RecordAsync(conn, tx, agency, UserBlockHistory.Unblocked, "Done", null);
        Assert.DoesNotContain(await conn.QueryAsync<UserBlockHistory.LatestRow>(UserBlockHistory.LatestBlocksSql, transaction: tx), r => r.UserId!.Trim() == agency);
        tx.Rollback();
    }

    private sealed record CaseRow(string ZedId);

    /// <summary>
    /// The unit's level allotted by SP_V4_AUTO_ALLOT_AGENCY (the final submit's round robin), for a case set back to "waiting for an
    /// agency"; null when no agency was allotted.
    /// </summary>
    private static async Task<string?> AutoAllotAsync(SqlConnection conn, SqlTransaction tx, string zedId, string level, string procedure = "dbo.SP_V4_AUTO_ALLOT_AGENCY")
    {
        await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CertificationStatus = 2, CertificationBodyUserId = NULL, NcCount = 0 WHERE ZedId = @ZedId AND Certification = @Level;",
            new { ZedId = zedId, Level = level }, tx);
        await conn.ExecuteAsync(procedure, new { ZedId = zedId, CertificationType = level }, tx, commandType: System.Data.CommandType.StoredProcedure);
        return (await conn.QuerySingleAsync<string?>("SELECT TOP (1) CertificationBodyUserId FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level;",
            new { ZedId = zedId, Level = level }, tx))?.Trim();
    }

    /// <summary>Bronze through the legacy procedure (its column AllowBronzeAssessments), the other levels through their own columns.</summary>
    private static Task TurnAsync(SqlConnection conn, SqlTransaction tx, string agency, string level, bool allow) =>
        AgencyLevels.Find(level)!.Column is null
            ? conn.ExecuteAsync("dbo.SP_BLOCK_UNBLOCK_BRONZE_AGENCY", new { AllowBronzeAssessments = allow, UserId = agency, ReasonForBlock = allow ? "" : "Test" }, tx,
                commandType: System.Data.CommandType.StoredProcedure)
            : conn.ExecuteAsync(AgencyLevels.SaveSql(AgencyLevels.Find(level)!), new { Allow = allow, Reason = allow ? null : "Test", UserId = agency }, tx);

    [Theory]
    [InlineData("Bronze")]
    [InlineData("Silver")]
    [InlineData("Gold")]
    public async Task The_round_robin_skips_an_agency_whose_level_is_off_and_takes_it_again_when_on(string level)
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        // The Admin's "no purchase order, no allotment" rule off, so the PO does not decide here.
        await conn.ExecuteAsync("DELETE FROM dbo.V4Settings WHERE SettingKey = 'Expenditure.PoRequired.Main'; " +
            "INSERT INTO dbo.V4Settings (SettingKey, SettingValue, UpdatedBy) VALUES ('Expenditure.PoRequired.Main', 'false', 'TEST');", transaction: tx);
        // A case of the level some agency may take now.
        var zedId = (await conn.QueryAsync<CaseRow>(
            "SELECT TOP (1) C.ZedId FROM dbo.MsmeCertifications C WHERE C.Certification = @Level AND CHARINDEX('_', C.ZedId) = 0 " +
            "AND EXISTS (SELECT 1 FROM dbo.Users U WHERE U.RoleId = 2 AND U.IsActive = 1 AND dbo.FN_V4_AGENCY_ELIGIBLE(U.UserId, C.ZedId, @Level) = 1) ORDER BY C.Id DESC;",
            new { Level = level }, tx)).FirstOrDefault()?.ZedId;
        if (zedId is null) return;   // no such case on this database

        // Every agency allowed: someone is allotted. Its level off: never that agency again; every agency off: nobody.
        foreach (var id in await conn.QueryAsync<string>("SELECT UserId FROM dbo.Users WHERE RoleId = 2;", transaction: tx))
            await TurnAsync(conn, tx, id, level, allow: true);
        var first = await AutoAllotAsync(conn, tx, zedId, level);
        Assert.NotNull(first);
        await TurnAsync(conn, tx, first, level, allow: false);
        for (var i = 0; i < 3; i++) Assert.NotEqual(first, await AutoAllotAsync(conn, tx, zedId, level));
        foreach (var id in await conn.QueryAsync<string>("SELECT UserId FROM dbo.Users WHERE RoleId = 2;", transaction: tx))
            await TurnAsync(conn, tx, id, level, allow: false);
        Assert.Null(await AutoAllotAsync(conn, tx, zedId, level));
        // The legacy procedures of the final submit too (Bronze; Silver and Gold).
        Assert.Null(await AutoAllotAsync(conn, tx, zedId, level,
            level == "Bronze" ? "dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN" : "dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD"));
        // The assessors' chain (FN_V4_AGENCY_COVERS) stops at the agency too.
        Assert.False(await conn.ExecuteScalarAsync<bool>("SELECT dbo.FN_V4_AGENCY_COVERS(@Agency, @ZedId, @Level);", new { Agency = first, ZedId = zedId, Level = level }, tx));

        // Back on: allotted again.
        await TurnAsync(conn, tx, first, level, allow: true);
        Assert.Equal(first, await AutoAllotAsync(conn, tx, zedId, level));
        tx.Rollback();
    }
}
