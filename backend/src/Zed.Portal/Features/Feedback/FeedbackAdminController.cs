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
/// (<see cref="FeedbackViewAccess"/>); the forms and settings stay the Admin's.
/// </summary>
[Route("api/staff/feedback")]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
public sealed class FeedbackAdminController(
    ISqlExecutor db,
    IPortalSettings settings,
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
            if (!FeedbackSteps.IsStep(step)) return this.Problem400("Unknown step.");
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

    public sealed record OptionsResponse(IReadOnlyList<string> States, IReadOnlyList<string> Levels, IReadOnlyList<EntityRow> Entities);

    /// <summary>GET api/staff/feedback/responses/options — the filter lists (states, levels / schemes, entities rated).</summary>
    [HttpGet("responses/options")]
    public async Task<ActionResult<OptionsResponse>> Options(CancellationToken ct)
    {
        if (!FeedbackViewAccess.CanViewFeedback(CurrentUser)) return FeedbackViewAccess.Refused();
        return new OptionsResponse(
            await db.QuerySqlAsync<string>(StatesSql, null, ct),
            await db.QuerySqlAsync<string>(LevelsSql, null, ct),
            await db.QuerySqlAsync<EntityRow>(EntitiesSql, null, ct));
    }

    // ------------------------------------------------------------------ settings

    /// <summary>A step with its form (the fields in order, on and off ones).</summary>
    public sealed record StepForm(string StepKey, bool Enabled, IReadOnlyList<FeedbackField> Fields, string? UpdatedBy, DateTime? UpdatedOn);

    public sealed record FormLimits(int Fields, int Label, int Options, int Option, int MinOptions);

    public sealed record SettingsResponse(IReadOnlyList<StepForm> Steps, int LinkDays, int MaxLinkDays, FormLimits Limits);

    /// <summary>GET api/staff/feedback/settings — each step's form and on / off, and the e-mail link's days (the Admin).</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<SettingsResponse>> Settings(CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        var store = new FeedbackStore(db);
        var forms = await FeedbackForms.AllAsync(db, ct);
        var steps = (await store.StepsAsync(ct))
            .Select(s => new StepForm(s.StepKey, s.Enabled, forms.GetValueOrDefault(s.StepKey, []), s.UpdatedBy, s.UpdatedOn)).ToList();
        return new SettingsResponse(steps, FeedbackLinks.Days(await settings.GetAsync(FeedbackLinks.DaysSetting, ct)), FeedbackLinks.MaxDays,
            new FormLimits(FeedbackForms.MaxFields, FeedbackForms.MaxLabel, FeedbackForms.MaxOptions, FeedbackForms.MaxOption, FeedbackForms.MinOptions));
    }

    /// <summary>The step on / off and its form (2026-12-09: the fields replace the question and reason ticks).</summary>
    public sealed record StepRequest(bool Enabled, IReadOnlyList<FieldRequest?>? Fields);

    /// <summary>A field as the page sends it (a new field has no key yet; the server makes one from its question).</summary>
    public sealed record FieldRequest(string? Key, string? Label, string? Type, IReadOnlyList<string?>? Options, bool Required, bool Enabled);

    public const string UpdateStepSql =
        "UPDATE dbo.FeedbackSteps SET Enabled = @Enabled, Question = @Question, Reasons = NULL, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE StepKey = @Step;";

    /// <summary>POST api/staff/feedback/settings/steps/{step} — the step's form and on / off (the Admin).</summary>
    [HttpPost("settings/steps/{step}")]
    public async Task<ActionResult<MessageResponse>> SaveStep(string step, StepRequest req, CancellationToken ct)
    {
        if (!IsAdmin) return FeedbackViewAccess.Refused();
        if (!FeedbackSteps.IsStep(step)) return NotFound();
        var asked = req.Fields?.Select(f => new FeedbackField(f?.Key ?? "", f?.Label ?? "", f?.Type ?? "",
            (f?.Options ?? []).Select(o => o ?? "").ToList(), f?.Required ?? false, f?.Enabled ?? false)).ToList();
        if (FeedbackForms.Problem(asked, out var fields) is { } problem) return this.Problem400(problem);
        if (req.Enabled && !fields.Any(f => f.Enabled)) return this.Problem400("Please add at least one question that is on, or switch the form off.");
        // The step's own question (the request mail's text): the first star rating's, else the first question.
        var first = fields.FirstOrDefault(f => f.Enabled && f.Type == FeedbackFieldTypes.Rating) ?? fields.FirstOrDefault(f => f.Enabled) ?? fields.FirstOrDefault();
        var question = first?.Label is { Length: > 0 } q ? (q.Length > FeedbackRules.MaxQuestion ? q[..FeedbackRules.MaxQuestion] : q) : "How was your experience?";
        await db.ExecuteSqlAsync(UpdateStepSql, new { Step = step, req.Enabled, Question = question, By = ActorId }, ct);
        await FeedbackForms.SaveAsync(db, step, fields, ActorId, ct);
        log.LogInformation("Feedback form {Step} saved by {UserId}: on {Enabled}, {Count} fields", step, ActorId, req.Enabled, fields.Count);
        return new MessageResponse("Saved.");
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
