using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Core.Assessment;
using Zed.Core.Data;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-04 (multi-window protection, migration 0137) on a real database (ZED_TEST_SQL = the main database with 0137 applied):
/// the lease's compare-and-set on MsmeCertifications and ZED_CONSULTANT's AllotedCoAssessors, the version / summary queries
/// read into their records, and the guarded batch: a stale version THROWs 51409 (EditConflictException) and writes nothing. The
/// answer a window writes is put back in the end; the lease columns are restored.
/// </summary>
public sealed class EditGuardDbTests
{
    private static string? Cs => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    private sealed class CaseRow
    {
        public int CaseId { get; init; }
        public string ZedId { get; init; } = "";
        public string Level { get; init; } = "";
        public int OptionId { get; init; }
        public int RequirementId { get; init; }
        public string? DaAnswer { get; init; }
    }

    private const string CaseSql = """
        SELECT TOP (1) c.Id AS CaseId, RTRIM(c.ZedId) AS ZedId, RTRIM(c.Certification) AS Level, o.Id AS OptionId, r.Id AS RequirementId, o.DaAnswer
        FROM dbo.MsmeCertifications c
        JOIN dbo.MsmeRequirements r ON r.ZedId = c.ZedId AND r.SectionType = c.Certification
        JOIN dbo.MsmeOptions o ON o.ZedId = r.ZedId AND o.SectionType = r.SectionType
            AND LTRIM(RTRIM(o.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(o.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
        WHERE c.EditLeaseToken IS NULL
        ORDER BY c.Id DESC;
        """;

    private static async Task<bool> Has0137(SqlConnection conn, string table) =>
        await conn.ExecuteScalarAsync<int>($"SELECT CASE WHEN COL_LENGTH('dbo.{table}', 'EditLeaseToken') IS NULL THEN 0 ELSE 1 END;") == 1;

    [Fact]
    public async Task The_case_lease_is_one_window_at_a_time_with_takeover_and_release()
    {
        if (Cs is not { } cs) return;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (!await Has0137(conn, "MsmeCertifications")) return;
        var row = (await conn.QueryAsync<CaseRow>(CaseSql)).FirstOrDefault();
        if (row is null) return;
        await Lease(new SqlExecutor(cs), new EditLease.Slot(EditLease.Table.Case, row.CaseId), conn, "MsmeCertifications");
    }

    [Fact]
    public async Task The_co_consultant_lease_is_on_its_allotment_row()
    {
        if (Cs is not { } cs) return;
        var builder = new SqlConnectionStringBuilder(cs);
        var catalog = builder.InitialCatalog;
        if (!catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return;
        builder.InitialCatalog = catalog[..^"ZEDCS_V2_LIVE".Length] + "ZED_CONSULTANT";
        await using var conn = new SqlConnection(builder.ConnectionString);
        try { await conn.OpenAsync(); } catch (SqlException) { return; }
        if (!await Has0137(conn, "AllotedCoAssessors")) return;
        var id = await conn.ExecuteScalarAsync<int?>("SELECT TOP (1) Id FROM dbo.AllotedCoAssessors WHERE EditLeaseToken IS NULL ORDER BY Id DESC;");
        if (id is null) return;
        await Lease(new SqlExecutor(builder.ConnectionString), new EditLease.Slot(EditLease.Table.CoConsultant, id.Value), conn, "AllotedCoAssessors");
    }

    /// <summary>The version queries on the other two databases: surveillance (assessment) and consultancy (handholding plan rows).</summary>
    [Theory]
    [InlineData("ZED_SURVEILLANCE", false)]
    [InlineData("ZED_CONSULTANT", true)]
    [InlineData("ZED_CONSULTANT", false)]
    public async Task The_version_queries_read_on_the_surveillance_and_consultancy_databases(string database, bool handholding)
    {
        if (Cs is not { } cs) return;
        var builder = new SqlConnectionStringBuilder(cs);
        var catalog = builder.InitialCatalog;
        if (!catalog.EndsWith("ZEDCS_V2_LIVE", StringComparison.OrdinalIgnoreCase)) return;
        builder.InitialCatalog = catalog[..^"ZEDCS_V2_LIVE".Length] + database;
        await using var conn = new SqlConnection(builder.ConnectionString);
        try { await conn.OpenAsync(); } catch (SqlException) { return; }
        if (!await Has0137(conn, "MsmeCertifications")) return;
        var row = (await conn.QueryAsync<CaseRow>(CaseSql.Replace("WHERE c.EditLeaseToken IS NULL", "WHERE 1 = 1"))).FirstOrDefault();
        if (row is null) return;
        var db = new SqlExecutor(builder.ConnectionString);
        var versions = await AnswerVersions.ReadAsync(db, row.ZedId, row.Level, handholding, default);
        Assert.Contains(AnswerVersions.Key(AnswerVersions.Kind.Checkpoint, row.OptionId), versions.Keys);
        await AnswerVersions.ItemAsync(db, handholding ? AnswerVersions.Kind.Handholding : AnswerVersions.Kind.Requirement, row.RequirementId, row.ZedId, default);
        if (!handholding)
            Assert.Single(await db.QuerySqlAsync<SubmitSummaries.CountRow>(SubmitSummaries.CountsSql(true), new { row.ZedId, Certification = row.Level, NcCount = 0 }));
    }

    private static async Task Lease(SqlExecutor db, EditLease.Slot slot, SqlConnection conn, string table)
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        try
        {
            Assert.True(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", a, false, default));
            Assert.True(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", a, false, default));    // the heartbeat
            Assert.False(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", b, false, default));   // the second window
            var held = await conn.QuerySingleAsync<(string User, Guid Token, DateTime Until)>(
                $"SELECT EditLeaseUserId, EditLeaseToken, EditLeaseUntil FROM dbo.{table} WHERE Id = @Id;", new { slot.Id });
            Assert.Equal(("ZEDTESTUSER1", a), (held.User, held.Token));
            Assert.InRange(held.Until, DateTime.Now.AddSeconds(EditLease.Seconds - 30), DateTime.Now.AddSeconds(EditLease.Seconds + 30));

            Assert.True(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", b, true, default));     // "Edit here instead"
            Assert.False(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", a, false, default));   // the old window is read-only
            Assert.True(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER2", a, false, default));    // another user (a re-allotment)

            // An expired lease is free.
            await conn.ExecuteAsync($"UPDATE dbo.{table} SET EditLeaseUntil = DATEADD(MINUTE, -1, GETDATE()) WHERE Id = @Id;", new { slot.Id });
            Assert.True(await EditLease.ClaimAsync(db, slot, "ZEDTESTUSER1", b, false, default));

            await EditLease.ReleaseAsync(db, slot, a.ToString(), default);                          // not its lease: kept
            Assert.Equal(b, await conn.ExecuteScalarAsync<Guid>($"SELECT EditLeaseToken FROM dbo.{table} WHERE Id = @Id;", new { slot.Id }));
            await EditLease.ReleaseAsync(db, slot, b.ToString(), default);
            Assert.Null(await conn.ExecuteScalarAsync<Guid?>($"SELECT EditLeaseToken FROM dbo.{table} WHERE Id = @Id;", new { slot.Id }));
        }
        finally
        {
            await conn.ExecuteAsync($"UPDATE dbo.{table} SET EditLeaseUserId = NULL, EditLeaseToken = NULL, EditLeaseUntil = NULL WHERE Id = @Id;", new { slot.Id });
        }
    }

    [Fact]
    public async Task Versions_and_summary_counts_map_and_a_stale_window_cannot_overwrite_the_answer()
    {
        if (Cs is not { } cs) return;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (!await Has0137(conn, "MsmeCertifications")) return;
        var row = (await conn.QueryAsync<CaseRow>(CaseSql)).FirstOrDefault();
        if (row is null) return;
        var db = new SqlExecutor(cs);

        // The queries read into their records.
        var all = await AnswerVersions.ReadAsync(db, row.ZedId, row.Level, false, default);
        var key = AnswerVersions.Key(AnswerVersions.Kind.Checkpoint, row.OptionId);
        Assert.Matches("^[0-9A-F]{64}$", all[key]);
        Assert.Contains(AnswerVersions.Key(AnswerVersions.Kind.Requirement, row.RequirementId), all.Keys);
        var one = await AnswerVersions.ReadAsync(db, row.ZedId, row.Level, false, default, row.RequirementId);
        Assert.Equal(all[key], one[key]);
        Assert.DoesNotContain(one.Keys, k => k.StartsWith('P') || k.StartsWith('E'));
        Assert.Single(await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Requirement, row.RequirementId, row.ZedId, default));
        await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Product, 0, row.ZedId, default);
        await AnswerVersions.ItemAsync(db, AnswerVersions.Kind.Evidence, 0, row.ZedId, default);
        foreach (var site in new[] { false, true })
            Assert.Single(await db.QuerySqlAsync<SubmitSummaries.CountRow>(SubmitSummaries.CountsSql(site), new { row.ZedId, Certification = row.Level, NcCount = 0 }));
        await db.QuerySqlAsync<SubmitSummaries.IdRow>(SubmitSummaries.RoundRequirementsSql, new { row.ZedId, Certification = row.Level, NcCount = 0 });
        // The checkpoint list's version is the same expression.
        Assert.Contains(await CheckpointAnswers.LoadAsync(db, row.ZedId, row.Level, row.RequirementId, "dbo",
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default), c => c.Id == row.OptionId && c.Version == all[key]);

        // The procedures the guarded EXEC names take these parameters.
        foreach (var (proc, names) in new[]
                 {
                     ("SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", new[] { "@Id", "@Conformance", "@AssessorRemark" }),
                     ("SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", new[] { "@Id", "@Conformance", "@AssessorRemark" }),
                 })
        {
            var declared = (await conn.QueryAsync<string>("SELECT name FROM sys.parameters WHERE object_id = OBJECT_ID(@Proc);", new { Proc = "dbo." + proc })).ToList();
            if (declared.Count > 0) Assert.All(names, n => Assert.Contains(n, declared, StringComparer.OrdinalIgnoreCase));
        }

        // Two windows loaded the same version; A writes No, B's Yes on the old version is refused and writes nothing.
        const string write = "UPDATE dbo.MsmeOptions SET DaAnswer = @Answer WHERE Id = @Id AND ZedId = @ZedId;";
        DynamicParameters Args(string answer)
        {
            var p = new DynamicParameters();
            p.Add("Answer", answer);
            p.Add("Id", row.OptionId);
            p.Add("ZedId", row.ZedId);
            return p;
        }
        var shown = all[key];
        try
        {
            var guards = AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Checkpoint, row.OptionId, shown.ToLowerInvariant()));
            await AnswerVersions.ExecuteAsync(db, row.ZedId, guards, write, Args("No"), default);
            var conflict = await Assert.ThrowsAsync<EditConflictException>(() => AnswerVersions.ExecuteAsync(db, row.ZedId, guards, write, Args("Yes"), default));
            Assert.Equal(EditConflicts.Stale, conflict.Code);
            Assert.Equal("No", await conn.ExecuteScalarAsync<string>("SELECT DaAnswer FROM dbo.MsmeOptions WHERE Id = @Id;", new { Id = row.OptionId }));
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT @@TRANCOUNT;"));

            // The legacy procedure after a stale guard: refused before it runs.
            var requirementGuard = AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Requirement, row.RequirementId, new string('0', 64)));
            await Assert.ThrowsAsync<EditConflictException>(() => AnswerVersions.ExecuteProcAsync(db, row.ZedId, requirementGuard, "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT",
                new Dictionary<string, object?> { ["Id"] = row.RequirementId.ToString(), ["Conformance"] = "Yes", ["AssessorRemark"] = "test" }, default));

            // With the version it got back, B's save goes through.
            var now = await AnswerVersions.ReadAsync(db, row.ZedId, row.Level, false, default, row.RequirementId);
            Assert.NotEqual(shown, now[key]);
            await AnswerVersions.ExecuteAsync(db, row.ZedId, AnswerVersions.Of(AnswerVersions.GuardOf(AnswerVersions.Kind.Checkpoint, row.OptionId, now[key])),
                write, Args("Yes"), default);
            Assert.Equal("Yes", await conn.ExecuteScalarAsync<string>("SELECT DaAnswer FROM dbo.MsmeOptions WHERE Id = @Id;", new { Id = row.OptionId }));
        }
        finally
        {
            await conn.ExecuteAsync("UPDATE dbo.MsmeOptions SET DaAnswer = @DaAnswer WHERE Id = @Id;", new { row.DaAnswer, Id = row.OptionId });
        }
        Assert.Equal(shown, (await AnswerVersions.ReadAsync(db, row.ZedId, row.Level, false, default, row.RequirementId))[key]);
    }
}
