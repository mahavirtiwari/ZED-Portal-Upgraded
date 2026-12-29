using System.Net;
using System.Net.Http.Json;
using Zed.Core.Content;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Main.Api.Tests.Staff;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-30 (rule 46; the user: "In all the text boxes, emojis should be refused"): the web pages' own requests, one check for every
/// page (<see cref="NoEmojiFilter"/>).
/// </summary>
public sealed class WebNoEmojiTests : IDisposable
{
    private readonly TestHost _host = new();
    public WebNoEmojiTests() => UsersMastersLogin.Setup(_host);
    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("Asha 👩🏽‍🏭", "When is my assessment?")]
    [InlineData("Asha", "Thank you 🙏")]
    [InlineData("Asha", "Done ✅")]
    public async Task The_contact_page_refuses_emoji_and_saves_nothing(string name, string query)
    {
        var client = await _host.CreateBrowserAsync();
        var r = await client.PostAsJsonAsync("/api/contact", new { name, mobile = "9999999999", email = "asha@example.test", query });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(NoEmoji.Message, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_QUERY");
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task Ordinary_text_is_saved_as_typed()
    {
        const string query = "Heat – 40° ± 2, “OK” • 5 m² © #1 *";
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/contact", new { name = "Smt. D’Souza", mobile = "9999999999", email = "asha@example.test", query })).EnsureSuccessStatusCode();
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_INSERT_QUERY" && Equals(FakeSql.Arg(c.Args, "Name"), "Smt. D’Souza"));
    }

    [Fact]
    public async Task The_Admins_page_wording_and_mail_templates_refuse_them_too()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        foreach (var (url, body) in new (string, object)[]
                 {
                     ("/api/staff/settings/page-texts/staff.agencies.title", new { enabled = true, text = "Agencies 🏢" }),
                     ("/api/staff/settings/email-templates/ContactQueryEmail", new { enabled = true, subject = "New query 📩" }),
                 })
        {
            var r = await admin.PutAsJsonAsync(url, body);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal(NoEmoji.Message, await r.ProblemTitle());
        }
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_password_saved_with_one_earlier_still_reaches_the_sign_in_but_a_new_one_is_refused()
    {
        var client = await _host.CreateBrowserAsync();
        var r = await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = "ADMIN1", password = "Wrong#1😀" });
        Assert.NotEqual(NoEmoji.Message, await r.ProblemTitle());
        Assert.Equal(NoEmoji.Message, PasswordPolicy.Validate("Right#Pass1😀"));
        Assert.Null(PasswordPolicy.Validate("Right#Pass1"));
    }

    /// <summary>The Admin can open and save every standard wording as it is (a sign belongs beside the text, in the page).</summary>
    [Fact]
    public void No_standard_page_wording_holds_emoji() =>
        Assert.Empty(PageTextCatalogue.Texts.Where(t => NoEmoji.HasEmoji(t.Standard)).Select(t => t.Key));
}
