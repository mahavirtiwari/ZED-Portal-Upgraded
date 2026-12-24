using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>A reason an agency picks when it rejects a unit allotted to it, and what then happens to the unit.</summary>
/// <param name="Action"><see cref="RejectionReasons.Auto"/>: the unit goes to another agency by round robin
/// (<see cref="AgencyRejections"/>); <see cref="RejectionReasons.MasterAdmin"/>: it waits on the Master Admin's Allot list.</param>
/// <param name="RemarksRequired">2026-12-10: the remarks must be typed with this reason (e.g. "Other"); the Admin ticks it.</param>
/// <param name="NotAgainstAgency">2026-12-15 (the user approved the rating changes): the Admin switched "Counts against the agency"
/// off for this reason, so a rejection for it does not lower the agency's rating. Stored only when true (the list is kept short).</param>
public sealed record RejectionReason(string Id, string Text, string Action, bool Active = true, bool RemarksRequired = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NotAgainstAgency = false)
{
    public bool AutoReallot => Action == RejectionReasons.Auto;

    [JsonIgnore]
    public bool CountsAgainstAgency => !NotAgainstAgency;
}

/// <summary>
/// Admin → Rejection Reasons (2026-11-19, approved): the reasons an assessment agency picks (drop-down, with optional remarks)
/// when it rejects a desktop or site allotment, on main and Surveillance, each saying whether the unit is re-allotted
/// automatically or allotted by the Master Admin. Per system in the system's own dbo.V4Settings (JSON, migration 0011), managed
/// from the main portal through the portal switch, as the observation reasons. Without a saved list: <see cref="Defaults"/>.
/// A rejection keeps the reason's wording it was made with (MsmeCertifications.ReasonForRejection, RejectionReasonId).
/// </summary>
public static partial class RejectionReasons
{
    public const string Key = "Allotment.RejectionReasons";
    public const string Auto = "Auto";
    public const string MasterAdmin = "MasterAdmin";
    public static readonly IReadOnlyList<string> Actions = [Auto, MasterAdmin];

    public const int MaxReasons = 40;
    public const int MaxText = 150;
    /// <summary>The saved list's JSON at most (dbo.V4Settings.SettingValue: nvarchar(2000) on main, 0051; nvarchar(max) elsewhere, 0158).</summary>
    public const int MaxStored = 2000;
    /// <summary>MsmeCertifications.RejectionRemarks (migration 0103).</summary>
    public const int MaxRemarks = 1000;

    public static readonly IReadOnlyList<RejectionReason> Defaults =
    [
        new("conflict", "Conflict of interest with the unit", Auto),
        new("no-assessor", "No assessor available for this location", Auto),
        new("sector", "Unit's sector outside our expertise", Auto),
        new("workload", "Workload: cannot take more units now", Auto),
        new("unit-details", "Unit details incorrect / not reachable", MasterAdmin),
        new("other", "Other", MasterAdmin),
    ];

    /// <summary>
    /// 2026-12-10 (the user: "make it similar to assessment rejection by assessment agency"): the standard reasons of a Consultant
    /// Organisation rejecting a handholding milestone (Consultancy, while the Admin has not saved a list). Location mismatch waits
    /// on the Master Admin (as the rejections made before); "Other" needs the remarks.
    /// </summary>
    public static readonly IReadOnlyList<RejectionReason> ConsultancyDefaults =
    [
        new("location-mismatch", "Location mismatch", MasterAdmin),
        new("outside-scope", "Unit outside our states / sectors", Auto),
        new("capacity-full", "Capacity full: cannot take more units now", Auto),
        new("conflict", "Conflict of interest with the unit", Auto),
        new("not-reachable", "Unit not reachable", MasterAdmin),
        new("other", "Other", MasterAdmin, RemarksRequired: true),
    ];

    /// <summary>The standard reasons of a system: <see cref="ConsultancyDefaults"/> for Consultancy, else <see cref="Defaults"/>.</summary>
    public static IReadOnlyList<RejectionReason> DefaultsFor(PortalSystem system) =>
        system == PortalSystem.Consultancy ? ConsultancyDefaults : Defaults;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The saved reasons in their order, or the system's defaults (also when the saved text cannot be read).</summary>
    public static async Task<IReadOnlyList<RejectionReason>> LoadAsync(IPortalSettings settings, CancellationToken ct,
        PortalSystem system = PortalSystem.Main, Zed.Core.Maintenance.IMainSettings? main = null)
    {
        return Parse(await SavedAsync(settings, ct, system, main), system);
    }

    /// <summary>
    /// The saved list's JSON: the portal's own, or (2026-12-18, settings review: production's list was saved on main only) on the
    /// Surveillance portal main's while Surveillance has none of its own (the same agencies' rejections). Consultancy keeps its own
    /// list (<see cref="ConsultancyDefaults"/>: a Consultant Organisation's reasons).
    /// </summary>
    public static async Task<string?> SavedAsync(IPortalSettings settings, CancellationToken ct,
        PortalSystem system = PortalSystem.Main, Zed.Core.Maintenance.IMainSettings? main = null)
    {
        var own = await settings.GetAsync(Key, ct);
        if (!string.IsNullOrWhiteSpace(own) || system != PortalSystem.Surveillance || main is null) return own;
        return await main.GetAsync(Key, ct);
    }

    /// <summary>A saved list's JSON as reasons, or the system's defaults (none saved, or not readable).</summary>
    public static IReadOnlyList<RejectionReason> Parse(string? text, PortalSystem system = PortalSystem.Main)
    {
        var defaults = DefaultsFor(system);
        if (string.IsNullOrWhiteSpace(text)) return defaults;
        try
        {
            var list = JsonSerializer.Deserialize<List<RejectionReason>>(text, Json);
            return list is { Count: > 0 } ? list.Select(Clean).ToList() : defaults;
        }
        catch (JsonException)
        {
            return defaults;
        }
    }

    public static Task SaveAsync(IPortalSettings settings, IReadOnlyList<RejectionReason> reasons, string userId, CancellationToken ct) =>
        settings.SetAsync(Key, Serialize(reasons), userId, ct);

    private static string Serialize(IReadOnlyList<RejectionReason> reasons) => JsonSerializer.Serialize(reasons.Select(Clean), Json);

    /// <summary>An active reason by its key.</summary>
    public static RejectionReason? Find(IReadOnlyList<RejectionReason> reasons, string? id)
    {
        var s = id?.Trim();
        return string.IsNullOrEmpty(s) ? null : reasons.FirstOrDefault(r => r.Active && string.Equals(r.Id, s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The first problem of a list the Admin saves, or null.</summary>
    public static string? Problem(IReadOnlyList<RejectionReason>? reasons)
    {
        if (reasons is null || reasons.Count == 0) return "Add at least one reason.";
        if (reasons.Count > MaxReasons) return $"At most {MaxReasons} reasons.";
        if (!reasons.Any(r => r.Active)) return "At least one reason must be in use.";
        var texts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reasons)
        {
            var text = r.Text?.Trim() ?? "";
            if (text.Length == 0) return "Every reason needs its wording.";
            if (text.Length > MaxText) return $"A reason can have at most {MaxText} characters.";
            if (text.Any(c => char.IsControl(c))) return $"\"{text}\": the wording cannot contain line breaks or control characters.";
            if (!texts.Add(text)) return $"\"{text}\" is listed twice.";
            if (string.IsNullOrWhiteSpace(r.Id) || !IdPattern().IsMatch(r.Id) || !ids.Add(r.Id)) return $"\"{text}\": invalid reason key.";
            if (!Actions.Contains(r.Action?.Trim() ?? "", StringComparer.OrdinalIgnoreCase))
                return $"\"{text}\": choose Auto re-allot or Master Admin allots.";
        }
        if (Serialize(reasons).Length > MaxStored) return "The reasons are too long to save together. Please shorten or remove some.";
        return null;
    }

    /// <summary>The value given to the legacy procedures (ReasonForRejection varchar(100)): the reason, then the remarks.</summary>
    public static string LegacyText(RejectionReason reason, string? remarks, int max = 100)
    {
        var text = string.IsNullOrWhiteSpace(remarks) ? reason.Text : $"{reason.Text} – {remarks.Trim()}";
        text = string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    /// <summary>Remarks as stored (trimmed, empty → null), or an error.</summary>
    /// <param name="required">The reason picked needs the remarks (<see cref="RejectionReason.RemarksRequired"/>).</param>
    public static bool TryRemarks(string? value, out string? remarks, out string? error, bool required = false)
    {
        remarks = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        error = null;
        if (remarks is null)
        {
            if (required) error = "Please enter the remarks for this reason.";
            return error is null;
        }
        if (remarks.Length > MaxRemarks) error = $"The remarks can be at most {MaxRemarks} characters.";
        else if (remarks.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t')) error = "Please enter valid remarks.";
        else error = Zed.Core.Data.LegacyText.Problem(remarks, "remarks");
        return error is null;
    }

    private static RejectionReason Clean(RejectionReason r) => r with
    {
        Id = r.Id?.Trim() ?? "",
        Text = r.Text?.Trim() ?? "",
        Action = Actions.FirstOrDefault(a => string.Equals(a, r.Action?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? MasterAdmin,
    };

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,39}$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
