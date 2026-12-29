using System.Data.Common;
using Dapper;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-30 (the user, old-versus-new rule 49: "View Report opens the report page of the portal"): whether the MSME app shows a
/// level's View Report (<c>report</c> is not empty). The app shows the line only then, and the procedures gave an address for a
/// desktop-certified Bronze at sign-in only: SP_APP_MSME_STATUS (each refresh) always answers '', and Silver, Gold, ZED-X and the
/// levels the Admin added never had one, so most certified units had no View Report. Now every certified level
/// has it, at sign-in and at each refresh; the report of a rejected application stays on the web only (the user, 2026-12-30).
/// The app does not open this address: it asks the portal for a signed one (Msme/AppReportLink), which checks the record again.
/// </summary>
internal static class ReportAppStatus
{
    public sealed record Row(string? Certification);

    /// <summary>
    /// The unit's own records with a report. Certified as DocumentLevels.IsCertifiedRecord: 16, or 6 with its desktop certificate
    /// number or a certification phase (a 6 without either waits for its visit). Not 7 / 17 (partly rejected),
    /// nor 99 (rejected): a rejection whose archiving failed stays on the unit's own row.
    /// </summary>
    internal const string Sql = """
        SELECT r.Certification FROM dbo.MsmeCertifications r
        WHERE r.ZedId = @ZedId AND (r.CertificationStatus = 16
            OR (r.CertificationStatus = 6 AND (NULLIF(LTRIM(RTRIM(r.DaCertificateNo)), '') IS NOT NULL
                OR ISNULL(NULLIF(LTRIM(RTRIM(r.CertificationPhase)), ''), 'PENDING') NOT IN ('PENDING', 'REJECTED'))));
        """;

    /// <summary>The levels whose report the unit can open; null when the records cannot be read.</summary>
    public static async Task<IReadOnlyList<string>?> ReadAsync(ISqlExecutor db, string? zedId, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return null;
        try
        {
            var rows = await db.QuerySqlAsync<Row>(Sql, new { ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 } }, ct);
            return rows.Select(r => r.Certification?.Trim() ?? "").Where(c => c.Length > 0).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Reports of {ZedId} not read for the app", zedId);
            return null;
        }
    }

    /// <summary>Sets each level's <c>report</c>: the web page's address when it has one, else empty.</summary>
    public static void Apply(MsmeStatus status, IReadOnlyList<string> levels)
    {
        foreach (var d in new[] { status.bronze, status.silver, status.gold, status.zedx }.Concat(status.levels ?? []))
            if (d is not null) d.report = "";
        foreach (var level in levels)
            foreach (var d in CaseFlowAppStatus.DetailsOf(status, level))
                d.report = "/msme/report/assessment/" + (LevelRegistry.Canonical(level) ?? level);
    }

    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, MsmeStatus status, ILogger log, CancellationToken ct)
    {
        if (await ReadAsync(db, zedId, log, ct) is { } levels) Apply(status, levels);
    }
}
