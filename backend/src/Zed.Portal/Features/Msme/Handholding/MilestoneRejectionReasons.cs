using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>A reason a unit ticks when it rejects a handholding milestone.</summary>
public sealed record MilestoneRejectionReason(string Id, string Text, bool Active = true);

/// <summary>
/// Admin → Masters → Milestone rejection reasons (2026-12-16, the user: "Please provide multiple checkbox for the rejection regions.
/// The rejection region can be configured in admin login."): the reasons a unit ticks (one or more, with a remark) when it rejects
/// a handholding milestone of Silver, Gold or ZED-X (<see cref="HandholdingRejection"/>). The Admin adds, edits, switches off and
/// orders them; the list is JSON in main's dbo.V4Settings (as the agency rejection reasons), the standard ones (<see cref="Defaults"/>)
/// while none is saved. A rejection keeps the wording it was made with (MsmeCertifications.ApplicantRejectReasons, 0192).
/// </summary>
public static partial class MilestoneRejectionReasons
{
    public const string Key = "Handholding.MilestoneRejectionReasons";

    public const int MaxReasons = 20;
    public const int MaxText = 150;
    /// <summary>The saved list's JSON at most (main dbo.V4Settings.SettingValue nvarchar(2000), migration 0051).</summary>
    public const int MaxStored = 2000;
    /// <summary>MsmeCertifications.ApplicantRejectRemarks (migration 0192).</summary>
    public const int MaxRemarks = 1000;
    /// <summary>MsmeCertifications.ApplicantRejectReasons nvarchar(2000) and ApplicantRejectReasonIds varchar(400) (0192).</summary>
    public const int MaxStoredTexts = 2000, MaxStoredIds = 400;

    public static readonly IReadOnlyList<MilestoneRejectionReason> Defaults =
    [
        new("activities-not-done", "Activities in the plan were not carried out"),
        new("report-incorrect", "Report does not reflect the work done at the unit"),
        new("visit-not-done", "Consultant did not visit the unit as planned"),
        new("evidence-missing", "Evidence / photographs are missing or wrong"),
        new("other", "Other"),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<IReadOnlyList<MilestoneRejectionReason>> LoadAsync(IPortalSettings settings, CancellationToken ct) =>
        Parse(await settings.GetAsync(Key, ct));

    /// <summary>A saved list's JSON as reasons, or the standard ones (none saved, or not readable).</summary>
    public static IReadOnlyList<MilestoneRejectionReason> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Defaults;
        try
        {
            var list = JsonSerializer.Deserialize<List<MilestoneRejectionReason>>(text, Json);
            return list is { Count: > 0 } ? list.Select(Clean).ToList() : Defaults;
        }
        catch (JsonException)
        {
            return Defaults;
        }
    }

    public static Task SaveAsync(IPortalSettings settings, IReadOnlyList<MilestoneRejectionReason> reasons, string userId, CancellationToken ct) =>
        settings.SetAsync(Key, Serialize(reasons), userId, ct);

    private static string Serialize(IReadOnlyList<MilestoneRejectionReason> reasons) => JsonSerializer.Serialize(reasons.Select(Clean), Json);

    /// <summary>The active reasons with the given keys, in the list's order; null when a key is unknown, switched off or repeated.</summary>
    public static IReadOnlyList<MilestoneRejectionReason>? Pick(IReadOnlyList<MilestoneRejectionReason> reasons, IReadOnlyList<string>? ids)
    {
        if (ids is null || ids.Count == 0 || ids.Count > MaxReasons) return null;
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            if (string.IsNullOrWhiteSpace(id) || !wanted.Add(id.Trim())) return null;
        var picked = reasons.Where(r => r.Active && wanted.Contains(r.Id)).ToList();
        return picked.Count == wanted.Count ? picked : null;
    }

    /// <summary>The first problem of a list the Admin saves, or null.</summary>
    public static string? Problem(IReadOnlyList<MilestoneRejectionReason>? reasons)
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
            if (text.Any(char.IsControl)) return $"\"{text}\": the wording cannot contain line breaks or control characters.";
            if (text.Contains(';')) return $"\"{text}\": the wording cannot contain a semicolon.";
            if (!texts.Add(text)) return $"\"{text}\" is listed twice.";
            if (string.IsNullOrWhiteSpace(r.Id) || !IdPattern().IsMatch(r.Id) || !ids.Add(r.Id)) return $"\"{text}\": invalid reason key.";
        }
        if (Serialize(reasons).Length > MaxStored) return "The reasons are too long to save together. Please shorten or remove some.";
        return null;
    }

    /// <summary>The remark as stored (trimmed), or an error: required, at most <see cref="MaxRemarks"/> characters.</summary>
    public static bool TryRemarks(string? value, out string remarks, out string? error)
    {
        remarks = value?.Trim() ?? "";
        error = null;
        if (remarks.Length == 0) error = "Please enter your remark.";
        else if (remarks.Length > MaxRemarks) error = $"The remark can be at most {MaxRemarks} characters.";
        else if (remarks.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t')) error = "Please enter a valid remark.";
        return error is null;
    }

    private static MilestoneRejectionReason Clean(MilestoneRejectionReason r) => r with { Id = r.Id?.Trim() ?? "", Text = r.Text?.Trim() ?? "" };

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,39}$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
