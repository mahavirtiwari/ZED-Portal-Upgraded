using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Http;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Tat;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;
using M = Zed.Portal.Features.Staff.TatDashboard.TatOverdueMail;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (daily overdue mail): the digest of the cases past the TAT per holder, once a day from the Admin's time, never to an MSME,
/// the claim of the day, the Admin's settings and the two templates in Admin → Email Templates.
/// </summary>
public sealed class TatOverdueMailTests : IDisposable
{
    private const string Scheme = "PLANT";
    private const string Api = "/api/staff/settings/tat/overdue-mail";
    private const string IncentiveApi = IncentiveTatController.Api + "/overdue-mail";
    private readonly TestHost _host = new();
    private readonly List<object> _settings = [];
    private string? _day;

    public TatOverdueMailTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = _ => [new { DashboardAccess = (string?)null, DashboardStates = (string?)null }];
        q["SELECT SettingKey, SettingValue FROM dbo.V4Settings;"] = _ => _settings;
        q[M.DaySql] = _ => _day is null ? [] : [new { SettingKey = M.DayKey(M.Scope.Certification), SettingValue = _day }];
        q[TatStore.StatusDaysSql] = _ =>
        [
            new { Certification = "Silver", StatusCode = "1", Days = 2 }, new { Certification = "Silver", StatusCode = "3", Days = 5 },
            new { Certification = "Silver", StatusCode = "8", Days = 7 }, new { Certification = "Silver", StatusCode = "14", Days = 30 },
        ];
        var now = DateTime.Now;
        q[TatDashboardData.CasesSql(PortalSystem.Main)] = _ =>
        [
            // With its desktop assessor 12 days (5 allowed).
            new { Id = 1L, ZedId = "ZEDM1", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = now.AddDays(-12), CreatedDate = now.AddDays(-40),
                  CertificationBodyUserId = "AGY1", DesktopAssessorId = "ASR1", StateCode = "9", UnitName = "Acme Unit", ApplicationReceived = now.AddDays(-40), BasicInfoStatus = now.AddDays(-35) },
            // Site NC raised, waiting on the unit: never mailed.
            new { Id = 2L, ZedId = "ZEDM2", Certification = "Silver", CertificationStatus = 14, CertificationStatusDate = now.AddDays(-50), CreatedDate = now.AddDays(-60),
                  CertificationBodyUserId = "AGY1", SiteAssessorId = "ASR2", NcCount = 1, NcRoundStatus = 1, StateCode = "27", ApplicationReceived = now.AddDays(-60),
                  BasicInfoStatus = now.AddDays(-58) },
            // Site assessment scheduled 20 days ago (7 allowed): its site assessor.
            new { Id = 5L, ZedId = "ZEDM5", Certification = "Silver", CertificationStatus = 8, CertificationStatusDate = now.AddDays(-20), CreatedDate = now.AddDays(-70),
                  CertificationBodyUserId = "AGY1", SiteAssessorId = "ASR2", StateCode = "9", UnitName = "Bolt Works", ApplicationReceived = now.AddDays(-70),
                  BasicInfoStatus = now.AddDays(-68), ScheduledOn = now.AddDays(-20) },
            // With the agency to accept for 10 days (2 allowed): the agency has no e-mail.
            new { Id = 6L, ZedId = "ZEDM6", Certification = "Silver", CertificationStatus = 1, CertificationStatusDate = now.AddDays(-10), CreatedDate = now.AddDays(-15),
                  CertificationBodyUserId = "AGY1", StateCode = "9", ApplicationReceived = now.AddDays(-15), BasicInfoStatus = now.AddDays(-12), AgencyAlloted = now.AddDays(-10) },
            // Within its TAT.
            new { Id = 7L, ZedId = "ZEDM7", Certification = "Silver", CertificationStatus = 3, CertificationStatusDate = now.AddDays(-1), CreatedDate = now.AddDays(-10),
                  CertificationBodyUserId = "AGY1", DesktopAssessorId = "ASR1", StateCode = "9", ApplicationReceived = now.AddDays(-10), BasicInfoStatus = now.AddDays(-9) },
        ];
        q[M.OwnersSql] = _ =>
        [
            new { UserId = "ASR1", UserName = "Asha Assessor", Email = "asr1@example.test" }, new { UserId = "ASR2", UserName = "Site Lead", Email = "asr2@example.test" },
            new { UserId = "AGY1", UserName = "Acme Agency", Email = (string?)null }, new { UserId = "INCAGY", UserName = "Incentive Agency", Email = "inc@example.test" },
        ];
        q[IncentiveTatStore.StatusDaysSql] = _ => [new { Certification = Scheme, StatusCode = "WithAgency", Days = 3 }];
        q[TatDashboardData.IncentivesSql] = _ =>
        [
            new { Id = 7L, ZedId = "ZEDM4", SchemeCode = Scheme, SchemeStatus = "WithAgency", VerificationStatus = 1, SubmittedOn = now.AddDays(-14),
                  AllotmentDate = now.AddDays(-10), CertificationBodyUserId = "INCAGY", AgencyName = "Incentive Agency", StateCode = "9", UnitName = "Zed Tools" },
        ];
        q[SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = Scheme, SchemeJson = SchemeRules.Serialize(new SchemeDefinition { Code = Scheme, Name = "Plant upgrade" }), Active = true, OrderNo = (int?)1 }];
    }

    public void Dispose() => _host.Dispose();

    private void On(M.Scope scope, string? at = null)
    {
        _settings.Add(new { SettingKey = M.OnKey(scope), SettingValue = "true" });
        if (at is not null) _settings.Add(new { SettingKey = M.AtKey(scope), SettingValue = at });
    }

    private async Task<IReadOnlyList<M.Outcome>> RunAsync(DateTime now)
    {
        using var scope = _host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<M>().RunAsync(now, default);
    }

    private static DateTime Today(int hour) => DateTime.Today.AddHours(hour);

    // ------------------------------------------------------------------ the digests

    private static TatDashboardCase Case(string module, string zedId, string status, string ownerType, string? owner, double? late, bool site = false) =>
        new(module, 9, zedId, "Unit " + zedId, "9", "UP", "Silver", "Silver", status, "Status " + status, 1, ownerType, owner, owner + " name", null, true, 10, 5, 5, late,
            SiteStarted: site);

    [Fact]
    public void A_digest_lists_the_late_cases_of_each_named_holder_the_most_late_first()
    {
        var digests = M.Digests(
        [
            Case("Assessment", "Z1", "3", TatDashboardOwners.Assessor, "ASR1", 2.2),
            Case("Assessment", "Z2", "8", TatDashboardOwners.Assessor, " asr1 ", 9),
            Case("Assessment", "Z3", "14", TatDashboardOwners.Msme, null, 40),
            Case("Assessment", "Z4", "1", TatDashboardOwners.OperationAdmin, null, 4),
            Case("Assessment", "Z5", "1", TatDashboardOwners.Agency, "AGY1", -1),
            Case("Assessment", "Z6", "5", TatDashboardOwners.Agency, "AGY1", 1),
            Case("Incentives", "Z7", SchemeApplications.Approved, TatDashboardOwners.Dfo, null, 3),
            Case("Assessment", "Z8", "3", TatDashboardOwners.Agency, null, 3),
        ]);
        Assert.Equal(["ASR1", "AGY1"], digests.Select(d => d.OwnerId.ToUpperInvariant()));
        Assert.Equal(["Z2", "Z1"], digests[0].Lines.Select(l => l.ZedId));
        Assert.Equal([9, 3], digests[0].Lines.Select(l => l.DaysLate));
        Assert.Equal("Z6", Assert.Single(digests[1].Lines).ZedId);
    }

    [Fact]
    public void Each_line_links_to_the_holders_page_of_the_case()
    {
        Assert.Equal("/staff/assessment/da-details/Z1/Silver", M.CasePath(Case("Assessment", "Z1", "3", TatDashboardOwners.Assessor, "A", 1)));
        Assert.Equal("/staff/assessment/sa-details/Z1/Silver", M.CasePath(Case("Surveillance", "Z1", "13", TatDashboardOwners.Assessor, "A", 1)));
        Assert.Equal("/staff/consultancy/milestones/Z1/Silver", M.CasePath(Case("Handholding", "Z1", "9", TatDashboardOwners.Consultant, "C", 1)));
        Assert.Equal("/staff/schemes-verify/allotment/9", M.CasePath(Case("Incentives", "Z1", SchemeApplications.WithAgency, TatDashboardOwners.IncentiveAgency, "I", 1)));
        Assert.Equal("/staff/schemes-verify/verification/9", M.CasePath(Case("Incentives", "Z1", SchemeApplications.Verifying, TatDashboardOwners.Officer, "O", 1)));
        Assert.Equal("/staff/schemes-verify/qc/9", M.CasePath(Case("Incentives", "Z1", SchemeApplications.Qc, TatDashboardOwners.IncentiveAgency, "I", 1)));
        Assert.Equal("/staff/scheme-onsite/qc/9", M.CasePath(Case("Incentives", "Z1", SchemeApplications.Qc, TatDashboardOwners.IncentiveAgency, "I", 1, site: true)));
        Assert.Equal("/staff/scheme-onsite/allotment/9", M.CasePath(Case("Incentives", "Z1", SchemeApplications.OnsiteWithAgency, TatDashboardOwners.IncentiveAgency, "I", 1)));
    }

    // ------------------------------------------------------------------ the daily run

    [Fact]
    public async Task Nothing_is_sent_until_the_admin_switches_it_on_and_its_time_comes()
    {
        Assert.All(await RunAsync(Today(23)), o => Assert.Equal(M.NotDue, o.Result));
        On(M.Scope.Certification);
        Assert.All(await RunAsync(Today(8)), o => Assert.Equal(M.NotDue, o.Result));
        Assert.Empty(_host.Email.Sent);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == M.ClaimSql);
    }

    [Fact]
    public async Task Each_holder_gets_one_digest_a_day_and_the_unit_none()
    {
        On(M.Scope.Certification, "07:30");
        var outcome = (await RunAsync(Today(8))).Single(o => o.Scope == M.Scope.Certification);
        Assert.Equal((M.Sent, 3, 2, 3, 1), (outcome.Result, outcome.Owners, outcome.Mails, outcome.Cases, outcome.NoEmail));

        var claim = Assert.Single(_host.Sql.Calls, c => c.Name == M.ClaimSql);
        Assert.Equal((M.DayKey(M.Scope.Certification), DateTime.Today.ToString("yyyy-MM-dd")), (FakeSql.Arg(claim.Args, "SettingKey"), FakeSql.Arg(claim.Args, "SettingValue")));
        var mails = _host.Email.Sent.ToList();
        Assert.Equal(["asr1@example.test", "asr2@example.test"], mails.Select(m => m.To).Order());
        var first = mails.Single(m => m.To == "asr1@example.test");
        Assert.Equal($"Cases past the TAT: 1 on {DateTime.Today:dd-MM-yyyy}", first.Subject);
        Assert.Contains("ZEDM1", first.HtmlBody);
        Assert.Contains("Acme Unit", first.HtmlBody);
        Assert.Contains("/staff/assessment/da-details/ZEDM1/Silver", first.HtmlBody);
        Assert.Contains("Dear Asha Assessor", first.HtmlBody);
        Assert.DoesNotContain("ZEDM7", first.HtmlBody);
        var site = mails.Single(m => m.To == "asr2@example.test");
        Assert.Contains("/staff/assessment/sa-details/ZEDM5/Silver", site.HtmlBody);
        // The NC waiting on the unit is the unit's: not in the assessor's digest, and no mail to an MSME.
        Assert.DoesNotContain("ZEDM2", site.HtmlBody);
        Assert.DoesNotContain(mails, m => m.HtmlBody.Contains("ZEDM6"));

        // Sent today: the next check does nothing.
        _day = DateTime.Today.ToString("yyyy-MM-dd");
        Assert.Equal(M.NotDue, (await RunAsync(Today(9))).Single(o => o.Scope == M.Scope.Certification).Result);
        Assert.Equal(2, _host.Email.Sent.Count);
    }

    [Fact]
    public async Task A_day_claimed_by_another_server_is_not_sent_twice()
    {
        On(M.Scope.Certification);
        _host.Sql.Executes[M.ClaimSql] = (_, _) => 0;
        Assert.Equal(M.ClaimedElsewhere, (await RunAsync(Today(10))).Single(o => o.Scope == M.Scope.Certification).Result);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task A_day_with_nothing_overdue_sends_nothing()
    {
        On(M.Scope.Certification);
        _host.Sql.Queries[TatDashboardData.CasesSql(PortalSystem.Main)] = _ => [];
        Assert.Equal(M.NothingOverdue, (await RunAsync(Today(10))).Single(o => o.Scope == M.Scope.Certification).Result);
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task The_incentive_digest_has_its_own_switch_and_template()
    {
        On(M.Scope.Incentives);
        var outcomes = await RunAsync(Today(10));
        Assert.Equal(M.NotDue, outcomes.Single(o => o.Scope == M.Scope.Certification).Result);
        Assert.Equal(M.Sent, outcomes.Single(o => o.Scope == M.Scope.Incentives).Result);
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("inc@example.test", mail.To);
        Assert.Contains("incentive application", mail.HtmlBody);
        Assert.Contains("/staff/schemes-verify/allotment/7", mail.HtmlBody);
        Assert.Contains("Plant upgrade", mail.HtmlBody);
        Assert.Equal(M.DayKey(M.Scope.Incentives), FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == M.ClaimSql).Args, "SettingKey"));
    }

    [Fact]
    public async Task A_switched_off_template_sends_nothing()
    {
        On(M.Scope.Certification);
        _host.Sql.Queries["SELECT TemplateKey, Enabled, Subject, BodyHtml, UpdatedBy, UpdatedOn FROM dbo.V4EmailTemplates;"] = _ =>
            [new { TemplateKey = nameof(Zed.Portal.Templates.StaffTatOverdueEmail), Enabled = false, Subject = (string?)null, BodyHtml = (string?)null, UpdatedBy = "ADMIN1", UpdatedOn = DateTime.Now }];
        await RunAsync(Today(10));
        Assert.Empty(_host.Email.Sent);
    }

    // ------------------------------------------------------------------ the Admin

    [Fact]
    public async Task The_admin_switches_it_on_and_sets_the_time()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var json = JsonDocument.Parse(await client.GetStringAsync(Api)).RootElement;
        Assert.False(json.GetProperty("on").GetBoolean());
        Assert.Equal("09:00", json.GetProperty("at").GetString());
        Assert.Equal((3, 3, 1), (json.GetProperty("overdueCases").GetInt32(), json.GetProperty("owners").GetInt32(), json.GetProperty("noEmail").GetInt32()));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Api, new { on = true, at = "25:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Api, new { on = true, at = "7:05" })).StatusCode);
        var saved = _host.Sql.Calls.Where(c => c.Name.Contains("V4Settings") && c.Name.Contains("MERGE") && c.Name != M.ClaimSql)
            .Select(c => (FakeSql.Arg(c.Args, "SettingKey"), FakeSql.Arg(c.Args, "SettingValue"))).ToList();
        Assert.Equal([(M.OnKey(M.Scope.Certification), "true"), (M.AtKey(M.Scope.Certification), "07:05")], saved);

        var incentive = JsonDocument.Parse(await client.GetStringAsync(IncentiveApi)).RootElement;
        Assert.Equal((1, 1), (incentive.GetProperty("overdueCases").GetInt32(), incentive.GetProperty("owners").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(IncentiveApi, new { on = false })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "SettingKey") == M.OnKey(M.Scope.Incentives) && FakeSql.Arg(c.Args, "SettingValue") == "false");

        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync(IncentiveApi, new { on = true })).StatusCode);
    }

    [Fact]
    public async Task Both_templates_are_in_email_templates()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = JsonDocument.Parse(await client.GetStringAsync("/api/staff/settings/email-templates")).RootElement.EnumerateArray().ToList();
        string Group(string key) => list.Single(t => t.GetProperty("key").GetString() == key).GetProperty("group").GetString()!;
        Assert.Equal("Staff and agencies", Group(nameof(Zed.Portal.Templates.StaffTatOverdueEmail)));
        Assert.Equal("Incentives", Group(nameof(Zed.Portal.Templates.StaffSchemeTatOverdueEmail)));
        Assert.DoesNotContain(list, t => t.GetProperty("key").GetString() == "TatOverdueTable");
        var placeholders = list.Single(t => t.GetProperty("key").GetString() == nameof(Zed.Portal.Templates.StaffTatOverdueEmail))
            .GetProperty("placeholders").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.Contains("CaseCount", placeholders);
        Assert.DoesNotContain("Rows", placeholders);
    }
}
