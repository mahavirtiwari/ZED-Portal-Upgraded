using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Data;
using Zed.Portal.Features.PublicWebsite;
using S = Zed.Portal.Features.PublicWebsite.CertifiedListSettings;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2027-01-02 (rule 107): the public list on a real database (ZED_TEST_SQL, a local copy with migration 0322): which units are listed, with
/// which certificate, status and reason, and every filter and read. All is undone.
/// </summary>
[Collection("NC procedures")]
public sealed class CertifiedListDbTests
{
    private sealed class UndoException : Exception;

    private static readonly string[] Everything = [.. S.Details.Select(d => d.Key)];
    private static S Shown(params string[] hidden) => new(true, Everything.ToDictionary(k => k, k => !hidden.Contains(k)));

    private static async Task RunAsync(Func<ISqlExecutor, Task> work)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        // The list counts and reads its first page at the same time: in one transaction that takes a connection with several results open.
        cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs) { MultipleActiveResultSets = true }.ConnectionString;
        await Assert.ThrowsAsync<UndoException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async tx =>
        {
            await work(tx);
            throw new UndoException();
        }));
    }

    private static Task UnitAsync(ISqlExecutor tx, string zedId, string name, string state = "ORISSA", string district = "KHORDHA", string udyam = "UDYAM-TS-00-0000001") => tx.ExecuteSqlAsync(
        """
        INSERT INTO dbo.Msme (MsmeId, ZedId, EnterpriseName, EnterpriseType, PAddress, PPin, PStateName, PDistrictName, TwoDigitActivity)
        VALUES (99000001, @zedId, @name, 'Small', 'Plot 1', '751024', @state, @district, '24 - Manufacture of basic metals');
        INSERT INTO dbo.MsmeBasicInformation (ZedId, UdyogAadharNo) VALUES (@zedId, @udyam);
        """, new { zedId, name, state, district, udyam });

    private static Task CertificateAsync(ISqlExecutor tx, string zedId, string level, int status, string phase, int monthsAgo = 2, string? number = "N1") => tx.ExecuteSqlAsync(
        """
        INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, CertificationPhase, CertificationStatusDate, DaCertificateNo, AssessmentDate, ModeOfAssessment, SaEnergySources)
        VALUES (@zedId, @level, @status, @phase, DATEADD(MONTH, -@monthsAgo, GETDATE()), @number, GETDATE(), 'Onsite Assessment', 'Electricity,Diesel');
        """, new { zedId, level, status, phase, monthsAgo, number });

    private static Task ReasonAsync(ISqlExecutor tx, string zedId, string level, string phase, string reason) => tx.ExecuteSqlAsync(
        "INSERT INTO dbo.CertificationPhaseChangeHistory (ZedId, Certification, OldPhase, NewPhase, ChangeDate, Reason) VALUES (@zedId, @level, 'ACTIVE', @phase, GETDATE(), @reason);",
        new { zedId, level, phase, reason });

    private sealed class Line
    {
        public string ZedId { get; init; } = "";
        public string? PublicName { get; init; }
        public string? PublicLevel { get; init; }
        public string? PublicStatus { get; init; }
        public string? PublicReason { get; init; }
        public string? PublicWords { get; init; }
        public bool? PublicOwnProducts { get; init; }
        public string? CertifiedOf { get; init; }
    }

    private static async Task<Dictionary<string, Line>> LinesAsync(ISqlExecutor tx) => (await tx.QuerySqlAsync<Line>(
        "SELECT M.ZedId, M.PublicName, M.PublicLevel, M.PublicStatus, M.PublicReason, M.PublicWords, M.PublicOwnProducts, C.ZedId AS CertifiedOf FROM dbo.Msme M " +
        "LEFT JOIN dbo.MsmeCertifications C ON C.Id = M.PublicCertificationId WHERE M.ZedId LIKE 'ZEDTEST107%';")).ToDictionary(l => l.ZedId);

    [Fact]
    public Task Each_unit_is_listed_with_its_current_certificate_and_why_it_is_suspended_or_withdrawn() => RunAsync(async tx =>
    {
        const string u = "ZEDTEST107";
        await UnitAsync(tx, u + "A", " Arvona 100% Castings ");   // upgraded: only the higher certificate
        await CertificateAsync(tx, u + "A", "Bronze", 6, "UPGRADED");
        await CertificateAsync(tx, u + "A", "Gold", 16, "ACTIVE");
        await UnitAsync(tx, u + "B", "Belvani Forge");            // Silver kept while it is renewed, Bronze below it
        await CertificateAsync(tx, u + "B", "Bronze", 6, "ACTIVE");
        await CertificateAsync(tx, u + "B_R_12", "Silver", 16, "SUSPENDED");
        await ReasonAsync(tx, u + "B_R_12", "Silver", "SUSPENDED", "The surveillance was not applied for by its due date.");
        await UnitAsync(tx, u + "C", "Corvani Pumps");
        await CertificateAsync(tx, u + "C", "Gold", 16, "WITHDRAWN");
        await ReasonAsync(tx, u + "C", "Gold", "WITHDRAWN", "The surveillance assessment was rejected: its non-conformities were not closed in time.");
        await UnitAsync(tx, u + "D", "Delvora Foods");            // past its last day, the nightly job has not run yet
        await CertificateAsync(tx, u + "D", "Bronze", 6, "SUSPENDED", monthsAgo: 200);
        await UnitAsync(tx, u + "E", "Eskona Yarns");             // not certified: pending, and a rejected record
        await CertificateAsync(tx, u + "E", "Bronze", 6, "PENDING", number: null);
        await CertificateAsync(tx, u + "E_D_9", "Silver", 16, "ACTIVE");
        await UnitAsync(tx, u + "F", "Farvon Test Unit", udyam: "UDYAM-GJ-01-0013310");   // a test unit of the old counters
        await CertificateAsync(tx, u + "F", "Bronze", 6, "ACTIVE");
        await UnitAsync(tx, u + "G", "Gelvani Traders");          // suspended by hand: no reason of the surveillance
        await CertificateAsync(tx, u + "G", "Bronze", 6, "SUSPENDED");
        await ReasonAsync(tx, u + "G", "Bronze", "SUSPENDED", "Asked for by the unit.");
        await tx.ExecuteSqlAsync(
            """
            INSERT INTO dbo.SaProducts (ZedId, Certification, ProductName, Exported, NcCount) VALUES ('ZEDTEST107A', 'Gold', 'Brass rods', 'No', 0), ('ZEDTEST107A', 'Gold', 'Old answer', 'No', 1);
            INSERT INTO dbo.MsmeProducts (ZedId, Certification, ProductName, Exported, NcCount) VALUES ('ZEDTEST107A', 'Gold', 'Only said by the unit', 'No', 0), ('ZEDTEST107G', 'Bronze', 'Spice packs', 'No', 0);
            """);

        var (seen, changed) = await CertifiedListService.RefreshAsync(tx, null, NullLogger.Instance, default);
        Assert.True(seen >= 7 && changed >= 5);
        var l = await LinesAsync(tx);
        Assert.Equal(("ARVONA 100% CASTINGS", "Gold", "Active", null, "ARVONA 100% CASTINGS|BRASS RODS", false), (l[u + "A"].PublicName, l[u + "A"].PublicLevel, l[u + "A"].PublicStatus, l[u + "A"].PublicReason, l[u + "A"].PublicWords, l[u + "A"].PublicOwnProducts));
        Assert.Equal(("Silver", "Suspended", "completed", u + "B_R_12"), (l[u + "B"].PublicLevel, l[u + "B"].PublicStatus, l[u + "B"].PublicReason, l[u + "B"].CertifiedOf));
        Assert.Equal(("Gold", "Withdrawn", "cleared"), (l[u + "C"].PublicLevel, l[u + "C"].PublicStatus, l[u + "C"].PublicReason));
        Assert.Equal("Expired", l[u + "D"].PublicStatus);
        Assert.Null(l[u + "E"].PublicName);
        Assert.Null(l[u + "F"].PublicName);
        Assert.Equal(("Suspended", null, "GELVANI TRADERS|SPICE PACKS", true), (l[u + "G"].PublicStatus, l[u + "G"].PublicReason, l[u + "G"].PublicWords, l[u + "G"].PublicOwnProducts));
        // Nothing changed since: nothing is written again.
        Assert.Equal(0, (await CertifiedListService.RefreshAsync(tx, null, NullLogger.Instance, default)).Changed);

        // A certificate changed since then is found at once; one withdrawn leaves the unit in the list as withdrawn.
        await tx.ExecuteSqlAsync("UPDATE dbo.MsmeCertifications SET CertificationPhase = 'WITHDRAWN', CertificationStatusDate = GETDATE() WHERE ZedId = 'ZEDTEST107A' AND Certification = 'Gold';");
        Assert.True((await CertifiedListService.RefreshAsync(tx, DateTime.Now.AddMinutes(-10), NullLogger.Instance, default)).Changed >= 1);
        Assert.Equal("Withdrawn", (await LinesAsync(tx))[u + "A"].PublicStatus);

        // Blocked as shifted: out of the list within the next short pass; blocked for another reason: the certificate's own status stays.
        foreach (var column in new[] { "BlockedOn datetime", "BlockReason varchar(20)" })
            await tx.ExecuteSqlAsync($"IF COL_LENGTH('dbo.Msme', '{column.Split(' ')[0]}') IS NULL ALTER TABLE dbo.Msme ADD {column} NULL;");
        await UnitAsync(tx, u + "H", "Harvona Shifted Works");
        await UnitAsync(tx, u + "I", "Ishvana Closed Works");
        foreach (var unit in new[] { "H", "I" }) await CertificateAsync(tx, u + unit, "Bronze", 6, "ACTIVE");
        await CertifiedListService.RefreshAsync(tx, null, NullLogger.Instance, default);
        Assert.Equal("Active", (await LinesAsync(tx))[u + "H"].PublicStatus);
        await tx.ExecuteSqlAsync("UPDATE dbo.Msme SET BlockedOn = GETDATE(), BlockReason = CASE ZedId WHEN 'ZEDTEST107H' THEN 'SHIFTED' ELSE 'CLOSED' END WHERE ZedId IN ('ZEDTEST107H', 'ZEDTEST107I');");
        await CertifiedListService.RefreshAsync(tx, DateTime.Now.AddMinutes(-10), NullLogger.Instance, default);
        l = await LinesAsync(tx);
        Assert.Equal((null, null, null), (l[u + "H"].PublicName, l[u + "H"].PublicStatus, l[u + "H"].CertifiedOf));
        Assert.Equal("Active", l[u + "I"].PublicStatus);
        await CertifiedListService.RefreshAsync(tx, null, NullLogger.Instance, default);
        Assert.Null((await LinesAsync(tx))[u + "H"].PublicName);
        await tx.ExecuteSqlAsync("UPDATE dbo.Msme SET BlockedOn = NULL, BlockReason = NULL WHERE ZedId = 'ZEDTEST107H';");
        await CertifiedListService.RefreshAsync(tx, null, NullLogger.Instance, default);
        Assert.Equal("Active", (await LinesAsync(tx))[u + "H"].PublicStatus);
        await tx.ExecuteSqlAsync("DELETE FROM dbo.Msme WHERE ZedId IN ('ZEDTEST107H', 'ZEDTEST107I');");

        // The page itself.
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var list = new CertifiedList(tx, cache);
        async Task<string[]> Find(CertifiedListSearch f, S? s = null) => [.. (await list.SearchAsync(s ?? Shown(), f with { Per = 50 }, default)).Units.Select(x => x.Name)];
        Assert.Equal(["Arvona 100% Castings"], await Find(new("rods 100%")));          // the product and the name, "%" as a letter
        Assert.Empty(await Find(new("rods 100%"), Shown(S.Products)));
        Assert.Equal(["Gelvani Traders"], await Find(new("spice pack")));
        Assert.Empty(await Find(new("spice pack"), Shown(S.Own)));
        Assert.Equal(["Delvora Foods"], await Find(new("delvora")));
        Assert.Empty(await Find(new("delvora"), Shown(S.Expired)));
        Assert.Empty(await Find(new("100_")));
        var odisha = (await list.ChoicesAsync(default)).States.Single(x => x.Name == "Odisha");
        Assert.Contains("Khordha", odisha.Districts);
        var found = await Find(new(State: odisha.Code, District: "Khordha", Size: "Small", Sector: "24"));
        Assert.Equal(["Arvona 100% Castings", "Belvani Forge", "Corvani Pumps", "Delvora Foods", "Gelvani Traders"], found.Where(n => n.Split(' ')[0] is "Arvona" or "Belvani" or "Corvani" or "Delvora" or "Gelvani"));
        Assert.Contains("Belvani Forge", await Find(new(Level: "Silver", Status: "Suspended", State: odisha.Code)));
        var page = await list.SearchAsync(Shown(), new(Per: 10, Page: 2), default);
        Assert.Equal((2, page.All), (page.Page, page.Levels.Sum(x => x.Units)));
        Assert.Equal(page.Total, page.All);
        // The pages read from the end follow those read from the start: every unit once, in the order of the names.
        var pages = new List<int>();
        for (var no = 1; no <= (page.Total + 9) / 10; no++) pages.AddRange((await list.SearchAsync(Shown(), new(Per: 10, Page: no), default)).Units.Select(x => x.Id));
        var order = await tx.QuerySqlAsync<int>("SELECT PublicCertificationId FROM dbo.Msme WHERE PublicName IS NOT NULL ORDER BY PublicName, ZedId;");
        Assert.Equal(order, pages);
        Assert.NotEmpty((await list.PageInfoAsync(Shown(), default)).Sectors!);
        await list.WarmAsync(Shown(), default);

        // The pop-up's read gives the unit of the certificate in the list only.
        var id = (await list.SearchAsync(Shown(), new("belvani"), default)).Units.Single().Id;
        var row = Assert.Single(await tx.QuerySqlAsync<CertifiedListUnit.Row>(CertifiedListUnit.Sql, new { Id = id }));
        Assert.Equal((u + "B_R_12", "Silver", "Belvani Forge", "Suspended"), (row.ZedId, row.Certification, row.Name, row.Status));
        var bronze = (await tx.QuerySqlAsync<int>("SELECT Id FROM dbo.MsmeCertifications WHERE ZedId = 'ZEDTEST107B';")).Single();
        Assert.Empty(await tx.QuerySqlAsync<CertifiedListUnit.Row>(CertifiedListUnit.Sql, new { Id = bronze }));
    });
}
