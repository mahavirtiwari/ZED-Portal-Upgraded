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
