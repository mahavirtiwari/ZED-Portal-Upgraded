using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): the page the request mail's link opens (/feedback/answer?t=...), without a sign-in. The token
/// is the permission and names one feedback item only (<see cref="FeedbackLinks"/>); the answers show no unit details beyond
/// what the item is about (step, level, milestone or scheme), so a forwarded mail reveals nothing else. Main portal only.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/feedback-link")]
[EnableRateLimiting(RateLimitPolicies.Sensitive)]
public sealed class FeedbackLinkController(ISqlExecutor db, FeedbackLinks links, ILogger<FeedbackLinkController> log) : ControllerBase
{
    public const string ExpiredMessage = "This feedback link has expired or is not valid. You can give your feedback from your dashboard on the ZED portal or in the ZED MSME app.";

    public sealed record LinkResponse(PendingFeedback Item, bool Answered);

    private async Task<(FeedbackDueRow Due, PendingFeedback Card)?> ItemAsync(string? token, CancellationToken ct)
    {
        if (links.Read(token) is not { } id) return null;
        var store = new FeedbackStore(db);
        if (await store.DueAsync(id, ct) is not { } due) return null;
        if (await store.CardAsync(due, ct) is not { } card) return null;
        return (due, card);
    }

    /// <summary>GET api/feedback-link?t= — the item of the link: its form, whether it was answered.</summary>
    [HttpGet]
    public async Task<ActionResult<LinkResponse>> Get([FromQuery] string? t, CancellationToken ct)
    {
        // 2026-12-19 (security audit L-10): the page sends the token in X-Zed-Link-Token; ?t= still works.
        if (await ItemAsync(LinkTokens.Of(Request, t), ct) is not { } item) return this.Problem400(ExpiredMessage);
        return new LinkResponse(item.Card, item.Due.Status == "Answered");
    }

    /// <summary>The token and the answers to the form (field key → answer).</summary>
    public sealed record AnswerRequest(string? T, Dictionary<string, System.Text.Json.JsonElement>? Answers);

    /// <summary>POST api/feedback-link — the answer (once).</summary>
    [HttpPost]
    public async Task<ActionResult<MessageResponse>> Answer(AnswerRequest req, CancellationToken ct)
    {
        if (await ItemAsync(req.T, ct) is not { } item) return this.Problem400(ExpiredMessage);
        if (await new FeedbackStore(db).AnswerAsync(item.Due, req.Answers, FeedbackRules.Email, ct) is { } problem)
            return this.Problem400(problem);
        log.LogInformation("Feedback {Id} ({Step}) answered from the e-mail link", item.Due.Id, item.Due.StepKey);
        return new MessageResponse("Thank you for your feedback.");
    }

    public sealed record SkipRequest(string? T);

    /// <summary>
    /// POST api/feedback-link/skip — 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login."): changes
    /// nothing (a page opened before still gets OK); the item stays to answer.
    /// </summary>
    [HttpPost("skip")]
    public async Task<ActionResult<MessageResponse>> Skip(SkipRequest req, CancellationToken ct)
    {
        if (await ItemAsync(req.T, ct) is null) return this.Problem400(ExpiredMessage);
        return new MessageResponse(FeedbackRules.StillListed);
    }
}
