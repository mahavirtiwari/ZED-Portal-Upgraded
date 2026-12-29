using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-29 (the user's rule 32: "Z export is also one handholding. Hope you have configured the same."): ZED-X handholding
/// through the real procedures with migration 0300 on a local copy (ZED_TEST_SQL; rolled back): its own fee, never Silver's or
/// Gold's, and all three milestones from payment to acceptance.</summary>
[Collection("NC procedures")]
public sealed class HandholdingZedxFeeDbTests
{
    private const string Unit = "ZEDMZEDXHH1";

    [Fact]
    public async Task Zedx_handholding_is_charged_by_its_own_fee_and_runs_through_three_milestones()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        var prefix = conn.Database.Replace("ZEDCS_V2_LIVE", "", StringComparison.Ordinal);
        var cons = $"[{prefix}ZED_CONSULTANT].dbo";
        await using var tx = conn.BeginTransaction();

        Task Run(string sql, object? args = null) => conn.ExecuteAsync(sql, args, tx);
        async Task<List<IDictionary<string, object?>>> FeesAsync(string level) =>
            [.. (await conn.QueryAsync("dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS", new { ZedId = Unit, Certification = level }, tx, commandType: CommandType.StoredProcedure))
                .Select(r => (IDictionary<string, object?>)r)];

        await Run($"""
            INSERT {cons}.Msme (MsmeId, ZedId, EnterpriseTypee) VALUES (990032, @Unit, 'Micro');
            INSERT {cons}.MsmeBasicInformation (MsmeId, ZedId, SocialCategoryName, Gender) VALUES (990032, @Unit, 'GENERAL', 'Male');
            DELETE {cons}.AssessmentFee WHERE Certification = 'ZEDX';
            """, new { Unit });

        // No ZED-X fee set: nothing to pay by, while Silver and Gold have theirs.
        Assert.Empty(await FeesAsync("ZEDX"));
        Assert.All(await FeesAsync("Gold"), r => Assert.Equal("Gold", r["Certification"]));
        Assert.NotEmpty(await FeesAsync("Gold"));

        // The Admin sets ZED-X's fee, each milestone separately.
        var columns = await conn.ExecuteScalarAsync<string>($"""
            SELECT STRING_AGG(CAST(QUOTENAME(name) AS nvarchar(max)), ',') FROM [{prefix}ZED_CONSULTANT].sys.columns
            WHERE object_id = OBJECT_ID('{cons}.AssessmentFee') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('Certification', 'AssessmentFee')
            """, null, tx);
        await Run($"""
            INSERT {cons}.AssessmentFee (Certification, AssessmentFee, {columns})
            SELECT 'ZEDX', 99000 + MileStone, {columns} FROM {cons}.AssessmentFee
            WHERE Certification = 'Gold' AND EnterpriseTypee = 'Micro' AND SpecialCategory = 0 AND Coupon IS NULL AND ISNULL(PayAllAtMilestone1, 0) = 0;
            """);

        for (var milestone = 1; milestone <= 3; milestone++)
        {
            var fee = Assert.Single(await FeesAsync("ZEDX"));
            Assert.Equal(("ZEDX", 99000m + milestone, milestone), (fee["Certification"], (decimal)fee["AssessmentFee"]!, Convert.ToInt32(fee["MileStone"])));

            var order = $"ZXHH{milestone}";
            await Run($"""
                INSERT {cons}.PaymentGatewayTransactions (ZedId, TransactionId, Certification, Amount, PaymentRefId, MileStoneNumber, UseCoupon)
                VALUES (@Unit, @order, 'ZEDX', '100', @fee, @milestone, 'No');
                """, new { Unit, order, fee = fee["Id"]!.ToString(), milestone });
            await conn.ExecuteAsync("dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS",
                new { ZedId = Unit, TransactionId = order, PaymentStatus = "success", Certification = "ZEDX" }, tx, commandType: CommandType.StoredProcedure);

            // The milestone's record with ZED-X's own questionnaire, and its payment at ZED-X's fee.
            var record = await conn.ExecuteScalarAsync<int>($"SELECT Id FROM {cons}.MsmeCertifications WHERE ZedId = @Unit AND Certification = 'ZEDX' AND NcCount = @milestone", new { Unit, milestone }, tx);
            Assert.Equal(await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {cons}.Requirements WHERE SectionType = 'ZEDX'", null, tx),
                await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {cons}.MsmeRequirements WHERE ReqCertId = @record AND SectionType = 'ZEDX'", new { record }, tx));
            Assert.Equal(99000m + milestone, await conn.ExecuteScalarAsync<decimal>($"SELECT AssessmentFee FROM {cons}.MsmePaymentInfo WHERE ZedId = @Unit AND Certification = 'ZEDX' AND MileStoneNum = @milestone", new { Unit, milestone }, tx));

            await Run($"UPDATE {cons}.MsmeCertifications SET CertificationStatus = 100 WHERE Id = @record", new { record });
        }

        // A milestone without a ZED-X fee stops too; it does not fall back to Gold's.
        await Run($"DELETE {cons}.MsmeCertifications WHERE ZedId = @Unit AND NcCount = 3; DELETE {cons}.AssessmentFee WHERE Certification = 'ZEDX' AND MileStone = 3;", new { Unit });
        Assert.Empty(await FeesAsync("ZEDX"));
        // Started while ZED-X had no fee at all: it goes on as before (whoever has paid continues).
        await Run($"DELETE {cons}.AssessmentFee WHERE Certification = 'ZEDX';");
        Assert.NotEmpty(await FeesAsync("ZEDX"));
    }
}
