using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Maintenance;
using Zed.Core.Security;
using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// The handholding case study (2026-12-17, <see cref="ReportPages.CaseStudyAsync"/>): who may open it and when, the same for every
/// entry point. A case's study opens once Milestone 3 is complete (status 16, waiting for the unit's acceptance, or 100 accepted);
/// the unit's own only after it accepted Milestone 3. Admin → Case Study Settings says which readers may open it at all.
/// </summary>
internal static class CaseStudyAccess
{
    public const int Completed = 16, Accepted = 100;

    /// <summary>The case's latest row is Milestone 3, completed (staff) or accepted (the unit).</summary>
    public static bool IsReady(CertificationRecord? record, bool unit) =>
        record is { Nc: DocumentLevels.Milestones } && (record.CertificationStatus == Accepted || (!unit && record.CertificationStatus == Completed));

    /// <summary>The level of the address, when it is a handholding level ("Silver", "Gold", ... as the case record names it).</summary>
    public static string? Level(string? level) =>
        DocumentLevels.Level(level) is { } l && l == level && LevelRegistry.HandholdingLevel(l) is not null ? l : null;

    /// <summary>
    /// The case's stored level: the live round's, or with ?round=n an earlier round kept aside under its label (GoldR1,
    /// <see cref="Zed.Core.Handholding.HandholdingRounds"/>); null for a round out of range.
    /// </summary>
    public static string? Stored(string level, int? round) =>
        round is < 0 or > 99 ? null : Zed.Core.Handholding.HandholdingRounds.Stored(level, round);

    /// <summary>The case study of ZED_CONSULTANT <paramref name="consultancyDb"/> (this host's, or main's read-only connection).</summary>
    public static async Task<ActionResult<CaseStudyView>> BuildAsync(ControllerBase c, ReportPages pages, ISqlExecutor consultancyDb, bool ownDb,
        string zedId, string level, CaseStudyOptions options, bool preview, CancellationToken ct)
    {
        var services = c.HttpContext.RequestServices;
        var portal = services.GetRequiredService<IOptions<PortalOptions>>().Value;
        var env = services.GetRequiredService<IWebHostEnvironment>();
        var config = services.GetRequiredService<IConfiguration>();
        // The site tour sections are the Consultancy portal's (its Admin → Site Tour Sections).
        IPortalSettings tour = ownDb
            ? services.GetRequiredService<IPortalSettings>()
            : new PortalSettings(consultancyDb, services.GetRequiredService<ILogger<PortalSettings>>());
        var roots = MilestoneFiles.Roots(env.ContentRootPath, portal.StorageRoot, config[MilestoneFiles.AppRootSetting]);
        c.Response.Headers.CacheControl = "private, no-store";
        try
        {
            // The unit's products are entered on the main portal only.
            var mainDb = SystemDatabases.Open(services, PortalSystem.Main);
            return await pages.CaseStudyAsync(consultancyDb, mainDb, zedId, level, options, tour, roots, portal.PublicBaseUrl, preview, ct);
        }
        catch (DocumentNotAvailableException)
        {
            return c.NotFound();
        }
    }

    /// <summary>ZED_CONSULTANT: this host's own on the Consultancy portal, else main's read-only connection (null without one).</summary>
    public static (ISqlExecutor? Db, bool Own) Database(ControllerBase c, PortalHost host, ISqlExecutor db) =>
        host.System == PortalSystem.Consultancy ? (db, true) : (SystemDatabases.Open(c.HttpContext.RequestServices, PortalSystem.Consultancy), false);
}

/// <summary>
/// GET api/msme/case-study/{level}: the signed-in unit's case study (the portal's /msme/report/case-study/{level} page), once it
/// accepted Milestone 3 and while Admin lets units open it.
/// </summary>
[Route("api/msme/case-study")]
[PortalSystems(PortalSystem.Main)]
public sealed class MsmeCaseStudyController(IMainSettings settings, ReportPages pages) : MsmeApiController
{
    [HttpGet("{level}")]
    public async Task<ActionResult<CaseStudyView>> Get(string level, int? round, CancellationToken ct)
    {
        if (CaseStudyAccess.Level(level) is null || CaseStudyAccess.Stored(level, round) is not { } l) return this.Problem400("Invalid level.");
        var options = await CaseStudySettings.LoadAsync(settings, ct);
        if (!options.Unit) return NotFound();
        if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return NotFound();
        var record = await AssessmentRecords.CertificationAsync(consultancyDb, ZedId, l, ct);
        if (!CaseStudyAccess.IsReady(record, unit: true)) return NotFound();
        return await CaseStudyAccess.BuildAsync(this, pages, consultancyDb, ownDb: false, ZedId, l, options, preview: false, ct);
    }

    /// <summary>GET api/msme/case-study/available/{level}: whether the unit may open its case study now (the handholding page's button).</summary>
    [HttpGet("available/{level}")]
    public async Task<ActionResult<AvailableResponse>> Available(string level, int? round, CancellationToken ct)
    {
        if (CaseStudyAccess.Level(level) is null || CaseStudyAccess.Stored(level, round) is not { } l) return this.Problem400("Invalid level.");
        var options = await CaseStudySettings.LoadAsync(settings, ct);
        if (!options.Unit || SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return new AvailableResponse(false);
        return new AvailableResponse(CaseStudyAccess.IsReady(await AssessmentRecords.CertificationAsync(consultancyDb, ZedId, l, ct), unit: true));
    }

    public sealed record AvailableResponse(bool Available);
}

/// <summary>
/// GET api/staff/case-study/{zedId}/{level}: a case's study for staff (the portal's /staff/report/case-study/{level}/{zedId} page).
/// Main: Admin. Consultancy: Master Admin and Super Admin (when Admin lets admins open it) and the case's Consultant Organisation
/// (when Admin lets COs open it). GET api/staff/case-study/available: what this sign-in may open (the lists' buttons).
/// </summary>
[Route("api/staff/case-study")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy)]
[StaffRoles(UserRole.Admin, UserRole.MasterAdmin, UserRole.SuperAdmin, UserRole.Agency)]
public sealed class StaffCaseStudyController(ISqlExecutor db, PortalHost host, IMainSettings settings, ReportPages pages) : StaffApiController
{
    public sealed record AvailableResponse(bool Available);

    [HttpGet("available")]
    public async Task<AvailableResponse> Available(CancellationToken ct) => new(Allowed(await CaseStudySettings.LoadAsync(settings, ct)));

    [HttpGet("{zedId}/{level}")]
    public async Task<ActionResult<CaseStudyView>> Get(string zedId, string level, int? round, CancellationToken ct)
    {
        if (!AssessmentInput.IsId(zedId) || CaseStudyAccess.Level(level) is null || CaseStudyAccess.Stored(level, round) is not { } l)
            return this.Problem400("Invalid request.");
        var options = await CaseStudySettings.LoadAsync(settings, ct);
        if (!Allowed(options)) return NotFound();
        var (consultancyDb, own) = CaseStudyAccess.Database(this, host, db);
        if (consultancyDb is null) return NotFound();
        var record = await AssessmentRecords.CertificationAsync(consultancyDb, zedId, l, ct);
        if (!CaseStudyAccess.IsReady(record, unit: false)) return NotFound();
        if ((UserRole)RoleId == UserRole.Agency && !record!.CanView(CurrentUser)) return NotFound();
        return await CaseStudyAccess.BuildAsync(this, pages, consultancyDb, own, zedId, l, options, preview: false, ct);
    }

    /// <summary>The sign-in's role may open case studies on this portal under the Admin's settings.</summary>
    private bool Allowed(CaseStudyOptions options) => ((UserRole)RoleId, host.System) switch
    {
        (UserRole.Admin, PortalSystem.Main) => options.Admin,
        (UserRole.MasterAdmin or UserRole.SuperAdmin, PortalSystem.Consultancy) => options.Admin,
        (UserRole.Agency, PortalSystem.Consultancy) => options.Co,
        _ => false,
    };
}

/// <summary>
/// Admin → Case Study Settings (2026-12-17, main's Admin; the approved design docs/designs/case-study.html): the sections, the
/// figures and their charts, the photos, who may open a case study and the mail (<see cref="CaseStudySettings"/>, one settings
/// row read by every portal through <see cref="IMainSettings"/>). POST preview: a case study drawn with the settings as edited,
/// before they are saved (a given case, else the latest completed one).
/// </summary>
[Route("api/staff/settings/case-study")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class CaseStudySettingsController(IPortalSettings settings, ReportPages pages, ILogger<CaseStudySettingsController> log) : StaffApiController
{
    public sealed record SettingsResponse(CaseStudyOptions Options, IReadOnlyList<CaseStudyGroupDef> Catalogue, bool Customised)
    {
        /// <summary>2026-12-23: the consultant form's fields shown "As a saving" now (Consultancy's Admin → App Forms), to tick.</summary>
        public IReadOnlyList<SavingField> SavingFields { get; init; } = [];
    }

    /// <param name="On">Asked now (its section and the field are switched on).</param>
    public sealed record SavingField(string Key, string Label, string Section, bool On);

    public sealed record PreviewRequest(CaseStudyOptions? Options, string? ZedId, string? Level);

    /// <summary>The latest case whose Milestone 3 is complete (the preview's case when the Admin names none).</summary>
    internal const string LatestCaseSql =
        "SELECT TOP 1 ZedId, Certification FROM dbo.MsmeCertifications WHERE NcCount = @Last AND CertificationStatus IN (16, 100) " +
        "ORDER BY CertificationStatusDate DESC, Id DESC;";

    public sealed class CaseRow
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
    }

    [HttpGet]
    public async Task<SettingsResponse> Get(CancellationToken ct) =>
        new(await CaseStudySettings.LoadAsync(settings, ct), CaseStudySettings.Catalogue,
            !string.IsNullOrWhiteSpace(await settings.GetAsync(CaseStudySettings.Key, ct))) { SavingFields = await SavingFieldsAsync(ct) };

    private async Task<IReadOnlyList<SavingField>> SavingFieldsAsync(CancellationToken ct)
    {
        if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return [];
        try
        {
            var store = new Zed.Core.Forms.SqlAppFormStore(consultancyDb, Microsoft.Extensions.Logging.Abstractions.NullLogger<Zed.Core.Forms.SqlAppFormStore>.Instance);
            var form = await new Zed.Core.Forms.AppForms(store).GetAsync(PortalSystem.Consultancy, Zed.Core.Forms.AppFormCatalogue.ConsultantBasicInfo, ct);
            return form is null ? [] : form.Sections.SelectMany(s => form.CustomFields
                .Where(f => f.Section == s.Key && f.CaseStudy == Zed.Core.Forms.AppFormCaseStudy.Saving)
                .Select(f => new SavingField(f.Key, f.Label, s.Label, s.Enabled && f.Enabled))).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Case study settings: the savings fields could not be read");
            return [];
        }
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(CaseStudyOptions? req, CancellationToken ct)
    {
        if (CaseStudySettings.Problem(req) is { } problem) return this.Problem400(problem);
        try
        {
            await CaseStudySettings.SaveAsync(settings, req!, UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the case study settings");
            return this.Problem400("The settings could not be saved. Please try again.");
        }
        log.LogInformation("Case study settings saved by {UserId}", UserId);
        return new MessageResponse("Case study settings saved.");
    }

    [HttpDelete]
    public async Task<ActionResult<MessageResponse>> Reset(CancellationToken ct)
    {
        await settings.SetAsync(CaseStudySettings.Key, null, UserId, ct);
        log.LogInformation("Case study settings reset to the standard ones by {UserId}", UserId);
        return new MessageResponse("Case study settings reset to the standard ones.");
    }

    [HttpPost("preview")]
    public async Task<ActionResult<CaseStudyView>> Preview(PreviewRequest req, CancellationToken ct)
    {
        var options = req.Options ?? await CaseStudySettings.LoadAsync(settings, ct);
        if (CaseStudySettings.Problem(options) is { } problem) return this.Problem400(problem);
        options = CaseStudySettings.Normalise(options);
        if (SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is not { } consultancyDb) return NotFound();

        string zedId, level;
        if (!string.IsNullOrWhiteSpace(req.ZedId))
        {
            if (!AssessmentInput.IsId(req.ZedId) || CaseStudyAccess.Level(req.Level) is not { } l) return this.Problem400("Invalid request.");
            if (!CaseStudyAccess.IsReady(await AssessmentRecords.CertificationAsync(consultancyDb, req.ZedId, l, ct), unit: false))
                return this.Problem400("This case has not completed Milestone 3 yet.");
            (zedId, level) = (req.ZedId, l);
        }
        else
        {
            CaseRow? row;
            try
            {
                row = (await consultancyDb.QuerySqlAsync<CaseRow>(LatestCaseSql, new { Last = DocumentLevels.Milestones }, ct)).FirstOrDefault();
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Case study preview: the latest completed case could not be read");
                return NotFound();
            }
            // The newest completed case, an earlier round's (GoldR1) included.
            var stored = row?.Certification?.Trim();
            if (row?.ZedId is not { Length: > 0 } id || CaseStudyAccess.Level(Zed.Core.Handholding.HandholdingRounds.LevelOf(stored)) is null || stored is not { } l)
                return this.Problem400("No handholding case has completed Milestone 3 yet.");
            (zedId, level) = (id.Trim(), l);
        }
        return await CaseStudyAccess.BuildAsync(this, pages, consultancyDb, ownDb: false, zedId, level, options, preview: true, ct);
    }
}
