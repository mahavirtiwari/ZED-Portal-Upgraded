using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (the user on rule 110, migration 0325) on real databases (ZED_TEST_SQL = the main one; its consultancy and surveillance
/// siblings), rolled back: a deactivated unit comes back with every column of its three tables and its login as it was, twice over, and
/// what was archived before the migration comes back with the columns kept then.
/// </summary>
public sealed class DeactivatedUnitsDbTests
{
    private const string Zed = "ZEDM325TEST";

    private static async Task<(SqlConnection Conn, Func<string, string> Map)?> OpenAsync(string database)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var b = new SqlConnectionStringBuilder(cs);
        if (!b.InitialCatalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return null;
        var prefix = b.InitialCatalog[..^"ZEDCS_V2_LIVE".Length];
        b.InitialCatalog = prefix + database;
        var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int?>("SELECT CHARINDEX('V4 0325', OBJECT_DEFINITION(OBJECT_ID('dbo.SP_MSME_REVERT_DISABLED_PLANT')))") > 0)
            return (conn, s => new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT", "ZED_SURVEILLANCE" }.Aggregate(s, (q, d) => q.Replace(d + ".dbo.", prefix + d + ".dbo.")));
        await conn.DisposeAsync();
        return null;
    }

    private const string Whole = """
        SELECT CONCAT((SELECT * FROM dbo.Msme WHERE ZedId = @Zed FOR JSON PATH, INCLUDE_NULL_VALUES), (SELECT * FROM dbo.MsmeBasicInformation WHERE ZedId = @Zed ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES),
            (SELECT * FROM dbo.MsmeCertifications WHERE ZedId = @Zed ORDER BY Id FOR JSON PATH, INCLUDE_NULL_VALUES));
        """;

    private const string Seed = """
        INSERT dbo.Msme (ZedId, PUnitName, PStateId, PStateName, PAddress, CreatedDate) VALUES (@Zed, 'Test "unit" & Co', 9, 'UTTAR PRADESH', 'Plot 325', '2026-11-05T10:11:12.123');
        INSERT dbo.MsmeBasicInformation (ZedId, UdyogAadharNo, EnterpriseName) VALUES (@Zed, 'UDYAM-UP-00-0000325', 'Test');
        INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, EditLeaseToken) VALUES (@Zed, 'Bronze', 16, 0, NULL), (@Zed, 'Silver', 9, 2, NEWID());
        """;

    private static Task Call(SqlConnection conn, IDbTransaction tx, string proc, string why) =>
        conn.ExecuteAsync(proc, new { ZedId = Zed, UserId = "SUPER1", RoleId = "10", DisableRemarks = why }, tx, commandType: CommandType.StoredProcedure);

    [Theory]
    [InlineData("ZEDCS_V2_LIVE")]
    [InlineData("ZED_CONSULTANT")]
    [InlineData("ZED_SURVEILLANCE")]
    public async Task A_deactivated_unit_comes_back_whole(string database)
    {
        if (await OpenAsync(database) is not var (conn, map)) return;
        await using var _ = conn;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync(Seed, new { Zed }, tx);
        var before = await conn.ExecuteScalarAsync<string>(Whole, new { Zed }, tx);
        object all = new { Search = (string?)null, ZedId = Zed };
        for (var round = 1; round <= 2; round++)
        {
            await Call(conn, tx, "dbo.SP_MSME_DISABLE_PLANT", "Duplicate " + round);
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Msme WHERE ZedId = @Zed", new { Zed }, tx));
            var unit = Assert.Single(await conn.QueryAsync<DeactivatedUnits.UnitRow>(DeactivatedUnits.ListSql, all, tx));
            Assert.Equal(("Test \"unit\" & Co", "Bronze, Silver", "Duplicate " + round, "SUPER1", true, 9),
                (unit.UnitName, string.Join(", ", unit.Levels!.Split(", ").Order()), unit.Reason, unit.DeactivatedBy, unit.Complete, unit.StateId));
            Assert.NotNull(unit.DeactivatedOn);

            await Call(conn, tx, "dbo.SP_MSME_REVERT_DISABLED_PLANT", "By mistake");
            Assert.Equal(before, await conn.ExecuteScalarAsync<string>(Whole, new { Zed }, tx));
            Assert.Empty(await conn.QueryAsync<DeactivatedUnits.UnitRow>(DeactivatedUnits.ListSql, all, tx));
        }
    }

    [Theory]
    [InlineData("ZEDCS_V2_LIVE")]
    [InlineData("ZED_CONSULTANT")]
    [InlineData("ZED_SURVEILLANCE")]
    public async Task A_unit_archived_before_comes_back_with_every_level(string database)
    {
        if (await OpenAsync(database) is not var (conn, map)) return;
        await using var _ = conn;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync(Seed, new { Zed }, tx);
        await Call(conn, tx, "dbo.SP_MSME_DISABLE_PLANT", "Old");
        foreach (var t in new[] { "Msme", "MsmeBasicInformation", "MsmeCertifications" })
            await conn.ExecuteAsync($"UPDATE dbo.{t}DeletedRecords SET DisableBatch = NULL, FullRecord = NULL WHERE ZedId = @Zed", new { Zed }, tx);
        Assert.False(Assert.Single(await conn.QueryAsync<DeactivatedUnits.UnitRow>(DeactivatedUnits.ListSql, new { Search = "M325", ZedId = (string?)null }, tx)).Complete);

        // Another unit registered with the same Udyam number at the same address since.
        await conn.ExecuteAsync(Seed.Replace("@Zed", "@Other"), new { Other = Zed + "B" }, tx);
        Assert.Equal(Zed + "B", Assert.Single(await conn.QueryAsync<DeactivatedUnits.OtherRow>(DeactivatedUnits.OtherUnitsSql, new { Ids = new[] { Zed } }, tx)).Other);

        await Call(conn, tx, "dbo.SP_MSME_REVERT_DISABLED_PLANT", "By mistake");
        Assert.Equal(["Bronze/16", "Silver/9"], await conn.QueryAsync<string>("SELECT CONCAT(Certification, '/', CertificationStatus) FROM dbo.MsmeCertifications WHERE ZedId = @Zed ORDER BY 1", new { Zed }, tx));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Msme M JOIN dbo.MsmeBasicInformation B ON B.ZedId = M.ZedId WHERE M.ZedId = @Zed", new { Zed }, tx));
    }

    [Theory]
    [InlineData("dbo.SP_MSME_DISABLE_PLANT", 50325)]
    [InlineData("dbo.SP_MSME_REVERT_DISABLED_PLANT", 50327)]
    public async Task A_unit_that_is_not_there_is_refused_with_a_message(string procedure, int number)
    {
        if (await OpenAsync("ZEDCS_V2_LIVE") is not var (conn, map)) return;
        await using var _ = conn;
        var ex = await Assert.ThrowsAsync<SqlException>(() => conn.ExecuteAsync(procedure, new { ZedId = Zed, UserId = "SUPER1", RoleId = "10", DisableRemarks = "x" }, commandType: CommandType.StoredProcedure));
        Assert.Equal(number, ex.Number);
        Assert.True(DeactivatedUnits.IsOwnMessage(ex));
    }

    [Theory]
    [InlineData("ZEDCS_V2_LIVE")]
    [InlineData("ZED_CONSULTANT")]
    public async Task The_running_cases_are_read_from_every_portal(string database)
    {
        if (await OpenAsync(database) is not var (conn, map)) return;
        await using var _ = conn;
        foreach (var sql in new[] { DeactivatedUnits.AssessmentSql, DeactivatedUnits.HandholdingSql, DeactivatedUnits.SurveillanceSql })
        {
            var zedId = await conn.ExecuteScalarAsync<string>(map("SELECT TOP (1) ZedId FROM " + System.Text.RegularExpressions.Regex.Match(sql, @"FROM (\S+\.MsmeCertifications)").Groups[1].Value + " WHERE CertificationStatus IS NOT NULL"));
            if (zedId is not null) Assert.NotEmpty(await conn.QueryAsync<DeactivatedUnits.CaseRow>(map(sql), new { ZedId = zedId }));
        }
    }
}
