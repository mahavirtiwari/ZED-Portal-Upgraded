using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-04 (agency acceptance window): the Master Admin's view of the units waiting for their agency to accept or reject them
/// (Monitoring → "Waiting for agency acceptance", a side drawer), with the days pending and whether the window lapsed, and its
/// "Re-allot now" for a lapsed one (also the units allotted before the feature started, never moved automatically): the same take-back
/// and round robin as the sweep (<see cref="AgencyAcceptance"/>). Plus the agencies' counts for the staff dashboard. Within the
/// login's scope. Main, Surveillance and (2026-12-15, 0179) Consultancy, for the Consultant Organisations.
/// </summary>
[Route("api/staff/monitoring/agency-acceptance")]
[StaffRoles(UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy)]
public sealed class AgencyAcceptanceController(AgencyAcceptance acceptance, ILogger<AgencyAcceptanceController> log) : StaffApiController
{
    /// <param name="Enabled">False before migration 0136 (nothing is listed).</param>
    public sealed record AcceptanceList(bool Enabled, bool AutoReallot, IReadOnlyList<AgencyAcceptance.Item> Rows);

    public sealed record ReallotRequest(string? ZedId, string? Certification);

    [HttpGet]
    public async Task<AcceptanceList> List(CancellationToken ct)
    {
        var now = DateTime.Now;
        var waiting = await acceptance.WaitingAsync(now, refresh: true, ct);
        if (waiting is null) return new AcceptanceList(false, await acceptance.AutoReallotAsync(ct), []);
        var items = waiting.Select(w => AgencyAcceptance.ItemOf(w.Row, w.Window, now)).ToList();
        // A Master Admin with a scope sees only its units and levels (migration 0057).
        var scoped = await ScopeFilter.ApplyAsync(HttpContext, items, i => i.ZedId, i => i.Certification, ct);
        return new AcceptanceList(true, await acceptance.AutoReallotAsync(ct),
            scoped.OrderByDescending(i => i.Overdue).ThenBy(i => i.DueOn).ToList());
    }

    /// <summary>Takes back a unit whose window lapsed and re-allots it by round robin.</summary>
    [HttpPost("reallot")]
    public async Task<ActionResult<MessageResponse>> Reallot(ReallotRequest req, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(req.ZedId) || AssessmentInput.Level(req.Certification) is not { } level) return this.Problem400("Please choose a unit of the list.");
        var zedId = req.ZedId!.Trim();
        if (!await ScopeFilter.AllowsAsync(HttpContext, zedId, level, ct)) return NotFound();
        var (status, outcome) = await acceptance.ReallotNowAsync(zedId, level, ActorId, ActorName, DateTime.Now, ct);
        switch (status)
        {
            case AgencyAcceptance.ReallotStatus.NotWaiting:
                return this.Problem400("This unit is no longer waiting for its agency. Please refresh the list.");
            case AgencyAcceptance.ReallotStatus.NotDue:
                return this.Problem400("The agency's time to accept or reject this unit has not lapsed yet.");
        }
        log.LogInformation("{ZedId} {Level} taken back from its agency by {UserId} (Re-allot now); re-allotted: {Reallotted}", zedId, level, ActorId,
            outcome?.Reallotted == true);
        return new MessageResponse(AgencyAcceptance.Message(outcome));
    }

    /// <summary>Per agency: the units it let lapse, those waiting for it now and overdue (the staff dashboard).</summary>
    /// 2026-12-13 (code review): a Master Admin scoped to some agencies sees only those agencies' rows, as the list and the linkage do.
    [HttpGet("agencies")]
    public async Task<IReadOnlyList<AgencyAcceptance.AgencyStats>> Agencies(CancellationToken ct)
    {
        var stats = await acceptance.AgencyStatsAsync(DateTime.Now, ct) ?? [];
        // 2026-12-24 (Master Admin audit): and one limited to a sector or states, the agencies its Agencies page lists.
        var scope = await LoginUserScope.ForAsync(HttpContext, ct);
        return !scope.IsLimited ? stats : stats.Where(s => scope.AllowsAgency(s.AgencyId)).ToList();
    }
}
