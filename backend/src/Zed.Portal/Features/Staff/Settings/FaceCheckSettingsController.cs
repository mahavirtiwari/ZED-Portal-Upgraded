using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// 2026-12-04 (the user): Admin → Face Check, the punch selfie face check of the ZED SA and ZED Consultant apps
/// (<see cref="FaceCheckSettings"/>): the match threshold (cosine score of the selfie and the registered photo, 0.20 - 0.90,
/// default 0.363) and the selfies a punch may take before it is accepted and flagged (1 - 5, default 3). 2026-12-14: the liveness
/// minimum of the head-turned second shot (<see cref="FaceLiveness"/>, 0.02 - 0.40, default 0.08). Main's dbo.V4Settings,
/// read by the three app APIs through IMainSettings (the Admin of all three portals works on main). 2026-12-14 (the user: "Add a
/// minimum app version"): the least version of the ZED SA and ZED Consultant apps (<see cref="AppVersions"/>, blank: none), saved
/// on its own; an older app cannot sign in or punch.
/// </summary>
[Route("api/staff/settings/face-check")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class FaceCheckSettingsController(IPortalSettings settings, ILogger<FaceCheckSettingsController> log) : StaffApiController
{
    public sealed record FaceCheckSettingsResponse(double Threshold, int Attempts, double DefaultThreshold, int DefaultAttempts,
        double MinThreshold, double MaxThreshold, int MinAttempts, int MaxAttempts,
        double Liveness, double DefaultLiveness, double MinLiveness, double MaxLiveness,
        string AssessorAppMinimum = "", string ConsultantAppMinimum = "");

    /// <summary>2026-12-14: the least app versions; blank: no minimum.</summary>
    public sealed record AppVersionsRequest(string? AssessorAppMinimum, string? ConsultantAppMinimum);

    public sealed record AppVersionsSaved(string Message, string AssessorAppMinimum, string ConsultantAppMinimum);

    /// <param name="Attempts">2026-12-13 (Admin audit follow-up): read as a number, so 2.5 gets the page's message (an int gave a binding error).</param>
    /// <param name="Liveness">2026-12-14; left out: kept as it is.</param>
    public sealed record FaceCheckSettingsRequest(double? Threshold, double? Attempts, double? Liveness = null);

    /// <summary>2026-12-13 (Admin audit follow-up): what was stored (the threshold rounded to 3 decimals), for the page to show.</summary>
    public sealed record FaceCheckSaved(string Message, double Threshold, int Attempts, double Liveness);

    [HttpGet]
    public async Task<FaceCheckSettingsResponse> Get(CancellationToken ct) => new(
        FaceCheckSettings.Threshold(await settings.GetAsync(FaceCheckSettings.ThresholdKey, ct)),
        FaceCheckSettings.Attempts(await settings.GetAsync(FaceCheckSettings.AttemptsKey, ct)),
        FaceCheckSettings.DefaultThreshold, FaceCheckSettings.DefaultAttempts,
        FaceCheckSettings.MinThreshold, FaceCheckSettings.MaxThreshold, FaceCheckSettings.MinAttempts, FaceCheckSettings.MaxAttempts,
        FaceCheckSettings.Liveness(await settings.GetAsync(FaceCheckSettings.LivenessKey, ct)), FaceCheckSettings.DefaultLiveness,
        FaceCheckSettings.MinLiveness, FaceCheckSettings.MaxLiveness,
        await StoredVersionAsync(AppVersions.AssessorKey, ct), await StoredVersionAsync(AppVersions.ConsultantKey, ct));

    private async Task<string> StoredVersionAsync(string key, CancellationToken ct)
    {
        var stored = (await settings.GetAsync(key, ct))?.Trim();
        return AppVersions.IsVersion(stored) ? stored! : "";
    }

    /// <summary>2026-12-14: the least app versions (blank: none). An app below its minimum is asked to update.</summary>
    [HttpPut("app-versions")]
    public async Task<IActionResult> SaveAppVersions(AppVersionsRequest req, CancellationToken ct)
    {
        var assessor = req.AssessorAppMinimum?.Trim() ?? "";
        var consultant = req.ConsultantAppMinimum?.Trim() ?? "";
        if ((assessor.Length > 0 && !AppVersions.IsVersion(assessor)) || (consultant.Length > 0 && !AppVersions.IsVersion(consultant)))
            return this.Problem400("Please enter a version such as 2.0.790 (numbers with dots), or leave it blank for no minimum.");
        try
        {
            await settings.SetAsync(AppVersions.AssessorKey, assessor, UserId, ct);
            await settings.SetAsync(AppVersions.ConsultantKey, consultant, UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the minimum app versions (is migration 0011 applied?)");
            return this.Problem400("The setting could not be saved. Please ask the administrator to apply database migration 0011.");
        }
        log.LogInformation("Minimum app versions set to ZED SA {Assessor}, ZED Consultant {Consultant} by {UserId}", assessor, consultant, UserId);
        return Ok(new AppVersionsSaved("Minimum app versions saved.", assessor, consultant));
    }

    [HttpPut]
    public async Task<IActionResult> Save(FaceCheckSettingsRequest req, CancellationToken ct)
    {
        if (req.Threshold is not { } threshold || double.IsNaN(threshold) || threshold < FaceCheckSettings.MinThreshold || threshold > FaceCheckSettings.MaxThreshold)
            return this.Problem400(string.Create(CultureInfo.InvariantCulture,
                $"Please enter a match threshold from {FaceCheckSettings.MinThreshold:0.00} to {FaceCheckSettings.MaxThreshold:0.00}."));
        if (req.Attempts is not { } count || count != Math.Floor(count) || count < FaceCheckSettings.MinAttempts || count > FaceCheckSettings.MaxAttempts)
            return this.Problem400($"Please enter the selfies allowed per punch, from {FaceCheckSettings.MinAttempts} to {FaceCheckSettings.MaxAttempts}.");
        if (req.Liveness is { } l && (double.IsNaN(l) || l < FaceCheckSettings.MinLiveness || l > FaceCheckSettings.MaxLiveness))
            return this.Problem400(string.Create(CultureInfo.InvariantCulture,
                $"Please enter a liveness minimum from {FaceCheckSettings.MinLiveness:0.00} to {FaceCheckSettings.MaxLiveness:0.00}."));
        var attempts = (int)count;
        var stored = Math.Round(threshold, 3);
        var liveness = req.Liveness is { } live ? Math.Round(live, 3) : (double?)null;
        try
        {
            await settings.SetAsync(FaceCheckSettings.ThresholdKey, stored.ToString("0.###", CultureInfo.InvariantCulture), UserId, ct);
            await settings.SetAsync(FaceCheckSettings.AttemptsKey, attempts.ToString(CultureInfo.InvariantCulture), UserId, ct);
            if (liveness is { } lv) await settings.SetAsync(FaceCheckSettings.LivenessKey, lv.ToString("0.###", CultureInfo.InvariantCulture), UserId, ct);
            else liveness = FaceCheckSettings.Liveness(await settings.GetAsync(FaceCheckSettings.LivenessKey, ct));
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the face check settings (is migration 0011 applied?)");
            return this.Problem400("The setting could not be saved. Please ask the administrator to apply database migration 0011.");
        }
        log.LogInformation("Face check set to threshold {Threshold}, {Attempts} selfies, liveness {Liveness} by {UserId}", stored, attempts, liveness, UserId);
        return Ok(new FaceCheckSaved("Face check settings saved.", stored, attempts, liveness!.Value));
    }
}
