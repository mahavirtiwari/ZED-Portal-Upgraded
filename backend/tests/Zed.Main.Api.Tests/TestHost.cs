using System.Collections.Concurrent;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>Runs the real API pipeline with the database, Udyam service and SMTP replaced by fakes.</summary>
public sealed class TestHost : WebApplicationFactory<Program>
{
    public FakeSql Sql { get; } = new();
    public FakeEmail Email { get; } = new();
    public FakeUdyam Udyam { get; } = new();
    public const string WorkingKey = "ABCDEF0123456789ABCDEF0123456789";
    public const string ReconciliationKey = "0123456789ABCDEF0123456789ABCDEF";
    public FakeGstin Gstin { get; } = new();
    /// <summary>The other portal's API of professional verification (Settings → Professional Verification, Api mode).</summary>
    public FakeHttp ProfessionalApi { get; } = new();
    /// <summary>2026-12-19: CCAvenue's Order Status API (CcAvenue:VerifyOrderStatus); unanswered (404) unless a test sets it.</summary>
    public FakeHttp CcAvenueStatusApi { get; } = new();

    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "zed-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>Set before the first request: Portal:AssessmentStorageRoot, the live layout's separate folder of the apps' files.</summary>
    public string? AssessmentStorageRoot { get; set; }

    /// <summary>Extra settings, set before the first request (e.g. Msme:WebEntry).</summary>
    public Dictionary<string, string> Settings { get; } = new();

    /// <summary>2026-12-06: extra services, registered before the first request (e.g. a keyed "Main" executor on the Consultancy host).</summary>
    public Action<IServiceCollection>? ExtraServices { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Main", "Server=unused;Database=unused");
        builder.UseSetting("Recaptcha:Enabled", "false");
        builder.UseSetting("Portal:StorageRoot", StorageRoot);
        // 2026-11-21: the file log (Zed.Core.Logging) in the test's own folder, never in the source tree.
        builder.UseSetting("Logging:File:Folder", Path.Combine(StorageRoot, "logs"));
        if (AssessmentStorageRoot is not null) builder.UseSetting("Portal:AssessmentStorageRoot", AssessmentStorageRoot);
        builder.UseSetting("Email:ContactInbox", "zed.support@example.test");
        foreach (var (k, v) in Settings) builder.UseSetting(k, v);
        builder.UseSetting("CcAvenue:MerchantId", "12345");
        builder.UseSetting("CcAvenue:AccessCode", "AVTEST");
        builder.UseSetting("CcAvenue:WorkingKey", WorkingKey);
        builder.UseSetting("CcAvenue:ReconciliationWorkingKey", ReconciliationKey);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<ISqlExecutor>(); s.AddSingleton<ISqlExecutor>(Sql);
            ExtraServices?.Invoke(s);
            // 2026-11-21: ZED_CONSULTANT of the handholding milestone 1 allotment (written from main after the payment) is the same fake.
            s.AddKeyedSingleton<ISqlExecutor>(Zed.Portal.Features.Payments.Consultancy.ConsultancyDatabase.WriteKey, Sql);
            // As in production, the Admin's Email Templates apply before the message reaches the (fake) SMTP sender.
            s.RemoveAll<IEmailSender>(); s.AddSingleton<IEmailSender>(sp => new TemplatedEmailSender(Email, sp.GetRequiredService<ILogger<TemplatedEmailSender>>()));
            s.RemoveAll<IUdyamClient>(); s.AddSingleton<IUdyamClient>(Udyam);
            s.RemoveAll<Zed.Portal.Features.Payments.IGstinVerifier>(); s.AddSingleton<Zed.Portal.Features.Payments.IGstinVerifier>(Gstin);
            // The real client (mapping, errors) over a fake handler.
            s.AddHttpClient<Zed.Portal.Features.Staff.Users.IProfessionalApiClient, Zed.Portal.Features.Staff.Users.ProfessionalApiClient>()
                .ConfigurePrimaryHttpMessageHandler(() => new FakeHttp.Handler(ProfessionalApi));
            // Never CCAvenue itself.
            s.AddHttpClient<Zed.Core.Payments.CcAvenueOrderStatus>()
                .ConfigurePrimaryHttpMessageHandler(() => new FakeHttp.Handler(CcAvenueStatusApi));
        });
    }

    /// <summary>
    /// 2026-12-04 (one editing window per case): every test client is one page window that holds the case's edit lease, so it
    /// sends this token in X-Edit-Lease like the page does; a test of a second window sets another token on its client.
    /// </summary>
    public static readonly Guid EditLeaseToken = Guid.Parse("6f1c2a4e-0b7d-4c55-9a0e-1d2b3c4d5e6f");

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Remove(Zed.Core.Assessment.EditLease.Header);
        client.DefaultRequestHeaders.Add(Zed.Core.Assessment.EditLease.Header, EditLeaseToken.ToString());
    }

    /// <summary>Client that behaves like the Angular app: fetches the XSRF cookie and echoes it in a header.</summary>
    public async Task<HttpClient> CreateBrowserAsync()
    {
        var cookies = new System.Net.CookieContainer();
        var client = CreateDefaultClient(new XsrfHandler(cookies, Server.BaseAddress));
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, recursive: true);
        if (AssessmentStorageRoot is not null && Directory.Exists(AssessmentStorageRoot)) Directory.Delete(AssessmentStorageRoot, recursive: true);
    }

    private sealed class XsrfHandler(System.Net.CookieContainer cookies, Uri baseAddress) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!.IsAbsoluteUri ? request.RequestUri : new Uri(baseAddress, request.RequestUri);
            var header = cookies.GetCookieHeader(uri);
            if (header.Length > 0) request.Headers.Add("Cookie", header);
            if (request.Method != HttpMethod.Get && cookies.GetCookies(uri)["XSRF-TOKEN"] is { } xsrf)
                request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf.Value));

            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
                foreach (var c in setCookies) cookies.SetCookies(uri, c);
            return response;
        }
    }
}

public sealed class FakeSql : ISqlExecutor
{
    public ConcurrentDictionary<string, Func<object?, ResultSets>> Procs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentQueue<(string Name, object? Args)> Calls { get; } = new();

    public static ResultSets Sets(params IEnumerable<object>[] sets) =>
        new(sets.Select(rows => (IReadOnlyList<IDictionary<string, object?>>)rows.Select(ToDict).ToList()).ToList());

    private static IDictionary<string, object?> ToDict(object row) => row is IDictionary<string, object?> d ? d :
        row.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(row), StringComparer.OrdinalIgnoreCase);

    private ResultSets Run(string name, object? args)
    {
        RefuseNullCustomParameters(args);
        Calls.Enqueue((name, args));
        return Procs.TryGetValue(name, out var f) ? f(args) : Sets();
    }

    public static string? Arg(object? args, string name) => args switch
    {
        Dapper.DynamicParameters dp => dp.ParameterNames.Contains(name) ? dp.Get<object?>(name) switch { Dapper.DbString s => s.Value, var v => v?.ToString() } : null,
        _ => args?.GetType().GetProperty(name)?.GetValue(args) switch { Dapper.DbString s => s.Value, var v => v?.ToString() },
    };

    public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => Task.FromResult(Run(procedure, parameters));
    public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) { Run(procedure, parameters); return Task.FromResult(1); }
    public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default)
    {
        Run(sql, parameters);
        var match = Executes.FirstOrDefault(e => sql.StartsWith(e.Key, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match.Value?.Invoke(sql, parameters) ?? 1);
    }

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): the transactions run (<see cref="ISqlExecutor.InTransactionAsync{T}"/>): the calls made in
    /// each (by name) and whether it committed. The fake cannot undo the calls of one that threw; a test checks it was rolled back.
    /// </summary>
    public ConcurrentQueue<(IReadOnlyList<string> Calls, bool Committed)> Transactions { get; } = new();

    public async Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default)
    {
        var before = Calls.Count;
        try
        {
            var result = await work(this);
            Transactions.Enqueue((Calls.Skip(before).Select(c => c.Name).ToList(), true));
            return result;
        }
        catch
        {
            Transactions.Enqueue((Calls.Skip(before).Select(c => c.Name).ToList(), false));
            throw;
        }
    }

    /// <summary>
    /// 2026-12-04: rows affected by inline SQL, keyed by the start of the statement (default 1); a function may throw (a guarded
    /// save refused). Used for the edit lease (0 = another window holds it) and the stale-answer guards.
    /// </summary>
    public ConcurrentDictionary<string, Func<string, object?, int>> Executes { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Rows for inline SQL, keyed by the start of the statement; converted to T through JSON.</summary>
    public ConcurrentDictionary<string, Func<object?, IEnumerable<object>>> Queries { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        // Every ZED ID has a registration record to draw its pledge certificate from (PledgeCertificateService.LoadAsync).
        [PledgeQuery] = args => [PledgeRow(Arg(args, "ZedId")!)],
        // 2026-11-22: the report procedures a test database has (every one asked for; a test removes one to hide it).
        ["SELECT name FROM sys.procedures WHERE name IN @Names;"] = args =>
            ((IEnumerable<string>)args!.GetType().GetProperty("Names")!.GetValue(args)!).Select(n => (object)n),
        // 2026-12-11: "no purchase order, no allotment" is on in a real database (no row); the allotment tests written before it give
        // their agencies no PO, so the test database has the Admin's rule off. PoRequiredTests turns it on (removes these rows).
        [Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.MainSql] = PoRuleOff,
        [Zed.Portal.Features.Staff.Expenditure.ExpenditureCountRules.FromConsultancySql] = PoRuleOff,
        // 2026-12-29: every unit registered a month ago, its joining reward not used (the reward ends 1 year after registration).
        [Zed.Core.Payments.JoiningRewardSwitch.UnitSql] = _ => [RewardUnit(Zed.Core.Payments.JoiningRewardSwitch.Today.AddMonths(-1))],
    };

    /// <summary>The unit's row of the joining reward's 1 year (JoiningRewardSwitch.UnitSql): registered late on that day.</summary>
    public static object RewardUnit(DateOnly? registered, bool used = false) =>
        new { RegisteredOn = registered?.ToDateTime(new TimeOnly(23, 30)), Used = used ? 1 : 0 };

    /// <summary>The rows of a portal's joining reward rule in dbo.V4Settings; a null value has no row.</summary>
    public static IEnumerable<object> RewardRule(string? enabled = null, DateOnly? from = null, DateOnly? to = null) =>
        new (string Key, string? Value)[]
        {
            (Zed.Core.Payments.JoiningRewardSwitch.EnabledKey, enabled),
            (Zed.Core.Payments.JoiningRewardSwitch.FromKey, from?.ToString("yyyy-MM-dd")),
            (Zed.Core.Payments.JoiningRewardSwitch.ToKey, to?.ToString("yyyy-MM-dd")),
        }.Where(r => r.Value is not null).Select(r => (object)new { SettingKey = r.Key, SettingValue = r.Value }).ToList();

    /// <summary>The settings read: "false" for the two purchase order rules (off), nothing for any other setting.</summary>
    public static IEnumerable<object> PoRuleOff(object? args) =>
        (Arg(args, "Key") ?? "").StartsWith("Expenditure.PoRequired.", StringComparison.Ordinal) ? ["false"] : [];

    public const string PledgeQuery = "SELECT TOP (1) M.ZedId,";

    public static object PledgeRow(string zedId, string unitName = "Acme Unit 1") => new
    {
        ZedId = zedId, UnitName = unitName, CertificateNo = "ZED_01012026_123", DateOfPledge = "January 1, 2026",
        Address = "Plot 4, Industrial Area, KANPUR, UTTAR PRADESH-208001", UdyogAadharNo = "UDYAM-UP-29-0003915", QrCodeNo = "P11ABCDEF",
    };

    /// <summary>
    /// 2026-11-22 (production 500 on the Master Admin's agency and assessor lists): Dapper refuses a parameter property typed
    /// as a custom parameter (DbString) whose value is null; the fake refuses it the same way, so tests catch it.
    /// </summary>
    public static void RefuseNullCustomParameters(object? args)
    {
        if (args is null or IDictionary<string, object?> or Dapper.DynamicParameters) return;
        foreach (var p in args.GetType().GetProperties())
            if (typeof(Dapper.SqlMapper.ICustomQueryParameter).IsAssignableFrom(p.PropertyType) && p.GetValue(args) is null)
                throw new InvalidOperationException($"Member '{p.Name}' is an ICustomQueryParameter and cannot be null");
    }

    public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
    {
        RefuseNullCustomParameters(parameters);
        Calls.Enqueue((sql, parameters));
        var match = Queries.FirstOrDefault(q => sql.StartsWith(q.Key, StringComparison.OrdinalIgnoreCase));
        var rows = match.Value?.Invoke(parameters) ?? [];
        IReadOnlyList<T> result = rows.Select(r => System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(r))!).ToList();
        return Task.FromResult(result);
    }
}

public sealed class FakeEmail : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();
    /// <summary>When set, sending throws it (a mail server that refuses).</summary>
    public Exception? Fail { get; set; }
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (Fail is not null) throw Fail;
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

public sealed class FakeUdyam : IUdyamClient
{
    public UdyamLookup Result { get; set; } = new(
        new() { ["UdyogAadharNo"] = "UDYAM-UP-29-0003915", ["EnterpriseName"] = "Acme Castings", ["OwnerName"] = "A Kumar", ["State_Id"] = "9", ["District_Id"] = "160", ["EmailId"] = "owner@acme.test", ["EnterpriseType"] = "Micro" },
        [new() { ["PlantIdNo"] = "P1", ["UnitName"] = "Acme Unit 1", ["PAddress"] = "Plot 4, Industrial Area", ["ZedCertified"] = "false" }],
        [new() { ["Activity"] = "Manufacturing", ["Two_DigitActivity"] = "24", ["Four_DigitActivity"] = "2431", ["Five_DigitActivity"] = "24311" }]);

    public Task<UdyamLookup> GetUdyamAsync(string registrationNo, string mobileNo, CancellationToken ct = default) => Task.FromResult(Result);
}

public static class HttpExtensions
{
    public static async Task<string?> ProblemTitle(this HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())?.Title;
}

public sealed class FakeGstin : Zed.Portal.Features.Payments.IGstinVerifier
{
    public bool Valid { get; set; } = true;
    public ConcurrentQueue<string> Calls { get; } = new();

    public Task<Zed.Portal.Features.Payments.GstinResult> VerifyAsync(string zedId, string certification, string gstin, CancellationToken ct)
    {
        Calls.Enqueue(gstin);
        return Task.FromResult(new Zed.Portal.Features.Payments.GstinResult(Valid, Valid ? "GSTIN verified." : "Invalid GSTIN."));
    }
}

/// <summary>Answers outgoing HTTP calls with <see cref="Respond"/> and keeps them (method, address, headers, body).</summary>
public sealed class FakeHttp
{
    public sealed record Request(string Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string? Body);

    public ConcurrentQueue<Request> Requests { get; } = new();
    public Func<Request, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);

    public sealed class Handler(FakeHttp fake) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            var r = new Request(request.Method.Method, request.RequestUri!, headers, body);
            fake.Requests.Enqueue(r);
            return fake.Respond(r);
        }
    }
}

/// <summary>
/// 2026-12-19 (security review I-01): the Admin hand-over marks a pass as taken in the receiving host's own dbo.OTP
/// (<see cref="Zed.Portal.Features.Staff.AdminPortals.AdminPortalsController.TakeSql"/>): this fake answers 1 the first time a hash is taken and 0 after.
/// </summary>
public static class HandoffPasses
{
    /// <summary>Registers the statement on <paramref name="sql"/>; the returned set holds the hashes taken (add one to play another server).</summary>
    public static System.Collections.Concurrent.ConcurrentDictionary<string, bool> TakeOnce(this FakeSql sql)
    {
        var taken = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        sql.Queries[Zed.Portal.Features.Staff.AdminPortals.AdminPortalsController.TakeSql] = args => [taken.TryAdd(FakeSql.Arg(args, "Hash") ?? "", true) ? 1 : 0];
        return taken;
    }
}
