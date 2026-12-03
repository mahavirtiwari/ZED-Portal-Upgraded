using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Surveillance.Api.Tests;

/// <summary>
/// 2026-12-03 (migration 0125): Admin → Master → Payments, Surveillance portal: a fee per surveillance round. The rows for
/// every round (SurveillanceNo NULL) stay as they are; a round of a level gets rows of its own with Set Separate Fee.
/// </summary>
public sealed class SurveillanceFeeRoundsTests : IDisposable
{
    private readonly TestHost _host = new();

    private static Dictionary<string, object?> Row(int id, string level, decimal fee, decimal? coupon, decimal pct, int special = 0, int? round = null) => new()
    {
        ["Id"] = id, ["EnterpriseTypee"] = "Micro", ["Certification"] = level, ["AssessmentFee"] = fee, ["Gst"] = fee * 0.18m, ["Total"] = fee * 1.18m,
        ["Coupon"] = coupon, ["SubsidyPer"] = fee * (100 - pct) / 100, ["ApplicantContributionAfterSubsidy"] = fee * (100 - pct) / 100 * 1.18m,
        ["IsActive"] = true, ["SpecialCategory"] = special, ["SubsidyPercentage"] = pct, ["SurveillanceNo"] = round,
    };

    private readonly List<Dictionary<string, object?>> _rows =
    [
        Row(1, "Silver", 20000m, null, 80m),
        Row(2, "Silver", 20000m, 1000m, 80m),
        Row(3, "Silver", 20000m, null, 90m, 1),
        Row(4, "Gold", 25000m, null, 80m),
        Row(11, "Silver", 30000m, null, 80m, round: 2),
        Row(12, "Silver", 30000m, 1000m, 80m, round: 2),
        Row(13, "Silver", 30000m, null, 90m, 1, round: 2),
    ];

    public SurveillanceFeeRoundsTests()
    {
        SurveillanceLogin.Setup(_host);
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = args => FakeSql.Arg(args, "MsmeType") == "Micro" ? FakeSql.Sets(_rows) : FakeSql.Sets([]);
        _host.Sql.Queries[FeeSets.ColumnsSql] = _ => new object[] { "EnterpriseTypee", "Certification", "AssessmentFee", "SurveillanceNo" };
    }

    public void Dispose() => _host.Dispose();

    private List<(string Name, object? Args)> Saves() =>
        _host.Sql.Calls.Where(c => c.Name.Contains("SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task The_page_shows_the_fees_for_every_round_or_a_rounds_own_fees_with_every_levels_fee_per_round()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        var every = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro");
        Assert.Equal([1, 2, 3, 4], every.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()));
        Assert.Equal(JsonValueKind.Null, every.GetProperty("round").ValueKind);
        var rounds = every.GetProperty("rounds");
        // The built-in levels have two surveillance rounds each.
        Assert.Equal([1, 2], rounds.GetProperty("offered").EnumerateArray().Select(r => r.GetInt32()));
        Assert.Contains(rounds.GetProperty("levels").EnumerateArray(), l => l.GetProperty("certification").GetString() == "Silver" && l.GetProperty("count").GetInt32() == 2);
        Assert.Equal(["0:Silver:20000", "0:Gold:25000", "2:Silver:30000"],
            rounds.GetProperty("fees").EnumerateArray().Select(f => $"{f.GetProperty("round").GetInt32()}:{f.GetProperty("certification").GetString()}:{f.GetProperty("assessmentFee").GetDecimal():0}"));

        var second = await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro?round=2");
        Assert.Equal(2, second.GetProperty("round").GetInt32());
        Assert.Equal([11, 12, 13], second.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()));
        Assert.Equal(2, second.GetProperty("rows")[0].GetProperty("surveillanceNo").GetInt32());
        Assert.Equal(30000m, Assert.Single(second.GetProperty("levels").EnumerateArray()).GetProperty("assessmentFee").GetDecimal());
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro?round=1")).GetProperty("rows").EnumerateArray());
        Assert.Equal("Please choose a valid surveillance round.", await (await admin.GetAsync("/api/staff/fees/Micro?round=0")).ProblemTitle());
    }

    [Fact]
    public async Task Saving_a_rounds_fee_changes_only_that_rounds_rows()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        var levels = new { levels = new[] { new { certification = "Silver", assessmentFee = 35000m, coupon = (decimal?)1000m } } };
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro?round=2", levels)).StatusCode);
        Assert.Equal(["11", "12", "13"], Saves().Select(s => FakeSql.Arg(s.Args, "Id")));

        _host.Sql.Calls.Clear();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/fees/Micro", levels)).StatusCode);
        Assert.Equal(["1", "2", "3"], Saves().Select(s => FakeSql.Arg(s.Args, "Id")));

        var none = await admin.PutAsJsonAsync("/api/staff/fees/Micro?round=1", levels);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Set_separate_fee_copies_the_levels_rows_for_every_round_with_the_rounds_number()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PostAsJsonAsync("/api/staff/fees/Micro/rounds", new { certification = "silver", round = 1 });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("The 1st surveillance of Micro Silver now has a fee of its own, the same as the fee for every round. Change it below.",
            (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var copy = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO dbo.AssessmentFee", StringComparison.Ordinal));
        // The column list from the table, without SurveillanceNo (set to the round); only Silver's rows for every round.
        Assert.Equal(FeeSets.RoundCopySql(["EnterpriseTypee", "Certification", "AssessmentFee"], [1, 2, 3]), copy.Name);
        Assert.Contains("SurveillanceNo IS NULL AND Id IN (1, 2, 3)", copy.Name);
        Assert.Equal("1", FakeSql.Arg(copy.Args, "Round"));

        Assert.Equal("Micro Silver already has a fee of its own for the 2nd surveillance: change it on this page.",
            await (await admin.PostAsJsonAsync("/api/staff/fees/Micro/rounds", new { certification = "Silver", round = 2 })).ProblemTitle());
        Assert.Equal("Silver has 2 surveillance rounds.",
            await (await admin.PostAsJsonAsync("/api/staff/fees/Micro/rounds", new { certification = "Silver", round = 3 })).ProblemTitle());
        Assert.Equal("Micro Bronze has no fees yet. Please add the fees for every round first.",
            await (await admin.PostAsJsonAsync("/api/staff/fees/Micro/rounds", new { certification = "Bronze", round = 1 })).ProblemTitle());
        Assert.Equal("Please add the fees for every round first. A surveillance round then gets a fee of its own with Set Separate Fee.",
            await (await admin.PostAsJsonAsync("/api/staff/fees/Micro/add?round=1", new { certification = "Bronze", assessmentFee = 1000m, generalShare = 80m })).ProblemTitle());
        Assert.Single(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_round_goes_back_to_the_fee_for_every_round_unless_a_unit_paid_its_own_fee()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("The 1st surveillance of Micro Silver has no fee of its own.", await (await admin.DeleteAsync("/api/staff/fees/Micro/rounds/1/Silver")).ProblemTitle());

        _host.Sql.Queries[AssessmentFeesController.RoundPaidSql([11, 12, 13])] = _ => new object[] { 1 };
        Assert.Equal("Units have already paid the 2nd surveillance fee of Micro Silver, so it is kept. Change its amount instead.",
            await (await admin.DeleteAsync("/api/staff/fees/Micro/rounds/2/Silver")).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("DELETE", StringComparison.Ordinal));

        _host.Sql.Queries.TryRemove(AssessmentFeesController.RoundPaidSql([11, 12, 13]), out _);
        var r = await admin.DeleteAsync("/api/staff/fees/Micro/rounds/2/Silver");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var delete = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Equal("DELETE FROM dbo.AssessmentFee WHERE SurveillanceNo = @Round AND Id IN (11, 12, 13);", delete.Name);
        Assert.Equal("2", FakeSql.Arg(delete.Args, "Round"));
    }

    [Fact]
    public async Task A_subsidy_share_applies_to_every_round()
    {
        var admin = await SurveillanceLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Silver", category = 1, additionalShare = 15m, allLevels = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // SC rows of Silver: the one for every round and the 2nd surveillance's, each against its own General row (80 + 15).
        var shares = _host.Sql.Calls.Where(c => c.Name.Contains("SET SubsidyPercentage", StringComparison.Ordinal)).ToList();
        Assert.Equal(["3", "13"], shares.Select(s => FakeSql.Arg(s.Args, "Id")));
        Assert.All(shares, s => Assert.Equal("95", decimal.Parse(FakeSql.Arg(s.Args, "SubsidyPercentage")!, System.Globalization.CultureInfo.CurrentCulture).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Round_names_and_the_rounds_offered()
    {
        Assert.Equal(["1st surveillance", "2nd surveillance", "3rd surveillance", "4th surveillance", "11th surveillance", "22nd surveillance"],
            new[] { 1, 2, 3, 4, 11, 22 }.Select(AssessmentFeesController.RoundName));
        Assert.Equal([1, 2, 3], AssessmentFeesController.OfferedRounds([new("Silver", 2), new("ZEDX", 3)], []));
        // A fee of a higher round than any level has now is still shown.
        Assert.Equal([1, 2, 3, 4], AssessmentFeesController.OfferedRounds([new("Silver", 2)],
            [new FeeRow(1, "Micro", "Silver", 0, true, 80m, 1m, null, null, null, null, null, null, null, null, null, null, null, null, null, SurveillanceNo: 4)]));
        Assert.Equal([1], AssessmentFeesController.OfferedRounds([], []));
    }
}
