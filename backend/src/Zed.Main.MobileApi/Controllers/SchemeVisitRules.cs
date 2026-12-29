using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Portal.Features.Incentives;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// The rules of the onsite visit of an incentive scheme application (docs/INCENTIVE-SCHEMES.md, "Phase 2: onsite
/// verification"), kept apart from the controller so they can be tested on their own: what Recommend needs, the eligible
/// amount on the verified claim, the representative's mobile, the checks the assessor may write and the stored photo names.
/// </summary>
public static partial class SchemeVisitRules
{
    public const string Valid = "Yes";
    public const string NotValid = "No";
    public const string Recommend = "recommend";
    public const string Reject = "reject";

    public const int MaxRemarks = 1000;
    public const int MaxOverallRemarks = 4000;
    public const int MaxName = 200;
    public const string SelfieSlot = "onsite/selfie";
    public const string SiteSlot = "onsite/site";
    public const string SlotPrefix = "onsite/";

    /// <summary>A 10-digit Indian mobile number (the app's rule: it cannot begin with 0–5).</summary>
    public static bool IsMobile(string? value) => value is not null && MobilePattern().IsMatch(value);

    /// <summary>A person's name or a remark: trimmed, at most <paramref name="max"/> characters, no control characters but new lines.</summary>
    public static string? Text(string? value, int max, bool lines = false)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > max) return null;
        if (s.Any(c => char.IsControl(c) && !(lines && c is '\n' or '\r' or '\t'))) return null;
        return s;
    }

    /// <summary>
    /// Eligible = share % of the verified claim (whole rupees of the claim, as the desktop recommendation and the FA / TU
    /// pages: truncate, then the share), at most the maximum; nothing without a grade.
    /// </summary>
    public static decimal Eligible(decimal claim, decimal? sharePercent, decimal? maxAmount) =>
        sharePercent is not { } share || maxAmount is not { } max ? 0m : Math.Min(decimal.Round(decimal.Truncate(claim) * share / 100m, 2), max);

    /// <summary>The grade of a row (its share and maximum, set at submit); else the definition's by-level row of the level (or "All").</summary>
    public static (decimal? Share, decimal? Max) Grade(SchemeApplications.Row row, SchemeDefinition? def)
    {
        if (row.SharePercent is { } s && row.MaxAmount is { } m) return (s, m);
        if (def?.Grading is { Mode: SchemeRules.ByLevel } g)
        {
            var hit = g.Rows.FirstOrDefault(r => string.Equals(r.Key, row.SchemeLevel?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? g.Rows.FirstOrDefault(r => string.Equals(r.Key, "All", StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return (hit.SharePercent, hit.MaxAmount);
        }
        return (null, null);
    }

    /// <summary>An amount as the history entries and EligibleAmount write it ("150000.00").</summary>
    public static string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The verified claim's problem, or null: 0 up to the claimed amount, at most two decimals.</summary>
    public static string? VerifiedClaimProblem(decimal? verified, decimal? claimed)
    {
        if (verified is not { } v) return "Please enter the verified claim amount.";
        if (v < 0 || decimal.Round(v, 2) != v) return "The verified claim is an amount in rupees (up to two decimals).";
        if (v > (claimed ?? 0)) return $"The verified claim cannot be more than the claimed amount (Rs. {Money(claimed ?? 0)}).";
        return null;
    }

    /// <summary>The onsite checks of the application, by path (the "onsite:" keys of FormChecks).</summary>
    public static Dictionary<string, FieldCheck> OnsiteChecks(IReadOnlyDictionary<string, FieldCheck> checks) =>
        checks.Where(c => c.Key.StartsWith(SchemeApplications.OnsiteCheckPrefix, StringComparison.Ordinal))
            .ToDictionary(c => c.Key[SchemeApplications.OnsiteCheckPrefix.Length..], c => c.Value, StringComparer.Ordinal);

    /// <summary>
    /// What still stops Recommend (empty when it may go): every onsite place checked, none Not valid, at least the minimum of
    /// photos for every item, the representative's name and mobile.
    /// </summary>
    public static List<string> RecommendProblems(SchemeDefinition def, FormAnswers answers, IReadOnlyDictionary<string, FieldCheck> formChecks,
        IReadOnlyCollection<string> photoSlots, string? representativeName, string? representativeMobile)
    {
        var problems = new List<string>();
        var onsite = OnsiteChecks(formChecks);
        var places = SchemeApplications.OnsitePlacesOf(def, answers);
        var open = places.Where(p => !onsite.ContainsKey(p.Path)).ToList();
        if (open.Count > 0) problems.Add($"Please check every answer first ({open.Count} left, e.g. \"{open[0].Label}\").");
        var notValid = places.Where(p => onsite.TryGetValue(p.Path, out var c) && c.Status == NotValid).ToList();
        if (notValid.Count > 0) problems.Add($"{notValid.Count} answer(s) are marked Not valid (e.g. \"{notValid[0].Label}\"): reject the application instead.");
        var min = Math.Max(0, def.Verification.OnsitePhotosMin);
        foreach (var item in SchemeApplications.OnsiteItemsOf(def, answers))
        {
            var name = SchemeApplications.OnsitePhotoName(item.Section, item.Index);
            var n = photoSlots.Count(s => string.Equals(s, name, StringComparison.Ordinal));
            if (n < min) problems.Add($"\"{item.Title}\": take at least {min} photo(s) ({n} taken).");
        }
        if (Text(representativeName, MaxName) is null) problems.Add("Please enter the name of the unit's representative.");
        if (!IsMobile(representativeMobile)) problems.Add("Please enter the representative's 10-digit mobile number.");
        return problems;
    }

    /// <summary>
    /// 2026-12-30 (rule 64): the people of the opening meeting with the verifier first, or the problem: at least one from the unit, each with
    /// a name and a designation. A person sent with the verifier's own name is the verifier.
    /// </summary>
    public static (List<SchemeVisit.Participant>? People, string? Problem) Participants(IReadOnlyList<Models.Assessor.Participant>? sent, string verifier)
    {
        var list = new List<SchemeVisit.Participant> { new(verifier, SchemeVisit.VerifierDesignation, true) };
        foreach (var p in sent ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.name) || SAController.NameKey(p.name) == SAController.NameKey(verifier)) continue;
            if (Text(p.name, MaxName) is not { } name) return (null, $"The name of a participant can have at most {MaxName} characters.");
            if (Text(p.designation, MaxName) is not { } designation) return (null, $"Please enter the designation of {name}.");
            list.Add(new(name, designation));
        }
        if (list.Count < 2) return (null, "Please add at least one participant from the unit (besides the verifier).");
        return list.Count > SchemeVisit.MaxParticipants ? (null, $"At most {SchemeVisit.MaxParticipants} participants can be added.") : (list, null);
    }

    /// <summary>
    /// What still stops Recommend in the new visit (empty when it may go): the photos of the unit, the opening meeting, every answer and
    /// document checked, the bank account and other details Valid, the reason of every amount that is not the claimed one, and for each
    /// technology that counts in the claim its seven pictures, the label's details and a serial number no other claim has. A technology that is
    /// wrong or not found counts as Rs. 0 with its reason and does not stop the others.
    /// </summary>
    public static List<string> VisitProblems(SchemeDefinition def, SchemeApplications.Row row, IReadOnlyList<SchemeVisit.Line> lines, IReadOnlyCollection<string> photoSlots,
        IReadOnlyDictionary<string, string> serialsUsed)
    {
        var problems = new List<string>();
        int Taken(string slot) => photoSlots.Count(s => string.Equals(s, slot, StringComparison.Ordinal));
        if (Taken(SchemeVisit.SiteSlot) < SchemeVisit.SitePhotosMin) problems.Add($"Please take at least {SchemeVisit.SitePhotosMin} photos of the unit from outside.");
        if (row.VisitMeetingOn is null) problems.Add("Please submit the opening meeting first.");

        var onsite = OnsiteChecks(row.Checks);
        var places = SchemeApplications.OnsitePlacesOf(def, row.Answers, newVisit: true);
        var open = places.Where(p => !onsite.ContainsKey(p.Path)).ToList();
        if (open.Count > 0) problems.Add($"Please check every answer first ({open.Count} left, e.g. \"{open[0].Label}\").");
        var counted = lines.Where(l => l.HasClaim).Select(l => (l.Section, l.Index)).ToHashSet();
        var notValid = places.Where(p => !counted.Contains((p.Section, p.Index)) && onsite.TryGetValue(p.Path, out var c) && c.Status == NotValid).ToList();
        if (notValid.Count > 0) problems.Add($"\"{notValid[0].Label}\" is marked Not valid: reject the application instead.");

        foreach (var l in lines)
        {
            if (l.NeedsReason && string.IsNullOrWhiteSpace(l.Entry.Reason)) problems.Add($"\"{l.Title}\": please write the reason for the verified amount of Rs. {Money(l.Verified)}.");
            if (!l.NeedsPictures) continue;
            if (!l.Technology)
            {
                var min = Math.Max(0, def.Verification.OnsitePhotosMin);
                var n = Taken(SchemeApplications.OnsitePhotoName(l.Section, l.Index));
                if (n < min) problems.Add($"\"{l.Title}\": take at least {min} photo(s) ({n} taken).");
                continue;
            }
            var missing = SchemeVisit.Points.Where(p => Taken(SchemeVisit.PointSlot(l.Section, l.Index, p.Key)) == 0).ToList();
            if (missing.Count > 0) problems.Add($"\"{l.Title}\": {missing.Count} picture(s) left, e.g. \"{missing[0].Title}\".");
            if (l.Entry is { Make: null } or { Model: null } or { Serial: null }) problems.Add($"\"{l.Title}\": please write the make, model and serial number of the label.");
            if (serialsUsed.TryGetValue(SchemeVisit.EntryKey(l.Section, l.Index), out var by))
                problems.Add($"\"{l.Title}\": the serial number {l.Entry.Serial} is already in the claim of {by}. Correct it, or set the amount to 0 with the reason.");
        }
        if (lines.Any(l => l.HasClaim) && SchemeVisit.Total(lines) <= 0) problems.Add("No amount is verified: reject the application instead.");
        return problems;
    }

    /// <summary>
    /// The stored name of an onsite photo: the time (17 digits) and 8 hex of a hash of the application and the app's photo id, so
    /// a retried send is recognised (<see cref="SameUpload"/>) and the name has the scheme uploads' form (SchemeUploads.IsGenerated).
    /// </summary>
    public static string PhotoFileName(int applicationId, string appPhotoId, DateTime now) =>
        now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + Tag(applicationId, appPhotoId) + ".jpg";

    public static string Tag(int applicationId, string appPhotoId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{applicationId}:{appPhotoId}")))[..8];

    /// <summary>The stored file of the app's photo id (a retried send), by its tag.</summary>
    public static bool SameUpload(string? storedName, int applicationId, string appPhotoId) =>
        storedName is { Length: 29 } && storedName.EndsWith(Tag(applicationId, appPhotoId) + ".jpg", StringComparison.Ordinal);

    /// <summary>A stored scheme file name (an upload of the applicant or an onsite photo): 17 digits, 8 hex, .pdf / .jpg / .png.</summary>
    public static bool IsStoredName(string? name) => name is not null && StoredName().IsMatch(name);

    /// <summary>The file names a document or photo answer holds (a JSON list), or none.</summary>
    public static List<string> FilesOf(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v) || !v.StartsWith('[')) return [];
        try { return JsonSerializer.Deserialize<List<string?>>(v)?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>The files of a place checked at the visit (none when it is not a document or photo).</summary>
    public static List<string> FilesAt(SchemeDefinition def, FormAnswers answers, SchemeApplications.OnsitePlace p) =>
        def.Form.Sections.FirstOrDefault(s => s.Key == p.Section)?.Fields.FirstOrDefault(f => f.Key == p.Field)?.Type is "document" or "photo"
            ? FilesOf(answers.Sections.GetValueOrDefault(p.Section)?.ElementAtOrDefault(p.Index)?.Values.GetValueOrDefault(p.Field)) : [];

    /// <summary>An answer as text: a JSON list joined with commas, else the value.</summary>
    public static string? Display(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.StartsWith('['))
        {
            try { return string.Join(", ", JsonSerializer.Deserialize<List<string?>>(v)?.Where(x => !string.IsNullOrWhiteSpace(x)) ?? []); }
            catch (JsonException) { /* plain text */ }
        }
        return v;
    }

    /// <summary>Every document and photo of the answers (the files the app may open).</summary>
    public static HashSet<string> AllFiles(SchemeDefinition? def, FormAnswers answers)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, items) in answers.Sections)
        {
            var section = def?.Form.Sections.FirstOrDefault(s => s.Key == key);
            foreach (var item in items)
                foreach (var (field, value) in item.Values)
                {
                    var type = section?.Fields.FirstOrDefault(f => f.Key == field)?.Type;
                    if (type is null or "document" or "photo") set.UnionWith(FilesOf(value));
                }
        }
        return set;
    }

    /// <summary>"yyyy-MM-ddTHH:mm:ss" (the dates the assessor app reads).</summary>
    public static string? Iso(DateTime? d) => d?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>A GPS fix as the app sends it: a latitude and a longitude that read as numbers in range.</summary>
    public static bool HasGps(string? latitude, string? longitude) =>
        double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) && lat is >= -90 and <= 90 &&
        double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) && lon is >= -180 and <= 180 &&
        !(lat == 0 && lon == 0);

    [GeneratedRegex(@"^[6-9][0-9]{9}$")] private static partial Regex MobilePattern();

    [GeneratedRegex(@"^\d{17}[0-9a-f]{8}\.(pdf|jpg|png)$")] private static partial Regex StoredName();
}
