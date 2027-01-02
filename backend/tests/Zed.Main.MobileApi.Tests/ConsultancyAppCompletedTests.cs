using System.Globalization;
using System.Text;
using System.Text.Json;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;
using Zed.Main.MobileApi.Controllers.Consultancy;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-04 (approved): SA/CompletedCases, the consultant app's "Completed" list of My cases, paged on the server (20 per
/// page) with the total, search, year and level, and the team of the page's rows only.
/// </summary>
public sealed class ConsultancyAppCompletedTests : IDisposable
{
    private const string Password = "Consult#1";
    private const string Lead = "ZEDCC0001";
    private const string Co = "ZEDCC1019";
    private readonly ConsultancyAppHost _t = new();
    private bool _active = true;
    private int _total = 45;

    public ConsultancyAppCompletedTests()
    {
        _t.Settings["Mobile:AppTokenKey"] = AppTokenTests.Key;
        _t.Fake.Procs["SP_APP_SA_CHECK_LOGIN_V2"] = args => FakeSql.Arg(args, "Password") is Password
            ? FakeSql.Sets([new Dictionary<string, object?> { ["StatusCode"] = "0", ["ErrorMessage"] = ConsultancySAController.NotAllocated }])
            : FakeSql.Sets([new Dictionary<string, object?> { ["StatusCode"] = "0", ["ErrorMessage"] = "Invalid Credentials. Please check" }]);
        _t.Fake.Queries[ConsultancySAController.SignInUserSql] = args => FakeSql.Arg(args, "Password") is Password
            ? [new Dictionary<string, object?>
            {
                ["UserId"] = FakeSql.Arg(args, "UserId"), ["Password"] = Password, ["RoleId"] = 3, ["UserName"] = "Mahavir Tiwari", ["Email"] = "lead@zed.test",
                ["MobileNo"] = "9810011122", ["CreatedBy"] = "ZEDCO0001", ["IsActive"] = true, ["SiteVerification"] = true, ["FinancialVerification"] = false,
            }]
            : [];
        _t.Fake.Queries[SaAppData.AssessorSql] = args => FakeSql.Arg(args, "UserId") is Lead or Co
            ? [new { UserId = FakeSql.Arg(args, "UserId"), RoleId = 3, IsActive = _active, SiteVerification = true }]
            : [];
        _t.Fake.Queries[ConsultancyCompletedData.CountSql] = _ => [_total];
        _t.Fake.Queries[ConsultancyCompletedData.PageSql] = args =>
        {
            var offset = int.Parse(FakeSql.Arg(args, "Offset")!, CultureInfo.InvariantCulture);
            var size = int.Parse(FakeSql.Arg(args, "PageSize")!, CultureInfo.InvariantCulture);
            return Enumerable.Range(offset, Math.Max(0, Math.Min(size, _total - offset))).Select(i => Row(i + 1));
        };
        _t.Fake.Queries[ConsultancyCompletedData.TeamSql] = _ =>
        [
            new { ZedId = "ZEDMSME000001", Certification = "Silver", NcCount = 1, CoAssessorId = Co, UserName = "Co Name", Email = "co@zed.test", MobileNo = "9850499001" },
            new { ZedId = "ZEDMSME000001", Certification = "Silver", NcCount = 1, CoAssessorId = Lead, UserName = "Lead Name", Email = "lead@zed.test", MobileNo = "9810011122" },
            // Another milestone of the unit: not this row's team.
            new { ZedId = "ZEDMSME000001", Certification = "Silver", NcCount = 2, CoAssessorId = "ZEDCC0007", UserName = "Other Co", Email = (string?)null, MobileNo = (string?)null },
        ];
        _t.Fake.Queries[ConsultancyCompletedData.YearsSql] = _ => [2026, 2025];
    }

    public void Dispose() => _t.Dispose();

    /// <summary>Row <paramref name="id"/> of the page query: unit n, milestone 1 (status 100) of a lead (Lead), completed n days ago.</summary>
    private static object Row(int id, string lead = Lead) => new
    {
        Id = id, ZedId = "ZEDMSME" + id.ToString("000000", CultureInfo.InvariantCulture), Certification = id % 2 == 0 ? "Gold" : "Silver", NcCount = 1,
        CertificationStatus = 100, CertificationStatusDate = new DateTime(2026, 11, 30).AddDays(-id), AssessmentDate = new DateTime(2026, 10, 1, 10, 0, 0),
        BdsFromDate = new DateTime(2026, 10, 1), BdsToDate = new DateTime(2026, 10, 3), SendBackStatus = 0, CompletedDate = new DateTime(2026, 11, 30).AddDays(-id),
        SiteAssessorId = lead, LeadName = "Lead Name", LeadEmail = "lead@zed.test", LeadMobile = "9810011122",
        EnterpriseName = "Unit " + id.ToString(CultureInfo.InvariantCulture), UnitName = "Plant 1", Address = "12, MG Road", District = "Pune", State = "Maharashtra",
        Milestone1Status = 100, Milestone2Status = (int?)null, Milestone3Status = (int?)null, LatestMilestone = 1,
    };

    private async Task<JsonElement> Call(object body, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/SA/CompletedCases")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        if (token is not null) request.Headers.Add(AppTokens.Header, token);
        var r = await _t.Client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task<string> TokenAsync(string user = Lead) =>
        (await _t.Json("/SA/SignIn", new { assessorId = user, password = Password, version = "1.0", deviceInfo = new { deviceId = "cc-phone" } }))
        .GetProperty("appToken").GetString()!;

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    private object? LastArgs(string sql) => _t.CallsTo(sql).Last().Args;

    [Fact]
    public async Task The_list_needs_the_consultants_token_even_in_monitor_mode()
    {
        var token = await TokenAsync();
        AssertFail(await Call(new { saId = Lead }, null), AppTokens.ExpiredMessage);
        AssertFail(await Call(new { saId = Lead }, "h1.forged.token"), AppTokens.ExpiredMessage);
        AssertFail(await Call(new { saId = Co }, token), AppTokens.ExpiredMessage);
        AssertFail(await Call(new { page = 1 }, token), AppTokens.ExpiredMessage);
        Assert.Empty(_t.CallsTo(ConsultancyCompletedData.CountSql));
        Assert.Equal("1", (await Call(new { saId = Lead }, token)).GetProperty("status").GetString());

        // A Users row that is no longer an active consultant signs the app out.
        _active = false;
        AssertFail(await Call(new { saId = Lead }, token), AppTokens.ExpiredMessage);
    }

    [Fact]
    public async Task Pages_of_20_with_the_total_and_whether_more_follow()
    {
        var token = await TokenAsync();
        var first = await Call(new { saId = Lead, page = 1 }, token);
        Assert.Equal(45, first.GetProperty("total").GetInt32());
        Assert.Equal(0, first.GetProperty("offset").GetInt32());
        Assert.Equal(20, first.GetProperty("pageSize").GetInt32());
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(20, first.GetProperty("cases").GetArrayLength());
        Assert.Equal([2026, 2025], first.GetProperty("years").EnumerateArray().Select(y => y.GetInt32()));
        var args = LastArgs(ConsultancyCompletedData.PageSql);
        Assert.Equal("0", FakeSql.Arg(args, "Offset"));
        Assert.Equal("20", FakeSql.Arg(args, "PageSize"));
        Assert.Equal(Lead, FakeSql.Arg(args, "UserId"));
        Assert.Equal(Lead, FakeSql.Arg(LastArgs(ConsultancyCompletedData.CountSql), "UserId"));

        // "Load 20 more" asks by offset; the years come with the first page only.
        var second = await Call(new { saId = Lead, offset = 20 }, token);
        Assert.Equal("ZEDMSME000021", second.GetProperty("cases")[0].GetProperty("zedId").GetString());
        Assert.True(second.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("years").ValueKind);
        Assert.Single(_t.CallsTo(ConsultancyCompletedData.YearsSql));

        var last = await Call(new { saId = Lead, page = 3 }, token);
        Assert.Equal(40, last.GetProperty("offset").GetInt32());
        Assert.Equal(5, last.GetProperty("cases").GetArrayLength());
        Assert.False(last.GetProperty("hasMore").GetBoolean());

        // Past the end: the count only, no page read; a negative offset starts at 0.
        var pages = _t.CallsTo(ConsultancyCompletedData.PageSql).Count();
        var beyond = await Call(new { saId = Lead, offset = 60 }, token);
        Assert.Equal(0, beyond.GetProperty("cases").GetArrayLength());
        Assert.Equal(45, beyond.GetProperty("total").GetInt32());
        Assert.False(beyond.GetProperty("hasMore").GetBoolean());
        Assert.Equal(pages, _t.CallsTo(ConsultancyCompletedData.PageSql).Count());
        Assert.Equal(0, (await Call(new { saId = Lead, offset = -5 }, token)).GetProperty("offset").GetInt32());
    }

    [Fact]
    public async Task A_row_has_the_unit_level_milestone_visit_completed_date_and_the_team_of_the_page_rows_only()
    {
        var token = await TokenAsync();
        var dashboardTeams = _t.CallsTo(ConsultancyAppData.TeamSql).Count();
        var e = await Call(new { saId = Lead }, token);
        var c = e.GetProperty("cases")[0];
        Assert.Equal("ZEDMSME000001", c.GetProperty("zedId").GetString());
        Assert.Equal("Unit 1", c.GetProperty("enterpriseName").GetString());
        Assert.Equal("Plant 1", c.GetProperty("unitName").GetString());
        Assert.Equal("Silver", c.GetProperty("certificationType").GetString());
        Assert.Equal(1, c.GetProperty("milestone").GetInt32());
        Assert.Equal("Baseline Diagnostic & Action Plan", c.GetProperty("milestoneLabel").GetString());
        Assert.Equal("2026-10-01T00:00:00", c.GetProperty("visitFromDate").GetString());
        Assert.Equal("2026-10-03T00:00:00", c.GetProperty("visitToDate").GetString());
        Assert.Equal("2026-11-29T00:00:00", c.GetProperty("completedDate").GetString());
        Assert.Equal("completed", c.GetProperty("stage").GetString());
        Assert.Equal("Accepted", c.GetProperty("statusLabel").GetString());
        Assert.Equal("Lead", c.GetProperty("role").GetString());
        Assert.Equal(["done", "locked", "locked"], c.GetProperty("milestones").EnumerateArray().Select(s => s.GetProperty("status").GetString()));

        // The lead, then the milestone's co-consultants (the lead listed again and another milestone's co-consultant are left out).
        var team = c.GetProperty("team").EnumerateArray().ToList();
        Assert.Equal([Lead, Co], team.Select(m => m.GetProperty("assessorId").GetString()));
        Assert.Equal(["Lead Name", "Co Name"], team.Select(m => m.GetProperty("name").GetString()));
        Assert.Equal(["Lead", "Co"], team.Select(m => m.GetProperty("role").GetString()));
        // Row 2 (Gold) has no co-consultant.
        Assert.Single(e.GetProperty("cases")[1].GetProperty("team").EnumerateArray());

        // The team is read once, for the page's 20 ids only.
        var teamCall = Assert.Single(_t.CallsTo(ConsultancyCompletedData.TeamSql));
        Assert.Equal("[" + string.Join(",", Enumerable.Range(1, 20)) + "]", FakeSql.Arg(teamCall.Args, "Ids"));
        // Never the dashboard's team of every case (TOP 3000).
        Assert.Equal(dashboardTeams, _t.CallsTo(ConsultancyAppData.TeamSql).Count());

        // Read-only and no PDF: nothing to open, no report address.
        var raw = e.GetRawText();
        Assert.DoesNotContain("report", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("canOpen", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_co_consultant_sees_its_own_cases_as_co()
    {
        _t.Fake.Queries[ConsultancyCompletedData.PageSql] = _ => [Row(1)];
        _total = 1;
        var c = (await Call(new { saId = Co }, await TokenAsync(Co))).GetProperty("cases")[0];
        Assert.Equal("Co", c.GetProperty("role").GetString());
        Assert.Equal(2, c.GetProperty("userType").GetInt32());
        Assert.Equal(Co, FakeSql.Arg(LastArgs(ConsultancyCompletedData.PageSql), "UserId"));
    }

    [Fact]
    public async Task Search_year_and_level_go_to_the_server_query()
    {
        var token = await TokenAsync();
        await Call(new { saId = Lead, search = "  ab%c_d[x\\  ", year = 2025, level = "zed-x" }, token);
        foreach (var sql in new[] { ConsultancyCompletedData.CountSql, ConsultancyCompletedData.PageSql })
        {
            var args = LastArgs(sql);
            Assert.Equal("%ab\\%c\\_d\\[x\\\\%", FakeSql.Arg(args, "Search"));
            Assert.Equal("ZEDX", FakeSql.Arg(args, "Level"));
            Assert.Equal(new DateTime(2025, 1, 1).ToString(CultureInfo.CurrentCulture), FakeSql.Arg(args, "YearFrom"));
            Assert.Equal(new DateTime(2026, 1, 1).ToString(CultureInfo.CurrentCulture), FakeSql.Arg(args, "YearTo"));
        }

        // Nothing given: every filter is off.
        await Call(new { saId = Lead, search = "   " }, token);
        var none = LastArgs(ConsultancyCompletedData.CountSql);
        Assert.Null(FakeSql.Arg(none, "Search"));
        Assert.Null(FakeSql.Arg(none, "Level"));
        Assert.Null(FakeSql.Arg(none, "YearFrom"));

        // A long search is cut to 100 characters.
        await Call(new { saId = Lead, search = new string('a', 150) }, token);
        Assert.Equal("%" + new string('a', 100) + "%", FakeSql.Arg(LastArgs(ConsultancyCompletedData.CountSql), "Search"));

        // An unknown level or a year out of range is refused before anything is read.
        var counts = _t.CallsTo(ConsultancyCompletedData.CountSql).Count();
        AssertFail(await Call(new { saId = Lead, level = "Platinum" }, token), ConsultancySAController.InvalidDetails);
        AssertFail(await Call(new { saId = Lead, year = 1990 }, token), ConsultancySAController.InvalidDetails);
        Assert.Equal(counts, _t.CallsTo(ConsultancyCompletedData.CountSql).Count());
    }

    [Theory]
    [InlineData("Bronze", "Bronze")]
    [InlineData("silver", "Silver")]
    [InlineData("GOLD", "Gold")]
    [InlineData("ZED-X", "ZEDX")]
    [InlineData("ZEDX", "ZEDX")]
    [InlineData("Platinum", null)]
    public void Levels_are_read_as_stored(string given, string? level) => Assert.Equal(level, ConsultancyCompletedData.Level(given));

    [Fact]
    public void The_queries_page_on_the_server_from_the_closing_meeting_on_with_the_index_friendly_allotment()
    {
        foreach (var sql in new[] { ConsultancyCompletedData.CountSql, ConsultancyCompletedData.PageSql, ConsultancyCompletedData.YearsSql })
        {
            Assert.Contains("UNION SELECT M.Id FROM dbo.AllotedCoAssessors", sql);
            Assert.Contains("WHERE A.CoAssessorId = @UserId", sql);
            Assert.Contains("C.CertificationStatus >= 13", sql);
            // 2026-12-21: a milestone the unit rejected stays out until the Consultant Organisation completes it again (16).
            Assert.Matches(@"AND NOT \(\s*" + System.Text.RegularExpressions.Regex.Escape(ConsultancyCompletedData.Rework) + @"\s*\)", sql);
            Assert.DoesNotContain("TOP (3000)", sql);
            Assert.DoesNotContain("@Since", sql);
        }
        Assert.Contains("OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY", ConsultancyCompletedData.PageSql);
        Assert.Contains("FROM OPENJSON(@Ids)", ConsultancyCompletedData.TeamSql);
        Assert.Equal(0, ConsultancyCompletedData.Offset(null, null));
        Assert.Equal(40, ConsultancyCompletedData.Offset(null, 3));
        Assert.Equal(0, ConsultancyCompletedData.Offset(null, -2));
        Assert.Equal(25, ConsultancyCompletedData.Offset(25, 3));
        Assert.Equal(ConsultancyCompletedData.MaxOffset, ConsultancyCompletedData.Offset(int.MaxValue, null));
    }

    [Fact]
    public async Task The_completed_list_queries_read_on_a_real_database()
    {
        // ZED_TEST_SQL = a connection string of a migrated database with the legacy MsmeCertifications / AllotedCoAssessors
        // tables (e.g. the local ZEDV4CHK_ZED_CONSULTANT); skipped without it.
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);

        // Nobody: nothing, with every filter on.
        var nobody = ConsultancyCompletedData.Filters("NOBODY", "ab%_[", 2026, "Silver");
        Assert.Equal(0, Assert.Single(await db.QuerySqlAsync<int>(ConsultancyCompletedData.CountSql, nobody)));
        Assert.Empty(await db.QuerySqlAsync<ConsultancyCompletedData.CompletedRow>(ConsultancyCompletedData.PageSql, ConsultancyCompletedData.Page(nobody, 0)));
        Assert.Empty(await db.QuerySqlAsync<int>(ConsultancyCompletedData.YearsSql, new { UserId = nobody.UserId }));
        Assert.Empty(await db.QuerySqlAsync<ConsultancyAppData.TeamRow>(ConsultancyCompletedData.TeamSql,
            new { Ids = new Dapper.DbString { Value = "[]", IsAnsi = false, Length = -1 } }));

        // The consultant with the most completed milestones in the database, if any: its rows, their team and years come back.
        var consultant = (await db.QuerySqlAsync<string>("""
            SELECT TOP (1) X.UserId FROM (
              SELECT SiteAssessorId AS UserId, Id FROM dbo.MsmeCertifications WHERE CertificationStatus >= 13 AND NcCount BETWEEN 1 AND 3
                AND Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX') AND CHARINDEX('_', ZedId) = 0
              UNION SELECT A.CoAssessorId, M.Id FROM dbo.AllotedCoAssessors A
                INNER JOIN dbo.MsmeCertifications M ON M.ZedId = A.ZedId AND M.Certification = A.Certification AND M.NcCount = A.NcCount
                WHERE M.CertificationStatus >= 13 AND M.NcCount BETWEEN 1 AND 3 AND M.Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX')
                  AND CHARINDEX('_', M.ZedId) = 0) X
            WHERE X.UserId IS NOT NULL GROUP BY X.UserId ORDER BY COUNT(*) DESC, X.UserId;
            """)).FirstOrDefault();
        if (consultant is null) return;

        var all = ConsultancyCompletedData.Filters(consultant, null, null, null);
        var total = Assert.Single(await db.QuerySqlAsync<int>(ConsultancyCompletedData.CountSql, all));
        Assert.True(total > 0);
        var rows = await db.QuerySqlAsync<ConsultancyCompletedData.CompletedRow>(ConsultancyCompletedData.PageSql, ConsultancyCompletedData.Page(all, 0));
        Assert.Equal(Math.Min(total, ConsultancyCompletedData.PageSize), rows.Count);
        Assert.All(rows, r => Assert.True(r.CertificationStatus >= 13));
        // 2026-12-04 (the user): a milestone the CO sent back stays out of Completed until it is submitted again.
        Assert.DoesNotContain(rows, r => r.CertificationStatus == 13 && r.SendBackStatus == 1);
        Assert.Equal(rows.OrderByDescending(r => r.CompletedDate).ThenByDescending(r => r.Id).Select(r => r.Id), rows.Select(r => r.Id));
        Assert.NotNull(await db.QuerySqlAsync<ConsultancyAppData.TeamRow>(ConsultancyCompletedData.TeamSql,
            new { Ids = new Dapper.DbString { Value = ConsultancyCompletedData.IdList(rows), IsAnsi = false, Length = -1 } }));
        var years = await db.QuerySqlAsync<int>(ConsultancyCompletedData.YearsSql, new { UserId = all.UserId });
        Assert.NotEmpty(years);

        // Each filter narrows to the rows that match it.
        var first = rows[0];
        var byZedId = ConsultancyCompletedData.Filters(consultant, first.ZedId, years[0], first.Certification);
        Assert.Contains(first.Id, (await db.QuerySqlAsync<ConsultancyCompletedData.CompletedRow>(ConsultancyCompletedData.PageSql,
            ConsultancyCompletedData.Page(ConsultancyCompletedData.Filters(consultant, first.ZedId, first.CompletedDate?.Year, first.Certification), 0))).Select(r => r.Id));
        Assert.True(Assert.Single(await db.QuerySqlAsync<int>(ConsultancyCompletedData.CountSql, byZedId)) <= total);
        Assert.Equal(0, Assert.Single(await db.QuerySqlAsync<int>(ConsultancyCompletedData.CountSql, ConsultancyCompletedData.Filters(consultant, "no-such-unit-xyz", null, null))));
    }

    /// <summary>
    /// 2027-01-02 (row 130): the co-consultant's own Final Submit row of the milestone decides (ZED_TEST_SQL = ZED_CONSULTANT; rolled back):
    /// not the lead's list, not another co-consultant's, not the next milestone.
    /// </summary>
    [Fact]
    public async Task The_co_consultants_finished_milestone_moves_to_completed_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await conn.OpenAsync();
        if (await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, "SELECT ISNULL(OBJECT_ID('dbo.AllotedCoAssessors'), 0);") == 0) return;
        await using var tx = conn.BeginTransaction();
        const string zed = "ZEDMCODONE130";
        Dapper.DbString A(string v) => new() { Value = v, IsAnsi = true, Length = 50 };
        Task Run(string sql) => Dapper.SqlMapper.ExecuteAsync(conn, sql, transaction: tx);
        async Task<(string? Stage, bool Open, int Completed, int Years, int Done)> See(string user)
        {
            var row = (await Dapper.SqlMapper.QueryAsync<ConsultancyAppData.CaseRow>(conn, ConsultancyAppData.CasesSql,
                new { UserId = A(user), Since = DateTime.Today.AddYears(-1) }, tx)).Where(r => r.ZedId == zed).OrderByDescending(r => r.NcCount).First();
            var c = ConsultancyAppData.Case(row, [], user);
            var filters = ConsultancyCompletedData.Filters(user, null, null, "Gold");
            var page = (await Dapper.SqlMapper.QueryAsync<ConsultancyCompletedData.CompletedRow>(conn, ConsultancyCompletedData.PageSql, ConsultancyCompletedData.Page(filters, 0), tx)).ToList();
            Assert.Equal(page.Count, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, ConsultancyCompletedData.CountSql, filters, tx));
            Assert.All(page, p => Assert.Equal("submitted", ConsultancyCompletedData.Case(p, [], user).stage));
            return (c.stage, c.canOpen == true, page.Count,
                (await Dapper.SqlMapper.QueryAsync<int>(conn, ConsultancyCompletedData.YearsSql, new { UserId = A(user) }, tx)).Count(),
                await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, ConsultancyAppData.CoDoneSql, new { UserId = A(user), ZedId = A(zed), Level = A("Gold") }, tx));
        }
        await Run("INSERT dbo.MsmeCertifications (ZedId, Certification, NcCount, CertificationStatus, SiteAssessorId, AssessmentDate, CreatedDate) " +
            "VALUES ('" + zed + "', 'Gold', 1, 9, 'LEAD130', GETDATE(), GETDATE()); " +
            "INSERT dbo.AllotedCoAssessors (ZedId, Certification, NcCount, CoAssessorId) VALUES ('" + zed + "', 'Gold', 1, 'CO130'), ('" + zed + "', 'Gold', 1, 'CO131'); " +
            "INSERT dbo.Meetings (ZedId, CertificationType, NcCount, AssessorId, MeetingType) VALUES ('" + zed + "', 'Gold', 1, 'LEAD130', 'Open Meeting');");
        Assert.Equal(("inProgress", true, 0, 0, 0), await See("CO130"));
        await Run("INSERT dbo.Meetings (ZedId, CertificationType, NcCount, AssessorId, MeetingType) VALUES ('" + zed + "', 'Gold', 1, 'CO130', 'Final Submit');");
        Assert.Equal(("submitted", false, 1, 1, 1), await See("CO130"));
        Assert.Equal(("inProgress", true, 0, 0, 0), await See("CO131"));
        Assert.Equal(("inProgress", true, 0, 0, 0), await See("LEAD130"));
        // After the lead's closing meeting it is listed once; sent back by the CO it leaves Completed as before.
        await Run("UPDATE dbo.MsmeCertifications SET CertificationStatus = 13 WHERE ZedId = '" + zed + "';");
        Assert.Equal(("submitted", false, 1, 1, 0), await See("CO130"));
        await Run("UPDATE dbo.MsmeCertifications SET SendBackStatus = 1 WHERE ZedId = '" + zed + "';");
        Assert.Equal(("sentBack", false, 0, 0, 0), await See("CO130"));
        // The next milestone opens: milestone 1's final submission does not close it.
        await Run("UPDATE dbo.MsmeCertifications SET SendBackStatus = 0, CertificationStatus = 16, SaCertificateNo = 'X' WHERE ZedId = '" + zed + "'; " +
            "INSERT dbo.MsmeCertifications (ZedId, Certification, NcCount, CertificationStatus, SiteAssessorId, AssessmentDate, CreatedDate) " +
            "VALUES ('" + zed + "', 'Gold', 2, 8, 'LEAD130', GETDATE(), GETDATE()); " +
            "INSERT dbo.AllotedCoAssessors (ZedId, Certification, NcCount, CoAssessorId) VALUES ('" + zed + "', 'Gold', 2, 'CO130');");
        var next = (await Dapper.SqlMapper.QueryAsync<ConsultancyAppData.CaseRow>(conn, ConsultancyAppData.CasesSql,
            new { UserId = A("CO130"), Since = DateTime.Today.AddYears(-1) }, tx)).Single(r => r.ZedId == zed && r.NcCount == 2);
        Assert.Equal(("scheduled", true), (ConsultancyAppData.Case(next, [], "CO130").stage, ConsultancyAppData.Case(next, [], "CO130").canOpen == true));
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, ConsultancyAppData.CoDoneSql, new { UserId = A("CO130"), ZedId = A(zed), Level = A("Gold") }, tx));
    }
}
