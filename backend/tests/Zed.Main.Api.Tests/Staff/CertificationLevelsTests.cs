using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Masters;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Administration → Certification Levels (ZED-X and the boxes), certificate numbers, and NIC sector-wise parameters.</summary>
public sealed class CertificationLevelsTests : IDisposable
{
    private const string Url = "/api/staff/settings/levels";
    private readonly TestHost _host = new();

    private static readonly CertificationLevel[] Stored =
    [
        new("Bronze", "Bronze", 10, "First step", null, null, true, "Desktop", 36, true, 15, "{DDMMYYYY}_{ZEDNO}", null, null, null),
        new("Gold", "Gold", 30, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, null),
        new("ZEDX", "ZED-X", 40, "Open to every MSME", null, null, false, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, 75000),
    ];

    public CertificationLevelsTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries[CertificationLevels.Sql] = _ => Stored.Cast<object>().ToList();
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "24", SectorName = "Basic metals", OrderNo = 1 }, new { Id = 2, SectorCode = "62", SectorName = "IT services", OrderNo = 2 }]);
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = args => FakeSql.Arg(args, "SectionType") == "ZEDX"
            ? FakeSql.Sets([new { Id = 7, SectionType = "ZEDX", SectionCode = "X1", SectionName = "Digital", iButton = "", NicSectors = "24,62" }])
            : FakeSql.Sets([]);
    }

    public void Dispose() => _host.Dispose();

    private static object Level(string name = "ZED-X", string format = "ZX/{YYYY}/{ZEDNO}", object? extra = null) => new
    {
        name, description = "Open to every MSME", comment = "Fee Rs. 75,000", isEnabled = true, assessmentMode = "Site", validityMonths = 36,
        surveillanceEnabled = true, firstSurveillanceMonths = 12, certNoFormat = format, certNoFormatManufacturing = "ZXM/{YYYY}/{ZEDNO}",
        certNoFormatService = "", fee = 75000,
    };

    /// <summary>2026-12-18 (Admin review V9): a failed read does not fall back to the built-in levels (36 months, old flows).</summary>
    [Fact]
    public async Task A_failed_read_uses_the_levels_last_read_not_the_built_in_ones()
    {
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Assert.Contains(await CertificationLevels.AllAsync(_host.Sql, log, default), l => l.Code == "ZEDX");
        _host.Sql.Queries[CertificationLevels.Sql] = _ => throw new LevelsReadFailed();
        var again = await CertificationLevels.AllAsync(_host.Sql, log, default);
        Assert.NotSame(CertificationLevels.BuiltIn, again);
        Assert.NotEmpty(again);
    }

    private sealed class LevelsReadFailed : System.Data.Common.DbException;

    [Fact]
    public void Certificate_numbers_follow_the_format_and_its_category()
    {
        var date = new DateTime(2026, 10, 29);
        Assert.Equal("29102026_129350", CertificateNumbers.Format(CertificateNumbers.Default, date, "ZEDMSME129350", "Bronze", null));
        Assert.Equal("ZX-M-2026-ZEDMSME129350", CertificateNumbers.Format("ZX-{CAT}-{YYYY}-{ZEDID}", date, "ZEDMSME129350", "ZEDX", "Manufacturing"));
        var level = Stored[2] with { CertNoFormatManufacturing = "ZXM/{ZEDNO}" };
        Assert.Equal("ZXM/{ZEDNO}", CertificateNumbers.FormatFor(level, "Manufacturing"));
        Assert.Equal("{DDMMYYYY}_{ZEDNO}", CertificateNumbers.FormatFor(level, "Services"));
        Assert.Null(CertificateNumbers.Problem("{DD}{MM}{YY}-{LEVEL}-{ZEDNO}"));
        Assert.Contains("{ZEDID} or {ZEDNO}", CertificateNumbers.Problem("{DDMMYYYY}"));
        Assert.Contains("not a known part", CertificateNumbers.Problem("{DATE}_{ZEDNO}"));
        Assert.Contains("letters, digits", CertificateNumbers.Problem("<b>{ZEDNO}"));
    }

    [Fact]
    public async Task The_admin_lists_edits_switches_and_adds_levels()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await (await UsersMastersLogin.SignInAsync(_host, "MASTER1")).GetAsync(Url)).StatusCode);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>(Url);
        Assert.True(list.GetProperty("stored").GetBoolean());
        var zedx = list.GetProperty("levels")[2];
        Assert.Equal("ZED-X", zedx.GetProperty("level").GetProperty("name").GetString());
        Assert.Matches(@"^\d{8}_M000123$", zedx.GetProperty("sample").GetString());
        Assert.Equal("/Images/Dashboard/bronze.png", list.GetProperty("levels")[0].GetProperty("logoUrl").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Url}/Platinum", Level())).StatusCode);
        Assert.Contains("{ZEDID} or {ZEDNO}", await (await admin.PutAsJsonAsync($"{Url}/zedx", Level(format: "ZX-{YYYY}"))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Level())).StatusCode);
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);
        Assert.Equal(("ZEDX", "ZX/{YYYY}/{ZEDNO}", "ZXM/{YYYY}/{ZEDNO}", null, "ADMIN1"),
            (FakeSql.Arg(update.Args, "Code"), FakeSql.Arg(update.Args, "CertNoFormat"), FakeSql.Arg(update.Args, "CertNoFormatManufacturing"),
             FakeSql.Arg(update.Args, "CertNoFormatService"), FakeSql.Arg(update.Args, "UpdatedBy")));

        var off = await admin.PutAsJsonAsync($"{Url}/Gold/enabled", new { enabled = false });
        Assert.Contains("Gold is disabled", await off.Content.ReadAsStringAsync());
        Assert.Equal("False", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.SwitchSql).Args, "Enabled"));

        var bad = new Dictionary<string, object?>(JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(Level("Platinum")))!) { ["code"] = "9X" };
        Assert.Contains("2 to 20 letters", await (await admin.PostAsJsonAsync(Url, bad)).ProblemTitle());
        bad["code"] = "ZedX";
        Assert.Contains("already exists", await (await admin.PostAsJsonAsync(Url, bad)).ProblemTitle());
        bad["code"] = "Platinum";
        var added = await admin.PostAsJsonAsync(Url, bad);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Contains("Add its questionnaire", await added.Content.ReadAsStringAsync());
        Assert.Equal("Platinum", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.InsertSql).Args, "Code"));
    }

    [Fact]
    public async Task The_admin_sets_the_surveillance_schedule_of_a_new_level()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(int validity = 36, int count = 2, string mode = "Site", bool? autoApply = null, int? suspendRounds = null)
        {
            var b = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(Level()))!;
            b["validityMonths"] = validity;
            b["firstSurveillanceMonths"] = 15;
            b["surveillanceCount"] = count;
            b["surveillanceIntervalMonths"] = 12;
            b["surveillanceNoticeMonths"] = 4;
            b["surveillanceReminders"] = 2;
            b["surveillanceReminderEveryMonths"] = 1;
            b["surveillanceSuspendAfterMonths"] = 1;
            b["surveillanceWithdrawAfterDays"] = 64;
            b["assessmentMode"] = mode;
            b["surveillanceAutoApply"] = autoApply;
            b["surveillanceSuspendRounds"] = suspendRounds;
            return b;
        }

        // The second surveillance (15 + 12 = 27 months) must be due before a 24-month certificate expires.
        Assert.Contains("expires", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(validity: 24))).ProblemTitle());
        Assert.Contains("1 to 5", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(count: 6))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body())).StatusCode);
        var zedx = Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql).Args;
        Assert.Equal(("2", "12", "4", "2", "1", "1", "64"),
            (FakeSql.Arg(zedx, "SurveillanceCount"), FakeSql.Arg(zedx, "SurveillanceIntervalMonths"), FakeSql.Arg(zedx, "SurveillanceNoticeMonths"),
             FakeSql.Arg(zedx, "SurveillanceReminders"), FakeSql.Arg(zedx, "SurveillanceReminderEveryMonths"),
             FakeSql.Arg(zedx, "SurveillanceSuspendAfterMonths"), FakeSql.Arg(zedx, "SurveillanceWithdrawAfterDays")));

        Assert.Null(FakeSql.Arg(zedx, "SurveillanceSuspendRounds"));
        Assert.Equal("False", FakeSql.Arg(zedx, "SurveillanceAutoApply"));

        // Bronze / Silver / Gold (0037): run by the V4 schedule, so their schedule is stored as ZED-X's.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/gold", Body(count: 2, suspendRounds: 1))).StatusCode);
        var gold = _host.Sql.Calls.Last(c => c.Name == CertificationLevelsController.UpdateSql).Args;
        Assert.Equal(("2", "64", "1"), (FakeSql.Arg(gold, "SurveillanceCount"), FakeSql.Arg(gold, "SurveillanceWithdrawAfterDays"), FakeSql.Arg(gold, "SurveillanceSuspendRounds")));

        // Only Bronze is applied for by the portal (the legacy apply records a zero payment), and only on a reminder.
        Assert.Contains("Only a Bronze", await (await admin.PutAsJsonAsync($"{Url}/gold", Body(autoApply: true))).ProblemTitle());
        Assert.Contains("Only a Bronze", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(count: 1, mode: "Desktop", autoApply: true))).ProblemTitle());
        var noReminder = Body(count: 1, mode: "Desktop", autoApply: true, suspendRounds: 0);
        noReminder["surveillanceReminders"] = 0;
        Assert.Contains("reminder", await (await admin.PutAsJsonAsync($"{Url}/bronze", noReminder)).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/bronze", Body(count: 1, mode: "Desktop", autoApply: true, suspendRounds: 0))).StatusCode);
        var bronze = _host.Sql.Calls.Last(c => c.Name == CertificationLevelsController.UpdateSql).Args;
        Assert.Equal(("1", "True", "0"), (FakeSql.Arg(bronze, "SurveillanceCount"), FakeSql.Arg(bronze, "SurveillanceAutoApply"), FakeSql.Arg(bronze, "SurveillanceSuspendRounds")));
        Assert.Equal(3, _host.Sql.Calls.Count(c => c.Name == CertificationLevelsController.UpdateSql));
    }

    [Fact]
    public async Task A_logo_must_be_a_real_image_and_msmes_see_only_enabled_levels()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var fake = new MultipartFormDataContent { { new ByteArrayContent("<svg/>"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "file", "x.png" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"{Url}/ZEDX/logo", fake)).StatusCode);
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];
        var logo = new MultipartFormDataContent { { new ByteArrayContent(png) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "file", "zedx.png" } };
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{Url}/ZEDX/logo", logo)).StatusCode);
        Assert.Equal(png, File.ReadAllBytes(Path.Combine(_host.StorageRoot, "Uploads", "Levels", "ZEDX.png")));
        Assert.Equal("Uploads/Levels/ZEDX.png", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.LogoSql).Args, "LogoPath"));

        var levels = await (await _host.CreateBrowserAsync()).GetFromJsonAsync<JsonElement>("/api/public/levels");
        Assert.Equal(["Bronze", "Gold"], levels.EnumerateArray().Select(l => l.GetProperty("code").GetString()));
    }

    [Fact]
    public void The_dashboard_card_gets_the_surveillance_schedule()
    {
        var gold = new CertificationLevel("Gold", "Gold", 30, null, null, null, true, "Site", 36, true, 12, "{DDMMYYYY}_{ZEDNO}", null, null, null);
        // Gold: its schedule as any level's (the V4 schedule runs it since 0037).
        Assert.Equal(new PublicLevelsController.PublicSurveillance(12, 2, 12), PublicLevelsController.SurveillanceOf(gold));
        // ZED-X: the Admin's schedule, the Silver / Gold values where not set.
        var zedx = gold with { Code = "ZEDX", FirstSurveillanceMonths = null, SurveillanceCount = 3 };
        Assert.Equal(new PublicLevelsController.PublicSurveillance(15, 3, 12), PublicLevelsController.SurveillanceOf(zedx));
        Assert.Null(PublicLevelsController.SurveillanceOf(zedx with { SurveillanceEnabled = false }));
    }

    [Fact]
    public async Task Zedx_parameters_are_sector_wise()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var levels = await admin.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameter-levels");
        Assert.Contains(levels.EnumerateArray(), l => l.GetProperty("code").GetString() == "ZEDX" && !l.GetProperty("isEnabled").GetBoolean());

        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/zedx");
        Assert.Equal(["24", "62"], list[0].GetProperty("nicSectors").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/masters/parameters/Platinum")).StatusCode);

        Assert.Contains("NIC sector 99", await (await admin.PostAsJsonAsync("/api/staff/masters/parameters/ZEDX",
            new { sectionCode = "2", sectionName = "Energy", nicSectors = new[] { "99" } })).ProblemTitle());
        // 2026-11-13: a code with letters breaks the legacy procedures (CAST(SectionCode AS int)).
        Assert.Equal("The parameter code must be a number, e.g. 1.", await (await admin.PostAsJsonAsync("/api/staff/masters/parameters/ZEDX",
            new { sectionCode = "P2", sectionName = "Energy", nicSectors = new[] { "62" } })).ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/masters/parameters/ZEDX",
            new { sectionCode = "02", sectionName = "Energy", nicSectors = new[] { "62", "24", "62" } })).StatusCode);
        var byCode = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.NicSectorsByCodeSql);
        Assert.Equal(("ZEDX", "2", "24,62"), (FakeSql.Arg(byCode.Args, "SectionType"), FakeSql.Arg(byCode.Args, "SectionCode"), FakeSql.Arg(byCode.Args, "NicSectors")));

        // No sectors chosen: all sectors (NULL).
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/ZEDX/7", new { sectionName = "Digital", nicSectors = Array.Empty<string>() })).StatusCode);
        var byId = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.NicSectorsByIdSql);
        Assert.Equal(("7", null), (FakeSql.Arg(byId.Args, "Id"), FakeSql.Arg(byId.Args, "NicSectors")));
        // Not sent: whether it is assessed in surveillance stays as it is.
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffMastersController.SurveillanceByIdSql || c.Name == StaffMastersController.SurveillanceByCodeSql);
    }

    [Fact]
    public async Task The_admin_chooses_the_parameters_assessed_in_surveillance()
    {
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets([
            new { Id = 7, SectionType = "ZEDX", SectionCode = "X1", SectionName = "Digital", iButton = "", NicSectors = "", SurveMandatories = "Yes" },
            new { Id = 8, SectionType = "ZEDX", SectionCode = "X2", SectionName = "Energy", iButton = "", NicSectors = "", SurveMandatories = (string?)null }]);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/ZEDX");
        Assert.Equal([true, false], list.EnumerateArray().Select(p => p.GetProperty("inSurveillance").GetBoolean()));

        // Legacy Sections.SurveMandatories: 'Yes' or NULL, as Gold's (the surveillance payment copies the 'Yes' ones).
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/staff/masters/parameters/ZEDX",
            new { sectionCode = "3", sectionName = "Water", inSurveillance = true })).StatusCode);
        var add = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.SurveillanceByCodeSql).Args;
        Assert.Equal(("ZEDX", "3", "Yes"), (FakeSql.Arg(add, "SectionType"), FakeSql.Arg(add, "SectionCode"), FakeSql.Arg(add, "SurveMandatories")));

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/ZEDX/7", new { sectionName = "Digital", inSurveillance = false })).StatusCode);
        var off = Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.SurveillanceByIdSql).Args;
        Assert.Equal(("7", null), (FakeSql.Arg(off, "Id"), FakeSql.Arg(off, "SurveMandatories")));
        // Unchanged: nothing written.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/masters/parameters/ZEDX/8", new { sectionName = "Energy", inSurveillance = false })).StatusCode);
        Assert.Single(_host.Sql.Calls, c => c.Name == StaffMastersController.SurveillanceByIdSql);
    }

    [Fact]
    public async Task A_level_saves_its_assessment_flow_and_surveillance_mode_and_every_level_may_have_every_flow()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(string flow, string mode = "Remote") => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["assessmentFlow"] = flow, ["surveillanceMode"] = mode,
        };
        // An unknown flow is refused; nothing written.
        Assert.Equal("Please choose how the level is assessed.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body("Phone"))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);
        // 2026-11-15: Bronze may have a visit and Gold may be Desktop only (migration 0078 routes them).
        Assert.Null(LevelFlows.Problem("Onsite", "Remote", "Bronze"));
        Assert.Null(LevelFlows.Problem("Desktop", "Remote", "Gold"));

        // Desktop only: the old AssessmentMode follows the flow; the flow and the mode are saved after the level's row.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body("Desktop"))).StatusCode);
        Assert.Equal("Desktop", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql).Args, "AssessmentMode"));
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == LevelFlows.SaveSql).Args;
        Assert.Equal(("ZEDX", "Desktop", "Remote"), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "AssessmentFlow"), FakeSql.Arg(saved, "SurveillanceMode")));

        // The list shows each level's flow: as before when nothing is stored (Bronze Desktop only, the others Desktop + Onsite).
        var levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels");
        Assert.Equal("Desktop", levels[0].GetProperty("assessmentFlow").GetString());
        Assert.Equal("DesktopOnsite", levels[1].GetProperty("assessmentFlow").GetString());
        Assert.Equal("Remote", levels[1].GetProperty("surveillanceMode").GetString());
    }

    /// <summary>
    /// 2026-11-27 (migration 0117): a level's flow may change while units are being assessed; they keep the flow they started with
    /// (pinned before the new one is saved), and the message says so. (Earlier that day the change was refused.)
    /// </summary>
    [Fact]
    public async Task A_flow_change_pins_the_units_in_progress_and_says_so()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        _host.Sql.Queries[CertificationLevelsController.InProgressCountSql] = _ => [3];
        Dictionary<string, object?> Body(string flow) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["assessmentFlow"] = flow, ["surveillanceMode"] = "Remote",
        };

        // ZED-X is Desktop + Onsite (nothing stored): changed to Desktop only, its 3 units in progress keep Desktop + Onsite.
        var saved = await admin.PutAsJsonAsync($"{Url}/zedx", Body("Desktop"));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var message = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        Assert.Contains("3 units being assessed keep Desktop + Onsite; new applications follow Desktop only.", message);
        var pin = Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.PinInProgressSql).Args;
        Assert.Equal(("ZEDX", "DesktopOnsite"), (FakeSql.Arg(pin, "Code"), FakeSql.Arg(pin, "Flow")));
        // The units are pinned before the new flow is saved.
        var calls = _host.Sql.Calls.Select(c => c.Name).ToList();
        Assert.True(calls.IndexOf(CertificationLevelsController.PinInProgressSql) < calls.IndexOf(LevelFlows.SaveSql));

        // The flow unchanged: nothing pinned, no note.
        _host.Sql.Queries[LevelFlows.ReadSql] = _ => [new { Code = "ZEDX", AssessmentFlow = "Desktop", SurveillanceMode = "Remote" }];
        var again = await admin.PutAsJsonAsync($"{Url}/zedx", Body("Desktop"));
        Assert.DoesNotContain("being assessed", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.PinInProgressSql);
    }

    /// <summary>2026-11-16 (approved): the Admin sets each level's NC rounds (1-5) and days to close them (migration 0086).</summary>
    [Fact]
    public async Task A_level_saves_its_NC_rounds_and_days_and_the_list_shows_the_defaults_of_its_flow()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(string flow, int? rounds, int? days) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["assessmentFlow"] = flow, ["surveillanceMode"] = "Remote",
            ["ncRounds"] = rounds, ["ncDays"] = days,
        };
        // Six rounds (the records have five) and 0 days are refused; nothing written.
        Assert.Equal("NC rounds must be 1 to 5.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body("DesktopOnsite", 6, 60))).ProblemTitle());
        Assert.Equal("Days to close NCs must be 1 to 365.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body("DesktopOnsite", 5, 0))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body("DesktopRemote", 3, 45))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == LevelNcRules.SaveSql).Args;
        Assert.Equal(("ZEDX", "3", "45"), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "NcRounds"), FakeSql.Arg(saved, "NcDays")));

        // Nothing stored: 5 rounds; 30 days for Desktop only (Bronze), 60 for a flow with a visit (Gold).
        var levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels");
        Assert.Equal((5, 30), (levels[0].GetProperty("ncRounds").GetInt32(), levels[0].GetProperty("ncDays").GetInt32()));
        Assert.Equal((5, 60), (levels[1].GetProperty("ncRounds").GetInt32(), levels[1].GetProperty("ncDays").GetInt32()));

        // Stored values are shown as they are.
        _host.Sql.Queries[LevelNcRules.ReadSql] = _ => [new LevelNcRules.Row("Gold", 2, 90)];
        levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels");
        Assert.Equal((2, 90), (levels[1].GetProperty("ncRounds").GetInt32(), levels[1].GetProperty("ncDays").GetInt32()));
        Assert.Equal("remote", LevelNcRules.StageOf("DesktopRemote"));
        Assert.Equal("onsite", LevelNcRules.StageOf("Onsite"));
    }

    /// <summary>2026-12-18 (Admin review, F10): the NC mail's default days follow the case's own flow, not its level's.</summary>
    [Fact]
    public async Task The_nc_days_follow_the_cases_own_flow()
    {
        _host.Sql.Queries[CaseFlows.ReadSql] = _ => [new { AssessmentFlow = "DesktopOnsite" }];
        Assert.Equal((5, 60), await LevelNcRules.ForAsync(_host.Sql, "Bronze", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default, "ZEDMSME000001"));
        _host.Sql.Queries[CaseFlows.ReadSql] = _ => [new { AssessmentFlow = "Desktop" }];
        Assert.Equal((5, 30), await LevelNcRules.ForAsync(_host.Sql, "Gold", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, default, "ZEDMSME000001"));
    }

    /// <summary>2026-12-15 (the user: "Please make 15 days editable in admin"): each level's days to review a partial rejection (0171).</summary>
    [Fact]
    public async Task A_level_saves_its_partial_rejection_review_days()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(int? days) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["assessmentFlow"] = "DesktopOnsite", ["surveillanceMode"] = "Remote",
            ["ncRounds"] = 5, ["ncDays"] = 60, ["partialRejectDays"] = days,
        };
        Assert.Equal("Days to review a partial rejection must be 1 to 365.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(0))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == PartialRejection.SaveDaysSql);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(20))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == PartialRejection.SaveDaysSql).Args;
        Assert.Equal(("ZEDX", "20"), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "Days")));

        // Not set: 15; stored: as stored.
        var levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels");
        Assert.Equal(15, levels[0].GetProperty("partialRejectDays").GetInt32());
        _host.Sql.Queries[PartialRejection.LevelDaysSql] = _ => [new PartialRejection.LevelDaysRow("Gold", 30)];
        levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels");
        Assert.Equal(30, levels[1].GetProperty("partialRejectDays").GetInt32());
    }
    /// <summary>2026-12-18 (Admin review): the level order is the Admin's to set (an added level outranked ZED-X and Gold).</summary>
    [Fact]
    public async Task A_level_saves_its_order_each_level_its_own()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(int? order) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["orderNo"] = order,
        };
        Assert.Equal("Gold has this order already. Please choose another number.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(30))).ProblemTitle());
        Assert.Equal("The order must be 1 to 9999.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(0))).ProblemTitle());
        // Left out or unchanged: not written.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(40))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == CertificationLevelsController.OrderSql);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(45))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == CertificationLevelsController.OrderSql).Args;
        Assert.Equal(("ZEDX", "45"), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "OrderNo")));
        Assert.Contains("ZED_SURVEILLANCE.dbo.SectionTypes", CertificationLevelsController.OrderSql);
    }

    /// <summary>2026-11-18: the Admin sets each level's man-days for the site assessment and the surveillance visit (migration 0101).</summary>
    [Fact]
    public async Task A_level_saves_its_man_days_and_the_list_shows_them()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(int? manDays, int? surveillanceManDays) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["manDays"] = manDays, ["surveillanceManDays"] = surveillanceManDays,
        };
        Assert.Equal("Man-days (assessment) must be 1 to 30.", await (await admin.PutAsJsonAsync($"{Url}/zedx", Body(31, null))).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == LevelManDays.SaveSql);

        // Left out: nothing written; 0 clears a value; one left out keeps the stored one.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(null, null))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == LevelManDays.SaveSql);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(2, 0))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == LevelManDays.SaveSql).Args;
        Assert.Equal(("ZEDX", "2", null), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "ManDays"), FakeSql.Arg(saved, "SurveillanceManDays")));

        _host.Sql.Queries[LevelManDays.ReadSql] = _ => [new LevelManDays.Row("ZEDX", 2, 4), new LevelManDays.Row("Gold", 3, null)];
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(5, null))).StatusCode);
        saved = _host.Sql.Calls.Last(c => c.Name == LevelManDays.SaveSql).Args;
        Assert.Equal(("5", "4"), (FakeSql.Arg(saved, "ManDays"), FakeSql.Arg(saved, "SurveillanceManDays")));

        var gold = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels").EnumerateArray()
            .Single(l => l.GetProperty("level").GetProperty("code").GetString() == "Gold");
        Assert.Equal(3, gold.GetProperty("manDays").GetInt32());
        Assert.Equal(JsonValueKind.Null, gold.GetProperty("surveillanceManDays").ValueKind);
    }

    /// <summary>2026-12-03: the Admin opens a level to Manufacturing or Services units only (migration 0124); the cards and the
    /// MSME dashboard's level list show it.</summary>
    [Fact]
    public async Task A_level_update_with_a_part_that_fails_is_not_saved_at_all()
    {
        // 2026-12-13 (Admin audit follow-up P2-1): Open to failed and the page said "saved" with the rest kept; now the whole update
        // runs in one transaction and is refused (the page then leaves the Surveillance copy alone).
        _host.Sql.Executes[LevelOpenTo.SaveSql] = (_, _) => throw new LevelDbException("Invalid column name 'OpenTo'.");
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var body = new Dictionary<string, object?>
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["openTo"] = "Services",
        };
        var r = await admin.PutAsJsonAsync($"{Url}/zedx", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("ZED-X was not saved, nothing was changed:" + LevelOpenTo.NotSaved, await r.ProblemTitle());
        // The row's UPDATE ran first (in the transaction the real executor rolls back).
        Assert.Contains(_host.Sql.Calls, c => c.Name == CertificationLevelsController.UpdateSql);
    }

    private sealed class LevelDbException(string message) : System.Data.Common.DbException(message);

    [Fact]
    public async Task A_level_saves_who_may_apply_and_the_lists_show_it()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(string? openTo) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["openTo"] = openTo,
        };
        // Left out: nothing written; "Both" clears it.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(null))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == LevelOpenTo.SaveSql);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body("services"))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == LevelOpenTo.SaveSql).Args;
        Assert.Equal(("ZEDX", "Services"), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "OpenTo")));
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body("Both"))).StatusCode);
        Assert.Null(FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == LevelOpenTo.SaveSql).Args, "OpenTo"));

        _host.Sql.Queries[LevelOpenTo.ReadSql] = _ => [new LevelOpenTo.Row("Gold", "Manufacturing"), new LevelOpenTo.Row("ZEDX", "anything")];
        var levels = (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels").EnumerateArray().ToList();
        string? OpenTo(IEnumerable<JsonElement> list, Func<JsonElement, string?> code, string level) =>
            list.Single(l => code(l) == level).GetProperty("openTo").GetString();
        Assert.Equal("Manufacturing", OpenTo(levels, l => l.GetProperty("level").GetProperty("code").GetString(), "Gold"));
        Assert.Null(OpenTo(levels, l => l.GetProperty("level").GetProperty("code").GetString(), "ZEDX"));

        var published = (await (await _host.CreateBrowserAsync()).GetFromJsonAsync<JsonElement>("/api/public/levels")).EnumerateArray().ToList();
        Assert.Equal("Manufacturing", OpenTo(published, l => l.GetProperty("code").GetString(), "Gold"));
    }

    [Fact]
    public void A_unit_may_apply_when_the_level_is_open_to_its_sector()
    {
        Assert.True(LevelOpenTo.Opens(null, "Services"));
        Assert.True(LevelOpenTo.Opens("Services", "services"));
        Assert.True(LevelOpenTo.Opens("Manufacturing", null));          // the unit's sector type is not known yet
        Assert.False(LevelOpenTo.Opens("Manufacturing", "Services"));
        Assert.Null(LevelOpenTo.Canonical("Both"));
    }

    /// <summary>2027-01-02 (rule 82, the user): the Admin sets how many Bronze units an assessor is given in a day; 10 when not set.</summary>
    [Fact]
    public async Task The_admin_sets_the_bronze_units_a_day()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        async Task<Dictionary<string, int?>> Shown() => (await admin.GetFromJsonAsync<JsonElement>(Url)).GetProperty("levels").EnumerateArray()
            .ToDictionary(l => l.GetProperty("level").GetProperty("code").GetString()!, l => l.GetProperty("bronzeUnitsPerDay") is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : (int?)null);
        var before = await Shown();
        Assert.Equal(10, before["Bronze"]);
        Assert.All(before.Where(l => l.Key != "Bronze"), l => Assert.Null(l.Value));
        _host.Sql.Queries[BronzeUnitsPerDay.ReadSql] = _ => [(int?)15];
        Assert.Equal(15, (await Shown())["Bronze"]);

        Dictionary<string, object?> Body(int units) => new()
        {
            ["name"] = "Bronze", ["isEnabled"] = true, ["assessmentMode"] = "Desktop", ["validityMonths"] = 24, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "B/{YYYY}/{ZEDNO}", ["fee"] = 10000, ["bronzeUnitsPerDay"] = units,
        };
        foreach (var bad in new[] { 0, -1, 1000 })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{Url}/Bronze", Body(bad))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == BronzeUnitsPerDay.SaveSql);
        var saved = await admin.PutAsJsonAsync($"{Url}/Bronze", Body(25));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        Assert.Equal("25", FakeSql.Arg(Assert.Single(_host.Sql.Calls, c => c.Name == BronzeUnitsPerDay.SaveSql).Args, "Units"));
    }

    /// <summary>2026-12-30 (migration 0310): the least hours on site: checked, saved, a value left out keeps the stored one, 0 clears it.</summary>
    [Fact]
    public async Task Least_hours_on_site_are_checked_and_saved()
    {
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, object?> Body(decimal? hours, decimal? surveillance) => new()
        {
            ["name"] = "ZED-X", ["isEnabled"] = true, ["assessmentMode"] = "Site", ["validityMonths"] = 36, ["surveillanceEnabled"] = false,
            ["certNoFormat"] = "ZX/{YYYY}/{ZEDNO}", ["fee"] = 75000, ["leastSiteHours"] = hours, ["surveillanceLeastSiteHours"] = surveillance,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(6.3m, null))).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == LevelSiteHours.SaveSql);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"{Url}/zedx", Body(6.5m, 0))).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name == LevelSiteHours.SaveSql).Args;
        Assert.Equal(("ZEDX", "6.5", null), (FakeSql.Arg(saved, "Code"), FakeSql.Arg(saved, "LeastSiteHours"), FakeSql.Arg(saved, "SurveillanceLeastSiteHours")));
    }
}
