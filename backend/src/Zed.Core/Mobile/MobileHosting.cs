using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Zed.Core.Mobile;

public sealed class MobileOptions
{
    public const string Section = "Mobile";

    /// <summary>
    /// The setting of every app before 2026-11-18: Off turns every app off, Enforce enforces every app; Monitor (the
    /// default) leaves each app at its own mode (<see cref="DevicePolicy"/>: the staff apps SA and SURV Enforce, the unit's
    /// MSME and RA apps Monitor).
    /// </summary>
    public DeviceBindingMode DeviceBinding { get; set; } = DeviceBindingMode.Monitor;

    /// <summary>
    /// <c>Mobile:DeviceBindingApps:{app}</c> (SA, SURV, RA, MSME) = Off / Monitor / Enforce: one app's mode, over
    /// <see cref="DeviceBinding"/> (the emergency switch of one app; <see cref="DevicePolicy"/>).
    /// </summary>
    public Dictionary<string, DeviceBindingMode> DeviceBindingApps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The earlier switch of the site assessor app's one-phone rule: false keeps SA at Monitor (when not set per app).</summary>
    public bool? SaOnePhone { get; set; }

    /// <summary>In Enforce mode, also refuse calls that send no device id for a user who has a registered device.</summary>
    public bool RefuseMissingDevice { get; set; }

    /// <summary>
    /// 2026-12-19 (security audit M-03): <see cref="RefuseMissingDevice"/> for some apps only, <c>Mobile:RefuseMissingDeviceApps:{app}</c>
    /// = true / false (SA, SURV, RA, MSME): SA, whose released app always sends <c>deviceInfo</c>, can refuse a call without it while
    /// the MSME app, whose store copy never sends it, is left alone. Empty by default (today's behaviour).
    /// </summary>
    public Dictionary<string, bool> RefuseMissingDeviceApps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a call of <paramref name="app"/> without a device id is refused in Enforce mode.</summary>
    public bool RefusesMissingDevice(string app) =>
        RefuseMissingDeviceApps.TryGetValue(app, out var refuse) ? refuse : RefuseMissingDevice;

    /// <summary>
    /// The app sign-in token (<see cref="Mobile.AppTokens"/>): <c>Mobile:AppTokens:Mode</c> and per-app
    /// <c>Mobile:AppTokens:Apps:{MobileApps name}</c>. Monitor by default; Enforce only for apps whose installed builds send it.
    /// </summary>
    public AppTokenOptions AppTokens { get; set; } = new();

    /// <summary>How long an app token is good for (field users stay signed in offline for days).</summary>
    public int AppTokenDays { get; set; } = 30;

    /// <summary>
    /// Base64 of at least 32 random bytes; the same value on a deployment's mobile host and portal (a secret: settings
    /// "Common" section, never committed). Without it tokens are protected with Data Protection and only the issuing
    /// host can read them, so the portal cannot check the apps' calls to it.
    /// </summary>
    public string? AppTokenKey { get; set; }

    /// <summary>Legacy checkMsmeVersion / msmeVersionNo: when on, other app versions are told to update.</summary>
    public bool CheckMsmeVersion { get; set; }

    public string MsmeVersion { get; set; } = "1.0.0";

    /// <summary>
    /// Root of the old services site, which holds Photos/, Videos/ and the other upload folders.
    /// Point it at the existing folder so the portal keeps finding the files.
    /// </summary>
    public string StorageRoot { get; set; } = "App_Data/mobile-storage";

    /// <summary>Largest request accepted (photos are sent as base64 or multipart).</summary>
    public long MaxRequestBytes { get; set; } = 30 * 1024 * 1024;

    /// <summary>Largest single uploaded or base64 file.</summary>
    public long MaxFileBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>
    /// 2026-12-01: largest video accepted where an endpoint takes one (the consultant app's Owner Video Byte, at most 1 minute
    /// as the phone's camera records it). The endpoint raises its own request limit to fit; web.config does the same for IIS.
    /// </summary>
    public long MaxVideoBytes { get; set; } = 200L * 1024 * 1024;
}

/// <summary>
/// Base class for endpoints that the installed mobile apps call with the old contracts: no
/// sign-in, no anti-forgery token (the apps hold no cookies), MVC 5 binding and response formats.
/// Unhandled errors return the usual {status:"0"} body without the exception text.
/// Addresses are the old MVC default route, {controller}/{action}/{id}, case-insensitive; a
/// controller can replace them with its own [Route] (e.g. Pay/GetToken on the portal).
/// </summary>
[Route("[controller]/[action]/{id?}")]
[LegacyBinding]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
[LegacyErrors]
[ApiExplorerSettings(GroupName = "mobile-legacy")]
public abstract class LegacyMobileController : ControllerBase
{
    protected static ContentResult LegacyJson(object? value) => LegacyResults.Json(value);

    protected static ContentResult LegacyContent(string text, string? contentType = null) => LegacyResults.Content(text, contentType);

    protected static ContentResult Fail(string message) => LegacyResults.Json(ServiceResponse.Fail(message));

    protected string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Turns unhandled exceptions into a generic legacy failure body; details go to the log only.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class LegacyErrorsAttribute : Attribute, IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is OperationCanceledException && context.HttpContext.RequestAborted.IsCancellationRequested) return;
        var logger = context.HttpContext.RequestServices.GetService(typeof(ILogger<LegacyMobileController>)) as ILogger;
        if (ClientLeft(context.Exception, context.HttpContext))
        {
            // 2026-12-10 (zedv3 server log, 8 Dec: "Mobile call /msme/SubmitEvidenceV2 failed", ConnectionResetException "The client
            // has disconnected"): the phone lost its connection while sending the photo; nothing was saved and the app sends it
            // again. A warning, not a server error; no answer can reach the phone.
            logger?.LogWarning("Mobile call {Path} not finished: the app disconnected while sending ({Reason})", context.HttpContext.Request.Path,
                context.Exception.GetBaseException().Message);
            context.ExceptionHandled = true;
            return;
        }
        if (context.Exception is UnsafePathException)
        {
            logger?.LogWarning("Refused unsafe path in {Path}: {Message}", context.HttpContext.Request.Path, context.Exception.Message);
            context.Result = LegacyResults.Json(ServiceResponse.Fail("Invalid Data."));
        }
        else
        {
            logger?.LogError(context.Exception, "Mobile call {Path} failed", context.HttpContext.Request.Path);
            var result = LegacyResults.Json(ServiceResponse.Fail("An error has occurred, please try again later."));
            result.StatusCode = StatusCodes.Status500InternalServerError;
            context.Result = result;
        }
        context.ExceptionHandled = true;
    }

    /// <summary>The request ended because the app disconnected while sending it (a reset connection, a cut-off body).</summary>
    public static bool ClientLeft(Exception ex, HttpContext http) =>
        ex is Microsoft.AspNetCore.Connections.ConnectionResetException
        || ex.InnerException is Microsoft.AspNetCore.Connections.ConnectionResetException
        || (ex is IOException or BadHttpRequestException && http.RequestAborted.IsCancellationRequested);
}

public static class MobileHostingExtensions
{
    /// <summary>
    /// Collapses repeated slashes in the request path ("SA//SubmitAllocation" becomes "SA/SubmitAllocation"). The consultant
    /// app joins its base address ".../SA/" with paths that start with "/", and the old IIS/MVC 5 site routed those;
    /// ASP.NET Core does not match an empty segment. Must run before routing.
    /// </summary>
    public static IApplicationBuilder UseLegacyPathNormalization(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var path = context.Request.Path.Value;
        if (path is not null && path.Contains("//", StringComparison.Ordinal))
        {
            var collapsed = new System.Text.StringBuilder(path.Length);
            foreach (var c in path)
                if (c != '/' || collapsed.Length == 0 || collapsed[^1] != '/') collapsed.Append(c);
            context.Request.Path = new PathString(collapsed.ToString());
        }
        return next(context);
    });

    /// <summary>Legacy mobile support: options, device records, app sign-in tokens and upload storage.</summary>
    public static IServiceCollection AddLegacyMobile(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MobileOptions>(config.GetSection(MobileOptions.Section));
        services.AddSingleton<IDeviceBindings, SqlDeviceBindings>();
        services.AddMemoryCache();
        services.AddSingleton<AppTokens>();
        services.AddSingleton<MobileStorage>();
        return services;
    }
}
