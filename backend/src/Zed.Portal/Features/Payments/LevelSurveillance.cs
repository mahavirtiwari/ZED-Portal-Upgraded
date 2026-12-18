using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Payments;

/// <summary>
/// Surveillance of V4 levels (ZED-X; migrations 0032 / 0033). The legacy procedures that open, price and record a
/// surveillance name Bronze, Silver and Gold; for the other levels:
/// <list type="bullet">
/// <item>whether the unit may pay now (<see cref="StatusSql"/>): certified (status 16), a surveillance round opened by
/// SP_V4_LEVEL_SURVEILLANCE_SCHEDULE (EnableSurveillance1), not expired or withdrawn, and Msme.IsSur{Level}PaymentDone not
/// set; the dashboard shows the SURVEILLANCE box from the same row, as SP_MSME_GET_DETAILS's {Level}DashboardSurStatus;</item>
/// <item>after a recorded payment, ZED_SURVEILLANCE's SP_V4_SURVEILLANCE_PAID (payment flags, NIC sector-wise questionnaire,
/// minimum parameters), which the legacy payment procedures do not do for these levels.</item>
/// </list>
/// The fee rows are ZED_SURVEILLANCE's AssessmentFee rows of the level (0033: Gold's, Rs. 25,000).
/// </summary>
public static class LevelSurveillance
{
    public static bool IsV4(string level) => Certifications.CanonicalApplicable(level) is { } c && !Certifications.Paid.Contains(c);

    public sealed record StatusRow(int? Round, string? Phase, bool Paid);

    /// <summary>The level comes from <see cref="Certifications.Applicable"/> only, so it can name the payment column.
    /// 2026-11-08: a V4 level assessed at the desktop only is certified at status 6 with its DaCertificateNo (as Bronze).</summary>
    internal static string StatusSql(string level) =>
        // 2026-12-18 (Admin review V1): the phase by the one validity rule (Documents.CertificateValidity, migration 0230).
        $"SELECT TOP 1 C.EnableSurveillance1 AS Round, {Documents.CertificateValidity.StatusSql} AS Phase, CAST(ISNULL(M.[IsSur{level}PaymentDone], 0) AS bit) AS Paid " +
        "FROM dbo.MsmeCertifications C JOIN dbo.Msme M ON M.ZedId = C.ZedId " +
        // 2026-11-15: the certified record whichever way it was certified (the level's flow may have changed since).
        "WHERE C.ZedId = @ZedId AND C.Certification = @Level " +
        "AND ((C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL) OR (C.CertificationStatus = 16 AND C.SaCertificateNo IS NOT NULL)) ORDER BY C.Id DESC;";
        // (With their certificate numbers, as this query had them before: the surveillance needs the certificate's number.)

    /// <summary>The surveillance box: 1 once a round is open on a live certificate (as {Level}DashboardSurStatus), else 0.</summary>
    public static int DashboardStatus(StatusRow? r) =>
        r is { Round: >= 1 } && r.Phase is not ("EXPIRED" or "WITHDRAWN") ? 1 : 0;

    /// <summary>The surveillance fee can be paid now.</summary>
    public static bool PaymentOpen(StatusRow? r) => DashboardStatus(r) == 1 && !r!.Paid;

    public static async Task<StatusRow?> StatusAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        if (!IsV4(level)) return null;
        try
        {
            return (await db.QuerySqlAsync<StatusRow>(StatusSql(Certifications.CanonicalApplicable(level)!), new { ZedId = zedId, Level = level }, ct))
                .FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Surveillance status of {ZedId} {Level} not read (are migrations 0029 / 0032 applied?)", zedId, level);
            return null;
        }
    }

    /// <summary>The level's recorded surveillance payments (ZED_SURVEILLANCE MsmePaymentInfo); a recorded round adds a row.</summary>
    internal const string PaymentsSql =
        "SELECT COUNT(*) FROM ZED_SURVEILLANCE.dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND Certification = @Certification;";

    /// <summary>
    /// The count of <see cref="PaymentsSql"/>. The legacy status procedure answers "not open" for V4 levels whatever happened,
    /// so the zero-amount checkout compares this before and after the procedure to know that the round was recorded.
    /// </summary>
    public static async Task<int> PaymentsAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(PaymentsSql, new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault();

    /// <summary>2026-12-18: the round's own steps (ZED_SURVEILLANCE migration 0215, stamped by SP_V4_SURVEILLANCE_PAID).</summary>
    internal const string RoundFlowSql =
        "SELECT TOP 1 AssessmentFlow FROM ZED_SURVEILLANCE.dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    /// <summary>
    /// 2026-12-18 (Admin review): the surveillance round is on the old desktop steps (begun so before 0215); every other round is
    /// the Admin's visit (Remote / Onsite). Read through main's connection; unreadable (before 0215) = a visit.
    /// </summary>
    public static async Task<bool> RoundOnDesktopAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            return CertLevels.SurveillanceRounds.IsDesktop((await db.QuerySqlAsync<string?>(RoundFlowSql, new { ZedId = zedId, Certification = level }, ct)).FirstOrDefault());
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Surveillance round flow of {ZedId}/{Level} not read (is ZED_SURVEILLANCE migration 0215 applied?)", zedId, level);
            return false;
        }
    }

    internal const string PaidSql ="EXEC ZED_SURVEILLANCE.dbo.SP_V4_SURVEILLANCE_PAID @ZedId = @ZedId, @Certification = @Certification;";

    /// <summary>
    /// After a recorded surveillance payment; a failure is logged and does not undo the payment. Every level since
    /// 2026-11-16 (migration 0093): Bronze, Silver and Gold rounds leave out the parameters the Admin disabled; the V4
    /// levels also get their flags and NIC sector-wise questionnaire (0033).
    /// </summary>
    public static async Task PaidAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(PaidSql, new { ZedId = zedId, Certification = level }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_V4_SURVEILLANCE_PAID failed for {ZedId}/{Level} (is migration 0033 applied?)", zedId, level);
        }
    }
}
