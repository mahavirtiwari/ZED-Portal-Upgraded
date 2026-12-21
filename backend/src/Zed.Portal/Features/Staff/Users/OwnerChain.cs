using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-20 (the user: "If owner is not there, then how can employee work?", migration 0259): an account never covers more than
/// the account above it, read live from the database the executor opens (each portal's own dbo.FN_V4_OWNER_COVERS / AGENCY_COVERS):
/// an agency only what the login that created it (Master Admin, Ministry, Dashboard Admin, MSME DFO) covers, and only while that
/// login is active; an assessor only what its agency covers (active, its states, its sector narrowed by its creator, on main the
/// level not disabled for it, and its creator's limits). The round robins ask the same functions in SQL. ZED_SURVEILLANCE has its
/// own logins and its own copies of the functions (0259; an account kept only on main is asked on main); handholding (0260) has
/// ZED_CONSULTANT's (a CO's creator is the Consultancy Master Admin; a consultant's or technical expert's owner is its CO).
/// Before migration 0259 / 0260 nothing is read and nobody is left out (logged).
/// </summary>
public static class OwnerChain
{
    /// <summary>The users of a role (2 agency, 3 assessor) whose owners leave the case (unit and level) out.</summary>
    internal const string OutsideSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId FROM dbo.Users WHERE RoleId = @RoleId " +
        "AND dbo.FN_V4_OWNER_COVERS(UserId, @ZedId, @Level) = 0;";

    /// <summary>Whether an agency (and so its assessors) may still take the case: FN_V4_AGENCY_COVERS.</summary>
    internal const string AgencyCoversSql =
        "SELECT CAST(dbo.FN_V4_AGENCY_COVERS(@AgencyId, @ZedId, @Level) AS bit) AS Covers;";

    /// <summary>
    /// 2026-12-21 (option B, migration 0261): the agencies whose sector a single-sector Master Admin stopped for the unit
    /// (FN_V4_AGENCY_STOPPED). Main's and Surveillance's FN_V4_OWNER_COVERS already leave them out; Consultancy's does not (it also
    /// keeps milestones 2 and 3 with their CO), so a stopped CO is left out of milestone 1 here.
    /// </summary>
    internal const string StoppedSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId FROM dbo.Users WHERE RoleId = 2 AND dbo.FN_V4_AGENCY_STOPPED(UserId, @ZedId) = 1;";

    private sealed record IdRow(string? UserId);
    private sealed record CoversRow(bool? Covers);

    public static async Task<HashSet<string>> OutsideAsync(ISqlExecutor db, int roleId, string zedId, string level, ILogger log, CancellationToken ct)
    {
        var outside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            outside.UnionWith((await db.QuerySqlAsync<IdRow>(OutsideSql, new { RoleId = roleId, ZedId = zedId, Level = level }, ct))
                .Select(r => r.UserId?.Trim() ?? "").Where(u => u.Length > 0));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Owner limits of {ZedId} {Level} not read (is migration 0259 applied?): nobody left out for them", zedId, level);
        }
        if (roleId != (int)Zed.Core.Security.UserRole.Agency) return outside;
        try
        {
            outside.UnionWith((await db.QuerySqlAsync<IdRow>(StoppedSql, new { ZedId = zedId }, ct))
                .Select(r => r.UserId?.Trim() ?? "").Where(u => u.Length > 0));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Sector stops of {ZedId} not read (is migration 0261 applied?): no agency left out for them", zedId);
        }
        return outside;
    }

    public static Task<bool> AgencyCoversAsync(ISqlExecutor db, string agencyId, string zedId, string level, ILogger log, CancellationToken ct) =>
        AskAsync(db, AgencyCoversSql, new { AgencyId = agencyId, ZedId = zedId, Level = level }, log, ct);

    private static async Task<bool> AskAsync(ISqlExecutor db, string sql, object args, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<CoversRow>(sql, args, ct)).FirstOrDefault()?.Covers != false;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Owner limits not read (is migration 0259 applied?): not limited");
            return true;
        }
    }

    /// <summary>The refusal when an assessor's agency (or the agency's creator) no longer covers the case.</summary>
    public const string AssessorRefusal =
        "Your agency cannot take new allotments for this unit and level: its own cover, or the cover of the Master Admin above it, leaves it out.";

    /// <summary>The same for a Consultant Organisation's consultants (handholding).</summary>
    public const string ConsultantRefusal =
        "Your organisation cannot take new allotments for this unit and level: its own cover, or the cover of the Master Admin above it, leaves it out.";
}
