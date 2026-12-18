using Microsoft.Extensions.Configuration;
using Zed.Jobs;

namespace Zed.Jobs.Tests;

/// <summary>Jobs:IndexMaintenance (migration 0177): weekly, on by default, one independent step per database.</summary>
public sealed class IndexMaintenanceJobTests
{
    private static JobsOptions Bind(IConfiguration config) => config.GetSection(JobsOptions.Section).Get<JobsOptions>() ?? new JobsOptions();

    [Fact]
    public void The_shipped_settings_run_it_every_Sunday_at_05_00_in_all_three_databases()
    {
        var options = Bind(new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).Build());
        var job = Assert.Single(options.ProcedureJobs(), j => j.Name == IndexMaintenanceOptions.JobName);

        Assert.True(job.Enabled);
        Assert.Empty(JobSchedule.Validate(job));
        Assert.Equal(["Main", "Consultancy", "Surveillance"], job.Steps.Select(s => s.Database));
        Assert.All(job.Steps, s => { Assert.Equal("SP_V4_INDEX_MAINTENANCE", s.Procedure); Assert.True(s.ContinueOnFailure); });
        Assert.Equal(["Sunday"], job.DaysOfWeek);
        Assert.Equal(["05:00"], job.DailyAt);
        // The converted Agent jobs stay off in the repository, except the certificate expiry and renewal mails
        // (on since 2026-12-18: zedv3 is production).
        Assert.Equal(["AutoMail_Recertification", "Certificate_Expiry"], options.Schedules.Where(j => j.Enabled).Select(j => j.Name).Order());
        Assert.All(options.Schedules.Where(j => j.Enabled), j => Assert.Empty(JobSchedule.Validate(j)));
    }

    [Fact]
    public void A_server_settings_file_without_the_section_still_runs_it_weekly()
    {
        // Every update keeps the server's own appsettings.json, which predates this job.
        var options = Bind(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:Databases:0"] = "Main",
            ["Jobs:Databases:1"] = "Consultancy",
            ["Jobs:Databases:2"] = "Surveillance",
        }).Build());
        var job = Assert.Single(options.ProcedureJobs(), j => j.Enabled);

        Assert.Equal(IndexMaintenanceOptions.JobName, job.Name);
        Assert.Equal(3, job.Steps.Count);
        Assert.Empty(JobSchedule.Validate(job));
        // 2026-12-20 is a Sunday.
        Assert.True(JobSchedule.IsDue(job, new DateTime(2026, 12, 20, 5, 0, 10), new DateTime(2026, 12, 13, 5, 0, 4)));
        Assert.False(JobSchedule.IsDue(job, new DateTime(2026, 12, 20, 4, 59, 0), new DateTime(2026, 12, 13, 5, 0, 4)));
        Assert.False(JobSchedule.IsDue(job, new DateTime(2026, 12, 21, 5, 0, 10), new DateTime(2026, 12, 20, 5, 0, 4)));
    }

    [Fact]
    public void It_can_be_switched_off_or_moved_and_runs_only_in_the_databases_served()
    {
        var off = Bind(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:IndexMaintenance:Enabled"] = "false",
        }).Build());
        Assert.DoesNotContain(off.ProcedureJobs(), j => j.Name == IndexMaintenanceOptions.JobName);

        var moved = Bind(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jobs:IndexMaintenance:DaysOfWeek:0"] = "Saturday",
            ["Jobs:IndexMaintenance:DailyAt:0"] = "23:30",
        }).Build());
        var job = Assert.Single(moved.ProcedureJobs(), j => j.Name == IndexMaintenanceOptions.JobName);
        Assert.Equal(["Saturday"], job.DaysOfWeek);
        Assert.Equal(["23:30"], job.DailyAt);
        Assert.Equal(["Main", "Consultancy", "Surveillance"], job.Steps.Select(s => s.Database));

        // A list with repeats (the binder adds a server's Jobs:Databases to the defaults) or without a database.
        Assert.Equal(["Main", "Consultancy", "Surveillance"],
            moved.IndexMaintenance.AsJob(["Surveillance", "Main", "Consultancy", "main"]).Steps.Select(s => s.Database));
        Assert.Equal(["Main", "Surveillance"], moved.IndexMaintenance.AsJob(["Main", "Surveillance"]).Steps.Select(s => s.Database));
        Assert.Empty(JobSchedule.Validate(job));
    }
}
