using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (the user, old-versus-new rule 49): the ZED MSME app shows View Report on every level whose report the unit can open.
/// The app shows the line only when <c>report</c> is not empty; the procedures gave one for a desktop-certified Bronze at sign-in
/// only, and '' at each refresh.
/// </summary>
public sealed class ReportInAppTests : MsmeAppTestBase
{
    private const string ReportsQuery = "SELECT r.Certification FROM dbo.MsmeCertifications r";

    private static string? Report(JsonElement status, string level) => status.GetProperty(level).GetProperty("report").GetString();

    [Fact]
    public async Task A_refresh_gives_every_level_with_a_report_its_address_and_the_others_none()
    {
        // SP_APP_MSME_STATUS answers '' for every level, certified or not.
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 3, ["SilverStatus"] = 4, ["GoldStatus"] = 2,
            ["BronzeReportPath"] = "", ["SilverReportPath"] = "", ["GoldReportPath"] = "",
        }]);
        Host.Sql.Queries[ReportsQuery] = _ => [new { Certification = "Bronze" }, new { Certification = "Silver" }];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));

        Assert.Equal("/msme/report/assessment/Bronze", Report(e, "bronze"));
        Assert.Equal("/msme/report/assessment/Silver", Report(e, "silver"));
        Assert.Equal("", Report(e, "gold"));
    }

    [Fact]
    public async Task Signing_in_gives_the_same_and_an_address_of_the_procedure_does_not_stay_without_a_report()
    {
        Host.Sql.Procs["SP_APP_MSME_CHECK_LOGIN"] = _ => FakeSql.Sets(
            [new Dictionary<string, object?> { ["UserId"] = ZedId, ["Password"] = "Right#Pass1", ["RoleId"] = 5 }],
            [new { ZedId, MsmeId = "11", PUnitName = "Unit 1" }],
            [new { EnterpriseName = "Acme", StateId = "9" }],
            // The procedure's Bronze address at 6, also while a Bronze with a visit still waits for it.
            [new Dictionary<string, object?> { ["BronzeStatus"] = 3, ["GoldStatus"] = 4, ["BronzeReportPath"] = "https://old.test/Monitoring/DownloadPdf", ["GoldReportPath"] = "" }]);
        Host.Sql.Queries[ReportsQuery] = _ => [new { Certification = "Gold" }];
        var e = await Post("/Msme/Login", Json($$"""{"userName":"{{ZedId}}","password":"Right#Pass1","deviceInfo":{"deviceId":"dev-1"},"version":"1.0.0"}"""));

        var status = e.GetProperty("MsmeDetails").GetProperty("msmeStatus");
        Assert.Equal("/msme/report/assessment/Gold", Report(status, "gold"));
        Assert.Equal("", Report(status, "bronze"));
    }

    // ----- the real SQL (ZED_TEST_SQL = a migrated main database); everything is rolled back

    private const string Unit = "ZEDMSME000R49";

    private sealed class RollbackException : Exception;

    private static Task<IReadOnlyList<string>?> ReadAsync(ISqlExecutor db) =>
        (Task<IReadOnlyList<string>?>)typeof(Program).Assembly.GetType("Zed.Main.MobileApi.Controllers.ReportAppStatus")!
            .GetMethod("ReadAsync", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [db, Unit, (ILogger)NullLogger.Instance, CancellationToken.None])!;

    [Theory]
    [InlineData(16, "ACTIVE", null, true)]          // certified after a visit
    [InlineData(16, "UPGRADED", null, true)]        // upgraded: the lower level's report stays
    [InlineData(6, "ACTIVE", null, true)]           // certified at the desktop
    [InlineData(6, "PENDING", "T-1", true)]         // its desktop certificate number given
    [InlineData(6, "PENDING", null, false)]         // desktop done, waiting for its visit
    [InlineData(99, "REJECTED", null, false)]       // rejected: its report is on the web only
    [InlineData(7, "PENDING", null, false)]         // partly rejected (desktop)
    [InlineData(17, "PENDING", null, false)]        // partly rejected (visit)
    [InlineData(15, "PENDING", null, false)]        // waiting for the agency's review
    [InlineData(2, "PENDING", null, false)]         // submitted
    public async Task The_real_database_gives_the_levels_whose_report_the_portal_opens(int status, string phase, string? number, bool expected)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);
        await Assert.ThrowsAsync<RollbackException>(() => db.InTransactionAsync<int>(async tx =>
        {
            const string insert = "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationPhase, CertificationStatusDate, DaCertificateNo) " +
                "VALUES (@Z, @Level, @Status, @Phase, GETDATE(), @No);";
            await tx.ExecuteSqlAsync(insert, new { Z = Unit, Level = "Silver", Status = status, Phase = phase, No = number });
            // A record kept aside (an earlier certificate, a rejected application) is not the unit's own row.
            await tx.ExecuteSqlAsync(insert, new { Z = Unit + "_R_7", Level = "Gold", Status = 16, Phase = "ACTIVE", No = (string?)null });
            Assert.Equal(expected ? ["Silver"] : [], await ReadAsync(tx));
            throw new RollbackException();
        }));
        Assert.Empty(await db.QuerySqlAsync<int>("SELECT Id FROM dbo.MsmeCertifications WHERE ZedId LIKE @Z + '%';", new { Z = Unit }));
    }
}
