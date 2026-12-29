using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Zed.Core.Http;

/// <summary>Security:ContentSecurityPolicy: how the portals' pages carry their Content-Security-Policy.</summary>
public enum CspMode
{
    /// <summary>Content-Security-Policy-Report-Only: nothing is blocked, the browser reports what would be (Admin → Server Logs).</summary>
    ReportOnly,
    /// <summary>Content-Security-Policy: the browser blocks what the policy does not allow.</summary>
    Enforce,
    /// <summary>No policy header.</summary>
    Off,
}

/// <summary>
/// 2026-12-19 (security audit M-09, I-05): the browser security headers of every response of the three portals and the mobile
/// API hosts. All responses: <c>X-Content-Type-Options: nosniff</c>, <c>X-Frame-Options: SAMEORIGIN</c> (the three portals
/// are one origin, /, /Consultancy and /surveillance, so a portal page may still frame another's), <c>Referrer-Policy</c> and
/// <c>Permissions-Policy</c>. The portals' HTML pages also get a Content-Security-Policy built from what the Angular apps load
/// (Google Fonts, reCAPTCHA, the Bhashini plugin, Google Maps and video frames, blob: previews), report-only until the
/// Admin's Server Logs show no violations (Security:ContentSecurityPolicy = Enforce then). HSTS: Security:HstsMaxAgeDays and
/// Security:HstsIncludeSubDomains (defaults: 30 days without subdomains, as before).
/// </summary>
public static partial class SecurityHeaders
{
    public const string CspSetting = "Security:ContentSecurityPolicy";
    /// <summary>Other sites allowed to frame the portals (space- or comma-separated origins); empty = this origin only.</summary>
    public const string FrameAncestorsSetting = "Security:FrameAncestors";
    /// <summary>The Referrer-Policy value; default <see cref="DefaultReferrerPolicy"/>.</summary>
    public const string ReferrerPolicySetting = "Security:ReferrerPolicy";
    /// <summary>Whether browsers send violation reports to <see cref="ReportPath"/> (default true; false = no report-uri).</summary>
    public const string CspReportsSetting = "Security:CspReports";
    public const string HstsMaxAgeDaysSetting = "Security:HstsMaxAgeDays";
    public const string HstsIncludeSubDomainsSetting = "Security:HstsIncludeSubDomains";

    /// <summary>
    /// The browsers' own default, sent explicitly: other sites get only the origin, never the path or query (report, feedback
    /// and MIS links carry their token there), and CCAvenue still sees which site the payment form came from.
    /// </summary>
    public const string DefaultReferrerPolicy = "strict-origin-when-cross-origin";

    /// <summary>Where browsers post CSP violation reports, under each portal's path base.</summary>
    public const string ReportPath = "/api/security/csp-report";

    /// <summary>The web pages ask for the location (MSME entry page); 2026-12-30: the microphone too (voice typing in the comment boxes,
    /// the browser asks the user first). No page uses the camera or payment API.</summary>
    public const string PermissionsPolicy = "camera=(), microphone=(self), geolocation=(self), payment=(), usb=()";

    public static CspMode Mode(IConfiguration config) =>
        Enum.TryParse<CspMode>(config[CspSetting]?.Replace("-", "").Trim(), ignoreCase: true, out var m) ? m : CspMode.ReportOnly;

    /// <summary>The HSTS header's settings (UseHsts in the hosts reads them).</summary>
    public static IServiceCollection AddZedSecurityHeaders(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<HstsOptions>(o =>
        {
            var days = int.TryParse(config[HstsMaxAgeDaysSetting], out var d) && d > 0 ? d : 30;
            o.MaxAge = TimeSpan.FromDays(days);
            o.IncludeSubDomains = bool.TryParse(config[HstsIncludeSubDomainsSetting], out var sub) && sub;
        });
        return services;
    }

    /// <summary>
    /// The headers of every response. <paramref name="contentSecurityPolicy"/>: false on the mobile API hosts (JSON for the
    /// apps; the apps' payment pages are served by the portals).
    /// </summary>
    public static IApplicationBuilder UseZedSecurityHeaders(this IApplicationBuilder app, bool contentSecurityPolicy = true)
    {
        var config = app.ApplicationServices.GetRequiredService<IConfiguration>();
        var env = app.ApplicationServices.GetService<IWebHostEnvironment>();
        var spa = new SpaInlineScripts(env);
        return app.Use((ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                var h = ctx.Response.Headers;
                h.XContentTypeOptions = "nosniff";
                var ancestors = FrameAncestors(config);
                // X-Frame-Options cannot name other sites: only CSP frame-ancestors then (every current browser reads it).
                if (ancestors.Count == 0) h.XFrameOptions = "SAMEORIGIN";
                h["Referrer-Policy"] = config[ReferrerPolicySetting] is { Length: > 0 } rp ? rp.Trim() : DefaultReferrerPolicy;
                h["Permissions-Policy"] = PermissionsPolicy;
                if (contentSecurityPolicy && IsHtml(ctx.Response.ContentType) && Mode(config) is var mode && mode != CspMode.Off)
                {
                    var report = !string.Equals(config[CspReportsSetting], "false", StringComparison.OrdinalIgnoreCase)
                        ? ctx.Request.PathBase.Value + ReportPath : null;
                    var gateway = ctx.RequestServices.GetService<Zed.Core.Payments.CcAvenueSettings>()?.Current.GatewayUrl;
                    var policy = Policy(spa.Hashes(), ancestors, gateway, report);
                    h[mode == CspMode.Enforce ? "Content-Security-Policy" : "Content-Security-Policy-Report-Only"] = policy;
                }
                else if (contentSecurityPolicy && Mode(config) == CspMode.Enforce)
                {
                    // Not a page (JSON, files): only who may frame it.
                    h.ContentSecurityPolicy = "frame-ancestors " + string.Join(' ', ["'self'", .. ancestors]);
                }
                return Task.CompletedTask;
            });
            return next(ctx);
        });
    }

    private static bool IsHtml(string? contentType) =>
        contentType is not null && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Security:FrameAncestors origins (https only, no paths).</summary>
    public static IReadOnlyList<string> FrameAncestors(IConfiguration config)
    {
        var section = config.GetSection(FrameAncestorsSetting);
        var values = section.Value is { } single ? [single] : section.GetChildren().Select(c => c.Value).OfType<string>();
        return values.SelectMany(v => v.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(Origin).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The https origin of an address, else null.</summary>
    internal static string? Origin(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Length > 0
            ? u.GetLeftPart(UriPartial.Authority).ToLowerInvariant()
            : null;

    private const string Bhashini = "https://translation-plugin.bhashini.co.in";

    /// <summary>
    /// The pages' policy. Scripts: the app's own files, the inline start-up script of index.html (by hash), reCAPTCHA and the
    /// Bhashini plugin. Styles: Angular adds component styles inline. Images, videos and frames: any https address (photos of
    /// the old systems, the Admin's NC help videos and pages, Google Maps). Forms: the portal and the payment gateway.
    /// </summary>
    public static string Policy(IReadOnlyCollection<string> scriptHashes, IReadOnlyCollection<string> frameAncestors, string? gatewayUrl, string? reportUri)
    {
        var forms = new List<string> { "'self'", "https://secure.ccavenue.com", "https://test.ccavenue.com" };
        if (Origin(gatewayUrl) is { } g && !forms.Contains(g, StringComparer.OrdinalIgnoreCase)) forms.Add(g);
        var parts = new List<string>
        {
            "default-src 'self'",
            "script-src " + string.Join(' ', ["'self'", .. scriptHashes.Select(h => $"'sha256-{h}'"),
                "https://www.google.com/recaptcha/", "https://www.gstatic.com/recaptcha/", Bhashini]),
            "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com " + Bhashini,
            "font-src 'self' data: https://fonts.gstatic.com",
            "img-src 'self' data: blob: https:",
            "media-src 'self' blob: https:",
            "connect-src 'self' " + Bhashini,
            "frame-src 'self' blob: https:",
            "worker-src 'self' blob:",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action " + string.Join(' ', forms),
            "frame-ancestors " + string.Join(' ', ["'self'", .. frameAncestors]),
        };
        if (reportUri is not null) parts.Add("report-uri " + reportUri);
        return string.Join("; ", parts);
    }

    /// <summary>The SHA-256 of index.html's inline scripts (Angular's stylesheet loader), read again when the file changes.</summary>
    private sealed class SpaInlineScripts(IWebHostEnvironment? env)
    {
        private (DateTimeOffset Modified, IReadOnlyCollection<string> Hashes)? cached;

        public IReadOnlyCollection<string> Hashes()
        {
            try
            {
                var file = env?.WebRootFileProvider?.GetFileInfo("index.html");
                if (file is null || !file.Exists) return [];
                if (cached is { } c && c.Modified == file.LastModified) return c.Hashes;
                using var stream = file.CreateReadStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var hashes = InlineScriptHashes(reader.ReadToEnd());
                cached = (file.LastModified, hashes);
                return hashes;
            }
            catch (IOException)
            {
                return cached?.Hashes ?? [];
            }
        }
    }

    [GeneratedRegex(@"<script(?![^>]*\bsrc\s*=)[^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();

    /// <summary>The base64 SHA-256 of each inline script of a page (what CSP's 'sha256-…' sources name).</summary>
    public static IReadOnlyCollection<string> InlineScriptHashes(string html) =>
        InlineScript().Matches(html).Select(m => m.Groups[1].Value).Where(s => s.Length > 0)
            .Select(s => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)))).Distinct().ToList();

    // ------------------------------------------------------------------ violation reports

    /// <summary>The largest report read; bigger ones are refused (413).</summary>
    public const int MaxReportBytes = 16 * 1024;

    /// <summary>Per address: 10 reports a minute; then the same violation once in 10 minutes per host.</summary>
    private static readonly PartitionedRateLimiter<string> ReportLimiter = PartitionedRateLimiter.Create<string, string>(ip =>
        RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));

    private static readonly ConcurrentDictionary<string, DateTime> RecentReports = new(StringComparer.Ordinal);

    /// <summary>
    /// POST {path base}/api/security/csp-report, anonymous: the browser's violation report (report-uri or Reporting API format),
    /// logged as a warning (Admin → Server Logs) with addresses cut to scheme, host and path (no query: links carry tokens).
    /// </summary>
    public static IEndpointRouteBuilder MapZedCspReports(this IEndpointRouteBuilder app)
    {
        app.MapPost(ReportPath, async (HttpContext ctx, ILoggerFactory logs) =>
        {
            if (ctx.Request.ContentLength is > MaxReportBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var lease = ReportLimiter.AttemptAcquire(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            if (!lease.IsAcquired) return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            var buffer = new byte[MaxReportBytes + 1];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await ctx.Request.Body.ReadAsync(buffer.AsMemory(read), ctx.RequestAborted)) > 0) read += n;
            if (read > MaxReportBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            var log = logs.CreateLogger("Zed.Security.Csp");
            foreach (var v in ReadReports(buffer.AsSpan(0, read)))
            {
                var key = v.Directive + "|" + v.Blocked;
                var now = DateTime.UtcNow;
                if (RecentReports.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(10)) continue;
                RecentReports[key] = now;
                if (RecentReports.Count > 500)
                    foreach (var old in RecentReports.Where(r => now - r.Value >= TimeSpan.FromMinutes(10)).Select(r => r.Key).ToList()) RecentReports.TryRemove(old, out _);
                log.LogWarning("Content-Security-Policy ({Disposition}): {Directive} blocked {Blocked} on {Page} ({Source})",
                    v.Disposition, v.Directive, v.Blocked, v.Page, v.Source);
            }
            return Results.NoContent();
        }).AllowAnonymous();
        return app;
    }

    public sealed record Violation(string Directive, string Blocked, string Page, string Source, string Disposition);

    /// <summary>The violations of a report body: <c>{"csp-report":{…}}</c> (report-uri) or <c>[{"type":"csp-violation","body":{…}}]</c>.</summary>
    public static IReadOnlyList<Violation> ReadReports(ReadOnlySpan<byte> body)
    {
        var list = new List<Violation>();
        try
        {
            var reader = new Utf8JsonReader(body);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("csp-report", out var r) && r.ValueKind == JsonValueKind.Object)
                list.Add(Read(r, "violated-directive", "effective-directive", "blocked-uri", "document-uri", "source-file", "line-number", "disposition"));
            else if (root.ValueKind == JsonValueKind.Array)
                foreach (var item in root.EnumerateArray().Take(20))
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object)
                        list.Add(Read(b, "effectiveDirective", "effectiveDirective", "blockedURL", "documentURL", "sourceFile", "lineNumber", "disposition"));
        }
        catch (JsonException)
        {
        }
        return list;
    }

    private static Violation Read(JsonElement e, string directive, string effective, string blocked, string page, string source, string line, string disposition)
    {
        string S(string name) => e.TryGetProperty(name, out var p) ? p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : p.ToString() : "";
        var d = S(effective) is { Length: > 0 } eff ? eff : S(directive);
        var src = Address(S(source));
        if (S(line) is { Length: > 0 } l && src.Length > 0) src += ":" + Cut(l, 10);
        return new Violation(Cut(d, 60), Address(S(blocked)), Address(S(page)), src, Cut(S(disposition), 20));
    }

    /// <summary>Scheme, host and path of an address (no query or fragment), or the keyword the browser sent (inline, eval, data…).</summary>
    internal static string Address(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            return Cut(u.GetLeftPart(UriPartial.Path), 200);
        var cut = value.Split('?', '#')[0];
        return Cut(cut.Length > 0 && cut.Contains(':') && !cut.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? cut.Split(':')[0] : cut, 200);
    }

    private static string Cut(string s, int max)
    {
        var clean = new string(s.Where(ch => !char.IsControl(ch)).ToArray());
        return clean.Length > max ? clean[..max] : clean;
    }
}
