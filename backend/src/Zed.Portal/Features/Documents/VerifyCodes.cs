using System.Data.Common;
using System.Security.Cryptography;
using Zed.Core.Data;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// The random part of a new certificate's verification code (MsmeCertifications.QrCodeSeqNo, the last part of the printed QR's
/// /Verify/{type}/{code} address). 2026-12-19 (security review L-02): 12 characters instead of 4: the 4 of before gave about
/// 1.5 million codes per level, so with many certificates one guess in a few dozen hit a unit's certificate (name, address,
/// Udyam number) and two units could get the same code. Certificates already issued keep their codes, which still verify.
/// </summary>
public static class VerifyCodes
{
    /// <summary>Lower case and digits without 0 (the characters the 4-character codes used).</summary>
    public const string Characters = "123456789abcdefghijklmnopqrstuvwxyz";

    public const int Length = 12;

    /// <summary>The column and the procedures' parameter (varchar(50)).</summary>
    public const int ColumnWidth = 50;

    /// <summary>The unit's plant id, which main's procedures put in front of the code with the level's digit.</summary>
    public const string PlantSql = "SELECT TOP (1) PlantIdNo FROM dbo.Msme WHERE ZedId = @ZedId;";

    public static string Random(int length = Length) => RandomNumberGenerator.GetString(Characters, length);

    /// <summary>
    /// A new code for a procedure that stores CONCAT(PlantIdNo, level digit, code) (main's and the surveillance host's final
    /// submits): 12 characters, fewer only when a very long plant id would not leave room in the varchar(50) column (never
    /// fewer than the old 4).
    /// </summary>
    public static async Task<string> ForPlantAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        var plant = 0;
        try
        {
            plant = (await db.QuerySqlAsync<string?>(PlantSql, new { ZedId = Staff.Assessment.AssessmentInput.Ansi(zedId) }, ct))
                .FirstOrDefault()?.Length ?? 0;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "{ZedId}: the plant id was not read for the verification code", zedId);
        }
        return Random(Math.Clamp(ColumnWidth - plant - 1, 4, Length));
    }
}
