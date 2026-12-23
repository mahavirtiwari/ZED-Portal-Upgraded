using System.Text.RegularExpressions;
using Zed.Core.Forms;
using Zed.Portal.Features.Consultancy.Milestones;

namespace Zed.Portal.Features.Documents;

/// <summary>A saving the consultant recorded at Milestone 3, in rupees a year; <c>Label</c> as the Admin named the field.</summary>
/// <param name="Figure">The figure behind it (one of <see cref="CaseStudySavingsView.Figures"/>), or null.</param>
public sealed record CaseStudySaving(string Key, string Label, decimal Amount, string? Figure);

/// <summary>
/// The Savings analysis (2026-12-23, approved design app-forms-sections-design.html; the user: "The savings will be the part of case
/// study. I want to show the analysis in case study"): every saving with an amount, the biggest first.
/// </summary>
/// <param name="Monthly">A twelfth of <paramref name="Total"/>.</param>
/// <param name="TurnoverShare">The total as per cent of Milestone 3's turnover; null when that is not a plain amount above the total.</param>
/// <param name="Figures">The standard figures behind the savings, before and after.</param>
/// <param name="Headline">The total is the first tile of Results at a glance.</param>
public sealed record CaseStudySavingsView(IReadOnlyList<CaseStudySaving> Items, decimal Total, decimal Monthly, decimal? TurnoverShare,
    IReadOnlyList<CaseStudyFigure> Figures, bool Headline);

public sealed partial class ReportPages
{
    /// <summary>The savings of a case; null when nothing was saved. A saving of 0 is not listed.</summary>
    internal static CaseStudySavingsView? Savings(IReadOnlyList<HandholdingBasicForm.Section> form, CaseStudySavings options, BasicRow? before, BasicRow? after)
    {
        var fields = form.Where(s => s.On).SelectMany(s => s.Fields)
            .Where(f => f.CaseStudy == AppFormCaseStudy.Saving && !options.Hidden.Contains(f.Key, StringComparer.OrdinalIgnoreCase))
            .Select(f => (Field: f, Amount: Number(f.At3) ?? 0)).Where(x => x.Amount != 0).OrderByDescending(x => x.Amount).ToList();
        var total = fields.Sum(x => x.Amount);
        if (total <= 0) return null;
        var turnover = PlainAmount(after?.Get("TurnOver"));
        var figures = !options.Figures || before is null || after is null ? []
            : fields.Select(x => x.Field.Figure).OfType<string>().Distinct(StringComparer.Ordinal).Where(k => IsOn(form, k))
                .Select(CaseStudySettings.Field).OfType<CaseStudyField>()
                .Select(f => Figure(f, before, after)).OfType<CaseStudyFigure>().Where(f => f is { BeforeValue: not null, AfterValue: not null }).ToList();
        return new CaseStudySavingsView(fields.Select(x => new CaseStudySaving(x.Field.Key, x.Field.Label, x.Amount, figures.Any(f => f.Key == x.Field.Figure) ? x.Field.Figure : null)).ToList(), total,
            Math.Round(total / 12, 0, MidpointRounding.AwayFromZero),
            turnover is { } t && t > total ? Math.Round(total / t * 100, 1, MidpointRounding.AwayFromZero) : null, figures, options.Headline);
    }

    /// <summary>The figure's section is asked in this case.</summary>
    private static bool IsOn(IReadOnlyList<HandholdingBasicForm.Section> form, string figure) =>
        CaseStudySettings.GroupOf(figure) is { } g && !form.Any(s => !s.On && HandholdingBasicForm.Groups.GetValueOrDefault(s.Key) == g.Key);

    private static readonly Regex Plain = new(@"^\d+(?:\.\d+)?$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>An amount entered as digits only ("1,20,00,000"); "10 Cr" is not one (its rupees are not known).</summary>
    internal static decimal? PlainAmount(string? value) =>
        Plain.IsMatch((value ?? "").Replace(",", "", StringComparison.Ordinal).Replace("₹", "", StringComparison.Ordinal).Trim()) ? Number(value) : null;

    /// <summary>
    /// The groups in the form's order: without the sections switched off for this case, under the names the Admin gave them, each with
    /// the Admin's own fields <paramref name="shown"/>. Milestone 1 shows its own answers only.
    /// </summary>
    internal static IReadOnlyList<CaseStudyGroupView> WithOwnFields(IReadOnlyList<CaseStudyGroupView> groups, IReadOnlyList<HandholdingBasicForm.Section> form,
        int milestone, Func<HandholdingBasicForm.Field, bool> shown)
    {
        var list = new List<CaseStudyGroupView>();
        foreach (var s in form.Where(s => s.On))
        {
            var key = HandholdingBasicForm.Groups.GetValueOrDefault(s.Key) ?? s.Key;
            var view = groups.FirstOrDefault(g => g.Key == key);
            var own = s.Fields.Where(shown).Select(f => OwnFigure(f, milestone)).OfType<CaseStudyFigure>().ToList();
            if (view is null && own.Count == 0) continue;
            view ??= new CaseStudyGroupView(key, CaseStudySettings.Bars, [], null, null, null);
            list.Add(view with { Figures = [.. view.Figures, .. own], Label = s.Renamed });
        }
        // A group the form does not name (never today) keeps its place at the end.
        list.AddRange(groups.Where(g => form.All(s => (HandholdingBasicForm.Groups.GetValueOrDefault(s.Key) ?? s.Key) != g.Key)));
        return list;
    }

    private static CaseStudyFigure? OwnFigure(HandholdingBasicForm.Field f, int milestone)
    {
        var (a, b) = (f.At1, milestone == 1 ? "" : f.At3);
        if (a.Length == 0 && b.Length == 0) return null;
        var number = f.Type is AppFieldTypes.Number or AppFieldTypes.Decimal;
        var field = new CaseStudyField(f.Key, f.Better, number ? "value" : "text");
        var (x, y) = number ? (Number(a), Number(b)) : (null, null);
        var (change, kind) = Change(field, x, y);
        return new CaseStudyFigure(f.Key, field.Kind, field.Better, a, b, x, y, change, kind, Tone(field.Better, x, y)) { Label = f.Label };
    }
}
