using System.Text.Json;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (old-versus-new rule 46): emoji on the real actions of the three apps. The request is refused before anything is
/// saved or stored, in the way the phone shows: every app reads the text of a status "0" answer, while an HTTP error status is
/// shown as "HTTP 400 Bad Request" only. Ordinary text is saved as it was typed.
/// </summary>
public sealed class NoEmojiRule46Tests : MsmeAppTestBase
{
    private const string Lead = "ZEDAS0001";
    private const string Consultant = "ZEDCC0001";

    /// <summary>Indian names, degree and superscript signs, dashes, curly quotes, line breaks, digits, # and *.</summary>
    private const string Ordinary = "Smt. Lakshmi D’Souza & Śrī Iyer – 25 °C, 10 m² × 3 — “ok” ‘fine’ #7 *A* (50%)\nLine 2: 0123456789";

    private static void AssertRefused(JsonElement e)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal("Emojis and symbols are not allowed in the text. Please remove them and try again.", e.GetProperty("errorMessage").GetString());
    }

    /// <summary>An assessment whose opening meeting is done, so ordinary text is saved.</summary>
    private static AssessorTestHost OpenAssessment()
    {
        var t = new AssessorTestHost();
        t.Sql.Allot(ZedId, "Silver", Lead, "ZEDAS0002");
        t.Fake.Procs["SP_SA_APP_CHECK_STATUS"] = _ => FakeSql.Sets([new Dictionary<string, object?>
        {
            ["SaStatus"] = 1, ["OpenMeetingSubmitted"] = true, ["AllParametersSyncedByLead"] = true, ["AllParametersSyncedByCo"] = true,
            ["FinalSubmissionDone"] = false, ["ClosingMeetingSubmitted"] = false, ["LeadAssessor"] = true,
        }]);
        t.Fake.Queries[Controllers.SAController.ParameterOwnerSql] = _ => [Lead];
        return t;
    }

    [Theory]
    [InlineData("Good 👍")]
    [InlineData("👩🏽‍🏭 operator")]
    [InlineData("India 🇮🇳")]
    [InlineData("done ✅")]
    [InlineData("no 🙂‍↔️")]
    [InlineData("#️⃣ 1")]
    public async Task The_assessor_s_comment_is_refused_and_not_saved(string text)
    {
        using var t = OpenAssessment();
        var (body, _, status) = await t.Post("/SA/SubmitOfiComments",
            new { saId = Lead, zedId = ZedId, certificationType = "Silver", parameterId = "1", parameterCode = "A1", ofiComments = text });
        Assert.Equal(200, status); // the phone shows the words of the answer
        AssertRefused(body);
        Assert.Empty(t.CallsTo("SP_APP_SA_SAVE_OFI_COMMENTS"));
    }

    [Fact]
    public async Task The_assessor_s_ordinary_text_is_saved_as_typed_and_the_rupee_sign_as_Rs()
    {
        using var t = OpenAssessment();
        async Task<string?> Saved(string text)
        {
            var e = await t.Json("/SA/SubmitOfiComments",
                new { saId = Lead, zedId = ZedId, certificationType = "Silver", parameterId = "1", parameterCode = "A1", ofiComments = text });
            Assert.Equal("1", e.GetProperty("status").GetString());
            return AssessorTestHost.Arg(t.LastArgs("SP_APP_SA_SAVE_OFI_COMMENTS"), "OfiComments");
        }
        Assert.Equal(Ordinary, await Saved(Ordinary));
        // 2026-12-24: the database column cannot keep the sign (EnglishLetters).
        var rupees = await Saved("Cost ₹ 5,000");
        Assert.DoesNotContain("₹", rupees);
        Assert.Contains("Rs", rupees);
        Assert.Contains("5,000", rupees);
    }

    [Fact]
    public async Task The_consultant_s_photo_with_emoji_in_its_name_is_neither_recorded_nor_stored()
    {
        using var t = new ConsultancyAppHost();
        t.Sql.Allot(ZedId, "Silver", "Lead", Consultant);
        MultipartFormDataContent Form(string name) => new()
        {
            { new StringContent(Consultant), "userName" }, { new StringContent(ZedId), "zedId" }, { new StringContent("Silver"), "certificationType" },
            { new StringContent("BaselineDiagnosticStudy"), "sectionName" }, { new StringContent("ph1"), "photoId" }, { new StringContent("false"), "isPdf" },
            { new StringContent(name), "name" }, { new StringContent("ts"), "timeStamp" }, { new StringContent("11"), "latitude" }, { new StringContent("22"), "longitude" },
            { new ByteArrayContent(AssessorTestHost.Jpeg), "FormFile", "shot.jpg" },
        };
        AssertRefused(await t.Form("/SA/SubmitPhotos", Form("Gate 🔥")));
        Assert.Empty(t.Fake.Calls.Where(c => c.Name == "SP_APP_SA_SAVE_PHOTOS"));
        Assert.False(Directory.Exists(t.StorageRoot) && Directory.EnumerateFiles(t.StorageRoot, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task The_unit_s_reply_to_an_NC_is_refused_with_nothing_written()
    {
        Stage("Silver", 2, ncCount: 1, ncStatus: 1);
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "userName" }, { new StringContent("Silver"), "certificationType" }, { new StringContent("220"), "requirementId" },
            { new StringContent("1"), "optionCode" }, { new StringContent("true"), "isFirst" }, { new StringContent("true"), "isLast" },
            { new StringContent($$"""{"photoId":"c1","photo":"{{AssessorTestHost.JpegBase64}}"}"""), "photo" },
            { new StringContent("Register started 🎉"), "msmeRemarks" },
        };
        AssertRefused(await Post("/Msme/SubmitNcCheckpoint", form));
        AssertNothingSaved();
    }

    [Fact]
    public async Task The_surveillance_host_refuses_them_too()
    {
        using var t = new AssessorTestHost();
        t.Settings["Mobile:System"] = "Surveillance";
        t.Sql.Allot(ZedId, "Silver", Lead);
        var (body, _, status) = await t.Post("/SA/SubmitStartAssessment", new
        {
            userType = 1, saId = Lead, zedId = ZedId, certificationType = "Silver", inputComment = "start",
            assessmentPhotos = new[] { new { photoId = "m1", name = "Opening Meeting Photo", photo = AssessorTestHost.JpegBase64 } },
            startParticipants = new[] { new { name = "Unit Head 🚀", designation = "Manager" } },
        });
        Assert.Equal(200, status);
        AssertRefused(body);
        Assert.Empty(t.CallsTo("SP_SA_APP_INSERT_OPEN_MEETING"));
        Assert.Empty(t.AllFiles());
    }

    /// <summary>Only the settings were read (maintenance, texts); no procedure ran and no file was stored.</summary>
    private void AssertNothingSaved()
    {
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name.StartsWith("SP_", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("INSERT ", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Host.StorageRoot) && Directory.EnumerateFiles(Host.StorageRoot, "*", SearchOption.AllDirectories).Any());
    }
}
