using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-11-30 (the owner: "the assessor should be visible as per NIC sector and state applicable to that assessor", as the agency
/// allotment): the "Applicable States" (dbo.AgencyUserStates, by name) and NIC sectors (dbo.UserNicSectors, 2-digit codes) the agency
/// set on its assessor (RoleId 3). None listed = every state / sector, as for the agencies (FN_V4_AGENCY_ELIGIBLE). The unit's are
/// its plant state (Msme.PStateName) and the first two digits of its activity (Msme.TwoDigitActivity). The allotment lists send them
/// so the page offers only the assessors who cover the unit, and the allotment refuses the others.
/// </summary>
public static class AssessorAreas
{
    public sealed record Areas(IReadOnlyList<string> States, IReadOnlyList<string> NicSectors)
    {
        public static readonly Areas None = new([], []);
    }

    public sealed record Row(string? UserId, string? Kind, string? Value);

    internal const string Sql = """
        SELECT LTRIM(RTRIM(UserId)) AS UserId, 'S' AS Kind, LTRIM(RTRIM(States)) AS Value FROM dbo.AgencyUserStates WHERE RoleId = 3 AND UserId IN @Ids
        UNION ALL
        SELECT LTRIM(RTRIM(UserId)) AS UserId, 'N' AS Kind, LTRIM(RTRIM(NicSectorCode)) AS Value FROM dbo.UserNicSectors WHERE RoleId = 3 AND UserId IN @Ids;
        """;

    /// <summary>The assessors' states and sectors by user id; empty (no limit) when they cannot be read.</summary>
    public static async Task<Dictionary<string, Areas>> OfAsync(ISqlExecutor db, IEnumerable<string> userIds, ILogger log, CancellationToken ct)
    {
        var result = new Dictionary<string, Areas>(StringComparer.OrdinalIgnoreCase);
        var ids = userIds.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return result;
        try
        {
            var rows = new List<Row>();
            foreach (var chunk in ids.Chunk(500)) rows.AddRange(await db.QuerySqlAsync<Row>(Sql, new { Ids = chunk }, ct));
            foreach (var g in rows.Where(r => !string.IsNullOrWhiteSpace(r.UserId) && !string.IsNullOrWhiteSpace(r.Value))
                         .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase))
                result[g.Key] = new Areas(
                    g.Where(r => r.Kind == "S").Select(r => r.Value!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    g.Where(r => r.Kind == "N").Select(r => r.Value!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Assessors' states and NIC sectors not read: no assessor left out for them");
        }
        return result;
    }

    public static async Task<Areas> OfUserAsync(ISqlExecutor db, string userId, ILogger log, CancellationToken ct) =>
        (await OfAsync(db, [userId], log, ct)).GetValueOrDefault(userId.Trim()) ?? Areas.None;

    /// <summary>The unit's NIC sector as the agencies' rule reads it: the first two characters of Msme.TwoDigitActivity.</summary>
    public static string? UnitSector(string? twoDigitActivity)
    {
        var s = twoDigitActivity?.TrimStart() ?? "";
        return s.Length == 0 ? null : s[..Math.Min(2, s.Length)].Trim();
    }

    /// <summary>The assessor covers the unit's state and sector (none listed, or the unit's not known: no limit).</summary>
    public static bool Covers(Areas? areas, string? unitState, string? unitSector) => Refusal("", areas, unitState, unitSector) is null;

    /// <summary>Why the assessor does not cover the unit, or null.</summary>
    public static string? Refusal(string assessor, Areas? areas, string? unitState, string? unitSector)
    {
        if (areas is null) return null;
        var state = unitState?.Trim();
        if (areas.States.Count > 0 && !string.IsNullOrEmpty(state) && !areas.States.Contains(state, StringComparer.OrdinalIgnoreCase))
            return $"{assessor} does not cover {state}. The agency can add the state on the assessor's page.";
        var sector = unitSector?.Trim();
        if (areas.NicSectors.Count > 0 && !string.IsNullOrEmpty(sector) && !areas.NicSectors.Contains(sector, StringComparer.OrdinalIgnoreCase))
            return $"{assessor} does not cover NIC sector {sector}. The agency can add the sector on the assessor's page.";
        return null;
    }
}
