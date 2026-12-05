using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Profile;

/// <summary>
/// 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): "My profile" of every staff login
/// (the account menu's header and /staff/profile). Read-only: the signed-in user's own Users row only (the user ID and role of
/// the sign-in cookie, never a parameter), on the main, consultancy and surveillance hosts, each from its own database.
/// <list type="bullet">
/// <item>Account: user ID, name, contacts (in full: signed-in screen), status, created on and the sign-in before this one
/// (dbo.UserLoginsWeb, written by SP_UPDATE_LOGIN at each sign-in).</item>
/// <item>Organisation (assessors / consultants): the agency or Consultant Organisation that created them (Users.CreatedBy).</item>
/// <item>Scope: an assessor's levels and modes (Users.AssessmentModes, <see cref="AssessorScope"/>; not on Consultancy), states
/// (dbo.AgencyUserStates) and NIC sectors (dbo.UserNicSectors), sector activity (Users.SectorActivity); an agency's verification
/// types, levels (main, <see cref="AgencyLevels"/>), preferred states and purchase orders (<see cref="PoLimits"/>).</item>
/// </list>
/// A sub-user (an Operation Admin, an agency's staff) signs in as its owner: the owner's account is shown, with the sub-user's
/// own ID and name.
/// </summary>
[Route("api/staff/profile")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StaffProfileController(ISqlExecutor db, PortalHost host, ILogger<StaffProfileController> log) : StaffApiController
{
    /// <summary>The columns every portal's dbo.Users has (main, ZED_CONSULTANT, ZED_SURVEILLANCE), with the creator's row.</summary>
    public sealed record AccountRow(
        string UserId, string? UserName, int RoleId, bool? IsActive, string? Email, string? MobileNo, string? PanNo, string? SpocName,
        string? Address, string? Pincode, DateTime? CreatedDate, string? CreatedBy, bool? DesktopVerification, bool? SiteVerification,
        bool? FinancialVerification, string? SectorActivity, string? OrgUserId, string? OrgName, int? OrgRoleId, string? OrgSpocName,
        string? OrgEmail, string? OrgMobileNo, DateTime? PreviousSignIn);

    /// <summary>
    /// One row: the user (by ID and role, as signed in), the user that created it, and the sign-in before the latest one (the
    /// latest is this session's).
    /// </summary>
    private const string AccountColumns =
        "SELECT TOP (1) LTRIM(RTRIM(U.UserId)) AS UserId, U.UserName, U.RoleId, U.IsActive, U.Email, U.MobileNo, U.PanNo, U.SpocName, " +
        "U.Address, U.Pincode, U.CreatedDate, LTRIM(RTRIM(U.CreatedBy)) AS CreatedBy, U.DesktopVerification, U.SiteVerification, " +
        "U.FinancialVerification, U.SectorActivity, LTRIM(RTRIM(O.UserId)) AS OrgUserId, O.UserName AS OrgName, O.RoleId AS OrgRoleId, " +
        "O.SpocName AS OrgSpocName, O.Email AS OrgEmail, O.MobileNo AS OrgMobileNo, ";

    private const string AccountFrom =
        " FROM dbo.Users U" +
        " OUTER APPLY (SELECT TOP (1) C.UserId, C.UserName, C.RoleId, C.SpocName, C.Email, C.MobileNo FROM dbo.Users C" +
        " WHERE U.CreatedBy IS NOT NULL AND C.UserId = LTRIM(RTRIM(U.CreatedBy)) ORDER BY CASE WHEN C.RoleId = 2 THEN 0 ELSE 1 END, C.Id) O";

    private const string AccountWhere = " WHERE U.UserId = @UserId AND U.RoleId = @RoleId;";

    public const string AccountSql = AccountColumns + "L.CreatedDate AS PreviousSignIn" + AccountFrom +
        " OUTER APPLY (SELECT W.CreatedDate FROM dbo.UserLoginsWeb W WHERE W.UserId = U.UserId AND W.RoleId = U.RoleId" +
        " ORDER BY W.CreatedDate DESC OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY) L" + AccountWhere;

    /// <summary>Without the last sign-in (a database without dbo.UserLoginsWeb).</summary>
    public const string AccountSqlWithoutSignIns = AccountColumns + "CAST(NULL AS datetime) AS PreviousSignIn" + AccountFrom + AccountWhere;

    /// <summary>
    /// 2026-12-05 (agency audit): the PAN given in Expenditure → tax details (dbo.Users.TaxPan, 0100: main and ZED_CONSULTANT only),
    /// shown on My profile when the account's own PAN (PanNo) is blank.
    /// </summary>
    public const string TaxPanSql = "SELECT TOP (1) TaxPan FROM dbo.Users WHERE UserId = @UserId AND RoleId = @RoleId;";

    public sealed record AreaRow(string? Kind, string? Value);

    /// <summary>The user's own states (dbo.AgencyUserStates) and NIC sectors (dbo.UserNicSectors), for its role.</summary>
    public const string AreasSql = """
        SELECT 'S' AS Kind, LTRIM(RTRIM(States)) AS Value FROM dbo.AgencyUserStates WHERE UserId = @UserId AND RoleId = @RoleId
        UNION ALL
        SELECT 'N' AS Kind, LTRIM(RTRIM(NicSectorCode)) AS Value FROM dbo.UserNicSectors WHERE UserId = @UserId AND RoleId = @RoleId;
        """;

    public sealed record Organisation(string UserId, string? Name, string? SpocName, string? Email, string? MobileNo);
    public sealed record NicSector(string Code, string? Name);
    public sealed record LevelModes(string Level, string Name, IReadOnlyList<string> Modes);
    public sealed record AgencyLevel(string Level, string Name, bool Allowed);
    public sealed record PoLevel(string Level, string Name, int Cases, int Used, int InProgress, int Left, string State);

    /// <param name="Levels">The levels and modes the assessor may assess; null where the portal has none (Consultancy).</param>
    /// <param name="States">Applicable states; empty = every state.</param>
    /// <param name="NicSectors">Applicable NIC sectors; empty = every sector.</param>
    public sealed record AssessorScopeView(IReadOnlyList<LevelModes>? Levels, IReadOnlyList<string> States, IReadOnlyList<NicSector> NicSectors,
        string? SectorActivity);

    /// <param name="Levels">The levels the agency may be allotted (main); null elsewhere.</param>
    /// <param name="PurchaseOrders">Its purchase orders per level (main and Consultancy); empty when none.</param>
    public sealed record AgencyScopeView(bool DesktopVerification, bool SiteVerification, bool FinancialVerification, IReadOnlyList<AgencyLevel>? Levels,
        IReadOnlyList<string> States, IReadOnlyList<NicSector> NicSectors, string? SectorActivity, IReadOnlyList<PoLevel> PurchaseOrders);

    public sealed record ProfileResponse(
        string UserId, string UserName, int RoleId, string Portal, bool IsActive, string? Email, string? MobileNo, string? PanNo, string? SpocName,
        string? Address, string? Pincode, DateTime? CreatedOn, DateTime? PreviousSignIn, string? ActingUserId, string? ActingUserName,
        Organisation? Organisation, AssessorScopeView? Assessor, AgencyScopeView? Agency)
    {
        /// <summary>A sub-user (operation admin): the account it works for (its Master Admin / agency); null otherwise.</summary>
        public string? OwnerUserId { get; init; }
        public string? OwnerUserName { get; init; }
    }

    /// <summary>The signed-in user's own profile; 404 when its Users row is gone.</summary>
    [HttpGet("me")]
    public async Task<ActionResult<ProfileResponse>> Me(CancellationToken ct)
    {
        var me = CurrentUser;
        var row = await AccountAsync(me.UserId, me.RoleId, ct);
        if (row is null) return NotFound();
        var assessor = me.RoleId is (int)UserRole.DesktopAssessor or (int)UserRole.SiteAssessor or ConsultancyUsers.TechnicalExpertRole;
        var agency = me.RoleId == (int)UserRole.Agency;
        Organisation? organisation = assessor && row.OrgUserId is { Length: > 0 } org
            ? new Organisation(org, row.OrgName?.Trim(), Blank(row.OrgSpocName), Blank(row.OrgEmail), Blank(row.OrgMobileNo))
            : null;

        AssessorScopeView? assessorScope = null;
        AgencyScopeView? agencyScope = null;
        if (assessor || agency)
        {
            var (states, sectors) = await AreasAsync(row.UserId, row.RoleId, ct);
            var activity = UserSectorActivity.Canonical(row.SectorActivity);
            if (assessor)
                assessorScope = new AssessorScopeView(await AssessorLevelsAsync(row.UserId, ct), states, sectors, activity);
            else
                agencyScope = new AgencyScopeView(row.DesktopVerification == true, row.SiteVerification == true, row.FinancialVerification == true,
                    await AgencyLevelsAsync(row.UserId, ct), states, sectors, activity, await PurchaseOrdersAsync(row.UserId, ct));
        }

        // 2026-12-05 (Operation Admin audit): a sub-user saw its owner's user ID, e-mail, mobile and dates as its own. Its own login's
        // details are shown now (its V4SubUsers dates are UTC: shown in IST), and the account it works for beside them.
        if (me.IsSubUser && await HttpContext.RequestServices.GetRequiredService<SubUsers.SubUserStore>().FindCachedAsync(me.ActingUserId!, ct) is { } sub)
            return new ProfileResponse(sub.UserId, Blank(sub.UserName) ?? me.ActingUserName ?? sub.UserId, row.RoleId, host.System.ToString().ToLowerInvariant(),
                sub.IsActive, Blank(sub.Email), Blank(sub.MobileNo), null, null, null, null, sub.CreatedAt.AddMinutes(330), sub.LastLoginAt?.AddMinutes(330), sub.UserId,
                Blank(sub.UserName) ?? me.ActingUserName, organisation, assessorScope, agencyScope)
            {
                OwnerUserId = row.UserId, OwnerUserName = row.UserName?.Trim() ?? me.UserName,
            };

        var pan = Blank(row.PanNo) ?? await TaxPanAsync(row.UserId, row.RoleId, ct);
        return new ProfileResponse(row.UserId, row.UserName?.Trim() ?? me.UserName, row.RoleId, host.System.ToString().ToLowerInvariant(),
            row.IsActive != false, Blank(row.Email), Blank(row.MobileNo), pan?.ToUpperInvariant(), Blank(row.SpocName), Blank(row.Address),
            Blank(row.Pincode), row.CreatedDate, row.PreviousSignIn, me.IsSubUser ? me.ActingUserId : null, me.IsSubUser ? me.ActingUserName : null,
            organisation, assessorScope, agencyScope);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The Expenditure tax-details PAN; null on Surveillance (no TaxPan column) or when it cannot be read.</summary>
    private async Task<string?> TaxPanAsync(string userId, int roleId, CancellationToken ct)
    {
        if (host.System == PortalSystem.Surveillance) return null;
        try
        {
            return Blank((await db.QuerySqlAsync<string?>(TaxPanSql, new { UserId = userId, RoleId = roleId }, ct)).FirstOrDefault());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Tax-details PAN of {UserId} not read for the profile", userId);
            return null;
        }
    }

    private async Task<AccountRow?> AccountAsync(string userId, int roleId, CancellationToken ct)
    {
        var args = new { UserId = userId, RoleId = roleId };
        try
        {
            return (await db.QuerySqlAsync<AccountRow>(AccountSql, args, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Sign-ins of {UserId} not read for the profile; shown without the last sign-in", userId);
            return (await db.QuerySqlAsync<AccountRow>(AccountSqlWithoutSignIns, args, ct)).FirstOrDefault();
        }
    }

    private async Task<(IReadOnlyList<string> States, IReadOnlyList<NicSector> Sectors)> AreasAsync(string userId, int roleId, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<AreaRow>(AreasSql, new { UserId = userId, RoleId = roleId }, ct);
            var states = rows.Where(r => r.Kind == "S" && !string.IsNullOrWhiteSpace(r.Value)).Select(r => r.Value!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var codes = rows.Where(r => r.Kind == "N" && !string.IsNullOrWhiteSpace(r.Value)).Select(r => r.Value!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
            var names = codes.Count == 0 ? new Dictionary<string, string>() : await SectorNamesAsync(ct);
            return (states, codes.Select(c => new NicSector(c, names.GetValueOrDefault(c))).ToList());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "States and NIC sectors of {UserId} not read for the profile", userId);
            return ([], []);
        }
    }

    private async Task<Dictionary<string, string>> SectorNamesAsync(CancellationToken ct)
    {
        try
        {
            return (await db.QueryProcMultipleAsync("SP_MASTER_GET_SECTORS", null, ct))[0]
                .Select(r => (Code: r.Text("SectorCode").Trim(), Name: r.Text("SectorName").Trim()))
                .Where(s => s.Code.Length > 0 && s.Name.Length > 0)
                .GroupBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "NIC sector names not read for the profile; codes shown");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The assessor's ticks (main and surveillance), in the levels' order; null on Consultancy (no levels there).</summary>
    private async Task<IReadOnlyList<LevelModes>?> AssessorLevelsAsync(string userId, CancellationToken ct)
    {
        if (host.IsConsultancy()) return null;
        var map = await AssessorScope.OfUserAsync(db, userId, log, ct);
        var order = LevelRegistry.All.Select((l, i) => (l.Code, i)).ToDictionary(x => x.Code, x => x.i, StringComparer.OrdinalIgnoreCase);
        return AssessorScope.Items(map)
            .OrderBy(i => order.GetValueOrDefault(i.Level, int.MaxValue))
            .Select(i => new LevelModes(i.Level, LevelRegistry.NameOf(i.Level), i.Modes)).ToList();
    }

    /// <summary>Main: every enabled level and whether the agency may be allotted it (as Agencies → level allocation).</summary>
    private async Task<IReadOnlyList<AgencyLevel>?> AgencyLevelsAsync(string userId, CancellationToken ct)
    {
        if (host.System != PortalSystem.Main) return null;
        var result = new List<AgencyLevel>();
        foreach (var level in AgencyLevels.All.Where(l => LevelRegistry.Find(l.Code)?.IsEnabled != false))
        {
            var disabled = await AgencyLevels.DisabledAsync(db, level.Code, log, ct);
            result.Add(new AgencyLevel(level.Code, level.Name, !disabled.Contains(userId)));
        }
        return result;
    }

    private async Task<IReadOnlyList<PoLevel>> PurchaseOrdersAsync(string userId, CancellationToken ct)
    {
        if (host.System == PortalSystem.Surveillance) return [];
        var status = await PoLimits.StatusAsync(db, host, userId, null, log, ct);
        return status.Where(s => s.HasPo)
            .Select(s => new PoLevel(s.Level, LevelRegistry.NameOf(s.Level), s.Cases, s.Used, s.InProgress, s.Left, s.State)).ToList();
    }
}
