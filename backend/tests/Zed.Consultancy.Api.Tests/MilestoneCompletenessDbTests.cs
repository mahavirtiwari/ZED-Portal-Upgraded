using Dapper;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Consultancy.Milestones;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-04: the consultancy milestone's completeness check (MilestoneCompleteness), the co-consultant's file check
/// (MilestoneFiles.CoConsultantFileSql) and the ZED Consultant app answer copies (HandholdingAppAnswers, migration 0135) read on a
/// real ZED_CONSULTANT database: ZED_TEST_SQL = a connection string to it (or to the main database, whose name is changed from
/// ZEDCS_V2_LIVE to ZED_CONSULTANT). FakeSql maps loosely; these show a wrong column name or type. Skipped without ZED_TEST_SQL.
/// </summary>
public sealed class MilestoneCompletenessDbTests
{
    private static SqlExecutor? Db()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase);
        return b.InitialCatalog.Contains("ZED_CONSULTANT", StringComparison.OrdinalIgnoreCase) ? new SqlExecutor(b.ConnectionString) : null;
    }

    private sealed class Unit
    {
        public string? ZedId { get; init; }
        public string? SectionType { get; init; }
        public int NcCount { get; init; }
        public string? AssessorId { get; init; }
    }

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value ?? "", IsAnsi = true, Length = length };

    [Fact]
    public async Task The_completeness_and_file_queries_read_real_rows()
    {
        if (Db() is not { } db) return;
        var units = await db.QuerySqlAsync<Unit>(
            "SELECT DISTINCT TOP (10) LTRIM(RTRIM(ZedId)) AS ZedId, LTRIM(RTRIM(SectionType)) AS SectionType, CAST(NcCount AS int) AS NcCount, " +
            "LTRIM(RTRIM(AssessorId)) AS AssessorId FROM dbo.MsmeSections WHERE NULLIF(LTRIM(RTRIM(AssessorId)), '') IS NOT NULL AND NcCount BETWEEN 1 AND 3 " +
            "ORDER BY 1 DESC;");
        foreach (var u in units)
        {
            var args = new { ZedId = Ansi(u.ZedId), Certification = Ansi(u.SectionType), Milestone = u.NcCount, UserId = Ansi(u.AssessorId) };
            Assert.Single(await db.QuerySqlAsync<MilestoneCompleteness.Facts>(MilestoneCompleteness.FactsSql, args));
            await db.QuerySqlAsync<MilestoneCompleteness.RequirementRow>(MilestoneCompleteness.RequirementsSql, args);
            await db.QuerySqlAsync<MilestoneCompleteness.BulletRow>(MilestoneCompleteness.BulletsSql, args);
            await db.QuerySqlAsync<SiteTourSections.PhotoRow>(MilestoneCompleteness.TourPhotosSql, args);
            Assert.Contains(await db.QuerySqlAsync<MilestoneContext.AssessorRow>(MilestoneContext.AllottedConsultantsSql,
                new { args.ZedId, args.Certification, NcCount = args.Milestone }), r => string.Equals(r.AssessorId?.Trim(), u.AssessorId?.Trim(), StringComparison.OrdinalIgnoreCase));
            var allowed = await db.QuerySqlAsync<MilestoneFiles.AllowedRow>(MilestoneFiles.CoConsultantFileSql,
                new { args.ZedId, args.Certification, args.Milestone, args.UserId, Photo = Ansi("none", 200), PhotoAfter = Ansi("none", 200) });
            Assert.Equal(0, Assert.Single(allowed).Allowed);
        }
    }

    [Fact]
    public async Task The_app_answer_copies_read_and_save_on_the_migrated_table()
    {
        if (Db() is not { } db) return;
        var unit = (await db.QuerySqlAsync<Unit>(
            "SELECT TOP (1) LTRIM(RTRIM(ZedId)) AS ZedId, LTRIM(RTRIM(SectionType)) AS SectionType FROM dbo.MsmeOptions ORDER BY Id DESC;")).FirstOrDefault();
        if (unit is null) return;
        var args = new { ZedId = Ansi(unit.ZedId), Certification = Ansi(unit.SectionType) };
        foreach (var stage in new[] { CheckpointAnswers.Stage.Baseline, CheckpointAnswers.Stage.Review1, CheckpointAnswers.Stage.Review2 })
        {
            await db.QuerySqlAsync<SiteAppAnswers.Row>(HandholdingAppAnswers.LoadSql(stage), args);
            // The update runs on no row (Id 0), so nothing changes.
            var p = new DynamicParameters(args);
            p.Add("Id0", 0L);
            p.Add("Answer0", Ansi("Partial", 10));
            Assert.Equal(0, await db.ExecuteSqlAsync(HandholdingAppAnswers.UpdateSql(stage, 0), p));
        }
    }
}
