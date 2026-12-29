using System.Text.Json;

namespace Zed.Main.MobileApi.Tests;

public sealed class MsmeAppNcTests : MsmeAppTestBase
{
    [Fact]
    public async Task GetNcDetailsByType_maps_site_photos_products_and_the_nc_questionnaire()
    {
        Host.Sql.Procs["SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"] = _ => FakeSql.Sets(
            [new { PhotoPath = "https://x/s1.jpg", AssessorRemarks = "blurred" }, new { PhotoPath = "https://x/s2.jpg", AssessorRemarks = "dark" }],
            [new { Id = 7, ProductName = "Bolt", Exported = "No", ProductPhotoPath = "https://x/p.jpg", ProductDescriptionPhotoPath = "https://x/d.jpg", AssessorRemarks = "retake" }],
            [new { Id = 1, SectionCode = "1", SectionName = "Leadership" }],
            [new { Id = 2, SectionCode = "1", RequirementCode = "A", AssessorRemarks = "missing" }],
            [new { Id = 3, SectionCode = "1", RequirementCode = "A", OptionCode = "L1", OptionName = "Level 1" }],
            []);
        var e = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze","ncCount":"1"}"""));
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal("1", FakeSql.Arg(Args("SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"), "NcCount"));
        Assert.Equal("dark", e.GetProperty("assessorRemarksSite").GetString());
        Assert.Equal(2, e.GetProperty("siteExteriorPhotos").GetArrayLength());
        var product = e.GetProperty("products")[0];
        Assert.Equal(7, product.GetProperty("productId").GetInt32());
        Assert.Equal("retake", product.GetProperty("assessorRemarks").GetString());
        Assert.Equal(JsonValueKind.Null, product.GetProperty("productPhoto").ValueKind);
        var req = e.GetProperty("parameters")[0].GetProperty("requirements")[0];
        Assert.Equal("missing", req.GetProperty("assessorRemarks").GetString());
        Assert.Equal(0, req.GetProperty("evidences").GetArrayLength());
    }

    /// <summary>
    /// 2026-12-20 (the user: "the NC section only show the relevant NC section on which NC raised"): the requirement's name and
    /// <c>ncRaised</c> on the checkpoints the round raised: the visit's No / Partial for a requirement the visit answered (never the
    /// desktop's there), else the desktop's; nothing on a requirement without such answers (the app then shows every checkpoint).
    /// </summary>
    [Fact]
    public async Task GetNcDetailsByType_names_the_requirements_and_marks_the_raised_checkpoints()
    {
        Host.Sql.Procs["SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"] = _ => FakeSql.Sets(
            [],
            [],
            [new { Id = 1, SectionCode = "1", SectionName = "Leadership" }, new { Id = 2, SectionCode = "2", SectionName = "Safety" }],
            [new { Id = 20, SectionCode = "1", RequirementCode = "1", RequirementName = "Organisation structure is defined", AssessorRemarks = "chart" },
             new { Id = 21, SectionCode = "1", RequirementCode = "2", RequirementName = "Legal compliance", AssessorRemarks = "licences" },
             new { Id = 22, SectionCode = "2", RequirementCode = "1", RequirementName = "Housekeeping", AssessorRemarks = "old" }],
            [new { Id = 30, SectionCode = "1", RequirementCode = "1", OptionCode = "1", OptionName = "Chart approved" },
             new { Id = 31, SectionCode = "1", RequirementCode = "1", OptionCode = "2", OptionName = "Roles communicated" },
             new { Id = 32, SectionCode = "1", RequirementCode = "2", OptionCode = "1", OptionName = "Laws identified" },
             new { Id = 33, SectionCode = "1", RequirementCode = "2", OptionCode = "2", OptionName = "Renewals reviewed" },
             new { Id = 34, SectionCode = "2", RequirementCode = "1", OptionCode = "1", OptionName = "Cleaning SOP" }],
            []);
        Host.Sql.Queries[Zed.Core.Assessment.NcRaisedCheckpoints.Sql("dbo")] = _ =>
        [
            // 1.1: the visit answered it: its No only (the desktop's Partial on checkpoint 2 is another assessment).
            new { RequirementRowId = 20L, SectionCode = "1", RequirementCode = "1", OptionCode = "1", DaAnswer = "Yes", SaAnswer = "No" },
            new { RequirementRowId = 20L, SectionCode = "1", RequirementCode = "1", OptionCode = "2", DaAnswer = "Partial", SaAnswer = "Yes" },
            // 1.2: desktop only: both raised.
            new { RequirementRowId = 21L, SectionCode = "1", RequirementCode = "2", OptionCode = "1", DaAnswer = "partial", SaAnswer = (string?)null },
            new { RequirementRowId = 21L, SectionCode = "1", RequirementCode = "2", OptionCode = "2", DaAnswer = "No", SaAnswer = (string?)null },
            // 2.1: an old round without checkpoint answers.
            new { RequirementRowId = 22L, SectionCode = "2", RequirementCode = "1", OptionCode = "1", DaAnswer = (string?)null, SaAnswer = (string?)null },
        ];
        var e = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"Silver","ncCount":"2"}"""));
        Assert.Equal("1", e.GetProperty("status").GetString());
        var (zed, level, round) = Host.Sql.Calls.Where(c => c.Name.StartsWith("WITH R AS", StringComparison.Ordinal))
            .Select(c => (FakeSql.Arg(c.Args, "ZedId"), FakeSql.Arg(c.Args, "Certification"), FakeSql.Arg(c.Args, "NcCount"))).Single();
        Assert.Equal((ZedId, "Silver", "2"), (zed, level, round));

        static bool?[] Flags(JsonElement requirement) => requirement.GetProperty("options").EnumerateArray()
            .Select(o => o.TryGetProperty("ncRaised", out var f) ? f.GetBoolean() : (bool?)null).ToArray();
        var leadership = e.GetProperty("parameters")[0].GetProperty("requirements");
        Assert.Equal("Organisation structure is defined", leadership[0].GetProperty("label").GetString());
        Assert.Equal([true, null], Flags(leadership[0]));
        Assert.Equal([true, true], Flags(leadership[1]));
        var housekeeping = e.GetProperty("parameters")[1].GetProperty("requirements")[0];
        Assert.Equal("Housekeeping", housekeeping.GetProperty("label").GetString());
        Assert.Equal([null], Flags(housekeeping));
    }

    [Fact]
    public async Task GetNcDetailsByType_shows_every_checkpoint_when_the_raised_ones_cannot_be_read()
    {
        Host.Sql.Procs["SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"] = _ => FakeSql.Sets(
            [], [],
            [new { Id = 1, SectionCode = "1", SectionName = "Leadership" }],
            [new { Id = 20, SectionCode = "1", RequirementCode = "1", RequirementName = "Organisation", AssessorRemarks = "chart" }],
            [new { Id = 30, SectionCode = "1", RequirementCode = "1", OptionCode = "1", OptionName = "Chart approved" }],
            []);
        Host.Sql.Queries[Zed.Core.Assessment.NcRaisedCheckpoints.Sql("dbo")] = _ => throw new FakeDbException("database down");
        var e = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze","ncCount":"1"}"""));
        Assert.Equal("1", e.GetProperty("status").GetString());
        var option = e.GetProperty("parameters")[0].GetProperty("requirements")[0].GetProperty("options")[0];
        Assert.False(option.TryGetProperty("ncRaised", out _));
    }

    private void EvidenceId(string? id) =>
        Host.Sql.Procs["SP_APP_MSME_GET_EVIDENCE_ID"] = _ => id is null ? FakeSql.Sets([]) : FakeSql.Sets([new { EvidenceId = id }]);

    private static MultipartFormDataContent RequirementForm(string photoJson, string requirementId = "220") => new()
    {
        { new StringContent(ZedId), "userName" },
        { new StringContent("Bronze"), "certificationType" },
        { new StringContent(requirementId), "requirementId" },
        { new StringContent("A"), "requirementCode" },
        { new StringContent("fixed"), "msmeRemarks" },
        { new StringContent("true"), "isFirst" },
        { new StringContent("true"), "isLast" },
        { new StringContent(photoJson), "photo" },
    };

    [Fact]
    public async Task SubmitNcRequirement_names_the_pdf_after_the_current_evidence_and_saves_the_answer()
    {
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        EvidenceId("88001");
        AssertOk(await Post("/Msme/SubmitNcRequirement", RequirementForm($$"""{"photoId":"r1","photo":"{{PngBase64}}"}""")));
        Assert.True(File.Exists(StoragePath("Photos", ZedId, "Bronze", "Evidences", "r1.jpg")));
        Assert.True(IsPdf(StoragePath("Photos", ZedId, "Bronze", "Evidences", "88001.pdf")));
        Assert.Equal("220", FakeSql.Arg(Args("SP_APP_MSME_GET_EVIDENCE_ID"), "RequirementId"));
        var args = Args("SP_APP_MSME_INSERT_REQUIREMENT");
        Assert.Equal("220", FakeSql.Arg(args, "Id"));
        Assert.Equal("fixed", FakeSql.Arg(args, "MsmeRemarks"));
        Assert.Equal("r1", Tvp(args, "PhotoList")!.Rows[0]["PhotoId"]);
    }

    private void Certification(int status, int ncCount, bool auto, DateTime closes, int nc1 = 1, int nc5 = 0) =>
        Host.Sql.Queries["SELECT TOP (1) Certification, CertificationStatus, NcCount"] = _ =>
            [new { Certification = "Bronze", CertificationStatus = (int?)status, NcCount = (int?)ncCount, Nc1Status = (int?)nc1, Nc2Status = (int?)0,
                Nc3Status = (int?)0, Nc4Status = (int?)0, Nc5Status = (int?)nc5, NcFinalClosureDt = (DateTime?)closes,
                CertificationStatusDate = (DateTime?)closes.AddHours(2), IsAutoReject = (bool?)auto }];

    /// <summary>
    /// 2026-12-17 (certification test, Bronze ZEDMSME998371): after the NC date the app said "Invalid Details." to an NC answer and
    /// "Cannot allow final submit right now. Please check with Assessor Once." to the final submit. It now gives the reason.
    /// </summary>
    [Fact]
    public async Task A_late_nc_answer_and_final_submit_say_the_date_passed_and_the_case_is_with_the_agency()
    {
        var form = () => RequirementForm($$"""{"photoId":"r1","photo":"{{PngBase64}}"}""");
        EvidenceId("88001");
        // Before the hourly sweep: NC 1 still open (4), its date passed.
        var closes = new DateTime(2026, 2, 15, 23, 59, 0);
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        Host.Sql.Queries["SELECT TOP (1) NcFinalClosureDt"] = _ => [(DateTime?)closes];
        Certification(4, 1, auto: false, closes);
        const string Late = "The date to answer NC 1 (February 15, 2026) has passed. The application is partially rejected and is with the agency for review.";
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()), Late);

        // After the sweep: partially rejected (7), NcCount 6 the legacy marker, the round from the flags.
        Stage("Bronze", 2, ncCount: 6, ncStatus: 0);
        Certification(7, 6, auto: true, closes);
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()), Late);
        AssertFail(await Post("/Msme/FinalSubmit", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze"}""")), Late);
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name is "SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT" or "SP_APP_MSME_FINAL_SUBMIT" or "SP_APP_MSME_INSERT_REQUIREMENT");

        // The last round closed with items still No: the same refusal, in those words.
        Certification(7, 6, auto: false, closes, nc1: 2, nc5: 2);
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()),
            "The non-conformances were not closed in NC 5, the last NC round. The application is partially rejected and is with the agency for review.");
    }

    /// <summary>Rule 38 (2026-12-29): each kind of reply and the final submit, a minute after and a few minutes before the closing time.</summary>
    [Theory]
    [InlineData("Bronze", 2, 4)]
    [InlineData("Silver", 2, 4)]
    [InlineData("Gold", 3, 14)]
    public async Task Every_reply_is_refused_after_the_closing_time_and_taken_before_it(string level, int stage, int status)
    {
        await UseAppTokenAsync();
        Stage(level, stage, ncCount: 1, ncStatus: 1);
        var closes = DateTime.Now.AddMinutes(-1);
        Host.Sql.Queries["SELECT TOP (1) NcFinalClosureDt"] = _ => [(DateTime?)closes];
        Certification(status, 1, auto: false, closes);
        MultipartFormDataContent Reply(params (string Name, string Value)[] more)
        {
            var form = new MultipartFormDataContent { { new StringContent(ZedId), "userName" }, { new StringContent(level), "certificationType" } };
            foreach (var (name, value) in more) form.Add(new StringContent(value), name);
            return form;
        }
        var site = $$"""{"userName":"{{ZedId}}","certificationType":"{{level}}","msmeRemarks":"ok","photos":[{"photoId":"s9","photo":"{{PngBase64}}","timeStamp":"t"}]}""";
        var late = $"The date to answer NC 1 ({closes.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}) has passed. The application is partially rejected and is with the agency for review.";

        AssertFail(await Post("/Msme/SubmitNcRequirement", Reply(("requirementId", "220"), ("photo", """{"photoId":"r1"}"""))), late);
        AssertFail(await Post("/Msme/SubmitNcCheckpoint", Reply(("requirementId", "220"), ("optionCode", "1"), ("photo", """{"photoId":"r1"}"""))), late);
        var product = Reply(("productDetailsNc", """{"productId":7,"msmeRemarks":"x"}"""));
        product.Add(new ByteArrayContent(Convert.FromBase64String(PngBase64)), "files", "pp1.jpg");
        AssertFail(await Post("/Msme/SubmitNcProduct", product), late);
        AssertFail(await Post("/Msme/SubmitNcFormField", Json($$"""{"userName":"{{ZedId}}","certificationType":"{{level}}","form":"msme.basicInfo","key":"cf_a","value":"1"}""")), late);
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", Reply(("form", "msme.basicInfo"), ("key", "cf_a"))), late);
        AssertFail(await Post("/Msme/SubmitSiteExteriorInfo", Json(site)), late);
        AssertFail(await Post("/Msme/FinalSubmit", Json($$"""{"userName":"{{ZedId}}","certificationType":"{{level}}"}""")), late);
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name is "SP_APP_MSME_FINAL_SUBMIT" or "SP_APP_MSME_INSERT_REQUIREMENT" or "SP_APP_MSME_INSERT_PRODUCT_INFO"
            or "SP_APP_MSME_INSERT_SITE_EXTERIOR");

        closes = DateTime.Now.AddMinutes(5);
        Certification(status, 1, auto: false, closes);
        AssertOk(await Post("/Msme/SubmitSiteExteriorInfo", Json(site)));
    }

    /// <summary>2026-12-17 (certification test): the app status kept "NC 1 Raised On ..." during the partial rejection.</summary>
    [Fact]
    public async Task GetMsmeStatus_shows_the_partial_rejection_on_the_nc_round_it_ended_in()
    {
        Host.Sql.Procs["SP_APP_MSME_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["BronzeStatus"] = 2, ["SilverStatus"] = 0, ["GoldStatus"] = 0, ["BronzeStatusOfNc"] = 6, ["BronzeStatusOfNc1"] = 1,
            ["Nc1StatusTextBronze"] = "NC 1 Raised On December 1, 2026",
        }]);
        Host.Sql.Queries["SELECT Certification, CertificationStatus, NcCount"] = _ =>
            [new { Certification = "Bronze", CertificationStatus = (int?)7, NcCount = (int?)6, Nc1Status = (int?)1, Nc2Status = (int?)0, Nc3Status = (int?)0,
                Nc4Status = (int?)0, Nc5Status = (int?)0, NcFinalClosureDt = (DateTime?)new DateTime(2026, 12, 16, 23, 59, 0),
                CertificationStatusDate = (DateTime?)new DateTime(2026, 12, 17, 9, 0, 0), IsAutoReject = (bool?)true }];
        var e = await Post("/Msme/GetMsmeStatus", Json($$"""{"userName":"{{ZedId}}","version":"1.0.0"}"""));
        Assert.Equal("Partially rejected on December 17, 2026: NC 1 not answered by December 16, 2026. With the agency for review.",
            e.GetProperty("bronze").GetProperty("nc1StatusText").GetString());
    }

    [Fact]
    public async Task SubmitNcRequirement_is_refused_without_an_open_nc_or_an_evidence_of_this_unit()
    {
        var form = () => RequirementForm($$"""{"photoId":"r1","photo":"{{PngBase64}}"}""");
        Stage("Bronze", 2, ncCount: 1, ncStatus: 2);
        EvidenceId("88001");
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()), "Invalid Details.");
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        EvidenceId(null);
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()), "Invalid Details.");
        EvidenceId("88001");
        AssertFail(await Post("/Msme/SubmitNcRequirement", RequirementForm("""{"photoId":"r1"}""", requirementId: "abc")), "Invalid Data.");
        AssertFail(await Post("/Msme/SubmitNcRequirement", RequirementForm($$"""{"photoId":"../../../../evil-nc","photo":"{{PngBase64}}"}""")), "Invalid Data.");
        EvidenceId("..\\..\\..\\evil-ncpdf");
        AssertFail(await Post("/Msme/SubmitNcRequirement", form()), "Invalid Data.");
        AssertNothingOutside("evil-nc.jpg");
        AssertNothingOutside("evil-ncpdf.pdf");
        Assert.Empty(CallsTo("SP_APP_MSME_INSERT_REQUIREMENT"));
        Assert.False(Directory.Exists(StoragePath("Photos")));
    }

    private static MultipartFormDataContent ProductForm(string productJson, string fileName = "pp2.jpg", bool withFile = true)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "userName" },
            { new StringContent("Bronze"), "certificationType" },
            { new StringContent(productJson), "productDetailsNc" },
        };
        if (withFile) form.Add(FilePart(Png()), "files", fileName);
        return form;
    }

    [Fact]
    public async Task SubmitNcProduct_saves_the_files_and_passes_the_photo_names()
    {
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        AssertOk(await Post("/Msme/SubmitNcProduct", ProductForm($$$"""
            {"productId":7,"msmeRemarks":"new photos","productPhoto":{"photoId":"pp2","isPdf":false},
             "productDescriptionPhoto":{"photoId":"pd2","photo":"{{{PngBase64}}}"}}
            """)));
        var folder = StoragePath("Photos", ZedId, "Bronze", "BasicInfo");
        Assert.True(File.Exists(Path.Combine(folder, "pp2.jpg")));
        Assert.True(File.Exists(Path.Combine(folder, "pd2.jpg")));
        var args = Args("SP_APP_MSME_INSERT_PRODUCT_INFO");
        Assert.Equal("7", FakeSql.Arg(args, "ProductId"));
        Assert.Equal("pp2.jpg", FakeSql.Arg(args, "ProductPhoto"));
        Assert.Equal("pd2.jpg", FakeSql.Arg(args, "ProductDescriptionPhoto"));
        Assert.Null(Tvp(args, "ProductPhotos"));
        Assert.Equal("BasicInfo", Tvp(args, "ProductDescriptionPhotos")!.Rows[0]["Name"]);
    }

    [Fact]
    public async Task SubmitNcProduct_keeps_the_old_messages_and_refuses_bad_files()
    {
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        AssertFail(await Post("/Msme/SubmitNcProduct", ProductForm("not json")), "No data found.");
        AssertFail(await Post("/Msme/SubmitNcProduct", ProductForm("""{"productId":7}""", withFile: false)), "No photos found.");
        AssertFail(await Post("/Msme/SubmitNcProduct", ProductForm("""{"productId":7}""", fileName: "x.exe")), "Invalid Data.");
        AssertFail(await Post("/Msme/SubmitNcProduct", ProductForm($$$"""{"productId":7,"productPhoto":{"photoId":"../../../evil-prod","photo":"{{{PngBase64}}}"}}""")), "Invalid Data.");
        AssertNothingOutside("evil-prod.jpg");
        Assert.Empty(CallsTo("SP_APP_MSME_INSERT_PRODUCT_INFO"));
    }

    [Fact]
    public async Task SubmitSiteExteriorInfo_saves_the_photos_and_maps_the_procedures_refusal()
    {
        Stage("Gold", 3, ncCount: 2, ncStatus: 1);
        var body = $$"""{"userName":"{{ZedId}}","certificationType":"Gold","msmeRemarks":"ok","photos":[{"photoId":"s9","photo":"{{PngBase64}}","timeStamp":"t"}]}""";
        AssertOk(await Post("/Msme/SubmitSiteExteriorInfo", Json(body)));
        Assert.True(File.Exists(StoragePath("Photos", ZedId, "Gold", "SiteExteriorPhotos", "s9.jpg")));
        var args = Args("SP_APP_MSME_INSERT_SITE_EXTERIOR");
        Assert.Equal("ok", FakeSql.Arg(args, "MsmeRemarks"));
        Assert.Equal("SiteExteriorPhotos", Tvp(args, "SiteExteriorPhotos")!.Rows[0]["Name"]);

        Host.Sql.Procs["SP_APP_MSME_INSERT_SITE_EXTERIOR"] = _ =>
            throw new MsmeAppDbException("Conversion failed when converting the varchar value 'ABC_SITE_EXTERIOR' to data type bit.");
        var refused = await Post("/Msme/SubmitSiteExteriorInfo", Json(body));
        AssertFail(refused, "Site exterior photos have no open non-conformance.");
        Assert.DoesNotContain("Conversion", refused.GetRawText());

        AssertFail(await Post("/Msme/SubmitSiteExteriorInfo",
            Json($$"""{"userName":"{{ZedId}}","certificationType":"Gold","photos":[{"photoId":"..\\..\\..\\evil-site","photo":"{{PngBase64}}"}]}""")), "Invalid Data.");
        AssertNothingOutside("evil-site.jpg");
    }

    /// <summary>
    /// The web data entry's rule (MsmeEntry.Stage.NcOpen): NC 1 to 5 with that NC raised, at the desktop NC (status 2) or,
    /// for Silver and Gold, the site NC (3). A count above 5 is the rejection, Bronze's 3 is certified or rejected.
    /// </summary>
    [Theory]
    [InlineData("Bronze", 2, 1, 1, true)]
    [InlineData("Silver", 3, 2, 1, true)]
    [InlineData("Bronze", 3, 1, 1, false)]
    [InlineData("Silver", 4, 2, 1, false)]
    [InlineData("Bronze", 2, 6, 0, false)]
    [InlineData("Gold", 3, 6, 0, false)]
    [InlineData("Bronze", 2, 1, 2, false)]
    public async Task Nc_replies_are_taken_only_while_the_current_nc_is_open(string level, int status, int ncCount, int ncStatus, bool open)
    {
        Stage(level, status, ncCount, ncStatus);
        var body = $$"""{"userName":"{{ZedId}}","certificationType":"{{level}}","msmeRemarks":"ok","photos":[{"photoId":"s9","photo":"{{PngBase64}}"}]}""";
        var e = await Post("/Msme/SubmitSiteExteriorInfo", Json(body));
        if (open)
        {
            AssertOk(e);
            Assert.Single(CallsTo("SP_APP_MSME_INSERT_SITE_EXTERIOR"));
        }
        else
        {
            AssertFail(e, "Invalid Details.");
            Assert.Empty(CallsTo("SP_APP_MSME_INSERT_SITE_EXTERIOR"));
            Assert.False(Directory.Exists(StoragePath("Photos")));
        }
    }
}

/// <summary>
/// 2026-11-20 (the product owner): Financial Assistance is applied for on the portal (the dashboard's Financial Assistance card),
/// so the ZED MSME app refuses new claims and their documents, with a message pointing there; nothing is stored or mailed.
/// </summary>
public sealed class MsmeAppFinancialTests : MsmeAppTestBase
{
    private const string Claim = """
        {"ZedId":"ZEDMSME000001",
         "CertificationDetails":{"CategoryOfCertificate":"ISO","CertficateNumber":"C1","Photos":[{"photoId":"c1","isPdf":true}]},
         "ExpenditureDetails":{"InvoiceNo":"INV1","AmountPaid":"1000","Photos":[{"photoId":"x1"}],"InvoicePhotos":[{"photoId":"i1"}]},
         "AccountDetails":{"AccountNo":"123","IfscCode":"SBIN0000001","Photos":[{"photoId":"q1"}]}}
        """;

    private const string Moved = Zed.Main.MobileApi.Controllers.MsmeController.FinancialAssistanceMovedMessage;

    [Fact]
    public async Task SubmitFinancialData_refuses_a_new_claim_and_points_to_the_portal()
    {
        Host.Sql.Procs["SP_FINANCIAL_ASSISTANCE_GET_CURRENT_CERTIFICATE"] = _ => FakeSql.Sets([new { CertificationType = "Silver" }]);
        var r = await Client.PostAsync("/Msme/SubmitFinancialData", Json(Claim));
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
        AssertFail(JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement, Moved);
        Assert.Contains("Financial Assistance card", Moved);
        Assert.Empty(CallsTo("SP_APP_MSME_INSERT_FINANCIAL_ASSISTANCE"));
        Assert.Empty(Host.Email.Sent);
    }

    [Fact]
    public async Task SubmitFinancialPhotos_refuses_and_stores_nothing()
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "zedId" },
            { new StringContent("c1"), "photos[0].photoId" },
            { new StringContent(Convert.ToBase64String("%PDF-1.4"u8.ToArray())), "photos[0].photo" },
            { FilePart(Png()), "files", "inv1.png" },
        };
        AssertFail(await Post("/Msme/SubmitFinancialPhotos", form), Moved);
        Assert.False(File.Exists(StoragePath("Photos", ZedId, "FinancialAssistance", "c1.pdf")));
        Assert.False(File.Exists(StoragePath("Photos", ZedId, "FinancialAssistance", "inv1.png")));
    }
}
