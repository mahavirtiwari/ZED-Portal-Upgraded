using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.FinancialDashboard;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using static Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings;
using S = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSummary;
using Tabs = Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardTabs;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-09 (approved Financial dashboard): the figures (fee subsidies, reimbursements, incentives, payouts; paid / sanctioned / pending;
/// the financial year and period), the Admin's settings, and who may open it (Admin, Dashboard Admin with the tick, Master Admins with
/// the Admin's tick and their states, Ministry its own state, the Incentives Master Admin only reimbursements and incentives).
/// </summary>
public sealed class FinancialDashboardTests : IDisposable
{
    private const string Url = "/api/staff/financial-dashboard";
    private const string Scheme = "PLANTUP";
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0);
    private readonly TestHost _host = new();
    private string? _masterAccess;
    private string? _masterStates;
    private string? _superScreens;
    private string? _masterScreenAccess;
    private string? _ministryAccess;
    private readonly Dictionary<string, string> _settings = new();

    public FinancialDashboardTests()
    {
        UsersMastersLogin.Setup(_host);
        // A state-bound Ministry login (Uttar Pradesh, LGD 9).
        var users = _host.Sql.Procs["SP_GET_USER_DETAILS"];
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") is { } id && id.Equals("MIN1", StringComparison.OrdinalIgnoreCase)
            ? FakeSql.Sets([new { UserId = "MIN1", UserName = "Ministry", RoleId = 8, Email = "min1@zed.test", StateCode = "9" }], [new { ERRORMSG = "SUCCESS" }])
            : users(args);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") switch
        {
            "7" => [new { DashboardAccess = _masterAccess, DashboardStates = _masterStates }],
            "8" => [new { DashboardAccess = _ministryAccess, DashboardStates = (string?)null }],
            _ => [new { DashboardAccess = (string?)null, DashboardStates = (string?)null }],
        };
        q[DashboardAdmins.ScreensSql] = _ => [new { ScreenAccess = _superScreens }];
        q[IncentivesAdmins.ScreenAccessSql] = _ => [new IncentivesAdmins.ScreenRow(_masterScreenAccess)];
        // 2026-12-12 (approved Dashboards panel): the dashboards come from the login types; the panel starts from the logins' own ticks.
        q[DashboardTypeAccess.StartSql] = _ =>
        [
            new { RoleId = 7, ScreenAccess = _masterScreenAccess, DashboardAccess = _masterAccess }, new { RoleId = 8, ScreenAccess = (string?)null, DashboardAccess = _ministryAccess },
            new { RoleId = 10, ScreenAccess = _superScreens, DashboardAccess = (string?)null },
        ];
        q["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            _settings.Select(kv => (object)new Zed.Core.Data.PortalSettings.SettingRow(kv.Key, kv.Value)).ToList();
        q[SchemeStore.AllSql] = _ =>
        [
            new { Id = 1L, SchemeCode = Scheme, SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = Scheme, Name = "Plant upgrade" }), Active = true, OrderNo = (int?)1 },
            new { Id = 2L, SchemeCode = "FA", SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = "FA", Name = "Financial Assistance" }), Active = true, OrderNo = (int?)2 },
        ];
        var thisFy = new DateTime(FyOf(DateTime.Today), 4, 1);
        // Main: two fee payments (Uttar Pradesh: govt 10,000 + state 5,000; Maharashtra: govt 20,000).
        q[FinancialDashboardData.FeesSql(PortalSystem.Main)] = _ =>
        [
            new { Id = 1L, ZedId = "ZEDF1", Level = "Bronze", PaidOn = thisFy.AddDays(10), Fee = 20000m, UnitPaid = 5000m, StateShare = 5000m, StateCode = "9", UnitName = "UP Unit" },
            new { Id = 2L, ZedId = "ZEDF2", Level = "Silver", PaidOn = thisFy.AddDays(20), Fee = 25000m, UnitPaid = 5000m, StateShare = 0m, StateCode = "27", UnitName = "MH Unit" },
        ];
        // Main's claims: legacy FA paid (40,000 of 45,000 sanctioned), a direct TU sanctioned not paid, a scheme application paid.
        q[FinancialDashboardData.ClaimsSql] = _ =>
        [
            new { Id = 11L, ZedId = "ZEDF1", SchemeCode = (string?)null, Level = "Bronze", VerificationStatus = 6, Approved = 45000m, PaidAmount = 40000m, Reference = "UTR1",
                  PaidDate = thisFy.AddDays(30), SanctionedOn = thisFy.AddDays(25), StateCode = "9" },
            new { Id = 12L, ZedId = "ZEDF2", SchemeCode = "TU_DIRECT", Level = "Silver", SchemeStatus = "Approved", VerificationStatus = 4, Approved = 250000m,
                  SanctionedOn = thisFy.AddDays(40), StateCode = "27" },
            new { Id = 13L, ZedId = "ZEDF3", SchemeCode = Scheme, Level = "Gold", SchemeStatus = "Paid", VerificationStatus = 6, Approved = 30000m, Reference = "UTR3",
                  PaidDate = thisFy.AddDays(50), SanctionedOn = thisFy.AddDays(45), StateCode = "9" },
        ];
    }

    public void Dispose() => _host.Dispose();

    // ------------------------------------------------------------------ the figures

    private static FinEntry Fee(string module, string zedId, string state, decimal govt, decimal stateShare, DateTime on) =>
        new(module, 1, zedId, "Unit " + zedId, state, null, "Bronze", "Micro", null, null, null, govt, stateShare, true, govt + stateShare, on, true, true, govt + stateShare, on);

    private static FinEntry Claim(string module, string zedId, string state, decimal sanctioned, DateTime sanctionedOn, bool paid = false, bool reference = true,
        decimal? paidAmount = null, DateTime? paidOn = null, string? scheme = null, string level = "Silver") =>
        new(module, 2, zedId, "Unit " + zedId, state, null, level, "Small", null, null, scheme, 0, 0, true, sanctioned, sanctionedOn, paid, reference,
            paid ? paidAmount ?? sanctioned : 0, paid ? paidOn ?? sanctionedOn : null);

    private static readonly IReadOnlyList<ModuleDef> Catalogue = FinancialDashboardSettings.Catalogue([(Scheme, "Plant upgrade")]);

    private static FinSet Set() => new(Now,
    [
        Fee(FeeAssessment, "A", "9", 10000, 5000, new DateTime(2026, 5, 10)),
        Fee(FeeHandholding, "B", "27", 20000, 0, new DateTime(2026, 6, 1)),
        Claim(Fa, "C", "9", 45000, new DateTime(2026, 7, 1), paid: true, reference: false, paidAmount: 40000, paidOn: new DateTime(2026, 8, 1)),
        Claim(Tu, "D", "27", 250000, new DateTime(2026, 9, 1)),
        Claim("scheme:" + Scheme, "E", "9", 30000, new DateTime(2026, 11, 20), paid: true, paidOn: new DateTime(2026, 12, 1), scheme: Scheme),
        Claim(PayoutAgency, "F", "9", 5000, new DateTime(2026, 10, 1)) with { PartyId = "AGY1", PartyName = "Acme Agency" },
        Claim(Fa, "G", "9", 10000, new DateTime(2025, 12, 1), paid: true, paidOn: new DateTime(2026, 1, 10)),
    ], [], true);

    private static FinSettings Defaults(string paidWhen = WhenStatus, Func<ModuleSetting, ModuleSetting>? change = null) =>
        new(Merge(Catalogue, null).Select(m => change?.Invoke(m) ?? m).ToList(), FinancialDashboardSettings.Panels, Lakh, CurrentFy, paidWhen);

    private static FinFilter F(string? fy = "2026-27", string? period = null, string? measure = null, string? module = null, string? state = null) =>
        S.Filter(fy, period, measure, module, state, null, null, null, null, null, null, 2026, out var problem) ?? throw new InvalidOperationException(problem);

    private static readonly FinScope All = new(null, [], Tabs.All);

    [Fact]
    public void Paid_amounts_of_the_year_split_into_subsidies_reimbursements_and_incentives()
    {
        var s = S.Build(Set(), Catalogue, Defaults(), F(), All, Now);

        // Fee subsidies: A govt 10,000 + state 5,000, B 20,000; FA paid 40,000 (G was paid last year); the scheme paid 30,000.
        Assert.Equal(new S.Cards(105000, 35000, 40000, 30000, 0, 250000, 1), s.Cards);
        var bars = s.Modules.ToDictionary(m => m.Key);
        Assert.Equal(15000, bars[FeeAssessment].Amount);
        Assert.Equal(0, bars[FeeSurveillance].Amount);
        Assert.Equal((0m, 250000m), (bars[Tu].Amount, bars[Tu].Pending));
        Assert.Equal(30000, bars["scheme:" + Scheme].Amount);
        // The payouts are off at the start: no bar.
        Assert.DoesNotContain(PayoutAgency, bars.Keys);
        Assert.Equal([FeeAssessment, FeeHandholding, FeeSurveillance, Fa, Tu, "scheme:" + Scheme], s.Modules.Select(m => m.Key));

        // Twelve months April to March, each amount in its month.
        Assert.Equal(12, s.Columns.Count);
        Assert.Equal(("2026-04", "2027-03"), (s.Columns[0].Key, s.Columns[^1].Key));
        Assert.Equal(15000, s.Columns.Single(c => c.Key == "2026-05").Subsidy);
        Assert.Equal(40000, s.Columns.Single(c => c.Key == "2026-08").Reimbursement);
        Assert.Equal(30000, s.Columns.Single(c => c.Key == "2026-12").Incentive);

        // States, largest first.
        Assert.Equal(["9", "27"], s.States.Select(r => r.Code));
        Assert.Equal((85000m, 3), (s.States[0].Total, s.States[0].Cases));
        Assert.Equal("UTTAR PRADESH", s.States[0].Name.ToUpperInvariant());

        // Pending by age: TU sanctioned 1 September, 99 days.
        Assert.Equal([0m, 0m, 250000m], s.Ageing.Select(a => a.Amount));
    }

    [Fact]
    public void Sanctioned_pending_paid_when_and_the_period_change_the_figures()
    {
        // Sanctioned: FA 45,000 + TU 250,000 (G was sanctioned last year); subsidies count as paid fees.
        var sanctioned = S.Build(Set(), Catalogue, Defaults(), F(measure: "sanctioned"), All, Now);
        Assert.Equal((35000m, 295000m, 30000m), (sanctioned.Cards.Subsidies, sanctioned.Cards.Reimbursements, sanctioned.Cards.Incentives));

        // Pending: no subsidies; TU only.
        var pending = S.Build(Set(), Catalogue, Defaults(), F(measure: "pending"), All, Now);
        Assert.Equal(new S.Cards(250000, 0, 250000, 0, 0, 250000, 1), pending.Cards);

        // "Paid once the payment reference is recorded": the FA without its reference is pending (161 days).
        var reference = S.Build(Set(), Catalogue, Defaults(WhenReference), F(), All, Now);
        Assert.Equal((0m, 295000m, 2), (reference.Cards.Reimbursements, reference.Cards.Pending, reference.Cards.PendingCases));
        Assert.Equal(295000, reference.Ageing.Single(a => a.Band == "60+").Amount);

        // Q2 (July to September): only the FA paid in August.
        var q2 = S.Build(Set(), Catalogue, Defaults(), F(period: "Q2"), All, Now);
        Assert.Equal((0m, 40000m, 0m), (q2.Cards.Subsidies, q2.Cards.Reimbursements, q2.Cards.Incentives));
        var may = S.Build(Set(), Catalogue, Defaults(), F(period: "2026-05"), All, Now);
        Assert.Equal(15000, may.Cards.Total);

        // Every year: one column per financial year, G in 2025-26.
        var all = S.Build(Set(), Catalogue, Defaults(), F(fy: "all"), All, Now);
        Assert.Equal(50000, all.Cards.Reimbursements);
        Assert.Equal(["2025-26", "2026-27"], all.Columns.Select(c => c.Key));
        Assert.Equal(10000, all.Columns[0].Reimbursement);

        // A filter: the module, the state.
        Assert.Equal(40000, S.Build(Set(), Catalogue, Defaults(), F(module: Fa), All, Now).Cards.Total);
        Assert.Equal(20000, S.Build(Set(), Catalogue, Defaults(), F(state: "27"), All, Now).Cards.Total);
    }

    [Fact]
    public void An_agency_sees_only_its_own_payouts()
    {
        // 2026-12-12 (approved Dashboards panel): an agency given the Financial dashboard: its own payouts, nothing of the subsidies.
        var payouts = Defaults(change: m => m.Key == PayoutAgency ? m with { On = true } : m);
        var mine = S.Build(Set(), Catalogue, payouts, F(measure: "sanctioned"), new FinScope(null, [], [Tabs.Certification]) { Party = "AGY1" }, Now);
        Assert.Equal((0m, 5000m), (mine.Cards.Total, mine.Cards.Payouts));
        Assert.All(mine.Modules, m => Assert.Equal(PayoutAgency, m.Key));
        var other = S.Build(Set(), Catalogue, payouts, F(measure: "sanctioned"), new FinScope(null, [], [Tabs.Certification]) { Party = "AGY2" }, Now);
        Assert.Equal(0m, other.Cards.Payouts);
    }

    [Fact]
    public void The_admins_modules_amounts_and_payouts_count_as_set()
    {
        // The ZED Certification fee subsidy off, the Handholding one counting the state share only (none).
        var s = S.Build(Set(), Catalogue, Defaults(change: m => m.Key == FeeAssessment ? m with { On = false } : m.Key == FeeHandholding ? m with { Amounts = [StateShare] } : m),
            F(), All, Now);
        Assert.Equal(0, s.Cards.Subsidies);
        Assert.DoesNotContain(s.Modules, m => m.Key == FeeAssessment);
        // Govt share only.
        Assert.Equal(10000, S.Build(Set(), Catalogue, Defaults(change: m => m.Key == FeeAssessment ? m with { Amounts = [Govt] } : m), F(module: FeeAssessment), All, Now).Cards.Total);

        // Agency payouts on: counted (sanctioned) 5,000 not in the total govt support, pending until the invoice is approved.
        var payouts = Defaults(change: m => m.Key == PayoutAgency ? m with { On = true } : m);
        var sanctioned = S.Build(Set(), Catalogue, payouts, F(measure: "sanctioned"), All, Now);
        Assert.Equal((360000m, 5000m), (sanctioned.Cards.Total, sanctioned.Cards.Payouts));
        Assert.Equal(5000, sanctioned.Columns.Single(c => c.Key == "2026-10").Payout);
        Assert.Equal(255000, S.Build(Set(), Catalogue, payouts, F(), All, Now).Cards.Pending);
    }

    [Fact]
    public void The_scope_limits_the_states_levels_and_tabs()
    {
        // The Incentives tab: reimbursements and incentives only.
        var incentives = S.Build(Set(), Catalogue, Defaults(), F(), new FinScope(null, [], [Tabs.Incentives]), Now);
        Assert.Equal((70000m, 0m), (incentives.Cards.Total, incentives.Cards.Subsidies));
        Assert.All(incentives.Modules, m => Assert.NotEqual(Subsidy, m.Kind));
        // Maharashtra only.
        var mh = S.Build(Set(), Catalogue, Defaults(), F(), new FinScope(["27"], [], Tabs.All), Now);
        Assert.Equal((20000m, 250000m), (mh.Cards.Total, mh.Cards.Pending));
        Assert.Equal(["27"], mh.States.Select(r => r.Code));
        // Bronze only (the two fees).
        Assert.Equal(35000, S.Build(Set(), Catalogue, Defaults(), F(), new FinScope(null, ["Bronze"], Tabs.All), Now).Cards.Total);
    }

    [Fact]
    public void A_figure_opens_its_cases()
    {
        var (total, count, sum) = S.Cases(Set(), Catalogue, Defaults(), F(), All, new FinPick(null, "total", null, null, null), Now);
        Assert.Equal(["C", "E", "B", "A"], total.Select(r => r.Entry.ZedId));
        Assert.Equal((4, 105000m), (count, sum));
        var (pending, _, _) = S.Cases(Set(), Catalogue, Defaults(), F(), All, new FinPick(null, "pending", null, null, null), Now);
        Assert.Equal("D", Assert.Single(pending).Entry.ZedId);
        var (aged, _, _) = S.Cases(Set(), Catalogue, Defaults(), F(), All, new FinPick(null, null, null, null, "60+"), Now);
        Assert.Equal("D", Assert.Single(aged).Entry.ZedId);
        var (month, _, _) = S.Cases(Set(), Catalogue, Defaults(), F(), All, new FinPick(null, Subsidy, "2026-06", null, null), Now);
        Assert.Equal("B", Assert.Single(month).Entry.ZedId);
        var (state, _, _) = S.Cases(Set(), Catalogue, Defaults(), F(), All, new FinPick(Fa, null, null, "9", null), Now);
        Assert.Equal("C", Assert.Single(state).Entry.ZedId);
        var (year, _, _) = S.Cases(Set(), Catalogue, Defaults(), F(fy: "all"), All, new FinPick(Fa, null, "2025-26", null, null), Now);
        Assert.Equal("G", Assert.Single(year).Entry.ZedId);
        Assert.Equal("Paid, reference not recorded", S.StatusOf(Set().Entries[2], Reimbursement, Defaults(WhenReference)));
    }

    [Fact]
    public void The_filters_refuse_values_outside_the_lists()
    {
        string? problem;
        Assert.Null(S.Filter("2026", null, null, null, null, null, null, null, null, null, null, 2026, out problem));
        Assert.Null(S.Filter("2026-27", "Q5", null, null, null, null, null, null, null, null, null, 2026, out problem));
        Assert.Null(S.Filter("2026-27", "2027-05", null, null, null, null, null, null, null, null, null, 2026, out problem));
        Assert.Equal("The month is not in the financial year.", problem);
        Assert.Null(S.Filter("all", "Q1", null, null, null, null, null, null, null, null, null, 2026, out problem));
        Assert.Null(S.Filter(null, null, "everything", null, null, null, null, null, null, null, null, 2026, out problem));
        Assert.Null(S.Filter(null, null, null, null, "Atlantis", null, null, null, null, null, null, 2026, out problem));
        Assert.Null(S.Filter(null, null, null, null, null, null, null, "Huge", null, null, null, 2026, out problem));
        var f = S.Filter(null, "2027-03", null, null, " 09 ", null, null, null, null, null, "plantup", 2026, out problem)!;
        Assert.Equal((2026, "2027-03", "paid", "9", "PLANTUP"), (f.Fy, f.Period, f.Measure, f.State, f.Scheme));
        Assert.Equal<(DateTime?, DateTime?)>((new DateTime(2027, 3, 1), new DateTime(2027, 4, 1)), S.Range(f));
        Assert.Equal(("2026-27", 2025), (FyName(2026), FyOf(new DateTime(2026, 3, 31))));
    }

    [Fact]
    public void Each_drop_down_lists_only_the_values_of_the_filters_above_it()
    {
        // 2026-12-12 (the user: "Only the respective fields should be visible from the above one").
        FinancialDashboardController.Options O(string? module = null, string? state = null, string? level = null) =>
            FinancialDashboardController.OptionsOf(Set(), Catalogue, Defaults(), new FinFilter(null, null, Paid, module, state, null, level, null, null, null, null), All);
        var all = O();
        Assert.Equal(["27", "9"], all.States.Select(o => o.Code).Order());
        Assert.Equal(["Bronze", "Silver"], all.Levels);
        Assert.Equal([Scheme], all.Schemes.Select(o => o.Code));
        // The handholding fees: Maharashtra, its Bronze fee, no scheme.
        var handholding = O(FeeHandholding);
        Assert.Equal(["27"], handholding.States.Select(o => o.Code));
        Assert.Equal(["Bronze"], handholding.Levels);
        Assert.Equal(["Micro"], handholding.Sizes);
        Assert.Empty(handholding.Schemes);
        // A state the module does not have (the Financial Assistance's claims are in state 9) is left out of its own list and does not
        // narrow the lists below it: the page clears it.
        var fa = O(Fa, "27");
        Assert.Equal(["9"], fa.States.Select(o => o.Code));
        Assert.Equal(["Silver"], fa.Levels);
        // The scheme's own module lists its scheme; a level narrows the sizes.
        Assert.Equal([Scheme], O("scheme:" + Scheme).Schemes.Select(o => o.Code));
        Assert.Equal(["Micro"], O(level: "Bronze").Sizes);
        Assert.Equal(["Small"], O(level: "Silver").Sizes);
    }

    // ------------------------------------------------------------------ the Admin's settings

    [Fact]
    public void The_settings_keep_the_admins_order_labels_and_amounts()
    {
        // FA and the direct TU scheme are counted with their built-in modules, not as incentive schemes.
        var catalogue = FinancialDashboardSettings.Catalogue([(Scheme, "Plant upgrade"), ("FA", "Financial Assistance"), ("TU_DIRECT", "TU")]);
        Assert.Equal([FeeAssessment, FeeHandholding, FeeSurveillance, Fa, Tu, "scheme:" + Scheme, PayoutAgency, PayoutConsultant], catalogue.Select(d => d.Key));
        Assert.Equal((Fa, Tu, "scheme:X1"), (BuiltInOf("fa"), BuiltInOf("TU_DIRECT"), ModuleOfScheme(" x1 ")));

        var (s, problem) = Validate(catalogue, new SaveRequest(
            [new ModuleRequest(Tu, true, "  TU paid back  ", [Paid]), new ModuleRequest(FeeAssessment, false, "ZED Certification fee subsidy", [Govt]),
             new ModuleRequest(PayoutAgency, true, null, [Sanctioned, Pending])],
            [CardTotal, ChartModules], Crore, AllYears, WhenReference));
        Assert.Null(problem);
        Assert.Equal([Tu, FeeAssessment, PayoutAgency], s!.Modules.Take(3).Select(m => m.Key));
        Assert.Equal("TU paid back", s.Of(Tu)!.Label);
        Assert.Null(s.Of(FeeAssessment)!.Label);   // the default label is not stored
        Assert.Equal([Sanctioned, Pending], s.Of(PayoutAgency)!.Amounts);
        Assert.Equal(catalogue.Count, s.Modules.Count);
        Assert.True(s.Shows(ChartModules) && !s.Shows(ChartStates));

        // Stored short, read back the same.
        var stored = Serialise(s.Modules);
        Assert.True(stored.Length < MaxStored);
        var merged = Merge(catalogue, stored);
        Assert.Equal(s.Modules.Select(m => (m.Key, m.On, m.Label, string.Join(',', m.Amounts))), merged.Select(m => (m.Key, m.On, m.Label, string.Join(',', m.Amounts))));
        // A scheme added later comes after the saved ones with its defaults; a broken value gives the defaults.
        var later = Merge(FinancialDashboardSettings.Catalogue([(Scheme, "Plant upgrade"), ("NEW", "New scheme")]), stored);
        Assert.Equal(("scheme:NEW", true), (later[^1].Key, later[^1].On));
        Assert.Equal(Catalogue.Select(d => d.DefaultOn), Merge(Catalogue, "{not json").Select(m => m.On));
        Assert.Empty(ParsePanels("none"));
        Assert.Equal(FinancialDashboardSettings.Panels, ParsePanels(null));

        Assert.Equal("Unknown module.", Validate(catalogue, new SaveRequest([new ModuleRequest("x", true, null, [Govt])], [], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.Equal("Unknown amount for Agency payouts.", Validate(catalogue, new SaveRequest([new ModuleRequest(PayoutAgency, true, null, [Govt])], [], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.Equal("Tick at least one amount for each module switched on.", Validate(catalogue, new SaveRequest([new ModuleRequest(Fa, true, null, [])], [], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.Equal("A module is listed twice.", Validate(catalogue, new SaveRequest([new ModuleRequest(Fa, false, null, null), new ModuleRequest("FA", false, null, null)], [], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.NotNull(Validate(catalogue, new SaveRequest([new ModuleRequest(Fa, true, new string('x', 61), [Paid])], [], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.NotNull(Validate(catalogue, new SaveRequest([], ["chart-pie"], Lakh, CurrentFy, WhenStatus)).Problem);
        Assert.NotNull(Validate(catalogue, new SaveRequest([], [], "dollars", CurrentFy, WhenStatus)).Problem);
    }

    [Fact]
    public async Task The_admin_reads_and_saves_the_settings_and_others_cannot()
    {
        // 2026-12-13 (Admin audit follow-up): the five values in one transaction (SettingKey0..4 / SettingValue0..4).
        var saved = new List<(string Key, string? Value)>();
        var batches = 0;
        _host.Sql.Executes["SET XACT_ABORT ON; BEGIN TRANSACTION; MERGE dbo.V4Settings"] = (_, args) =>
        {
            batches++;
            for (var i = 0; FakeSql.Arg(args, $"SettingKey{i}") is { } key; i++) saved.Add((key, FakeSql.Arg(args, $"SettingValue{i}")));
            return 5;
        };
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = JsonDocument.Parse(await admin.GetStringAsync(Url + "/settings")).RootElement;
        var modules = json.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal("scheme:" + Scheme, modules[5].GetProperty("key").GetString());
        Assert.False(modules.Single(m => m.GetProperty("key").GetString() == PayoutAgency).GetProperty("on").GetBoolean());
        Assert.Equal((Lakh, CurrentFy, WhenStatus), (json.GetProperty("unit").GetString(), json.GetProperty("period").GetString(), json.GetProperty("paidWhen").GetString()));

        var r = await admin.PutAsJsonAsync(Url + "/settings", new { modules = new[] { new { key = Fa, on = true, label = "FA paid", amounts = new[] { Paid } } },
            panels = new[] { CardTotal }, unit = Crore, period = PreviousFy, paidWhen = WhenReference });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains(saved, x => x.Key == ModulesKey && x.Value!.Contains("FA paid"));
        Assert.Contains((UnitKey, Crore), saved);
        Assert.Equal((1, 5), (batches, saved.Count));

        // A database error: a clear refusal, not a 500.
        _host.Sql.Executes["SET XACT_ABORT ON; BEGIN TRANSACTION; MERGE dbo.V4Settings"] = (_, _) => throw new TestDbException("Deadlock");
        var failed = await admin.PutAsJsonAsync(Url + "/settings", new { modules = new[] { new { key = Fa, on = true, label = "FA paid", amounts = new[] { Paid } } },
            panels = new[] { CardTotal }, unit = Crore, period = PreviousFy, paidWhen = WhenReference });
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.Contains("nothing was changed", await failed.ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(Url + "/settings", new { modules = Array.Empty<object>(), panels = Array.Empty<string>(),
            unit = "dollars", period = CurrentFy, paidWhen = WhenStatus })).StatusCode);

        _superScreens = "main:financial";
        var super = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await super.GetAsync(Url + "/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await super.PutAsJsonAsync(Url + "/settings", new { modules = Array.Empty<object>(), panels = Array.Empty<string>(),
            unit = Lakh, period = CurrentFy, paidWhen = WhenStatus })).StatusCode);
    }

    // ------------------------------------------------------------------ who may open it

    [Fact]
    public async Task The_admin_sees_every_module_and_the_drill_down()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        var cards = json.GetProperty("summary").GetProperty("cards");
        // Fees 15,000 + 20,000; FA paid 40,000; the scheme paid 30,000; TU 250,000 pending.
        Assert.Equal(105000m, cards.GetProperty("total").GetDecimal());
        Assert.Equal(40000m, cards.GetProperty("reimbursements").GetDecimal());
        Assert.Equal(250000m, cards.GetProperty("pending").GetDecimal());
        Assert.Equal(FyName(FyOf(DateTime.Today)), json.GetProperty("fy").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("scopeStates").ValueKind);
        Assert.Equal(JsonValueKind.Array, json.GetProperty("unavailable").ValueKind);
        Assert.Contains(json.GetProperty("options").GetProperty("schemes").EnumerateArray(), o => o.GetProperty("code").GetString() == Scheme && o.GetProperty("name").GetString() == "Plant upgrade");

        var cases = JsonDocument.Parse(await client.GetStringAsync(Url + "/cases?kind=pending")).RootElement;
        var row = Assert.Single(cases.GetProperty("rows").EnumerateArray());
        Assert.Equal(("ZEDF2", "Technology upgradation (TU) reimbursements"), (row.GetProperty("zedId").GetString(), row.GetProperty("module").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?kind=nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?pickModule=unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?fy=2026")).StatusCode);
    }

    [Fact]
    public async Task A_dashboard_admin_needs_the_screen()
    {
        _superScreens = "main:tat-dashboard";
        var client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);

        _superScreens = "main:financial";
        client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task A_master_admin_needs_the_admins_tick_and_sees_its_states_only()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);

        _masterAccess = FinancialDashboardAccess.Stored;
        _masterStates = "27";
        OwnAgencies.Are(_host, "MASTER1", ["AGY1"], "ZEDF1|Bronze", "ZEDF2|Silver");
        client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.Equal(20000m, json.GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal());   // ZEDF2's fee only
        Assert.Equal(["MAHARASHTRA"], json.GetProperty("scopeStates").EnumerateArray().Select(s => s.GetString()!.ToUpperInvariant()));
        Assert.Contains(FinancialDashboardAccess.SubRole, JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "/settings")).StatusCode);
        // 2026-12-11: the certification Master Admin's tab only; the other tabs are refused, a made-up one is a bad request.
        Assert.Equal([Tabs.Certification], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(Tabs.Certification, json.GetProperty("tab").GetString());
        Assert.Equal([FeeAssessment], json.GetProperty("summary").GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("key").GetString()));
        Assert.Equal([Subsidy, Payout], json.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "?tab=incentives")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "/cases?tab=handholding")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?tab=everything")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url + "?tab=all")).StatusCode);
        // Its pending TU (an incentive) is not counted: only the certification tab was read.
        Assert.Equal(0m, json.GetProperty("summary").GetProperty("cards").GetProperty("pending").GetDecimal());
    }

    /// <summary>2026-12-25: a Master Admin's own agencies' amounts; another's only with "Show all agencies" the Admin allowed.</summary>
    [Fact]
    public async Task A_master_admin_sees_its_own_agencies_amounts()
    {
        _settings[DashboardTypeAccess.Setting] = "MasterAdmin:financial";
        OwnAgencies.Are(_host, "MASTER1", ["AGY1"], "ZEDF1|Bronze", "ZEDF2|Gold");   // ZEDF2's Silver is another agency's
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        async Task<decimal> Total(string more = "") => JsonDocument.Parse(await client.GetStringAsync(Url + more)).RootElement
            .GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal();
        Assert.Equal(15000m, await Total());
        Assert.Equal(15000m, await Total("?all=true"));   // not allowed
        Assert.DoesNotContain("ZEDF2", await client.GetStringAsync(Url + "/cases"));

        _settings[DashboardTypeAccess.Setting] = "MasterAdmin:financial,MasterAdmin:all";
        await _host.Services.GetRequiredService<Zed.Core.Data.IPortalSettings>().SetAsync("Test.Unused", null, "TEST");
        Assert.Equal(15000m, await Total());
        Assert.Equal(35000m, await Total("?all=true"));
        Assert.Contains("ZEDF2", await client.GetStringAsync(Url + "/cases?all=true"));
    }

    [Fact]
    public async Task The_incentives_master_admin_sees_only_reimbursements_and_incentives()
    {
        _masterScreenAccess = "incentives";
        _masterAccess = FinancialDashboardAccess.Stored;
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        var cards = json.GetProperty("summary").GetProperty("cards");
        Assert.Equal((70000m, 0m), (cards.GetProperty("total").GetDecimal(), cards.GetProperty("subsidies").GetDecimal()));
        Assert.Equal([Reimbursement, Incentive], json.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()));
        Assert.Equal([Tabs.Incentives], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "?tab=certification")).StatusCode);
        Assert.DoesNotContain(json.GetProperty("summary").GetProperty("modules").EnumerateArray(), m => m.GetProperty("kind").GetString() == Subsidy);
    }

    [Fact]
    public async Task A_ministry_login_sees_its_own_state()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MIN1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        // Uttar Pradesh: fee 15,000, FA 40,000, the scheme 30,000; Maharashtra's TU is not pending here.
        var cards = json.GetProperty("summary").GetProperty("cards");
        Assert.Equal((85000m, 0m), (cards.GetProperty("total").GetDecimal(), cards.GetProperty("pending").GetDecimal()));
        Assert.Equal(["UTTAR PRADESH"], json.GetProperty("scopeStates").EnumerateArray().Select(s => s.GetString()!.ToUpperInvariant()));
    }

    [Fact]
    public async Task Other_staff_cannot_open_it()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public void The_screen_is_in_the_catalogues()
    {
        // 2026-12-11: one Dashboard Admin screen per tab, named as the tabs.
        Assert.Equal(Tabs.All.Select(Tabs.ScreenKey), DashboardScreens.FinancialTabs.Select(t => t.Key));
        Assert.All(Tabs.All, t => Assert.Contains(DashboardScreens.Screens, s => s.Key == Tabs.ScreenKey(t) && s.Routes.Contains(FinancialDashboardAccess.Route)));
        Assert.DoesNotContain(DashboardScreens.Screens, s => s.Key == DashboardScreens.Financial);
        static bool Has(params string[] subRoles) =>
            SubUserPermissions.For((int)UserRole.MasterAdmin, subRoles, PortalSystem.Main).Any(p => p.Key == "financial-dashboard");
        Assert.False(Has());
        Assert.True(Has(FinancialDashboardAccess.SubRole));
        // The Consultancy and Surveillance Master Admins pass it on too (their own tab).
        Assert.True(SubUserPermissions.For((int)UserRole.MasterAdmin, [FinancialDashboardAccess.SubRole], PortalSystem.Consultancy).Any(p => p.Key == "financial-dashboard"));
        Assert.Equal([FinancialDashboardAccess.Route], FinancialDashboardAccess.Routes([FinancialDashboardAccess.SubRole]));
    }

    // ------------------------------------------------------------------ 2026-12-11: the module tabs

    [Fact]
    public void Each_module_and_amount_has_its_tab()
    {
        Assert.Equal([Tabs.Certification], Tabs.OfModule(FeeAssessment));
        Assert.Equal([Tabs.Handholding], Tabs.OfModule(FeeHandholding));
        Assert.Equal([Tabs.Handholding], Tabs.OfModule(PayoutConsultant));
        Assert.Equal([Tabs.Surveillance], Tabs.OfModule(FeeSurveillance));
        Assert.Equal([Tabs.Certification, Tabs.Surveillance], Tabs.OfModule(PayoutAgency));
        Assert.All([Fa, Tu, "scheme:" + Scheme], m => Assert.Equal([Tabs.Incentives], Tabs.OfModule(m)));
        // An agency payout's tab is the portal it was read from.
        var payout = Claim(PayoutAgency, "F", "9", 5000, new DateTime(2026, 10, 1));
        Assert.Equal(Tabs.Certification, Tabs.Of(payout));
        Assert.Equal(Tabs.Surveillance, Tabs.Of(payout with { Source = PortalSystem.Surveillance }));
        Assert.Equal([Subsidy, Payout], Tabs.KindsOf([Tabs.Handholding]));
        Assert.Equal([Reimbursement, Incentive], Tabs.KindsOf([Tabs.Incentives]));
        Assert.Equal(Kinds, Tabs.KindsOf(Tabs.All));

        // Each tab of the figures holds only its modules.
        var payouts = Defaults(change: m => m.Key == PayoutAgency ? m with { On = true } : m);
        var hh = S.Build(Set(), Catalogue, payouts, F(), new FinScope(null, [], [Tabs.Handholding]), Now);
        Assert.Equal((20000m, 0m), (hh.Cards.Total, hh.Cards.Pending));
        Assert.Equal([FeeHandholding], hh.Modules.Select(m => m.Key));
        var surveillance = S.Build(Set(), Catalogue, payouts, F(measure: "sanctioned"), new FinScope(null, [], [Tabs.Surveillance]), Now);
        Assert.Equal([FeeSurveillance, PayoutAgency], surveillance.Modules.Select(m => m.Key));
        Assert.Equal(0m, surveillance.Cards.Payouts);   // main's payout is not here
        var certification = S.Build(Set(), Catalogue, payouts, F(measure: "sanctioned"), new FinScope(null, [], [Tabs.Certification]), Now);
        Assert.Equal((15000m, 5000m), (certification.Cards.Subsidies, certification.Cards.Payouts));
    }

    [Fact]
    public void Each_login_sees_only_its_tabs()
    {
        static ZedUser User(int role, IReadOnlyList<string>? subRoles = null, string? screens = null) =>
            new("U1", "User", role, null, null, null, null, SubRoles: subRoles, Screens: screens);
        var ma = User((int)UserRole.MasterAdmin, [FinancialDashboardAccess.SubRole]);
        Assert.Equal(Tabs.All, FinancialDashboardAccess.Tabs(User((int)UserRole.Admin), PortalSystem.Main));
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.Admin), PortalSystem.Consultancy));
        Assert.Equal([Tabs.Certification], FinancialDashboardAccess.Tabs(ma, PortalSystem.Main));
        Assert.Equal([Tabs.Incentives], FinancialDashboardAccess.Tabs(ma with { SubRoles = [FinancialDashboardAccess.SubRole, IncentivesAdmins.SubRole] }, PortalSystem.Main));
        Assert.Equal([Tabs.Handholding], FinancialDashboardAccess.Tabs(ma, PortalSystem.Consultancy));
        Assert.Equal([Tabs.Surveillance], FinancialDashboardAccess.Tabs(ma, PortalSystem.Surveillance));
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.MasterAdmin), PortalSystem.Consultancy));   // not given by the Admin
        // The Dashboard Admin: every screen (NULL), the single tick of before the split, or the ticked tabs.
        Assert.Equal(Tabs.All, FinancialDashboardAccess.Tabs(User((int)UserRole.SuperAdmin), PortalSystem.Main));
        Assert.Equal(Tabs.All, FinancialDashboardAccess.Tabs(User((int)UserRole.SuperAdmin, screens: "main:financial,main:reports"), PortalSystem.Main));
        Assert.Equal([Tabs.Handholding, Tabs.Incentives], FinancialDashboardAccess.Tabs(User((int)UserRole.SuperAdmin,
            screens: "main:financial-incentives,main:financial-handholding"), PortalSystem.Main));
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.SuperAdmin, screens: "main:reports"), PortalSystem.Main));
        // Ministry and MSME DFO: their type's tabs (2026-12-12, the Dashboards panel), with the sign-in's sub-role.
        var given = new[] { FinancialDashboardAccess.SubRole };
        Assert.Equal(Tabs.All, FinancialDashboardAccess.Tabs(User((int)UserRole.Ministry, given), PortalSystem.Main));
        Assert.Equal([Tabs.Surveillance], FinancialDashboardAccess.Tabs(User((int)UserRole.StateCoordinator, given), PortalSystem.Main, "main:financial-surveillance"));
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.Ministry, given), PortalSystem.Main, Tabs.StoredNone));
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.Ministry), PortalSystem.Main));
        // An agency given its type's Financial dashboard: its own module's tab (its payouts).
        Assert.Empty(FinancialDashboardAccess.Tabs(User((int)UserRole.Agency), PortalSystem.Main));
        Assert.Equal([Tabs.Certification], FinancialDashboardAccess.Tabs(User((int)UserRole.Agency, given), PortalSystem.Main));
        Assert.Equal([Tabs.Handholding], FinancialDashboardAccess.Tabs(User((int)UserRole.Agency, given), PortalSystem.Consultancy));

        Assert.Equal("main:financial-certification,main:financial-incentives", Tabs.ToStored(["incentives", " Certification ", "nonsense"]));
        Assert.Equal(Tabs.StoredNone, Tabs.ToStored([]));
        Assert.Equal([Tabs.Certification, Tabs.Incentives], Tabs.FromStored("main:financial-certification,main:financial-incentives"));

        // The tab shown: "all" with two or more, else the only one; a tab the login does not have is not shown.
        Assert.Equal((Tabs.AllTab, 2), FinancialDashboardController.Shown(null, [Tabs.Certification, Tabs.Incentives]) is { } a ? (a.Key, a.Tabs.Count) : default);
        Assert.Equal(Tabs.Handholding, FinancialDashboardController.Shown("all", [Tabs.Handholding])!.Value.Key);
        Assert.Equal([Tabs.Incentives], FinancialDashboardController.Shown("Incentives", [Tabs.Certification, Tabs.Incentives])!.Value.Tabs);
        Assert.Null(FinancialDashboardController.Shown("surveillance", [Tabs.Certification]));
    }

    [Fact]
    public async Task The_admin_opens_each_tab()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var all = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.Equal(Tabs.All, all.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(Tabs.AllTab, all.GetProperty("tab").GetString());

        var certification = JsonDocument.Parse(await client.GetStringAsync(Url + "?tab=certification")).RootElement;
        Assert.Equal(Tabs.Certification, certification.GetProperty("tab").GetString());
        Assert.Equal(35000m, certification.GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal());
        Assert.Equal([FeeAssessment], certification.GetProperty("options").GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("key").GetString()));

        var incentives = JsonDocument.Parse(await client.GetStringAsync(Url + "?tab=incentives")).RootElement;
        var cards = incentives.GetProperty("summary").GetProperty("cards");
        Assert.Equal((70000m, 0m, 250000m), (cards.GetProperty("total").GetDecimal(), cards.GetProperty("subsidies").GetDecimal(), cards.GetProperty("pending").GetDecimal()));
        // The cases of a tab are the tab's.
        var cases = JsonDocument.Parse(await client.GetStringAsync(Url + "/cases?tab=certification&kind=total")).RootElement;
        Assert.Equal(["ZEDF2", "ZEDF1"], cases.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("zedId").GetString()));
        // The incentives tab reads no fee.
        var fees = _host.Sql.Calls.Count(c => c.Name == FinancialDashboardData.FeesSql(PortalSystem.Main));
        await client.GetStringAsync(Url + "?tab=incentives&fresh=true");
        Assert.Equal(fees, _host.Sql.Calls.Count(c => c.Name == FinancialDashboardData.FeesSql(PortalSystem.Main)));
    }

    [Fact]
    public async Task A_dashboard_admin_sees_the_tabs_ticked_for_it()
    {
        _superScreens = "main:financial-incentives,main:financial-surveillance";
        var client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.Equal([Tabs.Surveillance, Tabs.Incentives], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(Tabs.AllTab, json.GetProperty("tab").GetString());
        Assert.Equal(0m, json.GetProperty("summary").GetProperty("cards").GetProperty("subsidies").GetDecimal());   // no main fee
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "?tab=certification")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Url + "?tab=incentives")).StatusCode);
    }

    [Fact]
    public async Task A_ministry_login_sees_the_tabs_the_admin_ticked()
    {
        _ministryAccess = "main:financial-certification";
        var client = await UsersMastersLogin.SignInAsync(_host, "MIN1");
        Assert.Contains(FinancialDashboardAccess.SubRole, JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString());
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.Equal([Tabs.Certification], json.GetProperty("tabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(15000m, json.GetProperty("summary").GetProperty("cards").GetProperty("total").GetDecimal());   // its state's fee only
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url + "?tab=incentives")).StatusCode);

        _ministryAccess = Tabs.StoredNone;
        client = await UsersMastersLogin.SignInAsync(_host, "MIN1");
        Assert.DoesNotContain(FinancialDashboardAccess.SubRole, JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
    }

    private sealed class TestDbException(string message) : System.Data.Common.DbException(message);
}
