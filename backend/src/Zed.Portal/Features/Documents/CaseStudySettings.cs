using System.Text.Json;
using Zed.Core.Data;
using Zed.Core.Maintenance;

namespace Zed.Portal.Features.Documents;

/// <summary>A Basic Information figure of the case study: its column, which way is better, and how it is shown.</summary>
/// <param name="Better">"lower" or "higher" is better; null: no colour (a count of deliveries, a text answer).</param>
/// <param name="Kind">count, pct (a percentage: the change is in points), money (rupees), hours, value (with its own unit), text.</param>
public sealed record CaseStudyField(string Key, string? Better, string Kind);

/// <summary>A group of figures (a Basic Information section) with the charts it may be drawn as.</summary>
/// <param name="Measures">The section's "Measures taken" text answer, shown under it in the table (null: none).</param>
public sealed record CaseStudyGroupDef(string Key, IReadOnlyList<CaseStudyField> Fields, IReadOnlyList<string> Charts, string? Measures);

/// <summary>A group as the Admin set it: the figures ticked, the chart and the headline tile (one of its figures, or none).</summary>
public sealed record CaseStudyGroup(string Key, IReadOnlyList<string> Fields, string Chart, string? Headline);

/// <summary>
/// Admin → Admin Assessment → Workflow rules → Case Study Settings (2026-12-17, approved design docs/designs/case-study.html): what the
/// handholding case study shows (<see cref="ReportPages.CaseStudyAsync"/>), which charts it draws, how many photos it sets side by side
/// and who may open it. 2026-12-23 (the redesign): the journey, technology and team sections and the choice of milestones are gone (always
/// before and after the handholding); settings saved with them are read without them. JSON in main's dbo.V4Settings (key <see cref="CaseStudySettings.Key"/>; the other portals read it through
/// <see cref="IMainSettings"/>); the standard settings (<see cref="CaseStudySettings.Defaults"/>) while none is saved.
/// </summary>
/// <param name="EvidencePhotos">The baseline study's photos against the last progress review's, after the site tour's.</param>
/// <param name="PhotosPerSection">1, 2 or 0 (all) photos of each site tour section before and after.</param>
/// <param name="Unit">The unit may open its case study once it accepted Milestone 3.</param>
/// <param name="Co">The Consultant Organisation may open its own cases' (Milestone 3 completed).</param>
/// <param name="Admin">The Admin and the Master Admin may open every completed case's.</param>
/// <param name="Email">The unit is mailed a link when it accepts Milestone 3 (only with <paramref name="Unit"/>).</param>
public sealed record CaseStudyOptions(
    bool Results, bool Photos, bool Owner,
    IReadOnlyList<CaseStudyGroup> Groups,
    bool EvidencePhotos, int PhotosPerSection,
    bool Unit, bool Co, bool Admin, bool Email)
{
    /// <summary>2026-12-23 (the user: "Please also add this in case study section accordingly"): the Savings analysis page; settings saved before it have none (as the standard ones).</summary>
    public CaseStudySavings Savings { get; init; } = CaseStudySavings.Standard;
}

/// <summary>The Savings analysis page: the savings the consultant recorded at Milestone 3 (App Forms fields shown "As a saving").</summary>
/// <param name="Show">The page and the savings table under All figures.</param>
/// <param name="Headline">The total is the first headline tile of Results at a glance.</param>
/// <param name="Figures">"What is behind the savings": the figures chosen for the savings, before and after.</param>
/// <param name="Hidden">The keys of savings fields left out of the case study (and of the total).</param>
public sealed record CaseStudySavings(bool Show, bool Headline, bool Figures, IReadOnlyList<string> Hidden)
{
    public static readonly CaseStudySavings Standard = new(true, true, true, []);
}

public static class CaseStudySettings
{
    public const string Key = "CaseStudy.Settings";

    /// <summary>The headline tiles at most.</summary>
    public const int MaxHeadlines = 5;

    /// <summary>Main's dbo.V4Settings.SettingValue is nvarchar(2000) (migration 0051).</summary>
    public const int MaxStored = 2000;

    public const string Bars = "bars", Gauge = "gauge", Share = "share", TableOnly = "table";

    /// <summary>The energy sources' shares together (a share bar before and one after), a figure of the Energy group.</summary>
    public const string EnergyMix = "EnergyMix";

    /// <summary>The energy sources (column prefixes of ConsultancyBasicInformation: {prefix}Unit and {prefix}TotConsumpPer).</summary>
    public static readonly IReadOnlyList<string> EnergySources = ["Electri", "Solar", "Wind", "Fossil", "Gas", "Others"];

    private static CaseStudyField Lower(string key, string kind = "count") => new(key, "lower", kind);
    private static CaseStudyField Higher(string key, string kind = "count") => new(key, "higher", kind);

    /// <summary>The figures of ConsultancyBasicInformation by section, as the milestone page's Basic Information tab groups them.</summary>
    public static readonly IReadOnlyList<CaseStudyGroupDef> Catalogue =
    [
        new("safety", [Lower("NumOfAccedents"), Lower("NumOfNearMisses"), Lower("ManHoursLast", "hours"), Lower("LosttimeInjuryfreqRate", "value")], [Bars, TableOnly], null),
        new("delivery", [Higher("NumOfDeliveriesOntimeFull")], [Gauge, Bars, TableOnly], null),
        new("maintenance", [Lower("MeanTimeToRepair", "hours"), Higher("MeanTimeBetweenFailure", "hours")], [Bars, TableOnly], null),
        new("energy", [new(EnergyMix, null, "pct"), Higher("SolarTotConsumpPer", "pct"), Lower("TotalCost", "money")], [Share, Bars, TableOnly], "EnergyMgmtMeasuresTaken"),
        new("environment",
            [Lower("Cox", "value"), Lower("Nox", "value"), Lower("Sox", "value"), Lower("SuspPertiMaterial", "value"), Lower("TotSuspenSolid", "value"),
             Lower("BioChemOxyDemand", "value"), Lower("SolidWaste", "value"), Lower("PlasticWaste", "value"), Lower("Ewaste", "value"),
             Lower("hazardWaste", "value"), Lower("NoiseLevel", "value")], [Bars, TableOnly], "EnviMgmtMeasuresTaken"),
        new("hr", [Higher("EmpEngagedInActivities", "pct"), Higher("NumOfSuggestions")], [Bars, TableOnly], "HrmMeasuresTaken"),
        new("quality",
            [Lower("Defects", "pct"), Lower("ReWork", "pct"), Lower("CustRejections", "pct"), Lower("NumOfCustComplaints"),
             Higher("NumOfComplaintsResolved", "pct"), Higher("CustSatisLevel", "pct"), Lower("CostOfPoorQuality", "money")], [Bars, TableOnly], null),
        new("resources",
            [Lower("Water", "value"), Lower("Minarals", "value"), Lower("Wood", "value"), new("NrmOthers", null, "value"), Higher("WaterRecycling", "value"),
             Higher("Waterreuse", "value"), Higher("RainWaterHarvest", "value"), Higher("NumofTreesPlanted")], [Bars, TableOnly], "NrmMeasuresTaken"),
        new("finance", [Higher("TurnOver", "money"), Higher("GrossProfit", "money")], [Bars, TableOnly], null),
    ];

    /// <summary>The standard settings (the approved design's ticks).</summary>
    public static readonly CaseStudyOptions Defaults = new(
        Results: true, Photos: true, Owner: true,
        Groups:
        [
            new("safety", ["NumOfAccedents", "NumOfNearMisses", "LosttimeInjuryfreqRate"], Bars, "NumOfAccedents"),
            new("delivery", ["NumOfDeliveriesOntimeFull"], Gauge, "NumOfDeliveriesOntimeFull"),
            new("maintenance", ["MeanTimeToRepair", "MeanTimeBetweenFailure"], Bars, null),
            new("energy", [EnergyMix, "SolarTotConsumpPer", "TotalCost"], Share, "SolarTotConsumpPer"),
            new("environment", ["SolidWaste"], TableOnly, null),
            new("hr", [], TableOnly, null),
            new("quality", ["Defects", "ReWork", "CustRejections", "NumOfCustComplaints", "CostOfPoorQuality"], Bars, "Defects"),
            new("resources", ["Water"], TableOnly, null),
            new("finance", ["TurnOver", "GrossProfit"], Bars, "TurnOver"),
        ],
        EvidencePhotos: true, PhotosPerSection: 1,
        Unit: true, Co: true, Admin: true, Email: true);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<CaseStudyOptions> LoadAsync(IMainSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));

    public static async Task<CaseStudyOptions> LoadAsync(IPortalSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));

    /// <summary>The saved JSON as settings (unknown groups and figures dropped, missing groups as in <see cref="Defaults"/>), or the defaults.</summary>
    public static CaseStudyOptions Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Defaults;
        try
        {
            return JsonSerializer.Deserialize<CaseStudyOptions>(text, Json) is { } o ? Normalise(o) : Defaults;
        }
        catch (JsonException)
        {
            return Defaults;
        }
    }

    public static string Serialize(CaseStudyOptions options) => JsonSerializer.Serialize(Normalise(options), Json);

    public static Task SaveAsync(IPortalSettings settings, CaseStudyOptions options, string userId, CancellationToken ct) =>
        settings.SetAsync(Key, Serialize(options), userId, ct);

    /// <summary>
    /// Every group of the catalogue once, in its order: the figures it knows (in its order), a chart it may be drawn as, a headline that is
    /// one of its ticked figures; the photos per section as a known number.
    /// </summary>
    public static CaseStudyOptions Normalise(CaseStudyOptions o)
    {
        var given = (o.Groups ?? []).Where(g => g?.Key is not null)
            .GroupBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var groups = Catalogue.Select(def =>
        {
            var g = given.GetValueOrDefault(def.Key) ?? Defaults.Groups.First(d => d.Key == def.Key);
            var ticked = new HashSet<string>(g.Fields ?? [], StringComparer.OrdinalIgnoreCase);
            var fields = def.Fields.Select(f => f.Key).Where(ticked.Contains).ToList();
            var chart = def.Charts.FirstOrDefault(c => string.Equals(c, g.Chart, StringComparison.OrdinalIgnoreCase)) ?? def.Charts[0];
            var headline = fields.FirstOrDefault(f => string.Equals(f, g.Headline, StringComparison.OrdinalIgnoreCase) && f != EnergyMix);
            return new CaseStudyGroup(def.Key, fields, chart, headline);
        }).ToList();
        return o with
        {
            Groups = groups,
            PhotosPerSection = o.PhotosPerSection is 0 or 1 or 2 ? o.PhotosPerSection : 1,
            Email = o.Email && o.Unit,
            Savings = o.Savings is { } s
                ? s with { Hidden = (s.Hidden ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() }
                : CaseStudySavings.Standard,
        };
    }

    /// <summary>The first problem of settings the Admin saves, or null.</summary>
    public static string? Problem(CaseStudyOptions? o)
    {
        if (o is null) return "Please send the settings.";
        if (!(o.Results || o.Photos || o.Owner || (o.Savings ?? CaseStudySavings.Standard).Show)) return "Switch on at least one section.";
        foreach (var g in o.Groups ?? [])
        {
            if (g is null || Catalogue.FirstOrDefault(d => string.Equals(d.Key, g.Key, StringComparison.OrdinalIgnoreCase)) is not { } def)
                return "Unknown group of figures.";
            if ((g.Fields ?? []).Any(f => def.Fields.All(x => !string.Equals(x.Key, f, StringComparison.OrdinalIgnoreCase)))) return "Unknown figure.";
            if (!def.Charts.Contains(g.Chart ?? "", StringComparer.OrdinalIgnoreCase)) return "That chart cannot be used for this group.";
            if (g.Headline is { Length: > 0 } h && !(g.Fields ?? []).Contains(h, StringComparer.OrdinalIgnoreCase)) return "A headline tile must be one of the group's ticked figures.";
            if (g.Headline == EnergyMix) return "The energy mix cannot be a headline tile.";
        }
        if ((o.Groups ?? []).Count(g => !string.IsNullOrEmpty(g?.Headline)) > MaxHeadlines) return $"At most {MaxHeadlines} headline tiles.";
        if (o.PhotosPerSection is not (0 or 1 or 2)) return "Photos per section: 1, 2 or all.";
        if (Serialize(o).Length > MaxStored) return "The settings are too long to save.";
        return null;
    }

    /// <summary>The group of a figure, or null.</summary>
    public static CaseStudyGroupDef? GroupOf(string field) => Catalogue.FirstOrDefault(g => g.Fields.Any(f => f.Key == field));

    /// <summary>A figure of the catalogue, or null.</summary>
    public static CaseStudyField? Field(string key) => Catalogue.SelectMany(g => g.Fields).FirstOrDefault(f => f.Key == key);
}
