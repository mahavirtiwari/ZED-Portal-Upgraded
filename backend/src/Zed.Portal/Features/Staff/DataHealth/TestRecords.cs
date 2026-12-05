using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.DataHealth;

/// <summary>
/// 2026-12-05 (after the Master Admin audit): the "Is test record" tick of Administration → Data health (migration 0139:
/// dbo.Users.IsTestRecord, dbo.PurchaseOrders.IsTestRecord; NULL / 0 = real). A ticked login or PO stays on the lists and screens but
/// is left out of the automatic allotment (main's FN_V4_AGENCY_ELIGIBLE / FN_V4_AGENCY_PO_STOPPED, the C# round robins through
/// <see cref="UserIdsAsync"/>), the dashboards and the MIS counts (the <see cref="RealUser"/> / <see cref="RealPo"/> conditions).
/// The Admin ticks it on main; the surveillance copy of the login gets the same value.
/// </summary>
public static class TestRecords
{
    /// <summary>A real (not test) dbo.Users row; <c>{0}</c> = its alias with the dot ("U.") or empty.</summary>
    public static string RealUser(string alias = "") => $"ISNULL({alias}IsTestRecord, 0) = 0";

    /// <summary>A real (not test) dbo.PurchaseOrders row.</summary>
    public static string RealPo(string alias = "") => $"ISNULL({alias}IsTestRecord, 0) = 0";

    internal const string UserIdsSql = "SELECT LTRIM(RTRIM(UserId)) AS UserId FROM dbo.Users WHERE IsTestRecord = 1;";

    private sealed class IdRow
    {
        public string? UserId { get; init; }
    }

    /// <summary>The ticked logins of the host's database (none before migration 0139).</summary>
    public static async Task<HashSet<string>> UserIdsAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<IdRow>(UserIdsSql, null, ct)).Select(r => r.UserId?.Trim() ?? "").Where(u => u.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Test logins not read (is migration 0139 applied?): none left out");
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
