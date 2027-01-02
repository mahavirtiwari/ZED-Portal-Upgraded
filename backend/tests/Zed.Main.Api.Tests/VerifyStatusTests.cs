using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Documents;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-18 (the user: the QR verification page shows the correct information, and the reason of a suspension or withdrawal):
/// the record's own days and status besides SP_VERIFY_QR_CODE's row.
/// </summary>
public sealed class VerifyStatusTests : IDisposable
{
    private readonly TestHost _host = new();

    public VerifyStatusTests()
    {
        _host.Sql.Procs["SP_VERIFY_QR_CODE"] = args => FakeSql.Arg(args, "QrCodeNo") == "Q1abc" && FakeSql.Arg(args, "CertificationType") is "Bronze" or "Silver" or "ZEDX"
            ? FakeSql.Sets([new Dictionary<string, object?>
            {
                ["EnterpriseName"] = "ACME", ["CertificateNo"] = "16122026_M000041", ["DateOfCertification"] = "December 16, 2026",
                ["DateOfExpiry"] = "December 16, 2031", ["CertificationPhase"] = "ACTIVE", ["MobileNo"] = "9999999999",
                ["SurveillanceCompletionDate"] = null, ["OldSurveillanceDate"] = null,
            }])
            : FakeSql.Sets([]);
        // Production's settings (2026-12-18): 60 months, surveillance at 1 month then every 20 months, two rounds.
        _host.Sql.Queries[CertificationLevels.Sql] = _ =>
            new[] { "Bronze", "Silver", "Gold", "ZEDX" }.Select((c, i) => new CertificationLevel(c, c == "ZEDX" ? "ZED-X" : c, (i + 1) * 10, null, null, null, true,
                "Site", 60, true, c == "Bronze" ? 1 : 20, "{DDMMYYYY}_{ZEDNO}", null, null, null, SurveillanceCount: 2, SurveillanceIntervalMonths: 20)).ToArray();
    }

    public void Dispose() => _host.Dispose();

    private void Record(string zedId, DateTime certifiedOn, string phase, string? restrictMail = null) =>
        _host.Sql.Queries[VerifyController.RecordSql] = _ => [new { ZedId = zedId, CertifiedOn = certifiedOn, Phase = phase, RestrictMail = restrictMail }];

    private async Task<JsonElement> Verify(string type = "BC")
    {
        var r = await _host.CreateClient().GetAsync($"/api/verify/{type}/Q1abc");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task An_active_certificate_has_its_own_last_day_and_the_schedule_rounds()
    {
        Record("ZEDM000041", new DateTime(2026, 12, 16, 10, 30, 0), "ACTIVE");
        var json = await Verify();
        Assert.Equal("2026-12-16", json.GetProperty("certifiedOn").GetString());
        Assert.Equal("2031-12-16", json.GetProperty("validUpto").GetString());
        Assert.Equal("ACTIVE", json.GetProperty("status").GetProperty("code").GetString());
        var rounds = json.GetProperty("surveillance").EnumerateArray().Select(r => (r.GetProperty("round").GetInt32(), r.GetProperty("due").GetString())).ToList();
        Assert.Equal([(1, "2027-01-16"), (2, "2028-09-16")], rounds);
        Assert.False(json.GetProperty("details").TryGetProperty("MobileNo", out _));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("renewal").ValueKind);
    }

    [Fact]
    public async Task A_suspension_gives_the_reason_recorded_with_it()
    {
        Record("ZEDM000041", new DateTime(2026, 12, 16), "SUSPENDED");
        _host.Sql.Queries[VerifyController.ReasonSql] = args => FakeSql.Arg(args, "Phase") == "SUSPENDED" && FakeSql.Arg(args, "ZedId") == "ZEDM000041"
            ? [new { Reason = "Surveillance 1 was due by 16 January 2027 and was not applied for.", ChangeDate = new DateTime(2027, 2, 16, 1, 45, 0) }]
            : [];
        var status = (await Verify()).GetProperty("status");
        Assert.Equal("SUSPENDED", status.GetProperty("code").GetString());
        Assert.Equal("2027-02-16", status.GetProperty("since").GetString());
        Assert.Equal("Surveillance 1 was due by 16 January 2027 and was not applied for.", status.GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData("ACTIVE", "SHIFTED")]
    [InlineData("SUSPENDED", "SHIFTED")]
    [InlineData("WITHDRAWN", "WITHDRAWN")]
    public async Task A_unit_that_has_shifted_reads_shifted(string phase, string code)
    {
        // 2027-01-02 (the user on rules 103 / 110): a certificate belongs to the place that was assessed.
        Record("ZEDM000041", new DateTime(2026, 12, 16), phase);
        _host.Sql.Queries[VerifyController.ShiftedSql] = args => FakeSql.Arg(args, "Unit") == "ZEDM000041" ? [new DateTime(2027, 1, 2, 10, 0, 0)] : [];
        var status = (await Verify()).GetProperty("status");
        Assert.Equal(code, status.GetProperty("code").GetString());
        if (code == "SHIFTED") Assert.Equal("2027-01-02", status.GetProperty("since").GetString());
    }

    [Fact]
    public async Task A_withdrawal_without_a_recorded_reason_gives_the_day_and_round_of_its_mail()
    {
        Record("ZEDM000041", new DateTime(2026, 12, 16), "WITHDRAWN");
        _host.Sql.Queries[VerifyController.MailSql] = args => FakeSql.Arg(args, "Type1") == "WITHDRAWAL" && FakeSql.Arg(args, "Type2") == "WITHDRAWN"
            ? [new { CreatedDate = new DateTime(2027, 4, 21), SurveillanceNo = 1 }]
            : [];
        var status = (await Verify()).GetProperty("status");
        Assert.Equal("WITHDRAWN", status.GetProperty("code").GetString());
        Assert.Equal("2027-04-21", status.GetProperty("since").GetString());
        Assert.Equal(1, status.GetProperty("round").GetInt32());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("reason").ValueKind);
    }

    [Fact]
    public async Task A_certificate_past_its_last_day_is_expired_even_before_the_job_runs()
    {
        Record("ZEDM000041", new DateTime(2020, 1, 10), "ACTIVE");
        var status = (await Verify()).GetProperty("status");
        Assert.Equal("EXPIRED", status.GetProperty("code").GetString());
        Assert.Equal("2025-01-10", status.GetProperty("since").GetString());
    }

    /// <summary>2026-12-29 (the user's rule 31): upgraded before its expiry shows upgraded, not expired, once its own last day passed.</summary>
    [Theory]
    [InlineData("UPGRADED")]
    [InlineData("Gold Certified")]
    public async Task An_upgraded_certificate_past_its_own_last_day_still_shows_upgraded(string phase)
    {
        Record("ZEDM000041", new DateTime(2019, 1, 5), phase, "Gold Certified");
        var status = (await Verify("SC")).GetProperty("status");
        Assert.Equal("UPGRADED", status.GetProperty("code").GetString());
        Assert.Equal("Gold", status.GetProperty("upgradedTo").GetString());
    }

    [Fact]
    public async Task An_upgraded_certificate_names_the_higher_level_and_its_day()
    {
        Record("ZEDM000041", new DateTime(2026, 1, 5), "UPGRADED", "Gold Certified");
        _host.Sql.Queries[VerifyController.LevelRecordsSql] = args => FakeSql.Arg(args, "Certification") == "Gold"
            ? [new { ZedId = "ZEDM000041", CertificationStatus = 16, CertificationStatusDate = new DateTime(2027, 11, 2), CertificateNo = "02112027_41" }]
            : [];
        var status = (await Verify("SC")).GetProperty("status");
        Assert.Equal("UPGRADED", status.GetProperty("code").GetString());
        Assert.Equal("Gold", status.GetProperty("upgradedTo").GetString());
        Assert.Equal("2027-11-02", status.GetProperty("since").GetString());
    }

    [Fact]
    public async Task A_certificate_kept_while_its_level_is_renewed_shows_the_renewal()
    {
        Record("ZEDM000041_R_44", new DateTime(2026, 12, 16), "ACTIVE");
        _host.Sql.Queries[VerifyController.LevelRecordsSql] = args => FakeSql.Arg(args, "Unit") == "ZEDM000041" && FakeSql.Arg(args, "Certification") == "Bronze"
            ? [new { ZedId = "ZEDM000041", CertificationStatus = 6, CertificationStatusDate = new DateTime(2031, 10, 1), CertificateNo = "01102031_41" },
               new { ZedId = "ZEDM000041_R_44", CertificationStatus = 6, CertificationStatusDate = new DateTime(2026, 12, 16), CertificateNo = "16122026_M000041" }]
            : [];
        var renewal = (await Verify()).GetProperty("renewal");
        Assert.True(renewal.GetProperty("certified").GetBoolean());
        Assert.Equal("01102031_41", renewal.GetProperty("certificateNo").GetString());
        Assert.Equal("2031-10-01", renewal.GetProperty("certifiedOn").GetString());
    }

    [Fact]
    public async Task An_old_zedx_qr_code_printed_as_gold_finds_its_certificate()
    {
        Record("ZEDM000041", new DateTime(2026, 12, 16), "ACTIVE");
        _host.Sql.Queries[VerifyController.LevelsOfCodeSql] = _ => ["ZEDX"];
        var json = await Verify("GC");
        Assert.Equal("ZEDX", json.GetProperty("certification").GetString());
        Assert.Equal(2, _host.Sql.Calls.Count(c => c.Name == "SP_VERIFY_QR_CODE"));
    }
}
