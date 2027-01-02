using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Core.Security;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (the user on rules 103 / 110, migration 0326) on a real main database (ZED_TEST_SQL), rolled back: a blocked unit keeps every
/// dashboard number, cannot sign in, is left out of the surveillance schedule and comes back as it was.
/// </summary>
public sealed class UnitBlocksDbTests
{
    private const string Old = "ZEDM326OLD", New = "ZEDM326NEW";
    private static string prefix = "";

    private static string Map(string sql) => sql.Replace("ZEDCS_V2_LIVE.dbo.", prefix + "ZEDCS_V2_LIVE.dbo.");

    private static async Task<SqlConnection?> OpenAsync()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var name = new SqlConnectionStringBuilder(cs).InitialCatalog;
        if (!name.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return null;
        prefix = name[..^"ZEDCS_V2_LIVE".Length];
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int?>("SELECT COL_LENGTH('dbo.Msme', 'BlockedOn')") is not null) return conn;
        await conn.DisposeAsync();
        return null;
    }

    private const string Seed = """
        INSERT dbo.Msme (ZedId, PUnitName, PStateId, PStateName, PAddress, CreatedDate, EmailId) VALUES (@Old, 'Old unit', 9, 'UTTAR PRADESH', 'Plot 1', '2024-01-05', 'a@example.com'), (@New, 'New unit', 9, 'UTTAR PRADESH', 'Plot 2', '2026-11-05', 'a@example.com');
        INSERT dbo.MsmeBasicInformation (ZedId, UdyogAadharNo, EnterpriseName) VALUES (@Old, 'UDYAM-UP-00-0000326', 'Test'), (@New, 'UDYAM-UP-00-0000326', 'Test');
        INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, CertificationStatusDate, CertificationPhase, DaCertificateNo, QrCodeSeqNo) VALUES (@Old, 'Bronze', 6, 0, DATEADD(MONTH, -20, GETDATE()), 'ACTIVE', 'T326', 'PT326');
        INSERT dbo.Users (UserId, UserName, RoleId, Password, IsActive) VALUES (@Old, 'Old unit', 5, 'test-hash', 1);
        """;

    private static object Block(string reason, string? to) => new { ZedId = Old, Reason = reason, Remarks = "Shifted", NewZedId = to, UserId = "SUPER1", RoleId = 10, History = "Shifted" };

    private static async Task<string> CountsAsync(SqlConnection conn, IDbTransaction tx)
    {
        var all = new List<string>();
        using var r = await conn.QueryMultipleAsync("dbo.SP_DASHBOARD_COUNTS_BY_FILTERS", new { RoleId = "10", UserId = "SUPER1" }, tx, commandType: CommandType.StoredProcedure);
        while (!r.IsConsumed) all.AddRange((await r.ReadAsync()).Select(x => string.Join("|", ((IDictionary<string, object?>)x).Select(c => c.Key + "=" + c.Value))));
        return string.Join("\n", all);
    }

    [Fact]
    public async Task A_blocked_unit_keeps_the_numbers_and_comes_back()
    {
        if (await OpenAsync() is not { } conn) return;
        await using var _ = conn;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync(Seed, new { Old, New }, tx);
        var counts = await CountsAsync(conn, tx);
        Assert.NotEmpty(counts);
        var ids = new { Ids = new[] { Old, New } };
        Assert.Equal([Old], await conn.QueryAsync<string>(UnitBlocks.KeptSql, ids, tx));
        var found = await conn.QuerySingleAsync<UnitBlocks.NewUnitRow>(UnitBlocks.NewUnitSql, new { ZedId = Old, NewZedId = New }, tx);
        Assert.Equal((New, "New unit", true, false), (found.ZedId, found.UnitName, found.SameEnterprise, found.Blocked));
        var login = new { UserId = Old, Password = "test-hash" };
        Assert.Empty(await conn.QueryAsync<UnitLoginBlocks.Row>(Map(UnitLoginBlocks.Sql), login, tx));

        await conn.ExecuteAsync(UnitBlocks.BlockSql, Block("SHIFTED", New), tx);

        Assert.Equal(counts, await CountsAsync(conn, tx));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users WHERE UserId = @Old AND IsActive = 1", new { Old }, tx));
        var block = Assert.Single(await conn.QueryAsync<UnitBlocks.BlockRow>(Map(UnitBlocks.BlocksSql), ids, tx));
        Assert.Equal((Old, "SHIFTED", New, "SUPER1"), (block.ZedId, block.BlockReason, block.ShiftedToZedId, block.BlockedBy));
        Assert.Contains(Old, await conn.QueryAsync<string>(UnitBlocks.AllBlockedSql, null, tx));
        Assert.Contains(New, UnitLoginBlocks.Message("SHIFTED", Assert.Single(await conn.QueryAsync<UnitLoginBlocks.Row>(Map(UnitLoginBlocks.Sql), login, tx)).ShiftedToZedId));
        Assert.NotNull(await conn.ExecuteScalarAsync<DateTime?>(VerifyController.ShiftedSql, new { Unit = Old }, tx));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @New AND Descrip LIKE '%old location%'", new { New }, tx));

        await conn.ExecuteAsync(UnitBlocks.UnblockSql, new { ZedId = Old, Remarks = "By mistake", UserId = "SUPER1", RoleId = 10 }, tx);
        Assert.Equal(counts, await CountsAsync(conn, tx));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users WHERE UserId = @Old AND IsActive = 1", new { Old }, tx));
        Assert.Empty(await conn.QueryAsync<UnitBlocks.BlockRow>(Map(UnitBlocks.BlocksSql), ids, tx));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_surveillance_schedule_leaves_a_blocked_unit_out(bool blocked)
    {
        if (await OpenAsync() is not { } conn) return;
        await using var _ = conn;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync(Seed, new { Old, New }, tx);
        if (blocked) await conn.ExecuteAsync(UnitBlocks.BlockSql, Block("CLOSED", null), tx);
        // The level's schedule runs (a level not started yet plans nothing).
        await conn.ExecuteAsync("UPDATE dbo.SectionTypes SET SurveillanceScheduleFrom = '2020-01-01', SurveillanceEnabled = 1 WHERE SectionType = 'Bronze'", null, tx);
        var plan = await conn.QueryAsync<(string ZedId, string Certification)>("dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE", new { Level = "Bronze", DryRun = true }, tx, commandType: CommandType.StoredProcedure);
        Assert.Equal(!blocked, plan.Any(p => p.ZedId == Old));
    }

    [Fact]
    public async Task A_second_block_and_an_unblock_without_a_block_are_refused()
    {
        if (await OpenAsync() is not { } conn) return;
        await using var _ = conn;
        var twice = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(UnitBlocks.BlockSql, Block("CLOSED", null)));
        var none = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(UnitBlocks.UnblockSql, new { ZedId = Old, Remarks = "x", UserId = "SUPER1", RoleId = 10 }));
        Assert.True(UnitBlocks.IsOwnMessage(twice) && UnitBlocks.IsOwnMessage(none));
    }
}
