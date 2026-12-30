using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Applicant;
using static Zed.Portal.Features.Incentives.SchemeEligibility;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-11-20 (incentive schemes, approved design, part B): the applicant's claim windows, the dashboard tiles, the draft, the
/// "Add more" items, the submission (amounts, documents, the staff workflow), the correction round and the FA card's levels.
/// </summary>
public sealed partial class MsmeIncentiveSchemesTests : IDisposable
{
    private const string Me = MsmeSchemesTestSupport.Me;
    private const string Code = "TU_DIRECT";
    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly FakeWorkflow _workflow = new();

    private int _benefits = 1;
    private readonly List<Dictionary<string, object?>> _schemes = [];
    private readonly List<object> _cards = [];
    private readonly List<object> _certs = [];
    private object? _handholding;
    private readonly List<Dictionary<string, object?>> _apps = [];
    private readonly ConcurrentQueue<object?> _submits = new();
    private readonly ConcurrentQueue<object?> _corrections = new();
    private string? _faCurrent = "Silver";
    private int _nextId = 100;
    private int _financial = 1;
    private DateTime? _registered = new DateTime(2025, 1, 1, 18, 45, 0);
    private readonly List<object> _legacyFa = [];
    private readonly List<object> _legacyTu = [];
    private readonly List<object> _archived = [];

    public MsmeIncentiveSchemesTests()
    {
        MsmeSchemesTestSupport.RegisterUsers(_host);
        var sql = _host.Sql;
        sql.Procs["SP_MSME_GET_DETAILS"] = args => MsmeSchemesTestSupport.MsmeDetails(FakeSql.Arg(args, "ZedId")!, _financial, _benefits);
        sql.Procs["SP_FINANCIAL_ASSISTANCE_GET_CURRENT_CERTIFICATE"] = _ => _faCurrent is null ? FakeSql.Sets() : FakeSql.Sets([new { CertificationType = _faCurrent }]);
        sql.Queries["SELECT Id, SchemeCode, SchemeJson"] = _ => { lock (_schemes) return _schemes.Select(s => (object)new Dictionary<string, object?>(s)).ToList(); };
        // The built-in schemes added (or upgraded) on first use land in the same list.
        sql.Procs[SchemeStore.InsertSql] = args =>
        {
            lock (_schemes)
                _schemes.Add(new()
                {
                    ["Id"] = (long)(_schemes.Count + 1), ["SchemeCode"] = FakeSql.Arg(args, "Code"), ["SchemeJson"] = FakeSql.Arg(args, "Json"),
                    ["Active"] = FakeSql.Arg(args, "Active") == "True", ["OrderNo"] = int.Parse(FakeSql.Arg(args, "OrderNo")!),
                });
            return FakeSql.Sets();
        };
        sql.Procs[SchemeStore.UpdateSql] = args =>
        {
            lock (_schemes)
            {
                var row = _schemes.First(s => (string?)s["SchemeCode"] == FakeSql.Arg(args, "Code"));
                row["SchemeJson"] = FakeSql.Arg(args, "Json");
                row["Active"] = FakeSql.Arg(args, "Active") == "True";
            }
            return FakeSql.Sets();
        };
        sql.Queries[SchemeEligibility.LegacyFaSql] = _ => _legacyFa;
        sql.Queries[SchemeEligibility.LegacyTuSql] = _ => _legacyTu;
        sql.Queries[SchemeEligibility.ArchivedSql] = _ => _archived;
        sql.Queries["SELECT DashboardCard AS Card, ActivatesAfter"] = _ => _cards;
        sql.Queries["SELECT TOP 1 M.EnterpriseType"] = _ => [new { EnterpriseType = "Micro", TwoDigitActivity = "24", RegisteredOn = _registered }];
        sql.Queries[SchemeEligibility.CertifiedSql] = _ => _certs;
        sql.Queries["SELECT TOP 1 CAST(Id AS varchar(20)) AS Ref"] = _ => _handholding is null ? [] : [_handholding];
        sql.Queries["SELECT TechnologyCode AS Code"] = args => FakeSql.Arg(args, "Sector") == "24"
            ? [new { Code = "T1", Name = "Solar rooftop", Description = "PV" }, new { Code = "T2", Name = "LED lighting", Description = (string?)null }]
            : [];
        sql.Queries["SELECT Id, ZedId, SchemeCode, SchemeLevel"] = args =>
        {
            lock (_apps)
            {
                var id = FakeSql.Arg(args, "Id");
                var code = FakeSql.Arg(args, "SchemeCode");
                return _apps.Where(a => id is not null ? a["Id"]!.ToString() == id : code is null || (string?)a["SchemeCode"] == code)
                    .OrderByDescending(a => (int)a["Id"]!).Select(a => (object)new Dictionary<string, object?>(a)).ToList();
            }
        };
        sql.Queries["INSERT INTO dbo.FinancialAssistance (ZedId, CertificationType, SchemeCode"] = args =>
        {
            lock (_apps)
            {
                var id = _nextId++;
                _apps.Add(App(id, "Draft", FakeSql.Arg(args, "SchemeLevel"), FakeSql.Arg(args, "SchemeCertNo"), FakeSql.Arg(args, "SchemeCode")));
                return [id];
            }
        };
        sql.Procs[MsmeIncentiveSchemesController.SaveAnswersSql] = args =>
        {
            lock (_apps) Find(int.Parse(FakeSql.Arg(args, "Id")!))["FormAnswers"] = FakeSql.Arg(args, "FormAnswers");
            return FakeSql.Sets();
        };
        sql.Procs[MsmeIncentiveSchemesController.SaveBankSql] = args =>
        {
            lock (_apps)
            {
                var a = Find(int.Parse(FakeSql.Arg(args, "Id")!));
                if ((string?)a["SchemeStatus"] == "Draft")
                {
                    a["FormAnswers"] = FakeSql.Arg(args, "FormAnswers");
                    foreach (var k in new[] { "AccountNo", "IfscCode", "BranchAddress", "BankName" }) a[k] = FakeSql.Arg(args, k);
                }
            }
            return FakeSql.Sets();
        };
        sql.Queries[MsmeIncentiveSchemesController.SubmitSql] = args =>
        {
            _submits.Enqueue(args);
            lock (_apps)
            {
                var a = Find(int.Parse(FakeSql.Arg(args, "Id")!));
                if ((string?)a["SchemeStatus"] != "Draft") return [0];
                a["SchemeStatus"] = "Submitted";
                a["FormAnswers"] = FakeSql.Arg(args, "FormAnswers");
                a["ClaimAmount"] = decimal.Parse(FakeSql.Arg(args, "ClaimAmount")!, System.Globalization.CultureInfo.InvariantCulture);
                a["EligibleAmount"] = FakeSql.Arg(args, "EligibleAmount");
                a["SubmittedOn"] = DateTime.Today;
                a["DocumentRule"] = FakeSql.Arg(args, "DocumentRule");
                foreach (var k in new[] { "SharePercent", "MaxAmount" })
                    a[k] = FakeSql.Arg(args, k) is { Length: > 0 } v ? decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : null;
                a["DatesCheckedFrom"] = string.IsNullOrEmpty(FakeSql.Arg(args, "DatesCheckedFrom")) ? null : _registered?.Date;
                return [1];
            }
        };
        sql.Queries[MsmeIncentiveSchemesController.CorrectionSql] = args =>
        {
            _corrections.Enqueue(args);
            lock (_apps)
            {
                var a = Find(int.Parse(FakeSql.Arg(args, "Id")!));
                if ((string?)a["SchemeStatus"] != "Correction") return [0];
                a["SchemeStatus"] = "Verifying";
                a["FormAnswers"] = FakeSql.Arg(args, "FormAnswers");
                if (FakeSql.Arg(args, "FormChecks") is { Length: > 0 } checks) a["FormChecks"] = checks;
                return [1];
            }
        };
        _app = _host.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ISchemeWorkflow>(_workflow)));
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    private Dictionary<string, object?> Find(int id) => _apps.First(a => (int)a["Id"]! == id);

    private static Dictionary<string, object?> App(int id, string status, string? level, string? cert, string? code = Code) => new()
    {
        ["Id"] = id, ["ZedId"] = Me, ["SchemeCode"] = code, ["SchemeLevel"] = level, ["SchemeCertNo"] = cert, ["SchemeStatus"] = status,
        ["VerificationStatus"] = status == "Paid" ? 6 : 1, ["FormAnswers"] = null, ["FormChecks"] = null, ["CreatedDate"] = DateTime.Today,
    };

    private void AddScheme(SchemeDefinition d, bool active = true) =>
        _schemes.Add(new() { ["Id"] = (long)(_schemes.Count + 1), ["SchemeCode"] = d.Code, ["SchemeJson"] = SchemeRules.Serialize(d), ["Active"] = active, ["OrderNo"] = _schemes.Count });

    private SchemeDefinition Stored(string code) => SchemeRules.Parse((string)_schemes.Single(s => (string?)s["SchemeCode"] == code)["SchemeJson"]!)!;

    private static object LegacyRow(int id, string level, int? status, DateTime created, string? invoice = null, string? certificate = null) =>
        new { Id = id, Level = level, VerificationStatus = status, CreatedOn = (DateTime?)created, InvoiceNo = invoice, CertificateNo = certificate };

    private void Certified(string level, string no, DateTime on, string? phase = null) =>
        _certs.Add(new { Certification = level, CertNo = no, CertifiedOn = on, Phase = phase });

    private async Task<HttpClient> SignInAsync()
    {
        var cookies = new System.Net.CookieContainer();
        var client = _app.CreateDefaultClient(new Xsrf(cookies, _app.Server.BaseAddress));
        (await client.GetAsync("/api/auth/me")).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/msme/auth/login", new { userId = Me, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<string> UploadAsync(HttpClient client, string section, int item, string field, byte[]? content = null, string code = Code)
    {
        var file = new ByteArrayContent(content ?? MsmeSchemesTestSupport.Pdf);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        var form = new MultipartFormDataContent
        {
            { new StringContent(section), "section" }, { new StringContent(item.ToString()), "item" }, { new StringContent(field), "field" }, { file, "file", "doc.pdf" },
        };
        return (await Json(await client.PostAsync($"/api/msme/incentive-schemes/{code}/documents", form))).GetProperty("fileName").GetString()!;
    }

    private static string Files(params string[] names) => JsonSerializer.Serialize(names);

    private static string Day(int offset) => DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd");

    private sealed record ItemBody(string Pick, Dictionary<string, string?> Values);

    private sealed record SubmitBody(object? Account, string[] Cheque, bool UnitConfirmed, bool Declaration);

    private async Task<ItemBody> TechnologyAsync(HttpClient client, int index, string pick = "T1", decimal amount = 240000m, string? purchased = null) => new(
        pick,
        new Dictionary<string, string?>
        {
            ["manufacturer"] = "Acme Solar", ["model"] = "S-200", ["purchased_on"] = purchased ?? Day(-3), ["supplier"] = "Acme",
            ["invoice_no"] = "INV-" + index, ["invoice_date"] = Day(-3), ["amount_paid"] = amount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["payment_mode"] = "Online",
            ["technology_picture"] = Files(await UploadAsync(client, "technologies", index, "technology_picture")),
            ["invoice_copy"] = Files(await UploadAsync(client, "technologies", index, "invoice_copy")),
        });

    // ----- claim windows (the rules the tiles and the page use) -----

    private static UnitFacts Unit(IReadOnlyList<Certificate>? certs = null, bool benefits = true, HandholdingRow? hh = null) =>
        new(Me, "Micro", "24", benefits, new DateTime(2025, 1, 1), certs ?? [], [], hh);

    private static Certificate Cert(string level, string no, int rank) => new(level, no, new DateTime(2026, 11, 1), null, rank);

    private static SchemeApplications.Row Row(int id, string status, string level, string cert) =>
        new() { Id = id, SchemeCode = Code, SchemeStatus = status, SchemeLevel = level, SchemeCertNo = cert, VerificationStatus = status == "Paid" ? 6 : 1 };

    [Theory]
    [InlineData("24 - Manufacture of basic metals", "24")]
    [InlineData("24", "24")]
    [InlineData(" 10-Food products", "10")]
    [InlineData("Manufacturing", null)]
    [InlineData(null, null)]
    public void Technologies_are_matched_on_the_sector_code(string? activity, string? code) =>
        // 2026-11-23 (end-to-end run): Masters stores "24-Name", the unit "24 - Name"; the SQL matches ",24-" on the code.
        Assert.Equal(code, Zed.Portal.Features.Incentives.Applicant.MsmeIncentiveSchemesController.SectorCode(activity));

    [Fact]
    public void Windows_follow_the_levels_upgrades_payments_and_recertification()
    {
        var d = SchemeTemplates.TechnologyUpgradation() with { Activation = new() { Mode = SchemeRules.Levels, Levels = ["Bronze", "Silver"] } };

        var s = ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), []);
        Assert.Equal((ApplicantState.Open, "Bronze", "B-1"), (s.State, s.Window!.Level, s.Window.CertRef));
        Assert.Equal(80m, s.Window.Grade!.SharePercent);   // by enterprise size: Micro

        // Paid for Bronze B-1: availed; an upgrade to Silver opens Silver; a re-certification (B-2) opens Bronze again.
        IReadOnlyList<SchemeApplications.Row> paid = [Row(1, "Paid", "Bronze", "B-1")];
        Assert.Equal(ApplicantState.Availed, ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), paid).State);
        var up = ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1), Cert("Silver", "S-1", 2)]), paid);
        Assert.Equal((ApplicantState.Open, "Silver", "S-1"), (up.State, up.Window!.Level, up.Window.CertRef));
        Assert.Equal(ApplicantState.Open, ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-2", 1)]), paid).State);

        // Gold (not covered) closes it; with a paid claim it shows availed, without it is locked.
        var gold = ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1), Cert("Gold", "G-1", 3)]), []);
        Assert.Equal((ApplicantState.Locked, "levelNotCovered"), (gold.State, gold.Note));
        Assert.Equal(ApplicantState.Availed, ApplicantState.Of(d, Unit(certs: [Cert("Gold", "G-1", 3)]), paid).State);

        // In progress and on hold; rejected may apply again.
        Assert.Equal(ApplicantState.Progress, ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), [Row(2, "Verifying", "Bronze", "B-1")]).State);
        Assert.Equal(ApplicantState.OnHold, ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), [Row(2, "OnHold", "Bronze", "B-1")]).State);
        Assert.Equal(ApplicantState.Open, ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), [Row(2, "Rejected", "Bronze", "B-1")]).State);
        var draft = ApplicantState.Of(d, Unit(certs: [Cert("Bronze", "B-1", 1)]), [Row(3, "Draft", "Bronze", "B-1")]);
        Assert.Equal((ApplicantState.Open, 3), (draft.State, draft.Application!.Id));

        // No benefits; registration; handholding.
        Assert.Equal("notEligible", ApplicantState.Of(d, Unit(benefits: false, certs: [Cert("Bronze", "B-1", 1)]), []).Note);
        Assert.Equal(ApplicantState.Open, ApplicantState.Of(d with { Activation = new() { Mode = SchemeRules.Registration } }, Unit(), []).State);
        Assert.Equal("handholding", ApplicantState.Of(d with { Activation = new() { Mode = SchemeRules.Handholding } }, Unit(), []).Note);
        var hh = ApplicantState.Of(d with { Activation = new() { Mode = SchemeRules.Handholding } }, Unit(hh: new HandholdingRow("77", new DateTime(2026, 10, 1))), []).Window!;
        Assert.Equal(("Handholding", "77"), (hh.Level, hh.CertRef));
    }

    [Fact]
    public async Task Dashboard_lists_active_schemes_with_their_state_the_direct_tu_scheme_and_the_fa_scheme()
    {
        AddScheme(SchemeTemplates.TechnologyUpgradation());
        AddScheme(SchemeTemplates.FinancialAssistance("GREEN") with { Card = new() { Title = "Green", Icon = "star" } });
        AddScheme(SchemeTemplates.FinancialAssistance("OFF"), active: false);
        _cards.Add(new { Card = "TECHNOLOGY_UPGRADATION", ActivatesAfter = (string?)null, RecommendationRequired = false, DirectSchemeCode = Code });
        _cards.Add(new { Card = "FINANCIAL_ASSISTANCE", ActivatesAfter = "Bronze,Gold", RecommendationRequired = (bool?)null, DirectSchemeCode = (string?)null });
        Certified("Bronze", "B-1", new DateTime(2026, 11, 1));
        _apps.Add(App(7, "Verifying", "Bronze", "B-1", "GREEN"));

        var json = await Json(await (await SignInAsync()).GetAsync("/api/msme/incentive-schemes"));
        var schemes = json.GetProperty("schemes").EnumerateArray().ToList();
        // The two built-in schemes are on their cards, never tiles of their own.
        Assert.Equal(["GREEN"], schemes.Select(s => s.GetProperty("code").GetString()));
        Assert.Equal("progress", schemes[0].GetProperty("state").GetString());
        Assert.Equal(7, schemes[0].GetProperty("applicationId").GetInt32());
        var tu = json.GetProperty("tu");
        Assert.True(tu.GetProperty("direct").GetBoolean());
        Assert.False(tu.GetProperty("legacy").GetBoolean());
        Assert.Equal("open", tu.GetProperty("scheme").GetProperty("state").GetString());
        Assert.Equal("Bronze", tu.GetProperty("scheme").GetProperty("level").GetString());
        Assert.Equal(80, tu.GetProperty("scheme").GetProperty("grade").GetProperty("sharePercent").GetDecimal());
        var fa = json.GetProperty("fa");
        Assert.Equal(("FA", "open", false), (fa.GetProperty("scheme").GetProperty("code").GetString(), fa.GetProperty("scheme").GetProperty("state").GetString(),
            fa.GetProperty("legacy").GetBoolean()));
        Assert.Equal(["Bronze", "Gold"], fa.GetProperty("scheme").GetProperty("activationLevels").EnumerateArray().Select(e => e.GetString()));

        // 2026-11-20: a suspended Silver certificate (higher than the active Bronze) closes the windows (2026-12-29: with its reason).
        Certified("Silver", "S-1", new DateTime(2026, 11, 10), "SUSPENDED");
        json = await Json(await (await SignInAsync()).GetAsync("/api/msme/incentive-schemes"));
        Assert.Equal(("locked", "certificateSuspended"), (json.GetProperty("tu").GetProperty("scheme").GetProperty("state").GetString(),
            json.GetProperty("tu").GetProperty("scheme").GetProperty("note").GetString()));
        Assert.Equal(("Silver", "Your Silver certificate is suspended. The scheme opens again once the certificate is active."),
            (json.GetProperty("tu").GetProperty("scheme").GetProperty("certificateLevel").GetString(), json.GetProperty("tu").GetProperty("scheme").GetProperty("message").GetString()));
        _certs.RemoveAt(1);

        // Benefits withdrawn: locked with the reason.
        _benefits = 0;
        json = await Json(await (await SignInAsync()).GetAsync("/api/msme/incentive-schemes"));
        Assert.Equal(("locked", "notEligible"), (json.GetProperty("tu").GetProperty("scheme").GetProperty("state").GetString(),
            json.GetProperty("tu").GetProperty("scheme").GetProperty("note").GetString()));
        Assert.Equal("locked", json.GetProperty("fa").GetProperty("scheme").GetProperty("state").GetString());
    }

    // ----- 2026-11-20: Financial Assistance on the framework -----

    private void FaCard(string levels = "Bronze,Silver,Gold") =>
        _cards.Add(new { Card = "FINANCIAL_ASSISTANCE", ActivatesAfter = levels, RecommendationRequired = (bool?)null, DirectSchemeCode = (string?)null });

    [Fact]
    public async Task The_financial_assistance_card_opens_the_built_in_scheme_added_on_first_use()
    {
        FaCard("Bronze,ZEDX");
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        var fa = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("fa");
        Assert.Equal(("FA", "open"), (fa.GetProperty("scheme").GetProperty("code").GetString(), fa.GetProperty("scheme").GetProperty("state").GetString()));

        // Stored once, switched on, opening after the card's levels and graded for each (ZED-X: a copy of the first row).
        await client.GetAsync("/api/msme/incentive-schemes");
        Assert.Single(_schemes, s => (string?)s["SchemeCode"] == SchemeTemplates.FaCode);
        Assert.True((bool)_schemes.Single(s => (string?)s["SchemeCode"] == SchemeTemplates.FaCode)["Active"]!);
        var stored = Stored(SchemeTemplates.FaCode);
        Assert.Equal(["Bronze", "ZEDX"], stored.Activation.Levels);
        Assert.Contains(stored.Grading.Rows, r => r.Key == "ZEDX" && r.SharePercent == 75);
        // The direct TU scheme is added too, switched off.
        Assert.False((bool)_schemes.Single(s => (string?)s["SchemeCode"] == Code)["Active"]!);

        // The page: the FA form with its own texts; the draft is for the Bronze certificate.
        var page = await Json(await client.GetAsync("/api/msme/incentive-schemes/FA"));
        Assert.Equal(SchemeTemplates.FaDisclaimer.Trim(), page.GetProperty("scheme").GetProperty("disclaimer").GetString());
        Assert.Equal(SchemeTemplates.DeclarationText, page.GetProperty("scheme").GetProperty("declaration").GetString());
        page = await Json(await client.PostAsync("/api/msme/incentive-schemes/FA/draft", null));
        Assert.Equal(("Draft", "Bronze"), (page.GetProperty("application").GetProperty("status").GetString(), page.GetProperty("application").GetProperty("level").GetString()));
        Assert.Equal("B-1", _apps.Single()["SchemeCertNo"]);
    }

    [Fact]
    public async Task A_legacy_financial_assistance_in_progress_finishes_on_the_old_page()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        // Made on the old page for Bronze, still with the agency.
        _legacyFa.Add(LegacyRow(9, "Bronze", 2, DateTime.Today.AddDays(-40)));
        var client = await SignInAsync();
        var fa = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("fa");
        Assert.True(fa.GetProperty("legacy").GetBoolean());
        Assert.Equal(("locked", "legacyInProgress"), (fa.GetProperty("scheme").GetProperty("state").GetString(), fa.GetProperty("scheme").GetProperty("note").GetString()));
        var r = await client.PostAsync("/api/msme/incentive-schemes/FA/draft", null);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("earlier application", await r.ProblemTitle());

        // Rejected (no longer read): the framework opens for Silver.
        _legacyFa.Clear();
        fa = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("fa");
        Assert.Equal(("open", false), (fa.GetProperty("scheme").GetProperty("state").GetString(), fa.GetProperty("legacy").GetBoolean()));
    }

    [Fact]
    public async Task A_legacy_financial_assistance_paid_is_the_claim_of_its_level_and_certificate()
    {
        FaCard();
        Certified("Bronze", "B-1", new DateTime(2026, 1, 10));
        _legacyFa.Add(LegacyRow(9, "Bronze", 6, new DateTime(2026, 2, 1), "INV-OLD", "QMS-OLD"));
        var client = await SignInAsync();
        async Task<string?> StateAsync() => (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("fa").GetProperty("scheme").GetProperty("state").GetString();
        Assert.Equal("availed", await StateAsync());

        // An upgrade opens the next level.
        Certified("Silver", "S-1", new DateTime(2026, 6, 1));
        Assert.Equal("open", await StateAsync());

        // A re-certification of Bronze (the earlier certificate kept under {ZedId}_R_{Id}, a new number) opens Bronze again.
        _certs.Clear();
        Certified("Bronze", "B-2", new DateTime(2026, 9, 1));
        _archived.Add(new { Certification = "Bronze", CertNo = "B-1", CertifiedOn = (DateTime?)new DateTime(2026, 1, 10), Phase = "EXPIRED" });
        Assert.Equal("open", await StateAsync());

        // The legacy certificate and invoice numbers cannot be claimed together again (2026-12-29: the invoice alone can).
        await Json(await client.PostAsync("/api/msme/incentive-schemes/FA/draft", null));
        await SaveCertificateAsync(client, "qms-old");
        var invoices = new[] { await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA") };
        var values = new Dictionary<string, string?>
        {
            ["invoice_no"] = "inv-old", ["invoice_date"] = Day(-3), ["amount_paid"] = "40000", ["payment_mode"] = "Online", ["invoice_copy"] = Files(invoices),
        };
        var r = await client.PutAsJsonAsync("/api/msme/incentive-schemes/FA/sections/expenditure", new { values });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("earlier Financial Assistance application no. 9", await r.ProblemTitle());
        await SaveCertificateAsync(client, "QMS-NEW");
        await Json(await client.PutAsJsonAsync("/api/msme/incentive-schemes/FA/sections/expenditure", new { values }));
        // The unit is not told that the bill was used before: that notice is only for the staff who check the claim.
        Assert.DoesNotContain("usedIn", (await client.GetStringAsync("/api/msme/incentive-schemes/FA")), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Incentives.Staff.BillUses.ClaimsSql);
        await SaveCertificateAsync(client, "QMS-OLD");
        // Another value is accepted; two invoice copies satisfy the "at least 2 files" rule without the optional CA certificate.
        values["invoice_no"] = "INV-NEW";
        await Json(await client.PutAsJsonAsync("/api/msme/incentive-schemes/FA/sections/expenditure", new { values }));
    }

    /// <summary>2026-12-09 (the user: "Please add the upload limit also"): a document field's own size limit of each file.</summary>
    [Fact]
    public async Task A_document_field_refuses_a_file_above_its_size_limit()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        var fa = SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode);
        AddScheme(fa with
        {
            Form = fa.Form with
            {
                Sections = fa.Form.Sections.Select(s => s with { Fields = s.Fields.Select(f => f.Key == "invoice_copy" ? f with { MaxFileMb = 1 } : f).ToList() }).ToList(),
            },
        });
        var client = await SignInAsync();
        var draft = await Json(await client.PostAsync("/api/msme/incentive-schemes/FA/draft", null));
        Assert.Contains("\"maxFileMb\":1", draft.GetRawText());
        var big = new byte[1024 * 1024 + 10];
        MsmeSchemesTestSupport.Pdf.CopyTo(big, 0);
        var file = new ByteArrayContent(big);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        var r = await client.PostAsync("/api/msme/incentive-schemes/FA/documents", new MultipartFormDataContent
        {
            { new StringContent("expenditure"), "section" }, { new StringContent("0"), "item" }, { new StringContent("invoice_copy"), "field" }, { file, "file", "big.pdf" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Please upload a file of at most 1 MB.", await r.ProblemTitle());
        // A small file is taken, and the other documents keep the 5 MB limit.
        Assert.NotEmpty(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"));
        Assert.NotEmpty(await UploadAsync(client, "expenditure", 0, "ca_certificate", big, code: "FA"));
    }

    [Fact]
    public async Task A_document_takes_up_to_three_files_and_a_unique_value_is_not_reused_across_applications()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        // A paid framework claim of an earlier certificate used INV-9.
        var paid = App(50, "Paid", "Bronze", "B-0", SchemeTemplates.FaCode);
        paid["FormAnswers"] = FaAnswers("QMS-9", "INV-9");
        _apps.Add(paid);
        var client = await SignInAsync();
        await Json(await client.PostAsync("/api/msme/incentive-schemes/FA/draft", null));
        var files = new List<string>();
        for (var i = 0; i < 4; i++) files.Add(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"));
        var values = new Dictionary<string, string?>
        {
            ["invoice_no"] = "INV-1", ["invoice_date"] = Day(-3), ["amount_paid"] = "40000", ["payment_mode"] = "Online", ["invoice_copy"] = Files([.. files]),
        };
        var url = "/api/msme/incentive-schemes/FA/sections/expenditure";
        await SaveCertificateAsync(client, "QMS-9");
        Assert.Equal("\"Copy of Invoice\": up to 3 file(s).", await (await client.PutAsJsonAsync(url, new { values })).ProblemTitle());
        values["invoice_copy"] = Files([.. files.Take(3)]);
        values["invoice_no"] = "inv-9";
        Assert.Contains("application no. 50", await (await client.PutAsJsonAsync(url, new { values })).ProblemTitle());
        values["invoice_no"] = "INV-1";
        var page = await Json(await client.PutAsJsonAsync(url, new { values }));
        Assert.Equal(3, JsonSerializer.Deserialize<string[]>(page.GetProperty("application").GetProperty("answers").GetProperty("sections")
            .GetProperty("expenditure")[0].GetProperty("values").GetProperty("invoice_copy").GetString()!)!.Length);
    }

    // ----- 2026-12-29 (old-versus-new rule 12): the certificate number and the bill number together -----

    private static string FaAnswers(string certificate, string invoice) => new FormAnswers
    {
        Sections = new()
        {
            ["certificate"] = [new FormItem { Values = new() { ["certificate_no"] = certificate } }],
            ["expenditure"] = [new FormItem { Values = new() { ["invoice_no"] = invoice } }],
        },
    }.Serialize();

    private async Task SaveCertificateAsync(HttpClient client, string number, bool upload = true) =>
        await Json(await client.PutAsJsonAsync("/api/msme/incentive-schemes/FA/sections/certificate", new { values = await CertificateAsync(client, number, upload) }));

    private async Task<Dictionary<string, string?>> CertificateAsync(HttpClient client, string number, bool upload) => new()
    {
        ["category"] = "Quality", ["certificate_name"] = "ISO 9001", ["agency"] = "Bureau", ["certificate_no"] = number, ["issued_on"] = Day(-5), ["validity"] = "3",
        ["certificate_copy"] = upload ? Files(await UploadAsync(client, "certificate", 0, "certificate_copy", code: "FA")) : null,
    };

    [Fact]
    public async Task The_same_certificate_and_bill_are_refused_until_the_earlier_claim_is_rejected()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        var earlier = App(50, "Paid", "Bronze", "B-0", SchemeTemplates.FaCode);
        earlier["FormAnswers"] = FaAnswers("QMS-9", "INV-9");
        _apps.Add(earlier);
        // A draft never submitted is not a claim: its pair is free.
        var draft = App(51, "Draft", "Bronze", "B-0", SchemeTemplates.FaCode);
        draft["FormAnswers"] = FaAnswers("QMS-1", "INV-9");
        _apps.Add(draft);

        var client = await SignInAsync();
        const string fa = "/api/msme/incentive-schemes/FA";
        await Json(await client.PostAsync(fa + "/draft", null));
        await SaveCertificateAsync(client, "QMS-1");
        var values = new Dictionary<string, string?>
        {
            ["invoice_no"] = " inv-9 ", ["invoice_date"] = Day(-3), ["amount_paid"] = "40000", ["payment_mode"] = "Online",
            ["invoice_copy"] = Files(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA")),
        };
        // The same bill for another certificate is saved; the certificate then changed to the claimed one is refused at the submission.
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values }));
        await SaveCertificateAsync(client, "qms-9");
        var body = await SubmitBodyAsync(client, "FA");
        var r = await client.PostAsJsonAsync(fa + "/submit", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("\"Certificate Number\" qms-9 and \"Invoice/Bill No.\" inv-9 were already used together in your application no. 50. The same two cannot be claimed twice.", await r.ProblemTitle());
        Assert.Empty(_submits);

        // Rejected: the same pair may be claimed again.
        earlier["SchemeStatus"] = "Rejected";
        earlier["VerificationStatus"] = 5;
        Assert.Equal("Submitted", (await Json(await client.PostAsJsonAsync(fa + "/submit", body))).GetProperty("application").GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_correction_never_meets_itself_and_cannot_turn_into_a_claimed_pair()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        var earlier = App(50, "Paid", "Bronze", "B-0", SchemeTemplates.FaCode);
        earlier["FormAnswers"] = FaAnswers("QMS-9", "INV-1");
        _apps.Add(earlier);
        var client = await SignInAsync();
        const string fa = "/api/msme/incentive-schemes/FA";
        await Json(await client.PostAsync(fa + "/draft", null));
        await SaveCertificateAsync(client, "QMS-1");
        var values = new Dictionary<string, string?>
        {
            ["invoice_no"] = "INV-1", ["invoice_date"] = Day(-3), ["amount_paid"] = "40000", ["payment_mode"] = "Online",
            ["invoice_copy"] = Files(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA")),
        };
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values }));
        await Json(await client.PostAsJsonAsync(fa + "/submit", await SubmitBodyAsync(client, "FA")));

        var app = _apps.Single(a => (int)a["Id"]! != 50);
        void Ask(string path)
        {
            app["SchemeStatus"] = "Correction";
            app["CorrectionRound"] = 1;
            app["CorrectionDueOn"] = DateTime.Today.AddDays(5);
            app["FormChecks"] = FieldCheck.Serialize(new() { [path] = new("No", "Please check.", 1, "DA1", DateTime.Today) });
        }

        // The certificate number corrected to one already claimed with this bill: refused when the corrections are sent.
        Ask("certificate/0/certificate_no");
        await SaveCertificateAsync(client, "QMS-9", upload: false);
        var r = await client.PostAsJsonAsync(fa + "/correction", new { });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("application no. 50", await r.ProblemTitle());
        Assert.Empty(_corrections);
        // Its own numbers again: accepted.
        await SaveCertificateAsync(client, "QMS-1", upload: false);
        await Json(await client.PostAsJsonAsync(fa + "/correction", new { }));
        Assert.Single(_corrections);

        // Only the amount is asked for: a pair the unit cannot change does not stop the corrections.
        earlier["FormAnswers"] = FaAnswers("QMS-1", "INV-1");
        Ask("expenditure/0/amount_paid");
        values["amount_paid"] = "39000";
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values }));
        await Json(await client.PostAsJsonAsync(fa + "/correction", new { }));
        Assert.Equal(2, _corrections.Count);
    }

    // ----- 2026-12-29 (old-versus-new rule 19): the certificate and the invoice dated from the unit's registration in ZED to today -----

    private static string Said(DateTime d) => d.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, string?> Bill(string date, string files) => new()
    {
        ["invoice_no"] = "INV-1", ["invoice_date"] = date, ["amount_paid"] = "40000", ["payment_mode"] = "Online", ["invoice_copy"] = files,
    };

    [Fact]
    public async Task The_certificate_and_the_invoice_are_dated_from_the_registration_to_today()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        _registered = DateTime.Today.AddDays(-20).AddHours(18); // any hour of the day counts as that day
        var client = await SignInAsync();
        const string fa = "/api/msme/incentive-schemes/FA";
        var page = await Json(await client.PostAsync(fa + "/draft", null));
        Assert.Equal(Day(-20), page.GetProperty("registeredOn").GetString());

        var certificate = await CertificateAsync(client, "QMS-1", upload: true);
        async Task<HttpResponseMessage> Save(string section, Dictionary<string, string?> values, string key, string date) =>
            await client.PutAsJsonAsync($"{fa}/sections/{section}", new { values = new Dictionary<string, string?>(values) { [key] = date } });
        var bill = Bill(Day(-19), Files(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA")));

        // The day before the registration and tomorrow are refused; the registration day itself and today are accepted.
        var message = $"please choose a date from your ZED registration date ({Said(DateTime.Today.AddDays(-20))}) to today.";
        foreach (var (section, values, key) in new[] { ("certificate", certificate, "issued_on"), ("expenditure", bill, "invoice_date") })
        {
            foreach (var day in new[] { -21, 1 })
            {
                var r = await Save(section, values, key, Day(day));
                Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
                Assert.EndsWith(message, await r.ProblemTitle());
            }
            foreach (var day in new[] { 0, -19, -20 }) await Json(await Save(section, values, key, Day(day)));
        }

        // Sent with both dates on the registration day; nothing more is asked, and the day is noted on the claim.
        await Json(await client.PostAsJsonAsync(fa + "/submit", await SubmitBodyAsync(client, "FA")));
        Assert.False(string.IsNullOrEmpty(FakeSql.Arg(Assert.Single(_submits), "DatesCheckedFrom")));
        // 2026-12-30 (rule 50): a claim sent now is under the document rule, with its certificate field.
        Assert.Equal(["certificate/certificate_copy"], ClaimDocumentRule.Parse(FakeSql.Arg(Assert.Single(_submits), "DocumentRule"))!.Certificates);

        // Sent back for correction, this new claim keeps the rule.
        var app = _apps.Single();
        app["SchemeStatus"] = "Correction";
        app["CorrectionRound"] = 1;
        app["CorrectionDueOn"] = DateTime.Today.AddDays(5);
        app["FormChecks"] = FieldCheck.Serialize(new() { ["certificate/0/issued_on"] = new("No", "Please check.", 1, "DA1", DateTime.Today) });
        Assert.EndsWith(message, await (await Save("certificate", certificate, "issued_on", Day(-21))).ProblemTitle());
        await Json(await Save("certificate", certificate, "issued_on", Day(-18)));
    }

    [Fact]
    public async Task A_draft_with_an_earlier_date_is_refused_when_it_is_sent()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        const string fa = "/api/msme/incentive-schemes/FA";
        await Json(await client.PostAsync(fa + "/draft", null));
        await SaveCertificateAsync(client, "QMS-1");
        var bill = Bill(Day(-3), Files(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA")));
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values = bill }));
        _registered = DateTime.Today.AddDays(-4); // the saved certificate (5 days ago) is before it
        var r = await client.PostAsJsonAsync(fa + "/submit", await SubmitBodyAsync(client, "FA"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("please choose a date from your ZED registration date", await r.ProblemTitle());
        Assert.Empty(_submits);
    }

    [Fact]
    public async Task A_claim_sent_before_the_rule_is_corrected_and_sent_again_with_its_earlier_dates()
    {
        FaCard();
        Certified("Silver", "S-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        const string fa = "/api/msme/incentive-schemes/FA";
        await Json(await client.PostAsync(fa + "/draft", null));
        await SaveCertificateAsync(client, "QMS-1");
        var bill = Bill(Day(-3), Files(await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA"), await UploadAsync(client, "expenditure", 0, "invoice_copy", code: "FA")));
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values = bill }));
        await Json(await client.PostAsJsonAsync(fa + "/submit", await SubmitBodyAsync(client, "FA")));

        // As a claim of last month: no registration day noted, and both dates before the registration.
        var app = _apps.Single();
        app["DatesCheckedFrom"] = null;
        _registered = DateTime.Today.AddDays(-1);
        app["SchemeStatus"] = "Correction";
        app["CorrectionRound"] = 1;
        app["CorrectionDueOn"] = DateTime.Today.AddDays(5);
        app["FormChecks"] = FieldCheck.Serialize(new() { ["expenditure/0/invoice_date"] = new("No", "Please check.", 1, "DA1", DateTime.Today) });
        var page = await Json(await client.GetAsync(fa));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("registeredOn").ValueKind);
        bill["invoice_date"] = Day(-4);
        await Json(await client.PutAsJsonAsync(fa + "/sections/expenditure", new { values = bill }));
        await Json(await client.PostAsJsonAsync(fa + "/correction", new { }));
        Assert.Single(_corrections);
    }

    [Fact]
    public async Task A_scheme_without_such_a_date_is_not_limited_by_the_registration()
    {
        DirectTu();
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        const string tu = $"/api/msme/incentive-schemes/{Code}";
        var page = await Json(await client.PostAsync(tu + "/draft", null));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("registeredOn").ValueKind);
        await Json(await client.PutAsJsonAsync(tu + "/sections/technologies/items/0", await TechnologyAsync(client, 0)));
        await Json(await client.PostAsJsonAsync(tu + "/submit", await SubmitBodyAsync(client)));
        Assert.True(string.IsNullOrEmpty(FakeSql.Arg(Assert.Single(_submits), "DatesCheckedFrom")));
    }

    // ----- 2026-12-30: old-versus-new rule 53, the technology may be changed during an NC -----

    private const string TuUrl = $"/api/msme/incentive-schemes/{Code}";

    /// <summary>A submitted claim of T1 (and with <paramref name="two"/> of T2) in correction, the given paths not valid and every other answer valid.</summary>
    private async Task<(HttpClient Client, ItemBody First)> InCorrectionAsync(bool two, params string[] notValid)
    {
        DirectTu();
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        await Json(await client.PostAsync(TuUrl + "/draft", null));
        var first = await TechnologyAsync(client, 0);
        await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first));
        if (two) await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/1", await TechnologyAsync(client, 1, "T2", 60000m)));
        await Json(await client.PostAsJsonAsync(TuUrl + "/submit", await SubmitBodyAsync(client)));
        var app = _apps.Single();
        app["SchemeStatus"] = "Correction";
        app["CorrectionRound"] = 1;
        app["CorrectionDueOn"] = DateTime.Today.AddDays(5);
        var paths = Enumerable.Range(0, two ? 2 : 1).SelectMany(i => new[] { "pick", "manufacturer", "invoice_copy", "amount_paid" }.Select(f => $"technologies/{i}/{f}"));
        app["FormChecks"] = FieldCheck.Serialize(paths.Append("_bank/0/cheque").ToDictionary(p => p,
            p => notValid.Contains(p) ? new FieldCheck("No", "Wrong", 1, "DA1", DateTime.Today) : new FieldCheck("Yes", null, 1, "DA1", DateTime.Today)));
        return (client, first);
    }

    private static JsonElement Technology(JsonElement page, int i) =>
        page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies")[i];

    private static async Task Refused(HttpResponseMessage r, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(message, await r.ProblemTitle());
    }

    private Dictionary<string, FieldCheck> StoredChecks => FieldCheck.Parse(_apps[0]["FormChecks"] as string);

    [Theory]
    [InlineData("technologies/0/invoice_copy")] // a wrong bill
    [InlineData("technologies/0/pick")] // the technology itself
    public async Task The_technology_is_changed_in_a_correction_round_and_the_whole_item_is_checked_again(string notValid)
    {
        var (client, first) = await InCorrectionAsync(two: false, notValid);
        var page = await Json(await client.GetAsync(TuUrl));
        var change = Assert.Single(page.GetProperty("application").GetProperty("pickChanges").EnumerateArray());
        Assert.Equal(("technologies/0", "T1"), (change.GetProperty("item").GetString(), change.GetProperty("submitted").GetString()));

        // Only from the Admin's list.
        await Refused(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first with { Pick = "T9" }), "from the list");

        // Another technology: its bill, maker and amount may be changed with it.
        var bill = Files(await UploadAsync(client, "technologies", 0, "invoice_copy"));
        var picture = Files(await UploadAsync(client, "technologies", 0, "technology_picture"));
        var other = new ItemBody("T2", new(first.Values) { ["invoice_copy"] = bill, ["technology_picture"] = picture, ["manufacturer"] = "Bright LED", ["amount_paid"] = "100000" });
        var item = Technology(await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", other)), 0);
        Assert.Equal(("T2", "LED lighting", "Bright LED", bill), (item.GetProperty("pick").GetString(), item.GetProperty("pickName").GetString(),
            item.GetProperty("values").GetProperty("manufacturer").GetString(), item.GetProperty("values").GetProperty("invoice_copy").GetString()));
        // Nothing is cleared before the corrections are sent, and the round goes on (saved again).
        Assert.Equal("No", StoredChecks[notValid].Status);
        await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", other));

        await Json(await client.PostAsJsonAsync(TuUrl + "/correction", new { }));
        var sent = Assert.Single(_corrections);
        Assert.Equal("_bank/0/cheque", Assert.Single(StoredChecks).Key);
        // The amounts are worked out again: 80% of 1,00,000.
        Assert.Equal(("100000", "80000"), (FakeSql.Arg(sent, "ClaimAmount"), FakeSql.Arg(sent, "EligibleAmount")));
        var stored = FormAnswers.Parse(_apps[0]["FormAnswers"] as string).Sections["technologies"][0];
        Assert.Equal(("T2", "Solar rooftop", null), (stored.Pick, stored.ChangedFrom, stored.Before));
        Assert.Contains(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO MsmeHistory")
            && FakeSql.Arg(c.Args, "Descrip") is { } d && d.Contains("from Solar rooftop to LED lighting"));
    }

    [Fact]
    public async Task An_item_with_nothing_not_valid_keeps_its_technology_and_none_is_taken_twice()
    {
        var (client, first) = await InCorrectionAsync(two: true, "technologies/0/amount_paid");
        var page = await Json(await client.GetAsync(TuUrl));
        Assert.Equal("technologies/0", Assert.Single(page.GetProperty("application").GetProperty("pickChanges").EnumerateArray()).GetProperty("item").GetString());
        await Refused(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first with { Pick = "T2" }), "already added");
        // The second one: neither its technology nor its answers.
        var second = Technology(await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/1", first with { Pick = "T1" })), 1);
        Assert.Equal(("T2", "INV-1", "60000"), (second.GetProperty("pick").GetString(), second.GetProperty("values").GetProperty("invoice_no").GetString(), second.GetProperty("values").GetProperty("amount_paid").GetString()));
    }

    [Fact]
    public async Task Taking_the_submitted_technology_back_brings_the_submitted_answers_back()
    {
        var (client, first) = await InCorrectionAsync(two: false, "technologies/0/amount_paid");
        var changed = new ItemBody("T2", new(first.Values) { ["manufacturer"] = "Bright LED", ["amount_paid"] = "90000" });
        await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", changed));
        var item = Technology(await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", changed with { Pick = "T1" })), 0);
        Assert.Equal(("T1", "Solar rooftop", "Acme Solar", "90000"), (item.GetProperty("pick").GetString(), item.GetProperty("pickName").GetString(),
            item.GetProperty("values").GetProperty("manufacturer").GetString(), item.GetProperty("values").GetProperty("amount_paid").GetString()));
        await Json(await client.PostAsJsonAsync(TuUrl + "/correction", new { }));
        Assert.Equal(5, StoredChecks.Count);
        Assert.Equal("No", StoredChecks["technologies/0/amount_paid"].Status);
    }

    [Fact]
    public async Task A_technology_the_admin_switched_off_meanwhile_stays_when_it_is_not_changed()
    {
        var (client, first) = await InCorrectionAsync(two: false, "technologies/0/amount_paid");
        _host.Sql.Queries["SELECT TechnologyCode AS Code"] = _ => [new { Code = "T2", Name = "LED lighting", Description = (string?)null }];
        var item = Technology(await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first with { Values = new(first.Values) { ["amount_paid"] = "90000" } })), 0);
        Assert.Equal(("T1", "Solar rooftop", "90000"), (item.GetProperty("pick").GetString(), item.GetProperty("pickName").GetString(), item.GetProperty("values").GetProperty("amount_paid").GetString()));
    }

    /// <summary>A claim sent before the rule: only what is not valid changes, as before.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{\"certificates\":[],\"opened\":[]}")]
    public async Task A_claim_sent_before_the_rule_keeps_its_technology(string? rule)
    {
        var (client, first) = await InCorrectionAsync(two: false, "technologies/0/amount_paid");
        _apps[0]["DocumentRule"] = rule;
        Assert.Empty((await Json(await client.GetAsync(TuUrl))).GetProperty("application").GetProperty("pickChanges").EnumerateArray());
        var file = new ByteArrayContent(MsmeSchemesTestSupport.Pdf);
        var form = new MultipartFormDataContent { { new StringContent("technologies"), "section" }, { new StringContent("0"), "item" }, { new StringContent("invoice_copy"), "field" }, { file, "file", "doc.pdf" } };
        await Refused(await client.PostAsync(TuUrl + "/documents", form), "Only the documents marked not valid");
        var item = Technology(await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0",
            new ItemBody("T2", new(first.Values) { ["manufacturer"] = "Bright LED", ["amount_paid"] = "90000" }))), 0);
        Assert.Equal(("T1", "Acme Solar", "90000"), (item.GetProperty("pick").GetString(), item.GetProperty("values").GetProperty("manufacturer").GetString(), item.GetProperty("values").GetProperty("amount_paid").GetString()));
    }

    /// <summary>The user: not closed in time or rounds → "the entire application will be rejected. He will apply again with the corrected version."</summary>
    [Fact]
    public async Task After_the_rejection_the_unit_applies_again_with_the_same_technology_and_bill()
    {
        var (client, first) = await InCorrectionAsync(two: false, "technologies/0/invoice_copy");
        _apps[0]["CorrectionDueOn"] = DateTime.Today.AddDays(-1);
        await Refused(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first with { Pick = "T2" }), "The corrections were due by");
        _apps[0]["SchemeStatus"] = "Rejected";
        await Json(await client.PostAsync(TuUrl + "/draft", null));
        Assert.Equal(2, _apps.Count);
        await Json(await client.PutAsJsonAsync(TuUrl + "/sections/technologies/items/0", first));
        await Json(await client.PostAsJsonAsync(TuUrl + "/submit", await SubmitBodyAsync(client)));
        Assert.Equal("Submitted", _apps[1]["SchemeStatus"]);
    }

    [Fact]
    public async Task A_unit_blocked_for_financial_assistance_cannot_apply_to_any_scheme()
    {
        DirectTu();
        _financial = 0;
        var client = await SignInAsync();
        var tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu").GetProperty("scheme");
        Assert.Equal(("locked", "financialBlocked"), (tu.GetProperty("state").GetString(), tu.GetProperty("note").GetString()));
        var r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(ApplicantState.LockedMessage("financialBlocked", new()), await r.ProblemTitle());
    }

    /// <summary>
    /// 2026-12-29 (the user, rows 4 and 6): Financial Assistance, Technology Upgradation (direct) and a registration scheme are
    /// refused at the page, the draft and the submission while the certificate is not active, also when its job has cleared the
    /// flags; certified again (a renewal), all open again.
    /// </summary>
    [Theory]
    [InlineData("SUSPENDED", "Your Bronze certificate is suspended. The scheme opens again once the certificate is active.")]
    [InlineData("WITHDRAWN", "Your Bronze certificate has been withdrawn. The scheme opens again once your unit is certified again.")]
    [InlineData("EXPIRED", "Your Bronze certificate has expired. The scheme opens again once your unit is certified again.")]
    public async Task No_scheme_starts_until_the_certificate_is_active_again(string status, string message)
    {
        DirectTu();
        AddScheme(SchemeTemplates.FinancialAssistance(SchemeTemplates.FaCode));
        AddScheme(SchemeTemplates.TechnologyUpgradation() with { Code = "STOCK_MARKET", Activation = new() { Mode = SchemeRules.Registration } });
        _certs.Clear();
        // Never certified: only the registration scheme is open.
        var client = await SignInAsync();
        async Task<string?> StateOf(string code) => (await Json(await client.GetAsync($"/api/msme/incentive-schemes/{code}"))).GetProperty("state").GetString();
        Assert.Equal(("open", "locked"), (await StateOf("STOCK_MARKET"), await StateOf(Code)));

        Certified("Bronze", "B-1", DateTime.Today.AddYears(-3), status);
        foreach (var flag in new[] { 1, 0 })
        {
            (_benefits, _financial) = (flag, flag);
            foreach (var code in new[] { Code, SchemeTemplates.FaCode, "STOCK_MARKET" })
            {
                var page = await Json(await client.GetAsync($"/api/msme/incentive-schemes/{code}"));
                Assert.Equal(("locked", false, message), (page.GetProperty("state").GetString(), page.GetProperty("canApply").GetBoolean(), page.GetProperty("message").GetString()));
                var r = await client.PostAsync($"/api/msme/incentive-schemes/{code}/draft", null);
                Assert.Equal((HttpStatusCode.BadRequest, message), (r.StatusCode, await r.ProblemTitle()));
            }
        }
        Assert.Empty(_apps);

        // Certified again: a new certificate, everything opens on it (the certifying procedure gives the flags back).
        (_benefits, _financial) = (1, 1);
        _certs.Clear();
        Certified("Bronze", "B-2", DateTime.Today.AddDays(-1), "ACTIVE");
        _archived.Add(new { Certification = "Bronze", CertNo = "B-1", CertifiedOn = DateTime.Today.AddYears(-3), Phase = "EXPIRED" });
        _legacyFa.Add(LegacyRow(3, "Bronze", 6, DateTime.Today.AddYears(-2)));
        foreach (var code in new[] { Code, SchemeTemplates.FaCode, "STOCK_MARKET" }) Assert.Equal("open", await StateOf(code));
    }

    /// <summary>A draft was never submitted: it waits, and is not lost, until the certificate is active again.</summary>
    [Fact]
    public async Task A_draft_cannot_be_submitted_while_the_certificate_is_suspended()
    {
        DirectTu();
        var client = await SignInAsync();
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        await Json(await client.PutAsJsonAsync($"/api/msme/incentive-schemes/{Code}/sections/technologies/items/0", await TechnologyAsync(client, 0, amount: 100000)));
        var body = await SubmitBodyAsync(client);
        var active = _certs.ToList();
        _certs.Clear();
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10), "SUSPENDED");
        var r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Your Bronze certificate is suspended.", await r.ProblemTitle());
        Assert.Empty(_submits);
        _certs.Clear();
        _certs.AddRange(active);
        await Json(await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body));
        Assert.Single(_submits);
    }

    [Fact]
    public async Task A_window_without_a_grade_cannot_be_applied_for()
    {
        // Stored before the coverage check: graded for small enterprises only; the unit is micro.
        var tu = SchemeTemplates.TechnologyUpgradation();
        AddScheme(tu with { Grading = tu.Grading with { Rows = [new("Small", 60, 300000)] } });
        _cards.Add(new { Card = "TECHNOLOGY_UPGRADATION", ActivatesAfter = (string?)null, RecommendationRequired = false, DirectSchemeCode = Code });
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        var page = await Json(await client.GetAsync($"/api/msme/incentive-schemes/{Code}"));
        Assert.Equal(("locked", "notGraded", false), (page.GetProperty("state").GetString(), page.GetProperty("note").GetString(), page.GetProperty("canApply").GetBoolean()));
        var r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null);
        Assert.Contains("not yet set up", await r.ProblemTitle());
        Assert.Empty(_apps);
    }

    [Fact]
    public async Task On_hold_the_applicant_sees_a_friendly_reason_and_each_scheme_its_own_texts()
    {
        DirectTu();
        var app = App(30, "OnHold", "Bronze", "B-1");
        app["HoldReason"] = "Certificate B-1 SUSPENDED (was Verifying)";
        _apps.Add(app);
        var page = await Json(await (await SignInAsync()).GetAsync($"/api/msme/incentive-schemes/{Code}"));
        var a = page.GetProperty("application");
        Assert.Equal("suspended", a.GetProperty("holdKind").GetString());
        Assert.Equal("Your certificate is suspended; the ZED team will resume or close the application.", a.GetProperty("holdReason").GetString());
        Assert.DoesNotContain("was Verifying", page.GetRawText());
        Assert.Contains("suspended", page.GetProperty("message").GetString());
        Assert.Equal("withdrawn", ApplicantState.HoldKind("Certificate B-1 WITHDRAWN (was Qc)", "OnHold"));
        Assert.Null(ApplicantState.HoldKind("x", "Verifying"));
        // The TU template's texts, not the FA ones; empty texts fall back to the global wording (null).
        Assert.Contains("technolog", page.GetProperty("scheme").GetProperty("disclaimer").GetString());
        _schemes.Clear();
        AddScheme(SchemeTemplates.TechnologyUpgradation() with { Disclaimer = " ", Instructions = null });
        page = await Json(await (await SignInAsync()).GetAsync($"/api/msme/incentive-schemes/{Code}"));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("scheme").GetProperty("disclaimer").ValueKind);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("scheme").GetProperty("instructions").ValueKind);
    }

    // ----- 2026-11-20: the Technology Upgradation card's toggle switches cleanly -----

    [Fact]
    public async Task Toggle_off_a_legacy_tu_in_progress_continues_and_blocks_the_direct_scheme()
    {
        DirectTu();
        _legacyTu.Add(LegacyRow(4, "Silver", null, DateTime.Today.AddDays(-2)));   // a draft on the old page
        var client = await SignInAsync();
        var tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu");
        Assert.True(tu.GetProperty("legacy").GetBoolean());
        Assert.Equal("legacyInProgress", tu.GetProperty("scheme").GetProperty("note").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null)).StatusCode);
        // The old page lets it continue; without it, the old page refuses a new application.
        _host.Sql.Procs["SP_MSME_GET_DETAILS"] = args => FakeSql.Arg(args, "CertificationType") == "Techupgrade"
            ? FakeSql.Sets([], [], [], [], [])
            : MsmeSchemesTestSupport.MsmeDetails(Me, 1, 1);
        var legacy = await Json(await client.GetAsync("/api/msme/schemes/tu"));
        Assert.NotEqual(Zed.Portal.Features.Msme.Schemes.MsmeTechnologyUpgradationController.NewApplicationsMessage, legacy.GetProperty("message").GetString());
        _legacyTu.Clear();
        legacy = await Json(await client.GetAsync("/api/msme/schemes/tu"));
        Assert.Equal(Zed.Portal.Features.Msme.Schemes.MsmeTechnologyUpgradationController.NewApplicationsMessage, legacy.GetProperty("message").GetString());

        // A legacy TU paid for the same certificate is the TU claim.
        _legacyTu.Add(LegacyRow(4, "Bronze", 6, DateTime.Today.AddDays(-2)));
        tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu");
        Assert.Equal(("availed", false), (tu.GetProperty("scheme").GetProperty("state").GetString(), tu.GetProperty("legacy").GetBoolean()));
    }

    [Fact]
    public async Task Toggle_on_a_direct_application_not_final_still_shows_and_blocks_the_old_page()
    {
        AddScheme(SchemeTemplates.TechnologyUpgradation());
        _cards.Add(new { Card = "TECHNOLOGY_UPGRADATION", ActivatesAfter = (string?)null, RecommendationRequired = true, DirectSchemeCode = Code });
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
        var client = await SignInAsync();
        var tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu");
        Assert.Equal((false, JsonValueKind.Null), (tu.GetProperty("direct").GetBoolean(), tu.GetProperty("scheme").ValueKind));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/msme/incentive-schemes/{Code}")).StatusCode);

        _apps.Add(App(60, "Verifying", "Bronze", "B-1"));
        tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu");
        Assert.Equal(("progress", 60), (tu.GetProperty("scheme").GetProperty("state").GetString(), tu.GetProperty("scheme").GetProperty("applicationId").GetInt32()));
        await Json(await client.GetAsync($"/api/msme/incentive-schemes/{Code}"));
        // No double claim: the old page refuses while it is in progress.
        var legacy = await Json(await client.GetAsync("/api/msme/schemes/tu"));
        Assert.Equal(Zed.Portal.Features.Msme.Schemes.MsmeTechnologyUpgradationController.DirectInProgressMessage, legacy.GetProperty("message").GetString());

        // Rejected: no tile, and no new direct draft while the card needs the recommendation.
        _apps[0]["SchemeStatus"] = "Rejected";
        tu = (await Json(await client.GetAsync("/api/msme/incentive-schemes"))).GetProperty("tu");
        Assert.Equal(JsonValueKind.Null, tu.GetProperty("scheme").ValueKind);
        var r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null);
        Assert.Equal("This scheme is not taking new applications now.", await r.ProblemTitle());
    }

    // ----- draft, items, submission -----

    private void DirectTu()
    {
        AddScheme(SchemeTemplates.TechnologyUpgradation());
        _cards.Add(new { Card = "TECHNOLOGY_UPGRADATION", ActivatesAfter = (string?)null, RecommendationRequired = false, DirectSchemeCode = Code });
        Certified("Bronze", "B-1", DateTime.Today.AddDays(-10));
    }

    [Fact]
    public async Task One_draft_at_a_time_and_only_while_the_window_is_open()
    {
        DirectTu();
        var client = await SignInAsync();
        var page = await Json(await client.GetAsync($"/api/msme/incentive-schemes/{Code}"));
        Assert.True(page.GetProperty("canApply").GetBoolean());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("application").ValueKind);
        Assert.Equal(["T1", "T2"], page.GetProperty("picks").GetProperty("technologies").EnumerateArray().Select(p => p.GetProperty("code").GetString()));

        page = await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        Assert.Equal("Draft", page.GetProperty("application").GetProperty("status").GetString());
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        Assert.Single(_apps);

        // An application in progress: no new draft.
        _apps[0]["SchemeStatus"] = "Verifying";
        var r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("An application for this scheme is already in progress.", await r.ProblemTitle());

        // Rejected: a new draft (apply again).
        _apps[0]["SchemeStatus"] = "Rejected";
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        Assert.Equal(2, _apps.Count);

        // Not eligible.
        _apps.Clear();
        _benefits = 0;
        r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("not eligible", await r.ProblemTitle());
    }

    [Fact]
    public async Task An_item_is_checked_as_a_whole()
    {
        DirectTu();
        var client = await SignInAsync();
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        var url = $"/api/msme/incentive-schemes/{Code}/sections/technologies/items/";

        // A purchase before the certification (the window opened 10 days ago).
        var r = await client.PutAsJsonAsync(url + 0, await TechnologyAsync(client, 0, purchased: Day(-30)));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Date of Purchase", await r.ProblemTitle());

        // A required document missing.
        var values = new Dictionary<string, string?>((await TechnologyAsync(client, 0)).Values) { ["invoice_copy"] = null };
        r = await client.PutAsJsonAsync(url + 0, new { pick = "T1", values });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("Please fill in \"Copy of Invoice\".", await r.ProblemTitle());

        // A technology not of the unit's sector.
        r = await client.PutAsJsonAsync(url + 0, await TechnologyAsync(client, 0, pick: "T9"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        var page = await Json(await client.PutAsJsonAsync(url + 0, await TechnologyAsync(client, 0)));
        var saved = page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies")[0];
        Assert.True(saved.GetProperty("saved").GetBoolean());
        Assert.Equal("Solar rooftop", saved.GetProperty("pickName").GetString());
        Assert.Equal(240000, page.GetProperty("application").GetProperty("claimAmount").GetDecimal());
        Assert.Equal(192000, page.GetProperty("application").GetProperty("eligibleAmount").GetDecimal());

        // The same technology twice.
        r = await client.PutAsJsonAsync(url + 1, await TechnologyAsync(client, 1));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("already added", await r.ProblemTitle());

        // Add more, then remove it.
        page = await Json(await client.PutAsJsonAsync(url + 1, await TechnologyAsync(client, 1, pick: "T2", amount: 60000)));
        Assert.Equal(2, page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies").GetArrayLength());
        page = await Json(await client.DeleteAsync(url + 1));
        Assert.Equal(1, page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies").GetArrayLength());

        // Someone else's or an unknown file name is refused.
        r = await client.PutAsJsonAsync(url + 1, new { pick = "T2", values = new Dictionary<string, string?>(values) { ["invoice_copy"] = Files("20260101000000000abcdef01.pdf") } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    private async Task<SubmitBody> SubmitBodyAsync(HttpClient client, string code = Code) => new(
        new { accountNo = "123456789012", confirmAccountNo = "123456789012", ifscCode = "sbin0001234", branchAddress = "MG Road", bankName = "SBI" },
        [await UploadAsync(client, "_bank", 0, "cheque", code: code)], true, true);

    [Fact]
    public async Task Submit_computes_the_claim_and_the_eligible_amount_records_the_documents_and_calls_the_workflow()
    {
        DirectTu();
        var client = await SignInAsync();
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        var url = $"/api/msme/incentive-schemes/{Code}/sections/technologies/items/";

        // Nothing added yet.
        var r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", await SubmitBodyAsync(client));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("at least 1", await r.ProblemTitle());

        await Json(await client.PutAsJsonAsync(url + 0, await TechnologyAsync(client, 0, amount: 300000.75m)));
        await Json(await client.PutAsJsonAsync(url + 1, await TechnologyAsync(client, 1, pick: "T2", amount: 200000)));

        // The declaration and the bank account are required.
        var body = await SubmitBodyAsync(client);
        r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body with { Declaration = false });
        Assert.Equal("Please accept the declaration.", await r.ProblemTitle());
        r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body with { Account = new { accountNo = "12" } });
        Assert.Contains("account number", await r.ProblemTitle());

        _workflow.Fail = true;   // a workflow failure never undoes the submission
        var page = await Json(await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body));
        Assert.Equal("Submitted", page.GetProperty("application").GetProperty("status").GetString());
        Assert.Equal("progress", page.GetProperty("state").GetString());

        var args = Assert.Single(_submits);
        Assert.Equal("500000.75", FakeSql.Arg(args, "ClaimAmount"));
        // Micro: 80 % of 5,00,000 (whole rupees) = 4,00,000, capped at 3,00,000.
        Assert.Equal("300000", FakeSql.Arg(args, "EligibleAmount"));
        Assert.Equal("Bronze", FakeSql.Arg(args, "SchemeLevel"));
        Assert.Equal("B-1", FakeSql.Arg(args, "SchemeCertNo"));
        Assert.Equal("SBIN0001234", FakeSql.Arg(args, "IfscCode"));
        var docs = JsonDocument.Parse(FakeSql.Arg(args, "Documents")!).RootElement.EnumerateArray().Select(d => d.GetProperty("name").GetString()).ToList();
        Assert.Equal(["technologies/0/technology_picture", "technologies/0/invoice_copy", "technologies/1/technology_picture", "technologies/1/invoice_copy", "_bank/0/cheque"], docs);
        Assert.Equal(new[] { (int)_apps[0]["Id"]! }, _workflow.Submitted.ToArray());

        // Submitted: no second submission, no change.
        r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        r = await client.PutAsJsonAsync(url + 0, new ItemBody("T1", new()));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task The_drafts_bank_account_is_kept_between_visits_and_checked_as_at_the_submission()
    {
        // 2026-12-18 (FA end-to-end check): "Save & next" of the bank block kept the account only in the page.
        DirectTu();
        var client = await SignInAsync();
        var url = $"/api/msme/incentive-schemes/{Code}/bank";

        // No draft yet; a wrong account or no cheque is refused.
        var r = await client.PutAsJsonAsync(url, new { account = new { accountNo = "123456789012" }, cheque = new[] { "x.pdf" } });
        Assert.Equal("Please start the application first.", await r.ProblemTitle());
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        var body = await SubmitBodyAsync(client);
        r = await client.PutAsJsonAsync(url, new { account = new { accountNo = "12" }, cheque = body.Cheque });
        Assert.Contains("account number", await r.ProblemTitle());
        r = await client.PutAsJsonAsync(url, new { account = body.Account, cheque = Array.Empty<string>() });
        Assert.Equal("Please upload the cancelled cheque.", await r.ProblemTitle());

        await Json(await client.PutAsJsonAsync(url, new { account = body.Account, cheque = body.Cheque }));
        var page = await Json(await client.GetAsync($"/api/msme/incentive-schemes/{Code}"));
        var app = page.GetProperty("application");
        Assert.Equal("Draft", app.GetProperty("status").GetString());
        Assert.Equal("123456789012", app.GetProperty("account").GetProperty("accountNo").GetString());
        Assert.Equal("SBIN0001234", app.GetProperty("account").GetProperty("ifscCode").GetString());
        Assert.Equal(body.Cheque[0], app.GetProperty("answers").GetProperty("sections").GetProperty("_bank")[0].GetProperty("values").GetProperty("cheque").GetString()!.Trim('[', ']', '"'));
    }

    /// <summary>2026-12-29: with "SUSPENDED" / "WITHDRAWN" / "EXPIRED" the certificate ends after the submission and its job clears both flags: the correction goes on.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("SUSPENDED")]
    [InlineData("WITHDRAWN")]
    [InlineData("EXPIRED")]
    public async Task During_a_correction_only_the_answers_found_not_valid_change_until_the_due_date(string? endedAs)
    {
        DirectTu();
        var client = await SignInAsync();
        await Json(await client.PostAsync($"/api/msme/incentive-schemes/{Code}/draft", null));
        var url = $"/api/msme/incentive-schemes/{Code}/sections/technologies/items/";
        await Json(await client.PutAsJsonAsync(url + 0, await TechnologyAsync(client, 0, amount: 100000)));
        await Json(await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/submit", await SubmitBodyAsync(client)));

        var app = _apps[0];
        if (endedAs is not null)
        {
            _certs.Clear();
            Certified("Bronze", "B-1", DateTime.Today.AddDays(-10), endedAs);
            (_benefits, _financial) = (0, 0);
        }
        // Sent before 2026-12-30 (rule 53): the technology sent with the item below is not taken; after it: The_technology_is_changed_...
        app["DocumentRule"] = null;
        app["SchemeStatus"] = "Correction";
        app["CorrectionRound"] = 1;
        app["CorrectionDueOn"] = DateTime.Today.AddDays(5);
        app["FormChecks"] = FieldCheck.Serialize(new()
        {
            ["technologies/0/amount_paid"] = new("No", "The invoice says 90,000.", 1, "DA1", DateTime.Today),
            ["technologies/0/manufacturer"] = new("Yes", null, 1, "DA1", DateTime.Today),
        });

        var page = await Json(await client.GetAsync($"/api/msme/incentive-schemes/{Code}"));
        var checks = page.GetProperty("application").GetProperty("checks").EnumerateArray().ToList();
        Assert.Equal(("technologies/0/amount_paid", "The invoice says 90,000."), (checks.Single().GetProperty("path").GetString(), checks[0].GetProperty("remarks").GetString()));
        Assert.True(page.GetProperty("application").GetProperty("correctionOpen").GetBoolean());

        // The amount changes; the manufacturer (valid) stays as submitted.
        var values = page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies")[0].GetProperty("values")
            .EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        values["amount_paid"] = "90000";
        values["manufacturer"] = "Changed";
        page = await Json(await client.PutAsJsonAsync(url + 0, new ItemBody("T2", values)));
        var saved = page.GetProperty("application").GetProperty("answers").GetProperty("sections").GetProperty("technologies")[0].GetProperty("values");
        Assert.Equal(("90000", "Acme Solar"), (saved.GetProperty("amount_paid").GetString(), saved.GetProperty("manufacturer").GetString()));

        // A document that was found valid cannot be uploaded again; nothing can be removed.
        var file = new ByteArrayContent(MsmeSchemesTestSupport.Pdf);
        var r = await client.PostAsync($"/api/msme/incentive-schemes/{Code}/documents", new MultipartFormDataContent
        {
            { new StringContent("technologies"), "section" }, { new StringContent("0"), "item" }, { new StringContent("invoice_copy"), "field" }, { file, "file", "x.pdf" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync(url + 0)).StatusCode);

        page = await Json(await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/correction", new { }));
        Assert.Equal("Verifying", page.GetProperty("application").GetProperty("status").GetString());
        Assert.Single(_corrections);
        Assert.Equal(new[] { (int)app["Id"]! }, _workflow.Corrected.ToArray());

        // Past the due date: refused.
        app["SchemeStatus"] = "Correction";
        app["CorrectionDueOn"] = DateTime.Today.AddDays(-1);
        r = await client.PostAsJsonAsync($"/api/msme/incentive-schemes/{Code}/correction", new { });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("were due by", await r.ProblemTitle());
        Assert.Single(_corrections);
    }

    // ----- the Financial Assistance card's levels -----

    [Fact]
    public async Task The_old_financial_assistance_page_takes_no_new_application_and_points_to_the_card()
    {
        _host.Sql.Procs["SP_FINANCIAL_ASSISTANCE_GET_DETAILS"] = _ => FakeSql.Sets([], [], [], [], [], [], [], [], []);
        FaCard("Silver,Gold");
        var client = await SignInAsync();
        var page = await Json(await client.GetAsync("/api/msme/schemes/fa"));
        Assert.False(page.GetProperty("canApply").GetBoolean());
        Assert.Equal(Zed.Portal.Features.Msme.Schemes.MsmeFinancialAssistanceController.NewApplicationsMessage, page.GetProperty("message").GetString());
        var r = await client.PostAsJsonAsync("/api/msme/schemes/fa", new { declaration = true });
        Assert.Equal(Zed.Portal.Features.Msme.Schemes.MsmeFinancialAssistanceController.NewApplicationsMessage, await r.ProblemTitle());
        Assert.Empty(MsmeSchemesTestSupport.CallsTo(_host, "SP_APP_MSME_INSERT_FINANCIAL_ASSISTANCE"));
    }

    private sealed class FakeWorkflow : ISchemeWorkflow
    {
        public ConcurrentQueue<int> Submitted { get; } = new();
        public ConcurrentQueue<int> Corrected { get; } = new();
        public bool Fail { get; set; }

        public Task AfterSubmitAsync(int id, CancellationToken ct)
        {
            Submitted.Enqueue(id);
            return Fail ? throw new InvalidOperationException("mail server down") : Task.CompletedTask;
        }

        public Task AfterCorrectionAsync(int id, CancellationToken ct)
        {
            Corrected.Enqueue(id);
            return Task.CompletedTask;
        }
    }

    private sealed class Xsrf(System.Net.CookieContainer cookies, Uri baseAddress) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!.IsAbsoluteUri ? request.RequestUri : new Uri(baseAddress, request.RequestUri);
            var header = cookies.GetCookieHeader(uri);
            if (header.Length > 0) request.Headers.Add("Cookie", header);
            if (request.Method != HttpMethod.Get && cookies.GetCookies(uri)["XSRF-TOKEN"] is { } xsrf)
                request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf.Value));
            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var c in set) cookies.SetCookies(uri, c);
            return response;
        }
    }
}
