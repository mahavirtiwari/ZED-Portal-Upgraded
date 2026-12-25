using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// One stage of a case measured against the Admin's TAT: a status the case went through (Kind "status", Key the status code) or a
/// relation (Kind "relation", Key the relation's name, as one relation may have a row per level). <see cref="Done"/>: the stage has
/// ended (its end recorded); otherwise it is still running and <see cref="Days"/> counts until now.
/// </summary>
/// <param name="TatDays">The days the Admin allows for it at the case's level (null = no TAT for this status at this level).</param>
/// <param name="AgencyId">The agency answerable for the stage (assessment agency, consulting organisation, incentive agency).</param>
/// <param name="AgencyHeld">False for a stage the unit holds (non-conformance reply, correction, deliverables): not an agency check.</param>
public sealed record TatDashboardStep(string Kind, string Key, string Name, int Order, double Days, int? TatDays, bool Done, DateTime? EndedOn,
    string? AgencyId, string? AgencyName, bool AgencyHeld = true)
{
    public const string StatusKind = "status";
    public const string RelationKind = "relation";

    /// <summary>2026-12-25: a relation's two points (to know whose time it measures, <see cref="TatDashboardView"/>).</summary>
    public string? From { get; init; }
    public string? To { get; init; }

    /// <summary>Took (or has taken so far) longer than its TAT.</summary>
    public bool Late => TatDays is { } t && Days > t;
}

/// <summary>
/// 2026-12-05 (TAT console views): the stages of one case as the portal records them (<see cref="TatCase.Reached"/>), for the
/// completed-step performance, the stage review and the agency ranking.
/// <para>
/// A status is measured from the date the case reached it to the date it reached the next status recorded after it, only when every
/// status between the two keeps a date of its own (a status without one, e.g. "Desktop assessment in progress", may have been passed
/// unseen, so the time would not be the status's own). Such statuses show only while a case is at them (running) and through the
/// Admin's relations. A relation is measured from the date its start point was reached to the date its end point was reached.
/// </para>
/// </summary>
public static class TatDashboardSteps
{
    /// <summary>Statuses the unit holds (its reply or correction): the agency is not answerable for their time.</summary>
    public static bool HeldByUnit(string module, string status) => module switch
    {
        TatDashboardData.Handholding => status == "16",
        TatDashboardData.Incentives => status == SchemeApplications.Correction,
        _ => status is "4" or "14",
    };

    /// <summary>Statuses that never stop a measurement although they keep no date (a hold outside the normal path).</summary>
    private static bool Exceptional(string module, string status) => module == TatDashboardData.Incentives && status == SchemeApplications.OnHold;

    /// <summary>A status whose date is recorded when a case reaches it (its own sources; the first NC through Nc1Raised).</summary>
    public static bool Dated(string module, TatCatalog.Point p) =>
        p.Sources.Count > 0 || (module is TatDashboardData.Assessment or TatDashboardData.Surveillance && p.Code is "4" or "14");

    /// <param name="points">The module's catalog (<see cref="TatCatalog.For"/> or <see cref="TatCatalog.Incentives"/>).</param>
    /// <param name="open">The case is still open (its current status is running).</param>
    /// <param name="agency">The agency of the case, by the point's track (site = an incentive's onsite agency).</param>
    public static List<TatDashboardStep> Of(string module, IReadOnlyList<TatCatalog.Point> points, TatCase c, TatRules rules, bool open, DateTime now,
        Func<string?, (string? Id, string? Name)> agency)
    {
        var steps = new List<TatDashboardStep>();
        var statuses = points.Where(p => p.IsStatus).OrderBy(p => p.Order).ToList();
        for (var i = 0; i < statuses.Count; i++)
        {
            var s = statuses[i];
            if (s.Final || !c.Reached.TryGetValue(s.Code, out var start)) continue;
            DateTime? end = null;
            var blocked = false;
            for (var j = i + 1; j < statuses.Count; j++)
            {
                var p = statuses[j];
                if (c.Reached.TryGetValue(p.Code, out var d) && d >= start) { end = d; break; }
                if (!p.Final && !Dated(module, p) && !Exceptional(module, p.Code)) blocked = true;
            }
            var (id, name) = agency(s.Track);
            var held = !HeldByUnit(module, s.Code);
            var days = rules.DaysFor(c.Level, s.Code, c.Milestone);   // 0167: the handholding milestone's own days first
            if (end is { } e)
            {
                if (!blocked) steps.Add(new(TatDashboardStep.StatusKind, s.Code, s.Name, s.Order, Days(start, e), days, true, e, id, name, held));
            }
            else if (open && string.Equals(c.Status, s.Code, StringComparison.OrdinalIgnoreCase))
            {
                steps.Add(new(TatDashboardStep.StatusKind, s.Code, s.Name, s.Order, Days(start, now), days, false, null, id, name, held));
            }
        }

        foreach (var r in rules.RelationsFor(c.Level))
        {
            if (!c.Reached.TryGetValue(r.FromStatus, out var start)) continue;
            var from = points.FirstOrDefault(p => string.Equals(p.Code, r.FromStatus, StringComparison.OrdinalIgnoreCase));
            var (id, name) = agency(from?.Track);
            var order = 1000 + r.SortOrder;
            if (c.Reached.TryGetValue(r.ToStatus, out var end) && end >= start)
                steps.Add(new(TatDashboardStep.RelationKind, r.Name, r.Name, order, Days(start, end), r.Days, true, end, id, name) { From = r.FromStatus, To = r.ToStatus });
            else if (open && !(c.Passed?.Contains(r.ToStatus, StringComparer.OrdinalIgnoreCase) ?? false)
                     && !string.Equals(c.Status, r.ToStatus, StringComparison.OrdinalIgnoreCase))
                steps.Add(new(TatDashboardStep.RelationKind, r.Name, r.Name, order, Days(start, now), r.Days, false, null, id, name) { From = r.FromStatus, To = r.ToStatus });
        }
        return steps;
    }

    private static double Days(DateTime from, DateTime to) => Math.Round(Math.Max(0, (to - from).TotalDays), 2);

    /// <summary>The point of the module whose reaching is the agency's allotment (the start of "allotment to certificate").</summary>
    public static string AllotmentPoint(string module) => module switch
    {
        TatDashboardData.Surveillance => "1",
        TatDashboardData.Handholding => "8",
        TatDashboardData.Incentives => SchemeApplications.WithAgency,
        _ => "agency",
    };

    /// <summary>When the case was allotted to its agency (Assessment: the allotment history line, else the desktop scheduling).</summary>
    public static DateTime? AllottedOn(string module, TatCase c)
    {
        if (c.Reached.TryGetValue(AllotmentPoint(module), out var on)) return on;
        return module == TatDashboardData.Assessment && c.Reached.TryGetValue("2", out var desk) ? desk : null;
    }

    /// <summary>The case has reached its site assessment (a site point reached or a status from the site scheduling on).</summary>
    public static bool SiteStarted(IReadOnlyList<TatCatalog.Point> points, TatCase c) =>
        points.Any(p => p.Track == TatCatalog.Site && p.Order >= 80 && c.Reached.ContainsKey(p.Code))
        || (points.FirstOrDefault(p => p.Code == c.Status) is { } now && now.Order >= 80);
}
