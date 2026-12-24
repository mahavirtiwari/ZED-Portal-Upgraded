using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit.Abstractions;
using Zed.Core.Data;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-24 (the owner: "using different types of keyboard, the storage folder of the case, ZID is superscript, and because of
/// that, all the pictures are visible as thumbnail"): an ID typed with a phone keyboard's look-alike digits, on a real database.
/// SQL Server finds the unit for most of them, so the picture folder must still be the stored ID's.
/// ZED_TEST_SQL = a migrated ZEDCS database (e.g. the local ZEDV4CHK_ZEDCS_V2_LIVE); skipped without it. A unit and an assessor
/// of its own are written and removed again.
/// </summary>
public sealed class IdCharactersDbTests(ITestOutputHelper output)
{
    private const string Unit = "ZEDMSME992501";
    private const string Assessor = "ZEDSA992501";
    private const string Password = "Test#Pass1";
    private const string Jpeg = "/9j/4AAQSkZJRg==";

    private const string Cleanup =
        "DELETE FROM dbo.Meetings WHERE ZedId = @Unit; DELETE FROM dbo.MsmeCertifications WHERE ZedId = @Unit; " +
        "DELETE FROM dbo.MsmeBasicInformation WHERE ZedId = @Unit; DELETE FROM dbo.Msme WHERE ZedId = @Unit; " +
        "DELETE FROM dbo.Users WHERE UserId IN (@Unit, @Assessor);";

    /// <summary>The digits "2" and "5" of an ID as phone keyboards and copied text give them.</summary>
    public static readonly (string Name, Func<string, string> Type)[] Ways =
    [
        ("plain", s => s),
        ("small letters, a space after", s => s.ToLowerInvariant() + " "),
        ("superscript 2", s => s.Replace('2', '\u00B2')),
        ("superscript 5", s => s.Replace('5', '\u2075')),
        ("subscript 2", s => s.Replace('2', '\u2082')),
        ("full-width 2", s => s.Replace('2', '\uFF12')),
        ("full-width letters", s => s.Replace('Z', '\uFF3A')),
        ("circled 2", s => s.Replace('2', '\u2461')),
        ("Devanagari 2", s => s.Replace('2', '\u0968')),
        ("Arabic-Indic 2", s => s.Replace('2', '\u0662')),
        ("bold 2", s => s.Replace("2", "\U0001D7D0")),
        ("zero-width space", s => s.Insert(3, "\u200B")),
        ("zero-width joiner", s => s.Insert(3, "\u200D")),
        ("left-to-right mark", s => "\u200E" + s),
        ("byte order mark", s => "\uFEFF" + s),
        ("no-break space after", s => s + "\u00A0"),
    ];

    [Fact]
    public async Task Pictures_of_a_look_alike_ID_go_to_the_stored_ID_s_folder()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new SqlExecutor(cs);
        var ids = new { Unit, Assessor, Password };
        await db.ExecuteSqlAsync(Cleanup, ids);
        using var host = new MobileTestHost();
        await using var real = host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISqlExecutor>();
            s.AddSingleton<ISqlExecutor>(db);
            s.AddSingleton<IStartupFilter, OwnAddress>();
        }));
        try
        {
            await db.ExecuteSqlAsync(
                "INSERT INTO dbo.Users (UserId, UserName, Password, RoleId, IsActive) VALUES (@Unit, 'Test unit', @Password, 5, 1); " +
                "INSERT INTO dbo.Users (UserId, UserName, Password, RoleId, IsActive, SiteVerification) VALUES (@Assessor, 'Test assessor', @Password, 3, 1, 1); " +
                "INSERT INTO dbo.Msme (ZedId, IsBronzePaymentDone, IsSilverPaymentDone) VALUES (@Unit, 1, 1); " +
                "INSERT INTO dbo.MsmeBasicInformation (ZedId, EnterpriseName) VALUES (@Unit, 'Test unit'); " +
                "INSERT INTO dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, SiteAssessorId, NcCount) VALUES (@Unit, 'Silver', 10, @Assessor, 0); " +
                "INSERT INTO dbo.Meetings (ZedId, CertificationType, AssessorId, MeetingType) VALUES (@Unit, 'Silver', @Assessor, 'Open Meeting');", ids);

            var client = real.CreateClient();
            var wrong = new List<string>();
            foreach (var (name, type) in Ways)
            {
                var unit = type(Unit);
                // The MSME app: sign in, then a product photo of the Bronze application, both with the text the phone typed.
                var login = await Post(client, "/Msme/Login", new { userName = unit, password = Password, version = "9.0.0", deviceInfo = new { deviceId = "d1" } });
                var upload = await Post(client, "/Msme/SubmitPhotos", new { userName = unit, certificationType = "Bronze", photos = new[] { new { photoId = "p1", photo = Jpeg } } });
                Note(name, "MSME", login, upload, Folders(host, "Photos"), wrong);

                // The assessor's app as in the store: the ZED ID and the assessor ID are typed at the sign-in.
                foreach (var (app, assessor) in new[] { ("SA", Assessor), ("SA+ID", type(Assessor)) })
                {
                    login = await Post(client, "/SA/Login", new { assessorId = assessor, zedId = unit, password = Password, version = "9.0.0", deviceInfo = new { deviceId = "d2" } });
                    upload = await Post(client, "/SA/SubmitBasicInfoPhotos", new
                    {
                        saId = assessor, zedId = unit, certificationType = "Silver", photos = new[] { new { photoId = "p1", photo = Jpeg } },
                    }, Text(login, "appToken"));
                    Note(name, app, login, upload, Folders(host, "SaPhotos"), wrong);
                }
            }
            Assert.Empty(wrong);
        }
        finally
        {
            await db.ExecuteSqlAsync(Cleanup, ids);
        }
    }

    /// <summary>Each call from its own address: the sign-ins are limited to 10 a minute per address.</summary>
    private sealed class OwnAddress : IStartupFilter
    {
        private int _calls;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, go) =>
            {
                var n = Interlocked.Increment(ref _calls);
                ctx.Connection.RemoteIpAddress = new IPAddress([10, 1, (byte)(n / 250), (byte)(n % 250 + 1)]);
                return go(ctx);
            });
            next(app);
        };
    }

    private void Note(string way, string app, JsonElement login, JsonElement upload, string[] folders, List<string> wrong)
    {
        var line = $"{app,-6}{way,-30} sign-in {Text(login, "status")} {Text(login, "errorMessage")}  upload {Text(upload, "status")} {Text(upload, "errorMessage")}  folder: " +
                   (folders.Length == 0 ? "-" : string.Join(", ", folders.Select(f => string.Concat(f.Select(c => c is > ' ' and < '\x7f' ? c.ToString() : $"<U+{(int)c:X4}>")))));
        output.WriteLine(line);
        if (Text(login, "status") != "1" || Text(upload, "status") != "1" || !folders.SequenceEqual([Unit], StringComparer.OrdinalIgnoreCase)) wrong.Add(line);
    }

    /// <summary>The unit folders the last calls made (removed again, so that each way of typing starts without any).</summary>
    private static string[] Folders(MobileTestHost host, string root)
    {
        var path = Path.Combine(host.StorageRoot, root);
        if (!Directory.Exists(path)) return [];
        var names = Directory.GetDirectories(path).Select(p => Path.GetFileName(p)).ToArray();
        Directory.Delete(path, recursive: true);
        return names;
    }

    private static async Task<JsonElement> Post(HttpClient client, string url, object body, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (token is { Length: > 0 }) request.Headers.Add(AppTokens.Header, token);
        var r = await client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : null;
}
