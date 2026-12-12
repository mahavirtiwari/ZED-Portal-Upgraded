using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Mis;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Mis;
using Zed.Portal.Features.Staff.Reports;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.TatDashboard;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (migration 0141): the MIS programme cards, the MoM / ATR tab (meetings and action items, the owners' ATR), the
/// monthly Excel upload (all or nothing) and the owners' monthly e-mail link.
/// </summary>
public sealed class MisMomCardsTests : IDisposable
{
    private const string Dash = "/api/staff/mis-dashboard";
    private const string Meetings = "/api/staff/mis-dashboard/meetings";
    private const string Targets = "/api/staff/mis-targets";
    private const string My = "/api/staff/mis-my";
    private const string Link = "/api/mis-link";
    private const string SettingsSql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings;";

    private readonly TestHost _host = new();
    private string? _masterAccess;
    private int? _ownerOf;
    private string? _ownerUserId = "MASTER1";
    private readonly List<object> _snapshots = [];
    private readonly List<object> _meetings = [];
    private readonly List<object> _actions = [];
    private readonly List<object> _actionOwners = [];
    private readonly List<object> _entries = [];
    private readonly List<object> _links = [];
    private readonly Dictionary<string, string> _settings = new();

    public MisMomCardsTests()
    {
        UsersMastersLogin.Setup(_host);
        var q = _host.Sql.Queries;
        q[TatDashboardAccess.AccessSql] = args => FakeSql.Arg(args, "RoleId") == "7"
            ? [new { DashboardAccess = _masterAccess, DashboardStates = (string?)null }]
            : [new { DashboardAccess = (string?)null, DashboardStates = (string?)null }];
        q[DashboardAdmins.ScreensSql] = _ => [new { ScreenAccess = (string?)null }];
        // 2026-12-12 (approved Dashboards panel): the dashboards come from the login types; the panel starts from the logins' own ticks.
        q[DashboardTypeAccess.StartSql] = _ => [new { RoleId = 7, ScreenAccess = (string?)null, DashboardAccess = _masterAccess }, new { RoleId = 10, ScreenAccess = (string?)null, DashboardAccess = (string?)null }];
        q[MisAccess.OwnerSql] = args => _ownerOf is { } id && FakeSql.Arg(args, "UserId") == "MASTER1" ? [new { OwnerId = id }] : [];
        q[MisStore.GoalsSql] = _ =>
        [
            new { GoalId = 1, Code = "ZED", Name = "ZED", SortOrder = 1, IsActive = true },
            new { GoalId = 2, Code = "LEAN", Name = "Lean", SortOrder = 2, IsActive = true },
            new { GoalId = 3, Code = "SAMAR", Name = "SAMAR", SortOrder = 3, IsActive = true },   // no indicator yet
        ];
        q[MisStore.IndicatorsSql] = _ =>
        [
            new { IndicatorId = 1, GoalId = 1, Code = "REG", Name = "Registrations", Kind = "System", Measure = "registrations", Unit = "Count", TargetScope = "National",
                  OwnerId = (int?)5, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true },
            new { IndicatorId = 2, GoalId = 1, Code = "EVENTS", Name = "Awareness events", Kind = "Owner", Measure = (string?)null, Unit = "Count", TargetScope = "State",
                  OwnerId = (int?)5, GreenAt = 100m, AmberAt = 80m, SortOrder = 2, IsActive = true },
            new { IndicatorId = 3, GoalId = 2, Code = "LEAN_UNITS", Name = "Lean units", Kind = "Owner", Measure = (string?)null, Unit = "Count", TargetScope = "National",
                  OwnerId = (int?)6, GreenAt = 100m, AmberAt = 80m, SortOrder = 1, IsActive = true },
        ];
        q[MisStore.OwnersSql] = _ =>
        [
            new { OwnerId = 5, UserId = _ownerUserId, Name = "Asha Rao", Designation = "Director", Email = "asha@zed.test", MobileNo = "9876543210", IsActive = true },
            new { OwnerId = 6, UserId = (string?)null, Name = "Ravi Lean", Designation = "Officer", Email = "ravi@zed.test", MobileNo = "9876543211", IsActive = true },
        ];
        q[MisStore.SnapshotsSql] = _ => _snapshots;
        q[MisStore.TargetsSql] = _ => [];
        q[MisStore.EntriesSql] = _ => _entries;
        q[MisCardStore.CardsSql] = _ => [new { CardId = 1, GoalId = 1, Code = "ZED_CARD", Name = "ZED card", HeadlineIndicatorId = (int?)2, SortOrder = 1, IsActive = true }];
        q[MisCardStore.MembersSql] = _ => [new { CardId = 1, IndicatorId = 1, SortOrder = 10 }, new { CardId = 1, IndicatorId = 2, SortOrder = 20 }];
        q[MisMeetings.MeetingsSql] = _ => _meetings;
        q[MisMeetings.ActionsSql] = _ => _actions;
        q[MisMeetings.ActionOwnersSql] = _ => _actionOwners;
        q[MisMeetings.InsertMeetingSql] = _ => [new { Id = 11 }];
        q[MisMeetings.InsertActionPrefix] = _ => [new { Id = 21 }];
        q[MisMeetings.UpdateActionPrefix] = _ => [new { Id = 21 }];
        q[MisCardsController.InsertPrefix] = _ => [new { Id = 31 }];
        q[MisOwnerLinks.LinkSql] = args => _links.Where(l => l.GetType().GetProperty("LinkId")!.GetValue(l)!.ToString() == FakeSql.Arg(args, "LinkId"));
        q[MisOwnerLinks.MonthLinksSql] = _ => _links;
        q[MisOwnerLinks.LinksSql] = _ => _links;
        q[MisOwnerLinks.SaveLinkSql] = _ => [new { Id = 41 }];
        q[MisLinkController.MonthNotesSql] = _ => [];
        q[SettingsSql] = _ => _settings.Select(kv => (object)new { SettingKey = kv.Key, SettingValue = kv.Value });
        q[MisMeasures.All.Single(m => m.Code == "registrations").Parts[0].Sql] = _ =>
            [new { MonthStart = MisPeriod.MonthStart(DateTime.Today), StateCode = "9", Value = 12m }];
    }

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> SignInAsync(string userId)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, userId);
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    private static MisStore.IndicatorRow Ind(int id, int goal = 1, string kind = "Owner", string scope = "National", int? owner = 5, bool active = true) =>
        new() { IndicatorId = id, GoalId = goal, Code = "I" + id, Name = "Indicator " + id, Kind = kind, Measure = kind == "System" ? "registrations" : null, Unit = "Count",
                TargetScope = scope, OwnerId = owner, GreenAt = 100, AmberAt = 80, SortOrder = id, IsActive = active };

    private static MisStore.Definitions Defs(params MisStore.IndicatorRow[] indicators) => new(
        [new MisStore.GoalRow { GoalId = 1, Code = "ZED", Name = "ZED", SortOrder = 1, IsActive = true },
         new MisStore.GoalRow { GoalId = 2, Code = "LEAN", Name = "Lean", SortOrder = 2, IsActive = true }],
        indicators,
        [new MisStore.OwnerRow { OwnerId = 5, Name = "Asha Rao", Email = "asha@zed.test", IsActive = true },
         new MisStore.OwnerRow { OwnerId = 6, Name = "Ravi Lean", Email = "ravi@zed.test", IsActive = true },
         new MisStore.OwnerRow { OwnerId = 7, Name = "Gone", Email = "gone@zed.test", IsActive = false }]);

    private static MisStore.TargetRow T(int ind, string type, int no, decimal value, int fy) =>
        new() { IndicatorId = ind, FyStart = (short)fy, StateCode = "", PeriodType = type, PeriodNo = (byte)no, Target = value };

    // ------------------------------------------------------------------ programme cards

    [Fact]
    public void A_card_shows_its_headline_first_with_year_to_date_figures_and_lone_indicators_get_their_own_card()
    {
        var today = new DateTime(2026, 6, 15);   // April, May and June of FY 2026-27 are year to date
        var defs = Defs(Ind(1, kind: "System"), Ind(2), Ind(3, goal: 2, owner: 6), Ind(4, active: false));
        var cards = new MisCardStore.Cards(
            [new MisCardStore.CardRow { CardId = 1, GoalId = 1, Code = "C1", Name = "Card one", HeadlineIndicatorId = 2, SortOrder = 1, IsActive = true }],
            [new MisCardStore.MemberRow { CardId = 1, IndicatorId = 1, SortOrder = 10 }, new MisCardStore.MemberRow { CardId = 1, IndicatorId = 2, SortOrder = 20 },
             new MisCardStore.MemberRow { CardId = 1, IndicatorId = 4, SortOrder = 30 }]);
        var targets = new MisTargetBook([T(1, "Year", 0, 1200, 2026), T(2, "Year", 0, 120, 2026)]);
        MisCell Cell(decimal v) => new(new Dictionary<string, decimal>(), v, false);
        var figures = MisFigures.Of([
            ((1, new DateTime(2026, 4, 1)), Cell(100)), ((1, new DateTime(2026, 5, 1)), Cell(150)), ((1, new DateTime(2026, 7, 1)), Cell(999)),
            ((2, new DateTime(2026, 5, 1)), Cell(20)),
        ]);
        var built = MisCards.Build(defs, cards, targets, figures, 2026, null, today);

        Assert.Equal(2, built.Count);
        var card = built[0];
        Assert.Equal("Card one", card.Name);
        Assert.Equal(2, card.HeadlineIndicatorId);
        Assert.Equal([2, 1], card.Items.Select(i => i.IndicatorId));   // the inactive indicator 4 is left out
        var events = card.Items[0];
        Assert.Equal(20, events.YtdAchieved);
        Assert.Equal(30, events.YtdTarget);   // 3 months of 10
        Assert.Equal(120, events.AnnualTarget);
        Assert.Equal(66.7m, events.Percent);
        Assert.Equal(MisRag.Red, events.Rag);
        var reg = card.Items[1];
        Assert.Equal(250, reg.YtdAchieved);   // July is not year to date yet
        Assert.Equal(300, reg.YtdTarget);
        Assert.Equal(MisRag.Amber, reg.Rag);

        var lone = built[1];
        Assert.Null(lone.CardId);
        Assert.Equal("Lean", lone.GoalName);
        Assert.Null(lone.Items[0].YtdAchieved);   // owner-entered, nothing entered yet
        Assert.Null(lone.Items[0].Rag);
        Assert.Equal(3, MisCards.YtdMonths(2026, today).Count);
        Assert.Equal(12, MisCards.YtdMonths(2025, today).Count);
    }

    [Fact]
    public void A_card_is_checked_and_saved_with_its_indicators()
    {
        var defs = Defs(Ind(1, kind: "System"), Ind(2), Ind(3, goal: 2));
        var cards = new MisCardStore.Cards(
            [new MisCardStore.CardRow { CardId = 1, GoalId = 1, Code = "C1", Name = "Card one", IsActive = true }],
            [new MisCardStore.MemberRow { CardId = 1, IndicatorId = 1, SortOrder = 10 }]);
        MisCardsController.CardRequest Req(params int[] ids) => new(1, "zed_silver", " ZED Silver ", null, [.. ids], 5);

        var (ok, problem) = MisCardsController.Validate(null, Req(2, 3), defs, cards);
        Assert.Null(problem);
        Assert.Equal("ZED_SILVER", ok!.Code);
        Assert.Equal("ZED Silver", ok.Name);
        Assert.Equal(2, ok.Headline);
        Assert.Contains("already on the card Card one", MisCardsController.Validate(null, Req(1, 2), defs, cards).Problem);
        Assert.Null(MisCardsController.Validate(1, Req(1, 2), defs, cards).Problem);   // its own indicator
        Assert.NotNull(MisCardsController.Validate(null, Req(), defs, cards).Problem);
        Assert.NotNull(MisCardsController.Validate(null, Req(99), defs, cards).Problem);
        Assert.NotNull(MisCardsController.Validate(null, Req(2) with { HeadlineIndicatorId = 3 }, defs, cards).Problem);
        Assert.NotNull(MisCardsController.Validate(null, Req(2) with { GoalId = 9 }, defs, cards).Problem);
        Assert.NotNull(MisCardsController.Validate(null, Req(2) with { Code = "1X" }, defs, cards).Problem);

        var insert = MisCardsController.SaveSql(null, [2, 3]);
        Assert.StartsWith(MisCardsController.InsertPrefix, insert);
        Assert.Contains("VALUES (@Id, 2, 10), (@Id, 3, 20); COMMIT; SELECT @Id AS Id;", insert);
        var update = MisCardsController.SaveSql(1, [3]);
        Assert.StartsWith(MisCardsController.UpdatePrefix, update);
        Assert.Contains("DELETE FROM dbo.MisCardIndicators WHERE CardId = @Id;", update);
    }

    [Fact]
    public async Task The_dashboard_lists_the_cards_and_the_admin_edits_them()
    {
        var admin = await SignInAsync("ADMIN1");
        var json = JsonDocument.Parse(await admin.GetStringAsync(Dash + "/cards")).RootElement;
        var cards = json.GetProperty("cards").EnumerateArray().ToList();
        Assert.Equal(2, cards.Count);
        Assert.Equal("ZED card", cards[0].GetProperty("name").GetString());
        Assert.Equal(2, cards[0].GetProperty("items")[0].GetProperty("indicatorId").GetInt32());
        Assert.Equal(["ZED", "Lean"], json.GetProperty("goals").EnumerateArray().Select(g => g.GetProperty("name").GetString()));

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Targets + "/cards")).StatusCode);
        var added = await admin.PostAsJsonAsync(Targets + "/cards", new { goalId = 2, code = "LEAN_CARD", name = "Lean card", indicatorIds = new[] { 3 }, sortOrder = 2 });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith(MisCardsController.InsertPrefix, StringComparison.Ordinal) && c.Name.Contains("(@Id, 3, 10)"));
        var taken = await admin.PostAsJsonAsync(Targets + "/cards", new { goalId = 2, code = "LEAN2", name = "Lean two", indicatorIds = new[] { 1 }, sortOrder = 2 });
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(Targets + "/cards/9")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(Targets + "/cards/1")).StatusCode);

        var master = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Dash + "/cards")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await master.GetAsync(Targets + "/cards")).StatusCode);
    }

    // ------------------------------------------------------------------ MoM / ATR

    [Fact]
    public void Meetings_and_action_items_are_checked()
    {
        var today = new DateTime(2026, 12, 5);
        var owners = Defs().Owners;
        Assert.Null(MisMeetings.Validate(new MisMeetings.MeetingRequest(today, "Review", "A, B", "Notes"), today).Problem);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.MeetingRequest(null, "Review", null, null), today).Problem);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.MeetingRequest(today.AddYears(2), "Review", null, null), today).Problem);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.MeetingRequest(today, "", null, null), today).Problem);

        var (ok, problem) = MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5, 5, 6], today, null, "In progress"), owners, []);
        Assert.Null(problem);
        Assert.Equal([5, 6], ok!.OwnerIds);
        Assert.Equal(MisMeetings.InProgress, ok.Status);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [], null, null, "Open"), owners, []).Problem);
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [7], null, null, "Open"), owners, []).Problem);   // inactive owner
        Assert.Null(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [7], null, null, "Open"), owners, [7]).Problem);    // already on it
        Assert.NotNull(MisMeetings.Validate(new MisMeetings.ActionRequest("Agenda", "Act", [5], null, null, "Done"), owners, []).Problem);

        Assert.NotNull(MisMeetings.Validate(new MisMeetings.AtrRequest(null, "Closed")).Problem);
        Assert.Null(MisMeetings.Validate(new MisMeetings.AtrRequest("Done it", "Closed")).Problem);

        var late = new MisMeetings.ActionRow { ActionId = 1, Status = MisMeetings.Open, Deadline = today.AddDays(-1) };
        Assert.True(MisMeetings.IsOverdue(late, today));
        Assert.False(MisMeetings.IsOverdue(new MisMeetings.ActionRow { Status = MisMeetings.Closed, Deadline = today.AddDays(-1) }, today));
        Assert.False(MisMeetings.IsOverdue(new MisMeetings.ActionRow { Status = MisMeetings.Open, Deadline = today }, today));

        var sql = MisMeetings.SaveActionSql(4, [5, 6]);
        Assert.StartsWith(MisMeetings.UpdateActionPrefix, sql);
        Assert.Contains("INSERT INTO dbo.MisActionOwners (ActionId, OwnerId) VALUES (@Id, 5), (@Id, 6); COMMIT; SELECT @Id AS Id;", sql);
        Assert.StartsWith(MisMeetings.InsertActionPrefix, MisMeetings.SaveActionSql(null, [5]));
    }

    private void AddMeeting(int actionOwner = 5, string status = "Open", int daysToDeadline = -2)
    {
        _meetings.Add(new { MeetingId = 1, MeetingDate = DateTime.Today.AddDays(-10), Title = "November review", Attendees = "Secretary", Notes = (string?)null,
            CreatedBy = "ADMIN1", CreatedOn = DateTime.Today.AddDays(-10), UpdatedBy = (string?)null, UpdatedOn = (DateTime?)null });
        _actions.Add(new { ActionId = 2, MeetingId = 1, SortOrder = 1, Agenda = "Registrations", ActionText = "Run camps", Deadline = (DateTime?)DateTime.Today.AddDays(daysToDeadline),
            Atr = (string?)null, Status = status, ClosedOn = (DateTime?)null, AtrBy = (string?)null, AtrByName = (string?)null, AtrOn = (DateTime?)null });
        _actionOwners.Add(new { ActionId = 2, OwnerId = actionOwner });
    }

    [Fact]
    public async Task The_admin_keeps_the_meetings_and_viewers_only_read_them()
    {
        AddMeeting();
        var admin = await SignInAsync("ADMIN1");
        var json = JsonDocument.Parse(await admin.GetStringAsync(Meetings)).RootElement;
        Assert.True(json.GetProperty("canEdit").GetBoolean());
        var item = json.GetProperty("meetings")[0].GetProperty("actions")[0];
        Assert.True(item.GetProperty("overdue").GetBoolean());
        Assert.Equal("Asha Rao", item.GetProperty("owners")[0].GetProperty("name").GetString());
        Assert.Equal(2, json.GetProperty("owners").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(Meetings, new { meetingDate = DateTime.Today, title = "December review" })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == MisMeetings.InsertMeetingSql && FakeSql.Arg(c.Args, "Title") == "December review");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Meetings, new { title = "No date" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(Meetings + "/9", new { meetingDate = DateTime.Today, title = "x" })).StatusCode);

        var add = await admin.PostAsJsonAsync(Meetings + "/1/actions", new { agenda = "Lean", action = "Visit units", ownerIds = new[] { 6 }, status = "Open" });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith(MisMeetings.InsertActionPrefix, StringComparison.Ordinal));
        Assert.Equal("2", FakeSql.Arg(call.Args, "SortOrder"));   // after the meeting's item 1
        Assert.Contains("(@Id, 6)", call.Name);
        var close = await admin.PutAsJsonAsync(Meetings + "/actions/2", new { agenda = "Registrations", action = "Run camps", ownerIds = new[] { 5 }, status = "Closed" });
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);   // the editor may close without an ATR
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(Meetings + "/actions/2")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(Meetings + "/1")).StatusCode);

        _masterAccess = "main:mis-dashboard";
        var viewer = await SignInAsync("MASTER1");
        Assert.False(JsonDocument.Parse(await viewer.GetStringAsync(Meetings)).RootElement.GetProperty("canEdit").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(Meetings, new { meetingDate = DateTime.Today, title = "x" })).StatusCode);
        _masterAccess = null;
        var none = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync(Meetings)).StatusCode);
    }

    [Fact]
    public async Task An_action_item_linked_to_an_indicator_shows_its_figure_and_counts_on_the_scorecard()
    {
        AddMeeting(daysToDeadline: 5);
        _actions.Add(new { ActionId = 4, MeetingId = 1, SortOrder = 2, Agenda = "Registrations", ActionText = "Camps in UP", Deadline = (DateTime?)null, Atr = (string?)null,
            Status = "InProgress", ClosedOn = (DateTime?)null, AtrBy = (string?)null, AtrByName = (string?)null, AtrOn = (DateTime?)null, IndicatorId = (int?)1 });
        _actions.Add(new { ActionId = 5, MeetingId = 1, SortOrder = 3, Agenda = "Registrations", ActionText = "Done", Deadline = (DateTime?)null, Atr = "Done",
            Status = "Closed", ClosedOn = (DateTime?)DateTime.Today, AtrBy = (string?)null, AtrByName = (string?)null, AtrOn = (DateTime?)null, IndicatorId = (int?)1 });
        _actionOwners.Add(new { ActionId = 4, OwnerId = 5 });
        var admin = await SignInAsync("ADMIN1");

        var dash = JsonDocument.Parse(await admin.GetStringAsync(Dash)).RootElement;
        var open = dash.GetProperty("openActions").EnumerateArray().ToList();
        Assert.Single(open);
        Assert.Equal(4, open[0].GetProperty("item").GetProperty("actionId").GetInt32());
        Assert.Equal(1, open[0].GetProperty("item").GetProperty("indicatorId").GetInt32());
        // The Goal filter lists the goals with an active indicator only.
        Assert.Equal(["ZED", "Lean"], dash.GetProperty("options").GetProperty("goals").EnumerateArray().Select(g => g.GetProperty("name").GetString()));

        var meetings = JsonDocument.Parse(await admin.GetStringAsync(Meetings)).RootElement;
        Assert.Equal(3, meetings.GetProperty("indicators").GetArrayLength());
        var figure = meetings.GetProperty("figures").EnumerateArray().Single();
        Assert.Equal(1, figure.GetProperty("indicatorId").GetInt32());
        Assert.Equal(12, figure.GetProperty("achieved").GetDecimal());

        var add = await admin.PostAsJsonAsync(Meetings + "/1/actions", new { agenda = "Lean", action = "Visit units", ownerIds = new[] { 6 }, status = "Open", indicatorId = 3 });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        Assert.Equal("3", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith(MisMeetings.InsertActionPrefix, StringComparison.Ordinal)).Args, "IndicatorId"));
        var bad = await admin.PostAsJsonAsync(Meetings + "/1/actions", new { agenda = "Lean", action = "Visit units", ownerIds = new[] { 6 }, status = "Open", indicatorId = 99 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task An_owner_writes_the_atr_of_its_own_items_on_my_targets()
    {
        AddMeeting();
        _actions.Add(new { ActionId = 3, MeetingId = 1, SortOrder = 2, Agenda = "Lean", ActionText = "Not mine", Deadline = (DateTime?)null, Atr = (string?)null, Status = "Open",
            ClosedOn = (DateTime?)null, AtrBy = (string?)null, AtrByName = (string?)null, AtrOn = (DateTime?)null });
        _actionOwners.Add(new { ActionId = 3, OwnerId = 6 });
        _ownerOf = 5;
        var client = await SignInAsync("MASTER1");
        var mine = JsonDocument.Parse(await client.GetStringAsync(My + "/actions")).RootElement;
        Assert.Equal(1, mine.GetArrayLength());
        Assert.Equal("November review", mine[0].GetProperty("meetingTitle").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(My + "/actions/2", new { status = "Closed" })).StatusCode);   // closing needs the ATR
        var ok = await client.PutAsJsonAsync(My + "/actions/2", new { atr = "Three camps held", status = "Closed" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = _host.Sql.Calls.Last(c => c.Name == MisMeetings.SaveAtrSql);
        Assert.Equal("Closed", FakeSql.Arg(saved.Args, "Status"));
        Assert.Equal("MASTER1", FakeSql.Arg(saved.Args, "By"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(My + "/actions/3", new { atr = "x", status = "Open" })).StatusCode);
    }

    // ------------------------------------------------------------------ monthly Excel upload

    private static ByteArrayContent Xlsx(params string?[][] rows)
    {
        var header = MisUpload.Spec.Columns.Select(c => c.Name).ToList();
        var bytes = XlsxWriter.Write([new XlsxSheet("MIS values", header, rows.Select(r => (IReadOnlyList<object?>)r.Cast<object?>().ToList()))]);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(XlsxWriter.ContentType);
        return file;
    }

    private static MultipartFormDataContent Upload(ByteArrayContent file) => new() { { file, "file", "values.xlsx" } };

    [Fact]
    public void A_row_of_the_upload_is_checked_and_put_in_stored_form()
    {
        Assert.Equal("2026-11", MisUpload.MonthText("2026-11"));
        Assert.Equal("2026-11", MisUpload.MonthText("Nov 2026"));
        Assert.Equal("2026-11", MisUpload.MonthText("01/11/2026"));
        Assert.Equal("2026-11", MisUpload.MonthText(new DateTime(2026, 11, 1).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Null(MisUpload.MonthText("someday"));

        var today = new DateTime(2026, 12, 5);
        var ctx = MisUpload.ContextOf([Ind(2, scope: "State"), Ind(3)], [new MisStore.SnapshotRow { MonthStart = new DateTime(2026, 10, 1) }], today);
        SheetRowContext Row(params string[] cells) { var r = new SheetRowContext(2, cells, null); MisUpload.Validate(r, ctx); return r; }

        var ok = Row("I2", "2026-11", "9", "", "", "1,250.5", "Camps");
        Assert.Empty(ok.Errors);
        Assert.Equal("Indicator 2", ok.Cells[MisUpload.NameCol]);
        Assert.Equal("1250.5", ok.Cells[MisUpload.AchievedCol]);
        Assert.Equal("new", MisUpload.ResultOf(ok));
        Assert.Equal("skipped", MisUpload.ResultOf(Row("I3", "2026-11", "", "", "", "", "")));
        Assert.Contains(Row("I9", "2026-11", "", "", "", "1", "").Errors, e => e.Contains("not one of the indicators"));
        Assert.Contains(Row("I3", "2027-01", "", "", "", "1", "").Errors, e => e.Contains("month after the current one"));
        Assert.Contains(Row("I3", "2026-10", "", "", "", "1", "").Errors, e => e.Contains("frozen"));
        Assert.Contains(Row("I3", "2026-11", "9", "", "", "1", "").Errors, e => e.Contains("national"));
        Assert.Contains(Row("I3", "2026-11", "", "", "", "-1", "").Errors, e => e.Contains("0 or more"));
        Assert.Contains(Row("I3", "2026-11", "", "", "", "1.234", "").Errors, e => e.Contains("2 decimals"));
        Assert.Contains(Row("I3", "x", "", "", "", "1", "").Errors, e => e.Contains("YYYY-MM"));
    }

    [Fact]
    public async Task An_upload_with_an_error_saves_nothing_and_a_clean_one_saves_every_row()
    {
        var month = DateTime.Today.ToString("yyyy-MM");
        _entries.Add(new { EntryId = 1, IndicatorId = 3, MonthStart = MisPeriod.MonthStart(DateTime.Today), StateCode = "", Achieved = 4m, Remark = (string?)null,
            ProofPath = (string?)null, ProofName = (string?)null, EnteredBy = "x", EnteredByName = (string?)null, OnBehalf = true, EnteredOn = DateTime.Today });
        var admin = await SignInAsync("ADMIN1");

        var template = await admin.GetAsync(Targets + "/upload/template");
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        Assert.Equal(XlsxWriter.ContentType, template.Content.Headers.ContentType!.MediaType);

        var bad = Xlsx(["EVENTS", month, "9", "", "", "3", "Camps"], ["LEAN_UNITS", month, "", "", "", "abc", ""]);
        var check = JsonDocument.Parse(await (await admin.PostAsync(Targets + "/upload/check", Upload(bad))).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, check.GetProperty("new").GetInt32());
        Assert.Equal(1, check.GetProperty("errors").GetInt32());
        var refused = JsonDocument.Parse(await (await admin.PostAsync(Targets + "/upload/apply",
            Upload(Xlsx(["EVENTS", month, "9", "", "", "3", "Camps"], ["LEAN_UNITS", month, "", "", "", "abc", ""])))).Content.ReadAsStringAsync()).RootElement;
        Assert.False(refused.GetProperty("saved").GetBoolean());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == MisUpload.ApplySql);

        var good = await admin.PostAsync(Targets + "/upload/apply",
            Upload(Xlsx(["events", month, "09", "", "", "3", "Camps"], ["LEAN_UNITS", month, "", "", "", "4", ""], ["LEAN_UNITS", DateTime.Today.AddMonths(-1).ToString("yyyy-MM"), "", "", "", "", ""])));
        var saved = JsonDocument.Parse(await good.Content.ReadAsStringAsync()).RootElement;
        Assert.True(saved.GetProperty("saved").GetBoolean());
        Assert.Equal(1, saved.GetProperty("added").GetInt32());
        Assert.Equal(1, saved.GetProperty("check").GetProperty("unchanged").GetInt32());
        Assert.Equal(1, saved.GetProperty("check").GetProperty("skipped").GetInt32());
        var call = _host.Sql.Calls.Single(c => c.Name == MisUpload.ApplySql);
        var rows = JsonDocument.Parse(FakeSql.Arg(call.Args, "Rows")!).RootElement;
        Assert.Equal(1, rows.GetArrayLength());
        Assert.Equal(2, rows[0].GetProperty("i").GetInt32());
        Assert.Equal("9", rows[0].GetProperty("s").GetString());
        Assert.Equal("True", FakeSql.Arg(call.Args, "OnBehalf"));

        // An owner uploads its own indicators only.
        _ownerOf = 5;
        var owner = await SignInAsync("MASTER1");
        var other = JsonDocument.Parse(await (await owner.PostAsync(My + "/upload/check", Upload(Xlsx(["LEAN_UNITS", month, "", "", "", "4", ""])))).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, other.GetProperty("errors").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(Targets + "/upload/check", new MultipartFormDataContent())).StatusCode);
    }

    // ------------------------------------------------------------------ the owners' monthly e-mail link

    private string LinkToken(int linkId = 41, int days = 14) => _host.Services.GetRequiredService<MisOwnerLinks>().Token(linkId, days);

    private void AddLink(int ownerId = 6, int expiresInDays = 10) =>
        _links.Add(new { LinkId = 41, OwnerId = ownerId, MonthStart = MisPeriod.MonthStart(DateTime.Today), Email = "ravi@zed.test", SentOn = DateTime.Today, SentBy = "SYSTEM",
            ExpiresOn = DateTime.Now.AddDays(expiresInDays), UsedOn = (DateTime?)null });

    [Fact]
    public async Task The_link_opens_the_owners_month_without_a_sign_in()
    {
        AddLink();
        var anon = await _host.CreateBrowserAsync();
        var t = LinkToken();
        var json = JsonDocument.Parse(await anon.GetStringAsync(Link + "?t=" + Uri.EscapeDataString(t))).RootElement;
        Assert.Equal("Ravi Lean", json.GetProperty("ownerName").GetString());
        Assert.Equal(3, json.GetProperty("indicators").EnumerateArray().Single().GetProperty("indicatorId").GetInt32());
        Assert.Contains(_host.Sql.Calls, c => c.Name == MisOwnerLinks.MarkUsedSql);

        // The month is the link's; another owner's indicator is refused, the rest is saved.
        var save = await anon.PutAsJsonAsync(Link + "/save", new
        {
            t,
            entries = new object[] { new { indicatorId = 3, stateCode = "", achieved = 7, remark = "From the link" }, new { indicatorId = 2, stateCode = "9", achieved = 1 } },
            notes = new[] { new { indicatorId = 3, note = "Good month", action = (string?)null } },
        });
        Assert.True(save.StatusCode == HttpStatusCode.OK, await save.Content.ReadAsStringAsync());
        var result = JsonDocument.Parse(await save.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(2, result.GetProperty("saved").GetInt32());
        Assert.Equal(2, result.GetProperty("problems")[0].GetProperty("indicatorId").GetInt32());   // Asha's
        var saved = _host.Sql.Calls.Last(c => c.Name == MisWrites.SaveEntrySql);
        Assert.Equal(MisLinkController.EnteredBy, FakeSql.Arg(saved.Args, "EnteredBy"));
        Assert.Equal("Ravi Lean", FakeSql.Arg(saved.Args, "EnteredByName"));
        Assert.Equal(MisPeriod.MonthStart(DateTime.Today).ToString(), FakeSql.Arg(saved.Args, "MonthStart"));
        Assert.Contains(_host.Sql.Calls, c => c.Name == MisWrites.SaveNoteSql && FakeSql.Arg(c.Args, "EnteredBy") == MisLinkController.EnteredBy);

        Assert.Equal(HttpStatusCode.BadRequest, (await anon.GetAsync(Link + "?t=forged")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.GetAsync(Link + "?t=" + Uri.EscapeDataString(LinkToken(99)))).StatusCode);
    }

    [Fact]
    public async Task An_expired_link_or_an_owner_with_a_login_is_refused()
    {
        AddLink(expiresInDays: -1);
        var anon = await _host.CreateBrowserAsync();
        var expired = await anon.GetAsync(Link + "?t=" + Uri.EscapeDataString(LinkToken()));
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Contains("expired", await expired.Content.ReadAsStringAsync());

        _links.Clear();
        AddLink(ownerId: 5);   // Asha has a portal login
        var login = await anon.GetAsync(Link + "?t=" + Uri.EscapeDataString(LinkToken()));
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
        Assert.Contains("My Targets", await login.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_owner_writes_its_atr_from_the_link()
    {
        AddLink();
        AddMeeting(actionOwner: 6);
        var anon = await _host.CreateBrowserAsync();
        var t = LinkToken();
        var json = JsonDocument.Parse(await anon.GetStringAsync(Link + "?t=" + Uri.EscapeDataString(t))).RootElement;
        Assert.Equal(1, json.GetProperty("actions").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await anon.PutAsJsonAsync(Link + "/actions/2", new { t, atr = "Visited", status = "InProgress" })).StatusCode);
        Assert.Equal(MisLinkController.EnteredBy, FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == MisMeetings.SaveAtrSql).Args, "By"));
        Assert.Equal(HttpStatusCode.NotFound, (await anon.PutAsJsonAsync(Link + "/actions/9", new { t, atr = "x", status = "Open" })).StatusCode);
    }

    [Fact]
    public async Task The_links_go_to_the_owners_without_a_login_once_a_month_and_the_admin_sends_them_again()
    {
        var defs = Defs(Ind(2), Ind(3, owner: 6));
        Assert.Equal([5, 6], MisOwnerLinks.Eligible(defs, new MisMeetings.All([], [], [])).Select(o => o.OwnerId));   // no logins here; 7 is switched off
        Assert.Equal([6], MisOwnerLinks.Eligible(Defs(Ind(3, owner: 6)), new MisMeetings.All([], [], [])).Select(o => o.OwnerId));   // 5 has nothing to enter
        Assert.Equal(25, MisOwnerLinks.Day(null));
        Assert.Equal(14, MisOwnerLinks.Days("0"));
        Assert.Equal(30, MisOwnerLinks.Days("30"));

        // The sweep: off until switched on, then from the day of the month, once per owner and month.
        using (var scope = _host.Services.CreateScope())
            Assert.Equal(0, await MisOwnerLinkSweepService.RunAsync(scope.ServiceProvider, DateTime.Today, default));
        _settings[MisOwnerLinks.EnabledSetting] = "1";
        _settings[MisOwnerLinks.DaySetting] = "1";
        using (var scope = _host.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<Zed.Core.Data.IPortalSettings>();
            await settings.SetAsync("Refresh", null, "test");   // drops the cached settings
            Assert.Equal(1, await MisOwnerLinkSweepService.RunAsync(scope.ServiceProvider, DateTime.Today, default));
        }
        var queued = _host.Sql.Calls.Single(c => c.Name == MisMonthlyMail.QueueSql);
        Assert.Equal("ravi@zed.test", FakeSql.Arg(queued.Args, "Recipients"));
        Assert.Contains("/mis/enter?t=", FakeSql.Arg(queued.Args, "Body"));
        Assert.Equal(MisOwnerLinkMailer.Source, FakeSql.Arg(queued.Args, "Source"));

        AddLink();
        using (var scope = _host.Services.CreateScope())
            Assert.Equal(0, await MisOwnerLinkSweepService.RunAsync(scope.ServiceProvider, DateTime.Today, default));   // sent this month already

        var admin = await SignInAsync("ADMIN1");
        var page = JsonDocument.Parse(await admin.GetStringAsync(Targets + "/owner-links")).RootElement;
        Assert.True(page.GetProperty("owners")[0].GetProperty("sentThisMonth").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(Targets + "/owner-links/send", new { ownerId = 6 })).StatusCode);
        Assert.Equal(2, _host.Sql.Calls.Count(c => c.Name == MisMonthlyMail.QueueSql));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Targets + "/owner-links/send", new { ownerId = 5 })).StatusCode);   // has a login
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(Targets + "/owner-links/settings", new { enabled = true, day = 20, days = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(Targets + "/owner-links/settings", new { enabled = true, day = 31, days = 10 })).StatusCode);

        _masterAccess = "main:mis-edit";
        var editor = await SignInAsync("MASTER1");
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync(Targets + "/owner-links")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync(Targets + "/owner-links/settings", new { enabled = true, day = 20, days = 10 })).StatusCode);
    }
}
