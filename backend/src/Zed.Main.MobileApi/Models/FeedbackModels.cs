namespace Zed.Main.MobileApi.Models;

/// <summary>
/// 2026-12-03 (Feedback module): the answer to a feedback card. 2026-12-09: answers (field key → answer: stars as a number,
/// "Yes" / "No", the choice, a list of choices, the comment); an older app sends stars, reason ticks and a comment.
/// </summary>
public sealed class FeedbackAnswerRequest : BaseServiceRequest
{
    public int id { get; set; }
    public Dictionary<string, System.Text.Json.JsonElement>? answers { get; set; }
    public int stars { get; set; }
    public List<string>? reasons { get; set; }
    public string? comment { get; set; }
}

/// <summary>2026-12-03 (Feedback module): "Not now" on a feedback card.</summary>
public sealed class FeedbackSkipRequest : BaseServiceRequest
{
    public int id { get; set; }
}

/// <summary>2026-12-03: an older app's feedback ticket (no longer taken since 2026-12-09).</summary>
public sealed class FeedbackTicketRequest : BaseServiceRequest
{
    public string? category { get; set; }
    public int? categoryId { get; set; }
    public string? subject { get; set; }
    public string? message { get; set; }
}
