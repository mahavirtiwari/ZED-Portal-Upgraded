using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using RC = Zed.Portal.Features.Ratings.RatingCatalog;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2026-12-25 (the user: "all users have similar type of graphics ... ensure that respective users can see their respective analytics"):
/// the work on the home dashboard of an agency (its own steps and its people's) and of an assessor or consultant (its own steps only),
/// from the TAT dashboard's cases as that login sees them (<see cref="TatDashboardView"/>), so both pages agree. The times (late, due
/// soon, in time) only when the Admin ticked the TAT dashboard for the login's type; a status left out of the TAT dashboard still counts as
/// work, without a time.
/// </summary>
[Route("api/staff/dashboard/my-work")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Agency, UserRole.DesktopAssessor)]
public sealed class MyWorkController(TatDashboardData data, PortalHost host, ILogger<MyWorkController> log) : StaffApiController
{
    /// <param name="Late">Null when the login has no TAT dashboard.</param>
    public sealed record Step(string Status, string Name, string OwnerType, int Cases, int? Late);

    public sealed record Month(string Key, int Finished, int? Late);

    /// <param name="Left">Days left of the TAT (negative = late); null = no TAT, or the login has no TAT dashboard.</param>
    public sealed record Case(string ZedId, string? Unit, string LevelName, string StatusName, string? HolderName, double Days, int? TatDays, double? Left);

    /// <param name="Kind">"person" or "agency".</param>
    /// <param name="Times">The login has the TAT dashboard.</param>
    /// <param name="Open">Cases with the login (an agency: with it or its people) now.</param>
    /// <param name="Cases">The most urgent open cases, at most <see cref="Shown"/>.</param>
    public sealed record Response(string Kind, bool Times, int Open, int? DueSoon, int? Late, IReadOnlyList<Step> Steps, IReadOnlyList<Month> Months,
        IReadOnlyList<Case> Cases);

    internal const int Shown = 5;

    [HttpGet]
    public async Task<ActionResult<Response>> Get([FromQuery] bool fresh, CancellationToken ct)
    {
        // A sub-user of an agency has the agency's pages by its permissions, not a dashboard type of its own.
        if (DashboardTypeAccess.TypeOf(CurrentUser, host.System) is not { } type) return NoContent();
        var agency = DashboardTypeAccess.IsOrganisation(type);
        var module = host.System switch
        {
            PortalSystem.Consultancy => TatDashboardData.Handholding,
            PortalSystem.Surveillance => TatDashboardData.Surveillance,
            _ => type is RC.IncentiveAgency or RC.VerificationOfficer ? TatDashboardData.Incentives : TatDashboardData.Assessment,
        };
        var all = await data.GetAsync(fresh, ct);
        if (all.Unavailable.Contains(module)) return NoContent();
        all = all with { Cases = all.Cases.Where(c => c.Module == module).ToList() };
        var me = UserId.Trim();
        TatDashboardSet Of(TatDashboardSet s) => agency ? TatDashboardView.ForAgency(s, me, false, false) : TatDashboardView.ForPerson(s, me);
        // The work: every status. The times: without the statuses the Admin left out of the TAT dashboard.
        var work = Of(all with { Hidden = new HashSet<(string, string)>() });
        var times = (await DashboardTypeAccess.ReadAsync(HttpContext.RequestServices, host.System, log, ct)).Has(type, DashboardTypeAccess.Tat);
        var timed = times ? (all.Hidden.Count == 0 ? work : Of(all)) : null;

        var filter = new TatDashboardFilter(null, null, null, null, null, null, null);
        var now = all.GeneratedAt;
        var open = work.Cases.Where(c => c.Open).ToList();
        var summary = timed is null ? null : TatDashboardSummary.Build(timed, filter, false, now);
        var late = timed?.Cases.Where(c => c.Delayed).GroupBy(c => c.Status).ToDictionary(g => g.Key, g => g.Count());
        var steps = open.GroupBy(c => c.Status).OrderBy(g => g.First().StatusOrder)
            .Select(g => new Step(g.Key, g.First().StatusName, g.First().OwnerType, g.Count(), late is null ? null : late.GetValueOrDefault(g.Key))).ToList();

        var finished = work.Cases.SelectMany(c => (c.Steps ?? []).Where(s => s.Kind == TatDashboardStep.StatusKind && s.Done && s.AgencyHeld && s.EndedOn is not null))
            .GroupBy(s => s.EndedOn!.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Count());
        var first = new DateTime(now.Year, now.Month, 1).AddMonths(1 - TatDashboardSummary.StepMonthsShown);
        var months = Enumerable.Range(0, TatDashboardSummary.StepMonthsShown).Select(i => first.AddMonths(i).ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .Select(m => new Month(m, finished.GetValueOrDefault(m), summary?.StepMonths.FirstOrDefault(s => s.Month == m)?.Late)).ToList();

        var left = timed?.Cases.Where(c => c.Open).GroupBy(c => (c.ZedId, c.Level)).ToDictionary(g => g.Key, g => g.First());
        var cases = open.Select(c => (Case: c, Time: left?.GetValueOrDefault((c.ZedId, c.Level))))
            .OrderBy(x => x.Time?.LateDays is null).ThenByDescending(x => x.Time?.LateDays).ThenByDescending(x => x.Case.Days).ThenBy(x => x.Case.ZedId, StringComparer.Ordinal)
            .Take(Shown).Select(x => new Case(x.Case.ZedId, x.Case.Unit, x.Case.LevelName, x.Case.StatusName, agency ? x.Case.OwnerName : null, x.Case.Days,
                x.Time?.TatDays, x.Time?.LateDays is { } l ? Math.Round(-l, 1) : null)).ToList();
        return new Response(agency ? TatDashboardController.ViewAgency : TatDashboardController.ViewPerson, times, open.Count, summary?.DueSoon,
            timed?.Cases.Count(c => c.Delayed), steps, months, cases);
    }
}
