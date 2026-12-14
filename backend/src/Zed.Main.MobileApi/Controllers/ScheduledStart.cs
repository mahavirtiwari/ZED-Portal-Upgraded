using System.Globalization;
using Dapper;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-14 (the user: "I have allocated milestone to consultant start on tomorrow ... but I am able to start today. Check this
/// and fix for all the milestones, all the apps"): a visit starts on its scheduled date (dbo.MsmeCertifications.AssessmentDate,
/// the date given at allotment: the consultant's milestone, the assessor's onsite / surveillance visit), not before. The
/// punch-in (attendance LOGIN) and the opening meeting are refused before that day, in the ZED Consultant and ZED SA apps;
/// the apps lock their steps with the same words. The date is compared on the database server's day (GETDATE()), as the
/// attendance rules do. A case without a date is not held.
/// </summary>
public static class ScheduledStart
{
    /// <summary>The scheduled date of the case when it is still ahead (no row: today or earlier, or no date).</summary>
    public const string AheadSql = """
        SELECT TOP (1) AssessmentDate AS ScheduledFor FROM dbo.MsmeCertifications WITH (NOLOCK)
        WHERE ZedId = @ZedId AND Certification = @Certification AND AssessmentDate IS NOT NULL
          AND CAST(AssessmentDate AS date) > CAST(GETDATE() AS date)
        ORDER BY NcCount DESC;
        """;

    public const string NotYet = "This visit is scheduled for {0}. You can start it on that day.";

    public sealed class AheadRow
    {
        public DateTime? ScheduledFor { get; init; }
    }

    public static string Text(DateTime scheduledFor) =>
        string.Format(CultureInfo.InvariantCulture, NotYet, scheduledFor.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));

    /// <summary>The refusal when the case's scheduled date is still ahead, else null.</summary>
    public static async Task<string?> RefusalAsync(ISqlExecutor db, string? zedId, string? certification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(certification)) return null;
        var rows = await db.QuerySqlAsync<AheadRow>(AheadSql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct);
        return rows.FirstOrDefault()?.ScheduledFor is { } d ? Text(d) : null;
    }

    /// <summary>A punch-in (not a punch-out) starts the day's work.</summary>
    public static bool IsPunchIn(string? attendanceType) => string.Equals(attendanceType?.Trim(), "LOGIN", StringComparison.OrdinalIgnoreCase);
}
