using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Mis;

namespace Zed.Jobs;

/// <summary>
/// Jobs:MisSnapshot (2026-12-03, approved MIS module). Once a day: from the Admin's freeze day of the month (Admin → MIS Targets
/// → Settings, dbo.V4Settings 'Mis.FreezeDay', default the 1st) the previous month's MIS figures are frozen (dbo.MisSnapshots,
/// migration 0129), and then, when the Admin's switch 'Mis.MonthlyMail' is on, each owner gets the month's summary (queued in
/// dbo.V4MailOutbox, sent by the outbox worker). A month is frozen only when all three databases could be read; otherwise the
/// next run tries again. An older month without a snapshot is frozen by the Admin's "Freeze now".
/// </summary>
public sealed class MisSnapshotOptions
{
    public const string JobName = "MIS monthly snapshot";

    /// <summary>Not a procedure: the name the run history shows (a valid name, for the schedule's checks).</summary>
    public const string BuiltIn = "MIS_SNAPSHOT_BUILT_IN";

    public bool Enabled { get; set; }
    /// <summary>Local times of day; none = 01:15.</summary>
    public List<string> DailyAt { get; set; } = [];
    public int? EveryMinutes { get; set; }
    public string? Note { get; set; }

    internal JobDefinition AsJob() => new()
    {
        Name = JobName,
        Database = "Main",
        Procedure = BuiltIn,
        DailyAt = EveryMinutes is not null ? [] : DailyAt.Count > 0 ? DailyAt : ["01:15"],
        EveryMinutes = EveryMinutes,
        Enabled = Enabled,
    };
}

public sealed record MisSnapshotRun(DateTime Month, MisSnapshotter.Outcome? Freeze, MisMonthlyMail.Outcome? Mail, int Mails, string? Problem);

public sealed class MisSnapshotRunner(IJobDatabases databases, ILogger<MisSnapshotRunner> log)
{
    /// <summary>One run for the day <paramref name="today"/> (the schedule's local time).</summary>
    public async Task<MisSnapshotRun> RunAsync(DateTime today, CancellationToken ct)
    {
        var main = databases["Main"];
        ISqlExecutor? Open(MisDatabase d) => databases.Names.Contains(d.ToString(), StringComparer.OrdinalIgnoreCase) ? databases[d.ToString()] : null;
        var month = MisPeriod.MonthStart(today).AddMonths(-1);
        var settings = await PortalSettings.ReadAsync(main, log, ct);
        var freezeDay = MisStore.FreezeDay(settings.GetValueOrDefault(MisStore.FreezeDayKey));
        if (today.Day < freezeDay)
            return new MisSnapshotRun(month, null, null, 0, null);

        var freeze = await MisSnapshotter.FreezeAsync(main, Open, month, "Zed.Jobs", today, log, ct);
        if (freeze.Outcome == MisSnapshotter.Outcome.Unavailable)
            return new MisSnapshotRun(month, freeze.Outcome, null, 0,
                $"{month:MMM yyyy} not frozen: could not read {string.Join(", ", freeze.Unavailable ?? [])}. The next run tries again.");
        var mail = await MisMonthlyMail.SendAsync(main, Open, month, today, log, ct);
        return new MisSnapshotRun(month, freeze.Outcome, mail.Outcome, mail.Mails, null);
    }
}

/// <summary>Runs <see cref="MisSnapshotRunner"/> on its schedule, under the per-job lock and run history of the other jobs.</summary>
public sealed class MisSnapshotWorker(
    IConfiguration config, IOptions<JobsOptions> options, MisSnapshotRunner runner, ILogger<MisSnapshotWorker> log, TimeProvider clock,
    JobsMaintenance maintenance) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value.MisSnapshot;
        if (!o.Enabled) return;
        var job = o.AsJob();
        var errors = JobSchedule.Validate(job).ToList();
        if (string.IsNullOrWhiteSpace(config.GetConnectionString("Main"))) errors.Add("ConnectionStrings:Main is not configured.");
        if (errors.Count > 0)
        {
            log.LogError("Job {Job} is not scheduled: {Errors}", job.Name, string.Join(" ", errors));
            return;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        DateTime last = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime;
        try
        {
            if ((await JobRuns.LastStartsAsync(config.GetConnectionString("Main"), stoppingToken)).TryGetValue(job.Name, out var started))
                last = started;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Could not read dbo.V4JobRuns; {Job} starts from its next scheduled time", job.Name);
        }
        log.LogInformation("Scheduled job: {Job} ({Schedule})", job.Name, JobSchedule.Describe(job));

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            var now = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime;
            if (!JobSchedule.IsDue(job, now, last)) continue;
            if (await maintenance.WaitsAsync(job.Name, ["Main"], stoppingToken)) continue;
            last = now;
            await RunOnceAsync(now, stoppingToken);
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(DateTime started, CancellationToken ct)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string? error = null;
        var main = config.GetConnectionString("Main");
        try
        {
            await using var lockConn = await JobRuns.TryLockAsync(main, MisSnapshotOptions.JobName, ct);
            if (lockConn is null)
            {
                log.LogInformation("Job {Job} is already running elsewhere; skipped", MisSnapshotOptions.JobName);
                return;
            }
            var run = await runner.RunAsync(started, ct);
            log.LogInformation("Job {Job} for {Month:yyyy-MM}: snapshot {Freeze}, mail {Mail} ({Mails} queued)",
                MisSnapshotOptions.JobName, run.Month, run.Freeze?.ToString() ?? "not due", run.Mail?.ToString() ?? "-", run.Mails);
            error = run.Problem;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = ex.Message;
            log.LogError(ex, "Job {Job} failed", MisSnapshotOptions.JobName);
        }
        await JobRuns.RecordAsync(main, MisSnapshotOptions.JobName, "Main", MisSnapshotOptions.BuiltIn,
            started, (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds), error, log, ct);
    }
}
