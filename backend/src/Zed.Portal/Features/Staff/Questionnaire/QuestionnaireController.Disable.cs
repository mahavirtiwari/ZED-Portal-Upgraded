using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Questionnaire;

/// <summary>
/// 2026-12-09 (the user: "keep option to disable requirements also"): a requirement of a parameter can be disabled and enabled
/// again, as a parameter can (0092). A disabled requirement stays in the questionnaire (shown greyed, editable) and in every
/// application already paid; applications paid from then on do not get it (migration 0150: the paid procedures take it out of
/// the unit's copy, Zed.Portal ConsultancyParameters for handholding). dbo.Requirements.IsDisabled: 1 = disabled, NULL = in use.
/// The last requirement in use of a parameter cannot be disabled: the Admin disables the parameter instead.
/// </summary>
public sealed partial class QuestionnaireController
{
    internal const string DisabledSql =
        "SELECT RequirementCode FROM dbo.Requirements WHERE SectionType = @SectionType AND SectionCode = @SectionCode AND IsDisabled = 1;";
    internal const string DisableUpdateSql =
        "UPDATE dbo.Requirements SET IsDisabled = CASE WHEN @Disabled = 1 THEN 1 END " +
        "WHERE Id = @Id AND SectionType = @SectionType AND SectionCode = @SectionCode;";

    public sealed record DisableRequest(bool Disabled);

    /// <summary>The codes of the parameter's disabled requirements; null before migration 0150 (nothing can be disabled then).</summary>
    internal async Task<HashSet<string>?> DisabledCodesAsync(Section section, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<string?>(DisabledSql, new { SectionType = section.Type, SectionCode = section.Code }, ct))
                .Select(c => (c ?? "").Trim()).ToHashSet(StringComparer.Ordinal);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Disabled requirements not readable (is migration 0150 applied?)");
            return null;
        }
    }

    [HttpPut("{id:long}/disabled")]
    public async Task<ActionResult<MessageResponse>> SetDisabled(string sectionType, string sectionCode, long id, DisableRequest req, CancellationToken ct)
    {
        var section = await SectionAsync(sectionType, sectionCode, ct);
        if (section is null) return NotFound();
        if (await DisabledCodesAsync(section, ct) is null)
            return this.Problem400("Requirements cannot be disabled yet. Please ask the administrator to apply database migration 0150.");
        var requirements = await LoadAsync(section, ct);
        var requirement = requirements.FirstOrDefault(r => r.Id == id);
        if (requirement is null) return NotFound();
        if (requirement.IsDisabled == req.Disabled)
            return new MessageResponse(req.Disabled ? "The requirement is already disabled." : "The requirement is already in use.");
        if (req.Disabled && !requirements.Any(r => r.Id != id && !r.IsDisabled))
            return this.Problem400("This is the parameter's last requirement in use. To stop asking it, disable the parameter instead.");
        await db.ExecuteSqlAsync(DisableUpdateSql,
            new { Id = id, SectionType = section.Type, SectionCode = section.Code, Disabled = req.Disabled ? 1 : 0 }, ct);
        log.LogInformation("Requirement {Id} ({Type}/{Code}.{Requirement}) {Action} by {Actor}", id, section.Type, section.Code,
            requirement.RequirementCode, req.Disabled ? "disabled" : "enabled", UserId);
        return new MessageResponse(req.Disabled
            ? $"Requirement {section.Code}.{requirement.RequirementCode} disabled. Applications paid from now on will not have it; applications already paid keep it."
            : $"Requirement {section.Code}.{requirement.RequirementCode} enabled. Applications paid from now on will have it.");
    }
}
