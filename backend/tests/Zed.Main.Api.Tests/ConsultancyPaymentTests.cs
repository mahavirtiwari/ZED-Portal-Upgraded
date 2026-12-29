using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Finance;
using Zed.Core.Mobile;
using Zed.Core.Payments;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Payments.Consultancy;
using Zed.Portal.Features.Payments.Mobile;

namespace Zed.Main.Api.Tests;

/// <summary>Handholding (consultancy) milestone payment: web checkout, CCAvenue callback, app actions.</summary>
public sealed class ConsultancyPaymentTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private const string Gstin = "09ABCDE1234F1Z5";      // PAN ABCDE1234F
    private const string Api = "/api/msme/consultancy-payments";
    private const string Callback = "/api/payments/ccavenue/consultancy-response";
    private const string Orders = "SELECT ZedId, Certification, Amount, PaymentStatus FROM ZED_CONSULTANT.dbo.PaymentGatewayTransactions";
    private const string MobileKey = "0011223344556677889900AABBCCDDEE";
    private const string OrderId = "7a1c2b7e-0d5e-4d43-9d0a-2b4c7e1f9a10";

    private readonly TestHost _host = new();
    private Dictionary<string, object?> _status = HandholdingTests.Status(silverStarted: 1, silverCompletion: [100, 0, 0]);
    private int _dueMilestone = 2;
    private int _milestonePayments;

    public ConsultancyPaymentTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") switch
        {
            Me => FakeSql.Sets([new { UserId = Me, UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]),
            "ASSESSOR1" => FakeSql.Sets([new { UserId = "ASSESSOR1", UserName = "Assessor", RoleId = 3, Email = "as@zed.test" }], [new { ERRORMSG = "SUCCESS" }]),
            _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]),
        };
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 0 }]);
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([_status]);
        SetFees(payable: "23600.00");
        // Like the procedure: the amount follows the fee row and the TDS choice; the order id is the caller's.
        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"] = args => FakeSql.Sets([new
        {
            AmountToBePaid = FakeSql.Arg(args, "Tds") switch { "1.5" => "23200.00", "7.5" => "21600.00", _ => "23600.00" },
            TransactionId = FakeSql.Arg(args, "TransactionId"), MerchantParam3 = "Milestone 2", EnterpriseName = "Acme & Co",
            PAddress = "Plot 4", MobileNo = "9999999999", PledgeEmailId = "pledge@acme.test", PStateName = "UP", PDistrictName = "Kanpur", PPin = "208001",
        }]);
        _host.Sql.Procs["SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"] = _ =>
        {
            _status = HandholdingTests.Status(silverStarted: 2, silverCompletion: [100, 0, 0]);
            return FakeSql.Sets();
        };
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Me, PledgeEmailId = "pledge@acme.test", MobileNo = "9999999999", EnterpriseName = "Acme", Address = "Plot 4, Kanpur, UP-208001", MileStoneNo = 2 }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", MobileNo = "9999999999", EnterpriseTypee = "Micro" }],
            [], [],
            [new { Total = "200000.00", Subsidy = "160000", SubsidyLabel = "(80%)", StateSubsidy = "0", ApplicantContributionAfterSubsidy = "23600.00", SubsidyAmount = "20000.00", GstAfterSubsidy = "3600.00", TdsDeductible = "No", MileStoneNum = 2 }],
            [new { AutoEmailForAgency = "agency@consultant.test" }]);
        _host.Sql.Queries[Orders] = args =>
            FakeSql.Arg(args, "TransactionId") == OrderId ? [new { ZedId = Me, Certification = "Silver", Amount = 23600.00m, PaymentStatus = (string?)null }] : [];
        _host.Sql.Queries[ConsultancyGateway.MilestoneQuery] = args =>
            FakeSql.Arg(args, "TransactionId") == OrderId ? [new { OrderMilestone = (int?)2, DueMilestone = _dueMilestone, Payments = _milestonePayments }] : [];
    }

    public void Dispose() => _host.Dispose();

    private void SetFees(string payable, string? stateLabel = null, int rewardUsed = 0, string? pan = "abcde1234f", bool payAll = false) =>
        // The procedure's two result sets are the same AssessmentFee row (Coupon IS NULL).
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"] = _ =>
        {
            var row = new Dictionary<string, object?>
            {
                ["Id"] = 31, ["Total"] = "200000.00", ["Coupon"] = null, ["ApplicantContributionAfterSubsidy"] = payable,
                ["NetPaybleTds15"] = "23200.00", ["NetPaybleTds75"] = "21600.00", ["UdyamPanNo"] = pan, ["SubsidyLabel"] = "(80%)",
                ["MileStone"] = 2, ["IsActive"] = true,
            };
            if (stateLabel is not null) row["StateSubsidyLabel"] = stateLabel;
            if (payAll) row["PayAllAtMilestone1"] = true;
            return FakeSql.Sets([row], [row], [new { IsCouponUsed = rewardUsed }]);
        };

    private async Task<HttpClient> SignedInAsync()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private static object Choices(bool reward = false, bool gstin = false, string? tds = null, int? milestone = 2) => new
    {
        useReward = reward, gstinApplicable = gstin, gstin = gstin ? Gstin : null,
        tdsDeductible = tds is not null, tds, tan = tds is not null ? "ABCD12345E" : null, milestone,
        // Ignored by the API: the fee row, amount, order id and ZED ID come from the database and the cookie.
        paymentRefId = "1", amount = "1.00", zedId = "ZEDMSME999999", transactionId = "1",
    };

    private bool Called(string proc) => _host.Sql.Calls.Any(c => c.Name == proc);

    // ----- signed-in endpoints -----

    [Fact]
    public async Task Endpoints_require_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{Api}/Silver/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"{Api}/Silver/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Api}/gstin", new { certification = "Silver", gstin = Gstin })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Api}/pan", new { certification = "Silver", gstin = Gstin, pan = "ABCDE1234F" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices())).StatusCode);
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ASSESSOR1", password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Api}/Silver/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices())).StatusCode);
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public async Task Status_gives_the_milestone_due_for_the_signed_in_unit()
    {
        var client = await SignedInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>($"{Api}/silver/status");
        Assert.True(json.GetProperty("canPay").GetBoolean());
        Assert.Equal(2, json.GetProperty("nextMilestone").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Api}/Bronze/status")).StatusCode);   // no Bronze handholding
        Assert.All(_host.Sql.Calls.Where(c => c.Name == "SP_CONSULTANCY_APP_MSME_STATUS"), c => Assert.Equal(Me, FakeSql.Arg(c.Args, "ZedId")));
    }

    [Fact]
    public async Task Options_refresh_the_enterprise_type_and_return_the_milestone_fees_without_a_reward()
    {
        _host.Udyam.Result = _host.Udyam.Result with { BasicDetails = new(_host.Udyam.Result.BasicDetails) { ["EnterpriseType"] = "Small" } };
        var client = await SignedInAsync();

        var json = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/options");

        Assert.Equal("Silver", json.GetProperty("certification").GetString());
        Assert.Equal(2, json.GetProperty("milestone").GetInt32());
        Assert.Equal("ABCDE1234F", json.GetProperty("udyamPan").GetString());
        Assert.False(json.GetProperty("stateSubsidy").GetBoolean());
        // Both procedure rows are the Coupon IS NULL row: no reward to offer.
        Assert.False(json.GetProperty("rewardAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("withReward").ValueKind);
        var fee = json.GetProperty("withoutReward");
        Assert.Equal("23600.00", fee.GetProperty("ApplicantContributionAfterSubsidy").GetString());
        foreach (var hidden in new[] { "Id", "UdyamPanNo", "MileStone", "IsActive" }) Assert.False(fee.TryGetProperty(hidden, out _), hidden);

        var update = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_UPDATE_UDYAM_DETAILS");
        Assert.Equal("ZED CONSULTANCY", FakeSql.Arg(update.Args, "PaymentModule"));
        Assert.Equal("Small", FakeSql.Arg(update.Args, "EnterpriseType"));
        Assert.Equal(Me, FakeSql.Arg(update.Args, "ZedId"));
        var fees = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS");
        Assert.Equal(Me, FakeSql.Arg(fees.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(fees.Args, "Certification"));
    }

    [Fact]
    public async Task Cost_gives_the_unit_its_own_fee_and_the_Admin_schedule_without_touching_Udyam()
    {
        // 2026-12-17 (handholding test: the unit's cost box showed Rs. 2,00,000 and "you pay at each milestone" in every case).
        SetFees(payable: "23600.00");
        var client = await SignedInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/cost");
        Assert.Equal(("EachMilestone", 2), (json.GetProperty("schedule").GetString(), json.GetProperty("milestone").GetInt32()));
        Assert.Equal((200000.00m, 23600.00m), (json.GetProperty("fee").GetDecimal(), json.GetProperty("payable").GetDecimal()));
        Assert.Equal("(80%)", json.GetProperty("subsidyRate").GetString());
        Assert.False(Called("SP_MSME_UPDATE_UDYAM_DETAILS"));

        // "Pay all at milestone 1": milestone 2 of a unit that paid all three is nothing more to pay.
        SetFees(payable: "0.00", payAll: true);
        json = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/cost");
        Assert.Equal("PaidAtMilestone1", json.GetProperty("schedule").GetString());

        // A level the unit cannot take has no cost.
        var locked = await client.GetAsync($"{Api}/ZEDX/cost");
        Assert.Equal(HttpStatusCode.NoContent, locked.StatusCode);
    }

    [Theory]
    [InlineData(new[] { 16, 0, 0 }, 1, "Milestone 1 must be completed and accepted before Milestone 2 can be paid.")]
    [InlineData(new[] { 100, 100, 100 }, 3, "All milestones of Handholding Support for this level have been paid.")]
    public async Task Milestone_that_cannot_be_paid_yet_is_refused_everywhere(int[] completion, int started, string message)
    {
        _status = HandholdingTests.Status(silverStarted: started, silverCompletion: completion);
        var client = await SignedInAsync();

        Assert.Equal(message, await (await client.GetAsync($"{Api}/Silver/options")).ProblemTitle());
        Assert.Equal(message, await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices())).ProblemTitle());
        Assert.Equal("Handholding Support is not available for this level.",
            await (await client.PostAsJsonAsync($"{Api}/Gold/checkout", Choices())).ProblemTitle());   // EnableGold = 0
        Assert.False(Called("SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));
    }

    private void Certificate(string level, string status) =>
        _host.Sql.Queries[Zed.Portal.Features.Msme.Handholding.HandholdingEligibility.ExtraSql] = _ =>
            [new { CertifiedLevel = level, ZEDXStatusOfNc = 0, ZEDXPayments = 0, CurrentLevel = level, CurrentStatus = status }];

    /// <summary>2026-12-29 (the user: "For uptake of handholding, existing certificate active must be there"): web and app refuse milestone 1.</summary>
    [Theory]
    [InlineData("SUSPENDED", "Your Bronze certificate is suspended. Handholding support opens again once the certificate is active.")]
    [InlineData("WITHDRAWN", "Your Bronze certificate has been withdrawn. Handholding support opens again once your unit is certified again.")]
    [InlineData("EXPIRED", "Your Bronze certificate has expired. Handholding support opens again once your unit is certified again.")]
    public async Task A_new_handholding_is_refused_while_the_certificate_is_not_active(string status, string message)
    {
        _status = HandholdingTests.Status();
        Certificate("Bronze", status);
        var client = await SignedInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/status");
        Assert.Equal((false, message), (json.GetProperty("canPay").GetBoolean(), json.GetProperty("refusal").GetString()));
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(milestone: 1));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(message, await r.ProblemTitle());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));
    }

    /// <summary>2026-12-29 (the user's rule 164; 2026-12-17: "Handholding can be availed once"): the payment itself refuses, on the web and in
    /// the app, a second handholding at the same certificate and a level the certificate does not offer.</summary>
    [Theory]
    [InlineData("Bronze", 3, "Gold")]     // Silver handholding finished, still Bronze
    [InlineData("Bronze", 1, "Gold")]     // Silver handholding running
    [InlineData("Silver", 0, "Silver")]   // a Silver unit
    [InlineData("Silver", 0, "ZEDX")]
    [InlineData("Gold", 0, "Gold")]       // a Gold unit takes ZED-X only
    [InlineData("Gold", 0, "Silver")]
    [InlineData("ZEDX", 0, "ZEDX")]
    public async Task A_handholding_the_certificate_does_not_offer_cannot_be_paid(string certified, int silverStarted, string level)
    {
        _status = HandholdingTests.Status(silverStarted: silverStarted, silverCompletion: silverStarted == 3 ? [100, 100, 100] : [0, 0, 0]);
        _status["EnableSilver"] = _status["EnableGold"] = 1;   // the legacy procedure would allow it
        Certificate(certified, "ACTIVE");
        const string refusal = "Handholding Support is not available for this level.";
        var client = await SignedInAsync();
        Assert.Equal(refusal, await (await client.GetAsync($"{Api}/{level}/options")).ProblemTitle());
        Assert.Equal(refusal, await (await client.PostAsJsonAsync($"{Api}/{level}/checkout", Choices(milestone: 1))).ProblemTitle());
        var app = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(level: level))));
        Assert.Equal(("0", refusal), (app.GetProperty("status").GetString(), app.GetProperty("errorMessage").GetString()));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));
    }

    /// <summary>"if the applicant started the handholding ..., after that the certificate is suspended or withdrawn, do not stop the process".</summary>
    [Theory]
    [InlineData("SUSPENDED")]
    [InlineData("WITHDRAWN")]
    [InlineData("EXPIRED")]
    public async Task Milestone_2_of_a_started_handholding_is_paid_with_the_same_subsidy_after_the_certificate_ends(string status)
    {
        Certificate("Bronze", status);
        var client = await SignedInAsync();
        var options = await client.GetAsync($"{Api}/Silver/options");
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        Assert.Contains("(80%)", await options.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices())).StatusCode);
        Assert.True(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public async Task Fee_procedure_returning_nothing_while_a_milestone_is_in_progress_is_refused()
    {
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"] = _ => FakeSql.Sets();
        var client = await SignedInAsync();
        Assert.Equal("Fee details are not available for this milestone.", await (await client.GetAsync($"{Api}/Silver/options")).ProblemTitle());
        Assert.Equal("Fee details are not available for this milestone.", await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices())).ProblemTitle());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public async Task Checkout_builds_an_encrypted_gateway_request_from_database_values()
    {
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("gateway", json.GetProperty("status").GetString());
        Assert.Equal("AVTEST", json.GetProperty("accessCode").GetString());
        var basic = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Equal("31", FakeSql.Arg(basic.Args, "PaymentRefId"));
        Assert.Equal(Me, FakeSql.Arg(basic.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(basic.Args, "Certification"));
        Assert.Equal("No", FakeSql.Arg(basic.Args, "UseCoupon"));
        var orderId = FakeSql.Arg(basic.Args, "TransactionId")!;
        Assert.True(Guid.TryParse(orderId, out _));

        var request = CcAvenueCrypto.ParseResponse(CcAvenueCrypto.Decrypt(json.GetProperty("encRequest").GetString()!, TestHost.WorkingKey));
        Assert.Equal(orderId, request["order_id"]);
        Assert.Equal("23600.00", request["amount"]);
        Assert.Equal(Me, request["merchant_param1"]);
        Assert.Equal("Silver", request["merchant_param2"]);
        Assert.Equal("Milestone 2", request["merchant_param3"]);
        Assert.Equal("Acme  Co", request["billing_name"]);
        Assert.EndsWith(Callback, request["redirect_url"]);
        Assert.EndsWith(Callback, request["cancel_url"]);
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));
    }

    [Theory]
    [InlineData("1.00", "Milestone 2")]     // the hard-coded ₹1 "test the payment gateway" list
    [InlineData("23600.00", "Milestone 1")] // fee row id looked up in another table (state fee rows)
    public async Task Checkout_refuses_when_the_procedure_disagrees_with_the_fee_row(string amount, string param3)
    {
        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"] = args =>
            FakeSql.Sets([new { AmountToBePaid = amount, TransactionId = FakeSql.Arg(args, "TransactionId"), MerchantParam3 = param3 }]);
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        Assert.StartsWith("The payment amount could not be confirmed", await r.ProblemTitle());
    }

    [Fact]
    public async Task Checkout_refuses_a_stale_page_and_reports_an_already_paid_milestone()
    {
        var client = await SignedInAsync();
        Assert.Equal("The milestone due has changed. Please open the payment page again.",
            await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(milestone: 1))).ProblemTitle());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"] = _ => FakeSql.Sets([]); // ZedId '0000' branch: no row
        Assert.Equal("Payment is already done for this milestone.",
            await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(milestone: null))).ProblemTitle());
    }

    [Fact]
    public async Task Reward_cannot_be_applied_to_handholding()
    {
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(reward: true));
        Assert.Equal("The joining reward is not available.", await r.ProblemTitle());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public async Task Zero_amount_goes_to_no_gateway_for_a_full_subsidy_or_a_state_subsidy_row()
    {
        // 2026-11-17 (the user): a 100% subsidy (nothing to pay, no state subsidy) was refused; it is now an order of Rs 0
        // recorded as paid through the gateway procedure, without the gateway, and marked a zero-amount payment.
        SetFees(payable: "0.00");
        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"] = args =>
            FakeSql.Sets([new { AmountToBePaid = "0.00", TransactionId = FakeSql.Arg(args, "TransactionId"), MerchantParam3 = "Milestone 2" }]);
        var paidOrders = new System.Collections.Concurrent.ConcurrentBag<string>();
        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS"] = args =>
        {
            paidOrders.Add(FakeSql.Arg(args, "TransactionId")!);
            return FakeSql.Sets();
        };
        _host.Sql.Queries[ZeroAmountPayment.StatusSql(ConsultancyGateway.Orders)] = args =>
            paidOrders.Contains(FakeSql.Arg(args, "TransactionId")!) ? [new { PaymentStatus = "Success" }] : [new { PaymentStatus = (string?)null }];
        var client = await SignedInAsync();
        var full = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        Assert.Equal("paid", (await full.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));
        var recorded = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS");
        Assert.Equal(("Success", "Zero amount", "0"), (FakeSql.Arg(recorded.Args, "PaymentStatus"), FakeSql.Arg(recorded.Args, "PgType"), FakeSql.Arg(recorded.Args, "AmountPaid")));
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("UPDATE ZED_CONSULTANT.dbo.MsmePaymentInfo SET PaymentType"));
        _host.Email.Sent.Clear();
        _host.Sql.Calls.Clear();

        // Andhra Pradesh state subsidy row with nothing left to pay.
        SetFees(payable: "0.00", stateLabel: "(20%)");
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        Assert.Equal("paid", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var zero = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS");
        Assert.Equal("31", FakeSql.Arg(zero.Args, "PaymentRefId"));
        Assert.Equal(Me, FakeSql.Arg(zero.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(zero.Args, "Certification"));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "PDFs", "SA", Me, "Silver_Milestone2_Payment_Receipt.pdf")));
        var mail = Assert.Single(_host.Email.Sent, m => m.To == "pledge@acme.test");
        Assert.Equal($"ZED Handholding Support (Milestone 2) Payment Confirmation Details - {Me}", mail.Subject);
        // 2026-12-17 (handholding test): the zero path allots milestone 2 too, so its Consultant Organisation is told, as on the gateway path.
        var agency = Assert.Single(_host.Email.Sent, m => m.To == "agency@consultant.test");
        Assert.StartsWith("Allocation of MSME for Handholding Support (Milestone 2)", agency.Subject);
        Assert.Equal(2, _host.Email.Sent.Count);
        Assert.Contains("Handholding Fee", mail.HtmlBody);
        Assert.DoesNotContain("Password", mail.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_milestone_paid_at_milestone_1_is_recorded_at_zero()
    {
        // "Pay all at milestone 1" (migration 0044): milestone 2's zero row of a unit that paid all three.
        SetFees(payable: "0.00", payAll: true);
        var client = await SignedInAsync();
        var options = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/options");
        Assert.True(options.GetProperty("paidAtMilestone1").GetBoolean());
        Assert.False(options.GetProperty("coversAllMilestones").GetBoolean());

        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        Assert.Equal("paid", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var zero = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS");
        Assert.Equal("31", FakeSql.Arg(zero.Args, "PaymentRefId"));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public void Pay_all_rows_are_told_apart_by_milestone_and_the_receipt_says_paid_at_milestone_1()
    {
        FeeOption Row(int milestone, bool payAll, string? state = null) => new(new Dictionary<string, object?>
        {
            ["Id"] = 7, ["MileStone"] = milestone, ["PayAllAtMilestone1"] = payAll ? true : null, ["StateSubsidyLabel"] = state,
            ["ApplicantContributionAfterSubsidy"] = milestone == 1 ? "7080.00" : "0.00",
        });
        Assert.True(ConsultancyFees.CoversAllMilestones(Row(1, payAll: true)));
        Assert.False(ConsultancyFees.IsPaidAtMilestone1(Row(1, payAll: true)));
        Assert.True(ConsultancyFees.IsPaidAtMilestone1(Row(3, payAll: true)));
        Assert.False(ConsultancyFees.IsPaidAtMilestone1(Row(3, payAll: false)));
        Assert.False(ConsultancyFees.IsPaidAtMilestone1(Row(2, payAll: true, state: "(20%)")));

        var lines = ConsultancyPaymentSummary.Lines(new Dictionary<string, object?> { ["PaymentType"] = "PaidAtMilestone1", ["Total"] = "0.00" });
        Assert.Equal("Paid at milestone 1", lines[0].Value);
        Assert.Equal("₹ 0.00", lines[^1].Value);
    }

    [Fact]
    public void Handholding_receipt_amounts_use_Indian_grouping_and_a_pay_all_fee_names_its_milestones()
    {
        // 2026-12-17 (handholding test: "Handholding Fee ₹ 265500.00" with no word that it covers milestones 2 and 3).
        var row = new Dictionary<string, object?>
        {
            ["Total"] = "265500.00", ["Subsidy"] = "212400", ["SubsidyLabel"] = "(80%)", ["ApplicantContributionAfterSubsidy"] = "53100.00",
            ["SubsidyAmount"] = "45000.00", ["GstAfterSubsidy"] = "8100.00", ["TdsDeductible"] = "No",
        };
        var lines = ConsultancyPaymentSummary.Lines(row, coversAll: true);
        Assert.Equal(("₹ 2,65,500.00", "(Milestones 1, 2 and 3)"), (lines[0].Value, lines[0].Note));
        Assert.Equal("- ₹ 2,12,400.00", lines[1].Value);
        Assert.Equal("₹ 53,100.00", lines[^1].Value);
        Assert.Null(ConsultancyPaymentSummary.Lines(row)[0].Note);
        Assert.Equal("1,23,45,678.50", ConsultancyPaymentSummary.IndianGrouping(12345678.5m));
        Assert.Equal("999.00", ConsultancyPaymentSummary.IndianGrouping(999m));
        Assert.Equal("-1,000.00", ConsultancyPaymentSummary.IndianGrouping(-1000m));
    }

    [Fact]
    public void Andhra_Pradesh_subsidy_line_is_the_state_share_after_the_central_subsidy()
    {
        // 2026-12-17 (handholding test, Silver Micro, AP): fee 59,000, central 80 %, state 100 % of the rest = 11,800, not 59,000.
        Dictionary<string, object?> Row(object? share) => new()
        {
            ["Total"] = "59000.00", ["Subsidy"] = "47200", ["SubsidyLabel"] = "(80%)", ["StateSubsidy"] = "59000", ["StateSubsidyLabel"] = "(100%)",
            ["StateContributionAfterSubsidy"] = share, ["ApplicantContributionAfterSubsidy"] = ".00", ["SubsidyAmount"] = ".00", ["GstAfterSubsidy"] = ".00",
            ["TdsDeductible"] = "No",
        };
        var state = Assert.Single(ConsultancyPaymentSummary.Lines(Row(11800.00m), state: "ANDHRA PRADESH"), l => l.Label.StartsWith("Andhra Pradesh"));
        Assert.Equal(("Andhra Pradesh Govt. Subsidy (100%)", "- ₹ 11,800.00"), (state.Label, state.Value));
        // A state row whose share is nothing has no state line; a record without the column keeps the procedure's figure.
        Assert.DoesNotContain(ConsultancyPaymentSummary.Lines(Row(".00"), state: "ANDHRA PRADESH"), l => l.Label.StartsWith("Andhra Pradesh"));
        var old = Row(null);
        old.Remove("StateContributionAfterSubsidy");
        Assert.Equal("- ₹ 59,000.00", Assert.Single(ConsultancyPaymentSummary.Lines(old, state: "ANDHRA PRADESH"), l => l.Label.StartsWith("Andhra Pradesh")).Value);
    }

    [Fact]
    public void Certification_receipt_shows_the_Andhra_Pradesh_share_after_the_central_subsidy_with_or_without_the_joining_reward()
    {
        // 2026-12-17: the certification receipt and mail had the same overstatement (the state percentage of the whole fee).
        // Fee 59,000, central 80 %, state 100 % of the rest: 11,800 as the payment page shows; with the reward, the stored share too.
        Dictionary<string, object?> Row(string coupon, object? share) => new()
        {
            ["Total"] = "59000.00", ["UseCoupon"] = coupon, ["Coupon"] = "5000", ["TotalAfterCoupon"] = "54000.00",
            ["Subsidy"] = "47200", ["SubsidyCoupon"] = "43200", ["SubsidyLabel"] = "(80%)",
            ["StateSubsidy"] = "59000", ["StateSubsidyCoupon"] = "54000", ["StateSubsidyLabel"] = "(100%)",
            ["StateContributionAfterSubsidy"] = share, ["ApplicantContributionAfterSubsidy"] = ".00", ["SubsidyAmount"] = ".00",
            ["GstAfterSubsidy"] = ".00", ["TdsDeductible"] = "No",
        };
        string? State(Dictionary<string, object?> row) =>
            PaymentSummary.Lines(row, "ANDHRA PRADESH").SingleOrDefault(l => l.Label.StartsWith("Andhra Pradesh"))?.Value;
        Assert.Equal("- ₹ 11,800.00", State(Row("No", 11800.00m)));
        Assert.Equal("- ₹ 10,800.00", State(Row("Yes", 10800.00m)));
        Assert.Null(State(Row("No", ".00")));
        // A record without the column keeps the procedure's figure.
        var old = Row("Yes", null);
        old.Remove("StateContributionAfterSubsidy");
        Assert.Equal("- ₹ 54,000.00", State(old));
    }

    [Fact]
    public async Task Zero_payment_the_procedure_did_not_record_is_not_reported_as_paid()
    {
        SetFees(payable: "0.00", stateLabel: "(20%)");
        _host.Sql.Procs["SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"] = _ => FakeSql.Sets();   // milestone not opened
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices());
        Assert.StartsWith("The payment could not be recorded", await r.ProblemTitle());
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Gstin_must_be_verified_here_and_match_the_udyam_pan()
    {
        var client = await SignedInAsync();
        Assert.Equal("Please verify the GSTIN first.", await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(gstin: true))).ProblemTitle());

        // A GSTIN verified on the certification payment page does not count here.
        await client.PostAsJsonAsync("/api/msme/payments/gstin", new { certification = "Silver", gstin = Gstin });
        Assert.Equal("Please verify the GSTIN first.", await (await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(gstin: true))).ProblemTitle());

        var verify = await client.PostAsJsonAsync($"{Api}/gstin", new { certification = "Silver", gstin = Gstin });
        Assert.True((await verify.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("panMatches").GetBoolean());

        var ok = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(gstin: true, tds: "7.5"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var basic = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Equal(Gstin, FakeSql.Arg(basic.Args, "Gstin"));
        Assert.Equal("Yes", FakeSql.Arg(basic.Args, "UnitGstin"));
        Assert.Equal("7.5", FakeSql.Arg(basic.Args, "Tds"));
        Assert.Equal("ABCD12345E", FakeSql.Arg(basic.Args, "Tan"));
        var request = CcAvenueCrypto.ParseResponse(CcAvenueCrypto.Decrypt(
            (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("encRequest").GetString()!, TestHost.WorkingKey));
        Assert.Equal("21600.00", request["amount"]);

        // A GSTIN of another PAN is refused at checkout even when verified.
        await client.PostAsJsonAsync($"{Api}/gstin", new { certification = "Silver", gstin = "09PQRST6789K1Z2" });
        var other = await client.PostAsJsonAsync($"{Api}/Silver/checkout", new { useReward = false, gstinApplicable = true, gstin = "09PQRST6789K1Z2", tdsDeductible = false });
        Assert.Equal("PAN registered in your Udyam portal is not matching with given GSTIN Number.", await other.ProblemTitle());
    }

    [Fact]
    public async Task Pan_correction_needs_a_verified_gstin_and_uses_the_pan_from_the_database()
    {
        // The office mailbox (read before the first request: the settings are cached).
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new Zed.Core.Data.PortalSettings.SettingRow(Zed.Core.Email.EmailAddresses.RegistrationCc, "office@zed.test")];
        var client = await SignedInAsync();
        Assert.Equal("Please verify the GSTIN first.",
            await (await client.PostAsJsonAsync($"{Api}/pan", new { certification = "Silver", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K" })).ProblemTitle());

        await client.PostAsJsonAsync($"{Api}/gstin", new { certification = "Silver", gstin = "09PQRST6789K1Z2" });
        // The unit has a PAN on record (ABCDE1234F): the verified GSTIN's PAN replaces it, and the office is told.
        var changed = await client.PostAsJsonAsync($"{Api}/pan", new { certification = "Silver", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var replaced = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MESE_UPDATE_PAN");
        Assert.Equal("ABCDE1234F", FakeSql.Arg(replaced.Args, "PanNo"));
        Assert.Equal("PQRST6789K", FakeSql.Arg(replaced.Args, "UpdatedPanNo"));
        var notice = Assert.Single(_host.Email.Sent, m => m.Subject.StartsWith("PAN changed on the payment page - ", StringComparison.Ordinal));
        Assert.Equal("office@zed.test", notice.To);
        Assert.Contains("ABCDE1234F", notice.HtmlBody);
        Assert.Contains("PQRST6789K", notice.HtmlBody);
        Assert.Contains("09PQRST6789K1Z2", notice.HtmlBody);

        // No PAN on record: the verified GSTIN's PAN is recorded, as before.
        SetFees(payable: "23600.00", pan: null);
        var ok = await client.PostAsJsonAsync($"{Api}/pan", new { certification = "Silver", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K", zedId = "ZEDMSME999999", panNo = "XXXXX0000X" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var update = _host.Sql.Calls.Last(c => c.Name == "SP_MESE_UPDATE_PAN");
        Assert.Equal(Me, FakeSql.Arg(update.Args, "ZedId"));
        Assert.Null(FakeSql.Arg(update.Args, "PanNo"));
        Assert.Equal("PQRST6789K", FakeSql.Arg(update.Args, "UpdatedPanNo"));
    }

    // ----- gateway callback -----

    private static FormUrlEncodedContent Encrypted(string plain, string key = TestHost.WorkingKey) =>
        new(new Dictionary<string, string> { ["encResp"] = CcAvenueCrypto.Encrypt(plain, key) });

    private static string Paid(string orderId = OrderId, string amount = "23600.00", string zedId = Me, string level = "Silver", string status = "Success", string param3 = "Milestone 2") =>
        $"order_id={orderId}&tracking_id=999&order_status={status}&amount={amount}&merchant_param1={zedId}&merchant_param2={level}&merchant_param3={param3}";

    private HttpClient Gateway() => _host.CreateClient(new() { AllowAutoRedirect = false });

    [Fact]
    public async Task Successful_callback_records_the_milestone_mails_the_unit_and_the_agency()
    {
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid()));

        Assert.Equal(HttpStatusCode.SeeOther, r.StatusCode);
        Assert.Equal("/msme/payment/consultancy-result?status=success&certification=Silver&milestone=2", r.Headers.Location!.OriginalString);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure);
        Assert.Equal("Success", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Equal(Me, FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "Certification"));
        Assert.Equal(OrderId, FakeSql.Arg(call.Args, "TransactionId"));
        Assert.False(Called("SP_MSME_PAYMENT_GATEWAY_DETAILS"));

        Assert.Contains(_host.Email.Sent, m => m.Subject == $"ZED Handholding Support (Milestone 2) Payment Confirmation Details - {Me}" && m.To == "pledge@acme.test");
        var agency = Assert.Single(_host.Email.Sent, m => m.To == "agency@consultant.test");
        Assert.StartsWith("Allocation of MSME for Handholding Support (Milestone 2)", agency.Subject);
        Assert.Contains("Implementation &amp; Progress Review 1", agency.HtmlBody);
        // The Consultancy portal's own sign-in page, not the old portal's /Consultancy/User/Login.
        Assert.DoesNotContain("/User/Login", agency.HtmlBody);
        Assert.Contains("/Consultancy/login", agency.HtmlBody);
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "PDFs", "SA", Me, "Silver_Milestone2_Payment_Receipt.pdf")));
        // One Admin: the parameters not used in consultancy come out of the milestone's copy, once.
        var removed = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql);
        Assert.Equal((Me, "Silver"), (FakeSql.Arg(removed.Args, "ZedId"), FakeSql.Arg(removed.Args, "Certification")));
        // 2026-12-19 (migration 0253): then the case's copy of the Admin's settings (its milestone 1 copy kept).
        var copy = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.CopySql);
        Assert.Equal((Me, "Silver"), (FakeSql.Arg(copy.Args, "ZedId"), FakeSql.Arg(copy.Args, "Certification")));
        var names = _host.Sql.Calls.Select(c => c.Name).ToList();
        Assert.True(names.IndexOf(Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql)
            < names.IndexOf(Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.CopySql));
    }

    [Theory]
    [InlineData(3, 0, "Milestone 2")]   // another order already opened milestone 2
    [InlineData(2, 1, "Milestone 2")]   // milestone 2 already has a payment
    [InlineData(2, 0, "Milestone 3")]   // response says another milestone
    public async Task Callback_for_a_milestone_that_is_not_due_is_recorded_as_failed(int due, int payments, string param3)
    {
        _dueMilestone = due;
        _milestonePayments = payments;
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid(param3: param3)));

        Assert.StartsWith("/msme/payment/consultancy-result?status=failure&certification=Silver", r.Headers.Location!.OriginalString);
        Assert.Contains("message=", r.Headers.Location!.OriginalString);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure);
        Assert.Equal(ConsultancyGateway.MilestoneMismatch, FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Callback_with_a_different_amount_is_recorded_as_failed()
    {
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid(amount: "1.00")));
        Assert.StartsWith("/msme/payment/consultancy-result?status=failure", r.Headers.Location!.OriginalString);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure);
        Assert.Equal("AmountMismatch", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", Me, "Silver")]   // unknown order (e.g. a certification order)
    [InlineData(OrderId, "ZEDMSME999999", "Silver")]                     // other unit
    [InlineData(OrderId, Me, "Gold")]                                    // other level
    public async Task Callback_that_does_not_match_an_order_changes_nothing(string orderId, string zedId, string level)
    {
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid(orderId, zedId: zedId, level: level)));
        Assert.StartsWith("/msme/payment/consultancy-result?status=failure", r.Headers.Location!.OriginalString);
        Assert.False(Called(ConsultancyGateway.Procedure));
        Assert.Empty(_host.Email.Sent);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql);
    }

    [Fact]
    public async Task Forged_or_wrongly_encrypted_callbacks_are_rejected()
    {
        var forged = await Gateway().PostAsync(Callback, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["order_id"] = OrderId, ["order_status"] = "Success", ["merchant_param1"] = Me, ["encResp"] = "not-hex",
        }));
        var wrongKey = await Gateway().PostAsync(Callback, Encrypted(Paid(), "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"));
        var mobileKey = await Gateway().PostAsync(Callback, Encrypted(Paid(), MobileKey));

        foreach (var r in new[] { forged, wrongKey, mobileKey })
            // 2026-12-19 (security review H-01): the one answer of every refused response (undecryptable or unmatched).
            Assert.Equal("/msme/payment/consultancy-result?status=failure&certification=&message=" +
                Uri.EscapeDataString(Zed.Portal.Features.Payments.CcAvenueResponseProcessor.UnmatchedMessage), r.Headers.Location!.OriginalString);
        Assert.False(Called(ConsultancyGateway.Procedure));
    }

    [Fact]
    public async Task Repeated_callbacks_are_idempotent()
    {
        _host.Sql.Queries[Orders] = _ => [new { ZedId = Me, Certification = "Silver", Amount = 23600.00m, PaymentStatus = "Success" }];
        _dueMilestone = 3;   // the first response already opened milestone 2
        var again = await Gateway().PostAsync(Callback, Encrypted(Paid()));
        Assert.Equal("/msme/payment/consultancy-result?status=success&certification=Silver&milestone=2", again.Headers.Location!.OriginalString);
        Assert.False(Called(ConsultancyGateway.Procedure));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task A_success_the_database_did_not_record_is_not_completed()
    {
        _host.Sql.Procs[ConsultancyGateway.Procedure] = _ => throw new DuplicateResponse();   // e.g. a deadlock: nothing recorded
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid()));
        Assert.StartsWith("/msme/payment/consultancy-result?status=failure&certification=Silver", r.Headers.Location!.OriginalString);
        Assert.Contains("could%20not%20be%20recorded", r.Headers.Location!.OriginalString);
        // No receipt, mail or parameter removal for a payment that is not recorded.
        Assert.Empty(_host.Email.Sent);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql);
    }

    [Fact]
    public async Task A_repeat_that_lost_the_race_to_the_first_response_completes_nothing()
    {
        var reads = 0;
        // Pending when the repeat reads it, recorded by the first response by the time its own procedure call fails.
        _host.Sql.Queries[Orders] = _ => [new { ZedId = Me, Certification = "Silver", Amount = 23600.00m, PaymentStatus = ++reads == 1 ? "Pending" : "Success" }];
        _host.Sql.Procs[ConsultancyGateway.Procedure] = _ => throw new DuplicateResponse();
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid()));
        Assert.StartsWith("/msme/payment/consultancy-result?status=success&certification=Silver", r.Headers.Location!.OriginalString);
        Assert.Empty(_host.Email.Sent);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql);
    }

    [Fact]
    public async Task Aborted_payment_is_recorded_with_the_gateway_message()
    {
        _host.Sql.Procs[ConsultancyGateway.Procedure] = _ => throw new DuplicateResponse();   // the procedure may raise; still answered
        var r = await Gateway().PostAsync(Callback, Encrypted(Paid(status: "Aborted") + "&status_message=Cancelled by user"));
        Assert.Equal("/msme/payment/consultancy-result?status=failure&certification=Silver&milestone=2&message=Cancelled%20by%20user", r.Headers.Location!.OriginalString);
        Assert.Equal("Aborted", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure).Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Successful_callback_queues_the_consultancy_invoice_and_receipt_for_the_milestone()
    {
        var erp = new FakeErp();
        using var host = _host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IErpFinanceService>();
            s.AddSingleton<IErpFinanceService>(erp);
        }));

        await host.CreateClient(new() { AllowAutoRedirect = false }).PostAsync(Callback, Encrypted(Paid()));

        var pushes = await erp.WaitAsync(2);
        Assert.Equal([ErpDocument.Invoice, ErpDocument.Receipt], pushes.Select(p => p.Document));
        Assert.All(pushes, p =>
        {
            Assert.Equal("CONSULTANCY", p.ModuleName);
            Assert.Equal(Me, p.ZedId);
            Assert.Equal("Silver", p.Certification);
            Assert.Equal("2", p.MileStoneNo);
        });
    }

    // ----- mobile app -----

    private readonly FakeMobileGateway _mobile = new();

    private WebApplicationFactory<Program> App(string deviceBinding = "Monitor") => _host.WithWebHostBuilder(b =>
    {
        b.UseSetting("CcAvenue:MobileAccessCode", "AVMOBILE");
        b.UseSetting("CcAvenue:MobileWorkingKey", MobileKey);
        b.UseSetting("Mobile:DeviceBinding", deviceBinding);
        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ICcAvenueMobileClient>();
            s.AddSingleton<ICcAvenueMobileClient>(_mobile);
        });
    });

    private static Dictionary<string, string> AppRequest(string level = "Silver", string? paymentRefId = "31", string? amount = null) => new()
    {
        ["ZedId"] = Me, ["Certification"] = level, ["UseCoupon"] = "No", ["UnitGstin"] = "No", ["TdsDeductible"] = "No",
        ["PaymentRefId"] = paymentRefId ?? "", ["Amount"] = amount ?? "", ["deviceInfo.deviceId"] = "device-1",
    };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task App_GetToken_creates_a_server_order_and_returns_what_the_sdk_needs()
    {
        var r = await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(amount: "23600.00")));

        var json = await Json(r);
        Assert.Equal("1", json.GetProperty("status").GetString());
        var orderId = json.GetProperty("orderId").GetString()!;
        Assert.True(Guid.TryParse(orderId, out _));
        Assert.Equal("23600.00", json.GetProperty("amount").GetString());
        Assert.Equal("AVMOBILE", json.GetProperty("accessCode").GetString());
        Assert.Equal(MobilePaymentHashes.Sha512(orderId + "INR23600.00" + FakeMobileGateway.Token), json.GetProperty("requestHash").GetString());
        var basic = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Equal(orderId, FakeSql.Arg(basic.Args, "TransactionId"));
        Assert.Equal("31", FakeSql.Arg(basic.Args, "PaymentRefId"));
        Assert.Equal([orderId], _mobile.TokenCalls.ToArray());
    }

    [Theory]
    [InlineData("7", null)]          // another fee row
    [InlineData("31", "1.00")]       // another amount
    public async Task App_GetToken_refuses_a_tampered_fee_row_or_amount(string paymentRefId, string? amount)
    {
        var json = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(paymentRefId: paymentRefId, amount: amount))));
        Assert.Equal("0", json.GetProperty("status").GetString());
        Assert.Equal("The fee details have changed. Please open the payment screen again.", json.GetProperty("errorMessage").GetString());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    /// <summary>
    /// 2026-12-03: the Consultancy portal's joining reward switch (ZED_CONSULTANT's dbo.V4Settings) off: the page is told, a reward
    /// is refused on the web and in the app, and the app's fee list has no WithCoupon row and JoiningReward Enabled 0.
    /// </summary>
    [Theory]
    [InlineData("off")]
    [InlineData("ended")]      // 2026-12-29: the Admin's end date was yesterday
    [InlineData("future")]     // it starts tomorrow
    [InlineData("year over")]  // on, but the unit registered more than 1 year ago
    public async Task A_joining_reward_that_does_not_apply_is_refused_on_the_web_and_in_the_app(string why)
    {
        var today = JoiningRewardSwitch.Today;
        _host.Sql.Queries[JoiningRewardSwitch.OtherSql(global::Zed.Core.Http.PortalSystem.Consultancy)] = _ => why switch
        {
            "off" => FakeSql.RewardRule("0"),
            "ended" => FakeSql.RewardRule("1", to: today.AddDays(-1)),
            "future" => FakeSql.RewardRule("1", from: today.AddDays(1)),
            _ => FakeSql.RewardRule("1", today.AddDays(-1), today.AddYears(1)),
        };
        if (why == "year over") _host.Sql.Queries[JoiningRewardSwitch.UnitSql] = _ => [FakeSql.RewardUnit(today.AddYears(-1).AddDays(-1))];
        var refusal = why == "year over" ? JoiningRewardSwitch.TimeOverMessage : JoiningRewardSwitch.OffMessage;
        var client = await SignedInAsync();

        var options = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/options");
        Assert.False(options.GetProperty("joiningRewardOn").GetBoolean());
        Assert.False(options.GetProperty("rewardAvailable").GetBoolean());
        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Choices(reward: true));
        Assert.Equal(refusal, await r.ProblemTitle());

        var request = AppRequest(amount: "23600.00");
        request["UseCoupon"] = "Yes";
        var app = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(request)));
        Assert.Equal(("0", refusal), (app.GetProperty("status").GetString(), app.GetProperty("errorMessage").GetString()));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        var list = await Json(await App().CreateClient().PostAsync("/Msme/GetConsultancyPaymentDetailsByType",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["certification"] = "Silver", ["deviceInfo.deviceId"] = "device-1" })));
        Assert.Equal(0, list.GetProperty("WithCoupon").GetArrayLength());
        Assert.Equal(1, list.GetProperty("WithOutCoupon").GetArrayLength());
        Assert.Equal(0, list.GetProperty("JoiningReward")[0].GetProperty("Enabled").GetInt32());
    }

    [Fact]
    public async Task App_GetToken_checks_the_milestone_rules()
    {
        _status = HandholdingTests.Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        var json = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest())));
        Assert.Equal("Milestone 1 must be completed and accepted before Milestone 2 can be paid.", json.GetProperty("errorMessage").GetString());
        var bronze = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(level: "Bronze"))));
        Assert.Equal("Invalid details.", bronze.GetProperty("errorMessage").GetString());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    /// <summary>2026-12-29: the app's payment too: nothing new while the certificate is not active, a started handholding goes on.</summary>
    [Fact]
    public async Task App_GetToken_needs_an_active_certificate_for_a_new_handholding_only()
    {
        Certificate("Bronze", "SUSPENDED");
        var goesOn = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(amount: "23600.00"))));
        Assert.Equal("1", goesOn.GetProperty("status").GetString());
        var paid = _host.Sql.Calls.Count(c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS");
        _status = HandholdingTests.Status();
        var refused = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(amount: "23600.00"))));
        Assert.Equal("Your Bronze certificate is suspended. Handholding support opens again once the certificate is active.", refused.GetProperty("errorMessage").GetString());
        Assert.Equal(paid, _host.Sql.Calls.Count(c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Fact]
    public async Task App_GetToken_takes_only_a_gstin_protean_verifies()
    {
        var request = AppRequest(amount: "23600.00");
        request["UnitGstin"] = "Yes";
        request["Gst"] = Gstin;

        _host.Gstin.Valid = false;
        var refused = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(request)));
        Assert.Equal(("0", "Invalid GSTIN."), (refused.GetProperty("status").GetString(), refused.GetProperty("errorMessage").GetString()));
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        _host.Gstin.Valid = true;
        var ok = await Json(await App().CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(request)));
        Assert.Equal("1", ok.GetProperty("status").GetString());
        Assert.Equal(Gstin, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS").Args, "Gstin"));
        Assert.Equal([Gstin, Gstin], _host.Gstin.Calls.ToArray());
    }

    // ----- reconciliation push -----

    private void ReconciliationOrder(int orderMilestone, int dueMilestone, int payments, Func<string?> status)
    {
        _host.Sql.Queries[Orders] = args =>
            FakeSql.Arg(args, "TransactionId") == OrderId ? [new { ZedId = Me, Certification = "Silver", Amount = 23600.00m, PaymentStatus = status() }] : [];
        _host.Sql.Queries[ConsultancyGateway.MilestoneQuery] = args =>
            FakeSql.Arg(args, "TransactionId") == OrderId ? [new { OrderMilestone = (int?)orderMilestone, DueMilestone = dueMilestone, Payments = payments }] : [];
    }

    private static string Pushed(int milestone) =>
        $"order_id={OrderId}&order_status=Success&order_mer_param1={Me}&order_mer_param2=Silver&order_mer_param3=Milestone {milestone}&order_amt=23600.00";

    [Fact]
    public async Task Reconciliation_of_a_late_milestone_1_payment_does_not_open_milestone_2()
    {
        // Milestone 1 was paid (another order) and completed; this order of milestone 1 is paid late.
        ReconciliationOrder(orderMilestone: 1, dueMilestone: 2, payments: 1, status: () => null);
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "CONSULTANCY" }]);

        var r = await Gateway().PostAsync("/Pay/UpdatePaymentReconciliationStatus", Encrypted(Pushed(1), TestHost.ReconciliationKey));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // Recorded as not paid (the gateway procedure would open the next milestone for any successful order).
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
        Assert.Equal(ConsultancyGateway.MilestoneMismatch, FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ConsultancyParameters.RemoveSql);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Reconciliation_that_records_the_milestone_due_completes_it_once()
    {
        string? status = null;
        ReconciliationOrder(orderMilestone: 2, dueMilestone: 2, payments: 0, status: () => status);
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = args =>
        {
            if (FakeSql.Arg(args, "PaymentStatus") == "Success") status = "Success";
            return FakeSql.Sets([new { ModuleName = "CONSULTANCY" }]);
        };

        await Gateway().PostAsync("/Pay/UpdatePaymentReconciliationStatus", Encrypted(Pushed(2), TestHost.ReconciliationKey));
        Assert.Equal("Success", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION").Args, "PaymentStatus"));
        // The module's completion: the parameters not used in consultancy, receipt and mails.
        Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyParameters.RemoveSql);
        Assert.Contains(_host.Email.Sent, m => m.Subject == $"ZED Handholding Support (Milestone 2) Payment Confirmation Details - {Me}");
        var mails = _host.Email.Sent.Count;

        // The browser callback that follows finds the order paid: nothing is recorded or completed again.
        var browser = await Gateway().PostAsync(Callback, Encrypted(Paid()));
        Assert.StartsWith(ConsultancyCallbackController.ResultPage + "?status=success", browser.Headers.Location!.OriginalString);
        Assert.False(Called(ConsultancyGateway.Procedure));
        Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyParameters.RemoveSql);
        Assert.Equal(mails, _host.Email.Sent.Count);
    }

    [Fact]
    public async Task App_GetTokenRSA_answers_only_for_a_pending_handholding_order()
    {
        _host.Sql.Queries["SELECT TransactionId, PaymentStatus FROM ZED_CONSULTANT.dbo.PaymentGatewayTransactions"] = args =>
            FakeSql.Arg(args, "TransactionId") == OrderId ? [new { TransactionId = OrderId, PaymentStatus = (string?)null }] : [];
        var client = App().CreateClient();

        Assert.Equal(FakeMobileGateway.RsaKey, await client.GetStringAsync($"/ConsultancyPay/GetTokenRSA?orderId={OrderId}"));
        Assert.Equal("!ERROR!Invalid order.", await client.GetStringAsync("/ConsultancyPay/GetTokenRSA?orderId=100001"));
        Assert.Equal("!ERROR!Invalid order.", await client.GetStringAsync("/ConsultancyPay/GetTokenRSA?orderId=../x"));
        Assert.Equal([OrderId], _mobile.RsaCalls.ToArray());
    }

    [Fact]
    public async Task App_response_is_verified_with_the_mobile_key_and_recorded_by_the_consultancy_procedure()
    {
        var client = App().CreateClient();

        var web = await client.PostAsync("/ConsultancyPay/successtransmobile", Encrypted(Paid(), TestHost.WorkingKey));
        Assert.Contains("<td>order_status</td>", await web.Content.ReadAsStringAsync());
        Assert.Contains("Payment Failed", await web.Content.ReadAsStringAsync());
        Assert.False(Called(ConsultancyGateway.Procedure));

        var ok = await client.PostAsync("/ConsultancyPay/successtransmobile", Encrypted(Paid(), MobileKey));
        var page = await ok.Content.ReadAsStringAsync();
        Assert.Contains("Registration Successful!", page);
        Assert.Contains("<td>Success</td>", page);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure);
        Assert.Equal("Success", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Contains(_host.Email.Sent, m => m.Subject.StartsWith("ZED Handholding Support (Milestone 2)", StringComparison.Ordinal));

        // The failure address records the consultancy order too (the old one wrote to the certification orders).
        _host.Sql.Calls.Clear();
        var failed = await client.PostAsync("/ConsultancyPay/failuretransmobile", Encrypted(Paid(status: "Failure"), MobileKey));
        Assert.Contains("<td>Failure</td>", await failed.Content.ReadAsStringAsync());
        Assert.Equal("Failure", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == ConsultancyGateway.Procedure).Args, "PaymentStatus"));
        Assert.False(Called("SP_SA_PAYMENT_UPDATE_RESPONSE"));
    }

    [Fact]
    public async Task App_zero_payment_only_for_a_zero_state_subsidy_row()
    {
        var client = App().CreateClient();
        var due = await Json(await client.PostAsync("/ConsultancyPay/SubmitZeroPaymentDetails", new FormUrlEncodedContent(AppRequest())));
        Assert.Equal("Payment is due for this milestone. Please pay online.", due.GetProperty("errorMessage").GetString());
        Assert.False(Called("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));

        SetFees(payable: "0.00", stateLabel: "(20%)");
        var ok = await Json(await client.PostAsync("/ConsultancyPay/SubmitZeroPaymentDetails", new FormUrlEncodedContent(AppRequest())));
        Assert.Equal("1", ok.GetProperty("status").GetString());
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS").Args, "ZedId"));
        // The unit's confirmation, and (2026-12-17) the Consultant Organisation's allocation of milestone 2.
        Assert.Single(_host.Email.Sent, m => m.To == "pledge@acme.test");
        Assert.Single(_host.Email.Sent, m => m.To == "agency@consultant.test");
    }

    [Fact]
    public async Task App_fee_list_keeps_the_named_dataset_layout()
    {
        var client = App().CreateClient();
        var json = await Json(await client.PostAsync("/Msme/GetConsultancyPaymentDetailsByType",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["certification"] = "silver" })));
        Assert.Equal(31, json.GetProperty("WithOutCoupon")[0].GetProperty("Id").GetInt32());
        Assert.Equal(1, json.GetProperty("CouponStatus").GetArrayLength());
        Assert.Equal("Silver", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS").Args, "Certification"));

        // Milestone in progress: the procedure returns no result sets (the old action failed).
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"] = _ => FakeSql.Sets();
        var empty = await Json(await client.PostAsync("/Msme/GetConsultancyPaymentDetailsByType",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["certification"] = "Silver" })));
        Assert.Equal(0, empty.GetProperty("WithCoupon").GetArrayLength());
    }

    [Theory]
    [InlineData(nameof(ConsultancyMobilePaymentController.GetToken))]
    [InlineData(nameof(ConsultancyMobilePaymentController.SubmitZeroPaymentDetails))]
    [InlineData(nameof(ConsultancyMobilePaymentController.GetConsultancyPaymentDetailsByType))]
    public void App_unit_actions_are_device_bound_to_the_zed_id(string action)
    {
        var bound = typeof(ConsultancyMobilePaymentController).GetMethod(action)!.GetCustomAttribute<DeviceBoundAttribute>();
        Assert.NotNull(bound);
        Assert.Equal(MobileApps.Msme, bound.App);
        Assert.Equal(["zedId"], bound.UserFields);
    }

    [Fact]
    public async Task Enforced_device_binding_refuses_an_unknown_device()
    {
        _host.Sql.Queries["SELECT DeviceId FROM dbo.MobileDeviceBindings"] = _ => ["device-1"];
        var stranger = AppRequest();
        stranger["deviceInfo.deviceId"] = "someone-else";
        var refused = await Json(await App("Enforce").CreateClient().PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(stranger)));
        Assert.Equal("0", refused.GetProperty("status").GetString());
        Assert.False(Called("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    // ----- fakes -----

    private sealed class DuplicateResponse() : DbException("Conversion failed when converting the varchar value 'ABC' to data type bit.");

    private sealed class FakeErp : IErpFinanceService
    {
        private readonly ConcurrentQueue<ErpPush> _pushes = new();

        public Task PushAsync(ErpPush push, CancellationToken ct = default)
        {
            _pushes.Enqueue(push);
            return Task.CompletedTask;
        }

        public async Task<List<ErpPush>> WaitAsync(int count)
        {
            for (var i = 0; i < 100 && _pushes.Count < count; i++) await Task.Delay(50);
            return [.. _pushes];
        }
    }

    private sealed class FakeMobileGateway : ICcAvenueMobileClient
    {
        public const string Token = "SECURE-TOKEN-1";
        public const string RsaKey = "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAtest";
        public ConcurrentQueue<string> TokenCalls { get; } = new();
        public ConcurrentQueue<string> RsaCalls { get; } = new();

        public Task<SecureTokenResponse?> GetSecureTokenAsync(string orderId, CancellationToken ct)
        {
            TokenCalls.Enqueue(orderId);
            return Task.FromResult<SecureTokenResponse?>(new SecureTokenResponse { responseStatus = "Successful", secureToken = Token });
        }

        public Task<string> GetRsaKeyAsync(string orderId, CancellationToken ct)
        {
            RsaCalls.Enqueue(orderId);
            return Task.FromResult(RsaKey);
        }
    }
}

/// <summary>ErpFinanceService: the CONSULTANCY module (invoice and receipt per milestone, no customer).</summary>
public sealed class ConsultancyPaymentErpTests
{
    private readonly FakeSql _sql = new();
    private readonly List<Uri> _posted = [];

    private ErpFinanceService Service() => new(
        new HttpClient(new StubHandler(_posted)), _sql,
        Options.Create(new ErpOptions { TenantId = "tenant", ClientId = "id", ClientSecret = "secret", CompanyBaseUrl = "https://erp.example.test/company" }),
        new InvoicesOnSettings(), NullLogger<ErpFinanceService>.Instance);

    public ConsultancyPaymentErpTests()
    {
        foreach (var proc in new[] { "SP_API_FINANCE_CONSULTANCY_GET_INVOICE_DETAILS", "SP_API_FINANCE_CONSULTANCY_GET_RECEIPT_DETAILS" })
            _sql.Procs[proc] = _ => FakeSql.Sets([new { TADA_Invoice_No = "ZEDM/2627/1", Applied_to_invoice = "ZEDM/2627/1", Quantity = 1, Amount_Received = 23600.00m }]);
    }

    [Theory]
    [InlineData(ErpDocument.Invoice, "SP_API_FINANCE_CONSULTANCY_GET_INVOICE_DETAILS", "Import_Invoice_Data_Excel")]
    [InlineData(ErpDocument.Receipt, "SP_API_FINANCE_CONSULTANCY_GET_RECEIPT_DETAILS", "Import_Receipt_Data_Excel")]
    public async Task Consultancy_loads_its_own_data_for_the_milestone(ErpDocument document, string procedure, string endpoint)
    {
        await Service().PushAsync(new ErpPush("ZEDMSME000001", "Silver", document, "CONSULTANCY", "2"));

        var load = Assert.Single(_sql.Calls, c => c.Name == procedure);
        Assert.Equal("2", FakeSql.Arg(load.Args, "LatestMileStoneNo"));
        Assert.Equal("Silver", FakeSql.Arg(load.Args, "Certification"));
        Assert.EndsWith("/" + endpoint, Assert.Single(_posted).AbsolutePath);
        var log = Assert.Single(_sql.Calls, c => c.Name == "SP_API_FINANCE_UNIT_DETAILS_RESPONSE");
        Assert.Equal("CONSULTANCY", FakeSql.Arg(log.Args, "ModuleName"));
        Assert.Equal("2", FakeSql.Arg(log.Args, "LatestMileStoneNo"));
    }

    [Fact]
    public async Task Consultancy_has_no_customer_posting_and_other_modules_pass_no_milestone()
    {
        await Service().PushAsync(new ErpPush("ZEDMSME000001", "Silver", ErpDocument.Customer, "CONSULTANCY", "2"));
        Assert.Empty(_sql.Calls);
        Assert.Empty(_posted);

        _sql.Procs["SP_API_FINANCE_GET_INVOICE_DETAILS"] = _ => FakeSql.Sets([new { TADA_Invoice_No = "ZEDM/2627/1" }]);
        await Service().PushAsync(new ErpPush("ZEDMSME000001", "Bronze", ErpDocument.Invoice));
        Assert.Null(FakeSql.Arg(Assert.Single(_sql.Calls, c => c.Name == "SP_API_FINANCE_GET_INVOICE_DETAILS").Args, "LatestMileStoneNo"));
    }

    private sealed class StubHandler(List<Uri> posted) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "login.microsoftonline.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = "token" }) });
            posted.Add(request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }
}
