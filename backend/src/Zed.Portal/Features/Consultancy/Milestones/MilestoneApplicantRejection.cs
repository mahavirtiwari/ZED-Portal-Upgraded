using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-12-16 (the user: "Applicant reject the case, it will go to consultant organization in quality check with his remark"): the
/// unit's last rejection of the milestone (the reasons it ticked, its remark and when; MsmeCertifications.ApplicantReject*, migration
/// 0192), shown on the milestone page while the milestone is being reworked: in the Consultant Organisation's quality check (15) or
/// back with the consultants (13). Written by the main portal (Msme.Handholding.HandholdingRejection).
/// </summary>
public static class MilestoneApplicantRejection
{
    public sealed record Info(string Reasons, string Remarks, DateTime? RejectedOn);

    internal const string Sql =
        "SELECT ApplicantRejectReasons AS Reasons, ApplicantRejectRemarks AS Remarks, ApplicantRejectedOn AS RejectedOn FROM dbo.MsmeCertifications " +
        "WHERE Id = @Id AND CertificationStatus IN (13, 15) AND ApplicantRejectedOn IS NOT NULL;";

    /// <summary>
    /// 2026-12-17 (handholding test: the Consultant Organisation's Quality check list did not say the unit had rejected the
    /// milestone): the milestones in the quality check (15) that the unit rejected. Each milestone has its own row, so the mark
    /// is that milestone's own.
    /// </summary>
    internal const string InQualityCheckSql =
        "SELECT ZedId, Certification, NcCount FROM dbo.MsmeCertifications WHERE CertificationStatus = 15 AND ApplicantRejectedOn IS NOT NULL;";

    private sealed class KeyRow
    {
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public int? NcCount { get; init; }
    }

    public static string Key(string? zedId, string? level, int? milestone) =>
        $"{zedId?.Trim().ToUpperInvariant()}|{level?.Trim().ToUpperInvariant()}|{milestone ?? 0}";

    /// <summary>The keys (<see cref="Key"/>) of the milestones in the quality check that the unit rejected; none before 0192.</summary>
    public static async Task<HashSet<string>> InQualityCheckAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<KeyRow>(InQualityCheckSql, null, ct)).Select(r => Key(r.ZedId, r.Certification, r.NcCount))
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Milestones rejected by the unit not readable (migration 0192 applied?)");
            return [];
        }
    }

    private sealed class Row
    {
        public string? Reasons { get; init; }
        public string? Remarks { get; init; }
        public DateTime? RejectedOn { get; init; }
    }

    /// <summary>The rejection of a milestone being reworked, else null (also before migration 0192).</summary>
    public static async Task<Info?> ReadAsync(ISqlExecutor db, long recordId, ILogger log, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<Row>(Sql, new { Id = recordId }, ct)).FirstOrDefault();
            return row is null ? null : new Info(row.Reasons?.Trim() ?? "", row.Remarks?.Trim() ?? "", row.RejectedOn);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Applicant rejection of milestone record {Id} not readable (migration 0192 applied?)", recordId);
            return null;
        }
    }
}
