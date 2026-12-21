using Dapper;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-11-18 (the user: "certification level wise numbers allocated to the respective agency ... also for the assessors ...
/// same in the assessment agency login"): how many applications (MsmeCertifications rows) each agency and each assessor has
/// been allotted, per certification level, for the Assessment Agencies list, the assessor lists and the agency's own
/// assessors page (main and Surveillance; each reads its own database's MsmeCertifications). One grouped query per list,
/// never one per row; read-only, no procedure or table is changed.
/// <para>
/// The rules (on the current allotment columns, which the allot procedures overwrite):
/// <list type="bullet">
/// <item><b>Agency allotted</b>: every row whose CertificationBodyUserId is the agency (SP_ASSESSMENT_ALLOT_TO_AGENCY and the
/// auto allotment set it for the desktop stage and it stays for the site stage), current and finished alike, ZedId_D / _R_
/// archived copies included, EXCEPT rows the agency rejected (SP_ASSESSMENT_REJECT_UNIT_FOR_DA / _FOR_SA set
/// ReasonForRejection and leave the row with the agency until the Master Admin re-allots it, which clears the reason).</item>
/// <item><b>Assessor allotted</b>: every row where the assessor is the desktop assessor (DesktopAssessorId, unless the assessor
/// rejected it: DesktopReasonForRejection set, waiting for the agency to re-allot), the lead / site assessor (SiteAssessorId)
/// or the co-assessor (CoAssessorId); a row counts once per assessor even when one person holds two of these roles.</item>
/// <item><b>Completed</b>: certified, as the dashboard counts it: status 16, or 6 with the desktop certificate number
/// (a desktop-only level), and not a rejected copy.</item>
/// <item><b>Rejected</b>: closed without a certificate: status 99 (rejected), 7 / 17 (auto-rejected, NCs not closed in time)
/// or a rejected copy (ZedId_D...).</item>
/// <item><b>In progress</b>: the rest (allotted − completed − rejected).</item>
/// </list>
/// A desktop assessor is no longer counted on a row once that row is re-allotted to another agency (the procedure clears
/// DesktopAssessorId): there is no allotment history table for assessors to count from.
/// </para>
/// </summary>
public static class UserLevelCounts
{
    /// <param name="Code">The level code as stored (Bronze, Silver, Gold, ZEDX, a level the Admin added).</param>
    /// <param name="Name">What pages show (ZED-X for ZEDX).</param>
    public sealed record LevelCount(string Code, string Name, int Allotted, int InProgress, int Completed, int Rejected);

    public sealed class Row
    {
        public string? UserId { get; init; }
        public string? Code { get; init; }
        /// <summary>The level of a milestone row (<see cref="MilestoneSql"/> only).</summary>
        public string? Level { get; init; }
        public int Allotted { get; init; }
        public int Completed { get; init; }
        public int Rejected { get; init; }
    }

    private const string Rejected = "C.CertificationStatus IN (7, 17, 99) OR C.ZedId LIKE '%[_]D%'";
    private const string Completed = "C.ZedId NOT LIKE '%[_]D%' AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL))";
    private const string Sums =
        $"COUNT(*) AS Allotted, SUM(CASE WHEN {Completed} THEN 1 ELSE 0 END) AS Completed, SUM(CASE WHEN {Rejected} THEN 1 ELSE 0 END) AS Rejected ";

    /// <summary>
    /// 2026-12-21 (the user, a Services-only Master Admin saw Manufacturing agencies' counts: "If it is service sector, only show service
    /// sector number"): a login with a scope counts only the cases inside it (<see cref="ScopedUnits"/>' rule, in SQL): the unit (the
    /// ZED ID, or the base ID of a rejected copy) in the login's plant states (Msme.PStateId / PStateName) and of its category (its NIC
    /// sector's type in Master → Sectors, else its Udyam activity; unknown = not hidden), and an operation admin's agencies only. The
    /// level is applied to the rows (<see cref="Counts"/>). Unscoped (@Scoped = 0, @AgenciesLimited = 0): every case, as before.
    /// </summary>
    internal const string ScopeFilter =
        "AND (@Scoped = 0 OR EXISTS (SELECT 1 FROM dbo.Msme M " +
        "OUTER APPLY (SELECT TOP (1) S.SectorType FROM dbo.Sectors S WHERE LTRIM(RTRIM(S.SectorCode)) = LEFT(LTRIM(M.TwoDigitActivity), 2) " +
        "AND S.SectorType IN ('Manufacturing', 'Services')) T " +
        "WHERE M.ZedId IN (C.ZedId, CASE WHEN CHARINDEX('_', C.ZedId) > 1 THEN LEFT(C.ZedId, CHARINDEX('_', C.ZedId) - 1) ELSE C.ZedId END) " +
        "AND (@StatesLimited = 0 OR M.PStateId IN @StateCodes OR M.PStateName IN @StateNames) " +
        "AND (@Sector IS NULL OR COALESCE(T.SectorType, CASE WHEN NULLIF(LTRIM(M.Activity), '') IS NULL THEN NULL " +
        "WHEN LTRIM(M.Activity) LIKE 'Manuf%' THEN 'Manufacturing' ELSE 'Services' END, @Sector) = @Sector))) " +
        "AND (@AgenciesLimited = 0 OR C.CertificationBodyUserId IN @Agencies) ";

    /// <summary>Per agency and level (all agencies, or the one of @AgencyId). See the class for the rule.</summary>
    public const string AgencySql =
        "SELECT /* agency level counts */ LTRIM(RTRIM(C.CertificationBodyUserId)) AS UserId, LTRIM(RTRIM(C.Certification)) AS Code, " + Sums +
        "FROM dbo.MsmeCertifications C " +
        "WHERE ISNULL(C.CertificationBodyUserId, '') <> '' AND ISNULL(C.ReasonForRejection, '') = '' AND ISNULL(C.Certification, '') <> '' " +
        "AND (@AgencyId IS NULL OR C.CertificationBodyUserId = @AgencyId) " + ScopeFilter +
        "GROUP BY LTRIM(RTRIM(C.CertificationBodyUserId)), LTRIM(RTRIM(C.Certification));";

    /// <summary>Per assessor and level (all assessors, or those the agency of @AgencyId created). See the class for the rule.</summary>
    public const string AssessorSql =
        "SELECT /* assessor level counts */ A.UserId, LTRIM(RTRIM(C.Certification)) AS Code, " + Sums +
        "FROM dbo.MsmeCertifications C " +
        "CROSS APPLY (SELECT LTRIM(RTRIM(C.DesktopAssessorId)) AS UserId WHERE ISNULL(C.DesktopAssessorId, '') <> '' AND ISNULL(C.DesktopReasonForRejection, '') = '' " +
        "UNION SELECT LTRIM(RTRIM(C.SiteAssessorId)) WHERE ISNULL(C.SiteAssessorId, '') <> '' " +
        "UNION SELECT LTRIM(RTRIM(C.CoAssessorId)) WHERE ISNULL(C.CoAssessorId, '') <> '') A " +
        "WHERE (ISNULL(C.DesktopAssessorId, '') <> '' OR ISNULL(C.SiteAssessorId, '') <> '' OR ISNULL(C.CoAssessorId, '') <> '') " +
        "AND ISNULL(C.Certification, '') <> '' " +
        "AND (@AgencyId IS NULL OR EXISTS (SELECT 1 FROM dbo.Users U WHERE U.UserId = A.UserId AND U.RoleId = 3 AND U.CreatedBy = @AgencyId)) " + ScopeFilter +
        "GROUP BY A.UserId, LTRIM(RTRIM(C.Certification));";

    /// <summary>The counts of one list, by user id (any case); <see cref="Of"/> gives a user's per level.</summary>
    /// <remarks>2026-12-21: with a <paramref name="scope"/>, only its levels (rows and the zero columns of the others).</remarks>
    public sealed class Counts(IReadOnlyList<Row> rows, LoginScope? scope = null)
    {
        private readonly Dictionary<string, List<Row>> byUser = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.UserId) && !string.IsNullOrWhiteSpace(r.Code) && scope?.AllowsLevel(r.Code) != false)
            .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Every enabled level in the Admin's order (zero when none), then any other level the user has rows of (a disabled
        /// or unknown code), so nothing allotted is hidden.
        /// </summary>
        public IReadOnlyList<LevelCount> Of(string? userId)
        {
            var own = userId is not null && byUser.TryGetValue(userId.Trim(), out var list) ? list : [];
            var byCode = new Dictionary<string, (int Allotted, int Completed, int Rejected)>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in own)
            {
                var code = LevelRegistry.Canonical(r.Code) ?? r.Code!.Trim();
                var t = byCode.GetValueOrDefault(code);
                byCode[code] = (t.Allotted + r.Allotted, t.Completed + r.Completed, t.Rejected + r.Rejected);
            }
            var result = new List<LevelCount>();
            foreach (var level in LevelRegistry.All.Where(l => l.IsEnabled && scope?.AllowsLevel(l.Code) != false))
                result.Add(Make(level.Code, byCode.GetValueOrDefault(level.Code)));
            foreach (var (code, t) in byCode.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                if (!result.Any(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)) && t.Allotted > 0)
                    result.Add(Make(code, t));
            return result;
        }

        private static LevelCount Make(string code, (int Allotted, int Completed, int Rejected) t) =>
            new(code, LevelRegistry.NameOf(code), t.Allotted, Math.Max(0, t.Allotted - t.Completed - t.Rejected), t.Completed, t.Rejected);
    }

    /// <summary>
    /// 2026-12-15 (the user: "one more column showing no. of cases allocated by Milestone wise", in the assessment list's
    /// style): the Consultancy portal's Consultant Organisations, per handholding milestone. ZED_CONSULTANT has one
    /// MsmeCertifications row per milestone (SP_MSME_ZERO_PAYMENT_DETAILS inserts milestone n with NcCount = n and the CO in
    /// CertificationBodyUserId); a row counts for its CO unless the CO rejected it (ReasonForRejection) or it was set aside
    /// (IdDisabled = 'Yes'). Completed: 16 (the CO completed it) or 100 (the unit accepted it); rejected: 99; in progress: the rest.
    /// 2026-12-21: per level too (Level), so a level-limited login counts its levels only; and the login's scope (<see cref="ScopeFilter"/>).
    /// </summary>
    public const string MilestoneSql =
        "SELECT /* consultant organisation milestone counts */ LTRIM(RTRIM(C.CertificationBodyUserId)) AS UserId, CAST(C.NcCount AS varchar(10)) AS Code, " +
        "LTRIM(RTRIM(C.Certification)) AS Level, " +
        "COUNT(*) AS Allotted, SUM(CASE WHEN C.CertificationStatus IN (16, 100) THEN 1 ELSE 0 END) AS Completed, " +
        "SUM(CASE WHEN C.CertificationStatus = 99 THEN 1 ELSE 0 END) AS Rejected " +
        "FROM dbo.MsmeCertifications C " +
        "WHERE ISNULL(C.CertificationBodyUserId, '') <> '' AND ISNULL(C.ReasonForRejection, '') = '' AND ISNULL(C.IdDisabled, '') <> 'Yes' AND C.NcCount >= 1 " +
        "AND (@AgencyId IS NULL OR C.CertificationBodyUserId = @AgencyId) " + ScopeFilter +
        "GROUP BY LTRIM(RTRIM(C.CertificationBodyUserId)), C.NcCount, LTRIM(RTRIM(C.Certification));";

    /// <summary>The handholding milestones every Consultant Organisation row shows (more when a unit has one past them).</summary>
    public const int Milestones = 3;

    /// <summary>A Consultant Organisation's counts per milestone: 1..3 always (zero when none), then any later one it has.</summary>
    public static IReadOnlyList<LevelCount> MilestonesOf(IReadOnlyList<Row> rows, string? userId)
    {
        var own = rows.Where(r => userId is not null && string.Equals(r.UserId?.Trim(), userId.Trim(), StringComparison.OrdinalIgnoreCase))
            .GroupBy(r => int.TryParse(r.Code, out var n) ? n : 0).Where(g => g.Key > 0)
            .ToDictionary(g => g.Key, g => (Allotted: g.Sum(r => r.Allotted), Completed: g.Sum(r => r.Completed), Rejected: g.Sum(r => r.Rejected)));
        return Enumerable.Range(1, Math.Max(Milestones, own.Keys.DefaultIfEmpty(0).Max())).Select(n =>
        {
            var t = own.GetValueOrDefault(n);
            return new LevelCount(n.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Milestone {n}", t.Allotted,
                Math.Max(0, t.Allotted - t.Completed - t.Rejected), t.Completed, t.Rejected);
        }).ToList();
    }

    /// <summary>The Consultant Organisations' milestone rows (all, or those inside <paramref name="scope"/>); null when they cannot be read (the list still loads).</summary>
    public static async Task<IReadOnlyList<Row>?> ConsultantOrganisationsAsync(ISqlExecutor db, ILogger log, CancellationToken ct, LoginScope? scope = null)
    {
        try
        {
            return (await db.QuerySqlAsync<Row>(MilestoneSql, Parameters(null, scope), ct))
                .Where(r => scope is null || string.IsNullOrWhiteSpace(r.Level) || scope.AllowsLevel(r.Level)).ToList();
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or System.Data.DataException)
        {
            log.LogWarning(ex, "Milestone-wise allotment counts of the consultant organisations not read");
            return null;
        }
    }

    /// <summary>
    /// Agencies' counts (all, or one agency's); null when they cannot be read (the list still loads, without them). 2026-12-21: a
    /// login's <paramref name="scope"/> counts only its cases (<see cref="ScopeFilter"/>) and levels.
    /// </summary>
    public static Task<Counts?> AgenciesAsync(ISqlExecutor db, string? agencyId, ILogger log, CancellationToken ct, LoginScope? scope = null) =>
        LoadAsync(db, AgencySql, agencyId, "agencies", log, ct, scope);

    /// <summary>Assessors' counts (all, or those of one agency); null when they cannot be read. With a login's scope, as <see cref="AgenciesAsync"/>.</summary>
    public static Task<Counts?> AssessorsAsync(ISqlExecutor db, string? agencyId, ILogger log, CancellationToken ct, LoginScope? scope = null) =>
        LoadAsync(db, AssessorSql, agencyId, "assessors", log, ct, scope);

    /// <param name="Scoped">1 when the units are limited (a sector or plant states): <see cref="ScopeFilter"/>.</param>
    /// <param name="StateCodes">The login's plant state codes (Msme.PStateId); with <paramref name="StateNames"/> (Msme.PStateName).</param>
    public sealed record Args(DbString AgencyId, int Scoped, int StatesLimited, int[] StateCodes, string[] StateNames, DbString Sector,
        int AgenciesLimited, string[] Agencies);

    /// <summary>
    /// 2026-11-22 (production: the Master Admin's Assessment Agencies and Assessors lists answered 500): a null DbString makes
    /// Dapper throw ("Member 'AgencyId' is an ICustomQueryParameter and cannot be null", not a DbException), so the whole-list
    /// call (no agency) always sends one, its value null.
    /// </summary>
    public static Args Parameters(string? agencyId, LoginScope? scope = null)
    {
        var id = new DbString { Value = string.IsNullOrWhiteSpace(agencyId) ? null : agencyId.Trim(), IsAnsi = true, Length = 50 };
        var s = scope ?? LoginScope.None;
        // As ScopedUnits: plant states by code (a code that is not a number matches no row) or by name.
        var codes = s.StateCodes.Select(c => int.TryParse(c, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray();
        return new Args(id,
            Scoped: s.OneSector is not null || s.StateCodes.Count > 0 ? 1 : 0,
            StatesLimited: s.StateCodes.Count > 0 ? 1 : 0,
            StateCodes: codes,
            StateNames: s.StateNames.ToArray(),
            Sector: new DbString { Value = s.OneSector, IsAnsi = true, Length = 20 },
            AgenciesLimited: s.Agencies.Count > 0 ? 1 : 0,
            Agencies: s.Agencies.Select(a => a.Trim()).ToArray());
    }

    private static async Task<Counts?> LoadAsync(ISqlExecutor db, string sql, string? agencyId, string what, ILogger log, CancellationToken ct, LoginScope? scope = null)
    {
        try
        {
            return new Counts(await db.QuerySqlAsync<Row>(sql, Parameters(agencyId, scope), ct), scope);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or System.Data.DataException)
        {
            // The counts are extra: whatever stops them, the list still loads.
            log.LogWarning(ex, "Level-wise allotment counts of the {What} not read", what);
            return null;
        }
    }
}
