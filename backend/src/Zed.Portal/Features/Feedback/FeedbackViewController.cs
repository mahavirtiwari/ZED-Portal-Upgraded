using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Documents;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): the units' answers, each with who it was about. 2026-12-11 (the user: "They can see only the
/// permission granted for them ... design accordingly, module wise", approved mock-up): one module tab at a time (Certification,
/// Handholding, Surveillance, Incentives), on every portal, narrowed to the login's own people (<see cref="FeedbackViewAccess.ScopeAsync"/>):
/// the Admin sees every tab; a Master Admin its portal's module; an agency itself and its team, an assessor itself, both without the
/// unit's name, ZED ID or state (feedback stays anonymous to the rated). The answers are main's tables, read from main on the other portals.
/// </summary>
[Route("api/staff/feedback/responses")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Agency, UserRole.DesktopAssessor)]
public sealed class FeedbackViewController(ISqlExecutor db, PortalHost host, IServiceProvider services, ILogger<FeedbackViewController> log) : StaffApiController
{
    public const int MaxRows = 20000;

    /// <summary>A step item with its answer (none when pending or skipped) and its subjects ("kind|system|id|name" per line).</summary>
    public sealed record ResponseRow(int Id, string ZedId, string? UnitName, string? StateName, string StepKey, string SourceSystem, string? Level,
        int? Milestone, string? SchemeCode, string? Topic, string Status, DateTime CreatedOn, DateTime? MailedOn, DateTime? ClosedOn,
        byte? Stars, string? Reasons, string? Comment, string? Channel, DateTime? AnsweredOn, string? Answers, string? Subjects);

    public const string ResponsesHead =
        "SELECT TOP (20000) d.Id, d.ZedId, u.UnitName, u.StateName, d.StepKey, d.SourceSystem, d.Level, d.Milestone, d.SchemeCode, d.Topic, " +
        "d.Status, d.CreatedOn, d.MailedOn, d.ClosedOn, r.Stars, r.Reasons, r.Comment, r.Channel, r.AnsweredOn, r.Answers, " +
        "(SELECT STRING_AGG(CAST(s.SubjectKind + '|' + s.SubjectSystem + '|' + s.UserId + '|' + ISNULL(s.UserName, N'') AS nvarchar(max)), CHAR(10)) " +
        "FROM dbo.FeedbackSubjects s WHERE s.DueId = d.Id) AS Subjects " +
        "FROM dbo.FeedbackDue d LEFT JOIN dbo.FeedbackResponses r ON r.DueId = d.Id " +
        "OUTER APPLY (SELECT TOP (1) COALESCE(NULLIF(LTRIM(RTRIM(m.PUnitName)), ''), m.EnterpriseName) AS UnitName, m.StateName, m.StateId FROM dbo.Msme m WHERE m.ZedId = d.ZedId) u WHERE 1 = 1";

    /// <summary>2026-12-11: the module's forms (its standard and added forms, deleted ones too).</summary>
    public const string ModuleFilter = " AND d.StepKey IN @Steps";
    /// <summary>2026-12-11: the login's people (an agency and its team, an assessor itself, an operation admin's agencies).</summary>
    public const string PeopleFilter =
        " AND EXISTS (SELECT 1 FROM dbo.FeedbackSubjects p WHERE p.DueId = d.Id AND p.SubjectSystem = @PeopleSystem AND LTRIM(RTRIM(p.UserId)) IN @People)";
    /// <summary>2026-12-11: the login's states (the unit's LGD state code).</summary>
    public const string ScopeStatesFilter = " AND u.StateId IN @ScopeStates";
    public const string StepFilter = " AND d.StepKey = @Step";
    public const string StarsFilter = " AND r.Stars = @Stars";
    public const string AnsweredFilter = " AND d.Status = @Status";
    public const string FromFilter = " AND d.CreatedOn >= @From";
    public const string ToFilter = " AND d.CreatedOn < @To";
    public const string StateFilter = " AND u.StateName = @State";
    public const string LevelFilter = " AND (d.Level = @Level OR d.SchemeCode = @Level)";
    public const string EntityFilter = " AND EXISTS (SELECT 1 FROM dbo.FeedbackSubjects e WHERE e.DueId = d.Id AND e.UserId = @Entity AND e.SubjectSystem = @EntitySystem)";
    public const string ResponsesTail = " ORDER BY d.Id DESC;";

    /// <param name="Module">2026-12-11: the tab shown.</param>
    /// <param name="Anonymous">2026-12-11: the unit's name, ZED ID and state are not given (agencies and their people).</param>
    public sealed record ResponsesResponse(IReadOnlyList<ResponseRow> Rows, bool Capped, string? Module = null, bool Anonymous = false);

    /// <summary>Main's database (this portal's own on main): the answers live there.</summary>
    private ISqlExecutor? Main => host.System == PortalSystem.Main ? db : SystemDatabases.Open(services, PortalSystem.Main);

    /// <summary>The steps (forms) of a module, deleted ones too.</summary>
    internal static async Task<IReadOnlyList<FeedbackStepRow>> StepsOfAsync(ISqlExecutor main, string module, CancellationToken ct) =>
        (await new FeedbackStore(main).StepsAsync(ct)).Where(s => s.ModuleName == module).ToList();

    /// <summary>GET api/staff/feedback/responses?module= — the module's items and answers, newest first, by the filters (all optional).</summary>
    [HttpGet]
    [Staff.Users.OwnAgenciesFirst]
    public async Task<ActionResult<ResponsesResponse>> Responses([FromQuery] string? module, [FromQuery] string? step, [FromQuery] int? stars, [FromQuery] string? status,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? state, [FromQuery] string? level, [FromQuery] string? entity, CancellationToken ct)
    {
        var scope = await FeedbackViewAccess.ScopeAsync(HttpContext, CurrentUser, FeedbackViewAccess.KindFeedback, ct);
        if (!scope.Any) return FeedbackViewAccess.Refused();
        if (scope.Of(module) is not { } ms) return FeedbackViewAccess.Refused();
        if (Main is not { } main) return this.Problem400("The feedback could not be read. Please try again later.");
        var steps = (await StepsOfAsync(main, ms.Module, ct)).Select(s => s.StepKey).ToList();
        if (steps.Count == 0) return new ResponsesResponse([], false, ms.Module, ms.Anonymous);
        var sql = new StringBuilder(ResponsesHead);
        var p = new Dapper.DynamicParameters();
        sql.Append(ModuleFilter);
        p.Add("Steps", steps);
        if (ms.People is { } people)
        {
            sql.Append(PeopleFilter);
            p.Add("PeopleSystem", ms.System);
            p.Add("People", people.ToArray());
        }
        if (ms.StateCodes.Count > 0)
        {
            // Msme.StateId is the LGD code as an int; a scope with no state ("-") sees nothing.
            var ids = FeedbackViewAccess.StateIds(ms.StateCodes);
            if (ids.Length == 0) return new ResponsesResponse([], false, ms.Module, ms.Anonymous);
            sql.Append(ScopeStatesFilter);
            p.Add("ScopeStates", ids);
        }
        if (!string.IsNullOrWhiteSpace(step))
        {
            if (!FeedbackSteps.IsAnyStep(step)) return this.Problem400("Unknown step.");
            if (!steps.Contains(step)) return new ResponsesResponse([], false, ms.Module, ms.Anonymous);
            sql.Append(StepFilter);
            p.Add("Step", step);
        }
        if (stars is { } s)
        {
            if (s is < 1 or > 5) return this.Problem400("Stars are 1 to 5.");
            sql.Append(StarsFilter);
            p.Add("Stars", (byte)s);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (status is not ("Pending" or "Answered" or "Skipped")) return this.Problem400("Unknown status.");
            sql.Append(AnsweredFilter);
            p.Add("Status", status);
        }
        if (Day(from) is { } f)
        {
            sql.Append(FromFilter);
            p.Add("From", f.ToDateTime(TimeOnly.MinValue).AddMinutes(-FeedbackAdminController.IstMinutes));
        }
        if (Day(to) is { } t)
        {
            sql.Append(ToFilter);
            p.Add("To", t.AddDays(1).ToDateTime(TimeOnly.MinValue).AddMinutes(-FeedbackAdminController.IstMinutes));
        }
        // The state is the unit's: not a filter for those who may not see it.
        if (!string.IsNullOrWhiteSpace(state) && !ms.Anonymous)
        {
            sql.Append(StateFilter);
            p.Add("State", state.Trim());
        }
        if (!string.IsNullOrWhiteSpace(level))
        {
            sql.Append(LevelFilter);
            p.Add("Level", level.Trim());
        }
        if (!string.IsNullOrWhiteSpace(entity))
        {
            // "system|userId" as the options list gives it.
            var parts = entity.Split('|', 2);
            if (parts.Length != 2 || parts[1].Trim().Length == 0) return this.Problem400("Unknown entity.");
            if (!ms.Lists(parts[0].Trim(), parts[1].Trim())) return new ResponsesResponse([], false, ms.Module, ms.Anonymous);
            sql.Append(EntityFilter);
            p.Add("EntitySystem", parts[0].Trim());
            p.Add("Entity", parts[1].Trim());
        }
        sql.Append(ResponsesTail);
        var rows = await main.QuerySqlAsync<ResponseRow>(sql.ToString(), p, ct);
        var hide = DashboardScreens.HidesNames(CurrentUser, host.System);
        var shown = rows.Where(r => ms.AllowsUnit(r.ZedId, r.Level)).Select(r => Shown(r, ms, hide)).ToList();
        log.LogInformation("Feedback answers of {Module} read by {UserId}: {Count}", ms.Module, ActorId, shown.Count);
        return new ResponsesResponse(shown, rows.Count >= MaxRows, ms.Module, ms.Anonymous);
    }

    /// <summary>A row as the login may see it: anonymous (no unit, ZED ID or state) for agencies and their people; only its own people named.</summary>
    /// <param name="hideNames">2026-12-16 (Dashboard Admin audit): a Dashboard Admin set to hide agency and assessor names sees only
    /// whom the answer is about (Agency, Assessor), not the name or user ID.</param>
    public static ResponseRow Shown(ResponseRow r, FeedbackViewAccess.ModuleScope ms, bool hideNames = false)
    {
        var subjects = r.Subjects;
        if (hideNames && subjects is not null)
            subjects = string.Join('\n', subjects.Split('\n').Select(line => line.Split('|') is { Length: >= 2 } parts ? parts[0] + "|" + parts[1] + "||" : ""));
        if (ms.People is not null && subjects is not null)
            subjects = string.Join('\n', subjects.Split('\n').Where(line =>
            {
                var parts = line.Split('|');
                return parts.Length >= 3 && ms.AllowsPerson(parts[1], parts[2]);
            }));
        return ms.Anonymous ? r with { ZedId = "", UnitName = null, StateName = null, Subjects = subjects } : r with { Subjects = subjects };
    }

    private static DateOnly? Day(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public sealed record EntityRow(string SubjectKind, string SubjectSystem, string UserId, string? UserName);

    public const string StatesSql =
        "SELECT DISTINCT m.StateName FROM dbo.FeedbackDue d JOIN dbo.Msme m ON m.ZedId = d.ZedId WHERE ISNULL(m.StateName, '') <> '' AND d.StepKey IN @Steps";
    public const string StatesScopeFilter = " AND m.StateId IN @ScopeStates";
    public const string StatesTail = " ORDER BY m.StateName;";

    public const string LevelsSql =
        "SELECT DISTINCT COALESCE(NULLIF(d.SchemeCode, ''), d.Level) AS Level FROM dbo.FeedbackDue d " +
        "WHERE COALESCE(NULLIF(d.SchemeCode, ''), d.Level) IS NOT NULL AND d.StepKey IN @Steps ORDER BY 1;";

    public const string EntitiesSql =
        "SELECT s.SubjectKind, s.SubjectSystem, s.UserId, MAX(s.UserName) AS UserName FROM dbo.FeedbackSubjects s " +
        "WHERE s.SubjectKind IN @Kinds AND s.SubjectSystem = @System " +
        "GROUP BY s.SubjectKind, s.SubjectSystem, s.UserId ORDER BY s.SubjectKind, MAX(s.UserName), s.UserId;";

    /// <summary>2026-12-09 (migration 0153): a form for the lists: an added form's name (null: a standard form), deleted ones too.</summary>
    public sealed record FormName(string StepKey, string? Name, string Module, bool Custom, bool Deleted);

    /// <param name="Modules">2026-12-11: the login's tabs, in order.</param>
    /// <param name="Module">2026-12-11: the tab these lists are of.</param>
    /// <param name="Anonymous">2026-12-11: no unit name, ZED ID or state (and no state filter).</param>
    public sealed record OptionsResponse(IReadOnlyList<string> States, IReadOnlyList<string> Levels, IReadOnlyList<EntityRow> Entities,
        IReadOnlyList<FormName>? Forms = null, IReadOnlyList<string>? Modules = null, string? Module = null, bool Anonymous = false);

    /// <summary>GET api/staff/feedback/responses/options?module= — the login's tabs and the tab's filter lists (states, levels / schemes, people, forms).</summary>
    [HttpGet("options")]
    [Staff.Users.OwnAgenciesFirst]
    public async Task<ActionResult<OptionsResponse>> Options([FromQuery] string? module, CancellationToken ct)
    {
        var scope = await FeedbackViewAccess.ScopeAsync(HttpContext, CurrentUser, FeedbackViewAccess.KindFeedback, ct);
        if (!scope.Any) return FeedbackViewAccess.Refused();
        if (scope.Of(module) is not { } ms) return FeedbackViewAccess.Refused();
        if (Main is not { } main) return this.Problem400("The feedback could not be read. Please try again later.");
        var modules = scope.Modules.Select(m => m.Module).ToList();
        var steps = await StepsOfAsync(main, ms.Module, ct);
        var forms = steps.Select(f => new FormName(f.StepKey, f.IsCustom ? f.FormName : null, f.ModuleName, f.IsCustom, f.IsDeleted)).ToList();
        if (steps.Count == 0) return new OptionsResponse([], [], [], forms, modules, ms.Module, ms.Anonymous);
        var keys = steps.Select(s => s.StepKey).ToArray();
        IReadOnlyList<string> states = [];
        var ids = FeedbackViewAccess.StateIds(ms.StateCodes);
        if (!ms.Anonymous && (ms.StateCodes.Count == 0 || ids.Length > 0))
        {
            var p = new Dapper.DynamicParameters(new { Steps = keys });
            var statesSql = StatesSql;
            if (ms.StateCodes.Count > 0)
            {
                statesSql += StatesScopeFilter;
                p.Add("ScopeStates", ids);
            }
            states = await main.QuerySqlAsync<string>(statesSql + StatesTail, p, ct);
        }
        // 2026-12-16 (Dashboard Admin audit): no agency / person list for a login set to hide their names.
        var entities = DashboardScreens.HidesNames(CurrentUser, host.System) ? [] : (await main.QuerySqlAsync<EntityRow>(EntitiesSql,
                new { Kinds = FeedbackViewAccess.SubjectKindsOf(ms.Module).ToArray(), System = ms.System }, ct))
            .Where(e => ms.Lists(e.SubjectSystem, e.UserId)).ToList();
        return new OptionsResponse(states, await main.QuerySqlAsync<string>(LevelsSql, new { Steps = keys }, ct), entities, forms, modules, ms.Module, ms.Anonymous);
    }
}
