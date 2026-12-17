using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-12-17 (certification test: "No mail at partial rejection"): the NC closure job (SP_ASSESSMENT_DA_AUTO_REJECT) moves an NC not
/// answered by its date to partial rejection (4 → 7, 14 → 17) and mails nobody. The sweep reads the cases the job will move (the
/// procedure's own test, inside the same lock), runs it, and mails the agency and the unit of each case it moved (main).
/// </summary>
public static class PartialRejectionMails
{
    public sealed record ExpiringRow(long Id, string? ZedId, string? Certification, int? CertificationStatus, int? NcCount);

    /// <summary>The procedure's test (migration 0116): an open NC past its closure date whose round the unit has not answered.</summary>
    internal const string ExpiringSql =
        "SELECT CAST(Id AS bigint) AS Id, ZedId, Certification, CertificationStatus, NcCount FROM dbo.MsmeCertifications " +
        "WHERE CertificationStatus IN (4, 14) AND NcFinalClosureDt < GETDATE() AND CHARINDEX('_', ZedId) = 0 " +
        "AND ISNULL(CASE NcCount WHEN 1 THEN Nc1Status WHEN 2 THEN Nc2Status WHEN 3 THEN Nc3Status WHEN 4 THEN Nc4Status WHEN 5 THEN Nc5Status END, 1) = 1;";

    public sealed record MovedRow(long Id, int? CertificationStatus, DateTime? CertificationStatusDate);

    internal const string MovedSql = "SELECT CAST(Id AS bigint) AS Id, CertificationStatus, CertificationStatusDate FROM dbo.MsmeCertifications WHERE Id IN @Ids;";

    /// <summary>The cases the closure job is about to move (call inside the job's lock, right before it).</summary>
    public static async Task<IReadOnlyList<ExpiringRow>> ExpiringAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<ExpiringRow>(ExpiringSql, null, ct)).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The NCs past their closure date could not be read; their partial rejection mails are not sent");
            return [];
        }
    }

    /// <summary>Mails the agency and the unit of each case the job moved to 7 / 17 (the others are left alone).</summary>
    public static async Task MailMovedAsync(IServiceProvider sp, ISqlExecutor db, IReadOnlyList<ExpiringRow> expiring, ILogger log, CancellationToken ct)
    {
        if (expiring.Count == 0) return;
        try
        {
            var moved = (await db.QuerySqlAsync<MovedRow>(MovedSql, new { Ids = expiring.Select(e => e.Id).ToArray() }, ct)).ToDictionary(m => m.Id);
            var mails = CaseStepEmails.Create(sp);
            foreach (var e in expiring)
            {
                if (!moved.TryGetValue(e.Id, out var now) || !PartialRejection.IsPartiallyRejected(now.CertificationStatus)) continue;
                var zedId = e.ZedId?.Trim() ?? "";
                var level = e.Certification?.Trim() ?? "";
                if (zedId.Length == 0 || level.Length == 0) continue;
                var window = PartialRejection.Of(now.CertificationStatusDate ?? DateTime.Now, await PartialRejection.DaysForAsync(db, level, log, ct))!;
                var mailed = await mails.PartialRejectionAsync(zedId, level, site: now.CertificationStatus == ReviewRules.SiteRejected, e.NcCount ?? 0,
                    CaseStepEmails.PartialReason.NcDateExpired, window, ct);
                log.LogInformation("{ZedId} {Certification}: NC {Round} not answered by its date, partially rejected (mailed {Mailed})", zedId, level, e.NcCount, mailed);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Partial rejection mails of the NCs past their closure date failed");
        }
    }
}
