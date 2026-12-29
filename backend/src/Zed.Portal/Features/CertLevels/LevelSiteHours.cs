using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// 2026-12-30 (the user): the least hours an onsite visit of the level takes, from the opening to the closing meeting, set by the
/// Admin apart for the assessment and the surveillance visit (Administration → Certification Levels). A shorter visit is marked on
/// the agency's page; nothing is refused. Columns of dbo.SectionTypes (migration 0310, NULL = no mark), saved to main and to the
/// copy in ZED_SURVEILLANCE as the man-days (<see cref="LevelManDays"/>).
/// </summary>
public static class LevelSiteHours
{
    public const decimal Max = 100;

    public sealed record Row(string? Code, decimal? LeastSiteHours, decimal? SurveillanceLeastSiteHours);

    internal const string ReadSql = "SELECT SectionType AS Code, LeastSiteHours, SurveillanceLeastSiteHours FROM dbo.SectionTypes WHERE IsCertificationLevel = 1;";

    internal const string SaveSql =
        "UPDATE dbo.SectionTypes SET LeastSiteHours = @LeastSiteHours, SurveillanceLeastSiteHours = @SurveillanceLeastSiteHours WHERE SectionType = @Code AND IsCertificationLevel = 1; " +
        "IF DB_NAME() <> PARSENAME('ZED_SURVEILLANCE.dbo.x', 3) AND EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns " +
        "WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.SectionTypes') AND name = 'SurveillanceLeastSiteHours') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'UPDATE dbo.SectionTypes SET LeastSiteHours = @LeastSiteHours, SurveillanceLeastSiteHours = @SurveillanceLeastSiteHours " +
        "WHERE SectionType = @Code AND IsCertificationLevel = 1;', N'@LeastSiteHours decimal(5, 1), @SurveillanceLeastSiteHours decimal(5, 1), @Code varchar(50)', " +
        "@LeastSiteHours = @LeastSiteHours, @SurveillanceLeastSiteHours = @SurveillanceLeastSiteHours, @Code = @Code;";

    /// <summary>The stored hours by level code; empty before migration 0310 (no visit is marked).</summary>
    public static async Task<Dictionary<string, Row>> StoredAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<Row>(ReadSql, null, ct)).Where(r => !string.IsNullOrWhiteSpace(r.Code))
                .GroupBy(r => r.Code!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Least site hours of the levels not readable (is migration 0310 applied?)");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The least hours of a visit of the level on this portal, or null.</summary>
    public static async Task<decimal?> OfAsync(ISqlExecutor db, PortalSystem system, string level, ILogger log, CancellationToken ct) =>
        (await StoredAsync(db, log, ct)).GetValueOrDefault(level) is not { } row ? null
            : system == PortalSystem.Surveillance ? row.SurveillanceLeastSiteHours : row.LeastSiteHours;

    /// <summary>Saves a level's hours (null = no mark); false before migration 0310.</summary>
    public static async Task<bool> SaveAsync(ISqlExecutor db, string code, decimal? hours, decimal? surveillanceHours, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveSql, new { Code = code, LeastSiteHours = hours, SurveillanceLeastSiteHours = surveillanceHours }, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Least site hours of {Code} not saved (is migration 0310 applied?)", code);
            return false;
        }
    }

    public const string NotSaved = " The least hours on site could not be saved: please ask the administrator to apply database migration 0310.";

    /// <summary>Null when the values can be saved; otherwise why not.</summary>
    public static string? Problem(decimal? hours, decimal? surveillanceHours) =>
        Bad(hours) ? "Least hours on site (assessment) must be 0.5 to 100, in half hours."
        : Bad(surveillanceHours) ? "Least hours on site (surveillance) must be 0.5 to 100, in half hours." : null;

    private static bool Bad(decimal? h) => h is { } v && (v < 0.5m || v > Max || v * 2 != Math.Floor(v * 2));
}
