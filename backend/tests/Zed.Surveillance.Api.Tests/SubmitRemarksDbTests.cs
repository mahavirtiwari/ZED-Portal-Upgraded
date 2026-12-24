using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Remote;

namespace Zed.Surveillance.Api.Tests;

/// <summary>
/// 2026-12-24 (full application run, migration 0281): a requirement with checkpoints is complete with its checkpoints' remarks, so a
/// "No" without remarks of the requirement itself does not stop the final submit of a surveillance round, on the meeting link (the
/// procedure) or onsite (OnsiteVisitConfirmSql); a requirement without checkpoints still needs its own. On ZED_SURVEILLANCE next to
/// ZED_TEST_SQL's main database, rolled back.
/// </summary>
public sealed class SubmitRemarksDbTests
{
    private const string Zed = "ZEDMREMARKS1", Refusal = "Please provide remarks for the parameters with SaConformance as \"No\"";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_requirement_without_checkpoints_needs_its_own_remarks(bool checkpoints)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        await using var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("""
            INSERT dbo.MsmeRequirements (ZedId, SectionType, SectionCode, RequirementCode, NcCount, SaConformance) VALUES (@Zed, 'Silver', '1', '1', 0, 'No');
            INSERT dbo.Meetings (ZedId, CertificationType, MeetingType, FieldComments) VALUES (@Zed, 'Silver', 'Open Meeting', 'Held'), (@Zed, 'Silver', 'Close Meeting', 'Held');
            INSERT dbo.MeetingParticipants (ZedId, CertificationType, MeetingType, Name)
            VALUES (@Zed, 'Silver', 'Open Meeting', 'A'), (@Zed, 'Silver', 'Open Meeting', 'B'), (@Zed, 'Silver', 'Close Meeting', 'A'), (@Zed, 'Silver', 'Close Meeting', 'B');
            INSERT dbo.SaPhotos (ZedId, Certification, PhotoType) VALUES (@Zed, 'Silver', 'Open Meeting'), (@Zed, 'Silver', 'Close Meeting');
            INSERT dbo.MeetingRecordingLinks (ZedId, CertificationType) VALUES (@Zed, 'Silver');
            """, new { Zed }, tx);
        if (checkpoints)
            await conn.ExecuteAsync("INSERT dbo.MsmeOptions (ZedId, SectionType, SectionCode, RequirementCode, NcCount) VALUES (@Zed, 'Silver', '1', '1', 0);", new { Zed }, tx);

        var expected = checkpoints ? null : Refusal;
        Assert.Equal(expected, await conn.ExecuteScalarAsync<string?>(RemoteAssessmentController.OnsiteVisitConfirmSql, new { ZedId = Zed, Certification = "Silver" }, tx));
        var row = await conn.QueryFirstAsync("EXEC dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT @ZedId, 'Silver'", new { ZedId = Zed }, tx);
        Assert.Equal(expected ?? "", (string)row.ErrorMessage);
    }
}
