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

    /// <param name="step">The standard form's key; 2026-12-09 (migration 0153): a form the Admin added sends its name here, so an
    /// older app shows it as the card's title (the app names an unknown step by itself), and in <paramref name="name"/>.</param>
    /// <param name="module">The module the form is about (Certification, Handholding, Surveillance, Incentives).</param>
    /// <param name="status">2026-12-22: "Pending", or "Skipped" for a card the unit put off ("Not now"; listed in <c>waiting</c> only).</param>
    /// <param name="stageName">2026-12-22 (migration 0266): the stage it was asked at (null for items recorded before).</param>
    public sealed record AppFeedbackItem(int id, string step, string? level, int? milestone, string? schemeCode, string? topic,
        string question, IReadOnlyList<string> reasons, string createdOn, IReadOnlyList<AppFeedbackField> fields, string? name = null, string? module = null,
        string? status = null, string? stageName = null);

    /// <summary>An answer of a given feedback: the question as it was asked and the answer (value, or values for several choices).</summary>
    public sealed record AppFeedbackAnswer(string key, string label, string type, string? value, IReadOnlyList<string>? values);

    /// <summary>
    /// 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given. Please keep
    /// the same for the app also"): a feedback the unit gave, read only (askedOn / givenOn Indian time; channel Web, App or Email).
    /// </summary>
    public sealed record AppGivenFeedback(int id, string step, string? level, int? milestone, string? schemeCode, string? topic, string? name,
        string module, string? stageName, string askedOn, string givenOn, string channel, int? stars, IReadOnlyList<AppFeedbackAnswer> answers);

    /// <summary>A UTC time of the module (SYSUTCDATETIME) as Indian time text (UTC+05:30) for the app.</summary>
    private static string Ist(DateTime utc) => utc.AddMinutes(330).ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);

    private static AppFeedbackItem Item(PendingFeedback p) =>
        new(p.Id, p.Name ?? p.Step, p.Level, p.Milestone, p.SchemeCode, p.Topic, p.Question, p.Reasons, Ist(p.CreatedOn),
            (p.Fields ?? []).Select(f => new AppFeedbackField(f.Key, f.Label, f.Type, f.Options, f.Required)).ToList(), p.Name, p.Module, p.Status, p.StageName);

    private static AppGivenFeedback Given(GivenFeedback g) =>
        new(g.Id, g.Name ?? g.Step, g.Level, g.Milestone, g.SchemeCode, g.Topic, g.Name, g.Module, g.StageName, Ist(g.AskedOn), Ist(g.GivenOn), g.Channel, g.Stars,
            g.Answers.Select(a => new AppFeedbackAnswer(a.Key, a.Label, a.Type, a.Value, a.Values)).ToList());

    /// <summary>
    /// The pending items of the unit (tickets and categories stay empty lists for an older app). 2026-12-22 (approved design): also
    /// <c>waiting</c> (the pending items and those put off, the "To give" tab) and <c>given</c> (the "Given" tab); an older app reads
    /// only <c>pending</c>.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> GetFeedback(BaseServiceRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        try
        {
            var pending = (await store.PendingAsync(zedId, ct)).Select(Item).ToList();
            var waiting = (await store.WaitingAsync(zedId, ct)).Select(Item).ToList();
            var given = (await store.GivenAsync(zedId, ct)).Select(Given).ToList();
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending, waiting, given, tickets = Array.Empty<object>(), categories = Array.Empty<object>() });
        }
        catch (DbException ex)
        {
            // Before migration 0128 the home screen still opens: nothing to show.
            log.LogWarning(ex, "Msme/GetFeedback not read for {ZedId}", zedId);
            return LegacyJson(new { status = "1", errorMessage = (string?)null, pending = Array.Empty<AppFeedbackItem>(), waiting = Array.Empty<AppFeedbackItem>(),
                given = Array.Empty<AppGivenFeedback>(), tickets = Array.Empty<object>(), categories = Array.Empty<object>() });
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

    /// <summary>
    /// "Not now" of an older app. 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login. Whenever he
    /// will get time, he will reply."): changes nothing; answers OK so an older app shows no error, and the item comes back on its
    /// next load.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme, "userName", TokenRequired = true)]
    public async Task<IActionResult> SkipFeedback(FeedbackSkipRequest request, CancellationToken ct)
    {
        var zedId = request.userName?.Trim() ?? "";
        var store = new FeedbackStore(db);
        if (await store.OwnDueAsync(zedId, request.id, ct) is null) return Fail("This feedback is no longer asked.");
        return LegacyJson(new { status = "1", errorMessage = (string?)null, message = FeedbackRules.StillListed });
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
