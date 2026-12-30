using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>2026-12-30 (rule 59): the unit's site tour of a remote certification assessment (<see cref="RemoteTourFlow"/>).</summary>
public sealed partial class MsmeController
{
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    public async Task<IActionResult> GetRemoteSiteTour(BaseServiceRequest request, CancellationToken ct) =>
        LegacyJson(await RemoteTourFlow.GetAsync(db, HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), request.userName!.Trim(),
            CertificationSegment(request.certificationType), surveillance: false, log, ct));

    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName")]
    [MsmeEditAudit("App: remote site tour picture sent")]
    public async Task<IActionResult> SubmitRemoteSiteTourPhoto(RemoteTourPhotoRequest request, CancellationToken ct) =>
        LegacyJson(await RemoteTourFlow.SaveAsync(db, HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), Storage, request.userName!.Trim(),
            CertificationSegment(request.certificationType), request, surveillance: false, log, ct));
}
