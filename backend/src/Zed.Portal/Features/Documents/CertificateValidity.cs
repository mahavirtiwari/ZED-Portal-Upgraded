namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-18 (Admin review V1 / V8 / N3: one rule for valid / expired / suspended / withdrawn everywhere): a certificate is
/// valid through the day "certified on + the level's validity" (Administration → Certification Levels, ValidityMonths), by date,
/// not by the time of day; WITHDRAWN and SUSPENDED come from the record's phase. An EXPIRED flag left on a certificate that is
/// still in its validity (the old 3-year job) does not count. The SQL twin is dbo.FN_V4_CERTIFICATE_STATUS (migration 0230),
/// which the expiry job, payments, the lower-level lock, incentives and My Documents read.
/// </summary>
public static class CertificateValidity
{
    public const string Active = "ACTIVE";
    public const string Expired = "EXPIRED";
    public const string Suspended = "SUSPENDED";
    public const string Withdrawn = "WITHDRAWN";

    /// <summary>The last day the certificate is valid: the certification day plus the level's months.</summary>
    public static DateTime ValidTill(DateTime certifiedOn, int validityMonths) => certifiedOn.Date.AddMonths(validityMonths);

    /// <summary>The validity is over (the day after <see cref="ValidTill"/> has come).</summary>
    public static bool IsPast(DateTime validTill, DateTime today) => today.Date > validTill.Date;

    /// <summary>
    /// The status of a certified record: WITHDRAWN (phase), EXPIRED (by date), SUSPENDED (phase), else the phase itself
    /// (ACTIVE, UPGRADED, ...; none or a stale EXPIRED flag: ACTIVE). Same order as dbo.FN_V4_CERTIFICATE_STATUS.
    /// </summary>
    public static string Status(string? phase, DateTime validTill, DateTime today)
    {
        var p = (phase ?? "").Trim().ToUpperInvariant();
        if (p == Withdrawn) return Withdrawn;
        if (IsPast(validTill, today)) return Expired;
        if (p == Suspended) return Suspended;
        return p is "" or Expired ? Active : p;
    }

    /// <summary>SQL: the record's status by the rule (C = dbo.MsmeCertifications), for the queries of main's database.</summary>
    public const string StatusSql = "dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate)";
}
