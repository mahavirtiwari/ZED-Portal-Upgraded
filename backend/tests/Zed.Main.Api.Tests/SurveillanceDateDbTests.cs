using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-05 (Registered MSMEs, "Edit surveillance date"): the edit's batch on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE): a certified, active Bronze certificate gets the date and a history line, its old date reads into
/// the record; a date before the certification date, or a round already opened, changes nothing. Inside a rolled-back transaction.
/// </summary>
public sealed class SurveillanceDateDbTests
{
    private static string? Cs => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    /// <summary>The three-part names with the test set's prefix, as the host's Database:Prefix does.</summary>
    private static string Prefixed(string sql, string catalog)
    {
        var prefix = catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase) ? catalog[..^"ZEDCS_V2_LIVE".Length] : "";
        return prefix.Length == 0 ? sql : sql.Replace("ZED_SURVEILLANCE.dbo.", prefix + "ZED_SURVEILLANCE.dbo.", StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_edit_sets_one_certificate_date_with_its_history_and_refuses_the_others()
    {
        if (Cs is not { } cs) return;
        var catalog = new SqlConnectionStringBuilder(cs).InitialCatalog;
        if (!catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return;
        var sql = Prefixed(RegisteredMsmeController.SurveillanceDateSql, catalog);
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();

        // A Bronze record without a surveillance record, made certified and active for the test.
        var zedId = await conn.ExecuteScalarAsync<string?>(Prefixed("""
            SELECT TOP (1) RTRIM(C.ZedId) FROM dbo.MsmeCertifications C
            WHERE C.Certification = 'Bronze' AND CHARINDEX('_', C.ZedId) = 0
              AND NOT EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.dbo.MsmeCertifications S WHERE S.ZedId = C.ZedId OR S.ZedId LIKE C.ZedId + '[_]%')
            ORDER BY C.Id DESC;
            """, catalog), transaction: tx);
        if (zedId is null) return;
        await conn.ExecuteAsync("""
            UPDATE dbo.MsmeCertifications SET CertificationStatus = 6, CertificationStatusDate = '2026-11-27', CertificationPhase = 'ACTIVE',
                EnableSurveillance1 = 0, FirstSurveDueDate = '2028-07-27'
            WHERE ZedId = @ZedId AND Certification = 'Bronze';
            """, new { ZedId = zedId }, tx);

        var changed = (await conn.QueryAsync<RegisteredMsmeController.SurveillanceDateChange>(sql,
            new { ZedId = zedId, Certification = "Bronze", Due = new DateTime(2027, 3, 15), UserId = "TESTADMIN" }, tx)).Single();
        Assert.Equal(new DateTime(2028, 7, 27), changed.OldDue);
        Assert.Equal(new DateTime(2026, 11, 27), changed.CertificationStatusDate.Date);
        Assert.Equal(new DateTime(2027, 3, 15), await conn.ExecuteScalarAsync<DateTime>(
            "SELECT FirstSurveDueDate FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = 'Bronze';", new { ZedId = zedId }, tx));
        var line = await conn.ExecuteScalarAsync<string>(
            "SELECT TOP (1) Descrip FROM dbo.MsmeHistory WHERE ZedId = @ZedId AND StatusType = 'V4FirstSurveDueDate' ORDER BY Id DESC;", new { ZedId = zedId }, tx);
        Assert.Equal("Surveillance due date changed to March 15, 2027 by TESTADMIN (was July 27, 2028)", line);

        // Before the certification date: nothing.
        Assert.Empty(await conn.QueryAsync<RegisteredMsmeController.SurveillanceDateChange>(sql,
            new { ZedId = zedId, Certification = "Bronze", Due = new DateTime(2026, 11, 1), UserId = "TESTADMIN" }, tx));
        // The first round opened: nothing.
        await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET EnableSurveillance1 = 1 WHERE ZedId = @ZedId AND Certification = 'Bronze';", new { ZedId = zedId }, tx);
        Assert.Empty(await conn.QueryAsync<RegisteredMsmeController.SurveillanceDateChange>(sql,
            new { ZedId = zedId, Certification = "Bronze", Due = new DateTime(2027, 4, 1), UserId = "TESTADMIN" }, tx));

        await tx.RollbackAsync();
    }
}
