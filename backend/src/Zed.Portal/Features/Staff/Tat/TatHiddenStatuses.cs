using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Tat;

/// <summary>
/// 2026-12-25 (the user: "In admin, there is various TAT. Keep option to disable or enable any status that will not be the part of the TAT
/// dashboard ... implement the same thing in other modules"): the statuses the Admin switched off for the TAT dashboard, per module
/// (Administration → TAT, "On dashboard"). The days of the status stay as they are: the monitoring lists, the overdue mail and the ratings
/// read them as before; only the TAT dashboards leave the status out, for every login. Kept as one value in the portal's own V4Settings
/// (comma-separated codes); nothing stored = every status is on the dashboard.
/// </summary>
public static class TatHiddenStatuses
{
    public const string Setting = "Tat.DashboardOff";

    /// <summary>The incentive statuses are kept in the main database too, under their own key.</summary>
    public static string KeyOf(string module) => module == TatCatalog.IncentivesModule ? Setting + "." + TatCatalog.IncentivesModule : Setting;

    internal const string Sql = "SELECT SettingValue FROM dbo.V4Settings WHERE SettingKey = @Key;";

    /// <summary>A status that can be switched off: one with days of its own (a final status is not a stage).</summary>
    public static TatCatalog.Point? Find(string module, string? code) =>
        PointsOf(module).FirstOrDefault(p => p.IsStatus && !p.Final && string.Equals(p.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<TatCatalog.Point> PointsOf(string module) => module switch
    {
        TatCatalog.IncentivesModule => TatCatalog.Incentives,
        "Handholding" => TatCatalog.Handholding,
        "Surveillance" => TatCatalog.Surveillance,
        _ => TatCatalog.Assessment,
    };

    public static IReadOnlyList<string> Parse(string module, string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(c => Find(module, c)?.Code).Where(c => c is not null).Select(c => c!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The module's switched-off statuses, read from its database (none when not readable: every status shown).</summary>
    public static async Task<IReadOnlyList<string>> ReadAsync(ISqlExecutor db, string module, ILogger log, CancellationToken ct)
    {
        try
        {
            return Parse(module, (await db.QuerySqlAsync<string?>(Sql, new { Key = KeyOf(module) }, ct)).FirstOrDefault());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The statuses left out of the TAT dashboard ({Module}) not read; every status is shown", module);
            return [];
        }
    }

    /// <summary>Switches a status on or off; the switched-off statuses after it, or null for a status that cannot be switched.</summary>
    public static async Task<IReadOnlyList<string>?> SetAsync(ISqlExecutor db, IPortalSettings settings, string module, string? code, bool shown, string userId,
        ILogger log, CancellationToken ct)
    {
        if (Find(module, code) is not { } point) return null;
        var off = (await ReadAsync(db, module, log, ct)).Where(c => c != point.Code).ToList();
        if (!shown) off.Add(point.Code);
        await settings.SetAsync(KeyOf(module), off.Count == 0 ? null : string.Join(',', off), userId, ct);
        return off;
    }
}
