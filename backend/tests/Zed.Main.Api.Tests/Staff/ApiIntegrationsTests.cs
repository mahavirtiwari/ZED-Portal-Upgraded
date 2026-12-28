using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Payments;
using Zed.Portal.Features.ExternalApi;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Settings;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Administration → API Integrations: the partners, their access and the Enable / Disable switches.</summary>
public sealed class ApiIntegrationsTests : IDisposable
{
    private const string Url = "/api/staff/settings/integrations";
    private readonly TestHost _host = new();

    public ApiIntegrationsTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT c.Id, c.Client, c.ClientId"] = _ =>
        [
            new ApiIntegrationsController.ClientRow(1, "RAMP", "4947838", new DateTime(2024, 1, 5), "https://loginzed.msme.gov.in/Msme/GetStateCertificationsByPage?token=ABCSECRET123&udyamNumber=U", false, true, new DateTime(2026, 10, 20)),
            new ApiIntegrationsController.ClientRow(2, "Saathi", null, null, "https://saathi.example", null, false, null, IsEnabled: false, UpdatedBy: "ADMIN1"),
            new ApiIntegrationsController.ClientRow(3, " ", "STATE01", null, null, true, false, null),
        ];
    }

    public void Dispose() => _host.Dispose();

    private void Stored(params (string Key, string Value)[] rows) =>
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => rows.Select(r => new { SettingKey = r.Key, SettingValue = r.Value }).ToArray();

    /// <summary>Every key written, saved alone or several in one statement; a null value was removed.</summary>
    private List<(string Key, string? Value)> AllWrites() =>
    [
        .. from c in _host.Sql.Calls
           where c.Name.Contains("dbo.V4Settings") && !c.Name.StartsWith("SELECT", StringComparison.Ordinal)
           from suffix in new[] { "" }.Concat(Enumerable.Range(0, 20).Select(i => i.ToString()))
           let key = FakeSql.Arg(c.Args, "SettingKey" + suffix)
           where key is not null
           select (key, FakeSql.Arg(c.Args, "SettingValue" + suffix)),
    ];

    private Task ClearSettingsCacheAsync() => _host.Services.GetRequiredService<IPortalSettings>().SetAsync("Test.Unused", null, "TEST");

    /// <summary>2026-12-29 (rule 7): on without details the page says so; the details are saved with the secret encrypted, tested, removed.</summary>
    [Fact]
    public async Task The_Udyami_Bharat_details_are_entered_here_and_the_switch_says_when_they_are_missing()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        async Task<JsonElement> SignInGroup() => (await admin.GetFromJsonAsync<JsonElement>($"{Url}/groups")).EnumerateArray()
            .Single(g => g.GetProperty("key").GetString() == PartnerApiGroups.UdyamiSignIn).Clone();
        Assert.Contains("missing: token address, verify address, client ID, client secret", (await SignInGroup()).GetProperty("warning").GetString());
        Assert.Equal("none", (await admin.GetFromJsonAsync<JsonElement>($"{Url}/udyami")).GetProperty("inUse").GetString());
        var on = await admin.PutAsJsonAsync($"{Url}/groups/{PartnerApiGroups.UdyamiSignIn}", new { enabled = true });
        Assert.Contains("does not work yet", await on.Content.ReadAsStringAsync());

        object Details(string? secret, string token = "https://ubp.example.test/token", string hosts = "ubputl.com, UDYAMI.example.in") =>
            new { tokenUrl = token, verifyUrl = "https://ubp.example.test/verify", clientId = "zed", clientSecret = secret, returnHosts = hosts };
        Assert.Equal("Please enter the client secret.", await (await admin.PutAsJsonAsync($"{Url}/udyami", Details(null))).ProblemTitle());
        Assert.StartsWith("Please enter the token address", await (await admin.PutAsJsonAsync($"{Url}/udyami", Details("k", "http://ubp.example.test/token"))).ProblemTitle());
        Assert.Contains("is not a host name", await (await admin.PutAsJsonAsync($"{Url}/udyami", Details("k", hosts: "https://ubputl.com"))).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/udyami", Details("s3cret"))).StatusCode);
        string? Saved(string key) => AllWrites().Last(w => w.Key == key).Value;
        var secret = Saved(UdyamiBharatSettings.ClientSecret)!;
        Assert.Equal("s3cret", SettingSecret.Unprotect(secret));
        Assert.Equal("ubputl.com,udyami.example.in", Saved(UdyamiBharatSettings.ReturnHosts));

        Stored((UdyamiBharatSettings.TokenUrl, "https://ubp.example.test/token"), (UdyamiBharatSettings.VerifyUrl, "https://ubp.example.test/verify"),
            (UdyamiBharatSettings.ClientId, "zed"), (UdyamiBharatSettings.ClientSecret, secret));
        await ClearSettingsCacheAsync();
        Assert.Equal(JsonValueKind.Null, (await SignInGroup()).GetProperty("warning").ValueKind);
        var view = await admin.GetStringAsync($"{Url}/udyami");
        Assert.DoesNotContain("s3cret", view);
        Assert.DoesNotContain(secret, view);
        Assert.Contains("\"inUse\":\"page\"", view);
        // The kept secret is not sent to another server without being entered again.
        Assert.Contains("enter the client secret again", await (await admin.PutAsJsonAsync($"{Url}/udyami", Details(null, "https://other.example.test/token"))).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/udyami", Details(null))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{Url}/udyami")).StatusCode);
        foreach (var key in UdyamiBharatSettings.All)
            Assert.Contains((key, null), AllWrites());
    }

    [Fact]
    public async Task Another_login_cannot_read_change_or_test_the_Udyami_Bharat_details()
    {
        var other = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"{Url}/udyami")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{Url}/udyami", new { clientId = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync($"{Url}/udyami")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{Url}/udyami/test", new { })).StatusCode);
    }

    private List<(string Name, object? Args)> SettingWrites() =>
        _host.Sql.Calls.Where(c => (c.Name.StartsWith("MERGE dbo.V4Settings") || c.Name.StartsWith("DELETE FROM dbo.V4Settings"))
            // 2026-12-13: the sign-in stores the Dashboards panel's start once (DashboardTypeAccess), not an integration write.
            && FakeSql.Arg(c.Args, "SettingKey") != Zed.Portal.Features.Staff.Users.DashboardTypeAccess.Setting).ToList();

    [Fact]
    public async Task Only_the_admin_sees_and_switches_the_integrations()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await _host.CreateBrowserAsync()).GetAsync($"{Url}/clients")).StatusCode);
        foreach (var user in new[] { "MASTER1", "SUPER1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"{Url}/clients")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"{Url}/clients/1", new { enabled = false })).StatusCode);
        }
        Assert.Empty(SettingWrites());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.SwitchSql);
    }

    [Fact]
    public async Task Lists_the_clients_with_their_access_and_no_secrets()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await admin.GetAsync($"{Url}/clients");
        var raw = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"token\"", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("aesKey", raw, StringComparison.OrdinalIgnoreCase);
        // The old key maker put the key into BaseUrl: masked.
        Assert.DoesNotContain("ABCSECRET123", raw);
        Assert.Contains("token=***&udyamNumber=U", raw);
        var items = JsonDocument.Parse(raw).RootElement.EnumerateArray().ToList();
        Assert.Equal(["RAMP", "Saathi", "Client #3"], items.Select(i => i.GetProperty("name").GetString()));
        Assert.Contains("Encrypted lists (RAMP dashboard)", items[0].GetProperty("access").EnumerateArray().Select(a => a.GetString()));
        Assert.Contains("Certificate lookups (static token)", items[1].GetProperty("access").EnumerateArray().Select(a => a.GetString()));
        Assert.Contains("Incentive submission", items[2].GetProperty("access").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal([true, false, true], items.Select(i => i.GetProperty("enabled").GetBoolean()));
        Assert.Equal([false, false, true], items.Select(i => i.GetProperty("maySubmitIncentives").GetBoolean()));
    }

    [Fact]
    public async Task Disabling_and_enabling_a_client_writes_its_column_and_an_api_group_the_settings()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/clients/2", new { enabled = false })).StatusCode);
        var off = Assert.Single(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.SwitchSql);
        Assert.Equal(("2", "False", "ADMIN1"), (FakeSql.Arg(off.Args, "Id"), FakeSql.Arg(off.Args, "Enabled"), FakeSql.Arg(off.Args, "UpdatedBy")));
        var on = await admin.PutAsJsonAsync($"{Url}/clients/2", new { enabled = true });
        Assert.Contains("Saathi is enabled", await on.Content.ReadAsStringAsync());
        Assert.Equal("True", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == ApiIntegrationsController.SwitchSql).Args, "Enabled"));
        Assert.Empty(SettingWrites());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/clients/99", new { enabled = false })).StatusCode);

        var groups = await admin.GetFromJsonAsync<JsonElement>($"{Url}/groups");
        Assert.Equal(PartnerApiGroups.All.Count, groups.GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/groups/{PartnerApiGroups.Incentives}", new { enabled = false })).StatusCode);
        Assert.Equal(PartnerApiGroups.EnabledKey(PartnerApiGroups.Incentives), FakeSql.Arg(SettingWrites()[^1].Args, "SettingKey"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/groups/nope", new { enabled = false })).StatusCode);

        var outbound = await admin.GetFromJsonAsync<JsonElement>($"{Url}/outbound");
        Assert.Contains(outbound.EnumerateArray(), o => o.GetProperty("name").GetString() == "CCAvenue payment gateway" && o.GetProperty("inV4").GetBoolean());
    }

    [Fact]
    public async Task The_admin_edits_a_partner_but_not_its_client_id_or_key()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1"))
            .PutAsJsonAsync($"{Url}/clients/3/details", new { name = "X", baseUrl = "", maySubmitIncentives = true })).StatusCode);
        foreach (var bad in new object[]
        {
            new { name = " ", baseUrl = "", maySubmitIncentives = false },
            new { name = "State portal", baseUrl = "javascript:alert(1)", maySubmitIncentives = false },
            new { name = new string('x', 201), baseUrl = "", maySubmitIncentives = false },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{Url}/clients/3/details", bad)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/clients/99/details", new { name = "X", baseUrl = "", maySubmitIncentives = false })).StatusCode);
        // 2026-12-13 (Admin audit follow-up): not renamed onto another partner's name.
        Assert.Equal("A partner named ramp is already registered.",
            await (await admin.PutAsJsonAsync($"{Url}/clients/3/details", new { name = " ramp ", baseUrl = "", maySubmitIncentives = false })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.EditSql);

        var r = await admin.PutAsJsonAsync($"{Url}/clients/3/details", new { name = " State portal ", baseUrl = " https://state.example.in ", maySubmitIncentives = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("State portal saved.", await r.Content.ReadAsStringAsync());
        var edit = Assert.Single(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.EditSql);
        Assert.Equal(("3", "State portal", "https://state.example.in", "False"),
            (FakeSql.Arg(edit.Args, "Id"), FakeSql.Arg(edit.Args, "Name"), FakeSql.Arg(edit.Args, "BaseUrl"), FakeSql.Arg(edit.Args, "ReverseToken")));
        Assert.DoesNotContain("ClientId", ApiIntegrationsController.EditSql);
        Assert.DoesNotContain(" Token =", ApiIntegrationsController.EditSql);
    }

    [Fact]
    public async Task A_masked_address_sent_back_unchanged_keeps_the_stored_one()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var masked = ApiIntegrationsController.MaskUrl("https://loginzed.msme.gov.in/Msme/GetStateCertificationsByPage?token=ABCSECRET123&udyamNumber=U");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/clients/1/details", new { name = "RAMP", baseUrl = masked, maySubmitIncentives = false })).StatusCode);
        var edit = Assert.Single(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.EditSql);
        Assert.Contains("token=ABCSECRET123", FakeSql.Arg(edit.Args, "BaseUrl"));
    }

    [Fact]
    public async Task The_admin_adds_a_partner_and_sees_its_new_key_once()
    {
        _host.Sql.Queries[ApiIntegrationsController.CreateSql] = _ => [new ApiIntegrationsController.NewClient(9, "4947839")];
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1"))
            .PostAsJsonAsync($"{Url}/clients", new { name = "SIDBI", kind = "token" })).StatusCode);
        foreach (var bad in new object[]
        {
            new { name = "", kind = "token" },
            new { name = "SIDBI", kind = "other" },
            new { name = "SIDBI", kind = "token", baseUrl = "ftp://sidbi.in" },
            new { name = " ramp ", kind = "token" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{Url}/clients", bad)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.CreateSql);

        var r = await admin.PostAsJsonAsync($"{Url}/clients", new { name = " SIDBI ", baseUrl = "https://sidbi.in", kind = "token", maySubmitIncentives = true, encrypted = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var created = (await r.Content.ReadFromJsonAsync<ApiIntegrationsController.ClientCreated>())!;
        Assert.Equal((9L, "4947839"), (created.Id, created.ClientId));
        Assert.Equal(64, created.Secret.Length);
        Assert.Equal(32, Convert.FromBase64String(created.AesKey!).Length);
        Assert.Equal(16, Convert.FromBase64String(created.AesIv!).Length);
        var insert = Assert.Single(_host.Sql.Calls, c => c.Name == ApiIntegrationsController.CreateSql);
        Assert.Equal(("SIDBI", created.Secret, "True", "True", "True"),
            (FakeSql.Arg(insert.Args, "Name"), FakeSql.Arg(insert.Args, "Token"), FakeSql.Arg(insert.Args, "ReverseToken"),
             FakeSql.Arg(insert.Args, "WithClientId"), (FakeSql.Arg(insert.Args, "AesKey") is not null).ToString()));

        // A static-key partner has no client ID and no AES keys; another key each time.
        var plain = (await (await admin.PostAsJsonAsync($"{Url}/clients", new { name = "Bank", kind = "static" })).Content.ReadFromJsonAsync<ApiIntegrationsController.ClientCreated>())!;
        Assert.NotEqual(created.Secret, plain.Secret);
        Assert.Null(plain.AesKey);
        Assert.Equal("False", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == ApiIntegrationsController.CreateSql).Args, "WithClientId"));
    }
}
