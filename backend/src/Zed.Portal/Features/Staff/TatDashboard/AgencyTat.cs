namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (agency audit, approved "Agency's own TAT view" and the agency reports): an assessment agency's own cases of the TAT
/// dashboard's set (<see cref="TatDashboardData"/>, the Assessment module of the main portal; surveillance left out as asked), each in
/// one band: waiting on the unit, past its TAT, due within <see cref="DueSoonDays"/> days, within its TAT, or without a TAT.
/// </summary>
public static class AgencyTat
{
    public const int DueSoonDays = 2;

    public const string Unit = "unit";
    public const string Late = "late";
    public const string DueSoon = "due";
    public const string Within = "within";
    public const string NoTat = "none";

    public static readonly IReadOnlyList<string> Bands = [Late, DueSoon, Within, NoTat, Unit];

    /// <summary>Statuses the desktop assessor and the site (or remote) assessor hold (TatDashboardOwners.Assessment).</summary>
    public static readonly IReadOnlySet<string> DesktopStatuses = new HashSet<string> { "2", "3" };
    public static readonly IReadOnlySet<string> SiteStatuses = new HashSet<string> { "8", "9", "13" };

    /// <summary>The agency's assessment cases (open, and certified in the last <see cref="TatDashboardData.ClosedMonths"/> months).</summary>
    public static IReadOnlyList<TatDashboardCase> Cases(TatDashboardSet set, string agencyId) => Cases(set, agencyId, TatDashboardData.Assessment);

    /// <summary>2026-12-06: the cases of one module: the assessment agency's (main) or the consultant organisation's handholding (Consultancy).</summary>
    public static IReadOnlyList<TatDashboardCase> Cases(TatDashboardSet set, string agencyId, string module) =>
        // 2026-12-24 (agency audit): not a case the agency declined, which waits for the ZED team to allot it to another agency.
        set.Cases.Where(c => c.Module == module && string.Equals(c.AgencyId?.Trim(), agencyId.Trim(), StringComparison.OrdinalIgnoreCase)
            && !(c.Open && c.OwnerType == TatDashboardOwners.OperationAdmin))
            // 2026-12-25: its days from when it got the case, as its TAT dashboard counts them.
            .Select(c => TatDashboardView.HeldSince(c, set.GeneratedAt)).ToList();

    /// <summary>The band of an open case: the unit's turn first (not the agency's delay), then against the TAT.</summary>
    public static string Band(TatDashboardCase c) =>
        c.WaitingOnMsme ? Unit
        : c.LateDays is not { } late ? NoTat
        : late > 0 ? Late
        : late >= -DueSoonDays ? DueSoon
        : Within;

    /// <summary>"Agency", "Assessor", "Unit (MSME)", ...: who holds an open case, as the Excel reports write it.</summary>
    public static string OwnerLabel(string ownerType) => ownerType switch
    {
        TatDashboardOwners.Agency => "Agency",
        TatDashboardOwners.Assessor => "Assessor",
        TatDashboardOwners.Msme => "Unit (MSME)",
        TatDashboardOwners.OperationAdmin => "Operation Admin",
        _ => ownerType,
    };

    /// <summary>One assessor's workload and performance on the agency's cases.</summary>
    /// <param name="Role">"Desktop" or "Site / Remote".</param>
    /// <param name="OpenNow">Open cases the assessor holds now.</param>
    /// <param name="PastTatNow">Of those, past their TAT.</param>
    /// <param name="Certified">Cases the assessor was on that were certified (last 13 months).</param>
    /// <param name="StagesDone">The assessor's stages that ended; measured = with a TAT; within = ended within it.</param>
    public sealed record AssessorLine(string AssessorId, string? AssessorName, string Role, int Cases, int OpenNow, int PastTatNow, int Certified,
        int CasesWithNcs, int StagesDone, int StagesMeasured, int StagesWithinTat, decimal? WithinTatPercent, decimal? AverageStageDays);

    public static IReadOnlyList<AssessorLine> Assessors(IReadOnlyList<TatDashboardCase> cases)
    {
        var lines = new List<AssessorLine>();
        foreach (var (role, desktop) in new[] { ("Desktop", true), ("Site / Remote", false) })
        {
            var statuses = desktop ? DesktopStatuses : SiteStatuses;
            var groups = cases
                .Select(c => (Case: c, Id: desktop ? c.People?.DesktopAssessorId : c.People?.SiteAssessorId, Name: desktop ? c.People?.DesktopAssessorName : c.People?.SiteAssessorName))
                .Where(x => !string.IsNullOrWhiteSpace(x.Id))
                .GroupBy(x => x.Id!.Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups)
            {
                var mine = g.Select(x => x.Case).ToList();
                var holding = mine.Where(c => c.Open && c.OwnerType == TatDashboardOwners.Assessor && string.Equals(c.OwnerId?.Trim(), g.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                var stages = mine.SelectMany(c => c.Steps ?? [])
                    .Where(s => s.Kind == TatDashboardStep.StatusKind && s.AgencyHeld && s.Done && statuses.Contains(s.Key)).ToList();
                var measured = stages.Where(s => s.TatDays is not null).ToList();
                var within = measured.Count(s => !s.Late);
                lines.Add(new AssessorLine(g.Key, g.Select(x => x.Name?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)), role, mine.Count,
                    holding.Count, holding.Count(c => c.Delayed), mine.Count(c => !c.Open), mine.Count(c => c.People?.NcCount > 0),
                    stages.Count, measured.Count, within, measured.Count == 0 ? null : Math.Round(100m * within / measured.Count, 1),
                    stages.Count == 0 ? null : Math.Round((decimal)stages.Average(s => s.Days), 1)));
            }
        }
        return lines.OrderBy(l => l.Role, StringComparer.Ordinal).ThenBy(l => l.AssessorName ?? l.AssessorId, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
