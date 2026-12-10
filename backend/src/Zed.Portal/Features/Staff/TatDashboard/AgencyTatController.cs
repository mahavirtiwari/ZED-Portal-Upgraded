using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (agency audit, approved): an assessment agency's own open cases against the Admin's TAT (Administration → TAT), from the
/// TAT dashboard's kept set (<see cref="TatDashboardData"/>): how many are past their TAT, due within <see cref="AgencyTat.DueSoonDays"/>
/// days, within it, without a TAT or waiting on the unit, and the cases themselves, most late first. Main portal and, since 2026-12-06
/// (Consultant Organisation audit, approved), Consultancy: a consultant organisation's handholding milestones; the same day (the
/// product owner, after the Surveillance audit) Surveillance: a surveillance agency's surveillance cases. A sub-user reads its owner
/// agency's cases.
/// </summary>
[Route(Api)]
[StaffRoles(UserRole.Agency)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class AgencyTatController(TatDashboardData data, PortalHost host) : StaffApiController
{
    public const string Route = "/staff/agency-tat";
    public const string Api = "/api/staff/agency-tat";

    /// <summary>At most this many cases are sent (the counts cover all).</summary>
    public const int MaxRows = 500;

    public sealed record Counts(int Open, int Late, int DueSoon, int Within, int NoTat, int Unit);

    public sealed record CaseLine(string ZedId, string? Unit, string? State, string Level, string LevelName, string Status, string StatusName,
        string OwnerType, string? OwnerName, double Days, int? TatDays, double? LateDays, string Band, int NcCount, string? DesktopAssessor,
        string? SiteAssessor, int? Milestone = null);

    public sealed record Response(DateTime GeneratedAt, int DueSoonDays, Counts Counts, IReadOnlyList<CaseLine> Rows, int Total);

    /// <summary>GET api/staff/agency-tat?band=late|due|within|none|unit&amp;fresh=&amp;milestone=</summary>
    /// <param name="milestone">2026-12-10 (the user: "milestone-wise filters"): Consultancy, the cases of one handholding milestone (1-3);
    /// the counts follow it.</param>
    [HttpGet]
    public async Task<ActionResult<Response>> Get([FromQuery] string? band, [FromQuery] bool fresh, CancellationToken ct, [FromQuery] int? milestone = null)
    {
        var pick = string.IsNullOrWhiteSpace(band) ? null : band.Trim().ToLowerInvariant();
        if (pick is not null && !AgencyTat.Bands.Contains(pick) || !Assessment.AssessmentInput.Milestone(milestone)) return this.Problem400("Invalid filter.");
        if (host.System != PortalSystem.Consultancy) milestone = null;
        var set = await data.GetAsync(fresh, ct);
        var module = TatDashboardData.ModulesOf(host.System) is [var own] ? own : TatDashboardData.Assessment;
        // 2026-12-10 (the user: a sub-user saw every state): a sub-user's cases within its own states, sector and levels (the counts follow).
        var mine = await Users.ScopeFilter.ApplyAsync(HttpContext,
            AgencyTat.Cases(set, UserId, module).Where(c => c.Open && (milestone is null || c.People?.Milestone == milestone)), c => c.ZedId, c => c.Level, ct);
        var open = mine.Select(c => (Case: c, Band: AgencyTat.Band(c))).ToList();
        var counts = new Counts(open.Count, open.Count(x => x.Band == AgencyTat.Late), open.Count(x => x.Band == AgencyTat.DueSoon),
            open.Count(x => x.Band == AgencyTat.Within), open.Count(x => x.Band == AgencyTat.NoTat), open.Count(x => x.Band == AgencyTat.Unit));
        var rows = open.Where(x => pick is null || x.Band == pick)
            .OrderByDescending(x => x.Case.LateDays ?? double.MinValue).ThenByDescending(x => x.Case.Days).ToList();
        return new Response(set.GeneratedAt, AgencyTat.DueSoonDays, counts, rows.Take(MaxRows).Select(x => Line(x.Case, x.Band)).ToList(), rows.Count);
    }

    private static CaseLine Line(TatDashboardCase c, string band) => new(c.ZedId, c.Unit, c.StateName, c.Level, c.LevelName, c.Status, c.StatusName,
        c.OwnerType, c.OwnerName, c.Days, c.TatDays, c.LateDays, band, c.People?.NcCount ?? 0, c.People?.DesktopAssessorName ?? c.People?.DesktopAssessorId,
        c.People?.SiteAssessorName ?? c.People?.SiteAssessorId, c.People?.Milestone);
}
