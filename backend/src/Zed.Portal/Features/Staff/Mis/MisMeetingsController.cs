using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (MoM / ATR, migration 0141): the MoM / ATR tab of the MIS dashboard. Everyone who may open the dashboard (or edit its
/// targets) reads the review meetings and their action items; the Admin and anyone with "Edit targets" add, change and remove them,
/// the ATR and status included. The owners write their own items' ATR on My Targets (<see cref="MisMyController"/>) or through the
/// monthly e-mail link (<see cref="MisLinkController"/>). See <see cref="MisMeetings"/>.
/// </summary>
[Route(MisAccess.MeetingsApi)]
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin, UserRole.Ministry, UserRole.StateCoordinator)]
// 2026-12-06: read on the Consultancy portal too (its Master Admin's MIS dashboard, from the main database); the changes stay on main (CanEdit).
// 2026-12-06 (Surveillance audit): and on the Surveillance portal.
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class MisMeetingsController(ISqlExecutor db, MisData data, ILogger<MisMeetingsController> log) : StaffApiController
{
    public sealed record OwnerOption(int OwnerId, string Name, string? Designation, bool IsActive);

    /// <summary>2026-12-09: an indicator an action item can be linked to.</summary>
    public sealed record IndicatorOption(int IndicatorId, string Name, string GoalName, bool IsActive);

    /// <param name="Figures">The latest figure of each indicator an item is linked to (the current financial year to date).</param>
    public sealed record MeetingsResponse(IReadOnlyList<MisMeetings.MeetingView> Meetings, IReadOnlyList<OwnerOption> Owners, bool CanEdit, DateTime Today,
        IReadOnlyList<IndicatorOption>? Indicators = null, IReadOnlyList<MisMeetings.IndicatorFigure>? Figures = null);

    private ObjectResult Refused()
    {
        log.LogInformation("MIS meetings refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private bool CanRead => MisAccess.CanView(CurrentUser) || MisAccess.CanEdit(CurrentUser);

    /// <summary>GET api/staff/mis-meetings: every meeting with its items, and the owners (for the filters and the forms).</summary>
    [HttpGet]
    [Users.OwnAgenciesFirst]
    public async Task<ActionResult<MeetingsResponse>> Get(CancellationToken ct)
    {
        if (!CanRead) return Refused();
        var today = DateTime.Today;
        var mis = data.RequireMain();
        var defs = await MisStore.DefinitionsAsync(mis, ct);
        var all = await MisMeetings.ReadAsync(mis, log, ct);
        var goals = defs.Goals.ToDictionary(g => g.GoalId);
        var linked = all.Actions.Where(a => a.IndicatorId is not null).Select(a => a.IndicatorId!.Value).ToHashSet();
        var indicators = defs.Indicators.Where(i => (i.IsActive && goals.TryGetValue(i.GoalId, out var g) && g.IsActive) || linked.Contains(i.IndicatorId))
            .OrderBy(i => goals.TryGetValue(i.GoalId, out var g) ? g.SortOrder : int.MaxValue).ThenBy(i => i.SortOrder).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Select(i => new IndicatorOption(i.IndicatorId, i.Name, goals.TryGetValue(i.GoalId, out var g) ? g.Name : "", i.IsActive)).ToList();
        return new MeetingsResponse(MisMeetings.Views(all, defs.Owners, today),
            defs.Owners.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Select(o => new OwnerOption(o.OwnerId, o.Name, o.Designation, o.IsActive)).ToList(),
            MisAccess.CanEdit(CurrentUser), today, indicators, linked.Count == 0 ? [] : await FiguresAsync(defs, linked, today, ct));
    }

    /// <summary>The current financial year's figures (to date) of the linked indicators, for the user's states.</summary>
    private async Task<IReadOnlyList<MisMeetings.IndicatorFigure>> FiguresAsync(MisStore.Definitions defs, IReadOnlySet<int> linked, DateTime today, CancellationToken ct)
    {
        var period = new MisPeriod(MisPeriod.Year, MisPeriod.FyOf(today), 0);
        var mis = data.RequireMain();
        var scope = await MisAccess.ScopeAsync(HttpContext, db, CurrentUser, log, ct);
        // 2026-12-25: a Master Admin's own figures, as its dashboard.
        var reach = await MisReach.ForAsync(HttpContext, CurrentUser, ct);
        var seen = reach?.Of(defs) ?? defs;
        var mine = defs with { Indicators = seen.Indicators.Where(i => linked.Contains(i.IndicatorId)).Select(Active).ToList() };
        var rows = await MisStore.TargetsAsync(mis, [period.FyStart], ct);
        var targets = new MisTargetBook(reach?.Targets(rows, mine) ?? rows, mine.Indicators);
        var figures = await data.FiguresAsync(mine.Indicators, period.Months, today, false, reach, ct);
        var goals = mine with { Goals = defs.Goals.Select(g => new MisStore.GoalRow { GoalId = g.GoalId, Code = g.Code, Name = g.Name, SortOrder = g.SortOrder, IsActive = true }).ToList() };
        return MisScorecard.Build(goals, targets, figures, period, scope, today)
            .Select(r => new MisMeetings.IndicatorFigure(r.IndicatorId, r.Name, r.Unit, r.Direction, period.Label, r.Target, r.Achieved, r.Percent, r.Rag, r.Unavailable))
            .ToList();
    }

    /// <summary>An indicator as active (a linked one switched off later still shows its figure).</summary>
    private static MisStore.IndicatorRow Active(MisStore.IndicatorRow i) => new()
    {
        IndicatorId = i.IndicatorId, GoalId = i.GoalId, Code = i.Code, Name = i.Name, Kind = i.Kind, Measure = i.Measure, Unit = i.Unit, TargetScope = i.TargetScope,
        OwnerId = i.OwnerId, GreenAt = i.GreenAt, AmberAt = i.AmberAt, SortOrder = i.SortOrder, IsActive = true, Direction = i.Direction,
    };

    // ------------------------------------------------------------------ meetings

    [HttpPost]
    public Task<ActionResult<MisTargetsController.IdResponse>> AddMeeting(MisMeetings.MeetingRequest req, CancellationToken ct) => SaveMeetingAsync(null, req, ct);

    [HttpPut("{id:int}")]
    public Task<ActionResult<MisTargetsController.IdResponse>> UpdateMeeting(int id, MisMeetings.MeetingRequest req, CancellationToken ct) => SaveMeetingAsync(id, req, ct);

    private async Task<ActionResult<MisTargetsController.IdResponse>> SaveMeetingAsync(int? id, MisMeetings.MeetingRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var (v, problem) = MisMeetings.Validate(req, DateTime.Today);
        if (problem is not null) return this.Problem400(problem);
        if (id is { } mid && (await MisMeetings.ReadAsync(db, log, ct)).Meetings.All(m => m.MeetingId != mid)) return NotFound();
        var p = new { MeetingId = id ?? 0, v!.MeetingDate, v.Title, v.Attendees, v.Notes, By = ActorId };
        if (id is null)
        {
            var newId = (await db.QuerySqlAsync<MisTargetsController.IdRow>(MisMeetings.InsertMeetingSql, p, ct)).First().Id;
            log.LogInformation("MIS meeting {Id} of {Date:yyyy-MM-dd} added by {By}", newId, v.MeetingDate, ActorId);
            return new MisTargetsController.IdResponse(newId, "Meeting added.");
        }
        await db.ExecuteSqlAsync(MisMeetings.UpdateMeetingSql, p, ct);
        log.LogInformation("MIS meeting {Id} saved by {By}", id, ActorId);
        return new MisTargetsController.IdResponse(id.Value, "Meeting saved.");
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteMeeting(int id, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if ((await MisMeetings.ReadAsync(db, log, ct)).Meetings.All(m => m.MeetingId != id)) return NotFound();
        await db.ExecuteSqlAsync(MisMeetings.DeleteMeetingSql, new { MeetingId = id }, ct);
        log.LogInformation("MIS meeting {Id} removed with its action items by {By}", id, ActorId);
        return new MessageResponse("Meeting removed with its action items.");
    }

    // ------------------------------------------------------------------ action items

    [HttpPost("{meetingId:int}/actions")]
    public async Task<ActionResult<MisTargetsController.IdResponse>> AddAction(int meetingId, MisMeetings.ActionRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var all = await MisMeetings.ReadAsync(db, log, ct);
        if (all.Meetings.All(m => m.MeetingId != meetingId)) return NotFound();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var (v, problem) = MisMeetings.Validate(req, defs.Owners, [], defs.Indicators);
        if (problem is not null) return this.Problem400(problem);
        var sort = v!.SortOrder > 0 ? v.SortOrder : (all.Actions.Where(a => a.MeetingId == meetingId).Select(a => a.SortOrder).DefaultIfEmpty(0).Max() + 1);
        var id = (await db.QuerySqlAsync<MisTargetsController.IdRow>(MisMeetings.SaveActionSql(null, v.OwnerIds), new
        {
            MeetingId = meetingId, SortOrder = sort, v.Agenda, ActionText = v.Action, v.Deadline, v.Atr, v.Status, By = ActorId, ByName = MisMeetings.Cut(ActorName, 150),
            v.IndicatorId,
        }, ct)).First().Id;
        log.LogInformation("MIS action {Id} added to meeting {Meeting} by {By} ({Owners} owner(s))", id, meetingId, ActorId, v.OwnerIds.Count);
        return new MisTargetsController.IdResponse(id, "Action item added.");
    }

    [HttpPut("actions/{id:int}")]
    public async Task<ActionResult<MisTargetsController.IdResponse>> UpdateAction(int id, MisMeetings.ActionRequest req, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        var all = await MisMeetings.ReadAsync(db, log, ct);
        var current = all.Actions.FirstOrDefault(a => a.ActionId == id);
        if (current is null) return NotFound();
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var (v, problem) = MisMeetings.Validate(req, defs.Owners, all.Owners.Where(o => o.ActionId == id).Select(o => o.OwnerId).ToList(), defs.Indicators,
            current.IndicatorId);
        if (problem is not null) return this.Problem400(problem);
        await db.QuerySqlAsync<MisTargetsController.IdRow>(MisMeetings.SaveActionSql(id, v!.OwnerIds), new
        {
            ActionId = id, SortOrder = v.SortOrder > 0 ? v.SortOrder : current.SortOrder, v.Agenda, ActionText = v.Action, v.Deadline, v.Atr, v.Status,
            By = ActorId, ByName = MisMeetings.Cut(ActorName, 150), v.IndicatorId,
        }, ct);
        log.LogInformation("MIS action {Id} saved by {By} (status {Status})", id, ActorId, v.Status);
        return new MisTargetsController.IdResponse(id, "Action item saved.");
    }

    [HttpDelete("actions/{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteAction(int id, CancellationToken ct)
    {
        if (!MisAccess.CanEdit(CurrentUser)) return Refused();
        if ((await MisMeetings.ReadAsync(db, log, ct)).Actions.All(a => a.ActionId != id)) return NotFound();
        await db.ExecuteSqlAsync(MisMeetings.DeleteActionSql, new { ActionId = id }, ct);
        log.LogInformation("MIS action {Id} removed by {By}", id, ActorId);
        return new MessageResponse("Action item removed.");
    }
}
