using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Finance;
using Zed.Core.Payments;
using Zed.Core.Security;

namespace Zed.Core.Http;

public static class RateLimitPolicies
{
    /// <summary>Login, OTP and lookup endpoints: 10 requests per minute per client IP.</summary>
    public const string Sensitive = "sensitive";

    /// <summary>Staff "Forgot password?" requests: 5 per 15 minutes per client IP (each account is also limited, migration 0008).</summary>
    public const string PasswordReset = "password-reset";

    /// <summary>New captcha pictures: 30 per minute per client IP.</summary>
    public const string Captcha = "captcha";

    /// <summary>2026-12-04 (security review): mobile punch selfie face checks, 20 a minute per app user (per address without a token).</summary>
    public const string MobileFaceCheck = "mobile-face-check";

    /// <summary>2026-12-04 (security review): site tour photo uploads, 60 a minute per app user (per address without a token).</summary>
    public const string MobileSiteTour = "mobile-site-tour";

    /// <summary>2026-12-04 (security review): Owner Video Byte uploads, 5 a minute per app user (per address without a token).</summary>
    public const string MobileOwnerVideo = "mobile-owner-video";

    /// <summary>
    /// 2026-12-19 (security review H-01/M-11): the anonymous CCAvenue callbacks (browser redirects, the app's result pages and
    /// the reconciliation push), per client address: 30 a minute (RateLimits:PaymentCallback). Generous for CCAvenue's own
    /// pushes and a family's browsers behind one address; it stops probing the callbacks as a padding oracle and flooding the log.
    /// </summary>
    public const string PaymentCallback = "payment-callback";

    /// <summary>2027-01-02 (rule 108): the public counters page, 60 a minute per client address (RateLimits:PublicCounters).</summary>
    public const string PublicCounters = "public-counters";

    /// <summary>2027-01-02 (rule 101): the public page of the incentives given, 120 a minute per client address (RateLimits:PublicIncentives).</summary>
    public const string PublicIncentives = "public-incentives";

    /// <summary>Its "Check one unit": 10 numbers a minute per client address, so that nobody tries numbers one after another (RateLimits:PublicIncentiveCheck).</summary>
    public const string PublicIncentiveCheck = "public-incentive-check";

    /// <summary>2027-01-02 (rule 107): the public list of certified units, 120 a minute per client address (RateLimits:PublicCertifiedList).</summary>
    public const string PublicCertifiedList = "public-certified-list";

    /// <summary>The mobile policies, answered with the apps' legacy failure text when refused (mobile Program.cs).</summary>
    public static readonly IReadOnlySet<string> Mobile = new HashSet<string>(StringComparer.Ordinal) { MobileFaceCheck, MobileSiteTour, MobileOwnerVideo };
}

public static class ZedHostingExtensions
{
    /// <summary>
    /// The Sensitive rate limit's bucket. Not signed in (sign-in, reset, verification): one bucket per address for all
    /// those endpoints together, so guesses cannot be spread over the apps' login endpoints. Signed in: per user and
    /// endpoint, so one user's payments or uploads never use up another's, or the sign-ins of their office.
    /// 2026-12-13 (code review): keyed by the user id and role claims (a user id can have several roles), and the limiter runs
    /// after the authentication (UseZedPlatform), which it did not before: every signed-in call was counted by address.
    /// </summary>
    public static string SensitivePartition(HttpContext ctx) =>
        ctx.User.Identity?.IsAuthenticated == true && ctx.User.FindFirst(Zed.Core.Security.ZedClaims.UserId)?.Value is { Length: > 0 } user
            ? "u:" + user + "#" + ctx.User.FindFirst(Zed.Core.Security.ZedClaims.RoleId)?.Value + "|" + ctx.Request.Path.Value?.ToLowerInvariant()
            : "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    /// <summary>A mobile limit a minute: <c>RateLimits:{policy}</c> when set (1 or more), else <paramref name="usual"/>.</summary>
    private static int MobileLimit(IConfiguration config, string policy, int usual) =>
        int.TryParse(config["RateLimits:" + policy], out var n) && n > 0 ? n : usual;

    /// <summary>
    /// The mobile rate limits' bucket: the app user of a readable X-Zed-App-Token (the filters check it is that user's after),
    /// else the client address. Read here because the limiter runs before the controllers' filters.
    /// </summary>
    internal static string MobileUserPartition(HttpContext ctx)
    {
        var token = ctx.Request.Headers[Zed.Core.Mobile.AppTokens.Header].ToString();
        if (token.Length > 0 && ctx.RequestServices.GetService<Zed.Core.Mobile.AppTokens>()?.Read(token) is { } read && !string.IsNullOrWhiteSpace(read.User))
            return "u:" + read.App + ":" + read.User.Trim().ToUpperInvariant();
        return "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }

    /// <summary>Wiring shared by the Main, Consultancy and Surveillance APIs.</summary>
    public static IServiceCollection AddZedPlatform(
        this IServiceCollection services, IConfiguration config, string defaultDatabase, string authCookieName)
    {
        services.AddControllers(o =>
        {
            o.Filters.AddService<ValidateAntiforgeryFilter>();
            o.Filters.AddService<Zed.Core.Maintenance.MaintenanceFilter>();   // 2026-11-15: Admin → Maintenance mode
        });
        services.AddZedAuthentication(authCookieName);
        services.AddZedDataProtection(config, applicationName: authCookieName);
        services.AddZedServices(config, defaultDatabase);
        // Admin → Settings → Payment Gateway and Invoices: a saved CCAvenue account replaces the file's (read every 30 s).
        // Portals only: the payments run there, the mobile API hosts take none.
        services.AddSingleton<CcAvenueSettings>();
        services.AddHostedService<CcAvenueSettingsRefresher>();
        services.AddTransient<Microsoft.Extensions.Options.IOptions<CcAvenueOptions>>(sp =>
            Microsoft.Extensions.Options.Options.Create(sp.GetRequiredService<CcAvenueSettings>().Current));
        // 2026-12-19 (security review H-01): CCAvenue's Order Status API, asked before a payment is recorded (CcAvenue:VerifyOrderStatus).
        services.AddHttpClient<CcAvenueOrderStatus>(c => c.Timeout = TimeSpan.FromSeconds(15));
        return services;
    }

    /// <summary>
    /// Services without the browser parts (cookies, anti-forgery, Angular files); the mobile API
    /// host uses this on its own.
    /// </summary>
    public static IServiceCollection AddZedServices(this IServiceCollection services, IConfiguration config, string defaultDatabase)
    {
        services.AddProblemDetails();
        services.AddOpenApi();
        // 2026-11-21 (the user: "add logger"): warnings and errors also go to {content root}\logs\zed-yyyyMMdd.jsonl, readable
        // in Admin → Server Logs without access to the server (Zed.Core.Logging).
        services.Configure<Zed.Core.Logging.FileLogOptions>(config.GetSection(Zed.Core.Logging.FileLogOptions.Section));
        services.AddSingleton<Zed.Core.Logging.FileLoggerProvider>();
        services.AddSingleton<ILoggerProvider>(sp => sp.GetRequiredService<Zed.Core.Logging.FileLoggerProvider>());
        // 2026-12-02: no Windows Event Log logger (added by the default builder on Windows). On zedv3 the app pool may not
        // write to the source '.NET Runtime': logging a start-up error then threw "Cannot open log for source" and the
        // portal did not start at all (server log, 30 Nov, during a database outage). The file log above keeps every error.
        foreach (var d in services.Where(d => d.ServiceType == typeof(ILoggerProvider) && d.ImplementationType?.Name == "EventLogLoggerProvider").ToList())
            services.Remove(d);
        services.Configure<PortalOptions>(config.GetSection(PortalOptions.Section));
        // 2026-12-19 (security review M-12): the most pixels an uploaded picture may decode to (Images:MaxPixels).
        Zed.Core.Mobile.ImageLimits.Configure(config[Zed.Core.Mobile.ImageLimits.Setting]);

        ZedDatabaseNames.Configure(config);
        services.AddSingleton<ISqlExecutor>(_ => new SqlExecutor(config.RequireConnectionString(defaultDatabase)));
        // The certification levels for every level check and list (main's dbo.SectionTypes; 2026-11-08, generic levels).
        services.AddHostedService(sp => new LevelRegistryRefresher(sp.GetRequiredService<IServiceScopeFactory>(), config,
            sp.GetRequiredService<ILogger<LevelRegistryRefresher>>(), fromOtherDatabase: defaultDatabase != ZedDatabases.Main));

        services.Configure<RecaptchaOptions>(config.GetSection(RecaptchaOptions.Section));
        services.AddHttpClient<RecaptchaVerifier>();
        services.AddSingleton<IPortalSettings, PortalSettings>();
        // 2026-11-15: what the Admin sets on the main portal for every portal and app (maintenance, branding).
        services.AddSingleton<Zed.Core.Maintenance.IMainSettings, Zed.Core.Maintenance.MainSettings>();
        services.AddSingleton<Zed.Core.Maintenance.MaintenanceState>();
        // 2026-12-04: the punch selfie face check (OpenCV on this server; the models load on first use, never at start-up).
        services.AddSingleton<Zed.Core.Faces.IFaceMatcher>(sp => new Zed.Core.Faces.OpenCvFaceMatcher(Zed.Core.Faces.OpenCvFaceMatcher.DefaultFolder,
            sp.GetRequiredService<ILogger<Zed.Core.Faces.OpenCvFaceMatcher>>()));
        services.AddHttpClient(Zed.Core.Faces.FaceReferences.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(8));
        services.AddSingleton<Zed.Core.Faces.FaceReferences>();
        services.AddScoped<Zed.Core.Maintenance.MaintenanceFilter>();
        services.AddSingleton<ICaptchaSettings, CaptchaSettings>();
        services.AddSingleton<EmailAddresses>();
        services.AddSingleton<TextCaptcha>();
        services.AddTransient<ICaptchaVerifier, CaptchaVerifier>();
        services.AddSingleton<ILoginAudit, SqlLoginAudit>();
        services.AddSingleton<IMsmeEditHistory, SqlMsmeEditHistory>();
        services.AddHttpClient<IAppCaptchaVerifier, RecaptchaAppVerifier>();

        services.Configure<EmailOptions>(config.GetSection(EmailOptions.Section));
        // The Admin's mail servers per module (Email Settings); without one, Email:Profiles of the configuration.
        services.AddSingleton<ISmtpServers, SqlSmtpServers>();
        services.AddSingleton<SmtpEmailSender>();
        // The Admin's Email Templates: switched-off mails are not sent, own subjects replace the standard ones.
        services.AddSingleton<IEmailSender>(sp => new TemplatedEmailSender(sp.GetRequiredService<SmtpEmailSender>(), sp.GetRequiredService<ILogger<TemplatedEmailSender>>()));
        services.AddSingleton<IEmailTemplateStore, SqlEmailTemplateStore>();
        // The Admin's Texts: disclaimers, instructions, undertakings and pledges of the web pages and the apps.
        services.AddSingleton<Zed.Core.Content.IContentBlockStore, Zed.Core.Content.SqlContentBlockStore>();
        services.AddSingleton<Zed.Core.Content.ContentTexts>();
        // Who may open each document of Admin → Documents/Videos (the MSMEs only when the Admin set nothing).
        services.AddSingleton<Zed.Core.Content.IDocumentAccessStore, Zed.Core.Content.SqlDocumentAccessStore>();
        // The Admin's App Forms: fields of the apps' Basic Information forms (definition served to the apps, checked on submit).
        services.AddSingleton<Zed.Core.Forms.IAppFormStore, Zed.Core.Forms.SqlAppFormStore>();
        services.AddSingleton<Zed.Core.Forms.AppForms>();
        services.AddSingleton<Zed.Core.Forms.AppFormChecks>();
        // The Admin's ESG checklist (served to the apps by GetEsgChecklist).
        services.AddSingleton<Zed.Core.Forms.IEsgChecklistStore, Zed.Core.Forms.SqlEsgChecklistStore>();
        services.AddSingleton<Zed.Core.Forms.EsgChecklists>();
        services.AddSingleton<IHtmlTemplateRenderer, HtmlTemplateRenderer>();

        services.Configure<CcAvenueOptions>(config.GetSection(CcAvenueOptions.Section));
        services.Configure<ErpOptions>(config.GetSection(ErpOptions.Section));
        services.AddHttpClient<IErpFinanceService, ErpFinanceService>(c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<BackgroundWorkQueue>();
        services.AddSingleton<IBackgroundWork>(sp => sp.GetRequiredService<BackgroundWorkQueue>());
        services.AddHostedService(sp => sp.GetRequiredService<BackgroundWorkQueue>());

        // Single server: in memory. Several servers: Cache:SqlServerTable.
        services.AddZedDistributedCache(config, defaultDatabase);
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [DatabaseHealthCheck.Tag]);
        // 2026-12-19 (security audit I-05): HSTS max-age and subdomains from Security:Hsts* (SecurityHeaders).
        services.AddZedSecurityHeaders(config);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // 10 a minute: per address for sign-in and the other anonymous endpoints (together), per user and endpoint once
            // signed in (SensitivePartition).
            o.AddPolicy(RateLimitPolicies.Sensitive, ctx => RateLimitPartition.GetFixedWindowLimiter(
                SensitivePartition(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PasswordReset, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(15) }));
            o.AddPolicy(RateLimitPolicies.Captcha, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PaymentCallback, ctx => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "PaymentCallback", 30), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PublicCounters, ctx => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "PublicCounters", 60), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PublicIncentives, ctx => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "PublicIncentives", 120), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PublicIncentiveCheck, ctx => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "PublicIncentiveCheck", 10), Window = TimeSpan.FromMinutes(1) }));
            // 2026-12-04 (security review): the consultant app's face checks and uploads, per app user (MobileUserPartition).
            o.AddPolicy(RateLimitPolicies.MobileFaceCheck, ctx => RateLimitPartition.GetFixedWindowLimiter(
                MobileUserPartition(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "MobileFaceCheck", 20), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.MobileSiteTour, ctx => RateLimitPartition.GetFixedWindowLimiter(
                MobileUserPartition(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "MobileSiteTour", 60), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.MobileOwnerVideo, ctx => RateLimitPartition.GetFixedWindowLimiter(
                MobileUserPartition(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "MobileOwnerVideo", 5), Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy(RateLimitPolicies.PublicCertifiedList, ctx => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MobileLimit(config, "PublicCertifiedList", 120), Window = TimeSpan.FromMinutes(1) }));
        });

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Loopback (IIS on the same server) is always trusted; a load balancer elsewhere only when listed, so its
            // X-Forwarded-For gives the rate limits and logs the client's address instead of the balancer's.
            foreach (var entry in TrustedProxies(config))
            {
                if (System.Net.IPAddress.TryParse(entry, out var address)) o.KnownProxies.Add(address);
                else if (System.Net.IPNetwork.TryParse(entry, out var network)) o.KnownIPNetworks.Add(network);
                else throw new InvalidOperationException($"{TrustedProxiesSetting}: '{entry}' is not an IP address or network (e.g. 10.0.0.5 or 10.0.0.0/24).");
            }
        });
        return services;
    }

    /// <summary>Addresses or networks (CIDR) of the proxies in front of the hosts, as a list or one comma-separated value.</summary>
    public const string TrustedProxiesSetting = "Security:TrustedProxies";

    public static IReadOnlyList<string> TrustedProxies(IConfiguration config)
    {
        var section = config.GetSection(TrustedProxiesSetting);
        var values = section.Value is { } single ? new[] { single } : section.GetChildren().Select(c => c.Value).OfType<string>();
        return values.SelectMany(v => v.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
    }

    public static WebApplication UseZedPlatform(this WebApplication app)
    {
        app.UseForwardedHeaders();
        // 2026-12-19 (security audit M-09): nosniff, framing, referrer, permissions and the pages' Content-Security-Policy.
        app.UseZedSecurityHeaders();
        // An https public address: every cookie is Secure, also over plain http behind a TLS-ending balancer.
        if (ZedAuthenticationExtensions.HttpsOnly(app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PortalOptions>>().Value))
            app.UseCookiePolicy(new CookiePolicyOptions { Secure = CookieSecurePolicy.Always });
        app.UseZedEnvironmentLabel();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (app.Environment.IsDevelopment()) app.MapOpenApi();
        else app.UseHsts();

        app.UseDefaultFiles();
        // 2026-11-15: Admin → Branding: the e-mails' logo address answers with the saved e-mail logo.
        Zed.Core.Maintenance.Branding.UseZedBrandedEmailLogo(app);
        app.UseStaticFiles(SpaFiles);
        app.UseAuthentication();
        app.UseRateLimiter();   // after the authentication: the Sensitive limit is per signed-in user (SensitivePartition)
        app.UseZedLogUser();
        app.UseAuthorization();
        app.UseXsrfCookie();

        app.MapControllers();
        app.MapZedHealthChecks("/api/health");
        app.MapZedCspReports();
        // Unknown API routes are 404s; any other path is an Angular client-side route.
        app.MapFallback("/api/{**rest}", () => Results.NotFound());
        app.MapFallbackToFile("index.html", SpaFiles);
        return app;
    }

    /// <summary>
    /// 2026-12-01 (zedv3, assessor: "View MSME profile ... is not working"): index.html, which names the build's script files,
    /// is revalidated on every load ("no-cache"); without a Cache-Control header a browser could keep an old copy after a
    /// deployment and keep asking for script files that no longer exist (the hashed script files themselves keep the default).
    /// 2026-12-12: mis.css too, the MIS pages' stylesheet, which keeps its name from build to build (it is not hashed).
    /// </summary>
    public static readonly StaticFileOptions SpaFiles = new()
    {
        OnPrepareResponse = ctx =>
        {
            if (string.Equals(ctx.File.Name, "index.html", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ctx.File.Name, "mis.css", StringComparison.OrdinalIgnoreCase))
                ctx.Context.Response.Headers.CacheControl = "no-cache";
        },
    };

    /// <summary>
    /// 2026-11-21: the signed-in user on every log entry of the request ("ZEDV4AD01 (Admin)"; a sub-user as "owner / sub-user"),
    /// for Admin → Server Logs.
    /// </summary>
    public static IApplicationBuilder UseZedLogUser(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var user = Zed.Core.Security.ZedUser.FromPrincipal(ctx.User);
        if (user is null) { await next(); return; }
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Zed.Request");
        var who = user.IsSubUser && !string.IsNullOrEmpty(user.ActingUserId) ? $"{user.UserId} / {user.ActingUserId}" : user.UserId;
        var text = $"{who} ({user.RoleId})";
        // 2026-12-10: also on the request's activity, for the error the exception handler logs after this scope has ended
        // (Zed.Core.Logging reads it when no scope names the user; such entries showed no user in Admin → Server Logs).
        System.Diagnostics.Activity.Current?.SetTag(Zed.Core.Logging.FileLog.UserTag, text);
        using (logger.BeginScope(new Dictionary<string, object?> { ["ZedUser"] = text }))
            await next();
    });

    /// <summary>
    /// In the Staging environment, and wherever <c>Portal:EnvironmentLabel</c> is set: every response says
    /// <c>X-Robots-Tag: noindex, nofollow</c> and <c>/robots.txt</c> disallows everything, so search engines keep the
    /// test site out of their index (MSMEs must not find it and register there). The label is not shown anywhere (no banner, title or
    /// mail prefix) is optional: a staging site may run without one. Elsewhere nothing changes.
    /// </summary>
    public static IApplicationBuilder UseZedEnvironmentLabel(this IApplicationBuilder app)
    {
        var label = app.ApplicationServices.GetRequiredService<IConfiguration>()["Portal:EnvironmentLabel"];
        if (string.IsNullOrWhiteSpace(label) && !app.ApplicationServices.GetRequiredService<IHostEnvironment>().IsStaging()) return app;
        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
                return Task.CompletedTask;
            });
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && context.Request.Path.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("User-agent: *\nDisallow: /\n");
                return;
            }
            await next();
        });
    }

    /// <summary>
    /// <c>{path}</c>: liveness, the process answers (no checks run). <c>{path}/ready</c>: the database answers too.
    /// Both reply with the status word only.
    /// </summary>
    public static IEndpointRouteBuilder MapZedHealthChecks(this IEndpointRouteBuilder app, string path)
    {
        app.MapHealthChecks(path, new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks(path + "/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains(DatabaseHealthCheck.Tag) });
        return app;
    }
}
