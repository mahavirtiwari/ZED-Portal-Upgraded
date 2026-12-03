namespace Zed.Main.MobileApi.Models;

/// <summary>2026-12-03 (Feedback module): the answer to a feedback card (stars 1 to 5, the step's reason ticks, an optional comment).</summary>
public sealed class FeedbackAnswerRequest : BaseServiceRequest
{
    public int id { get; set; }
    public int stars { get; set; }
    public List<string>? reasons { get; set; }
    public string? comment { get; set; }
}

/// <summary>2026-12-03 (Feedback module): "Not now" on a feedback card.</summary>
public sealed class FeedbackSkipRequest : BaseServiceRequest
{
    public int id { get; set; }
}

/// <summary>2026-12-03 (Feedback module): a feedback, suggestion or complaint (multipart; the optional file in file_data).</summary>
public sealed class FeedbackTicketRequest : BaseServiceRequest
{
    public string? category { get; set; }
    public int? categoryId { get; set; }
    public string? subject { get; set; }
    public string? message { get; set; }
}
