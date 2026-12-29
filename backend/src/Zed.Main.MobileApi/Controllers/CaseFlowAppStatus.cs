using System.Data.Common;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-18 (the user: "Whatever admin login said, you have to follow that … If desktop only, it will be desktop only."):
/// each level's card in the MSME app lists its case's own steps. The app read the steps from the level's current flow (portal
/// api/public/levels), so a Silver / Gold case taken as Desktop only showed a visit step, and a case taken before the Admin
/// changed the flow showed the new flow's steps. <c>assessmentFlow</c> is now the case's flow (MsmeCertifications.AssessmentFlow,
/// taken from Admin at its final submit, migration 0117) on Bronze, Silver, Gold, ZED-X and every level the Admin added; left
/// out (the app then uses the level's flow) before the case has one. The scales (status values) are unchanged.
/// 2026-12-29 (the user's rule 31): and the certificate's status as the portal shows it (<c>certificateStatus</c>).
/// </summary>
internal static class CaseFlowAppStatus
{
    public sealed record Row(string? Certification, string? AssessmentFlow, string? CertificateStatus = null);

    /// <summary>The latest record of each level of the unit (renewal and rejected copies have their own ZED ID suffix).</summary>
    /// <remarks>
    /// CertificateStatus: Zed.Portal CertificateValidity.Status in SQL: UPGRADED for good (the old "Gold Certified" phase too), else
    /// dbo.FN_V4_CERTIFICATE_STATUS (migration 0230); only for a certified record (16, or 6 with its desktop certificate or phase).
    /// </remarks>
    internal const string Sql = """
        SELECT f.Certification, f.AssessmentFlow, f.CertificateStatus FROM (
            SELECT c.Certification, c.AssessmentFlow,
                CASE WHEN c.CertificationStatusDate IS NULL OR NOT (c.CertificationStatus = 16 OR (c.CertificationStatus = 6 AND (c.DaCertificateNo IS NOT NULL
                          OR ISNULL(c.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))) THEN NULL
                     WHEN UPPER(LTRIM(RTRIM(c.CertificationPhase))) IN ('UPGRADED', 'GOLD CERTIFIED', 'SILVER CERTIFIED') THEN 'UPGRADED'
                     ELSE dbo.FN_V4_CERTIFICATE_STATUS(c.Certification, c.CertificationPhase, c.CertificationStatusDate) END AS CertificateStatus,
                ROW_NUMBER() OVER (PARTITION BY c.Certification ORDER BY c.Id DESC) AS Rn
            FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId) f
        WHERE f.Rn = 1;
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
            log.LogWarning(ex, "Case flows not read for {ZedId} (is migration 0117 applied?)", zedId);
            return [];
        }
    }

    /// <summary>Sets each level's <c>assessmentFlow</c> from its case (a flow the app knows only) and its <c>certificateStatus</c>.</summary>
    public static void Apply(MsmeStatus status, IReadOnlyList<Row> rows)
    {
        foreach (var r in rows)
        {
            var code = r.Certification?.Trim();
            var flow = Flows.FirstOrDefault(f => Same(r.AssessmentFlow, f));
            if (string.IsNullOrEmpty(code)) continue;
            foreach (var d in DetailsOf(status, code))
            {
                if (flow is not null) d.assessmentFlow = flow;
                d.certificateStatus = string.IsNullOrWhiteSpace(r.CertificateStatus) ? null : r.CertificateStatus.Trim();
            }
        }
    }

    internal static IEnumerable<CertificationDetails> DetailsOf(MsmeStatus s, string code)
    {
        if (Same(code, "Bronze") && s.bronze is { } b) yield return b;
        if (Same(code, "Silver") && s.silver is { } sv) yield return sv;
        if (Same(code, "Gold") && s.gold is { } g) yield return g;
        if (Same(code, "ZEDX") && s.zedx is { } x) yield return x;
        foreach (var l in s.levels ?? []) if (Same(l.code, code)) yield return l;
    }

    /// <summary>The flows of migration 0117 (as Zed.Portal CaseFlows).</summary>
    internal static readonly string[] Flows = ["Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite"];

    private static bool Same(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);

    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, MsmeStatus status, ILogger log, CancellationToken ct) =>
        Apply(status, await ReadAsync(db, zedId, log, ct));
}
