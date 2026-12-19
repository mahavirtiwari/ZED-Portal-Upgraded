using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Zed.Core.Faces;
using Zed.Core.Mobile;
using Zed.Portal.Features.Staff.Settings;
using Zed.Portal.Features.Staff.SiteReview;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-04 (the user): the portal side of the punch selfie face check: Admin → Face Check (threshold, selfies per punch), the
/// registered photo of an assessor (uploaded on the form, one face, its feature stored and copied to surveillance), and the face
/// check of each punch on the attendance for the Admin and the Master Admin.
/// </summary>
public sealed class FaceCheckPortalTests : IDisposable
{
    private readonly TestHost _host = new();

    public FaceCheckPortalTests()
    {
        UsersMastersLogin.Setup(_host);
        // 2026-12-19 (security review L-07): the photo endpoints take only an assessor (here ZEDAS0001 of AGENCY1).
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") is "ZEDAS0001" or "ZEDAS1"
            ? FakeSql.Sets([new { UserId = FakeSql.Arg(args, "UserId"), UserName = "Asha", RoleId = 3, IsActive = true, CreatedBy = "AGENCY1" }], [], [], [])
            : FakeSql.Sets([]);
    }

    public void Dispose() => _host.Dispose();

    private static byte[] Asset(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "FaceAssets", name));

    private static MultipartFormDataContent Upload(byte[] bytes, string name, string type)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { file, "file", name } };
    }

    // ---------------------------------------------------------------- Admin → Face Check

    /// <summary>
    /// 2026-12-10 (zedv3 server log: an agency sub-user "refused: GET /api/staff/face-photos/{id}/info"): the reference photo the
    /// assessor / consultant form shows comes with the users screens the sub-user was given, on every portal.
    /// </summary>
    [Fact]
    public void Sub_users_with_the_users_screens_read_the_reference_photo()
    {
        foreach (var system in new[] { Zed.Core.Http.PortalSystem.Main, Zed.Core.Http.PortalSystem.Consultancy, Zed.Core.Http.PortalSystem.Surveillance })
        {
            Assert.True(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions.Covers(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions
                .For((int)Zed.Core.Security.UserRole.Agency, [], system).Where(p => p.Key == "assessors"), "/api/staff/face-photos/ZEDAS1/info"));
            Assert.True(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions.Covers(Zed.Portal.Features.Staff.SubUsers.SubUserPermissions
                .For((int)Zed.Core.Security.UserRole.MasterAdmin, [], system).Where(p => p.Key == "users"), "/api/staff/face-photos/ZEDAS1/info"));
        }
    }

    [Fact]
    public async Task Only_the_Admin_sets_the_threshold_and_the_selfies_per_punch_within_their_ranges()
    {
        foreach (var user in new[] { "MASTER1", "AGENCY1" })
        {
            var other = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.5, attempts = 2 })).StatusCode);
        }
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var current = (await admin.GetFromJsonAsync<FaceCheckSettingsController.FaceCheckSettingsResponse>("/api/staff/settings/face-check"))!;
        Assert.Equal((0.363, 3, 0.2, 0.9, 1, 5), (current.Threshold, current.Attempts, current.MinThreshold, current.MaxThreshold, current.MinAttempts, current.MaxAttempts));

        Assert.StartsWith("Please enter a match threshold from 0.20 to 0.90",
            await (await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.95, attempts = 2 })).ProblemTitle());
        Assert.StartsWith("Please enter the selfies allowed per punch, from 1 to 5",
            await (await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.4, attempts = 6 })).ProblemTitle());
        // 2026-12-13 (Admin audit follow-up): the sign-in's own MERGE (Dashboards.TypeAccess) is not the page's. A selfie count that is not whole gets the same message (it was a binding error).
        Assert.Equal("Please enter the selfies allowed per punch, from 1 to 5.",
            await (await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.4, attempts = 2.5 })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey")!.StartsWith("FaceCheck."));

        var saved = await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.4567, attempts = 2.0 });
        saved.EnsureSuccessStatusCode();
        // The page shows what was stored: the threshold rounded to 3 decimals.
        var answer = (await saved.Content.ReadFromJsonAsync<FaceCheckSettingsController.FaceCheckSaved>())!;
        Assert.Equal(("Face check settings saved.", 0.457, 2), (answer.Message, answer.Threshold, answer.Attempts));
        var merges = _host.Sql.Calls.Where(c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey")!.StartsWith("FaceCheck.")).ToList();
        Assert.Equal(2, merges.Count);
        Assert.Equal((FaceCheckSettings.ThresholdKey, "0.457"), (FakeSql.Arg(merges[0].Args, "SettingKey"), FakeSql.Arg(merges[0].Args, "SettingValue")));
        Assert.Equal((FaceCheckSettings.AttemptsKey, "2"), (FakeSql.Arg(merges[1].Args, "SettingKey"), FakeSql.Arg(merges[1].Args, "SettingValue")));
        // 2026-12-14: left out, the liveness minimum is kept (its default answered).
        Assert.Equal(FaceCheckSettings.DefaultLiveness, answer.Liveness);
    }

    [Fact]
    public async Task The_Admin_sets_the_liveness_minimum_of_the_head_turned_selfie()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var current = (await admin.GetFromJsonAsync<FaceCheckSettingsController.FaceCheckSettingsResponse>("/api/staff/settings/face-check"))!;
        Assert.Equal((0.08, 0.08, 0.02, 0.4), (current.Liveness, current.DefaultLiveness, current.MinLiveness, current.MaxLiveness));
        Assert.Equal("Please enter a liveness minimum from 0.02 to 0.40.",
            await (await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.4, attempts = 2, liveness = 0.5 })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey")!.StartsWith("FaceCheck."));

        var saved = await admin.PutAsJsonAsync("/api/staff/settings/face-check", new { threshold = 0.4, attempts = 2, liveness = 0.1234 });
        saved.EnsureSuccessStatusCode();
        Assert.Equal(0.123, (await saved.Content.ReadFromJsonAsync<FaceCheckSettingsController.FaceCheckSaved>())!.Liveness);
        var merge = _host.Sql.Calls.Last(c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == FaceCheckSettings.LivenessKey);
        Assert.Equal("0.123", FakeSql.Arg(merge.Args, "SettingValue"));
    }

    // 2026-12-14 (the user: "Add a minimum app version"): the least version of each app, saved on its own; blank: none.
    [Fact]
    public async Task The_Admin_sets_the_minimum_app_versions_or_leaves_them_blank()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var current = (await admin.GetFromJsonAsync<FaceCheckSettingsController.FaceCheckSettingsResponse>("/api/staff/settings/face-check"))!;
        Assert.Equal(("", ""), (current.AssessorAppMinimum, current.ConsultantAppMinimum));
        Assert.Equal("Please enter a version such as 2.0.790 (numbers with dots), or leave it blank for no minimum.",
            await (await admin.PutAsJsonAsync("/api/staff/settings/face-check/app-versions", new { assessorAppMinimum = "v2.0", consultantAppMinimum = "" })).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "SettingKey")?.StartsWith("MobileApp.") == true);

        var saved = await admin.PutAsJsonAsync("/api/staff/settings/face-check/app-versions", new { assessorAppMinimum = " 2.0.790 ", consultantAppMinimum = "" });
        saved.EnsureSuccessStatusCode();
        var answer = (await saved.Content.ReadFromJsonAsync<FaceCheckSettingsController.AppVersionsSaved>())!;
        Assert.Equal(("2.0.790", ""), (answer.AssessorAppMinimum, answer.ConsultantAppMinimum));
        var merge = _host.Sql.Calls.Last(c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == AppVersions.AssessorKey);
        Assert.Equal("2.0.790", FakeSql.Arg(merge.Args, "SettingValue"));
        // Blank: the row is removed (no minimum), never stored as a value.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings") && FakeSql.Arg(c.Args, "SettingKey") == AppVersions.ConsultantKey);
        Assert.Contains(_host.Sql.Calls, c => FakeSql.Arg(c.Args, "SettingKey") == AppVersions.ConsultantKey);
    }

    // ---------------------------------------------------------------- the registered photo

    [Fact]
    public async Task The_Master_Admin_uploads_a_photo_with_one_face_its_feature_is_stored_and_copied_to_surveillance()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = await master.PutAsync("/api/staff/face-photos/ZEDAS0001", Upload(Asset("synth0.png"), "me.png", "image/png"));
        r.EnsureSuccessStatusCode();
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "FacePhotos", "Main", "ZEDAS0001.jpg")));
        var save = Assert.Single(_host.Sql.Calls, c => c.Name == FacePhotos.SaveSql);
        Assert.Equal("FacePhotos/Main/ZEDAS0001.jpg", FakeSql.Arg(save.Args, "FacePhotoPath"));
        Assert.Equal(OpenCvFaceMatcher.FeatureLength * 4, ((byte[])save.Args!.GetType().GetProperty("FaceFeature")!.GetValue(save.Args)!).Length);
        Assert.Single(_host.Sql.Calls, c => c.Name == FacePhotos.CopyToSurveillanceSql);
    }

    [Fact]
    public async Task A_registered_photo_cannot_be_replaced_whether_uploaded_or_from_the_training_portal()
    {
        // 2026-12-15 (the user): "Replace photo is not required"; it comes through the API or is uploaded once only.
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        foreach (var (path, source) in new[] { ("FacePhotos/Main/ZEDAS0001.jpg", "Upload"), ("https://training.zed.org.in/professional/x.jpg", "Training") })
        {
            _host.Sql.Queries[FacePhotos.ReadSql] = _ =>
                [new { UserId = "ZEDAS0001", FacePhotoPath = path, FacePhotoSource = source, FacePhotoDate = new DateTime(2026, 12, 4), HasFeature = true }];
            var r = await master.PutAsync("/api/staff/face-photos/ZEDAS0001", Upload(Asset("synth0.png"), "me.png", "image/png"));
            Assert.Equal(StaffFacePhotosController.AlreadyRegisteredMessage, await r.ProblemTitle());
        }
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FacePhotos.SaveSql);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "FacePhotos")));

        // 2026-12-19 (security review L-07): the Admin can replace a wrong photo (set by someone else).
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        (await admin.PutAsync("/api/staff/face-photos/ZEDAS0001", Upload(Asset("synth0.png"), "me.png", "image/png"))).EnsureSuccessStatusCode();
        Assert.Single(_host.Sql.Calls, c => c.Name == FacePhotos.SaveSql);
    }

    [Fact]
    public async Task A_photo_without_a_face_or_not_an_image_is_refused()
    {
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        using var noise = new OpenCvSharp.Mat(400, 400, OpenCvSharp.MatType.CV_8UC3);
        OpenCvSharp.Cv2.Randu(noise, OpenCvSharp.Scalar.All(0), OpenCvSharp.Scalar.All(255));
        var r = await master.PutAsync("/api/staff/face-photos/ZEDAS0001", Upload(noise.ImEncode(".png"), "noise.png", "image/png"));
        Assert.Equal(StaffFacePhotosController.NoFaceMessage, await r.ProblemTitle());
        r = await master.PutAsync("/api/staff/face-photos/ZEDAS0001", Upload("%PDF-1.4 x"u8.ToArray(), "a.pdf", "application/pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == FacePhotos.SaveSql);
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "FacePhotos")));
    }

    [Fact]
    public async Task The_photo_info_gives_the_portal_address_or_the_training_photo()
    {
        _host.Sql.Queries[FacePhotos.ReadSql] = _ =>
        [
            new { UserId = "ZEDAS0001", FacePhotoPath = "FacePhotos/Main/ZEDAS0001.jpg", FacePhotoSource = "Upload", FacePhotoDate = new DateTime(2026, 12, 4), HasFeature = true },
        ];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var info = (await master.GetFromJsonAsync<StaffFacePhotosController.PhotoInfo>("/api/staff/face-photos/ZEDAS0001/info"))!;
        Assert.StartsWith("/api/staff/face-photos/ZEDAS0001?v=", info.Url);
        Assert.Equal("Upload", info.Source);
        Assert.Equal(HttpStatusCode.NotFound, (await master.GetAsync("/api/staff/face-photos/..%2Fx/info")).StatusCode);

        Assert.Equal("https://training.zed.org.in/professional/x.jpg", FacePhotos.Url(new FacePhotos.PhotoRow
        {
            UserId = "A", FacePhotoPath = "https://training.zed.org.in/professional/x.jpg", FacePhotoSource = "Training", HasFeature = true,
        }));
        // A training photo without a usable face is not shown as the reference; any other address is never served.
        Assert.Null(FacePhotos.Url(new FacePhotos.PhotoRow { UserId = "A", FacePhotoPath = "https://training.zed.org.in/p.jpg", HasFeature = false }));
        Assert.Null(FacePhotos.Url(new FacePhotos.PhotoRow { UserId = "A", FacePhotoPath = "https://evil.test/p.jpg", HasFeature = true }));
    }

    [Fact]
    public void Only_the_Admin_and_the_Master_Admin_review_the_face_check() =>
        Assert.Equal([true, true, false, false, false], new[] { 1, 7, 2, 3, 10 }.Select(FacePhotos.Reviews));

    // ---------------------------------------------------------------- the attendance

    [Fact]
    public void The_attendance_rows_carry_each_selfies_face_check_only_when_asked()
    {
        SiteAttendance.Punch P(string type, string stamp, string photo, string? status, decimal? score, int? attempts) => new()
        {
            ConsultantId = "SA1", AssessorName = "R Sharma", AttendanceType = type, Stamp = stamp, PhotoId = photo,
            FaceStatus = status, FaceScore = score, FaceAttempts = attempts,
        };
        var punches = new[] { P("LOGIN", "Dec 04, 2026 9:00 AM", "a", "Mismatch", 0.12m, 3), P("LOGOUT", "Dec 04, 2026 5:00 PM", "b", null, null, null) };
        var allotted = new[] { new Dictionary<string, object?> { ["ConsultantId"] = "SA1", ["AssessorType"] = "Lead Assessor" } };

        var (plain, _) = SiteAttendance.Build(punches, allotted, "ZEDMSME000001", "Silver", "mobileapi");
        Assert.DoesNotContain("LoginFaceStatus", plain[0].Keys);

        var (rows, _) = SiteAttendance.Build(punches, allotted, "ZEDMSME000001", "Silver", "mobileapi", faces: true);
        var row = Assert.Single(rows);
        Assert.Equal(("Mismatch", (decimal?)0.12m, (int?)3), ((string?)row["LoginFaceStatus"], (decimal?)row["LoginFaceScore"], (int?)row["LoginFaceAttempts"]));
        // A punch made before the face check existed has none.
        Assert.Null(row["LogoutFaceStatus"]);
        Assert.Null(row["LogoutFaceScore"]);
        Assert.Null(row["LogoutFaceAttempts"]);
    }
}
