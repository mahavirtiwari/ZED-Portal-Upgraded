using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Filters;
using Zed.Core.Data;

namespace Zed.Main.MobileApi;

/// <summary>
/// 2026-12-24 (the user: no Hindi letters in the database; "if I am saying Mera, you type MERA"): the text the apps send with its Hindi
/// words in English letters (<see cref="HindiRoman"/>). The apps write spoken Hindi that way themselves; this is for an app of an older
/// version and for text typed on a Hindi keyboard, which the varchar columns stored as "?". Passwords and tokens stay as sent.
/// </summary>
public static class EnglishLetters
{
    private const int MaxDepth = 10;
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    /// <summary>The value with its text converted: a string anew, a request model, list or dictionary changed in place.</summary>
    public static object? Convert(object? value) => Walk(value, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static object? Walk(object? value, int depth, HashSet<object> seen)
    {
        switch (value)
        {
            case null: return null;
            case string s: return HindiRoman.Convert(s);
            case JsonElement e: return Json(e);
            case IFormFile or IFormFileCollection or Stream or Delegate or Type or CancellationToken: return value;
        }
        var type = value.GetType();
        if (depth >= MaxDepth || type.IsValueType || !seen.Add(value)) return value;
        if (value is IDictionary { IsReadOnly: false } dict)
        {
            foreach (var key in dict.Keys.Cast<object>().ToList())
                if (!Secret(key as string) && Walk(dict[key], depth + 1, seen) is { } changed && !Equals(changed, dict[key])) dict[key] = changed;
            return value;
        }
        if (value is IList { IsReadOnly: false } list || value is Array && (list = (IList)value) is not null)
        {
            for (var i = 0; i < list.Count; i++)
                if (Walk(list[i], depth + 1, seen) is { } changed && !Equals(changed, list[i])) list[i] = changed;
            return value;
        }
        if (value is IEnumerable items)
        {
            foreach (var item in items) Walk(item, depth + 1, seen);
            return value;
        }
        var ns = type.Namespace ?? "";
        if (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal) || ns.StartsWith("Microsoft.", StringComparison.Ordinal)) return value;
        foreach (var p in Properties.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !Secret(p.Name)).ToArray()))
        {
            object? before;
            try { before = p.GetValue(value); }
            catch (TargetInvocationException) { continue; }
            var after = Walk(before, depth + 1, seen);
            if (p.CanWrite && after is not null && !ReferenceEquals(before, after) && !Equals(before, after)) p.SetValue(value, after);
        }
        return value;
    }

    /// <summary>The same element when it holds no Hindi.</summary>
    private static object Json(JsonElement e)
    {
        if (e.ValueKind is not (JsonValueKind.String or JsonValueKind.Array or JsonValueKind.Object)) return e;
        var raw = e.GetRawText();
        if (!HindiRoman.Has(raw) && !raw.Contains("\\u", StringComparison.Ordinal)) return e;
        return JsonSerializer.SerializeToElement(Node(JsonNode.Parse(raw)));
    }

    private static JsonNode? Node(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue v when v.TryGetValue<string>(out var s): return JsonValue.Create(HindiRoman.Convert(s));
            case JsonArray a:
                var list = new JsonArray();
                foreach (var item in a) list.Add(Node(item?.DeepClone()));
                return list;
            case JsonObject o:
                var obj = new JsonObject();
                foreach (var (key, item) in o) obj[key] = Secret(key) ? item?.DeepClone() : Node(item?.DeepClone());
                return obj;
            default: return node?.DeepClone();
        }
    }

    private static bool Secret(string? name) =>
        name is not null && (name.Contains("password", StringComparison.OrdinalIgnoreCase) || name.Contains("token", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Every action of this API, after binding and before <see cref="NoEmojiFilter"/> (see <see cref="EnglishLetters"/>).</summary>
public sealed class EnglishLettersFilter : IAsyncActionFilter, IOrderedFilter
{
    public int Order => 900;

    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var (name, value) in context.ActionArguments.ToList())
            if (value is not null && !name.Contains("password", StringComparison.OrdinalIgnoreCase)) context.ActionArguments[name] = EnglishLetters.Convert(value);
        return next();
    }
}
