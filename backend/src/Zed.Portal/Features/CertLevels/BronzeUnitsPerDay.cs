using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// 2027-01-02 (rule 82, the user): how many Bronze units an agency may give an assessor ticked for Bronze alone in a day, set by the
/// Admin (Administration → Certification Levels → Bronze); 10 when not set, the number fixed before. Main's dbo.SectionTypes
/// (migration 0320); SP_ASSESSMENT_ALLOT_LIST leaves out the assessors who have reached it, for the page and the save.
/// </summary>
public static class BronzeUnitsPerDay
{
    public const string Level = "Bronze";
    public const int Default = 10, Max = 999;

    internal const string ReadSql = "SELECT DesktopUnitsPerDay FROM dbo.SectionTypes WHERE SectionType = 'Bronze' AND IsCertificationLevel = 1;";
    internal const string SaveSql = "UPDATE dbo.SectionTypes SET DesktopUnitsPerDay = @Units WHERE SectionType = 'Bronze' AND IsCertificationLevel = 1;";

    public static async Task<int> OfAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<int?>(ReadSql, null, ct)).FirstOrDefault() is { } n and >= 1 and <= Max ? n : Default;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Bronze units per day not readable (is migration 0320 applied?)");
            return Default;
        }
    }

    public static async Task<bool> SaveAsync(ISqlExecutor db, int units, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveSql, new { Units = units }, ct);
            return true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Bronze units per day not saved (is migration 0320 applied?)");
            return false;
        }
    }

    public const string NotSaved = " The Bronze units a day could not be saved: please ask the administrator to apply database migration 0320.";

    /// <summary>Null when the number can be saved; otherwise why not.</summary>
    public static string? Problem(int? units) => units is null or >= 1 and <= Max ? null : $"Bronze units a day for one assessor must be 1 to {Max}.";
}
