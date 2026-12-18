using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zed.Core.Http;

namespace Zed.Core.Maintenance;

/// <summary>
/// 2026-12-18 (settings review, maintenance): the background sweeps of a portal (acceptance lapses, partial rejection, scheme,
/// feedback, ratings, overdue mail, ...) skip their run while that portal is down (Admin → Settings → Maintenance), as its
/// pages and APIs do; the next run after the window does the work. Zed.Jobs does the same per database (ProcedureJobWorker).
/// An unreadable state counts as up, as for the requests (<see cref="MaintenanceFilter"/>).
/// </summary>
public static class SweepMaintenance
{
    /// <summary>True when the portal of this host is down now (the sweep then skips this run).</summary>
    public static async Task<bool> PausedAsync(IServiceProvider services, ILogger log, string sweep, CancellationToken ct)
    {
        var target = MaintenanceTargets.Of(services.GetService<PortalHost>()?.System ?? PortalSystem.Main);
        if (services.GetService<MaintenanceState>() is not { } state || !await IsDownAsync(state, target, log, ct)) return false;
        log.LogInformation("{Sweep} skipped: the {Target} portal is under maintenance", sweep, target);
        return true;
    }

    public static async Task<bool> IsDownAsync(MaintenanceState state, string target, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await state.GetAsync(target, ct)).IsDownAt(DateTime.Now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Maintenance state unreadable; {Target} treated as up", target);
            return false;
        }
    }
}
