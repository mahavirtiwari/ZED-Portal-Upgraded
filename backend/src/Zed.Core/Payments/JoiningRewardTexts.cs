using System.Text.RegularExpressions;
using Zed.Core.Content;

namespace Zed.Core.Payments;

/// <summary>
/// 2026-12-24 (Admin audit, the user: "fix it"): with the joining reward switched off (<see cref="JoiningRewardSwitch"/>) the front
/// page, the registration's success text and the payment disclaimer still offered it. The texts as served to the pages and the
/// apps then leave it out; the Admin's saved texts are not changed, and all come back when the reward is switched on again.
/// </summary>
public static partial class JoiningRewardTexts
{
    /// <summary>The front page's benefit (its title and line): the page drops a benefit whose title is not shown.</summary>
    private static readonly HashSet<string> Offers = new(StringComparer.OrdinalIgnoreCase) { "msme.login.hero.benefit2.title", "msme.login.hero.benefit2.text" };

    [GeneratedRegex(@"\s*<li(?:\s[^>]*)?>(?:(?!</li>).)*?\{\{\s*RewardAmount\s*\}\}(?:(?!</li>).)*?</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex RewardItem();

    /// <summary>A list left empty, with the heading line just before it ("Congratulations! You can now avail:").</summary>
    [GeneratedRegex(@"(?:<(?<t>p|strong|b)(?:\s[^>]*)?>(?:(?!</\k<t>>).)*?:\s*</\k<t>>\s*)?<(?<l>ul|ol)(?:\s[^>]*)?>\s*</\k<l>>\s*", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex EmptyList();

    public static ContentText Without(ContentText text)
    {
        if (Offers.Contains(text.Key)) return text with { Enabled = false };
        var html = RewardItem().Replace(text.Html, "");
        if (html.Length != text.Html.Length) html = EmptyList().Replace(html, "");
        // The second is the wording before 2026-12-29 (an Admin text saved from it).
        html = html.Replace("The Joining Reward incentive is available to any applicant which has taken the ZED Pledge, within 1 year from the date of registration. All other incentives", "All incentives", StringComparison.Ordinal)
            .Replace("The Joining Reward incentive is available to any applicant which has taken the ZED Pledge. All other incentives", "All incentives", StringComparison.Ordinal);
        return html.Length == text.Html.Length ? text : text with { Html = html };
    }
}
