using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

[CollectionDefinition("Final submit once", DisableParallelization = true)]
public sealed class FinalSubmitOnceCollection;

/// <summary>
/// 2026-12-30 (the user confirmed rule 48, migration 0306): a second Final Submit of the same application is ignored: one submission,
/// one history line, one agency, one mail; the same for the reply to an NC and for a surveillance. A new application of the level
/// (rejected, renewed) or of another level is submitted as before. The app's calls on the real procedures (ZED_TEST_SQL, the local
/// ZEDV4CHK_ZEDCS_V2_LIVE and ZEDV4CHK_ZED_SURVEILLANCE): one transaction rolled back, but for the two presses at the same moment,
/// which need connections of their own: their rows are saved and deleted by the test.
/// </summary>
[Collection("Final submit once")]
public sealed class FinalSubmitOnceDbTests
{
    private const string Unit = "ZEDMSME994801", Agency = "ZEDAA994801", Assessor = "ZEDDA994801", State = "Rule 48 test state";

    [Theory]
    [InlineData("Bronze")]
    [InlineData("Silver")]
    [InlineData("Gold")]
    [InlineData("ZEDX")]
    public Task The_second_press_is_ignored(string level) => RolledBackAsync(false, level, async c =>
    {
        // A line left by an earlier submission is put aside by the first press only.
        await c.Db.ExecuteSqlAsync("INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType) VALUES (@Unit, 'Submitted on  earlier', GETDATE(), @level, 'BasicInfoStatus');", new { Unit, level });
        c.Ok(await c.SubmitAsync());
        await c.SubmittedOnceAsync();
        Assert.Equal(1, await c.CountAsync("SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit + '_DEL' AND CertificationType = @level AND Descrip = 'Submitted on  earlier'"));

        var before = await c.SavedAsync();
        for (var press = 2; press <= 3; press++)
        {
            c.Refused(await c.SubmitAsync(), "Final submission already done. Please review.");
            await c.Db.ExecuteProcAsync("SP_APP_MSME_FINAL_SUBMIT", new { ZedId = Unit, CertificationType = level });   // the procedure on its own
            Assert.Equal(before, await c.SavedAsync());
        }
        await c.SubmittedOnceAsync();
    });

    [Theory]
    [InlineData("Bronze", "SP_MONITORING_REJECT_CERTIFICATION", "_D_")]
    [InlineData("Gold", "SP_MONITORING_REJECT_CERTIFICATION", "_D_")]
    [InlineData("Silver", "SP_RESET_FOR_RE_CERTIFICATION", "_R_")]
    [InlineData("ZEDX", "SP_RESET_FOR_RE_CERTIFICATION", "_R_")]
    public Task A_rejected_or_renewed_unit_submits_the_same_level_again(string level, string setAside, string mark) => RolledBackAsync(false, level, async c =>
    {
        c.Ok(await c.SubmitAsync());
        c.Refused(await c.SubmitAsync());
        await c.Db.ExecuteProcAsync(setAside, new { UserId = "ADMIN1", ZedId = Unit, CertificationType = level, RoleId = "1" });
        // The new application, as the payment makes it.
        await c.Db.ExecuteSqlAsync("INSERT INTO dbo.MsmePaymentInfo (ZedId, Certification, CreatedDate) VALUES (@Unit, @level, DATEADD(MINUTE, 1, GETDATE()));", new { Unit, level });
        await c.Db.ExecuteProcAsync("SP_V4_PAID_APPLICATION", new { ZedId = Unit, Certification = level });
        Assert.Equal(1, await c.CountAsync("SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level AND CertificationStatus = 1"));
        await c.FillAsync();

        // The allotment log keeps the line of the application before: one more for this one.
        c.Mails.Clear();
        c.Ok(await c.SubmitAsync());
        await c.SubmittedOnceAsync(allotments: 2);
        var before = await c.SavedAsync();
        c.Refused(await c.SubmitAsync());
        Assert.Equal(before, await c.SavedAsync());
        await c.SubmittedOnceAsync(allotments: 2);
        Assert.Equal(1, await c.CountAsync($"SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId LIKE @Unit + '{mark.Replace("_", "[_]")}%' AND CertificationType = @level AND StatusType = 'BasicInfoStatus'"));
    });

    [Fact]
    public Task The_next_level_is_submitted_on_its_own() => RolledBackAsync(false, "Bronze", async c =>
    {
        c.Ok(await c.SubmitAsync());
        await c.SetAsync("CertificationStatus = 6, DaCertificateNo = 'TEST-994801', CertificationPhase = 'COMPLETED'");
        var bronze = await c.SavedAsync();
        await c.Db.ExecuteSqlAsync("UPDATE dbo.Msme SET IsSilverPaymentDone = 1 WHERE ZedId = @Unit; INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus) VALUES (@Unit, 'Silver', 1);", new { Unit });
        var silver = c.At("Silver");
        await silver.FillAsync();
        c.Mails.Clear();
        silver.Ok(await silver.SubmitAsync());
        silver.Refused(await silver.SubmitAsync());
        await silver.SubmittedOnceAsync();
        Assert.Equal(bronze, await c.SavedAsync());
    });

    [Theory]
    [InlineData(false, "Bronze", 4)]
    [InlineData(false, "Silver", 14)]
    [InlineData(true, "Bronze", 4)]
    [InlineData(true, "Silver", 14)]
    public Task The_reply_to_an_nc_counts_once_per_round(bool surveillance, string level, int status) => RolledBackAsync(surveillance, level, async c =>
    {
        for (var round = 1; round <= 2; round++)
        {
            await c.SetAsync($"CertificationStatus = {status}, NcCount = {round}, NcStatus = 1, Nc{round}Status = 1, NcFinalClosureDt = DATEADD(DAY, 30, GETDATE())");
            c.Mails.Clear();
            c.Ok(await c.SubmitAsync());
            Assert.Equal(1, await c.CountAsync($"SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level AND CertificationStatus = {status} AND NcStatus = 2 AND Nc{round}Status = 2"));
            var before = await c.SavedAsync();
            c.Refused(await c.SubmitAsync(), surveillance ? null : $"Your reply to non-conformance {round} is already submitted.");
            await c.Db.ExecuteProcAsync("SP_APP_MSME_FINAL_SUBMIT", new { ZedId = Unit, CertificationType = level });
            Assert.Equal(before, await c.SavedAsync());
            Assert.Equal(1, await c.CountAsync($"SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit AND CertificationType = @level AND StatusType = 'Nc{round}Submitted'"));
            Assert.Single(c.Mails);
        }
    });

    [Theory]
    [InlineData("Bronze")]
    [InlineData("Silver")]
    public Task A_surveillance_is_submitted_once(string level) => RolledBackAsync(true, level, async c =>
    {
        c.Ok(await c.SubmitAsync());
        await c.SubmittedOnceAsync();
        var before = await c.SavedAsync();
        c.Refused(await c.SubmitAsync());
        await c.Db.ExecuteProcAsync("SP_APP_MSME_FINAL_SUBMIT", new { ZedId = Unit, CertificationType = level });
        Assert.Equal(before, await c.SavedAsync());
        await c.SubmittedOnceAsync();
    });

    /// <summary>The phone's connection drops as the submission is saved: it is saved whole (history, agency), and pressing again adds nothing.</summary>
    [Fact]
    public Task A_lost_connection_does_not_leave_it_half_submitted() => RolledBackAsync(false, "Silver", async c =>
    {
        using var phone = new CancellationTokenSource();
        var lost = false;
        c.Db.Before = async procedure =>
        {
            if (lost || procedure != "SP_APP_MSME_FINAL_SUBMIT") return;
            lost = true;
            await phone.CancelAsync();
            await Task.Delay(200);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.SubmitAsync(phone.Token));
        for (var i = 0; i < 100 && c.Mails.IsEmpty; i++) await Task.Delay(100);
        Assert.True(lost);
        await c.SubmittedOnceAsync();
        c.Refused(await c.SubmitAsync());
        await c.SubmittedOnceAsync();
    });

    // ---------------------------------------------------------------- Two presses at the same moment: saved rows, deleted at the end

    [Theory]
    [InlineData(false, "Bronze", false)]
    [InlineData(false, "Silver", false)]
    [InlineData(false, "Silver", true)]
    [InlineData(false, "ZEDX", false)]
    [InlineData(true, "Bronze", false)]
    [InlineData(true, "Silver", false)]
    public Task Two_presses_at_the_same_moment_submit_once(bool surveillance, string level, bool chosenAgency) => SavedAndDeletedAsync(surveillance, level, async c =>
    {
        if (chosenAgency) await c.ChooseAgencyAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => c.SubmitAsync())));
        Assert.True(answers.Count(a => a.GetProperty("status").GetString() == "1") == 1, string.Join("\n", answers));
        await c.SubmittedOnceAsync(chosenAgency);
    });

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public Task Two_presses_at_the_same_moment_answer_the_nc_once(bool surveillance, int status) => SavedAndDeletedAsync(surveillance, "Bronze", async c =>
    {
        await c.SetAsync($"CertificationStatus = {status}, NcCount = 1, NcStatus = 1, Nc1Status = 1, NcFinalClosureDt = DATEADD(DAY, 30, GETDATE())");
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => c.SubmitAsync())));
        Assert.True(answers.Count(a => a.GetProperty("status").GetString() == "1") == 1, string.Join("\n", answers));
        Assert.Equal(1, await c.CountAsync("SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit AND StatusType = 'Nc1Submitted'"));
        Assert.Single(c.Mails);
    });

    /// <summary>Without the server's lock (an old server beside a new one): the procedure alone lets one through.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    public Task The_procedure_alone_lets_one_of_many_through(bool surveillance, int nc) => SavedAndDeletedAsync(surveillance, "Silver", async c =>
    {
        for (var turn = 0; turn < 5; turn++)
        {
            await c.Db.ExecuteSqlAsync("DELETE FROM dbo.MsmeHistory WHERE ZedId LIKE @Unit + '%';" + (surveillance ? " DELETE FROM dbo.AdditionalSupportQuestions WHERE ZedId = @Unit;" : " DELETE FROM dbo.AgencyAllotmentHistory WHERE ZedId = @Unit;"), new { Unit });
            await c.SetAsync(nc == 0 ? "CertificationStatus = 1, NcCount = 0, CertificationBodyUserId = NULL" : "CertificationStatus = 14, NcCount = 1, NcStatus = 1, Nc1Status = 1");
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => c.Db.ExecuteProcAsync("SP_APP_MSME_FINAL_SUBMIT", new { ZedId = Unit, CertificationType = "Silver" }))));
            Assert.Equal(1, await c.CountAsync($"SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit AND StatusType = '{(nc == 0 ? "BasicInfoStatus" : "Nc1Submitted")}'"));
            Assert.Equal(0, await c.CountAsync("SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit + '_DEL'"));
            if (nc == 0) Assert.Equal(1, await c.CountAsync($"SELECT COUNT(*) FROM dbo.{(surveillance ? "AdditionalSupportQuestions" : "AgencyAllotmentHistory")} WHERE ZedId = @Unit"));
        }
    });

    // ---------------------------------------------------------------- Set-up

    private static string? Database(bool surveillance)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return null;
        var b = new SqlConnectionStringBuilder(cs);
        if (surveillance) b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        return b.ConnectionString;
    }

    private static async Task RolledBackAsync(bool surveillance, string level, Func<Case, Task> test)
    {
        if (Database(surveillance) is not { } cs) return;
        try
        {
            await new SqlExecutor(cs).InTransactionAsync(async tx =>
            {
                await RunAsync(new Calls(tx, 1), surveillance, level, test);
                throw new UndoException();
            });
        }
        catch (UndoException)
        {
            // everything written is rolled back
        }
    }

    private static async Task SavedAndDeletedAsync(bool surveillance, string level, Func<Case, Task> test)
    {
        if (Database(surveillance) is not { } cs) return;
        var db = new SqlExecutor(cs);
        await DeleteAsync(db, surveillance);
        try
        {
            await RunAsync(new Calls(db, 50), surveillance, level, test);
        }
        finally
        {
            await DeleteAsync(db, surveillance);
        }
    }

    private static Task DeleteAsync(SqlExecutor db, bool surveillance) => db.ExecuteSqlAsync(
        string.Concat(new[] { "MsmeHistory", "MsmeProducts", "MsmeCertifications", "MsmeBasicInformation", "Msme" }.Append(surveillance ? "AdditionalSupportQuestions" : "AgencyAllotmentHistory")
            .Select(t => $"DELETE FROM dbo.{t} WHERE ZedId = @Unit OR ZedId LIKE @Unit + '[_]%'; ")) +
        (surveillance ? "" : "DELETE FROM dbo.PurchaseOrders WHERE PartyId = @Agency; DELETE FROM dbo.AgencyUserStates WHERE UserId = @Agency; DELETE FROM dbo.Users WHERE UserId = @Agency;"),
        new { Unit, Agency });

    private static async Task RunAsync(Calls db, bool surveillance, string level, Func<Case, Task> test)
    {
        using var host = new MobileTestHost();
        if (surveillance) host.Settings["Mobile:System"] = "Surveillance";
        await using var real = host.WithWebHostBuilder(x => x.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton<ISqlExecutor>(db);
        }));
        var c = new Case(db, host, real.CreateClient(), real.Services, surveillance, level);
        await c.CreateAsync();
        await test(c);
    }

    private sealed class UndoException : Exception;

    /// <summary>One unit at one level, paid and filled, and its Final Submit in the app.</summary>
    private sealed class Case(Calls db, MobileTestHost host, HttpClient client, IServiceProvider services, bool surveillance, string level)
    {
        private string? _chosen;

        public Calls Db => db;
        public System.Collections.Concurrent.ConcurrentQueue<Zed.Core.Email.EmailMessage> Mails => host.Email.Sent;
        public Case At(string other) => new(db, host, client, services, surveillance, other);

        public async Task CreateAsync()
        {
            await db.ExecuteSqlAsync($"INSERT INTO dbo.Msme (ZedId, Is{level}PaymentDone, EmailId, EnterpriseName, PStateName) VALUES (@Unit, 1, 'unit@example.test', 'Test unit', @State);", new { Unit, State });
            await db.ExecuteSqlAsync("INSERT INTO dbo.MsmeBasicInformation (ZedId, EnterpriseName) VALUES (@Unit, 'Test unit'); " +
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, DesktopAssessorId) VALUES (@Unit, @level, 1, 0, @assessor);",
                new { Unit, level, assessor = surveillance ? Assessor : null });
            await FillAsync();
            // An agency of its own (this unit's state only), so that there is one to allot whatever this database holds.
            if (!surveillance)
                await db.ExecuteSqlAsync(
                    "INSERT INTO dbo.Users (UserId, UserName, RoleId, IsActive, DesktopVerification, SiteVerification) VALUES (@Agency, 'Rule 48 agency', 2, 1, 1, 1); " +
                    "INSERT INTO dbo.AgencyUserStates (UserId, RoleId, States, IsActive) VALUES (@Agency, 2, @State, 1); " +
                    "INSERT INTO dbo.PurchaseOrders (PartyId, Level, PoNumber, PoDate, Cases, CreatedOn) SELECT @Agency, v.L, 'PO-48', '2026-01-01', 50, GETDATE() FROM (VALUES ('Bronze'), ('Silver'), ('Gold'), ('ZEDX')) v(L);",
                    new { Agency, State });
        }

        public Task FillAsync() => db.ExecuteSqlAsync(
            "UPDATE dbo.MsmeCertifications SET DomesticCustomers = 'Customer', RawMaterialImported = 'No' WHERE ZedId = @Unit AND Certification = @level; " +
            "INSERT INTO dbo.MsmeProducts (ZedId, Certification, ProductName, NcCount) VALUES (@Unit, @level, 'Bolt', 0);", new { Unit, level });

        public Task SetAsync(string set) => db.ExecuteSqlAsync($"UPDATE dbo.MsmeCertifications SET {set} WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level });

        public async Task<int> CountAsync(string sql) => (await db.QuerySqlAsync<int>(sql, new { Unit, level })).Single();

        /// <summary>The applicant picks the agency (with a ZED Facilitator's help): the rebuilt app's call, with its token.</summary>
        public async Task ChooseAgencyAsync()
        {
            client.DefaultRequestHeaders.Add(AppTokens.Header, await services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.Msme, Unit, Unit));
            _chosen = Agency;
        }

        public async Task<JsonElement> SubmitAsync(CancellationToken ct = default)
        {
            var r = await client.PostAsJsonAsync(surveillance ? "/Surveillance/FinalSubmit" : "/Msme/FinalSubmit",
                new { userName = Unit, certificationType = level, facilitatorAgencyId = _chosen, suitableForSilverUpgrade = "Yes", handholdingSupport = "No" }, ct);
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement;
        }

        public void Ok(JsonElement e) => Assert.True(e.GetProperty("status").GetString() == "1", e + "\n" + string.Join("\n", db.Errors));

        public void Refused(JsonElement e, string? message = null)
        {
            Assert.True(e.GetProperty("status").GetString() == "0", "accepted again");
            if (message is not null) Assert.Equal(message, e.GetProperty("errorMessage").GetString());
        }

        /// <summary>One submission, one history line, one agency (main) or one set of answers (surveillance), one mail.</summary>
        public async Task SubmittedOnceAsync(bool chosen = false, int allotments = 1)
        {
            Assert.True(db.Errors.IsEmpty, string.Join("\n", db.Errors));
            Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level AND CertificationStatus = 2 AND EvidenceSubmissionDate IS NOT NULL"));
            Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM dbo.MsmeHistory WHERE ZedId = @Unit AND CertificationType = @level AND StatusType = 'BasicInfoStatus'"));
            if (surveillance)
                Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM dbo.AdditionalSupportQuestions WHERE ZedId = @Unit AND Certification = @level"));
            else
            {
                Assert.Equal(1, await CountAsync("SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level AND CertificationBodyUserId IS NOT NULL"));
                Assert.Equal(allotments, await CountAsync("SELECT COUNT(*) FROM dbo.AgencyAllotmentHistory WHERE ZedId = @Unit AND CertificationType = @level AND ISNULL(AllotType, '') <> 'Manual'"));
                Assert.Equal(chosen ? 1 : 0, await CountAsync("SELECT COUNT(*) FROM dbo.AgencyAllotmentHistory WHERE ZedId = @Unit AND CertificationType = @level AND AllotType = 'Manual'"));
            }
            Assert.Single(Mails);
        }

        /// <summary>The level's rows as they are: status, dates, agency, history, allotments.</summary>
        public async Task<string> SavedAsync()
        {
            var parts = new List<string>();
            foreach (var (table, column) in new[] { ("MsmeCertifications", "Certification"), ("MsmeHistory", "CertificationType"), ("MsmeProducts", "Certification"),
                         surveillance ? ("AdditionalSupportQuestions", "Certification") : ("AgencyAllotmentHistory", "CertificationType") })
                parts.Add(table + " " + (await db.QuerySqlAsync<string>($"SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(BINARY_CHECKSUM(*))) FROM dbo.{table} WHERE ZedId LIKE @Unit + '%' AND {column} = @level;", new { Unit, level })).Single());
            return string.Join("\n", parts);
        }
    }

    /// <summary>The app's calls on the test's one transaction (one statement at a time), or on connections of their own.</summary>
    private sealed class Calls(ISqlExecutor inner, int atOnce) : ISqlExecutor
    {
        private readonly SemaphoreSlim _gate = new(atOnce, atOnce);

        /// <summary>What SQL Server refused.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Errors { get; } = new();
        public Func<string, Task>? Before { get; set; }

        private async Task<T> RunAsync<T>(string what, Func<Task<T>> call)
        {
            if (Before is { } before) await before(what);
            await _gate.WaitAsync();
            try { return await call(); }
            catch (SqlException e)
            {
                Errors.Enqueue(e.Message);
                throw;
            }
            finally { _gate.Release(); }
        }

        public Task<IAsyncDisposable> LockAsync(string resource, CancellationToken ct = default) =>
            inner is SqlExecutor real ? real.LockAsync(resource, ct) : ProcessLocks.TakeAsync(resource, ct);
        public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(procedure, () => inner.QueryProcAsync<T>(procedure, parameters, ct));
        public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(procedure, () => inner.QueryProcMultipleAsync(procedure, parameters, ct));
        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(procedure, () => inner.ExecuteProcAsync(procedure, parameters, ct));
        /// <summary>The app's change history names the live database itself (V4MsmeEditHistory): not written by this test.</summary>
        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) =>
            sql.Contains("V4MsmeEditHistory", StringComparison.Ordinal) ? Task.FromResult(0) : RunAsync(sql, () => inner.ExecuteSqlAsync(sql, parameters, ct));
        public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default) => RunAsync(sql, () => inner.QuerySqlAsync<T>(sql, parameters, ct));
    }
}
