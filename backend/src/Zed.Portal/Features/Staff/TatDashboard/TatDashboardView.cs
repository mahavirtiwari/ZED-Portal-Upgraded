using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-25 (the user: "assessor can see agency TAT also in his dashboard. It is not correct. Assessor can see the TAT for his activities
/// only"): the cases as one viewer may see them, made once from the kept set before anything is counted, so the figures, the lists behind
/// them and the Excel files always agree.
/// <list type="bullet">
/// <item><b>A person</b> (assessor, consultant, verification officer; also as co-assessor or co-consultant): only its own steps. A case is
/// open for it while it holds the case; a case that moved on keeps only the steps it finished. No agency, no colleague, no other holder.</item>
/// <item><b>An agency or organisation</b>: its own steps and its people's. With "Show all steps" (allowed by the Admin) the unit's and the ZED
/// team's time on its own cases too. An incentive application verified by two agencies: each only its own part.</item>
/// <item><b>Everyone else</b>: the cases of its reach, whole.</item>
/// </list>
/// The statuses the Admin left out of the dashboard (<see cref="Tat.TatHiddenStatuses"/>) are taken out for every viewer.
/// </summary>
public static class TatDashboardView
{
    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The cases of a reach, whole (the Admin, Ministry, a DFO, a Dashboard Admin, a Master Admin).</summary>
    public static TatDashboardSet Of(TatDashboardSet set, Func<TatDashboardCase, bool>? reach) => set.Hidden.Count == 0 && reach is null ? set
        : set with { Cases = set.Cases.Where(c => reach is null || reach(c)).Select(c => Shown(set, c)).Where(c => c is not null).Select(c => c!).ToList() };

    /// <summary>The case without the statuses left out: a case at one of them is not open on the dashboard, its other steps stay.</summary>
    private static TatDashboardCase? Shown(TatDashboardSet set, TatDashboardCase c)
    {
        if (set.Hidden.Count == 0) return c;
        var steps = c.Steps?.Where(s => s.Kind != TatDashboardStep.StatusKind || !set.Hidden.Contains((c.Module, s.Key))).ToList();
        return c.Open && set.Hidden.Contains((c.Module, c.Status)) ? MovedOn(c with { Steps = steps?.Where(s => s.Done).ToList() }) : c with { Steps = steps };
    }

    /// <summary>A case nobody in the view holds now: only its finished steps count (null when there are none).</summary>
    private static TatDashboardCase? MovedOn(TatDashboardCase c) => c.Steps is not { Count: > 0 } ? null
        : c with { Open = false, Days = 0, LateDays = null, StatusTatDays = null, TatDays = null, OwnerType = "", OwnerId = null, OwnerName = null, ClosedOn = null, ClosedWithin = null };

    /// <summary>The time from a case's start to its end: more than the viewer's own part.</summary>
    private static TatDashboardCase Part(TatDashboardCase c) => c with { Partial = true, EndTatDays = null, EndFrom = null, ClosedWithin = null };

    /// <summary>
    /// An open case as its holder has it: a non-conformance the unit answered counts from the answer, main's "documents pending" from the
    /// allotment to the agency (before that the unit or the ZED team had it).
    /// </summary>
    public static TatDashboardCase HeldSince(TatDashboardCase c, DateTime now)
    {
        var from = !c.Open ? null
            : c.OwnerType == TatDashboardOwners.Assessor && TatDashboardJourney.SharedWithUnit(c.Module, c.Status) ? c.RepliedOn
            : c.Module == TatDashboardData.Assessment && c.Status == "1" && c.OwnerType == TatDashboardOwners.Agency ? c.AllottedOn : null;
        if (from is not { } since || (now - since).TotalDays is var days && (days < 0 || days >= c.Days)) return c;
        // No lateness at all (a case that had ended once and was opened again): none for its holder either, as every other view.
        var late = c.LateDays is not null && c.StatusTatDays is { } t ? Math.Round(days - t, 2) : c.LateDays;
        return c with
        {
            Days = Math.Round(days, 1), LateDays = late,
            Steps = c.Steps?.Select(s => s.Done || s.Kind != TatDashboardStep.StatusKind ? s : s with { Days = Math.Round(days, 2), AgencyHeld = true }).ToList(),
        };
    }

    /// <summary>The TAT of the viewer's own part: the status's days, else the most delayed of its own running relations.</summary>
    private static TatDashboardCase OwnTime(TatDashboardCase c)
    {
        if (!c.Open || c.StatusTatDays is not null) return c;
        var run = c.Steps?.Where(s => s.Kind == TatDashboardStep.RelationKind && !s.Done && s.TatDays is not null).OrderByDescending(s => s.Days - s.TatDays!.Value).FirstOrDefault();
        return c with { TatDays = run?.TatDays, LateDays = run is null ? null : Math.Round(run.Days - run.TatDays!.Value, 2) };
    }

    /// <summary>The timed statuses a relation runs over: the one the case is at when it starts, up to the one it ends at.</summary>
    private static IReadOnlyList<string> Span(string module, TatDashboardStep s)
    {
        var points = module switch
        {
            TatDashboardData.Incentives => Tat.TatCatalog.Incentives,
            TatDashboardData.Handholding => Tat.TatCatalog.Handholding,
            TatDashboardData.Surveillance => Tat.TatCatalog.Surveillance,
            _ => Tat.TatCatalog.Assessment,
        };
        Tat.TatCatalog.Point? At(string? code) => points.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
        if (At(s.From) is not { } from || At(s.To) is not { } to) return [];
        var statuses = points.Where(p => p.IsStatus && !p.Final && p.Code != SchemeApplications.OnHold).OrderBy(p => p.Order).ToList();
        var start = from.IsStatus ? from.Order : statuses.LastOrDefault(p => p.Order <= from.Order)?.Order ?? from.Order;
        return statuses.Where(p => p.Order >= start && p.Order < to.Order).Select(p => p.Code).ToList();
    }

    /// <summary>The assessor's review of the unit's last answer to a non-conformance (desktop or site), when it is finished.</summary>
    private static TatDashboardStep? Review(TatDashboardCase c)
    {
        if (c.RepliedOn is not { } from || c.ReplyClosedOn is not { } to || to < from) return null;
        var nc = c.Steps?.Where(s => s.Kind == TatDashboardStep.StatusKind && s.Done && TatDashboardJourney.SharedWithUnit(c.Module, s.Key)).OrderByDescending(s => s.Order).FirstOrDefault();
        return nc is null ? null : nc with { Days = Math.Round((to - from).TotalDays, 2), EndedOn = to, AgencyHeld = true };
    }

    /// <summary>The part of the case a non-conformance belongs to: 4 the desktop assessor's, 14 the site assessor's.</summary>
    private static string ReviewSlot(string status) => status == "4" ? "desk" : "site";

    // ------------------------------------------------------------------ a person

    /// <summary>The site part of a case a co-assessor shares with the lead ("site" slot).</summary>
    private static bool IsCo(TatDashboardCase c, string me) => c.People?.CoAssessorIds.Contains(me, StringComparer.OrdinalIgnoreCase) == true;

    private static HashSet<string> SlotsOf(TatDashboardCase c, string me)
    {
        var slots = new HashSet<string>();
        if (c.Module != TatDashboardData.Handholding && Same(c.People?.DesktopAssessorId, me)) slots.Add("desk");
        if (Same(c.People?.SiteAssessorId, me) || IsCo(c, me)) slots.Add("site");
        return slots;
    }

    /// <summary>The person holds the open case now: it is the owner, or the site part it shares as co-assessor is running.</summary>
    private static bool Holds(TatDashboardCase c, string me) =>
        c.Open && (Same(c.OwnerId, me) || (IsCo(c, me) && IsPerson(c.OwnerType) && TatDashboardOwners.PersonSlot(c.Module, c.Status) == "site"));

    private static bool IsPerson(string ownerType) => ownerType is TatDashboardOwners.Assessor or TatDashboardOwners.Consultant or TatDashboardOwners.Officer;

    /// <summary>One person's own steps.</summary>
    public static TatDashboardSet ForPerson(TatDashboardSet set, string me)
    {
        var slots = new HashSet<string>();
        TatDashboardCase? Own(TatDashboardCase given)
        {
            var raw = HeldSince(given, set.GeneratedAt);
            var mine = SlotsOf(raw, me);
            var open = Holds(raw, me);
            if (mine.Count == 0 && !open) return null;
            slots.UnionWith(mine);
            bool Mine(TatDashboardStep s) => s.Kind == TatDashboardStep.RelationKind
                ? (s.Done || open) && Span(raw.Module, s) is { Count: > 0 } span && span.All(p => TatDashboardOwners.PersonSlot(raw.Module, p) is { } slot && mine.Contains(slot))
                : s.Done ? TatDashboardOwners.PersonSlot(raw.Module, s.Key) is { } own && mine.Contains(own) : open;
            var review = Review(raw) is { } r && mine.Contains(ReviewSlot(r.Key)) ? r : null;
            var steps = (raw.Steps ?? []).Where(Mine).Concat(review is null ? [] : [review])
                .Select(s => s with { AgencyId = null, AgencyName = null }).ToList();
            var c = Part(raw) with
            {
                Steps = steps, AgencyId = null, AgencyName = null, OnsiteAgencyId = null, OnsiteAgencyName = null, OwnerId = open ? me : null, OwnerName = null,
                AllottedOn = null, People = new TatCasePeople(null, null, null, null, raw.People?.NcCount ?? 0, raw.People?.Milestone),
            };
            return open ? Shown(set, OwnTime(c)) : MovedOn(Shown(set, c) ?? c with { Steps = [] });
        }
        var cases = set.Cases.Select(Own).Where(c => c is not null).Select(c => c!).ToList();
        return set with
        {
            Cases = cases,
            // The stages of the parts it has worked on (its answer to a non-conformance's reply too); a new login: every stage of its kind.
            Stages = (module, status, part) => part is null
                && (TatDashboardOwners.PersonSlot(module, status) is { } s ? slots.Count == 0 || slots.Contains(s)
                    : TatDashboardJourney.SharedWithUnit(module, status) && (slots.Count == 0 || slots.Contains(ReviewSlot(status)))),
        };
    }

    // ------------------------------------------------------------------ an agency or organisation

    private static readonly HashSet<string> OnsiteStatuses = new(StringComparer.OrdinalIgnoreCase)
        { SchemeApplications.OnsiteWithAgency, SchemeApplications.OnsiteWithAssessor, SchemeApplications.OnsiteVisit };

    /// <summary>The agency answerable for a stage of a case (an incentive's onsite stages and its quality check: the onsite agency, when there is one).</summary>
    public static string? AgencyOf(TatDashboardCase c, string status) =>
        c.Module == TatDashboardData.Incentives && c.OnsiteAgencyId is not null && (OnsiteStatuses.Contains(status) || status == SchemeApplications.Qc)
            ? c.OnsiteAgencyId : c.AgencyId;

    /// <summary>A stage no agency holds: the unit's, the ZED team's or the DFO's.</summary>
    private static bool Outside(string ownerType) => ownerType is TatDashboardOwners.Msme or TatDashboardOwners.OperationAdmin or TatDashboardOwners.Dfo;

    /// <summary>One agency's own steps and its people's; <paramref name="all"/>: the unit's and the ZED team's time on its cases too.</summary>
    /// <param name="heldOnly">The type's TAT choice "Own cases": the steps the agency itself holds, not its people's.</param>
    public static TatDashboardSet ForAgency(TatDashboardSet set, string me, bool heldOnly, bool all)
    {
        TatDashboardCase? Own(TatDashboardCase given)
        {
            var raw = HeldSince(given, set.GeneratedAt);
            var desk = Same(raw.AgencyId, me);
            var onsite = Same(raw.OnsiteAgencyId, me);
            if (!desk && !onsite) return null;
            // Declined by the agency: the ZED team allots it to another one.
            if (raw.Open && raw.OwnerType == TatDashboardOwners.OperationAdmin && raw.Module != TatDashboardData.Incentives) return null;
            var outside = Outside(raw.OwnerType);
            var open = raw.Open && (outside ? all : Same(AgencyOf(raw, raw.Status), me) && (all || !heldOnly || Same(raw.OwnerId, me)));
            bool Mine(TatDashboardStep s)
            {
                if (s.Kind == TatDashboardStep.RelationKind)
                    return all ? Same(s.AgencyId, me)
                        : (s.Done || open) && Span(raw.Module, s) is { Count: > 0 } span && span.All(p => TatDashboardOwners.StageOwner(raw.Module, p) is var o
                            && !Outside(o) && Same(AgencyOf(raw, p), me) && (!heldOnly || !IsPerson(o)));
                if (!s.Done) return open;
                var owner = TatDashboardOwners.StageOwner(raw.Module, s.Key);
                if (Outside(owner) || !s.AgencyHeld) return all;
                return Same(AgencyOf(raw, s.Key), me) && (all || !heldOnly || !IsPerson(owner));
            }
            var name = desk ? raw.AgencyName : raw.OnsiteAgencyName;
            var review = !all && !heldOnly ? Review(raw) : null;
            var steps = (raw.Steps ?? []).Where(Mine).Concat(review is null ? [] : [review]).Select(s => s with { AgencyId = me, AgencyName = name }).ToList();
            var people = raw.People;
            if (people is not null && raw.OnsiteAgencyId is not null && !(desk && onsite))   // the other agency's officer is not its colleague
                people = desk ? people with { SiteAssessorId = null, SiteAssessorName = null } : people with { DesktopAssessorId = null, DesktopAssessorName = null };
            var c = (all ? raw : Part(raw)) with { Steps = steps, AgencyId = me, AgencyName = name, OnsiteAgencyId = null, OnsiteAgencyName = null, People = people };
            if (open) return Shown(set, all ? c : OwnTime(c));
            if (raw.Open) return MovedOn(Shown(set, c) ?? c with { Steps = [] });
            return Shown(set, c);   // certified, completed, paid: one of its finished cases
        }
        var cases = set.Cases.Select(Own).Where(c => c is not null).Select(c => c!).ToList();
        return set with
        {
            Cases = cases,
            Stages = all ? null : (module, status, part) => part is not null ? part == TatDashboardOwners.Agency
                : !Outside(TatDashboardOwners.StageOwner(module, status)) || TatDashboardJourney.SharedWithUnit(module, status),
        };
    }

    // ------------------------------------------------------------------ the admin logins

    /// <summary>A Master Admin's or another admin login's reach within its scope (its states are the filter's); null = every case.</summary>
    public static Func<TatDashboardCase, bool>? ReachOf(LoginScope scope, IReadOnlySet<string>? units)
    {
        if (scope.OneSector is null && scope.Levels.Count == 0 && scope.Agencies.Count == 0) return null;
        return c => ScopeFilter.Has(units, c.ZedId)
            && (scope.AllowsAgency(c.AgencyId) || (c.OnsiteAgencyId is not null && scope.AllowsAgency(c.OnsiteAgencyId))
                // Its own agencies first: a case that waits for its ZED team to allot it is its own team's work.
                || (scope.OwnAgenciesOnly && c.Open && c.AgencyId is null && c.OwnerType is TatDashboardOwners.OperationAdmin or TatDashboardOwners.Msme))
            && (c.Module == TatDashboardData.Incentives || scope.AllowsLevel(c.Level));
    }
}
