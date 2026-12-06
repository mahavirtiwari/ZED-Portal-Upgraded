using System.Net.Http.Json;
using System.Text.Json;

namespace Zed.Consultancy.Api.Tests;

/// <summary>User Management on the Consultancy host: the Admin's login types and the screens owners can give sub-users.</summary>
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
        Assert.Equal(["Master Admin", "Ministry", "MSME DFO", "Dashboard Admin"], Strings(body.GetProperty("types"), "label"));
        // The Master Admin's scope is as on main, for handholding only: Silver, Gold and (2026-11-16) ZED-X.
        var master = body.GetProperty("types")[0];
        Assert.True(master.GetProperty("hasScope").GetBoolean() && master.GetProperty("hasStateScope").GetBoolean());
        Assert.Equal(["Silver", "Gold", "ZEDX"], Strings(body.GetProperty("levels"), "code"));
        var bronze = await admin.PostAsJsonAsync("/api/staff/accounts", new
        {
            userId = "MASTERC1", roleId = 7, userName = "Master", email = "m@zed.test", mobileNo = "9876543210",
            sectorActivity = "Both", levels = new[] { "Bronze" }, states = new[] { "9" },
        });
        Assert.Equal("Please choose the certification levels from the list.", (await bronze.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Owners_give_the_screens_of_their_own_menu()
    {
        var agency = await _staff.SignInAsync("AGENCY1", 2, "DesktopVerification", "SiteVerification", "FinancialVerification");
        var a = await agency.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        // 2026-11-26: no technology upgradation tick (moved to the incentive schemes).
        Assert.Equal(["monitoring", "assessors", "sa-allotment", "results", "reports", "agency-tat", "invoices"], Strings(a.GetProperty("permissions"), "key"));
        var master = await _staff.SignInAsync("MASTER1", 7);
        var m = await master.GetFromJsonAsync<JsonElement>("/api/staff/sub-users");
        Assert.Equal(["users", "payments", "failed-transactions", "allot", "monitoring", "results", "password-reset", "history", "quality-observations", "expenditure"], Strings(m.GetProperty("permissions"), "key"));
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
