using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Search;

/// <summary>
/// 2026-12-10 (the user: "Please provide search with email ID … only in master admin and operation admin logins and in dashboard
/// logins for all the modules … not in consultant organization, assessment agency, consultant, assessor logins"): the staff lists'
/// "E-mail ID" search. It finds the units whose registered e-mail (dbo.Msme PledgeEmailId, the pledge e-mail, or EmailId, the
/// profile's; each portal's own Msme table) contains the text, any case. The server-paged lists take <see cref="SearchBy"/> as
/// their searchBy; the lists filtered in the browser ask <see cref="UnitEmailSearchController"/> for the matching ZED IDs.
/// </summary>
public static class UnitEmailSearch
{
    /// <summary>The searchBy value of the lists that have a "Search by" choice.</summary>
    public const string SearchBy = "Email";

    /// <summary>Shortest text looked up (a shorter one would match nearly every unit).</summary>
    public const int MinLength = 3;

    /// <summary>Longest text looked up.</summary>
    public const int MaxLength = 100;

    /// <summary>Most units one search returns.</summary>
    public const int MaxUnits = 5000;

    /// <summary>
    /// The logins that have it: the Admin, the Master Admin (its operation admins sign in with its role, the Incentives Master Admin
    /// too), the Dashboard Admin (and the old Citizen Feedback and QC dashboard logins), Ministry and the MSME DFO. Never the
    /// agencies and consultant organisations (RoleId 2) or the assessors, consultants, experts and verification officers (RoleId 3).
    /// </summary>
    public static readonly IReadOnlySet<int> Roles = new HashSet<int>
    {
        (int)UserRole.Admin, (int)UserRole.StateCoordinator, (int)UserRole.MasterAdmin, (int)UserRole.Ministry,
        (int)UserRole.SuperAdmin, (int)UserRole.CitizenFeedback, (int)UserRole.QC,
    };

    public static bool Allowed(ZedUser user) => Roles.Contains(user.RoleId);

    public static bool IsEmail(string? searchBy) => string.Equals(searchBy?.Trim(), SearchBy, StringComparison.OrdinalIgnoreCase);

    /// <summary>The units whose registered e-mail contains @Pattern (a LIKE pattern, lower case).</summary>
    internal const string Sql =
        "SELECT DISTINCT TOP (5000) LTRIM(RTRIM(ZedId)) AS ZedId FROM dbo.Msme " +
        "WHERE ZedId IS NOT NULL AND (LOWER(PledgeEmailId) LIKE @Pattern ESCAPE '\\' OR LOWER(EmailId) LIKE @Pattern ESCAPE '\\');";

    public sealed record Row(string? ZedId);

    /// <summary>"Contains" as a LIKE pattern: the text trimmed, lower case, its wildcards escaped.</summary>
    public static string Pattern(string text) =>
        "%" + text.Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + "%";

    /// <summary>The ZED IDs (trimmed, any case) of the units whose registered e-mail contains <paramref name="text"/>.</summary>
    public static async Task<HashSet<string>> ZedIdsAsync(ISqlExecutor db, string text, CancellationToken ct) =>
        (await db.QuerySqlAsync<Row>(Sql, new { Pattern = Pattern(text) }, ct))
            .Select(r => r.ZedId?.Trim() ?? "").Where(id => id.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A row's ZED ID is among <paramref name="units"/> (a rejected copy's ID by its base ID too).</summary>
    public static bool Matches(IReadOnlySet<string> units, string? zedId)
    {
        var id = zedId?.Trim() ?? "";
        return id.Length > 0 && (units.Contains(id) || units.Contains(AssessmentInput.BaseZedId(id)));
    }
}

/// <summary>
/// The ZED IDs of the units whose registered e-mail contains <c>q</c>, for the staff lists that are filtered in the browser (each
/// shows its own rows of those units). Only the logins of <see cref="UnitEmailSearch.Roles"/>; a login scope (states, category,
/// agencies) keeps to its own units.
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[Route("api/staff/unit-email-search")]
public sealed class UnitEmailSearchController(ISqlExecutor db) : StaffApiController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<string>>> Get(string? q, CancellationToken ct)
    {
        if (!UnitEmailSearch.Allowed(CurrentUser)) return Forbid();
        var text = q?.Trim() ?? "";
        if (text.Length > UnitEmailSearch.MaxLength) return this.Problem400("Search text must be at most 100 characters.");
        if (text.Length < UnitEmailSearch.MinLength) return Array.Empty<string>();
        var ids = await UnitEmailSearch.ZedIdsAsync(db, text, ct);
        return await ScopeFilter.ApplyAsync(HttpContext, ids, id => id, _ => null, ct);
    }
}
