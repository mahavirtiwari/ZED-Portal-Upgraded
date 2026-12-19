using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Zed.Core.Payments;

/// <summary>What CCAvenue's Order Status API said about an order.</summary>
/// <param name="Answered">False when the API could not be asked or gave no usable answer (<see cref="Problem"/> says why).</param>
/// <param name="Status">CCAvenue's order_status (Shipped, Successful, Unsuccessful, Aborted, Awaited, ...).</param>
/// <param name="Amount">order_amt.</param>
/// <param name="OrderNo">order_no: the portal's order id.</param>
/// <param name="ReferenceNo">reference_no: CCAvenue's tracking id.</param>
public sealed record OrderStatusAnswer(bool Answered, string? Status, decimal? Amount, string? OrderNo, string? ReferenceNo, string? Problem)
{
    public static OrderStatusAnswer NoAnswer(string problem) => new(false, null, null, null, null, problem);

    /// <summary>The money was taken: "Shipped" (confirmed) or "Successful" (CCAvenue's words for a paid order).</summary>
    public bool IsPaid => Answered && Status?.Trim() is { } s &&
        (s.Equals("Shipped", StringComparison.OrdinalIgnoreCase) || s.Equals("Successful", StringComparison.OrdinalIgnoreCase) ||
         s.Equals("Success", StringComparison.OrdinalIgnoreCase));

    /// <summary>Paid, for this order, for exactly this amount.</summary>
    public bool Confirms(string orderId, decimal? amount) =>
        IsPaid && string.Equals(OrderNo?.Trim(), orderId.Trim(), StringComparison.OrdinalIgnoreCase) && amount is { } a && Amount == a;
}

/// <summary>
/// 2026-12-19 (security review H-01): CCAvenue's server-to-server Order Status API. The gateway's redirect and push
/// responses are AES-CBC without a MAC (CCAvenue's scheme), so a forged "Success" could be built by probing the callbacks;
/// before an order is recorded as paid the portal asks CCAvenue itself about the order.
/// <para>
/// The call (CCAvenue API, version 1.2): POST to <c>/apis/servlet/DoWebTrans</c> with the form fields
/// <c>enc_request</c> (the JSON <c>{"order_no":..,"reference_no":..}</c> encrypted with the integration's working key),
/// <c>access_code</c>, <c>command=orderStatusTracker</c>, <c>request_type=JSON</c>, <c>response_type=JSON</c> and
/// <c>version=1.2</c>. The answer is <c>status=0&amp;enc_response=&lt;hex&gt;</c> (0: decrypt enc_response with the same key;
/// 1: enc_response is the error text). The decrypted JSON carries order_status, order_amt, order_no and reference_no, at the
/// top or inside <c>Order_Status_Result</c> (older versions); both are read.
/// </para>
/// Never throws: any failure is an answer with <see cref="OrderStatusAnswer.Answered"/> false. Nothing secret is logged.
/// </summary>
public sealed class CcAvenueOrderStatus(HttpClient http)
{
    public const string LiveUrl = "https://api.ccavenue.com/apis/servlet/DoWebTrans";
    public const string TestUrl = "https://apitest.ccavenue.com/apis/servlet/DoWebTrans";
    public const string Version = "1.2";

    /// <param name="orderId">The portal's order id (order_no).</param>
    /// <param name="trackingId">CCAvenue's tracking id (reference_no) when the response carried one.</param>
    public async Task<OrderStatusAnswer> AskAsync(string url, string accessCode, string workingKey, string orderId, string? trackingId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(accessCode) || string.IsNullOrWhiteSpace(workingKey))
            return OrderStatusAnswer.NoAnswer("the access code or working key is not configured");
        if (string.IsNullOrWhiteSpace(orderId)) return OrderStatusAnswer.NoAnswer("no order id");

        var request = new Dictionary<string, string> { ["order_no"] = orderId.Trim() };
        if (!string.IsNullOrWhiteSpace(trackingId)) request["reference_no"] = trackingId.Trim();
        string body;
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["enc_request"] = CcAvenueCrypto.Encrypt(JsonSerializer.Serialize(request), workingKey),
                ["access_code"] = accessCode.Trim(),
                ["command"] = "orderStatusTracker",
                ["request_type"] = "JSON",
                ["response_type"] = "JSON",
                ["version"] = Version,
            });
            using var response = await http.PostAsync(url, content, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) return OrderStatusAnswer.NoAnswer($"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            return OrderStatusAnswer.NoAnswer(ex.GetType().Name + ": " + ex.Message);
        }
        return Read(body, workingKey);
    }

    /// <summary>The API's answer text, decrypted and read (public for the tests).</summary>
    public static OrderStatusAnswer Read(string body, string workingKey)
    {
        var form = ParseForm(body);
        var status = form.GetValueOrDefault("status")?.Trim();
        var enc = form.GetValueOrDefault("enc_response")?.Trim();
        if (string.IsNullOrEmpty(enc)) return OrderStatusAnswer.NoAnswer("no enc_response in the answer");
        if (status != "0")
            return OrderStatusAnswer.NoAnswer("CCAvenue refused the status request: " + Short(enc) +
                (form.GetValueOrDefault("enc_error_code") is { Length: > 0 } code ? " (" + Short(code) + ")" : ""));

        string json;
        try { json = CcAvenueCrypto.Decrypt(enc, workingKey); }
        catch (Exception ex) when (ex is FormatException or CryptographicException or InvalidOperationException)
        {
            return OrderStatusAnswer.NoAnswer("the answer could not be decrypted with the working key");
        }

        try
        {
            using var doc = JsonDocument.Parse(json.Trim().TrimEnd('\0'));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return OrderStatusAnswer.NoAnswer("the answer is not a JSON object");
            if (Property(root, "Order_Status_Result") is { ValueKind: JsonValueKind.Object } inner) root = inner;
            // "status" inside the JSON: 0 = the order was found, 1 = an error (error_desc).
            if (Text(root, "status") is { } inner0 && inner0 != "0")
                return OrderStatusAnswer.NoAnswer("CCAvenue: " + Short(Text(root, "error_desc") ?? Text(root, "error_code") ?? ("status " + inner0)));
            var amount = decimal.TryParse(Text(root, "order_amt"), NumberStyles.Number, CultureInfo.InvariantCulture, out var a) ? a : (decimal?)null;
            return new OrderStatusAnswer(true, Text(root, "order_status"), amount, Text(root, "order_no"), Text(root, "reference_no"), null);
        }
        catch (JsonException)
        {
            return OrderStatusAnswer.NoAnswer("the decrypted answer is not JSON");
        }
    }

    private static Dictionary<string, string> ParseForm(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (body ?? "").Trim().Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('=');
            if (i <= 0) continue;
            result[Uri.UnescapeDataString(part[..i].Trim())] = Uri.UnescapeDataString(part[(i + 1)..].Replace('+', ' ').Trim());
        }
        return result;
    }

    private static JsonElement? Property(JsonElement e, string name)
    {
        foreach (var p in e.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    private static string? Text(JsonElement e, string name) => Property(e, name) switch
    {
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        { ValueKind: JsonValueKind.Number } v => v.GetRawText(),
        _ => null,
    };

    private static string Short(string s) => s.Length > 200 ? s[..200] : s;
}
