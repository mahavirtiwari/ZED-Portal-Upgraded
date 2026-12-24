using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-24 (full application run): after a passed surveillance My Documents (web and app) lists the surveillance certificate
/// in place of the first one. SP_MSME_GET_MY_DOCUMENTS does that for Silver and Gold; for Bronze only when the surveillance ended
/// at the desktop (the old Bronze steps), and it does not know ZED-X and the levels the Admin added.
/// </summary>
public static class SurveillanceCertificates
{
    public const string Sql =
        "SELECT Certification, CAST(CASE WHEN CertificationStatus = 6 THEN 1 ELSE 0 END AS bit) AS AtDesktop " +
        "FROM ZED_SURVEILLANCE.dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification NOT IN ('Silver', 'Gold') " +
        "AND ((CertificationStatus = 16 AND SaCertificateNo IS NOT NULL) OR (CertificationStatus = 6 AND DaCertificateNo IS NOT NULL));";

    public sealed record Row(string Certification, bool? AtDesktop = null);

    /// <summary>Changes the certificates row (level → path); a level without a certificate on main stays without one.</summary>
    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?>? certificates, ILogger? log, CancellationToken ct)
    {
        if (certificates is null || string.IsNullOrWhiteSpace(zedId)) return;
        IReadOnlyList<Row> rounds;
        try
        {
            rounds = await db.QuerySqlAsync<Row>(Sql, new { ZedId = zedId.Trim() }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log?.LogWarning(ex, "The surveillance certificates of {ZedId} could not be read; My Documents lists the first ones", zedId);
            return;
        }
        foreach (var round in rounds)
            if (certificates.Keys.FirstOrDefault(k => string.Equals(k, round.Certification?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } level
                && certificates[level] is string { Length: > 0 })
                certificates[level] = $"Surveillance/Certificates/{(round.AtDesktop == true ? "DA" : "SA")}/{zedId.Trim()}/{level}.pdf";
    }
}
