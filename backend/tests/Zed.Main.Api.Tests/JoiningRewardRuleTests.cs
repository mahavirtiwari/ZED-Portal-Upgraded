using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Payments;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user, rule 1 of the old / new comparison): the Admin switches the joining reward on or off and sets its effective
/// dates; whatever they set, a unit can use it only within 1 year from its registration. The payments' own tests are in
/// PaymentTests, ConsultancyPaymentTests, SurveillancePaymentTests and MobilePaymentTests.
/// </summary>
public sealed class JoiningRewardRuleTests : IDisposable
{
    private const string Url = "/api/staff/fees/joining-reward";
    private readonly TestHost _host = new();
    public JoiningRewardRuleTests() => UsersMastersLogin.Setup(_host);
    public void Dispose() => _host.Dispose();

    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd");

    [Theory]
    [InlineData("2025-12-29", "2026-12-28", true)]
    [InlineData("2025-12-29", "2026-12-29", true)]   // the first anniversary is the last day, as in the old portal
    [InlineData("2025-12-29", "2026-12-30", false)]
    [InlineData("2024-02-29", "2025-02-28", true)]   // no 29 February the year after
    [InlineData("2024-02-29", "2025-03-01", false)]
    public void One_year_from_registration(string registered, string today, bool inTime)
    {
        // The time of the registration does not matter.
        Assert.Equal(inTime, JoiningRewardSwitch.InTime(D(registered).ToDateTime(TimeOnly.MinValue), D(today)));
        Assert.Equal(inTime, JoiningRewardSwitch.InTime(D(registered).ToDateTime(new TimeOnly(23, 59, 59)), D(today)));
    }

    [Theory]
    [InlineData(null, null, null, true)]             // nothing stored: on, as before the dates
    [InlineData("1", null, null, true)]
    [InlineData("0", null, null, false)]
    [InlineData("1", "2026-12-29", null, true)]
    [InlineData("1", "2026-12-30", null, false)]
    [InlineData("1", null, "2026-12-29", true)]
    [InlineData("1", null, "2026-12-28", false)]
    [InlineData("0", "2026-01-01", "2027-01-01", false)]
    [InlineData("1", "29/12/2026", null, false)]     // cannot be read: off, never "no limit"
    public void The_switch_and_its_dates(string? enabled, string? from, string? to, bool applies) =>
        Assert.Equal(applies, JoiningRewardSwitch.Rule(enabled, from, to).AppliesOn(D("2026-12-29")));

    [Fact]
    public async Task The_admin_sets_changes_and_clears_the_dates()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var today = JoiningRewardSwitch.Today;
        async Task<string> SaveAsync(DateOnly? from, DateOnly? to)
        {
            var r = await admin.PutAsJsonAsync(Url + "/dates", new { from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd") });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;
        }
        // The three rows, in one transaction.
        List<(string?, string?)> Saved()
        {
            var save = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("SET XACT_ABORT ON;", StringComparison.Ordinal) && FakeSql.Arg(c.Args, "SettingKey0") == JoiningRewardSwitch.EnabledKey);
            return [.. Enumerable.Range(0, 3).Select(i => (FakeSql.Arg(save.Args, $"SettingKey{i}"), FakeSql.Arg(save.Args, $"SettingValue{i}")))];
        }

        Assert.Contains("on today", await SaveAsync(today, today.AddDays(30)));
        Assert.Equal([(JoiningRewardSwitch.EnabledKey, "1"), (JoiningRewardSwitch.FromKey, today.ToString("yyyy-MM-dd")), (JoiningRewardSwitch.ToKey, today.AddDays(30).ToString("yyyy-MM-dd"))], Saved());

        // Switched off, with dates: changing them leaves it off.
        _host.Sql.Queries[JoiningRewardSwitchController.ReadSql] = _ =>
            [new { SettingKey = JoiningRewardSwitch.EnabledKey, SettingValue = "0", UpdatedBy = "ADMIN1", UpdatedOn = new DateTime(2026, 12, 3) },
             new { SettingKey = JoiningRewardSwitch.ToKey, SettingValue = "2027-03-31", UpdatedBy = "ADMIN2", UpdatedOn = new DateTime(2026, 12, 29) }];
        _host.Sql.Calls.Clear();
        Assert.Contains("still switched off", await SaveAsync(null, null));
        Assert.Equal([(JoiningRewardSwitch.EnabledKey, "0"), (JoiningRewardSwitch.FromKey, null), (JoiningRewardSwitch.ToKey, null)], Saved());
        var json = await admin.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal((false, "off", "2027-03-31", "ADMIN2"), (json.GetProperty("enabled").GetBoolean(), json.GetProperty("status").GetString(),
            json.GetProperty("to").GetString(), json.GetProperty("updatedBy").GetString()));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("from").ValueKind);
    }

    [Theory]
    [InlineData(null, null, "on")]
    [InlineData(1, null, "future")]
    [InlineData(null, -1, "ended")]
    [InlineData(0, 0, "on")]
    public async Task The_admin_page_says_what_applies_today(int? from, int? to, string status)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        string? Day(int? days) => days is { } d ? JoiningRewardSwitch.Today.AddDays(d).ToString("yyyy-MM-dd") : null;
        _host.Sql.Queries[JoiningRewardSwitchController.ReadSql] = _ => new (string Key, string? Value)[]
                { (JoiningRewardSwitch.EnabledKey, "1"), (JoiningRewardSwitch.FromKey, Day(from)), (JoiningRewardSwitch.ToKey, Day(to)) }
            .Where(r => r.Value is not null).Select(r => (object)new { SettingKey = r.Key, SettingValue = r.Value, UpdatedBy = "ADMIN1", UpdatedOn = DateTime.UtcNow });
        Assert.Equal(status, (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("2027-02-01", "2027-01-31", "The end date cannot be before the start date.")]
    [InlineData("31/01/2027", null, "Please enter a valid date.")]
    [InlineData("0026-01-01", null, "Please enter a valid date.")]
    public async Task Wrong_dates_are_refused(string? from, string? to, string message)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(message, await (await admin.PutAsJsonAsync(Url + "/dates", new { from, to })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "SettingKey1") == JoiningRewardSwitch.FromKey);
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PutAsJsonAsync(Url + "/dates", new { from, to })).StatusCode);
    }
}
