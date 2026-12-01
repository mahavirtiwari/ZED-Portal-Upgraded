using Zed.Core.Data;
using Zed.Portal.Features.Msme;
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
    public async Task The_assessors_states_and_sectors_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>("SELECT TOP (50) UserId AS ZedId FROM dbo.Users WHERE RoleId = 3;")).Select(r => r.ZedId!.Trim()).ToList();
        await db.QuerySqlAsync<Zed.Portal.Features.Staff.Users.AssessorAreas.Row>(Zed.Portal.Features.Staff.Users.AssessorAreas.Sql, new { Ids = ids });
    }

    /// <summary>2026-12-01: the assessor's Completed list (DA / SA / both), for every assessor with records, with and without the filters.</summary>
    [Fact]
    public async Task The_assessor_completed_rows_map()
    {
        if (Db() is not { } db) return;
        var ids = (await db.QuerySqlAsync<IdRow>(
            "SELECT DISTINCT TOP (50) X.Id AS ZedId FROM dbo.MsmeCertifications P CROSS APPLY (VALUES (P.DesktopAssessorId), (P.SiteAssessorId), (P.CoAssessorId)) X(Id) " +
            "WHERE X.Id IS NOT NULL;")).Select(r => r.ZedId!.Trim()).ToList();
        foreach (var id in ids)
        {
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorRow>(
                Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorCompletedSql,
                new { UserId = id, State = (int?)null, Level = (string?)null, Size = (string?)null, ZedId = (string?)null, UnitName = (string?)null, Udyam = (string?)null });
            await db.QuerySqlAsync<Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorRow>(
                Zed.Portal.Features.Staff.Assessment.AssessmentResultsController.AssessorCompletedSql,
                new { UserId = id, State = (int?)27, Level = "Silver", Size = "Small", ZedId = "ZED", UnitName = "a", Udyam = "UDYAM" });
        }
    }
}
