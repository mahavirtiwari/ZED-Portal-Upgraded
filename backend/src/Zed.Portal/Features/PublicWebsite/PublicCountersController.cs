using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using static Zed.Portal.Features.PublicWebsite.PublicCounterCatalogue;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>
/// 2027-01-02 (rule 108): the numbers of the public counters page (/zed-in-numbers), without sign-in. Totals only, no unit's detail; from
/// the numbers last counted (<see cref="PublicCounterNumbers"/>), so a visitor never starts a count. Closed until the Admin opens it.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/public/counters")]
[PortalSystems(PortalSystem.Main)]
[EnableRateLimiting(RateLimitPolicies.PublicCounters)]
public sealed class PublicCountersController(IPortalSettings settings, SchemeStore schemes, ILogger<PublicCountersController> log) : ControllerBase
{
    [HttpGet]
    public async Task<PublicCounterView.Response> Get(CancellationToken ct)
    {
        PublicCounterSettings s;
        try
        {
            s = await PublicCounterSettings.ReadAsync(settings, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Public counters: the settings are not readable; the page stays closed");
            s = PublicCounterSettings.Default;
        }
        if (!s.On)
        {
            Response.Headers.CacheControl = "no-store";
            return new PublicCounterView.Response(false);
        }
        Response.Headers.CacheControl = "public, max-age=60";
        return PublicCounterView.Of(s, await PublicCountersAdminController.BenefitsAsync(schemes, log, ct), await PublicCounterNumbers.ReadAsync(settings, ct));
    }
}

/// <summary>Admin → Public website → Counters: what the public page shows, and its preview while it is closed.</summary>
[Route("api/staff/public-website/counters")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class PublicCountersAdminController(IPortalSettings settings, SchemeStore schemes, ILogger<PublicCountersAdminController> log) : StaffApiController
{
    /// <param name="Total">The number now (units or rupees), shown or not.</param>
    public sealed record Item(string Key, string? Name, bool On, decimal Total);

    /// <param name="At">When the numbers were counted; null before the first count.</param>
    public sealed record SettingsResponse(bool On, bool Split, bool States, DateTime? At, IReadOnlyList<Item> Counters, IReadOnlyList<Item> Benefits);

    public sealed record Choice(string Key, bool On);

    public sealed record SaveRequest(bool On, bool Split, bool States, IReadOnlyList<Choice>? Items);

    [HttpGet]
    public async Task<SettingsResponse> Get(CancellationToken ct)
    {
        var s = await PublicCounterSettings.ReadAsync(settings, ct);
        var numbers = await PublicCounterNumbers.ReadAsync(settings, ct);
        var benefits = await BenefitsAsync(schemes, log, ct);
        decimal Total(string key) => numbers?.Cells.Where(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Sum(c => c.Total) ?? 0;
        return new SettingsResponse(s.On, s.Split, s.States, numbers?.At,
            [.. Counters.Select(c => new Item(c.Key, null, s.Shows(c), c.Key == Benefits ? benefits.Where(s.Shows).Sum(b => Total(b.Key)) : Total(c.Key)))],
            [.. benefits.Select(b => new Item(b.Key, b.Name, s.Shows(b), Total(b.Key)))]);
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        var known = Counters.Concat(await BenefitsAsync(schemes, log, ct)).ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        var before = await PublicCounterSettings.ReadAsync(settings, ct);
        var shown = new Dictionary<string, bool>(before.Shown, StringComparer.OrdinalIgnoreCase);
        foreach (var item in req.Items ?? [])
        {
            if (item.Key is null || !known.TryGetValue(item.Key, out var d)) return this.Problem400("One of the counters is not known any more. Please open the page again.");
            // Only a choice that differs from the start is kept, so the value stays small.
            if (item.On == d.ShownAtFirst) shown.Remove(d.Key);
            else shown[d.Key] = item.On;
        }
        var s = new PublicCounterSettings(req.On, req.Split, req.States, shown);
        try
        {
            await settings.SetAsync(PublicCounterSettings.Key, s.Serialize(), ActorId, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Public counters settings not saved by {UserId}", ActorId);
            return this.Problem400("The changes could not be saved (database error); nothing was changed. Please try again, or report it with the time.");
        }
        log.LogInformation("Public counters settings saved by {UserId}: page {On}, split {Split}, states {States}, chosen {Shown}", ActorId,
            s.On ? "on" : "off", s.Split, s.States, string.Join(", ", shown.Select(x => $"{x.Key}={(x.Value ? "on" : "off")}")));
        return new MessageResponse(s.On ? "Saved. The public counters are on." : "Saved. The public counters are off.");
    }

    /// <summary>The page as a visitor would see it with the saved choices, also while it is off.</summary>
    [HttpGet("preview")]
    public async Task<PublicCounterView.Response> Preview(CancellationToken ct) =>
        PublicCounterView.Of(await PublicCounterSettings.ReadAsync(settings, ct), await BenefitsAsync(schemes, log, ct), await PublicCounterNumbers.ReadAsync(settings, ct));

    /// <summary>The benefits with the incentive schemes the Admin defined (the built-in ones alone when these cannot be read).</summary>
    internal static async Task<IReadOnlyList<CounterDef>> BenefitsAsync(SchemeStore schemes, ILogger log, CancellationToken ct)
    {
        try
        {
            return BenefitsOf((await schemes.AllAsync(ct)).Select(d => (d.Code, d.Name)));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Public counters: the incentive schemes are not readable");
            return BenefitsOf([]);
        }
    }
}
