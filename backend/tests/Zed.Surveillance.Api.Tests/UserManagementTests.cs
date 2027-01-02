using System.Net.Http.Json;
using System.Text.Json;

namespace Zed.Surveillance.Api.Tests;

/// <summary>User Management on the Surveillance host: the Admin's login types and the screens owners can give sub-users.</summary>
public sealed class UserManagementTests : IDisposable
{
    private readonly AssessmentStaff _staff = new();

    public void Dispose() => _staff.Dispose();

    private static IEnumerable<string> Strings(JsonElement list, string property) => list.EnumerateArray().Select(e => e.GetProperty(property).GetString()!);

    [Fact]
    public async Task Admin_creates_the_login_types_of_this_system()
    {
        var admin = await _staff.SignInAsync("ADMIN1", 1);
        var body = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts");
        Assert.Equal(["Master Admin", "Ministry", "Dashboard Admin"], Strings(body.GetProperty("types"), "label"));
        // The Master Admin's scope is as on main, for surveillance only: every level is surveilled (2026-11-08).
        var master = body.GetProperty("types")[0];
        Assert.True(master.GetProperty("hasScope").GetBoolean() && master.GetProperty("hasStateScope").GetBoolean());
        Assert.Equal(["Bronze", "Silver", "Gold", "ZEDX"], Strings(body.GetProperty("levels"), "code"));
    }

    [Fact]
    public async Task The_admin_reads_this_portals_professional_verification_off_by_default()
    {
        var admin = await _staff.SignInAsync("ADMIN1", 1);
        var view = await admin.GetFromJsonAsync<JsonElement>("/api/staff/settings/professional-verification");
        Assert.Equal(("Off", "surveillance"), (view.GetProperty("mode").GetString(), view.GetProperty("portal").GetString()));
        Assert.False(view.GetProperty("api").GetProperty("keySet").GetBoolean());
    }

    /// <summary>
    /// 2027-01-02 (rule 80): nobody is added on Surveillance (its assessors are main's), so the setting shown is main's and a
    /// choice, which never had an effect here, is refused with where to make it.
    /// </summary>
    [Fact]
    public async Task The_professional_verification_shown_is_mains_and_is_changed_there()
    {
        _staff.Sql.Queries["SELECT SettingKey, SettingValue FROM ZEDCS_V2_LIVE.dbo.V4Settings"] = _ =>
            [new { SettingKey = "ProfessionalVerification.Mode", SettingValue = "TrainingPortal" }];
        var admin = await _staff.SignInAsync("ADMIN1", 1);
        const string url = "/api/staff/settings/professional-verification";
        var view = await admin.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(("TrainingPortal", true), (view.GetProperty("mode").GetString(), view.GetProperty("followsMain").GetBoolean()));
        var r = await admin.PutAsJsonAsync(url, new { mode = "Off" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("added on the ZED Certification portal", await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(_staff.Sql.Calls, c => Zed.Main.Api.Tests.FakeSql.Arg(c.Args, "SettingKey")?.StartsWith("ProfessionalVerification", StringComparison.Ordinal) == true);
        // No way to add an assessor here, whoever asks.
        var agency = await _staff.SignInAsync("AGENCY1", 2);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await agency.PostAsJsonAsync("/api/staff/users/assessors", new { })).StatusCode);
    }

    [Fact]
    public async Task Owners_give_the_screens_of_their_own_menu()
    {
        var agency = await _staff.SignInAsync("AGENCY1", 2, "DesktopVerification", "SiteVerification", "FinancialVerification");
        var a = await agency.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        Assert.Equal(["monitoring", "assessors", "da-allotment", "sa-allotment", "results", "reports", "agency-tat"], Strings(a.GetProperty("permissions"), "key"));
        var master = await _staff.SignInAsync("MASTER1", 7);
        var m = await master.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        Assert.Equal(["users", "payments", "failed-transactions", "allot", "monitoring", "results", "password-reset", "history", "quality-observations"], Strings(m.GetProperty("permissions"), "key"));
    }

    [Fact]
    public async Task Dashboard_logins_see_the_customer_history_of_all_three_systems()
    {
        foreach (var role in new[] { 10, 11, 17, 7 })
        {
            var client = await _staff.SignInAsync("DASH" + role, role);
            var r = await client.GetAsync("/api/staff/history/ZEDMSME000001");
            Assert.Equal(System.Net.HttpStatusCode.OK, r.StatusCode);
        }
        var history = _staff.Sql.Calls.Last(c => c.Name.StartsWith("SELECT Source_DB"));
        Assert.Contains("ZED_SURVEILLANCE.dbo.MsmeHistory", history.Name);
        var agency = await _staff.SignInAsync("AGENCY1", 2);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/history/ZEDMSME000001")).StatusCode);
    }
}
