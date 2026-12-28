using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Main.Api.Tests;

/// <summary>Handholding Support page of the MSME (api/msme/handholding).</summary>
public sealed partial class HandholdingTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private const string Other = "ZEDMSME000002";
    private const string Api = "/api/msme/handholding";
    private readonly TestHost _host = new();
    private Dictionary<string, object?> _status = Status();

    public HandholdingTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") switch
        {
            Me or Other => FakeSql.Sets([new { UserId = FakeSql.Arg(args, "UserId"), UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]),
            "ASSESSOR1" => FakeSql.Sets([new { UserId = "ASSESSOR1", UserName = "Assessor", RoleId = 3, Email = "as@zed.test" }], [new { ERRORMSG = "SUCCESS" }]),
            _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]),
        };
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 0 }]);
        // SELECT * on ZED_CONSULTANT Msme / MsmeBasicInformation: columns the page never shows must not reach the browser.
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_DETAILS"] = args => FakeSql.Sets(
            [new
            {
                ZedId = FakeSql.Arg(args, "ZedId"), EnterpriseName = "Acme", EnterpriseType = "Micro", RegistrationType = "UDYAM", PUnitName = "Unit 1",
                PAddress = "Plot 4", PDistrictName = "Kanpur", PStateName = "UP", PPin = "208001", PledgeOn = "May 1, 2024", IsSilverPaymentDone = 1,
                MobileNo = "9999999999", PledgeEmailId = "pledge@acme.test", Password = "secret", MsmeId = 77,
            }],
            [new { UdyogAadharNo = "UDYAM-UP-29-0003915", PanNo = "ABCDE1234F", MobileNo = "9999999999" }]);
        _host.Sql.Procs["SP_CONSULTANCY_APP_MSME_STATUS"] = _ => FakeSql.Sets([_status]);
        // 2026-12-16: the OTP goes to the contact person's e-mail (the pledge e-mail).
        _host.Sql.Queries[Zed.Portal.Features.Msme.RegistrationContactPerson.ReadSqlIn("dbo")] = _ =>
            [new Zed.Portal.Features.Msme.RegistrationContactPerson.Row("R Sharma", "Director", "9876543210", "contact@acme.test")];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<b>\s*([0-9]{6})\s*</b>")] private static partial System.Text.RegularExpressions.Regex OtpIn();

    /// <summary>The OTP in a milestone OTP mail.</summary>
    internal static string OtpOf(string html) => OtpIn().Match(html).Groups[1].Value is { Length: 6 } otp ? otp : throw new InvalidOperationException("No OTP in the mail.");

    /// <summary>Asks for the milestone OTP and reads it from the mail (to the contact e-mail).</summary>
    private async Task<string> OtpAsync(HttpClient client, string level, int milestone, string action)
    {
        var sent = await client.PostAsJsonAsync($"{Api}/milestone-otp", new { certification = level, milestone, action });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var mail = _host.Email.Sent.Last();
        Assert.Equal("contact@acme.test", mail.To);
        Assert.DoesNotContain(OtpOf(mail.HtmlBody), mail.Subject);
        return OtpOf(mail.HtmlBody);
    }

    public void Dispose() => _host.Dispose();

    /// <summary>A row shaped like SP_CONSULTANCY_APP_MSME_STATUS (only the columns used).</summary>
    internal static Dictionary<string, object?> Status(
        int enableSilver = 1, int enableGold = 0, int silverStarted = 0, int[]? silverCompletion = null, int goldStarted = 0, int[]? goldCompletion = null)
    {
        var s = silverCompletion ?? [0, 0, 0];
        var g = goldCompletion ?? [0, 0, 0];
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["EnableSilver"] = enableSilver, ["EnableGold"] = enableGold,
            ["SilverStatusOfNc"] = silverStarted, ["GoldStatusOfNc"] = goldStarted,
            ["SilverStatus"] = silverStarted > 0 ? 2 : 0, ["GoldStatus"] = 0, ["Nc1StatusTextSilver"] = "internal text",
            ["IsCouponUsed"] = 0, ["SilverIncentives"] = "https://old/Incentive/Details/9?ct=Silver",
        };
        for (var i = 1; i <= 3; i++)
        {
            row[$"MilestoneCompletionStatus{i}"] = s[i - 1];
            row[$"MilestoneCompletionStatusGold{i}"] = g[i - 1];
            row[$"SilverStatusOfNc{i}"] = silverStarted >= i ? 1 : 0;
            row[$"GoldStatusOfNc{i}"] = goldStarted >= i ? 1 : 0;
        }
        return row;
    }

    private async Task<HttpClient> SignedInAsync(string user = Me)
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = user, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>2026-12-18 (Admin review, F12): the highest by the Admin's order; 2026-12-29: whatever its status, which is read with it.</summary>
    [Fact]
    public void The_certified_level_follows_the_admins_order_and_its_status_is_read_too()
    {
        Assert.Contains(Zed.Portal.Features.Documents.CurrentCertificate.Sql, HandholdingEligibility.ExtraSql);
        Assert.DoesNotContain("NOT IN ('EXPIRED', 'WITHDRAWN')", HandholdingEligibility.ExtraSql);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(HandholdingEligibility.ExtraSql, @"S\.OrderNo FROM dbo\.SectionTypes").Count);
        Assert.Equal(["Silver", "Gold"], HandholdingEligibility.OptionsAt("Bronze"));
    }

    [Fact]
    public async Task Endpoints_require_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Api)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1 })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_CONSULTANCY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Staff_accounts_are_forbidden()
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ASSESSOR1", password = "Right#Pass1" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1 })).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");
    }

    [Fact]
    public async Task Summary_is_for_the_signed_in_unit_and_carries_only_the_shown_columns()
    {
        _status = Status(silverStarted: 1, silverCompletion: [100, 0, 0]);
        var client = await SignedInAsync();

        var json = await client.GetFromJsonAsync<JsonElement>($"{Api}?zedId={Other}");

        Assert.All(_host.Sql.Calls.Where(c => c.Name.StartsWith("SP_CONSULTANCY", StringComparison.Ordinal)), c => Assert.Equal(Me, FakeSql.Arg(c.Args, "ZedId")));
        var msme = json.GetProperty("msme");
        Assert.Equal(Me, msme.GetProperty("ZedId").GetString());
        Assert.Equal("Acme", msme.GetProperty("EnterpriseName").GetString());
        foreach (var hidden in new[] { "Password", "MobileNo", "PledgeEmailId", "MsmeId" }) Assert.False(msme.TryGetProperty(hidden, out _), hidden);
        var basic = json.GetProperty("basicInfo");
        Assert.Equal("UDYAM-UP-29-0003915", basic.GetProperty("UdyogAadharNo").GetString());
        Assert.False(basic.TryGetProperty("PanNo", out _));
        var status = json.GetProperty("status");
        Assert.Equal(100, status.GetProperty("MilestoneCompletionStatus1").GetInt32());
        Assert.False(status.TryGetProperty("Nc1StatusTextSilver", out _));
        Assert.False(status.TryGetProperty("SilverIncentives", out _));

        var silver = json.GetProperty("levels").EnumerateArray().Single(l => l.GetProperty("certification").GetString() == "Silver");
        Assert.True(silver.GetProperty("canPay").GetBoolean());
        Assert.Equal(2, silver.GetProperty("nextMilestone").GetInt32());
        var gold = json.GetProperty("levels").EnumerateArray().Single(l => l.GetProperty("certification").GetString() == "Gold");
        Assert.False(gold.GetProperty("canPay").GetBoolean());   // EnableGold = 0
    }

    [Fact]
    public async Task Unit_without_consultancy_record_gets_not_found()
    {
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_DETAILS"] = _ => FakeSql.Sets([], []);
        var client = await SignedInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Api)).StatusCode);
    }

    [Theory]
    [InlineData(1, 0, new[] { 0, 0, 0 }, true, 1, null)]
    [InlineData(1, 1, new[] { 16, 0, 0 }, false, 2, "Milestone 1 must be completed and accepted before Milestone 2 can be paid.")]
    [InlineData(1, 1, new[] { 100, 0, 0 }, true, 2, null)]
    [InlineData(1, 2, new[] { 100, 9, 0 }, false, 3, "Milestone 2 must be completed and accepted before Milestone 3 can be paid.")]
    [InlineData(1, 3, new[] { 100, 100, 100 }, false, 3, "All milestones of Handholding Support for this level have been paid.")]
    [InlineData(0, 0, new[] { 0, 0, 0 }, false, 1, "Handholding Support is not available for this level.")]
    public void Eligibility_follows_the_milestone_rules(int enable, int started, int[] completion, bool canPay, int next, string? refusal)
    {
        var state = HandholdingEligibility.Evaluate(Status(enableSilver: enable, silverStarted: started, silverCompletion: completion), "Silver");
        Assert.Equal(canPay, state.CanPay);
        Assert.Equal(next, state.NextMilestone);
        Assert.Equal(refusal, state.Refusal);
    }

    // 2026-11-16 (approved): the levels a unit may take follow its latest certified main level; a started level stays open.
    [Theory]
    [InlineData("Bronze", 0, 0, 0, "Silver,Gold")]
    [InlineData("Bronze", 0, 1, 0, "Gold")]            // Gold started: Silver closes (as the legacy rule)
    [InlineData("Silver", 0, 0, 0, "Gold")]
    [InlineData("Gold", 0, 0, 0, "ZEDX")]
    [InlineData("ZEDX", 0, 0, 0, "")]                // no handholding after ZED-X
    [InlineData(null, 0, 0, 0, "")]                  // not certified
    [InlineData("Gold", 2, 0, 0, "Silver")]          // Silver started before Gold came: it goes on; ZED-X waits for it (2026-12-16)
    [InlineData("Silver", 1, 0, 0, "Silver")]        // the user's case: Silver handholding at milestone 1, Silver certified: Gold waits
    [InlineData("Gold", 0, 1, 0, "Gold")]            // Gold handholding unfinished, Gold certified: ZED-X waits
    [InlineData("ZEDX", 0, 0, 1, "ZEDX")]            // ZED-X handholding started before ZED-X came: it goes on
    public void The_levels_follow_the_certified_level(string? certified, int silverStarted, int goldStarted, int zedxStarted, string open)
    {
        var row = HandholdingEligibility.Apply(Status(enableSilver: 0, enableGold: 0, silverStarted: silverStarted, goldStarted: goldStarted),
            new HandholdingEligibility.Extra(certified, zedxStarted, zedxStarted > 0 ? 9 : null, null, null, zedxStarted));
        var enabled = HandholdingEligibility.Levels.Where(l => HandholdingEligibility.Int(row, "Enable" + l) == 1);
        Assert.Equal(open, string.Join(",", enabled));
    }

    // 2026-12-17 (the user: "Handholding can be taken once at any certification level"): one handholding per certificate.
    private static readonly DateTime Bronzed = new(2026, 1, 10), Silvered = new(2026, 9, 1);

    private static Dictionary<string, object?> Once(string certified, int silverStarted = 0, int[]? silver = null, int goldStarted = 0, int[]? gold = null,
        DateTime? certifiedOn = null, DateTime? silverFinished = null, DateTime? goldFinished = null, int goldRounds = 0) =>
        HandholdingEligibility.Apply(Status(enableSilver: 0, enableGold: 0, silverStarted: silverStarted, silverCompletion: silver, goldStarted: goldStarted, goldCompletion: gold),
            new HandholdingEligibility.Extra(certified, 0, null, null, null, 0, certifiedOn, silverFinished, goldFinished, GoldRounds: goldRounds));

    private static string Open(Dictionary<string, object?>? row) =>
        string.Join(",", HandholdingEligibility.Levels.Where(l => HandholdingEligibility.Int(row, "Enable" + l) == 1));

    private static string? Text(Dictionary<string, object?>? row, string key) => row?.TryGetValue(key, out var v) == true ? v as string : null;

    [Fact]
    public void Bronze_one_handholding_then_nothing_until_the_next_certificate()
    {
        // Silver taken and finished at Bronze: Gold stays closed while the unit is Bronze.
        var row = Once("Bronze", silverStarted: 3, silver: [100, 100, 100], certifiedOn: Bronzed, silverFinished: new DateTime(2026, 5, 1));
        Assert.Equal("", Open(row));
        Assert.Equal(("taken", "Silver", "Silver"), (Text(row, "GoldLockCode"), Text(row, "GoldLockWith"), Text(row, "GoldLockOpensAt")));
        // Silver running at Bronze: Gold says the same, ZED-X waits for Gold certification.
        row = Once("Bronze", silverStarted: 1, certifiedOn: Bronzed);
        Assert.Equal("Silver", Open(row));
        Assert.Equal(("taken", "zedx"), (Text(row, "GoldLockCode"), Text(row, "ZEDXLockCode")));
    }

    [Fact]
    public void Gold_taken_at_Bronze_opens_again_at_Silver_as_a_new_round()
    {
        var row = Once("Silver", goldStarted: 3, gold: [100, 100, 100], certifiedOn: Silvered, goldFinished: new DateTime(2026, 6, 1));
        Assert.Equal("Gold", Open(row));
        Assert.Equal(1, HandholdingEligibility.Int(row, "GoldNewRound"));
        Assert.Equal("certified", Text(row, "SilverLockCode"));
        // Once that round is kept aside (GoldR1), the level starts afresh and lists its earlier round.
        row = Once("Silver", certifiedOn: Silvered, goldRounds: 1);
        Assert.Equal("Gold", Open(row));
        Assert.Equal(0, HandholdingEligibility.Int(row, "GoldNewRound"));
        var state = HandholdingEligibility.Evaluate(row, "Gold");
        Assert.Equal(("NotStarted", 1, true), (state.Phase, state.EarlierRounds, state.CanPay));
    }

    [Fact]
    public void Gold_running_when_Silver_came_counts_for_the_Silver_level()
    {
        // Still running at the Silver certificate: it goes on, no second round.
        var row = Once("Silver", goldStarted: 2, gold: [100, 0, 0], certifiedOn: Silvered);
        Assert.Equal(("Gold", 0), (Open(row), HandholdingEligibility.Int(row, "GoldNewRound")));
        // Finished after the Silver certificate: taken at Silver level, nothing more until Gold certification.
        row = Once("Silver", goldStarted: 3, gold: [100, 100, 100], certifiedOn: Silvered, goldFinished: Silvered.AddDays(40));
        Assert.Equal(("", 0), (Open(row), HandholdingEligibility.Int(row, "GoldNewRound")));
        Assert.Equal("Completed", HandholdingEligibility.Evaluate(row, "Gold").Phase);
    }

    [Fact]
    public void A_running_level_keeps_the_next_one_closed_with_its_reason()
    {
        // Silver certified while its Silver handholding still runs: Gold opens after it.
        var row = Once("Silver", silverStarted: 2, silver: [100, 0, 0], certifiedOn: Silvered);
        Assert.Equal("Silver", Open(row));
        Assert.Equal(("busy", "Silver"), (Text(row, "GoldLockCode"), Text(row, "GoldLockWith")));
        Assert.Equal("Locked", HandholdingEligibility.Evaluate(row, "Gold").Phase);
        Assert.Equal("bronze", Text(Once(null!), "SilverLockCode"));
    }

    // 2026-12-29 (the user: "For uptake of handholding, existing certificate active must be there ... if the applicant started the
    // handholding ..., after that the certificate is suspended or withdrawn, do not stop the process"; row 6: expired alike).
    private static Dictionary<string, object?> With(string certified, string status, string? current = null, int silverStarted = 0, int[]? silver = null,
        int goldStarted = 0, int[]? gold = null, DateTime? certifiedOn = null, DateTime? silverFinished = null) =>
        HandholdingEligibility.Apply(Status(enableSilver: 1, enableGold: 1, silverStarted: silverStarted, silverCompletion: silver, goldStarted: goldStarted, goldCompletion: gold),
            new HandholdingEligibility.Extra(certified, 0, null, null, null, 0, certifiedOn, silverFinished, CurrentLevel: current ?? certified, CurrentStatus: status))!;

    [Theory]
    [InlineData("SUSPENDED", "suspended", "Your Bronze certificate is suspended. Handholding support opens again once the certificate is active.")]
    [InlineData("WITHDRAWN", "withdrawn", "Your Bronze certificate has been withdrawn. Handholding support opens again once your unit is certified again.")]
    [InlineData("EXPIRED", "expired", "Your Bronze certificate has expired. Handholding support opens again once your unit is certified again.")]
    public void No_handholding_starts_while_the_current_certificate_is_not_active(string status, string code, string reason)
    {
        var row = With("Bronze", status);
        Assert.Equal("", Open(row));
        Assert.Equal((code, "Bronze"), (Text(row, "SilverLockCode"), Text(row, "SilverLockWith")));
        var state = HandholdingEligibility.Evaluate(row, "Silver");
        Assert.Equal((false, reason, reason), (state.CanPay, state.Refusal, state.LockReason));
        // A Bronze UPGRADED by a Silver that is no longer active opens nothing either (the Silver decides).
        row = With("Silver", status);
        Assert.Equal("", Open(row));
        Assert.Contains("Your Silver certificate", HandholdingEligibility.Evaluate(row, "Gold").Refusal);
        // Active again, or renewing with a certificate that is still valid: open.
        Assert.Equal("Gold", Open(With("Silver", "ACTIVE")));
    }

    [Theory]
    [InlineData("SUSPENDED")]
    [InlineData("WITHDRAWN")]
    [InlineData("EXPIRED")]
    public void A_started_handholding_goes_on_to_the_end_whatever_happens_to_the_certificate(string status)
    {
        // Milestone 1 paid and accepted, then the certificate: milestone 2, then 3, can be paid.
        var state = HandholdingEligibility.Evaluate(With("Bronze", status, silverStarted: 1, silver: [100, 0, 0]), "Silver");
        Assert.Equal((true, 2, (string?)null), (state.CanPay, state.NextMilestone, state.Refusal));
        state = HandholdingEligibility.Evaluate(With("Bronze", status, silverStarted: 2, silver: [100, 100, 0]), "Silver");
        Assert.Equal((true, 3), (state.CanPay, state.NextMilestone));
        // The level it did not start stays closed.
        Assert.False(HandholdingEligibility.Evaluate(With("Bronze", status, silverStarted: 1, silver: [100, 0, 0]), "Gold").CanPay);
        Assert.Equal("Completed", HandholdingEligibility.Evaluate(With("Bronze", status, silverStarted: 3, silver: [100, 100, 100]), "Silver").Phase);
    }

    /// <summary>Row 6: "in case of renewal, all the benefits will also be applicable after getting the certificate renewed".</summary>
    [Fact]
    public void A_renewed_certificate_opens_a_new_handholding()
    {
        DateTime finished = new(2026, 5, 1), renewed = new(2026, 12, 1);
        // Bronze expired after a finished Silver handholding: closed, with the certificate as the reason.
        var row = With("Bronze", "EXPIRED", silverStarted: 3, silver: [100, 100, 100], certifiedOn: Bronzed, silverFinished: finished);
        Assert.Equal("", Open(row));
        // Renewed: one handholding per certificate, so Silver or Gold again.
        row = With("Bronze", "ACTIVE", silverStarted: 3, silver: [100, 100, 100], certifiedOn: renewed, silverFinished: finished);
        Assert.Equal("Silver,Gold", Open(row));
        Assert.Equal(1, HandholdingEligibility.Int(row, "SilverNewRound"));
    }

    [Fact]
    public void An_earlier_rounds_photos_are_read_from_its_label_folder_first()
    {
        var stored = "https://x/consultancymobileapi/SaPhotos/ZEDMSME1/Gold/SiteTour/1.jpg";
        Assert.Equal(["https://x/consultancymobileapi/SaPhotos/ZEDMSME1/GoldR1/SiteTour/1.jpg", stored],
            Zed.Core.Handholding.HandholdingRounds.EarlierPaths([stored], "ZEDMSME1", "GoldR1"));
        Assert.Equal([stored], Zed.Core.Handholding.HandholdingRounds.EarlierPaths([stored], "ZEDMSME1", "Gold"));
        Assert.Equal(("Gold", "GoldR2"), (Zed.Core.Handholding.HandholdingRounds.LevelOf("GoldR2"), Zed.Core.Handholding.HandholdingRounds.Stored("Gold", 2)));
    }

    [Fact]
    public void A_finished_level_no_longer_counts_as_started()
    {
        // Silver's three milestones accepted, the unit is Silver-certified: Gold opens, Silver does not.
        var row = HandholdingEligibility.Apply(Status(silverStarted: 3, silverCompletion: [100, 100, 100]),
            new HandholdingEligibility.Extra("Silver", 0, null, null, null, 0));
        Assert.Equal((0, 1, 0), (HandholdingEligibility.Int(row, "EnableSilver"), HandholdingEligibility.Int(row, "EnableGold"), HandholdingEligibility.Int(row, "EnableZEDX")));
        // Not readable: the procedure's Silver / Gold stay, ZED-X is closed.
        row = HandholdingEligibility.Apply(Status(enableSilver: 1, enableGold: 1), null);
        Assert.Equal((1, 1, 0), (HandholdingEligibility.Int(row, "EnableSilver"), HandholdingEligibility.Int(row, "EnableGold"), HandholdingEligibility.Int(row, "EnableZEDX")));
    }

    [Fact]
    public async Task A_gold_certified_unit_can_take_zedx_handholding()
    {
        _status = Status(enableSilver: 1, enableGold: 1);
        _host.Sql.Queries[HandholdingEligibility.ExtraSql] = args => FakeSql.Arg(args, "ZedId") == Me
            ? [new { CertifiedLevel = "Gold", ZEDXStatusOfNc = 1, ZEDX1 = 100, ZEDX2 = (int?)null, ZEDX3 = (int?)null, ZEDXPayments = 1 }]
            : [];
        var client = await SignedInAsync();

        var json = await client.GetFromJsonAsync<JsonElement>(Api);

        var status = json.GetProperty("status");
        Assert.Equal((0, 0, 1), (status.GetProperty("EnableSilver").GetInt32(), status.GetProperty("EnableGold").GetInt32(), status.GetProperty("EnableZEDX").GetInt32()));
        Assert.Equal(100, status.GetProperty("MilestoneCompletionStatusZEDX1").GetInt32());
        Assert.Equal(4, status.GetProperty("ZEDXStatus").GetInt32());
        Assert.Equal(1, status.GetProperty("ZEDXStatusOfNc1").GetInt32());
        Assert.Equal(1, json.GetProperty("msme").GetProperty("IsZEDXPaymentDone").GetInt32());
        var levels = json.GetProperty("levels").EnumerateArray().ToList();
        Assert.Equal(["Silver", "Gold", "ZEDX"], levels.Select(l => l.GetProperty("certification").GetString()));
        var zedx = levels.Single(l => l.GetProperty("certification").GetString() == "ZEDX");
        Assert.True(zedx.GetProperty("canPay").GetBoolean());
        Assert.Equal(2, zedx.GetProperty("nextMilestone").GetInt32());
        Assert.False(levels.Single(l => l.GetProperty("certification").GetString() == "Silver").GetProperty("canPay").GetBoolean());
    }

    [Fact]
    public void Zedx_uses_its_own_completion_columns()
    {
        Assert.Equal("MilestoneCompletionStatusZEDX2", HandholdingEligibility.CompletionColumn("ZEDX", 2));
        Assert.Equal("ZEDX", HandholdingEligibility.Canonical("zedx"));
        Assert.Equal("ZED-X", HandholdingEligibility.Display("ZEDX"));
    }

    [Fact]
    public void Gold_uses_its_own_completion_columns()
    {
        var state = HandholdingEligibility.Evaluate(Status(enableGold: 1, goldStarted: 1, goldCompletion: [16, 0, 0], silverCompletion: [100, 100, 100]), "Gold");
        Assert.False(state.CanPay);
        Assert.Equal(1, state.AwaitingAcceptance);
        Assert.Null(HandholdingEligibility.Evaluate(null, "Gold").AwaitingAcceptance);
    }

    [Fact]
    public async Task Accepting_a_milestone_needs_that_milestone_to_wait_for_acceptance()
    {
        _status = Status(silverStarted: 1, silverCompletion: [9, 0, 0]);
        var client = await SignedInAsync();

        var early = await client.PostAsJsonAsync($"{Api}/milestone-otp", new { certification = "Silver", milestone = 1, action = "accept" });
        Assert.Equal("Milestone 1 is not waiting for your acceptance.", await early.ProblemTitle());
        var invalid = await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Bronze", milestone = 1 });
        Assert.Equal("Invalid milestone.", await invalid.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");

        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        var other = await client.PostAsJsonAsync($"{Api}/milestone-otp", new { certification = "Silver", milestone = 2, action = "accept" });
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);

        var ok = await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "silver", milestone = 1, zedId = Other, otp = await OtpAsync(client, "Silver", 1, "accept") });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var call = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");
        Assert.Equal(Me, FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal(Me, FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "CertificationType"));
    }

    [Fact]
    public async Task Failed_acceptance_returns_a_generic_message()
    {
        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        _host.Sql.Procs["SP_MONITORING_RA_APPLICANT_ACCEPTANCE"] = _ => throw new ProcedureError();
        var client = await SignedInAsync();
        var r = await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1, otp = await OtpAsync(client, "Silver", 1, "accept") });
        Assert.Equal("The milestone could not be accepted. Please try again.", await r.ProblemTitle());
    }

    /// <summary>A fee row of SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS for the milestone due.</summary>
    private void Fee(int milestone, bool payAll, decimal due) =>
        _host.Sql.Procs["SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS"] = _ =>
        {
            var row = new Dictionary<string, object?>
            {
                ["Id"] = 40 + milestone, ["Total"] = "200000.00", ["Coupon"] = null, ["ApplicantContributionAfterSubsidy"] = due.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["NetPaybleTds15"] = "0", ["NetPaybleTds75"] = "0", ["UdyamPanNo"] = "ABCDE1234F", ["MileStone"] = milestone, ["PayAllAtMilestone1"] = payAll,
            };
            return FakeSql.Sets([row], [row], [new { IsCouponUsed = 1 }]);
        };

    /// <summary>
    /// 2026-11-21 (the user): one payment for all milestones: accepting milestone 1 starts milestone 2 at once (its Rs 0 payment, the
    /// same Consultant Organisation), no payment page; each milestone paid: accepting sends the unit to milestone 2's payment.
    /// </summary>
    [Fact]
    public async Task Accepting_starts_the_next_milestone_when_paid_at_milestone_1_else_leads_to_its_payment()
    {
        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        _host.Sql.Procs["SP_MONITORING_RA_APPLICANT_ACCEPTANCE"] = _ => { _status = Status(silverStarted: 1, silverCompletion: [100, 0, 0]); return FakeSql.Sets(); };
        _host.Sql.Procs["SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"] = _ => { _status = Status(silverStarted: 2, silverCompletion: [100, 0, 0]); return FakeSql.Sets(); };
        Fee(2, payAll: true, due: 0);
        var client = await SignedInAsync();

        var started = await (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1, otp = await OtpAsync(client, "Silver", 1, "accept") })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Started", started.GetProperty("next").GetString());
        Assert.Equal(2, started.GetProperty("nextMilestone").GetInt32());
        Assert.Contains("Milestone 2 has started", started.GetProperty("message").GetString());
        var zero = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS");
        Assert.Equal("Silver", FakeSql.Arg(zero.Args, "Certification"));

        // Each milestone paid: milestone 2 has its own payment.
        var zeroCalls = _host.Sql.Calls.Count(c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS");
        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        Fee(2, payAll: false, due: 23600);
        var pay = await (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1, otp = await OtpAsync(client, "Silver", 1, "accept") })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pay", pay.GetProperty("next").GetString());
        Assert.Equal(2, pay.GetProperty("nextMilestone").GetInt32());
        Assert.Equal(zeroCalls, _host.Sql.Calls.Count(c => c.Name == "SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS"));

        // Milestone 3: complete.
        _status = Status(silverStarted: 3, silverCompletion: [100, 100, 16]);
        var done = await (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 3, otp = await OtpAsync(client, "Silver", 3, "accept") })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Completed", done.GetProperty("next").GetString());
        Assert.Equal(JsonValueKind.Null, done.GetProperty("nextMilestone").ValueKind);
        // 2026-12-17: the unit is mailed the link of its handholding case study (Admin → Case Study Settings: units open it, mail on).
        var study = Assert.Single(_host.Email.Sent, m => m.Subject.Contains("handholding case study", StringComparison.Ordinal));
        Assert.Contains("msme/report/case-study/Silver", study.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// 2026-12-16 (the user: "After entering the OTP, only acceptance will be considered and rejection also"): the OTP of the last mail,
    /// for that level, milestone and action, used once; wrong five times needs a new one.
    /// </summary>
    [Fact]
    public async Task Accepting_needs_the_otp_mailed_for_that_milestone_and_action()
    {
        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        var client = await SignedInAsync();
        async Task<string?> Accept(string? otp) =>
            await (await client.PostAsJsonAsync($"{Api}/accept-milestone", new { certification = "Silver", milestone = 1, otp })).ProblemTitle();

        Assert.Equal("Please request an OTP first.", await Accept("123456"));
        var rejectOtp = await OtpAsync(client, "Silver", 1, "reject");
        Assert.Equal("Please request an OTP first.", await Accept(rejectOtp));
        var otp = await OtpAsync(client, "Silver", 1, "accept");
        var wrong = otp == "000000" ? "111111" : "000000";
        for (var i = 1; i < MilestoneOtp.MaxFailures; i++) Assert.Equal("Invalid OTP.", await Accept(wrong));
        Assert.Equal("Too many wrong attempts. Please request a new OTP.", await Accept(wrong));
        Assert.Equal("Too many wrong attempts. Please request a new OTP.", await Accept(otp));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");

        // Five mails in 30 minutes at most (three sent above).
        for (var i = 3; i <= MilestoneOtp.MaxSends; i++) await OtpAsync(client, "Silver", 1, "accept");
        var more = await client.PostAsJsonAsync($"{Api}/milestone-otp", new { certification = "Silver", milestone = 1, action = "accept" });
        Assert.Equal("Too many OTP requests. Please try again after 30 minutes.", await more.ProblemTitle());
        Assert.Equal("Invalid milestone.", await (await client.PostAsJsonAsync($"{Api}/milestone-otp", new { certification = "Silver", milestone = 1, action = "delete" })).ProblemTitle());
    }

    /// <summary>
    /// 2026-12-16 (the user: "Applicant reject the case, it will go to consultant organization in quality check with his remark. Please
    /// provide multiple checkbox for the rejection regions."): the reasons ticked (Admin's list, those switched on), a remark and the
    /// OTP; the milestone goes back to the quality check (15) with them, a history line, and the organisation is mailed.
    /// </summary>
    [Fact]
    public async Task Rejecting_sends_the_milestone_back_to_the_quality_check_with_the_reasons_and_remark()
    {
        _status = Status(enableGold: 1, goldStarted: 2, goldCompletion: [100, 16, 0]);
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
        [
            new
            {
                SettingKey = MilestoneRejectionReasons.Key,
                SettingValue = """[{"id":"plan","text":"Plan not followed","active":true},{"id":"old","text":"Old reason","active":false},{"id":"other","text":"Other","active":true}]""",
            },
        ];
        _host.Sql.Queries[HandholdingRejection.OrganisationSql] = _ => [new { Email = "co@org.test", OrganisationName = "Best Consultants", UnitName = "Acme Unit 1" }];
        var client = await SignedInAsync();

        var view = await client.GetFromJsonAsync<JsonElement>($"{Api}/milestone/gold/2");
        Assert.True(view.GetProperty("waiting").GetBoolean());
        Assert.Equal("contact@acme.test", view.GetProperty("otpEmail").GetString());
        Assert.Equal("Implementation & Progress Review 1", view.GetProperty("milestoneName").GetString());
        Assert.Equal(["plan", "other"], view.GetProperty("reasons").EnumerateArray().Select(r => r.GetProperty("id").GetString()));

        async Task<string?> Reject(string[] ids, string? remarks, string? otp) =>
            await (await client.PostAsJsonAsync($"{Api}/reject-milestone", new { certification = "Gold", milestone = 2, reasonIds = ids, remarks, otp })).ProblemTitle();
        Assert.Equal("Please tick at least one reason from the list.", await Reject([], "x", "123456"));
        Assert.Equal("Please tick at least one reason from the list.", await Reject(["old"], "x", "123456"));
        Assert.Equal("Please enter your remark.", await Reject(["plan"], "  ", "123456"));
        Assert.Equal("Please request an OTP first.", await Reject(["plan"], "Work not done", "123456"));

        var otp = await OtpAsync(client, "Gold", 2, "reject");
        var ok = await client.PostAsJsonAsync($"{Api}/reject-milestone", new { certification = "gold", milestone = 2, reasonIds = new[] { "other", "plan" }, remarks = " Work not done ", otp, zedId = Other });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == HandholdingRejection.RejectSql);
        Assert.Equal(Me, FakeSql.Arg(update.Args, "ZedId"));
        Assert.Equal("Gold", FakeSql.Arg(update.Args, "Level"));
        Assert.Equal("2", FakeSql.Arg(update.Args, "Milestone"));
        Assert.Equal("plan,other", FakeSql.Arg(update.Args, "ReasonIds"));
        Assert.Equal("Plan not followed; Other", FakeSql.Arg(update.Args, "Reasons"));
        Assert.Equal("Work not done", FakeSql.Arg(update.Args, "Remarks"));
        Assert.Contains("SET CertificationStatus = 15", HandholdingRejection.RejectSql);
        var history = Assert.Single(_host.Sql.Calls, c => c.Name == HandholdingRejection.HistorySql);
        Assert.Equal("Rejected by the applicant: Plan not followed; Other – Work not done", FakeSql.Arg(history.Args, "Descrip"));
        Assert.Contains(_host.Sql.Transactions, t => t.Committed && t.Calls.Contains(HandholdingRejection.RejectSql) && t.Calls.Contains(HandholdingRejection.HistorySql));
        var mail = _host.Email.Sent.Last();
        Assert.Equal("co@org.test", mail.To);
        Assert.Contains("Plan not followed; Other", mail.HtmlBody);
        Assert.Contains("Work not done", mail.HtmlBody);
        // 2026-12-17: the unit's name (plant name first) and a link to the Consultancy sign-in.
        Assert.Contains("Acme Unit 1 (ZED ID", mail.HtmlBody);
        Assert.Contains("/Consultancy/login\"", mail.HtmlBody);
        Assert.Contains("NULLIF(LTRIM(RTRIM(m.PUnitName)), '')", HandholdingRejection.OrganisationSql);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MONITORING_RA_APPLICANT_ACCEPTANCE");
        var audit = _host.Sql.Calls.Last(c => c.Name.Contains("V4MsmeEditHistory") && c.Name.StartsWith("INSERT"));
        Assert.Equal("Handholding: milestone rejected", FakeSql.Arg(audit.Args, "Action"));
        Assert.DoesNotContain(otp, FakeSql.Arg(audit.Args, "Data"));
    }

    [Fact]
    public async Task A_milestone_not_waiting_cannot_be_rejected()
    {
        _status = Status(silverStarted: 1, silverCompletion: [16, 0, 0]);
        _host.Sql.Executes[HandholdingRejection.RejectSql] = (_, _) => 0; // accepted meanwhile (another window)
        var client = await SignedInAsync();
        var otp = await OtpAsync(client, "Silver", 1, "reject");
        var r = await client.PostAsJsonAsync($"{Api}/reject-milestone", new { certification = "Silver", milestone = 1, reasonIds = new[] { "other" }, remarks = "No", otp });
        Assert.Equal("Milestone 1 is not waiting for your acceptance.", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == HandholdingRejection.HistorySql);
    }

    private sealed class ProcedureError() : System.Data.Common.DbException("Invalid column name 'internal'.");
}
