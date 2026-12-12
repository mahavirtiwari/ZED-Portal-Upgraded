using Microsoft.AspNetCore.Mvc;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-12 (the user: "everywhere you have to check the filters are corresponding to their corresponding section"): the signed-in
/// login's own scope (Master Admin, Dashboard Admin, Ministry, MSME DFO and their sub-users: states, levels, sector), so the filter
/// bars offer only the states and levels the login's lists can hold. Empty lists = no limit. Read only.
/// </summary>
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[Route(Api)]
public sealed class LoginScopeController : StaffApiController
{
    public const string Api = "api/staff/login-scope";

    /// <param name="States">LGD state codes ("-": none at all).</param>
    /// <param name="Levels">Level codes (Bronze, Silver, Gold, ZEDX, ...).</param>
    public sealed record ScopeView(IReadOnlyList<string> States, IReadOnlyList<string> Levels, string? Sector);

    [HttpGet]
    public async Task<ScopeView> Get(CancellationToken ct)
    {
        var scope = await HttpContext.LoginScopeAsync(ct);
        return View(scope);
    }

    public static ScopeView View(LoginScope scope) =>
        new(scope.StateCodes.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            scope.Levels.Select(l => LoginScope.BaseLevel(l) ?? l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            scope.OneSector);
}
