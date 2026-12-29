using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Mobile;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-30 (old-versus-new rule 46): the MSME app registers a unit and fills the incentive schemes on this portal, not on the
/// Mobile API; emoji are refused here too, with nothing saved, and the same request without them goes through.
/// </summary>
public sealed partial class MsmeAppRegistrationTests
{
    [Theory]
    [InlineData("R Sharma 👩🏽‍🏭", "Director")]
    [InlineData("R Sharma", "Director 🇮🇳")]
    public async Task A_contact_person_with_emoji_is_refused_and_the_unit_registers_without_them(string name, string designation)
    {
        var app = _host.CreateClient();
        var otp = await CaptchaPlantAndOtpAsync(app, otpDigits: 6);
        Assert.Equal("1", (await Answer(await Post(app, "VerifyPledgeEmailOtp", new { email = Pledge, otp }))).Status);

        var refused = await Post(app, "FinalSubmit", WithContact(RegistrationBody(), name, designation, "9876543210"));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode); // the app shows the words of the answer
        Assert.Equal(("0", NoEmoji.Message), await Answer(refused));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_INSERT_UDYAM_DETAILS" || c.Name == RegistrationContactPerson.SaveSql);

        // The verified e-mail is still good, and ordinary text is kept as typed.
        Assert.Equal("1", (await Answer(await Post(app, "FinalSubmit", WithContact(RegistrationBody(), "Smt. Lakshmi D’Souza", "Director – Unit #2", "9876543210")))).Status);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == RegistrationContactPerson.SaveSql).Args;
        Assert.Equal("Smt. Lakshmi D’Souza", FakeSql.Arg(saved, "Name"));
        Assert.Equal("Director – Unit #2", FakeSql.Arg(saved, "Designation"));
    }
}

public sealed partial class MsmeIncentiveSchemesTests
{
    [Fact]
    public async Task The_apps_incentive_form_with_emoji_is_refused_and_nothing_is_written()
    {
        using var host = MobileHost();
        var token = await host.TokenAsync(Me);
        var before = _host.Sql.Calls.Count;
        var r = await host.SendAsync(HttpMethod.Post, "/Msme/AppIncentiveSchemes/ANY/Section", token,
            JsonContent.Create(new { section = "details", values = new Dictionary<string, string> { ["remarks"] = "New machine 🎉" } }));
        Assert.Equal(NoEmoji.Message, await AppRefusal(r));
        Assert.DoesNotContain(_host.Sql.Calls.Skip(before), c => c.Name.Contains("FinancialAssistance", StringComparison.OrdinalIgnoreCase));
    }
}
