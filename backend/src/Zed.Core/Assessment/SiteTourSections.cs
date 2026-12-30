using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Forms;

namespace Zed.Core.Assessment;

/// <summary>
/// One site tour section of the site assessor app (new in V4): the photos of the tour are filed under it, and the unit's
/// tour needs at least <see cref="Min"/> and at most <see cref="Max"/> of its photos. <see cref="Levels"/> and
/// <see cref="NicSectors"/> limit it to units of those certification levels and NIC 2-digit sectors; empty = all.
/// </summary>
public sealed record SiteTourSection(string Id, string Title, string? Hint, int Min, int Max, IReadOnlyList<string> Levels,
    IReadOnlyList<string> NicSectors, bool Active = true)
{
    /// <summary>Whether the section is asked of the unit (as App Forms' fields: an unknown sector does not exclude).</summary>
    public bool AppliesTo(AppFormUnit unit) =>
        Active
        && (Levels.Count == 0 || Levels.Contains(unit.Level, StringComparer.OrdinalIgnoreCase))
        && (NicSectors.Count == 0 || unit.NicSector is null || NicSectors.Contains(unit.NicSector, StringComparer.Ordinal));
}

/// <summary>
/// Admin → Site Tour Sections: the sections of the site tour, their photo limits and the levels / NIC sectors they are asked
/// of, per system in dbo.V4Settings (key <see cref="Key"/>, JSON; migration 0011). Without a saved value the ten sections of
/// the redesigned app (manufacturing flow, inward to outward). The mobile API answers the unit's sections with the photos
/// already uploaded, refuses a site tour photo beyond a section's maximum and the closing meeting before every section has
/// its minimum. A photo's section is kept in its name (SaPhotos.Name, shown on the web): "3. Utilities - DG set".
/// </summary>
public static partial class SiteTourSections
{
    public const string Key = "SiteTour.Sections";

    public const int MaxSections = 30;
    public const int MaxTitle = 100;
    public const int MaxHint = 200;
    public const int MaxPhotos = 50;

    /// <summary>SaPhotos.Name is varchar(200).</summary>
    public const int MaxName = 200;

    public static readonly IReadOnlyList<SiteTourSection> Defaults =
    [
        new("entrance", "Unit Entrance & Signage", "Gate, unit name board, premises", 1, 2, [], []),
        new("inward", "Raw Material Inward & Store", "Receipt, GRN area, RM racks", 2, 3, [], []),
        new("production", "Production / Machine Shop", "Process lines, machines, operators", 3, 5, [], []),
        new("inprocess", "In-process Inspection", "Gauges, check points, control charts", 2, 3, [], []),
        new("assembly", "Assembly & Packing", "Assembly bay, packing, labelling", 2, 3, [], []),
        new("fgstore", "Finished Goods Store", "FG racks, identification, FIFO", 2, 3, [], []),
        new("dispatch", "Dispatch / Outward", "Loading bay, dispatch register", 1, 2, [], []),
        new("utilities", "Utilities", "Power, compressor, boiler, DG set", 2, 3, [], []),
        new("safety", "Safety & Fire", "PPE, extinguishers, assembly point", 2, 3, [], []),
        new("environment", "Environment & Housekeeping", "Scrap yard, effluent, waste, 5S", 2, 3, [], []),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The saved sections in their order, or <see cref="Defaults"/> (also when the saved text cannot be read).</summary>
    public static async Task<IReadOnlyList<SiteTourSection>> LoadAsync(IPortalSettings settings, CancellationToken ct) =>
        Parse(await settings.GetAsync(Key, ct));

    /// <summary>The sections of a saved text (the setting, or a case's copy); <see cref="Defaults"/> when empty or unreadable.</summary>
    public static IReadOnlyList<SiteTourSection> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Defaults;
        try
        {
            var list = JsonSerializer.Deserialize<List<SiteTourSection>>(text, Json);
            return list is { Count: > 0 } ? list.Select(Clean).ToList() : Defaults;
        }
        catch (JsonException)
        {
            return Defaults;
        }
    }

    /// <summary>
    /// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid. It
    /// will be applicable to the new ones"): the Admin's sections as they were when the case was paid, copied from this setting
    /// into the case's record (MsmeCertifications.PaidSiteTour; '[]' = the standard sections). The newest record of the unit's
    /// level (a surveillance round's, a handholding case's). NULL (no copy: a case paid before its copy could be made) = the
    /// setting now.
    /// </summary>
    public const string PaidSql =
        "SELECT TOP 1 PaidSiteTour FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    /// <summary>Every section the Admin had when the case was paid (<see cref="PaidSql"/>), else the setting now (<see cref="LoadAsync"/>).</summary>
    public static async Task<IReadOnlyList<SiteTourSection>> CaseAsync(IPortalSettings settings, ISqlExecutor db, string zedId, string certificationType,
        CancellationToken ct)
    {
        string? paid = null;
        try
        {
            paid = (await db.QuerySqlAsync<string?>(PaidSql, new
            {
                ZedId = new Dapper.DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
                Certification = new Dapper.DbString { Value = certificationType.Trim(), IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault();
        }
        catch (System.Data.Common.DbException)
        {
            // Before migration 0253: the setting now.
        }
        return paid is null ? await LoadAsync(settings, ct) : Parse(paid);
    }

    public static Task SaveAsync(IPortalSettings settings, IReadOnlyList<SiteTourSection> sections, string userId, CancellationToken ct) =>
        settings.SetAsync(Key, JsonSerializer.Serialize(sections.Select(Clean), Json), userId, ct);

    /// <summary>
    /// The sections asked of the unit, in order. 2026-12-18 (the user): none (no active section ticked for its level or NIC
    /// sector) = the unit has no site tour: the apps offer none, SA/SubmitSiteTour refuses one and the closing meeting needs none.
    /// </summary>
    public static IReadOnlyList<SiteTourSection> For(IReadOnlyList<SiteTourSection> all, AppFormUnit unit) => all.Where(s => s.AppliesTo(unit)).ToList();

    /// <summary>The first problem of a list the Admin saves, or null.</summary>
    public static string? Problem(IReadOnlyList<SiteTourSection>? sections)
    {
        if (sections is null || sections.Count == 0) return "Add at least one section.";
        if (sections.Count > MaxSections) return $"At most {MaxSections} sections.";
        // 2026-12-30 (rule 62): every section may be switched off: then no unit has a site tour and the closing meeting needs none.
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections)
        {
            var title = s.Title?.Trim() ?? "";
            if (title.Length == 0) return "Every section needs a name.";
            if (title.Length > MaxTitle) return $"A section name can have at most {MaxTitle} characters.";
            if (title.Contains(" - ", StringComparison.Ordinal) || char.IsAsciiDigit(title[0]))
                return $"\"{title}\": a section name cannot start with a number or contain \" - \".";
            if (!titles.Add(title)) return $"\"{title}\" is used twice.";
            if (string.IsNullOrWhiteSpace(s.Id) || !IdPattern().IsMatch(s.Id) || !ids.Add(s.Id)) return $"\"{title}\": invalid section key.";
            if (s.Hint?.Trim().Length > MaxHint) return $"\"{title}\": what to capture can have at most {MaxHint} characters.";
            if (s.Min < 0 || s.Max < 1 || s.Max > MaxPhotos) return $"\"{title}\": the maximum must be 1 to {MaxPhotos} photos and the minimum 0 or more.";
            if (s.Min > s.Max) return $"\"{title}\": the minimum cannot be more than the maximum.";
        }
        return null;
    }

    /// <summary>"3. Production / Machine Shop": the section's number in the unit's list and its name.</summary>
    public static string Label(IReadOnlyList<SiteTourSection> unitSections, SiteTourSection section) =>
        $"{IndexOf(unitSections, section) + 1}. {section.Title}";

    /// <summary>A photo's section as the app sends it: the key, the name (any case) or the number in the unit's list.</summary>
    public static SiteTourSection? Find(IReadOnlyList<SiteTourSection> unitSections, string? section)
    {
        var s = section?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (int.TryParse(s, out var n)) return n >= 1 && n <= unitSections.Count ? unitSections[n - 1] : null;
        return unitSections.FirstOrDefault(x => string.Equals(x.Id, s, StringComparison.OrdinalIgnoreCase))
            ?? unitSections.FirstOrDefault(x => string.Equals(x.Title, s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The name stored: the label, then the assessor's remark, cut to <see cref="MaxName"/> characters.</summary>
    public static string Name(string label, string? comment)
    {
        var name = string.IsNullOrWhiteSpace(comment) ? label : label + " - " + comment.Trim();
        return name.Length <= MaxName ? name : name[..MaxName];
    }

    /// <summary>
    /// The section a stored photo name belongs to ("3. Utilities - DG set" → Utilities), by its name whatever its number
    /// (the Admin may have reordered the sections since); null for a photo without a section.
    /// </summary>
    public static SiteTourSection? SectionOfName(IReadOnlyList<SiteTourSection> unitSections, string? name)
    {
        var m = NamePattern().Match(name ?? "");
        if (!m.Success) return null;
        var rest = m.Groups[1].Value;
        return unitSections
            .Where(s => rest.StartsWith(s.Title, StringComparison.OrdinalIgnoreCase)
                        && (rest.Length == s.Title.Length || rest[s.Title.Length..].StartsWith(" - ", StringComparison.Ordinal)))
            .OrderByDescending(s => s.Title.Length)
            .FirstOrDefault();
    }

    /// <summary>A section of the unit's site tour on the staff pages: its number in the unit's list, its limits and its photos' ids.</summary>
    public sealed record Group(string Id, int Number, string Title, int Min, int Max, IReadOnlyList<long> PhotoIds);

    /// <summary>
    /// The sections asked of the unit (Admin → Site Tour Sections, by level and NIC sector), in order: those the Admin had when
    /// the case was paid (<see cref="CaseAsync"/>, 2026-12-19).
    /// </summary>
    public static async Task<IReadOnlyList<SiteTourSection>> UnitAsync(IPortalSettings settings, ISqlExecutor db, string zedId, string certificationType,
        CancellationToken ct) =>
        For(await CaseAsync(settings, db, zedId, certificationType, ct), await AppFormUnit.ForAsync(db, zedId, certificationType, ct));

    /// <summary>
    /// 2026-11-30 (the owner): the staff pages' site tour by section, in the unit's order, each with the photos the app filed
    /// under it (by name, <see cref="SectionOfName"/>, whatever their number). A photo of no section is in none.
    /// </summary>
    public static IReadOnlyList<Group> Groups(IReadOnlyList<SiteTourSection> unitSections, IEnumerable<(long Id, string? Name)> photos)
    {
        var bySection = photos
            .Select(p => (p.Id, Section: SectionOfName(unitSections, p.Name)))
            .Where(p => p.Section is not null)
            .GroupBy(p => p.Section!.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Id).Distinct().ToList(), StringComparer.OrdinalIgnoreCase);
        return unitSections.Select((s, i) => new Group(s.Id, i + 1, s.Title, s.Min, s.Max, bySection.TryGetValue(s.Id, out var ids) ? ids : [])).ToList();
    }

    /// <summary>The unit's site tour photos per section id (distinct photos).</summary>
    public static Dictionary<string, int> Count(IReadOnlyList<SiteTourSection> unitSections, IEnumerable<(string? PhotoId, string? Name)> photos)
    {
        var counts = unitSections.ToDictionary(s => s.Id, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var p in photos.DistinctBy(p => p.PhotoId ?? Guid.NewGuid().ToString()))
            if (SectionOfName(unitSections, p.Name) is { } s) counts[s.Id]++;
        return counts;
    }

    /// <summary>The unit's site tour photos stored so far (SaPhotos, PhotoType SiteTour).</summary>
    public const string PhotosSql =
        "SELECT PhotoId, Name FROM dbo.SaPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'SiteTour';";

    public sealed record PhotoRow(string? PhotoId, string? Name);

    public static async Task<IReadOnlyList<PhotoRow>> PhotosAsync(ISqlExecutor db, string zedId, string certificationType, CancellationToken ct) =>
        await db.QuerySqlAsync<PhotoRow>(PhotosSql, new
        {
            ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 },
            Certification = new Dapper.DbString { Value = certificationType, IsAnsi = true, Length = 50 },
        }, ct);

    /// <summary>The first section short of its minimum, as the text the app shows; null when every section has its photos.</summary>
    public static string? Shortfall(IReadOnlyList<SiteTourSection> unitSections, IReadOnlyDictionary<string, int> counts)
    {
        foreach (var s in unitSections)
            if (counts.GetValueOrDefault(s.Id) < s.Min)
                return $"Site Tour: \"{s.Title}\" needs at least {s.Min} photo{(s.Min == 1 ? "" : "s")} ({counts.GetValueOrDefault(s.Id)} uploaded). Please capture and sync them before the closing meeting.";
        return null;
    }

    /// <summary>
    /// 2026-11-28: the photos per section once a site tour is submitted: those stored (the team's) that are not among the
    /// submitted ones, then every submitted photo under its section (the whole tour the phone submits, whichever chunk
    /// carries its image). Photos without a known section count nowhere.
    /// </summary>
    public static Dictionary<string, int> CountSubmitted(IReadOnlyList<SiteTourSection> unitSections, IEnumerable<PhotoRow> stored,
        IReadOnlyCollection<(string? PhotoId, string? Section)> submitted)
    {
        var ids = submitted.Select(p => p.PhotoId).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        var counts = Count(unitSections, stored.Where(r => !ids.Contains(r.PhotoId ?? "")).Select(r => (r.PhotoId, r.Name)));
        foreach (var p in submitted.DistinctBy(p => string.IsNullOrEmpty(p.PhotoId) ? Guid.NewGuid().ToString() : p.PhotoId))
            if (Find(unitSections, p.Section) is { } section) counts[section.Id]++;
        return counts;
    }

    /// <summary>Every section short of its minimum, in the unit's order.</summary>
    public static IReadOnlyList<SiteTourSection> Missing(IReadOnlyList<SiteTourSection> unitSections, IReadOnlyDictionary<string, int> counts) =>
        unitSections.Where(s => counts.GetValueOrDefault(s.Id) < s.Min).ToList();

    /// <summary>
    /// 2026-11-28: the refusal of a site tour submitted before every section has its minimum of photos, naming each section
    /// that is short ("Utilities" (1 of 2 photos)); null when none is.
    /// </summary>
    public static string? SubmitShortfall(IReadOnlyList<SiteTourSection> unitSections, IReadOnlyDictionary<string, int> counts)
    {
        var missing = Missing(unitSections, counts);
        if (missing.Count == 0) return null;
        var list = string.Join(", ", missing.Select(s => $"\"{s.Title}\" ({counts.GetValueOrDefault(s.Id)} of {s.Min} photo{(s.Min == 1 ? "" : "s")})"));
        return $"Site Tour cannot be submitted yet: every section needs its photos. Please capture: {list}.";
    }

    private static int IndexOf(IReadOnlyList<SiteTourSection> list, SiteTourSection s)
    {
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Id, s.Id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static SiteTourSection Clean(SiteTourSection s) => s with
    {
        Id = s.Id?.Trim() ?? "",
        Title = s.Title?.Trim() ?? "",
        Hint = string.IsNullOrWhiteSpace(s.Hint) ? null : s.Hint.Trim(),
        Levels = (s.Levels ?? []).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        NicSectors = (s.NicSectors ?? []).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
    };

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,39}$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\d+\.\s+(.+)$", RegexOptions.Singleline)]
    private static partial Regex NamePattern();
}
