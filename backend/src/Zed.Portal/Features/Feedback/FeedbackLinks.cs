using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Zed.Core.Http;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): the signed, expiring link of a feedback request mail. The token names only the feedback item
/// (dbo.FeedbackDue.Id): no PAN, e-mail or ZED ID in the address. It is protected with the main portal's Data Protection keys
/// (authenticated encryption, as <see cref="Documents.ReportLinks"/>) and expires after Feedback.LinkDays (default 30 days).
/// The page answers that one item without a sign-in.
/// </summary>
public sealed class FeedbackLinks(IDataProtectionProvider protection, IOptions<PortalOptions> portal)
{
    public const int DefaultDays = 30;
    public const int MaxDays = 90;
    public const string DaysSetting = "Feedback.LinkDays";
    private const int MaxToken = 2048;

    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Zed.FeedbackLink.v1").ToTimeLimitedDataProtector();

    /// <summary>The setting's days (1 to 90), else the default.</summary>
    public static int Days(string? setting) =>
        int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= MaxDays ? d : DefaultDays;

    public string Token(int dueId, int days) =>
        Protector.Protect("1|" + dueId.ToString(CultureInfo.InvariantCulture), TimeSpan.FromDays(days));

    /// <summary>The page address ({PublicBaseUrl}/feedback/answer#t=...; 2026-12-19, audit L-10: the fragment never reaches a server log or Referer, ?t= links sent before still work).</summary>
    public string PageUrl(int dueId, int days) =>
        LinkTokens.PageUrl(portal.Value.PublicBaseUrl.TrimEnd('/') + "/feedback/answer", Token(dueId, days));

    /// <summary>The item of a genuine, unexpired token, else null.</summary>
    public int? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxToken) return null;
        string payload;
        try
        {
            payload = Protector.Unprotect(token.Trim(), out _);
        }
        catch (CryptographicException)
        {
            return null;   // tampered, expired or from another host's keys
        }
        catch (FormatException)
        {
            return null;
        }
        var parts = payload.Split('|');
        return parts.Length == 2 && parts[0] == "1" && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }
}
