using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Dashboard;
using Zed.Portal.Features.Staff.Neft;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.Users;
using RC = Zed.Portal.Features.Ratings.RatingCatalog;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-03 (approved TAT dashboard): the TAT dashboard of the four modules (Assessment, Handholding, Surveillance, Incentives),
/// served by the main portal: one tile per module, where cases get stuck (per status), who holds them (per owner type, then per named
/// owner), "Waiting on MSME" apart, the ageing past the TAT and the 12-month trend of cases closed within their TAT; every number opens
/// its cases (<see cref="Cases"/>). Who may open it and which states it covers: <see cref="TatDashboardAccess"/>. The cases are read
/// and kept for a few minutes by <see cref="TatDashboardData"/>; the filters and the user's states apply on the kept set.
/// </summary>
[Route(TatDashboardAccess.Api)]
// 2026-12-12 (approved Dashboards panel): a Ministry login, an MSME DFO, agencies and their people too (TatDashboardAccess.CanView).
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator, UserRole.Agency, UserRole.DesktopAssessor)]
// 2026-12-06 (Consultancy Master Admin audit): on the Consultancy portal too, for its Master Admin (handholding only, TatDashboardData);
// the same day (Surveillance audit) on the Surveillance portal, its surveillance cases.
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed partial class TatDashboardController(ISqlExecutor db, TatDashboardData data, Zed.Core.Maintenance.IMainSettings mainSettings, PortalHost host,
    ILogger<TatDashboardController> log)
    : StaffApiController
{
    public sealed record Option(string Code, string Name, string? Module = null);

    public sealed record Options(IReadOnlyList<string> Modules, IReadOnlyList<Option> Levels, IReadOnlyList<Option> States, IReadOnlyList<string> Owners,
        IReadOnlyList<string> AgeBuckets)
    {
        /// <summary>2026-12-12 (the user: "Filters ... correspond to their parent"): the owner types of each module shown.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> OwnersByModule { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

        /// <summary>The module / level / state combinations that have cases, so each filter offers only what fits the ones above it.</summary>
        public IReadOnlyList<Combo> Combos { get; init; } = [];
    }

    public sealed record Combo(string Module, string Level, string State);

    /// <param name="ScopeStates">The state names the user's dashboard covers; null = all India.</param>
    /// <param name="Unavailable">Modules whose cases could not be read now (their database not reachable).</param>
    /// <param name="Insights">2026-12-05: areas of concern, completed-step performance, the stages to review and the agency ranking.</param>
    public sealed record DashboardResponse(DateTime GeneratedAt, TatDashboardSummary.Summary Summary, Options Options, IReadOnlyList<string>? ScopeStates,
        bool HideNames, IReadOnlyList<string> Unavailable, TatDashboardInsights.Insights Insights)
    {
        /// <summary>2026-12-25 (role dashboards): <see cref="ViewPerson"/> (own steps), <see cref="ViewAgency"/> (own and its people's) or <see cref="ViewAdmin"/>.</summary>
        public string View { get; init; } = ViewAdmin;

        /// <summary>2026-12-25: "Show all" is ticked and allowed.</summary>
        public bool ShowingAll { get; init; }
    }

    public const string ViewPerson = "person";
    public const string ViewAgency = "agency";
    public const string ViewAdmin = "admin";

    public sealed record StageResponse(TatDashboardInsights.StageReview? Stage, bool HideNames);

    /// <param name="OwnerName">Null when names are hidden (or the owner is a team or the unit).</param>
    public sealed record CaseRow(string ZedId, string? Unit, string Module, string Level, string LevelName, string Status, string StatusName, string OwnerType,
        string? OwnerName, double Days, int? TatDays, double? LateDays, DateTime? ClosedOn, bool? ClosedWithin);

    public sealed record CasesResponse(IReadOnlyList<CaseRow> Rows, int Total, int Shown, bool HideNames);

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthPattern();

    /// <summary>GET api/staff/tat-dashboard?module=&amp;level=&amp;state=&amp;owner=&amp;from=&amp;to=&amp;fresh=</summary>
    [HttpGet]
    [OwnAgenciesFirst]
    public async Task<ActionResult<DashboardResponse>> Get([FromQuery] string? module, [FromQuery] string? level, [FromQuery] string? state,
        [FromQuery] string? owner, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] bool fresh, [FromQuery] int? milestone, CancellationToken ct)
    {
        if (!TatDashboardAccess.CanView(CurrentUser)) return Refused();
        if (Filter(module, level, state, owner, from, to, out var problem) is not { } picked) return this.Problem400(problem!);
        if (Own(picked) is not { } own) return this.Problem400("Invalid module.");
        if (milestone is not (null or >= 1 and <= 3)) return this.Problem400("Invalid milestone.");
        var f = own with { Milestone = milestone };
        var scope = await ScopeAsync(ct);
        if (await ViewAsync(fresh, ct) is not { } set) return Refused();
        var hide = TatDashboardAccess.HidesNames(CurrentUser);
        var summary = TatDashboardSummary.Build(set, f with { ScopeStates = scope }, hide, set.GeneratedAt);
        var bands = await TatAgencyBands.ReadAsync(mainSettings, ct);
        var insights = TatDashboardInsights.Build(set, f with { ScopeStates = scope }, bands, hide, set.GeneratedAt);
        var all = await DashboardReach.ShowsAllAsync(HttpContext, ct);
        // "Show all agencies": the ones another login created are marked.
        if (all && !hide && await DashboardReach.ForAsync(HttpContext, ct) is { Kind: DashboardReach.Agencies } reach)
            insights = insights with { Organisations = insights.Organisations.Select(o => o with { Other = !reach.Own.Contains(o.Id ?? "", StringComparer.OrdinalIgnoreCase) }).ToList() };
        return new DashboardResponse(set.GeneratedAt, summary, OptionsOf(set, scope, Mine()), ScopeNames(scope), hide, set.Unavailable, insights)
        {
            View = PeopleType is not { } type ? ViewAdmin : DashboardTypeAccess.IsOrganisation(type) ? ViewAgency : ViewPerson,
            ShowingAll = all,
        };
    }

    /// <summary>
    /// GET api/staff/tat-dashboard/stage?(the page's filters)&amp;stageModule=&amp;stageKind=status|relation&amp;stage=: one status (its
    /// code) or relation (its name) in detail: TAT, average and longest days, within against breaching, the histogram and the worst agencies.
    /// </summary>
    [HttpGet("stage")]
    [OwnAgenciesFirst]
    public async Task<ActionResult<StageResponse>> Stage([FromQuery] string? module, [FromQuery] string? level, [FromQuery] string? state,
        [FromQuery] string? owner, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? stageModule, [FromQuery] string? stageKind,
        [FromQuery] string? stage, [FromQuery] int? milestone, CancellationToken ct)
    {
        if (!TatDashboardAccess.CanView(CurrentUser)) return Refused();
        if (Filter(module, level, state, owner, from, to, out var problem) is not { } picked) return this.Problem400(problem!);
        if (Own(picked) is not { } own) return this.Problem400("Invalid module.");
        if (milestone is not (null or >= 1 and <= 3)) return this.Problem400("Invalid milestone.");
        var f = own with { Milestone = milestone };
        if (Module(Blank(stageModule)) is not { } sm || !Mine().Contains(sm)) return this.Problem400("Invalid module.");
        if (Blank(stageKind) is not (TatDashboardStep.StatusKind or TatDashboardStep.RelationKind)) return this.Problem400("Invalid stage.");
        if (Blank(stage) is not { Length: <= TatStore.MaxName } key) return this.Problem400("Invalid stage.");
        var scope = await ScopeAsync(ct);
        if (await ViewAsync(false, ct) is not { } set) return Refused();
        var hide = TatDashboardAccess.HidesNames(CurrentUser);
        var bands = await TatAgencyBands.ReadAsync(mainSettings, ct);
        return new StageResponse(TatDashboardInsights.Stage(set, f with { ScopeStates = scope }, bands, hide, sm, Blank(stageKind)!, key), hide);
    }

    /// <summary>
    /// GET api/staff/tat-dashboard/cases?(the page's filters)&amp;kind=&amp;pickModule=&amp;status=&amp;ownerType=&amp;ownerId=&amp;age=&amp;month=:
    /// the cases behind one number (most late first, at most <see cref="TatDashboardSummary.MaxRows"/>).
    /// </summary>
    [HttpGet("cases")]
    [OwnAgenciesFirst]
    public async Task<ActionResult<CasesResponse>> Cases([FromQuery] string? module, [FromQuery] string? level, [FromQuery] string? state,
        [FromQuery] string? owner, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? kind, [FromQuery] string? pickModule,
        [FromQuery] string? status, [FromQuery] string? ownerType, [FromQuery] string? ownerId, [FromQuery] string? age, [FromQuery] string? month,
        [FromQuery] int? milestone, [FromQuery] string? agency, [FromQuery] string? person, [FromQuery] string? pickLevel, CancellationToken ct,
        [FromQuery] string? holder = null)
    {
        if (!TatDashboardAccess.CanView(CurrentUser)) return Refused();
        if (Filter(module, level, state, owner, from, to, out var problem) is not { } picked) return this.Problem400(problem!);
        if (Own(picked) is not { } own) return this.Problem400("Invalid module.");
        if (milestone is not (null or >= 1 and <= 3)) return this.Problem400("Invalid milestone.");
        var f = own with { Milestone = milestone };
        var hide = TatDashboardAccess.HidesNames(CurrentUser);
        if (Blank(kind) is { } k && !TatDashboardSummary.Kinds.Contains(k)) return this.Problem400("Invalid kind.");
        if (Blank(pickModule) is { } pm && (Module(pm) is not { } pmod || !Mine().Contains(pmod))) return this.Problem400("Invalid module.");
        if (Blank(ownerType) is { } ot && !TatDashboardOwners.Types.Contains(ot)) return this.Problem400("Invalid owner.");
        if (Blank(holder) is { } h && !TatDashboardOwners.Holders.Contains(h)) return this.Problem400("Invalid owner.");
        if (Blank(age) is { } a && !TatDashboardSummary.AgeBuckets.Contains(a)) return this.Problem400("Invalid ageing.");
        if (Blank(month) is { } m && !MonthPattern().IsMatch(m)) return this.Problem400("Invalid month.");
        if (Blank(status) is { Length: > 30 } || Blank(ownerId) is { Length: > 50 } || Blank(agency) is { Length: > 50 } || Blank(person) is { Length: > 50 }
            || Blank(pickLevel) is { Length: > 20 })
            return this.Problem400("Invalid filter.");
        // Names hidden: no owner, agency or person can be picked by its id either.
        if (hide && (Blank(ownerId) ?? Blank(agency) ?? Blank(person)) is not null) return this.Problem400("Invalid filter.");

        var scope = await ScopeAsync(ct);
        if (await ViewAsync(false, ct) is not { } set) return Refused();
        var pick = new TatDashboardPick(Blank(kind), Module(Blank(pickModule)), Blank(status), Blank(ownerType), Blank(ownerId), Blank(age), Blank(month), Blank(agency), Blank(person), Blank(pickLevel), Blank(holder));
        var (rows, total) = TatDashboardSummary.Cases(set, f with { ScopeStates = scope }, pick);
        return new CasesResponse(rows.Select(c => new CaseRow(c.ZedId, c.Unit, c.Module, c.Level, c.LevelName, c.Status, c.StatusName, c.OwnerType,
            hide ? null : c.OwnerName, c.Days, c.TatDays, c.LateDays, c.ClosedOn, c.ClosedWithin)).ToList(), total, rows.Count, hide);
    }

    private ObjectResult Refused()
    {
        log.LogInformation("TAT dashboard refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>
    /// The modules this login sees: the portal's, and a main-portal Master Admin (and its Operation Admins) only its own module
    /// (2026-12-12, the user: "certification will see the certification ... incentive with incentive"): the Certification Master
    /// Admin the assessment, the Incentives Master Admin the incentives.
    /// </summary>
    private IReadOnlyList<string> Mine() =>
        PeopleType is { } people
            // 2026-12-12 (approved Dashboards panel): an agency and its people, their own module (an incentive agency the incentives).
            ? host.System == PortalSystem.Main
                ? [people is RC.IncentiveAgency or RC.VerificationOfficer ? TatDashboardData.Incentives : TatDashboardData.Assessment]
                : TatDashboardData.ModulesOf(host.System)
            : host.System == PortalSystem.Main && CurrentUser is { RoleId: (int)UserRole.MasterAdmin } u
                ? [u.HasSubRole(IncentivesAdmins.SubRole) ? TatDashboardData.Incentives : TatDashboardData.Assessment]
                : TatDashboardData.ModulesOf(host.System);

    /// <summary>The panel's type of a signed-in agency, assessor, consultant or verification officer (null for the admin logins).</summary>
    private string? PeopleType => CurrentUser.RoleId is (int)UserRole.Agency or (int)UserRole.DesktopAssessor ? DashboardTypeAccess.TypeOf(CurrentUser, host.System) : null;

    /// <summary>
    /// The cases as the signed-in login may see them (<see cref="TatDashboardView"/>), null when its type's tick was taken away (read live).
    /// 2026-12-12 (approved Dashboards panel) and 2026-12-25 (the user: "assessor can see the TAT for his activities only"): a person its own
    /// steps; an agency or organisation its own and its people's (by the type's choice only the ones it holds itself), with "Show all" its
    /// whole cases; a Master Admin the agencies it created, with "Show all" every agency within its sector, levels and states.
    /// </summary>
    private async Task<TatDashboardSet?> ViewAsync(bool fresh, CancellationToken ct)
    {
        if (PeopleType is not { } type)
        {
            // 2026-12-24 (Master Admin audit): a login limited to a sector, levels or agencies sees only their cases (its states: ScopeAsync).
            var scope = await HttpContext.LoginScopeAsync(ct);
            return TatDashboardView.Of(await data.GetAsync(fresh, ct), TatDashboardView.ReachOf(scope, await ScopeFilter.SectorUnitsAsync(HttpContext, ct)));
        }
        var ticks = await DashboardTypeAccess.ReadAsync(HttpContext.RequestServices, host.System, log, ct);
        if (!ticks.Has(type, DashboardTypeAccess.Tat)) return null;
        var me = UserId.Trim();
        var set = await data.GetAsync(fresh, ct);
        // Only its own module's cases: an assessment agency's ID never matches an incentive application's agency.
        set = set with { Cases = set.Cases.Where(c => Mine().Contains(c.Module)).ToList() };
        return DashboardTypeAccess.IsOrganisation(type)
            ? TatDashboardView.ForAgency(set, me, DashboardTypeAccess.OptionOf(ticks, host.System, type, DashboardTypeAccess.Tat) == DashboardTypeAccess.Own,
                await DashboardReach.ShowsAllAsync(HttpContext, ct))
            : TatDashboardView.ForPerson(set, me);
    }

    /// <summary>The filter within this portal's modules (the Consultancy portal: the handholding only; Surveillance: the surveillance); null for another portal's module.</summary>
    private TatDashboardFilter? Own(TatDashboardFilter f)
    {
        var mine = Mine();
        if (mine.Count == TatDashboardData.Modules.Count) return f;
        if (f.Module is null) return f with { Module = mine[0] };
        return mine.Contains(f.Module, StringComparer.OrdinalIgnoreCase) ? f : null;
    }

    private static string? Module(string? v) => v is null ? null : TatDashboardData.Modules.FirstOrDefault(m => string.Equals(m, v, StringComparison.OrdinalIgnoreCase));

    /// <summary>The page's filters checked; null with the problem when one is invalid.</summary>
    internal static TatDashboardFilter? Filter(string? module, string? level, string? state, string? owner, DateOnly? from, DateOnly? to, out string? problem)
    {
        problem = null;
        if (Blank(module) is { } m && Module(m) is null) { problem = "Invalid module."; return null; }
        if (Blank(level) is { Length: > 50 }) { problem = "Invalid level."; return null; }
        if (Blank(state) is { } s && NeftController.NormaliseState(s) is null) { problem = "Invalid state."; return null; }
        if (Blank(owner) is { } o && !TatDashboardOwners.Types.Contains(o)) { problem = "Invalid owner."; return null; }
        if (from is not null && to is not null && from > to) { problem = "The 'from' date is after the 'to' date."; return null; }
        return new TatDashboardFilter(Module(Blank(module)), Blank(level), NeftController.NormaliseState(Blank(state)), Blank(owner), from, to, null);
    }

    /// <summary>The user's states (null = all India): the owner login's DashboardStates within its login scope.</summary>
    private async Task<IReadOnlyList<string>?> ScopeAsync(CancellationToken ct)
    {
        // An agency and its people: their cases wherever the units are (ReachAsync).
        if (CurrentUser.RoleId == (int)UserRole.Admin || PeopleType is not null) return null;
        var row = await TatDashboardAccess.ReadAsync(db, UserId, CurrentUser.RoleId, log, ct);
        var scope = await HttpContext.LoginScopeAsync(ct);
        return TatDashboardAccess.States(CurrentUser.RoleId, row?.DashboardStates, scope.StateCodes);
    }

    private static string StateName(string code) => DashboardFilters.States.TryGetValue(code, out var n) ? n : code;

    private static IReadOnlyList<string>? ScopeNames(IReadOnlyList<string>? scope) =>
        scope?.Where(c => c != "-").Select(StateName).Order(StringComparer.Ordinal).ToList();

    /// <summary>The filters' choices: the modules, and the levels / schemes and states that have cases in the user's states.</summary>
    private static Options OptionsOf(TatDashboardSet set, IReadOnlyList<string>? scope, IReadOnlyList<string> modules)
    {
        var mine = set.Cases.Where(new TatDashboardFilter(null, null, null, null, null, null, scope).Matches)
            .Where(c => modules.Contains(c.Module, StringComparer.OrdinalIgnoreCase)).ToList();
        var levels = mine.GroupBy(c => (c.Module, Level: c.Level.ToUpperInvariant()))
            .Select(g => new Option(g.First().Level, g.Key.Module == TatDashboardData.Incentives ? g.First().LevelName : LevelRegistry.NameOf(g.First().Level), g.Key.Module))
            .Where(o => o.Code.Length > 0)
            .OrderBy(o => TatDashboardData.Modules.ToList().IndexOf(o.Module!)).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var states = mine.Select(c => NeftController.NormaliseState(c.StateCode)).Where(c => c is not null).Select(c => c!).Distinct()
            .Select(c => new Option(c, StateName(c))).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var owners = modules.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(m => m, TatDashboardOwners.TypesOf, StringComparer.OrdinalIgnoreCase);
        var combos = mine.Select(c => (c.Module, Level: c.Level.Trim(), State: NeftController.NormaliseState(c.StateCode)))
            .Where(c => c.Level.Length > 0 && c.State is not null).Distinct().Select(c => new Combo(c.Module, c.Level, c.State!)).ToList();
        return new Options(modules, levels, states, TatDashboardOwners.Types.Where(t => owners.Values.Any(v => v.Contains(t))).ToList(), TatDashboardSummary.AgeBuckets)
        {
            OwnersByModule = owners,
            Combos = combos,
        };
    }
}
