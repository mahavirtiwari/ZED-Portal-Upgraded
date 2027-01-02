using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Ratings;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Linkage;

/// <summary>
/// 2026-12-05 (the product owner: Master Admin and Operation Admin "have to search in new tabs for assessor/consultant etc, linkages
/// with their respective organisation"; the coordinator's side panel and global search were accepted): who belongs to which
/// organisation, on the three staff portals, in the History-style side panel of the staff pages.
/// <list type="bullet">
/// <item><c>search</c>: "Find anyone" in the staff header: assessors, consultants, technical experts, agencies / consultant
/// organisations (ID, name, SPOC, e-mail, mobile, PAN) and MSMEs (ZED ID, names, e-mail, mobile, PAN).</item>
/// <item><c>users/{id}</c>: a person (organisation, levels, sectors, states, open cases, busy days, rating, linkage history) or an
/// organisation (contact, purchase orders, its people, open cases by status with each status's newest cases, states and sectors).</item>
/// <item><c>users/{id}/cases?q=</c>: 2026-12-22, "Find a case" in an organisation's panel (ZED ID or unit name).</item>
/// <item><c>msme/{zedId}</c>: a unit and its cases with their organisation and people.</item>
/// <item><c>tree</c>: the Organisation tree tab of the Users pages: each organisation with its people and their open cases.</item>
/// </list>
/// The same checks as the agency / assessor pages: the Master Admin only (an Incentives Master Admin is refused by
/// <see cref="IncentivesAdminFilter"/>), an operation admin only with the "Agencies and their assessors" screen
/// (<see cref="SubUsers.SubUserPermissions"/>), and an operation admin's scope (<see cref="LoginScope"/>): its agencies, plant
/// states and levels narrow the organisations, people, units and cases shown. 2026-12-24 (Master Admin audit): so does a sector: the
/// organisations and people of the Agencies / Assessors lists (<see cref="LoginUserScope"/>), the units of its sector and their cases. The incentive verification agencies (main) have
/// their own pages and are not listed, as on the agency list. E-mail, mobile and PAN are shown in full (signed-in staff page).
/// Read-only.
/// </summary>
[Route("api/staff/linkage")]
[StaffRoles(UserRole.MasterAdmin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StaffLinkageController(ISqlExecutor db, PortalHost host, Zed.Core.Content.IContentBlockStore store, ILogger<StaffLinkageController> log) : StaffApiController
{
    /// <summary>The shortest text searched.</summary>
    public const int MinSearch = 3;

    /// <summary>How far ahead busy days are read.</summary>
    public const int BusyDaysAhead = 90;

    /// <summary>
    /// 2026-12-22 (approved "Open cases by status" redesign, the user: "in future there will be lot of such cases"): the newest open
    /// cases sent with each status of an organisation's panel (its counts cover all of them; the rest are on Monitoring).
    /// </summary>
    public const int StatusCasesShown = 5;

    /// <summary>2026-12-22: the cases "Find a case" returns.</summary>
    public const int CaseSearchShown = 10;

    /// <summary>The history fields that are about links: organisation, partner, levels, states, sectors and kinds.</summary>
    public static readonly IReadOnlySet<string> LinkFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "organisingPartner", "states", "districts", "scopeStates", "nicSectors", "assessments", "levels", "assessorType", "agencyType",
        "activity", "bronzeSurveillance", "preferredState", "tuState", "tuDistricts", "state",
    };

    public sealed record Ref(string Id, string Name);

    /// <param name="Part">Desktop, Lead or Co (the person's part in the case).</param>
    public sealed record PersonRef(string Id, string Name, string Part);

    public sealed record CaseView(
        string ZedId, string? UnitName, string Level, string LevelName, int Status, string StatusName, bool Open, string? State,
        Ref? Organisation, IReadOnlyList<PersonRef> People, DateTime? AssessmentDate, DateTime? StatusDate);

    /// <param name="Latest">2026-12-22: the status's <see cref="StatusCasesShown"/> newest cases (by the date they reached it).</param>
    public sealed record StatusCount(int Status, string Name, int Cases, IReadOnlyList<CaseView>? Latest = null);

    /// <summary>2026-12-22 ("Find a case" in an organisation's panel): its open cases matching a ZED ID or unit name.</summary>
    public sealed record CaseSearchResponse(string Text, IReadOnlyList<CaseView> Cases, bool TooShort);

    public sealed record SectorView(string Code, string? Name);

    public sealed record LevelView(string Code, string Name, IReadOnlyList<string> Modes);

    /// <param name="ZedId">Null for a visit another agency gave the person (rule 81): its unit is not named here.</param>
    public sealed record BusyView(string? ZedId, string Level, string Source, DateTime From, DateTime To);

    public sealed record RatingView(decimal Overall, DateTime Month);

    public sealed record MemberView(string Id, string Name, int RoleId, bool Active, string? Email, string? Mobile, int OpenCases);

    public sealed record PoView(string Level, string LevelName, int Cases, int Used, int InProgress, int Left, string State);

    /// <param name="Kind">organisation or person.</param>
    public sealed record UserView(
        string Kind, string Id, string Name, int RoleId, bool Active, string? BlockReason, string? Email, string? Mobile, string? Pan,
        string? Spoc, string? Address, string? SectorActivity, DateTime? CreatedOn, Ref? Organisation, IReadOnlyList<LevelView> Levels,
        IReadOnlyList<string> States, IReadOnlyList<SectorView> Sectors, IReadOnlyList<CaseView> Cases, int OpenCases,
        IReadOnlyList<StatusCount> ByStatus, IReadOnlyList<MemberView> Members, IReadOnlyList<PoView> PurchaseOrders,
        IReadOnlyList<BusyView> Busy, RatingView? Rating, IReadOnlyList<UserBlockHistory.Entry> History, WorkloadView? Workload = null,
        bool AllStates = false);

    /// <summary>
    /// 2026-12-10 (agency panel redesign, approved): an organisation's workload for the person allotting: its open cases, the cases
    /// allotted to it this calendar month and, on main and Surveillance (the agency acceptance window), the units waiting for it to
    /// accept, those past the window and the units it let lapse so far. Null where a figure does not apply.
    /// </summary>
    public sealed record WorkloadView(int OpenCases, int AllottedThisMonth, int? Waiting, int? Overdue, int? Lapses);

    public sealed record MsmeView(
        string ZedId, string? UnitName, string? EnterpriseName, string? OwnerName, string? Email, string? Mobile, string? Pan, string? State,
        string? District, IReadOnlyList<CaseView> Cases);

    /// <param name="Type">organisation, person or msme.</param>
    /// <param name="RoleId">2, 3 or 33 (0 for a unit).</param>
    public sealed record Hit(string Type, string Id, string Name, int RoleId, bool Active, string? Email, string? Mobile, string? Pan,
        Ref? Organisation, string? State);

    public sealed record SearchResponse(string Text, IReadOnlyList<Hit> Hits, bool TooShort);

    public sealed record TreeMember(string Id, string Name, int RoleId, bool Active, IReadOnlyList<string> States, IReadOnlyList<string> Levels, int OpenCases);

    public sealed record TreeOrganisation(
        string Id, string Name, bool Active, string? Email, string? Mobile, IReadOnlyList<string> States, IReadOnlyList<string> Levels, int OpenCases,
        IReadOnlyList<TreeMember> Members);

    /// <param name="Unlinked">People whose creator is not an organisation of this portal (shown under their own heading).</param>
    public sealed record TreeResponse(IReadOnlyList<TreeOrganisation> Organisations, IReadOnlyList<TreeMember> Unlinked, IReadOnlyList<string> Levels, IReadOnlyList<string> States);

    private bool Consultancy => host.System == PortalSystem.Consultancy;

    // ---- search -----------------------------------------------------------------------------------------------------------

    [HttpGet("search")]
    public async Task<SearchResponse> Search(string? q, CancellationToken ct)
    {
        var text = (q ?? "").Trim();
        if (text.Length > 100) text = text[..100];
        if (text.Length < MinSearch) return new SearchResponse(text, [], true);
        var users = await LoginUserScope.ForAsync(HttpContext, ct);
        var scope = users.Scope;
        var hidden = await HiddenAgenciesAsync(ct);
        var args = new { Like = Arg(LinkageSql.Like(text), 110), Text = Arg(text, 100) };
        var hits = new List<Hit>();
        try
        {
            foreach (var u in await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.SearchUsersSql, args, ct))
            {
                if (Clean(u.UserId) is not { } id) continue;
                var org = u.RoleId == 2 ? id : Clean(u.CreatedBy);
                if (hidden.Contains(org ?? "") || !Allows(users, u, id)) continue;
                hits.Add(new Hit(u.RoleId == 2 ? "organisation" : "person", id, NameOf(u.UserName, id), u.RoleId ?? 0, u.IsActive != false,
                    Clean(u.Email), Clean(u.MobileNo), Clean(u.PanNo),
                    u.RoleId != 2 && org is not null && Clean(u.OrganisationName) is { } on ? new Ref(org, on) : null, null));
            }
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Find anyone: the logins could not be searched");
        }
        try
        {
            var sectorUnits = await ScopeFilter.SectorUnitsAsync(HttpContext, ct);
            var units = (await db.QuerySqlAsync<LinkageSql.MsmeRow>(LinkageSql.SearchMsmesSql, args, ct))
                .Where(m => Clean(m.ZedId) is not null && scope.AllowsState(m.PStateName) && ScopeFilter.Has(sectorUnits, m.ZedId)).ToList();
            if (scope.Agencies.Count > 0 && units.Count > 0)
            {
                var allowed = await UnitsOfScopeAgenciesAsync(units.Select(m => m.ZedId!.Trim()), scope, ct);
                units = units.Where(m => allowed.Contains(m.ZedId!.Trim())).ToList();
            }
            hits.AddRange(units.Select(m => new Hit("msme", m.ZedId!.Trim(), UnitNameOf(m), 0, true, Clean(m.EmailId), Clean(m.MobileNo),
                Clean(m.PanNo), null, Clean(m.PStateName))));
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Find anyone: the units could not be searched");
        }
        return new SearchResponse(text, hits, false);
    }

    // ---- a person or an organisation -----------------------------------------------------------------------------------------

    [HttpGet("users/{userId}")]
    public async Task<ActionResult<UserView>> UserOf(string userId, CancellationToken ct)
    {
        if (!StaffUserRules.IsUserId(userId)) return NotFound();
        var user = (await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.UserSql, new { UserId = Arg(userId.Trim(), 50) }, ct)).FirstOrDefault();
        if (user is null || Clean(user.UserId) is not { } id) return NotFound();
        var users = await LoginUserScope.ForAsync(HttpContext, ct);
        var scope = users.Scope;
        var hidden = await HiddenAgenciesAsync(ct);
        var isOrganisation = user.RoleId == 2;
        var orgId = isOrganisation ? id : Clean(user.CreatedBy);
        if (hidden.Contains(orgId ?? "") || !Allows(users, user, id)) return NotFound();
        var units = await ScopeFilter.SectorUnitsAsync(HttpContext, ct);

        var areas = (await AreasAsync([id], ct)).GetValueOrDefault(id) ?? Areas.Empty;
        var history = LinkHistory(await UserBlockHistory.ListAsync(db, id, log, ct));
        var active = user.IsActive != false;
        var blockReason = active ? null : history.FirstOrDefault(h => h.Action == UserBlockHistory.Blocked)?.Reason ?? Clean(user.ReasonForRejection);

        if (isOrganisation)
        {
            var rows = (await CasesAsync(LinkageSql.OrganisationCasesSql, new { UserId = Arg(id, 50), Final = FinalStatuses() }, ct))
                .Where(c => InScope(c, scope, units)).ToList();
            var open = rows.Where(IsOpen).ToList();
            // 2026-12-08 (STATUS-NAMESv2): main names each case's status by its flow, so a code may give two groups (SA / RA scheduled).
            var nameOf = await CaseNamesAsync(open, ct);
            var groups = open.GroupBy(c => (Status: c.CertificationStatus ?? 0, Name: nameOf(c))).OrderBy(g => Order(g.Key.Status)).ThenBy(g => g.Key.Name).ToList();
            // 2026-12-22 (approved redesign): the counts per status plus each status's newest cases (the rows come newest first), not
            // the latest-N overall list; Cases carries the same cases for older callers.
            var latest = groups.SelectMany(g => g.Take(StatusCasesShown)).ToList();
            var cases = await ViewsAsync(latest, [], ct);
            var viewOf = new Dictionary<LinkageSql.CaseRow, CaseView>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < latest.Count; i++) viewOf[latest[i]] = cases[i];
            var byStatus = groups.Select(g => new StatusCount(g.Key.Status, g.Key.Name, g.Count(), g.Take(StatusCasesShown).Select(r => viewOf[r]).ToList())).ToList();
            var members = (await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.MembersSql, new { UserId = Arg(id, 50) }, ct))
                .Where(m => Clean(m.UserId) is { } member && users.AllowsPerson(member, id, m.SectorActivity)).ToList();
            var counts = await OpenCountsAsync(scope, ct);
            return new UserView("organisation", id, NameOf(user.UserName, id), 2, active, blockReason, Clean(user.Email), Clean(user.MobileNo), Clean(user.PanNo),
                Clean(user.SpocName), Clean(user.Address), Clean(user.SectorActivity), user.CreatedDate, null, await OrganisationLevelsAsync(id, ct),
                areas.States, areas.Sectors, cases, open.Count, byStatus,
                members.Select(m => new MemberView(m.UserId!.Trim(), NameOf(m.UserName, m.UserId!.Trim()), m.RoleId ?? 3, m.IsActive != false, Clean(m.Email), Clean(m.MobileNo),
                        counts.GetValueOrDefault(m.UserId!.Trim()))).ToList(),
                await PurchaseOrdersAsync(id, ct), [], await RatingAsync(id, ct), history,
                await WorkloadAsync(id, open.Count, scope, units, ct), await AllStatesAsync(areas.States, ct));
        }

        Ref? organisation = null;
        if (orgId is not null
            && (await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.UserSql, new { UserId = Arg(orgId, 50) }, ct)).FirstOrDefault() is { RoleId: 2 } org)
            organisation = new Ref(orgId, NameOf(org.UserName, orgId));
        var mine = (await CasesAsync(LinkageSql.PersonCasesSql(Consultancy), new { UserId = Arg(id, 50), Final = FinalStatuses() }, ct))
            .Where(c => IsOpen(c) && InScope(c, scope, units)).ToList();
        var coConsultants = Consultancy ? await CoConsultantsOfAsync(mine.Select(c => c.ZedId!.Trim()).Distinct(), ct) : [];
        return new UserView("person", id, NameOf(user.UserName, id), user.RoleId ?? 3, active, blockReason, Clean(user.Email), Clean(user.MobileNo), Clean(user.PanNo),
            null, Clean(user.Address), Clean(user.SectorActivity), user.CreatedDate, organisation, await PersonLevelsAsync(id, ct),
            areas.States, areas.Sectors, await ViewsAsync(mine, coConsultants, ct), mine.Count, [], [], [],
            await BusyAsync(id, user.RoleId ?? 3, ct), await RatingAsync(id, ct), history, null, await AllStatesAsync(areas.States, ct));
    }

    /// <summary>
    /// 2026-12-22 (approved "Open cases by status" redesign, Find a case): up to <see cref="CaseSearchShown"/> open cases of an
    /// organisation whose ZED ID or unit name has the text (at least <see cref="MinSearch"/> characters), with the same checks and
    /// scope as its panel (<see cref="UserOf"/>).
    /// </summary>
    [HttpGet("users/{userId}/cases")]
    public async Task<ActionResult<CaseSearchResponse>> OrganisationCases(string userId, string? q, CancellationToken ct)
    {
        if (!StaffUserRules.IsUserId(userId)) return NotFound();
        var user = (await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.UserSql, new { UserId = Arg(userId.Trim(), 50) }, ct)).FirstOrDefault();
        if (user is not { RoleId: 2 } || Clean(user.UserId) is not { } id) return NotFound();
        var users = await LoginUserScope.ForAsync(HttpContext, ct);
        var scope = users.Scope;
        if ((await HiddenAgenciesAsync(ct)).Contains(id) || !users.AllowsAgency(id)) return NotFound();
        var units = await ScopeFilter.SectorUnitsAsync(HttpContext, ct);
        var text = (q ?? "").Trim();
        if (text.Length > 100) text = text[..100];
        if (text.Length < MinSearch) return new CaseSearchResponse(text, [], true);
        var rows = (await CasesAsync(LinkageSql.OrganisationCaseSearchSql,
                new { UserId = Arg(id, 50), Final = FinalStatuses(), Like = Arg(LinkageSql.Like(text), 110), Text = Arg(text, 100) }, ct))
            .Where(c => IsOpen(c) && InScope(c, scope, units)).Take(CaseSearchShown).ToList();
        return new CaseSearchResponse(text, await ViewsAsync(rows, [], ct), false);
    }

    // ---- a unit -------------------------------------------------------------------------------------------------------------------

    [HttpGet("msme/{zedId}")]
    public async Task<ActionResult<MsmeView>> Msme(string zedId, CancellationToken ct)
    {
        var id = zedId.Trim().ToUpperInvariant();
        if (id.Length is < 4 or > 50 || !id.StartsWith("ZED", StringComparison.Ordinal)) return NotFound();
        var unit = (await db.QuerySqlAsync<LinkageSql.MsmeRow>(LinkageSql.MsmeSql, new { ZedId = Arg(id, 50) }, ct)).FirstOrDefault();
        var scope = await HttpContext.LoginScopeAsync(ct);
        if (unit is null || !scope.AllowsState(unit.PStateName) || !ScopeFilter.Has(await ScopeFilter.SectorUnitsAsync(HttpContext, ct), id)) return NotFound();
        var rows = (await CasesAsync(LinkageSql.MsmeCasesSql, new { ZedId = Arg(id, 50) }, ct))
            .Where(c => Current(c.ZedId) && scope.AllowsLevel(c.Certification) && scope.AllowsAgency(c.CertificationBodyUserId)).ToList();
        if (scope.Agencies.Count > 0 && rows.Count == 0) return NotFound();
        var co = Consultancy ? await CoConsultantsOfAsync([id], ct) : [];
        return new MsmeView(id, Clean(unit.PUnitName), Clean(unit.EnterpriseName), Clean(unit.OwnerName), Clean(unit.EmailId), Clean(unit.MobileNo),
            Clean(unit.PanNo), Clean(unit.PStateName), Clean(unit.PDistrictName), await ViewsAsync(rows, co, ct));
    }

    // ---- the organisation tree ----------------------------------------------------------------------------------------------------

    [HttpGet("tree")]
    public async Task<TreeResponse> Tree(CancellationToken ct)
    {
        var users = await LoginUserScope.ForAsync(HttpContext, ct);
        var scope = users.Scope;
        var hidden = await HiddenAgenciesAsync(ct);
        var all = (await db.QuerySqlAsync<LinkageSql.UserRow>(LinkageSql.TreeSql, null, ct)).Where(u => Clean(u.UserId) is not null).ToList();
        var areas = await TreeAreasAsync(ct);
        var counts = await OpenCountsAsync(scope, ct);
        var orgLevels = await AllOrganisationLevelsAsync(ct);
        var personLevels = host.System == PortalSystem.Main ? await AssessorScope.ByRoleAsync(db, log, ct) : [];
        var orgs = all.Where(u => u.RoleId == 2).GroupBy(u => u.UserId!.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Where(o => !hidden.Contains(o.UserId!.Trim()) && users.AllowsAgency(o.UserId)).ToList();
        var orgIds = orgs.Select(o => o.UserId!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> StatesOf(string id) => areas.GetValueOrDefault(id)?.States ?? [];
        TreeMember Member(LinkageSql.UserRow u)
        {
            var id = u.UserId!.Trim();
            var levels = personLevels.TryGetValue(id, out var map) ? map.Keys.Select(LevelRegistry.NameOf).ToList() : [];
            return new TreeMember(id, NameOf(u.UserName, id), u.RoleId ?? 3, u.IsActive != false, StatesOf(id), levels, counts.GetValueOrDefault(id));
        }
        var people = all.Where(u => u.RoleId is 3).GroupBy(u => u.UserId!.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var byOrg = people.Where(p => Clean(p.CreatedBy) is { } c && orgIds.Contains(c) && users.AllowsPerson(p.UserId, c, p.SectorActivity))
            .GroupBy(p => p.CreatedBy!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var tree = orgs.Select(o =>
        {
            var id = o.UserId!.Trim();
            return new TreeOrganisation(id, NameOf(o.UserName, id), o.IsActive != false, Clean(o.Email), Clean(o.MobileNo), StatesOf(id),
                orgLevels.GetValueOrDefault(id) ?? [], counts.GetValueOrDefault(id),
                (byOrg.GetValueOrDefault(id) ?? []).Select(Member).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // Unlinked people: only for an unlimited login (a limited one sees the people of its organisations only).
        var unlinked = scope.IsLimited ? [] : people
            .Where(p => !(Clean(p.CreatedBy) is { } c && (orgIds.Contains(c) || hidden.Contains(c)))).Select(Member)
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var levelNames = tree.SelectMany(o => o.Levels.Concat(o.Members.SelectMany(m => m.Levels))).Concat(unlinked.SelectMany(m => m.Levels))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(l => LevelOrder(l)).ToList();
        var stateNames = tree.SelectMany(o => o.States.Concat(o.Members.SelectMany(m => m.States))).Concat(unlinked.SelectMany(m => m.States))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        return new TreeResponse(tree, unlinked, levelNames, stateNames);
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------------------

    private static Dapper.DbString Arg(string value, int length) => new() { Value = value, IsAnsi = true, Length = Math.Max(length, value.Length) };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NameOf(string? name, string id) => Clean(name) ?? id;

    private static string UnitNameOf(LinkageSql.MsmeRow m) => Clean(m.PUnitName) ?? Clean(m.EnterpriseName) ?? m.ZedId!.Trim();

    /// <summary>A current case, not an archived copy (ZedId_D…, _R_…).</summary>
    private static bool Current(string? zedId) => zedId is not null && !zedId.Contains('_');

    private int[] FinalStatuses() =>
        [.. TatCatalog.For(host.System).Where(p => p.IsStatus && p.Final).Select(p => int.TryParse(p.Code, out var n) ? n : -1).Where(n => n >= 0)];

    /// <summary>Open: not final and, on the assessment portals, not a desktop-only level certified at 6 (its desktop certificate).</summary>
    private bool IsOpen(LinkageSql.CaseRow c) =>
        Current(c.ZedId) && !FinalStatuses().Contains(c.CertificationStatus ?? 0)
        && !(!Consultancy && c.CertificationStatus == 6 && !string.IsNullOrWhiteSpace(c.DaCertificateNo));

    private static bool InScope(LinkageSql.CaseRow c, LoginScope scope, IReadOnlySet<string>? units) =>
        ScopeFilter.Has(units, c.ZedId) && scope.AllowsState(c.PStateName) && scope.AllowsLevel(c.Certification) && scope.AllowsAgency(c.CertificationBodyUserId);

    /// <summary>Whether the login sees the organisation or person, as the Agencies / Assessors lists.</summary>
    private static bool Allows(LoginUserScope users, LinkageSql.UserRow u, string id) =>
        u.RoleId == 2 ? users.AllowsAgency(id) : users.AllowsPerson(id, Clean(u.CreatedBy), u.SectorActivity);

    /// <summary>The status names of these cases: main's by each case's flow (<see cref="CaseStatusNames"/>), the other portals' TatCatalog's.</summary>
    private async Task<Func<LinkageSql.CaseRow, string>> CaseNamesAsync(IReadOnlyList<LinkageSql.CaseRow> rows, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return c => StatusName(c.CertificationStatus ?? 0);
        var flowOf = await CaseFlowRows.LookupAsync(db, rows.Select(r => r.ZedId), log, ct);
        var namer = await CaseStatusNames.LoadAsync(store, ct);
        return c => namer.Name(c.CertificationStatus ?? 0, flowOf(c.ZedId, c.Certification));
    }

    private string StatusName(int status) =>
        TatCatalog.Find(host.System, status.ToString(System.Globalization.CultureInfo.InvariantCulture))?.Name ?? $"Status {status}";

    private int Order(int status) =>
        TatCatalog.Find(host.System, status.ToString(System.Globalization.CultureInfo.InvariantCulture))?.Order ?? 1000 + status;

    private static int LevelOrder(string name) => LevelRegistry.All.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))?.OrderNo ?? 999;

    /// <summary>Main: the incentive verification agencies (their own pages); none elsewhere.</summary>
    private async Task<HashSet<string>> HiddenAgenciesAsync(CancellationToken ct) =>
        host.System == PortalSystem.Main ? await IncentiveAgencies.IdsAsync(db, log, ct) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private async Task<IReadOnlyList<LinkageSql.CaseRow>> CasesAsync(string sql, object args, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<LinkageSql.CaseRow>(sql, args, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Linkage panel: the cases could not be read");
            return [];
        }
    }

    /// <summary>The cases as the panel shows them, with the names of their organisation and people.</summary>
    private async Task<IReadOnlyList<CaseView>> ViewsAsync(IReadOnlyList<LinkageSql.CaseRow> rows, IReadOnlyList<LinkageSql.CoConsultantRow> coConsultants, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.SelectMany(r => new[] { r.CertificationBodyUserId, r.DesktopAssessorId, r.SiteAssessorId, r.CoAssessorId })
            .Concat(coConsultants.Select(c => c.CoAssessorId)).Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in ids.Chunk(500))
                foreach (var n in await db.QuerySqlAsync<LinkageSql.NameRow>(LinkageSql.NamesSql, new { Ids = chunk }, ct))
                    if (Clean(n.UserId) is { } nid) names.TryAdd(nid, NameOf(n.UserName, nid));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the names of the cases' people could not be read");
        }
        string Name(string id) => names.GetValueOrDefault(id) ?? id;
        var nameOf = await CaseNamesAsync(rows, ct);
        return rows.Select(r =>
        {
            var people = new List<PersonRef>();
            void Add(string? pid, string part)
            {
                if (Clean(pid) is { } p && !people.Any(x => string.Equals(x.Id, p, StringComparison.OrdinalIgnoreCase) && x.Part == part)) people.Add(new PersonRef(p, Name(p), part));
            }
            Add(r.DesktopAssessorId, "Desktop");
            Add(r.SiteAssessorId, "Lead");
            Add(r.CoAssessorId, "Co");
            foreach (var c in coConsultants.Where(c => string.Equals(Clean(c.ZedId), Clean(r.ZedId), StringComparison.OrdinalIgnoreCase)
                                                       && string.Equals(Clean(c.Certification), Clean(r.Certification), StringComparison.OrdinalIgnoreCase)))
                Add(c.CoAssessorId, "Co");
            var level = Clean(r.Certification) ?? "";
            var status = r.CertificationStatus ?? 0;
            return new CaseView(r.ZedId!.Trim(), Clean(r.PUnitName), level, LevelRegistry.NameOf(level), status, nameOf(r), IsOpen(r), Clean(r.PStateName),
                Clean(r.CertificationBodyUserId) is { } o ? new Ref(o, Name(o)) : null, people, r.AssessmentDate, r.CertificationStatusDate);
        }).ToList();
    }

    private async Task<IReadOnlyList<LinkageSql.CoConsultantRow>> CoConsultantsOfAsync(IEnumerable<string> zedIds, CancellationToken ct)
    {
        var list = new List<LinkageSql.CoConsultantRow>();
        try
        {
            foreach (var zedId in zedIds.Take(300))
                list.AddRange(await db.QuerySqlAsync<LinkageSql.CoConsultantRow>(LinkageSql.MsmeCoConsultantsSql, new { ZedId = Arg(zedId, 50) }, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the co-consultants could not be read");
        }
        return list;
    }

    private async Task<HashSet<string>> UnitsOfScopeAgenciesAsync(IEnumerable<string> zedIds, LoginScope scope, CancellationToken ct)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var zedId in zedIds)
            if ((await CasesAsync(LinkageSql.MsmeCasesSql, new { ZedId = Arg(zedId, 50) }, ct)).Any(c => scope.AllowsAgency(c.CertificationBodyUserId)))
                allowed.Add(zedId);
        return allowed;
    }

    private async Task<Dictionary<string, int>> OpenCountsAsync(LoginScope scope, CancellationToken ct)
    {
        try
        {
            object args = new { Final = FinalStatuses() };
            if (scope.IsLimited)
            {
                var p = new Dapper.DynamicParameters(UserLevelCounts.Parameters(null, scope));
                p.Add("Final", FinalStatuses());
                args = p;
            }
            return (await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.OpenCountsSql(Consultancy, scope.IsLimited), args, ct))
                .Where(r => Clean(r.UserId) is not null && (!scope.IsLimited || scope.AllowsLevel(r.Level))).GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Cases), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the open cases per person could not be counted");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private sealed record Areas(IReadOnlyList<string> States, IReadOnlyList<SectorView> Sectors)
    {
        public static readonly Areas Empty = new([], []);
    }

    private static Dictionary<string, Areas> GroupAreas(IEnumerable<LinkageSql.AreaRow> rows) =>
        rows.Where(r => Clean(r.UserId) is not null && Clean(r.Value) is not null).GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => new Areas(
                g.Where(r => r.Kind == "S").SelectMany(r => r.Value!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(),
                g.Where(r => r.Kind == "N").GroupBy(r => r.Value!.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(s => new SectorView(s.Key, Clean(s.First().Name))).OrderBy(s => s.Code, StringComparer.OrdinalIgnoreCase).ToList()),
                StringComparer.OrdinalIgnoreCase);

    private async Task<Dictionary<string, Areas>> AreasAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        try
        {
            return GroupAreas(await db.QuerySqlAsync<LinkageSql.AreaRow>(LinkageSql.AreasSql, new { Ids = ids }, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: states and sectors not read");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task<Dictionary<string, Areas>> TreeAreasAsync(CancellationToken ct)
    {
        try
        {
            return GroupAreas(await db.QuerySqlAsync<LinkageSql.AreaRow>(LinkageSql.TreeAreasSql, null, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Organisation tree: states and sectors not read");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Main: the levels an assessor may assess and how (Desktop / Remote / Onsite); none on the other portals.</summary>
    private async Task<IReadOnlyList<LevelView>> PersonLevelsAsync(string id, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return [];
        var map = await AssessorScope.OfUserAsync(db, id, log, ct);
        return AssessorScope.Items(map).Select(i => new LevelView(i.Level, LevelRegistry.NameOf(i.Level), i.Modes)).ToList();
    }

    private async Task<IReadOnlyList<LevelView>> OrganisationLevelsAsync(string id, CancellationToken ct) =>
        ((await AllOrganisationLevelsAsync(ct)).GetValueOrDefault(id) ?? []).Select(n => new LevelView(n, n, [])).ToList();

    /// <summary>Main: the levels each agency may be allotted (names, the Admin's order); none on the other portals.</summary>
    private async Task<Dictionary<string, IReadOnlyList<string>>> AllOrganisationLevelsAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (host.System != PortalSystem.Main) return result;
        var fixedRows = await AgencyLevels.ListAsync(db, log, ct);
        var (added, addedByUser) = await AgencyLevels.AddedAsync(db, log, ct);
        Dictionary<string, bool?> bronze;
        try
        {
            bronze = (await db.QuerySqlAsync<LinkageSql.AllowRow>(LinkageSql.BronzeSql, null, ct)).Where(r => Clean(r.UserId) is not null)
                .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Allow, StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the agencies' Bronze flag not read");
            bronze = new(StringComparer.OrdinalIgnoreCase);
        }
        foreach (var id in fixedRows.Keys.Concat(bronze.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var row = fixedRows.GetValueOrDefault(id);
            var levels = new List<(string Code, bool Allow)>
            {
                ("Bronze", bronze.GetValueOrDefault(id) != false),
                ("Silver", row?.AllowSilverAssessments != false),
                ("Gold", row?.AllowGoldAssessments != false),
                ("ZEDX", row?.AllowZedxAssessments != false),
            };
            foreach (var level in added) levels.Add((level.Code, addedByUser.GetValueOrDefault(id)?.GetValueOrDefault(level.Code)?.Allow != false));
            result[id] = levels.Where(l => l.Allow && (LevelRegistry.Find(l.Code)?.IsEnabled ?? true)).Select(l => LevelRegistry.NameOf(l.Code)).ToList();
        }
        return result;
    }

    private async Task<IReadOnlyList<PoView>> PurchaseOrdersAsync(string id, CancellationToken ct)
    {
        if (host.System == PortalSystem.Surveillance) return [];
        var list = await PoLimits.StatusAsync(db, host, id, null, log, ct);
        return list.Select(p => new PoView(p.Level, LevelRegistry.NameOf(p.Level), p.Cases, p.Used, p.InProgress, p.Left, p.State)).ToList();
    }

    /// <summary>Main and Surveillance assessors: their onsite assessments from today on (one onsite assessment at a time).</summary>
    private async Task<IReadOnlyList<BusyView>> BusyAsync(string id, int roleId, CancellationToken ct)
    {
        if (Consultancy || roleId != 3) return [];
        var today = DateTime.Today;
        var busy = await AssessorBusyDays.ForAsync(db, id, today, today.AddDays(BusyDaysAhead), null, null, null, log, ct);
        return busy.Select(b => new BusyView(b.OtherLogin is null ? b.ZedId : null, LevelRegistry.NameOf(b.Certification), b.Source, b.From, b.To)).ToList();
    }

    /// <summary>The organisation's workload (<see cref="WorkloadView"/>); a figure that cannot be read is left out (logged).</summary>
    private async Task<WorkloadView> WorkloadAsync(string id, int openCases, LoginScope scope, IReadOnlySet<string>? units, CancellationToken ct)
    {
        var now = DateTime.Now;
        var monthStart = new DateTime(now.Year, now.Month, 1);
        var allotted = 0;
        try
        {
            if (scope.IsLimited)
            {
                var all = await ScopeFilter.ForAsync(HttpContext, ct);
                allotted = (await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.AllottedRowsSql(Consultancy), new { UserId = Arg(id, 50), From = monthStart }, ct))
                    .Count(r => ScopeFilter.Allows(scope, all.Units, r.UserId, r.Level));
            }
            else allotted = (await db.QuerySqlAsync<LinkageSql.CountRow>(Consultancy ? LinkageSql.AllottedFromLinesSql : LinkageSql.AllottedFromTableSql,
                new { UserId = Arg(id, 50), From = monthStart }, ct)).FirstOrDefault()?.Cases ?? 0;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the allotments of {UserId} this month not read", id);
        }
        if (!Assessment.AgencyAcceptance.Supported(host.System)
            || HttpContext?.RequestServices?.GetService(typeof(Assessment.AgencyAcceptance)) is not Assessment.AgencyAcceptance acceptance)
            return new WorkloadView(openCases, allotted, null, null, null);

        int? waiting = null, overdue = null, lapses = null;
        if (await acceptance.WaitingAsync(now, refresh: false, ct) is { } rows)
        {
            var mine = rows.Where(r => string.Equals(r.Row.Agency?.Trim(), id, StringComparison.OrdinalIgnoreCase)
                && ScopeFilter.Has(units, r.Row.ZedId) && scope.AllowsState(r.Row.PStateName) && scope.AllowsLevel(r.Row.Certification)).ToList();
            waiting = mine.Count;
            overdue = mine.Count(r => r.Window.Overdue(now));
        }
        try
        {
            lapses = (await db.QuerySqlAsync<LinkageSql.CountRow>(LinkageSql.LapsesSql, new { UserId = Arg(id, 50) }, ct)).FirstOrDefault()?.Cases ?? 0;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the acceptance lapses of {UserId} not read (is migration 0136 applied?)", id);
        }
        return new WorkloadView(openCases, allotted, waiting, overdue, lapses);
    }

    /// <summary>True when the login's states cover every state of the state master (shown as one "All states (n)" chip).</summary>
    private async Task<bool> AllStatesAsync(IReadOnlyList<string> states, CancellationToken ct)
    {
        if (states.Count == 0) return false;
        try
        {
            var master = (await db.QuerySqlAsync<LinkageSql.ValueRow>(LinkageSql.StateNamesSql, null, ct))
                .Select(r => r.Value?.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (master.Count == 0) return false;
            var mine = states.Select(s => s.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return master.All(mine.Contains);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the state master not read");
            return false;
        }
    }

    private async Task<RatingView?> RatingAsync(string id, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<LinkageSql.RatingRow>(LinkageSql.RatingSql,
                new { System = Arg(RatingCatalog.SystemOf(host.System), 20), UserId = Arg(id, 50) }, ct)).FirstOrDefault();
            return row?.Overall is { } overall ? new RatingView(overall, row.RatingMonth) : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Linkage panel: the rating of {UserId} not read (is migration 0130 applied?)", id);
            return null;
        }
    }

    /// <summary>
    /// The linkage history of the account (dbo.UserBlockHistory): its creation (by whom: the organisation that created a person), the
    /// blocks and unblocks, and the profile edits that changed a link (organisation partner, levels, states, sectors, kinds), each
    /// edit with those changes only.
    /// </summary>
    public static IReadOnlyList<UserBlockHistory.Entry> LinkHistory(IReadOnlyList<UserBlockHistory.Entry> entries)
    {
        var list = new List<UserBlockHistory.Entry>();
        foreach (var e in entries)
        {
            switch (e.Action)
            {
                case UserBlockHistory.Created:
                case UserBlockHistory.Blocked:
                case UserBlockHistory.Unblocked:
                    list.Add(e);
                    break;
                case UserBlockHistory.Edited:
                    var links = (AccountChanges.FromJson(e.Details) ?? []).Where(c => LinkFields.Contains(c.Field)).ToList();
                    if (links.Count > 0) list.Add(e with { Details = AccountChanges.ToJson(links) });
                    break;
            }
        }
        return list;
    }
}
