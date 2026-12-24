using Zed.Core.Content;
using Zed.Core.Payments;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-24 (Admin audit, the user: "fix it"): with the joining reward off, no text of the portal or the apps offers it.</summary>
public sealed class JoiningRewardTextsTests
{
    private static ContentText T(string html, string key = "x") => new(key, true, html);

    [Fact]
    public void The_front_page_benefit_is_not_shown()
    {
        Assert.False(JoiningRewardTexts.Without(T("Joining reward", "msme.login.hero.benefit2.title")).Enabled);
        Assert.True(JoiningRewardTexts.Without(T("Subsidy", "msme.login.hero.benefit1.title")).Enabled);
    }

    [Fact]
    public void The_reward_line_goes_and_an_empty_list_goes_with_its_heading()
    {
        Assert.Equal("<p>You can avail:</p><ul><li>Subsidy</li></ul>",
            JoiningRewardTexts.Without(T("<p>You can avail:</p><ul><li>Reward of Rs. {{RewardAmount}}</li><li>Subsidy</li></ul>")).Html);
        Assert.Equal("<p>Thank you.</p>", JoiningRewardTexts.Without(T("<p>Thank you.</p><p>You can avail:</p><ul><li>Rs. {{ RewardAmount }}</li></ul>")).Html);
        var other = T("<p>Fees: {{Amount}}</p>");
        Assert.Same(other, JoiningRewardTexts.Without(other));
    }

    [Fact]
    public void No_standard_text_offers_the_reward_once_switched_off()
    {
        foreach (var b in ContentCatalogue.Blocks)
        {
            var text = JoiningRewardTexts.Without(new ContentText(b.Key, true, b.DefaultHtml));
            if (text.Enabled) Assert.DoesNotContain("RewardAmount", text.Html);
        }
    }
}
