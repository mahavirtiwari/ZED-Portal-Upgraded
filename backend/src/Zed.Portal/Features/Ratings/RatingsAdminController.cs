using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Ratings;

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): Admin -> Ratings on the main portal (the Admin of all three portals works from main):
/// the leaderboard per type (state and month filters; the page exports it to Excel), the weights of the sources and measures, the
/// use of the ratings in the four allotments, "Recalculate this month", the comments about an entity (only the Admin sees comment
/// text; never which unit wrote it) and the entity a complaint is about (dbo.FeedbackTickets.About*).
/// </summary>
[Route("api/staff/ratings/admin")]
[StaffRoles(UserRole.Admin)]
public sealed class RatingsAdminController(ISqlExecutor db, IPortalSettings portalSettings, RatingEngine engine, ILogger<RatingsAdminController> log)
    : StaffApiController
{
    private static DateTime ThisMonth => RatingMath.MonthOf(DateTime.Now);

    // ------------------------------------------------------------------ leaderboard

    public sealed record LeaderRow(int Rank, string Type, string System, string Id, string Name, string? StateName, decimal? Overall, decimal? Feedback,
        int FeedbackCount, decimal? Performance, decimal? Supervisor, bool Frozen, IReadOnlyList<MeasureResult> Measures);

    public sealed record LeaderboardResponse(string Type, string Month, bool Frozen, IReadOnlyList<string> States, IReadOnlyList<LeaderRow> Rows);

    /// <summary>GET api/staff/ratings/admin/leaderboard?type=&amp;month=yyyy-MM&amp;state= — the type's month, best first ("not enough data" last).</summary>
    [HttpGet("leaderboard")]
    public async Task<ActionResult<LeaderboardResponse>> Leaderboard([FromQuery] string? type, [FromQuery] string? month, [FromQuery] string? state,
        CancellationToken ct)
    {
        type = RatingCatalog.IsType(type) ? type! : RatingCatalog.AssessmentAgency;
        var m = RatingMath.ParseMonth(month) ?? ThisMonth;
        var rows = (await db.QuerySqlAsync<RatingScoreRow>(RatingStore.TeamMonthSql, new { Month = m, Types = new[] { type } }, ct)).ToList();
        var states = rows.Select(r => r.StateName?.Trim()).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!string.IsNullOrWhiteSpace(state))
            rows = rows.Where(r => string.Equals(r.StateName?.Trim(), state.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var ordered = rows.OrderBy(r => r.Overall is null).ThenByDescending(r => r.Overall).ThenByDescending(r => r.FeedbackCount)
            .ThenBy(r => r.EntityName ?? r.EntityId, StringComparer.OrdinalIgnoreCase).ToList();
        var result = new List<LeaderRow>();
        int rank = 0, position = 0;
        decimal? previous = null;
        foreach (var r in ordered)
        {
            position++;
            if (r.Overall is not null && r.Overall != previous) rank = position;
            previous = r.Overall;
            result.Add(new LeaderRow(r.Overall is null ? 0 : rank, r.EntityType, r.EntitySystem, r.EntityId.Trim(), r.EntityName ?? r.EntityId.Trim(), r.StateName,
                r.Overall, r.FeedbackScore, r.FeedbackCount, r.PerformanceScore, r.SupervisorScore, r.Frozen, RatingStore.ParseMeasures(r.Measures)));
        }
        return new LeaderboardResponse(type, RatingMath.MonthKey(m), rows.Count > 0 && rows.All(r => r.Frozen), states, result);
    }

    // ------------------------------------------------------------------ weights and measures

    public sealed record MeasureSetting(string Key, bool Enabled, int Weight);

    public sealed record WeightSetting(string Type, int Feedback, int Performance, int Supervisor, IReadOnlyList<MeasureSetting> Measures);

    /// <summary>GET api/staff/ratings/admin/weights — every type's source weights and its measures (on/off, weight within performance).</summary>
    [HttpGet("weights")]
    public async Task<ActionResult<IReadOnlyList<WeightSetting>>> Weights(CancellationToken ct)
    {
        var s = await RatingStore.SettingsAsync(db, ct);
        return RatingCatalog.Types.Select(t =>
        {
            var w = s.SourcesOf(t);
            return new WeightSetting(t, w.Feedback, w.Performance, w.Supervisor,
                RatingCatalog.MeasuresOf(t).Select(k => { var (enabled, weight) = s.MeasureOf(t, k); return new MeasureSetting(k, enabled, weight); }).ToList());
        }).ToList();
    }

    /// <summary>PUT api/staff/ratings/admin/weights — one type's weights; the current month is re-combined with them at once.</summary>
    [HttpPut("weights")]
    public async Task<IActionResult> SaveWeights([FromBody] WeightSetting req, CancellationToken ct)
    {
        if (!RatingCatalog.IsType(req.Type)) return this.Problem400("Unknown type.");
        int[] sources = [req.Feedback, req.Performance, req.Supervisor];
        if (sources.Any(v => v is < 0 or > 100)) return this.Problem400("Each weight must be between 0 and 100.");
        if (sources.Sum() == 0) return this.Problem400("At least one source must have a weight above 0.");
        var allowed = RatingCatalog.MeasuresOf(req.Type);
        var measures = req.Measures ?? [];
        if (measures.Any(m => !allowed.Contains(m.Key) || m.Weight is < 0 or > 100))
            return this.Problem400("Each measure weight must be between 0 and 100.");
        if (measures.Select(m => m.Key).Distinct().Count() != measures.Count) return this.Problem400("A measure is listed twice.");

        await db.ExecuteSqlAsync(RatingStore.SaveWeightSql,
            new { Type = req.Type, Feedback = req.Feedback, Performance = req.Performance, Supervisor = req.Supervisor, UserId = ActorId }, ct);
        foreach (var m in measures)
            await db.ExecuteSqlAsync(RatingStore.SaveMeasureSql, new { Type = req.Type, Measure = m.Key, m.Enabled, m.Weight, UserId = ActorId }, ct);
        var count = await RatingEngine.RecombineMonthAsync(db, ThisMonth, ct);
        log.LogInformation("Ratings: {By} saved the weights of {Type}; {Count} rows of this month re-combined", ActorId, req.Type, count);
        return NoContent();
    }

    // ------------------------------------------------------------------ allotment use

    public sealed record AllotSetting(string Kind, string Mode, decimal Threshold);

    /// <summary>GET api/staff/ratings/admin/allotment — the four allotments' use of the ratings (off by default).</summary>
    [HttpGet("allotment")]
    public async Task<ActionResult<IReadOnlyList<AllotSetting>>> Allotment(CancellationToken ct)
    {
        var list = new List<AllotSetting>();
        foreach (var kind in RatingCatalog.AllotKinds)
        {
            var mode = RatingAllotMode.Parse(await portalSettings.GetAsync(RatingCatalog.AllotKey(kind), ct));
            list.Add(new AllotSetting(kind, mode.Mode, mode.Threshold));
        }
        return list;
    }

    /// <summary>PUT api/staff/ratings/admin/allotment — off, skip below a rating (0.5-5) or weighted, for one allotment.</summary>
    [HttpPut("allotment")]
    public async Task<IActionResult> SaveAllotment([FromBody] AllotSetting req, CancellationToken ct)
    {
        if (!RatingCatalog.AllotKinds.Contains(req.Kind)) return this.Problem400("Unknown allotment.");
        RatingAllotMode mode;
        switch (req.Mode)
        {
            case RatingAllotMode.Off: mode = RatingAllotMode.None; break;
            case RatingAllotMode.Weighted: mode = new RatingAllotMode(RatingAllotMode.Weighted, 0); break;
            case RatingAllotMode.Skip when req.Threshold is >= 0.5m and <= 5m: mode = new RatingAllotMode(RatingAllotMode.Skip, Math.Round(req.Threshold, 2)); break;
            case RatingAllotMode.Skip: return this.Problem400("The rating to skip below must be between 0.5 and 5.");
            default: return this.Problem400("Unknown choice.");
        }
        await portalSettings.SetAsync(RatingCatalog.AllotKey(req.Kind), mode.Stored(), ActorId, ct);
        log.LogInformation("Ratings: {By} set the {Kind} allotment to {Mode}", ActorId, req.Kind, mode.Stored() ?? "off");
        return NoContent();
    }

    // ------------------------------------------------------------------ recalculate

    public sealed record RecalculateResponse(string Month, int Entities);

    /// <summary>POST api/staff/ratings/admin/recalculate — works out this month again now (provisional until the month is frozen).</summary>
    [HttpPost("recalculate")]
    public async Task<ActionResult<RecalculateResponse>> Recalculate(CancellationToken ct)
    {
        var month = ThisMonth;
        var count = await engine.ComputeAsync(month, ct);
        log.LogInformation("Ratings: {By} recalculated {Month:yyyy-MM} ({Count} entities)", ActorId, month, count);
        return new RecalculateResponse(RatingMath.MonthKey(month), count);
    }

    // ------------------------------------------------------------------ comments (the Admin only)

    public sealed record FeedbackComment(int Stars, string Comment, DateTime AnsweredOn);

    public sealed record SupervisorComment(string Month, int Stars, string? Comment, string? RatedByName, DateTime RatedOn);

    public sealed record CommentsResponse(IReadOnlyList<FeedbackComment> Feedback, IReadOnlyList<SupervisorComment> Supervisor);

    /// <summary>GET api/staff/ratings/admin/comments?type=&amp;system=&amp;id= — the last 12 months' comments about an entity (no unit named).</summary>
    [HttpGet("comments")]
    public async Task<ActionResult<CommentsResponse>> Comments([FromQuery] string? type, [FromQuery] string? system, [FromQuery] string? id, CancellationToken ct)
    {
        if (!RatingCatalog.IsType(type) || !RatingCatalog.IsSystem(system) || string.IsNullOrWhiteSpace(id) || id.Length > 50) return NotFound();
        var from = ThisMonth.AddMonths(-11);
        var feedback = new List<FeedbackComment>();
        if (RatingCatalog.FeedbackKind(type!, system!) is { } kind)
            feedback = (await db.QuerySqlAsync<RatingStore.FeedbackCommentRow>(RatingStore.FeedbackCommentsSql,
                    new { Kind = kind, System = system, UserId = id.Trim(), From = from.AddMinutes(-RatingEngine.IstMinutes) }, ct))
                .Select(r => new FeedbackComment(r.Stars, r.Comment!.Trim(), r.AnsweredOn.AddMinutes(RatingEngine.IstMinutes))).ToList();
        var supervisor = (await db.QuerySqlAsync<RatingSupervisorRow>(RatingStore.SupervisorEntitySql, new { Type = type, System = system, EntityId = id.Trim(), From = from }, ct))
            .Select(r => new SupervisorComment(RatingMath.MonthKey(r.RatingMonth), r.Stars, r.Comment, r.RatedByName, r.RatedOn)).ToList();
        return new CommentsResponse(feedback, supervisor);
    }

    // ------------------------------------------------------------------ the entity of a complaint

    public sealed record AboutOption(string Type, string System, string Id, string Name, bool FromUnit);

    public sealed record ComplaintAbout(int TicketId, string? Type, string? System, string? Id, IReadOnlyList<AboutOption> Options);

    /// <summary>
    /// GET api/staff/ratings/admin/complaints/{ticketId} — who the complaint is about now and the choices: first those the unit's
    /// feedback was asked about, then every rated entity of this month.
    /// </summary>
    [HttpGet("complaints/{ticketId:int}")]
    public async Task<ActionResult<ComplaintAbout>> Complaint(int ticketId, CancellationToken ct)
    {
        var ticket = (await db.QuerySqlAsync<RatingStore.TicketRow>(RatingStore.TicketSql, new { Id = ticketId }, ct)).FirstOrDefault();
        if (ticket is null || ticket.Category != Zed.Core.Feedback.FeedbackRules.Complaint) return NotFound();
        var options = new List<AboutOption>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in await db.QuerySqlAsync<RatingStore.TicketSubjectRow>(RatingStore.TicketSubjectsSql, new { ZedId = ticket.ZedId.Trim() }, ct))
        {
            if (RatingCatalog.TypeOfFeedbackKind(s.SubjectKind) is not { } t || !seen.Add($"{t}|{s.SubjectSystem}|{s.UserId}")) continue;
            options.Add(new AboutOption(t, s.SubjectSystem, s.UserId, string.IsNullOrWhiteSpace(s.UserName) ? s.UserId : s.UserName.Trim(), true));
        }
        var month = (await db.QuerySqlAsync<RatingScoreRow>(RatingStore.MonthSql, new { Month = ThisMonth }, ct))
            .OrderBy(r => RatingCatalog.Types.ToList().IndexOf(r.EntityType)).ThenBy(r => r.EntityName ?? r.EntityId, StringComparer.OrdinalIgnoreCase);
        foreach (var r in month)
            if (seen.Add($"{r.EntityType}|{r.EntitySystem}|{r.EntityId.Trim()}"))
                options.Add(new AboutOption(r.EntityType, r.EntitySystem, r.EntityId.Trim(), r.EntityName ?? r.EntityId.Trim(), false));
        return new ComplaintAbout(ticket.Id, ticket.AboutKind, ticket.AboutSystem, ticket.AboutUserId?.Trim(), options);
    }

    public sealed record AboutRequest(string? Type, string? System, string? Id);

    /// <summary>PUT api/staff/ratings/admin/complaints/{ticketId} — links the complaint to an entity (all three empty: unlinks it).</summary>
    [HttpPut("complaints/{ticketId:int}")]
    public async Task<IActionResult> SetComplaint(int ticketId, [FromBody] AboutRequest req, CancellationToken ct)
    {
        var ticket = (await db.QuerySqlAsync<RatingStore.TicketRow>(RatingStore.TicketSql, new { Id = ticketId }, ct)).FirstOrDefault();
        if (ticket is null || ticket.Category != Zed.Core.Feedback.FeedbackRules.Complaint) return NotFound();
        var clear = string.IsNullOrWhiteSpace(req.Type) && string.IsNullOrWhiteSpace(req.System) && string.IsNullOrWhiteSpace(req.Id);
        if (!clear && (!RatingCatalog.IsType(req.Type) || !RatingCatalog.IsSystem(req.System) || string.IsNullOrWhiteSpace(req.Id) || req.Id.Trim().Length > 50))
            return this.Problem400("Please choose who the complaint is about.");
        await db.ExecuteSqlAsync(RatingStore.SetAboutSql, new
        {
            Id = ticketId, Kind = clear ? null : req.Type, System = clear ? null : req.System, UserId = clear ? null : req.Id!.Trim(), SetBy = clear ? null : ActorId,
        }, ct);
        log.LogInformation("Ratings: {By} linked complaint {Ticket} to {Type} {Id} ({System})", ActorId, ticketId, req.Type ?? "-", req.Id ?? "-", req.System ?? "-");
        return NoContent();
    }
}
