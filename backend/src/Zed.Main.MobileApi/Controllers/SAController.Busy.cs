using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Http;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-11-21 (the product owner): an assessor does one onsite assessment at a time. Starting a unit's assessment in the app
/// (the daily attendance, the opening meeting) is refused while another onsite assessment allotted to the assessor (main's or
/// the Surveillance portal's) covers today with its days (its assessment date and the level's man-days,
/// <see cref="AssessorBusyDays"/>).
/// </summary>
public sealed partial class SAController
{
    /// <summary>
    /// The refusal when another onsite assessment of <paramref name="saId"/> covers <paramref name="day"/> (today when not given);
    /// null when free.
    /// </summary>
    private async Task<IActionResult?> BusyElsewhereAsync(string? saId, string? zedId, string? level, CancellationToken ct, DateTime? day = null)
    {
        if (string.IsNullOrWhiteSpace(saId)) return null;
        var today = day ?? DateTime.Today;
        var source = portal.System == PortalSystem.Surveillance ? AssessorBusyDays.SurveillanceSource : AssessorBusyDays.MainSource;
        var busy = await AssessorBusyDays.ForAsync(db, saId, today, today, source, zedId, level, log, ct);
        if (busy.Count == 0) return null;
        log.LogWarning("Assessor {SaId} refused to start {ZedId}/{Level}: busy with {Other}/{OtherLevel} ({Source}) on {Days}",
            saId, zedId, level, busy[0].ZedId, busy[0].Certification, busy[0].Source, busy[0].Days);
        return Fail(AssessorBusyDays.StartRefusal(busy[0]));
    }

    /// <summary>The punch selfie's day (the app stamps "MMM dd, yyyy h:mm a"); today when it cannot be read or lies ahead.</summary>
    public static DateTime PunchDay(string? timeStamp)
    {
        var today = DateTime.Today;
        if (string.IsNullOrWhiteSpace(timeStamp)) return today;
        string[] formats = ["MMM dd, yyyy h:mm tt", "MMM d, yyyy h:mm tt", "MMM dd, yyyy hh:mm tt"];
        return DateTime.TryParseExact(timeStamp.Trim(), formats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AllowInnerWhite, out var taken) && taken.Date <= today ? taken.Date : today;
    }

    private static bool IsPunchOut(string? attendanceType) =>
        string.Equals(attendanceType?.Trim(), "LOGOUT", StringComparison.OrdinalIgnoreCase);
}
