using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.Users;
using Zed.Portal.Features.Staff.Expenditure;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-18 (approved design "Expenditure monitoring"): rates, purchase orders, the allotment stop, figures, invoices.</summary>
public sealed class ExpenditureTests : IDisposable
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, int> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ADMIN1"] = 1, ["AGENCY1"] = 2, ["AGENCY2"] = 2, ["MASTER1"] = 7, ["MASTER2"] = 7,
    };

    private readonly TestHost _host = new();
    private int _lockedCases;

    public ExpenditureTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
        {
            var id = FakeSql.Arg(args, "UserId") ?? "";
            return Users.TryGetValue(id, out var role)
                ? FakeSql.Sets([new { UserId = id.ToUpperInvariant(), UserName = id + " name", RoleId = role, Email = id.ToLowerInvariant() + "@zed.test" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        };
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 1 }]);
        // AGENCY1 was created by MASTER1, AGENCY2 by MASTER2.
        _host.Sql.Queries[ExpenditureParties.PartiesSql] = _ =>
        [
            new { UserId = "AGENCY1", UserName = "Mahavir Agency", CreatedBy = "MASTER1", IsActive = true },
            new { UserId = "AGENCY2", UserName = "Other Agency", CreatedBy = "MASTER2", IsActive = true },
        ];
        _host.Sql.Queries[ExpenditureParties.MastersSql] = _ => [new { UserId = "MASTER1" }, new { UserId = "MASTER2" }];
        // 2026-12-15: the invoice mails' recipients.
        _host.Sql.Queries[ExpenditureInvoiceMails.MastersSql] = _ =>
            [new { UserId = "MASTER1", UserName = "Master One", Email = "master1@zed.test" }, new { UserId = "MASTER2", UserName = "Master Two", Email = "master2@zed.test" }];
        _host.Sql.Queries[ExpenditureInvoiceMails.PartySql] = args =>
            [new { UserId = FakeSql.Arg(args, "Id"), UserName = FakeSql.Arg(args, "Id") + " name", Email = FakeSql.Arg(args, "Id")!.ToLowerInvariant() + "@zed.test" }];
        foreach (var sql in ExpenditureRates.LockSql(Expenditure.Agency)) _host.Sql.Queries[sql] = _ => [new { Cases = _lockedCases }];
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> SignIn(string user) => UsersMastersLogin.SignInAsync(_host, user);

    // ------------------------------------------------------------------ rules

    [Fact]
    public void A_case_counts_once_the_last_step_of_its_flow_is_done()
    {
        // Completed: certified (6 / 16); rejected only with the assessor of the flow's last step on the record.
        // 2026-11-27 (workflow review): a 6 counts as completed only when certified (desktop certificate or a certified phase): a
        // Desktop + Onsite / Remote case passes 6 before its visit, an Onsite / Remote only case right after its allotment.
        Assert.Contains(ExpenditureSweep.MainCertified, ExpenditureSweep.MainSql);
        Assert.DoesNotContain("C.CertificationStatus IN (6, 16)", ExpenditureSweep.MainSql);
        Assert.Contains("C.CertificationStatus = 6 AND (NULLIF(LTRIM(RTRIM(C.DaCertificateNo)), '') IS NOT NULL", ExpenditureSweep.MainCertified);
        Assert.Contains("ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')", ExpenditureSweep.MainCertified);
        // 2026-12-09: the case's own flow (else its level's) and the Admin's rules (Expenditure rates → "When each rate applies").
        Assert.Contains("F.Flow IN @RejectLast AND (CASE WHEN F.Flow = 'Desktop' THEN C.DesktopAssessorId ELSE C.SiteAssessorId END) IS NOT NULL",
            ExpenditureSweep.MainSql);
        Assert.Contains("F.Flow IN @CertifiedFlows AND " + ExpenditureSweep.MainCertified, ExpenditureSweep.MainSql);
        Assert.Contains("LTRIM(RTRIM(C.AssessmentFlow)) IN ('Desktop', 'Remote', 'Onsite', 'DesktopRemote', 'DesktopOnsite')", ExpenditureSweep.MainSql);
        Assert.Contains("WHERE C.ExpCountedOn IS NULL", ExpenditureSweep.MainSql);
        // The rate in force on the date it counted (current rows of the sets only).
        Assert.Contains("R.SupersededOn IS NULL", ExpenditureSweep.MainSql);
        Assert.Contains("R.EffectiveFrom <= CAST(ISNULL(C.CertificationStatusDate, GETDATE()) AS date) ORDER BY R.EffectiveFrom DESC", ExpenditureSweep.MainSql);
        Assert.Contains("ZED_SURVEILLANCE.dbo.MsmeCertifications", ExpenditureSweep.SurveillanceSql);
        Assert.Contains("'Surveillance'", ExpenditureSweep.SurveillanceSql);
        // A milestone (the user, 2026-11-18): milestone k counts when the MSME's payment of k+1 succeeds (its first payment
        // record, whatever the payment type); the level's last milestone when the unit is certified at the level on main.
        var m2 = ExpenditureSweep.MilestoneSql(2);
        Assert.Contains("WHEN C.Certification IN @PaidLevels THEN (SELECT MIN(P.CreatedDate) FROM dbo.MsmePaymentInfo P", m2);
        Assert.Contains("P.MileStoneNum = '3'", m2);
        Assert.DoesNotContain("PaymentType", m2);
        Assert.Contains("WHEN C.Certification IN @LastLevels THEN", m2);
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications M WHERE M.ZedId = C.ZedId AND M.Certification = C.Certification", m2);
        Assert.Contains("M.CertificationStatus = 16 OR (M.CertificationStatus = 6", m2);
        // ... not an older certificate (before milestone 1 was paid), and not before the last milestone itself was paid.
        Assert.Contains(">= ISNULL((SELECT MIN(P.CreatedDate) FROM dbo.MsmePaymentInfo P WHERE P.ZedId = C.ZedId AND P.Certification = C.Certification AND P.MileStoneNum = '1')", m2);
        Assert.Contains("WHEN X.PaidOn > X.CertifiedOn THEN X.PaidOn", m2);
        Assert.Contains("C.NcCount >= 2 AND D.CountedOn IS NOT NULL", m2);
        Assert.DoesNotContain("CertificationStatus = 100", m2);
        Assert.Contains("ZEDCS_V2_LIVE.dbo.ExpenditureRates", m2);
        Assert.Contains("R.EffectiveFrom <= CAST(D.CountedOn AS date)", m2);
        Assert.Contains("ExpM2Rate", m2);
        // Silver 3 milestones, Gold 2, ZED-X 1: milestone 2 is paid-counted for Silver, the last for Gold, none for ZED-X.
        var levels = new Dictionary<string, int> { ["Silver"] = 3, ["Gold"] = 2, ["ZEDX"] = 1 };
        var args = ExpenditureSweep.MilestoneArgs(levels, 2);
        Assert.Equal(["Silver"], (List<string>)args.GetType().GetProperty("PaidLevels")!.GetValue(args)!);
        Assert.Equal(["Gold"], (List<string>)args.GetType().GetProperty("LastLevels")!.GetValue(args)!);
        var first = ExpenditureSweep.MilestoneArgs(levels, 1);
        Assert.Equal(["Silver", "Gold"], (List<string>)first.GetType().GetProperty("PaidLevels")!.GetValue(first)!);
        Assert.Equal(["ZEDX"], (List<string>)first.GetType().GetProperty("LastLevels")!.GetValue(first)!);
        // A finished milestone waiting for the next payment stays committed to the organisation's PO.
        Assert.Contains("CASE WHEN C.NcCount >= 1 AND C.ExpM1CountedOn IS NULL THEN 1 ELSE 0 END", PoLimits.ConsultancyInProgressSql);
    }

    /// <summary>2026-12-09 (the user: "I want to see the rules also for applicability of rates here and can amend the same based on the statuses").</summary>
    [Fact]
    public void The_admins_count_rules_choose_the_statuses_and_payments()
    {
        var standard = ExpenditureCountRules.Defaults;
        // The standard rules: every flow certified, a rejection after the last step, a visit at 6 / 16 or rejected after it.
        var args = ExpenditureSweep.MainArgs(standard, new Dictionary<string, string> { ["Bronze"] = "Desktop", ["Silver"] = "DesktopOnsite" });
        List<string> Get(string name) => args.Get<List<string>>(name);
        Assert.Equal(["Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite"], Get("CertifiedFlows"));
        Assert.Equal(5, Get("RejectLast").Count);
        Assert.Empty(Get("RejectAny"));
        Assert.Equal(["Bronze"], Get("LvDesktop"));
        Assert.Empty(args.Get<List<int>>("ReachDesktopOnsite"));
        Assert.Equal([6, 16], standard.SurveillanceReached());

        // Desktop + Onsite counts from the onsite quality check (15 and the later 16); any rejection of Onsite only counts.
        var input = new ExpenditureCountRules
        {
            Completed = new() { ["DesktopOnsite"] = 15, ["Desktop"] = 6 },
            Rejected = new() { ["Onsite"] = ExpenditureCountRules.RejectAny },
            SurveillanceAt = 13,
            SurveillanceRejected = false,
            Milestone = ExpenditureCountRules.OwnPaid,
        };
        Assert.Null(ExpenditureCountRules.Problem(input, out var rules));
        Assert.False(rules.Completed.ContainsKey("Desktop"));   // its certified status: the standard rule
        Assert.Equal([15, 16], rules.ReachedCodes("DesktopOnsite"));
        Assert.Null(rules.ReachedCodes("Remote"));
        args = ExpenditureSweep.MainArgs(rules, new Dictionary<string, string>());
        Assert.DoesNotContain("DesktopOnsite", Get("CertifiedFlows"));
        Assert.Equal([15, 16], args.Get<List<int>>("ReachDesktopOnsite"));
        Assert.Equal(["Onsite"], Get("RejectAny"));
        Assert.Equal([6, 16, 13, 14, 15], rules.SurveillanceReached());
        var surv = ExpenditureSweep.SurveillanceArgs(rules);
        Assert.False((bool)surv.GetType().GetProperty("Rejected")!.GetValue(surv)!);
        // A milestone counts when it is paid: Silver's milestone 2 by its own payment; Gold's last one still when certified.
        var m = ExpenditureSweep.MilestoneArgs(new Dictionary<string, int> { ["Silver"] = 3, ["Gold"] = 2 }, 2, rules);
        Assert.Equal(["Silver"], (List<string>)m.GetType().GetProperty("OwnLevels")!.GetValue(m)!);
        Assert.Equal(["Gold"], (List<string>)m.GetType().GetProperty("LastLevels")!.GetValue(m)!);
        Assert.Contains("WHEN C.Certification IN @OwnLevels THEN (SELECT MIN(P.CreatedDate) FROM dbo.MsmePaymentInfo P", ExpenditureSweep.MilestoneSql(2));

        // Stored and read back; nonsense is refused, and an unreadable setting is the standard rules.
        Assert.Equal([15, 16], ExpenditureCountRules.Parse(rules.Serialize()).ReachedCodes("DesktopOnsite"));
        Assert.NotNull(ExpenditureCountRules.Problem(input with { Completed = new() { ["DesktopOnsite"] = 4 } }, out _));   // not a status of that flow
        Assert.NotNull(ExpenditureCountRules.Problem(input with { Milestone = "later" }, out _));
        Assert.Null(ExpenditureCountRules.Parse("{not json").ReachedCodes("DesktopOnsite"));
        // 2026-12-13 (Admin audit follow-up): "after the desktop assessment" only for a flow with a desktop step, as the page.
        Assert.Contains("no desktop step", ExpenditureCountRules.Problem(input with { Rejected = new() { ["Onsite"] = ExpenditureCountRules.RejectDesktop } }, out _));
        Assert.Contains("no desktop step", ExpenditureCountRules.Problem(input with { Rejected = new() { ["Desktop"] = ExpenditureCountRules.RejectDesktop } }, out _));
        Assert.Null(ExpenditureCountRules.Problem(input with { Rejected = new() { ["DesktopRemote"] = ExpenditureCountRules.RejectDesktop } }, out _));
        // One stored before the check reads as the standard rule for that flow, the rest of the setting kept.
        var stale = ExpenditureCountRules.Parse((input with { Rejected = new() { ["Onsite"] = ExpenditureCountRules.RejectDesktop } }).Serialize());
        Assert.Equal((ExpenditureCountRules.RejectLast, ExpenditureCountRules.OwnPaid), (stale.RejectedOf("Onsite"), stale.Milestone));
    }

    [Fact]
    public void A_po_stops_when_its_cases_are_used_or_in_progress()
    {
        var day = new DateTime(2026, 4, 2);
        Assert.Equal("NoPo", new PoLevelStatus("A", "Bronze", 0, 5, 0, null).State);
        Assert.False(new PoLevelStatus("A", "Bronze", 0, 5, 0, null).Stopped);
        var open = new PoLevelStatus("A", "Bronze", 500, 300, 12, day);
        Assert.Equal(("Open", 188, 62), (open.State, open.Left, open.Percent));
        var low = new PoLevelStatus("A", "Silver", 120, 106, 5, day);
        Assert.Equal(("Low", 9), (low.State, low.Left));
        var stopped = new PoLevelStatus("A", "Gold", 40, 36, 4, day);
        Assert.True(stopped.Stopped);
        Assert.Equal(("Stopped", 0, 100), (stopped.State, stopped.Left, stopped.Percent));
        Assert.Contains("40 of 40 cases", PoLimits.StoppedMessage(stopped, "Mahavir Agency", "Gold"));
        // Surveillance visits do not use PO cases.
        Assert.Contains("X.Kind <> 'Surveillance'", PoLimits.MainUsedSql);
    }

    [Fact]
    public void Invoice_figures_add_gst_to_the_months_cases()
    {
        var oct = new DateTime(2026, 10, 1);
        var counts = new List<ExpenditureQueries.MonthCount>
        {
            new() { Month = oct, Kind = Expenditure.Completed, Cases = 41, Amount = 123000 },
            new() { Month = oct, Kind = Expenditure.Rejected, Cases = 3, Amount = 4500 },
            new() { Month = oct, Kind = Expenditure.Surveillance, Cases = 14, Amount = 28000 },
            new() { Month = oct.AddMonths(-1), Kind = Expenditure.Completed, Cases = 9, Amount = 1 },
        };
        var f = ExpenditureInvoices.Figure(oct, counts, 18);
        Assert.Equal((41, 3, 14, 58, 155500m, 183490m), (f.Completed, f.Rejected, f.Surveillance, f.Cases, f.Amount, f.Total));
        Assert.True(ExpenditureInvoices.ValidInvoiceNo("MA/26-27/031"));
        Assert.False(ExpenditureInvoices.ValidInvoiceNo("<script>"));
    }

    // ------------------------------------------------------------------ Admin → Fees → Expenditure rates

    [Fact]
    public async Task Only_the_admin_sees_and_saves_the_rates()
    {
        foreach (var user in new[] { "MASTER1", "AGENCY1" })
        {
            var other = await SignIn(user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/expenditure-rates")).StatusCode);
        }
        var admin = await SignIn("ADMIN1");
        var rates = await admin.GetFromJsonAsync<ExpenditureRatesController.RatesResponse>("/api/staff/expenditure-rates", Web);
        Assert.Equal(18m, rates!.GstPercent);
        Assert.Contains(rates.AgencyLevels, l => l.Level == "Bronze" && l.Flow == "Desktop only");
        // Milestones per level come from the Consultancy fee master; 3 without rows.
        Assert.All(rates.ConsultantLevels, l => Assert.Equal(3, l.Milestones));
        // 2026-12-09: "When each rate applies": the standard rules, each flow's statuses with their names, the surveillance statuses.
        var flow = rates.Rules!.Flows.Single(f => f.Flow == "DesktopOnsite");
        Assert.Equal(16, flow.CertifiedCode);
        Assert.Contains(flow.Statuses, s => s.Code == 15);
        Assert.DoesNotContain(flow.Statuses, s => s.Code is 0 or 1 or 7 or 17 or 99);
        Assert.Contains("Bronze", rates.Rules.Flows.Single(f => f.Flow == "Desktop").Levels);
        Assert.Contains(rates.Rules.SurveillanceStatuses, s => s.Code == 13);
        Assert.Empty(rates.Rules.Rules.Completed);
    }

    [Fact]
    public async Task The_admin_changes_when_a_rate_applies()
    {
        var admin = await SignIn("ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/expenditure-rates/rules", new
        {
            completed = new Dictionary<string, int?> { ["DesktopOnsite"] = 15 },
            rejected = new Dictionary<string, string> { ["Onsite"] = "any" },
            surveillanceAt = (int?)null, surveillanceRejected = true, milestone = "ownPaid", lastMilestone = "certified",
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var saved = _host.Sql.Calls.Last(c => c.Name.Contains("V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == ExpenditureCountRules.Key);
        Assert.Contains("\"DesktopOnsite\":15", FakeSql.Arg(saved.Args, "SettingValue"));
        // The cases not counted yet are counted now with the new rules.
        Assert.Contains(_host.Sql.Calls, c => c.Name == ExpenditureSweep.MainSql);
        // Not a status of the flow: refused; another login: refused.
        var bad = await admin.PutAsJsonAsync("/api/staff/expenditure-rates/rules", new { completed = new Dictionary<string, int?> { ["Desktop"] = 15 }, milestone = "nextPaid", lastMilestone = "certified" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var master = await SignIn("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync("/api/staff/expenditure-rates/rules", new { milestone = "nextPaid", lastMilestone = "certified" })).StatusCode);
    }

    [Fact]
    public async Task A_rate_set_is_added_with_its_date_of_effect_and_reprices_the_cases_not_approved()
    {
        var admin = await SignIn("ADMIN1");
        var from = DateTime.Today.AddDays(10).ToString("yyyy-MM-dd");
        var r = await admin.PutAsJsonAsync("/api/staff/expenditure-rates", new
        {
            kind = "Agency", effectiveFrom = from, edit = false, gstPercent = 18,
            levels = new[] { new { level = "Bronze", completed = 3000, rejected = 1500, surveillance = 2000 } },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var save = _host.Sql.Calls.Single(c => c.Name.StartsWith("SET XACT_ABORT ON; BEGIN TRAN; UPDATE dbo.ExpenditureRates SET SupersededOn"));
        Assert.Equal("Bronze", FakeSql.Arg(save.Args, "L0"));
        Assert.Equal("3000", FakeSql.Arg(save.Args, "C0"));
        Assert.Contains(_host.Sql.Calls, c => c.Name == ExpenditureRates.RepriceSql(Expenditure.Agency));

        // 2026-12-13 (Admin audit): a failed re-pricing is said, not only logged.
        _host.Sql.Executes[ExpenditureRates.RepriceSql(Expenditure.Agency)] = (_, _) => throw new RepriceFailure();
        var edit = await admin.PutAsJsonAsync("/api/staff/expenditure-rates", new
        {
            kind = "Agency", effectiveFrom = DateTime.Today.AddDays(20).ToString("yyyy-MM-dd"), edit = false, gstPercent = 18,
            levels = new[] { new { level = "Bronze", completed = 3000, rejected = 1500, surveillance = 2000 } },
        });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.EndsWith(ExpenditureRatesController.RepriceFailed, (await edit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        _host.Sql.Executes.TryRemove(ExpenditureRates.RepriceSql(Expenditure.Agency), out _);

        // A level with more milestones than it has is refused.
        var bad = await admin.PutAsJsonAsync("/api/staff/expenditure-rates", new
        {
            kind = "Consultant", effectiveFrom = from, edit = false, gstPercent = 18,
            levels = new[] { new { level = "Silver", milestones = new decimal?[] { 1, 2, 3, 4 } } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("Please enter the GST % (0 to 100).", await (await admin.PutAsJsonAsync("/api/staff/expenditure-rates",
            new { kind = "Agency", effectiveFrom = from, gstPercent = 120, levels = Array.Empty<object>() })).ProblemTitle());
    }

    [Fact]
    public async Task A_rate_set_is_read_only_once_an_approved_invoice_has_its_cases()
    {
        var from = new DateTime(2026, 11, 1);
        _host.Sql.Queries[ExpenditureRates.ListSql] = _ => [new
        {
            Id = 1, Kind = "Agency", EffectiveFrom = from, Level = "Bronze", RateCompleted = 3000m, GstPercent = 18m, SavedBy = "ADMIN1", SavedOn = from,
        }];
        _lockedCases = 4;
        var admin = await SignIn("ADMIN1");
        var rates = await admin.GetFromJsonAsync<ExpenditureRatesController.RatesResponse>("/api/staff/expenditure-rates", Web);
        Assert.True(rates!.Sets.Single().Locked);
        var r = await admin.PutAsJsonAsync("/api/staff/expenditure-rates", new
        {
            kind = "Agency", effectiveFrom = "2026-11-01", edit = true, gstPercent = 18,
            levels = new[] { new { level = "Bronze", completed = 3500 } },
        });
        Assert.Equal("The rate set of 01-11-2026 is read-only: an approved invoice includes cases priced with it.", await r.ProblemTitle());
        var dup = await admin.PutAsJsonAsync("/api/staff/expenditure-rates", new
        {
            kind = "Agency", effectiveFrom = "2026-11-01", edit = false, gstPercent = 18, levels = new[] { new { level = "Bronze", completed = 3500 } },
        });
        Assert.Contains("exists", await dup.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO dbo.ExpenditureRates"));
    }

    // ------------------------------------------------------------------ purchase orders

    [Fact]
    public async Task Only_the_master_admin_who_created_the_agency_adds_its_po()
    {
        var po = new { partyId = "AGENCY1", level = "Gold", poNumber = "QCI/ZED/PO/2026/116", poDate = "2026-04-02", cases = 40 };
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("MASTER2")).PostAsJsonAsync("/api/staff/expenditure/po", po)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("ADMIN1")).PostAsJsonAsync("/api/staff/expenditure/po", po)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("MASTER2")).GetAsync("/api/staff/expenditure/po?partyId=AGENCY1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("ADMIN1")).GetAsync("/api/staff/expenditure/po?partyId=AGENCY1")).StatusCode);

        var master = await SignIn("MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync("/api/staff/expenditure/po", po)).StatusCode);
        var add = _host.Sql.Calls.Single(c => c.Name == PurchaseOrdersController.AddSql);
        Assert.Equal(("AGENCY1", "Gold", "40", "Added"), (FakeSql.Arg(add.Args, "PartyId"), FakeSql.Arg(add.Args, "Level"), FakeSql.Arg(add.Args, "Cases"), FakeSql.Arg(add.Args, "Type")));
        Assert.Equal(HttpStatusCode.BadRequest, (await master.PostAsJsonAsync("/api/staff/expenditure/po", po with { cases = 0 })).StatusCode);
    }

    /// <summary>2026-12-24 (Consultancy Master Admin audit): a Master Admin limited to Silver could add, edit and reopen the purchase orders of any level.</summary>
    [Fact]
    public async Task A_master_admin_limited_to_some_levels_changes_the_purchase_orders_of_those_levels_only()
    {
        _host.Sql.Queries[LoginScopes.Sql] = args => FakeSql.Arg(args, "UserId") == "MASTER1"
            ? [new { SectorActivity = (string?)null, ScopeLevels = "Silver", ScopeStates = (string?)null }] : [];
        var master = await SignIn("MASTER1");
        var gold = new { partyId = "AGENCY1", level = "Gold", poNumber = "PO-SCOPE", poDate = "2026-04-02", cases = 40 };
        var refused = await master.PostAsJsonAsync("/api/staff/expenditure/po", gold);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("Your login does not cover Gold.", await refused.ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync("/api/staff/expenditure/po", gold with { level = "ZED-X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsJsonAsync("/api/staff/expenditure/po/reopen",
            new { partyId = "AGENCY1", level = "Gold", reason = "More units", extraCases = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsync("/api/staff/expenditure/po/bulk",
            Bulk("AGENCY1", new { level = "Gold", poNumber = "PO-B", poDate = Today, cases = "5" }))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == PurchaseOrdersController.AddSql || c.Name == PurchaseOrdersController.AmendSql);

        // Offered its own level only, and the summary has no other level.
        var view = await master.GetFromJsonAsync<PurchaseOrdersController.PoView>("/api/staff/expenditure/po?partyId=AGENCY1", Web);
        Assert.Equal(["Silver"], view!.LevelOptions.Select(l => l.Code));
        Assert.All(view.Levels, l => Assert.Equal("Silver", l.Level));
        var summary = await master.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        Assert.All(summary!.Rows, r => Assert.Equal("Silver", r.Level));
        Assert.Equal(["Silver"], summary.Levels.Select(l => l.Code));

        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync("/api/staff/expenditure/po", gold with { level = "Silver" })).StatusCode);
    }

    [Fact]
    public async Task Reopen_asks_a_reason_and_extra_cases_or_a_new_po()
    {
        _host.Sql.Queries[PurchaseOrdersController.ListSql] = _ =>
            [new { Id = 7, PartyId = "AGENCY1", Level = "Gold", PoNumber = "QCI/ZED/PO/2026/116", PoDate = new DateTime(2026, 4, 2), Cases = 40 }];
        var master = await SignIn("MASTER1");
        Assert.Equal("Please enter the reason for reopening.",
            await (await master.PostAsJsonAsync("/api/staff/expenditure/po/reopen", new { partyId = "AGENCY1", level = "Gold", extraCases = 10 })).ProblemTitle());
        Assert.Equal("Please enter either the extra cases or a new purchase order.",
            await (await master.PostAsJsonAsync("/api/staff/expenditure/po/reopen", new { partyId = "AGENCY1", level = "Gold", reason = "More units" })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK,
            (await master.PostAsJsonAsync("/api/staff/expenditure/po/reopen", new { partyId = "AGENCY1", level = "Gold", reason = "More units", extraCases = 10 })).StatusCode);
        var amend = _host.Sql.Calls.Single(c => c.Name == PurchaseOrdersController.AmendSql);
        Assert.Equal(("7", "10", "More units"), (FakeSql.Arg(amend.Args, "Id"), FakeSql.Arg(amend.Args, "Extra"), FakeSql.Arg(amend.Args, "Reason")));
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync("/api/staff/expenditure/po/reopen", new
        {
            partyId = "AGENCY1", level = "Gold", reason = "New financial year", poNumber = "QCI/ZED/PO/2027/001", poDate = "2026-11-01", cases = 50,
        })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == PurchaseOrdersController.AddSql && FakeSql.Arg(c.Args, "Type") == "NewPo");
    }

    // ------------------------------------------------------------------ 2026-12-15: the side panel's several POs at once

    private static MultipartFormDataContent Bulk(string party, params object[] items)
    {
        var form = new MultipartFormDataContent { { new StringContent(party), "partyId" } };
        for (var i = 0; i < items.Length; i++)
            foreach (var p in items[i].GetType().GetProperties())
            {
                var value = p.GetValue(items[i]);
                if (value is ValueTuple<byte[], string, string> f)
                {
                    var c = new ByteArrayContent(f.Item1);
                    c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(f.Item3);
                    form.Add(c, $"items[{i}].file", f.Item2);
                }
                else if (value is not null) form.Add(new StringContent(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!), $"items[{i}].{p.Name}");
            }
        return form;
    }

    private static readonly string Today = DateTime.UtcNow.AddMinutes(330).ToString("yyyy-MM-dd");

    private void GoldPoOnRecord() => _host.Sql.Queries[PurchaseOrdersController.ListSql] = _ =>
        [new { Id = 7, PartyId = "AGENCY1", Level = "Gold", PoNumber = "QCI/ZED/PO/2026/116", PoDate = new DateTime(2026, 4, 2), Cases = 40 }];

    private sealed record ItemError(int Index, string Field, string Message);

    private static async Task<List<ItemError>> ErrorsOf(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").Deserialize<List<ItemError>>(Web)!;
    }

    [Fact]
    public async Task Bulk_pos_are_all_checked_and_every_problem_is_answered_at_once()
    {
        GoldPoOnRecord();
        var master = await SignIn("MASTER1");
        var r = await master.PostAsync("/api/staff/expenditure/po/bulk", Bulk("AGENCY1",
            new { level = "Bronze", poNumber = "PO-A", poDate = Today, cases = "10" },
            new { level = "Silver", poNumber = " po-a ", poDate = Today, cases = "ten" },
            new { level = "Gold", poNumber = "PO-B", poDate = Today, cases = "5" },
            new { level = "Bronze", poNumber = "PO-C", poDate = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd"), cases = "5" },
            new { level = "Silver", poNumber = "qci/zed/po/2026/116", poDate = Today, cases = "5", remarks = new string('r', 501),
                file = (System.Text.Encoding.ASCII.GetBytes("MZ not a pdf"), "po.pdf", "application/pdf") },
            new { level = "Platinum", poNumber = "PO-D", poDate = Today, cases = "5", file = (Png, "po.png", "image/png") }));
        var errors = await ErrorsOf(r);
        Assert.Equal(PurchaseOrdersController.BulkProblem, await r.ProblemTitle());
        Assert.Equal(
            ["1:poNumber", "1:cases", "2:reason", "3:poDate", "3:reason", "4:poNumber", "4:remarks", "4:reason", "4:file", "5:level", "5:file"],
            errors.Select(e => $"{e.Index}:{e.Field}").ToList());
        Assert.Equal("The same PO number is on purchase order 1 of this save.", errors[0].Message);
        Assert.Equal("Gold already has a purchase order: please enter the reason for the new one.", errors[2].Message);
        Assert.Equal("The PO date cannot be in the future.", errors[3].Message);
        Assert.Equal("Already used for this agency (Gold, 02 Apr 2026).", errors[5].Message);
        // Silver is on an earlier PO of this save: the second needs a reason too.
        Assert.Equal("Silver already has a purchase order: please enter the reason for the new one.", errors[7].Message);
        Assert.Contains("does not match its type", errors[8].Message);
        Assert.Contains("not allowed", errors[10].Message);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == PurchaseOrdersController.BulkInsertSql);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads", "PurchaseOrders")));

        // One problem: its own message is the title.
        var one = await master.PostAsync("/api/staff/expenditure/po/bulk", Bulk("AGENCY1", new { level = "Gold", poNumber = "PO-B", poDate = Today, cases = "5" }));
        Assert.Equal("Gold already has a purchase order: please enter the reason for the new one.", await one.ProblemTitle());
        Assert.Equal("Please add at least one purchase order.", await (await master.PostAsync("/api/staff/expenditure/po/bulk", Bulk("AGENCY1"))).ProblemTitle());
    }

    [Fact]
    public async Task Bulk_pos_are_saved_together_with_their_copy_remarks_and_reason()
    {
        GoldPoOnRecord();
        var master = await SignIn("MASTER1");
        var r = await master.PostAsync("/api/staff/expenditure/po/bulk", Bulk("AGENCY1",
            new { level = "ZEDX", poNumber = "QCI/ZED/PO/2026/118", poDate = "2026-12-12", cases = "25", file = (Pdf, "PO-118.pdf", "application/pdf") },
            new { level = "Gold", poNumber = "QCI/ZED/PO/2026/119", poDate = "2026-12-12", cases = "30", remarks = " Amendment approved on file no. 12 ", reason = "More units" },
            new { level = "ZEDX", poNumber = "QCI/ZED/PO/2026/120", poDate = "2026-12-12", cases = "5", reason = "Second PO of the batch" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var saves = _host.Sql.Calls.Where(c => c.Name == PurchaseOrdersController.BulkInsertSql).ToList();
        Assert.Equal(["ZEDX:Added:", "Gold:NewPo:More units", "ZEDX:NewPo:Second PO of the batch"],
            saves.Select(c => $"{FakeSql.Arg(c.Args, "Level")}:{FakeSql.Arg(c.Args, "Type")}:{FakeSql.Arg(c.Args, "Reason")}").ToList());
        Assert.Equal("Amendment approved on file no. 12", FakeSql.Arg(saves[1].Args, "Remarks"));
        var file = FakeSql.Arg(saves[0].Args, "PoFile")!;
        Assert.StartsWith("Uploads/PurchaseOrders/AGENCY1/PO_", file);
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, file)));
        Assert.Null(FakeSql.Arg(saves[1].Args, "PoFile"));

        // The copy is read by the managers and the agency itself, not by another master admin or agency.
        _host.Sql.Queries[PurchaseOrdersController.FindSql] = _ =>
            [new { Id = 9, PartyId = "AGENCY1", Level = "ZEDX", PoNumber = "QCI/ZED/PO/2026/118", PoDate = new DateTime(2026, 12, 12), Cases = 25, PoFile = file }];
        var copy = await master.GetAsync("/api/staff/expenditure/po/9/file");
        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        Assert.Equal("application/pdf", copy.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("AGENCY1")).GetAsync("/api/staff/expenditure/po/9/file")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("ADMIN1")).GetAsync("/api/staff/expenditure/po/9/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("MASTER2")).GetAsync("/api/staff/expenditure/po/9/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("AGENCY2")).GetAsync("/api/staff/expenditure/po/9/file")).StatusCode);
    }

    [Fact]
    public async Task Only_the_master_admin_who_created_the_agency_saves_pos_in_bulk()
    {
        var item = new { level = "Bronze", poNumber = "PO-A", poDate = Today, cases = "10" };
        foreach (var who in new[] { "MASTER2", "ADMIN1", "AGENCY1" })
            Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn(who)).PostAsync("/api/staff/expenditure/po/bulk", Bulk("AGENCY1", item))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == PurchaseOrdersController.BulkInsertSql);
    }

    [Fact]
    public async Task Edit_keeps_or_changes_the_remarks_and_replaces_the_po_copy()
    {
        _host.Sql.Queries[PurchaseOrdersController.FindSql] = _ =>
            [new { Id = 7, PartyId = "AGENCY1", Level = "Gold", PoNumber = "QCI/ZED/PO/2026/116", PoDate = new DateTime(2026, 4, 2), Cases = 40, Remarks = "Old" }];
        var master = await SignIn("MASTER1");
        var po = new { poNumber = "QCI/ZED/PO/2026/116", poDate = "2026-04-02", cases = 45 };
        Assert.Equal(HttpStatusCode.OK, (await master.PutAsJsonAsync("/api/staff/expenditure/po/7", po)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.PutAsJsonAsync("/api/staff/expenditure/po/7", new { po.poNumber, po.poDate, po.cases, remarks = " New " })).StatusCode);
        Assert.Equal(PurchaseOrdersController.RemarksTooLong,
            await (await master.PutAsJsonAsync("/api/staff/expenditure/po/7", new { po.poNumber, po.poDate, po.cases, remarks = new string('r', 501) })).ProblemTitle());
        var edits = _host.Sql.Calls.Where(c => c.Name == PurchaseOrdersController.EditSql).ToList();
        Assert.Equal(["1:", "0:New"], edits.Select(c => $"{FakeSql.Arg(c.Args, "KeepRemarks")}:{FakeSql.Arg(c.Args, "Remarks")}").ToList());

        static MultipartFormDataContent Copy(byte[] bytes, string name, string type)
        {
            var c = new ByteArrayContent(bytes);
            c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return new MultipartFormDataContent { { c, "file", name } };
        }
        Assert.Contains("not allowed", await (await master.PostAsync("/api/staff/expenditure/po/7/file", Copy(Png, "po.png", "image/png"))).ProblemTitle());
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("MASTER2")).PostAsync("/api/staff/expenditure/po/7/file", Copy(Pdf, "po.pdf", "application/pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsync("/api/staff/expenditure/po/7/file", Copy(Pdf, "po.pdf", "application/pdf"))).StatusCode);
        var save = Assert.Single(_host.Sql.Calls, c => c.Name == PurchaseOrdersController.FileSql);
        Assert.StartsWith("Uploads/PurchaseOrders/AGENCY1/PO_", FakeSql.Arg(save.Args, "PoFile"));
    }

    // ------------------------------------------------------------------ the allotment stop

    [Fact]
    public async Task Allotment_stops_when_the_agencys_po_is_used_up()
    {
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001", Certification = "Bronze", PUnitName = "Unit 1" }]);
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "AGENCY1", UserName = "Mahavir Agency", DesktopVerification = true },
            new { UserId = "AGENCY2", UserName = "Other Agency", DesktopVerification = true },
        ]);
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 10, FirstPo = new DateTime(2026, 4, 2) }];
        _host.Sql.Queries[PoLimits.MainUsedSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 8 }];
        _host.Sql.Queries[PoLimits.MainInProgressSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 2 }];
        var master = await SignIn("MASTER1");

        var agencies = await master.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot/agencies?zedId=ZEDMSME000001&certification=Bronze");
        var one = agencies.EnumerateArray().Single(a => a.GetProperty("userId").GetString() == "AGENCY1");
        Assert.True(one.GetProperty("poStopped").GetBoolean());
        Assert.Equal(0, one.GetProperty("poLeft").GetInt32());
        var two = agencies.EnumerateArray().Single(a => a.GetProperty("userId").GetString() == "AGENCY2");
        Assert.False(two.GetProperty("poStopped").GetBoolean());
        Assert.Equal(JsonValueKind.Null, two.GetProperty("poLeft").ValueKind);

        var r = await master.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = "ZEDMSME000001", certification = "Bronze", agencyUserId = "AGENCY1" });
        Assert.StartsWith("Allotment to Mahavir Agency for Bronze has stopped", await r.ProblemTitle());
        var bulk = await master.PostAsJsonAsync("/api/staff/assessment/allot/bulk",
            new { units = new[] { new { zedId = "ZEDMSME000001", certification = "Bronze" } }, agencyUserId = "AGENCY1" });
        var result = await bulk.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, result.GetProperty("allotted").GetInt32());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY");
    }

    [Fact]
    public async Task With_the_rule_on_an_agency_without_a_po_for_the_level_is_not_allotted_it()
    {
        // 2026-12-11 (the user: "If there is no PO, no one can do any allotment"): the rule on = no settings row (the test database has it off).
        _host.Sql.Queries.TryRemove(ExpenditureCountRules.MainSql, out _);
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001", Certification = "Bronze", PUnitName = "Unit 1" }]);
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "AGENCY1", UserName = "Mahavir Agency", DesktopVerification = true },
            new { UserId = "AGENCY2", UserName = "Other Agency", DesktopVerification = true },
        ]);
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 10, FirstPo = new DateTime(2026, 4, 2) }];
        var master = await SignIn("MASTER1");

        var agencies = await master.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot/agencies?zedId=ZEDMSME000001&certification=Bronze");
        var one = agencies.EnumerateArray().Single(a => a.GetProperty("userId").GetString() == "AGENCY1");
        Assert.False(one.GetProperty("poStopped").GetBoolean());
        Assert.Equal(10, one.GetProperty("poLeft").GetInt32());
        var two = agencies.EnumerateArray().Single(a => a.GetProperty("userId").GetString() == "AGENCY2");
        Assert.True(two.GetProperty("poStopped").GetBoolean());
        Assert.Equal("Other Agency has no purchase order for Bronze, so it cannot be allotted. The master admin who created it adds the purchase order first.",
            two.GetProperty("poMessage").GetString());

        var r = await master.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = "ZEDMSME000001", certification = "Bronze", agencyUserId = "AGENCY2" });
        Assert.StartsWith("Other Agency has no purchase order for Bronze", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY");
    }

    [Fact]
    public async Task The_admin_turns_the_po_rule_on_or_off_per_portal()
    {
        var admin = await SignIn("ADMIN1");
        var rates = await admin.GetFromJsonAsync<JsonElement>("/api/staff/expenditure-rates");
        Assert.False(rates.GetProperty("poRequired").GetProperty("main").GetBoolean());
        Assert.False(rates.GetProperty("poRequired").GetProperty("consultancy").GetBoolean());

        // 2026-12-13 (Admin audit): a request without both answers is refused (it used to turn both rules off).
        var calls = _host.Sql.Calls.Count;
        Assert.Equal("Please turn the purchase order rule on or off for both portals.",
            await (await admin.PutAsJsonAsync("/api/staff/expenditure-rates/po-rule", new { main = true })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls.Skip(calls), c => c.Name.StartsWith("DELETE FROM dbo.V4Settings") || c.Name.StartsWith("MERGE dbo.V4Settings"));

        var r = await admin.PutAsJsonAsync("/api/staff/expenditure-rates/po-rule", new { main = true, consultancy = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // On = no row (the default); off = "false".
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("DELETE FROM dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == "Expenditure.PoRequired.Main");
        var off = _host.Sql.Calls.Last(c => c.Name.Contains("V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == "Expenditure.PoRequired.Consultancy");
        Assert.Equal("false", FakeSql.Arg(off.Args, "SettingValue"));

        var master = await SignIn("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync("/api/staff/expenditure-rates/po-rule", new { main = false, consultancy = false })).StatusCode);
    }

    // ------------------------------------------------------------------ the Expenditure tab

    [Fact]
    public async Task Cases_counted_before_their_visit_and_invoiced_are_listed_for_the_master_admin()
    {
        // 2026-11-27: 0118 counted the others again; the invoiced ones are listed (only for the agencies the login sees).
        Assert.Contains("C.ExpCaseKind = 'Completed' AND NOT " + ExpenditureSweep.MainCertified, ExpenditureController.EarlyCountsSql);
        _host.Sql.Queries[ExpenditureController.EarlyCountsSql] = _ =>
        [
            new { ZedId = "ZEDM000401", UnitName = "Acme", Level = "Silver", PartyId = "AGENCY1", CountedOn = (DateTime?)new DateTime(2026, 10, 12), Rate = 5000m,
                Status = 8, InvoiceNo = "INV-T1", InvoiceStatus = "Approved" },
            new { ZedId = "ZEDM000402", UnitName = "Other", Level = "Gold", PartyId = "AGENCY9", CountedOn = (DateTime?)new DateTime(2026, 10, 15), Rate = 9000m,
                Status = 6, InvoiceNo = "INV-T9", InvoiceStatus = "Submitted" },
        ];
        var master = await SignIn("MASTER1");
        var rows = await master.GetFromJsonAsync<List<ExpenditureController.EarlyCountView>>("/api/staff/expenditure/review", Web);
        var row = Assert.Single(rows!);   // AGENCY9 is not one of its agencies
        Assert.Equal(("ZEDM000401", "AGENCY1", "2026-10-12", "INV-T1"), (row.ZedId, row.PartyId, row.CountedOn, row.InvoiceNo));
    }

    [Fact]
    public async Task An_operation_admin_limited_to_some_agencies_sees_only_theirs()
    {
        // 2026-12-05 (Operation Admin audit): its Agencies page listed one agency while Expenditure showed every agency's figures.
        _host.Sql.Queries[ExpenditureParties.PartiesSql] = _ =>
        [
            new { UserId = "AGENCY1", UserName = "Mahavir Agency", CreatedBy = "MASTER1", IsActive = true },
            new { UserId = "AGENCY3", UserName = "Third Agency", CreatedBy = "MASTER1", IsActive = true },
        ];
        var subRow = new
        {
            UserId = "MASTER1S01", OwnerUserId = "MASTER1", OwnerRoleId = 7, UserName = "Ops", Email = "ops@zed.test", MobileNo = (string?)null,
            Permissions = "expenditure", IsActive = true, PasswordHash = Zed.Core.Security.PasswordStore.Hash("Sub#Pass123"), FailedLogins = 0,
            LockedUntil = (DateTime?)null, LastLoginAt = (DateTime?)null, CreatedBy = "MASTER1", CreatedAt = DateTime.UtcNow,
            ScopeStates = (string?)null, ScopeAgencies = "AGENCY1",
        };
        _host.Sql.Queries["SELECT UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, ScopeSector, ScopeLevels FROM dbo.V4SubUsers WHERE UserId"] =
            a => string.Equals(FakeSql.Arg(a, "UserId"), "MASTER1S01", StringComparison.OrdinalIgnoreCase) ? [subRow] : [];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = a => FakeSql.Arg(a, "UserId") == "MASTER1"
            ? FakeSql.Sets([new { UserId = "MASTER1", UserName = "Master One", RoleId = 7, IsActive = true, Email = "m@zed.test", MobileNo = "9999999999" }])
            : FakeSql.Sets([]);

        var master = await SignIn("MASTER1");
        var all = await master.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        Assert.Equal(["AGENCY1", "AGENCY3"], all!.Parties.Select(p => p.Code));

        var ops = await _host.CreateBrowserAsync();
        (await ops.PostAsJsonAsync("/api/staff/auth/login", new { userId = "MASTER1S01", password = "Sub#Pass123" })).EnsureSuccessStatusCode();
        var mine = await ops.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        Assert.Equal(["AGENCY1"], mine!.Parties.Select(p => p.Code));
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/expenditure/summary?partyId=AGENCY3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ops.GetAsync("/api/staff/expenditure/cases?partyId=AGENCY3")).StatusCode);
        // The merged territory's former names are not offered.
        Assert.DoesNotContain(mine.States, n => Zed.Portal.Features.Staff.Masters.StateMaster.FormerNames.Contains(n, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_master_admin_sees_the_agencies_it_created()
    {
        _host.Sql.Queries[ExpenditureQueries.MainCountSql] = _ =>
        [
            new { PartyId = "AGENCY1", Level = "Bronze", Kind = "Completed", Cases = 300, Amount = 900000m, Invoiced = 720000m },
            new { PartyId = "AGENCY1", Level = "Bronze", Kind = "Rejected", Cases = 12, Amount = 18000m, Invoiced = 0m },
            new { PartyId = "AGENCY2", Level = "Silver", Kind = "Completed", Cases = 5, Amount = 90000m, Invoiced = 0m },
        ];
        _host.Sql.Queries[ExpenditureQueries.SurveillanceCountSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Kind = "Surveillance", Cases = 31, Amount = 62000m, Invoiced = 0m }];
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 500, FirstPo = new DateTime(2026, 4, 2) }];
        _host.Sql.Queries[PoLimits.MainUsedSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 312 }];

        var master = await SignIn("MASTER1");
        var s = await master.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary?from=2026-04-01&to=2026-11-30", Web);
        var row = Assert.Single(s!.Rows);
        Assert.Equal(("AGENCY1", 300, 12, 31, 188, "Open"), (row.PartyId, row.Completed, row.Rejected, row.Surveillance, row.Balance!.Value, row.PoState));
        Assert.Equal((980000m, 720000m, 260000m), (row.Payable, row.Invoiced, row.Outstanding));
        Assert.Equal(500, s.Cards.PoCases);
        Assert.Equal(["AGENCY1"], s.Parties.Select(p => p.Code));
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/expenditure/summary?partyId=AGENCY2")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/expenditure/summary?from=2026-12-01&to=2026-11-01")).StatusCode);

        var admin = await SignIn("ADMIN1");
        var all = await admin.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        Assert.Equal(2, all!.Rows.Count);
        // 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): with an agency chosen, the Level
        // list holds its levels only (a counted case or a PO), whatever level, state or dates are chosen below it.
        Assert.Contains(all.Levels, l => l.Code == "Gold");
        var two = await admin.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary?partyId=AGENCY2", Web);
        Assert.Equal(["Silver"], two!.Levels.Select(l => l.Code));
        var one = await admin.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary?partyId=AGENCY1&level=Silver&from=2026-04-01", Web);
        Assert.Equal(["Bronze"], one!.Levels.Select(l => l.Code));
        // 2026-11-18: the agency reads its own figures only.
        var own = await (await SignIn("AGENCY1")).GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        Assert.Equal(["AGENCY1"], own!.Rows.Select(r => r.PartyId).Distinct());
    }

    // ------------------------------------------------------------------ monthly invoices

    private static MultipartFormDataContent Invoice(string month, byte[] pdf, string amount = "495600")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(month), "month" }, { new StringContent("MA/26-27/031"), "invoiceNo" },
            { new StringContent(month + "-28"), "invoiceDate" }, { new StringContent(amount), "invoiceAmount" },
        };
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "invoice.pdf");
        return form;
    }

    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");

    [Fact]
    public async Task The_agency_uploads_its_months_invoice_as_a_pdf_with_the_portals_figures()
    {
        var month = DateTime.Today.AddMonths(-1).ToString("yyyy-MM");
        var first = new DateTime(DateTime.Today.AddMonths(-1).Year, DateTime.Today.AddMonths(-1).Month, 1);
        _host.Sql.Queries[ExpenditureQueries.MainMonthSql] = _ =>
            [new { Month = first, Kind = "Completed", Cases = 41, Amount = 123000m }, new { Month = first, Kind = "Rejected", Cases = 3, Amount = 4500m }];
        TaxSubmitted();
        var agency = await SignIn("AGENCY1");

        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsync("/api/staff/expenditure/my/invoices",
            Invoice(month, System.Text.Encoding.ASCII.GetBytes("MZ not a pdf")))).StatusCode);
        Assert.Equal("Please choose a month that has ended.", await (await agency.PostAsync("/api/staff/expenditure/my/invoices",
            Invoice(DateTime.Today.ToString("yyyy-MM"), Pdf))).ProblemTitle());

        // 2026-12-06: a month without cases cannot be invoiced.
        var twoBack = DateTime.Today.AddMonths(-2);
        Assert.StartsWith("There is nothing to invoice for", await (await agency.PostAsync("/api/staff/expenditure/my/invoices",
            Invoice(twoBack.ToString("yyyy-MM"), Pdf))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ExpenditureInvoices.InsertSql);

        var r = await agency.PostAsync("/api/staff/expenditure/my/invoices", Invoice(month, Pdf));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var insert = _host.Sql.Calls.Single(c => c.Name == ExpenditureInvoices.InsertSql);
        Assert.Equal(("AGENCY1", "41", "3"), (FakeSql.Arg(insert.Args, "PartyId"), FakeSql.Arg(insert.Args, "Completed"), FakeSql.Arg(insert.Args, "Rejected")));
        Assert.Equal(127500m, decimal.Parse(FakeSql.Arg(insert.Args, "Amount")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(150450m, decimal.Parse(FakeSql.Arg(insert.Args, "Total")!, System.Globalization.CultureInfo.InvariantCulture));
        var path = FakeSql.Arg(insert.Args, "FilePath")!;
        Assert.StartsWith("Uploads/ExpenditureInvoices/AGENCY1/Invoice_", path);
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, path)));

        // 2026-12-15: the months of the invoice's financial year; its upload is the first step of its history, and its master admin is mailed.
        var mine = await agency.GetFromJsonAsync<MyInvoicesController.MyResponse>($"/api/staff/expenditure/my?fy={Expenditure.FyOf(first)}", Web);
        Assert.Equal(44, mine!.Months.Single(x => x.Month == month).Cases);
        var step = Assert.Single(System.Text.Json.JsonSerializer.Deserialize<List<ExpenditureInvoices.ReviewStep>>(FakeSql.Arg(insert.Args, "Log")!, Web)!);
        Assert.Equal(("Uploaded", "MA/26-27/031", 495600m), (step.Step, step.InvoiceNo, step.Amount));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("master1@zed.test", mail.To);
        Assert.Contains("Mahavir Agency", mail.HtmlBody);
        Assert.Contains("/staff/expenditure", mail.HtmlBody);
        Assert.Contains("more than portal", mail.HtmlBody);
    }

    [Fact]
    public async Task Its_master_admin_approves_or_returns_the_invoice_with_remarks()
    {
        _host.Sql.Queries[ExpenditureInvoices.FindSql] = _ => [new
        {
            Id = 5, PartyId = "AGENCY1", InvoiceMonth = new DateTime(2026, 10, 1), InvoiceNo = "MA/26-27/031", InvoiceDate = new DateTime(2026, 11, 5),
            InvoiceAmount = 495600m, FilePath = "Uploads/ExpenditureInvoices/AGENCY1/x.pdf", PortalCompleted = 41, PortalAmount = 420000m, GstPercent = 18m,
            PortalTotal = 495600m, Status = "Submitted", SubmittedOn = new DateTime(2026, 11, 5, 5, 0, 0),
        }];
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("MASTER2")).PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("ADMIN1")).PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("AGENCY1")).PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { })).StatusCode);

        var master = await SignIn("MASTER1");
        var detail = await master.GetFromJsonAsync<ExpenditureController.InvoiceDetail>("/api/staff/expenditure/invoices/5", Web);
        Assert.True(detail!.Invoice.CanReview);
        Assert.Equal("Please enter the remarks: they tell the agency what to correct.",
            await (await master.PostAsJsonAsync("/api/staff/expenditure/invoices/5/return", new { remarks = " " })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync("/api/staff/expenditure/invoices/5/return", new { remarks = "Wrong GSTIN" })).StatusCode);
        var ret = _host.Sql.Calls.Single(c => c.Name == ExpenditureInvoices.ReturnSql);
        Assert.Equal("Wrong GSTIN", FakeSql.Arg(ret.Args, "Remarks"));
        Assert.Equal(HttpStatusCode.OK, (await master.PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { })).StatusCode);
        Assert.Contains("ErpExport = 'Pending'", ExpenditureInvoices.ApproveSql);
        var approve = _host.Sql.Calls.Single(c => c.Name == ExpenditureInvoices.ApproveSql);
        Assert.Equal("5", FakeSql.Arg(approve.Args, "Id"));
        // 2026-12-15 (migration 0170): each review is a step of the history (the row read before 0170 gives its upload); the agency is mailed.
        static List<string> Steps((string Name, object? Args) c) =>
            System.Text.Json.JsonSerializer.Deserialize<List<ExpenditureInvoices.ReviewStep>>(FakeSql.Arg(c.Args, "Log")!, Web)!.Select(x => x.Step).ToList();
        Assert.Equal(["Uploaded", "Returned"], Steps(ret));
        Assert.Equal(["Uploaded", "Approved"], Steps(approve));
        Assert.Equal(["agency1@zed.test", "agency1@zed.test"], _host.Email.Sent.Select(m => m.To));
        Assert.Contains("Wrong GSTIN", _host.Email.Sent.First().HtmlBody);
        Assert.Contains("/staff/expenditure/invoices", _host.Email.Sent.First().HtmlBody);
        Assert.Contains("approved", _host.Email.Sent.Last().Subject);
    }

    [Fact]
    public async Task A_mail_that_fails_never_fails_the_review_and_the_history_keeps_every_step()
    {
        var log = "[{\"step\":\"Uploaded\",\"on\":\"2026-12-05T04:30:00Z\",\"invoiceNo\":\"MA/26-27/031\",\"amount\":495600}," +
                  "{\"step\":\"Returned\",\"on\":\"2026-12-07T04:30:00Z\",\"by\":\"MASTER1 name\",\"remarks\":\"Wrong GSTIN\"}," +
                  "{\"step\":\"Uploaded\",\"on\":\"2026-12-08T04:30:00Z\",\"invoiceNo\":\"MA/26-27/031\",\"amount\":495600}]";
        _host.Sql.Queries[ExpenditureInvoices.FindSql] = _ => [new
        {
            Id = 5, PartyId = "AGENCY1", InvoiceMonth = new DateTime(2026, 10, 1), InvoiceNo = "MA/26-27/031", InvoiceDate = new DateTime(2026, 11, 5),
            InvoiceAmount = 495600m, PortalTotal = 495600m, Status = "Submitted", Remarks = "Wrong GSTIN", ReviewLog = log,
        }];
        _host.Email.Fail = new InvalidOperationException("SMTP down");
        var master = await SignIn("MASTER1");
        var detail = await master.GetFromJsonAsync<ExpenditureController.InvoiceDetail>("/api/staff/expenditure/invoices/5", Web);
        Assert.Equal(["Uploaded", "Returned", "Uploaded"], detail!.Invoice.History!.Select(h => h.Step));
        Assert.Equal("Wrong GSTIN", detail.Invoice.History![1].Remarks);
        var r = await master.PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { remarks = "OK" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Invoice MA/26-27/031 approved.", (await r.Content.ReadFromJsonAsync<Zed.Core.Http.MessageResponse>(Web))!.Message);
        var steps = System.Text.Json.JsonSerializer.Deserialize<List<ExpenditureInvoices.ReviewStep>>(
            FakeSql.Arg(_host.Sql.Calls.Single(c => c.Name == ExpenditureInvoices.ApproveSql).Args, "Log")!, Web)!;
        Assert.Equal(["Uploaded", "Returned", "Uploaded", "Approved"], steps.Select(x => x.Step));
        Assert.Equal("Wrong GSTIN", steps[1].Remarks);
        Assert.Equal("OK", steps[3].Remarks);
        // Uploaded again after the return.
        Assert.True(ExpenditureInvoices.Resubmitted(new ExpenditureInvoices.Row { Status = "Submitted", ReviewLog = log }));
        Assert.False(ExpenditureInvoices.Resubmitted(new ExpenditureInvoices.Row { Status = "Submitted" }));
    }

    [Fact]
    public async Task The_monthly_invoices_list_is_filtered_counted_and_paged_on_the_server()
    {
        var fy = Expenditure.FyOf(DateTime.UtcNow.AddMinutes(330).Date) - 1;
        var start = new DateTime(fy, 4, 1);
        object Inv(int id, string party, int month, string status, decimal amount, decimal portal, int daysAgo = 0, string? no = null) => new
        {
            Id = id, PartyId = party, InvoiceMonth = start.AddMonths(month), InvoiceNo = no ?? $"INV/{id}", InvoiceDate = start.AddMonths(month + 1),
            InvoiceAmount = amount, PortalTotal = portal, Status = status, SubmittedOn = DateTime.UtcNow.AddDays(-daysAgo),
        };
        var rows = new List<object>
        {
            Inv(1, "AGENCY1", 0, "Approved", 100m, 100m), Inv(2, "AGENCY1", 1, "Submitted", 120m, 100m, 9, "QA/INV/2026/118"),
            Inv(3, "AGENCY1", 2, "Returned", 100m, 100m), Inv(4, "AGENCY1", 3, "Submitted", 100m, 100m, 11), Inv(5, "AGENCY2", 1, "Submitted", 100m, 100m, 30),
        };
        rows.AddRange(Enumerable.Range(10, 30).Select(i => Inv(i, "AGENCY1", 4 + i % 6, "Approved", 50m, 50m)));
        _host.Sql.Queries[ExpenditureInvoices.PeriodSql] = _ => rows;
        _host.Sql.Queries[ExpenditureInvoices.OpenSql] = _ => rows.Where(r => ((dynamic)r).Status != "Approved").ToList();
        _host.Sql.Queries[ExpenditureInvoices.FirstSql] = _ => [(object)start];
        // AGENCY1 had cases in May (invoiced) and in July of the year with no invoice: one month ended with none.
        _host.Sql.Queries[ExpenditureQueries.MainPartyMonthSql] = _ =>
            [new { PartyId = "AGENCY1", Month = start.AddMonths(1), Cases = 4 }, new { PartyId = "AGENCY1", Month = start.AddMonths(15), Cases = 2 }];
        var master = await SignIn("MASTER1");

        var page = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>($"/api/staff/expenditure/invoices/list?fy={fy}", Web);
        Assert.Equal((34, 1, 25, 25), (page!.Total, page.Page, page.PageSize, page.Rows.Count));
        // To review first, the longest waiting at the top; then returned; then the rest.
        Assert.Equal([4, 2, 3], page.Rows.Take(3).Select(r => r.Invoice.Id));
        Assert.Equal((11, 9), (page.Rows[0].WaitDays, page.Rows[1].WaitDays));
        Assert.Equal(new ExpenditureController.InvoiceCounts(34, 2, 1, 31, 1), page.Counts);
        // AGENCY2's invoice (another master admin's) is not in the list nor the figures.
        Assert.Equal((2, 11, 1, 1600m), (page.Figures.ToReview, page.Figures.OldestDays, page.Figures.Returned, page.Figures.ApprovedAmount));
        Assert.Equal(0, page.Figures.MonthsWithoutInvoice); // July of the next year is outside this one
        Assert.Equal(["AGENCY1"], page.Parties.Select(p => p.Code));
        Assert.Contains(page.Years, y => y.Code == fy.ToString());

        var second = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>($"/api/staff/expenditure/invoices/list?fy={fy}&page=2", Web);
        Assert.Equal(9, second!.Rows.Count);
        var differs = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>($"/api/staff/expenditure/invoices/list?fy={fy}&status=Differs", Web);
        Assert.Equal([2], differs!.Rows.Select(r => r.Invoice.Id));
        var search = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>($"/api/staff/expenditure/invoices/list?fy={fy}&q=qa/inv", Web);
        Assert.Equal([2], search!.Rows.Select(r => r.Invoice.Id));
        Assert.Equal(1, search.Counts.All);
        var month = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>(
            $"/api/staff/expenditure/invoices/list?fy={fy}&month={start.AddMonths(2):yyyy-MM}&status=Returned", Web);
        Assert.Equal([3], month!.Rows.Select(r => r.Invoice.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync($"/api/staff/expenditure/invoices/list?fy={fy}&month={start.AddYears(1):yyyy-MM}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/expenditure/invoices/list?sort=x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/expenditure/invoices/list?partyId=AGENCY2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("AGENCY1")).GetAsync("/api/staff/expenditure/invoices/list")).StatusCode);

        // The months ended with no invoice of the current year.
        _host.Sql.Queries[ExpenditureQueries.MainPartyMonthSql] = _ => [new { PartyId = "AGENCY1", Month = start.AddMonths(12), Cases = 2 }];
        var now = DateTime.UtcNow.AddMinutes(330).Date;
        var thisYear = await master.GetFromJsonAsync<ExpenditureController.InvoicePage>("/api/staff/expenditure/invoices/list", Web);
        Assert.Equal(fy + 1, thisYear!.Fy);
        Assert.Equal(now.Month == 4 ? 0 : 1, thisYear.Figures.MonthsWithoutInvoice);
    }

    [Fact]
    public void A_late_case_of_an_approved_month_counts_in_the_first_month_not_approved_at_the_rate_of_its_day()
    {
        var shift = ExpenditureSweep.CountOnSql("ISNULL(C.CertificationStatusDate, GETDATE())", "LTRIM(RTRIM(C.CertificationBodyUserId))");
        Assert.Contains("ExpCountedOn = " + shift, ExpenditureSweep.MainSql);
        Assert.Contains("ExpCountedOn = " + shift, ExpenditureSweep.SurveillanceSql);
        Assert.Contains("I.Status = 'Approved'", shift);
        // The rate stays the one in force on the day the case really finished.
        Assert.Contains("R.EffectiveFrom <= CAST(ISNULL(C.CertificationStatusDate, GETDATE()) AS date)", ExpenditureSweep.MainSql);
        Assert.Contains("R.EffectiveFrom <= CAST(D.CountedOn AS date)", ExpenditureSweep.MilestoneSql(1));
        Assert.Contains("ExpM1CountedOn = " + ExpenditureSweep.CountOnSql("D.CountedOn", "LTRIM(RTRIM(C.CertificationBodyUserId))"), ExpenditureSweep.MilestoneSql(1));
    }

    [Fact]
    public async Task An_approved_month_shows_the_figures_it_was_approved_with()
    {
        var fy = Expenditure.FyOf(DateTime.UtcNow.AddMinutes(330).Date) - 1;
        var sep = new DateTime(fy, 9, 1);
        _host.Sql.Queries[ExpenditureQueries.MainMonthSql] = _ => [new { Month = sep, Kind = "Completed", Cases = 44, Amount = 132000m }];
        _host.Sql.Queries[ExpenditureInvoices.ListSql] = _ => [new
        {
            Id = 3, PartyId = "AGENCY1", InvoiceMonth = sep, InvoiceNo = "MA/9", InvoiceDate = sep.AddMonths(1), InvoiceAmount = 141600m, Status = "Approved",
            PortalCompleted = 40, PortalAmount = 120000m, GstPercent = 18m, PortalTotal = 141600m,
        }];
        var mine = await (await SignIn("AGENCY1")).GetFromJsonAsync<MyInvoicesController.MyResponse>($"/api/staff/expenditure/my?fy={fy}", Web);
        var m = mine!.Months.Single(x => x.Month == sep.ToString("yyyy-MM"));
        Assert.Equal((40, 40, 120000m, 141600m, false), (m.Completed, m.Cases, m.Amount, m.Total, m.CanUpload));
    }

    // ------------------------------------------------------------------ the agency's Expenditure page (2026-11-18)

    private const string Gstin = "27AAPFU0939F1ZV";
    private const string Pan = "AAPFU0939F";

    /// <summary>AGENCY1's tax details as submitted (files stored under the storage root); other agencies have none.</summary>
    private void TaxSubmitted()
    {
        var folder = Path.Combine(_host.StorageRoot, "Uploads", "ExpenditureTax", "AGENCY1");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "GstCertificate_1.pdf"), Pdf);
        File.WriteAllBytes(Path.Combine(folder, "PanCard_1.png"), Png);
        _host.Sql.Queries[ExpenditureTax.ReadSql] = args => FakeSql.Arg(args, "PartyId") == "AGENCY1"
            ? [new
            {
                UserId = "AGENCY1", TaxGstin = Gstin, TaxPan = Pan, TaxGstFile = "Uploads/ExpenditureTax/AGENCY1/GstCertificate_1.pdf",
                TaxPanFile = "Uploads/ExpenditureTax/AGENCY1/PanCard_1.png", TaxSubmittedOn = new DateTime(2026, 11, 18, 5, 0, 0), TaxSubmittedBy = "AGENCY1",
            }]
            : [new { UserId = FakeSql.Arg(args, "PartyId") }];
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private static MultipartFormDataContent Tax(string? gstin = Gstin, string? pan = Pan, string declaration = "true",
        (byte[] Bytes, string Name, string Type)? gst = null, (byte[] Bytes, string Name, string Type)? panCard = null, bool withFiles = true)
    {
        var form = new MultipartFormDataContent { { new StringContent(declaration), "declaration" } };
        if (gstin is not null) form.Add(new StringContent(gstin), "gstin");
        if (pan is not null) form.Add(new StringContent(pan), "pan");
        if (!withFiles) return form;
        foreach (var (field, f) in new[] { ("gstFile", gst ?? (Pdf, "gst.pdf", "application/pdf")), ("panFile", panCard ?? (Png, "pan.png", "image/png")) })
        {
            var c = new ByteArrayContent(f.Bytes);
            c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(f.Type);
            form.Add(c, field, f.Name);
        }
        return form;
    }

    [Fact]
    public void The_gstin_is_checked_by_format_state_code_and_check_digit_and_the_pan_by_the_gstin()
    {
        Assert.Null(ExpenditureTax.GstinProblem(Gstin));
        Assert.Equal('V', ExpenditureTax.CheckDigit(Gstin));
        Assert.Contains("check digit", ExpenditureTax.GstinProblem("27AAPFU0939F1ZA"));
        Assert.Contains("15 characters", ExpenditureTax.GstinProblem("99AAPFU0939F1ZV")); // no such state code
        Assert.Contains("15 characters", ExpenditureTax.GstinProblem("27AAPFU0939F1Z"));
        Assert.Null(ExpenditureTax.PanProblem(Pan, Gstin));
        Assert.Contains("(AAPFU0939F)", ExpenditureTax.PanProblem("AAPFU0939G", Gstin));
        Assert.Contains("10 characters", ExpenditureTax.PanProblem("AAPFU0939", Gstin));
        // Written once: only while nothing was submitted.
        Assert.EndsWith("WHERE RoleId = 2 AND UserId = @PartyId AND TaxSubmittedOn IS NULL;", ExpenditureTax.SubmitSql);
    }

    [Fact]
    public async Task The_agency_sees_only_its_own_figures_pos_cases_and_invoices()
    {
        _host.Sql.Queries[ExpenditureQueries.MainCountSql] = _ =>
        [
            new { PartyId = "AGENCY1", Level = "Bronze", Kind = "Completed", Cases = 300, Amount = 900000m, Invoiced = 720000m },
            new { PartyId = "AGENCY2", Level = "Silver", Kind = "Completed", Cases = 5, Amount = 90000m, Invoiced = 0m },
        ];
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 500, FirstPo = new DateTime(2026, 4, 2) }];
        _host.Sql.Queries[PoLimits.MainUsedSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 300 }];
        _host.Sql.Queries[PurchaseOrdersController.ListSql] = args => FakeSql.Arg(args, "PartyId") == "AGENCY1"
            ? [new { Id = 7, PartyId = "AGENCY1", Level = "Bronze", PoNumber = "QCI/ZED/PO/2026/116", PoDate = new DateTime(2026, 4, 2), Cases = 500 }]
            : [];
        _host.Sql.Queries[ExpenditureQueries.MainCaseSql] = _ =>
            [new { ZedId = "ZEDMSME000001", UnitName = "Unit 1", State = "GOA", Level = "Bronze", Kind = "Completed", CountedOn = new DateTime(2026, 10, 3), Rate = 3000m }];
        TaxSubmitted();
        var agency = await SignIn("AGENCY1");

        var s = await agency.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web);
        var row = Assert.Single(s!.Rows);
        Assert.Equal(("AGENCY1", 300, 200, "Open"), (row.PartyId, row.Completed, row.Balance!.Value, row.PoState));
        Assert.Equal((900000m, 720000m, 180000m), (s.Cards.Payable, s.Cards.Invoiced, s.Cards.Outstanding));
        Assert.Equal(["AGENCY1"], s.Parties.Select(p => p.Code));
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/expenditure/summary?partyId=AGENCY2")).StatusCode);

        var cases = await agency.GetFromJsonAsync<List<ExpenditureController.CaseView>>("/api/staff/expenditure/cases?partyId=AGENCY1&level=Bronze", Web);
        Assert.Equal("ZEDMSME000001", Assert.Single(cases!).ZedId);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/expenditure/cases?partyId=AGENCY2")).StatusCode);

        // Its POs, read-only (no edit, no history, no change).
        var po = await agency.GetFromJsonAsync<PurchaseOrdersController.PoView>("/api/staff/expenditure/po?partyId=AGENCY1", Web);
        Assert.False(po!.CanEdit);
        var level = Assert.Single(po.Levels);
        Assert.Equal(("QCI/ZED/PO/2026/116", 300, 200, 60, "Open"), (level.Pos.Single().PoNumber, level.Used, level.Left, level.Percent, level.State));
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/expenditure/po?partyId=AGENCY2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/expenditure/po/history?partyId=AGENCY1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync("/api/staff/expenditure/po",
            new { partyId = "AGENCY1", level = "Gold", poNumber = "X1", poDate = "2026-04-02", cases = 40 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync("/api/staff/expenditure/po/reopen",
            new { partyId = "AGENCY1", level = "Bronze", reason = "x", extraCases = 10 })).StatusCode);

        // The managers' invoice list and review stay theirs; the agency opens its own invoice and PDF, not another's.
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/expenditure/invoices")).StatusCode);
        _host.Sql.Queries[ExpenditureInvoices.FindSql] = args =>
        {
            var id = FakeSql.Arg(args, "Id");
            Directory.CreateDirectory(Path.Combine(_host.StorageRoot, "Uploads", "ExpenditureInvoices", "AGENCY1"));
            File.WriteAllBytes(Path.Combine(_host.StorageRoot, "Uploads", "ExpenditureInvoices", "AGENCY1", "x.pdf"), Pdf);
            return [new
            {
                Id = int.Parse(id!), PartyId = id == "5" ? "AGENCY1" : "AGENCY2", InvoiceMonth = new DateTime(2026, 10, 1), InvoiceNo = "MA/26-27/031",
                InvoiceDate = new DateTime(2026, 11, 5), InvoiceAmount = 495600m, FilePath = "Uploads/ExpenditureInvoices/AGENCY1/x.pdf", Status = "Returned",
                Remarks = "Wrong amount",
            }];
        };
        var detail = await agency.GetFromJsonAsync<ExpenditureController.InvoiceDetail>("/api/staff/expenditure/invoices/5", Web);
        Assert.False(detail!.Invoice.CanReview);
        Assert.Equal(Gstin, detail.Tax!.Gstin);
        var pdf = await agency.GetAsync("/api/staff/expenditure/invoices/5/file");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/expenditure/invoices/6")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/expenditure/invoices/6/file")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync("/api/staff/expenditure/invoices/5/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync("/api/staff/expenditure/invoices/5/return", new { remarks = "x" })).StatusCode);
    }

    [Fact]
    public async Task The_agencys_months_are_those_of_a_financial_year_with_gst_and_the_invoice_status()
    {
        // 2026-12-15 (approved design "Monthly invoices: built for many records"): a financial year at a time (April to March).
        var today = DateTime.UtcNow.AddMinutes(330).Date;
        var current = new DateTime(today.Year, today.Month, 1);
        var currentFy = Expenditure.FyOf(today);
        var last = new DateTime(currentFy, 1, 1); // January of the last financial year: every month around it ended
        _host.Sql.Queries[ExpenditureQueries.MainMonthSql] = _ =>
        [
            new { Month = last, Kind = "Completed", Cases = 41, Amount = 123000m },
            new { Month = last, Kind = "Rejected", Cases = 3, Amount = 4500m },
            new { Month = current, Kind = "Completed", Cases = 2, Amount = 6000m },
        ];
        _host.Sql.Queries[ExpenditureQueries.SurveillanceMonthSql] = _ => [new { Month = last, Kind = "Surveillance", Cases = 14, Amount = 28000m }];
        _host.Sql.Queries[ExpenditureInvoices.ListSql] = _ => [new
        {
            Id = 3, PartyId = "AGENCY1", InvoiceMonth = last.AddMonths(-2), InvoiceNo = "MA/26-27/017", InvoiceDate = last.AddMonths(-1), InvoiceAmount = 1m,
            Status = "Returned", Remarks = "Wrong GSTIN",
        }];
        var agency = await SignIn("AGENCY1");

        var thisYear = await agency.GetFromJsonAsync<MyInvoicesController.MyResponse>("/api/staff/expenditure/my", Web);
        Assert.Equal(currentFy, thisYear!.Fy);
        Assert.Equal((current.Year - currentFy) * 12 + current.Month - 4 + 1, thisYear.Months.Count);
        var now = thisYear.Months[0];
        Assert.Equal((current.ToString("yyyy-MM"), false, false), (now.Month, now.Ended, now.CanUpload));
        Assert.Equal(new DateTime(currentFy, 4, 1).ToString("yyyy-MM"), thisYear.Months[^1].Month);
        // The years from the first invoice (last.AddMonths(-2): November of the year before) to this one.
        Assert.Equal([currentFy.ToString(), (currentFy - 1).ToString()], thisYear.Years!.Select(y => y.Code));
        Assert.Equal($"FY {currentFy - 1}-{currentFy % 100:00}", thisYear.Years![1].Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.GetAsync($"/api/staff/expenditure/my?fy={currentFy + 1}")).StatusCode);

        var mine = await agency.GetFromJsonAsync<MyInvoicesController.MyResponse>($"/api/staff/expenditure/my?fy={currentFy - 1}", Web);
        Assert.Equal(12, mine!.Months.Count);
        Assert.Equal(new DateTime(currentFy, 3, 1).ToString("yyyy-MM"), mine.Months[0].Month);
        var m = mine.Months.Single(x => x.Month == last.ToString("yyyy-MM"));
        Assert.Equal((41, 3, 14, 58), (m.Completed, m.Rejected, m.Surveillance, m.Cases));
        Assert.Equal((155500m, 18m, 27990m, 183490m), (m.Amount, m.GstPercent, m.GstAmount, m.Total));
        Assert.True(m.Ended && m.CanUpload && m.Invoice is null);
        var returned = mine.Months.Single(x => x.Month == last.AddMonths(-2).ToString("yyyy-MM"));
        Assert.Equal(("Returned", "Wrong GSTIN", true), (returned.Invoice!.Status, returned.Invoice.Remarks, returned.CanUpload));
        // 2026-12-06: an ended month without cases has nothing to invoice.
        var empty = mine.Months.Single(x => x.Month == last.AddMonths(-1).ToString("yyyy-MM"));
        Assert.Equal((0, true, false), (empty.Cases, empty.Ended, empty.CanUpload));
        // No tax details yet: the page asks for them (pre-filled from the agency form's GSTIN when there is one).
        Assert.True(mine.Tax.Available);
        Assert.False(mine.Tax.Submitted);
        Assert.Null(mine.Tax.Gstin);
    }

    [Fact]
    public async Task Tax_details_come_before_any_invoice_upload()
    {
        var month = DateTime.UtcNow.AddMinutes(330).AddMonths(-1).ToString("yyyy-MM");
        _host.Sql.Queries[ExpenditureTax.ReadSql] = _ => [new { UserId = "AGENCY1", AgencyGstNumber = Gstin }];
        var agency = await SignIn("AGENCY1");
        var mine = await agency.GetFromJsonAsync<MyInvoicesController.MyResponse>("/api/staff/expenditure/my", Web);
        Assert.Equal(Gstin, mine!.Tax.SuggestedGstin);

        var r = await agency.PostAsync("/api/staff/expenditure/my/invoices", Invoice(month, Pdf));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(MyInvoicesController.TaxFirst, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ExpenditureInvoices.InsertSql);
    }

    [Fact]
    public async Task Tax_details_are_validated_saved_with_their_documents_and_locked()
    {
        _host.Sql.Queries[ExpenditureTax.ReadSql] = _ => [new { UserId = "AGENCY1" }];
        var agency = await SignIn("AGENCY1");
        async Task<string?> Refused(MultipartFormDataContent form)
        {
            var r = await agency.PostAsync("/api/staff/expenditure/my/tax", form);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return await r.ProblemTitle();
        }

        Assert.Contains("valid GSTIN", await Refused(Tax(gstin: "27AAPFU0939F1Z")));
        Assert.Contains("check digit", await Refused(Tax(gstin: "27AAPFU0939F1ZA")));
        Assert.Contains("does not match the GSTIN", await Refused(Tax(pan: "AAPFU0939G")));
        Assert.Equal("Please upload the GST registration certificate (PDF, JPG or PNG, up to 5 MB).", await Refused(Tax(withFiles: false)));
        Assert.Contains("does not match its type", await Refused(Tax(gst: (System.Text.Encoding.ASCII.GetBytes("MZ not a pdf"), "gst.pdf", "application/pdf"))));
        Assert.Contains("not allowed", await Refused(Tax(panCard: (Png, "pan.exe", "application/octet-stream"))));
        Assert.Contains("not a complete PDF", await Refused(Tax(gst: (System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 truncated"), "gst.pdf", "application/pdf"))));
        Assert.Contains("too large", await Refused(Tax(panCard: (new byte[ExpenditureTax.MaxBytes + 1], "pan.png", "image/png"))));
        Assert.Contains("declaration", await Refused(Tax(declaration: "false")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ExpenditureTax.SubmitSql);

        var ok = await agency.PostAsync("/api/staff/expenditure/my/tax", Tax(gstin: " 27aapfu0939f1zv ", pan: "aapfu0939f"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var save = Assert.Single(_host.Sql.Calls, c => c.Name == ExpenditureTax.SubmitSql);
        Assert.Equal(("AGENCY1", Gstin, Pan, "AGENCY1"),
            (FakeSql.Arg(save.Args, "PartyId"), FakeSql.Arg(save.Args, "Gstin"), FakeSql.Arg(save.Args, "Pan"), FakeSql.Arg(save.Args, "By")));
        var gstPath = FakeSql.Arg(save.Args, "GstFile")!;
        var panPath = FakeSql.Arg(save.Args, "PanFile")!;
        Assert.StartsWith("Uploads/ExpenditureTax/AGENCY1/GstCertificate_", gstPath);
        Assert.EndsWith(".pdf", gstPath);
        Assert.StartsWith("Uploads/ExpenditureTax/AGENCY1/PanCard_", panPath);
        Assert.EndsWith(".png", panPath);
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, gstPath)) && File.Exists(Path.Combine(_host.StorageRoot, panPath)));

        // Once submitted they cannot be changed: a second submission is refused and nothing is written or stored.
        TaxSubmitted();
        var files = Directory.GetFiles(Path.Combine(_host.StorageRoot, "Uploads", "ExpenditureTax", "AGENCY1")).Length;
        var again = await agency.PostAsync("/api/staff/expenditure/my/tax", Tax(gstin: "29AAPFU0939F1ZR", pan: Pan));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("Your GSTIN and PAN were submitted on 18 Nov 2026 and cannot be changed.", await again.ProblemTitle());
        Assert.Single(_host.Sql.Calls, c => c.Name == ExpenditureTax.SubmitSql);
        Assert.Equal(files, Directory.GetFiles(Path.Combine(_host.StorageRoot, "Uploads", "ExpenditureTax", "AGENCY1")).Length);
        // There is no edit endpoint.
        Assert.Equal(HttpStatusCode.NotFound, (await agency.PutAsync("/api/staff/expenditure/my/tax", Tax())).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == ExpenditureTax.SubmitSql);
        var mine = await agency.GetFromJsonAsync<MyInvoicesController.MyResponse>("/api/staff/expenditure/my", Web);
        Assert.Equal((true, Gstin, Pan, true, true), (mine!.Tax.Submitted, mine.Tax.Gstin, mine.Tax.Pan, mine.Tax.HasGstFile, mine.Tax.HasPanFile));
    }

    [Fact]
    public async Task The_master_admin_reads_the_tax_details_and_their_files_other_agencies_cannot()
    {
        TaxSubmitted();
        var master = await SignIn("MASTER1");
        var tax = await master.GetFromJsonAsync<ExpenditureTax.View>("/api/staff/expenditure/tax?partyId=AGENCY1", Web);
        Assert.Equal((true, Gstin, Pan), (tax!.Submitted, tax.Gstin, tax.Pan));
        var gst = await master.GetAsync("/api/staff/expenditure/tax/gst?partyId=AGENCY1");
        Assert.Equal(HttpStatusCode.OK, gst.StatusCode);
        Assert.Equal("application/pdf", gst.Content.Headers.ContentType!.MediaType);
        var pan = await master.GetAsync("/api/staff/expenditure/tax/pan?partyId=AGENCY1");
        Assert.Equal("image/png", pan.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/expenditure/tax/other?partyId=AGENCY1")).StatusCode);
        // The Expenditure tab with the agency chosen, and its purchase-order card, show them too.
        var sum = await master.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary?partyId=AGENCY1", Web);
        Assert.Equal(Pan, sum!.Tax!.Pan);
        Assert.Null((await master.GetFromJsonAsync<ExpenditureController.SummaryResponse>("/api/staff/expenditure/summary", Web))!.Tax);
        var po = await master.GetFromJsonAsync<PurchaseOrdersController.PoView>("/api/staff/expenditure/po?partyId=AGENCY1", Web);
        Assert.Equal(Gstin, po!.Tax!.Gstin);
        // A master admin who does not see the agency, and another agency, get nothing; the agency gets its own.
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("MASTER2")).GetAsync("/api/staff/expenditure/tax?partyId=AGENCY1")).StatusCode);
        var other = await SignIn("AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/staff/expenditure/tax?partyId=AGENCY1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/staff/expenditure/tax/gst?partyId=AGENCY1")).StatusCode);
        Assert.False((await other.GetFromJsonAsync<ExpenditureTax.View>("/api/staff/expenditure/tax?partyId=AGENCY2", Web))!.Submitted);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("AGENCY1")).GetAsync("/api/staff/expenditure/tax/pan?partyId=AGENCY1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("ADMIN1")).GetAsync("/api/staff/expenditure/tax?partyId=AGENCY1")).StatusCode);
    }

    [Fact]
    public void Cases_in_desktop_assessment_and_waiting_for_the_visit_use_the_purchase_order()
    {
        // 2026-11-21 (the owner): status 3 (desktop assessment) and 6 without a certificate (Silver / Gold waiting for the site
        // visit) are in progress; 16 and 6 with a certificate are completed (counted, not in progress).
        Assert.DoesNotContain("NOT IN (3, 6, 16)", PoLimits.MainInProgressSql);
        Assert.Contains("C.CertificationStatus <> 16", PoLimits.MainInProgressSql);
        // 2026-11-27: a 6 waiting for its visit has the phase PENDING: in progress, not done (ExpenditureSweep.MainCertified).
        Assert.Contains("AND NOT " + ExpenditureSweep.MainCertified, PoLimits.MainInProgressSql);
        Assert.Contains("C.ExpCountedOn IS NULL", PoLimits.MainInProgressSql);
    }

    private sealed class RepriceFailure : System.Data.Common.DbException;
}
