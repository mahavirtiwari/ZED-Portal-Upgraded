using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-24 (migrations 0282 and 0283): the Admin's state subsidies on the real payment procedures (ZED_TEST_SQL, a migrated local
/// ZEDCS_V2_LIVE with its ZED_CONSULTANT; rolled back). Fee 40,000 + GST = 47,200, central subsidy 80%: 9,440 is left.
/// 2026-12-25 (migration 0286, the user): the state's percent is of the full fee, on top of the central subsidy, at most what is left.
/// </summary>
[Collection("NC procedures")]
public sealed class StateSubsidyDbTests : IAsyncLifetime
{
    private const string Andhra = "28", Karnataka = "29", AndhraUnit = "ZEDSTATE028", KarnatakaUnit = "ZEDSTATE029";
    private static readonly string[] Levels = ["Bronze", "Silver", "Gold", "ZEDX"];

    private SqlConnection? _conn;
    private SqlTransaction? _tx;
    private string _prefix = "";

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        _prefix = new SqlConnectionStringBuilder(cs).InitialCatalog.Replace("ZEDCS_V2_LIVE", "", StringComparison.Ordinal);
        _conn = new SqlConnection(cs);
        await _conn.OpenAsync();
        _tx = _conn.BeginTransaction();
        try
        {
            await SeedAsync();
        }
        catch
        {
            await DisposeAsync(); // xunit does not, and the next test would wait for the locks
            throw;
        }
    }

    private async Task SeedAsync()
    {
        foreach (var db in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT" })
        {
            await Run($"DELETE FROM {db}.dbo.StateAssessmentFee WHERE StateSubsidyOn IS NOT NULL; DELETE FROM {db}.dbo.AssessmentFee WHERE EnterpriseTypee = 'Micro';");
            foreach (var (state, zed) in new[] { (Andhra, AndhraUnit), (Karnataka, KarnatakaUnit) })
                await Run($"INSERT {db}.dbo.Districts (StateCode, StateName, DistrictCode, DistrictName, IsActive) VALUES (@state, 'TEST STATE', '9990' + @state, 'TEST', 1);", new { state });
        }
        await AddUnit(AndhraUnit, Andhra);
        await AddUnit(KarnatakaUnit, Karnataka);
        const string columns = "EnterpriseTypee, Certification, AssessmentFee, Gst, Total, SubsidyPer, SubsidyAmount, GstAfterSubsidy, ApplicantContributionAfterSubsidy, " +
            "Tds15, Tds75, NetPaybleTds15, NetPaybleTds75, IsActive, SpecialCategory, SubsidyPercentage";
        const string values = "'Micro', L.C, 40000, 7200, 47200, 8000, 8000, 1440, 9440, 160, 800, 9280, 8640, 1, 0, 80";
        await Run($"INSERT ZEDCS_V2_LIVE.dbo.AssessmentFee ({columns}) SELECT {values} FROM (VALUES ('Bronze'), ('Silver'), ('Gold'), ('ZEDX')) L (C);");
        await Run($"INSERT ZED_CONSULTANT.dbo.AssessmentFee ({columns}, MileStone) SELECT {values}, M.N FROM (VALUES ('Silver'), ('Gold'), ('ZEDX')) L (C) CROSS JOIN (VALUES (1), (2), (3)) M (N);");
    }

    public async Task DisposeAsync()
    {
        if (_tx is not null) await _tx.DisposeAsync();
        if (_conn is not null) await _conn.DisposeAsync();
    }

    [Fact]
    public async Task Certification_each_level_of_each_state_is_switched_on_its_own()
    {
        if (_conn is null) return;
        foreach (var on in Levels)
        {
            await Set(Andhra, StateSubsidyController.Certification, on, true, 100);
            foreach (var level in Levels)
                Assert.Equal(level == on ? (0m, 9440m, "(20%)") : (9440m, 0m, ""), Amounts(await Fee(AndhraUnit, level)));
            Assert.Equal((9440m, 0m, ""), Amounts(await Fee(KarnatakaUnit, on)));
            await Set(Andhra, StateSubsidyController.Certification, on, false, 100);
            Assert.Equal((9440m, 0m, ""), Amounts(await Fee(AndhraUnit, on)));
        }
        // Another state, with a part of the rest.
        await Set(Karnataka, StateSubsidyController.Certification, "Bronze", true, 10);
        var fee = await Fee(KarnatakaUnit, "Bronze");
        Assert.Equal((4720m, 4720m, "(10%)"), Amounts(fee));
        Assert.Equal((4000m, 720m, 80m, 4640m), ((decimal)fee["SubsidyAmount"]!, (decimal)fee["GstAfterSubsidy"]!, (decimal)fee["Tds15"]!, (decimal)fee["NetPaybleTds15"]!));
        Assert.Equal((9440m, 0m, ""), Amounts(await Fee(AndhraUnit, "Bronze")));

        // The central subsidy changes: the state's 10% of the fee is added to the new one.
        await Run("UPDATE ZEDCS_V2_LIVE.dbo.AssessmentFee SET ApplicantContributionAfterSubsidy = 23600, SubsidyPercentage = 50 WHERE EnterpriseTypee = 'Micro' AND Certification = 'Bronze';");
        Assert.Equal((18880m, 4720m, "(10%)"), Amounts(await Fee(KarnatakaUnit, "Bronze")));
    }

    [Fact]
    public async Task Certification_nothing_to_pay_and_a_part_paid_through_the_gateway_record_the_states_share()
    {
        if (_conn is null) return;
        await Set(Andhra, StateSubsidyController.Certification, "Gold", true, 100);
        await Set(Karnataka, StateSubsidyController.Certification, "Gold", true, 10);

        var row = await Fee(AndhraUnit, "Gold");
        await Proc("SP_MSME_ZERO_PAYMENT_DETAILS", Pay(AndhraUnit, "Gold", row));
        Assert.Equal((0m, 9440m, 20m), await Paid("ZEDCS_V2_LIVE", AndhraUnit, "Gold"));

        row = await Fee(KarnatakaUnit, "Gold");
        var order = Pay(KarnatakaUnit, "Gold", row);
        order.Add("TransactionId", "TXSTATE1");
        var basic = (await Proc("SP_MSME_PAYMENT_BASIC_DETAILS", order))[^1][0];
        Assert.Equal("4720.00", basic["AmountToBePaid"]?.ToString());
        // Switched off between the order and the answer of the bank: the order stands.
        await Set(Karnataka, StateSubsidyController.Certification, "Gold", false, 10);
        await Proc("SP_MSME_PAYMENT_GATEWAY_DETAILS", new DynamicParameters(new { ZedId = KarnatakaUnit, TransactionId = "TXSTATE1", PaymentStatus = "success", PaymentResponse = "ok", AmountPaid = "4720.00", Certification = "Gold" }));
        Assert.Equal((4720m, 4720m, 10m), await Paid("ZEDCS_V2_LIVE", KarnatakaUnit, "Gold"));
    }

    [Fact]
    public async Task Handholding_each_level_is_switched_on_its_own_and_a_started_unit_keeps_it()
    {
        if (_conn is null) return;
        foreach (var on in Levels[1..])
        {
            await Set(Andhra, StateSubsidyController.Handholding, on, true, 100);
            foreach (var level in Levels[1..])
                Assert.Equal(level == on ? (0m, 9440m, "(20%)") : (9440m, 0m, ""), Amounts(await Milestone(AndhraUnit, level, 1)));
            Assert.Equal((9440m, 0m, ""), Amounts(await Milestone(KarnatakaUnit, on, 1)));
            await Set(Andhra, StateSubsidyController.Handholding, on, false, 100);
        }

        await Set(Andhra, StateSubsidyController.Handholding, "ZEDX", true, 100);
        await Proc("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS", Pay(AndhraUnit, "ZEDX", await Milestone(AndhraUnit, "ZEDX", 1)));
        Assert.Equal((0m, 9440m, 20m), await Paid("ZED_CONSULTANT", AndhraUnit, "ZEDX"));
        // One handholding level per unit is paid by the state, as before.
        await Set(Andhra, StateSubsidyController.Handholding, "Gold", true, 100);
        Assert.Equal((9440m, 0m, ""), Amounts(await Milestone(AndhraUnit, "Gold", 1)));
        // Off: the started unit keeps it, a new unit does not get it.
        await Set(Andhra, StateSubsidyController.Handholding, "ZEDX", false, 100);
        var second = await Milestone(AndhraUnit, "ZEDX", 2);
        Assert.Equal((0m, 9440m, "(20%)"), Amounts(second));
        await AddUnit("ZEDSTATE128", Andhra);
        Assert.Equal((9440m, 0m, ""), Amounts(await Milestone("ZEDSTATE128", "ZEDX", 1)));
        await Proc("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS", Pay(AndhraUnit, "ZEDX", second));
        Assert.Equal((0m, 9440m, 20m), await Paid("ZED_CONSULTANT", AndhraUnit, "ZEDX"));
        Assert.Equal(2, await One<int>("SELECT COUNT(*) FROM ZED_CONSULTANT.dbo.MsmePaymentInfo WHERE ZedId = @z", new { z = AndhraUnit }));
    }

    [Fact]
    public async Task Handholding_a_part_paid_through_the_gateway_records_the_states_share_and_starts_the_subsidy()
    {
        if (_conn is null) return;
        await Set(Karnataka, StateSubsidyController.Handholding, "Silver", true, 10);
        var row = await Milestone(KarnatakaUnit, "Silver", 1);
        Assert.Equal((4720m, 4720m, "(10%)"), Amounts(row));
        var order = Pay(KarnatakaUnit, "Silver", row);
        order.Add("TransactionId", "TXSTATE2");
        Assert.Equal("4720.00", (await Proc("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS", order))[^1][0]["AmountToBePaid"]?.ToString());
        await Proc("SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS", new DynamicParameters(new { ZedId = KarnatakaUnit, TransactionId = "TXSTATE2", PaymentStatus = "Success", PaymentResponse = "ok", AmountPaid = "4720.00", Certification = "Silver" }));
        Assert.Equal((4720m, 4720m, 10m), await Paid("ZED_CONSULTANT", KarnatakaUnit, "Silver"));
        Assert.Equal(1, await One<int>("SELECT COUNT(*) FROM ZED_CONSULTANT.dbo.StateHandholdingPaymentDates WHERE ZedId = @z AND MileStoneNum = 1", new { z = KarnatakaUnit }));
        await Set(Karnataka, StateSubsidyController.Handholding, "Silver", false, 10);
        Assert.Equal((4720m, 4720m, "(10%)"), Amounts(await Milestone(KarnatakaUnit, "Silver", 2)));
    }

    [Fact]
    public async Task A_unit_that_paid_its_first_milestone_itself_does_not_get_the_state_subsidy_later()
    {
        if (_conn is null) return;
        var row = await Milestone(AndhraUnit, "Silver", 1);
        var order = Pay(AndhraUnit, "Silver", row);
        order.Add("TransactionId", "TXSTATE3");
        await Proc("SP_CONSULTANCY_MSME_PAYMENT_BASIC_DETAILS", order);
        await Proc("SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS", new DynamicParameters(new { ZedId = AndhraUnit, TransactionId = "TXSTATE3", PaymentStatus = "Success", PaymentResponse = "ok", AmountPaid = "9440.00", Certification = "Silver" }));
        Assert.Equal((9440m, 0m, 0m), await Paid("ZED_CONSULTANT", AndhraUnit, "Silver"));
        await Set(Andhra, StateSubsidyController.Handholding, "Silver", true, 100);
        Assert.Equal((9440m, 0m, ""), Amounts(await Milestone(AndhraUnit, "Silver", 2)));
    }

    /// <summary>
    /// 2026-12-25 (the user: "Please check all combinations"): every enterprise type, subsidy category, level, reward and milestone with
    /// production's percentages. Central 80/60/50 (general), 90/70/60 (aspirational, LWE), 100 (the other categories); state 20/40/50.
    /// </summary>
    [Fact]
    public async Task The_state_pays_exactly_what_the_central_subsidy_leaves_in_every_combination()
    {
        if (_conn is null) return;
        var types = new (string Type, decimal General, decimal State)[] { ("Micro", 80, 20), ("Small", 60, 40), ("Medium", 50, 50) };
        foreach (var db in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT" })
        {
            var handholding = db == "ZED_CONSULTANT";
            await Run($"DELETE FROM {db}.dbo.AssessmentFee WHERE EnterpriseTypee IN ('Micro', 'Small', 'Medium');");
            foreach (var level in Levels.Where(l => !handholding || l != "Bronze"))
            {
                await SetAll(Andhra, handholding ? StateSubsidyController.Handholding : StateSubsidyController.Certification, level, 20, 40, 50);
                foreach (var (type, general, _) in types)
                    for (var category = 0; category <= 8; category++)
                        foreach (var coupon in handholding ? [null] : new decimal?[] { null, 10000 })
                            for (var milestone = 1; milestone <= (handholding ? 3 : 1); milestone++)
                            {
                                var central = category == 0 ? general : category is 4 or 5 ? general + 10 : 100;
                                await AddFee(db, type, level, category, central, 42372.88m, coupon, handholding ? milestone : null);
                            }
            }
            var rows = (await _conn.QueryAsync<Combination>(
                Map($"SELECT V.EnterpriseTypee AS Type, V.SpecialCategory AS Category, V.SubsidyPercentage AS Central, V.StateSubsidyPercentage AS State, V.ApplicantContributionAfterSubsidy AS Due, V.StateContributionAfterSubsidy AS StatePays, " +
                    $"F.ApplicantContributionAfterSubsidy AS Remaining, V.Tds75 AS Tds, V.NetPaybleTds75 AS Net FROM {db}.dbo.V4_STATE_FEE_ROWS V JOIN {db}.dbo.AssessmentFee F ON F.Id = V.Id % 100000 " +
                    $"JOIN {db}.dbo.StateAssessmentFee S ON S.Id = V.StateRuleId AND S.StateCode = '28' AND S.Certification = F.Certification"), transaction: _tx)).ToList();
            Assert.Equal(handholding ? 3 * 9 * 3 * 3 : 3 * 9 * 4 * 2, rows.Count);
            Assert.All(rows, x =>
            {
                Assert.Equal((0m, x.Remaining, 0m, 0m), (x.Due, x.StatePays, x.Tds, x.Net));
                Assert.Equal(100m, x.Central + x.State);
            });
            Assert.Contains(rows, x => x is { Type: "Micro", Category: 4, Central: 90, State: 10 });
            Assert.Contains(rows, x => x is { Type: "Small", Category: 5, Central: 70, State: 30 });
            Assert.Contains(rows, x => x is { Type: "Medium", Category: 0, Central: 50, State: 50 });
            Assert.Contains(rows, x => x is { Type: "Micro", Category: 2, Central: 100, State: 0 });
        }
    }

    /// <summary>The same through the payment procedures: the unit's own category picks the central subsidy, the state adds the rest.</summary>
    [Theory]
    [InlineData("Micro", false, false, 80, 20)]
    [InlineData("Micro", true, false, 90, 10)]
    [InlineData("Micro", false, true, 100, 0)]
    [InlineData("Small", false, false, 60, 40)]
    [InlineData("Small", true, false, 70, 30)]
    [InlineData("Medium", false, false, 50, 50)]
    [InlineData("Medium", true, false, 60, 40)]
    [InlineData("Medium", false, true, 100, 0)]
    public async Task A_unit_of_the_state_has_nothing_to_pay_whatever_its_category(string type, bool aspirational, bool woman, int central, int state)
    {
        if (_conn is null) return;
        foreach (var db in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT" })
        {
            await Run($"DELETE FROM {db}.dbo.AssessmentFee WHERE EnterpriseTypee = @type;", new { type });
            await Run($"UPDATE {db}.dbo.Msme SET EnterpriseTypee = @type WHERE ZedId = @z; UPDATE {db}.dbo.MsmeBasicInformation SET Gender = @gender WHERE ZedId = @z;",
                new { type, gender = woman ? "Female" : "Male", z = AndhraUnit });
            var general = type == "Micro" ? 80 : type == "Small" ? 60 : 50;
            foreach (var (category, pct) in new[] { (0, general), (2, 100), (4, general + 10) })
                foreach (var milestone in db == "ZED_CONSULTANT" ? new int?[] { 1, 2, 3 } : [null])
                    await AddFee(db, type, "Gold", category, pct, 42372.88m, null, milestone);
        }
        if (aspirational) await Run("UPDATE ZEDCS_V2_LIVE.dbo.Districts SET SubsidyAspirational = 1 WHERE DistrictCode = '999028';");
        await SetAll(Andhra, StateSubsidyController.Certification, "Gold", 20, 40, 50);
        await SetAll(Andhra, StateSubsidyController.Handholding, "Gold", 20, 40, 50);

        var left = 50000m * (100 - central) / 100;
        foreach (var row in new[] { await Fee(AndhraUnit, "Gold"), await Milestone(AndhraUnit, "Gold", 1) })
        {
            Assert.Equal((0m, left, $"({state}%)"), Amounts(row));
            Assert.Equal(central, (decimal)row["SubsidyPercentage"]!);
        }
        // Recorded so, for the receipt and the reports.
        await Proc("SP_MSME_ZERO_PAYMENT_DETAILS", Pay(AndhraUnit, "Gold", await Fee(AndhraUnit, "Gold")));
        Assert.Equal((0m, left, state), await Paid("ZEDCS_V2_LIVE", AndhraUnit, "Gold"));
        await Proc("SP_CONSULTANCY_MSME_ZERO_PAYMENT_DETAILS", Pay(AndhraUnit, "Gold", await Milestone(AndhraUnit, "Gold", 1)));
        Assert.Equal((0m, left, state), await Paid("ZED_CONSULTANT", AndhraUnit, "Gold"));
        // Milestone 2 the same.
        Assert.Equal((0m, left, $"({state}%)"), Amounts(await Milestone(AndhraUnit, "Gold", 2)));
        // The switch off: the unit pays what the central subsidy leaves.
        await Run("DELETE FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications WHERE ZedId = @z;", new { z = AndhraUnit });
        await SetAll(Andhra, StateSubsidyController.Certification, "Gold", 20, 40, 50, on: false);
        Assert.Equal((left, 0m, ""), Amounts(await Fee(AndhraUnit, "Gold")));
    }

    // ---- helpers

    private sealed class Combination
    {
        public string Type { get; init; } = "";
        public int Category { get; init; }
        public decimal Central { get; init; }
        public decimal State { get; init; }
        public decimal Due { get; init; }
        public decimal StatePays { get; init; }
        public decimal Remaining { get; init; }
        public decimal Tds { get; init; }
        public decimal Net { get; init; }
    }

    /// <summary>A fee row as the Admin's page works it out.</summary>
    private Task AddFee(string db, string type, string level, int category, decimal central, decimal fee, decimal? coupon, int? milestone)
    {
        decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        var total = fee * 1.18m;
        var after = total - (coupon ?? 0);
        var own = after / 1.18m * (100 - central) / 100;
        var pays = R(own * 1.18m);
        return Run($"INSERT {db}.dbo.AssessmentFee (EnterpriseTypee, Certification, AssessmentFee, Gst, Total, Coupon, TotalAfterCoupon, SubsidyPer, SubsidyAmount, GstAfterSubsidy, " +
            $"ApplicantContributionAfterSubsidy, Tds15, Tds75, NetPaybleTds15, NetPaybleTds75, IsActive, SpecialCategory, SubsidyPercentage{(milestone is null ? "" : ", MileStone")}) " +
            $"VALUES (@type, @level, @fee, @gst, @total, @coupon, @after, @own, @own, @ownGst, @pays, @low, @high, @netLow, @netHigh, 1, @category, @central{(milestone is null ? "" : ", @milestone")});",
            new
            {
                type, level, fee, gst = R(fee * 0.18m), total = R(total), coupon, after = coupon is null ? (decimal?)null : R(after), own = R(own), ownGst = R(own * 0.18m),
                pays, low = R(own * 0.02m), high = R(own * 0.1m), netLow = pays - R(own * 0.02m), netHigh = pays - R(own * 0.1m), category, central, milestone,
            });
    }

    private string Map(string sql) => sql.Replace("ZEDCS_V2_LIVE.", _prefix + "ZEDCS_V2_LIVE.", StringComparison.Ordinal).Replace("ZED_CONSULTANT.", _prefix + "ZED_CONSULTANT.", StringComparison.Ordinal);

    private Task Run(string sql, object? args = null) => _conn!.ExecuteAsync(Map(sql), args, _tx);

    private Task<T> One<T>(string sql, object args) => _conn!.QuerySingleAsync<T>(Map(sql), args, _tx)!;

    private async Task AddUnit(string zed, string state)
    {
        foreach (var db in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT" })
        {
            await Run($"INSERT {db}.dbo.Msme (MsmeId, ZedId, EnterpriseTypee, PLgDistrictCode) VALUES (@id, @zed, 'Micro', '9990' + @state);", new { id = "9990" + zed[^3..], zed, state });
            await Run($"INSERT {db}.dbo.MsmeBasicInformation (MsmeId, ZedId) VALUES (@id, @zed);", new { id = "9990" + zed[^3..], zed });
        }
    }

    /// <summary>The Admin's save, for Micro units.</summary>
    private Task Set(string state, string scheme, string level, bool on, decimal share) => SetAll(state, scheme, level, share, 0, 0, on);

    private Task SetAll(string state, string scheme, string level, decimal micro, decimal small, decimal medium, bool on = true)
    {
        var levels = new List<StateSubsidyController.LevelRequest> { new(scheme, level, on, micro, small, medium) };
        return Run(StateSubsidyController.SaveSql(levels)
            .Replace("SET XACT_ABORT ON; BEGIN TRANSACTION;", "", StringComparison.Ordinal).Replace("COMMIT TRANSACTION;", "", StringComparison.Ordinal),
            StateSubsidyController.SaveArgs(state, "TEST STATE", "TEST", levels));
    }

    private async Task<IDictionary<string, object?>> Fee(string zed, string level) =>
        Assert.Single((await Proc("SP_MSME_GET_PAYMENT_DETAILS", new DynamicParameters(new { ZedId = zed, Certification = level })))[1]);

    /// <summary>The fee of the unit's next milestone (the procedure counts the milestones; the ones before are finished here).</summary>
    private async Task<IDictionary<string, object?>> Milestone(string zed, string level, int milestone)
    {
        await Run("UPDATE ZED_CONSULTANT.dbo.MsmeCertifications SET CertificationStatus = 100 WHERE ZedId = @zed;", new { zed });
        var row = Assert.Single((await Proc("SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS", new DynamicParameters(new { ZedId = zed, Certification = level })))[1]);
        Assert.Equal((milestone, level), (Convert.ToInt32(row["MileStone"], System.Globalization.CultureInfo.InvariantCulture), row["Certification"]));
        return row;
    }

    private static DynamicParameters Pay(string zed, string level, IDictionary<string, object?> row) =>
        new(new { ZedId = zed, Certification = level, UseCoupon = "No", UnitGstin = "No", Gstin = "No", TdsDeductible = "No", PaymentRefId = row["Id"]!.ToString() });

    /// <summary>What the unit pays, what the state pays, and the state line's label ("" for an ordinary row).</summary>
    private static (decimal Due, decimal State, string Label) Amounts(IDictionary<string, object?> r) =>
        ((decimal)r["ApplicantContributionAfterSubsidy"]!, r.TryGetValue("StateContributionAfterSubsidy", out var s) && s is decimal d ? d : 0m,
            r.TryGetValue("StateSubsidyLabel", out var l) ? l as string ?? "" : "");

    private async Task<(decimal, decimal, decimal)> Paid(string db, string zed, string level) =>
        await One<(decimal, decimal, decimal)>($"SELECT TOP (1) ApplicantContributionAfterSubsidy, ISNULL(StateContributionAfterSubsidy, 0), ISNULL(StateSubsidyPercentage, 0) FROM {db}.dbo.MsmePaymentInfo WHERE ZedId = @zed AND Certification = @level ORDER BY Id DESC", new { zed, level });

    private async Task<List<List<IDictionary<string, object?>>>> Proc(string name, DynamicParameters args)
    {
        var sets = new List<List<IDictionary<string, object?>>>();
        await using var reader = await _conn!.ExecuteReaderAsync("dbo." + name, args, _tx, commandType: CommandType.StoredProcedure);
        do
        {
            if (reader.FieldCount == 0) continue; // a procedure that only writes
            var rows = new List<IDictionary<string, object?>>();
            while (await reader.ReadAsync())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++) row.TryAdd(reader.GetName(i), await reader.IsDBNullAsync(i) ? null : reader.GetValue(i));
                rows.Add(row);
            }
            sets.Add(rows);
        }
        while (await reader.NextResultAsync());
        return sets;
    }
}
