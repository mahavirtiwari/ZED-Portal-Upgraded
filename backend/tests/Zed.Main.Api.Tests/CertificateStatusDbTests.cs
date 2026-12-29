using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user's rule 31): "Suppose I am the bronze certified unit, and before expiry, I have upgraded to next level. My
/// old certificate will discontinue since I have upgraded, and it will show upgraded. Expiry rule is correct. You have to show the
/// expired one ... Suspension also you have to show the same." The agency's final submit, the nightly expiry job, a rejected
/// surveillance and migration 0299's correction of the records, on the real procedures (ZED_TEST_SQL, a local copy; rolled back).
/// </summary>
[Collection("NC procedures")]
public sealed class CertificateStatusDbTests
{
    private const string Unit = "ZEDMSTATUS1";
    private sealed class RollbackException : Exception;

    /// <summary>Every level (60 months) and the one above it; ZED-X is the highest.</summary>
    public static TheoryData<string, string> Upgrades() => new() { { "Bronze", "Silver" }, { "Silver", "Gold" }, { "Gold", "ZEDX" }, { "Bronze", "ZEDX" } };
    public static TheoryData<string> Levels() => ["Bronze", "Silver", "Gold", "ZEDX"];

    private static DateTime Ago(int months, int days = 0) => DateTime.Today.AddMonths(-months).AddDays(-days);

    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task Upgraded_before_its_expiry_stays_upgraded_also_after_its_own_last_day(string lower, string higher) => RunAsync(async c =>
    {
        await c.CertifyAsync(lower, "ACTIVE", Ago(59));
        await c.SubmitAsync(higher);
        await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
        await c.ExpectAsync(higher, "ACTIVE", "ACTIVE");

        await c.MoveAsync(lower, Ago(60, 1));   // two months later: past its own last day, the higher one certified while it was valid
        await c.MoveAsync(higher, Ago(2));
        await c.JobAsync();
        await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
        await c.ExpectAsync(higher, "ACTIVE", "ACTIVE");
        // It opens nothing of its own: the decisions read it as expired, as before; the benefits stay with the higher certificate.
        Assert.Equal("EXPIRED", await c.DecisionAsync(lower));
        Assert.Equal((true, true), await c.BenefitsAsync());
        await c.PhaseAsync(higher, "SUSPENDED");
        await c.JobAsync();
        await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
        await c.ExpectAsync(higher, "SUSPENDED", "SUSPENDED");
    });

    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task Expired_before_the_unit_was_certified_higher_stays_expired(string lower, string higher) => RunAsync(async c =>
    {
        await c.CertifyAsync(lower, "ACTIVE", Ago(60, 1));
        await c.SubmitAsync(higher);             // the job has not run yet: the final submit does not mark it upgraded either
        await c.JobAsync();
        await c.ExpectAsync(lower, "EXPIRED", "EXPIRED");
        await c.ExpectAsync(higher, "ACTIVE", "ACTIVE");
        await c.SubmitAsync(higher);
        await c.JobAsync();
        await c.ExpectAsync(lower, "EXPIRED", "EXPIRED");
    });

    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task Suspended_shows_until_its_last_day_and_an_upgrade_ends_it(string lower, string higher) => RunAsync(async c =>
    {
        await c.CertifyAsync(lower, "SUSPENDED", Ago(60));     // its last day is still valid
        await c.JobAsync();
        await c.ExpectAsync(lower, "SUSPENDED", "SUSPENDED");
        await c.MoveAsync(lower, Ago(60, 1));
        await c.ExpectAsync(lower, "SUSPENDED", "EXPIRED");    // by the date, before the job
        await c.JobAsync();
        await c.ExpectAsync(lower, "EXPIRED", "EXPIRED");

        await c.PhaseAsync(lower, "SUSPENDED");
        await c.MoveAsync(lower, Ago(40));
        await c.SubmitAsync(higher);
        await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
    });

    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task Withdrawn_stays_withdrawn(string lower, string higher) => RunAsync(async c =>
    {
        await c.CertifyAsync(lower, "WITHDRAWN", Ago(59));
        await c.SubmitAsync(higher);
        await c.JobAsync();
        await c.ExpectAsync(lower, "WITHDRAWN", "WITHDRAWN");
        await c.MoveAsync(lower, Ago(70));
        await c.JobAsync();
        await c.ExpectAsync(lower, "WITHDRAWN", "WITHDRAWN");
    });

    [Theory]
    [MemberData(nameof(Levels))]
    public Task Active_through_its_last_day_then_expired(string level) => RunAsync(async c =>
    {
        await c.CertifyAsync(level, "ACTIVE", Ago(60));
        await c.JobAsync();
        await c.ExpectAsync(level, "ACTIVE", "ACTIVE");
        await c.MoveAsync(level, Ago(60, 1));
        await c.JobAsync();
        await c.ExpectAsync(level, "EXPIRED", "EXPIRED");
        Assert.Equal((false, false), await c.BenefitsAsync());
    });

    /// <summary>A record nobody marked at the time (still ACTIVE under a higher certificate): UPGRADED at its last day, not EXPIRED.</summary>
    [Fact]
    public Task An_unmarked_lower_certificate_becomes_upgraded_at_its_last_day() => RunAsync(async c =>
    {
        await c.CertifyAsync("Bronze", "ACTIVE", Ago(61));
        await c.CertifyAsync("Silver", "ACTIVE", Ago(10));
        await c.JobAsync();
        await c.ExpectAsync("Bronze", "UPGRADED", "UPGRADED");
        Assert.Equal("ACTIVE>UPGRADED", await c.HistoryAsync("Bronze"));
    });

    /// <summary>The kept copy of a renewed level (ZedId_R_n) is upgraded with the unit's certificate.</summary>
    [Fact]
    public Task The_copy_kept_while_renewing_is_upgraded_too() => RunAsync(async c =>
    {
        await c.CertifyAsync("Bronze", "ACTIVE", Ago(58), copy: "_R_7");
        await c.SubmitAsync("Silver");
        await c.ExpectAsync("Bronze", "UPGRADED", "UPGRADED", copy: "_R_7");
    });

    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task A_rejected_surveillance_leaves_an_upgraded_certificate_and_its_benefits_alone(string lower, string higher) => RunAsync(async c =>
    {
        await c.CertifyAsync(lower, "ACTIVE", Ago(30));
        await c.SubmitAsync(higher);
        await c.RejectSurveillanceAsync(lower);
        await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
        Assert.Equal((true, true), await c.BenefitsAsync());
        Assert.Equal(0, await c.RecertificationAsync());
        await c.RejectSurveillanceAsync(higher);
        await c.ExpectAsync(higher, "WITHDRAWN", "WITHDRAWN");
        Assert.Equal((false, false), await c.BenefitsAsync());
    });

    /// <summary>Migration 0299's correction, run from the script itself: only what the dates prove, twice with the same result.</summary>
    [Fact]
    public Task The_correction_changes_only_what_the_dates_prove() => RunAsync(async c =>
    {
        await c.CertifyAsync("Bronze", "EXPIRED", Ago(70));     // Silver came in time: wrongly EXPIRED
        await c.CertifyAsync("Silver", "UPGRADED", Ago(65));    // Gold came after its last day: wrongly UPGRADED
        await c.CertifyAsync("Gold", "ACTIVE", Ago(3));
        for (var run = 0; run < 2; run++)
        {
            await c.CorrectAsync(first: run == 0);
            await c.ExpectAsync("Bronze", "UPGRADED", "UPGRADED");
            await c.ExpectAsync("Silver", "EXPIRED", "EXPIRED");
            await c.ExpectAsync("Gold", "ACTIVE", "ACTIVE");
            Assert.Equal("EXPIRED>UPGRADED", await c.HistoryAsync("Bronze"));
            Assert.Equal("UPGRADED>EXPIRED", await c.HistoryAsync("Silver"));
        }
        await c.PhaseAsync("Bronze", "WITHDRAWN");
        await c.CorrectAsync(first: false);
        await c.ExpectAsync("Bronze", "WITHDRAWN", "WITHDRAWN");
    });

    /// <summary>Migration 0305 (the user: "Yes."): a certificate still active or suspended under a higher one is UPGRADED at once.</summary>
    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task A_certificate_still_standing_under_a_higher_one_is_upgraded_at_once(string lower, string higher) => RunAsync(async c =>
    {
        foreach (var phase in new[] { "ACTIVE", "SUSPENDED" })
        {
            await c.ClearAsync();
            await c.CertifyAsync(lower, phase, Ago(20));
            await c.CertifyAsync(higher, "ACTIVE", Ago(5));
            for (var run = 0; run < 2; run++)
            {
                await c.UpgradeNowAsync();
                await c.ExpectAsync(lower, "UPGRADED", "UPGRADED");
                await c.ExpectAsync(higher, "ACTIVE", "ACTIVE");
                Assert.Equal(phase + ">UPGRADED", await c.HistoryAsync(lower));
                Assert.Equal("", await c.HistoryAsync(higher));
            }
            Assert.Equal((true, true), await c.BenefitsAsync());
        }
    });

    /// <summary>Not touched by 0305: over before the upgrade, expired, withdrawn, and a level certified after the higher one.</summary>
    [Theory]
    [MemberData(nameof(Upgrades))]
    public Task Only_certificates_upgraded_in_time_change(string lower, string higher) => RunAsync(async c =>
    {
        foreach (var (phase, months) in new[] { ("ACTIVE", 70), ("EXPIRED", 70), ("WITHDRAWN", 20), ("ACTIVE", 1) })
        {
            await c.ClearAsync();
            await c.CertifyAsync(lower, phase, Ago(months));
            await c.CertifyAsync(higher, "ACTIVE", Ago(5));
            await c.UpgradeNowAsync();
            await c.ExpectAsync(lower, phase, months == 70 ? "EXPIRED" : phase);
            await c.ExpectAsync(higher, "ACTIVE", "ACTIVE");
        }
    });

    private static async Task RunAsync(Func<Case, Task> work)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var prefix = new SqlConnectionStringBuilder(cs).InitialCatalog.Replace("ZEDCS_V2_LIVE", "", StringComparison.Ordinal);
        await Assert.ThrowsAsync<RollbackException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async tx =>
        {
            await tx.ExecuteSqlAsync("""
                UPDATE dbo.SectionTypes SET ValidityMonths = 60 WHERE IsCertificationLevel = 1;
                INSERT dbo.Users (UserId, UserName, RoleId, IsActive) VALUES (@Unit, 'Status test', 5, 1);
                INSERT dbo.Msme (ZedId, PUnitName, EmailId, PlantIdNo) VALUES (@Unit, 'Status test', 'unit@example.invalid', '900000');
                INSERT dbo.MsmeBasicInformation (ZedId, IsEligibleForBenefits, IsEligibleForFinancial) VALUES (@Unit, 1, 1);
                """, new { Unit });
            await work(new Case(tx, prefix));
            throw new RollbackException();
        }));
    }

    private sealed class Case(ISqlExecutor db, string prefix)
    {
        /// <summary>A certificate as the final submit leaves it (Bronze at the desktop, 6; the others after their visit, 16).</summary>
        public Task CertifyAsync(string level, string phase, DateTime on, string copy = "") => db.ExecuteSqlAsync("""
            INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationStatusDate, CertificationPhase, DaCertificateNo, SaCertificateNo, QrCodeSeqNo)
            VALUES (@Z, @level, CASE WHEN @level = 'Bronze' THEN 6 ELSE 16 END, @on, @phase, 'T-1', CASE WHEN @level = 'Bronze' THEN NULL ELSE 'T-1' END, CONCAT('TQR', @level));
            """, new { Z = Unit + copy, level, on, phase });

        /// <summary>The agency's final submit after the visit (the case is created at status 15 the first time).</summary>
        public async Task SubmitAsync(string level)
        {
            await db.ExecuteSqlAsync("""
                IF NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level)
                    INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationStatusDate, CertificationPhase) VALUES (@Unit, @level, 15, GETDATE(), 'PENDING');
                """, new { Unit, level });
            await db.ExecuteProcAsync("SP_V4_RA_FINAL_SUBMIT", new { UserId = "T", ZedId = Unit, CertificationType = level, QrCodeSeqNo = "001" });
        }

        public Task JobAsync() => db.ExecuteProcAsync("SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED");
        public Task MoveAsync(string level, DateTime on) => db.ExecuteSqlAsync(
            "UPDATE dbo.MsmeCertifications SET CertificationStatusDate = @on WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level, on });
        public Task PhaseAsync(string level, string phase) => db.ExecuteSqlAsync(
            "UPDATE dbo.MsmeCertifications SET CertificationPhase = @phase WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level, phase });
        public Task RejectSurveillanceAsync(string level) => db.ExecuteSqlAsync(
            $"EXEC [{prefix}ZED_SURVEILLANCE].dbo.SP_MONITORING_REJECT_FINAL_SUBMIT @UserId = 'T', @ZedId = @Unit, @CertificationType = @level;", new { Unit, level });

        public sealed record Flags(bool? Benefits, bool? Financial, int Recertification);
        private async Task<Flags> FlagsAsync() => (await db.QuerySqlAsync<Flags>(
            "SELECT CAST(IsEligibleForBenefits AS bit) AS Benefits, CAST(IsEligibleForFinancial AS bit) AS Financial, CAST(ISNULL(ReCertification, 0) AS int) AS Recertification FROM dbo.MsmeBasicInformation WHERE ZedId = @Unit;", new { Unit })).Single();
        public async Task<(bool, bool)> BenefitsAsync() { var f = await FlagsAsync(); return (f.Benefits == true, f.Financial == true); }
        public async Task<int> RecertificationAsync() => (await FlagsAsync()).Recertification;

        public async Task<string?> DecisionAsync(string level) => (await db.QuerySqlAsync<string?>(
            $"SELECT {CertificateValidity.StatusSql} FROM dbo.MsmeCertifications C WHERE C.ZedId = @Unit AND C.Certification = @level;", new { Unit, level })).Single();
        public async Task<string> HistoryAsync(string level) => string.Join(",", await db.QuerySqlAsync<string>(
            "SELECT CONCAT(OldPhase, '>', NewPhase) FROM dbo.CertificationPhaseChangeHistory WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level }));

        /// <summary>The record's phase, and the one status every screen shows: My Documents (as the dashboard), the staff list; the QR page's procedure.</summary>
        public async Task ExpectAsync(string level, string phase, string shown, string copy = "")
        {
            var own = (await db.QuerySqlAsync<string?>("SELECT CertificationPhase FROM dbo.MsmeCertifications WHERE ZedId = @Z AND Certification = @level;", new { Z = Unit + copy, level })).Single();
            Assert.Equal(phase, own);
            var document = (await MsmeDocumentDates.CertifiedAsync(db, Unit, NullLogger.Instance, default)).Single(d => (string?)d["Level"] == level);
            Assert.Equal(shown, document["Status"]);
            if (copy.Length > 0) return;
            var row = (await db.QueryProcAsync<ListRow>("SP_DASHBOARD_REGISTERED_MSME", new { ZedId = Unit, Status = "Zed Id", RoleId = "1" })).Single(r => r.Certification == level);
            Assert.Equal(phase, row.CertificationPhase);
            var qr = (await db.QuerySqlAsync<string>("SELECT QrCodeSeqNo FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level })).Single();
            Assert.Equal(phase, (await db.QueryProcAsync<ListRow>("SP_VERIFY_QR_CODE", new { QrCodeNo = qr, CertificationType = level })).Single().CertificationPhase);
        }

        public sealed class ListRow { public string? Certification { get; init; } public string? CertificationPhase { get; init; } }

        /// <summary>The script's own correction; the first run without the mark an earlier deployment left on this database.</summary>
        public async Task CorrectAsync(bool first)
        {
            if (first)
                await db.ExecuteSqlAsync("""
                    IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0 AND name = N'V4_0299_UpgradedStatus')
                        EXEC sys.sp_dropextendedproperty @name = N'V4_0299_UpgradedStatus', @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';
                    """);
            var script = await ScriptAsync("0299_certificate_status_upgraded.sql");
            var from = script.IndexOf("IF DB_NAME() LIKE N'%ZEDCS_V2_LIVE'\n    EXEC sys.sp_executesql", StringComparison.Ordinal);
            Assert.True(from > 0);
            await db.ExecuteSqlAsync(script[from..script.LastIndexOf("GO\n", StringComparison.Ordinal)]);
        }

        /// <summary>Migration 0305's records part, from the script itself.</summary>
        public async Task UpgradeNowAsync() =>
            await db.ExecuteSqlAsync((await ScriptAsync("0305_upgraded_certificates_now.sql")).Split("\nGO\n").Single(b => b.Contains("UPDATE C SET", StringComparison.Ordinal)));

        public Task ClearAsync() => db.ExecuteSqlAsync("DELETE FROM dbo.MsmeCertifications WHERE ZedId = @Unit; DELETE FROM dbo.CertificationPhaseChangeHistory WHERE ZedId = @Unit;", new { Unit });

        private static async Task<string> ScriptAsync(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "migrations"))) dir = dir.Parent;
            return (await File.ReadAllTextAsync(Path.Combine(dir!.FullName, "database", "migrations", file))).Replace("\r\n", "\n", StringComparison.Ordinal);
        }
    }
}
