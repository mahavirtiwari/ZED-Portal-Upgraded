using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user's rule 18): "If they have not paid in the defined time period, application will be suspended, and the last
/// limit it will be withdrawn. If he applied on last date, give him 30 or 60 days ... If applicant has not completed first
/// surveillance, there will be no option for second surveillance. Automatically the certificate will be withdrawn and he has to
/// apply for the recertification." SP_V4_LEVEL_SURVEILLANCE_SCHEDULE and SP_MONITORING_REJECT_FINAL_SUBMIT with migration 0297, on
/// the real procedures (ZED_TEST_SQL, a local copy; rolled back).
/// </summary>
[Collection("NC procedures")]
public sealed class SurveillanceWithdrawalDbTests
{
    private const string ZedId = "ZEDMWDRAW1";
    private static readonly DateTime Certified = new(2025, 1, 1);
    /// <summary>First due after 20 months, 1 month to the suspension, 30 days to the withdrawal.</summary>
    private static readonly DateTime Suspended = new(2026, 10, 1), LastDay = new(2026, 10, 31), SecondDue = new(2028, 5, 1);

    public static TheoryData<string> Levels() => ["Bronze", "Silver", "Gold", "ZEDX"];

    [Theory]
    [MemberData(nameof(Levels))]
    public async Task Not_paid_is_suspended_then_withdrawn_after_the_last_day_with_recertification(string level)
    {
        await using var c = await Case.OpenAsync(level);
        if (c is null) return;
        await c.RunAsync(Suspended.AddDays(-1));
        Assert.Equal("ACTIVE", await c.PhaseAsync());
        await c.RunAsync(Suspended);
        Assert.Equal("SUSPENDED", await c.PhaseAsync());
        await c.RunAsync(LastDay);
        Assert.Equal("SUSPENDED", await c.PhaseAsync());   // the last day is still the unit's
        Assert.Equal(0, (await c.RecertificationAsync()).Item1);
        await c.RunAsync(LastDay.AddDays(1));
        Assert.Equal("WITHDRAWN", await c.PhaseAsync());
        Assert.Equal((1, level), await c.RecertificationAsync());
        // No second surveillance on a withdrawn certificate.
        await c.RunAsync(SecondDue);
        Assert.Equal((1, "WITHDRAWN"), (await c.RoundAsync(), await c.PhaseAsync()));
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public async Task Paid_on_the_last_day_goes_on_and_the_second_opens_only_after_the_first(string level)
    {
        await using var c = await Case.OpenAsync(level);
        if (c is null) return;
        await c.RunAsync(Suspended);
        await c.PayAsync(status: 13);
        await c.RunAsync(LastDay.AddDays(1));
        await c.RunAsync(SecondDue);
        Assert.Equal((1, "SUSPENDED"), (await c.RoundAsync(), await c.PhaseAsync()));
        await c.CompleteAsync();
        await c.RunAsync(SecondDue);
        Assert.Equal(2, await c.RoundAsync());
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public async Task A_rejected_surveillance_withdraws_the_certificate_and_opens_recertification(string level)
    {
        await using var c = await Case.OpenAsync(level);
        if (c is null) return;
        await c.RunAsync(Suspended.AddDays(-1));
        await c.PayAsync(status: 17);
        await c.RejectAsync();
        Assert.Equal("WITHDRAWN", await c.PhaseAsync());
        Assert.Equal((1, level), await c.RecertificationAsync());
    }

    /// <summary>Rule 23 (the user: "It is correct. Hope you tested the same also."): the fee can be paid only from the notice to the last
    /// day, not on a withdrawn or expired certificate and not twice (the checks of the payment page and of every payment step).</summary>
    [Theory]
    [MemberData(nameof(Levels))]
    public async Task The_fee_can_be_paid_only_while_the_surveillance_is_due(string level)
    {
        await using var c = await Case.OpenAsync(level, opened: false);
        if (c is null) return;
        await c.RunAsync(new DateTime(2026, 5, 1));    // due 1 Sep 2026, noticed 3 months before
        Assert.False(await c.CanPayAsync(), "paid too early");
        await c.RunAsync(new DateTime(2026, 6, 1));
        Assert.True(await c.CanPayAsync(), "not open after the notice");
        await c.RunAsync(new DateTime(2026, 7, 1));    // the reminder
        await c.RunAsync(Suspended);
        Assert.Equal("SUSPENDED", await c.PhaseAsync());
        Assert.True(await c.CanPayAsync(), "not open while suspended");
        await c.RunAsync(LastDay);
        Assert.True(await c.CanPayAsync(), "not open on the last day");
        await c.PhaseAsync("EXPIRED", DateTime.Today.AddMonths(-61));    // the validity (60 months) is over
        Assert.False(await c.CanPayAsync(), "open on an expired certificate");
        await c.PhaseAsync("SUSPENDED", Certified);
        await c.PaidAsync(true);
        Assert.False(await c.CanPayAsync(), "paid twice");
        await c.PaidAsync(false);
        await c.RunAsync(LastDay.AddDays(1));
        Assert.Equal("WITHDRAWN", await c.PhaseAsync());
        Assert.False(await c.CanPayAsync(), "open on a withdrawn certificate");
    }

    /// <summary>2026-12-29 (0302): Bronze's suspension switched on from "Never" with the page's own statement. A unit that had applied
    /// stays certified; one that applies afterwards is suspended, then withdrawn.</summary>
    [Theory]
    [InlineData(-1, "ACTIVE", "ACTIVE")]
    [InlineData(1, "SUSPENDED", "WITHDRAWN")]
    public async Task A_suspension_switched_on_is_for_units_that_apply_afterwards(int appliedMinutesAfter, string afterDue, string afterLastDay)
    {
        await using var c = await Case.OpenAsync("Bronze");
        if (c is null) return;
        await c.SwitchSuspensionOnAsync(appliedMinutesAfter);
        await c.RunAsync(Suspended);
        Assert.Equal(afterDue, await c.PhaseAsync());
        await c.RunAsync(LastDay.AddDays(1));
        Assert.Equal(afterLastDay, await c.PhaseAsync());
    }

    private sealed class Case(SqlConnection conn, SqlTransaction tx, string level, string surv) : IAsyncDisposable
    {
        public static async Task<Case?> OpenAsync(string level, bool opened = true)
        {
            if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
            var conn = new SqlConnection(cs);
            await conn.OpenAsync();
            var tx = conn.BeginTransaction();
            var c = new Case(conn, tx, level, conn.Database.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal));
            await c.Exec("""
                UPDATE dbo.SectionTypes SET SurveillanceEnabled = 1, FirstSurveillanceMonths = 20, SurveillanceIntervalMonths = 20, SurveillanceCount = 2, SurveillanceNoticeMonths = 3,
                    SurveillanceReminders = 1, SurveillanceReminderEveryMonths = 1, SurveillanceSuspendAfterMonths = 1, SurveillanceWithdrawAfterDays = 30, SurveillanceAutoApply = 0,
                    SurveillanceSuspendRounds = NULL, SurveillanceScheduleFrom = '20250101', ValidityMonths = 60 WHERE SectionType = @level;
                UPDATE dbo.SectionTypes SET SurveillanceEnabled = 0 WHERE SectionType <> @level;
                INSERT dbo.Msme (ZedId, PUnitName, EmailId) VALUES (@ZedId, 'Test unit', 'unit@example.invalid');
                INSERT dbo.MsmeBasicInformation (ZedId) VALUES (@ZedId);
                INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationStatusDate, CertificationPhase, DaCertificateNo, SaCertificateNo, EnableSurveillance1, AutoMailSend)
                VALUES (@ZedId, @level, CASE WHEN @level = 'Bronze' THEN 6 ELSE 16 END, @Certified, 'ACTIVE', 'T-1', 'T-1', 1, 2);
                """);
            if (!opened) await c.Exec("UPDATE dbo.MsmeCertifications SET EnableSurveillance1 = NULL, AutoMailSend = NULL WHERE ZedId = @ZedId;");
            return c;
        }

        private Task Exec(string sql, object? args = null) => conn.ExecuteAsync(sql, args ?? new { ZedId, level, Certified }, tx);

        public Task RunAsync(DateTime day) => conn.ExecuteAsync("dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE", new { Today = day, Level = level }, tx, commandType: CommandType.StoredProcedure);
        public Task PayAsync(int status) => Exec($"""
            UPDATE dbo.Msme SET [IsSur{level}PaymentDone] = 1 WHERE ZedId = @ZedId;
            INSERT [{surv}].dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationStatusDate) VALUES (@ZedId, @level, {status}, GETDATE());
            """);
        public Task CompleteAsync() => Exec($"UPDATE [{surv}].dbo.MsmeCertifications SET CertificationStatus = 16 WHERE ZedId = @ZedId; UPDATE dbo.MsmeCertifications SET CertificationPhase = 'ACTIVE' WHERE ZedId = @ZedId;");
        public Task RejectAsync() => conn.ExecuteAsync($"[{surv}].dbo.SP_MONITORING_REJECT_FINAL_SUBMIT", new { UserId = "T", ZedId, CertificationType = level }, tx, commandType: CommandType.StoredProcedure);
        public Task<string?> PhaseAsync() => conn.QuerySingleAsync<string?>("SELECT CertificationPhase FROM dbo.MsmeCertifications WHERE ZedId = @ZedId", new { ZedId }, tx);
        public Task PhaseAsync(string phase, DateTime certified) => conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CertificationPhase = @phase, CertificationStatusDate = @certified WHERE ZedId = @ZedId", new { ZedId, phase, certified }, tx);
        public Task PaidAsync(bool paid) => conn.ExecuteAsync($"UPDATE dbo.Msme SET [IsSur{level}PaymentDone] = @paid WHERE ZedId = @ZedId", new { ZedId, paid }, tx);

        public async Task SwitchSuspensionOnAsync(int appliedMinutesAfter)
        {
            var clause = System.Text.RegularExpressions.Regex.Match(Zed.Portal.Features.CertLevels.CertificationLevelsController.UpdateSql, "SurveillanceSuspendFrom = CASE .*? END").Value;
            Assert.NotEmpty(clause);
            await Exec("UPDATE dbo.SectionTypes SET SurveillanceSuspendFrom = NULL, SurveillanceSuspendRounds = 0 WHERE SectionType = @level;");
            await conn.ExecuteAsync($"UPDATE dbo.SectionTypes SET {clause}, SurveillanceSuspendRounds = @SurveillanceSuspendRounds WHERE SectionType = @level;",
                new { level, SurveillanceSuspendRounds = (int?)null }, tx);
            await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CreatedDate = DATEADD(MINUTE, @m, (SELECT SurveillanceSuspendFrom FROM dbo.SectionTypes WHERE SectionType = @level)) WHERE ZedId = @ZedId;",
                new { m = appliedMinutesAfter, level, ZedId }, tx);
        }

        /// <summary>SurveillancePaymentController.EligibleAsync on the real procedures.</summary>
        public async Task<bool> CanPayAsync()
        {
            if (Zed.Portal.Features.Payments.LevelSurveillance.IsV4(level))
                return Zed.Portal.Features.Payments.LevelSurveillance.PaymentOpen(await conn.QueryFirstOrDefaultAsync<Zed.Portal.Features.Payments.LevelSurveillance.StatusRow>(
                    Zed.Portal.Features.Payments.LevelSurveillance.StatusSql(level), new { ZedId, Level = level }, tx));
            async Task<string?> FirstAsync(string proc, object args, string column)
            {
                using var sets = await conn.QueryMultipleAsync("dbo." + proc, args, tx, commandType: CommandType.StoredProcedure);
                return (await sets.ReadAsync()).Select(r => (IDictionary<string, object?>)r).FirstOrDefault()?[column]?.ToString();
            }
            return await FirstAsync("SP_MSME_GET_DETAILS", new { ZedId }, level + "DashboardSurStatus") == "1"
                && await FirstAsync("SP_SURVEILLANCE_MSME_GET_PAYMENT_STATUS", new { ZedId, Certification = level }, "PaymentStatus") == "1";
        }

        public Task<int> RoundAsync() => conn.QuerySingleAsync<int>("SELECT CAST(EnableSurveillance1 AS int) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId", new { ZedId }, tx);
        public Task<(int, string?)> RecertificationAsync() => conn.QuerySingleAsync<(int, string?)>(
            "SELECT CAST(ISNULL(ReCertification, 0) AS int), ReCertificationLevel FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId", new { ZedId }, tx);

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync();
            await conn.DisposeAsync();
        }
    }
}
