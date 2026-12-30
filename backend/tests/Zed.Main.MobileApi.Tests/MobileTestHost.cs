using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>The real mobile API pipeline with the database, mail and device records replaced by fakes.</summary>
public sealed class MobileTestHost : WebApplicationFactory<Program>
{
    public FakeSql Sql { get; } = new();
    public FakeEmail Email { get; } = new();
    public FakeDevices Devices { get; } = new();
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "zed-mobile-tests-" + Guid.NewGuid().ToString("N"));
    public Dictionary<string, string?> Settings { get; } = new();
    /// <summary>The server's log files: beside the storage root, not in it (the tests check what the app's actions stored there).</summary>
    public string LogFolder { get; } = Path.Combine(Path.GetTempPath(), "zed-mobile-test-logs-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Main", "Server=unused;Database=unused");
        builder.UseSetting("Mobile:StorageRoot", StorageRoot);
        builder.UseSetting("Logging:File:Folder", LogFolder);
        builder.UseSetting("Mobile:MaxFileBytes", "1000");
        foreach (var (k, v) in Settings) builder.UseSetting(k, v);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<ISqlExecutor>(); s.AddSingleton<ISqlExecutor>(Sql);
            s.RemoveAll<IEmailSender>(); s.AddSingleton<IEmailSender>(Email);
            s.RemoveAll<IDeviceBindings>(); s.AddSingleton<IDeviceBindings>(Devices);
            // Probe endpoints that echo what the legacy binder produced.
            s.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, recursive: true);
        try
        {
            if (Directory.Exists(LogFolder)) Directory.Delete(LogFolder, recursive: true);
        }
        catch (IOException)
        {
            // the logger may still hold today's file for a moment; the temp folder is cleaned by the system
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

    public static string? Arg(object? args, string name) => args switch
    {
        Dapper.DynamicParameters dp => !dp.ParameterNames.Contains(name) ? null : dp.Get<object?>(name) switch { Dapper.DbString s => Sent(s), var v => v?.ToString() },
        _ => args?.GetType().GetProperty(name)?.GetValue(args) switch { Dapper.DbString s => Sent(s), var v => v?.ToString() },
    };

    /// <summary>What SQL Server receives: a DbString longer than its Length is cut (2026-12-26: a list of photo ids was cut at 50 unseen).</summary>
    private static string? Sent(Dapper.DbString s) => s.Value is { } v && s.Length > 0 && v.Length > s.Length ? v[..s.Length] : s.Value;

    /// <summary>The calls made inside a transaction (<see cref="InTransactionAsync{T}"/>), and the transactions undone by an error.</summary>
    public ConcurrentQueue<string> Transacted { get; } = new();
    public int RolledBack { get; private set; }
    private bool _inTransaction;

    public async Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default)
    {
        _inTransaction = true;
        try
        {
            return await work(this);
        }
        catch
        {
            RolledBack++;
            throw;
        }
        finally
        {
            _inTransaction = false;
        }
    }

    private ResultSets Run(string name, object? args)
    {
        Calls.Enqueue((name, args));
        if (_inTransaction) Transacted.Enqueue(name);
        return Procs.TryGetValue(name, out var f) ? f(args) : Sets();
    }

    public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => Task.FromResult(Run(procedure, parameters));
    public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) { Run(procedure, parameters); return Task.FromResult(1); }
    public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) { Run(sql, parameters); return Task.FromResult(1); }
    /// <summary>Rows of inline queries, by the start of their text (none by default).</summary>
    public ConcurrentDictionary<string, Func<object?, IEnumerable<object?>>> Queries { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
    {
        Calls.Enqueue((sql, parameters));
        var match = Queries.FirstOrDefault(q => sql.StartsWith(q.Key, StringComparison.OrdinalIgnoreCase));
        if (match.Value is null) return Task.FromResult<IReadOnlyList<T>>([]);
        IReadOnlyList<T> rows = match.Value(parameters)
            .Select(r => System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(r))!).ToList();
        return Task.FromResult(rows);
    }
}

public sealed class FakeEmail : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();
    public Task SendAsync(EmailMessage message, CancellationToken ct = default) { Sent.Enqueue(message); return Task.CompletedTask; }
}

/// <summary>A user's recorded phones in an app, in the order they were remembered (the last one is the registered phone).</summary>
public sealed class KnownPhones : IEnumerable<string>
{
    private readonly List<string> _ids = [];

    public void Add(string id)
    {
        lock (_ids)
        {
            _ids.Remove(id);
            _ids.Add(id);
        }
    }

    public string? Last()
    {
        lock (_ids) return _ids.Count == 0 ? null : _ids[^1];
    }

    public IEnumerator<string> GetEnumerator()
    {
        lock (_ids) return _ids.ToList().GetEnumerator();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class FakeDevices : IDeviceBindings
{
    public ConcurrentDictionary<(string App, string User), KnownPhones> Known { get; } = new();
    public ConcurrentQueue<(string App, string User, string? Device, string Path, DeviceCheck Outcome, bool Refused)> Events { get; } = new();
    /// <summary>What each sign-in recorded about the phone (make, app version, IP).</summary>
    public ConcurrentQueue<(string App, string User, DeviceInfo? Device, string? Ip, string? AppVersion)> Remembered { get; } = new();

    public Task RememberAsync(string app, string userKey, DeviceInfo? device, string? ip, string? appVersion = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(device?.deviceId))
        {
            Known.GetOrAdd((app, userKey.ToUpperInvariant()), _ => []).Add(device.deviceId);
            Remembered.Enqueue((app, userKey, device, ip, appVersion));
        }
        return Task.CompletedTask;
    }

    public Task<DeviceCheck> CheckAsync(string app, string userKey, string? deviceId, CancellationToken ct = default)
    {
        if (!Known.TryGetValue((app, userKey.ToUpperInvariant()), out var ids)) return Task.FromResult(DeviceCheck.NoBinding);
        if (string.IsNullOrWhiteSpace(deviceId)) return Task.FromResult(DeviceCheck.Missing);
        return Task.FromResult(ids.Contains(deviceId) ? DeviceCheck.Known : DeviceCheck.Unknown);
    }

    public Task RecordAsync(string app, string userKey, string? deviceId, string path, string? ip, DeviceCheck outcome, bool refused, CancellationToken ct = default)
    {
        Events.Enqueue((app, userKey, deviceId, path, outcome, refused));
        return Task.CompletedTask;
    }

    /// <summary>Calls without a valid app token (<see cref="AppTokens"/>).</summary>
    public ConcurrentQueue<(string App, string User, string Path, AppTokenCheck Outcome, bool Refused)> TokenEvents { get; } = new();

    public Task RecordTokenAsync(string app, string userKey, string path, string? ip, AppTokenCheck outcome, bool refused, CancellationToken ct = default)
    {
        TokenEvents.Enqueue((app, userKey, path, outcome, refused));
        return Task.CompletedTask;
    }

    /// <summary>The phone registered last (the last one remembered).</summary>
    public Task<RegisteredDevice?> RegisteredAsync(string app, string userKey, CancellationToken ct = default) =>
        Task.FromResult(Known.TryGetValue((app, userKey.ToUpperInvariant()), out var ids) && ids.Last() is { } last
            ? new RegisteredDevice(last, "Test Phone", "14", null, null, null, null) : null);

    public Task KeepOnlyAsync(string app, string userKey, string deviceId, CancellationToken ct = default)
    {
        Known[(app, userKey.ToUpperInvariant())] = [deviceId];
        return Task.CompletedTask;
    }
}

// ---- Probe endpoints (test assembly only) ----

public sealed class ProbeRequest
{
    public string? userName { get; set; }
    public string? zedId { get; set; }
    public int count { get; set; }
    public int? optional { get; set; }
    public decimal amount { get; set; }
    public bool flag { get; set; }
    public DateTime? when { get; set; }
    public DeviceInfo? deviceInfo { get; set; }
    public List<ProbePhoto>? photos { get; set; }
    public List<string>? tags { get; set; }
}

public sealed class ProbePhoto
{
    public string? photoId { get; set; }
    public bool isPdf { get; set; }
    public Microsoft.AspNetCore.Http.IFormFile? file_data { get; set; }
}

public sealed class ProbeController : LegacyMobileController
{
    [HttpPost]
    public IActionResult Echo(ProbeRequest request) => LegacyJson(new
    {
        request.userName, request.zedId, request.count, request.optional, request.amount, request.flag, request.when,
        deviceId = request.deviceInfo?.deviceId,
        apiLevel = request.deviceInfo?.apiLevel,
        photos = request.photos?.Select(p => new { p.photoId, p.isPdf, file = p.file_data?.FileName }),
        request.tags,
    });

    [HttpPost]
    public IActionResult Simple(string userName, string? version, int ncCount) => LegacyJson(new { userName, version, ncCount });

    [HttpPost]
    public IActionResult Files(ProbeRequest request, List<Microsoft.AspNetCore.Http.IFormFile>? files, Microsoft.AspNetCore.Http.IFormFile? video_data) =>
        LegacyJson(new { request.userName, files = files?.Select(f => f.FileName), video = video_data?.FileName });

    [HttpPost]
    [DeviceBound(MobileApps.Msme)]
    public IActionResult Guarded(ProbeRequest request) => LegacyJson(ServiceResponse.Ok());

    /// <summary>Echoes the unit it acts on, so a test sees which identity the device and token checks were held against.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.Msme)]
    public IActionResult GuardedEcho(ProbeRequest request) => LegacyJson(new { status = "1", acted = request.zedId ?? request.userName });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId")]
    public IActionResult AssessorGuarded(string? saId, string? zedId) => LegacyJson(ServiceResponse.Ok());

    [HttpPost]
    public IActionResult Boom() => throw new InvalidOperationException("secret detail");

    [HttpPost]
    public IActionResult Traverse(string name, [FromServices] MobileStorage storage) => LegacyJson(new { path = storage.Folder("Photos", name) });

    [HttpPost]
    public IActionResult Dates() => LegacyJson(new { at = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), none = (DateTime?)null, text = "<b>हिन्दी</b>" });
}
