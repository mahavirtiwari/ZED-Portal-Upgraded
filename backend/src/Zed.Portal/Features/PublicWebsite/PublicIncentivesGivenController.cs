using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using S = Zed.Portal.Features.PublicWebsite.PublicIncentiveSettings;

namespace Zed.Portal.Features.PublicWebsite;

/// <param name="Number">The full Udyam or ZED certificate number.</param>
public sealed record PublicIncentiveCheck(string? Number);

/// <summary>
/// 2027-01-02 (rule 101): the public page of the incentives given to ZED certified units (/incentives/submissions), without sign-in. Closed
/// until the Admin opens it. Only the details the Admin shows are sent; never an address, e-mail, mobile number, PAN, bank account or contact
/// person. Banks and departments check one unit by its full number, which is posted so that it stays out of the address and the server's logs.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/public/incentives-given")]
[PortalSystems(PortalSystem.Main)]
[EnableRateLimiting(RateLimitPolicies.PublicIncentives)]
public sealed class PublicIncentivesGivenController(IPortalSettings settings, PublicIncentiveData data, ILogger<PublicIncentivesGivenController> log) : ControllerBase
{
    /// <summary>What the page shows and the choices of its filters.</summary>
    [HttpGet("page")]
    public async Task<ActionResult<PublicIncentiveList.PageInfo>> Page(CancellationToken ct) =>
        await OpenAsync(ct) is { } s ? await ReadAsync(u => PublicIncentiveList.Page(s, u), data, log, ct) : new PublicIncentiveList.PageInfo(false);

    [HttpGet]
    public async Task<ActionResult<PublicIncentiveList.Result>> Search([FromQuery] PublicIncentiveSearch search, CancellationToken ct) =>
        await OpenAsync(ct) is not { } s ? NotFound() : TooLong(search) ? this.Problem400(SearchTooLong) : await ReadAsync(u => PublicIncentiveList.Search(s, u, search), data, log, ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PublicIncentiveList.Detail>> Unit(int id, CancellationToken ct) =>
        await OpenAsync(ct) is { } s ? await ReadAsync(u => PublicIncentiveList.Unit(s, u, id), data, log, ct) : NotFound();

    [HttpPost("check")]
    [EnableRateLimiting(RateLimitPolicies.PublicIncentiveCheck)]
    public async Task<ActionResult<PublicIncentiveList.Detail>> Check(PublicIncentiveCheck check, CancellationToken ct) =>
        await OpenAsync(ct) is not { } s ? NotFound() : await CheckAsync(s, check, data, log, ct);

    private async Task<S?> OpenAsync(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return await S.ReadAsync(settings, ct) is { On: true } s ? s : null;
    }

    internal const string SearchTooLong = "Please search with at most 50 letters.";

    internal static bool TooLong(PublicIncentiveSearch f) => f.Q is { Length: > PublicIncentiveList.MaxSearch } || f.Incentive is { Length: > 2000 }
        || new[] { f.Level, f.State, f.District, f.Size, f.Year, f.Gender, f.Sort }.Any(v => v is { Length: > 100 });

    internal static async Task<ActionResult<PublicIncentiveList.Detail>> CheckAsync(S s, PublicIncentiveCheck check, PublicIncentiveData data, ILogger log, CancellationToken ct) =>
        PublicIncentiveList.FullNumber(s, check.Number) is { } number ? await ReadAsync(u => PublicIncentiveList.Check(s, u, number), data, log, ct)
            : new ObjectResult(new ProblemDetails { Title = "Type the full number.", Status = StatusCodes.Status400BadRequest }) { StatusCode = StatusCodes.Status400BadRequest };

    /// <summary>The answer from the incentives read; 404 when there is none, 503 when they cannot be read.</summary>
    internal static async Task<ActionResult<T>> ReadAsync<T>(Func<IReadOnlyList<PublicIncentiveUnit>, T?> answer, PublicIncentiveData data, ILogger log, CancellationToken ct) where T : class
    {
        try
        {
            return answer(await data.UnitsAsync(ct)) is { } a ? a : new NotFoundResult();
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Public incentives: not readable");
            return new ObjectResult(new ProblemDetails { Title = "The list could not be opened. Please try again.", Status = StatusCodes.Status503ServiceUnavailable }) { StatusCode = StatusCodes.Status503ServiceUnavailable };
        }
    }
}

/// <summary>Admin → Public website → Incentives given: its switches, and the page as people will see it while it is still off (preview).</summary>
[Route("api/staff/public-website/incentives-given")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class PublicIncentivesGivenAdminController(IPortalSettings settings, PublicIncentiveData data, ILogger<PublicIncentivesGivenAdminController> log) : StaffApiController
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
            log.LogError(ex, "Public incentives settings not saved by {UserId}", ActorId);
            return this.Problem400("The changes could not be saved (database error); nothing was changed. Please try again, or report it with the time.");
        }
        log.LogInformation("Public incentives settings saved by {UserId}: page {On}, chosen {Changed}", ActorId, s.On ? "on" : "off",
            string.Join(", ", changed.Select(x => $"{x.Key}={(x.Value ? "on" : "off")}")));
        return new MessageResponse(s.On ? "Saved. The list of incentives is on." : "Saved. The list of incentives is off.");
    }

    [HttpGet("preview/page")]
    public async Task<ActionResult<PublicIncentiveList.PageInfo>> PreviewPage(CancellationToken ct)
    {
        var s = await S.ReadAsync(settings, ct);
        return await PublicIncentivesGivenController.ReadAsync(u => PublicIncentiveList.Page(s, u), data, log, ct);
    }

    [HttpGet("preview")]
    public async Task<ActionResult<PublicIncentiveList.Result>> Preview([FromQuery] PublicIncentiveSearch search, CancellationToken ct)
    {
        if (PublicIncentivesGivenController.TooLong(search)) return this.Problem400(PublicIncentivesGivenController.SearchTooLong);
        var s = await S.ReadAsync(settings, ct);
        return await PublicIncentivesGivenController.ReadAsync(u => PublicIncentiveList.Search(s, u, search), data, log, ct);
    }

    [HttpGet("preview/{id:int}")]
    public async Task<ActionResult<PublicIncentiveList.Detail>> PreviewUnit(int id, CancellationToken ct)
    {
        var s = await S.ReadAsync(settings, ct);
        return await PublicIncentivesGivenController.ReadAsync(u => PublicIncentiveList.Unit(s, u, id), data, log, ct);
    }

    [HttpPost("preview/check")]
    public async Task<ActionResult<PublicIncentiveList.Detail>> PreviewCheck(PublicIncentiveCheck check, CancellationToken ct) =>
        await PublicIncentivesGivenController.CheckAsync(await S.ReadAsync(settings, ct), check, data, log, ct);
}
