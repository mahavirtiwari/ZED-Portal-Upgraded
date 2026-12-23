using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Documents;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-17 (handholding case study): who opens a case's study on the Consultancy portal (the case's CO and the admins, under
/// main's Admin → Case Study Settings), once Milestone 3 is complete.
/// </summary>
public sealed class CaseStudyConsultancyTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private readonly TestHost _host = new();
    private readonly MainSettings _main = new();
    private int _nc = 3;
    private int _status = 16;

    private static readonly Dictionary<string, int> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ADMIN1"] = 7, ["CO1"] = 2, ["CO2"] = 2, ["ZEDCC0001"] = 3,
    };

    private static Dictionary<string, object?> Row(params (string K, object? V)[] values) =>
        values.ToDictionary(v => v.K, v => v.V, StringComparer.OrdinalIgnoreCase);

    public CaseStudyConsultancyTests()
    {
        _host.ExtraServices = s =>
        {
            s.RemoveAll<Zed.Core.Maintenance.IMainSettings>();
            s.AddSingleton<Zed.Core.Maintenance.IMainSettings>(_main);
        };
        var sql = _host.Sql;
        sql.Procs["SP_GET_USER_DETAILS"] = args =>
            FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var role)
                ? FakeSql.Sets([new { UserId = id, UserName = id + " name", RoleId = role, Email = "x@y.test", MobileNo = "9999999999" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 0, SiteVerification = 1, FinancialVerification = 0 }]);
        sql.Queries["SELECT TOP 1 ZedId, Certification, CertificationStatus"] = args =>
            FakeSql.Arg(args, "ZedId") == Me && FakeSql.Arg(args, "Certification") == "Silver"
                ? [new { ZedId = Me, Certification = "Silver", CertificationStatus = _status, NcCount = _nc, CertificationBodyUserId = "CO1", SiteAssessorId = "ZEDCC0001" }]
                : [];
        sql.Procs["SP_REPORT_GET_DETAILS"] = args => FakeSql.Arg(args, "ZedId") == Me ? Sets() : FakeSql.Sets([]);
        sql.Queries[ReportPages.BasicInfoSql] = _ =>
        [
            new { NcCount = 1, NumOfAccedents = "6", TurnOver = "1,00,00,000" },
            new { NcCount = 3, NumOfAccedents = "1", TurnOver = "1,20,00,000" },
        ];
        sql.Queries[ReportPages.MilestonesSql] = _ =>
        [
            new { Id = 1L, NcCount = 1, CertificationStatus = 100, CertificationStatusDate = new DateTime(2026, 10, 1), BdsFromDate = new DateTime(2026, 10, 1) },
            new { Id = 3L, NcCount = 3, CertificationStatus = _status, CertificationStatusDate = new DateTime(2026, 12, 15) },
        ];
        sql.Queries[ReportPages.CaseUnitSql] = _ =>
            [new { PAddress = "Plot 1", PDistrictName = "PUNE", PStateName = "MAHARASHTRA", PPin = "411001", TwoDigitActivity = "24 - Manufacture of basic metals", EnterpriseTypee = "Small" }];
    }

    private ResultSets Sets()
    {
        var sets = Enumerable.Range(0, 17).Select(_ => (IEnumerable<object>)new List<object>()).ToArray();
        sets[0] = [Row(("ZedId", Me), ("Certification", "Silver"), ("PUnitName", "ACME UNIT 1"), ("CertificationStatus", _status), ("NcCount", 1),
            ("BdsFromDate", "October 1, 2026"), ("LastestCertification", "Bronze"))];
        sets[3] = [Row(("SectionCode", "1"), ("SectionName", "Leadership"))];
        sets[4] = [Row(("Id", 5), ("SectionCode", "1"), ("RequirementCode", "1"), ("IsProposedActivityCompleted", "Yes"), ("ProgressReviewRemarks", "Done."))];
        sets[16] = [Row(("ReqType", "BaselineDiagnostic"), ("RequirementId", 5), ("BulletPoints", "No records."))];
        return FakeSql.Sets(sets);
    }

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> SignIn(string user)
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = user, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<bool> Available(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/staff/case-study/available")).GetProperty("available").GetBoolean();

    [Fact]
    public async Task The_cases_co_opens_the_study_once_milestone_3_is_complete()
    {
        var co = await SignIn("CO1");
        Assert.True(await Available(co));
        var r = await co.GetAsync($"/api/staff/case-study/{Me}/Silver");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl is { NoStore: true, Private: true });
        var view = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Silver", view.GetProperty("level").GetString());
        var safety = view.GetProperty("groups").EnumerateArray().First(g => g.GetProperty("key").GetString() == "safety");
        var accidents = safety.GetProperty("figures").EnumerateArray().Single();
        Assert.Equal("6", accidents.GetProperty("before").GetString());
        Assert.Equal("1", accidents.GetProperty("after").GetString());
        Assert.Equal("good", accidents.GetProperty("tone").GetString());
        // 2026-12-23: the unit page's facts; no journey, team or milestones any more.
        var unit = view.GetProperty("unit");
        Assert.Equal("Plot 1, PUNE, MAHARASHTRA-411001", unit.GetProperty("address").GetString());
        Assert.Equal("24", unit.GetProperty("nic").EnumerateArray().Single().GetProperty("code").GetString());
        Assert.Equal(("1 Oct 2026", "15 Dec 2026", 76), (unit.GetProperty("from").GetString(), unit.GetProperty("to").GetString(), unit.GetProperty("days").GetInt32()));
        Assert.False(view.TryGetProperty("journey", out _));
        Assert.False(view.TryGetProperty("team", out _));

        // Another CO, a milestone not yet at 3, a bad address: nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("CO2")).GetAsync($"/api/staff/case-study/{Me}/Silver")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await co.GetAsync($"/api/staff/case-study/{Me}/Bronze")).StatusCode);
        _nc = 2;
        Assert.Equal(HttpStatusCode.NotFound, (await co.GetAsync($"/api/staff/case-study/{Me}/Silver")).StatusCode);
    }

    /// <summary>2026-12-23: the savings recorded at Milestone 3 (App Forms), with the names the Admin gave them; Case Study Settings switch them off.</summary>
    [Fact]
    public async Task The_savings_of_milestone_3_are_in_the_study()
    {
        AppFormFieldRow Field(string key, string label, string type, string? section, string? use) => new(AppFormCatalogue.ConsultantBasicInfo, key, true, label, null, type, false, true, 10,
            section, null, "ADMIN1", DateTime.UtcNow, Milestones: "3", CaseStudy: use);
        _host.Sql.Queries[SqlAppFormStore.FieldsSql] = _ =>
            [Field("section:sec_savings", "Savings", AppFormSections.Type, null, null), Field("cf_energy", "Savings from energy", "number", "sec_savings", "saving")];
        _host.Sql.Queries[SqlAppFormStore.MilestoneValuesSql] = _ => [new AppFormMilestoneValue(AppFormCatalogue.ConsultantBasicInfo, "cf_energy", "240000", 3)];
        var co = await SignIn("CO1");
        var savings = (await co.GetFromJsonAsync<JsonElement>($"/api/staff/case-study/{Me}/Silver")).GetProperty("savings");
        Assert.Equal((240000m, 20000m, 2.0m), (savings.GetProperty("total").GetDecimal(), savings.GetProperty("monthly").GetDecimal(), savings.GetProperty("turnoverShare").GetDecimal()));
        Assert.Equal("Savings from energy", savings.GetProperty("items")[0].GetProperty("label").GetString());

        _main.Values[CaseStudySettings.Key] = CaseStudySettings.Serialize(CaseStudySettings.Defaults with { Savings = CaseStudySavings.Standard with { Show = false } });
        var none = await co.GetFromJsonAsync<JsonElement>($"/api/staff/case-study/{Me}/Silver");
        Assert.True(!none.TryGetProperty("savings", out var s) || s.ValueKind == JsonValueKind.Null);
    }

    /// <summary>2026-12-17: ?round=n opens an earlier round of the level, kept aside under its label (SilverR1, HandholdingRounds).</summary>
    [Fact]
    public async Task An_earlier_round_is_read_under_its_label()
    {
        var co = await SignIn("CO1");
        Assert.Equal(HttpStatusCode.NotFound, (await co.GetAsync($"/api/staff/case-study/{Me}/Silver?round=1")).StatusCode);
        var asked = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT TOP 1 ZedId, Certification, CertificationStatus", StringComparison.Ordinal));
        Assert.Equal("SilverR1", FakeSql.Arg(asked.Args, "Certification"));
        Assert.Equal(HttpStatusCode.BadRequest, (await co.GetAsync($"/api/staff/case-study/{Me}/Silver?round=100")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await co.GetAsync($"/api/staff/case-study/{Me}/SilverR1")).StatusCode);
    }

    [Fact]
    public async Task Admin_decides_whether_cos_and_admins_open_case_studies()
    {
        _main.Values[CaseStudySettings.Key] = CaseStudySettings.Serialize(CaseStudySettings.Defaults with { Co = false });
        var co = await SignIn("CO1");
        Assert.False(await Available(co));
        Assert.Equal(HttpStatusCode.NotFound, (await co.GetAsync($"/api/staff/case-study/{Me}/Silver")).StatusCode);

        var admin = await SignIn("ADMIN1");
        Assert.True(await Available(admin));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/staff/case-study/{Me}/Silver")).StatusCode);

        // An assessor never opens it here.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("ZEDCC0001")).GetAsync($"/api/staff/case-study/{Me}/Silver")).StatusCode);
    }

    private sealed class MainSettings : Zed.Core.Maintenance.IMainSettings
    {
        public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Values.GetValueOrDefault(key));
    }
}
