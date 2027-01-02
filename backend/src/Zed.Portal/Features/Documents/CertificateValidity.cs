namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-18 (Admin review V1 / V8 / N3: one rule for valid / expired / suspended / withdrawn everywhere): a certificate is
/// valid through the day "certified on + the level's validity" (Administration → Certification Levels, ValidityMonths), by date,
/// not by the time of day; WITHDRAWN and SUSPENDED come from the record's phase. An EXPIRED flag left on a certificate that is
/// still in its validity (the old 3-year job) does not count.
/// </summary>
/// <remarks>
/// 2026-12-29 (the user's rule 31: "My old certificate will discontinue since I have upgraded, and it will show upgraded"): two
/// reads, on purpose. <see cref="Status"/> is the status SHOWN: UPGRADED for good, also after the certificate's own last day.
/// <see cref="StatusSql"/> (dbo.FN_V4_CERTIFICATE_STATUS, migration 0230) is the one the DECISIONS read (payments, renewal,
/// surveillance, benefits, the lower-level lock, the expiry job): there an upgraded certificate past its last day counts as
/// EXPIRED, so it opens nothing of its own.
/// </remarks>
public static class CertificateValidity
{
    public const string Active = "ACTIVE";
    public const string Expired = "EXPIRED";
    public const string Suspended = "SUSPENDED";
    public const string Withdrawn = "WITHDRAWN";
    /// <summary>Replaced by a higher level's certificate while it was still valid (migration 0299).</summary>
    public const string Upgraded = "UPGRADED";
    /// <summary>The QR page only: the unit was blocked as shifted to a new location; the certificate was issued for the old one (migration 0326).</summary>
    public const string Shifted = "SHIFTED";

    /// <summary>The last day the certificate is valid: the certification day plus the level's months.</summary>
    public static DateTime ValidTill(DateTime certifiedOn, int validityMonths) => certifiedOn.Date.AddMonths(validityMonths);

    /// <summary>The validity is over (the day after <see cref="ValidTill"/> has come).</summary>
    public static bool IsPast(DateTime validTill, DateTime today) => today.Date > validTill.Date;

    /// <summary>
    /// The status shown for a certified record: WITHDRAWN and UPGRADED (phase, whatever the date), EXPIRED (by date), SUSPENDED
    /// (phase), else the phase itself (ACTIVE, ...; none or a stale EXPIRED flag: ACTIVE).
    /// </summary>
    public static string Status(string? phase, DateTime validTill, DateTime today)
    {
        var p = (phase ?? "").Trim().ToUpperInvariant();
        if (p == Withdrawn) return Withdrawn;
        if (IsUpgraded(p)) return Upgraded;
        if (IsPast(validTill, today)) return Expired;
        if (p == Suspended) return Suspended;
        return p is "" or Expired ? Active : p;
    }

    /// <summary>UPGRADED, or the old portal's phase that named the new level ("Gold Certified").</summary>
    public static bool IsUpgraded(string? phase) => (phase ?? "").Trim().ToUpperInvariant() is Upgraded or "GOLD CERTIFIED" or "SILVER CERTIFIED";

    /// <summary>SQL: the phase as the staff lists show it (the old "Gold Certified" is UPGRADED), as migration 0299 writes it in their procedures.</summary>
    public static string ShownPhaseSql(string column) =>
        $"CASE WHEN {column} IN ('Gold Certified', 'Silver Certified') THEN 'UPGRADED' ELSE {column} END";

    /// <summary>SQL: the record's status for a decision (C = dbo.MsmeCertifications), for the queries of main's database; not for display (see the remarks).</summary>
    public const string StatusSql = "dbo.FN_V4_CERTIFICATE_STATUS(C.Certification, C.CertificationPhase, C.CertificationStatusDate)";
}
