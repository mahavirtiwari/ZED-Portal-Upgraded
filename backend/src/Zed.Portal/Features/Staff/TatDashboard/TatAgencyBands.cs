using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.TatDashboard;

/// <summary>
/// 2026-12-05 (TAT console views): the bands of the agency risk ranking, set by the Admin in Administration → TAT (card "Agency
/// rating bands"), kept in the main database's dbo.V4Settings (no new table):
/// <list type="bullet">
/// <item><see cref="LowVolumeKey"/>: fewer stage checks than this = "Low volume" (too few to judge); default <see cref="DefaultMinChecks"/>.</item>
/// <item><see cref="WithinKey"/>: a breach share below this percentage = "Within"; default <see cref="DefaultWithinBelow"/>.</item>
/// <item><see cref="BreachingKey"/>: a breach share of this percentage or more = "Breaching" (between the two: "Average");
/// default <see cref="DefaultBreachingFrom"/>. The TAT dashboard's "Areas of concern" flags the agencies in this band.</item>
/// </list>
/// Public so that the Ratings module can read the same bands (<see cref="ReadAsync"/>, <see cref="Bands.Of"/>).
/// </summary>
public static class TatAgencyBands
{
    public const string LowVolumeKey = "Tat.AgencyBands.MinChecks";
    public const string WithinKey = "Tat.AgencyBands.WithinBelow";
    public const string BreachingKey = "Tat.AgencyBands.BreachingFrom";

    public const int DefaultMinChecks = 10;
    public const int DefaultWithinBelow = 20;
    public const int DefaultBreachingFrom = 50;
    public const int MaxMinChecks = 1000;

    public const string Within = "within";
    public const string Average = "average";
    public const string Breaching = "breaching";
    public const string LowVolume = "low-volume";

    /// <summary>The bands in the ranking's order (worst first, too few to judge last).</summary>
    public static readonly IReadOnlyList<string> All = [Breaching, Average, Within, LowVolume];

    /// <param name="MinChecks">Fewer checks than this: <see cref="LowVolume"/>.</param>
    /// <param name="WithinBelow">Breach share (%) below this: <see cref="Within"/>.</param>
    /// <param name="BreachingFrom">Breach share (%) from this: <see cref="Breaching"/>.</param>
    public sealed record Bands(int MinChecks, int WithinBelow, int BreachingFrom)
    {
        public static readonly Bands Default = new(DefaultMinChecks, DefaultWithinBelow, DefaultBreachingFrom);

        /// <summary>The band of an agency with <paramref name="checks"/> stage checks, <paramref name="breaching"/> of them past the TAT.</summary>
        public string Of(int checks, int breaching)
        {
            if (checks <= 0 || checks < MinChecks) return LowVolume;
            var share = 100.0 * breaching / checks;
            return share >= BreachingFrom ? Breaching : share < WithinBelow ? Within : Average;
        }
    }

    /// <summary>Null when the limits can be saved; otherwise why not.</summary>
    public static string? Problem(int? minChecks, int? withinBelow, int? breachingFrom)
    {
        if (minChecks is not (>= 1 and <= MaxMinChecks)) return $"The low-volume limit must be 1 to {MaxMinChecks} stage checks.";
        if (withinBelow is not (>= 1 and <= 99)) return "The \"Within\" limit must be a percentage from 1 to 99.";
        if (breachingFrom is not (>= 2 and <= 100)) return "The \"Breaching\" limit must be a percentage from 2 to 100.";
        if (breachingFrom <= withinBelow) return "The \"Breaching\" limit must be higher than the \"Within\" limit.";
        return null;
    }

    /// <summary>The Admin's bands (the defaults for a limit never saved or not readable). Never fails.</summary>
    public static Task<Bands> ReadAsync(IPortalSettings settings, CancellationToken ct) => ReadAsync(key => settings.GetAsync(key, ct));

    /// <summary>
    /// 2026-12-18 (settings review): the bands the Admin saved on the main portal (Administration → TAT), on every portal: the
    /// Consultancy and Surveillance TAT dashboards used the defaults (they read their own database, where nothing is saved).
    /// </summary>
    public static Task<Bands> ReadAsync(Zed.Core.Maintenance.IMainSettings main, CancellationToken ct) => ReadAsync(key => main.GetAsync(key, ct));

    private static async Task<Bands> ReadAsync(Func<string, Task<string?>> get)
    {
        async Task<int?> Read(string key)
        {
            try
            {
                return int.TryParse(await get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }
        var min = await Read(LowVolumeKey) ?? DefaultMinChecks;
        var within = await Read(WithinKey) ?? DefaultWithinBelow;
        var breaching = await Read(BreachingKey) ?? DefaultBreachingFrom;
        return Problem(min, within, breaching) is null ? new Bands(min, within, breaching) : Bands.Default;
    }

    public static async Task SaveAsync(IPortalSettings settings, Bands bands, string userId, CancellationToken ct)
    {
        await settings.SetAsync(LowVolumeKey, bands.MinChecks.ToString(CultureInfo.InvariantCulture), userId, ct);
        await settings.SetAsync(WithinKey, bands.WithinBelow.ToString(CultureInfo.InvariantCulture), userId, ct);
        await settings.SetAsync(BreachingKey, bands.BreachingFrom.ToString(CultureInfo.InvariantCulture), userId, ct);
    }
}
