using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Core.Security;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Portal.Features.Payments.Consultancy;

/// <summary>
/// Paying for the next Handholding Support milestone of Silver or Gold. Port of the payment steps of
/// Frontend/Msme/HandholdingSupport.cshtml (disclaimer, instructions, options, summary, PAN pop-up) with
/// MsmeController.GetConsultancyPaymentDetails / GetUdyam / UpdateUdyamDetails / ValidateGstinProtean /
/// UpdatePan and ConsultancyPayController.Complete / SubmitZeroPaymentDetails. Same model as
/// <see cref="SurveillancePaymentController"/>.
/// <para>
/// The browser only sends choices (GSTIN, TDS, reward). The milestone, the fee row, the amount, the order
/// id, the zero-amount decision and the ZED ID are decided here. The MVC actions took the fee row id
/// (PaymentRefId) from the browser (Complete used it to look up the amount), never checked that the
/// previous milestone was accepted, and SubmitZeroPaymentDetails took the ZED ID from the body when there
/// was no session (only a Referer check otherwise).
/// </para>
/// <para>
/// Eligibility (every call): <see cref="HandholdingEligibility"/> from SP_CONSULTANCY_APP_MSME_STATUS, and
/// SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS must return a fee row for the milestone due (it returns nothing
/// while a milestone is in progress).
/// </para>
/// </summary>
[Route("api/msme/consultancy-payments")]
public sealed class ConsultancyPaymentController(
    ISqlExecutor db,
    IUdyamClient udyam,
    IGstinVerifier gstinVerifier,
    IDistributedCache cache,
    IOptions<CcAvenueOptions> ccavenue,
    IOptions<PortalOptions> portal,
    PanCorrectionNotice panNotice,
    ILogger<ConsultancyPaymentController> log) : MsmeApiController
{
    public const string ResponsePath = "/api/payments/ccavenue/consultancy-response";
    private const string NoFees = "Fee details are not available for this milestone.";

    // ----- status -----

    [HttpGet("{certification}/status")]
    public async Task<ActionResult<HandholdingEligibility.LevelState>> Status(string certification, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level) return this.Problem400("Invalid certification.");
        return HandholdingEligibility.Evaluate(await StatusRowAsync(db, ZedId, ct), level);
    }

    // ----- options -----

    public sealed record OptionsResponse(
        string Certification,
        int Milestone,
        Dictionary<string, object?>? WithReward,
        Dictionary<string, object?> WithoutReward,
        bool RewardAvailable,
        string? UdyamPan,
        bool StateSubsidy,
        bool CoversAllMilestones = false,
        bool PaidAtMilestone1 = false)
    {
        /// <summary>False while the joining reward is not for this unit: switched off or outside its dates (Admin), or 1 year after its registration.</summary>
        public bool JoiningRewardOn { get; init; } = true;

        /// <summary>2026-12-23: the state the unit's GSTIN has to start with; null when the unit's state is not known.</summary>
        public GstState? GstState { get; init; }
    }

    private static readonly string[] FeeFields =
    [
        "Total", "Coupon", "TotalAfterCoupon", "SubsidyLabel", "Subsidy", "StateSubsidyLabel", "StateName", "StateContributionAfterSubsidy",
        "ApplicantContributionAfterSubsidy", "SubsidyAmount", "GstAfterSubsidy", "Tds15", "Tds75", "NetPaybleTds15", "NetPaybleTds75",
    ];

    /// <summary>
    /// Fee summary for the milestone due. First refreshes the enterprise type from the Udyam service
    /// (the fee depends on it), as the old page did after the instructions step (PaymentModule "ZED CONSULTANCY").
    /// </summary>
    [HttpGet("{certification}/options")]
    public async Task<ActionResult<OptionsResponse>> Options(string certification, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level) return this.Problem400("Invalid certification.");
        var state = HandholdingEligibility.Evaluate(await StatusRowAsync(db, ZedId, ct), level);
        if (!state.CanPay) return this.Problem400(state.Refusal!);
        await RefreshEnterpriseType(ct);

        var fees = await ConsultancyFees.LoadAsync(db, ZedId, level, ct);
        if (fees.WithoutReward is null) return this.Problem400(NoFees);
        // Admin → Master → Payments (Consultancy): the joining reward switched off (or outside its dates), or the unit's 1 year
        // from registration over (2026-12-29): no with-reward row is offered.
        var rewardOn = (await ConsultancyFees.RewardAsync(db, HttpContext.RequestServices, log, ZedId, ct)).Available;
        var rewardAvailable = fees.RewardAvailable && rewardOn;
        return new OptionsResponse(level, state.NextMilestone, rewardAvailable ? Pick(fees.WithReward!) : null, Pick(fees.WithoutReward),
            rewardAvailable, fees.UdyamPan, ConsultancyFees.IsStateRow(fees.WithoutReward),
            ConsultancyFees.CoversAllMilestones(fees.WithoutReward), ConsultancyFees.IsPaidAtMilestone1(fees.WithoutReward))
        {
            JoiningRewardOn = rewardOn,
            GstState = await Payments.GstState.OfUnitAsync(db, ZedId, log, ct),
        };
    }

    /// <summary>
    /// 2026-12-17 (handholding test: the unit's "Cost and subsidy" box showed Rs. 2,00,000 from the information text and "You pay at
    /// the start of each milestone" in every case): the unit's own fee for the next payment of a level not finished, from the same
    /// row as the payment page (Admin → Payments, the unit's size and state, and the schedule: milestone by milestone or all at
    /// milestone 1). <c>Schedule</c>: EachMilestone, Once (milestone 1 covers all three) or PaidAtMilestone1 (nothing more to pay).
    /// No content when the level is locked or finished, or the fee cannot be read (the box then shows no amounts).
    /// </summary>
    public sealed record CostResponse(string Certification, int Milestone, string Schedule, decimal? Fee, decimal? Payable, string? SubsidyRate);

    [HttpGet("{certification}/cost")]
    public async Task<ActionResult<CostResponse>> Cost(string certification, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level) return this.Problem400("Invalid certification.");
        var state = HandholdingEligibility.Evaluate(await StatusRowAsync(db, ZedId, ct), level);
        if (state.Phase is not ("NotStarted" or "InProgress")) return NoContent();
        FeeOption? fee;
        try { fee = (await ConsultancyFees.LoadAsync(db, ZedId, level, ct)).WithoutReward; }
        // 2026-12-24: the procedure refuses a level paid already with this error; nothing is wrong, so nothing is logged as a warning.
        catch (DbException ex) when (ex.Message.Contains("PAYMENT DONE", StringComparison.OrdinalIgnoreCase)) { return NoContent(); }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Handholding cost not read for {ZedId}/{Level}", ZedId, level);
            return NoContent();
        }
        if (fee is null) return NoContent();
        var schedule = ConsultancyFees.CoversAllMilestones(fee) ? "Once" : ConsultancyFees.IsPaidAtMilestone1(fee) ? "PaidAtMilestone1" : "EachMilestone";
        var rate = fee.Row.Text("SubsidyLabel").Trim();
        return new CostResponse(level, state.NextMilestone, schedule, fee.Amount("Total"), fee.Due, rate.Length > 0 ? rate : null);
    }

    // ----- Consultant Organisation (milestone 1) -----

    /// <summary>
    /// 2026-11-21 (the product owner's rule): the organisations a unit may name at the milestone 1 payment ("Did any Consultant
    /// Organisation assist you?" Yes): every active one whose purchase order for the level is not used up, by name. Only while
    /// milestone 1 is the milestone due.
    /// </summary>
    [HttpGet("{certification}/consultant-organisations")]
    public async Task<ActionResult<IReadOnlyList<HandholdingCoChoice.Organisation>>> ConsultantOrganisations(string certification, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level) return this.Problem400("Invalid certification.");
        var state = HandholdingEligibility.Evaluate(await StatusRowAsync(db, ZedId, ct), level);
        if (!state.CanPay) return this.Problem400(state.Refusal!);
        if (state.NextMilestone != 1) return this.Problem400(NotMilestone1);
        if (ConsultancyDatabase.Open(HttpContext.RequestServices) is not { } consultancy)
            return Problem(title: "The Consultant Organisations could not be loaded. Please try again later.", statusCode: StatusCodes.Status502BadGateway);
        return (await HandholdingCoChoice.ListAsync(consultancy, ZedId, level, log, ct)).ToList();
    }

    internal const string NotMilestone1 = "The Consultant Organisation is asked only at the payment of milestone 1.";

    // ----- GSTIN and PAN -----

    /// <summary>Verifies the unit's GSTIN with Protean (as Msme/ValidateGstinProtean); remembered for 30 minutes for checkout.</summary>
    [HttpPost("gstin")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    [MsmeEditAudit("Handholding payment: GSTIN entered")]
    public async Task<ActionResult<MsmePaymentController.GstinResponse>> VerifyGstin(MsmePaymentController.GstinRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(req.Certification) is not { } level) return this.Problem400("Invalid certification.");
        var gstin = (req.Gstin ?? "").Trim().ToUpperInvariant();
        if (!Certifications.Gstin().IsMatch(gstin)) return this.Problem400("Please enter valid GSTIN.");

        GstinResult result;
        try { result = await gstinVerifier.VerifyAsync(ZedId, level, gstin, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            log.LogWarning(ex, "GSTIN verification unavailable");
            return Problem(title: "Unexpected error occurred. Please try after some time.", statusCode: StatusCodes.Status502BadGateway);
        }
        if (!result.Valid) return this.Problem400(result.Message);

        await cache.SetStringAsync(GstinKey(gstin), "1", new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30) }, ct);
        var udyamPan = (await ConsultancyFees.LoadAsync(db, ZedId, level, ct)).UdyamPan;
        var gstinPan = Certifications.PanOf(gstin);
        return new MsmePaymentController.GstinResponse(result.Message, string.Equals(udyamPan, gstinPan, StringComparison.OrdinalIgnoreCase), gstinPan, udyamPan);
    }

    /// <summary>
    /// "PAN Mismatch Detected" (Msme/UpdatePan, SP_MESE_UPDATE_PAN). The old page sent the ZED ID and the
    /// old PAN from the browser; here both come from the server, the GSTIN must have been verified first, and the change
    /// is logged and told to the office (<see cref="PanCorrectionNotice"/>).
    /// </summary>
    [HttpPost("pan")]
    [MsmeEditAudit("Handholding payment: PAN corrected")]
    public async Task<ActionResult<MessageResponse>> CorrectPan(MsmePaymentController.PanRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(req.Certification) is not { } level) return this.Problem400("Invalid certification.");
        var gstin = (req.Gstin ?? "").Trim().ToUpperInvariant();
        var pan = (req.Pan ?? "").Trim().ToUpperInvariant();
        if (!Certifications.Pan().IsMatch(pan)) return this.Problem400("Please enter a valid 10-character PAN.");
        if (!Certifications.Gstin().IsMatch(gstin) || await cache.GetStringAsync(GstinKey(gstin), ct) is null)
            return this.Problem400("Please verify the GSTIN first.");
        if (pan != Certifications.PanOf(gstin)) return this.Problem400("Please enter the correct PAN associated with that GSTIN.");

        var oldPan = (await ConsultancyFees.LoadAsync(db, ZedId, level, ct)).UdyamPan;
        try
        {
            await db.ExecuteProcAsync("SP_MESE_UPDATE_PAN", new { ZedId, PanNo = oldPan, UpdatedPanNo = pan }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_MESE_UPDATE_PAN failed for {ZedId}", ZedId);
            return this.Problem400("Failed to update PAN. Please try again.");
        }
        await panNotice.RecordAsync(ZedId, "handholding", oldPan, pan, gstin, ct);
        return new MessageResponse("PAN updated successfully.");
    }

    // ----- checkout -----

    /// <param name="Milestone">The milestone the page showed; refused when another one is due now.</param>
    /// <param name="AssistedByCo">Milestone 1 (required there; ignored for milestones 2 and 3): "Did any Consultant Organisation assist you?"</param>
    /// <param name="AssistedCoId">With Yes: the organisation's user id, one of <see cref="ConsultantOrganisations"/>.</param>
    public sealed record CheckoutRequest(bool UseReward, bool GstinApplicable, string? Gstin, bool TdsDeductible, string? Tds, string? Tan, int? Milestone,
        bool? AssistedByCo = null, string? AssistedCoId = null);

    [HttpPost("{certification}/checkout")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    [MsmeEditAudit("Handholding payment: payment started")]
    public async Task<ActionResult<MsmePaymentController.CheckoutResponse>> Checkout(string certification, CheckoutRequest req, CancellationToken ct)
    {
        if (HandholdingEligibility.Canonical(certification) is not { } level) return this.Problem400("Invalid certification.");

        // Choices
        string? gstin = null;
        if (req.GstinApplicable)
        {
            gstin = (req.Gstin ?? "").Trim().ToUpperInvariant();
            if (!Certifications.Gstin().IsMatch(gstin)) return this.Problem400("Please enter valid GSTIN.");
            if (await cache.GetStringAsync(GstinKey(gstin), ct) is null) return this.Problem400("Please verify the GSTIN first.");
        }
        string? tds = null, tan = null;
        if (req.TdsDeductible)
        {
            tds = req.Tds is "1.5" or "7.5" ? req.Tds : null;
            if (tds is null) return this.Problem400("Please select the TDS amount.");
            tan = (req.Tan ?? "").Trim().ToUpperInvariant();
            if (!Certifications.Tan().IsMatch(tan)) return this.Problem400("Please enter valid TAN Number.");
        }

        // Milestone, fee row and amount: from the database only
        var state = HandholdingEligibility.Evaluate(await StatusRowAsync(db, ZedId, ct), level);
        if (!state.CanPay) return this.Problem400(state.Refusal!);
        if (req.Milestone is { } shown && shown != state.NextMilestone)
            return this.Problem400("The milestone due has changed. Please open the payment page again.");

        // 2026-11-21: milestone 1's answer about the Consultant Organisation, checked on the server (active, PO not used up).
        var consultancy = state.NextMilestone == 1 ? ConsultancyDatabase.Open(HttpContext.RequestServices) : null;
        var (assisted, coRefusal) = await HandholdingCoChoice.CheckAsync(consultancy, ZedId, level, state.NextMilestone, req.AssistedByCo, req.AssistedCoId, log, ct);
        if (coRefusal is not null) return this.Problem400(coRefusal);

        var fees = await ConsultancyFees.LoadAsync(db, ZedId, level, ct);
        if (req.UseReward && (await ConsultancyFees.RewardAsync(db, HttpContext.RequestServices, log, ZedId, ct)).Refusal is { } rewardRefused) return this.Problem400(rewardRefused);
        if (req.UseReward && !fees.RewardAvailable) return this.Problem400("The joining reward is not available.");
        var fee = req.UseReward ? fees.WithReward : fees.WithoutReward;
        if (fee is null) return this.Problem400(NoFees);
        if (gstin is not null && !string.Equals(fees.UdyamPan, Certifications.PanOf(gstin), StringComparison.OrdinalIgnoreCase))
            return this.Problem400("PAN registered in your Udyam portal is not matching with given GSTIN Number.");

        var choices = new ConsultancyChoices(ZedId, level, fee, req.UseReward, req.GstinApplicable, gstin, req.TdsDeductible, tds, tan);

        // A missing or unreadable amount is refused, never taken as nothing to pay.
        if (fee.Due is not { } due)
        {
            log.LogError("Handholding fee row {FeeId} for {ZedId}/{Level} has no readable ApplicantContributionAfterSubsidy", fee.Id, ZedId, level);
            return this.Problem400(FeeOption.Unreadable);
        }

        // Nothing to pay: a state-subsidy row with nothing left to pay (the old page's condition) or a milestone paid at
        // milestone 1 ("pay all at milestone 1", migration 0044) through the zero procedure; 2026-11-17 (the user): any other
        // row with nothing to pay (a 100% subsidy) goes to no gateway either, recorded as a paid order of Rs 0.
        if (due <= 0)
        {
            var withoutOrder = ConsultancyFees.IsStateRow(fee) || ConsultancyFees.IsPaidAtMilestone1(fee);
            var refused = withoutOrder
                ? await ConsultancyZeroPayment.RecordAsync(db, choices, state.NextMilestone, log, ct)
                : await ZeroAmountPayment.RecordAsync(db, ZeroAmountPayment.Handholding, ZedId, level, choices.Args,
                    HttpContext.Connection.RemoteIpAddress?.ToString(), log, ct, state.NextMilestone,
                    orderId => HandholdingCoChoice.KeepOnOrderAsync(consultancy, assisted, ZedId, orderId, log, ct));
            if (refused is not null) return this.Problem400(refused);
            if (withoutOrder) await HandholdingCoChoice.KeepOnPaymentAsync(consultancy, assisted, ZedId, level, log, ct);
            await ConsultancyPaymentCompletion.Create(HttpContext.RequestServices).CompleteAsync(ZedId, level, gateway: false, ct);
            return new MsmePaymentController.CheckoutResponse("paid");
        }

        var expected = fee.Payable(tds);
        // Admin → Settings → Payment Gateway and Invoices: online payments switched off (an amount of zero was recorded above).
        if (!await PaymentSwitch.IsOnAsync(HttpContext.RequestServices.GetRequiredService<Zed.Core.Data.IPortalSettings>(), ct))
            return this.Problem400(PaymentSwitch.OffMessage);
        var orderId = Guid.NewGuid().ToString();   // ConsultancyPayController.Complete used a GUID too
        var row = (await db.QueryProcMultipleAsync("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS", choices.Args(orderId), ct))[0].FirstOrDefault();
        if (row is null) return this.Problem400("Payment is already done for this milestone.");

        var amountText = row.Text("AmountToBePaid");
        if (!decimal.TryParse(amountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount != expected ||
            row.Text("MerchantParam3") != $"Milestone {state.NextMilestone}")
        {
            // e.g. the hard-coded ₹1 "test the payment gateway" list in the procedure, or a state fee row id
            // that the procedure looks up in AssessmentFee.
            log.LogError("Handholding amount/milestone mismatch for {ZedId}/{Level}: procedure {Amount} {Param3}, fee row {Expected} milestone {Milestone}",
                ZedId, level, amountText, row.Text("MerchantParam3"), expected, state.NextMilestone);
            return this.Problem400("The payment amount could not be confirmed. Please contact zed.support@qcin.org.");
        }
        if (await HandholdingCoChoice.KeepOnOrderAsync(consultancy, assisted, ZedId, orderId, log, ct) is { } notSaved) return this.Problem400(notSaved);

        var o = ccavenue.Value;
        var responseUrl = portal.Value.PublicBaseUrl.TrimEnd('/') + ResponsePath;
        string R(string c) => row.Text(c);
        var plain = CcAvenueCrypto.BuildRequest(
        [
            new("order_id", orderId), new("amount", amountText), new("currency", "INR"), new("merchant_id", o.MerchantId),
            new("redirect_url", responseUrl), new("cancel_url", responseUrl),
            new("checksum", CcAvenueCrypto.Checksum(o.MerchantId, orderId, amountText, o.GatewayUrl, o.WorkingKey)),
            new("billing_name", R("EnterpriseName")), new("billing_address", R("PAddress")), new("billing_country", "India"),
            new("billing_tel", R("MobileNo")), new("billing_email", R("PledgeEmailId")), new("billing_state", R("PStateName")),
            new("billing_city", R("PDistrictName")), new("billing_zip", R("PPin")),
            new("delivery_name", R("EnterpriseName")), new("delivery_address", R("PAddress")), new("delivery_country", "India"),
            new("delivery_tel", R("MobileNo")), new("delivery_state", R("PStateName")), new("delivery_city", R("PDistrictName")),
            new("delivery_zip", R("PPin")),
            new("merchant_param1", ZedId), new("merchant_param2", level), new("merchant_param3", R("MerchantParam3")),
        ]);

        log.LogInformation("CCAvenue handholding order {OrderId} for {ZedId}/{Level} milestone {Milestone}, amount {Amount}", orderId, ZedId, level, state.NextMilestone, amountText);
        return new MsmePaymentController.CheckoutResponse("gateway", o.GatewayUrl, CcAvenueCrypto.Encrypt(plain, o.WorkingKey), o.AccessCode);
    }

    // ----- helpers -----

    private string GstinKey(string gstin) => $"consultancy-gstin-ok:{ZedId}:{gstin}";

    /// <summary>SP_CONSULTANCY_APP_MSME_STATUS for a unit, with ZED-X and the levels' rule (<see cref="HandholdingEligibility.Apply"/>).</summary>
    internal static async Task<IDictionary<string, object?>?> StatusRowAsync(ISqlExecutor db, string zedId, CancellationToken ct) =>
        await HandholdingEligibility.StatusAsync(db, zedId, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct);

    private static Dictionary<string, object?> Pick(FeeOption fee) =>
        FeeFields.ToDictionary(f => f, f => fee.Row.TryGetValue(f, out var v) && v is not DBNull ? (f == "StateName" && v is string s ? PaymentSummary.StateName(s) : v) : null);

    /// <summary>
    /// Msme/GetUdyam + Msme/UpdateUdyamDetails as the handholding page used them: when the Udyam service
    /// reports a different enterprise type than ZED_CONSULTANT's MsmeBasicInformation, record it
    /// (SP_MSME_UPDATE_UDYAM_DETAILS, PaymentModule "ZED CONSULTANCY"; it updates all three databases).
    /// The type comes from the service, not from the browser. Failures are ignored, as before.
    /// </summary>
    private async Task RefreshEnterpriseType(CancellationToken ct)
    {
        try
        {
            var sets = await db.QueryProcMultipleAsync("SP_CONSULTANCY_MSME_GET_DETAILS", new { ZedId, CertificationType = (string?)null }, ct);
            var basic = sets[1].FirstOrDefault();
            var udyamNo = basic?.Text("UdyogAadharNo");
            var mobile = basic?.Text("MobileNo");
            if (string.IsNullOrEmpty(udyamNo) || string.IsNullOrEmpty(mobile)) return;

            var lookup = await udyam.GetUdyamAsync(udyamNo, mobile, ct);
            var current = lookup.BasicDetails.GetValueOrDefault("EnterpriseType");
            if (!string.IsNullOrEmpty(current) && !string.Equals(current, basic!.Text("EnterpriseTypee"), StringComparison.OrdinalIgnoreCase))
                await db.ExecuteProcAsync("SP_MSME_UPDATE_UDYAM_DETAILS", new
                {
                    UdyamNumber = udyamNo, EnterpriseType = current, PaymentModule = "ZED CONSULTANCY", ModifiedDataType = "EnterpriseType", ZedId,
                }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Enterprise type refresh skipped for {ZedId}", ZedId);
        }
    }
}

/// <summary>The fee rows of SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS for the milestone due.</summary>
public sealed record ConsultancyFees(FeeOption? WithReward, FeeOption? WithoutReward, bool RewardAvailable, string? UdyamPan)
{
    public static async Task<ConsultancyFees> LoadAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS", new { ZedId = zedId, Certification = level }, ct);
        var withReward = sets[0].FirstOrDefault() is { } a ? new FeeOption(a) : null;
        var withoutReward = sets[1].FirstOrDefault() is { } b ? new FeeOption(b) : null;
        // The procedure's two rows are the same (Coupon IS NULL): there is no handholding reward row. The old
        // page still offered "APPLY REWARD", which changed nothing in the amount but used up the reward
        // (IsCouponUsed). Offer it only when the reward row really carries a reward.
        var rewardAvailable = sets[2].FirstOrDefault()?.Text("IsCouponUsed") is "0" or "" && withReward is not null && withReward.Amount("Coupon") > 0;
        var pan = (withReward ?? withoutReward)?.Row.Text("UdyamPanNo");
        return new(withReward, withoutReward, rewardAvailable, string.IsNullOrEmpty(pan) ? null : pan.ToUpperInvariant());
    }

    /// <summary>The Consultancy portal's joining reward switch (ZED_CONSULTANT's dbo.V4Settings) and the unit's 1 year from registration.</summary>
    public static Task<JoiningRewardState> RewardAsync(ISqlExecutor db, IServiceProvider services, ILogger log, string zedId, CancellationToken ct) =>
        JoiningRewardSwitch.ForUnitAsync(PortalSystem.Consultancy, db, services.GetRequiredService<IPortalSettings>(), log, zedId, ct);

    /// <summary>A row with a state's share (dbo.V4_STATE_FEE_ROWS): it has a StateSubsidyLabel.</summary>
    public static bool IsStateRow(FeeOption fee) => fee.Row.Text("StateSubsidyLabel").Length > 0;

    /// <summary>A "pay all at milestone 1" row (AssessmentFee.PayAllAtMilestone1, migration 0044), not a state row.</summary>
    private static bool IsPayAll(FeeOption fee) => !IsStateRow(fee) && fee.Row.Text("PayAllAtMilestone1") is "1" or "True" or "true";

    /// <summary>Milestone 1 charged for all three milestones.</summary>
    public static bool CoversAllMilestones(FeeOption fee) => IsPayAll(fee) && fee.Row.Text("MileStone") == "1";

    /// <summary>Milestone 2 or 3 of a unit that paid all three at milestone 1: nothing to pay, recorded as a Rs. 0 payment.</summary>
    public static bool IsPaidAtMilestone1(FeeOption fee) => IsPayAll(fee) && fee.Row.Text("MileStone") is "2" or "3";
}

/// <summary>A unit's payment choices with the fee row chosen on the server.</summary>
public sealed record ConsultancyChoices(
    string ZedId, string Level, FeeOption Fee, bool UseReward, bool GstinApplicable, string? Gstin, bool TdsDeductible, string? Tds, string? Tan)
{
    /// <summary>Arguments of the consultancy payment procedures, in the web page's convention.</summary>
    public object Args(string? orderId) => orderId is null
        ? new
        {
            ZedId, Certification = Level, UseCoupon = UseReward ? "Yes" : "No", UnitGstin = GstinApplicable ? "Yes" : "No", Gstin,
            TdsDeductible = TdsDeductible ? "Yes" : "No", Tds, Tan, PaymentRefId = Fee.Id,
        }
        : new
        {
            ZedId, Certification = Level, UseCoupon = UseReward ? "Yes" : "No", UnitGstin = GstinApplicable ? "Yes" : "No", Gstin,
            TdsDeductible = TdsDeductible ? "Yes" : "No", Tds, Tan, PaymentRefId = Fee.Id, TransactionId = orderId,
        };
}

/// <summary>The zero-amount handholding payment, shared by the web checkout and the app.</summary>
public static class ConsultancyZeroPayment
{
    /// <returns>Null when recorded; otherwise the message for the user.</returns>
    public static async Task<string?> RecordAsync(ISqlExecutor db, ConsultancyChoices c, int milestone, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteProcAsync("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS", c.Args(orderId: null), ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS refused {ZedId}/{Level}", c.ZedId, c.Level);
            return "Payment is already done for this milestone.";
        }

        // The procedure raises no error and only opens the milestone when it finds the payment row it
        // inserted; confirm the milestone was started before reporting a payment.
        var after = await ConsultancyPaymentController.StatusRowAsync(db, c.ZedId, ct);
        if (HandholdingEligibility.Int(after, c.Level + "StatusOfNc") < milestone)
        {
            log.LogError("Zero handholding payment for {ZedId}/{Level} milestone {Milestone} was not recorded by the procedure", c.ZedId, c.Level, milestone);
            return "The payment could not be recorded. Please contact zed.support@qcin.org.";
        }
        log.LogInformation("Zero handholding payment recorded for {ZedId}/{Level} milestone {Milestone}", c.ZedId, c.Level, milestone);
        return null;
    }
}
