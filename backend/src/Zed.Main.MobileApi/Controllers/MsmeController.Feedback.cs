using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-03 (the product owner approved the Feedback module): the ZED MSME app's feedback. GetFeedback gives the home card's
/// pending items (question and reason ticks of the Admin), the unit's tickets with the replies and the sub-categories;
/// SubmitFeedback / SkipFeedback answer or hide one item; SubmitFeedbackTicket opens a feedback, suggestion or complaint
/// (optional PDF, JPG or PNG up to 5 MB, saved in the unit's Photos/{ZedId}/Feedback folder, where the portal reads it). The
/// logic is <see cref="FeedbackStore"/>, the same as the web's; the unit is always the token's (userName). The "received" mail
/// of an app ticket goes with the main portal's feedback sweep (this host has no mail templates).
/// </summary>
public sealed partial class MsmeController
{
    public sealed record AppFeedbackItem(int id, string step, string? level, int? milestone, string? schemeCode, string? topic,
        string question, IReadOnlyList<string> reasons, string createdOn);

    public sealed record AppFeedbackReply(string reply, string repliedOn, string status);

    public sealed record AppFeedbackTicket(int id, string ticketNo, string category, string? subCategory, string subject, string message,
        bool hasAttachment, string channel, string status, string openedOn, string? resolvedOn, IReadOnlyList<AppFeedbackReply> replies);

    public sealed record AppFeedbackCategory(int id, string category, string name);

    /// <summary>A UTC time of the module (SYSUTCDATETIME) as Indian time text (UTC+05:30) for the app.</summary>
    private static string Ist(DateTime utc) => utc.AddMinutes(330).ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The pending items, the tickets and the sub-categories of the unit.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> GetFeedback(BaseServiceRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        try
        {
            var pending = (await store.PendingAsync(zedId, ct))
                .Select(p => new AppFeedbackItem(p.Id, p.Step, p.Level, p.Milestone, p.SchemeCode, p.Topic, p.Question, p.Reasons, Ist(p.CreatedOn))).ToList();
            var tickets = (await store.TicketsOfAsync(zedId, ct))
                .Select(t => new AppFeedbackTicket(t.Id, t.TicketNo, t.Category, t.SubCategory, t.Subject, t.Message, !string.IsNullOrEmpty(t.AttachmentName),
                    t.Channel, t.Status, Ist(t.OpenedOn), t.ResolvedOn is { } r ? Ist(r) : null,
                    t.Replies.Select(x => new AppFeedbackReply(x.Reply, Ist(x.RepliedOn), x.Status)).ToList())).ToList();
            var categories = (await store.CategoriesAsync(ct)).Where(c => c.Enabled).Select(c => new AppFeedbackCategory(c.Id, c.Category, c.Name)).ToList();
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending, tickets, categories });
        }
        catch (DbException ex)
        {
            // Before migration 0128 the home screen still opens: nothing to show.
            log.LogWarning(ex, "Msme/GetFeedback not read for {ZedId}", zedId);
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending = Array.Empty<AppFeedbackItem>(), tickets = Array.Empty<AppFeedbackTicket>(), categories = Array.Empty<AppFeedbackCategory>() });
        }
    }

    /// <summary>The answer to one of the unit's own items.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> SubmitFeedback(FeedbackAnswerRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        if (await store.OwnDueAsync(zedId, request.id, ct) is not { } due) return Fail("This feedback is no longer asked.");
        if (await store.AnswerAsync(due, request.stars, request.reasons, request.comment, FeedbackRules.App, ct) is { } problem) return Fail(problem);
        log.LogInformation("Feedback {Id} ({Step}) answered in the app by {ZedId}", request.id, due.StepKey, zedId);
        return LegacyJson(new { status = "1", errorMessage = (string?)null, message = "Thank you for your feedback." });
    }

    /// <summary>"Not now": the item leaves the home card (the e-mail link still answers it).</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> SkipFeedback(FeedbackSkipRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        if (await store.OwnDueAsync(zedId, request.id, ct) is null) return Fail("This feedback is no longer asked.");
        await store.SkipAsync(zedId, request.id, ct);
        return LegacyJson(new { status = "1", errorMessage = (string?)null });
    }

    /// <summary>A feedback, suggestion or complaint with an optional file (file_data).</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    [RequestSizeLimit(FeedbackAttachments.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = FeedbackAttachments.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> SubmitFeedbackTicket(FeedbackTicketRequest request, IFormFile? file_data, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        var categories = await store.CategoriesAsync(ct);
        if (FeedbackRules.TicketProblem(request.category, request.categoryId, categories, request.subject, request.message,
                out var category, out var subject, out var message) is { } problem)
            return Fail(problem);
        string? attachment = null;
        if (file_data is { Length: > 0 })
        {
            string? ext;
            await using (var s = file_data.OpenReadStream())
                ext = await FeedbackAttachments.KindAsync(s, file_data.Length, ct);
            if (ext is null) return Fail(FeedbackAttachments.Problem);
            // The portal's upload name (time stamp and random hex), so its staff and the unit's web page can open the file.
            attachment = DateTime.Now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)) + ext;
            var full = Path.Combine(Storage.Folder("Photos", zedId, FeedbackAttachments.Folder), attachment);
            await using (var fs = System.IO.File.Create(full))
                await file_data.CopyToAsync(fs, ct);
        }
        var created = await store.CreateTicketAsync(zedId, category, request.categoryId, subject, message, attachment, FeedbackRules.App, ct);
        if (created is null) return Fail("Your message could not be saved. Please try again.");
        log.LogInformation("Feedback ticket {TicketNo} ({Category}) opened in the app by {ZedId}", created.TicketNo, category, zedId);
        return LegacyJson(new { status = "1", errorMessage = (string?)null, ticketNo = created.TicketNo, message = $"Thank you. Your ticket number is {created.TicketNo}." });
    }
}
