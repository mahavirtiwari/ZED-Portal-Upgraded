using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using static Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// 2026-12-09 (approved Financial dashboard; the user: "I want to add financial dashboard also and will be decided in admin login. Where
/// Filters will be there and module wise reimbursements, subsidies, incentives etc. will be there."): the main portal's Financial
/// dashboard — headline cards, module-wise bars, month by month, top states, pending payouts by age, every figure opening its cases —
/// and Admin → Settings → Financial dashboard (<see cref="Settings"/>, <see cref="Save"/>). The dashboard only reads; who sees what:
/// <see cref="FinancialDashboardAccess"/>.
/// <para>2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): module tabs
/// (<see cref="FinancialDashboardTabs"/>); the API reads and returns only the tabs the login may see (<c>?tab=</c> one of them, or "all").
/// Served on the Consultancy and Surveillance portals too, for their Master Admins' Handholding / Surveillance tab: the Admin's settings
/// are then read from the main database (its read-only connection, as the MIS dashboard there).</para>
/// </summary>
[Route(FinancialDashboardAccess.Api)]
// 2026-12-12 (approved Dashboards panel): an assessment agency or a consultant organisation too, its own payouts.
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator, UserRole.Agency)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class FinancialDashboardController(ISqlExecutor db, FinancialDashboardData data, IPortalSettings portalSettings, SchemeStore schemes,
    PortalHost host, ILogger<FinancialDashboardController> log) : StaffApiController
{
    public sealed record Option(string Code, string Name);

    public sealed record ModuleOption(string Key, string Label, string Kind);

    public sealed record Options(IReadOnlyList<Option> Years, IReadOnlyList<ModuleOption> Modules, IReadOnlyList<Option> States, IReadOnlyList<string> Districts,
        IReadOnlyList<string> Levels, IReadOnlyList<string> Sizes, IReadOnlyList<string> Genders, IReadOnlyList<string> Categories, IReadOnlyList<Option> Schemes);

    /// <param name="Fy">The year shown ("2026-27"), or "all".</param>
    /// <param name="Unit">The Admin's amount unit (lakh / crore / rupees); the amounts themselves are in rupees.</param>
    /// <param name="Panels">The cards and charts the Admin shows.</param>
    /// <param name="Kinds">The kinds of module this login sees (the Incentives Master Admin: reimbursements and incentives).</param>
    /// <param name="ScopeStates">The state names the login covers; null = all India.</param>
    /// <param name="Unavailable">Sources whose amounts could not be read now.</param>
    /// <param name="Tabs">2026-12-11: the module tabs this login may see, in order ("all" is offered when there are two or more).</param>
    /// <param name="Tab">The tab shown: one of <paramref name="Tabs"/>, or "all".</param>
    public sealed record DashboardResponse(DateTime GeneratedAt, string Fy, string? Period, string Measure, string Unit, IReadOnlyList<string> Panels,
        IReadOnlyList<string> Kinds, FinancialDashboardSummary.Summary Summary, Options Options, IReadOnlyList<string>? ScopeStates,
        IReadOnlyList<string> Unavailable, bool HideNames)
    {
        public IReadOnlyList<string> Tabs { get; init; } = [];
        public string Tab { get; init; } = FinancialDashboardTabs.AllTab;
    }

    /// <param name="Party">A payout's agency or consultant organisation; null when names are hidden.</param>
    public sealed record CaseRow(string ZedId, string? Unit, string Module, string Kind, string? Level, string? Scheme, string State, string? District,
        DateTime? Date, decimal Amount, decimal Sanctioned, decimal Paid, string Status, string? Party, int? Milestone);

    public sealed record CasesResponse(IReadOnlyList<CaseRow> Rows, int Total, int Shown, decimal Sum, bool HideNames);

    /// <summary>GET api/staff/financial-dashboard?tab=&amp;fy=&amp;period=&amp;measure=&amp;module=&amp;state=&amp;district=&amp;level=&amp;size=&amp;gender=&amp;category=&amp;scheme=&amp;fresh=</summary>
    [HttpGet]
    [OwnAgenciesFirst]
    public async Task<ActionResult<DashboardResponse>> Get([FromQuery] string? tab, [FromQuery] string? fy, [FromQuery] string? period, [FromQuery] string? measure,
        [FromQuery] string? module, [FromQuery] string? state, [FromQuery] string? district, [FromQuery] string? level, [FromQuery] string? size,
        [FromQuery] string? gender, [FromQuery] string? category, [FromQuery] string? scheme, [FromQuery] bool fresh, CancellationToken ct)
    {
        var tabs = await TabsAsync(ct);
        if (tabs.Count == 0) return Refused();
        if (Shown(tab, tabs) is not { } shown) return Blank(tab) is { } t && (t == FinancialDashboardTabs.AllTab || FinancialDashboardTabs.All.Contains(t)) ? Refused(t) : this.Problem400("Invalid tab.");
        var (catalogue, s) = await SettingsAsync(shown.Tabs, ct);
        if (FinancialDashboardSummary.Filter(fy, period, measure, module, state, district, level, size, gender, category, scheme, DefaultFy(s), out var problem) is not { } f)
            return this.Problem400(problem!);
        var scope = await ScopeAsync(shown.Tabs, ct);
        var set = await data.GetAsync(fresh, WantsPayouts(s, scope), scope.Tabs, ct);
        var summary = FinancialDashboardSummary.Build(set, catalogue, s, f, scope, DateTime.Now);
        return new DashboardResponse(set.GeneratedAt, f.Fy is { } y ? FyName(y) : AllYears, f.Period, f.Measure, s.Unit, s.Panels, scope.Kinds, summary,
            OptionsOf(set, catalogue, s, f, scope), scope.States?.Where(c => c != "-").Select(FinancialDashboardSummary.StateName).Order(StringComparer.Ordinal).ToList(),
            set.Unavailable, FinancialDashboardAccess.HidesNames(CurrentUser)) { Tabs = tabs, Tab = shown.Key };
    }

    /// <summary>GET api/staff/financial-dashboard/cases?(the page's filters)&amp;pickModule=&amp;kind=&amp;month=&amp;pickState=&amp;age=: the cases behind a figure.</summary>
    [HttpGet("cases")]
    [OwnAgenciesFirst]
    public async Task<ActionResult<CasesResponse>> Cases([FromQuery] string? tab, [FromQuery] string? fy, [FromQuery] string? period, [FromQuery] string? measure,
        [FromQuery] string? module, [FromQuery] string? state, [FromQuery] string? district, [FromQuery] string? level, [FromQuery] string? size,
        [FromQuery] string? gender, [FromQuery] string? category, [FromQuery] string? scheme, [FromQuery] string? pickModule, [FromQuery] string? kind,
        [FromQuery] string? month, [FromQuery] string? pickState, [FromQuery] string? age, CancellationToken ct)
    {
        var tabs = await TabsAsync(ct);
        if (tabs.Count == 0) return Refused();
        if (Shown(tab, tabs) is not { } shown) return Blank(tab) is { } t && (t == FinancialDashboardTabs.AllTab || FinancialDashboardTabs.All.Contains(t)) ? Refused(t) : this.Problem400("Invalid tab.");
        var (catalogue, s) = await SettingsAsync(shown.Tabs, ct);
        if (FinancialDashboardSummary.Filter(fy, period, measure, module, state, district, level, size, gender, category, scheme, DefaultFy(s), out var problem) is not { } f)
            return this.Problem400(problem!);
        if (Blank(pickModule) is { } pm && catalogue.All(d => d.Key != pm)) return this.Problem400("Invalid module.");
        if (Blank(kind) is { } k && !Kinds.Contains(k) && k is not ("total" or Pending)) return this.Problem400("Invalid kind.");
        if (Blank(age) is { } a && !FinancialDashboardSummary.AgeBands.Contains(a)) return this.Problem400("Invalid age.");
        if (Blank(month) is { Length: not 7 }) return this.Problem400("Invalid month.");
        if (Blank(pickState) is { } ps && ps != "-" && Neft.NeftController.NormaliseState(ps) is null) return this.Problem400("Invalid state.");
        var scope = await ScopeAsync(shown.Tabs, ct);
        var set = await data.GetAsync(false, WantsPayouts(s, scope), scope.Tabs, ct);
        var pick = new FinPick(Blank(pickModule), Blank(kind), Blank(month), Blank(pickState) is { } st && st != "-" ? Neft.NeftController.NormaliseState(st) : Blank(pickState), Blank(age));
        var (rows, total, sum) = FinancialDashboardSummary.Cases(set, catalogue, s, f, scope, pick, DateTime.Now);
        var hide = FinancialDashboardAccess.HidesNames(CurrentUser);
        var labels = catalogue.ToDictionary(d => d.Key, d => s.Of(d.Key)?.Label ?? d.DefaultLabel);
        var measureUsed = pick.Age is not null || pick.Kind == Pending ? Pending : f.Measure;
        return new CasesResponse(rows.Select(r => new CaseRow(r.Entry.ZedId, r.Entry.Unit, labels.GetValueOrDefault(r.Entry.Module, r.Entry.Module), r.Kind,
            r.Entry.Level, r.Entry.Scheme, FinancialDashboardSummary.StateName(r.Entry.StateCode ?? "-"), r.Entry.District, FinancialDashboardSummary.DateOf(r.Entry, measureUsed),
            r.Amount, r.Kind == Subsidy ? r.Amount : r.Entry.SanctionedAmount, r.Kind == Subsidy ? r.Amount : FinancialDashboardSummary.IsPaid(r.Entry, s) ? r.Entry.PaidAmount : 0,
            FinancialDashboardSummary.StatusOf(r.Entry, r.Kind, s), hide ? null : r.Entry.PartyName ?? r.Entry.PartyId, r.Entry.Milestone)).ToList(),
            total, rows.Count, sum, hide);
    }

    // ---- Admin → Settings → Financial dashboard ----

    public sealed record ModuleItem(string Key, string Kind, string DefaultLabel, string? Label, bool On, IReadOnlyList<string> Amounts, IReadOnlyList<string> Choices, int Order);

    public sealed record PanelItem(string Key, bool On);

    public sealed record SettingsResponse(IReadOnlyList<ModuleItem> Modules, IReadOnlyList<PanelItem> Panels, string Unit, string Period, string PaidWhen,
        IReadOnlyList<string> Units, IReadOnlyList<string> Periods, IReadOnlyList<string> PaidWhens);

    /// <summary>GET api/staff/financial-dashboard/settings (the Admin).</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<SettingsResponse>> Settings(CancellationToken ct)
    {
        if (!IsRole(UserRole.Admin) || host.System != PortalSystem.Main) return Refused();
        var (catalogue, s) = await SettingsAsync(FinancialDashboardTabs.All, ct);
        return SettingsOf(catalogue, s);
    }

    /// <summary>PUT api/staff/financial-dashboard/settings (the Admin).</summary>
    [HttpPut("settings")]
    public async Task<ActionResult<MessageResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        if (!IsRole(UserRole.Admin) || host.System != PortalSystem.Main) return Refused();
        var catalogue = await CatalogueAsync(ct);
        var (s, problem) = Validate(catalogue, req);
        if (s is null) return this.Problem400(problem!);
        try
        {
            await SaveAsync(portalSettings, s, ActorId, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            // 2026-12-13 (Admin audit follow-up): a clear answer, not a generic 500; the transaction saved nothing.
            log.LogError(ex, "Financial dashboard settings not saved by {UserId}", ActorId);
            return this.Problem400("The financial dashboard settings could not be saved (database error); nothing was changed. " +
                "Please try again, or report it with the time.");
        }
        log.LogInformation("Financial dashboard settings saved by {UserId}: {On} of {Count} modules on, {Panels} panels, unit {Unit}, period {Period}, paid when {PaidWhen}",
            ActorId, s.Modules.Count(m => m.On), s.Modules.Count, s.Panels.Count, s.Unit, s.Period, s.PaidWhen);
        return new MessageResponse("Financial dashboard settings saved.");
    }

    private static SettingsResponse SettingsOf(IReadOnlyList<ModuleDef> catalogue, FinSettings s) =>
        new(s.Modules.Select(m => catalogue.First(d => d.Key == m.Key)).Select(d =>
            {
                var m = s.Of(d.Key)!;
                return new ModuleItem(d.Key, d.Kind, d.DefaultLabel, m.Label, m.On, m.Amounts, d.Choices, m.Order);
            }).ToList(),
            FinancialDashboardSettings.Panels.Select(p => new PanelItem(p, s.Shows(p))).ToList(), s.Unit, s.Period, s.PaidWhen, Units, Periods, PaidWhens);

    // ---- helpers ----

    private async Task<IReadOnlyList<ModuleDef>> CatalogueAsync(CancellationToken ct)
    {
        IReadOnlyList<SchemeDefinition> all;
        try
        {
            all = await schemes.AllAsync(ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Financial dashboard: the incentive schemes are not readable (is migration 0105 applied?)");
            all = [];
        }
        return Catalogue(all.Select(d => (d.Code, d.Name)));
    }

    /// <summary>
    /// The catalogue and the Admin's settings. The incentive schemes (main's) are read only for the Incentives tab. On the Consultancy and
    /// Surveillance portals the settings are main's (Admin → Settings → Financial dashboard), through the read-only connection.
    /// </summary>
    private async Task<(IReadOnlyList<ModuleDef> Catalogue, FinSettings Settings)> SettingsAsync(IReadOnlyCollection<string> tabs, CancellationToken ct)
    {
        var catalogue = tabs.Contains(FinancialDashboardTabs.Incentives) ? await CatalogueAsync(ct) : Catalogue([]);
        var settings = portalSettings;
        if (host.System != PortalSystem.Main)
        {
            if (Zed.Portal.Features.Documents.SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Main) is { } main)
                settings = new PortalSettings(main, HttpContext.RequestServices.GetRequiredService<ILogger<PortalSettings>>());
            else
                log.LogWarning("Financial dashboard on the {System} portal: ConnectionStrings:Main is not configured, the default settings are used", host.System);
        }
        return (catalogue, await ReadAsync(settings, catalogue, ct));
    }

    /// <summary>The tab shown and the tabs it covers ("all": every tab of the login); null when <paramref name="tab"/> is not one of them.</summary>
    internal static (string Key, IReadOnlyList<string> Tabs)? Shown(string? tab, IReadOnlyList<string> tabs)
    {
        var t = Blank(tab)?.ToLowerInvariant();
        if (t is null) return tabs.Count > 1 ? (FinancialDashboardTabs.AllTab, tabs) : (tabs[0], tabs);
        if (t == FinancialDashboardTabs.AllTab) return (tabs.Count > 1 ? t : tabs[0], tabs);
        return tabs.Contains(t) ? (t, [t]) : null;
    }

    /// <summary>
    /// The login's tabs on this portal. 2026-12-12 (approved Dashboards panel): a Ministry login's and an MSME DFO's tabs, and whether an
    /// agency's type still has the dashboard, read live from its type's ticks (Users/DashboardTypeAccess).
    /// </summary>
    private async Task<IReadOnlyList<string>> TabsAsync(CancellationToken ct)
    {
        if (!FinancialDashboardAccess.HasTabTicks(RoleId) && !IsRole(UserRole.Agency)) return FinancialDashboardAccess.Tabs(CurrentUser, host.System);
        var type = DashboardTypeAccess.TypeOf(CurrentUser, host.System);
        var ticks = await DashboardTypeAccess.ReadAsync(HttpContext.RequestServices, host.System, log, ct);
        if (IsRole(UserRole.Agency)) return ticks.Has(type, DashboardTypeAccess.Financial) ? FinancialDashboardAccess.Tabs(CurrentUser, host.System) : [];
        return FinancialDashboardAccess.Tabs(CurrentUser, host.System, DashboardTypeAccess.FinancialTicksOf(ticks, type));
    }

    private static int? DefaultFy(FinSettings s)
    {
        var now = FyOf(DateTime.Today);
        return s.Period switch { PreviousFy => now - 1, AllYears => null, _ => now };
    }

    /// <summary>The payouts are read only while a payout module is on and the login may see payouts.</summary>
    private static bool WantsPayouts(FinSettings s, FinScope scope) =>
        scope.Kinds.Contains(Payout) && (s.Of(PayoutAgency)?.On == true || s.Of(PayoutConsultant)?.On == true);

    /// <summary>
    /// The login's states (null = all India) and levels: the Admin none; a Dashboard Admin or a Master Admin its dashboard states within
    /// its login scope (as the TAT dashboard); a Ministry login or an MSME DFO its login scope (a Ministry login's own state).
    /// </summary>
    private async Task<FinScope> ScopeAsync(IReadOnlyList<string> tabs, CancellationToken ct)
    {
        if (IsRole(UserRole.Admin)) return new FinScope(null, [], tabs);
        // 2026-12-12 (approved Dashboards panel): an agency's or organisation's own payouts, wherever its units are.
        if (IsRole(UserRole.Agency)) return new FinScope(null, [], tabs) { Party = UserId.Trim() };
        var scope = await HttpContext.LoginScopeAsync(ct);
        IReadOnlyList<string>? states;
        if (IsRole(UserRole.SuperAdmin, UserRole.MasterAdmin))
        {
            var row = await TatDashboardAccess.ReadAsync(db, UserId, RoleId, log, ct);
            states = TatDashboardAccess.States(RoleId, row?.DashboardStates, scope.StateCodes);
        }
        else
        {
            var own = TatDashboardAccess.Normalised(scope.StateCodes);
            states = scope.StateCodes.Count == 0 ? null : own.Count == 0 ? ["-"] : own;
        }
        var levels = scope.Levels.Select(l => LoginScope.BaseLevel(l) ?? l).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new FinScope(states, levels, tabs) { Units = await ScopeFilter.SectorUnitsAsync(HttpContext, ct), Reach = await ReachAsync(scope, ct) };
    }

    /// <summary>The scheme applications an incentive verification agency has (desktop or onsite).</summary>
    internal const string IncentiveAgenciesSql =
        "SELECT CAST(Id AS bigint) AS Id, LTRIM(RTRIM(CertificationBodyUserId)) AS Desktop, LTRIM(RTRIM(OnsiteAgencyId)) AS Onsite FROM dbo.FinancialAssistance " +
        "WHERE SchemeCode IS NOT NULL AND (NULLIF(LTRIM(RTRIM(CertificationBodyUserId)), '') IS NOT NULL OR NULLIF(LTRIM(RTRIM(OnsiteAgencyId)), '') IS NOT NULL);";

    public sealed record IncentiveAgencyRow(long Id, string? Desktop, string? Onsite);

    /// <summary>
    /// 2026-12-25 (the user: a Master Admin sees "their Users dashboard only"): the amounts of the login's agencies. A payout: the agency
    /// paid; a fee or subsidy: the application's agency (<see cref="ScopedUnits.AgencyUnitsAsync"/>); an incentive: the incentive agency that
    /// verifies the application, when it has one (Financial Assistance and Technology Upgradation claims have none: always shown).
    /// </summary>
    private async Task<Func<FinEntry, bool>?> ReachAsync(LoginScope scope, CancellationToken ct)
    {
        if (scope.Agencies.Count == 0) return null;
        var units = await HttpContext.RequestServices.GetRequiredService<ScopedUnits>().AgencyUnitsAsync(scope, ct);
        var others = new HashSet<long>();
        var incentives = scope.OwnAgenciesOnly && IncentivesAdmins.Is(CurrentUser);
        if (incentives)
            others = (await db.QuerySqlAsync<IncentiveAgencyRow>(IncentiveAgenciesSql, null, ct))
                .Where(r => !scope.OwnsApplication(r.Desktop, r.Onsite)).Select(r => r.Id).ToHashSet();
        return e => e.PartyId is { Length: > 0 } party ? scope.AllowsAgency(party)
            : incentives ? e.Scheme is null || !others.Contains(e.Id)
            : ScopeFilter.Allows(LoginScope.None, null, e.ZedId, e.Level, units);
    }

    /// <summary>
    /// The drop-downs' choices. 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): each list holds
    /// the values of the entries that fit the filters chosen above it on the page (Module, State, District, Level, Size, Gender, Category,
    /// then Scheme), so a module's levels and schemes only; the page clears a chosen value that is no longer listed.
    /// </summary>
    internal static Options OptionsOf(FinSet set, IReadOnlyList<ModuleDef> catalogue, FinSettings s, FinFilter f, FinScope scope)
    {
        var none = new FinFilter(null, null, f.Measure, null, null, null, null, null, null, null, null);
        var mine = FinancialDashboardSummary.Visible(set, catalogue, s, none, scope).Select(v => v.Entry).ToList();
        List<FinEntry> Under(FinFilter parents) => FinancialDashboardSummary.Visible(set, catalogue, s, parents, scope).Select(v => v.Entry).ToList();
        static List<string> Distinct(IEnumerable<string?> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        // A chosen value that is not in its own list (its parent changed) does not narrow the lists below it: the page clears it.
        static string? Fits(string? value, IEnumerable<string> list) =>
            value is not null && list.Any(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase)) ? value : null;
        var thisFy = FyOf(DateTime.Today);
        var years = mine.SelectMany(e => new[] { e.SanctionedOn, e.PaidOn }).Where(d => d is not null).Select(d => FyOf(d!.Value))
            .Append(thisFy).Append(thisFy - 1).Distinct().OrderByDescending(y => y).Select(y => new Option(FyName(y), FyName(y))).ToList();
        var labels = catalogue.ToDictionary(d => d.Key, d => s.Of(d.Key)?.Label ?? d.DefaultLabel);
        var modules = s.Modules.Where(m => m.On).Select(m => catalogue.First(d => d.Key == m.Key)).Where(d => scope.Shows(d.Key))
            .Select(d => new ModuleOption(d.Key, labels[d.Key], d.Kind)).ToList();
        var p = none with { Module = Fits(f.Module, modules.Select(m => m.Key)) };
        var states = Under(p).Select(e => e.StateCode).Where(c => c is not null).Select(c => c!).Distinct()
            .Select(c => new Option(c, FinancialDashboardSummary.StateName(c))).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        p = p with { State = Fits(f.State, states.Select(o => o.Code)) };
        var districts = Distinct(Under(p).Select(e => e.District));
        p = p with { District = Fits(f.District, districts) };
        var levels = Distinct(Under(p).Select(e => e.Level));
        p = p with { Level = Fits(f.Level, levels) };
        var sizes = Distinct(Under(p).Select(e => e.Size));
        p = p with { Size = Fits(f.Size, sizes) };
        var genders = Distinct(Under(p).Select(e => e.Gender));
        p = p with { Gender = Fits(f.Gender, genders) };
        var categories = Distinct(Under(p).Select(e => e.Category));
        p = p with { Category = Fits(f.Category, categories) };
        var schemeNames = catalogue.Where(d => d.Scheme is not null).ToDictionary(d => d.Scheme!.ToUpperInvariant(), d => labels[d.Key]);
        var schemeOptions = Under(p).Select(e => e.Scheme).Where(c => c is not null).Select(c => c!).Distinct()
            .Select(c => new Option(c, schemeNames.GetValueOrDefault(c) ?? (BuiltInOf(c) is { } b ? labels[b] : c))).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new Options(years, modules, states, districts, levels, sizes, genders, categories, schemeOptions);
    }

    private ObjectResult Refused(string? tab = null)
    {
        log.LogInformation("Financial dashboard{Tab} refused to {UserId} (role {RoleId}) on the {System} portal", tab is null ? "" : " tab " + tab, ActorId, RoleId, host.System);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
