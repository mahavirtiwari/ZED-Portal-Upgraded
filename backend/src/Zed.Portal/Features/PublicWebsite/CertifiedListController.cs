using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using S = Zed.Portal.Features.PublicWebsite.CertifiedListSettings;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 107): the public list of certified units (/certified-units), without sign-in. Closed until the Admin opens it. Only the
/// details the Admin shows are sent; never an e-mail, mobile number, PAN, GST number or contact person.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/public/certified-units")]
[PortalSystems(PortalSystem.Main)]
[EnableRateLimiting(RateLimitPolicies.PublicCertifiedList)]
public sealed class CertifiedListController(IPortalSettings settings, CertifiedList list, CertifiedListUnit unit) : ControllerBase
{
    /// <summary>What the page shows and the choices of its filters.</summary>
    [HttpGet("page")]
    public async Task<CertifiedList.PageInfo> Page(CancellationToken ct) => await OpenAsync(ct) is { } s ? await list.PageInfoAsync(s, ct) : new CertifiedList.PageInfo(false);

    [HttpGet]
    public async Task<ActionResult<CertifiedList.Result>> Search([FromQuery] CertifiedListSearch search, CancellationToken ct) =>
        await OpenAsync(ct) is not { } s ? NotFound() : TooLong(search) ? this.Problem400(SearchTooLong) : await list.SearchAsync(s, search, ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CertifiedListUnit.Detail>> Unit(int id, CancellationToken ct) =>
        await OpenAsync(ct) is { } s && await unit.ReadAsync(s, id, ct) is { } d ? d : NotFound();

    [HttpGet("{id:int}/pictures/{no:int}")]
    public async Task<IActionResult> Picture(int id, int no, CancellationToken ct)
    {
        if (await OpenAsync(ct) is not { } s || await unit.PictureAsync(s, id, no, ct) is not { } file) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(file, "image/jpeg");
    }

    private async Task<S?> OpenAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return await S.ReadAsync(settings, ct) is { On: true } s ? s : null;
    }

    internal const string SearchTooLong = "Please search with at most 50 letters.";

    internal static bool TooLong(CertifiedListSearch f) => f.Q is { Length: > CertifiedList.MaxSearch } || new[] { f.Level, f.State, f.District, f.Size, f.Status, f.Sector }.Any(v => v is { Length: > 100 });
}

/// <summary>Admin → Public website → Certified units list: its switches, and the page as people will see it while it is still off (preview).</summary>
[Route("api/staff/public-website/certified-units")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class CertifiedListAdminController(IPortalSettings settings, CertifiedList list, CertifiedListUnit unit, ILogger<CertifiedListAdminController> log) : StaffApiController
{
    public sealed record Item(string Key, bool On, string? Needs);

    public sealed record SettingsResponse(bool On, IReadOnlyList<Item> Items);

    public sealed record Choice(string Key, bool On);

    public sealed record SaveRequest(bool On, IReadOnlyList<Choice>? Items);

    [HttpGet]
    public async Task<SettingsResponse> Get(CancellationToken ct)
    {
        var s = await S.ReadAsync(settings, ct);
        return new SettingsResponse(s.On, [.. S.Details.Select(d => new Item(d.Key, s.Switch(d), d.Needs))]);
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        var changed = new Dictionary<string, bool>((await S.ReadAsync(settings, ct)).Changed);
        foreach (var item in req.Items ?? [])
        {
            if (S.Find(item.Key) is not { } d) return this.Problem400("One of the details is not known any more. Please open the page again.");
            if (item.On == d.ShownAtFirst) changed.Remove(d.Key);
            else changed[d.Key] = item.On;
        }
        var s = new S(req.On, changed);
        try
        {
            await settings.SetAsync(S.Key, s.Serialize(), ActorId, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Certified list settings not saved by {UserId}", ActorId);
            return this.Problem400("The changes could not be saved (database error); nothing was changed. Please try again, or report it with the time.");
        }
        log.LogInformation("Certified list settings saved by {UserId}: page {On}, chosen {Changed}", ActorId, s.On ? "on" : "off",
            string.Join(", ", changed.Select(x => $"{x.Key}={(x.Value ? "on" : "off")}")));
        return new MessageResponse(s.On ? "Saved. The list of certified units is on." : "Saved. The list of certified units is off.");
    }

    [HttpGet("preview/page")]
    public async Task<CertifiedList.PageInfo> PreviewPage(CancellationToken ct) => await list.PageInfoAsync(await S.ReadAsync(settings, ct), ct);

    [HttpGet("preview")]
    public async Task<ActionResult<CertifiedList.Result>> Preview([FromQuery] CertifiedListSearch search, CancellationToken ct) =>
        CertifiedListController.TooLong(search) ? this.Problem400(CertifiedListController.SearchTooLong) : await list.SearchAsync(await S.ReadAsync(settings, ct), search, ct);

    [HttpGet("preview/{id:int}")]
    public async Task<ActionResult<CertifiedListUnit.Detail>> PreviewUnit(int id, CancellationToken ct) =>
        await unit.ReadAsync(await S.ReadAsync(settings, ct), id, ct) is { } d ? d : NotFound();

    [HttpGet("preview/{id:int}/pictures/{no:int}")]
    public async Task<IActionResult> PreviewPicture(int id, int no, CancellationToken ct) =>
        await unit.PictureAsync(await S.ReadAsync(settings, ct), id, no, ct) is { } file ? PhysicalFile(file, "image/jpeg") : NotFound();
}
