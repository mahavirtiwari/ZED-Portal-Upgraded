using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Core.Payments;

/// <summary>
/// 2026-12-03 (the product owner: "in applicant portal during apply joining reward button is still visible. Please provide
/// the option to switch off the same. Check in mobile app also"): the joining reward on or off per portal (Admin → Master →
/// Payments, the portal switch). Kept in dbo.V4Settings of that portal's own database: "{EnabledKey}" = "0" when off, "1"
/// when switched on again; no row (the default) = on. Off: the payment pages and the ZED MSME app get no with-reward fee row
/// (RewardAvailable false, the app's WithCoupon list empty), a checkout or app order asking for the reward is refused, and
/// the "My Incentives" Joining Reward card is hidden. Payments already made keep their reward.
/// <para>
/// Which switch applies: ZED Certification (main's database) for the certification payment, Consultancy (ZED_CONSULTANT)
/// for the handholding milestones, Surveillance (ZED_SURVEILLANCE) for the surveillance fee. The MSME payments are served by
/// the main host, which reads the other two databases' rows directly (<see cref="OtherSql"/>), without the settings cache.
/// </para>
/// </summary>
public static class JoiningRewardSwitch
{
    public const string EnabledKey = "Payments.JoiningRewardEnabled";

    public const string OffMessage = "The joining reward is not available right now. Please pay without it.";

    /// <summary>A stored value: only "0" is off.</summary>
    public static bool IsOn(string? stored) => (stored ?? "").Trim() != "0";

    /// <summary>The running host's own portal (its database's dbo.V4Settings, through the 30-second settings cache).</summary>
    public static async Task<bool> IsOnAsync(IPortalSettings settings, CancellationToken ct) => IsOn(await settings.GetAsync(EnabledKey, ct));

    /// <summary>The legacy database of each portal, as the main host names it in a query (mapped to a prefixed set by the executor).</summary>
    public static string DatabaseOf(PortalSystem portal) => portal switch
    {
        PortalSystem.Consultancy => "ZED_CONSULTANT",
        PortalSystem.Surveillance => "ZED_SURVEILLANCE",
        _ => "ZEDCS_V2_LIVE",
    };

    /// <summary>Another portal's row, read from the main host.</summary>
    public static string OtherSql(PortalSystem portal) =>
        $"SELECT SettingValue FROM {DatabaseOf(portal)}.dbo.V4Settings WHERE SettingKey = @SettingKey;";

    /// <summary>
    /// The switch of <paramref name="portal"/> as the main host's MSME payments read it: main's through the settings store,
    /// the others' from their database. A database that cannot be read (no table yet) counts as on, as no row does.
    /// </summary>
    public static async Task<bool> IsOnForAsync(PortalSystem portal, ISqlExecutor db, IPortalSettings settings, ILogger log, CancellationToken ct)
    {
        if (portal == PortalSystem.Main) return await IsOnAsync(settings, ct);
        try
        {
            var rows = await db.QuerySqlAsync<string>(OtherSql(portal), new { SettingKey = EnabledKey }, ct);
            return IsOn(rows.FirstOrDefault());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The joining reward switch of {Portal} could not be read; taken as on", portal);
            return true;
        }
    }
}
