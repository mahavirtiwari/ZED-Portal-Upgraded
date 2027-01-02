using System.Text.Json;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.FinancialDashboard;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 108, the user: "Keep option for enable disable in admin also. If anything I want to disable, I can do that"):
/// what the public counters page shows. Kept in dbo.V4Settings of the main portal as one value (<see cref="Key"/>). The page itself is
/// off until the Admin switches it on; every counter and built-in benefit is shown, and an incentive scheme the Admin defined is hidden
/// (except the stock market one the user asked for) until the Admin shows it.
/// </summary>
/// <param name="On">The page is open to people without login.</param>
/// <param name="Split">The manufacturing and services numbers are shown.</param>
/// <param name="States">The state-wise numbers are shown.</param>
/// <param name="Shown">Only what the Admin chose: counter or benefit key → shown.</param>
public sealed record PublicCounterSettings(bool On, bool Split, bool States, IReadOnlyDictionary<string, bool> Shown)
{
    public const string Key = "PublicCounters.Settings";

    public static readonly PublicCounterSettings Default = new(false, true, true, new Dictionary<string, bool>());

    public bool Shows(CounterDef d) => Shown.TryGetValue(d.Key, out var on) ? on : d.ShownAtFirst;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<PublicCounterSettings> ReadAsync(IPortalSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));

    /// <summary>An empty or unreadable value is the default: nothing is open.</summary>
    public static PublicCounterSettings Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Default;
        try
        {
            var s = JsonSerializer.Deserialize<PublicCounterSettings>(value, Json);
            return s is null ? Default : s with { Shown = new Dictionary<string, bool>(s.Shown ?? Default.Shown, StringComparer.OrdinalIgnoreCase) };
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string Serialize() => JsonSerializer.Serialize(this, Json);
}

/// <param name="Name">The name of an incentive scheme the Admin defined; null for the built-in ones (the page has their names, Admin → Texts).</param>
public sealed record CounterDef(string Key, bool Benefit, bool ShownAtFirst = true, string? Name = null);

/// <summary>The counters of the public page and the benefits inside "Subsidy and benefits provided".</summary>
public static class PublicCounterCatalogue
{
    public const string Registered = "registered";
    public const string Benefits = "benefits";
    public const string Bronze = "bronze";
    public const string Silver = "silver";
    public const string Gold = "gold";
    public const string ZedX = "zedx";

    public const string FeeCertification = "fee-certification";
    public const string FeeHandholding = "fee-handholding";
    public const string FeeSurveillance = "fee-surveillance";
    public const string JoiningReward = "joining-reward";
    public const string Fa = "fa";
    public const string Tu = "tu";
    public const string SchemePrefix = "scheme:";

    public static readonly IReadOnlyList<CounterDef> Counters =
        [new(Registered, false), new(Benefits, false), new(Bronze, false), new(Silver, false), new(Gold, false), new(ZedX, false)];

    private static readonly IReadOnlyList<CounterDef> BuiltIn =
    [
        new(FeeCertification, true), new(FeeHandholding, true), new(FeeSurveillance, true), new(JoiningReward, true), new(Fa, true), new(Tu, true),
    ];

    /// <summary>The counter of a level's code ("ZED-X", "ZEDX" → zedx); null for any other level.</summary>
    public static string? OfLevel(string? level) => level?.Trim().Replace("-", "").ToLowerInvariant() is Bronze or Silver or Gold or ZedX
        ? level.Trim().Replace("-", "").ToLowerInvariant() : null;

    /// <summary>The benefit of an application's scheme code (none: the Financial Assistance of before the schemes).</summary>
    public static string OfScheme(string? code) => string.IsNullOrWhiteSpace(code) ? Fa
        : FinancialDashboardSettings.BuiltInOf(code.Trim()) is { } b ? (b == FinancialDashboardSettings.Fa ? Fa : Tu)
        : SchemePrefix + code.Trim().ToUpperInvariant();

    /// <summary>The built-in benefits, then one line per incentive scheme the Admin defined.</summary>
    public static IReadOnlyList<CounterDef> BenefitsOf(IEnumerable<(string Code, string Name)> schemes) =>
    [
        .. BuiltIn,
        .. schemes.Where(s => !string.IsNullOrWhiteSpace(s.Code)).Select(s => (Key: OfScheme(s.Code), Name: string.IsNullOrWhiteSpace(s.Name) ? s.Code.Trim() : s.Name.Trim()))
            .Where(s => s.Key.StartsWith(SchemePrefix, StringComparison.Ordinal)).DistinctBy(s => s.Key)
            .Select(s => new CounterDef(s.Key, true, s.Name.Contains("stock market", StringComparison.OrdinalIgnoreCase), s.Name)),
    ];
}
