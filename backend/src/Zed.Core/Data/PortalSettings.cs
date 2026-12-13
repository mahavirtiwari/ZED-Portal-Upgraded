using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Zed.Core.Data;

/// <summary>
/// Settings the Admin changes on the portal (Captcha Settings, Email Settings): dbo.V4Settings in the system's own
/// database (migration 0011), one row per key. Read through a 30-second cache; a missing table or row reads as null,
/// so the caller falls back to its configuration.
/// </summary>
public interface IPortalSettings
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);

    /// <summary>Saves the value; null or blank removes the row (back to the configuration).</summary>
    Task SetAsync(string key, string? value, string userId, CancellationToken ct = default);

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): saves the value through <paramref name="via"/> (the executor of a transaction,
    /// <see cref="ISqlExecutor.InTransactionAsync{T}"/>), so it is saved or undone with the rest of the work.
    /// </summary>
    Task SetAsync(ISqlExecutor via, string key, string? value, string userId, CancellationToken ct = default) => SetAsync(key, value, userId, ct);
}

public sealed class PortalSettings(ISqlExecutor db, ILogger<PortalSettings> log) : IPortalSettings
{
    /// <summary>
    /// 2026-12-13 (Admin audit): "String or binary data would be truncated" (8152; 2628 with the newer message). Main's
    /// SettingValue is nvarchar(2000) (0051; ZED_CONSULTANT and ZED_SURVEILLANCE are nvarchar(max), 0158), so a long list
    /// the Admin saves there fails with this, not with a missing table: the page should say the list is too long.
    /// </summary>
    public static bool TooLong(SqlException ex) => ex.Errors is { Count: > 0 } && ex.Number is 8152 or 2628;

    internal const string SelectSql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings;";
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private sealed record Cached(IReadOnlyDictionary<string, string> Values, DateTime Until);
    private volatile Cached? cached;

    public sealed record SettingRow(string SettingKey, string SettingValue);

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        if (cached is not { } c || c.Until <= DateTime.UtcNow)
        {
            c = new Cached(await ReadAsync(db, log, ct), DateTime.UtcNow + Lifetime);
            cached = c;
        }
        return c.Values.GetValueOrDefault(key);
    }

    public Task SetAsync(string key, string? value, string userId, CancellationToken ct = default) => SetAsync(db, key, value, userId, ct);

    public async Task SetAsync(ISqlExecutor via, string key, string? value, string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(value))
            await via.ExecuteSqlAsync("DELETE FROM dbo.V4Settings WHERE SettingKey = @SettingKey;", new { SettingKey = key }, ct);
        else
            await via.ExecuteSqlAsync(
                "MERGE dbo.V4Settings AS t USING (SELECT @SettingKey AS SettingKey) AS s ON t.SettingKey = s.SettingKey " +
                "WHEN MATCHED THEN UPDATE SET SettingValue = @SettingValue, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() " +
                "WHEN NOT MATCHED THEN INSERT (SettingKey, SettingValue, UpdatedBy) VALUES (@SettingKey, @SettingValue, @UpdatedBy);",
                new { SettingKey = key, SettingValue = value.Trim(), UpdatedBy = userId.Length <= 50 ? userId : userId[..50] }, ct);
        cached = null;
    }

    /// <summary>All rows of <paramref name="database"/> (also used by Zed.Jobs for each database it serves).</summary>
    public static async Task<IReadOnlyDictionary<string, string>> ReadAsync(ISqlExecutor database, ILogger log, CancellationToken ct)
    {
        try
        {
            var rows = await database.QuerySqlAsync<SettingRow>(SelectSql, null, ct);
            return rows.ToDictionary(r => r.SettingKey, r => r.SettingValue, StringComparer.OrdinalIgnoreCase);
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4Settings (is migration 0011 applied?); using the configuration.");
            return new Dictionary<string, string>();
        }
    }
}
