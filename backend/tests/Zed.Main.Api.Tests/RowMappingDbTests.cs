using Zed.Core.Data;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.MsmeProfile;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-11-30: Dapper builds a positional record only when every column's type is the parameter's own (an int column for a long
/// parameter throws, and not as a DbException, so the endpoint answers 500). FakeSql maps loosely and never shows it. On a real
/// database (ZED_TEST_SQL = a connection string, e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE) these read the rows as the endpoints do.
/// </summary>
public sealed class RowMappingDbTests
{
    private static SqlExecutor? Db() =>
        Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? new SqlExecutor(cs) : null;

    private sealed record IdRow(string? ZedId);

    private static async Task<List<string>> SomeZedIdsAsync(SqlExecutor db) =>
        [.. (await db.QuerySqlAsync<IdRow>("SELECT TOP (20) ZedId FROM dbo.MsmeCertifications WHERE CHARINDEX('_', ZedId) = 0 ORDER BY Id DESC;"))
            .Select(r => r.ZedId!.Trim())];

    [Fact]
    public async Task The_same_pan_status_rows_map()
    {
        if (Db() is not { } db) return;
        var ids = await SomeZedIdsAsync(db);
        Assert.NotEmpty(await db.QuerySqlAsync<SamePanUnits.StatusRow>(SamePanUnits.StatusSql, new { Ids = ids }));
    }

    [Fact]
    public async Task The_dashboard_path_and_certified_rows_map()
    {
        if (Db() is not { } db) return;
        foreach (var id in await SomeZedIdsAsync(db))
        {
            await db.QuerySqlAsync<MsmeDashboardController.DesktopPathRow>(MsmeDashboardController.DesktopPathSql, new { ZedId = id });
            await db.QuerySqlAsync<MsmeDashboardController.CertifiedRow>(MsmeDashboardController.CertifiedOnSql, new { ZedId = id });
        }
    }

    [Fact]
    public async Task The_cases_waiting_at_their_agency_map()
    {
        if (Db() is not { } db) return;
        await db.QuerySqlAsync<MonitoringController.AwaitingRow>(MonitoringController.AwaitingAgencySql, new { Levels = new[] { "Bronze", "Silver", "Gold", "ZEDX" } });
        await db.QuerySqlAsync<MonitoringInsights.Fact>(MonitoringInsights.FactsSql(Zed.Core.Http.PortalSystem.Main),
            new { Levels = new[] { "Bronze", "Silver", "Gold", "ZEDX" }, AgencyId = (string?)null });
    }
}
