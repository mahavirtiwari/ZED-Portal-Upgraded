using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.Quality;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-22 (the user: "This rule will apply only for major and critical cases, means observations. For minor, do not hold"; held
/// "till the clearance of the case"): which ZED quality observations hold a case, on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE with 0088 and 0265), inside a transaction that is rolled back. The portal's count
/// (<see cref="QualityObservations.BlockingSql"/>: the agency's final submit, its Reject, the sweep, the assessor's final submit that
/// would partially reject) and the NC closure job's test (dbo.FN_V4_QO_HOLDS) must agree: a major / critical observation holds from
/// raised, through the agency's reply, until the ZED team closes it; a follow-up or reopen holds again; a minor one never holds.
/// </summary>
public sealed class QualityObservationHoldDbTests
{
    private const string ZedId = "ZEDMQHOLD1", Level = "Silver";

    private static async Task<SqlConnection?> OpenAsync()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        return conn;
    }

    private static Task<long> RaiseAsync(SqlConnection conn, SqlTransaction tx, string severity) =>
        conn.ExecuteScalarAsync<long>(QualityObservations.InsertSql, new
        {
            ZedId, Certification = Level, Text = "Hold test", Type = QualityObservations.ObservationType, Status = QualityObservations.Open,
            ParentId = (int?)null, Round = (int?)null, Stage = "Site", RefType = (string?)null, RefId = (string?)null, RefLabel = (string?)null,
            Category = "Process", Severity = severity, About = "Agency", AboutUserId = (string?)null, AgencyId = "AGENCYTEST",
            By = "MADMINTEST", ByName = "Master Admin",
        }, tx);

    private static Task SetAsync(SqlConnection conn, SqlTransaction tx, long id, string status) =>
        conn.ExecuteAsync(QualityObservations.StatusSql, new { Id = id, Status = status }, tx);

    private static async Task<(int Count, bool Fn)> HoldsAsync(SqlConnection conn, SqlTransaction tx) =>
        (await conn.ExecuteScalarAsync<int>(QualityObservations.BlockingSql, new { ZedId, Certification = Level }, tx),
         await conn.ExecuteScalarAsync<bool>("SELECT dbo.FN_V4_QO_HOLDS(@ZedId, @Level);", new { ZedId, Level }, tx));

    [Theory]
    [InlineData("Major")]
    [InlineData("Critical")]
    public async Task A_major_or_critical_observation_holds_through_the_reply_until_the_zed_team_closes_it(string severity)
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        Assert.Equal((0, false), await HoldsAsync(conn, tx));

        var id = await RaiseAsync(conn, tx, severity);
        Assert.Equal((1, true), await HoldsAsync(conn, tx));                 // raised, waiting for the agency

        await SetAsync(conn, tx, id, QualityObservations.Responded);
        Assert.Equal((1, true), await HoldsAsync(conn, tx));                 // the agency replied: still held

        await SetAsync(conn, tx, id, QualityObservations.Closed);
        Assert.Equal((0, false), await HoldsAsync(conn, tx));                // the ZED team closed it: released

        await SetAsync(conn, tx, id, QualityObservations.Open);
        Assert.Equal((1, true), await HoldsAsync(conn, tx));                 // reopened (or a follow-up): held again

        await conn.ExecuteAsync("UPDATE dbo.AssessorComments SET QoStatus = NULL WHERE Id = @Id;", new { Id = id }, tx);
        Assert.Equal((1, true), await HoldsAsync(conn, tx));                 // a status-less old row reads as open
        tx.Rollback();
    }

    [Fact]
    public async Task A_minor_observation_never_holds_and_other_cases_are_not_held()
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        var id = await RaiseAsync(conn, tx, "Minor");
        foreach (var status in new[] { QualityObservations.Open, QualityObservations.Responded, QualityObservations.Closed })
        {
            await SetAsync(conn, tx, id, status);
            Assert.Equal((0, false), await HoldsAsync(conn, tx));
        }

        // A major one on another level of the case holds only that level.
        await conn.ExecuteScalarAsync<long>(QualityObservations.InsertSql, new
        {
            ZedId, Certification = "Gold", Text = "Hold test", Type = QualityObservations.ObservationType, Status = QualityObservations.Open,
            ParentId = (int?)null, Round = (int?)null, Stage = "Site", RefType = (string?)null, RefId = (string?)null, RefLabel = (string?)null,
            Category = "Process", Severity = "Major", About = "Agency", AboutUserId = (string?)null, AgencyId = "AGENCYTEST",
            By = "MADMINTEST", ByName = "Master Admin",
        }, tx);
        Assert.Equal((0, false), await HoldsAsync(conn, tx));
        tx.Rollback();
    }
}
