using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-08 (migration 0149): the reports' dbo.FN_V4_STATUS_NAME names every status of every flow as the staff pages do
/// (<see cref="CaseStatusNames"/>), with the Admin's wording first. Read on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE with 0149 applied); the Admin rows are written inside a transaction that is rolled back.
/// </summary>
public sealed class CaseStatusNamesDbTests
{
    private static string? Cs => Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? cs : null;

    private const string NameSql = "SELECT dbo.FN_V4_STATUS_NAME(@Status, @Flow, @Level, @DaCertificateNo, @Phase, @Paid);";

    private static Task<string> NameAsync(SqlConnection conn, SqlTransaction tx, int? status, string? flow, string level = "Silver",
        string? certificateNo = null, string? phase = null, int? paid = 1) =>
        conn.ExecuteScalarAsync<string>(NameSql, new { Status = status, Flow = flow, Level = level, DaCertificateNo = certificateNo, Phase = phase, Paid = paid }, tx)!;

    [Fact]
    public async Task The_reports_name_the_statuses_as_the_staff_pages()
    {
        if (Cs is not { } cs) return;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int>("SELECT CASE WHEN OBJECT_ID(N'dbo.FN_V4_STATUS_NAME', N'FN') IS NULL THEN 0 ELSE 1 END;") != 1) return;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("DELETE FROM dbo.V4ContentBlocks WHERE BlockKey LIKE 'staff.caseStatus.%';", transaction: tx);

        foreach (var flow in LevelFlows.Flows)
            foreach (var code in Enumerable.Range(0, 18).Append(99).Append(42))
                Assert.Equal(CaseStatusNames.Standard(code, flow), await NameAsync(conn, tx, code, flow));

        // No case yet: registered, or payment done once the unit paid.
        Assert.Equal("Registered", await NameAsync(conn, tx, null, null, paid: null));
        Assert.Equal("Payment done", await NameAsync(conn, tx, null, null, paid: 1));
        // A status 6 with a certificate record is certified in every flow.
        Assert.Equal("Certified", await NameAsync(conn, tx, 6, LevelFlows.DesktopOnsite, certificateNo: "ZED/S/1"));
        Assert.Equal("Certified", await NameAsync(conn, tx, 6, LevelFlows.DesktopRemote, phase: "CERTIFIED"));
        Assert.Equal(CaseStatusNames.Standard(6, LevelFlows.DesktopOnsite), await NameAsync(conn, tx, 6, LevelFlows.DesktopOnsite, phase: "PENDING"));

        // The Admin's wording (Administration -> Texts) comes first; an empty one keeps the standard.
        await conn.ExecuteAsync("INSERT INTO dbo.V4ContentBlocks (BlockKey, Enabled, BodyHtml, UpdatedBy) VALUES ('staff.caseStatus.onsiteScheduled.label', 1, N' Site visit fixed ', 'TEST'), ('staff.caseStatus.remoteScheduled.label', 1, N'  ', 'TEST'), ('staff.caseStatus.other.label', 1, N'Code {code}', 'TEST');", transaction: tx);
        Assert.Equal("Site visit fixed", await NameAsync(conn, tx, 8, LevelFlows.DesktopOnsite));
        Assert.Equal(CaseStatusNames.Standard(8, LevelFlows.Remote), await NameAsync(conn, tx, 8, LevelFlows.Remote));
        Assert.Equal("Code 42", await NameAsync(conn, tx, 42, LevelFlows.Desktop));
        await tx.RollbackAsync();
    }
}
