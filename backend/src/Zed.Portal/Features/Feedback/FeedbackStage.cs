using System.Globalization;
using Zed.Core.Feedback;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-22 (the user: "note at what stage he has given the feedback"; migration 0266): the stage a feedback item is asked at,
/// kept with the item (dbo.FeedbackDue.StageStatus / StageName) when it is recorded: the case's status code and that status's name
/// as the Admin has it then. Certification: main's status names of the case's flow (Administration -> Texts, <see cref="CaseStatusNames"/>);
/// Handholding, Surveillance and Incentives: the statuses of Administration -> TAT (<see cref="TatCatalog"/>).
/// </summary>
public static class FeedbackStage
{
    public const int MaxStatus = 30;
    public const int MaxName = 200;

    /// <summary>The incentive status at which the standard "Incentive paid" form is asked (the NEFT approval).</summary>
    public const string IncentivePaid = "Paid";

    /// <summary>The status's name in the module (null when the module has no such status or none is given).</summary>
    public static string? NameOf(string module, string? status, string? flow, CaseStatusNames.Namer? namer)
    {
        var code = status?.Trim();
        if (string.IsNullOrEmpty(code)) return null;
        if (module == FeedbackModules.Certification)
            return int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var c) ? Clip((namer ?? CaseStatusNames.Namer.Standards).Name(c, flow), MaxName) : null;
        IReadOnlyList<TatCatalog.Point> points = module switch
        {
            FeedbackModules.Handholding => TatCatalog.Handholding,
            FeedbackModules.Surveillance => TatCatalog.Surveillance,
            FeedbackModules.Incentives => TatCatalog.Incentives,
            _ => [],
        };
        return points.FirstOrDefault(p => p.IsStatus && string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase))?.Name is { } n ? Clip(n, MaxName) : null;
    }

    /// <summary>The event with the case's stage: its status code and that status's name.</summary>
    public static FeedbackEvent WithStage(FeedbackEvent e, string module, int? status, string? flow, CaseStatusNames.Namer? namer)
    {
        var code = status?.ToString(CultureInfo.InvariantCulture);
        return e with { StageStatus = code, StageName = NameOf(module, code, flow, namer) };
    }

    /// <summary>Trimmed text of at most <paramref name="max"/> characters, or null.</summary>
    public static string? Clip(string? value, int max) =>
        value?.Trim() is { Length: > 0 } s ? (s.Length > max ? s[..max] : s) : null;
}
