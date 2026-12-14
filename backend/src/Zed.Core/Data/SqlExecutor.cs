using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Zed.Core.Data;

/// <summary>
/// Thin wrapper over the existing stored procedures. Business rules stay in SQL Server;
/// this class only opens connections, passes parameters and maps result sets.
/// </summary>
public interface ISqlExecutor
{
    Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default);

    /// <summary>For procedures that return several result sets (the legacy DataSet pattern).</summary>
    Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default);

    Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default);

    /// <summary>
    /// Parameterised inline SQL, for the few places the legacy code did not use a procedure. Database names in it
    /// (ZED_CONSULTANT.dbo.X) get the <c>Database:Prefix</c> of a prefixed test set (<see cref="ZedDatabaseNames"/>).
    /// </summary>
    Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default);

    Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default);

    /// <summary>
    /// An exclusive lock named <paramref name="resource"/>, held until the result is disposed: one holder at a time across every
    /// process and server on this database (<see cref="SqlExecutor"/>: sp_getapplock), so a double click, a retry, or the web and
    /// the mobile API acting on one case together cannot both pass a "current status" check before either has written. The
    /// default (test doubles) is a lock of this process only.
    /// </summary>
    Task<IAsyncDisposable> LockAsync(string resource, CancellationToken ct = default) => ProcessLocks.TakeAsync(resource, ct);

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): runs <paramref name="work"/> as one transaction: every call it makes on the executor it is
    /// given shares one connection and transaction (<see cref="SqlExecutor"/>), committed when the work ends and rolled back when it
    /// throws, so a save of several statements is never left half-done. Calls inside it run one after another (one connection).
    /// The default (test doubles, wrappers) runs the work on this executor.
    /// </summary>
    Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default) => work(this);
}

public static class SqlExecutorTransactions
{
    /// <summary><see cref="ISqlExecutor.InTransactionAsync{T}"/> for work without a result.</summary>
    public static Task InTransactionAsync(this ISqlExecutor db, Func<ISqlExecutor, Task> work, CancellationToken ct = default) =>
        db.InTransactionAsync(async tx => { await work(tx); return true; }, ct);
}

/// <summary>Named exclusive locks of this process (<see cref="ISqlExecutor.LockAsync"/> without a database).</summary>
public static class ProcessLocks
{
    private sealed class Entry
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public int Users;
    }

    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<IAsyncDisposable> TakeAsync(string resource, CancellationToken ct = default)
    {
        Entry entry;
        lock (Entries)
        {
            if (!Entries.TryGetValue(resource, out entry!)) Entries[resource] = entry = new Entry();
            entry.Users++;
        }
        try
        {
            await entry.Gate.WaitAsync(ct);
        }
        catch
        {
            Leave(resource, entry);
            throw;
        }
        return new Held(resource, entry);
    }

    private static void Leave(string resource, Entry entry)
    {
        lock (Entries)
            if (--entry.Users == 0) Entries.Remove(resource);
    }

    private sealed class Held(string resource, Entry entry) : IAsyncDisposable
    {
        private int _done;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                entry.Gate.Release();
                Leave(resource, entry);
            }
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A database lock (<see cref="ISqlExecutor.LockAsync"/>) not granted within <see cref="SqlExecutor.LockWait"/>.</summary>
public sealed class DbLockTimeoutException(string resource)
    : TimeoutException($"Another request is still working on this ({resource}). Please try again in a minute.");

public sealed class SqlExecutor(string connectionString, int commandTimeoutSeconds = 120) : ISqlExecutor
{
    public async Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        var rows = await conn.QueryAsync<T>(Command(procedure, parameters, CommandType.StoredProcedure, ct));
        return rows.AsList();
    }

    public async Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        await using var grid = await conn.QueryMultipleAsync(Command(procedure, parameters, CommandType.StoredProcedure, ct));
        var sets = new List<IReadOnlyList<IDictionary<string, object?>>>();
        while (!grid.IsConsumed)
        {
            // 2026-12-02: a procedure that selects nothing (ZED_CONSULTANT's SP_INSERT_USER) has no result set; Dapper then
            // throws "No columns were selected" (Consultancy → add consultant answered 500 after the row was inserted).
            // No result set = no sets, and callers read an empty result.
            IEnumerable<dynamic> read;
            try { read = await grid.ReadAsync(); }
            catch (InvalidOperationException e) when (e.Message.Contains("No columns were selected", StringComparison.Ordinal)) { break; }
            var rows = read
                .Select(r =>
                {
                    // Some procedures select a column twice (e.g. ZED_SURVEILLANCE SP_MSME_GET_DETAILS:
                    // ApplicationReceived). The old DataTable kept the first and renamed the rest; keep the first.
                    var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (k, v) in (IDictionary<string, object?>)r) d.TryAdd(k, v);
                    return (IDictionary<string, object?>)d;
                })
                .ToList();
            sets.Add(rows);
        }
        return new ResultSets(sets);
    }

    public async Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        return await conn.ExecuteAsync(Command(procedure, parameters, CommandType.StoredProcedure, ct));
    }

    public async Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        return await conn.ExecuteAsync(Command(ZedDatabaseNames.Map(sql), parameters, CommandType.Text, ct));
    }

    public async Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        var rows = await conn.QueryAsync<T>(Command(ZedDatabaseNames.Map(sql), parameters, CommandType.Text, ct));
        return rows.AsList();
    }

    private CommandDefinition Command(string text, object? parameters, CommandType type, CancellationToken ct) =>
        new(text, parameters, commandType: type, commandTimeout: commandTimeoutSeconds, cancellationToken: ct);

    /// <summary>2026-12-13 (Admin audit follow-up): one connection and transaction for the whole work (see the interface).</summary>
    public async Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        T result;
        try
        {
            result = await work(new Transactional(conn, tx, commandTimeoutSeconds));
        }
        catch
        {
            // The server may already have rolled it back (XACT_ABORT, a severe error): nothing more to undo then.
            if (tx.Connection is not null) await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>The executor given to the work of <see cref="InTransactionAsync{T}"/>: its connection and transaction.</summary>
    private sealed class Transactional(SqlConnection conn, SqlTransaction tx, int timeout) : ISqlExecutor
    {
        private CommandDefinition Command(string text, object? parameters, CommandType type, CancellationToken ct) =>
            new(text, parameters, tx, timeout, type, cancellationToken: ct);

        public async Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) =>
            (await conn.QueryAsync<T>(Command(procedure, parameters, CommandType.StoredProcedure, ct))).AsList();

        public async Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default)
        {
            await using var grid = await conn.QueryMultipleAsync(Command(procedure, parameters, CommandType.StoredProcedure, ct));
            var sets = new List<IReadOnlyList<IDictionary<string, object?>>>();
            while (!grid.IsConsumed)
            {
                IEnumerable<dynamic> read;
                try { read = await grid.ReadAsync(); }
                catch (InvalidOperationException e) when (e.Message.Contains("No columns were selected", StringComparison.Ordinal)) { break; }
                sets.Add(read.Select(r =>
                {
                    var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (k, v) in (IDictionary<string, object?>)r) d.TryAdd(k, v);
                    return (IDictionary<string, object?>)d;
                }).ToList());
            }
            return new ResultSets(sets);
        }

        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) =>
            conn.ExecuteAsync(Command(procedure, parameters, CommandType.StoredProcedure, ct));

        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) =>
            conn.ExecuteAsync(Command(ZedDatabaseNames.Map(sql), parameters, CommandType.Text, ct));

        public async Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default) =>
            (await conn.QueryAsync<T>(Command(ZedDatabaseNames.Map(sql), parameters, CommandType.Text, ct))).AsList();

        /// <summary>Already in the transaction: the work runs in it.</summary>
        public Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default) => work(this);
    }

    /// <summary>How long <see cref="LockAsync"/> waits for another holder (a final submit runs in seconds).</summary>
    public static readonly TimeSpan LockWait = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 2026-11-27: sp_getapplock owned by the session of a connection of its own, kept open while the lock is held. The connection
    /// is not pooled, so closing it (dispose, or the process ending) always frees the lock. The process's own lock is taken first,
    /// so requests of one process queue there instead of each opening a connection.
    /// </summary>
    public async Task<IAsyncDisposable> LockAsync(string resource, CancellationToken ct = default)
    {
        var local = await ProcessLocks.TakeAsync(resource, ct);
        var conn = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        try
        {
            await conn.OpenAsync(ct);
            var p = new DynamicParameters();
            p.Add("@Resource", LockName(resource));
            p.Add("@LockMode", "Exclusive");
            p.Add("@LockOwner", "Session");
            p.Add("@LockTimeout", (int)LockWait.TotalMilliseconds);
            p.Add("@Result", dbType: DbType.Int32, direction: ParameterDirection.ReturnValue);
            await conn.ExecuteAsync(new CommandDefinition("sp_getapplock", p, commandType: CommandType.StoredProcedure,
                commandTimeout: (int)LockWait.TotalSeconds + 30, cancellationToken: ct));
            if (p.Get<int>("@Result") < 0) throw new DbLockTimeoutException(resource);
            return new DbLock(conn, local);
        }
        catch
        {
            await conn.DisposeAsync();
            await local.DisposeAsync();
            throw;
        }
    }

    /// <summary>The applock resource (at most 255 characters).</summary>
    internal static string LockName(string resource) => ("ZEDV4:" + resource) is var n && n.Length > 255 ? n[..255] : n;

    private sealed class DbLock(SqlConnection conn, IAsyncDisposable local) : IAsyncDisposable
    {
        private int _done;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            try
            {
                await conn.DisposeAsync();   // not pooled: the session ends and its lock with it
            }
            finally
            {
                await local.DisposeAsync();
            }
        }
    }
}

/// <summary>Result sets returned by a multi-select procedure, read by index like the old DataSet.Tables[n].</summary>
public sealed class ResultSets(IReadOnlyList<IReadOnlyList<IDictionary<string, object?>>> sets)
{
    public int Count => sets.Count;

    public IReadOnlyList<IDictionary<string, object?>> this[int index] =>
        index < sets.Count ? sets[index] : [];

    /// <summary>First column of the first row of a set, as text (e.g. the ERRORMSG column).</summary>
    public string? Scalar(int index) =>
        this[index].FirstOrDefault()?.Values.FirstOrDefault()?.ToString();

    /// <summary>
    /// Columns never sent to a browser, whatever a procedure selects (many legacy procedures use
    /// SELECT * on Users and similar tables).
    /// </summary>
    public static readonly IReadOnlySet<string> SensitiveColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Password", "PasswordHash", "StoredPassword", "PwdCode", "OTP", "Otp", "Token", "AccessToken", "SecretKey", "WorkingKey", "AccessCode", "MerchantKey", "Salt",
    };

    /// <summary>
    /// Result sets as a JSON-ready object: <c>{ name0: [rows], name1: [rows], ... }</c>, keeping the
    /// procedure's column names (the legacy pages bound to these names). Sensitive columns are removed.
    /// Sets beyond the given names are named Table{n}, like the old DataSet JSON.
    /// </summary>
    public Dictionary<string, IReadOnlyList<IDictionary<string, object?>>> ToClient(params string[] names)
    {
        var result = new Dictionary<string, IReadOnlyList<IDictionary<string, object?>>>();
        for (var i = 0; i < Math.Max(Count, names.Length); i++)
        {
            var name = i < names.Length ? names[i] : (i == 0 ? "Table" : "Table" + i);
            result[name] = this[i].Select(row => (IDictionary<string, object?>)row
                .Where(kv => !SensitiveColumns.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value is DBNull ? null : kv.Value)).ToList();
        }
        return result;
    }
}

public static class RowExtensions
{
    public static string Text(this IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) && v is not null and not DBNull ? v.ToString() ?? "" : "";

    /// <summary>The unit's name as shown everywhere (2026-12-12): the plant name the MSME chose at registration
    /// (<c>PUnitName</c>), or the Udyam enterprise name when the row has no plant name. 2026-12-14: the Consultancy portal's
    /// SP_RA_GET_CERTIFICATE_DETAILS returns the enterprise name only as <c>EstablishmentName</c>, so that is the next fallback
    /// (a blank plant name left the milestone report mail with no unit name).</summary>
    public static string UnitName(this IDictionary<string, object?> row) => UnitNames.Pick(row.Text("PUnitName"),
        string.IsNullOrWhiteSpace(row.Text("EnterpriseName")) ? row.Text("EstablishmentName") : row.Text("EnterpriseName"));
}

/// <summary>2026-12-12: a unit is named by the plant (unit) the MSME selected at registration, <c>dbo.Msme.PUnitName</c>,
/// not by the Udyam enterprise name. <c>EnterpriseName</c> is used only when the plant name is blank.</summary>
public static class UnitNames
{
    /// <summary>The SQL expression for an alias of <c>dbo.Msme</c> (or any row with both columns), e.g. <c>Sql("M")</c>.</summary>
    public static string Sql(string alias) =>
        $"COALESCE(NULLIF(LTRIM(RTRIM({alias}.PUnitName)), ''), {alias}.EnterpriseName)";

    /// <summary>The plant name when it is not blank, otherwise the enterprise name (trimmed; "" when both are blank).</summary>
    public static string Pick(string? unitName, string? enterpriseName) =>
        string.IsNullOrWhiteSpace(unitName) ? (enterpriseName ?? "").Trim() : unitName.Trim();

    /// <summary>Reads one unit's name, for code whose row (often a legacy procedure's) has only the enterprise name.</summary>
    public const string ByZedIdSql =
        "SELECT TOP (1) COALESCE(NULLIF(LTRIM(RTRIM(PUnitName)), ''), EnterpriseName) AS UnitName FROM dbo.Msme WHERE ZedId = @ZedId;";

    public sealed class Row
    {
        public string? UnitName { get; init; }
    }

    /// <summary>
    /// The name of the unit of a ZED ID (a surveillance, reset or rejected copy's "_" suffix is dropped), else
    /// <paramref name="fallback"/> (no row, or the database failed: the caller's answer or mail still goes out).
    /// </summary>
    public static async Task<string> OfAsync(ISqlExecutor db, string? zedId, string? fallback, CancellationToken ct)
    {
        var id = (zedId ?? "").Trim();
        var cut = id.IndexOf('_');
        if (cut > 0) id = id[..cut];
        if (id.Length is 0 or > 50) return (fallback ?? "").Trim();
        try
        {
            var name = (await db.QuerySqlAsync<Row>(ByZedIdSql, new { ZedId = new DbString { Value = id, IsAnsi = true, Length = 50 } }, ct))
                .FirstOrDefault()?.UnitName;
            return Pick(name, fallback);
        }
        catch (System.Data.Common.DbException)
        {
            return (fallback ?? "").Trim();
        }
    }
}

/// <summary>Names of the three databases. Their procedures reference each other by these names.</summary>
public static class ZedDatabases
{
    public const string Main = "Main";
    public const string Consultancy = "Consultancy";
    public const string Surveillance = "Surveillance";

    public static string RequireConnectionString(this IConfiguration config, string name) =>
        config.GetConnectionString(name) is { Length: > 0 } cs
            ? cs
            : throw new InvalidOperationException(
                $"Connection string '{name}' is not configured. Set ConnectionStrings:{name} " +
                "(user secrets or environment variable ConnectionStrings__" + name + ").");
}
