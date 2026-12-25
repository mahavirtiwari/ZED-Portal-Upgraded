using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-25 (the user: "respective users can see their respective analytics ... Similarly for MIS also"): what of the MIS a Master Admin
/// sees (the Admin, Ministry, MSME DFO and Dashboard Admin see the whole programme): the indicators of its own module, counted over the
/// units of its scope (sector, levels, and its own agencies unless "Show all agencies" is allowed and ticked). A target is the
/// whole programme's: beside a part of it there is no target, percentage or colour, only what was achieved.
/// </summary>
public sealed class MisReach
{
    private readonly string module;
    private readonly string? userId;
    private readonly LoginScope scope;
    private readonly IReadOnlySet<string>? units;
    private readonly IReadOnlySet<string>? agencyUnits;

    internal MisReach(string module, string? userId, LoginScope scope, IReadOnlySet<string>? units, IReadOnlySet<string>? agencyUnits)
    {
        (this.module, this.userId, this.scope, this.units, this.agencyUnits) = (module, userId, scope, units, agencyUnits);
    }

    /// <summary>The figures are of a part of the module's cases (its own agencies, one sector or some levels).</summary>
    public bool Partial => scope.OneSector is not null || scope.Levels.Count > 0 || scope.Agencies.Count > 0;

    /// <summary>Which counts these are (the kept ones, <see cref="MisData"/>).</summary>
    internal string Key => string.Join('|', module, scope.OneSector, string.Join(',', scope.Levels.Order(StringComparer.Ordinal)),
        scope.OwnAgenciesOnly, string.Join(',', scope.Agencies.Order(StringComparer.Ordinal)));

    /// <summary>The signed-in login's reach; null = the whole programme.</summary>
    public static async Task<MisReach?> ForAsync(HttpContext http, ZedUser user, CancellationToken ct)
    {
        if (user.RoleId != (int)UserRole.MasterAdmin) return null;
        var module = http.RequestServices.GetRequiredService<PortalHost>().System switch
        {
            PortalSystem.Consultancy => TatDashboardData.Handholding,
            PortalSystem.Surveillance => TatDashboardData.Surveillance,
            _ => IncentivesAdmins.Is(user) ? TatDashboardData.Incentives : TatDashboardData.Assessment,
        };
        var (scope, _, agencyUnits) = await ScopeFilter.ForAsync(http, ct);
        // The states are the page's own filter (MisAccess.ScopeAsync): here only the sector.
        return new MisReach(module, user.UserId, scope with { StateCodes = [] }, await ScopeFilter.SectorUnitsAsync(http, ct), agencyUnits);
    }

    private const string Fees = "fees-collected";
    private const string Expenditure = "expenditure";

    /// <summary>The module a measure counts; null = several (each module its own part).</summary>
    internal static string? ModuleOf(string code) =>
        code.StartsWith("handholding", StringComparison.OrdinalIgnoreCase) ? TatDashboardData.Handholding
        : code.StartsWith("surveillance", StringComparison.OrdinalIgnoreCase) ? TatDashboardData.Surveillance
        : code.StartsWith("incentive", StringComparison.OrdinalIgnoreCase) ? TatDashboardData.Incentives
        : code is Fees or Expenditure or MisMeasures.TatWithin ? null
        : TatDashboardData.Assessment;

    private static MisDatabase DatabaseOf(string module) => module switch
    {
        TatDashboardData.Handholding => MisDatabase.Consultancy,
        TatDashboardData.Surveillance => MisDatabase.Surveillance,
        _ => MisDatabase.Main,
    };

    /// <summary>The one level a measure counts ("certificates-silver", "bronze-conversion"); null = every level.</summary>
    private static string? LevelOf(string code) => code is "pledges" or "bronze-conversion" ? "Bronze"
        : LevelRegistry.Codes.FirstOrDefault(l => code.EndsWith("-" + l, StringComparison.OrdinalIgnoreCase));

    private bool Counts(string? code) => code is not null
        && (ModuleOf(code) is { } m ? m == module : module != TatDashboardData.Incentives || code == MisMeasures.TatWithin)
        && (LevelOf(code) is not { } level || scope.AllowsLevel(level));

    /// <summary>
    /// The indicators of the login: a counted one of its module, an owner-entered one beside them (its goal has a counted one of the
    /// module), and those the login itself is the owner of.
    /// </summary>
    public MisStore.Definitions Of(MisStore.Definitions defs)
    {
        var goals = defs.Indicators.Where(i => i.IsActive && i.Kind == MisKinds.System && Counts(i.Measure)).Select(i => i.GoalId).ToHashSet();
        var mine = defs.Owners.Where(o => userId is not null && string.Equals(o.UserId?.Trim(), userId.Trim(), StringComparison.OrdinalIgnoreCase)).Select(o => o.OwnerId).ToHashSet();
        return defs with
        {
            Indicators = defs.Indicators.Where(i => (i.OwnerId is { } o && mine.Contains(o)) || (i.Kind == MisKinds.System ? Counts(i.Measure) : goals.Contains(i.GoalId))).ToList(),
        };
    }

    /// <summary>The figure is the whole programme's, as its target: an owner-entered one, or a measure this login sees all of.</summary>
    public bool Whole(MisStore.IndicatorRow indicator)
    {
        if (indicator.Kind != MisKinds.System || indicator.Measure is not { } code || !Counts(code)) return true;
        return ModuleOf(code) is not null && scope.OneSector is null && scope.Agencies.Count == 0 && (scope.Levels.Count == 0 || LevelOf(code) is not null);
    }

    /// <summary>The targets that belong to the figures shown (<see cref="Whole"/>).</summary>
    public IReadOnlyList<MisStore.TargetRow> Targets(IEnumerable<MisStore.TargetRow> rows, MisStore.Definitions defs)
    {
        var whole = defs.Indicators.Where(Whole).Select(i => i.IndicatorId).ToHashSet();
        return rows.Where(r => whole.Contains(r.IndicatorId)).ToList();
    }

    internal bool Reads(MisMeasure measure, MisMeasurePart part) => part.Database == DatabaseOf(module);

    /// <summary>A record is one of the login's.</summary>
    internal bool Allows(MisMeasure measure, MisMeasures.UnitRow row)
    {
        var id = string.IsNullOrWhiteSpace(row.ZedId) ? row.BaseId : row.ZedId;
        if (!ScopeFilter.Allows(scope, units, id, row.Level)) return false;
        if (scope.Agencies.Count == 0) return true;
        return row.Agencies is { } named ? scope.OwnsApplication(LoginScope.Split(named).ToArray()) : ScopeFilter.Allows(scope, null, id, row.Level, agencyUnits);
    }

    /// <summary>The TAT dashboard's cases of the login (the "closed within TAT" measure).</summary>
    internal bool Allows(TatDashboardCase c) => c.Module == module && (TatDashboardView.ReachOf(scope, units)?.Invoke(c) ?? true);
}
