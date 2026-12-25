using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Feedback;
using Zed.Portal.Features.Ratings;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-11 (the user: the Consultancy Master Admin sees its consultant organisations, consultants and operation admins, never the
/// certification side; approved mock-up): the Feedback and Ratings pages on this portal, the Handholding tab only, and the
/// consultant organisations and consultants the Admin switched on, each with its own people.
/// </summary>
public sealed class FeedbackScopeConsultancyTests : IDisposable
{
    private readonly TestHost _host = new();
    private string? _people;
    private string? _masterAccess;

    public FeedbackScopeConsultancyTests()
    {
        // The answers and ratings are in the main database: on this host the read-only connection to it (the same fake here).
        _host.ExtraServices = s => s.AddKeyedSingleton<ISqlExecutor>(ZedDatabases.Main, _host.Sql);
        ConsultancyLogin.Setup(_host);
        _host.Sql.Queries[FeedbackStore.StepsSql] = _ =>
        [
            new { StepKey = "assessment", Enabled = true, Question = "Q", SortOrder = 1, Module = "Certification" },
            new { StepKey = "milestone", Enabled = true, Question = "Q", SortOrder = 2, Module = "Handholding" },
        ];
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            _people is null ? [] : [new { SettingKey = FeedbackViewAccess.PeopleSetting, SettingValue = _people }];
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == FeedbackViewAccess.PeopleSetting) _people = FakeSql.Arg(a, "SettingValue");
            return 1;
        };
        _host.Sql.Queries[FeedbackViewAccess.TeamSql] = args =>
            ((IEnumerable<string>)args!.GetType().GetProperty("Owners")!.GetValue(args)!).Contains("CO1") ? ["CONS1"] : [];
        _host.Sql.Queries[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = (string?)null }]
            : [];
        _host.Sql.Queries[RatingsViewScope.OperationAdminsSql] = _ =>
        [
            new { UserId = "MASTER1S01", OwnerUserId = "MASTER1", IncentivesAdmin = false },
            new { UserId = "MASTER9S01", OwnerUserId = "MASTER9", IncentivesAdmin = false },
        ];
        _host.Sql.Queries[RatingStore.RangeSql] = args =>
        {
            var types = (IEnumerable<string>)args!.GetType().GetProperty("Types")!.GetValue(args)!;
            return new[]
            {
                ("ConsultantOrganisation", "Consultancy", "CO1"), ("ConsultantOrganisation", "Consultancy", "CO2"), ("Consultant", "Consultancy", "CONS1"),
                ("OperationAdmin", "Consultancy", "MASTER1S01"), ("OperationAdmin", "Consultancy", "MASTER9S01"), ("AssessmentAgency", "Main", "AGENCY1"),
            }.Where(r => types.Contains(r.Item1)).Select(r => (object)new
            {
                Id = 1, RatingMonth = RatingMath.MonthOf(DateTime.Now), EntityType = r.Item1, EntitySystem = r.Item2, EntityId = r.Item3, EntityName = r.Item3,
                SupervisorId = (string?)null, StateName = "DELHI", Overall = (decimal?)4m, FeedbackScore = (decimal?)null, FeedbackCount = 0,
                PerformanceScore = (decimal?)4m, SupervisorScore = (decimal?)null, Measures = (string?)null, Frozen = false, ComputedOn = DateTime.Now, FrozenOn = (DateTime?)null,
            });
        };
    }

    public void Dispose() => _host.Dispose();

    private static string[] Ids(JsonElement board) => board.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToArray();

    [Fact]
    public async Task The_consultancy_master_admin_sees_the_handholding_tab_with_its_own_operation_admins()
    {
        var without = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await without.GetAsync("/api/staff/feedback/responses")).StatusCode);

        _masterAccess = "main:feedback,main:ratings";
        OwnAgencies.Are(_host, "MASTER1", ["CO1", "CO2"]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var options = await master.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(["Handholding"], options.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(["milestone"], options.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("stepKey").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/feedback/responses?module=Certification")).StatusCode);
        (await master.GetAsync("/api/staff/feedback/responses")).EnsureSuccessStatusCode();
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal));
        Assert.Equal(["milestone"], ((Dapper.DynamicParameters)call.Args!).Get<List<string>>("Steps"));

        var orgs = await master.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard");
        Assert.Equal(("Handholding", "ConsultantOrganisation"), (orgs.GetProperty("module").GetString(), orgs.GetProperty("type").GetString()));
        Assert.Equal(["CO1", "CO2"], Ids(orgs).Order());
        var ops = await master.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=OperationAdmin");
        Assert.Equal(["MASTER1S01"], Ids(ops));   // another Master Admin's operation admin is not its
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/ratings/admin/leaderboard?module=Certification&type=AssessmentAgency")).StatusCode);
    }

    [Fact]
    public async Task A_consultant_organisation_switched_on_sees_itself_and_its_consultants_anonymously()
    {
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts/feedback-access");
        Assert.Equal(["ConsultantOrganisation", "Consultant"], list.GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access",
            new { types = new[] { new { type = "AssessmentAgency", feedback = true, ratings = true } } })).StatusCode);
        (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access",
            new { types = new[] { new { type = "ConsultantOrganisation", feedback = true, ratings = true } } })).EnsureSuccessStatusCode();

        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var body = await co.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses");
        Assert.True(body.GetProperty("anonymous").GetBoolean());
        var args = (Dapper.DynamicParameters)_host.Sql.Calls.Last(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal)).Args!;
        Assert.Equal(["CO1", "CONS1"], args.Get<string[]>("People").Order());
        Assert.Equal("Consultancy", args.Get<string>("PeopleSystem"));

        var board = await co.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=Consultant");
        Assert.Equal(["CONS1"], Ids(board));
        Assert.Equal(["ConsultantOrganisation", "Consultant"], board.GetProperty("types").EnumerateArray().Select(t => t.GetString()));

        // A consultant: not switched on.
        var consultant = await ConsultancyLogin.SignInAsync(_host, "CONS1");
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/staff/feedback/responses")).StatusCode);
    }
}
