using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Portal.Features.Ratings;

/// <summary>A rated entity: an agency, organisation or assessor login (dbo.Users) or an operation admin (dbo.V4SubUsers).</summary>
/// <param name="SupervisorId">The agency or organisation that rates it (Users.CreatedBy); null when the Admin does.</param>
/// <param name="ScopeStates">An operation admin's state codes (empty = all).</param>
/// <param name="IncentivesAdmin">An operation admin of the Incentives Master Admin (rated on the incentive applications).</param>
public sealed record RatedEntity(string Type, string System, string Id, string Name, string? SupervisorId, string? StateName,
    string? ScopeStates = null, bool IncentivesAdmin = false);

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): works out the monthly score of every rated entity on main, from the three databases, and
/// writes dbo.RatingScores (an open month is replaced, a frozen month never). Run by <see cref="RatingsSweepService"/> (the current
/// month, provisional) and by the Admin's "Recalculate this month"; Zed.Jobs freezes the months before the current one
/// (SP_V4_RATINGS_FREEZE). Each source and measure without data is left out and the others re-weighted (<see cref="RatingMath"/>).
/// <list type="bullet">
/// <item>Feedback: the month's answers about the entity (dbo.FeedbackSubjects), average stars and count.</item>
/// <item>Performance: the measures of <see cref="RatingMath"/>, read with one set-based query per database
/// (<see cref="CountsSql"/>); TAT from the TAT dashboard's open cases (a live figure: a month already over keeps the figure it had).</item>
/// <item>Supervisor: the stars given for the month (dbo.RatingSupervisorScores).</item>
/// </list>
/// </summary>
public sealed class RatingEngine(IServiceProvider services, ISqlExecutor db, ILogger<RatingEngine> log)
{
    /// <summary>IST, in which the months are counted (the feedback and ticket times are UTC).</summary>
    public const int IstMinutes = 330;

    // ------------------------------------------------------------------ the entities
    // 2026-12-05 (migration 0139): a login ticked as a test record is not rated (nor in the leaderboard).

    public const string MainUsersSql = """
        SELECT LTRIM(RTRIM(u.UserId)) AS UserId, u.UserName, u.RoleId, LTRIM(RTRIM(u.CreatedBy)) AS CreatedBy, u.AgencyKind, st.StateName
        FROM dbo.Users u
        OUTER APPLY (SELECT TOP (1) s.StateName FROM dbo.States s WHERE s.StateCode = u.StateCode) st
        WHERE u.RoleId IN (2, 3) AND u.IsActive = 1 AND ISNULL(u.IsTestRecord, 0) = 0 AND NULLIF(LTRIM(u.UserId), '') IS NOT NULL;
        """;

    /// <summary>The users of ZED_CONSULTANT and ZED_SURVEILLANCE (no agency kinds there).</summary>
    public const string OtherUsersSql = """
        SELECT LTRIM(RTRIM(u.UserId)) AS UserId, u.UserName, u.RoleId, LTRIM(RTRIM(u.CreatedBy)) AS CreatedBy, CAST(NULL AS varchar(30)) AS AgencyKind, st.StateName
        FROM dbo.Users u
        OUTER APPLY (SELECT TOP (1) s.StateName FROM dbo.States s WHERE s.StateCode = u.StateCode) st
        WHERE u.RoleId IN (2, 3) AND u.IsActive = 1 AND ISNULL(u.IsTestRecord, 0) = 0 AND NULLIF(LTRIM(u.UserId), '') IS NOT NULL;
        """;

    public sealed record UserRow(string UserId, string? UserName, int RoleId, string? CreatedBy, string? AgencyKind, string? StateName);

    public const string OperationAdminsSql = """
        SELECT LTRIM(RTRIM(s.UserId)) AS UserId, s.UserName, s.ScopeStates,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Users o WHERE o.UserId = s.OwnerUserId AND o.ScreenAccess = 'incentives') THEN 1 ELSE 0 END AS bit) AS IncentivesAdmin
        FROM dbo.V4SubUsers s
        WHERE s.OwnerRoleId = 7 AND s.IsActive = 1 AND NULLIF(LTRIM(s.UserId), '') IS NOT NULL;
        """;

    public sealed record OperationAdminRow(string UserId, string? UserName, string? ScopeStates, bool IncentivesAdmin);

    // ------------------------------------------------------------------ the measures

    /// <summary>The allotments of main and ZED_SURVEILLANCE (every manual, automatic and re-allotment; not handholding nor incentive).</summary>
    public const string AllotmentsFromTable = """
        INSERT INTO #A (AgencyId, ZedId, Lvl, At)
        SELECT LTRIM(RTRIM(AgencyId)), ZedId, CertificationType, CreatedDate FROM dbo.AgencyAllotmentHistory WITH (NOLOCK)
        WHERE NULLIF(LTRIM(AgencyId), '') IS NOT NULL AND CreatedDate IS NOT NULL AND CreatedDate < @To
          AND ISNULL(AllotType, '') <> 'SchemeOnsite' AND ISNULL(AllotType, '') NOT LIKE 'Handholding%';
        """;

    /// <summary>The allotments of ZED_CONSULTANT (no AgencyAllotmentHistory there): its "… Alotted to Agency {id}" history lines.</summary>
    public const string AllotmentsFromLines = """
        INSERT INTO #A (AgencyId, ZedId, Lvl, At)
        SELECT x.AgencyId, h.ZedId, h.CertificationType, h.CreatedDate FROM dbo.MsmeHistory h WITH (NOLOCK)
        CROSS APPLY (SELECT LTRIM(RTRIM(LEFT(SUBSTRING(h.Descrip, CHARINDEX(' Alotted to Agency ', h.Descrip) + 19, 50), 50))) AS AgencyId) x
        WHERE h.Descrip LIKE '% Alotted to Agency %' AND h.CreatedDate IS NOT NULL AND h.CreatedDate < @To AND x.AgencyId <> '';
        """;

    /// <summary>
    /// The counts of a month (@From, @To: local time, as MsmeHistory) by role (agency = the agency or organisation; assessor = the
    /// assessor or consultant): allotted, rejected (a "Rejected by Agency" line, of the agency of the last allotment before it),
    /// sentback (to the agency by the Master Admin; to the desktop assessor by the agency; to the consultant by the CO), active (cases
    /// with a history line in the month), ncassess / ncraised (desktop and site assessments of the month and their NC count), quality
    /// (the points of the month's quality observations: about the agency, and about the assessor).
    /// </summary>
    public static string CountsSql(PortalSystem system) => """
        SET NOCOUNT ON;
        IF OBJECT_ID('tempdb..#A') IS NOT NULL DROP TABLE #A;
        CREATE TABLE #A (AgencyId varchar(50) NOT NULL, ZedId varchar(50) NULL, Lvl varchar(50) NULL, At datetime NOT NULL);
        """ + "\n" + (system == PortalSystem.Consultancy ? AllotmentsFromLines : AllotmentsFromTable) + "\n" + """
        SELECT t.Role, t.EntityId, t.Measure, SUM(t.N) AS N FROM (
            SELECT 'agency' AS Role, a.AgencyId AS EntityId, 'allotted' AS Measure, 1 AS N FROM #A a WHERE a.At >= @From AND a.At < @To
            UNION ALL
            SELECT 'agency', x.AgencyId, 'rejected', 1
            FROM dbo.MsmeHistory h WITH (NOLOCK)
            CROSS APPLY (SELECT TOP (1) a.AgencyId FROM #A a WHERE a.ZedId = h.ZedId AND a.Lvl = h.CertificationType AND a.At <= h.CreatedDate ORDER BY a.At DESC) x
            WHERE h.CreatedDate >= @From AND h.CreatedDate < @To
              AND (h.Descrip LIKE 'DA for % Rejected by Agency due to %' OR h.Descrip LIKE 'SA for % Rejected by Agency due to %')
            UNION ALL
            SELECT CASE WHEN h.StatusType LIKE 'MasterAdmin %' THEN 'agency' ELSE 'assessor' END,
                   LTRIM(RTRIM(CASE WHEN h.StatusType LIKE 'MasterAdmin %' THEN c.CertificationBodyUserId ELSE c.DesktopAssessorId END)), 'sentback', 1
            FROM dbo.MsmeHistory h WITH (NOLOCK)
            JOIN dbo.MsmeCertifications c WITH (NOLOCK) ON c.ZedId = h.ZedId AND c.Certification = h.CertificationType
            WHERE h.CreatedDate >= @From AND h.CreatedDate < @To
              AND h.StatusType IN ('MasterAdmin Send back to Agency for Reallocation', 'MasterAdmin Send back to Assessor from Rejection', 'MasterAdmin NC Step Back',
                                   'Agency Send back to Assessor', 'CO Send back to Consultant')
            UNION ALL
            SELECT v.Role, LTRIM(RTRIM(v.UserId)), 'active', 1
            FROM (SELECT DISTINCT ZedId, CertificationType FROM dbo.MsmeHistory WITH (NOLOCK) WHERE CreatedDate >= @From AND CreatedDate < @To) h
            JOIN dbo.MsmeCertifications c WITH (NOLOCK) ON c.ZedId = h.ZedId AND c.Certification = h.CertificationType
            CROSS APPLY (VALUES ('agency', c.CertificationBodyUserId), ('assessor', c.DesktopAssessorId),
                                ('assessor', CASE WHEN c.SiteAssessorId <> ISNULL(c.DesktopAssessorId, '') THEN c.SiteAssessorId END)) v (Role, UserId)
            WHERE NULLIF(LTRIM(v.UserId), '') IS NOT NULL
            UNION ALL
            SELECT 'assessor', LTRIM(RTRIM(CASE WHEN k.AssessmentType = 'DA' THEN c.DesktopAssessorId ELSE c.SiteAssessorId END)), m.Measure, m.N
            FROM dbo.AssessorComments k WITH (NOLOCK)
            JOIN dbo.MsmeCertifications c WITH (NOLOCK) ON c.ZedId = k.ZedId AND c.Certification = k.Certification
            CROSS APPLY (VALUES ('ncassess', 1), ('ncraised', ISNULL(k.NcCount, 0))) m (Measure, N)
            WHERE k.AssessmentType IN ('DA', 'SA') AND k.CertificationStatusDate >= @From AND k.CertificationStatusDate < @To
            UNION ALL
            SELECT q.Role, LTRIM(RTRIM(q.UserId)), 'quality', CASE k.QoSeverity WHEN 'Critical' THEN 5 WHEN 'Major' THEN 3 ELSE 1 END
            FROM dbo.AssessorComments k WITH (NOLOCK)
            CROSS APPLY (VALUES ('agency', COALESCE(k.QoAgencyId, CASE WHEN k.QoAbout = 'Agency' THEN k.QoAboutUserId END)),
                                ('assessor', CASE WHEN k.QoAbout <> 'Agency' THEN k.QoAboutUserId END)) q (Role, UserId)
            WHERE k.AssessmentType = 'QualityObs' AND k.QoParentId IS NULL AND k.CertificationStatusDate >= @From AND k.CertificationStatusDate < @To
              AND NULLIF(LTRIM(q.UserId), '') IS NOT NULL
        ) t
        WHERE NULLIF(t.EntityId, '') IS NOT NULL
        GROUP BY t.Role, t.EntityId, t.Measure;
        DROP TABLE #A;
        """;

    /// <summary>The incentive agencies' allotments and rejections of the month (main's staff history lines of the scheme workflow).</summary>
    public const string IncentiveCountsSql = """
        SELECT 'incentive' AS Role, t.EntityId, t.Measure, COUNT(*) AS N FROM (
            SELECT CASE WHEN h.Descrip LIKE '% rejected by agency %' THEN 'rejected' ELSE 'allotted' END AS Measure,
                   LTRIM(RTRIM(LEFT(x.Rest, PATINDEX('%[ :]%', x.Rest + ' ') - 1))) AS EntityId
            FROM dbo.MsmeHistory h WITH (NOLOCK)
            CROSS APPLY (SELECT SUBSTRING(h.Descrip, CHARINDEX(' agency ', h.Descrip) + 8, 60) AS Rest) x
            WHERE h.StatusType = 'StaffAction' AND h.CreatedDate >= @From AND h.CreatedDate < @To
              AND (h.Descrip LIKE 'Scheme application allotted to agency %' OR h.Descrip LIKE 'Scheme application allotted for onsite verification to agency %'
                   OR h.Descrip LIKE 'Scheme application allotment rejected by agency %' OR h.Descrip LIKE 'Onsite allotment rejected by agency %')
        ) t
        WHERE t.EntityId <> ''
        GROUP BY t.Measure, t.EntityId;
        """;

    public sealed record CountRow(string Role, string EntityId, string Measure, int N);

    // ------------------------------------------------------------------ reading

    private ISqlExecutor? Database(PortalSystem system) => system == PortalSystem.Main ? db : SystemDatabases.Open(services, system);

    private static readonly PortalSystem[] Systems = [PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance];

    /// <summary>Every rated entity of the three portals (a portal whose database cannot be read is left out, with a warning).</summary>
    public async Task<IReadOnlyList<RatedEntity>> EntitiesAsync(CancellationToken ct)
    {
        var all = new List<RatedEntity>();
        foreach (var system in Systems)
        {
            if (Database(system) is not { } sdb) continue;
            try
            {
                var users = await sdb.QuerySqlAsync<UserRow>(system == PortalSystem.Main ? MainUsersSql : OtherUsersSql, null, ct);
                var ops = await sdb.QuerySqlAsync<OperationAdminRow>(OperationAdminsSql, null, ct);
                all.AddRange(Classify(system, users, ops));
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Ratings: the logins of {System} could not be read", system);
            }
        }
        return all;
    }

    /// <summary>The rated entities of one portal's logins and operation admins.</summary>
    public static IEnumerable<RatedEntity> Classify(PortalSystem system, IEnumerable<UserRow> users, IEnumerable<OperationAdminRow> ops)
    {
        var name = RatingCatalog.SystemOf(system);
        var list = users.Where(u => !string.IsNullOrWhiteSpace(u.UserId)).ToList();
        var schemeAgencies = list.Where(u => u.RoleId == 2 && IsScheme(u.AgencyKind)).Select(u => u.UserId.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<(string, string)>();
        foreach (var u in list)
        {
            var id = u.UserId.Trim();
            var type = (system, u.RoleId) switch
            {
                (PortalSystem.Consultancy, 2) => RatingCatalog.ConsultantOrganisation,
                (PortalSystem.Consultancy, 3) => RatingCatalog.Consultant,
                (PortalSystem.Main, 2) when IsScheme(u.AgencyKind) => RatingCatalog.IncentiveAgency,
                (PortalSystem.Main, 3) when u.CreatedBy is { } by && schemeAgencies.Contains(by.Trim()) => RatingCatalog.VerificationOfficer,
                (_, 2) => RatingCatalog.AssessmentAgency,
                _ => RatingCatalog.Assessor,
            };
            if (!seen.Add((type, id))) continue;
            var supervisor = u.RoleId == 3 && !string.IsNullOrWhiteSpace(u.CreatedBy) ? u.CreatedBy.Trim() : null;
            yield return new RatedEntity(type, name, id, string.IsNullOrWhiteSpace(u.UserName) ? id : u.UserName.Trim(), supervisor, u.StateName?.Trim());
        }
        foreach (var o in ops.Where(o => !string.IsNullOrWhiteSpace(o.UserId)))
        {
            var id = o.UserId.Trim();
            if (!seen.Add((RatingCatalog.OperationAdmin, id))) continue;
            yield return new RatedEntity(RatingCatalog.OperationAdmin, name, id, string.IsNullOrWhiteSpace(o.UserName) ? id : o.UserName.Trim(), null, null,
                o.ScopeStates, o.IncentivesAdmin);
        }
    }

    private static bool IsScheme(string? kind) => kind?.Trim().StartsWith("Scheme", StringComparison.OrdinalIgnoreCase) == true;

    // ------------------------------------------------------------------ computing a month

    /// <summary>The inputs of a month, read once for every entity.</summary>
    public sealed class MonthData
    {
        public Dictionary<(string Kind, string System, string Id), (int Answers, decimal Average)> Feedback { get; } = new(KeyComparer.Instance3);
        public Dictionary<(string System, string Role, string Id, string Measure), int> Counts { get; } = new(KeyComparer.Instance4);
        public Dictionary<(string Type, string System, string Id), int> Complaints { get; } = new(KeyComparer.Instance3);
        public Dictionary<(string Type, string System, string Id), (int Within, int Delayed)> Tat { get; } = new(KeyComparer.Instance3);
        public Dictionary<(string Type, string System, string Id), decimal> Supervisor { get; } = new(KeyComparer.Instance3);
        /// <summary>The stored rows of the month (a month already over keeps its TAT figure).</summary>
        public Dictionary<(string Type, string System, string Id), RatingScoreRow> Stored { get; } = new(KeyComparer.Instance3);
        public bool TatLive { get; set; }
    }

    /// <summary>Works out every entity's month and saves the open ones; returns the number of entities written.</summary>
    public async Task<int> ComputeAsync(DateTime month, CancellationToken ct)
    {
        month = RatingMath.MonthOf(month);
        var settings = await RatingStore.SettingsAsync(db, ct);
        var entities = await EntitiesAsync(ct);
        var data = await ReadMonthAsync(month, entities, ct);
        var written = 0;
        foreach (var e in entities)
        {
            if (data.Stored.TryGetValue((e.Type, e.System, e.Id), out var stored) && stored.Frozen) continue;
            var row = Score(e, month, data, settings);
            await db.ExecuteSqlAsync(RatingStore.UpsertSql, new
            {
                RatingMonth = month, row.EntityType, row.EntitySystem, row.EntityId, EntityName = Cut(row.EntityName, 200), row.SupervisorId,
                StateName = Cut(row.StateName, 200), row.Overall, row.FeedbackScore, row.FeedbackCount, row.PerformanceScore, row.SupervisorScore, row.Measures,
            }, ct);
            written++;
        }
        log.LogInformation("Ratings of {Month:yyyy-MM}: {Count} entities worked out", month, written);
        return written;
    }

    private async Task<MonthData> ReadMonthAsync(DateTime month, IReadOnlyList<RatedEntity> entities, CancellationToken ct)
    {
        var data = new MonthData();
        var next = month.AddMonths(1);
        var fromUtc = month.AddMinutes(-IstMinutes);
        var toUtc = next.AddMinutes(-IstMinutes);

        foreach (var r in await db.QuerySqlAsync<RatingScoreRow>(RatingStore.MonthSql, new { Month = month }, ct))
            data.Stored[(r.EntityType, r.EntitySystem, r.EntityId.Trim())] = r;
        foreach (var s in await db.QuerySqlAsync<RatingSupervisorRow>(RatingStore.SupervisorMonthSql, new { Month = month }, ct))
            data.Supervisor[(s.EntityType, s.EntitySystem, s.EntityId.Trim())] = s.Stars;

        try
        {
            foreach (var f in await db.QuerySqlAsync<RatingStore.FeedbackRow>(RatingStore.FeedbackSql, new { From = fromUtc, To = toUtc }, ct))
                data.Feedback[(f.SubjectKind, f.SubjectSystem, f.UserId.Trim())] = (f.Answers, f.Average);
            foreach (var c in await db.QuerySqlAsync<RatingStore.ComplaintRow>(RatingStore.ComplaintsSql, new { From = fromUtc, To = toUtc }, ct))
                data.Complaints[(c.AboutKind, c.AboutSystem, c.AboutUserId.Trim())] = c.N;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Ratings of {Month:yyyy-MM}: the feedback could not be read (is migration 0128 applied?)", month);
        }

        foreach (var system in Systems)
        {
            if (Database(system) is not { } sdb) continue;
            var name = RatingCatalog.SystemOf(system);
            try
            {
                var rows = (await sdb.QuerySqlAsync<CountRow>(CountsSql(system), new { From = month, To = next }, ct)).ToList();
                if (system == PortalSystem.Main)
                    rows.AddRange(await sdb.QuerySqlAsync<CountRow>(IncentiveCountsSql, new { From = month, To = next }, ct));
                foreach (var c in rows)
                {
                    var key = (name, c.Role, c.EntityId.Trim(), c.Measure);
                    data.Counts[key] = data.Counts.GetValueOrDefault(key) + c.N;
                }
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Ratings of {Month:yyyy-MM}: the measures of {System} could not be read", month, system);
            }
        }

        // TAT: the TAT dashboard's open cases now, for the current month only.
        data.TatLive = month == RatingMath.MonthOf(DateTime.Now);
        if (data.TatLive)
        {
            try
            {
                var set = await services.GetRequiredService<TatDashboardData>().GetAsync(false, ct);
                CountTat(set.Cases, entities, data.Tat);
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
                log.LogWarning(ex, "Ratings: the TAT dashboard could not be read; TAT is left out this time");
            }
        }
        return data;
    }

    /// <summary>The system of a TAT dashboard module.</summary>
    public static string SystemOfModule(string module) => module switch
    {
        TatDashboardData.Handholding => RatingCatalog.Consultancy,
        TatDashboardData.Surveillance => RatingCatalog.Surveillance,
        _ => RatingCatalog.Main,
    };

    /// <summary>The entity type of a TAT dashboard owner type (operation admins are matched by state; the MSME and DFO are not rated).</summary>
    public static string? TypeOfOwner(string ownerType) => ownerType switch
    {
        TatDashboardOwners.Agency => RatingCatalog.AssessmentAgency,
        TatDashboardOwners.Assessor => RatingCatalog.Assessor,
        TatDashboardOwners.Co => RatingCatalog.ConsultantOrganisation,
        TatDashboardOwners.Consultant => RatingCatalog.Consultant,
        TatDashboardOwners.IncentiveAgency => RatingCatalog.IncentiveAgency,
        TatDashboardOwners.Officer => RatingCatalog.VerificationOfficer,
        _ => null,
    };

    /// <summary>Within / delayed of the open cases with a TAT, by owner (operation admins: the cases of their portal and states).</summary>
    public static void CountTat(IEnumerable<TatDashboardCase> cases, IEnumerable<RatedEntity> entities,
        IDictionary<(string Type, string System, string Id), (int Within, int Delayed)> into)
    {
        var ops = entities.Where(e => e.Type == RatingCatalog.OperationAdmin).ToList();
        void Add((string, string, string) key, bool delayed)
        {
            (int Within, int Delayed) v = into.TryGetValue(key, out var x) ? x : (0, 0);
            into[key] = delayed ? (v.Within, v.Delayed + 1) : (v.Within + 1, v.Delayed);
        }
        foreach (var c in cases)
        {
            if (!c.Open || c.LateDays is not { } late) continue;
            var system = SystemOfModule(c.Module);
            var delayed = late > 0;
            if (c.OwnerType == TatDashboardOwners.OperationAdmin)
            {
                var incentives = c.Module == TatDashboardData.Incentives;
                foreach (var o in ops)
                {
                    if (o.System != system || (system == RatingCatalog.Main && o.IncentivesAdmin != incentives)) continue;
                    if (!InScope(o.ScopeStates, c.StateCode)) continue;
                    Add((o.Type, o.System, o.Id), delayed);
                }
                continue;
            }
            if (TypeOfOwner(c.OwnerType) is not { } type || string.IsNullOrWhiteSpace(c.OwnerId)) continue;
            Add((type, system, c.OwnerId.Trim()), delayed);
        }
    }

    /// <summary>An operation admin's states (comma-separated codes; empty = every state).</summary>
    public static bool InScope(string? scopeStates, string? stateCode)
    {
        var codes = (scopeStates ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return codes.Length == 0 || (stateCode is { } s && codes.Contains(s.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The role of an entity type in <see cref="CountsSql"/> (agency / assessor) or <see cref="IncentiveCountsSql"/>.</summary>
    private static string RoleOf(string type) => type switch
    {
        RatingCatalog.AssessmentAgency or RatingCatalog.ConsultantOrganisation => "agency",
        RatingCatalog.IncentiveAgency => "incentive",
        _ => "assessor",
    };

    /// <summary>One entity's month from the month's inputs.</summary>
    public static RatingScoreRow Score(RatedEntity e, DateTime month, MonthData data, RatingSettings settings)
    {
        var key = (e.Type, e.System, e.Id);
        int Count(string measure) => data.Counts.GetValueOrDefault((e.System, RoleOf(e.Type), e.Id, measure));

        (int Answers, decimal Average)? feedback = RatingCatalog.FeedbackKind(e.Type, e.System) is { } kind
            && data.Feedback.TryGetValue((kind, e.System, e.Id), out var f) ? f : null;
        decimal? feedbackScore = feedback is { Answers: > 0 } fb ? RatingMath.Clamp(fb.Average) : null;
        decimal? supervisor = data.Supervisor.TryGetValue(key, out var stars) ? RatingMath.Clamp(stars) : null;

        // TAT: live for the current month; a month already over keeps what was stored.
        (int Within, int Delayed) tat = (0, 0);
        if (data.TatLive && data.Tat.TryGetValue(key, out var live)) tat = (live.Within, live.Delayed);
        else if (data.Stored.TryGetValue(key, out var old) && RatingStore.ParseMeasures(old.Measures).FirstOrDefault(m => m.Key == RatingCatalog.Tat) is { } t)
            tat = (t.Count, Math.Max(0, t.Of - t.Count));

        var active = Count("active");
        var results = new List<MeasureResult>();
        foreach (var m in RatingCatalog.MeasuresOf(e.Type).Where(m => m != RatingCatalog.Complaints))
        {
            var (enabled, weight) = settings.MeasureOf(e.Type, m);
            results.Add(m switch
            {
                RatingCatalog.Tat => new(m, RatingMath.Tat(tat.Within, tat.Delayed), weight, enabled, tat.Within, tat.Within + tat.Delayed),
                RatingCatalog.Nc => new(m, RatingMath.Nc(Count("ncraised"), Count("ncassess")), weight, enabled, Count("ncraised"), Count("ncassess")),
                RatingCatalog.Rejection => new(m, RatingMath.Rejection(Count("rejected"), Count("allotted")), weight, enabled, Count("rejected"), Count("allotted")),
                RatingCatalog.SentBack => new(m, RatingMath.SentBack(Count("sentback"), active), weight, enabled, Count("sentback"), active),
                _ => new(m, RatingMath.Quality(Count("quality"), active), weight, enabled, Count("quality"), active),
            });
        }
        if (RatingCatalog.MeasuresOf(e.Type).Contains(RatingCatalog.Complaints))
        {
            var complaints = data.Complaints.GetValueOrDefault(key);
            var other = results.Any(r => r.Score is not null) || feedbackScore is not null || supervisor is not null;
            var (enabled, weight) = settings.MeasureOf(e.Type, RatingCatalog.Complaints);
            results.Add(new(RatingCatalog.Complaints, RatingMath.Complaints(complaints, other), weight, enabled, complaints, 0));
        }

        var performance = RatingMath.Performance(results);
        var overall = RatingMath.Overall(feedbackScore, performance, supervisor, settings.SourcesOf(e.Type));
        return new RatingScoreRow(0, month, e.Type, e.System, e.Id, e.Name, e.SupervisorId, e.StateName, overall, feedbackScore, feedback?.Answers ?? 0,
            performance, supervisor, RatingStore.MeasuresJson(results), false, DateTime.Now, null);
    }

    /// <summary>A stored month with the current weights (or a new supervisor score): measures re-weighted, sources re-combined.</summary>
    public static (decimal? Overall, decimal? Performance, string Measures) Recombine(RatingScoreRow row, decimal? supervisor, RatingSettings settings)
    {
        var measures = RatingStore.ParseMeasures(row.Measures)
            .Select(m => { var (enabled, weight) = settings.MeasureOf(row.EntityType, m.Key); return m with { Enabled = enabled, Weight = weight }; })
            .ToList();
        var performance = measures.Count == 0 ? row.PerformanceScore : RatingMath.Performance(measures);
        var overall = RatingMath.Overall(row.FeedbackScore, performance, supervisor, settings.SourcesOf(row.EntityType));
        return (overall, performance, RatingStore.MeasuresJson(measures));
    }

    /// <summary>Re-combines every open row of a month with the current weights (after the Admin saves them).</summary>
    public static async Task<int> RecombineMonthAsync(ISqlExecutor db, DateTime month, CancellationToken ct)
    {
        var settings = await RatingStore.SettingsAsync(db, ct);
        var count = 0;
        foreach (var row in await db.QuerySqlAsync<RatingScoreRow>(RatingStore.MonthSql, new { Month = RatingMath.MonthOf(month) }, ct))
        {
            if (row.Frozen) continue;
            var (overall, performance, measures) = Recombine(row, row.SupervisorScore, settings);
            await db.ExecuteSqlAsync(RatingStore.RecombineSql,
                new { row.Id, Overall = overall, PerformanceScore = performance, row.SupervisorScore, Measures = measures }, ct);
            count++;
        }
        return count;
    }

    /// <summary>
    /// Saves a supervisor's stars of the month and re-combines the entity's open row (adds one when the month has none yet). Runs on
    /// any of the three hosts (three-part names).
    /// </summary>
    public static async Task SaveSupervisorAsync(ISqlExecutor db, RatedEntity e, DateTime month, int stars, string? comment, string ratedBy, string? ratedByName,
        CancellationToken ct)
    {
        month = RatingMath.MonthOf(month);
        await db.ExecuteSqlAsync(RatingStore.SaveSupervisorSql, new
        {
            RatingMonth = month, EntityType = e.Type, EntitySystem = e.System, EntityId = e.Id, Stars = (byte)stars, Comment = comment,
            RatedBy = ratedBy, RatedByName = Cut(ratedByName, 150),
        }, ct);
        var settings = await RatingStore.SettingsAsync(db, ct);
        var row = (await db.QuerySqlAsync<RatingScoreRow>(RatingStore.EntitySql, new { Type = e.Type, System = e.System, EntityId = e.Id, From = month }, ct))
            .FirstOrDefault(r => r.RatingMonth == month);
        if (row is null)
        {
            var overall = RatingMath.Overall(null, null, stars, settings.SourcesOf(e.Type));
            await db.ExecuteSqlAsync(RatingStore.UpsertSql, new
            {
                RatingMonth = month, EntityType = e.Type, EntitySystem = e.System, EntityId = e.Id, EntityName = Cut(e.Name, 200), e.SupervisorId,
                StateName = Cut(e.StateName, 200), Overall = overall, FeedbackScore = (decimal?)null, FeedbackCount = 0, PerformanceScore = (decimal?)null,
                SupervisorScore = (decimal?)stars, Measures = (string?)null,
            }, ct);
            return;
        }
        if (row.Frozen) return;
        var (o, p, m) = Recombine(row, stars, settings);
        await db.ExecuteSqlAsync(RatingStore.RecombineSql, new { row.Id, Overall = o, PerformanceScore = p, SupervisorScore = (decimal?)stars, Measures = m }, ct);
    }

    private static string? Cut(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];

    /// <summary>Case-insensitive tuple keys (user IDs are compared as the database does).</summary>
    private sealed class KeyComparer :
        IEqualityComparer<(string, string, string)>, IEqualityComparer<(string, string, string, string)>
    {
        public static readonly KeyComparer Instance3 = new();
        public static readonly KeyComparer Instance4 = new();
        private static readonly StringComparer C = StringComparer.OrdinalIgnoreCase;

        public bool Equals((string, string, string) x, (string, string, string) y) => C.Equals(x.Item1, y.Item1) && C.Equals(x.Item2, y.Item2) && C.Equals(x.Item3, y.Item3);
        public int GetHashCode((string, string, string) k) => HashCode.Combine(C.GetHashCode(k.Item1), C.GetHashCode(k.Item2), C.GetHashCode(k.Item3));

        public bool Equals((string, string, string, string) x, (string, string, string, string) y) =>
            C.Equals(x.Item1, y.Item1) && C.Equals(x.Item2, y.Item2) && C.Equals(x.Item3, y.Item3) && C.Equals(x.Item4, y.Item4);

        public int GetHashCode((string, string, string, string) k) =>
            HashCode.Combine(C.GetHashCode(k.Item1), C.GetHashCode(k.Item2), C.GetHashCode(k.Item3), C.GetHashCode(k.Item4));
    }
}
