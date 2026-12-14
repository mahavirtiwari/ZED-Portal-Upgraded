using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Content;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Maintenance;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-14 (the user: "Add a minimum app version"): the least version of the ZED SA and ZED Consultant apps.</summary>
public sealed class AppVersionsTests
{
    [Theory]
    [InlineData("2.0", "2.0.790", true)]       // an APK built before the numbering
    [InlineData("2.0.789", "2.0.790", true)]
    [InlineData("2.0.790", "2.0.790", false)]
    [InlineData("2.0.1000", "2.0.790", false)] // number by number, not as text
    [InlineData("2.1", "2.0.790", false)]
    [InlineData("3", "2.0.790", false)]
    [InlineData(null, "2.0.790", true)]        // no version sent
    [InlineData("abc", "2.0.790", true)]
    [InlineData("2.0", null, false)]           // no minimum
    [InlineData("2.0", "", false)]
    [InlineData(null, "  ", false)]
    [InlineData("2.0", "x.y", false)]          // not a version: no minimum
    public void A_version_is_below_the_minimum_number_by_number(string? sent, string? minimum, bool below) =>
        Assert.Equal(below, AppVersions.IsBelow(sent, minimum));

    [Theory]
    [InlineData("2", true)]
    [InlineData("2.0.790", true)]
    [InlineData(" 2.0.790 ", true)]
    [InlineData("1.2.3.4", true)]
    [InlineData("1.2.3.4.5", false)]
    [InlineData("2.0.", false)]
    [InlineData("v2.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_version_is_up_to_four_numbers_with_dots(string? value, bool ok) => Assert.Equal(ok, AppVersions.IsVersion(value));

    [Fact]
    public void The_consultancy_and_surveillance_hosts_read_the_minimum_from_main() =>
        // MainSettings loads main's keys by prefix on the other hosts.
        Assert.Contains("\"MobileApp.\"", File.ReadAllText(Path.Combine(RepoRoot(), "backend", "src", "Zed.Core", "Maintenance", "Maintenance.cs")));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "backend", "src"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}

/// <summary>The apps' sign-in and punch (SA/CheckFace, SA/SubmitAttendance) refuse an app below the Admin's minimum.</summary>
public sealed class AppVersionGateTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Assessor = "ZEDAS0001";
    private const string Consultant = "ZEDCC0001";
    private const string Minimum = "2.0.790";
    private static readonly byte[] Reference = OpenCvFaceMatcher.ToBytes(Enumerable.Repeat(1f, OpenCvFaceMatcher.FeatureLength).ToArray());

    private readonly FakeFaceMatcher _matcher = new() { Next = new(FaceStatus.Match, 0.8) };
    private readonly FakeMainSettings _settings = new();
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        for (var i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
    }

    private (HttpClient Client, WebApplicationFactory<Program> Factory, FakeSql Fake) Host(bool consultancy)
    {
        FakeSql fake;
        WebApplicationFactory<Program> host;
        ISqlExecutor sql;
        if (consultancy)
        {
            var t = new ConsultancyAppHost();
            _owned.Add(t);
            t.Sql.Allot(Zed, "Silver", "Lead", Consultant);
            (fake, host, sql) = (t.Fake, t.Host, t.Sql);
        }
        else
        {
            var t = new AssessorTestHost();
            _owned.Add(t);
            t.Sql.Allot(Zed, "Silver", Assessor);
            (fake, host, sql) = (t.Fake, t.Host, t.Sql);
        }
        fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY" }]);
        fake.Queries[FaceCheckTests.UserSql] = _ => [new FaceReferences.UserRow { FaceFeature = Reference, FacePhotoPath = "FacePhotos/x.jpg", FacePhotoSource = "Upload" }];
        var factory = host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton(sql);
            s.RemoveAll<IFaceMatcher>();
            s.AddSingleton<IFaceMatcher>(_matcher);
            s.RemoveAll<IMainSettings>();
            s.AddSingleton<IMainSettings>(_settings);
        }));
        _owned.Add(factory);
        var client = factory.CreateClient();
        _owned.Add(client);
        return (client, factory, fake);
    }

    private static MultipartFormDataContent Form(string saId, string? version, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
        };
        if (version is not null) form.Add(new StringContent(version), "version");
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var file = new ByteArrayContent(AssessorTestHost.Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/*");
        form.Add(file, "files", "att1.jpg");
        return form;
    }

    private static async Task<JsonElement> Post((HttpClient Client, WebApplicationFactory<Program> Factory, FakeSql Fake) h, string path, string saId,
        HttpContent content, bool token = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        if (token) request.Headers.Add(AppTokens.Header, await h.Factory.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, saId, null));
        var r = await h.Client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    private static string StandardUpdateText(string app) =>
        ContentCatalogue.Blocks.Single(b => b.Key == $"app.{app}.login.flow.updateApp").DefaultHtml;

    [Theory]
    [InlineData(false, Assessor, "assessor", AppVersions.AssessorKey)]
    [InlineData(true, Consultant, "consultant", AppVersions.ConsultantKey)]
    public async Task An_app_below_the_minimum_is_asked_to_update_at_the_punch_and_the_new_one_punches(bool consultancy, string user, string app, string key)
    {
        var h = Host(consultancy);
        _settings.Values[key] = Minimum;
        var punchFields = new (string, string)[] { ("attendanceType", "LOGIN"), ("selfieMetadata", """{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}""") };

        // The APK before the numbering ("2.0") and one without a version: refused with the app's own "update" text, nothing stored.
        foreach (var old in new[] { "2.0", null })
        {
            var check = await Post(h, "/SA/CheckFace", user, Form(user, old, ("attempt", "1")));
            Assert.Equal("2", check.GetProperty("status").GetString());
            Assert.Equal(StandardUpdateText(app), check.GetProperty("errorMessage").GetString());
            var punch = await Post(h, "/SA/SubmitAttendance", user, Form(user, old, punchFields));
            Assert.Equal("2", punch.GetProperty("status").GetString());
        }
        Assert.Empty(_matcher.Calls);
        Assert.DoesNotContain(h.Fake.Calls, c => c.Name == "SP_APP_SA_INSERT_DAILY_ATTENDANCE");

        // The minimum version and above: checked and punched as before.
        Assert.Equal("Match", (await Post(h, "/SA/CheckFace", user, Form(user, Minimum, ("attempt", "1")))).GetProperty("faceStatus").GetString());
        Assert.Equal("1", (await Post(h, "/SA/SubmitAttendance", user, Form(user, "2.0.1000", punchFields))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Without_a_minimum_every_version_punches()
    {
        var h = Host(consultancy: true);
        Assert.Equal("Match", (await Post(h, "/SA/CheckFace", Consultant, Form(Consultant, "2.0", ("attempt", "1")))).GetProperty("faceStatus").GetString());
    }

    [Theory]
    [InlineData(false, "/SA/Login", "SP_APP_SA_CHECK_LOGIN", AppVersions.AssessorKey)]
    [InlineData(false, "/SA/SignIn", "SP_APP_SA_CHECK_LOGIN", AppVersions.AssessorKey)]
    [InlineData(true, "/SA/Login", "SP_APP_SA_CHECK_LOGIN_V2", AppVersions.ConsultantKey)]
    [InlineData(true, "/SA/SignIn", "SP_APP_SA_CHECK_LOGIN_V2", AppVersions.ConsultantKey)]
    public async Task An_app_below_the_minimum_cannot_sign_in(bool consultancy, string path, string proc, string key)
    {
        var h = Host(consultancy);
        _settings.Values[key] = Minimum;
        var user = consultancy ? Consultant : Assessor;
        var old = await Post(h, path, user, JsonContent.Create(new { zedId = Zed, assessorId = user, password = "secret", version = "2.0" }), token: false);
        Assert.Equal("2", old.GetProperty("status").GetString());
        Assert.Equal("Download new app from store.", old.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(h.Fake.Calls, c => c.Name == proc);

        // The minimum version goes on to the password check.
        var current = await Post(h, path, user, JsonContent.Create(new { zedId = Zed, assessorId = user, password = "secret", version = Minimum }), token: false);
        Assert.NotEqual("2", current.GetProperty("status").GetString());
        Assert.Contains(h.Fake.Calls, c => c.Name == proc);
    }

    [Fact]
    public async Task The_deployments_SaVersion_is_now_a_least_version()
    {
        using var t = new ConsultancyAppHost();
        t.Settings["Mobile:CheckSaVersion"] = "true";
        t.Settings["Mobile:SaVersion"] = "2.0";
        // An APK numbered 2.0.<build> is not below "2.0" (an exact match refused it).
        await t.Json("/SA/Login", new { zedId = Zed, assessorId = Consultant, password = "secret", version = "2.0.790" });
        Assert.NotEmpty(t.CallsTo("SP_APP_SA_CHECK_LOGIN_V2"));
    }
}
