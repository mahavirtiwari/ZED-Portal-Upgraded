using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-11-18 (approved monitoring design, the user's decisions "TAT and monitoring"): what the monitoring pages of the three
/// portals add to the rows of SP_MONITORING_GET_LIST, from one read of the portal's own records (<see cref="FactsSql"/>):
/// <list type="bullet">
/// <item>the sub-section of each case: Desktop assessment (status below 8) or Site assessment (8 and above) on the
/// assessment portals; the milestone (NcCount) on the Consultancy portal (<see cref="TrackOf"/>);</item>
/// <item>the date the page's date range means, which follows the stage: Scheduled → allotted on, In progress → assessment
/// date, Quality check → submitted on, Non-conformance → NC raised on, Rejected → rejected on (<see cref="StageDate"/>);</item>
/// <item>where a site assessment in progress is (<see cref="StepOf"/>: parameters distributed, opening meeting conducted,
/// submitted through the mobile app) and whether its submission through the app is pending past the level's man-days
/// (<see cref="LevelManDays.SubmissionPending"/>);</item>
/// <item>its TAT from the Admin's rules (<see cref="TatEvaluator"/>): due date, how late, the delay chip;</item>
/// <item>the stage cards' counts per sub-section and how many are delayed (<see cref="Stages"/>), scoped as the list.</item>
/// </list>
/// </summary>
public static class MonitoringInsights
{
    public const string Desktop = TatCatalog.Desktop;
    public const string Site = TatCatalog.Site;

    public const string StepDistributed = "distributed";
    public const string StepOpening = "opening";
    public const string StepSubmitted = "submitted";

    /// <summary>Monitoring stages (the list's @Status): scheduled, in progress, NC, quality check, rejected.</summary>
    public static readonly int[] StageStatuses = [2, 3, 4, 5, 7];

    /// <summary>The certification statuses the stages cover (any portal; main also 6 waiting for the site allotment, <see cref="Waiting"/>).</summary>
    private static readonly int[] Covered = [1, 2, 3, 4, 5, 7, 8, 9, 13, 14, 15, 17];

    /// <summary>
    /// 2026-12-18 (settings review: Monitoring never timed the wait before acceptance nor status 6): the status of a case allotted to an
    /// agency whose desktop assessor has not accepted it yet (main 2, Surveillance 1; the monitoring procedures list accepted cases
    /// only); null on Consultancy.
    /// </summary>
    public static int? WaitingStatus(PortalSystem system) => system switch
    {
        PortalSystem.Main => 2,
        PortalSystem.Surveillance => 1,
        _ => null,
    };

    /// <summary>
    /// A case the monitoring procedure does not list, timed in the "not started" stage (2): allotted and not accepted yet, or on
    /// main at status 6 without a certificate (desktop done, the site allotment awaited; 6 with DaCertificateNo is certified).
    /// </summary>
    public static bool Waiting(PortalSystem system, Fact f) =>
        (WaitingStatus(system) is { } w && f.Status == w && !f.DesktopAccepted) || (system == PortalSystem.Main && f.Status == 6);

    /// <summary>One case as the portal records it (MsmeCertifications, its MsmeHistory lines, the app's meetings).</summary>
    public sealed class Fact
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public DateTime? AssessmentDate { get; init; }
        public string? ModeOfAssessment { get; init; }
        public int? JoinRoomStatus { get; init; }
        public bool DesktopAccepted { get; init; }
        public int? IsSelfieSynced { get; init; }
        public int? NcCount { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public DateTime? DesktopAcceptOrRejectDate { get; init; }
        public DateTime? OpenMeetingOn { get; init; }
        public DateTime? CloseMeetingOn { get; init; }
        public DateTime? DistributedOn { get; init; }
        // MsmeHistory.StatusType, the latest line of each (TatCatalog's sources).
        public DateTime? ApplicationReceived { get; init; }
        public DateTime? BasicInfoStatus { get; init; }
        public DateTime? AgencyAlloted { get; init; }
        public DateTime? DocVerifiAllot { get; init; }
        public DateTime? DesktopVerification { get; init; }
        public DateTime? BronzeDesktopVerification { get; init; }
        public DateTime? ScheduledOn { get; init; }
        public DateTime? Completed { get; init; }
        public DateTime? Nc1Raised { get; init; }
        public DateTime? NcClosed { get; init; }
        public DateTime? GetCertified { get; init; }
        public DateTime? CoAlloted { get; init; }
        public DateTime? AllocationCompleted { get; init; }
        public DateTime? BdsScheduledOn { get; init; }
        public DateTime? HapScheduledOn { get; init; }
        public DateTime? SubmittedByConsultant { get; init; }

        public int Status => CertificationStatus ?? 0;
        public bool Remote => string.Equals(ModeOfAssessment?.Trim(), "Remote Assessment", StringComparison.OrdinalIgnoreCase);
        /// <summary>As SQL reads "ModeOfAssessment != 'Remote Assessment'": false when the mode is not set.</summary>
        public bool NotRemote => !string.IsNullOrWhiteSpace(ModeOfAssessment) && !Remote;

        /// <summary>The history dates by source (MsmeHistory.StatusType and TatCatalog's @ sources).</summary>
        public IReadOnlyDictionary<string, DateTime?> Sources() => new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ApplicationReceived"] = ApplicationReceived, ["BasicInfoStatus"] = BasicInfoStatus, ["AgencyAlloted"] = AgencyAlloted,
            ["DocVerifiAllot"] = DocVerifiAllot, ["DesktopVerification"] = DesktopVerification, ["BronzeDesktopVerification"] = BronzeDesktopVerification,
            ["ScheduledOn"] = ScheduledOn, ["Completed"] = Completed, ["Nc1Raised"] = Nc1Raised, ["NcClosed"] = NcClosed, ["GetCertified"] = GetCertified,
            ["CoAlloted"] = CoAlloted, ["AllocationCompleted"] = AllocationCompleted, ["BdsScheduledOn"] = BdsScheduledOn,
            ["HapScheduledOn"] = HapScheduledOn, ["SubmittedByConsultant"] = SubmittedByConsultant,
            [TatCatalog.OpenMeeting] = OpenMeetingOn, [TatCatalog.CloseMeeting] = CloseMeetingOn, [TatCatalog.Distributed] = DistributedOn,
        };
    }

    private static readonly string[] HistoryColumns =
    [
        "ApplicationReceived", "BasicInfoStatus", "AgencyAlloted", "DocVerifiAllot", "DesktopVerification", "BronzeDesktopVerification",
        "ScheduledOn", "Completed", "Nc1Raised", "NcClosed", "GetCertified", "CoAlloted", "AllocationCompleted", "BdsScheduledOn",
        "HapScheduledOn", "SubmittedByConsultant",
    ];

    /// <summary>The start of <see cref="FactsSql"/> (the same on every portal).</summary>
    public const string FactsPrefix = "SELECT C.Id, C.ZedId, C.Certification, C.CertificationStatus, C.CertificationStatusDate,";

    /// <summary>
    /// Every case of the levels in the stages' statuses (an agency: its own), with the latest date of each history line the
    /// TAT reads, the app's opening and closing meetings and the lead assessor's parameter distribution. As the monitoring
    /// procedures: the agency accepted the case (DesktopAccepted), on Surveillance also a site rejection (17). Only
    /// ZED_SURVEILLANCE has IsSelfieSynced (its scheduled / in progress split).
    /// </summary>
    public static string FactsSql(PortalSystem system)
    {
        var history = string.Join(", ", HistoryColumns.Select(c => $"MAX(CASE WHEN StatusType = '{c}' THEN CreatedDate END) AS {c}"));
        var selfie = system == PortalSystem.Surveillance ? "C.IsSelfieSynced" : "CAST(NULL AS int)";
        var accepted = system == PortalSystem.Surveillance ? "(C.DesktopAccepted = 1 OR C.CertificationStatus = 17)" : "C.DesktopAccepted = 1";
        // 2026-12-18: also the allotted cases not accepted yet, and main's status 6 without a certificate (Waiting).
        if (WaitingStatus(system) is { } w)
            accepted = $"({accepted} OR (C.CertificationStatus = {w} AND ISNULL(C.DesktopAccepted, 0) = 0 AND C.CertificationBodyUserId IS NOT NULL)" +
                // 2026-12-24 (agency audit): only without a certificate; an accepted, certified desktop-only case (6 with its number) was
                // counted and listed as a site assessment not started.
                (system == PortalSystem.Main ? " OR C.CertificationStatus = 6) AND NOT (C.CertificationStatus = 6 AND ISNULL(C.DaCertificateNo, '') <> '')" : ")") +
                // 2026-12-24 (agency audit, zedv3 ZEDM000025): a case the agency declined waits for the ZED team, not for the agency.
                $" AND NOT (@AgencyId IS NOT NULL AND ISNULL(C.DesktopAccepted, 0) = 0 AND C.CertificationStatus = {w} AND ISNULL(C.ReasonForRejection, '') <> '')";
        var statuses = system == PortalSystem.Main ? [.. Covered, 6] : Covered;
        return FactsPrefix + $"""
             C.AssessmentDate, C.ModeOfAssessment, C.JoinRoomStatus,
               CAST(ISNULL(C.DesktopAccepted, 0) AS bit) AS DesktopAccepted, {selfie} AS IsSelfieSynced, C.NcCount, C.CertificationBodyUserId,
               C.DesktopAcceptOrRejectDate, MT.OpenMeetingOn, MT.CloseMeetingOn, H.DistributedOn, {string.Join(", ", HistoryColumns.Select(c => "H." + c))}
            FROM dbo.MsmeCertifications C WITH (NOLOCK)
            OUTER APPLY (SELECT {history}, MAX(CASE WHEN Descrip LIKE 'Sections allocation done%' THEN CreatedDate END) AS DistributedOn
                         FROM dbo.MsmeHistory WITH (NOLOCK) WHERE ZedId = C.ZedId AND CertificationType = C.Certification) H
            OUTER APPLY (SELECT MAX(CASE WHEN MeetingType = 'Open Meeting' THEN CreatedDate END) AS OpenMeetingOn,
                                MAX(CASE WHEN MeetingType = 'Close Meeting' THEN CreatedDate END) AS CloseMeetingOn
                         FROM dbo.Meetings WITH (NOLOCK) WHERE ZedId = C.ZedId AND CertificationType = C.Certification) MT
            WHERE C.CertificationStatus IN ({string.Join(", ", statuses)}) AND C.Certification IN @Levels
              AND (@AgencyId IS NULL OR C.CertificationBodyUserId = @AgencyId) AND {accepted};
            """;
    }

    /// <summary>The cases (none when they cannot be read: the page then shows the procedure's counts only).</summary>
    public static async Task<IReadOnlyList<Fact>?> FactsAsync(ISqlExecutor db, PortalSystem system, IReadOnlyList<string> levels, string? agencyId,
        ILogger log, CancellationToken ct)
    {
        if (levels.Count == 0) return [];
        try
        {
            return await db.QuerySqlAsync<Fact>(FactsSql(system), new { Levels = levels, AgencyId = agencyId }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Monitoring details (sub-sections, TAT) not readable");
            return null;
        }
    }

    // ------------------------------------------------------------------ classification

    /// <summary>
    /// The monitoring stage of a case as SP_MONITORING_GET_LIST lists it (main and Consultancy; Surveillance: desktop at 1-3,
    /// a site visit not started until the selfie is synced); null for a status no stage shows.
    /// </summary>
    public static int? StageOf(PortalSystem system, Fact f)
    {
        var s = f.Status;
        var join = f.JoinRoomStatus ?? 0;
        if (system == PortalSystem.Surveillance)
        {
            var selfie = (f.IsSelfieSynced ?? 0) == 1;
            // 2026-12-18: an allotted case not accepted yet (status 1) is timed here too (Waiting).
            if (s == 1 || s == 8 || (s == 9 && f.NotRemote && !selfie) || (s == 9 && f.Remote && join == 0)) return 2;
            if (s is 2 or 3 or 13 || (s == 9 && f.NotRemote && selfie) || (s == 9 && f.Remote && join == 1)) return 3;
        }
        else
        {
            // 2026-12-18: 6 waiting for the site allotment (Waiting).
            if (s is 2 or 6 or 8 || (s == 9 && f.Remote && join == 0)) return 2;
            if (s is 3 or 13 || (s == 9 && (f.NotRemote || (f.Remote && join == 1)))) return 3;
        }
        return s switch { 4 or 14 => 4, 5 or 15 => 5, 7 or 17 => 7, _ => null };
    }

    /// <summary>Desktop assessment (below 8) or Site assessment; the milestone ("m1"...) on the Consultancy portal.</summary>
    public static string TrackOf(PortalSystem system, int status, int? milestone) =>
        system == PortalSystem.Consultancy ? $"m{Math.Max(1, milestone ?? 1)}" : status < 8 && status != 6 ? Desktop : Site;

    /// <summary>The date the page's date range filters on, by stage (see the class summary).</summary>
    public static DateTime? StageDate(PortalSystem system, int stage, Fact f)
    {
        var site = system == PortalSystem.Consultancy || f.Status >= 8;
        return stage switch
        {
            2 when system == PortalSystem.Consultancy => f.CoAlloted ?? f.CertificationStatusDate,
            2 when system == PortalSystem.Main && f.Status == 6 => f.CertificationStatusDate,
            2 => site ? f.ScheduledOn ?? f.CertificationStatusDate : f.DocVerifiAllot ?? f.DesktopAcceptOrRejectDate ?? f.CertificationStatusDate,
            3 => site ? f.AssessmentDate ?? f.CertificationStatusDate : f.CertificationStatusDate,
            _ => f.CertificationStatusDate,
        };
    }

    /// <summary>
    /// Where a site assessment in progress is (the app's records): submitted through the mobile app (status 13), the opening
    /// meeting conducted (dbo.Meetings "Open Meeting"), else the parameters distributed (8 → 9). Null for other cases.
    /// </summary>
    public static string? StepOf(PortalSystem system, int stage, Fact f)
    {
        if (stage != 3 || (system != PortalSystem.Consultancy && f.Status < 8)) return null;
        if (f.Status == 13) return StepSubmitted;
        return f.OpenMeetingOn is not null ? StepOpening : StepDistributed;
    }

    /// <summary>What the page adds to one case.</summary>
    public sealed record Insight(int? Stage, string Track, DateTime? StageDate, string? Step, bool SubmissionPending, TatResult Tat);

    public static Insight Of(PortalSystem system, Fact f, TatRules rules, IReadOnlyDictionary<string, int> manDays, DateTime now)
    {
        var stage = StageOf(system, f);
        var track = TrackOf(system, f.Status, f.NcCount);
        var step = stage is { } st ? StepOf(system, st, f) : null;
        var pending = system != PortalSystem.Consultancy && stage == 3 && track == Site && f.Status != 13 &&
            LevelManDays.SubmissionPending(f.OpenMeetingOn, f.AssessmentDate, false, manDays.TryGetValue(f.Certification?.Trim() ?? "", out var d) ? d : null, now);
        var tat = TatEvaluator.Evaluate(TatEvaluator.BuildCase(system, f.Certification?.Trim() ?? "", f.Status, f.CertificationStatusDate, f.Sources(), f.NcCount), rules, now);
        return new Insight(stage, track, stage is { } s2 ? StageDate(system, s2, f) : null, step, pending, tat);
    }

    // ------------------------------------------------------------------ the list

    /// <summary>One stage card: its cases per sub-section and how many are delayed (TAT).</summary>
    public sealed record StageCount(int Status, int Total, int Delayed, Dictionary<string, int> Tracks);

    public static List<StageCount> Stages(PortalSystem system, IEnumerable<Insight?> cases, IEnumerable<int> stages)
    {
        var list = cases.Where(c => c?.Stage is not null).Select(c => c!).ToList();
        return stages.Select(s =>
        {
            var inStage = list.Where(c => c.Stage == s).ToList();
            var tracks = system == PortalSystem.Consultancy
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [Desktop] = 0, [Site] = 0 };
            foreach (var c in inStage) tracks[c.Track] = tracks.GetValueOrDefault(c.Track) + 1;
            return new StageCount(s, inStage.Count, inStage.Count(c => c.Tat.Primary?.IsLate ?? false), tracks);
        }).ToList();
    }

    /// <summary>
    /// Adds the case's details to a row of the procedure (matched by Id, else ZED ID and level): Track, StageDate, Step,
    /// SubmissionPending and the TAT (TatDue, TatLateHours, TatBucket, TatLabel, TatRule). A row without its case keeps the
    /// sub-section of its status only.
    /// </summary>
    /// <param name="statusName">Main (2026-12-08, STATUS-NAMESv2): a status code's name in this case's flow; null: TatCatalog's.</param>
    public static void Enrich(PortalSystem system, IDictionary<string, object?> row, int stage, Fact? fact, Insight? insight,
        Func<string, string?>? statusName = null)
    {
        var status = Int(row, "CertificationStatus") ?? fact?.Status ?? 0;
        row["Track"] = insight?.Track ?? TrackOf(system, status, Int(row, "NcCount"));
        var stageDate = fact is null ? null : StageDate(system, stage, fact);
        row["StageDate"] = Iso(stageDate);
        row["Step"] = fact is null ? null : StepOf(system, stage, fact);
        row["SubmissionPending"] = insight?.SubmissionPending ?? false;
        var primary = insight?.Tat.Primary;
        row["TatDue"] = Iso(primary?.Due);
        row["TatLateHours"] = primary is null ? null : Math.Round(primary.LateHours, 1);
        row["TatBucket"] = TatEvaluator.Bucket(primary?.LateHours);
        row["TatLabel"] = primary is null ? null : TatEvaluator.Label(primary.LateHours);
        row["TatRule"] = primary is null ? null : RuleName(system, primary, statusName);
        // 2026-12-17 (certification e2e: "Days allowed in Quality check (DV) pending" read oddly): the status of a status rule, which
        // the page words through Administration → Texts (staff.monitoring.tatRule.status); null for a relation (its own name).
        row["TatRuleStatus"] = primary is { Kind: "status" } ? StatusOf(system, primary, statusName) : null;
        var (response, on) = NcResponse(system, status, row);
        row["NcResponse"] = response;
        row["NcResponseOn"] = on;
    }

    public const string NcResponseSubmitted = "submitted";
    public const string NcResponsePending = "pending";

    /// <summary>
    /// 2026-12-04 (the user: "Add NC filters: Response Submitted by Applicant and Response Pending by Applicant"): an open NC
    /// (status 4 or 14) is "submitted" once the applicant's final submit set MsmeCertifications.NcStatus to 2 (with
    /// EvidenceSubmissionDate, SP_APP_MSME_FINAL_SUBMIT on main and surveillance), "pending" while the NC raised it at 1.
    /// None on Consultancy (its NcCount is the milestone) and outside the NC stage.
    /// </summary>
    public static (string? Response, string? On) NcResponse(PortalSystem system, int status, IDictionary<string, object?> row)
    {
        if (system == PortalSystem.Consultancy || status is not (4 or 14)) return (null, null);
        return Int(row, "NcStatus") switch
        {
            2 => (NcResponseSubmitted, Iso(row.TryGetValue("EvidenceSubmissionDate", out var v) ? AsDate(v) : null)),
            1 => (NcResponsePending, null),
            _ => (null, null),
        };
    }

    private static DateTime? AsDate(object? v) => v switch
    {
        DateTime d => d,
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        _ => null,
    };

    /// <summary>The relation's name, or "Days allowed in {status}" for the current status's rule.</summary>
    public static string RuleName(PortalSystem system, TatItem item, Func<string, string?>? statusName = null) =>
        item.Kind == "relation" ? item.Name : $"Days allowed in {StatusOf(system, item, statusName)}";

    private static string StatusOf(PortalSystem system, TatItem item, Func<string, string?>? statusName) =>
        statusName?.Invoke(item.From) ?? TatCatalog.Find(system, item.From)?.Name ?? item.From;

    /// <summary>The rows whose stage date is within the range (inclusive dates); a row without one is left out once a range is set.</summary>
    public static bool InRange(object? stageDate, DateOnly? from, DateOnly? to)
    {
        if (from is null && to is null) return true;
        if (stageDate is not string s || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        var day = DateOnly.FromDateTime(d);
        return (from is null || day >= from) && (to is null || day <= to);
    }

    /// <summary>Most delayed first (no TAT last), the procedure's order otherwise.</summary>
    public static List<Dictionary<string, object?>> MostDelayedFirst(IEnumerable<Dictionary<string, object?>> rows) =>
        rows.Select((r, i) => (r, i))
            .OrderBy(x => x.r.GetValueOrDefault("TatLateHours") is double ? 0 : 1)
            .ThenByDescending(x => x.r.GetValueOrDefault("TatLateHours") as double? ?? 0)
            .ThenBy(x => x.i).Select(x => x.r).ToList();

    public static string Key(string? zedId, string? level) => $"{zedId?.Trim()}|{level?.Trim()}".ToUpperInvariant();

    /// <summary>
    /// 2026-12-18: the list columns of the <see cref="Waiting"/> cases (the monitoring procedure's names, its unit address and SPOC), by
    /// MsmeCertifications.Id; AwaitingAcceptance 1 for a case not accepted yet.
    /// </summary>
    public const string WaitingRowsSql = """
        SELECT C.Id, C.ZedId, C.Certification, C.CertificationStatus, C.CertificationBodyUserId, U.UserName AS AgencyName, C.ModeOfAssessment,
               C.DesktopAssessorId, DA.UserName AS DesktopAssessorName, C.SiteAssessorId, C.CoAssessorId, C.NcCount,
               M.PUnitName, CONCAT(M.PAddress, ', ', M.PDistrictName, ', ', M.PStateName, ', ', M.PPin) AS UnitAddress,
               M.OwnerName AS UnitSpocName, M.MobileNo AS UnitSpocMobileNo, M.EmailId AS UnitSpocEmailId,
               C.ReasonForRejection, C.DesktopReasonForRejection,
               CAST(CASE WHEN ISNULL(C.DesktopAccepted, 0) = 0 THEN 1 ELSE 0 END AS bit) AS AwaitingAcceptance
        FROM dbo.MsmeCertifications C WITH (NOLOCK)
        LEFT JOIN dbo.Msme M WITH (NOLOCK) ON M.ZedId = C.ZedId
        LEFT JOIN dbo.Users U WITH (NOLOCK) ON U.UserId = C.CertificationBodyUserId AND U.RoleId = 2
        LEFT JOIN dbo.Users DA WITH (NOLOCK) ON DA.UserId = C.DesktopAssessorId AND DA.RoleId = 3
        WHERE C.Id IN @Ids;
        """;

    public sealed class WaitingRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? AgencyName { get; init; }
        public string? ModeOfAssessment { get; init; }
        public string? DesktopAssessorId { get; init; }
        public string? DesktopAssessorName { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public int? NcCount { get; init; }
        public string? PUnitName { get; init; }
        public string? UnitAddress { get; init; }
        public string? UnitSpocName { get; init; }
        public string? UnitSpocMobileNo { get; init; }
        public string? UnitSpocEmailId { get; init; }
        public bool AwaitingAcceptance { get; init; }
        public string? ReasonForRejection { get; init; }
        public string? DesktopReasonForRejection { get; init; }
    }

    public const string WaitingZedTeam = "zedTeam";
    public const string WaitingAgencyDesktop = "agencyDesktop";
    public const string WaitingAgencySite = "agencySite";
    public const string WaitingAssessorDeclined = "assessorDeclined";
    public const string WaitingAssessor = "assessor";

    /// <summary>
    /// 2026-12-24 (agency audit: such a row said nothing but the unit's name): who must act on a <see cref="Waiting"/> case: the ZED
    /// team (the agency declined it), the agency (to allot an assessor, desktop or site; to re-allot one its assessor declined) or the
    /// desktop assessor (allotted, not accepted yet).
    /// </summary>
    public static string WaitingOn(int? status, string? agencyReason, string? assessorId, string? assessorReason) =>
        !string.IsNullOrWhiteSpace(agencyReason) && (status == 6 || string.IsNullOrWhiteSpace(assessorId)) ? WaitingZedTeam
        : status == 6 ? WaitingAgencySite
        : string.IsNullOrWhiteSpace(assessorId) ? WaitingAgencyDesktop
        : !string.IsNullOrWhiteSpace(assessorReason) ? WaitingAssessorDeclined
        : WaitingAssessor;

    /// <summary>
    /// 2026-12-18: list rows of the <see cref="Waiting"/> cases the procedure's <paramref name="rows"/> do not have (matched by Id, else
    /// ZED ID and level), in the procedure's column names; none when not readable.
    /// </summary>
    public static async Task<IReadOnlyList<IDictionary<string, object?>>> WaitingRowsAsync(ISqlExecutor db, PortalSystem system,
        IReadOnlyList<Fact> facts, IEnumerable<IDictionary<string, object?>> rows, ILogger log, CancellationToken ct)
    {
        var listed = rows.Select(r => Key(r.TryGetValue("ZedId", out var z) ? z?.ToString() : null, r.TryGetValue("Certification", out var c) ? c?.ToString() : null))
            .ToHashSet();
        var ids = facts.Where(f => f.Id > 0 && Waiting(system, f) && !listed.Contains(Key(f.ZedId, f.Certification))).Select(f => f.Id).Distinct().ToList();
        if (ids.Count == 0) return [];
        try
        {
            return (await db.QuerySqlAsync<WaitingRow>(WaitingRowsSql, new { Ids = ids }, ct)).DistinctBy(r => r.Id)
                .Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Id"] = r.Id, ["ZedId"] = r.ZedId?.Trim(), ["Certification"] = r.Certification?.Trim(), ["CertificationStatus"] = r.CertificationStatus,
                    ["CertificationBodyUserId"] = r.CertificationBodyUserId?.Trim(), ["AgencyName"] = r.AgencyName, ["ModeOfAssessment"] = r.ModeOfAssessment,
                    ["DesktopAssessorId"] = r.DesktopAssessorId, ["DesktopAssessorName"] = r.DesktopAssessorName, ["SiteAssessorId"] = r.SiteAssessorId,
                    ["CoAssessorId"] = r.CoAssessorId, ["NcCount"] = r.NcCount, ["PUnitName"] = r.PUnitName, ["UnitAddress"] = r.UnitAddress,
                    ["UnitSpocName"] = r.UnitSpocName, ["UnitSpocMobileNo"] = r.UnitSpocMobileNo, ["UnitSpocEmailId"] = r.UnitSpocEmailId,
                    ["AwaitingAcceptance"] = r.AwaitingAcceptance && r.CertificationStatus != 6,
                    ["WaitingOn"] = WaitingOn(r.CertificationStatus, r.ReasonForRejection, r.DesktopAssessorId, r.DesktopReasonForRejection),
                }).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Monitoring: the cases waiting for acceptance or the site allotment not readable");
            return [];
        }
    }

    private static string? Iso(DateTime? d) => d?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    private static int? Int(IDictionary<string, object?> row, string field) =>
        row.TryGetValue(field, out var v) && v is not null and not DBNull && int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out var n) ? n : null;
}
