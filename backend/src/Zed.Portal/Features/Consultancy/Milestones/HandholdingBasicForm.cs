using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Handholding;
using Zed.Core.Http;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-12-23 (migrations 0270, 0271; the user: "I want to disable the highlighted section … I want to add new section also … Those
/// fields should be the part of final report of case study"): the consultant's Basic Information form of one handholding case, as the
/// Admin had it when the case was paid (Admin → App Forms), with the answers to the Admin's own fields at milestones 1 and 3. The
/// standard figures are in ConsultancyBasicInformation as before. Read by the milestone pages, the milestone reports and the case study.
/// </summary>
public static class HandholdingBasicForm
{
    /// <param name="On">Asked: a section switched off is left out of the pages and reports.</param>
    /// <param name="Renamed">The Admin's name of a standard section, or an added section's name; null: the standard name.</param>
    /// <param name="Fields">The Admin's own fields of the section, in order.</param>
    public sealed record Section(string Key, bool Custom, bool On, int? Milestone, string? Renamed, IReadOnlyList<Field> Fields);

    /// <param name="Milestone">Asked at this milestone only; null = both.</param>
    /// <param name="At1">The answer at milestone 1 as text ("" = none), <paramref name="At3"/> at milestone 3.</param>
    public sealed record Field(string Key, string Label, string Type, int? Milestone, string? CaseStudy, string? Better, string? Figure, string At1, string At3)
    {
        public string At(int milestone) => milestone == 1 ? At1 : At3;
    }

    /// <summary>The form's section of a case study group (<see cref="Documents.CaseStudySettings.Catalogue"/>, the same sections in the same order).</summary>
    public static readonly IReadOnlyDictionary<string, string> Groups = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["occupationalSafety"] = "safety", ["measurementOfTimelyDelivery"] = "delivery", ["plannedMaintenanceCalibration"] = "maintenance",
        ["energyManagement"] = "energy", ["environmentManagement"] = "environment", ["humanResourceManagement"] = "hr",
        ["measurementAnalysis"] = "quality", ["naturalResourcesManagement"] = "resources", ["financialPerformance"] = "finance",
    };

    /// <summary>The standard sections, all on, without fields of the Admin's own (the form cannot be read).</summary>
    public static readonly IReadOnlyList<Section> Standard = Groups.Keys.Select(k => new Section(k, false, true, null, null, [])).ToList();

    /// <param name="db">ZED_CONSULTANT.</param>
    /// <param name="stored">The level as the case record names it (an earlier round's label, GoldR1, included).</param>
    public static async Task<IReadOnlyList<Section>> ReadAsync(ISqlExecutor db, string zedId, string stored, ILogger log, CancellationToken ct)
    {
        try
        {
            var id = Staff.Assessment.AssessmentInput.BaseZedId(zedId);
            var store = new SqlAppFormStore(db, NullLogger<SqlAppFormStore>.Instance);
            var unit = await AppFormUnit.ForAsync(db, id, stored, ct) with { Level = HandholdingRounds.LevelOf(stored) };
            if (await new AppForms(store).GetAsync(PortalSystem.Consultancy, AppFormCatalogue.ConsultantBasicInfo, ct, unit) is not { } form) return Standard;
            var values = form.CustomFields.Any() ? await store.MilestoneValuesAsync(id, stored, ct) : [];
            string Answer(AppField f, int milestone) => AppFormRules.Display(f.Type, values
                .Where(v => string.Equals(v.FormKey, form.Spec.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(v.FieldKey, f.Key, StringComparison.OrdinalIgnoreCase)
                            && (v.Milestone == milestone || (v.Milestone == 0 && milestone == 1)))
                .Select(v => v.Value).FirstOrDefault());
            return form.Sections.Select(s => new Section(s.Key, s.Custom, s.Enabled, s.Milestone, s.Label == s.StandardLabel ? null : s.Label,
                form.CustomFields.Where(f => f.Section == s.Key)
                    .Select(f => (f, field: new Field(f.Key, f.Label, f.Type, f.Milestone, f.CaseStudy, f.CaseStudyBetter, f.CaseStudyFigure, Answer(f, 1), Answer(f, 3))))
                    .Where(x => x.f.Active || x.field.At1.Length > 0 || x.field.At3.Length > 0).Select(x => x.field).ToList())).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The basic information form of {ZedId} {Level} could not be read; the standard sections are shown", zedId, stored);
            return Standard;
        }
    }
}
