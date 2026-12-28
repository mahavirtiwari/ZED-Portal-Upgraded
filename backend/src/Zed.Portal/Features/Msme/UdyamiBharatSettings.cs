using Zed.Core.Data;
using Zed.Core.Payments;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-29 (the user: "it depends on the switch on / switch off button"): the connection to Udyami Bharat (UBP) for the
/// sign-in hand-over, entered in Admin → API Integrations → Udyami Bharat sign-in, as the QCI ERP account is
/// (<see cref="Zed.Core.Finance.ErpSettings"/>). Whether the sign-in works is the Admin's switch alone
/// (PartnerApiGroups.UdyamiSignIn); the server settings file (UdyamiBharat section) only supplies the details while none
/// are saved, and its old "Enabled" value is not read any more.
/// <para>
/// Kept in dbo.V4Settings under the keys below, the client secret encrypted with Windows DPAPI for the machine
/// (<see cref="SettingSecret"/>) and never sent back to the browser. The saved values are used as one set, never mixed with
/// the file's.
/// </para>
/// </summary>
public static class UdyamiBharatSettings
{
    public const string Prefix = "UdyamiBharat.";
    public const string TokenUrl = Prefix + "TokenUrl";
    public const string VerifyUrl = Prefix + "VerifyUrl";
    public const string ClientId = Prefix + "ClientId";
    public const string ClientSecret = Prefix + "ClientSecret";
    /// <summary>The hosts the "Back to UBP" link may point to, comma separated.</summary>
    public const string ReturnHosts = Prefix + "ReturnHosts";

    public static readonly string[] All = [TokenUrl, VerifyUrl, ClientId, ClientSecret, ReturnHosts];

    /// <param name="Options">The details to call UBP with.</param>
    /// <param name="FromAdmin">The Admin's saved set is in use (else the file's).</param>
    /// <param name="Problem">Why a saved set is not used (its secret cannot be read on this machine); null otherwise.</param>
    public sealed record Resolved(UdyamiBharatOptions Options, bool FromAdmin, string? Problem);

    public static async Task<IReadOnlyDictionary<string, string?>> SavedAsync(IPortalSettings settings, CancellationToken ct)
    {
        var values = new Dictionary<string, string?>();
        foreach (var key in All) values[key] = await settings.GetAsync(key, ct);
        return values;
    }

    public static async Task<Resolved> ResolveAsync(UdyamiBharatOptions fromFile, IPortalSettings settings, CancellationToken ct) =>
        Build(fromFile, await SavedAsync(settings, ct));

    /// <summary>The saved set over the file's when complete and readable; the file's alone otherwise.</summary>
    public static Resolved Build(UdyamiBharatOptions fromFile, IReadOnlyDictionary<string, string?> saved)
    {
        string? V(string key) => saved.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        if (V(TokenUrl) is not { } token || V(VerifyUrl) is not { } verify || V(ClientId) is not { } client || V(ClientSecret) is not { } stored)
            return new Resolved(fromFile, false, null);
        var secret = SettingSecret.Unprotect(stored);
        if (string.IsNullOrEmpty(secret))
            return new Resolved(fromFile, false, "The saved client secret cannot be read on this server (saved on another machine?). Please enter it again.");
        return new Resolved(new UdyamiBharatOptions
        {
            TokenUrl = token,
            VerifyUrl = verify,
            ClientId = client,
            ClientSecret = secret,
            ReturnHosts = V(ReturnHosts) is { } hosts ? SplitHosts(hosts) : fromFile.ReturnHosts,
        }, true, null);
    }

    public static List<string> SplitHosts(string hosts) =>
        hosts.Split([',', ';', ' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(h => h.ToLowerInvariant()).Distinct().ToList();

    /// <summary>The details still missing, in words for the Admin; empty when UBP can be called.</summary>
    public static IReadOnlyList<string> Missing(UdyamiBharatOptions o)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(o.TokenUrl)) missing.Add("token address");
        if (string.IsNullOrWhiteSpace(o.VerifyUrl)) missing.Add("verify address");
        if (string.IsNullOrWhiteSpace(o.ClientId)) missing.Add("client ID");
        if (string.IsNullOrWhiteSpace(o.ClientSecret)) missing.Add("client secret");
        return missing;
    }

    public static bool Ready(UdyamiBharatOptions o) => Missing(o).Count == 0;
}
