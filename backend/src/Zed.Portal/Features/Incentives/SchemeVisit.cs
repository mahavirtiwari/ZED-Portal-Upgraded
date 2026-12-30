using System.Globalization;
using System.Text.Json;

namespace Zed.Portal.Features.Incentives;

/// <summary>
/// 2026-12-30 (the user, old-versus-new rule 64): the onsite visit of an incentive scheme works like the site assessment. Punch in
/// and out with the face check, photos of the unit from outside, an opening meeting (no closing meeting), each technology on its
/// own (the form's fields, its invoice and documents, 7 pictures, the label's make, model and serial number, its amount), the bank
/// account and cancelled cheque once for the claim, the result and the Admin's checklist.
/// <para>
/// Only for applications submitted after the rule (<see cref="Version"/> in FinancialAssistance.VisitVersion, written by the final
/// submit); an earlier one keeps the visit it had. Shared by the portal and the mobile API, which links this file.
/// </para>
/// </summary>
public static class SchemeVisit
{
    /// <summary>FinancialAssistance.VisitVersion of an application verified by this visit (null: the earlier visit).</summary>
    public const int Version = 2;

    public static bool IsNew(int? version) => version >= Version;

    /// <summary>The bank block in the answers and the checks (ApplicantForm.BankSection, AccountField, ChequeField).</summary>
    public const string BankSection = "_bank";
    public const string AccountField = "account";
    public const string ChequeField = "cheque";

    /// <summary>The photos of the unit from outside: section "_site" (a form's section key never starts with "_"), item 0.</summary>
    public const string SiteSection = "_site";
    public static readonly string SiteSlot = SchemeApplications.OnsitePhotoName(SiteSection, 0);
    /// <summary>As the site assessment's two site exterior photos.</summary>
    public const int SitePhotosMin = 2;
    public const int SitePhotosMax = 5;

    public const string MeetingSlot = "onsite/meeting";
    public const string PunchOutSlot = "onsite/out";

    /// <summary>The pictures of a technology, one of each: five of the machine and two of its label.</summary>
    public static readonly IReadOnlyList<(string Key, string Title)> Points =
    [
        ("front", "Full front view"), ("side", "Side or back view"), ("place", "Machine in its place"), ("panel", "Control panel"),
        ("running", "Machine running"), ("plate", "Name plate: make, model"), ("serial", "Serial number"),
    ];

    public static bool IsPoint(string? key) => Points.Any(p => p.Key == key);

    /// <summary>The name of a technology's picture: "onsite/{section}/{item}/{point}".</summary>
    public static string PointSlot(string section, int index, string point) => SchemeApplications.OnsitePhotoName(section, index) + "/" + point;

    public const string VerifierDesignation = "DFO Verifier";
    public const int MaxParticipants = 15;

    /// <summary>A person at the opening meeting (FinancialAssistance.VisitParticipants, a JSON list; the verifier first).</summary>
    public sealed record Participant(string Name, string Designation, bool Verifier = false);

    /// <summary>
    /// What the verifier wrote on an item (FinancialAssistance.VisitItems, by "{section}/{item}"): the amount it changed and why, and the
    /// make, model and serial number read from the label. <see cref="SerialKey"/>: the serial number without spaces and signs, by which
    /// the same machine is found in another claim.
    /// </summary>
    public sealed record Entry
    {
        public decimal? Amount { get; init; }
        public string? Reason { get; init; }
        public string? Make { get; init; }
        public string? Model { get; init; }
        public string? Serial { get; init; }
        public string? SerialKey { get; init; }
    }

    public static string EntryKey(string section, int index) => $"{section}/{index}";

    public static Dictionary<string, Entry> ParseEntries(string? json) => Parse<Dictionary<string, Entry>>(json) ?? new();
    public static List<Participant> ParseParticipants(string? json) => Parse<List<Participant>>(json) ?? [];
    public static List<string> ParseTexts(string? json) => Parse<List<string>>(json) ?? [];
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, SchemeRules.Json);

    private static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, SchemeRules.Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Letters and digits only, in capitals ("vx45-0917" and "VX45 0917" are the same).</summary>
    public static string Plain(string? value) => new((value ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// The serial number as it is compared with other claims; null when it cannot tell one machine from another ("NA", "Not
    /// available", "1"): at least four letters or digits, with a digit among them.
    /// </summary>
    public static string? SerialKey(string? serial) => Plain(serial) is { Length: >= 4 } k && k.Any(char.IsDigit) ? k : null;

    /// <summary>The text on the label is the one of the claim, or part of it ("VX-45" in "Alpha VX-45"); null without one of them.</summary>
    public static bool? Matches(string? label, string? claim)
    {
        var (a, b) = (Plain(label), Plain(claim));
        return a.Length == 0 || b.Length == 0 ? null : a == b || (Math.Min(a.Length, b.Length) >= 2 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)));
    }

    public static bool IsTechnology(FormSection s) => s.Pick?.Kind == SchemeRules.PickTechnologies;

    /// <summary>
    /// One item of the claim as verified. <see cref="Verified"/>: the verifier's amount, else the claimed one, else 0 while something of the
    /// item is Not valid (a wrong technology counts as Rs. 0 unless the verifier gives an amount). <see cref="NeedsReason"/>: the amount is not the
    /// claimed one or something is Not valid, so the reason must be written.
    /// </summary>
    public sealed record Line(string Section, int Index, string Title, bool Technology, bool HasClaim, decimal Claimed, decimal Verified, bool NotValid,
        Entry Entry, string? ClaimMake, string? ClaimModel)
    {
        public bool NeedsReason => HasClaim && (NotValid || Verified != Claimed);
        /// <summary>The item counts in the claim, so its pictures (and a technology's label) are needed.</summary>
        public bool NeedsPictures => !HasClaim || Verified > 0;
        public bool? MakeMatches => Matches(Entry.Make, ClaimMake) is { } m ? m || Matches(Entry.Make, ClaimModel) == true : null;
        public bool? ModelMatches => Matches(Entry.Model, ClaimModel);
    }

    /// <summary>The items of the claim (the form's order) with the onsite checks and the verifier's entries.</summary>
    public static IReadOnlyList<Line> LinesOf(SchemeDefinition def, FormAnswers answers, IReadOnlyDictionary<string, FieldCheck> formChecks, IReadOnlyDictionary<string, Entry> entries)
    {
        var list = new List<Line>();
        foreach (var item in SchemeApplications.OnsiteItemsOf(def, answers))
        {
            var s = def.Form.Sections.First(x => x.Key == item.Section);
            var values = answers.Sections[s.Key][item.Index].Values;
            var claims = s.Fields.Where(f => f.IsClaim).ToList();
            var claimed = claims.Sum(f => decimal.TryParse(values.GetValueOrDefault(f.Key), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m);
            var prefix = SchemeApplications.OnsiteKey(EntryKey(s.Key, item.Index) + "/");
            var notValid = formChecks.Any(c => c.Key.StartsWith(prefix, StringComparison.Ordinal) && c.Value.Status == "No");
            var entry = entries.GetValueOrDefault(EntryKey(s.Key, item.Index)) ?? new Entry();
            var verified = claims.Count == 0 ? 0m : entry.Amount ?? (notValid ? 0m : claimed);
            list.Add(new Line(s.Key, item.Index, item.Title, IsTechnology(s), claims.Count > 0, claimed, verified, notValid, entry,
                values.GetValueOrDefault("manufacturer"), values.GetValueOrDefault("model")));
        }
        return list;
    }

    /// <summary>The verified claim: the total of the items' verified amounts.</summary>
    public static decimal Total(IEnumerable<Line> lines) => lines.Sum(l => l.Verified);
}
