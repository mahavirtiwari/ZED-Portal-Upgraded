using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Http;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.FinancialDashboard;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using I = Zed.Portal.Features.Staff.TatDashboard.TatDashboardInsights;
using Bands = Zed.Portal.Features.Staff.TatDashboard.TatAgencyBands.Bands;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (TAT console views): the stages measured per case, the areas of concern, the completed-step performance, the stage
/// review, the agency bands and the API that serves them.
/// </summary>
public sealed class TatInsightsTests : IDisposable
{
    private const string Url = "/api/staff/tat-dashboard";
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0);
    private static readonly TatDashboardFilter All = new(null, null, null, null, null, null, null);
    private readonly TestHost _host = new();
    private string? _masterAccess;

    public TatInsightsTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = _ => [new { DashboardAccess = _masterAccess, DashboardStates = (string?)null }];
        // 2026-12-12 (approved Dashboards panel): the dashboards come from the login types; the panel starts from the logins' own ticks.
        q[DashboardTypeAccess.StartSql] = _ => [new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = _masterAccess }];
        q[TatStore.StatusDaysSql] = _ => [new { Certification = "Silver", StatusCode = "8", Days = 7 }];
        q[TatStore.RelationsSql] = _ => [new { Id = 1, Name = "Registration to certification", Certification = (string?)null, FromStatus = "registered", ToStatus = "16", Days = 90, IsActive = true, SortOrder = 1 }];
        q[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            new { Id = 3L, ZedId = "ZEDM3", Certification = "Silver", CertificationStatus = 16, CertificationStatusDate = DateTime.Now.AddDays(-1), CreatedDate = DateTime.Now.AddDays(-30),
                  StateCode = "9", CertificationBodyUserId = "AGY1", AgencyName = "Acme Agency", ApplicationReceived = DateTime.Now.AddDays(-30),
                  ScheduledOn = DateTime.Now.AddDays(-20), DistributedOn = DateTime.Now.AddDays(-10), GetCertified = DateTime.Now.AddDays(-1) },
        ];
    }

    public void Dispose() => _host.Dispose();

    // ------------------------------------------------------------------ the stages of one case

    private static TatDashboardData.CaseRow Certified() => new()
    {
        Id = 1, ZedId = "ZEDC1", Certification = "Silver", CertificationStatus = 16, CertificationStatusDate = Now.AddDays(-1), CertificationBodyUserId = "AGY1",
        AgencyName = "Agency One", ApplicationReceived = Now.AddDays(-100), AgencyAlloted = Now.AddDays(-95), DocVerifiAllot = Now.AddDays(-90),
        DesktopVerification = Now.AddDays(-70), ScheduledOn = Now.AddDays(-60), DistributedOn = Now.AddDays(-55), CloseMeetingOn = Now.AddDays(-50),
        Completed = Now.AddDays(-45), GetCertified = Now.AddDays(-1),
    };

    private static readonly TatRules Rules = new(
        [new("Silver", "6", 3), new("Silver", "8", 7), new("Silver", "9", 3), new("Silver", "13", 3), new("Silver", "15", 5)],
        [new(1, "Registration to certification", null, "registered", "16", 90), new(2, "Site assessment scheduled to submission", null, "8", "13", 10, SortOrder: 2)]);

    [Fact]
    public void A_certified_case_measures_the_statuses_whose_dates_are_kept_and_its_relations()
    {
        var c = TatDashboardData.FromCase(PortalSystem.Main, Certified(), Rules, Now)!;
        var statuses = c.Steps!.Where(s => s.Kind == TatDashboardStep.StatusKind).ToDictionary(s => s.Key);
        // 2 → 6 passes "Desktop assessment in progress" (3) and its quality check (5), which keep no date: not measured.
        Assert.Equal(["6", "8", "9", "13", "15"], statuses.Keys);
        Assert.Equal((10.0, true), (statuses["6"].Days, statuses["6"].Late));
        Assert.Equal((5.0, false), (statuses["8"].Days, statuses["8"].Late));
        Assert.Equal(5.0, statuses["13"].Days);   // no site NC: up to the quality check
        Assert.Equal(44.0, statuses["15"].Days);
        Assert.All(c.Steps!, s => Assert.True(s.Done));

        var relations = c.Steps!.Where(s => s.Kind == TatDashboardStep.RelationKind).ToDictionary(s => s.Key);
        Assert.Equal((99.0, true), (relations["Registration to certification"].Days, relations["Registration to certification"].Late));
        Assert.Equal((10.0, false), (relations["Site assessment scheduled to submission"].Days, relations["Site assessment scheduled to submission"].Late));
        Assert.Equal(("AGY1", "Agency One", Now.AddDays(-95), true), (c.AgencyId, c.AgencyName, c.AllottedOn, c.SiteStarted));
    }

    [Fact]
    public void An_open_case_has_its_current_status_and_relations_running()
    {
        var c = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 2, Certification = "Silver", CertificationStatus = 9, CertificationStatusDate = Now.AddDays(-6), ScheduledOn = Now.AddDays(-10),
            CertificationBodyUserId = "AGY2", SiteAssessorId = "S1", BasicInfoStatus = Now.AddDays(-40),
        }, Rules, Now)!;
        var eight = c.Steps!.Single(s => s.Key == "8");
        Assert.Equal((true, 4.0), (eight.Done, eight.Days));
        var nine = c.Steps!.Single(s => s.Key == "9");
        Assert.Equal((false, 6.0, true), (nine.Done, nine.Days, nine.Late));
        var site = c.Steps!.Single(s => s.Key == "Site assessment scheduled to submission");
        Assert.Equal((false, 10.0, false), (site.Done, site.Days, site.Late));
        Assert.DoesNotContain(c.Steps!, s => s.Key == "Registration to certification");   // not started: no registration date
    }

    [Fact]
    public void Handholding_and_incentive_stages_are_measured_from_their_own_dates()
    {
        var hh = TatDashboardData.FromCase(PortalSystem.Consultancy, new TatDashboardData.CaseRow
        {
            Id = 4, Certification = "Gold", CertificationStatus = 9, NcCount = 1, CertificationStatusDate = Now.AddDays(-10), CertificationBodyUserId = "CO1",
            ApplicationReceived = Now.AddDays(-20), CoAlloted = Now.AddDays(-15), AllocationCompleted = Now.AddDays(-10),
        }, new TatRules([new("Gold", "1", 3), new("Gold", "8", 7)], []), Now)!;
        Assert.Equal([("1", 5.0, true), ("8", 5.0, true), ("9", 10.0, false)], hh.Steps!.Select(s => (s.Key, s.Days, s.Done)));
        Assert.True(hh.Steps!.Single(s => s.Key == "1").Late);
        Assert.Equal(("CO1", Now.AddDays(-15)), (hh.AgencyId, hh.AllottedOn));
        // 2026-12-17 (handholding test): an earlier round (GoldR1, HandholdingRounds) counts under its level, not as a level of its own.
        var earlier = TatDashboardData.FromCase(PortalSystem.Consultancy, new TatDashboardData.CaseRow
        {
            Id = 5, Certification = "GoldR1", CertificationStatus = 9, NcCount = 1, CertificationStatusDate = Now.AddDays(-10), CertificationBodyUserId = "CO1",
        }, new TatRules([new("Gold", "1", 3), new("Gold", "8", 7)], []), Now)!;
        Assert.Equal("Gold", earlier.Level);
        var fee = FinancialDashboardData.FromFee(FinancialDashboardSettings.FeeHandholding, new FinancialDashboardData.FeeRow
            { Id = 9, ZedId = "ZEDM9", Level = "GoldR1", Fee = 265500m, UnitPaid = 53100m }, PortalSystem.Consultancy);
        Assert.Equal("Gold", fee.Level);

        var paid = TatDashboardData.FromIncentive(new TatDashboardData.IncentiveRow
        {
            Id = 8, SchemeCode = "PLANTUP", SchemeStatus = "Approved", VerificationStatus = 6, SubmittedOn = Now.AddDays(-50), AllotmentDate = Now.AddDays(-45),
            DecidedOn = Now.AddDays(-10), ApproverDateOfReceiptOfPayment = Now.AddDays(-5), CertificationBodyUserId = "INC1",
        }, new Dictionary<string, string>(), new TatRules([new("PLANTUP", "Submitted", 3)], []), Now)!;
        // The verification steps keep no date of their own (with the officer, correction): only these two are measured.
        Assert.Equal([(SchemeApplications.Submitted, 5.0), (SchemeApplications.Approved, 5.0)], paid.Steps!.Select(s => (s.Key, s.Days)));
        Assert.True(paid.Steps![0].Late);
    }

    // ------------------------------------------------------------------ the views

    private static TatDashboardStep St(string key, double days, int? tat, string? agency, DateTime? ended, bool done = true) =>
        new(TatDashboardStep.StatusKind, key, "Stage " + key, int.Parse(key) * 10, days, tat, done, done ? ended : null, agency, agency + " name");

    private static TatDashboardCase Case(long id, string state, string? agency, bool open, IReadOnlyList<TatDashboardStep>? steps = null, string level = "Silver",
        double? late = null, DateTime? allotted = null, DateTime? closedOn = null, string status = "16") =>
        new("Assessment", id, "ZED" + id, null, state, null, level, level, status, "Status", 160, open ? "agency" : "", agency, null, Now.AddDays(-200), open, 1, null,
            late is null ? null : 5, late, closedOn, null, steps, agency, agency + " name", allotted, false);

    /// <summary>
    /// Stage 8 (TAT 7): AGY1 finished it late 4 times of 6 this quarter; stage 9 (TAT 3): AGY2 late 3 times of 10 last quarter; an open
    /// AGY2 case runs 9 days at stage 8, not allotted to a site assessment for 100 days; 25 certified cases for the states.
    /// </summary>
    private static TatDashboardSet Sample()
    {
        var cases = new List<TatDashboardCase>();
        for (var i = 1; i <= 6; i++) cases.Add(Case(i, "9", "AGY1", false, [St("8", i <= 4 ? 10 : 3, 7, "AGY1", Now.AddDays(-1))]));
        for (var i = 7; i <= 16; i++) cases.Add(Case(i, "27", "AGY2", false, [St("9", i <= 9 ? 5 : 1, 3, "AGY2", Now.AddMonths(-3))]));
        cases.Add(Case(17, "27", "AGY2", true, [St("8", 9, 7, "AGY2", null, done: false)], late: 2, allotted: Now.AddDays(-100), status: "3"));
        cases.Add(Case(18, "27", "AGY2", true, level: "Bronze", late: -1, allotted: Now.AddDays(-100), status: "3"));    // no site assessment at Bronze
        cases.Add(Case(19, "9", "AGY1", true, allotted: Now.AddDays(-30), status: "3"));
        for (var i = 0; i < 10; i++) cases.Add(Case(100 + i, "9", null, false, allotted: Now.AddDays(-100), closedOn: Now.AddDays(-10)));   // 90 days
        for (var i = 0; i < 10; i++) cases.Add(Case(200 + i, "27", null, false, allotted: Now.AddDays(-50), closedOn: Now.AddDays(-10)));   // 40 days
        for (var i = 0; i < 5; i++) cases.Add(Case(300 + i, "33", null, false, allotted: Now.AddDays(-60), closedOn: Now.AddDays(-10)));    // 50 days, too few
        return new TatDashboardSet(Now, cases, []);
    }

    private static readonly Bands Five = new(5, 20, 50);

    [Fact]
    public void Completed_steps_get_their_average_late_share_and_verdict()
    {
        var x = I.Build(Sample(), All, Five, hideNames: false, Now);
        var eight = x.Steps.Single(s => s.Key == "8");
        Assert.Equal((6, 2, 4, 66.7, 7.0, I.MostlyLate), (eight.Steps, eight.Within, eight.Late, eight.LatePercent, eight.TatDays, eight.Verdict));
        Assert.Equal(7.7, eight.AverageDays);
        Assert.Equal(I.SomeDelays, x.Steps.Single(s => s.Key == "9").Verdict);   // 30% late
        Assert.Equal(I.OnTime, I.VerdictOf(20));
        Assert.Equal(I.NoTat, I.VerdictOf(null));
        Assert.Equal(["8", "9"], x.Stages.Select(s => s.Key));
    }

    [Fact]
    public void The_agencies_are_ranked_in_the_admins_bands()
    {
        var x = I.Build(Sample(), All, Five, hideNames: false, Now);
        Assert.Equal([("AGY1", TatAgencyBands.Breaching, 6, 4), ("AGY2", TatAgencyBands.Average, 11, 4)], x.Agencies.Select(a => (a.Id, a.Band, a.Checks, a.Breaching)));
        Assert.Equal("AGY1 name", x.Agencies[0].Name);
        // The default bands: fewer than 10 checks is too few to judge.
        Assert.Equal(TatAgencyBands.LowVolume, I.Build(Sample(), All, Bands.Default, false, Now).Agencies.Single(a => a.Id == "AGY1").Band);
        Assert.All(I.Build(Sample(), All, Five, hideNames: true, Now).Agencies, a => Assert.Equal((null, null), (a.Id, a.Name)));

        Assert.Equal(TatAgencyBands.Within, Five.Of(10, 1));
        Assert.Equal(TatAgencyBands.Average, Five.Of(10, 2));
        Assert.Equal(TatAgencyBands.Breaching, Five.Of(10, 5));
        Assert.Equal(TatAgencyBands.LowVolume, Five.Of(4, 4));
        Assert.Null(TatAgencyBands.Problem(10, 20, 50));
        Assert.NotNull(TatAgencyBands.Problem(10, 50, 50));
        Assert.NotNull(TatAgencyBands.Problem(0, 20, 50));
        Assert.NotNull(TatAgencyBands.Problem(10, null, 50));
    }

    [Fact]
    public void The_areas_of_concern_are_flagged_red_amber_and_green()
    {
        var x = I.Build(Sample(), All, Five, hideNames: false, Now);
        var c = x.Concerns;
        Assert.Contains(c, k => k is { Kind: I.KindLateStage, SubjectId: "8", Tone: I.Red, Percent: 66.7 });
        Assert.Contains(c, k => k is { Kind: I.KindLateStage, SubjectId: "9", Tone: I.Amber, Percent: 30.0 });
        Assert.Contains(c, k => k is { Kind: I.KindAgencyBreach, SubjectId: "AGY1", Tone: I.Red, Count: 4, Total: 6 });
        Assert.DoesNotContain(c, k => k.Kind == I.KindAgencyBreach && k.SubjectId == "AGY2");
        // Only the Silver case allotted 100 days ago without its site assessment (Bronze has none; the other is 30 days old).
        Assert.Contains(c, k => k is { Kind: I.KindNoSite, SubjectId: "AGY2", Count: 1, Tone: I.Amber });
        Assert.Single(c, k => k.Kind == I.KindNoSite);
        // Uttar Pradesh 90 days from allotment to certificate against 62 all India (33 has too few certified to compare).
        var slow = Assert.Single(c, k => k.Kind == I.KindSlowState);
        Assert.Equal(("9", 90.0, 62.0, I.Amber), (slow.SubjectId, slow.Days, slow.Compare, slow.Tone));
        var pending = c.Where(k => k.Kind == I.KindPendingState).ToList();
        Assert.Equal([("27", 2, 1, I.Red), ("9", 1, 0, I.Green)], pending.Select(k => (k.SubjectId, k.Total, k.Count, k.Tone)));
        // On time: 2 of 6 this quarter against 7 of 10 the last.
        var trend = Assert.Single(c, k => k.Kind == I.KindTrend);
        Assert.Equal(("2026-10", "2026-07", 33.3, 70.0, I.Red), (trend.Subject, trend.SubjectId, trend.Percent, trend.Compare, trend.Tone));
        // Red first, then amber, then green.
        Assert.Equal(c.OrderBy(k => k.Tone switch { I.Red => 0, I.Amber => 1, _ => 2 }).Select(k => k), c);
        Assert.DoesNotContain(c, k => k.Kind == I.KindClear);

        // Names hidden: the agencies counted, never named.
        var hidden = I.Build(Sample(), All, Five, hideNames: true, Now).Concerns;
        Assert.Contains(hidden, k => k is { Kind: I.KindAgenciesBreach, Count: 1, Subject: null });
        Assert.Contains(hidden, k => k is { Kind: I.KindNoSiteHidden, Count: 1, Subject: null });
        Assert.DoesNotContain(hidden, k => k.Kind is I.KindAgencyBreach or I.KindNoSite);

        // Nothing to flag: one green line.
        var calm = I.Build(new TatDashboardSet(Now, [], []), All, Five, false, Now).Concerns;
        Assert.Equal(I.KindClear, Assert.Single(calm).Kind);
    }

    [Fact]
    public void The_stage_review_shows_the_spread_and_the_worst_agencies()
    {
        var s = I.Stage(Sample(), All, Five, false, "Assessment", TatDashboardStep.StatusKind, "8")!;
        Assert.Equal((7.0, 6, 7.7, 10.0, 2, 5, 0), (s.TatDays!.Value, s.Completed, s.AverageDays!.Value, s.LongestDays!.Value, s.Within, s.Breaching, s.Running));
        Assert.Equal(2, s.BinWidth);   // twice the TAT (14 days) over the bins
        Assert.Equal(I.HistogramBins, s.Histogram.Count);
        Assert.Equal(2, s.Histogram[1].Count);   // 3 days
        Assert.Equal((4, true), (s.Histogram[5].Count, s.Histogram[5].Over));   // 10 days
        Assert.False(s.Histogram[3].Over);
        Assert.Null(s.Histogram[^1].To);
        Assert.Equal([("AGY1", 4), ("AGY2", 1)], s.Agencies.Select(a => (a.Id, a.Breaching)));
        Assert.Null(I.Stage(Sample(), All, Five, false, "Assessment", TatDashboardStep.RelationKind, "Nothing"));
        // The filters apply: Maharashtra has only the running case.
        var mh = I.Stage(Sample(), All with { State = "27" }, Five, false, "Assessment", TatDashboardStep.StatusKind, "8")!;
        Assert.Equal((0, 1, 0), (mh.Completed, mh.Breaching, mh.Within));
        Assert.Empty(mh.Histogram);
    }

    // ------------------------------------------------------------------ the API

    [Fact]
    public async Task The_dashboard_serves_the_insights_and_the_stage_review()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        var insights = json.GetProperty("insights");
        var steps = insights.GetProperty("steps").EnumerateArray().ToList();
        Assert.Contains(steps, s => s.GetProperty("key").GetString() == "Registration to certification" && s.GetProperty("within").GetInt32() == 1);
        Assert.Contains(steps, s => s.GetProperty("key").GetString() == "8" && s.GetProperty("averageDays").GetDouble() == 10);
        Assert.Equal(10, insights.GetProperty("bands").GetProperty("minChecks").GetInt32());
        Assert.Equal(25, insights.GetProperty("limits").GetProperty("lateShare").GetDouble());
        Assert.NotEmpty(insights.GetProperty("concerns").EnumerateArray());

        var stage = JsonDocument.Parse(await client.GetStringAsync(Url + "/stage?stageModule=Assessment&stageKind=relation&stage=Registration%20to%20certification")).RootElement;
        Assert.Equal(1, stage.GetProperty("stage").GetProperty("within").GetInt32());
        Assert.Equal("Acme Agency", JsonDocument.Parse(await client.GetStringAsync(Url + "/stage?stageModule=Assessment&stageKind=status&stage=8"))
            .RootElement.GetProperty("stage").GetProperty("agencies")[0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(await client.GetStringAsync(Url + "/stage?stageModule=Handholding&stageKind=status&stage=8"))
            .RootElement.GetProperty("stage").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/stage?stageModule=Assessment&stageKind=other&stage=8")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/stage?stageModule=Nope&stageKind=status&stage=8")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/stage?stageModule=Assessment&stageKind=status")).StatusCode);
    }

    [Fact]
    public async Task Only_the_admin_sets_the_agency_bands()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var bands = JsonDocument.Parse(await client.GetStringAsync(Url + "/bands")).RootElement;
        Assert.Equal((10, 20, 50), (bands.GetProperty("minChecks").GetInt32(), bands.GetProperty("withinBelow").GetInt32(), bands.GetProperty("breachingFrom").GetInt32()));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Url + "/bands", new { minChecks = 8, withinBelow = 15, breachingFrom = 40 })).StatusCode);
        var saved = _host.Sql.Calls.Where(c => c.Name.Contains("V4Settings") && c.Name.Contains("MERGE")).Select(c => (FakeSql.Arg(c.Args, "SettingKey"), FakeSql.Arg(c.Args, "SettingValue"))).ToList();
        Assert.Equal([(TatAgencyBands.LowVolumeKey, "8"), (TatAgencyBands.WithinKey, "15"), (TatAgencyBands.BreachingKey, "40")], saved);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url + "/bands", new { minChecks = 8, withinBelow = 40, breachingFrom = 40 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url + "/bands", new { minChecks = 0, withinBelow = 10, breachingFrom = 40 })).StatusCode);

        _masterAccess = TatDashboardAccess.Stored;
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Url + "/bands")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync(Url + "/bands", new { minChecks = 8, withinBelow = 15, breachingFrom = 40 })).StatusCode);
    }

    [Fact]
    public async Task The_saved_bands_are_read_back()
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings;"] = _ =>
        [
            new { SettingKey = TatAgencyBands.LowVolumeKey, SettingValue = "3" }, new { SettingKey = TatAgencyBands.WithinKey, SettingValue = "10" },
            new { SettingKey = TatAgencyBands.BreachingKey, SettingValue = "30" },
        ];
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        var b = json.GetProperty("insights").GetProperty("bands");
        Assert.Equal((3, 10, 30), (b.GetProperty("minChecks").GetInt32(), b.GetProperty("withinBelow").GetInt32(), b.GetProperty("breachingFrom").GetInt32()));
    }
}
