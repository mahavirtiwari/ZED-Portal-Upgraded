using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Security;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-19 (security review I-04): Google's answer is checked for the host name and the v3 action when set.</summary>
public sealed class RecaptchaVerifierTests
{
    private static RecaptchaVerifier Verifier(string answer, string hosts = "", string action = "")
    {
        var fake = new FakeHttp { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") } };
        return new RecaptchaVerifier(new HttpClient(new FakeHttp.Handler(fake)),
            Options.Create(new RecaptchaOptions { SecretKey = "secret", AllowedHostnames = hosts, ExpectedAction = action }),
            NullLogger<RecaptchaVerifier>.Instance);
    }

    [Theory]
    // Not set (default): as before, any host and action.
    [InlineData("""{"success":true,"hostname":"elsewhere.example"}""", "", "", true)]
    [InlineData("""{"success":false,"hostname":"zedv3.qci.org.in"}""", "", "", false)]
    [InlineData("""{"success":true,"hostname":"ZEDV3.qci.org.in"}""", "zedv3.qci.org.in, other.example", "", true)]
    [InlineData("""{"success":true,"hostname":"elsewhere.example"}""", "zedv3.qci.org.in", "", false)]
    [InlineData("""{"success":true}""", "zedv3.qci.org.in", "", false)]
    // A v2 token has no action: not affected; a v3 token of another action is refused.
    [InlineData("""{"success":true,"hostname":"zedv3.qci.org.in"}""", "", "login", true)]
    [InlineData("""{"success":true,"hostname":"zedv3.qci.org.in","action":"login"}""", "", "login", true)]
    [InlineData("""{"success":true,"hostname":"zedv3.qci.org.in","action":"signup"}""", "", "login", false)]
    public async Task Host_name_and_action_are_checked_only_when_set(string answer, string hosts, string action, bool passes) =>
        Assert.Equal(passes, await Verifier(answer, hosts, action).VerifyAsync("token", "10.0.0.1"));

    /// <summary>2027-01-02 (rule 102): a firewall's or an error page instead of Google's answer refuses the token, without a server error.</summary>
    [Theory]
    [InlineData("<html>Service unavailable</html>")]
    [InlineData("")]
    public async Task An_answer_that_is_not_Googles_refuses_the_token(string answer) =>
        Assert.False(await Verifier(answer).VerifyAsync("token", "10.0.0.1"));
}
