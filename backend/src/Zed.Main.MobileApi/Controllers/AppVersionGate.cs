using Microsoft.AspNetCore.Http;
using Zed.Core.Content;
using Zed.Core.Http;
using Zed.Core.Maintenance;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-14 (the user: "Add a minimum app version"): the Admin's least version of the ZED SA app (<see cref="SAController"/>,
/// main and surveillance) and of the ZED Consultant app (the consultancy controller), <see cref="AppVersions"/>. Checked at sign-in
/// and on the punch (SA/CheckFace, SA/SubmitAttendance): an older app cannot leave out the head-turned selfie of the face check.
/// </summary>
internal static class AppVersionGate
{
    public const string Assessor = "assessor";
    public const string Consultant = "consultant";

    /// <summary>True when the app's version is below the Admin's minimum for <paramref name="app"/>.</summary>
    public static async Task<bool> IsOutdatedAsync(HttpContext http, string app, string? version, CancellationToken ct)
    {
        var settings = http.RequestServices.GetService<IMainSettings>();
        if (settings is null) return false;
        var minimum = await AppVersions.MinimumAsync(settings, app == Consultant ? AppVersions.ConsultantKey : AppVersions.AssessorKey, ct);
        return AppVersions.IsBelow(version, minimum);
    }

    /// <summary>The version a multipart request carries (the apps add <c>version</c> to every request), or null.</summary>
    public static string? FormVersion(HttpContext http) =>
        http.Request.HasFormContentType && http.Request.Form.TryGetValue("version", out var v) ? v.ToString() : null;

    /// <summary>
    /// The punch's refusal for an app below the minimum (status "2", the app's own Admin text asking to update, as the sign-in
    /// shows it), or null. An older app keeps the refused punch on the phone; the updated app sends it.
    /// </summary>
    public static async Task<string?> PunchRefusalAsync(HttpContext http, string app, CancellationToken ct)
    {
        if (!await IsOutdatedAsync(http, app, FormVersion(http), ct)) return null;
        return await UpdateTextAsync(http, app, ct);
    }

    /// <summary>The app's "update the app" text as the Admin set it (Admin → Texts), else the standard wording.</summary>
    public static Task<string> UpdateTextAsync(HttpContext http, string app, CancellationToken ct) =>
        TextAsync(http, $"app.{app}.login.flow.updateApp", "Please update the app.", ct);

    /// <summary>An app text as the Admin set it (Admin → Texts), else its standard wording.</summary>
    public static async Task<string> TextAsync(HttpContext http, string key, string fallback, CancellationToken ct)
    {
        var standard = ContentCatalogue.Blocks.FirstOrDefault(b => b.Key == key)?.DefaultHtml ?? fallback;
        var texts = http.RequestServices.GetService<ContentTexts>();
        var host = http.RequestServices.GetService<PortalHost>();
        if (texts is null || host is null) return standard;
        try
        {
            var text = (await texts.ForAsync(host.System, ContentChannel.App, ct)).FirstOrDefault(t => t.Key == key);
            return text is { Enabled: true, Html.Length: > 0 } ? text.Html : standard;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return standard;
        }
    }
}
