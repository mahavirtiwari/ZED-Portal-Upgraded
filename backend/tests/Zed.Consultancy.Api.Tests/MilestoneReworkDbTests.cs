using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-21: <see cref="HandholdingRejection.ReworkIdsSql"/> (a milestone the unit rejected stays out of Consultancy Completed until
/// the Consultant Organisation completes it again) on a real ZED_CONSULTANT database with migration 0192: ZED_TEST_SQL = a connection
/// string to it (or to the main database, whose name is changed from ZEDCS_V2_LIVE to ZED_CONSULTANT). The row is changed inside a
/// transaction that is rolled back. Skipped without ZED_TEST_SQL or without a handholding milestone row.
/// </summary>
public sealed class MilestoneReworkDbTests
{
    private static string? ConnectionString()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var b = new SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        return b.InitialCatalog.Contains("ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase) ? b.ConnectionString : null;
    }

    [Fact]
    public async Task A_rejected_milestone_is_rework_until_it_is_completed_again()
    {
        if (ConnectionString() is not { } cs) return;
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        var id = await cn.QueryFirstOrDefaultAsync<int?>("SELECT TOP (1) Id FROM dbo.MsmeCertifications WHERE NcCount BETWEEN 1 AND 3 ORDER BY Id DESC;", transaction: tx);
        if (id is null) return;
        async Task<bool> Rework(int status, bool rejected)
        {
            await cn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CertificationStatus = @Status, ApplicantRejectedOn = CASE WHEN @Rejected = 1 THEN GETDATE() END WHERE Id = @Id;",
                new { Status = status, Rejected = rejected, Id = id }, tx);
            return (await cn.QueryAsync<int>(HandholdingRejection.ReworkIdsSql, new { Ids = new[] { id.Value } }, tx)).Contains(id.Value);
        }
        Assert.True(await Rework(15, rejected: true));
        Assert.True(await Rework(13, rejected: true));
        Assert.False(await Rework(15, rejected: false));
        Assert.False(await Rework(16, rejected: true));
        Assert.False(await Rework(100, rejected: true));
        await tx.RollbackAsync();
    }
}
