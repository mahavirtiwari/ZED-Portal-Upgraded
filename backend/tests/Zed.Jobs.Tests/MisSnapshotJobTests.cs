using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Mis;
using Zed.Jobs;

namespace Zed.Jobs.Tests;

/// <summary>2026-12-03 (approved MIS module): the job that freezes the previous month's MIS figures and mails the owners.</summary>
public sealed class MisSnapshotJobTests
{
    private static readonly DateTime Today = new(2026, 12, 3, 1, 15, 0);

    /// <summary>Answers inline SQL by the start of its text (rows through JSON), and records every statement.</summary>
    private sealed class FakeDb : ISqlExecutor
    {
        public Dictionary<string, Func<IEnumerable<object>>> Queries { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<(string Sql, object? Args)> Calls { get; } = new();

        public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
        {
            Calls.Enqueue((sql, parameters));
            var rows = Queries.FirstOrDefault(q => sql.StartsWith(q.Key, StringComparison.Ordinal)).Value?.Invoke() ?? [];
            return Task.FromResult<IReadOnlyList<T>>(rows.Select(r => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(r))!).ToList());
        }

        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default)
        {
            Calls.Enqueue((sql, parameters));
            return Task.FromResult(1);
        }

        public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Dbs(FakeDb main) : IJobDatabases
    {
        public IReadOnlyList<string> Names { get; } = ["Main"];
        public ISqlExecutor this[string name] => name == "Main" ? main : throw new InvalidOperationException("not configured");
    }

    private static (FakeDb Db, MisSnapshotRunner Runner) Setup(string measure, string? freezeDay = null, bool mail = false)
    {
        var db = new FakeDb();
        db.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings;"] = () =>
            new[] { freezeDay is null ? null : new { SettingKey = MisStore.FreezeDayKey, SettingValue = freezeDay },
                    mail ? new { SettingKey = MisStore.MonthlyMailKey, SettingValue = "1" } : null }.Where(x => x is not null).Select(x => (object)x!);
        db.Queries[MisStore.GoalsSql] = () => [new { GoalId = 1, Code = "G", Name = "Goal", SortOrder = 1, IsActive = true }];
        db.Queries[MisStore.IndicatorsSql] = () => [new { IndicatorId = 1, GoalId = 1, Code = "I1", Name = "Indicator one", Kind = "System", Measure = measure, Unit = "Count",
            TargetScope = "National", OwnerId = (int?)5, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true }];
        db.Queries[MisStore.OwnersSql] = () => [new { OwnerId = 5, UserId = (string?)null, Name = "Asha Rao", Designation = (string?)null, Email = "asha@zed.test",
            MobileNo = (string?)null, IsActive = true }];
        db.Queries["SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.MisSnapshots"] = () => [new { SnapshotId = 7 }];
        return (db, new MisSnapshotRunner(new Dbs(db), NullLogger<MisSnapshotRunner>.Instance));
    }

    [Fact]
    public async Task Nothing_is_frozen_before_the_admins_freeze_day()
    {
        var (db, runner) = Setup("registrations", freezeDay: "5");
        var run = await runner.RunAsync(Today, default);
        Assert.Null(run.Freeze);
        Assert.Equal(new DateTime(2026, 11, 1), run.Month);
        Assert.DoesNotContain(db.Calls, c => c.Sql.StartsWith("SET XACT_ABORT ON", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_month_is_not_frozen_while_a_database_cannot_be_read()
    {
        var (db, runner) = Setup("handholding-enrolments");
        var run = await runner.RunAsync(Today, default);
        Assert.Equal(MisSnapshotter.Outcome.Unavailable, run.Freeze);
        Assert.Contains("handholding-enrolments", run.Problem);
        Assert.DoesNotContain(db.Calls, c => c.Sql.StartsWith("SET XACT_ABORT ON", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_previous_month_is_frozen_and_the_owners_are_mailed_when_the_switch_is_on()
    {
        var (db, runner) = Setup("registrations", mail: true);
        db.Queries[MisMeasures.All.Single(m => m.Code == "registrations").Parts[0].Sql] = () => [new { MonthStart = new DateTime(2026, 11, 1), StateCode = "9", Value = 4m }];
        var frozen = false;
        db.Queries[MisStore.SnapshotsSql] = () => frozen
            ? [new { SnapshotId = 7, MonthStart = new DateTime(2026, 11, 1), FrozenOn = Today, FrozenBy = "Zed.Jobs", MailedOn = (DateTime?)null }]
            : [];
        db.Queries["SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.MisSnapshots"] = () => { frozen = true; return [new { SnapshotId = 7 }]; };

        var run = await runner.RunAsync(Today, default);
        Assert.Equal(MisSnapshotter.Outcome.Frozen, run.Freeze);
        Assert.Equal(MisMonthlyMail.Outcome.Sent, run.Mail);
        Assert.Equal(1, run.Mails);
        var save = db.Calls.Single(c => c.Sql.StartsWith("SET XACT_ABORT ON", StringComparison.Ordinal));
        Assert.Contains("(@Id, 1, '9', 4, NULL, NULL)", save.Sql);
        Assert.Contains("(@Id, 1, '', 4, NULL, NULL)", save.Sql);
        var queued = db.Calls.Single(c => c.Sql == MisMonthlyMail.QueueSql);
        Assert.Equal("asha@zed.test", queued.Args!.GetType().GetProperty("Recipients")!.GetValue(queued.Args));
        Assert.Contains(db.Calls, c => c.Sql == MisStore.MarkMailedSql);
    }

    [Fact]
    public async Task No_mail_goes_out_while_the_switch_is_off()
    {
        var (db, runner) = Setup("registrations");
        db.Queries[MisStore.SnapshotsSql] = () => [new { SnapshotId = 7, MonthStart = new DateTime(2026, 11, 1), FrozenOn = Today, FrozenBy = "ADMIN1", MailedOn = (DateTime?)null }];
        var run = await runner.RunAsync(Today, default);
        Assert.Equal(MisSnapshotter.Outcome.AlreadyFrozen, run.Freeze);
        Assert.Equal(MisMonthlyMail.Outcome.SwitchedOff, run.Mail);
        Assert.DoesNotContain(db.Calls, c => c.Sql == MisMonthlyMail.QueueSql);
    }

    [Fact]
    public void The_shipped_job_is_off_and_has_a_valid_schedule()
    {
        var options = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .Build().GetSection(JobsOptions.Section).Get<JobsOptions>()!;
        Assert.False(options.MisSnapshot.Enabled);
        Assert.Empty(JobSchedule.Validate(options.MisSnapshot.AsJob()));
        Assert.Equal(["01:15"], options.MisSnapshot.DailyAt);
    }
}
