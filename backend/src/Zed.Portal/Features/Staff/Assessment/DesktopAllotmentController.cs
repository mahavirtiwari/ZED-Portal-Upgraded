using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using static Zed.Portal.Features.Staff.Assessment.AllotmentLists;
using Person = Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.Person;
using ListResponse = Zed.Portal.Features.Staff.Assessment.AssessmentAllotmentController.ListResponse;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// The agencies' and desktop assessors' work lists of the desktop assessment. Port of the AssessmentController
/// actions used by Views/Assessment/DaAllotment, DaVerification and NonConfirmances: GetList (SP_ASSESSMENT_ALLOT_LIST),
/// AcceptUnitForDa / RejectUnitForDa (SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA / SP_ASSESSMENT_REJECT_UNIT_FOR_DA) and
/// AcceptUnitForDaVerification / RejectUnitForDaVerification.
/// <para>
/// The legacy POST actions had no authorisation and took the ZED ID and assessor from the browser. Here every action
/// is limited to the role of its screen, and the record (and the chosen assessor) must be in the list the procedure
/// gives the signed-in user: the list procedures are scoped by UserId/RoleId from the sign-in cookie.
/// </para>
/// <para>
/// Surveillance (Bronze surveillance, "Allot Surveillance Assessments"): the agency's list holds its Bronze units at
/// status 1 that the assessor has not started in the Surveillance app (the procedure's state check), and the procedure
/// returns one assessor list (assessors allowed for Bronze surveillance) instead of main's two; allotting sets
/// DesktopAccepted, so there is no assessor accept step. Rows add the lead and co-assessor of the original
/// certification. Not served on Consultancy, where the desktop-assessment screens are not used.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
[Route("api/staff/assessment")]
public sealed class DesktopAllotmentController(ISqlExecutor db, PortalHost host, ILogger<DesktopAllotmentController> log) : StaffApiController
{
    public sealed record DaAllotmentResponse(
        IReadOnlyList<Dictionary<string, object?>> Rows,
        IReadOnlyList<Person> Assessors,
        IReadOnlyList<Person> BronzeAssessors);

    private bool Surveillance => host.System == PortalSystem.Surveillance;

    /// <summary>Main: the agency's assessors of the old two lists (Assessors, then Bronze Assessors), once each.</summary>
    private static List<Person> AllAssessors(ResultSets sets) =>
        People(sets[1].Concat(sets.Count > 2 ? sets[2] : [])).GroupBy(p => p.UserId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

    /// <summary>DA Allotment screen: the agency's records waiting for a desktop assessor, and its assessors.</summary>
    [HttpGet("da-allotment")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<DaAllotmentResponse>> DaAllotmentList(CancellationToken ct)
    {
        var sets = await List(db, UserId, RoleId, "DA", null, Filter.None, ct);
        string[] extra = Surveillance ? ["DaAssessorName", "LeadInCertification", "CoInCertification"] : ["DaAssessorName"];
        // V4: each unit's kind (Manufacturing / Services) and each assessor's, so the page offers only those who match.
        var types = await Users.UserSectorActivity.SectorTypesAsync(db, log, ct);
        // 2026-12-10 (the user: a sub-user saw every state): an agency's sub-user sees the units of its own states, sector and levels.
        var units = await Users.ScopeFilter.ApplyAsync(HttpContext, sets[0], ct);
        var rows = Pick(units, [.. ListFields, .. extra]);
        foreach (var (row, raw) in rows.Zip(units))
        {
            row["SectorCategory"] = Users.UserSectorActivity.UnitCategory(raw.Text("Activity"), raw.Text("TwoDigitActivity"), types);
            // 2026-11-30: the unit's plant state and NIC sector, for the assessors' states and sectors (Users.AssessorAreas).
            row["PlantState"] = raw.Text("PStateName").Trim();
            row["NicSector"] = Users.AssessorAreas.UnitSector(raw.Text("TwoDigitActivity"));
            // 2026-12-20 (migration 0259): an assessor covers no more than its agency: when the agency (or the Master Admin above
            // it) no longer covers the unit's level, none of its assessors is offered for it.
            row["OwnerBlocked"] = !await Users.OwnerChain.AgencyCoversAsync(db, UserId, raw.Text("ZedId").Trim(), raw.Text("Certification").Trim(), log, ct);
        }
        var activities = await Users.UserSectorActivity.ByRoleAsync(db, (int)UserRole.DesktopAssessor, log, ct);
        List<Person> WithActivity(List<Person> people) => people.Select(p => p with { SectorActivity = activities.GetValueOrDefault(p.UserId) }).ToList();
        if (Surveillance) return new DaAllotmentResponse(rows, WithActivity(People(sets[1])), WithActivity(People(sets[1])));
        // 2026-11-14: one kind of assessor. Both lists hold all the agency's assessors with their levels and modes; the page
        // offers, for each unit, those ticked for its level at the desktop.
        var scopes = await Users.AssessorScope.ByRoleAsync(db, log, ct);
        var people = AllAssessors(sets);
        var areas = await Users.AssessorAreas.OfAsync(db, people.Select(p => p.UserId), log, ct);
        var all = WithActivity(people).Select(p => p with
        {
            Assessments = scopes.TryGetValue(p.UserId, out var s) ? Users.AssessorScope.Items(s) : [],
            States = areas.GetValueOrDefault(p.UserId)?.States ?? [],
            NicSectors = areas.GetValueOrDefault(p.UserId)?.NicSectors ?? [],
        }).ToList();
        return new DaAllotmentResponse(rows, all, all);
    }

    public sealed record AllotToAssessorRequest(string? ZedId, string? Certification, string? DesktopAssessorId);

    [HttpPost("da-allotment/allot")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> AllotToAssessor(AllotToAssessorRequest req, CancellationToken ct)
    {
        var level = AssessmentInput.Level(req.Certification);
        if (!AssessmentInput.IsId(req.ZedId) || level is null) return this.Problem400("Invalid request.");
        if (!AssessmentInput.IsId(req.DesktopAssessorId)) return this.Problem400("Please select valid data.");

        var sets = await List(db, UserId, RoleId, "DA", req.ZedId, Filter.None with { Certification = level }, ct);
        var row = sets[0].FirstOrDefault(r => Same(r, "ZedId", req.ZedId!) && Same(r, "Certification", level));
        if (row is null) return this.Problem400("This assessment is not allotted to your agency or can no longer be allotted.");
        // 2026-11-27 (workflow review): a Remote only / Onsite only level has no desktop step (a failed desktop skip left such a unit
        // at 2, where it could be given a desktop assessor); it waits for its site / remote assessor instead.
        // 2026-11-27: the case's own flow (migration 0117), else its level's.
        if (!Surveillance && !CertLevels.LevelFlows.ModesOf(await CertLevels.CaseFlows.FlowAsync(db, req.ZedId!, level, log, ct)).Contains('D'))
            return this.Problem400($"{Zed.Core.Data.LevelRegistry.NameOf(level)} has no desktop assessment: allot its site / remote assessor instead.");

        // Main (2026-11-14): any of the agency's assessors ticked for the level at the desktop (Users.AssessmentModes; the old
        // Bronze Assessor / Assessor lists together). Surveillance: one list, the agency's assessors allowed for Bronze surveillance.
        var assessors = Surveillance ? People(sets[1]) : AllAssessors(sets);
        var assessor = assessors.FirstOrDefault(a => string.Equals(a.UserId, req.DesktopAssessorId, StringComparison.OrdinalIgnoreCase));
        if (assessor is null) return this.Problem400("Please select valid data.");
        // 2026-12-20 (migration 0259): the agency's own cover and its Master Admin's limit its assessors.
        if (!await Users.OwnerChain.AgencyCoversAsync(db, UserId, req.ZedId!, level, log, ct))
            return this.Problem400(Users.OwnerChain.AssessorRefusal);
        if (!Surveillance && !Users.AssessorScope.Has(await Users.AssessorScope.OfUserAsync(db, assessor.UserId, log, ct), level, Users.AssessorScope.DesktopMode))
            return this.Problem400($"{assessor.UserName} is not ticked for {Zed.Core.Data.LevelRegistry.NameOf(level)} desktop assessment. The agency can tick it on the assessor's page.");
        var category = Users.UserSectorActivity.UnitCategory(row.Text("Activity"), row.Text("TwoDigitActivity"), await Users.UserSectorActivity.SectorTypesAsync(db, log, ct));
        var activity = await Users.UserSectorActivity.OfUserAsync(db, assessor.UserId, log, ct);
        if (!Users.UserSectorActivity.Serves(activity, category))
            return this.Problem400($"This assessor assesses {activity} units only; the unit is {category}.");
        // 2026-11-30: the assessor must cover the unit's plant state and NIC sector (none listed: every one). Main only.
        if (!Surveillance && Users.AssessorAreas.Refusal(assessor.UserName, await Users.AssessorAreas.OfUserAsync(db, assessor.UserId, log, ct),
                row.Text("PStateName"), Users.AssessorAreas.UnitSector(row.Text("TwoDigitActivity"))) is { } outside)
            return this.Problem400(outside);

        await db.ExecuteProcAsync("SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA",
            new { ZedId = req.ZedId, Certification = level, DesktopAssessorId = assessor.UserId }, ct);
        log.LogInformation("Agency {UserId} allotted {ZedId} {Certification} to assessor {Assessor}", UserId, req.ZedId, level, assessor.UserId);
        await Emails().SendAsync(DesktopAssessmentEmails.Kind.AllottedToAssessor, req.ZedId!, level, null, ct);
        return new MessageResponse("Assessment allotted to the assessor.");
    }

    /// <param name="ReasonId">2026-11-19: the reason the agency picks (Admin → Rejection Reasons); <paramref name="Remarks"/> optional.</param>
    public sealed record RejectRequest(string? ZedId, string? Certification, string? ReasonId, string? Remarks);

    /// <summary>The agency's answer: <paramref name="Reallotted"/> when the unit went to another agency at once.</summary>
    public sealed record RejectResponse(string Message, bool Reallotted);

    /// <summary>
    /// 2026-11-19 (approved): the agency picks a reason (Admin → Rejection Reasons) and may add remarks; the reason decides
    /// whether the unit is re-allotted automatically by round robin or waits for the Master Admin (<see cref="AgencyRejections"/>).
    /// </summary>
    [HttpPost("da-allotment/reject")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<RejectResponse>> AgencyReject(RejectRequest req, [FromServices] AgencyRejections rejections, CancellationToken ct)
    {
        var level = AssessmentInput.Level(req.Certification);
        if (!AssessmentInput.IsId(req.ZedId) || level is null) return this.Problem400("Invalid request.");
        if (RejectionReasons.Find(await rejections.ReasonsAsync(ct), req.ReasonId) is not { } picked)
            return this.Problem400("Please select the reason for rejection.");
        if (!RejectionReasons.TryRemarks(req.Remarks, out var remarks, out var remarksError, picked.RemarksRequired)) return this.Problem400(remarksError!);
        var reason = RejectionReasons.LegacyText(picked, remarks);

        var row = (await List(db, UserId, RoleId, "DA", req.ZedId, Filter.None with { Certification = level }, ct))[0]
            .FirstOrDefault(r => Same(r, "ZedId", req.ZedId!) && Same(r, "Certification", level));
        // The old page offered Reject only before an assessor was chosen, or after the assessor rejected.
        if (row is null || (row.Text("DesktopAssessorId").Length > 0 && row.Text("DesktopReasonForRejection").Length == 0))
            return this.Problem400("This assessment is not allotted to your agency or can no longer be rejected.");

        await db.ExecuteProcAsync("SP_ASSESSMENT_REJECT_UNIT_FOR_DA", new { ZedId = req.ZedId, Certification = level, ReasonForRejection = reason }, ct);
        log.LogInformation("Agency {UserId} rejected {ZedId} {Certification} ({Reason})", UserId, req.ZedId, level, picked.Id);
        await Emails().SendAsync(DesktopAssessmentEmails.Kind.RejectedByAgency, req.ZedId!, level, RejectionReasons.LegacyText(picked, remarks, 2000), ct);
        var outcome = await rejections.AfterRejectAsync(req.ZedId!, level, UserId, picked, remarks, ct);
        return new RejectResponse(AgencyRejections.Message(outcome), outcome.Reallotted);
    }

    // ---------------------------------------------------------------- desktop assessor: work lists

    /// <summary>
    /// Desktop Verification screen: records allotted to the signed-in assessor (status below 4; on Surveillance from
    /// status 1, while the assessor works in the Surveillance app).
    /// </summary>
    [HttpGet("da-verification")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<ListResponse>> DaVerificationList(CancellationToken ct)
    {
        var rows = Pick((await List(db, UserId, RoleId, null, null, Filter.None, ct))[0], [.. ListFields, .. PlaceFields]);
        await AddDesktopStartedAsync(rows, ct);
        await AddOwnSiteAsync(rows, ct);
        await Monitoring.SentBackNote.AddToRowsAsync(db, log, rows, ct);
        return new ListResponse(rows);
    }

    /// <summary>2026-12-15 (approved redesign): the unit's short location (city, district, state, PIN) and size, under its name.</summary>
    internal static readonly string[] PlaceFields = ["PCity", "PDistrictName", "PStateName", "PPin", "EnterpriseType"];

    /// <summary>
    /// 2026-12-15 (the user: "show only those mode allocated to assessor"): the case's site step (Remote / Onsite) is the assessor's
    /// too when the latest row of the unit and level has the signed-in assessor as its site assessor; desktop and site may be done by
    /// two assessors, so the list's mode tags show only the parts allotted to this one.
    /// </summary>
    internal const string OwnSiteSql =
        "SELECT ZedId, Certification FROM dbo.MsmeCertifications WHERE LTRIM(RTRIM(SiteAssessorId)) = @UserId AND Id IN " +
        "(SELECT MAX(Id) FROM dbo.MsmeCertifications WHERE ZedId IN @ZedIds GROUP BY ZedId, Certification);";

    private async Task AddOwnSiteAsync(List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        foreach (var r in rows) r["OwnSite"] = false;
        var ids = rows.Select(r => r.Text("ZedId").Trim()).Where(AssessmentInput.IsId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return;
        var mine = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in ids.Chunk(1000))
                foreach (var s in await db.QuerySqlAsync<StartedRow>(OwnSiteSql, new { ZedIds = chunk, UserId = AssessmentInput.Ansi(UserId, 50) }, ct))
                    mine.Add($"{s.ZedId?.Trim()}|{s.Certification?.Trim()}");
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Desktop verification list: the assessor's own site steps could not be read");
            return;
        }
        foreach (var r in rows)
            r["OwnSite"] = mine.Contains($"{r.Text("ZedId").Trim()}|{r.Text("Certification").Trim()}");
    }

    /// <summary>
    /// 2026-12-02 (the user: "Assessment is in progress but it is still showing to assess"): DesktopStarted on the rows whose
    /// desktop assessment has begun: a checkpoint answered at the desktop stage (MsmeOptions.DaAnswer, migration 0039) or a
    /// requirement's conformance given (MsmeRequirements.Conformance), of the unit and level (SectionType).
    /// </summary>
    internal const string DesktopStartedSql =
        "SELECT ZedId, SectionType AS Certification FROM dbo.MsmeOptions WHERE ZedId IN @ZedIds AND ISNULL(DaAnswer, '') <> '' " +
        "UNION SELECT ZedId, SectionType AS Certification FROM dbo.MsmeRequirements WHERE ZedId IN @ZedIds AND ISNULL(Conformance, '') <> '';";

    public sealed record StartedRow(string? ZedId, string? Certification);

    private async Task AddDesktopStartedAsync(List<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        foreach (var r in rows) r["DesktopStarted"] = false;
        var ids = rows.Select(r => r.Text("ZedId").Trim()).Where(AssessmentInput.IsId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return;
        var started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in ids.Chunk(1000))
                foreach (var s in await db.QuerySqlAsync<StartedRow>(DesktopStartedSql, new { ZedIds = chunk }, ct))
                    started.Add($"{s.ZedId?.Trim()}|{s.Certification?.Trim()}");
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Desktop verification list: which assessments have begun could not be read (is migration 0039 applied?)");
            return;
        }
        foreach (var r in rows)
            r["DesktopStarted"] = started.Contains($"{r.Text("ZedId").Trim()}|{r.Text("Certification").Trim()}");
    }

    /// <summary>Non-Conformances screen: the assessor's records with an open NC round (DA status 4, SA status 14).</summary>
    [HttpGet("non-conformances")]
    [StaffRoles(UserRole.DesktopAssessor)]
    public async Task<ActionResult<ListResponse>> NonConformancesList(
        string? state, string? certification, string? size, string? gender, CancellationToken ct)
    {
        if (!Filters(state, certification, size, gender, out var f)) return this.Problem400("Invalid filter.");
        var rows = Pick((await List(db, UserId, RoleId, "NC", null, f, ct))[0], ListFields);
        // 2026-12-01 (the owner: NC 1 of a remote Bronze could not be reviewed): a round raised at the remote or onsite
        // assessment (status 14) is reviewed on the site assessment page, which opens for the unit's site or co-assessor.
        if (rows.Any(r => r.Text("CertificationStatus") == "14"))
        {
            var mine = await UnitsAsync(SiteNcUnitsSql);
            // 2026-12-29 (the user: "the respective NC will go to the respective assessor"): a round without an NC on the co-assessor's
            // parameters is not in the co-assessor's list; the lead, who final-submits every round, has them all.
            var othersOnly = await UnitsAsync(CoWithoutNcSql);
            rows = rows.Where(r => r.Text("CertificationStatus") != "14" || !othersOnly.Contains(Key(r))).ToList();
            foreach (var r in rows)
                r["SiteNcLink"] = r.Text("CertificationStatus") == "14" && mine.Contains(Key(r));

            async Task<HashSet<string>> UnitsAsync(string units) => (await db.QuerySqlAsync<SiteNcUnit>(units, new { UserId }, ct))
                .Select(u => $"{u.ZedId?.Trim()}|{u.Certification?.Trim()}").ToHashSet(StringComparer.OrdinalIgnoreCase);
            static string Key(IDictionary<string, object?> r) => $"{r.Text("ZedId").Trim()}|{r.Text("Certification").Trim()}";
        }
        await Monitoring.SentBackNote.AddToRowsAsync(db, log, rows, ct);
        return new ListResponse(rows);
    }

    public sealed record SiteNcUnit(string? ZedId, string? Certification);

    internal const string SiteNcUnitsSql =
        "SELECT ZedId, Certification FROM MsmeCertifications C WHERE CertificationStatus = 14 " +
        "AND (SiteAssessorId = @UserId OR (CoAssessorId = @UserId AND EXISTS (SELECT 1 FROM MsmeSections S WHERE S.ZedId = C.ZedId " +
        "AND S.SectionType = C.Certification AND S.NcCount = C.NcCount AND S.AssessorId = @UserId)))";

    /// <summary>The open rounds of a co-assessor without an NC of their own (not the unit's desktop assessor, whose list shows the round).</summary>
    internal const string CoWithoutNcSql =
        "SELECT ZedId, Certification FROM MsmeCertifications C WHERE CertificationStatus = 14 AND CoAssessorId = @UserId " +
        "AND ISNULL(SiteAssessorId, '') <> @UserId AND ISNULL(DesktopAssessorId, '') <> @UserId " +
        "AND NOT EXISTS (SELECT 1 FROM MsmeSections S WHERE S.ZedId = C.ZedId " +
        "AND S.SectionType = C.Certification AND S.NcCount = C.NcCount AND S.AssessorId = @UserId)";

    public sealed record UnitRequest(string? ZedId, string? Certification);

    [HttpPost("da-verification/accept")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> AssessorAccept(UnitRequest req, CancellationToken ct)
    {
        var level = AssessmentInput.Level(req.Certification);
        if (!AssessmentInput.IsId(req.ZedId) || level is null) return this.Problem400("Invalid request.");
        if (!await PendingForAssessor(req.ZedId!, level, ct)) return this.Problem400("This assessment is not allotted to you or was already answered.");

        await db.ExecuteProcAsync("SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA_VERIFICATION", new { ZedId = req.ZedId, Certification = level }, ct);
        log.LogInformation("Assessor {UserId} accepted {ZedId} {Certification}", UserId, req.ZedId, level);
        return new MessageResponse("Unit accepted.");
    }

    /// <summary>The assessor's rejection (back to its agency) keeps its free-text reason.</summary>
    public sealed record AssessorRejectRequest(string? ZedId, string? Certification, string? ReasonForRejection);

    [HttpPost("da-verification/reject")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.DesktopVerification)]
    public async Task<ActionResult<MessageResponse>> AssessorReject(AssessorRejectRequest req, CancellationToken ct)
    {
        var level = AssessmentInput.Level(req.Certification);
        if (!AssessmentInput.IsId(req.ZedId) || level is null) return this.Problem400("Invalid request.");
        if (AssessmentInput.Text(req.ReasonForRejection) is not { } typed) return this.Problem400("Please enter reason for rejection.");
        if (Reason(typed) is not { } reason) return this.Problem400(ReasonTooLong);
        if (Zed.Core.Data.LegacyText.Problem(reason, "reason") is { } unsaved) return this.Problem400(unsaved);
        if (!await PendingForAssessor(req.ZedId!, level, ct)) return this.Problem400("This assessment is not allotted to you or was already answered.");

        await db.ExecuteProcAsync("SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION", new { ZedId = req.ZedId, Certification = level, ReasonForRejection = reason }, ct);
        log.LogInformation("Assessor {UserId} rejected {ZedId} {Certification}", UserId, req.ZedId, level);
        await Emails().SendAsync(DesktopAssessmentEmails.Kind.RejectedByAssessor, req.ZedId!, level, reason, ct);
        return new MessageResponse("Unit rejected.");
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The record is in the assessor's Desktop Verification list, allotted to it as desktop assessor and not yet answered.</summary>
    private async Task<bool> PendingForAssessor(string zedId, string level, CancellationToken ct)
    {
        var rows = (await List(db, UserId, RoleId, null, zedId, Filter.None with { Certification = level }, ct))[0];
        return rows.Any(r => Same(r, "ZedId", zedId) && Same(r, "Certification", level) && Same(r, "DesktopAssessorId", UserId) &&
                             !Flag(r, "DesktopAccepted") && r.Text("DesktopReasonForRejection").Length == 0);
    }

    private DesktopAssessmentEmails Emails() => DesktopAssessmentEmails.Create(HttpContext.RequestServices);

    /// <summary>
    /// Reason for rejection: required; at most <see cref="ReasonMax"/> characters, what SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION keeps
    /// (migration 0163; it cut the reason to 100 characters without a word before).
    /// </summary>
    private static string? Reason(string? value) => AssessmentInput.Text(value) is { Length: <= ReasonMax } r ? r : null;

    public const int ReasonMax = 1900;

    public const string ReasonTooLong = "The reason for rejection can have at most 1900 characters.";
}
