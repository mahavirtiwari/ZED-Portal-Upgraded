using Zed.Core.Content;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// 2026-12-08 (the product owner, STATUS-NAMESv2): one name per status code of main's certification cases
/// (MsmeCertifications.CertificationStatus) and assessment flow (the case's stored flow, else its level's: <see cref="CaseFlows"/>).
/// The names are page wording (keys staff.caseStatus.*, written by the staff pages' case-status.ts and listed in Administration →
/// Texts, page "Case status"): the standard wording comes from <see cref="PageTextCatalogue"/>, the Admin's from dbo.V4ContentBlocks.
/// Keep <see cref="KeyOf"/> in step with frontend/projects/main/src/app/staff/case-status.ts (CaseStatusNamesTests checks the keys).
/// Code 0 = registered, the fee not paid yet. Surveillance and Handholding keep <see cref="TatCatalog"/>'s names.
/// </summary>
public static class CaseStatusNames
{
    /// <summary>The codes a flow's cases go through, in order (0 = registered, 7 / 17 / 99 the rejections).</summary>
    public static IReadOnlyList<int> CodesOf(string flow) => CaseFlows.Stored(flow) switch
    {
        LevelFlows.Desktop => [0, 1, 2, 3, 4, 5, 6, 7, 99],
        LevelFlows.Onsite or LevelFlows.Remote => [0, 1, 2, 6, 8, 9, 13, 14, 15, 16, 17, 99],
        _ => [0, 1, 2, 3, 5, 6, 8, 9, 13, 14, 15, 16, 17, 99],
    };

    /// <summary>The page-wording key of a status in a flow (null: a code no flow uses).</summary>
    public static string? KeyOf(int code, string? flow)
    {
        var f = CaseFlows.Stored(flow) ?? LevelFlows.DesktopOnsite;
        var remote = f is LevelFlows.Remote or LevelFlows.DesktopRemote;
        var desk = f is LevelFlows.Desktop or LevelFlows.DesktopOnsite or LevelFlows.DesktopRemote;
        var name = code switch
        {
            0 => "registered",
            1 => "paymentDone",
            2 => desk ? "documentsSubmitted" : "allottedToAgency",
            3 => "desktopVerification",
            4 => "desktopNc",
            5 => f == LevelFlows.Desktop ? "desktopDone" : "desktopQualityCheck",
            6 => f switch
            {
                LevelFlows.Desktop => "certified",
                LevelFlows.DesktopRemote => "desktopApprovedRemote",
                LevelFlows.Onsite => "onsiteSchedulePending",
                LevelFlows.Remote => "remoteSchedulePending",
                _ => "desktopApprovedOnsite",
            },
            7 or 17 => "partialRejected",
            8 => remote ? "remoteScheduled" : "onsiteScheduled",
            9 => remote ? "remoteInProgress" : "onsiteInProgress",
            13 => remote ? "remoteSubmitted" : "onsiteSubmitted",
            14 => remote ? "remoteNc" : "onsiteNc",
            15 => remote ? "remoteQualityCheck" : "onsiteQualityCheck",
            16 => "certified",
            99 => "finalRejected",
            _ => null,
        };
        return name is null ? null : $"staff.caseStatus.{name}.label";
    }

    /// <summary>The standard name (the page's own wording); "Status {code}" for a code no flow uses.</summary>
    public static string Standard(int code, string? flow) =>
        KeyOf(code, flow) is { } key && PageTextCatalogue.Find(PortalSystem.Main, key) is { } text ? text.Standard : $"Status {code}";

    /// <summary>The names with the Admin's wording (read once per call; the store keeps its rows for 30 seconds).</summary>
    public static async Task<Namer> LoadAsync(IContentBlockStore store, CancellationToken ct)
    {
        var rows = await store.AllAsync(ct);
        return new Namer(rows.Where(r => r.Key.StartsWith("staff.caseStatus.", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(r.Value.BodyHtml))
            .ToDictionary(r => r.Key, r => r.Value.BodyHtml!.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The names as shown: the Admin's wording, else the standard one.</summary>
    public sealed class Namer(IReadOnlyDictionary<string, string> admin)
    {
        public static readonly Namer Standards = new(new Dictionary<string, string>());

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<TatCatalog.Point>> points = new(StringComparer.OrdinalIgnoreCase);

        public string Name(int code, string? flow) =>
            KeyOf(code, flow) is { } key && admin.TryGetValue(key, out var own) ? own : Standard(code, flow);

        /// <summary>Main's TAT points (<see cref="TatCatalog.Assessment"/>) with this flow's status names; the milestones keep theirs.</summary>
        public IReadOnlyList<TatCatalog.Point> Points(string? flow) =>
            points.GetOrAdd(CaseFlows.Stored(flow) ?? LevelFlows.DesktopOnsite, f => TatCatalog.Assessment
                .Select(p => p.IsStatus && int.TryParse(p.Code, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var c)
                    ? p with { Name = Name(c, f) } : p)
                .ToList());
    }
}
