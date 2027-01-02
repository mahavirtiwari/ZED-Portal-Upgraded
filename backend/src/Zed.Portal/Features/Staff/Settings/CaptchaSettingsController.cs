using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → Captcha Settings (new in V4): turns the captcha of the login, registration, contact and staff password reset
/// forms off, or chooses the portal's own 6-character captcha or Google reCAPTCHA (only when its keys are configured).
/// 2027-01-02 (the user, rule 102): Google is saved only after the Admin solved its box on the settings page, checked as a
/// sign-in is: with wrong keys, or a server that cannot reach Google, nobody could sign in any more, the Admin included.
/// Per system, in the system's own database (dbo.V4Settings, migration 0011). The MSME app's captcha is not affected.
/// </summary>
[Route("api/staff/settings/captcha")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class CaptchaSettingsController(ICaptchaSettings settings, RecaptchaVerifier google,
    IOptions<RecaptchaOptions> recaptcha, ILogger<CaptchaSettingsController> log) : StaffApiController
{
    /// <param name="Mode">"off", "text" or "google".</param>
    /// <param name="GoogleSiteKey">The public key, for the box that tests the keys; empty without keys.</param>
    public sealed record CaptchaSettingsResponse(string Mode, bool GoogleAvailable, string GoogleSiteKey = "");

    /// <param name="GoogleToken">Of the Google box solved on the settings page; needed for "google".</param>
    public sealed record CaptchaSettingsRequest(string? Mode, string? GoogleToken = null);

    [HttpGet]
    public async Task<CaptchaSettingsResponse> Get(CancellationToken ct) =>
        new((await settings.GetAsync(ct)).ToString().ToLowerInvariant(), settings.GoogleConfigured,
            settings.GoogleConfigured ? recaptcha.Value.SiteKey : "");

    [HttpPut]
    public async Task<IActionResult> Save(CaptchaSettingsRequest req, CancellationToken ct)
    {
        if (!Enum.TryParse<CaptchaMode>(req.Mode, ignoreCase: true, out var mode) || !Enum.IsDefined(mode) || int.TryParse(req.Mode, out _))
            return this.Problem400("Please select a captcha option.");
        if (mode == CaptchaMode.Google && !settings.GoogleConfigured)
            return this.Problem400("Google reCAPTCHA keys are not configured on this server.");
        if (mode == CaptchaMode.Google)
        {
            if (string.IsNullOrWhiteSpace(req.GoogleToken))
                return this.Problem400("Please tick the Google box first. It tests the keys.");
            switch (await google.CheckAsync(req.GoogleToken, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            {
                case GoogleCheck.NoAnswer:
                    return this.Problem400("Not saved. This server could not reach Google, so nobody could sign in with Google reCAPTCHA.");
                case GoogleCheck.Refused:
                    return this.Problem400("Not saved. Google did not accept the test. Please tick the box again; if it is refused again, the keys on the server are wrong.");
            }
        }
        try
        {
            await settings.SetAsync(mode, UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the captcha setting (is migration 0011 applied?)");
            return this.Problem400("The setting could not be saved. Please ask the administrator to apply database migration 0011.");
        }
        log.LogInformation("Captcha mode set to {Mode} by {UserId}", mode, UserId);
        return Ok(new MessageResponse("Captcha setting saved."));
    }
}
