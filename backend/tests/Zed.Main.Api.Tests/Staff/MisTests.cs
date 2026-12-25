using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Mis;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-03 (approved MIS module): periods, targets, RAG, projection, snapshot, mail, who may open it, and the pages' APIs.</summary>
public sealed class MisTests : IDisposable
{
    private const string Dash = "/api/staff/mis-dashboard";
    private const string Targets = "/api/staff/mis-targets";
    private const string My = "/api/staff/mis-my";
    private readonly TestHost _host = new();
    private string? _masterAccess;
    private string? _masterStates;
    private string? _superScreens;
    private int? _ownerOf;
    private readonly List<object> _snapshots = [];
    private readonly List<object> _targets = [];

    public MisTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = _masterStates }]
            : [new { DashboardAccess = (string?)null, DashboardStates = (string?)null }];
        q[DashboardAdmins.ScreensSql] = _ => [new { ScreenAccess = _superScreens }];
        // 2026-12-12 (approved Dashboards panel): the dashboards come from the login types; the panel starts from the logins' own ticks.
        q[DashboardTypeAccess.StartSql] = _ => [new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = _masterAccess }, new { RoleId = 10, ScreenAccess = _superScreens, DashboardAccess = (string?)null }];
        q[MisAccess.OwnerSql] = args => _ownerOf is { } id && FakeSql.Arg(args, "UserId") == "MASTER1" ? [new { OwnerId = id }] : [];
        q[MisStore.GoalsSql] = _ => [new { GoalId = 1, Code = "GROW", Name = "Grow registrations", SortOrder = 1, IsActive = true }];
        q[MisStore.IndicatorsSql] = _ =>
        [
            new { IndicatorId = 1, GoalId = 1, Code = "REG", Name = "Registrations", Kind = "System", Measure = "registrations", Unit = "Count", TargetScope = "National",
                  OwnerId = (int?)5, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true },
            new { IndicatorId = 2, GoalId = 1, Code = "EVENTS", Name = "Awareness events", Kind = "Owner", Measure = (string?)null, Unit = "Count", TargetScope = "State",
                  OwnerId = (int?)5, GreenAt = 100m, AmberAt = 80m, SortOrder = 2, IsActive = true },
        ];
        q[MisStore.OwnersSql] = _ => [new { OwnerId = 5, UserId = "MASTER1", Name = "Asha Rao", Designation = "Director", Email = "asha@zed.test", MobileNo = "9876543210", IsActive = true }];
        q[MisStore.SnapshotsSql] = _ => _snapshots;
        q[MisTargetsController.InsertOwnerSql] = _ => [new { Id = 9 }];
        q[MisStore.TargetsSql] = _ => _targets;
        q[MisMeasures.All.Single(m => m.Code == "registrations").Parts[0].Sql] = _ =>
            [new { MonthStart = MisPeriod.MonthStart(DateTime.Today), StateCode = "9", Value = 12m }, new { MonthStart = MisPeriod.MonthStart(DateTime.Today), StateCode = "27", Value = 3m }];
    }

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> SignInAsync(string userId)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, userId);
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private static MisStore.IndicatorRow Ind(int id, string kind = "System", string scope = "National", string? measure = "registrations", int? owner = null,
        decimal green = 100, decimal amber = 80) =>
        new() { IndicatorId = id, GoalId = 1, Code = "I" + id, Name = "Indicator " + id, Kind = kind, Measure = kind == "System" ? measure : null, Unit = "Count",
                TargetScope = scope, OwnerId = owner, GreenAt = green, AmberAt = amber, IsActive = true };

    private static MisStore.TargetRow T(int ind, string type, int no, decimal value, string state = "", int fy = 2026) =>
        new() { IndicatorId = ind, FyStart = (short)fy, StateCode = state, PeriodType = type, PeriodNo = (byte)no, Target = value };

    // ------------------------------------------------------------------ periods

    [Fact]
    public void The_financial_year_runs_from_april_to_march()
    {
        Assert.Equal(2026, MisPeriod.FyOf(new DateTime(2026, 4, 1)));
        Assert.Equal(2025, MisPeriod.FyOf(new DateTime(2026, 3, 31)));
        Assert.Equal(1, MisPeriod.FyMonthNo(new DateTime(2026, 4, 9)));
        Assert.Equal(12, MisPeriod.FyMonthNo(new DateTime(2027, 3, 9)));
        Assert.Equal(4, MisPeriod.QuarterOf(12));
        var q3 = new MisPeriod(MisPeriod.Quarter, 2026, 3);
        Assert.Equal(new DateTime(2026, 10, 1), q3.From);
        Assert.Equal(new DateTime(2027, 1, 1), q3.To);
        Assert.Equal("Q3 FY 2026-27 (Oct–Dec 2026)", q3.Label);
        Assert.Equal("FY 2026-27", new MisPeriod(MisPeriod.Year, 2026, 0).Label);
        Assert.Equal(12, new MisPeriod(MisPeriod.Year, 2026, 0).Months.Count);
        Assert.Equal("Dec 2026", MisPeriod.OfMonth(new DateTime(2026, 12, 3)).Label);
        Assert.Null(MisPeriod.Parse("Quarter", 2026, 5));
        Assert.Null(MisPeriod.Parse("Week", 2026, 1));
        Assert.Equal(new MisPeriod(MisPeriod.Month, 2026, 9), MisPeriod.Parse("month", 2026, 9));
    }

    // ------------------------------------------------------------------ targets

    [Fact]
    public void A_year_without_a_split_is_spread_evenly_and_a_split_is_kept()
    {
        var book = new MisTargetBook([
            T(1, "Year", 0, 1200),
            T(2, "Year", 0, 1000), T(2, "Quarter", 1, 100), T(2, "Quarter", 2, 200), T(2, "Quarter", 3, 300), T(2, "Quarter", 4, 400),
            T(3, "Year", 0, 120), .. Enumerable.Range(1, 12).Select(m => T(3, "Month", m, m)),
        ]);
        Assert.Equal(300, book.Of(1, new MisPeriod(MisPeriod.Quarter, 2026, 2), ""));
        Assert.Equal(100, book.Of(1, new MisPeriod(MisPeriod.Month, 2026, 7), ""));
        Assert.Equal(300, book.Of(2, new MisPeriod(MisPeriod.Quarter, 2026, 3), ""));
        Assert.Equal(100, book.Of(2, new MisPeriod(MisPeriod.Month, 2026, 7), ""));   // a third of Q3
        Assert.Equal(15, book.Of(3, new MisPeriod(MisPeriod.Quarter, 2026, 2), ""));   // months 4 + 5 + 6
        Assert.Equal(9, book.Of(3, new MisPeriod(MisPeriod.Month, 2026, 9), ""));
        Assert.Null(book.Of(4, new MisPeriod(MisPeriod.Year, 2026, 0), ""));
        Assert.Null(book.Of(1, new MisPeriod(MisPeriod.Year, 2025, 0), ""));
    }

    [Fact]
    public void A_state_indicator_adds_up_its_states_and_a_national_one_is_for_all_india_only()
    {
        var book = new MisTargetBook([T(1, "Year", 0, 500), T(2, "Year", 0, 120, "9"), T(2, "Year", 0, 60, "27")]);
        var year = new MisPeriod(MisPeriod.Year, 2026, 0);
        Assert.Equal(500, book.For(Ind(1), year, null));
        Assert.Null(book.For(Ind(1), year, ["9"]));
        Assert.Equal(180, book.For(Ind(2, scope: "State"), year, null));
        Assert.Equal(60, book.For(Ind(2, scope: "State"), year, ["27", "33"]));
        Assert.Null(book.For(Ind(2, scope: "State"), year, ["33"]));
    }

    [Fact]
    public void The_rag_follows_the_indicators_limits()
    {
        Assert.Equal(MisRag.Green, MisRag.Of(100, 100, 80));
        Assert.Equal(MisRag.Amber, MisRag.Of(99.9m, 100, 80));
        Assert.Equal(MisRag.Amber, MisRag.Of(80, 100, 80));
        Assert.Equal(MisRag.Red, MisRag.Of(79.9m, 100, 80));
        Assert.Equal(MisRag.Green, MisRag.Of(90, 90, 70));
        Assert.Null(MisRag.Of(null, 100, 80));
        Assert.Equal(33.3m, MisRag.Percent(1, 3));
        Assert.Null(MisRag.Percent(5, 0));
        Assert.Null(MisRag.Percent(null, 10));
    }

    [Fact]
    public void The_projection_is_the_current_pace_to_the_periods_end()
    {
        var q = new MisPeriod(MisPeriod.Quarter, 2026, 3);   // Oct–Dec 2026: 92 days
        Assert.Equal(276, MisScorecard.Projection(q, new DateTime(2026, 11, 15), 138, system: true, monthsEntered: 0));   // 46 days gone
        Assert.Equal(30, MisScorecard.Projection(q, new DateTime(2026, 12, 3), 20, system: false, monthsEntered: 2));
        Assert.Null(MisScorecard.Projection(q, new DateTime(2026, 12, 3), 20, system: false, monthsEntered: 0));
        Assert.Equal(50, MisScorecard.Projection(q, new DateTime(2027, 2, 1), 50, system: true, monthsEntered: 0));      // ended
        Assert.Null(MisScorecard.Projection(q, new DateTime(2026, 9, 1), 0, system: true, monthsEntered: 0));           // not started
    }

    // ------------------------------------------------------------------ scorecard and snapshot

    private static MisStore.Definitions Defs(params MisStore.IndicatorRow[] indicators) => new(
        [new MisStore.GoalRow { GoalId = 1, Code = "G", Name = "Goal", IsActive = true }], indicators,
        [new MisStore.OwnerRow { OwnerId = 5, Name = "Asha Rao", Email = "asha@zed.test", IsActive = true }, new MisStore.OwnerRow { OwnerId = 6, Name = "No Mail", IsActive = true }]);

    [Fact]
    public void The_scorecard_counts_a_frozen_month_with_its_frozen_target_and_states_for_a_scoped_viewer()
    {
        var sep = new DateTime(2026, 9, 1);
        var oct = new DateTime(2026, 10, 1);
        var figures = MisFigures.Of([
            ((1, sep), new MisCell(new Dictionary<string, decimal> { ["9"] = 6, ["27"] = 4 }, 11, true, new Dictionary<string, decimal?> { [""] = 20 })),
            ((1, oct), new MisCell(new Dictionary<string, decimal> { ["9"] = 2 }, 2, false)),
            ((2, sep), MisFigures.OwnerCell([new MisStore.EntryRow { IndicatorId = 2, MonthStart = sep, StateCode = "9", Achieved = 3 }])),
        ]);
        var defs = Defs(Ind(1, owner: 5), Ind(2, kind: "Owner", scope: "State", owner: 6));
        var book = new MisTargetBook([T(1, "Year", 0, 240), T(2, "Year", 0, 24, "9")]);
        var month = MisScorecard.Build(defs, book, figures, new MisPeriod(MisPeriod.Month, 2026, 6), null, new DateTime(2026, 12, 3));
        Assert.Equal(11, month[0].Achieved);
        Assert.Equal(20, month[0].Target);            // the frozen target, not 240 / 12
        Assert.Equal(55, month[0].Percent);
        Assert.Equal(MisRag.Red, month[0].Rag);
        Assert.True(month[0].Frozen);
        Assert.Equal(3, month[1].Achieved);

        var q2 = MisScorecard.Build(defs, book, figures, new MisPeriod(MisPeriod.Quarter, 2026, 2), ["9"], new DateTime(2026, 12, 3));
        Assert.Equal(6, q2[0].Achieved);              // Jul, Aug: none (system: 0); Sep: state 9
        Assert.Null(q2[0].Target);                    // a national target is not shown to a state viewer
        Assert.Equal(6, q2[1].Target);                // state 9's year / 4
        var q3 = MisScorecard.Build(defs, book, figures, new MisPeriod(MisPeriod.Quarter, 2026, 3), null, new DateTime(2026, 10, 10));
        Assert.Null(q3[0].Trend[1].Achieved);         // November not reached yet
        Assert.Null(q3[1].Achieved);                  // nothing entered
    }

    [Fact]
    public void The_snapshot_keeps_each_state_and_the_national_figure_with_the_months_targets()
    {
        var oct = new DateTime(2026, 10, 1);
        var counted = new MisMeasures.Result(new Dictionary<string, IReadOnlyList<MisCount>>
        {
            ["registrations"] = [new MisCount(oct, "9", 4), new MisCount(oct, "", 1)],
        }, []);
        var values = MisSnapshotter.Values([Ind(1), Ind(2, kind: "Owner", scope: "State")], counted,
            [new MisStore.EntryRow { IndicatorId = 2, MonthStart = oct, StateCode = "27", Achieved = 2 }],
            new MisTargetBook([T(1, "Year", 0, 120), T(2, "Year", 0, 12, "27")]), oct);
        Assert.Contains(values, v => v is { IndicatorId: 1, StateCode: "9", Achieved: 4, Target: null });
        Assert.Contains(values, v => v is { IndicatorId: 1, StateCode: "", Achieved: 5, Target: 10 });
        Assert.Contains(values, v => v is { IndicatorId: 2, StateCode: "27", Achieved: 2, Target: 1 });
        Assert.Contains(values, v => v is { IndicatorId: 2, StateCode: "", Achieved: 2 });
        var sql = MisStore.SaveSnapshotSql(values);
        Assert.StartsWith("SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.MisSnapshots", sql);
        Assert.Contains("(@Id, 1, '', 5, 10, NULL)", sql);
        Assert.EndsWith("COMMIT; SELECT @Id AS SnapshotId;", sql);
        Assert.Throws<ArgumentException>(() => MisStore.SaveSnapshotSql([new MisStore.SnapshotValueRow { IndicatorId = 1, StateCode = "9'; --", Achieved = 1 }]));
    }

    [Fact]
    public async Task A_month_is_not_frozen_while_a_database_cannot_be_read()
    {
        var sql = new FakeSql();
        sql.Queries[MisStore.GoalsSql] = _ => [new { GoalId = 1, Code = "G", Name = "Goal", SortOrder = 1, IsActive = true }];
        sql.Queries[MisStore.IndicatorsSql] = _ => [new { IndicatorId = 1, GoalId = 1, Code = "HH", Name = "Handholding", Kind = "System", Measure = "handholding-enrolments",
            Unit = "Count", TargetScope = "National", OwnerId = (int?)null, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true }];
        var today = new DateTime(2026, 12, 3);
        var r = await MisSnapshotter.FreezeAsync(sql, d => d == MisDatabase.Main ? sql : null, new DateTime(2026, 11, 1), "Zed.Jobs", today, NullLogger.Instance, default);
        Assert.Equal(MisSnapshotter.Outcome.Unavailable, r.Outcome);
        Assert.DoesNotContain(sql.Calls, c => c.Name.StartsWith("SET XACT_ABORT ON", StringComparison.Ordinal));
        Assert.Equal(MisSnapshotter.Outcome.NotPast, (await MisSnapshotter.FreezeAsync(sql, _ => sql, new DateTime(2026, 12, 1), "x", today, NullLogger.Instance, default)).Outcome);

        sql.Queries[MisStore.SnapshotsSql] = _ => [new { SnapshotId = 3, MonthStart = new DateTime(2026, 11, 1), FrozenOn = today, FrozenBy = "ADMIN1", MailedOn = (DateTime?)null }];
        Assert.Equal(MisSnapshotter.Outcome.AlreadyFrozen, (await MisSnapshotter.FreezeAsync(sql, _ => sql, new DateTime(2026, 11, 1), "x", today, NullLogger.Instance, default)).Outcome);
    }

    [Fact]
    public void The_monthly_mail_goes_to_owners_with_an_email_and_follows_the_admins_template()
    {
        var defs = Defs(Ind(1, owner: 5), Ind(2, owner: 6));
        var figures = MisFigures.Of([((1, new DateTime(2026, 11, 1)), new MisCell(new Dictionary<string, decimal>(), 9, true))]);
        var month = new MisPeriod(MisPeriod.Month, 2026, 8);
        var rows = MisScorecard.Build(defs, new MisTargetBook([T(1, "Year", 0, 120)]), figures, month, null, new DateTime(2026, 12, 3));
        var mails = MisMonthlyMail.Build(defs, rows, month, null);
        var mail = Assert.Single(mails);   // the owner without an e-mail gets none
        Assert.Equal("asha@zed.test", mail.To);
        Assert.Contains("Nov 2026", mail.Subject);
        Assert.Contains("Indicator 1", mail.Body);
        Assert.Contains("Watch", mail.Body);   // 9 of 10: amber

        var custom = MisMonthlyMail.Build(defs, rows, month, new EmailTemplateOverride(MisMonthlyMail.TemplateKey, true,
            "MIS {{Month}} for {{OwnerName}}", "<p>{{IndicatorCount}} indicator(s)</p>{{StandardBody}}", null, null));
        Assert.Equal("MIS Nov 2026 for Asha Rao", custom[0].Subject);
        Assert.StartsWith("<p>1 indicator(s)</p>", custom[0].Body);
        Assert.Contains("Indicator 1", custom[0].Body);
    }

    // ------------------------------------------------------------------ access

    private static ZedUser User(int role, string[]? subRoles = null, string? screens = null, bool sub = false, string[]? routes = null) =>
        new("U1", "U", role, null, null, null, null, SubRoles: subRoles ?? [], Screens: screens, ActingUserId: sub ? "SUB1" : null, PermissionRoutes: routes);

    [Fact]
    public void Who_may_view_and_edit_follows_the_viewer_model()
    {
        Assert.True(MisAccess.CanView(User(1)) && MisAccess.CanEdit(User(1)));
        Assert.True(MisAccess.CanView(User(10)) && MisAccess.CanEdit(User(10)));   // every screen (NULL)
        Assert.True(MisAccess.CanView(User(10, screens: "main:mis-dashboard")));
        Assert.False(MisAccess.CanEdit(User(10, screens: "main:mis-dashboard")));
        Assert.False(MisAccess.CanView(User(7)));
        Assert.True(MisAccess.CanView(User(7, [MisAccess.ViewSubRole])));
        Assert.False(MisAccess.CanEdit(User(7, [MisAccess.ViewSubRole])));
        Assert.True(MisAccess.CanEdit(User(7, [MisAccess.EditSubRole])));
        Assert.False(MisAccess.CanView(User(7, [MisAccess.ViewSubRole], sub: true, routes: [])));
        Assert.True(MisAccess.CanView(User(7, [MisAccess.ViewSubRole], sub: true, routes: [MisAccess.DashboardRoute])));
        Assert.False(MisAccess.CanView(User(2)));
        Assert.False(MisAccess.IsOwner(User(7, [MisAccess.OwnerSubRole], sub: true)));
        Assert.True(MisAccess.IsOwner(User(6, [MisAccess.OwnerSubRole])));
        Assert.True(MisAccess.HasTick("main:tat-dashboard,main:mis-edit", DashboardScreens.MisEdit));
        Assert.False(MisAccess.HasTick("main:tat-dashboard", DashboardScreens.MisDashboard));

        var limited = User(10, screens: "main:mis-dashboard");
        Assert.True(DashboardScreens.Allows(limited, PortalSystem.Main, Dash + "/notes/1"));
        Assert.False(DashboardScreens.Allows(limited, PortalSystem.Main, Targets));
        Assert.True(DashboardScreens.Allows(limited, PortalSystem.Main, My));
        Assert.Equal(["/staff/mis-dashboard", "/staff/mis-report"], DashboardScreens.Routes(limited));
        Assert.True(IncentivesAdmins.Allows("GET", Dash, false, PortalSystem.Main));
        Assert.False(IncentivesAdmins.Allows("GET", My, true, PortalSystem.Main));
        Assert.Contains(MisAccess.DashboardRoute, IncentivesAdmins.Routes(PortalSystem.Main, false, MisAccess.Routes([MisAccess.ViewSubRole])));
    }

    [Fact]
    public void The_operation_admins_get_the_mis_screens_only_from_an_owner_that_has_them()
    {
        static IEnumerable<string> Keys(params string[] subRoles) =>
            SubUserPermissions.For((int)UserRole.MasterAdmin, subRoles, PortalSystem.Main).Select(p => p.Key).Where(k => k.StartsWith("mis-", StringComparison.Ordinal));
        Assert.Empty(Keys());
        Assert.Equal(["mis-dashboard"], Keys(MisAccess.ViewSubRole));
        Assert.Equal(["mis-dashboard", "mis-targets"], Keys(MisAccess.ViewSubRole, MisAccess.EditSubRole));
        Assert.Equal(["mis-targets"], Keys(IncentivesAdmins.SubRole, MisAccess.EditSubRole));
        // 2026-12-06: the Consultancy and Surveillance Master Admin's MIS dashboard (read only): the dashboard, never the targets.
        Assert.Equal(["mis-dashboard"], SubUserPermissions.For((int)UserRole.MasterAdmin, [MisAccess.ViewSubRole, MisAccess.EditSubRole], PortalSystem.Consultancy)
            .Select(p => p.Key).Where(k => k.StartsWith("mis-", StringComparison.Ordinal)));
        Assert.Equal(["mis-dashboard"], SubUserPermissions.For((int)UserRole.MasterAdmin, [MisAccess.ViewSubRole, MisAccess.EditSubRole], PortalSystem.Surveillance)
            .Select(p => p.Key).Where(k => k.StartsWith("mis-", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_indicator_and_its_targets_are_checked()
    {
        var defs = Defs();
        MisTargetsController.IndicatorRequest Req(string kind = "System", string? measure = "registrations", decimal? green = null, decimal? amber = null, string scope = "National") =>
            new(1, "reg_new", "New registrations", kind, measure, "Count", scope, 5, green, amber, 1);
        var (ok, problem) = MisTargetsController.ValidateIndicator(Req(), defs);
        Assert.Null(problem);
        Assert.Equal("REG_NEW", ok!.Code);
        Assert.Equal(100, ok.GreenAt);
        Assert.Equal(80, ok.AmberAt);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req(measure: "unknown"), defs).Problem);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req(green: 80, amber: 90), defs).Problem);
        Assert.Null(MisTargetsController.ValidateIndicator(Req(kind: "Owner", measure: "registrations"), defs).Values!.Measure);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req(scope: "District"), defs).Problem);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req() with { Code = "1BAD" }, defs).Problem);

        var sql = MisTargetsController.SaveTargetsSql(7, 2026, "9", MisPeriod.Quarter, [10, 20, 30, 40.5m]);
        Assert.Contains("DELETE FROM dbo.MisTargets WHERE IndicatorId = 7 AND FyStart = 2026 AND StateCode = '9';", sql);
        Assert.Contains("(7, 2026, '9', 'Year', 0, 100.5, @By)", sql);
        Assert.Contains("(7, 2026, '9', 'Quarter', 4, 40.5, @By)", sql);
        Assert.DoesNotContain("INSERT", MisTargetsController.SaveTargetsSql(7, 2026, "", MisPeriod.Year, []));
        var states = MisTargetsController.StatesOf([T(7, "Year", 0, 100), .. Enumerable.Range(1, 4).Select(n => T(7, "Quarter", n, 25))]);
        Assert.Equal("Quarter", states[0].Split);
        Assert.Equal([25m, 25m, 25m, 25m], states[0].Values);
    }

    // ------------------------------------------------------------------ the pages' APIs

    [Fact]
    public async Task The_admin_sees_the_scorecard_heat_map_and_notes()
    {
        _targets.Add(new { IndicatorId = 1, FyStart = (short)MisPeriod.FyOf(DateTime.Today), StateCode = "", PeriodType = "Year", PeriodNo = (byte)0, Target = 1200m });
        _host.Sql.Queries[MisStore.LatestNotesSql] = _ => [new { NoteId = 4, IndicatorId = 2, MonthStart = MisPeriod.MonthStart(DateTime.Today), Note = "Slow month",
            Action = (string?)null, EnteredBy = "OWNER1", EnteredByName = (string?)null, OnBehalf = false, EnteredOn = DateTime.Today }];
        var client = await SignInAsync("ADMIN1");
        var r = await client.GetAsync($"{Dash}?type=Month&fy={MisPeriod.FyOf(DateTime.Today)}&no={MisPeriod.FyMonthNo(DateTime.Today)}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        var rows = json.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(15, rows[0].GetProperty("achieved").GetDecimal());
        Assert.Equal(100, rows[0].GetProperty("target").GetDecimal());
        Assert.Equal("Asha Rao", rows[0].GetProperty("ownerName").GetString());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("achieved").ValueKind);
        Assert.Contains(json.GetProperty("heat").GetProperty("cells").EnumerateArray(), c => c.GetProperty("stateCode").GetString() == "9" && c.GetProperty("achieved").GetDecimal() == 12);
        Assert.True(json.GetProperty("canEdit").GetBoolean());
        // Each note says its indicator (the page puts it on that row).
        Assert.Equal(2, json.GetProperty("notes")[0].GetProperty("indicatorId").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Dash + "?type=Quarter&fy=2026&no=9")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Dash + "/notes/2")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Targets)).StatusCode);
        // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the Owner list is the goal's.
        static string[] Owners(JsonElement x) => x.GetProperty("options").GetProperty("owners").EnumerateArray().Select(o => o.GetProperty("code").GetString()!).ToArray();
        Assert.Equal(["5"], Owners(json));
        Assert.Equal(["5"], Owners(JsonDocument.Parse(await client.GetStringAsync(Dash + "?goal=1")).RootElement));
        Assert.Empty(Owners(JsonDocument.Parse(await client.GetStringAsync(Dash + "?goal=2")).RootElement));
    }

    [Fact]
    public async Task A_master_admin_needs_the_admins_ticks_and_sees_its_states_only()
    {
        var client = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Dash)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Targets)).StatusCode);

        _masterAccess = "main:tat-dashboard,main:mis-dashboard";
        _masterStates = "27";
        // 2026-12-25: counted over its own agencies' units.
        OwnAgencies.Are(_host, "MASTER1", ["AGENCY1"], "ZEDUP", "ZEDMH");
        _host.Sql.Queries[MisMeasures.All.Single(m => m.Code == "registrations").Parts[0].UnitSql] = _ =>
        [
            new { MonthStart = MisPeriod.MonthStart(DateTime.Today), ZedId = "ZEDUP", BaseId = "ZEDUP", StateCode = "9", Value = 12m },
            new { MonthStart = MisPeriod.MonthStart(DateTime.Today), ZedId = "ZEDMH", BaseId = "ZEDMH", StateCode = "27", Value = 3m },
        ];
        client = await SignInAsync("MASTER1");
        var json = JsonDocument.Parse(await client.GetStringAsync($"{Dash}?type=Month&fy={MisPeriod.FyOf(DateTime.Today)}&no={MisPeriod.FyMonthNo(DateTime.Today)}")).RootElement;
        Assert.Equal(3, json.GetProperty("rows")[0].GetProperty("achieved").GetDecimal());   // Maharashtra only
        Assert.Equal(["27"], json.GetProperty("heat").GetProperty("states").EnumerateArray().Select(s => s.GetProperty("code").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Dash + "?state=9")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Targets)).StatusCode);
        var me = JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString();
        Assert.Contains(MisAccess.ViewSubRole, me);
        Assert.DoesNotContain(MisAccess.EditSubRole, me);

        _masterAccess = "main:mis-edit";
        client = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Targets)).StatusCode);
        var settings = await client.PutAsJsonAsync(Targets + "/settings", new { monthlyMail = true, freezeDay = 2 });
        Assert.Equal(HttpStatusCode.Forbidden, settings.StatusCode);   // the Admin's only
    }

    /// <summary>
    /// 2026-12-25 (the user: "respective users can see their respective analytics ... Similarly for MIS also"): a Master Admin its own
    /// agencies' achieved figures without the programme's targets; with "Show all agencies" (allowed) its module's figures and targets.
    /// </summary>
    [Fact]
    public async Task A_master_admin_sees_its_own_part_of_its_modules_indicators()
    {
        var month = MisPeriod.MonthStart(DateTime.Today);
        _host.Sql.Queries[MisMeasures.All.Single(m => m.Code == "registrations").Parts[0].UnitSql] = _ =>
        [
            new { MonthStart = month, ZedId = "ZEDOWN", BaseId = "ZEDOWN", Agencies = (string?)null, StateCode = "9", Value = 1m },
            new { MonthStart = month, ZedId = "ZEDOTHER", BaseId = "ZEDOTHER", Agencies = (string?)null, StateCode = "9", Value = 1m },
            new { MonthStart = month, ZedId = "ZEDNEW", BaseId = "ZEDNEW", Agencies = "", StateCode = "27", Value = 1m },   // no application yet
        ];
        _targets.Add(new { IndicatorId = 1, FyStart = (short)MisPeriod.FyOf(DateTime.Today), StateCode = "", PeriodType = "Year", PeriodNo = (byte)0, Target = 1200m });
        var ticks = "MasterAdmin:mis";
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [new { SettingKey = DashboardTypeAccess.Setting, SettingValue = ticks }];
        OwnAgencies.Are(_host, "MASTER1", ["AGENCY1"], "ZEDOWN|Bronze");
        var client = await SignInAsync("MASTER1");
        var url = $"{Dash}?type=Month&fy={MisPeriod.FyOf(DateTime.Today)}&no={MisPeriod.FyMonthNo(DateTime.Today)}";
        async Task<JsonElement> Get(string more = "") => JsonDocument.Parse(await client.GetStringAsync(url + more)).RootElement;
        var json = await Get("&all=true");   // not allowed: its own
        Assert.True(json.GetProperty("part").GetBoolean());
        var row = json.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "REG");
        Assert.Equal(2, row.GetProperty("achieved").GetDecimal());
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (row.GetProperty("target").ValueKind, row.GetProperty("rag").ValueKind));
        Assert.True((JsonDocument.Parse(await client.GetStringAsync(Dash + "/cards")).RootElement).GetProperty("part").GetBoolean());

        ticks = "MasterAdmin:mis,MasterAdmin:all";
        await _host.Services.GetRequiredService<Zed.Core.Data.IPortalSettings>().SetAsync("Test.Unused", null, "TEST");
        json = await Get("&all=true");
        Assert.False(json.GetProperty("part").GetBoolean());
        row = json.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "REG");
        Assert.Equal((15m, 100m), (row.GetProperty("achieved").GetDecimal(), row.GetProperty("target").GetDecimal()));
    }

    [Fact]
    public void Each_module_has_its_own_indicators_and_levels()
    {
        var defs = new MisStore.Definitions([new() { GoalId = 1, IsActive = true }, new() { GoalId = 2, IsActive = true }],
        [
            Ind(1, measure: "certificates-silver"), Ind(2, measure: "certificates-gold"), Ind(3, measure: "handholding-completions"), Ind(4, measure: "surveillance-done"),
            Ind(5, measure: "incentives-paid"), Ind(6, measure: "fees-collected"), Ind(7, measure: "tat-within"), Ind(8, kind: "Owner"),
            Ind(9, measure: "handholding-enrolments", owner: 5),
        ], [new() { OwnerId = 5, UserId = "MASTER1" }]);
        int[] Of(string module, string? user = null, params string[] levels) =>
            new MisReach(module, user, new LoginScope(null, levels, []), null, null).Of(defs).Indicators.Select(i => i.IndicatorId).ToArray();
        Assert.Equal([1, 2, 6, 7, 8], Of("Assessment"));
        Assert.Equal([3, 6, 7, 8, 9], Of("Handholding"));
        Assert.Equal([4, 6, 7, 8], Of("Surveillance"));
        Assert.Equal([5, 7, 8], Of("Incentives"));
        Assert.Equal([1, 6, 7, 8], Of("Assessment", null, "Silver"));
        Assert.Contains(9, Of("Assessment", "MASTER1"));   // it is the owner of that one

        // The whole programme's target only beside the whole figure.
        var silver = new MisReach("Assessment", null, new LoginScope(null, ["Silver"], []), null, null);
        Assert.True(silver.Whole(defs.Indicators[0]));
        Assert.False(silver.Whole(defs.Indicators[5]));   // fees: its module's part of three
        Assert.False(new MisReach("Assessment", null, new LoginScope("Services", [], []), new HashSet<string>(), null).Whole(defs.Indicators[0]));
    }

    [Fact]
    public async Task A_dashboard_admin_needs_the_screens()
    {
        _superScreens = "main:tat-dashboard";
        var client = await SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Dash)).StatusCode);
        _superScreens = "main:mis-dashboard";
        client = await SignInAsync("SUPER1");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Dash)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Targets)).StatusCode);
        var agency = await SignInAsync("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync(Dash)).StatusCode);
    }

    [Fact]
    public async Task An_owner_enters_its_values_and_notes_on_my_targets()
    {
        var client = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(My)).StatusCode);

        _ownerOf = 5;
        client = await SignInAsync("MASTER1");
        Assert.Contains(MisAccess.OwnerSubRole, JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString());
        var json = JsonDocument.Parse(await client.GetStringAsync(My)).RootElement;
        Assert.Equal("Asha Rao", json.GetProperty("owner").GetProperty("name").GetString());
        Assert.Equal(2, json.GetProperty("indicators").GetArrayLength());

        var month = DateTime.Today.ToString("yyyy-MM");
        HttpContent Form(string m, string state, string achieved) => new MultipartFormDataContent
        {
            { new StringContent(m), "month" }, { new StringContent(state), "stateCode" }, { new StringContent(achieved), "achieved" }, { new StringContent("Two camps"), "remark" },
        };
        var ok = await client.PutAsync(My + "/entries/2", Form(month, "9", "2"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = _host.Sql.Calls.Last(c => c.Name == MisWrites.SaveEntrySql);
        Assert.Equal("9", FakeSql.Arg(saved.Args, "StateCode"));
        Assert.Equal("False", FakeSql.Arg(saved.Args, "OnBehalf"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(My + "/entries/1", Form(month, "", "2"))).StatusCode);   // counted by the portal
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(My + "/entries/2", Form(DateTime.Today.AddMonths(1).ToString("yyyy-MM"), "9", "1"))).StatusCode);

        var last = MisPeriod.MonthStart(DateTime.Today).AddMonths(-1);
        _snapshots.Add(new { SnapshotId = 1, MonthStart = last, FrozenOn = DateTime.Today, FrozenBy = "Zed.Jobs", MailedOn = (DateTime?)null });
        var frozen = await client.PutAsync(My + "/entries/2", Form(last.ToString("yyyy-MM"), "9", "1"));
        Assert.Equal(HttpStatusCode.BadRequest, frozen.StatusCode);
        Assert.Contains("frozen", await frozen.Content.ReadAsStringAsync());

        var note = await client.PutAsJsonAsync(My + "/notes/1", new { month, note = "Slow month", action = "Two district camps" });
        Assert.Equal(HttpStatusCode.OK, note.StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == MisWrites.SaveNoteSql && FakeSql.Arg(c.Args, "Note") == "Slow month");

        // The values-and-notes panel reads the year's history of the owner's own indicators only.
        var history = JsonDocument.Parse(await client.GetStringAsync(My + "/entries/2")).RootElement;
        Assert.Equal(JsonValueKind.Array, history.GetProperty("entries").ValueKind);
        Assert.Equal(MisPeriod.FyOf(last) == MisPeriod.FyOf(DateTime.Today) ? 1 : 0, history.GetProperty("frozenMonths").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(My + "/entries/99")).StatusCode);
    }

    [Fact]
    public async Task The_admin_saves_targets_settings_and_cannot_freeze_the_current_month()
    {
        var client = await SignInAsync("ADMIN1");
        var bad = await client.PutAsJsonAsync(Targets + "/targets/1", new { fyStart = 2026, stateCode = "", split = "Quarter", values = new[] { 1, 2 } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync(Targets + "/targets/1", new { fyStart = 2026, stateCode = "9", split = "Year", values = new[] { 1 } })).StatusCode);   // national
        var ok = await client.PutAsJsonAsync(Targets + "/targets/2", new { fyStart = 2026, stateCode = "09", split = "Quarter", values = new[] { 1, 2, 3, 4 } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains("(2, 2026, '9', 'Year', 0, 10, @By)", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Targets + "/settings", new { monthlyMail = true, freezeDay = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Targets + "/settings", new { monthlyMail = true, freezeDay = 31 })).StatusCode);
        var freeze = await client.PostAsJsonAsync(Targets + "/freeze", new { month = DateTime.Today.ToString("yyyy-MM") });
        Assert.Equal(HttpStatusCode.BadRequest, freeze.StatusCode);

        var owner = await client.PostAsJsonAsync(Targets + "/owners", new { name = "No Login", designation = "Officer" });
        Assert.Equal(HttpStatusCode.BadRequest, owner.StatusCode);   // needs an e-mail for the monthly mail
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Targets + "/owners", new { name = "No Login", email = "officer@zed.test", mobileNo = "9876543210" })).StatusCode);
    }
}
