using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Staff;
using Zed.Portal.Features.Msme.Handholding;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user: "existing certificate active must be there. If it is suspended or withdrawn, he cannot take any benefits
/// of the scheme"; "in case of renewal, all the benefits will also be applicable after getting the certificate renewed"): the
/// current certificate and what it opens, read by the real SQL on a real database (ZED_TEST_SQL = the main database with migration
/// 0293). Each case builds its own unit's records in a transaction that is always rolled back.
/// </summary>
[Collection(nameof(AgencyLevelSwitchDbTests))]
public sealed class CurrentCertificateDbTests
{
    private const string Zed = "ZEDMSME000X99";

    private static SqlExecutor? Db() =>
        Environment.GetEnvironmentVariable("ZED_TEST_SQL") is { Length: > 0 } cs ? new SqlExecutor(cs) : null;

    private sealed class RollbackException : Exception;

    private static async Task RolledBackAsync(Func<ISqlExecutor, Task> work)
    {
        if (Db() is not { } db) return;
        await Assert.ThrowsAsync<RollbackException>(() => db.InTransactionAsync<int>(async tx =>
        {
            await work(tx);
            throw new RollbackException();
        }));
        Assert.Empty(await db.QuerySqlAsync<int>("SELECT Id FROM dbo.MsmeCertifications WHERE ZedId LIKE @Z + '%';", new { Z = Zed }));
    }

    private static Task CertifyAsync(ISqlExecutor db, string level, string? phase, DateTime on, string? copy = null, int status = 16) =>
        db.ExecuteSqlAsync("INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationPhase, CertificationStatusDate, SaCertificateNo) " +
            "VALUES (@Z, @Level, @Status, @Phase, @On, @No);",
            new { Z = Zed + copy, Level = level, Status = status, Phase = phase, On = on, No = status == 16 ? "T-" + level : null });

    /// <summary>The three reads that decide: the current certificate, the handholding levels and the claim window; they must agree.</summary>
    private static async Task<(string? Level, string? Status, string Handholding, string? Scheme)> ReadAsync(ISqlExecutor db)
    {
        var current = await CurrentCertificate.ReadAsync(db, Zed, default);
        var extra = (await db.QuerySqlAsync<HandholdingEligibility.Extra>(HandholdingEligibility.ExtraSql, new { ZedId = Zed })).Single();
        Assert.Equal((current?.Level?.Trim(), current?.Status?.Trim()), (extra.CurrentLevel?.Trim(), extra.CurrentStatus?.Trim()));
        var row = HandholdingEligibility.Apply(HandholdingTests.Status(enableSilver: 0), extra)!;
        var facts = await SchemeEligibility.FactsAsync(db, Zed, true, NullLogger.Instance, default);
        Assert.Equal((LevelRegistry.Canonical(current?.Level), current?.Inactive ?? false),
            (LevelRegistry.Canonical(facts.Current?.Certification), facts.CertificateLock is not null));
        SchemeEligibility.Window(new SchemeActivation { Mode = SchemeRules.Registration }, null, facts, out var locked);
        return (current?.Level?.Trim(), current?.Status?.Trim(),
            string.Join(",", HandholdingEligibility.Levels.Where(l => HandholdingEligibility.Int(row, "Enable" + l) == 1)), locked);
    }

    [Fact]
    public async Task Never_certified_or_only_applied_has_no_current_certificate() => await RolledBackAsync(async db =>
    {
        Assert.Equal((null, null, "", null), await ReadAsync(db));
        await CertifyAsync(db, "Bronze", "PENDING", DateTime.Today, status: 6);   // decided, not certified yet
        await CertifyAsync(db, "Silver", "PENDING", DateTime.Today, status: 9);
        Assert.Equal((null, null, "", null), await ReadAsync(db));
    });

    [Theory]
    [InlineData("SUSPENDED", "certificateSuspended")]
    [InlineData("WITHDRAWN", "certificateWithdrawn")]
    [InlineData("EXPIRED", "certificateExpired")]
    public async Task The_highest_certificate_decides_over_an_upgraded_lower_one(string phase, string note) => await RolledBackAsync(async db =>
    {
        await CertifyAsync(db, "Bronze", "UPGRADED", DateTime.Today.AddDays(-200));
        await CertifyAsync(db, "Silver", "ACTIVE", DateTime.Today.AddDays(-100));
        Assert.Equal(("Silver", "ACTIVE", "Gold", null), await ReadAsync(db));
        // Expired is by the date and the level's validity (the one rule), not by the phase.
        await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationPhase = @phase, CertificationStatusDate = @on WHERE ZedId = @Zed AND Certification = 'Silver';",
            new { phase, on = phase == "EXPIRED" ? DateTime.Today.AddYears(-9) : DateTime.Today.AddDays(-100), Zed });
        Assert.Equal(("Silver", phase, "", note), await ReadAsync(db));
    });

    [Fact]
    public async Task While_renewing_the_old_certificate_stands_until_it_ends_and_the_renewed_one_opens_everything() => await RolledBackAsync(async db =>
    {
        // The renewal keeps the certificate as ZedId_R_n; the unit's own Silver case starts again.
        await CertifyAsync(db, "Bronze", "UPGRADED", DateTime.Today.AddYears(-3));
        await CertifyAsync(db, "Silver", "ACTIVE", DateTime.Today.AddDays(-900), copy: "_R_7");
        await CertifyAsync(db, "Silver", "PENDING", DateTime.Today, status: 1);
        Assert.Equal(("Silver", "ACTIVE", "Gold", null), await ReadAsync(db));
        // The old certificate ends before the renewal is certified: nothing opens.
        await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationStatusDate = DATEADD(YEAR, -9, GETDATE()) WHERE ZedId = @Z;", new { Z = Zed + "_R_7" });
        Assert.Equal(("Silver", "EXPIRED", "", "certificateExpired"), await ReadAsync(db));
        // Certified again: the unit's own record is the current one, whatever the kept copy says.
        await db.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationStatus = 16, CertificationPhase = 'ACTIVE', SaCertificateNo = 'T-S2', CertificationStatusDate = GETDATE() " +
            "WHERE ZedId = @Zed AND Certification = 'Silver';", new { Zed });
        Assert.Equal(("Silver", "ACTIVE", "Gold", null), await ReadAsync(db));
    });

    /// <summary>
    /// Migration 0293: Bronze certified at the desktop after its expiry gives back the flags the expiry job cleared; with a
    /// certificate that is not active, or for another unit, nothing changes.
    /// </summary>
    [Theory]
    [InlineData("ACTIVE", 1)]
    [InlineData("SUSPENDED", 0)]
    public async Task A_new_certificate_gives_the_benefit_flags_back(string phase, int expected) => await RolledBackAsync(async db =>
    {
        await db.ExecuteSqlAsync("INSERT INTO dbo.MsmeBasicInformation (ZedId, IsEligibleForBenefits, IsEligibleForFinancial) VALUES (@Zed, 0, 0);", new { Zed });
        await db.ExecuteSqlAsync("INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationPhase, CertificationStatusDate, DaCertificateNo) " +
            "VALUES (@Zed, 'Bronze', 6, @phase, GETDATE(), 'T-B2');", new { Zed, phase });
        await db.ExecuteProcAsync("SP_V4_UPGRADE_LOWER_LEVELS", new { ZedId = Zed, CertificationType = "Bronze" });
        Assert.Equal(expected * 2, Assert.Single(await db.QuerySqlAsync<int>(
            "SELECT CAST(IsEligibleForBenefits AS int) + CAST(IsEligibleForFinancial AS int) FROM dbo.MsmeBasicInformation WHERE ZedId = @Zed;", new { Zed })));
    });

    [Fact]
    public async Task The_applications_on_hold_read()
    {
        if (Db() is not { } db) return;
        var held = await db.QuerySqlAsync<SchemeApplications.Row>(SchemeSweep.OnHoldSql, new { });
        Assert.All(held, r => Assert.StartsWith("Certificate ", r.HoldReason));
        // The seeded unit being renewed: its Gold certificate, kept as ZEDMSME998351_R_44, stands.
        var kept = await db.QuerySqlAsync<string>("SELECT ZedId FROM dbo.MsmeCertifications WHERE ZedId LIKE 'ZEDMSME998351[_]R[_]%' AND Certification = 'Gold' AND CertificationStatus = 16;", new { });
        if (kept.Count > 0) Assert.Equal("Gold", (await CurrentCertificate.ReadAsync(db, "ZEDMSME998351", default))?.Level?.Trim());
    }
}
