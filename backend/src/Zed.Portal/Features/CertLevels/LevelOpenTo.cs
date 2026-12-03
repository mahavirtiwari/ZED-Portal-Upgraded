using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// 2026-12-03 (the product owner: "How I can decide the certification level is not visible for particular sector
/// (Manufacturing or service)"): which units may apply for a level, set by the Admin (Administration → Certification Levels,
/// "Open to"). Column of the legacy levels table dbo.SectionTypes (migration 0124: OpenTo 'Manufacturing' / 'Services',
/// NULL = both). The unit's category is its sector's type (<see cref="Staff.Users.UserSectorActivity.UnitCategoryAsync"/>).
/// The MSME dashboard does not offer the level to a unit of the other category and the payment step refuses it; a unit that
/// already paid or started the level keeps it. A unit whose category is not known yet is not held back.
/// </summary>
public static class LevelOpenTo
{
    public const string Manufacturing = "Manufacturing";
    public const string Services = "Services";

    public sealed record Row(string? Code, string? OpenTo);

    internal const string ReadSql = "SELECT SectionType AS Code, OpenTo FROM dbo.SectionTypes WHERE IsCertificationLevel = 1;";

    internal const string SaveSql = "UPDATE dbo.SectionTypes SET OpenTo = @OpenTo WHERE SectionType = @Code AND IsCertificationLevel = 1;";

    /// <summary>'Manufacturing', 'Services', or null (both; also for anything else).</summary>
    public static string? Canonical(string? value) =>
        string.Equals(value?.Trim(), Manufacturing, StringComparison.OrdinalIgnoreCase) ? Manufacturing
        : string.Equals(value?.Trim(), Services, StringComparison.OrdinalIgnoreCase) ? Services
        : null;

    /// <summary>A unit of <paramref name="unitCategory"/> may apply for a level open to <paramref name="openTo"/>.</summary>
    public static bool Opens(string? openTo, string? unitCategory) =>
        Canonical(openTo) is not { } only || Canonical(unitCategory) is not { } category || only == category;

    /// <summary>The stored value by level code (only the levels open to one category); empty before migration 0124.</summary>
    /// <param name="fromOtherDatabase">The connection is not main's (the consultancy or surveillance host's): read main's table.</param>
    public static async Task<Dictionary<string, string>> StoredAsync(ISqlExecutor db, ILogger log, CancellationToken ct, bool fromOtherDatabase = false)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.QuerySqlAsync<Row>(fromOtherDatabase ? CertificationLevels.FromMain(ReadSql) : ReadSql, null, ct))
                if (!string.IsNullOrWhiteSpace(r.Code) && Canonical(r.OpenTo) is { } only) map[r.Code.Trim()] = only;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Open to of the levels not readable (is migration 0124 applied?)");
        }
        return map;
    }

    /// <summary>The level's value (null = both).</summary>
    public static async Task<string?> OfAsync(ISqlExecutor db, string code, ILogger log, CancellationToken ct) =>
        (await StoredAsync(db, log, ct)).GetValueOrDefault(code);

    /// <summary>Saves a level's value (null = both); false before migration 0124.</summary>
    public static async Task<bool> SaveAsync(ISqlExecutor db, string code, string? openTo, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveSql, new { Code = code, OpenTo = Canonical(openTo) }, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Open to of {Code} not saved (is migration 0124 applied?)", code);
            return false;
        }
    }

    public const string NotSaved = " Open to could not be saved: please ask the administrator to apply database migration 0124.";

    public const string Refused = "This certification level is not open to units of your sector.";
}
