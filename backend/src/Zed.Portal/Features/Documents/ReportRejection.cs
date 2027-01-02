using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// 2026-12-17 (e2e, two Bronze Desktop + Onsite cases rejected by the system): why a case was rejected, from its history
/// (dbo.MsmeHistory, renamed with the case to ZedId_D_n) and its NC reply date (MsmeCertifications.NcFinalClosureDt).
/// <list type="bullet">
/// <item><see cref="Cause"/>: what made it a partial rejection: <c>notAnswered</c> (NC <see cref="Round"/> not answered by
/// <see cref="AnswerBy"/>, SP_ASSESSMENT_DA_AUTO_REJECT's line) or <c>stillOpen</c> (NCs still open after the last round
/// <see cref="Round"/>, the final submits' "Assessor Rejected in NC 5" line, written whatever the Admin's round count); '' unknown.</item>
/// <item><see cref="Decision"/>: who made it final: <c>system</c> (not reviewed within <see cref="ReviewDays"/> days,
/// <see cref="Staff.Monitoring.PartialRejection"/>) <c>agency</c> (the agency's Reject) or <c>masterAdmin</c> (the Master Admin's, 2027-01-02); '' unknown.</item>
/// </list>
/// The report words these (Admin → Texts); the rejection mail gets <see cref="Sentence"/>.
/// </summary>
public sealed record ReportPageRejection(string Cause, int Round, string AnswerBy, string PartialOn, string Decision, int ReviewDays, string RejectedOn)
{
    public static readonly ReportPageRejection Unknown = new("", 0, "", "", "", 0, "");

    /// <summary>The NC rounds' raise dates by round ("December 17, 2026"), for the assessment journey.</summary>
    public IReadOnlyDictionary<int, string> RaisedOn { get; init; } = new Dictionary<int, string>();

    internal const string HistorySql =
        "SELECT CAST(Id AS bigint) AS Id, StatusType, Descrip, CreatedDate FROM dbo.MsmeHistory " +
        "WHERE ZedId = @ZedId AND CertificationType = @Certification ORDER BY Id;";

    internal sealed record HistoryRow(long Id, string? StatusType, string? Descrip, DateTime? CreatedDate);

    internal const string ClosureSql =
        "SELECT TOP (1) NcFinalClosureDt FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    internal sealed record ClosureRow(DateTime? NcFinalClosureDt);

    public const string AutoRejectedType = "Certification auto Rejected due to NC closure time is exceeded";
    public const string AssessorRejectedType = "Assessor Rejected in NC ";

    private static readonly Regex RaisedType = new(@"^Nc(\d+)Raised$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex WithinDays = new(@"within (\d+) days", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The case's reason; <see cref="Unknown"/> when its history cannot be read.</summary>
    public static async Task<ReportPageRejection> LoadAsync(ISqlExecutor db, string recordId, string level, ILogger log, CancellationToken ct)
    {
        var args = new { ZedId = AssessmentInput.Ansi(recordId, 100), Certification = AssessmentInput.Ansi(level) };
        try
        {
            var history = await db.QuerySqlAsync<HistoryRow>(HistorySql, args, ct);
            var closure = (await db.QuerySqlAsync<ClosureRow>(ClosureSql, args, ct)).FirstOrDefault()?.NcFinalClosureDt;
            return From(history, closure);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Rejection reason of {ZedId} {Level} not read", recordId, level);
            return Unknown;
        }
    }

    internal const string ManyHistorySql =
        "SELECT CAST(H.Id AS bigint) AS Id, H.ZedId, H.CertificationType, H.StatusType, H.Descrip, H.CreatedDate, C.NcFinalClosureDt FROM dbo.MsmeHistory H " +
        "OUTER APPLY (SELECT TOP (1) NcFinalClosureDt FROM dbo.MsmeCertifications WHERE ZedId = H.ZedId AND Certification = H.CertificationType ORDER BY Id DESC) C " +
        "WHERE H.ZedId IN @ZedIds AND (H.StatusType LIKE 'Nc%Raised' OR H.StatusType IN @Types OR H.StatusType LIKE 'Assessor Rejected in NC %') ORDER BY H.Id;";

    internal sealed record ManyHistoryRow(long Id, string? ZedId, string? CertificationType, string? StatusType, string? Descrip, DateTime? CreatedDate, DateTime? NcFinalClosureDt);

    /// <summary>2026-12-24: the reasons of a list's rejected cases, by "ZED ID|level"; those not readable are left out.</summary>
    public static async Task<IReadOnlyDictionary<string, ReportPageRejection>> LoadManyAsync(ISqlExecutor db, IEnumerable<string> recordIds, ILogger log, CancellationToken ct)
    {
        var result = new Dictionary<string, ReportPageRejection>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var chunk in recordIds.Select(i => i.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(1000))
                foreach (var g in (await db.QuerySqlAsync<ManyHistoryRow>(ManyHistorySql,
                             new { ZedIds = chunk, Types = new[] { AutoRejectedType, Staff.Monitoring.CaseHistory.Rejected } }, ct))
                         .GroupBy(r => $"{r.ZedId?.Trim()}|{r.CertificationType?.Trim()}", StringComparer.OrdinalIgnoreCase))
                    result[g.Key] = From(g.Select(r => new HistoryRow(r.Id, r.StatusType, r.Descrip, r.CreatedDate)).ToList(), g.First().NcFinalClosureDt);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Rejection reasons of the list not read");
        }
        return result;
    }

    internal static ReportPageRejection From(IReadOnlyList<HistoryRow> history, DateTime? answerBy)
    {
        var raised = new Dictionary<int, string>();
        string cause = "", partialOn = "", decision = "", rejectedOn = "";
        var days = 0;
        foreach (var h in history)
        {
            var type = h.StatusType?.Trim() ?? "";
            if (RaisedType.Match(type) is { Success: true } m && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var n))
                raised[n] = Date(h.CreatedDate);
            else if (type.Equals(AutoRejectedType, StringComparison.OrdinalIgnoreCase)) (cause, partialOn) = ("notAnswered", Date(h.CreatedDate));
            else if (type.StartsWith(AssessorRejectedType, StringComparison.OrdinalIgnoreCase)) (cause, partialOn) = ("stillOpen", Date(h.CreatedDate));
            else if (type.Equals(Staff.Monitoring.CaseHistory.Rejected, StringComparison.OrdinalIgnoreCase))
            {
                var text = h.Descrip?.Trim() ?? "";
                rejectedOn = Date(h.CreatedDate);
                if (text.StartsWith("Rejected by the system", StringComparison.OrdinalIgnoreCase))
                {
                    decision = "system";
                    days = WithinDays.Match(text) is { Success: true } d && int.TryParse(d.Groups[1].Value, CultureInfo.InvariantCulture, out var v) ? v : 0;
                }
                else if (text.StartsWith("Rejection confirmed by " + Staff.Monitoring.CaseHistory.MasterAdminName, StringComparison.OrdinalIgnoreCase)) decision = "masterAdmin";
                else if (text.StartsWith("Rejection confirmed by", StringComparison.OrdinalIgnoreCase)) decision = "agency";
            }
        }
        var round = raised.Count > 0 ? raised.Keys.Max() : 0;
        return new ReportPageRejection(cause, cause.Length > 0 ? round : 0, cause == "notAnswered" ? Date(answerBy) : "", partialOn, decision, days, rejectedOn)
            { RaisedOn = raised };
    }

    private static string Date(DateTime? d) => d?.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture) ?? "";

    /// <summary>The reason in words, for the rejection mail's {{Reason}}; '' when not known.</summary>
    public string Sentence()
    {
        var why = Cause switch
        {
            "notAnswered" => Round > 0
                ? $"The reply to non-conformance round {Round} was not submitted{(AnswerBy.Length > 0 ? $" by {AnswerBy}" : "")}."
                : $"The reply to the non-conformances was not submitted{(AnswerBy.Length > 0 ? $" by {AnswerBy}" : "")}.",
            "stillOpen" => Round > 0
                ? $"Non-conformances were still open after round {Round}, the last round allowed."
                : "Non-conformances were still open after the last round allowed.",
            _ => "",
        };
        var final = Decision switch
        {
            "system" => ReviewDays > 0
                ? $"The assessment agency did not review the partial rejection within {ReviewDays} days, so the application was rejected."
                : "The assessment agency did not review the partial rejection in time, so the application was rejected.",
            "agency" => "The assessment agency confirmed the rejection.",
            "masterAdmin" => "The ZED team confirmed the rejection.",
            _ => "",
        };
        return string.Join(" ", new[] { why, final }.Where(s => s.Length > 0));
    }
}
