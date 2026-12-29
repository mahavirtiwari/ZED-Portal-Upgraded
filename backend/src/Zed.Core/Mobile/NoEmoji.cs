using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Zed.Core.Mobile;

/// <summary>
/// 2026-12-01: emoji in the text the apps send. The legacy varchar columns store them as "?", so the apps drop them as
/// they are typed (mobile/packages/shared/src/forms/noEmoji.ts, the same rule) and the servers refuse any that still come.
/// Emoji: every pictograph in U+1F000..U+1FFFF (emoji, flags, skin tones, cards), the emoji pictographs of the Basic
/// Multilingual Plane (Unicode Extended_Pictographic less © ® ™ ‼ ⁉ ℹ and the plain arrows), the variation selectors
/// U+FE0E/U+FE0F, the keycap mark U+20E3 and the tag characters U+E0000..U+E007F. Every Indian script, punctuation,
/// ₹ and the other symbols are text.
/// </summary>
public static class NoEmoji
{
    public const string Message = "Emojis and symbols are not allowed in the text. Please remove them and try again.";

    private static readonly (int From, int To)[] BmpPictographs =
    [
        (0x231a, 0x231b), (0x2328, 0x2328), (0x23cf, 0x23cf), (0x23e9, 0x23f3), (0x23f8, 0x23fa), (0x24c2, 0x24c2),
        (0x25aa, 0x25ab), (0x25b6, 0x25b6), (0x25c0, 0x25c0), (0x25fb, 0x25fe), (0x2600, 0x2604), (0x260e, 0x260e),
        (0x2611, 0x2611), (0x2614, 0x2615), (0x2618, 0x2618), (0x261d, 0x261d), (0x2620, 0x2620), (0x2622, 0x2623),
        (0x2626, 0x2626), (0x262a, 0x262a), (0x262e, 0x262f), (0x2638, 0x263a), (0x2640, 0x2640), (0x2642, 0x2642),
        (0x2648, 0x2653), (0x265f, 0x2660), (0x2663, 0x2663), (0x2665, 0x2666), (0x2668, 0x2668), (0x267b, 0x267b),
        (0x267e, 0x267f), (0x2692, 0x2697), (0x2699, 0x2699), (0x269b, 0x269c), (0x26a0, 0x26a1), (0x26a7, 0x26a7),
        (0x26aa, 0x26ab), (0x26b0, 0x26b1), (0x26bd, 0x26be), (0x26c4, 0x26c5), (0x26c8, 0x26c8), (0x26ce, 0x26cf),
        (0x26d1, 0x26d1), (0x26d3, 0x26d4), (0x26e9, 0x26ea), (0x26f0, 0x26f5), (0x26f7, 0x26fa), (0x26fd, 0x26fd),
        (0x2702, 0x2702), (0x2705, 0x2705), (0x2708, 0x270d), (0x270f, 0x270f), (0x2712, 0x2712), (0x2714, 0x2714),
        (0x2716, 0x2716), (0x271d, 0x271d), (0x2721, 0x2721), (0x2728, 0x2728), (0x2733, 0x2734), (0x2744, 0x2744),
        (0x2747, 0x2747), (0x274c, 0x274c), (0x274e, 0x274e), (0x2753, 0x2755), (0x2757, 0x2757), (0x2763, 0x2764),
        (0x2795, 0x2797), (0x27a1, 0x27a1), (0x27b0, 0x27b0), (0x27bf, 0x27bf), (0x2934, 0x2935), (0x2b05, 0x2b07),
        (0x2b1b, 0x2b1c), (0x2b50, 0x2b50), (0x2b55, 0x2b55), (0x3030, 0x3030), (0x303d, 0x303d), (0x3297, 0x3297),
        (0x3299, 0x3299),
    ];

    public static bool IsEmoji(int cp)
    {
        if (cp >= 0x1f000 && cp <= 0x1ffff) return true;
        if (cp == 0xfe0f || cp == 0xfe0e || cp == 0x20e3 || (cp >= 0xe0000 && cp <= 0xe007f)) return true;
        if (cp < 0x231a || cp > 0x3299) return false;
        int lo = 0, hi = BmpPictographs.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var (from, to) = BmpPictographs[mid];
            if (cp < from) hi = mid - 1;
            else if (cp > to) lo = mid + 1;
            else return true;
        }
        return false;
    }

    public static bool HasEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var rune in text.EnumerateRunes())
            if (IsEmoji(rune.Value)) return true;
        return false;
    }

    private const int MaxDepth = 10;
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    /// <summary>True when any string in the value holds emoji: the value itself, the properties of a request model,
    /// the items of a list or dictionary, the strings of a JSON element, at any depth. Files and streams are skipped.</summary>
    public static bool AnyEmoji(object? value) => Walk(value, 0, new HashSet<object>(ReferenceEqualityComparer.Instance), false);

    /// <summary>As <see cref="AnyEmoji"/>, but what is called a password is not looked at: one saved with emoji earlier must still
    /// sign in (<see cref="Http.PasswordPolicy"/> refuses a new one).</summary>
    public static bool AnyEmojiButPasswords(object? value) => Walk(value, 0, new HashSet<object>(ReferenceEqualityComparer.Instance), true);

    internal static bool IsPassword(string? name) => name?.Contains("password", StringComparison.OrdinalIgnoreCase) == true;

    private static bool Walk(object? value, int depth, HashSet<object> seen, bool passwords)
    {
        switch (value)
        {
            case null: return false;
            case string s: return HasEmoji(s);
            case JsonElement e: return WalkJson(e, depth, passwords);
            case Microsoft.AspNetCore.Http.IFormFile or Microsoft.AspNetCore.Http.IFormFileCollection or Stream or Delegate or Type or CancellationToken:
                return false;
        }
        if (depth >= MaxDepth) return false;
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is decimal or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid) return false;
        if (!type.IsValueType && !seen.Add(value)) return false;
        if (value is IDictionary dict)
        {
            foreach (DictionaryEntry entry in dict)
                if (Walk(entry.Key, depth + 1, seen, passwords) || !(passwords && IsPassword(entry.Key as string)) && Walk(entry.Value, depth + 1, seen, passwords)) return true;
            return false;
        }
        if (value is IEnumerable items)
        {
            foreach (var item in items)
                if (Walk(item, depth + 1, seen, passwords)) return true;
            return false;
        }
        var ns = type.Namespace ?? "";
        var pair = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>);
        if (!pair && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal) || ns.StartsWith("Microsoft.", StringComparison.Ordinal))) return false;
        foreach (var p in Properties.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToArray()))
        {
            if (passwords && IsPassword(p.Name)) continue;
            object? v;
            try { v = p.GetValue(value); }
            catch (TargetInvocationException) { continue; }
            if (Walk(v, depth + 1, seen, passwords)) return true;
        }
        return false;
    }

    private static bool WalkJson(JsonElement e, int depth, bool passwords)
    {
        if (depth >= MaxDepth) return false;
        switch (e.ValueKind)
        {
            case JsonValueKind.String: return HasEmoji(e.GetString());
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                    if (WalkJson(item, depth + 1, passwords)) return true;
                return false;
            case JsonValueKind.Object:
                foreach (var prop in e.EnumerateObject())
                    if (HasEmoji(prop.Name) || !(passwords && IsPassword(prop.Name)) && WalkJson(prop.Value, depth + 1, passwords)) return true;
                return false;
            default: return false;
        }
    }
}

/// <summary>
/// Every action the apps call, on the Mobile API and on the portals (registration, incentive schemes, payments: the controllers of
/// <see cref="LegacyMobileController"/>; 2026-12-30, rule 46: the portals had no check). A request whose bound arguments hold emoji
/// (see <see cref="NoEmoji"/>) is answered with the legacy failure body and its <see cref="NoEmoji.Message"/>, before anything is
/// saved. Runs after the device and sign-in filters, so those refusals come first.
/// 2026-12-30: status 200 as every other refusal, not 400: the apps show the message of a "0" answer, but only "HTTP 400 Bad
/// Request" for an error status.
/// The web pages' requests (2026-12-30, the user: "In all the text boxes, emojis should be refused"): the same message as a 400, which
/// the pages show; every request that saves (not GET), except the calls of other systems and the payment gateway, which come from no
/// text box ([IgnoreAntiforgeryToken]). The pages drop emoji as they are typed (frontend text-boxes/text-boxes.ts).
/// </summary>
public sealed class NoEmojiFilter : IAsyncActionFilter, IOrderedFilter
{
    public int Order => 1000;

    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.Controller is LegacyMobileController)
        {
            if (!context.ActionArguments.Values.Any(NoEmoji.AnyEmoji)) return next();
            context.Result = LegacyResults.Json(ServiceResponse.Fail(NoEmoji.Message));
            return Task.CompletedTask;
        }
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)
            || context.ActionDescriptor.EndpointMetadata.OfType<IgnoreAntiforgeryTokenAttribute>().Any()
            || !context.ActionArguments.Any(a => !NoEmoji.IsPassword(a.Key) && NoEmoji.AnyEmojiButPasswords(a.Value))) return next();
        context.Result = new ObjectResult(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = NoEmoji.Message })
        { StatusCode = StatusCodes.Status400BadRequest };
        return Task.CompletedTask;
    }
}
