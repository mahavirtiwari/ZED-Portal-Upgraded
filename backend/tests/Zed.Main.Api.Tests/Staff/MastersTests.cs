using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Zed.Main.Api.Tests.Staff;

public sealed class MastersTests : IDisposable
{
    private readonly TestHost _host = new();
    private readonly List<Dictionary<string, object?>> _documents = [];

    private static readonly byte[] PdfBytes = "%PDF-1.4\n%test\n"u8.ToArray();
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    public MastersTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets([new { Id = 1, SectorCode = "24", SectorName = "Basic metals", OrderNo = 1 }]);
        _host.Sql.Procs["SP_MASTER_GET_CATEGORIES"] = _ => FakeSql.Sets([new { Id = 5, CategoryCode = "C1", CategoryName = "Energy", OrderNo = 1 }]);
        _host.Sql.Procs["SP_MASTER_GET_TECHNOLOGIES"] = _ => FakeSql.Sets([new
        {
            Id = 9, TechnologyCode = "T1", TechnologyName = "Solar", Description = "", Sectors = "24-Basic metals", Categories = "C1 -Energy", IsActive = true,
        }]);
        _host.Sql.Procs["SP_MASTER_ACTIVE__DEACTIVE_TECHNOLOGIES"] = _ => FakeSql.Sets([new { StatusCode = 200, Message = "OK" }]);
        _host.Sql.Procs["SP_MASTER_GET_MY_DOCUMENTS"] = _ => FakeSql.Sets(_documents.Cast<object>());
        // As the procedure: the new row is listed (with the next Id).
        _host.Sql.Procs["SP_MASTER_INSERT_MY_DOCUMENT"] = args =>
        {
            _documents.Add(new() { ["Id"] = 4 + _documents.Count, ["DocumentName"] = FakeSql.Arg(args, "DocumentName"), ["DocumentPath"] = FakeSql.Arg(args, "DocumentPath") });
            return FakeSql.Sets();
        };
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets([new { Id = 3, SectionType = "Bronze", SectionCode = "P1", SectionName = "Leadership", iButton = "<b>x</b>" }]);
    }

    public void Dispose() => _host.Dispose();

    private (string Name, object? Args) Call(string proc) => _host.Sql.Calls.Last(c => c.Name == proc);

    private static MultipartFormDataContent Upload(byte[] content, string fileName, string contentType, string? documentName = "Guidelines")
    {
        var form = new MultipartFormDataContent();
        if (documentName is not null)
        {
            form.Add(new StringContent(documentName), "documentName");
            form.Add(new StringContent("msme"), "roles");
        }
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return form;
    }

    [Theory]
    [InlineData("/api/staff/masters/sectors")]
    [InlineData("/api/staff/masters/categories")]
    [InlineData("/api/staff/masters/technologies")]
    [InlineData("/api/staff/masters/documents")]
    [InlineData("/api/staff/masters/page-settings")]
    [InlineData("/api/staff/masters/parameters/Bronze")]
    public async Task Anonymous_gets_401_and_other_roles_403(string url)
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        foreach (var user in new[] { "MASTER1", "AGENCY1", "SUPER1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        }
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Non_admins_cannot_change_masters_or_upload()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/staff/masters/categories", new { code = "C2", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/staff/masters/documents", Upload(PdfBytes, "a.pdf", "application/pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/staff/masters/page-settings/banner", Upload(PngBytes, "b.png", "image/png", null))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_MASTER_INSERT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sector_codes_are_unique_and_unknown_ids_are_404()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var dup = await client.PostAsJsonAsync("/api/staff/masters/sectors", new { code = "24", name = "Again", activity = "Manufacturing" });
        Assert.Equal("A sector with this code already exists.", await dup.ProblemTitle());
        // Manufacturing or Services is required (V4).
        var noActivity = await client.PostAsJsonAsync("/api/staff/masters/sectors", new { code = "26", name = "Electronics" });
        Assert.Equal("Please select whether the sector is Manufacturing or Services.", await noActivity.ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/sectors", new { code = "26", name = "Electronics", activity = "manufacturing" })).StatusCode);
        Assert.Equal("26", FakeSql.Arg(Call("SP_MASTER_INSERT_SECTOR").Args, "SectorCode"));
        // Stored in the new column of the legacy table (dbo.Sectors.SectorType), not in a separate table.
        var saved = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE dbo.Sectors SET SectorType", StringComparison.Ordinal));
        Assert.Equal(("26", "Manufacturing"), (FakeSql.Arg(saved.Args, "SectorCode"), FakeSql.Arg(saved.Args, "SectorType")));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/staff/masters/sectors/77", new { name = "x", activity = "Services" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/staff/masters/sectors/1", new { name = "Metals", activity = "Trading" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/staff/masters/sectors/1", new { name = "Metals", activity = "Services" })).StatusCode);
        Assert.Equal("24", FakeSql.Arg(Call("SP_MASTER_UPDATE_SECTOR").Args, "SectorCode"));
        saved = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE dbo.Sectors SET SectorType", StringComparison.Ordinal));
        Assert.Equal(("1", "Services"), (FakeSql.Arg(saved.Args, "Id"), FakeSql.Arg(saved.Args, "SectorType")));
    }

    [Fact]
    public async Task Sectors_are_listed_with_manufacturing_or_services()
    {
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "24", SectorName = "Basic metals", OrderNo = 1, SectorType = "Manufacturing" },
             new { Id = 2, SectorCode = "62", SectorName = "Computer programming", OrderNo = 2, SectorType = (string?)null }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/sectors");
        Assert.Equal("Manufacturing", list[0].GetProperty("activity").GetString());
        Assert.Equal(JsonValueKind.Null, list[1].GetProperty("activity").ValueKind);
    }

    [Fact]
    public async Task A_disabled_sector_is_listed_with_its_flag_and_left_out_of_the_pick_lists()
    {
        // 2026-11-16 (migration 0090): Disable / Enable; the pick-lists leave a disabled sector out, saved codes stay valid.
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "24", SectorName = "Basic metals", OrderNo = 1, SectorType = "Manufacturing", IsDisabled = (bool?)null },
             new { Id = 2, SectorCode = "12", SectorName = "Tobacco products", OrderNo = 2, SectorType = "Manufacturing", IsDisabled = (bool?)true }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/sectors");
        Assert.False(list[0].GetProperty("disabled").GetBoolean());
        Assert.True(list[1].GetProperty("disabled").GetBoolean());

        var options = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/technologies/options");
        Assert.Equal(["24-Basic metals"], options.GetProperty("sectors").EnumerateArray().Select(e => e.GetString()));
        var bad = await client.PostAsJsonAsync("/api/staff/masters/technologies",
            new { technologyCode = "T2", technologyName = "Wind", sectors = new[] { "12-Tobacco products" }, categories = Array.Empty<string>() });
        Assert.Equal("Please select valid NIC sectors.", await bad.ProblemTitle());

        Assert.Equal("Sector 12 enabled.", (await (await client.PostAsync("/api/staff/masters/sectors/2/enable", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = _host.Sql.Calls.Last(c => c.Name == Zed.Portal.Features.Staff.Masters.StaffMastersController.SectorDisableSql);
        Assert.Null(FakeSql.Arg(saved.Args, "Disabled"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/staff/masters/sectors/1/disable", null)).StatusCode);
        saved = _host.Sql.Calls.Last(c => c.Name == Zed.Portal.Features.Staff.Masters.StaffMastersController.SectorDisableSql);
        Assert.Equal(("True", "1"), (FakeSql.Arg(saved.Args, "Disabled"), FakeSql.Arg(saved.Args, "Id")));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/staff/masters/sectors/99/disable", null)).StatusCode);
        var dfo = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.NotEqual(HttpStatusCode.OK, (await dfo.PostAsync("/api/staff/masters/sectors/1/disable", null)).StatusCode);
    }

    [Fact]
    public async Task A_parameter_is_disabled_and_enabled_with_its_flag_listed()
    {
        // 2026-11-16 (migrations 0092 / 0093): left out of the applications paid from now on.
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets(
            [new { Id = 3, SectionType = "Bronze", SectionCode = "P1", SectionName = "Leadership", iButton = "x", IsDisabled = (bool?)true },
             new { Id = 4, SectionType = "Bronze", SectionCode = "P2", SectionName = "Safety", iButton = "y", IsDisabled = (bool?)null }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/Bronze");
        Assert.Equal([true, false], list.EnumerateArray().Select(p => p.GetProperty("disabled").GetBoolean()));

        var disabled = await client.PostAsync("/api/staff/masters/parameters/bronze/4/disable", null);
        Assert.StartsWith("Parameter P2 disabled. New applications leave it out", (await disabled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var saved = _host.Sql.Calls.Last(c => c.Name == Zed.Portal.Features.Staff.Masters.StaffMastersController.ParameterDisableSql);
        Assert.Equal(("True", "4", "Bronze"), (FakeSql.Arg(saved.Args, "Disabled"), FakeSql.Arg(saved.Args, "Id"), FakeSql.Arg(saved.Args, "SectionType")));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/staff/masters/parameters/Bronze/3/enable", null)).StatusCode);
        Assert.Null(FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == Zed.Portal.Features.Staff.Masters.StaffMastersController.ParameterDisableSql).Args, "Disabled"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/staff/masters/parameters/Bronze/99/disable", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/staff/masters/parameters/Hotel/3/disable", null)).StatusCode);
        var dfo = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.NotEqual(HttpStatusCode.OK, (await dfo.PostAsync("/api/staff/masters/parameters/Bronze/3/disable", null)).StatusCode);
    }

    [Fact]
    public async Task Technologies_only_accept_listed_sectors_and_categories()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var bad = await client.PostAsJsonAsync("/api/staff/masters/technologies",
            new { technologyCode = "T2", technologyName = "Wind", sectors = new[] { "99-Fake" }, categories = Array.Empty<string>() });
        Assert.Equal("Please select valid NIC sectors.", await bad.ProblemTitle());

        var ok = await client.PostAsJsonAsync("/api/staff/masters/technologies",
            new { technologyCode = "T2", technologyName = "Wind", description = "d", sectors = new[] { "24-Basic metals" }, categories = new[] { "C1 -Energy" } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var insert = Call("SP_MASTER_INSERT_TECHNOLOGY");
        Assert.Equal("24-Basic metals", FakeSql.Arg(insert.Args, "Sectors"));
        Assert.Equal("C1 -Energy", FakeSql.Arg(insert.Args, "Categories"));

        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/technologies");
        Assert.Equal("24-Basic metals", list[0].GetProperty("sectors")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/technologies/9/active", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/staff/masters/technologies/10/active", new { isActive = false })).StatusCode);
    }

    [Fact]
    public async Task Technology_codes_fit_the_consultancy_recommendation_and_names_keep_their_commas()
    {
        // 2026-12-13 (Admin audit follow-up): the consultancy recommendation splits the codes on commas into a varchar(50).
        // 2026-12-13 (the user: "The sector name will store with comma"): sector and category names keep their commas.
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "24", SectorName = "Basic metals", OrderNo = 1, SectorType = "Manufacturing" },
             new { Id = 2, SectorCode = "26", SectorName = "Computer, electronic and optical products", OrderNo = 2, SectorType = "Manufacturing" }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        object Tech(string code, params string[] sectors) => new { technologyCode = code, technologyName = "Wind", sectors, categories = Array.Empty<string>() };
        Assert.Equal("Technology Code cannot contain a comma.", await (await client.PostAsJsonAsync("/api/staff/masters/technologies", Tech("T2,T3"))).ProblemTitle());
        Assert.Equal("Technology Code can be up to 50 characters.", await (await client.PostAsJsonAsync("/api/staff/masters/technologies", Tech(new string('T', 51)))).ProblemTitle());
        Assert.Equal("Technology Code cannot contain a comma.", await (await client.PutAsJsonAsync("/api/staff/masters/technologies/9", Tech("T1,X", "24-Basic metals"))).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/technologies", Tech("T2", "24-Basic metals", "26-Computer, electronic and optical products"))).StatusCode);
        Assert.Equal("24-Basic metals,26-Computer, electronic and optical products", FakeSql.Arg(Call("SP_MASTER_INSERT_TECHNOLOGY").Args, "Sectors"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/technologies", Tech(new string('T', 50), "24-Basic metals"))).StatusCode);

        // Sector and category names may have a comma, added or renamed.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/sectors", new { code = "29", name = "Manufacture of motor vehicles, trailers and semi-trailers", activity = "Manufacturing" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/staff/masters/sectors/1", new { name = "Basic, metals", activity = "Manufacturing" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/categories", new { code = "C2", name = "Energy, water" })).StatusCode);
    }

    [Fact]
    public async Task A_technology_reads_back_names_with_commas_whole()
    {
        _host.Sql.Procs["SP_MASTER_GET_TECHNOLOGIES"] = _ => FakeSql.Sets([new
        {
            Id = 9, TechnologyCode = "T1", TechnologyName = "Solar", Description = "",
            Sectors = "16-Manufacture of wood and products of wood and cork, except furniture; manufacture of articles of straw,24-Basic metals, 26-Computer, electronic and optical products,29-Motor vehicles, trailers and semi-trailers",
            Categories = "C1 -Energy, water,C2 -Waste",
            IsActive = true,
        }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var tech = (await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/technologies"))[0];
        Assert.Equal(["16-Manufacture of wood and products of wood and cork, except furniture; manufacture of articles of straw", "24-Basic metals",
            "26-Computer, electronic and optical products", "29-Motor vehicles, trailers and semi-trailers"],
            tech.GetProperty("sectors").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["C1 -Energy, water", "C2 -Waste"], tech.GetProperty("categories").EnumerateArray().Select(e => e.GetString()!).ToArray());
        // An edit keeping them saves them as they were.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/staff/masters/technologies/9", new
        {
            technologyCode = "T1", technologyName = "Solar", sectors = new[] { "26-Computer, electronic and optical products" }, categories = new[] { "C1 -Energy, water" },
        })).StatusCode);
        Assert.Equal("26-Computer, electronic and optical products", FakeSql.Arg(Call("SP_MASTER_UPDATE_TECHNOLOGY").Args, "Sectors"));
    }

    [Fact]
    public async Task Parameters_are_per_level_and_unknown_levels_are_404()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/masters/parameters/Hotel")).StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/bronze");
        Assert.Equal("Leadership", list[0].GetProperty("sectionName").GetString());
        Assert.Equal("Bronze", FakeSql.Arg(Call("SP_MASTER_GET_SECTIONS").Args, "SectionType"));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/staff/masters/parameters/Bronze/3", new { sectionName = "Lead", description = "Text" })).StatusCode);
        Assert.Equal("P1", FakeSql.Arg(Call("SP_MASTER_UPDATE_SECTION").Args, "SectionCode"));
    }

    [Fact]
    public async Task Document_upload_stores_a_server_named_file_in_the_legacy_folder()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PostAsync("/api/staff/masters/documents", Upload(PdfBytes, "..\\..\\web.config.pdf", "application/pdf"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var insert = Call("SP_MASTER_INSERT_MY_DOCUMENT");
        var stored = FakeSql.Arg(insert.Args, "DocumentPath")!;
        Assert.Matches(@"^Uploads\\Documents\\Document_\d{14}_[0-9a-f]{8}\.pdf$", stored);
        Assert.Equal("Guidelines", FakeSql.Arg(insert.Args, "DocumentName"));
        var file = Path.Combine(_host.StorageRoot, stored.Replace('\\', Path.DirectorySeparatorChar));
        Assert.Equal(PdfBytes, await File.ReadAllBytesAsync(file));

        // The row as SP_MASTER_GET_MY_DOCUMENTS returns it can be downloaded by the admin.
        var list = (await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/documents")).GetProperty("documents");
        Assert.Equal("/api/staff/masters/documents/4/file", list[0].GetProperty("downloadUrl").GetString());
        var download = await client.GetAsync("/api/staff/masters/documents/4/file");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(PdfBytes, await download.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("tool.exe", "application/pdf", "File type is not allowed")]
    [InlineData("report.pdf", "text/html", "File type is not allowed")]
    [InlineData("report.pdf", "application/pdf", "does not match")] // HTML content named .pdf
    [InlineData("page.html", "text/html", "File type is not allowed")]
    public async Task Document_upload_refuses_other_types(string fileName, string contentType, string message)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PostAsync("/api/staff/masters/documents", Upload("<script>alert(1)</script>"u8.ToArray(), fileName, contentType));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(message, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_MY_DOCUMENT");
        Assert.False(Directory.Exists(Path.Combine(_host.StorageRoot, "Uploads")));
    }

    [Fact]
    public async Task Document_upload_refuses_large_files_and_missing_names()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var big = new byte[5 * 1024 * 1024 + 1];
        PdfBytes.CopyTo(big, 0);
        var r = await client.PostAsync("/api/staff/masters/documents", Upload(big, "big.pdf", "application/pdf"));
        Assert.Contains("too large", await r.ProblemTitle());
        r = await client.PostAsync("/api/staff/masters/documents", Upload(PdfBytes, "a.pdf", "application/pdf", " "));
        Assert.Contains("Document Name required", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_MY_DOCUMENT");
    }

    [Fact]
    public async Task Documents_outside_the_guideline_folders_are_not_served()
    {
        Directory.CreateDirectory(Path.Combine(_host.StorageRoot, "Certificates", "ZEDMSME1"));
        await File.WriteAllBytesAsync(Path.Combine(_host.StorageRoot, "Certificates", "ZEDMSME1", "Pledge.pdf"), PdfBytes);
        _documents.Add(new() { ["Id"] = 6, ["DocumentName"] = "Bad", ["DocumentPath"] = "Certificates/ZEDMSME1/Pledge.pdf" });
        _documents.Add(new() { ["Id"] = 7, ["DocumentName"] = "Worse", ["DocumentPath"] = "Uploads/Documents/../../Certificates/ZEDMSME1/Pledge.pdf" });
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/masters/documents/6/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/masters/documents/7/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/staff/masters/documents/99")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/staff/masters/documents/6")).StatusCode);
        Assert.Equal("6", FakeSql.Arg(Call("SP_MASTER_DELETE_MY_DOCUMENT").Args, "Id"));
    }

    [Fact]
    public async Task Page_settings_say_when_the_recorded_banner_file_is_missing()
    {
        // 2026-11-19 (admin audit): the page said "No banner saved" yet listed Banner_20260820121144.png and its date, because
        // the record points to a file that is not in the storage root. The API now says so (fileMissing).
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        _host.Sql.Procs["SP_MASTER_GET_HOME_PAGE_SETTINGS"] = _ => FakeSql.Sets();
        var none = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/page-settings");
        Assert.False(none.GetProperty("hasBanner").GetBoolean());
        Assert.False(none.GetProperty("fileMissing").GetBoolean());
        Assert.Equal(JsonValueKind.Null, none.GetProperty("fileName").ValueKind);

        _host.Sql.Procs["SP_MASTER_GET_HOME_PAGE_SETTINGS"] = _ => FakeSql.Sets([new
        {
            FileName = "HomePageBanner", FilePath = "https://loginzed.msme.gov.in/Images/HomePage/Banner_20260820121144.png", CreatedDate = new DateTime(2026, 8, 20, 12, 11, 0),
        }]);
        var missing = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/page-settings");
        Assert.False(missing.GetProperty("hasBanner").GetBoolean());
        Assert.True(missing.GetProperty("fileMissing").GetBoolean());
        Assert.Equal("Banner_20260820121144.png", missing.GetProperty("fileName").GetString());
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("imageUrl").ValueKind);

        // Uploaded again: the file is there, nothing is missing.
        (await client.PostAsync("/api/staff/masters/page-settings/banner", Upload(PngBytes, "x.png", "image/png", null))).EnsureSuccessStatusCode();
        var stored = FakeSql.Arg(Call("SP_MASTER_INSERT_HOME_PAGE_SETTINGS").Args, "FilePath")!;
        _host.Sql.Procs["SP_MASTER_GET_HOME_PAGE_SETTINGS"] = _ => FakeSql.Sets([new { FileName = "HomePageBanner", FilePath = "https://loginzed.msme.gov.in/" + stored.Replace('\\', '/'), CreatedDate = new DateTime(2026, 11, 19, 10, 0, 0) }]);
        var shown = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/page-settings");
        Assert.True(shown.GetProperty("hasBanner").GetBoolean());
        Assert.False(shown.GetProperty("fileMissing").GetBoolean());
    }

    [Fact]
    public async Task A_banner_the_database_refuses_is_not_kept()
    {
        _host.Sql.Procs["SP_MASTER_INSERT_HOME_PAGE_SETTINGS"] = _ => throw new BannerDbException("Could not find stored procedure.");
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PostAsync("/api/staff/masters/page-settings/banner", Upload(PngBytes, "x.png", "image/png", null));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.StartsWith("The banner could not be saved", await r.ProblemTitle());
        var folder = Path.Combine(_host.StorageRoot, "Images", "HomePage");
        Assert.True(!Directory.Exists(folder) || Directory.GetFiles(folder).Length == 0);
    }

    private sealed class BannerDbException(string message) : System.Data.Common.DbException(message);

    [Fact]
    public async Task Banner_must_be_a_real_png_and_is_stored_under_images_homepage()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var jpg = await client.PostAsync("/api/staff/masters/page-settings/banner", Upload([0xFF, 0xD8, 0xFF, 0xE0], "b.jpg", "image/jpeg", null));
        Assert.Equal(HttpStatusCode.BadRequest, jpg.StatusCode);
        var fake = await client.PostAsync("/api/staff/masters/page-settings/banner", Upload(PdfBytes, "b.png", "image/png", null));
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);

        var ok = await client.PostAsync("/api/staff/masters/page-settings/banner", Upload(PngBytes, "x.png", "image/png", null));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        // 2026-12-13 (Admin audit follow-up C5): it said "Document saved.".
        Assert.Equal("Banner saved. The home page shows it from now on.", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var insert = Call("SP_MASTER_INSERT_HOME_PAGE_SETTINGS");
        Assert.Equal("HomePageBanner", FakeSql.Arg(insert.Args, "FileName"));
        var stored = FakeSql.Arg(insert.Args, "FilePath")!;
        Assert.Matches(@"^Images\\HomePage\\Banner_\d{14}_[0-9a-f]{8}\.png$", stored);

        _host.Sql.Procs["SP_MASTER_GET_HOME_PAGE_SETTINGS"] = _ => FakeSql.Sets([new
        {
            FileName = "HomePageBanner", FilePath = "https://loginzed.msme.gov.in/" + stored.Replace('\\', '/'), CreatedDate = new DateTime(2026, 10, 1, 9, 30, 0),
        }]);
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/page-settings");
        Assert.True(settings.GetProperty("hasBanner").GetBoolean());
        var image = await client.GetAsync(settings.GetProperty("imageUrl").GetString());
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);

        // The public login page gets the same file from the storage root, not the old site's URL (not served by V4).
        var anonymous = _host.CreateClient();
        var banner = (await anonymous.GetFromJsonAsync<JsonElement>("/api/msme/auth/banner")).GetProperty("imageUrl").GetString()!;
        Assert.StartsWith("/api/msme/auth/banner/image?v=Banner_", banner);
        var publicImage = await anonymous.GetAsync(banner);
        Assert.Equal(HttpStatusCode.OK, publicImage.StatusCode);
        Assert.Equal("image/png", publicImage.Content.Headers.ContentType?.MediaType);

        // A recorded banner whose file is not in the storage root (only on the old site): no URL, the page's default shows.
        _host.Sql.Procs["SP_MASTER_GET_HOME_PAGE_SETTINGS"] = _ => FakeSql.Sets([new
        {
            FileName = "HomePageBanner", FilePath = "https://zedstaging.qcin.org/Images/HomePage/Banner_20260820121144.png", CreatedDate = new DateTime(2026, 8, 20),
        }]);
        Assert.Equal(JsonValueKind.Null, (await anonymous.GetFromJsonAsync<JsonElement>("/api/msme/auth/banner")).GetProperty("imageUrl").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/api/msme/auth/banner/image")).StatusCode);
    }
}
