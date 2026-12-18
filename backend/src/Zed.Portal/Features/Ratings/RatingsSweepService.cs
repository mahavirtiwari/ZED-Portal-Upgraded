namespace Zed.Portal.Features.Ratings;

/// <summary>
/// On the main portal: works out the current month's ratings (provisional) five minutes after start, then every six hours
/// (Ratings:SweepMinutes, default 360; 0 = off). On the 1st and 2nd of a month it also works out the month just over while it is
/// still open, so its last days count before Zed.Jobs freezes it (SP_V4_RATINGS_FREEZE, 2nd of the month at 02:00). From the 3rd it
/// runs the same procedure itself, so the months are frozen even while the Zed.Jobs entry is not enabled.
/// </summary>
public sealed class RatingsSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<RatingsSweepService> log) : BackgroundService
{
    public const string FreezeProcedure = "SP_V4_RATINGS_FREEZE";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("Ratings:SweepMinutes", 360);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 5)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Ratings sweep", stoppingToken))
                    {
                        var engine = scope.ServiceProvider.GetRequiredService<RatingEngine>();
                        var now = DateTime.Now;
                        if (now.Day <= 2) await engine.ComputeAsync(RatingMath.MonthOf(now).AddMonths(-1), stoppingToken);
                        // From the 3rd, the months before this one are frozen even when the Zed.Jobs entry is not enabled (the same
                        // procedure; a month already frozen is left as it is).
                        else await scope.ServiceProvider.GetRequiredService<Zed.Core.Data.ISqlExecutor>().ExecuteProcAsync(FreezeProcedure, null, stoppingToken);
                        await engine.ComputeAsync(RatingMath.MonthOf(now), stoppingToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Ratings sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
