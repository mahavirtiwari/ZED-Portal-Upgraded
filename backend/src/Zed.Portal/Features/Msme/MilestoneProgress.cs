using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Data;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-16 (the user, on a milestone's page: "Few more milestones means break this. Further dates are missing in the left
/// hand side."): the steps of one handholding milestone with their dates, for the tracker and the timeline. The legacy
/// procedure gave only "In-progress" for the allocation and the submission (and nothing for the round-robin allotment, whose
/// history line has no step type), so the steps are read here from the milestone's own history lines and record in
/// ZED_CONSULTANT. Each value is "&lt;words&gt; on 16 Dec 2026", "In-progress" or null (not reached).
/// </summary>
public static partial class MilestoneProgress
{
    /// <summary>The fields added to the page's status (the page reads their dates).</summary>
    public static readonly string[] Fields = ["MsPaid", "MsCoAllocated", "MsConsultant", "MsVisit", "MsPlanVisit", "MsQualityCheck", "MsAccepted", "MsRejected"];

    internal const string HistorySql =
        "SELECT StatusType, MAX(CreatedDate) AS CreatedDate FROM ZED_CONSULTANT.dbo.MsmeHistory " +
        "WHERE ZedId = @ZedId AND CertificationType = @Level AND NcCount = @Milestone AND StatusType IS NOT NULL GROUP BY StatusType " +
        "UNION ALL SELECT 'AutoAllotted', MIN(CreatedDate) FROM ZED_CONSULTANT.dbo.MsmeHistory " +
        "WHERE ZedId = @ZedId AND CertificationType = @Level AND NcCount = @Milestone AND StatusType IS NULL AND Descrip LIKE 'Milestone % allotted %';";

    internal const string RowSql =
        "SELECT TOP (1) CertificationStatus, CertificationStatusDate, CertificationBodyUserId, SiteAssessorId, CreatedDate " +
        "FROM ZED_CONSULTANT.dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level AND NcCount = @Milestone ORDER BY Id DESC;";

    public sealed class HistoryDate
    {
        public string? StatusType { get; init; }
        public DateTime? CreatedDate { get; init; }
    }

    public sealed class MilestoneRow
    {
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? SiteAssessorId { get; init; }
        public DateTime? CreatedDate { get; init; }
    }

    [GeneratedRegex(@"^(?<level>.+)Milestone(?<n>\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex MilestoneType();

    /// <summary>The level and milestone of "SilverMilestone2"; null for any other type.</summary>
    public static (string Level, int Milestone)? Parse(string type)
    {
        var m = MilestoneType().Match(type);
        return m.Success ? (m.Groups["level"].Value, int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Adds the milestone's steps to the page's status; leaves it as it is when ZED_CONSULTANT cannot be read.</summary>
    public static async Task AddAsync(ISqlExecutor db, Dictionary<string, object?> status, string zedId, string type, ILogger log, CancellationToken ct)
    {
        if (Parse(type) is not { } p) return;
        try
        {
            var args = new { ZedId = zedId, p.Level, p.Milestone };
            var history = await db.QuerySqlAsync<HistoryDate>(HistorySql, args, ct);
            var row = (await db.QuerySqlAsync<MilestoneRow>(RowSql, args, ct)).FirstOrDefault();
            foreach (var (k, v) in Steps(history, row)) status[k] = v;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Milestone steps of {ZedId} {Type} not readable: the page shows the history descriptions only", zedId, type);
        }
    }

    internal static string Day(DateTime d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The steps from the history dates (latest per step type) and the milestone's record.</summary>
    public static Dictionary<string, string?> Steps(IReadOnlyList<HistoryDate> history, MilestoneRow? row)
    {
        DateTime? On(params string[] types) => types.Select(t => history.FirstOrDefault(h => string.Equals(h.StatusType, t, StringComparison.OrdinalIgnoreCase))?.CreatedDate)
            .FirstOrDefault(d => d is not null);
        string? Text(string words, DateTime? d) => d is { } x ? $"{words} on {Day(x)}" : words;
        const string InProgress = "In-progress";

        var result = Fields.ToDictionary(f => f, _ => (string?)null);
        if (row is null) return result;
        var status = row.CertificationStatus ?? 0;
        bool Has(string? s) => !string.IsNullOrWhiteSpace(s);

        result["MsPaid"] = Text("Paid", On("ApplicationReceived") ?? row.CreatedDate);
        result["MsCoAllocated"] = Has(row.CertificationBodyUserId) ? Text("Allocated", On("CoAlloted", "AutoAllotted") ?? row.CreatedDate) : InProgress;
        var assigned = On("AllocationCompleted", "ScheduledOn");
        result["MsConsultant"] = Has(row.SiteAssessorId) || assigned is not null ? Text("Assigned", assigned)
            : Has(row.CertificationBodyUserId) ? InProgress : null;
        if (On("BdsScheduledOn") is { } visit) result["MsVisit"] = Text("Scheduled", visit);
        else if (result["MsConsultant"] is { } c && c != InProgress) result["MsVisit"] = InProgress;
        if (On("HapScheduledOn") is { } plan) result["MsPlanVisit"] = Text("Scheduled", plan);
        var submitted = On("SubmittedByConsultant");
        var rejected = On(Handholding.HandholdingRejection.HistoryStatus);
        result["MsQualityCheck"] = status is 16 or >= 100 ? Text("Sent to you", submitted ?? row.CertificationStatusDate)
            : status == 15 ? "Quality check in progress" : null;
        if (status >= 100) result["MsAccepted"] = Text("Accepted", On("ApplicantAcceptedOn") ?? row.CertificationStatusDate);
        if (rejected is { } r) result["MsRejected"] = Text("Rejected", r);
        return result;
    }
}
