using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-03 (approved MIS module): "My Targets", the page of an owner of indicators who has a portal login (dbo.MisOwners.UserId;
/// the sign-in's sub-role <see cref="MisAccess.OwnerSubRole"/>): its indicators with the year's target and what is achieved so far,
/// the monthly values of the owner-entered ones (with a remark and an optional proof) and the monthly note and action of each.
/// </summary>
[Route(MisAccess.MyApi)]
[StaffRoles(UserRole.Admin, UserRole.StateCoordinator, UserRole.MasterAdmin, UserRole.Ministry, UserRole.SuperAdmin)]
[PortalSystems(PortalSystem.Main)]
public sealed class MisMyController(ISqlExecutor db, MisData data, IWebHostEnvironment env, IOptions<PortalOptions> portal, ILogger<MisMyController> log)
    : StaffApiController
{
    public sealed record OwnerView(int OwnerId, string Name, string? Designation, string? Email, string? MobileNo);

    public sealed record MyIndicator(MisScoreRow Score, MisWrites.History History);

    public sealed record MyResponse(OwnerView Owner, int FyStart, string FyLabel, IReadOnlyList<int> Fys, IReadOnlyList<MyIndicator> Indicators,
        IReadOnlyList<MisTargetsController.Option> States, IReadOnlyList<string> Unavailable);

    private ObjectResult Refused()
    {
        log.LogInformation("MIS My Targets refused to {UserId} (role {RoleId})", ActorId, CurrentUser.RoleId);
        return new(new ProblemDetails { Title = IncentivesAdminFilter.NoAccess, Status = StatusCodes.Status403Forbidden }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    private string ActorName => CurrentUser.UserName ?? ActorId;

    /// <summary>The signed-in owner's record and its active indicators; null when the login is not (or no longer) an owner.</summary>
    private async Task<(MisStore.OwnerRow Owner, MisStore.Definitions Defs)?> MineAsync(CancellationToken ct)
    {
        if (!MisAccess.IsOwner(CurrentUser)) return null;
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var owner = defs.Owners.FirstOrDefault(o => o.IsActive && string.Equals(o.UserId, UserId, StringComparison.OrdinalIgnoreCase));
        return owner is null ? null : (owner, defs);
    }

    private async Task<MisStore.IndicatorRow?> MyIndicatorAsync(int id, CancellationToken ct) =>
        await MineAsync(ct) is { } mine ? mine.Defs.Indicators.FirstOrDefault(i => i.IndicatorId == id && i.OwnerId == mine.Owner.OwnerId) : null;

    /// <summary>GET api/staff/mis-my?fy=</summary>
    [HttpGet]
    public async Task<ActionResult<MyResponse>> Get([FromQuery] int? fy, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        var today = DateTime.Today;
        var fyStart = fy ?? MisPeriod.FyOf(today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        var period = new MisPeriod(MisPeriod.Year, fyStart, 0);
        var ownerId = mine.Owner.OwnerId;
        var defs = mine.Defs with { Indicators = mine.Defs.Indicators.Where(i => i.OwnerId == ownerId).ToList() };
        var targets = new MisTargetBook(await MisStore.TargetsAsync(db, [fyStart], ct), defs.Indicators);
        var figures = await data.FiguresAsync(defs.Indicators.Where(i => i.IsActive).ToList(), period.Months, today, false, ct);
        var rows = MisScorecard.Build(defs, targets, figures, period, null, today);
        var list = new List<MyIndicator>();
        foreach (var r in rows) list.Add(new MyIndicator(r, await MisWrites.HistoryAsync(db, r.IndicatorId, fyStart, log, ct)));
        var o = mine.Owner;
        return new MyResponse(new OwnerView(o.OwnerId, o.Name, o.Designation, o.Email, o.MobileNo), fyStart, MisPeriod.FyLabel(fyStart),
            MisTargetsController.FysAround(today), list, MisTargetsController.StateOptions, figures.Unavailable);
    }

    /// <summary>GET api/staff/mis-my/entries/{indicatorId}?fy=: the year's values and notes of one of the owner's indicators.</summary>
    [HttpGet("entries/{id:int}")]
    public async Task<ActionResult<MisWrites.History>> Entries(int id, [FromQuery] int? fy, CancellationToken ct)
    {
        if (!MisAccess.IsOwner(CurrentUser)) return Refused();
        if (await MyIndicatorAsync(id, ct) is null) return NotFound();
        var fyStart = fy ?? MisPeriod.FyOf(DateTime.Today);
        if (fyStart is < 2000 or > 2100) return this.Problem400("Invalid financial year.");
        return await MisWrites.HistoryAsync(db, id, fyStart, log, ct);
    }

    [HttpPut("entries/{id:int}")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MessageResponse>> SaveEntry(int id, [FromForm] MisWrites.EntryForm form, CancellationToken ct)
    {
        if (!MisAccess.IsOwner(CurrentUser)) return Refused();
        if (await MyIndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.SaveEntryAsync(db, ExpenditureInvoices.StorageRoot(env, portal.Value), ind, form, ActorId, ActorName, onBehalf: false,
            DateTime.Today, log, ct);
        return problem is null ? new MessageResponse("Value saved.") : this.Problem400(problem);
    }

    [HttpDelete("entries/{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteEntry(int id, [FromQuery] string? month, [FromQuery] string? state, CancellationToken ct)
    {
        if (!MisAccess.IsOwner(CurrentUser)) return Refused();
        if (await MyIndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.DeleteEntryAsync(db, ind, month, state, ActorId, DateTime.Today, log, ct);
        return problem is null ? new MessageResponse("Value removed.") : this.Problem400(problem);
    }

    [HttpPut("notes/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveNote(int id, MisWrites.NoteRequest req, CancellationToken ct)
    {
        if (!MisAccess.IsOwner(CurrentUser)) return Refused();
        if (await MyIndicatorAsync(id, ct) is not { } ind) return NotFound();
        var problem = await MisWrites.SaveNoteAsync(db, ind, req, ActorId, ActorName, onBehalf: false, DateTime.Today, log, ct);
        return problem is null ? new MessageResponse("Note saved.") : this.Problem400(problem);
    }

    /// <summary>GET api/staff/mis-my/actions: the owner's action items of the review meetings (MoM / ATR, 0141).</summary>
    [HttpGet("actions")]
    public async Task<ActionResult<IReadOnlyList<MisMeetings.MyActionView>>> Actions(CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        return Ok(MisMeetings.Mine(await MisMeetings.ReadAsync(db, log, ct), mine.Defs.Owners, mine.Owner.OwnerId, DateTime.Today));
    }

    /// <summary>PUT api/staff/mis-my/actions/{id}: the owner writes the ATR and the status of one of its items.</summary>
    [HttpPut("actions/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveAtr(int id, MisMeetings.AtrRequest req, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        var all = await MisMeetings.ReadAsync(db, log, ct);
        if (!all.Owners.Any(o => o.ActionId == id && o.OwnerId == mine.Owner.OwnerId)) return NotFound();
        var (atr, status, problem) = MisMeetings.Validate(req);
        if (problem is not null) return this.Problem400(problem);
        await db.ExecuteSqlAsync(MisMeetings.SaveAtrSql, new { ActionId = id, Atr = atr, Status = status, By = ActorId, ByName = MisMeetings.Cut(ActorName, 150) }, ct);
        log.LogInformation("MIS action {Id} ATR saved by its owner {Owner} (status {Status})", id, mine.Owner.OwnerId, status);
        return new MessageResponse("Action Taken Report saved.");
    }

    // ------------------------------------------------------------------ monthly Excel upload of the owner's own indicators (0141)

    [HttpGet("upload/template")]
    public async Task<IActionResult> UploadTemplate([FromQuery] string? month, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        return await MisUpload.TemplateAsync(this, db, MisUpload.Allowed(mine.Defs, mine.Owner.OwnerId), month, ct);
    }

    [HttpPost("upload/check")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisUpload.UploadCheck>> UploadCheck(IFormFile? file, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        return await MisUpload.CheckAsync(this, db, file, MisUpload.Allowed(mine.Defs, mine.Owner.OwnerId), log, ct);
    }

    [HttpPost("upload/apply")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<MisUpload.UploadApplied>> UploadApply(IFormFile? file, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        return await MisUpload.ApplyAsync(this, db, file, MisUpload.Allowed(mine.Defs, mine.Owner.OwnerId), ActorId, ActorName, onBehalf: false, log, ct);
    }

    [HttpGet("proof/{entryId:int}")]
    public async Task<IActionResult> Proof(int entryId, CancellationToken ct)
    {
        if (await MineAsync(ct) is not { } mine) return Refused();
        var entry = (await db.QuerySqlAsync<MisStore.EntryRow>(MisWrites.EntrySql, new { EntryId = entryId }, ct)).FirstOrDefault();
        if (entry is null || !mine.Defs.Indicators.Any(i => i.IndicatorId == entry.IndicatorId && i.OwnerId == mine.Owner.OwnerId)) return NotFound();
        if (MisWrites.Resolve(ExpenditureInvoices.StorageRoot(env, portal.Value), entry.ProofPath) is not { } full) return NotFound();
        return PhysicalFile(full, MisWrites.ContentType(full), entry.ProofName ?? Path.GetFileName(full), enableRangeProcessing: true);
    }
}
