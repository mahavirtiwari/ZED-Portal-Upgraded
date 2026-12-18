using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.DataHealth;

/// <summary>
/// 2026-12-05 (after the Master Admin audit of 2026-12-04: an assessor without type or sector, a test agency holding real cases, test
/// POs "fsdvsdg" holding 2787 cases, "SAMPLE VIDEO" documents, an assessor named "MASTER ADMIN", an e-mail typo on two Operation
/// Managers, TAT days only for Bronze): Administration → Data health, the records that need attention, each check with its count,
/// its list (the page's side panel) and where it is fixed. Main portal, the Admin only (the Admin of all three portals works there).
/// The Admin also ticks a login or a PO as a test record here (<see cref="TestRecords"/>, migration 0140).
/// </summary>
[Route("api/staff/data-health")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class DataHealthController(ISqlExecutor db, PortalHost host, ILogger<DataHealthController> log) : StaffApiController
{
    public const string Assessors = "assessors";
    public const string Emails = "emails";
    public const string Tat = "tat";
    public const string TestData = "test-data";
    public const string Units = "units";
    public const string Pos = "pos";

    /// <summary>At most this many units are listed (the count is the whole number).</summary>
    public const int MaxUnits = 500;

    /// <summary>The logins the Admin creates and edits in User Management (MSME DFO, Master Admin, Ministry, Dashboard Admin).</summary>
    private static readonly HashSet<int> AdminMade = [6, 7, 8, 10, 11, 17];

    /// <summary>FixBy of a unit's own details: the unit corrects them in the ZED MSME app (no web entry of basic information).</summary>
    public const string MsmeApp = "@msme-app";

    public const string MigrationNeeded = "Please ask the administrator to apply database migration 0140.";

    /// <param name="Kind">login, subuser, po, level, unit, document, po-level.</param>
    /// <param name="Id">The record's key (login ID, PO id, level code, ZED ID, document id, "agency|level").</param>
    /// <param name="Sub">A second line: the level, the PO's agency, the unit's plant state.</param>
    /// <param name="Problem">What looks wrong (the page words it: DataHealthRules' codes, noType, noSector, noState, ...).</param>
    /// <param name="Value">The value in question (the e-mail, the PO number, the cases used).</param>
    /// <param name="Hint">What it probably should be (a domain, a name, the other logins, the statuses without days).</param>
    /// <param name="FixRoute">The Admin's screen where it is fixed; null when another login fixes it (<paramref name="FixBy"/>).</param>
    /// <param name="FixBy">The login that fixes it (the agency's Master Admin, the assessor's agency, a sub-user's owner).</param>
    /// <param name="IsTest">Ticked as a test record; null when the record cannot be ticked.</param>
    public sealed record Item(string Kind, string Id, string Name, string? Sub, string Problem, string? Value, string? Hint,
        string? FixRoute, string? FixBy, bool? IsTest, int? RoleId = null);

    /// <param name="Count">The records that need attention (ticked test records are listed but not counted).</param>
    /// <param name="Error">The check could not be read (a missing migration); its count is 0.</param>
    public sealed record Check(string Key, int Count, IReadOnlyList<Item> Items, bool More = false, bool Error = false);

    public sealed record Summary(IReadOnlyList<Check> Checks, int TestLogins, int TestPos, DateTime CheckedOn);

    // ------------------------------------------------------------------ SQL

    internal const string AssessorsSql = """
        SELECT LTRIM(RTRIM(U.UserId)) AS UserId, U.UserName, U.AssessorType, U.SectorActivity, LTRIM(RTRIM(U.CreatedBy)) AS CreatedBy,
               CAST(ISNULL(U.IsTestRecord, 0) AS bit) AS IsTestRecord
        FROM dbo.Users U
        WHERE U.RoleId = 3 AND ISNULL(U.IsActive, 0) = 1 AND NULLIF(LTRIM(U.UserId), '') IS NOT NULL
          AND (NULLIF(LTRIM(RTRIM(U.AssessorType)), '') IS NULL OR NULLIF(LTRIM(RTRIM(U.SectorActivity)), '') IS NULL)
          AND NOT EXISTS (SELECT 1 FROM dbo.Users A WHERE A.UserId = U.CreatedBy AND A.RoleId = 2 AND A.AgencyKind IN ('SchemeDesktop', 'SchemeOnsite'))
        ORDER BY U.UserName;
        """;

    /// <summary>Every staff login (not the MSMEs), active or not: the e-mail check reads the active ones, the test check all.</summary>
    internal const string LoginsSql = """
        SELECT LTRIM(RTRIM(UserId)) AS UserId, UserName, RoleId, Email, LTRIM(RTRIM(CreatedBy)) AS CreatedBy,
               CAST(ISNULL(IsActive, 0) AS bit) AS IsActive, CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord
        FROM dbo.Users
        WHERE RoleId IS NOT NULL AND RoleId <> 5 AND NULLIF(LTRIM(UserId), '') IS NOT NULL;
        """;

    internal const string SubUsersSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(OwnerUserId)) AS OwnerUserId, UserName, Email FROM dbo.V4SubUsers WHERE IsActive = 1;";

    internal const string PosSql = """
        SELECT CAST(P.Id AS varchar(20)) AS Id, LTRIM(RTRIM(P.PartyId)) AS PartyId, P.Level, P.PoNumber, P.Cases,
               CAST(ISNULL(P.IsTestRecord, 0) AS bit) AS IsTestRecord
        FROM dbo.PurchaseOrders P ORDER BY P.PartyId, P.Level, P.Id;
        """;

    internal const string DocumentsSql = "SELECT CAST(Id AS varchar(20)) AS Id, DocumentName FROM dbo.MyDocuments;";

    private const string UnitsWhere =
        " FROM dbo.Msme M WHERE NULLIF(LTRIM(RTRIM(M.ZedId)), '') IS NOT NULL" +
        " AND (NULLIF(LTRIM(RTRIM(M.PStateName)), '') IS NULL OR NULLIF(LTRIM(RTRIM(M.PDistrictName)), '') IS NULL)";

    internal const string UnitsCountSql = "SELECT COUNT(*) AS N" + UnitsWhere + ";";

    internal static readonly string UnitsSql =
        $"SELECT TOP ({MaxUnits}) LTRIM(RTRIM(M.ZedId)) AS ZedId, COALESCE(NULLIF(LTRIM(RTRIM(M.PUnitName)), ''), M.EnterpriseName) AS UnitName, " +
        "M.PStateName, M.PDistrictName" + UnitsWhere + " ORDER BY M.CreatedDate DESC, M.ZedId;";

    internal const string TestCountsSql =
        "SELECT (SELECT COUNT(*) FROM dbo.Users WHERE IsTestRecord = 1) AS Logins, (SELECT COUNT(*) FROM dbo.PurchaseOrders WHERE IsTestRecord = 1) AS Pos;";

    /// <summary>2026-12-13 (Admin audit): the same logins as the save (an Admin login showed a tick that could never be saved).</summary>
    internal const string UserTestSql = "SELECT CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord FROM dbo.Users WHERE UserId = @UserId AND RoleId NOT IN (1, 5);";
    internal const string PoTestSql = "SELECT CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord FROM dbo.PurchaseOrders WHERE Id = @Id;";

    /// <summary>The Admin's own logins (RoleId 1) are never test records; MSMEs are not on these lists.</summary>
    internal const string SetUserTestSql = "UPDATE dbo.Users SET IsTestRecord = @IsTest WHERE UserId = @UserId AND RoleId NOT IN (1, 5);";

    /// <summary>The surveillance copy of the same login (agencies sign in there too; its round robin reads main's value).</summary>
    internal const string SetSurveillanceUserTestSql = "UPDATE ZED_SURVEILLANCE.dbo.Users SET IsTestRecord = @IsTest WHERE UserId = @UserId AND RoleId NOT IN (1, 5);";

    internal const string SetPoTestSql =
        "UPDATE dbo.PurchaseOrders SET IsTestRecord = @IsTest, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    internal const string PoChangeSql =
        "INSERT INTO dbo.PurchaseOrderChanges (PurchaseOrderId, PartyId, Level, ChangeType, Reason, CasesBefore, CasesAfter, Details, ChangedBy, ChangedByName) " +
        "SELECT Id, PartyId, Level, 'Edited', NULL, Cases, Cases, @Details, @By, @ByName FROM dbo.PurchaseOrders WHERE Id = @Id;";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): the Consultancy portal's logins and POs (ZED_CONSULTANT, migration 0140: its PO counts
    /// and MIS already leave ticked ones out), ticked by the Admin from main by three-part names as the surveillance copy above.
    /// The Admin's own logins (RoleId 1) and MSMEs (5) stay excluded.
    /// </summary>
    public const string Consultancy = "consultancy";

    internal const string ConsultancyUserTestSql =
        "SELECT CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord FROM ZED_CONSULTANT.dbo.Users WHERE UserId = @UserId AND RoleId NOT IN (1, 5);";
    internal const string ConsultancyPoTestSql = "SELECT CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord FROM ZED_CONSULTANT.dbo.PurchaseOrders WHERE Id = @Id;";
    internal const string SetConsultancyUserTestSql = "UPDATE ZED_CONSULTANT.dbo.Users SET IsTestRecord = @IsTest WHERE UserId = @UserId AND RoleId NOT IN (1, 5);";
    internal const string SetConsultancyPoTestSql =
        "UPDATE ZED_CONSULTANT.dbo.PurchaseOrders SET IsTestRecord = @IsTest, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";
    internal const string ConsultancyPoChangeSql =
        "INSERT INTO ZED_CONSULTANT.dbo.PurchaseOrderChanges (PurchaseOrderId, PartyId, Level, ChangeType, Reason, CasesBefore, CasesAfter, Details, ChangedBy, ChangedByName) " +
        "SELECT Id, PartyId, Level, 'Edited', NULL, Cases, Cases, @Details, @By, @ByName FROM ZED_CONSULTANT.dbo.PurchaseOrders WHERE Id = @Id;";

    // ------------------------------------------------------------------ rows

    private sealed class AssessorRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public string? AssessorType { get; init; }
        public string? SectorActivity { get; init; }
        public string? CreatedBy { get; init; }
        public bool IsTestRecord { get; init; }
    }

    internal sealed class LoginRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public int? RoleId { get; init; }
        public string? Email { get; init; }
        public string? CreatedBy { get; init; }
        public bool IsActive { get; init; }
        public bool IsTestRecord { get; init; }
    }

    private sealed class SubUserRow
    {
        public string? UserId { get; init; }
        public string? OwnerUserId { get; init; }
        public string? UserName { get; init; }
        public string? Email { get; init; }
    }

    private sealed class PoRow
    {
        public string? Id { get; init; }
        public string? PartyId { get; init; }
        public string? Level { get; init; }
        public string? PoNumber { get; init; }
        public int Cases { get; init; }
        public bool IsTestRecord { get; init; }
    }

    private sealed class DocumentRow
    {
        public string? Id { get; init; }
        public string? DocumentName { get; init; }
    }

    private sealed class UnitRow
    {
        public string? ZedId { get; init; }
        public string? UnitName { get; init; }
        public string? PStateName { get; init; }
        public string? PDistrictName { get; init; }
    }

    private sealed class CountRow
    {
        public int N { get; init; }
    }

    private sealed class TestCountRow
    {
        public int Logins { get; init; }
        public int Pos { get; init; }
    }

    private sealed class FlagRow
    {
        public bool IsTestRecord { get; init; }
    }

    // ------------------------------------------------------------------ the page

    [HttpGet]
    public async Task<Summary> Get(CancellationToken ct)
    {
        var logins = await ReadAsync<LoginRow>(LoginsSql, "staff logins", ct);
        var byId = (logins ?? []).Where(l => l.UserId is not null).GroupBy(l => l.UserId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var checks = new List<Check>
        {
            await AssessorsAsync(ct),
            await EmailsAsync(logins, ct),
            await TatAsync(ct),
            await TestDataAsync(logins, byId, ct),
            await UnitsAsync(ct),
            await PosAsync(byId, ct),
        };
        var tests = (await ReadAsync<TestCountRow>(TestCountsSql, "test record counts", ct))?.FirstOrDefault();
        return new Summary(checks, tests?.Logins ?? 0, tests?.Pos ?? 0, DateTime.UtcNow);
    }

    private async Task<IReadOnlyList<T>?> ReadAsync<T>(string sql, string what, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<T>(sql, null, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Data health: {What} not read (is migration 0140 applied?)", what);
            return null;
        }
    }

    private static Check Failed(string key) => new(key, 0, [], Error: true);

    private static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Who fixes a login's record: an agency's Master Admin, an assessor's agency; the Admin's own (User Management) has a route.</summary>
    private static (string? Route, string? By) FixOf(LoginRow l) =>
        l.RoleId is { } r && AdminMade.Contains(r) ? ("/staff/user-management", null) : (null, T(l.CreatedBy));

    private async Task<Check> AssessorsAsync(CancellationToken ct)
    {
        var rows = await ReadAsync<AssessorRow>(AssessorsSql, "assessors without type or sector", ct);
        if (rows is null) return Failed(Assessors);
        var items = rows.Select(r =>
        {
            var noType = T(r.AssessorType) is null;
            var noSector = T(r.SectorActivity) is null;
            return new Item("login", r.UserId!, T(r.UserName) ?? r.UserId!, null, noType && noSector ? "noTypeNoSector" : noType ? "noType" : "noSector",
                null, null, null, T(r.CreatedBy), r.IsTestRecord, 3);
        }).ToList();
        return new(Assessors, items.Count(i => i.IsTest != true), items);
    }

    private async Task<Check> EmailsAsync(IReadOnlyList<LoginRow>? logins, CancellationToken ct)
    {
        if (logins is null) return Failed(Emails);
        var subs = await ReadAsync<SubUserRow>(SubUsersSql, "sub-users", ct) ?? [];
        var active = logins.Where(l => l.IsActive).ToList();
        var list = active.Select(l => new DataHealthRules.Login("U:" + l.UserId, l.UserName ?? "", l.Email))
            .Concat(subs.Where(s => s.UserId is not null).Select(s => new DataHealthRules.Login("S:" + s.UserId, s.UserName ?? "", s.Email))).ToList();
        var users = active.GroupBy(l => "U:" + l.UserId).ToDictionary(g => g.Key, g => g.First());
        var subUsers = subs.Where(s => s.UserId is not null).GroupBy(s => "S:" + s.UserId).ToDictionary(g => g.Key, g => g.First());
        string Bare(string key) => key[2..];
        var items = DataHealthRules.CheckEmails(list).Select(f =>
        {
            // The other logins of a duplicate, by their IDs.
            var hint = f.Problem == DataHealthRules.EmailDuplicate ? string.Join(", ", (f.Hint ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(Bare)) : f.Hint;
            if (users.TryGetValue(f.Key, out var u))
            {
                var (route, by) = FixOf(u);
                return new Item("login", u.UserId!, T(u.UserName) ?? u.UserId!, null, f.Problem, T(u.Email), hint, route, by, u.IsTestRecord, u.RoleId);
            }
            var s = subUsers[f.Key];
            return new Item("subuser", s.UserId!, T(s.UserName) ?? s.UserId!, null, f.Problem, T(s.Email), hint, null, T(s.OwnerUserId), null);
        }).ToList();
        return new(Emails, items.Count(i => i.IsTest != true), items);
    }

    /// <summary>
    /// The enabled levels with a timed status (not final) that has no days in Administration → TAT (main's assessment TAT). A desktop
    /// level is asked only for the statuses before or in the desktop track. 2026-12-18 (settings review): only the statuses of the level's
    /// flow, as the TAT page lists them (CaseStatusNames.CodesOf; no "4 Desktop NC" in a Desktop + Onsite flow).
    /// </summary>
    private async Task<Check> TatAsync(CancellationToken ct)
    {
        var rules = await TatStore.StatusDaysAsync(db, log, ct);
        var flows = await Zed.Portal.Features.CertLevels.LevelFlows.StoredAsync(db, log, ct);
        var items = new List<Item>();
        foreach (var level in LevelRegistry.All.Where(l => l.IsEnabled).OrderBy(l => l.OrderNo))
        {
            var desktop = LevelRegistry.IsDesktop(level.Code);
            var flow = Zed.Portal.Features.CertLevels.LevelFlows.FlowOf(flows.GetValueOrDefault(level.Code)?.AssessmentFlow,
                level.AssessmentMode);
            var codes = CaseStatusNames.CodesOf(flow).Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            var missing = TatCatalog.TimedStatuses(PortalSystem.Main)
                .Where(p => !desktop || p.Track is null || p.Track == TatCatalog.Desktop)
                .Where(p => !p.IsStatus || codes.Contains(p.Code))
                .Where(p => !rules.Any(r => string.Equals(r.Certification, level.Code, StringComparison.OrdinalIgnoreCase) && r.StatusCode == p.Code))
                .OrderBy(p => p.Order).ToList();
            if (missing.Count == 0) continue;
            items.Add(new Item("level", level.Code, level.Name, null, "tatMissing", missing.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                string.Join("; ", missing.Select(p => $"{p.Code} {p.Name}")), "/staff/settings/tat", null, null));
        }
        return new(Tat, items.Count, items);
    }

    private async Task<Check> TestDataAsync(IReadOnlyList<LoginRow>? logins, Dictionary<string, LoginRow> byId, CancellationToken ct)
    {
        if (logins is null) return Failed(TestData);
        var items = new List<Item>();
        foreach (var l in logins.Where(l => l.RoleId != 1))
        {
            var local = l.Email?.Split('@')[0];
            var why = DataHealthRules.TestReason(l.UserName, l.RoleId) ?? DataHealthRules.TestReason(l.UserId) ?? DataHealthRules.TestReason(local);
            if (why is null && !l.IsTestRecord) continue;
            if (why is null && !l.IsActive) continue;
            var (route, by) = FixOf(l);
            items.Add(new Item("login", l.UserId!, T(l.UserName) ?? l.UserId!, null, why ?? "ticked", T(l.UserName), null, route, by, l.IsTestRecord, l.RoleId));
        }
        foreach (var s in await ReadAsync<SubUserRow>(SubUsersSql, "sub-users", ct) ?? [])
            if ((DataHealthRules.TestReason(s.UserName) ?? DataHealthRules.TestReason(s.UserId)) is { } why)
                items.Add(new Item("subuser", s.UserId!, T(s.UserName) ?? s.UserId!, null, why, T(s.UserName), null, null, T(s.OwnerUserId), null));
        foreach (var p in await ReadAsync<PoRow>(PosSql, "purchase orders", ct) ?? [])
        {
            var why = DataHealthRules.TestReason(p.PoNumber);
            if (why is null && !p.IsTestRecord) continue;
            var party = p.PartyId is not null && byId.TryGetValue(p.PartyId, out var a) ? T(a.UserName) ?? p.PartyId : p.PartyId;
            items.Add(new Item("po", p.Id!, T(p.PoNumber) ?? p.Id!, $"{party} · {LevelRegistry.NameOf(p.Level?.Trim())} · {p.Cases}", why ?? "ticked",
                T(p.PoNumber), null, "/staff/expenditure", p.PartyId is not null && byId.TryGetValue(p.PartyId, out var ag) ? T(ag.CreatedBy) : null, p.IsTestRecord));
        }
        foreach (var d in await ReadAsync<DocumentRow>(DocumentsSql, "documents", ct) ?? [])
            if (DataHealthRules.TestReason(d.DocumentName) is { } why)
                items.Add(new Item("document", d.Id!, T(d.DocumentName) ?? d.Id!, null, why, T(d.DocumentName), null, "/staff/masters/documents", null, null));
        return new(TestData, items.Count(i => i.IsTest != true && i.Problem != "ticked"), items);
    }

    private async Task<Check> UnitsAsync(CancellationToken ct)
    {
        var count = (await ReadAsync<CountRow>(UnitsCountSql, "units without plant state or district", ct))?.FirstOrDefault();
        var rows = count is null ? null : await ReadAsync<UnitRow>(UnitsSql, "units without plant state or district", ct);
        if (count is null || rows is null) return Failed(Units);
        var items = rows.Where(r => r.ZedId is not null).Select(r =>
        {
            var noState = T(r.PStateName) is null;
            var noDistrict = T(r.PDistrictName) is null;
            return new Item("unit", r.ZedId!, T(r.UnitName) ?? r.ZedId!, T(r.PStateName) ?? T(r.PDistrictName),
                noState && noDistrict ? "noStateNoDistrict" : noState ? "noState" : "noDistrict", null, null, null, MsmeApp, null);
        }).ToList();
        return new(Units, count.N, items, More: count.N > items.Count);
    }

    private async Task<Check> PosAsync(Dictionary<string, LoginRow> byId, CancellationToken ct)
    {
        var stopped = (await PoLimits.StatusAsync(db, host, null, null, log, ct)).Where(s => s.Stopped).ToList();
        var items = stopped.OrderBy(s => s.PartyId).ThenBy(s => s.Level).Select(s =>
        {
            byId.TryGetValue(s.PartyId, out var a);
            return new Item("po-level", $"{s.PartyId}|{s.Level}", T(a?.UserName) ?? s.PartyId, LevelRegistry.NameOf(s.Level), "poUsedUp",
                $"{s.Committed}/{s.Cases}", null, "/staff/expenditure", T(a?.CreatedBy), a?.IsTestRecord, 2);
        }).ToList();
        return new(Pos, items.Count(i => i.IsTest != true), items);
    }

    // ------------------------------------------------------------------ the tick

    public sealed record TestRecordState(bool Found, bool IsTest);

    /// <param name="Portal">2026-12-13 (Admin audit follow-up): "consultancy" for a Consultancy login or PO; none (or "main") for main's.</param>
    public sealed record TestRecordRequest(string? Kind, string? Id, bool? IsTest, string? Portal = null);

    /// <summary>Whether a login (kind user) or a PO (kind po) is ticked as a test record (the edit screens' tick); main's or the Consultancy portal's.</summary>
    [HttpGet("test-record")]
    public async Task<ActionResult<TestRecordState>> GetTestRecord([FromQuery] string? kind, [FromQuery] string? id, [FromQuery] string? portal, CancellationToken ct)
    {
        var (sql, args, error) = Target(kind, id, portal);
        if (error is not null) return this.Problem400(error);
        try
        {
            var row = (await db.QuerySqlAsync<FlagRow>(sql!, args, ct)).FirstOrDefault();
            return new TestRecordState(row is not null, row?.IsTestRecord == true);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Test record of {Kind} {Id} not read (is migration 0140 applied?)", kind, id);
            return new TestRecordState(false, false);
        }
    }

    private static (string? Sql, object? Args, string? Error) Target(string? kind, string? id, string? portal)
    {
        var key = id?.Trim() ?? "";
        if (key.Length is 0 or > 50) return (null, null, "Please choose a login or a purchase order.");
        if (!IsMain(portal) && !IsConsultancy(portal)) return (null, null, "Test records are ticked for the main and Consultancy portals' logins and purchase orders.");
        var consultancy = IsConsultancy(portal);
        return kind switch
        {
            "user" => (consultancy ? ConsultancyUserTestSql : UserTestSql, new { UserId = key }, null),
            "po" when int.TryParse(key, out var poId) && poId > 0 => (consultancy ? ConsultancyPoTestSql : PoTestSql, new { Id = poId }, null),
            _ => (null, null, "Please choose a login or a purchase order."),
        };
    }

    private static bool IsMain(string? portal) => string.IsNullOrWhiteSpace(portal) || string.Equals(portal.Trim(), "main", StringComparison.OrdinalIgnoreCase);

    private static bool IsConsultancy(string? portal) => string.Equals(portal?.Trim(), Consultancy, StringComparison.OrdinalIgnoreCase);

    [HttpPut("test-record")]
    public async Task<ActionResult<MessageResponse>> SetTestRecord(TestRecordRequest req, CancellationToken ct)
    {
        var (_, _, error) = Target(req.Kind, req.Id, req.Portal);
        if (error is not null) return this.Problem400(error);
        if (req.IsTest is not { } isTest) return this.Problem400("Please say whether it is a test record.");
        var id = req.Id!.Trim();
        var consultancy = IsConsultancy(req.Portal);
        try
        {
            if (req.Kind == "user" && consultancy)
            {
                // 2026-12-13 (Admin audit follow-up): a Consultancy login (no copy elsewhere).
                if (await db.ExecuteSqlAsync(SetConsultancyUserTestSql, new { UserId = id, IsTest = isTest }, ct) == 0)
                    return this.Problem400("This login cannot be ticked as a test record (not found, or an Admin login).");
            }
            else if (req.Kind == "user")
            {
                if (await db.ExecuteSqlAsync(SetUserTestSql, new { UserId = id, IsTest = isTest }, ct) == 0)
                    return this.Problem400("This login cannot be ticked as a test record (not found, or an Admin login).");
                try
                {
                    await db.ExecuteSqlAsync(SetSurveillanceUserTestSql, new { UserId = id, IsTest = isTest }, ct);
                }
                catch (DbException ex)
                {
                    log.LogWarning(ex, "Test record of {UserId} not copied to the surveillance login (is migration 0140 applied there?)", id);
                }
            }
            else
            {
                var poId = int.Parse(id, System.Globalization.CultureInfo.InvariantCulture);
                // 2026-12-13 (Admin audit follow-up): the tick and its history line in one transaction (a failed history line said
                // "not saved" after the tick had been saved).
                var found = await db.InTransactionAsync(async tx =>
                {
                    if (await tx.ExecuteSqlAsync(consultancy ? SetConsultancyPoTestSql : SetPoTestSql, new { Id = poId, IsTest = isTest, By = ActorId }, ct) == 0)
                        return false;
                    await tx.ExecuteSqlAsync(consultancy ? ConsultancyPoChangeSql : PoChangeSql, new
                    {
                        Id = poId, By = ActorId, ByName = ActorName,
                        Details = isTest ? "Ticked as a test record (not counted)" : "Test record tick removed (counted again)",
                    }, ct);
                    return true;
                }, ct);
                if (!found) return this.Problem400("This purchase order was not found.");
            }
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Test record of {Kind} {Id} not saved (is migration 0140 applied?)", req.Kind, id);
            return this.Problem400("The tick could not be saved. " + MigrationNeeded);
        }
        log.LogInformation("{Kind} {Id} ({Portal}) {Change} as a test record by {Actor}", req.Kind, id, consultancy ? Consultancy : "main", isTest ? "ticked" : "unticked", ActorId);
        return new MessageResponse(isTest
            ? "Ticked as a test record: left out of the automatic allotment, the dashboards and the MIS counts."
            : "Test record tick removed: counted again.");
    }
}
