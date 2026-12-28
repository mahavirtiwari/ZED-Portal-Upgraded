using Dapper;
using Microsoft.Data.SqlClient;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Msme.Schemes;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (migration 0294, the user's rule 5) on the real database (ZED_TEST_SQL, a migrated local ZEDCS_V2_LIVE with its
/// ZED_CONSULTANT; rolled back): the special categories read for a unit, and the recommended Technology Upgradation paying the share and
/// maximum it was submitted with. The unit paid milestone 3 with 85% (75 + 10 for a special category).
/// </summary>
[Collection("NC procedures")]
public sealed class TechnologyUpgradationShareDbTests : IAsyncLifetime
{
    private const string Zed = "ZEDTUSHARE1";
    private const int UnitId = 99900291, District = 999029, CertId = 99900291;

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
            await Run("INSERT ZEDCS_V2_LIVE.dbo.Districts (StateCode, StateName, DistrictCode, DistrictName, IsActive) VALUES ('9929', 'TEST STATE', @District, 'TEST', 1);", new { District = District.ToString() });
            foreach (var db in new[] { "ZEDCS_V2_LIVE", "ZED_CONSULTANT" })
            {
                await Run($"INSERT {db}.dbo.Msme (MsmeId, ZedId, EnterpriseType, EnterpriseTypee, PLgDistrictCode) VALUES (@UnitId, @Zed, 'Micro', 'Micro', @District);", new { UnitId, Zed, District });
                await Run($"INSERT {db}.dbo.MsmeBasicInformation (MsmeId, ZedId) VALUES (@UnitId, @Zed);", new { UnitId, Zed });
            }
            await Run("UPDATE ZED_CONSULTANT.dbo.Msme SET TechnologyUpgradation = 1 WHERE ZedId = @Zed; " +
                "INSERT ZED_CONSULTANT.dbo.MsmePaymentInfo (ZedId, EnterpriseTypee, Certification, MileStoneNum, MsmePmtCertId, SubsidyPercentage) VALUES (@Zed, 'Micro', 'Gold', 3, @CertId, 85);", new { Zed, CertId });
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (_tx is not null) await _tx.DisposeAsync();
        if (_conn is not null) await _conn.DisposeAsync();
    }

    [Fact]
    public async Task The_units_special_categories_are_the_fees()
    {
        if (_conn is null) return;
        await Run("UPDATE ZEDCS_V2_LIVE.dbo.AssessmentFee SET SubsidyOff = NULL WHERE SubsidyOff IS NOT NULL;");
        async Task<string?> Categories() => (await _conn.QuerySingleAsync<SchemeEligibility.UnitRow>(SchemeEligibility.UnitSql, new { ZedId = Zed }, _tx)).Categories is { } c
            ? string.Join(",", c.Split(',').Order()) : null;
        Task Owner(string? social, string gender) => Run("UPDATE ZEDCS_V2_LIVE.dbo.MsmeBasicInformation SET SocialCategoryName = @social, Gender = @gender WHERE ZedId = @Zed;", new { social, gender, Zed });

        await Owner("General", "Male");
        Assert.Null(await Categories());
        await Owner("SC", "Female");
        Assert.Equal("1,2", await Categories());
        await Owner("ST", "Male");
        Assert.Equal("3", await Categories());
        await Run("UPDATE ZEDCS_V2_LIVE.dbo.Districts SET SubsidyAspirational = 1, SubsidyNer = 1 WHERE DistrictCode = @District;", new { District = District.ToString() });
        Assert.Equal("3,4,8", await Categories());

        // A category switched off in Master → Payments is left out, as in the fee.
        await Run("INSERT ZEDCS_V2_LIVE.dbo.AssessmentFee (EnterpriseTypee, Certification, SpecialCategory, SubsidyPercentage, SubsidyOff) VALUES ('Micro', 'Gold', 8, 100, 1);");
        Assert.Equal("3,4", await Categories());
    }

    [Fact]
    public async Task A_recommended_application_pays_the_share_and_maximum_it_was_submitted_with()
    {
        if (_conn is null) return;
        var id = await Draft(100000m);
        await Store(75m, 300000m);
        Assert.Equal("75000.00", (await Technology()).EligibleAmount);
        await Submit();
        Assert.Equal((75000m, 2), await Application(id)); // the Admin's 75%, not the milestone's 85%

        // Submitted: the Admin's next share does not reach it (only a draft takes one).
        await Store(90m, 10m);
        var technology = await Technology();
        await Quality(technology.Id, "80000");
        Assert.Equal(60000m, (await Application(id)).Eligible);
        await Quality(technology.Id, "900000");
        Assert.Equal(300000m, (await Application(id)).Eligible);
        await Quality(technology.Id, "100000");
        await Run("UPDATE ZED_CONSULTANT.dbo.FinancialAssistance SET VerificationStatus = 2 WHERE Id = @id;", new { id });
        await Run("EXEC ZED_CONSULTANT.dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT @IsApproved = '1', @CertificationType = 'Gold', @ZedId = @Zed, @Id = @id, @UserId = 'TEST', @RoleId = '3';", new { Zed, id });
        Assert.Equal((75000m, 6), await Application(id));
        Assert.Equal((75m, 300000m), await Shown());
    }

    [Fact]
    public async Task The_admins_maximum_replaces_the_fixed_three_lakh()
    {
        if (_conn is null) return;
        var id = await Draft(1000000m);
        await Store(75m, 500000m);
        await Submit();
        Assert.Equal(500000m, (await Application(id)).Eligible);
        Assert.Equal((75m, 500000m), await Shown());
    }

    [Fact]
    public async Task An_application_submitted_before_keeps_the_milestones_percentage()
    {
        if (_conn is null) return;
        var id = await Draft(100000m);
        await Submit(); // as before the migration: no share on the row
        Assert.Equal(85000m, (await Application(id)).Eligible);
        await Quality((await Technology()).Id, "900000");
        Assert.Equal(300000m, (await Application(id)).Eligible);
        Assert.Equal((85m, 300000m), await Shown());
    }

    // ---- helpers

    private sealed record TechnologyRow(int Id, string? EligibleAmount);

    private string Map(string sql) => sql.Replace("ZEDCS_V2_LIVE.", _prefix + "ZEDCS_V2_LIVE.", StringComparison.Ordinal).Replace("ZED_CONSULTANT.", _prefix + "ZED_CONSULTANT.", StringComparison.Ordinal);

    private Task<int> Run(string sql, object? args = null) => _conn!.ExecuteAsync(Map(sql), args, _tx);

    /// <summary>One saved technology of the amount; the draft's Id.</summary>
    private async Task<int> Draft(decimal amount)
    {
        await _conn!.ExecuteAsync(Map("EXEC ZEDCS_V2_LIVE.dbo.SP_APP_MSME_INSERT_TECHNOLOGY_DETAILS @ZedId = @Zed, @CertificationType = 'Gold', @CertId = @CertId, @TechnologyCode = 'T1', @AmountPaid = @amount, @EligibleAmount = '1', @SubmittedFrom = 'Web';"),
            new { Zed, CertId = CertId.ToString(), amount = amount.ToString("0") }, _tx);
        return await _conn!.QuerySingleAsync<int>(Map("SELECT Id FROM ZED_CONSULTANT.dbo.FinancialAssistance WHERE ZedId = @Zed;"), new { Zed }, _tx);
    }

    private async Task Store(decimal share, decimal max)
    {
        var key = new { ZedId = Zed, Certification = "Gold", CertId, Share = share, Max = max };
        if (await Run(MsmeTechnologyUpgradationController.StoreGradeSql, key) > 0) Assert.Equal(1, await Run(MsmeTechnologyUpgradationController.StoreAmountsSql, key));
    }

    private Task Submit() => Run("EXEC ZEDCS_V2_LIVE.dbo.SP_APP_MSME_INSERT_TECHNOLOGY_UPGRADATION @ZedId = @Zed, @CertificationType = 'Gold', @CertId = @CertId, @AccountNo = '1', @SubmittedFrom = 'Web';", new { Zed, CertId = CertId.ToString() });

    private Task Quality(int technology, string amount) =>
        Run("EXEC ZED_CONSULTANT.dbo.SP_FINANCIAL_ASSISTANCE_UPDATE_TECHNOLOGY_DATA @Id = @technology, @ZedId = @Zed, @AmountPaid = @amount;", new { technology, Zed, amount });

    private Task<TechnologyRow> Technology() =>
        _conn!.QuerySingleAsync<TechnologyRow>(Map("SELECT Id, EligibleAmount FROM ZED_CONSULTANT.dbo.TechnologyUpgradation WHERE ZedId = @Zed;"), new { Zed }, _tx);

    private async Task<(decimal Eligible, int Status)> Application(int id) =>
        await _conn!.QuerySingleAsync<(decimal, int)>(Map("SELECT CAST(EligibleAmount AS decimal(18, 2)), TechUpgradeStatus FROM ZED_CONSULTANT.dbo.FinancialAssistance WHERE Id = @id;"), new { id }, _tx);

    /// <summary>The share and maximum the staff's page shows (SP_FINANCIAL_ASSISTANCE_GET_DETAILS).</summary>
    private async Task<(decimal, decimal)> Shown()
    {
        await using var grid = await _conn!.QueryMultipleAsync(Map("EXEC ZED_CONSULTANT.dbo.SP_FINANCIAL_ASSISTANCE_GET_DETAILS @ZedId = @Zed;"), new { Zed }, _tx);
        while (!grid.IsConsumed)
            foreach (var row in (await grid.ReadAsync()).Cast<IDictionary<string, object?>>())
                if (row.ContainsKey("MaxEligibleSubsidy")) return (Convert.ToDecimal(row["EligibleSubsidyPer"]), Convert.ToDecimal(row["MaxEligibleSubsidy"]));
        throw new InvalidOperationException("No application shown.");
    }
}
