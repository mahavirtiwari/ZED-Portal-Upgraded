using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Portal.Features.PublicWebsite;

/// <param name="Needs">The detail it is part of: hidden together with it.</param>
public sealed record PublicIncentiveDetail(string Key, string? Needs = null, bool ShownAtFirst = true);

/// <summary>
/// 2027-01-02 (rule 101): what the public page of the incentives given shows, one switch for each detail. Kept in dbo.V4Settings of the main
/// portal (<see cref="Key"/>). The page is off until the Admin switches it on; the gender and the numbers of a unit are hidden at first.
/// A hidden detail is never sent out.
/// </summary>
/// <param name="Changed">Only what differs from the start: detail → shown.</param>
public sealed record PublicIncentiveSettings(bool On, IReadOnlyDictionary<string, bool> Changed)
{
    public const string Key = "PublicIncentives.Settings";

    public const string State = "state", District = "district", Size = "size", Gender = "gender", Udyam = "udyam";
    public const string Level = "level", Totals = "tot", Service = "service", Date = "date", Amount = "amount", Application = "app", Approval = "appr", Certificate = "cert";
    public const string ByUdyam = "byU", ByCertificate = "byC";

    public static readonly IReadOnlyList<PublicIncentiveDetail> Details =
    [
        new(State), new(District, State), new(Size), new(Gender, ShownAtFirst: false), new(Udyam, ShownAtFirst: false),
        new(Level), new(Totals), new(Service), new(Date), new(Amount), new(Application, ShownAtFirst: false), new(Approval, ShownAtFirst: false), new(Certificate, ShownAtFirst: false),
        new(ByUdyam), new(ByCertificate),
        new(PublicIncentive.Fa), new(PublicIncentive.Tu), new(PublicIncentive.Scheme), new(PublicIncentive.Reported),
    ];

    public static readonly PublicIncentiveSettings Default = new(false, new Dictionary<string, bool>());

    private static readonly IReadOnlyDictionary<string, PublicIncentiveDetail> ByKey = Details.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public static PublicIncentiveDetail? Find(string? key) => key is not null && ByKey.TryGetValue(key, out var d) ? d : null;

    /// <summary>The Admin's own switch of a detail.</summary>
    public bool Switch(PublicIncentiveDetail d) => Changed.TryGetValue(d.Key, out var on) ? on : d.ShownAtFirst;

    /// <summary>The detail goes out: its switch is on, and that of the detail it is part of.</summary>
    public bool Shows(string key) => Find(key) is { } d && Switch(d) && (d.Needs is null || Shows(d.Needs));

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<PublicIncentiveSettings> ReadAsync(IPortalSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));

    /// <summary>An empty or unreadable value is the default: the page is closed.</summary>
    public static PublicIncentiveSettings Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Default;
        try
        {
            var s = JsonSerializer.Deserialize<PublicIncentiveSettings>(value, Json);
            return s is null ? Default : s with { Changed = s.Changed ?? Default.Changed };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);
}
