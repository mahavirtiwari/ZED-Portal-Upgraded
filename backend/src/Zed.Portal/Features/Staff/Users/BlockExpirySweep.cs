using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-10 (block durations, migration 0157): dbo.Users.BlockedUntil of a blocked login (and of its copy in ZED_SURVEILLANCE on
/// main, which SP_BLOCK_UNBLOCK_USER blocks too), and the lists' "Blocked until …" dates. NULL = lifetime.
/// </summary>
public static class StaffBlockStore
{
    internal const string SetSql =
        "IF COL_LENGTH('dbo.Users', 'BlockedUntil') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.Users SET BlockedUntil = @Until WHERE UserId = @UserId;', N'@UserId varchar(50), @Until datetime', @UserId = @UserId, @Until = @Until;";

    internal const string SetSurveillanceCopySql =
        "IF EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.Users') AND name = 'BlockedUntil') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'UPDATE dbo.Users SET BlockedUntil = @Until WHERE UserId = @UserId;', " +
        "N'@UserId varchar(50), @Until datetime', @UserId = @UserId, @Until = @Until;";

    /// <summary>The blocked logins with an end (the others are blocked for life).</summary>
    internal const string UntilSql = "SELECT UserId, MAX(BlockedUntil) AS BlockedUntil FROM dbo.Users WHERE ISNULL(IsActive, 0) = 0 AND BlockedUntil IS NOT NULL GROUP BY UserId;";

    public sealed class UntilRow
    {
        public string? UserId { get; init; }
        public DateTime? BlockedUntil { get; init; }
    }

    /// <summary>
    /// Keeps the block's end (<paramref name="period"/> null = an unblock: cleared). <paramref name="surveillanceCopy"/>: on main, the
    /// copy in ZED_SURVEILLANCE too (the logins SP_BLOCK_UNBLOCK_USER blocks there). A failure is a warning: the block stands, for life.
    /// </summary>
    public static async Task SetAsync(ISqlExecutor db, PortalHost host, string userId, BlockPeriod? period, bool surveillanceCopy, ILogger log, CancellationToken ct)
    {
        var args = new { UserId = userId.Trim(), Until = period?.Until };
        try
        {
            await db.ExecuteSqlAsync(SetSql, args, ct);
            if (surveillanceCopy && host.System == PortalSystem.Main) await db.ExecuteSqlAsync(SetSurveillanceCopySql, args, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The block end of {UserId} was not saved (is migration 0157 applied?)", userId);
        }
    }

    /// <summary>User ID → the end of its block, for the blocked logins that have one (empty before migration 0157).</summary>
    public static async Task<Dictionary<string, DateTime>> UntilAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<UntilRow>(UntilSql, null, ct)).Where(r => r.UserId is not null && r.BlockedUntil is not null)
                .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().BlockedUntil!.Value, StringComparer.OrdinalIgnoreCase);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Block ends not read");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The end of <paramref name="userId"/>'s block in <paramref name="map"/>, or null (not blocked, or for life).</summary>
    public static DateTime? Of(Dictionary<string, DateTime> map, string? userId) =>
        userId is not null && map.TryGetValue(userId.Trim(), out var u) ? u : null;
}

/// <summary>
/// 2026-12-10: unblocks the logins whose block has ended (<see cref="BlockExpiry.LiftAsync"/>) and sends each the unblock mail of a
/// manual unblock (<see cref="StaffAccountUnblockedEmail"/>, reason "Unblocked automatically (block period ended)"), also for the
/// unblocks an app sign-in made (the mobile host has no mail templates: it leaves its history entry 'auto-mail'). Each pending entry
/// is claimed before its mail, so two portal servers never mail twice.
/// </summary>
public sealed class BlockExpirySweep(
    ISqlExecutor db, PortalHost host, IEmailSender email, IHtmlTemplateRenderer templates, IOptions<PortalOptions> portal,
    EmailAddresses addresses, ILogger<BlockExpirySweep> log)
{
    internal const string ClaimSql =
        "UPDATE dbo.UserBlockHistory SET BlockPeriod = 'auto' OUTPUT inserted.UserId " +
        "WHERE Action = 'Unblocked' AND BlockPeriod = 'auto-mail' AND (@UserId IS NULL OR UserId = @UserId);";

    internal const string UserSql = "SELECT TOP (1) UserName, Email FROM dbo.Users WHERE UserId = @UserId ORDER BY IsActive DESC;";

    private sealed class UserRow
    {
        public string? UserName { get; init; }
        public string? Email { get; init; }
    }

    /// <summary>Lifts the ended blocks (all, or the one <paramref name="userId"/> at its sign-in) and mails the pending unblocks.</summary>
    public async Task<int> RunAsync(string? userId, CancellationToken ct)
    {
        var lifted = await BlockExpiry.LiftAsync(db, host.System, userId, log, ct);
        var mail = new StaffUserMail(email, templates, portal, addresses, log);
        // 2026-12-21 (option B): the agencies' timed sector stops that have ended (AgencySectorStops), each mailed.
        await AgencySectorStops.LiftEndedAsync(db, host, mail, userId, log, ct);
        IReadOnlyList<string> pending;
        try
        {
            pending = await db.QuerySqlAsync<string>(ClaimSql, new { UserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim() }, ct);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return lifted.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A sign-in never fails on the sweep: the mails go with the next run.
            log.LogWarning(ex, "Pending unblock mails not read");
            return lifted.Count;
        }
        foreach (var id in pending.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var user = (await db.QuerySqlAsync<UserRow>(UserSql, new { UserId = id }, ct)).FirstOrDefault();
                if (!StaffUserRules.IsEmail(user?.Email)) continue;
                await mail.SendAsync<StaffAccountUnblockedEmail>(user!.Email!, "“MSME Sustainable (ZED) Certification” - Account Unblocked - " + id.Trim(), new()
                {
                    [nameof(StaffAccountUnblockedEmail.UserName)] = string.IsNullOrWhiteSpace(user.UserName) ? id.Trim() : user.UserName,
                    [nameof(StaffAccountUnblockedEmail.UserId)] = id.Trim(),
                    [nameof(StaffAccountUnblockedEmail.LoginUrl)] = mail.LoginUrl,
                    [nameof(StaffAccountUnblockedEmail.Consultancy)] = host.IsConsultancy(),
                    [nameof(StaffAccountUnblockedEmail.Reason)] = BlockExpiry.AutoReason,
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Unblock mail of {UserId} not sent", id);
            }
        }
        return lifted.Count;
    }
}

/// <summary>
/// 2026-12-10: <see cref="BlockExpirySweep"/> one minute after start, then every 10 minutes (BlockExpiry:SweepMinutes; 0 = off), on
/// each portal for its own database. It runs in the portal, as the agency acceptance and feedback sweeps, rather than in Zed.Jobs
/// (which runs stored procedures only): the unblock mail is the portal's Email Templates mail. A login is also unblocked at its
/// sign-in (web and apps) the moment its block ends, so the sweep only keeps the lists and mails up to date.
/// </summary>
public sealed class BlockExpirySweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<BlockExpirySweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("BlockExpiry:SweepMinutes", 10);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Block expiry sweep", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<BlockExpirySweep>().RunAsync(null, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Block expiry sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
