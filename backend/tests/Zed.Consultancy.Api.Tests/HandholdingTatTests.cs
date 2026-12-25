using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Monitoring;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-11-18 (the user's decisions "TAT and monitoring"): the Consultancy portal keeps its own TAT (Handholding), edited by the
/// main portal's Admin through the portal switch; Consultancy Monitoring splits each stage by milestone with TAT delays.
/// </summary>
public sealed class HandholdingTatTests : IDisposable
{
    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private static readonly DateTime Today = DateTime.Today;

    public HandholdingTatTests()
    {
        _app = _host.WithTestSignIn();
        OwnAgencies.Are(_host, "MASTER1", ["CO1"], "ZEDH1|Silver", "ZEDH2|Silver");
        _host.Sql.Queries[TatStore.RelationsSql] = _ =>
            [new { Id = 1, Name = "Milestone payment to deliverables accepted", Certification = (string?)null, FromStatus = "1", ToStatus = "100", Days = 30, IsActive = true, SortOrder = 1 }];
        _host.Sql.Queries[TatStore.StatusDaysSql] = _ => [new { Certification = "Silver", StatusCode = "15", Days = 2 }];
        _host.Sql.Procs["SP_MONITORING_GET_LIST"] = args => FakeSql.Arg(args, "Status") == "5" && FakeSql.Arg(args, "CertificationType") == "Silver"
            ? FakeSql.Sets(
                [new Dictionary<string, object?> { ["Id"] = 1, ["ZedId"] = "ZEDH1", ["Certification"] = "Silver", ["CertificationStatus"] = 15, ["NcCount"] = 2 },
                 new Dictionary<string, object?> { ["Id"] = 2, ["ZedId"] = "ZEDH2", ["Certification"] = "Silver", ["CertificationStatus"] = 15, ["NcCount"] = 1 }],
                [new { NotStarted = 0, InProgress = 0, Qc = 2, Nc = 0, Rj = 0 }])
            : FakeSql.Sets([], [new { NotStarted = 0, InProgress = 0, Qc = 0, Nc = 0, Rj = 0 }]);
        _host.Sql.Queries[MonitoringInsights.FactsPrefix] = _ =>
        [
            new { Id = 1, ZedId = "ZEDH1", Certification = "Silver", CertificationStatus = 15, CertificationStatusDate = Today.AddDays(-6), DesktopAccepted = true, NcCount = 2 },
            new { Id = 2, ZedId = "ZEDH2", Certification = "Silver", CertificationStatus = 15, CertificationStatusDate = Today.AddHours(-2), DesktopAccepted = true, NcCount = 1 },
        ];
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    [Fact]
    public async Task The_handholding_tat_is_served_here_for_the_admin()
    {
        var admin = await StaffTestSignIn.BrowserAsync(_app, "ADMIN1", 1);
        var body = JsonDocument.Parse(await admin.GetStringAsync("/api/staff/settings/tat")).RootElement;
        Assert.Equal("Handholding", body.GetProperty("module").GetString());
        Assert.Equal(["Silver", "Gold", "ZEDX"], body.GetProperty("levels").EnumerateArray().Select(l => l.GetProperty("code").GetString()));
        Assert.Contains(body.GetProperty("statuses").EnumerateArray(), s => s.GetProperty("code").GetString() == "100");
        Assert.True(body.GetProperty("suggestions").EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == "Milestone payment to deliverables accepted").GetProperty("added").GetBoolean());
        // 2026-12-15: four more suggested relations (eight in all), never added on their own.
        var suggested = body.GetProperty("suggestions").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!, s => s);
        Assert.Equal(8, suggested.Count);
        foreach (var (name, from, to, days) in new[]
                 {
                     ("Payment to organisation allotted", "1", "8", 3), ("Opening meeting to baseline study", "opening-meeting", "bds", 7),
                     ("Baseline study to action plan", "bds", "hap", 15), ("Milestone completed to unit acceptance", "16", "100", 15),
                 })
        {
            Assert.Equal(from, suggested[name].GetProperty("fromStatus").GetString());
            Assert.Equal(to, suggested[name].GetProperty("toStatus").GetString());
            Assert.Equal(days, suggested[name].GetProperty("days").GetInt32());
            Assert.False(suggested[name].GetProperty("added").GetBoolean());
            Assert.Null(TatStore.RelationProblem(Zed.Core.Http.PortalSystem.Consultancy, name, null, from, to, days, []));
        }

        // Handholding levels only; saved in this portal's database.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/settings/tat/days/Bronze", new { days = new[] { new { status = "15", days = 2 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/settings/tat/days/Gold", new { days = new[] { new { status = "15", days = 2 } } })).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == TatStore.SaveStatusDaySql);

        var master = await StaffTestSignIn.BrowserAsync(_app, "MASTER1", 7);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/settings/tat")).StatusCode);
    }

    // 2026-12-15 (0167): Milestone 1 / 2 / 3 days per stage; Milestone 1 is the days for every milestone (stored as 0).
    [Fact]
    public async Task The_admin_reads_and_saves_the_days_per_milestone()
    {
        _host.Sql.Queries[TatStore.StatusDaysSql] = _ =>
            [new { Certification = "Silver", StatusCode = "15", Days = 2, Milestone = 0 }, new { Certification = "Silver", StatusCode = "15", Days = 10, Milestone = 2 },
             new { Certification = "Silver", StatusCode = "8", Days = 4, Milestone = 3 }];
        var admin = await StaffTestSignIn.BrowserAsync(_app, "ADMIN1", 1);
        var body = JsonDocument.Parse(await admin.GetStringAsync("/api/staff/settings/tat")).RootElement;
        Assert.Equal(2, body.GetProperty("days").GetProperty("Silver").GetProperty("15").GetInt32());
        Assert.False(body.GetProperty("days").GetProperty("Silver").TryGetProperty("8", out _));
        var silver = body.GetProperty("milestoneDays").GetProperty("Silver");
        Assert.Equal(10, silver.GetProperty("2").GetProperty("15").GetInt32());
        Assert.Equal(4, silver.GetProperty("3").GetProperty("8").GetInt32());

        var res = await admin.PutAsJsonAsync("/api/staff/settings/tat/days/Silver", new
        {
            days = new object[]
            {
                new { status = "15", days = 3, milestone = 1 }, new { status = "15", days = 12, milestone = 2 }, new { status = "15", days = (int?)null, milestone = 3 },
            },
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var writes = _host.Sql.Calls.Where(c => c.Name == TatStore.SaveStatusDaySql).ToList();
        Assert.Equal(["0", "2", "3"], writes.Select(w => FakeSql.Arg(w.Args, "Milestone")));
        Assert.Equal(["3", "12", null], writes.Select(w => FakeSql.Arg(w.Args, "Days")));

        foreach (var bad in new object[]
        {
            new { days = new[] { new { status = "15", days = 3, milestone = 4 } } },
            new { days = new[] { new { status = "15", days = 3, milestone = 2 }, new { status = "15", days = 4, milestone = 2 } } },
            new { days = new[] { new { status = "15", days = 3, milestone = 1 }, new { status = "15", days = 4, milestone = 0 } } },   // both Milestone 1
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/settings/tat/days/Silver", bad)).StatusCode);
        Assert.Equal(3, _host.Sql.Calls.Count(c => c.Name == TatStore.SaveStatusDaySql));
    }

    [Fact]
    public async Task A_case_at_milestone_2_is_judged_against_the_milestone_2_days()
    {
        // Silver quality check: 2 days for every milestone, 10 at Milestone 2. ZEDH1 (M2, 6 days in it) is on time now.
        _host.Sql.Queries[TatStore.StatusDaysSql] = _ =>
            [new { Certification = "Silver", StatusCode = "15", Days = 2, Milestone = 0 }, new { Certification = "Silver", StatusCode = "15", Days = 10, Milestone = 2 }];
        var client = await StaffTestSignIn.BrowserAsync(_app, "MASTER1", 7);
        var body = JsonDocument.Parse(await client.GetStringAsync("/api/staff/monitoring?certification=Silver&status=5")).RootElement;
        var h1 = body.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("ZedId").GetString() == "ZEDH1");
        Assert.Equal("m2", h1.GetProperty("Track").GetString());
        Assert.Equal(TatEvaluator.OnTime, h1.GetProperty("TatBucket").GetString());
        Assert.Equal(0, body.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("status").GetInt32() == 5).GetProperty("delayed").GetInt32());
    }

    [Fact]
    public async Task Consultancy_monitoring_splits_by_milestone_with_the_delays()
    {
        var client = await StaffTestSignIn.BrowserAsync(_app, "MASTER1", 7);
        var body = JsonDocument.Parse(await client.GetStringAsync("/api/staff/monitoring?certification=Silver&status=5")).RootElement;
        var units = body.GetProperty("units").EnumerateArray().ToList();
        Assert.Equal(["ZEDH1", "ZEDH2"], units.Select(u => u.GetProperty("ZedId").GetString()));   // most delayed first
        Assert.Equal("m2", units[0].GetProperty("Track").GetString());
        Assert.Equal(TatEvaluator.OneToFive, units[0].GetProperty("TatBucket").GetString());
        Assert.Equal("m1", units[1].GetProperty("Track").GetString());
        Assert.Equal(TatEvaluator.OnTime, units[1].GetProperty("TatBucket").GetString());
        Assert.False(units[0].GetProperty("SubmissionPending").GetBoolean());

        var qc = body.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("status").GetInt32() == 5);
        Assert.Equal(1, qc.GetProperty("tracks").GetProperty("m1").GetInt32());
        Assert.Equal(1, qc.GetProperty("tracks").GetProperty("m2").GetInt32());
        Assert.Equal(1, qc.GetProperty("delayed").GetInt32());
        Assert.Equal(0, body.GetProperty("manDays").EnumerateObject().Count());
    }

    /// <summary>2026-12-17 (handholding test): the Quality check list says which milestone the unit rejected.</summary>
    [Fact]
    public async Task A_milestone_the_unit_rejected_is_marked_in_the_quality_check_list()
    {
        _host.Sql.Queries[Zed.Portal.Features.Consultancy.Milestones.MilestoneApplicantRejection.InQualityCheckSql] = _ =>
            [new { ZedId = "zedh2 ", Certification = "Silver", NcCount = 1 }, new { ZedId = "ZEDH1", Certification = "Silver", NcCount = 1 }];
        var client = await StaffTestSignIn.BrowserAsync(_app, "MASTER1", 7);
        var body = JsonDocument.Parse(await client.GetStringAsync("/api/staff/monitoring?certification=Silver&status=5")).RootElement;
        var units = body.GetProperty("units").EnumerateArray().ToDictionary(u => u.GetProperty("ZedId").GetString()!);
        Assert.True(units["ZEDH2"].GetProperty("ApplicantRejected").GetBoolean());
        // ZEDH1 is at milestone 2; its milestone 1 row's rejection is not this milestone's.
        Assert.False(units["ZEDH1"].GetProperty("ApplicantRejected").GetBoolean());
    }
}
