using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Payments;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Staff.Dashboard;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-23 (the user: an Admin switch for the GSTIN check): what is still checked, and how the GSTIN is marked, while it is off.</summary>
public sealed class GstinCheckSwitchTests
{
    private readonly FakeSql _sql = new();
    private readonly FakeHttp _protean = new() { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"Status\":\"S\"}") } };

    private Task<GstinResult> Verify(string? setting, string gstin, params string[] pans)
    {
        _sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            setting is null ? [] : [new PortalSettings.SettingRow(GstinCheckSwitch.EnabledKey, setting)];
        _sql.Queries[GstState.Sql] = _ => [Activator.CreateInstance(typeof(GstState).GetNestedType("Row", System.Reflection.BindingFlags.NonPublic)!, "9", "UTTAR PRADESH")!];
        _sql.Queries[ProteanGstinVerifier.PanSql] = _ => pans;
        _sql.Procs["SP_MSME_VALIDATE_GSTIN_PROTEAN"] = args => FakeSql.Sets([new { StatusCode = FakeSql.Arg(args, "Status") as string == "S" ? 1 : 0, StatusMessage = "x" }]);
        return new ProteanGstinVerifier(new HttpClient(new FakeHttp.Handler(_protean)), _sql, new PortalSettings(_sql, NullLogger<PortalSettings>.Instance),
            Options.Create(new ProteanGstinOptions { Url = "https://protean.example.test/gstin", UserId = "u", Password = "p" }),
            NullLogger<ProteanGstinVerifier>.Instance).VerifyAsync("ZEDM000001", "Silver", gstin, CancellationToken.None);
    }

    [Fact]
    public async Task Off_accepts_the_units_own_gstin_without_protean_and_records_it_as_not_verified()
    {
        var r = await Verify("false", "09ABCDE1234F1Z5", "ABCDE1234F");

        Assert.Equal(new GstinResult(true, ProteanGstinVerifier.AcceptedUnchecked), r);
        Assert.Empty(_protean.Requests);
        var row = Assert.Single(_sql.Calls, c => c.Name == "SP_MSME_VALIDATE_GSTIN_PROTEAN").Args;
        Assert.Equal(UncheckedGstins.Code, FakeSql.Arg(row, "ErrorCode"));
        Assert.Equal(UncheckedGstins.Reason, FakeSql.Arg(row, "Reason"));
        Assert.NotEqual("S", FakeSql.Arg(row, "Status"));
    }

    [Theory]
    [InlineData("27ABCDE1234F1Z5", "ABCDE1234F")]
    [InlineData("09ABCDE1234F1Z5", "ZZZZZ9999Z")]
    [InlineData("09ABCDE1234F1Z5", null)]
    public async Task Off_still_refuses_another_state_or_another_or_unknown_pan(string gstin, string? pan)
    {
        var r = await Verify("false", gstin, pan is null ? [] : [pan]);

        Assert.False(r.Valid);
        Assert.DoesNotContain(_sql.Calls, c => c.Name == "SP_MSME_VALIDATE_GSTIN_PROTEAN");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    public async Task On_asks_protean(string? setting)
    {
        Assert.True((await Verify(setting, "09ABCDE1234F1Z5")).Valid);
        Assert.Single(_protean.Requests);
    }

    [Fact]
    public void Only_payments_made_since_the_unchecked_answer_are_marked()
    {
        var since = new DateTime(2026, 12, 24, 10, 0, 0);
        PaymentsReceivedList.Row Paid(string gstin, DateTime on) => new(1, "ZEDM000001", "Silver", null, on, null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, null, gstin, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        var rows = PaymentsReceivedList.MarkUnverified(
            [Paid("09ABCDE1234F1Z5", since.AddMinutes(2)), Paid("09ABCDE1234F1Z5", since.AddDays(-9)), Paid("09ABCDE1234F2Z4", since.AddDays(1))],
            new Dictionary<(string ZedId, string Gstin), DateTime> { [UncheckedGstins.Key("zedm000001", "09ABCDE1234F1Z5 ")] = since });
        Assert.Equal([true, false, false], rows.Select(r => r.GstinUnverified));
    }

    private sealed class Undo : Exception;

    /// <summary>
    /// On a real database (ZED_TEST_SQL), undone at the end: with the check off a unit's GSTIN is kept as not verified and found so,
    /// and no longer once Protean has confirmed it.
    /// </summary>
    [Fact]
    public async Task The_mark_is_kept_and_goes_with_a_confirmation_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        const string id = "ZEDTESTGST01", gstin = "09ABCDE1234F1Z5";
        await Assert.ThrowsAsync<Undo>(() => new SqlExecutor(cs).InTransactionAsync<int>(async db =>
        {
            await db.ExecuteSqlAsync("INSERT INTO dbo.MsmeBasicInformation (ZedId, PanNo) VALUES (@id, 'abcde1234f');", new { id });
            var settings = new PortalSettings(db, NullLogger<PortalSettings>.Instance);
            await settings.SetAsync(GstinCheckSwitch.EnabledKey, "false", "TEST");
            var r = await new ProteanGstinVerifier(new HttpClient(new FakeHttp.Handler(_protean)), db, settings, Options.Create(new ProteanGstinOptions()),
                NullLogger<ProteanGstinVerifier>.Instance).VerifyAsync(id, "Silver", gstin, CancellationToken.None);
            Assert.True(r.Valid);
            Assert.True((await UncheckedGstins.LoadAsync(db, NullLogger.Instance, default)).TryGetValue(UncheckedGstins.Key(id, gstin), out var since));
            Assert.True(since > new DateTime(2026, 1, 1));

            await db.ExecuteSqlAsync("INSERT INTO dbo.GstDetails_Protean (ZedId, GSTIN, Status, ValidationMessage) VALUES (@id, @gstin, 'S', 'Your Unit Details are Matched');", new { id, gstin });
            Assert.False((await UncheckedGstins.LoadAsync(db, NullLogger.Instance, default)).ContainsKey(UncheckedGstins.Key(id, gstin)));
            throw new Undo();
        }));
    }
}
