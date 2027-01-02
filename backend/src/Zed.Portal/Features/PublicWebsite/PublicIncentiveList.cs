using System.Text.RegularExpressions;
using Zed.Core.Data;
using S = Zed.Portal.Features.PublicWebsite.PublicIncentiveSettings;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>What a visitor searches for; a filter on a detail the Admin hides is ignored.</summary>
/// <param name="Incentive">"fa", "tu" or the incentive's name.</param>
/// <param name="State">LGD code of the state.</param>
/// <param name="Year">The year the incentive was given.</param>
/// <param name="Sort">name, amount or date.</param>
public sealed record PublicIncentiveSearch(string? Q = null, string? Level = null, string? Incentive = null, string? State = null, string? District = null, string? Size = null,
    string? Year = null, string? Gender = null, string? Sort = null, int Page = 1, int Per = 10);

/// <summary>
/// 2027-01-02 (rule 101, approved design): the answers of the public page of the incentives given: one line for each unit with its total, the
/// boxes above the list, and one unit's incentives (the split by level is only there). Only what the Admin shows is in them.
/// </summary>
public static partial class PublicIncentiveList
{
    public static readonly IReadOnlyList<int> PageSizes = [10, 25, 50];
    public const int MaxSearch = 50;
    private const int MaxWords = 5;

    public sealed record Choice(string Code, string Name);

    public sealed record StateChoice(string Code, string Name, IReadOnlyList<string> Districts);

    /// <param name="Show">The details the Admin shows.</param>
    /// <param name="Incentives">"fa", "tu" or the incentive's name.</param>
    public sealed record PageInfo(bool Open, IReadOnlyList<string>? Show = null, IReadOnlyList<string>? Incentives = null, IReadOnlyList<StateChoice>? States = null,
        IReadOnlyList<string>? Sizes = null, IReadOnlyList<string>? Genders = null, IReadOnlyList<string>? Years = null);

    /// <param name="Code">A level's code; "" for all.</param>
    /// <param name="Units">Null when the Admin hides the totals, as the other two.</param>
    public sealed record Box(string Code, string Name, int? Units, int? Incentives, decimal? Amount);

    /// <param name="Incentives">How many.</param>
    /// <param name="Amount">Together; null when none is recorded, or hidden.</param>
    public sealed record Line(int Id, string Name, string? Place, string? Size, int Incentives, decimal? Amount);

    /// <param name="Any">The list has units at all.</param>
    /// <param name="Partly">The numbers are only of the incentives that match the search, not of everything the unit got.</param>
    public sealed record Result(int Total, bool Any, bool Partly, IReadOnlyList<Box> Boxes, int Page, int Per, IReadOnlyList<Line> Units);

    public sealed record Item(string Source, string? Name, string? Service, string? Level, string? Date, decimal? Amount, string? Certificate, string? Application, string? Approval);

    /// <param name="Levels">The levels of its incentives, the lowest first; null when the level is hidden.</param>
    public sealed record Detail(int Id, string Name, string? Place, string? Size, string? Gender, string? Udyam, decimal? Amount, IReadOnlyList<Choice>? Levels, IReadOnlyList<Item> Items);

    private sealed record Found(PublicIncentiveUnit Unit, List<PublicIncentive> Incentives);

    public static PageInfo Page(S s, IReadOnlyList<PublicIncentiveUnit> units)
    {
        var all = Shown(s, units);
        var given = all.SelectMany(u => u.Incentives).ToList();
        return new PageInfo(true, [.. S.Details.Where(d => s.Shows(d.Key)).Select(d => d.Key)],
            [.. given.Select(i => i.Choice).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            !s.Shows(S.State) ? [] : [.. all.Where(u => u.Unit.State is not null && u.Unit.StateName is not null).GroupBy(u => u.Unit.State!, StringComparer.Ordinal)
                .Select(g => new StateChoice(g.Key, g.First().Unit.StateName!, !s.Shows(S.District) ? [] : Names(g.Select(u => u.Unit.District))))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)],
            s.Shows(S.Size) ? [.. Names(all.Select(u => u.Unit.Size)).OrderBy(x => Array.IndexOf(["Micro", "Small", "Medium"], x) is >= 0 and var i ? i : 9)] : [],
            s.Shows(S.Gender) ? Names(all.Select(u => u.Unit.Gender)) : [],
            s.Shows(S.Date) ? [.. given.Select(YearOf).OfType<string>().Distinct().OrderDescending()] : []);
    }

    public static Result Search(S s, IReadOnlyList<PublicIncentiveUnit> units, PublicIncentiveSearch f)
    {
        var all = Shown(s, units);
        string? Filter(string detail, string? value) => string.IsNullOrWhiteSpace(value) || !s.Shows(detail) ? null : value.Trim();
        var (state, size, gender) = (Filter(S.State, f.State), Filter(S.Size, f.Size), Filter(S.Gender, f.Gender));
        var district = state is null ? null : Filter(S.District, f.District);
        var level = Filter(S.Level, f.Level) is { } l ? LevelRegistry.Canonical(l) ?? l : null;
        var year = Filter(S.Date, f.Year);
        var incentive = string.IsNullOrWhiteSpace(f.Incentive) ? null : f.Incentive.Trim();
        var words = (f.Q ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxWords).ToList();

        // Every level: the boxes show the numbers of each. A unit stays only with the incentives that match.
        var found = all.Where(u => words.All(w => u.Unit.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) && Is(u.Unit.State, state) && Is(u.Unit.District, district)
                && Is(u.Unit.Size, size) && Is(u.Unit.Gender, gender))
            .Select(u => u with { Incentives = [.. u.Incentives.Where(i => Is(i.Choice, incentive) && Is(YearOf(i), year))] }).Where(u => u.Incentives.Count > 0).ToList();
        var ofLevel = OfLevel(found, level);

        var per = PageSizes.Contains(f.Per) ? f.Per : PageSizes[0];
        var page = Math.Clamp(f.Page, 1, Math.Max(1, (ofLevel.Count + per - 1) / per));
        // The units come by name; these two keep that order among equals.
        var sorted = f.Sort switch
        {
            "amount" when s.Shows(S.Amount) => ofLevel.OrderByDescending(u => Sum(u.Incentives) ?? 0),
            "date" when s.Shows(S.Date) => ofLevel.OrderByDescending(u => u.Incentives.Max(i => i.Date) ?? DateTime.MinValue),
            _ => ofLevel.AsEnumerable(),
        };
        return new Result(ofLevel.Count, all.Count > 0, level is not null || incentive is not null || year is not null, Boxes(s, all, found), page, per,
            [.. sorted.Skip((page - 1) * per).Take(per).Select(u => new Line(u.Unit.Id, u.Unit.Name, Place(s, u.Unit), s.Shows(S.Size) ? u.Unit.Size : null, u.Incentives.Count,
                s.Shows(S.Amount) ? Sum(u.Incentives) : null))]);
    }

    /// <summary>Everything a unit got, the newest first; null when it has nothing that is shown.</summary>
    public static Detail? Unit(S s, IReadOnlyList<PublicIncentiveUnit> units, int id) => units.FirstOrDefault(u => u.Id == id) is { } unit ? DetailOf(s, unit) : null;

    /// <summary>The full number a bank or department typed: a Udyam number or a certificate number, as far as the Admin allows; null when it is not one.</summary>
    public static string? FullNumber(S s, string? typed)
    {
        var number = Blanks().Replace(typed ?? "", "").ToUpperInvariant();
        if (number.StartsWith("UDYAM", StringComparison.Ordinal)) return s.Shows(S.ByUdyam) && Udyam().IsMatch(number) ? number : null;
        return s.Shows(S.ByCertificate) && Certificate().IsMatch(number) ? number : null;
    }

    /// <param name="number">As <see cref="FullNumber"/> gives it.</param>
    public static Detail? Check(S s, IReadOnlyList<PublicIncentiveUnit> units, string number) =>
        units.Where(u => number.StartsWith("UDYAM", StringComparison.Ordinal) ? string.Equals(u.Udyam, number, StringComparison.OrdinalIgnoreCase) : u.Certificates.Contains(number))
            .Select(u => DetailOf(s, u)).FirstOrDefault(d => d is not null);

    private static Detail? DetailOf(S s, PublicIncentiveUnit u)
    {
        var items = u.Incentives.Where(i => s.Shows(i.Source)).OrderByDescending(i => i.Date ?? DateTime.MinValue).ToList();
        if (items.Count == 0) return null;
        return new Detail(u.Id, u.Name, Place(s, u), s.Shows(S.Size) ? u.Size : null, s.Shows(S.Gender) ? u.Gender : null, s.Shows(S.Udyam) ? u.Udyam : null,
            s.Shows(S.Amount) ? Sum(items) : null,
            s.Shows(S.Level) ? [.. LevelRegistry.All.OrderBy(l => l.OrderNo).Where(l => items.Any(i => i.Level == l.Code)).Select(l => new Choice(l.Code, l.Name))] : null,
            [.. items.Select(i => new Item(i.Source, i.Name, s.Shows(S.Service) ? i.Service : null, s.Shows(S.Level) ? i.Level : null,
                s.Shows(S.Date) ? i.Date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null, s.Shows(S.Amount) ? i.Amount : null,
                s.Shows(S.Certificate) ? i.Certificate : null, s.Shows(S.Application) ? i.Application : null, s.Shows(S.Approval) ? i.Approval : null))]);
    }

    /// <summary>The units with the incentives of the kinds the Admin lists.</summary>
    private static List<Found> Shown(S s, IReadOnlyList<PublicIncentiveUnit> units)
    {
        var kinds = new[] { PublicIncentive.Fa, PublicIncentive.Tu, PublicIncentive.Scheme, PublicIncentive.Reported }.Where(s.Shows).ToHashSet(StringComparer.Ordinal);
        return [.. units.Select(u => new Found(u, [.. u.Incentives.Where(i => kinds.Contains(i.Source))])).Where(u => u.Incentives.Count > 0)];
    }

    private static List<Found> OfLevel(List<Found> units, string? level) =>
        level is null ? units : [.. units.Select(u => u with { Incentives = [.. u.Incentives.Where(i => i.Level == level)] }).Where(u => u.Incentives.Count > 0)];

    /// <summary>All, and each level (one switched off only when units got something at it). None when the Admin hides both.</summary>
    private static IReadOnlyList<Box> Boxes(S s, List<Found> all, List<Found> found)
    {
        if (!s.Shows(S.Totals) && !s.Shows(S.Level)) return [];
        Box Of(string code, string name)
        {
            if (!s.Shows(S.Totals)) return new Box(code, name, null, null, null);
            var x = OfLevel(found, code.Length == 0 ? null : code);
            return new Box(code, name, x.Count, x.Sum(u => u.Incentives.Count), s.Shows(S.Amount) ? x.Sum(u => Sum(u.Incentives) ?? 0) : null);
        }
        var levels = !s.Shows(S.Level) ? [] : LevelRegistry.All.OrderBy(l => l.OrderNo).Where(l => l.IsEnabled || all.Any(u => u.Incentives.Any(i => i.Level == l.Code)));
        return [Of("", ""), .. levels.Select(l => Of(l.Code, l.Name))];
    }

    private static string? Place(S s, PublicIncentiveUnit u) =>
        string.Join(", ", new[] { s.Shows(S.District) ? u.District : null, s.Shows(S.State) ? u.StateName : null }.OfType<string>()) is { Length: > 0 } place ? place : null;

    private static decimal? Sum(IEnumerable<PublicIncentive> incentives) => incentives.Where(i => i.Amount is not null).ToList() is { Count: > 0 } known ? known.Sum(i => i.Amount) : null;
    private static string? YearOf(PublicIncentive i) => i.Date?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static bool Is(string? value, string? wanted) => wanted is null || string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase);
    private static IReadOnlyList<string> Names(IEnumerable<string?> names) => [.. names.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];

    [GeneratedRegex(@"^UDYAM-[A-Z]{2}-\d{2}-\d{7}$")]
    private static partial Regex Udyam();

    /// <summary>"15102026_998101", "26112026_M000017": long enough that a part of a number is not taken for one.</summary>
    [GeneratedRegex(@"^(?=.*\d)[A-Z0-9_/\-]{8,50}$")]
    private static partial Regex Certificate();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();
}
