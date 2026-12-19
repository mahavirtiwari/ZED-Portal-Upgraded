using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// The app sign-in token (finding C1): issued by the logins as <c>appToken</c>, sent back in X-Zed-App-Token, checked by
/// <see cref="DeviceBoundAttribute"/> against the user the action acts on (finding H1), per app in Off / Monitor / Enforce.
/// </summary>
public sealed class AppTokenTests : IDisposable
{
    internal static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private const string UnitA = "ZEDMSME000001";
    private const string UnitB = "ZEDMSME000002";
    private const string Expired = "Your sign-in has expired. Please sign in again.";

    private readonly MobileTestHost _host = new();

    public AppTokenTests() => _host.Settings["Mobile:AppTokenKey"] = Key;

    public void Dispose() => _host.Dispose();

    private AppTokens Tokens => _host.Services.GetRequiredService<AppTokens>();

    private async Task<(JsonElement Body, HttpResponseMessage Response)> Post(string path, string json, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (token is not null) request.Headers.Add(AppTokens.Header, token);
        var r = await _host.CreateClient().SendAsync(request);
        return (JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement, r);
    }

    private static void AssertExpired(JsonElement e)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(Expired, e.GetProperty("errorMessage").GetString());
    }

    /// <summary>An <see cref="AppTokens"/> outside a host: its own cache, so the session stamp is read again.</summary>
    private static AppTokens Standalone(FakeSql sql, string? key = null, PortalSystem system = PortalSystem.Main, TimeProvider? time = null,
        IDataProtectionProvider? protection = null, int days = 30) =>
        new(Options.Create(new MobileOptions { AppTokenKey = key, AppTokenDays = days }), protection ?? new EphemeralDataProtectionProvider(), sql,
            new MemoryCache(new MemoryCacheOptions()), NullLogger<AppTokens>.Instance, new PortalHost(system), time);

    private sealed class Shifted(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => TimeProvider.System.GetUtcNow() + by;
    }

    // ---------------------------------------------------------------- Login

    [Fact]
    public async Task Msme_login_answers_a_token_for_the_user_and_unit()
    {
        _host.Sql.Procs["SP_APP_MSME_CHECK_LOGIN"] = _ => FakeSql.Sets(
            [new Dictionary<string, object?> { ["UserId"] = UnitA, ["Password"] = "Right#Pass1", ["RoleId"] = 5 }],
            [new { ZedId = UnitA, MsmeId = "11" }], [new { EnterpriseName = "Acme" }], [new { BronzeStatus = 1 }]);
        var (e, _) = await Post("/Msme/Login", $"{{\"userName\":\"{UnitA}\",\"password\":\"Right#Pass1\"}}");

        Assert.Equal("1", e.GetProperty("status").GetString());
        var token = Tokens.Read(e.GetProperty("appToken").GetString());
        Assert.NotNull(token);
        Assert.Equal(MobileApps.Msme, token.App);
        Assert.Equal(UnitA, token.User);
        Assert.Equal(UnitA, token.Unit);
        Assert.Equal("Main", token.System);
        Assert.InRange(token.ExpiresAt - token.IssuedAt, TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1));
        // Nothing secret in it.
        Assert.DoesNotContain("Right#Pass1", e.GetProperty("appToken").GetString());
    }

    // ---------------------------------------------------------------- Modes

    [Fact]
    public async Task Monitor_lets_a_call_without_a_token_through_and_records_it()
    {
        var (e, _) = await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}");
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.App == MobileApps.Msme && ev.User == UnitA && ev.Outcome == AppTokenCheck.Missing && !ev.Refused);
    }

    [Fact]
    public async Task Off_checks_nothing()
    {
        _host.Settings["Mobile:AppTokens:Mode"] = "Off";
        var (e, _) = await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}", token: "rubbish");
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Empty(_host.Devices.TokenEvents);
    }

    [Fact]
    public async Task Enforce_refuses_like_the_device_binding_unless_the_token_is_the_units()
    {
        _host.Settings["Mobile:AppTokens:Apps:MSME"] = "Enforce";
        var body = $"{{\"zedId\":\"{UnitA}\"}}";

        var (missing, r) = await Post("/probe/guarded", body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/json", r.Content.Headers.ContentType!.MediaType);
        AssertExpired(missing);
        // The device-binding refusal's layout.
        Assert.Equal(["status", "errorMessage", "refId", "token"], missing.EnumerateObject().Select(p => p.Name));
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.User == UnitA && ev.Outcome == AppTokenCheck.Missing && ev.Refused);

        AssertExpired((await Post("/probe/guarded", body, "h1.rubbish.rubbish")).Body);
        AssertExpired((await Post("/probe/guarded", body, await Tokens.IssueAsync(MobileApps.Msme, UnitB, UnitB))).Body);
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.Outcome == AppTokenCheck.OtherUser && ev.Refused);
        AssertExpired((await Post("/probe/guarded", body, await Tokens.IssueAsync(MobileApps.SiteAssessor, UnitA, UnitA))).Body);
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.Outcome == AppTokenCheck.OtherApp);

        var own = await Tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA);
        Assert.Equal("1", (await Post("/probe/guarded", body, own)).Body.GetProperty("status").GetString());
        // ZED IDs compare as the database does.
        Assert.Equal("1", (await Post("/probe/guarded", $"{{\"zedId\":\" {UnitA.ToLowerInvariant()} \"}}", own)).Body.GetProperty("status").GetString());
    }

    /// <summary>
    /// 2026-12-19 (security audit C-01): Adaptive refuses a wrong token always, and a missing one only for a unit that has
    /// signed in with a rebuilt app (a phone in dbo.MobileDeviceBindings, MSME or RA); store-app units go on as in Monitor.
    /// </summary>
    [Fact]
    public async Task Adaptive_refuses_a_missing_token_only_for_a_unit_on_a_rebuilt_app()
    {
        _host.Settings["Mobile:AppTokens:Apps:MSME"] = "Adaptive";
        var rebuilt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UnitB };
        _host.Sql.Queries[AppTokens.RebuiltAppSql] = args =>
        {
            var apps = (IEnumerable<string>)args!.GetType().GetProperty("Apps")!.GetValue(args)!;
            Assert.Equal([MobileApps.Msme, MobileApps.RemoteAssessor], apps);
            return rebuilt.Contains(FakeSql.Arg(args, "User")!) ? [1] : [];
        };

        // A store-app unit: no phone recorded, so its call without a token goes on (and is recorded, as in Monitor).
        Assert.Equal("1", (await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}")).Body.GetProperty("status").GetString());
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.User == UnitA && ev.Outcome == AppTokenCheck.Missing && !ev.Refused);
        // A token that is sent but is not the unit's is refused, whatever the unit's phones.
        AssertExpired((await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}", await Tokens.IssueAsync(MobileApps.Msme, UnitB, UnitB))).Body);
        AssertExpired((await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}", "h1.rubbish.rubbish")).Body);

        // A unit that signed in with a rebuilt app: a call without its token is refused (an anonymous caller acting for it).
        var body = $"{{\"zedId\":\"{UnitB}\"}}";
        AssertExpired((await Post("/probe/guarded", body)).Body);
        Assert.Contains(_host.Devices.TokenEvents, ev => ev.User == UnitB && ev.Outcome == AppTokenCheck.Missing && ev.Refused);
        Assert.Equal("1", (await Post("/probe/guarded", body, await Tokens.IssueAsync(MobileApps.Msme, UnitB, UnitB))).Body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Adaptive_lets_the_call_through_when_the_phones_cannot_be_read()
    {
        _host.Settings["Mobile:AppTokens:Apps:MSME"] = "Adaptive";
        _host.Sql.Queries[AppTokens.RebuiltAppSql] = _ => throw new FakeDbException();
        Assert.Equal("1", (await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}")).Body.GetProperty("status").GetString());
    }

    private sealed class FakeDbException() : System.Data.Common.DbException("database down");

    [Fact]
    public async Task Per_app_setting_wins_over_the_mode()
    {
        _host.Settings["Mobile:AppTokens:Mode"] = "Enforce";
        _host.Settings["Mobile:AppTokens:Apps:MSME"] = "Monitor";
        Assert.Equal("1", (await Post("/probe/guarded", $"{{\"zedId\":\"{UnitA}\"}}")).Body.GetProperty("status").GetString());
        Assert.Equal(AppTokenMode.Enforce, Tokens.ModeFor(MobileApps.SiteAssessor));
        Assert.Equal(AppTokenMode.Monitor, Tokens.ModeFor("msme"));
    }

    [Fact]
    public async Task An_assessor_app_compares_the_token_with_the_assessor_named_in_the_call()
    {
        _host.Settings["Mobile:AppTokens:Apps:SA"] = "Enforce";
        var token = await Tokens.IssueAsync(MobileApps.SiteAssessor, "ZEDAS0001", UnitA);
        // A unit the login was not for: the assessor's allotment is checked by the action itself.
        Assert.Equal("1", (await Post("/probe/assessorguarded", $"{{\"saId\":\"ZEDAS0001\",\"zedId\":\"{UnitB}\"}}", token)).Body.GetProperty("status").GetString());
        AssertExpired((await Post("/probe/assessorguarded", $"{{\"saId\":\"ZEDAS0002\",\"zedId\":\"{UnitA}\"}}", token)).Body);
    }

    // ---------------------------------------------------------------- H1: the identity the action acts on

    [Fact]
    public async Task Device_binding_checks_the_nested_request_the_action_acts_on()
    {
        _host.Settings["Mobile:DeviceBinding"] = "Enforce";
        _host.Settings["Mobile:AppTokens:Mode"] = "Off";
        _host.Devices.Known[(MobileApps.Msme, UnitA)] = ["dev-a"];
        _host.Devices.Known[(MobileApps.Msme, UnitB)] = ["dev-b"];

        // Signed in as A on dev-a, naming A at the top, acting on B in the nested request: checked as B, so refused.
        var (e, _) = await Post("/probe/guardedecho",
            $"{{\"zedId\":\"{UnitA}\",\"deviceInfo\":{{\"deviceId\":\"dev-a\"}},\"request\":{{\"zedId\":\"{UnitB}\",\"deviceInfo\":{{\"deviceId\":\"dev-a\"}}}}}}");
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(DeviceBoundAttribute.DeviceNotRegistered, e.GetProperty("errorMessage").GetString());
        Assert.Contains(_host.Devices.Events, ev => ev.User == UnitB && ev.Outcome == DeviceCheck.Unknown && ev.Refused);

        var own = (await Post("/probe/guardedecho",
            $"{{\"zedId\":\"{UnitB}\",\"request\":{{\"zedId\":\"{UnitA}\",\"deviceInfo\":{{\"deviceId\":\"dev-a\"}}}}}}")).Body;
        Assert.Equal(UnitA, own.GetProperty("acted").GetString());
    }

    [Fact]
    public async Task The_token_is_held_against_the_nested_request_and_skips_a_blank_first_field()
    {
        _host.Settings["Mobile:AppTokens:Apps:MSME"] = "Enforce";
        var a = await Tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA);

        AssertExpired((await Post("/probe/guardedecho", $"{{\"zedId\":\"{UnitA}\",\"request\":{{\"zedId\":\"{UnitB}\"}}}}", a)).Body);
        // zedId blank: the action acts on userName (as First(zedId, userName)), so that is what is checked.
        AssertExpired((await Post("/probe/guardedecho", $"{{\"zedId\":\"  \",\"userName\":\"{UnitB}\"}}", a)).Body);

        var ok = (await Post("/probe/guardedecho", $"{{\"zedId\":\"{UnitB}\",\"request\":{{\"zedId\":\"{UnitA}\"}}}}", a)).Body;
        Assert.Equal(UnitA, ok.GetProperty("acted").GetString());
    }

    // ---------------------------------------------------------------- The token itself

    [Fact]
    public async Task A_token_is_good_on_another_host_with_the_same_key_only()
    {
        var sql = new FakeSql();
        var token = await Standalone(sql, Key).IssueAsync(MobileApps.SiteAssessor, "DFO1", UnitA);

        Assert.Equal(AppTokenCheck.Valid, await Standalone(sql, Key).CheckAsync(token, MobileApps.SiteAssessor, "dfo1", UnitA));
        // Another key, another deployment, or no key (Data Protection of another host): not genuine.
        var other = Convert.ToBase64String(Enumerable.Range(2, 32).Select(i => (byte)i).ToArray());
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(sql, other).CheckAsync(token, MobileApps.SiteAssessor, "DFO1", UnitA));
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(sql, Key, PortalSystem.Consultancy).CheckAsync(token, MobileApps.SiteAssessor, "DFO1", UnitA));
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(sql).CheckAsync(token, MobileApps.SiteAssessor, "DFO1", UnitA));
        Assert.Equal(AppTokenCheck.OtherUser, await Standalone(sql, Key).CheckAsync(token, MobileApps.SiteAssessor, "DFO1", UnitB));

        // A changed byte breaks the signature.
        var tampered = token[..5] + (token[5] == 'A' ? 'B' : 'A') + token[6..];
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(sql, Key).CheckAsync(tampered, MobileApps.SiteAssessor, "DFO1", UnitA));
    }

    [Fact]
    public async Task Without_a_key_the_issuing_host_still_reads_its_tokens()
    {
        var sql = new FakeSql();
        var protection = new EphemeralDataProtectionProvider();
        var tokens = Standalone(sql, protection: protection);
        var token = await tokens.IssueAsync(MobileApps.Surveillance, "ZEDBAS0001", UnitA);
        Assert.StartsWith("d1.", token);
        Assert.Equal(AppTokenCheck.Valid, await tokens.CheckAsync(token, MobileApps.Surveillance, "ZEDBAS0001", UnitA));
        // And once a key is set, the tokens issued before it stay good there.
        Assert.Equal(AppTokenCheck.Valid, await Standalone(sql, Key, protection: protection).CheckAsync(token, MobileApps.Surveillance, "ZEDBAS0001", UnitA));
    }

    [Fact]
    public async Task A_token_expires_after_the_configured_days()
    {
        var sql = new FakeSql();
        var token = await Standalone(sql, Key, days: 2).IssueAsync(MobileApps.Surveillance, "ZEDBAS0001", UnitA);
        Assert.Equal(AppTokenCheck.Valid,
            await Standalone(sql, Key, time: new Shifted(TimeSpan.FromDays(1))).CheckAsync(token, MobileApps.Surveillance, "ZEDBAS0001", UnitA));
        Assert.Equal(AppTokenCheck.Expired,
            await Standalone(sql, Key, time: new Shifted(TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1))).CheckAsync(token, MobileApps.Surveillance, "ZEDBAS0001", UnitA));
    }

    [Fact]
    public async Task A_new_session_stamp_ends_the_token()
    {
        var sql = new FakeSql();
        var stamp = "s1";
        sql.Queries[SessionStamps.SelectSql] = _ => [stamp];
        var token = await Standalone(sql, Key).IssueAsync(MobileApps.SiteAssessor, "ZEDAS0001", UnitA);
        Assert.Equal("s1", Standalone(sql, Key).Read(token)!.Stamp);
        Assert.Equal(AppTokenCheck.Valid, await Standalone(sql, Key).CheckAsync(token, MobileApps.SiteAssessor, "ZEDAS0001", null));

        stamp = "s2"; // password changed or account blocked
        Assert.Equal(AppTokenCheck.Revoked, await Standalone(sql, Key).CheckAsync(token, MobileApps.SiteAssessor, "ZEDAS0001", null));

        // A login after the change gets a token with the new stamp, even where the old one was cached.
        var cached = Standalone(sql, Key);
        stamp = "s1";
        Assert.Equal(AppTokenCheck.Valid, await cached.CheckAsync(token, MobileApps.SiteAssessor, "ZEDAS0001", null));
        stamp = "s2";
        var fresh = await Standalone(sql, Key).IssueAsync(MobileApps.SiteAssessor, "ZEDAS0001", UnitA);
        Assert.Equal(AppTokenCheck.Valid, await cached.CheckAsync(fresh, MobileApps.SiteAssessor, "ZEDAS0001", null));
    }

    // ---------------------------------------------------------------- Database-held key (2026-12-01)

    /// <summary>A database whose dbo.V4Settings keeps the signing key the first host creates (AppTokens.SharedKeySql).</summary>
    internal static FakeSql WithSharedKeyStore(FakeSql sql)
    {
        string? stored = null;
        sql.Queries["IF OBJECT_ID('dbo.V4Settings'"] = args =>
        {
            if (stored is null && FakeSql.Arg(args, "Create") == "1") stored = FakeSql.Arg(args, "SettingValue");
            return stored is null ? [] : [stored];
        };
        return sql;
    }

    [Fact]
    public async Task Without_a_shared_setting_the_portal_reads_the_mobile_hosts_token_through_the_database()
    {
        // The certificates and reports of the ZED MSME app: the portal (its own Data Protection keys, no Mobile:AppTokenKey)
        // could read no token of the mobile host, refused every document with "sign-in has expired", and the app signed out.
        var sql = WithSharedKeyStore(new FakeSql());
        var token = await Standalone(sql).IssueAsync(MobileApps.Msme, UnitA, UnitA);
        Assert.StartsWith("h2.", token);

        var portal = Standalone(sql);
        Assert.Equal(UnitA, (await portal.ReadAsync(token))!.Unit);
        Assert.Equal(AppTokenCheck.Valid, await portal.CheckAsync(token, MobileApps.Msme, null, UnitA));
        // The key is read once per host, not on every call.
        await portal.CheckAsync(token, MobileApps.Msme, null, UnitA);
        Assert.Equal(2, sql.Calls.Count(c => c.Name.StartsWith("IF OBJECT_ID('dbo.V4Settings'")));
    }

    [Fact]
    public async Task A_portal_with_the_setting_reads_a_token_of_a_mobile_host_without_it()
    {
        // The update put Mobile__AppTokenKey on the portals' app pools but not on the mobile hosts'.
        var sql = WithSharedKeyStore(new FakeSql());
        var token = await Standalone(sql, key: null).IssueAsync(MobileApps.Msme, UnitA, UnitA);
        Assert.Equal(AppTokenCheck.Valid, await Standalone(sql, Key).CheckAsync(token, MobileApps.Msme, null, UnitA));
    }

    [Fact]
    public async Task With_both_keys_a_host_that_cannot_reach_the_database_key_checks_the_setting()
    {
        var sql = WithSharedKeyStore(new FakeSql());
        var token = await Standalone(sql, Key).IssueAsync(MobileApps.Msme, UnitA, UnitA);
        Assert.Equal(4, token.Split('.').Length);
        // E.g. a host whose database has no dbo.V4Settings yet: the settings MAC.
        Assert.Equal(AppTokenCheck.Valid, await Standalone(new FakeSql(), Key).CheckAsync(token, MobileApps.Msme, null, UnitA));
        // Neither key: not genuine.
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(new FakeSql()).CheckAsync(token, MobileApps.Msme, null, UnitA));
    }

    [Fact]
    public async Task A_forged_or_altered_database_signed_token_is_invalid()
    {
        var sql = WithSharedKeyStore(new FakeSql());
        var token = await Standalone(sql).IssueAsync(MobileApps.Msme, UnitA, UnitA);
        var parts = token.Split('.');
        var other = System.Buffers.Text.Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1])).Replace(UnitA, UnitB)));
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(sql).CheckAsync($"h2.{other}.{parts[2]}", MobileApps.Msme, null, null));
        // Another database's key (another deployment): not genuine here.
        Assert.Equal(AppTokenCheck.Invalid, await Standalone(WithSharedKeyStore(new FakeSql())).CheckAsync(token, MobileApps.Msme, null, null));
    }

    /// <summary>2026-12-19 (security audit M-13): DatabaseKey = false drops the key kept in clear in dbo.V4Settings.</summary>
    [Fact]
    public async Task Without_the_database_key_only_the_settings_key_signs_and_is_taken()
    {
        var sql = WithSharedKeyStore(new FakeSql());
        var databaseOnly = await Standalone(sql).IssueAsync(MobileApps.Msme, UnitA, UnitA);       // h2 with the database MAC only
        var both = await Standalone(sql, Key).IssueAsync(MobileApps.Msme, UnitA, UnitA);          // h2 with both MACs
        AppTokens Settings() => new(Options.Create(new MobileOptions { AppTokenKey = Key, AppTokens = new() { DatabaseKey = false } }),
            new EphemeralDataProtectionProvider(), sql, new MemoryCache(new MemoryCacheOptions()), NullLogger<AppTokens>.Instance,
            new PortalHost(PortalSystem.Main), null);

        var tokens = Settings();
        var issued = await tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA);
        Assert.StartsWith("h1.", issued);
        Assert.Equal(AppTokenCheck.Valid, await tokens.CheckAsync(issued, MobileApps.Msme, null, UnitA));
        Assert.Equal(AppTokenCheck.Valid, await tokens.CheckAsync(both, MobileApps.Msme, null, UnitA));
        Assert.Equal(AppTokenCheck.Invalid, await tokens.CheckAsync(databaseOnly, MobileApps.Msme, null, UnitA));
        // Without the settings key the switch changes nothing.
        var keyless = new AppTokens(Options.Create(new MobileOptions { AppTokens = new() { DatabaseKey = false } }), new EphemeralDataProtectionProvider(), sql,
            new MemoryCache(new MemoryCacheOptions()), NullLogger<AppTokens>.Instance, new PortalHost(PortalSystem.Main), null);
        Assert.Equal(AppTokenCheck.Valid, await keyless.CheckAsync(databaseOnly, MobileApps.Msme, null, UnitA));
    }

    [Fact]
    public async Task Without_the_settings_table_tokens_stay_as_before()
    {
        var sql = new FakeSql(); // no dbo.V4Settings answer
        Assert.StartsWith("h1.", await Standalone(sql, Key).IssueAsync(MobileApps.Msme, UnitA, UnitA));
        Assert.StartsWith("d1.", await Standalone(sql).IssueAsync(MobileApps.Msme, UnitA, UnitA));
    }

    // ---------------------------------------------------------------- RenewToken (2026-12-01)

    [Fact]
    public async Task A_token_issued_with_notAfter_never_outlives_it()
    {
        var sql = WithSharedKeyStore(new FakeSql());
        var cap = DateTimeOffset.FromUnixTimeSeconds(TimeProvider.System.GetUtcNow().AddDays(3).ToUnixTimeSeconds());
        var tokens = Standalone(sql);
        Assert.Equal(cap, tokens.Read(await tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA, notAfter: cap))!.ExpiresAt);
        // A later cap than the usual lifetime changes nothing.
        var usual = tokens.Read(await tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA))!.ExpiresAt;
        Assert.True(tokens.Read(await tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA, notAfter: usual.AddYears(5)))!.ExpiresAt <= usual.AddSeconds(5));
    }

    [Fact]
    public async Task RenewToken_gives_a_new_token_for_a_valid_one_and_never_the_sign_out_text()
    {
        WithSharedKeyStore(_host.Sql);
        var old = await Tokens.IssueAsync(MobileApps.Msme, UnitA, UnitA);

        var (e, _) = await Post("/Msme/RenewToken", "{}", old);
        Assert.Equal("1", e.GetProperty("status").GetString());
        var renewed = Tokens.Read(e.GetProperty("appToken").GetString());
        Assert.Equal(UnitA, renewed!.Unit);
        Assert.Equal(MobileApps.Msme, renewed.App);
        // Renewing re-signs, never extends: the new token expires when the old one does.
        Assert.Equal(Tokens.Read(old)!.ExpiresAt, renewed.ExpiresAt);

        foreach (var bad in new[] { null, "h1.x.y", await Tokens.IssueAsync(MobileApps.SiteAssessor, "ZEDAS0001", UnitA) })
        {
            var (refused, _) = await Post("/Msme/RenewToken", "{}", bad);
            Assert.Equal("0", refused.GetProperty("status").GetString());
            Assert.NotEqual(Expired, refused.GetProperty("errorMessage").GetString());
        }
    }
}

/// <summary>The Bronze surveillance app's token: the allotted desktop assessor, for the unit of the login.</summary>
public sealed class SurveillanceAppTokenTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string OtherUnit = "ZEDMSME000002";
    private const string Assessor = "ZEDBAS0001";
    private readonly SurveillanceAppHost _t = new();

    public SurveillanceAppTokenTests()
    {
        _t.Settings["Mobile:AppTokenKey"] = AppTokenTests.Key;
        _t.Settings["Mobile:AppTokens:Apps:SURV"] = "Enforce";
        _t.Sql.Unit(Zed, "Bronze", Assessor);
        _t.Sql.Unit(OtherUnit, "Bronze", Assessor);
        _t.Fake.Procs["SP_APP_SURVEILLANCE_CHECK_LOGIN"] = _ => FakeSql.Sets(
            [new { UserId = Assessor, RoleId = 3, Password = "pw" }],
            [new { MsmeId = "11", ZedId = Zed }], [new { EnterpriseName = "Acme" }], [new { BronzeStatus = 1 }],
            [new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 1, DesktopAssessorId = Assessor }]);
    }

    public void Dispose() => _t.Dispose();

    private async Task<JsonElement> Documents(string zedId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/Surveillance/GetMyDocuments")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { zedId }), Encoding.UTF8, "application/json"),
        };
        if (token is not null) request.Headers.Add(AppTokens.Header, token);
        var r = await _t.Client.SendAsync(request);
        var text = await r.Content.ReadAsStringAsync();
        return text.Length > 0 ? JsonDocument.Parse(text).RootElement : default;
    }

    private static bool Refused(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("errorMessage", out var m) && m.GetString() == AppTokens.ExpiredMessage;

    [Fact]
    public async Task Calls_need_the_assessors_token_for_that_unit()
    {
        var login = await _t.Json("/Surveillance/Login", new { assessorId = Assessor, zedId = Zed, password = "pw" });
        var token = login.GetProperty("appToken").GetString();

        Assert.True(Refused(await Documents(Zed, null)));
        Assert.Empty(_t.CallsTo("SP_MSME_GET_MY_DOCUMENTS"));
        // Allotted to the same assessor, but the login was for another unit.
        Assert.True(Refused(await Documents(OtherUnit, token)));
        Assert.Empty(_t.CallsTo("SP_MSME_GET_MY_DOCUMENTS"));
        Assert.Contains(_t.Devices.TokenEvents, ev => ev.App == MobileApps.Surveillance && ev.User == Assessor && ev.Outcome == AppTokenCheck.OtherUser);

        Assert.False(Refused(await Documents(Zed, token)));
        Assert.Single(_t.CallsTo("SP_MSME_GET_MY_DOCUMENTS"));
    }
}
