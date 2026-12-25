using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Users;
using static Zed.Portal.Features.Staff.Tat.TatController;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// 2026-12-03 (approved TAT dashboard): the incentive TAT, the Admin's page "Incentive TAT" (Administration, next to TAT). The
/// same screen as Administration → TAT, with the schemes where the levels stand: the days an application may stay in each status
/// per scheme (blank = no TAT) and the relations "from → to in N days" (per scheme or for every scheme). Kept in the main
/// database's TAT tables with Module 'Incentives' (<see cref="IncentiveTatStore"/>, migration 0127). The product owner (2026-12-03,
/// "keep in admin"): the Admin sets it, like the other modules' TAT; not the Incentives Master Admin.
/// </summary>
[Route(Api)]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main)]
public sealed class IncentiveTatController(ISqlExecutor db, SchemeStore schemes, IPortalSettings settings, Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
    ILogger<IncentiveTatController> log) : StaffApiController
{
    public const string Api = "/api/staff/incentives-tat";
    public const string PageRoute = "/staff/settings/tat/incentives";


    private async Task<IReadOnlyList<LevelView>> SchemesAsync(CancellationToken ct) =>
        (await schemes.AllAsync(ct)).Where(d => !string.IsNullOrWhiteSpace(d.Code))
            .Select(d => new LevelView(d.Code.Trim(), string.IsNullOrWhiteSpace(d.Name) ? d.Code.Trim() : d.Name.Trim()))
            .DistinctBy(l => l.Code, StringComparer.OrdinalIgnoreCase).ToList();

    [HttpGet]
    public async Task<ActionResult<TatResponse>> Get(CancellationToken ct)
    {
        var levels = await SchemesAsync(ct);
        var days = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await IncentiveTatStore.StatusDaysAsync(db, log, ct))
        {
            if (IncentiveTatStore.Scheme(levels.Select(l => l.Code), r.Certification) is not { } scheme) continue;
            (days.TryGetValue(scheme, out var map) ? map : days[scheme] = new(StringComparer.OrdinalIgnoreCase))[r.StatusCode] = r.Days;
        }
        var relations = await IncentiveTatStore.RelationsAsync(db, log, ct);
        var catalog = TatCatalog.Incentives;
        return new TatResponse(
            TatCatalog.IncentivesModule,
            levels,
            catalog.OrderBy(p => p.Order).Select(p => new StatusView(p.Code, p.Name, p.Track, p.Final, null)).ToList(),
            catalog.OrderBy(p => p.Order).Select(p => new PointView(p.Code, p.Name, p.Kind, p.Track)).ToList(),
            days,
            relations.Select(r => new RelationView(r.Id, r.Name, r.Certification, r.FromStatus, r.ToStatus, r.Days, r.IsActive, r.SortOrder)).ToList(),
            TatCatalog.IncentiveSuggestions.Select(s => new SuggestionView(s.Name, s.From, s.To, s.Days, IsAdded(s, relations))).ToList())
        { OffDashboard = await TatHiddenStatuses.ReadAsync(db, TatCatalog.IncentivesModule, log, ct) };
    }

    /// <summary>2026-12-25: an incentive status on or off the TAT dashboard.</summary>
    [HttpPut("dashboard-statuses")]
    public async Task<ActionResult<DashboardStatusResponse>> SaveDashboardStatus(DashboardStatusRequest req, CancellationToken ct)
    {
        if (req.Shown is not { } shown || await TatHiddenStatuses.SetAsync(db, settings, TatCatalog.IncentivesModule, req.Status, shown, ActorId, log, ct) is not { } off)
            return this.Problem400("Please choose a valid status.");
        cache.Remove(TatDashboard.TatDashboardData.CacheKey);
        log.LogInformation("Incentive status {Status} {Change} the TAT dashboard by {UserId}", req.Status, shown ? "put on" : "taken off", ActorId);
        return new DashboardStatusResponse(shown ? "The status is on the TAT dashboard." : "The status is left out of the TAT dashboard.", off);
    }

    [HttpPut("days/{scheme}")]
    public async Task<ActionResult<MessageResponse>> SaveDays(string scheme, StatusDaysRequest req, CancellationToken ct)
    {
        var levels = await SchemesAsync(ct);
        if (IncentiveTatStore.Scheme(levels.Select(l => l.Code), scheme) is not { } code) return this.Problem400("Please choose a valid scheme.");
        var items = req.Days ?? [];
        if (items.Count == 0) return this.Problem400("Please enter the days of at least one status.");
        foreach (var i in items)
            if (IncentiveTatStore.StatusDaysProblem(i.Status, i.Days) is { } problem) return this.Problem400(problem);
        if (items.GroupBy(i => i.Status!.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            return this.Problem400("Each status can be given once.");

        var list = items.Select(i => (TatCatalog.FindIncentive(i.Status)!.Code, i.Days)).ToList();
        if (!await IncentiveTatStore.SaveStatusDaysAsync(db, code, list, ActorId, log, ct)) return this.Problem400(IncentiveTatStore.NotSaved);
        log.LogInformation("Incentive TAT days of {Scheme} saved by {UserId}: {Set} set, {Blank} blank", code, ActorId,
            list.Count(i => i.Days is not null), list.Count(i => i.Days is null));
        return new MessageResponse($"Days allowed for {NameOf(levels, code)} saved.");
    }

    [HttpPost("relations")]
    public async Task<ActionResult<MessageResponse>> AddRelation(RelationRequest req, CancellationToken ct)
    {
        var levels = await SchemesAsync(ct);
        var relations = await IncentiveTatStore.RelationsAsync(db, log, ct);
        if (relations.Count >= TatStore.MaxRelations) return this.Problem400($"At most {TatStore.MaxRelations} relations can be kept.");
        if (Problem(levels, req, relations) is { } problem) return this.Problem400(problem);
        var (name, scheme, from, to) = Normalised(levels, req);
        if (!await IncentiveTatStore.SaveRelationAsync(db, null, name, scheme, from, to, req.Days!.Value, req.IsActive ?? true, ActorId, log, ct))
            return this.Problem400(IncentiveTatStore.NotSaved);
        log.LogInformation("Incentive TAT relation {Name} added by {UserId}", name, ActorId);
        return new MessageResponse($"Relation \"{name}\" added.");
    }

    [HttpPut("relations/{id:int}")]
    public async Task<ActionResult<MessageResponse>> UpdateRelation(int id, RelationRequest req, CancellationToken ct)
    {
        var levels = await SchemesAsync(ct);
        var relations = await IncentiveTatStore.RelationsAsync(db, log, ct);
        if (relations.All(r => r.Id != id)) return NotFound();
        if (Problem(levels, req, relations.Where(r => r.Id != id)) is { } problem) return this.Problem400(problem);
        var (name, scheme, from, to) = Normalised(levels, req);
        if (!await IncentiveTatStore.SaveRelationAsync(db, id, name, scheme, from, to, req.Days!.Value, req.IsActive ?? true, ActorId, log, ct))
            return this.Problem400(IncentiveTatStore.NotSaved);
        log.LogInformation("Incentive TAT relation {Id} {Name} changed by {UserId}", id, name, ActorId);
        return new MessageResponse($"Relation \"{name}\" saved.");
    }

    [HttpDelete("relations/{id:int}")]
    public async Task<ActionResult<MessageResponse>> DeleteRelation(int id, CancellationToken ct)
    {
        var relation = (await IncentiveTatStore.RelationsAsync(db, log, ct)).FirstOrDefault(r => r.Id == id);
        if (relation is null) return NotFound();
        if (!await IncentiveTatStore.DeleteRelationAsync(db, id, log, ct)) return this.Problem400(IncentiveTatStore.NotSaved);
        log.LogInformation("Incentive TAT relation {Id} {Name} deleted by {UserId}", id, relation.Name, ActorId);
        return new MessageResponse($"Relation \"{relation.Name}\" deleted.");
    }

    [HttpPost("relations/suggested")]
    public async Task<ActionResult<SuggestedResponse>> AddSuggested(CancellationToken ct)
    {
        var relations = await IncentiveTatStore.RelationsAsync(db, log, ct);
        var missing = TatCatalog.IncentiveSuggestions.Where(s => !IsAdded(s, relations)).ToList();
        if (missing.Count == 0) return new SuggestedResponse("The suggested relations are already there.", 0);
        if (relations.Count + missing.Count > TatStore.MaxRelations) return this.Problem400($"At most {TatStore.MaxRelations} relations can be kept.");
        foreach (var s in missing)
            if (!await IncentiveTatStore.SaveRelationAsync(db, null, s.Name, null, s.From, s.To, s.Days, true, ActorId, log, ct))
                return this.Problem400(IncentiveTatStore.NotSaved);
        log.LogInformation("{Count} suggested incentive TAT relations added by {UserId}", missing.Count, ActorId);
        return new SuggestedResponse(missing.Count == 1 ? "1 suggested relation added." : $"{missing.Count} suggested relations added.", missing.Count);
    }

    private static string NameOf(IReadOnlyList<LevelView> levels, string code) =>
        levels.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))?.Name ?? code;

    private static string? Problem(IReadOnlyList<LevelView> levels, RelationRequest req, IEnumerable<TatRelation> others) =>
        IncentiveTatStore.RelationProblem(levels.Select(l => l.Code).ToList(), c => NameOf(levels, c), req.Name, req.Certification, req.FromStatus, req.ToStatus,
            req.Days, others);

    private static (string Name, string? Scheme, string From, string To) Normalised(IReadOnlyList<LevelView> levels, RelationRequest req) => (
        req.Name!.Trim(),
        string.IsNullOrWhiteSpace(req.Certification) ? null : IncentiveTatStore.Scheme(levels.Select(l => l.Code), req.Certification),
        TatCatalog.FindIncentive(req.FromStatus)!.Code,
        TatCatalog.FindIncentive(req.ToStatus)!.Code);

    private static bool IsAdded(TatCatalog.Suggestion s, IEnumerable<TatRelation> relations) =>
        relations.Any(r => r.Certification is null && string.Equals(r.Name, s.Name, StringComparison.OrdinalIgnoreCase));
}
