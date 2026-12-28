using Zed.Core.Data;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-29 (the user: "For uptake of handholding, existing certificate active must be there. If it is suspended or withdrawn,
/// he cannot take any benefits of the scheme, either handholding, financial assistance, technology upgradation, stock market,
/// whatever benefit in the system"): the unit's current certificate is the one of the highest level it was ever certified at
/// (Administration → Certification Levels), the copy kept while a level is renewed (ZedId_R_n) included: the old certificate
/// stands until its expiry. While it is suspended, withdrawn or expired (<see cref="CertificateValidity"/>) no handholding and no
/// claim can be started, whatever a lower certificate says. "Further, if the applicant started the handholding or applied for any
/// incentives, after that the certificate is suspended or withdrawn, do not stop the process": what was started goes on.
/// </summary>
public static class CurrentCertificate
{
    /// <summary>SQL (C = dbo.MsmeCertifications): a certified record, the rule of migration 0079 (<see cref="DocumentLevels.IsCertifiedRecord"/>).</summary>
    public const string CertifiedRecordSql =
        "(C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))";

    /// <summary>SQL (C): the unit's own records and the copies kept while a level is renewed, not a rejected case (ZedId_D_n).</summary>
    public const string OfUnitSql = "(C.ZedId = @ZedId OR C.ZedId LIKE @ZedId + '[_]R[_]%')";

    /// <summary>SQL (C): the highest level first (the Admin's order), the unit's own record before a copy, then the latest.</summary>
    public const string OrderSql =
        "ISNULL((SELECT TOP (1) S.OrderNo FROM dbo.SectionTypes S WHERE S.SectionType = C.Certification AND S.IsCertificationLevel = 1), " +
        "CASE C.Certification WHEN 'ZEDX' THEN 40 WHEN 'Gold' THEN 30 WHEN 'Silver' THEN 20 ELSE 10 END) DESC, " +
        "CASE WHEN C.ZedId = @ZedId THEN 0 ELSE 1 END, C.CertificationStatusDate DESC, C.Id DESC";

    /// <summary>The current certificate (@ZedId); no row when the unit was never certified.</summary>
    public const string Sql =
        "SELECT TOP (1) C.Certification AS Level, " + CertificateValidity.StatusSql + " AS Status FROM dbo.MsmeCertifications C " +
        "WHERE " + OfUnitSql + " AND " + CertifiedRecordSql + " AND (C.Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX') " +
        "OR EXISTS (SELECT 1 FROM dbo.SectionTypes T WHERE T.SectionType = C.Certification AND T.IsCertificationLevel = 1)) " +
        "ORDER BY " + OrderSql;

    /// <summary>One row of <see cref="Sql"/>: the level and its status by the one validity rule.</summary>
    public sealed record Row(string? Level, string? Status)
    {
        public bool Inactive => IsInactive(Status);
    }

    public static async Task<Row?> ReadAsync(ISqlExecutor db, string zedId, CancellationToken ct) =>
        (await db.QuerySqlAsync<Row>(Sql, new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct)).FirstOrDefault();

    /// <summary>Suspended, withdrawn or expired: nothing new can be started.</summary>
    public static bool IsInactive(string? status) =>
        status?.Trim().ToUpperInvariant() is CertificateValidity.Suspended or CertificateValidity.Withdrawn or CertificateValidity.Expired;

    /// <summary>Why nothing new can be started, for the unit ("Your Silver certificate is suspended. ..."); null while the certificate is active.</summary>
    /// <param name="what">What opens again, as the subject of the second sentence ("Handholding support").</param>
    public static string? Refusal(string? level, string? status, string what)
    {
        var name = LevelRegistry.NameOf(LevelRegistry.Canonical(level) ?? level?.Trim() ?? "");
        return status?.Trim().ToUpperInvariant() switch
        {
            CertificateValidity.Suspended => $"Your {name} certificate is suspended. {what} opens again once the certificate is active.",
            CertificateValidity.Withdrawn => $"Your {name} certificate has been withdrawn. {what} opens again once your unit is certified again.",
            CertificateValidity.Expired => $"Your {name} certificate has expired. {what} opens again once your unit is certified again.",
            _ => null,
        };
    }
}
