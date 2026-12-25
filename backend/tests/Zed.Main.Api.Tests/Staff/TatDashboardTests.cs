using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using O = Zed.Portal.Features.Staff.TatDashboard.TatDashboardOwners;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-03 (approved TAT dashboard): the owners, the figures, who may open it, its states, and the incentive TAT.</summary>
public sealed class TatDashboardTests : IDisposable
{
    private const string Url = "/api/staff/tat-dashboard";
    private const string Scheme = "PLANTUP";
    private static readonly DateTime Now = new(2026, 12, 3, 12, 0, 0);
    private readonly TestHost _host = new();
    private string? _masterAccess;
    private string? _masterStates;
    private string? _superScreens;
    private string? _masterScreenAccess;
    private readonly List<object> _incentiveDays = [];

    public TatDashboardTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = _masterStates }]
            : [new { DashboardAccess = (string?)null, DashboardStates = (string?)null }];
        q[DashboardAdmins.ScreensSql] = _ => [new { ScreenAccess = _superScreens }];
        // 2026-12-12 (approved Dashboards panel): the dashboards come from the login types; the panel starts from the logins' own ticks.
        q[DashboardTypeAccess.StartSql] = _ => [new { RoleId = 7, ScreenAccess = _masterScreenAccess, DashboardAccess = _masterAccess }, new { RoleId = 10, ScreenAccess = _superScreens, DashboardAccess = (string?)null }];
        q[IncentivesAdmins.ScreenAccessSql] = _ => [new IncentivesAdmins.ScreenRow(_masterScreenAccess)];
        // Main: one desktop case with its assessor (late), one site NC waiting on the unit, one certified within the end-to-end TAT.
        q[TatStore.StatusDaysSql] = _ => [new { Certification = "Silver", StatusCode = "3", Days = 5 }, new { Certification = "Silver", StatusCode = "14", Days = 30 }];
        q[TatStore.RelationsSql] = _ => [new { Id = 1, Name = "Registration to certification", Certification = (string?)null, FromStatus = "registered", ToStatus = "16", Days = 90, IsActive = true, SortOrder = 1 }];
        q[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            new { Id = 1L, ZedId = "ZEDM1", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-12), CreatedDate = DateTime.Now.AddDays(-40),
                  CertificationBodyUserId = "AGY1", DesktopAssessorId = "ASR1", StateCode = "9", StateName = "UTTAR PRADESH", UnitName = "Acme Unit",
                  AgencyName = "Acme Agency", DesktopAssessorName = "A Assessor", ApplicationReceived = DateTime.Now.AddDays(-40), BasicInfoStatus = DateTime.Now.AddDays(-35) },
            new { Id = 2L, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 14, CertificationStatusDate = DateTime.Now.AddDays(-3), CreatedDate = DateTime.Now.AddDays(-60),
                  CertificationBodyUserId = "AGY1", SiteAssessorId = "ASR2", NcCount = 1, NcRoundStatus = 1, StateCode = "27", StateName = "MAHARASHTRA",
                  ApplicationReceived = DateTime.Now.AddDays(-60), BasicInfoStatus = DateTime.Now.AddDays(-58) },
            new { Id = 3L, ZedId = "ZEDM3", Certification = "Silver", CertificationStatus = 16, CertificationStatusDate = DateTime.Now.AddDays(-1), CreatedDate = DateTime.Now.AddDays(-30),
                  StateCode = "9", ApplicationReceived = DateTime.Now.AddDays(-30), GetCertified = DateTime.Now.AddDays(-1) },
        ];
        // Incentives: one application with the desktop agency for 10 days (3 allowed).
        q[IncentiveTatStore.StatusDaysSql] = _ => _incentiveDays;
        _incentiveDays.Add(new { Certification = Scheme, StatusCode = "WithAgency", Days = 3 });
        q[TatDashboardData.IncentivesSql] = _ =>
        [
            new { Id = 7L, ZedId = "ZEDM4", SchemeCode = Scheme, SchemeStatus = "WithAgency", VerificationStatus = 1, SubmittedOn = DateTime.Now.AddDays(-14),
                  AllotmentDate = DateTime.Now.AddDays(-10), CertificationBodyUserId = "INCAGY", AgencyName = "Incentive Agency", StateCode = "9", StateName = "UTTAR PRADESH" },
        ];
        q[SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = Scheme, SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = Scheme, Name = "Plant upgrade" }), Active = true, OrderNo = (int?)1 }];
    }

    public void Dispose() => _host.Dispose();

    private static TatDashboardOwners.CaseFacts Facts(int status, bool docs = true, string? agency = "AGY", string? desk = null, string? site = null, int? nc = null) =>
        new(status, docs, agency, desk, site, nc);

    // ------------------------------------------------------------------ owners

    [Fact]
    public void The_owner_follows_the_status_and_the_people_on_the_case()
    {
        Assert.Equal(new O.Owner(O.Msme, null), O.Assessment(PortalSystem.Main, Facts(1, docs: false)));
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Assessment(PortalSystem.Main, Facts(1, agency: null)));
        Assert.Equal(new O.Owner(O.Agency, "AGY"), O.Assessment(PortalSystem.Main, Facts(1)));
        Assert.Equal(new O.Owner(O.Agency, "AGY"), O.Assessment(PortalSystem.Main, Facts(2)));
        Assert.Equal(new O.Owner(O.Assessor, "D1"), O.Assessment(PortalSystem.Main, Facts(3, desk: "D1")));
        // An NC: the unit until it answers, then the assessor.
        Assert.Equal(new O.Owner(O.Msme, null), O.Assessment(PortalSystem.Main, Facts(4, desk: "D1", nc: 1)));
        Assert.Equal(new O.Owner(O.Assessor, "D1"), O.Assessment(PortalSystem.Main, Facts(4, desk: "D1", nc: 2)));
        Assert.Equal(new O.Owner(O.Msme, null), O.Assessment(PortalSystem.Main, Facts(14, site: "S1", nc: 1)));
        Assert.Equal(new O.Owner(O.Assessor, "S1"), O.Assessment(PortalSystem.Main, Facts(14, site: "S1", nc: 2)));
        Assert.Equal(new O.Owner(O.Agency, "AGY"), O.Assessment(PortalSystem.Main, Facts(15, site: "S1")));
        Assert.Equal(new O.Owner(O.Assessor, "S1"), O.Assessment(PortalSystem.Main, Facts(9, site: "S1")));
        Assert.Null(O.Assessment(PortalSystem.Main, Facts(16)));
        // 2026-12-24 (agency audit): an allotment the agency declined waits for the ZED team, one the assessor declined for the agency.
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Assessment(PortalSystem.Main, Facts(2) with { AgencyDeclined = true, AssessorDeclined = true }));
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Assessment(PortalSystem.Main, Facts(6, desk: "D1") with { AgencyDeclined = true }));
        Assert.Equal(new O.Owner(O.Agency, "AGY"), O.Assessment(PortalSystem.Main, Facts(2, desk: "D1") with { AssessorDeclined = true }));
        Assert.Equal(new O.Owner(O.Assessor, "D1"), O.Assessment(PortalSystem.Main, Facts(3, desk: "D1") with { AssessorDeclined = true }));
        Assert.Equal(new O.Owner(O.Assessor, "S1"), O.Assessment(PortalSystem.Main, Facts(9, site: "S1") with { AgencyDeclined = true }));
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Handholding(Facts(8) with { AgencyDeclined = true }));
        // Surveillance: allotted to the agency at 1, with its desktop assessor from then on.
        Assert.Equal(new O.Owner(O.Agency, "AGY"), O.Assessment(PortalSystem.Surveillance, Facts(1, docs: false)));
        Assert.Equal(new O.Owner(O.Assessor, "D1"), O.Assessment(PortalSystem.Surveillance, Facts(2, desk: "D1")));
        // Handholding.
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Handholding(Facts(1)));
        Assert.Equal(new O.Owner(O.Co, "AGY"), O.Handholding(Facts(8)));
        Assert.Equal(new O.Owner(O.Consultant, "C1"), O.Handholding(Facts(9, site: "C1")));
        Assert.Equal(new O.Owner(O.Co, "AGY"), O.Handholding(Facts(15)));
        Assert.Equal(new O.Owner(O.Msme, null), O.Handholding(Facts(16)));
        // Incentives.
        Assert.Equal(new O.Owner(O.OperationAdmin, null), O.Incentive("Submitted", null, null, null, null));
        Assert.Equal(new O.Owner(O.IncentiveAgency, "A1"), O.Incentive("WithAgency", "A1", null, null, null));
        Assert.Equal(new O.Owner(O.Officer, "V1"), O.Incentive("Verifying", "A1", "V1", null, null));
        Assert.Equal(new O.Owner(O.Msme, null), O.Incentive("Correction", "A1", "V1", null, null));
        Assert.Equal(new O.Owner(O.IncentiveAgency, "OA"), O.Incentive("Qc", "A1", "V1", "OA", "OV"));
        Assert.Equal(new O.Owner(O.Officer, "OV"), O.Incentive("OnsiteVisit", "A1", "V1", "OA", "OV"));
        Assert.Equal(new O.Owner(O.Dfo, null), O.Incentive("Approved", "A1", "V1", null, null));
        Assert.Null(O.Incentive("Paid", "A1", null, null, null));
    }

    // ------------------------------------------------------------------ figures

    private static TatDashboardCase Open(string module, long id, string owner, double? late, double days = 5, string state = "9", string status = "3", string? ownerId = null) =>
        new(module, id, "ZED" + id, "Unit " + id, state, null, "Silver", "Silver", status, "Status " + status, 30, owner, ownerId, ownerId is null ? null : ownerId + " name",
            Now.AddDays(-20), true, days, 5, late is null ? null : 5, late);

    private static TatDashboardCase Closed(long id, DateTime on, bool within) =>
        new("Assessment", id, "ZED" + id, null, "9", null, "Silver", "Silver", "16", "Certified", 160, "", null, null, on.AddDays(-30), false, 0, null, null, null, on, within);

    private static TatDashboardSet Set(params TatDashboardCase[] cases) => new(Now, cases, ["Surveillance"]);

    [Fact]
    public void The_tiles_owners_ageing_and_trend_count_the_cases()
    {
        var set = Set(
            Open("Assessment", 1, O.Assessor, 3, ownerId: "ASR1"),
            Open("Assessment", 2, O.Assessor, 20, ownerId: "ASR1"),
            Open("Assessment", 3, O.Agency, -2, ownerId: "AGY1"),
            Open("Assessment", 4, O.Msme, 40),
            Open("Assessment", 5, O.OperationAdmin, null),
            Open("Incentives", 6, O.IncentiveAgency, 9, ownerId: "INC1"),
            Closed(7, Now.AddDays(-1), within: true),
            Closed(8, Now.AddDays(-2), within: false));
        var s = TatDashboardSummary.Build(set, new TatDashboardFilter(null, null, null, null, null, null, null), hideNames: false, Now);

        var assessment = s.Modules.Single(m => m.Module == "Assessment");
        Assert.Equal((5, 1, 3, 1, 1), (assessment.Open, assessment.Within, assessment.Delayed, assessment.NoTat, assessment.WaitingOnMsme));
        Assert.Equal(25, assessment.OnTimePercent);   // 1 within of 4 with a TAT
        Assert.False(s.Modules.Single(m => m.Module == "Surveillance").Available);
        Assert.Equal(4, s.Modules.Count);

        var assessor = s.Owners.Single(o => o.Type == O.Assessor);
        Assert.Equal((2, 2), (assessor.Cases, assessor.Delayed));
        Assert.Equal(1, s.Owners.Single(o => o.Type == O.Msme).Cases);
        // 2026-12-09: the within count of the stacked bars (the agency's case is 2 days inside its TAT).
        Assert.Equal((1, 1, 0), (s.Owners.Single(o => o.Type == O.Agency).Cases, s.Owners.Single(o => o.Type == O.Agency).Within, assessor.Within));
        Assert.Equal(1, s.Statuses.Where(b => b.Module == "Assessment").Sum(b => b.Within));
        Assert.All(s.Statuses, b => Assert.True(b.Within + b.Delayed <= b.Cases));
        var named = s.NamedOwners.Single(n => n.Id == "ASR1");
        Assert.Equal(("ASR1 name", 2, 2), (named.Name, named.Cases, named.Delayed));
        Assert.DoesNotContain(s.NamedOwners, n => n.Type == O.Msme || n.Type == O.OperationAdmin);

        Assert.Equal([1, 1, 1, 0], s.Ageing.Select(a => a.Cases));   // 3 → 1-7, 9 → 8-15, 20 → 16-30; 40 is the unit's own time
        var month = s.Trend.Single(t => t.Month == Now.ToString("yyyy-MM"));
        Assert.Equal((2, 1, 50.0), (month.Closed, month.Within, month.Percent));
        Assert.Equal(12, s.Trend.Count);

        // Names hidden (a Dashboard Admin's "Hide agency and assessor names"): no named owners.
        Assert.Empty(TatDashboardSummary.Build(set, new TatDashboardFilter(null, null, null, null, null, null, null), hideNames: true, Now).NamedOwners);
    }

    [Fact]
    public void The_filters_and_the_users_states_narrow_the_cases_and_the_drill_down()
    {
        var set = Set(Open("Assessment", 1, O.Assessor, 3, state: "9"), Open("Assessment", 2, O.Msme, 12, state: "27"), Open("Incentives", 3, O.Agency, -1, state: "9"));
        var up = new TatDashboardFilter(null, null, null, null, null, null, ["9"]);
        Assert.Equal(2, TatDashboardSummary.Build(set, up, false, Now).Modules.Sum(m => m.Open));
        Assert.Equal(1, TatDashboardSummary.Build(set, up with { Module = "Incentives" }, false, Now).Modules.Single().Open);
        Assert.Equal(0, TatDashboardSummary.Build(set, new TatDashboardFilter(null, null, null, null, null, null, ["-"]), false, Now).Modules.Sum(m => m.Open));

        var all = new TatDashboardFilter(null, null, null, null, null, null, null);
        var (delayed, total) = TatDashboardSummary.Cases(set, all, new TatDashboardPick(TatDashboardSummary.KindDelayed, null, null, null, null, null, null));
        Assert.Equal(1, total);
        Assert.Equal(["ZED1"], delayed.Select(c => c.ZedId));   // 2026-12-25: not ZED2, the unit's own time (as in the page's late figures)
        Assert.Equal(["ZED2"], TatDashboardSummary.Cases(set, all, new TatDashboardPick(TatDashboardSummary.KindMsme, null, null, null, null, null, null)).Rows.Select(c => c.ZedId));
        Assert.Equal(["ZED1"], TatDashboardSummary.Cases(set, all, new TatDashboardPick(null, null, null, null, null, "1-7", null)).Rows.Select(c => c.ZedId));
        Assert.Equal(["ZED1"], TatDashboardSummary.Cases(set, all with { State = "9", Module = "Assessment" }, new TatDashboardPick(null, null, null, null, null, null, null)).Rows.Select(c => c.ZedId));
    }

    [Fact]
    public void The_states_are_the_dashboard_states_within_the_login_scope()
    {
        Assert.Null(TatDashboardAccess.States((int)UserRole.Admin, "9", ["27"]));
        Assert.Null(TatDashboardAccess.States((int)UserRole.MasterAdmin, null, []));
        Assert.Equal(["9", "27"], TatDashboardAccess.States((int)UserRole.MasterAdmin, "09,27", []));
        Assert.Equal(["27"], TatDashboardAccess.States((int)UserRole.MasterAdmin, null, ["27"]));
        Assert.Equal(["27"], TatDashboardAccess.States((int)UserRole.SuperAdmin, "9,27", ["27", "33"]));
        Assert.Equal(["-"], TatDashboardAccess.States((int)UserRole.MasterAdmin, "9", ["27"]));
    }

    [Fact]
    public void A_case_reads_its_owner_tat_and_closing()
    {
        var rules = new TatRules([new("Silver", "14", 30), new("Silver", "3", 5)], [new(1, "Registration to certification", null, "registered", "16", 90)]);
        var nc = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 2, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 14, CertificationStatusDate = Now.AddDays(-35), NcCount = 1, NcRoundStatus = 1,
            SiteAssessorId = "S1", BasicInfoStatus = Now.AddDays(-90),
        }, rules, Now)!;
        Assert.Equal((O.Msme, true, 30, 5.0), (nc.OwnerType, nc.Delayed, nc.TatDays!.Value, nc.LateDays!.Value));

        var desk = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 1, Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = Now.AddDays(-2), DesktopAssessorId = "D1", DesktopAssessorName = "Desk One",
        }, rules, Now)!;
        Assert.Equal((O.Assessor, "D1", "Desk One", false), (desk.OwnerType, desk.OwnerId, desk.OwnerName, desk.Delayed));
        Assert.Equal(2.0, desk.Days);
        // 2026-12-25 (assessor audit): a case the desktop assessor declined is with the agency and no longer among that assessor's.
        var declined = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 4, Certification = "Silver", CertificationStatus = 2, CertificationStatusDate = Now.AddDays(-2), DesktopAssessorId = "D1", CertificationBodyUserId = "AGY",
            AssessorDeclined = true,
        }, rules, Now)!;
        Assert.Equal((O.Agency, (string?)null), (declined.OwnerType, declined.People!.DesktopAssessorId));

        var done = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 3, Certification = "Silver", CertificationStatus = 16, CertificationStatusDate = Now.AddDays(-1), ApplicationReceived = Now.AddDays(-100),
        }, rules, Now)!;
        Assert.Equal((false, false), (done.Open, done.ClosedWithin!.Value));   // 99 days against 90
        // 2026-12-15: a Desktop-only case (Bronze) is certified at 6 (the last step of its flow); one before the 13 months read is left out.
        var bronze = TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
        {
            Id = 4, Certification = "Bronze", CertificationStatus = 6, CertificationStatusDate = Now.AddDays(-3), ApplicationReceived = Now.AddDays(-40),
        }, rules, Now, readSince: Now.AddMonths(-13))!;
        Assert.Equal((false, "16", "Certified"), (bronze.Open, bronze.Status, bronze.StatusName));
        Assert.Null(TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
            { Certification = "Bronze", CertificationStatus = 6, CertificationStatusDate = Now.AddYears(-2) }, rules, Now, readSince: Now.AddMonths(-13)));
        // At 6 a Desktop + site case is not certified: its site assessment is still to come.
        Assert.True(TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
            { Certification = "Silver", CertificationStatus = 6, CertificationStatusDate = Now.AddDays(-3) }, rules, Now)!.Open);
        // A Silver case whose stored flow is Desktop only ends at 6 too.
        Assert.False(TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow
            { Certification = "Silver", AssessmentFlow = "Desktop", CertificationStatus = 6, CertificationStatusDate = Now.AddDays(-3) }, rules, Now)!.Open);
        // A rejection is not a closing of the trend; an unknown status is not a case.
        Assert.Null(TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow { Certification = "Silver", CertificationStatus = 99 }, rules, Now));
        Assert.Null(TatDashboardData.FromCase(PortalSystem.Main, new TatDashboardData.CaseRow { Certification = "Silver", CertificationStatus = 11 }, rules, Now));
    }

    [Fact]
    public void An_incentive_application_reads_its_scheme_tat_and_owner()
    {
        var rules = new TatRules([new(Scheme, "WithAgency", 3)], [new(1, "Submission to payment", null, "Submitted", "Paid", 60)]);
        var names = new Dictionary<string, string> { [Scheme] = "Plant upgrade" };
        var open = TatDashboardData.FromIncentive(new TatDashboardData.IncentiveRow
        {
            Id = 7, SchemeCode = Scheme, SchemeStatus = "WithAgency", VerificationStatus = 1, SubmittedOn = Now.AddDays(-14), AllotmentDate = Now.AddDays(-10),
            CertificationBodyUserId = "INCAGY", AgencyName = "Incentive Agency",
        }, names, rules, Now)!;
        Assert.Equal(("Plant upgrade", O.IncentiveAgency, "Incentive Agency", 7.0), (open.LevelName, open.OwnerType, open.OwnerName, open.LateDays!.Value));

        var paid = TatDashboardData.FromIncentive(new TatDashboardData.IncentiveRow
        {
            Id = 8, SchemeCode = Scheme, SchemeStatus = "Approved", VerificationStatus = 6, SubmittedOn = Now.AddDays(-50), DecidedOn = Now.AddDays(-10),
            ApproverDateOfReceiptOfPayment = Now.AddDays(-5),
        }, names, rules, Now)!;
        Assert.Equal(("Paid", false, true), (paid.Status, paid.Open, paid.ClosedWithin!.Value));
        Assert.Null(TatDashboardData.FromIncentive(new TatDashboardData.IncentiveRow { SchemeCode = Scheme, SchemeStatus = "Draft" }, names, rules, Now));
    }

    // ------------------------------------------------------------------ who may view (the API)

    [Fact]
    public async Task The_admin_sees_every_module_and_the_drill_down()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        var tiles = json.GetProperty("summary").GetProperty("modules").EnumerateArray().ToDictionary(m => m.GetProperty("module").GetString()!);
        Assert.Equal(2, tiles["Assessment"].GetProperty("open").GetInt32());
        Assert.Equal(1, tiles["Assessment"].GetProperty("delayed").GetInt32());   // 12 days in desktop assessment, 5 allowed
        Assert.Equal(1, tiles["Assessment"].GetProperty("waitingOnMsme").GetInt32());
        Assert.Equal(1, tiles["Incentives"].GetProperty("delayed").GetInt32());
        Assert.Contains(json.GetProperty("summary").GetProperty("namedOwners").EnumerateArray(), n => n.GetProperty("name").GetString() == "A Assessor");
        Assert.Equal(JsonValueKind.Null, json.GetProperty("scopeStates").ValueKind);

        var cases = JsonDocument.Parse(await client.GetStringAsync(Url + "/cases?kind=delayed")).RootElement;
        Assert.Equal(["ZEDM1", "ZEDM4"], cases.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("zedId").GetString()).Order());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?kind=nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?module=Unknown")).StatusCode);
    }

    [Fact]
    public async Task A_master_admin_needs_the_admins_tick_and_sees_its_states_only()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);

        _masterAccess = TatDashboardAccess.Stored;
        _masterStates = "27";
        // 2026-12-25: its own agencies first (AGY1 and the incentive agency are its own).
        _host.Sql.Queries[DashboardReach.MainAgenciesSql] = _ =>
        [
            new { UserId = "AGY1", CreatedBy = "MASTER1", IsActive = true, Incentive = false },
            new { UserId = "INCAGY", CreatedBy = "MASTER1", IsActive = true, Incentive = true },
        ];
        client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        var tiles = json.GetProperty("summary").GetProperty("modules").EnumerateArray().ToDictionary(m => m.GetProperty("module").GetString()!);
        Assert.Equal(1, tiles["Assessment"].GetProperty("open").GetInt32());   // ZEDM2 (Maharashtra) only
        Assert.Equal(["MAHARASHTRA"], json.GetProperty("scopeStates").EnumerateArray().Select(s => s.GetString()!.ToUpperInvariant()));
        var me = JsonDocument.Parse(await client.GetStringAsync("/api/auth/me")).RootElement.ToString();
        Assert.Contains(TatDashboardAccess.SubRole, me);

        // 2026-12-12 (the user: "certification will see the certification"): the Certification Master Admin's own module only.
        Assert.Equal(["Assessment"], json.GetProperty("options").GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.All(tiles.Where(m => m.Key != "Assessment"), m => Assert.Equal(0, m.Value.GetProperty("open").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?module=Handholding")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?pickModule=Incentives")).StatusCode);

        // The Incentives Master Admin: the incentives only.
        _masterScreenAccess = IncentivesAdmins.ScreenAccess;
        client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.Equal(["Incentives"], json.GetProperty("options").GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?module=Assessment")).StatusCode);
    }

    [Fact]
    public async Task A_dashboard_admin_needs_the_screen_and_its_hidden_names_stay_hidden()
    {
        _superScreens = "main:registered-msme";
        var client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);

        _superScreens = "main:tat-dashboard,main:hide-names";
        client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Url)).RootElement;
        Assert.True(json.GetProperty("hideNames").GetBoolean());
        Assert.Empty(json.GetProperty("summary").GetProperty("namedOwners").EnumerateArray());
        var cases = JsonDocument.Parse(await client.GetStringAsync(Url + "/cases?kind=open")).RootElement;
        Assert.All(cases.GetProperty("rows").EnumerateArray(), x => Assert.Equal(JsonValueKind.Null, x.GetProperty("ownerName").ValueKind));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/cases?ownerId=ASR1")).StatusCode);
    }

    [Fact]
    public async Task Agencies_and_assessors_given_their_type_see_their_team_or_own_cases()
    {
        // 2026-12-12 (approved Dashboards panel): AGENCY1's two open cases (one with its assessor), and another agency's.
        string? ticks = null;
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            ticks is null ? [] : [new { SettingKey = DashboardTypeAccess.Setting, SettingValue = ticks }];
        _host.Sql.Queries[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            new { Id = 1L, ZedId = "ZEDM1", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-12), CreatedDate = DateTime.Now.AddDays(-40),
                  CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASSESSOR1", StateCode = "9", StateName = "UTTAR PRADESH", UnitName = "Acme Unit",
                  ApplicationReceived = DateTime.Now.AddDays(-40), BasicInfoStatus = DateTime.Now.AddDays(-35) },
            new { Id = 2L, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 14, CertificationStatusDate = DateTime.Now.AddDays(-3), CreatedDate = DateTime.Now.AddDays(-60),
                  CertificationBodyUserId = "AGENCY1", SiteAssessorId = "ASR2", NcCount = 1, NcRoundStatus = 1, StateCode = "27", StateName = "MAHARASHTRA",
                  ApplicationReceived = DateTime.Now.AddDays(-60), BasicInfoStatus = DateTime.Now.AddDays(-58) },
            new { Id = 5L, ZedId = "ZEDM5", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = DateTime.Now.AddDays(-2), CreatedDate = DateTime.Now.AddDays(-20),
                  CertificationBodyUserId = "AGENCY2", DesktopAssessorId = "ASR9", StateCode = "9", StateName = "UTTAR PRADESH",
                  ApplicationReceived = DateTime.Now.AddDays(-20), BasicInfoStatus = DateTime.Now.AddDays(-19) },
        ];
        static int Open(JsonElement json) => json.GetProperty("summary").GetProperty("modules").EnumerateArray()
            .Single(m => m.GetProperty("module").GetString() == "Assessment").GetProperty("open").GetInt32();

        // Not ticked: neither opens it.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "AGENCY1")).GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1")).GetAsync(Url)).StatusCode);

        ticks = "AssessmentAgency:tat=team,Assessor:tat";
        await ForgetSettingsAsync();
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Contains(TatDashboardAccess.SubRole, JsonDocument.Parse(await agency.GetStringAsync("/api/auth/me")).RootElement.ToString());
        // 2026-12-25: its own steps and its people's; ZEDM2 waits for the unit, which only "Show all steps" shows, when the Admin allows it.
        Assert.Equal(1, Open(JsonDocument.Parse(await agency.GetStringAsync(Url)).RootElement));
        Assert.Equal(1, Open(JsonDocument.Parse(await agency.GetStringAsync(Url + "?all=true")).RootElement));
        ticks = "AssessmentAgency:tat=team,AssessmentAgency:all,Assessor:tat";
        await ForgetSettingsAsync();
        Assert.Equal(1, Open(JsonDocument.Parse(await agency.GetStringAsync(Url)).RootElement));
        Assert.Equal(2, Open(JsonDocument.Parse(await agency.GetStringAsync(Url + "?all=true")).RootElement));
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal(1, Open(JsonDocument.Parse(await assessor.GetStringAsync(Url)).RootElement));
        var rows = JsonDocument.Parse(await assessor.GetStringAsync(Url + "/cases?kind=open")).RootElement.GetProperty("rows").EnumerateArray();
        Assert.Equal(["ZEDM1"], rows.Select(r => r.GetProperty("zedId").GetString()));

        // "Own cases": only the open cases waiting on the agency itself (neither is), read live.
        ticks = "AssessmentAgency:tat=own,Assessor:tat";
        await ForgetSettingsAsync();
        Assert.Equal(0, Open(JsonDocument.Parse(await agency.GetStringAsync(Url)).RootElement));
    }

    /// <summary>Empties the settings' 30-second cache.</summary>
    private Task ForgetSettingsAsync() =>
        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Zed.Core.Data.IPortalSettings>(_host.Services)
            .SetAsync("Test.Unused", null, "TEST");

    [Fact]
    public async Task Other_staff_cannot_open_it()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public void The_operation_admins_get_the_screen_only_from_an_owner_that_has_it()
    {
        static bool Has(params string[] subRoles) =>
            SubUserPermissions.For((int)UserRole.MasterAdmin, subRoles, PortalSystem.Main).Any(p => p.Key == "tat-dashboard");
        Assert.False(Has());
        Assert.True(Has(TatDashboardAccess.SubRole));
        Assert.False(Has(IncentivesAdmins.SubRole));
        Assert.True(Has(IncentivesAdmins.SubRole, TatDashboardAccess.SubRole));
        // 2026-12-06: the Consultancy Master Admin's too (its handholding cases), and the Surveillance Master Admin's (its surveillance cases).
        Assert.Single(SubUserPermissions.For((int)UserRole.MasterAdmin, [TatDashboardAccess.SubRole], PortalSystem.Consultancy).Where(p => p.Key == "tat-dashboard"));
        Assert.Single(SubUserPermissions.For((int)UserRole.MasterAdmin, [TatDashboardAccess.SubRole], PortalSystem.Surveillance).Where(p => p.Key == "tat-dashboard"));
        Assert.Contains(DashboardScreens.Screens, s => s.Key == "tat-dashboard" && s.Routes.Contains("/staff/tat-dashboard"));
        Assert.True(DashboardScreens.IsSetting("mis-edit"));
        // 2026-12-03 (approved MIS module): the MIS dashboard has its page now.
        Assert.Contains("/staff/mis-dashboard", DashboardScreens.Screens.Single(s => s.Key == "mis-dashboard").Routes);
    }

    // ------------------------------------------------------------------ the incentive TAT

    [Fact]
    public async Task The_admin_keeps_the_incentive_tat_per_scheme()
    {
        // The product owner (2026-12-03): "keep in admin": the Admin sets it, the Incentives Master Admin does not.
        const string Api = "/api/staff/incentives-tat";
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Api)).StatusCode);   // the main Master Admin
        _masterScreenAccess = IncentivesAdmins.ScreenAccess;
        var incentives = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await incentives.GetAsync(Api)).StatusCode);   // the Incentives Master Admin

        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Api)).RootElement;
        Assert.Equal("Incentives", json.GetProperty("module").GetString());
        Assert.Equal(("PLANTUP", "Plant upgrade"), (json.GetProperty("levels")[0].GetProperty("code").GetString(), json.GetProperty("levels")[0].GetProperty("name").GetString()));
        Assert.Equal(3, json.GetProperty("days").GetProperty(Scheme).GetProperty("WithAgency").GetInt32());
        Assert.Contains(json.GetProperty("statuses").EnumerateArray(), s => s.GetProperty("code").GetString() == "Paid" && s.GetProperty("final").GetBoolean());

        var saved = await client.PutAsJsonAsync($"{Api}/days/{Scheme}", new { days = new[] { new { status = "Submitted", days = (int?)2 }, new { status = "Correction", days = (int?)null } } });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var calls = _host.Sql.Calls.Where(c => c.Name == IncentiveTatStore.SaveStatusDaySql).ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal([Scheme, Scheme], calls.Select(c => FakeSql.Arg(c.Args, "Certification")));
        Assert.Contains("Module = 'Incentives'", IncentiveTatStore.SaveStatusDaySql);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"{Api}/days/NOSUCH", new { days = new[] { new { status = "Submitted", days = 2 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"{Api}/days/{Scheme}", new { days = new[] { new { status = "Paid", days = 2 } } })).StatusCode);

        var added = await client.PostAsJsonAsync($"{Api}/relations", new { name = "Submission to payment", certification = Scheme, fromStatus = "Submitted", toStatus = "Paid", days = 60, isActive = true });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == IncentiveTatStore.InsertRelationSql);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{Api}/relations", new { name = "X", fromStatus = "Paid", toStatus = "Submitted", days = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"{Api}/relations/suggested", null)).StatusCode);
    }

    [Fact]
    public void The_assessment_tat_never_reads_the_incentive_rows()
    {
        Assert.True(TatCatalog.IsIncentiveCode("WithAgency"));
        Assert.False(TatCatalog.IsIncentiveCode("15"));
        Assert.False(TatCatalog.IsIncentiveCode("registered"));
        // No code is in both: the primary key (Certification, StatusCode) and the readers can tell the modules apart.
        foreach (var system in new[] { PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance })
            Assert.DoesNotContain(TatCatalog.For(system), p => TatCatalog.IsIncentiveCode(p.Code));
    }
}
