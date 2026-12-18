namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-04 (agency acceptance window): on main and Surveillance, the reminders and the lapsed allotments (<see cref="AgencyAcceptance.RunAsync"/>)
/// two minutes after start, then every 30 minutes (AgencyAcceptance:SweepMinutes; 0 = off). It runs in the portal, as the scheme,
/// feedback and ratings sweeps, rather than in Zed.Jobs (which runs stored procedures only): the take-back reuses the portal's agency
/// rejection, round robin, desktop skip and allotment mails. Two portal servers may both run it: every step claims its row first.
/// </summary>
public sealed class AgencyAcceptanceSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<AgencyAcceptanceSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("AgencyAcceptance:SweepMinutes", 30);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 2)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Agency acceptance sweep", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<AgencyAcceptance>().RunAsync(DateTime.Now, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Agency acceptance sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
