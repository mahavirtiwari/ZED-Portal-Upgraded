using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Core.Security;
using Zed.Portal.Features.ExternalApi;
using Zed.Portal.Features.Msme;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Administration → API Integrations (new in V4): the organisations that call ZED's partner APIs (banks and financial
/// institutions, state governments, the Udyami and RAMP dashboards, ...: the rows of dbo.ApiClientTokens, registered by
/// SP_API_KEY_MAKER in the old system), what each may call, when it last took a token, Edit (name, address, incentive
/// submission) and Enable / Disable (dbo.ApiClientTokens.IsEnabled, migration 0027; <see cref="ApiClients"/> refuses a
/// disabled client at once), and Add partner (V4: a new key, shown once). Secrets (tokens, AES keys) are never sent to
/// the page otherwise; a key the old SP_API_KEY_MAKER put into BaseUrl (?token=...) is masked. Main only: the partner
/// APIs and their clients live there.
/// <para>
/// 2026-12-29 (the user): the switch "Udyami Bharat sign-in" alone decides whether that sign-in works; its connection details
/// are entered here (<see cref="UdyamiBharatSettings"/>, the secret encrypted and never sent back), and while it is on without
/// them the page says so.
/// </para>
/// </summary>
[Route("api/staff/settings/integrations")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class ApiIntegrationsController(
    ISqlExecutor db,
    IPortalSettings settings,
    IOptions<UdyamiBharatOptions> udyamiFile,
    IUdyamiBharatVerifier udyami,
    IHostEnvironment env,
    ILogger<ApiIntegrationsController> log) : StaffApiController
{
    internal const string ClientsSql =
        "SELECT c.Id, c.Client, c.ClientId, c.CreatedDate, c.BaseUrl, c.ReverseToken, CAST(CASE WHEN c.AesKey IS NULL OR c.AesKey = '' THEN 0 ELSE 1 END AS bit) AS HasAes, " +
        "(SELECT MAX(d.CreatedDate) FROM dbo.ApiClientDynamicTokens d WHERE d.OriginalToken = c.Token) AS LastTokenOn, " +
        "c.IsEnabled, c.UpdatedBy, c.UpdatedOn FROM dbo.ApiClientTokens c ORDER BY c.Id;";

    public sealed record ClientRow(long Id, string? Client, string? ClientId, DateTime? CreatedDate, string? BaseUrl, bool? ReverseToken, bool HasAes,
        DateTime? LastTokenOn, bool? IsEnabled = null, string? UpdatedBy = null, DateTime? UpdatedOn = null);

    /// <param name="Access">What the client may call, from its token type (<see cref="AccessOf"/>).</param>
    /// <param name="MaySubmitIncentives">Whether its key may submit incentive disbursements (ApiClientTokens.ReverseToken).</param>
    public sealed record ApiClientItem(long Id, string Name, string? ClientId, DateTime? CreatedDate, string? BaseUrl, IReadOnlyList<string> Access,
        DateTime? LastTokenOn, bool Enabled, bool MaySubmitIncentives = false, string? UpdatedBy = null, DateTime? UpdatedOn = null);

    [HttpGet("clients")]
    public async Task<IReadOnlyList<ApiClientItem>> Clients(CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<ClientRow>(ClientsSql, null, ct);
        return rows.Select(r => new ApiClientItem(r.Id, NameOf(r), r.ClientId, r.CreatedDate, MaskUrl(r.BaseUrl), AccessOf(r), r.LastTokenOn,
            r.IsEnabled != false, r.ReverseToken == true, r.UpdatedBy, r.UpdatedOn)).ToList();
    }

    private static readonly Regex SecretParam = new(@"([?&](?:token|key|secret|apikey|clientsecret)=)[^&#]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The address without keys in its query (SP_API_KEY_MAKER stored a sample URL with the partner's key in it).</summary>
    public static string? MaskUrl(string? url) => url is null ? null : SecretParam.Replace(url, "$1***");

    /// <summary>The partner APIs a client's token type lets it call (the checks of <see cref="ApiClients"/>).</summary>
    public static IReadOnlyList<string> AccessOf(ClientRow r)
    {
        var access = new List<string>();
        if (r.ClientId is null) access.Add("Certificate lookups (static token)");
        access.Add("Udyami registration & certificates");
        if (r.ClientId is not null) access.Add("Certification details, state lists, receipts & incentives (token on request)");
        if (r.ReverseToken == true) access.Add("Incentive submission");
        if (r.HasAes) access.Add("Encrypted lists (RAMP dashboard)");
        return access;
    }

    /// <param name="Warning">On, but it cannot work yet: what is missing (the Udyami Bharat connection details).</param>
    public sealed record ApiGroupItem(string Key, string Name, string UsedBy, string Description, IReadOnlyList<string> Endpoints, bool Enabled, string? Warning = null);

    /// <summary>The partner APIs by group (<see cref="PartnerApiGroups"/>), each switched on or off as one.</summary>
    [HttpGet("groups")]
    public async Task<IReadOnlyList<ApiGroupItem>> Groups(CancellationToken ct)
    {
        var items = new List<ApiGroupItem>();
        foreach (var g in PartnerApiGroups.All)
        {
            var on = await PartnerApiGroups.IsEnabledAsync(settings, g.Key, ct);
            var warning = on && g.Key == PartnerApiGroups.UdyamiSignIn ? await UdyamiWarningAsync(ct) : null;
            items.Add(new ApiGroupItem(g.Key, g.Name, g.UsedBy, g.Description, g.Endpoints, on, warning));
        }
        return items;
    }

    [HttpPut("groups/{key}")]
    public async Task<ActionResult<MessageResponse>> SetGroup(string key, SwitchRequest req, CancellationToken ct)
    {
        if (PartnerApiGroups.All.FirstOrDefault(g => g.Key == key) is not { } group) return NotFound();
        await settings.SetAsync(PartnerApiGroups.EnabledKey(group.Key), req.Enabled ? null : "false", UserId, ct);
        log.LogWarning("Partner API group {Group} {State} by {Actor}", group.Key, req.Enabled ? "enabled" : "disabled", UserId);
        if (req.Enabled && group.Key == PartnerApiGroups.UdyamiSignIn && await UdyamiWarningAsync(ct) is { } warning)
            return new MessageResponse($"{group.Name} is switched on. {warning}");
        return new MessageResponse(req.Enabled
            ? $"{group.Name} is on again within half a minute."
            : $"{group.Name} is off: its calls are answered \"switched off\" within half a minute.");
    }

    /// <summary>What keeps the switched-on Udyami Bharat sign-in from working, in words for the Admin; null when its details are complete.</summary>
    private async Task<string?> UdyamiWarningAsync(CancellationToken ct)
    {
        var resolved = await UdyamiBharatSettings.ResolveAsync(udyamiFile.Value, settings, ct);
        var missing = UdyamiBharatSettings.Missing(resolved.Options);
        if (missing.Count == 0) return null;
        return resolved.Problem is { } problem
            ? $"It does not work yet. {problem}"
            : $"It does not work yet: the connection details are not complete (missing: {string.Join(", ", missing)}). Enter them in Connection details.";
    }

    /// <summary>The saved details as the page shows them: never the secret, only whether one is saved.</summary>
    public sealed record SavedUdyami(string TokenUrl, string VerifyUrl, string ClientId, bool ClientSecretSet, string ReturnHosts);

    /// <param name="InUse">"page": the details saved here; "file": the server settings file's; "none": not complete anywhere.</param>
    /// <param name="Problem">Why saved details are not used (the secret cannot be read on this server); null otherwise.</param>
    public sealed record UdyamiView(string InUse, string? Problem, IReadOnlyList<string> Missing, SavedUdyami? Saved, bool FileConfigured, string DefaultReturnHosts);

    public sealed record UdyamiRequest(string? TokenUrl, string? VerifyUrl, string? ClientId, string? ClientSecret, string? ReturnHosts);

    /// <summary>The connection details of the Udyami Bharat sign-in.</summary>
    [HttpGet("udyami")]
    public async Task<UdyamiView> Udyami(CancellationToken ct)
    {
        var saved = await UdyamiBharatSettings.SavedAsync(settings, ct);
        var resolved = UdyamiBharatSettings.Build(udyamiFile.Value, saved);
        string V(string key) => saved.GetValueOrDefault(key)?.Trim() ?? "";
        var any = UdyamiBharatSettings.All.Any(k => V(k).Length > 0);
        var missing = UdyamiBharatSettings.Missing(resolved.Options);
        return new UdyamiView(resolved.FromAdmin ? "page" : missing.Count == 0 ? "file" : "none", resolved.Problem, missing,
            any ? new SavedUdyami(V(UdyamiBharatSettings.TokenUrl), V(UdyamiBharatSettings.VerifyUrl), V(UdyamiBharatSettings.ClientId),
                V(UdyamiBharatSettings.ClientSecret).Length > 0, V(UdyamiBharatSettings.ReturnHosts)) : null,
            UdyamiBharatSettings.Ready(udyamiFile.Value), string.Join(", ", udyamiFile.Value.ReturnHosts.Distinct()));
    }

    private static readonly Regex HostName = new(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$", RegexOptions.CultureInvariant);

    /// <summary>https only: the client secret and the sign-in tokens go there (http for a program on this computer, in development).</summary>
    private bool IsServiceAddress(string value) =>
        value.Length is > 0 and <= 500 && Uri.TryCreate(value, UriKind.Absolute, out var u) && u.UserInfo.Length == 0
        && (u.Scheme == Uri.UriSchemeHttps || (env.IsDevelopment() && u.IsLoopback && u.Scheme == Uri.UriSchemeHttp));

    /// <summary>Saves the details (the secret encrypted; an empty secret keeps the saved one). The switch stays as it is.</summary>
    [HttpPut("udyami")]
    public async Task<ActionResult<MessageResponse>> SaveUdyami(UdyamiRequest req, CancellationToken ct)
    {
        var token = (req.TokenUrl ?? "").Trim();
        if (!IsServiceAddress(token)) return this.Problem400("Please enter the token address (https://..., up to 500 characters).");
        var verify = (req.VerifyUrl ?? "").Trim();
        if (!IsServiceAddress(verify)) return this.Problem400("Please enter the verify address (https://..., up to 500 characters).");
        var client = (req.ClientId ?? "").Trim();
        if (client.Length is 0 or > 200 || client.Any(char.IsControl)) return this.Problem400("Please enter the client ID (up to 200 characters).");
        var secret = string.IsNullOrWhiteSpace(req.ClientSecret) ? null : req.ClientSecret.Trim();
        if (secret?.Length > 500) return this.Problem400("The client secret is too long.");
        var saved = await UdyamiBharatSettings.SavedAsync(settings, ct);
        if (secret is null && string.IsNullOrWhiteSpace(saved.GetValueOrDefault(UdyamiBharatSettings.ClientSecret)))
            return this.Problem400("Please enter the client secret.");
        // The kept secret belongs to the saved token address: it is not sent to another one without being entered again.
        if (secret is null && !SameHost(saved.GetValueOrDefault(UdyamiBharatSettings.TokenUrl), token))
            return this.Problem400("The token address is on another server. Please enter the client secret again.");
        var hosts = UdyamiBharatSettings.SplitHosts(req.ReturnHosts ?? "");
        if (hosts.Count > 10) return this.Problem400("Up to 10 return hosts can be listed.");
        if (hosts.FirstOrDefault(h => !HostName.IsMatch(h)) is { } bad)
            return this.Problem400($"{(bad.Length > 100 ? bad[..100] : bad)} is not a host name. Enter names like ubputl.com, without https://.");

        try
        {
            var values = new List<KeyValuePair<string, string?>>
            {
                new(UdyamiBharatSettings.TokenUrl, token), new(UdyamiBharatSettings.VerifyUrl, verify), new(UdyamiBharatSettings.ClientId, client),
                new(UdyamiBharatSettings.ReturnHosts, hosts.Count == 0 ? null : string.Join(",", hosts)),
            };
            if (secret is not null) values.Add(new(UdyamiBharatSettings.ClientSecret, SettingSecret.Protect(secret)));
            await settings.SetManyAsync(values, UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the Udyami Bharat connection details");
            return this.Problem400("The details could not be saved. Please try again.");
        }
        catch (PlatformNotSupportedException)
        {
            return this.Problem400("The client secret can only be saved on the Windows server.");
        }
        log.LogWarning("Udyami Bharat connection set by {Actor}: token {TokenUrl}, verify {VerifyUrl}, client {ClientId}, secret changed {Secret}",
            UserId, token, verify, client, secret is not null);
        return new MessageResponse(await PartnerApiGroups.IsEnabledAsync(settings, PartnerApiGroups.UdyamiSignIn, ct)
            ? "Connection details saved. The Udyami Bharat sign-in uses them now. Use Test connection to check them."
            : "Connection details saved. The Udyami Bharat sign-in is still switched off.");
    }

    private static bool SameHost(string? saved, string now) =>
        Uri.TryCreate(saved?.Trim(), UriKind.Absolute, out var a) && Uri.TryCreate(now, UriKind.Absolute, out var b)
        && string.Equals(a.Authority, b.Authority, StringComparison.OrdinalIgnoreCase);

    /// <summary>Removes the saved details: the server settings file's are used again, when it has them.</summary>
    [HttpDelete("udyami")]
    public async Task<ActionResult<MessageResponse>> RemoveUdyami(CancellationToken ct)
    {
        try
        {
            await settings.SetManyAsync(UdyamiBharatSettings.All.Select(k => new KeyValuePair<string, string?>(k, null)).ToList(), UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not remove the Udyami Bharat connection details");
            return this.Problem400("The details could not be removed. Please try again.");
        }
        log.LogWarning("Udyami Bharat connection details removed by {Actor}", UserId);
        return new MessageResponse(UdyamiBharatSettings.Ready(udyamiFile.Value)
            ? "The saved details are removed. The server settings file's details are used again."
            : "The saved details are removed. The Udyami Bharat sign-in cannot work until new details are entered.");
    }

    /// <summary>The unit and token of the test: no unit has this ID, so UBP answers "not verified" and nobody is signed in.</summary>
    internal const string TestApplicationNo = "ZEDM000000";
    internal const string TestToken = "zed-connection-test";

    /// <summary>
    /// Asks UBP for an access token with the details in use and calls the verify address with a made-up token. An answer to both
    /// means the connection works. Nothing is signed in or saved; works while the switch is off too.
    /// </summary>
    [HttpPost("udyami/test")]
    public async Task<ActionResult<MessageResponse>> TestUdyami(CancellationToken ct)
    {
        var resolved = await UdyamiBharatSettings.ResolveAsync(udyamiFile.Value, settings, ct);
        if (UdyamiBharatSettings.Missing(resolved.Options) is { Count: > 0 } missing)
            return this.Problem400(resolved.Problem ?? $"The connection details are not complete (missing: {string.Join(", ", missing)}).");
        try
        {
            var result = await udyami.VerifyAsync(resolved.Options, TestApplicationNo, TestToken, ct);
            log.LogInformation("Udyami Bharat connection test by {Actor}: {Status}", UserId, result.StatusCode);
            return result.StatusCode == nameof(System.Net.HttpStatusCode.OK)
                ? new MessageResponse("Udyami Bharat answered: the token address and the verify address work.")
                : this.Problem400($"Udyami Bharat accepted the client ID and secret, but the verify address answered {result.StatusCode}. Please check it with Udyami Bharat.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
            && ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Udyami Bharat connection test by {Actor} failed", UserId);
            return this.Problem400(ex switch
            {
                HttpRequestException { StatusCode: { } status } =>
                    $"The token address answered {(int)status} ({status}). Please check the address, the client ID and the client secret with Udyami Bharat.",
                HttpRequestException or TaskCanceledException =>
                    "Udyami Bharat did not answer. Please check the addresses, and ask Udyami Bharat whether this server's IP address is allowed.",
                _ => "Udyami Bharat's answer could not be read. Please check the addresses with Udyami Bharat.",
            });
        }
    }

    /// <param name="InV4">Whether V4 still calls it (the others were left with the old portal).</param>
    public sealed record OutboundItem(string Name, string Purpose, string ManagedAt, bool InV4);

    /// <summary>The services ZED calls (from the legacy code; for information: they are configured on the server).</summary>
    public static readonly IReadOnlyList<OutboundItem> Outbound =
    [
        new("CCAvenue payment gateway", "Certification, handholding and surveillance fee payments", "Administration → Settings → Payment Gateway and Invoices (or the server configuration, CcAvenue)", true),
        new("QCI ERP (Business Central)", "Customer, invoice and receipt posting after a payment", "Administration → Settings → Payment Gateway and Invoices (QCI ERP connection); switch: Invoices on the same page", true),
        new("Udyam registration (MoMSME)", "Udyam number check at MSME registration", "Server configuration (Udyam)", true),
        new("GSTIN verification (Protean)", "GSTIN check on the payment page", "Server configuration (Protean); switch: Payment Gateway and Invoices → GSTIN check", true),
        new("Udyami Bharat portal", "Verifies the sign-in token of units coming from UBP", "This page: Partner APIs → Udyami Bharat sign-in (switch and connection details)", true),
        new("Google reCAPTCHA", "Captcha of the login and registration forms", "Administration → Settings → Captcha Settings", true),
        new("E-mail (SMTP)", "All mails, OTPs included", "Administration → Settings → Email Settings", true),
        new("PayU payment gateway", "Alternative gateway of the old portal", "Not used in V4", false),
        new("SelectPDF", "HTML to PDF for certificates and summaries", "Not used in V4 (PDFs are made on the server)", false),
        new("Google Static Maps", "Map image in the assessment report", "Not used in V4", false),
        new("DigiReady GSTIN check", "Older GSTIN check", "Not used in V4 (Protean)", false),
        new("NIC NIDHI / HotelCloud", "Left over from the Swachh Survekshan code", "Not used in V4", false),
        new("SMS gateways (Gupshup, ValueFirst, TextLocal)", "Were commented out in the old code", "Not used", false),
    ];

    [HttpGet("outbound")]
    public IReadOnlyList<OutboundItem> OutboundList() => Outbound;

    public sealed record SwitchRequest(bool Enabled);

    private static string NameOf(ClientRow r) => string.IsNullOrWhiteSpace(r.Client) ? $"Client #{r.Id}" : r.Client.Trim();

    internal const string SwitchSql =
        "UPDATE dbo.ApiClientTokens SET IsEnabled = @Enabled, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    /// <summary>Enables or disables a client: disabled, its secret and the tokens it holds are refused at once.</summary>
    [HttpPut("clients/{id:long}")]
    public async Task<ActionResult<MessageResponse>> SetClient(long id, SwitchRequest req, CancellationToken ct)
    {
        var row = (await db.QuerySqlAsync<ClientRow>(ClientsSql, null, ct)).FirstOrDefault(r => r.Id == id);
        if (row is null) return NotFound();
        await db.ExecuteSqlAsync(SwitchSql, new { Id = id, req.Enabled, UpdatedBy = Actor() }, ct);
        log.LogWarning("API client {Id} ({Client}) {State} by {Actor}", id, row.Client, req.Enabled ? "enabled" : "disabled", UserId);
        return new MessageResponse(req.Enabled
            ? $"{NameOf(row)} is enabled: its calls are accepted again."
            : $"{NameOf(row)} is disabled: its calls are refused.");
    }

    /// <param name="BaseUrl">Its own address (for information; ZED does not call it). Empty for none.</param>
    /// <param name="MaySubmitIncentives">Its key may submit incentive disbursements.</param>
    public sealed record ClientEditRequest(string? Name, string? BaseUrl, bool MaySubmitIncentives);

    internal const string EditSql =
        "UPDATE dbo.ApiClientTokens SET Client = @Name, BaseUrl = @BaseUrl, ReverseToken = @ReverseToken, UpdatedBy = @UpdatedBy, " +
        "UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    /// <summary>Edits a partner: its name, address and whether it may submit incentives. Its client ID and key stay as they are.</summary>
    [HttpPut("clients/{id:long}/details")]
    public async Task<ActionResult<MessageResponse>> EditClient(long id, ClientEditRequest req, CancellationToken ct)
    {
        var clients = await db.QuerySqlAsync<ClientRow>(ClientsSql, null, ct);
        var row = clients.FirstOrDefault(r => r.Id == id);
        if (row is null) return NotFound();
        var name = req.Name?.Trim() ?? "";
        var baseUrl = req.BaseUrl?.Trim() ?? "";
        if (name.Length == 0) return this.Problem400("Please enter the partner's name.");
        if (name.Length > 200) return this.Problem400("The name can be up to 200 characters.");
        if (name.Any(char.IsControl) || baseUrl.Any(char.IsControl)) return this.Problem400("The name or address contains invalid characters.");
        // 2026-12-13 (Admin audit follow-up): as Add, no two partners of one name (the edit could rename one onto another's).
        if (clients.Any(r => r.Id != id && string.Equals(r.Client?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            return this.Problem400($"A partner named {name} is already registered.");
        // The page shows the stored address masked; sent back unchanged, it keeps the stored one.
        if (baseUrl == MaskUrl(row.BaseUrl)) baseUrl = row.BaseUrl ?? "";
        else if (CheckAddress(baseUrl) is { } addressProblem) return this.Problem400(addressProblem);
        await db.ExecuteSqlAsync(EditSql, new
        {
            Id = id, Name = name, BaseUrl = baseUrl.Length == 0 ? null : baseUrl, ReverseToken = req.MaySubmitIncentives, UpdatedBy = Actor(),
        }, ct);
        log.LogWarning("API client {Id} edited by {Actor}: incentive submission {Submit}", id, UserId, req.MaySubmitIncentives);
        return new MessageResponse($"{name} saved.");
    }

    private static string? CheckAddress(string baseUrl)
    {
        if (baseUrl.Length > 500) return "The address can be up to 500 characters.";
        if (baseUrl.Length > 0 && !(Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)))
            return "The address must be a full http(s):// address, or empty.";
        return null;
    }

    /// <param name="Kind">"token": a client ID and a key, with which it takes tokens (the usual partner); "static": a key
    /// alone, sent with each certificate lookup (as the oldest partners).</param>
    /// <param name="Encrypted">Its lists are answered encrypted (AES key and IV, as for the RAMP dashboard).</param>
    public sealed record ClientCreateRequest(string? Name, string? BaseUrl, string? Kind, bool MaySubmitIncentives, bool Encrypted);

    /// <summary>The new partner and its secrets, shown to the Admin once (they are not sent to the page again).</summary>
    public sealed record ClientCreated(string Message, long Id, string? ClientId, string Secret, string? AesKey, string? AesIv);

    public sealed record NewClient(long Id, string? ClientId);

    // The next client ID follows the old numbering (SP_API_KEY_MAKER: MAX(ClientId) + 1), in the same statement.
    internal const string CreateSql =
        "INSERT INTO dbo.ApiClientTokens (Client, Token, CreatedDate, BaseUrl, ReverseToken, ClientId, AesKey, AesIV, IsEnabled, UpdatedBy, UpdatedOn) " +
        "OUTPUT INSERTED.Id, INSERTED.ClientId " +
        "SELECT @Name, @Token, GETDATE(), @BaseUrl, @ReverseToken, " +
        "CASE WHEN @WithClientId = 1 THEN CAST(ISNULL(MAX(TRY_CAST(ClientId AS bigint)), 1000000) + 1 AS varchar(50)) END, " +
        "@AesKey, @AesIV, 1, @UpdatedBy, SYSUTCDATETIME() FROM dbo.ApiClientTokens WITH (UPDLOCK, HOLDLOCK);";

    /// <summary>Adds a partner with a new random key (and AES key and IV when its lists are encrypted).</summary>
    [HttpPost("clients")]
    public async Task<ActionResult<ClientCreated>> AddClient(ClientCreateRequest req, CancellationToken ct)
    {
        var name = req.Name?.Trim() ?? "";
        var baseUrl = req.BaseUrl?.Trim() ?? "";
        if (name.Length == 0) return this.Problem400("Please enter the partner's name.");
        if (name.Length > 200) return this.Problem400("The name can be up to 200 characters.");
        if (name.Any(char.IsControl) || baseUrl.Any(char.IsControl)) return this.Problem400("The name or address contains invalid characters.");
        if (CheckAddress(baseUrl) is { } addressProblem) return this.Problem400(addressProblem);
        if (req.Kind is not ("token" or "static")) return this.Problem400("Please choose how the partner calls ZED.");
        if ((await db.QuerySqlAsync<ClientRow>(ClientsSql, null, ct)).Any(r => string.Equals(r.Client?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            return this.Problem400($"A partner named {name} is already registered.");

        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var aesKey = req.Encrypted ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : null;
        var aesIv = req.Encrypted ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)) : null;
        var created = (await db.QuerySqlAsync<NewClient>(CreateSql, new
        {
            Name = name, Token = secret, BaseUrl = baseUrl.Length == 0 ? null : baseUrl, ReverseToken = req.MaySubmitIncentives,
            WithClientId = req.Kind == "token", AesKey = aesKey, AesIV = aesIv, UpdatedBy = Actor(),
        }, ct)).Single();
        // Never the key: only who added which partner.
        log.LogWarning("API client {Id} ({Client}) added by {Actor}", created.Id, name, UserId);
        return new ClientCreated($"{name} added. Give the partner its key now: it is not shown again.", created.Id, created.ClientId, secret, aesKey, aesIv);
    }

    private string Actor() => UserId.Length <= 50 ? UserId : UserId[..50];
}
