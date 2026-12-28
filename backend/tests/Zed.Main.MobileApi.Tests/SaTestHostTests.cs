using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models.Assessor;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// <see cref="MobileTestHost"/> plus allotment rows for the assessor ownership query (FakeSql's
/// inline queries always return nothing) and procedures that fail like SQL Server does.
/// </summary>
public sealed class AssessorTestHost : IDisposable
{
    public MobileTestHost Host { get; } = new();
    public AllotmentSql Sql { get; }
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public AssessorTestHost()
    {
        Sql = new AllotmentSql(Host.Sql);
    }

    public FakeSql Fake => Host.Sql;
    public FakeDevices Devices => Host.Devices;
    public string StorageRoot => Host.StorageRoot;
    public Dictionary<string, string?> Settings => Host.Settings;

    /// <summary>Created on first use, so tests can change <see cref="Settings"/> first.</summary>
    public HttpClient Client => _client ??= (_factory = Host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
    {
        s.RemoveAll<ISqlExecutor>();
        s.AddSingleton<ISqlExecutor>(Sql);
    }))).CreateDefaultClient(new SaTokenHandler(this));

    /// <summary>
    /// 2026-12-13 (code review): the site assessor app's writes need its app token (TokenRequired). A call to /SA/ without one
    /// carries the token of the assessor it names (saId, else userName), as the signed-in app does; false sends none.
    /// </summary>
    public bool AutoToken { get; set; } = true;

    private sealed class SaTokenHandler(AssessorTestHost t) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (t.AutoToken && !request.Headers.Contains(global::Zed.Core.Mobile.AppTokens.Header) &&
                request.RequestUri?.AbsolutePath.Contains("/SA/", StringComparison.OrdinalIgnoreCase) == true &&
                await UserOfAsync(request.Content) is { } user)
                request.Headers.Add(global::Zed.Core.Mobile.AppTokens.Header, await t._factory!.Services
                    .GetRequiredService<global::Zed.Core.Mobile.AppTokens>().IssueAsync(global::Zed.Core.Mobile.MobileApps.SiteAssessor, user, null));
            return await base.SendAsync(request, ct);
        }

        private static async Task<string?> UserOfAsync(HttpContent? content)
        {
            string? Pick(Func<string, string?> value) => value("saId") is { Length: > 0 } sa ? sa : value("userName") is { Length: > 0 } u ? u : null;
            if (content is MultipartFormDataContent form)
            {
                var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var part in form)
                    if (part is StringContent && part.Headers.ContentDisposition?.Name?.Trim('"') is { } name)
                        parts[name] = await part.ReadAsStringAsync();
                return Pick(k => parts.GetValueOrDefault(k));
            }
            if (content is null || content.Headers.ContentType?.MediaType != "application/json") return null;
            try
            {
                using var doc = JsonDocument.Parse(await content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
                return Pick(k => doc.RootElement.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, k, StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: JsonValueKind.String } p ? p.Value.GetString() : null);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public async Task<(JsonElement Body, string ContentType, int Status)> Post(string path, object body)
    {
        var r = await Client.PostAsync(path, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        var text = await r.Content.ReadAsStringAsync();
        return (JsonDocument.Parse(text).RootElement, r.Content.Headers.ContentType?.MediaType ?? "", (int)r.StatusCode);
    }

    public async Task<JsonElement> Json(string path, object body) => (await Post(path, body)).Body;

    public IEnumerable<(string Name, object? Args)> CallsTo(string name) =>
        Fake.Calls.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public object? LastArgs(string name) => CallsTo(name).Last().Args;

    public static string? Arg(object? args, string name) => FakeSql.Arg(args, name);

    /// <summary>Rows of a table-valued parameter passed through Dapper's DynamicParameters.</summary>
    public static DataTable? Tvp(object? args, string name)
    {
        if (args is not Dapper.DynamicParameters dp || !dp.ParameterNames.Contains(name)) return null;
        var tvp = dp.Get<object>(name);
        return tvp?.GetType().GetField("table", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(tvp) as DataTable;
    }

    public string FileUnderRoot(params string[] parts) => Path.Combine([StorageRoot, .. parts]);

    public IEnumerable<string> AllFiles() =>
        Directory.Exists(StorageRoot) ? Directory.EnumerateFiles(StorageRoot, "*", SearchOption.AllDirectories) : [];

    public static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    /// <summary>The start of a JPEG file: enough for the upload content check (MobileStorage.RequireContent).</summary>
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    public static readonly byte[] Pdf = "%PDF-1.4 test"u8.ToArray();
    public static string JpegBase64 => Convert.ToBase64String(Jpeg);
    public static string PdfBase64 => Convert.ToBase64String(Pdf);

    public void Dispose()
    {
        _client?.Dispose();
        _factory?.Dispose();
        Host.Dispose();
    }
}

public sealed class FakeDbException(string message) : DbException(message);

/// <summary>FakeSql with answers for the assessor allotment query and procedures that throw.</summary>
public sealed class AllotmentSql(FakeSql inner) : ISqlExecutor
{
    /// <summary>(ZedId, Certification) to (lead, co).</summary>
    public ConcurrentDictionary<(string ZedId, string Cert), (string? Lead, string? Co)> Allotments { get; } = new();
    public ConcurrentDictionary<string, bool> Failing { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ZedId to its Master Admin resets (0292).</summary>
    public ConcurrentDictionary<string, int> Resets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Allot(string zedId, string cert, string? lead, string? co = null) =>
        Allotments[(zedId.ToUpperInvariant(), cert.ToUpperInvariant())] = (lead, co);

    private void ThrowIfFailing(string name)
    {
        if (Failing.ContainsKey(name)) throw new FakeDbException("Could not find stored procedure '" + name + "'.");
    }

    public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) =>
        inner.QueryProcAsync<T>(procedure, parameters, ct);

    public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        ThrowIfFailing(procedure);
        return inner.QueryProcMultipleAsync(procedure, parameters, ct);
    }

    public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        ThrowIfFailing(procedure);
        return inner.ExecuteProcAsync(procedure, parameters, ct);
    }

    public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) =>
        inner.ExecuteSqlAsync(sql, parameters, ct);

    /// <summary>Recorded by the inner fake (<see cref="FakeSql.Transacted"/>).</summary>
    public Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default) =>
        inner.InTransactionAsync(_ => work(this), ct);

    public async Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
    {
        var rowsOfInner = await inner.QuerySqlAsync<T>(sql, parameters, ct);
        if (typeof(T) != typeof(AssessorAllotment) || !sql.Contains("MsmeCertifications", StringComparison.Ordinal)) return rowsOfInner;
        var key = ((FakeSql.Arg(parameters, "ZedId") ?? "").ToUpperInvariant(), (FakeSql.Arg(parameters, "Certification") ?? "").ToUpperInvariant());
        if (!Allotments.TryGetValue(key, out var a)) return [];
        return (IReadOnlyList<T>)(object)new List<AssessorAllotment> { new() { SiteAssessorId = a.Lead, CoAssessorId = a.Co, Resets = Resets.TryGetValue(FakeSql.Arg(parameters, "ZedId") ?? "", out var n) ? n : null } };
    }
}
