using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Dapper;
using SkiaSharp;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>Shared set-up for the MSME app action tests: a fresh host, request helpers and stage rows.</summary>
public abstract class MsmeAppTestBase : IDisposable
{
    protected const string ZedId = "ZEDMSME000001";
    protected readonly MobileTestHost Host = new();
    private HttpClient? _client;

    protected HttpClient Client => _client ??= Host.CreateClient();

    public void Dispose()
    {
        Host.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>2026-11-27: the rebuilt app's token for the unit, sent with every call (the calls new in V4 need it: TokenRequired).</summary>
    protected async Task UseAppTokenAsync() =>
        Client.DefaultRequestHeaders.Add(AppTokens.Header,
            await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AppTokens>(Host.Services).IssueAsync(MobileApps.Msme, ZedId, ZedId));

    protected async Task<JsonElement> Post(string url, HttpContent content)
    {
        var r = await Client.PostAsync(url, content);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    protected static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    protected static void AssertOk(JsonElement e)
    {
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("errorMessage").ValueKind);
    }

    /// <summary>SP_APP_MSME_STATUS row for one level.</summary>
    protected void Stage(string level, int status, int ncCount = 0, int ncStatus = 0)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 0, ["SilverStatus"] = 0, ["GoldStatus"] = 0,
            [level + "Status"] = status,
            [level + "StatusOfNc"] = ncCount,
        };
        if (ncCount is >= 1 and <= 5) row[$"{level}StatusOfNc{ncCount}"] = ncStatus;
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([row]);
    }

    protected IReadOnlyList<(string Name, object? Args)> CallsTo(string name) =>
        Host.Sql.Calls.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();

    protected object? Args(string name) => Assert.Single(CallsTo(name)).Args;

    /// <summary>The DataTable behind a table-valued parameter, or null when the parameter was left out.</summary>
    protected static DataTable? Tvp(object? args, string name)
    {
        var dp = Assert.IsType<DynamicParameters>(args);
        if (!dp.ParameterNames.Contains(name)) return null;
        var tvp = dp.Get<object>(name);
        return tvp.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(f => f.GetValue(tvp)).OfType<DataTable>().Single();
    }

    protected string StoragePath(params string[] parts) => Path.Combine([Host.StorageRoot, .. parts]);

    /// <summary>No file or folder with this name next to or above the storage root (where a ../ name would land).</summary>
    protected void AssertNothingOutside(string name)
    {
        for (var dir = Path.GetDirectoryName(Host.StorageRoot); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            Assert.False(File.Exists(Path.Combine(dir, name)), $"{name} written to {dir}");
            Assert.False(Directory.Exists(Path.Combine(dir, name)), $"{name} created in {dir}");
            if (Path.GetPathRoot(dir) == dir) break;
        }
    }

    protected static byte[] Png()
    {
        using var bmp = new SKBitmap(2, 2);
        bmp.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    protected static string PngBase64 => Convert.ToBase64String(Png());

    protected static ByteArrayContent FilePart(byte[] bytes, string contentType = "image/png")
    {
        var c = new ByteArrayContent(bytes);
        c.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return c;
    }

    protected static bool IsPdf(string path) => File.Exists(path) && Encoding.ASCII.GetString(File.ReadAllBytes(path).AsSpan(0, 4)) == "%PDF";
}

/// <summary>A database error as the procedures raise it on purpose (marker written into a bit column).</summary>
public sealed class MsmeAppDbException(string message) : DbException(message);

public sealed class MsmeAppAccountTests : MsmeAppTestBase
{
    private const string OldPassword = "Old#Pass1";
    private const string NewPassword = "New#Pass12";

    private void UserRow(int roleId = 5) =>
        Host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = _ => FakeSql.Sets(
            [new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["UserId"] = ZedId, ["Password"] = OldPassword, ["RoleId"] = roleId, ["Email"] = "unit@example.com", ["UserName"] = "Acme Pvt Ltd",
            }]);

    private Task<JsonElement> ChangePassword(string oldPassword, string newPassword) =>
        Post("/Msme/ChangePassword", Json($$"""{"userName":"{{ZedId}}","oldPassword":"{{oldPassword}}","newPassword":"{{newPassword}}"}"""));

    [Fact]
    public async Task ChangePassword_updates_the_password_and_mails_a_notice_without_any_password()
    {
        UserRow();
        var e = await ChangePassword(OldPassword, NewPassword);
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal("", e.GetProperty("errorMessage").GetString());

        var update = Assert.Single(Host.Sql.Calls, c => c.Name.StartsWith("UPDATE Users SET Password", StringComparison.Ordinal));
        Assert.Equal(NewPassword, FakeSql.Arg(update.Args, "NewPassword"));
        Assert.Equal(ZedId, FakeSql.Arg(update.Args, "UserId"));

        var mail = Assert.Single(Host.Email.Sent);
        Assert.Equal("unit@example.com", mail.To);
        Assert.Equal("New Login Details - " + ZedId, mail.Subject);
        Assert.Contains("Acme Pvt Ltd", mail.HtmlBody);
        Assert.DoesNotContain(NewPassword, mail.HtmlBody);
        Assert.DoesNotContain(OldPassword, mail.HtmlBody);

        // In the applicant's change history, without the passwords.
        var edit = Assert.Single(Host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO ZEDCS_V2_LIVE.dbo.V4MsmeEditHistory", StringComparison.Ordinal));
        Assert.Equal(ZedId, FakeSql.Arg(edit.Args, "ZedId"));
        Assert.Equal("Mobile", FakeSql.Arg(edit.Args, "Channel"));
        Assert.Equal("App: password changed", FakeSql.Arg(edit.Args, "Action"));
        Assert.Equal("Success", FakeSql.Arg(edit.Args, "Result"));
        Assert.DoesNotContain(NewPassword, FakeSql.Arg(edit.Args, "Data"));
        Assert.DoesNotContain(OldPassword, FakeSql.Arg(edit.Args, "Data"));
    }

    [Fact]
    public async Task ChangePassword_refuses_a_wrong_old_password_a_master_password_and_other_roles()
    {
        UserRow();
        AssertFail(await ChangePassword("wrong", NewPassword), "Invalid Old Password.");
        // The user row comes back for any password; a procedure-style master password does not match it.
        AssertFail(await ChangePassword("MASTER#123", NewPassword), "Invalid Old Password.");
        UserRow(roleId: 3);
        AssertFail(await ChangePassword(OldPassword, NewPassword), "Invalid Old Password.");
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name.StartsWith("UPDATE", StringComparison.Ordinal));
        Assert.Empty(Host.Email.Sent);
    }

    [Fact]
    public async Task ChangePassword_applies_the_password_policy()
    {
        UserRow();
        var e = await ChangePassword(OldPassword, "weak");
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Contains("8 to 50 characters", e.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name.StartsWith("UPDATE", StringComparison.Ordinal));
    }

    /// <summary>2026-12-29 (the user's rule 43).</summary>
    [Theory]
    [InlineData("Ab1#xyz")]              // 7 characters
    [InlineData("new#pass12")]           // no capital letter
    [InlineData("NEW#PASS12")]           // no small letter
    [InlineData("New#Password")]         // no number
    [InlineData("NewPass123")]           // no special character
    public async Task ChangePassword_refuses_a_weak_password(string weak)
    {
        UserRow();
        var e = await ChangePassword(OldPassword, weak);
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.StartsWith("Password must ", e.GetProperty("errorMessage").GetString());
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name.StartsWith("UPDATE", StringComparison.Ordinal));
        Assert.Empty(Host.Email.Sent);
    }

    [Fact]
    public async Task ChangePassword_locks_after_five_wrong_old_passwords()
    {
        UserRow();
        for (var i = 0; i < 5; i++) await ChangePassword("wrong", NewPassword);
        var e = await ChangePassword(OldPassword, NewPassword);
        Assert.Contains("Too many failed attempts", e.GetProperty("errorMessage").GetString());
    }

    private Zed.TestSupport.FakeStaffResets ResetProcs()
    {
        var resets = new Zed.TestSupport.FakeStaffResets().Attach(Host.Sql.Procs);
        resets.Users[ZedId] = new Zed.TestSupport.FakeStaffResets.User(ZedId, 5, true, "pledge@example.com", "Acme Pvt Ltd");
        return resets;
    }

    private Task<JsonElement> Reset(string user) =>
        Post("/Msme/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string> { ["userName"] = user }));

    private static async Task Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), "condition not met within 5 seconds");
    }

    [Fact]
    public async Task ResetPassword_mails_a_portal_link_with_a_hashed_single_use_token()
    {
        Host.Settings["Portal:PublicBaseUrl"] = "https://portal.example.test/";
        var resets = ResetProcs();
        var e = await Reset(ZedId);
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal("A Reset link has been sent your Registered Email ID.", e.GetProperty("errorMessage").GetString());

        await Eventually(() => Host.Email.Sent.Count == 1);
        var mail = Assert.Single(Host.Email.Sent);
        Assert.Equal("pledge@example.com", mail.To);
        Assert.Equal("MSME Reset Password Details - " + ZedId, mail.Subject);
        var token = System.Text.RegularExpressions.Regex.Match(mail.HtmlBody, "msme/reset-password#token=([A-Za-z0-9_-]{43})").Groups[1].Value;
        Assert.Equal(43, token.Length);
        Assert.Contains("60 minutes", mail.HtmlBody);
        // Only the hash is stored; the legacy clear-text procedures are not used.
        var row = Assert.Single(resets.Rows);
        Assert.Equal(Zed.Core.Security.PasswordResetTokens.Hash(token), row.TokenHash);
        Assert.Empty(CallsTo("SP_MSME_PWD_UPDATE_TOKEN"));
    }

    [Fact]
    public async Task ResetPassword_answers_the_same_for_unknown_and_inactive_zed_ids()
    {
        var resets = ResetProcs();
        resets.Users["ZEDMSME000002"] = new Zed.TestSupport.FakeStaffResets.User("ZEDMSME000002", 5, false, "x@example.com", "Blocked Unit");
        foreach (var id in new[] { "ZEDMSME999999", "ZEDMSME000002" })
        {
            var e = await Reset(id);
            Assert.Equal("1", e.GetProperty("status").GetString());
            Assert.Equal("A Reset link has been sent your Registered Email ID.", e.GetProperty("errorMessage").GetString());
        }
        await Eventually(() => CallsTo("SP_V4_MSME_RESET_ACCOUNT").Count == 2);
        await Task.Delay(200);
        Assert.Empty(resets.Rows);
        Assert.Empty(Host.Email.Sent);
    }

    [Fact]
    public async Task ResetPassword_is_limited_per_user_name_and_per_hour_in_the_database()
    {
        var resets = ResetProcs();
        for (var i = 0; i < 5; i++) Assert.Equal("1", (await Reset(ZedId)).GetProperty("status").GetString());
        var throttled = await Reset(ZedId);
        Assert.Equal("0", throttled.GetProperty("status").GetString());
        Assert.Contains("15 minutes", throttled.GetProperty("errorMessage").GetString());

        // Five requests reached the background; the database allows three links an hour.
        await Eventually(() => CallsTo("SP_V4_STAFF_RESET_CREATE").Count == 5);
        await Eventually(() => Host.Email.Sent.Count == 3);
        await Task.Delay(200);
        Assert.Equal(3, Host.Email.Sent.Count);
        Assert.Equal(3, resets.Rows.Count);
    }

    [Fact]
    public async Task GetMsmeStatus_returns_the_button_states_with_remote_and_surveillance_fields()
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 3, ["SilverStatus"] = 2, ["GoldStatus"] = 0, ["SilverStatusOfNc"] = 1, ["SilverStatusOfNc1"] = 1,
            ["SilverRemoteStatus"] = 1, ["SilverSurveillanceStatus"] = 2, ["SilverSurveillanceDate"] = "10/20/2026 10:00:00 AM",
            ["Nc1StatusTextSilver"] = "NC 1 raised", ["LatestCertification"] = "Bronze", ["IsCouponUsed"] = true, ["FinancialAssistanceStatus"] = 1,
        }]);
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(3, e.GetProperty("BronzeStatus").GetInt32());
        var silver = e.GetProperty("silver");
        Assert.Equal(2, silver.GetProperty("status").GetInt32());
        Assert.Equal(1, silver.GetProperty("nc1Status").GetInt32());
        Assert.Equal("NC 1 raised", silver.GetProperty("nc1StatusText").GetString());
        Assert.Equal("1", silver.GetProperty("remoteStatus").GetString());
        Assert.Equal("2", silver.GetProperty("surveillanceStatus").GetString());
        Assert.Equal("10/20/2026 10:00:00 AM", silver.GetProperty("surveillanceDate").GetString());
        Assert.Equal("Bronze", e.GetProperty("latestCertification").GetString());
        Assert.True(e.GetProperty("isCouponUsed").GetBoolean());
        Assert.Equal(1, e.GetProperty("financialAssistanceStatus").GetInt32());
    }

    /// <summary>2026-12-29: the app's Joining Reward card: within 1 year of registration (the anniversary is the last day), or used.</summary>
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(-1, 0, false)]
    [InlineData(-1, 1, true)]
    public async Task GetMsmeStatus_says_whether_the_joining_reward_is_for_the_unit(int anniversaryInDays, int used, bool on)
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?> { ["BronzeStatus"] = 0 }]);
        var registered = Zed.Core.Payments.JoiningRewardSwitch.Today.AddDays(anniversaryInDays).AddYears(-1).ToDateTime(new TimeOnly(23, 30));
        Host.Sql.Queries[Zed.Core.Payments.JoiningRewardSwitch.UnitSql] = _ => [new { RegisteredOn = registered, Used = used }];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        Assert.Equal(on, e.GetProperty("joiningRewardOn").GetBoolean());
    }

    [Theory]
    // A Bronze with a visit (2026-11-15): Silver's scale (2 desktop, 3 visit, 4 certified), Silver's remote status, mode Site.
    [InlineData(2, 4, "Onsite Assessment", false, 2, "0", "Site")]
    [InlineData(2, 9, "Remote Assessment", false, 3, "1", "Site")]
    [InlineData(2, 13, "Remote Assessment", false, 3, "2", "Site")]
    [InlineData(3, 16, "Onsite Assessment", false, 4, "0", "Site")]
    [InlineData(5, 16, "Onsite Assessment", false, 5, "0", "Site")]
    // On the desktop path (certified at the desktop, or a Desktop-only Bronze in progress): Bronze's values, mode Desktop.
    [InlineData(3, 6, null, true, 3, null, "Desktop")]
    [InlineData(2, 4, null, true, 2, null, "Desktop")]
    public async Task GetMsmeStatus_gives_a_Bronze_with_a_visit_the_visit_steps(
        int procedureValue, int certificationStatus, string? mode, bool desktopPath, int expected, string? remote, string expectedMode)
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = procedureValue, ["SilverStatus"] = 0, ["GoldStatus"] = 0, ["BronzeRemoteStatus"] = 0,
        }]);
        Host.Sql.Queries["SELECT TOP (1) ISNULL(c.CertificationStatus, 0) AS CertificationStatus"] = _ =>
            [new { CertificationStatus = certificationStatus, ModeOfAssessment = mode, DesktopPath = desktopPath }];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        var bronze = e.GetProperty("bronze");
        Assert.Equal(expected, bronze.GetProperty("status").GetInt32());
        Assert.Equal(remote ?? "0", bronze.GetProperty("remoteStatus").GetString());
        Assert.Equal(expectedMode, bronze.GetProperty("assessmentMode").GetString());
        // The legacy top-level column stays the procedure's (older apps), and Silver gets no mode.
        Assert.Equal(procedureValue, e.GetProperty("BronzeStatus").GetInt32());
        Assert.False(e.GetProperty("silver").TryGetProperty("assessmentMode", out _));
    }

    /// <summary>2026-12-29 (rule 33): the Remote Assessment step of every level whose case is remote (the procedure knew Silver only).</summary>
    [Theory]
    [InlineData("Remote Assessment", 8, "0")]
    [InlineData("Remote Assessment", 9, "1")]
    [InlineData("Remote Assessment", 13, "2")]
    [InlineData("Onsite Assessment", 9, "0")]
    [InlineData(null, 5, "0")]
    public async Task GetMsmeStatus_gives_every_level_its_remote_step(string? mode, int certificationStatus, string expected)
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 0, ["SilverStatus"] = 3, ["GoldStatus"] = 3, ["BronzeRemoteStatus"] = 0, ["SilverRemoteStatus"] = 0, ["GoldRemoteStatus"] = 0,
        }]);
        Host.Sql.Queries["SELECT CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX')"] = _ => [new
        {
            ZEDXStatus = 3, ZEDXStatusOfNc = 0, ZEDXStatusOfNc1 = 0, ZEDXStatusOfNc2 = 0, ZEDXStatusOfNc3 = 0, ZEDXStatusOfNc4 = 0,
            ZEDXStatusOfNc5 = 0, ZEDXSelfieStatus = 0,
        }];
        Host.Sql.Queries["SELECT r.Certification, r.CertificationStatus, r.ModeOfAssessment FROM"] = _ => new[] { "Silver", "Gold", "ZEDX" }
            .Select(c => (object)new { Certification = c, CertificationStatus = certificationStatus, ModeOfAssessment = mode }).ToArray();
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        foreach (var level in new[] { "silver", "gold", "zedx" })
        {
            var remote = e.GetProperty(level).TryGetProperty("remoteStatus", out var v) ? v.GetString() : null;
            Assert.Equal(expected, string.IsNullOrEmpty(remote) ? "0" : remote);
        }
        Assert.Equal("0", e.GetProperty("bronze").GetProperty("remoteStatus").GetString());
    }

    [Fact]
    public async Task GetMsmeStatus_leaves_Bronze_as_it_is_without_its_record()
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 1, ["SilverStatus"] = 0, ["GoldStatus"] = 0,
        }]);
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        var bronze = e.GetProperty("bronze");
        Assert.Equal(1, bronze.GetProperty("status").GetInt32());
        Assert.False(bronze.TryGetProperty("assessmentMode", out _));
    }

    [Fact]
    public async Task GetMsmeStatus_gives_each_level_its_cases_own_flow()
    {
        // 2026-12-18 (the user: "Whatever admin login said, you have to follow that"): the card lists the case's steps.
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 2, ["SilverStatus"] = 4, ["GoldStatus"] = 0,
        }]);
        Host.Sql.Queries["SELECT f.Certification, f.AssessmentFlow, f.CertificateStatus FROM ("] = _ =>
        [
            new { Certification = "Bronze", AssessmentFlow = "DesktopOnsite", CertificateStatus = (string?)"UPGRADED" },
            new { Certification = "Silver", AssessmentFlow = "desktop", CertificateStatus = (string?)"EXPIRED" },
            new { Certification = "Gold", AssessmentFlow = (string?)null, CertificateStatus = (string?)null },
        ];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));

        Assert.Equal("DesktopOnsite", e.GetProperty("bronze").GetProperty("assessmentFlow").GetString());
        Assert.Equal("Desktop", e.GetProperty("silver").GetProperty("assessmentFlow").GetString());
        Assert.False(e.GetProperty("gold").TryGetProperty("assessmentFlow", out _));
        // 2026-12-29 (the user's rule 31): the certificate's status, left out while the level is not certified.
        Assert.Equal("UPGRADED", e.GetProperty("bronze").GetProperty("certificateStatus").GetString());
        Assert.Equal("EXPIRED", e.GetProperty("silver").GetProperty("certificateStatus").GetString());
        Assert.False(e.GetProperty("gold").TryGetProperty("certificateStatus", out _));
        // The scale stays the procedure's.
        Assert.Equal(4, e.GetProperty("silver").GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task GetMsmeStatus_says_invalid_ZED_ID_when_the_unit_does_not_exist()
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?> { ["BronzeStatus"] = DBNull.Value }]);
        AssertFail(await Post("/Msme/GetMsmeStatus", Json("""{"userName":"ZEDMSME999999"}""")), "Invalid ZED ID.");
    }

    [Fact]
    public async Task GetMyDocuments_returns_the_named_tables_as_text()
    {
        Host.Sql.Procs["SP_MSME_GET_MY_DOCUMENTS"] = _ => FakeSql.Sets(
            [new { ZedId, DocumentName = "Guideline", DocumentPath = "https://x/g.pdf", OrderNo = 1 }],
            [new { ZedId, Pledge = "https://x/Pledge.pdf", Bronze = (string?)null }],
            [new { ZedId, BronzeReceipt = "https://x/r.pdf" }],
            [new Dictionary<string, object?> { ["TadaInvoiceNo"] = "INV1", ["Password"] = "secret" }]);
        var r = await Client.PostAsync("/Msme/GetMyDocuments", Json($$"""{"zedId":"{{ZedId}}"}"""));
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        // 2026-12-03: the Certification Requirements PDF of each open level first (the procedure's guidelines after them).
        var guidelines = e.GetProperty("Guidelines").EnumerateArray().ToList();
        Assert.Equal("Guideline", guidelines.Last().GetProperty("DocumentName").GetString());
        Assert.Equal("Requirements/Bronze.pdf", guidelines[0].GetProperty("DocumentPath").GetString());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("Certificates")[0].GetProperty("Bronze").ValueKind);
        Assert.Equal("https://x/r.pdf", e.GetProperty("PaymentReceipts")[0].GetProperty("BronzeReceipt").GetString());
        Assert.Equal("INV1", e.GetProperty("Table3")[0].GetProperty("TadaInvoiceNo").GetString());
        Assert.False(e.GetProperty("Table3")[0].TryGetProperty("Password", out _));
    }
    /// <summary>
    /// 2026-12-03 ("We are not able to download PDF file"): the app's Open PDF (built before this date) opens the first guideline
    /// named "standard" or "model", so the level the unit is working towards comes first; later builds pick theirs by Level.
    /// </summary>
    [Fact]
    public async Task GetMyDocuments_lists_the_requirements_PDF_of_the_level_the_unit_works_towards_first()
    {
        Host.Sql.Procs["SP_MSME_GET_MY_DOCUMENTS"] = _ => FakeSql.Sets(
            [new { ZedId, DocumentName = "ZED Model and Standard", DocumentPath = "https://x/g.pdf", OrderNo = 1 }], [], [], []);
        Host.Sql.Queries[Zed.Core.Content.RequirementPdfs.CertifiedSql] = _ =>
            [new { Certification = "Bronze", Certified = true }, new { Certification = "Silver", Certified = false }];
        var r = await Client.PostAsync("/Msme/GetMyDocuments", Json($$"""{"zedId":"{{ZedId}}"}"""));
        var guidelines = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("Guidelines").EnumerateArray().ToList();
        var first = guidelines[0];
        Assert.Equal(("Requirements/Silver.pdf", "Silver"), (first.GetProperty("DocumentPath").GetString(), first.GetProperty("Level").GetString()));
        Assert.Matches("(?i)standard|model", first.GetProperty("DocumentName").GetString());
        Assert.Equal("ZED Standard - ZED Silver Certification Requirements", first.GetProperty("DocumentName").GetString());
        Assert.Contains(guidelines, g => g.GetProperty("DocumentPath").GetString() == "Requirements/Bronze.pdf");
        Assert.Equal("ZED Model and Standard", guidelines[^1].GetProperty("DocumentName").GetString());
    }

    [Fact]
    public async Task GetMyDocuments_adds_the_ZED_X_certificate_once_certified()
    {
        Host.Sql.Procs["SP_MSME_GET_MY_DOCUMENTS"] = _ => FakeSql.Sets(
            [],
            [new Dictionary<string, object?> { ["ZedId"] = ZedId, ["Pledge"] = "https://x/Pledge.pdf", ["Bronze"] = null }],
            [],
            []);
        Host.Sql.Queries["SELECT CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX')"] = _ => [new
        {
            ZEDXStatus = 4, ZEDXStatusOfNc = 0, ZEDXStatusOfNc1 = 0, ZEDXStatusOfNc2 = 0, ZEDXStatusOfNc3 = 0, ZEDXStatusOfNc4 = 0,
            ZEDXStatusOfNc5 = 0, ZEDXSelfieStatus = 0, ZEDXCertificatePath = $"Certificates/SA/{ZedId}/ZEDX.pdf",
        }];
        var r = await Client.PostAsync("/Msme/GetMyDocuments", Json($$"""{"zedId":"{{ZedId}}"}"""));
        var e = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal($"Certificates/SA/{ZedId}/ZEDX.pdf", e.GetProperty("Certificates")[0].GetProperty("ZEDX").GetString());
    }

    [Fact]
    public async Task GetMsmeStatus_answers_ZED_X_next_to_the_three_levels()
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 0, ["SilverStatus"] = 0, ["GoldStatus"] = 0,
        }]);
        Host.Sql.Queries["SELECT CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX')"] = _ => [new
        {
            ZEDXStatus = 2, ZEDXStatusOfNc = 0, ZEDXStatusOfNc1 = 0, ZEDXStatusOfNc2 = 0, ZEDXStatusOfNc3 = 0, ZEDXStatusOfNc4 = 0,
            ZEDXStatusOfNc5 = 0, ZEDXSelfieStatus = 0,
        }];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        Assert.Equal(2, e.GetProperty("zedx").GetProperty("status").GetInt32());
        // Not certified: no certificate (the legacy JSON writes a missing text as "").
        var certificate = e.GetProperty("zedx").GetProperty("certificate");
        Assert.True(certificate.ValueKind == JsonValueKind.Null || certificate.GetString() == "");
    }

    [Fact]
    public async Task GetMsmeStatus_gives_a_ZED_X_desktop_case_its_own_mode_and_desktop_scale()
    {
        // 2026-12-18 (Admin review, F3): by the case's flow, not ZED-X's fixed Gold scale.
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 0, ["SilverStatus"] = 0, ["GoldStatus"] = 0,
        }]);
        Host.Sql.Queries["SELECT CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX')"] = _ => [new
        {
            ZEDXStatus = 3, ZEDXStatusOfNc = 0, ZEDXStatusOfNc1 = 0, ZEDXStatusOfNc2 = 0, ZEDXStatusOfNc3 = 0, ZEDXStatusOfNc4 = 0,
            ZEDXStatusOfNc5 = 0, ZEDXSelfieStatus = 0, ZEDXCertificatePath = $"Certificates/DA/{ZedId}/ZEDX.pdf", ZEDXAssessmentMode = "Desktop",
        }];
        var zedx = (await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""))).GetProperty("zedx");
        Assert.Equal("Desktop", zedx.GetProperty("assessmentMode").GetString());
        Assert.Equal(3, zedx.GetProperty("status").GetInt32());
        Assert.Equal($"Certificates/DA/{ZedId}/ZEDX.pdf", zedx.GetProperty("certificate").GetString());
        var sql = Host.Sql.Calls.Select(c => c.Name).Single(q => q.Contains("AS ZEDXStatus"));
        Assert.Contains("'Certificates/DA/' + m.ZedId + '/ZEDX.pdf'", sql);
        Assert.Contains("AS ZEDXAssessmentMode", sql);
    }

    [Fact]
    public async Task ChangePassword_records_the_hash_and_after_the_old_sites_stores_a_random_value()
    {
        var passwords = new global::Zed.TestSupport.FakePasswords().Attach(Host.Sql.Procs);
        UserRow();
        Assert.Equal("1", (await ChangePassword(OldPassword, NewPassword)).GetProperty("status").GetString());
        Assert.True(passwords.HashMatches(ZedId, NewPassword));
        Assert.Equal(NewPassword, FakeSql.Arg(Host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET Password", StringComparison.Ordinal)).Args, "NewPassword"));

        // HashOnly: the old password is checked against the hash (the row now holds a random value).
        global::Zed.TestSupport.FakePasswords.SetMode(Host.Services, global::Zed.Core.Security.PasswordMode.HashOnly);
        Host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = _ => FakeSql.Sets(
            [new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["UserId"] = ZedId, ["Password"] = global::Zed.Core.Security.PasswordStore.NewReplacement(), ["RoleId"] = 5, ["Email"] = "unit@example.com", ["UserName"] = "Acme Pvt Ltd",
            }]);
        AssertFail(await ChangePassword(OldPassword, "Third#Pass3"), "Invalid Old Password.");
        Assert.Equal("1", (await ChangePassword(NewPassword, "Third#Pass3")).GetProperty("status").GetString());
        Assert.True(global::Zed.Core.Security.PasswordStore.IsReplacement(FakeSql.Arg(Host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET Password", StringComparison.Ordinal)).Args, "NewPassword")));
        Assert.True(passwords.HashMatches(ZedId, "Third#Pass3"));
    }
}
