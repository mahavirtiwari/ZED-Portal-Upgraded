using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>
/// Handholding Support page of a signed-in MSME. Port of MsmeController.HandholdingSupport (the view
/// Frontend/Msme/HandholdingSupport.cshtml) with GetConsultancyDetails (SP_CONSULTANCY_MSME_GET_DETAILS),
/// GetConsultancyStatusDetails (SP_CONSULTANCY_APP_MSME_STATUS) and AcceptMilestone
/// (SP_MONITORING_RA_APPLICANT_ACCEPTANCE). The data lives in ZED_CONSULTANT; the procedures are in the
/// main database. Paying for a milestone is <see cref="Payments.Consultancy.ConsultancyPaymentController"/>.
/// <para>
/// The legacy data actions took the ZED ID from the request when one was sent (and had no sign-in check),
/// and returned whole Msme / MsmeBasicInformation rows; here the ZED ID comes from the cookie and only
/// the columns the page shows are returned.
/// </para>
/// </summary>
[Route("api/msme/handholding")]
public sealed class HandholdingController(ISqlExecutor db, Handholding.MilestoneOtp otps, IPortalSettings settings, ILogger<HandholdingController> log) : MsmeApiController
{
    private static readonly string[] MsmeFields =
    [
        "ZedId", "EnterpriseName", "EnterpriseType", "EnterpriseTypee", "RegistrationType",
        "PUnitName", "PAddress", "PDistrictName", "PStateName", "PPin",
        "Activity", "TwoDigitActivity", "FourDigitActivity", "FiveDigitActivity", "PledgeOn",
        "IsSilverPaymentDone", "IsGoldPaymentDone", "IsZEDXPaymentDone", "IsCouponUsed",
    ];

    private static readonly string[] BasicInfoFields = ["UdyogAadharNo"];

    /// <summary>The status columns the page binds to (steppers, milestone panels, accept buttons).</summary>
    public static readonly string[] StatusFields =
    [
        "EnableSilver", "EnableGold", "EnableZEDX", "CertifiedLevel",
        "SilverStatus", "SilverStatus2", "SilverStatus3", "GoldStatus", "GoldStatus2", "GoldStatus3", "ZEDXStatus", "ZEDXStatus2", "ZEDXStatus3",
        "SilverStatusOfNc", "GoldStatusOfNc", "ZEDXStatusOfNc",
        "SilverStatusOfNc1", "SilverStatusOfNc2", "SilverStatusOfNc3", "GoldStatusOfNc1", "GoldStatusOfNc2", "GoldStatusOfNc3",
        "ZEDXStatusOfNc1", "ZEDXStatusOfNc2", "ZEDXStatusOfNc3",
        "MilestoneCompletionStatus1", "MilestoneCompletionStatus2", "MilestoneCompletionStatus3",
        "MilestoneCompletionStatusGold1", "MilestoneCompletionStatusGold2", "MilestoneCompletionStatusGold3",
        "MilestoneCompletionStatusZEDX1", "MilestoneCompletionStatusZEDX2", "MilestoneCompletionStatusZEDX3",
    ];

    public sealed record SummaryResponse(
        Dictionary<string, object?> Msme,
        Dictionary<string, object?> BasicInfo,
        Dictionary<string, object?> Status,
        IReadOnlyList<HandholdingEligibility.LevelState> Levels);

    [HttpGet]
    public async Task<ActionResult<SummaryResponse>> Get(CancellationToken ct)
    {
        var details = await db.QueryProcMultipleAsync("SP_CONSULTANCY_MSME_GET_DETAILS", new { ZedId, CertificationType = (string?)null }, ct);
        if (details[0].FirstOrDefault() is not { } msme)
            return Problem(title: "Handholding Support details are not available for this unit.", statusCode: StatusCodes.Status404NotFound);

        var status = await StatusAsync(ct);
        // ZED-X's payment mark is not a column of the legacy Msme row: from the status (ZED-X payments made).
        var msmeRow = new Dictionary<string, object?>(msme, StringComparer.OrdinalIgnoreCase)
        {
            ["IsZEDXPaymentDone"] = status is not null && status.TryGetValue("IsZEDXPaymentDone", out var z) ? z : 0,
        };
        return new SummaryResponse(
            Pick(msmeRow, MsmeFields),
            Pick(details[1].FirstOrDefault(), BasicInfoFields),
            Pick(status, StatusFields),
            HandholdingEligibility.Levels.Select(l => HandholdingEligibility.Evaluate(status, l)).ToList());
    }

    /// <summary>The milestone's accept / reject screen: whether it waits for the unit, where the OTP goes and the reasons to tick.</summary>
    public sealed record MilestoneView(string Certification, string LevelName, int Milestone, string MilestoneName, bool Waiting,
        string? OtpEmail, IReadOnlyList<MilestoneRejectionReason> Reasons, int MaxRemarks);

    /// <summary>
    /// 2026-12-16 (the user: "For the acceptance and rejection, click will route to the new screen where applicant have to enter OTP"):
    /// what the screen shows (the reasons only those the Admin has switched on, in the Admin's order).
    /// </summary>
    [HttpGet("milestone/{certification}/{milestone:int}")]
    public async Task<ActionResult<MilestoneView>> Milestone(string certification, int milestone, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level || milestone is < 1 or > HandholdingEligibility.Milestones)
            return this.Problem400("Invalid milestone.");
        var status = await StatusAsync(ct);
        var waiting = HandholdingEligibility.Int(status, HandholdingEligibility.CompletionColumn(level, milestone)) == HandholdingEligibility.AwaitingAcceptance;
        var reasons = (await MilestoneRejectionReasons.LoadAsync(settings, ct)).Where(r => r.Active).ToList();
        return new MilestoneView(level, HandholdingEligibility.Display(level), milestone, HandholdingEligibility.MilestoneName(milestone), waiting,
            await otps.AddressAsync(ZedId, ct), reasons, MilestoneRejectionReasons.MaxRemarks);
    }

    public sealed record OtpRequest(string? Certification, int Milestone, string? Action);

    public sealed record OtpResponse(string Message, string SentTo);

    /// <summary>Mails the OTP for accepting or rejecting the milestone to the unit's contact e-mail (<see cref="MilestoneOtp"/>).</summary>
    [HttpPost("milestone-otp")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<OtpResponse>> SendMilestoneOtp(OtpRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(req.Certification) is not { } level || req.Milestone is < 1 or > HandholdingEligibility.Milestones ||
            Handholding.MilestoneOtp.Canonical(req.Action) is not { } action)
            return this.Problem400("Invalid milestone.");
        var r = await otps.SendAsync(ZedId, level, req.Milestone, action, ct);
        return r.Error is not null ? this.Problem400(r.Error) : new OtpResponse($"OTP sent to {r.SentTo}.", r.SentTo!);
    }

    public sealed record AcceptRequest(string? Certification, int Milestone, string? Otp);

    /// <summary>"ACCEPT MILESTONE n": what was done and where the page goes (Next: Completed, Started or Pay with NextMilestone).</summary>
    public sealed record AcceptResponse(string Message, string Next, int? NextMilestone);

    /// <summary>
    /// "ACCEPT MILESTONE n" (Msme/AcceptMilestone), <see cref="HandholdingAcceptance"/>: the signed-in unit's milestone that waits for
    /// acceptance (status 16) becomes accepted (100); the old page posted an empty ZED ID and level, here the button's level and
    /// milestone must be the one waiting. 2026-11-21: one payment for all milestones starts the next milestone at once; else the page
    /// opens the next milestone's payment (Next "Pay"). 2026-12-16: only with the OTP mailed for it (<see cref="MilestoneOtp"/>).
    /// </summary>
    [HttpPost("accept-milestone")]
    [MsmeEditAudit("Handholding: milestone accepted")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<AcceptResponse>> AcceptMilestone(AcceptRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(req.Certification) is not { } level || req.Milestone is < 1 or > HandholdingEligibility.Milestones)
            return this.Problem400("Invalid milestone.");
        if (await otps.VerifyAsync(ZedId, level, req.Milestone, Handholding.MilestoneOtp.Accept, req.Otp, ct) is { } wrong)
            return this.Problem400(wrong);
        var r = await HandholdingAcceptance.AcceptAsync(db, HttpContext.RequestServices, ZedId, level, req.Milestone, log, ct);
        return r.Error is not null ? this.Problem400(r.Error) : new AcceptResponse(r.Message, r.Next.ToString(), r.NextMilestone);
    }

    public sealed record RejectRequest(string? Certification, int Milestone, IReadOnlyList<string>? ReasonIds, string? Remarks, string? Otp);

    /// <summary>
    /// "REJECT MILESTONE n" (2026-12-16, <see cref="HandholdingRejection"/>): one or more of the Admin's reasons, a remark and the OTP
    /// mailed for it; the milestone goes back to the Consultant Organisation's quality check. The reasons and remark are checked
    /// before the OTP, so a mistake there does not use the OTP up.
    /// </summary>
    [HttpPost("reject-milestone")]
    [MsmeEditAudit("Handholding: milestone rejected")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<MessageResponse>> RejectMilestone(RejectRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(req.Certification) is not { } level || req.Milestone is < 1 or > HandholdingEligibility.Milestones)
            return this.Problem400("Invalid milestone.");
        if (MilestoneRejectionReasons.Pick(await MilestoneRejectionReasons.LoadAsync(settings, ct), req.ReasonIds) is not { } reasons)
            return this.Problem400("Please tick at least one reason from the list.");
        if (!MilestoneRejectionReasons.TryRemarks(req.Remarks, out var remarks, out var remarkError))
            return this.Problem400(remarkError!);
        if (await otps.VerifyAsync(ZedId, level, req.Milestone, Handholding.MilestoneOtp.Reject, req.Otp, ct) is { } wrong)
            return this.Problem400(wrong);
        var r = await HandholdingRejection.RejectAsync(HttpContext.RequestServices, db, ZedId, level, req.Milestone, reasons, remarks, log, ct);
        return r.Error is not null ? this.Problem400(r.Error) : new MessageResponse(r.Message);
    }

    private async Task<IDictionary<string, object?>?> StatusAsync(CancellationToken ct) =>
        await HandholdingEligibility.StatusAsync(db, ZedId, log, ct);

    private static Dictionary<string, object?> Pick(IDictionary<string, object?>? row, string[] fields) =>
        fields.ToDictionary(f => f, f => row is not null && row.TryGetValue(f, out var v) && v is not DBNull ? v : null);
}
