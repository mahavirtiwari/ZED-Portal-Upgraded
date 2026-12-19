using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mis;

namespace Zed.Portal.Features.Staff.Mis;

/// <summary>
/// 2026-12-05 (owner e-mail links, migration 0141): the page the monthly link opens (/mis/enter?t=...), without a sign-in, for an
/// owner without a portal login: the month's values and notes of its owner-entered indicators, and the ATR and status of its action
/// items. The token is the permission (<see cref="MisOwnerLinks"/>); the month is the link's, never the page's. No proof file is
/// uploaded here (the ZED team adds it on MIS Targets). Main portal only.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route(MisAccess.LinkApi)]
[EnableRateLimiting(RateLimitPolicies.Sensitive)]
[PortalSystems(PortalSystem.Main)]
public sealed class MisLinkController(ISqlExecutor db, MisOwnerLinks links, ILogger<MisLinkController> log) : ControllerBase
{
    public const string ExpiredMessage = "This link has expired or is not valid. Please ask the ZED team for a new link.";
    public const string LoginMessage = "You now have a ZED portal login: please sign in and enter your figures on My Targets.";
    public const string EnteredBy = "MIS-LINK";

    public sealed record LinkEntry(string StateCode, string StateName, decimal Achieved, string? Remark, DateTime EnteredOn);

    public sealed record LinkIndicator(int IndicatorId, string Code, string Name, string GoalName, string Unit, string TargetScope, decimal? MonthTarget,
        IReadOnlyList<LinkEntry> Entries, string? Note, string? Action);

    public sealed record LinkResponse(string OwnerName, string Month, DateTime MonthStart, DateTime ExpiresOn, bool Frozen, IReadOnlyList<LinkIndicator> Indicators,
        IReadOnlyList<MisMeetings.MyActionView> Actions, IReadOnlyList<MisTargetsController.Option> States);

    public sealed record EntryItem(int IndicatorId, string? StateCode, decimal? Achieved, string? Remark);

    public sealed record NoteItem(int IndicatorId, string? Note, string? Action);

    public sealed record SaveRequest(string? T, List<EntryItem>? Entries, List<NoteItem>? Notes);

    public sealed record SaveProblem(int IndicatorId, string? StateCode, string Message);

    public sealed record SaveResponse(string Message, int Saved, IReadOnlyList<SaveProblem> Problems);

    public sealed record AtrRequest(string? T, string? Atr, string? Status);

    internal const string MonthNotesSql =
        "SELECT NoteId, IndicatorId, MonthStart, Note, Action, EnteredBy, EnteredByName, OnBehalf, EnteredOn FROM dbo.MisNotes WHERE MonthStart = @MonthStart;";

    private sealed record Link(MisOwnerLinks.LinkRow Row, MisStore.OwnerRow Owner, MisStore.Definitions Defs);

    /// <summary>The link of a genuine token whose row has not expired, of an active owner still without a login; else the problem.</summary>
    private async Task<(Link? Link, string? Problem)> LinkAsync(string? token, CancellationToken ct)
    {
        if (links.Read(token) is not { } id) return (null, ExpiredMessage);
        MisOwnerLinks.LinkRow? row;
        try { row = (await db.QuerySqlAsync<MisOwnerLinks.LinkRow>(MisOwnerLinks.LinkSql, new { LinkId = id }, ct)).FirstOrDefault(); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "MIS owner link {Id} not read", id);
            return (null, ExpiredMessage);
        }
        if (row is null || row.ExpiresOn < DateTime.Now) return (null, ExpiredMessage);
        var defs = await MisStore.DefinitionsAsync(db, ct);
        var owner = defs.Owners.FirstOrDefault(o => o.OwnerId == row.OwnerId);
        if (owner is not { IsActive: true }) return (null, ExpiredMessage);
        if (!string.IsNullOrWhiteSpace(owner.UserId)) return (null, LoginMessage);
        return (new Link(row, owner, defs), null);
    }

    private static string MonthText(DateTime month) => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private static IEnumerable<MisStore.IndicatorRow> Mine(Link link) =>
        link.Defs.Indicators.Where(i => i.IsActive && i.Kind == MisKinds.Owner && i.OwnerId == link.Owner.OwnerId);

    /// <summary>GET api/mis-link?t= — the owner's indicators of the link's month, with the values and notes entered, and its action items.</summary>
    [HttpGet]
    public async Task<ActionResult<LinkResponse>> Get([FromQuery] string? t, CancellationToken ct)
    {
        // 2026-12-19 (security audit L-10): the page sends the token in X-Zed-Link-Token; ?t= still works.
        var (link, problem) = await LinkAsync(LinkTokens.Of(Request, t), ct);
        if (link is null) return this.Problem400(problem!);
        var month = link.Row.MonthStart.Date;
        var period = MisPeriod.OfMonth(month);
        var targets = new MisTargetBook(await MisStore.TargetsAsync(db, [period.FyStart], ct));
        var entries = await db.QuerySqlAsync<MisStore.EntryRow>(MisStore.EntriesSql, new { From = month, To = month.AddMonths(1) }, ct);
        var notes = await db.QuerySqlAsync<MisStore.NoteRow>(MonthNotesSql, new { MonthStart = month }, ct);
        var goals = link.Defs.Goals.ToDictionary(g => g.GoalId);
        var indicators = Mine(link).OrderBy(i => i.SortOrder).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(i =>
        {
            var note = notes.FirstOrDefault(n => n.IndicatorId == i.IndicatorId);
            return new LinkIndicator(i.IndicatorId, i.Code, i.Name, goals.TryGetValue(i.GoalId, out var g) ? g.Name : "", i.Unit, i.TargetScope,
                targets.For(i, period, null),
                entries.Where(e => e.IndicatorId == i.IndicatorId).OrderBy(e => e.StateCode.Length).ThenBy(e => MisUpload.StateName(e.StateCode), StringComparer.OrdinalIgnoreCase)
                    .Select(e => new LinkEntry(e.StateCode, MisUpload.StateName(e.StateCode), e.Achieved, e.Remark, e.EnteredOn)).ToList(),
                note?.Note, note?.Action);
        }).ToList();
        var actions = MisMeetings.Mine(await MisMeetings.ReadAsync(db, log, ct), link.Defs.Owners, link.Owner.OwnerId, DateTime.Today);
        var frozen = await MisWrites.FrozenAsync(db, month, log, ct);
        await db.ExecuteSqlAsync(MisOwnerLinks.MarkUsedSql, new { link.Row.LinkId }, ct);
        return new LinkResponse(link.Owner.Name, month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), month, link.Row.ExpiresOn, frozen,
            indicators, actions, MisTargetsController.StateOptions);
    }

    /// <summary>
    /// PUT api/mis-link/save — the page's values and notes of the link's month in one call (the link is rate limited): each is saved on
    /// its own; the ones that cannot be saved are answered with their reason, the others are saved.
    /// </summary>
    [HttpPut("save")]
    public async Task<ActionResult<SaveResponse>> Save(SaveRequest req, CancellationToken ct)
    {
        var (link, problem) = await LinkAsync(req.T, ct);
        if (link is null) return this.Problem400(problem!);
        var entries = req.Entries ?? [];
        var notes = req.Notes ?? [];
        if (entries.Count + notes.Count == 0) return this.Problem400("Please enter a value or a note.");
        if (entries.Count > 500 || notes.Count > 100) return this.Problem400("Too many values in one save.");
        var mine = Mine(link).ToDictionary(i => i.IndicatorId);
        var month = MonthText(link.Row.MonthStart);
        var problems = new List<SaveProblem>();
        int saved = 0;
        foreach (var e in entries)
        {
            if (!mine.TryGetValue(e.IndicatorId, out var ind)) { problems.Add(new SaveProblem(e.IndicatorId, e.StateCode, "This indicator is not yours.")); continue; }
            var form = new MisWrites.EntryForm { Month = month, StateCode = e.StateCode, Achieved = e.Achieved, Remark = e.Remark };
            if (await MisWrites.SaveEntryAsync(db, "", ind, form, EnteredBy, link.Owner.Name, onBehalf: false, DateTime.Today, log, ct) is { } p)
                problems.Add(new SaveProblem(e.IndicatorId, e.StateCode, p));
            else saved++;
        }
        foreach (var n in notes)
        {
            if (!mine.TryGetValue(n.IndicatorId, out var ind)) { problems.Add(new SaveProblem(n.IndicatorId, null, "This indicator is not yours.")); continue; }
            if (await MisWrites.SaveNoteAsync(db, ind, new MisWrites.NoteRequest(month, n.Note, n.Action), EnteredBy, link.Owner.Name, onBehalf: false,
                    DateTime.Today, log, ct) is { } p)
                problems.Add(new SaveProblem(n.IndicatorId, null, p));
            else saved++;
        }
        await db.ExecuteSqlAsync(MisOwnerLinks.MarkUsedSql, new { link.Row.LinkId }, ct);
        log.LogInformation("MIS owner {Owner} saved {Saved} value(s) / note(s) of {Month} from the e-mail link ({Problems} not saved)", link.Owner.OwnerId, saved, month, problems.Count);
        return new SaveResponse(problems.Count == 0 ? "Saved." : saved == 0 ? "Nothing was saved." : $"{saved} saved; {problems.Count} could not be saved.", saved, problems);
    }

    /// <summary>PUT api/mis-link/actions/{actionId} — the ATR and status of one of the owner's action items.</summary>
    [HttpPut("actions/{id:int}")]
    public async Task<ActionResult<MessageResponse>> SaveAtr(int id, AtrRequest req, CancellationToken ct)
    {
        var (link, problem) = await LinkAsync(req.T, ct);
        if (link is null) return this.Problem400(problem!);
        var all = await MisMeetings.ReadAsync(db, log, ct);
        if (!all.Owners.Any(o => o.ActionId == id && o.OwnerId == link.Owner.OwnerId)) return NotFound();
        var (atr, status, atrProblem) = MisMeetings.Validate(new MisMeetings.AtrRequest(req.Atr, req.Status));
        if (atrProblem is not null) return this.Problem400(atrProblem);
        await db.ExecuteSqlAsync(MisMeetings.SaveAtrSql, new { ActionId = id, Atr = atr, Status = status, By = EnteredBy, ByName = MisMeetings.Cut(link.Owner.Name, 150) }, ct);
        await db.ExecuteSqlAsync(MisOwnerLinks.MarkUsedSql, new { link.Row.LinkId }, ct);
        log.LogInformation("MIS action {Id} ATR saved by owner {Owner} from the e-mail link (status {Status})", id, link.Owner.OwnerId, status);
        return new MessageResponse("Action Taken Report saved.");
    }
}
