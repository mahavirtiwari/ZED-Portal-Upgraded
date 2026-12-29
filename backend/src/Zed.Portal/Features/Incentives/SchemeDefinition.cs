using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Zed.Portal.Features.Incentives;

/// <summary>
/// An incentive scheme the Admin defines (Admin → Incentives → Schemes, 2026-11-20, approved design): its dashboard card, when it
/// opens (activation), how the benefit is graded, the generic applicant form ("Add more" items, documents, the standard blocks)
/// and its verification (desktop, or desktop + onsite; correction rounds). Stored as JSON in dbo.Incentives.SchemeJson
/// (migration 0105), the row's SchemeCode = <see cref="Code"/>.
/// </summary>
public sealed record SchemeDefinition
{
    public string Code { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Active { get; init; }
    public int OrderNo { get; init; }
    public SchemeCard Card { get; init; } = new();
    public SchemeActivation Activation { get; init; } = new();
    public SchemeGrading Grading { get; init; } = new();
    public SchemeForm Form { get; init; } = new();
    public SchemeVerification Verification { get; init; } = new();

    /// <summary>
    /// 2026-11-20: the applicant's disclaimer, instructions and declaration of this scheme (plain text, line breaks kept; the
    /// Admin edits them in the scheme editor). Empty = the global wording of Admin → Texts (msme.scheme.* / msme.schemes.*).
    /// </summary>
    public string? Disclaimer { get; init; }
    public string? Instructions { get; init; }
    public string? Declaration { get; init; }

    /// <summary>
    /// 2026-11-20: the version of the templates (SchemeTemplates.Version) a built-in scheme (Financial Assistance, the direct
    /// Technology Upgradation) was last brought up to; 0 = before versions (SchemeTemplates.Upgrade).
    /// </summary>
    public int TemplateVersion { get; init; }
}

/// <summary>The dashboard card's wording (the applicant's page heading is <see cref="Title"/>).</summary>
public sealed record SchemeCard
{
    public string Title { get; init; } = "";
    public string? Highlight { get; init; }
    public string? Details { get; init; }
    /// <summary>One of the dashboard's card icons: star, rupee, zap, award, users, building, bank, trend, pin.</summary>
    public string Icon { get; init; } = "star";
}

/// <summary>
/// When the scheme opens for a unit. <see cref="Mode"/>: <see cref="SchemeRules.Levels"/> (certified at one of
/// <see cref="Levels"/>: one claim per level and certificate), <see cref="SchemeRules.Registration"/> (once registered: one
/// claim) or <see cref="SchemeRules.Handholding"/> (Handholding completed: one claim per handholding).
/// </summary>
public sealed record SchemeActivation
{
    public string Mode { get; init; } = SchemeRules.Levels;
    public IReadOnlyList<string> Levels { get; init; } = [];
}

/// <summary>
/// The benefit: <see cref="Mode"/> <see cref="SchemeRules.ByLevel"/> (a row per level code) or <see cref="SchemeRules.BySize"/>
/// (a row per enterprise size: Micro, Small, Medium). Eligible = share % of the claim, at most the row's maximum.
/// </summary>
public sealed record SchemeGrading
{
    public string Mode { get; init; } = SchemeRules.ByLevel;
    public IReadOnlyList<SchemeGrade> Rows { get; init; } = [];
    /// <summary>
    /// 2026-11-24 (the user: "additional subsidy based on enterprise size ... Micro 80 + 10"): by level only, the share added
    /// on top of the level's share for a unit of that size (Micro, Small, Medium; at most 100% in all). The maximum stays the
    /// level's. Empty (or 0) = no additional share. 2026-12-29: the additional benefit is by special category
    /// (<see cref="CategoryAdditional"/>); the page offers this one only for a scheme that already has it, until the Admin empties it.
    /// </summary>
    public IReadOnlyList<SizeShare> SizeAdditional { get; init; } = [];
    /// <summary>
    /// 2026-12-29 (the user: "the additional benefit is not for the sizes ... the additional categories like during the certification
    /// subsidy ... if not there, it will be blank and it will be considered as 0"): the share added on top for a unit of a special
    /// category (the fee's categories, 1-8), by level and by size alike. Empty (the default) = every unit gets the row's share. A unit
    /// of more than one category gets the highest one only, never their sum (as the fee's subsidy, dbo.FN_V4_SUBSIDY_CATEGORY); at
    /// most 100% in all; the maximum stays the row's.
    /// </summary>
    public IReadOnlyList<CategoryShare> CategoryAdditional { get; init; } = [];
}

public sealed record SchemeGrade(string Key, decimal SharePercent, decimal MaxAmount);

/// <summary>The additional share (%) of an enterprise size, on top of the level's share (<see cref="SchemeGrading.SizeAdditional"/>).</summary>
public sealed record SizeShare(string Size, decimal AdditionalPercent);

/// <summary>The additional share (%) of a special category (<see cref="SchemeGrading.CategoryAdditional"/>).</summary>
public sealed record CategoryShare(int Category, decimal AdditionalPercent);

/// <summary>The applicant's form: the standard blocks, the Admin's sections and the document rules.</summary>
public sealed record SchemeForm
{
    public SchemeBlocks Blocks { get; init; } = new();
    public IReadOnlyList<FormSection> Sections { get; init; } = [];
    public IReadOnlyList<DocumentRule> Rules { get; init; } = [];
}

/// <summary>
/// The standard blocks, each on or off. Their wording is in Admin → Texts (msme.scheme.disclaimer / instructions / declaration,
/// with the scheme code: msme.scheme.{CODE}.disclaimer when the Admin writes one for the scheme).
/// </summary>
public sealed record SchemeBlocks
{
    public bool Disclaimer { get; init; } = true;
    public bool Instructions { get; init; } = true;
    public bool UnitConfirm { get; init; } = true;
    /// <summary>Account no. (twice), IFSC, branch, bank and the cancelled cheque (the FA / TU checks).</summary>
    public bool BankAccount { get; init; } = true;
    /// <summary>
    /// 2026-12-30 (rule 64): the account details and the cancelled cheque are also checked at the onsite visit (Admin: "Checked at" Desktop
    /// and onsite). The desktop officer checks them always. Applications of the new visit only (<see cref="SchemeVisit"/>).
    /// </summary>
    public bool BankAtVisit { get; init; }
    public bool Declaration { get; init; } = true;
}

/// <summary>
/// A section of the form. <see cref="Repeating"/>: "Add more" items (between <see cref="MinItems"/> and <see cref="MaxItems"/>),
/// each saved on its own; an item may start by picking an entry of <see cref="Pick"/> (e.g. a technology).
/// </summary>
public sealed record FormSection
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Help { get; init; }
    public bool Repeating { get; init; }
    public int MinItems { get; init; } = 1;
    public int MaxItems { get; init; } = 1;
    public PickSource? Pick { get; init; }
    public IReadOnlyList<FormField> Fields { get; init; } = [];
}

/// <summary>
/// What an item picks: <see cref="Kind"/> <see cref="SchemeRules.PickTechnologies"/> (Masters → Technologies; with
/// <see cref="SectorFilter"/> only those of the unit's NIC sector) or <see cref="SchemeRules.PickOptions"/> (<see cref="Options"/>).
/// <see cref="NoRepeat"/>: an entry can be picked once per application.
/// </summary>
public sealed record PickSource
{
    public string Kind { get; init; } = SchemeRules.PickOptions;
    public string Label { get; init; } = "";
    public IReadOnlyList<string> Options { get; init; } = [];
    public bool SectorFilter { get; init; } = true;
    public bool NoRepeat { get; init; } = true;
}

/// <summary>
/// A field. <see cref="Type"/>: text, longtext, number, amount, date, choice, multichoice, yesno, copy, document, photo
/// (<see cref="SchemeRules.FieldTypes"/>). Limits by type: <see cref="MaxLength"/> (text), <see cref="Min"/> / <see cref="Max"/>
/// (number, amount), <see cref="DateMin"/> / <see cref="DateMax"/> (date: "today", "certified", "days:N", "date:yyyy-MM-dd"; the earliest date also
/// "registered": the day the unit registered in ZED, <see cref="SchemeRules.FromRegistration"/>),
/// <see cref="Options"/> (choice, multichoice), <see cref="CopyOf"/> (copy: an earlier field key of the same section, or
/// "section.field"), <see cref="MaxFiles"/> (document, photo: 1–3). <see cref="IsClaim"/>: an amount that adds up to the claim.
/// <see cref="AssessorChecks"/>: the desktop (or onsite) assessor marks the answer valid / not valid.
/// </summary>
public sealed record FormField
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string? Help { get; init; }
    public string Type { get; init; } = "text";
    public bool Required { get; init; } = true;
    public bool AssessorChecks { get; init; }
    public int? MaxLength { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public string? DateMin { get; init; }
    public string? DateMax { get; init; }
    public IReadOnlyList<string> Options { get; init; } = [];
    public string? CopyOf { get; init; }
    public bool IsClaim { get; init; }
    public int? MaxFiles { get; init; }
    /// <summary>
    /// 2026-12-09 (the user: "Please add the upload limit also"): the largest size of each file of a document or photo field,
    /// 1–<see cref="SchemeRules.MaxFileMb"/> MB (null: <see cref="SchemeRules.MaxFileMb"/>).
    /// </summary>
    public int? MaxFileMb { get; init; }
    /// <summary>
    /// 2026-11-20 (phase 2): who checks the answer when <see cref="AssessorChecks"/>: "desktop" (default), "onsite" (the onsite
    /// assessor in the app) or "both" (<see cref="SchemeRules.CheckStages"/>).
    /// </summary>
    public string? CheckStage { get; init; }
    /// <summary>
    /// 2026-11-20 (no duplicate claims): the value cannot repeat across the unit's other applications of the same scheme that
    /// are not rejected (e.g. an invoice number). Text, number, amount or date fields only.
    /// </summary>
    public bool Unique { get; init; }
    /// <summary>
    /// 2026-12-29 (the user, old-versus-new rule 12): with <see cref="Unique"/>, the value is refused only when this field's value
    /// is the same too: a field of the same item, or "section.field" of the entry the item belongs to (as <see cref="CopyOf"/>).
    /// Financial Assistance: the bill number with its certificate number. Empty (or a field the form no longer has): the value alone.
    /// </summary>
    public string? UniqueWith { get; init; }
    /// <summary>2026-11-20 (as the legacy forms, e.g. FA "Validity (years)" 1–100): a number field takes whole numbers only.</summary>
    public bool WholeNumber { get; init; }
    /// <summary>
    /// 2026-12-30 (old rule, the FA "Copy of Certificate"): a document that is the certificate itself. Marked valid, it needs the
    /// source of validation and a screenshot (<see cref="ClaimDocumentRule"/>).
    /// </summary>
    public bool IsCertificate { get; init; }
}

/// <summary>
/// A rule across documents: <see cref="Kind"/> "AtLeast" (at least <see cref="Count"/> files among <see cref="Fields"/>, keys of
/// document fields of the same section, e.g. FA's CA certificate + invoice ≥ 2).
/// </summary>
public sealed record DocumentRule(string Kind, int Count, IReadOnlyList<string> Fields, string? Message);

/// <summary>
/// The verification: <see cref="Flow"/> <see cref="SchemeRules.Desktop"/> or <see cref="SchemeRules.DesktopOnsite"/> (onsite in
/// the assessor app: phase 2). Correction rounds: at most <see cref="CorrectionRounds"/>, each answered within
/// <see cref="CorrectionDays"/> days; then (or when the last round is still not valid) rejected automatically. Allotment:
/// round robin (<see cref="AutoAllot"/>) among the desktop incentive verification agencies ticked for the scheme, by the unit's state and district.
/// </summary>
public sealed record SchemeVerification
{
    public string Flow { get; init; } = SchemeRules.Desktop;
    public int CorrectionRounds { get; init; } = 2;
    public int CorrectionDays { get; init; } = 30;
    public bool AutoAllot { get; init; } = true;
    /// <summary>2026-11-20 (phase 2): the onsite assessor's photos of each "Add more" item (or of a plain section): 0–5 / 1–5.</summary>
    public int OnsitePhotosMin { get; init; } = 1;
    public int OnsitePhotosMax { get; init; } = 3;
    /// <summary>
    /// 2026-12-30 (rule 64): the fields ("section.field") the visit checked before the portal itself set a built-in scheme's fields to be
    /// checked at both (SchemeTemplates.Upgrade, version 6). An application submitted before the new visit is checked by this list, so
    /// nothing changes for it. Null: the fields' own setting.
    /// </summary>
    public IReadOnlyList<string>? OnsiteFieldsBefore { get; init; }
}

/// <summary>The fixed vocabulary of the definitions, the JSON options and the Admin's checks.</summary>
public static partial class SchemeRules
{
    public const string Levels = "Levels";
    public const string Registration = "Registration";
    public const string Handholding = "Handholding";
    public static readonly IReadOnlyList<string> ActivationModes = [Levels, Registration, Handholding];

    public const string ByLevel = "Level";
    public const string BySize = "Size";
    public static readonly IReadOnlyList<string> Sizes = ["Micro", "Small", "Medium"];

    /// <summary>The special categories (AssessmentFee.SpecialCategory without 0 General), named as on the fee page.</summary>
    public static readonly IReadOnlyDictionary<int, string> Categories = new Dictionary<int, string>
    {
        [1] = "SC-owned MSME", [2] = "Woman-owned MSME", [3] = "ST-owned MSME", [4] = "Aspirational district",
        [5] = "LWE district", [6] = "Himalayan region", [7] = "Island territory", [8] = "North Eastern Region",
    };

    public const string Desktop = "Desktop";
    public const string DesktopOnsite = "DesktopOnsite";

    public const string StageDesktop = "desktop";
    public const string StageOnsite = "onsite";
    public const string StageBoth = "both";
    public static readonly IReadOnlyList<string> CheckStages = [StageDesktop, StageOnsite, StageBoth];

    /// <summary>The stage that checks a field (desktop when not set).</summary>
    public static string StageOf(FormField f) => CheckStages.Contains(f.CheckStage ?? "") ? f.CheckStage! : StageDesktop;

    /// <summary>The desktop assessor checks the field (Desktop flow: every checked field).</summary>
    public static bool DesktopChecks(FormField f, string flow) => f.AssessorChecks && (flow == Desktop || StageOf(f) != StageOnsite);

    /// <summary>The onsite assessor checks the field (Desktop + Onsite flow only).</summary>
    public static bool OnsiteChecks(FormField f, string flow) => f.AssessorChecks && flow == DesktopOnsite && StageOf(f) != StageDesktop;

    public const string PickTechnologies = "Technologies";
    public const string PickOptions = "Options";

    public static readonly IReadOnlyList<string> FieldTypes =
        ["text", "longtext", "number", "amount", "date", "choice", "multichoice", "yesno", "copy", "document", "photo"];

    public const int MaxSections = 10;
    public const int MaxFields = 40;
    public const int MaxItemsLimit = 50;
    public const int MaxOptions = 50;
    public const int MaxTextLength = 4000;
    /// <summary>The largest amount a field accepts (10 crore, as FA / TU).</summary>
    public const decimal AmountCeiling = 100_000_000m;
    /// <summary>A document file: PDF / JPEG / PNG up to 5 MB (SchemeUploads).</summary>
    public const int MaxFileMb = 5;
    /// <summary>Files per document field (the legacy FA / TU pages: 3 per document type).</summary>
    public const int MaxFilesPerField = 3;
    /// <summary>The scheme's own disclaimer, instructions or declaration (characters).</summary>
    public const int MaxSchemeTextLength = 10000;

    /// <summary>2026-12-13 (Admin audit follow-up): a section's or field's help and a document rule's message (characters), as the page.</summary>
    public const int MaxHelpLength = 300;
    /// <summary>A document rule's count of files, as the page (1–20).</summary>
    public const int MaxRuleCount = 20;
    /// <summary>The dashboard's card icons (the page's CARD_ICONS).</summary>
    public static readonly IReadOnlyList<string> CardIcons = ["star", "rupee", "zap", "award", "users", "building", "bank", "trend", "pin"];

    /// <summary>The field types that can be unique (<see cref="FormField.Unique"/>).</summary>
    public static readonly IReadOnlyList<string> UniqueTypes = ["text", "number", "amount", "date"];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,39}$")]
    public static partial Regex CodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,39}$")]
    public static partial Regex KeyPattern();

    /// <summary>
    /// 2026-12-29 (the user, rule 19: "The dates visible should be the date of registration and future dates till the current date.
    /// Backdate is not required"): the earliest date of a date field is the day the unit registered in ZED; that day itself is allowed.
    /// </summary>
    public const string FromRegistration = "registered";

    public static bool IsFromRegistration(FormField f) => f.Type == "date" && f.DateMin == FromRegistration;

    /// <summary>The form has a date limited by the unit's registration in ZED.</summary>
    public static bool HasRegistrationDate(SchemeForm form) => form.Sections.Any(s => s.Fields.Any(IsFromRegistration));

    [GeneratedRegex(@"^(today|certified|days:\d{1,4}|date:\d{4}-\d{2}-\d{2})$")]
    public static partial Regex DateBoundPattern();

    public static SchemeDefinition? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<SchemeDefinition>(json, Json); }
        catch (JsonException) { return null; }
    }

    public static string Serialize(SchemeDefinition d) => JsonSerializer.Serialize(d, Json);

    /// <summary>The first problem of a definition the Admin saves, or null.</summary>
    public static string? Problem(SchemeDefinition? d, IReadOnlyCollection<string> levelCodes)
    {
        if (d is null) return "Please fill in the scheme.";
        if (!CodePattern().IsMatch(d.Code ?? "")) return "The code: 2–40 capital letters, digits or _ , starting with a letter.";
        if (string.IsNullOrWhiteSpace(d.Name) || d.Name.Length > 200) return "The name is required (up to 200 characters).";
        if (string.IsNullOrWhiteSpace(d.Card?.Title) || d.Card.Title.Length > 200) return "The card title is required (up to 200 characters).";
        if ((d.Card.Highlight?.Length ?? 0) > 300 || (d.Card.Details?.Length ?? 0) > 2000) return "The card's highlight (300) or details (2000) are too long.";
        // 2026-12-13 (Admin audit follow-up): the page's icon list, help, label and message limits were checked on the page only.
        if (!string.IsNullOrWhiteSpace(d.Card.Icon) && !CardIcons.Contains(d.Card.Icon)) return "The card icon: choose one of the list.";

        if (!ActivationModes.Contains(d.Activation?.Mode)) return "Choose when the scheme opens.";
        if (d.Activation!.Mode == Levels)
        {
            if (d.Activation.Levels.Count == 0) return "Choose at least one certification level the scheme opens after.";
            if (d.Activation.Levels.FirstOrDefault(l => !levelCodes.Contains(l, StringComparer.OrdinalIgnoreCase)) is { } bad) return $"Unknown level {bad}.";
        }

        if (d.Grading?.Mode is not (ByLevel or BySize)) return "Choose how the benefit is graded.";
        if (d.Grading.Rows.Count == 0) return "Add the share % and maximum of at least one row.";
        foreach (var g in d.Grading.Rows)
        {
            // By level: a level code, or "All" (every level), "Registration" / "Handholding" (the schemes that open then).
            var known = d.Grading.Mode == BySize ? Sizes.Contains(g.Key)
                : levelCodes.Contains(g.Key, StringComparer.OrdinalIgnoreCase) || g.Key is "All" or Registration or Handholding;
            if (!known) return $"Grading: unknown row {g.Key}.";
            if (g.SharePercent is < 0 or > 100) return $"Grading {g.Key}: the share is 0–100 %.";
            // 2026-12-13 (Admin audit follow-up): an application keeps the share with 2 decimals while the amount used every decimal.
            if (g.SharePercent != decimal.Round(g.SharePercent, 2)) return $"Grading {g.Key}: the share can have at most 2 decimals.";
            if (g.MaxAmount != decimal.Round(g.MaxAmount, 2)) return $"Grading {g.Key}: the maximum can have at most 2 decimals.";
            if (g.MaxAmount is < 0 || g.MaxAmount > AmountCeiling) return $"Grading {g.Key}: the maximum is 0 to 10 crore.";
        }
        if (d.Grading.Rows.GroupBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) return "Grading: a row is listed twice.";
        foreach (var a in d.Grading.SizeAdditional ?? [])
        {
            if (!Sizes.Contains(a.Size)) return $"Grading: unknown enterprise size {a.Size}.";
            if (a.AdditionalPercent is < 0 or > 100) return $"Grading {a.Size}: the additional share is 0–100 %.";
            if (a.AdditionalPercent != decimal.Round(a.AdditionalPercent, 2)) return $"Grading {a.Size}: the additional share can have at most 2 decimals.";
        }
        if ((d.Grading.SizeAdditional ?? []).GroupBy(a => a.Size, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) return "Grading: an enterprise size is listed twice.";
        if (d.Grading.Mode == BySize && (d.Grading.SizeAdditional ?? []).Any(a => a.AdditionalPercent != 0))
            return "Grading: the additional share by enterprise size goes with grading by level.";
        foreach (var c in d.Grading.CategoryAdditional ?? [])
        {
            if (!Categories.TryGetValue(c.Category, out var name)) return $"Grading: unknown special category {c.Category}.";
            if (c.AdditionalPercent is < 0 or > 100) return $"Grading {name}: the additional share is 0–100 %.";
            if (c.AdditionalPercent != decimal.Round(c.AdditionalPercent, 2)) return $"Grading {name}: the additional share can have at most 2 decimals.";
        }
        if ((d.Grading.CategoryAdditional ?? []).GroupBy(c => c.Category).Any(g => g.Count() > 1)) return "Grading: a special category is listed twice.";
        if (GradingGap(d.Activation, d.Grading) is { } gap) return gap;

        foreach (var (label, text) in new[] { ("disclaimer", d.Disclaimer), ("instructions", d.Instructions), ("declaration", d.Declaration) })
            if ((text?.Length ?? 0) > MaxSchemeTextLength) return $"The {label} is too long (up to {MaxSchemeTextLength} characters).";

        if (d.Verification?.Flow is not (Desktop or DesktopOnsite)) return "Choose the verification flow.";
        if (d.Verification.CorrectionRounds is < 0 or > 5) return "Correction rounds: 0 to 5.";
        if (d.Verification.CorrectionDays is < 1 or > 180) return "Correction days: 1 to 180.";
        if (d.Verification.OnsitePhotosMin is < 0 or > 5 || d.Verification.OnsitePhotosMax is < 1 or > 5 || d.Verification.OnsitePhotosMin > d.Verification.OnsitePhotosMax)
            return "Onsite photos per item: 0–5 at least, 1–5 at most, the minimum not above the maximum.";

        return FormProblem(d.Form);
    }

    /// <summary>
    /// 2026-11-20: every claim must find its grade. By level: a row (or "All") for each level the scheme opens after (for
    /// Registration / Handholding: that row or "All"); by size: a row for Micro, Small and Medium. Null when complete.
    /// </summary>
    public static string? GradingGap(SchemeActivation? activation, SchemeGrading? grading)
    {
        if (activation is null || grading is null) return null;
        bool Has(string key) => grading.Rows.Any(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
        if (grading.Mode == BySize)
            return Sizes.FirstOrDefault(s => !Has(s)) is { } size ? $"Grading: add the share and maximum of {size} enterprises." : null;
        if (Has("All")) return null;
        IReadOnlyList<string> needed = activation.Mode == Levels ? activation.Levels : [activation.Mode];
        return needed.FirstOrDefault(k => !Has(k)) is { } missing
            ? $"Grading: add a row for {Zed.Core.Data.LevelRegistry.Find(missing)?.Name ?? missing} (or All): its claims would have no grade."
            : null;
    }

    public static string? FormProblem(SchemeForm? f)
    {
        if (f is null || f.Sections.Count == 0) return "Add at least one section to the form.";
        if (f.Sections.Count > MaxSections) return $"At most {MaxSections} sections.";
        var sectionKeys = new HashSet<string>();
        var claims = 0;
        foreach (var s in f.Sections)
        {
            if (!KeyPattern().IsMatch(s.Key ?? "") || !sectionKeys.Add(s.Key!)) return $"Section \"{s.Title}\": invalid or repeated key.";
            if (string.IsNullOrWhiteSpace(s.Title) || s.Title.Length > 200) return "Every section needs a title (up to 200 characters).";
            if ((s.Help?.Length ?? 0) > MaxHelpLength) return $"Section \"{s.Title}\": the help is up to {MaxHelpLength} characters.";
            if (s.Repeating && (s.MinItems < 0 || s.MaxItems < 1 || s.MaxItems > MaxItemsLimit || s.MinItems > s.MaxItems))
                return $"Section \"{s.Title}\": items between 0 and {MaxItemsLimit}, the minimum not above the maximum.";
            if (s.Pick is { } p)
            {
                if (!s.Repeating) return $"Section \"{s.Title}\": a pick list belongs to an \"Add more\" section.";
                if (p.Kind is not (PickTechnologies or PickOptions)) return $"Section \"{s.Title}\": choose what an item picks.";
                if ((p.Label?.Length ?? 0) > 100) return $"Section \"{s.Title}\": the pick label is up to 100 characters.";
                if (p.Kind == PickOptions && (p.Options.Count == 0 || p.Options.Count > MaxOptions)) return $"Section \"{s.Title}\": 1–{MaxOptions} options to pick from.";
            }
            if (s.Fields.Count == 0) return $"Section \"{s.Title}\": add at least one field.";
            if (s.Fields.Count > MaxFields) return $"Section \"{s.Title}\": at most {MaxFields} fields.";
            var keys = new HashSet<string>();
            foreach (var x in s.Fields)
            {
                if (!KeyPattern().IsMatch(x.Key ?? "") || !keys.Add(x.Key!)) return $"\"{x.Label}\": invalid or repeated field key.";
                if (string.IsNullOrWhiteSpace(x.Label) || x.Label.Length > 200) return "Every field needs a label (up to 200 characters).";
                if ((x.Help?.Length ?? 0) > MaxHelpLength) return $"\"{x.Label}\": the help is up to {MaxHelpLength} characters.";
                if (!FieldTypes.Contains(x.Type)) return $"\"{x.Label}\": unknown type.";
                if (x.MaxLength is < 1 or > MaxTextLength) return $"\"{x.Label}\": the length is 1–{MaxTextLength}.";
                if (x.Min is { } mn && x.Max is { } mx && mn > mx) return $"\"{x.Label}\": the minimum is above the maximum.";
                if (x.DateMin is { } dmin && dmin != FromRegistration && !DateBoundPattern().IsMatch(dmin)) return $"\"{x.Label}\": invalid earliest date.";
                if (x.DateMax is { } dmax && !DateBoundPattern().IsMatch(dmax)) return $"\"{x.Label}\": invalid latest date.";
                if (x.Type is "choice" or "multichoice" && (x.Options.Count == 0 || x.Options.Count > MaxOptions || x.Options.Any(o => string.IsNullOrWhiteSpace(o) || o.Length > 100)))
                    return $"\"{x.Label}\": 1–{MaxOptions} options of up to 100 characters.";
                if (x.Type == "copy" && string.IsNullOrWhiteSpace(x.CopyOf)) return $"\"{x.Label}\": choose the field it copies.";
                if (x.Type is "document" or "photo" && x.MaxFiles is < 1 or > MaxFilesPerField) return $"\"{x.Label}\": 1–{MaxFilesPerField} files.";
                if (x.MaxFileMb is { } mb && (x.Type is not ("document" or "photo") || mb is < 1 or > MaxFileMb))
                    return $"\"{x.Label}\": each file 1–{MaxFileMb} MB.";
                if (x.Unique && !UniqueTypes.Contains(x.Type)) return $"\"{x.Label}\": only a text, number, amount or date can be unique.";
                if (x.WholeNumber && x.Type != "number") return $"\"{x.Label}\": only a number field can take whole numbers only.";
                if (x.WholeNumber && ((x.Min is { } wmin && wmin != decimal.Truncate(wmin)) || (x.Max is { } wmax && wmax != decimal.Truncate(wmax))))
                    return $"\"{x.Label}\": the minimum and maximum of a whole-number field are whole numbers.";
                if (x.IsClaim && x.Type != "amount") return $"\"{x.Label}\": only an amount can be the claim.";
                if (x.IsCertificate && x.Type is not ("document" or "photo")) return $"\"{x.Label}\": only a document or photo can be the certificate.";
                if (x.CheckStage is { } stage && !CheckStages.Contains(stage)) return $"\"{x.Label}\": checked at desktop, onsite or both.";
                if (x.IsClaim) claims++;
            }
        }
        if (claims == 0) return "Mark one amount field as the claim.";
        foreach (var r in f.Rules)
        {
            if (r.Kind != "AtLeast" || r.Count < 1 || r.Fields.Count == 0) return "A document rule needs a count and its documents.";
            if (r.Count > MaxRuleCount) return $"A document rule's count is 1 to {MaxRuleCount}.";
            if ((r.Message?.Length ?? 0) > MaxHelpLength) return $"A document rule's message is up to {MaxHelpLength} characters.";
            var all = f.Sections.SelectMany(s => s.Fields).Where(x => x.Type is "document" or "photo").Select(x => x.Key).ToHashSet();
            if (r.Fields.Any(k => !all.Contains(k))) return "A document rule names a field that is not a document.";
            // 2026-12-09: a rule is checked when one item of a section is saved, so its documents are of one section (others were ignored).
            if (f.Sections.Count(s => s.Fields.Any(x => r.Fields.Contains(x.Key))) > 1)
                return "A document rule's documents must all be in the same section.";
        }
        return null;
    }
}
