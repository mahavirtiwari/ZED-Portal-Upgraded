namespace Zed.Portal.Features.Staff.SiteReview;

/// <summary>
/// 2026-12-03 (the product owner, ZEDM000032 / Bronze: "Parameters are not allocated. It is showing exempted from Assessment"): the
/// legacy SA/plan procedures answer <c>ISNULL(S.AssessorId, 'Exempted from Asssessment')</c> as AllotedAssessorId, so a parameter
/// the lead assessor has not allocated yet (the app's "Start Allocation") read as exempted. Exemption is IsAssessmentExcempted;
/// a missing assessor is "not allocated yet", so the placeholder is dropped here and the pages say so.
/// </summary>
public static class SectionAllotment
{
    public const string AssessorIdField = "AllotedAssessorId";

    /// <summary>The procedures' text for "no assessor" (both spellings: "Assessment" and "Asssessment").</summary>
    public static bool IsPlaceholder(object? value) =>
        value?.ToString()?.Trim() is { Length: > 0 } text && text.StartsWith("Exempted from As", StringComparison.OrdinalIgnoreCase);

    /// <summary>The allotted assessor's id, or null when none is allotted yet.</summary>
    public static object? AssessorId(object? value) => IsPlaceholder(value) ? null : value;

    /// <summary>Drops the placeholder from picked rows (in place).</summary>
    public static List<Dictionary<string, object?>> Clean(List<Dictionary<string, object?>> rows)
    {
        foreach (var r in rows)
            if (r.TryGetValue(AssessorIdField, out var v) && IsPlaceholder(v)) r[AssessorIdField] = null;
        return rows;
    }
}
