using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Remote;
using Zed.Portal.Features.Staff.SiteReview;

namespace Zed.Surveillance.Api.Tests;

/// <summary>
/// 2026-12-24 (full application run): the punches of an earlier surveillance round stay under the unit's ZED ID, so the second
/// round showed them on its Attendance tab and could be submitted without a punch of its own. Only punches made since the round
/// began count. On ZED_SURVEILLANCE next to ZED_TEST_SQL's main database, rolled back.
/// </summary>
public sealed class RoundAttendanceDbTests
{
    private const string Zed = "ZEDMPUNCHES1";

    [Fact]
    public async Task An_earlier_rounds_punches_do_not_count_for_the_next_round()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        await using var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var key = new { ZedId = Zed, Certification = "Silver" };
        Task Punch(string type, string at) => conn.ExecuteAsync(
            $"INSERT dbo.ZedDailyAttendance (ZedId, Certification, ConsultantId, AttendanceType, CreatedDate) VALUES (@Zed, 'Silver', 'LEAD1', @type, {at})", new { Zed, type }, tx);
        async Task<string?> Refusal() => await conn.ExecuteScalarAsync<string?>(RemoteAssessmentController.AttendanceCompleteSql, key, tx);

        await Punch("LOGIN", "DATEADD(MONTH, -20, GETDATE())");
        await Punch("LOGOUT", "DATEADD(MONTH, -20, GETDATE())");
        await conn.ExecuteAsync("INSERT dbo.MsmeCertifications (ZedId, Certification, SiteAssessorId, CreatedDate) VALUES (@Zed, 'Silver', 'LEAD1', DATEADD(DAY, -1, GETDATE()))", new { Zed }, tx);

        Assert.Equal("Please punch in on the Attendance tab.", await Refusal());
        Assert.Empty(await conn.QueryAsync(SiteAttendance.Sql, key, tx));

        await Punch("LOGIN", "GETDATE()");
        Assert.Equal("Please punch out on the Attendance tab before the final submit.", await Refusal());
        await Punch("LOGOUT", "GETDATE()");
        Assert.Null(await Refusal());
        Assert.Equal(2, (await conn.QueryAsync(SiteAttendance.Sql, key, tx)).Count());

        // A record without a date (old data) keeps every punch.
        await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CreatedDate = NULL WHERE ZedId = @Zed", new { Zed }, tx);
        Assert.Equal(4, (await conn.QueryAsync(SiteAttendance.Sql, key, tx)).Count());
    }
}
