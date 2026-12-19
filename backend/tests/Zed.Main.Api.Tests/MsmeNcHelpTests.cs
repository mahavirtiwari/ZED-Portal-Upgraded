using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Zed.Portal.Features.Msme;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-04: the help on the applicant's open NC (MsmeNcHelp): the web's NC section (api/msme/assessment/{level}/nc-help) and
/// the ZED MSME app (Msme/AppNcHelp, Msme/AppNcSample). Only what the Admin entered, only checkpoints answered No / Partial,
/// and a suggested template is served only when it belongs to the signed-in unit's own open NC.
/// </summary>
public sealed class MsmeNcHelpTests : IDisposable
{
    private const string Me = "ZEDMSME000001";
    private const string Other = "ZEDMSME000002";
    private const string PolicySample = "sample_aaaa1111.pdf";
    private const string RegisterSample = "sample_bbbb2222.docx";
    private const string YesSample = "sample_cccc3333.pdf";

    private readonly TestHost _host = new();

    public MsmeNcHelpTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args => FakeSql.Arg(args, "UserId") switch
        {
            Me or Other => FakeSql.Sets([new { UserId = FakeSql.Arg(args, "UserId"), UserName = "Acme", RoleId = 5, Email = "a@acme.test" }], [new { ERRORMSG = "SUCCESS" }]),
            _ => FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]),
        };
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 0 }]);

        foreach (var db in new[] { "dbo", MsmeAssessmentReportController.SurveillanceMaster })
        {
            // Only Me has an open NC (round 2), on requirement 1.1 of Silver; Other has none.
            _host.Sql.Queries[MsmeNcHelp.RequirementsSql(db)] = args => FakeSql.Arg(args, "ZedId") == Me && FakeSql.Arg(args, "Certification") == "Silver"
                ? [new { RequirementRowId = 501L, SectionCode = "1", RequirementCode = "1", RequirementName = "Leadership policy", NcCount = 2,
                    Purpose = "Shows the unit's commitment to quality.", VideoUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=10" }]
                : [];
            _host.Sql.Queries[MsmeNcHelp.CheckpointsSql(db)] = args => FakeSql.Arg(args, "ZedId") == Me
                ? [
                    new { RequirementRowId = 501L, Id = 9001L, OptionCode = "1", OptionName = "A written quality policy", DaAnswer = "Yes", SaAnswer = "No",
                        SaActions = "Write the policy\nDisplay it at the gate", SaRemarks = "No policy on display.", ActionsNeeded = "Write the policy\nDisplay it at the gate\nTrain the staff", MasterOptionCode = "1" },
                    new { RequirementRowId = 501L, Id = 9002L, OptionCode = "2", OptionName = "Roles are assigned", DaAnswer = "No", SaAnswer = "partial",
                        DaActions = (string?)null, DaRemarks = "Only for two roles.", ActionsNeeded = "Assign every role", MasterOptionCode = "2" },
                    // 2026-12-15: answered No at the desktop only; the visit raised this NC, so the desktop's answer is not shown.
                    new { RequirementRowId = 501L, Id = 9004L, OptionCode = "4", OptionName = "Records are kept", DaAnswer = "No", SaAnswer = (string?)null,
                        DaRemarks = "No records.", ActionsNeeded = "Keep records", MasterOptionCode = "4" },
                    new { RequirementRowId = 501L, Id = 9003L, OptionCode = "3", OptionName = "Reviews are held", DaAnswer = "No", SaAnswer = "Yes",
                        SaRemarks = "fine", ActionsNeeded = "Hold reviews", MasterOptionCode = "3" },
                ]
                : [];
            _host.Sql.Queries[MsmeNcHelp.SamplesSql(db)] = _ =>
            [
                new { Id = 71L, SectionCode = "1", RequirementCode = "1", OptionCode = "1", EvidenceName = "Quality policy (signed)", SampleFile = PolicySample },
                new { Id = 72L, SectionCode = "1", RequirementCode = "1", OptionCode = "1", EvidenceName = "Bad", SampleFile = "../../appsettings.json" },
                new { Id = 73L, SectionCode = "1", RequirementCode = "1", OptionCode = "3", EvidenceName = "Review minutes", SampleFile = YesSample },
                new { Id = 74L, SectionCode = "2", RequirementCode = "1", OptionCode = "1", EvidenceName = "Other requirement", SampleFile = RegisterSample },
            ];
        }
        WriteSample(PolicySample, "%PDF-1.4 policy");
        WriteSample(RegisterSample, "PK register");
        WriteSample(YesSample, "%PDF-1.4 minutes");
    }

    public void Dispose() => _host.Dispose();

    private void WriteSample(string name, string content)
    {
        var path = Path.Combine(_host.StorageRoot, "Uploads", "EvidenceSamples", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private async Task<HttpClient> SignInAsync(string zedId = Me)
    {
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = zedId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    // ----- web -----

    [Fact]
    public async Task The_web_help_has_the_requirement_and_its_no_and_partial_checkpoints_only()
    {
        var client = await SignInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/Silver/nc-help");

        Assert.Equal(2, json.GetProperty("ncCount").GetInt32());
        var r = Assert.Single(json.GetProperty("requirements").EnumerateArray());
        Assert.Equal("1", r.GetProperty("sectionCode").GetString());
        Assert.Equal("1", r.GetProperty("requirementCode").GetString());
        Assert.Equal("Shows the unit's commitment to quality.", r.GetProperty("purpose").GetString());
        Assert.Equal("youtube", r.GetProperty("video").GetProperty("kind").GetString());
        Assert.Equal("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", r.GetProperty("video").GetProperty("src").GetString());

        var points = r.GetProperty("checkpoints").EnumerateArray().ToList();
        Assert.Equal(["1", "2"], points.Select(p => p.GetProperty("optionCode").GetString()));
        // 2026-12-15 (the user: "Both are different assessment, do not link"): the visit raised this NC, so its answers only (the
        // desktop's Yes of 1, No of 3 and 4 and remark of 2 are not used); the assessor's ticked actions, else the Admin's.
        Assert.Equal("No", points[0].GetProperty("answer").GetString());
        Assert.Equal("No policy on display.", points[0].GetProperty("remarks").GetString());
        Assert.Equal(["Write the policy", "Display it at the gate"], points[0].GetProperty("whatToDo").EnumerateArray().Select(a => a.GetString()));
        var template = Assert.Single(points[0].GetProperty("templates").EnumerateArray());
        Assert.Equal(71, template.GetProperty("id").GetInt64());
        Assert.Equal("pdf", template.GetProperty("fileType").GetString());
        Assert.Equal("Quality policy _signed.pdf", template.GetProperty("fileName").GetString());
        Assert.DoesNotContain("sample_", template.GetRawText(), StringComparison.Ordinal);

        Assert.Equal("Partial", points[1].GetProperty("answer").GetString());
        Assert.DoesNotContain("Only for two roles.", r.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("No records.", r.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["Assign every role"], points[1].GetProperty("whatToDo").EnumerateArray().Select(a => a.GetString()));
        Assert.Empty(points[1].GetProperty("templates").EnumerateArray());
    }

    [Fact]
    public async Task Bronze_without_an_open_round_has_no_help()
    {
        var client = await SignInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/Bronze/nc-help");
        Assert.Equal(0, json.GetProperty("ncCount").GetInt32());
        Assert.Empty(json.GetProperty("requirements").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/assessment/Bronze/nc-help/samples/71")).StatusCode);
    }

    /// <summary>
    /// 2026-12-15 (the user, on ZEDM000041: the NC screen "is not as per instruction (checkpoint wise)"): a Bronze Desktop + Onsite
    /// case has NC rounds, and its NC shows each checkpoint answered No / Partial with "What to do" and the templates, as Silver's.
    /// </summary>
    [Fact]
    public async Task Bronze_with_an_open_round_gets_the_checkpoints()
    {
        _host.Sql.Queries[MsmeNcHelp.RequirementsSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Me && FakeSql.Arg(args, "Certification") == "Bronze"
            ? [new { RequirementRowId = 501L, SectionCode = "1", RequirementCode = "1", RequirementName = "Leadership policy", NcCount = 1,
                Purpose = (string?)null, VideoUrl = (string?)null }]
            : [];
        var client = await SignInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/Bronze/nc-help");
        Assert.Equal(1, json.GetProperty("ncCount").GetInt32());
        var points = Assert.Single(json.GetProperty("requirements").EnumerateArray()).GetProperty("checkpoints").EnumerateArray().ToList();
        Assert.Equal(["No", "Partial"], points.Select(p => p.GetProperty("answer").GetString()));
        Assert.Equal(["Write the policy", "Display it at the gate"], points[0].GetProperty("whatToDo").EnumerateArray().Select(a => a.GetString()));
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains("MsmeRequirements", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_desktop_only_nc_shows_the_desktop_answers()
    {
        // A Desktop only case: the visit never answered, so the NC is the desktop's.
        _host.Sql.Queries[MsmeNcHelp.CheckpointsSql("dbo")] = args => FakeSql.Arg(args, "ZedId") == Me
            ? [
                new { RequirementRowId = 501L, Id = 9101L, OptionCode = "1", OptionName = "A written quality policy", DaAnswer = "No", SaAnswer = (string?)null,
                    DaActions = "Write the policy", DaRemarks = "Policy not signed.", ActionsNeeded = "Write the policy", MasterOptionCode = "1" },
                new { RequirementRowId = 501L, Id = 9102L, OptionCode = "2", OptionName = "Roles are assigned", DaAnswer = "Yes", SaAnswer = (string?)null,
                    DaActions = (string?)null, DaRemarks = (string?)null, ActionsNeeded = "Assign every role", MasterOptionCode = "2" },
            ]
            : [];
        var client = await SignInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/Silver/nc-help");
        var point = Assert.Single(Assert.Single(json.GetProperty("requirements").EnumerateArray()).GetProperty("checkpoints").EnumerateArray());
        Assert.Equal("No", point.GetProperty("answer").GetString());
        Assert.Equal("Policy not signed.", point.GetProperty("remarks").GetString());
        Assert.Equal(["Write the policy"], point.GetProperty("whatToDo").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task Surveillance_reads_the_surveillance_database_with_the_level_code()
    {
        var client = await SignInAsync();
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/SilverSurveillance/nc-help");
        Assert.Single(json.GetProperty("requirements").EnumerateArray());
        Assert.Contains(_host.Sql.Calls, c => c.Name == MsmeNcHelp.RequirementsSql(MsmeAssessmentReportController.SurveillanceMaster));
    }

    [Fact]
    public async Task The_web_serves_a_template_of_the_open_nc_as_a_download()
    {
        var client = await SignInAsync();
        var r = await client.GetAsync("/api/msme/assessment/Silver/nc-help/samples/71");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("%PDF-1.4 policy", await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(73)] // the sample of a checkpoint answered Yes (not part of the NC)
    [InlineData(74)] // the sample of a requirement that is not in the NC
    [InlineData(72)] // a stored name that is not a sample copy's
    [InlineData(999)] // unknown
    public async Task The_web_refuses_a_template_outside_the_open_nc(long id)
    {
        var client = await SignInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/msme/assessment/Silver/nc-help/samples/{id}")).StatusCode);
    }

    [Fact]
    public async Task Another_units_template_is_refused()
    {
        var client = await SignInAsync(Other);
        var json = await client.GetFromJsonAsync<JsonElement>("/api/msme/assessment/Silver/nc-help");
        Assert.Empty(json.GetProperty("requirements").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/msme/assessment/Silver/nc-help/samples/71")).StatusCode);
        // The ZED ID is the sign-in's, never the request's.
        Assert.All(_host.Sql.Calls.Where(c => c.Name.Contains("MsmeRequirements", StringComparison.Ordinal)), c => Assert.Equal(Other, FakeSql.Arg(c.Args, "ZedId")));
    }

    [Theory]
    [InlineData("/api/msme/assessment/Silver/nc-help")]
    [InlineData("/api/msme/assessment/Silver/nc-help/samples/71")]
    public async Task The_web_endpoints_need_a_signed_in_msme(string url)
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
    }

    // ----- app -----

    private async Task<(HttpClient Client, Func<string, Task<string>> Token)> AppAsync()
    {
        var key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        var app = _host.WithWebHostBuilder(b => b.UseSetting("Mobile:AppTokenKey", key));
        var tokens = app.Services.GetRequiredService<Zed.Core.Mobile.AppTokens>();
        return (app.CreateClient(), zedId => tokens.IssueAsync(Zed.Core.Mobile.MobileApps.Msme, zedId, zedId));
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null) request.Headers.Add(Zed.Core.Mobile.AppTokens.Header, token);
        return client.SendAsync(request);
    }

    [Fact]
    public async Task The_app_gets_the_same_help_and_template_with_its_token()
    {
        var (client, token) = await AppAsync();
        var me = await token(Me);

        var r = await GetAsync(client, "/Msme/AppNcHelp?certification=Silver&surveillance=false", me);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("1", json.GetProperty("status").GetString());
        var req = Assert.Single(json.GetProperty("help").GetProperty("requirements").EnumerateArray());
        Assert.Equal(2, req.GetProperty("checkpoints").GetArrayLength());

        var file = await GetAsync(client, "/Msme/AppNcSample?certification=Silver&surveillance=false&evidenceId=71", me);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("%PDF-1.4 policy", await file.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(client, "/Msme/AppNcSample?certification=Silver&surveillance=false&evidenceId=73", me)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(client, "/Msme/AppNcSample?certification=Bronze&surveillance=false&evidenceId=71", me)).StatusCode);

        // A surveillance round's NC reads the surveillance level.
        var surveillance = await GetAsync(client, "/Msme/AppNcHelp?certification=Silver&surveillance=true", me);
        Assert.Equal("SilverSurveillance", JsonDocument.Parse(await surveillance.Content.ReadAsStringAsync()).RootElement.GetProperty("help").GetProperty("certification").GetString());
    }

    [Fact]
    public async Task The_app_refuses_another_units_template_and_a_missing_token()
    {
        var (client, token) = await AppAsync();
        var other = await token(Other);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(client, "/Msme/AppNcSample?certification=Silver&surveillance=false&evidenceId=71", other)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, "/Msme/AppNcSample?certification=Silver&surveillance=false&evidenceId=71", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, "/Msme/AppNcHelp?certification=Silver", null)).StatusCode);
    }

    // ----- rules -----

    [Theory]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "youtube", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("http://m.youtube.com/watch?v=dQw4w9WgXcQ", "youtube", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "youtube", "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ")]
    [InlineData("https://cdn.example.org/videos/leadership.mp4", "file", "https://cdn.example.org/videos/leadership.mp4")]
    [InlineData("https://player.example.org/watch/42", "page", "https://player.example.org/watch/42")]
    [InlineData("http://player.example.org/watch/42", null, null)]
    [InlineData("javascript:alert(1)", null, null)]
    [InlineData("", null, null)]
    public void Videos_are_played_inside_the_page(string url, string? kind, string? src)
    {
        var v = MsmeNcHelp.VideoOf(url);
        Assert.Equal(kind, v?.Kind);
        Assert.Equal(src, v?.Src);
    }

    [Theory]
    [InlineData("https://zed.example.in/Consultancy/page", null)]
    [InlineData("https://ZED.example.in/x", null)]
    [InlineData("https://zed.example.in/videos/a.mp4", "file")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "youtube")]
    [InlineData("https://player.example.org/watch/42", "page")]
    public void Pages_of_the_portal_itself_are_never_framed(string url, string? kind) =>
        Assert.Equal(kind, MsmeNcHelp.VideoOf(url, "zed.example.in")?.Kind);
}
