using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → Masters → Milestone rejection reasons (2026-12-16, the user: "The rejection region can be configured in admin login."):
/// the reasons a unit ticks when it rejects a handholding milestone (<see cref="MilestoneRejectionReasons"/>). The unit rejects on
/// the main portal, so the list is main's only.
/// </summary>
[Route("api/staff/settings/milestone-rejection-reasons")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class MilestoneRejectionReasonsController(IPortalSettings settings, ILogger<MilestoneRejectionReasonsController> log) : StaffApiController
{
    public sealed record ReasonsResponse(IReadOnlyList<MilestoneRejectionReason> Reasons, bool Customised);

    public sealed record ReasonsRequest(IReadOnlyList<MilestoneRejectionReason>? Reasons);

    [HttpGet]
    public async Task<ReasonsResponse> Get(CancellationToken ct) =>
        new(await MilestoneRejectionReasons.LoadAsync(settings, ct), !string.IsNullOrWhiteSpace(await settings.GetAsync(MilestoneRejectionReasons.Key, ct)));

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(ReasonsRequest req, CancellationToken ct)
    {
        if (MilestoneRejectionReasons.Problem(req.Reasons) is { } problem) return this.Problem400(problem);
        try
        {
            await MilestoneRejectionReasons.SaveAsync(settings, req.Reasons!, UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the milestone rejection reasons");
            return this.Problem400("The reasons could not be saved. Please try again.");
        }
        log.LogInformation("Milestone rejection reasons saved by {UserId}: {Count} reasons, {Active} in use", UserId, req.Reasons!.Count, req.Reasons.Count(r => r.Active));
        return new MessageResponse("Milestone rejection reasons saved.");
    }

    [HttpDelete]
    public async Task<ActionResult<MessageResponse>> Reset(CancellationToken ct)
    {
        await settings.SetAsync(MilestoneRejectionReasons.Key, null, UserId, ct);
        log.LogInformation("Milestone rejection reasons reset to the standard ones by {UserId}", UserId);
        return new MessageResponse("Milestone rejection reasons reset to the standard ones.");
    }
}
