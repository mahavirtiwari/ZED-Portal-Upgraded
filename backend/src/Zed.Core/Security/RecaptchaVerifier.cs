using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Zed.Core.Security;

public sealed class RecaptchaOptions
{
    public const string Section = "Recaptcha";

    /// <summary>
    /// Same switch as the legacy isEnabledCaptcha app setting. For the web forms it is only the default until the Admin
    /// chooses a captcha (Captcha Settings, <see cref="ICaptchaSettings"/>); the MSME app's captcha still follows it.
    /// </summary>
    public bool Enabled { get; set; } = true;
    public string SiteKey { get; set; } = "";
    /// <summary>Server secret. Keep it out of source control (user secrets / environment).</summary>
    public string SecretKey { get; set; } = "";

    /// <summary>
    /// Secret of the Android reCAPTCHA key the MSME app uses (SafetyNet verifyWithRecaptcha; a different key from the
    /// web one). Needed for the app's Msme/ValidateCaptcha; with Enabled and no value the app's captcha is refused.
    /// </summary>
    public string AppSecretKey { get; set; } = "";

    /// <summary>
    /// 2026-12-19 (security review I-04): the web pages' host names Google must report for a token (its "hostname"), comma
    /// separated, e.g. "zedv3.qci.org.in": a token solved on another site with the same key is refused. Empty (default, as
    /// before): not checked. Set it to every host name the portal is opened by (the address users type), on each portal.
    /// </summary>
    public string AllowedHostnames { get; set; } = "";

    /// <summary>
    /// 2026-12-19 (security review I-04): for a reCAPTCHA v3 key, the action the pages send; a token that carries another
    /// action is refused. Empty (default): not checked. A v2 token carries no action and is not affected.
    /// </summary>
    public string ExpectedAction { get; set; } = "";
}

public interface ICaptchaVerifier
{
    Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken ct = default);
}

/// <summary>Verifies the MSME app's reCAPTCHA tokens (Recaptcha:AppSecretKey).</summary>
public interface IAppCaptchaVerifier
{
    Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken ct = default);
}

/// <summary>What came of a token's check with Google.</summary>
public enum GoogleCheck
{
    Passed,
    /// <summary>Google (or the host name / action check) refused the token. Google says the same for a wrong secret key.</summary>
    Refused,
    /// <summary>Google could not be reached, or something else answered (a firewall's page).</summary>
    NoAnswer,
}

/// <summary>
/// Google's check of a web form's reCAPTCHA token. Used by <see cref="CaptchaVerifier"/> when the captcha mode is Google,
/// so it always checks (the mode, not Recaptcha:Enabled, decides whether a captcha is asked for).
/// </summary>
public sealed class RecaptchaVerifier(HttpClient http, IOptions<RecaptchaOptions> options, ILogger<RecaptchaVerifier> log)
{
    public async Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken ct = default) =>
        await CheckAsync(token, remoteIp, ct) == GoogleCheck.Passed;

    /// <summary>The same check, saying whether Google answered (Admin → Captcha Settings tests the keys with it).</summary>
    public Task<GoogleCheck> CheckAsync(string? token, string? remoteIp, CancellationToken ct = default) =>
        SiteVerify.CheckAsync(http, options.Value.SecretKey, "Recaptcha:SecretKey", token, remoteIp, log, ct,
            options.Value.AllowedHostnames, options.Value.ExpectedAction);
}

public sealed class RecaptchaAppVerifier(HttpClient http, IOptions<RecaptchaOptions> options, ILogger<RecaptchaAppVerifier> log)
    : IAppCaptchaVerifier
{
    public async Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken ct = default) =>
        !options.Value.Enabled
        || await SiteVerify.CheckAsync(http, options.Value.AppSecretKey, "Recaptcha:AppSecretKey", token, remoteIp, log, ct) == GoogleCheck.Passed;
}

internal static class SiteVerify
{
    public static async Task<GoogleCheck> CheckAsync(HttpClient http, string secret, string secretSetting,
        string? token, string? remoteIp, ILogger log, CancellationToken ct, string? allowedHostnames = null, string? expectedAction = null)
    {
        if (string.IsNullOrWhiteSpace(token)) return GoogleCheck.Refused;
        if (string.IsNullOrEmpty(secret))
        {
            log.LogError("Recaptcha is enabled but {Setting} is not configured.", secretSetting);
            return GoogleCheck.Refused;
        }

        var form = new Dictionary<string, string> { ["secret"] = secret, ["response"] = token };
        if (!string.IsNullOrEmpty(remoteIp)) form["remoteip"] = remoteIp;

        try
        {
            using var resp = await http.PostAsync("https://www.google.com/recaptcha/api/siteverify",
                new FormUrlEncodedContent(form), ct);
            var body = await resp.Content.ReadFromJsonAsync<SiteVerifyResponse>(ct);
            if (body is null) return GoogleCheck.NoAnswer;
            if (!body.Success) return GoogleCheck.Refused;
            var hosts = (allowedHostnames ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (hosts.Length > 0 && !hosts.Contains(body.Hostname?.Trim() ?? "", StringComparer.OrdinalIgnoreCase))
            {
                log.LogWarning("reCAPTCHA token of another host ({Hostname}) refused", body.Hostname);
                return GoogleCheck.Refused;
            }
            if (!string.IsNullOrWhiteSpace(expectedAction) && !string.IsNullOrEmpty(body.Action)
                && !string.Equals(body.Action, expectedAction.Trim(), StringComparison.Ordinal))
            {
                log.LogWarning("reCAPTCHA token of another action ({Action}) refused", body.Action);
                return GoogleCheck.Refused;
            }
            return GoogleCheck.Passed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Recaptcha verification call failed.");
            return GoogleCheck.NoAnswer;
        }
    }

    private sealed record SiteVerifyResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("hostname")] string? Hostname = null,
        [property: JsonPropertyName("action")] string? Action = null);
}
