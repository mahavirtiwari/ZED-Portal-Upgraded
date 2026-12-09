using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;

namespace Zed.Core.Feedback;

/// <summary>
/// 2026-12-09 (the user: "create a section for feedback form where we can customize the fields. It can be rating, it can be yes,
/// no, it can be multiple options"; migration 0152): the field types of a step's feedback form.
/// </summary>
public static class FeedbackFieldTypes
{
    public const string Rating = "rating", YesNo = "yesno", Choice = "choice", MultiChoice = "multichoice", Comment = "comment";

    public static readonly IReadOnlyList<string> All = [Rating, YesNo, Choice, MultiChoice, Comment];

    public static bool HasOptions(string? type) => type is Choice or MultiChoice;
}

/// <summary>A field of a step's form as stored (dbo.FeedbackFormFields).</summary>
public sealed record FeedbackFieldRow(int Id, string StepKey, string FieldKey, string Label, string FieldType, string? Options, bool Required,
    bool Enabled, int SortOrder);

/// <summary>A field of a form as the Admin edits it and the unit is asked it (the choices as a list).</summary>
public sealed record FeedbackField(string Key, string Label, string Type, IReadOnlyList<string> Options, bool Required, bool Enabled);

/// <summary>One answer as stored with the response (dbo.FeedbackResponses.Answers): the field as it was asked and the answer.</summary>
/// <param name="Value">Stars "1" to "5", "Yes" / "No", the choice, the comment; several choices in <paramref name="Values"/>.</param>
public sealed record FeedbackAnswer(string Key, string Label, string Type, string? Value, IReadOnlyList<string>? Values = null);

/// <summary>A checked answer: the answers to store, the stars (the first star rating's) and the old columns' reasons and comment.</summary>
public sealed record FeedbackCheckedAnswer(IReadOnlyList<FeedbackAnswer> Answers, byte? Stars, IReadOnlyList<string> Reasons, string? Comment);

/// <summary>The forms' rules, storage and the check of an answer (the web, the ZED MSME app and the e-mail link page).</summary>
public static partial class FeedbackForms
{
    public const int MaxFields = 15;
    public const int MaxLabel = 300;
    public const int MaxOption = 100;
    public const int MaxOptions = 12;
    public const int MinOptions = 2;

    public const string FieldsSql =
        "SELECT Id, StepKey, FieldKey, Label, FieldType, Options, Required, Enabled, SortOrder FROM dbo.FeedbackFormFields ORDER BY StepKey, SortOrder, Id;";

    /// <summary>Replaces a step's fields in one transaction (the list as JSON: key, label, type, options, required, enabled, order).</summary>
    public const string SaveSql =
        "SET XACT_ABORT ON; BEGIN TRANSACTION; DELETE FROM dbo.FeedbackFormFields WHERE StepKey = @StepKey; " +
        "INSERT INTO dbo.FeedbackFormFields (StepKey, FieldKey, Label, FieldType, Options, Required, Enabled, SortOrder, UpdatedBy, UpdatedOn) " +
        "SELECT @StepKey, j.FieldKey, j.Label, j.FieldType, j.Options, j.Required, j.Enabled, j.SortOrder, @UpdatedBy, SYSUTCDATETIME() " +
        "FROM OPENJSON(@Fields) WITH (FieldKey varchar(40) '$.k', Label nvarchar(300) '$.l', FieldType varchar(20) '$.t', Options nvarchar(2000) '$.o', " +
        "Required bit '$.r', Enabled bit '$.e', SortOrder int '$.s') j; COMMIT TRANSACTION;";

    public static FeedbackField ToField(FeedbackFieldRow r) =>
        new(r.FieldKey, r.Label, r.FieldType, FeedbackFieldTypes.HasOptions(r.FieldType) ? FeedbackRules.ReasonList(r.Options) : [], r.Required, r.Enabled);

    /// <summary>Every form's fields (in order): the standard five's (possibly empty lists) and each added form's (2026-12-09).</summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<FeedbackField>>> AllAsync(ISqlExecutor db, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<FeedbackFieldRow>(FieldsSql, null, ct);
        return FeedbackSteps.All.Concat(rows.Select(r => r.StepKey)).Distinct(StringComparer.Ordinal).ToDictionary(s => s,
            s => (IReadOnlyList<FeedbackField>)rows.Where(r => r.StepKey == s).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).Select(ToField).ToList(),
            StringComparer.Ordinal);
    }

    /// <summary>The step's fields the unit is asked (switched on), in order.</summary>
    public static async Task<IReadOnlyList<FeedbackField>> AskedAsync(ISqlExecutor db, string stepKey, CancellationToken ct) =>
        (await AllAsync(db, ct)).GetValueOrDefault(stepKey, []).Where(f => f.Enabled).ToList();

    /// <summary>Replaces a step's form (one transaction).</summary>
    public static Task SaveAsync(ISqlExecutor db, string stepKey, IReadOnlyList<FeedbackField> fields, string userId, CancellationToken ct) =>
        db.ExecuteSqlAsync(SaveSql, new
        {
            StepKey = stepKey,
            UpdatedBy = userId,
            Fields = JsonSerializer.Serialize(fields.Select((f, i) => new
            {
                k = f.Key, l = f.Label, t = f.Type, o = FeedbackFieldTypes.HasOptions(f.Type) ? string.Join("\n", f.Options) : null,
                r = f.Required, e = f.Enabled, s = i + 1,
            })),
        }, ct);

    /// <summary>
    /// The Admin's form cleaned (trimmed labels and choices, keys made for new fields), or the problem. A form may be empty only when
    /// its step is switched off (the caller checks); every field needs a label; a choice field 2 to 12 different choices.
    /// </summary>
    public static string? Problem(IReadOnlyList<FeedbackField>? fields, out IReadOnlyList<FeedbackField> clean)
    {
        clean = [];
        if (fields is null) return "Invalid request.";
        if (fields.Count > MaxFields) return $"A form can have at most {MaxFields} fields.";
        var list = new List<FeedbackField>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            if (FeedbackRules.HasEmoji(f.Label)) return FeedbackRules.EmojiMessage;
            if (FeedbackRules.Text(f.Label, MaxLabel) is not { } label) return $"Every field needs its question (up to {MaxLabel} characters).";
            if (!FeedbackFieldTypes.All.Contains(f.Type)) return $"\"{label}\": choose the type of the answer.";
            var options = new List<string>();
            if (FeedbackFieldTypes.HasOptions(f.Type))
            {
                foreach (var o in f.Options ?? [])
                {
                    if (string.IsNullOrWhiteSpace(o)) continue;
                    if (FeedbackRules.HasEmoji(o)) return FeedbackRules.EmojiMessage;
                    if (FeedbackRules.Text(o, MaxOption) is not { } option) return $"\"{label}\": each choice can have at most {MaxOption} characters.";
                    if (options.Contains(option, StringComparer.OrdinalIgnoreCase)) return $"\"{label}\": the choice \"{option}\" is listed twice.";
                    options.Add(option);
                }
                if (options.Count is < MinOptions or > MaxOptions) return $"\"{label}\": add {MinOptions} to {MaxOptions} choices.";
            }
            var key = f.Key?.Trim() ?? "";
            if (key.Length == 0) key = NewKey(label, keys);
            else if (!KeyPattern().IsMatch(key)) return $"\"{label}\": invalid field key.";
            if (!keys.Add(key)) return $"\"{label}\": the field is listed twice.";
            list.Add(new FeedbackField(key, label, f.Type, options, f.Required, f.Enabled));
        }
        clean = list;
        return null;
    }

    private static string NewKey(string label, HashSet<string> taken)
    {
        var stem = NotKey().Replace(label.ToLowerInvariant(), "_").Trim('_');
        if (stem.Length == 0 || !char.IsLetter(stem[0])) stem = "q_" + stem;
        stem = stem.Length > 30 ? stem[..30].TrimEnd('_') : stem;
        var key = stem;
        for (var n = 2; taken.Contains(key); n++) key = $"{stem}_{n}";
        return key;
    }

    /// <summary>
    /// The unit's answers checked against the step's fields asked: the problem, or null with the answers to store. Stars are "1" to
    /// "5", Yes / No, a choice from the list, several choices from the list, a comment (at most 1000 characters, no emojis); a
    /// required field must be answered. Keys not asked are ignored.
    /// </summary>
    public static string? AnswerProblem(IReadOnlyList<FeedbackField> asked, IReadOnlyDictionary<string, JsonElement>? answers, out FeedbackCheckedAnswer result)
    {
        result = new FeedbackCheckedAnswer([], null, [], null);
        var stored = new List<FeedbackAnswer>();
        byte? stars = null;
        IReadOnlyList<string> reasons = [];
        string? comment = null;
        foreach (var f in asked)
        {
            var raw = answers is not null && answers.TryGetValue(f.Key, out var v) ? v : default;
            switch (f.Type)
            {
                case FeedbackFieldTypes.Rating:
                {
                    var n = raw.ValueKind switch
                    {
                        JsonValueKind.Number when raw.TryGetInt32(out var i) => i,
                        JsonValueKind.String when int.TryParse(raw.GetString(), out var i) => i,
                        _ => 0,
                    };
                    if (n == 0) { if (f.Required) return $"\"{f.Label}\": please choose from 1 to 5 stars."; continue; }
                    if (n is < 1 or > 5) return $"\"{f.Label}\": please choose from 1 to 5 stars.";
                    stars ??= (byte)n;
                    stored.Add(new FeedbackAnswer(f.Key, f.Label, f.Type, n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    break;
                }
                case FeedbackFieldTypes.YesNo:
                {
                    var s = Str(raw);
                    if (s is null) { if (f.Required) return $"\"{f.Label}\": please answer Yes or No."; continue; }
                    var yn = string.Equals(s, "Yes", StringComparison.OrdinalIgnoreCase) ? "Yes" : string.Equals(s, "No", StringComparison.OrdinalIgnoreCase) ? "No" : null;
                    if (yn is null) return $"\"{f.Label}\": please answer Yes or No.";
                    stored.Add(new FeedbackAnswer(f.Key, f.Label, f.Type, yn));
                    break;
                }
                case FeedbackFieldTypes.Choice:
                {
                    var s = Str(raw);
                    if (s is null) { if (f.Required) return $"\"{f.Label}\": please choose one."; continue; }
                    var match = f.Options.FirstOrDefault(o => string.Equals(o, s, StringComparison.Ordinal));
                    if (match is null) return $"\"{f.Label}\": please choose from the list.";
                    stored.Add(new FeedbackAnswer(f.Key, f.Label, f.Type, match));
                    break;
                }
                case FeedbackFieldTypes.MultiChoice:
                {
                    var picked = new List<string>();
                    var items = raw.ValueKind == JsonValueKind.Array ? raw.EnumerateArray().Select(Str).ToList()
                        : Str(raw) is { } one ? [one] : [];
                    foreach (var s in items.Where(s => s is not null))
                    {
                        var match = f.Options.FirstOrDefault(o => string.Equals(o, s, StringComparison.Ordinal));
                        if (match is null) return $"\"{f.Label}\": please choose from the list.";
                        if (!picked.Contains(match)) picked.Add(match);
                    }
                    if (picked.Count == 0) { if (f.Required) return $"\"{f.Label}\": please choose at least one."; continue; }
                    if (reasons.Count == 0) reasons = picked;
                    stored.Add(new FeedbackAnswer(f.Key, f.Label, f.Type, null, picked));
                    break;
                }
                case FeedbackFieldTypes.Comment:
                {
                    var s = raw.ValueKind == JsonValueKind.String ? raw.GetString() : null;
                    if (string.IsNullOrWhiteSpace(s)) { if (f.Required) return $"\"{f.Label}\": please write your answer."; continue; }
                    if (FeedbackRules.HasEmoji(s)) return FeedbackRules.EmojiMessage;
                    if (FeedbackRules.Text(s, FeedbackRules.MaxComment, multiline: true) is not { } text)
                        return $"\"{f.Label}\": please keep it within {FeedbackRules.MaxComment} characters.";
                    comment ??= text;
                    stored.Add(new FeedbackAnswer(f.Key, f.Label, f.Type, text));
                    break;
                }
            }
        }
        if (stored.Count == 0) return "Please answer at least one question.";
        result = new FeedbackCheckedAnswer(stored, stars, reasons, comment);
        return null;
    }

    /// <summary>
    /// An older ZED MSME app's answer (stars, reason ticks, comment) as answers to the form: the stars to the first star rating, the
    /// ticks to the first several-choices field, the comment to the first comment field.
    /// </summary>
    public static Dictionary<string, JsonElement> FromOldAnswer(IReadOnlyList<FeedbackField> asked, int stars, IReadOnlyList<string>? reasons, string? comment)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (asked.FirstOrDefault(f => f.Type == FeedbackFieldTypes.Rating) is { } r && stars > 0) map[r.Key] = JsonSerializer.SerializeToElement(stars);
        if (asked.FirstOrDefault(f => f.Type == FeedbackFieldTypes.MultiChoice) is { } m && reasons is { Count: > 0 }) map[m.Key] = JsonSerializer.SerializeToElement(reasons);
        if (asked.FirstOrDefault(f => f.Type == FeedbackFieldTypes.Comment) is { } c && !string.IsNullOrWhiteSpace(comment)) map[c.Key] = JsonSerializer.SerializeToElement(comment);
        return map;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static string Serialize(IReadOnlyList<FeedbackAnswer> answers) => JsonSerializer.Serialize(answers, Json);

    /// <summary>The stored answers, or none (an answer of the old form or text that cannot be read).</summary>
    public static IReadOnlyList<FeedbackAnswer> Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];
        try { return JsonSerializer.Deserialize<List<FeedbackAnswer>>(stored, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    private static string? Str(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString()?.Trim() is { Length: > 0 } s ? s : null,
        JsonValueKind.Number => e.GetRawText(),
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        _ => null,
    };

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NotKey();
}
