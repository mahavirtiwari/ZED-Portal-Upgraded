using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-01 (the owner, option "Punch in/out on the web page"): a remote assessment has no SA app visit, so the lead assessor
/// punches in and out on this page. The punches go to dbo.ZedDailyAttendance like the app's (AttendanceType LOGIN / LOGOUT,
/// Timestamp as the app writes it, Comments "Remote assessment (web)", no selfie or location) and show in the Attendance tab
/// (<see cref="Staff.SiteReview.SiteAttendance"/>). The first round's final submit needs a punch-in and a punch-out of the lead.
/// <para>2026-12-01 (the user: "yes, same as main"): also the surveillance assessment held on the agency's meeting link (no app
/// visit either; ZED_SURVEILLANCE.dbo.ZedDailyAttendance since migration 0076). An onsite review, main's or a surveillance
/// onsite visit, keeps the assessor app's attendance.</para>
/// </summary>
public sealed partial class RemoteAssessmentController
{
    public const string PunchIn = "LOGIN";
    public const string PunchOut = "LOGOUT";
    internal const string WebPunchComment = "Remote assessment (web)";

    /// <summary>The lead's punches of today (by CreatedDate, the server's day).</summary>
    internal const string TodayPunchesSql =
        "SELECT UPPER(LTRIM(RTRIM(AttendanceType))) FROM dbo.ZedDailyAttendance " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND ConsultantId = @UserId AND FinancialAssistanceId IS NULL " +
        "AND CreatedDate >= CAST(GETDATE() AS date) AND CreatedDate < DATEADD(day, 1, CAST(GETDATE() AS date));";

    internal const string InsertPunchSql =
        "INSERT INTO dbo.ZedDailyAttendance (ZedId, Certification, ConsultantId, [Timestamp], CreatedDate, RefId, AttendanceType, Comments) " +
        "VALUES (@ZedId, @Certification, @UserId, @Stamp, GETDATE(), @RefId, @Type, @Comments);";

    /// <summary>
    /// A refusal when the lead assessor has no punch-in or no punch-out on this unit, else no row. 2026-12-24: only punches made
    /// since this application or surveillance round began count (an earlier round's stay under the same ZED ID).
    /// </summary>
    internal const string AttendanceCompleteSql = """
        SELECT CASE
            WHEN NOT EXISTS (SELECT 1 FROM dbo.ZedDailyAttendance A JOIN dbo.MsmeCertifications C ON C.ZedId = A.ZedId AND C.Certification = A.Certification
                             WHERE A.ZedId = @ZedId AND A.Certification = @Certification AND A.ConsultantId = C.SiteAssessorId
                               AND A.CreatedDate >= ISNULL(C.CreatedDate, '19000101') AND A.FinancialAssistanceId IS NULL AND UPPER(LTRIM(RTRIM(A.AttendanceType))) = 'LOGIN')
                THEN 'Please punch in on the Attendance tab.'
            WHEN NOT EXISTS (SELECT 1 FROM dbo.ZedDailyAttendance A JOIN dbo.MsmeCertifications C ON C.ZedId = A.ZedId AND C.Certification = A.Certification
                             WHERE A.ZedId = @ZedId AND A.Certification = @Certification AND A.ConsultantId = C.SiteAssessorId
                               AND A.CreatedDate >= ISNULL(C.CreatedDate, '19000101') AND A.FinancialAssistanceId IS NULL AND UPPER(LTRIM(RTRIM(A.AttendanceType))) = 'LOGOUT')
                THEN 'Please punch out on the Attendance tab before the final submit.'
        END AS ErrorMessage;
        """;

    public sealed record PunchRequest(string? Type);

    /// <summary>The lead assessor punches in (once a day) or out (after that day's punch-in, once).</summary>
    [HttpPost("attendance")]
    public async Task<ActionResult<MessageResponse>> Punch(string zedId, string certification, PunchRequest req, CancellationToken ct)
    {
        var type = req.Type?.Trim().ToUpperInvariant();
        if (type is not (PunchIn or PunchOut)) return this.Problem400("Invalid request.");
        var (level, record, error) = await ForAssessor(zedId, certification, ct);
        if (error is not null) return error;
        if (OnsiteReview(record!)) return this.Problem400("Attendance of this assessment is recorded in the assessor app.");

        var args = new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), UserId = AssessmentInput.Ansi(UserId) };
        var today = await db.QuerySqlAsync<string?>(TodayPunchesSql, args, ct);
        if (type == PunchIn && today.Contains(PunchIn)) return this.Problem400("You have already punched in today.");
        if (type == PunchOut && !today.Contains(PunchIn)) return this.Problem400("Please punch in first.");
        if (type == PunchOut && today.Contains(PunchOut)) return this.Problem400("You have already punched out today.");

        var now = DateTime.Now;
        await db.ExecuteSqlAsync(InsertPunchSql, new
        {
            args.ZedId, args.Certification, args.UserId,
            Stamp = AssessmentInput.Ansi(now.ToString("MMM dd, yyyy h:mm tt", CultureInfo.InvariantCulture)),
            RefId = AssessmentInput.Ansi(now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)),
            Type = AssessmentInput.Ansi(type),
            Comments = AssessmentInput.Ansi(WebPunchComment, 4000),
        }, ct);
        log.LogInformation("Assessor {UserId} punched {Type} on the remote assessment of {ZedId} {Certification}", UserId, type, zedId, level);
        return new MessageResponse(type == PunchIn ? "Punched in." : "Punched out.");
    }
}
