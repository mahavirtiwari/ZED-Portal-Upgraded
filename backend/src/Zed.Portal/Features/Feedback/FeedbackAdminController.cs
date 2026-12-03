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
/// step response with who it was about, the tickets (owner, replies, status) and the settings (per step question, reason
/// ticks and on/off; the sub-categories; the e-mail link's days). Only the Admin sees which unit gave which rating.
/// </summary>
[Route("api/staff/feedback")]
[StaffRoles(UserRole.Admin)]
public sealed class FeedbackAdminController(
    ISqlExecutor db,
    IPortalSettings settings,
    FeedbackMailer mailer,
    IWebHostEnvironment env,
    IOptions<PortalOptions> portal,
    ILogger<FeedbackAdminController> log) : StaffApiController
{
    public const int MaxRows = 20000;

    /// <summary>The module's times are UTC (SYSUTCDATETIME); the Admin's dates are Indian days (UTC+05:30, no daylight saving).</summary>
    public const int IstMinutes = 330;

    // ------------------------------------------------------------------ responses

    /// <summary>A step item with its answer (none when pending or skipped) and its subjects ("kind|system|id|name" per line).</summary>
    public sealed record ResponseRow(int Id, string ZedId, string? UnitName, string? StateName, string StepKey, string SourceSystem, string? Level,
        int? Milestone, string? SchemeCode, string? Topic, string Status, DateTime CreatedOn, DateTime? MailedOn, DateTime? ClosedOn,
        byte? Stars, string? Reasons, string? Comment, string? Channel, DateTime? AnsweredOn, string? Subjects);

    public const string ResponsesHead =
        "SELECT TOP (20000) d.Id, d.ZedId, u.EnterpriseName AS UnitName, u.StateName, d.StepKey, d.SourceSystem, d.Level, d.Milestone, d.SchemeCode, d.Topic, " +
        "d.Status, d.CreatedOn, d.MailedOn, d.ClosedOn, r.Stars, r.Reasons, r.Comment, r.Channel, r.AnsweredOn, " +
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
    public async Task<ActionResult<OptionsResponse>> Options(CancellationToken ct) =>
        new OptionsResponse(
            await db.QuerySqlAsync<string>(StatesSql, null, ct),
            await db.QuerySqlAsync<string>(LevelsSql, null, ct),
            await db.QuerySqlAsync<EntityRow>(EntitiesSql, null, ct));

    // ------------------------------------------------------------------ tickets

    public sealed record TicketListRow(int Id, string? TicketNo, string ZedId, string? UnitName, string? StateName, string Category, string? CategoryName,
        string Subject, string Channel, string Status, string? OwnerUserId, string? OwnerName, DateTime OpenedOn, DateTime? AssignedOn,
        DateTime? FirstReplyOn, DateTime? ResolvedOn, DateTime? UpdatedOn, int Replies);

    public const string TicketsSql =
        "SELECT TOP (20000) t.Id, t.TicketNo, t.ZedId, u.EnterpriseName AS UnitName, u.StateName, t.Category, c.Name AS CategoryName, t.Subject, t.Channel, " +
        "t.Status, t.OwnerUserId, o.UserName AS OwnerName, t.OpenedOn, t.AssignedOn, t.FirstReplyOn, t.ResolvedOn, t.UpdatedOn, " +
        "(SELECT COUNT(*) FROM dbo.FeedbackTicketReplies r WHERE r.TicketId = t.Id) AS Replies " +
        "FROM dbo.FeedbackTickets t LEFT JOIN dbo.FeedbackCategories c ON c.Id = t.CategoryId " +
        "OUTER APPLY (SELECT TOP (1) m.EnterpriseName, m.StateName FROM dbo.Msme m WHERE m.ZedId = t.ZedId) u " +
        "OUTER APPLY (SELECT TOP (1) x.UserName FROM dbo.Users x WHERE x.UserId = t.OwnerUserId) o ORDER BY t.Id DESC;";

    /// <summary>GET api/staff/feedback/tickets — every ticket, newest first (the page filters).</summary>
    [HttpGet("tickets")]
    public async Task<ActionResult<IReadOnlyList<TicketListRow>>> Tickets(CancellationToken ct) =>
        Ok(await db.QuerySqlAsync<TicketListRow>(TicketsSql, null, ct));

    public const string TicketSql =
        "SELECT " + FeedbackStore.TicketColumns + " FROM dbo.FeedbackTickets t LEFT JOIN dbo.FeedbackCategories c ON c.Id = t.CategoryId WHERE t.Id = @Id;";

    public sealed record ReplyRow(int Id, string Reply, string RepliedBy, string? RepliedByName, DateTime RepliedOn, string StatusAfter);

    public const string RepliesSql =
        "SELECT r.Id, r.Reply, r.RepliedBy, x.UserName AS RepliedByName, r.RepliedOn, r.StatusAfter FROM dbo.FeedbackTicketReplies r " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = r.RepliedBy) x WHERE r.TicketId = @Id ORDER BY r.Id;";

    public sealed record TicketResponse(FeedbackTicketRow Ticket, FeedbackMailer.UnitRow? Unit, string? OwnerName, IReadOnlyList<ReplyRow> Replies);

    /// <summary>GET api/staff/feedback/tickets/{id} — the ticket, its unit (name, e-mail, mobile, state) and the replies.</summary>
    [HttpGet("tickets/{id:int}")]
    public async Task<ActionResult<TicketResponse>> Ticket(int id, CancellationToken ct)
    {
        if (await TicketAsync(id, ct) is not { } t) return NotFound();
        var owner = t.OwnerUserId is { Length: > 0 } ? (await OwnersAsync(ct)).FirstOrDefault(o => o.UserId == t.OwnerUserId)?.UserName : null;
        return new TicketResponse(t, await mailer.UnitAsync(t.ZedId, ct), owner, await db.QuerySqlAsync<ReplyRow>(RepliesSql, new { Id = id }, ct));
    }

    private async Task<FeedbackTicketRow?> TicketAsync(int id, CancellationToken ct) =>
        (await db.QuerySqlAsync<FeedbackTicketRow>(TicketSql, new { Id = id }, ct)).FirstOrDefault();

    public sealed record OwnerRow(string UserId, string? UserName, int RoleId);

    /// <summary>Staff who may own a ticket: the Admin, Master Admin, Ministry, Super Admin, Citizen Feedback and Call Center logins that are active.</summary>
    public const string OwnersSql =
        "SELECT UserId, UserName, RoleId FROM dbo.Users WHERE RoleId IN (1, 7, 8, 10, 11, 12) AND ISNULL(IsActive, 1) = 1 ORDER BY UserName, UserId;";

    private async Task<IReadOnlyList<OwnerRow>> OwnersAsync(CancellationToken ct) => await db.QuerySqlAsync<OwnerRow>(OwnersSql, null, ct);

    /// <summary>GET api/staff/feedback/owners — who a ticket can be assigned to.</summary>
    [HttpGet("owners")]
    public async Task<ActionResult<IReadOnlyList<OwnerRow>>> Owners(CancellationToken ct) => Ok(await OwnersAsync(ct));

    public sealed record OwnerRequest(string? OwnerUserId);

    /// <summary>The first assignment keeps its time; an open ticket moves to In progress.</summary>
    public const string AssignSql =
        "UPDATE dbo.FeedbackTickets SET OwnerUserId = @Owner, AssignedOn = ISNULL(AssignedOn, SYSUTCDATETIME()), " +
        "Status = CASE WHEN Status = 'Open' THEN 'InProgress' ELSE Status END, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    /// <summary>POST api/staff/feedback/tickets/{id}/owner — assigns the ticket to a staff user.</summary>
    [HttpPost("tickets/{id:int}/owner")]
    public async Task<ActionResult<MessageResponse>> Assign(int id, OwnerRequest req, CancellationToken ct)
    {
        if (await TicketAsync(id, ct) is null) return NotFound();
        var owner = (await OwnersAsync(ct)).FirstOrDefault(o => string.Equals(o.UserId, req.OwnerUserId?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (owner is null) return this.Problem400("Please choose who handles this ticket.");
        await db.ExecuteSqlAsync(AssignSql, new { Id = id, Owner = owner.UserId }, ct);
        log.LogInformation("Feedback ticket {Id} assigned to {Owner} by {UserId}", id, owner.UserId, ActorId);
        return new MessageResponse("Assigned.");
    }

    public sealed record UpdateRequest(string? Status, string? Reply);

    public const string ReplySql =
        "INSERT INTO dbo.FeedbackTicketReplies (TicketId, Reply, RepliedBy, StatusAfter) VALUES (@Id, @Reply, @By, @Status);";

    public const string StatusSql =
        "UPDATE dbo.FeedbackTickets SET Status = @Status, UpdatedOn = SYSUTCDATETIME(), " +
        "FirstReplyOn = CASE WHEN @Replied = 1 THEN ISNULL(FirstReplyOn, SYSUTCDATETIME()) ELSE FirstReplyOn END, " +
        "ResolvedOn = CASE WHEN @Status = 'Resolved' THEN SYSUTCDATETIME() ELSE NULL END WHERE Id = @Id;";

    /// <summary>
    /// POST api/staff/feedback/tickets/{id}/update — a reply and / or the status (In progress or Resolved; Resolved needs a
    /// reply). The reply is mailed to the unit and shown on its "My feedback" list.
    /// </summary>
    [HttpPost("tickets/{id:int}/update")]
    public async Task<ActionResult<MessageResponse>> Update(int id, UpdateRequest req, CancellationToken ct)
    {
        if (await TicketAsync(id, ct) is not { } t) return NotFound();
        var status = req.Status?.Trim() switch
        {
            FeedbackRules.InProgress => FeedbackRules.InProgress,
            FeedbackRules.Resolved => FeedbackRules.Resolved,
            _ => null,
        };
        if (status is null) return this.Problem400("Please choose In progress or Resolved.");
        string? reply = null;
        if (!string.IsNullOrWhiteSpace(req.Reply))
        {
            if (FeedbackRules.HasEmoji(req.Reply)) return this.Problem400(FeedbackRules.EmojiMessage);
            reply = FeedbackRules.Text(req.Reply, FeedbackRules.MaxReply, multiline: true);
            if (reply is null) return this.Problem400($"Please keep the reply within {FeedbackRules.MaxReply} characters.");
        }
        if (status == FeedbackRules.Resolved && reply is null) return this.Problem400("Please write the reply that resolves this ticket.");
        if (reply is null && status == t.Status) return this.Problem400("Please write a reply or change the status.");

        if (reply is not null) await db.ExecuteSqlAsync(ReplySql, new { Id = id, Reply = reply, By = ActorId, Status = status }, ct);
        await db.ExecuteSqlAsync(StatusSql, new { Id = id, Status = status, Replied = reply is null ? 0 : 1 }, ct);
        log.LogInformation("Feedback ticket {Id} set to {Status} by {UserId}{Reply}", id, status, ActorId, reply is null ? "" : " with a reply");
        if (reply is not null)
            await mailer.SafelyAsync(() => mailer.SendReplyAsync(t.ZedId, t.TicketNo ?? "", t.Subject, reply, status, ct), "ticket reply mail");
        return new MessageResponse(status == FeedbackRules.Resolved ? "Resolved; the reply was sent to the unit." : reply is null ? "Saved." : "Reply sent to the unit.");
    }

    /// <summary>GET api/staff/feedback/tickets/{id}/attachment — the unit's attached file.</summary>
    [HttpGet("tickets/{id:int}/attachment")]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        if (await TicketAsync(id, ct) is not { AttachmentName: { Length: > 0 } name } t) return NotFound();
        var full = SchemeUploads.Find(SchemeUploads.StorageRoot(env, portal.Value), t.ZedId.Trim(), FeedbackAttachments.Folder, name);
        return full is null ? NotFound() : SchemeUploads.Serve(this, full);
    }

    // ------------------------------------------------------------------ settings

    public sealed record SettingsResponse(IReadOnlyList<FeedbackStepRow> Steps, IReadOnlyList<FeedbackCategoryRow> Categories, int LinkDays, int MaxLinkDays);

    /// <summary>GET api/staff/feedback/settings — the steps, the sub-categories and the e-mail link's days.</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<SettingsResponse>> Settings(CancellationToken ct)
    {
        var store = new FeedbackStore(db);
        return new SettingsResponse(await store.StepsAsync(ct), await store.CategoriesAsync(ct),
            FeedbackLinks.Days(await settings.GetAsync(FeedbackLinks.DaysSetting, ct)), FeedbackLinks.MaxDays);
    }

    public sealed record StepRequest(bool Enabled, string? Question, IReadOnlyList<string>? Reasons);

    public const string UpdateStepSql =
        "UPDATE dbo.FeedbackSteps SET Enabled = @Enabled, Question = @Question, Reasons = @Reasons, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE StepKey = @Step;";

    /// <summary>POST api/staff/feedback/settings/steps/{step} — the step's question, reason ticks and on / off.</summary>
    [HttpPost("settings/steps/{step}")]
    public async Task<ActionResult<MessageResponse>> SaveStep(string step, StepRequest req, CancellationToken ct)
    {
        if (!FeedbackSteps.IsStep(step)) return NotFound();
        if (FeedbackRules.HasEmoji(req.Question) || (req.Reasons ?? []).Any(FeedbackRules.HasEmoji)) return this.Problem400(FeedbackRules.EmojiMessage);
        var question = FeedbackRules.Text(req.Question, FeedbackRules.MaxQuestion);
        if (question is null) return this.Problem400($"Please enter the question (up to {FeedbackRules.MaxQuestion} characters).");
        var reasons = new List<string>();
        foreach (var r in req.Reasons ?? [])
        {
            if (string.IsNullOrWhiteSpace(r)) continue;
            if (FeedbackRules.Text(r, FeedbackRules.MaxReason) is not { } clean) return this.Problem400($"Please keep each reason within {FeedbackRules.MaxReason} characters.");
            if (!reasons.Contains(clean, StringComparer.OrdinalIgnoreCase)) reasons.Add(clean);
        }
        if (reasons.Count > FeedbackRules.MaxReasons) return this.Problem400($"Please keep to {FeedbackRules.MaxReasons} reasons.");
        await db.ExecuteSqlAsync(UpdateStepSql, new { Step = step, req.Enabled, Question = question, Reasons = FeedbackRules.JoinReasons(reasons), By = ActorId }, ct);
        log.LogInformation("Feedback step {Step} saved by {UserId}: on {Enabled}, {Count} reasons", step, ActorId, req.Enabled, reasons.Count);
        return new MessageResponse("Saved.");
    }

    public sealed record CategoryRequest(string? Category, string? Name, bool Enabled, int SortOrder);

    public const string AddCategorySql =
        "INSERT INTO dbo.FeedbackCategories (Category, Name, Enabled, SortOrder, UpdatedBy, UpdatedOn) VALUES (@Category, @Name, @Enabled, @SortOrder, @By, SYSUTCDATETIME());";

    public const string UpdateCategorySql =
        "UPDATE dbo.FeedbackCategories SET Name = @Name, Enabled = @Enabled, SortOrder = @SortOrder, UpdatedBy = @By, UpdatedOn = SYSUTCDATETIME() WHERE Id = @Id;";

    /// <summary>POST api/staff/feedback/settings/categories — a new sub-category.</summary>
    [HttpPost("settings/categories")]
    public async Task<ActionResult<MessageResponse>> AddCategory(CategoryRequest req, CancellationToken ct)
    {
        var category = FeedbackRules.Categories.FirstOrDefault(c => c == req.Category?.Trim());
        if (category is null) return this.Problem400("Please choose Feedback, Suggestion or Complaint.");
        if (CategoryProblem(req, out var name) is { } problem) return this.Problem400(problem);
        var existing = await new FeedbackStore(db).CategoriesAsync(ct);
        if (existing.Any(c => c.Category == category && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            return this.Problem400("This sub-category is already in the list.");
        await db.ExecuteSqlAsync(AddCategorySql, new { Category = category, Name = name, req.Enabled, req.SortOrder, By = ActorId }, ct);
        return new MessageResponse("Added.");
    }

    /// <summary>POST api/staff/feedback/settings/categories/{id} — renames, reorders or switches a sub-category (tickets keep it).</summary>
    [HttpPost("settings/categories/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveCategory(int id, CategoryRequest req, CancellationToken ct)
    {
        var existing = await new FeedbackStore(db).CategoriesAsync(ct);
        if (existing.FirstOrDefault(c => c.Id == id) is not { } row) return NotFound();
        if (CategoryProblem(req, out var name) is { } problem) return this.Problem400(problem);
        if (existing.Any(c => c.Id != id && c.Category == row.Category && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            return this.Problem400("This sub-category is already in the list.");
        await db.ExecuteSqlAsync(UpdateCategorySql, new { Id = id, Name = name, req.Enabled, req.SortOrder, By = ActorId }, ct);
        return new MessageResponse("Saved.");
    }

    private static string? CategoryProblem(CategoryRequest req, out string name)
    {
        name = "";
        if (FeedbackRules.HasEmoji(req.Name)) return FeedbackRules.EmojiMessage;
        if (FeedbackRules.Text(req.Name, FeedbackRules.MaxCategoryName) is not { } n) return $"Please enter the name (up to {FeedbackRules.MaxCategoryName} characters).";
        if (req.SortOrder is < 0 or > 999) return "The order is a number from 0 to 999.";
        name = n;
        return null;
    }

    public sealed record LinkDaysRequest(int Days);

    /// <summary>POST api/staff/feedback/settings/link-days — how long a request mail's link works (1 to 90 days).</summary>
    [HttpPost("settings/link-days")]
    public async Task<ActionResult<MessageResponse>> SaveLinkDays(LinkDaysRequest req, CancellationToken ct)
    {
        if (req.Days is < 1 or > FeedbackLinks.MaxDays) return this.Problem400($"Please enter from 1 to {FeedbackLinks.MaxDays} days.");
        await settings.SetAsync(FeedbackLinks.DaysSetting, req.Days.ToString(CultureInfo.InvariantCulture), ActorId, ct);
        return new MessageResponse("Saved.");
    }
}
