using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-23 (the user: "If it is desktop only, NC can be raised at desktop only. If it is desktop plus onsite, NC will be raised at
/// onsite only ... You have to just follow the admin rules"): every level on every flow the Admin can set, on the real procedures
/// (ZED_TEST_SQL, the local ZEDV4CHK_ZEDCS_V2_LIVE; rolled back). For each kind of NC, two rounds: the other stage's 'No' raises
/// nothing; the flow's own stage raises it; the app lists it; the close waits for the reply; the reply is on the reviewer's page;
/// the reviewer's 'No' opens NC 2 and 'Yes' closes the case. Migration 0269; surveillance rounds alike.
/// </summary>
/// <summary>Runs alone: these write whole cases, and the procedures' table scans deadlock with the other database tests.</summary>
[CollectionDefinition("NC procedures", DisableParallelization = true)]
public sealed class NcProceduresCollection;

[Collection("NC procedures")]
public sealed class NcByCaseFlowDbTests
{
    private const string ZedId = "ZEDMNCFLOW1", Site = "site exterior", Product = "product", Requirement = "requirement";
    private static readonly string[] Levels = ["Bronze", "Silver", "Gold", "ZEDX"];

    public static TheoryData<string, string, string, bool> Cases()
    {
        var d = new TheoryData<string, string, string, bool>();
        foreach (var level in Levels)
        foreach (var kind in new[] { Site, Product, Requirement })
        {
            foreach (var flow in new[] { "Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite" }) d.Add(level, flow, kind, false);
            foreach (var flow in new[] { "Remote", "Onsite" }) d.Add(level, flow, kind, true);
        }
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_nc_belongs_to_the_stage_of_the_flow_from_raising_to_closing(string level, string flow, string kind, bool surveillance)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        if (surveillance) b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        await using var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var c = new Case(conn, tx, level, flow == "Desktop", surveillance);

        await c.StartAsync(flow);
        // The desktop of a flow with a visit found everything 'No': its own remark, never an NC.
        if (!c.Desktop)
        {
            await c.AnswerAsync(0, "No", desktop: true);
            if (!surveillance)
            {
                await c.SubmitAsync(desktop: true);
                Assert.Equal((5, 0), await c.StatusAsync());
            }
            await c.ToVisitAsync();
        }
        await c.AnswerAsync(0, "Yes", c.Desktop);
        await c.AnswerAsync(0, "No", c.Desktop, kind);
        Assert.True(await c.WillRaiseAsync(), "the pop-up before the submit says an NC is raised");
        await c.SubmitAsync(c.Desktop);

        for (var round = 1; round <= 2; round++)
        {
            Assert.Equal((c.Desktop ? 4 : 14, round), await c.StatusAsync());
            Assert.Equal(new[] { kind }, await c.ListedAsync(round));
            Assert.False(await c.CanCloseAsync(), $"NC {round} closed without the reply");
            await c.ReplyAsync(kind, round);
            Assert.True(await c.CanCloseAsync(), $"NC {round} refused after the reply");
            await c.CloseAsync();
            Assert.True(await c.ReplyShownAsync(kind, round), $"the reply of NC {round} is not on the reviewer's page");
            Assert.False(await c.WillRaiseAsync());
            await c.AnswerAsync(round, round == 1 ? "No" : "Yes", c.Desktop, kind);
            Assert.Equal(round == 1, await c.WillRaiseAsync());
            if (round == 2) break;
            await c.SubmitAsync(c.Desktop);
        }
        // Accepted in NC 2: no open item is left, so the submit raises nothing (its certificate step is not this test's).
        await tx.RollbackAsync();
    }

    /// <summary>A photo accepted in NC 1 is not asked for again in NC 2, raised by another item.</summary>
    [Theory]
    [InlineData("Bronze", "DesktopOnsite")]
    [InlineData("Silver", "DesktopOnsite")]
    [InlineData("Gold", "Remote")]
    [InlineData("ZEDX", "Desktop")]
    public async Task What_nc_1_accepted_is_not_asked_again(string level, string flow)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        var c = new Case(conn, tx, level, flow == "Desktop", false);
        await c.StartAsync(flow);
        if (!c.Desktop) await c.ToVisitAsync();
        await c.AnswerAsync(0, "No", c.Desktop);
        await c.SubmitAsync(c.Desktop);
        Assert.Equal(new[] { Site, Product, Requirement }, await c.ListedAsync(1));
        foreach (var kind in new[] { Site, Product, Requirement }) await c.ReplyAsync(kind, 1);
        await c.CloseAsync();
        await c.AnswerAsync(1, "Yes", c.Desktop);
        await c.AnswerAsync(1, "No", c.Desktop, Requirement);
        await c.SubmitAsync(c.Desktop);
        Assert.Equal(new[] { Requirement }, await c.ListedAsync(2));
        await c.ReplyAsync(Requirement, 2);
        Assert.True(await c.CanCloseAsync());
        await tx.RollbackAsync();
    }

    /// <summary>2026-12-29 (the user's rule 18: "If we have added 30 days for NC closure, you follow that date. If 60, follow that date"):
    /// a surveillance NC gets the Admin's days in full, also when the round's old limit is near or over. Migration 0297.</summary>
    [Theory]
    [InlineData("Bronze", 30, -10)]
    [InlineData("Silver", 60, 5)]
    [InlineData("Gold", 30, 5)]
    [InlineData("ZEDX", 60, -10)]
    [InlineData("Silver", 30, 400)]
    [InlineData("Silver", 60, null)]
    public async Task A_surveillance_nc_gets_the_admins_days_in_full(string level, int days, int? limitInDays)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = new SqlConnection(new SqlConnectionStringBuilder(cs) { InitialCatalog = new SqlConnectionStringBuilder(cs).InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal) }.ConnectionString);
        await conn.OpenAsync();
        await using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("UPDATE dbo.SectionTypes SET NcDays = @days WHERE SectionType = @level;", new { days, level }, tx);
        var c = new Case(conn, tx, level, false, true);
        await c.StartAsync("Onsite");
        await c.ToVisitAsync();
        await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET NcFinalClosureDt = DATEADD(DAY, @limitInDays, GETDATE()) WHERE ZedId = @ZedId AND Certification = @level;", new { ZedId, level, limitInDays }, tx);
        await c.AnswerAsync(0, "Yes", false);
        await c.AnswerAsync(0, "No", false, Requirement);
        await c.SubmitAsync(false);
        Assert.Equal((14, 1), await c.StatusAsync());
        Assert.Equal(days, await conn.QuerySingleAsync<int>(
            "SELECT DATEDIFF(DAY, GETDATE(), NcFinalClosureDt) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @level;", new { ZedId, level }, tx));
        await tx.RollbackAsync();
    }

    /// <summary>2026-12-29 (the user's rule 39: "This should not be the random thing or hard-coded. It is as per the NC raised by the
    /// assessor"): of two products and two requirements the flow's assessor finds one each 'No' (the desktop of a flow with a visit had
    /// found the other ones): the app lists those two, the close waits for both and for nothing else.</summary>
    [Theory]
    [MemberData(nameof(LevelFlows))]
    public async Task The_close_asks_for_exactly_what_the_assessor_raised(string level, string flow, bool surveillance)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var conn = await OpenAsync(cs, surveillance);
        await using var tx = conn.BeginTransaction();
        var c = new Case(conn, tx, level, flow == "Desktop", surveillance);
        await c.StartAsync(flow);
        await conn.ExecuteAsync("""
            INSERT dbo.MsmeProducts (ZedId, Certification, ProductName, NcCount, ProductPhoto, ProductDescriptionPhoto) VALUES (@ZedId, @level, 'Shaft', 0, 'p1.jpg', 'd1.jpg');
            INSERT dbo.MsmeRequirements (RequirementId, ZedId, SectionCode, SectionName, RequirementCode, RequirementName, OrderNo, SectionType, NcCount) VALUES (990002, @ZedId, '1', 'S', '2', 'R2', 2, @level, 0);
            """, new { ZedId, level }, tx);
        async Task FindAsync(bool desktop, string product, int requirement)
        {
            await c.AnswerAsync(0, "Yes", desktop);
            await conn.ExecuteAsync(desktop
                ? "UPDATE dbo.MsmeProducts SET IsVerified = 'No' WHERE ZedId = @ZedId AND Certification = @level AND ProductName = @product; UPDATE dbo.MsmeRequirements SET Conformance = 'No' WHERE ZedId = @ZedId AND SectionType = @level AND RequirementId = @requirement;"
                : "UPDATE dbo.MsmeProducts SET IsSaVerified = 'No' WHERE ZedId = @ZedId AND Certification = @level AND ProductName = @product; UPDATE dbo.MsmeRequirements SET SaConformance = 'No' WHERE ZedId = @ZedId AND SectionType = @level AND RequirementId = @requirement;",
                new { ZedId, level, product, requirement }, tx);
        }
        if (!c.Desktop)
        {
            await FindAsync(true, "Shaft", 990002);
            await c.ToVisitAsync();
        }
        await FindAsync(c.Desktop, "Gear", 990001);
        await c.SubmitAsync(c.Desktop);
        Assert.Equal((c.Desktop ? 4 : 14, 1), await c.StatusAsync());
        Assert.Equal(new[] { Product, Requirement }, await c.ListedAsync(1));
        Assert.Equal(new[] { "Gear" }, await conn.QueryAsync<string>("SELECT ProductName FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND Certification = @level AND NcCount = 1", new { ZedId, level }, tx));
        Assert.Equal(new[] { 990001L }, await conn.QueryAsync<long>("SELECT CAST(RequirementId AS bigint) FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @level AND NcCount = 1", new { ZedId, level }, tx));
        Assert.False(await c.CanCloseAsync());
        await c.ReplyAsync(Product, 1);
        Assert.False(await c.CanCloseAsync(), "closed without the requirement's reply");
        await c.ReplyAsync(Requirement, 1);
        Assert.True(await c.CanCloseAsync(), "something not raised is asked for");
        await tx.RollbackAsync();
    }

    public static TheoryData<string, string, bool> LevelFlows()
    {
        var d = new TheoryData<string, string, bool>();
        foreach (var level in Levels)
        {
            foreach (var flow in new[] { "Desktop", "Remote", "Onsite", "DesktopRemote", "DesktopOnsite" }) d.Add(level, flow, false);
            foreach (var flow in new[] { "Remote", "Onsite" }) d.Add(level, flow, true);
        }
        return d;
    }

    private static async Task<SqlConnection> OpenAsync(string cs, bool surveillance)
    {
        var b = new SqlConnectionStringBuilder(cs);
        if (surveillance) b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        var conn = new SqlConnection(b.ConnectionString);
        await conn.OpenAsync();
        return conn;
    }

    /// <summary>2026-12-29 (the user on rule 38, "Accepted. Please go ahead."): an NC may be answered until the end of its last date; an
    /// application made before the rule keeps the hour. An extension keeps the end of the day, and the automatic partial rejection
    /// waits for the day to be over. Migration 0304.</summary>
    [Theory]
    [MemberData(nameof(LevelFlows))]
    public async Task An_nc_closes_at_the_end_of_its_last_date(string level, string flow, bool surveillance)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        foreach (var before in new[] { false, true })
        {
            await using var conn = await OpenAsync(cs, surveillance);
            await using var tx = conn.BeginTransaction();
            var args = new { ZedId, level };
            Task<DateTime> ClosesAsync() => conn.QuerySingleAsync<DateTime>("SELECT NcFinalClosureDt FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @level", args, tx);
            await conn.ExecuteAsync("UPDATE dbo.SectionTypes SET NcDays = 45 WHERE SectionType = @level;", args, tx);
            var c = new Case(conn, tx, level, flow == "Desktop", surveillance);
            await c.StartAsync(flow);
            if (before)
                await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET CreatedDate = (SELECT DATEADD(MINUTE, -1, CONVERT(datetime, SettingValue, 126)) FROM dbo.V4Settings WHERE SettingKey = 'Nc.FullLastDayFrom') WHERE ZedId = @ZedId AND Certification = @level;", args, tx);
            if (!c.Desktop) await c.ToVisitAsync();
            await c.AnswerAsync(0, "Yes", c.Desktop);
            await c.AnswerAsync(0, "No", c.Desktop, Requirement);
            var raised = await conn.QuerySingleAsync<DateTime>("SELECT GETDATE()", null, tx);
            await c.SubmitAsync(c.Desktop);
            var closes = await ClosesAsync();
            if (before)
            {
                Assert.InRange(closes, raised.AddDays(45), raised.AddDays(45).AddMinutes(1));
                await tx.RollbackAsync();
                continue;
            }
            Assert.Equal(raised.Date.AddDays(46).AddSeconds(-1), closes);
            await conn.ExecuteAsync("dbo.SP_EXTEND_NC_CLOSURE_DATE", new { ZedId, CertificationType = level, NoOfDays = 5 }, tx, commandType: CommandType.StoredProcedure);
            Assert.Equal(raised.Date.AddDays(51).AddSeconds(-1), await ClosesAsync());

            // The job on the last date (its end is still to come), and on the day after.
            foreach (var (day, open) in new[] { (0, true), (-1, false) })
            {
                await conn.ExecuteAsync("UPDATE dbo.MsmeCertifications SET NcFinalClosureDt = DATEADD(SECOND, -1, DATEADD(DAY, @day + 1, CONVERT(datetime, CONVERT(date, GETDATE())))) WHERE ZedId = @ZedId AND Certification = @level;", new { ZedId, level, day }, tx);
                await conn.ExecuteAsync("dbo.SP_ASSESSMENT_DA_AUTO_REJECT", null, tx, commandType: CommandType.StoredProcedure);
                Assert.Equal(open ? (c.Desktop ? 4 : 14, 1) : (c.Desktop ? 7 : 17, 6), await c.StatusAsync());
            }
            await tx.RollbackAsync();
        }
    }

    /// <summary>The visit's review page: the visit's own columns, or the file names a Bronze unit's reply is kept under.</summary>
    [Fact]
    public void The_visits_page_shows_the_product_photos_of_either_reply()
    {
        IDictionary<string, object?> bronze = new Dictionary<string, object?> { ["Id"] = 1L, ["ProductName"] = "Gear", ["ProductPhoto"] = "n1.jpg", ["ProductDescriptionPhoto"] = "n1.pdf" };
        IDictionary<string, object?> silver = new Dictionary<string, object?>
        {
            ["Id"] = 2L, ["ProductName"] = "Gear", ["ProductPhoto"] = "old.jpg",
            ["SaProductPhoto"] = $"https://x/mobileapi/SaPhotos/{ZedId}/Silver/BasicInfo/s1.jpg", ["SaProductDescriptionPhoto"] = $"https://x/mobileapi/SaPhotos/{ZedId}/Silver/BasicInfo/s1.jpg",
        };
        var b = System.Text.Json.JsonSerializer.Serialize(Zed.Portal.Features.Staff.SiteReview.SiteReviewController.NcProducts([bronze], ZedId, "Bronze", false));
        Assert.Contains("n1.jpg", b);
        Assert.Contains("n1.pdf", b);
        var s = System.Text.Json.JsonSerializer.Serialize(Zed.Portal.Features.Staff.SiteReview.SiteReviewController.NcProducts([silver], ZedId, "Silver", false));
        Assert.Contains("s1.jpg", s);
        Assert.DoesNotContain("old.jpg", s);
    }

    private sealed class Case(SqlConnection conn, SqlTransaction tx, string level, bool desktop, bool surveillance)
    {
        public bool Desktop => desktop;

        private Task Exec(string sql, object? args = null) => conn.ExecuteAsync(sql, args, tx);
        private Task Proc(string name, object args) => conn.ExecuteAsync("dbo." + name, args, tx, commandType: CommandType.StoredProcedure);

        public Task StartAsync(string flow) => Exec("""
            INSERT dbo.MsmeCertifications (ZedId, Certification, AssessmentFlow, CertificationStatus, NcCount, DesktopAssessorId, SiteAssessorId, ModeOfAssessment)
            VALUES (@ZedId, @level, @flow, 3, 0, 'T', 'T', CASE WHEN @flow LIKE '%Remote' THEN 'Remote Assessment' ELSE 'Onsite Assessment' END);
            INSERT dbo.MsmePhotos (ZedId, Certification, PhotoType, Name, PhotoId, PhotoExtension, NcCount) VALUES (@ZedId, @level, 'SiteExteriorPhotos', 'SiteExteriorPhotos', 'da0', 'jpg', 0);
            INSERT dbo.SaPhotos (ZedId, Certification, PhotoType, Name, PhotoId, PhotoExtension, NcCount) VALUES (@ZedId, @level, 'SiteExteriorPhotos', 'SiteExteriorPhotos', 'sa0', 'jpg', 0);
            INSERT dbo.MsmeProducts (ZedId, Certification, ProductName, NcCount, ProductPhoto, ProductDescriptionPhoto) VALUES (@ZedId, @level, 'Gear', 0, 'p0.jpg', 'd0.jpg');
            INSERT dbo.MsmeSections (SectionId, ZedId, SectionCode, SectionName, OrderNo, SectionType, NcCount, IsAssessmentExcempted) VALUES (1, @ZedId, '1', 'S', 1, @level, 0, 'No');
            INSERT dbo.MsmeRequirements (RequirementId, ZedId, SectionCode, SectionName, RequirementCode, RequirementName, OrderNo, SectionType, NcCount) VALUES (990001, @ZedId, '1', 'S', '1', 'R', 1, @level, 0);
            """, new { ZedId, level, flow });

        public Task ToVisitAsync() => Exec("UPDATE dbo.MsmeCertifications SET CertificationStatus = 13 WHERE ZedId = @ZedId AND Certification = @level;", new { ZedId, level });

        /// <summary>The assessor's answer to one kind (or all) of a round, by the procedures the pages use.</summary>
        public async Task AnswerAsync(int round, string answer, bool desktop, string? kind = null)
        {
            if (kind is null or Site)
            {
                var status = await conn.QuerySingleAsync<int>("SELECT CertificationStatus FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @level", new { ZedId, level }, tx);
                if (desktop) await Proc("SP_ASSESSMENT_DA_UPDATE_SITE_EXTERIOR", new { ZedId, CertificationType = level, IsVerified = answer, AssessorRemarks = "r" });
                else await Proc("SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR", new { ZedId, CertificationType = level, IsSaVerified = answer, SaAssessorRemarks = "r" });
                await Exec("UPDATE dbo.MsmeCertifications SET CertificationStatus = @status WHERE ZedId = @ZedId AND Certification = @level", new { ZedId, level, status });
            }
            if (kind is null or Product)
                await Exec(desktop ? "UPDATE dbo.MsmeProducts SET IsVerified = @answer, AssessorRemarks = 'r' WHERE ZedId = @ZedId AND Certification = @level AND NcCount = @round"
                    : "UPDATE dbo.MsmeProducts SET IsSaVerified = @answer, SaAssessorRemarks = 'r' WHERE ZedId = @ZedId AND Certification = @level AND NcCount = @round", new { ZedId, level, round, answer });
            if (kind is null or Requirement)
                await Exec(desktop ? "UPDATE dbo.MsmeRequirements SET Conformance = @answer, AssessorRemarks = 'r' WHERE ZedId = @ZedId AND SectionType = @level AND NcCount = @round"
                    : "UPDATE dbo.MsmeRequirements SET SaConformance = @answer, SaAssessorRemarks = 'r' WHERE ZedId = @ZedId AND SectionType = @level AND NcCount = @round", new { ZedId, level, round, answer });
        }

        public Task SubmitAsync(bool desktop) => Proc(desktop ? "SP_ASSESSMENT_DA_FINAL_SUBMIT" : "SP_ASSESSMENT_RA_FINAL_SUBMIT",
            new { ZedId, CertificationType = level, AssessorRemarks = "r" });

        public async Task<bool> WillRaiseAsync()
        {
            using var sets = await conn.QueryMultipleAsync(desktop ? "dbo.SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT" : "dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT",
                new { ZedId, CertificationType = level }, tx, commandType: CommandType.StoredProcedure);
            _ = await sets.ReadAsync();
            return ((IDictionary<string, object?>)(await sets.ReadAsync()).First())["RaisedForNc"]?.ToString() == "1";
        }

        public async Task<(int, int)> StatusAsync() => await conn.QuerySingleAsync<(int, int)>(
            "SELECT CAST(CertificationStatus AS int), CAST(NcCount AS int) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @level", new { ZedId, level }, tx);

        private async Task<List<List<IDictionary<string, object?>>>> SetsAsync(string proc, object args)
        {
            using var reader = await conn.QueryMultipleAsync("dbo." + proc, args, tx, commandType: CommandType.StoredProcedure);
            var all = new List<List<IDictionary<string, object?>>>();
            while (!reader.IsConsumed) all.Add((await reader.ReadAsync()).Select(r => (IDictionary<string, object?>)r).ToList());
            return all;
        }

        /// <summary>What the ZED MSME app lists (MsmeController.GetNcDetailsByType: sets 0 site exterior, 1 products, 2 parameters, 3 requirements).</summary>
        public async Task<string[]> ListedAsync(int round)
        {
            var sets = await SetsAsync("SP_APP_MSME_GET_NC_DETAILS_BY_TYPE", new { ZedId, NcCount = round, CertificationType = level });
            Assert.All(sets[0], r => Assert.Equal("r", r["AssessorRemarks"]));
            return new[] { (Site, sets[0].Count), (Product, sets[1].Count(r => r.ContainsKey("ProductName"))), (Requirement, sets[3].Count(r => r.ContainsKey("RequirementName"))) }
                .Where(x => x.Item2 > 0).Select(x => x.Item1).ToArray();
        }

        public async Task ReplyAsync(string kind, int round)
        {
            var args = new { ZedId, level, round, photo = $"n{round}" };
            await Exec(kind switch
            {
                Site => """
                    DECLARE @P dbo.DynamicPhotoList2; INSERT @P (PhotoId, Name, PhotoType) VALUES (@photo, 'SiteExteriorPhotos', 'jpg');
                    EXEC dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR @ZedId = @ZedId, @RefId = 'T', @CertificationType = @level, @MsmeRemarks = 'done', @SiteExteriorPhotos = @P;
                    """,
                Product => """
                    DECLARE @E dbo.DynamicPhotoList2, @Id varchar(50) = (SELECT Id FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND Certification = @level AND NcCount = @round),
                        @File varchar(50) = @photo + '.jpg';
                    EXEC dbo.SP_APP_MSME_INSERT_PRODUCT_INFO @ZedId = @ZedId, @RefId = 'T', @CertificationType = @level, @ProductId = @Id, @MsmeRemarks = 'done',
                        @ProductPhoto = @File, @ProductDescriptionPhoto = @File, @ProductPhotos = @E, @ProductDescriptionPhotos = @E;
                    """,
                _ => """
                    DECLARE @P dbo.DynamicPhotoList2; INSERT @P (PhotoId, Name, PhotoType) VALUES (@photo, 'Evidences', 'jpg');
                    EXEC dbo.SP_APP_MSME_INSERT_REQUIREMENT @ZedId = @ZedId, @Id = '990001', @CertificationType = @level, @Code = '1', @MsmeRemarks = 'done', @IsFirst = 1, @IsLast = 1, @PhotoList = @P;
                    """,
            }, args);
        }

        /// <summary>SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT: 1 allows on main, refuses on surveillance.</summary>
        public async Task<bool> CanCloseAsync()
        {
            var row = (await SetsAsync("SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT", new { ZedId, CertificationType = level }))[0][0];
            return Convert.ToInt32(row["AllowFinalSubmit"]) == (surveillance ? 0 : 1);
        }

        public Task CloseAsync() => Proc("SP_APP_MSME_FINAL_SUBMIT", new { ZedId, CertificationType = level });

        /// <summary>The unit's reply in the round's sets (SP_ASSESSMENT_DA_DETAILS_NC: 0 products, 5 evidences, 6 site exterior), as the desktop and the visit pages read them.</summary>
        public async Task<bool> ReplyShownAsync(string kind, int round)
        {
            var sets = await SetsAsync("SP_ASSESSMENT_DA_DETAILS_NC", new { UserId = "T", RoleId = "3", ZedId, Certification = level, NcCount = round });
            static bool Has(IDictionary<string, object?> r, string column, string part) => r.TryGetValue(column, out var v) && v?.ToString()?.Contains(part, StringComparison.Ordinal) == true;
            return kind switch
            {
                Site => sets[6].Any(r => Has(r, "PhotoId", $"n{round}")),
                Product => sets[0].Any(r => Has(r, "ProductPhoto", $"n{round}") || (!desktop && Has(r, "SaProductPhoto", $"n{round}"))),
                _ => sets[5].Any(r => r["SyncedDate"] is not null and not DBNull),
            };
        }
    }
}
