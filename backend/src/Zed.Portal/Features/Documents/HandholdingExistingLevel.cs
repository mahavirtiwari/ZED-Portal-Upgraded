using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-17 (handholding test: a unit took Gold at Bronze, was Silver certified and took Gold again; ZED_CONSULTANT's
/// MsmeBasicInformation.LastestCertification is written once, when the unit first comes to handholding, so it still said Bronze):
/// the unit's certificate when a handholding round started, for the reports' "Existing" level. The payment procedure keeps it
/// on the round's milestone rows (ZED_CONSULTANT MsmeCertifications.CertificationLevel, main's LastestCertification at payment),
/// and an earlier round's rows keep theirs under its label (GoldR1). Null when it cannot be read: the caller keeps the old value.
/// </summary>
public static class HandholdingExistingLevel
{
    internal const string Sql =
        "SELECT TOP 1 LTRIM(RTRIM(CertificationLevel)) AS CertificationLevel FROM dbo.MsmeCertifications WITH (NOLOCK) " +
        "WHERE ZedId = @ZedId AND Certification = @Level AND ISNULL(CertificationLevel, '') <> '' ORDER BY NcCount, Id;";

    private sealed class Row
    {
        public string? CertificationLevel { get; init; }
    }

    /// <param name="db">ZED_CONSULTANT.</param>
    /// <param name="level">The stored level of the round (Gold, or an earlier round's label such as GoldR1).</param>
    public static async Task<string?> ReadAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            var value = (await db.QuerySqlAsync<Row>(Sql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault()?.CertificationLevel;
            return DocumentLevels.Level(value);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Existing level of {ZedId} {Level} not read", zedId, level);
            return null;
        }
    }
}
