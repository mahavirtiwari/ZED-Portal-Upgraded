using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Staff.Settings;

/// <summary>
/// Admin → Questionnaire → ESG Checklist (new in V4): the ESG and Social / OHS questions the apps ask at the assessment
/// (GetEsgChecklist), with their options and the follow-up question shown on Yes or on No. Saved per system's database
/// (dbo.V4EsgChecklist, migration 0022); Reset goes back to the standard checklist. Main and Surveillance only:
/// Consultancy's apps have no ESG checklist. The answers already given keep their question texts.
/// 2026-12-04 (the owner: "make the ESG Checklist Certification level / Sector / NIC Sector wise ... disable in place of
/// remove"): each question can be limited to levels, sectors (Manufacturing / Services) and NIC sectors, and disabled; the
/// apps get only the enabled questions of the unit's level and sectors (GetEsgChecklist, <see cref="EsgUnit"/>).
/// </summary>
[Route("api/staff/settings/esg-checklist")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
public sealed class EsgChecklistController(EsgChecklists checklists, ISqlExecutor db, ILogger<EsgChecklistController> log) : StaffApiController
{
    /// <param name="Levels">The certification levels a question can be limited to (Administration → Certification Levels).</param>
    public sealed record EsgChecklistResponse(EsgChecklistDefinition Checklist, bool Customised, string Version, string? UpdatedBy, DateTime? UpdatedOn,
        IReadOnlyList<AppFormsController.LevelOption>? Levels = null);

    [HttpGet]
    public async Task<EsgChecklistResponse> Get(CancellationToken ct)
    {
        var c = await checklists.GetAsync(ct);
        var levels = (await CertLevels.CertificationLevels.AllAsync(db, log, ct)).Select(l => new AppFormsController.LevelOption(l.Code, l.Name)).ToList();
        return new EsgChecklistResponse(c.Definition, c.Customised, c.Version, c.UpdatedBy, c.UpdatedOn, levels);
    }

    [HttpPut]
    public async Task<ActionResult<MessageResponse>> Save(EsgChecklistDefinition? req, CancellationToken ct)
    {
        var current = await checklists.GetAsync(ct);
        var levels = (await CertLevels.CertificationLevels.AllAsync(db, log, ct)).Select(l => l.Code).ToList();
        var (checklist, error) = EsgChecklistRules.Check(req, levels, current.Definition, EsgChecklistFormat.Standard);
        if (error is not null) return this.Problem400(error);
        try
        {
            await checklists.Store.SaveAsync(EsgChecklistFormat.ToStore(checklist!), UserId, ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not save the ESG checklist (is migration 0022 applied?)");
            return this.Problem400("The checklist could not be saved. Please ask the administrator to apply database migration 0022.");
        }
        log.LogInformation("ESG checklist saved by {UserId}: {Questions} questions", UserId, checklist!.Sections.Sum(s => s.Questions.Count));
        return new MessageResponse("ESG checklist saved. The apps get it the next time they open the checklist.");
    }

    [HttpDelete]
    public async Task<ActionResult<MessageResponse>> Reset(CancellationToken ct)
    {
        try
        {
            await checklists.Store.ResetAsync(ct);
        }
        catch (SqlException ex)
        {
            log.LogError(ex, "Could not reset the ESG checklist (is migration 0022 applied?)");
            return this.Problem400("The checklist could not be reset. Please ask the administrator to apply database migration 0022.");
        }
        log.LogInformation("ESG checklist reset to the standard one by {UserId}", UserId);
        return new MessageResponse("The standard ESG checklist is used again.");
    }
}
