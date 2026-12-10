using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// Registered MSMEs list. Port of DashboardController.RegisteredMsme / GetRegisteredMsme
/// (SP_DASHBOARD_REGISTERED_MSME, paged in the procedure), Dashboard/Resend and Msme/DisablePlant
/// (SP_MSME_DISABLE_PLANT) as used by Views/Dashboard/RegisteredMsme.cshtml.
/// <para>
/// Also served by Consultancy (SuperAdmin, Ministry, MasterAdmin; ZED_CONSULTANT's procedure takes @NoOfRecords instead
/// of @PageSize; milestone column) and Surveillance (SuperAdmin, Ministry, MasterAdmin, CitizenFeedback; SurveillanceNo
/// column, no first-surveillance due date or phase). "Resend Details" is Main only: those portals have no MSME logins.
/// </para>
/// </summary>
[Route("api/staff/dashboard/registered-msme")]
[StaffRoles(UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC, UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class RegisteredMsmeController(
    ISqlExecutor db, PortalHost host,
    ILogger<RegisteredMsmeController> log) : StaffApiController
{
    /// <summary>Columns the table shows to every role (CertificationStatus drives the Assessment Details links).</summary>
    public static readonly string[] Columns =
    [
        "RowNumber", "ZedId", "Certification", "CertificationPhase", "PUnitName", "RegisteredDate", "AssessmentStatus",
        "FirstSurveDueDate", "UnitAddress", "PStateName", "CertificationStatus",
    ];

    /// <summary>"Assessment Agency / Udyam Number" column, shown only to SuperAdmin (and MasterAdmin, who cannot open the page).</summary>
    public static readonly string[] AdminColumns = ["CertificationBodyUserId", "UserName", "UdyogAadharNo"];

    /// <summary>2026-12-10: "Email", the unit's registered e-mail (<see cref="Search.UnitEmailSearch"/>; every role of this page has it).</summary>
    public static readonly string[] SearchFields = ["Zed Id", "Udyam Number", "Unit Name", Search.UnitEmailSearch.SearchBy];
    public static readonly int[] PageSizes = [10, 20, 50, 100, 200, 1000];

    public sealed record ListResponse(List<Dictionary<string, object?>> Rows, int TotalCounts, int PageNo, int PageSize);

    /// <summary>Roles of the page per system (legacy AuthenticationFilter of Dashboard/RegisteredMsme).</summary>
    public static UserRole[] RolesFor(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => [UserRole.SuperAdmin, UserRole.Ministry, UserRole.MasterAdmin],
        PortalSystem.Surveillance => [UserRole.SuperAdmin, UserRole.Ministry, UserRole.MasterAdmin, UserRole.CitizenFeedback],
        _ => [UserRole.SuperAdmin, UserRole.Ministry, UserRole.CitizenFeedback, UserRole.QC],
    };

    /// <summary>Columns of the list per system.</summary>
    public static string[] ColumnsFor(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => [.. Columns, "MileStoneNo"],
        PortalSystem.Surveillance => [.. Columns.Where(c => c is not "FirstSurveDueDate" and not "CertificationPhase"), "SurveillanceNo"],
        _ => Columns,
    };

    [HttpGet]
    public async Task<ActionResult<ListResponse>> List(
        string? state, string? certification, string? size, string? gender, string? searchBy, string? search,
        int pageNo = 1, int pageSize = 10, string? status = null, string? duplicates = null, CancellationToken ct = default, int? milestone = null)
    {
        var invalid = false;
        var stateCode = DashboardFilters.Pick(state, DashboardFilters.States.Keys, ref invalid);
        var cert = DashboardFilters.Pick(certification, DashboardFilters.Certifications, ref invalid);
        var sizeValue = DashboardFilters.Pick(size, DashboardFilters.Sizes, ref invalid);
        var genderValue = DashboardFilters.Pick(gender, DashboardFilters.Genders, ref invalid);
        var field = DashboardFilters.Pick(searchBy, SearchFields, ref invalid) ?? "Zed Id";
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (!IsRole(RolesFor(host.System))) return Forbid();
        if (invalid || search?.Length > 50 || pageNo < 1 || !PageSizes.Contains(pageSize)
            || (Search.UnitEmailSearch.IsEmail(field) && !Search.UnitEmailSearch.Allowed(CurrentUser)))
            return this.Problem400("Invalid filter.");
        // 2026-12-09 (the user: "Add status filter also", "highlight the duplicate cases", "same filter also for other modules"): the
        // status (stage) filter on every portal (its own stages); duplicates: same Udyam and address (main) or same PAN (every portal).
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToLowerInvariant();
        duplicates = string.IsNullOrWhiteSpace(duplicates) ? null : duplicates.Trim().ToLowerInvariant();
        if (status is not null && !RegisteredMsmeMarks.StagesFor(host.System).Contains(status)
            || duplicates is not null && !(duplicates == "pan" || duplicates == "udyam" && host.System == PortalSystem.Main)
            || !Assessment.AssessmentInput.Milestone(milestone))
            return this.Problem400("Invalid filter.");
        // 2026-12-10 (the user: "milestone-wise filters"): Handholding's rows are milestones (MileStoneNo); elsewhere there is none.
        if (host.System != PortalSystem.Consultancy) milestone = null;

        // The procedure applies a Ministry user's state only when no state is chosen, so a state-bound
        // Ministry user could pick another state on the old page. Here the user's own state always applies.
        if (IsRole(UserRole.Ministry) && !string.IsNullOrWhiteSpace(CurrentUser.StateCode))
            stateCode = CurrentUser.StateCode.Trim();

        // ZED_CONSULTANT's SP_DASHBOARD_REGISTERED_MSME names the page size @NoOfRecords (@PageSize is "not a parameter" there).
        object parameters = host.System == PortalSystem.Consultancy
            ? new
            {
                ZedId = search, Status = field, State = stateCode, UserId, CertificationType = cert, RoleId = RoleId.ToString(),
                Gender = genderValue, MsmeSize = sizeValue, PageNo = pageNo, NoOfRecords = pageSize,
            }
            : new
            {
                ZedId = search, Status = field, State = stateCode, UserId, CertificationType = cert, RoleId = RoleId.ToString(),
                Gender = genderValue, MsmeSize = sizeValue, PageNo = pageNo, PageSize = pageSize,
            };
        var baseColumns = ColumnsFor(host.System);
        // Agency and Udyam columns: not for a Dashboard Admin set to hide agency and assessor names (the old QC login's rule).
        var columns = IsRole(UserRole.SuperAdmin, UserRole.MasterAdmin) && !DashboardScreens.HidesNames(CurrentUser, host.System)
            ? [.. baseColumns, .. AdminColumns] : baseColumns;
        // 2026-12-10: the procedure cannot search by e-mail: the units of that e-mail are kept from every row of the other filters.
        if (search is not null && Search.UnitEmailSearch.IsEmail(field))
            return await FilteredAsync(stateCode, cert, genderValue, sizeValue, "Zed Id", null, status, duplicates, columns, pageNo, pageSize, ct,
                await Search.UnitEmailSearch.ZedIdsAsync(db, search, ct), milestone);
        if (status is not null || duplicates is not null || milestone is not null)
            return await FilteredAsync(stateCode, cert, genderValue, sizeValue, field, search, status, duplicates, columns, pageNo, pageSize, ct, milestone: milestone);

        var sets = await db.QueryProcMultipleAsync("SP_DASHBOARD_REGISTERED_MSME", parameters, ct);
        var rows = await ScopeFilter.ApplyAsync(HttpContext, sets[0], ct);
        // 2026-11-26 (zedv3, consultancy Ministry: "No records" under a listed unit): ZED_CONSULTANT's procedure returns every row in
        // one set, without its count or paging (its OFFSET is commented out); the count and the page are made here then.
        var paged = sets.Count < 2 || sets[1].Count == 0;
        var page = DashboardFilters.Pick(paged ? rows.Skip(Math.Max(0, (pageNo - 1) * pageSize)).Take(pageSize).ToList() : rows, columns);
        // 2026-11-26 (the user: Onsite only Bronze, allotted to its agency, read "Agency Final submit done for DA"): main's units at
        // status 6 without a desktop step are marked (Assessment.DesktopSkip.Field), and the page says the agency allots the visit.
        if (host.System == PortalSystem.Main)
        {
            await Assessment.DesktopSkip.MarkAsync(db, page, log, ct);
            // 2026-12-08 (STATUS-NAMESv2): the page names the status by the case's flow (Tat.CaseStatusNames).
            await Tat.CaseFlowRows.MarkAsync(db, page, log, ct);
        }
        await RegisteredMsmeMarks.MarkAsync(db, page, log, ct, host.System == PortalSystem.Main);
        return new ListResponse(page, paged ? rows.Count : DashboardFilters.Int(sets[1].FirstOrDefault(), "TotalCounts"), pageNo, pageSize);
    }

    /// <summary>Most rows read for a status or duplicates filter (the procedure gives at most 1,000 a call).</summary>
    public const int FilterMaxRows = 50_000;

    /// <summary>Most units of an e-mail search read one by one (more: every row of the other filters is read).</summary>
    public const int EmailUnitsReadOneByOne = 50;

    /// <summary>Every row of the procedure for the filters (1,000 a call; ZED_CONSULTANT's gives all at once), at most <see cref="FilterMaxRows"/>.</summary>
    private async Task<List<IDictionary<string, object?>>> AllRowsAsync(string? stateCode, string? cert, string? gender, string? size, string field,
        string? search, CancellationToken ct)
    {
        const int chunk = 1000;
        var all = new List<IDictionary<string, object?>>();
        for (var p = 1; all.Count < FilterMaxRows; p++)
        {
            object parameters = host.System == PortalSystem.Consultancy
                ? new
                {
                    ZedId = search, Status = field, State = stateCode, UserId, CertificationType = cert, RoleId = RoleId.ToString(),
                    Gender = gender, MsmeSize = size, PageNo = p, NoOfRecords = chunk,
                }
                : new
                {
                    ZedId = search, Status = field, State = stateCode, UserId, CertificationType = cert, RoleId = RoleId.ToString(),
                    Gender = gender, MsmeSize = size, PageNo = p, PageSize = chunk,
                };
            var sets = await db.QueryProcMultipleAsync("SP_DASHBOARD_REGISTERED_MSME", parameters, ct);
            all.AddRange(sets[0]);
            var total = sets.Count > 1 ? DashboardFilters.Int(sets[1].FirstOrDefault(), "TotalCounts") : 0;
            if (sets[0].Count < chunk || all.Count >= total) break;
        }
        return all;
    }

    /// <summary>
    /// A status, duplicates or (Handholding) milestone filter: the procedure has no such filter (its CertificationStatus test is commented
    /// out), so every row of the other filters is read (1,000 a call; ZED_CONSULTANT's gives all at once), marked, filtered and paged
    /// here; S.No. counts the filtered rows.
    /// </summary>
    private async Task<ActionResult<ListResponse>> FilteredAsync(string? stateCode, string? cert, string? gender, string? size, string field,
        string? search, string? status, string? duplicates, string[] columns, int pageNo, int pageSize, CancellationToken ct,
        IReadOnlySet<string>? emailUnits = null, int? milestone = null)
    {
        // 2026-12-10: a few units of an e-mail are read by their ZED IDs (the procedure's "contains"), else every row of the filters.
        var all = new List<IDictionary<string, object?>>();
        if (emailUnits is { Count: <= EmailUnitsReadOneByOne })
            foreach (var id in emailUnits.Order(StringComparer.OrdinalIgnoreCase))
            {
                // Only this unit's rows (a longer ZED ID containing it is read by its own call).
                var one = new HashSet<string>([id], StringComparer.OrdinalIgnoreCase);
                all.AddRange((await AllRowsAsync(stateCode, cert, gender, size, "Zed Id", id, ct)).Where(r => Search.UnitEmailSearch.Matches(one, r.Text("ZedId"))));
            }
        else
            all = await AllRowsAsync(stateCode, cert, gender, size, field, search, ct);
        var scoped = await ScopeFilter.ApplyAsync(HttpContext, all, ct);
        var rows = DashboardFilters.Pick(emailUnits is null ? scoped : scoped.Where(r => Search.UnitEmailSearch.Matches(emailUnits, r.Text("ZedId"))), columns);
        var main = host.System == PortalSystem.Main;
        if (main) await Tat.CaseFlowRows.MarkAsync(db, rows, log, ct);
        await RegisteredMsmeMarks.MarkAsync(db, rows, log, ct, main);
        var kept = rows.Where(r =>
            (status is null || RegisteredMsmeMarks.StageOf(r, host.System) == status)
            && Assessment.AssessmentInput.InMilestone(r, "MileStoneNo", milestone)
            && (duplicates is null || (duplicates == "udyam"
                ? RegisteredMsmeMarks.IsDuplicate(r)
                : r.TryGetValue(RegisteredMsmeMarks.SamePanField, out var n) && n is int c && c > 0))).ToList();
        var page = kept.Skip((pageNo - 1) * pageSize).Take(pageSize).ToList();
        for (var i = 0; i < page.Count; i++) page[i]["RowNumber"] = (pageNo - 1) * pageSize + i + 1;
        if (main) await Assessment.DesktopSkip.MarkAsync(db, page, log, ct);
        return new ListResponse(page, kept.Count, pageNo, pageSize);
    }

    /// <summary>
    /// "Resend Details". The legacy action (no authentication at all) e-mailed the MSME's stored password
    /// (SP_RESEND_REGISTRATION_DETAILS returns Users.Password). Here the MSME receives a password-reset link
    /// instead, the same mail as "Forgot password" on the MSME login page (<see cref="Msme.MsmePasswordResets"/>).
    /// </summary>
    [HttpPost("{zedId}/resend")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<MessageResponse>> Resend(string zedId, [FromServices] Msme.MsmePasswordResets resets, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return NotFound();
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");

        if (await resets.SendByStaffAsync(zedId, UserId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct) is { } error)
            return this.Problem400(error);
        log.LogInformation("{UserId} re-sent registration details (reset link) to {ZedId}", UserId, zedId);
        return new MessageResponse("Registration details sent to the registered Email ID.");
    }

    public sealed record SurveillanceDateRequest(string? Certification, DateOnly? Date);

    public sealed record SurveillanceDateResponse(string Message, string FirstSurveDueDate);

    /// <summary>The certificate changed (one row) with its old date; the history line is written in the same batch.</summary>
    public sealed record SurveillanceDateChange(DateTime? OldDue, DateTime CertificationStatusDate);

    /// <summary>
    /// A certified record whose first surveillance has not started (the certificates 0049 / 0142 recalculate): Bronze at status 6,
    /// a desktop-only V4 level at 6 with a due date, a site level at 16; phase ACTIVE, the round not opened (EnableSurveillance1),
    /// no surveillance record of the level yet; the new date not before the certification date.
    /// </summary>
    internal const string SurveillanceDateSql = """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @Changed TABLE (OldDue datetime NULL, CertificationStatusDate datetime NOT NULL);
        UPDATE C SET FirstSurveDueDate = @Due
        OUTPUT deleted.FirstSurveDueDate, inserted.CertificationStatusDate INTO @Changed
        FROM dbo.MsmeCertifications C
        WHERE C.ZedId = @ZedId AND C.Certification = @Certification
          AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.Certification = 'Bronze' OR C.FirstSurveDueDate IS NOT NULL)))
          AND C.CertificationStatusDate IS NOT NULL AND CAST(C.CertificationStatusDate AS date) <= @Due
          AND ISNULL(C.CertificationPhase, 'ACTIVE') = 'ACTIVE'
          AND ISNULL(C.EnableSurveillance1, 0) = 0
          AND NOT EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.dbo.MsmeCertifications S
                          WHERE (S.ZedId = C.ZedId OR S.ZedId LIKE C.ZedId + '[_]%') AND S.Certification = C.Certification);
        INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType)
        SELECT @ZedId, CONCAT('Surveillance due date changed to ', FORMAT(@Due, 'MMMM d, yyyy'), ' by ', @UserId, ' (was ',
                              ISNULL(FORMAT(OldDue, 'MMMM d, yyyy'), 'not set'), ')'),
               GETDATE(), @Certification, 'V4FirstSurveDueDate'
        FROM @Changed;
        COMMIT;
        SELECT OldDue, CertificationStatusDate FROM @Changed;
        """;

    /// <summary>
    /// 2026-12-05 (the product owner after the Master Admin audit, "Rule date + edit screen"): a Dashboard Admin with "Can make
    /// changes" sets one certificate's surveillance due date (main; the surveillance notice job reads it). Logged in the unit's
    /// history (StatusType 'V4FirstSurveDueDate', as migrations 0049 / 0142).
    /// </summary>
    [HttpPost("{zedId}/surveillance-date")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<SurveillanceDateResponse>> SurveillanceDate(string zedId, SurveillanceDateRequest req, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return NotFound();
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");
        var invalid = false;
        var level = DashboardFilters.Pick(req.Certification, DashboardFilters.Certifications, ref invalid);
        if (level is null || invalid) return this.Problem400("Invalid level.");
        if (req.Date is not { } date) return this.Problem400("Please choose the surveillance date.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (date > today.AddYears(5)) return this.Problem400("The surveillance date must be within five years from today.");

        var due = date.ToDateTime(TimeOnly.MinValue);
        var changed = (await db.QuerySqlAsync<SurveillanceDateChange>(SurveillanceDateSql,
            new { ZedId = zedId, Certification = level, Due = due, UserId }, ct)).FirstOrDefault();
        if (changed is null)
            return this.Problem400("This certificate's surveillance date can't be changed: it isn't certified and active, its surveillance has started, or the date is before the certification date.");
        log.LogInformation("{UserId} set the {Level} surveillance date of {ZedId} to {Due:yyyy-MM-dd} (was {Old:yyyy-MM-dd})",
            UserId, level, zedId, due, changed.OldDue);
        return new SurveillanceDateResponse("Surveillance date saved.",
            due.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture));
    }

    public sealed record DisableRequest(string? DisableRemarks);

    /// <summary>
    /// "IN-ACTIVE MSME". The procedure moves the unit to the *DeletedRecords tables and deactivates the login;
    /// it only does so for RoleId 10. The legacy Msme/DisablePlant had no authentication filter.
    /// </summary>
    [HttpPost("{zedId}/disable")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> Disable(string zedId, DisableRequest req, CancellationToken ct)
    {
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");
        var remarks = req.DisableRemarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return this.Problem400("Please enter the reason for deactivation.");
        if (remarks.Length > 2000) return this.Problem400("The reason must be at most 2000 characters.");

        await db.ExecuteProcAsync("SP_MSME_DISABLE_PLANT", new { ZedId = zedId, UserId, RoleId = RoleId.ToString(), DisableRemarks = remarks }, ct);
        log.LogWarning("{UserId} deactivated MSME {ZedId}", UserId, zedId);
        // M12: the unit's open sessions end with its login.
        await Zed.Core.Security.SessionStamps.EndSessionsAsync(db, host.System, zedId, log, ct);
        return new MessageResponse("MSME deactivated.");
    }
}
