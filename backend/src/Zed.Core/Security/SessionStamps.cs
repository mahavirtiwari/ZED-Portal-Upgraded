using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Core.Security;

/// <summary>
/// Server-side end of sessions (audit M12): <c>Users.SessionStamp</c> (migration 0040, a column of the legacy table in each
/// of the three databases). Sign-in copies the user's stamp into the cookie (<see cref="ZedClaims.SessionStamp"/>);
/// <see cref="SessionStampValidator"/> compares it on every request and ends the session when it differs. Wherever a
/// user's access changes (password, block, role or sub-roles, deactivation) the portal calls <see cref="BumpAsync"/> or
/// <see cref="EndSessionsAsync"/>, which set a new value: every session of that user ends at its next request on this server
/// (2026-12-24, Master Admin audit: a blocked login worked on for up to a minute; <see cref="Version"/>), and on the other portals and
/// servers within <see cref="SessionStampValidator.DefaultCacheLifetime"/>.
/// <para>
/// NULL (never changed) and a missing row read as "". Until 0040 is deployed the column does not exist: the statements
/// check for it, so reads give "" and bumps do nothing, without an error (deploy order).
/// </para>
/// </summary>
public static class SessionStamps
{
    private static readonly ConcurrentDictionary<string, long> Changes = new(StringComparer.OrdinalIgnoreCase);
    private static long everyone;

    /// <summary>
    /// 2026-12-24: grows whenever this process changes the user's stamp (or many users' at once): a stamp kept in memory from before the
    /// change is not used any more. Read it before the database, so a change made meanwhile is not missed.
    /// </summary>
    public static (long User, long Everyone) Version(string userId) =>
        (Changes.GetValueOrDefault(userId.Trim()), Interlocked.Read(ref everyone));

    private static void Changed(string userId) => Changes.AddOrUpdate(userId.Trim(), 1, (_, n) => n + 1);

    private static void ChangedMany() => Interlocked.Increment(ref everyone);

    /// <summary>One user's stamp (parameter <c>@UserId</c>): always one row, NULL when there is none or before 0040.</summary>
    public const string SelectSql =
        "DECLARE @Stamp varchar(36); " +
        "IF COL_LENGTH('dbo.Users', 'SessionStamp') IS NOT NULL " +
        "EXEC sp_executesql N'SELECT TOP (1) @Stamp = CONVERT(varchar(36), SessionStamp) FROM dbo.Users WHERE UserId = @UserId " +
        "ORDER BY CASE WHEN IsActive = 1 THEN 0 ELSE 1 END, Id DESC;', " +
        "N'@UserId varchar(50), @Stamp varchar(36) OUTPUT', @UserId = @UserId, @Stamp = @Stamp OUTPUT; " +
        "SELECT @Stamp AS SessionStamp;";

    /// <summary>A new stamp for every row of <c>@UserId</c> (one value: a UserId can appear more than once in Users).</summary>
    public const string BumpSql =
        "DECLARE @Stamp uniqueidentifier = NEWID(); " +
        "IF COL_LENGTH('dbo.Users', 'SessionStamp') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.Users SET SessionStamp = @Stamp WHERE UserId = @UserId;', " +
        "N'@UserId varchar(50), @Stamp uniqueidentifier', @UserId = @UserId, @Stamp = @Stamp;";

    /// <summary>
    /// A new stamp for the assessors (and Consultancy technical experts) an agency created: main's and ZED_CONSULTANT's
    /// SP_UPDATE_USER copy the agency's verification types (their sub-roles) to them.
    /// </summary>
    public const string BumpAssessorsSql =
        "DECLARE @Stamp uniqueidentifier = NEWID(); " +
        "IF COL_LENGTH('dbo.Users', 'SessionStamp') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.Users SET SessionStamp = @Stamp WHERE CreatedBy = @UserId AND RoleId IN (3, 33);', " +
        "N'@UserId varchar(50), @Stamp uniqueidentifier', @UserId = @UserId, @Stamp = @Stamp;";

    /// <summary>
    /// Main host: the same for the account's copy in ZED_SURVEILLANCE. Main's procedures write the agencies' and assessors'
    /// rows there too (SP_INSERT_USER / SP_UPDATE_USER / SP_BLOCK_UNBLOCK_USER) and, after the switch to hashed passwords,
    /// the Surveillance portal signs them in with main's password (PasswordStore).
    /// </summary>
    public const string BumpSurveillanceCopySql =
        "DECLARE @Stamp uniqueidentifier = NEWID(); " +
        "IF EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.Users') AND name = 'SessionStamp') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'UPDATE dbo.Users SET SessionStamp = @Stamp WHERE UserId = @UserId;', " +
        "N'@UserId varchar(50), @Stamp uniqueidentifier', @UserId = @UserId, @Stamp = @Stamp;";

    /// <summary>Main host: <see cref="BumpAssessorsSql"/> for the copies in ZED_SURVEILLANCE.</summary>
    public const string BumpSurveillanceAssessorsSql =
        "DECLARE @Stamp uniqueidentifier = NEWID(); " +
        "IF EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.Users') AND name = 'SessionStamp') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'UPDATE dbo.Users SET SessionStamp = @Stamp WHERE CreatedBy = @UserId AND RoleId = 3;', " +
        "N'@UserId varchar(50), @Stamp uniqueidentifier', @UserId = @UserId, @Stamp = @Stamp;";

    /// <summary>
    /// 2026-12-18 (settings review): a new stamp for every login of the given roles (<c>{0}</c>: the role numbers, written in by
    /// <see cref="EndRoleSessionsAsync"/> from ints only).
    /// </summary>
    public const string BumpRolesSql =
        "IF COL_LENGTH('dbo.Users', 'SessionStamp') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.Users SET SessionStamp = NEWID() WHERE RoleId IN ({0});';";

    /// <summary>
    /// Ends the web sessions of every login of <paramref name="roles"/> in <paramref name="db"/> (a portal-wide access change, such as
    /// the Admin's dashboard ticks per login type). Never throws for a database error (the change is saved): logged.
    /// </summary>
    public static async Task EndRoleSessionsAsync(ISqlExecutor db, IReadOnlyCollection<int> roles, ILogger log, CancellationToken ct)
    {
        if (roles.Count == 0) return;
        try
        {
            await db.ExecuteSqlAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, BumpRolesSql,
                string.Join(", ", roles.Distinct().Order())), null, ct);
            ChangedMany();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The sessions of roles {Roles} could not be ended (session stamps not changed)", string.Join(",", roles));
        }
    }

    /// <summary>The user's stamp in <paramref name="db"/>: "" when NULL, without a row, or before migration 0040.</summary>
    public static async Task<string> ReadAsync(ISqlExecutor db, string userId, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<string?>(SelectSql, new { UserId = userId }, ct);
            return rows.FirstOrDefault()?.Trim() ?? "";
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            // Invalid column / object name: the column (or the table, in a test database) is not there yet.
            return "";
        }
    }

    /// <summary>Sets a new stamp (NEWID()) for <paramref name="userId"/> in <paramref name="db"/>; nothing before migration 0040.</summary>
    public static async Task BumpAsync(ISqlExecutor db, string userId, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(BumpSql, new { UserId = userId }, ct);
        Changed(userId);
    }

    /// <summary>
    /// Ends every web session of <paramref name="userId"/> on the portal of <paramref name="system"/> (its host database
    /// <paramref name="db"/>); on main also on the Surveillance portal (<see cref="BumpSurveillanceCopySql"/>). With
    /// <paramref name="withAssessors"/> also those of the assessors the agency created (their sub-roles follow the
    /// agency's). Never throws for a database error: the change it follows is already saved, so a failure is logged.
    /// </summary>
    public static async Task EndSessionsAsync(ISqlExecutor db, PortalSystem system, string userId, ILogger log, CancellationToken ct,
        bool withAssessors = false)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        try
        {
            await BumpAsync(db, userId, ct);
            if (withAssessors)
            {
                await db.ExecuteSqlAsync(BumpAssessorsSql, new { UserId = userId }, ct);
                ChangedMany();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "The sessions of {UserId} could not be ended (session stamp not changed)", userId);
            return;
        }
        if (system != PortalSystem.Main) return;
        try
        {
            await db.ExecuteSqlAsync(BumpSurveillanceCopySql, new { UserId = userId }, ct);
            if (withAssessors) await db.ExecuteSqlAsync(BumpSurveillanceAssessorsSql, new { UserId = userId }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The Surveillance portal's sessions of {UserId} could not be ended (ZED_SURVEILLANCE not reachable from main)", userId);
        }
    }
}

/// <summary>
/// Checks the cookie's <see cref="ZedClaims.SessionStamp"/> against <see cref="SessionStamps"/> on every request
/// (<c>CookieAuthenticationEvents.OnValidatePrincipal</c>); a session whose stamp differs is rejected and signed out, so
/// the API answers 401. The database's value is kept for <see cref="DefaultCacheLifetime"/> per user
/// (<c>Security:SessionStampCacheSeconds</c>, 0 = no cache), dropped at once when this process changes it
/// (<see cref="SessionStamps.Version"/>), and read again before a session is refused.
/// <para>
/// The Admin's sessions on the Consultancy and Surveillance portals come from the main portal's hand-over
/// (<see cref="ZedClaims.SessionStampSource"/> = <see cref="MainSource"/>): their stamp is main's, read through the
/// read-only connection to the main database (ConnectionStrings:Main, or a keyed "Main" executor). Everyone else's is
/// in the host's own database (a sub-user's is its owner's: <see cref="ZedClaims.UserId"/>).
/// </para>
/// </summary>
public sealed class SessionStampValidator
{
    public const string CacheSetting = "Security:SessionStampCacheSeconds";
    /// <summary>2026-12-24: 5 seconds (it was 60): how long a login blocked on another portal or server can still work here.</summary>
    public static readonly TimeSpan DefaultCacheLifetime = TimeSpan.FromSeconds(5);

    /// <summary>Value of <see cref="ZedClaims.SessionStampSource"/> for a session handed over from the main portal.</summary>
    public const string MainSource = "Main";

    private readonly IServiceProvider services;
    private readonly IMemoryCache cache;
    private readonly ILogger<SessionStampValidator> log;
    private readonly TimeSpan lifetime;
    /// <summary>Security:SessionAbsoluteHours; zero = no limit.</summary>
    private readonly TimeSpan absolute;
    private readonly PortalSystem system;
    private ISqlExecutor? mainConnection;

    public SessionStampValidator(IServiceProvider services, IMemoryCache cache, IConfiguration config, ILogger<SessionStampValidator> log)
    {
        this.services = services;
        this.cache = cache;
        this.log = log;
        lifetime = int.TryParse(config[CacheSetting], out var seconds) && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : DefaultCacheLifetime;
        absolute = SessionRevocations.AbsoluteLifetime(config);
        system = services.GetService<PortalHost>()?.System ?? PortalSystem.Main;
    }

    /// <summary>
    /// At sign-in: adds the user's current stamp (and, for a hand-over, its source) to <paramref name="principal"/>.
    /// <paramref name="onMain"/>: the stamp is main's (the Admin signed in from the main portal).
    /// </summary>
    public async Task StampAsync(ClaimsPrincipal principal, string userId, bool onMain, CancellationToken ct)
    {
        if (principal.Identity is not ClaimsIdentity identity || string.IsNullOrEmpty(userId)) return;
        onMain = onMain && system != PortalSystem.Main;
        var version = SessionStamps.Version(userId);
        var stamp = Database(onMain) is { } db ? await SessionStamps.ReadAsync(db, userId, ct) : "";
        Remember(onMain, userId, stamp, version);
        if (stamp.Length > 0) identity.AddClaim(new Claim(ZedClaims.SessionStamp, stamp));
        if (onMain) identity.AddClaim(new Claim(ZedClaims.SessionStampSource, MainSource));
    }

    /// <summary>
    /// OnValidatePrincipal: keeps the session while its stamp is the database's, else rejects it and signs out. 2026-12-19 (security
    /// audit L-04): also ends a sign-in older than Security:SessionAbsoluteHours, or one ended by its logout (<see cref="SessionRevocations"/>).
    /// </summary>
    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var userId = principal?.FindFirst(ZedClaims.UserId)?.Value;
        if (principal is null || string.IsNullOrEmpty(userId)) return;
        if (SessionRevocations.TooOld(principal, absolute, DateTimeOffset.UtcNow))
        {
            log.LogInformation("Session of {UserId} ended: signed in more than {Hours} hours ago", userId, absolute.TotalHours);
            await RejectAsync(context);
            return;
        }
        if (principal.FindFirst(ZedClaims.SessionId)?.Value is { Length: > 0 } sid
            && services.GetService<SessionRevocations>() is { } revocations
            && await revocations.IsRevokedAsync(sid, context.HttpContext.RequestAborted))
        {
            log.LogInformation("Session of {UserId} ended: signed out", userId);
            await RejectAsync(context);
            return;
        }
        var claimed = principal.FindFirst(ZedClaims.SessionStamp)?.Value ?? "";
        var onMain = system != PortalSystem.Main && principal.FindFirst(ZedClaims.SessionStampSource)?.Value == MainSource;
        var version = SessionStamps.Version(userId);
        if (lifetime > TimeSpan.Zero && cache.TryGetValue(Key(onMain, userId), out Kept? kept) && kept is not null && kept.Version == version
            && Same(kept.Stamp, claimed)) return;

        string current;
        try
        {
            if (Database(onMain) is not { } db)
            {
                log.LogWarning("Session of {UserId} ended: its stamp is on the main database, which this portal cannot read", userId);
                await RejectAsync(context);
                return;
            }
            current = await SessionStamps.ReadAsync(db, userId, context.HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The database is not answering: the request fails anyway at its first query; the session is not ended for it.
            log.LogWarning(ex, "Session stamp of {UserId} could not be read; the session is kept", userId);
            return;
        }
        Remember(onMain, userId, current, version);
        if (Same(current, claimed)) return;

        log.LogInformation("Session of {UserId} ended: the account's access changed since sign-in", userId);
        await RejectAsync(context);
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private sealed record Kept(string Stamp, (long User, long Everyone) Version);

    private void Remember(bool onMain, string userId, string stamp, (long, long) version)
    {
        if (lifetime > TimeSpan.Zero) cache.Set(Key(onMain, userId), new Kept(stamp, version), lifetime);
    }

    private static string Key(bool onMain, string userId) => "session-stamp:" + (onMain ? "main:" : "own:") + userId.Trim().ToUpperInvariant();

    private static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>The host's database, or for <paramref name="onMain"/> the read-only main connection (null when not configured).</summary>
    private ISqlExecutor? Database(bool onMain)
    {
        if (!onMain) return services.GetRequiredService<ISqlExecutor>();
        if (mainConnection is not null) return mainConnection;
        var name = new PortalHost(PortalSystem.Main).Database;
        if (services.GetKeyedService<ISqlExecutor>(name) is { } keyed) return mainConnection = keyed;
        if (services.GetRequiredService<IConfiguration>().GetConnectionString(name) is not { Length: > 0 } cs) return null;
        // Read intent, as the hand-over's Accept: only the SELECT of SessionStamps runs there.
        return mainConnection = new SqlExecutor(new SqlConnectionStringBuilder(cs) { ApplicationIntent = ApplicationIntent.ReadOnly }.ConnectionString);
    }
}

/// <summary>
/// 2026-12-19 (security audit L-04): sign-ins ended on the server. Logout puts the cookie's <see cref="ZedClaims.SessionId"/> in the
/// distributed cache (in memory on one server, Cache:SqlServerTable for several) until the cookie could have expired anyway
/// (<see cref="IdleLifetime"/> after its last use, plus a margin); every request of that cookie is then refused. Each server keeps
/// the answer for a session for Security:SessionStampCacheSeconds (default 60): a logout on one server ends the
/// session there at once and on the others within that time. A cache that cannot be read keeps the session (logged).
/// </summary>
public sealed class SessionRevocations(IServiceProvider services, IMemoryCache memory, IConfiguration config, ILogger<SessionRevocations> log)
{
    public const string AbsoluteHoursSetting = "Security:SessionAbsoluteHours";
    public const int DefaultAbsoluteHours = 12;
    /// <summary>
    /// The sign-in cookie's sliding lifetime (AddZedAuthentication). 2027-01-02 (the user on rule 104: "keep the idle time 30 minutes
    /// throughout the module"): 30 minutes on all three portals (it was 120); the pages' idle-session.ts has the same time.
    /// </summary>
    public static readonly TimeSpan IdleLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Keep = IdleLifetime + TimeSpan.FromMinutes(15);

    private readonly TimeSpan check = int.TryParse(config[SessionStampValidator.CacheSetting], out var s) && s >= 0
        ? TimeSpan.FromSeconds(s) : TimeSpan.FromSeconds(60);

    /// <summary>Security:SessionAbsoluteHours (whole hours, 0 = no limit), default <see cref="DefaultAbsoluteHours"/>.</summary>
    public static TimeSpan AbsoluteLifetime(IConfiguration config) =>
        TimeSpan.FromHours(int.TryParse(config[AbsoluteHoursSetting], out var h) && h >= 0 ? h : DefaultAbsoluteHours);

    /// <summary>Whether the sign-in is older than <paramref name="absolute"/> (a cookie from before this check has no time: kept).</summary>
    public static bool TooOld(ClaimsPrincipal principal, TimeSpan absolute, DateTimeOffset now) =>
        absolute > TimeSpan.Zero
        && long.TryParse(principal.FindFirst(ZedClaims.SignedInAt)?.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var at)
        && now - DateTimeOffset.FromUnixTimeSeconds(at) > absolute;

    private static string Key(string sid) => "zed-session-revoked:" + sid;

    public async Task RevokeAsync(string sid, CancellationToken ct)
    {
        memory.Set(Key(sid), true, Keep);
        try
        {
            if (services.GetService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>() is { } cache)
                await cache.SetAsync(Key(sid), [1], new Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Keep }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Logout could not be shared with the other servers (distributed cache); it holds on this server");
        }
    }

    public async Task<bool> IsRevokedAsync(string sid, CancellationToken ct)
    {
        if (memory.TryGetValue(Key(sid), out bool known)) return known;
        var revoked = false;
        try
        {
            if (services.GetService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>() is { } cache)
                revoked = await cache.GetAsync(Key(sid), ct) is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Signed-out sessions could not be read (distributed cache); the session is kept");
            return false;
        }
        if (revoked) memory.Set(Key(sid), true, Keep);
        else if (check > TimeSpan.Zero) memory.Set(Key(sid), false, check);
        return revoked;
    }
}
