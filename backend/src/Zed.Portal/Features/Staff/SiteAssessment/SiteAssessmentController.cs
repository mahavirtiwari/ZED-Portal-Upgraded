using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using static Zed.Portal.Features.Staff.SiteAssessment.AssessmentInputs;

namespace Zed.Portal.Features.Staff.SiteAssessment;

/// <summary>
/// Site (on-site/remote) assessment allotment and the assessor's list of allotted assessments.
/// Port of AssessmentController.SaAllotment / RemoteAssessments and the actions their views call
/// (GetList with allotmentType SA / RA, AcceptUnitForSa), all over SP_ASSESSMENT_ALLOT_LIST.
/// <para>
/// Legacy holes closed here: GetList and AcceptUnitForSa had no role check, the allotment type came
/// from the browser (any signed-in user could read any branch of the procedure), and
/// SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA updates any ZED ID without checking that the unit belongs to the
/// calling agency or that the assessors are the agency's own. Both are verified here.
/// </para>
/// <para>
/// Surveillance (ZEDCS_SURVEILLANCE Assessment/SaAllotment, Silver/Gold surveillance): the agency also enters the
/// MeetingLink of the external video meeting (http/https only), which is passed to the surveillance
/// SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA (@MeetingLink) and put in the allotment mails; the list procedure there also
/// returns units at status 9 that nobody has joined yet (re-allotment), and the original certification's lead and
/// co-assessor. Consultancy uses <see cref="ConsultancyAllotmentController"/> instead (milestones, several co-consultants).
/// </para>
/// </summary>
[Route("api/staff/site-assessment")]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
public sealed class SiteAssessmentController(ISqlExecutor db, PortalHost host, ILogger<SiteAssessmentController> log) : StaffApiController
{
    /// <summary>The only mode the old allotment pop-up offers ("Remote Assessment" is commented out there).</summary>
    public const string Onsite = "Onsite Assessment";

    private static readonly string[] AllotmentFields =
    [
        "ZedId", "Certification", "PUnitName", "EnterpriseName", "UnitAddress",
        "UnitSpocName", "UnitSpocMobileNo", "UnitSpocEmailId",
        "SiteAssessorId", "SaAssessorName", "CoAssessorName", "ReasonForRejection", "CertificationStatus", "RowNumber",
    ];

    /// <summary>
    /// Surveillance list adds the surveillance date and round, who assessed the original certification, and the current
    /// MeetingLink (RE-ALLOT opens with it). The procedure returns neither MeetingLink nor CoAssessorId: see <see cref="AllotmentSql"/>.
    /// </summary>
    private static readonly string[] SurveillanceAllotmentFields =
    [
        .. AllotmentFields, "CoAssessorId", "AssessmentDate", "SurveillanceNo",
        "LeadInCertification", "LeadNameInCertification", "CoInCertification", "CoNameInCertification", "MeetingLink",
    ];

    /// <summary>
    /// Meeting links: ZED_SURVEILLANCE MsmeCertifications.MeetingLink and SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA @MeetingLink are
    /// varchar(5000), as the old textarea's maxlength.
    /// </summary>
    public const int MaxMeetingLink = 5000;

    /// <summary>
    /// The meeting link and co-assessor of the listed units already allotted (surveillance SP_ASSESSMENT_ALLOT_LIST, agency
    /// branch, does not select them), limited to the agency's own records.
    /// </summary>
    internal const string AllotmentSql = """
        SELECT C.ZedId, C.Certification, C.MeetingLink, C.CoAssessorId
        FROM OPENJSON(@Units) WITH (ZedId varchar(50) '$.z', Certification varchar(50) '$.c') J
        JOIN dbo.MsmeCertifications C ON C.ZedId = J.ZedId AND C.Certification = J.Certification
        WHERE C.CertificationBodyUserId = @UserId
        """;

    private sealed record AllotmentRow(string? ZedId, string? Certification, string? MeetingLink, string? CoAssessorId);

    private bool Surveillance => host.System == PortalSystem.Surveillance;

    private static readonly string[] RemoteFields =
    [
        "ZedId", "Certification", "EnterpriseName", "PUnitName", "UnitAddress",
        "UnitSpocName", "UnitSpocMobileNo", "UnitSpocEmailId",
        "AgencyName", "CertificationBodyUserId", "ModeOfAssessment", "AssessmentDate", "CertificationStatus", "RowNumber",
    ];

    /// <param name="SectorActivity">V4: Manufacturing, Services or Both (null: not set, no limit).</param>
    /// <param name="Assessments">2026-11-14: the levels and modes the assessor may do (<see cref="Users.AssessorScope"/>).</param>
    /// <param name="States">2026-11-30: the assessor's applicable states (none = every one, <see cref="Users.AssessorAreas"/>).</param>
    /// <param name="NicSectors">2026-11-30: the assessor's NIC sectors, 2-digit codes (none = every one).</param>
    /// <param name="Busy">2027-01-02 (rule 81): the days an onsite assessment already takes, this agency's or another's.</param>
    public sealed record Assessor(string UserId, string UserName, string? SectorActivity = null, IReadOnlyList<Users.AssessorScope.Item>? Assessments = null,
        IReadOnlyList<string>? States = null, IReadOnlyList<string>? NicSectors = null, IReadOnlyList<BusyDays>? Busy = null);

    /// <summary>Days an assessor is taken (yyyy-MM-dd, inclusive). The unit only for this portal's case of this agency (a re-allotment does not clash with itself); another agency's is never named.</summary>
    public sealed record BusyDays(string From, string To, string? ZedId = null, string? Certification = null);

    /// <summary>
    /// 2027-01-02 (rule 81): each assessor's busy days from today on, and on each onsite unit the days its visit takes (VisitDays), so
    /// the page shows who is taken on the chosen date. The allotment checks it again. Nothing is read when no unit is onsite.
    /// </summary>
    private async Task<List<Assessor>> WithBusyAsync(IReadOnlyList<Dictionary<string, object?>> units, List<Assessor> assessors, CancellationToken ct)
    {
        var onsite = units.Where(u => u.Text("AssessmentMode") == "Onsite").ToList();
        if (onsite.Count == 0 || assessors.Count == 0) return assessors;
        foreach (var level in onsite.GroupBy(u => u.Text("Certification").Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var days = await Zed.Core.Assessment.AssessorBusyDays.DaysAsync(db, level.Key, Surveillance, log, ct);
            foreach (var u in level) u["VisitDays"] = days;
        }
        static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var source = Surveillance ? Zed.Core.Assessment.AssessorBusyDays.SurveillanceSource : Zed.Core.Assessment.AssessorBusyDays.MainSource;
        // A visit may be allotted up to a year ahead, and its days may run past that.
        var busy = await Zed.Core.Assessment.AssessorBusyDays.ForManyAsync(db, assessors.Select(a => a.UserId).ToList(), DateTime.Today, DateTime.Today.AddYears(1).AddDays(30), null, null, null, log, ct);
        return assessors.Select(a => busy.TryGetValue(a.UserId, out var taken)
            ? a with { Busy = taken.Select(b => b.OtherLogin is null && b.Source == source ? new BusyDays(Iso(b.From), Iso(b.To), b.ZedId, b.Certification) : new BusyDays(Iso(b.From), Iso(b.To))).ToList() }
            : a).ToList();
    }

    public sealed record AllotmentsResponse(IReadOnlyList<Dictionary<string, object?>> Units, IReadOnlyList<Assessor> Assessors);

    public sealed record AllotRequest(
        string? ZedId, string? Certification, string? SiteAssessorId, string? CoAssessorId,
        string? AssessmentDate, string? ModeOfAssessment, string? MeetingLink = null);

    /// <summary>Units waiting for (re-)allotment of the site assessment, and the agency's site assessors.</summary>
    [HttpGet("allotments")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.SiteVerification)]
    public async Task<ActionResult<AllotmentsResponse>> Allotments(CancellationToken ct)
    {
        var sets = await AgencyListAsync(null, null, ct);
        // 2026-12-17 (certification test): main also lists the visits whose parameters the lead has allocated (status 9) until the
        // opening meeting, so the agency can still change their date (the procedure lists 6 and 8 only).
        var listed = Surveillance ? sets[0].ToList() : [.. sets[0], .. await AllocatedVisitsAsync(sets[0], ct)];
        // 2026-12-10 (the user: a sub-user saw every state): an agency's sub-user sees the units of its own states, sector and levels.
        var scoped = await Users.ScopeFilter.ApplyAsync(HttpContext, listed, ct);
        if (!Surveillance)
        {
            // V4: each unit's kind (Manufacturing / Services) and each assessor's, so the page offers only those who match.
            var types = await Users.UserSectorActivity.SectorTypesAsync(db, log, ct);
            var rows = Pick(scoped, AllotmentFields);
            foreach (var (row, raw) in rows.Zip(scoped))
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
            // 2026-11-14: each assessor's levels and modes; the page offers, for each unit, those ticked for its level onsite.
            var scopes = await Users.AssessorScope.ByRoleAsync(db, log, ct);
            var links = await MeetingLinksAsync(rows, ct);
            // 2026-12-17: each allotted visit's date, and whether the agency may still change it (8 / 9, before the opening meeting).
            var dates = await VisitDatesAsync(rows, ct);
            foreach (var row in rows)
            {
                if (!dates.TryGetValue(UnitKey(row.Text("ZedId"), row.Text("Certification")), out var v)) continue;
                row["AssessmentDate"] = v.AssessmentDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                row["CanChangeDate"] = v.CertificationStatus is 8 or 9 && v.OpenMeetings == 0 && v.AssessmentDate is not null;
            }
            foreach (var row in rows)
            {
                var level = row.Text("Certification").Trim();
                // 2026-11-14: each unit's mode (Remote / Onsite) and, for a remote one, its saved link. 2026-11-30: by the case's own
                // flow (migration 0117), as the allotment checks it; the level's flow only for a case without one.
                var isRemote = IsRemoteFlow(await CertLevels.CaseFlows.FlowAsync(db, row.Text("ZedId").Trim(), level, log, ct));
                row["AssessmentMode"] = isRemote ? "Remote" : "Onsite";
                if (isRemote && links.TryGetValue(UnitKey(row.Text("ZedId"), level), out var link)) row["MeetingLink"] = link;
            }
            // 2026-11-30 (zedv3: an assessor ticked for Bronze onsite only was not offered): all the agency's assessors, the old
            // Assessor and Bronze Assessor lists together (only Bronze ticked makes a Bronze Assessor); the ticks decide.
            var all = AllAssessors(sets);
            var areas = await Users.AssessorAreas.OfAsync(db, all.Select(a => a.UserId), log, ct);
            return new AllotmentsResponse(rows, await WithBusyAsync(rows, all.Select(a => a with
            {
                SectorActivity = activities.GetValueOrDefault(a.UserId),
                Assessments = scopes.TryGetValue(a.UserId, out var s) ? Users.AssessorScope.Items(s) : [],
                States = areas.GetValueOrDefault(a.UserId)?.States ?? [],
                NicSectors = areas.GetValueOrDefault(a.UserId)?.NicSectors ?? [],
            }).ToList(), ct));
        }

        var units = Pick(scoped, SurveillanceAllotmentFields);
        // 2026-12-20 (migration 0259): as on main, no assessor for a unit its agency (or the Master Admin above it) no longer covers.
        foreach (var u in units)
            u["OwnerBlocked"] = !await Users.OwnerChain.AgencyCoversAsync(db, UserId, u.Text("ZedId").Trim(), u.Text("Certification").Trim(), log, ct);
        var allotted = units.Where(u => u.Text("SiteAssessorId").Length > 0).ToList();
        if (allotted.Count > 0)
        {
            var keys = System.Text.Json.JsonSerializer.Serialize(allotted.Select(u => new { z = u.Text("ZedId"), c = u.Text("Certification") }));
            var found = (await db.QuerySqlAsync<AllotmentRow>(AllotmentSql,
                    new { Units = new Dapper.DbString { Value = keys, IsAnsi = false, Length = -1 }, UserId }, ct))
                .GroupBy(r => UnitKey(r.ZedId, r.Certification)).ToDictionary(g => g.Key, g => g.First());
            foreach (var u in allotted)
            {
                if (!found.TryGetValue(UnitKey(u.Text("ZedId"), u.Text("Certification")), out var r)) continue;
                u["MeetingLink"] ??= r.MeetingLink;
                u["CoAssessorId"] ??= r.CoAssessorId;
            }
        }
        // 2026-11-14: each unit's surveillance mode (Onsite: a visit without a meeting link) and the assessors' ticks.
        // 2026-12-18 (Admin review): the round's own mode (ZED_SURVEILLANCE 0215: the Admin's mode when it was paid), else the Admin's.
        var visitOf = await CertLevels.SurveillanceRounds.VisitsAsync(db, units.Select(u => (u.Text("ZedId"), u.Text("Certification"))), log, ct);
        foreach (var u in units)
            u["AssessmentMode"] = visitOf(u.Text("ZedId"), u.Text("Certification")) == CertLevels.LevelFlows.Onsite ? "Onsite" : "Remote";
        var surveillanceScopes = await Users.AssessorScope.ByRoleAsync(db, log, ct);
        return new AllotmentsResponse(units, await WithBusyAsync(units, Assessors(sets).Select(a => a with
        {
            Assessments = surveillanceScopes.TryGetValue(a.UserId, out var sc) ? Users.AssessorScope.Items(sc) : null,
        }).ToList(), ct));
    }

    private sealed record LinkRow(string? ZedId, string? Certification, string? MeetingLink);

    /// <summary>Main (migration 0073): the meeting links of the agency's listed units.</summary>
    internal const string MeetingLinksSql = """
        SELECT C.ZedId, C.Certification, C.MeetingLink
        FROM OPENJSON(@Units) WITH (ZedId varchar(50) '$.z', Certification varchar(50) '$.c') J
        JOIN dbo.MsmeCertifications C ON C.ZedId = J.ZedId AND C.Certification = J.Certification
        WHERE C.CertificationBodyUserId = @UserId
        """;

    /// <summary>Main: the meeting links of the listed units (migration 0073); none before it.</summary>
    private async Task<Dictionary<string, string>> MeetingLinksAsync(IReadOnlyList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var result = new Dictionary<string, string>();
        if (rows.Count == 0) return result;
        try
        {
            var keys = System.Text.Json.JsonSerializer.Serialize(rows.Select(u => new { z = u.Text("ZedId"), c = u.Text("Certification") }));
            foreach (var r in await db.QuerySqlAsync<LinkRow>(MeetingLinksSql,
                         new { Units = new Dapper.DbString { Value = keys, IsAnsi = false, Length = -1 }, UserId }, ct))
                if (!string.IsNullOrWhiteSpace(r.MeetingLink)) result[UnitKey(r.ZedId, r.Certification)] = r.MeetingLink!;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Meeting links not read (is migration 0073 applied?)");
        }
        return result;
    }

    internal sealed class VisitDateRow
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public int OpenMeetings { get; init; }
    }

    /// <summary>Main: the date, status and opening meeting of the listed units the agency has allotted.</summary>
    internal const string VisitDatesSql = """
        SELECT C.ZedId, C.Certification, C.CertificationStatus, C.AssessmentDate,
               (SELECT COUNT(*) FROM dbo.Meetings M WITH (NOLOCK) WHERE M.ZedId = C.ZedId AND M.CertificationType = C.Certification AND M.MeetingType = 'Open Meeting') AS OpenMeetings
        FROM OPENJSON(@Units) WITH (ZedId varchar(50) '$.z', Certification varchar(50) '$.c') J
        JOIN dbo.MsmeCertifications C ON C.ZedId = J.ZedId AND C.Certification = J.Certification
        WHERE C.CertificationBodyUserId = @UserId AND C.SiteAssessorId IS NOT NULL
        """;

    private async Task<Dictionary<string, VisitDateRow>> VisitDatesAsync(IReadOnlyList<Dictionary<string, object?>> rows, CancellationToken ct)
    {
        var allotted = rows.Where(r => r.Text("SiteAssessorId").Length > 0).ToList();
        if (allotted.Count == 0) return [];
        try
        {
            var keys = System.Text.Json.JsonSerializer.Serialize(allotted.Select(u => new { z = u.Text("ZedId"), c = u.Text("Certification") }));
            return (await db.QuerySqlAsync<VisitDateRow>(VisitDatesSql, new { Units = new Dapper.DbString { Value = keys, IsAnsi = false, Length = -1 }, UserId }, ct))
                .GroupBy(r => UnitKey(r.ZedId, r.Certification)).ToDictionary(g => g.Key, g => g.First());
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Visit dates of the agency's units not read");
            return [];
        }
    }

    /// <summary>
    /// Main: the agency's visits whose parameters the lead allocated (status 9) and whose opening meeting is not held, with the
    /// columns the list reads from SP_ASSESSMENT_ALLOT_LIST (SA branch).
    /// </summary>
    internal const string AllocatedVisitsSql = """
        SELECT P.ZedId, P.Certification, M.PUnitName, M.EnterpriseName, CONCAT(M.PAddress, ', ', M.PDistrictName, ', ', M.PStateName, '-', M.PPin) AS UnitAddress,
               M.OwnerName AS UnitSpocName, M.MobileNo AS UnitSpocMobileNo, M.EmailId AS UnitSpocEmailId,
               P.SiteAssessorId, UD.UserName AS SaAssessorName, UC.UserName AS CoAssessorName, P.ReasonForRejection, P.CertificationStatus,
               M.Activity, M.TwoDigitActivity, M.PStateName
        FROM dbo.MsmeCertifications P
        INNER JOIN dbo.Msme M ON M.ZedId = P.ZedId
        LEFT JOIN dbo.Users UD ON UD.UserId = P.SiteAssessorId
        LEFT JOIN dbo.Users UC ON UC.UserId = P.CoAssessorId
        WHERE P.CertificationBodyUserId = @UserId AND P.CertificationStatus = 9 AND P.SiteAssessorId IS NOT NULL AND CHARINDEX('_', P.ZedId) = 0
          AND NOT EXISTS (SELECT 1 FROM dbo.Meetings T WITH (NOLOCK) WHERE T.ZedId = P.ZedId AND T.CertificationType = P.Certification AND T.MeetingType = 'Open Meeting')
        ORDER BY P.Id DESC;
        """;

    internal sealed class AllocatedVisitRow
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? PUnitName { get; init; }
        public string? EnterpriseName { get; init; }
        public string? UnitAddress { get; init; }
        public string? UnitSpocName { get; init; }
        public string? UnitSpocMobileNo { get; init; }
        public string? UnitSpocEmailId { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? SaAssessorName { get; init; }
        public string? CoAssessorName { get; init; }
        public string? ReasonForRejection { get; init; }
        public int? CertificationStatus { get; init; }
        public string? Activity { get; init; }
        public string? TwoDigitActivity { get; init; }
        public string? PStateName { get; init; }
    }

    private async Task<List<IDictionary<string, object?>>> AllocatedVisitsAsync(IReadOnlyList<IDictionary<string, object?>> listed, CancellationToken ct)
    {
        try
        {
            var have = listed.Select(r => UnitKey(r.Text("ZedId"), r.Text("Certification"))).ToHashSet();
            return (await db.QuerySqlAsync<AllocatedVisitRow>(AllocatedVisitsSql, new { UserId = Assessment.AssessmentInput.Ansi(UserId) }, ct))
                .Where(r => have.Add(UnitKey(r.ZedId, r.Certification)))
                .Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["ZedId"] = r.ZedId, ["Certification"] = r.Certification, ["PUnitName"] = r.PUnitName, ["EnterpriseName"] = r.EnterpriseName,
                    ["UnitAddress"] = r.UnitAddress, ["UnitSpocName"] = r.UnitSpocName, ["UnitSpocMobileNo"] = r.UnitSpocMobileNo,
                    ["UnitSpocEmailId"] = r.UnitSpocEmailId, ["SiteAssessorId"] = r.SiteAssessorId, ["SaAssessorName"] = r.SaAssessorName,
                    ["CoAssessorName"] = r.CoAssessorName, ["ReasonForRejection"] = r.ReasonForRejection, ["CertificationStatus"] = r.CertificationStatus,
                    ["RowNumber"] = 0, ["Activity"] = r.Activity, ["TwoDigitActivity"] = r.TwoDigitActivity, ["PStateName"] = r.PStateName,
                })
                .ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The agency's allocated visits not read");
            return [];
        }
    }

    private static string UnitKey(string? zedId, string? certification) =>
        $"{zedId?.Trim().ToUpperInvariant()}|{certification?.Trim().ToUpperInvariant()}";

    /// <summary>Allots (or re-allots) the on-site assessment of one of the agency's units.</summary>
    [HttpPost("allotments")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.SiteVerification)]
    public async Task<ActionResult<MessageResponse>> Allot(AllotRequest req, CancellationToken ct)
    {
        var zedId = req.ZedId?.Trim();
        var certification = await CaseSiteLevelAsync(db, zedId, req.Certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        var lead = req.SiteAssessorId?.Trim();
        var co = string.IsNullOrWhiteSpace(req.CoAssessorId) ? null : req.CoAssessorId.Trim();
        var date = IsoDate(req.AssessmentDate);
        var today = DateOnly.FromDateTime(DateTime.Now);

        // 2026-11-14: on main the level's flow decides the mode (Desktop + Remote / Remote only: a remote assessment with a
        // meeting link; the others onsite). Surveillance stays the meeting-link flow of its procedure.
        // 2026-11-27: the case's own flow (migration 0117), else its level's.
        var remote = !Surveillance && certification is not null && IsId(zedId) && IsRemoteFlow(await CertLevels.CaseFlows.FlowAsync(db, zedId!, certification, log, ct));
        // 2026-11-14 (Onsite surveillance): the level's surveillance Mode of assessment is Onsite: an onsite visit, no link.
        // 2026-12-18: the round's own mode (0215), else the Admin's.
        var onsiteVisit = Surveillance && certification is not null && IsId(zedId)
            && await CertLevels.SurveillanceRounds.VisitAsync(db, zedId!, certification, log, ct) == CertLevels.LevelFlows.Onsite;
        var mode = remote ? Remote.RemoteAssessmentController.RemoteMode : Onsite;
        if (!IsId(zedId) || certification is null || !IsId(lead) || (co is not null && !IsId(co)) ||
            date is null || req.ModeOfAssessment?.Trim() != mode)
            return this.Problem400("Please select valid data.");
        if (VisitDates.Problem(date.Value, today) is { } badDate)
            return this.Problem400(badDate);
        if (co is not null && string.Equals(co, lead, StringComparison.OrdinalIgnoreCase))
            return this.Problem400("Lead Assessor and Co Assessor must be different.");
        // Surveillance's procedure takes @MeetingLink; a main remote assessment keeps it in MsmeCertifications.MeetingLink
        // (migration 0073), written after the procedure.
        var needsLink = (Surveillance && !onsiteVisit) || remote;
        var meetingLink = needsLink ? AssessmentInputs.WebLink(req.MeetingLink, MaxMeetingLink) : null;
        if (needsLink && meetingLink is null)
            return this.Problem400("Please enter a valid meeting link (starting with https:// or http://).");

        // The unit must be in this agency's list, in the state where the old page offered ALLOT/RE-ALLOT.
        var sets = await AgencyListAsync(zedId, certification, ct);
        var unit = sets[0].FirstOrDefault(r => Same(r, "ZedId", zedId!) && Same(r, "Certification", certification));
        if (unit is null)
            return NotFound();
        if (unit.Text("SiteAssessorId").Length == 0 && unit.Text("ReasonForRejection").Length > 0)
            return this.Problem400("This unit cannot be allotted.");

        // Main: the old two lists together (2026-11-30); Surveillance: its one list.
        var assessors = Surveillance ? Assessors(sets) : AllAssessors(sets);
        if (!assessors.Any(a => string.Equals(a.UserId, lead, StringComparison.OrdinalIgnoreCase)) ||
            (co is not null && !assessors.Any(a => string.Equals(a.UserId, co, StringComparison.OrdinalIgnoreCase))))
            return this.Problem400("Please select an assessor of your agency.");
        // 2026-12-20 (migration 0259): the agency's own cover and its Master Admin's limit its assessors.
        if (!await Users.OwnerChain.AgencyCoversAsync(db, UserId, zedId!, certification!, log, ct))
            return this.Problem400(Users.OwnerChain.AssessorRefusal);
        if (onsiteVisit)
        {
            // The assessors must be ticked for the level onsite (their surveillance copy of Users.AssessmentModes).
            foreach (var id in new[] { lead, co }.OfType<string>())
                if (!Users.AssessorScope.Has(await Users.AssessorScope.OfUserAsync(db, id!, log, ct), certification!, Users.AssessorScope.OnsiteMode))
                    return this.Problem400($"{id} is not ticked for {Zed.Core.Data.LevelRegistry.NameOf(certification)} onsite assessment. The agency can tick it on the assessor's page.");
        }
        if (!Surveillance)
        {
            var category = Users.UserSectorActivity.UnitCategory(unit.Text("Activity"), unit.Text("TwoDigitActivity"),
                await Users.UserSectorActivity.SectorTypesAsync(db, log, ct));
            foreach (var id in new[] { lead, co }.OfType<string>())
            {
                if (await Users.UserSectorActivity.OfUserAsync(db, id!, log, ct) is var activity && !Users.UserSectorActivity.Serves(activity, category))
                    return this.Problem400($"{id} assesses {activity} units only; the unit is {category}.");
                // 2026-11-14: the assessor must be ticked for the level in this mode (remote or onsite).
                if (!Users.AssessorScope.Has(await Users.AssessorScope.OfUserAsync(db, id!, log, ct), certification!,
                        remote ? Users.AssessorScope.RemoteMode : Users.AssessorScope.OnsiteMode))
                    return this.Problem400($"{id} is not ticked for {Zed.Core.Data.LevelRegistry.NameOf(certification)} {(remote ? "remote" : "onsite")} assessment. The agency can tick it on the assessor's page.");
                // 2026-11-30: the assessor must cover the unit's plant state and NIC sector (none listed: every one).
                if (Users.AssessorAreas.Refusal(id!, await Users.AssessorAreas.OfUserAsync(db, id!, log, ct), unit.Text("PStateName"),
                        Users.AssessorAreas.UnitSector(unit.Text("TwoDigitActivity"))) is { } outside)
                    return this.Problem400(outside);
            }
        }

        // 2026-11-21 (the product owner): one onsite assessment at a time. An onsite allotment keeps its assessors busy from the
        // date for the level's man-days (the surveillance visit's on the Surveillance portal); both must be free on all of them.
        if (!remote && (!Surveillance || onsiteVisit))
        {
            var days = await Zed.Core.Assessment.AssessorBusyDays.DaysAsync(db, certification!, Surveillance, log, ct);
            var from = date.Value.ToDateTime(TimeOnly.MinValue);
            var source = Surveillance ? Zed.Core.Assessment.AssessorBusyDays.SurveillanceSource : Zed.Core.Assessment.AssessorBusyDays.MainSource;
            foreach (var id in new[] { lead, co }.OfType<string>())
            {
                var busy = await Zed.Core.Assessment.AssessorBusyDays.ForAsync(db, id, from, from.AddDays(days - 1), source, zedId, certification, log, ct);
                if (busy.Count > 0) return this.Problem400(Zed.Core.Assessment.AssessorBusyDays.AllotRefusal(id, busy[0]));
            }
        }

        try
        {
            var assessmentDate = date.Value.ToString("yyyy-MM-dd");
            if (onsiteVisit)
            {
                await db.ExecuteProcAsync(OnsiteVisitProcedure,
                    new { ZedId = zedId, Certification = certification, SiteAssessorId = lead, CoAssessorId = co, AssessmentDate = assessmentDate }, ct);
                var visitMails = ActivatorUtilities.CreateInstance<SiteAllotmentEmails>(HttpContext.RequestServices);
                await visitMails.SendOnsiteAllotmentAsync(zedId!, certification, ct);
                return new MessageResponse("Unit allotted for an onsite surveillance visit.");
            }
            object args = Surveillance
                ? new { ZedId = zedId, Certification = certification, SiteAssessorId = lead, CoAssessorId = co, AssessmentDate = assessmentDate, ModeOfAssessment = Onsite, MeetingLink = meetingLink }
                : new { ZedId = zedId, Certification = certification, SiteAssessorId = lead, CoAssessorId = co, AssessmentDate = assessmentDate, ModeOfAssessment = mode };
            await db.ExecuteProcAsync("SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA", args, ct);
            // A meeting-link surveillance is no onsite visit (a unit re-allotted after an onsite allotment).
            if (Surveillance) await ClearVisitAsync(zedId!, certification, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            log.LogError(ex, "Site assessment allotment failed for {ZedId} {Certification}", zedId, certification);
            return this.Problem400("Unable to allot the unit. Please try again.");
        }

        var linkNote = "";
        if (remote && !await SaveMeetingLinkAsync(zedId!, certification, meetingLink!, ct))
            linkNote = " The meeting link could not be saved: please ask the administrator to apply database migration 0073.";

        var mails = ActivatorUtilities.CreateInstance<SiteAllotmentEmails>(HttpContext.RequestServices);
        if (Surveillance) await mails.SendSurveillanceAllotmentAsync(zedId!, certification, ct);
        else if (remote) await mails.SendRemoteAllotmentAsync(zedId!, certification, meetingLink!, ct);
        else await mails.SendOnsiteAllotmentAsync(zedId!, certification, ct);
        return new MessageResponse("Unit allotted." + linkNote);
    }

    // ------------------------------------------------------------------ visit date

    /// <param name="AssessmentDate">yyyy-MM-dd.</param>
    /// <param name="Reason">Optional: why the date moves (put in the mails and the history).</param>
    public sealed record VisitDateRequest(string? ZedId, string? Certification, string? AssessmentDate, string? Reason);

    public const int MaxVisitDateReason = 500;

    public const string VisitDateClosed = "The visit date can be changed only after the allotment and before the opening meeting.";

    /// <summary>The agency's allotted visit of a unit (main), with its date and assessors.</summary>
    internal const string VisitSql = """
        SELECT TOP (1) C.CertificationStatus, C.AssessmentDate, C.ModeOfAssessment, C.SiteAssessorId, C.CoAssessorId,
               (SELECT COUNT(*) FROM dbo.Meetings M WITH (NOLOCK) WHERE M.ZedId = C.ZedId AND M.CertificationType = C.Certification AND M.MeetingType = 'Open Meeting') AS OpenMeetings
        FROM dbo.MsmeCertifications C
        WHERE C.ZedId = @ZedId AND C.Certification = @Certification AND C.CertificationBodyUserId = @UserId;
        """;

    /// <summary>The new date, only while the visit is still allotted (8) or allocated (9) and its opening meeting not held.</summary>
    internal const string VisitDateSql = """
        UPDATE dbo.MsmeCertifications SET AssessmentDate = @Date
        WHERE ZedId = @ZedId AND Certification = @Certification AND CertificationBodyUserId = @UserId AND CertificationStatus IN (8, 9)
          AND SiteAssessorId IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM dbo.Meetings M WHERE M.ZedId = @ZedId AND M.CertificationType = @Certification AND M.MeetingType = 'Open Meeting');
        SELECT @@ROWCOUNT;
        """;

    public sealed class VisitRow
    {
        public int? CertificationStatus { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public string? ModeOfAssessment { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public int OpenMeetings { get; init; }
    }

    /// <summary>"December 20, 2026", as the allotment mails write the date (SP_EMAIL_GET_DETAILS FinalSaDate).</summary>
    private static string MailDate(DateTime d) => d.ToString("MMMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// 2026-12-17 (certification test: the agency could not move a visit after allotting it): the agency changes the date of an
    /// allotted remote / onsite assessment (status 8, or 9 once the lead allocated the parameters) until the opening meeting. An
    /// onsite visit's lead and co-assessor must be free on all the new days (one onsite assessment at a time). The new date is in
    /// the unit's history, and the unit and both assessors are mailed (Admin → Email Templates). The ZED SA app starts the visit on
    /// the new date (ScheduledStart).
    /// </summary>
    [HttpPost("visit-date")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.SiteVerification)]
    public async Task<ActionResult<MessageResponse>> ChangeVisitDate(VisitDateRequest req, CancellationToken ct)
    {
        if (Surveillance) return this.Problem400("The visit date of a surveillance assessment is changed by allotting it again.");
        var zedId = req.ZedId?.Trim();
        var certification = await CaseSiteLevelAsync(db, zedId, req.Certification, log, ct);
        var date = IsoDate(req.AssessmentDate);
        if (!IsId(zedId) || certification is null || date is null) return this.Problem400("Please select valid data.");
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (VisitDates.Problem(date.Value, today) is { } badDate) return this.Problem400(badDate);
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim();
        if (reason is { Length: > MaxVisitDateReason }) return this.Problem400($"The reason must be at most {MaxVisitDateReason} characters.");
        if (Zed.Core.Data.LegacyText.Problem(reason, "reason") is { } unsaved) return this.Problem400(unsaved);

        var args = new { ZedId = Assessment.AssessmentInput.Ansi(zedId), Certification = Assessment.AssessmentInput.Ansi(certification), UserId = Assessment.AssessmentInput.Ansi(UserId) };
        var visit = (await db.QuerySqlAsync<VisitRow>(VisitSql, args, ct)).FirstOrDefault();
        if (visit is null) return NotFound();
        if (visit.CertificationStatus is not (8 or 9) || string.IsNullOrWhiteSpace(visit.SiteAssessorId) || visit.OpenMeetings > 0)
            return this.Problem400(VisitDateClosed);
        var from = date.Value.ToDateTime(TimeOnly.MinValue);
        if (visit.AssessmentDate?.Date == from) return this.Problem400("The visit is already on this date.");

        // One onsite assessment at a time: both assessors free on every day of the visit at its new date (this visit left out).
        var remote = string.Equals(visit.ModeOfAssessment?.Trim(), Remote.RemoteAssessmentController.RemoteMode, StringComparison.OrdinalIgnoreCase);
        if (!remote)
        {
            var days = await Zed.Core.Assessment.AssessorBusyDays.DaysAsync(db, certification, false, log, ct);
            foreach (var id in new[] { visit.SiteAssessorId, visit.CoAssessorId }.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!.Trim()))
            {
                var busy = await Zed.Core.Assessment.AssessorBusyDays.ForAsync(db, id, from, from.AddDays(days - 1),
                    Zed.Core.Assessment.AssessorBusyDays.MainSource, zedId, certification, log, ct);
                if (busy.Count > 0) return this.Problem400(Zed.Core.Assessment.AssessorBusyDays.AllotRefusal(id, busy[0]));
            }
        }

        var changed = (await db.QuerySqlAsync<int>(VisitDateSql, new { args.ZedId, args.Certification, args.UserId, Date = from }, ct)).FirstOrDefault();
        if (changed == 0) return this.Problem400(VisitDateClosed);
        var oldDate = visit.AssessmentDate is { } old ? MailDate(old) : "not set";
        var newDate = MailDate(from);
        log.LogInformation("Agency {UserId} ({ActorId}) moved the visit of {ZedId} {Certification} from {Old} to {New}", UserId, ActorId, zedId, certification, oldDate, newDate);
        await Monitoring.CaseHistory.RecordAsync(db, log, 0, zedId!, certification, Monitoring.CaseHistory.VisitDateChanged,
            $"{(remote ? "Remote" : "Onsite")} assessment date changed from {oldDate} to {newDate} by {Monitoring.CaseHistory.Who("Agency", ActorName, ActorId)}."
            + (reason is null ? "" : " Reason: " + string.Join(' ', reason.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim()),
            null, ct);
        var mailed = await Monitoring.CaseStepEmails.Create(HttpContext.RequestServices).VisitDateChangedAsync(zedId!, certification, remote, oldDate, newDate, reason, ct);
        return new MessageResponse(mailed ? $"Visit date changed to {newDate}. The unit and the assessors have been mailed." : $"Visit date changed to {newDate}.");
    }

    /// <param name="ReasonId">2026-11-19: the reason the agency picks (Admin → Rejection Reasons); <paramref name="Remarks"/> optional.</param>
    public sealed record RejectRequest(string? ZedId, string? Certification, string? ReasonId, string? Remarks);

    /// <summary>SP_ASSESSMENT_REJECT_UNIT_FOR_SA takes @ReasonForRejection varchar(100) (as on Consultancy's CO reject).</summary>
    public const int MaxReason = 100;

    /// <summary>
    /// 2026-11-18 (the user: "accept, reject, view details ... similar to combination one"): the agency returns a unit of its
    /// site-assessment allotment list to the ZED team, as it rejects a desktop allotment. Only while no site assessor is
    /// allotted and only once (the Consultancy CO's rule). SP_ASSESSMENT_REJECT_UNIT_FOR_SA (the legacy procedure, same in
    /// main and Surveillance) sets ReasonForRejection and AcceptOrRejectDate on the unit's level row and writes the history;
    /// the status (6 / 8) and the agency stay, so the unit shows "Rejected" in this list without actions, and comes back to the
    /// Master Admin's Allot list (re-allot: SP_ASSESSMENT_ALLOT_TO_AGENCY clears the reason). The ZED team inbox is told by mail
    /// (the desktop rejection's mail, "Rejection by Agency").
    /// </summary>
    [HttpPost("allotments/reject")]
    [StaffRoles(UserRole.Agency)]
    [SubRole(SubRoles.SiteVerification)]
    public async Task<ActionResult<Assessment.DesktopAllotmentController.RejectResponse>> Reject(RejectRequest req,
        [FromServices] Assessment.AgencyRejections rejections, CancellationToken ct)
    {
        var zedId = req.ZedId?.Trim();
        var certification = await CaseSiteLevelAsync(db, zedId, req.Certification, log, ct);   // 2026-11-27: or the case's flow (0117)
        if (!IsId(zedId) || certification is null) return this.Problem400("Please select valid data.");
        // 2026-11-19 (approved): a reason from Admin → Rejection Reasons and optional remarks (Assessment.AgencyRejections).
        if (Assessment.RejectionReasons.Find(await rejections.ReasonsAsync(ct), req.ReasonId) is not { } picked)
            return this.Problem400("Please select the reason for rejection.");
        if (!Assessment.RejectionReasons.TryRemarks(req.Remarks, out var remarks, out var remarksError, picked.RemarksRequired)) return this.Problem400(remarksError!);
        var reason = Assessment.RejectionReasons.LegacyText(picked, remarks, MaxReason);

        var sets = await AgencyListAsync(zedId, certification, ct);
        var unit = sets[0].FirstOrDefault(r => Same(r, "ZedId", zedId!) && Same(r, "Certification", certification));
        if (unit is null) return NotFound();
        if (unit.Text("SiteAssessorId").Length > 0 || unit.Text("ReasonForRejection").Length > 0)
            return this.Problem400("This unit can no longer be rejected.");

        await db.ExecuteProcAsync("SP_ASSESSMENT_REJECT_UNIT_FOR_SA", new { ZedId = zedId, Certification = certification, ReasonForRejection = reason }, ct);
        log.LogInformation("Agency {UserId} rejected the site assessment of {ZedId} {Certification} ({Reason})", UserId, zedId, certification, picked.Id);
        await Assessment.DesktopAssessmentEmails.Create(HttpContext.RequestServices)
            .SendAsync(Assessment.DesktopAssessmentEmails.Kind.RejectedByAgency, zedId!, certification, Assessment.RejectionReasons.LegacyText(picked, remarks, 2000), ct);
        var outcome = await rejections.AfterRejectAsync(zedId!, certification, UserId, picked, remarks, ct);
        return new Assessment.DesktopAllotmentController.RejectResponse(Assessment.AgencyRejections.Message(outcome), outcome.Reallotted);
    }

    /// <summary>Surveillance (migration 0075): the agency's allotment of an onsite surveillance visit.</summary>
    public const string OnsiteVisitProcedure = "SP_V4_SURVEILLANCE_ACCEPT_ONSITE";

    internal const string ClearVisitSql =
        "UPDATE dbo.MsmeCertifications SET AssessmentVisit = NULL WHERE ZedId = @ZedId AND Certification = @Certification AND AssessmentVisit IS NOT NULL;";

    private async Task ClearVisitAsync(string zedId, string level, CancellationToken ct)
    {
        try { await db.ExecuteSqlAsync(ClearVisitSql, new { ZedId = zedId, Certification = level }, ct); }
        catch (System.Data.Common.DbException ex) { log.LogDebug(ex, "AssessmentVisit not cleared (migration 0075 not applied)"); }
    }

    /// <summary>Desktop + Remote and Remote only are assessed remotely (2026-11-14, <see cref="CertLevels.LevelFlows"/>).</summary>
    internal static bool IsRemoteFlow(string flow) => flow is CertLevels.LevelFlows.DesktopRemote or CertLevels.LevelFlows.Remote;

    /// <summary>Main (migration 0073): the remote assessment's meeting link on the unit's level row.</summary>
    internal const string SaveMeetingLinkSql =
        "UPDATE dbo.MsmeCertifications SET MeetingLink = @MeetingLink WHERE ZedId = @ZedId AND Certification = @Certification;";

    private async Task<bool> SaveMeetingLinkAsync(string zedId, string certification, string link, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveMeetingLinkSql, new { ZedId = zedId, Certification = certification, MeetingLink = link }, ct);
            return true;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Meeting link of {ZedId} {Certification} not saved (is migration 0073 applied?)", zedId, certification);
            return false;
        }
    }

    /// <summary>Remote/on-site assessments allotted to the signed-in assessor (lead or co-assessor).</summary>
    [HttpGet("remote-assessments")]
    [StaffRoles(UserRole.DesktopAssessor)]
    [SubRole(SubRoles.SiteVerification)]
    public async Task<ActionResult<IReadOnlyList<Dictionary<string, object?>>>> RemoteAssessments(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_ASSESSMENT_ALLOT_LIST",
            new { UserId, RoleId = ((int)UserRole.DesktopAssessor).ToString(), AllotmentType = "RA" }, ct);
        var rows = Pick(sets[0], RemoteFields);
        // 2026-11-14 (Onsite surveillance): which surveillance units are onsite visits (assessed in the app, reviewed at 13).
        if (Surveillance)
            foreach (var row in rows)
                if (await Remote.RemoteAssessmentController.OnsiteVisitAsync(db, row.Text("ZedId"), row.Text("Certification"), log, ct))
                    row["OnsiteVisit"] = true;
        return rows;
    }

    /// <summary>SA branch of the agency list: CertificationBodyUserId = the signed-in agency, status 6 or 8.</summary>
    private Task<ResultSets> AgencyListAsync(string? zedId, string? certification, CancellationToken ct) =>
        db.QueryProcMultipleAsync("SP_ASSESSMENT_ALLOT_LIST", new
        {
            UserId,
            RoleId = ((int)UserRole.Agency).ToString(),
            AllotmentType = "SA",
            ZedId = zedId,
            CertificationType = certification,
        }, ct);

    /// <summary>Second result set: the agency's active site assessors (Users.CreatedBy = agency).</summary>
    private static List<Assessor> Assessors(ResultSets sets) =>
        sets[1].Select(r => new Assessor(r.Text("UserId"), r.Text("UserName"))).Where(a => a.UserId.Length > 0).ToList();

    /// <summary>
    /// Main: the second and third result sets together (the old Assessors and Bronze Assessors, with the site permission), once
    /// each. 2026-11-30: an assessor ticked for Bronze only is a Bronze Assessor and was in the third set only, never offered.
    /// </summary>
    private static List<Assessor> AllAssessors(ResultSets sets) =>
        sets[1].Concat(sets.Count > 2 ? sets[2] : []).Select(r => new Assessor(r.Text("UserId"), r.Text("UserName")))
            .Where(a => a.UserId.Length > 0).GroupBy(a => a.UserId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
}
