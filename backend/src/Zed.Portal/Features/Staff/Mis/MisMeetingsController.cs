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
[StaffRoles(UserRole.Admin, UserRole.SuperAdmin, UserRole.MasterAdmin)]
// 2026-12-06: read on the Consultancy portal too (its Master Admin's MIS dashboard, from the main database); the changes stay on main (CanEdit).
// 2026-12-06 (Surveillance audit): and on the Surveillance portal.
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class MisMeetingsController(ISqlExecutor db, MisData data, ILogger<MisMeetingsController> log) : StaffApiController
{
    public sealed record OwnerOption(int OwnerId, string Name, string? Designation, bool IsActive);

    public sealed record MeetingsResponse(IReadOnlyList<MisMeetings.MeetingView> Meetings, IReadOnlyList<OwnerOption> Owners, bool CanEdit, DateTime Today);

    private ObjectResult Refused()
    {
        log.LogInformation("MIS meetings refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private bool CanRead => MisAccess.CanView(CurrentUser) || MisAccess.CanEdit(CurrentUser);

    /// <summary>GET api/staff/mis-meetings: every meeting with its items, and the owners (for the filters and the forms).</summary>
    [HttpGet]
    public async Task<ActionResult<MeetingsResponse>> Get(CancellationToken ct)
    {
        if (!CanRead) return Refused();
        var today = DateTime.Today;
        var mis = data.RequireMain();
        var defs = await MisStore.DefinitionsAsync(mis, ct);
        var all = await MisMeetings.ReadAsync(mis, log, ct);
        return new MeetingsResponse(MisMeetings.Views(all, defs.Owners, today),
            defs.Owners.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Select(o => new OwnerOption(o.OwnerId, o.Name, o.Designation, o.IsActive)).ToList(),
            MisAccess.CanEdit(CurrentUser), today);
    }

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
        var (v, problem) = MisMeetings.Validate(req, defs.Owners, []);
        if (problem is not null) return this.Problem400(problem);
        var sort = v!.SortOrder > 0 ? v.SortOrder : (all.Actions.Where(a => a.MeetingId == meetingId).Select(a => a.SortOrder).DefaultIfEmpty(0).Max() + 1);
        var id = (await db.QuerySqlAsync<MisTargetsController.IdRow>(MisMeetings.SaveActionSql(null, v.OwnerIds), new
        {
            MeetingId = meetingId, SortOrder = sort, v.Agenda, ActionText = v.Action, v.Deadline, v.Atr, v.Status, By = ActorId, ByName = MisMeetings.Cut(ActorName, 150),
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
        var (v, problem) = MisMeetings.Validate(req, defs.Owners, all.Owners.Where(o => o.ActionId == id).Select(o => o.OwnerId).ToList());
        if (problem is not null) return this.Problem400(problem);
        await db.QuerySqlAsync<MisTargetsController.IdRow>(MisMeetings.SaveActionSql(id, v!.OwnerIds), new
        {
            ActionId = id, SortOrder = v.SortOrder > 0 ? v.SortOrder : current.SortOrder, v.Agenda, ActionText = v.Action, v.Deadline, v.Atr, v.Status,
            By = ActorId, ByName = MisMeetings.Cut(ActorName, 150),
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
