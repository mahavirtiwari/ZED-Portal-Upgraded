using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Portal.Features.Msme.Handholding;
using Zed.Portal.Features.Payments.Consultancy;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-11-16 (approved): the CO's send-back remark reaches the consultants. SP_MONITORING_SEND_BACK_TO_ASSESSOR keeps the
/// remark in dbo.AssessorComments (AssessmentType "Milestone {n}") and sets SendBackStatus 1 with status 13, but nothing showed
/// it: the milestone page and the consultant app now show it while the milestone is back with the consultants, and the
/// lead and co-consultants are mailed.
/// </summary>
public static class MilestoneSendBack
{
    public sealed record Info(string Remarks, DateTime? SentOn);

    internal const string Sql =
        "SELECT TOP (1) A.AssessorRemarks AS Remarks, A.CertificationStatusDate AS SentOn FROM dbo.MsmeCertifications C " +
        "JOIN dbo.AssessorComments A ON A.ZedId = C.ZedId AND A.Certification = C.Certification AND A.AssessmentType = CONCAT('Milestone ', C.NcCount) " +
        "WHERE C.Id = @Id AND C.CertificationStatus = 13 AND C.SendBackStatus = 1 ORDER BY A.Id DESC;";

    private sealed class Row
    {
        public string? Remarks { get; init; }
        public DateTime? SentOn { get; init; }
    }

    /// <summary>The remark of a milestone that is back with the consultants (status 13, sent back), else null.</summary>
    public static async Task<Info?> ReadAsync(ISqlExecutor db, long recordId, ILogger log, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<Row>(Sql, new { Id = recordId }, ct)).FirstOrDefault();
            return string.IsNullOrWhiteSpace(row?.Remarks) ? null : new Info(row.Remarks.Trim(), row.SentOn);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Send-back remark of milestone record {Id} not readable", recordId);
            return null;
        }
    }

    /// <summary>
    /// 2026-12-17 (the user): a send-back reopens the web parts of the lead and the co-consultants. SP_MONITORING_SEND_BACK_TO_ASSESSOR
    /// moves the milestone back to 13 (the lead) but left the co-consultants' web final submit in place, so their parts stayed
    /// locked; they submit again (SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT waits for a NULL status), then the lead. The app stays closed.
    /// </summary>
    internal const string ReopenCoConsultantsSql =
        "UPDATE dbo.AllotedCoAssessors SET WebFinalSubmitStatus = NULL, WebFinalSubmitDate = NULL " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount AND WebFinalSubmitStatus IS NOT NULL;";

    internal const string ConsultantsSql =
        "SELECT LTRIM(RTRIM(Email)) AS Email, UserName FROM dbo.Users WHERE UserId IN (SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(@Ids, ',')) " +
        "AND ISNULL(LTRIM(RTRIM(Email)), '') <> '';";

    private sealed class Consultant
    {
        public string? Email { get; init; }
        public string? UserName { get; init; }
    }

    /// <summary>
    /// 2026-12-24 (the user): mails the Consultant Organisation that the lead consultant submitted a milestone for its quality check
    /// (<see cref="ConsultancyMilestoneSubmittedEmail"/>). The submit is saved before; a failed mail is logged, never thrown.
    /// </summary>
    public static async Task<bool> MailSubmittedAsync(IServiceProvider services, ISqlExecutor db, string? organisationId, string consultantName, string zedId,
        string level, int milestone, ILogger log, CancellationToken ct)
    {
        try
        {
            var org = string.IsNullOrWhiteSpace(organisationId) ? null
                : (await db.QuerySqlAsync<Consultant>(ConsultantsSql, new { Ids = organisationId.Trim() }, ct)).FirstOrDefault();
            if (org?.Email is not { Length: > 3 } to || !to.Contains('@'))
            {
                log.LogWarning("No e-mail of the Consultant Organisation of {ZedId} {Level} milestone {Milestone}; the submitted milestone was not mailed", zedId, level, milestone);
                return false;
            }
            var unit = (await db.QuerySqlAsync<UnitNames.Row>(UnitNames.ByZedIdSql, new { ZedId = zedId }, ct)).FirstOrDefault()?.UnitName;
            var name = HandholdingEligibility.Display(level);
            var html = await services.GetRequiredService<IHtmlTemplateRenderer>().RenderAsync<ConsultancyMilestoneSubmittedEmail>(new Dictionary<string, object?>
            {
                [nameof(ConsultancyMilestoneSubmittedEmail.OrganisationName)] = string.IsNullOrWhiteSpace(org.UserName) ? "Consultant Organisation" : org.UserName.Trim(),
                [nameof(ConsultancyMilestoneSubmittedEmail.ConsultantName)] = string.IsNullOrWhiteSpace(consultantName) ? "The lead consultant" : consultantName.Trim(),
                [nameof(ConsultancyMilestoneSubmittedEmail.UnitName)] = string.IsNullOrWhiteSpace(unit) ? zedId : unit.Trim(),
                [nameof(ConsultancyMilestoneSubmittedEmail.ZedId)] = zedId,
                [nameof(ConsultancyMilestoneSubmittedEmail.Level)] = name,
                [nameof(ConsultancyMilestoneSubmittedEmail.Milestone)] = milestone.ToString(CultureInfo.InvariantCulture),
                [nameof(ConsultancyMilestoneSubmittedEmail.MilestoneName)] = HandholdingEligibility.MilestoneName(milestone),
                [nameof(ConsultancyMilestoneSubmittedEmail.SubmittedOn)] = DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture),
                [nameof(ConsultancyMilestoneSubmittedEmail.LoginUrl)] = ConsultancyPaymentCompletion.ConsultancyLoginUrl(services),
                [nameof(ConsultancyMilestoneSubmittedEmail.PublicBaseUrl)] = ConsultancyDatabase.Portal(services).Value.PublicBaseUrl,
            });
            await services.GetRequiredService<IEmailSender>().SendAsync(new EmailMessage(to,
                $"{name} handholding milestone {milestone} submitted, waiting for your check - {zedId}", html, EmailProfiles.Certification, null, null), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Mail of the submitted milestone {Milestone} of {ZedId} {Level} failed", milestone, zedId, level);
            return false;
        }
    }

    /// <summary>
    /// Mails the lead and the co-consultants (<see cref="ConsultancyMilestoneSendBackEmail"/>, Admin → Email Templates on Consultancy,
    /// with a link to the sign-in); false when nobody could be mailed (the send-back is saved anyway).
    /// </summary>
    public static async Task<bool> MailAsync(IServiceProvider services, ISqlExecutor db, IEnumerable<string?> consultantIds, string zedId, string level,
        int milestone, string remarks, ILogger log, CancellationToken ct)
    {
        try
        {
            var ids = string.Join(',', consultantIds.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase));
            if (ids.Length == 0) return false;
            var people = await db.QuerySqlAsync<Consultant>(ConsultantsSql, new { Ids = ids }, ct);
            var unit = (await db.QuerySqlAsync<UnitNames.Row>(UnitNames.ByZedIdSql, new { ZedId = zedId }, ct)).FirstOrDefault()?.UnitName;
            var templates = services.GetRequiredService<IHtmlTemplateRenderer>();
            var name = HandholdingEligibility.Display(level);
            var sent = false;
            foreach (var p in people.Where(p => !string.IsNullOrWhiteSpace(p.Email)).DistinctBy(p => p.Email!.ToUpperInvariant()))
            {
                var html = await templates.RenderAsync<ConsultancyMilestoneSendBackEmail>(new Dictionary<string, object?>
                {
                    [nameof(ConsultancyMilestoneSendBackEmail.ConsultantName)] = string.IsNullOrWhiteSpace(p.UserName) ? "Consultant" : p.UserName.Trim(),
                    [nameof(ConsultancyMilestoneSendBackEmail.UnitName)] = string.IsNullOrWhiteSpace(unit) ? zedId : unit.Trim(),
                    [nameof(ConsultancyMilestoneSendBackEmail.ZedId)] = zedId,
                    [nameof(ConsultancyMilestoneSendBackEmail.Level)] = name,
                    [nameof(ConsultancyMilestoneSendBackEmail.Milestone)] = milestone.ToString(CultureInfo.InvariantCulture),
                    [nameof(ConsultancyMilestoneSendBackEmail.MilestoneName)] = HandholdingEligibility.MilestoneName(milestone),
                    [nameof(ConsultancyMilestoneSendBackEmail.Remarks)] = remarks,
                    [nameof(ConsultancyMilestoneSendBackEmail.LoginUrl)] = ConsultancyPaymentCompletion.ConsultancyLoginUrl(services),
                    [nameof(ConsultancyMilestoneSendBackEmail.PublicBaseUrl)] = ConsultancyDatabase.Portal(services).Value.PublicBaseUrl,
                });
                await services.GetRequiredService<IEmailSender>().SendAsync(new EmailMessage(p.Email!,
                    $"{name} handholding milestone {milestone} sent back by the Consultant Organisation - {zedId}", html, EmailProfiles.Certification, null, null), ct);
                sent = true;
            }
            return sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Send-back mail of {ZedId} {Level} milestone {Milestone} failed", zedId, level, milestone);
            return false;
        }
    }
}
