using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Payments;

namespace Zed.Portal.Features.Payments;

public sealed class ProteanGstinOptions
{
    public const string Section = "ProteanGstin";

    /// <summary>Protean (NSDL) GSTIN verification service (legacy ProteanApiUrl).</summary>
    public string Url { get; set; } = "";
    public string UserId { get; set; } = "";
    /// <summary>Secret (legacy ProteanPassword).</summary>
    public string Password { get; set; } = "";
}

public sealed record GstinResult(bool Valid, string Message);

public interface IGstinVerifier
{
    Task<GstinResult> VerifyAsync(string zedId, string certification, string gstin, CancellationToken ct);
}

/// <summary>
/// The app's GSTIN check. The web checkout takes only a GSTIN the unit verified with Protean in its GSTIN step; the app
/// has no such step and its checkout accepted any well-formed number, so the app's checkout verifies it here, with the
/// same service, and remembers a valid answer for 30 minutes (as the web step does) so the app's next call does not ask again.
/// </summary>
public static class AppGstin
{
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(30);

    /// <returns>Null when the GSTIN is verified; otherwise the message for the user.</returns>
    public static async Task<string?> VerifyAsync(
        IGstinVerifier verifier, IDistributedCache cache,
        string zedId, string level, string gstin, ILogger log, CancellationToken ct)
    {
        var key = $"app-gstin-ok:{zedId}:{gstin}";
        if (await cache.GetStringAsync(key, ct) is not null) return null;

        GstinResult result;
        try { result = await verifier.VerifyAsync(zedId, level, gstin, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            log.LogWarning(ex, "GSTIN verification unavailable");
            return "Unexpected error occurred. Please try after some time.";
        }
        if (!result.Valid)
        {
            log.LogWarning("App checkout of {ZedId}/{Level}: GSTIN {Gstin} not verified ({Message})", zedId, level, Zed.Core.Logging.LogMask.Tail(gstin), result.Message);
            return result.Message;
        }
        await cache.SetStringAsync(key, "1", new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Remembered }, ct);
        return null;
    }
}

/// <summary>
/// Port of MsmeController.ValidateGstinProtean: asks Protean about the GSTIN, then
/// SP_MSME_VALIDATE_GSTIN_PROTEAN stores the answer and decides (StatusCode 1 = valid).
/// <para>
/// 2026-12-23 (a unit saw "Ip is not whitelisted" at the payment): when Protean refuses us or does not answer, that is not an
/// answer about the GSTIN. The unit gets <see cref="Unavailable"/>, the real reason goes to the log (and, as before, to
/// GstDetails_Protean), and the GSTIN stays not verified, so the payment does not go on.
/// </para>
/// <para>
/// 2026-12-23: while the Admin has the check switched off (<see cref="GstinCheckSwitch"/>), Protean is not asked: a GSTIN of the
/// unit's state with the unit's own PAN is accepted and kept in GstDetails_Protean as not verified (<see cref="UncheckedGstins"/>).
/// </para>
/// </summary>
public sealed partial class ProteanGstinVerifier(HttpClient http, ISqlExecutor db, IPortalSettings settings, IOptions<ProteanGstinOptions> options,
    ILogger<ProteanGstinVerifier> log) : IGstinVerifier
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public const string Unavailable =
        "We could not check your GSTIN just now because the GST checking service is not available. Your GSTIN has not been rejected and " +
        "no payment has been taken. Please try again later. If this continues, please write to zed.support@qcin.org.";

    public const string AcceptedUnchecked = "Your GSTIN is accepted. It will be verified later.";

    /// <summary>With the check off nothing confirms the GSTIN, so it cannot replace the unit's PAN ("PAN Mismatch Detected").</summary>
    public const string PanNotCorrectable =
        "The PAN in this GSTIN is not the PAN in your Udyam details. The PAN cannot be corrected just now because the GST checking service " +
        "is not available. Please check the GSTIN, or write to zed.support@qcin.org.";

    internal const string PanSql = "SELECT DISTINCT UPPER(LTRIM(RTRIM(PanNo))) FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId AND PanNo <> '';";

    /// <summary>Reasons about our access to the service or the service itself, never about a GSTIN.</summary>
    [GeneratedRegex(@"white[\s-]?list|\bIP\b|user\s?id|password|credential|unauthori[sz]ed|not authori[sz]ed|access denied|subscription|quota|rate limit|limit exceeded|too many requests|service (is )?(currently |temporarily )?(not available|unavailable|down)|(server|technical) error|timed?[\s-]?out",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ServiceReason();

    /// <summary>Whether a refusal comes from the service (our access, an outage, no usable answer) and not from the GSTIN.</summary>
    public static bool IsServiceFault(System.Net.HttpStatusCode http, string status, string reason) =>
        (int)http is 401 or 403 or 429 or >= 500 || (status.Length == 0 && reason.Length == 0) || ServiceReason().IsMatch(reason);

    public async Task<GstinResult> VerifyAsync(string zedId, string certification, string gstin, CancellationToken ct)
    {
        // 2026-12-23: a GSTIN of another state than the unit's is refused before Protean is asked.
        if ((await GstState.OfUnitAsync(db, zedId, log, ct))?.Refusal(gstin) is { } refusal) return new GstinResult(false, refusal);
        if (!await GstinCheckSwitch.IsOnAsync(settings, ct)) return await AcceptUncheckedAsync(zedId, certification, gstin, ct);

        var o = options.Value;
        if (string.IsNullOrEmpty(o.Url)) throw new InvalidOperationException("ProteanGstin:Url is not configured.");

        using var request = new HttpRequestMessage(HttpMethod.Post, o.Url) { Content = new StringContent("", null, "application/json") };
        request.Headers.Add("UserID", o.UserId);
        request.Headers.Add("Password", o.Password);
        request.Headers.Add("GSTINID", gstin);
        System.Net.HttpStatusCode httpStatus;
        string body;
        try
        {
            using var response = await http.SendAsync(request, ct);
            httpStatus = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogError(ex, "The GSTIN service (Protean) did not answer for {ZedId}/{Level}; the payment is held", zedId, certification);
            return new GstinResult(false, Unavailable);
        }

        Dictionary<string, JsonElement> r;
        try { r = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body, JsonOptions) ?? []; }
        catch (JsonException ex)
        {
            log.LogWarning(ex, "Protean returned a non-JSON response ({Status})", httpStatus);
            r = [];
        }
        var ci = new Dictionary<string, JsonElement>(r, StringComparer.OrdinalIgnoreCase);
        string F(string name) => ci.TryGetValue(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        var result = (await db.QueryProcMultipleAsync("SP_MSME_VALIDATE_GSTIN_PROTEAN", new
        {
            ZedId = zedId, CertificationType = certification, GSTIN = gstin,
            Status = F("Status"), Reason = F("Reason"), ErrorCode = F("Error_Cd"),
            RegistrationDate = F("RegistrationDate"), TypeOfCompany = F("TypeOfCompany"), StatusOfCompany = F("StatusOfCompany"),
            NameOfCompany = F("NameOfCompany"), StateOfCompany = F("StateOfCompany"), CentreJurisdiction = F("CentreJurisdiction"),
            NatureOfBusinessActivity = F("NatureOfBusinessActivity"), DateOfCancellation = F("DateOfCancellation"),
            LastUpdatedDate = F("LastUpdatedDate"), StateJurisdictionCode = F("StateJurisdictionCode"),
            CentreJurisdictionCode = F("CentreJurisdictionCode"), TradeName = F("TradeName"), TaxpayerType = F("TaxpayerType"),
            NatureOfPrincPlaceBusiness = F("NatureOfPrincPlaceBusiness"), BuildingName = F("BuildingName"), FloorName = F("FloorName"),
            DoorNum = F("DoorNum"), Street = F("Street"), Loc = F("Loc"), StateName = F("StateName"), PinCode = F("PinCode"),
            AdditionalBuildingName = F("AdditonalAddBuildingName"), AdditionalFloorName = F("AdditonalAddFloorName"),
            AdditionalDoorNum = F("AdditonalAddDoorNum"), AdditionalStreet = F("AdditonalAddStreet"), AdditionalLoc = F("AdditonalAddLoc"),
            AdditionalState = F("AdditonalAddState"), AdditionalPin = F("AdditonalAddPin"),
        }, ct))[0].FirstOrDefault();

        var valid = result?.Text("StatusCode") == "1";
        if (!valid && IsServiceFault(httpStatus, F("Status"), F("Reason")))
        {
            log.LogError("The GSTIN service (Protean) refused the check for {ZedId}/{Level}; the payment is held. HTTP {Http}, Status {Status}, Error_Cd {ErrorCode}, Reason: {Reason}",
                zedId, certification, (int)httpStatus, F("Status"), F("Error_Cd"), F("Reason"));
            return new GstinResult(false, Unavailable);
        }
        return new GstinResult(valid, result?.Text("StatusMessage") ?? "Unable to verify the GSTIN.");
    }

    private async Task<GstinResult> AcceptUncheckedAsync(string zedId, string certification, string gstin, CancellationToken ct)
    {
        var pans = await db.QuerySqlAsync<string>(PanSql, new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct);
        if (pans.Count != 1 || pans[0] != Certifications.PanOf(gstin)) return new GstinResult(false, PanNotCorrectable);

        // The procedure answers "not valid" for a row with a reason; it is called here only to keep the row.
        await db.QueryProcMultipleAsync("SP_MSME_VALIDATE_GSTIN_PROTEAN", new
        {
            ZedId = zedId, CertificationType = certification, GSTIN = gstin,
            Status = "", Reason = UncheckedGstins.Reason, ErrorCode = UncheckedGstins.Code,
        }, ct);
        log.LogWarning("GSTIN of {ZedId}/{Level} accepted without Protean's check: the check is switched off", zedId, certification);
        return new GstinResult(true, AcceptedUnchecked);
    }
}
