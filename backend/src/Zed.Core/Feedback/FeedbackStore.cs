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

    /// <summary>One of the five standard forms.</summary>
    public static bool IsStep(string? key) => key is not null && All.Contains(key);

    /// <summary>2026-12-09 (migration 0153): the key prefix of a form the Admin added ("form_1", "form_2", ...).</summary>
    public const string AddedPrefix = "form_";

    /// <summary>A form the Admin added: "form_" and a number.</summary>
    public static bool IsAdded(string? key) =>
        key is { Length: > 5 and <= 15 } && key.StartsWith(AddedPrefix, StringComparison.Ordinal) && key[5] is >= '1' and <= '9' && key[5..].All(char.IsAsciiDigit);

    /// <summary>A standard or an added form's key.</summary>
    public static bool IsAnyStep(string? key) => IsStep(key) || IsAdded(key);
}

/// <summary>2026-12-09 (migration 0153): the module whose cases ask a form (dbo.FeedbackSteps.Module).</summary>
public static class FeedbackModules
{
    public const string Certification = "Certification", Handholding = "Handholding", Surveillance = "Surveillance", Incentives = "Incentives";

    public static readonly IReadOnlyList<string> All = [Certification, Handholding, Surveillance, Incentives];

    /// <summary>The module of a standard form.</summary>
    public static string Of(string stepKey) => stepKey switch
    {
        FeedbackSteps.Milestone => Handholding,
        FeedbackSteps.Surveillance => Surveillance,
        FeedbackSteps.Incentive => Incentives,
        _ => Certification,
    };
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
    public const int MaxQuestion = 300;
    public const int MaxReasonsStored = 2000;

    public const string Web = "Web", App = "App", Email = "Email";

    /// <summary>2026-12-22: the answer to an old "Not now" (web page, e-mail link page or app opened before): the item stays to answer.</summary>
    public const string StillListed = "This feedback stays in your list. You can give it whenever you have time.";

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

}

/// <summary>
/// A form (dbo.FeedbackSteps). 2026-12-09 (migration 0153): an added form (<paramref name="IsCustom"/>) has its name, module, level
/// (null = every level) and the status that asks it; <paramref name="SendMail"/> false = no request e-mail; a deleted added form
/// keeps its answers.
/// </summary>
public sealed record FeedbackStepRow(string StepKey, bool Enabled, string Question, string? Reasons, int SortOrder, string? UpdatedBy, DateTime? UpdatedOn,
    string? FormName = null, string? Module = null, string? Level = null, string? TriggerStatus = null, bool IsCustom = false, bool SendMail = true,
    DateTime? CreatedOn = null, DateTime? DeletedOn = null)
{
    /// <summary>The module (the standard forms': by their key when the column is empty).</summary>
    public string ModuleName => Module is { Length: > 0 } m ? m : FeedbackModules.Of(StepKey);

    public bool IsDeleted => DeletedOn is not null;
}

/// <summary>A "feedback due" item (dbo.FeedbackDue); 2026-12-22 (migration 0266): the stage it was asked at (null before).</summary>
public sealed record FeedbackDueRow(int Id, string ZedId, string StepKey, string SourceSystem, int SourceId, string? Level, int? Milestone,
    string? SchemeCode, string? Topic, DateTime CreatedOn, DateTime? MailedOn, string Status, string? StageStatus = null, string? StageName = null);

/// <summary>
/// A pending feedback card: the step, what it is about and its form (2026-12-09, migration 0152: <paramref name="Fields"/>, the
/// Admin's fields of the step). <paramref name="Question"/> and <paramref name="Reasons"/> are the first star rating's question and the
/// first several-choices field's choices, for an older ZED MSME app. 2026-12-09 (migration 0153): <paramref name="Name"/> is an added
/// form's name (null for the standard five, named by the page's texts) and <paramref name="Module"/> the module it is about.
/// </summary>
/// 2026-12-22 (migration 0266): <paramref name="StageName"/> is the stage it was asked at (null for items recorded before);
/// <paramref name="CreatedOn"/> is UTC (sent with its "Z"); <paramref name="Status"/> "Skipped" is a card the unit put off ("Not now").
public sealed record PendingFeedback(int Id, string Step, string? Level, int? Milestone, string? SchemeCode, string? Topic,
    string Question, IReadOnlyList<string> Reasons, DateTime CreatedOn, string Status, IReadOnlyList<FeedbackField>? Fields = null,
    string? Name = null, string? Module = null, string? StageName = null);

/// <summary>
/// 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given"): a feedback
/// the unit gave, read only: what it was about, the stage it was asked at, when it was asked and given (UTC), where it was given
/// (Web / App / Email), the first star rating and every answer as it was asked (<see cref="FeedbackAnswer"/>; an answer of the
/// first form, before 2026-12-09: its stars, reasons and comment under the keys overall / reasons / comment).
/// </summary>
public sealed record GivenFeedback(int Id, string Step, string? Level, int? Milestone, string? SchemeCode, string? Topic, string? Name,
    string Module, string? StageName, DateTime AskedOn, DateTime GivenOn, string Channel, int? Stars, IReadOnlyList<FeedbackAnswer> Answers);

/// <summary>A row of <see cref="FeedbackStore.GivenSql"/>.</summary>
public sealed record GivenFeedbackRow(int Id, string StepKey, string? Level, int? Milestone, string? SchemeCode, string? Topic, DateTime CreatedOn,
    string? StageName, DateTime AnsweredOn, string Channel, byte? Stars, string? Reasons, string? Comment, string? Answers);

/// <summary>
/// The MSME's side of the Feedback module (dbo.Feedback*, main database): the pending feedback cards with their step's form,
/// answering or skipping one (2026-12-09: no tickets). Used by the main portal (web and e-mail link) and the main mobile host (ZED MSME app).
/// </summary>
public sealed class FeedbackStore(ISqlExecutor db)
{
    /// <summary>Every form, deleted added ones too (their answers keep their name).</summary>
    public const string StepsSql =
        "SELECT StepKey, Enabled, Question, Reasons, SortOrder, UpdatedBy, UpdatedOn, FormName, Module, Level, TriggerStatus, IsCustom, SendMail, CreatedOn, DeletedOn " +
        "FROM dbo.FeedbackSteps ORDER BY SortOrder, StepKey;";

    public const string DueColumns =
        "d.Id, d.ZedId, d.StepKey, d.SourceSystem, d.SourceId, d.Level, d.Milestone, d.SchemeCode, d.Topic, d.CreatedOn, d.MailedOn, d.Status, d.StageStatus, d.StageName";

    /// <summary>
    /// The unit's open cards of steps that are on (newest first, at most 20). 2026-12-22 (the user: "Please do not put 'Not Now'
    /// button. Keep listed in his login. Whenever he will get time, he will reply."): an item put off before stays open (Skipped is
    /// turned back to Pending by migration 0267; read as open here too).
    /// </summary>
    public const string PendingSql =
        "SELECT TOP (20) " + DueColumns + " FROM dbo.FeedbackDue d JOIN dbo.FeedbackSteps s ON s.StepKey = d.StepKey AND s.Enabled = 1 " +
        "WHERE d.ZedId = @ZedId AND d.Status IN ('Pending', 'Skipped') ORDER BY d.Id DESC;";

    /// <summary>2026-12-22 (approved Feedback page design): the unit's cards still to answer, on steps that are on (newest first, at most 50).</summary>
    public const string WaitingSql =
        "SELECT TOP (50) " + DueColumns + " FROM dbo.FeedbackDue d JOIN dbo.FeedbackSteps s ON s.StepKey = d.StepKey AND s.Enabled = 1 " +
        "WHERE d.ZedId = @ZedId AND d.Status IN ('Pending', 'Skipped') ORDER BY d.Id DESC;";

    /// <summary>2026-12-22: the feedback the unit gave, with its answer (newest first, at most 200), whatever its form's state now.</summary>
    public const string GivenSql =
        "SELECT TOP (200) d.Id, d.StepKey, d.Level, d.Milestone, d.SchemeCode, d.Topic, d.CreatedOn, d.StageName, " +
        "r.AnsweredOn, r.Channel, r.Stars, r.Reasons, r.Comment, r.Answers " +
        "FROM dbo.FeedbackDue d JOIN dbo.FeedbackResponses r ON r.DueId = d.Id " +
        "WHERE d.ZedId = @ZedId AND d.Status = 'Answered' ORDER BY r.AnsweredOn DESC, d.Id DESC;";

    public const string DueSql = "SELECT " + DueColumns + " FROM dbo.FeedbackDue d WHERE d.Id = @Id;";

    /// <summary>Saves the answer once: a pending (or skipped) item becomes Answered with its response; 0 when it was answered already.</summary>
    public const string AnswerSql =
        "UPDATE dbo.FeedbackDue SET Status = 'Answered', ClosedOn = SYSUTCDATETIME() WHERE Id = @Id AND Status IN ('Pending', 'Skipped'); " +
        "IF @@ROWCOUNT = 1 BEGIN INSERT INTO dbo.FeedbackResponses (DueId, Stars, Reasons, Comment, Channel, Answers) VALUES (@Id, @Stars, @Reasons, @Comment, @Channel, @Answers); SELECT 1; END " +
        "ELSE SELECT 0;";

    public async Task<IReadOnlyList<FeedbackStepRow>> StepsAsync(CancellationToken ct) =>
        await db.QuerySqlAsync<FeedbackStepRow>(StepsSql, null, ct);

    public Task<IReadOnlyList<PendingFeedback>> PendingAsync(string zedId, CancellationToken ct) => CardsAsync(PendingSql, zedId, ct);

    /// <summary>2026-12-22: the cards still to answer, those put off ("Not now") too (the Feedback page and the app's "To give").</summary>
    public Task<IReadOnlyList<PendingFeedback>> WaitingAsync(string zedId, CancellationToken ct) => CardsAsync(WaitingSql, zedId, ct);

    private async Task<IReadOnlyList<PendingFeedback>> CardsAsync(string sql, string zedId, CancellationToken ct)
    {
        var due = await db.QuerySqlAsync<FeedbackDueRow>(sql, new { ZedId = zedId }, ct);
        if (due.Count == 0) return [];
        var steps = (await StepsAsync(ct)).ToDictionary(s => s.StepKey, StringComparer.Ordinal);
        var forms = await FeedbackForms.AllAsync(db, ct);
        return due.Where(d => steps.TryGetValue(d.StepKey, out var s) && s.Enabled && forms.GetValueOrDefault(d.StepKey, []).Any(f => f.Enabled))
            .Select(d => Card(d, steps[d.StepKey], forms[d.StepKey].Where(f => f.Enabled).ToList())).ToList();
    }

    /// <summary>A card with the step's fields asked (2026-12-09).</summary>
    public static PendingFeedback Card(FeedbackDueRow d, FeedbackStepRow step, IReadOnlyList<FeedbackField> fields) =>
        new(d.Id, d.StepKey, d.Level, d.Milestone, d.SchemeCode, d.Topic,
            fields.FirstOrDefault(f => f.Type == FeedbackFieldTypes.Rating)?.Label ?? fields.FirstOrDefault()?.Label ?? step.Question,
            fields.FirstOrDefault(f => f.Type == FeedbackFieldTypes.MultiChoice)?.Options ?? [], DateTime.SpecifyKind(d.CreatedOn, DateTimeKind.Utc), d.Status, fields,
            step.IsCustom ? step.FormName : null, step.ModuleName, d.StageName);

    /// <summary>
    /// 2026-12-22: the feedback the unit gave (read only), each with its form's name and module (a deleted added form's too) and
    /// its answers as they were asked.
    /// </summary>
    public async Task<IReadOnlyList<GivenFeedback>> GivenAsync(string zedId, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<GivenFeedbackRow>(GivenSql, new { ZedId = zedId }, ct);
        if (rows.Count == 0) return [];
        var steps = (await StepsAsync(ct)).ToDictionary(s => s.StepKey, StringComparer.Ordinal);
        return rows.Select(r => Given(r, steps.GetValueOrDefault(r.StepKey))).ToList();
    }

    /// <summary>A given feedback from its row and its form (null: a form no longer there).</summary>
    public static GivenFeedback Given(GivenFeedbackRow r, FeedbackStepRow? step)
    {
        var answers = FeedbackForms.Parse(r.Answers);
        if (answers.Count == 0)
        {
            // An answer of the first form (2026-12-03 to 12-09): its stars, reason ticks and comment; the pages name the last two.
            var old = new List<FeedbackAnswer>();
            if (r.Stars is { } st) old.Add(new FeedbackAnswer("overall", step?.Question ?? "", FeedbackFieldTypes.Rating, st.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (FeedbackRules.ReasonList(r.Reasons) is { Count: > 0 } reasons) old.Add(new FeedbackAnswer("reasons", "", FeedbackFieldTypes.MultiChoice, null, reasons));
            if (!string.IsNullOrWhiteSpace(r.Comment)) old.Add(new FeedbackAnswer("comment", "", FeedbackFieldTypes.Comment, r.Comment.Trim()));
            answers = old;
        }
        return new GivenFeedback(r.Id, r.StepKey, r.Level, r.Milestone, r.SchemeCode, r.Topic, step is { IsCustom: true } ? step.FormName : null,
            step?.ModuleName ?? FeedbackModules.Of(r.StepKey), r.StageName, DateTime.SpecifyKind(r.CreatedOn, DateTimeKind.Utc),
            DateTime.SpecifyKind(r.AnsweredOn, DateTimeKind.Utc), r.Channel, r.Stars, answers);
    }

    /// <summary>The card of one item with its step's form (the e-mail link page), or null when the step or its form is off.</summary>
    public async Task<PendingFeedback?> CardAsync(FeedbackDueRow d, CancellationToken ct)
    {
        if (await StepAsync(d.StepKey, ct) is not { Enabled: true } step) return null;
        var fields = await FeedbackForms.AskedAsync(db, d.StepKey, ct);
        return fields.Count == 0 ? null : Card(d, step, fields);
    }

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
        // An older ZED MSME app (stars, reason ticks, comment): mapped onto the step's form.
        var asked = await FeedbackForms.AskedAsync(db, due.StepKey, ct);
        return await AnswerAsync(due, FeedbackForms.FromOldAnswer(asked, stars, reasons, comment), channel, ct);
    }

    /// <summary>
    /// 2026-12-09: checks and saves the answers to the step's form (field key → answer): the problem (the server's message) when it
    /// cannot be saved, else null. The first star rating is kept as the response's stars (the Ratings module).
    /// </summary>
    public async Task<string?> AnswerAsync(FeedbackDueRow due, IReadOnlyDictionary<string, System.Text.Json.JsonElement>? answers, string channel, CancellationToken ct)
    {
        if (due.Status == "Answered") return "Thank you, this feedback was already given.";
        if (await StepAsync(due.StepKey, ct) is not { Enabled: true }) return "This feedback is no longer asked.";
        var asked = await FeedbackForms.AskedAsync(db, due.StepKey, ct);
        if (asked.Count == 0) return "This feedback is no longer asked.";
        if (FeedbackForms.AnswerProblem(asked, answers, out var clean) is { } problem) return problem;
        var saved = await db.QuerySqlAsync<int>(AnswerSql, new
        {
            due.Id,
            clean.Stars,
            Reasons = FeedbackRules.JoinReasons(clean.Reasons) is { } r && r.Length > FeedbackRules.MaxReasonsStored ? r[..FeedbackRules.MaxReasonsStored] : FeedbackRules.JoinReasons(clean.Reasons),
            clean.Comment,
            Channel = channel,
            Answers = FeedbackForms.Serialize(clean.Answers),
        }, ct);
        return saved.FirstOrDefault() == 1 ? null : "Thank you, this feedback was already given.";
    }
}
