using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-23 (the user, closing NC 1 of a Bronze case in the ZED MSME app: "I am not able to see any site exterior picture. Then why
/// it is showing?"): the close of an NC round (SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT, migration 0268) asks for site exterior photos
/// exactly where the app lists them (SP_APP_MSME_GET_NC_DETAILS_BY_TYPE), on a real database (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE), inside a transaction that is rolled back.
/// </summary>
[Collection("NC procedures")]   // one at a time with NcByCaseFlowDbTests: both write the same tables
public sealed class NcCloseSiteExteriorDbTests
{
    private const string ZedId = "ZEDMNCSITE1", Level = "Bronze";

    private static async Task<SqlConnection?> OpenAsync()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        return conn;
    }

    /// <summary>A Bronze case in an open NC round: the desktop's and the visit's verdicts on the round-0 photos, and the last reply's.</summary>
    private static Task CaseAsync(SqlConnection conn, SqlTransaction tx, string flow, int round, string desktop, string? visit, string? lastReply) =>
        conn.ExecuteAsync("""
            INSERT INTO dbo.MsmeCertifications (ZedId, Certification, AssessmentFlow, CertificationStatus, NcCount, NcStatus, Nc1Status, Nc2Status, IsSaVerified)
            VALUES (@ZedId, @Level, @Flow, CASE WHEN @Flow = 'Desktop' THEN 4 ELSE 14 END, @Round, 1, CASE WHEN @Round = 1 THEN 1 ELSE 2 END, CASE WHEN @Round = 2 THEN 1 END, @Visit);
            INSERT INTO dbo.MsmePhotos (ZedId, Certification, PhotoType, Name, PhotoId, PhotoExtension, NcCount, IsVerified)
            VALUES (@ZedId, @Level, 'SiteExteriorPhotos', 'SiteExteriorPhotos', 'da0', 'jpg', 0, @Desktop);
            IF @Flow <> 'Desktop'
                INSERT INTO dbo.SaPhotos (ZedId, Certification, PhotoType, Name, PhotoId, PhotoExtension, NcCount, IsVerified)
                VALUES (@ZedId, @Level, 'SiteExteriorPhotos', 'SiteExteriorPhotos', 'sa0', 'jpg', 0, @Visit);
            IF @Round = 2 AND @LastReply IS NOT NULL
                INSERT INTO dbo.MsmePhotos (ZedId, Certification, PhotoType, Name, PhotoId, PhotoExtension, NcCount, IsVerified)
                VALUES (@ZedId, @Level, 'SiteExteriorPhotos', 'SiteExteriorPhotos', 'nc1', 'jpg', 1, @LastReply);
            """, new { ZedId, Level, Flow = flow, Round = round, Desktop = desktop, Visit = visit, LastReply = lastReply }, tx);

    private static async Task<bool> ListedAsync(SqlConnection conn, SqlTransaction tx, int round)
    {
        using var sets = await conn.QueryMultipleAsync("dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE",
            new { ZedId, NcCount = round, CertificationType = Level }, tx, commandType: CommandType.StoredProcedure);
        return (await sets.ReadAsync()).Any();
    }

    private static async Task<(string Allow, string Message)> CloseAsync(SqlConnection conn, SqlTransaction tx)
    {
        var row = (IDictionary<string, object?>)await conn.QuerySingleAsync("dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT",
            new { ZedId, CertificationType = Level }, tx, commandType: CommandType.StoredProcedure);
        return (Convert.ToString(row["AllowFinalSubmit"])!, Convert.ToString(row["ErrorMessage"])!);
    }

    [Theory]
    // NC 1 of a case with a visit is the visit's own: the desktop's 'No' is not asked again (the user's case).
    [InlineData("DesktopOnsite", 1, "No", "Yes", null, false)]
    [InlineData("DesktopRemote", 1, "No", "Yes", null, false)]
    [InlineData("DesktopOnsite", 1, "No", null, null, false)]
    [InlineData("DesktopOnsite", 1, "Yes", "No", null, true)]
    [InlineData("DesktopRemote", 1, "No", "No", null, true)]
    [InlineData("Onsite", 1, "Yes", "No", null, true)]
    // A Desktop only case: the desktop's.
    [InlineData("Desktop", 1, "No", null, null, true)]
    [InlineData("Desktop", 1, "Yes", null, null, false)]
    // From NC 2: the last reply the lead found 'No'.
    [InlineData("DesktopOnsite", 2, "No", "No", "No", true)]
    [InlineData("DesktopOnsite", 2, "No", "No", "Yes", false)]
    [InlineData("Desktop", 2, "No", null, "No", true)]
    [InlineData("Desktop", 2, "No", null, "Yes", false)]
    public async Task The_close_asks_for_site_exterior_photos_only_where_the_app_lists_them(
        string flow, int round, string desktop, string? visit, string? lastReply, bool asked)
    {
        await using var conn = await OpenAsync();
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        await CaseAsync(conn, tx, flow, round, desktop, visit, lastReply);

        Assert.Equal(asked, await ListedAsync(conn, tx, round));
        var before = await CloseAsync(conn, tx);
        Assert.Equal(asked ? ("0", $"Site Exterior for NC {round} is not synced. Please review.") : ("1", ""), before);

        if (asked)
        {
            // The unit's photos are taken by the server, and the round closes.
            await conn.ExecuteAsync("""
                DECLARE @P dbo.DynamicPhotoList2;
                INSERT INTO @P (PhotoId, Name, PhotoType) VALUES ('reply1', 'SiteExteriorPhotos', 'jpg');
                EXEC dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR @ZedId = @ZedId, @RefId = 'T', @CertificationType = @Level, @MsmeRemarks = 'New photo', @SiteExteriorPhotos = @P;
                """, new { ZedId, Level }, tx);
            Assert.Equal(("1", ""), await CloseAsync(conn, tx));
        }

        // The close itself: the round is answered and goes to the assessor.
        await conn.ExecuteAsync("dbo.SP_APP_MSME_FINAL_SUBMIT", new { ZedId, RefId = "T", CertificationType = Level }, tx, commandType: CommandType.StoredProcedure);
        Assert.Equal((2, 2), await conn.QuerySingleAsync<(int, int)>(
            "SELECT CAST(NcStatus AS int), CAST(CASE @Round WHEN 1 THEN Nc1Status ELSE Nc2Status END AS int) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level",
            new { ZedId, Level, Round = round }, tx));
        tx.Rollback();
    }
}
