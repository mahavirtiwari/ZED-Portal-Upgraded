using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (TAT console views): Administration → TAT, card "Agency rating bands" (main portal): the limits of the TAT dashboard's
/// agency risk ranking (<see cref="TatAgencyBands"/>), one set for every module. Not under the TAT settings route, so the portal
/// switch never sends it to the Consultancy or Surveillance portal: the dashboard and the ratings read the main database.
/// </summary>
[Route(TatDashboardAccess.Api + "/bands")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class TatBandsController(IPortalSettings settings, ILogger<TatBandsController> log) : StaffApiController
{
    public sealed record BandsResponse(int MinChecks, int WithinBelow, int BreachingFrom, int DefaultMinChecks, int DefaultWithinBelow, int DefaultBreachingFrom,
        int MaxMinChecks);

    public sealed record BandsRequest(int? MinChecks, int? WithinBelow, int? BreachingFrom);

    [HttpGet]
    public async Task<BandsResponse> Get(CancellationToken ct)
    {
        var b = await TatAgencyBands.ReadAsync(settings, ct);
        return new BandsResponse(b.MinChecks, b.WithinBelow, b.BreachingFrom, TatAgencyBands.DefaultMinChecks, TatAgencyBands.DefaultWithinBelow,
            TatAgencyBands.DefaultBreachingFrom, TatAgencyBands.MaxMinChecks);
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(BandsRequest req, CancellationToken ct)
    {
        if (TatAgencyBands.Problem(req.MinChecks, req.WithinBelow, req.BreachingFrom) is { } problem) return this.Problem400(problem);
        await TatAgencyBands.SaveAsync(settings, new TatAgencyBands.Bands(req.MinChecks!.Value, req.WithinBelow!.Value, req.BreachingFrom!.Value), ActorId, ct);
        log.LogInformation("TAT agency rating bands saved by {UserId}: low volume below {Min} checks, within below {Within}%, breaching from {Breaching}%",
            ActorId, req.MinChecks, req.WithinBelow, req.BreachingFrom);
        return new MessageResponse("Agency rating bands saved.");
    }
}
