using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Expenditure;

/// <summary>
/// The cases of an agency's (organisation's) POs for one level, and what they are used by: <see cref="Used"/> = the cases
/// counted since the first PO's date (completed and rejected after assessment; milestones on Consultancy; surveillance
/// visits do not use PO cases), <see cref="InProgress"/> = the cases allotted to it and not finished yet (main: status 2 to 98
/// but 3, 6 and 16; Consultancy: a milestone paid and not counted yet). Allotment stops when both together reach the PO's cases.
/// A level without a PO has no limit (as before POs existed).
/// </summary>
public sealed record PoLevelStatus(string PartyId, string Level, int Cases, int Used, int InProgress, DateTime? FirstPo)
{
    public bool HasPo => FirstPo is not null;
    public int Committed => Used + InProgress;
    public int Left => Math.Max(0, Cases - Committed);
    public int Percent => Cases <= 0 ? 100 : (int)Math.Min(100, Math.Round(100.0 * Committed / Cases));
    public bool Stopped => HasPo && Committed >= Cases;
    /// <summary>NoPo, Open, Low (90% or more used: amber) or Stopped (red).</summary>
    public string State => !HasPo ? "NoPo" : Stopped ? "Stopped" : Percent >= 90 ? "Low" : "Open";
}

public static class PoLimits
{
    public sealed class TotalRow
    {
        public string? PartyId { get; init; }
        public string? Level { get; init; }
        public int Cases { get; init; }
        public DateTime? FirstPo { get; init; }
    }

    public sealed class CountRow
    {
        public string? PartyId { get; init; }
        public string? Level { get; init; }
        public int Cases { get; init; }
    }

    private const string Scope = " AND (@PartyId IS NULL OR {0} = @PartyId) AND (@Level IS NULL OR {1} = @Level)";

    internal const string TotalsSql =
        // 2026-12-05 (migration 0140): a PO ticked as a test record counts as if it were not there.
        "SELECT PartyId, Level, SUM(Cases) AS Cases, MIN(PoDate) AS FirstPo FROM dbo.PurchaseOrders WHERE ISNULL(IsTestRecord, 0) = 0" +
        " AND (@PartyId IS NULL OR PartyId = @PartyId) AND (@Level IS NULL OR Level = @Level) GROUP BY PartyId, Level;";

    private static string UsedSql(string rows) =>
        "SELECT X.PartyId, X.Level, COUNT(*) AS Cases FROM " + rows +
        " JOIN (SELECT PartyId, Level, MIN(PoDate) AS FirstPo FROM dbo.PurchaseOrders WHERE ISNULL(IsTestRecord, 0) = 0 GROUP BY PartyId, Level) P ON P.PartyId = X.PartyId AND P.Level = X.Level" +
        " WHERE X.CountedOn >= P.FirstPo AND X.Kind <> 'Surveillance'" + string.Format(CultureInfo.InvariantCulture, Scope, "X.PartyId", "X.Level") +
        " GROUP BY X.PartyId, X.Level;";

    internal static readonly string MainUsedSql = UsedSql(ExpenditureQueries.Cases(""));
    internal static readonly string ConsultancyUsedSql = UsedSql(ExpenditureQueries.Milestones);

    private static string InProgressSql(string status, string notCounted) =>
        "SELECT LTRIM(RTRIM(C.CertificationBodyUserId)) AS PartyId, C.Certification AS Level, COUNT(*) AS Cases FROM dbo.MsmeCertifications C " +
        $"WHERE {status}{notCounted} AND EXISTS (SELECT 1 FROM dbo.PurchaseOrders P WHERE P.PartyId = C.CertificationBodyUserId AND P.Level = C.Certification AND ISNULL(P.IsTestRecord, 0) = 0)" +
        string.Format(CultureInfo.InvariantCulture, Scope, "C.CertificationBodyUserId", "C.Certification") +
        " GROUP BY LTRIM(RTRIM(C.CertificationBodyUserId)), C.Certification;";

    /// <summary>
    /// Main: every allotted case not counted yet. 2026-11-21 (the owner): a case in desktop assessment (status 3) and a Silver /
    /// Gold case whose desktop is done and waits for the site visit (status 6 without a certificate) are in progress too; a
    /// completed case (16, or 6 with a certificate: ExpenditureData's rule) is counted, not in progress.
    /// </summary>
    internal static readonly string MainInProgressSql = InProgressSql(
        "C.CertificationStatus BETWEEN 2 AND 98 AND C.CertificationStatus <> 16 " +
        // 2026-11-27 (workflow review): a 6 is done only when certified (ExpenditureSweep.MainCertified); the phase PENDING of a case
        // waiting for its site / remote assessor counted it as done.
        "AND NOT " + ExpenditureSweep.MainCertified, " AND C.ExpCountedOn IS NULL");
    /// <summary>
    /// Consultancy: every milestone started (paid, 1..NcCount) and not counted yet. A milestone counts only when the next one
    /// is paid (the last: when the unit is certified), so a finished one waiting for that stays committed to the PO.
    /// </summary>
    internal static readonly string ConsultancyInProgressSql =
        "SELECT LTRIM(RTRIM(C.CertificationBodyUserId)) AS PartyId, C.Certification AS Level, SUM(" +
        string.Join(" + ", Enumerable.Range(1, Expenditure.MaxMilestones).Select(n =>
            $"CASE WHEN C.NcCount >= {n} AND C.ExpM{n}CountedOn IS NULL THEN 1 ELSE 0 END")) + ") AS Cases FROM dbo.MsmeCertifications C " +
        "WHERE C.NcCount >= 1 AND EXISTS (SELECT 1 FROM dbo.PurchaseOrders P WHERE P.PartyId = C.CertificationBodyUserId AND P.Level = C.Certification AND ISNULL(P.IsTestRecord, 0) = 0)" +
        string.Format(CultureInfo.InvariantCulture, Scope, "C.CertificationBodyUserId", "C.Certification") +
        " GROUP BY LTRIM(RTRIM(C.CertificationBodyUserId)), C.Certification;";

    /// <summary>The PO status of every party and level with a PO (filtered by party and level when given).</summary>
    public static async Task<List<PoLevelStatus>> StatusAsync(ISqlExecutor db, PortalHost host, string? partyId, string? level, ILogger log, CancellationToken ct) =>
        (await ReadStatusAsync(db, host, partyId, level, log, ct)).Rows;

    /// <summary>
    /// <see cref="StatusAsync"/> with whether the purchase orders could be read at all. 2026-12-13 (code review): a failed read is not
    /// "no purchase orders": while the Admin's rule is on, the allotment then says the POs could not be checked, not that a party has none.
    /// </summary>
    public static async Task<(List<PoLevelStatus> Rows, bool Failed)> ReadStatusAsync(ISqlExecutor db, PortalHost host, string? partyId, string? level,
        ILogger log, CancellationToken ct)
    {
        if (host.System == PortalSystem.Surveillance) return ([], false);
        await ExpenditureSweep.RunAsync(db, host, log, ct);
        var args = new { PartyId = partyId, Level = level };
        var consultancy = host.System == PortalSystem.Consultancy;
        try
        {
            var totals = await db.QuerySqlAsync<TotalRow>(TotalsSql, args, ct);
            if (totals.Count == 0) return ([], false);
            var used = await db.QuerySqlAsync<CountRow>(consultancy ? ConsultancyUsedSql : MainUsedSql, args, ct);
            var open = await db.QuerySqlAsync<CountRow>(consultancy ? ConsultancyInProgressSql : MainInProgressSql, args, ct);
            int Of(IEnumerable<CountRow> rows, TotalRow t) =>
                rows.Where(r => Expenditure.Same(r.PartyId, t.PartyId) && Expenditure.Same(r.Level, t.Level)).Sum(r => r.Cases);
            return (totals.Where(t => !string.IsNullOrWhiteSpace(t.PartyId) && !string.IsNullOrWhiteSpace(t.Level))
                .Select(t => new PoLevelStatus(t.PartyId!.Trim(), t.Level!.Trim(), t.Cases, Of(used, t), Of(open, t), t.FirstPo)).ToList(), false);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Purchase orders not read (is migration 0098 applied?)");
            return ([], true);
        }
    }

    /// <summary>
    /// 2026-12-11 (the user: "If there is no PO, no one can do any allotment", with an Admin switch): main's dbo.V4Settings row per
    /// portal; "false" = off (a level without a PO has no limit, as before); missing or anything else = on (no PO, no allotment).
    /// The automatic allotment on main reads the same row (FN_V4_AGENCY_PO_STOPPED, migration 0161).
    /// </summary>
    public static string RequiredKey(PortalSystem system) =>
        system == PortalSystem.Consultancy ? "Expenditure.PoRequired.Consultancy" : "Expenditure.PoRequired.Main";

    /// <summary>Whether a party needs a PO for the level before it is allotted (on when the setting cannot be read).</summary>
    public static async Task<bool> RequiredAsync(ISqlExecutor db, PortalHost host, ILogger log, CancellationToken ct)
    {
        if (host.System == PortalSystem.Surveillance) return false;
        return await ReadRequiredAsync(db, host.System == PortalSystem.Main ? ExpenditureCountRules.MainSql : ExpenditureCountRules.FromConsultancySql,
            host.System, log, ct);
    }

    /// <summary>The rule of <paramref name="portal"/>, read on main (the Admin's page).</summary>
    public static Task<bool> RequiredOnMainAsync(ISqlExecutor main, PortalSystem portal, ILogger log, CancellationToken ct) =>
        ReadRequiredAsync(main, ExpenditureCountRules.MainSql, portal, log, ct);

    private static async Task<bool> ReadRequiredAsync(ISqlExecutor db, string sql, PortalSystem portal, ILogger log, CancellationToken ct)
    {
        try
        {
            var value = (await db.QuerySqlAsync<string?>(sql, new { Key = RequiredKey(portal) }, ct)).FirstOrDefault();
            return !string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The purchase order rule was not read: a PO is required");
            return true;
        }
    }

    /// <summary>Why the party cannot be allotted the level: it has no PO for it (while <see cref="RequiredAsync"/>).</summary>
    public static string NoPoMessage(string partyName, string levelName) =>
        $"{partyName} has no purchase order for {levelName}, so it cannot be allotted. The master admin who created it adds the purchase order first.";

    /// <summary>2026-12-13: the purchase orders could not be read while the rule is on (not "no PO": try again).</summary>
    public const string NotCheckedMessage = "The purchase orders could not be checked just now, so this agency cannot be allotted yet. Please try again in a moment.";

    /// <summary>Why allotment of <paramref name="level"/> to the party has stopped.</summary>
    public static string StoppedMessage(PoLevelStatus s, string partyName, string levelName) =>
        $"Allotment to {partyName} for {levelName} has stopped: its purchase order is used up ({s.Committed} of {s.Cases} cases " +
        "completed or in progress). The master admin who created it can reopen the purchase order.";
}

/// <summary>
/// Purchase orders per agency (main) or consultant organisation (Consultancy) and level: on Agency Level Allocation and the
/// Consultant Organisations page. The master admin who created the agency (organisation) adds, edits and reopens them
/// (<see cref="ExpenditureParty.CanManage"/>); the Admin sees all. Every change is recorded in dbo.PurchaseOrderChanges.
/// 2026-11-18: the agency (organisation) reads its own POs, read-only, on its Expenditure page (GET only; the history and
/// every change stay the managers').
/// <para>
/// 2026-12-15 (the user approved the "Purchase orders" side panel: "Please go ahead"): several POs saved together
/// (<see cref="Bulk"/>), each with an optional PO copy (PDF, up to 5 MB) and remarks (migration 0168: PoFile, Remarks); a level
/// that already has a PO takes a new one only with a reason (kept as "NewPo", as Reopen with a new PO).
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
[Route("api/staff/expenditure/po")]
[StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.Agency)]
public sealed partial class PurchaseOrdersController(
    ISqlExecutor db, PortalHost host, IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger<PurchaseOrdersController> log) : StaffApiController
{
    public const int MaxCases = 1_000_000;
    public const int MaxReason = 1000;
    /// <summary>2026-12-15 (migration 0168): the remarks of a PO.</summary>
    public const int MaxRemarks = 500;
    /// <summary>2026-12-15: the POs saved together at most.</summary>
    public const int MaxBatch = 20;
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const string Folder = "Uploads/PurchaseOrders";

    public sealed class PoRow
    {
        public int Id { get; init; }
        public string? PartyId { get; init; }
        public string? Level { get; init; }
        public string? PoNumber { get; init; }
        public DateTime PoDate { get; init; }
        public int Cases { get; init; }
        public string? CreatedBy { get; init; }
        public DateTime? CreatedOn { get; init; }
        /// <summary>2026-12-05 (migration 0140): ticked by the Admin as a test record (not counted).</summary>
        public bool IsTestRecord { get; init; }
        /// <summary>2026-12-15 (migration 0168): the PO copy's path under the storage root; null = none.</summary>
        public string? PoFile { get; init; }
        public string? Remarks { get; init; }
    }

    public sealed class ChangeRow
    {
        public int Id { get; init; }
        public int PurchaseOrderId { get; init; }
        public string? Level { get; init; }
        public string? ChangeType { get; init; }
        public string? Reason { get; init; }
        public int? CasesBefore { get; init; }
        public int? CasesAfter { get; init; }
        public string? Details { get; init; }
        public string? ChangedBy { get; init; }
        public string? ChangedByName { get; init; }
        public DateTime? ChangedOn { get; init; }
    }

    private const string RowColumns =
        "Id, PartyId, Level, PoNumber, PoDate, Cases, CreatedBy, CreatedOn, CAST(ISNULL(IsTestRecord, 0) AS bit) AS IsTestRecord, PoFile, Remarks";
    internal const string ListSql = "SELECT " + RowColumns + " FROM dbo.PurchaseOrders WHERE PartyId = @PartyId ORDER BY PoDate, Id;";
    internal const string FindSql = "SELECT " + RowColumns + " FROM dbo.PurchaseOrders WHERE Id = @Id;";
    internal const string ChangesSql =
        "SELECT TOP (500) Id, PurchaseOrderId, Level, ChangeType, Reason, CasesBefore, CasesAfter, Details, ChangedBy, ChangedByName, ChangedOn " +
        "FROM dbo.PurchaseOrderChanges WHERE PartyId = @PartyId ORDER BY ChangedOn DESC, Id DESC;";

    private const string ChangeColumns = "(PurchaseOrderId, PartyId, Level, ChangeType, Reason, CasesBefore, CasesAfter, Details, ChangedBy, ChangedByName)";

    internal const string AddSql =
        "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.PurchaseOrders (PartyId, Level, PoNumber, PoDate, Cases, CreatedBy) " +
        "VALUES (@PartyId, @Level, @PoNumber, @PoDate, @Cases, @By); " +
        "INSERT INTO dbo.PurchaseOrderChanges " + ChangeColumns + " VALUES (SCOPE_IDENTITY(), @PartyId, @Level, @Type, @Reason, NULL, @Cases, @Details, @By, @ByName); COMMIT;";

    /// <summary>2026-12-15: inside one transaction of <see cref="Bulk"/> (no BEGIN TRAN of its own): a PO with its copy and remarks, and its change.</summary>
    internal const string BulkInsertSql =
        "INSERT INTO dbo.PurchaseOrders (PartyId, Level, PoNumber, PoDate, Cases, CreatedBy, PoFile, Remarks) " +
        "VALUES (@PartyId, @Level, @PoNumber, @PoDate, @Cases, @By, @PoFile, @Remarks); " +
        "INSERT INTO dbo.PurchaseOrderChanges " + ChangeColumns + " VALUES (SCOPE_IDENTITY(), @PartyId, @Level, @Type, @Reason, NULL, @Cases, @Details, @By, @ByName);";

    /// <summary>2026-12-15: @KeepRemarks = 1 leaves the remarks as they are (a request without them).</summary>
    internal const string EditSql =
        "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.PurchaseOrderChanges " + ChangeColumns +
        " SELECT Id, PartyId, Level, @Type, @Reason, Cases, @Cases, @Details, @By, @ByName FROM dbo.PurchaseOrders WHERE Id = @Id; " +
        "UPDATE dbo.PurchaseOrders SET PoNumber = @PoNumber, PoDate = @PoDate, Cases = @Cases, " +
        "Remarks = CASE WHEN @KeepRemarks = 1 THEN Remarks ELSE @Remarks END, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id; COMMIT;";

    /// <summary>2026-12-15: a new PO copy (the earlier file stays on disk, as every upload of the portal), kept in the history.</summary>
    internal const string FileSql =
        "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.PurchaseOrderChanges " + ChangeColumns +
        " SELECT Id, PartyId, Level, 'Edited', NULL, Cases, Cases, @Details, @By, @ByName FROM dbo.PurchaseOrders WHERE Id = @Id; " +
        "UPDATE dbo.PurchaseOrders SET PoFile = @PoFile, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id; COMMIT;";

    internal const string AmendSql =
        "SET XACT_ABORT ON; BEGIN TRAN; INSERT INTO dbo.PurchaseOrderChanges " + ChangeColumns +
        " SELECT Id, PartyId, Level, 'Amended', @Reason, Cases, Cases + @Extra, @Details, @By, @ByName FROM dbo.PurchaseOrders WHERE Id = @Id; " +
        "UPDATE dbo.PurchaseOrders SET Cases = Cases + @Extra, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id; COMMIT;";

    public sealed record LevelOption(string Code, string Name);

    /// <param name="IsTest">2026-12-05 (migration 0140): ticked as a test record by the Admin (Administration → Data health): not counted.</param>
    /// <param name="Remarks">2026-12-15 (migration 0168): the remarks of the PO.</param>
    /// <param name="HasFile">2026-12-15 (migration 0168): a PO copy was uploaded (GET po/{id}/file).</param>
    public sealed record Po(int Id, string PoNumber, string PoDate, int Cases, bool IsTest = false, string? Remarks = null, bool HasFile = false);

    public sealed record LevelView(string Level, string Name, int Cases, int Used, int InProgress, int Left, int Percent, string State, IReadOnlyList<Po> Pos);

    /// <param name="Tax">The agency's one-time GSTIN and PAN (read-only).</param>
    /// <param name="PoRequired">2026-12-15: the Admin's "no PO, no allotment" rule of this portal (a level without a PO is not allotted).</param>
    public sealed record PoView(string PartyId, string PartyName, bool CanEdit, IReadOnlyList<LevelView> Levels, IReadOnlyList<LevelOption> LevelOptions,
        ExpenditureTax.View? Tax = null, bool PoRequired = false);

    public sealed record Change(int Id, string Level, string LevelName, string Type, string? Reason, int? CasesBefore, int? CasesAfter, string? Details,
        string? By, DateTime? On);

    [HttpGet]
    public async Task<ActionResult<PoView>> Get(string? partyId, CancellationToken ct)
    {
        if (await PartyAsync(partyId, ct) is not { } party) return NotFound();
        return await ViewAsync(party, ct);
    }

    [HttpGet("history")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<IReadOnlyList<Change>>> History(string? partyId, CancellationToken ct)
    {
        if (await PartyAsync(partyId, ct) is not { } party) return NotFound();
        try
        {
            var scope = await HttpContext.LoginScopeAsync(ct);
            return (await db.QuerySqlAsync<ChangeRow>(ChangesSql, new { PartyId = party.Id }, ct)).Where(c => scope.AllowsLevel(c.Level))
                .Select(c => new Change(c.Id, c.Level ?? "", LevelRegistry.NameOf(c.Level), c.ChangeType ?? "", c.Reason, c.CasesBefore, c.CasesAfter,
                    c.Details, c.ChangedByName ?? c.ChangedBy, c.ChangedOn)).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Purchase order history not read");
            return Array.Empty<Change>();
        }
    }

    public sealed record PoInput(string? PartyId, string? Level, string? PoNumber, string? PoDate, int? Cases);

    [HttpPost]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Add(PoInput req, CancellationToken ct)
    {
        if (await ManagedAsync(req.PartyId, ct) is not { } party) return Forbidden();
        var level = Level(req.Level);
        if (level is null) return this.Problem400("Please choose a level.");
        if (await LevelRefusedAsync(level, ct) is { } refused) return refused;
        if (Check(req.PoNumber, req.PoDate, req.Cases, out var number, out var date, out var cases) is { } p) return this.Problem400(p);
        if ((await PosAsync(party.Id, ct)).Any(o => Expenditure.Same(o.Level, level)))
            return this.Problem400($"{LevelRegistry.NameOf(level)} already has a purchase order: use Edit, or Reopen when it is used up.");
        await db.ExecuteSqlAsync(AddSql, new
        {
            PartyId = party.Id, Level = level, PoNumber = number, PoDate = date, Cases = cases, Type = "Added", Reason = (string?)null,
            Details = Details(number, date), By = ActorId, ByName = ActorName,
        }, ct);
        log.LogInformation("{Actor} added PO {Po} ({Cases} cases) for {Party} {Level}", ActorId, number, cases, party.Id, level);
        return new MessageResponse("Purchase order added.");
    }

    /// <param name="Remarks">2026-12-15: null keeps the remarks; empty clears them.</param>
    public sealed record EditInput(string? PoNumber, string? PoDate, int? Cases, string? Reason, string? Remarks = null);

    [HttpPut("{id:int}")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Edit(int id, EditInput req, CancellationToken ct)
    {
        var po = (await db.QuerySqlAsync<PoRow>(FindSql, new { Id = id }, ct)).FirstOrDefault();
        if (po is null) return NotFound();
        if (await ManagedAsync(po.PartyId, ct) is null) return Forbidden();
        if (await LevelRefusedAsync(po.Level, ct) is { } refused) return refused;
        if (Check(req.PoNumber, req.PoDate, req.Cases, out var number, out var date, out var cases) is { } p) return this.Problem400(p);
        if (Text(req.Reason, MaxReason, required: false) is not { } reason) return this.Problem400($"The reason can be up to {MaxReason} characters.");
        if (Text(req.Remarks, MaxRemarks, required: false) is not { } remarks) return this.Problem400(RemarksTooLong);
        await db.ExecuteSqlAsync(EditSql, new
        {
            Id = id, PoNumber = number, PoDate = date, Cases = cases, Type = "Edited", Reason = reason.Length == 0 ? null : reason,
            Details = "Was " + Details(po.PoNumber ?? "", po.PoDate), By = ActorId, ByName = ActorName,
            KeepRemarks = req.Remarks is null ? 1 : 0, Remarks = remarks.Length == 0 ? null : remarks,
        }, ct);
        log.LogInformation("{Actor} edited PO {Id}: {Before} → {After} cases", ActorId, id, po.Cases, cases);
        return new MessageResponse("Purchase order saved.");
    }

    /// <param name="ExtraCases">An amendment: cases added to the level's latest PO.</param>
    /// <param name="PoNumber">Or a new PO (with <paramref name="PoDate"/> and <paramref name="Cases"/>).</param>
    public sealed record ReopenInput(string? PartyId, string? Level, string? Reason, int? ExtraCases, string? PoNumber, string? PoDate, int? Cases);

    /// <summary>Reopen (the master admin): a reason and either extra cases (a PO amendment) or a new PO; kept in the history.</summary>
    [HttpPost("reopen")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    public async Task<ActionResult<MessageResponse>> Reopen(ReopenInput req, CancellationToken ct)
    {
        if (await ManagedAsync(req.PartyId, ct) is not { } party) return Forbidden();
        var level = Level(req.Level);
        if (level is null) return this.Problem400("Please choose a level.");
        if (await LevelRefusedAsync(level, ct) is { } refused) return refused;
        if (Text(req.Reason, MaxReason, required: true) is not { Length: > 0 } reason) return this.Problem400("Please enter the reason for reopening.");
        var latest = (await PosAsync(party.Id, ct)).Where(o => Expenditure.Same(o.Level, level)).OrderBy(o => o.PoDate).ThenBy(o => o.Id).LastOrDefault();
        if (latest is null) return this.Problem400($"{LevelRegistry.NameOf(level)} has no purchase order to reopen: use + Add PO.");
        var newPo = !string.IsNullOrWhiteSpace(req.PoNumber);
        if (newPo == req.ExtraCases is not null) return this.Problem400("Please enter either the extra cases or a new purchase order.");
        if (newPo)
        {
            if (Check(req.PoNumber, req.PoDate, req.Cases, out var number, out var date, out var cases) is { } p) return this.Problem400(p);
            await db.ExecuteSqlAsync(AddSql, new
            {
                PartyId = party.Id, Level = level, PoNumber = number, PoDate = date, Cases = cases, Type = "NewPo", Reason = reason,
                Details = Details(number, date), By = ActorId, ByName = ActorName,
            }, ct);
            log.LogInformation("{Actor} reopened {Party} {Level} with new PO {Po} ({Cases} cases)", ActorId, party.Id, level, number, cases);
            return new MessageResponse("Reopened with the new purchase order.");
        }
        if (req.ExtraCases is not (>= 1 and <= MaxCases) || latest.Cases + req.ExtraCases > MaxCases)
            return this.Problem400($"Please enter the extra cases (1 to {MaxCases:N0}).");
        await db.ExecuteSqlAsync(AmendSql, new
        {
            Id = latest.Id, Extra = req.ExtraCases, Reason = reason, Details = "Amendment of " + Details(latest.PoNumber ?? "", latest.PoDate),
            By = ActorId, ByName = ActorName,
        }, ct);
        log.LogInformation("{Actor} reopened {Party} {Level}: PO {Id} +{Extra} cases", ActorId, party.Id, level, latest.Id, req.ExtraCases);
        return new MessageResponse($"Reopened: {req.ExtraCases} cases added to {latest.PoNumber}.");
    }

    // ------------------------------------------------------------------ 2026-12-15: several POs together, the PO copy

    /// <summary>One PO of <see cref="BulkForm"/> (multipart: items[0].level, items[0].file, ...).</summary>
    public sealed class BulkItem
    {
        public string? Level { get; set; }
        public string? PoNumber { get; set; }
        public string? PoDate { get; set; }
        /// <summary>Text, read by the server (a wrong number is that card's error, not a 400 of the whole form).</summary>
        public string? Cases { get; set; }
        public string? Remarks { get; set; }
        /// <summary>Required when the level already has a PO (or an earlier PO of the batch is for it).</summary>
        public string? Reason { get; set; }
        public IFormFile? File { get; set; }
    }

    public sealed class BulkForm
    {
        public string? PartyId { get; set; }
        public List<BulkItem> Items { get; set; } = [];
    }

    /// <summary>A problem of one PO of the batch: its index and field (level, poNumber, poDate, cases, remarks, reason, file).</summary>
    public sealed record ItemError(int Index, string Field, string Message);

    public const string BulkProblem = "Please correct the purchase orders marked below.";
    public const string RemarksTooLong = "The remarks can be up to 500 characters.";

    private static readonly MasterUploads.FileType[] PdfOnly =
        [new(".pdf", ["application/pdf"], h => h.Length >= 5 && h[0] == '%' && h[1] == 'P' && h[2] == 'D' && h[3] == 'F' && h[4] == '-')];

    private sealed record Valid(string Level, string Number, DateTime Date, int Cases, string? Remarks, string? Reason, bool NewPo, IFormFile? File);

    /// <summary>
    /// 2026-12-15 (the approved side panel): the purchase orders of one save, each checked first (the PO number unused in the batch
    /// and by this agency, the date not in the future, a PDF copy of at most 5 MB, remarks of at most 500 characters, a reason
    /// for a level that already has a PO); every problem is answered at once (400 with "errors": index, field, message). Then the
    /// copies are stored and the POs written in one transaction, each with its change ("Added", or "NewPo" with the reason).
    /// </summary>
    [HttpPost("bulk")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    [RequestSizeLimit(MaxBatch * MaxFileBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBatch * MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<MessageResponse>> Bulk([FromForm] BulkForm form, CancellationToken ct)
    {
        if (await ManagedAsync(form.PartyId, ct) is not { } party) return Forbidden();
        var items = form.Items ?? [];
        if (items.Count == 0) return this.Problem400("Please add at least one purchase order.");
        if (items.Count > MaxBatch) return this.Problem400($"Please save up to {MaxBatch} purchase orders at a time.");

        foreach (var level in items.Select(i => Level(i.Level)).OfType<string>().Distinct())
            if (await LevelRefusedAsync(level, ct) is { } refused) return refused;

        await using var gate = await db.LockAsync("po:" + party.Id, ct);
        var existing = await PosAsync(party.Id, ct);
        var (valid, errors) = await ValidateAsync(items, existing, ct);
        if (errors.Count > 0)
        {
            var problem = new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = errors.Count == 1 ? errors[0].Message : BulkProblem };
            problem.Extensions["errors"] = errors;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
        }

        var root = ExpenditureInvoices.StorageRoot(env, portal.Value);
        var files = new List<string?>();
        try
        {
            foreach (var v in valid) files.Add(v.File is null ? null : await SaveFileAsync(v.File, root, party.Id, ct));
            await db.InTransactionAsync(async tx =>
            {
                for (var i = 0; i < valid.Count; i++)
                {
                    var v = valid[i];
                    await tx.ExecuteSqlAsync(BulkInsertSql, new
                    {
                        PartyId = party.Id, Level = v.Level, PoNumber = v.Number, PoDate = v.Date, Cases = v.Cases, PoFile = files[i], Remarks = v.Remarks,
                        Type = v.NewPo ? "NewPo" : "Added", Reason = v.Reason, Details = Details(v.Number, v.Date), By = ActorId, ByName = ActorName,
                    }, ct);
                }
            }, ct);
        }
        catch
        {
            DiscardFiles(root, files);
            throw;
        }
        log.LogInformation("{Actor} added {Count} POs for {Party}: {Numbers}", ActorId, valid.Count, party.Id, string.Join(", ", valid.Select(v => v.Number)));
        return new MessageResponse(valid.Count == 1 ? "Purchase order saved." : $"{valid.Count} purchase orders saved.");
    }

    private async Task<(List<Valid> Valid, List<ItemError> Errors)> ValidateAsync(List<BulkItem> items, List<PoRow> existing, CancellationToken ct)
    {
        var valid = new List<Valid>();
        var errors = new List<ItemError>();
        var word = host.System == PortalSystem.Consultancy ? "organisation" : "agency";
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var levelsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i] ?? new BulkItem();
            var before = errors.Count;
            void Bad(string field, string message) => errors.Add(new ItemError(i, field, message));

            var level = Level(it.Level);
            if (level is null) Bad("level", "Please choose a level.");
            var number = it.PoNumber?.Trim() ?? "";
            if (NumberProblem(number) is { } np) Bad("poNumber", np);
            else if (existing.FirstOrDefault(o => string.Equals(o.PoNumber?.Trim(), number, StringComparison.OrdinalIgnoreCase)) is { } used)
                Bad("poNumber", $"Already used for this {word} ({LevelRegistry.NameOf(used.Level)}, {used.PoDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}).");
            else if (numbers.TryGetValue(number, out var first)) Bad("poNumber", $"The same PO number is on purchase order {first + 1} of this save.");
            else numbers[number] = i;
            DateTime? date = null;
            if (DateProblem(it.PoDate, out var d) is { } dp) Bad("poDate", dp);
            else if (d > Expenditure.Today) Bad("poDate", "The PO date cannot be in the future.");
            else date = d;
            int? cases = int.TryParse(it.Cases?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? c : null;
            if (CasesProblem(cases) is { } cp) Bad("cases", cp);
            var remarks = Text(it.Remarks, MaxRemarks, required: false);
            if (remarks is null) Bad("remarks", RemarksTooLong);
            var newPo = level is not null && (existing.Any(o => Expenditure.Same(o.Level, level)) || levelsSeen.Contains(level));
            if (level is not null) levelsSeen.Add(level);
            var reason = Text(it.Reason, MaxReason, required: newPo);
            if (reason is null)
                Bad("reason", newPo ? $"{LevelRegistry.NameOf(level)} already has a purchase order: please enter the reason for the new one."
                    : $"The reason can be up to {MaxReason} characters.");
            if (it.File is { Length: > 0 } file)
            {
                var (_, fileError) = await MasterUploads.CheckAsync(file, PdfOnly, MaxFileBytes, ct);
                if (fileError is null && !await ExpenditureInvoices.PdfCompleteAsync(file, ct)) fileError = "The PO copy is not a complete PDF. Please upload it again.";
                if (fileError is not null) Bad("file", fileError.StartsWith("The PO copy", StringComparison.Ordinal) ? fileError
                    : $"The PO copy (PDF, up to 5 MB): {char.ToLowerInvariant(fileError[0])}{fileError[1..]}");
            }
            if (errors.Count == before)
                valid.Add(new Valid(level!, number, date!.Value, cases!.Value, remarks is { Length: > 0 } ? remarks : null,
                    reason is { Length: > 0 } ? reason : null, newPo, it.File is { Length: > 0 } ? it.File : null));
        }
        return (valid, errors);
    }

    /// <summary>2026-12-15: the PO copy, for whoever may read the agency's (organisation's) POs.</summary>
    [HttpGet("{id:int}/file")]
    public async Task<IActionResult> DownloadFile(int id, CancellationToken ct)
    {
        var po = (await db.QuerySqlAsync<PoRow>(FindSql, new { Id = id }, ct)).FirstOrDefault();
        if (po is null || await PartyAsync(po.PartyId, ct) is null || !(await HttpContext.LoginScopeAsync(ct)).AllowsLevel(po.Level)) return NotFound();
        if (Resolve(ExpenditureInvoices.StorageRoot(env, portal.Value), po.PoFile) is not { } full) return NotFound();
        var name = "PO-" + new string((po.PoNumber ?? id.ToString(CultureInfo.InvariantCulture)).Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray()) + ".pdf";
        return PhysicalFile(full, "application/pdf", name, enableRangeProcessing: true);
    }

    /// <summary>2026-12-15: a new PO copy for a PO on record (the manager; Edit in the side panel).</summary>
    [HttpPost("{id:int}/file")]
    [StaffRoles(UserRole.Admin, UserRole.MasterAdmin)]
    [RequestSizeLimit(MaxFileBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxFileBytes + 64 * 1024)]
    public async Task<ActionResult<MessageResponse>> ReplaceFile(int id, IFormFile? file, CancellationToken ct)
    {
        var po = (await db.QuerySqlAsync<PoRow>(FindSql, new { Id = id }, ct)).FirstOrDefault();
        if (po is null) return NotFound();
        if (await ManagedAsync(po.PartyId, ct) is null) return Forbidden();
        if (await LevelRefusedAsync(po.Level, ct) is { } refused) return refused;
        if (file is null || file.Length == 0) return this.Problem400("Please choose the PO copy (PDF, up to 5 MB).");
        var (_, error) = await MasterUploads.CheckAsync(file, PdfOnly, MaxFileBytes, ct);
        if (error is not null) return this.Problem400($"The PO copy (PDF, up to 5 MB): {char.ToLowerInvariant(error[0])}{error[1..]}");
        if (!await ExpenditureInvoices.PdfCompleteAsync(file, ct)) return this.Problem400("The PO copy is not a complete PDF. Please upload it again.");
        var root = ExpenditureInvoices.StorageRoot(env, portal.Value);
        var path = await SaveFileAsync(file, root, po.PartyId!.Trim(), ct);
        try
        {
            await db.ExecuteSqlAsync(FileSql, new { Id = id, PoFile = path, Details = "PO copy uploaded for " + Details(po.PoNumber ?? "", po.PoDate), By = ActorId, ByName = ActorName }, ct);
        }
        catch
        {
            DiscardFiles(root, [path]);
            throw;
        }
        log.LogInformation("{Actor} uploaded the PO copy of PO {Id}", ActorId, id);
        return new MessageResponse("PO copy saved.");
    }

    /// <summary>Saves the PO copy as Uploads/PurchaseOrders/{party}/PO_{time}_{random}.pdf; returns that relative path.</summary>
    internal static async Task<string> SaveFileAsync(IFormFile file, string root, string partyId, CancellationToken ct)
    {
        var party = new string(partyId.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (party.Length == 0) throw new InvalidOperationException("No party folder.");
        var folder = $"{Folder}/{party}";
        var name = $"PO_{DateTime.Now:yyyyMMddHHmmss}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}.pdf";
        await MasterUploads.SaveAsync(file, root, folder, name, ct);
        return $"{folder}/{name}";
    }

    /// <summary>The stored PO copy, only inside the PO folder of the storage root; null otherwise.</summary>
    internal static string? Resolve(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        var baseDir = Path.GetFullPath(Path.Combine(root, Folder.Replace('/', Path.DirectorySeparatorChar))) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full) ? full : null;
    }

    private static void DiscardFiles(string root, IEnumerable<string?> relatives)
    {
        foreach (var r in relatives)
        {
            if (Resolve(root, r) is not { } full) continue;
            try { System.IO.File.Delete(full); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>2026-12-15: "consultant organisation" on Consultancy (it said "this agency" there too).</summary>
    private ObjectResult Forbidden() =>
        this.Problem(title: $"Only the master admin who created this {ExpenditureInvoiceMails.PartyWord(host)} can change its purchase orders.", statusCode: 403);

    /// <summary>
    /// 2026-12-24 (Consultancy Master Admin audit: a login limited to Gold added a ZED-X purchase order): a login limited to some
    /// levels (<see cref="LoginScope.AllowsLevel"/>) changes the purchase orders of those levels only. Null when the level is its own.
    /// </summary>
    private async Task<ObjectResult?> LevelRefusedAsync(string? level, CancellationToken ct) =>
        (await HttpContext.LoginScopeAsync(ct)).AllowsLevel(level) ? null
            : this.Problem(title: LevelNotCovered(level), statusCode: StatusCodes.Status403Forbidden);

    internal static string LevelNotCovered(string? level) => $"Your login does not cover {LevelRegistry.NameOf(level)}.";

    private async Task<ExpenditureParty?> PartyAsync(string? partyId, CancellationToken ct) => await ExpenditureParties.FindAsync(db, CurrentUser, await LoginUserScope.ForAsync(HttpContext, ct), partyId, ct);

    private async Task<ExpenditureParty?> ManagedAsync(string? partyId, CancellationToken ct) =>
        await PartyAsync(partyId, ct) is { CanManage: true } p ? p : null;

    private async Task<List<PoRow>> PosAsync(string partyId, CancellationToken ct) =>
        [.. await db.QuerySqlAsync<PoRow>(ListSql, new { PartyId = partyId }, ct)];

    /// <summary>The levels of this portal's POs: every certification level (main), the handholding levels (Consultancy).</summary>
    private IEnumerable<string> Levels => host.System == PortalSystem.Consultancy ? LevelRegistry.Handholding : LevelRegistry.All.Select(l => l.Code);

    private string? Level(string? code) => Levels.FirstOrDefault(l => Expenditure.Same(l, code?.Replace("-", "")));

    private async Task<PoView> ViewAsync(ExpenditureParty party, CancellationToken ct)
    {
        List<PoRow> pos;
        try { pos = await PosAsync(party.Id, ct); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Purchase orders not read (is migration 0098 applied?)");
            pos = [];
        }
        var status = await PoLimits.StatusAsync(db, host, party.Id, null, log, ct);
        // 2026-12-24: a login limited to some levels sees (and is offered) those only.
        var scope = await HttpContext.LoginScopeAsync(ct);
        var covered = Levels.Where(scope.AllowsLevel).ToList();
        var levels = covered.Where(l => pos.Any(p => Expenditure.Same(p.Level, l))).Select(l =>
        {
            var s = status.FirstOrDefault(x => Expenditure.Same(x.Level, l)) ?? new PoLevelStatus(party.Id, l, 0, 0, 0, null);
            var mine = pos.Where(p => Expenditure.Same(p.Level, l))
                .Select(p => new Po(p.Id, p.PoNumber ?? "", Day(p.PoDate), p.Cases, p.IsTestRecord, p.Remarks, !string.IsNullOrWhiteSpace(p.PoFile))).ToList();
            return new LevelView(l, LevelRegistry.NameOf(l), s.Cases, s.Used, s.InProgress, s.Left, s.Percent, s.State, mine);
        }).ToList();
        return new PoView(party.Id, party.Name, party.CanManage, levels, covered.Select(l => new LevelOption(l, LevelRegistry.NameOf(l))).ToList(),
            await ExpenditureTax.ViewAsync(db, party.Id, log, ct), await PoLimits.RequiredAsync(db, host, log, ct));
    }

    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Details(string number, DateTime date) => $"{number} of {date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 /\-_.()&:#]{0,99}$")]
    private static partial Regex PoNumberPattern();

    internal static string? Check(string? poNumber, string? poDate, int? cases, out string number, out DateTime date, out int count)
    {
        number = poNumber?.Trim() ?? "";
        date = default;
        count = 0;
        if (NumberProblem(number) is { } np) return np;
        if (DateProblem(poDate, out date) is { } dp) return dp;
        if (CasesProblem(cases) is { } cp) return cp;
        count = cases!.Value;
        return null;
    }

    internal static string? NumberProblem(string number) =>
        PoNumberPattern().IsMatch(number) ? null : "Please enter the PO number (letters, digits and / - _ . only, up to 100 characters).";

    internal static string? DateProblem(string? poDate, out DateTime date)
    {
        date = default;
        if (Expenditure.Day(poDate) is not { } d || d.Year < 2000 || d > Expenditure.Today.AddYears(1)) return "Please enter the PO date.";
        date = d;
        return null;
    }

    internal static string? CasesProblem(int? cases) => cases is >= 1 and <= MaxCases ? null : $"Please enter the cases in the PO (1 to {MaxCases:N0}).";

    /// <summary>Trimmed text of at most <paramref name="max"/> characters; null when too long (or empty but required).</summary>
    internal static string? Text(string? value, int max, bool required)
    {
        var t = value?.Trim() ?? "";
        if (t.Length > max || (required && t.Length == 0)) return null;
        return t;
    }
}
