using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Payments;

namespace Zed.Main.Api.Tests;

public sealed class CcAvenueCryptoTests
{
    // Produced by the vendor library the MVC site uses (MCPG.CCA.Util.dll, CCA.Util.CCACrypto).
    private const string Key = "ABCDEF0123456789ABCDEF0123456789";
    private const string Plain = "order_id=1234&amount=10.00&currency=INR&merchant_param1=ZEDMSME000002&billing_name=Acme & Sons=";
    private const string Cipher = "1ad67b5c00a259e4fe47923f3042dd7d918f4d38094cc6f23b029035fd1a9041903ef20b61998f09fb53d1d5656d81edad2b71e9a20a0d9d59ec980cbee1a8691fb50e98cebf8354e0ac96a839edbc83f2fff15588a4162acd900aef7970c89c";

    [Fact]
    public void Encrypt_matches_the_vendor_library() => Assert.Equal(Cipher, CcAvenueCrypto.Encrypt(Plain, Key));

    [Fact]
    public void Decrypt_matches_the_vendor_library() => Assert.Equal(Plain, CcAvenueCrypto.Decrypt(Cipher, Key));

    [Fact]
    public void Checksum_matches_the_vendor_library() =>
        Assert.Equal("2215056900", CcAvenueCrypto.Checksum("12345", "1234", "10.00", "https://test.ccavenue.com/x", Key));

    [Fact]
    public void Wrong_key_does_not_decrypt() =>
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => CcAvenueCrypto.Decrypt(Cipher, "0000000000000000000000000000000X"));

    [Fact]
    public void Request_values_cannot_inject_parameters()
    {
        var request = CcAvenueCrypto.BuildRequest([new("billing_name", "Acme&amount=1.00"), new("amount", "100.00")]);
        Assert.Equal("billing_name=Acmeamount1.00&amount=100.00", request);
    }

    [Fact]
    public void Response_values_keep_everything_after_the_first_equals()
    {
        var r = CcAvenueCrypto.ParseResponse("order_id=7&status_message=Y=N&amount=10.00");
        Assert.Equal("Y=N", r["status_message"]);
        Assert.Equal("10.00", r["amount"]);
    }
}

public sealed class PaymentTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private const string Gstin = "09ABCDE1234F1Z5";      // PAN ABCDE1234F
    private readonly TestHost _host = new();

    public PaymentTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = _ =>
            FakeSql.Sets([new { UserId = Me, UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]);
        _host.Sql.Procs["SP_MSME_GET_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Me, PledgeEmailId = "pledge@acme.test", EnterpriseName = "Acme" }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", MobileNo = "9999999999", EnterpriseTypee = "Micro", CertOrReCert = "Certification", PaymentReceiptName = "_Payment_Receipt.pdf" }],
            [], [],
            [new { Total = "11800.00", UseCoupon = "No", Subsidy = "9440", SubsidyLabel = "(80%)", StateSubsidy = "0", ApplicantContributionAfterSubsidy = "2360.00", SubsidyAmount = "2000.00", GstAfterSubsidy = "360.00", TdsDeductible = "No" }]);
        SetFees(payable: "2360.00", rewardUsed: false);
        // Like the procedure: the amount follows the fee row and the TDS choice.
        _host.Sql.Procs["SP_MSME_PAYMENT_BASIC_DETAILS"] = args => FakeSql.Sets([new
        {
            AmountToBePaid = FakeSql.Arg(args, "Tds") switch { "1.5" => "2320.00", "7.5" => "2160.00", _ => "2360.00" }, TransactionId = "100001", MerchantParam3 = "Certification", EnterpriseName = "Acme & Co",
            PAddress = "Plot 4", MobileNo = "9999999999", PledgeEmailId = "pledge@acme.test", PStateName = "UP", PDistrictName = "Kanpur", PPin = "208001",
        }]);
    }

    public void Dispose() => _host.Dispose();

    private void SetFees(string? payable, bool rewardUsed, string? pan = "ABCDE1234F") =>
        _host.Sql.Procs["SP_MSME_GET_PAYMENT_DETAILS"] = _ => FakeSql.Sets(
            [new { Id = 11, Total = "11800.00", Coupon = "10000", TotalAfterCoupon = "1800.00", ApplicantContributionAfterSubsidy = "0.00", NetPaybleTds15 = "0.00", NetPaybleTds75 = "0.00", UdyamPanNo = pan }],
            [new { Id = 12, Total = "11800.00", ApplicantContributionAfterSubsidy = payable, NetPaybleTds15 = "2320.00", NetPaybleTds75 = "2160.00", UdyamPanNo = pan }],
            [new { IsCouponUsed = rewardUsed ? 1 : 0 }]);

    private async Task<HttpClient> SignedInAsync()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private static object Choices(bool reward = false, bool gstin = false, bool tds = false) => new
    {
        useReward = reward, gstinApplicable = gstin, gstin = gstin ? Gstin : null,
        tdsDeductible = tds, tds = tds ? "1.5" : null, tan = tds ? "ABCD12345E" : null,
        // Ignored by the API: the fee row, amount and ZED ID come from the database and the cookie.
        paymentRefId = "1", amount = "1.00", zedId = "ZEDMSME999999",
    };

    [Fact]
    public async Task Payment_endpoints_require_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/payments/Bronze/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices())).StatusCode);
    }

    [Fact]
    public async Task Options_refresh_the_enterprise_type_from_udyam_and_return_the_fee_rows()
    {
        _host.Udyam.Result = _host.Udyam.Result with { BasicDetails = new(_host.Udyam.Result.BasicDetails) { ["EnterpriseType"] = "Small" } };
        var client = await SignedInAsync();

        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/bronze/options");

        Assert.Equal("Bronze", json.GetProperty("certification").GetString());
        Assert.True(json.GetProperty("rewardAvailable").GetBoolean());
        Assert.Equal("2360.00", json.GetProperty("withoutReward").GetProperty("ApplicantContributionAfterSubsidy").GetString());
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_UPDATE_UDYAM_DETAILS");
        Assert.Equal("Small", FakeSql.Arg(update.Args, "EnterpriseType"));
        Assert.Equal(Me, FakeSql.Arg(update.Args, "ZedId"));
    }

    /// <summary>2026-12-03: a level the Admin opened to Services units only is refused to a Manufacturing unit (migration 0124).</summary>
    [Fact]
    public async Task A_level_open_to_the_other_sector_only_is_refused()
    {
        var client = await SignedInAsync();
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Users.UserSectorActivity.UnitSql] = _ => [new { Activity = "Manufacturing", TwoDigitActivity = "24 - Metals" }];
        _host.Sql.Queries[global::Zed.Portal.Features.Staff.Users.UserSectorActivity.SectorTypesSql] = _ => [new { SectorCode = "24", SectorType = "Manufacturing" }];
        _host.Sql.Queries[global::Zed.Portal.Features.CertLevels.LevelOpenTo.ReadSql] = _ => [new global::Zed.Portal.Features.CertLevels.LevelOpenTo.Row("Bronze", "Services")];

        var options = await client.GetAsync("/api/msme/payments/bronze/options");
        Assert.Equal(HttpStatusCode.BadRequest, options.StatusCode);
        Assert.Equal(global::Zed.Portal.Features.CertLevels.LevelOpenTo.Refused, await options.ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices())).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_GET_PAYMENT_DETAILS");

        // Open to Manufacturing (the unit's sector): as before.
        _host.Sql.Queries[global::Zed.Portal.Features.CertLevels.LevelOpenTo.ReadSql] = _ => [new global::Zed.Portal.Features.CertLevels.LevelOpenTo.Row("Bronze", "Manufacturing")];
        Assert.Equal("Bronze", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/bronze/options")).GetProperty("certification").GetString());
    }

    [Fact]
    public async Task Checkout_builds_an_encrypted_gateway_request_from_database_values()
    {
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices());
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("gateway", json.GetProperty("status").GetString());
        Assert.Equal("AVTEST", json.GetProperty("accessCode").GetString());
        var request = CcAvenueCrypto.ParseResponse(CcAvenueCrypto.Decrypt(json.GetProperty("encRequest").GetString()!, TestHost.WorkingKey));
        Assert.Equal("100001", request["order_id"]);
        Assert.Equal("2360.00", request["amount"]);
        Assert.Equal(Me, request["merchant_param1"]);
        Assert.Equal("Bronze", request["merchant_param2"]);
        Assert.Equal("Acme  Co", request["billing_name"]);
        Assert.EndsWith("/api/payments/ccavenue/response", request["redirect_url"]);

        var basic = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Equal("12", FakeSql.Arg(basic.Args, "PaymentRefId"));
        Assert.Equal(Me, FakeSql.Arg(basic.Args, "ZedId"));
    }

    [Fact]
    public async Task Checkout_refuses_when_the_procedure_amount_differs_from_the_fee_row()
    {
        _host.Sql.Procs["SP_MSME_PAYMENT_BASIC_DETAILS"] = _ => FakeSql.Sets([new { AmountToBePaid = "1.00", TransactionId = "100002" }]);
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices());
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith("The payment amount could not be confirmed", await r.ProblemTitle());
    }

    [Fact]
    public async Task Zero_amount_checkout_is_only_possible_when_the_fee_row_is_really_zero()
    {
        var client = await SignedInAsync();

        // With the reward the applicant contribution is 0, so the zero-payment path is used.
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        Assert.Equal("paid", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var zero = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_ZERO_PAYMENT_DETAILS");
        Assert.Equal("11", FakeSql.Arg(zero.Args, "PaymentRefId"));
        Assert.Equal("Yes", FakeSql.Arg(zero.Args, "UseCoupon"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_BASIC_DETAILS");

        // Receipt written where My Documents serves it, confirmation mailed.
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "PDFs", "SA", Me, "Bronze_Payment_Receipt.pdf")));
        Assert.Contains(_host.Email.Sent, m => m.Subject == $"ZED Certification Payment Confirmation Details - {Me}");
    }

    [Fact]
    public async Task Zedx_is_paid_only_once_the_admin_enables_it_and_then_its_flag_and_sector_questionnaire_are_set()
    {
        var client = await SignedInAsync();
        // Before migration 0028 / with ZED-X disabled: not offered.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/msme/payments/ZEDX/options")).StatusCode);
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
        [
            new Zed.Portal.Features.CertLevels.CertificationLevel("Bronze", "Bronze", 10, null, null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null),
            new Zed.Portal.Features.CertLevels.CertificationLevel("ZEDX", "ZED-X", 40, null, null, null, false, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000),
        ];
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices(reward: true))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_GET_PAYMENT_DETAILS");

        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
            [new Zed.Portal.Features.CertLevels.CertificationLevel("ZEDX", "ZED-X", 40, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000)];
        Assert.Equal("ZEDX", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/zedx/options")).GetProperty("certification").GetString());
        var r = await client.PostAsJsonAsync("/api/msme/payments/zedx/checkout", Choices(reward: true));
        Assert.Equal("paid", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal("ZEDX", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_ZERO_PAYMENT_DETAILS").Args, "Certification"));
        // After the payment: ZED-X's flag and the unit's NIC sector-wise questionnaire (migration 0029).
        var paid = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.Procedure);
        Assert.Equal((Me, "ZEDX"), (FakeSql.Arg(paid.Args, "ZedId"), FakeSql.Arg(paid.Args, "Certification")));
        // 2026-12-17 (the user): then the level's application, after the questionnaire is trimmed (it takes "no row yet" as the first payment).
        var names = _host.Sql.Calls.Select(c => c.Name).ToList();
        var application = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure);
        Assert.Equal((Me, "ZEDX"), (FakeSql.Arg(application.Args, "ZedId"), FakeSql.Arg(application.Args, "Certification")));
        Assert.True(names.IndexOf(Zed.Portal.Features.Payments.CertificationPaid.Procedure) < names.IndexOf(Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure));
        // 2026-12-19 (migration 0253): then the case's copy of the Admin's settings, once its record is made.
        var copy = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.CopyProcedure);
        Assert.Equal((Me, "ZEDX"), (FakeSql.Arg(copy.Args, "ZedId"), FakeSql.Arg(copy.Args, "Certification")));
        Assert.True(names.IndexOf(Zed.Portal.Features.Payments.CertificationPaid.ApplicationProcedure) < names.IndexOf(Zed.Portal.Features.Payments.CertificationPaid.CopyProcedure));
    }

    /// <summary>
    /// 2026-12-17 (the user: "if higher level certification rewarded to any MSME or applicant, he cannot go to the lower
    /// certification"): every level below the unit's highest valid certificate is refused, at the fee step and at checkout
    /// (the zero amount path too); the same level and the levels above stay open.
    /// </summary>
    [Fact]
    public async Task No_level_below_the_unit_s_highest_certificate_is_applied_for()
    {
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
            new[] { "Bronze", "Silver", "Gold", "ZEDX" }.Select((c, i) => new Zed.Portal.Features.CertLevels.CertificationLevel(c, c, (i + 1) * 10, null, null, null, true,
                c == "Bronze" ? "Desktop" : "Site", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null)).ToArray();
        // Gold certified (ZEDMSME998351 locally): Silver UPGRADED, Gold ACTIVE; nothing in progress.
        object[] certificates = [new { Certification = "Silver", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "UPGRADED" },
                                 new { Certification = "Gold", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "ACTIVE" }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql] = _ => certificates;
        _host.Sql.Procs["SP_MSME_GET_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Me, PledgeEmailId = "pledge@acme.test", EnterpriseName = "Acme" }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", MobileNo = "9999999999", EnterpriseTypee = "Micro" }],
            [new { BronzeStatus = 0, SilverStatus = 16, GoldStatus = 16 }]);
        var client = await SignedInAsync();

        foreach (var level in new[] { "Bronze", "Silver" })
        {
            var options = await client.GetAsync($"/api/msme/payments/{level}/options");
            Assert.Equal($"{level} certification cannot be applied for: your unit is certified at Gold.", await options.ProblemTitle());
            var r = await client.PostAsJsonAsync($"/api/msme/payments/{level}/checkout", Choices(reward: true));
            Assert.Equal($"{level} certification cannot be applied for: your unit is certified at Gold.", await r.ProblemTitle());
        }
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");

        // ZED-X (above) is open.
        Assert.Equal("ZEDX", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/ZEDX/options")).GetProperty("certification").GetString());
    }

    /// <summary>
    /// 2026-12-18 (the user: "if he already certified at higher level, he can never apply for lower level. However, if rejected,
    /// he can"): an expired (or withdrawn) Silver still closes Bronze; a rejected Silver (archived as ZedId_D_n) does not.
    /// </summary>
    [Fact]
    public async Task An_expired_higher_certificate_keeps_the_lower_level_closed_a_rejected_one_does_not()
    {
        FourLevels();
        Statuses(0, 0, 0);
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql] = _ => [];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.HeldCertificatesSql] = _ =>
            [new { Certification = "Silver", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "EXPIRED" }];
        var client = await SignedInAsync();

        const string refused = "Bronze certification cannot be applied for: your unit is certified at Silver.";
        Assert.Equal(refused, await (await client.GetAsync("/api/msme/payments/Bronze/options")).ProblemTitle());
        Assert.Equal(refused, await (await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices())).ProblemTitle());
        Assert.NotEqual("Silver certification cannot be applied for: your unit is certified at Silver.",
            await (await client.GetAsync("/api/msme/payments/Silver/options")).ProblemTitle());

        // Rejected Silver: nothing held, Bronze is not closed by a certificate.
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.HeldCertificatesSql] = _ => [];
        Assert.NotEqual(refused, await (await client.GetAsync("/api/msme/payments/Bronze/options")).ProblemTitle());
    }

    [Theory]
    [InlineData(new[] { "Bronze:6:CERTIFIED", "ZEDX:16:ACTIVE" }, "ZEDX")]
    [InlineData(new[] { "Bronze:6:UPGRADED", "Silver:16:ACTIVE" }, "Silver")]
    [InlineData(new[] { "Silver:16:UPGRADED", "Gold:16:SUSPENDED" }, "Gold")]
    [InlineData(new[] { "Bronze:6:PENDING" }, null)]          // at 6 without a certificate number or phase: not certified
    [InlineData(new[] { "Silver:6:REJECTED" }, null)]
    [InlineData(new string[0], null)]
    public void The_highest_valid_certificate_goes_by_the_levels_order(string[] rows, string? expected)
    {
        var certified = rows.Select(r => r.Split(':')).Select(p => new Zed.Portal.Features.Payments.Certifications.CertifiedLevel(p[0], int.Parse(p[1]), null, p[2]));
        Assert.Equal(expected, Zed.Portal.Features.Payments.Certifications.Highest(certified));
    }

    private void FourLevels() =>
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
            new[] { "Bronze", "Silver", "Gold", "ZEDX" }.Select((c, i) => new Zed.Portal.Features.CertLevels.CertificationLevel(c, c == "ZEDX" ? "ZED-X" : c, (i + 1) * 10,
                null, null, null, true, c == "Bronze" ? "Desktop" : "Site", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null)).ToArray();

    private void Statuses(int bronze, int silver, int gold) =>
        _host.Sql.Procs["SP_MSME_GET_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Me, PledgeEmailId = "pledge@acme.test", EnterpriseName = "Acme" }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", MobileNo = "9999999999", EnterpriseTypee = "Micro" }],
            [new { BronzeStatus = bronze, SilverStatus = silver, GoldStatus = gold }]);

    /// <summary>
    /// 2026-12-17 (ZEDCS review, reproduced locally): Gold-certified ZEDMSME998351 kept its old Silver record (16, UPGRADED),
    /// so BlockedBy skipped Silver ("already applied") and the gateway checkout went through. Now refused at the fee step and
    /// at checkout, also while its Gold is renewed (the Gold certificate kept as ZEDMSME998351_R_44, the new Gold case at 1).
    /// </summary>
    [Fact]
    public async Task A_gold_certified_unit_with_its_old_silver_record_cannot_pay_silver()
    {
        FourLevels();
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql] = _ =>
            [new { Certification = "Silver", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "UPGRADED" },
             new { Certification = "Gold", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "ACTIVE" }];
        Statuses(0, 16, 1);
        var client = await SignedInAsync();

        const string refused = "Silver certification cannot be applied for: your unit is certified at Gold.";
        Assert.Equal(refused, await (await client.GetAsync("/api/msme/payments/Silver/options")).ProblemTitle());
        Assert.Equal(refused, await (await client.PostAsJsonAsync("/api/msme/payments/Silver/checkout", Choices())).ProblemTitle());
        Assert.Equal(refused, await (await client.PostAsJsonAsync("/api/msme/payments/Silver/checkout", Choices(reward: true))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");
    }

    /// <summary>
    /// 2026-12-17: a level the unit holds is renewed, not applied for again: refused while its certificate stands, open once its
    /// renewal is (MsmeBasicInformation.ReCertification = 1 for the level). Expired: open again (the query leaves it out).
    /// </summary>
    [Fact]
    public async Task A_held_level_is_paid_again_only_for_its_renewal()
    {
        FourLevels();
        object[] certificates = [new { Certification = "Silver", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "ACTIVE" }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql] = _ => certificates;
        var renewal = 0;
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.RenewalOpenSql] = args =>
            FakeSql.Arg(args, "Level") == "Silver" ? [renewal] : [0];
        Statuses(0, 16, 0);
        var client = await SignedInAsync();

        var r = await client.PostAsJsonAsync("/api/msme/payments/Silver/checkout", Choices());
        Assert.Equal(Zed.Portal.Features.Payments.Certifications.AlreadyCertifiedMessage("Silver"), await r.ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/msme/payments/Silver/options")).StatusCode);
        // Gold, above it, stays open.
        Assert.Equal("Gold", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/Gold/options")).GetProperty("certification").GetString());

        renewal = 1;
        Assert.Equal("Silver", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/Silver/options")).GetProperty("certification").GetString());

        renewal = 0;
        certificates = [];
        Assert.NotEqual(Zed.Portal.Features.Payments.Certifications.AlreadyCertifiedMessage("Silver"),
            await (await client.GetAsync("/api/msme/payments/Silver/options")).ProblemTitle());
    }

    /// <summary>
    /// 2026-12-17 (renewal review): an open ZED-X renewal is paid through the gateway though ZED-X has its row and payment (the
    /// already-paid check counts them); at zero amount it is still refused (the zero procedure has no renewal step).
    /// </summary>
    [Fact]
    public async Task An_open_zedx_renewal_passes_the_already_paid_check_at_the_gateway()
    {
        FourLevels();
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.PaidSql("ZEDX")] = _ => [1];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.ValidCertificatesSql] = _ =>
            [new { Certification = "ZEDX", CertificationStatus = 16, DaCertificateNo = (string?)null, CertificationPhase = "ACTIVE" }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.RenewalOpenSql] = args => FakeSql.Arg(args, "Level") == "ZEDX" ? [1] : [0];
        var client = await SignedInAsync();

        var gateway = await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices());
        Assert.DoesNotContain("already done", await gateway.Content.ReadAsStringAsync());
        var zero = await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices(reward: true));
        Assert.Equal("Payment is already done for this certification.", await zero.ProblemTitle());
    }

    [Fact]
    public async Task Zedx_and_the_other_levels_are_not_applied_for_while_one_of_them_is_in_progress()
    {
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
        [
            new Zed.Portal.Features.CertLevels.CertificationLevel("Bronze", "Bronze", 10, null, null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null),
            new Zed.Portal.Features.CertLevels.CertificationLevel("ZEDX", "ZED-X", 40, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000),
        ];
        var bronze = 3;
        _host.Sql.Procs["SP_MSME_GET_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Me, PledgeEmailId = "pledge@acme.test", EnterpriseName = "Acme" }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", MobileNo = "9999999999", EnterpriseTypee = "Micro" }],
            [new { BronzeStatus = bronze, SilverStatus = 0, GoldStatus = 0 }]);
        var client = await SignedInAsync();

        // Bronze in progress: ZED-X refused, at the fee step and at checkout.
        var options = await client.GetAsync("/api/msme/payments/ZEDX/options");
        Assert.Equal("ZED-X certification cannot be applied for while your Bronze certification is in progress.", await options.ProblemTitle());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices(reward: true))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_ZERO_PAYMENT_DETAILS");

        // Bronze certified: ZED-X open.
        bronze = 6;
        Assert.Equal("ZEDX", (await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/ZEDX/options")).GetProperty("certification").GetString());

        // ZED-X paid (in progress): Bronze not started is refused.
        bronze = 0;
        _host.Sql.Queries[Zed.Portal.Features.Msme.MsmeDashboardController.ZedXSql] = _ => [new { PaymentDone = 1, Status = (int?)null }];
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        Assert.Equal("Bronze certification cannot be applied for while your ZED-X certification is in progress.", await r.ProblemTitle());

        // ZED-X certified: the highest level, Bronze stays closed.
        _host.Sql.Queries[Zed.Portal.Features.Msme.MsmeDashboardController.ZedXSql] = _ => [new { PaymentDone = 1, Status = (int?)16 }];
        r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        Assert.Equal("Bronze certification cannot be applied for: your unit is certified at ZED-X, the highest level.", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_ZERO_PAYMENT_DETAILS");
    }

    [Theory]
    [InlineData("ZEDX", 3, 0, 0, 0, "Bronze")]
    [InlineData("ZEDX", 7, 0, 0, 0, "Bronze")]
    [InlineData("ZEDX", 6, 5, 0, 0, "Silver")]
    [InlineData("ZEDX", 6, 16, 17, 0, "Gold")]
    [InlineData("ZEDX", 6, 16, 16, 0, null)]
    [InlineData("ZEDX", 3, 0, 0, 1, null)]      // ZED-X already applied: the payment procedures decide
    [InlineData("Silver", 6, 0, 0, 2, "ZEDX")]
    [InlineData("Gold", 0, 0, 0, 16, "ZEDX")]   // ZED-X certified: the highest level
    [InlineData("Bronze", 0, 0, 0, 17, "ZEDX")]
    [InlineData("Bronze", 0, 0, 0, 0, null)]
    // 2026-11-27: Bronze/Silver/Gold among themselves, as the dashboard (was checked in the browser only).
    [InlineData("Bronze", 0, 5, 0, 0, "Silver")]
    [InlineData("Bronze", 0, 0, 16, 0, "Gold")]
    [InlineData("Silver", 3, 0, 0, 0, "Bronze")]
    [InlineData("Silver", 6, 0, 0, 0, null)]
    [InlineData("Silver", 6, 0, 2, 0, "Gold")]
    [InlineData("Gold", 0, 5, 0, 0, "Silver")]
    [InlineData("Gold", 3, 0, 0, 0, "Bronze")]
    [InlineData("Gold", 6, 16, 0, 0, null)]
    public void A_level_is_blocked_by_another_in_progress(string cert, int bronze, int silver, int gold, int zedx, string? expected) =>
        Assert.Equal(expected, Zed.Portal.Features.Payments.Certifications.BlockedBy(cert,
            new Dictionary<string, int> { ["Bronze"] = bronze, ["Silver"] = silver, ["Gold"] = gold, ["ZEDX"] = zedx }));

    [Fact]
    public async Task Used_reward_cannot_be_applied_again()
    {
        SetFees(payable: "2360.00", rewardUsed: true);
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        Assert.Equal("The joining reward is not available.", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_ZERO_PAYMENT_DETAILS");
    }

    /// <summary>2026-12-03: the Admin's joining reward switch (ZED Certification) off: no reward row is offered and none is charged.</summary>
    [Fact]
    public async Task A_switched_off_joining_reward_is_not_offered_and_cannot_be_applied()
    {
        var client = await SignedInAsync();
        await SwitchRewardAsync("0");

        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/bronze/options");
        Assert.False(json.GetProperty("rewardAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("withReward").ValueKind);
        Assert.False(json.GetProperty("joiningRewardOn").GetBoolean());
        Assert.Equal("2360.00", json.GetProperty("withoutReward").GetProperty("ApplicantContributionAfterSubsidy").GetString());

        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        Assert.Equal(JoiningRewardSwitch.OffMessage, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");
        // Without the reward the payment goes ahead.
        Assert.Equal("gateway", (await (await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // The pages' notes: the three switches (Surveillance and Handholding read from their databases; no row = on).
        var switches = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/joining-reward");
        Assert.Equal((false, true, true), (switches.GetProperty("certification").GetBoolean(), switches.GetProperty("surveillance").GetBoolean(),
            switches.GetProperty("handholding").GetBoolean()));
        _host.Sql.Queries[JoiningRewardSwitch.OtherSql(global::Zed.Core.Http.PortalSystem.Consultancy)] = _ => FakeSql.RewardRule("0");
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/joining-reward")).GetProperty("handholding").GetBoolean());

        // Switched on again ("1"): offered as before.
        await SwitchRewardAsync("1");
        json = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/bronze/options");
        Assert.True(json.GetProperty("rewardAvailable").GetBoolean());
        Assert.True(json.GetProperty("joiningRewardOn").GetBoolean());
    }

    /// <summary>2026-12-29: on, but only on the Admin's days (both kept); days are counted from today.</summary>
    [Theory]
    [InlineData(0, 0, true)]         // from today to today
    [InlineData(-5, null, true)]
    [InlineData(null, 5, true)]
    [InlineData(1, null, false)]     // starts tomorrow
    [InlineData(null, -1, false)]    // ended yesterday
    public async Task The_joining_reward_applies_only_on_the_admins_dates(int? from, int? to, bool offered)
    {
        var client = await SignedInAsync();
        DateOnly? Day(int? days) => days is { } d ? JoiningRewardSwitch.Today.AddDays(d) : null;
        await SwitchRewardAsync("1", Day(from), Day(to));
        await RewardIsAsync(client, offered, JoiningRewardSwitch.OffMessage);

        // Inside the dates but switched off: never.
        await SwitchRewardAsync("0", Day(from), Day(to));
        await RewardIsAsync(client, false, JoiningRewardSwitch.OffMessage);
    }

    /// <summary>
    /// 2026-12-29: whatever the Admin sets, only within 1 year from the unit's registration (the first anniversary is the last day),
    /// checked on the page and again at the payment, so a page left open is refused.
    /// </summary>
    [Theory]
    [InlineData(1, true)]      // the anniversary is tomorrow
    [InlineData(0, true)]      // today
    [InlineData(-1, false)]    // was yesterday
    public async Task The_joining_reward_ends_1_year_after_registration(int anniversaryInDays, bool offered)
    {
        var client = await SignedInAsync();
        await SwitchRewardAsync("1", from: null, to: JoiningRewardSwitch.Today.AddYears(5));
        _host.Sql.Queries[JoiningRewardSwitch.UnitSql] = _ => [FakeSql.RewardUnit(JoiningRewardSwitch.Today.AddDays(anniversaryInDays).AddYears(-1))];
        await RewardIsAsync(client, offered, JoiningRewardSwitch.TimeOverMessage);
        Assert.Equal(Me, FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == JoiningRewardSwitch.UnitSql).Args, "ZedId"));
        var notes = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/joining-reward");
        Assert.All(["certification", "surveillance", "handholding"], n => Assert.Equal(offered, notes.GetProperty(n).GetBoolean()));
    }

    [Fact]
    public async Task A_unit_without_a_registration_date_has_no_joining_reward()
    {
        var client = await SignedInAsync();
        _host.Sql.Queries[JoiningRewardSwitch.UnitSql] = _ => [FakeSql.RewardUnit(null)];
        await RewardIsAsync(client, false, JoiningRewardSwitch.TimeOverMessage);
    }

    /// <summary>The page offers the reward and the payment takes it, or neither does; without it the payment always goes ahead.</summary>
    private async Task RewardIsAsync(HttpClient client, bool offered, string refusal)
    {
        _host.Sql.Calls.Clear();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/payments/bronze/options");
        Assert.Equal(offered, json.GetProperty("rewardAvailable").GetBoolean());
        Assert.Equal(offered, json.GetProperty("joiningRewardOn").GetBoolean());
        Assert.Equal(offered ? JsonValueKind.Object : JsonValueKind.Null, json.GetProperty("withReward").ValueKind);
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(reward: true));
        if (offered) Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        else
        {
            Assert.Equal(refusal, await r.ProblemTitle());
            Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices())).StatusCode);
        }
    }

    /// <summary>The stored switch (main's dbo.V4Settings), with the settings cache emptied.</summary>
    private async Task SwitchRewardAsync(string value, DateOnly? from = null, DateOnly? to = null)
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => FakeSql.RewardRule(value, from, to);
        await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Zed.Core.Data.IPortalSettings>(_host.Services)
            .SetAsync("Test.Unused", null, "TEST");
    }

    [Fact]
    public async Task Gstin_must_be_verified_and_match_the_udyam_pan()
    {
        var client = await SignedInAsync();

        var unverified = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(gstin: true));
        Assert.Equal("Please verify the GSTIN first.", await unverified.ProblemTitle());

        var verify = await client.PostAsJsonAsync("/api/msme/payments/gstin", new { certification = "Bronze", gstin = Gstin });
        Assert.True((await verify.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("panMatches").GetBoolean());

        var ok = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices(gstin: true, tds: true));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var basic = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Equal(Gstin, FakeSql.Arg(basic.Args, "Gstin"));
        Assert.Equal("1.5", FakeSql.Arg(basic.Args, "Tds"));
    }

    [Fact]
    public async Task Pan_correction_needs_a_verified_gstin_and_its_pan_and_tells_the_office()
    {
        // The office mailbox (read before the first request: the settings are cached).
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new Zed.Core.Data.PortalSettings.SettingRow(Zed.Core.Email.EmailAddresses.RegistrationCc, "office@zed.test")];
        var client = await SignedInAsync();
        Assert.Equal("Please verify the GSTIN first.",
            await (await client.PostAsJsonAsync("/api/msme/payments/pan", new { certification = "Bronze", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K" })).ProblemTitle());

        await client.PostAsJsonAsync("/api/msme/payments/gstin", new { certification = "Bronze", gstin = "09PQRST6789K1Z2" });
        Assert.Equal("Please enter the correct PAN associated with that GSTIN.",
            await (await client.PostAsJsonAsync("/api/msme/payments/pan", new { certification = "Bronze", gstin = "09PQRST6789K1Z2", pan = "ZZZZZ9999Z" })).ProblemTitle());

        // The unit has a PAN on record (ABCDE1234F): the verified GSTIN's PAN replaces it, and the office is told.
        var changed = await client.PostAsJsonAsync("/api/msme/payments/pan", new { certification = "Bronze", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K" });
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
        SetFees(payable: "2360.00", rewardUsed: false, pan: null);
        var ok = await client.PostAsJsonAsync("/api/msme/payments/pan", new { certification = "Bronze", gstin = "09PQRST6789K1Z2", pan = "PQRST6789K" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var update = _host.Sql.Calls.Last(c => c.Name == "SP_MESE_UPDATE_PAN");
        Assert.Null(FakeSql.Arg(update.Args, "PanNo"));
        Assert.Equal("PQRST6789K", FakeSql.Arg(update.Args, "UpdatedPanNo"));
    }

    // ----- gateway callbacks -----

    private void PendingOrder(string orderId = "100001", decimal amount = 2360.00m, string? status = null) =>
        _host.Sql.Queries["SELECT ZedId, Certification, Amount, PaymentStatus FROM PaymentGatewayTransactions"] = args =>
            FakeSql.Arg(args, "TransactionId") == orderId
                ? [new { ZedId = Me, Certification = "Bronze", Amount = amount, PaymentStatus = status }]
                : [];

    private static FormUrlEncodedContent Encrypted(string plain, string key = TestHost.WorkingKey) =>
        new(new Dictionary<string, string> { ["encResp"] = CcAvenueCrypto.Encrypt(plain, key) });

    private HttpClient Gateway() => _host.CreateClient(new() { AllowAutoRedirect = false });

    [Fact]
    public async Task Successful_callback_records_payment_and_sends_the_browser_to_the_result_page()
    {
        PendingOrder();
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&tracking_id=999&order_status=Success&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze"));

        Assert.Equal(HttpStatusCode.SeeOther, r.StatusCode);
        Assert.Equal("/msme/payment/result?status=success&certification=Bronze", r.Headers.Location!.OriginalString);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
        Assert.Equal("Success", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Equal(Me, FakeSql.Arg(call.Args, "ZedId"));
        Assert.Contains(_host.Email.Sent, m => m.Subject.Contains("Payment Confirmation"));
    }

    [Fact]
    public async Task Callback_with_a_different_amount_is_recorded_as_failed()
    {
        PendingOrder(amount: 2360.00m);
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&order_status=Success&amount=1.00&merchant_param1={Me}&merchant_param2=Bronze"));

        Assert.StartsWith("/msme/payment/result?status=failure", r.Headers.Location!.OriginalString);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
        Assert.Equal("AmountMismatch", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Theory]
    [InlineData("order_id=555&order_status=Success&amount=2360.00&merchant_param1=ZEDMSME000001&merchant_param2=Bronze")] // unknown order
    [InlineData("order_id=100001&order_status=Success&amount=2360.00&merchant_param1=ZEDMSME999999&merchant_param2=Bronze")] // other unit
    [InlineData("order_id=100001&order_status=Success&amount=2360.00&merchant_param1=ZEDMSME000001&merchant_param2=Gold")]   // other level
    public async Task Callback_that_does_not_match_an_order_changes_nothing(string plain)
    {
        PendingOrder();
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(plain));
        Assert.StartsWith("/msme/payment/result?status=failure", r.Headers.Location!.OriginalString);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
    }

    [Fact]
    public async Task Forged_or_wrongly_encrypted_callbacks_are_rejected()
    {
        PendingOrder();
        var forged = await Gateway().PostAsync("/api/payments/ccavenue/response", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["order_id"] = "100001", ["order_status"] = "Success", ["merchant_param1"] = Me, ["encResp"] = "not-hex",
        }));
        var wrongKey = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&order_status=Success&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"));

        Assert.StartsWith("/msme/payment/result?status=failure", forged.Headers.Location!.OriginalString);
        Assert.StartsWith("/msme/payment/result?status=failure", wrongKey.Headers.Location!.OriginalString);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
    }

    // ----- 2026-12-19 (security review H-01): CCAvenue's Order Status API -----

    private void StatusApi(string orderStatus, decimal amount, string orderNo = "100001") =>
        _host.CcAvenueStatusApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("status=0&enc_response=" + CcAvenueCrypto.Encrypt(
                JsonSerializer.Serialize(new { order_status = orderStatus, order_amt = amount, order_no = orderNo, reference_no = "999", status = 0 }),
                TestHost.WorkingKey) + "&enc_error_code="),
        };

    private const string PaidResponse = $"order_id=100001&tracking_id=999&order_status=Success&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze";

    [Fact]
    public async Task Enforce_records_a_success_the_status_api_confirms()
    {
        _host.Settings["CcAvenue:VerifyOrderStatus"] = "Enforce";
        PendingOrder();
        StatusApi("Shipped", 2360.00m);
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(PaidResponse));

        Assert.Equal("/msme/payment/result?status=success&certification=Bronze", r.Headers.Location!.OriginalString);
        Assert.Equal("Success", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS").Args, "PaymentStatus"));
        // The request: orderStatusTracker with the web access code, the order and tracking id encrypted with the working key.
        var request = Assert.Single(_host.CcAvenueStatusApi.Requests);
        // The test gateway (the file's default) → CCAvenue's test API.
        Assert.Equal(CcAvenueOrderStatus.TestUrl, request.Uri.ToString());
        var form = System.Web.HttpUtility.ParseQueryString(request.Body!);
        Assert.Equal(("orderStatusTracker", "AVTEST", "JSON", "1.2"), (form["command"], form["access_code"], form["request_type"], form["version"]));
        var sent = JsonDocument.Parse(CcAvenueCrypto.Decrypt(form["enc_request"]!, TestHost.WorkingKey)).RootElement;
        Assert.Equal(("100001", "999"), (sent.GetProperty("order_no").GetString(), sent.GetProperty("reference_no").GetString()));
    }

    [Theory]
    [InlineData(null)]               // no answer (the fake answers 404)
    [InlineData("Unsuccessful")]
    [InlineData("Awaited")]
    public async Task Enforce_leaves_an_unconfirmed_success_pending(string? apiStatus)
    {
        _host.Settings["CcAvenue:VerifyOrderStatus"] = "Enforce";
        PendingOrder();
        if (apiStatus is not null) StatusApi(apiStatus, 2360.00m);
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(PaidResponse));

        Assert.StartsWith("/msme/payment/result?status=pending&certification=Bronze", r.Headers.Location!.OriginalString);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Enforce_records_another_amount_as_a_mismatch()
    {
        _host.Settings["CcAvenue:VerifyOrderStatus"] = "Enforce";
        PendingOrder();
        StatusApi("Shipped", 1.00m);
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(PaidResponse));
        Assert.StartsWith("/msme/payment/result?status=failure", r.Headers.Location!.OriginalString);
        Assert.Equal("AmountMismatch", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS").Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Monitor_records_as_before_when_the_status_api_disagrees()
    {
        PendingOrder();       // the default mode is Monitor
        StatusApi("Unsuccessful", 2360.00m);
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(PaidResponse));
        Assert.Equal("/msme/payment/result?status=success&certification=Bronze", r.Headers.Location!.OriginalString);
        Assert.Single(_host.CcAvenueStatusApi.Requests);
    }

    [Fact]
    public async Task Off_does_not_ask_the_status_api()
    {
        _host.Settings["CcAvenue:VerifyOrderStatus"] = "Off";
        PendingOrder();
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted(PaidResponse));
        Assert.Equal("/msme/payment/result?status=success&certification=Bronze", r.Headers.Location!.OriginalString);
        Assert.Empty(_host.CcAvenueStatusApi.Requests);
    }

    [Fact]
    public async Task Enforce_reconciliation_records_only_a_confirmed_push()
    {
        _host.Settings["CcAvenue:VerifyOrderStatus"] = "Enforce";
        PendingOrder();
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "ZED" }]);
        var plain = $"order_id=100001&order_status=Shipped&order_mer_param1={Me}&order_mer_param2=Bronze&order_amt=2360.00";

        Assert.Equal(HttpStatusCode.OK, (await Gateway().PostAsync(Reconcile, Encrypted(plain, TestHost.ReconciliationKey))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");

        StatusApi("Shipped", 2360.00m);
        await Gateway().PostAsync(Reconcile, Encrypted(plain, TestHost.ReconciliationKey));
        Assert.Equal("Success", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION").Args, "PaymentStatus"));
    }

    [Fact]
    public void Status_api_answers_are_read_in_both_shapes_and_errors_are_no_answer()
    {
        var key = TestHost.WorkingKey;
        var wrapped = CcAvenueOrderStatus.Read("status=0&enc_response=" + CcAvenueCrypto.Encrypt(
            """{"Order_Status_Result":{"order_status":"Successful","order_amt":"2360.00","order_no":"7","status":"0"}}""", key), key);
        Assert.True(wrapped.Confirms("7", 2360.00m));
        Assert.False(wrapped.Confirms("8", 2360.00m));
        Assert.False(CcAvenueOrderStatus.Read("status=1&enc_response=Access_code: Invalid Parameter&enc_error_code=51407", key).Answered);
        Assert.False(CcAvenueOrderStatus.Read("status=0&enc_response=" + CcAvenueCrypto.Encrypt("""{"status":1,"error_desc":"No records found"}""", key), key).Answered);
        Assert.False(CcAvenueOrderStatus.Read("status=0&enc_response=" + CcAvenueCrypto.Encrypt("{}", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"), key).Answered);
        Assert.False(CcAvenueOrderStatus.Read("<html>", key).Answered);
    }

    [Fact]
    public async Task Undecryptable_and_unmatched_responses_get_the_same_answer()
    {
        PendingOrder();
        var badHex = await Gateway().PostAsync("/api/payments/ccavenue/response", new FormUrlEncodedContent(new Dictionary<string, string> { ["encResp"] = "zz" }));
        var badPadding = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted("order_id=100001&order_status=Success", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"));
        var unmatched = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted("order_id=999999&order_status=Success&amount=2360.00&merchant_param1=ZEDMSME999999&merchant_param2=Gold"));
        var garbage = await Gateway().PostAsync("/api/payments/ccavenue/response", Encrypted("\u0001x7&&==q"));

        var answers = new[] { badHex, badPadding, unmatched, garbage }.Select(r => ((int)r.StatusCode, r.Headers.Location!.OriginalString)).Distinct().ToList();
        var answer = Assert.Single(answers);
        Assert.Equal(303, answer.Item1);
        Assert.Equal("/msme/payment/result?status=failure&certification=&message=" + Uri.EscapeDataString(
            Zed.Portal.Features.Payments.CcAvenueResponseProcessor.UnmatchedMessage), answer.Item2);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
    }

    [Fact]
    public async Task Reconciliation_without_order_amount_marks_nothing_paid()
    {
        PendingOrder();
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "ZED" }]);
        await Gateway().PostAsync(Reconcile, Encrypted($"order_id=100001&order_status=Shipped&order_mer_param1={Me}&order_mer_param2=Bronze", TestHost.ReconciliationKey));
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
        Assert.Equal("AmountMismatch", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Reconciliation_garbage_that_decrypts_adds_no_row()
    {
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "ZED" }]);
        var r = await Gateway().PostAsync(Reconcile, Encrypted("x\u0002y=z", TestHost.ReconciliationKey));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
    }

    [Fact]
    public async Task Failed_payment_is_recorded_and_shows_the_gateway_message()
    {
        PendingOrder();
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&order_status=Failure&status_message=Card declined&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze"));
        Assert.Equal("/msme/payment/result?status=failure&certification=Bronze&message=Card%20declined", r.Headers.Location!.OriginalString);
        Assert.Equal("Failure", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS").Args, "PaymentStatus"));
    }

    [Fact]
    public async Task Payment_awaiting_the_bank_is_shown_as_pending()
    {
        PendingOrder();
        var r = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&order_status=Awaited&status_message=Awaiting bank&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze"));
        Assert.Equal("/msme/payment/result?status=pending&certification=Bronze&message=Awaiting%20bank", r.Headers.Location!.OriginalString);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Reconciliation_uses_its_own_key_and_maps_shipped_to_success()
    {
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "ZED" }]);
        var plain = $"order_id=100001&order_status=Shipped&order_mer_param1={Me}&order_mer_param2=Bronze";

        var wrong = await Gateway().PostAsync("/Pay/UpdatePaymentReconciliationStatus", Encrypted(plain, TestHost.WorkingKey));
        // 2026-12-19 (security review H-01): one answer for every push (no padding oracle); nothing recorded.
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(await (await Gateway().PostAsync("/Pay/UpdatePaymentReconciliationStatus", Encrypted(plain, TestHost.ReconciliationKey))).Content.ReadAsStringAsync(),
            await wrong.Content.ReadAsStringAsync());
        _host.Sql.Calls.Clear();

        var ok = await Gateway().PostAsync("/Pay/UpdatePaymentReconciliationStatus", Encrypted(plain, TestHost.ReconciliationKey));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
        Assert.Equal("Success", FakeSql.Arg(call.Args, "PaymentStatus"));
        Assert.Equal("RECONCILIATION", FakeSql.Arg(call.Args, "ApiType"));
    }

    private const string Reconcile = "/Pay/UpdatePaymentReconciliationStatus";

    [Fact]
    public async Task Reconciliation_that_records_a_pending_payment_completes_it_once()
    {
        string? status = null;
        _host.Sql.Queries["SELECT ZedId, Certification, Amount, PaymentStatus FROM PaymentGatewayTransactions"] = args =>
            FakeSql.Arg(args, "TransactionId") == "100001" ? [new { ZedId = Me, Certification = "Bronze", Amount = 2360.00m, PaymentStatus = status }] : [];
        // Like the routing procedure: the gateway procedure marks the pending order paid.
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = args =>
        {
            if (FakeSql.Arg(args, "PaymentStatus") == "Success") status = "Success";
            return FakeSql.Sets([new { ModuleName = "ZED" }]);
        };
        var plain = $"order_id=100001&order_status=Shipped&order_mer_param1={Me}&order_mer_param2=Bronze&order_amt=2360.00";

        Assert.Equal(HttpStatusCode.OK, (await Gateway().PostAsync(Reconcile, Encrypted(plain, TestHost.ReconciliationKey))).StatusCode);
        // As after the browser callback: the certification's V4 step (ZED-X flag, sector questionnaire), receipt and mail.
        var paid = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.Procedure);
        Assert.Equal((Me, "Bronze"), (FakeSql.Arg(paid.Args, "ZedId"), FakeSql.Arg(paid.Args, "Certification")));
        Assert.Single(_host.Email.Sent, m => m.Subject == $"ZED Certification Payment Confirmation Details - {Me}");

        // A repeated push, and the browser callback after it, find the order paid: nothing is completed again.
        Assert.Equal(HttpStatusCode.OK, (await Gateway().PostAsync(Reconcile, Encrypted(plain, TestHost.ReconciliationKey))).StatusCode);
        var browser = await Gateway().PostAsync("/api/payments/ccavenue/response",
            Encrypted($"order_id=100001&order_status=Success&amount=2360.00&merchant_param1={Me}&merchant_param2=Bronze"));
        Assert.Equal("/msme/payment/result?status=success&certification=Bronze", browser.Headers.Location!.OriginalString);
        Assert.Equal(2, _host.Sql.Calls.Count(c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS");
        Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.Procedure);
        Assert.Single(_host.Email.Sent);
    }

    [Fact]
    public async Task Reconciliation_for_another_amount_or_unit_marks_nothing_paid()
    {
        PendingOrder();
        _host.Sql.Procs["SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION"] = _ => FakeSql.Sets([new { ModuleName = "ZED" }]);

        await Gateway().PostAsync(Reconcile, Encrypted(
            $"order_id=100001&order_status=Success&order_mer_param1={Me}&order_mer_param2=Bronze&order_amt=1.00", TestHost.ReconciliationKey));
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
        Assert.Equal("AmountMismatch", FakeSql.Arg(call.Args, "PaymentStatus"));

        // Another unit's push for this order is not recorded at all.
        var other = await Gateway().PostAsync(Reconcile, Encrypted(
            "order_id=100001&order_status=Success&order_mer_param1=ZEDMSME999999&order_mer_param2=Bronze&order_amt=2360.00", TestHost.ReconciliationKey));
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_PAYMENT_GATEWAY_DETAILS_RECONCILIATION");
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.CertificationPaid.Procedure);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Zedx_already_paid_or_applied_is_not_recorded_again()
    {
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ =>
            [new Zed.Portal.Features.CertLevels.CertificationLevel("ZEDX", "ZED-X", 40, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000)];
        // The legacy zero procedure would record ZED-X again (it checks Bronze / Silver / Gold only).
        _host.Sql.Queries[Zed.Portal.Features.Payments.Certifications.PaidSql("ZEDX")] = _ => [1];
        var client = await SignedInAsync();

        var zero = await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices(reward: true));
        Assert.Equal("Payment is already done for this certification.", await zero.ProblemTitle());
        var gateway = await client.PostAsJsonAsync("/api/msme/payments/ZEDX/checkout", Choices());
        Assert.Equal("Payment is already done for this certification.", await gateway.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");
        Assert.All(_host.Sql.Calls.Where(c => c.Name == Zed.Portal.Features.Payments.Certifications.PaidSql("ZEDX")),
            c => Assert.Equal(Me, FakeSql.Arg(c.Args, "ZedId")));
        Assert.Contains("MsmePaymentInfo", Zed.Portal.Features.Payments.Certifications.PaidSql("ZEDX"));
        Assert.Contains("MsmeCertifications", Zed.Portal.Features.Payments.Certifications.PaidSql("ZEDX"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("n/a")]
    public async Task A_fee_row_without_a_readable_amount_is_refused_not_taken_as_free(string? payable)
    {
        SetFees(payable, rewardUsed: false);
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync("/api/msme/payments/Bronze/checkout", Choices());
        Assert.Equal(Zed.Portal.Features.Payments.FeeOption.Unreadable, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name is "SP_MSME_ZERO_PAYMENT_DETAILS" or "SP_MSME_PAYMENT_BASIC_DETAILS");
        Assert.Null(new Zed.Portal.Features.Payments.FeeOption(new Dictionary<string, object?> { ["ApplicantContributionAfterSubsidy"] = payable }).Due);
    }
}
