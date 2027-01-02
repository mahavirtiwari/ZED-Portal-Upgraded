using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Settings;

namespace Zed.Main.Api.Tests;

/// <summary>2027-01-02 (rule 77): the Admin sets how many photos an evidence takes; a case keeps the numbers of its payment.</summary>
public sealed class EvidencePhotoLimitsTests : IDisposable
{
    private const string Url = "/api/staff/settings/site-tour-sections";
    private readonly TestHost _host = new();

    public EvidencePhotoLimitsTests() => Staff.UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    [Fact]
    public void A_case_goes_by_the_numbers_in_force_when_it_was_paid()
    {
        var changes = EvidencePhotoLimits.Parse("[{\"from\":\"2027-02-01T10:00:00\",\"listed\":8,\"free\":9},{\"from\":\"2027-01-02T10:00:00\",\"listed\":2,\"free\":4}]");
        Assert.Equal(new EvidencePhotoLimits(3, 5), EvidencePhotoLimits.At(changes, new DateTime(2027, 1, 1)));
        Assert.Equal(new EvidencePhotoLimits(2, 4), EvidencePhotoLimits.At(changes, new DateTime(2027, 1, 2, 10, 0, 0)));
        Assert.Equal(new EvidencePhotoLimits(8, 9), EvidencePhotoLimits.At(changes, new DateTime(2027, 3, 1)));
        Assert.Equal(new EvidencePhotoLimits(8, 9), EvidencePhotoLimits.At(changes, null));
        Assert.Equal(EvidencePhotoLimits.Standard, EvidencePhotoLimits.At(EvidencePhotoLimits.Parse("not json"), null));
        Assert.Equal(EvidencePhotoLimits.Standard, EvidencePhotoLimits.At(EvidencePhotoLimits.Parse("[{\"from\":\"2027-01-01\",\"listed\":99,\"free\":5}]"), null));
    }

    [Fact]
    public void The_server_checks_the_numbers_of_the_case()
    {
        SiteEvidenceChecks.Listed[] listed = [new(7, 51, "1.1", "Register", true, false, null, null, [])];
        SiteEvidenceChecks.Check[] four = [new(7, "Yes", ["a", "b", "c", "d"])];
        string[] sent = ["a", "b", "c", "d"];
        Assert.Equal("\"Register\" takes at most 3 photos.", SiteEvidenceChecks.Problem(listed, four, sent, [], "Yes"));
        Assert.Null(SiteEvidenceChecks.Problem(listed, four, sent, [], "Yes", maxPhotos: 4));
        Assert.Equal("\"Register\" takes at most 1 photo.", SiteEvidenceChecks.Problem(listed, four, sent, [], "Yes", maxPhotos: 1));
    }

    [Fact]
    public async Task Only_the_admin_sets_them_from_1_to_10()
    {
        var master = await Staff.UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await master.PutAsJsonAsync(Url + "/photo-limits", new { listed = 4, free = 6 })).StatusCode);

        var admin = await Staff.UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(new EvidencePhotoLimits(3, 5), (await admin.GetFromJsonAsync<SiteTourSectionsController.SectionsResponse>(Url))!.PhotoLimits);
        foreach (var wrong in new object[] { new { listed = 0, free = 5 }, new { listed = 3, free = 11 }, new { listed = 3 } })
            Assert.Equal("Enter a whole number from 1 to 10 for both.", await (await admin.PutAsJsonAsync(Url + "/photo-limits", wrong)).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(Url + "/photo-limits", new { listed = 4, free = 6 })).StatusCode);
        var write = _host.Sql.Calls.Last(c => FakeSql.Arg(c.Args, "SettingKey") == EvidencePhotoLimits.Key && c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));
        var stored = (string)write.Args!.GetType().GetProperty("SettingValue")!.GetValue(write.Args)!;
        var saved = Assert.Single(EvidencePhotoLimits.Parse(stored));
        Assert.Equal((4, 6), (saved.Listed, saved.Free));
        Assert.InRange(saved.From, DateTime.Now.AddMinutes(-2), DateTime.Now.AddSeconds(1));
    }

    /// <summary>25 changes stay under the setting's 2000 characters.</summary>
    [Fact]
    public async Task Keeps_the_latest_changes_and_no_repeated_one()
    {
        var settings = new Memory();
        for (var i = 0; i < 60; i++)
            await EvidencePhotoLimits.SaveAsync(settings, new EvidencePhotoLimits(10, i % 2 + 9), new DateTime(2027, 1, 1).AddDays(i), "ADMIN1", default);
        Assert.Equal(25, EvidencePhotoLimits.Parse(settings.Value).Count);
        Assert.InRange(settings.Value!.Length, 1, 1999);
        var before = settings.Value;
        await EvidencePhotoLimits.SaveAsync(settings, new EvidencePhotoLimits(10, 10), new DateTime(2028, 1, 1), "ADMIN1", default);
        Assert.Equal(before, settings.Value);
    }

    private sealed class Memory : IPortalSettings
    {
        public string? Value { get; private set; }
        public Task<string?> GetAsync(string key, CancellationToken ct = default) => Task.FromResult(Value);
        public Task SetAsync(string key, string? value, string userId, CancellationToken ct = default)
        {
            Value = value;
            return Task.CompletedTask;
        }
    }

    /// <summary>ZED_TEST_SQL (a migrated ZEDCS database), rolled back: the case's payment date decides, and the ids of 10 photos fit.</summary>
    [Fact]
    public async Task Reads_a_case_and_keeps_ten_photo_ids_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await Assert.ThrowsAsync<OperationCanceledException>(() => new SqlExecutor(cs).InTransactionAsync<int>(async db =>
        {
            const string zed = "ZEDMLIMITS77";
            await db.ExecuteSqlAsync(
                "DELETE dbo.V4Settings WHERE SettingKey = 'Evidence.PhotoLimits'; " +
                "INSERT dbo.V4Settings (SettingKey, SettingValue) VALUES ('Evidence.PhotoLimits', '[{\"from\":\"2027-01-02T10:00:00\",\"listed\":7,\"free\":8}]'); " +
                "INSERT dbo.MsmeCertifications (ZedId, Certification, CertificationStatus, NcCount, CreatedDate) VALUES ('" + zed + "', 'Silver', 9, 0, '2027-01-01'), ('" + zed + "', 'Gold', 9, 0, '2027-01-03'); " +
                "INSERT dbo.MsmeEvidences (ZedId, SectionType, EvidenceName, NcCount) VALUES ('" + zed + "', 'Gold', 'Register', 0);");
            async Task<EvidencePhotoLimits> Of(string level, bool handholding = false) => await EvidencePhotoLimits.CaseAsync(db, zed, level, NullLogger.Instance, default, handholding);
            Assert.Equal(new EvidencePhotoLimits(3, 5), await Of("Silver"));
            Assert.Equal(new EvidencePhotoLimits(7, 8), await Of("Gold"));
            Assert.Equal(new EvidencePhotoLimits(7, 8), await Of("Gold", true));
            var id = (await db.QuerySqlAsync<long>("SELECT CAST(Id AS bigint) FROM dbo.MsmeEvidences WHERE ZedId = '" + zed + "';")).Single();
            var ids = Enumerable.Range(0, 10).Select(i => $"{Guid.NewGuid()}_{1767225600000 + i}").ToArray();
            await SiteEvidenceChecks.SaveAsync(db, zed, [new(id, 1, null, "Register", true, false, null, null, [])], [new(id, "Yes", ids)], "ASSESSOR1", default);
            Assert.Equal(string.Join(',', ids), (await db.QuerySqlAsync<string>("SELECT SaPhotoIds FROM dbo.MsmeEvidences WHERE ZedId = '" + zed + "';")).Single());
            throw new OperationCanceledException();
        }));
    }
}
