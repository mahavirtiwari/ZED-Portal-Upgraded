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
    ISqlExecutor db, PortalHost host, UnitBlocks blocks,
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
        // 2027-01-02 (rules 103 / 110): "Login blocked", main's (the block is there).
        var blockedOnly = status == BlockedFilter && host.System == PortalSystem.Main;
        if (blockedOnly) status = null;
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
        if (blockedOnly)
        {
            var units = await blocks.AllBlockedAsync(ct);
            var byEmail = search is not null && Search.UnitEmailSearch.IsEmail(field);
            if (byEmail) units = units.Intersect(await Search.UnitEmailSearch.ZedIdsAsync(db, search!, ct), StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // A search in another field needs the procedure's own search: every row of it is read, then the blocked units are kept.
            return await FilteredAsync(stateCode, cert, genderValue, sizeValue, byEmail ? "Zed Id" : field, byEmail ? null : search, null, duplicates, columns, pageNo, pageSize, ct,
                units, readByUnit: search is null || byEmail);
        }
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
        await blocks.MarkAsync(page, IsRole(UserRole.SuperAdmin), ct);
        return new ListResponse(page, paged ? rows.Count : DashboardFilters.Int(sets[1].FirstOrDefault(), "TotalCounts"), pageNo, pageSize);
    }

    /// <summary>The status filter's "Login blocked".</summary>
    public const string BlockedFilter = "blocked";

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
        IReadOnlySet<string>? emailUnits = null, int? milestone = null, bool readByUnit = true)
    {
        // 2026-12-10: a few units of an e-mail are read by their ZED IDs (the procedure's "contains"), else every row of the filters.
        var all = new List<IDictionary<string, object?>>();
        if (readByUnit && emailUnits is { Count: <= EmailUnitsReadOneByOne })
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
        await blocks.MarkAsync(page, IsRole(UserRole.SuperAdmin), ct);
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

    // 2026-12-18 (Admin review S6): "Edit surveillance date" (2026-12-05) is removed. The surveillance schedule never read the
    // edited date; every round's due date follows Administration → Certification Levels (first surveillance, interval), and
    // SP_V4_LEVEL_SURVEILLANCE_SCHEDULE keeps the stored dates in line with them (migration 0214).

    /// <param name="ConfirmRunning">The Dashboard Admin has seen the unit's running cases and deactivates it all the same.</param>
    public sealed record DisableRequest(string? DisableRemarks, bool ConfirmRunning = false);

    /// <summary>
    /// 2027-01-02 (the user on rule 110: "the page does not warn when the unit's handholding is still running"): the unit's running
    /// certification, handholding and surveillance, for the warning of the Deactivate MSME dialog.
    /// </summary>
    [HttpGet("{zedId}/running")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<DeactivatedUnits.Running>> Running(string zedId, [FromServices] DeactivatedUnits units, CancellationToken ct) =>
        DashboardFilters.IsZedId(zedId) ? await units.RunningAsync(zedId, ct) : this.Problem400("Invalid ZED ID.");

    /// <summary>
    /// "IN-ACTIVE MSME". The procedure moves the unit to the *DeletedRecords tables and deactivates the login;
    /// it only does so for RoleId 10. The legacy Msme/DisablePlant had no authentication filter.
    /// 2027-01-02 (rule 110): a unit with a running case only after the Dashboard Admin has confirmed it; the whole unit is kept
    /// (migration 0325) and can be brought back (<see cref="BringBack"/>).
    /// </summary>
    [HttpPost("{zedId}/disable")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> Disable(string zedId, DisableRequest req, [FromServices] DeactivatedUnits units, CancellationToken ct)
    {
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");
        var remarks = req.DisableRemarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return this.Problem400("Please enter the reason for deactivation.");
        if (remarks.Length > 2000) return this.Problem400("The reason must be at most 2000 characters.");
        // 2027-01-02 (the user on rules 103 / 110): the numbers must not fall: deactivation is for wrong, duplicate or test registrations.
        if (await blocks.IsKeptAsync(zedId, ct))
            return this.Problem400(host.System == PortalSystem.Main
                ? "This unit has paid or is certified, so it cannot be deactivated. Please block it: its certificates and the dashboard numbers stay."
                : "This unit has paid or has a case here, so it cannot be deactivated. Please block it on the main portal.");
        if (!req.ConfirmRunning && await units.RunningAsync(zedId, ct) is { } running && (running.Cases.Count > 0 || running.NotChecked.Count > 0))
            return this.Problem400("This unit has a case that is still running, or its cases could not be checked. Please confirm that you want to deactivate it all the same.");

        try
        {
            await db.ExecuteProcAsync("SP_MSME_DISABLE_PLANT", new { ZedId = zedId, UserId, RoleId = RoleId.ToString(), DisableRemarks = remarks }, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (DeactivatedUnits.IsOwnMessage(ex))
        {
            return this.Problem400(ex.Message);
        }
        log.LogWarning("{UserId} deactivated MSME {ZedId}", UserId, zedId);
        // M12: the unit's open sessions end with its login.
        await Zed.Core.Security.SessionStamps.EndSessionsAsync(db, host.System, zedId, log, ct);
        return new MessageResponse("MSME deactivated.");
    }

    /// <summary>2027-01-02 (rules 103 / 110): the unit at the new location, shown before the old one is blocked as shifted.</summary>
    [HttpGet("{zedId}/new-unit")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<UnitBlocks.NewUnit>> NewUnit(string zedId, string? newZedId, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return NotFound();
        newZedId = newZedId?.Trim();
        if (!DashboardFilters.IsZedId(zedId) || !DashboardFilters.IsZedId(newZedId)) return this.Problem400("Please enter a valid new ZED ID.");
        var (unit, error) = await blocks.NewUnitAsync(zedId, newZedId!, ct);
        return unit is null ? this.Problem400(error!) : unit;
    }

    public sealed record BlockRequest(string? Reason, string? Remarks, string? NewZedId = null, bool ConfirmRunning = false);

    /// <summary>
    /// 2027-01-02 (the user on rules 103 / 110: "Should we have a block?"): the unit cannot sign in any more; its certificates, payments,
    /// reports and the dashboard numbers stay. Shifted to a new location: with the new ZED ID.
    /// </summary>
    [HttpPost("{zedId}/block")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> Block(string zedId, BlockRequest req, [FromServices] DeactivatedUnits units, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return NotFound();
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");
        var reason = req.Reason?.Trim().ToUpperInvariant() ?? "";
        if (!UnitBlocks.Reasons.Contains(reason)) return this.Problem400("Please choose the reason.");
        var remarks = req.Remarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return this.Problem400("Please enter the remarks.");
        if (remarks.Length > 2000) return this.Problem400("The remarks must be at most 2000 characters.");
        string? newZedId = null;
        if (reason == UnitLoginBlocks.Shifted)
        {
            if (!DashboardFilters.IsZedId(req.NewZedId?.Trim())) return this.Problem400("Please enter a valid new ZED ID.");
            var (unit, error) = await blocks.NewUnitAsync(zedId, req.NewZedId!.Trim(), ct);
            if (unit is null) return this.Problem400(error!);
            newZedId = unit.ZedId;
        }
        if (!req.ConfirmRunning && await units.RunningAsync(zedId, ct) is { } running && (running.Cases.Count > 0 || running.NotChecked.Count > 0))
            return this.Problem400("This unit has a case that is still running, or its cases could not be checked. Please confirm that you want to block it all the same.");
        try
        {
            await blocks.BlockAsync(zedId, reason, remarks, newZedId, UserId, RoleId, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (UnitBlocks.IsOwnMessage(ex))
        {
            return this.Problem400(ex.Message);
        }
        log.LogWarning("{UserId} blocked MSME {ZedId} ({Reason})", UserId, zedId, reason);
        await Zed.Core.Security.SessionStamps.EndSessionsAsync(db, host.System, zedId, log, ct);
        return new MessageResponse("The unit is blocked. Its certificates and the dashboard numbers stay as they are.");
    }

    public sealed record UnblockRequest(string? Remarks);

    [HttpPost("{zedId}/unblock")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> Unblock(string zedId, UnblockRequest req, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return NotFound();
        if (!DashboardFilters.IsZedId(zedId)) return this.Problem400("Invalid ZED ID.");
        var remarks = req.Remarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return this.Problem400("Please enter the remarks.");
        if (remarks.Length > 2000) return this.Problem400("The remarks must be at most 2000 characters.");
        try
        {
            await blocks.UnblockAsync(zedId, remarks, UserId, RoleId, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (UnitBlocks.IsOwnMessage(ex))
        {
            return this.Problem400(ex.Message);
        }
        log.LogWarning("{UserId} unblocked MSME {ZedId}", UserId, zedId);
        return new MessageResponse("The unit is unblocked and can sign in again.");
    }

    /// <summary>2027-01-02 (rule 110): the units deactivated on this portal and not brought back, newest first.</summary>
    [HttpGet("deactivated")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<DeactivatedUnits.UnitPage>> Deactivated([FromServices] DeactivatedUnits units, string? search, int pageNo = 1, int pageSize = 20,
        CancellationToken ct = default)
    {
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (search?.Length > 50 || pageNo < 1 || !PageSizes.Contains(pageSize)) return this.Problem400("Invalid filter.");
        return await units.ListAsync(HttpContext, search, pageNo, pageSize, ct);
    }

    public sealed record BringBackRequest(string? Remarks);

    /// <summary>
    /// 2027-01-02 (rule 110): "Bring back": the unit, its levels and its login as they were when it was deactivated on this portal. The
    /// route value is not named zedId: <see cref="Users.ScopeAccessFilter"/> knows the active units only; the scope is checked here.
    /// </summary>
    [HttpPost("deactivated/{unitId}/bring-back")]
    [StaffRoles(UserRole.SuperAdmin)]
    [Users.DashboardEdit]
    public async Task<ActionResult<MessageResponse>> BringBack(string unitId, BringBackRequest req, [FromServices] DeactivatedUnits units, CancellationToken ct)
    {
        if (!DashboardFilters.IsZedId(unitId)) return this.Problem400("Invalid ZED ID.");
        var remarks = req.Remarks?.Trim();
        if (string.IsNullOrEmpty(remarks)) return this.Problem400("Please enter the reason for bringing the unit back.");
        if (remarks.Length > 2000) return this.Problem400("The reason must be at most 2000 characters.");
        if (await units.FindAsync(HttpContext, unitId, ct) is not { } unit) return this.Problem400("This unit is not among the deactivated units.");
        try
        {
            await units.BringBackAsync(unit.ZedId, UserId, RoleId, remarks, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (DeactivatedUnits.IsOwnMessage(ex))
        {
            return this.Problem400(ex.Message);
        }
        log.LogWarning("{UserId} brought back MSME {ZedId}", UserId, unit.ZedId);
        return new MessageResponse("The unit is active again.");
    }
}
