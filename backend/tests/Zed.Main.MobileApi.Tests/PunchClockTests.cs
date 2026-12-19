using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Main.MobileApi.Controllers;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-19 (security audit M-01): the punch's phone time against the server's clock, only when the settings are set.</summary>
public sealed class PunchClockTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0);

    private static string? Check(string? stamp, int? ahead = null, int? age = null)
    {
        var settings = new Dictionary<string, string?>();
        if (ahead is not null) settings["Mobile:Punch:MaxAheadMinutes"] = ahead.ToString();
        if (age is not null) settings["Mobile:Punch:MaxAgeHours"] = age.ToString();
        return PunchClock.Refusal(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), stamp, Now, NullLogger.Instance);
    }

    [Fact]
    public void Unset_checks_nothing()
    {
        Assert.Null(Check("Dec 25, 2027 9:00 AM"));
        Assert.Null(Check("Jan 01, 2020 9:00 AM"));
    }

    [Fact]
    public void A_punch_dated_ahead_or_too_old_is_refused()
    {
        Assert.Equal(PunchClock.WrongTime, Check("Dec 19, 2026 4:00 PM", ahead: 10));
        Assert.Null(Check("Dec 19, 2026 3:05 PM", ahead: 10));
        Assert.Equal(PunchClock.WrongTime, Check("Dec 15, 2026 3:00 PM", age: 72));
        Assert.Null(Check("Dec 17, 2026 3:00 PM", age: 72));
        // A stamp that cannot be read is let through (logged).
        Assert.Null(Check("yesterday", ahead: 10, age: 72));
    }
}
