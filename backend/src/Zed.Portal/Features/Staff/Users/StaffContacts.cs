using Dapper;
using Zed.Core.Data;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-24 (Master Admin audit, approved): a new agency (consultant organisation) or assessor (consultant, technical expert) was
/// saved with the e-mail address and mobile number of an existing one, so mails and OTPs of two logins went to one person; the
/// Operation Admins already refused it. An agency is compared with every agency of the portal, an assessor with the active assessors
/// (someone blocked at one agency may join another). The incentive verification agencies and their officers (main) are left out.
/// Checked for a new account and for a changed address or number only. 2027-01-02 (rule 81): the same person's logins with other
/// agencies (<see cref="AssessorPeople"/>) have that person's own address and number: they are left out.
/// </summary>
internal static class StaffContacts
{
    public const string EmailTaken = "This e-mail address is already used by another login. Please enter another one.";
    public const string MobileTaken = "This mobile number is already used by another login. Please enter another one.";

    internal const string Sql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(CreatedBy)) AS CreatedBy, " +
        "CAST(CASE WHEN LTRIM(RTRIM(Email)) = @Email THEN 1 ELSE 0 END AS bit) AS SameEmail FROM dbo.Users " +
        "WHERE RoleId IN @Roles AND (@ActiveOnly = 0 OR IsActive = 1) AND (@Except IS NULL OR UserId <> @Except) " +
        "AND ((@Email IS NOT NULL AND LTRIM(RTRIM(Email)) = @Email) OR (@MobileNo IS NOT NULL AND LTRIM(RTRIM(MobileNo)) = @MobileNo));";

    public sealed class Row
    {
        public string? UserId { get; init; }
        public string? CreatedBy { get; init; }
        public bool SameEmail { get; init; }
    }

    /// <summary>The new value when it differs from the stored one, else null (not checked).</summary>
    public static string? Changed(string? stored, string? value) =>
        string.Equals(stored?.Trim() ?? "", value?.Trim() ?? "", StringComparison.OrdinalIgnoreCase) ? null : value;

    /// <summary>The message that refuses the e-mail address or mobile number (null = not checked), or null when both are free.</summary>
    public static async Task<string?> TakenAsync(ISqlExecutor db, UserRole role, string? email, string? mobileNo, string? exceptUserId, ILogger log, CancellationToken ct,
        IReadOnlySet<string>? samePerson = null)
    {
        static DbString Text(string? v, int length) => new() { Value = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Length = length };
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(mobileNo)) return null;
        var agency = role == UserRole.Agency;
        var rows = await db.QuerySqlAsync<Row>(Sql, new
        {
            Roles = agency ? new[] { (int)UserRole.Agency } : [(int)UserRole.DesktopAssessor, 33], ActiveOnly = agency ? 0 : 1,
            Except = Text(exceptUserId, 50), Email = Text(email, 256), MobileNo = Text(mobileNo, 20),
        }, ct);
        if (samePerson is not null) rows = rows.Where(r => !samePerson.Contains(r.UserId ?? "")).ToList();
        if (rows.Count == 0) return null;
        // Users.AgencyKind is main's: none on the other portals.
        var incentive = await global::Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.IdsAsync(db, log, ct);
        var taken = rows.Where(r => !incentive.Contains(r.UserId ?? "") && !incentive.Contains(r.CreatedBy ?? "")).ToList();
        return taken.Count == 0 ? null : taken.Any(r => r.SameEmail) ? EmailTaken : MobileTaken;
    }
}
