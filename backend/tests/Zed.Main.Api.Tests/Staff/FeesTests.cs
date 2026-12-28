using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Main.Api.Tests.Staff;

public sealed class FeesTests : IDisposable
{
    private readonly TestHost _host = new();

    private static Dictionary<string, object?> Row(int id, string type, string level, decimal fee, decimal? coupon, decimal subsidyPct, int special = 0) => new()
    {
        ["Id"] = id, ["EnterpriseTypee"] = type, ["Certification"] = level, ["AssessmentFee"] = fee, ["Gst"] = fee * 0.18m, ["Total"] = fee * 1.18m,
        ["Coupon"] = coupon, ["AssessmentFeeAfterCoupon"] = null, ["GstAfterCoupon"] = null, ["TotalAfterCoupon"] = null,
        ["SubsidyPer"] = 0m, ["SubsidyAmount"] = 0m, ["GstAfterSubsidy"] = 0m, ["ApplicantContributionAfterSubsidy"] = 0m,
        ["Tds15"] = 0m, ["Tds75"] = 0m, ["NetPaybleTds15"] = 0m, ["NetPaybleTds75"] = 0m,
        ["IsActive"] = true, ["SpecialCategory"] = special, ["SubsidyPercentage"] = subsidyPct,
    };

    public FeesTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = args => FakeSql.Arg(args, "MsmeType") switch
        {
            "Micro" => FakeSql.Sets(
            [
                Row(1, "Micro", "Bronze", 10000m, null, 80m),
                Row(2, "Micro", "Silver", 20000m, null, 80m),
                Row(3, "Micro", "Bronze", 10000m, 1000m, 80m),
                Row(4, "Micro", "Bronze", 9000m, null, 100m, 1),
            ]),
            "Rejected" => FakeSql.Sets([Row(9, "Rejected", "Bronze", 10000m, null, 0m)]),
            "Recertification" => FakeSql.Sets([Row(10, "RECERTIFICATION", "Silver", 40000m, null, 0m)]),
            _ => FakeSql.Sets([]),
        };
    }

    public void Dispose() => _host.Dispose();

    /// <summary>The row saves: one batch per row (the share and the amounts in one transaction).</summary>
    private List<(string Name, object? Args)> Updates() =>
        _host.Sql.Calls.Where(c => c.Name.Contains("SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal)).ToList();

    private static decimal Dec(object? args, string name) => decimal.Parse(FakeSql.Arg(args, name)!, System.Globalization.CultureInfo.CurrentCulture);

    [Fact]
    public async Task Anonymous_gets_401_and_other_staff_roles_403()
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/staff/fees/Micro")).StatusCode);
        foreach (var user in new[] { "MASTER1", "AGENCY1", "SUPER1", "ASSESSOR1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/fees/Micro")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/staff/fees/Micro",
                new { levels = new[] { new { certification = "Bronze", assessmentFee = 1m, coupon = 0m } } })).StatusCode);
        }
        Assert.Empty(Updates());
    }

    [Fact]
    public async Task Lists_rows_and_level_inputs()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/fees/Huge")).StatusCode);
        var body = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/micro");
        Assert.Equal("Micro", body.GetProperty("enterpriseType").GetString());
        Assert.Equal(4, body.GetProperty("rows").GetArrayLength());
        var bronze = body.GetProperty("levels")[0];
        Assert.Equal("Bronze", bronze.GetProperty("certification").GetString());
        Assert.Equal(1000m, bronze.GetProperty("coupon").GetDecimal());
        Assert.True(bronze.GetProperty("hasCouponRows").GetBoolean());
        Assert.False(body.GetProperty("levels")[1].GetProperty("hasCouponRows").GetBoolean());
    }

    [Fact]
    public async Task Derived_amounts_are_computed_on_the_server_and_only_changed_rows_saved()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro",
            new { levels = new[] { new { certification = "Bronze", assessmentFee = 10000m, coupon = 1800m, total = 1m, applicantContributionAfterSubsidy = 1m } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var updates = Updates();
        Assert.DoesNotContain(updates, u => FakeSql.Arg(u.Args, "Id") == "2"); // Silver not in the request
        var plain = updates.Single(u => FakeSql.Arg(u.Args, "Id") == "1").Args;
        Assert.Equal(1800m, Dec(plain, "Gst"));
        Assert.Equal(11800m, Dec(plain, "Total"));
        Assert.Equal(2000m, Dec(plain, "SubsidyPer"));               // 20 % of the fee (80 % subsidy)
        Assert.Equal(2360m, Dec(plain, "ApplicantContributionAfterSubsidy"));
        Assert.Equal(2320m, Dec(plain, "NetPaybleTds15"));
        Assert.Equal(2160m, Dec(plain, "NetPaybleTds75"));
        Assert.Null(FakeSql.Arg(plain, "Coupon"));

        var coupon = updates.Single(u => FakeSql.Arg(u.Args, "Id") == "3").Args;
        Assert.Equal(1800m, Dec(coupon, "Coupon"));
        Assert.Equal(10000m, Dec(coupon, "TotalAfterCoupon"));
        Assert.Equal(1525.42m, Dec(coupon, "GstAfterCoupon"));
        Assert.Equal(8474.58m, Dec(coupon, "AssessmentFeeAfterCoupon"));
        Assert.Equal(1694.92m, Dec(coupon, "SubsidyPer"));

        var full = updates.Single(u => FakeSql.Arg(u.Args, "Id") == "4").Args;
        Assert.Equal(0m, Dec(full, "ApplicantContributionAfterSubsidy")); // 100 % subsidy
    }

    [Theory]
    [InlineData(-1, 0, "cannot be negative")]
    [InlineData(10000.123, 0, "at most 2 decimals")]
    [InlineData(20000000, 0, "cannot be more than")]
    [InlineData(10000, 12000, "cannot be more than the total fee")]
    public async Task Invalid_amounts_are_refused(decimal fee, decimal coupon, string message)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "Bronze", assessmentFee = fee, coupon } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(message, await r.ProblemTitle());
        Assert.Empty(Updates());
    }

    [Fact]
    public async Task Unknown_levels_and_coupons_for_rejected_units_are_refused()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/fees/Micro",
            new { levels = new[] { new { certification = "Gold", assessmentFee = 1m, coupon = 0m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/fees/Micro",
            new { levels = new[] { new { certification = "Bronze", assessmentFee = 1m, coupon = 0m }, new { certification = "bronze", assessmentFee = 2m, coupon = 0m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/fees/Rejected",
            new { levels = new[] { new { certification = "Bronze", assessmentFee = 1m, coupon = 5m } } })).StatusCode);
        Assert.Empty(Updates());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Rejected",
            new { levels = new[] { new { certification = "Bronze", assessmentFee = 5000m } } })).StatusCode);
        var rejected = Updates().Single().Args;
        Assert.Equal(5000m, Dec(rejected, "SubsidyPer")); // rejected units pay the whole fee
        Assert.Equal(5900m, Dec(rejected, "ApplicantContributionAfterSubsidy"));
    }

    [Fact]
    public async Task Preview_computes_without_saving()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsJsonAsync("/api/staff/fees/Micro/preview", new { levels = new[] { new { certification = "Silver", assessmentFee = 30000m } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        var silver = body.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == 2);
        Assert.Equal(7080m, silver.GetProperty("applicantContributionAfterSubsidy").GetDecimal());
        Assert.Empty(Updates());
    }

    [Fact]
    public void A_row_without_subsidy_percentage_is_not_recalculated()
    {
        var row = FeeRow.From(Row(5, "Small", "Gold", 1m, null, 0m)) with { SubsidyPercentage = null };
        var (updated, error) = FeeCalculator.Recalculate(row, 100m, null, rejected: false);
        Assert.Null(updated);
        Assert.Contains("no valid subsidy percentage", error);
    }

    [Fact]
    public async Task The_share_and_the_amounts_of_a_row_are_saved_in_one_transaction()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Bronze", category = 0, baseShare = 75m })).StatusCode);

        // Rows 1, 3 and 4 change: each is one batch, the share update and the procedure inside one transaction.
        Assert.Equal(3, Updates().Count);
        Assert.Empty(_host.Sql.Calls.Where(c => c.Name == "SP_MASTER_UPDATE_ASSESSMENT_FEE" || c.Name.StartsWith("UPDATE AssessmentFee", StringComparison.Ordinal)));
        Assert.All(Updates(), u =>
        {
            Assert.StartsWith("SET XACT_ABORT ON; BEGIN TRANSACTION;", u.Name);
            Assert.True(u.Name.IndexOf("SET SubsidyPercentage", StringComparison.Ordinal) < u.Name.IndexOf("EXEC dbo.SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal));
            Assert.EndsWith("COMMIT;", u.Name);
            Assert.IsType<Dapper.DynamicParameters>(u.Args);
        });

        // A fee change that leaves the share alone sends the procedure only, still in its transaction.
        _host.Sql.Calls.Clear();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "Silver", assessmentFee = 30000m } } })).StatusCode);
        var silver = Assert.Single(Updates());
        Assert.Equal(AssessmentFeesController.SaveSql(shareChanged: false), silver.Name);
        Assert.DoesNotContain("SubsidyPercentage =", silver.Name);
        Assert.Equal(7080m, Dec(silver.Args, "ApplicantContributionAfterSubsidy"));
        Assert.Equal(6000m, Dec(silver.Args, "SubsidyAmount"));
    }

    [Fact]
    public void Net_payable_is_the_stored_contribution_less_the_stored_tds()
    {
        // 80 % subsidy on 10,000.15: share 2,000.03; contribution 2,360.0354 -> 2,360.04; TDS 40.0006 -> 40.00, 200.003 -> 200.00.
        // Rounding the full-precision difference gave 2,320.03 / 2,160.03: one paisa off the page's contribution less TDS.
        var row = FeeRow.From(Row(5, "Micro", "Bronze", 1m, null, 80m));
        var (updated, error) = FeeCalculator.Recalculate(row, 10000.15m, null, rejected: false);
        Assert.Null(error);
        Assert.Equal(2360.04m, updated!.ApplicantContributionAfterSubsidy);
        Assert.Equal((40.00m, 200.00m), (updated.Tds15, updated.Tds75));
        Assert.Equal((2320.04m, 2160.04m), (updated.NetPaybleTds15, updated.NetPaybleTds75));
        Assert.Equal(updated.ApplicantContributionAfterSubsidy - updated.Tds15, updated.NetPaybleTds15);
    }

    [Fact]
    public async Task Saving_without_changes_writes_nothing()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets([new Dictionary<string, object?>
        {
            ["Id"] = 1, ["EnterpriseTypee"] = "Micro", ["Certification"] = "Bronze", ["AssessmentFee"] = 10000m, ["Gst"] = 1800m, ["Total"] = 11800m,
            ["Coupon"] = null, ["SubsidyPer"] = 2000m, ["GstAfterSubsidy"] = 360m, ["ApplicantContributionAfterSubsidy"] = 2360m,
            ["Tds15"] = 40m, ["Tds75"] = 200m, ["NetPaybleTds15"] = 2320m, ["NetPaybleTds75"] = 2160m, ["SubsidyPercentage"] = 80m,
        }]);
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "Bronze", assessmentFee = 10000m } } });
        Assert.Equal("No changes to save.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Empty(Updates());
    }
    // ----- subsidy shares (V4) -----

    private List<(string Name, object? Args)> ShareUpdates() =>
        _host.Sql.Calls.Where(c => c.Name.Contains("UPDATE AssessmentFee SET SubsidyPercentage", StringComparison.Ordinal)).ToList();

    private static string Share(object? args) => decimal.Parse(FakeSql.Arg(args, "SubsidyPercentage")!, System.Globalization.CultureInfo.CurrentCulture).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_base_share_moves_every_category_and_keeps_their_additional_share()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Bronze", category = 0, baseShare = 75m });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // Rows 1 and 3 (general, with and without the joining reward) go to 75%; row 4 (category 1, +20%) to 95%; Silver is untouched.
        Assert.Equal(["1:75", "3:75", "4:95"], ShareUpdates().Select(u => $"{FakeSql.Arg(u.Args, "Id")}:{Share(u.Args)}"));
        var row1 = Updates().Single(u => FakeSql.Arg(u.Args, "Id") == "1");
        Assert.Equal(2500m, Dec(row1.Args, "SubsidyPer"));
        Assert.Equal(2950m, Dec(row1.Args, "ApplicantContributionAfterSubsidy"));
        // The joining reward row keeps its reward.
        Assert.Equal(1000m, Dec(Updates().Single(u => FakeSql.Arg(u.Args, "Id") == "3").Args, "Coupon"));
    }

    [Fact]
    public async Task An_additional_share_is_set_on_top_of_the_base_for_one_category_or_every_level()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Bronze", category = 1, additionalShare = 10m })).StatusCode);
        Assert.Equal(["4:90"], ShareUpdates().Select(u => $"{FakeSql.Arg(u.Args, "Id")}:{Share(u.Args)}"));

        // All levels: Silver has no category 1 row, so only Bronze changes; the base share would move Silver too.
        _host.Sql.Calls.Clear();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { category = 0, baseShare = 70m, allLevels = true })).StatusCode);
        Assert.Equal(["1:70", "2:70", "3:70", "4:90"], ShareUpdates().Select(u => $"{FakeSql.Arg(u.Args, "Id")}:{Share(u.Args)}").Order());
    }

    [Fact]
    public void Apply_to_Bronze_Silver_and_Gold_leaves_ZED_X_and_added_levels_alone()
    {
        static FeeRow R(int id, string level) => new(id, "Micro", level, 0, true, 80m, 10000m, 1800m, 11800m,
            null, null, null, null, null, null, null, null, null, null, null);
        var rows = new[] { R(1, "Bronze"), R(2, "Silver"), R(3, "Gold"), R(4, "ZEDX"), R(5, "TITANIUM") };
        var (result, error) = AssessmentFeesController.ApplySubsidy(rows,
            new AssessmentFeesController.SubsidyRequest(null, 0, 70m, null, AllLevels: true));
        Assert.Null(error);
        Assert.Equal([70m, 70m, 70m, 80m, 80m], result!.Select(r => r.SubsidyPercentage!.Value));
    }

    [Theory]
    [InlineData("""{"certification":"Bronze","category":9,"additionalShare":5}""", "category")]
    [InlineData("""{"certification":"Bronze","category":1}""", "additional share")]
    [InlineData("""{"certification":"Bronze","category":0,"baseShare":101}""", "between 0 and 100")]
    [InlineData("""{"certification":"Bronze","category":0,"baseShare":90}""", "would be 110%")]
    [InlineData("""{"certification":"Platinum","category":0,"baseShare":50}""", "certification level")]
    [InlineData("""{"certification":"Bronze","category":2,"additionalShare":5.555}""", "2 decimals")]
    public async Task Refuses_shares_that_cannot_be_charged(string body, string message)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsync("/api/staff/fees/Micro/subsidy", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(message, await r.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(ShareUpdates());
        Assert.Empty(Updates());
    }

    [Fact]
    public async Task Rejected_units_have_no_subsidy_to_edit_and_other_roles_cannot()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/fees/Rejected/subsidy", new { certification = "Bronze", category = 0, baseShare = 10m })).StatusCode);
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Bronze", category = 0, baseShare = 10m })).StatusCode);
        Assert.Empty(ShareUpdates());
    }

    [Fact]
    public async Task The_recertification_fee_is_a_full_fee_of_its_own()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var body = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/recertification");
        Assert.Equal("Recertification", body.GetProperty("enterpriseType").GetString());
        Assert.Equal("Silver", body.GetProperty("levels")[0].GetProperty("certification").GetString());

        var r = await admin.PutAsJsonAsync("/api/staff/fees/Recertification", new { levels = new[] { new { certification = "Silver", assessmentFee = 45000m } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var save = Assert.Single(Updates());
        Assert.Equal("10", FakeSql.Arg(save.Args, "Id"));
        Assert.Equal(53100m, Dec(save.Args, "ApplicantContributionAfterSubsidy"));   // no subsidy: 45000 + 18% GST

        Assert.Equal("Recertification fees have no subsidy.", await (await admin.PutAsJsonAsync("/api/staff/fees/Recertification/subsidy",
            new { certification = "Silver", category = 0, baseShare = 10m })).ProblemTitle());

        // Added like the Rejected fee: one row at the full fee; never given to another type, nor another type's fees to it.
        var add = await admin.PostAsJsonAsync("/api/staff/fees/Recertification/add", new { certification = "Gold", assessmentFee = 50000m, alsoTypes = new[] { "Micro" } });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var batch = Assert.Single(Inserts());
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(batch.Name, "INSERT INTO AssessmentFee").Count);
        Assert.Equal("Recertification", FakeSql.Arg(batch.Args, "EnterpriseTypee0"));
        Assert.Equal(59000m, Dec(batch.Args, "ApplicantContributionAfterSubsidy0"));
        var micro = await admin.PostAsJsonAsync("/api/staff/fees/Micro/add", new
        {
            certification = "Gold", assessmentFee = 10000m, reward = 0m, generalShare = 80m, alsoTypes = new[] { "Recertification" },
        });
        Assert.Equal("Fees added for Micro Gold.", (await micro.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }

    // ----- adding the fees of a level that has none -----

    private List<(string Name, object? Args)> Inserts() =>
        _host.Sql.Calls.Where(c => c.Name.Contains("INSERT INTO AssessmentFee", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task Fees_are_added_for_an_empty_level_per_category_with_and_without_the_reward_and_for_the_other_types()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsJsonAsync("/api/staff/fees/Micro/add", new
        {
            certification = "Gold", assessmentFee = 10000m, reward = 1000m, generalShare = 80m,
            additionalShares = new Dictionary<int, decimal> { [1] = 15m, [2] = 10m }, alsoTypes = new[] { "Small", "Medium", "Rejected" },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Fees added for Micro, Small, Medium Gold.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());

        // One transaction per type: the nine categories, each without and with the joining reward.
        var batches = Inserts();
        Assert.Equal(3, batches.Count);
        var micro = batches[0];
        Assert.Equal(18, System.Text.RegularExpressions.Regex.Matches(micro.Name, "INSERT INTO AssessmentFee").Count);
        Assert.StartsWith("SET XACT_ABORT ON; BEGIN TRANSACTION;", micro.Name);
        Assert.Equal("Micro", FakeSql.Arg(micro.Args, "EnterpriseTypee0"));
        Assert.Equal("Gold", FakeSql.Arg(micro.Args, "Certification0"));
        Assert.Equal("0", FakeSql.Arg(micro.Args, "SpecialCategory0"));
        Assert.Null(FakeSql.Arg(micro.Args, "Coupon0"));
        Assert.Equal(80m, Dec(micro.Args, "SubsidyPercentage0"));
        Assert.Equal(2000m, Dec(micro.Args, "SubsidyPer0"));
        Assert.Equal(2360m, Dec(micro.Args, "ApplicantContributionAfterSubsidy0"));
        Assert.Equal(1000m, Dec(micro.Args, "Coupon1"));
        Assert.Equal(10800m, Dec(micro.Args, "TotalAfterCoupon1"));
        Assert.Equal(95m, Dec(micro.Args, "SubsidyPercentage2"));  // SC: 80 + 15
        Assert.Equal(90m, Dec(micro.Args, "SubsidyPercentage4"));  // woman-owned: 80 + 10
        Assert.Equal("2", FakeSql.Arg(micro.Args, "SpecialCategory5"));
        Assert.Equal("8", FakeSql.Arg(micro.Args, "SpecialCategory17")); // North Eastern Region
        Assert.Equal(80m, Dec(micro.Args, "SubsidyPercentage16"));     // no additional share given
        Assert.Equal("Small", FakeSql.Arg(batches[1].Args, "EnterpriseTypee0"));
        Assert.Equal("Medium", FakeSql.Arg(batches[2].Args, "EnterpriseTypee0"));
    }

    [Fact]
    public async Task A_level_with_fees_is_not_added_again_and_other_types_with_fees_are_left_alone()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var again = await admin.PostAsJsonAsync("/api/staff/fees/Micro/add", new { certification = "Bronze", assessmentFee = 10000m, reward = 0m, generalShare = 80m });
        Assert.Equal("Micro Bronze already has fees: change them on this page instead.", await again.ProblemTitle());

        var small = await admin.PostAsJsonAsync("/api/staff/fees/Small/add", new { certification = "Bronze", assessmentFee = 10000m, reward = 0m, generalShare = 60m, alsoTypes = new[] { "Micro" } });
        Assert.Equal("Fees added for Small Bronze. Micro already had fees and were left as they were.",
            (await small.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Single(Inserts());
    }

    [Fact]
    public async Task A_cleared_additional_share_box_is_no_additional_share()
    {
        // 2026-12-13 (Admin audit follow-up): "0 if none" — a cleared box comes as null and was refused with "category 4".
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsync("/api/staff/fees/Micro/add", new StringContent(
            "{\"certification\":\"Gold\",\"assessmentFee\":10000,\"generalShare\":80,\"additionalShares\":{\"4\":null,\"5\":10}}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var batch = Assert.Single(Inserts());
        var n = System.Text.RegularExpressions.Regex.Matches(batch.Name, "INSERT INTO AssessmentFee").Count;
        var shares = Enumerable.Range(0, n).Select(i => (Cat: FakeSql.Arg(batch.Args, $"SpecialCategory{i}"), Share: Dec(batch.Args, $"SubsidyPercentage{i}"))).ToList();
        Assert.Contains(shares, s => s.Cat == "4");
        Assert.All(shares.Where(s => s.Cat == "4"), s => Assert.Equal(80m, s.Share));
        Assert.All(shares.Where(s => s.Cat == "5"), s => Assert.Equal(90m, s.Share));
    }

    [Fact]
    public async Task Rejected_units_get_one_row_at_the_full_fee()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsJsonAsync("/api/staff/fees/Rejected/add", new { certification = "ZEDX", assessmentFee = 50000m });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var batch = Assert.Single(Inserts());
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(batch.Name, "INSERT INTO AssessmentFee").Count);
        Assert.Equal(0m, Dec(batch.Args, "SubsidyPercentage0"));
        Assert.Equal(59000m, Dec(batch.Args, "ApplicantContributionAfterSubsidy0"));
    }

    [Theory]
    // 2026-12-13 (Admin audit follow-up): the category by its name.
    [InlineData("{\"certification\":\"Gold\",\"assessmentFee\":10000,\"generalShare\":95,\"additionalShares\":{\"1\":10}}", "The subsidy of SC-owned would be 105%: it must be at most 100%.")]
    [InlineData("{\"certification\":\"Gold\",\"assessmentFee\":10000,\"generalShare\":80,\"additionalShares\":{\"4\":10.555}}", "The additional share of Aspirational district can have at most 2 decimals.")]
    [InlineData("{\"certification\":\"Gold\",\"assessmentFee\":1000,\"reward\":2000,\"generalShare\":80}", "The joining reward cannot be more than the fee with GST.")]
    [InlineData("{\"certification\":\"Platinum\",\"assessmentFee\":1000,\"generalShare\":80}", "Please select a valid certification level.")]
    [InlineData("{\"certification\":\"Gold\",\"generalShare\":80}", "Please enter the fee.")]
    public async Task Fees_that_cannot_be_charged_are_refused(string body, string message)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsync("/api/staff/fees/Micro/add", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(message, await r.ProblemTitle());
        Assert.Empty(Inserts());
    }

    // ---- fee sets by date of effect (migration 0112) -------------------------------------------

    private static readonly DateTime Today = DateTime.Today;
    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Three sets: the initial one ended 10 days ago, one in force since then, one starting in 20 days.</summary>
    private void ThreeSets()
    {
        _host.Sql.Queries[FeeSets.SetsSql] = _ => new object[]
        {
            new { EffectiveFrom = (DateTime?)null, EffectiveTo = (DateTime?)Today.AddDays(-11), Rows = 4 },
            new { EffectiveFrom = (DateTime?)Today.AddDays(-10), EffectiveTo = (DateTime?)Today.AddDays(19), Rows = 4 },
            new { EffectiveFrom = (DateTime?)Today.AddDays(20), EffectiveTo = (DateTime?)null, Rows = 4 },
        };
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ =>
        {
            Dictionary<string, object?> R(int id, decimal fee, DateTime? from, DateTime? to)
            {
                var r = Row(id, "Micro", "Bronze", fee, null, 80m);
                r["EffectiveFrom"] = from;
                r["EffectiveTo"] = to;
                return r;
            }
            return FakeSql.Sets([R(1, 8000m, null, Today.AddDays(-11)), R(11, 10000m, Today.AddDays(-10), Today.AddDays(19)), R(21, 12000m, Today.AddDays(20), null)]);
        };
        _host.Sql.Queries[FeeSets.ColumnsSql] = _ => new object[] { "EnterpriseTypee", "Certification", "AssessmentFee" };
    }

    [Fact]
    public async Task Lists_the_fee_sets_and_shows_the_one_in_force_unless_another_is_chosen()
    {
        ThreeSets();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var sets = (await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/sets")).GetProperty("sets");
        Assert.Equal(["initial:past", $"{Day(Today.AddDays(-10))}:current", $"{Day(Today.AddDays(20))}:future"],
            sets.EnumerateArray().Select(s => s.GetProperty("key").GetString() + ":" + s.GetProperty("status").GetString()));

        var current = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro");
        Assert.Equal(11, current.GetProperty("rows")[0].GetProperty("id").GetInt32());
        Assert.Equal("current", current.GetProperty("set").GetProperty("status").GetString());
        var past = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro?set=initial");
        Assert.Equal(1, Assert.Single(past.GetProperty("rows").EnumerateArray()).GetProperty("id").GetInt32());
        var future = await admin.GetFromJsonAsync<JsonElement>($"/api/staff/fees/Micro?set={Day(Today.AddDays(20))}");
        Assert.Equal(12000m, Assert.Single(future.GetProperty("rows").EnumerateArray()).GetProperty("assessmentFee").GetDecimal());
        Assert.Equal("This fee set does not exist. Please choose the date of effect again.", await (await admin.GetAsync("/api/staff/fees/Micro?set=2001-01-01")).ProblemTitle());
    }

    [Fact]
    public async Task An_ended_fee_set_cannot_be_changed_and_a_future_one_changes_only_its_rows()
    {
        ThreeSets();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var levels = new { levels = new[] { new { certification = "Bronze", assessmentFee = 15000m, coupon = (decimal?)null } } };
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro?set=initial", levels);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith($"The fee set that ended on {Today.AddDays(-11):dd-MM-yyyy} can no longer be changed.", await r.ProblemTitle());
        Assert.Empty(Updates());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/staff/fees/Micro?set={Day(Today.AddDays(20))}", levels)).StatusCode);
        Assert.Equal("21", FakeSql.Arg(Assert.Single(Updates()).Args, "Id"));
    }

    [Fact]
    public async Task A_new_fee_set_copies_the_fees_in_force_on_its_date()
    {
        ThreeSets();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("The date of effect cannot be in the past.", await (await admin.PostAsJsonAsync("/api/staff/fees/sets", new { from = Day(Today.AddDays(-1)) })).ProblemTitle());
        Assert.Equal($"A fee set already starts on {Today.AddDays(20):dd-MM-yyyy}.", await (await admin.PostAsJsonAsync("/api/staff/fees/sets", new { from = Day(Today.AddDays(20)) })).ProblemTitle());
        Assert.Equal("Please enter the date of effect.", await (await admin.PostAsJsonAsync("/api/staff/fees/sets", new { from = "" })).ProblemTitle());

        var r = await admin.PostAsJsonAsync("/api/staff/fees/sets", new { from = Day(Today.AddDays(5)) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var copy = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO dbo.AssessmentFee", StringComparison.Ordinal));
        Assert.Equal(FeeSets.CopySql(["EnterpriseTypee", "Certification", "AssessmentFee"]), copy.Name);
        Assert.Contains("[EnterpriseTypee], [Certification], [AssessmentFee], EffectiveFrom, EffectiveTo", copy.Name);
        Assert.Equal(Today.AddDays(5), (DateTime)copy.Args!.GetType().GetProperty("From")!.GetValue(copy.Args)!);
        Assert.Equal(Today.AddDays(20), (DateTime?)copy.Args.GetType().GetProperty("Next")!.GetValue(copy.Args));
        Assert.Throws<InvalidOperationException>(() => FeeSets.CopySql(["Fee]; DROP TABLE x;--"]));
    }

    [Fact]
    public async Task Only_a_fee_set_that_has_not_started_can_be_deleted()
    {
        ThreeSets();
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Only a fee set that has not started yet can be deleted.", await (await admin.DeleteAsync($"/api/staff/fees/sets/{Day(Today.AddDays(-10))}")).ProblemTitle());
        Assert.Equal("This fee set does not exist.", await (await admin.DeleteAsync("/api/staff/fees/sets/initial")).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeeSets.DeleteSql);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/staff/fees/sets/{Day(Today.AddDays(20))}")).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == FeeSets.DeleteSql);
    }

    /// <summary>Migration 0125: a fee per surveillance round is the Surveillance portal's (its AssessmentFee.SurveillanceNo).</summary>
    [Fact]
    public async Task Surveillance_rounds_are_not_served_on_main()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var fees = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro");
        Assert.Equal(JsonValueKind.Null, fees.GetProperty("rounds").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/fees/Micro?round=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/staff/fees/Micro/rounds", new { certification = "Bronze", round = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/staff/fees/Micro/rounds/1/Bronze")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/staff/fees/Micro?round=1",
            new { levels = new[] { new { certification = "Bronze", assessmentFee = 1m, coupon = 0m } } })).StatusCode);
        Assert.Empty(Updates());
    }

    [Fact]
    public void Fee_set_status_follows_today()
    {
        var today = new DateOnly(2026, 11, 23);
        var sets = FeeSets.Build([new FeeSets.SetRow { EffectiveFrom = null, EffectiveTo = new DateTime(2026, 11, 22), Rows = 2 },
            new FeeSets.SetRow { EffectiveFrom = new DateTime(2026, 11, 23), Rows = 2 }], today);
        Assert.Equal(["past", "current"], sets.Select(s => s.Status));
        Assert.Equal("2026-11-23", FeeSets.Pick(sets, null)!.Key);
        Assert.Equal("initial", FeeSets.On(sets, new DateOnly(2026, 1, 1))!.Key);
        Assert.Equal("initial", Assert.Single(FeeSets.Build([], today)).Key);
    }

    // ----- the joining reward switch (2026-12-03) -----

    [Fact]
    public async Task Only_the_admin_reads_or_changes_the_joining_reward_switch()
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/staff/fees/joining-reward")).StatusCode);
        foreach (var user in new[] { "MASTER1", "AGENCY1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/fees/joining-reward")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/staff/fees/joining-reward", new { enabled = false })).StatusCode);
        }
        // 2026-12-13: the sign-in stores the Dashboards panel's start once (DashboardTypeAccess), not a switch write.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal)
            && FakeSql.Arg(c.Args, "SettingKey") != Zed.Portal.Features.Staff.Users.DashboardTypeAccess.Setting);
    }

    [Fact]
    public async Task The_admin_switches_the_joining_reward_off_and_on_and_sees_who_did_it()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        // No row: on.
        var json = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/joining-reward");
        Assert.True(json.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("updatedBy").ValueKind);

        var off = await admin.PutAsJsonAsync("/api/staff/fees/joining-reward", new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.StartsWith("The joining reward is off", (await off.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));
        Assert.Equal(Zed.Core.Payments.JoiningRewardSwitch.EnabledKey, FakeSql.Arg(saved.Args, "SettingKey"));
        Assert.Equal("0", FakeSql.Arg(saved.Args, "SettingValue"));
        Assert.Equal("ADMIN1", FakeSql.Arg(saved.Args, "UpdatedBy"));

        _host.Sql.Queries[JoiningRewardSwitchController.ReadSql] = _ => [new { SettingKey = Zed.Core.Payments.JoiningRewardSwitch.EnabledKey, SettingValue = "0", UpdatedBy = "ADMIN1", UpdatedOn = new DateTime(2026, 12, 3, 9, 30, 0) }];
        json = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/joining-reward");
        Assert.False(json.GetProperty("enabled").GetBoolean());
        Assert.Equal("ADMIN1", json.GetProperty("updatedBy").GetString());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/joining-reward", new { enabled = true })).StatusCode);
        Assert.Equal("1", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal)).Args, "SettingValue"));
        Assert.Equal("off", json.GetProperty("status").GetString());
        // The fee master's own routes are not taken for an enterprise type.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_GET_ASSESSMENT_FEE" && FakeSql.Arg(c.Args, "MsmeType") == "joining-reward");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData(" 0 ", false)]
    [InlineData("false", true)]
    public void Only_a_stored_0_switches_the_joining_reward_off(string? stored, bool on) =>
        Assert.Equal(on, Zed.Core.Payments.JoiningRewardSwitch.IsOn(stored));
}
