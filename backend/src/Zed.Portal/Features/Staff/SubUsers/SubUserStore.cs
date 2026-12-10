using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.SubUsers;

/// <summary>
/// A row of dbo.V4SubUsers (migration 0012). 2026-11-16 (migration 0087): <see cref="ScopeStates"/> (state codes) and
/// <see cref="ScopeAgencies"/> (agency user IDs), comma-separated, null = no limit. 2026-12-10 (migration 0160): <see cref="ScopeSector"/>
/// (Manufacturing or Services; null = both) and <see cref="ScopeLevels"/> (level codes, comma-separated; null = every level).
/// </summary>
public sealed record SubUserRow(
    string UserId, string OwnerUserId, int OwnerRoleId, string UserName, string? Email, string? MobileNo, string Permissions,
    bool IsActive, string? PasswordHash, int FailedLogins, DateTime? LockedUntil, DateTime? LastLoginAt,
    string? CreatedBy, DateTime CreatedAt, string? ScopeStates, string? ScopeAgencies, string? ScopeSector, string? ScopeLevels)
{
    /// <summary>A row read before migration 0160 (no sector / levels).</summary>
    internal SubUserRow(
        string UserId, string OwnerUserId, int OwnerRoleId, string UserName, string? Email, string? MobileNo, string Permissions,
        bool IsActive, string? PasswordHash, int FailedLogins, DateTime? LockedUntil, DateTime? LastLoginAt,
        string? CreatedBy, DateTime CreatedAt, string? ScopeStates, string? ScopeAgencies)
        : this(UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil,
            LastLoginAt, CreatedBy, CreatedAt, ScopeStates, ScopeAgencies, null, null) { }

    /// <summary>Whether the sub-user has any scope of its own (states, agencies, sector or levels).</summary>
    public bool HasOwnScope => ScopeStates is not null || ScopeAgencies is not null || ScopeSector is not null || ScopeLevels is not null;

    /// <summary>A row read before migration 0087 (no scope columns; Dapper takes non-public constructors, JSON only the public one).</summary>
    internal SubUserRow(
        string UserId, string OwnerUserId, int OwnerRoleId, string UserName, string? Email, string? MobileNo, string Permissions,
        bool IsActive, string? PasswordHash, int FailedLogins, DateTime? LockedUntil, DateTime? LastLoginAt,
        string? CreatedBy, DateTime CreatedAt)
        : this(UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil,
            LastLoginAt, CreatedBy, CreatedAt, null, null, null, null) { }
}

/// <summary>Reads and writes dbo.V4SubUsers of the host's database. A missing table (0012 not run) reads as "no sub-users".</summary>
public sealed class SubUserStore(ISqlExecutor db, IMemoryCache cache, ILogger<SubUserStore> log)
{
    private const string BaseColumns =
        "UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, FailedLogins, LockedUntil, LastLoginAt, CreatedBy, CreatedAt";
    internal const string ScopeColumns = ", ScopeStates, ScopeAgencies";
    /// <summary>2026-12-10: the sector and levels (migration 0160).</summary>
    internal const string SectorLevelColumns = ", ScopeSector, ScopeLevels";

    /// <summary>
    /// The scope columns the database has: 2 = all (0160), 1 = states and agencies only (0087), 0 = none. Lowered once when a read
    /// finds a column missing (error 207); a missing column is never saved silently (<see cref="SaveScopeAsync"/>).
    /// </summary>
    private static volatile int _scopeLevel = 2;

    private static string Columns => _scopeLevel switch
    {
        >= 2 => BaseColumns + ScopeColumns + SectorLevelColumns,
        1 => BaseColumns + ScopeColumns,
        _ => BaseColumns,
    };

    /// <summary>Runs a read with the scope columns, and again with fewer when the database has not all of them yet (error 207).</summary>
    private async Task<T> ReadAsync<T>(Func<string, Task<T>> read)
    {
        while (true)
        {
            var level = _scopeLevel;
            try
            {
                return await read(Columns);
            }
            catch (SqlException ex) when (ex.Number == 207 && level > 0)
            {
                log.LogWarning(level == 2
                    ? "dbo.V4SubUsers has no ScopeSector / ScopeLevels (is migration 0160 applied?); sub-users have no sector or level limit"
                    : "dbo.V4SubUsers has no ScopeStates / ScopeAgencies (is migration 0087 applied?); sub-users have no state limit");
                _scopeLevel = level - 1;
            }
        }
    }
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    public async Task<SubUserRow?> FindAsync(string userId, CancellationToken ct)
    {
        try
        {
            var rows = await ReadAsync(cols => db.QuerySqlAsync<SubUserRow>($"SELECT {cols} FROM dbo.V4SubUsers WHERE UserId = @UserId;", new { UserId = userId }, ct));
            return rows.Count > 0 ? rows[0] : null;
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4SubUsers (is migration 0012 applied?)");
            return null;
        }
    }

    /// <summary>As <see cref="FindAsync"/>, cached for 30 seconds: the per-request check of a signed-in sub-user.</summary>
    public Task<SubUserRow?> FindCachedAsync(string userId, CancellationToken ct) =>
        cache.GetOrCreateAsync("subuser:" + userId.ToUpperInvariant(), e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheLifetime;
            return FindAsync(userId, ct);
        });

    public async Task<IReadOnlyList<SubUserRow>> ListAsync(string ownerUserId, CancellationToken ct) =>
        await ReadAsync(cols => db.QuerySqlAsync<SubUserRow>($"SELECT {cols} FROM dbo.V4SubUsers WHERE OwnerUserId = @OwnerUserId ORDER BY CreatedAt, UserId;",
            new { OwnerUserId = ownerUserId }, ct));

    /// <summary>Whether <paramref name="userId"/> is taken by a Users row or a sub-user.</summary>
    public async Task<bool> IdTakenAsync(string userId, CancellationToken ct)
    {
        var users = await db.QuerySqlAsync<string>("SELECT TOP (1) UserId FROM Users WHERE UserId = @UserId;", new { UserId = userId }, ct);
        return users.Count > 0 || await FindAsync(userId, ct) is not null;
    }

    /// <summary>2026-12-10: another sub-user (of any owner on this portal) with the e-mail address or mobile number.</summary>
    internal const string ContactTakenSql =
        "SELECT TOP (1) CASE WHEN Email = @Email THEN 'E' ELSE 'M' END FROM dbo.V4SubUsers " +
        "WHERE (@ExceptUserId IS NULL OR UserId <> @ExceptUserId) AND (Email = @Email OR (@MobileNo IS NOT NULL AND MobileNo = @MobileNo)) " +
        "ORDER BY CASE WHEN Email = @Email THEN 0 ELSE 1 END;";

    /// <summary>"E" when another sub-user has the e-mail address, "M" the mobile number, else null.</summary>
    public async Task<string?> ContactTakenAsync(string email, string? mobileNo, string? exceptUserId, CancellationToken ct) =>
        (await db.QuerySqlAsync<string>(ContactTakenSql, new { Email = email, MobileNo = mobileNo, ExceptUserId = exceptUserId }, ct)).FirstOrDefault();

    internal const string CreateSql =
        "INSERT INTO dbo.V4SubUsers (UserId, OwnerUserId, OwnerRoleId, UserName, Email, MobileNo, Permissions, IsActive, PasswordHash, CreatedBy) " +
        "VALUES (@UserId, @OwnerUserId, @OwnerRoleId, @UserName, @Email, @MobileNo, @Permissions, @IsActive, @PasswordHash, @CreatedBy);";

    /// <summary>2026-11-16: the sub-user's states and agencies (migration 0087).</summary>
    internal const string ScopeSql = "UPDATE dbo.V4SubUsers SET ScopeStates = @ScopeStates, ScopeAgencies = @ScopeAgencies WHERE UserId = @UserId;";

    /// <summary>2026-12-10: the sub-user's sector and levels (migration 0160).</summary>
    internal const string SectorLevelSql = "UPDATE dbo.V4SubUsers SET ScopeSector = @ScopeSector, ScopeLevels = @ScopeLevels WHERE UserId = @UserId;";

    public async Task CreateAsync(SubUserRow row, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(CreateSql,
            new { row.UserId, row.OwnerUserId, row.OwnerRoleId, row.UserName, row.Email, row.MobileNo, row.Permissions, row.IsActive, row.PasswordHash, row.CreatedBy }, ct);
        await SaveScopeAsync(row.UserId, row.ScopeStates, row.ScopeAgencies, row.ScopeSector, row.ScopeLevels, ct);
    }

    public async Task UpdateAsync(string userId, string userName, string? email, string? mobileNo, string permissions, bool isActive, string updatedBy, CancellationToken ct,
        string? scopeStates = null, string? scopeAgencies = null, string? scopeSector = null, string? scopeLevels = null)
    {
        await db.ExecuteSqlAsync(
            "UPDATE dbo.V4SubUsers SET UserName = @UserName, Email = @Email, MobileNo = @MobileNo, Permissions = @Permissions, IsActive = @IsActive, " +
            "UpdatedBy = @UpdatedBy, UpdatedAt = SYSUTCDATETIME() WHERE UserId = @UserId;",
            new { UserId = userId, UserName = userName, Email = email, MobileNo = mobileNo, Permissions = permissions, IsActive = isActive, UpdatedBy = updatedBy }, ct);
        await SaveScopeAsync(userId, scopeStates, scopeAgencies, scopeSector, scopeLevels, ct);
        Forget(userId);
    }

    /// <summary>A scope cannot be kept before migration 0087 / 0160: refused rather than silently dropped.</summary>
    private async Task SaveScopeAsync(string userId, string? states, string? agencies, string? sector, string? levels, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(ScopeSql, new { UserId = userId, ScopeStates = states, ScopeAgencies = agencies }, ct);
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            if (states is not null || agencies is not null) throw new InvalidOperationException("Migration 0087 is not applied: states and agencies cannot be saved.", ex);
        }
        try
        {
            await db.ExecuteSqlAsync(SectorLevelSql, new { UserId = userId, ScopeSector = sector, ScopeLevels = levels }, ct);
        }
        catch (SqlException ex) when (ex.Number == 207)
        {
            if (sector is not null || levels is not null) throw new InvalidOperationException("Migration 0160 is not applied: the sector and levels cannot be saved.", ex);
        }
    }

    /// <summary>2026-12-10 (migration 0157): when the sub-user's block ends (null = for life, or cleared on an unblock).</summary>
    internal const string BlockedUntilSql =
        "IF COL_LENGTH('dbo.V4SubUsers', 'BlockedUntil') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.V4SubUsers SET BlockedUntil = @Until WHERE UserId = @UserId;', N'@UserId varchar(50), @Until datetime', @UserId = @UserId, @Until = @Until;";

    internal const string BlockEndsSql =
        "SELECT UserId, BlockedUntil FROM dbo.V4SubUsers WHERE OwnerUserId = @OwnerUserId AND IsActive = 0 AND BlockedUntil IS NOT NULL;";

    public async Task SetBlockedUntilAsync(string userId, DateTime? until, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(BlockedUntilSql, new { UserId = userId, Until = until }, ct);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "The block end of sub-user {UserId} was not saved (is migration 0157 applied?)", userId);
        }
        Forget(userId);
    }

    /// <summary>The owner's blocked sub-users with an end (the others are blocked for life); empty before migration 0157.</summary>
    public async Task<Dictionary<string, DateTime>> BlockEndsAsync(string ownerUserId, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<Users.StaffBlockStore.UntilRow>(BlockEndsSql, new { OwnerUserId = ownerUserId }, ct))
                .Where(r => r.UserId is not null && r.BlockedUntil is not null)
                .GroupBy(r => r.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().BlockedUntil!.Value, StringComparer.OrdinalIgnoreCase);
        }
        catch (SqlException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>The block end of one sub-user (null = for life, not blocked, or before migration 0157).</summary>
    public async Task<DateTime?> BlockedUntilAsync(string userId, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<Users.StaffBlockStore.UntilRow>(
                "SELECT UserId, BlockedUntil FROM dbo.V4SubUsers WHERE UserId = @UserId AND IsActive = 0;", new { UserId = userId }, ct);
            return rows.FirstOrDefault()?.BlockedUntil;
        }
        catch (SqlException)
        {
            return null;
        }
    }

    public async Task SetPasswordAsync(string userId, string passwordHash, string updatedBy, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(
            "UPDATE dbo.V4SubUsers SET PasswordHash = @PasswordHash, FailedLogins = 0, LockedUntil = NULL, UpdatedBy = @UpdatedBy, UpdatedAt = SYSUTCDATETIME() WHERE UserId = @UserId;",
            new { UserId = userId, PasswordHash = passwordHash, UpdatedBy = updatedBy }, ct);
        Forget(userId);
    }

    public Task LoginSucceededAsync(string userId, CancellationToken ct) =>
        db.ExecuteSqlAsync("UPDATE dbo.V4SubUsers SET FailedLogins = 0, LockedUntil = NULL, LastLoginAt = SYSUTCDATETIME() WHERE UserId = @UserId;",
            new { UserId = userId }, ct);

    /// <summary>Counts a wrong password; the fifth in a row locks the sub-user for 15 minutes.</summary>
    public Task LoginFailedAsync(string userId, CancellationToken ct) =>
        db.ExecuteSqlAsync(
            "UPDATE dbo.V4SubUsers SET FailedLogins = CASE WHEN FailedLogins + 1 >= @Max THEN 0 ELSE FailedLogins + 1 END, " +
            "LockedUntil = CASE WHEN FailedLogins + 1 >= @Max THEN DATEADD(MINUTE, @LockMinutes, SYSUTCDATETIME()) ELSE LockedUntil END WHERE UserId = @UserId;",
            new { UserId = userId, Max = MaxFailedLogins, LockMinutes = (int)LockTime.TotalMinutes }, ct);

    private void Forget(string userId) => cache.Remove("subuser:" + userId.ToUpperInvariant());

    /// <summary>
    /// A sub-user's own session stamp (M12; sub-users have no Users row): derived from its password hash and permissions,
    /// so a new password (reset by the owner, changed by the sub-user or set through a link) or a change of its screens
    /// ends its sessions (<see cref="SubUserAccessFilter"/>). Its owner's Users.SessionStamp applies as well.
    /// </summary>
    public static string SessionStamp(SubUserRow row)
    {
        // 2026-11-16: its states and agencies too (a narrower scope must not wait for the session to end); 2026-12-10 its sector and
        // levels (added only when set, so the stamps of the sub-users saved before stay the same).
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            (row.PasswordHash ?? "") + "|" + row.Permissions + (row.ScopeStates is null && row.ScopeAgencies is null ? "" : "|" + row.ScopeStates + "|" + row.ScopeAgencies)
            + (row.ScopeSector is null && row.ScopeLevels is null ? "" : "|" + row.ScopeSector + "|" + row.ScopeLevels)));
        return Convert.ToHexString(hash, 0, 12);
    }
}
