using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.SubUsers;

namespace Zed.Portal.Features.Staff.Quality;

/// <summary>
/// 2026-12-22 (the user, on Quality Observations: "Here I am not able to see the assessment detail of the listed case… This will also be
/// applicable for operation admin and assessment agencies. In case of open cases at the assessor level, he can see, but after completion,
/// in completed, only he can see the observations, not the assessment detail"): the case's assessment details page(s) each row of the list
/// (and its side panel) links to, worked out on the server for the signed-in login. Only a page the login can open: the same rule as the
/// details APIs (<see cref="CertificationRecord.CanView"/>, a sub-user's ticks through <see cref="SubUserPermissions"/>), and an assessor
/// only while its own part of the case is open (the inverse of its Completed list, AssessmentResultsController.Assessor), never after.
/// <list type="bullet">
/// <item>Main and Surveillance: the desktop details (da-details) when the case has a desktop part, the site details (sa-details) when it has a
/// site part (remote or onsite) and has reached it (status 8 on; a remote / onsite only case at once). A case with both offers both.</item>
/// <item>Consultancy: the handholding milestone page, for the Master Admin and the consultant organisation (not for a consultant).</item>
/// </list>
/// </summary>
public static class QualityCaseLinks
{
    public const string Desktop = "Desktop", Site = "Site", Milestone = "Milestone";

    /// <summary>A details page: its kind (Desktop / Site / Milestone) and the page's route.</summary>
    public sealed record DetailsLink(string Kind, string Route);

    /// <summary>
    /// One case of the list: its flow (Desktop, DesktopRemote, DesktopOnsite, Remote, Onsite; null on Consultancy), its status
    /// (MsmeCertifications.CertificationStatus) and the details pages this login may open (none: no link).
    /// </summary>
    public sealed record CaseDetails(string? Flow, int Status, IReadOnlyList<DetailsLink> Links);

    /// <summary>The desktop part's statuses while it is open: allotted, under verification, its NC round.</summary>
    private static readonly int[] DesktopOpen = [2, 3, 4];

    /// <summary>The site part's statuses while it is open: scheduled, in progress, submitted, its NC round (15 on: the agency's, done).</summary>
    private static readonly int[] SiteOpen = [8, 9, 10, 11, 12, 13, 14];

    public static string DesktopRoute(string zedId, string level) => $"/staff/assessment/da-details/{Esc(zedId)}/{Esc(level)}";
    public static string SiteRoute(string zedId, string level) => $"/staff/assessment/sa-details/{Esc(zedId)}/{Esc(level)}";
    public static string MilestoneRoute(string zedId, string level) => $"/staff/consultancy/milestones/{Esc(zedId)}/{Esc(level)}";

    /// <summary>The API each page reads first (what a sub-user's ticks must cover).</summary>
    public static string ApiOf(string kind, string zedId, string level) => kind switch
    {
        Desktop => $"/api/staff/assessment/da/{zedId}/{level}",
        Site => $"/api/staff/site-review/{zedId}/{level}",
        _ => $"/api/consultancy/milestones/{zedId}/{level}",
    };

    private static string Esc(string value) => Uri.EscapeDataString(value);

    /// <summary>The flow has a desktop part.</summary>
    public static bool HasDesktop(string flow) => flow is LevelFlows.Desktop or LevelFlows.DesktopRemote or LevelFlows.DesktopOnsite;

    /// <summary>
    /// The site review page serves the case (as SiteReviewController's CaseSiteLevelAsync): a site level, or a case whose stored flow is
    /// not Desktop only.
    /// </summary>
    public static bool SiteServed(CertificationRecord r, string level) =>
        !LevelRegistry.IsDesktop(level) || CaseFlows.Stored(r.AssessmentFlow) is { } f && f != LevelFlows.Desktop;

    /// <summary>
    /// The details pages of the case <paramref name="r"/> (level <paramref name="level"/>, flow <paramref name="flow"/>: the case's own,
    /// else its level's) that <paramref name="user"/> may open. <paramref name="coSubmitted"/>: the user, the case's co-assessor, made its own
    /// "Final Submit" in the assessor app (its site part is done). <paramref name="apiAllowed"/>: a sub-user's ticks cover the page's API.
    /// </summary>
    public static IReadOnlyList<DetailsLink> For(PortalSystem system, ZedUser user, CertificationRecord r, string level, string flow,
        bool coSubmitted, Func<string, bool> apiAllowed)
    {
        if (!r.CanView(user)) return [];
        var zedId = r.ZedId?.Trim() ?? "";
        if (zedId.Length == 0) return [];
        var role = (UserRole)user.RoleId;
        if (role is not (UserRole.MasterAdmin or UserRole.Agency or UserRole.DesktopAssessor)) return [];
        var links = new List<DetailsLink>();

        if (system == PortalSystem.Consultancy)
        {
            // A consultant's milestone lists open its own pages; here only the ZED team's and the consultant organisation's.
            if (role != UserRole.DesktopAssessor) links.Add(new DetailsLink(Milestone, MilestoneRoute(zedId, level)));
        }
        else
        {
            var desktopOnly = system == PortalSystem.Surveillance ? r.SurveillanceDesktop : flow == LevelFlows.Desktop;
            var hasDesktop = system == PortalSystem.Surveillance ? r.SurveillanceDesktop : HasDesktop(flow);
            var siteReached = !hasDesktop || r.Status is >= 8 and not 99;
            var assessor = role == UserRole.DesktopAssessor;
            if (hasDesktop && (!assessor || DesktopPartOpen(r, user.UserId)))
                links.Add(new DetailsLink(Desktop, DesktopRoute(zedId, level)));
            if (!desktopOnly && siteReached && SiteServed(r, level) && (!assessor || SitePartOpen(r, user.UserId, coSubmitted)))
                links.Add(new DetailsLink(Site, SiteRoute(zedId, level)));
        }
        return links.Where(l => apiAllowed(ApiOf(l.Kind, zedId, level))).ToList();
    }

    /// <summary>The assessor's desktop part is open: its desktop assessor (not refused), the desktop verification or its NC not final-submitted.</summary>
    public static bool DesktopPartOpen(CertificationRecord r, string userId) =>
        Same(r.DesktopAssessorId, userId) && string.IsNullOrWhiteSpace(r.DesktopReasonForRejection) && DesktopOpen.Contains(r.Status);

    /// <summary>
    /// The assessor's site part is open: its lead or co-assessor, the visit not yet final-submitted to the agency (15 on), and for a
    /// co-assessor not after its own app final submit (outside the site NC round), as the Completed list counts it done.
    /// </summary>
    public static bool SitePartOpen(CertificationRecord r, string userId, bool coSubmitted)
    {
        var lead = Same(r.SiteAssessorId, userId);
        var co = CertificationRecord.InList(r.CoAssessorId, userId);
        if (!(lead || co) || !SiteOpen.Contains(r.Status)) return false;
        return lead || !coSubmitted || r.Status == 14;
    }

    /// <summary>The links of a sub-user: only those its ticks (or the always readable calls) cover; every link for any other login.</summary>
    public static Func<string, bool> ApiFilter(ZedUser user, string? permissions, PortalSystem system)
    {
        if (!user.IsSubUser) return _ => true;
        var granted = SubUserPermissions.Granted(permissions, user.RoleId, user.SubRoles ?? [], system);
        return path => SubUserPermissions.AlwaysReadable("GET", path) || SubUserPermissions.Covers(granted, path);
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
