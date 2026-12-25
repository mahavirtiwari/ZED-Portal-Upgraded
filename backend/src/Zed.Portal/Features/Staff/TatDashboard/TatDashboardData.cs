using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// One case of the TAT dashboard: an open case with its owner and TAT now, or a case closed in the last 13 months with whether
/// it closed within its end-to-end TAT (the trend).
/// </summary>
/// <param name="Module">Assessment, Handholding, Surveillance or Incentives.</param>
/// <param name="Level">The level code (the scheme code of an incentive application).</param>
/// <param name="Days">Days in the current status (open cases).</param>
/// <param name="StatusTatDays">The days the Admin gave the current status at the case's level (null = none).</param>
/// <param name="TatDays">The days of the case's TAT rule now (the status's, else the most delayed relation's); null = no TAT.</param>
/// <param name="LateDays">How late against that rule (negative = days left); null = no TAT.</param>
/// <param name="ClosedWithin">A closed case: within the end-to-end relation to its final status; null = no such relation.</param>
/// <param name="Steps">2026-12-05: the case's stages measured against the TAT (<see cref="TatDashboardSteps"/>); null = not measured.</param>
/// <param name="AgencyId">The agency of the case (assessment agency, consulting organisation, incentive agency), whoever holds it now.</param>
/// <param name="AllottedOn">When the case was allotted to its agency (<see cref="TatDashboardSteps.AllottedOn"/>).</param>
/// <param name="SiteStarted">The case has reached its site assessment.</param>
/// <param name="People">2026-12-05 (agency TAT view and reports): the case's desktop and site assessors and its NC rounds (MsmeCertifications cases).</param>
public sealed record TatDashboardCase(
    string Module, long Id, string ZedId, string? Unit, string? StateCode, string? StateName, string Level, string LevelName,
    string Status, string StatusName, int StatusOrder, string OwnerType, string? OwnerId, string? OwnerName, DateTime? Started,
    bool Open, double Days, int? StatusTatDays, int? TatDays, double? LateDays, DateTime? ClosedOn = null, bool? ClosedWithin = null,
    IReadOnlyList<TatDashboardStep>? Steps = null, string? AgencyId = null, string? AgencyName = null, DateTime? AllottedOn = null,
    bool SiteStarted = false, TatCasePeople? People = null)
{
    public bool Delayed => Open && LateDays > 0;
    public bool Within => Open && LateDays <= 0;
    public bool NoTat => Open && LateDays is null;
    public bool WaitingOnMsme => Open && OwnerType == TatDashboardOwners.Msme;

    /// <summary>2026-12-15 (approved TAT dashboard v3): the days of the end-to-end relation to the case's final status (null = none).</summary>
    public int? EndTatDays { get; init; }

    /// <summary>When that relation started (its start point reached); the case's start when there is no relation.</summary>
    public DateTime? EndFrom { get; init; }

    /// <summary>2026-12-25 (own dashboards): an incentive's onsite agency, when it has one of its own (<see cref="AgencyId"/> is the desktop one).</summary>
    public string? OnsiteAgencyId { get; init; }
    public string? OnsiteAgencyName { get; init; }

    /// <summary>2026-12-25: when the unit last answered a non-conformance, and when the assessor closed them (its review of the answer).</summary>
    public DateTime? RepliedOn { get; init; }
    public DateTime? ReplyClosedOn { get; init; }

    /// <summary>2026-12-25: only a part of the case is shown (<see cref="TatDashboardView"/>): its time from start to end is not the viewer's.</summary>
    public bool Partial { get; init; }
}

/// <summary>The assessors (consultants on Handholding) named on a case and how many NC rounds it has had.</summary>
/// <param name="Milestone">2026-12-06: Handholding's current milestone (1-3; NcCount there); null elsewhere.</param>
public sealed record TatCasePeople(string? DesktopAssessorId, string? DesktopAssessorName, string? SiteAssessorId, string? SiteAssessorName, int NcCount,
    int? Milestone = null)
{
    /// <summary>2026-12-25: the co-assessors (co-consultants) of the site part (MsmeCertifications.CoAssessorId: one or several, comma-separated).</summary>
    public IReadOnlyList<string> CoAssessorIds { get; init; } = [];

    /// <summary>Their names (Users.UserId in capitals → name), as far as known.</summary>
    public IReadOnlyDictionary<string, string> CoAssessorNames { get; init; } = new Dictionary<string, string>();
}

/// <summary>The cases of every module and the modules that could not be read (their database not reachable from here).</summary>
public sealed record TatDashboardSet(DateTime GeneratedAt, IReadOnlyList<TatDashboardCase> Cases, IReadOnlyList<string> Unavailable)
{
    /// <summary>2026-12-15 (approved TAT dashboard v3): the days the Admin gave each timed status per level (the journey's TAT of a stage no case is at).</summary>
    public IReadOnlyList<TatStatusTat> StatusTats { get; init; } = [];

    /// <summary>2026-12-25: the statuses the Admin left out of the TAT dashboard (<see cref="TatHiddenStatuses"/>), per module.</summary>
    public IReadOnlySet<(string Module, string Status)> Hidden { get; init; } = new HashSet<(string, string)>();

    /// <summary>2026-12-25: the stages of the journey the viewer has (module, status, the part of a split status); null = every stage.</summary>
    public Func<string, string, string?, bool>? Stages { get; init; }

    /// <summary>A stage is on the dashboard for this viewer.</summary>
    public bool Shows(string module, string status, string? part = null) => !Hidden.Contains((module, status)) && (Stages is null || Stages(module, status, part));
}

/// <summary>The days of one timed status at one level (Milestone 0 = every milestone).</summary>
public sealed record TatStatusTat(string Module, string Level, string Status, int Days, int Milestone = 0);

/// <summary>
/// 2026-12-03 (approved TAT dashboard): reads the cases of the four modules, one set-based query per database (ZEDCS_V2_LIVE:
/// Assessment and Incentives; ZED_CONSULTANT: Handholding; ZED_SURVEILLANCE: Surveillance, through the read-only connections of
/// <see cref="SystemDatabases"/>), evaluates each case's TAT with that portal's own rules (<see cref="TatEvaluator"/>) and keeps the
/// whole set for <see cref="Keep"/> (filters and the user's states apply on the kept set). The history, meetings, units and names are
/// joined as GROUP BY derived tables: one scan each, whatever the number of cases (MsmeHistory has no index on ZedId).
/// </summary>
public sealed class TatDashboardData(IServiceProvider services, IMemoryCache cache, ILogger<TatDashboardData> log)
{
    public const string Assessment = "Assessment";
    public const string Handholding = "Handholding";
    public const string Surveillance = "Surveillance";
    public const string Incentives = TatCatalog.IncentivesModule;

    public static readonly IReadOnlyList<string> Modules = [Assessment, Handholding, Surveillance, Incentives];

    /// <summary>
    /// The modules a portal's dashboard shows: every one on main, the handholding on the Consultancy portal, the surveillance on the
    /// Surveillance portal (2026-12-06).
    /// </summary>
    public static IReadOnlyList<string> ModulesOf(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => [Handholding],
        PortalSystem.Surveillance => [Surveillance],
        _ => Modules,
    };

    public static readonly TimeSpan Keep = TimeSpan.FromMinutes(3);
    public const string CacheKey = "tat-dashboard:set";

    /// <summary>The closed cases read back this far (the 12 months of the trend and the current one).</summary>
    public const int ClosedMonths = 13;

    /// <summary>A successful end of a case: the trend's "closed" (a rejection is not counted).</summary>
    public static string DoneCode(string module) => module switch
    {
        Handholding => "100",
        Incentives => SchemeApplications.Paid,
        _ => "16",
    };

    private static readonly string[] HistoryColumns =
    [
        "ApplicationReceived", "BasicInfoStatus", "AgencyAlloted", "DocVerifiAllot", "DesktopVerification", "BronzeDesktopVerification",
        "ScheduledOn", "Completed", "Nc1Raised", "NcClosed", "GetCertified", "CoAlloted", "AllocationCompleted", "BdsScheduledOn",
        "HapScheduledOn", "SubmittedByConsultant",
    ];

    /// <summary>Distinct users with their name (the names of agencies, assessors, organisations and consultants).</summary>
    private const string UserNames = "(SELECT UserId, MAX(UserName) AS UserName FROM dbo.Users WITH (NOLOCK) GROUP BY UserId)";

    /// <summary>One row per unit: its plant state (code and name) and name.</summary>
    private const string Units =
        "(SELECT ZedId, MAX(CAST(StateId AS varchar(10))) AS StateCode, MAX(PStateName) AS StateName, MAX(COALESCE(NULLIF(LTRIM(RTRIM(PUnitName)), ''), EnterpriseName)) AS UnitName " +
        "FROM dbo.Msme WITH (NOLOCK) GROUP BY ZedId)";

    /// <summary>
    /// The cases of a portal (MsmeCertifications): the open ones (a timed status of the portal's TAT) and those that ended
    /// (<see cref="DoneCode"/>) since @Since, with the latest date of each history line the TAT reads.
    /// </summary>
    public static string CasesSql(PortalSystem system)
    {
        var catalog = TatCatalog.For(system);
        var open = string.Join(", ", catalog.Where(p => p.IsStatus && !p.Final).Select(p => p.Code));
        var done = DoneCode(TatCatalog.ModuleOf(system));
        var history = string.Join(", ", HistoryColumns.Select(c => $"MAX(CASE WHEN StatusType = '{c}' THEN CreatedDate END) AS {c}"));
        var types = string.Join(", ", HistoryColumns.Select(c => $"'{c}'"));
        return $"""
            SELECT CAST(C.Id AS bigint) AS Id, C.ZedId, C.Certification, CAST(C.CertificationStatus AS int) AS CertificationStatus, C.CertificationStatusDate,
                C.CreatedDate, C.CertificationBodyUserId, C.DesktopAssessorId, C.SiteAssessorId, C.CoAssessorId, CAST(C.NcCount AS int) AS NcCount,
                CAST(CASE WHEN ISNULL(C.ReasonForRejection, '') <> '' THEN 1 ELSE 0 END AS bit) AS AgencyDeclined,
                CAST(CASE WHEN ISNULL(C.DesktopReasonForRejection, '') <> '' AND ISNULL(C.DesktopAccepted, 0) = 0 THEN 1 ELSE 0 END AS bit) AS AssessorDeclined,
                {(system == PortalSystem.Main ? "C.AssessmentFlow" : "CAST(NULL AS varchar(20)) AS AssessmentFlow")},
                CAST(CASE C.NcCount WHEN 1 THEN C.Nc1Status WHEN 2 THEN C.Nc2Status WHEN 3 THEN C.Nc3Status WHEN 4 THEN C.Nc4Status WHEN 5 THEN C.Nc5Status END AS int) AS NcRoundStatus,
                M.StateCode, M.StateName, M.UnitName, UA.UserName AS AgencyName, UD.UserName AS DesktopAssessorName, US.UserName AS SiteAssessorName,
                MT.OpenMeetingOn, MT.CloseMeetingOn, H.DistributedOn, H.NcAnsweredOn, {string.Join(", ", HistoryColumns.Select(c => "H." + c))}
            FROM dbo.MsmeCertifications C WITH (NOLOCK)
            LEFT JOIN (SELECT ZedId, CertificationType, {history}, MAX(CASE WHEN Descrip LIKE 'Sections allocation done%' THEN CreatedDate END) AS DistributedOn,
                              MAX(CASE WHEN StatusType LIKE 'Nc[1-5]Submitted' THEN CreatedDate END) AS NcAnsweredOn
                       FROM dbo.MsmeHistory WITH (NOLOCK) WHERE StatusType IN ({types}) OR StatusType LIKE 'Nc[1-5]Submitted' OR Descrip LIKE 'Sections allocation done%'
                       GROUP BY ZedId, CertificationType) H ON H.ZedId = C.ZedId AND H.CertificationType = C.Certification
            LEFT JOIN (SELECT ZedId, CertificationType, MAX(CASE WHEN MeetingType = 'Open Meeting' THEN CreatedDate END) AS OpenMeetingOn,
                              MAX(CASE WHEN MeetingType = 'Close Meeting' THEN CreatedDate END) AS CloseMeetingOn
                       FROM dbo.Meetings WITH (NOLOCK) GROUP BY ZedId, CertificationType) MT ON MT.ZedId = C.ZedId AND MT.CertificationType = C.Certification
            LEFT JOIN {Units} M ON M.ZedId = C.ZedId
            LEFT JOIN {UserNames} UA ON UA.UserId = C.CertificationBodyUserId
            LEFT JOIN {UserNames} UD ON UD.UserId = C.DesktopAssessorId
            LEFT JOIN {UserNames} US ON US.UserId = C.SiteAssessorId
            WHERE C.CertificationStatus IN ({open}) OR (C.CertificationStatus = {done} AND C.CertificationStatusDate >= @Since);
            """;
    }

    /// <summary>
    /// The incentive applications (FinancialAssistance with a SchemeCode, not drafts): the open ones and those paid since @Since,
    /// with their step dates and the latest history line of the application (staff steps write one per change of status).
    /// </summary>
    public const string IncentivesSql = $"""
        SELECT CAST(F.Id AS bigint) AS Id, F.ZedId, F.SchemeCode, F.SchemeStatus, CAST(F.VerificationStatus AS int) AS VerificationStatus,
            F.SubmittedOn, F.AllotmentDate, F.AssessorAcceptedOn, F.DecidedOn, F.OnsiteAllotmentDate, F.VisitStartedOn, F.VisitSubmittedOn,
            F.ApproverDateOfReceiptOfPayment, F.CertificationBodyUserId, F.FinancialAssessorId, F.OnsiteAgencyId, F.OnsiteAssessorId,
            H.LastHistoryOn, M.StateCode, M.StateName, M.UnitName, UA.UserName AS AgencyName, UO.UserName AS OfficerName,
            OA.UserName AS OnsiteAgencyName, OO.UserName AS OnsiteOfficerName
        FROM dbo.FinancialAssistance F WITH (NOLOCK)
        LEFT JOIN (SELECT ZedId, CertificationType, MAX(CreatedDate) AS LastHistoryOn FROM dbo.MsmeHistory WITH (NOLOCK)
                   WHERE CertificationType IN (SELECT SchemeCode FROM dbo.Incentives WHERE SchemeCode IS NOT NULL)
                   GROUP BY ZedId, CertificationType) H ON H.ZedId = F.ZedId AND H.CertificationType = F.SchemeCode
        LEFT JOIN {Units} M ON M.ZedId = F.ZedId
        LEFT JOIN {UserNames} UA ON UA.UserId = F.CertificationBodyUserId
        LEFT JOIN {UserNames} UO ON UO.UserId = F.FinancialAssessorId
        LEFT JOIN {UserNames} OA ON OA.UserId = F.OnsiteAgencyId
        LEFT JOIN {UserNames} OO ON OO.UserId = F.OnsiteAssessorId
        WHERE F.SchemeCode IS NOT NULL AND ISNULL(F.SchemeStatus, 'Draft') NOT IN ('Draft', 'Rejected')
          AND (ISNULL(F.VerificationStatus, 0) <> 6 OR ISNULL(F.ApproverDateOfReceiptOfPayment, F.DecidedOn) >= @Since);
        """;

    public sealed class CaseRow
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? DesktopAssessorId { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public int? NcCount { get; init; }
        public int? NcRoundStatus { get; init; }
        /// <summary>2026-12-24: the agency, or the desktop assessor, rejected the allotment (<see cref="TatDashboardOwners.CaseFacts"/>).</summary>
        public bool AgencyDeclined { get; init; }
        public bool AssessorDeclined { get; init; }
        /// <summary>Main: the case's flow (migration 0117); the other portals have no such column (NULL).</summary>
        public string? AssessmentFlow { get; init; }
        public string? StateCode { get; init; }
        public string? StateName { get; init; }
        public string? UnitName { get; init; }
        public string? AgencyName { get; init; }
        public string? DesktopAssessorName { get; init; }
        public string? SiteAssessorName { get; init; }
        public DateTime? OpenMeetingOn { get; init; }
        public DateTime? CloseMeetingOn { get; init; }
        public DateTime? DistributedOn { get; init; }
        public DateTime? NcAnsweredOn { get; init; }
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

    public sealed class IncentiveRow
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? SchemeCode { get; init; }
        public string? SchemeStatus { get; init; }
        public int? VerificationStatus { get; init; }
        public DateTime? SubmittedOn { get; init; }
        public DateTime? AllotmentDate { get; init; }
        public DateTime? AssessorAcceptedOn { get; init; }
        public DateTime? DecidedOn { get; init; }
        public DateTime? OnsiteAllotmentDate { get; init; }
        public DateTime? VisitStartedOn { get; init; }
        public DateTime? VisitSubmittedOn { get; init; }
        public DateTime? ApproverDateOfReceiptOfPayment { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? FinancialAssessorId { get; init; }
        public string? OnsiteAgencyId { get; init; }
        public string? OnsiteAssessorId { get; init; }
        public DateTime? LastHistoryOn { get; init; }
        public string? StateCode { get; init; }
        public string? StateName { get; init; }
        public string? UnitName { get; init; }
        public string? AgencyName { get; init; }
        public string? OfficerName { get; init; }
        public string? OnsiteAgencyName { get; init; }
        public string? OnsiteOfficerName { get; init; }

        public string Status => VerificationStatus == 6 ? SchemeApplications.Paid : SchemeStatus?.Trim() ?? SchemeApplications.Draft;
    }

    /// <summary>The kept set, read again once it is older than <see cref="Keep"/> (or when <paramref name="fresh"/>).</summary>
    public async Task<TatDashboardSet> GetAsync(bool fresh, CancellationToken ct)
    {
        if (!fresh && cache.TryGetValue(CacheKey, out TatDashboardSet? kept) && kept is not null) return kept;
        var set = await LoadAsync(DateTime.Now, ct);
        cache.Set(CacheKey, set, Keep);
        return set;
    }

    /// <summary>
    /// 2026-12-05 (daily overdue mail): the cases of one module from this portal's own database (the main portal's Assessment and
    /// Incentives, Consultancy's Handholding, Surveillance's Surveillance), not kept; null when they could not be read.
    /// </summary>
    public async Task<IReadOnlyList<TatDashboardCase>?> ModuleCasesAsync(PortalSystem system, string module, DateTime now, CancellationToken ct)
    {
        var since = new DateTime(now.Year, now.Month, 1).AddMonths(-(ClosedMonths - 1));
        var db = services.GetRequiredService<ISqlExecutor>();
        if (module == Incentives)
        {
            if (system != PortalSystem.Main) return null;
            var schemes = await services.GetRequiredService<SchemeStore>().AllAsync(ct);
            var names = schemes.Where(s => !string.IsNullOrWhiteSpace(s.Code))
                .GroupBy(s => s.Code.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => string.IsNullOrWhiteSpace(g.First().Name) ? g.Key : g.First().Name.Trim(), StringComparer.OrdinalIgnoreCase);
            return (await IncentivesAsync(db, names, since, now, ct)).Cases;
        }
        return module == TatCatalog.ModuleOf(system) ? (await PortalAsync(db, system, since, now, ct)).Cases : null;
    }

    private async Task<TatDashboardSet> LoadAsync(DateTime now, CancellationToken ct)
    {
        var since = new DateTime(now.Year, now.Month, 1).AddMonths(-(ClosedMonths - 1));
        // 2026-12-06 (Consultancy Master Admin audit): on the Consultancy portal the dashboard is its Master Admin's: the handholding
        // cases only, from its own database. The same day (Surveillance audit): on the Surveillance portal, its surveillance cases.
        var system = services.GetRequiredService<PortalHost>().System;
        if (system is PortalSystem.Consultancy or PortalSystem.Surveillance)
        {
            var own = await PortalAsync(services.GetRequiredService<ISqlExecutor>(), system, since, now, ct);
            return new TatDashboardSet(now, own.Cases ?? [], own.Cases is null ? [own.Module] : [])
            {
                StatusTats = own.Tats,
                Hidden = await HiddenAsync([(own.Module, services.GetRequiredService<ISqlExecutor>())], ct),
            };
        }
        var main = services.GetRequiredService<ISqlExecutor>();
        var schemes = await services.GetRequiredService<SchemeStore>().AllAsync(ct);
        var schemeNames = schemes.Where(s => !string.IsNullOrWhiteSpace(s.Code))
            .GroupBy(s => s.Code.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => string.IsNullOrWhiteSpace(g.First().Name) ? g.Key : g.First().Name.Trim(), StringComparer.OrdinalIgnoreCase);

        var tasks = new[]
        {
            PortalAsync(main, PortalSystem.Main, since, now, ct),
            PortalAsync(SystemDatabases.Open(services, PortalSystem.Consultancy), PortalSystem.Consultancy, since, now, ct),
            PortalAsync(SystemDatabases.Open(services, PortalSystem.Surveillance), PortalSystem.Surveillance, since, now, ct),
            IncentivesAsync(main, schemeNames, since, now, ct),
        };
        var results = await Task.WhenAll(tasks);
        var cases = results.Where(r => r.Cases is not null).SelectMany(r => r.Cases!).ToList();
        var unavailable = results.Where(r => r.Cases is null).Select(r => r.Module).ToList();
        log.LogInformation("TAT dashboard read: {Cases} cases ({Unavailable} unavailable)", cases.Count, unavailable.Count == 0 ? "none" : string.Join(", ", unavailable));
        return new TatDashboardSet(now, cases, unavailable) 
        {
            StatusTats = results.SelectMany(r => r.Tats).ToList(),
            Hidden = await HiddenAsync(
            [
                (Assessment, main), (Incentives, main), (Handholding, SystemDatabases.Open(services, PortalSystem.Consultancy)),
                (Surveillance, SystemDatabases.Open(services, PortalSystem.Surveillance)),
            ], ct),
        };
    }

    /// <summary>2026-12-25: the statuses each module's Admin settings leave out of the dashboard (each portal keeps its own).</summary>
    private async Task<IReadOnlySet<(string, string)>> HiddenAsync(IEnumerable<(string Module, ISqlExecutor? Db)> modules, CancellationToken ct)
    {
        var hidden = new HashSet<(string, string)>();
        foreach (var (module, db) in modules)
            if (db is not null)
                foreach (var status in await TatHiddenStatuses.ReadAsync(db, module, log, ct)) hidden.Add((module, status));
        return hidden;
    }

    private async Task<(string Module, List<TatDashboardCase>? Cases, List<TatStatusTat> Tats)> PortalAsync(ISqlExecutor? db, PortalSystem system, DateTime since,
        DateTime now, CancellationToken ct)
    {
        var module = TatCatalog.ModuleOf(system);
        if (db is null) return (module, null, []);
        try
        {
            var rules = await TatStore.RulesAsync(db, log, ct);
            var rows = await db.QuerySqlAsync<CaseRow>(CasesSql(system), new { Since = since }, ct);
            // 2026-12-08 (STATUS-NAMESv2): main's statuses named by each case's flow.
            var names = system == PortalSystem.Main ? await CaseStatusNames.LoadAsync(services.GetRequiredService<Zed.Core.Content.IContentBlockStore>(), ct) : null;
            var cases = rows.Select(r => FromCase(system, r, rules, now, names, since)).Where(c => c is not null).Select(c => c!).ToList();
            cases = await WithCoAssessorNamesAsync(db, cases, ct);
            return (module, cases, StatusTatsOf(module, TatCatalog.TimedStatuses(system), rules, cases));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "TAT dashboard: the {Module} cases are not readable", module);
            return (module, null, []);
        }
    }

    /// <summary>The names of the co-assessors (co-consultants); a case keeps several of them in one column, so they are not joined.</summary>
    internal const string CoNamesSql = "SELECT UserId, MAX(UserName) AS UserName FROM dbo.Users WITH (NOLOCK) WHERE RoleId = 3 AND UserId IS NOT NULL GROUP BY UserId;";

    private sealed record CoName(string? UserId, string? UserName);

    private static async Task<List<TatDashboardCase>> WithCoAssessorNamesAsync(ISqlExecutor db, List<TatDashboardCase> cases, CancellationToken ct)
    {
        var ids = cases.SelectMany(c => c.People?.CoAssessorIds ?? []).Select(i => i.ToUpperInvariant()).ToHashSet();
        if (ids.Count == 0) return cases;
        var names = (await db.QuerySqlAsync<CoName>(CoNamesSql, null, ct)).Where(n => ids.Contains(n.UserId!.Trim().ToUpperInvariant()) && Text(n.UserName) is not null)
            .GroupBy(n => n.UserId!.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().UserName!.Trim());
        return cases.Select(c => c.People is { CoAssessorIds.Count: > 0 } p ? c with { People = p with { CoAssessorNames = names } } : c).ToList();
    }

    /// <summary>2026-12-15: the days of each timed status at each level the module's cases have.</summary>
    public static List<TatStatusTat> StatusTatsOf(string module, IEnumerable<TatCatalog.Point> statuses, TatRules rules, IEnumerable<TatDashboardCase> cases)
    {
        var levels = cases.Select(c => c.Level.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // 0167: the handholding's milestones 1-3 too (each its own days, else the days for every milestone).
        int[] milestones = module == Handholding ? [0, 1, 2, 3] : [0];
        return statuses.SelectMany(p => levels.SelectMany(l => milestones.Select(m => (Level: l, p.Code, Milestone: m, Days: rules.DaysFor(l, p.Code, m)))))
            .Where(x => x.Days is not null).Select(x => new TatStatusTat(module, x.Level, x.Code, x.Days!.Value, x.Milestone)).ToList();
    }

    private async Task<(string Module, List<TatDashboardCase>? Cases, List<TatStatusTat> Tats)> IncentivesAsync(ISqlExecutor db, IReadOnlyDictionary<string, string> names, DateTime since,
        DateTime now, CancellationToken ct)
    {
        try
        {
            var rules = await IncentiveTatStore.RulesAsync(db, log, ct);
            var rows = await db.QuerySqlAsync<IncentiveRow>(IncentivesSql, new { Since = since }, ct);
            var cases = rows.Select(r => FromIncentive(r, names, rules, now)).Where(c => c is not null).Select(c => c!).ToList();
            return (Incentives, cases, StatusTatsOf(Incentives, TatCatalog.Incentives.Where(p => p.IsStatus && !p.Final), rules, cases));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "TAT dashboard: the incentive applications are not readable (is migration 0105 applied?)");
            return (Incentives, null, []);
        }
    }

    // ------------------------------------------------------------------ one case

    /// <summary>The dashboard's case of a MsmeCertifications row; null when its status is not timed nor a success.</summary>
    /// <param name="names">Main: the status names by the case's flow (<see cref="CaseStatusNames"/>); null: TatCatalog's.</param>
    /// <param name="readSince">The start of the 13 months read: a Desktop-only case certified at 6 before it is left out, as one at 16 is.</param>
    public static TatDashboardCase? FromCase(PortalSystem system, CaseRow r, TatRules rules, DateTime now, CaseStatusNames.Namer? names = null, DateTime? readSince = null)
    {
        var module = TatCatalog.ModuleOf(system);
        var status = r.CertificationStatus ?? 0;
        var code = status.ToString(CultureInfo.InvariantCulture);
        var flow = CaseFlows.Stored(r.AssessmentFlow) ?? CaseFlowRows.LevelFallback(r.Certification);
        var catalog = names is null ? TatCatalog.For(system) : names.Points(flow);
        var point = catalog.FirstOrDefault(p => p.Code == code);
        if (point is null || !point.IsStatus) return null;
        // 2026-12-15: a Desktop-only case (Bronze) is certified at 6, the last step of its flow (as Documents and Expenditure count it):
        // it ended there, read as certified (it was counted open and late at "Desktop assessment completed").
        if (system == PortalSystem.Main && code == "6" && flow == LevelFlows.Desktop && catalog.FirstOrDefault(p => p.Code == DoneCode(module)) is { } certified)
        {
            if (readSince is not null && (r.CertificationStatusDate ?? DateTime.MinValue) < readSince) return null;
            code = certified.Code;
            point = certified;
        }
        // 2026-12-17 (handholding test): an earlier handholding round (GoldR1, HandholdingRounds) counts under its level.
        var level = system == PortalSystem.Consultancy ? Zed.Core.Handholding.HandholdingRounds.LevelOf(r.Certification) : r.Certification?.Trim() ?? "";
        var levelName = LevelRegistry.NameOf(level) + (system == PortalSystem.Consultancy && r.NcCount is > 0 ? $" · M{r.NcCount}" : "");
        var sources = r.Sources();
        // 0167: a handholding case is judged by its milestone's own days (its NcCount), else the days for every milestone.
        var tatCase = TatEvaluator.BuildCase(system, level, status, r.CertificationStatusDate, sources, system == PortalSystem.Consultancy ? r.NcCount : null);
        var started = r.ApplicationReceived ?? (system == PortalSystem.Consultancy ? r.CertificationStatusDate : null) ?? r.CreatedDate;
        var unit = (r.UnitName ?? "").Trim();
        var agencyOf = (Text(r.CertificationBodyUserId), Text(r.AgencyName));
        (string?, string?) agency(string? track) => agencyOf;
        // 2026-12-25 (assessor audit): a case its desktop assessor declined is with the agency, no longer one of theirs.
        var people = new TatCasePeople(r.AssessorDeclined ? null : Text(r.DesktopAssessorId), r.AssessorDeclined ? null : Text(r.DesktopAssessorName), Text(r.SiteAssessorId), Text(r.SiteAssessorName),
            system == PortalSystem.Consultancy ? 0 : Math.Max(0, r.NcCount ?? 0),
            system == PortalSystem.Consultancy ? Math.Clamp(r.NcCount ?? 1, 1, 3) : null) { CoAssessorIds = CoAssessors(r.CoAssessorId) };

        if (point.Final)
        {
            if (code != DoneCode(module)) return null;
            var closedOn = r.CertificationStatusDate ?? tatCase.Reached.GetValueOrDefault(code);
            return Measured(new TatDashboardCase(module, r.Id, r.ZedId?.Trim() ?? "", unit.Length == 0 ? null : unit, r.StateCode?.Trim(), r.StateName?.Trim(), level, levelName,
                code, point.Name, point.Order, "", null, null, started, false, 0, null, null, null, closedOn == default ? null : closedOn,
                ClosedWithin(rules, tatCase, code, closedOn == default ? null : closedOn)), catalog, tatCase, rules, now, agency) with { People = people, RepliedOn = r.NcAnsweredOn, ReplyClosedOn = r.NcClosed };
        }

        var facts = new TatDashboardOwners.CaseFacts(status, r.BasicInfoStatus is not null, r.CertificationBodyUserId, r.DesktopAssessorId, r.SiteAssessorId, r.NcRoundStatus,
            r.AgencyDeclined, r.AssessorDeclined);
        var owner = system == PortalSystem.Consultancy ? TatDashboardOwners.Handholding(facts) : TatDashboardOwners.Assessment(system, facts);
        if (owner is not { } o) return null;
        // Since when: the status date, else the date the case reached the status, else the latest date known of the case.
        var since = r.CertificationStatusDate;
        if (since is null && tatCase.Reached.TryGetValue(code, out var reachedOn)) since = reachedOn;
        if (since is null && tatCase.Reached.Count > 0) since = tatCase.Reached.Values.Max();
        since ??= r.CreatedDate;
        var ownerName = o.Id is null ? null
            : string.Equals(o.Id, r.CertificationBodyUserId?.Trim(), StringComparison.OrdinalIgnoreCase) ? r.AgencyName
            : string.Equals(o.Id, r.DesktopAssessorId?.Trim(), StringComparison.OrdinalIgnoreCase) ? r.DesktopAssessorName
            : r.SiteAssessorName;
        return Measured(Open(module, r.Id, r.ZedId, unit, r.StateCode, r.StateName, level, levelName, point, o, ownerName, started, since, tatCase, rules, now),
            catalog, AtStatus(tatCase, code, since), rules, now, agency) with { People = people, RepliedOn = r.NcAnsweredOn, ReplyClosedOn = r.NcClosed };
    }

    /// <summary>The dashboard's case of an incentive application; null for a draft or a rejected one.</summary>
    public static TatDashboardCase? FromIncentive(IncentiveRow r, IReadOnlyDictionary<string, string> names, TatRules rules, DateTime now)
    {
        var point = TatCatalog.FindIncentive(r.Status);
        if (point is null) return null;
        var scheme = r.SchemeCode?.Trim() ?? "";
        var schemeName = names.GetValueOrDefault(scheme) ?? scheme;
        var unit = (r.UnitName ?? "").Trim();

        var reached = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        void Reach(string code, DateTime? on) { if (on is { } d) reached[code] = d; }
        Reach(SchemeApplications.Submitted, r.SubmittedOn);
        Reach(SchemeApplications.WithAgency, r.AllotmentDate);
        Reach(SchemeApplications.Verifying, r.AssessorAcceptedOn);
        Reach(SchemeApplications.OnsiteWithAgency, r.OnsiteAllotmentDate);
        Reach(SchemeApplications.OnsiteVisit, r.VisitStartedOn);
        Reach(SchemeApplications.Qc, r.VisitSubmittedOn);
        if (r.Status is SchemeApplications.Approved or SchemeApplications.Paid) Reach(SchemeApplications.Approved, r.DecidedOn);
        Reach(SchemeApplications.Paid, r.ApproverDateOfReceiptOfPayment ?? (r.Status == SchemeApplications.Paid ? r.DecidedOn : null));

        // No status date is kept: the latest of the step dates and the application's latest history line (one per change of status).
        var latest = new[] { r.SubmittedOn, r.AllotmentDate, r.AssessorAcceptedOn, r.DecidedOn, r.OnsiteAllotmentDate, r.VisitStartedOn, r.VisitSubmittedOn,
            r.ApproverDateOfReceiptOfPayment, r.LastHistoryOn }.Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty().Max();
        DateTime? since = latest == default ? null : latest;
        if (since is { } s && !reached.ContainsKey(point.Code)) reached[point.Code] = s;
        var passed = point.Code == SchemeApplications.OnHold
            ? reached.Keys.Where(k => k != point.Code).ToList()
            : TatCatalog.Incentives.Where(p => !p.Final && p.Order < point.Order && p.Code != SchemeApplications.OnHold).Select(p => p.Code).ToList();
        var tatCase = new TatCase(scheme, point.Code, since, reached, passed, point.Final);
        var desk = (Text(r.CertificationBodyUserId), Text(r.AgencyName));
        var onsite = Text(r.OnsiteAgencyId) is null ? desk : (Text(r.OnsiteAgencyId), Text(r.OnsiteAgencyName));
        (string?, string?) agency(string? track) => track == TatCatalog.Site ? onsite : desk;
        // 2026-12-13 (code review): the verification officers who handled it (desktop, onsite), so an officer's "own cases" keep the
        // applications it verified after they moved on, closed ones too (ReachAsync). Incentive applications raise no NCs.
        var people = new TatCasePeople(Text(r.FinancialAssessorId), Text(r.OfficerName), Text(r.OnsiteAssessorId), Text(r.OnsiteOfficerName), 0);

        if (point.Final)
        {
            var closedOn = reached.TryGetValue(point.Code, out var c) ? c : since;
            return Measured(new TatDashboardCase(Incentives, r.Id, r.ZedId?.Trim() ?? "", unit.Length == 0 ? null : unit, r.StateCode?.Trim(), r.StateName?.Trim(), scheme, schemeName,
                point.Code, point.Name, point.Order, "", null, null, r.SubmittedOn, false, 0, null, null, null, closedOn, ClosedWithin(rules, tatCase, point.Code, closedOn)),
                TatCatalog.Incentives, tatCase, rules, now, agency) with { People = people, OnsiteAgencyId = Text(r.OnsiteAgencyId), OnsiteAgencyName = Text(r.OnsiteAgencyName) };
        }

        if (TatDashboardOwners.Incentive(point.Code, r.CertificationBodyUserId, r.FinancialAssessorId, r.OnsiteAgencyId, r.OnsiteAssessorId) is not { } o) return null;
        var ownerName = o.Id is null ? null
            : string.Equals(o.Id, r.CertificationBodyUserId?.Trim(), StringComparison.OrdinalIgnoreCase) ? r.AgencyName
            : string.Equals(o.Id, r.FinancialAssessorId?.Trim(), StringComparison.OrdinalIgnoreCase) ? r.OfficerName
            : string.Equals(o.Id, r.OnsiteAgencyId?.Trim(), StringComparison.OrdinalIgnoreCase) ? r.OnsiteAgencyName
            : r.OnsiteOfficerName;
        return Measured(Open(Incentives, r.Id, r.ZedId, unit, r.StateCode, r.StateName, scheme, schemeName, point, o, ownerName, r.SubmittedOn, since, tatCase, rules, now),
            TatCatalog.Incentives, tatCase, rules, now, agency) with { People = people, OnsiteAgencyId = Text(r.OnsiteAgencyId), OnsiteAgencyName = Text(r.OnsiteAgencyName) };
    }

    private static TatDashboardCase Open(string module, long id, string? zedId, string unit, string? stateCode, string? stateName, string level, string levelName,
        TatCatalog.Point point, TatDashboardOwners.Owner owner, string? ownerName, DateTime? started, DateTime? since, TatCase tatCase, TatRules rules, DateTime now)
    {
        var tat = TatEvaluator.Evaluate(tatCase with { StatusDate = since }, rules, now);
        var days = since is { } s ? Math.Max(0, (now - s).TotalDays) : 0;
        return new TatDashboardCase(module, id, zedId?.Trim() ?? "", unit.Length == 0 ? null : unit, stateCode?.Trim(), stateName?.Trim(), level, levelName,
            point.Code, point.Name, point.Order, owner.Type, owner.Id, string.IsNullOrWhiteSpace(ownerName) ? null : ownerName.Trim(), started, true,
            Math.Round(days, 1), rules.DaysFor(level, point.Code, tatCase.Milestone), tat.Primary?.Days, tat.Primary is { } p ? Math.Round(p.LateHours / 24, 2) : null);
    }

    /// <summary>The co-assessors of a case (several on a handholding milestone, comma-separated).</summary>
    private static IReadOnlyList<string> CoAssessors(string? v) =>
        (v ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string? Text(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>The case with the current status dated <paramref name="since"/> when nothing else dated it (its running stage).</summary>
    private static TatCase AtStatus(TatCase c, string code, DateTime? since) =>
        since is { } s && !c.Reached.ContainsKey(code)
            ? c with { Reached = new Dictionary<string, DateTime>(c.Reached, StringComparer.OrdinalIgnoreCase) { [code] = s } }
            : c;

    /// <summary>
    /// 2026-12-05 (TAT console views): the case with its stages measured, its agency (the one answerable for its desktop stages),
    /// when it was allotted and whether its site assessment has begun.
    /// </summary>
    private static TatDashboardCase Measured(TatDashboardCase d, IReadOnlyList<TatCatalog.Point> points, TatCase c, TatRules rules, DateTime now,
        Func<string?, (string? Id, string? Name)> agency)
    {
        var (id, name) = agency(null);
        var end = EndRelation(rules, c, DoneCode(d.Module));
        return d with
        {
            EndTatDays = end?.Days,
            EndFrom = end is { } e ? c.Reached[e.FromStatus] : d.Started,
            Steps = TatDashboardSteps.Of(d.Module, points, c, rules, d.Open, now, agency),
            AgencyId = id, AgencyName = name,
            AllottedOn = TatDashboardSteps.AllottedOn(d.Module, c),
            SiteStarted = TatDashboardSteps.SiteStarted(points, c),
        };
    }

    /// <summary>
    /// A closed case: within the active end-to-end relation to its final status (the one that started first, e.g. "Registration to
    /// certification"); null when no such relation applies (the trend does not count the case).
    /// </summary>
    public static bool? ClosedWithin(TatRules rules, TatCase c, string finalCode, DateTime? closedOn)
    {
        if (closedOn is not { } end) return null;
        var relation = EndRelation(rules, c, finalCode);
        return relation is null ? null : end <= c.Reached[relation.FromStatus].AddDays(relation.Days);
    }

    /// <summary>The active end-to-end relation to <paramref name="finalCode"/> that started first for the case (null = none).</summary>
    public static TatRelation? EndRelation(TatRules rules, TatCase c, string finalCode) =>
        rules.RelationsFor(c.Level)
            .Where(r => string.Equals(r.ToStatus, finalCode, StringComparison.OrdinalIgnoreCase) && c.Reached.ContainsKey(r.FromStatus))
            .OrderBy(r => c.Reached[r.FromStatus]).FirstOrDefault();
}
