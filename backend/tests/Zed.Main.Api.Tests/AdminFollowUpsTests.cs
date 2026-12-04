using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Templates;

namespace Zed.Main.Api.Tests;

/// <summary>
/// The Admin follow-ups of 2026-11-08: states from the LG Directory masters, the requirement videos, the split e-mail
/// templates, the MSME's own level fees and the app's incentive cards.
/// </summary>
public sealed class AdminFollowUpsTests : IDisposable
{
    private readonly TestHost _host = new();

    public AdminFollowUpsTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") switch
        {
            "ZEDMSME000001" => FakeSql.Sets([new { UserId = "ZEDMSME000001", UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]),
            _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]),
        };
    }

    public void Dispose() => _host.Dispose();

    // ------------------------------------------------------------------ states

    [Fact]
    public void States_are_normalised_one_per_code()
    {
        var list = StateMaster.Normalise([
            new("09", " uttar pradesh "), new("9", "Duplicate"), new("37", "Ladakh"), new("", "No code"), new("40", " "),
        ]);
        Assert.Equal([("9", "UTTAR PRADESH"), ("37", "LADAKH")], list.Select(s => (s.Code, s.Name)));
        Assert.Equal("9", StateMaster.Code("009"));
        Assert.Equal("0", StateMaster.Code("0"));
    }

    [Fact]
    public async Task The_public_states_list_has_every_state_with_its_lgd_code()
    {
        var client = _host.CreateClient();
        var states = await client.GetFromJsonAsync<JsonElement>("/api/public/states");
        Assert.True(states.GetArrayLength() >= 36);
        Assert.Contains(states.EnumerateArray(), s => s.GetProperty("code").GetString() == "37" && s.GetProperty("name").GetString() == "LADAKH");
    }

    [Fact]
    public void The_dashboard_filters_read_the_masters_and_merge_the_two_former_names()
    {
        Assert.Equal("ANDHRA PRADESH", Zed.Portal.Features.Staff.Dashboard.DashboardFilters.States["28"]);
        // 2026-12-05 (the product owner: "merge with new"): the former names are not offered; a registration under one is stored
        // under the merged territory.
        Assert.DoesNotContain("DAMAN AND DIU", Zed.Portal.Features.Staff.Dashboard.DashboardFilters.StateNames);
        Assert.DoesNotContain("DADAR AND NAGAR HAVELI", Zed.Portal.Features.Staff.Dashboard.DashboardFilters.StateNames);
        Assert.Contains("THE DADRA AND NAGAR HAVELI AND DAMAN AND DIU", Zed.Portal.Features.Staff.Dashboard.DashboardFilters.StateNames);
        Assert.Equal("THE DADRA AND NAGAR HAVELI AND DAMAN AND DIU", Zed.Portal.Features.Staff.Masters.StateMaster.Canonical(" daman and diu "));
        Assert.Equal("THE DADRA AND NAGAR HAVELI AND DAMAN AND DIU", Zed.Portal.Features.Staff.Masters.StateMaster.Canonical("DADAR AND NAGAR HAVELI"));
        Assert.Equal("GOA", Zed.Portal.Features.Staff.Masters.StateMaster.Canonical("GOA"));
        Assert.Null(Zed.Portal.Features.Staff.Masters.StateMaster.Canonical(null));
        Assert.Contains("WEST BENGAL", Zed.Portal.Features.Staff.Users.StaffUserRules.States);
        Assert.Equal(["Common", "Other", "Financial"], Zed.Portal.Features.Staff.Schemes.IncentiveMasterController.Types.Take(3));
    }

    // ------------------------------------------------------------------ requirement videos

    [Fact]
    public void Requirement_videos_are_found_by_parameter_and_requirement_code_and_only_web_addresses_count()
    {
        var map = RequirementVideos.From([
            new(" 1 ", "2", " https://youtu.be/abc "), new("1", "3", "javascript:alert(1)"), new("2", "1", "http://example.test/v"),
            new("2", "1", "https://second.test"), new("3", null, "https://no-code.test"),
        ]);
        Assert.Equal(2, map.Count);
        Assert.Equal("https://youtu.be/abc", map.For("1", "2"));
        Assert.Null(map.For("1", "3"));
        Assert.Equal("http://example.test/v", map.For(2, "1"));

        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["SectionCode"] = "1", ["RequirementCode"] = "2" },
            new() { ["SectionCode"] = "9", ["RequirementCode"] = "9" },
        };
        map.AttachTo(rows);
        Assert.Equal("https://youtu.be/abc", rows[0]["VideoUrl"]);
        Assert.Null(rows[1]["VideoUrl"]);
    }

    [Fact]
    public void The_handholding_video_query_reads_main_questionnaire()
    {
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.Requirements", RequirementVideos.Sql("ZEDCS_V2_LIVE.dbo"));
        Assert.Contains("FROM dbo.Requirements WHERE SectionType = @SectionType", RequirementVideos.Sql("dbo"));
    }

    [Fact]
    public void Requirement_texts_come_from_the_levels_questionnaire_by_parameter_and_requirement_code()
    {
        // 2026-11-21 (UI audit W1): a Silver unit's copied rows held one Bronze text for 7.1 to 14.1.
        var map = RequirementTexts.From([
            new(" 6 ", "1", " Roles and responsibilities are defined "), new("6", "1", "a second row of the same requirement"),
            new("7", "1", "Process control is in place"), new("8", null, "no code"), new("9", "1", "  "),
            // 2026-11-21 (review): another level's texts of the same codes: a stored copy of one of them is replaced.
            new("6", "1", "All energy sources are identified") { SectionType = "Bronze" }, new("7", "1", "Bronze text") { SectionType = "Bronze" },
        ], level: "Silver");
        Assert.Equal(2, map.Count);
        var rows = new List<Dictionary<string, object?>>
        {
            new() { ["SectionCode"] = "6", ["RequirementCode"] = "1", ["RequirementName"] = "All energy sources are identified" },
            new() { ["SectionCode"] = "7", ["RequirementCode"] = 1, ["RequirementName"] = "Bronze text" },
            new() { ["SectionCode"] = "9", ["RequirementCode"] = "1", ["RequirementName"] = "kept when the questionnaire has none" },
            new() { ["SectionCode"] = "7", ["RequirementCode"] = "1", ["RequirementName"] = "Silver wording before the Admin's edit" },
        };
        map.AttachTo(rows);
        Assert.Equal("Silver wording before the Admin's edit", rows[3]["RequirementName"]);   // history, kept
        Assert.Equal("Roles and responsibilities are defined", rows[0]["RequirementName"]);
        Assert.Equal("Process control is in place", rows[1]["RequirementName"]);
        Assert.Equal("kept when the questionnaire has none", rows[2]["RequirementName"]);
        Assert.Contains("FROM dbo.Requirements WHERE NULLIF(", RequirementTexts.Sql("dbo"));
    }

    [Fact]
    public void Checkpoint_and_sub_point_texts_come_from_the_levels_questionnaire_by_code()
    {
        // 2026-11-21 (Assessment Agency UI audit, item 1): the Silver record's checkpoints read Bronze's texts.
        var map = RequirementTexts.From([], [
            new("O", "7", "1", " 1 ", null, " Silver checkpoint 1 "), new("O", "7", "1", "1", null, "a later row of the same code"),
            new("O", "7", "1", "2", null, "  "), new("S", "7", "1", "1", "1", "Silver sub-point 1.1"), new("S", "7", "1", "1", null, "no code"),
            new("O", "7", "1", "1", null, "Bronze checkpoint") { SectionType = "Bronze" }, new("S", "7", "1", "1", "1", "Bronze") { SectionType = "Bronze" },
        ], "Silver");
        Assert.Equal(1, map.CheckpointCount);
        Assert.Equal(1, map.SubPointCount);
        var options = new List<Dictionary<string, object?>>
        {
            new() { ["SectionCode"] = "7", ["RequirementCode"] = "1", ["OptionCode"] = 1, ["OptionName"] = "Bronze checkpoint" },
            new() { ["SectionCode"] = "7", ["RequirementCode"] = "1", ["OptionCode"] = "2", ["OptionName"] = "kept when the questionnaire has none" },
        };
        map.AttachToCheckpoints(options);
        Assert.Equal("Silver checkpoint 1", options[0]["OptionName"]);
        Assert.Equal("kept when the questionnaire has none", options[1]["OptionName"]);
        var subs = new List<Dictionary<string, object?>> { new() { ["SectionCode"] = "7", ["RequirementCode"] = "1", ["OptionCode"] = "1", ["SubOptionCode"] = "1", ["SubOptionName"] = "Bronze" } };
        map.AttachToSubPoints(subs);
        Assert.Equal("Silver sub-point 1.1", subs[0]["SubOptionName"]);

        // The checkpoint answers by their requirement row's codes; a row of another requirement keeps its text.
        var checkpoints = new List<CheckpointAnswers.Checkpoint>
        {
            new(501, 11, "1", "Bronze checkpoint", [], [], null, null, null, null, null),
            new(502, 12, "1", "other requirement", [], [], null, null, null, null, null),
        };
        var requirementRows = new List<IDictionary<string, object?>>
        {
            new Dictionary<string, object?> { ["Id"] = 11L, ["SectionCode"] = "7", ["RequirementCode"] = "1" },
            new Dictionary<string, object?> { ["Id"] = 12L, ["SectionCode"] = "8", ["RequirementCode"] = "1" },
        };
        var named = map.AttachTo(checkpoints, requirementRows);
        Assert.Equal(["Silver checkpoint 1", "other requirement"], named.Select(c => c.Text));
        Assert.Contains("FROM dbo.Options WHERE NULLIF(", RequirementTexts.CheckpointSql("dbo"));
        Assert.Contains("FROM dbo.SubOptions WHERE NULLIF(", RequirementTexts.CheckpointSql("dbo"));
    }

    // ------------------------------------------------------------------ e-mail templates

    [Fact]
    public void Each_case_of_the_login_details_and_password_changed_mails_has_its_own_key()
    {
        Assert.Equal("StaffLoginDetailsEmail", EmailTemplateVariants.LoginDetails(reset: false, subUser: false));
        Assert.Equal("StaffLoginDetailsEmail.Reset", EmailTemplateVariants.LoginDetails(reset: true, subUser: true));
        Assert.Equal("StaffLoginDetailsEmail.SubUser", EmailTemplateVariants.LoginDetails(reset: false, subUser: true));
        Assert.Equal("PasswordChangedEmail.Msme", EmailTemplateVariants.PasswordChanged(msme: true));
        Assert.Equal("PasswordChangedEmail", EmailTemplateVariants.PasswordChanged(msme: false));
    }

    // ------------------------------------------------------------------ level fees

    [Fact]
    public async Task The_dashboard_level_fees_are_the_units_own_fee_without_the_joining_reward()
    {
        _host.Sql.Procs["SP_MSME_GET_PAYMENT_DETAILS"] = args => FakeSql.Arg(args, "Certification") switch
        {
            "Bronze" => FakeSql.Sets([new { Id = 1, ApplicantContributionAfterSubsidy = 0m }], [new { Id = 2, ApplicantContributionAfterSubsidy = 2360m }], [new { IsCouponUsed = 0 }]),
            "Silver" => FakeSql.Sets([], [], []),
            _ => FakeSql.Sets([], [], []),
        };
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = "ZEDMSME000001", password = "Right#Pass1" })).EnsureSuccessStatusCode();
        var fees = await client.GetFromJsonAsync<Dictionary<string, decimal?>>("/api/msme/dashboard/level-fees");
        Assert.Equal(2360m, fees!["Bronze"]);
        Assert.Null(fees["Silver"]);
        Assert.All(_host.Sql.Calls.Where(c => c.Name == "SP_MSME_GET_PAYMENT_DETAILS"), c => Assert.Equal("ZEDMSME000001", FakeSql.Arg(c.Args, "ZedId")));
    }

    [Fact]
    public async Task Level_fees_need_a_signed_in_msme()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/msme/dashboard/level-fees")).StatusCode);
    }

    // ------------------------------------------------------------------ incentive cards for the app

    [Fact]
    public async Task The_app_reads_the_admins_incentive_cards_without_a_session()
    {
        _host.Sql.Queries[Zed.Portal.Features.Msme.MsmeDashboardController.BuiltInCardsSql] = _ =>
            [new { Card = "JOINING_REWARD", Title = "Joining Reward", Highlight = "Rs. 10,000", Details = "<p>Text</p>", Active = true }];
        _host.Sql.Queries[Zed.Portal.Features.Msme.MsmeDashboardController.IncentiveCardsSql] = _ =>
            [new { Id = 7L, Title = "State scheme", Highlight = (string?)null, Details = "x", Department = "MSME Dept", ContactPerson = (string?)null,
                Email = (string?)null, MobileNo = (string?)null, WebLink = "javascript:alert(1)", VideoLink = "https://youtu.be/v",
                ApplicableForBronze = true, ApplicableForSilver = false, ApplicableForGold = false }];
        var json = await _host.CreateClient().GetFromJsonAsync<JsonElement>("/api/public/incentive-cards");
        Assert.Equal("JOINING_REWARD", json.GetProperty("builtIn")[0].GetProperty("card").GetString());
        var card = json.GetProperty("incentives")[0];
        Assert.Equal(JsonValueKind.Null, card.GetProperty("webLink").ValueKind);
        Assert.Equal("https://youtu.be/v", card.GetProperty("videoLink").GetString());
    }
}
