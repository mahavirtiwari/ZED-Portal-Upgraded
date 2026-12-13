using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-09 (the user: "I want to add one new feedback form ... During creation I can decide the feedback form is for which
/// status with other option"; migration 0153): what can ask an added form. The statuses are those of Administration -> TAT
/// (<see cref="TatCatalog"/>; main's with the Admin's status names of the level's flow, <see cref="CaseStatusNames"/>):
/// <list type="bullet">
/// <item>Certification (main's cases, MsmeCertifications.CertificationStatus), for one level or every level;</item>
/// <item>Handholding (ZED_CONSULTANT's milestones) and Surveillance (ZED_SURVEILLANCE's rounds);</item>
/// <item>Incentives (the Admin's incentive schemes, FinancialAssistance.SchemeStatus): only the statuses whose date the application
/// keeps (<see cref="IncentiveDates"/>), so only applications reaching it after the form was added are asked.</item>
/// </list>
/// One module + status (+ level) has one form: the standard five ask at their own status (<see cref="StandardTriggers"/>) and a
/// second form there is refused (<see cref="Conflict"/>).
/// </summary>
public static class FeedbackTriggers
{
    /// <summary>A status the Admin can choose.</summary>
    public sealed record Status(string Code, string Name);

    /// <summary>A certification level with the statuses its flow goes through.</summary>
    public sealed record Level(string Code, string Name, IReadOnlyList<Status> Statuses);

    /// <summary>A module with its statuses (Certification: every level's names) and, for Certification, its levels.</summary>
    public sealed record Module(string Key, IReadOnlyList<Status> Statuses, IReadOnlyList<Level>? Levels);

    /// <summary>The status a standard form asks at (its own status of the module; the level is every level).</summary>
    public static readonly IReadOnlyDictionary<string, (string Module, string Status)> StandardTriggers = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        [FeedbackSteps.Assessment] = (FeedbackModules.Certification, "13"),
        [FeedbackSteps.Certificate] = (FeedbackModules.Certification, "16"),
        [FeedbackSteps.Milestone] = (FeedbackModules.Handholding, "100"),
        [FeedbackSteps.Surveillance] = (FeedbackModules.Surveillance, "16"),
        [FeedbackSteps.Incentive] = (FeedbackModules.Incentives, SchemeStatusPaid),
    };

    private const string SchemeStatusPaid = "Paid";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): every status a standard form is actually asked at (<see cref="FeedbackSweep.MainEvents"/>,
    /// <see cref="FeedbackSweep.SurveillancesSql"/>), not only its own one above: Assessment completed also at 5 / 6 (desktop-only
    /// cases) and 15 (agency quality check), Certificate issued also at 6 (desktop-only), Surveillance done also at 6 (a desktop
    /// level). Each case keeps its own flow, so these hold for every level: an added form at one of them is refused.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> StandardStatuses = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        [FeedbackSteps.Assessment] = ["5", "6", "13", "15", "16"],
        [FeedbackSteps.Certificate] = ["6", "16"],
        [FeedbackSteps.Milestone] = ["100"],
        [FeedbackSteps.Surveillance] = ["6", "16"],
        [FeedbackSteps.Incentive] = [SchemeStatusPaid],
    };

    /// <summary>
    /// The incentive statuses an added form can ask at: the application's column that dates it, and what else marks it (Approved
    /// and Rejected share the agency's decision date).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (string DateColumn, string? Condition)> IncentiveDates =
        new Dictionary<string, (string, string?)>(StringComparer.Ordinal)
        {
            ["Submitted"] = ("SubmittedOn", null),
            ["WithAgency"] = ("AllotmentDate", null),
            ["Verifying"] = ("AssessorAcceptedOn", null),
            ["OnsiteWithAgency"] = ("OnsiteAllotmentDate", null),
            ["OnsiteVisit"] = ("VisitStartedOn", null),
            ["Approved"] = ("DecidedOn", "(f.SchemeStatus = 'Approved' OR f.VerificationStatus = 6)"),
            ["Rejected"] = ("DecidedOn", "f.SchemeStatus = 'Rejected'"),
        };

    /// <summary>The modules with their statuses and levels (main's status names with the Admin's wording).</summary>
    public static async Task<IReadOnlyList<Module>> CatalogueAsync(ISqlExecutor db, Zed.Core.Content.IContentBlockStore store, ILogger log, CancellationToken ct)
    {
        var namer = await CaseStatusNames.LoadAsync(store, ct);
        var stored = await LevelFlows.StoredAsync(db, log, ct);
        return Catalogue(namer, level => FlowOf(stored, level));
    }

    /// <summary>The catalogue from the status names and each level's flow (kept apart for the tests).</summary>
    public static IReadOnlyList<Module> Catalogue(CaseStatusNames.Namer namer, Func<string, string> flowOf)
    {
        static Status S(TatCatalog.Point p) => new(p.Code, p.Name);
        var levels = LevelRegistry.Codes.Select(code =>
        {
            var flow = flowOf(code);
            var codes = CaseStatusNames.CodesOf(flow).Select(c => c.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
            return new Level(code, LevelRegistry.NameOf(code), namer.Points(flow).Where(p => p.IsStatus && codes.Contains(p.Code)).OrderBy(p => p.Order).Select(S).ToList());
        }).ToList();
        return
        [
            new(FeedbackModules.Certification, namer.Points(LevelFlows.DesktopOnsite).Where(p => p.IsStatus).OrderBy(p => p.Order).Select(S).ToList(), levels),
            new(FeedbackModules.Handholding, TatCatalog.Handholding.Where(p => p.IsStatus).OrderBy(p => p.Order).Select(S).ToList(), null),
            new(FeedbackModules.Surveillance, TatCatalog.Surveillance.Where(p => p.IsStatus).OrderBy(p => p.Order).Select(S).ToList(), null),
            new(FeedbackModules.Incentives, TatCatalog.Incentives.Where(p => IncentiveDates.ContainsKey(p.Code)).OrderBy(p => p.Order).Select(S).ToList(), null),
        ];
    }

    private static string FlowOf(IReadOnlyDictionary<string, LevelFlows.Row> stored, string level)
    {
        var entry = LevelRegistry.Find(level);
        return LevelFlows.FlowOf(stored.GetValueOrDefault(entry?.Code ?? level)?.AssessmentFlow,
            entry?.AssessmentMode ?? (LevelRegistry.IsDesktop(level) ? CertificationLevels.Desktop : CertificationLevels.Site));
    }

    /// <summary>The status's name in the module (and level), or null when the module (level) has no such status.</summary>
    public static string? StatusName(IReadOnlyList<Module> catalogue, string? module, string? level, string? status)
    {
        if (catalogue.FirstOrDefault(m => m.Key == module) is not { } m || string.IsNullOrWhiteSpace(status)) return null;
        var list = level is null ? m.Statuses : m.Levels?.FirstOrDefault(l => string.Equals(l.Code, level, StringComparison.OrdinalIgnoreCase))?.Statuses;
        return list?.FirstOrDefault(s => s.Code == status.Trim())?.Name;
    }

    /// <summary>The stored spelling of a certification level, or null.</summary>
    public static string? LevelCode(string? level) =>
        LevelRegistry.Codes.FirstOrDefault(c => string.Equals(c, level?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The form that already asks at the module's status for the level (the standard five at their own status; an added form not
    /// deleted, on or off), or null. Every level (null) meets each level.
    /// </summary>
    public static FeedbackStepRow? Conflict(IEnumerable<FeedbackStepRow> forms, string? self, string module, string status, string? level)
    {
        // 2026-12-13 (Admin audit follow-up): a standard form meets every status it is asked at (StandardStatuses); the one whose own
        // status it is comes first (16: "Certificate issued", though "Assessment completed" is asked there too).
        var taken = forms.Where(f => f.StepKey != self && !f.IsDeleted && AsksAt(f, module, status, level)).ToList();
        return taken.FirstOrDefault(f => !f.IsCustom && TriggerOf(f) is { } t && t.Status == status) ?? taken.FirstOrDefault();
    }

    /// <summary>Whether the form is asked at the module's status for the level (every level, null, meets each level).</summary>
    private static bool AsksAt(FeedbackStepRow f, string module, string status, string? level)
    {
        if (!f.IsCustom)
            return StandardTriggers.TryGetValue(f.StepKey, out var s) && s.Module == module
                && StandardStatuses.TryGetValue(f.StepKey, out var all) && all.Contains(status, StringComparer.Ordinal);
        return TriggerOf(f) is { } t && t.Module == module && t.Status == status
            && (t.Level is null || level is null || string.Equals(t.Level, level, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The module, status and level that ask a form (the standard five: their own status, every level).</summary>
    public static (string Module, string Status, string? Level)? TriggerOf(FeedbackStepRow f)
    {
        if (!f.IsCustom) return StandardTriggers.TryGetValue(f.StepKey, out var s) ? (s.Module, s.Status, null) : null;
        return f.Module is { Length: > 0 } m && f.TriggerStatus is { Length: > 0 } st ? (m, st, f.Level) : null;
    }
}
