using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Maintenance;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 107): keeps the list of certified units ready (migration 0322) on the main portal. Every unit is looked at every 6 hours
/// (once a day while the page is off, for the Admin's preview), in steps of 2000 (so that SQL Server never locks the whole table and nobody waits); while the page is on, the
/// certificates changed since then every 5 minutes. Off with CertifiedList:Enabled = false.
/// </summary>
public sealed class CertifiedListService(IServiceScopeFactory scopes, IConfiguration config, ILogger<CertifiedListService> log) : BackgroundService
{
    /// <summary>dbo.V4Settings: when every unit was last looked at (UTC), so that a restart does not start it again.</summary>
    public const string RefreshedKey = "CertifiedList.Refreshed";
    public const string Procedure = "SP_V4_CERTIFIED_LIST_REFRESH";
    public const int Step = 2000;

    public sealed class StepRow
    {
        public string? LastZedId { get; init; }
        public int Seen { get; init; }
        public int Changed { get; init; }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("CertifiedList:Enabled", true)) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Certified list", stoppingToken))
                        await RunAsync(scope.ServiceProvider, log, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Certified list: not brought up to date; the list stays as it was");
                }
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }

    public static async Task RunAsync(IServiceProvider services, ILogger log, CancellationToken ct)
    {
        var settings = services.GetRequiredService<IPortalSettings>();
        var db = services.GetRequiredService<ISqlExecutor>();
        var s = await CertifiedListSettings.ReadAsync(settings, ct);
        // Of several processes of the portal one works at a time; the next finds it done.
        await using var _ = await db.LockAsync("certified-list", ct);
        var last = DateTime.TryParse(await settings.GetAsync(RefreshedKey, ct), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTime.MinValue;
        var now = DateTime.UtcNow;
        if (now - last >= TimeSpan.FromHours(s.On ? 6 : 24))
        {
            await RefreshAsync(db, null, log, ct);
            await settings.SetAsync(RefreshedKey, now.ToString("O", CultureInfo.InvariantCulture), "SYSTEM", ct);
        }
        else if (s.On)
        {
            // The database's own clock (local time); a few minutes more than needed.
            await RefreshAsync(db, last.ToLocalTime().AddMinutes(-10), log, ct);
        }
        if (s.On) await services.GetRequiredService<CertifiedList>().WarmAsync(s, ct);
    }

    /// <summary>Every unit, or (<paramref name="since"/>) those whose certificate changed since then.</summary>
    public static async Task<(int Seen, int Changed)> RefreshAsync(ISqlExecutor db, DateTime? since, ILogger log, CancellationToken ct)
    {
        var (after, seen, changed) = ("", 0, 0);
        while (true)
        {
            var step = (await db.QueryProcAsync<StepRow>(Procedure, new { After = after, Units = Step, Since = since }, ct)).FirstOrDefault();
            if (step is not { Seen: > 0, LastZedId: { } next } || next == after) break;
            (after, seen, changed) = (next, seen + step.Seen, changed + step.Changed);
            if (step.Seen < Step) break;
            await Task.Delay(20, ct);
        }
        if (since is null || changed > 0) log.LogInformation("Certified list: {Seen} units looked at, {Changed} changed", seen, changed);
        return (seen, changed);
    }
}
