using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-03 (the product owner approved the Feedback module): the ZED MSME app's feedback. GetFeedback gives the home card's
/// pending items; SubmitFeedback / SkipFeedback answer or hide one item. 2026-12-09 (the user): process feedback only, no tickets;
/// each item carries the step's form of the Admin (fields: rating, Yes / No, one choice, several choices, comment) and the
/// answer is field key → answer (answers); an older app's stars, reason ticks and comment still work. The logic is
/// <see cref="FeedbackStore"/>, the same as the web's; the unit is always the token's (userName).
/// </summary>
public sealed partial class MsmeController
{
    public sealed record AppFeedbackField(string key, string label, string type, IReadOnlyList<string> options, bool required);

    public sealed record AppFeedbackItem(int id, string step, string? level, int? milestone, string? schemeCode, string? topic,
        string question, IReadOnlyList<string> reasons, string createdOn, IReadOnlyList<AppFeedbackField> fields);

    /// <summary>A UTC time of the module (SYSUTCDATETIME) as Indian time text (UTC+05:30) for the app.</summary>
    private static string Ist(DateTime utc) => utc.AddMinutes(330).ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The pending items of the unit (tickets and categories stay empty lists for an older app).</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> GetFeedback(BaseServiceRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        try
        {
            var pending = (await store.PendingAsync(zedId, ct))
                .Select(p => new AppFeedbackItem(p.Id, p.Step, p.Level, p.Milestone, p.SchemeCode, p.Topic, p.Question, p.Reasons, Ist(p.CreatedOn),
                    (p.Fields ?? []).Select(f => new AppFeedbackField(f.Key, f.Label, f.Type, f.Options, f.Required)).ToList())).ToList();
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending, tickets = Array.Empty<object>(), categories = Array.Empty<object>() });
        }
        catch (DbException ex)
        {
            // Before migration 0128 the home screen still opens: nothing to show.
            log.LogWarning(ex, "Msme/GetFeedback not read for {ZedId}", zedId);
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending = Array.Empty<AppFeedbackItem>(), tickets = Array.Empty<object>(), categories = Array.Empty<object>() });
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
        var problem = request.answers is { Count: > 0 } answers
            ? await store.AnswerAsync(due, answers, FeedbackRules.App, ct)
            : await store.AnswerAsync(due, request.stars, request.reasons, request.comment, FeedbackRules.App, ct);
        if (problem is not null) return Fail(problem);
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

    /// <summary>
    /// 2026-12-09 (the user: feedback on the processes, "not a ticketing system"): tickets are no longer taken; an older app that
    /// still offers "New feedback or complaint" gets this message.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public IActionResult SubmitFeedbackTicket(FeedbackTicketRequest request) =>
        Fail("Feedback is now asked after each step of your case. Please answer the feedback cards on your home screen.");
}
