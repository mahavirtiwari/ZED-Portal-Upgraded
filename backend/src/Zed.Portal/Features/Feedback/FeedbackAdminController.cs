using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Msme.Schemes;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): Admin -> Feedback on the main portal (the Admin of all three portals works from main): every
/// step response with who it was about, and the settings. 2026-12-09 (the user): feedback on the processes, "not a ticketing
/// system": no tickets; each step has its own form (fields: star rating, Yes / No, one choice, several choices, comment) and
/// the answers are shown field by field. The answers (list, summary, Excel) are open to the "Feedback" view tick
/// (<see cref="FeedbackViewAccess"/>); the forms and settings stay the Admin's. 2026-12-09 (the user: "I want to add one new
/// feedback form ... During creation I can decide the feedback form is for which status with other option"; migration 0153): the
/// Admin adds forms, each with its name, module, level and the status that asks it (<see cref="FeedbackTriggers"/>), and deletes
/// them (their answers stay); every form has its request e-mail on or off.
/// </summary>
[Route("api/staff/feedback")]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
public sealed class FeedbackAdminController(
    ISqlExecutor db,
    IPortalSettings settings,
    Zed.Core.Content.IContentBlockStore texts,
    ILogger<FeedbackAdminController> log) : StaffApiController
{
    public const int MaxRows = 20000;

    private bool IsAdmin => CurrentUser.RoleId == (int)UserRole.Admin;

    /// <summary>The module's times are UTC (SYSUTCDATETIME); the Admin's dates are Indian days (UTC+05:30, no daylight saving).</summary>
    public const int IstMinutes = 330;

    // ------------------------------------------------------------------ responses

    /// <summary>A step item with its answer (none when pending or skipped) and its subjects ("kind|system|id|name" per line).</summary>
    public sealed record ResponseRow(int Id, string ZedId, string? UnitName, string? StateName, string StepKey, string SourceSystem, string? Level,
        int? Milestone, string? SchemeCode, string? Topic, string Status, DateTime CreatedOn, DateTime? MailedOn, DateTime? ClosedOn,
        byte? Stars, string? Reasons, string? Comment, string? Channel, DateTime? AnsweredOn, string? Answers, string? Subjects);

    public const string ResponsesHead =
        "SELECT TOP (20000) d.Id, d.ZedId, u.EnterpriseName AS UnitName, u.StateName, d.StepKey, d.SourceSystem, d.Level, d.Milestone, d.SchemeCode, d.Topic, " +
        "d.Status, d.CreatedOn, d.MailedOn, d.ClosedOn, r.Stars, r.Reasons, r.Comment, r.Channel, r.AnsweredOn, r.Answers, " +
        "(SELECT STRING_AGG(CAST(s.SubjectKind + '|' + s.SubjectSystem + '|' + s.UserId + '|' + ISNULL(s.UserName, N'') AS nvarchar(max)), CHAR(10)) " +
        "FROM dbo.FeedbackSubjects s WHERE s.DueId = d.Id) AS Subjects " +
        "FROM dbo.FeedbackDue d LEFT JOIN dbo.FeedbackResponses r ON r.DueId = d.Id " +
        "OUTER APPLY (SELECT TOP (1) m.EnterpriseName, m.StateName FROM dbo.Msme m WHERE m.ZedId = d.ZedId) u WHERE 1 = 1";

    public const string StepFilter = " AND d.StepKey = @Step";
    public const string StarsFilter = " AND r.Stars = @Stars";
    public const string AnsweredFilter = " AND d.Status = @Status";
    public const string FromFilter = " AND d.CreatedOn >= @From";
    public const string ToFilter = " AND d.CreatedOn < @To";
    public const string StateFilter = " AND u.StateName = @State";
    public const string LevelFilter = " AND (d.Level = @Level OR d.SchemeCode = @Level)";
    public const string EntityFilter = " AND EXISTS (SELECT 1 FROM dbo.FeedbackSubjects e WHERE e.DueId = d.Id AND e.UserId = @Entity AND e.SubjectSystem = @EntitySystem)";
    public const string ResponsesTail = " ORDER BY d.Id DESC;";

    public sealed record ResponsesResponse(IReadOnlyList<ResponseRow> Rows, bool Capped);

    /// <summary>GET api/staff/feedback/responses — items and answers, newest first, by the filters (all optional).</summary>
    [HttpGet("responses")]
    public async Task<ActionResult<ResponsesResponse>> Responses([FromQuery] string? step, [FromQuery] int? stars, [FromQuery] string? status,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? state, [FromQuery] string? level, [FromQuery] string? entity, CancellationToken ct)
    {
        if (!FeedbackViewAccess.CanViewFeedback(CurrentUser)) return FeedbackViewAccess.Refused();
        var sql = new StringBuilder(ResponsesHead);
        var p = new Dapper.DynamicParameters();
        if (!string.IsNullOrWhiteSpace(step))
        {
            if (!FeedbackSteps.IsAnyStep(step)) return this.Problem400("Unknown step.");
            sql.Append(StepFilter);
            p.Add("Step", step);
        }
        if (stars is { } s)
        {
            if (s is < 1 or > 5) return this.Problem400("Stars are 1 to 5.");
            sql.Append(StarsFilter);
            p.Add("Stars", (byte)s);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (status is not ("Pending" or "Answered" or "Skipped")) return this.Problem400("Unknown status.");
            sql.Append(AnsweredFilter);
            p.Add("Status", status);
        }
        if (Day(from) is { } f)
        {
            sql.Append(FromFilter);
            p.Add("From", f.ToDateTime(TimeOnly.MinValue).AddMinutes(-IstMinutes));
        }
        if (Day(to) is { } t)
        {
            sql.Append(ToFilter);
            p.Add("To", t.AddDays(1).ToDateTime(TimeOnly.MinValue).AddMinutes(-IstMinutes));
        }
        if (!string.IsNullOrWhiteSpace(state))
        {
            sql.Append(StateFilter);
            p.Add("State", state.Trim());
        }
        if (!string.IsNullOrWhiteSpace(level))
        {
            sql.Append(LevelFilter);
            p.Add("Level", level.Trim());
        }
        if (!string.IsNullOrWhiteSpace(entity))
        {
            // "system|userId" as the options list gives it.
            var parts = entity.Split('|', 2);
            if (parts.Length != 2 || parts[1].Trim().Length == 0) return this.Problem400("Unknown entity.");
            sql.Append(EntityFilter);
            p.Add("EntitySystem", parts[0].Trim());
            p.Add("Entity", parts[1].Trim());
        }
        sql.Append(ResponsesTail);
        var rows = await db.QuerySqlAsync<ResponseRow>(sql.ToString(), p, ct);
        return new ResponsesResponse(rows, rows.Count >= MaxRows);
    }

    private static DateOnly? Day(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public sealed record EntityRow(string SubjectKind, string SubjectSystem, string UserId, string? UserName);

    public const string StatesSql =
        "SELECT DISTINCT m.StateName FROM dbo.FeedbackDue d JOIN dbo.Msme m ON m.ZedId = d.ZedId WHERE ISNULL(m.StateName, '') <> '' ORDER BY m.StateName;";

    public const string LevelsSql =
        "SELECT DISTINCT COALESCE(NULLIF(d.SchemeCode, ''), d.Level) AS Level FROM dbo.FeedbackDue d WHERE COALESCE(NULLIF(d.SchemeCode, ''), d.Level) IS NOT NULL ORDER BY 1;";

    public const string EntitiesSql =
        "SELECT s.SubjectKind, s.SubjectSystem, s.UserId, MAX(s.UserName) AS UserName FROM dbo.FeedbackSubjects s " +
        "GROUP BY s.SubjectKind, s.SubjectSystem, s.UserId ORDER BY s.SubjectKind, MAX(s.UserName), s.UserId;";

    /// <summary>2026-12-09 (migration 0153): a form for the lists: an added form's name (null: a standard form), deleted ones too.</summary>
    public sealed record FormName(string StepKey, string? Name, string Module, bool Custom, bool Deleted);

    public sealed record OptionsResponse(IReadOnlyList<string> States, IReadOnlyList<string> Levels, IReadOnlyList<EntityRow> Entities,
        IReadOnlyList<FormName>? Forms = null);

    /// <summary>GET api/staff/feedback/responses/options — the filter lists (states, levels / schemes, entities rated, the forms).</summary>
    [HttpGet("responses/options")]
    public async Task<ActionResult<OptionsResponse>> Options(CancellationToken ct)
    {
        if (!FeedbackViewAccess.CanViewFeedback(CurrentUser)) return FeedbackViewAccess.Refused();
        var forms = (await new FeedbackStore(db).StepsAsync(ct))
            .Select(f => new FormName(f.StepKey, f.IsCustom ? f.FormName : null, f.ModuleName, f.IsCustom, f.IsDeleted)).ToList();
        return new OptionsResponse(
            await db.QuerySqlAsync<string>(StatesSql, null, ct),
            await db.QuerySqlAsync<string>(LevelsSql, null, ct),
            await db.QuerySqlAsync<EntityRow>(EntitiesSql, null, ct),
            forms);
    }

    // ------------------------------------------------------------------ settings

    /// <summary>
    /// A form with its fields (in order, on and off ones). 2026-12-09 (migration 0153): its module and the status that asks it (the
    /// standard five: their own status), an added form's name and level (null = every level), and its request e-mail on or off.
    /// </summary>
    public sealed record StepForm(string StepKey, bool Enabled, IReadOnlyList<FeedbackField> Fields, string? UpdatedBy, DateTime? UpdatedOn,
        string? Name = null, string? Module = null, string? Level = null, string? TriggerStatus = null, string? TriggerName = null,
        bool Custom = false, bool SendMail = true);

    public sealed record FormLimits(int Fields, int Label, int Options, int Option, int MinOptions, int Name = FeedbackAddedForms.MaxName);

    public sealed record SettingsResponse(IReadOnlyList<StepForm> Steps, int LinkDays, int MaxLinkDays, FormLimits Limits,
        IReadOnlyList<FeedbackTriggers.Module>? Modules = null, IReadOnlyList<StepStats>? Stats = null);

    /// <summary>
    /// 2026-12-09 (the Feedback forms page redesign): a form's answers so far, how many gave stars, this month's (Indian month), the
    /// average of its first star rating, and the cards still waiting. Every form ever asked, deleted ones included (the page shows its own).
    /// </summary>
    public sealed record StepStats(string StepKey, int Answered, int Rated, int AnsweredThisMonth, int Pending, decimal? Average);

    public const string StatsSql =
        "SELECT d.StepKey, " +
        "SUM(CASE WHEN r.Id IS NOT NULL THEN 1 ELSE 0 END) AS Answered, COUNT(r.Stars) AS Rated, " +
        "SUM(CASE WHEN r.AnsweredOn >= @MonthStart THEN 1 ELSE 0 END) AS AnsweredThisMonth, " +
        "SUM(CASE WHEN d.Status = 'Pending' THEN 1 ELSE 0 END) AS Pending, " +
        "CAST(ROUND(AVG(CAST(r.Stars AS decimal(5, 2))), 1) AS decimal(3, 1)) AS Average " +
        "FROM dbo.FeedbackDue d LEFT JOIN dbo.FeedbackResponses r ON r.DueId = d.Id GROUP BY d.StepKey;";

    /// <summary>The first day of this Indian month as UTC (the answers' AnsweredOn is UTC).</summary>
    public static DateTime MonthStartUtc(DateTime utcNow)
    {
        var ist = utcNow.AddMinutes(330);
        return new DateTime(ist.Year, ist.Month, 1, 0, 0, 0, DateTimeKind.Unspecified).AddMinutes(-330);
    }

    /// <summary>GET api/staff/feedback/settings — every form (the standard five and the Admin's, not the deleted ones), the modules'
    /// statuses an added form can be asked at, and the e-mail link's days (the Admin).</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<SettingsResponse>> Settings(CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        var store = new FeedbackStore(db);
        var forms = await FeedbackForms.AllAsync(db, ct);
        var catalogue = await FeedbackTriggers.CatalogueAsync(db, texts, log, ct);
        var steps = (await store.StepsAsync(ct)).Where(s => !s.IsDeleted).Select(s =>
        {
            var trigger = FeedbackTriggers.TriggerOf(s);
            return new StepForm(s.StepKey, s.Enabled, forms.GetValueOrDefault(s.StepKey, []), s.UpdatedBy, s.UpdatedOn,
                s.IsCustom ? s.FormName : null, s.ModuleName, s.IsCustom ? s.Level : null, trigger?.Status,
                trigger is { } t ? FeedbackTriggers.StatusName(catalogue, t.Module, t.Level, t.Status) : null, s.IsCustom, s.SendMail);
        }).ToList();
        var stats = await db.QuerySqlAsync<StepStats>(StatsSql, new { MonthStart = MonthStartUtc(DateTime.UtcNow) }, ct);
        return new SettingsResponse(steps, FeedbackLinks.Days(await settings.GetAsync(FeedbackLinks.DaysSetting, ct)), FeedbackLinks.MaxDays,
            new FormLimits(FeedbackForms.MaxFields, FeedbackForms.MaxLabel, FeedbackForms.MaxOptions, FeedbackForms.MaxOption, FeedbackForms.MinOptions),
            catalogue, stats);
    }

    /// <summary>
    /// The step on / off and its form (2026-12-09: the fields replace the question and reason ticks). 2026-12-09 (migration 0153):
    /// the request e-mail on / off (null: unchanged); an added form's name, module, level (blank = every level) and status.
    /// </summary>
    public sealed record StepRequest(bool Enabled, IReadOnlyList<FieldRequest?>? Fields, bool? SendMail = null,
        string? Name = null, string? Module = null, string? Level = null, string? Status = null);

    /// <summary>A field as the page sends it (a new field has no key yet; the server makes one from its question).</summary>
    public sealed record FieldRequest(string? Key, string? Label, string? Type, IReadOnlyList<string?>? Options, bool Required, bool Enabled);

    public const string UpdateStepSql =
        "UPDATE dbo.FeedbackSteps SET Enabled = @Enabled, Question = @Question, Reasons = NULL, SendMail = ISNULL(@SendMail, SendMail), UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() " +
        "WHERE StepKey = @Step AND DeletedOn IS NULL;";

    /// <summary>POST api/staff/feedback/settings/steps/{step} — the form, on / off and its request e-mail; an added form's name and trigger (the Admin).</summary>
    [HttpPost("settings/steps/{step}")]
    public async Task<ActionResult<MessageResponse>> SaveStep(string step, StepRequest req, CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        if (!FeedbackSteps.IsAnyStep(step)) return NotFound();
        var all = await new FeedbackStore(db).StepsAsync(ct);
        var form = all.FirstOrDefault(s => s.StepKey == step);
        if (form is { IsDeleted: true } || (form is null && !FeedbackSteps.IsStep(step))) return NotFound();
        if (FieldsProblem(req, out var fields, out var question) is { } problem) return this.Problem400(problem);
        // An added form's name and trigger (all three sent; none = unchanged, as the list's on / off switch sends).
        if (form is { IsCustom: true } && (req.Name is not null || req.Module is not null || req.Status is not null))
        {
            var catalogue = await FeedbackTriggers.CatalogueAsync(db, texts, log, ct);
            if (FeedbackAddedForms.Problem(req.Name, req.Module, req.Level, req.Status, catalogue, all, step, out var trigger) is { } tp) return this.Problem400(tp);
            try
            {
                await db.ExecuteSqlAsync(FeedbackAddedForms.UpdateSql, new { Step = step, trigger.Name, trigger.Module, trigger.Level, trigger.Status }, ct);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
            {
                return this.Problem400(FeedbackAddedForms.TakenMessage);
            }
        }
        await db.ExecuteSqlAsync(UpdateStepSql, new { Step = step, req.Enabled, Question = question, req.SendMail, By = ActorId }, ct);
        await FeedbackForms.SaveAsync(db, step, fields, ActorId, ct);
        log.LogInformation("Feedback form {Step} saved by {UserId}: on {Enabled}, {Count} fields", step, ActorId, req.Enabled, fields.Count);
        return new MessageResponse("Saved.");
    }

    /// <summary>The form's fields cleaned and its own question (the request mail's: the first star rating's, else the first question), or the problem.</summary>
    private static string? FieldsProblem(StepRequest req, out IReadOnlyList<FeedbackField> fields, out string question)
    {
        question = "";
        var asked = req.Fields?.Select(f => new FeedbackField(f?.Key ?? "", f?.Label ?? "", f?.Type ?? "",
            (f?.Options ?? []).Select(o => o ?? "").ToList(), f?.Required ?? false, f?.Enabled ?? false)).ToList();
        if (FeedbackForms.Problem(asked, out fields) is { } problem) return problem;
        if (req.Enabled && !fields.Any(f => f.Enabled)) return "Please add at least one question that is on, or switch the form off.";
        var first = fields.FirstOrDefault(f => f.Enabled && f.Type == FeedbackFieldTypes.Rating) ?? fields.FirstOrDefault(f => f.Enabled) ?? fields.FirstOrDefault();
        question = first?.Label is { Length: > 0 } q ? (q.Length > FeedbackRules.MaxQuestion ? q[..FeedbackRules.MaxQuestion] : q) : "How was your experience?";
        return null;
    }

    public sealed record AddedResponse(string Message, string StepKey);

    /// <summary>
    /// POST api/staff/feedback/settings/forms — adds a form (2026-12-09, migration 0153): its name, module, level (blank = every
    /// level), the status that asks it, on / off, its request e-mail and its questions (the Admin). Refused when another form
    /// already asks at that status.
    /// </summary>
    [HttpPost("settings/forms")]
    public async Task<ActionResult<AddedResponse>> AddForm(StepRequest req, CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        var all = await new FeedbackStore(db).StepsAsync(ct);
        if (all.Count(s => s.IsCustom && !s.IsDeleted) >= FeedbackAddedForms.MaxForms)
            return this.Problem400($"At most {FeedbackAddedForms.MaxForms} added forms can be kept: delete one first.");
        var catalogue = await FeedbackTriggers.CatalogueAsync(db, texts, log, ct);
        if (FeedbackAddedForms.Problem(req.Name, req.Module, req.Level, req.Status, catalogue, all, null, out var trigger) is { } tp) return this.Problem400(tp);
        if (FieldsProblem(req, out var fields, out var question) is { } problem) return this.Problem400(problem);
        string key;
        try
        {
            key = (await db.QuerySqlAsync<string>(FeedbackAddedForms.InsertSql, new
            {
                req.Enabled, Question = question, SendMail = req.SendMail ?? true, By = ActorId, trigger.Name, trigger.Module, trigger.Level, trigger.Status,
            }, ct)).Single();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return this.Problem400(FeedbackAddedForms.TakenMessage);
        }
        await FeedbackForms.SaveAsync(db, key, fields, ActorId, ct);
        log.LogInformation("Feedback form {Step} ({Name}) added by {UserId}: {Module} {Level} status {Status}", key, trigger.Name, ActorId, trigger.Module, trigger.Level ?? "every level", trigger.Status);
        return new AddedResponse("Feedback form added.", key);
    }

    /// <summary>
    /// DELETE api/staff/feedback/settings/forms/{step} — deletes a form the Admin added (2026-12-09): it is no longer asked (its open
    /// cards go) and its answers stay in the responses. The standard five can only be switched off.
    /// </summary>
    [HttpDelete("settings/forms/{step}")]
    public async Task<ActionResult<MessageResponse>> DeleteForm(string step, CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        if (FeedbackSteps.IsStep(step)) return this.Problem400("A standard form cannot be deleted: switch it off instead.");
        if (!FeedbackSteps.IsAdded(step)) return NotFound();
        if (await db.ExecuteSqlAsync(FeedbackAddedForms.DeleteSql, new { Step = step, By = ActorId }, ct) == 0) return NotFound();
        log.LogInformation("Feedback form {Step} deleted by {UserId}", step, ActorId);
        return new MessageResponse("Feedback form deleted. Its answers stay in the responses.");
    }

    public sealed record LinkDaysRequest(int Days);

    /// <summary>POST api/staff/feedback/settings/link-days — how long a request mail's link works (1 to 90 days).</summary>
    [HttpPost("settings/link-days")]
    public async Task<ActionResult<MessageResponse>> SaveLinkDays(LinkDaysRequest req, CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        if (req.Days is < 1 or > FeedbackLinks.MaxDays) return this.Problem400($"Please enter from 1 to {FeedbackLinks.MaxDays} days.");
        await settings.SetAsync(FeedbackLinks.DaysSetting, req.Days.ToString(CultureInfo.InvariantCulture), ActorId, ct);
        return new MessageResponse("Saved.");
    }
}
