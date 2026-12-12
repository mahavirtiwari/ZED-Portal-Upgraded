using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): Admin → MIS Targets, for the Admin and anyone with "Edit targets" (<see cref="MisAccess.CanEdit"/>):
/// the goals and their indicators (counted by the portal from a named measure, or entered by their owner), the owners (a portal login,
/// or a person without one), each indicator's target per financial year (national or per state; the year, its quarters or its months),
/// the values and notes of the owners without a login (entered on their behalf), and, for the Admin only, the module's settings
/// (monthly mail to the owners, freeze day) and "Freeze now" for a past month without a snapshot.
/// </summary>
[Route(MisAccess.TargetsApi)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main)]
public sealed partial class MisTargetsController(
    ISqlExecutor db, MisData data, IPortalSettings settings, IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger<MisTargetsController> log)
    : StaffApiController
{
    public sealed record Option(string Code, string Name);

    /// <param name="Aggregate">2026-12-09: "Sum", "Ratio" (an average or a share) or "Latest" (a level): how its months and states add up.</param>
    public sealed record MeasureOption(string Code, string Name, string Unit, string Counts, string Aggregate = nameof(MisAggregation.Sum));

    public sealed record UserOption(string UserId, string? UserName, int RoleId, string? Email, string? MobileNo);

    public sealed record GoalView(int GoalId, string Code, string Name, int SortOrder, bool IsActive);

    public sealed record IndicatorView(int IndicatorId, int GoalId, string Code, string Name, string Kind, string? Measure, string Unit, string TargetScope,
        int? OwnerId, string? OwnerName, decimal GreenAt, decimal AmberAt, int SortOrder, bool IsActive, string Direction = MisRag.Higher);

    public sealed record OwnerView(int OwnerId, string? UserId, string Name, string? Designation, string? Email, string? MobileNo, bool IsActive, int Indicators);

    public sealed record SnapshotView(DateTime MonthStart, DateTime FrozenOn, string FrozenBy, DateTime? MailedOn);

    /// <param name="FreezeDaySet">2026-12-09 (setup checklist): the Admin saved the freeze day (else the default day 1 applies).</param>
    public sealed record SettingsView(bool MonthlyMail, int FreezeDay, bool FreezeDaySet = false);

    /// <summary>2026-12-09 (setup checklist): of a financial year, the active indicators with a target and all of them.</summary>
    public sealed record TargetsSetView(int FyStart, int WithTarget, int Indicators);

    public sealed record PageResponse(IReadOnlyList<GoalView> Goals, IReadOnlyList<IndicatorView> Indicators, IReadOnlyList<OwnerView> Owners,
        IReadOnlyList<MeasureOption> Measures, IReadOnlyList<UserOption> Users, IReadOnlyList<Option> States, SettingsView Settings,
        IReadOnlyList<SnapshotView> Snapshots, IReadOnlyList<string> FreezableMonths, IReadOnlyList<int> Fys, int CurrentFy, bool IsAdmin,
        IReadOnlyList<TargetsSetView>? TargetsSet = null, IReadOnlyList<YearTargetView>? YearTargets = null);

    /// <summary>2026-12-12 (MIS redesign): an indicator's target of the current financial year, all India (a state-wise one: its states together).</summary>
    public sealed record YearTargetView(int IndicatorId, decimal? Year);

    public sealed record GoalRequest(string? Code, string? Name, int SortOrder, bool IsActive = true);

    public sealed record IndicatorRequest(int GoalId, string? Code, string? Name, string? Kind, string? Measure, string? Unit, string? TargetScope, int? OwnerId,
        decimal? GreenAt, decimal? AmberAt, int SortOrder, bool IsActive = true, string? Direction = null);

    public sealed record OwnerRequest(string? UserId, string? Name, string? Designation, string? Email, string? MobileNo, bool IsActive = true);

    /// <param name="Split">"Year" (one value), "Quarter" (four, Q1 = April–June) or "Month" (twelve, April first).</param>
    /// <param name="Values">Empty: the state's (or the national) target of the year is removed.</param>
    public sealed record TargetRequest(int FyStart, string? StateCode, string? Split, List<decimal?>? Values);

    public sealed record TargetState(string StateCode, string StateName, string Split, IReadOnlyList<decimal> Values, decimal Year);

    public sealed record TargetsView(int IndicatorId, int FyStart, string TargetScope, IReadOnlyList<TargetState> States);

    public sealed record SettingsRequest(bool MonthlyMail, int FreezeDay);

    public sealed record FreezeRequest(string? Month);

    public sealed record IdResponse(int Id, string Message);

    internal const string UsersSql =
        "SELECT UserId, UserName, RoleId, Email, MobileNo FROM dbo.Users WHERE IsActive = 1 AND RoleId IN (1, 6, 7, 8, 10) ORDER BY UserName, UserId;";

    internal const string InsertGoalSql =
        "INSERT INTO dbo.MisGoals (Code, Name, SortOrder, IsActive, CreatedBy) VALUES (@Code, @Name, @SortOrder, @IsActive, @By); " +
        "SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;";

    internal const string UpdateGoalSql =
        "UPDATE dbo.MisGoals SET Code = @Code, Name = @Name, SortOrder = @SortOrder, IsActive = @IsActive, UpdatedBy = @By, UpdatedOn = SYSDATETIME() WHERE GoalId = @GoalId;";

    internal const string InsertIndicatorSql =
        "INSERT INTO dbo.MisIndicators (GoalId, Code, Name, Kind, Measure, Unit, TargetScope, OwnerId, GreenAt, AmberAt, SortOrder, IsActive, CreatedBy, Direction) " +
        "VALUES (@GoalId, @Code, @Name, @Kind, @Measure, @Unit, @TargetScope, @OwnerId, @GreenAt, @AmberAt, @SortOrder, @IsActive, @By, @Direction); " +
        "SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;";

    internal const string UpdateIndicatorSql =
        "UPDATE dbo.MisIndicators SET GoalId = @GoalId, Code = @Code, Name = @Name, Kind = @Kind, Measure = @Measure, Unit = @Unit, TargetScope = @TargetScope, " +
        "OwnerId = @OwnerId, GreenAt = @GreenAt, AmberAt = @AmberAt, SortOrder = @SortOrder, IsActive = @IsActive, Direction = @Direction, UpdatedBy = @By, " +
        "UpdatedOn = SYSDATETIME() " +
        "WHERE IndicatorId = @IndicatorId;";

    internal const string InsertOwnerSql =
        "INSERT INTO dbo.MisOwners (UserId, Name, Designation, Email, MobileNo, IsActive, CreatedBy) VALUES (@UserId, @Name, @Designation, @Email, @MobileNo, @IsActive, @By); " +
        "SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;";

    internal const string UpdateOwnerSql =
        "UPDATE dbo.MisOwners SET UserId = @UserId, Name = @Name, Designation = @Designation, Email = @Email, MobileNo = @MobileNo, IsActive = @IsActive, " +
        "UpdatedBy = @By, UpdatedOn = SYSDATETIME() WHERE OwnerId = @OwnerId;";

    internal sealed record IndicatorValues(int GoalId, string Code, string Name, string Kind, string? Measure, string Unit, string TargetScope, int? OwnerId,
        decimal GreenAt, decimal AmberAt, int SortOrder, bool IsActive, string Direction = MisRag.Higher);

    /// <summary>The financial years and indicators that have a target (the setup checklist).</summary>
    internal const string TargetsSetSql = "SELECT DISTINCT FyStart, IndicatorId FROM dbo.MisTargets;";

    public sealed class TargetSetRow
    {
        public short FyStart { get; init; }
        public int IndicatorId { get; init; }
    }

    public sealed class IdRow
    {
        public int Id { get; init; }
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,39}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[0-9]{10}$")]
    private static partial Regex MobilePattern();

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private ObjectResult Refused()
    {
        log.LogInformation("MIS targets refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private string StorageRoot => ExpenditureInvoices.StorageRoot(env, portal.Value);

    private string ActorName => CurrentUser.ActingUserName ?? CurrentUser.UserName ?? ActorId;

    private static DateTime Today => DateTime.Today;

    public static IReadOnlyList<Option> StateOptions =>
        StateMaster.ByCode.Select(kv => new Option(kv.Key, kv.Value)).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<int> FysAround(DateTime today)
    {
        var fy = MisPeriod.FyOf(today);
        return Enumerable.Range(Math.Max(2024, fy - 2), fy + 1 - Math.Max(2024, fy - 2) + 1).ToList();
    }

    // ------------------------------------------------------------------ the page

    /// <summary>GET api/staff/mis-targets: goals, indicators, owners, the measures and login pick lists, settings and snapshots.</summary>
    [HttpGet]
    public async Task<ActionResult<PageResponse>> Get(CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var users = await db.QuerySqlAsync<UserOption>(UsersSql, null, ct);
        var all = await settings.GetAsync(MisStore.MonthlyMailKey, ct);
        var day = await settings.GetAsync(MisStore.FreezeDayKey, ct);
        var snapshots = await MisStore.SnapshotsAsync(db, log, ct);
        var owners = defs.Owners.ToDictionary(o => o.OwnerId);
        var frozen = snapshots.Select(s => s.MonthStart.Date).ToHashSet();
        var current = MisPeriod.MonthStart(Today);
        var freezable = Enumerable.Range(1, 12).Select(i => current.AddMonths(-i)).Where(m => !frozen.Contains(m)).Select(m => m.ToString("yyyy-MM", Inv)).ToList();
        var activeGoals = defs.Goals.Where(g => g.IsActive).Select(g => g.GoalId).ToHashSet();
        var active = defs.Indicators.Where(i => i.IsActive && activeGoals.Contains(i.GoalId)).Select(i => i.IndicatorId).ToHashSet();
        var set = await db.QuerySqlAsync<TargetSetRow>(TargetsSetSql, null, ct);
        var targetsSet = FysAround(Today).Select(fy => new TargetsSetView(fy,
            set.Where(r => r.FyStart == fy && active.Contains(r.IndicatorId)).Select(r => r.IndicatorId).Distinct().Count(), active.Count)).ToList();
        return new PageResponse(
            defs.Goals.Select(g => new GoalView(g.GoalId, g.Code, g.Name, g.SortOrder, g.IsActive)).ToList(),
            defs.Indicators.Select(i => new IndicatorView(i.IndicatorId, i.GoalId, i.Code, i.Name, i.Kind, i.Measure, i.Unit, i.TargetScope, i.OwnerId,
                i.OwnerId is { } o && owners.TryGetValue(o, out var ow) ? ow.Name : null, i.GreenAt, i.AmberAt, i.SortOrder, i.IsActive,
                MisRag.Direction(i.Direction))).ToList(),
            defs.Owners.Select(o => new OwnerView(o.OwnerId, o.UserId, o.Name, o.Designation, o.Email, o.MobileNo, o.IsActive,
                defs.Indicators.Count(i => i.OwnerId == o.OwnerId))).ToList(),
            MisMeasures.All.Select(m => new MeasureOption(m.Code, m.Name, m.Unit, m.Counts, m.Aggregate.ToString())).ToList(),
            users, StateOptions, new SettingsView(MisStore.MonthlyMail(all), MisStore.FreezeDay(day), !string.IsNullOrWhiteSpace(day)),
            snapshots.OrderByDescending(s => s.MonthStart).Select(s => new SnapshotView(s.MonthStart, s.FrozenOn, s.FrozenBy, s.MailedOn)).ToList(),
            freezable, FysAround(Today), MisPeriod.FyOf(Today), MisAccess.IsAdmin(CurrentUser), targetsSet,
            GridRows(defs, await MisStore.TargetsAsync(db, [MisPeriod.FyOf(Today)], ct), "").Select(r => new YearTargetView(r.IndicatorId, r.Year)).ToList());
    }

    // ------------------------------------------------------------------ goals

    [HttpPost("goals")]
    public Task<ActionResult<IdResponse>> AddGoal(GoalRequest req, CancellationToken ct) => SaveGoalAsync(null, req, ct);

    [HttpPut("goals/{id:int}")]
    public Task<ActionResult<IdResponse>> UpdateGoal(int id, GoalRequest req, CancellationToken ct) => SaveGoalAsync(id, req, ct);

    private async Task<ActionResult<IdResponse>> SaveGoalAsync(int? id, GoalRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var code = Blank(req.Code)?.ToUpperInvariant();
        var name = Blank(req.Name);
        if (code is null || !CodePattern().IsMatch(code)) return this.Problem400("Please enter a code: capital letters, digits and _ (2 to 40), starting with a letter.");
        if (name is null || name.Length > 200) return this.Problem400("Please enter the goal's name (at most 200 characters).");
        if (req.SortOrder is < 0 or > 9999) return this.Problem400("The order must be 0 to 9999.");
        if (id is { } gid && (await MisStore.DefinitionsAsync(db, ct)).Goals.All(g => g.GoalId != gid)) return NotFound();
        try
        {
            if (id is null)
            {
                var newId = (await db.QuerySqlAsync<IdRow>(InsertGoalSql, new { Code = code, Name = name, req.SortOrder, req.IsActive, By = ActorId }, ct)).First().Id;
                log.LogInformation("MIS goal {Code} added by {By}", code, ActorId);
                return new IdResponse(newId, "Goal added.");
            }
            await db.ExecuteSqlAsync(UpdateGoalSql, new { GoalId = id.Value, Code = code, Name = name, req.SortOrder, req.IsActive, By = ActorId }, ct);
            log.LogInformation("MIS goal {Id} saved by {By}", id, ActorId);
            return new IdResponse(id.Value, "Goal saved.");
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return this.Problem400("This code is already used by another goal.");
        }
    }

    // ------------------------------------------------------------------ indicators

    [HttpPost("indicators")]
    public Task<ActionResult<IdResponse>> AddIndicator(IndicatorRequest req, CancellationToken ct) => SaveIndicatorAsync(null, req, ct);

    [HttpPut("indicators/{id:int}")]
    public Task<ActionResult<IdResponse>> UpdateIndicator(int id, IndicatorRequest req, CancellationToken ct) => SaveIndicatorAsync(id, req, ct);

    /// <summary>The checked indicator; the problem when one value is not valid.</summary>
    internal static (IndicatorValues? Values, string? Problem) ValidateIndicator(IndicatorRequest req, MisStore.Definitions defs)
    {
        var code = Blank(req.Code)?.ToUpperInvariant();
        var name = Blank(req.Name);
        if (defs.Goals.All(g => g.GoalId != req.GoalId)) return (null, "Please choose the goal.");
        if (code is null || !CodePattern().IsMatch(code)) return (null, "Please enter a code: capital letters, digits and _ (2 to 40), starting with a letter.");
        if (name is null || name.Length > 200) return (null, "Please enter the indicator's name (at most 200 characters).");
        var kind = new[] { MisKinds.System, MisKinds.Owner }.FirstOrDefault(k => string.Equals(k, Blank(req.Kind), StringComparison.OrdinalIgnoreCase));
        if (kind is null) return (null, "Please choose how the indicator is counted: by the portal or entered by its owner.");
        string? measure = null;
        string unit;
        if (kind == MisKinds.System)
        {
            if (MisMeasures.Find(Blank(req.Measure)) is not { } m) return (null, "Please choose what the portal counts.");
            measure = m.Code;
            unit = m.Unit;
        }
        else
        {
            unit = new[] { MisMeasures.Count, MisMeasures.Inr }.FirstOrDefault(u => string.Equals(u, Blank(req.Unit), StringComparison.OrdinalIgnoreCase)) ?? "";
            if (unit.Length == 0) return (null, "Please choose the unit: a number or rupees.");
        }
        var scope = new[] { MisKinds.National, MisKinds.State }.FirstOrDefault(s => string.Equals(s, Blank(req.TargetScope), StringComparison.OrdinalIgnoreCase));
        if (scope is null) return (null, "Please choose whether the target is national or per state.");
        if (req.OwnerId is { } oid && defs.Owners.All(o => o.OwnerId != oid)) return (null, "Please choose the owner from the list.");
        // 2026-12-09 (migration 0155): higher is better (green at or above, amber below it) or lower is better (green at or under, amber above it).
        var direction = MisRag.Direction(req.Direction);
        var green = req.GreenAt ?? MisRag.DefaultGreen;
        var amber = req.AmberAt ?? (direction == MisRag.Lower ? MisRag.DefaultLowerAmber : MisRag.DefaultAmber);
        if (direction == MisRag.Higher && (green > 1000 || amber <= 0 || amber >= green))
            return (null, "The RAG limits: amber from more than 0%, green above amber, at most 1000%.");
        if (direction == MisRag.Lower && (green <= 0 || amber <= green || amber > 1000))
            return (null, "The RAG limits (lower is better): green up to more than 0%, amber above green, at most 1000%.");
        if (decimal.Round(green, 2) != green || decimal.Round(amber, 2) != amber) return (null, "The RAG limits can have at most 2 decimals.");
        if (req.SortOrder is < 0 or > 9999) return (null, "The order must be 0 to 9999.");
        return (new IndicatorValues(req.GoalId, code, name, kind, measure, unit, scope, req.OwnerId, green, amber, req.SortOrder, req.IsActive, direction), null);
    }

    private async Task<ActionResult<IdResponse>> SaveIndicatorAsync(int? id, IndicatorRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        if (id is { } iid && defs.Indicators.All(i => i.IndicatorId != iid)) return NotFound();
        var (values, problem) = ValidateIndicator(req, defs);
        if (problem is not null) return this.Problem400(problem);
        var v = values!;
        try
        {
            if (id is null)
            {
                var newId = (await db.QuerySqlAsync<IdRow>(InsertIndicatorSql, new
                {
                    v.GoalId, v.Code, v.Name, v.Kind, v.Measure, v.Unit, v.TargetScope, v.OwnerId, v.GreenAt, v.AmberAt, v.SortOrder, v.IsActive, By = ActorId,
                    v.Direction,
                }, ct)).First().Id;
                log.LogInformation("MIS indicator {Code} added by {By}", v.Code, ActorId);
                return new IdResponse(newId, "Indicator added.");
            }
            await db.ExecuteSqlAsync(UpdateIndicatorSql, new
            {
                IndicatorId = id.Value, v.GoalId, v.Code, v.Name, v.Kind, v.Measure, v.Unit, v.TargetScope, v.OwnerId, v.GreenAt, v.AmberAt, v.SortOrder, v.IsActive,
                By = ActorId, v.Direction,
            }, ct);
            log.LogInformation("MIS indicator {Id} saved by {By}", id, ActorId);
            return new IdResponse(id.Value, "Indicator saved.");
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return this.Problem400("This code is already used by another indicator.");
        }
    }

    // ------------------------------------------------------------------ owners

    [HttpPost("owners")]
    public Task<ActionResult<IdResponse>> AddOwner(OwnerRequest req, CancellationToken ct) => SaveOwnerAsync(null, req, ct);

    [HttpPut("owners/{id:int}")]
    public Task<ActionResult<IdResponse>> UpdateOwner(int id, OwnerRequest req, CancellationToken ct) => SaveOwnerAsync(id, req, ct);

    private async Task<ActionResult<IdResponse>> SaveOwnerAsync(int? id, OwnerRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        if (id is { } oid && defs.Owners.All(o => o.OwnerId != oid)) return NotFound();
        var userId = Blank(req.UserId);
        var name = Blank(req.Name);
        var email = Blank(req.Email);
        var mobile = Blank(req.MobileNo);
        if (userId is not null)
        {
            var user = (await db.QuerySqlAsync<UserOption>(UsersSql, null, ct)).FirstOrDefault(u => string.Equals(u.UserId, userId, StringComparison.OrdinalIgnoreCase));
            if (user is null) return this.Problem400("Please choose the portal login from the list.");
            userId = user.UserId;
            name ??= Blank(user.UserName) ?? user.UserId;
            email ??= Blank(user.Email);
            mobile ??= Blank(user.MobileNo);
        }
        if (name is null || name.Length > 150) return this.Problem400("Please enter the owner's name (at most 150 characters).");
        if (Blank(req.Designation) is { Length: > 150 }) return this.Problem400("The designation can have at most 150 characters.");
        if (email is not null && (email.Length > 100 || !MisMonthlyMail.IsEmail(email))) return this.Problem400("Please enter a valid e-mail address.");
        if (mobile is not null && !MobilePattern().IsMatch(mobile)) return this.Problem400("Please enter a 10-digit mobile number.");
        if (userId is null && email is null) return this.Problem400("An owner without a portal login needs an e-mail address (for the monthly mail).");
        var p = new { UserId = userId, Name = name, Designation = Blank(req.Designation), Email = email, MobileNo = mobile, req.IsActive, By = ActorId };
        try
        {
            if (id is null)
            {
                var newId = (await db.QuerySqlAsync<IdRow>(InsertOwnerSql, p, ct)).First().Id;
                log.LogInformation("MIS owner {Name} added by {By}", name, ActorId);
                return new IdResponse(newId, userId is null ? "Owner added." : "Owner added. The login sees My Targets after signing in again.");
            }
            await db.ExecuteSqlAsync(UpdateOwnerSql, new { OwnerId = id.Value, p.UserId, p.Name, p.Designation, p.Email, p.MobileNo, p.IsActive, p.By }, ct);
            log.LogInformation("MIS owner {Id} saved by {By}", id, ActorId);
            return new IdResponse(id.Value, "Owner saved.");
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return this.Problem400("This portal login is already an owner.");
        }
    }

    // ------------------------------------------------------------------ targets

    /// <summary>GET api/staff/mis-targets/targets/{indicatorId}?fy=: the year's targets, national or per state, with their split.</summary>
    [HttpGet("targets/{id:int}")]
    public async Task<ActionResult<TargetsView>> Targets(int id, [FromQuery] int? fy, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var ind = (await MisStore.DefinitionsAsync(db, ct)).Indicators.FirstOrDefault(i => i.IndicatorId == id);
        if (ind is null) return NotFound();
        var fyStart = fy ?? MisPeriod.FyOf(Today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var rows = await MisStore.TargetsAsync(db, [fyStart], ct);
        return new TargetsView(id, fyStart, ind.TargetScope, StatesOf(rows.Where(r => r.IndicatorId == id)));
    }

    internal static IReadOnlyList<TargetState> StatesOf(IEnumerable<MisStore.TargetRow> rows) =>
        rows.GroupBy(r => r.StateCode ?? "").Select(g =>
        {
            var months = g.Where(r => r.PeriodType == MisPeriod.Month).ToList();
            var quarters = g.Where(r => r.PeriodType == MisPeriod.Quarter).ToList();
            var year = g.FirstOrDefault(r => r.PeriodType == MisPeriod.Year)?.Target;
            var (split, values) = months.Count > 0
                ? (MisPeriod.Month, Enumerable.Range(1, 12).Select(n => months.FirstOrDefault(r => r.PeriodNo == n)?.Target ?? 0).ToList())
                : quarters.Count > 0
                    ? (MisPeriod.Quarter, Enumerable.Range(1, 4).Select(n => quarters.FirstOrDefault(r => r.PeriodNo == n)?.Target ?? 0).ToList())
                    : (MisPeriod.Year, new List<decimal> { year ?? 0 });
            var name = g.Key.Length == 0 ? "All India" : StateMaster.ByCode.TryGetValue(g.Key, out var n) ? n : g.Key;
            return new TargetState(g.Key, name, split, values, year ?? values.Sum());
        }).OrderBy(s => s.StateCode.Length == 0 ? 0 : 1).ThenBy(s => s.StateName, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The statement that replaces one state's (or the national) targets of a year: the Year row (the split added up; 2026-12-09, a
    /// ratio's split averaged and a level's last value, <see cref="MisAggregates.OverTime"/>) and the split.
    /// </summary>
    internal static string SaveTargetsSql(int indicatorId, int fyStart, string state, string split, IReadOnlyList<decimal> values,
        MisAggregation aggregate = MisAggregation.Sum) =>
        "SET XACT_ABORT ON; BEGIN TRAN; " + TargetRowsSql(indicatorId, fyStart, state, split, values, aggregate) + "COMMIT;";

    /// <summary>The DELETE and INSERT of <see cref="SaveTargetsSql"/>, without the transaction (the grid and the upload save many in one).</summary>
    internal static string TargetRowsSql(int indicatorId, int fyStart, string state, string split, IReadOnlyList<decimal> values, MisAggregation aggregate)
    {
        if (state.Length > 0 && (state.Length > 10 || !state.All(char.IsAsciiDigit))) throw new ArgumentException("Not a state code.", nameof(state));
        if (!MisPeriod.Types.Contains(split)) throw new ArgumentException("Not a split.", nameof(split));
        string N(decimal d) => decimal.Round(d, 2).ToString("0.##", Inv);
        var where = $"IndicatorId = {indicatorId.ToString(Inv)} AND FyStart = {fyStart.ToString(Inv)} AND StateCode = '{state}'";
        var sql = new StringBuilder().Append($"DELETE FROM dbo.MisTargets WHERE {where}; ");
        if (values.Count > 0)
        {
            var year = split == MisPeriod.Year ? values[0] : MisAggregates.OverTime(aggregate, values.Select(v => (decimal?)v)) ?? 0;
            var rows = new List<string> { $"({indicatorId.ToString(Inv)}, {fyStart.ToString(Inv)}, '{state}', 'Year', 0, {N(year)}, @By)" };
            if (split != MisPeriod.Year)
                rows.AddRange(values.Select((v, i) => $"({indicatorId.ToString(Inv)}, {fyStart.ToString(Inv)}, '{state}', '{split}', {(i + 1).ToString(Inv)}, {N(v)}, @By)"));
            sql.Append("INSERT INTO dbo.MisTargets (IndicatorId, FyStart, StateCode, PeriodType, PeriodNo, Target, UpdatedBy) VALUES ").Append(string.Join(", ", rows)).Append("; ");
        }
        return sql.ToString();
    }

    /// <summary>PUT api/staff/mis-targets/targets/{indicatorId}: one state's (or the national) target of a year; no values = removed.</summary>
    [HttpPut("targets/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveTargets(int id, TargetRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var ind = (await MisStore.DefinitionsAsync(db, ct)).Indicators.FirstOrDefault(i => i.IndicatorId == id);
        if (ind is null) return NotFound();
        if (req.FyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var raw = Blank(req.StateCode) ?? "";
        string state;
        if (ind.TargetScope == MisKinds.State)
        {
            state = MisMeasures.NormaliseState(raw);
            if (state.Length == 0 || !StateMaster.ByCode.ContainsKey(state)) return this.Problem400("Please choose the state from the list.");
        }
        else
        {
            if (raw.Length > 0) return this.Problem400("This indicator's target is national: set it for all India.");
            state = "";
        }
        var split = MisPeriod.Types.FirstOrDefault(t => string.Equals(t, Blank(req.Split), StringComparison.OrdinalIgnoreCase));
        if (split is null) return this.Problem400("Please choose the split: the year, its quarters or its months.");
        var values = req.Values ?? [];
        var count = split switch { MisPeriod.Quarter => 4, MisPeriod.Month => 12, _ => 1 };
        if (values.Count != 0 && values.Count != count) return this.Problem400($"Please enter {count} value(s).");
        if (values.Any(v => v is null || v < 0 || v > 999_999_999_999m || decimal.Round(v.Value, 2) != v))
            return this.Problem400("Please enter each target as a number of 0 or more, with at most 2 decimals.");
        var list = values.Select(v => v!.Value).ToList();
        await db.ExecuteSqlAsync(SaveTargetsSql(id, req.FyStart, state, split, list, MisAggregates.Of(ind)), new { By = ActorId }, ct);
        log.LogInformation("MIS targets of indicator {Id} {Fy} {State} ({Split}) saved by {By}", id, req.FyStart, state, split, ActorId);
        return new MessageResponse(list.Count == 0 ? "Target removed." : "Target saved.");
    }

    // ------------------------------------------------------------------ values and notes on behalf of the owners

    private async Task<MisStore.IndicatorRow?> IndicatorAsync(int id, CancellationToken ct) =>
        (await MisStore.DefinitionsAsync(db, ct)).Indicators.FirstOrDefault(i => i.IndicatorId == id);

    /// <summary>GET api/staff/mis-targets/entries/{indicatorId}?fy=: the year's values and notes of an indicator.</summary>
    [HttpGet("entries/{id:int}")]
    public async Task<ActionResult<MisWrites.History>> Entries(int id, [FromQuery] int? fy, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if (await IndicatorAsync(id, ct) is null) return NotFound();
        var fyStart = fy ?? MisPeriod.FyOf(Today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        return await MisWrites.HistoryAsync(db, id, fyStart, log, ct);
    }

    [HttpPut("entries/{id:int}")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MessageResponse>> SaveEntry(int id, [FromForm] MisWrites.EntryForm form, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if (await IndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.SaveEntryAsync(db, StorageRoot, ind, form, ActorId, ActorName, onBehalf: true, Today, log, ct);
        return problem is null ? new MessageResponse("Value saved.") : this.Problem400(problem);
    }

    [HttpDelete("entries/{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteEntry(int id, [FromQuery] string? month, [FromQuery] string? state, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if (await IndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.DeleteEntryAsync(db, ind, month, state, ActorId, Today, log, ct);
        return problem is null ? new MessageResponse("Value removed.") : this.Problem400(problem);
    }

    [HttpPut("notes/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveNote(int id, MisWrites.NoteRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if (await IndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.SaveNoteAsync(db, ind, req, ActorId, ActorName, onBehalf: true, Today, log, ct);
        return problem is null ? new MessageResponse("Note saved.") : this.Problem400(problem);
    }

    /// <summary>GET api/staff/mis-targets/proof/{entryId}: an entry's proof.</summary>
    // ------------------------------------------------------------------ monthly Excel upload (0141)

    [HttpGet("upload/template")]
    public async Task<IActionResult> UploadTemplate([FromQuery] string? month, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        return await MisUpload.TemplateAsync(this, db, MisUpload.Allowed(await MisStore.DefinitionsAsync(db, ct), null), month, ct);
    }

    [HttpPost("upload/check")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisUpload.UploadCheck>> UploadCheck(IFormFile? file, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        return await MisUpload.CheckAsync(this, db, file, MisUpload.Allowed(await MisStore.DefinitionsAsync(db, ct), null), log, ct);
    }

    [HttpPost("upload/apply")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisUpload.UploadApplied>> UploadApply(IFormFile? file, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        return await MisUpload.ApplyAsync(this, db, file, MisUpload.Allowed(await MisStore.DefinitionsAsync(db, ct), null), ActorId, ActorName, onBehalf: true, log, ct);
    }

    [HttpGet("proof/{entryId:int}")]
    public async Task<IActionResult> Proof(int entryId, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var entry = (await db.QuerySqlAsync<MisStore.EntryRow>(MisWrites.EntrySql, new { EntryId = entryId }, ct)).FirstOrDefault();
        if (MisWrites.Resolve(StorageRoot, entry?.ProofPath) is not { } full) return NotFound();
        return PhysicalFile(full, MisWrites.ContentType(full), entry!.ProofName ?? Path.GetFileName(full), enableRangeProcessing: true);
    }

    // ------------------------------------------------------------------ the Admin's settings and "Freeze now"

    [HttpPut("settings")]
    public async Task<ActionResult<MessageResponse>> SaveSettings(SettingsRequest req, CancellationToken ct)
    {
        if (!MisAccess.IsAdmin(CurrentUser)) return Refused();
        if (req.FreezeDay is < 1 or > 28) return this.Problem400("The freeze day must be 1 to 28.");
        await settings.SetAsync(MisStore.MonthlyMailKey, req.MonthlyMail ? "1" : "0", ActorId, ct);
        await settings.SetAsync(MisStore.FreezeDayKey, req.FreezeDay.ToString(Inv), ActorId, ct);
        log.LogInformation("MIS settings saved by {By}: monthly mail {Mail}, freeze day {Day}", ActorId, req.MonthlyMail, req.FreezeDay);
        return new MessageResponse("Settings saved.");
    }

    /// <summary>POST api/staff/mis-targets/freeze: the Admin freezes a past month that has no snapshot (no mail: the job mails the previous month only).</summary>
    [HttpPost("freeze")]
    public async Task<ActionResult<MessageResponse>> Freeze(FreezeRequest req, CancellationToken ct)
    {
        if (!MisAccess.IsAdmin(CurrentUser)) return Refused();
        if (MisWrites.Month(req.Month) is not { } month) return this.Problem400("Please choose the month.");
        var result = await MisSnapshotter.FreezeAsync(db, data.Open, month, ActorId, Today, log, ct);
        return result.Outcome switch
        {
            MisSnapshotter.Outcome.Frozen => new MessageResponse($"{month:MMM yyyy} frozen: {result.Values} figure(s) kept."),
            MisSnapshotter.Outcome.AlreadyFrozen => this.Problem400($"{month:MMM yyyy} is already frozen."),
            MisSnapshotter.Outcome.NotPast => this.Problem400("Only a month that has ended can be frozen."),
            _ => this.Problem400($"{month:MMM yyyy} was not frozen: some figures could not be read now ({string.Join(", ", result.Unavailable ?? [])}). Please try again later."),
        };
    }
}
