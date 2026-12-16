using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives.Agencies;

namespace Zed.Portal.Features.Ratings;

/// <summary>The months of an entity's card: the chosen month (2026-12-15: or range of months) in full and the 12 months up to its end.</summary>
/// <param name="Month">The (last) month shown.</param>
/// <param name="FromMonth">2026-12-15: the first month of the range (= Month for one month).</param>
/// <param name="MinimumCases">2026-12-15: the cases a month needs before its score counts.</param>
public sealed record RatingCard(RatingCard.EntityView Entity, string Month, RatingCard.MonthView? Current, IReadOnlyList<RatingCard.TrendPoint> Trend,
    SourceWeights Weights, string? FromMonth = null, int MinimumCases = 0)
{
    public sealed record EntityView(string Type, string System, string Id, string Name);

    /// <param name="CaseCount">2026-12-15: the cases the figure is based on (null: a month stored before it was counted).</param>
    public sealed record MonthView(string Month, decimal? Overall, bool Frozen, decimal? Feedback, int FeedbackCount, decimal? Performance, decimal? Supervisor,
        IReadOnlyList<MeasureResult> Measures, DateTime ComputedOn, int? CaseCount = null);

    public sealed record TrendPoint(string Month, decimal? Overall, bool Frozen);

    public static RatingCard From(RatedEntity e, DateTime month, IReadOnlyList<RatingScoreRow> rows, SourceWeights weights) =>
        From(e, month, month, rows, weights, 0);

    public static RatingCard From(RatedEntity e, DateTime first, DateTime last, IReadOnlyList<RatingScoreRow> rows, SourceWeights weights, int minimumCases)
    {
        var current = RatingStore.Combine(rows.Where(r => r.RatingMonth >= first && r.RatingMonth <= last).OrderBy(r => r.RatingMonth).ToList());
        var trend = Enumerable.Range(0, 12).Select(i => last.AddMonths(i - 11))
            .Select(m => rows.FirstOrDefault(r => r.RatingMonth == m) is { } r ? new TrendPoint(RatingMath.MonthKey(m), r.Overall, r.Frozen) : new TrendPoint(RatingMath.MonthKey(m), null, false))
            .ToList();
        return new RatingCard(new EntityView(e.Type, e.System, e.Id, current?.EntityName ?? e.Name), RatingMath.MonthKey(last),
            current is null ? null : View(current) with { Month = RatingMath.MonthKey(last) }, trend, weights, RatingMath.MonthKey(first), minimumCases);
    }

    public static MonthView View(RatingScoreRow r) => new(RatingMath.MonthKey(r.RatingMonth), r.Overall, r.Frozen, r.FeedbackScore, r.FeedbackCount,
        r.PerformanceScore, r.SupervisorScore, RatingStore.ParseMeasures(r.Measures), r.ComputedOn, r.CaseCount);
}

/// <summary>
/// 2026-12-03 (Ratings, migration 0130): the rating card of the login ("My rating": agencies and organisations, assessors and
/// consultants, verification officers, operation admins) and "Rate my team" (the Admin: agencies, organisations, incentive agencies
/// and operation admins; an agency: its assessors or verification officers; an organisation: its consultants), on the three portals.
/// The scores are main's tables (three-part names). Feedback stays anonymous: averages and counts only, never a comment here.
/// </summary>
[Route("api/staff/ratings")]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class RatingsController(ISqlExecutor db, PortalHost host, IServiceProvider services, ILogger<RatingsController> log) : StaffApiController
{
    public const int MaxComment = 500;

    /// <summary>The team of an agency or organisation: its active assessors / consultants (Users.CreatedBy).</summary>
    public const string TeamSql = """
        SELECT LTRIM(RTRIM(u.UserId)) AS UserId, u.UserName, u.RoleId, LTRIM(RTRIM(u.CreatedBy)) AS CreatedBy, CAST(NULL AS varchar(30)) AS AgencyKind, st.StateName
        FROM dbo.Users u
        OUTER APPLY (SELECT TOP (1) s.StateName FROM dbo.States s WHERE s.StateCode = u.StateCode) st
        WHERE u.RoleId = 3 AND u.IsActive = 1 AND LTRIM(RTRIM(u.CreatedBy)) = @UserId AND NULLIF(LTRIM(u.UserId), '') IS NOT NULL
        ORDER BY u.UserName;
        """;

    /// <summary>Main: whether an assessor login belongs to an incentive agency (a verification officer).</summary>
    public const string OfficerSql = """
        SELECT TOP (1) a.AgencyKind FROM dbo.Users u JOIN dbo.Users a ON a.UserId = u.CreatedBy AND a.RoleId = 2
        WHERE u.UserId = @UserId AND u.RoleId = 3;
        """;

    public sealed record KindRow(string? AgencyKind);

    private string System => RatingCatalog.SystemOf(host.System);

    private static DateTime ThisMonth => RatingMath.MonthOf(DateTime.Now);

    /// <summary>The rated entity of the login; null for a login that is not rated.</summary>
    internal async Task<RatedEntity?> MeAsync(CancellationToken ct)
    {
        var user = CurrentUser;
        switch (user.RoleId)
        {
            case (int)UserRole.Agency:
            {
                var type = host.System switch
                {
                    PortalSystem.Consultancy => RatingCatalog.ConsultantOrganisation,
                    PortalSystem.Main when user.HasSubRole(IncentiveAgencies.DesktopSubRole) || user.HasSubRole(IncentiveAgencies.OnsiteSubRole) => RatingCatalog.IncentiveAgency,
                    _ => RatingCatalog.AssessmentAgency,
                };
                return new RatedEntity(type, System, user.UserId.Trim(), user.UserName, null, null);
            }
            case (int)UserRole.DesktopAssessor:
            {
                var type = host.System switch
                {
                    PortalSystem.Consultancy => RatingCatalog.Consultant,
                    PortalSystem.Surveillance => RatingCatalog.Assessor,
                    _ => await IsOfficerAsync(user.UserId, ct) ? RatingCatalog.VerificationOfficer : RatingCatalog.Assessor,
                };
                return new RatedEntity(type, System, user.UserId.Trim(), user.UserName, null, null);
            }
            case (int)UserRole.MasterAdmin when user.IsSubUser:
                return new RatedEntity(RatingCatalog.OperationAdmin, System, user.ActingUserId!.Trim(), user.ActingUserName ?? user.ActingUserId!, null, null);
            default:
                return null;
        }
    }

    private async Task<bool> IsOfficerAsync(string userId, CancellationToken ct)
    {
        try
        {
            var kind = (await db.QuerySqlAsync<KindRow>(OfficerSql, new { UserId = userId.Trim() }, ct)).FirstOrDefault()?.AgencyKind;
            return kind?.Trim().StartsWith("Scheme", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Ratings: the agency kind of {UserId} not read", userId);
            return false;
        }
    }

    /// <summary>The login's team (the entities it rates); empty for a login that rates no one.</summary>
    internal async Task<IReadOnlyList<RatedEntity>> TeamAsync(CancellationToken ct)
    {
        var user = CurrentUser;
        if (user.RoleId == (int)UserRole.Admin && host.System == PortalSystem.Main)
            return (await services.GetRequiredService<RatingEngine>().EntitiesAsync(ct)).Where(e => RatingCatalog.AdminRates(e.Type))
                .OrderBy(e => RatingCatalog.Types.ToList().IndexOf(e.Type)).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (user.RoleId != (int)UserRole.Agency || user.IsSubUser) return [];
        var type = host.System switch
        {
            PortalSystem.Consultancy => RatingCatalog.Consultant,
            PortalSystem.Main when user.HasSubRole(IncentiveAgencies.DesktopSubRole) || user.HasSubRole(IncentiveAgencies.OnsiteSubRole) => RatingCatalog.VerificationOfficer,
            _ => RatingCatalog.Assessor,
        };
        var rows = await db.QuerySqlAsync<RatingEngine.UserRow>(TeamSql, new { UserId = user.UserId.Trim() }, ct);
        return rows.Select(r => new RatedEntity(type, System, r.UserId.Trim(), string.IsNullOrWhiteSpace(r.UserName) ? r.UserId.Trim() : r.UserName.Trim(),
            user.UserId.Trim(), r.StateName?.Trim())).ToList();
    }

    private async Task<RatingCard> CardAsync(RatedEntity e, DateTime first, DateTime last, CancellationToken ct)
    {
        var start = first < last.AddMonths(-11) ? first : last.AddMonths(-11);
        var rows = await db.QuerySqlAsync<RatingScoreRow>(RatingStore.EntitySql, new { Type = e.Type, System = e.System, EntityId = e.Id, From = start }, ct);
        var settings = await RatingStore.SettingsAsync(db, ct);
        return RatingCard.From(e, first, last, rows.Where(r => r.RatingMonth <= last).ToList(), settings.SourcesOf(e.Type), settings.MinimumOf(e.Type));
    }

    private const string RangeProblem = "Please choose a range of at most 12 months, the first month before the last.";

    public sealed record MeResponse(bool Rated, RatingCard? Card);

    /// <summary>GET api/staff/ratings/me?month=yyyy-MM — the login's own card (the current month when none is given).</summary>
    [HttpGet("me")]
    public async Task<ActionResult<MeResponse>> Me([FromQuery] string? month, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        if (!RatingMath.TryRange(month, from, to, ThisMonth, out var first, out var last)) return this.Problem400(RangeProblem);
        if (await MeAsync(ct) is not { } me) return new MeResponse(false, null);
        return new MeResponse(true, await CardAsync(me, first, last, ct));
    }

    /// <summary>A member of the team with its current month: the overall so far and the stars the login gave.</summary>
    /// <param name="CaseCount">2026-12-15: the cases this month's score is based on so far.</param>
    /// <param name="FeedbackCount">2026-12-15: the units' answers this month.</param>
    /// <param name="Measures">2026-12-15: this month's measures (the page's signals: TAT, NC reviews, send-backs, punches).</param>
    public sealed record TeamMember(string Type, string System, string Id, string Name, string? StateName, decimal? Overall, bool Frozen, int? Stars,
        string? Comment, DateTime? RatedOn, string? RatedByName, int? CaseCount = null, int FeedbackCount = 0, IReadOnlyList<MeasureResult>? Measures = null);

    /// <param name="MinimumCases">2026-12-15: per type, the cases a month needs before its score counts.</param>
    public sealed record TeamResponse(string Month, IReadOnlyList<TeamMember> Members, IReadOnlyDictionary<string, int>? MinimumCases = null);

    /// <summary>GET api/staff/ratings/team — "Rate my team" for the current month.</summary>
    [HttpGet("team")]
    public async Task<ActionResult<TeamResponse>> Team(CancellationToken ct)
    {
        var team = await TeamAsync(ct);
        var month = ThisMonth;
        if (team.Count == 0) return new TeamResponse(RatingMath.MonthKey(month), []);
        var settings = await RatingStore.SettingsAsync(db, ct);
        var types = team.Select(e => e.Type).Distinct().ToArray();
        var scores = (await db.QuerySqlAsync<RatingScoreRow>(RatingStore.TeamMonthSql, new { Month = month, Types = types }, ct))
            .ToDictionary(r => Key(r.EntityType, r.EntitySystem, r.EntityId), StringComparer.OrdinalIgnoreCase);
        var stars = (await db.QuerySqlAsync<RatingSupervisorRow>(RatingStore.SupervisorMonthSql, new { Month = month }, ct))
            .ToDictionary(r => Key(r.EntityType, r.EntitySystem, r.EntityId), StringComparer.OrdinalIgnoreCase);
        return new TeamResponse(RatingMath.MonthKey(month), team.Select(e =>
        {
            var k = Key(e.Type, e.System, e.Id);
            var s = scores.GetValueOrDefault(k);
            var st = stars.GetValueOrDefault(k);
            return new TeamMember(e.Type, e.System, e.Id, e.Name, e.StateName, s?.Overall, s?.Frozen ?? false, st?.Stars, st?.Comment, st?.RatedOn, st?.RatedByName,
                s?.CaseCount, s?.FeedbackCount ?? 0, s is null ? [] : RatingStore.ParseMeasures(s.Measures).Where(m => m.Enabled).ToList());
        }).ToList(), types.ToDictionary(t => t, settings.MinimumOf));
    }

    private static string Key(string type, string system, string id) => $"{type}|{system}|{id.Trim()}";

    public sealed record RateRequest(string? Type, string? System, string? Id, int Stars, string? Comment);

    /// <summary>POST api/staff/ratings/team — the login's stars (1-5) and comment for a member of its team, this month.</summary>
    [HttpPost("team")]
    public async Task<IActionResult> Rate([FromBody] RateRequest req, CancellationToken ct)
    {
        if (req.Stars is < 1 or > 5) return this.Problem400("Please choose 1 to 5 stars.");
        var comment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim();
        if (comment is { Length: > MaxComment })
            return this.Problem400("The comment can have at most 500 characters.");
        if (Zed.Core.Feedback.FeedbackRules.HasEmoji(comment)) return this.Problem400(Zed.Core.Feedback.FeedbackRules.EmojiMessage);
        var team = await TeamAsync(ct);
        var member = team.FirstOrDefault(e => e.Type == req.Type && e.System == req.System && string.Equals(e.Id, req.Id?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (member is null) return this.Problem400("This person is not in your team.");
        await RatingEngine.SaveSupervisorAsync(db, member, ThisMonth, req.Stars, comment, ActorId, ActorName, ct);
        log.LogInformation("Ratings: {By} gave {Type} {Id} ({System}) {Stars} stars for {Month:yyyy-MM}", ActorId, member.Type, member.Id, member.System, req.Stars, ThisMonth);
        return NoContent();
    }

    /// <summary>
    /// GET api/staff/ratings/card?type=&amp;system=&amp;id=&amp;month= — one card: the login's own, a member of its team, or any for the
    /// Admin and the "Ratings" view tick (main).
    /// </summary>
    [HttpGet("card")]
    public async Task<ActionResult<RatingCard>> Card([FromQuery] string? type, [FromQuery] string? system, [FromQuery] string? id, [FromQuery] string? month,
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct)
    {
        if (!RatingMath.TryRange(month, from, to, ThisMonth, out var first, out var last)) return this.Problem400(RangeProblem);
        if (!RatingCatalog.IsType(type) || !RatingCatalog.IsSystem(system) || string.IsNullOrWhiteSpace(id) || id.Length > 50) return NotFound();
        // 2026-12-16 (Dashboard Admin audit): a login set to hide agency and assessor names opens no one's card.
        if (DashboardScreens.HidesNames(CurrentUser, host.System)) return NotFound();
        var target = new RatedEntity(type!, system!, id.Trim(), id.Trim(), null, null);
        // 2026-12-09: and whoever has the "Ratings" view tick (Feedback/FeedbackViewAccess). 2026-12-11 (approved mock-up): within the
        // login's module and people, on every portal (RatingsViewScope).
        var allowed = await RatingsViewScope.FindAsync(HttpContext, CurrentUser, type!, system!, id, ct) is not null;
        if (!allowed && await MeAsync(ct) is { } me && me.Type == type && me.System == system && string.Equals(me.Id, target.Id, StringComparison.OrdinalIgnoreCase))
        {
            allowed = true;
            target = me;
        }
        if (!allowed && (await TeamAsync(ct)).FirstOrDefault(e => e.Type == type && e.System == system && string.Equals(e.Id, target.Id, StringComparison.OrdinalIgnoreCase)) is { } m)
        {
            allowed = true;
            target = m;
        }
        if (!allowed) return NotFound();
        return await CardAsync(target, first, last, ct);
    }
}
