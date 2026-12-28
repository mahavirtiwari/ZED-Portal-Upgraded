using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Applicant;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (old-versus-new rules, row 10): GET api/msme/benefits lists every benefit paid to the signed-in unit at every level,
/// with the claims not paid yet and the joining reward apart; also on a real database (ZED_TEST_SQL), rolled back.
/// </summary>
public sealed class BenefitPaymentsTests : IDisposable
{
    private readonly TestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static BenefitPayments.ClaimRow Claim(int id, string? code, string level, int? vs, string? status = "Approved", decimal? paid = null,
        decimal? approved = null, string? eligible = null, string? answers = null, string? category = null, int? transaction = null) =>
        new()
        {
            Id = id, SchemeCode = code, Level = level, VerificationStatus = vs, SchemeStatus = status, ApproverAmount = paid, ApprovedAmount = approved,
            EligibleAmount = eligible, FormAnswers = answers, Category = category, TransactionStatus = transaction, AppliedOn = new DateTime(2025, 1, id),
            ApproverReferenceNo = vs == 6 ? $" UTR-{id} " : null, ApproverDateOfReceiptOfPayment = vs == 6 ? new DateTime(2025, 2, id) : null,
        };

    private async Task<JsonElement> GetAsync()
    {
        MsmeSchemesTestSupport.RegisterUsers(_host);
        _host.Sql.Queries["SELECT Id, SchemeCode, SchemeJson"] = _ => [];
        _host.Sql.Queries["SELECT DashboardCard AS Card, ActivatesAfter"] = _ => [];
        var r = await (await MsmeSchemesTestSupport.MsmeAsync(_host)).GetAsync("/api/msme/benefits");
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static List<string?> Texts(JsonElement list, string name) => list.EnumerateArray().Select(x => x.GetProperty(name).ToString()).ToList();

    [Fact]
    public async Task Every_payment_is_listed_by_level_with_what_was_really_paid()
    {
        object? asked = null;
        _host.Sql.Queries[BenefitPayments.ClaimsSql] = args =>
        {
            asked = args;
            return
            [
                Claim(5, "TU_DIRECT", "Silver", 6, paid: 31000, approved: 250000, eligible: "300000",
                    answers: """{"sections":{"technologies":[{"pick":"T1","pickName":"Solar rooftop","saved":true,"values":{}},{"pick":"T2","pickName":"LED lighting","saved":true,"values":{}}]}}"""),
                Claim(4, "FA", "Silver", 6, paid: 30000, approved: 30000, answers: """{"sections":{"certificate":[{"saved":true,"values":{"category":"Product"}}]}}"""),
                Claim(3, null, "ZEDX", 6, status: null, category: "Quality"),
                Claim(2, null, "Bronze", 6, status: null, paid: 45000, eligible: "50000", category: "Testing"),
                Claim(6, "FA", "Gold", 4, approved: 50000),
                Claim(7, "FA", "Gold", 4, approved: 50000, transaction: 2),
                Claim(8, "TU_DIRECT", "Gold", 1, status: "Correction", eligible: "1000.50"),
            ];
        };
        _host.Sql.Queries[BenefitPayments.RecommendedTuSql] = _ => [Claim(1, null, "Silver", 6, paid: 200000, eligible: "200000", category: "CNC machine"), Claim(9, null, "Gold", 2)];
        _host.Sql.Queries[BenefitPayments.RewardSql] = _ => [new BenefitPayments.RewardRow { Level = "Bronze", Amount = 10000, UsedOn = new DateTime(2024, 5, 6) }];
        _host.Sql.Queries[BenefitPayments.HandholdingRewardSql] = _ => [new BenefitPayments.RewardRow { Level = "GoldR1", Amount = 10000 }];
        _host.Sql.Queries[BenefitPayments.SurveillanceRewardSql] = _ => [];

        var body = await GetAsync();

        // The signed-in unit's own ZED ID and its renewals.
        Assert.Equal(MsmeSchemesTestSupport.Me, FakeSql.Arg(asked, "ZedId"));
        Assert.Equal(SchemeEligibility.ArchivedPattern(MsmeSchemesTestSupport.Me), FakeSql.Arg(asked, "Renewed"));
        var paid = body.GetProperty("payments");
        Assert.Equal(["Bronze", "Silver", "Silver", "Silver", "ZEDX"], Texts(paid, "level"));
        Assert.Equal(["main-2", "tu-1", "main-4", "main-5", "main-3"], Texts(paid, "key"));
        Assert.Equal(["45000", "200000", "30000", "31000", ""], Texts(paid, "amount"));
        Assert.Equal(["50000", "", "", "250000", ""], Texts(paid, "approved"));
        Assert.Equal(["Testing", "CNC machine", "Product", "Solar rooftop, LED lighting", "Quality"], Texts(paid, "category"));
        Assert.Equal(["FA", "TU_DIRECT", "FA", "TU_DIRECT", "FA"], Texts(paid, "code"));
        Assert.Equal(("UTR-2", "2025-02-02"), (paid[0].GetProperty("reference").GetString(), paid[0].GetProperty("paidOn").GetString()));
        var running = body.GetProperty("running");
        Assert.Equal(["approved", "paymentRejected", "correction", "verification"], Texts(running, "status"));
        Assert.Equal(["50000", "50000", "1000.50", ""], Texts(running, "amount"));
        Assert.Equal(["certification", "handholding"], Texts(body.GetProperty("rewards"), "fee"));
        Assert.Equal(["Bronze", "Gold"], Texts(body.GetProperty("rewards"), "level"));
    }

    [Fact]
    public async Task Only_a_signed_in_unit_reads_its_benefits()
    {
        MsmeSchemesTestSupport.RegisterUsers(_host);
        var r = await (await _host.CreateBrowserAsync()).GetAsync("/api/msme/benefits");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    private sealed class RolledBack : Exception;

    [Fact]
    public async Task On_a_real_database_the_claims_of_every_level_and_portal_are_found()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        const string zed = "ZEDMSMEBEN29";
        BenefitPayments.BenefitsDto? found = null;
        await Assert.ThrowsAsync<RolledBack>(() => new SqlExecutor(cs).InTransactionAsync<bool>(async tx =>
        {
            await tx.ExecuteSqlAsync("""
                INSERT dbo.FinancialAssistance (ZedId, SchemeCode, SchemeLevel, CertificationType, SchemeStatus, VerificationStatus, CategoryOfCertificate, EligibleAmount, ApprovedAmount, ApproverAmount, ApproverReferenceNo, ApproverDateOfReceiptOfPayment, CreatedDate) VALUES
                 (@Zed, NULL, NULL, 'Bronze', NULL, 6, 'Quality', '50000', NULL, 45000, 'OLD-1', '2024-02-03', '2024-01-01'),
                 (@Zed, 'FA', 'Silver', 'FA', 'Approved', 6, NULL, '50000', 50000, 50000, 'NEW-2', '2026-11-03', '2026-10-01'),
                 (@Zed, 'TU_DIRECT', 'ZEDX', 'TU_DIRECT', 'Approved', 6, NULL, '300000', 250000, 31000, 'NEW-3', '2026-12-03', '2026-11-01'),
                 (@Zed, 'FA', 'Gold', 'FA', 'Submitted', 1, NULL, '40000', NULL, NULL, NULL, NULL, '2026-12-01'),
                 (@Zed, 'FA', 'Gold', 'FA', 'Draft', NULL, NULL, NULL, NULL, NULL, NULL, NULL, '2026-12-02'),
                 (@Zed, 'FA', 'Gold', 'FA', 'Rejected', 5, NULL, '1', NULL, NULL, NULL, NULL, '2026-12-03'),
                 (@Zed + '1', 'FA', 'Gold', 'FA', 'Approved', 6, NULL, '1', 1, 1, 'OTHER', '2026-12-03', '2026-12-03');
                INSERT ZED_CONSULTANT.dbo.FinancialAssistance (ZedId, CertificationType, FinancialAssistanceId, VerificationStatus, TechUpgradeStatus, EligibleAmount, ApproverAmount, ApproverReferenceNo, ApproverDateOfReceiptOfPayment, CreatedDate) VALUES
                 (@Zed, 'Gold', 990001, 6, 16, '200000', 200000, 'TU-4', '2025-05-06', '2025-01-01'), (@Zed, 'Gold', 990002, 5, 7, '1', NULL, NULL, NULL, '2025-01-02');
                INSERT ZED_CONSULTANT.dbo.TechnologyUpgradation (ZedId, CertificationType, FinancialAssistanceId, TechnologyName, IsEligible) VALUES
                 (@Zed, 'Gold', 990001, 'Pumps & drives', 1), (@Zed, 'Gold', 990001, 'Solar', NULL), (@Zed, 'Gold', 990001, 'Refused', 0);
                INSERT dbo.MsmePaymentInfo (ZedId, Certification, UseCoupon, Coupon, CreatedDate) VALUES (@Zed + '_R_77', 'Bronze', 'Yes', 10000, '2023-04-05'), (@Zed, 'Gold', 'No', NULL, '2026-04-05');
                """, new { Zed = zed });
            var store = new SchemeStore(tx, NullLogger<SchemeStore>.Instance);
            found = await new BenefitPayments(tx, store, NullLogger<BenefitPayments>.Instance).OfUnitAsync(zed, default);
            throw new RolledBack();
        }));
        Assert.Equal(["OLD-1", "NEW-2", "TU-4", "NEW-3"], found!.Payments.Select(p => p.Reference));
        Assert.Equal([45000m, 50000m, 200000m, 31000m], found.Payments.Select(p => p.Amount));
        Assert.Equal([50000m, null, null, 250000m], found.Payments.Select(p => p.Approved));
        Assert.Equal("Pumps & drives, Solar", found.Payments[2].Category);
        Assert.Equal(("Gold", "submitted"), (Assert.Single(found.Running).Level, found.Running[0].Status));
        Assert.Equal(("Bronze", "2023-04-05"), (Assert.Single(found.Rewards).Level, found.Rewards[0].UsedOn));
    }
}
