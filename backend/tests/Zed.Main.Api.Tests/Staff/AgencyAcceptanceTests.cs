using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-04 (approved): an agency accepts (allots its assessor) or rejects a unit allotted to it within the Admin's days per level
/// (default 3). It is reminded after day 1 and on the last day; on expiry the unit is taken back as a rejection "Not accepted within
/// the time limit" and re-allotted by the same round robin, never to the same agency. Units allotted before migration 0136 are not
/// moved automatically: the Master Admin re-allots them from Monitoring.
/// </summary>
public sealed class AgencyAcceptanceTests : IDisposable
{
    private const string ListUrl = "/api/staff/monitoring/agency-acceptance";
    private const string SettingsUrl = "/api/staff/settings/tat/acceptance";
    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0);

    private readonly TestHost _host = new();
    private readonly Dictionary<string, string> _settings = new() { [AgencyAcceptance.StartKey] = Start.ToString("s") };
    private readonly List<object> _waiting = [];
    private string? _lapsed;

    public AgencyAcceptanceTests()
    {
        DaTestUsers.Install(_host.Sql);
        _host.Sql.Queries[PortalSettingsSql] = _ => _settings.Select(p => (object)new { SettingKey = p.Key, SettingValue = p.Value });
        _host.Sql.Queries[AgencyAcceptance.MainWaitingSql] = _ => _waiting;
        _host.Sql.Queries[AgencyAcceptance.LevelDaysSql] = _ => [new { Code = "Bronze", AgencyAcceptDays = (int?)null }, new { Code = "Silver", AgencyAcceptDays = (int?)5 }];
        _host.Sql.Queries[AgencyAcceptance.LapsedAgenciesSql] = _ => _lapsed is null ? [] : [new { LapsedAgencies = _lapsed }];
        _host.Sql.Queries[AgencyAcceptance.AgencyLapsesSql] = _ => [new { UserId = "AGENCY1 ", UserName = "Agency One", AcceptanceLapses = 4 }];
        _host.Sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "AGENCY1", UserName = "Agency One", DesktopVerification = true, SiteVerification = false },
            new { UserId = "AGENCY2", UserName = "Agency Two", DesktopVerification = true, SiteVerification = false },
            new { UserId = "AGENCY3", UserName = "Agency Three", DesktopVerification = true, SiteVerification = false },
        ]);
        var ids = new Dictionary<string, long> { ["AGENCY1"] = 10, ["AGENCY2"] = 12, ["AGENCY3"] = 13 };
        _host.Sql.Queries[AgencyRejections.AgencyIdsSql] = args =>
            ((string[])args!.GetType().GetProperty("Ids")!.GetValue(args)!).Where(ids.ContainsKey).Select(i => (object)new { UserId = i, Id = ids[i] });
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME000001", Certification = "Bronze", CertificationStatus = 2 }], []);
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@x.test", EnterpriseName = "Acme", AgencyEmailId = "agency@x.test", AgencyName = "Agency One", AgencyUserId = "AGENCY1",
            PUnitName = "Acme Unit 1",
        }]);
    }

    private const string PortalSettingsSql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings";

    public void Dispose() => _host.Dispose();

    private void Waiting(string zedId, DateTime from, bool auto = true, int reminders = 0, string level = "Bronze", int status = 2, string agency = "AGENCY1") =>
        _waiting.Add(new
        {
            Id = _waiting.Count + 1, ZedId = zedId, Certification = level, Agency = agency, CertificationStatus = (int?)status,
            AgencyWindowFrom = (DateTime?)from, AgencyWindowAuto = (bool?)auto, AgencyWindowReminders = (byte?)reminders,
            UnitName = "Acme " + zedId, PStateName = "UTTAR PRADESH", AgencyName = "Agency One",
        });

    private IEnumerable<(string Name, object? Args)> Calls(string name) => _host.Sql.Calls.Where(c => c.Name == name);

    private async Task<AgencyAcceptance.RunSummary> RunAsync(DateTime now)
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AgencyAcceptance>().RunAsync(now, CancellationToken.None);
    }

    // ------------------------------------------------------------------ the window

    [Fact]
    public void The_window_counts_calendar_days_and_reminds_after_day_one_and_on_the_last_day()
    {
        var w = new AgencyAcceptance.Window(Start, 3, Auto: true, Reminders: 0);
        Assert.Equal(Start.AddDays(3), w.Due);
        Assert.Null(w.ReminderDue(Start.AddHours(20)));
        Assert.Equal(1, w.ReminderDue(Start.AddDays(1.2)));
        Assert.Equal(2, w.ReminderDue(Start.AddDays(2.1)));
        Assert.Equal(2, (w with { Reminders = 1 }).ReminderDue(Start.AddDays(2.5)));
        Assert.Null((w with { Reminders = 1 }).ReminderDue(Start.AddDays(1.5)));
        Assert.Null((w with { Reminders = 2 }).ReminderDue(Start.AddDays(2.5)));
        Assert.False(w.Overdue(Start.AddDays(2.99)));
        Assert.True(w.Overdue(Start.AddDays(3)));
        Assert.Null(w.ReminderDue(Start.AddDays(3)));
        Assert.Equal(2, w.DaysPending(Start.AddDays(2.9)));
        // A one-day window: the last-day reminder at least 12 hours after the allotment; older units are never reminded.
        Assert.Equal(2, new AgencyAcceptance.Window(Start, 1, true, 0).ReminderDue(Start.AddHours(13)));
        Assert.Null(new AgencyAcceptance.Window(Start, 1, true, 0).ReminderDue(Start.AddHours(6)));
        Assert.Null((w with { Auto = false }).ReminderDue(Start.AddDays(1.5)));
        Assert.Equal(3, AgencyAcceptance.DaysOf(null));
        Assert.Equal(3, AgencyAcceptance.DaysOf(31));
        Assert.Equal(7, AgencyAcceptance.DaysOf(7));
    }

    // ------------------------------------------------------------------ the sweep

    [Fact]
    public async Task The_sweep_reminds_the_agency_once_per_step()
    {
        var now = new DateTime(2026, 12, 5, 12, 0, 0);
        Waiting("ZEDMSME000001", now.AddDays(-1.5));
        Waiting("ZEDMSME000002", now.AddDays(-2.5), reminders: 1);
        Waiting("ZEDMSME000003", now.AddDays(-1.5), reminders: 1);

        var summary = await RunAsync(now);

        Assert.Equal(new AgencyAcceptance.RunSummary(3, 2, 0, 0), summary);
        Assert.Equal(["1", "2"], Calls(AgencyAcceptance.ReminderSql).Select(c => FakeSql.Arg(c.Args, "Reminders")));
        Assert.Equal(2, _host.Email.Sent.Count(m => m.To == "agency@x.test"));
        Assert.Single(Calls(AgencyAcceptance.MainClearSql));
        var stamp = Assert.Single(Calls(AgencyAcceptance.MainStampSql));
        Assert.Equal(Start.ToString("s"), DateTime.Parse(FakeSql.Arg(stamp.Args, "Start")!).ToString("s"));
        Assert.Empty(Calls(AgencyAcceptance.MainLapseSql));
    }

    [Fact]
    public async Task On_expiry_the_unit_is_taken_back_and_re_allotted_by_round_robin_never_to_the_same_agency()
    {
        var now = new DateTime(2026, 12, 5, 12, 0, 0);
        Waiting("ZEDMSME000001", now.AddDays(-3.1));

        var summary = await RunAsync(now);

        Assert.Equal(new AgencyAcceptance.RunSummary(1, 0, 1, 1), summary);
        var lapse = Assert.Single(Calls(AgencyAcceptance.MainLapseSql));
        Assert.Equal("AGENCY1", FakeSql.Arg(lapse.Args, "Agency"));
        Assert.Equal(AgencyAcceptance.ReasonText, FakeSql.Arg(lapse.Args, "Reason"));
        Assert.Equal("AGENCY1", FakeSql.Arg(Assert.Single(Calls(AgencyAcceptance.LapseCountSql)).Args, "Agency"));
        // The rejection reason recorded as the system's own; the next agency after AGENCY1 by round robin.
        Assert.Equal("not-accepted", FakeSql.Arg(Assert.Single(Calls(AgencyRejections.RecordSql)).Args, "ReasonId"));
        Assert.Equal("AGENCY2", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        var history = Calls(CaseHistory.RecordSql).Select(c => (Type: FakeSql.Arg(c.Args, "StatusType"), Text: FakeSql.Arg(c.Args, "Descrip"))).ToList();
        var line = Assert.Single(history, h => h.Type == AgencyAcceptance.HistoryType).Text!;
        Assert.Contains("was not accepted or rejected within 3 days: taken back automatically (Not accepted within the time limit)", line);
        // The unit, the new agency (its allotment mail) and the ZED team (the Master Admin's inbox).
        Assert.Contains(_host.Email.Sent, m => m.To == "unit@x.test");
        Assert.Contains(_host.Email.Sent, m => m.To == "agency@x.test");
        Assert.Contains(_host.Email.Sent, m => m.To == "zed@qcin.org");
    }

    [Fact]
    public async Task Units_allotted_before_the_start_or_with_the_switch_off_are_not_moved()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        Waiting("ZEDMSME000001", new DateTime(2026, 11, 20), auto: false);
        Assert.Equal(new AgencyAcceptance.RunSummary(1, 0, 0, 0), await RunAsync(now));
        Assert.Empty(Calls(AgencyAcceptance.MainLapseSql));
        Assert.Empty(Calls(AgencyAcceptance.ReminderSql));

        _waiting.Clear();
        Waiting("ZEDMSME000002", now.AddDays(-4));
        _settings[AgencyAcceptance.AutoKey] = "false";
        using var scope = _host.Services.CreateScope();
        // The settings are cached for 30 s: a fresh value through the store itself.
        await scope.ServiceProvider.GetRequiredService<IPortalSettings>().SetAsync(AgencyAcceptance.AutoKey, "false", "ADMIN1", CancellationToken.None);
        Assert.Equal(new AgencyAcceptance.RunSummary(1, 0, 0, 0), await scope.ServiceProvider.GetRequiredService<AgencyAcceptance>().RunAsync(now, CancellationToken.None));
        Assert.Empty(Calls(AgencyAcceptance.MainLapseSql));
        Assert.Empty(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY"));
    }

    [Fact]
    public async Task Nothing_runs_before_migration_0136()
    {
        _settings.Clear();
        Waiting("ZEDMSME000001", new DateTime(2026, 11, 20));
        Assert.Equal(new AgencyAcceptance.RunSummary(0, 0, 0, 0), await RunAsync(new DateTime(2026, 12, 9)));
        Assert.Empty(Calls(AgencyAcceptance.MainStampSql));
    }

    // ------------------------------------------------------------------ the agency never gets it again

    [Fact]
    public async Task An_agency_whose_window_lapsed_is_not_offered_the_unit_again()
    {
        _lapsed = "AGENCY2, AGENCYX";
        var client = await DaTestUsers.SignInAsync(_host, "MADMIN");
        var agencies = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot/agencies?zedId=ZEDMSME000001&certification=Bronze");
        Assert.Equal(["AGENCY1", "AGENCY3"], agencies.EnumerateArray().Select(a => a.GetProperty("userId").GetString()));
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(Calls(AgencyAcceptance.LapsedAgenciesSql).First().Args, "ZedId"));
    }

    [Fact]
    public async Task An_agency_that_rejected_the_unit_is_not_offered_it_again()
    {
        _host.Sql.Queries[AgencyRejections.RejectedSql] = _ => [new { RejectedAgencies = "AGENCY1, AGENCYX" }];
        var client = await DaTestUsers.SignInAsync(_host, "MADMIN");
        var agencies = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot/agencies?zedId=ZEDMSME000001&certification=Bronze");
        Assert.DoesNotContain("AGENCY1", agencies.EnumerateArray().Select(a => a.GetProperty("userId").GetString()));
        Assert.Contains("AGENCY3", agencies.EnumerateArray().Select(a => a.GetProperty("userId").GetString()));
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(Calls(AgencyRejections.RejectedSql).First().Args, "ZedId"));
    }

    // ------------------------------------------------------------------ the Master Admin's list and Re-allot now

    [Fact]
    public async Task The_master_admin_lists_the_waiting_units_overdue_first_with_the_days_pending()
    {
        var now = DateTime.Now;
        Waiting("ZEDMSME000001", now.AddDays(-1.2));
        Waiting("ZEDMSME000002", now.AddDays(-9), auto: false, level: "Silver", status: 6);
        var client = await DaTestUsers.SignInAsync(_host, "MADMIN");

        var list = await client.GetFromJsonAsync<JsonElement>(ListUrl);

        Assert.True(list.GetProperty("enabled").GetBoolean());
        Assert.True(list.GetProperty("autoReallot").GetBoolean());
        var rows = list.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ZEDMSME000002", "ZEDMSME000001"], rows.Select(r => r.GetProperty("zedId").GetString()));
        Assert.True(rows[0].GetProperty("overdue").GetBoolean());
        Assert.False(rows[0].GetProperty("auto").GetBoolean());
        Assert.Equal("Site", rows[0].GetProperty("stage").GetString());
        Assert.Equal(5, rows[0].GetProperty("days").GetInt32());
        Assert.Equal(9, rows[0].GetProperty("daysPending").GetInt32());
        Assert.Equal(1, rows[1].GetProperty("daysPending").GetInt32());
        Assert.Equal(3, rows[1].GetProperty("days").GetInt32());
        Assert.Equal("Acme ZEDMSME000001", rows[1].GetProperty("unitName").GetString());

        var stats = await client.GetFromJsonAsync<JsonElement>(ListUrl + "/agencies");
        var one = Assert.Single(stats.EnumerateArray());
        Assert.Equal(("AGENCY1", 4, 2, 1), (one.GetProperty("agencyId").GetString(), one.GetProperty("lapsed").GetInt32(),
            one.GetProperty("waiting").GetInt32(), one.GetProperty("overdue").GetInt32()));

        var admin = await DaTestUsers.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(ListUrl)).StatusCode);
    }

    [Fact]
    public async Task Re_allot_now_takes_back_an_older_overdue_unit_and_refuses_one_still_within_time()
    {
        var now = DateTime.Now;
        Waiting("ZEDMSME000001", now.AddDays(-9), auto: false);
        Waiting("ZEDMSME000002", now.AddDays(-1));
        var client = await DaTestUsers.SignInAsync(_host, "MADMIN");

        var early = await client.PostAsJsonAsync(ListUrl + "/reallot", new { zedId = "ZEDMSME000002", certification = "Bronze" });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Equal("The agency's time to accept or reject this unit has not lapsed yet.", await early.ProblemTitle());
        var gone = await client.PostAsJsonAsync(ListUrl + "/reallot", new { zedId = "ZEDMSME000009", certification = "Bronze" });
        Assert.Equal("This unit is no longer waiting for its agency. Please refresh the list.", await gone.ProblemTitle());
        Assert.Empty(Calls(AgencyAcceptance.MainLapseSql));

        var ok = await client.PostAsJsonAsync(ListUrl + "/reallot", new { zedId = "ZEDMSME000001", certification = "Bronze" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("Taken back from the agency and allotted to Agency Two.", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Single(Calls(AgencyAcceptance.MainLapseSql));
        Assert.Equal("AGENCY2", FakeSql.Arg(Assert.Single(Calls("SP_ASSESSMENT_ALLOT_TO_AGENCY")).Args, "CertificationBodyUserId"));
        var line = Calls(CaseHistory.RecordSql).Select(c => FakeSql.Arg(c.Args, "Descrip")).Single(d => d!.Contains("not accepted"))!;
        Assert.Contains("taken back by Master Admin", line);
        Assert.Contains("MADMIN", line);
    }

    // ------------------------------------------------------------------ the Admin's setting

    [Fact]
    public async Task The_admin_sets_the_days_per_level_and_the_automatic_switch_on_the_tat_page()
    {
        var client = await DaTestUsers.SignInAsync(_host, "ADMIN1");
        var got = await client.GetFromJsonAsync<JsonElement>(SettingsUrl);
        Assert.True(got.GetProperty("autoReallot").GetBoolean());
        Assert.Equal(3, got.GetProperty("defaultDays").GetInt32());
        Assert.Equal(30, got.GetProperty("maxDays").GetInt32());
        Assert.Equal(Start, got.GetProperty("startedOn").GetDateTime());
        var levels = got.GetProperty("levels").EnumerateArray().ToList();
        Assert.Contains(levels, l => l.GetProperty("code").GetString() == "Bronze" && l.GetProperty("days").ValueKind == JsonValueKind.Null);
        Assert.Contains(levels, l => l.GetProperty("code").GetString() == "Silver" && l.GetProperty("days").GetInt32() == 5);

        var bad = await client.PutAsJsonAsync(SettingsUrl, new { autoReallot = true, levels = new[] { new { code = "Bronze", days = (int?)31 } } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var unknown = await client.PutAsJsonAsync(SettingsUrl, new { levels = new[] { new { code = "Platinum", days = (int?)2 } } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Empty(Calls(AgencyAcceptance.SaveDaysSql));

        var ok = await client.PutAsJsonAsync(SettingsUrl, new { autoReallot = false, levels = new[] { new { code = "Bronze", days = (int?)2 }, new { code = "Silver", days = (int?)null } } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saves = Calls(AgencyAcceptance.SaveDaysSql).Select(c => (FakeSql.Arg(c.Args, "Code"), FakeSql.Arg(c.Args, "Days"))).ToList();
        Assert.Equal([("Bronze", "2"), ("Silver", null)], saves);
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == AgencyAcceptance.AutoKey
                                              && FakeSql.Arg(c.Args, "SettingValue") == "false");

        var master = await DaTestUsers.SignInAsync(_host, "MADMIN");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(SettingsUrl)).StatusCode);
    }

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): the levels and the switch are one transaction (it stopped at the first failure with the
    /// earlier levels saved and the switch not), and a level whose UPDATE changed no row is named (it said "saved").
    /// </summary>
    [Fact]
    public async Task The_window_is_saved_all_or_nothing_and_a_level_not_found_is_named()
    {
        _host.Sql.Executes[AgencyAcceptance.SaveDaysSql] = (_, args) => FakeSql.Arg(args, "Code") == "Silver" ? 0 : 1;
        var client = await DaTestUsers.SignInAsync(_host, "ADMIN1");
        object Body() => new { autoReallot = false, levels = new[] { new { code = "Bronze", days = (int?)2 }, new { code = "Silver", days = (int?)4 } } };
        var r = await client.PutAsJsonAsync(SettingsUrl, Body());
        Assert.Equal("The level Silver was not found on this portal, so nothing was saved. Please reload the page and try again.", await r.ProblemTitle());
        var missing = Assert.Single(_host.Sql.Transactions);
        Assert.False(missing.Committed);
        Assert.Equal([AgencyAcceptance.SaveDaysSql, AgencyAcceptance.SaveDaysSql], missing.Calls.Where(c => c.Contains("SectionTypes")));
        Assert.DoesNotContain(missing.Calls, c => c.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));

        // A write that fails: undone as a whole, with the migration message.
        _host.Sql.Executes[AgencyAcceptance.SaveDaysSql] = (_, args) => FakeSql.Arg(args, "Code") == "Silver"
            ? throw (Microsoft.Data.SqlClient.SqlException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Data.SqlClient.SqlException))
            : 1;
        Assert.Equal(AgencyAcceptanceSettingsController.NotSaved, await (await client.PutAsJsonAsync(SettingsUrl, Body())).ProblemTitle());
        Assert.False(_host.Sql.Transactions.Last().Committed);

        // Every level found: the levels and the switch in one committed transaction.
        _host.Sql.Executes.TryRemove(AgencyAcceptance.SaveDaysSql, out _);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(SettingsUrl, Body())).StatusCode);
        var saved = _host.Sql.Transactions.Last();
        Assert.True(saved.Committed);
        Assert.Equal(2, saved.Calls.Count(c => c == AgencyAcceptance.SaveDaysSql));
        Assert.Single(saved.Calls, c => c.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Before_migration_0136_the_setting_is_not_saved()
    {
        _settings.Clear();
        var client = await DaTestUsers.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(SettingsUrl, new { levels = new[] { new { code = "Bronze", days = (int?)2 } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(AgencyAcceptanceSettingsController.NotSaved, await r.ProblemTitle());
    }
}
