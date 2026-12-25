using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// Administration → TAT (Turnaround Time), 2026-11-18 (the user's decisions "TAT and monitoring"): every status of the portal's
/// module (Assessment on main, Handholding on Consultancy, Surveillance) with the days a case may stay in it, per certification
/// level (blank = no TAT), and the relations "from → to in N days" the Admin names (per level or for every level, active or
/// not). Each portal keeps its own in its database (migration 0101); the Admin edits the Consultancy and Surveillance portals'
/// from the main portal through the portal switch. "Add suggested relations" adds the examples of <see cref="TatCatalog.Suggestions"/>
/// that are not there yet (never added on their own). The monitoring pages read them through <see cref="TatEvaluator"/>.
/// </summary>
[Route("api/staff/settings/tat")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class TatController(ISqlExecutor db, PortalHost host, Zed.Core.Content.IContentBlockStore store, IPortalSettings settings,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache, ILogger<TatController> log) : StaffApiController
{
    /// <param name="Flow">Main (2026-12-08, STATUS-NAMESv2): the level's assessment flow, by which the page names its statuses.</param>
    /// <param name="Codes">Main (2026-12-17): the status codes the level's flow goes through (<see cref="CaseStatusNames.CodesOf"/>);
    /// the page lists only these for the level. Null elsewhere (every status).</param>
    public sealed record LevelView(string Code, string Name, string? Flow = null, IReadOnlyList<string>? Codes = null);

    /// <param name="SystemText">The status's text in the portal's status master (dbo.CertificationStatuses), when it has one.</param>
    public sealed record StatusView(string Code, string Name, string? Track, bool Final, string? SystemText);

    public sealed record PointView(string Code, string Name, string Kind, string? Track);

    public sealed record RelationView(int Id, string Name, string? Certification, string FromStatus, string ToStatus, int Days, bool IsActive, int SortOrder);

    public sealed record SuggestionView(string Name, string FromStatus, string ToStatus, int Days, bool Added);

    /// <param name="Days">Level → status → days for every milestone (Milestone 0; Milestone 1 on the Handholding page).</param>
    /// <param name="MilestoneDays">0167, Consultancy only: level → milestone ("2", "3") → status → that milestone's own days
    /// (none = same as Milestone 1). Empty on the other portals.</param>
    public sealed record TatResponse(
        string Module,
        IReadOnlyList<LevelView> Levels,
        IReadOnlyList<StatusView> Statuses,
        IReadOnlyList<PointView> Points,
        Dictionary<string, Dictionary<string, int>> Days,
        IReadOnlyList<RelationView> Relations,
        IReadOnlyList<SuggestionView> Suggestions,
        Dictionary<string, Dictionary<string, Dictionary<string, int>>>? MilestoneDays = null)
    {
        /// <summary>2026-12-25: the statuses the Admin left out of the TAT dashboard (<see cref="TatHiddenStatuses"/>).</summary>
        public IReadOnlyList<string> OffDashboard { get; init; } = [];
    }

    /// <param name="Shown">The status is part of the TAT dashboard.</param>
    public sealed record DashboardStatusRequest(string? Status, bool? Shown);

    public sealed record DashboardStatusResponse(string Message, IReadOnlyList<string> OffDashboard);

    /// <param name="Milestone">0167, Consultancy: 1 (or none) = the days for every milestone, 2 / 3 = that milestone's own days
    /// (blank = same as Milestone 1). Elsewhere none.</param>
    public sealed record StatusDaysItem(string? Status, int? Days, int? Milestone = null);

    public sealed record StatusDaysRequest(IReadOnlyList<StatusDaysItem>? Days);

    public sealed record RelationRequest(string? Name, string? Certification, string? FromStatus, string? ToStatus, int? Days, bool? IsActive);

    public sealed record SuggestedResponse(string Message, int Added);

    [HttpGet]
    public async Task<TatResponse> Get(CancellationToken ct)
    {
        var system = host.System;
        var texts = await SystemTextsAsync(ct);
        var days = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        var milestoneDays = new Dictionary<string, Dictionary<string, Dictionary<string, int>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await TatStore.StatusDaysAsync(db, log, ct))
        {
            if (TatStore.Level(system, r.Certification) is not { } level || TatCatalog.Find(system, r.StatusCode) is not { IsStatus: true } p) continue;
            if (r.Milestone == 0)
                (days.TryGetValue(level, out var map) ? map : days[level] = new(StringComparer.OrdinalIgnoreCase))[p.Code] = r.Days;
            else if (system == PortalSystem.Consultancy && r.Milestone is >= 2 and <= TatStore.Milestones)
            {
                var byMilestone = milestoneDays.TryGetValue(level, out var m) ? m : milestoneDays[level] = new(StringComparer.OrdinalIgnoreCase);
                var key = r.Milestone.ToString(CultureInfo.InvariantCulture);
                (byMilestone.TryGetValue(key, out var map2) ? map2 : byMilestone[key] = new(StringComparer.OrdinalIgnoreCase))[p.Code] = r.Days;
            }
        }
        var relations = await TatStore.RelationsAsync(db, log, ct);
        // 2026-12-08 (STATUS-NAMESv2): main's statuses with the Admin's names, Desktop + Onsite's where no level is chosen; each level
        // gives its flow, and the page names the statuses of the level shown by it.
        var main = system == PortalSystem.Main;
        var catalog = main ? (await CaseStatusNames.LoadAsync(store, ct)).Points(LevelFlows.DesktopOnsite) : TatCatalog.For(system);
        var stored = main ? await LevelFlows.StoredAsync(db, log, ct) : null;
        string? FlowOf(string level)
        {
            if (stored is null) return null;
            var entry = LevelRegistry.Find(level);
            return LevelFlows.FlowOf(stored.GetValueOrDefault(entry?.Code ?? level)?.AssessmentFlow,
                entry?.AssessmentMode ?? (LevelRegistry.IsDesktop(level) ? CertificationLevels.Desktop : CertificationLevels.Site));
        }
        var levels = TatStore.Levels(system).Select(c => FlowOf(c) is { } flow
                ? new LevelView(c, LevelRegistry.NameOf(c), flow,
                    CaseStatusNames.CodesOf(flow).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToList())
                : new LevelView(c, LevelRegistry.NameOf(c)))
            .ToList();
        return new TatResponse(
            TatCatalog.ModuleOf(system),
            levels,
            catalog.Where(p => p.IsStatus).OrderBy(p => p.Order).Select(p => new StatusView(p.Code, p.Name, p.Track, p.Final, texts.GetValueOrDefault(p.Code))).ToList(),
            catalog.OrderBy(p => p.Order).Select(p => new PointView(p.Code, p.Name, p.Kind, p.Track)).ToList(),
            days,
            relations.Select(View).ToList(),
            TatCatalog.Suggestions(system).Select(s => new SuggestionView(s.Name, s.From, s.To, s.Days, IsAdded(s, relations))).ToList(),
            milestoneDays) { OffDashboard = await TatHiddenStatuses.ReadAsync(db, TatCatalog.ModuleOf(system), log, ct) };
    }

    /// <summary>2026-12-25: a status on or off the TAT dashboard (every login's; its days, the monitoring and the mails stay as they are).</summary>
    [HttpPut("dashboard-statuses")]
    public async Task<ActionResult<DashboardStatusResponse>> SaveDashboardStatus(DashboardStatusRequest req, CancellationToken ct)
    {
        var module = TatCatalog.ModuleOf(host.System);
        if (req.Shown is not { } shown || await TatHiddenStatuses.SetAsync(db, settings, module, req.Status, shown, ActorId, log, ct) is not { } off)
            return this.Problem400("Please choose a valid status.");
        cache.Remove(TatDashboard.TatDashboardData.CacheKey);
        log.LogInformation("Status {Status} of {Module} {Change} the TAT dashboard by {UserId}", req.Status, module, shown ? "put on" : "taken off", ActorId);
        return new DashboardStatusResponse(shown ? "The status is on the TAT dashboard." : "The status is left out of the TAT dashboard.", off);
    }

    /// <summary>
    /// One level's days per status (the statuses sent; blank = no TAT). Consultancy (0167): per milestone; a blank Milestone 2 / 3
    /// day removes that milestone's own days (back to "same as Milestone 1").
    /// </summary>
    [HttpPut("days/{level}")]
    public async Task<ActionResult<MessageResponse>> SaveDays(string level, StatusDaysRequest req, CancellationToken ct)
    {
        if (TatStore.Level(host.System, level) is not { } code) return this.Problem400("Please choose a valid level.");
        var items = req.Days ?? [];
        if (items.Count == 0) return this.Problem400("Please enter the days of at least one status.");
        foreach (var i in items)
            if (TatStore.StatusDaysProblem(host.System, i.Status, i.Days, i.Milestone) is { } problem) return this.Problem400(problem);
        var list = items.Select(i => (Status: TatCatalog.Find(host.System, i.Status)!.Code, i.Days, Milestone: TatStore.StoredMilestone(host.System, i.Milestone)!.Value))
            .ToList();
        if (list.GroupBy(i => (i.Status, i.Milestone)).Any(g => g.Count() > 1))
            return this.Problem400(host.System == PortalSystem.Consultancy ? "Each status can be given once per milestone." : "Each status can be given once.");

        if (!await TatStore.SaveStatusDaysAsync(db, code, list, ActorId, log, ct)) return this.Problem400(TatStore.NotSaved);
        log.LogInformation("TAT days of {Level} ({System}) saved by {UserId}: {Set} set, {Blank} blank", code, host.System, ActorId,
            list.Count(i => i.Days is not null), list.Count(i => i.Days is null));
        return new MessageResponse($"Days allowed for {LevelRegistry.NameOf(code)} saved.");
    }

    [HttpPost("relations")]
    public async Task<ActionResult<MessageResponse>> AddRelation(RelationRequest req, CancellationToken ct)
    {
        var relations = await TatStore.RelationsAsync(db, log, ct);
        if (relations.Count >= TatStore.MaxRelations) return this.Problem400($"At most {TatStore.MaxRelations} relations can be kept.");
        if (Problem(req, relations) is { } problem) return this.Problem400(problem);
        var (name, level, from, to) = Normalised(req);
        if (!await TatStore.SaveRelationAsync(db, null, name, level, from, to, req.Days!.Value, req.IsActive ?? true, ActorId, log, ct))
            return this.Problem400(TatStore.NotSaved);
        log.LogInformation("TAT relation {Name} ({System}) added by {UserId}", name, host.System, ActorId);
        return new MessageResponse($"Relation \"{name}\" added.");
    }

    [HttpPut("relations/{id:int}")]
    public async Task<ActionResult<MessageResponse>> UpdateRelation(int id, RelationRequest req, CancellationToken ct)
    {
        var relations = await TatStore.RelationsAsync(db, log, ct);
        if (relations.All(r => r.Id != id)) return NotFound();
        if (Problem(req, relations.Where(r => r.Id != id)) is { } problem) return this.Problem400(problem);
        var (name, level, from, to) = Normalised(req);
        if (!await TatStore.SaveRelationAsync(db, id, name, level, from, to, req.Days!.Value, req.IsActive ?? true, ActorId, log, ct))
            return this.Problem400(TatStore.NotSaved);
        log.LogInformation("TAT relation {Id} {Name} ({System}) changed by {UserId}", id, name, host.System, ActorId);
        return new MessageResponse($"Relation \"{name}\" saved.");
    }

    [HttpDelete("relations/{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteRelation(int id, CancellationToken ct)
    {
        var relation = (await TatStore.RelationsAsync(db, log, ct)).FirstOrDefault(r => r.Id == id);
        if (relation is null) return NotFound();
        if (!await TatStore.DeleteRelationAsync(db, id, log, ct)) return this.Problem400(TatStore.NotSaved);
        log.LogInformation("TAT relation {Id} {Name} ({System}) deleted by {UserId}", id, relation.Name, host.System, ActorId);
        return new MessageResponse($"Relation \"{relation.Name}\" deleted.");
    }

    /// <summary>Adds the suggested relations that are not there yet (for every level, active).</summary>
    [HttpPost("relations/suggested")]
    public async Task<ActionResult<SuggestedResponse>> AddSuggested(CancellationToken ct)
    {
        var relations = await TatStore.RelationsAsync(db, log, ct);
        var missing = TatCatalog.Suggestions(host.System).Where(s => !IsAdded(s, relations)).ToList();
        if (missing.Count == 0) return new SuggestedResponse("The suggested relations are already there.", 0);
        if (relations.Count + missing.Count > TatStore.MaxRelations) return this.Problem400($"At most {TatStore.MaxRelations} relations can be kept.");
        foreach (var s in missing)
            if (!await TatStore.SaveRelationAsync(db, null, s.Name, null, s.From, s.To, s.Days, true, ActorId, log, ct))
                return this.Problem400(TatStore.NotSaved);
        log.LogInformation("{Count} suggested TAT relations ({System}) added by {UserId}", missing.Count, host.System, ActorId);
        return new SuggestedResponse(missing.Count == 1 ? "1 suggested relation added." : $"{missing.Count} suggested relations added.", missing.Count);
    }

    private string? Problem(RelationRequest req, IEnumerable<TatRelation> others) =>
        TatStore.RelationProblem(host.System, req.Name, req.Certification, req.FromStatus, req.ToStatus, req.Days, others);

    private (string Name, string? Level, string From, string To) Normalised(RelationRequest req) => (
        req.Name!.Trim(),
        string.IsNullOrWhiteSpace(req.Certification) ? null : TatStore.Level(host.System, req.Certification),
        TatCatalog.Find(host.System, req.FromStatus)!.Code,
        TatCatalog.Find(host.System, req.ToStatus)!.Code);

    private static bool IsAdded(TatCatalog.Suggestion s, IEnumerable<TatRelation> relations) =>
        relations.Any(r => r.Certification is null && string.Equals(r.Name, s.Name, StringComparison.OrdinalIgnoreCase));

    private static RelationView View(TatRelation r) => new(r.Id, r.Name, r.Certification, r.FromStatus, r.ToStatus, r.Days, r.IsActive, r.SortOrder);

    private sealed class StatusMasterRow
    {
        public int? SNo { get; init; }
        public string? Status { get; init; }
        public string? Descrip { get; init; }
        public string? MonitoringGetList { get; init; }
    }

    internal const string StatusMasterSql = "SELECT * FROM dbo.CertificationStatuses;";

    /// <summary>
    /// The texts of the portal's status master by status number. The legacy procedures read it two ways (the number in
    /// Descrip, or in Status with the text in Descrip); the number is whichever of the two is numeric, the text
    /// MonitoringGetList (main, surveillance) or the other one. Upper-case texts are shown in title case.
    /// </summary>
    private async Task<Dictionary<string, string>> SystemTextsAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<StatusMasterRow> rows;
        try { rows = await db.QuerySqlAsync<StatusMasterRow>(StatusMasterSql, null, ct); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Status master not readable");
            return map;
        }
        foreach (var r in rows)
        {
            static bool Number(string? v) => int.TryParse(v?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            var code = Number(r.Descrip) ? r.Descrip!.Trim() : Number(r.Status) ? r.Status!.Trim() : null;
            var text = !string.IsNullOrWhiteSpace(r.MonitoringGetList) ? r.MonitoringGetList : Number(r.Descrip) ? r.Status : r.Descrip;
            if (code is null || string.IsNullOrWhiteSpace(text) || Number(text)) continue;
            map.TryAdd(code, TitleCase(text.Trim()));
        }
        return map;
    }

    internal static string TitleCase(string text) =>
        text.Any(char.IsLower) ? text : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());
}
