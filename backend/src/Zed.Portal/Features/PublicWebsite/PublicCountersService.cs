using Zed.Core.Data;
using Zed.Core.Maintenance;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 108; the user agreed to every hour): counts the public numbers on the main portal at every full hour from 6:00 AM to
/// 10:00 PM, and two minutes after the start when nothing was counted yet. Off with PublicCounters:Enabled = false.
/// </summary>
public sealed class PublicCountersService(IServiceScopeFactory scopes, IConfiguration config, ILogger<PublicCountersService> log) : BackgroundService
{
    public const int FirstHour = 6;
    public const int LastHour = 22;

    /// <summary>The next full hour from 6:00 to 22:00 after <paramref name="now"/>.</summary>
    public static DateTime Next(DateTime now)
    {
        var next = now.Date.AddHours(now.Hour + 1);
        if (next.Date > now.Date || next.Hour > LastHour) return now.Date.AddDays(1).AddHours(FirstHour);
        return next.Hour < FirstHour ? now.Date.AddHours(FirstHour) : next;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("PublicCounters:Enabled", true)) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            await RunAsync(onlyWhenNone: true, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(Next(DateTime.Now) - DateTime.Now + TimeSpan.FromSeconds(1), stoppingToken);
                await RunAsync(onlyWhenNone: false, stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }

    private async Task RunAsync(bool onlyWhenNone, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            if (await SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Public counters", ct)) return;
            if (onlyWhenNone && await PublicCounterNumbers.ReadAsync(scope.ServiceProvider.GetRequiredService<IPortalSettings>(), ct) is not null) return;
            await scope.ServiceProvider.GetRequiredService<PublicCounterCounting>().CountAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Public counters: the count failed; the numbers counted before stay");
        }
    }
}
