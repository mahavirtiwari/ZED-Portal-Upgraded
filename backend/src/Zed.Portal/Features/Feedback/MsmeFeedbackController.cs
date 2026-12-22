using System.Text.Json;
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
/// 2026-12-03 (Feedback module): the signed-in MSME's feedback on the web: the pending cards of the dashboard (answer or skip).
/// 2026-12-09 (the user): feedback on the processes only, not a ticketing system: no tickets; each card is the step's form of
/// the Admin (<see cref="FeedbackForms"/>). The ZED ID is always the sign-in's. Nothing here names who handled the case: the unit rates a step, the Admin sees who it was about.
/// </summary>
[Route("api/msme/feedback")]
public sealed class MsmeFeedbackController(
    ISqlExecutor db,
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

    /// <summary>2026-12-22: the Feedback page: the cards still to answer (those put off too) and the feedback the unit gave.</summary>
    public sealed record MyFeedback(IReadOnlyList<PendingFeedback> Waiting, IReadOnlyList<GivenFeedback> Given);

    /// <summary>
    /// GET api/msme/feedback/mine — 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback
    /// what he has given"; approved design): the Feedback page's two lists, the unit's own only.
    /// </summary>
    [HttpGet("mine")]
    public async Task<ActionResult<MyFeedback>> Mine(CancellationToken ct)
    {
        try
        {
            return new MyFeedback(await Store.WaitingAsync(ZedId, ct), await Store.GivenAsync(ZedId, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Feedback page not read for {ZedId}", ZedId);
            return new MyFeedback([], []);
        }
    }

    /// <summary>The answers to the card's form (field key → answer).</summary>
    public sealed record AnswerRequest(Dictionary<string, JsonElement>? Answers);

    /// <summary>POST api/msme/feedback/pending/{id} — the answer to one of the unit's own cards.</summary>
    [HttpPost("pending/{id:int}")]
    public async Task<ActionResult<MessageResponse>> Answer(int id, AnswerRequest req, CancellationToken ct)
    {
        if (await Store.OwnDueAsync(ZedId, id, ct) is not { } due) return NotFound();
        if (await Store.AnswerAsync(due, req.Answers, FeedbackRules.Web, ct) is { } problem) return this.Problem400(problem);
        log.LogInformation("Feedback {Id} ({Step}) answered on the web by {ZedId}", id, due.StepKey, ZedId);
        return new MessageResponse("Thank you for your feedback.");
    }

    /// <summary>
    /// POST api/msme/feedback/pending/{id}/skip — 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his
    /// login."): no longer hides anything; kept answering OK for a page still open from before, the item stays to answer.
    /// </summary>
    [HttpPost("pending/{id:int}/skip")]
    public async Task<ActionResult<MessageResponse>> Skip(int id, CancellationToken ct)
    {
        if (await Store.OwnDueAsync(ZedId, id, ct) is null) return NotFound();
        return new MessageResponse(FeedbackRules.StillListed);
    }
}
