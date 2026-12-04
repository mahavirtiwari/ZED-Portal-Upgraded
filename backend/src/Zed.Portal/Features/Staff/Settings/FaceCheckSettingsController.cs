using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// 2026-12-04 (the user): Admin → Face Check, the punch selfie face check of the ZED SA and ZED Consultant apps
/// (<see cref="FaceCheckSettings"/>): the match threshold (cosine score of the selfie and the registered photo, 0.20 - 0.90,
/// default 0.363) and the selfies a punch may take before it is accepted and flagged (1 - 5, default 3). Main's dbo.V4Settings,
/// read by the three app APIs through IMainSettings (the Admin of all three portals works on main).
/// </summary>
[Route("api/staff/settings/face-check")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class FaceCheckSettingsController(IPortalSettings settings, ILogger<FaceCheckSettingsController> log) : StaffApiController
{
    public sealed record FaceCheckSettingsResponse(double Threshold, int Attempts, double DefaultThreshold, int DefaultAttempts,
        double MinThreshold, double MaxThreshold, int MinAttempts, int MaxAttempts);

    public sealed record FaceCheckSettingsRequest(double? Threshold, int? Attempts);

    [HttpGet]
    public async Task<FaceCheckSettingsResponse> Get(CancellationToken ct) => new(
        FaceCheckSettings.Threshold(await settings.GetAsync(FaceCheckSettings.ThresholdKey, ct)),
        FaceCheckSettings.Attempts(await settings.GetAsync(FaceCheckSettings.AttemptsKey, ct)),
        FaceCheckSettings.DefaultThreshold, FaceCheckSettings.DefaultAttempts,
        FaceCheckSettings.MinThreshold, FaceCheckSettings.MaxThreshold, FaceCheckSettings.MinAttempts, FaceCheckSettings.MaxAttempts);

    [HttpPut]
    public async Task<IActionResult> Save(FaceCheckSettingsRequest req, CancellationToken ct)
    {
        if (req.Threshold is not { } threshold || double.IsNaN(threshold) || threshold < FaceCheckSettings.MinThreshold || threshold > FaceCheckSettings.MaxThreshold)
            return this.Problem400(string.Create(CultureInfo.InvariantCulture,
                $"Please enter a match threshold from {FaceCheckSettings.MinThreshold:0.00} to {FaceCheckSettings.MaxThreshold:0.00}."));
        if (req.Attempts is not { } attempts || attempts < FaceCheckSettings.MinAttempts || attempts > FaceCheckSettings.MaxAttempts)
            return this.Problem400($"Please enter the selfies allowed per punch, from {FaceCheckSettings.MinAttempts} to {FaceCheckSettings.MaxAttempts}.");
        try
        {
            await settings.SetAsync(FaceCheckSettings.ThresholdKey, Math.Round(threshold, 3).ToString("0.###", CultureInfo.InvariantCulture), UserId, ct);
            await settings.SetAsync(FaceCheckSettings.AttemptsKey, attempts.ToString(CultureInfo.InvariantCulture), UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the face check settings (is migration 0011 applied?)");
            return this.Problem400("The setting could not be saved. Please ask the administrator to apply database migration 0011.");
        }
        log.LogInformation("Face check set to threshold {Threshold}, {Attempts} selfies by {UserId}", threshold, attempts, UserId);
        return Ok(new MessageResponse("Face check settings saved."));
    }
}
