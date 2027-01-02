using System.Data.Common;
using Microsoft.Data.SqlClient;
using Zed.Core.Content;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2027-01-02 (the user on rule 110: a warning before a unit with a running case is deactivated, and a way to bring a unit back).
/// The running cases are read on all three portals whichever portal the Dashboard Admin is on: a deactivation on main closes the
/// unit's login while its handholding goes on. The deactivated units are this portal's MsmeDeletedRecords (migration 0325).
/// </summary>
public sealed class DeactivatedUnits(ISqlExecutor db, IContentBlockStore texts, ILogger<DeactivatedUnits> log)
{
    /// <summary>The numbers of SP_MSME_DISABLE_PLANT's and SP_MSME_REVERT_DISABLED_PLANT's own messages (shown as they are).</summary>
    public static bool IsOwnMessage(SqlException ex) => ex.Number is 50325 or 50326 or 50327;

    // ------------------------------------------------------------------ the running cases

    /// <param name="Module">"Assessment", "Handholding" or "Surveillance".</param>
    /// <param name="Milestone">Handholding's milestone, else 0.</param>
    public sealed record RunningCase(string Module, string Level, int Milestone, string Status, DateTime? Since);

    /// <param name="NotChecked">The modules whose cases could not be read (the page says so rather than "nothing is running").</param>
    public sealed record Running(IReadOnlyList<RunningCase> Cases, IReadOnlyList<string> NotChecked);

    internal sealed class CaseRow
    {
        public string? Level { get; set; }
        public int? Status { get; set; }
        public int? NcCount { get; set; }
        public string? Flow { get; set; }
        public DateTime? Since { get; set; }
    }

    internal const string AssessmentSql =
        "SELECT P.Certification AS Level, P.CertificationStatus AS Status, P.NcCount, COALESCE(NULLIF(LTRIM(RTRIM(P.AssessmentFlow)), ''), ST.AssessmentFlow) AS Flow, " +
        "P.CertificationStatusDate AS Since FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications P " +
        "LEFT JOIN ZEDCS_V2_LIVE.dbo.SectionTypes ST ON ST.SectionType = P.Certification AND ST.IsCertificationLevel = 1 WHERE P.ZedId = @ZedId ORDER BY P.Id;";

    internal const string HandholdingSql =
        "SELECT Certification AS Level, CertificationStatus AS Status, NcCount, CAST(NULL AS varchar(20)) AS Flow, CertificationStatusDate AS Since " +
        "FROM ZED_CONSULTANT.dbo.MsmeCertifications WHERE ZedId = @ZedId ORDER BY NcCount, Id;";

    internal const string SurveillanceSql =
        "SELECT Certification AS Level, CertificationStatus AS Status, NcCount, AssessmentFlow AS Flow, CertificationStatusDate AS Since " +
        "FROM ZED_SURVEILLANCE.dbo.MsmeCertifications WHERE ZedId = @ZedId ORDER BY Id;";

    /// <summary>A certification or surveillance that goes on: paid or received, and neither certified / completed nor rejected.</summary>
    internal static bool AssessmentRuns(int? status, string flow) =>
        status is { } s and > 0 and not (16 or 99) && !(s == 6 && string.Equals(flow, LevelFlows.Desktop, StringComparison.OrdinalIgnoreCase));

    /// <summary>A handholding that goes on, by its latest milestone: until the last one is completed (16) or accepted (100), or it is rejected.</summary>
    internal static bool HandholdingRuns(int? status, int milestone, int lastMilestone) =>
        status is { } s and > 0 and not 99 && !(s is 16 or 100 && milestone >= lastMilestone);

    public async Task<Running> RunningAsync(string zedId, CancellationToken ct)
    {
        var cases = new List<RunningCase>();
        var notChecked = new List<string>();
        async Task<IReadOnlyList<CaseRow>> Read(PortalSystem system, string sql)
        {
            try
            {
                return await db.QuerySqlAsync<CaseRow>(sql, new { ZedId = zedId }, ct);
            }
            catch (DbException ex)
            {
                log.LogError(ex, "{Module} cases of {ZedId} not read before its deactivation", TatCatalog.ModuleOf(system), zedId);
                notChecked.Add(TatCatalog.ModuleOf(system));
                return [];
            }
        }

        var main = await Read(PortalSystem.Main, AssessmentSql);
        var names = main.Count == 0 ? null : await CaseStatusNames.LoadAsync(texts, ct);
        foreach (var r in main)
        {
            var level = r.Level?.Trim() ?? "";
            var flow = CaseFlows.Stored(r.Flow) ?? CaseFlowRows.LevelFallback(level);
            if (AssessmentRuns(r.Status, flow))
                cases.Add(new(TatCatalog.ModuleOf(PortalSystem.Main), LevelRegistry.NameOf(level), 0, names!.Name(r.Status!.Value, flow), r.Since));
        }

        var handholding = await Read(PortalSystem.Consultancy, HandholdingSql);
        if (handholding.Count > 0)
        {
            var last = await ExpenditureRates.MilestoneCountsAsync(db, log, ct);
            foreach (var g in handholding.Where(r => r.Level?.Trim() is { Length: > 0 }).GroupBy(r => r.Level!.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                // "GoldR1": the archived copy of an earlier handholding; only a level as it is now can run.
                if (!LevelRegistry.Handholding.Contains(g.Key, StringComparer.OrdinalIgnoreCase)) continue;
                var r = g.Last();
                var milestone = r.NcCount ?? 0;
                if (HandholdingRuns(r.Status, milestone, last.GetValueOrDefault(g.Key, Documents.DocumentLevels.Milestones)))
                    cases.Add(new(TatCatalog.ModuleOf(PortalSystem.Consultancy), LevelRegistry.NameOf(g.Key), milestone, NameOf(PortalSystem.Consultancy, r.Status!.Value), r.Since));
            }
        }

        foreach (var r in await Read(PortalSystem.Surveillance, SurveillanceSql))
        {
            var level = r.Level?.Trim() ?? "";
            if (AssessmentRuns(r.Status, CaseFlows.Stored(r.Flow) ?? CaseFlowRows.LevelFallback(level)))
                cases.Add(new(TatCatalog.ModuleOf(PortalSystem.Surveillance), LevelRegistry.NameOf(level), 0, NameOf(PortalSystem.Surveillance, r.Status!.Value), r.Since));
        }
        return new(cases, notChecked);
    }

    private static string NameOf(PortalSystem system, int status) =>
        TatCatalog.Find(system, status.ToString(System.Globalization.CultureInfo.InvariantCulture))?.Name ?? $"Status {status}";

    // ------------------------------------------------------------------ the deactivated units

    /// <param name="Complete">False: deactivated before the whole record was kept (migration 0325); newer case details are missing.</param>
    /// <param name="OtherUnits">Active units of the same Udyam registration and plant address.</param>
    public sealed record Unit(string ZedId, string? UnitName, string? State, string? Levels, string? Reason, string? DeactivatedBy, DateTime? DeactivatedOn,
        bool Complete, string? OtherUnits);

    public sealed record UnitPage(IReadOnlyList<Unit> Rows, int TotalCounts);

    internal sealed class UnitRow
    {
        public string? ZedId { get; set; }
        public string? UnitName { get; set; }
        public string? State { get; set; }
        public int? StateId { get; set; }
        public string? Activity { get; set; }
        public string? TwoDigitActivity { get; set; }
        public string? Levels { get; set; }
        public string? Reason { get; set; }
        public string? DeactivatedBy { get; set; }
        public DateTime? DeactivatedOn { get; set; }
        public bool Complete { get; set; }
    }

    /// <summary>The latest deactivation of every unit that is not active now and was not brought back, newest first.</summary>
    internal const string ListSql = """
        SELECT D.ZedId, D.PUnitName AS UnitName, D.PStateName AS State, D.PStateId AS StateId, D.Activity, D.TwoDigitActivity, C.Levels,
            D.DisableRemarks AS Reason, D.DisabledBy AS DeactivatedBy, D.DisabledOn AS DeactivatedOn,
            CAST(CASE WHEN D.DisableBatch IS NULL THEN 0 ELSE 1 END AS bit) AS Complete
        FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY ZedId ORDER BY DisabledOn DESC) AS RowNo__ FROM dbo.MsmeDeletedRecords
              WHERE ZedId IS NOT NULL AND ISNULL(RevertToLive, '') <> 'Yes') D
        LEFT JOIN (SELECT L.ZedId, L.DisableBatch, STRING_AGG(CAST(L.Certification AS varchar(max)), ', ') AS Levels
                   FROM (SELECT DISTINCT ZedId, DisableBatch, LTRIM(RTRIM(Certification)) AS Certification FROM dbo.MsmeCertificationsDeletedRecords WHERE Certification <> '') L
                   GROUP BY L.ZedId, L.DisableBatch) C ON C.ZedId = D.ZedId AND (C.DisableBatch = D.DisableBatch OR (C.DisableBatch IS NULL AND D.DisableBatch IS NULL))
        WHERE D.RowNo__ = 1 AND NOT EXISTS (SELECT 1 FROM dbo.Msme M WHERE M.ZedId = D.ZedId)
            AND (@Search IS NULL OR CHARINDEX(@Search, D.ZedId) > 0 OR CHARINDEX(@Search, D.PUnitName) > 0)
            AND (@ZedId IS NULL OR D.ZedId = @ZedId)
        ORDER BY D.DisabledOn DESC, D.ZedId DESC;
        """;

    /// <summary>The active units of the same Udyam registration and plant address as these deactivated ones (the units of one page only).</summary>
    internal const string OtherUnitsSql = """
        SELECT DISTINCT D.ZedId, M.ZedId AS Other
        FROM dbo.MsmeDeletedRecords D
        JOIN dbo.MsmeBasicInformationDeletedRecords B ON B.ZedId = D.ZedId AND B.UdyogAadharNo <> ''
        JOIN dbo.MsmeBasicInformation A ON A.UdyogAadharNo = B.UdyogAadharNo
        JOIN dbo.Msme M ON M.ZedId = A.ZedId AND M.PAddress = D.PAddress
        WHERE D.ZedId IN @Ids;
        """;

    internal sealed class OtherRow
    {
        public string? ZedId { get; set; }
        public string? Other { get; set; }
    }

    public async Task<UnitPage> ListAsync(HttpContext http, string? search, int pageNo, int pageSize, CancellationToken ct)
    {
        var rows = await ScopedAsync(http, await db.QuerySqlAsync<UnitRow>(ListSql, new { Search = search, ZedId = (string?)null }, ct), ct);
        var page = rows.Skip((pageNo - 1) * pageSize).Take(pageSize).ToList();
        var others = page.Count == 0 ? null : (await db.QuerySqlAsync<OtherRow>(OtherUnitsSql, new { Ids = page.Select(r => r.ZedId).ToArray() }, ct))
            .ToLookup(o => o.ZedId?.Trim() ?? "", o => o.Other?.Trim(), StringComparer.OrdinalIgnoreCase);
        return new(page.Select(r => Shown(r, string.Join(", ", others![r.ZedId!.Trim()].Order(StringComparer.Ordinal)))).ToList(), rows.Count);
    }

    /// <summary>One deactivated unit inside the login's scope, else null.</summary>
    public async Task<Unit?> FindAsync(HttpContext http, string zedId, CancellationToken ct) =>
        (await ScopedAsync(http, await db.QuerySqlAsync<UnitRow>(ListSql, new { Search = (string?)null, ZedId = zedId }, ct), ct)).Select(r => Shown(r, null)).FirstOrDefault();

    private static Unit Shown(UnitRow r, string? others) => new(r.ZedId!.Trim(), r.UnitName, r.State, r.Levels, r.Reason, r.DeactivatedBy, r.DeactivatedOn, r.Complete,
        string.IsNullOrEmpty(others) ? null : others);

    /// <summary>The login's sector and states (ScopeFilter reads the active units only, and these are not).</summary>
    private async Task<List<UnitRow>> ScopedAsync(HttpContext http, IReadOnlyList<UnitRow> rows, CancellationToken ct)
    {
        var scope = await http.LoginScopeAsync(ct);
        if (!scope.IsLimited || rows.Count == 0) return rows.ToList();
        var types = scope.OneSector is null ? new Dictionary<string, string>() : await UserSectorActivity.SectorTypesAsync(db, log, ct);
        return rows.Where(r => scope.AllowsSector(UserSectorActivity.UnitCategory(r.Activity, r.TwoDigitActivity, types))
            && (scope.AllowsState(r.State) || r.StateId is { } id && scope.AllowsState(id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            && (scope.Levels.Count == 0 || string.IsNullOrEmpty(r.Levels) || r.Levels.Split(',').Any(l => scope.AllowsLevel(l.Trim())))).ToList();
    }

    public Task BringBackAsync(string zedId, string userId, int roleId, string remarks, CancellationToken ct) =>
        db.ExecuteProcAsync("SP_MSME_REVERT_DISABLED_PLANT", new { ZedId = zedId, UserId = userId, RoleId = roleId.ToString(System.Globalization.CultureInfo.InvariantCulture), DisableRemarks = remarks }, ct);
}
