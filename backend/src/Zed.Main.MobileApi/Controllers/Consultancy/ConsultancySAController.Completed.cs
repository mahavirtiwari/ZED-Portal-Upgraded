using System.Globalization;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models.Consultancy;
using SaTeamMember = Zed.Main.MobileApi.Models.Assessor.SaTeamMember;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

public sealed partial class ConsultancySAController
{
    /// <summary>
    /// 2026-12-04 (approved): the "Completed" list of My cases, one page at a time. A consultant can have more than a hundred
    /// completed milestones; SA/Assessments keeps only those of the last <see cref="FinishedMonths"/> months (and at most 1000
    /// rows), so this list reads them from the server, <see cref="ConsultancyCompletedData.PageSize"/> per page, newest
    /// completed first, with the total. The milestones the consultant is on as lead or co-consultant
    /// (<see cref="ConsultancyAppData.Mine"/>) from the closing meeting (status 13) on, as SA/Reports (2026-12-04, the user: a milestone the CO sent back stays out until it is submitted again); the team is read for
    /// the page's rows only. Read-only: no report, no open.
    /// </summary>
    [HttpPost]
    [DeviceBound(App, "saId", TokenRequired = true)]
    public Task<IActionResult> CompletedCases(ConsultantCompletedRequest request, CancellationToken ct) => Guarded(nameof(CompletedCases), async () =>
    {
        if (await ConsultantRefusalAsync(nameof(CompletedCases), request.saId, ct) is { } refused) return refused;
        var saId = request.saId!.Trim();

        string? level = null;
        if (!string.IsNullOrWhiteSpace(request.level) && (level = ConsultancyCompletedData.Level(request.level)) is null) return Fail(InvalidDetails);
        if (request.year is { } y && y is < ConsultancyCompletedData.FirstYear or > ConsultancyCompletedData.LastYear) return Fail(InvalidDetails);
        var offset = ConsultancyCompletedData.Offset(request.offset, request.page);

        var filters = ConsultancyCompletedData.Filters(saId, request.search, request.year, level);
        var total = (await db.QuerySqlAsync<int>(ConsultancyCompletedData.CountSql, filters, ct)).FirstOrDefault();
        var rows = total > offset
            ? await db.QuerySqlAsync<ConsultancyCompletedData.CompletedRow>(ConsultancyCompletedData.PageSql,
                ConsultancyCompletedData.Page(filters, offset), ct)
            : [];
        var team = rows.Count == 0 ? []
            : await db.QuerySqlAsync<ConsultancyAppData.TeamRow>(ConsultancyCompletedData.TeamSql,
                new { Ids = new DbString { Value = ConsultancyCompletedData.IdList(rows), IsAnsi = false, Length = -1 } }, ct);
        var years = offset == 0
            ? (await db.QuerySqlAsync<int>(ConsultancyCompletedData.YearsSql, new { UserId = Ansi(saId) }, ct)).ToList()
            : null;

        return LegacyJson(new ConsultantCompletedResponse
        {
            status = "1",
            total = total,
            offset = offset,
            pageSize = ConsultancyCompletedData.PageSize,
            hasMore = offset + rows.Count < total,
            years = years,
            cases = rows.Select(r => ConsultancyCompletedData.Case(r, team, saId)).ToList(),
        });
    });
}

/// <summary>Queries and mapping of SA/CompletedCases (ZED_CONSULTANT; one MsmeCertifications row per milestone).</summary>
public static class ConsultancyCompletedData
{
    /// <summary>Rows per page (the app's "Load 20 more").</summary>
    public const int PageSize = 20;

    /// <summary>The years a filter may name (anything else is refused as invalid details).</summary>
    public const int FirstYear = 2000, LastYear = 2100;

    /// <summary>The furthest a page may start (a guard; no consultant comes near it).</summary>
    public const int MaxOffset = 100_000;

    /// <summary>The longest search text used (a ZED ID or a unit name).</summary>
    public const int MaxSearch = 100;

    /// <summary>
    /// 2026-12-21 (the user: a milestone the applicant rejected is back in the Consultant Organisation's quality check and "should
    /// not be visible in completed section"): it stays out of Completed until the Consultant Organisation completes it again (16),
    /// as the portal's HandholdingRejection.ReworkCondition (this API does not reference the portal).
    /// </summary>
    public const string Rework = "C.ApplicantRejectedOn IS NOT NULL AND C.CertificationStatus < 16";

    /// <summary>
    /// Finished for the consultant: the closing meeting is in (13) and the milestone is not back for more work; 2027-01-02 (row 130):
    /// a co-consultant's after their own final submission (<see cref="ConsultancyAppData.CoDone"/>).
    /// </summary>
    private const string Finished = "(C.CertificationStatus >= 13 AND NOT (C.CertificationStatus = 13 AND ISNULL(C.SendBackStatus, 0) = 1) AND NOT (" +
        Rework + ")) OR (" + ConsultancyAppData.CoDone + ")";

    /// <summary>The completed date: the milestone's status date (the last step), else its visit date (as SA/Reports orders).</summary>
    private const string CompletedOn = "ISNULL(C.CertificationStatusDate, C.AssessmentDate)";

    /// <summary>
    /// The consultant's milestones (<see cref="ConsultancyAppData.Mine"/>: lead or co-consultant, each searched by its own
    /// index) from the closing meeting on (status 13, as SA/Reports), with the optional level, year (of the completed date,
    /// as a range) and search (ZED ID, enterprise or unit name; LIKE with the wildcards escaped).
    /// </summary>
    private const string Filtered = ConsultancyAppData.Mine + """

        WHERE C.Certification IN (
        """ + ConsultancyAppData.Levels + """
        ) AND C.NcCount BETWEEN 1 AND 3 AND CHARINDEX('_', C.ZedId) = 0
          AND (
        """ + Finished + """
        )
          AND (@Level IS NULL OR C.Certification = @Level)
          AND (@YearFrom IS NULL OR (
        """ + CompletedOn + " >= @YearFrom AND " + CompletedOn + """
         < @YearTo))
          AND (@Search IS NULL OR C.ZedId LIKE @Search ESCAPE '\'
               OR EXISTS (SELECT 1 FROM dbo.Msme U WHERE U.ZedId = C.ZedId AND (U.EnterpriseName LIKE @Search ESCAPE '\' OR U.PUnitName LIKE @Search ESCAPE '\'))
               OR EXISTS (SELECT 1 FROM dbo.MsmeBasicInformation I WHERE I.ZedId = C.ZedId AND I.EnterpriseName LIKE @Search ESCAPE '\'))
        """;

    /// <summary>How many of the consultant's completed milestones match (all pages).</summary>
    public const string CountSql = "SELECT COUNT(*)" + Filtered + ";";

    /// <summary>
    /// One page, newest completed first: the page's ids first (OFFSET / FETCH on the lean filtered rows), then the unit, the
    /// lead and the unit's milestone statuses for those rows only.
    /// 2026-12-12: the EnterpriseName column, the apps' title of the unit, is the unit (plant) name chosen at registration, else the enterprise name.
    /// </summary>
    public const string PageSql = "WITH P AS (SELECT C.Id, " + CompletedOn + " AS CompletedDate" + Filtered + """

          ORDER BY CompletedDate DESC, C.Id DESC
          OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY)
        SELECT C.Id, C.ZedId, C.Certification, C.NcCount, C.CertificationStatus, C.CertificationStatusDate, C.AssessmentDate,
               C.BdsFromDate, C.BdsToDate, C.SendBackStatus, P.CompletedDate,
               C.SiteAssessorId, L.UserName AS LeadName, L.Email AS LeadEmail, L.MobileNo AS LeadMobile,
               COALESCE(NULLIF(LTRIM(RTRIM(M.PUnitName)), ''), B.EnterpriseName, M.EnterpriseName) AS EnterpriseName, M.PUnitName AS UnitName, M.PAddress AS Address,
               M.PDistrictName AS District, M.PStateName AS State,
               S.Milestone1Status, S.Milestone2Status, S.Milestone3Status, S.LatestMilestone
        FROM P
        INNER JOIN dbo.MsmeCertifications C ON C.Id = P.Id
        OUTER APPLY (SELECT TOP (1) EnterpriseName, PUnitName, PAddress, PDistrictName, PStateName FROM dbo.Msme WHERE ZedId = C.ZedId) M
        OUTER APPLY (SELECT TOP (1) EnterpriseName FROM dbo.MsmeBasicInformation WHERE ZedId = C.ZedId) B
        OUTER APPLY (SELECT TOP (1) UserName, Email, MobileNo FROM dbo.Users WHERE UserId = C.SiteAssessorId) L
        OUTER APPLY (SELECT MAX(CASE WHEN NcCount = 1 THEN CertificationStatus END) AS Milestone1Status,
                            MAX(CASE WHEN NcCount = 2 THEN CertificationStatus END) AS Milestone2Status,
                            MAX(CASE WHEN NcCount = 3 THEN CertificationStatus END) AS Milestone3Status,
                            MAX(NcCount) AS LatestMilestone
                     FROM dbo.MsmeCertifications WHERE ZedId = C.ZedId AND Certification = C.Certification AND NcCount BETWEEN 1 AND 3) S
        ORDER BY P.CompletedDate DESC, C.Id DESC;
        """;

    /// <summary>The co-consultants of the page's milestones only (@Ids: the page's MsmeCertifications ids as a JSON list).</summary>
    public const string TeamSql = """
        SELECT C.ZedId, C.Certification, C.NcCount, A.CoAssessorId, U.UserName, U.Email, U.MobileNo
        FROM OPENJSON(@Ids) WITH (Id int '$') P
        INNER JOIN dbo.MsmeCertifications C ON C.Id = P.Id
        INNER JOIN dbo.AllotedCoAssessors A ON A.ZedId = C.ZedId AND A.Certification = C.Certification AND A.NcCount = C.NcCount
        OUTER APPLY (SELECT TOP (1) UserName, Email, MobileNo FROM dbo.Users WHERE UserId = A.CoAssessorId) U
        ORDER BY A.Id;
        """;

    /// <summary>The years with a completed milestone of the consultant (the app's year chips), newest first.</summary>
    public const string YearsSql = "SELECT DISTINCT YEAR(" + CompletedOn + ") AS [Year]" + ConsultancyAppData.Mine + """

        WHERE C.Certification IN (
        """ + ConsultancyAppData.Levels + """
        ) AND C.NcCount BETWEEN 1 AND 3 AND CHARINDEX('_', C.ZedId) = 0
          AND (
        """ + Finished + """
        ) AND
        """ + " " + CompletedOn + """
         IS NOT NULL
        ORDER BY [Year] DESC;
        """;

    /// <summary>A row of <see cref="PageSql"/>; each property's type is its column's (int, datetime, varchar).</summary>
    public sealed class CompletedRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? NcCount { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public DateTime? BdsFromDate { get; init; }
        public DateTime? BdsToDate { get; init; }
        public int? SendBackStatus { get; init; }
        public DateTime? CompletedDate { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? LeadName { get; init; }
        public string? LeadEmail { get; init; }
        public string? LeadMobile { get; init; }
        public string? EnterpriseName { get; init; }
        public string? UnitName { get; init; }
        public string? Address { get; init; }
        public string? District { get; init; }
        public string? State { get; init; }
        public int? Milestone1Status { get; init; }
        public int? Milestone2Status { get; init; }
        public int? Milestone3Status { get; init; }
        public int? LatestMilestone { get; init; }
    }

    /// <summary>The level as stored (Bronze, Silver, Gold, ZEDX; "ZED-X" and any case accepted); null when unknown.</summary>
    public static string? Level(string? level)
    {
        var l = (level ?? "").Trim().Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        return new[] { "Bronze", "Silver", "Gold", "ZEDX" }.FirstOrDefault(x => string.Equals(x, l, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Where the page starts: the offset given, else (page - 1) × <see cref="PageSize"/>; never below 0 or past <see cref="MaxOffset"/>.</summary>
    public static int Offset(int? offset, int? page)
    {
        long start = offset ?? ((long)Math.Max(page ?? 1, 1) - 1) * PageSize;
        return (int)Math.Clamp(start, 0, MaxOffset);
    }

    /// <summary>The search as a LIKE pattern (contains), its wildcards escaped; null when empty.</summary>
    public static string? SearchPattern(string? search)
    {
        var s = (search ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.Length > MaxSearch) s = s[..MaxSearch];
        var escaped = new System.Text.StringBuilder(s.Length + 8);
        foreach (var c in s)
        {
            if (c is '\\' or '%' or '_' or '[') escaped.Append('\\');
            escaped.Append(c);
        }
        return "%" + escaped + "%";
    }

    private static DbString Ansi(string? value, int length) => new() { Value = value, IsAnsi = true, Length = length };

    /// <summary>The parameters of <see cref="CountSql"/> (and, with the page, <see cref="PageSql"/>).</summary>
    public static Filter Filters(string saId, string? search, int? year, string? level) => new(
        Ansi(saId, 50),
        Ansi(level, 50),
        year is { } y ? new DateTime(y, 1, 1, 0, 0, 0, DateTimeKind.Unspecified) : null,
        year is { } z ? new DateTime(z + 1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified) : null,
        Ansi(SearchPattern(search), 2 * MaxSearch + 2));

    public static PageFilter Page(Filter f, int offset) => new(f.UserId, f.Level, f.YearFrom, f.YearTo, f.Search, offset, PageSize);

    public sealed record Filter(DbString UserId, DbString Level, DateTime? YearFrom, DateTime? YearTo, DbString Search);

    public sealed record PageFilter(DbString UserId, DbString Level, DateTime? YearFrom, DateTime? YearTo, DbString Search, int Offset, int PageSize);

    /// <summary>The page's ids as the JSON list <see cref="TeamSql"/> reads.</summary>
    public static string IdList(IEnumerable<CompletedRow> rows) =>
        "[" + string.Join(",", rows.Select(r => r.Id.ToString(CultureInfo.InvariantCulture))) + "]";

    private static string? Iso(DateTime? d) => d?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The lead, then the milestone's co-consultants (each once), with names, e-mail and mobile.</summary>
    private static List<SaTeamMember> Team(CompletedRow r, IReadOnlyList<ConsultancyAppData.TeamRow> team)
    {
        var list = new List<SaTeamMember>
        {
            new() { assessorId = Clean(r.SiteAssessorId), name = Clean(r.LeadName), email = Clean(r.LeadEmail), mobile = Clean(r.LeadMobile), role = "Lead", userType = 1 },
        };
        foreach (var co in team.Where(t => Same(t.ZedId, r.ZedId) && Same(t.Certification, r.Certification) && t.NcCount == r.NcCount))
            if (Clean(co.CoAssessorId) is { } id && !list.Any(m => Same(m.assessorId, id)))
                list.Add(new SaTeamMember { assessorId = id, name = Clean(co.UserName), email = Clean(co.Email), mobile = Clean(co.MobileNo), role = "Co", userType = 2 });
        return list;
    }

    public static ConsultantCompletedCase Case(CompletedRow r, IReadOnlyList<ConsultancyAppData.TeamRow> team, string saId)
    {
        // The dashboard's stage and progress (the open meeting is in once the closing meeting is).
        var row = new ConsultancyAppData.CaseRow
        {
            NcCount = r.NcCount, CertificationStatus = r.CertificationStatus, SendBackStatus = r.SendBackStatus, OpenMeetingSubmitted = true,
            CoSubmitted = r.CertificationStatus < 13,
            Milestone1Status = r.Milestone1Status, Milestone2Status = r.Milestone2Status, Milestone3Status = r.Milestone3Status, LatestMilestone = r.LatestMilestone,
        };
        var (stage, label) = ConsultancyAppData.StageOf(row);
        var lead = Same(r.SiteAssessorId, saId);
        return new ConsultantCompletedCase
        {
            zedId = Clean(r.ZedId),
            certificationType = Clean(r.Certification),
            levelName = ConsultancyAppData.LevelName(r.Certification),
            enterpriseName = Clean(r.EnterpriseName),
            unitName = Clean(r.UnitName),
            address = Clean(r.Address),
            district = Clean(r.District),
            state = Clean(r.State),
            milestone = row.Milestone,
            milestoneLabel = ConsultancyAppData.MilestoneLabel(row.Milestone),
            visitFromDate = Iso(r.BdsFromDate),
            visitToDate = Iso(r.BdsToDate),
            assessmentDate = Iso(r.AssessmentDate),
            completedDate = Iso(r.CompletedDate),
            certificationStatus = row.Status,
            stage = stage,
            statusLabel = label,
            role = lead ? "Lead" : "Co",
            userType = lead ? 1 : 2,
            team = Team(r, team),
            milestones = ConsultancyAppData.Progress(row),
        };
    }
}
