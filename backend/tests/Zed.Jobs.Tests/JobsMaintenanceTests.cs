using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Maintenance;
using Zed.Jobs;

namespace Zed.Jobs.Tests;

/// <summary>2026-12-18 (settings review): a job waits while the portal of its database is down.</summary>
public sealed class JobsMaintenanceTests
{
    private sealed class Settings(Dictionary<string, string> values) : IMainSettings
    {
        public Task<string?> GetAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(values.TryGetValue(key, out var v) ? v : null);
    }

    private static JobsMaintenance With(params (string Key, string Value)[] rows) =>
        new(new MaintenanceState(new Settings(rows.ToDictionary(r => r.Key, r => r.Value))), NullLogger<JobsMaintenance>.Instance);

    [Fact]
    public async Task A_job_waits_only_while_one_of_its_databases_portals_is_down()
    {
        var down = With(("Maintenance.surveillance.Down", "true"));
        var job = new JobDefinition { Name = "Auto reject", Database = "Main", Steps = [new JobStep { Database = "Surveillance", Procedure = "P" }] };
        Assert.Equal(["Main", "Surveillance"], JobsMaintenance.DatabasesOf(job));
        Assert.True(await down.WaitsAsync(job.Name, JobsMaintenance.DatabasesOf(job), CancellationToken.None));
        Assert.False(await down.WaitsAsync("Main only", ["Main"], CancellationToken.None));
        // An app being down does not hold the jobs back.
        Assert.False(await With(("Maintenance.app-msme.Down", "true")).WaitsAsync("Main only", ["Main"], CancellationToken.None));
    }

    [Fact]
    public async Task The_index_maintenance_runs_during_the_window()
    {
        var down = With(("Maintenance.main.Down", "true"));
        Assert.False(await down.WaitsAsync(IndexMaintenanceOptions.JobName, ["Main"], CancellationToken.None));
        Assert.True(await down.WaitsAsync("Other", ["main"], CancellationToken.None));
    }
}
