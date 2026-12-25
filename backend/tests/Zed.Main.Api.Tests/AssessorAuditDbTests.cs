using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-25 (assessor audit, migration 0287) on a real database (ZED_TEST_SQL = the main database), rolled back: a desktop final
/// submit raises the NC only for the submitted level's products; a photo the app sends again replaces itself.
/// </summary>
public sealed class AssessorAuditDbTests
{
    private const string Zed = "ZEDMAUDIT287";

    private static async Task<SqlConnection?> OpenAsync(string procedure)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        if (await conn.ExecuteScalarAsync<int>("SELECT CHARINDEX('V4 0287', OBJECT_DEFINITION(OBJECT_ID(@procedure)))", new { procedure }) > 0) return conn;
        await conn.DisposeAsync();
        return null;
    }

    [Fact]
    public async Task A_bronze_submit_raises_no_nc_on_the_silver_product()
    {
        await using var conn = await OpenAsync("dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT");
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("""
            INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, AssessmentFlow)
                VALUES (@Zed, 'Bronze', 3, 0, 'Desktop'), (@Zed, 'Silver', 3, 0, 'DesktopRemote');
            INSERT dbo.MsmeProducts (ZedId, Certification, ProductName, NcCount, IsVerified) VALUES (@Zed, 'Bronze', 'Bolt', 0, 'No'), (@Zed, 'Silver', 'Nut', 0, 'No');
            """, new { Zed }, tx);
        await conn.ExecuteAsync("dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT", new { ZedId = Zed, CertificationType = "Bronze", AssessorRemarks = "Checked" }, tx,
            commandType: System.Data.CommandType.StoredProcedure);
        var nc = await conn.QueryAsync<string>("SELECT Certification + '/' + ProductName FROM dbo.MsmeProducts WHERE ZedId = @Zed AND NcCount = 1", new { Zed }, tx);
        Assert.Equal(["Bronze/Bolt"], nc);
    }

    [Fact]
    public async Task A_photo_sent_again_is_stored_once()
    {
        await using var conn = await OpenAsync("dbo.SP_APP_SA_SAVE_PHOTOS");
        if (conn is null) return;
        await using var tx = conn.BeginTransaction();
        const string send = """
            DECLARE @p DynamicPhotoList2;
            INSERT @p (PhotoId, Name, PhotoType) VALUES (@Photo, 'x', '.jpg');
            EXEC dbo.SP_APP_SA_SAVE_PHOTOS @ZedId = @Zed, @AssessorId = 'A1', @PhotoType = @Type, @CertificationType = 'Silver', @EvidenceId = @Evidence, @PhotoList = @p;
            """;
        foreach (var (photo, type, evidence) in new[] { ("1", "Evidence", "5"), ("1", "Evidence", "5"), ("2", "Evidence", "5"), ("1", "Evidence", "6"), ("1", "SiteTour", (string?)null), ("1", "SiteTour", null) })
            await conn.ExecuteAsync(send, new { Zed, Photo = photo, Type = type, Evidence = evidence }, tx);
        var rows = await conn.QueryAsync<string>(
            "SELECT CONCAT(PhotoType, '/', ISNULL(EvidenceId, 0), '/', PhotoId) FROM dbo.SaPhotos WHERE ZedId = @Zed ORDER BY 1", new { Zed }, tx);
        Assert.Equal(["Evidence/5/1", "Evidence/5/2", "Evidence/6/1", "SiteTour/0/1"], rows);
    }
}
