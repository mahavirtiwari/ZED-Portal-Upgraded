using Microsoft.Data.SqlClient;
using Zed.Core.Maintenance;

namespace Zed.Jobs;

/// <summary>
/// 2026-12-18 (settings review, maintenance): the Admin's maintenance switches (main database, dbo.V4Settings
/// <c>Maintenance.*</c>) as Zed.Jobs reads them: the Main connection string, kept for 30 seconds; an error = nothing is down.
/// </summary>
public sealed class JobsMainSettings(IConfiguration config, ILogger<JobsMainSettings> log) : IMainSettings
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private volatile Cached? cached;

    private sealed record Cached(IReadOnlyDictionary<string, string> Values, DateTime Until);

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        if (cached is not { } c || c.Until <= DateTime.UtcNow) cached = c = new Cached(await LoadAsync(ct), DateTime.UtcNow + Lifetime);
        return c.Values.TryGetValue(key, out var v) ? v : null;
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadAsync(CancellationToken ct)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (config.GetConnectionString("Main") is not { Length: > 0 } cs) return values;
        try
        {
            await using var conn = new SqlConnection(cs);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT SettingKey, SettingValue FROM dbo.V4Settings WHERE SettingKey LIKE 'Maintenance.%';";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) values[r.GetString(0)] = r.IsDBNull(1) ? "" : r.GetString(1);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            log.LogWarning(ex, "Could not read the maintenance switches; the jobs run as usual");
        }
        return values;
    }
}

/// <summary>
/// A job that writes to a portal's database waits while that portal is down (Admin → Settings → Maintenance): it is not marked
/// started, so it runs once the portal is up again. The weekly index maintenance is not held back.
/// </summary>
public sealed class JobsMaintenance(MaintenanceState state, ILogger<JobsMaintenance> log)
{
    private readonly HashSet<string> waiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The portal of a connection string name (Main, Consultancy, Surveillance); null for any other.</summary>
    public static string? TargetOf(string? database) => database?.Trim().ToUpperInvariant() switch
    {
        "MAIN" => MaintenanceTargets.Main,
        "CONSULTANCY" => MaintenanceTargets.Consultancy,
        "SURVEILLANCE" => MaintenanceTargets.Surveillance,
        _ => null,
    };

    public static IEnumerable<string> DatabasesOf(JobDefinition job) =>
        new[] { job.Database }.Concat(job.Steps.Select(s => string.IsNullOrWhiteSpace(s.Database) ? job.Database : s.Database!))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the job must wait now (logged once per wait).</summary>
    public async Task<bool> WaitsAsync(string jobName, IEnumerable<string> databases, CancellationToken ct)
    {
        if (jobName == IndexMaintenanceOptions.JobName) return false;
        foreach (var target in databases.Select(TargetOf).OfType<string>().Distinct())
        {
            if (!await SweepMaintenance.IsDownAsync(state, target, log, ct)) continue;
            if (waiting.Add(jobName)) log.LogInformation("Job {Job} waits: the {Target} portal is under maintenance", jobName, target);
            return true;
        }
        if (waiting.Remove(jobName)) log.LogInformation("Job {Job}: maintenance over, it runs now", jobName);
        return false;
    }
}
