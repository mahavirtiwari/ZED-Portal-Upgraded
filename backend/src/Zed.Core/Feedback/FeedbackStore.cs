using Zed.Core.Data;

namespace Zed.Core.Feedback;

/// <summary>
/// 2026-12-03 (the product owner approved the Feedback module, migration 0128): the steps at which the MSME is asked for feedback.
/// The keys are stored in dbo.FeedbackSteps and dbo.FeedbackDue.
/// </summary>
public static class FeedbackSteps
{
    public const string Assessment = "assessment";
    public const string Certificate = "certificate";
    public const string Milestone = "milestone";
    public const string Surveillance = "surveillance";
    public const string Incentive = "incentive";

    public static readonly IReadOnlyList<string> All = [Assessment, Certificate, Milestone, Surveillance, Incentive];

    public static bool IsStep(string? key) => key is not null && All.Contains(key);
}

/// <summary>Who a feedback item is about (dbo.FeedbackSubjects.SubjectKind), for the Ratings module's averages per entity.</summary>
public static class FeedbackSubjectKinds
{
    public const string AssessmentAgency = "AssessmentAgency";
    public const string Assessor = "Assessor";
    public const string ConsultantOrganisation = "ConsultantOrganisation";
    public const string Consultant = "Consultant";
    public const string SurveillanceAgency = "SurveillanceAgency";
    public const string SurveillanceAssessor = "SurveillanceAssessor";
    public const string IncentiveAgency = "IncentiveAgency";
    public const string VerificationOfficer = "VerificationOfficer";
}

/// <summary>The input rules of the module, shared by the web, the ZED MSME app (mobile host) and the e-mail link page.</summary>
public static class FeedbackRules
{
    public const int MaxComment = 1000;
    public const int MaxSubject = 200;
    public const int MaxMessage = 4000;
    public const int MaxReply = 4000;
    public const int MaxQuestion = 300;
    public const int MaxReason = 100;
    public const int MaxReasons = 12;
    public const int MaxCategoryName = 100;
    public const int MaxReasonsStored = 2000;

    public const string Feedback = "Feedback", Suggestion = "Suggestion", Complaint = "Complaint";
    public static readonly IReadOnlyList<string> Categories = [Feedback, Suggestion, Complaint];

    public const string Open = "Open", InProgress = "InProgress", Resolved = "Resolved";
    public static readonly IReadOnlyList<string> TicketStatuses = [Open, InProgress, Resolved];

    public const string Web = "Web", App = "App", Email = "Email";

    public const string EmojiMessage = "Emojis and symbols are not allowed in the text. Please remove them and try again.";

    /// <summary>Emoji and pictographs (as the mobile host's NoEmoji filter): the module's text is refused when it has any.</summary>
    public static bool HasEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if (cp is >= 0x1f000 and <= 0x1ffff or 0xfe0f or 0xfe0e or 0x20e3 or >= 0xe0000 and <= 0xe007f) return true;
            if (cp is >= 0x231a and <= 0x23ff or >= 0x2600 and <= 0x27bf or >= 0x2b05 and <= 0x2b55) return true;
        }
        return false;
    }

    /// <summary>Trimmed text of at most <paramref name="max"/> characters without control characters (new lines only when
    /// <paramref name="multiline"/>), or null when empty or not valid.</summary>
    public static string? Text(string? value, int max, bool multiline = false)
    {
        var s = value?.Replace("\r\n", "\n").Trim();
        if (string.IsNullOrEmpty(s) || s.Length > max) return null;
        foreach (var c in s)
            if (char.IsControl(c) && !(multiline && (c == '\n' || c == '\t'))) return null;
        return s;
    }

    /// <summary>The reason ticks of a step as stored (one per line).</summary>
    public static IReadOnlyList<string> ReasonList(string? stored) =>
        (stored ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static string? JoinReasons(IEnumerable<string> reasons)
    {
        var list = reasons.ToList();
        return list.Count == 0 ? null : string.Join('\n', list);
    }

    /// <summary>The answer's problem (the server's message), or null when it may be saved: 1 to 5 stars, only the step's reasons
    /// (each once), an optional comment.</summary>
    public static string? AnswerProblem(FeedbackStepRow step, int stars, IReadOnlyList<string>? reasons, string? comment, out IReadOnlyList<string> cleanReasons, out string? cleanComment)
    {
        cleanReasons = [];
        cleanComment = null;
        if (stars is < 1 or > 5) return "Please choose from 1 to 5 stars.";
        var allowed = ReasonList(step.Reasons);
        var picked = new List<string>();
        foreach (var r in reasons ?? [])
        {
            var match = allowed.FirstOrDefault(a => string.Equals(a, r?.Trim(), StringComparison.Ordinal));
            if (match is null) return "Please choose the reasons from the list.";
            if (!picked.Contains(match)) picked.Add(match);
        }
        if (!string.IsNullOrWhiteSpace(comment))
        {
            if (HasEmoji(comment)) return EmojiMessage;
            cleanComment = Text(comment, MaxComment, multiline: true);
            if (cleanComment is null) return $"Please keep the comment within {MaxComment} characters.";
        }
        cleanReasons = picked;
        return null;
    }

    /// <summary>The ticket's problem (the server's message), or null when it may be saved.</summary>
    public static string? TicketProblem(string? category, int? categoryId, IReadOnlyList<FeedbackCategoryRow> categories,
        string? subject, string? message, out string cleanCategory, out string cleanSubject, out string cleanMessage)
    {
        cleanCategory = Categories.FirstOrDefault(c => string.Equals(c, category?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
        cleanSubject = "";
        cleanMessage = "";
        if (cleanCategory.Length == 0) return "Please choose Feedback, Suggestion or Complaint.";
        var cat = cleanCategory;
        var options = categories.Where(c => c.Enabled && c.Category == cat).ToList();
        if (categoryId is { } id ? !options.Any(o => o.Id == id) : options.Count > 0) return "Please choose a sub-category.";
        if (HasEmoji(subject) || HasEmoji(message)) return EmojiMessage;
        if (Text(subject, MaxSubject) is not { } s) return $"Please enter a subject (up to {MaxSubject} characters).";
        if (Text(message, MaxMessage, multiline: true) is not { } m) return $"Please enter your message (up to {MaxMessage} characters).";
        cleanSubject = s;
        cleanMessage = m;
        return null;
    }
}

public sealed record FeedbackStepRow(string StepKey, bool Enabled, string Question, string? Reasons, int SortOrder, string? UpdatedBy, DateTime? UpdatedOn);

public sealed record FeedbackDueRow(int Id, string ZedId, string StepKey, string SourceSystem, int SourceId, string? Level, int? Milestone,
    string? SchemeCode, string? Topic, DateTime CreatedOn, DateTime? MailedOn, string Status);

public sealed record FeedbackCategoryRow(int Id, string Category, string Name, bool Enabled, int SortOrder);

public sealed record FeedbackTicketRow(int Id, string? TicketNo, string ZedId, string Category, int? CategoryId, string? CategoryName,
    string Subject, string Message, string? AttachmentName, string Channel, string Status, string? OwnerUserId,
    DateTime OpenedOn, DateTime? AssignedOn, DateTime? FirstReplyOn, DateTime? ResolvedOn, DateTime? UpdatedOn);

public sealed record FeedbackReplyRow(int Id, int TicketId, string Reply, string RepliedBy, DateTime RepliedOn, string StatusAfter);

public sealed record FeedbackCreatedTicket(int Id, string? TicketNo);

/// <summary>A pending feedback card: the step, what it is about, the Admin's question and reason ticks.</summary>
public sealed record PendingFeedback(int Id, string Step, string? Level, int? Milestone, string? SchemeCode, string? Topic,
    string Question, IReadOnlyList<string> Reasons, DateTime CreatedOn, string Status);

/// <summary>A reply as the MSME sees it (never the staff user's name).</summary>
public sealed record MyFeedbackReply(string Reply, DateTime RepliedOn, string Status);

/// <summary>A ticket of the MSME's "My feedback" list.</summary>
public sealed record MyFeedbackTicket(int Id, string TicketNo, string Category, string? SubCategory, string Subject, string Message,
    string? AttachmentName, string Channel, string Status, DateTime OpenedOn, DateTime? ResolvedOn, IReadOnlyList<MyFeedbackReply> Replies);

/// <summary>
/// The MSME's side of the Feedback module (dbo.Feedback*, main database): the pending feedback cards, answering or skipping one,
/// the sub-categories and the tickets. Used by the main portal (web and e-mail link) and the main mobile host (ZED MSME app).
/// </summary>
public sealed class FeedbackStore(ISqlExecutor db)
{
    public const string StepsSql =
        "SELECT StepKey, Enabled, Question, Reasons, SortOrder, UpdatedBy, UpdatedOn FROM dbo.FeedbackSteps ORDER BY SortOrder, StepKey;";

    public const string DueColumns =
        "d.Id, d.ZedId, d.StepKey, d.SourceSystem, d.SourceId, d.Level, d.Milestone, d.SchemeCode, d.Topic, d.CreatedOn, d.MailedOn, d.Status";

    /// <summary>The unit's open cards of steps that are on (newest first, at most 20).</summary>
    public const string PendingSql =
        "SELECT TOP (20) " + DueColumns + " FROM dbo.FeedbackDue d JOIN dbo.FeedbackSteps s ON s.StepKey = d.StepKey AND s.Enabled = 1 " +
        "WHERE d.ZedId = @ZedId AND d.Status = 'Pending' ORDER BY d.Id DESC;";

    public const string DueSql = "SELECT " + DueColumns + " FROM dbo.FeedbackDue d WHERE d.Id = @Id;";

    /// <summary>Saves the answer once: a pending (or skipped) item becomes Answered with its response; 0 when it was answered already.</summary>
    public const string AnswerSql =
        "UPDATE dbo.FeedbackDue SET Status = 'Answered', ClosedOn = SYSUTCDATETIME() WHERE Id = @Id AND Status IN ('Pending', 'Skipped'); " +
        "IF @@ROWCOUNT = 1 BEGIN INSERT INTO dbo.FeedbackResponses (DueId, Stars, Reasons, Comment, Channel) VALUES (@Id, @Stars, @Reasons, @Comment, @Channel); SELECT 1; END " +
        "ELSE SELECT 0;";

    public const string SkipSql =
        "UPDATE dbo.FeedbackDue SET Status = 'Skipped', ClosedOn = SYSUTCDATETIME() WHERE Id = @Id AND ZedId = @ZedId AND Status = 'Pending';";

    public const string CategoriesSql =
        "SELECT Id, Category, Name, Enabled, SortOrder FROM dbo.FeedbackCategories ORDER BY Category, SortOrder, Name;";

    public const string CreateTicketSql =
        "INSERT INTO dbo.FeedbackTickets (ZedId, Category, CategoryId, Subject, Message, AttachmentName, Channel, UpdatedOn) " +
        "VALUES (@ZedId, @Category, @CategoryId, @Subject, @Message, @AttachmentName, @Channel, SYSUTCDATETIME()); " +
        "DECLARE @Id int = CAST(SCOPE_IDENTITY() AS int); " +
        "UPDATE dbo.FeedbackTickets SET TicketNo = 'FB' + CASE WHEN @Id < 1000000 THEN RIGHT('000000' + CAST(@Id AS varchar(10)), 6) ELSE CAST(@Id AS varchar(10)) END WHERE Id = @Id; " +
        "SELECT Id, TicketNo FROM dbo.FeedbackTickets WHERE Id = @Id;";

    public const string TicketColumns =
        "t.Id, t.TicketNo, t.ZedId, t.Category, t.CategoryId, c.Name AS CategoryName, t.Subject, t.Message, t.AttachmentName, t.Channel, t.Status, " +
        "t.OwnerUserId, t.OpenedOn, t.AssignedOn, t.FirstReplyOn, t.ResolvedOn, t.UpdatedOn";

    public const string UnitTicketsSql =
        "SELECT " + TicketColumns + " FROM dbo.FeedbackTickets t LEFT JOIN dbo.FeedbackCategories c ON c.Id = t.CategoryId " +
        "WHERE t.ZedId = @ZedId ORDER BY t.Id DESC;";

    public const string UnitRepliesSql =
        "SELECT r.Id, r.TicketId, r.Reply, r.RepliedBy, r.RepliedOn, r.StatusAfter FROM dbo.FeedbackTicketReplies r " +
        "JOIN dbo.FeedbackTickets t ON t.Id = r.TicketId WHERE t.ZedId = @ZedId ORDER BY r.Id;";

    public async Task<IReadOnlyList<FeedbackStepRow>> StepsAsync(CancellationToken ct) =>
        await db.QuerySqlAsync<FeedbackStepRow>(StepsSql, null, ct);

    public async Task<IReadOnlyList<PendingFeedback>> PendingAsync(string zedId, CancellationToken ct)
    {
        var due = await db.QuerySqlAsync<FeedbackDueRow>(PendingSql, new { ZedId = zedId }, ct);
        if (due.Count == 0) return [];
        var steps = (await StepsAsync(ct)).ToDictionary(s => s.StepKey, StringComparer.Ordinal);
        return due.Where(d => steps.TryGetValue(d.StepKey, out var s) && s.Enabled)
            .Select(d => Card(d, steps[d.StepKey])).ToList();
    }

    public static PendingFeedback Card(FeedbackDueRow d, FeedbackStepRow step) =>
        new(d.Id, d.StepKey, d.Level, d.Milestone, d.SchemeCode, d.Topic, step.Question, FeedbackRules.ReasonList(step.Reasons), d.CreatedOn, d.Status);

    public async Task<FeedbackDueRow?> DueAsync(int id, CancellationToken ct) =>
        (await db.QuerySqlAsync<FeedbackDueRow>(DueSql, new { Id = id }, ct)).FirstOrDefault();

    /// <summary>The unit's own item, or null.</summary>
    public async Task<FeedbackDueRow?> OwnDueAsync(string zedId, int id, CancellationToken ct) =>
        await DueAsync(id, ct) is { } d && string.Equals(d.ZedId, zedId, StringComparison.OrdinalIgnoreCase) ? d : null;

    public async Task<FeedbackStepRow?> StepAsync(string stepKey, CancellationToken ct) =>
        (await StepsAsync(ct)).FirstOrDefault(s => s.StepKey == stepKey);

    /// <summary>
    /// Checks and saves an answer to <paramref name="due"/>: the problem (the server's message) when it cannot be saved, else null.
    /// </summary>
    public async Task<string?> AnswerAsync(FeedbackDueRow due, int stars, IReadOnlyList<string>? reasons, string? comment, string channel, CancellationToken ct)
    {
        if (due.Status == "Answered") return "Thank you, this feedback was already given.";
        if (await StepAsync(due.StepKey, ct) is not { Enabled: true } step) return "This feedback is no longer asked.";
        if (FeedbackRules.AnswerProblem(step, stars, reasons, comment, out var clean, out var text) is { } problem) return problem;
        var saved = await db.QuerySqlAsync<int>(AnswerSql, new
        {
            due.Id,
            Stars = (byte)stars,
            Reasons = FeedbackRules.JoinReasons(clean),
            Comment = text,
            Channel = channel,
        }, ct);
        return saved.FirstOrDefault() == 1 ? null : "Thank you, this feedback was already given.";
    }

    public async Task<bool> SkipAsync(string zedId, int id, CancellationToken ct) =>
        await db.ExecuteSqlAsync(SkipSql, new { Id = id, ZedId = zedId }, ct) > 0;

    public async Task<IReadOnlyList<FeedbackCategoryRow>> CategoriesAsync(CancellationToken ct) =>
        await db.QuerySqlAsync<FeedbackCategoryRow>(CategoriesSql, null, ct);

    public async Task<FeedbackCreatedTicket?> CreateTicketAsync(string zedId, string category, int? categoryId, string subject, string message,
        string? attachmentName, string channel, CancellationToken ct) =>
        (await db.QuerySqlAsync<FeedbackCreatedTicket>(CreateTicketSql, new
        {
            ZedId = zedId,
            Category = category,
            CategoryId = categoryId,
            Subject = subject,
            Message = message,
            AttachmentName = attachmentName,
            Channel = channel,
        }, ct)).FirstOrDefault();

    public async Task<IReadOnlyList<MyFeedbackTicket>> TicketsOfAsync(string zedId, CancellationToken ct)
    {
        var tickets = await db.QuerySqlAsync<FeedbackTicketRow>(UnitTicketsSql, new { ZedId = zedId }, ct);
        if (tickets.Count == 0) return [];
        var replies = (await db.QuerySqlAsync<FeedbackReplyRow>(UnitRepliesSql, new { ZedId = zedId }, ct)).ToLookup(r => r.TicketId);
        return tickets.Select(t => new MyFeedbackTicket(t.Id, t.TicketNo ?? "", t.Category, t.CategoryName, t.Subject, t.Message, t.AttachmentName,
            t.Channel, t.Status, t.OpenedOn, t.ResolvedOn,
            replies[t.Id].Select(r => new MyFeedbackReply(r.Reply, r.RepliedOn, r.StatusAfter)).ToList())).ToList();
    }

    /// <summary>The unit's own ticket's stored attachment name, or null.</summary>
    public async Task<string?> AttachmentOfAsync(string zedId, int ticketId, CancellationToken ct) =>
        (await db.QuerySqlAsync<FeedbackTicketRow>(UnitTicketsSql, new { ZedId = zedId }, ct)).FirstOrDefault(t => t.Id == ticketId)?.AttachmentName;
}

/// <summary>The stored file of a ticket's attachment (PDF, JPEG or PNG judged from its content, up to 5 MB).</summary>
public static class FeedbackAttachments
{
    public const long MaxBytes = 5 * 1024 * 1024;
    /// <summary>The unit's folder (mobile storage: Photos/{ZedId}/Feedback; the portal reads it as mobileapi/Photos/{ZedId}/Feedback).</summary>
    public const string Folder = "Feedback";

    /// <summary>The extension to save an upload with, judged from its content, or null.</summary>
    public static async Task<string?> KindAsync(Stream content, long length, CancellationToken ct)
    {
        if (length is <= 0 or > MaxBytes) return null;
        var head = new byte[8];
        var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        if (read >= 5 && head.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return ".pdf";
        if (read >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return ".jpg";
        if (read >= 8 && head.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ".png";
        return null;
    }

    public const string Problem = "Please attach a PDF, JPG or PNG file of less than 5 MB.";
}
