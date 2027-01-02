using System.Data.Common;
using Dapper;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives.Agencies;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2027-01-02 (rule 81, the user: "Follow the old rule. A silver gold assessor can be added to multiple agencies. While the bronze
/// assessor will be dedicated to the respective agency and can work for a single agency"): which other agencies an assessor may be
/// active with (<see cref="AssessorPerson"/> says who is the same person).
/// <list type="bullet">
/// <item>Silver, Gold and above: any number of agencies, one login in each.</item>
/// <item>Ticked for Bronze (also together with other levels): one agency only, whichever of the two logins has the tick.</item>
/// <item>The same certificate number twice in one agency, or of somebody with another PAN, stays refused.</item>
/// </list>
/// Checked when an assessor is added or unblocked (by hand, or when its block ends: <see cref="Zed.Core.Security.BlockExpiry"/>),
/// when Bronze is ticked and when a PAN is entered later. People already added stay as they are. Main and Surveillance; consultants
/// keep <see cref="ProfessionalVerification.CertificateInUseAsync"/>. Incentive agencies' verification officers are left out.
/// </summary>
internal static class AssessorPeople
{
    public const string BronzeElsewhere = "This person is an active Bronze assessor of another agency. A Bronze assessor can work for one agency only.";
    public const string BronzeHere = "This person is already active with another agency. A Bronze assessor can work for one agency only, so Bronze cannot be ticked.";
    public const string UnblockBronze = "This person is now active with another agency. A Bronze assessor can work for one agency only, so this login cannot be unblocked.";

    public static string SameAgency(string? userId) => $"This person already has an active login ({userId}) in the same agency.";

    /// <summary>The active assessors with the certificate number or the PAN (either may be null).</summary>
    internal static readonly string OthersSql = $"""
        SELECT U.UserId, U.CreatedBy, UP.Cert, UP.Pan, UP.Bronze,
               CAST(CASE WHEN LTRIM(RTRIM(U.CertificateNo)) = @CertificateNo THEN 1 ELSE 0 END AS bit) AS SameCertificate
        FROM ZEDCS_V2_LIVE.dbo.Users U {AssessorPerson.Identity("U")}
        WHERE U.RoleId = 3 AND U.IsActive = 1 AND (@Except IS NULL OR U.UserId <> @Except)
          AND (LTRIM(RTRIM(U.CertificateNo)) = @CertificateNo OR UP.Pan = @Pan);
        """;

    /// <summary>Who a saved login is.</summary>
    internal static readonly string OfLoginSql =
        $"SELECT TOP (1) LTRIM(RTRIM(U.CertificateNo)) AS CertificateNo, UP.Pan, UP.Bronze, LTRIM(RTRIM(U.CreatedBy)) AS Agency FROM ZEDCS_V2_LIVE.dbo.Users U {AssessorPerson.Identity("U")} WHERE U.UserId = @UserId AND U.RoleId = 3;";

    /// <param name="Agency">The agency it works for (Users.CreatedBy).</param>
    public sealed record Person(string? CertificateNo, string? Pan, bool Bronze, string? Agency);

    private sealed class PersonRow
    {
        public string? CertificateNo { get; init; }
        public string? Pan { get; init; }
        public bool Bronze { get; init; }
        public string? Agency { get; init; }
    }

    public sealed class Other
    {
        public string? UserId { get; init; }
        public string? CreatedBy { get; init; }
        /// <summary>Null when the certificate number is none ("NA").</summary>
        public string? Cert { get; init; }
        public string? Pan { get; init; }
        public bool Bronze { get; init; }
        public bool SameCertificate { get; init; }
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static async Task<Person?> OfLoginAsync(ISqlExecutor db, string userId, CancellationToken ct) =>
        (await db.QuerySqlAsync<PersonRow>(OfLoginSql, new { UserId = Text(userId, 50) }, ct)).FirstOrDefault() is { } r
            ? new Person(string.IsNullOrWhiteSpace(r.CertificateNo) ? null : r.CertificateNo, r.Pan, r.Bronze, r.Agency) : null;

    /// <summary>The other active logins with the person's certificate number or PAN (the incentive agencies' officers left out).</summary>
    public static async Task<IReadOnlyList<Other>> OthersAsync(ISqlExecutor db, Person p, string? exceptUserId, ILogger log, CancellationToken ct)
    {
        if (p.CertificateNo is null && p.Pan is null) return [];
        var rows = await db.QuerySqlAsync<Other>(OthersSql, new { CertificateNo = Text(p.CertificateNo, 50), Pan = Text(p.Pan, 10), Except = Text(exceptUserId, 50) }, ct);
        if (rows.Count == 0) return [];
        var incentive = await IncentiveAgencies.IdsAsync(db, log, ct);
        // An incentive agency's own officer is not a certified assessor either.
        if (incentive.Contains(p.Agency ?? "")) return [];
        return rows.Where(r => !incentive.Contains(r.CreatedBy?.Trim() ?? "")).ToList();
    }

    /// <summary>The certificate number is the other's, but the PANs say it is somebody else (or the number is none: "NA").</summary>
    private static bool SomebodyElse(Person p, Other o) =>
        o.SameCertificate && !Same(o.Pan, p.Pan ?? "-") && (o.Cert is null || (p.Pan is not null && o.Pan is not null));

    /// <summary>Why the person may not be added to <see cref="Person.Agency"/>, or null.</summary>
    public static string? AddRefusal(Person p, IReadOnlyList<Other> others)
    {
        // A second login in the same agency: by the certificate number only. The same PAN with another certificate (a Bronze assessor
        // who now has an assessor certificate) is left to the e-mail and mobile check, as before.
        if (others.FirstOrDefault(o => o.SameCertificate && !SomebodyElse(p, o) && Same(o.CreatedBy, p.Agency)) is { } own) return SameAgency(own.UserId?.Trim());
        if (others.Any(o => SomebodyElse(p, o))) return ProfessionalVerification.AlreadyMapped;
        return ElsewhereRefusal(p, others);
    }

    /// <summary>The Bronze rule alone: active with another agency while either login is ticked for Bronze.</summary>
    public static string? ElsewhereRefusal(Person p, IReadOnlyList<Other> others)
    {
        var elsewhere = Elsewhere(p, others);
        return elsewhere.Any(o => o.Bronze) ? BronzeElsewhere : p.Bronze && elsewhere.Count > 0 ? BronzeHere : null;
    }

    /// <summary>The person's own logins with other agencies.</summary>
    public static IReadOnlyList<Other> Elsewhere(Person p, IReadOnlyList<Other> others) =>
        others.Where(o => !SomebodyElse(p, o) && !Same(o.CreatedBy, p.Agency)).ToList();

    /// <summary>Their user ids: their e-mail address and mobile number are the person's own (<see cref="StaffContacts"/>).</summary>
    public static HashSet<string> Ids(IEnumerable<Other> others) =>
        others.Select(o => o.UserId?.Trim() ?? "").Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a blocked login may not come back, or null. Two Silver/Gold logins with two agencies may both be active.</summary>
    public static async Task<string?> UnblockRefusalAsync(ISqlExecutor db, string userId, ILogger log, CancellationToken ct)
    {
        if (await OfLoginAsync(db, userId, ct) is not { } p) return null;
        var others = await OthersAsync(db, p, userId, log, ct);
        if (others.FirstOrDefault(o => o.SameCertificate && !SomebodyElse(p, o) && Same(o.CreatedBy, p.Agency)) is { } own) return SameAgency(own.UserId?.Trim());
        return ElsewhereRefusal(p, others) is null ? null : UnblockBronze;
    }

    private static DbString Text(string? v, int length) => new() { Value = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Length = length, IsAnsi = true };
}
