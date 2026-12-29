using System.Net;
using Zed.Portal.Features.Msme.Entry;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-30 (rule 48): the web's Final Submit pressed several times at the same moment submits once (the real procedures: FinalSubmitOnceDbTests of the app's server).</summary>
public sealed class MsmeEntryFinalSubmitOnceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Presses_at_the_same_moment_submit_once(int nc)
    {
        const string Me = MsmeSchemesTestSupport.Me;
        using var host = new TestHost();
        host.Settings[WebEntryGateAttribute.Setting] = "true";
        MsmeSchemesTestSupport.RegisterUsers(host);
        var submitted = false;
        host.Sql.Queries[MsmeEntry.StageSql("ZEDX")] = args => FakeSql.Arg(args, "ZedId") != Me ? [] :
            [new { Paid = true, CertificationStatus = nc > 0 ? 14 : submitted ? 2 : 1, NcCount = nc, CertificationId = 41, CurrentNcStatus = nc == 0 ? (int?)null : submitted ? 2 : 1, BasicInfoSaved = true }];
        host.Sql.Procs["SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1, ErrorMessage = "" }]);
        host.Sql.Procs["SP_ASSESSMENT_CHECK_NC_PHOTO_AVAILABILITY"] = _ => FakeSql.Sets([], [], []);
        host.Sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new { EnterpriseName = "Acme Castings", EmailId = "a@acme.test", NcCount = nc }]);
        host.Sql.Procs["SP_APP_MSME_FINAL_SUBMIT"] = _ =>
        {
            Thread.Sleep(200);   // the others arrive while the first is being saved
            submitted = true;
            return FakeSql.Sets();
        };
        var client = await MsmeSchemesTestSupport.MsmeAsync(host);

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => client.PostAsync("/api/msme/entry/ZEDX/final-submit", null))));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.BadRequest));
        Assert.Single(MsmeSchemesTestSupport.CallsTo(host, "SP_APP_MSME_FINAL_SUBMIT"));
        Assert.Equal(nc == 0 ? 1 : 0, MsmeSchemesTestSupport.CallsTo(host, "SP_V4_AUTO_ALLOT_AGENCY").Count());
        Assert.Single(host.Email.Sent);
    }
}
