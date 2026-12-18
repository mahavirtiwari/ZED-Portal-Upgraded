using System.Data.Common;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): the module's mails, each its own template in Admin -> Email Templates, group Feedback (switched
/// off there = not sent): the request of each step with its signed link (2026-12-09: no ticket mails; feedback on the processes only). A mail
/// failure is logged and never fails the action that caused it.
/// </summary>
public sealed class FeedbackMailer(
    ISqlExecutor db,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IPortalSettings settings,
    FeedbackLinks links,
    IOptions<PortalOptions> portal,
    ILogger<FeedbackMailer> log)
{
    public sealed record UnitRow(string? UnitName, string? EmailId, string? MobileNo, string? StateName);

    public const string UnitSql = "SELECT TOP (1) COALESCE(NULLIF(LTRIM(RTRIM(PUnitName)), ''), EnterpriseName) AS UnitName, EmailId, MobileNo, StateName FROM dbo.Msme WHERE ZedId = @ZedId;";

    /// <summary>
    /// Items of steps that are on whose request mail has not gone out; 2026-12-09 (migration 0153): not of a form whose request e-mail
    /// the Admin switched off. 2026-12-18 (settings review): recorded within the Admin's link days (@Days, Feedback → link days; a fixed
    /// 3 days before, so an item missed longer was never mailed).
    /// </summary>
    public const string UnmailedSql =
        "SELECT TOP (200) " + FeedbackStore.DueColumns + " FROM dbo.FeedbackDue d JOIN dbo.FeedbackSteps s ON s.StepKey = d.StepKey AND s.Enabled = 1 AND s.SendMail = 1 " +
        "WHERE d.MailedOn IS NULL AND d.Status = 'Pending' AND d.CreatedOn >= DATEADD(day, -@Days, SYSUTCDATETIME()) ORDER BY d.Id;";

    public const string MarkMailedSql = "UPDATE dbo.FeedbackDue SET MailedOn = SYSUTCDATETIME() WHERE Id = @Id AND MailedOn IS NULL;";

    public async Task<UnitRow?> UnitAsync(string zedId, CancellationToken ct) =>
        (await db.QuerySqlAsync<UnitRow>(UnitSql, new { ZedId = zedId }, ct)).FirstOrDefault();

    /// <summary>Sends the request mail of every item still waiting for it; the number sent.</summary>
    public async Task<int> SendRequestsAsync(CancellationToken ct)
    {
        var days = FeedbackLinks.Days(await settings.GetAsync(FeedbackLinks.DaysSetting, ct));
        var due = await db.QuerySqlAsync<FeedbackDueRow>(UnmailedSql, new { Days = days }, ct);
        if (due.Count == 0) return 0;
        var steps = (await new FeedbackStore(db).StepsAsync(ct)).ToDictionary(s => s.StepKey, StringComparer.Ordinal);
        var sent = 0;
        foreach (var d in due)
        {
            // Marked first: a mail server that fails is not asked again every sweep (the card stays on the dashboard and in the app).
            await db.ExecuteSqlAsync(MarkMailedSql, new { d.Id }, ct);
            if (!steps.TryGetValue(d.StepKey, out var step)) continue;
            if (await SendRequestAsync(d, step, days, ct)) sent++;
        }
        return sent;
    }

    private async Task<bool> SendRequestAsync(FeedbackDueRow d, FeedbackStepRow step, int days, CancellationToken ct)
    {
        var unit = await UnitAsync(d.ZedId, ct);
        var parameters = new Dictionary<string, object?>
        {
            ["ZedId"] = d.ZedId,
            ["UnitName"] = unit?.UnitName ?? "",
            ["About"] = About(d, step),
            ["Question"] = step.Question,
            ["FeedbackUrl"] = links.PageUrl(d.Id, days),
            ["LinkDays"] = days,
        };
        return d.StepKey switch
        {
            FeedbackSteps.Assessment => await SendAsync<FeedbackAssessmentRequestEmail>(unit?.EmailId, $"Your feedback: assessment completed - {d.ZedId}", parameters, ct),
            FeedbackSteps.Certificate => await SendAsync<FeedbackCertificateRequestEmail>(unit?.EmailId, $"Your feedback: certificate issued - {d.ZedId}", parameters, ct),
            FeedbackSteps.Milestone => await SendAsync<FeedbackMilestoneRequestEmail>(unit?.EmailId, $"Your feedback: handholding milestone completed - {d.ZedId}", parameters, ct),
            FeedbackSteps.Surveillance => await SendAsync<FeedbackSurveillanceRequestEmail>(unit?.EmailId, $"Your feedback: surveillance done - {d.ZedId}", parameters, ct),
            FeedbackSteps.Incentive => await SendAsync<FeedbackIncentiveRequestEmail>(unit?.EmailId, $"Your feedback: incentive paid - {d.ZedId}", parameters, ct),
            // 2026-12-09 (migration 0153): a form the Admin added, one template for all of them with the form's name.
            _ when step.IsCustom => await SendAsync<FeedbackFormRequestEmail>(unit?.EmailId, $"Your feedback: {step.FormName} - {d.ZedId}",
                new Dictionary<string, object?>(parameters) { ["FormName"] = step.FormName ?? "" }, ct),
            _ => false,
        };
    }

    /// <summary>
    /// What an item is about, for the mail (level names from Administration -> Certification Levels); an added form's by its module
    /// (2026-12-09).
    /// </summary>
    public static string About(FeedbackDueRow d, FeedbackStepRow? step = null)
    {
        var level = string.IsNullOrWhiteSpace(d.Level) ? "" : LevelRegistry.NameOf(d.Level.Trim());
        var module = step?.ModuleName ?? FeedbackModules.Of(d.StepKey);
        return module switch
        {
            FeedbackModules.Handholding => level.Length > 0 ? $"Handholding milestone {d.Milestone} ({level})" : $"Handholding milestone {d.Milestone}",
            FeedbackModules.Surveillance => level.Length > 0 ? $"{level} surveillance" : "Surveillance",
            FeedbackModules.Incentives => d.Topic ?? d.SchemeCode ?? (level.Length > 0 ? $"Incentive ({level})" : "Incentive"),
            _ => level.Length > 0 ? $"{level} certification" : "Certification",
        };
    }

    private async Task<bool> SendAsync<TComponent>(string? to, string subject, Dictionary<string, object?> parameters, CancellationToken ct)
        where TComponent : IComponent
    {
        if (string.IsNullOrWhiteSpace(to))
        {
            log.LogInformation("No e-mail for '{Subject}'; mail not sent", subject);
            return false;
        }
        try
        {
            parameters["PublicBaseUrl"] = portal.Value.PublicBaseUrl;
            var html = await templates.RenderAsync<TComponent>(parameters);
            await email.SendAsync(new EmailMessage(to.Trim(), subject, html, EmailProfiles.Default), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Mail '{Subject}' to {To} failed", subject, to);
            return false;
        }
    }

    /// <summary>Runs <paramref name="send"/> and logs a database failure (a mail step never fails its caller).</summary>
    public async Task SafelyAsync(Func<Task> send, string what)
    {
        try
        {
            await send();
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Feedback mail step failed: {What}", what);
        }
    }
}
