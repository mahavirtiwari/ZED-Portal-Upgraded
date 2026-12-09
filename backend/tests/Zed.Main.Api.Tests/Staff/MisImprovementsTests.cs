using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Mis;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-09 (MIS improvements, migration 0155): lower-is-better RAG, averages / shares / levels (ratio and latest measures), their
/// targets, the new measures, the Targets grid and the targets Excel upload, action items linked to an indicator.
/// </summary>
public sealed class MisImprovementsTests
{
    private static MisStore.IndicatorRow Ind(int id, string measure = "registrations", string scope = "National", string direction = "Higher",
        decimal green = 100, decimal amber = 80, string kind = "System", bool active = true, int goal = 1) =>
        new()
        {
            IndicatorId = id, GoalId = goal, Code = "I" + id, Name = "Indicator " + id, Kind = kind, Measure = kind == "System" ? measure : null,
            Unit = MisMeasures.Find(measure)?.Unit ?? "Count", TargetScope = scope, GreenAt = green, AmberAt = amber, IsActive = active, Direction = direction,
            SortOrder = id,
        };

    private static MisStore.TargetRow T(int ind, string type, int no, decimal value, string state = "", int fy = 2026) =>
        new() { IndicatorId = ind, FyStart = (short)fy, StateCode = state, PeriodType = type, PeriodNo = (byte)no, Target = value };

    private static MisStore.Definitions Defs(params MisStore.IndicatorRow[] indicators) => new(
        [new MisStore.GoalRow { GoalId = 1, Code = "G", Name = "Goal", SortOrder = 1, IsActive = true },
         new MisStore.GoalRow { GoalId = 2, Code = "OFF", Name = "Off", SortOrder = 2, IsActive = false }],
        indicators, [new MisStore.OwnerRow { OwnerId = 5, Name = "Asha Rao", Email = "asha@zed.test", IsActive = true }]);

    private static MisCell Cell(decimal value, decimal @base = 0, string state = "9") =>
        new(new Dictionary<string, decimal> { [state] = value }, value, false, null, new Dictionary<string, decimal> { [state] = @base }, @base);

    // ------------------------------------------------------------------ RAG

    [Fact]
    public void Lower_is_better_is_green_at_or_under_the_target_amber_up_to_its_limit_and_red_beyond()
    {
        Assert.Equal(MisRag.Green, MisRag.Of(90, 100, 120, MisRag.Lower));
        Assert.Equal(MisRag.Green, MisRag.Of(100, 100, 120, MisRag.Lower));
        Assert.Equal(MisRag.Amber, MisRag.Of(120, 100, 120, MisRag.Lower));
        Assert.Equal(MisRag.Red, MisRag.Of(120.1m, 100, 120, MisRag.Lower));
        Assert.Equal(MisRag.Red, MisRag.Of(79, 100, 80, MisRag.Higher));
        // A target of none wanted: 0 is green, anything above it red; higher is better has no RAG without a target.
        Assert.Equal(MisRag.Green, MisRag.Of(0m, 0m, 100, 120, MisRag.Lower));
        Assert.Equal(MisRag.Red, MisRag.Of(1m, 0m, 100, 120, MisRag.Lower));
        Assert.Null(MisRag.Of(1m, 0m, 100, 80, MisRag.Higher));
        Assert.Equal(MisRag.Lower, MisRag.Direction("lower"));
        Assert.Equal(MisRag.Higher, MisRag.Direction(null));
    }

    [Fact]
    public void The_scorecard_and_cards_use_the_direction_and_a_ratio_is_not_projected_by_pace()
    {
        var today = new DateTime(2026, 6, 15);
        var nc = Ind(1, "nc-raised-silver", direction: MisRag.Lower, amber: 120);
        var days = Ind(2, "certificate-days", direction: MisRag.Lower, amber: 120);
        var defs = Defs(nc, days);
        var targets = new MisTargetBook([T(1, "Year", 0, 120), T(2, "Year", 0, 60)], defs.Indicators);
        var figures = MisFigures.Of([
            ((1, new DateTime(2026, 4, 1)), Cell(5)), ((1, new DateTime(2026, 5, 1)), Cell(5)), ((1, new DateTime(2026, 6, 1)), Cell(2)),
            ((2, new DateTime(2026, 4, 1)), Cell(140, 2)), ((2, new DateTime(2026, 5, 1)), Cell(70, 1)),
        ]);
        var rows = MisScorecard.Build(defs, targets, figures, new MisPeriod(MisPeriod.Year, 2026, 0), null, today);
        Assert.Equal(12, rows[0].Achieved);
        Assert.Equal(MisRag.Green, rows[0].Rag);              // 12 of 120: well under
        Assert.Equal(MisRag.Lower, rows[0].Direction);
        Assert.Equal(70, rows[1].Achieved);                   // (140 + 70) days ÷ 3 certificates
        Assert.Equal(70, rows[1].Projected);                  // an average keeps its value
        Assert.Equal(MisRag.Amber, rows[1].Rag);              // 116.7 % of 60 days
        Assert.Equal(nameof(MisAggregation.Ratio), rows[1].Aggregate);
        Assert.Equal(70, rows[1].Trend[0].Achieved);          // April: 140 ÷ 2
        Assert.Null(rows[1].Trend[2].Achieved);               // June: no certificate, no average

        var cards = MisCards.Build(defs, new MisCardStore.Cards([], []), targets, figures, 2026, null, today);
        var card = cards.Single(c => c.HeadlineIndicatorId == 2).Items[0];
        Assert.Equal(70, card.YtdAchieved);
        Assert.Equal(60, card.YtdTarget);                     // an average's target is not divided by the months
        Assert.Equal(MisRag.Lower, card.Direction);
        Assert.Equal(MisRag.Amber, card.Rag);
    }

    // ------------------------------------------------------------------ aggregates and targets

    [Fact]
    public void A_level_shows_its_last_month_and_a_share_is_taken_over_the_months()
    {
        var pending = Ind(1, "surveillance-pending");
        var share = Ind(2, "bronze-conversion");
        var cells = new[] { Cell(10), Cell(14), Cell(9) };
        Assert.Equal(9, MisAggregates.Over(pending, cells, null));
        Assert.Equal(9, MisAggregates.Over(pending, cells, ["9"]));
        Assert.Equal(0, MisAggregates.Over(pending, cells, ["27"]));
        Assert.Equal(25, MisAggregates.Over(share, [Cell(1, 10), Cell(4, 10)], null));   // 5 certificates per 20 pledges
        Assert.Null(MisAggregates.Over(share, [Cell(0, 0)], null));
        Assert.Equal(10, MisAggregates.Month(share, Cell(1, 10), null));
        Assert.Equal(MisAggregation.Sum, MisAggregates.Of(Ind(3, kind: MisKinds.Owner)));
    }

    [Fact]
    public void A_ratio_or_level_target_is_not_divided_and_its_states_are_averaged()
    {
        var share = Ind(1, "tat-within", scope: MisKinds.State);
        var level = Ind(2, "surveillance-pending");
        var book = new MisTargetBook([
            T(1, "Year", 0, 90, "9"), T(1, "Year", 0, 80, "27"),
            T(2, "Year", 0, 30), T(2, "Quarter", 1, 50), T(2, "Quarter", 2, 40), T(2, "Quarter", 3, 35), T(2, "Quarter", 4, 30),
        ], [share, level]);
        Assert.Equal(90, book.Of(1, new MisPeriod(MisPeriod.Month, 2026, 5), "9"));
        Assert.Equal(85, book.For(share, new MisPeriod(MisPeriod.Year, 2026, 0), null));
        Assert.Equal(40, book.Of(2, new MisPeriod(MisPeriod.Month, 2026, 5), ""));          // its quarter's level
        Assert.Equal(30, book.Of(2, new MisPeriod(MisPeriod.Year, 2026, 0), ""));
        Assert.Equal(30, MisAggregates.OverTime(MisAggregation.Latest, [50, 40, 35, 30]));
        Assert.Equal(41.25m, MisAggregates.OverTime(MisAggregation.Ratio, [50, 40, 35, 40]));
        // The saved year of a split: added up, averaged, or the last.
        Assert.Contains("'Year', 0, 37.5, @By", MisTargetsController.SaveTargetsSql(1, 2026, "9", MisPeriod.Quarter, [30, 40, 40, 40], MisAggregation.Ratio));
        Assert.Contains("'Year', 0, 150, @By", MisTargetsController.SaveTargetsSql(1, 2026, "", MisPeriod.Quarter, [30, 40, 40, 40]));
        Assert.Throws<ArgumentException>(() => MisTargetsController.TargetRowsSql(1, 2026, "9'", MisPeriod.Year, [1], MisAggregation.Sum));
    }

    // ------------------------------------------------------------------ measures

    [Fact]
    public void The_new_measures_are_listed_and_fees_count_the_amount_received()
    {
        foreach (var code in new[] { "tat-within", "certificate-days", "bronze-conversion", "surveillance-pending", "handholding-milestones", "feedback-rating", "incentive-pending-amount" })
            Assert.NotNull(MisMeasures.Find(code));
        Assert.True(MisMeasures.Find(MisMeasures.TatWithin)!.Computed);
        Assert.Equal(MisAggregation.Latest, MisMeasures.Find("incentive-pending-amount")!.Aggregate);
        Assert.Equal(100, MisMeasures.Find("bronze-conversion")!.Scale);
        var fees = MisMeasures.Find("fees-collected")!.Parts[0].Sql;
        Assert.Contains("COALESCE(P.AmountPaid", fees);
        Assert.Contains("NetPaybleTds15", fees);
        Assert.Contains("ApplicantContributionAfterSubsidy", fees);
        Assert.Contains("SUM(X.Base)", MisMeasures.Find("feedback-rating")!.Parts[0].Sql);
        Assert.DoesNotContain("SUM(X.Base)", MisMeasures.Find("registrations")!.Parts[0].Sql);
    }

    [Fact]
    public async Task A_computed_measure_is_unavailable_without_its_provider_and_counted_with_it()
    {
        var tat = MisMeasures.Find(MisMeasures.TatWithin)!;
        var none = await MisMeasures.ReadAsync(_ => null, [tat], new DateTime(2026, 4, 1), new DateTime(2026, 5, 1), NullLogger.Instance, default);
        Assert.Equal([MisMeasures.TatWithin], none.Unavailable);
        var got = await MisMeasures.ReadAsync(_ => null, [tat], new DateTime(2026, 4, 1), new DateTime(2026, 5, 1), NullLogger.Instance, default,
            (_, _, _, _) => Task.FromResult<IReadOnlyList<MisCount>?>([new MisCount(new DateTime(2026, 4, 1), "09", 3, 4)]));
        Assert.Empty(got.Unavailable);
        Assert.Equal("9", got.Counts[MisMeasures.TatWithin][0].StateCode);
        Assert.Equal(4, got.Counts[MisMeasures.TatWithin][0].Base);
    }

    [Fact]
    public void The_snapshot_keeps_a_ratios_base_and_the_mail_shows_the_new_units()
    {
        var days = Ind(1, "certificate-days");
        var month = new DateTime(2026, 5, 1);
        var counted = new MisMeasures.Result(new Dictionary<string, IReadOnlyList<MisCount>>
        {
            ["certificate-days"] = [new MisCount(month, "9", 120, 2), new MisCount(month, "", 30, 1)],
        }, []);
        var values = MisSnapshotter.Values([days], counted, [], new MisTargetBook([], [days]), month);
        Assert.Equal(2, values.Single(v => v.StateCode == "9").Base);
        Assert.Equal(3, values.Single(v => v.StateCode == "").Base);
        Assert.Contains(", 150, NULL, 3)", MisStore.SaveSnapshotSql(values));
        Assert.Equal("85.5%", MisMonthlyMail.Amount(85.5m, MisMeasures.Percent));
        Assert.Equal("42 days", MisMonthlyMail.Amount(42m, MisMeasures.Days));
        Assert.Equal("4.25 / 5", MisMonthlyMail.Amount(4.25m, MisMeasures.Rating));
    }

    // ------------------------------------------------------------------ indicator form

    [Fact]
    public void A_lower_is_better_indicator_has_its_limits_above_the_target()
    {
        var defs = Defs();
        MisTargetsController.IndicatorRequest Req(string? direction, decimal? green = null, decimal? amber = null) =>
            new(1, "NC_NEW", "NC raised", "System", "nc-raised-gold", null, "National", null, green, amber, 1, true, direction);
        var (lower, problem) = MisTargetsController.ValidateIndicator(Req("Lower"), defs);
        Assert.Null(problem);
        Assert.Equal(MisRag.Lower, lower!.Direction);
        Assert.Equal(120, lower.AmberAt);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req("Lower", 100, 80), defs).Problem);
        Assert.Null(MisTargetsController.ValidateIndicator(Req("Lower", 90, 150), defs).Problem);
        Assert.NotNull(MisTargetsController.ValidateIndicator(Req("Higher", 100, 120), defs).Problem);
        Assert.Equal(MisRag.Higher, MisTargetsController.ValidateIndicator(Req(null), defs).Values!.Direction);
        Assert.Equal("Days", MisTargetsController.ValidateIndicator(Req(null) with { Measure = "certificate-days" }, defs).Values!.Unit);
    }

    // ------------------------------------------------------------------ Targets grid

    [Fact]
    public void The_grid_lists_the_active_indicators_and_saves_the_rows_of_the_state_picked()
    {
        var defs = Defs(Ind(1), Ind(2, "tat-within", scope: MisKinds.State), Ind(3, active: false), Ind(4, goal: 2));
        MisStore.TargetRow[] targets = [T(1, "Year", 0, 120), .. Enumerable.Range(1, 4).Select(q => T(1, "Quarter", q, 30)), T(2, "Year", 0, 90, "9"), T(2, "Year", 0, 70, "27")];
        var national = MisTargetsController.GridRows(defs, targets, "");
        Assert.Equal([1, 2], national.Select(r => r.IndicatorId));
        Assert.True(national[0].Editable);
        Assert.Equal("Quarter", national[0].Split);
        Assert.Equal(120, national[0].Year);
        Assert.False(national[1].Editable);
        Assert.Equal(80, national[1].Year);                   // a share: its states averaged
        var up = MisTargetsController.GridRows(defs, targets, "9");
        Assert.False(up[0].Editable);
        Assert.True(up[1].Editable);
        Assert.Equal(90, up[1].Year);

        var (sql, count, problem) = MisTargetsController.GridSql(new(2026, "", MisPeriod.Month, [new(1, Enumerable.Range(1, 12).Select(m => (decimal?)m).ToList())]), defs);
        Assert.Null(problem);
        Assert.Equal(1, count);
        Assert.StartsWith("SET XACT_ABORT ON; BEGIN TRAN; DELETE FROM dbo.MisTargets WHERE IndicatorId = 1", sql);
        Assert.Contains("(1, 2026, '', 'Year', 0, 78, @By)", sql);
        Assert.EndsWith("COMMIT;", sql);
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "", MisPeriod.Year, [new(2, [5])]), defs).Problem);       // state-wise, no state
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "9", MisPeriod.Year, [new(1, [5])]), defs).Problem);      // national, a state
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "", MisPeriod.Quarter, [new(1, [5])]), defs).Problem);    // 4 values wanted
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "", MisPeriod.Year, [new(3, [5])]), defs).Problem);       // not active
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "", MisPeriod.Year, [new(1, [-1])]), defs).Problem);
        Assert.NotNull(MisTargetsController.GridSql(new(2026, "99", MisPeriod.Year, [new(2, [5])]), defs).Problem);
        Assert.Null(MisTargetsController.GridSql(new(2026, "9", MisPeriod.Year, [new(2, [])]), defs).Problem);           // removed
    }

    // ------------------------------------------------------------------ targets upload

    private static SheetRowContext Row(params string[] cells)
    {
        var all = new string[MisTargetUpload.M1Col + 12];
        for (var i = 0; i < all.Length; i++) all[i] = i < cells.Length ? cells[i] : "";
        return new SheetRowContext(2, all, null);
    }

    [Fact]
    public void A_targets_row_fills_the_year_or_its_quarters_or_its_months()
    {
        var byCode = new Dictionary<string, MisStore.IndicatorRow>(StringComparer.OrdinalIgnoreCase)
        {
            ["I1"] = Ind(1), ["I2"] = Ind(2, "tat-within", scope: MisKinds.State),
        };
        var year = Row("I1", "2026-27", "", "", "", "1200");
        MisTargetUpload.Validate(year, byCode);
        Assert.Empty(year.Errors);
        Assert.Equal(MisPeriod.Year, MisTargetUpload.FilledOf(year.Cells).Split);
        Assert.Equal("new", MisTargetUpload.ResultOf(year));

        var quarters = Row("I1", "2026-27", "", "", "", "999", "100", "200", "300", "400");
        MisTargetUpload.Validate(quarters, byCode);
        Assert.Empty(quarters.Errors);
        Assert.Equal("1000", quarters.Cells[MisTargetUpload.YearCol]);   // taken from the quarters
        Assert.Contains(quarters.Notes, n => n.Contains("taken from the quarters", StringComparison.Ordinal));

        var share = Row("I2", "2026-27", "9", "", "", "", "80", "85", "90", "95");
        MisTargetUpload.Validate(share, byCode);
        Assert.Empty(share.Errors);
        Assert.Equal("87.5", share.Cells[MisTargetUpload.YearCol]);       // a share's quarters averaged

        var mixed = Row("I1", "2026-27", "", "", "", "", "1", "2", "3", "4", "5");
        MisTargetUpload.Validate(mixed, byCode);
        Assert.Contains(mixed.Errors, e => e.Contains("not both", StringComparison.Ordinal));
        var partial = Row("I1", "2026-27", "", "", "", "", "1", "2");
        MisTargetUpload.Validate(partial, byCode);
        Assert.Contains(partial.Errors, e => e.Contains("all four", StringComparison.Ordinal));
        var noState = Row("I2", "2026-27", "", "", "", "90");
        MisTargetUpload.Validate(noState, byCode);
        Assert.NotEmpty(noState.Errors);
        var empty = Row("I1", "2026-27", "");
        MisTargetUpload.Validate(empty, byCode);
        Assert.Equal("skipped", MisTargetUpload.ResultOf(empty));
        var unknown = Row("NOPE", "2026-27", "");
        MisTargetUpload.Validate(unknown, byCode);
        Assert.Equal("error", MisTargetUpload.ResultOf(unknown));

        Assert.Equal(2026, MisTargetUpload.FyOf("FY 2026-27"));
        Assert.Equal(2026, MisTargetUpload.FyOf("2026-2027"));
        Assert.Equal(2026, MisTargetUpload.FyOf("2026"));
        Assert.Null(MisTargetUpload.FyOf("2026-28"));
        Assert.Null(MisTargetUpload.FyOf("April"));

        var sql = MisTargetUpload.ApplySql([quarters, share], [Ind(1), Ind(2, "tat-within", scope: MisKinds.State)]);
        Assert.Contains("(1, 2026, '', 'Quarter', 4, 400, @By)", sql);
        Assert.Contains("(2, 2026, '9', 'Year', 0, 87.5, @By)", sql);
        Assert.Equal(22, MisTargetUpload.Spec.Columns.Count);
    }

    // ------------------------------------------------------------------ action items linked to an indicator

    [Fact]
    public void An_action_item_may_name_an_indicator_and_the_open_ones_are_listed_for_the_scorecard()
    {
        var owners = Defs().Owners;
        var indicators = new[] { Ind(1), Ind(2, active: false) };
        var ok = MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5], null, null, "Open", 0, 1), owners, [], indicators);
        Assert.Equal(1, ok.Values!.IndicatorId);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5], null, null, "Open", 0, 2), owners, [], indicators).Problem);
        Assert.Null(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5], null, null, "Open", 0, 2), owners, [], indicators, 2).Problem);
        Assert.Null(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5], null, null, "Open", 0, 0), owners, [], indicators).Values!.IndicatorId);
        Assert.Contains("IndicatorId = @IndicatorId", MisMeetings.SaveActionSql(4, [5]));
        Assert.Contains("@By, @IndicatorId);", MisMeetings.SaveActionSql(null, [5]));

        var today = new DateTime(2026, 12, 9);
        var all = new MisMeetings.All(
            [new MisMeetings.MeetingRow { MeetingId = 1, MeetingDate = today.AddDays(-5), Title = "Review" }],
            [new MisMeetings.ActionRow { ActionId = 1, MeetingId = 1, Status = MisMeetings.Open, IndicatorId = 1, Deadline = today.AddDays(3) },
             new MisMeetings.ActionRow { ActionId = 2, MeetingId = 1, Status = MisMeetings.Closed, IndicatorId = 1 },
             new MisMeetings.ActionRow { ActionId = 3, MeetingId = 1, Status = MisMeetings.InProgress, IndicatorId = 9 },
             new MisMeetings.ActionRow { ActionId = 4, MeetingId = 1, Status = MisMeetings.Open, IndicatorId = 1, Deadline = today.AddDays(-1) }],
            [new MisMeetings.ActionOwnerRow { ActionId = 1, OwnerId = 5 }]);
        var open = MisMeetings.OpenLinked(all, owners, [1], today);
        Assert.Equal([4, 1], open.Select(o => o.Item.ActionId));
        Assert.True(open[0].Item.Overdue);
        Assert.Equal("Review", open[0].MeetingTitle);
        Assert.Equal(1, open[1].Item.IndicatorId);
    }
}
