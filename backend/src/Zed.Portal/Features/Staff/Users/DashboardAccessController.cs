using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using static Zed.Portal.Features.Staff.Users.DashboardTypeAccess;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-12 (approved design docs/design/dashboard-access-2026-12-12.html): Admin → User Management → "Dashboards" (side panel): per
/// user type of this portal, which dashboards its logins open and what they see (<see cref="DashboardTypeAccess"/>). Each portal keeps its
/// own (V4Settings); the main portal's Admin reaches the other portals' through the portal switch. Logins see the change in their menu
/// at their next sign-in; the dashboards' APIs follow at once.
/// </summary>
[Route("api/staff/accounts/dashboard-access")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
[StaffRoles(UserRole.Admin)]
public sealed class DashboardAccessController(IPortalSettings settings, PortalHost host, ILogger<DashboardAccessController> log) : StaffApiController
{
    /// <param name="On">Ticked (an "always" cell: true; a "none" cell: false).</param>
    /// <param name="Chosen">A choice cell's option, a multi cell's ticked options.</param>
    public sealed record CellView(string Dashboard, string Kind, IReadOnlyList<string> Options, string? What, bool On, IReadOnlyList<string> Chosen);

    public sealed record RowView(string Type, string Group, string Module, bool Organisation, IReadOnlyList<CellView> Cells);

    public sealed record AccessResponse(string Portal, IReadOnlyList<string> Dashboards, IReadOnlyList<RowView> Rows);

    /// <summary>GET api/staff/accounts/dashboard-access — this portal's types and their dashboards.</summary>
    [HttpGet]
    public async Task<AccessResponse> Get(CancellationToken ct) => View(host.System, await ReadAsync(HttpContext.RequestServices, host.System, log, ct));

    public static AccessResponse View(PortalSystem system, Ticks ticks) =>
        new(DashboardScreens.KeyOf(system), DashboardsOf(system), RowsOf(system).Select(r => new RowView(r.Type, r.Group, r.Module, IsOrganisation(r.Type),
            r.Cells.Select(c => new CellView(c.Dashboard, c.Kind, c.Options, c.What,
                c.Kind == KindAlways || (c.Kind != KindNone && ticks.Has(r.Type, c.Dashboard) && (c.Kind != KindMulti || ticks.Options(r.Type, c.Dashboard).Count > 0)),
                c.Kind switch
                {
                    KindChoice => [OptionOf(ticks, system, r.Type, c.Dashboard) ?? c.Default!],
                    KindMulti => c.Options.Where(ticks.Options(r.Type, c.Dashboard).Contains).ToList(),
                    _ => [],
                })).ToList())).ToList());

    public sealed record CellRequest(string? Dashboard, bool On, IReadOnlyList<string?>? Chosen);

    public sealed record TypeRequest(string? Type, IReadOnlyList<CellRequest?>? Cells);

    public sealed record SaveRequest(IReadOnlyList<TypeRequest?>? Types);

    /// <summary>The ticks of a request (unknown types, dashboards or options refused; a type or cell not sent is off).</summary>
    public static Ticks? FromRequest(PortalSystem system, IReadOnlyList<TypeRequest?> types, out string? problem)
    {
        problem = null;
        var rows = RowsOf(system);
        var ticks = new Ticks();
        foreach (var t in types)
        {
            if (rows.FirstOrDefault(r => r.Type == t?.Type) is not { } row)
            {
                problem = "Unknown user type.";
                return null;
            }
            foreach (var c in t!.Cells ?? [])
            {
                if (c?.Dashboard is not { } dash || row.Cells.FirstOrDefault(x => x.Dashboard == dash) is not { } cell)
                {
                    problem = "Unknown dashboard.";
                    return null;
                }
                if (!c.On || cell.Kind is KindAlways or KindNone) continue;
                var chosen = (c.Chosen ?? []).Select(o => o?.Trim().ToLowerInvariant() ?? "").ToList();
                if (chosen.Any(o => !cell.Options.Contains(o)))
                {
                    problem = "Please choose from the list.";
                    return null;
                }
                switch (cell.Kind)
                {
                    case KindChoice:
                        ticks.Set(row.Type, dash, [chosen.FirstOrDefault() ?? cell.Default!]);
                        break;
                    case KindMulti:
                        if (chosen.Count > 0) ticks.Set(row.Type, dash, cell.Options.Where(chosen.Contains).ToList());
                        break;
                    default:
                        ticks.Set(row.Type, dash, []);
                        break;
                }
            }
        }
        return ticks;
    }

    /// <summary>PUT api/staff/accounts/dashboard-access — saves this portal's ticks.</summary>
    [HttpPut]
    public async Task<ActionResult<AccessResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        if (FromRequest(host.System, req.Types ?? [], out var problem) is not { } ticks) return this.Problem400(problem!);
        var before = await ReadAsync(HttpContext.RequestServices, host.System, log, ct);
        await settings.SetAsync(Setting, ticks.Store(), ActorId, ct);
        log.LogInformation("Dashboards of {System} user types set by {UserId}: {Value}", host.System, ActorId, ticks.Store());
        // 2026-12-18 (settings review): the ticks are in the sign-in cookie; the logins of a type that lost a dashboard are signed out,
        // so the untick applies at once (a new tick shows at the next sign-in).
        if (RolesLosing(host.System, before, ticks) is { Count: > 0 } losing)
        {
            await Zed.Core.Security.SessionStamps.EndRoleSessionsAsync(HttpContext.RequestServices.GetRequiredService<ISqlExecutor>(), losing, log, ct);
            log.LogInformation("Sessions of roles {Roles} ended: a dashboard was unticked", string.Join(",", losing));
        }
        return View(host.System, ticks);
    }
}
