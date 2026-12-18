using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Http;
using System.Reflection;
using Zed.Core.Maintenance;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-15: Admin → Settings → Maintenance mode, and the portals and apps that are down.</summary>
public sealed class MaintenanceTests : IDisposable
{
    private const string SettingsQuery = "SELECT SettingKey, SettingValue FROM dbo.V4Settings";
    private readonly TestHost _host = new();

    public MaintenanceTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private async Task StoredAsync(params (string Key, string Value)[] rows)
    {
        _host.Sql.Queries[SettingsQuery] = _ => rows.Select(r => new { SettingKey = r.Key, SettingValue = r.Value }).ToArray();
        await _host.Services.GetRequiredService<IPortalSettings>().SetAsync("Test.Unused", null, "TEST");   // empties the cache
    }

    private IReadOnlyList<(string Key, string? Value)> Merges() =>
        _host.Sql.Calls.Where(c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal))
            .Select(c => (FakeSql.Arg(c.Args, "SettingKey")!, FakeSql.Arg(c.Args, "SettingValue"))).ToList();

    [Fact]
    public async Task The_admin_lists_every_portal_and_app_and_saves_a_window()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var rows = JsonDocument.Parse(await admin.GetStringAsync("/api/staff/settings/maintenance")).RootElement;
        Assert.Equal(6, rows.GetArrayLength());
        Assert.Equal("app-consultant", rows[5].GetProperty("key").GetString());
        Assert.False(rows[0].GetProperty("downNow").GetBoolean());

        const string Url = "/api/staff/settings/maintenance";
        Assert.Equal("Consultancy portal: please enter when the window ends.",
            await (await admin.PutAsJsonAsync(Url, new[] { new { key = "consultancy", down = false, from = "2026-11-20T14:00" } })).ProblemTitle());
        Assert.Equal("Consultancy portal: the window must end after it starts.",
            await (await admin.PutAsJsonAsync(Url, new[] { new { key = "consultancy", down = false, from = "2026-11-20T14:00", until = "2026-11-20T13:00" } })).ProblemTitle());
        Assert.Equal("Consultancy portal: the message must be up to 300 characters, without < or >.",
            await (await admin.PutAsJsonAsync(Url, new[] { new { key = "consultancy", down = true, message = "<b>x</b>" } })).ProblemTitle());
        Assert.Empty(Merges());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(Url, new[]
        {
            new { key = "consultancy", down = false, message = "Upgrade. Back by 6 pm.", from = "2099-11-20T14:00", until = "2099-11-20T18:00:00" },
            new { key = "app-msme", down = true, message = "", from = "", until = "" },
        })).StatusCode);
        var merges = Merges();
        Assert.Contains(("Maintenance.consultancy.Message", "Upgrade. Back by 6 pm."), merges);
        Assert.Contains(("Maintenance.consultancy.Until", "2099-11-20T18:00"), merges);
        Assert.Contains(("Maintenance.app-msme.Down", "true"), merges);
    }

    [Fact]
    public async Task An_end_time_already_past_is_refused_unless_it_is_the_one_saved()
    {
        // 2026-12-13 (Admin audit follow-up): "Down" until a past time was saved while the portal stayed up.
        const string Url = "/api/staff/settings/maintenance";
        var past = DateTime.Now.AddHours(-1).ToString(MaintenanceEntry.TimeFormat);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Consultancy portal: the end time has already passed, so nothing would change. Please choose a later end time, or none.",
            await (await admin.PutAsJsonAsync(Url, new[] { new { key = "consultancy", down = true, until = past } })).ProblemTitle());
        Assert.Empty(Merges());

        // As stored (it passed since): the other rows are saved.
        await StoredAsync(("Maintenance.consultancy.Down", "true"), ("Maintenance.consultancy.Until", past));
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(Url, new[]
        {
            new { key = "consultancy", down = true, until = past },
            new { key = "main", down = false, until = "" },
        })).StatusCode);
    }

    [Fact]
    public void The_main_admin_switched_to_another_portal_passes_its_maintenance()
    {
        // 2026-12-13 (Admin audit follow-up): its calls there (the main portal's hand-over) were refused with 503.
        static System.Security.Claims.ClaimsPrincipal User(string role, bool fromMain) => new(new System.Security.Claims.ClaimsIdentity(
            [new(System.Security.Claims.ClaimTypes.Role, role), .. fromMain ? new[] { new System.Security.Claims.Claim(Zed.Core.Security.ZedClaims.SessionStampSource, Zed.Core.Security.SessionStampValidator.MainSource) } : []],
            "test"));
        Assert.True(MaintenanceFilter.AdminPasses(MaintenanceTargets.Main, User("Admin", false)));
        Assert.True(MaintenanceFilter.AdminPasses(MaintenanceTargets.Of(PortalSystem.Consultancy)!, User("Admin", true)));
        Assert.False(MaintenanceFilter.AdminPasses(MaintenanceTargets.Of(PortalSystem.Consultancy)!, User("Admin", false)));
        Assert.False(MaintenanceFilter.AdminPasses(MaintenanceTargets.Of(PortalSystem.Surveillance)!, User("SuperAdmin", true)));
        Assert.False(MaintenanceFilter.AdminPasses(MaintenanceTargets.AssessorApp, User("Admin", true)));
        var handoff = typeof(Zed.Portal.Features.Staff.AdminPortals.AdminPortalsController).GetMethod("Accept")!;
        Assert.NotNull(handoff.GetCustomAttribute<AllowDuringMaintenanceAttribute>());
    }

    [Fact]
    public async Task A_down_portal_answers_with_its_message_but_the_admin_and_the_sign_in_pass()
    {
        var anon = _host.CreateClient();
        Assert.False(JsonDocument.Parse(await anon.GetStringAsync("/api/public/maintenance")).RootElement.GetProperty("down").GetBoolean());

        await StoredAsync(("Maintenance.main.Down", "true"), ("Maintenance.main.Message", "Back at 6 pm."));
        var status = JsonDocument.Parse(await anon.GetStringAsync("/api/public/maintenance")).RootElement;
        Assert.True(status.GetProperty("down").GetBoolean());
        Assert.Equal("Back at 6 pm.", status.GetProperty("message").GetString());

        var refused = await anon.GetAsync("/api/public/levels");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("Back at 6 pm.", await refused.ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/api/config")).StatusCode);

        // The Admin signs in and works; another staff login signs in but is refused.
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/staff/settings/maintenance")).StatusCode);
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await agency.GetAsync("/api/public/levels")).StatusCode);
    }

    [Fact]
    public async Task A_window_takes_the_portal_down_only_inside_it()
    {
        var now = DateTime.Now;
        string T(DateTime t) => t.ToString(MaintenanceEntry.TimeFormat);
        await StoredAsync(("Maintenance.main.From", T(now.AddHours(1))), ("Maintenance.main.Until", T(now.AddHours(2))));
        Assert.Equal(HttpStatusCode.OK, (await _host.CreateClient().GetAsync("/api/public/levels")).StatusCode);
        await StoredAsync(("Maintenance.main.From", T(now.AddHours(-1))), ("Maintenance.main.Until", T(now.AddHours(1))));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _host.CreateClient().GetAsync("/api/public/levels")).StatusCode);
        // Switched down with an end: up again after it.
        await StoredAsync(("Maintenance.main.Down", "true"), ("Maintenance.main.Until", T(now.AddMinutes(-5))));
        Assert.Equal(HttpStatusCode.OK, (await _host.CreateClient().GetAsync("/api/public/levels")).StatusCode);
    }

    [Fact]
    public async Task A_down_app_gets_the_apps_failure_body_with_the_message_while_the_portal_works()
    {
        await StoredAsync(("Maintenance.app-msme.Down", "true"));
        var r = await _host.CreateClient().GetAsync("/Msme/AppCertificationStatus?certification=silver");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(MaintenanceEntry.DefaultAppMessage, body.GetProperty("errorMessage").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _host.CreateClient().GetAsync("/api/public/levels")).StatusCode);
    }

    [Fact]
    public async Task A_down_msme_app_cannot_pay_but_the_gateways_answer_is_still_taken()
    {
        await StoredAsync(("Maintenance.app-msme.Down", "true"), ("Maintenance.main.Down", "true"));
        var client = _host.CreateClient();
        foreach (var path in new[] { "/Pay/GetToken", "/Msme/GetPaymentDetailsByType" })
        {
            var r = await client.PostAsJsonAsync(path, new { zedId = "ZED1" });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal(MaintenanceEntry.DefaultAppMessage,
                JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("errorMessage").GetString());
        }
        // The gateway's answer for a payment made before the window is not refused with the maintenance page.
        var answer = await client.PostAsync("/Pay/UpdatePaymentReconciliationStatus", new FormUrlEncodedContent([]));
        Assert.NotEqual(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
    }

    [Fact]
    public async Task A_sweep_skips_its_run_while_its_portal_is_down()
    {
        using var scope = _host.Services.CreateScope();
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Assert.False(await SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Test sweep", CancellationToken.None));
        await StoredAsync(("Maintenance.main.Down", "true"));
        Assert.True(await SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Test sweep", CancellationToken.None));
        // Another portal or an app being down does not stop the main portal's sweeps.
        await StoredAsync(("Maintenance.consultancy.Down", "true"), ("Maintenance.app-msme.Down", "true"));
        Assert.False(await SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Test sweep", CancellationToken.None));
    }

    [Theory]
    [InlineData("MsmeAppStatus", true, PortalSystem.Main, MaintenanceTargets.MsmeApp)]
    [InlineData("AssessorApp", true, PortalSystem.Main, MaintenanceTargets.AssessorApp)]
    [InlineData("SA", true, PortalSystem.Surveillance, MaintenanceTargets.AssessorApp)]
    [InlineData("ConsultancySA", true, PortalSystem.Consultancy, MaintenanceTargets.ConsultantApp)]
    [InlineData("Content", true, PortalSystem.Consultancy, MaintenanceTargets.ConsultantApp)]
    [InlineData("Content", true, PortalSystem.Main, null)]
    [InlineData("Fees", false, PortalSystem.Surveillance, MaintenanceTargets.Surveillance)]
    // 2026-12-18: the MSME app's payments and the assessor app's scheme visits follow their app.
    [InlineData("MobilePayment", true, PortalSystem.Main, MaintenanceTargets.MsmeApp)]
    [InlineData("ConsultancyMobilePayment", true, PortalSystem.Consultancy, MaintenanceTargets.MsmeApp)]
    [InlineData("SchemeVisits", true, PortalSystem.Main, MaintenanceTargets.AssessorApp)]
    [InlineData("TuApp", true, PortalSystem.Main, MaintenanceTargets.ConsultantApp)]
    public void Each_call_belongs_to_its_portal_or_app(string controller, bool app, PortalSystem system, string? target)
    {
        var action = new ControllerActionDescriptor
        {
            ControllerName = controller,
            ControllerTypeInfo = (app ? typeof(Zed.Portal.Features.Msme.MsmeAppStatusController) : typeof(MaintenanceStatusControllerProbe)).Assembly
                .GetType(app ? typeof(Zed.Portal.Features.Msme.MsmeAppStatusController).FullName! : typeof(MaintenanceStatusControllerProbe).FullName!)!
                .GetTypeInfo(),
        };
        Assert.Equal(target, MaintenanceFilter.Target(action, system));
    }

    private sealed class MaintenanceStatusControllerProbe;
}
