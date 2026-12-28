using System.Net;
using System.Text.Json;
using Zed.Core.Assessment;
using Zed.Portal.Features.Msme;
using Row = Zed.Core.Assessment.CurrentCertificates.Row;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-29 (the user, difference report row 3): "whatever the current certificate, it will be available only. Old one will be
/// disappear. Means if someone is done the bronze surveillance and now upgraded to the silver, automatically the new certificate is
/// the silver one ... Or if he completed the bronze surveillance and also completed the renewal certificate will be there."
/// </summary>
public class CurrentCertificatesTests : IDisposable
{
    private const string Me = DocumentsTestData.Me;
    private static readonly DateTime D1 = new(2024, 1, 10), D2 = new(2025, 6, 10), D3 = new(2026, 11, 10);
    private readonly TestHost _host = new();

    public CurrentCertificatesTests() => DocumentsTestData.Register(_host);

    public void Dispose() => _host.Dispose();

    private static string? Pick(Row[] main, params Row[] surveillance) => CurrentCertificates.Pick(Me, main, surveillance)?.Path(Me);

    [Fact]
    public void Bronze_surveillance_then_silver_leaves_the_silver_certificate() =>
        Assert.Equal($"Certificates/SA/{Me}/Silver.pdf",
            Pick([new("Bronze", Me, D1, true), new("Silver", Me, D3, false)], new Row("Bronze", Me, D2, false)));

    [Fact]
    public void A_surveillance_after_the_upgrade_date_of_a_lower_level_does_not_bring_it_back() =>
        Assert.Equal($"Certificates/SA/{Me}/Silver.pdf",
            Pick([new("Bronze", Me, D1, true), new("Silver", Me, D2, false)], new Row("Bronze", Me, D3, false)));

    [Fact]
    public void Bronze_surveillance_then_renewal_leaves_the_renewal_certificate() =>
        Assert.Equal($"Certificates/SA/{Me}/Bronze.pdf",
            Pick([new($"Bronze", $"{Me}_R_7", D1, true), new("Bronze", Me, D3, false)], new Row("Bronze", Me, D2, false)));

    [Fact]
    public void A_surveillance_newer_than_the_certificate_is_the_current_one()
    {
        Assert.Equal($"Surveillance/Certificates/SA/{Me}/Bronze.pdf", Pick([new("Bronze", Me, D1, true)], new Row("Bronze", Me, D2, false)));
        Assert.Equal($"Surveillance/Certificates/DA/{Me}/Gold.pdf", Pick([new("Gold", Me, D1, false)], new Row("Gold", Me, D2, true)));
        // The second surveillance runs: the first one's record is kept aside and stands.
        Assert.Equal($"Surveillance/Certificates/SA/{Me}/Silver.pdf", Pick([new("Silver", Me, D1, false)], new Row("Silver", $"{Me}_S_4", D2, false)));
    }

    [Fact]
    public void While_a_level_is_renewed_its_present_certificate_stays()
    {
        // The live record is not certified yet; the kept one stands, or its surveillance's.
        Assert.Equal($"Certificates/SA/{Me}/Gold.pdf", Pick([new("Silver", Me, D2, false), new("Gold", $"{Me}_R_44", D1, false)]));
        Assert.Equal($"Surveillance/Certificates/SA/{Me}/Gold.pdf", Pick([new("Gold", $"{Me}_R_44", D1, false)], new Row("Gold", Me, D2, false)));
    }

    [Fact]
    public void A_unit_not_certified_on_main_has_none()
    {
        Assert.Null(Pick([]));
        Assert.Null(Pick([], new Row("Bronze", Me, D2, false)));
    }

    [Fact]
    public async Task My_documents_list_the_current_certificate_only()
    {
        var sets = FakeSql.Sets([], [new Dictionary<string, object?>
        {
            ["Pledge"] = null, ["Bronze"] = $"Surveillance/Certificates/DA/{Me}/Bronze.pdf", ["Silver"] = $"Certifications/SA/{Me}/Silver.pdf", ["Gold"] = null,
        }], [], []);
        _host.Sql.Queries[CurrentCertificates.Sql] = _ => [new Row("Bronze", Me, D1, true), new Row("Silver", Me, D3, false)];
        _host.Sql.Queries[CurrentCertificates.SurveillanceSql] = _ => [new Row("Bronze", Me, D2, true)];
        await MsmeMyDocuments.AddV4LevelsAsync(_host.Sql, sets, Me, default);
        var row = MsmeMyDocuments.ToClient(sets, Me)["Certificates"][0];
        Assert.Null(row["Bronze"]);
        Assert.Equal($"/api/msme/files/Certificates/SA/{Me}/Silver.pdf", row["Silver"]);
        // The old file's address is not served either.
        Assert.DoesNotContain(MsmeMyDocuments.Files(sets, Me), f => f.RelativePath.Contains("Bronze"));
    }

    [Fact]
    public async Task Only_the_current_certificate_is_downloaded_from_the_certification_page()
    {
        void Store(string path, string text)
        {
            var file = Path.Combine([_host.StorageRoot, .. path.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "%PDF-1.4 " + text);
        }
        Store($"Certificates/DA/{Me}/Bronze.pdf", "bronze");
        Store($"Surveillance/Certificates/SA/{Me}/Bronze.pdf", "bronze surveillance");
        Store($"Certificates/SA/{Me}/Silver.pdf", "silver");
        var client = await DocumentsTestData.SignInAsync(_host, Me);
        Task<HttpResponseMessage> Get(string c) => client.GetAsync($"/api/msme/certification-documents/{c}/certificate");

        // Bronze surveillance passed: the Bronze address gives the surveillance certificate.
        _host.Sql.Queries[CurrentCertificates.Sql] = _ => [new Row("Bronze", Me, D1, true)];
        _host.Sql.Queries[CurrentCertificates.SurveillanceSql] = _ => [new Row("Bronze", Me, D2, false)];
        Assert.Equal("%PDF-1.4 bronze surveillance", await (await Get("Bronze")).Content.ReadAsStringAsync());
        Assert.Equal("%PDF-1.4 bronze surveillance", await (await Get("BronzeSurveillance")).Content.ReadAsStringAsync());

        // Upgraded to Silver (its renewal running: the kept record's stored file): the Bronze ones are gone.
        _host.Sql.Queries[CurrentCertificates.Sql] = _ => [new Row("Bronze", Me, D1, true), new Row("Silver", $"{Me}_R_9", D3, false)];
        Assert.Equal("%PDF-1.4 silver", await (await Get("Silver")).Content.ReadAsStringAsync());
        foreach (var old in new[] { "Bronze", "BronzeSurveillance" })
        {
            var r = await Get(old);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Contains("replaced", JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("title").GetString());
        }

        // Bronze renewed after its surveillance: the surveillance certificate is gone.
        _host.Sql.Queries[CurrentCertificates.Sql] = _ => [new Row("Bronze", Me, D3, true)];
        Assert.Equal(HttpStatusCode.NotFound, (await Get("BronzeSurveillance")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Get("Nothing")).StatusCode);
    }
}
