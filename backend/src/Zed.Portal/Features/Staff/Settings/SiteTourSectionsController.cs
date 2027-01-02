using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → Site Tour Sections (new in V4): the sections the site assessor app files the site tour photos under, the photos
/// each needs (minimum) and takes (maximum), and the certification levels and NIC sectors each is asked of (none = all).
/// Per system, in the system's own database (dbo.V4Settings, migration 0011; <see cref="SiteTourSections"/>). The mobile API
/// gives each unit its sections, refuses photos beyond a maximum and the closing meeting before every minimum is met. On the
/// Consultancy system they are the sections of the consultant app's site tour (handholding milestones 1 and 3, Silver and Gold); the
/// Admin manages them from the main portal through the portal switch.
/// </summary>
[Route("api/staff/settings/site-tour-sections")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class SiteTourSectionsController(IPortalSettings settings, ISqlExecutor db, PortalHost host, ILogger<SiteTourSectionsController> log) : StaffApiController
{
    public sealed record LevelOption(string Code, string Name);

    /// <param name="Customised">False while the defaults of the redesigned app are in use (nothing saved yet).</param>
    public sealed record SectionsResponse(IReadOnlyList<SiteTourSection> Sections, IReadOnlyList<LevelOption> Levels, bool Customised,
        EvidencePhotoLimits? PhotoLimits = null);

    public sealed record PhotoLimitsRequest(int? Listed, int? Free);

    public sealed record SectionsRequest(IReadOnlyList<SiteTourSection>? Sections);

    [HttpGet]
    public async Task<SectionsResponse> Get(CancellationToken ct)
    {
        // Every level, Bronze too (2026-11-16, the user: a Bronze flow can have an onsite visit, whatever the level's mode; a
        // section limited to Bronze is asked only on such a visit). Handholding (Consultancy) is towards Silver, Gold or
        // (2026-11-16) ZED-X, whose row ZED_CONSULTANT's level table does not have.
        var levels = host.System == PortalSystem.Consultancy
            ? Zed.Core.Data.LevelRegistry.Handholding.Select(l => new LevelOption(l, Zed.Core.Data.LevelRegistry.NameOf(l))).ToList()
            : (await CertLevels.CertificationLevels.AllAsync(db, log, ct)).Select(l => new LevelOption(l.Code, l.Name)).ToList();
        return new SectionsResponse(await SiteTourSections.LoadAsync(settings, ct), levels, !string.IsNullOrWhiteSpace(await settings.GetAsync(SiteTourSections.Key, ct)),
            await EvidencePhotoLimits.NowAsync(settings, ct));
    }

    /// <summary>The whole list, in order (new sections with a key the page made up).</summary>
    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(SectionsRequest req, CancellationToken ct)
    {
        if (SiteTourSections.Problem(req.Sections) is { } problem) return this.Problem400(problem);
        try
        {
            await SiteTourSections.SaveAsync(settings, req.Sections!, UserId, ct);
        }
        catch (SqlException ex) when (PortalSettings.TooLong(ex))
        {
            // 2026-12-13 (Admin audit): main keeps a setting to 2000 characters; this was reported as a missing migration.
            log.LogWarning(ex, "The list is too long for dbo.V4Settings.SettingValue");
            return this.Problem400("The sections are too long to be saved together. Please shorten some names or what to capture, or remove some sections.");
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the site tour sections (is migration 0011 applied?)");
            return this.Problem400("The sections could not be saved. Please ask the administrator to apply database migration 0011.");
        }
        log.LogInformation("Site tour sections saved by {UserId}: {Count} sections, {Active} in use", UserId, req.Sections!.Count, req.Sections.Count(s => s.Active));
        return new MessageResponse("Site tour sections saved. The app uses them when an assessment is next opened.");
    }

    /// <summary>2027-01-02 (rule 77): the photos one listed evidence takes, and a checkpoint with no evidence listed, for applications paid from now on.</summary>
    [HttpPut("photo-limits")]
    public async Task<ActionResult<MessageResponse>> SavePhotoLimits(PhotoLimitsRequest req, CancellationToken ct)
    {
        if (EvidencePhotoLimits.Problem(req.Listed, req.Free) is { } problem) return this.Problem400(problem);
        await EvidencePhotoLimits.SaveAsync(settings, new EvidencePhotoLimits(req.Listed!.Value, req.Free!.Value), DateTime.Now, UserId, ct);
        log.LogInformation("Evidence photo limits saved by {UserId}: {Listed} per evidence, {Free} per checkpoint", UserId, req.Listed, req.Free);
        return new MessageResponse("Evidence photo limits saved.");
    }

    /// <summary>Back to the ten sections of the redesigned app.</summary>
    [HttpDelete]
    public async Task<ActionResult<MessageResponse>> Reset(CancellationToken ct)
    {
        await settings.SetAsync(SiteTourSections.Key, null, UserId, ct);
        log.LogInformation("Site tour sections reset to the defaults by {UserId}", UserId);
        return new MessageResponse("Site tour sections reset to the standard ten sections.");
    }
}
