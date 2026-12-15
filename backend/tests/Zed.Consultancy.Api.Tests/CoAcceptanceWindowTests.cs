using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-15 (the user: "Same as agencies", migration 0179): a Consultant Organisation accepts (allots its lead consultant) or
/// rejects a paid handholding milestone allotted to it within the Admin's days per level (V4Settings, default 3). Reminders after
/// day 1 and on the last day; on expiry the milestone is taken back as a rejection and re-allotted by the round robin of 0122.
/// </summary>
public sealed class CoAcceptanceWindowTests : IDisposable
{
    private const string SettingsUrl = "/api/staff/settings/tat/acceptance";
    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0);

    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly Dictionary<string, string> _settings = new()
    {
        [AgencyAcceptance.StartKey] = Start.ToString("s"),
        [AgencyAcceptance.DaysKeyPrefix + "Silver"] = "5",
    };
    private readonly List<object> _waiting = [];

    public CoAcceptanceWindowTests()
    {
        _app = _host.WithTestSignIn();
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => _settings.Select(p => (object)new { SettingKey = p.Key, SettingValue = p.Value });
        _host.Sql.Queries[AgencyAcceptance.ConsultancyWaitingSql] = _ => _waiting;
        _host.Sql.Queries[AgencyAcceptance.LapsedAgenciesSql] = _ => [new { LapsedAgencies = "CO1" }];
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@x.test", EnterpriseName = "Acme", PUnitName = "Acme Unit", AgencyEmailId = "co@x.test", AgencyName = "Org One", AgencyUserId = "CO1", NcCount = 2,
        }]);
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "CO1", UserName = "Org One", SiteVerification = true },
            new { UserId = "CO2", UserName = "Org Two", SiteVerification = true },
        ]);
        var ids = new Dictionary<string, long> { ["CO1"] = 10, ["CO2"] = 12 };
        _host.Sql.Queries[AgencyRejections.AgencyIdsSql] = args =>
            ((string[])args!.GetType().GetProperty("Ids")!.GetValue(args)!).Where(ids.ContainsKey).Select(i => (object)new { UserId = i, Id = ids[i] });
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private void Waiting(DateTime from, int reminders = 0, string level = "Silver", int milestone = 2) => _waiting.Add(new
    {
        Id = _waiting.Count + 1, ZedId = "ZEDMSME000001", Certification = level, Agency = "CO1", CertificationStatus = (int?)6, NcCount = (int?)milestone,
        AgencyWindowFrom = (DateTime?)from, AgencyWindowAuto = (bool?)true, AgencyWindowReminders = (byte?)reminders,
        UnitName = "Acme Unit", PStateName = "UTTAR PRADESH", AgencyName = "Org One",
    });

    private IEnumerable<(string Name, object? Args)> Calls(string name) => _host.Sql.Calls.Where(c => c.Name == name);

    private async Task<AgencyAcceptance.RunSummary> RunAsync(DateTime now)
    {
        using var scope = _app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AgencyAcceptance>().RunAsync(now, CancellationToken.None);
    }

    [Fact]
    public async Task The_sweep_runs_on_consultancy_and_reminds_the_organisation_of_its_milestone()
    {
        var now = new DateTime(2026, 12, 5, 12, 0, 0);
        Waiting(now.AddDays(-1.5));

        Assert.Equal(new AgencyAcceptance.RunSummary(1, 1, 0, 0), await RunAsync(now));

        Assert.Single(Calls(AgencyAcceptance.ConsultancyClearSql));
        Assert.Single(Calls(AgencyAcceptance.ConsultancyStampSql));
        Assert.Empty(Calls(AgencyAcceptance.MainStampSql));
        Assert.Equal("1", FakeSql.Arg(Assert.Single(Calls(AgencyAcceptance.ReminderSql)).Args, "Reminders"));
        var mail = Assert.Single(_host.Email.Sent, m => m.To == "co@x.test");
        Assert.Contains("for Handholding Support (Milestone 2)", mail.Subject);
        Assert.Contains("by allotting a lead consultant", mail.HtmlBody);
        // Silver's window is the Admin's 5 days: not yet overdue after 4.9 days.
        _host.Sql.Calls.Clear();
        _waiting.Clear();
        Waiting(now.AddDays(-4.9), reminders: 2);
        Assert.Equal(new AgencyAcceptance.RunSummary(1, 0, 0, 0), await RunAsync(now));
    }

    [Fact]
    public async Task On_expiry_the_milestone_is_taken_back_and_re_allotted_to_another_organisation()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        Waiting(now.AddDays(-5.1), reminders: 2);

        Assert.Equal(new AgencyAcceptance.RunSummary(1, 0, 1, 1), await RunAsync(now));

        var lapse = Assert.Single(Calls(AgencyAcceptance.ConsultancyLapseSql));
        Assert.Equal("CO1", FakeSql.Arg(lapse.Args, "Agency"));
        var line = Assert.Single(Calls(AgencyAcceptance.ConsultancyHistorySql)).Args;
        Assert.Equal("2", FakeSql.Arg(line, "Milestone"));
        Assert.Equal(AgencyAcceptance.HistoryType, FakeSql.Arg(line, "StatusType"));
        Assert.Contains("Handholding milestone 2 for Silver allotted to Consultant Organisation", FakeSql.Arg(line, "Descrip"));
        Assert.Contains("was not accepted or rejected within 5 days: taken back automatically", FakeSql.Arg(line, "Descrip"));
        Assert.Equal("CO1", FakeSql.Arg(Assert.Single(Calls(AgencyAcceptance.LapseCountSql)).Args, "Agency"));
        // The rejection of that milestone, and the round robin to the other organisation (never the lapsed one).
        var record = Assert.Single(Calls(AgencyRejections.RecordSql)).Args;
        Assert.Equal("not-accepted", FakeSql.Arg(record, "ReasonId"));
        Assert.Equal("2", FakeSql.Arg(record, "Milestone"));
        Assert.Equal("CO2", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        Assert.Equal("2", FakeSql.Arg(Assert.Single(Calls(AgencyRejections.ConsultancyMarkSql)).Args, "Milestone"));
        // Main's own tables are not touched on the Consultancy host.
        Assert.Empty(Calls(AgencyAcceptance.MainLapseSql));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("SectionTypes", StringComparison.Ordinal));
        Assert.Contains(_host.Email.Sent, m => m.To == "unit@x.test" && m.Subject.Contains("another Consultant Organisation", StringComparison.Ordinal));
        Assert.Contains(_host.Email.Sent, m => m.Subject.StartsWith("Allocation for Handholding Support (Milestone 2) not accepted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_admin_sets_the_days_of_the_handholding_levels_in_the_settings()
    {
        var admin = await StaffTestSignIn.BrowserAsync(_app, "ADMIN1", 1);
        var got = await admin.GetFromJsonAsync<JsonElement>(SettingsUrl);
        var levels = got.GetProperty("levels").EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("days"));
        Assert.Equal(["Silver", "Gold", "ZEDX"], levels.Keys.Select(k => k.Replace("-", "", StringComparison.Ordinal)));
        Assert.Equal(5, levels["Silver"].GetInt32());
        Assert.Equal(JsonValueKind.Null, levels["Gold"].ValueKind);

        var r = await admin.PutAsJsonAsync(SettingsUrl, new { autoReallot = true, levels = new[] { new { code = "Gold", days = (int?)4 }, new { code = "Silver", days = (int?)null } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var saved = Assert.Single(_host.Sql.Transactions);
        Assert.True(saved.Committed);
        Assert.Equal(3, saved.Calls.Count(c => c.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal) || c.StartsWith("DELETE FROM dbo.V4Settings", StringComparison.Ordinal)));
        Assert.Contains(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "SettingKey") == AgencyAcceptance.DaysKeyPrefix + "Gold" && FakeSql.Arg(c.Args, "SettingValue") == "4");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(SettingsUrl, new { levels = new[] { new { code = "Bronze", days = (int?)2 } } })).StatusCode);
    }
}
