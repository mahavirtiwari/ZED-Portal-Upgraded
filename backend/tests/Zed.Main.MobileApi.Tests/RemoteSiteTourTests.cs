using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Assessment;
using Zed.Core.Http;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (rule 59, the user: "In applicant remote assessment, you have to show the site tour section also ... And there will be
/// some other also where maximum pictures will be dumped"): the unit's site tour in the ZED MSME app, certification and surveillance.
/// </summary>
public sealed class RemoteSiteTourTests : MsmeAppTestBase
{
    private readonly Dictionary<string, object?> _case = new()
    {
        ["CertificationStatus"] = 9, ["ModeOfAssessment"] = "Remote Assessment", ["SiteAssessorId"] = "ASSESSOR1", ["JoinRoomStatus"] = 1, ["AssessmentVisit"] = null, ["AssessmentDate"] = null,
    };
    private readonly List<(string PhotoId, string Name)> _stored = [];
    private int _applies = 1;
    private static SiteTourSection First => SiteTourSections.Defaults[0];

    private void Tour(FakeSql sql, bool surveillance = false)
    {
        sql.Queries[YesEvidenceRule.AppliesSql] = _ => [_applies];
        sql.Queries[RemoteSiteTour.CaseSql(surveillance)] = _ => [new Dictionary<string, object?>(_case)];
        sql.Queries[SiteTourSections.PhotosSql] = _ => _stored.Select(p => (object)new { p.PhotoId, p.Name });
    }

    private static string Picture(string? section, string photoId, string user = ZedId) => JsonSerializer.Serialize(new
    {
        userName = user, certificationType = "Silver", section, deviceInfo = new { deviceId = "dev-1" },
        photo = new { photoId, photo = PngBase64, timeStamp = "Dec 30, 2026 11:05 AM", latitude = "28.5", longitude = "77.2", isPdf = false },
    });

    private static readonly string Ask = JsonSerializer.Serialize(new { userName = ZedId, certificationType = "Silver", deviceInfo = new { deviceId = "dev-1" } });

    [Fact]
    public async Task The_unit_sees_its_sections_and_sends_a_picture_once()
    {
        Tour(Host.Sql);
        var tour = await Post("/Msme/GetRemoteSiteTour", Json(Ask));
        Assert.True(tour.GetProperty("open").GetBoolean());
        Assert.Equal(SiteTourSections.Defaults.Select(s => s.Title), tour.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("title").GetString()));
        Assert.Equal(RemoteSiteTour.MaxOther, tour.GetProperty("otherMax").GetInt32());

        AssertOk(await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture(First.Id, "u1"))));
        Assert.True(File.Exists(StoragePath("SaPhotos", ZedId, "Silver", "SiteTour", "u1.jpg")));
        var args = Host.Sql.Calls.Last(c => c.Name == RemoteSiteTour.InsertSql).Args;
        Assert.StartsWith("1. " + First.Title, FakeSql.Arg(args, "Name"));
        Assert.Null(FakeSql.Arg(args, "AssessorId"));
        Assert.Equal("mobileapi", FakeSql.Arg(args, "Folder"));

        // The answer was lost and the app sends it again: saved, without a second row.
        _stored.Add(("u1", FakeSql.Arg(args, "Name")!));
        AssertOk(await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture(First.Id, "u1"))));
        Assert.Single(Host.Sql.Calls, c => c.Name == RemoteSiteTour.InsertSql);

        AssertOk(await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture(null, "u2"))));
        Assert.Equal("Other pictures", FakeSql.Arg(Host.Sql.Calls.Last(c => c.Name == RemoteSiteTour.InsertSql).Args, "Name"));
    }

    [Fact]
    public async Task A_full_or_unknown_section_is_refused()
    {
        Tour(Host.Sql);
        for (var i = 0; i < First.Max; i++) _stored.Add(("s" + i, $"1. {First.Title} - {i}"));
        var full = await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture(First.Id, "u1")));
        Assert.StartsWith($"\"{First.Title}\" can have at most {First.Max} picture", full.GetProperty("errorMessage").GetString());
        var unknown = await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture("nowhere", "u1")));
        Assert.Equal("This section is not in the site tour any more. Please open the site tour again.", unknown.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == RemoteSiteTour.InsertSql);
        Assert.False(File.Exists(StoragePath("SaPhotos", ZedId, "Silver", "SiteTour", "u1.jpg")));
    }

    [Theory]
    [InlineData("JoinRoomStatus", 0)]                       // the assessor has not started
    [InlineData("CertificationStatus", 15)]                 // submitted
    [InlineData("ModeOfAssessment", "Onsite Assessment")]
    [InlineData("SiteAssessorId", null)]
    [InlineData("rule", 0)]                                 // paid before the rule
    public async Task Pictures_are_taken_only_while_a_new_remote_assessment_is_running(string field, object? value)
    {
        Tour(Host.Sql);
        if (field == "rule") _applies = 0; else _case[field] = value;
        Assert.False((await Post("/Msme/GetRemoteSiteTour", Json(Ask))).GetProperty("open").GetBoolean());
        Assert.Equal("Pictures cannot be sent now: the assessor has not started the assessment, or it is already submitted.", (await Post("/Msme/SubmitRemoteSiteTourPhoto", Json(Picture(First.Id, "u1")))).GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == RemoteSiteTour.InsertSql);
    }

    [Fact]
    public void Surveillance_opens_on_the_day_of_the_assessment_and_not_for_an_onsite_visit()
    {
        var today = new DateTime(2026, 12, 30, 9, 0, 0);
        static RemoteSiteTour.CaseRow Row(string? visit, DateTime? date, int status = 9) => new() { CertificationStatus = status, SiteAssessorId = "A", AssessmentVisit = visit, AssessmentDate = date };
        Assert.True(RemoteSiteTour.IsOpen(Row(null, today.AddHours(6)), true, today));
        Assert.True(RemoteSiteTour.IsOpen(Row("Remote", null), true, today));
        Assert.False(RemoteSiteTour.IsOpen(Row("Remote", today.AddDays(1)), true, today));
        Assert.False(RemoteSiteTour.IsOpen(Row("Onsite", today), true, today));
        Assert.False(RemoteSiteTour.IsOpen(Row("Remote", today, 15), true, today));
    }

    [Fact]
    public async Task A_remote_surveillance_takes_the_units_pictures_with_the_main_sign_in()
    {
        using var t = new SurveillanceAppHost();
        var main = new FakeSql();
        t.Settings["Mobile:AppTokenKey"] = AppTokenTests.Key;
        t.Main = main;
        Tour(t.Fake, surveillance: true);
        (_case["AssessmentVisit"], _case["AssessmentDate"]) = ("Remote", DateTime.Today.AddDays(-1));
        t.Sql.Unit(ZedId, "Silver", null, status: 9);
        var issuer = new AppTokens(Options.Create(new MobileOptions { AppTokenKey = AppTokenTests.Key }), new EphemeralDataProtectionProvider(), main,
            new MemoryCache(new MemoryCacheOptions()), NullLogger<AppTokens>.Instance, new PortalHost(PortalSystem.Main));
        async Task<JsonElement> Send(string path, string body, bool signedIn = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (signedIn) request.Headers.Add(AppTokens.Header, await issuer.IssueAsync(MobileApps.Msme, ZedId, ZedId));
            var r = await t.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        }
        Assert.Equal("0", (await Send("/Msme/SubmitRemoteSiteTourPhoto", Picture(First.Id, "u1"), signedIn: false)).GetProperty("status").GetString());
        var tour = await Send("/Msme/GetRemoteSiteTour", Ask);
        Assert.True(tour.TryGetProperty("open", out var open) && open.GetBoolean(), tour.ToString());
        AssertOk(await Send("/Msme/SubmitRemoteSiteTourPhoto", Picture(First.Id, "u1")));
        Assert.Equal("surveillancemobileapi", FakeSql.Arg(t.Fake.Calls.Last(c => c.Name == RemoteSiteTour.InsertSql).Args, "Folder"));
    }
}
