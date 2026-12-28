using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Core.Payments;

/// <summary>
/// The Admin's rule of a portal's joining reward: on or off, and the days it is in force (each end optional, both days kept).
/// </summary>
public sealed record JoiningRewardRule(bool Enabled, DateOnly? From, DateOnly? To)
{
    /// <summary>No setting stored: on, without dates (as before the dates, 2026-12-29).</summary>
    public static readonly JoiningRewardRule Default = new(true, null, null);

    public bool AppliesOn(DateOnly day) => Enabled && (From is not { } from || day >= from) && (To is not { } to || day <= to);
}

/// <summary>What the rule and the unit's registration date say for one unit today.</summary>
/// <param name="RuleOn">The Admin's switch is on and today is inside its dates.</param>
/// <param name="InTime">Today is within 1 year of the unit's registration (<see cref="JoiningRewardSwitch.LastDay"/>).</param>
/// <param name="Used">The unit has used its reward (not: ended by the old nightly job).</param>
public sealed record JoiningRewardState(bool RuleOn, bool InTime, bool Used)
{
    /// <summary>The reward may be offered and taken (the fee procedures say separately whether it is used already).</summary>
    public bool Available => RuleOn && InTime;

    /// <summary>The "My Incentives" card: also for a unit that used its reward, whatever its registration date.</summary>
    public bool CardShown => RuleOn && (InTime || Used);

    /// <summary>Why a payment asking for the reward is refused; null when it may have it.</summary>
    public string? Refusal => !RuleOn ? JoiningRewardSwitch.OffMessage : !InTime ? JoiningRewardSwitch.TimeOverMessage : null;
}

/// <summary>
/// 2026-12-03 (the product owner: "in applicant portal during apply joining reward button is still visible. Please provide
/// the option to switch off the same. Check in mobile app also"): the joining reward on or off per portal (Admin → Master →
/// Payments, the portal switch). Kept in dbo.V4Settings of that portal's own database: "{EnabledKey}" = "0" when off, "1"
/// when switched on again; no row (the default) = on. Off: the payment pages and the ZED MSME app get no with-reward fee row
/// (RewardAvailable false, the app's WithCoupon list empty), a checkout or app order asking for the reward is refused, and
/// the "My Incentives" Joining Reward card is hidden. Payments already made keep their reward.
/// <para>
/// 2026-12-29 (the user, rule 1 of the old / new comparison: "joining reward will be decided by admin switch off and switch on …
/// in any condition, joining reward will only be applicable within 1 year from the date of registration … amend or edit with
/// effective dates"): the switch also has dates ("{FromKey}" / "{ToKey}", yyyy-MM-dd, no row = no limit), and every unit has a
/// fixed limit no setting extends: 1 year from its registration (main's dbo.Msme.CreatedDate), checked on every read here. The old
/// nightly job (SP_MSME_DEACTIVATE_JOINING_REWARD) did it before; it is not needed. The last day is the first anniversary, as there.
/// </para>
/// <para>
/// Which switch applies: ZED Certification (main's database) for the certification payment, Consultancy (ZED_CONSULTANT)
/// for the handholding milestones, Surveillance (ZED_SURVEILLANCE) for the surveillance fee. The MSME payments are served by
/// the main host, which reads the other two databases' rows directly (<see cref="OtherSql"/>), without the settings cache.
/// </para>
/// </summary>
public static class JoiningRewardSwitch
{
    public const string EnabledKey = "Payments.JoiningRewardEnabled";
    public const string FromKey = "Payments.JoiningRewardFrom";
    public const string ToKey = "Payments.JoiningRewardTo";

    public const string OffMessage = "The joining reward is not available right now. Please pay without it.";
    public const string TimeOverMessage =
        "The joining reward can be used only within 1 year from the date of registration, and that time is over for your unit. Please pay without it.";

    /// <summary>Today in India (registration dates are stored in Indian time).</summary>
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(330));

    /// <summary>A stored value: only "0" is off.</summary>
    public static bool IsOn(string? stored) => (stored ?? "").Trim() != "0";

    /// <summary>The stored values as a rule. A date that cannot be read (never saved by the page) counts as off, not as no limit.</summary>
    public static JoiningRewardRule Rule(string? enabled, string? from, string? to)
    {
        var readable = TryDate(from, out var f) & TryDate(to, out var t);
        return new JoiningRewardRule(IsOn(enabled) && readable, f, t);
    }

    /// <summary>yyyy-MM-dd, or blank for none.</summary>
    public static bool TryDate(string? text, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        date = d;
        return true;
    }

    /// <summary>The running host's own portal (its database's dbo.V4Settings, through the 30-second settings cache).</summary>
    public static async Task<JoiningRewardRule> RuleAsync(IPortalSettings settings, CancellationToken ct) =>
        Rule(await settings.GetAsync(EnabledKey, ct), await settings.GetAsync(FromKey, ct), await settings.GetAsync(ToKey, ct));

    /// <summary>The running host's own portal: switched on, and today inside the dates.</summary>
    public static async Task<bool> IsOnAsync(IPortalSettings settings, CancellationToken ct) => (await RuleAsync(settings, ct)).AppliesOn(Today);

    /// <summary>The legacy database of each portal, as the main host names it in a query (mapped to a prefixed set by the executor).</summary>
    public static string DatabaseOf(PortalSystem portal) => portal switch
    {
        PortalSystem.Consultancy => "ZED_CONSULTANT",
        PortalSystem.Surveillance => "ZED_SURVEILLANCE",
        _ => "ZEDCS_V2_LIVE",
    };

    /// <summary>Another portal's rows, read from the main host.</summary>
    public static string OtherSql(PortalSystem portal) =>
        $"SELECT SettingKey, SettingValue FROM {DatabaseOf(portal)}.dbo.V4Settings WHERE SettingKey IN ('{EnabledKey}', '{FromKey}', '{ToKey}');";

    /// <summary>
    /// The switch of <paramref name="portal"/> as the main host's MSME payments read it: main's through the settings store,
    /// the others' from their database. A database that cannot be read (no table yet) counts as on, as no row does.
    /// </summary>
    public static async Task<bool> IsOnForAsync(PortalSystem portal, ISqlExecutor db, IPortalSettings settings, ILogger log, CancellationToken ct)
    {
        if (portal == PortalSystem.Main) return await IsOnAsync(settings, ct);
        try
        {
            var rows = await db.QuerySqlAsync<PortalSettings.SettingRow>(OtherSql(portal), null, ct);
            string? Value(string key) => rows.FirstOrDefault(r => string.Equals(r.SettingKey, key, StringComparison.OrdinalIgnoreCase))?.SettingValue;
            return Rule(Value(EnabledKey), Value(FromKey), Value(ToKey)).AppliesOn(Today);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The joining reward switch of {Portal} could not be read; taken as on", portal);
            return true;
        }
    }

    // ----- the unit's own limit -----

    public sealed record UnitRow(DateTime? RegisteredOn, int? Used);

    /// <summary>
    /// The unit's registration date, the column the old nightly job used (kept when a unit is disabled and restored); the earliest
    /// one when the ZED ID has two rows. Used: IsCouponUsed without the job's IsCouponExpired mark.
    /// </summary>
    public const string UnitSql =
        "SELECT MIN(CreatedDate) AS RegisteredOn, MAX(CASE WHEN IsCouponUsed = 1 AND ISNULL(IsCouponExpired, 0) = 0 THEN 1 ELSE 0 END) AS Used " +
        "FROM ZEDCS_V2_LIVE.dbo.Msme WHERE ZedId = @ZedId;";

    /// <summary>The last day a unit registered at <paramref name="registeredOn"/> can use the reward: the first anniversary.</summary>
    public static DateOnly LastDay(DateTime registeredOn) => DateOnly.FromDateTime(registeredOn).AddYears(1);

    /// <summary>Within 1 year of registration; an unknown registration date is not.</summary>
    public static bool InTime(DateTime? registeredOn, DateOnly today) => registeredOn is { } on && today <= LastDay(on);

    /// <summary>The rule of <paramref name="portal"/> and the unit's own limit, today. Every offer and every payment asks this.</summary>
    public static async Task<JoiningRewardState> ForUnitAsync(PortalSystem portal, ISqlExecutor db, IPortalSettings settings, ILogger log,
        string zedId, CancellationToken ct)
    {
        var ruleOn = await IsOnForAsync(portal, db, settings, log, ct);
        var unit = (await db.QuerySqlAsync<UnitRow>(UnitSql, new { ZedId = zedId }, ct)).FirstOrDefault();
        return new JoiningRewardState(ruleOn, InTime(unit?.RegisteredOn, Today), unit?.Used == 1);
    }
}
