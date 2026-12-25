using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Http;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Ratings;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-03 (the product owner approved the Ratings module, migration 0130): the formulas, the combination of the sources with
/// re-weighting when one has no data, the ratings in the round robins (off = unchanged), and the pages' API (Admin -> Ratings,
/// "My rating", "Rate my team").
/// </summary>
public sealed class RatingsTests : IDisposable
{
    private readonly TestHost _host = new();

    public RatingsTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    // ------------------------------------------------------------------ formulas

    [Fact]
    public void Each_measure_is_a_0_to_5_score_and_no_data_is_null()
    {
        Assert.Null(RatingMath.Tat(0, 0));
        Assert.Equal(5m, RatingMath.Tat(4, 0));
        Assert.Equal(3.75m, RatingMath.Tat(3, 1));
        Assert.Equal(0m, RatingMath.Tat(0, 2));

        Assert.Null(RatingMath.Nc(0, 0));
        Assert.Equal(5m, RatingMath.Nc(0, 3));
        Assert.Equal(4m, RatingMath.Nc(3, 3));
        Assert.Equal(0m, RatingMath.Nc(30, 3));   // never below 0

        Assert.Null(RatingMath.Rejection(0, 0));
        Assert.Equal(5m, RatingMath.Rejection(0, 4));
        Assert.Equal(3.75m, RatingMath.Rejection(1, 4));
        Assert.Equal(0m, RatingMath.Rejection(2, 0));   // rejected never counts above allotted

        Assert.Null(RatingMath.SentBack(0, 0));
        Assert.Equal(2.5m, RatingMath.SentBack(2, 4));

        Assert.Null(RatingMath.Quality(0, 0));
        Assert.Equal(5m, RatingMath.Quality(0, 4));
        Assert.Equal(3.5m, RatingMath.Quality(6, 4));   // e.g. one Major and three Minor over 4 cases
        Assert.Equal((1, 3, 5), (RatingMath.QualityPoints("Minor"), RatingMath.QualityPoints("Major"), RatingMath.QualityPoints("Critical")));
        // 2026-12-09: no complaints measure (feedback is on the processes, no tickets).
        Assert.DoesNotContain("complaints", RatingCatalog.Measures);
        Assert.All(RatingCatalog.Types, t => Assert.DoesNotContain("complaints", RatingCatalog.MeasuresOf(t)));
    }

    [Fact]
    public void A_source_or_measure_without_data_is_left_out_and_the_others_reweighted()
    {
        var measures = new[]
        {
            new MeasureResult("tat", 4m, 40, true, 4, 5),
            new MeasureResult("rejection", null, 15, true, 0, 0),   // no data: left out
            new MeasureResult("quality", 2m, 20, true, 6, 2),
            new MeasureResult("sentback", 0m, 10, false, 7, 0),   // switched off by the Admin
        };
        Assert.Equal(3.33m, RatingMath.Performance(measures));   // (4×40 + 2×20) / 60
        var w = new SourceWeights(40, 40, 20);
        Assert.Equal(3.73m, RatingMath.Overall(4.5m, 3.33m, 3m, w));   // all three
        Assert.Equal(3.92m, RatingMath.Overall(4.5m, 3.33m, null, w));   // no supervisor yet: 40/40 only
        Assert.Equal(3m, RatingMath.Overall(null, null, 3m, w));
        Assert.Null(RatingMath.Overall(null, null, null, w));   // "not enough data"
        Assert.Null(RatingMath.Overall(4m, null, null, new SourceWeights(0, 60, 40)));   // a source with weight 0 never counts
    }

    [Fact]
    public void The_months_are_parsed_and_keyed()
    {
        Assert.Equal(new DateTime(2026, 12, 1), RatingMath.ParseMonth("2026-12"));
        Assert.Null(RatingMath.ParseMonth("2026-13"));
        Assert.Null(RatingMath.ParseMonth("12/2026"));
        Assert.Equal("2026-02", RatingMath.MonthKey(new DateTime(2026, 2, 1)));
    }

    // ------------------------------------------------------------------ the engine

    [Fact]
    public void Logins_are_classified_by_portal_role_and_agency_kind()
    {
        RatingEngine.UserRow U(string id, int role, string? by = null, string? kind = null) => new(id, id + " name", role, by, kind, "UTTAR PRADESH");
        var main = RatingEngine.Classify(PortalSystem.Main,
            [U("AG1", 2), U("SD1", 2, kind: "SchemeDesktop"), U("AS1", 3, "AG1"), U("VO1", 3, "SD1")],
            [new RatingEngine.OperationAdminRow("OPS1", "Ops One", "9,28", false)]).ToList();
        Assert.Equal(
            [("AssessmentAgency", "AG1", (string?)null), ("IncentiveAgency", "SD1", null), ("Assessor", "AS1", "AG1"), ("VerificationOfficer", "VO1", "SD1"), ("OperationAdmin", "OPS1", null)],
            main.Select(e => (e.Type, e.Id, e.SupervisorId)).ToList());
        Assert.All(main, e => Assert.Equal("Main", e.System));

        var cons = RatingEngine.Classify(PortalSystem.Consultancy, [U("CO1", 2), U("C1", 3, "CO1")], []).ToList();
        Assert.Equal([("ConsultantOrganisation", "Consultancy"), ("Consultant", "Consultancy")], cons.Select(e => (e.Type, e.System)).ToList());
        var surv = RatingEngine.Classify(PortalSystem.Surveillance, [U("SA1", 2), U("SX1", 3, "SA1")], []).ToList();
        Assert.Equal([("AssessmentAgency", "Surveillance"), ("Assessor", "Surveillance")], surv.Select(e => (e.Type, e.System)).ToList());
    }

    private static TatDashboardCase Case(string module, string owner, string? ownerId, double? late, string? state = "9", bool open = true) =>
        new(module, 1, "Z1", "Unit", state, "UP", "Silver", "Silver", "3", "Status", 1, owner, ownerId, null, null, open, 1, null, late is null ? null : 5, late);

    [Fact]
    public void Tat_counts_the_open_cases_with_a_tat_by_owner_and_an_operation_admin_by_its_portal_and_states()
    {
        var ops = new[]
        {
            new RatedEntity("OperationAdmin", "Main", "OPS1", "Ops One", null, null, "9"),
            new RatedEntity("OperationAdmin", "Main", "OPS2", "Ops Two", null, null, ""),
            new RatedEntity("OperationAdmin", "Main", "INC1", "Incentive ops", null, null, null, IncentivesAdmin: true),
            new RatedEntity("OperationAdmin", "Surveillance", "OPS1", "Ops One", null, null, "28"),
        };
        var cases = new[]
        {
            Case("Assessment", "agency", "AG1", -2), Case("Assessment", "agency", "AG1", 3), Case("Assessment", "agency", "AG1", null),
            Case("Assessment", "agency", "AG1", 4, open: false), Case("Surveillance", "assessor", "SX1", 0), Case("Handholding", "co", "CO1", 1),
            Case("Assessment", "operation-admin", null, 2, "9"), Case("Assessment", "operation-admin", null, -1, "28"),
            Case("Incentives", "operation-admin", null, -1, "9"), Case("Assessment", "msme", null, 9),
        };
        var into = new Dictionary<(string, string, string), (int Within, int Delayed)>();
        RatingEngine.CountTat(cases, ops, into);
        Assert.Equal((1, 1), into[("AssessmentAgency", "Main", "AG1")]);   // no TAT and closed cases do not count
        Assert.Equal((1, 0), into[("Assessor", "Surveillance", "SX1")]);
        Assert.Equal((0, 1), into[("ConsultantOrganisation", "Consultancy", "CO1")]);
        Assert.Equal((0, 1), into[("OperationAdmin", "Main", "OPS1")]);    // state 9 only
        Assert.Equal((1, 1), into[("OperationAdmin", "Main", "OPS2")]);    // every state
        Assert.Equal((1, 0), into[("OperationAdmin", "Main", "INC1")]);    // the incentive applications
        Assert.False(into.ContainsKey(("OperationAdmin", "Surveillance", "OPS1")));
        Assert.Equal(6, into.Count);
    }

    [Fact]
    public void Tat_also_counts_the_stages_that_ended_in_the_month_to_whoever_held_them()
    {
        var month = new DateTime(2026, 12, 1);
        var ops = new[] { new RatedEntity("OperationAdmin", "Main", "OPS1", "Ops One", null, null, "") };
        TatDashboardStep Step(string key, double days, int? tat, DateTime ended, bool agencyHeld = true) =>
            new(TatDashboardStep.StatusKind, key, key, 1, days, tat, true, ended, "AG1", "Agency", agencyHeld);
        var done = Case("Assessment", "agency", "AG1", null, open: false) with
        {
            People = new TatCasePeople("DA1", "Desk", "SA1", "Site", 0),
            Steps =
            [
                Step("2", 3, 15, month.AddDays(2)),                 // desktop assessor's stage, on time
                Step("9", 12, 10, month.AddDays(5)),                // site assessor's stage, late
                Step("6", 2, 5, month.AddDays(6)),                  // the agency's own stage, on time
                Step("4", 40, 30, month.AddDays(7), false),         // the unit's NC reply: nobody's but the unit's
                Step("8", 1, 2, month.AddDays(-3)),                 // ended last month: not this month's
                Step("3", 1, null, month.AddDays(3)),               // no TAT
            ],
        };
        var into = new Dictionary<(string, string, string), (int Within, int Delayed)>();
        var waiting = new Dictionary<(string, string, string), (int Late, int Cases, decimal Days)>();
        RatingEngine.CountTat([done, Case("Assessment", "operation-admin", null, 4)], ops, into, month, waiting);
        Assert.Equal((1, 0), into[("Assessor", "Main", "DA1")]);
        Assert.Equal((0, 1), into[("Assessor", "Main", "SA1")]);
        Assert.Equal((2, 1), into[("AssessmentAgency", "Main", "AG1")]);   // its stages and its people's, not the unit's
        Assert.Equal((0, 1), into[("OperationAdmin", "Main", "OPS1")]);
        Assert.Equal((1, 1, 4m), waiting[("OperationAdmin", "Main", "OPS1")]);
        Assert.Equal(3m, RatingMath.Waiting(4m, 1));
    }

    [Fact]
    public void Rejections_for_a_reason_the_admin_marked_not_against_the_agency_do_not_count()
    {
        var into = new Dictionary<(string, string, string, string), int>();
        RatingEngine.AddCounts(into, "Main",
        [
            new("agency", "AG1", "rejected:Conflict of interest with the unit", 2),
            new("agency", "AG1", "rejected:Unit details incorrect / not reachable – phone off", 1),
            new("agency", "AG1", "allotted", 5),
            new("agency", "AG1", "lapsed", 1),
        ], ["Unit details incorrect / not reachable"]);
        Assert.Equal(2, into[("Main", "agency", "AG1", "rejected")]);
        Assert.Equal(5, into[("Main", "agency", "AG1", "allotted")]);
        Assert.Equal(3, into.Count);

        var reasons = Zed.Portal.Features.Staff.Assessment.RejectionReasons.Parse(
            """[{"id":"a","text":"A","action":"Auto"},{"id":"b","text":"B","action":"MasterAdmin","notAgainstAgency":true}]""");
        Assert.Equal([true, false], reasons.Select(r => r.CountsAgainstAgency).ToArray());
    }

    [Fact]
    public void The_new_measures_score_from_their_counts()
    {
        var assessor = new RatedEntity("Assessor", "Main", "AS1", "Asha", "AG1", null);
        var data = new RatingEngine.MonthData { TatLive = true };
        data.Counts[("Main", "assessor", "AS1", "active")] = 4;
        data.Counts[("Main", "assessor", "AS1", "ncreviewok")] = 3;
        data.Counts[("Main", "assessor", "AS1", "ncreviewlate")] = 1;
        data.Counts[("Main", "assessor", "AS1", "ncrounds")] = 4;
        data.Counts[("Main", "assessor", "AS1", "ncoverturned")] = 1;
        data.Counts[("Main", "assessor", "AS1", "punches")] = 5;
        data.Counts[("Main", "assessor", "AS1", "punchflag")] = 1;
        var settings = new RatingSettings
        {
            Sources = new Dictionary<string, SourceWeights>(),
            Measures = RatingCatalog.MeasuresOf("Assessor").ToDictionary(m => ("Assessor", m), _ => (true, 10)),
        };
        var m = RatingStore.ParseMeasures(RatingEngine.Score(assessor, new DateTime(2026, 12, 1), data, settings).Measures).ToDictionary(x => x.Key);
        Assert.Equal(["tat", "ncreview", "ncoverturned", "sentback", "quality", "punch"], m.Keys.ToArray());
        Assert.Equal((3.75m, 3, 4), (m["ncreview"].Score!.Value, m["ncreview"].Count, m["ncreview"].Of));
        Assert.Equal(3.75m, m["ncoverturned"].Score);
        Assert.Equal((4m, 1, 5), (m["punch"].Score!.Value, m["punch"].Count, m["punch"].Of));
        Assert.Null(m["tat"].Score);
    }

    [Fact]
    public void A_range_of_months_is_checked_and_combined()
    {
        var now = new DateTime(2026, 12, 1);
        Assert.True(RatingMath.TryRange(null, null, null, now, out var f, out var l));
        Assert.Equal((now, now), (f, l));
        Assert.True(RatingMath.TryRange(null, "2026-09", "2026-11", now, out f, out l));
        Assert.Equal((new DateTime(2026, 9, 1), new DateTime(2026, 11, 1)), (f, l));
        Assert.True(RatingMath.TryRange("2026-10", null, null, now, out f, out l));
        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 10, 1)), (f, l));
        Assert.True(RatingMath.TryRange(null, "2026-11", "2027-03", now, out f, out l));   // never after this month
        Assert.Equal(now, l);
        Assert.False(RatingMath.TryRange(null, "2026-11", "2026-09", now, out _, out _));
        Assert.False(RatingMath.TryRange(null, "2025-11", "2026-11", now, out _, out _));   // 13 months

        RatingScoreRow Row(int month, decimal? overall, int answers, decimal? feedback, string measures, bool frozen) =>
            new(month, new DateTime(2026, month, 1), "Assessor", "Main", "AS1", "Asha", null, null, overall, feedback, answers, overall, null, measures, frozen,
                new DateTime(2026, month, 2), null, 4);
        var combined = RatingStore.Combine(
        [
            Row(10, 4m, 1, 5m, RatingStore.MeasuresJson([new MeasureResult("tat", 4m, 40, true, 4, 5)]), true),
            Row(11, null, 3, 3m, RatingStore.MeasuresJson([new MeasureResult("tat", 2m, 40, true, 2, 5)]), false),
        ])!;
        Assert.Equal((4m, 4m, 3.5m, 4, 8, false), (combined.Overall!.Value, combined.PerformanceScore!.Value, combined.FeedbackScore!.Value,
            combined.FeedbackCount, combined.CaseCount!.Value, combined.Frozen));
        var tat = Assert.Single(RatingStore.ParseMeasures(combined.Measures));
        Assert.Equal((3m, 6, 10), (tat.Score!.Value, tat.Count, tat.Of));
    }

    private static RatingSettings Settings() => new()
    {
        Sources = new Dictionary<string, SourceWeights> { ["AssessmentAgency"] = new(40, 40, 20), ["OperationAdmin"] = new(0, 60, 40) },
        Measures = new Dictionary<(string, string), (bool, int)>
        {
            [("AssessmentAgency", "tat")] = (true, 40), [("AssessmentAgency", "rejection")] = (true, 15), [("AssessmentAgency", "sentback")] = (true, 15),
            [("AssessmentAgency", "quality")] = (true, 20),
            [("OperationAdmin", "tat")] = (true, 70),
        },
    };

    [Fact]
    public void An_entity_s_month_combines_its_feedback_measures_and_supervisor()
    {
        var agency = new RatedEntity("AssessmentAgency", "Main", "AG1", "Agency One", null, "UTTAR PRADESH");
        var data = new RatingEngine.MonthData { TatLive = true };
        data.Feedback[("AssessmentAgency", "Main", "AG1")] = (3, 4.33m);
        data.Counts[("Main", "agency", "AG1", "allotted")] = 4;
        data.Counts[("Main", "agency", "AG1", "rejected")] = 1;
        data.Counts[("Main", "agency", "ag1", "active")] = 4;   // IDs compare as the database does
        data.Counts[("Main", "agency", "AG1", "quality")] = 2;
        data.Tat[("AssessmentAgency", "Main", "AG1")] = (3, 1);
        data.Supervisor[("AssessmentAgency", "Main", "AG1")] = 4;

        var row = RatingEngine.Score(agency, new DateTime(2026, 12, 1), data, Settings());
        var m = RatingStore.ParseMeasures(row.Measures).ToDictionary(x => x.Key);
        Assert.Equal((3.75m, 3, 4), (m["tat"].Score!.Value, m["tat"].Count, m["tat"].Of));
        Assert.Equal(3.75m, m["rejection"].Score);
        Assert.Equal(5m, m["sentback"].Score);
        Assert.Equal(4.5m, m["quality"].Score);
        Assert.False(m.ContainsKey("complaints"));
        // (3.75×40 + 3.75×15 + 5×15 + 4.5×20) / 90
        Assert.Equal(4.13m, row.PerformanceScore);
        Assert.Equal((4.33m, 3, 4m), (row.FeedbackScore!.Value, row.FeedbackCount, row.SupervisorScore!.Value));
        Assert.Equal(4.18m, row.Overall);   // (4.33×40 + 4.13×40 + 4×20) / 100

        // Nothing at all: "not enough data".
        var empty = RatingEngine.Score(new RatedEntity("AssessmentAgency", "Main", "AG9", "Nine", null, null), new DateTime(2026, 12, 1),
            new RatingEngine.MonthData { TatLive = true }, Settings());
        Assert.Null(empty.Overall);
        Assert.All(RatingStore.ParseMeasures(empty.Measures), x => Assert.Null(x.Score));

        // An operation admin: no feedback source; TAT only.
        var ops = new RatedEntity("OperationAdmin", "Main", "OPS1", "Ops", null, null, "9");
        var od = new RatingEngine.MonthData { TatLive = true };
        od.Tat[("OperationAdmin", "Main", "OPS1")] = (2, 2);
        var orow = RatingEngine.Score(ops, new DateTime(2026, 12, 1), od, Settings());
        Assert.Equal(["tat", "waiting"], RatingStore.ParseMeasures(orow.Measures).Select(x => x.Key).ToArray());
        Assert.Equal(2.5m, orow.PerformanceScore);
        Assert.Equal(2.5m, orow.Overall);
        Assert.Equal(4, orow.CaseCount);

        // 2026-12-15: below the type's minimum (3 cases by default) the month shows no score; the parts stay.
        od.Tat[("OperationAdmin", "Main", "OPS1")] = (1, 1);
        var thin = RatingEngine.Score(ops, new DateTime(2026, 12, 1), od, Settings());
        Assert.Equal((2.5m, (decimal?)null, (int?)2), (thin.PerformanceScore!.Value, thin.Overall, thin.CaseCount));
    }

    [Fact]
    public void A_month_already_over_keeps_its_stored_tat_and_a_recombination_uses_the_new_weights()
    {
        var agency = new RatedEntity("AssessmentAgency", "Main", "AG1", "Agency One", null, null);
        var stored = new RatingScoreRow(5, new DateTime(2026, 11, 1), "AssessmentAgency", "Main", "AG1", "Agency One", null, null, 4m, null, 0, 4m, null,
            RatingStore.MeasuresJson([new MeasureResult("tat", 4m, 40, true, 4, 5)]), false, DateTime.Now, null);
        var data = new RatingEngine.MonthData { TatLive = false };
        data.Stored[("AssessmentAgency", "Main", "AG1")] = stored;
        var row = RatingEngine.Score(agency, new DateTime(2026, 11, 1), data, Settings());
        Assert.Equal((4m, 4, 5), (RatingStore.ParseMeasures(row.Measures)[0].Score!.Value, RatingStore.ParseMeasures(row.Measures)[0].Count, RatingStore.ParseMeasures(row.Measures)[0].Of));

        var withTwo = stored with { Measures = RatingStore.MeasuresJson([new MeasureResult("tat", 4m, 40, true, 4, 5), new MeasureResult("quality", 2m, 20, true, 6, 2)]) };
        var settings = Settings();
        var (overall, performance, _) = RatingEngine.Recombine(withTwo, 5m, settings);
        Assert.Equal(3.33m, performance);
        Assert.Equal(3.89m, overall);   // (3.33×40 + 5×20) / 60: no feedback
        var off = new RatingSettings
        {
            Sources = settings.Sources,
            Measures = new Dictionary<(string, string), (bool, int)>(settings.Measures) { [("AssessmentAgency", "quality")] = (false, 20) },
        };
        Assert.Equal(4m, RatingEngine.Recombine(withTwo, null, off).Performance);
    }

    // ------------------------------------------------------------------ allotment

    [Fact]
    public void The_allotment_setting_is_off_unless_it_is_understood()
    {
        Assert.True(RatingAllotMode.Parse(null).IsOff);
        Assert.True(RatingAllotMode.Parse("").IsOff);
        Assert.True(RatingAllotMode.Parse("skip:").IsOff);
        Assert.True(RatingAllotMode.Parse("skip:7").IsOff);
        Assert.True(RatingAllotMode.Parse("on").IsOff);
        Assert.Equal(new RatingAllotMode("skip", 3.5m), RatingAllotMode.Parse("skip:3.5"));
        Assert.Equal("skip:3.50", RatingAllotMode.Parse("skip:3.5").Stored());
        Assert.Equal("weighted", RatingAllotMode.Parse("weighted").Stored());
        Assert.Null(RatingAllotMode.None.Stored());
    }

    private static readonly string[] Rotation = ["A", "B", "C", "D"];

    [Fact]
    public void Off_keeps_the_plain_pick_and_skip_walks_the_rotation_from_it()
    {
        var ratings = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["C"] = 2m, ["D"] = 2.5m, ["A"] = 4m };
        Assert.Equal(("C", (string?)null), RatingAllotment.Choose(RatingAllotMode.None, ratings, Rotation, "C", x => x, "Z1"));

        var skip = new RatingAllotMode("skip", 3m);
        // C and D are below 3: the turn goes round to A (B has no rating yet and is never skipped, but comes after A from C).
        var (pick, note) = RatingAllotment.Choose(skip, ratings, Rotation, "C", x => x, "Z1");
        Assert.Equal("A", pick);
        Assert.Equal("Ratings: the turn of C (rating 2.00) was skipped (below 3.00); allotted to A", note);
        Assert.Equal(("B", (string?)null), RatingAllotment.Choose(skip, ratings, Rotation, "B", x => x, "Z1"));   // B's own turn stands

        // Everyone below: the plain pick stands.
        var low = new Dictionary<string, decimal> { ["A"] = 1m, ["B"] = 1m, ["C"] = 1m, ["D"] = 1m };
        Assert.Equal(("C", (string?)null), RatingAllotment.Choose(skip, low, Rotation, "C", x => x, "Z1"));
    }

    [Fact]
    public void Weighted_gives_each_case_a_fixed_draw_against_a_share_of_20_per_star()
    {
        Assert.Equal((20, 20, 60, 100), (RatingAllotment.Share(0.4m), RatingAllotment.Share(1m), RatingAllotment.Share(3m), RatingAllotment.Share(5m)));
        Assert.Equal(RatingAllotment.Draw("z1|silver", "ag1"), RatingAllotment.Draw(" Z1|SILVER ", "AG1"));
        Assert.InRange(RatingAllotment.Draw("Z1|Silver", "AG1"), 0, 99);

        var weighted = new RatingAllotMode("weighted", 0);
        var top = new Dictionary<string, decimal> { ["A"] = 5m, ["B"] = 5m, ["C"] = 5m, ["D"] = 5m };
        Assert.Equal(("B", (string?)null), RatingAllotment.Choose(weighted, top, Rotation, "B", x => x, "Z1"));   // 5.00 always takes its turn

        // Over many cases a 1-star agency keeps about one turn in five.
        var one = new Dictionary<string, decimal> { ["A"] = 1m };
        var kept = Enumerable.Range(0, 1000).Count(i => !RatingAllotment.Skipped(weighted, one, "A", "ZED" + i));
        Assert.InRange(kept, 140, 260);
    }

    [Fact]
    public async Task The_helper_reads_only_the_setting_when_off_and_falls_back_to_the_plain_pick_on_a_read_error()
    {
        var sql = new FakeSql();
        var (pick, note) = await RatingAllotment.ApplyAsync(sql, NullLogger.Instance, "assessment", "AssessmentAgency", "Main", Rotation, "C", x => x, "Z1", default);
        Assert.Equal(("C", (string?)null), (pick, note));
        Assert.Equal([RatingAllotment.ModeSql], sql.Calls.Select(c => c.Name).ToArray());

        var failing = new FailingSql();
        Assert.Equal(("C", (string?)null), await RatingAllotment.ApplyAsync(failing, NullLogger.Instance, "assessment", "AssessmentAgency", "Main", Rotation, "C", x => x, "Z1", default));
    }

    private sealed class FailingSql : Zed.Core.Data.ISqlExecutor
    {
        private static Microsoft.Data.SqlClient.SqlException Error() =>
            (Microsoft.Data.SqlClient.SqlException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Data.SqlClient.SqlException));

        public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => throw Error();
        public Task<Zed.Core.Data.ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw Error();
        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw Error();
        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) => throw Error();
        public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default) => throw Error();
    }

    // ------------------------------------------------------------------ API

    private static object ScoreRow(string type, string system, string id, decimal? overall, string? state = "UTTAR PRADESH", int feedbackCount = 0) => new
    {
        Id = 1, RatingMonth = RatingMath.MonthOf(DateTime.Now), EntityType = type, EntitySystem = system, EntityId = id, EntityName = id + " name",
        SupervisorId = (string?)null, StateName = state, Overall = overall, FeedbackScore = (decimal?)null, FeedbackCount = feedbackCount,
        PerformanceScore = overall, SupervisorScore = (decimal?)null, Measures = (string?)null, Frozen = false, ComputedOn = DateTime.Now, FrozenOn = (DateTime?)null,
    };

    [Fact]
    public async Task Admin_ratings_are_the_admin_s_only()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/ratings/admin/weights")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsync("/api/staff/ratings/admin/recalculate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/ratings/admin/comments?type=Assessor&system=Main&id=X")).StatusCode);
    }

    [Fact]
    public async Task The_leaderboard_ranks_the_month_best_first_with_not_enough_data_last()
    {
        _host.Sql.Queries[RatingStore.RangeSql] = _ =>
        [
            ScoreRow("AssessmentAgency", "Main", "AG1", 3.5m), ScoreRow("AssessmentAgency", "Main", "AG2", null),
            ScoreRow("AssessmentAgency", "Main", "AG3", 4.25m, "DELHI"), ScoreRow("AssessmentAgency", "Main", "AG4", 3.5m),
            // 2026-12-11: a surveillance agency is on the Surveillance tab, not the Certification one.
            ScoreRow("AssessmentAgency", "Surveillance", "SA1", 4.9m),
        ];
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var board = await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency");
        Assert.Equal(["AG3:1", "AG1:2", "AG4:2", "AG2:0"],
            board.GetProperty("rows").EnumerateArray().Select(r => $"{r.GetProperty("id").GetString()}:{r.GetProperty("rank").GetInt32()}").ToArray());
        Assert.Equal(["DELHI", "UTTAR PRADESH"], board.GetProperty("states").EnumerateArray().Select(s => s.GetString()).ToArray());

        var delhi = await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency&state=DELHI");
        Assert.Equal("AG3", Assert.Single(delhi.GetProperty("rows").EnumerateArray()).GetProperty("id").GetString());

        // 2026-12-11: the Admin's tabs; the Surveillance tab has the surveillance agencies only.
        Assert.Equal(["Certification", "Handholding", "Surveillance", "Incentives"], board.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(["AssessmentAgency", "Assessor", "OperationAdmin"], board.GetProperty("types").EnumerateArray().Select(m => m.GetString()));
        var surveillance = await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?module=Surveillance&type=AssessmentAgency");
        Assert.Equal("SA1", Assert.Single(surveillance.GetProperty("rows").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal("Surveillance", surveillance.GetProperty("module").GetString());
    }

    [Fact]
    public async Task Weights_are_checked_saved_and_the_month_recombined()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var weights = await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/weights");
        var ops = weights.EnumerateArray().Single(w => w.GetProperty("type").GetString() == "OperationAdmin");
        Assert.Equal(0, ops.GetProperty("feedback").GetInt32());   // the standard: operation admins get no MSME feedback

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 0, performance = 0, supervisor = 0, measures = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 101, performance = 0, supervisor = 0, measures = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 50, performance = 50, supervisor = 0, measures = new[] { new { key = "rejection", enabled = true, weight = 10 } } })).StatusCode);

        _host.Sql.Queries[RatingStore.MonthSql] = _ => [ScoreRow("Assessor", "Main", "AS1", 3m)];
        var ok = await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 50, performance = 30, supervisor = 20, measures = new[] { new { key = "ncreview", enabled = false, weight = 0 } }, minimumCases = 5 });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == RatingStore.SaveWeightSql);
        Assert.Equal(("Assessor", "50", "5", "ADMIN1"),
            (FakeSql.Arg(saved.Args, "Type"), FakeSql.Arg(saved.Args, "Feedback"), FakeSql.Arg(saved.Args, "MinimumCases"), FakeSql.Arg(saved.Args, "UserId")));
        // 2026-12-15: the old "nc" measure is no longer the assessors'; the minimum is 0-50.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 50, performance = 50, supervisor = 0, measures = new[] { new { key = "nc", enabled = true, weight = 10 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/weights",
            new { type = "Assessor", feedback = 50, performance = 50, supervisor = 0, measures = Array.Empty<object>(), minimumCases = 51 })).StatusCode);
        Assert.Equal("False", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == RatingStore.SaveMeasureSql).Args, "Enabled"));
        Assert.Single(_host.Sql.Calls, c => c.Name == RatingStore.RecombineSql);
    }

    [Fact]
    public async Task The_allotment_use_is_off_by_default_and_saved_per_kind()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/allotment");
        Assert.Equal(["assessment:off", "surveillance:off", "handholding:off", "incentive:off"],
            list.EnumerateArray().Select(a => a.GetProperty("kind").GetString() + ":" + a.GetProperty("mode").GetString()).ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/allotment", new { kind = "assessment", mode = "skip", threshold = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/allotment", new { kind = "other", mode = "off", threshold = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/allotment", new { kind = "surveillance", mode = "skip", threshold = 2.5 })).StatusCode);
        var write = _host.Sql.Calls.Last(c => c.Name.StartsWith("MERGE dbo.V4Settings"));
        Assert.Equal(("Ratings.Allot.surveillance", "skip:2.50"), (FakeSql.Arg(write.Args, "SettingKey"), FakeSql.Arg(write.Args, "SettingValue")));
        // Off removes the row (the procedures and the C# round robins read a missing row as off).
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/api/staff/ratings/admin/allotment", new { kind = "surveillance", mode = "off", threshold = 0 })).StatusCode);
        Assert.Equal("Ratings.Allot.surveillance", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("DELETE FROM dbo.V4Settings")).Args, "SettingKey"));
    }

    [Fact]
    public async Task An_agency_rates_only_its_own_assessors_for_this_month()
    {
        _host.Sql.Queries[RatingsController.TeamSql] = args => FakeSql.Arg(args, "UserId") == "AGENCY1"
            ? [new { UserId = "ASSESSOR1", UserName = "Asha", RoleId = 3, CreatedBy = "AGENCY1", AgencyKind = (string?)null, StateName = "UTTAR PRADESH" }]
            : [];
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var team = await agency.GetFromJsonAsync<JsonElement>("/api/staff/ratings/team");
        var member = Assert.Single(team.GetProperty("members").EnumerateArray());
        Assert.Equal(("Assessor", "Main", "ASSESSOR1"), (member.GetProperty("type").GetString(), member.GetProperty("system").GetString(), member.GetProperty("id").GetString()));

        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/ratings/team", new { type = "Assessor", system = "Main", id = "ASSESSOR1", stars = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/ratings/team", new { type = "Assessor", system = "Main", id = "OTHER9", stars = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/ratings/team",
            new { type = "Assessor", system = "Main", id = "ASSESSOR1", stars = 4, comment = new string('x', 501) })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == RatingStore.SaveSupervisorSql);

        var ok = await agency.PostAsJsonAsync("/api/staff/ratings/team", new { type = "Assessor", system = "Main", id = "assessor1", stars = 4, comment = " Thorough " });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == RatingStore.SaveSupervisorSql);
        Assert.Equal(("ASSESSOR1", "4", "Thorough", "AGENCY1"),
            (FakeSql.Arg(saved.Args, "EntityId"), FakeSql.Arg(saved.Args, "Stars"), FakeSql.Arg(saved.Args, "Comment"), FakeSql.Arg(saved.Args, "RatedBy")));
        // No row this month yet: one is added with the supervisor's score; 2026-12-15: no overall until the month has 3 cases.
        var added = Assert.Single(_host.Sql.Calls, c => c.Name == RatingStore.UpsertSql).Args;
        Assert.Equal(("4", null, "0"), (FakeSql.Arg(added, "SupervisorScore"), FakeSql.Arg(added, "Overall"), FakeSql.Arg(added, "CaseCount")));

        // The card of a team member is the agency's to see; another agency's assessor is not.
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync("/api/staff/ratings/card?type=Assessor&system=Main&id=ASSESSOR1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/ratings/card?type=Assessor&system=Main&id=OTHER9")).StatusCode);
    }

    [Fact]
    public async Task My_rating_is_the_login_s_own_card_with_its_trend()
    {
        _host.Sql.Queries[RatingStore.EntitySql] = args => FakeSql.Arg(args, "EntityId") == "ASSESSOR1" ? [ScoreRow("Assessor", "Main", "ASSESSOR1", 4.1m)] : [];
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var me = await assessor.GetFromJsonAsync<JsonElement>("/api/staff/ratings/me");
        Assert.True(me.GetProperty("rated").GetBoolean());
        var card = me.GetProperty("card");
        Assert.Equal(("Assessor", "ASSESSOR1"), (card.GetProperty("entity").GetProperty("type").GetString(), card.GetProperty("entity").GetProperty("id").GetString()));
        Assert.Equal(4.1m, card.GetProperty("current").GetProperty("overall").GetDecimal());
        Assert.Equal(12, card.GetProperty("trend").GetArrayLength());
        Assert.Equal(RatingMath.MonthKey(RatingMath.MonthOf(DateTime.Now)), card.GetProperty("trend")[11].GetProperty("month").GetString());

        // The Admin is not rated; another login's card is refused.
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/staff/ratings/me")).GetProperty("rated").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await assessor.GetAsync("/api/staff/ratings/card?type=Assessor&system=Main&id=OTHER9")).StatusCode);
    }

    [Fact]
    public async Task The_ratings_tick_opens_the_leaderboard_cards_and_comments_only()
    {
        // 2026-12-09 (the user: Ratings "view only"): a Master Admin the Admin gave "Ratings".
        string? access = null;
        _host.Sql.Queries[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = access, DashboardStates = (string?)null }]
            : [];
        var without = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await without.GetAsync("/api/staff/ratings/admin/leaderboard")).StatusCode);

        access = "main:ratings";
        OwnAgencies.Are(_host, "MASTER1", ["AG1"]);
        _host.Sql.Queries[Zed.Portal.Features.Feedback.FeedbackViewAccess.TeamSql] = _ => ["AS1"];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/ratings/admin/comments?type=Assessor&system=Main&id=AS1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await master.GetAsync("/api/staff/ratings/card?type=Assessor&system=Main&id=AS1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/ratings/admin/weights")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/ratings/admin/allotment")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PostAsync("/api/staff/ratings/admin/recalculate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/ratings/admin/complaints/5")).StatusCode);
    }
}
