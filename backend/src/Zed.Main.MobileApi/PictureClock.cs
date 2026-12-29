using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Filters;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;

namespace Zed.Main.MobileApi;

/// <summary>
/// 2026-12-30 (the user: a closing meeting's picture showed 7 PM while it reached the server at 4 PM): on the assessors' and
/// consultants' endpoints a request with a picture dated more than ten minutes ahead of India's time is refused before anything
/// is saved. The time printed on a picture is the phone's; the apps of this date take no picture while it can be wrong, this
/// holds for the older ones too. A picture dated earlier is not refused: a visit without internet is sent later, and the pages
/// show both times. A punch's time is in its own JSON (<see cref="PunchClock"/>, the same limit).
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class PictureClockAttribute : Attribute, IAsyncActionFilter, IOrderedFilter
{
    /// <summary>After the device and sign-in checks, the texts' and the emoji filters.</summary>
    public int Order => 1001;

    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var limit = PunchClock.MaxAheadMinutes(context.HttpContext.RequestServices.GetService<IConfiguration>());
        var now = PunchClock.IndiaNow;
        if (limit > 0 && context.ActionArguments.Values.SelectMany(a => PictureTimes.Of(a)).FirstOrDefault(t => t > now.AddMinutes(limit)) is { } ahead && ahead != default)
        {
            context.HttpContext.RequestServices.GetService<ILogger<PictureClockAttribute>>()?.LogWarning(
                "{Action}: a picture dated {Picture} refused at {Now}", context.ActionDescriptor.DisplayName, ahead, now);
            context.Result = LegacyResults.Json(ServiceResponse.Fail(Message(ahead, now)));
            return Task.CompletedTask;
        }
        return next();
    }

    public static string Message(DateTime picture, DateTime now) =>
        $"A picture shows {Text(picture)}, but the time now is {Text(now)}. Please set your phone's date, time and time zone to automatic, take the picture again and send it.";

    private static string Text(DateTime t) => t.ToString("dd MMM yyyy, h:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>
/// Every readable <c>timeStamp</c> of a request's own models, also in their lists and in a photo's details sent as JSON text
/// inside a form (except <c>selfieMetadata</c>, which the punch checks itself).
/// </summary>
internal static class PictureTimes
{
    private const int MaxDepth = 12;
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    public static IEnumerable<DateTime> Of(object? value, int depth = 0)
    {
        if (value is null or string || depth >= MaxDepth) yield break;
        if (value is IEnumerable items)
        {
            foreach (var item in items)
                foreach (var t in Of(item, depth + 1)) yield return t;
            yield break;
        }
        var type = value.GetType();
        if (type.Namespace?.StartsWith("Zed.", StringComparison.Ordinal) != true || type.IsEnum) yield break;
        foreach (var p in Properties.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && (!p.PropertyType.IsValueType || p.PropertyType.Namespace?.StartsWith("Zed.", StringComparison.Ordinal) == true)).ToArray()))
        {
            if (p.PropertyType == typeof(string))
            {
                var text = (string?)p.GetValue(value);
                if (string.Equals(p.Name, "timeStamp", StringComparison.OrdinalIgnoreCase))
                {
                    if (PunchClock.Taken(text) is { } taken) yield return taken;
                }
                else if (p.Name != "selfieMetadata" && text is not null && text.Contains("\"timeStamp\"", StringComparison.OrdinalIgnoreCase))
                    foreach (var t in OfJson(text)) yield return t;
                continue;
            }
            foreach (var t in Of(p.GetValue(value), depth + 1)) yield return t;
        }
    }

    private static List<DateTime> OfJson(string text)
    {
        var found = new List<DateTime>();
        try
        {
            using var json = JsonDocument.Parse(text);
            Walk(json.RootElement);
        }
        catch (JsonException) { /* not JSON: a typed text */ }
        return found;

        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array) foreach (var item in e.EnumerateArray()) Walk(item);
            else if (e.ValueKind == JsonValueKind.Object)
                foreach (var p in e.EnumerateObject())
                {
                    if (string.Equals(p.Name, "timeStamp", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                    {
                        if (PunchClock.Taken(p.Value.GetString()) is { } taken) found.Add(taken);
                    }
                    else Walk(p.Value);
                }
        }
    }
}
