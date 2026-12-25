using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.Users;
using static Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>The dashboard's filters (checked by <see cref="FinancialDashboardSummary.Filter"/>).</summary>
/// <param name="Fy">The financial year's first year; null = all years.</param>
/// <param name="Period">Null (the whole year), "Q1".."Q4" (April–June first) or a month "yyyy-MM".</param>
/// <param name="Measure"><see cref="FinancialDashboardSettings.Paid"/>, <see cref="FinancialDashboardSettings.Sanctioned"/> or
/// <see cref="FinancialDashboardSettings.Pending"/>.</param>
public sealed record FinFilter(int? Fy, string? Period, string Measure, string? Module, string? State, string? District, string? Level, string? Size,
    string? Gender, string? Category, string? Scheme);

/// <summary>Who looks: the states (null = all India), the levels (empty = every level) and the module tabs shown.</summary>
/// <param name="Tabs">2026-12-11: the module tabs (<see cref="FinancialDashboardTabs"/>) the login may see, or the one tab it opened.</param>
public sealed record FinScope(IReadOnlyList<string>? States, IReadOnlyList<string> Levels, IReadOnlyList<string> Tabs)
{
    /// <summary>2026-12-12 (approved Dashboards panel): an agency's or organisation's user ID: only its own payouts (null = no limit).</summary>
    public string? Party { get; init; }

    /// <summary>2026-12-24 (Master Admin audit): the units of the login's one sector (null = both sectors).</summary>
    public IReadOnlySet<string>? Units { get; init; }

    /// <summary>2026-12-25: the entries of the login's agencies (a Master Admin's own, or an operation admin's); null = every agency.</summary>
    public Func<FinEntry, bool>? Reach { get; init; }

    /// <summary>A module the login sees at all (an agency: the payouts only).</summary>
    public bool Allows(string kind) => Party is null || kind == FinancialDashboardSettings.Payout;

    /// <summary>The kinds of module (chart colours) of the tabs.</summary>
    public IReadOnlyList<string> Kinds => FinancialDashboardTabs.KindsOf(Tabs);

    /// <summary>A module shows on one of the tabs.</summary>
    public bool Shows(string module) => FinancialDashboardTabs.OfModule(module).Any(Tabs.Contains);
}

/// <summary>A pick of the drill-down: the bar, column, card or age band clicked.</summary>
/// <param name="Month">"yyyy-MM" (a month of the year) or "2025-26" (a year, all years shown).</param>
/// <param name="Age">"0-30", "31-60" or "60+" (pending).</param>
public sealed record FinPick(string? Module, string? Kind, string? Month, string? State, string? Age);

/// <summary>
/// 2026-12-09 (approved Financial dashboard): the figures of the page from the kept amounts (<see cref="FinancialDashboardData"/>), the
/// Admin's settings (modules on, their amounts, when paid) and the filters, within the login's scope. Pure: no database here.
/// </summary>
public static partial class FinancialDashboardSummary
{
    public static readonly IReadOnlyList<string> Measures = [Paid, Sanctioned, Pending];
    public static readonly IReadOnlyList<string> AgeBands = ["0-30", "31-60", "60+"];
    public const int MaxRows = 500;

    public sealed record ModuleBar(string Key, string Label, string Kind, decimal Amount, int Cases, decimal Pending);

    public sealed record Cards(decimal Total, decimal Subsidies, decimal Reimbursements, decimal Incentives, decimal Payouts, decimal Pending, int PendingCases);

    /// <param name="Key">"yyyy-MM", or "2025-26" when all years are shown.</param>
    public sealed record Column(string Key, decimal Subsidy, decimal Reimbursement, decimal Incentive, decimal Payout);

    public sealed record StateRow(string Code, string Name, decimal Subsidy, decimal Reimbursement, decimal Incentive, decimal Payout, decimal Total, int Cases);

    public sealed record AgeBar(string Band, decimal Amount, int Cases);

    public sealed record Summary(Cards Cards, IReadOnlyList<ModuleBar> Modules, IReadOnlyList<Column> Columns, IReadOnlyList<StateRow> States,
        IReadOnlyList<AgeBar> Ageing);

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}$")]
    private static partial Regex FyPattern();

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The filters checked (a value outside the lists is refused); null with the problem.</summary>
    public static FinFilter? Filter(string? fy, string? period, string? measure, string? module, string? state, string? district, string? level, string? size,
        string? gender, string? category, string? scheme, int? defaultFy, out string? problem)
    {
        problem = null;
        int? year;
        if (Blank(fy) is null) year = defaultFy;
        else if (string.Equals(fy!.Trim(), AllYears, StringComparison.OrdinalIgnoreCase)) year = null;
        else if (FyPattern().IsMatch(fy.Trim()) && int.TryParse(fy.Trim()[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 2015 and <= 2100) year = y;
        else { problem = "Invalid financial year."; return null; }
        var p = Blank(period)?.ToUpperInvariant();
        if (p is not null && p is not ("Q1" or "Q2" or "Q3" or "Q4") && !MonthPattern().IsMatch(p)) { problem = "Invalid period."; return null; }
        if (p is not null && year is null) { problem = "Choose a financial year for a quarter or a month."; return null; }
        if (p is not null && MonthPattern().IsMatch(p) && year is { } fyStart && FyOf(Month(p)) != fyStart) { problem = "The month is not in the financial year."; return null; }
        var m = Blank(measure)?.ToLowerInvariant() ?? Paid;
        if (!Measures.Contains(m)) { problem = "Invalid amount type."; return null; }
        if (Blank(module) is { Length: > 60 } || Blank(district) is { Length: > 100 } || Blank(level) is { Length: > 50 } || Blank(scheme) is { Length: > 50 }) { problem = "Invalid filter."; return null; }
        if (Blank(state) is { } s && Neft.NeftController.NormaliseState(s) is null) { problem = "Invalid state."; return null; }
        if (Blank(size) is { } sz && !DashboardFilters.Sizes.Contains(sz, StringComparer.OrdinalIgnoreCase)) { problem = "Invalid size."; return null; }
        if (Blank(gender) is { Length: > 20 } || Blank(category) is { Length: > 30 }) { problem = "Invalid filter."; return null; }
        return new FinFilter(year, p, m, Blank(module), Neft.NeftController.NormaliseState(Blank(state)), Blank(district), Blank(level), Blank(size),
            Blank(gender), Blank(category), Blank(scheme)?.ToUpperInvariant());
    }

    private static DateTime Month(string yyyyMm) => new(int.Parse(yyyyMm[..4], CultureInfo.InvariantCulture), int.Parse(yyyyMm[5..], CultureInfo.InvariantCulture), 1);

    /// <summary>The dates of the filter: [from, to); null = no limit.</summary>
    public static (DateTime? From, DateTime? To) Range(FinFilter f)
    {
        if (f.Fy is not { } y) return (null, null);
        var start = new DateTime(y, 4, 1);
        return f.Period switch
        {
            null => (start, start.AddYears(1)),
            "Q1" => (start, start.AddMonths(3)),
            "Q2" => (start.AddMonths(3), start.AddMonths(6)),
            "Q3" => (start.AddMonths(6), start.AddMonths(9)),
            "Q4" => (start.AddMonths(9), start.AddMonths(12)),
            _ => (Month(f.Period), Month(f.Period).AddMonths(1)),
        };
    }

    /// <summary>Paid by the Admin's rule: marked paid, and (<see cref="WhenReference"/>) with its payment reference.</summary>
    public static bool IsPaid(FinEntry e, FinSettings s) => e.StatusPaid && (s.PaidWhen != WhenReference || e.HasReference);

    /// <summary>The kind of a module (null = not in the catalogue).</summary>
    public static string? KindOf(IReadOnlyList<ModuleDef> catalogue, string module) => catalogue.FirstOrDefault(d => d.Key == module)?.Kind;

    /// <summary>The entry's amount for a measure, as the Admin counts the module (0 when not counted).</summary>
    public static decimal Amount(FinEntry e, string kind, string measure, FinSettings s)
    {
        if (kind == Subsidy)
        {
            if (measure == Pending) return 0;
            return (s.Counts(e.Module, Govt) ? e.Govt : 0) + (s.Counts(e.Module, StateShare) ? e.StateShare : 0);
        }
        if (!s.Counts(e.Module, measure)) return 0;
        var paid = IsPaid(e, s);
        return measure switch
        {
            Paid => paid ? e.PaidAmount : 0,
            Sanctioned => e.IsSanctioned ? e.SanctionedAmount : 0,
            _ => e.IsSanctioned && !paid ? e.SanctionedAmount : 0,
        };
    }

    /// <summary>The date an entry is counted on for a measure (paid: when paid; sanctioned and pending: when sanctioned).</summary>
    public static DateTime? DateOf(FinEntry e, string measure) => measure == Paid ? e.PaidOn ?? e.SanctionedOn : e.SanctionedOn;

    /// <summary>The entries of modules switched on that the login may see, within its scope and the filters but the dates.</summary>
    public static List<(FinEntry Entry, string Kind)> Visible(FinSet set, IReadOnlyList<ModuleDef> catalogue, FinSettings s, FinFilter f, FinScope scope)
    {
        var kinds = catalogue.ToDictionary(d => d.Key, d => d.Kind);
        var result = new List<(FinEntry, string)>();
        foreach (var e in set.Entries)
        {
            if (!kinds.TryGetValue(e.Module, out var kind) || s.Of(e.Module) is not { On: true }) continue;
            if (!scope.Tabs.Contains(FinancialDashboardTabs.Of(e))) continue;
            if (scope.Party is { } party && (!scope.Allows(kind) || !string.Equals(e.PartyId?.Trim(), party, StringComparison.OrdinalIgnoreCase))) continue;
            if (!ScopeFilter.Has(scope.Units, e.ZedId)) continue;
            if (scope.Reach is { } reach && !reach(e)) continue;
            if (scope.States is { } states && (e.StateCode is null || !states.Contains(e.StateCode))) continue;
            if (scope.Levels.Count > 0 && (e.Level is null || !scope.Levels.Any(l => Zed.Portal.Features.Staff.Users.LoginScope.BaseLevel(e.Level) is { } b
                && string.Equals(b, l, StringComparison.OrdinalIgnoreCase)))) continue;
            if (f.Module is not null && !string.Equals(e.Module, f.Module, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.State is not null && e.StateCode != f.State) continue;
            if (f.District is not null && !string.Equals(e.District, f.District, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Level is not null && !string.Equals(e.Level, f.Level, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Size is not null && !string.Equals(e.Size, f.Size, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Gender is not null && !string.Equals(e.Gender, f.Gender, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Category is not null && !string.Equals(e.Category, f.Category, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Scheme is not null && !string.Equals(e.Scheme, f.Scheme, StringComparison.OrdinalIgnoreCase)) continue;
            result.Add((e, kind));
        }
        return result;
    }

    private static bool InRange(DateTime? d, (DateTime? From, DateTime? To) r) =>
        r.From is null || (d is { } x && x >= r.From && x < r.To);

    public static string AgeBand(double days) => days <= 30 ? "0-30" : days <= 60 ? "31-60" : "60+";

    /// <summary>The figures of the page.</summary>
    public static Summary Build(FinSet set, IReadOnlyList<ModuleDef> catalogue, FinSettings s, FinFilter f, FinScope scope, DateTime now)
    {
        var visible = Visible(set, catalogue, s, f, scope);
        var range = Range(f);
        var counted = visible.Select(v => (v.Entry, v.Kind, Amount: Amount(v.Entry, v.Kind, f.Measure, s)))
            .Where(v => v.Amount > 0 && InRange(DateOf(v.Entry, f.Measure), range)).ToList();
        var pending = visible.Select(v => (v.Entry, v.Kind, Amount: Amount(v.Entry, v.Kind, Pending, s)))
            .Where(v => v.Amount > 0 && InRange(v.Entry.SanctionedOn, range)).ToList();
        decimal Sum(string kind) => counted.Where(c => c.Kind == kind).Sum(c => c.Amount);

        var cards = new Cards(Sum(Subsidy) + Sum(Reimbursement) + Sum(Incentive), Sum(Subsidy), Sum(Reimbursement), Sum(Incentive), Sum(Payout),
            pending.Sum(p => p.Amount), pending.Count);

        var labels = catalogue.ToDictionary(d => d.Key, d => s.Of(d.Key)?.Label ?? d.DefaultLabel);
        var modules = s.Modules.Where(m => m.On).Select(m => catalogue.FirstOrDefault(d => d.Key == m.Key)).Where(d => d is not null && scope.Shows(d.Key) && scope.Allows(d.Kind))
            .Where(d => f.Module is null || string.Equals(d!.Key, f.Module, StringComparison.OrdinalIgnoreCase))
            .Select(d => new ModuleBar(d!.Key, labels[d.Key], d.Kind, counted.Where(c => c.Entry.Module == d.Key).Sum(c => c.Amount),
                counted.Count(c => c.Entry.Module == d.Key), pending.Where(p => p.Entry.Module == d.Key).Sum(p => p.Amount)))
            .ToList();

        List<Column> columns;
        if (f.Fy is { } y)
        {
            var start = new DateTime(y, 4, 1);
            columns = Enumerable.Range(0, 12).Select(i => start.AddMonths(i)).Select(m => ColumnOf(m.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                counted.Where(c => DateOf(c.Entry, f.Measure) is { } d && d.Year == m.Year && d.Month == m.Month))).ToList();
        }
        else
        {
            columns = counted.Where(c => DateOf(c.Entry, f.Measure) is not null).GroupBy(c => FyOf(DateOf(c.Entry, f.Measure)!.Value))
                .OrderBy(g => g.Key).TakeLast(8).Select(g => ColumnOf(FyName(g.Key), g)).ToList();
        }

        var states = counted.GroupBy(c => c.Entry.StateCode ?? "-").Select(g => new StateRow(g.Key, StateName(g.Key),
                g.Where(c => c.Kind == Subsidy).Sum(c => c.Amount), g.Where(c => c.Kind == Reimbursement).Sum(c => c.Amount),
                g.Where(c => c.Kind == Incentive).Sum(c => c.Amount), g.Where(c => c.Kind == Payout).Sum(c => c.Amount), g.Sum(c => c.Amount), g.Count()))
            .OrderByDescending(r => r.Total).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();

        var ageing = AgeBands.Select(b => new AgeBar(b, pending.Where(p => AgeBand(Days(p.Entry, now)) == b).Sum(p => p.Amount),
            pending.Count(p => AgeBand(Days(p.Entry, now)) == b))).ToList();

        return new Summary(cards, modules, columns, states, ageing);
    }

    private static Column ColumnOf(string key, IEnumerable<(FinEntry Entry, string Kind, decimal Amount)> rows)
    {
        var list = rows.ToList();
        return new Column(key, list.Where(c => c.Kind == Subsidy).Sum(c => c.Amount), list.Where(c => c.Kind == Reimbursement).Sum(c => c.Amount),
            list.Where(c => c.Kind == Incentive).Sum(c => c.Amount), list.Where(c => c.Kind == Payout).Sum(c => c.Amount));
    }

    /// <summary>Days pending: since it was sanctioned.</summary>
    public static double Days(FinEntry e, DateTime now) => e.SanctionedOn is { } d ? Math.Max(0, (now - d).TotalDays) : 0;

    public static string StateName(string code) => code != "-" && DashboardFilters.States.TryGetValue(code, out var n) ? n : code == "-" ? "Not known" : code;

    /// <summary>The entries behind a pick, largest first (at most <see cref="MaxRows"/>), with their count and sum.</summary>
    public static (List<(FinEntry Entry, string Kind, decimal Amount)> Rows, int Total, decimal Sum) Cases(FinSet set, IReadOnlyList<ModuleDef> catalogue,
        FinSettings s, FinFilter f, FinScope scope, FinPick pick, DateTime now)
    {
        // The pending card and the age bands are pending whatever the page's measure.
        var measure = pick.Age is not null || pick.Kind == Pending ? Pending : f.Measure;
        var range = Range(f);
        var rows = Visible(set, catalogue, s, f, scope)
            .Where(v => pick.Module is null || v.Entry.Module == pick.Module)
            .Where(v => pick.Kind is null or Pending || v.Kind == pick.Kind || (pick.Kind == "total" && v.Kind != Payout))
            .Where(v => pick.State is null || (v.Entry.StateCode ?? "-") == pick.State)
            .Select(v => (v.Entry, v.Kind, Amount: Amount(v.Entry, v.Kind, measure, s)))
            .Where(v => v.Amount > 0)
            .Where(v => InRange(measure == Pending ? v.Entry.SanctionedOn : DateOf(v.Entry, measure), range))
            .Where(v => pick.Month is null || (DateOf(v.Entry, measure) is { } d && (pick.Month.Length == 7 && pick.Month[4] == '-' && MonthPattern().IsMatch(pick.Month)
                ? d.ToString("yyyy-MM", CultureInfo.InvariantCulture) == pick.Month : FyName(FyOf(d)) == pick.Month)))
            .Where(v => pick.Age is null || AgeBand(Days(v.Entry, now)) == pick.Age)
            .OrderByDescending(v => v.Amount).ThenBy(v => v.Entry.ZedId, StringComparer.Ordinal).ToList();
        return (rows.Take(MaxRows).ToList(), rows.Count, rows.Sum(r => r.Amount));
    }

    /// <summary>The status a drill-down row shows.</summary>
    public static string StatusOf(FinEntry e, string kind, FinSettings s) => kind switch
    {
        Subsidy => "Fee paid",
        Payout => IsPaid(e, s) ? "Invoice approved" : "Counted, invoice not approved",
        _ => IsPaid(e, s) ? "Paid" : e.StatusPaid ? "Paid, reference not recorded" : "Sanctioned, payout pending",
    };
}
