using System.Net.Http.Json;
using System.Text.Json;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Consultancy.Milestones;

namespace Zed.Consultancy.Api.Tests;

/// <summary>2026-11-21: the Consultancy Master Admin UI audit (attendance pairing, consultant-app photos, payments received).</summary>
public sealed class ConsultancyAuditTests : IDisposable
{
    private readonly TestHost _host = new();

    public ConsultancyAuditTests() => ConsultancyLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private static MilestoneAttendance.Punch P(string type, string stamp, string id = "ZEDCC4631", string milestone = "1", string? photo = null) =>
        new() { ConsultantId = id, MileStoneNo = milestone, AttendanceType = type, Stamp = stamp, PhotoId = photo ?? type + stamp.Replace(" ", "").Replace(",", "").Replace(":", "") };

    [Fact]
    public void A_punch_out_pairs_with_the_latest_punch_in_before_it_and_no_duration_is_negative()
    {
        var rows = MilestoneAttendance.Build(
        [
            P("LOGIN", "Nov 17, 2026 9:00 AM"),
            P("LOGOUT", "Nov 17, 2026 4:42 PM"),
            P("LOGIN", "Nov 17, 2026 5:14 PM"),   // after the punch-out: no punch-out of its own
            P("LOGIN", "Nov 18, 2026 10:00 AM"),
            P("LOGIN", "Nov 18, 2026 10:30 AM"),
            P("LOGOUT", "Nov 18, 2026 1:00 PM"),
            P("LOGOUT", "Nov 19, 2026 6:00 PM"),  // no punch-in that day
        ], id => "/photo/" + id);

        Assert.Equal(5, rows.Count);
        Assert.Equal(("09:00 AM", "04:42 PM", 7, 42), ((string?)rows[0]["LoginTime"], (string?)rows[0]["LogoutTime"], (int?)rows[0]["NoOfHours"], (int?)rows[0]["NoOfMinutes"]));
        Assert.Equal("05:14 PM", rows[1]["LoginTime"]);
        Assert.Null(rows[1]["LogoutTime"]);
        Assert.Null(rows[1]["NoOfHours"]);
        // Day 2: the 10:00 punch-in stays open, the 13:00 punch-out pairs with 10:30.
        Assert.Equal(("10:00 AM", (string?)null), ((string?)rows[2]["LoginTime"], (string?)rows[2]["LogoutTime"]));
        Assert.Equal(("10:30 AM", "01:00 PM", 2, 30), ((string?)rows[3]["LoginTime"], (string?)rows[3]["LogoutTime"], (int?)rows[3]["NoOfHours"], (int?)rows[3]["NoOfMinutes"]));
        Assert.Equal(2, rows[3]["RowNumber"]);
        Assert.Null(rows[4]["LoginTime"]);
        Assert.Equal("06:00 PM", rows[4]["LogoutTime"]);
        Assert.Equal(3, rows[4]["RowNumber"]);
        // Dates only.
        Assert.Equal("November 17, 2026", rows[0]["TimeStamps"]);
        Assert.All(rows, r => Assert.True(r["NoOfMinutes"] is null || (int)r["NoOfMinutes"]! >= 0));
        Assert.StartsWith("/photo/LOGIN", (string)rows[0]["LoginPhotoUrl"]!);
    }

    /// <summary>
    /// 2026-12-17 (the user: "Breaks stay allowed ... the visit ends only with a punch-out after the closing meeting is held"): on the
    /// closing meeting's day a punch-out before it is a break, the first one after it ends the visit; other days are not marked.
    /// </summary>
    [Fact]
    public void On_the_closing_day_a_punch_out_before_the_closing_meeting_is_a_break_and_the_first_after_it_ends_the_visit()
    {
        var rows = MilestoneAttendance.Build(
        [
            P("LOGIN", "Dec 16, 2026 9:00 AM"),
            P("LOGOUT", "Dec 16, 2026 6:00 PM"),   // an earlier day
            P("LOGIN", "Dec 17, 2026 9:00 AM"),
            P("LOGOUT", "Dec 17, 2026 1:00 PM"),   // lunch, before the closing meeting
            P("LOGIN", "Dec 17, 2026 2:00 PM"),
            P("LOGOUT", "Dec 17, 2026 4:00 PM"),   // the app's punch-out right after the closing meeting (4:00:40 PM): minutes only
            P("LOGIN", "Dec 17, 2026 5:40 PM"),
            P("LOGOUT", "Dec 17, 2026 5:50 PM"),
            P("LOGIN", "Dec 17, 2026 9:00 AM", milestone: "2"),
            P("LOGOUT", "Dec 17, 2026 1:00 PM", milestone: "2"),   // milestone 2 has no closing meeting yet
        ], id => "/photo/" + id, closings: new Dictionary<string, DateTime> { ["1"] = new(2026, 12, 17, 16, 0, 40) });

        string? Kind(string milestone, string date, string logout) =>
            (string?)rows.Single(r => (string?)r["MileStoneNo"] == milestone && (string?)r["TimeStamps"] == date && (string?)r["LogoutTime"] == logout)["LogoutKind"];
        Assert.Null(Kind("1", "December 16, 2026", "06:00 PM"));
        Assert.Equal("Break", Kind("1", "December 17, 2026", "01:00 PM"));
        Assert.Equal("VisitEnd", Kind("1", "December 17, 2026", "04:00 PM"));
        Assert.Null(Kind("1", "December 17, 2026", "05:50 PM"));
        Assert.Null(Kind("2", "December 17, 2026", "01:00 PM"));

        // The milestone page takes each milestone's first closing meeting row (SP_ASSESSMENT_SA_DETAILS set 3).
        var times = MilestoneReviewController.ClosingTimes(
        [
            new Dictionary<string, object?> { ["NcCount"] = 1, ["CreatedDate"] = new DateTime(2026, 12, 17, 16, 5, 0) },
            new Dictionary<string, object?> { ["NcCount"] = 1, ["CreatedDate"] = new DateTime(2026, 12, 17, 16, 0, 40) },
            new Dictionary<string, object?> { ["NcCount"] = 2, ["CreatedDate"] = null },
        ]);
        Assert.Equal(new DateTime(2026, 12, 17, 16, 0, 40), Assert.Single(times).Value);
    }

    [Fact]
    public void Consultant_app_files_are_found_in_the_mobile_apis_own_folder()
    {
        var temp = Directory.CreateTempSubdirectory("zed-cons-app-");
        try
        {
            var portalRoot = Directory.CreateDirectory(Path.Combine(temp.FullName, "portal")).FullName;
            var appRoot = Path.Combine(temp.FullName, "consultancymobileapi-storage");
            var folder = Directory.CreateDirectory(Path.Combine(appRoot, "Attendance", "ZEDM000005", "Silver")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "ZEDCC46311794913956736.jpg"), [0xFF, 0xD8, 0xFF]);
            const string path = "consultancymobileapi/Attendance/ZEDM000005/Silver/ZEDCC46311794913956736.jpg";

            // Only the portal's root (the old lookup): not found.
            Assert.Null(MilestoneFiles.Find(MilestoneFiles.Roots(temp.FullName, portalRoot, null), path, "ZEDM000005"));
            // With the consultant mobile API's root: found, without the consultancymobileapi folder.
            var found = MilestoneFiles.Find(MilestoneFiles.Roots(temp.FullName, portalRoot, appRoot), path, "ZEDM000005");
            Assert.Equal(Path.Combine(folder, "ZEDCC46311794913956736.jpg"), found);
            // A path leaving the roots is never served.
            Assert.Null(MilestoneFiles.Find(MilestoneFiles.Roots(temp.FullName, portalRoot, appRoot), "consultancymobileapi/Attendance/../../x.jpg", "ZEDM000005"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Payments_received_show_the_level_and_milestone_of_the_milestone_row_and_filter_on_them()
    {
        // 2026-12-10 (approved redesign): read from MsmePaymentInfo (Milestone as a number), orders matched by milestone.
        _host.Sql.Queries["SELECT P.Id, LTRIM(RTRIM(P.ZedId))"] = _ =>
        [
            new { Id = 7, ZedId = "ZEDM000005", Certification = "Bronze", Milestone = (int?)5, PaymentType = "ZeroAmount", UseCoupon = "Yes", AmountPaid = 0m, StateShare = 11800m, Total = 59000m, UnitShare = 0m },
            new { Id = 8, ZedId = "ZEDM000006", Certification = "Gold", Milestone = (int?)2, PaymentType = "PaymentGateway", UseCoupon = "No", GatewayAmount = 5900m, Total = 59000m, UnitShare = 5900m },
        ];
        // 2026-12-17: the level read counts an earlier round (GoldR1) as its level (c6126ba0).
        _host.Sql.Queries["SELECT P.Id, (CASE WHEN H.Certification"] = _ => [new { Id = 7, Level = "Silver", MileStone = 1 }];
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");

        var page = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received");
        var rows = page.GetProperty("rows");
        Assert.Equal("Silver", rows[0].GetProperty("certification").GetString());
        Assert.Equal(1, rows[0].GetProperty("milestone").GetInt32());
        Assert.Equal(11800m, rows[0].GetProperty("stateShare").GetDecimal());
        // A payment without a matching milestone row keeps its own values.
        Assert.Equal("Gold", rows[1].GetProperty("certification").GetString());
        Assert.Contains("X.MileStoneNumber = P.MileStoneNum", _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT P.Id, LTRIM(RTRIM(P.ZedId))", StringComparison.Ordinal)).Name);
        // The strip is by milestone.
        Assert.Equal(["1", "2"], page.GetProperty("summary").GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("key").GetString()!).ToArray());

        // The level filter is applied after the mapping (the query is asked for every level), Bronze is not a handholding level.
        var silver = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?certification=Silver");
        Assert.Equal(1, silver.GetProperty("total").GetInt32());
        Assert.Null(FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT P.Id, LTRIM(RTRIM(P.ZedId))", StringComparison.Ordinal)).Args, "Level"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?certification=Bronze")).StatusCode);

        // 2026-12-10 (the user: "milestone-wise filters"): the milestone filter, also on the mapped milestone.
        var first = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?milestone=1");
        Assert.Equal("ZEDM000005", Assert.Single(first.GetProperty("rows").EnumerateArray()).GetProperty("zedId").GetString());
        var second = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/payments-received?milestone=2");
        Assert.Equal("ZEDM000006", Assert.Single(second.GetProperty("rows").EnumerateArray()).GetProperty("zedId").GetString());
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/payments-received?milestone=5")).StatusCode);
    }

    [Fact]
    public async Task The_consultants_milestone_counts_are_read_per_consultant()
    {
        _host.Sql.Queries["SELECT X.ConsultantId AS UserId"] = _ => [new { UserId = "ZEDCC4631", M1 = 0, M2 = 0, M3 = 0, InProgress = 1 }];
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var rows = await master.GetFromJsonAsync<List<Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.ConsultantMilestones>>(
            "/api/staff/dashboard/consultant-milestones");
        Assert.Equal("ZEDCC4631", rows![0].UserId);
        Assert.Equal(1, rows[0].InProgress);
        // A consultant organisation: its own allotments only.
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        await co.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/consultant-milestones");
        Assert.Equal("CO1", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT X.ConsultantId", StringComparison.Ordinal)).Args, "AgencyId"));
    }

    [Fact]
    public void Milestones_count_from_the_level_row_that_moves_one_to_three()
    {
        // 2026-11-21 (review): one milestone row per unit and level, NcCount = the milestone reached (1 -> 3).
        var cards = Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.HandholdingCardsSql;
        Assert.Contains("CASE WHEN MileStone >= 1 THEN ZedId END) AS M1Paid", cards);
        Assert.Contains("(MileStone > 1 OR CertificationStatus = 100) THEN ZedId END) AS M1Done", cards);
        Assert.Contains("(MileStone > 2 OR (MileStone = 2 AND CertificationStatus = 100)) THEN ZedId END) AS M2Done", cards);
        var consultants = Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.ConsultantMilestonesSql;
        Assert.Contains("C.NcCount > 1 OR (C.NcCount = 1 AND C.CertificationStatus = 100)", consultants);
        // A payment record with a handholding level and milestone keeps its own values; only broken ones are mapped.
        // 2026-12-17: an earlier round's label (GoldR1) is read as its level first (c6126ba0).
        Assert.Contains("WHERE P.Id IN @Ids AND (ISNULL((CASE WHEN P.Certification LIKE 'Silver[R][0-9]%' THEN 'Silver' WHEN P.Certification LIKE 'Gold[R][0-9]%' THEN 'Gold' WHEN P.Certification LIKE 'ZEDX[R][0-9]%' THEN 'ZEDX' ELSE LTRIM(RTRIM(P.Certification)) END), '') NOT IN ('Silver', 'Gold', 'ZEDX') OR ISNULL(P.MileStoneNum, 0) NOT BETWEEN 1 AND 3)",
            Zed.Portal.Features.Staff.Dashboard.PaymentsDashboardController.HandholdingMilestoneSql);
    }
}
