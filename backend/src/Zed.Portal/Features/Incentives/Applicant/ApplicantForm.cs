using System.Globalization;
using System.Text.Json;
using Zed.Portal.Features.Msme.Schemes;
using Zed.Portal.Features.Staff.Schemes;

namespace Zed.Portal.Features.Incentives.Applicant;

/// <summary>
/// The applicant's answers to a scheme's generic form (2026-11-20, approved design): each field checked and normalised by its
/// type, an "Add more" item checked as a whole (its pick, its fields, the copies, the section's document rules), and the whole
/// form at submission. Values are strings: numbers and amounts in invariant culture, dates yyyy-MM-dd, a multiple choice and a
/// document / photo field as a JSON list (of options, of stored file names).
/// </summary>
public static class ApplicantForm
{
    /// <summary>The unit's folder of scheme documents (mobileapi/Photos/{ZedId}/Schemes, <see cref="SchemeUploads"/> rules).</summary>
    public const string Folder = "Schemes";

    /// <summary>
    /// The standard bank block in the answers and the checks: section "_bank" (a section key never starts with "_"), item 0,
    /// field "cheque" (the cancelled cheque, a document) and "account" (the account details, a check path only).
    /// </summary>
    public const string BankSection = "_bank";
    public const string ChequeField = "cheque";
    public const string AccountField = "account";
    public static readonly string ChequePath = SchemeApplications.PathOf(BankSection, 0, ChequeField);
    public static readonly string AccountPath = SchemeApplications.PathOf(BankSection, 0, AccountField);

    /// <summary>The check path of an item's pick (e.g. the technology).</summary>
    public const string PickField = SchemeApplications.PickField;

    public const int DefaultTextLength = 200;
    public const int DefaultLongTextLength = 2000;
    public const int MaxChequeFiles = 3;

    /// <summary>An entry an item may pick (a technology of Masters → Technologies, or an option).</summary>
    public sealed record PickEntry(string Code, string Name, string? Description);

    /// <summary>
    /// What the checks read: today, the date the claim window opened ("certified"), whether a stored file is the unit's, and the unit's
    /// registration day in ZED ("registered"; null when unknown, or for a claim submitted before the rule of 2026-12-29).
    /// </summary>
    public sealed record Context(DateOnly Today, DateOnly? CertifiedOn, Func<string, bool> FileExists, DateOnly? RegisteredOn = null);

    /// <summary>The earliest certificate and invoice date where the registration rule does not apply (as before 2026-12-29).</summary>
    private static readonly DateOnly EarliestBeforeRule = new(1990, 1, 1);

    /// <summary>The stored file names of a document / photo value (a JSON list), empty when none.</summary>
    public static IReadOnlyList<string> Files(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string?>>(value)?.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string ListValue(IEnumerable<string> items) => JsonSerializer.Serialize(items.ToList());

    public static bool IsDocument(FormField f) => f.Type is "document" or "photo";

    public static int MaxFiles(FormField f) => Math.Clamp(f.MaxFiles ?? 1, 1, SchemeRules.MaxFilesPerField);

    /// <summary>
    /// A date bound: "today", "certified" (the claim window's opening date; none when unknown), "days:N" (earliest: N days before
    /// today; latest: N days after today), "date:yyyy-MM-dd" or "registered" (earliest only: the day of the unit's registration in ZED).
    /// </summary>
    public static DateOnly? Bound(string? bound, Context ctx, bool latest)
    {
        if (string.IsNullOrWhiteSpace(bound)) return null;
        if (bound == "today") return ctx.Today;
        if (bound == "certified") return ctx.CertifiedOn;
        if (bound == SchemeRules.FromRegistration) return ctx.RegisteredOn ?? EarliestBeforeRule;
        if (bound.StartsWith("days:", StringComparison.Ordinal) && int.TryParse(bound[5..], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            return latest ? ctx.Today.AddDays(n) : ctx.Today.AddDays(-n);
        if (bound.StartsWith("date:", StringComparison.Ordinal) &&
            DateOnly.TryParseExact(bound[5..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;
        return null;
    }

    /// <summary>A day as the user reads it in a sentence: 05 Jan 2026.</summary>
    public static string Day(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    private static string Iso(DateOnly d) => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>One field's value checked by its type and limits: the value to store (null when empty) or the problem.</summary>
    public static (string? Value, string? Problem) Field(FormField f, string? raw, Context ctx)
    {
        var label = f.Label;
        var text = raw?.Trim();
        var empty = string.IsNullOrEmpty(text) || (IsDocument(f) || f.Type == "multichoice") && Files(text).Count == 0;
        if (empty) return (null, f.Required ? $"Please fill in \"{label}\"." : null);

        switch (f.Type)
        {
            case "text":
            {
                var max = Math.Min(f.MaxLength ?? DefaultTextLength, SchemeRules.MaxTextLength);
                return SchemeInput.Text(text, max) is { } s ? (s, null) : (null, $"\"{label}\": up to {max} characters on one line.");
            }
            case "longtext":
            {
                var max = Math.Min(f.MaxLength ?? DefaultLongTextLength, SchemeRules.MaxTextLength);
                return SchemeRows.CleanText(raw, max) is { } s ? (s, null) : (null, $"\"{label}\": up to {max} characters.");
            }
            case "number":
            case "amount":
            {
                if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
                    return (null, $"\"{label}\": please enter a number.");
                var amount = f.Type == "amount";
                if (amount && decimal.Round(v, 2) != v) return (null, $"\"{label}\": at most two decimals.");
                var whole = f.Type == "number" && f.WholeNumber;
                if (whole && v != decimal.Truncate(v)) return (null, $"\"{label}\": please enter a whole number.");
                var min = f.Min ?? (amount ? 0m : decimal.MinValue);
                var max = Math.Min(f.Max ?? SchemeRules.AmountCeiling, SchemeRules.AmountCeiling);
                if (v < min || v > max)
                    return (null, f.Min is not null
                        ? (whole ? $"\"{label}\": a whole number between {min:0} and {max:0}." : $"\"{label}\": between {Money(min)} and {Money(max)}.")
                        : (whole ? $"\"{label}\": a whole number up to {max:0}." : $"\"{label}\": up to {Money(max)}."));
                return (whole ? v.ToString("0", CultureInfo.InvariantCulture) : Money(v), null);
            }
            case "date":
            {
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || d.Year < 1900)
                    return (null, $"\"{label}\": please enter a valid date.");
                var min = Bound(f.DateMin, ctx, latest: false);
                var max = Bound(f.DateMax, ctx, latest: true);
                if (SchemeRules.IsFromRegistration(f) && ctx.RegisteredOn is { } registered && (d < registered || d > max))
                    return (null, max is { } last
                        ? $"\"{label}\": please choose a date from your ZED registration date ({Day(registered)}) to {(f.DateMax == "today" ? "today" : Day(last))}."
                        : $"\"{label}\": please choose a date on or after your ZED registration date ({Day(registered)}).");
                if (min is { } a && d < a) return (null, max is { } b0 ? $"\"{label}\": between {Iso(a)} and {Iso(b0)}." : $"\"{label}\": on or after {Iso(a)}.");
                if (max is { } b && d > b) return (null, min is { } a0 ? $"\"{label}\": between {Iso(a0)} and {Iso(b)}." : $"\"{label}\": on or before {Iso(b)}.");
                return (d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null);
            }
            case "choice":
            {
                // A value a template version renamed (e.g. "System/Quality" → "Quality") is read as the new one.
                var value = SchemeTemplates.RenamedOptions.TryGetValue(text!, out var renamed) && f.Options.Contains(renamed) && !f.Options.Contains(text!) ? renamed : text;
                return f.Options.FirstOrDefault(o => o == value) is { } o ? (o, null) : (null, $"\"{label}\": please choose one of the options.");
            }
            case "multichoice":
            {
                var picked = Files(text);
                if (picked.Any(p => !f.Options.Contains(p)) || picked.Distinct().Count() != picked.Count)
                    return (null, $"\"{label}\": please choose among the options.");
                return (ListValue(f.Options.Where(picked.Contains)), null);
            }
            case "yesno":
                return text is "Yes" or "No" ? (text, null) : (null, $"\"{label}\": please choose Yes or No.");
            case "document":
            case "photo":
            {
                var files = Files(text);
                var max = MaxFiles(f);
                if (files.Count > max) return (null, $"\"{label}\": up to {max} file(s).");
                if (files.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count) return (null, $"\"{label}\": a file is listed twice.");
                if (files.Any(n => !SchemeUploads.IsGenerated(n) || !ctx.FileExists(n))) return (null, $"\"{label}\": please upload the document again.");
                if (f.Type == "photo" && files.Any(SchemeUploads.IsPdf)) return (null, $"\"{label}\": a photo (JPG / PNG).");
                return (ListValue(files), null);
            }
            case "copy":
                return (text, null);
            default:
                return (null, $"\"{label}\": unknown field.");
        }
    }

    public static string Money(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// The value a copy field shows: the field of the same item, or "section.field" of another section's entry. 2026-12-16 (FA
    /// flow review: up to 5 certificates and 6 expenditures, every expenditure copied the first certificate): an "Add more" source
    /// with several saved entries is chosen on the item by its first copy field (<see cref="LinkField"/>, the web's drop-down).
    /// </summary>
    public static string? CopyValue(SchemeForm form, FormSection s, FormField f, FormItem item, FormItem input, FormAnswers answers)
    {
        var source = f.CopyOf?.Trim();
        if (string.IsNullOrEmpty(source)) return null;
        var dot = source.IndexOf('.');
        if (dot < 0) return item.Values.GetValueOrDefault(source);
        return SourceItem(form, s, source[..dot], input, answers)?.Values.GetValueOrDefault(source[(dot + 1)..]);
    }

    /// <summary>The first copy field of a section reading <paramref name="sourceKey"/>: its value names the source entry chosen.</summary>
    public static FormField? LinkField(FormSection s, string sourceKey) =>
        s.Fields.FirstOrDefault(f => f.Type == "copy" && (f.CopyOf?.Trim().StartsWith(sourceKey + ".", StringComparison.Ordinal) ?? false));

    /// <summary>
    /// The entry of section <paramref name="sourceKey"/> an item copies from: the only one, else the one whose value matches the
    /// item's link field. No choice (the ZED MSME app) keeps the first entry, as before; a choice matching none (the entry was
    /// removed or renamed) gives null, and the item is asked to choose again.
    /// </summary>
    public static FormItem? SourceItem(SchemeForm form, FormSection s, string sourceKey, FormItem input, FormAnswers answers)
    {
        var src = form.Sections.FirstOrDefault(x => x.Key == sourceKey);
        if (!answers.Sections.TryGetValue(sourceKey, out var all)) return null;
        var items = all.Where(i => i.Saved || src is not { Repeating: true }).ToList();
        if (items.Count <= 1) return items.FirstOrDefault();
        var link = LinkField(s, sourceKey);
        var chosen = link is null ? null : input.Values.GetValueOrDefault(link.Key)?.Trim();
        if (string.IsNullOrEmpty(chosen)) return items[0];
        var field = link!.CopyOf!.Trim()[(sourceKey.Length + 1)..];
        return items.FirstOrDefault(i => string.Equals(i.Values.GetValueOrDefault(field)?.Trim(), chosen, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// An item checked as a whole and normalised (marked saved): its pick (from <paramref name="picks"/>, null = not checked again;
    /// once per application with NoRepeat), its fields, its copies and the section's document rules. <paramref name="index"/> is
    /// its place in the section (repeated picks are looked for in the other items).
    /// </summary>
    /// <param name="skipUnanswered">A correction (Admin review 2026-12-18): a field the stored answers do not have (the Admin added it
    /// after the submission) is left empty, not refused; the unit may change only the answers marked "Not valid", so it could not fill
    /// it, and the sweep rejected the application for "Correction not received in time".</param>
    public static (FormItem? Item, string? Problem) Item(SchemeForm form, FormSection s, FormItem input, FormAnswers answers, int index,
        Context ctx, IReadOnlyList<PickEntry>? picks, bool skipUnanswered = false)
    {
        string? pick = null, pickName = null;
        if (s.Pick is { } p)
        {
            var label = string.IsNullOrWhiteSpace(p.Label) ? "the entry" : $"\"{p.Label}\"";
            pick = input.Pick?.Trim();
            if (string.IsNullOrEmpty(pick)) return (null, $"Please choose {label}.");
            if (picks is not null)
            {
                var entry = picks.FirstOrDefault(e => string.Equals(e.Code, pick, StringComparison.OrdinalIgnoreCase));
                if (entry is null) return (null, $"Please choose {label} from the list.");
                pick = entry.Code;
                pickName = entry.Name;
            }
            else
            {
                pickName = input.PickName;
            }
            if (p.NoRepeat && answers.Sections.TryGetValue(s.Key, out var others) &&
                others.Where((_, i) => i != index).Any(o => string.Equals(o.Pick, pick, StringComparison.OrdinalIgnoreCase)))
                return (null, $"{(pickName ?? pick)} is already added. Each entry can be added once.");
        }

        var values = new Dictionary<string, string?>();
        foreach (var f in s.Fields.Where(f => f.Type != "copy"))
        {
            if (skipUnanswered && !input.Values.ContainsKey(f.Key))
            {
                values[f.Key] = null;
                continue;
            }
            var (v, problem) = Field(f, input.Values.GetValueOrDefault(f.Key), ctx);
            if (problem is not null) return (null, problem);
            values[f.Key] = v;
        }
        var item = new FormItem { Pick = pick, PickName = pickName, Values = values, Saved = true, ChangedFrom = input.ChangedFrom };
        foreach (var f in s.Fields.Where(f => f.Type == "copy"))
        {
            values[f.Key] = CopyValue(form, s, f, item, input, answers);
            var source = f.CopyOf?.Trim() ?? "";
            var dot = source.IndexOf('.');
            if (dot > 0 && values[f.Key] is null && ReferenceEquals(LinkField(s, source[..dot]), f)
                && !string.IsNullOrWhiteSpace(input.Values.GetValueOrDefault(f.Key)))
                return (null, $"\"{f.Label}\": please choose it again from your saved entries.");
        }

        foreach (var r in form.Rules.Where(r => SectionOf(form, r)?.Key == s.Key))
        {
            var count = r.Fields.Sum(k => Files(values.GetValueOrDefault(k)).Count);
            if (count < r.Count) return (null, string.IsNullOrWhiteSpace(r.Message) ? $"Please upload at least {r.Count} of the documents." : r.Message);
        }
        return (item, null);
    }

    /// <summary>
    /// 2026-12-16: an entry of <paramref name="sectionKey"/> was saved again: the items that chose it (their link field held its
    /// old value) copy its new values, so renaming a certificate does not leave its expenditures pointing nowhere.
    /// </summary>
    public static void Relink(SchemeForm form, FormAnswers answers, string sectionKey, FormItem? before, FormItem after)
    {
        if (before is null) return;
        foreach (var d in form.Sections)
        {
            if (LinkField(d, sectionKey) is not { } link || !answers.Sections.TryGetValue(d.Key, out var items)) continue;
            var field = link.CopyOf!.Trim()[(sectionKey.Length + 1)..];
            var old = before.Values.GetValueOrDefault(field)?.Trim();
            if (string.IsNullOrEmpty(old) || string.Equals(old, after.Values.GetValueOrDefault(field)?.Trim(), StringComparison.Ordinal)) continue;
            foreach (var item in items.Where(i => string.Equals(i.Values.GetValueOrDefault(link.Key)?.Trim(), old, StringComparison.OrdinalIgnoreCase)))
                foreach (var f in d.Fields.Where(f => f.Type == "copy" && (f.CopyOf?.Trim().StartsWith(sectionKey + ".", StringComparison.Ordinal) ?? false)))
                    item.Values[f.Key] = after.Values.GetValueOrDefault(f.CopyOf!.Trim()[(sectionKey.Length + 1)..]);
        }
    }

    /// <summary>The section a document rule belongs to (the section of its first field).</summary>
    public static FormSection? SectionOf(SchemeForm form, DocumentRule r) =>
        r.Fields.Count == 0 ? null : form.Sections.FirstOrDefault(s => s.Fields.Any(f => f.Key == r.Fields[0] && IsDocument(f)));

    /// <summary>
    /// The whole form at submission: every section filled (a plain section's one item, an "Add more" section's saved items between
    /// its minimum and maximum), every item valid again (dates against today and the window), copies brought up to date. Picks are
    /// not looked up again (a technology the Admin later deactivates stays). Returns the answers to store or the first problem.
    /// </summary>
    /// <param name="correction">A correction of a submitted application: sections and fields added to the scheme after the submission
    /// are not asked for (see <see cref="Item"/>).</param>
    public static (FormAnswers? Answers, string? Problem) Check(SchemeForm form, FormAnswers answers, Context ctx, bool correction = false)
    {
        var result = new Dictionary<string, List<FormItem>>();
        // Plain sections first: the copies of the "Add more" items read them.
        var current = new FormAnswers { Sections = new(answers.Sections) };
        foreach (var s in form.Sections.OrderBy(s => s.Repeating))
        {
            var items = answers.Sections.GetValueOrDefault(s.Key) ?? [];
            if (!s.Repeating)
            {
                if (items.Count == 0 && correction && !answers.Sections.ContainsKey(s.Key)) continue;
                if (items.Count == 0) return (null, $"Please fill in the section \"{s.Title}\".");
                var (item, problem) = Item(form, s, items[0], current, 0, ctx, null, correction);
                if (problem is not null) return (null, $"{s.Title}: {problem}");
                result[s.Key] = [item!];
                current.Sections[s.Key] = [item!];
                continue;
            }
            var saved = items.Where(i => i.Saved).ToList();
            if (saved.Count == 0 && correction && !answers.Sections.ContainsKey(s.Key)) continue;
            if (saved.Count < s.MinItems) return (null, $"\"{s.Title}\": please add at least {s.MinItems}.");
            if (saved.Count > s.MaxItems) return (null, $"\"{s.Title}\": at most {s.MaxItems}.");
            var list = new List<FormItem>();
            current.Sections[s.Key] = saved;
            for (var i = 0; i < saved.Count; i++)
            {
                var (item, problem) = Item(form, s, saved[i], current, i, ctx, null, correction);
                if (problem is not null) return (null, $"{s.Title} {i + 1}: {problem}");
                list.Add(item!);
            }
            result[s.Key] = list;
        }
        if (answers.Sections.TryGetValue(BankSection, out var bank)) result[BankSection] = bank;
        return (new FormAnswers { Sections = result }, null);
    }

    /// <summary>A value already used: the field key, the value, where ("application no. 12") and the value of the field it is unique with.</summary>
    public sealed record TakenValue(string FieldKey, string Value, string Where, string? WithValue = null);

    /// <summary>
    /// A unique field's value in the answers; <paramref name="With"/> / <paramref name="WithValue"/>: the field it is unique with
    /// (<see cref="FormField.UniqueWith"/>, null: the value alone) and that field's value for the same item.
    /// </summary>
    public sealed record UniqueValue(FormField Field, string Value, FormField? With = null, string? WithValue = null);

    private static bool SameValue(string? a, string? b) => string.Equals(a?.Trim() ?? "", b?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>The section and field a field is unique with, or null (none, or no longer in the form).</summary>
    private static (FormSection Section, FormField Field)? PartnerOf(SchemeForm form, FormSection s, FormField f)
    {
        if (!f.Unique || f.UniqueWith?.Trim() is not { Length: > 0 } source) return null;
        var dot = source.IndexOf('.');
        var section = dot < 0 ? s : form.Sections.FirstOrDefault(x => x.Key == source[..dot]);
        return section?.Fields.FirstOrDefault(x => x.Key == source[(dot + 1)..] && x != f) is { } partner ? (section, partner) : null;
    }

    /// <summary>
    /// The values of the unique fields (<see cref="FormField.Unique"/>) in the answers: of every counted item (a plain section's
    /// item, an "Add more" section's saved items), or of one item only (<paramref name="section"/> / <paramref name="index"/>).
    /// </summary>
    public static IEnumerable<UniqueValue> UniqueValues(SchemeForm form, FormAnswers answers, string? section = null, int? index = null)
    {
        foreach (var s in form.Sections.Where(s => section is null || s.Key == section))
        {
            var unique = s.Fields.Where(f => f.Unique).ToList();
            if (unique.Count == 0 || !answers.Sections.TryGetValue(s.Key, out var items)) continue;
            for (var i = 0; i < items.Count; i++)
            {
                if (index is { } only ? i != only : s.Repeating && !items[i].Saved) continue;
                foreach (var f in unique)
                {
                    if (items[i].Values.GetValueOrDefault(f.Key)?.Trim() is not { Length: > 0 } v) continue;
                    if (PartnerOf(form, s, f) is not { } with)
                    {
                        yield return new UniqueValue(f, v);
                        continue;
                    }
                    var entry = with.Section.Key == s.Key ? items[i] : SourceItem(form, s, with.Section.Key, items[i], answers);
                    yield return new UniqueValue(f, v, with.Field, entry?.Values.GetValueOrDefault(with.Field.Key)?.Trim());
                }
            }
        }
    }

    /// <summary>
    /// The first unique value of <paramref name="mine"/> already used elsewhere (same field key, any case), or null. A field unique
    /// with another one (<see cref="FormField.UniqueWith"/>) is refused only when both values are the same.
    /// </summary>
    public static string? UniqueProblem(IEnumerable<UniqueValue> mine, IEnumerable<TakenValue> taken)
    {
        var list = taken.ToList();
        foreach (var m in mine)
            if (list.FirstOrDefault(t => t.FieldKey == m.Field.Key && SameValue(t.Value, m.Value) && (m.With is null || SameValue(t.WithValue, m.WithValue))) is { } used)
                return string.IsNullOrEmpty(m.WithValue)
                    ? $"\"{m.Field.Label}\" {m.Value} was already used in {used.Where}. The same value cannot be claimed twice."
                    : $"{Together(m)} were already used together in {used.Where}. The same two cannot be claimed twice.";
        return null;
    }

    private static string Together(UniqueValue m) => $"\"{m.With!.Label}\" {m.WithValue} and \"{m.Field.Label}\" {m.Value}";

    /// <summary>
    /// 2026-12-29: the same two values (certificate number and bill number) given twice in one application, or null. Several saved
    /// entries may share the name an item chooses its entry by (two certificates "ISO 9001"); the item then does not tell which one
    /// it is for, so as many repeats as such entries with different numbers are accepted.
    /// </summary>
    public static string? RepeatedPair(SchemeForm form, FormAnswers answers, string? section = null)
    {
        foreach (var s in form.Sections.Where(s => s.Repeating && (section is null || s.Key == section)))
            foreach (var g in UniqueValues(form, answers, s.Key).Where(u => u.With is not null && !string.IsNullOrEmpty(u.WithValue))
                         .GroupBy(u => (u.Field.Key, u.Value.ToUpperInvariant(), u.WithValue!.ToUpperInvariant())))
            {
                var m = g.First();
                if (g.Count() > Math.Max(1, NamesakesOf(form, s, m, answers))) return $"{Together(m)} are given twice in this application. Please enter them once.";
            }
        return null;
    }

    /// <summary>How many different values of the partner field the entries have that carry the same link name as <paramref name="m"/>'s entry.</summary>
    private static int NamesakesOf(SchemeForm form, FormSection s, UniqueValue m, FormAnswers answers)
    {
        if (PartnerOf(form, s, m.Field) is not { } with || with.Section.Key == s.Key || !answers.Sections.TryGetValue(with.Section.Key, out var entries)
            || LinkField(s, with.Section.Key) is not { } link) return 1;
        var name = link.CopyOf!.Trim()[(with.Section.Key.Length + 1)..];
        var mine = entries.FirstOrDefault(e => SameValue(e.Values.GetValueOrDefault(with.Field.Key), m.WithValue));
        return mine is null ? 1 : entries.Where(e => SameValue(e.Values.GetValueOrDefault(name), mine.Values.GetValueOrDefault(name)))
            .Select(e => e.Values.GetValueOrDefault(with.Field.Key)?.Trim().ToUpperInvariant() ?? "").Distinct().Count();
    }

    /// <summary>
    /// Whether a correction round lets the unit change a value that is unique with another one, or that other value
    /// (<paramref name="notValid"/>: the check paths found not valid). When not, the pair was accepted at the submission and is not asked again.
    /// </summary>
    public static bool PairMayChange(SchemeForm form, IReadOnlyCollection<string> notValid) =>
        form.Sections.Any(s => s.Fields.Any(f => PartnerOf(form, s, f) is { } with
            && notValid.Any(p => p.StartsWith(s.Key + "/", StringComparison.Ordinal) && p.EndsWith("/" + f.Key, StringComparison.Ordinal)
                || p.StartsWith(with.Section.Key + "/", StringComparison.Ordinal) && p.EndsWith("/" + with.Field.Key, StringComparison.Ordinal))));

    /// <summary>Every stored document of the answers with its place: (path "{section}/{item}/{field}", file name, field label).</summary>
    public static IEnumerable<(string Path, string File, string Label)> Documents(SchemeForm form, FormAnswers answers)
    {
        foreach (var s in form.Sections)
        {
            if (!answers.Sections.TryGetValue(s.Key, out var items)) continue;
            for (var i = 0; i < items.Count; i++)
                foreach (var f in s.Fields.Where(IsDocument))
                    foreach (var file in Files(items[i].Values.GetValueOrDefault(f.Key)))
                        yield return (SchemeApplications.PathOf(s.Key, i, f.Key), file, f.Label);
        }
        if (answers.Sections.TryGetValue(BankSection, out var bank) && bank.Count > 0)
            foreach (var file in Files(bank[0].Values.GetValueOrDefault(ChequeField)))
                yield return (ChequePath, file, "Cancelled cheque");
    }
}
