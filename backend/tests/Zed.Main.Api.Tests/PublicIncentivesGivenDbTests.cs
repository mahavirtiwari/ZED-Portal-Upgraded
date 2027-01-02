using System.Text.Json;
using Dapper;
using Zed.Core.Data;
using Zed.Portal.Features.PublicWebsite;
using Counting = Zed.Portal.Features.PublicWebsite.PublicCounterCounting;
using Data = Zed.Portal.Features.PublicWebsite.PublicIncentiveData;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (rule 101): the public page of the incentives on a real database (ZED_TEST_SQL, a local copy with the migrations): which claims
/// and reported incentives are listed, for which unit and level, and the same total as the public counters. All is undone.
/// </summary>
[Collection("NC procedures")]
public sealed class PublicIncentivesGivenDbTests
{
    private sealed class UndoException : Exception;

    private static async Task RunAsync(Func<ISqlExecutor, Task> work, string? database = null)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        if (database is not null) cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { InitialCatalog = database }.ConnectionString;
        await Assert.ThrowsAsync<UndoException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async tx =>
        {
            await work(tx);
            throw new UndoException();
        }));
    }

    private static Task UnitAsync(ISqlExecutor tx, string zedId, string udyam, string name = "VELMORA CASTINGS") => tx.ExecuteSqlAsync(
        """
        INSERT INTO dbo.Msme (MsmeId, ZedId, EnterpriseName, EnterpriseType, PStateId, PStateName, PDistrictName) VALUES (99000001, @zedId, @name, 'Small', 24, 'GUJARAT', 'RAJKOT');
        INSERT INTO dbo.MsmeBasicInformation (ZedId, UdyogAadharNo, Gender) VALUES (@zedId, @udyam, 'Female');
        """, new { zedId, udyam, name });

    private static Task CertificateAsync(ISqlExecutor tx, string zedId, string level, string? da, string? sa) => tx.ExecuteSqlAsync(
        "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, DaCertificateNo, SaCertificateNo) VALUES (@zedId, @level, 16, @da, @sa);", new { zedId, level, da, sa });

    private static Task ClaimAsync(ISqlExecutor tx, string zedId, string? scheme, string level, int verification, string? status, decimal? paid, string eligible = "1,500") => tx.ExecuteSqlAsync(
        """
        INSERT INTO dbo.FinancialAssistance (ZedId, SchemeCode, SchemeLevel, CertificationType, VerificationStatus, SchemeStatus, ApproverAmount, EligibleAmount, ApproverDateOfReceiptOfPayment)
        VALUES (@zedId, @scheme, CASE WHEN @scheme IS NULL THEN NULL ELSE @level END, ISNULL(@scheme, @level), @verification, @status, @paid, @eligible, '2026-05-04');
        """, new { zedId, scheme, level, verification, status, paid, eligible });

    private static Task ReportAsync(ISqlExecutor tx, string udyam, string certificate, decimal? amount, string? date) => tx.ExecuteSqlAsync(
        "INSERT INTO dbo.ApiIncentives (UdyamNo, Certificateno, ServiceName, IncentiveName, ApplicationId, DisbursedAmount, DisbursedDate) VALUES (@udyam, @certificate, 'Single window', 'Power tariff subsidy', 'A1', @amount, @date);",
        new { udyam, certificate, amount, date });

    private static async Task<IReadOnlyList<PublicIncentiveUnit>> ReadAsync(ISqlExecutor tx)
    {
        var claims = await tx.QuerySqlAsync<Data.ClaimRow>(Data.ClaimsSql);
        var reported = await tx.QuerySqlAsync<Data.ReportedRow>(Data.ReportedSql);
        var args = new DynamicParameters();
        args.Add("Units", JsonSerializer.Serialize(claims.Select(c => c.Unit).Distinct()));
        args.Add("Udyams", JsonSerializer.Serialize(reported.Select(r => r.UdyamNo).Distinct()));
        return Data.Build(claims, [], reported, await tx.QuerySqlAsync<Data.UnitRow>(Data.UnitsSql, args), await tx.QuerySqlAsync<Data.CertificateRow>(Data.CertificatesSql, args),
            new Dictionary<string, string> { ["SCH2"] = "Stock market listing support" });
    }

    [Fact]
    public Task The_incentives_of_a_unit_come_together() => RunAsync(async tx =>
    {
        await UnitAsync(tx, "ZEDTI1", "UDYAM-TI-00-0000001");
        // Renewed: the first certificate is kept under another ID, and its number still finds the unit.
        await UnitAsync(tx, "ZEDTI1_R_5", "UDYAM-TI-00-0000001", "OLD NAME");
        await CertificateAsync(tx, "ZEDTI1_R_5", "Bronze", "01012023_770001", null);
        await CertificateAsync(tx, "ZEDTI1", "Silver", null, "01012026_770002");
        await ClaimAsync(tx, "ZEDTI1", null, "Bronze", 6, null, 20000);
        await ClaimAsync(tx, "ZEDTI1", "FA", "Silver", 6, "Approved", null);          // the old portal kept no amount paid: the eligible one, as the counters
        await ClaimAsync(tx, "ZEDTI1", "SCH2", "Silver", 4, "Paid", 150000);
        await ClaimAsync(tx, "ZEDTI1", "FA", "Silver", 4, "Approved", null, "77777");  // approved, not paid
        await ClaimAsync(tx, "ZEDTI1", "FA", "Silver", 6, "Rejected", 88888);
        await ReportAsync(tx, "UDYAM-TI-00-0000001", "01012026_770002", 70000, "2026-06-30");
        await ReportAsync(tx, "UDYAM-TI-00-0000001", "01012026_770002", 70000, "2026-06-30");   // sent twice
        await ReportAsync(tx, "UDYAM-TI-00-0000001", "01012023_770001", null, null);            // only applied for
        await ReportAsync(tx, "UDYAM-TI-00-0000009", "01012026_770002", 1, "2026-06-30");       // no such unit
        // Never certified, and a claim that is not for a level.
        await UnitAsync(tx, "ZEDTI2", "UDYAM-TI-00-0000002");
        await ClaimAsync(tx, "ZEDTI2", "SCH2", "Registration", 6, "Approved", 5000);

        var units = await ReadAsync(tx);
        var unit = Assert.Single(units, u => u.Udyam?.StartsWith("UDYAM-TI", StringComparison.Ordinal) == true);
        Assert.Equal(("VELMORA CASTINGS", "24", "Gujarat", "Rajkot", "Small", "Female"), (unit.Name, unit.State, unit.StateName, unit.District, unit.Size, unit.Gender));
        Assert.Equal(["01012023_770001", "01012026_770002"], unit.Certificates.Order());
        Assert.Equal(["dep Silver 70000", "fa Bronze 20000", "fa Silver 1500", "oth Silver 150000"],
            unit.Incentives.Select(i => $"{i.Source} {i.Level} {i.Amount:0}").Order(StringComparer.Ordinal));
        Assert.Equal(new DateTime(2026, 5, 4), unit.Incentives.First(i => i.Source == "fa").Date);
        Assert.Equal("01012023_770001", unit.Incentives.Single(i => i.Level == "Bronze").Certificate);

        // The two public pages agree: the counters' claims are the page's claims.
        var counted = Counting.Cells(Counting.Main, await tx.QuerySqlAsync<Counting.Row>(Counting.MainSql));
        var listed = units.SelectMany(u => u.Incentives).ToList();
        Assert.Equal(counted.Where(c => c.Key == PublicCounterCatalogue.Fa).Sum(c => c.Total), listed.Where(i => i.Source == PublicIncentive.Fa).Sum(i => i.Amount));
        Assert.Equal(counted.Where(c => c.Key == PublicCounterCatalogue.SchemePrefix + "SCH2").Sum(c => c.Total) - 5000, listed.Where(i => i.Name == "Stock market listing support").Sum(i => i.Amount));
    });

    [Fact]
    public Task The_recommended_technology_upgradation_is_read_from_the_consultancy_database() => RunAsync(async tx =>
    {
        await tx.ExecuteSqlAsync(
            """
            INSERT INTO dbo.FinancialAssistance (ZedId, CertificationType, VerificationStatus, TechUpgradeStatus, ApproverAmount, ApproverDateOfReceiptOfPayment) VALUES ('ZEDTI1', 'Gold', 6, 16, 240000, '2026-03-03');
            INSERT INTO dbo.FinancialAssistance (ZedId, CertificationType, VerificationStatus, TechUpgradeStatus, ApproverAmount) VALUES ('ZEDTI1', 'Gold', 4, 14, 1);
            """);
        var row = Assert.Single(await tx.QuerySqlAsync<Data.ClaimRow>(Data.RecommendedTuSql), r => r.Unit == "ZEDTI1");
        Assert.Equal(("Gold", 240000m, new DateTime(2026, 3, 3)), (row.Level, row.Amount, row.PaidOn));
    }, Environment.GetEnvironmentVariable("ZED_TEST_SQL_CONSULTANCY_DB") ?? "ZEDV4CHK_ZED_CONSULTANT");
}
