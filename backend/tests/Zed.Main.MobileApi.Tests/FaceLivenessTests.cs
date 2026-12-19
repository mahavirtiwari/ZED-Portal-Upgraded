using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using Zed.Core.Data;
using Zed.Core.Faces;
using Zed.Core.Maintenance;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-14 (the user: "Only the original picture captured from the camera in selfie section is allowed, not a computer or any
/// screen or some picture"): the head-turned second selfie. A flat picture (screen, print), however it is held, keeps its nose
/// where the eyes and mouth put it; a live head turning moves it (<see cref="FaceLiveness"/>).
/// </summary>
public sealed class FaceLivenessTests
{
    /// <summary>A face in 3D (x right, y down, z towards the camera; the eye distance 64): right eye, left eye, nose tip, mouth corners.</summary>
    private static readonly double[][] Head =
    [
        [-32, -30, 0], [32, -30, 0], [0, 5, 28], [-24, 38, 4], [24, 38, 4],
    ];

    /// <summary>The head turned by <paramref name="yawDegrees"/> and seen by a camera 400 units away (perspective), at (320, 240).</summary>
    internal static float[] Seen(double yawDegrees, double pitchDegrees = 0, double distance = 400)
    {
        var yaw = yawDegrees * Math.PI / 180;
        var pitch = pitchDegrees * Math.PI / 180;
        var points = new float[10];
        for (var i = 0; i < 5; i++)
        {
            var (x, y, z) = (Head[i][0], Head[i][1], Head[i][2]);
            (x, z) = (x * Math.Cos(yaw) + z * Math.Sin(yaw), -x * Math.Sin(yaw) + z * Math.Cos(yaw));
            (y, z) = (y * Math.Cos(pitch) - z * Math.Sin(pitch), y * Math.Sin(pitch) + z * Math.Cos(pitch));
            var f = 500 / (distance - z);
            points[i * 2] = (float)(320 + x * f);
            points[i * 2 + 1] = (float)(240 + y * f);
        }
        return points;
    }

    /// <summary>A flat picture of the frontal face, then the same picture tilted, turned and moved (any homography).</summary>
    private static float[] Tilted(float[] picture, double[] h)
    {
        var points = new float[10];
        for (var i = 0; i < 5; i++)
        {
            double x = picture[i * 2], y = picture[i * 2 + 1];
            var w = h[6] * x + h[7] * y + 1;
            points[i * 2] = (float)((h[0] * x + h[1] * y + h[2]) / w);
            points[i * 2 + 1] = (float)((h[3] * x + h[4] * y + h[5]) / w);
        }
        return points;
    }

    [Theory]
    [InlineData(15)]
    [InlineData(-20)]
    [InlineData(30)]
    public void A_live_head_turned_slightly_moves_its_nose_out_of_the_plane(double yaw)
    {
        var depth = FaceLiveness.Depth(Seen(0), Seen(yaw));
        Assert.NotNull(depth);
        Assert.True(depth > FaceCheckSettings.DefaultLiveness, $"depth {depth} at {yaw} degrees");
    }

    [Fact]
    public void A_head_that_did_not_turn_is_not_live()
    {
        Assert.True(FaceLiveness.Depth(Seen(0), Seen(0)) < 0.001);
        // Nodding a little is not the asked turn either.
        Assert.True(FaceLiveness.Depth(Seen(0), Seen(0, pitchDegrees: 3)) < FaceCheckSettings.DefaultLiveness);
    }

    [Theory]
    [InlineData(new[] { 1.0, 0, 0, 0, 1, 0, 0, 0 })]                          // held still
    [InlineData(new[] { 0.9, -0.2, 40, 0.25, 0.95, -15, 0, 0 })]              // turned and moved
    [InlineData(new[] { 1.1, 0.05, -30, 0.02, 1.0, 10, 0.0009, 0.0002 })]     // a screen tilted towards the camera
    [InlineData(new[] { 0.8, 0, 60, 0, 0.85, 30, -0.0006, 0.0004 })]          // a print bent away
    public void A_flat_picture_held_at_any_angle_is_not_live(double[] homography)
    {
        var picture = Seen(25);   // even a picture of a turned face stays flat
        var depth = FaceLiveness.Depth(picture, Tilted(picture, homography));
        Assert.NotNull(depth);
        Assert.True(depth < 0.01, $"depth {depth}");
    }

    [Fact]
    public void Missing_or_degenerate_landmarks_have_no_depth()
    {
        Assert.Null(FaceLiveness.Depth(null, Seen(10)));
        Assert.Null(FaceLiveness.Depth(Seen(0), [1, 2, 3]));
        Assert.Null(FaceLiveness.Depth(new float[10], Seen(10)));
    }

    private static byte[] FeatureOf(float value) => OpenCvFaceMatcher.ToBytes(Enumerable.Repeat(value, OpenCvFaceMatcher.FeatureLength).ToArray());

    [Fact]
    public void The_second_shot_must_be_a_face_of_the_same_person_turned()
    {
        var front = new FaceFeatureResult(FeatureOf(1), null, Seen(0));
        Assert.Equal(FaceStatus.Match, FaceLiveness.Check(front, new(FeatureOf(1), null, Seen(20)), 0.363, 0.08, 0.7).Status);
        Assert.Equal(0.7, FaceLiveness.Check(front, new(FeatureOf(1), null, Seen(20)), 0.363, 0.08, 0.7).Score);
        // Not turned, no face, another face, the engine failing.
        Assert.Equal(FaceStatus.NotLive, FaceLiveness.Check(front, new(FeatureOf(1), null, Seen(1)), 0.363, 0.08, 0.7).Status);
        Assert.Equal(FaceStatus.NotLive, FaceLiveness.Check(front, new(null, FaceStatus.NoFace), 0.363, 0.08, 0.7).Status);
        var other = OpenCvFaceMatcher.ToBytes(Enumerable.Range(0, OpenCvFaceMatcher.FeatureLength).Select(i => i % 2 == 0 ? 1f : -1f).ToArray());
        Assert.Equal(FaceStatus.NotLive, FaceLiveness.Check(front, new(other, null, Seen(20)), 0.363, 0.08, 0.7).Status);
        Assert.Equal(FaceStatus.Error, FaceLiveness.Check(front, new(null, FaceStatus.Error), 0.363, 0.08, 0.7).Status);
        // A stricter Admin minimum asks for a clearer turn.
        Assert.Equal(FaceStatus.NotLive, FaceLiveness.Check(front, new(FeatureOf(1), null, Seen(8)), 0.363, 0.35, 0.7).Status);
    }

    [Theory]
    [InlineData(null, 0.08)]
    [InlineData("0.15", 0.15)]
    [InlineData("0.01", 0.08)]
    [InlineData("0.5", 0.08)]
    [InlineData("x", 0.08)]
    public void The_liveness_setting_falls_back_to_the_default(string? stored, double liveness) =>
        Assert.Equal(liveness, FaceCheckSettings.Liveness(stored));

    [Fact]
    public void NotLive_asks_for_a_retake_while_attempts_are_left()
    {
        Assert.True(FacePunch.Retake(FaceStatus.NotLive, 1, 3));
        Assert.False(FacePunch.Retake(FaceStatus.NotLive, 3, 3));
    }

    /// <summary>The real engine: the drawn face, then the same picture on a tilted "screen" (a perspective warp of the image).</summary>
    [Fact]
    public void The_engine_finds_a_picture_on_a_tilted_screen_flat()
    {
        using var engine = new OpenCvFaceMatcher(OpenCvFaceMatcher.DefaultFolder, NullLogger<OpenCvFaceMatcher>.Instance);
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "FaceAssets", "synth0.png"));
        using var img = Cv2.ImDecode(bytes, ImreadModes.Color);
        float w = img.Width, h = img.Height;
        using var warp = Cv2.GetPerspectiveTransform(
            [new Point2f(0, 0), new Point2f(w, 0), new Point2f(w, h), new Point2f(0, h)],
            [new Point2f(w * 0.08f, h * 0.05f), new Point2f(w * 0.95f, 0), new Point2f(w, h), new Point2f(w * 0.05f, h * 0.92f)]);
        using var tilted = new Mat();
        Cv2.WarpPerspective(img, tilted, warp, img.Size(), InterpolationFlags.Linear, BorderTypes.Replicate);

        var front = engine.Feature(bytes);
        var shot = engine.Feature(tilted.ImEncode(".jpg"));
        Assert.True(front.Found && shot.Found);
        Assert.Equal(10, front.Landmarks!.Length);
        var depth = FaceLiveness.Depth(front.Landmarks, shot.Landmarks);
        Assert.True(depth < FaceCheckSettings.DefaultLiveness, $"depth {depth}");
        Assert.Equal(FaceStatus.NotLive, FaceLiveness.Check(front, shot, FaceCheckSettings.DefaultThreshold, FaceCheckSettings.DefaultLiveness, 0.9).Status);
    }
}

/// <summary>The head-turned shot through SA/CheckFace and SA/SubmitAttendance (the ZED SA and ZED Consultant apps).</summary>
public sealed class FaceLivenessApiTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Assessor = "ZEDAS0001";
    private const string Consultant = "ZEDCC0001";
    private static readonly byte[] Reference = OpenCvFaceMatcher.ToBytes(Enumerable.Repeat(1f, OpenCvFaceMatcher.FeatureLength).ToArray());
    private static readonly byte[] TurnedJpeg = [.. AssessorTestHost.Jpeg, 0x00, 0x01];

    private readonly FakeFaceMatcher _matcher = new();
    private readonly FakeMainSettings _settings = new();
    private readonly List<IDisposable> _owned = [];
    private float[] _turnedLandmarks = FaceLivenessTests.Seen(20);

    public FaceLivenessApiTests() =>
        _matcher.Features = image => new FaceFeatureResult(Reference, null,
            image.AsSpan().SequenceEqual(TurnedJpeg) ? _turnedLandmarks : FaceLivenessTests.Seen(0));

    public void Dispose()
    {
        for (var i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
    }

    private (HttpClient Client, WebApplicationFactory<Program> Factory, FakeSql Fake) Host(bool consultancy, bool requireTurned = false)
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
        var factory = host.WithWebHostBuilder(b => (requireTurned ? b.UseSetting("Faces:RequireTurnedPhoto", "true") : b).ConfigureTestServices(s =>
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

    private static MultipartFormDataContent Form(string saId, bool turned, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(saId), "saId" }, { new StringContent(Zed), "zedId" }, { new StringContent("Silver"), "certificationType" },
        };
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        var file = new ByteArrayContent(AssessorTestHost.Jpeg);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/*");
        form.Add(file, "files", "att1.jpg");
        if (turned)
        {
            var second = new ByteArrayContent(TurnedJpeg);
            second.Headers.ContentType = new MediaTypeHeaderValue("image/*");
            form.Add(second, "turned", "att1-turned.jpg");
        }
        return form;
    }

    private static async Task<JsonElement> Post((HttpClient Client, WebApplicationFactory<Program> Factory, FakeSql Fake) h, string path, string saId,
        MultipartFormDataContent form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        request.Headers.Add(AppTokens.Header, await h.Factory.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, saId, null));
        var r = await h.Client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    [Theory]
    [InlineData(false, Assessor, FacePunch.AssessorTable)]
    [InlineData(true, Consultant, FacePunch.ConsultantTable)]
    public async Task A_flat_picture_is_asked_again_and_its_punch_is_flagged_Not_live(bool consultancy, string user, string table)
    {
        var h = Host(consultancy);
        // A live turn: the check matches.
        var live = await Post(h, "/SA/CheckFace", user, Form(user, turned: true, ("attempt", "1")));
        Assert.Equal("Match", live.GetProperty("faceStatus").GetString());
        Assert.False(live.GetProperty("retake").GetBoolean());

        // The picture on a screen: the "turned" shot is the same flat picture moved.
        _turnedLandmarks = FaceLivenessTests.Seen(0);
        var flat = await Post(h, "/SA/CheckFace", user, Form(user, turned: true, ("attempt", "1")));
        Assert.Equal("NotLive", flat.GetProperty("faceStatus").GetString());
        Assert.True(flat.GetProperty("retake").GetBoolean());

        // After the Admin's selfies the punch goes through, flagged for the Admin (never refused).
        var punch = await Post(h, "/SA/SubmitAttendance", user, Form(user, turned: true, ("attendanceType", "LOGIN"),
            ("selfieMetadata", """{"photoId":"att1","latitude":"1","longitude":"2","timeStamp":"t"}"""), ("faceAttempts", "3")));
        Assert.Equal("1", punch.GetProperty("status").GetString());
        var update = h.Fake.Calls.Last(c => c.Name.StartsWith("UPDATE dbo." + table + " SET FaceStatus", StringComparison.Ordinal));
        Assert.Equal("NotLive", FakeSql.Arg(update.Args, "FaceStatus"));
    }

    [Fact]
    public async Task An_older_app_without_the_second_shot_is_checked_as_before()
    {
        var h = Host(consultancy: true);
        _matcher.Next = new(FaceStatus.Match, 0.8);
        var e = await Post(h, "/SA/CheckFace", Consultant, Form(Consultant, turned: false, ("attempt", "1")));
        Assert.Equal("Match", e.GetProperty("faceStatus").GetString());
        Assert.Single(_matcher.Calls);
    }

    /// <summary>2026-12-19 (security audit M-02): with Faces:RequireTurnedPhoto a selfie without the second shot is not taken as live.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_RequireTurnedPhoto_a_match_without_the_second_shot_is_Not_live(bool consultancy)
    {
        var user = consultancy ? Consultant : Assessor;
        var h = Host(consultancy, requireTurned: true);
        _matcher.Next = new(FaceStatus.Match, 0.8);
        var e = await Post(h, "/SA/CheckFace", user, Form(user, turned: false, ("attempt", "1")));
        Assert.Equal("NotLive", e.GetProperty("faceStatus").GetString());
        Assert.True(e.GetProperty("retake").GetBoolean());
        // With the second shot the live check runs as before.
        Assert.Equal("Match", (await Post(h, "/SA/CheckFace", user, Form(user, turned: true, ("attempt", "1")))).GetProperty("faceStatus").GetString());
    }

    [Fact]
    public async Task The_Admins_liveness_minimum_is_used()
    {
        var h = Host(consultancy: false);
        _turnedLandmarks = FaceLivenessTests.Seen(15);
        Assert.Equal("Match", (await Post(h, "/SA/CheckFace", Assessor, Form(Assessor, turned: true, ("attempt", "1")))).GetProperty("faceStatus").GetString());
        _settings.Values[FaceCheckSettings.LivenessKey] = "0.35";
        Assert.Equal("NotLive", (await Post(h, "/SA/CheckFace", Assessor, Form(Assessor, turned: true, ("attempt", "1")))).GetProperty("faceStatus").GetString());
    }
}
