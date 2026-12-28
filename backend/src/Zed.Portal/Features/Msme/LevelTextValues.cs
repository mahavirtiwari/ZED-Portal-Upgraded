using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Payments;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-18 (Admin review: the built-in texts said "5 / 14 / 20 parameters", "Rs. 10,000 / 40,000 / 90,000", "Bronze
/// level applicants will receive certification after this step" and a Rs. 10,000 joining reward, whatever the Admin set):
/// the values those texts now carry as {{placeholders}}, built from the Admin's settings. The web dashboard
/// (api/msme/dashboard/text-values), the ZED MSME app (Msme/AppTextValues) and the pages before sign-in
/// (api/public/text-values, without the unit's own values) fill them in; an Admin text (Admin → Texts) is filled the same way.
/// <list type="bullet">
/// <item><c>Parameters</c> (per level): the parameters a new application of the level is asked (Questionnaire: not disabled, and of
/// the unit's NIC sector or of every sector), as SP_V4_CERTIFICATION_PAID leaves them in the unit's copy.</item>
/// <item><c>Fee</c> (per level): the unit's fee before subsidy, with GST (Master → Payments, as the payment page reads it:
/// SP_MSME_GET_PAYMENT_DETAILS "Total"), "Rs. 50,000/-", or "Nil".</item>
/// <item><c>DesktopCertified</c>: "Bronze level applicants will receive certification after this step." for the levels whose flow
/// is Desktop only (Certification Levels), else empty. <c>VisitNote</c>: which levels have a remote or onsite assessment.</item>
/// <item><c>RewardAmount</c>: the joining reward: what the unit got when it used it, else the largest reward set for the enabled
/// levels (Master → Payments, Coupon); "Rs. 5,000/-", "Nil" when every row's reward is 0 (production since 2026-12), or
/// <see cref="RewardUnknown"/> when no row is set or the reward is off, <see cref="RewardTimeOver"/> when the unit's 1 year is over.</item>
/// </list>
/// </summary>
public static class LevelTextValues
{
    /// <summary>An amount that cannot be told here (no fee row, no reward set, the reward switched off).</summary>
    public const string RewardUnknown = "as shown at payment";
    /// <summary>2026-12-29: the reward for a unit that did not use it within 1 year of its registration.</summary>
    public const string RewardTimeOver = "not applicable now, as 1 year from your registration is over";
    public const string Nil = "Nil";

    /// <summary>The values: <paramref name="Common"/> for every text, <paramref name="Levels"/> per level code.</summary>
    public sealed record Values(IReadOnlyDictionary<string, string> Common, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Levels);

    public sealed record CountRow(string? SectionType, int Parameters);

    /// <summary>Active parameters per level for a NIC sector (null: the ones of every sector only).</summary>
    internal const string ParametersSql = """
        SELECT LTRIM(RTRIM(SectionType)) AS SectionType, COUNT(DISTINCT LTRIM(RTRIM(SectionCode))) AS Parameters
        FROM dbo.Sections
        WHERE SectionType IS NOT NULL AND NULLIF(LTRIM(RTRIM(SectionCode)), '') IS NOT NULL AND ISNULL(IsDisabled, 0) = 0
          AND (NULLIF(LTRIM(RTRIM(NicSectors)), '') IS NULL
               OR (@Nic IS NOT NULL AND CHARINDEX(',' + @Nic + ',', ',' + REPLACE(NicSectors, ' ', '') + ',') > 0))
        GROUP BY LTRIM(RTRIM(SectionType));
        """;

    public sealed record UnitRow(string? Nic, string? EnterpriseType);

    internal const string UnitSql =
        "SELECT TOP 1 LEFT(LTRIM(TwoDigitActivity), 2) AS Nic, EnterpriseTypee AS EnterpriseType FROM dbo.Msme WHERE ZedId = @ZedId;";

    public sealed record AmountRow(decimal? Amount);

    /// <summary>The reward the unit got (the payment it used the reward on).</summary>
    internal const string UsedRewardSql =
        "SELECT TOP 1 Coupon AS Amount FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND UseCoupon = 'Yes' ORDER BY CreatedDate DESC;";

    /// <summary>The largest reward in force for the enabled levels (of the unit's enterprise type, when known).</summary>
    internal const string RewardSql = """
        SELECT MAX(f.Coupon) AS Amount
        FROM dbo.AssessmentFee f
        JOIN dbo.SectionTypes s ON s.SectionType = f.Certification AND s.IsCertificationLevel = 1 AND ISNULL(s.IsEnabled, 0) = 1
        WHERE f.Coupon IS NOT NULL AND ISNULL(f.IsActive, 1) = 1
          AND f.EnterpriseTypee NOT IN ('REJECTED', 'RECERTIFICATION')
          AND (@EnterpriseType IS NULL OR f.EnterpriseTypee = @EnterpriseType)
          AND CAST(GETDATE() AS date) BETWEEN ISNULL(f.EffectiveFrom, '19000101') AND ISNULL(f.EffectiveTo, '99991231');
        """;

    /// <summary>"Rs. 50,000/-" (Indian grouping, paise only when there are any); <see cref="Nil"/> for 0.</summary>
    public static string Rupees(decimal amount)
    {
        if (amount <= 0) return Nil;
        var rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var text = rounded == Math.Floor(rounded)
            ? rounded.ToString("#,##,##0", CultureInfo.GetCultureInfo("en-IN"))
            : rounded.ToString("#,##,##0.00", CultureInfo.GetCultureInfo("en-IN"));
        return $"Rs. {text}/-";
    }

    /// <summary>"Bronze", "Bronze and Silver", "Bronze, Silver and Gold".</summary>
    public static string NameList(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    /// <summary>The flow sentences of the certification steps (from the enabled levels' flows).</summary>
    public static IReadOnlyDictionary<string, string> FlowValues(IReadOnlyList<(string Name, string Flow)> levels)
    {
        var desktopOnly = levels.Where(l => l.Flow == LevelFlows.Desktop).Select(l => l.Name).ToList();
        var visit = levels.Where(l => l.Flow != LevelFlows.Desktop).Select(l => l.Name).ToList();
        return new Dictionary<string, string>
        {
            ["DesktopCertified"] = desktopOnly.Count == 0 ? ""
                : $"{NameList(desktopOnly)} level applicants will receive certification after this step.",
            ["VisitNote"] = visit.Count == 0 ? "Not applicable to any level at present."
                : visit.Count == levels.Count && levels.Count > 1 ? "Applicable for every certification level."
                : $"Applicable for {NameList(visit)} Certification.",
        };
    }

    /// <summary>The values; with <paramref name="zedId"/> the unit's own (fee, its sector's parameters, the reward it got).</summary>
    public static async Task<Values> BuildAsync(ISqlExecutor db, IPortalSettings settings, ILogger log, string? zedId, CancellationToken ct)
    {
        var levels = (await CertificationLevels.AllAsync(db, log, ct)).Where(l => l.IsEnabled).ToList();
        var flows = await LevelFlows.StoredAsync(db, log, ct);
        var common = new Dictionary<string, string>(FlowValues(
            levels.Select(l => (l.Name, LevelFlows.FlowOf(flows.GetValueOrDefault(l.Code)?.AssessmentFlow, l.AssessmentMode))).ToList()));

        UnitRow? unit = null;
        if (zedId is not null)
            unit = await TryAsync(log, "unit", () => db.QuerySqlAsync<UnitRow>(UnitSql, new { ZedId = zedId }, ct), r => r.FirstOrDefault());
        var nic = unit?.Nic?.Trim() is { Length: 2 } n ? n : null;

        common["RewardAmount"] = await RewardAsync(db, settings, log, zedId, unit?.EnterpriseType, ct);

        var counts = await TryAsync(log, "parameters", () => db.QuerySqlAsync<CountRow>(ParametersSql, new { Nic = nic }, ct),
            r => r.Where(c => c.SectionType is not null).ToDictionary(c => c.SectionType!, c => c.Parameters, StringComparer.OrdinalIgnoreCase))
            ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var perLevel = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var level in levels)
        {
            var values = new Dictionary<string, string> { ["Level"] = level.Name };
            if (counts.TryGetValue(level.Code, out var c)) values["Parameters"] = c.ToString(CultureInfo.InvariantCulture);
            if (zedId is not null) values["Fee"] = await FeeAsync(db, log, zedId, level.Code, ct) is { } fee ? Rupees(fee) : RewardUnknown;
            perLevel[level.Code] = values;
        }
        return new Values(common, perLevel);
    }

    /// <summary>The level's fee before subsidy, with GST, for the unit (the first option of the payment page); null when none.</summary>
    private static async Task<decimal?> FeeAsync(ISqlExecutor db, ILogger log, string zedId, string level, CancellationToken ct)
    {
        try
        {
            var sets = await db.QueryProcMultipleAsync("SP_MSME_GET_PAYMENT_DETAILS", new { ZedId = zedId, Certification = level }, ct);
            return sets.Count > 1 && sets[1].FirstOrDefault() is { } row ? new FeeOption(row).Amount("Total") : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Fee of {Level} for {ZedId} not readable for the texts", level, zedId);
            return null;
        }
    }

    private static async Task<string> RewardAsync(ISqlExecutor db, IPortalSettings settings, ILogger log, string? zedId, string? enterpriseType,
        CancellationToken ct)
    {
        if (zedId is not null && await TryAsync(log, "used reward", () => db.QuerySqlAsync<AmountRow>(UsedRewardSql, new { ZedId = zedId }, ct),
                r => r.FirstOrDefault()?.Amount) is > 0 and var used)
            return Rupees(used);
        if (!await Zed.Core.Payments.JoiningRewardSwitch.IsOnAsync(settings, ct)) return RewardUnknown;
        if (zedId is not null && await TryAsync(log, "registration date", () => db.QuerySqlAsync<Zed.Core.Payments.JoiningRewardSwitch.UnitRow>(
                Zed.Core.Payments.JoiningRewardSwitch.UnitSql, new { ZedId = zedId }, ct), r => r.FirstOrDefault()) is { } registered
            && !Zed.Core.Payments.JoiningRewardSwitch.InTime(registered.RegisteredOn, Zed.Core.Payments.JoiningRewardSwitch.Today))
            return RewardTimeOver;
        var type = string.IsNullOrWhiteSpace(enterpriseType) ? null : enterpriseType.Trim();
        var max = await TryAsync(log, "reward", () => db.QuerySqlAsync<AmountRow>(RewardSql, new { EnterpriseType = type }, ct), r => r.FirstOrDefault()?.Amount);
        return max is { } amount ? Rupees(amount) : RewardUnknown;
    }

    /// <summary>
    /// 2026-12-24 (full application run): the joining reward the registration mail may promise: the amount of the unit's size as the
    /// Admin set it (Master -> Payments), or null when the Admin switched the reward off, no fee offers one or it cannot be read,
    /// and the mail then says nothing of it. The mail had a fixed "Rs. 10,000/-" whatever the Admin's setting.
    /// </summary>
    public static async Task<string?> RegistrationRewardAsync(ISqlExecutor db, IPortalSettings settings, ILogger log, string zedId, CancellationToken ct)
    {
        try
        {
            if (!await Zed.Core.Payments.JoiningRewardSwitch.IsOnAsync(settings, ct)) return null;
            var unit = (await db.QuerySqlAsync<UnitRow>(UnitSql, new { ZedId = zedId }, ct)).FirstOrDefault();
            var type = string.IsNullOrWhiteSpace(unit?.EnterpriseType) ? null : unit.EnterpriseType.Trim();
            var amount = (await db.QuerySqlAsync<AmountRow>(RewardSql, new { EnterpriseType = type }, ct)).FirstOrDefault()?.Amount;
            return amount is > 0 and var a ? Rupees(a) : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Joining reward for the registration mail of {ZedId} not readable; left out", zedId);
            return null;
        }
    }

    /// <summary>The amount the unit got as joining reward, or null (dashboard pop-up: the procedure says a fixed 10000).</summary>
    public static async Task<decimal?> UsedRewardAsync(ISqlExecutor db, ILogger log, string zedId, CancellationToken ct) =>
        await TryAsync(log, "used reward", () => db.QuerySqlAsync<AmountRow>(UsedRewardSql, new { ZedId = zedId }, ct), r => r.FirstOrDefault()?.Amount);

    private static async Task<TOut?> TryAsync<TRow, TOut>(ILogger log, string what, Func<Task<IReadOnlyList<TRow>>> read, Func<IReadOnlyList<TRow>, TOut?> pick)
    {
        try
        {
            return pick(await read());
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Text values: {What} not readable", what);
            return default;
        }
    }
}
