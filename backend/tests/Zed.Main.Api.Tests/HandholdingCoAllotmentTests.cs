using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Mobile;
using Zed.Core.Payments;
using Zed.Portal.Features.Payments.Consultancy;
using Zed.Portal.Features.Payments.Mobile;
using Zed.Portal.Features.Staff.Expenditure;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-11-21 (the product owner's rule): handholding milestone 1. The payment asks "Did any Consultant Organisation assist
/// you?"; once paid, milestone 1 goes to the organisation named, else by round robin, else waits with a mail to the ZED team.
/// </summary>
public sealed class HandholdingCoAllotmentTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private const string Api = "/api/msme/consultancy-payments";

    private readonly TestHost _host = new();
    private int _milestoneRow = 1;
    private string? _rowCo;
    private (bool? Assisted, string? Co) _answer = (null, null);
    /// <summary>The organisations of SP_ASSESSMENT_AGENCIES_TO_ALLOT (the procedure's state and NIC sector filter) with their Users.Id.</summary>
    private readonly List<(string Id, string Name, long UsersId, bool Site)> _offered = [];
    private string? _lastRoundRobin;

    public HandholdingCoAllotmentTests()
    {
        _host.Settings["Email:ZedTeamInbox"] = "team@zed.test";
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") == Me
            ? FakeSql.Sets([new { UserId = Me, UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }])
            : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        // Milestone 1 due (nothing started yet).
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([HandholdingTests.Status()]);
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"] = _ =>
        {
            var row = new Dictionary<string, object?>
            {
                ["Id"] = 30, ["Total"] = "200000.00", ["Coupon"] = null, ["ApplicantContributionAfterSubsidy"] = "23600.00",
                ["NetPaybleTds15"] = "23200.00", ["NetPaybleTds75"] = "21600.00", ["UdyamPanNo"] = "ABCDE1234F", ["SubsidyLabel"] = "(80%)", ["MileStone"] = 1,
            };
            return FakeSql.Sets([row], [row], [new { IsCouponUsed = 0 }]);
        };
        _host.Sql.Procs["SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"] = args => FakeSql.Sets([new
        {
            AmountToBePaid = "23600.00", TransactionId = FakeSql.Arg(args, "TransactionId"), MerchantParam3 = "Milestone 1", EnterpriseName = "Acme",
            PAddress = "Plot 4", MobileNo = "9999999999", PledgeEmailId = "pledge@acme.test", PStateName = "UP", PDistrictName = "Kanpur", PPin = "208001",
        }]);

        // ZED_CONSULTANT (the keyed fake is the same FakeSql).
        _host.Sql.Queries[HandholdingCoChoice.ActiveSql] = _ =>
            [new { UserId = "CO_A", UserName = "Alpha Consultants" }, new { UserId = "CO_B", UserName = "Beta Advisory" }, new { UserId = "CO_C", UserName = "Gamma Partners" }];
        // CO_B's Silver purchase order is used up (2 of 2 cases: one counted, one in progress).
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "CO_B", Level = "Silver", Cases = 2, FirstPo = new DateTime(2026, 4, 1) }];
        _host.Sql.Queries[PoLimits.ConsultancyUsedSql] = _ => [new { PartyId = "CO_B", Level = "Silver", Cases = 1 }];
        _host.Sql.Queries[PoLimits.ConsultancyInProgressSql] = _ => [new { PartyId = "CO_B", Level = "Silver", Cases = 1 }];
        _host.Sql.Queries[HandholdingAutoAllotment.MilestoneSql] = _ => [new { NcCount = (int?)_milestoneRow, CertificationBodyUserId = _rowCo, CoAllotType = (string?)null }];
        _host.Sql.Queries[HandholdingAutoAllotment.AnswerSql] = _ => _answer.Assisted is null ? [] : [new { AssistedByCo = _answer.Assisted, AssistedCoId = _answer.Co }];
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets(_offered.Select(o =>
            (object)new { UserId = o.Id, UserName = o.Name, DesktopVerification = false, SiteVerification = o.Site }).ToList());
        _host.Sql.Queries[HandholdingAutoAllotment.UserIdsSql] = args =>
        {
            var ids = ((System.Collections.IEnumerable)args!.GetType().GetProperty("Ids")!.GetValue(args)!).Cast<string>().ToHashSet();
            return _offered.Where(o => ids.Contains(o.Id)).Select(o => (object)new { UserId = o.Id, Id = o.UsersId }).ToList();
        };
        _host.Sql.Queries[HandholdingAutoAllotment.LastSql] = _ => _lastRoundRobin is null ? [] : [new { AgencyId = _lastRoundRobin }];
        _host.Sql.Queries[HandholdingAutoAllotment.UnitSql] = _ => [new { UnitName = "Acme Castings" }];
        // The allotment mail's details (the procedure answers after SP_ASSESSMENT_ALLOT_TO_AGENCY: the organisation now allotted).
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ =>
        {
            var co = _host.Sql.Calls.LastOrDefault(c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY").Args is { } a ? FakeSql.Arg(a, "CertificationBodyUserId") : null;
            return FakeSql.Sets([new { EnterpriseName = "Acme Castings", Address = "Plot 4, Kanpur", AgencyEmailId = $"{co?.ToLowerInvariant()}@co.test", NcCount = 1 }]);
        };
    }

    public void Dispose() => _host.Dispose();

    private async Task<HandholdingAutoAllotment.Outcome?> RunAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await HandholdingAutoAllotment.Create(scope.ServiceProvider).RunAsync(Me, "Silver", CancellationToken.None);
    }

    private List<(string Name, object? Args)> Calls(string name) => _host.Sql.Calls.Where(c => c.Name == name).ToList();

    private async Task<HttpClient> SignedInAsync()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private static object Checkout(bool? assisted, string? co) => new
    {
        useReward = false, gstinApplicable = false, tdsDeductible = false, milestone = 1, assistedByCo = assisted, assistedCoId = co,
    };

    // ----- after the payment -----

    [Fact]
    public async Task Yes_allots_milestone_1_to_the_organisation_the_unit_named_through_the_payment_completion()
    {
        _answer = (true, "CO_C");
        _offered.Add(("CO_A", "Alpha Consultants", 3, true));   // the round robin would have given CO_A

        using (var scope = _host.Services.CreateScope())
            await ConsultancyPaymentCompletion.Create(scope.ServiceProvider).CompleteAsync(Me, "Silver", gateway: false, CancellationToken.None);

        var allot = Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY"));
        Assert.Equal(Me, FakeSql.Arg(allot.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(allot.Args, "Certification"));
        Assert.Equal("CO_C", FakeSql.Arg(allot.Args, "CertificationBodyUserId"));
        Assert.Empty(Calls("SP_ASSESSMENT_AGENCIES_TO_ALLOT"));   // no round robin

        var mark = Assert.Single(Calls(HandholdingAutoAllotment.MarkSql));
        Assert.Equal("Chosen", FakeSql.Arg(mark.Args, "Type"));
        Assert.Contains("assisted by Gamma Partners (CO_C)", FakeSql.Arg(mark.Args, "Descrip"));
        var history = Assert.Single(Calls(HandholdingAutoAllotment.HistorySql));
        Assert.Equal(HandholdingAutoAllotment.ChosenType, FakeSql.Arg(history.Args, "AllotType"));
        Assert.Equal("CO_C", FakeSql.Arg(history.Args, "Agency"));

        // The Master Admin's allotment mail, to the organisation.
        var mail = Assert.Single(_host.Email.Sent, m => m.Subject.StartsWith("Allocation of MSME for Handholding Support (Milestone 1)"));
        Assert.Equal("co_c@co.test", mail.To);
        Assert.EndsWith(Me, mail.Subject);
    }

    [Fact]
    public async Task No_allots_by_round_robin_in_users_order_after_the_last_one_skipping_a_used_up_purchase_order()
    {
        _answer = (false, null);
        // The procedure's organisations for the unit's state and NIC sector; CO_D has no site verification.
        _offered.AddRange([("CO_A", "Alpha Consultants", 3, true), ("CO_B", "Beta Advisory", 5, true), ("CO_C", "Gamma Partners", 9, true), ("CO_D", "Delta", 7, false)]);
        _lastRoundRobin = "CO_A";   // next in Users.Id order is CO_B, whose PO is used up: CO_C

        var outcome = await RunAsync();

        Assert.Equal(new HandholdingAutoAllotment.Outcome(HandholdingAutoAllotment.Way.RoundRobin, "CO_C", "Gamma Partners"), outcome);
        Assert.Equal(Me, FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_AGENCIES_TO_ALLOT")).Args, "ZedId"));
        Assert.Equal("CO_C", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        var mark = Assert.Single(Calls(HandholdingAutoAllotment.MarkSql));
        Assert.Equal("RoundRobin", FakeSql.Arg(mark.Args, "Type"));
        Assert.Equal("Milestone 1 allotted by round robin to Gamma Partners (CO_C)", FakeSql.Arg(mark.Args, "Descrip"));
        var history = Assert.Single(Calls(HandholdingAutoAllotment.HistorySql));
        Assert.Equal(HandholdingAutoAllotment.AutoType, FakeSql.Arg(history.Args, "AllotType"));
        Assert.Equal("CO_C", FakeSql.Arg(history.Args, "Agency"));
        Assert.Equal("Silver", FakeSql.Arg(history.Args, "Certification"));
        Assert.Single(_host.Email.Sent, m => m.To == "co_c@co.test");

        // The next unit: after CO_C comes the first one again.
        _host.Sql.Calls.Clear();
        _lastRoundRobin = "CO_C";
        Assert.Equal("CO_A", (await RunAsync())!.Organisation);
    }

    // 2026-12-03 (Ratings): Admin -> Ratings -> Allotment use, handholding. Off (no setting, the default): the same pick and texts.
    [Fact]
    public async Task With_the_ratings_off_the_round_robin_reads_no_rating_and_writes_the_same_texts()
    {
        _answer = (false, null);
        _offered.AddRange([("CO_A", "Alpha Consultants", 3, true), ("CO_C", "Gamma Partners", 9, true)]);
        _lastRoundRobin = "CO_A";
        _host.Sql.Queries[Zed.Portal.Features.Ratings.RatingAllotment.LastSql] = _ => [new { EntityId = "CO_C", Overall = 1.0m }];

        Assert.Equal("CO_C", (await RunAsync())!.Organisation);
        var mode = Assert.Single(Calls(Zed.Portal.Features.Ratings.RatingAllotment.ModeSql));
        Assert.Equal("Ratings.Allot.handholding", FakeSql.Arg(mode.Args, "Key"));
        Assert.Empty(Calls(Zed.Portal.Features.Ratings.RatingAllotment.LastSql));
        Assert.Equal("Milestone 1 allotted by round robin to Gamma Partners (CO_C)", FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.MarkSql)).Args, "Descrip"));
        Assert.Equal("Milestone 1 allotted by round robin to Gamma Partners (CO_C)", FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.HistorySql)).Args, "Descrip"));
    }

    [Fact]
    public async Task With_skip_below_a_low_rated_organisation_s_turn_goes_to_the_next_with_a_note()
    {
        _answer = (false, null);
        _offered.AddRange([("CO_A", "Alpha Consultants", 3, true), ("CO_C", "Gamma Partners", 9, true)]);
        _lastRoundRobin = "CO_A";   // the plain turn is CO_C's
        _host.Sql.Queries[Zed.Portal.Features.Ratings.RatingAllotment.ModeSql] = _ => ["skip:3.00"];
        _host.Sql.Queries[Zed.Portal.Features.Ratings.RatingAllotment.LastSql] = _ => [new { EntityId = "CO_C", Overall = 2.5m }];

        Assert.Equal("CO_A", (await RunAsync())!.Organisation);
        Assert.Equal("CO_A", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        Assert.Equal("Milestone 1 allotted by round robin to Alpha Consultants (CO_A). Ratings: the turn of CO_C (rating 2.50) was skipped (below 3.00); allotted to CO_A",
            FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.HistorySql)).Args, "Descrip"));

        // Every organisation below the rating: the plain turn stands, without a note.
        _host.Sql.Calls.Clear();
        _host.Sql.Queries[Zed.Portal.Features.Ratings.RatingAllotment.LastSql] = _ => [new { EntityId = "CO_C", Overall = 2.5m }, new { EntityId = "CO_A", Overall = 1.5m }];
        Assert.Equal("CO_C", (await RunAsync())!.Organisation);
        Assert.Equal("Milestone 1 allotted by round robin to Gamma Partners (CO_C)", FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.HistorySql)).Args, "Descrip"));
    }

    [Fact]
    public async Task A_named_organisation_that_cannot_be_allotted_any_more_falls_back_to_the_round_robin()
    {
        _answer = (true, "CO_B");   // its PO got used up after the order
        _offered.Add(("CO_A", "Alpha Consultants", 3, true));

        var outcome = await RunAsync();

        Assert.Equal(HandholdingAutoAllotment.Way.RoundRobin, outcome!.Way);
        Assert.Equal("CO_A", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        Assert.Contains("the organisation the unit chose, CO_B, could not be allotted", FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.MarkSql)).Args, "Descrip"));
    }

    [Fact]
    public async Task With_no_eligible_organisation_milestone_1_waits_and_the_zed_team_is_told()
    {
        _answer = (false, null);
        _offered.Add(("CO_B", "Beta Advisory", 5, true));   // PO used up: nobody left

        var outcome = await RunAsync();

        Assert.Equal(HandholdingAutoAllotment.Way.NoEligible, outcome!.Way);
        Assert.Empty(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY"));
        Assert.Empty(Calls(HandholdingAutoAllotment.HistorySql));
        Assert.Equal("NoEligible", FakeSql.Arg(Assert.Single(Calls(HandholdingAutoAllotment.MarkSql)).Args, "Type"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("team@zed.test", mail.To);
        Assert.Equal($"Handholding Support (Milestone 1) waiting for allotment: no eligible Consultant Organisation - {Me}", mail.Subject);
        Assert.Contains("Acme Castings", mail.HtmlBody);
        Assert.Contains("Allot Consultancy", mail.HtmlBody);
    }

    [Theory]
    [InlineData(2, null)]          // milestones 2 and 3 follow the previous organisation (the procedures)
    [InlineData(3, "CO_A")]
    [InlineData(1, "CO_A")]        // already allotted (e.g. the Master Admin was quicker)
    public async Task Milestones_2_and_3_and_allotted_rows_are_left_alone(int milestone, string? co)
    {
        _milestoneRow = milestone;
        _rowCo = co;
        _answer = (false, null);
        _offered.Add(("CO_A", "Alpha Consultants", 3, true));

        Assert.Null(await RunAsync());

        Assert.Empty(Calls("SP_ASSESSMENT_AGENCIES_TO_ALLOT"));
        Assert.Empty(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY"));
        Assert.Empty(Calls(HandholdingAutoAllotment.MarkSql));
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task A_failing_allotment_is_logged_and_never_fails_the_payment()
    {
        _answer = (false, null);
        _offered.Add(("CO_A", "Alpha Consultants", 3, true));
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_TO_AGENCY"] = _ => throw new InvalidOperationException("database down");

        Assert.Null(await RunAsync());
        Assert.Empty(Calls(HandholdingAutoAllotment.MarkSql));
    }

    // ----- at the payment -----

    /// <summary>
    /// 2026-12-20 (the user: the owner chain in handholding too, migration 0260): a Consultant Organisation whose creator, the
    /// Consultancy Master Admin, is disabled or blocked or leaves the unit's sector, state or level out (ZED_CONSULTANT's
    /// FN_V4_OWNER_COVERS) is not in the unit's list, not allotted as the unit's pick and skipped by the round robin.
    /// </summary>
    [Fact]
    public async Task An_organisation_whose_master_admin_no_longer_covers_the_case_is_neither_offered_nor_allotted()
    {
        object? asked = null;
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.OwnerChain.OutsideSql] = args => { asked = args; return [new { UserId = "CO_A" }]; };
        var client = await SignedInAsync();

        var list = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/consultant-organisations");
        Assert.Equal(new string?[] { "CO_C" }, list.EnumerateArray().Select(o => o.GetProperty("userId").GetString()).ToArray());
        Assert.Equal("2", FakeSql.Arg(asked, "RoleId"));
        Assert.Equal("Silver", FakeSql.Arg(asked, "Level"));

        _answer = (true, "CO_A");
        _offered.AddRange([("CO_A", "Alpha Consultants", 3, true), ("CO_C", "Gamma Partners", 9, true)]);
        var outcome = await RunAsync();

        Assert.Equal(new HandholdingAutoAllotment.Outcome(HandholdingAutoAllotment.Way.RoundRobin, "CO_C", "Gamma Partners"), outcome);
        Assert.Equal("CO_C", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
    }

    [Fact]
    public async Task The_list_offers_the_active_organisations_without_a_used_up_purchase_order_only_at_milestone_1()
    {
        var client = await SignedInAsync();

        var list = await client.GetFromJsonAsync<JsonElement>($"{Api}/Silver/consultant-organisations");

        Assert.Equal(new string?[] { "CO_A", "CO_C" }, list.EnumerateArray().Select(o => o.GetProperty("userId").GetString()).ToArray());
        Assert.Equal("Alpha Consultants", list[0].GetProperty("name").GetString());
        // Active ones only (the query; checked on the real database).
        Assert.Contains("IsActive = 1", HandholdingCoChoice.ActiveSql);
        Assert.Contains("RoleId = 2", HandholdingCoChoice.ActiveSql);

        // Milestone 1 paid and accepted: milestone 2 is next.
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([HandholdingTests.Status(silverStarted: 1, silverCompletion: [100, 0, 0])]);
        var later = await client.GetAsync($"{Api}/Silver/consultant-organisations");
        Assert.Equal(HttpStatusCode.BadRequest, later.StatusCode);
        Assert.Equal("The Consultant Organisation is asked only at the payment of milestone 1.", await later.ProblemTitle());
    }

    [Theory]
    [InlineData(null, null, HandholdingCoChoice.Required)]
    [InlineData(true, null, HandholdingCoChoice.ChooseOne)]
    [InlineData(true, "CO_B", HandholdingCoChoice.NotAvailable)]      // its purchase order is used up
    [InlineData(true, "CO_X", HandholdingCoChoice.NotAvailable)]      // not an active organisation
    public async Task Milestone_1_checkout_refuses_a_missing_or_invalid_answer(bool? assisted, string? co, string message)
    {
        var client = await SignedInAsync();

        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Checkout(assisted, co));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(message, await r.ProblemTitle());
        Assert.Empty(Calls("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));
    }

    [Theory]
    [InlineData(true, "co_c", true, "CO_C")]
    [InlineData(false, "CO_A", false, null)]   // No: no organisation kept
    public async Task Milestone_1_checkout_keeps_the_answer_with_the_order(bool assisted, string co, bool keptAssisted, string? keptCo)
    {
        var client = await SignedInAsync();

        var r = await client.PostAsJsonAsync($"{Api}/Silver/checkout", Checkout(assisted, co));

        Assert.Equal("gateway", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var orderId = FakeSql.Arg(Assert.Single(Calls("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS")).Args, "TransactionId");
        var kept = Assert.Single(Calls(HandholdingCoChoice.OrderSql));
        Assert.Equal(orderId, FakeSql.Arg(kept.Args, "TransactionId"));
        Assert.Equal(Me, FakeSql.Arg(kept.Args, "ZedId"));
        Assert.Equal(keptAssisted.ToString(), FakeSql.Arg(kept.Args, "Assisted"));
        Assert.Equal(keptCo, FakeSql.Arg(kept.Args, "CoId"));
    }

    // ----- the ZED MSME app -----

    private WebApplicationFactory<Program> App() => _host.WithWebHostBuilder(b =>
    {
        b.UseSetting("CcAvenue:MobileAccessCode", "AVMOBILE");
        b.UseSetting("CcAvenue:MobileWorkingKey", "0011223344556677889900AABBCCDDEE");
        b.UseSetting("Mobile:DeviceBinding", "Monitor");
        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ICcAvenueMobileClient>();
            s.AddSingleton<ICcAvenueMobileClient>(new MobileGateway());
        });
    });

    /// <summary>2026-11-27 (permissions review): the handholding calls new in the app need its token for the unit (TokenRequired).</summary>
    private async Task<HttpClient> AppClientAsync()
    {
        var factory = App();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(AppTokens.Header, await factory.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.Msme, Me, Me));
        return client;
    }

    [Fact]
    public async Task The_apps_handholding_calls_need_its_token_for_the_unit()
    {
        var anonymous = App().CreateClient();
        foreach (var path in new[] { "/ConsultancyPay/GetHandholdingStatus", "/ConsultancyPay/AcceptMilestone", "/ConsultancyPay/GetConsultantOrganisations",
                     "/ConsultancyPay/MilestoneOtp", "/ConsultancyPay/MilestoneDecision", "/ConsultancyPay/RejectMilestone" })
        {
            var r = await Json(await anonymous.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["zedId"] = Me, ["certification"] = "Silver", ["milestone"] = "1", ["deviceInfo.deviceId"] = "device-1",
            })));
            Assert.Equal("0", r.GetProperty("status").GetString());
        }
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("UPDATE") && c.Name.Contains("CertificationStatus = 100"));
    }

    private static Dictionary<string, string> AppRequest(string? assisted, string? co) => new()
    {
        ["ZedId"] = Me, ["Certification"] = "Silver", ["UseCoupon"] = "No", ["UnitGstin"] = "No", ["TdsDeductible"] = "No",
        ["PaymentRefId"] = "30", ["Amount"] = "23600.00", ["AssistedByCo"] = assisted ?? "", ["AssistedCoId"] = co ?? "", ["deviceInfo.deviceId"] = "device-1",
    };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task The_app_gets_the_same_list_and_its_payment_request_must_carry_a_valid_answer()
    {
        var app = await AppClientAsync();
        var list = await Json(await app.PostAsync("/ConsultancyPay/GetConsultantOrganisations",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["certification"] = "Silver", ["deviceInfo.deviceId"] = "device-1" })));
        Assert.Equal("1", list.GetProperty("status").GetString());
        Assert.Equal(new string?[] { "CO_A", "CO_C" }, list.GetProperty("organisations").EnumerateArray().Select(o => o.GetProperty("userId").GetString()).ToArray());
        Assert.Equal("Gamma Partners", list.GetProperty("organisations")[1].GetProperty("userName").GetString());

        var missing = await Json(await app.PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest(null, null))));
        Assert.Equal("0", missing.GetProperty("status").GetString());
        Assert.Equal(HandholdingCoChoice.Required, missing.GetProperty("errorMessage").GetString());
        var usedUp = await Json(await app.PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest("Yes", "CO_B"))));
        Assert.Equal(HandholdingCoChoice.NotAvailable, usedUp.GetProperty("errorMessage").GetString());
        Assert.Empty(Calls("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS"));

        var ok = await Json(await app.PostAsync("/ConsultancyPay/GetToken", new FormUrlEncodedContent(AppRequest("Yes", "CO_C"))));
        Assert.Equal("1", ok.GetProperty("status").GetString());
        var kept = Assert.Single(Calls(HandholdingCoChoice.OrderSql));
        Assert.Equal(ok.GetProperty("orderId").GetString(), FakeSql.Arg(kept.Args, "TransactionId"));
        Assert.Equal("CO_C", FakeSql.Arg(kept.Args, "CoId"));

        var bound = typeof(ConsultancyMobilePaymentController).GetMethod(nameof(ConsultancyMobilePaymentController.GetConsultantOrganisations))!
            .GetCustomAttribute<DeviceBoundAttribute>();
        Assert.Equal(["zedId"], bound!.UserFields);
    }

    /// <summary>2026-12-29: a level closed by the certificate: the sentence for the app, and "closed" for the installed ones.</summary>
    [Fact]
    public async Task The_app_reads_why_the_certificate_closes_handholding()
    {
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([HandholdingTests.Status()]);
        _host.Sql.Queries[Zed.Portal.Features.Msme.Handholding.HandholdingEligibility.ExtraSql] = _ =>
            [new { CertifiedLevel = "Bronze", ZEDXStatusOfNc = 0, ZEDXPayments = 0, CurrentLevel = "Bronze", CurrentStatus = "WITHDRAWN" }];
        var r = await Json(await (await AppClientAsync()).PostAsync("/ConsultancyPay/GetHandholdingStatus",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["deviceInfo.deviceId"] = "device-1" })));
        var silver = r.GetProperty("levels").EnumerateArray().Single(l => l.GetProperty("certification").GetString() == "Silver");
        Assert.False(silver.GetProperty("canPay").GetBoolean());
        Assert.Equal("closed", silver.GetProperty("lockCode").GetString());
        Assert.Equal("Your Bronze certificate has been withdrawn. Handholding support opens again once your unit is certified again.", silver.GetProperty("lockReason").GetString());
    }

    /// <summary>2026-11-21: the app's handholding screen asks which levels are open and which milestone can be paid.</summary>
    [Fact]
    public async Task The_app_reads_the_handholding_levels_and_the_milestone_due()
    {
        var app = await AppClientAsync();
        async Task<JsonElement> Silver()
        {
            var r = await Json(await app.PostAsync("/ConsultancyPay/GetHandholdingStatus",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["zedId"] = Me, ["deviceInfo.deviceId"] = "device-1" })));
            Assert.Equal("1", r.GetProperty("status").GetString());
            return r.GetProperty("levels").EnumerateArray().Single(l => l.GetProperty("certification").GetString() == "Silver");
        }

        var due = await Silver();
        Assert.Equal("Silver", due.GetProperty("name").GetString());
        Assert.Equal(1, due.GetProperty("nextMilestone").GetInt32());
        Assert.True(due.GetProperty("canPay").GetBoolean());
        Assert.Equal(JsonValueKind.Null, due.GetProperty("refusal").ValueKind);

        // Milestone 1 waits for the unit's acceptance: milestone 2 cannot be paid yet.
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([HandholdingTests.Status(silverStarted: 1, silverCompletion: [16, 0, 0])]);
        var waiting = await Silver();
        Assert.Equal(2, waiting.GetProperty("nextMilestone").GetInt32());
        Assert.False(waiting.GetProperty("canPay").GetBoolean());
        Assert.Contains("Milestone 1 must be completed and accepted", waiting.GetProperty("refusal").GetString());
        Assert.Equal(1, waiting.GetProperty("awaitingAcceptance").GetInt32());

        var bound = typeof(ConsultancyMobilePaymentController).GetMethod(nameof(ConsultancyMobilePaymentController.GetHandholdingStatus))!
            .GetCustomAttribute<DeviceBoundAttribute>();
        Assert.Equal(["zedId"], bound!.UserFields);
    }

    /// <summary>2026-11-21: the app's "Accept Milestone n" (HandholdingAcceptance, as the web page's); 2026-12-16: only with the OTP mailed for it.</summary>
    [Fact]
    public async Task The_app_accepts_a_milestone_with_the_otp_and_is_told_to_pay_the_next_one()
    {
        _host.Sql.Queries[Zed.Portal.Features.Msme.RegistrationContactPerson.ReadSqlIn("dbo")] = _ =>
            [new Zed.Portal.Features.Msme.RegistrationContactPerson.Row("R Sharma", "Director", "9876543210", "contact@acme.test")];
        var app = await AppClientAsync();
        Dictionary<string, string> Form(int milestone, string? otp = null)
        {
            var form = new Dictionary<string, string>
            {
                ["zedId"] = Me, ["certification"] = "Silver", ["milestone"] = milestone.ToString(System.Globalization.CultureInfo.InvariantCulture), ["deviceInfo.deviceId"] = "device-1",
            };
            if (otp is not null) form["otp"] = otp;
            return form;
        }
        Task<JsonElement> Accept(int milestone, string? otp) => app.PostAsync("/ConsultancyPay/AcceptMilestone", new FormUrlEncodedContent(Form(milestone, otp)))
            .ContinueWith(t => Json(t.Result)).Unwrap();
        Task<JsonElement> Otp(int milestone) => app.PostAsync("/ConsultancyPay/MilestoneOtp", new FormUrlEncodedContent(Form(milestone)))
            .ContinueWith(t => Json(t.Result)).Unwrap();

        var noOtp = await Accept(1, null);
        Assert.Equal("0", noOtp.GetProperty("status").GetString());
        Assert.Contains("An OTP is now needed", noOtp.GetProperty("errorMessage").GetString());
        var early = await Otp(1);
        Assert.Equal("Milestone 1 is not waiting for your acceptance.", early.GetProperty("errorMessage").GetString());

        var status = HandholdingTests.Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([status]);
        _host.Sql.Procs["SP_MONITORING_RA_APPLICANT_ACCEPTANCE"] = _ => { status = HandholdingTests.Status(silverStarted: 1, silverCompletion: [100, 0, 0]); return FakeSql.Sets(); };
        var sent = await Otp(1);
        Assert.Equal("1", sent.GetProperty("status").GetString());
        Assert.Equal("contact@acme.test", sent.GetProperty("sentTo").GetString());
        var mail = _host.Email.Sent.Last();
        Assert.Equal("contact@acme.test", mail.To);
        var otp = HandholdingTests.OtpOf(mail.HtmlBody);
        Assert.Equal("Invalid OTP.", (await Accept(1, otp == "000000" ? "111111" : "000000")).GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");

        var ok = await Accept(1, otp);
        Assert.Equal("1", ok.GetProperty("status").GetString());
        Assert.Equal("Pay", ok.GetProperty("next").GetString());
        Assert.Equal(2, ok.GetProperty("nextMilestone").GetInt32());
        Assert.Contains("Please pay for Milestone 2", ok.GetProperty("message").GetString());
        // Used once.
        Assert.Equal("Please request an OTP first.", (await Accept(1, otp)).GetProperty("errorMessage").GetString());

        foreach (var name in new[] { nameof(ConsultancyMobilePaymentController.AcceptMilestone), nameof(ConsultancyMobilePaymentController.MilestoneOtpForApp) })
        {
            var bound = typeof(ConsultancyMobilePaymentController).GetMethod(name)!.GetCustomAttribute<DeviceBoundAttribute>();
            Assert.Equal(["zedId"], bound!.UserFields);
        }
    }

    /// <summary>2026-12-16 (the user: "I had a reject with OTP in MSME app too"): the app rejects a milestone as the web page.</summary>
    [Fact]
    public async Task The_app_rejects_a_milestone_with_reasons_a_remark_and_the_otp()
    {
        _host.Sql.Queries[Zed.Portal.Features.Msme.RegistrationContactPerson.ReadSqlIn("dbo")] = _ =>
            [new Zed.Portal.Features.Msme.RegistrationContactPerson.Row("R Sharma", "Director", "9876543210", "contact@acme.test")];
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
        [
            new
            {
                SettingKey = Zed.Portal.Features.Msme.Handholding.MilestoneRejectionReasons.Key,
                SettingValue = """[{"id":"plan","text":"Plan not followed","active":true},{"id":"old","text":"Old reason","active":false},{"id":"other","text":"Other","active":true}]""",
            },
        ];
        _host.Sql.Queries[Zed.Portal.Features.Msme.Handholding.HandholdingRejection.OrganisationSql] = _ =>
            [new { Email = "co@org.test", OrganisationName = "Best Consultants", UnitName = "Acme" }];
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([HandholdingTests.Status(silverStarted: 1, silverCompletion: [16, 0, 0])]);
        var app = await AppClientAsync();
        Task<JsonElement> Post(string path, Dictionary<string, string> extra)
        {
            var form = new Dictionary<string, string> { ["zedId"] = Me, ["certification"] = "silver", ["milestone"] = "1", ["deviceInfo.deviceId"] = "device-1" };
            foreach (var (k, v) in extra) form[k] = v;
            return app.PostAsync(path, new FormUrlEncodedContent(form)).ContinueWith(t => Json(t.Result)).Unwrap();
        }
        Task<JsonElement> Reject(string ids, string remarks, string otp) =>
            Post("/ConsultancyPay/RejectMilestone", new() { ["reasonIds"] = ids, ["remarks"] = remarks, ["otp"] = otp });

        var screen = await Post("/ConsultancyPay/MilestoneDecision", []);
        Assert.Equal("1", screen.GetProperty("status").GetString());
        Assert.True(screen.GetProperty("waiting").GetBoolean());
        Assert.Equal("contact@acme.test", screen.GetProperty("otpEmail").GetString());
        Assert.Equal("Baseline Diagnostic Study and Handholding Action Plan", screen.GetProperty("milestoneName").GetString());
        Assert.Equal(["plan", "other"], screen.GetProperty("reasons").EnumerateArray().Select(r => r.GetProperty("id").GetString()));
        Assert.Equal(1000, screen.GetProperty("maxRemarks").GetInt32());

        Assert.Equal("Please tick at least one reason from the list.", (await Reject("", "x", "123456")).GetProperty("errorMessage").GetString());
        Assert.Equal("Please tick at least one reason from the list.", (await Reject("old", "x", "123456")).GetProperty("errorMessage").GetString());
        Assert.Equal("Please enter your remark.", (await Reject("plan", " ", "123456")).GetProperty("errorMessage").GetString());
        Assert.Equal("Please request an OTP first.", (await Reject("plan", "Work not done", "123456")).GetProperty("errorMessage").GetString());

        // The accept OTP does not reject: each action has its own.
        Assert.Equal("1", (await Post("/ConsultancyPay/MilestoneOtp", [])).GetProperty("status").GetString());
        var acceptOtp = HandholdingTests.OtpOf(_host.Email.Sent.Last().HtmlBody);
        Assert.Equal("1", (await Post("/ConsultancyPay/MilestoneOtp", new() { ["action"] = "reject" })).GetProperty("status").GetString());
        var mail = _host.Email.Sent.Last();
        Assert.Contains("reject", mail.Subject, StringComparison.OrdinalIgnoreCase);
        var otp = HandholdingTests.OtpOf(mail.HtmlBody);
        if (acceptOtp != otp) Assert.Equal("Invalid OTP.", (await Reject("plan", "Work not done", acceptOtp)).GetProperty("errorMessage").GetString());

        var ok = await Reject("other, plan", " Work not done ", otp);
        Assert.Equal("1", ok.GetProperty("status").GetString());
        Assert.Contains("gone back to your Consultant Organisation", ok.GetProperty("message").GetString());
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Msme.Handholding.HandholdingRejection.RejectSql);
        Assert.Equal(Me, FakeSql.Arg(update.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(update.Args, "Level"));
        Assert.Equal("plan,other", FakeSql.Arg(update.Args, "ReasonIds"));
        Assert.Equal("Work not done", FakeSql.Arg(update.Args, "Remarks"));
        Assert.Equal("co@org.test", _host.Email.Sent.Last().To);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");

        foreach (var name in new[] { nameof(ConsultancyMobilePaymentController.RejectMilestone), nameof(ConsultancyMobilePaymentController.MilestoneDecision) })
        {
            var bound = typeof(ConsultancyMobilePaymentController).GetMethod(name)!.GetCustomAttribute<DeviceBoundAttribute>();
            Assert.Equal(["zedId"], bound!.UserFields);
            Assert.True(bound.TokenRequired);
        }
    }

    private sealed class MobileGateway : ICcAvenueMobileClient
    {
        public Task<SecureTokenResponse?> GetSecureTokenAsync(string orderId, CancellationToken ct) =>
            Task.FromResult<SecureTokenResponse?>(new SecureTokenResponse { responseStatus = "Successful", secureToken = "TOKEN" });

        public Task<string> GetRsaKeyAsync(string orderId, CancellationToken ct) => Task.FromResult("KEY");
    }
}
