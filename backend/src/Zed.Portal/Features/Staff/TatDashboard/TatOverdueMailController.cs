using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Tat;
using Scope = Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail.Scope;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (daily overdue mail): the Admin's switch and send time of <see cref="TatOverdueMail"/> (dbo.V4Settings, no migration), with
/// how many cases and owners today's digest would have. Administration → TAT, card "Daily overdue mail": under the TAT route, so the
/// portal switch edits Consultancy's and Surveillance's own from the main portal.
/// </summary>
[Route("api/staff/settings/tat/overdue-mail")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class TatOverdueMailController(TatOverdueMail mail, IPortalSettings settings, PortalHost host, ILogger<TatOverdueMailController> log)
    : StaffApiController
{
    /// <param name="LastDay">The day (yyyy-MM-dd) the digest last went out; null = never.</param>
    /// <param name="OverdueCases">Open cases past the TAT now held by an agency, assessor, organisation, consultant or officer; null = not readable.</param>
    /// <param name="Owners">How many owners they make (one mail each).</param>
    /// <param name="NoEmail">Owners without an e-mail on their login (no mail for them).</param>
    public sealed record OverdueMailSettings(bool On, string At, string DefaultAt, string? LastDay, int? OverdueCases, int? Owners, int? NoEmail);

    public sealed record OverdueMailRequest(bool? On, string? At);

    [HttpGet]
    public Task<OverdueMailSettings> Get(CancellationToken ct) => ReadAsync(mail, settings, host, Scope.Certification, ct);

    [HttpPut]
    public Task<ActionResult<MessageResponse>> Save(OverdueMailRequest req, CancellationToken ct) =>
        SaveAsync(this, ActorId, settings, host, log, Scope.Certification, req, ct);

    internal static async Task<OverdueMailSettings> ReadAsync(TatOverdueMail mail, IPortalSettings settings, PortalHost host, Scope scope, CancellationToken ct)
    {
        var on = TatOverdueMail.IsOn(await settings.GetAsync(TatOverdueMail.OnKey(scope), ct));
        var at = TatOverdueMail.Time(await settings.GetAsync(TatOverdueMail.AtKey(scope), ct)) is { } t ? $"{t:hh\\:mm}" : TatOverdueMail.DefaultAt;
        string? last = null;
        int? cases = null, owners = null, noEmail = null;
        try
        {
            last = await mail.LastDayAsync(scope, ct);
            if (await mail.PreviewAsync(scope, DateTime.Now, ct) is { } p) (cases, owners, noEmail) = p;
        }
        catch (System.Data.Common.DbException)
        {
            // The card still shows the switch and the time.
        }
        return new OverdueMailSettings(on, at, TatOverdueMail.DefaultAt, last, cases, owners, noEmail);
    }

    internal static async Task<ActionResult<MessageResponse>> SaveAsync(ControllerBase c, string actorId, IPortalSettings settings, PortalHost host, ILogger log, Scope scope,
        OverdueMailRequest req, CancellationToken ct)
    {
        if (req.At is not null && TatOverdueMail.Time(req.At) is null) return c.Problem400("Enter the send time as HH:mm (24-hour), for example 09:00.");
        if (req.On is { } on) await settings.SetAsync(TatOverdueMail.OnKey(scope), on ? "true" : "false", actorId, ct);
        if (req.At is not null) await settings.SetAsync(TatOverdueMail.AtKey(scope), $"{TatOverdueMail.Time(req.At)!.Value:hh\\:mm}", actorId, ct);
        log.LogInformation("Daily overdue mail ({System}, {Scope}) saved by {UserId}: on {On}, at {At}", host.System, scope, actorId, req.On, req.At);
        return new MessageResponse(req.On == false
            ? "Daily overdue mail saved. It is switched off."
            : "Daily overdue mail saved.");
    }
}

/// <summary>The same for the incentive applications (main portal), on the Admin's Incentive TAT page.</summary>
[Route(IncentiveTatController.Api + "/overdue-mail")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class IncentiveOverdueMailController(TatOverdueMail mail, IPortalSettings settings, PortalHost host, ILogger<IncentiveOverdueMailController> log)
    : StaffApiController
{
    [HttpGet]
    public Task<TatOverdueMailController.OverdueMailSettings> Get(CancellationToken ct) =>
        TatOverdueMailController.ReadAsync(mail, settings, host, Scope.Incentives, ct);

    [HttpPut]
    public Task<ActionResult<MessageResponse>> Save(TatOverdueMailController.OverdueMailRequest req, CancellationToken ct) =>
        TatOverdueMailController.SaveAsync(this, ActorId, settings, host, log, Scope.Incentives, req, ct);
}
