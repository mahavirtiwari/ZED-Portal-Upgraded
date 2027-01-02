using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Portal.Features.PublicWebsite;

/// <param name="Needs">The detail it is part of: hidden together with it.</param>
public sealed record CertifiedListDetail(string Key, string? Needs = null, bool ShownAtFirst = true);

/// <summary>
/// 2027-01-02 (rule 107, the user: "Please keep option in admin. If in future I want to hide any information, I can hide it easily"):
/// what the public list of certified units shows, one switch for each detail. Kept in dbo.V4Settings of the main portal (<see cref="Key"/>).
/// The page is off until the Admin switches it on; every detail is shown from the start, only the expired certificates are not listed.
/// A hidden detail is never sent out.
/// </summary>
/// <param name="Changed">Only what differs from the start: detail → shown.</param>
public sealed record CertifiedListSettings(bool On, IReadOnlyDictionary<string, bool> Changed)
{
    public const string Key = "CertifiedList.Settings";

    public const string State = "state", District = "district", Address = "address", Size = "size", Sector = "sector", From = "from", To = "to";
    public const string Products = "prod", Pictures = "pic", Exported = "exp", India = "dom", Abroad = "intl", Capacity = "cap", Used = "use";
    public const string Energy = "energy", Raw = "raw", Outside = "out", Visit = "visit";
    public const string Own = "own", Suspended = "sus", Withdrawn = "wd", Reason = "why", Expired = "all";

    public static readonly IReadOnlyList<CertifiedListDetail> Details =
    [
        new(State), new(District, State), new(Address, District), new(Size), new(Sector), new(From), new(To),
        new(Products), new(Pictures, Products), new(Exported, Products), new(India, Products), new(Abroad, Products), new(Capacity, Products), new(Used, Products),
        new(Energy), new(Raw), new(Outside), new(Visit),
        new(Own, Products), new(Suspended), new(Withdrawn), new(Reason), new(Expired, ShownAtFirst: false),
    ];

    public static readonly CertifiedListSettings Default = new(false, new Dictionary<string, bool>());

    private static readonly IReadOnlyDictionary<string, CertifiedListDetail> ByKey = Details.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static CertifiedListDetail? Find(string? key) => key is not null && ByKey.TryGetValue(key, out var d) ? d : null;

    /// <summary>The Admin's own switch of a detail.</summary>
    public bool Switch(CertifiedListDetail d) => Changed.TryGetValue(d.Key, out var on) ? on : d.ShownAtFirst;

    /// <summary>The detail goes out: its switch is on, and that of the detail it is part of.</summary>
    public bool Shows(string key) => Find(key) is { } d && Switch(d) && (d.Needs is null || Shows(d.Needs));

    /// <summary>The certificates that are listed.</summary>
    public IReadOnlyList<string> Statuses =>
        [.. new[] { ("Active", true), ("Suspended", Shows(Suspended)), ("Withdrawn", Shows(Withdrawn)), ("Expired", Shows(Expired)) }.Where(s => s.Item2).Select(s => s.Item1)];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<CertifiedListSettings> ReadAsync(IPortalSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));

    /// <summary>An empty or unreadable value is the default: the page is closed.</summary>
    public static CertifiedListSettings Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Default;
        try
        {
            var s = JsonSerializer.Deserialize<CertifiedListSettings>(value, Json);
            return s is null ? Default : s with { Changed = s.Changed ?? Default.Changed };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);
}
