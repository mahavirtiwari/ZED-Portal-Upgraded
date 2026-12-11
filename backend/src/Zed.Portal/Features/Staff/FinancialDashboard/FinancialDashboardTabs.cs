using Zed.Core.Http;
using static Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): the Financial dashboard's module tabs.
/// <list type="bullet">
/// <item><see cref="Certification"/>: the ZED Certification fee subsidy (and the payouts of main's agencies).</item>
/// <item><see cref="Handholding"/>: the Handholding fee subsidy (and the consultant organisations' payouts).</item>
/// <item><see cref="Surveillance"/>: the Surveillance fee subsidy (and the payouts of the surveillance agencies).</item>
/// <item><see cref="Incentives"/>: Financial Assistance, Technology upgradation (TU) and every incentive scheme.</item>
/// </list>
/// "All modules" (<see cref="AllTab"/>) is the combined view, offered to a login with two tabs or more. Pure: no database here.
/// </summary>
public static class FinancialDashboardTabs
{
    public const string Certification = "certification";
    public const string Handholding = "handholding";
    public const string Surveillance = "surveillance";
    public const string Incentives = "incentives";
    public const string AllTab = "all";

    public static readonly IReadOnlyList<string> All = [Certification, Handholding, Surveillance, Incentives];

    /// <summary>The tabs a module shows on (the agency payouts on both Certification and Surveillance, split by their portal).</summary>
    public static IReadOnlyList<string> OfModule(string module) => module switch
    {
        FeeAssessment => [Certification],
        FeeHandholding or PayoutConsultant => [Handholding],
        FeeSurveillance => [Surveillance],
        PayoutAgency => [Certification, Surveillance],
        _ => [Incentives],   // Financial Assistance, TU and the schemes ("scheme:...")
    };

    /// <summary>The tab of one amount: an agency payout's by the portal it was read from.</summary>
    public static string Of(FinEntry e) =>
        e.Module == PayoutAgency ? (e.Source == PortalSystem.Surveillance ? Surveillance : Certification) : OfModule(e.Module)[0];

    /// <summary>The kinds of module (chart colours) the tabs hold, in their fixed order.</summary>
    public static IReadOnlyList<string> KindsOf(IReadOnlyCollection<string> tabs) =>
        Kinds.Where(k => k is Subsidy or Payout ? tabs.Any(t => t != Incentives) : tabs.Contains(Incentives)).ToList();

    /// <summary>The tabs in their fixed order, unknown keys dropped.</summary>
    public static IReadOnlyList<string> Ordered(IEnumerable<string> tabs)
    {
        var set = tabs.Select(t => t.Trim().ToLowerInvariant()).ToHashSet();
        return All.Where(set.Contains).ToList();
    }

    // ---- the per-tab ticks (Dashboard Admin: dbo.Users.ScreenAccess; Ministry and MSME DFO: dbo.Users.DashboardAccess) ----

    /// <summary>The screen key of a tab ("financial-handholding"), stored as "main:financial-handholding".</summary>
    public static string ScreenKey(string tab) => "financial-" + tab;

    public static string Stored(string tab) => "main:" + ScreenKey(tab);

    /// <summary>Stored when the Admin ticked no tab for a Ministry login or an MSME DFO (NULL means "never set": every tab).</summary>
    public const string StoredNone = "main:financial-none";

    /// <summary>
    /// The tabs of stored ticks: null (never set) = every tab; the old single "main:financial" tick (before the split) = every tab;
    /// else the ticked "main:financial-{tab}".
    /// </summary>
    public static IReadOnlyList<string> FromStored(string? stored)
    {
        var ticks = Zed.Core.Security.DashboardScreens.Parse(stored);
        if (ticks is null || ticks.Contains("main:" + Zed.Core.Security.DashboardScreens.Financial)) return All;
        return All.Where(t => ticks.Contains(Stored(t))).ToList();
    }

    /// <summary>The value to store for the ticked tabs (never null, so "none ticked" stays none).</summary>
    public static string ToStored(IEnumerable<string> tabs)
    {
        var ordered = Ordered(tabs);
        return ordered.Count == 0 ? StoredNone : string.Join(',', ordered.Select(Stored));
    }
}
