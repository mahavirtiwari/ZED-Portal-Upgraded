using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>
/// "Reject milestone n" of handholding (2026-12-16, the user: "Applicant reject the case, it will go to consultant organization in
/// quality check with his remark. Please provide multiple checkbox for the rejection regions."). The milestone that waits for the
/// unit's acceptance (status 16) goes back to the Consultant Organisation's quality check (15) with the reasons the unit ticked
/// (<see cref="MilestoneRejectionReasons"/>) and its remark, kept on the milestone's row (0192) and as a history line; the case is
/// not rejected and the Consultant Organisation is mailed (<see cref="ConsultancyMilestoneRejectedEmail"/>). It then reviews the
/// milestone (sends it back to the consultant if needed) and submits it again for the unit's acceptance.
/// </summary>
public static class HandholdingRejection
{
    public const string HistoryStatus = "ApplicantRejectedOn";
    public const string Failed = "The milestone could not be rejected. Please try again.";

    internal const string RejectSql =
        "UPDATE ZED_CONSULTANT.dbo.MsmeCertifications SET CertificationStatus = 15, CertificationStatusDate = GETDATE(), " +
        "ApplicantRejectedOn = GETDATE(), ApplicantRejectReasonIds = @ReasonIds, ApplicantRejectReasons = @Reasons, ApplicantRejectRemarks = @Remarks " +
        "WHERE ZedId = @ZedId AND Certification = @Level AND NcCount = @Milestone AND CertificationStatus = 16;";

    internal const string HistorySql =
        "INSERT INTO ZED_CONSULTANT.dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType, NcCount) " +
        "VALUES (@ZedId, @Descrip, GETDATE(), @Level, '" + HistoryStatus + "', @Milestone);";

    internal const string OrganisationSql =
        "SELECT TOP (1) u.Email, u.UserName AS OrganisationName, COALESCE(NULLIF(LTRIM(RTRIM(m.PUnitName)), ''), m.EnterpriseName) AS UnitName FROM ZED_CONSULTANT.dbo.MsmeCertifications c " +
        "LEFT JOIN ZED_CONSULTANT.dbo.Users u ON u.UserId = c.CertificationBodyUserId " +
        "LEFT JOIN ZED_CONSULTANT.dbo.Msme m ON m.ZedId = c.ZedId " +
        "WHERE c.ZedId = @ZedId AND c.Certification = @Level AND c.NcCount = @Milestone ORDER BY c.Id DESC;";

    public sealed record Organisation(string? Email, string? OrganisationName, string? UnitName);

    /// <summary>
    /// 2026-12-21 (the user: a milestone the applicant rejected "is back to the consultant organization under the quality check.
    /// This is the correct flow. However, it is also visible in completed section ... It should not be visible in completed
    /// section."): a milestone the unit rejected is reworked (with the Consultant Organisation, or back with the consultant) until
    /// the Consultant Organisation completes it again (16, waiting for the unit's acceptance once more); until then it is in no
    /// "Completed" list. The condition on a ZED_CONSULTANT dbo.MsmeCertifications row (no alias).
    /// </summary>
    public const string ReworkCondition = "ApplicantRejectedOn IS NOT NULL AND CertificationStatus < 16";

    /// <summary>The rows (ids) of a list that the unit rejected and that are not completed again yet (<see cref="ReworkCondition"/>).</summary>
    public const string ReworkIdsSql = "SELECT Id FROM dbo.MsmeCertifications WHERE Id IN @Ids AND " + ReworkCondition + ";";

    /// <param name="Error">Why the milestone was not rejected (nothing changed); null when rejected.</param>
    public sealed record Result(string? Error, string Message);

    public static async Task<Result> RejectAsync(IServiceProvider services, ISqlExecutor db, string zedId, string level, int milestone,
        IReadOnlyList<MilestoneRejectionReason> reasons, string remarks, ILogger log, CancellationToken ct)
    {
        var status = await HandholdingEligibility.StatusAsync(db, zedId, log, ct);
        if (HandholdingEligibility.Int(status, HandholdingEligibility.CompletionColumn(level, milestone)) != HandholdingEligibility.AwaitingAcceptance)
            return new(string.Format(CultureInfo.InvariantCulture, HandholdingAcceptance.NotWaiting, milestone), "");

        var ids = string.Join(",", reasons.Select(r => r.Id));
        var texts = string.Join("; ", reasons.Select(r => r.Text));
        if (texts.Length > MilestoneRejectionReasons.MaxStoredTexts) texts = texts[..MilestoneRejectionReasons.MaxStoredTexts];
        if (ids.Length > MilestoneRejectionReasons.MaxStoredIds) ids = ids[..MilestoneRejectionReasons.MaxStoredIds];
        var descrip = $"Rejected by the applicant: {texts} – {remarks}";
        if (descrip.Length > 2000) descrip = descrip[..1999] + "…";
        try
        {
            var changed = await db.InTransactionAsync(async tx =>
            {
                var rows = await tx.ExecuteSqlAsync(RejectSql, new
                {
                    ReasonIds = ids, Reasons = texts, Remarks = remarks, ZedId = zedId, Level = level, Milestone = milestone,
                }, ct);
                if (rows == 0) return false;
                await tx.ExecuteSqlAsync(HistorySql, new { ZedId = zedId, Descrip = descrip, Level = level, Milestone = milestone }, ct);
                return true;
            }, ct);
            if (!changed) return new(string.Format(CultureInfo.InvariantCulture, HandholdingAcceptance.NotWaiting, milestone), "");
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Handholding {ZedId}/{Level}: milestone {Milestone} could not be rejected", zedId, level, milestone);
            return new(Failed, "");
        }
        log.LogInformation("{ZedId} rejected {Level} handholding milestone {Milestone} ({Reasons}); back to the Consultant Organisation's quality check",
            zedId, level, milestone, ids);

        await MailOrganisationAsync(services, db, zedId, level, milestone, texts, remarks, log, ct);
        return new(null, $"Milestone {milestone} rejected. It has gone back to your Consultant Organisation with your reasons and remark.");
    }

    /// <summary>Tells the Consultant Organisation; a mail that fails is logged, the rejection stands.</summary>
    private static async Task MailOrganisationAsync(IServiceProvider services, ISqlExecutor db, string zedId, string level, int milestone,
        string reasons, string remarks, ILogger log, CancellationToken ct)
    {
        try
        {
            var org = (await db.QuerySqlAsync<Organisation>(OrganisationSql, new { ZedId = zedId, Level = level, Milestone = milestone }, ct)).FirstOrDefault();
            var to = org?.Email?.Trim();
            if (to is not { Length: > 3 } || !to.Contains('@'))
            {
                log.LogWarning("Handholding {ZedId}/{Level}: the Consultant Organisation of milestone {Milestone} has no e-mail; the rejection was not mailed", zedId, level, milestone);
                return;
            }
            var templates = services.GetRequiredService<IHtmlTemplateRenderer>();
            var portal = services.GetRequiredService<IOptions<PortalOptions>>().Value;
            var name = HandholdingEligibility.Display(level);
            var html = await templates.RenderAsync<ConsultancyMilestoneRejectedEmail>(new Dictionary<string, object?>
            {
                [nameof(ConsultancyMilestoneRejectedEmail.OrganisationName)] = org!.OrganisationName ?? "Consultant Organisation",
                // 2026-12-17: the unit's name (the plant name, else the enterprise name), and a link to the Consultancy sign-in.
                [nameof(ConsultancyMilestoneRejectedEmail.UnitName)] = string.IsNullOrWhiteSpace(org.UnitName) ? zedId : org.UnitName.Trim(),
                [nameof(ConsultancyMilestoneRejectedEmail.EnterpriseName)] = string.IsNullOrWhiteSpace(org.UnitName) ? zedId : org.UnitName.Trim(),
                [nameof(ConsultancyMilestoneRejectedEmail.LoginUrl)] = Zed.Portal.Features.Payments.Consultancy.ConsultancyPaymentCompletion.ConsultancyLoginUrl(services),
                [nameof(ConsultancyMilestoneRejectedEmail.ZedId)] = zedId,
                [nameof(ConsultancyMilestoneRejectedEmail.Level)] = name,
                [nameof(ConsultancyMilestoneRejectedEmail.Milestone)] = milestone.ToString(CultureInfo.InvariantCulture),
                [nameof(ConsultancyMilestoneRejectedEmail.MilestoneName)] = HandholdingEligibility.MilestoneName(milestone),
                [nameof(ConsultancyMilestoneRejectedEmail.RejectedOn)] = DateTime.Now.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
                [nameof(ConsultancyMilestoneRejectedEmail.Reasons)] = reasons,
                [nameof(ConsultancyMilestoneRejectedEmail.Remarks)] = remarks,
                [nameof(ConsultancyMilestoneRejectedEmail.PublicBaseUrl)] = portal.PublicBaseUrl,
            });
            await services.GetRequiredService<IEmailSender>().SendAsync(
                new EmailMessage(to, $"{name} handholding milestone {milestone} rejected by the unit - {zedId}", html, EmailProfiles.Certification), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Handholding {ZedId}/{Level}: the rejection of milestone {Milestone} could not be mailed to the Consultant Organisation", zedId, level, milestone);
        }
    }
}
