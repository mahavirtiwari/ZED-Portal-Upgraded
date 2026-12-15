using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-04 (agency acceptance window): Administration → TAT, card "Agency acceptance window" — the calendar days an agency has to
/// accept or reject a unit allotted to it, per level (dbo.SectionTypes.AgencyAcceptDays; blank = <see cref="AgencyAcceptance.DefaultDays"/>),
/// and whether a unit not accepted in time is re-allotted automatically (dbo.V4Settings <see cref="AgencyAcceptance.AutoKey"/>; off = it is
/// only listed for the Master Admin). On the TAT page because the window is a turnaround time of the agency's allotment step; under its
/// route so the portal switch edits Surveillance's and Consultancy's own settings from the main portal. Main, Surveillance and
/// (2026-12-15, migration 0179) Consultancy: the Consultant Organisation's acceptance of a handholding milestone.
/// </summary>
[Route("api/staff/settings/tat/acceptance")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance, PortalSystem.Consultancy)]
public sealed class AgencyAcceptanceSettingsController(AgencyAcceptance acceptance, PortalHost host,
    ILogger<AgencyAcceptanceSettingsController> log) : StaffApiController
{
    /// <param name="Days">The level's window; null = the default.</param>
    public sealed record LevelDays(string Code, string Name, int? Days);

    /// <param name="StartedOn">When the feature started (migration 0136); units allotted before are never moved automatically.</param>
    public sealed record AcceptanceSettings(bool AutoReallot, DateTime? StartedOn, int DefaultDays, int MaxDays, IReadOnlyList<LevelDays> Levels);

    public sealed record LevelDaysItem(string? Code, int? Days);

    public sealed record AcceptanceRequest(bool? AutoReallot, IReadOnlyList<LevelDaysItem>? Levels);

    public const string NotSaved = "The acceptance window could not be saved. Please ask the administrator to apply database migration 0136 (Consultancy: 0179).";

    [HttpGet]
    public async Task<AcceptanceSettings> Get(CancellationToken ct)
    {
        var stored = await acceptance.StoredDaysAsync(ct);
        return new AcceptanceSettings(await acceptance.AutoReallotAsync(ct), await acceptance.StartAsync(ct), AgencyAcceptance.DefaultDays, AgencyAcceptance.MaxDays,
            TatStore.Levels(host.System).Select(c => new LevelDays(c, LevelRegistry.NameOf(c), stored.GetValueOrDefault(c))).ToList());
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(AcceptanceRequest req, CancellationToken ct)
    {
        var items = req.Levels ?? [];
        foreach (var i in items)
        {
            if (TatStore.Level(host.System, i.Code) is null) return this.Problem400("Please choose a valid level.");
            if (i.Days is not null and (< 1 or > AgencyAcceptance.MaxDays))
                return this.Problem400($"The days to accept or reject must be from 1 to {AgencyAcceptance.MaxDays} (blank = {AgencyAcceptance.DefaultDays}).");
        }
        if (items.GroupBy(i => TatStore.Level(host.System, i.Code), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            return this.Problem400("Each level can be given once.");
        if (await acceptance.StartAsync(ct) is null) return this.Problem400(NotSaved);

        // 2026-12-13 (Admin audit follow-up): all levels and the switch in one transaction; a level missing here is named.
        string? missing;
        try
        {
            missing = await acceptance.SaveAllAsync(items.Select(i => (TatStore.Level(host.System, i.Code)!, i.Days)).ToList(), req.AutoReallot, ActorId, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "Agency acceptance window ({System}) not saved (is migration 0136 applied?)", host.System);
            return this.Problem400(NotSaved);
        }
        if (missing is not null)
            return this.Problem400($"The level {LevelRegistry.NameOf(missing)} was not found on this portal, so nothing was saved. Please reload the page and try again.");
        log.LogInformation("Agency acceptance window ({System}) saved by {UserId}: automatic re-allotment {Auto}, {Levels} level(s)", host.System, ActorId,
            req.AutoReallot?.ToString() ?? "unchanged", items.Count);
        return new MessageResponse("Agency acceptance window saved.");
    }
}
