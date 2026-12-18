using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-18 (settings review + flows review N2, migration 0251): the agency's mail of an allotment made by the database's round robin
/// at a unit's final submit (SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN[_SILVER_GOLD], SP_V4_AUTO_ALLOT_AGENCY, from the ZED MSME app or the
/// web). SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN only marks the allotment's history row (AgencyAllotmentHistory.MailPending = 1);
/// this sends the Admin's "Assessment allotted to the agency" (<see cref="DesktopAssessmentEmails.Kind.AllottedToAgency"/>) with the
/// level's acceptance window and the portal's address, as the Master Admin's allotment does. A unit allotted to another agency
/// meanwhile gets no mail for the earlier one. Two portal servers may both run it: each row is claimed first.
/// </summary>
public sealed class AllotmentMails(ISqlExecutor db, IServiceProvider services, ILogger<AllotmentMails> log)
{
    internal const string ClaimSql = """
        UPDATE TOP (20) dbo.AgencyAllotmentHistory SET MailPending = 0
        OUTPUT inserted.Id, inserted.ZedId, inserted.CertificationType AS Certification, LTRIM(RTRIM(inserted.AgencyId)) AS AgencyId
        WHERE MailPending = 1;
        """;

    internal const string StillAllottedSql =
        "SELECT COUNT(*) AS N FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND LTRIM(RTRIM(CertificationBodyUserId)) = @AgencyId;";

    public sealed class PendingRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? AgencyId { get; init; }
    }

    public sealed class CountRow
    {
        public int N { get; init; }
    }

    /// <summary>Sends the waiting mails (up to 20 a run); returns how many were sent.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        IReadOnlyList<PendingRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<PendingRow>(ClaimSql, null, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Allotment mails not readable (is migration 0251 applied?)");
            return 0;
        }
        var sent = 0;
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.ZedId) || string.IsNullOrWhiteSpace(r.Certification) || string.IsNullOrWhiteSpace(r.AgencyId)) continue;
            var args = new { ZedId = AssessmentInput.Ansi(r.ZedId.Trim(), 50), Certification = AssessmentInput.Ansi(r.Certification.Trim(), 50),
                AgencyId = AssessmentInput.Ansi(r.AgencyId.Trim(), 50) };
            if ((await db.QuerySqlAsync<CountRow>(StillAllottedSql, args, ct)).FirstOrDefault()?.N is not > 0)
            {
                log.LogInformation("{ZedId} {Level}: allotted to another agency since {Agency}'s round-robin allotment; no mail", r.ZedId, r.Certification, r.AgencyId);
                continue;
            }
            await DesktopAssessmentEmails.Create(services).SendAsync(DesktopAssessmentEmails.Kind.AllottedToAgency, r.ZedId.Trim(), r.Certification.Trim(), null, ct);
            sent++;
        }
        return sent;
    }
}

/// <summary>On the main portal: <see cref="AllotmentMails"/> one minute after start, then every minute (AllotmentMail:SweepMinutes; 0 = off).</summary>
public sealed class AllotmentMailSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<AllotmentMailSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("AllotmentMail:SweepMinutes", 1);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Allotment mail sweep", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<AllotmentMails>().RunAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Allotment mail sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
