using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Search;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// Completed and rejected certifications (Views/Assessment/Completed.cshtml and Rejected.cshtml). Port of
/// AssessmentController.GetCompletedList (SP_MONITORING_GET_LIST_PAGINATION with Status 6 / 99). The legacy
/// action had no authorisation; the procedure itself limits the rows by the user's role (master admin all,
/// agency its own, assessor the ones it assessed), with UserId from the sign-in cookie.
/// <para>
/// Consultancy ("Consultancy Completed") and Surveillance ("Completed / Rejected Surveillance") have no paginated
/// procedure: their pages called Monitoring/GetList (SP_MONITORING_GET_LIST, all rows of the status), so the search
/// and paging are done here on that list, and the response has the same shape. Consultancy rows are milestones
/// (NcCount) with the milestone-report and recommended-technology columns; Consultancy has no Rejected list.
/// Surveillance rows add SurveillanceNo; its Completed page also had a Gender filter (the procedure's @Gender), and its one
/// Search box matched any column of the rows (<c>JSON.stringify(row).indexOf(text)</c>), so searchBy is ignored there.
/// </para>
/// <para>
/// Completed rows carry ReasonForRejection (all three procedures return it): the old Completed pages coloured those rows red.
/// Rejected rows carry it too (2026-11-17, approved redesign: the "Reason for rejection" column).
/// </para>
/// <para>
/// 2026-11-18 (the user: staff pages 'not aligned with SVG files'): <c>completed/counts</c> and <c>rejected/counts</c>, the designs'
/// count cards (staff-11: completed, certified this month, surveillance due in 90 days, duplicates flagged; staff-12: rejected,
/// waiting to be re-allotted, re-allotted), worked out from every row of the same filter (the list itself stays paged).
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[Route("api/staff/assessment")]
[StaffRoles(UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor)]
public sealed partial class AssessmentResultsController(ISqlExecutor db, PortalHost host, ILogger<AssessmentResultsController> log) : StaffApiController
{
    private static readonly string[] Fields =
    [
        "RowNumber", "ZedId", "RejectedZedId", "Certification", "CertificationPhase", "PUnitName", "UnitAddress", "ModeOfAssessment",
        "AgencyName", "CertificationBodyUserId", "DesktopAssessorName", "DesktopAssessorId", "SiteAssessorName", "SiteAssessorId",
        "CoAssessorName", "CoAssessorId", "DeskAssessment", "SiteAssessment", "DocVerifiAllot", "ScheduledOn",
        "DesktopVerificationCompleted", "CompletedOn", "SaAssessmentDate", "CertificationStatusDate", "FirstSurveDueDate",
        "SameUdyamAddress", "CertificationStatus", "PledgePath", "CertificationPath",
    ];

    private static readonly string[] SurveillanceFields =
    [
        "RowNumber", "ZedId", "RejectedZedId", "Certification", "SurveillanceNo", "PUnitName", "UnitAddress", "ModeOfAssessment",
        "AgencyName", "CertificationBodyUserId", "DesktopAssessorName", "DesktopAssessorId", "SiteAssessorName", "SiteAssessorId",
        "CoAssessorName", "CoAssessorId", "DeskAssessment", "SiteAssessment", "DocVerifiAllot", "ScheduledOn",
        "DesktopVerificationCompleted", "CompletedOn", "SaAssessmentDate", "CertificationStatusDate", "CertificationStatus", "CertificationPath",
    ];

    /// <summary>Consultancy: one row per completed milestone (NcCount); DisplayRecTech / TuStatus drive "Recommended Technologies".</summary>
    private static readonly string[] ConsultancyFields =
    [
        "RowNumber", "ZedId", "Certification", "PUnitName", "UnitAddress", "NcCount",
        "AgencyName", "CertificationBodyUserId", "DesktopAssessorName", "DesktopAssessorId", "SiteAssessorName", "SiteAssessorId",
        "CoAssessorName", "CoAssessorId", "TechExpert", "TechExpertName", "DocVerifiAllot", "CertificationStatusDate",
        "CertificationStatus", "DisplayRecTech", "TuStatus",
    ];

    /// <summary>2026-12-10: "Email" (the unit's registered e-mail) only for <see cref="UnitEmailSearch.Roles"/> (here the Master Admin).</summary>
    private static readonly string[] SearchBy = ["Zed Id", "Udyam Number", "Unit Name", UnitEmailSearch.SearchBy];

    public sealed record PageResponse(IReadOnlyList<Dictionary<string, object?>> Rows, int TotalCount, int PageNo, int PageSize);

    /// <summary>Status 6 of SP_MONITORING_GET_LIST(_PAGINATION).</summary>
    private const int CompletedStatus = 6;

    /// <summary>Most rows the counts read (the paged procedure's page size for them).</summary>
    internal const int CountLimit = 100_000;

    /// <summary>
    /// The count cards. <paramref name="WaitingReallot"/> and <paramref name="Reallotted"/> (Rejected, main only): rejected records whose
    /// unit's level is back on the Allot list (CertificationStatus 2 or 3) or allotted again (past 3, not rejected); null elsewhere.
    /// </summary>
    /// <param name="CompletedDa">Assessor, Completed on main (2026-12-01): the records whose desktop assessment only this assessor completed,
    /// <paramref name="CompletedSa"/> the site assessment only, <paramref name="CompletedBoth"/> both (every filter but completedAs); null elsewhere.</param>
    /// <param name="Agencies">2026-12-11 (the user): Completed, master admin side: the agencies (Consultancy: consultant organisations)
    /// of the rows for every other filter, for the Agency filter; null for an agency or an assessor.</param>
    public sealed record CountsResponse(int Total, int CertifiedThisMonth, int SurveillanceDue90, int Duplicates, int? WaitingReallot, int? Reallotted,
        int? CompletedDa = null, int? CompletedSa = null, int? CompletedBoth = null, IReadOnlyList<AgencyOption>? Agencies = null);

    /// <summary>One agency (Consultancy: consultant organisation) of the Completed list's Agency filter.</summary>
    public sealed record AgencyOption(string Id, string Name);

    /// <summary>2026-12-11: the Agency filter is offered to the master admin side (not to an agency or an assessor).</summary>
    private bool AgencyFilterShown => !IsRole(UserRole.Agency) && !IsRole(UserRole.DesktopAssessor) && !ForSurveillanceAssessorList;

    /// <summary>The row is of the agency (CertificationBodyUserId; Consultancy: the consultant organisation).</summary>
    private static bool OfAgency(IDictionary<string, object?> r, string agency) =>
        string.Equals(r.Text("CertificationBodyUserId").Trim(), agency, StringComparison.OrdinalIgnoreCase);

    /// <param name="milestone">2026-12-10 (the user: "milestone-wise filters"): Consultancy, the handholding milestone (1-3) of the rows.</param>
    /// <param name="agency">2026-12-11 (the user): Completed, the agency's (Consultancy: consultant organisation's) rows only.</param>
    [HttpGet("completed/counts")]
    public Task<ActionResult<CountsResponse>> CompletedCounts(
        string? state, string? certification, string? size, string? gender, string? searchBy, string? search, string? completedAs, CancellationToken ct,
        int? milestone = null, string? agency = null, string? from = null, string? to = null) =>
        Counts(CompletedStatus, state, certification, size, gender, searchBy, search, ct, completedAs, milestone, agency, from, to);

    [HttpGet("rejected/counts")]
    public async Task<ActionResult<CountsResponse>> RejectedCounts(
        string? state, string? certification, string? size, string? gender, string? searchBy, string? search, CancellationToken ct,
        string? from = null, string? to = null)
    {
        if (host.System == PortalSystem.Consultancy) return NotFound();
        return await Counts(99, state, certification, size, gender, searchBy, search, ct, from: from, to: to);
    }

    /// <summary>The live record's status of each unit and level (the rejected copies are ZedId_D_n / _R_n rows of the same table).</summary>
    internal const string LiveStatusSql = "SELECT ZedId, Certification, CertificationStatus FROM dbo.MsmeCertifications WHERE ZedId IN @ZedIds;";

    public sealed record LiveRow(string? ZedId, string? Certification, int? CertificationStatus);

    private async Task<ActionResult<CountsResponse>> Counts(
        int status, string? state, string? certification, string? size, string? gender, string? searchBy, string? search, CancellationToken ct,
        string? completedAs = null, int? milestone = null, string? agency = null, string? from = null, string? to = null)
    {
        if (status == CompletedStatus && ForAssessorList)
            return await AssessorCounts(state, certification, size, searchBy, search, completedAs, ct, from, to);
        if (!AgencyId(agency, out var ag)) return this.Problem400("Invalid filter.");
        var res = await List(status, state, certification, size, gender, searchBy, search, 1, null, ct, all: true, milestone: milestone, from: from, to: to);
        if (res.Value is not { } page) return res.Result!;
        // 2026-12-11: the agencies of the rows for every other filter (the drop-down keeps them all), then the chosen one's rows.
        IReadOnlyList<AgencyOption>? agencies = status == CompletedStatus && AgencyFilterShown
            ? page.Rows.Select(r => (Id: r.Text("CertificationBodyUserId").Trim(), Name: r.Text("AgencyName").Trim())).Where(a => a.Id.Length > 0)
                .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(g => new AgencyOption(g.First().Id, g.Select(a => a.Name).FirstOrDefault(n => n.Length > 0) ?? g.First().Id))
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : null;
        var rows = ag is null || agencies is null ? page.Rows : page.Rows.Where(r => OfAgency(r, ag)).ToList();
        var total = ag is null || agencies is null ? page.TotalCount : rows.Count;
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
        int certifiedThisMonth = 0, due = 0, duplicates = 0;
        // A surveillance assessor's list also has submitted assessments not completed yet: their status date is no completion.
        var completedOnly = status == CompletedStatus && ForSurveillanceAssessorList;
        foreach (var r in rows)
        {
            if ((!completedOnly || SurveillanceCompleted(r)) &&
                Day(r, "CertificationStatusDate") is { } c && c.Year == today.Year && c.Month == today.Month) certifiedThisMonth++;
            if (Day(r, "FirstSurveDueDate") is { } d && d >= today && d <= today.AddDays(90)) due++;
            if (int.TryParse(r.Text("SameUdyamAddress"), out var n) && n > 0) duplicates++;
        }
        int? waiting = null, reallotted = null;
        if (status == 99 && host.System == PortalSystem.Main && rows.Count > 0)
        {
            var keys = rows.Select(r => (Id: r.Text("ZedId").Split('_')[0].Trim(), Level: r.Text("Certification").Trim())).Where(k => AssessmentInput.IsId(k.Id)).ToList();
            var live = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in keys.Select(k => k.Id).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(1000))
                foreach (var l in await db.QuerySqlAsync<LiveRow>(LiveStatusSql, new { ZedIds = chunk }, ct))
                    if (l.CertificationStatus is { } cs) live[$"{l.ZedId?.Trim()}|{l.Certification?.Trim()}"] = cs;
            waiting = keys.Count(k => live.TryGetValue($"{k.Id}|{k.Level}", out var cs) && cs is 2 or 3);
            reallotted = keys.Count(k => live.TryGetValue($"{k.Id}|{k.Level}", out var cs) && cs > 3 && cs != 99);
        }
        return new CountsResponse(total, certifiedThisMonth, due, duplicates, waiting, reallotted, Agencies: agencies);
    }

    /// <summary>A date of the list ("November 13, 2026" as the procedures format it, or an ISO date).</summary>
    private static DateOnly? Day(IDictionary<string, object?> row, string field)
    {
        if (row.TryGetValue(field, out var v) && v is DateTime dt) return DateOnly.FromDateTime(dt);
        return DateTime.TryParse(row.Text(field), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? DateOnly.FromDateTime(d) : null;
    }

    /// <param name="milestone">2026-12-10 (the user: "milestone-wise filters"): Consultancy, the handholding milestone (1-3) of the rows.</param>
    /// <param name="agency">2026-12-11 (the user): the agency's (Consultancy: consultant organisation's) rows only (master admin side).</param>
    [HttpGet("completed")]
    public Task<ActionResult<PageResponse>> Completed(
        string? state, string? certification, string? size, string? gender, string? searchBy, string? search, int? pageNo, int? pageSize,
        string? completedAs, CancellationToken ct, int? milestone = null, string? agency = null, string? from = null, string? to = null) =>
        List(CompletedStatus, state, certification, size, gender, searchBy, search, pageNo, pageSize, ct, completedAs: completedAs, milestone: milestone, agency: agency,
            from: from, to: to);

    /// <summary>An agency's user ID for the filter: empty means none; else letters, digits and a few signs, at most 60.</summary>
    private static bool AgencyId(string? agency, out string? id)
    {
        id = string.IsNullOrWhiteSpace(agency) ? null : agency.Trim();
        return id is null || (id.Length <= 60 && id.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' or '@'));
    }

    [HttpGet("rejected")]
    public async Task<ActionResult<PageResponse>> Rejected(
        string? state, string? certification, string? size, string? gender, string? searchBy, string? search, int? pageNo, int? pageSize, CancellationToken ct,
        string? from = null, string? to = null)
    {
        // The consultancy portal had no rejected list in use (its page was master-admin only and not in the menu).
        if (host.System == PortalSystem.Consultancy) return NotFound();
        return await List(99, state, certification, size, gender, searchBy, search, pageNo, pageSize, ct, from: from, to: to);
    }

    private async Task<ActionResult<PageResponse>> List(
        int status, string? state, string? certification, string? size, string? gender, string? searchBy, string? search, int? pageNo, int? pageSize,
        CancellationToken ct, bool all = false, string? completedAs = null, int? milestone = null, string? agency = null,
        string? from = null, string? to = null)
    {
        // Agencies use these screens with desktop or site verification (menu: either sub-role).
        var user = CurrentUser;
        if (IsRole(UserRole.Agency) && !user.HasSubRole(SubRoles.DesktopVerification) && !user.HasSubRole(SubRoles.SiteVerification))
            return Forbid();

        if (!AssessmentInput.State(state, out var s) ||
            !AssessmentInput.Filter(certification, AssessmentInput.Levels, out var c) ||
            !AssessmentInput.Filter(size, AssessmentInput.Sizes, out var z) ||
            !AssessmentInput.Filter(gender, AssessmentInput.Genders, out var g) ||
            !AssessmentInput.Filter(searchBy, SearchBy, out var by) ||
            (UnitEmailSearch.IsEmail(by) && !UnitEmailSearch.Allowed(user)) ||
            !AssessmentInput.Milestone(milestone) || !AgencyId(agency, out var ag) || !TryRange(from, to, out var range))
            return this.Problem400("Invalid filter.");
        // 2026-12-11: the Agency filter is for the master admin side; an agency or an assessor sees its own rows already.
        if (!AgencyFilterShown) ag = null;
        var text = AssessmentInput.Text(search);
        if (text?.Length > 50) return this.Problem400("Search text must be at most 50 characters.");
        var page = Math.Max(pageNo ?? 1, 1);
        // all: every row for the counts (at most CountLimit); the query string's page sizes stay 10 to 200.
        var size2 = all ? CountLimit : pageSize is 10 or 20 or 50 or 100 or 200 ? pageSize.Value : 20;

        // 2026-12-01: the assessor's Completed list on main is its records with a completed part (AssessmentResultsController.Assessor.cs).
        if (status == CompletedStatus && ForAssessorList)
        {
            if (!AssessmentInput.Filter(completedAs, CompletedAsValues, out var only)) return this.Problem400("Invalid filter.");
            var me = UserId;
            var mine = (await AssessorRowsAsync(s, c, z, text is null ? null : by ?? "Zed Id", text, ct))
                .Where(x => Wanted(x.As, only) && (!range.Set || range.Has(AssessorDate(x.Row, x.As, me)))).ToList();
            var pageRows = mine.Skip((page - 1) * size2).Take(size2)
                .Select((x, i) => AssessorListRow(x.Row, x.As, (page - 1) * size2 + i + 1, me)).ToList();
            await AddAssessorDates(pageRows, ct);
            await AddDesktopOnlyAsync(pageRows, ct);
            return new PageResponse(pageRows, mine.Count, page, size2);
        }

        // Main's paginated procedure has @Gender but its condition is commented out (and main's pages had no Gender filter).
        // 2026-12-10: the procedure cannot search by e-mail; that search filters SP_MONITORING_GET_LIST's rows here too.
        // 2026-12-11: so does the Agency filter (the paginated procedure has no agency parameter).
        // 2026-12-15: and the date range (the procedure has no dates).
        if (host.System != PortalSystem.Main || (text is not null && UnitEmailSearch.IsEmail(by)) || ag is not null || range.Set ||
            (await HttpContext.LoginScopeAsync(ct)).IsLimited)
        {
            var listed = await FromMonitoringList(status, s, c, z, g, text is null ? null : by ?? "Zed Id", text, page, size2, ct, milestone, ag, range);
            if (host.System == PortalSystem.Main) await AddDesktopOnlyAsync(listed.Rows, ct);
            if (status == 99) await AddRejectionReasonsAsync(listed.Rows, ct);
            return listed;
        }

        var sets = await db.QueryProcMultipleAsync("SP_MONITORING_GET_LIST_PAGINATION", new
        {
            UserId,
            RoleId = RoleId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Status = status,
            CertificationType = c,
            ZedId = text,
            State = s,
            MsmeSize = z,
            NcClosingDate = (string?)null,
            SearchBy = text is null ? null : by ?? "Zed Id",
            PageNo = page,
            PageSize = size2,
        }, ct);

        var total = sets[1].FirstOrDefault() is { } t && int.TryParse(t.Text("TotalCounts"), out var n) ? n : 0;
        var rows = Pick(sets[0], WithReason(Fields));
        await AddDesktopOnlyAsync(rows, ct);
        if (status == 99) await AddRejectionReasonsAsync(rows, ct);
        return new PageResponse(rows, total, page, size2);
    }

    /// <summary>
    /// 2026-12-24 (agency audit, zedv3 ZEDM000042): the Rejected list's reason was blank: a final rejection writes no
    /// ReasonForRejection (that column holds an agency's refusal of an allotment). It is read from the case's history as the report
    /// and the rejection mail word it (<see cref="Documents.ReportPageRejection"/>).
    /// </summary>
    private async Task AddRejectionReasonsAsync(IReadOnlyList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        static string Key(string? id, string? level) => $"{id?.Trim()}|{level?.Trim()}";
        static string Record(Dictionary<string, object?> r) => r.Text("RejectedZedId") is { Length: > 0 } own ? own.Trim() : r.Text("ZedId").Trim();
        var blank = rows.Where(r => r.Text("ReasonForRejection").Trim().Length == 0 && Record(r).Length > 0).ToList();
        if (blank.Count == 0) return;
        var found = await Documents.ReportPageRejection.LoadManyAsync(db, blank.Select(Record), log, ct);
        foreach (var r in blank)
            if (found.TryGetValue(Key(Record(r), r.Text("Certification")), out var reason) && reason.Sentence() is { Length: > 0 } text)
                r["ReasonForRejection"] = text;
    }

    /// <summary>The flow of each listed record (main): the record's own ZED ID (a rejected copy's RejectedZedId) and level.</summary>
    internal const string FlowsSql = "SELECT ZedId, Certification, AssessmentFlow FROM dbo.MsmeCertifications WHERE ZedId IN @ZedIds;";

    public sealed record FlowRow(string? ZedId, string? Certification, string? AssessmentFlow);

    /// <summary>
    /// 2026-12-18 (Admin review): "DesktopOnly" on each row of main, from the case's own flow (migration 0117; else its level's
    /// flow in Admin), so the page opens the desktop or the site details page by the case's flow, not by the level's name (a
    /// Bronze Desktop+Onsite case has a visit). Before 0117 (no column) the rows stay as they are and the page keeps its rule.
    /// </summary>
    private async Task AddDesktopOnlyAsync(IReadOnlyList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        static string Key(Dictionary<string, object?> r) => (r.Text("RejectedZedId") is { Length: > 0 } own ? own : r.Text("ZedId")).Trim();
        var ids = rows.Select(Key).Where(id => id.Length is > 0 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length == 0) return;
        var flows = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in ids.Chunk(1000))
                foreach (var f in await db.QuerySqlAsync<FlowRow>(FlowsSql, new { ZedIds = chunk }, ct))
                    flows[$"{f.ZedId?.Trim()}|{f.Certification?.Trim()}"] = f.AssessmentFlow;
        }
        catch (System.Data.Common.DbException)
        {
            return;
        }
        foreach (var r in rows)
        {
            var level = r.Text("Certification").Trim();
            if (level.Length == 0) continue;
            r["DesktopOnly"] = CertLevels.CaseFlows.IsDesktop(flows.GetValueOrDefault($"{Key(r)}|{level}"), level);
        }
    }

    /// <summary>The assessor's own Completed list (main, not limited to a login scope; the other portals keep theirs).</summary>
    private bool ForAssessorList => host.System == PortalSystem.Main && IsRole(UserRole.DesktopAssessor);

    /// <summary>The count cards of the assessor's Completed list: the same rows as the list, and how many per completed part.</summary>
    private async Task<ActionResult<CountsResponse>> AssessorCounts(
        string? state, string? certification, string? size, string? searchBy, string? search, string? completedAs, CancellationToken ct,
        string? from = null, string? to = null)
    {
        if (!TryRange(from, to, out var range)) return this.Problem400("Invalid filter.");
        if (!AssessmentInput.State(state, out var s) ||
            !AssessmentInput.Filter(certification, AssessmentInput.Levels, out var c) ||
            !AssessmentInput.Filter(size, AssessmentInput.Sizes, out var z) ||
            !AssessmentInput.Filter(searchBy, SearchBy, out var by) || UnitEmailSearch.IsEmail(by) ||
            !AssessmentInput.Filter(completedAs, CompletedAsValues, out var only))
            return this.Problem400("Invalid filter.");
        var text = AssessmentInput.Text(search);
        if (text?.Length > 50) return this.Problem400("Search text must be at most 50 characters.");
        var me = UserId;
        var all = (await AssessorRowsAsync(s, c, z, text is null ? null : by ?? "Zed Id", text, ct))
            .Where(x => !range.Set || range.Has(AssessorDate(x.Row, x.As, me))).ToList();
        var rows = all.Where(x => Wanted(x.As, only)).Select(x => x.Row).ToList();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));
        // Certified: at the site (16 with its number) or at the desktop (6 with its number); the other rows' status date is not a certification.
        static bool Certified(AssessorRow r) => (r.CertificationStatus == 16 && !string.IsNullOrWhiteSpace(r.SaCertificateNo)) ||
            (r.CertificationStatus == 6 && !string.IsNullOrWhiteSpace(r.DaCertificateNo));
        var thisMonth = rows.Count(r => Certified(r) && r.CertificationStatusDate is { } d && d.Year == today.Year && d.Month == today.Month);
        var due = rows.Count(r => r.FirstSurveDueDate is { } d && DateOnly.FromDateTime(d) >= today && DateOnly.FromDateTime(d) <= today.AddDays(90));
        var duplicates = rows.Count(r => r.SameUdyamAddress > 0);
        return new CountsResponse(rows.Count, thisMonth, due, duplicates, null, null,
            all.Count(x => x.As == "DA"), all.Count(x => x.As == "SA"), all.Count(x => x.As == "Both"));
    }

    /// <summary>
    /// The dates of the record's history the assessment details page shows (SP_ASSESSMENT_DA_DETAILS reads MsmeHistory): when the unit
    /// was allotted to the desktop assessor, its desktop verification and the assessment completed, for the listed rows only.
    /// </summary>
    internal const string HistoryDatesSql =
        "SELECT ZedId, CertificationType, StatusType, MAX(CreatedDate) AS CreatedDate FROM dbo.MsmeHistory " +
        "WHERE ZedId IN @ZedIds AND StatusType IN ('DocVerifiAllot', 'DesktopVerification', 'Completed') GROUP BY ZedId, CertificationType, StatusType;";

    public sealed record HistoryDate(string? ZedId, string? CertificationType, string? StatusType, DateTime? CreatedDate);

    /// <summary>
    /// 2026-11-21 (Assessor UI audit): the assessor's Completed list showed the date the assessor accepted the unit as "allocated on"
    /// (the details page: the date it was allotted) and a blank "completed on" (the procedure's DesktopVerificationDate is not set by
    /// the desktop final submit, and it has no CompletedOn). The allotment date is taken from the history as on the details page, and
    /// the completion dates where the procedure has none; the page falls back to the record's status date.
    /// </summary>
    private async Task AddAssessorDates(List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        // The record's own ZED ID (the procedure's P.ZedId), as the details page reads the history.
        static string Key(Dictionary<string, object?> r) => (r.Text("RejectedZedId") is { Length: > 0 } own ? own : r.Text("ZedId")).Trim();
        var ids = rows.Select(Key).Where(id => id.Length is > 0 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length == 0) return;
        var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in await db.QuerySqlAsync<HistoryDate>(HistoryDatesSql, new { ZedIds = ids }, ct))
            if (h.CreatedDate is { } d) dates[$"{h.ZedId?.Trim()}|{h.CertificationType?.Trim()}|{h.StatusType}"] = d;
        foreach (var r in rows)
        {
            string? At(string type) => dates.TryGetValue($"{Key(r)}|{r.Text("Certification").Trim()}|{type}", out var d)
                ? d.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture) : null;
            if (r.Text("DeskAssessment") == "D" && At("DocVerifiAllot") is { } allotted) r["DocVerifiAllot"] = allotted;
            if (string.IsNullOrEmpty(r.Text("DesktopVerificationCompleted")) && At("DesktopVerification") is { } desk) r["DesktopVerificationCompleted"] = desk;
            if (string.IsNullOrEmpty(r.Text("CompletedOn")) && At("Completed") is { } done) r["CompletedOn"] = done;
        }
    }

    /// <summary>
    /// The reason for rejection (2026-11-17, approved redesign: also on the Rejected list, its own column) and the unit's district
    /// and state (the rows show those instead of the full address; the procedures select PDistrictName and PStateName).
    /// </summary>
    private static string[] WithReason(string[] fields) => [.. fields, "ReasonForRejection", "PDistrictName", "PStateName"];

    /// <summary>
    /// Consultancy and Surveillance: SP_MONITORING_GET_LIST (@UserId, @RoleId, @Status, @CertificationType, @State,
    /// @MsmeSize, @Gender; Consultancy has no @NcClosingDate, Surveillance's is left at its default), then search and paging here.
    /// </summary>
    private async Task<PageResponse> FromMonitoringList(
        int status, string? state, string? level, string? size, string? gender, string? searchBy, string? search, int page, int pageSize,
        CancellationToken ct, int? milestone = null, string? agency = null, DateRange range = default)
    {
        // 2026-12-01: a surveillance assessor's Completed list adds the assessments it submitted that are not completed yet.
        var source = status == CompletedStatus && ForSurveillanceAssessorList
            ? await SurveillanceAssessorRowsAsync(state, level, size, gender, ct)
            : (await MonitoringListAsync(status, state, level, size, gender, ct));

        IEnumerable<IDictionary<string, object?>> rows = await ScopeFilter.ApplyAsync(HttpContext, source, ct);
        // 2026-12-21: a milestone the unit rejected is in the Consultant Organisation's quality check only, until it is completed
        // again: the consultant's Completed (the procedure lists 15, 16 and 100 for a consultant) leaves it out, and its counts.
        if (status == CompletedStatus && host.System == PortalSystem.Consultancy)
            rows = await WithoutReworkAsync(rows.ToList(), ct);
        // 2026-12-10: Consultancy's rows are milestones (NcCount); the milestone filter keeps the chosen one (the list and its counts).
        if (milestone is not null && host.System == PortalSystem.Consultancy)
            rows = rows.Where(r => AssessmentInput.InMilestone(r, "NcCount", milestone));
        // 2026-12-11 (the user): the Agency filter (Consultancy: consultant organisation).
        if (agency is not null) rows = rows.Where(r => OfAgency(r, agency));
        // 2026-12-15 (the user): the date range of the list's "Completed on" / "Rejected on" (the record's status date).
        if (range.Set) rows = rows.Where(r => range.Has(Day(r, "CertificationStatusDate")));
        // 2026-12-10: the unit's registered e-mail: "Search by: E-mail ID", and Surveillance's one box (any column) for the same logins.
        var byEmail = search is not null && UnitEmailSearch.IsEmail(searchBy);
        var emailUnits = byEmail || (search?.Length >= UnitEmailSearch.MinLength && host.System == PortalSystem.Surveillance && UnitEmailSearch.Allowed(CurrentUser))
            ? await UnitEmailSearch.ZedIdsAsync(db, search!, ct) : null;
        if (byEmail)
        {
            rows = rows.Where(r => UnitEmailSearch.Matches(emailUnits!, r.Text("ZedId")));
        }
        else if (search is not null && host.System == PortalSystem.Surveillance)
        {
            // As the old SearchText: any column of the row (case-insensitive here).
            rows = rows.Where(r => r.Values.Any(v => v is not null and not DBNull &&
                (Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "").Contains(search, StringComparison.OrdinalIgnoreCase))
                || (emailUnits is not null && UnitEmailSearch.Matches(emailUnits, r.Text("ZedId"))));
        }
        else if (search is not null)
        {
            string[] columns = searchBy switch
            {
                "Udyam Number" => ["UamNumber", "UdyogAadharNo"],
                "Unit Name" => ["PUnitName", "EnterpriseName"],
                _ => ["ZedId"],
            };
            rows = rows.Where(r => columns.Any(col => r.Text(col).Contains(search, StringComparison.OrdinalIgnoreCase)));
        }
        var all = rows.ToList();
        // 2026-12-05 (Operation Admin audit): main with a login scope comes here too; its rows lacked the phase, surveillance due
        // date (main's SP_MONITORING_GET_LIST has neither), so a scoped login saw blank Phase / Surveillance due
        // columns and a "due in 90 days" count of 0. They are read from the records and the main columns returned.
        if (host.System == PortalSystem.Main) await AddRecordColumnsAsync(all, ct);
        var fields = WithReason(host.System switch
        {
            PortalSystem.Consultancy => ConsultancyFields,
            PortalSystem.Main => Fields,
            _ => SurveillanceFields,
        });
        return new PageResponse(Pick(all.Skip((page - 1) * pageSize).Take(pageSize), fields), all.Count, page, pageSize);
    }

    /// <summary>
    /// Consultancy Completed without the milestones the unit rejected that are not completed again
    /// (<see cref="Msme.Handholding.HandholdingRejection.ReworkCondition"/>); only rows below 16 are looked up.
    /// </summary>
    private async Task<List<IDictionary<string, object?>>> WithoutReworkAsync(List<IDictionary<string, object?>> rows, CancellationToken ct)
    {
        static int? Int(IDictionary<string, object?> r, string f) => int.TryParse(r.Text(f), out var n) ? n : null;
        var ids = rows.Where(r => Int(r, "CertificationStatus") is < Msme.Handholding.HandholdingEligibility.AwaitingAcceptance)
            .Select(r => Int(r, "Id")).OfType<int>().Distinct().ToList();
        if (ids.Count == 0) return rows;
        var rework = new HashSet<int>();
        foreach (var chunk in ids.Chunk(1000))
            rework.UnionWith(await db.QuerySqlAsync<int>(Msme.Handholding.HandholdingRejection.ReworkIdsSql, new { Ids = chunk }, ct));
        return rework.Count == 0 ? rows : rows.Where(r => Int(r, "Id") is not { } id || !rework.Contains(id)).ToList();
    }

    /// <summary>Phase and first surveillance due date of each listed record (main), read by ZED ID and level.</summary>
    internal static readonly string RecordColumnsSql =
        "SELECT ZedId, Certification, " + Documents.CertificateValidity.ShownPhaseSql("CertificationPhase") + " AS CertificationPhase, FirstSurveDueDate FROM dbo.MsmeCertifications WHERE ZedId IN @ZedIds;";

    public sealed record RecordColumns(string? ZedId, string? Certification, string? CertificationPhase, DateTime? FirstSurveDueDate);

    private async Task AddRecordColumnsAsync(List<IDictionary<string, object?>> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Text("ZedId").Trim()).Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return;
        var found = new Dictionary<string, RecordColumns>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in ids.Chunk(1000))
            foreach (var r in await db.QuerySqlAsync<RecordColumns>(RecordColumnsSql, new { ZedIds = chunk }, ct))
                found[$"{r.ZedId?.Trim()}|{r.Certification?.Trim()}"] = r;
        foreach (var row in rows)
        {
            if (!found.TryGetValue($"{row.Text("ZedId").Trim()}|{row.Text("Certification").Trim()}", out var r)) continue;
            if (!row.ContainsKey("CertificationPhase")) row["CertificationPhase"] = r.CertificationPhase?.Trim();
            if (!row.ContainsKey("FirstSurveDueDate"))
                row["FirstSurveDueDate"] = r.FirstSurveDueDate?.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The rows of SP_MONITORING_GET_LIST for one of its statuses (Consultancy and Surveillance).</summary>
    private async Task<IReadOnlyList<IDictionary<string, object?>>> MonitoringListAsync(
        int status, string? state, string? level, string? size, string? gender, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_MONITORING_GET_LIST", new
        {
            UserId,
            RoleId = RoleId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Status = status,
            CertificationType = level,
            State = state,
            MsmeSize = size,
            Gender = gender,
        }, ct))[0];

    private static List<Dictionary<string, object?>> Pick(IEnumerable<IDictionary<string, object?>> rows, string[] fields) =>
        rows.Select(r => fields.ToDictionary(f => f, f => r.TryGetValue(f, out var v) && v is not DBNull ? v : null)).ToList();
}
