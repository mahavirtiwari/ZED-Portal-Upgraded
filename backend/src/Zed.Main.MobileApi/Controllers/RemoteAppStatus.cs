using System.Data.Common;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-29 (the user, old-versus-new rule 33): the Remote Assessment step of every level in the MSME app. SP_APP_MSME_STATUS
/// works out SilverRemoteStatus only (GoldRemoteStatus is a fixed 0, from when Gold was never remote; ZED-X and the levels the
/// Admin added have none; Bronze got its own on 2026-11-15), so a unit whose Gold or ZED-X case runs remotely never saw the step
/// and could not send its selfie. A remote case of any level now gives the same scale: 1 while the remote assessment is open
/// (status 9), 2 after it. A case that is not remote keeps the value it had.
/// </summary>
internal static class RemoteAppStatus
{
    public sealed record Row(string? Certification, int CertificationStatus, string? ModeOfAssessment);

    /// <summary>The latest record of each level of the unit (as <see cref="CaseFlowAppStatus.Sql"/>).</summary>
    internal const string Sql = """
        SELECT r.Certification, r.CertificationStatus, r.ModeOfAssessment FROM (
            SELECT c.Certification, ISNULL(c.CertificationStatus, 0) AS CertificationStatus, c.ModeOfAssessment,
                   ROW_NUMBER() OVER (PARTITION BY c.Certification ORDER BY c.Id DESC) AS Rn
            FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId) r
        WHERE r.Rn = 1;
        """;

    public static async Task<IReadOnlyList<Row>> ReadAsync(ISqlExecutor db, string? zedId, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return [];
        try
        {
            return await db.QuerySqlAsync<Row>(Sql, new { ZedId = zedId }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Remote assessments not read for {ZedId}", zedId);
            return [];
        }
    }

    public static void Apply(MsmeStatus status, IReadOnlyList<Row> rows)
    {
        foreach (var r in rows)
        {
            var remote = BronzeVisitAppStatus.RemoteStatus(r.ModeOfAssessment, r.CertificationStatus);
            if (remote == "0" || string.IsNullOrWhiteSpace(r.Certification)) continue;
            foreach (var d in CaseFlowAppStatus.DetailsOf(status, r.Certification.Trim())) d.remoteStatus = remote;
        }
    }

    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, MsmeStatus status, ILogger log, CancellationToken ct) =>
        Apply(status, await ReadAsync(db, zedId, log, ct));
}
