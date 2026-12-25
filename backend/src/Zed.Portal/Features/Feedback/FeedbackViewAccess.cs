using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using RC = Zed.Portal.Features.Ratings.RatingCatalog;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-09 (the user: "Feedback and rating is missing" in User Management's Dashboards ticks): who may <em>view</em> the feedback
/// answers and the ratings. 2026-12-11 (the user: "They can see only the permission granted for them ... design accordingly, module
/// wise", approved mock-up): both pages are split into module tabs (Certification, Handholding, Surveillance, Incentives) and every
/// login sees only its own module, scoped to its own people, on the portal it signs in on:
/// <list type="bullet">
/// <item>The Admin: every module and every person (and only the Admin edits the forms, settings, weights and allotment).</item>
/// <item>A Dashboard Admin (RoleId 10): the modules ticked in User Management (dbo.Users.ScreenAccess 'main:feedback',
/// 'main:feedback-handholding', ...; NULL = every screen), within its states.</item>
/// <item>A Master Admin (RoleId 7) the Admin ticked (dbo.Users.DashboardAccess 'main:feedback' / 'main:ratings' on its own portal's
/// database): its portal's module only (the main portal: Certification; an Incentives Master Admin: Incentives; the Consultancy and
/// Surveillance portals: Handholding and Surveillance), within its states; an Operation Admin the same when its owner ticked the
/// screen for it, within its own states and agencies.</item>
/// <item>The people the Admin switched on per type in User Management (V4Settings <see cref="PeopleSetting"/> of the portal):
/// an agency or organisation sees itself and its own assessors / consultants; an assessor or consultant only itself. Feedback
/// stays anonymous to them: no unit name, ZED ID or state.</item>
/// </list>
/// The rule is enforced by the APIs (<see cref="ScopeAsync"/>); the menu only follows it.
/// </summary>
public static class FeedbackViewAccess
{
    public const string FeedbackSubRole = "FeedbackView";
    public const string RatingsSubRole = "RatingsView";

    public const string FeedbackRoute = "/staff/settings/feedback";
    public const string RatingsRoute = "/staff/settings/ratings";

    /// <summary>The view APIs (the controllers check the rest stays Admin only).</summary>
    public const string FeedbackApi = "/api/staff/feedback/responses";
    public const string RatingsApi = "/api/staff/ratings/admin";
    public const string RatingsCardApi = "/api/staff/ratings/card";

    /// <summary>The two pages (<see cref="ScopeAsync"/>'s kind and the people switches' suffix).</summary>
    public const string KindFeedback = "feedback";
    public const string KindRatings = "ratings";

    public static string StoredOf(string key) => DashboardScreens.KeyOf(PortalSystem.Main) + ":" + key;

    public static bool HasTick(string? dashboardAccess, string key) => DashboardScreens.Parse(dashboardAccess)?.Contains(StoredOf(key)) ?? false;

    // ------------------------------------------------------------------ modules

    /// <summary>The module tabs in the pages' order.</summary>
    public static readonly IReadOnlyList<string> Modules =
        [FeedbackModules.Certification, FeedbackModules.Handholding, FeedbackModules.Surveillance, FeedbackModules.Incentives];

    public static bool IsModule(string? module) => module is not null && Modules.Contains(module);

    /// <summary>The portal whose people a module rates (RatingScores.EntitySystem, FeedbackSubjects.SubjectSystem).</summary>
    public static string SystemOf(string module) => module switch
    {
        FeedbackModules.Handholding => RC.Consultancy,
        FeedbackModules.Surveillance => RC.Surveillance,
        _ => RC.Main,
    };

    /// <summary>The rated types of a module's leaderboard (the agencies, their people and the Master Admin's operation admins).</summary>
    public static IReadOnlyList<string> RatingTypesOf(string module) => module switch
    {
        FeedbackModules.Handholding => [RC.ConsultantOrganisation, RC.Consultant, RC.OperationAdmin],
        FeedbackModules.Incentives => [RC.IncentiveAgency, RC.VerificationOfficer, RC.OperationAdmin],
        _ => [RC.AssessmentAgency, RC.Assessor, RC.OperationAdmin],
    };

    /// <summary>The module of a rated entity (an operation admin of main: <paramref name="incentivesAdmin"/> tells which).</summary>
    public static string? ModuleOfRated(string type, string system, bool incentivesAdmin = false) => (type, system) switch
    {
        (RC.IncentiveAgency or RC.VerificationOfficer, RC.Main) => FeedbackModules.Incentives,
        (RC.OperationAdmin, RC.Main) => incentivesAdmin ? FeedbackModules.Incentives : FeedbackModules.Certification,
        (RC.AssessmentAgency or RC.Assessor, RC.Main) => FeedbackModules.Certification,
        (RC.ConsultantOrganisation or RC.Consultant or RC.OperationAdmin, RC.Consultancy) => FeedbackModules.Handholding,
        (RC.AssessmentAgency or RC.Assessor or RC.OperationAdmin, RC.Surveillance) => FeedbackModules.Surveillance,
        _ => null,
    };

    /// <summary>The Feedback subject kinds of a module (who its feedback is about).</summary>
    public static IReadOnlyList<string> SubjectKindsOf(string module) => module switch
    {
        FeedbackModules.Handholding => [FeedbackSubjectKinds.ConsultantOrganisation, FeedbackSubjectKinds.Consultant],
        FeedbackModules.Surveillance => [FeedbackSubjectKinds.SurveillanceAgency, FeedbackSubjectKinds.SurveillanceAssessor],
        FeedbackModules.Incentives => [FeedbackSubjectKinds.IncentiveAgency, FeedbackSubjectKinds.VerificationOfficer],
        _ => [FeedbackSubjectKinds.AssessmentAgency, FeedbackSubjectKinds.Assessor],
    };

    /// <summary>The Dashboard Admin's tick of a module's page (the Certification one keeps the 2026-12-09 key).</summary>
    public static string ScreenKeyOf(string kind, string module) => DashboardScreens.ModuleKey(kind, module);

    /// <summary>The module of a portal's Master Admin (and its Operation Admins).</summary>
    public static string ModuleOfMasterAdmin(PortalSystem system, bool incentivesOnly) => system switch
    {
        PortalSystem.Consultancy => FeedbackModules.Handholding,
        PortalSystem.Surveillance => FeedbackModules.Surveillance,
        _ => incentivesOnly ? FeedbackModules.Incentives : FeedbackModules.Certification,
    };

    // ------------------------------------------------------------------ people (per type, User Management)

    /// <summary>The V4Settings key (each portal its own) of the types the Admin switched on: "AssessmentAgency:feedback,Assessor:ratings".</summary>
    public const string PeopleSetting = "Feedback.PeopleViews";

    /// <summary>The types of a portal's people, in User Management's order (on the Surveillance portal the agencies and assessors are
    /// its surveillance agencies and surveillance assessors).</summary>
    public static IReadOnlyList<string> PeopleTypesOf(PortalSystem system) => system switch
    {
        PortalSystem.Consultancy => [RC.ConsultantOrganisation, RC.Consultant],
        PortalSystem.Surveillance => [RC.AssessmentAgency, RC.Assessor],
        _ => [RC.AssessmentAgency, RC.Assessor, RC.IncentiveAgency, RC.VerificationOfficer],
    };

    /// <summary>The module of a portal's people type.</summary>
    public static string ModuleOfPeople(PortalSystem system, string type) => system switch
    {
        PortalSystem.Consultancy => FeedbackModules.Handholding,
        PortalSystem.Surveillance => FeedbackModules.Surveillance,
        _ => type is RC.IncentiveAgency or RC.VerificationOfficer ? FeedbackModules.Incentives : FeedbackModules.Certification,
    };

    /// <summary>Whether a people type is the organisation (sees its team) rather than a person (sees only itself).</summary>
    public static bool IsOrganisation(string type) =>
        type is RC.AssessmentAgency or RC.ConsultantOrganisation or RC.IncentiveAgency;

    /// <summary>The stored "type:kind" entries.</summary>
    public static IReadOnlySet<string> ParsePeople(string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool PeopleHave(string? stored, string type, string kind) => ParsePeople(stored).Contains(type + ":" + kind);

    /// <summary>The people type of an agency or assessor login on this portal; null for other logins.</summary>
    public static string? PeopleTypeOf(ZedUser user, PortalSystem system) => PeopleTypeOf(user.RoleId, user.SubRoles ?? [], system);

    /// <summary>The people type of a role with its sub-roles (an incentive agency and its officers carry SchemeDesktop / SchemeOnsite).</summary>
    public static string? PeopleTypeOf(int roleId, IReadOnlyCollection<string> subRoles, PortalSystem system)
    {
        var scheme = system == PortalSystem.Main && (subRoles.Contains(IncentiveAgencies.DesktopSubRole) || subRoles.Contains(IncentiveAgencies.OnsiteSubRole));
        return roleId switch
        {
            (int)UserRole.Agency => system == PortalSystem.Consultancy ? RC.ConsultantOrganisation
                : scheme ? RC.IncentiveAgency : RC.AssessmentAgency,
            (int)UserRole.DesktopAssessor => system == PortalSystem.Consultancy ? RC.Consultant
                : scheme ? RC.VerificationOfficer : RC.Assessor,
            _ => null,
        };
    }

    // ------------------------------------------------------------------ sign-in sub-roles (the menu)

    /// <summary>
    /// The sign-in's sub-roles of a Master Admin the Admin ticked (on any portal since 2026-12-11: the Consultancy and Surveillance
    /// Master Admins' own DashboardAccess); an agency's or assessor's come from <see cref="PeopleSubRoles"/>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SubRolesAsync(ISqlExecutor db, PortalSystem system, string userId, int roleId, ILogger log, CancellationToken ct)
    {
        if (roleId != (int)UserRole.MasterAdmin || string.IsNullOrWhiteSpace(userId)) return [];
        var access = (await TatDashboardAccess.ReadAsync(db, userId, roleId, log, ct))?.DashboardAccess;
        var roles = new List<string>();
        if (HasTick(access, DashboardScreens.Feedback)) roles.Add(FeedbackSubRole);
        if (HasTick(access, DashboardScreens.Ratings)) roles.Add(RatingsSubRole);
        return roles;
    }

    /// <summary>An agency's or assessor's sub-roles from its type's switches (sub-users of an agency get none: no screen for them).</summary>
    public static IReadOnlyList<string> PeopleSubRoles(string? stored, string? peopleType)
    {
        if (peopleType is null) return [];
        var roles = new List<string>();
        if (PeopleHave(stored, peopleType, KindFeedback)) roles.Add(FeedbackSubRole);
        if (PeopleHave(stored, peopleType, KindRatings)) roles.Add(RatingsSubRole);
        return roles;
    }

    private static bool Sub(ZedUser user, string subRole, string route) =>
        (user.SubRoles ?? []).Contains(subRole, StringComparer.OrdinalIgnoreCase)
        && (!user.IsSubUser || (user.PermissionRoutes ?? []).Contains(route, StringComparer.OrdinalIgnoreCase));

    /// <summary>The feedback answers of some module (the APIs then narrow it with <see cref="ScopeAsync"/>).</summary>
    public static bool CanViewFeedback(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => Modules.Any(m => DashboardScreens.Has(user, PortalSystem.Main, ScreenKeyOf(KindFeedback, m))),
        (int)UserRole.MasterAdmin => Sub(user, FeedbackSubRole, FeedbackRoute),
        _ => false,
    };

    /// <summary>The ratings of some module.</summary>
    public static bool CanViewRatings(ZedUser user) => user.RoleId switch
    {
        (int)UserRole.Admin => true,
        (int)UserRole.SuperAdmin => Modules.Any(m => DashboardScreens.Has(user, PortalSystem.Main, ScreenKeyOf(KindRatings, m))),
        (int)UserRole.MasterAdmin => Sub(user, RatingsSubRole, RatingsRoute),
        _ => false,
    };

    /// <summary>The pages of a Master Admin's sub-roles (for an Incentives Master Admin's page list).</summary>
    public static IEnumerable<string> Routes(IReadOnlyCollection<string> subRoles)
    {
        if (subRoles.Contains(FeedbackSubRole, StringComparer.OrdinalIgnoreCase)) yield return FeedbackRoute;
        if (subRoles.Contains(RatingsSubRole, StringComparer.OrdinalIgnoreCase)) yield return RatingsRoute;
    }

    // ------------------------------------------------------------------ the scope of a request

    /// <summary>
    /// What a login sees of one module: <paramref name="People"/> null = everyone of the module, else these user IDs of the module's
    /// portal (<see cref="System"/>); <paramref name="OwnerOfOperationAdmins"/> a Master Admin's own operation admins only (null = all);
    /// <paramref name="StateCodes"/> the units' / people's LGD states (empty = all India; "-" = none); <paramref name="Anonymous"/> no unit
    /// name, ZED ID or state.
    /// </summary>
    public sealed record ModuleScope(string Module, IReadOnlySet<string>? People, string? OwnerOfOperationAdmins, IReadOnlyList<string> StateCodes,
        bool Anonymous, bool OperationAdmins)
    {
        public string System => SystemOf(Module);

        /// <summary>
        /// 2026-12-24 (Master Admin audit): the agencies and people a login limited to a sector or states sees in the lists of people (the
        /// ratings, the feedback's Agency / Person filter); null = as <see cref="People"/>. Its answers follow <see cref="Units"/>.
        /// </summary>
        public IReadOnlySet<string>? Listed { get; init; }

        /// <summary>2026-12-24: the units of the login's one sector (null = both) and its levels (empty = every level).</summary>
        public IReadOnlySet<string>? Units { get; init; }

        public IReadOnlyList<string> Levels { get; init; } = [];

        /// <summary>Whether a person or agency is in the login's lists of people.</summary>
        public bool Lists(string system, string? userId) =>
            AllowsPerson(system, userId) && (Listed is null || (!string.IsNullOrWhiteSpace(userId) && Listed.Contains(userId.Trim())));

        /// <summary>Whether an answer about a unit (and level) is inside the login's sector and levels.</summary>
        public bool AllowsUnit(string? zedId, string? level) =>
            Staff.Users.ScopeFilter.Has(Units, zedId) && (Levels.Count == 0 || new Staff.Users.LoginScope(null, Levels, []).AllowsLevel(level));

        public bool AllowsPerson(string system, string? userId) =>
            string.Equals(system, System, StringComparison.OrdinalIgnoreCase)
            && (People is null || (!string.IsNullOrWhiteSpace(userId) && People.Contains(userId.Trim())));
    }

    /// <summary>The modules a login sees on a page (none: refused), in the tabs' order.</summary>
    public sealed record ViewScope(IReadOnlyList<ModuleScope> Modules)
    {
        public static readonly ViewScope None = new([]);

        public bool Any => Modules.Count > 0;

        /// <summary>The chosen module's scope (none chosen: the first), or null when the login does not have it.</summary>
        public ModuleScope? Of(string? module) =>
            string.IsNullOrWhiteSpace(module) ? Modules.FirstOrDefault() : Modules.FirstOrDefault(m => string.Equals(m.Module, module.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The LGD codes as Msme.StateId (an int: "09" is 9); "-" (no state) and anything else not a number are left out.</summary>
    public static int[] StateIds(IReadOnlyList<string> codes) =>
        codes.Select(c => int.TryParse(c.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToArray();

    /// <summary>An organisation's team (active or not: their past feedback stays theirs).</summary>
    public const string TeamSql =
        "SELECT LTRIM(RTRIM(UserId)) FROM dbo.Users WHERE RoleId = 3 AND LTRIM(RTRIM(CreatedBy)) IN @Owners AND NULLIF(LTRIM(UserId), '') IS NOT NULL;";

    /// <summary>
    /// The scope of the signed-in login on a page (<paramref name="kind"/> <see cref="KindFeedback"/> or <see cref="KindRatings"/>), read
    /// from the login, its sub-roles, its login scope and, for agencies and assessors, the portal's people switches (read live, so
    /// switching a type off closes the pages at once).
    /// </summary>
    public static async Task<ViewScope> ScopeAsync(HttpContext http, ZedUser user, string kind, CancellationToken ct)
    {
        var services = http.RequestServices;
        var system = services.GetRequiredService<PortalHost>().System;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(FeedbackViewAccess));
        switch (user.RoleId)
        {
            case (int)UserRole.Admin:
                return new ViewScope(Modules.Select(m => new ModuleScope(m, null, null, [], false, true)).ToList());
            case (int)UserRole.SuperAdmin:
            {
                var states = (await http.LoginScopeAsync(ct)).StateCodes;
                var units = await Staff.Users.ScopeFilter.SectorUnitsAsync(http, ct);
                return new ViewScope(Modules.Where(m => DashboardScreens.Has(user, PortalSystem.Main, ScreenKeyOf(kind, m)))
                    .Select(m => new ModuleScope(m, null, null, states, false, true) { Units = units }).ToList());
            }
            case (int)UserRole.MasterAdmin:
            {
                var allowed = kind == KindFeedback ? CanViewFeedback(user) : CanViewRatings(user);
                if (!allowed) return ViewScope.None;
                var scope = await http.LoginScopeAsync(ct);
                var module = ModuleOfMasterAdmin(system, user.HasSubRole(IncentivesAdmins.SubRole));
                IReadOnlySet<string>? people = null;
                // An operation admin limited to some assessment agencies: those agencies and their assessors.
                if (scope.Agencies.Count > 0)
                    people = await TeamAsync(services.GetRequiredService<ISqlExecutor>(), scope.Agencies, log, ct);
                // 2026-12-25 (own dashboards): a Master Admin's own agencies first; its own operation admins stay with them.
                if (people is not null && scope.OwnAgenciesOnly)
                    people = people.Concat((await Ratings.RatingsViewScope.OperationAdminsAsync(services, SystemOf(module), log, ct)).Values
                        .Where(o => string.Equals(o.OwnerUserId?.Trim(), user.UserId.Trim(), StringComparison.OrdinalIgnoreCase)).Select(o => o.UserId.Trim()))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                // 2026-12-24 (Master Admin audit): one limited to a sector, states or levels: the people its lists show and its units' answers.
                var listed = module == FeedbackModules.Incentives ? null
                    : await (await Staff.Users.LoginUserScope.ForAsync(http, ct)).EveryoneAsync(services.GetRequiredService<ISqlExecutor>(), log, ct);
                return new ViewScope([new ModuleScope(module, people, user.UserId.Trim(), scope.StateCodes, false, people is null || scope.OwnAgenciesOnly)
                {
                    Listed = listed, Units = await Staff.Users.ScopeFilter.SectorUnitsAsync(http, ct), Levels = module == FeedbackModules.Incentives ? [] : scope.Levels,
                }]);
            }
            case (int)UserRole.Agency or (int)UserRole.DesktopAssessor when !user.IsSubUser:
            {
                if (PeopleTypeOf(user, system) is not { } type) return ViewScope.None;
                var stored = await services.GetRequiredService<IPortalSettings>().GetAsync(PeopleSetting, ct);
                if (!PeopleHave(stored, type, kind)) return ViewScope.None;
                var me = user.UserId.Trim();
                IReadOnlySet<string> people = IsOrganisation(type)
                    ? await TeamAsync(services.GetRequiredService<ISqlExecutor>(), [me], log, ct)
                    : new HashSet<string>([me], StringComparer.OrdinalIgnoreCase);
                return new ViewScope([new ModuleScope(ModuleOfPeople(system, type), people, null, [], true, false)]);
            }
            default:
                return ViewScope.None;
        }
    }

    /// <summary>The organisations and their assessors / consultants (this portal's logins).</summary>
    public static async Task<IReadOnlySet<string>> TeamAsync(ISqlExecutor db, IReadOnlyCollection<string> owners, ILogger log, CancellationToken ct)
    {
        var set = new HashSet<string>(owners.Select(o => o.Trim()), StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var id in await db.QuerySqlAsync<string>(TeamSql, new { Owners = set.ToArray() }, ct))
                if (!string.IsNullOrWhiteSpace(id)) set.Add(id.Trim());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Feedback views: the team of {Owners} could not be read; only the organisation is shown", string.Join(',', set));
        }
        return set;
    }

    /// <summary>The 403 of a view the login does not have.</summary>
    public static ObjectResult Refused() =>
        new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
}
