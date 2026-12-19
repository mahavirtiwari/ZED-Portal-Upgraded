using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Maintenance;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;

namespace Zed.Main.MobileApi.Tests;

/// <summary>A face matcher answering what the test sets (the engine itself is tested in <see cref="FaceEngineTests"/>).</summary>
public sealed class FakeFaceMatcher : IFaceMatcher
{
    public FaceCheckResult Next { get; set; } = new(FaceStatus.Match, 0.9);
    public ConcurrentQueue<(byte[] Feature, byte[] Selfie, double Threshold)> Calls { get; } = new();

    /// <summary>2026-12-14: what Feature answers per image (the selfie and the head-turned shot); null: an all-zero feature.</summary>
    public Func<byte[], FaceFeatureResult>? Features { get; set; }

    public FaceCheckResult Compare(byte[] reference, byte[] selfie, double threshold) => Next;
    public FaceFeatureResult Feature(byte[] image) => Features?.Invoke(image) ?? new(new byte[OpenCvFaceMatcher.FeatureLength * 4], null);

    public FaceCheckResult CompareWithFeature(byte[] referenceFeature, byte[] selfie, double threshold)
    {
        Calls.Enqueue((referenceFeature, selfie, threshold));
        return Next;
    }
}

public sealed class FakeMainSettings : IMainSettings
{
    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Values.GetValueOrDefault(key));
}

/// <summary>
/// 2026-12-04 (the user): the punch selfie face check of the ZED SA and ZED Consultant apps: SA/CheckFace (nothing stored, a retake
/// up to the Admin's attempts) and the result stored on the attendance row by SA/SubmitAttendance (never refusing the punch).
/// </summary>
public sealed class FaceCheckTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDAS0001";
    private const string Other = "ZEDAS0099";
    private static readonly byte[] Feature = new byte[OpenCvFaceMatcher.FeatureLength * 4];
    /// <summary>The start of FaceReferences.UserSql (the registered photo of the user).</summary>
    internal const string UserSql = "SELECT TOP (1) FaceFeature, FacePhotoPath, FacePhotoSource, CertificateNo FROM dbo.Users";

    private readonly AssessorTestHost _t = new();
    private readonly FakeFaceMatcher _matcher = new();
    private readonly FakeMainSettings _settings = new();
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public FaceCheckTests()
    {
        _t.Sql.Allot(Zed, "Silver", Lead);
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY" }]);
        RegisteredPhoto(Feature, "FacePhotos/Main/" + Lead + ".jpg", FaceReferences.SourceUpload);
    }

    public void Dispose()
    {
        _client?.Dispose();
        _factory?.Dispose();
        _t.Dispose();
    }

    private HttpClient Client => _client ??= (_factory = _t.Host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
    {
        s.RemoveAll<ISqlExecutor>();
        s.AddSingleton<ISqlExecutor>(_t.Sql);
        s.RemoveAll<IFaceMatcher>();
        s.AddSingleton<IFaceMatcher>(_matcher);
        s.RemoveAll<IMainSettings>();
        s.AddSingleton<IMainSettings>(_settings);
    }))).CreateClient();

    private void RegisteredPhoto(byte[]? feature, string? path, string? source, string? certificateNo = "AS1") =>
        _t.Fake.Queries[UserSql] = _ => [new FaceReferences.UserRow { FaceFeature = feature, FacePhotoPath = path, FacePhotoSource = source, CertificateNo = certificateNo }];

    private static MultipartFormDataContent CheckForm(string saId, int? attempt, bool withFile = true)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
        };
        if (attempt is not null) form.Add(new StringContent(attempt.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "attempt");
        if (withFile)
        {
            var file = new ByteArrayContent(AssessorTestHost.Jpeg);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/*");
            form.Add(file, "files", "selfie.jpg");
        }
        return form;
    }

    private static MultipartFormDataContent AttendanceForm(string saId, int? faceAttempts)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
            { new StringContent("LOGIN"), "attendanceType" },
            { new StringContent("""{"photoId":"att1","latitude":"28.6","longitude":"77.2","timeStamp":"Dec 4, 2026 9:00 AM"}"""), "selfieMetadata" },
        };
        if (faceAttempts is not null) form.Add(new StringContent(faceAttempts.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "faceAttempts");
        var file = new ByteArrayContent(AssessorTestHost.Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/*");
        form.Add(file, "files", "att1.jpg");
        return form;
    }

    /// <summary>2026-12-13 (code review: every SA write needs the app token): sent with the token of the form's assessor.</summary>
    private async Task<JsonElement> Post(string path, MultipartFormDataContent form)
    {
        string? saId = null;
        foreach (var part in form)
            if (part is StringContent && part.Headers.ContentDisposition?.Name?.Trim('"') == "saId") saId = await part.ReadAsStringAsync();
        var client = Client;
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        if (!string.IsNullOrEmpty(saId))
            request.Headers.Add(AppTokens.Header, await _factory!.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, saId, null));
        var r = await client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    private (string Sql, object? Args)? FaceUpdate(string table) =>
        _t.Fake.Calls.Where(c => c.Name.StartsWith("UPDATE dbo." + table + " SET FaceStatus", StringComparison.Ordinal)).Select(c => ((string, object?)?)c).LastOrDefault();

    // ---------------------------------------------------------------- SA/CheckFace

    [Fact]
    public async Task A_mismatch_asks_for_a_retake_until_the_Admins_attempts_are_used()
    {
        _matcher.Next = new(FaceStatus.Mismatch, 0.1234);
        var first = await Post("/SA/CheckFace", CheckForm(Lead, 1));
        Assert.Equal("1", first.GetProperty("status").GetString());
        Assert.Equal("Mismatch", first.GetProperty("faceStatus").GetString());
        // 2026-12-19 (security audit L-12): the similarity score stays on the server.
        Assert.False(first.TryGetProperty("score", out _));
        Assert.Equal(1, first.GetProperty("attempt").GetInt32());
        Assert.Equal(FaceCheckSettings.DefaultAttempts, first.GetProperty("attemptsAllowed").GetInt32());
        Assert.True(first.GetProperty("retake").GetBoolean());
        // The registered photo's feature and the Admin's threshold (default 0.363) reach the matcher.
        var call = Assert.Single(_matcher.Calls);
        Assert.Equal(FaceCheckSettings.DefaultThreshold, call.Threshold);
        Assert.Equal(AssessorTestHost.Jpeg, call.Selfie);

        var last = await Post("/SA/CheckFace", CheckForm(Lead, 3));
        Assert.False(last.GetProperty("retake").GetBoolean());
        // Nothing is stored by the check.
        Assert.Null(FaceUpdate(FacePunch.AssessorTable));
        Assert.Empty(_t.CallsTo("SP_APP_SA_INSERT_DAILY_ATTENDANCE"));
    }

    [Fact]
    public async Task The_Admins_threshold_and_attempts_are_used()
    {
        _settings.Values[FaceCheckSettings.ThresholdKey] = "0.5";
        _settings.Values[FaceCheckSettings.AttemptsKey] = "2";
        _matcher.Next = new(FaceStatus.NoFace);
        var first = await Post("/SA/CheckFace", CheckForm(Lead, 1));
        Assert.Equal(2, first.GetProperty("attemptsAllowed").GetInt32());
        Assert.True(first.GetProperty("retake").GetBoolean());
        Assert.Equal(0.5, _matcher.Calls.Last().Threshold);
        Assert.False((await Post("/SA/CheckFace", CheckForm(Lead, 2))).GetProperty("retake").GetBoolean());

        // Out of range values fall back to the defaults.
        _settings.Values[FaceCheckSettings.ThresholdKey] = "5";
        _settings.Values[FaceCheckSettings.AttemptsKey] = "0";
        var fallback = await Post("/SA/CheckFace", CheckForm(Lead, 1));
        Assert.Equal(FaceCheckSettings.DefaultAttempts, fallback.GetProperty("attemptsAllowed").GetInt32());
        Assert.Equal(FaceCheckSettings.DefaultThreshold, _matcher.Calls.Last().Threshold);
    }

    [Fact]
    public async Task A_match_or_no_registered_photo_never_asks_for_a_retake()
    {
        _matcher.Next = new(FaceStatus.Match, 0.81);
        var match = await Post("/SA/CheckFace", CheckForm(Lead, 1));
        Assert.Equal("Match", match.GetProperty("faceStatus").GetString());
        Assert.False(match.GetProperty("retake").GetBoolean());

        RegisteredPhoto(null, null, null, certificateNo: null);
        var none = await Post("/SA/CheckFace", CheckForm(Lead, 1));
        Assert.Equal("NoReference", none.GetProperty("faceStatus").GetString());
        Assert.False(none.GetProperty("retake").GetBoolean());
        Assert.Single(_matcher.Calls);
    }

    [Fact]
    public async Task CheckFace_is_refused_to_a_user_not_allotted_and_without_a_selfie()
    {
        var other = await Post("/SA/CheckFace", CheckForm(Other, 1));
        Assert.Equal("0", other.GetProperty("status").GetString());
        var noFile = await Post("/SA/CheckFace", CheckForm(Lead, 1, withFile: false));
        Assert.Equal("0", noFile.GetProperty("status").GetString());
        Assert.Empty(_matcher.Calls);
    }

    // ---------------------------------------------------------------- SA/SubmitAttendance

    [Fact]
    public async Task The_punch_stores_the_servers_check_and_the_selfies_taken()
    {
        _matcher.Next = new(FaceStatus.Mismatch, 0.21);
        var ok = await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 3));
        // A flagged punch is still recorded.
        Assert.Equal("1", ok.GetProperty("status").GetString());
        var (sql, args) = FaceUpdate(FacePunch.AssessorTable)!.Value;
        Assert.Contains("ZedId = @ZedId AND Certification = @Certification AND ConsultantId = @UserId AND PhotoId = @PhotoId", sql);
        Assert.Equal("Mismatch", FakeSql.Arg(args, "FaceStatus"));
        Assert.Equal(0.21m, decimal.Parse(FakeSql.Arg(args, "FaceScore")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("3", FakeSql.Arg(args, "FaceAttempts"));
        Assert.Equal("att1", FakeSql.Arg(args, "PhotoId"));
        Assert.Equal(Lead, FakeSql.Arg(args, "UserId"));
        Assert.Equal(Zed, FakeSql.Arg(args, "ZedId"));
    }

    [Fact]
    public async Task An_offline_punch_is_checked_on_arrival_with_no_attempts()
    {
        _matcher.Next = new(FaceStatus.MultipleFaces);
        Assert.Equal("1", (await Post("/SA/SubmitAttendance", AttendanceForm(Lead, null))).GetProperty("status").GetString());
        var (_, args) = FaceUpdate(FacePunch.AssessorTable)!.Value;
        Assert.Equal("MultipleFaces", FakeSql.Arg(args, "FaceStatus"));
        Assert.Null(FakeSql.Arg(args, "FaceScore"));
        Assert.Equal("0", FakeSql.Arg(args, "FaceAttempts"));
    }

    [Fact]
    public async Task Without_a_registered_photo_the_punch_is_marked_and_the_matcher_not_called()
    {
        RegisteredPhoto(null, null, FaceReferences.SourceTraining);
        Assert.Equal("1", (await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 1))).GetProperty("status").GetString());
        Assert.Equal("NoReference", FakeSql.Arg(FaceUpdate(FacePunch.AssessorTable)!.Value.Args, "FaceStatus"));
        Assert.Empty(_matcher.Calls);
    }

    /// <summary>2026-12-13 (code review): a retried upload of a stored punch (same selfie) is answered as saved, with no second row.</summary>
    [Fact]
    public async Task A_retried_punch_is_answered_as_saved_without_a_second_row()
    {
        _t.Fake.Queries[SAController.PunchRecordedSql] = args => FakeSql.Arg(args, "PhotoId") == "att1" && FakeSql.Arg(args, "AttendanceType") == "LOGIN" ? [1] : [0];
        var again = await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 1));
        Assert.Equal("1", again.GetProperty("status").GetString());
        Assert.Equal("LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY", again.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name == "SP_APP_SA_INSERT_DAILY_ATTENDANCE");
        Assert.Null(FaceUpdate(FacePunch.AssessorTable));
    }

    /// <summary>2026-12-13 (code review): the retakes are counted on the server, so an app that always sends 1 is still flagged.</summary>
    [Fact]
    public async Task The_server_counts_the_retakes_of_the_punch()
    {
        _matcher.Next = new(FaceStatus.Mismatch, 0.2);
        for (var i = 0; i < 3; i++) await Post("/SA/CheckFace", CheckForm(Lead, 1));
        _matcher.Next = new(FaceStatus.Mismatch, 0.2);
        Assert.Equal("1", (await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 1))).GetProperty("status").GetString());
        Assert.Equal("3", FakeSql.Arg(FaceUpdate(FacePunch.AssessorTable)!.Value.Args, "FaceAttempts"));
    }

    /// <summary>
    /// 2026-12-13 (code review): an offline punch synced later is checked against the day it was taken, and a punch-out is never
    /// refused as "busy elsewhere".
    /// </summary>
    [Fact]
    public async Task An_offline_punch_is_checked_against_the_day_it_was_taken()
    {
        // Another onsite assessment covers only today.
        _t.Fake.Queries[AssessorBusyDays.Sql] = args => args?.GetType().GetProperty("From")?.GetValue(args) is DateTime from && from.Date == DateTime.Today
            ? [new { Source = AssessorBusyDays.MainSource, ZedId = "ZEDMSME000777", Certification = "Gold", AssessmentDate = DateTime.Today, Days = 1 }]
            : [];
        // The form's punch was taken on 4 Dec 2026, before today's other assessment: stored.
        Assert.Equal("1", (await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 1))).GetProperty("status").GetString());
        Assert.Equal(DateTime.Today.AddDays(-1), SAController.PunchDay(DateTime.Today.AddDays(-1).ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(DateTime.Today, SAController.PunchDay("t"));
        Assert.Equal(DateTime.Today, SAController.PunchDay(DateTime.Today.AddDays(2).ToString("MMM dd, yyyy h:mm tt", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task A_refused_punch_is_not_checked()
    {
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 0, Message = "Already punched in" }]);
        Assert.Equal("0", (await Post("/SA/SubmitAttendance", AttendanceForm(Lead, 1))).GetProperty("status").GetString());
        Assert.Null(FaceUpdate(FacePunch.AssessorTable));
    }

    // ---------------------------------------------------------------- the rules

    [Theory]
    [InlineData(FaceStatus.Mismatch, 1, 3, true)]
    [InlineData(FaceStatus.NoFace, 2, 3, true)]
    [InlineData(FaceStatus.MultipleFaces, 3, 3, false)]
    [InlineData(FaceStatus.Match, 1, 3, false)]
    [InlineData(FaceStatus.NoReference, 1, 3, false)]
    [InlineData(FaceStatus.Error, 1, 3, false)]
    public void Retake_only_for_a_face_problem_while_attempts_are_left(FaceStatus status, int attempt, int allowed, bool retake) =>
        Assert.Equal(retake, FacePunch.Retake(status, attempt, allowed));

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    [InlineData(-4, 0)]
    [InlineData(2, 2)]
    [InlineData(500, 99)]
    public void Attempts_are_kept_between_0_and_99(int? sent, int stored) => Assert.Equal(stored, FacePunch.Attempts(sent));

    [Theory]
    [InlineData(null, 0.363)]
    [InlineData("", 0.363)]
    [InlineData("0.45", 0.45)]
    [InlineData("0.1", 0.363)]
    [InlineData("abc", 0.363)]
    public void The_threshold_setting_falls_back_to_the_default(string? stored, double threshold) =>
        Assert.Equal(threshold, FaceCheckSettings.Threshold(stored));

    [Fact]
    public async Task A_database_error_while_storing_never_fails_the_punch()
    {
        var db = new ThrowingSql();
        await FacePunch.RecordAsync(db, FacePunch.AssessorTable, Zed, "Silver", Lead, "att1", new FaceCheckResult(FaceStatus.Match, 0.9), 1,
            NullLogger.Instance, CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => FacePunch.RecordAsync(db, "Users", Zed, "Silver", Lead, "att1",
            new FaceCheckResult(FaceStatus.Match), 1, NullLogger.Instance, CancellationToken.None));
    }

    private sealed class ThrowingSql : ISqlExecutor
    {
        public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) => throw new FakeDbException("x");
        public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw new FakeDbException("x");
        public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default) => throw new FakeDbException("x");
        public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) => throw new FakeDbException("Invalid column name 'FaceStatus'.");
        public Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default) => throw new FakeDbException("x");
    }
}

/// <summary>The same face check in the ZED Consultant app (ZED_CONSULTANT's dbo.ConsultantDailyAttendance).</summary>
public sealed class ConsultantFaceCheckTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDCC0001";
    private const string UserSql = FaceCheckTests.UserSql;

    private readonly ConsultancyAppHost _t = new();
    private readonly FakeFaceMatcher _matcher = new();
    private readonly FakeMainSettings _settings = new();
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public ConsultantFaceCheckTests()
    {
        _t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        _t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>
        {
            ["SaStatus"] = 1, ["OpenMeetingSubmitted"] = true, ["AllParametersSyncedByLead"] = true, ["AllParametersSyncedByCo"] = false,
            ["FinalSubmissionDone"] = false, ["ClosingMeetingSubmitted"] = false, ["LeadAssessor"] = true,
        }]);
        _t.Fake.Procs["SP_APP_SA_INSERT_DAILY_ATTENDANCE"] = _ => FakeSql.Sets([new { Status = 1, Message = "LOGIN ATTENDANCE SUBMITTED SUCCESSFULLY" }]);
        _t.Fake.Queries[UserSql] = _ => [new FaceReferences.UserRow { FaceFeature = new byte[OpenCvFaceMatcher.FeatureLength * 4], FacePhotoPath = "FacePhotos/Consultancy/x.jpg", FacePhotoSource = "Upload" }];
    }

    public void Dispose()
    {
        _client?.Dispose();
        _factory?.Dispose();
        _t.Dispose();
    }

    private HttpClient Client => _client ??= (_factory = _t.Host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
    {
        s.RemoveAll<ISqlExecutor>();
        s.AddSingleton<ISqlExecutor>(_t.Sql);
        s.RemoveAll<IFaceMatcher>();
        s.AddSingleton<IFaceMatcher>(_matcher);
        s.RemoveAll<IMainSettings>();
        s.AddSingleton<IMainSettings>(_settings);
    }))).CreateClient();

    private static MultipartFormDataContent Form(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var file = new ByteArrayContent(AssessorTestHost.Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/*");
        form.Add(file, "files", "att1.jpg");
        return form;
    }

    /// <summary>Sent with the ZED Consultant app token of <paramref name="tokenFor"/> (2026-12-04: CheckFace and the punch need it).</summary>
    private async Task<JsonElement> Post(string path, MultipartFormDataContent form, string? tokenFor = Lead)
    {
        var client = Client;
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        if (tokenFor is not null)
            request.Headers.Add(AppTokens.Header, await _factory!.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, tokenFor, null));
        var r = await client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task The_consultant_app_checks_the_selfie_and_the_punch_stores_the_result()
    {
        _matcher.Next = new(FaceStatus.NoFace);
        var check = await Post("/SA/CheckFace", Form(("saId", Lead), ("zedId", Zed), ("certificationType", "Silver"), ("attempt", "1")));
        Assert.Equal("1", check.GetProperty("status").GetString());
        Assert.Equal("NoFace", check.GetProperty("faceStatus").GetString());
        Assert.True(check.GetProperty("retake").GetBoolean());

        _matcher.Next = new(FaceStatus.Match, 0.66);
        var punch = await Post("/SA/SubmitAttendance", Form(("saId", Lead), ("zedId", Zed), ("certificationType", "Silver"), ("attendanceType", "LOGIN"),
            ("selfieMetadata", """{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}"""), ("faceAttempts", "2")));
        Assert.Equal("1", punch.GetProperty("status").GetString());
        var update = _t.Fake.Calls.Last(c => c.Name.StartsWith("UPDATE dbo." + FacePunch.ConsultantTable + " SET FaceStatus", StringComparison.Ordinal));
        Assert.Equal("Match", FakeSql.Arg(update.Args, "FaceStatus"));
        Assert.Equal("2", FakeSql.Arg(update.Args, "FaceAttempts"));
        Assert.DoesNotContain(_t.Fake.Calls, c => c.Name.StartsWith("UPDATE dbo." + FacePunch.AssessorTable, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_user_not_on_the_team_cannot_check()
    {
        var e = await Post("/SA/CheckFace", Form(("saId", "ZEDCC9999"), ("zedId", Zed), ("certificationType", "Silver"), ("attempt", "1")), "ZEDCC9999");
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Empty(_matcher.Calls);
    }

    private Task<JsonElement> Check(string attempt = "1") =>
        Post("/SA/CheckFace", Form(("saId", Lead), ("zedId", Zed), ("certificationType", "Silver"), ("attempt", attempt)));

    [Fact]
    public async Task The_server_counts_the_checks_so_an_app_always_sending_attempt_1_is_still_flagged()
    {
        // 2026-12-04 (security review): the app sends attempt 1 every time; the server's count of the day decides.
        _matcher.Next = new(FaceStatus.Mismatch, 0.1);
        Assert.Equal(1, (await Check()).GetProperty("attempt").GetInt32());
        Assert.True((await Check()).GetProperty("retake").GetBoolean());
        var third = await Check();
        Assert.Equal(3, third.GetProperty("attempt").GetInt32());
        Assert.False(third.GetProperty("retake").GetBoolean());   // the Admin's 3 attempts used up

        // The higher of the two is taken: an app that counts more is believed.
        Assert.Equal(7, (await Check("7")).GetProperty("attempt").GetInt32());

        // The punch stores the server's count (4) over the app's 1, then the count starts afresh.
        _matcher.Next = new(FaceStatus.Mismatch, 0.1);
        var punch = await Post("/SA/SubmitAttendance", Form(("saId", Lead), ("zedId", Zed), ("certificationType", "Silver"), ("attendanceType", "LOGIN"),
            ("selfieMetadata", """{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}"""), ("faceAttempts", "1")));
        Assert.Equal("1", punch.GetProperty("status").GetString());
        var update = _t.Fake.Calls.Last(c => c.Name.StartsWith("UPDATE dbo." + FacePunch.ConsultantTable + " SET FaceStatus", StringComparison.Ordinal));
        Assert.Equal("4", FakeSql.Arg(update.Args, "FaceAttempts"));
        Assert.Equal(1, (await Check()).GetProperty("attempt").GetInt32());
    }

    [Fact]
    public async Task At_most_20_face_checks_a_minute_are_taken_per_consultant()
    {
        _matcher.Next = new(FaceStatus.Match, 0.9);
        for (var i = 0; i < 20; i++) Assert.Equal("1", (await Check()).GetProperty("status").GetString());
        var refused = await Check();
        Assert.Equal("0", refused.GetProperty("status").GetString());
        Assert.Equal(LoginThrottle.TooManyRequests, refused.GetProperty("errorMessage").GetString());
        Assert.Equal(20, _matcher.Calls.Count);
    }

    [Fact]
    public async Task A_face_check_without_the_consultants_token_is_refused()
    {
        var e = await Post("/SA/CheckFace", Form(("saId", Lead), ("zedId", Zed), ("certificationType", "Silver"), ("attempt", "1")), tokenFor: null);
        Assert.Equal(AppTokens.ExpiredMessage, e.GetProperty("errorMessage").GetString());
        Assert.Empty(_matcher.Calls);
    }
}

/// <summary>
/// The real engine (YuNet + SFace, OpenCvSharp) on drawn faces (FaceAssets/synth*.png: shaded ellipses generated with OpenCV, two
/// variants of one drawn face; no photos of real people): the same drawn face matches, noise has no face, two faces side by side
/// are more than one face, bytes that are not an image are an error. Never throws.
/// </summary>
public sealed class FaceEngineTests : IDisposable
{
    private readonly OpenCvFaceMatcher _engine = new(OpenCvFaceMatcher.DefaultFolder, NullLogger<OpenCvFaceMatcher>.Instance);

    public void Dispose() => _engine.Dispose();

    private static byte[] Asset(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "FaceAssets", name));

    [Fact]
    public void The_models_are_published_with_the_app()
    {
        Assert.True(File.Exists(Path.Combine(OpenCvFaceMatcher.DefaultFolder, OpenCvFaceMatcher.DetectorFile)));
        Assert.True(new FileInfo(Path.Combine(OpenCvFaceMatcher.DefaultFolder, OpenCvFaceMatcher.RecognizerFile)).Length > 30_000_000);
    }

    [Fact]
    public void The_same_drawn_face_matches_through_the_stored_feature()
    {
        var reference = _engine.Feature(Asset("synth0.png"));
        Assert.True(reference.Found);
        Assert.Equal(OpenCvFaceMatcher.FeatureLength * 4, reference.Feature!.Length);
        var result = _engine.CompareWithFeature(reference.Feature, Asset("synth1.png"), FaceCheckSettings.DefaultThreshold);
        Assert.Equal(FaceStatus.Match, result.Status);
        Assert.True(result.Score > 0.8, $"score {result.Score}");
        // A threshold above the score is a mismatch.
        Assert.Equal(FaceStatus.Mismatch, _engine.CompareWithFeature(reference.Feature, Asset("synth1.png"), 0.9999).Status);
    }

    [Fact]
    public void Noise_has_no_face_two_faces_are_more_than_one_and_garbage_is_an_error()
    {
        using var noise = new Mat(480, 480, MatType.CV_8UC3);
        Cv2.Randu(noise, Scalar.All(0), Scalar.All(255));
        Assert.Equal(FaceStatus.NoFace, _engine.Feature(noise.ImEncode(".png")).Problem);

        using var one = Cv2.ImDecode(Asset("synth0.png"), ImreadModes.Color);
        using var two = new Mat();
        Cv2.HConcat([one, one], two);
        Assert.Equal(FaceStatus.MultipleFaces, _engine.Feature(two.ImEncode(".png")).Problem);

        var reference = _engine.Feature(Asset("synth0.png")).Feature!;
        Assert.Equal(FaceStatus.MultipleFaces, _engine.CompareWithFeature(reference, two.ImEncode(".jpg"), FaceCheckSettings.DefaultThreshold).Status);
        Assert.Equal(FaceStatus.Error, _engine.CompareWithFeature(reference, "not an image"u8.ToArray(), FaceCheckSettings.DefaultThreshold).Status);
        // A stored feature that is not one (not 128 floats) counts as no registered photo.
        Assert.Equal(FaceStatus.NoReference, _engine.CompareWithFeature([1, 2, 3], Asset("synth1.png"), FaceCheckSettings.DefaultThreshold).Status);
    }

    [Fact]
    public void A_selfie_turned_sideways_is_still_found()
    {
        using var one = Cv2.ImDecode(Asset("synth1.png"), ImreadModes.Color);
        using var turned = new Mat();
        Cv2.Rotate(one, turned, RotateFlags.Rotate90Clockwise);
        var reference = _engine.Feature(Asset("synth0.png")).Feature!;
        Assert.Equal(FaceStatus.Match, _engine.CompareWithFeature(reference, turned.ImEncode(".jpg"), FaceCheckSettings.DefaultThreshold).Status);
    }
}
