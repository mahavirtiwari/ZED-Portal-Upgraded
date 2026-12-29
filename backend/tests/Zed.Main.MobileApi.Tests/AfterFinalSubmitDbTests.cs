using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Tests;

[CollectionDefinition("After final submit", DisableParallelization = true)]
public sealed class AfterFinalSubmitCollection;

/// <summary>
/// 2026-12-30 (the user confirmed rule 45): what arrives after the unit's Final Submit is refused with nothing saved, neither a row
/// nor a file: basic information, ESG checklist, documents, photos. Documents and photos are taken again only while an NC is open,
/// and then only a document of that NC round: a document of the first submission left on a second phone used to replace the PDF the
/// assessor opens. The app's calls on the real procedures, main and surveillance (ZED_TEST_SQL, the local ZEDV4CHK_ZEDCS_V2_LIVE;
/// one transaction, rolled back).
/// </summary>
[Collection("After final submit")]
public sealed class AfterFinalSubmitDbTests
{
    private const string Unit = "ZEDMSME974501", Assessor = "ZEDDA974501";
    private const int FirstDocument = 97450101, NcDocument = 97450102;
    private const string Submitted = "Your application is already submitted.";
    private const string Jpeg = "/9j/4AAQSkZJRg==";

    [Theory]
    [InlineData("Bronze", "Desktop", 4)]
    [InlineData("Silver", "DesktopOnsite", 14)]
    [InlineData("Gold", "DesktopRemote", 14)]
    [InlineData("ZEDX", "DesktopOnsite", 14)]
    public Task Main_takes_nothing_after_the_final_submit_but_the_open_nc(string level, string flow, int ncStatus) =>
        RunAsync(false, level, async c =>
        {
            // Before the Final Submit: everything is taken, also twice.
            await c.AllTakenAsync("p1");
            await c.AllTakenAsync("p1");
            c.Ok(await c.PostAsync("FinalSubmit", new { userName = Unit, certificationType = level }));
            Assert.Equal(2, (await c.Db.QuerySqlAsync<int>("SELECT CertificationStatus FROM dbo.MsmeCertifications WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level })).Single());
            await c.NothingTakenAsync("after the Final Submit");
            await NcAsync(c, flow, ncStatus);
        });

    [Theory]
    [InlineData("Bronze", 4)]
    [InlineData("Silver", 14)]
    public Task Surveillance_takes_nothing_after_the_final_submit_but_the_open_nc(string level, int ncStatus) =>
        RunAsync(true, level, async c =>
        {
            await c.AllTakenAsync("p1");
            await c.SetAsync("CertificationStatus = 2");
            await c.NothingTakenAsync("after the Final Submit");
            await NcAsync(c, null, ncStatus);
        });

    private static async Task NcAsync(Case c, string? flow, int ncStatus)
    {
        // An NC is raised: its own document row (EvidenceId of its own, NcCount 1).
        await c.SetAsync($"CertificationStatus = {ncStatus}, NcCount = 1, NcStatus = 1, Nc1Status = 1, NcFinalClosureDt = DATEADD(DAY, 30, GETDATE())" + (flow is null ? "" : $", AssessmentFlow = '{flow}'"));
        await c.DocumentRowAsync(NcDocument, 1);
        await c.RefusedAsync("basic information in the NC", c.DetailsRefused, () => c.BasicInfoAsync("p2"));
        await c.RefusedAsync("ESG checklist in the NC", c.DetailsRefused, () => c.EsgAsync());
        await c.RefusedAsync("a document of the first submission in the NC", c.OldDocument, () => c.DocumentAsync(FirstDocument, "late"));
        await c.RefusedAsync("the second photo of that document", c.OldDocument, () => c.DocumentAsync(FirstDocument, "late", isFirst: false));
        await c.RefusedAsync("that document by the old call", c.OldDocument, () => c.OldDocumentCallAsync(FirstDocument, "late"));
        c.Ok(await c.DocumentAsync(NcDocument, "reply"));
        Assert.Equal("%PDF-1.4 reply", File.ReadAllText(c.Pdf(NcDocument)));
        c.Ok(await c.PhotosAsync("p3"));

        await c.SetAsync("NcFinalClosureDt = DATEADD(DAY, -1, GETDATE())");
        await c.NothingTakenAsync("past the NC date", anyMessage: true);
        await c.SetAsync("NcFinalClosureDt = DATEADD(DAY, 30, GETDATE()), Nc1Status = 2, NcStatus = 2");
        await c.NothingTakenAsync("the NC answered");
        await c.SetAsync("CertificationStatus = 16, SaCertificateNo = 'TEST-974501'" + (flow is null ? "" : ", CertificationPhase = 'COMPLETED'"));
        await c.NothingTakenAsync("the NC closed, certified");
    }

    private static async Task RunAsync(bool surveillance, string level, Func<Case, Task> test)
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var b = new SqlConnectionStringBuilder(cs);
        if (surveillance) b.InitialCatalog = b.InitialCatalog.Replace("ZEDCS_V2_LIVE", "ZED_SURVEILLANCE", StringComparison.Ordinal);
        try
        {
            await new SqlExecutor(b.ConnectionString).InTransactionAsync(async tx =>
            {
                var db = new OneAtATime(tx);
                using var host = new MobileTestHost();
                if (surveillance) host.Settings["Mobile:System"] = "Surveillance";
                await using var real = host.WithWebHostBuilder(x => x.ConfigureTestServices(s =>
                {
                    s.RemoveAll<ISqlExecutor>();
                    s.AddSingleton<ISqlExecutor>(db);
                }));
                var c = new Case(db, host, real.CreateClient(), surveillance, level);
                await c.CreateAsync();
                await test(c);
                throw new UndoException();
            });
        }
        catch (UndoException)
        {
            // everything written is rolled back
        }
    }

    private sealed class UndoException : Exception;

    /// <summary>One unit at one level, and the app's calls for it.</summary>
    private sealed class Case(OneAtATime db, MobileTestHost host, HttpClient client, bool surveillance, string level)
    {
        public ISqlExecutor Db => db;

        // The unit's app says that the application is submitted (the user's words); the assessor's surveillance calls keep theirs.
        public string DetailsRefused => surveillance ? "Invalid Details." : Submitted + " These details were not sent.";
        public string DocumentRefused => surveillance ? "Invalid Details." : Submitted + " This document was not sent.";
        public string OldDocument => surveillance ? "This evidence is not part of the current submission." : DocumentRefused;

        public async Task CreateAsync()
        {
            if (!surveillance)
                await db.ExecuteSqlAsync($"INSERT INTO dbo.Msme (ZedId, Is{level}PaymentDone) VALUES (@Unit, 1);", new { Unit });
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.MsmeBasicInformation (ZedId, EnterpriseName) VALUES (@Unit, 'Test unit'); " +
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, DesktopAssessorId, PaidAppForms) VALUES (@Unit, @level, 1, 0, @Assessor, '[]');",
                new { Unit, level, Assessor });
            await DocumentRowAsync(FirstDocument, 0);
        }

        public Task DocumentRowAsync(int id, int nc) => db.ExecuteSqlAsync(
            "INSERT INTO dbo.MsmeEvidences (EvidenceId, ZedId, SectionCode, RequirementCode, EvidenceCode, SectionType, EvidenceName, NcCount, RequirementId, ValidationRequired) " +
            "VALUES (@id, @Unit, '1', '1', '1', @level, 'Document', @nc, 990001, 0);", new { id, Unit, level, nc });

        public Task SetAsync(string set) =>
            db.ExecuteSqlAsync($"UPDATE dbo.MsmeCertifications SET {set} WHERE ZedId = @Unit AND Certification = @level;", new { Unit, level });

        public async Task<JsonElement> PostAsync(string action, object body)
        {
            var r = await client.PostAsJsonAsync((surveillance ? "/Surveillance/" : "/Msme/") + action, body);
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        }

        public Task<JsonElement> BasicInfoAsync(string photo) => PostAsync("SubmitBasicInformation", new
        {
            userName = Unit, certificationType = level,
            basicInformation = new
            {
                auditsConducted = "Yes", domesticCustomers = "Customer " + photo, rawMaterialImported = "No", energySources = new[] { "Solar" },
                productDetailsList = new[] { new { productName = "Bolt " + photo, exported = "No", productPhoto = new { photoId = photo, isPdf = false } } },
                siteExteriorPhotos = new[] { new { photoId = "site" + photo, photo = Jpeg, name = "s", timeStamp = "t" } },
            },
        });

        public Task<JsonElement> EsgAsync(string answer = "Yes") => PostAsync("SubmitEsgChecklist", new
        {
            userName = Unit, certificationType = level,
            esgChecklist = new[] { new { code = 1, question = "Q1", answer } }, socialOhsChecklist = new[] { new { code = 2, question = "Q2", answer } },
        });

        private static string PdfBase64(string text) => Convert.ToBase64String(Encoding.ASCII.GetBytes("%PDF-1.4 " + text));

        public Task<JsonElement> DocumentAsync(int id, string text, bool isFirst = true) => PostAsync("SubmitEvidenceV2", new
        {
            userName = Unit, certificationType = level, evidenceId = id.ToString(), isFirst, isLast = true,
            photo = JsonSerializer.Serialize(new { photoId = "doc" + text, isPdf = true, photo = PdfBase64(text) }),
        });

        public Task<JsonElement> OldDocumentCallAsync(int id, string text) => PostAsync("SubmitEvidenceNotUsed", new
        {
            userName = Unit, certificationType = level, evidenceId = id.ToString(), isFirst = true, isLast = true,
            photos = new[] { new { photoId = "old" + text, isPdf = true, photo = PdfBase64(text) } },
        });

        public Task<JsonElement> PhotosAsync(string photo) =>
            PostAsync("SubmitPhotos", new { userName = Unit, certificationType = level, photos = new[] { new { photoId = photo, photo = Jpeg } } });

        public string Pdf(int id) => Path.Combine(host.StorageRoot, "Photos", Unit, level, "Evidences", id + ".pdf");

        public void Ok(JsonElement e) => Assert.True(e.GetProperty("status").GetString() == "1", e + "\n" + string.Join("\n", db.Errors));

        public async Task AllTakenAsync(string photo)
        {
            Ok(await BasicInfoAsync(photo));
            Ok(await EsgAsync());
            Ok(await PhotosAsync(photo));
            Ok(await DocumentAsync(FirstDocument, "first"));
            Assert.Equal("%PDF-1.4 first", File.ReadAllText(Pdf(FirstDocument)));
        }

        public async Task NothingTakenAsync(string when, bool anyMessage = false)
        {
            var (message, document) = anyMessage ? (null, null) : (DetailsRefused, DocumentRefused);
            await RefusedAsync("basic information " + when, message, () => BasicInfoAsync("late"));
            await RefusedAsync("ESG checklist " + when, message, () => EsgAsync("No"));
            await RefusedAsync("photos " + when, message, () => PhotosAsync("late"));
            await RefusedAsync("document " + when, document, () => DocumentAsync(FirstDocument, "late"));
            await RefusedAsync("document by the old call " + when, document, () => OldDocumentCallAsync(FirstDocument, "late"));
        }

        /// <summary>Refused with the message, and every row and file of the unit is as it was.</summary>
        public async Task RefusedAsync(string what, string? message, Func<Task<JsonElement>> call)
        {
            var (files, rows) = (Files(), await RowsAsync());
            var e = await call();
            Assert.True(e.GetProperty("status").GetString() == "0", $"{what}: taken");
            if (message is not null) Assert.Equal((what, message), (what, e.GetProperty("errorMessage").GetString()));
            Assert.True(files == Files(), what + ": refused, but a file was written");
            Assert.Equal((what, rows), (what, await RowsAsync()));
        }

        private async Task<string> RowsAsync()
        {
            var parts = new List<string>();
            foreach (var table in new[] { "MsmeCertifications", "MsmeProducts", "MsmeRawMaterials", "MsmePhotos", "MsmeEvidences", "EsgCheckList", "CheckListReport" })
                parts.Add(table + " " + (await db.QuerySqlAsync<string>($"SELECT CONCAT(COUNT(*), ':', CHECKSUM_AGG(BINARY_CHECKSUM(*))) FROM dbo.{table} WHERE ZedId = @Unit;", new { Unit })).Single());
            return string.Join("\n", parts);
        }

        private string Files() => !Directory.Exists(host.StorageRoot) ? "" : string.Join("\n",
            Directory.EnumerateFiles(host.StorageRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(f => Path.GetRelativePath(host.StorageRoot, f) + "=" + Convert.ToBase64String(File.ReadAllBytes(f))));
    }

    /// <summary>The app's calls on the test's one transaction: one statement at a time.</summary>
    private sealed class OneAtATime(ISqlExecutor tx) : ISqlExecutor
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>What SQL Server refused, for the message of a failed test.</summary>
        public List<string> Errors { get; } = [];

        private async Task<T> RunAsync<T>(Func<Task<T>> call)
        {
            await _gate.WaitAsync();
            try { return await call(); }
            catch (SqlException e)
            {
                Errors.Add(e.Message);
                throw;
            }
            finally { _gate.Release(); }
        }

        public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(() => tx.QueryProcAsync<T>(procedure, parameters, ct));
        public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(() => tx.QueryProcMultipleAsync(procedure, parameters, ct));
        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) => RunAsync(() => tx.ExecuteProcAsync(procedure, parameters, ct));
        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) => RunAsync(() => tx.ExecuteSqlAsync(sql, parameters, ct));
        public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default) => RunAsync(() => tx.QuerySqlAsync<T>(sql, parameters, ct));
    }
}
