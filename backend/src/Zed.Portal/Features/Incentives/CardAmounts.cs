using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.Msme;

namespace Zed.Portal.Features.Incentives;

/// <summary>
/// 2026-12-18 (Admin review: the Financial Assistance card kept "75% of Subsidy (Max. Rs. 50,000/-)", Technology Upgradation
/// "Support of upto Rs. 3,00,000/-" and the Joining Reward "Rs. 10,000/-" whatever the Admin set): the amount line (highlight)
/// of the built-in "My Incentives" cards is built from the Admin's settings: Financial Assistance from the grading of its
/// scheme (<see cref="SchemeTemplates.FaCode"/>), Technology Upgradation from the grading of the card's direct scheme, the
/// Joining Reward from Master → Payments. The card's title, details and show / hide stay the Admin's (Main Dashboard Cards).
/// </summary>
public static class CardAmounts
{
    /// <summary>"75% of the cost (max. Rs. 50,000/-)", or "Up to 80% of the cost (max. Rs. 3,00,000/-)" when the rows differ; null without rows.</summary>
    public static string? FromGrading(SchemeGrading? grading)
    {
        var rows = (grading?.Rows ?? []).Where(r => r.SharePercent > 0 || r.MaxAmount > 0).ToList();
        if (rows.Count == 0) return null;
        // 2026-12-29: every share a unit can get (an extra for one size or one special category is not everyone's share: "Up to").
        var sizes = grading!.Mode == SchemeRules.ByLevel ? SchemeRules.Sizes.Select(z => SchemeEligibility.AdditionalShare(grading, z)).ToList() : [0m];
        List<decimal> categories = [0m, .. grading.CategoryExtraOn ? (grading.CategoryAdditional ?? []).Select(c => c.AdditionalPercent) : []];
        var shares = rows.SelectMany(r => sizes.SelectMany(z => categories.Select(c => Math.Min(100, r.SharePercent + z + c)))).Distinct().ToList();
        var caps = rows.Select(r => r.MaxAmount).Distinct().ToList();
        var share = Pct(shares.Max());
        var cap = caps.Max() > 0 ? $" (max. {LevelTextValues.Rupees(caps.Max())})" : "";
        return (shares.Count == 1 && caps.Count == 1 ? $"{share}% of the cost" : $"Up to {share}% of the cost") + cap;
    }

    private static string Pct(decimal p) => p.ToString(p == Math.Floor(p) ? "0" : "0.##", CultureInfo.InvariantCulture);

    /// <summary>The cards with their amount lines from the Admin's settings (each left as stored when its setting cannot be read).</summary>
    public static async Task<MsmeDashboardController.IncentiveCardsResponse> ApplyAsync(MsmeDashboardController.IncentiveCardsResponse cards,
        ISqlExecutor db, IPortalSettings settings, ILogger log, CancellationToken ct)
    {
        if (cards.BuiltIn.Count == 0) return cards;
        var store = new SchemeStore(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<SchemeStore>.Instance);
        var schemes = await store.AllAsync(ct);
        var tuCode = SchemeStore.DirectCodeOf((await store.CardSettingsAsync(ct)).GetValueOrDefault("TECHNOLOGY_UPGRADATION"));
        string? Grading(string code) =>
            FromGrading(schemes.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))?.Grading);
        var fa = Grading(SchemeTemplates.FaCode);
        var tu = Grading(tuCode);
        var reward = (await LevelTextValues.BuildAsync(db, settings, log, null, ct)).Common.GetValueOrDefault("RewardAmount");
        var rewardText = reward is null || reward == LevelTextValues.RewardUnknown ? null : reward;
        return cards with
        {
            BuiltIn = cards.BuiltIn.Select(c => c.Card.ToUpperInvariant() switch
            {
                "FINANCIAL_ASSISTANCE" when fa is not null => c with { Highlight = fa },
                "TECHNOLOGY_UPGRADATION" when tu is not null => c with { Highlight = "Support " + char.ToLowerInvariant(tu[0]) + tu[1..] },
                MsmeDashboardController.JoiningRewardCard => c with { Highlight = rewardText },
                _ => c,
            }).ToList(),
        };
    }
}
