using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-19 (security audit M-01): the punch's time is the phone's (<c>selfieMetadata.timeStamp</c>), so a punch could be
/// dated on any day. Two settings bound it against the server's clock:
/// <list type="bullet">
/// <item><c>Mobile:Punch:MaxAheadMinutes</c>: a punch dated later than now plus this is refused (a phone clock set ahead). 2026-12-30:
/// 10 when not set, 0 = no check; the same limit holds for every picture of a visit (<see cref="PictureClockAttribute"/>).</item>
/// <item><c>Mobile:Punch:MaxAgeHours</c>: a punch dated earlier than now minus this is refused (an offline punch must reach the
/// server within this many hours; unset = no check; pick it longer than the longest time a visit may be without signal, e.g. 72).</item>
/// </list>
/// A time stamp the server cannot read is let through and logged (the apps always send the format below). The phone's GPS
/// position cannot be checked here: the units' site coordinates are not recorded, and only an app update can report a mock location.
/// </summary>
public static class PunchClock
{
    public const string WrongTime = "The date and time of your phone are not correct. Set them to automatic and punch again.";

    /// <summary>How far ahead of the server's clock a picture or a punch may be dated (the user, 2026-12-30: 10 minutes).</summary>
    public const int DefaultMaxAheadMinutes = 10;

    public static int MaxAheadMinutes(IConfiguration? config) => config?.GetValue<int?>("Mobile:Punch:MaxAheadMinutes") ?? DefaultMaxAheadMinutes;

    /// <summary>The time in India now, whatever the server's own time zone.</summary>
    public static DateTime IndiaNow => DateTime.UtcNow.AddMinutes(330);

    private static readonly string[] Formats = ["MMM dd, yyyy h:mm tt", "MMM d, yyyy h:mm tt", "MMM dd, yyyy hh:mm tt"];

    /// <summary>The phone's local time of a punch's time stamp, or null when it cannot be read.</summary>
    public static DateTime? Taken(string? timeStamp) =>
        !string.IsNullOrWhiteSpace(timeStamp) && DateTime.TryParseExact(timeStamp.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowInnerWhite, out var taken)
            ? taken : null;

    /// <summary>The refusal text for a punch taken at <paramref name="timeStamp"/> (the phone's local time), or null.</summary>
    public static string? Refusal(IConfiguration? config, string? timeStamp, DateTime now, ILogger log)
    {
        int? ahead = MaxAheadMinutes(config);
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
