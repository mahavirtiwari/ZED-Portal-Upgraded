using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-17 (certification test, Bronze ZEDMSME998371: the NC 1 reply date passed): the ZED MSME app said "Invalid Details." to a
/// late NC answer and "Cannot allow final submit right now. Please check with Assessor Once." to the final submit, and its status
/// kept "NC 1 Raised On ..." while the case was partially rejected. A case past its NC date or partially rejected (desktop 7, site 17)
/// now gets the reason in words, and the app status shows the partial rejection on the NC round it ended in.
/// NcCount 6 is the legacy marker of a partial rejection ("past the NC rounds"): the round is then read from the Nc{n}Status flags.
/// </summary>
internal static class PartialRejectionAppStatus
{
    public sealed record Row(string? Certification, int? CertificationStatus, int? NcCount, int? Nc1Status, int? Nc2Status, int? Nc3Status,
        int? Nc4Status, int? Nc5Status, DateTime? NcFinalClosureDt, DateTime? CertificationStatusDate, bool? IsAutoReject)
    {
        private int? Flag(int n) => n switch { 1 => Nc1Status, 2 => Nc2Status, 3 => Nc3Status, 4 => Nc4Status, 5 => Nc5Status, _ => null };

        /// <summary>The NC round the case is in, or ended in: NcCount 1-5, else (6, the partial rejection marker) the last round flagged.</summary>
        public int Round => NcCount is >= 1 and <= 5 ? NcCount.Value
            : Enumerable.Range(1, 5).Reverse().FirstOrDefault(n => (Flag(n) ?? 0) != 0);

        public bool PartiallyRejected => CertificationStatus is 7 or 17;

        /// <summary>An open NC (4 / 14, not answered) past its date: the hourly sweep moves it to partial rejection.</summary>
        public bool AnswerLate(DateTime now) => CertificationStatus is 4 or 14 && NcCount is >= 1 and <= 5 && (Flag(NcCount.Value) ?? 1) == 1
            && NcFinalClosureDt is { } closes && closes < now;
    }

    internal const string LevelSql =
        "SELECT TOP (1) Certification, CertificationStatus, NcCount, Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status, NcFinalClosureDt, " +
        "CertificationStatusDate, IsAutoReject FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level;";

    internal const string UnitSql =
        "SELECT Certification, CertificationStatus, NcCount, Nc1Status, Nc2Status, Nc3Status, Nc4Status, Nc5Status, NcFinalClosureDt, " +
        "CertificationStatusDate, IsAutoReject FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND CertificationStatus IN (7, 17);";

    private static string Date(DateTime d) => d.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private const string WithAgency = "The application is partially rejected and is with the agency for review.";

    /// <summary>Why the app cannot answer or submit now, for a case past its NC date or partially rejected; null otherwise.</summary>
    internal static string? Reason(Row r, DateTime now)
    {
        var round = r.Round;
        if (round == 0) return null;
        if (r.AnswerLate(now) || (r.PartiallyRejected && r.IsAutoReject == true && r.NcFinalClosureDt is not null))
            return $"The date to answer NC {round} ({Date(r.NcFinalClosureDt!.Value)}) has passed. {WithAgency}";
        if (r.PartiallyRejected)
            return $"The non-conformances were not closed in NC {round}, the last NC round. {WithAgency}";
        return null;
    }

    /// <summary>The app status line of the round a partial rejection ended in (Nc{n}StatusText{level}).</summary>
    internal static string? StatusText(Row r)
    {
        if (!r.PartiallyRejected || r.Round == 0) return null;
        var on = r.CertificationStatusDate is { } d ? $" on {Date(d)}" : "";
        return r.IsAutoReject == true && r.NcFinalClosureDt is { } closes
            ? $"Partially rejected{on}: NC {r.Round} not answered by {Date(closes)}. With the agency for review."
            : $"Partially rejected{on}: NCs not closed in NC {r.Round}, the last NC round. With the agency for review.";
    }

    /// <summary>The reason for one level, read only when the app is refused (null when the case is not late or partially rejected).</summary>
    public static async Task<string?> ReasonAsync(ISqlExecutor db, string? zedId, string level, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return null;
        try
        {
            return (await db.QuerySqlAsync<Row>(LevelSql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault() is { } r
                ? Reason(r, DateTime.Now) : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Partial rejection of {ZedId} {Level} not read", zedId, level);
            return null;
        }
    }

    /// <summary>Puts the partial rejection on the NC round line of a status row (SP_APP_MSME_STATUS, ZED-X / V4 levels merged).</summary>
    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?> row, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || row.Count == 0) return;
        try
        {
            foreach (var r in await db.QuerySqlAsync<Row>(UnitSql, new { ZedId = zedId }, ct))
            {
                if (StatusText(r) is not { } text || LevelRegistry.Canonical(r.Certification?.Trim()) is not { } level) continue;
                row[$"Nc{r.Round}StatusText{level}"] = text;
            }
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Partial rejections of {ZedId} not read for the app status", zedId);
        }
    }
}
