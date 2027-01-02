using static Zed.Portal.Features.PublicWebsite.PublicCounterCatalogue;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// What a visitor gets: only the numbers the Admin shows. A hidden counter, benefit, split or state list is not in the answer at all.
/// </summary>
public static class PublicCounterView
{
    /// <param name="State">LGD code; "" = the state is not recorded.</param>
    /// <param name="Manufacturing">Null when the split is hidden, as <paramref name="Services"/>.</param>
    public sealed record StateNumber(string State, decimal Total, decimal? Manufacturing, decimal? Services);

    /// <param name="Money">Rupees; else units.</param>
    /// <param name="Name">An incentive scheme's own name.</param>
    /// <param name="States">Null when the state-wise numbers are hidden.</param>
    public sealed record Number(string Key, bool Money, decimal Total, decimal? Manufacturing, decimal? Services, string? Name, IReadOnlyList<StateNumber>? States);

    /// <param name="Open">False: the page says it is not open yet, and nothing else is sent.</param>
    /// <param name="At">When the numbers were counted; null before the first count.</param>
    public sealed record Response(bool Open, DateTime? At = null, IReadOnlyList<Number>? Counters = null, IReadOnlyList<Number>? Benefits = null);

    public static Response Of(PublicCounterSettings s, IReadOnlyList<CounterDef> benefits, PublicCounterNumbers? numbers)
    {
        if (numbers is null) return new Response(true, null, [], []);
        var byKey = numbers.Cells.ToLookup(c => c.Key, StringComparer.OrdinalIgnoreCase);
        var withBenefits = s.Shows(Counters.First(c => c.Key == PublicCounterCatalogue.Benefits));
        // The total adds only the benefits the Admin shows.
        var shown = withBenefits ? benefits.Where(s.Shows).ToList() : [];
        return new Response(true, numbers.At,
            [.. Counters.Where(s.Shows).Select(c => c.Key == PublicCounterCatalogue.Benefits
                ? NumberOf(c, true, shown.SelectMany(b => byKey[b.Key]), s)
                : NumberOf(c, false, byKey[c.Key], s))],
            [.. shown.Select(b => NumberOf(b, true, byKey[b.Key], s))]);
    }

    private static Number NumberOf(CounterDef d, bool money, IEnumerable<CounterCell> cells, PublicCounterSettings s)
    {
        var all = cells.ToList();
        return new Number(d.Key, money, all.Sum(c => c.Total), s.Split ? all.Sum(c => c.Manufacturing) : null, s.Split ? all.Sum(c => c.Services) : null, d.Name,
            s.States
                ? [.. all.GroupBy(c => c.State).Select(g => new StateNumber(g.Key, g.Sum(c => c.Total), s.Split ? g.Sum(c => c.Manufacturing) : null,
                    s.Split ? g.Sum(c => c.Services) : null)).OrderByDescending(x => x.Total).ThenBy(x => x.State, StringComparer.Ordinal)]
                : null);
    }
}
