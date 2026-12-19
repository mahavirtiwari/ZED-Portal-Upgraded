using Microsoft.AspNetCore.Http;

namespace Zed.Core.Http;

/// <summary>
/// 2026-12-19 (security audit L-10): the token of an e-mailed or app-handed link (feedback, MIS, report). The pages send it in the
/// <see cref="Header"/> header (new links carry it in the address's fragment); a ?t= query still works for pages already open and
/// links sent before.
/// </summary>
public static class LinkTokens
{
    public const string Header = "X-Zed-Link-Token";

    /// <summary>The query's token when given, else the header's, else null.</summary>
    public static string? Of(HttpRequest request, string? query) =>
        !string.IsNullOrWhiteSpace(query) ? query
        : request.Headers[Header].ToString() is { Length: > 0 } h ? h
        : null;

    /// <summary>A page address with the token in its fragment ({page}#t=...).</summary>
    public static string PageUrl(string page, string token) => page + "#t=" + Uri.EscapeDataString(token);
}
