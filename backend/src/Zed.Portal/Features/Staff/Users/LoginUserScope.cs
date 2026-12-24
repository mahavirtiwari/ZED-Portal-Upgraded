using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-21 (the user, a Services-only Master Admin on zedv3 saw five Manufacturing agencies with their allotted counts: "If it is
/// service sector, only show service sector number"; standing rule: a login never sees or covers more than its scope): which
/// agencies (Consultant Organisations on Consultancy) and which of their assessors / consultants a login with a scope
/// (<see cref="LoginScope"/>: a sector, plant states, an operation admin's agencies) sees and manages, on all three portals.
/// <list type="bullet">
/// <item>An agency: inside the operation admin's agencies (as before); its sector (main and Surveillance: its own narrowed by its
/// creator, <see cref="UserSectorActivity.AgencySectorsAsync"/>; Consultancy: its own) is the login's sector or Both (not set = no
/// limit; "None" = serves no unit = outside); and, for a login limited to states, at least one of its states (AgencyUserStates;
/// none = every state, as FN_V4_AGENCY_COVERS) is among the login's.</item>
/// <item>An assessor / consultant / technical expert: its agency is inside, and its own sector (Users.SectorActivity; not set = no
/// limit) is the login's or Both.</item>
/// </list>
/// The levels of a level-limited login do not hide an agency: the levels an agency may be allotted are what its Master Admin turns
/// on and off on the same page. Unscoped logins see everything, exactly as before. Read once per request (HttpContext.Items).
/// </summary>
public sealed class LoginUserScope
{
    private static readonly object ItemKey = new();

    public LoginScope Scope { get; }

    private readonly bool byUnits;
    private readonly Dictionary<string, string> agencySectors;
    private readonly Dictionary<string, List<string>> agencyStates;
    private readonly Dictionary<string, PersonRow> people;

    private LoginUserScope(LoginScope scope, bool byUnits, Dictionary<string, string> agencySectors,
        Dictionary<string, List<string>> agencyStates, Dictionary<string, PersonRow> people)
    {
        Scope = scope;
        this.byUnits = byUnits;
        this.agencySectors = agencySectors;
        this.agencyStates = agencyStates;
        this.people = people;
    }

    /// <summary>For tests and unscoped logins: the scope with the given agency data.</summary>
    internal static LoginUserScope Of(LoginScope scope, IDictionary<string, string>? agencySectors = null,
        IDictionary<string, List<string>>? agencyStates = null, IEnumerable<PersonRow>? people = null) =>
        new(scope, scope.OneSector is not null || scope.StateCodes.Count > 0,
            new Dictionary<string, string>(agencySectors ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, List<string>>(agencyStates ?? new Dictionary<string, List<string>>(), StringComparer.OrdinalIgnoreCase),
            (people ?? []).Where(p => !string.IsNullOrWhiteSpace(p.UserId)).GroupBy(p => p.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase));

    public bool IsLimited => Scope.IsLimited;

    /// <summary>Whether a sector (Manufacturing, Services, Both, None; not set = no limit) overlaps the login's one sector.</summary>
    internal static bool Overlaps(string? loginSector, string? sector)
    {
        if (loginSector is null || string.IsNullOrWhiteSpace(sector)) return true;
        if (UserSectorActivity.IsNone(sector)) return false;
        return UserSectorActivity.Canonical(sector) is not { } s || s == UserSectorActivity.Both || s == loginSector;
    }

    /// <summary>Whether the login sees and manages the agency (Consultant Organisation).</summary>
    public bool AllowsAgency(string? agencyId)
    {
        if (!Scope.AllowsAgency(agencyId)) return false;
        if (!byUnits) return true;
        var id = agencyId?.Trim() ?? "";
        if (id.Length == 0) return true;
        if (!Overlaps(Scope.OneSector, agencySectors.GetValueOrDefault(id))) return false;
        if (Scope.StateCodes.Count == 0) return true;
        var names = Scope.StateNames;
        if (names.Count == 0) return false;
        return !agencyStates.TryGetValue(id, out var states) || states.Count == 0
            || states.Any(s => names.Contains(s, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether the login sees and manages an assessor / consultant: its agency (<paramref name="agencyId"/>, Users.CreatedBy) is
    /// inside and its own sector (<paramref name="ownSector"/> when the person is not in the list read) overlaps the login's.
    /// </summary>
    public bool AllowsPerson(string? userId, string? agencyId, string? ownSector = null)
    {
        if (!AllowsAgency(agencyId)) return false;
        if (Scope.OneSector is null) return true;
        var sector = userId is not null && people.TryGetValue(userId.Trim(), out var p) ? p.SectorActivity : ownSector;
        return Overlaps(Scope.OneSector, sector);
    }

    /// <summary>
    /// The agency's assessors / consultants the login sees (null when the login does not narrow them: the list's own count stands).
    /// </summary>
    public int? PeopleOf(string? agencyId)
    {
        if (Scope.OneSector is null || string.IsNullOrWhiteSpace(agencyId)) return null;
        var id = agencyId.Trim();
        return people.Values.Count(p => string.Equals(p.CreatedBy?.Trim(), id, StringComparison.OrdinalIgnoreCase) && Overlaps(Scope.OneSector, p.SectorActivity));
    }

    /// <summary>The agency's sector as this scope read it (main / Surveillance: narrowed by its creator); null when not read or not set.</summary>
    public string? AgencySector(string? agencyId) =>
        agencyId is null ? null : agencySectors.GetValueOrDefault(agencyId.Trim());

    /// <summary>
    /// 2026-12-21 (the user chose option B: a single-sector Master Admin must not stop the other sector's work; then "Block only
    /// service cases" for an agency serving only the login's sector too): the sector a Block of this login stops instead of blocking
    /// the agency's login (<see cref="AgencySectorStops"/>): always the login's one sector. Null: a full block (a login covering both
    /// sectors).
    /// </summary>
    public string? StopSectorOf(string? agencyId) => Scope.OneSector;

    public sealed class PersonRow
    {
        public string? UserId { get; init; }
        public string? CreatedBy { get; init; }
        public string? SectorActivity { get; init; }
    }

    public sealed class StateRow
    {
        public string? UserId { get; init; }
        public string? State { get; init; }
    }

    internal const string AgencyStatesSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(States)) AS State FROM dbo.AgencyUserStates " +
        "WHERE RoleId = 2 AND NULLIF(LTRIM(RTRIM(States)), '') IS NOT NULL;";

    internal const string PeopleSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, LTRIM(RTRIM(CreatedBy)) AS CreatedBy, SectorActivity FROM dbo.Users WHERE RoleId IN (3, 33);";

    internal const string EveryoneSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, RoleId, LTRIM(RTRIM(CreatedBy)) AS CreatedBy, SectorActivity FROM dbo.Users " +
        "WHERE RoleId IN (2, 3, 33) AND NULLIF(LTRIM(UserId), '') IS NOT NULL;";

    public sealed class LoginRow
    {
        public string? UserId { get; init; }
        public int RoleId { get; init; }
        public string? CreatedBy { get; init; }
        public string? SectorActivity { get; init; }
    }

    /// <summary>
    /// 2026-12-24 (Master Admin audit): the agencies and people of this portal the login sees, for the lists that hold only user IDs
    /// (ratings, feedback, registered phones); null for an unlimited login. Not readable: nobody rather than everybody.
    /// </summary>
    public async Task<IReadOnlySet<string>?> EveryoneAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        if (!byUnits && Scope.Agencies.Count == 0) return null;
        try
        {
            return (await db.QuerySqlAsync<LoginRow>(EveryoneSql, null, ct))
                .Where(r => !string.IsNullOrWhiteSpace(r.UserId)
                    && (r.RoleId == 2 ? AllowsAgency(r.UserId) : AllowsPerson(r.UserId, r.CreatedBy, r.SectorActivity)))
                .Select(r => r.UserId!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "The people of a limited login not read");
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The signed-in login's scope with the agencies' sectors and states it needs (read once per request).</summary>
    public static async Task<LoginUserScope> ForAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Items.TryGetValue(ItemKey, out var kept) && kept is LoginUserScope k) return k;
        var scope = await http.LoginScopeAsync(ct);
        LoginUserScope result;
        if (scope.OneSector is null && scope.StateCodes.Count == 0)
        {
            result = Of(scope);
        }
        else
        {
            var services = http.RequestServices;
            var db = services.GetRequiredService<ISqlExecutor>();
            var log = services.GetRequiredService<ILogger<LoginUserScope>>();
            var consultancy = services.GetService<PortalHost>()?.IsConsultancy() == true;
            var sectors = consultancy
                ? await UserSectorActivity.ByRoleAsync(db, (int)Zed.Core.Security.UserRole.Agency, log, ct)
                : (await UserSectorActivity.AgencySectorsAsync(db, log, ct))
                    .Where(p => (p.Value.Effective ?? p.Value.SectorActivity) is { Length: > 0 })
                    .ToDictionary(p => p.Key, p => (p.Value.Effective ?? p.Value.SectorActivity)!.Trim(), StringComparer.OrdinalIgnoreCase);
            var states = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (scope.StateCodes.Count > 0)
            {
                try
                {
                    foreach (var g in (await db.QuerySqlAsync<StateRow>(AgencyStatesSql, null, ct))
                                 .Where(r => !string.IsNullOrWhiteSpace(r.UserId) && !string.IsNullOrWhiteSpace(r.State))
                                 .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase))
                        states[g.Key] = g.Select(r => r.State!.Trim()).ToList();
                }
                catch (DbException ex)
                {
                    log.LogWarning(ex, "Agencies' states not read for a login limited to states: their states are not checked");
                }
            }
            IReadOnlyList<PersonRow> people = [];
            if (scope.OneSector is not null)
            {
                try
                {
                    people = await db.QuerySqlAsync<PersonRow>(PeopleSql, null, ct);
                }
                catch (DbException ex)
                {
                    log.LogWarning(ex, "Assessors' sectors not read for a sector-limited login: their own sector is not checked");
                }
            }
            result = Of(scope, sectors, states, people);
        }
        http.Items[ItemKey] = result;
        return result;
    }
}
