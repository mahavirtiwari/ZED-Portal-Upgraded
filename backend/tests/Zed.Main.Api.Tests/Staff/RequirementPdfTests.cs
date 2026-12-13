using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Content;
using Zed.Portal.Features.Staff.Questionnaire;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-03 ("We are not able to download PDF file. Please keep provision in admin to upload for the same and generate one
/// designed PDF ..."): the Certification Requirements PDFs the Admin uploads per levels and NIC sectors, the PDF drawn from the
/// questionnaire, and the ZED MSME app's Open PDF (Msme/AppDocument?path=Requirements/{level}.pdf).
/// </summary>
public sealed class RequirementPdfTests : IDisposable
{
    private const string Url = "/api/staff/requirement-pdfs";
    private const string SettingsSql = "SELECT SettingKey, SettingValue FROM dbo.V4Settings;";
    private const string Me = "ZEDMSME000001";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, string> _settings = new(StringComparer.OrdinalIgnoreCase);
    private int _seen;

    public RequirementPdfTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[Zed.Portal.Features.CertLevels.CertificationLevels.Sql] = _ => new[] { ("Bronze", "Desktop", 10), ("Silver", "Site", 20), ("Gold", "Site", 30) }
            .Select(l => (object?)new { Code = l.Item1, Name = l.Item1, OrderNo = l.Item3, IsEnabled = true, AssessmentMode = l.Item2, ValidityMonths = 36,
                SurveillanceEnabled = true, CertNoFormat = "{DDMMYYYY}_{ZEDNO}" })!;
        // dbo.V4Settings as a table: the writes are applied before each read.
        _host.Sql.Queries[SettingsSql] = _ =>
        {
            var calls = _host.Sql.Calls.ToArray();
            for (; _seen < calls.Length; _seen++)
            {
                var (name, args) = calls[_seen];
                if (name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal)) _settings[FakeSql.Arg(args, "SettingKey")!] = FakeSql.Arg(args, "SettingValue")!;
                else if (name.StartsWith("DELETE FROM dbo.V4Settings", StringComparison.Ordinal)) _settings.Remove(FakeSql.Arg(args, "SettingKey")!);
            }
            return _settings.Select(kv => (object)new { SettingKey = kv.Key, SettingValue = kv.Value }).ToList();
        };
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "10", SectorName = "Manufacture of food products" }, new { Id = 2, SectorCode = "20", SectorName = "Chemicals" }]);
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets(
            [
                new { Id = 1, SectionType = "Bronze", SectionCode = "1", SectionName = "Leadership", iButton = "Top management", NicSectors = "20,21", IsDisabled = (bool?)null, ShownAs = (string?)null },
                new { Id = 2, SectionType = "Bronze", SectionCode = "26", SectionName = "Leadership (food)", iButton = "", NicSectors = "10", IsDisabled = (bool?)null, ShownAs = (string?)"1" },
                new { Id = 3, SectionType = "Bronze", SectionCode = "2", SectionName = "Quality", iButton = "", NicSectors = (string?)null, IsDisabled = (bool?)null, ShownAs = (string?)null },
                new { Id = 4, SectionType = "Bronze", SectionCode = "3", SectionName = "Old parameter", iButton = "", NicSectors = (string?)null, IsDisabled = (bool?)true, ShownAs = (string?)null },
            ]);
        _host.Sql.Procs["SP_MASTER_GET_REQUIREMENTS_BY_QUESTION_ID"] = _ => FakeSql.Sets(
            [new { Id = 11L, RequirementCode = "1", OrderNo = 1, RequirementName = "Roles and responsibilities are defined" }],
            [
                new { Id = 101L, RequirementCode = "1", OptionCode = "1", OptionName = "Are the roles defined and written down?", OptionImage = "" },
                new { Id = 102L, RequirementCode = "1", OptionCode = "2", OptionName = "Are they communicated to every employee?", OptionImage = "" },
            ],
            [new { Id = 501L, RequirementCode = "1", OptionCode = "1", SubOptionCode = "1", SubOptionName = "Including the shop floor" }],
            [new { Id = 701L, RequirementCode = "1", EvidenceCode = "1", EvidenceName = "Organisation chart", EvidenceType = true, ValidationRequired = true, HelpText = "Signed" }],
            [new { Id = 703L, RequirementCode = "1", EvidenceCode = "2", EvidenceName = "Notice board photo", EvidenceType = false, ValidationRequired = false, HelpText = (string?)null }]);
        _host.Sql.Queries[QuestionnaireController.RequirementExtrasSql] = _ =>
            [new QuestionnaireController.RequirementExtra("1", "Everyone knows who decides what.", "Fewer gaps and quicker decisions.")];
        _host.Sql.Queries[QuestionnaireController.OptionExtrasSql] = _ =>
            [new QuestionnaireController.OptionExtra("1", "1", "Prepare an organisation chart\nWrite job descriptions")];
        _host.Sql.Queries[QuestionnaireController.EvidenceExtrasSql] = _ =>
            [new QuestionnaireController.EvidenceExtra("1", "1", "1", null), new QuestionnaireController.EvidenceExtra("1", "2", "2", null)];
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> Admin() => UsersMastersLogin.SignInAsync(_host, "ADMIN1");

    private List<string?> ParametersRead() =>
        _host.Sql.Calls.Where(c => c.Name == "SP_MASTER_GET_REQUIREMENTS_BY_QUESTION_ID").Select(c => FakeSql.Arg(c.Args, "SectionCode")).ToList();

    private static MultipartFormDataContent Upload(string title, string[] levels, string[]? sectors = null, string content = "%PDF-1.7 uploaded", string fileName = "req.pdf",
        string type = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(file, "file", fileName);
        form.Add(new StringContent(title), "title");
        foreach (var l in levels) form.Add(new StringContent(l), "levels");
        foreach (var s in sectors ?? []) form.Add(new StringContent(s), "nicSectors");
        return form;
    }

    [Fact]
    public async Task The_admin_downloads_the_designed_pdf_of_a_level_for_every_sector_or_one()
    {
        var admin = await Admin();
        var all = await admin.GetAsync("/api/staff/questionnaire/Bronze/all-requirements/pdf");
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        Assert.Equal("application/pdf", all.Content.Headers.ContentType!.MediaType);
        Assert.Equal("certification-requirements-bronze.pdf", all.Content.Headers.ContentDisposition!.FileNameStar ?? all.Content.Headers.ContentDisposition.FileName);
        var bytes = await all.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        if (Environment.GetEnvironmentVariable("ZED_TEST_PDF_OUT") is { Length: > 0 } folder)
            await File.WriteAllBytesAsync(Path.Combine(folder, "requirements-bronze.pdf"), bytes);
        // The disabled parameter is left out.
        Assert.Equal(["1", "26", "2"], ParametersRead());

        while (_host.Sql.Calls.TryDequeue(out _)) { }
        _seen = 0;
        var food = await admin.GetAsync("/api/staff/questionnaire/Bronze/all-requirements/pdf?sector=10");
        Assert.Equal(HttpStatusCode.OK, food.StatusCode);
        // Leadership is limited to sectors 20 and 21: the food sector gets its own Leadership (code 26, shown as 1).
        Assert.Equal(["26", "2"], ParametersRead());
        Assert.Equal("certification-requirements-bronze-nic-10.pdf", food.Content.Headers.ContentDisposition!.FileNameStar ?? food.Content.Headers.ContentDisposition.FileName);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/staff/questionnaire/Bronze/all-requirements/pdf?sector=x1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/questionnaire/Platinum/all-requirements/pdf")).StatusCode);
    }

    [Fact]
    public async Task Only_the_admin_manages_the_uploads()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await _host.CreateBrowserAsync()).GetAsync(Url)).StatusCode);
        var other = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync(Url, Upload("T", ["Bronze"]))).StatusCode);
    }

    [Fact]
    public async Task The_admin_uploads_a_pdf_for_levels_and_sectors_changes_them_and_removes_it()
    {
        var admin = await Admin();
        foreach (var (form, message) in new[]
                 {
                     (Upload("Bronze food", []), "Please choose at least one certification level."),
                     (Upload("Bronze food", ["Platinum"]), "\"Platinum\" is not a certification level."),
                     (Upload("Bronze food", ["Bronze"], ["99"]), "\"99\" is not a NIC sector."),
                     (Upload(" ", ["Bronze"]), "Please give the PDF a title (up to 150 characters)."),
                     (Upload("Bronze food", ["Bronze"], content: "PK zip", fileName: "req.docx", type: "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
                         "File type is not allowed. Allowed types: .pdf"),
                     (Upload("Bronze food", ["Bronze"], content: "not a pdf"), "The file content does not match its type. Please upload a valid .pdf file."),
                 })
        {
            var refused = await admin.PostAsync(Url, form);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(message, await refused.ProblemTitle());
        }
        Assert.Empty(_settings);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Url, Upload("Bronze and Silver, food", ["bronze", "Silver"], ["10"]))).StatusCode);
        var list = (await admin.GetFromJsonAsync<List<RequirementPdfsController.PdfRow>>(Url))!;
        var row = Assert.Single(list);
        Assert.Equal(["Bronze", "Silver"], row.Levels);
        Assert.Equal(["10"], row.NicSectors);
        Assert.True(row.FileFound);
        Assert.Equal("ADMIN1", row.UploadedBy);

        var file = await admin.GetAsync($"{Url}/{row.Id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("%PDF-1.7 uploaded", await file.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/{row.Id}", new { title = "Gold, all sectors", levels = new[] { "Gold" }, nicSectors = Array.Empty<string>() })).StatusCode);
        row = Assert.Single((await admin.GetFromJsonAsync<List<RequirementPdfsController.PdfRow>>(Url))!);
        Assert.Equal(("Gold, all sectors", "Gold", 0), (row.Title, Assert.Single(row.Levels), row.NicSectors.Count));

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"{Url}/{row.Id}")).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<List<RequirementPdfsController.PdfRow>>(Url))!);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"{Url}/{row.Id}")).StatusCode);
    }

    [Fact]
    public async Task The_app_opens_the_upload_for_its_level_and_sector_else_the_designed_pdf()
    {
        var admin = await Admin();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(Url, Upload("Bronze chemicals", ["Bronze"], ["20"], "%PDF-1.7 chemicals"))).StatusCode);
        var sector = "10";
        _host.Sql.Queries[Zed.Core.Forms.AppFormUnit.SectorSql] = _ => [sector];

        var key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        using var app = _host.WithWebHostBuilder(b => b.UseSetting("Mobile:AppTokenKey", key));
        var client = app.CreateClient();
        var token = await app.Services.GetRequiredService<Zed.Core.Mobile.AppTokens>().IssueAsync(Zed.Core.Mobile.MobileApps.Msme, Me, Me);
        async Task<HttpResponseMessage> Get(string path)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/Msme/AppDocument?path=" + Uri.EscapeDataString(path));
            request.Headers.Add(Zed.Core.Mobile.AppTokens.Header, token);
            return await client.SendAsync(request);
        }

        // A food unit: no upload for its sector, so the PDF drawn from the questionnaire.
        var drawn = await Get("Requirements/Bronze.pdf");
        Assert.Equal(HttpStatusCode.OK, drawn.StatusCode);
        Assert.Equal("application/pdf", drawn.Content.Headers.ContentType!.MediaType);
        Assert.Equal("certification-requirements-bronze-nic-10.pdf", drawn.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.StartsWith("%PDF", await drawn.Content.ReadAsStringAsync());

        sector = "20";
        var uploaded = await Get("requirements/bronze.pdf");
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Assert.Equal("%PDF-1.7 chemicals", await uploaded.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await Get("Requirements/Platinum.pdf")).StatusCode);
        var unsigned = await client.GetAsync("/Msme/AppDocument?path=" + Uri.EscapeDataString("Requirements/Bronze.pdf"));
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
    }

    [Fact]
    public void The_upload_for_a_unit_prefers_its_sector_then_every_sector_and_the_newest()
    {
        static RequirementPdf Pdf(string id, string[] levels, string[] sectors, int day) =>
            new(id, id, id + ".pdf", levels, sectors, "ADMIN1", new DateTime(2026, 12, day));
        var uploads = new[]
        {
            Pdf("allold", ["Bronze"], [], 1), Pdf("allnew", ["Bronze", "Silver"], [], 2), Pdf("food", ["Bronze"], ["10"], 1), Pdf("chem", ["Gold"], ["20"], 3),
        };
        Assert.Equal("food", RequirementPdfs.Pick(uploads, "Bronze", "10")?.Id);
        Assert.Equal("allnew", RequirementPdfs.Pick(uploads, "Bronze", "20")?.Id);
        Assert.Equal("allnew", RequirementPdfs.Pick(uploads, "Bronze", null)?.Id);
        Assert.Null(RequirementPdfs.Pick(uploads, "Gold", "10"));
        Assert.Equal("chem", RequirementPdfs.Pick(uploads, "Gold", null)?.Id);
        Assert.Equal("ZEDX", RequirementPdfs.LevelOfPath(" Requirements/ZEDX.pdf "));
        Assert.Null(RequirementPdfs.LevelOfPath("Requirements/../x.pdf"));
        Assert.Null(RequirementPdfs.LevelOfPath("Uploads/Documents/a.pdf"));
    }

    /// <summary>V4Settings as a dictionary whose reads wait a little, so unguarded read-modify-writes overlap.</summary>
    private sealed class SlowSettings : Zed.Core.Data.IPortalSettings
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase);

        public async Task<string?> GetAsync(string key, CancellationToken ct = default)
        {
            if (key == RequirementPdfs.IndexKey) await Task.Delay(5, ct);
            else await Task.Yield();
            return Values.TryGetValue(key, out var v) ? v : null;
        }

        public async Task SetAsync(string key, string? value, string userId, CancellationToken ct = default)
        {
            await Task.Yield();
            if (string.IsNullOrWhiteSpace(value)) Values.TryRemove(key, out _);
            else Values[key] = value;
        }
    }

    [Fact]
    public async Task Uploads_at_the_same_time_are_all_listed_and_the_limit_is_counted_again()
    {
        // 2026-12-13 (Admin audit follow-up): the list of ids is changed one upload at a time; two at once lost one before.
        var settings = new SlowSettings();
        static RequirementPdf Pdf(int i) => new($"pdf{i:000}", $"PDF {i}", $"p{i}.pdf", ["Bronze"], [], "ADMIN1", new DateTime(2026, 12, 13).AddMinutes(i));
        var added = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => Task.Run(() => RequirementPdfs.AddAsync(settings, Pdf(i), "ADMIN1", default))));
        Assert.All(added, Assert.True);
        Assert.Equal(8, (await RequirementPdfs.LoadAsync(settings, default)).Count);

        // Up to the limit only, even when more arrive together.
        var more = await Task.WhenAll(Enumerable.Range(9, RequirementPdfs.MaxUploads - 8 + 3).Select(i => Task.Run(() => RequirementPdfs.AddAsync(settings, Pdf(i), "ADMIN1", default))));
        Assert.Equal((RequirementPdfs.MaxUploads - 8, 3), (more.Count(a => a), more.Count(a => !a)));
        Assert.Equal(RequirementPdfs.MaxUploads, (await RequirementPdfs.LoadAsync(settings, default)).Count);
    }
}
