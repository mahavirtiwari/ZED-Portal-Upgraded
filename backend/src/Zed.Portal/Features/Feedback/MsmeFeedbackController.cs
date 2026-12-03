using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Msme.Schemes;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): the signed-in MSME's feedback on the web: the pending cards of the dashboard (answer or skip),
/// and "My feedback" (anytime feedback, suggestion or complaint as a ticket, with the replies). The ZED ID is always the
/// sign-in's. Nothing here names who handled the case: the unit rates a step, the Admin sees who it was about.
/// </summary>
[Route("api/msme/feedback")]
public sealed class MsmeFeedbackController(
    ISqlExecutor db,
    FeedbackMailer mailer,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<MsmeFeedbackController> log) : MsmeApiController
{
    private FeedbackStore Store => new(db);

    /// <summary>GET api/msme/feedback/pending — the unit's open feedback cards (steps that are on).</summary>
    [HttpGet("pending")]
    public async Task<ActionResult<IReadOnlyList<PendingFeedback>>> Pending(CancellationToken ct)
    {
        try
        {
            return Ok(await Store.PendingAsync(ZedId, ct));
        }
        catch (DbException ex)
        {
            // Before migration 0128 the dashboard still opens: no cards.
            log.LogWarning(ex, "Feedback cards not read for {ZedId}", ZedId);
            return Ok(Array.Empty<PendingFeedback>());
        }
    }

    public sealed record AnswerRequest(int Stars, IReadOnlyList<string>? Reasons, string? Comment);

    /// <summary>POST api/msme/feedback/pending/{id} — the answer to one of the unit's own cards.</summary>
    [HttpPost("pending/{id:int}")]
    public async Task<ActionResult<MessageResponse>> Answer(int id, AnswerRequest req, CancellationToken ct)
    {
        if (await Store.OwnDueAsync(ZedId, id, ct) is not { } due) return NotFound();
        if (await Store.AnswerAsync(due, req.Stars, req.Reasons, req.Comment, FeedbackRules.Web, ct) is { } problem) return this.Problem400(problem);
        log.LogInformation("Feedback {Id} ({Step}) answered on the web by {ZedId}", id, due.StepKey, ZedId);
        return new MessageResponse("Thank you for your feedback.");
    }

    /// <summary>POST api/msme/feedback/pending/{id}/skip — hides the card (it may still be answered from the e-mail link).</summary>
    [HttpPost("pending/{id:int}/skip")]
    public async Task<ActionResult<MessageResponse>> Skip(int id, CancellationToken ct)
    {
        if (await Store.OwnDueAsync(ZedId, id, ct) is null) return NotFound();
        await Store.SkipAsync(ZedId, id, ct);
        return new MessageResponse("Skipped.");
    }

    public sealed record CategoryDto(int Id, string Category, string Name);

    /// <summary>GET api/msme/feedback/categories — the sub-categories the Admin keeps on, per category.</summary>
    [HttpGet("categories")]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> Categories(CancellationToken ct) =>
        Ok((await Store.CategoriesAsync(ct)).Where(c => c.Enabled).Select(c => new CategoryDto(c.Id, c.Category, c.Name)).ToList());

    /// <summary>GET api/msme/feedback/tickets — the unit's tickets with the replies (newest first).</summary>
    [HttpGet("tickets")]
    public async Task<ActionResult<IReadOnlyList<MyFeedbackTicket>>> Tickets(CancellationToken ct) =>
        Ok(await Store.TicketsOfAsync(ZedId, ct));

    public sealed record CreatedResponse(string Message, int Id, string TicketNo);

    /// <summary>POST api/msme/feedback/tickets (multipart: category, categoryId, subject, message, file) — a new ticket.</summary>
    [HttpPost("tickets")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    [RequestSizeLimit(FeedbackAttachments.MaxBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = FeedbackAttachments.MaxBytes + 64 * 1024)]
    public async Task<ActionResult<CreatedResponse>> Create([FromForm] string? category, [FromForm] int? categoryId, [FromForm] string? subject,
        [FromForm] string? message, IFormFile? file, CancellationToken ct)
    {
        var categories = await Store.CategoriesAsync(ct);
        if (FeedbackRules.TicketProblem(category, categoryId, categories, subject, message, out var cat, out var cleanSubject, out var cleanMessage) is { } problem)
            return this.Problem400(problem);
        string? attachment = null;
        if (file is not null)
        {
            string? ext;
            await using (var s = file.OpenReadStream())
                ext = await FeedbackAttachments.KindAsync(s, file.Length, ct);
            if (ext is null) return this.Problem400(FeedbackAttachments.Problem);
            attachment = await SchemeUploads.SaveAsync(SchemeUploads.StorageRoot(env, portal.Value), ZedId, FeedbackAttachments.Folder, file, ext, ct);
            if (attachment is null) return this.Problem400("The file could not be saved. Please try again.");
        }
        var created = await Store.CreateTicketAsync(ZedId, cat, categoryId, cleanSubject, cleanMessage, attachment, FeedbackRules.Web, ct);
        if (created is null) return this.Problem400("Your message could not be saved. Please try again.");
        log.LogInformation("Feedback ticket {TicketNo} ({Category}) opened on the web by {ZedId}", created.TicketNo, cat, ZedId);
        await mailer.SafelyAsync(() => mailer.SendReceivedAsync(created.Id, created.TicketNo ?? "", ZedId, cat, cleanSubject, ct), "ticket received mail");
        return new CreatedResponse($"Thank you. Your ticket number is {created.TicketNo}.", created.Id, created.TicketNo ?? "");
    }

    /// <summary>GET api/msme/feedback/tickets/{id}/attachment — the file the unit attached to its own ticket.</summary>
    [HttpGet("tickets/{id:int}/attachment")]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        var name = await Store.AttachmentOfAsync(ZedId, id, ct);
        if (name is null) return NotFound();
        var full = SchemeUploads.Find(SchemeUploads.StorageRoot(env, portal.Value), ZedId, FeedbackAttachments.Folder, name);
        return full is null ? NotFound() : SchemeUploads.Serve(this, full);
    }
}
