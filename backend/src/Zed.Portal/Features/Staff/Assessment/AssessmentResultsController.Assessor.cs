using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-01 (the user, Assessor → Assessment completed: "introduce option of DA completed, SA completed, both to identify which
/// cases has been completed by the assessor at what level"). The assessor's Completed list on main is no longer
/// SP_MONITORING_GET_LIST_PAGINATION's (it lists certified records only, status 16 or a certified 6, so a case the assessor finished
/// as desktop assessor and that moved on to its visit was not listed, and the list showed 0 rows for an assessor with finished
/// desktop assessments). It is every record of the assessor whose own part is done:
/// <list type="bullet">
/// <item>DA: the desktop assessor of the record (DesktopAssessorId), and the record past the desktop stage: the desktop final
/// submit without an NC (5 desktop review, 6 desktop done or certified at the desktop), the visit's statuses after it (7, 8, 9,
/// 13, 14, 15, 16) or rejected after the last NC round (7 / 17). Not while the desktop assessment or its NC is open (3, 4).</item>
/// <item>SA: the site assessor or the co-assessor of the record, and the site assessment final-submitted (15 agency review,
/// 16 certified, 17 rejected after the last NC round); the co-assessor also once their own "Final Submit" of the SA app is in
/// (Meetings), before the lead closes the visit. Not while the site NC is open (14).</item>
/// </list>
/// Rejected records (99, the rejected copies) stay on the Rejected list. Each row says which part(s) the assessor completed
/// (<c>CompletedAs</c>: DA, SA or Both); the <c>completedAs</c> filter picks DA only, SA only or both; the counts give the three.
/// The completion dates are the assessor's own: the last desktop final submit (AssessorComments 'DA'), the site final submit
/// (AssessorComments 'SA') or the co-assessor's own SA app final submit.
/// </summary>
public sealed partial class AssessmentResultsController
{
    /// <summary>The <c>completedAs</c> filter's values: DA only, SA only, both.</summary>
    internal static readonly string[] CompletedAsValues = ["DA", "SA", "Both"];

    /// <summary>
    /// Every record of the assessor at a status where one of its parts can be done (the parts are told apart in <see cref="DaDone"/>
    /// and <see cref="SaDone"/>), with the list's filters. An assessor has at most some hundreds of records, so the rows are read
    /// whole and paged here. The unit's ZED ID as the procedure (the record's own without a rejected copy's suffix).
    /// </summary>
    internal const string AssessorCompletedSql = """
        SELECT M.ZedId, P.ZedId AS RejectedZedId, P.Certification,
            CASE WHEN P.Certification = 'Silver' AND P.RestrictMail = 'Gold Certified' THEN 'Gold Certified' ELSE P.CertificationPhase END AS CertificationPhase,
            M.PUnitName, CONCAT(M.PAddress, ', ', M.PDistrictName, ', ', M.PStateName, ', ', M.PPin) AS UnitAddress, M.PDistrictName, M.PStateName,
            P.ModeOfAssessment, U.UserName AS AgencyName, P.CertificationBodyUserId,
            UA.UserName AS DesktopAssessorName, P.DesktopAssessorId, UL.UserName AS SiteAssessorName, P.SiteAssessorId, UC.UserName AS CoAssessorName, P.CoAssessorId,
            P.DesktopAcceptOrRejectDate, P.AssessmentDate, P.CertificationStatus, P.CertificationStatusDate, P.FirstSurveDueDate, M.SameUdyamAddress,
            P.ReasonForRejection, M.CreatedDate AS UnitCreatedDate, P.DaCertificateNo, P.SaCertificateNo,
            DA.At AS DaSubmittedAt, SA.At AS SaSubmittedAt, MT.At AS OwnSaSubmittedAt
        FROM dbo.MsmeCertifications P
        INNER JOIN dbo.Msme M ON M.ZedId = REPLACE(REPLACE(REPLACE(P.ZedId, CONCAT('_D_', P.Id), ''), CONCAT('_R_', P.Id), ''), '_D', '')
        LEFT JOIN dbo.Users U ON U.UserId = P.CertificationBodyUserId
        LEFT JOIN dbo.Users UA ON UA.UserId = P.DesktopAssessorId
        LEFT JOIN dbo.Users UL ON UL.UserId = P.SiteAssessorId
        LEFT JOIN dbo.Users UC ON UC.UserId = P.CoAssessorId
        OUTER APPLY (SELECT MAX(C.CertificationStatusDate) AS At FROM dbo.AssessorComments C
                     WHERE C.ZedId = P.ZedId AND C.Certification = P.Certification AND C.AssessmentType = 'DA') DA
        OUTER APPLY (SELECT MAX(C.CertificationStatusDate) AS At FROM dbo.AssessorComments C
                     WHERE C.ZedId = P.ZedId AND C.Certification = P.Certification AND C.AssessmentType = 'SA') SA
        OUTER APPLY (SELECT MAX(G.CreatedDate) AS At FROM dbo.Meetings G
                     WHERE G.ZedId = P.ZedId AND G.CertificationType = P.Certification AND G.AssessorId = @UserId AND G.MeetingType = 'Final Submit') MT
        WHERE (P.DesktopAssessorId = @UserId OR P.SiteAssessorId = @UserId OR P.CoAssessorId = @UserId)
            AND P.CertificationStatus IN (5, 6, 7, 8, 9, 13, 14, 15, 16, 17)
            AND (@State IS NULL OR M.StateId = @State)
            AND (@Level IS NULL OR P.Certification = @Level)
            AND (@Size IS NULL OR M.EnterpriseTypee = @Size)
            AND (@ZedId IS NULL OR M.ZedId LIKE @ZedId + '%')
            AND (@UnitName IS NULL OR M.PUnitName LIKE '%' + @UnitName + '%')
            AND (@Udyam IS NULL OR EXISTS (SELECT 1 FROM dbo.MsmeBasicInformation B WHERE B.ZedId = M.ZedId AND B.UdyogAadharNo LIKE '%' + @Udyam + '%'))
        ORDER BY P.CertificationStatusDate DESC, P.Id DESC;
        """;

    /// <summary>A row of <see cref="AssessorCompletedSql"/> (the column types as the tables have them).</summary>
    public sealed record AssessorRow(
        string? ZedId, string? RejectedZedId, string? Certification, string? CertificationPhase, string? PUnitName, string? UnitAddress,
        string? PDistrictName, string? PStateName, string? ModeOfAssessment, string? AgencyName, string? CertificationBodyUserId,
        string? DesktopAssessorName, string? DesktopAssessorId, string? SiteAssessorName, string? SiteAssessorId, string? CoAssessorName,
        string? CoAssessorId, DateTime? DesktopAcceptOrRejectDate, DateTime? AssessmentDate, int? CertificationStatus,
        DateTime? CertificationStatusDate, DateTime? FirstSurveDueDate, int? SameUdyamAddress, string? ReasonForRejection,
        DateTime? UnitCreatedDate, string? DaCertificateNo, string? SaCertificateNo, DateTime? DaSubmittedAt, DateTime? SaSubmittedAt,
        DateTime? OwnSaSubmittedAt);

    /// <summary>The statuses after the desktop final submit (without an NC open): 5, 6, the visit's, rejected after the NC rounds.</summary>
    private static readonly int[] PastDesktop = [5, 6, 7, 8, 9, 13, 14, 15, 16, 17];

    /// <summary>The statuses after the site assessment's final submit: agency review, certified, rejected after the NC rounds.</summary>
    private static readonly int[] PastSite = [15, 16, 17];

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static bool DaDone(AssessorRow r, string userId) =>
        Same(r.DesktopAssessorId, userId) && r.CertificationStatus is { } s && PastDesktop.Contains(s);

    internal static bool SaDone(AssessorRow r, string userId) =>
        (Same(r.SiteAssessorId, userId) || Same(r.CoAssessorId, userId)) && r.CertificationStatus is { } s &&
        (PastSite.Contains(s) || (Same(r.CoAssessorId, userId) && s != 14 && r.OwnSaSubmittedAt is not null));

    /// <summary>"DA", "SA" or "Both": the parts of the record the assessor completed (null: none yet).</summary>
    internal static string? CompletedAs(AssessorRow r, string userId) => (DaDone(r, userId), SaDone(r, userId)) switch
    {
        (true, true) => "Both",
        (true, false) => "DA",
        (false, true) => "SA",
        _ => null,
    };

    /// <summary>A LIKE pattern's text taken literally ([, % and _ escaped).</summary>
    private static string? Literal(string? text) => text?.Replace("[", "[[]", StringComparison.Ordinal)
        .Replace("%", "[%]", StringComparison.Ordinal).Replace("_", "[_]", StringComparison.Ordinal);

    /// <summary>The assessor's records with a completed part (each with its <see cref="CompletedAs"/>), every filter but completedAs.</summary>
    private async Task<List<(AssessorRow Row, string As)>> AssessorRowsAsync(
        string? state, string? level, string? size, string? searchBy, string? search, CancellationToken ct)
    {
        var text = Literal(search);
        var rows = await db.QuerySqlAsync<AssessorRow>(AssessorCompletedSql, new
        {
            UserId = AssessmentInput.Ansi(UserId),
            State = state is null ? (int?)null : int.Parse(state, CultureInfo.InvariantCulture),
            Level = AssessmentInput.Ansi(level),
            Size = AssessmentInput.Ansi(size),
            ZedId = AssessmentInput.Ansi(text is not null && searchBy is null or "Zed Id" ? text : null, 200),
            Udyam = AssessmentInput.Ansi(text is not null && searchBy == "Udyam Number" ? text : null, 200),
            UnitName = AssessmentInput.Ansi(text is not null && searchBy == "Unit Name" ? text : null, 200),
        }, ct);
        var user = UserId;
        return [.. rows.Select(r => (Row: r, As: CompletedAs(r, user))).Where(x => x.As is not null).Select(x => (x.Row, x.As!))];
    }

    private static bool Wanted(string completedAs, string? filter) => filter is null || filter == completedAs;

    private static string? Day(DateTime? d) => d?.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>A row as the list's other rows (the procedure's columns and formats), with CompletedAs.</summary>
    private static Dictionary<string, object?> AssessorListRow(AssessorRow r, string completedAs, int rowNumber, string userId)
    {
        var today = DateTime.UtcNow.AddMinutes(330).Date;
        var desk = completedAs is "DA" or "Both";
        var site = completedAs is "SA" or "Both";
        // The lead's site assessment ends with the site final submit; the co-assessor's with their own final submit in the SA app.
        var siteDone = Same(r.SiteAssessorId, userId) ? r.SaSubmittedAt ?? r.OwnSaSubmittedAt : r.OwnSaSubmittedAt ?? r.SaSubmittedAt;
        return new Dictionary<string, object?>
        {
            ["RowNumber"] = rowNumber,
            ["ZedId"] = r.ZedId?.Trim(),
            ["RejectedZedId"] = r.RejectedZedId?.Trim(),
            ["Certification"] = r.Certification?.Trim(),
            ["CertificationPhase"] = r.CertificationPhase,
            ["PUnitName"] = r.PUnitName,
            ["UnitAddress"] = r.UnitAddress,
            ["ModeOfAssessment"] = r.ModeOfAssessment,
            ["AgencyName"] = r.AgencyName,
            ["CertificationBodyUserId"] = r.CertificationBodyUserId,
            ["DesktopAssessorName"] = r.DesktopAssessorName,
            ["DesktopAssessorId"] = r.DesktopAssessorId,
            ["SiteAssessorName"] = r.SiteAssessorName,
            ["SiteAssessorId"] = r.SiteAssessorId,
            ["CoAssessorName"] = r.CoAssessorName,
            ["CoAssessorId"] = r.CoAssessorId,
            // The page shows the desktop line for "D" and the site line for "S": the parts this assessor completed.
            ["DeskAssessment"] = desk ? "D" : "",
            ["SiteAssessment"] = site ? "S" : "",
            ["CompletedAs"] = completedAs,
            ["DocVerifiAllot"] = Day(r.DesktopAcceptOrRejectDate),
            ["ScheduledOn"] = Day(r.AssessmentDate),
            ["DesktopVerificationCompleted"] = desk ? Day(r.DaSubmittedAt) : null,
            ["CompletedOn"] = site ? Day(siteDone) : null,
            ["SaAssessmentDate"] = Day(r.AssessmentDate),
            ["CertificationStatusDate"] = Day(r.CertificationStatusDate),
            ["FirstSurveDueDate"] = Day(r.FirstSurveDueDate),
            ["SameUdyamAddress"] = r.SameUdyamAddress,
            ["CertificationStatus"] = r.CertificationStatus,
            ["PledgePath"] = r.UnitCreatedDate is { } c && c.Date < today ? "Certifications" : "Certificates",
            ["CertificationPath"] = r.CertificationStatusDate is { } s && s.Date < today ? "Certifications" : "Certificates",
            ["ReasonForRejection"] = r.ReasonForRejection,
            ["PDistrictName"] = r.PDistrictName,
            ["PStateName"] = r.PStateName,
        };
    }
    // ---- Surveillance ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// 2026-12-01 (the user: "yes, same as main", as 4be7baa4): a surveillance assessor's Completed list is every assessment of
    /// its own that it submitted, also before the agency's review. SP_MONITORING_GET_LIST's status 6 (Bronze 6, Silver/Gold 16)
    /// only had the completed ones. Added: at the agency's quality check (its status 5: 5 and 15), rejected after the last NC
    /// round (its status 7: 7 and 17), and a co-assessor's own "Final Submit" in the assessor app before the lead closes the
    /// visit (13, dbo.Meetings). A surveillance has one assessor part (Bronze desktop, Silver/Gold site), so no DA / SA filter.
    /// </summary>
    private bool ForSurveillanceAssessorList => host.System == PortalSystem.Surveillance && IsRole(UserRole.DesktopAssessor);

    /// <summary>The surveillances whose own "Final Submit" the assessor made in the app (the co-assessor's, before the lead's).</summary>
    internal const string OwnSurveillanceSubmitsSql =
        "SELECT DISTINCT ZedId, CertificationType AS Certification FROM dbo.Meetings WHERE AssessorId = @UserId AND MeetingType = 'Final Submit';";

    public sealed record OwnSubmit(string? ZedId, string? Certification);

    /// <summary>
    /// A completed surveillance, as the procedure's status 6. 2026-12-18 (Admin review): by the record, not the level's name: 16
    /// after the visit (every level, Bronze too), or 6 with its desktop number (a round on the old Bronze desktop steps).
    /// </summary>
    internal static bool SurveillanceCompleted(IDictionary<string, object?> r) =>
        int.TryParse(r.Text("CertificationStatus"), out var s) && (s == 16 || s == 6 && r.Text("DaCertificateNo").Trim().Length > 0);

    private async Task<IReadOnlyList<IDictionary<string, object?>>> SurveillanceAssessorRowsAsync(
        string? state, string? level, string? size, string? gender, CancellationToken ct)
    {
        var completed = await MonitoringListAsync(CompletedStatus, state, level, size, gender, ct);
        var review = await MonitoringListAsync(5, state, level, size, gender, ct);
        var rejected = await MonitoringListAsync(7, state, level, size, gender, ct);
        var open = await MonitoringListAsync(3, state, level, size, gender, ct);
        static string Key(string? zedId, string? level) => $"{zedId?.Trim()}|{level?.Trim()}".ToUpperInvariant();
        var me = UserId;
        var own = open.Any(r => r.Text("CertificationStatus") == "13" && Same(r.Text("CoAssessorId"), me))
            ? (await db.QuerySqlAsync<OwnSubmit>(OwnSurveillanceSubmitsSql, new { UserId = AssessmentInput.Ansi(me) }, ct))
                .Select(o => Key(o.ZedId, o.Certification)).ToHashSet()
            : [];
        var coSubmitted = open.Where(r => r.Text("CertificationStatus") == "13" && Same(r.Text("CoAssessorId"), me)
            && own.Contains(Key(r.Text("ZedId"), r.Text("Certification"))));
        return [.. completed.Concat(review).Concat(rejected).Concat(coSubmitted)
            .DistinctBy(r => r.Text("Id") is { Length: > 0 } id ? id : Key(r.Text("RejectedZedId"), r.Text("Certification")))
            .OrderByDescending(r => Day(r, "CertificationStatusDate") ?? DateOnly.MinValue)];
    }
}
