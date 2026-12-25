using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Feedback;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Main.Api.Tests.Staff;
using Zed.Portal.Features.Feedback;
using Zed.Portal.Features.Ratings;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-11 (the user: "They can see only the permission granted for them ... design accordingly, module wise", approved mock-up):
/// the Feedback and Ratings pages in module tabs, each login scoped to its own module and people on the server; the Admin switches
/// the agencies and their people on per user type (User Management → Feedback and ratings).
/// </summary>
public sealed class FeedbackScopeTests : IDisposable
{
    private readonly TestHost _host = new();
    private string? _people;
    private string? _masterAccess;

    private static readonly object AssessmentStep = new
    {
        StepKey = "assessment", Enabled = true, Question = "How was your assessment?", Reasons = (string?)null, SortOrder = 1,
        UpdatedBy = (string?)null, UpdatedOn = (DateTime?)null,
    };

    public FeedbackScopeTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[FeedbackStore.StepsSql] = _ => [AssessmentStep];
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            _people is null ? [] : [new { SettingKey = FeedbackViewAccess.PeopleSetting, SettingValue = _people }];
        _host.Sql.Executes["MERGE dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == FeedbackViewAccess.PeopleSetting) _people = FakeSql.Arg(a, "SettingValue");
            return 1;
        };
        _host.Sql.Executes["DELETE FROM dbo.V4Settings"] = (_, a) =>
        {
            if (FakeSql.Arg(a, "SettingKey") == FeedbackViewAccess.PeopleSetting) _people = null;
            return 1;
        };
        _host.Sql.Queries[FeedbackViewAccess.TeamSql] = args =>
            ((IEnumerable<string>)args!.GetType().GetProperty("Owners")!.GetValue(args)!).Contains("AGENCY1") ? ["ASSESSOR1"] : [];
        _host.Sql.Queries[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = (string?)null }]
            : [];
        _host.Sql.Queries[FeedbackViewController.ResponsesHead] = _ =>
        [
            new
            {
                Id = 5, ZedId = "ZEDMSME000001", UnitName = "Acme", StateName = "DELHI", StepKey = "assessment", SourceSystem = "Main", Level = "Silver",
                Milestone = (int?)null, SchemeCode = (string?)null, Topic = (string?)null, Status = "Answered", CreatedOn = new DateTime(2026, 12, 3),
                MailedOn = (DateTime?)null, ClosedOn = (DateTime?)null, Stars = (byte?)4, Reasons = (string?)null, Comment = "Good", Channel = "Web",
                AnsweredOn = (DateTime?)new DateTime(2026, 12, 4), Answers = (string?)null,
                Subjects = "AssessmentAgency|Main|AGENCY1|Agency One\nAssessor|Main|ASSESSOR9|Someone else",
            },
        ];
        _host.Sql.Queries[FeedbackViewController.EntitiesSql] = _ =>
        [
            new { SubjectKind = "AssessmentAgency", SubjectSystem = "Main", UserId = "AGENCY1", UserName = "Agency One" },
            new { SubjectKind = "AssessmentAgency", SubjectSystem = "Main", UserId = "AGENCY2", UserName = "Agency Two" },
            new { SubjectKind = "Assessor", SubjectSystem = "Main", UserId = "ASSESSOR1", UserName = "Asha" },
        ];
        _host.Sql.Queries[RatingStore.RangeSql] = args =>
        {
            var types = (IEnumerable<string>)args!.GetType().GetProperty("Types")!.GetValue(args)!;
            return new[]
            {
                ("AssessmentAgency", "AGENCY1", 4m), ("AssessmentAgency", "AGENCY2", 3m), ("Assessor", "ASSESSOR1", 4.5m), ("Assessor", "ASSESSOR9", 2m),
            }.Where(r => types.Contains(r.Item1)).Select(r => Score(r.Item1, r.Item2, r.Item3));
        };
    }

    public void Dispose() => _host.Dispose();

    private static object Score(string type, string id, decimal overall) => new
    {
        Id = 1, RatingMonth = RatingMath.MonthOf(DateTime.Now), EntityType = type, EntitySystem = "Main", EntityId = id, EntityName = id + " name",
        SupervisorId = (string?)null, StateName = "DELHI", Overall = (decimal?)overall, FeedbackScore = (decimal?)null, FeedbackCount = 0,
        PerformanceScore = (decimal?)overall, SupervisorScore = (decimal?)null, Measures = (string?)null, Frozen = false, ComputedOn = DateTime.Now, FrozenOn = (DateTime?)null,
    };

    private async Task SwitchAsync(params object[] types)
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access", new { types })).EnsureSuccessStatusCode();
    }

    private (string Name, Dapper.DynamicParameters Args) LastResponses()
    {
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal));
        return (call.Name, (Dapper.DynamicParameters)call.Args!);
    }

    // ------------------------------------------------------------------ agencies and their people

    [Fact]
    public async Task An_agency_sees_itself_and_its_team_anonymously_only_once_its_type_is_switched_on()
    {
        var off = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await off.GetAsync("/api/staff/feedback/responses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await off.GetAsync("/api/staff/feedback/responses/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await off.GetAsync("/api/staff/ratings/admin/leaderboard")).StatusCode);

        await SwitchAsync(new { type = "AssessmentAgency", feedback = true, ratings = false });
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var me = await agency.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Contains(me.GetProperty("subRoles").EnumerateArray(), r => r.GetString() == FeedbackViewAccess.FeedbackSubRole);
        Assert.DoesNotContain(me.GetProperty("subRoles").EnumerateArray(), r => r.GetString() == FeedbackViewAccess.RatingsSubRole);

        var body = await agency.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses?state=DELHI");
        var (sql, args) = LastResponses();
        // Its own people (itself and its assessors), never the unit's state as a filter.
        Assert.Equal(FeedbackViewController.ResponsesHead + FeedbackViewController.ModuleFilter + FeedbackViewController.PeopleFilter + FeedbackViewController.ResponsesTail, sql);
        Assert.Equal(["AGENCY1", "ASSESSOR1"], args.Get<string[]>("People").Order());
        Assert.Equal("Main", args.Get<string>("PeopleSystem"));
        Assert.True(body.GetProperty("anonymous").GetBoolean());
        Assert.Equal("Certification", body.GetProperty("module").GetString());
        var row = Assert.Single(body.GetProperty("rows").EnumerateArray());
        Assert.Equal("", row.GetProperty("zedId").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("unitName").ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("stateName").ValueKind);
        Assert.Equal("AssessmentAgency|Main|AGENCY1|Agency One", row.GetProperty("subjects").GetString());   // another agency's assessor is not named

        var options = await agency.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(["Certification"], options.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Empty(options.GetProperty("states").EnumerateArray());
        Assert.Equal(["AGENCY1", "ASSESSOR1"], options.GetProperty("entities").EnumerateArray().Select(e => e.GetProperty("userId").GetString()));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith(FeedbackViewController.StatesSql, StringComparison.Ordinal));

        // Another module, another agency or the ratings (not switched on): refused or empty.
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/feedback/responses?module=Handholding")).StatusCode);
        var count = _host.Sql.Calls.Count(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal));
        var other = await agency.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses?entity=Main|AGENCY2");
        Assert.Empty(other.GetProperty("rows").EnumerateArray());
        Assert.Equal(count, _host.Sql.Calls.Count(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/ratings/admin/leaderboard")).StatusCode);

        // Switched off again: closed at once (read live), without signing in again.
        await SwitchAsync(new { type = "AssessmentAgency", feedback = false, ratings = false });
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/feedback/responses")).StatusCode);
    }

    [Fact]
    public async Task An_assessor_sees_only_itself_and_an_agency_switch_does_not_open_it()
    {
        await SwitchAsync(new { type = "AssessmentAgency", feedback = true, ratings = true });
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal(HttpStatusCode.Forbidden, (await assessor.GetAsync("/api/staff/feedback/responses")).StatusCode);

        await SwitchAsync(new { type = "Assessor", feedback = true, ratings = true });
        (await assessor.GetAsync("/api/staff/feedback/responses")).EnsureSuccessStatusCode();
        Assert.Equal(["ASSESSOR1"], LastResponses().Args.Get<string[]>("People"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FeedbackViewAccess.TeamSql && FakeSql.Arg(c.Args, "Owners") is not null
            && ((IEnumerable<string>)c.Args!.GetType().GetProperty("Owners")!.GetValue(c.Args)!).Contains("ASSESSOR1"));

        var board = await assessor.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=Assessor");
        Assert.Equal("ASSESSOR1", Assert.Single(board.GetProperty("rows").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(["AssessmentAgency", "Assessor"], board.GetProperty("types").EnumerateArray().Select(t => t.GetString()));   // no operation admins
        Assert.Equal(HttpStatusCode.OK, (await assessor.GetAsync("/api/staff/ratings/admin/comments?type=Assessor&system=Main&id=ASSESSOR1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await assessor.GetAsync("/api/staff/ratings/admin/comments?type=Assessor&system=Main&id=ASSESSOR9")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await assessor.GetAsync("/api/staff/ratings/card?type=AssessmentAgency&system=Main&id=AGENCY1")).StatusCode);
    }

    [Fact]
    public async Task An_agency_s_ratings_are_its_own_and_its_assessors()
    {
        await SwitchAsync(new { type = "AssessmentAgency", feedback = false, ratings = true });
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var agencies = await agency.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard");
        Assert.Equal("AGENCY1", Assert.Single(agencies.GetProperty("rows").EnumerateArray()).GetProperty("id").GetString());
        var assessors = await agency.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=Assessor");
        Assert.Equal("ASSESSOR1", Assert.Single(assessors.GetProperty("rows").EnumerateArray()).GetProperty("id").GetString());
        // An operation admin type is not its to choose: the first of its types instead.
        var ops = await agency.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=OperationAdmin");
        Assert.Equal("AssessmentAgency", ops.GetProperty("type").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/ratings/admin/leaderboard?module=Incentives")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/feedback/responses")).StatusCode);
    }

    // ------------------------------------------------------------------ Master Admin, Dashboard Admin, Admin

    [Fact]
    public async Task The_main_master_admin_sees_the_certification_tab_only()
    {
        _masterAccess = "main:feedback,main:ratings";
        OwnAgencies.Are(_host, "MASTER1", ["AGENCY1", "AGENCY2"]);
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var options = await master.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(["Certification"], options.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.False(options.GetProperty("anonymous").GetBoolean());
        foreach (var module in new[] { "Handholding", "Surveillance", "Incentives" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/feedback/responses?module=" + module)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync("/api/staff/ratings/admin/leaderboard?module=" + module)).StatusCode);
        }
        var body = await master.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses");
        // 2026-12-25: about its own agencies and their people.
        Assert.Equal(FeedbackViewController.ResponsesHead + FeedbackViewController.ModuleFilter + FeedbackViewController.PeopleFilter + FeedbackViewController.ResponsesTail, LastResponses().Name);
        Assert.Equal("ZEDMSME000001", Assert.Single(body.GetProperty("rows").EnumerateArray()).GetProperty("zedId").GetString());

        var board = await master.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency");
        Assert.Equal(["Certification"], board.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(["AssessmentAgency", "Assessor", "OperationAdmin"], board.GetProperty("types").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(2, board.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task The_dashboard_admin_sees_the_modules_ticked_for_it()
    {
        _host.Sql.Queries[DashboardAdmins.ScreensSql] = args => FakeSql.Arg(args, "UserId") == "SUPER1"
            ? [new DashboardAdmins.ScreensRow("main:feedback-handholding,main:ratings-incentives")]
            : [];
        var dash = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        var options = await dash.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(["Handholding"], options.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await dash.GetAsync("/api/staff/feedback/responses?module=Certification")).StatusCode);
        var board = await dash.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard");
        Assert.Equal(("Incentives", "IncentiveAgency"), (board.GetProperty("module").GetString(), board.GetProperty("type").GetString()));
    }

    /// <summary>2026-12-16 (Dashboard Admin audit): "Hide agency and assessor names" also covers the Feedback and Ratings pages.</summary>
    [Fact]
    public async Task A_dashboard_admin_set_to_hide_names_sees_no_agency_or_assessor_on_feedback_and_ratings()
    {
        _host.Sql.Queries[DashboardAdmins.ScreensSql] = args => FakeSql.Arg(args, "UserId") == "SUPER1"
            ? [new DashboardAdmins.ScreensRow("main:feedback,main:ratings,main:hide-names")]
            : [];
        var dash = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        var body = await dash.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses");
        var row = Assert.Single(body.GetProperty("rows").EnumerateArray());
        Assert.Equal("ZEDMSME000001", row.GetProperty("zedId").GetString());
        Assert.Equal("AssessmentAgency|Main||\nAssessor|Main||", row.GetProperty("subjects").GetString());
        var options = await dash.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(0, options.GetProperty("entities").GetArrayLength());

        var board = await dash.GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency");
        Assert.True(board.GetProperty("hideNames").GetBoolean());
        Assert.Equal([("#1", ""), ("#2", "")], board.GetProperty("rows").EnumerateArray().Select(r => (r.GetProperty("id").GetString(), r.GetProperty("name").GetString())));
        Assert.Equal(HttpStatusCode.NotFound, (await dash.GetAsync("/api/staff/ratings/card?type=AssessmentAgency&system=Main&id=AGENCY1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dash.GetAsync("/api/staff/ratings/admin/comments?type=AssessmentAgency&system=Main&id=AGENCY1")).StatusCode);

        // Without the tick the names are there.
        _host.Sql.Queries[DashboardAdmins.ScreensSql] = _ => [new DashboardAdmins.ScreensRow("main:feedback,main:ratings")];
        var named = await (await UsersMastersLogin.SignInAsync(_host, "SUPER1")).GetFromJsonAsync<JsonElement>("/api/staff/ratings/admin/leaderboard?type=AssessmentAgency");
        Assert.False(named.GetProperty("hideNames").GetBoolean());
        Assert.Equal("AGENCY1", named.GetProperty("rows")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task The_admin_has_every_tab_and_each_tab_reads_its_own_forms()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses/options");
        Assert.Equal(["Certification", "Handholding", "Surveillance", "Incentives"], options.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
        // The Handholding tab has no form in this database: nothing is read.
        var before = _host.Sql.Calls.Count(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal));
        var empty = await admin.GetFromJsonAsync<JsonElement>("/api/staff/feedback/responses?module=Handholding");
        Assert.Empty(empty.GetProperty("rows").EnumerateArray());
        Assert.Equal(before, _host.Sql.Calls.Count(c => c.Name.StartsWith(FeedbackViewController.ResponsesHead, StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ User Management → Feedback and ratings

    [Fact]
    public async Task The_admin_switches_each_user_type_and_nobody_else_can()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts/feedback-access");
        Assert.Equal("main", list.GetProperty("portal").GetString());
        Assert.Equal(["AssessmentAgency:Certification:True", "Assessor:Certification:False", "IncentiveAgency:Incentives:True", "VerificationOfficer:Incentives:False"],
            list.GetProperty("types").EnumerateArray().Select(t => $"{t.GetProperty("type").GetString()}:{t.GetProperty("module").GetString()}:{t.GetProperty("organisation").GetBoolean()}"));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access",
            new { types = new[] { new { type = "Consultant", feedback = true, ratings = false } } })).StatusCode);
        (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access", new
        {
            types = new[] { new { type = "Assessor", feedback = true, ratings = true }, new { type = "IncentiveAgency", feedback = false, ratings = true } },
        })).EnsureSuccessStatusCode();
        Assert.Equal("Assessor:feedback,Assessor:ratings,IncentiveAgency:ratings", _people);
        var saved = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts/feedback-access");
        var assessor = saved.GetProperty("types").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "Assessor");
        Assert.True(assessor.GetProperty("feedback").GetBoolean() && assessor.GetProperty("ratings").GetBoolean());

        // All off: the row is removed.
        (await admin.PutAsJsonAsync("/api/staff/accounts/feedback-access", new { types = Array.Empty<object>() })).EnsureSuccessStatusCode();
        Assert.Null(_people);

        foreach (var user in new[] { "MASTER1", "AGENCY1", "SUPER1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/staff/accounts/feedback-access")).StatusCode);
        }
    }

    [Fact]
    public async Task A_panel_that_could_not_be_read_is_an_error_not_every_switch_off()
    {
        // 2026-12-13 (Admin audit): the settings' cached read hid a database error, so the panel showed every switch off and the
        // next save (every type is sent) cleared the others. Not in the cached read: the row itself; it failing is an error.
        _people = "Assessor:feedback";
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => [];
        _host.Sql.Queries[FeedbackAccessController.RowSql] = _ => [_people];
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/accounts/feedback-access");
        Assert.True(list.GetProperty("types").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "Assessor").GetProperty("feedback").GetBoolean());

        _host.Sql.Queries[FeedbackAccessController.RowSql] = _ => throw new ReadFailed();
        var r = await admin.GetAsync("/api/staff/accounts/feedback-access");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("The switches could not be read. Please try again.", await r.ProblemTitle());
    }

    private sealed class ReadFailed : System.Data.Common.DbException;

    // ------------------------------------------------------------------ the rules

    [Fact]
    public void The_modules_people_and_states_follow_the_rules()
    {
        Assert.Equal("feedback", DashboardScreens.ModuleKey(DashboardScreens.Feedback, "Certification"));   // the 2026-12-09 tick kept
        Assert.Equal("ratings-handholding", DashboardScreens.ModuleKey(DashboardScreens.Ratings, "Handholding"));
        Assert.Equal(8, DashboardScreens.Screens.Count(s => s.Key.StartsWith("feedback", StringComparison.Ordinal) || s.Key.StartsWith("ratings", StringComparison.Ordinal)));

        Assert.Equal(RatingCatalog.IncentiveAgency, FeedbackViewAccess.PeopleTypeOf(2, ["SchemeDesktop"], PortalSystem.Main));
        Assert.Equal(RatingCatalog.AssessmentAgency, FeedbackViewAccess.PeopleTypeOf(2, [], PortalSystem.Surveillance));
        Assert.Equal(RatingCatalog.Consultant, FeedbackViewAccess.PeopleTypeOf(3, [], PortalSystem.Consultancy));
        Assert.Null(FeedbackViewAccess.PeopleTypeOf(7, [], PortalSystem.Main));
        Assert.Equal([FeedbackViewAccess.RatingsSubRole], FeedbackViewAccess.PeopleSubRoles("Assessor:ratings,AssessmentAgency:feedback", RatingCatalog.Assessor));
        Assert.Equal("Surveillance", FeedbackViewAccess.ModuleOfRated(RatingCatalog.Assessor, RatingCatalog.Surveillance));
        Assert.Equal("Incentives", FeedbackViewAccess.ModuleOfRated(RatingCatalog.OperationAdmin, RatingCatalog.Main, incentivesAdmin: true));

        Assert.Equal([9, 7], FeedbackViewAccess.StateIds(["09", "7", "-", "x", "9"]));
        Assert.Empty(FeedbackViewAccess.StateIds(["-"]));
    }

    [Fact]
    public void A_rated_entity_is_in_view_by_module_people_owner_and_state()
    {
        var ops = new Dictionary<string, RatingsViewScope.OperationAdminRow>(StringComparer.OrdinalIgnoreCase)
        {
            ["OA1"] = new("OA1", "MASTER1", false), ["OA2"] = new("OA2", "MASTER2", false), ["OA3"] = new("OA3", "INCMA1", true),
        };
        var master = new FeedbackViewAccess.ModuleScope("Certification", null, "MASTER1", [], false, true);
        Assert.True(RatingsViewScope.Allows(master, RatingCatalog.Assessor, RatingCatalog.Main, "AS1", "DELHI", ops));
        Assert.False(RatingsViewScope.Allows(master, RatingCatalog.Assessor, RatingCatalog.Surveillance, "AS1", "DELHI", ops));
        Assert.False(RatingsViewScope.Allows(master, RatingCatalog.Consultant, RatingCatalog.Main, "AS1", "DELHI", ops));
        Assert.True(RatingsViewScope.Allows(master, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA1", null, ops));
        Assert.False(RatingsViewScope.Allows(master, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA2", null, ops));   // another Master Admin's
        Assert.False(RatingsViewScope.Allows(master, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA3", null, ops));   // the Incentives Master Admin's

        var admin = new FeedbackViewAccess.ModuleScope("Incentives", null, null, [], false, true);
        Assert.True(RatingsViewScope.Allows(admin, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA3", null, ops));
        Assert.False(RatingsViewScope.Allows(admin, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA1", null, ops));

        var agency = new FeedbackViewAccess.ModuleScope("Certification", new HashSet<string>(["AG1", "AS1"], StringComparer.OrdinalIgnoreCase), null, [], true, false);
        Assert.True(RatingsViewScope.Allows(agency, RatingCatalog.Assessor, RatingCatalog.Main, "as1", null, ops));
        Assert.False(RatingsViewScope.Allows(agency, RatingCatalog.Assessor, RatingCatalog.Main, "AS2", null, ops));
        Assert.False(RatingsViewScope.Allows(agency, RatingCatalog.OperationAdmin, RatingCatalog.Main, "OA1", null, ops));

        var states = new FeedbackViewAccess.ModuleScope("Certification", null, null, ["-"], false, true);
        Assert.False(RatingsViewScope.Allows(states, RatingCatalog.Assessor, RatingCatalog.Main, "AS1", "DELHI", ops));
    }
}
