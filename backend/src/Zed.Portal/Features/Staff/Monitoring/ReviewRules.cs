using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>Which review page an action comes from: the desktop assessment (DaDetails) or the site assessment (SaDetails).</summary>
public enum ReviewStage { Desktop, Site }

/// <summary>Agency / master-admin actions available on a review page right now.</summary>
public sealed record ReviewActions(
    bool EditRemarks,   // agency remarks on the assessor's findings (and OFI comments / meeting remarks on the SA page)
    bool FinalSubmit,   // agency final submit: completes the desktop verification (and certifies Bronze) or certifies Silver/Gold
    bool SendBack,      // back to the assessor (quality check) or, from a rejection, back into the last NC round
    bool Reject)        // the agency or the Master Admin confirms the rejection of a unit that failed its NCs
{
    public static readonly ReviewActions None = new(false, false, false, false);

    public bool Any => EditRemarks || FinalSubmit || SendBack || Reject;

    /// <summary>
    /// 2026-12-22 (the user: no rejection until the observation is cleared): with <see cref="Reject"/>, the ZED team's open major /
    /// critical observations that hold it (<see cref="Quality.QualityObservations.RejectionHeldMessage"/>); the page shows Reject
    /// disabled with that line. 0 when none (or not counted: the server then refuses the Reject itself).
    /// </summary>
    public int RejectHeld { get; init; }

    /// <summary>The actions with <see cref="RejectHeld"/> counted when Reject is offered.</summary>
    public async Task<ReviewActions> WithRejectHoldAsync(Zed.Core.Data.ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct) =>
        Reject ? this with { RejectHeld = await Quality.QualityObservations.BlockingAsync(db, zedId, level, log, ct) ?? 0 } : this;
}

/// <summary>
/// The review rules of the old DaDetails / SaDetails pages, enforced on the server. The old
/// MonitoringController actions only required a sign-in (any role, MSMEs included, any ZED ID); the
/// pages merely hid the buttons. Here an action is allowed only to the role, sub-role and record state
/// for which the page showed its button:
/// <list type="bullet">
/// <item>Desktop (DaDetails): the allotted agency (DesktopVerification) at status 5 (quality check):
/// edit remarks, final submit, send back. At status 7 (failed NCs, a desktop-only case): reject and send
/// back.</item>
/// <item>Site (SaDetails, Silver/Gold): the allotted agency (SiteVerification) at status 15: edit remarks
/// and OFI comments, final submit, send back. At status 17 (NcCount rounds + 1): send back and reject.</item>
/// <item>The Master Admin at status 7 / 17: reject as the agency does, and send back when the rejection was automatic
/// (IsAutoReject: the NC's date passed). 2027-01-02 (rule 84, the user: "Agency can send that. Also, master admin can also.
/// However, please also put reject option similar to the agency in master admin too. Please implement the same in surveillance
/// assessment also"): an automatic partial rejection can be sent back by both at every stage and level (the desktop's only the
/// Master Admin could before), and the Master Admin rejects too.</item>
/// </list>
/// ZED_SURVEILLANCE uses the same status numbers (its send-back procedure accepts 5/15 and 7/17 with NcCount 6, the
/// final submits set 6/16, the rejection 99), so these rules serve the Surveillance host unchanged. Handholding
/// milestones (ZED_CONSULTANT) follow their own rules in Consultancy/Milestones.
/// </summary>
public static class ReviewRules
{
    public const int DesktopQualityCheck = 5;
    public const int DesktopRejected = 7;
    public const int SiteQualityCheck = 15;
    public const int SiteRejected = 17;

    /// <summary>The highest NcCount of a partial rejection: 6, the legacy "past the NC rounds" marker the closure job writes.</summary>
    public const int RejectedNcCount = 6;

    /// <summary>
    /// 2026-11-27 (workflow review): a rejection after the NC rounds. The final submits set NcCount to the level's rounds + 1
    /// (Admin → Certification Levels, 1-5 rounds: 2 to 6; migration 0086) and the closure job to 6, so a level with fewer than 5
    /// rounds was never offered Reject or Send back (both refused) and waited for the 15-day automatic rejection.
    /// 2026-12-17 (migration 0197): NC 1 counts too (rows that 0197's first version kept at their last round, a level with one
    /// round); migration 0198 keeps NcCount 6 as the partial rejection marker, the round read from the Nc{n}Status flags.
    /// </summary>
    public static bool IsRejectedRound(int? nc) => nc is >= 1 and <= RejectedNcCount;

    public static ReviewActions For(ZedUser user, CertificationRecord r, ReviewStage stage)
    {
        // 2026-11-08: a V4 level assessed at the desktop only has no site stage either.
        // 2026-11-27: the case's own flow (taken at its final submit, migration 0117), else its level's.
        var desktopOnly = r.DesktopOnly;
        var auto = r.IsAutoReject == true;
        var agency = IsAllottedAgency(user, r) &&
                     user.HasSubRole(stage == ReviewStage.Desktop ? SubRoles.DesktopVerification : SubRoles.SiteVerification);
        var master = user.RoleId == (int)UserRole.MasterAdmin;

        if (stage == ReviewStage.Desktop)
        {
            if (r.Status == DesktopQualityCheck)
                return agency ? new ReviewActions(true, true, true, false) : ReviewActions.None;
            // 2026-11-15: every desktop-only level (Silver / Gold too) can be rejected at the desktop, as Bronze always could.
            // 2026-12-18 (the user: "whatever admin login said"): by the case's flow only, Bronze included (a Bronze case with a
            // visit is rejected at the visit, 17; old Bronze cases had their flow stored as Desktop by migration 0117).
            if (r.Status == DesktopRejected && desktopOnly && IsRejectedRound(r.Nc))
                return new ReviewActions(false, false, agency || (master && auto), agency || master);
            return ReviewActions.None;
        }

        if (desktopOnly) return ReviewActions.None;
        if (r.Status == SiteQualityCheck)
            return agency ? new ReviewActions(true, true, true, false) : ReviewActions.None;
        if (r.Status == SiteRejected && IsRejectedRound(r.Nc))
            return new ReviewActions(false, false, agency || (master && auto), agency || master);
        return ReviewActions.None;
    }

    /// <summary>The stage whose rules apply to a record in its current status (null when no review is pending).</summary>
    public static ReviewStage? StageOf(CertificationRecord r) => r.Status switch
    {
        DesktopQualityCheck or DesktopRejected => ReviewStage.Desktop,
        SiteQualityCheck or SiteRejected => ReviewStage.Site,
        _ => null,
    };

    public static bool IsAllottedAgency(ZedUser user, CertificationRecord r) =>
        user.RoleId == (int)UserRole.Agency && !string.IsNullOrEmpty(r.CertificationBodyUserId) &&
        string.Equals(r.CertificationBodyUserId.Trim(), user.UserId, StringComparison.OrdinalIgnoreCase);
}
