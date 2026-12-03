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
/// off there = not sent): the request of each step with its signed link, ticket received, ticket reply / resolved. A mail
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
    public sealed record UnitRow(string? EnterpriseName, string? EmailId, string? MobileNo, string? StateName);

    public const string UnitSql = "SELECT TOP (1) EnterpriseName, EmailId, MobileNo, StateName FROM dbo.Msme WHERE ZedId = @ZedId;";

    /// <summary>Items of steps that are on whose request mail has not gone out (recorded in the last three days).</summary>
    public const string UnmailedSql =
        "SELECT TOP (200) " + FeedbackStore.DueColumns + " FROM dbo.FeedbackDue d JOIN dbo.FeedbackSteps s ON s.StepKey = d.StepKey AND s.Enabled = 1 " +
        "WHERE d.MailedOn IS NULL AND d.Status = 'Pending' AND d.CreatedOn >= DATEADD(day, -3, SYSUTCDATETIME()) ORDER BY d.Id;";

    public const string MarkMailedSql = "UPDATE dbo.FeedbackDue SET MailedOn = SYSUTCDATETIME() WHERE Id = @Id AND MailedOn IS NULL;";

    public sealed record TicketMailRow(int Id, string? TicketNo, string ZedId, string Category, string Subject);

    /// <summary>Tickets whose "received" mail has not gone out (an app ticket; the web sends it at once).</summary>
    public const string UnreceiptedSql =
        "SELECT TOP (100) Id, TicketNo, ZedId, Category, Subject FROM dbo.FeedbackTickets " +
        "WHERE ReceivedMailedOn IS NULL AND OpenedOn >= DATEADD(day, -3, SYSUTCDATETIME()) ORDER BY Id;";

    public const string MarkReceiptedSql = "UPDATE dbo.FeedbackTickets SET ReceivedMailedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    public async Task<UnitRow?> UnitAsync(string zedId, CancellationToken ct) =>
        (await db.QuerySqlAsync<UnitRow>(UnitSql, new { ZedId = zedId }, ct)).FirstOrDefault();

    /// <summary>Sends the request mail of every item still waiting for it; the number sent.</summary>
    public async Task<int> SendRequestsAsync(CancellationToken ct)
    {
        var due = await db.QuerySqlAsync<FeedbackDueRow>(UnmailedSql, null, ct);
        if (due.Count == 0) return 0;
        var steps = (await new FeedbackStore(db).StepsAsync(ct)).ToDictionary(s => s.StepKey, StringComparer.Ordinal);
        var days = FeedbackLinks.Days(await settings.GetAsync(FeedbackLinks.DaysSetting, ct));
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
            ["UnitName"] = unit?.EnterpriseName ?? "",
            ["About"] = About(d),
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
            _ => false,
        };
    }

    /// <summary>What an item is about, for the mail (level names from Administration -> Certification Levels).</summary>
    public static string About(FeedbackDueRow d)
    {
        var level = string.IsNullOrWhiteSpace(d.Level) ? "" : LevelRegistry.NameOf(d.Level.Trim());
        return d.StepKey switch
        {
            FeedbackSteps.Milestone => level.Length > 0 ? $"Handholding milestone {d.Milestone} ({level})" : $"Handholding milestone {d.Milestone}",
            FeedbackSteps.Surveillance => level.Length > 0 ? $"{level} surveillance" : "Surveillance",
            FeedbackSteps.Incentive => d.Topic ?? (level.Length > 0 ? $"Incentive ({level})" : "Incentive"),
            _ => level.Length > 0 ? $"{level} certification" : "Certification",
        };
    }

    /// <summary>Sends the "received" mail of every ticket still waiting for it (the app's tickets).</summary>
    public async Task<int> SendReceiptsAsync(CancellationToken ct)
    {
        var tickets = await db.QuerySqlAsync<TicketMailRow>(UnreceiptedSql, null, ct);
        var sent = 0;
        foreach (var t in tickets)
            if (await SendReceivedAsync(t.Id, t.TicketNo ?? "", t.ZedId, t.Category, t.Subject, ct)) sent++;
        return sent;
    }

    /// <summary>The "received" mail of a ticket; marks it sent (also when the unit has no e-mail, so it is not tried again).</summary>
    public async Task<bool> SendReceivedAsync(int ticketId, string ticketNo, string zedId, string category, string subject, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(MarkReceiptedSql, new { Id = ticketId }, ct);
        var unit = await UnitAsync(zedId, ct);
        return await SendAsync<FeedbackTicketReceivedEmail>(unit?.EmailId, $"{category} received: {ticketNo}", new Dictionary<string, object?>
        {
            ["ZedId"] = zedId,
            ["UnitName"] = unit?.EnterpriseName ?? "",
            ["TicketNo"] = ticketNo,
            ["Category"] = category,
            ["Subject"] = subject,
        }, ct);
    }

    /// <summary>The reply mail of a ticket (a reply, or the reply that resolved it).</summary>
    public async Task<bool> SendReplyAsync(string zedId, string ticketNo, string subject, string reply, string status, CancellationToken ct)
    {
        var unit = await UnitAsync(zedId, ct);
        var resolved = status == FeedbackRules.Resolved;
        return await SendAsync<FeedbackTicketReplyEmail>(unit?.EmailId, resolved ? $"Ticket resolved: {ticketNo}" : $"Reply to your ticket: {ticketNo}", new Dictionary<string, object?>
        {
            ["ZedId"] = zedId,
            ["UnitName"] = unit?.EnterpriseName ?? "",
            ["TicketNo"] = ticketNo,
            ["Subject"] = subject,
            ["Reply"] = reply,
            ["StatusText"] = resolved ? "Resolved" : "In progress",
            ["Resolved"] = resolved,
        }, ct);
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
