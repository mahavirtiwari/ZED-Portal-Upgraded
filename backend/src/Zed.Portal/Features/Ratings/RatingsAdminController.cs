using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Ratings;

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): Admin -> Ratings on the main portal (the Admin of all three portals works from main):
/// the leaderboard per type (state and month filters; the page exports it to Excel), the weights of the sources and measures, the
/// use of the ratings in the four allotments, "Recalculate this month" and the comments about an entity (never which unit wrote it).
/// 2026-12-09: no complaints (no tickets); the leaderboard and the comments are open to the "Ratings" view tick
/// (<see cref="Feedback.FeedbackViewAccess"/>); the weights, the allotment and the recalculation stay the Admin's.
/// </summary>
[Route("api/staff/ratings/admin")]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
public sealed class RatingsAdminController(ISqlExecutor db, IPortalSettings portalSettings, RatingEngine engine, ILogger<RatingsAdminController> log)
    : StaffApiController
{
    private static DateTime ThisMonth => RatingMath.MonthOf(DateTime.Now);

    /// <summary>2026-12-09: the weights, the allotment and the recalculation stay the Admin's (the view tick opens the leaderboard and comments).</summary>
    private bool IsAdmin => CurrentUser.RoleId == (int)UserRole.Admin;

    // 2026-12-11: the leaderboard and the comments moved to RatingsViewController (module tabs, every portal, scoped per login).

    // ------------------------------------------------------------------ weights and measures

    public sealed record MeasureSetting(string Key, bool Enabled, int Weight);

    /// <param name="MinimumCases">2026-12-15: the cases a month needs before its score counts (0-50; 0 = always).</param>
    public sealed record WeightSetting(string Type, int Feedback, int Performance, int Supervisor, IReadOnlyList<MeasureSetting> Measures,
        int MinimumCases = RatingCatalog.DefaultMinimumCases);

    /// <summary>GET api/staff/ratings/admin/weights — every type's source weights and its measures (on/off, weight within performance).</summary>
    [HttpGet("weights")]
    public async Task<ActionResult<IReadOnlyList<WeightSetting>>> Weights(CancellationToken ct)
    {
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
        var s = await RatingStore.SettingsAsync(db, ct);
        return RatingCatalog.Types.Select(t =>
        {
            var w = s.SourcesOf(t);
            return new WeightSetting(t, w.Feedback, w.Performance, w.Supervisor,
                RatingCatalog.MeasuresOf(t).Select(k => { var (enabled, weight) = s.MeasureOf(t, k); return new MeasureSetting(k, enabled, weight); }).ToList(),
                s.MinimumOf(t));
        }).ToList();
    }

    /// <summary>PUT api/staff/ratings/admin/weights — one type's weights; the current month is re-combined with them at once.</summary>
    [HttpPut("weights")]
    public async Task<IActionResult> SaveWeights([FromBody] WeightSetting req, CancellationToken ct)
    {
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
        if (!RatingCatalog.IsType(req.Type)) return this.Problem400("Unknown type.");
        int[] sources = [req.Feedback, req.Performance, req.Supervisor];
        if (sources.Any(v => v is < 0 or > 100)) return this.Problem400("Each weight must be between 0 and 100.");
        if (sources.Sum() == 0) return this.Problem400("At least one source must have a weight above 0.");
        var allowed = RatingCatalog.MeasuresOf(req.Type);
        var measures = req.Measures ?? [];
        if (measures.Any(m => !allowed.Contains(m.Key) || m.Weight is < 0 or > 100))
            return this.Problem400("Each measure weight must be between 0 and 100.");
        if (measures.Select(m => m.Key).Distinct().Count() != measures.Count) return this.Problem400("A measure is listed twice.");
        if (req.MinimumCases is < 0 or > RatingCatalog.MaxMinimumCases)
            return this.Problem400($"The minimum cases must be between 0 and {RatingCatalog.MaxMinimumCases}.");

        await db.ExecuteSqlAsync(RatingStore.SaveWeightSql,
            new { Type = req.Type, Feedback = req.Feedback, Performance = req.Performance, Supervisor = req.Supervisor, req.MinimumCases, UserId = ActorId }, ct);
        foreach (var m in measures)
            await db.ExecuteSqlAsync(RatingStore.SaveMeasureSql, new { Type = req.Type, Measure = m.Key, m.Enabled, m.Weight, UserId = ActorId }, ct);
        var count = await RatingEngine.RecombineMonthAsync(db, ThisMonth, ct);
        log.LogInformation("Ratings: {By} saved the weights of {Type}; {Count} rows of this month re-combined", ActorId, req.Type, count);
        return NoContent();
    }

    // ------------------------------------------------------------------ rules (2026-12-15)

    public sealed record RulesSetting(int NcReviewDays);

    /// <summary>GET api/staff/ratings/admin/rules — the days an assessor has to review a unit's NC reply (the "NC replies reviewed on time" measure).</summary>
    [HttpGet("rules")]
    public async Task<ActionResult<RulesSetting>> Rules(CancellationToken ct)
    {
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
        return new RulesSetting(RatingStore.ParseDays(await portalSettings.GetAsync(RatingCatalog.NcReviewDaysKey, ct)));
    }

    /// <summary>PUT api/staff/ratings/admin/rules — saves the NC review days (1-60); the measure uses them from the next recalculation.</summary>
    [HttpPut("rules")]
    public async Task<IActionResult> SaveRules([FromBody] RulesSetting req, CancellationToken ct)
    {
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
        if (req.NcReviewDays is < 1 or > 60) return this.Problem400("The days to review an NC reply must be between 1 and 60.");
        await portalSettings.SetAsync(RatingCatalog.NcReviewDaysKey, req.NcReviewDays.ToString(System.Globalization.CultureInfo.InvariantCulture), ActorId, ct);
        log.LogInformation("Ratings: {By} set the NC review days to {Days}", ActorId, req.NcReviewDays);
        return NoContent();
    }

    // ------------------------------------------------------------------ allotment use

    public sealed record AllotSetting(string Kind, string Mode, decimal Threshold);

    /// <summary>GET api/staff/ratings/admin/allotment — the four allotments' use of the ratings (off by default).</summary>
    [HttpGet("allotment")]
    public async Task<ActionResult<IReadOnlyList<AllotSetting>>> Allotment(CancellationToken ct)
    {
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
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
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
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
        if (!IsAdmin) return Feedback.FeedbackViewAccess.Refused();
        var month = ThisMonth;
        var count = await engine.ComputeAsync(month, ct);
        log.LogInformation("Ratings: {By} recalculated {Month:yyyy-MM} ({Count} entities)", ActorId, month, count);
        return new RecalculateResponse(RatingMath.MonthKey(month), count);
    }
}
