using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Staff.Expenditure;

/// <summary>
/// 2026-12-09 (the user, Expenditure rates: "I want to see the rules also for applicability of rates here and can amend the same
/// based on the statuses"): when each rate applies, edited by the Admin on the rates page and read by <see cref="ExpenditureSweep"/>.
/// One main setting (dbo.V4Settings <see cref="Key"/>, JSON); the Consultancy host reads main's row. No setting = the rules before
/// this change (<see cref="Defaults"/>). A change applies to the cases not counted yet: a counted case keeps its count and rate.
/// <list type="bullet">
/// <item><see cref="Completed"/>: per assessment flow, the status from which a case counts as "Completed" (null = certified: status
/// 16, or 6 with its certificate for Desktop only). A case counts once it is at that status or a later one of its flow
/// (<see cref="CaseFlowCodes"/>), never at a rejection (7, 17, 99). The case's own flow (MsmeCertifications.AssessmentFlow, 0117), else
/// its level's.</item>
/// <item><see cref="Rejected"/>: per flow, which final rejections (99) count at the "Rejected after assessment" rate: after the flow's
/// last step (<see cref="RejectLast"/>, the assessor of that step on the record), after the desktop assessment (<see cref="RejectDesktop"/>)
/// or any rejection after the agency was allotted (<see cref="RejectAny"/>).</item>
/// <item><see cref="SurveillanceAt"/>: the surveillance status from which a visit counts (null = completed: 6 or 16; a later status
/// adds 6 and 16 too, so a desktop surveillance still counts); <see cref="SurveillanceRejected"/>: a visit rejected after it counts.</item>
/// <item><see cref="Milestone"/>: a milestone that is not the level's last counts when the next one is paid (<see cref="NextPaid"/>)
/// or when it is paid itself (<see cref="OwnPaid"/>); <see cref="LastMilestone"/>: the last one when the unit is certified at the
/// level (<see cref="Certified"/>) or when it is paid (<see cref="OwnPaid"/>).</item>
/// </list>
/// </summary>
public sealed record ExpenditureCountRules
{
    public const string Key = "Expenditure.CountRules";

    public const string RejectLast = "last", RejectDesktop = "desktop", RejectAny = "any";
    public const string NextPaid = "nextPaid", OwnPaid = "ownPaid", Certified = "certified";

    public static readonly IReadOnlyList<string> RejectOptions = [RejectLast, RejectDesktop, RejectAny];

    /// <summary>The rejection codes: never counted as "Completed".</summary>
    public static readonly IReadOnlyList<int> Rejections = [7, 17, 99];

    /// <summary>The surveillance statuses in order (TatCatalog.Surveillance).</summary>
    public static readonly IReadOnlyList<int> SurveillanceCodes = [1, 2, 3, 4, 5, 6, 8, 9, 13, 14, 15, 16];

    public Dictionary<string, int?> Completed { get; init; } = [];
    public Dictionary<string, string> Rejected { get; init; } = [];
    public int? SurveillanceAt { get; init; }
    public bool SurveillanceRejected { get; init; } = true;
    public string Milestone { get; init; } = NextPaid;
    public string LastMilestone { get; init; } = Certified;

    public static ExpenditureCountRules Defaults { get; } = new();

    /// <summary>The flow's "Completed" status (null = certified).</summary>
    public int? CompletedOf(string flow) => Completed.GetValueOrDefault(flow);

    public string RejectedOf(string flow) => Rejected.GetValueOrDefault(flow) is { } r && RejectOptions.Contains(r) ? r : RejectLast;

    /// <summary>The statuses of a flow in order, without the registration, the payment and the rejections.</summary>
    public static IReadOnlyList<int> CaseFlowCodes(string flow) =>
        Tat.CaseStatusNames.CodesOf(flow).Where(c => c > 1 && !Rejections.Contains(c)).ToList();

    /// <summary>The flow has a desktop step before its remote / onsite one (the page offers "after the desktop assessment" only then).</summary>
    public static bool HasDesktopStep(string flow) => flow is LevelFlows.DesktopOnsite or LevelFlows.DesktopRemote;

    /// <summary>The flow's certified status (6 for Desktop only, else 16).</summary>
    public static int CertifiedCode(string flow) => flow == LevelFlows.Desktop ? 6 : 16;

    /// <summary>The statuses at which a case of the flow counts "Completed" (null: the certified rule).</summary>
    public IReadOnlyList<int>? ReachedCodes(string flow)
    {
        if (CompletedOf(flow) is not { } at) return null;
        var codes = CaseFlowCodes(flow);
        var i = codes.ToList().IndexOf(at);
        return i < 0 ? null : codes.Skip(i).ToList();
    }

    /// <summary>The surveillance statuses at which a visit counts (6 and 16 always).</summary>
    public IReadOnlyList<int> SurveillanceReached()
    {
        var list = new List<int> { 6, 16 };
        if (SurveillanceAt is { } at && SurveillanceCodes.ToList().IndexOf(at) is var i and >= 0)
            list.AddRange(SurveillanceCodes.Skip(i).Where(c => !list.Contains(c)));
        return list;
    }

    /// <summary>The problem of rules the Admin sent, or null; <paramref name="clean"/> keeps only what differs from the defaults.</summary>
    public static string? Problem(ExpenditureCountRules? input, out ExpenditureCountRules clean)
    {
        clean = Defaults;
        if (input is null) return "Invalid request.";
        var completed = new Dictionary<string, int?>();
        foreach (var (flow, at) in input.Completed ?? [])
        {
            if (!LevelFlows.Flows.Contains(flow)) return "Unknown assessment flow.";
            if (at is not { } code || code == CertifiedCode(flow)) continue;
            if (!CaseFlowCodes(flow).Contains(code)) return $"{LevelFlows.Label(flow)}: please choose a status of that flow.";
            completed[flow] = code;
        }
        var rejected = new Dictionary<string, string>();
        foreach (var (flow, r) in input.Rejected ?? [])
        {
            if (!LevelFlows.Flows.Contains(flow)) return "Unknown assessment flow.";
            if (!RejectOptions.Contains(r)) return $"{LevelFlows.Label(flow)}: please choose when a rejection counts.";
            // 2026-12-13 (Admin audit follow-up): as the page, "after the desktop assessment" only for a flow with a desktop step.
            if (r == RejectDesktop && !HasDesktopStep(flow))
                return $"{LevelFlows.Label(flow)}: it has no desktop step; please choose after the last step or any rejection.";
            if (r != RejectLast) rejected[flow] = r;
        }
        if (input.SurveillanceAt is { } s && s is not (6 or 16) && !SurveillanceCodes.Contains(s)) return "Please choose a surveillance status.";
        if (input.Milestone is not (NextPaid or OwnPaid)) return "Please choose when a milestone counts.";
        if (input.LastMilestone is not (Certified or OwnPaid)) return "Please choose when the last milestone counts.";
        clean = new ExpenditureCountRules
        {
            Completed = completed,
            Rejected = rejected,
            SurveillanceAt = input.SurveillanceAt is 6 or 16 ? null : input.SurveillanceAt,
            SurveillanceRejected = input.SurveillanceRejected,
            Milestone = input.Milestone,
            LastMilestone = input.LastMilestone,
        };
        return null;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static ExpenditureCountRules Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return Defaults;
        try
        {
            var r = JsonSerializer.Deserialize<ExpenditureCountRules>(stored, Json);
            // 2026-12-13: a stored "desktop" of a flow without a desktop step (saved before the check) reads as the standard rule,
            // without dropping the rest of the setting.
            if (r?.Rejected is { } stale && stale.Any(x => x.Value == RejectDesktop && !HasDesktopStep(x.Key)))
                r = r with { Rejected = stale.Where(x => x.Value != RejectDesktop || HasDesktopStep(x.Key)).ToDictionary(x => x.Key, x => x.Value) };
            return r is null || Problem(r, out var clean) is not null ? Defaults : clean;
        }
        catch (JsonException)
        {
            return Defaults;
        }
    }

    internal const string MainSql = "SELECT SettingValue FROM dbo.V4Settings WHERE SettingKey = @Key;";
    internal const string FromConsultancySql = "SELECT SettingValue FROM ZEDCS_V2_LIVE.dbo.V4Settings WHERE SettingKey = @Key;";

    /// <summary>The rules (main's setting; the defaults when none, or when it cannot be read).</summary>
    public static async Task<ExpenditureCountRules> ReadAsync(ISqlExecutor db, PortalHost host, ILogger log, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<string?>(host.System == PortalSystem.Main ? MainSql : FromConsultancySql, new { Key }, ct);
            return Parse(rows.FirstOrDefault());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Expenditure count rules not read: the standard rules apply");
            return Defaults;
        }
    }
}
