using Zed.Core.Feedback;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-09 (the user: "I want to add one new feedback form ... During creation I can decide the feedback form is for which
/// status with other option"; migration 0153): the forms the Admin adds in Admin -> Settings -> Feedback. Each is a dbo.FeedbackSteps
/// row (IsCustom = 1, StepKey "form_n") with its name, module, level (null = every level) and the status that asks it; its questions
/// are dbo.FeedbackFormFields rows as the standard forms'. Deleting one switches it off for good (DeletedOn); its answers stay.
/// </summary>
public static class FeedbackAddedForms
{
    public const int MaxName = 100;
    public const int MaxForms = 50;

    public const string TakenMessage = "Another feedback form is already asked at this status. Please choose another status, or edit or delete that form.";

    /// <summary>A checked name and trigger.</summary>
    public sealed record Trigger(string Name, string Module, string? Level, string Status);

    /// <summary>
    /// Adds a form: the next "form_n" key (locked so two Admins do not take the same), at the end of the list, added now (server
    /// time, as the cases' status dates: only cases reaching the status from now on are asked). Returns the key.
    /// </summary>
    public const string InsertSql =
        "SET XACT_ABORT ON; BEGIN TRANSACTION; " +
        "DECLARE @n int = (SELECT ISNULL(MAX(TRY_CAST(SUBSTRING(StepKey, 6, 10) AS int)), 0) + 1 FROM dbo.FeedbackSteps WITH (UPDLOCK, HOLDLOCK) WHERE StepKey LIKE 'form[_]%'); " +
        "DECLARE @key varchar(30) = 'form_' + CAST(@n AS varchar(10)); " +
        "INSERT INTO dbo.FeedbackSteps (StepKey, Enabled, Question, Reasons, SortOrder, UpdatedBy, UpdatedOn, FormName, Module, Level, TriggerStatus, IsCustom, SendMail, CreatedOn) " +
        "SELECT @key, @Enabled, @Question, NULL, ISNULL(MAX(SortOrder), 0) + 1, @By, SYSUTCDATETIME(), @Name, @Module, @Level, @Status, 1, @SendMail, GETDATE() FROM dbo.FeedbackSteps; " +
        "COMMIT TRANSACTION; SELECT @key;";

    /// <summary>An added form's name and trigger.</summary>
    public const string UpdateSql =
        "UPDATE dbo.FeedbackSteps SET FormName = @Name, Module = @Module, Level = @Level, TriggerStatus = @Status " +
        "WHERE StepKey = @Step AND IsCustom = 1 AND DeletedOn IS NULL;";

    /// <summary>Deletes an added form: off for good; its items and answers stay.</summary>
    public const string DeleteSql =
        "UPDATE dbo.FeedbackSteps SET Enabled = 0, DeletedOn = SYSUTCDATETIME(), DeletedBy = @By WHERE StepKey = @Step AND IsCustom = 1 AND DeletedOn IS NULL;";

    /// <summary>
    /// The added form's name and trigger checked: a name (up to 100 characters, no emojis, not another added form's), a module, for
    /// Certification a level of Administration -> Certification Levels or none (every level), a status of the module (the level's
    /// flow) and no other form asking at it (<see cref="FeedbackTriggers.Conflict"/>). <paramref name="self"/>: the form edited.
    /// </summary>
    public static string? Problem(string? name, string? module, string? level, string? status, IReadOnlyList<FeedbackTriggers.Module> catalogue,
        IReadOnlyList<FeedbackStepRow> forms, string? self, out Trigger trigger)
    {
        trigger = new Trigger("", "", null, "");
        if (FeedbackRules.HasEmoji(name)) return FeedbackRules.EmojiMessage;
        if (FeedbackRules.Text(name, MaxName) is not { } cleanName) return $"Please enter the form's name (up to {MaxName} characters).";
        if (forms.Any(f => f.IsCustom && !f.IsDeleted && f.StepKey != self && string.Equals(f.FormName?.Trim(), cleanName, StringComparison.OrdinalIgnoreCase)))
            return $"A feedback form named \"{cleanName}\" is already there. Please choose another name.";
        var m = FeedbackModules.All.FirstOrDefault(x => string.Equals(x, module?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (m is null) return "Please choose the module: Certification, Handholding, Surveillance or Incentives.";
        string? lv = null;
        if (m == FeedbackModules.Certification && !string.IsNullOrWhiteSpace(level))
        {
            lv = FeedbackTriggers.LevelCode(level);
            if (lv is null) return "Please choose a level of Administration, Certification Levels (or every level).";
        }
        var st = status?.Trim() ?? "";
        if (FeedbackTriggers.StatusName(catalogue, m, lv, st) is null)
            return lv is null ? "Please choose the status that asks this form." : $"Please choose a status that {Zed.Core.Data.LevelRegistry.NameOf(lv)} cases go through.";
        if (FeedbackTriggers.Conflict(forms, self, m, st, lv) is { } other)
        {
            return other.IsCustom
                ? $"The form \"{other.FormName}\" is already asked at this status. Only one form is asked at a status: please choose another status, or change or delete that form."
                : $"The standard form \"{StandardName(other.StepKey)}\" is already asked at this status. Only one form is asked at a status: please choose another status.";
        }
        trigger = new Trigger(cleanName, m, lv, st);
        return null;
    }

    /// <summary>A standard form's name in the server's messages (the page shows the Admin's wording from Texts).</summary>
    public static string StandardName(string stepKey) => stepKey switch
    {
        FeedbackSteps.Assessment => "Assessment completed",
        FeedbackSteps.Certificate => "Certificate issued",
        FeedbackSteps.Milestone => "Handholding milestone",
        FeedbackSteps.Surveillance => "Surveillance done",
        FeedbackSteps.Incentive => "Incentive paid",
        _ => stepKey,
    };
}
