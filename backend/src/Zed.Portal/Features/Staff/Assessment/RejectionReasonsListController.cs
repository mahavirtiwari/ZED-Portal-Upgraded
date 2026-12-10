using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>2026-11-19: the reasons an agency picks when it rejects an allotment (the active ones of Admin → Rejection Reasons);
/// 2026-12-01: also a Consultant Organisation rejecting a handholding milestone (Consultancy).</summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[Route("api/staff/assessment/rejection-reasons")]
[StaffRoles(UserRole.Agency, UserRole.MasterAdmin)]
public sealed class RejectionReasonsListController(AgencyRejections rejections) : StaffApiController
{
    /// <param name="RemarksRequired">2026-12-10: the remarks must be typed with this reason.</param>
    public sealed record ReasonOption(string Id, string Text, bool AutoReallot, bool RemarksRequired);

    [HttpGet]
    public async Task<IReadOnlyList<ReasonOption>> Get(CancellationToken ct) =>
        (await rejections.ReasonsAsync(ct)).Where(r => r.Active).Select(r => new ReasonOption(r.Id, r.Text, r.AutoReallot, r.RemarksRequired)).ToList();
}
