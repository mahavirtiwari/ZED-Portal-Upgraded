using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-19 (security audit M-01): the punch's time is the phone's (<c>selfieMetadata.timeStamp</c>), so a punch could be
/// dated on any day. Two settings bound it against the server's clock, both unset by default (today's behaviour):
/// <list type="bullet">
/// <item><c>Mobile:Punch:MaxAheadMinutes</c>: a punch dated later than now plus this is refused (a phone clock set ahead).</item>
/// <item><c>Mobile:Punch:MaxAgeHours</c>: a punch dated earlier than now minus this is refused (an offline punch must reach the
/// server within this many hours; pick it longer than the longest time a visit may be without signal, e.g. 72).</item>
/// </list>
/// A time stamp the server cannot read is let through and logged (the apps always send the format below). The phone's GPS
/// position cannot be checked here: the units' site coordinates are not recorded, and only an app update can report a mock location.
/// </summary>
public static class PunchClock
{
    public const string WrongTime = "The date and time of your phone are not correct. Set them to automatic and punch again.";

    private static readonly string[] Formats = ["MMM dd, yyyy h:mm tt", "MMM d, yyyy h:mm tt", "MMM dd, yyyy hh:mm tt"];

    /// <summary>The phone's local time of a punch's time stamp, or null when it cannot be read.</summary>
    public static DateTime? Taken(string? timeStamp) =>
        !string.IsNullOrWhiteSpace(timeStamp) && DateTime.TryParseExact(timeStamp.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowInnerWhite, out var taken)
            ? taken : null;

    /// <summary>The refusal text for a punch taken at <paramref name="timeStamp"/> (the phone's local time), or null.</summary>
    public static string? Refusal(IConfiguration? config, string? timeStamp, DateTime now, ILogger log)
    {
        var ahead = config?.GetValue<int?>("Mobile:Punch:MaxAheadMinutes");
        var age = config?.GetValue<int?>("Mobile:Punch:MaxAgeHours");
        if (ahead is not > 0 && age is not > 0) return null;
        if (Taken(timeStamp) is not { } taken)
        {
            log.LogWarning("Punch time stamp {TimeStamp} could not be read; not checked against the server's clock", timeStamp);
            return null;
        }
        if (ahead is > 0 && taken > now.AddMinutes(ahead.Value)) return WrongTime;
        if (age is > 0 && taken < now.AddHours(-age.Value)) return WrongTime;
        return null;
    }
}
