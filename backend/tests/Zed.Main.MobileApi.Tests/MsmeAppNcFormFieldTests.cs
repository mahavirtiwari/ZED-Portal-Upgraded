using Zed.Core.Forms;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// V4 (migration 0080): NCs on the Admin's "Validation required" Basic Information fields: listed with the NC details,
/// answered with SubmitNcFormField while the NC is open, and the NC is not closed while one is unanswered.
/// </summary>
public sealed class MsmeAppNcFormFieldTests : MsmeAppTestBase
{
    private const string Form = AppFormCatalogue.MsmeBasicInfo;
    private readonly List<AppFormCheckRow> _answers = [];

    public MsmeAppNcFormFieldTests()
    {
        Host.Sql.Queries[SqlAppFormStore.FieldsSql] = _ =>
            [new AppFormFieldRow(Form, "cf_staff", true, "Number of staff", null, "number", true, true, 100, "basic", null, "ADMIN1", null, null, null, true),
             new AppFormFieldRow(Form, "cf_sources", true, "Sources", null, "checkboxes", true, true, 110, "basic", """["Solar","Wind"]""", "ADMIN1", null),
             // 2026-12-21: an own photo field, "Validation required", two photos at most.
             new AppFormFieldRow(Form, "cf_bill", true, "Electricity bill", null, "photo", true, true, 120, "basic", null, "ADMIN1", null, null, null, true, 2)];
        Host.Sql.Queries[AppFormChecks.RowsSql] = _ => _answers.Cast<object?>().ToList();
        Host.Sql.Procs["SP_APP_MSME_GET_NC_DETAILS_BY_TYPE"] = _ => FakeSql.Sets([], [], [], [], [], []);
        _answers.Add(new AppFormCheckRow { FormKey = Form, FieldKey = "cf_staff", Value = "12", NcRound = 1, NcValue = "12", NcRemarks = "Register shows 40" });
        _answers.Add(new AppFormCheckRow { FormKey = Form, FieldKey = "cf_bill", Value = """["bill1"]""", NcRound = 1, NcValue = """["bill1"]""", NcRemarks = "Bill is blurred" });
    }

    private static MultipartFormDataContent PhotoForm(string key, params (byte[] Bytes, string Name)[] files)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(ZedId), "userName" }, { new StringContent("Bronze"), "certificationType" },
            { new StringContent(Form), "form" }, { new StringContent(key), "key" },
        };
        foreach (var (bytes, name) in files) form.Add(FilePart(bytes, "image/jpeg"), "files", name);
        return form;
    }

    private string BasicInfo => StoragePath("Photos", ZedId, "Bronze", "BasicInfo");

    private static string Body(string key, string value) =>
        $$"""{"userName":"{{ZedId}}","certificationType":"Bronze","form":"msme.basicInfo","key":"{{key}}","value":{{value}}}""";

    [Fact]
    public async Task The_nc_details_list_the_fields_found_not_valid_in_that_round()
    {
        var e = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze","ncCount":"1"}"""));
        var f = e.GetProperty("formFields")[0];
        Assert.Equal(("cf_staff", "Number of staff", "number"), (f.GetProperty("key").GetString(), f.GetProperty("label").GetString(), f.GetProperty("type").GetString()));
        Assert.Equal(("Register shows 40", "12"), (f.GetProperty("assessorRemarks").GetString(), f.GetProperty("previousValue").GetString()));
        Assert.False(f.GetProperty("answered").GetBoolean());

        Assert.False(f.TryGetProperty("maxItems", out _));   // only a photo field has a number of photos

        // 2026-12-21: a photo field is marked as one, with its number of photos, so the app opens the camera.
        var photo = e.GetProperty("formFields")[1];
        Assert.Equal(("cf_bill", "photo", 2), (photo.GetProperty("key").GetString(), photo.GetProperty("type").GetString(), photo.GetProperty("maxItems").GetInt32()));
        Assert.Equal(("Bill is blurred", "1 photo"), (photo.GetProperty("assessorRemarks").GetString(), photo.GetProperty("previousValue").GetString()));

        var other = await Post("/Msme/GetNcDetailsByType", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze","ncCount":"2"}"""));
        Assert.Equal(0, other.GetProperty("formFields").GetArrayLength());
    }

    [Fact]
    public async Task The_unit_answers_a_photo_field_with_new_photos_stored_with_the_basic_information_photos()
    {
        await UseAppTokenAsync();
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        var e = await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_bill", (Png(), "../../evil.jpg"), (Png(), "b.png")));
        AssertOk(e);
        var ids = e.GetProperty("photoIds").EnumerateArray().Select(x => x.GetString()!).ToList();
        Assert.Equal(2, ids.Count);
        Assert.All(ids, id => Assert.StartsWith("nc1-", id));
        Assert.All(ids, id => Assert.True(File.Exists(Path.Combine(BasicInfo, id + ".jpg"))));
        AssertNothingOutside("evil.jpg");
        var write = Host.Sql.Calls.Last(c => c.Name == AppFormChecks.AnswerSql).Args;
        Assert.Equal((System.Text.Json.JsonSerializer.Serialize(ids), "cf_bill", "1"), (FakeSql.Arg(write, "Value"), FakeSql.Arg(write, "FieldKey"), FakeSql.Arg(write, "NcRound")));
    }

    [Fact]
    public async Task Photos_that_are_not_images_too_many_or_for_a_typed_field_are_refused_and_nothing_is_stored()
    {
        await UseAppTokenAsync();
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        var html = "<html><script>alert(1)</script></html>"u8.ToArray();
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_bill", (Png(), "a.jpg"), (html, "b.jpg"))),
            "Electricity bill: a photo is not a JPEG or PNG image.");
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_bill", (Png(), "a.jpg"), (Png(), "b.jpg"), (Png(), "c.jpg"))),
            "Electricity bill: 2 photos at most.");
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_bill")), "Electricity bill: please take the photo.");
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_staff", (Png(), "a.jpg"))), "Number of staff is not a photo question. Please refresh.");
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_sources", (Png(), "a.jpg"))), "This non-conformance is not open. Please refresh.");
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == AppFormChecks.AnswerSql);
        Assert.False(Directory.Exists(BasicInfo) && Directory.EnumerateFiles(BasicInfo).Any());

        // Not while the NC is closed.
        Stage("Bronze", 2, ncCount: 1, ncStatus: 2);
        AssertFail(await Post("/Msme/SubmitNcFormFieldPhotos", PhotoForm("cf_bill", (Png(), "a.jpg"))), "Invalid Details.");
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == AppFormChecks.AnswerSql);
    }

    [Fact]
    public async Task The_typed_path_takes_a_photo_answer_only_for_photos_already_received()
    {
        await UseAppTokenAsync();
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        AssertFail(await Post("/Msme/SubmitNcFormField", Json(Body("cf_bill", "[\"never-sent\"]"))),
            "Electricity bill: the photo was not received. Please take the photo again and send it.");
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == AppFormChecks.AnswerSql);
        Directory.CreateDirectory(BasicInfo);
        await File.WriteAllBytesAsync(Path.Combine(BasicInfo, "sent1.jpg"), Png());
        AssertOk(await Post("/Msme/SubmitNcFormField", Json(Body("cf_bill", "[\"sent1\"]"))));
        Assert.Equal("""["sent1"]""", FakeSql.Arg(Host.Sql.Calls.Last(c => c.Name == AppFormChecks.AnswerSql).Args, "Value"));
    }

    [Fact]
    public async Task The_answer_is_checked_and_stored_while_the_nc_is_open()
    {
        await UseAppTokenAsync();   // 2026-11-27: a call new in V4 (TokenRequired)
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        AssertFail(await Post("/Msme/SubmitNcFormField", Json(Body("cf_staff", "\"forty\""))), "Number of staff: please enter a whole number.");
        AssertOk(await Post("/Msme/SubmitNcFormField", Json(Body("cf_staff", "40"))));
        var write = Host.Sql.Calls.Last(c => c.Name == AppFormChecks.AnswerSql).Args;
        Assert.Equal(("40", "cf_staff", "1"), (FakeSql.Arg(write, "Value"), FakeSql.Arg(write, "FieldKey"), FakeSql.Arg(write, "NcRound")));

        // Not an NC of this round.
        AssertFail(await Post("/Msme/SubmitNcFormField", Json(Body("cf_sources", "[\"Solar\"]"))), "This non-conformance is not open. Please refresh.");
    }

    [Fact]
    public async Task The_answer_is_refused_when_the_nc_is_not_open()
    {
        await UseAppTokenAsync();   // 2026-11-27: a call new in V4 (TokenRequired)
        Stage("Bronze", 2, ncCount: 1, ncStatus: 2);
        AssertFail(await Post("/Msme/SubmitNcFormField", Json(Body("cf_staff", "40"))), "Invalid Details.");
        Assert.DoesNotContain(Host.Sql.Calls, c => c.Name == AppFormChecks.AnswerSql);
    }

    [Fact]
    public async Task The_nc_is_not_closed_while_a_field_is_unanswered()
    {
        _answers.RemoveAll(a => a.FieldKey == "cf_bill");   // one unanswered NC (the photo field's has its own tests)
        Stage("Bronze", 2, ncCount: 1, ncStatus: 1);
        Host.Sql.Procs["SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = "1", ErrorMessage = "" }]);
        var e = await Post("/Msme/FinalSubmit", Json($$"""{"userName":"{{ZedId}}","certificationType":"Bronze"}"""));
        AssertFail(e, "Please answer the non-conformance under Basic Information before you close the non-conformances.");
        Assert.Empty(CallsTo("SP_APP_MSME_FINAL_SUBMIT"));
    }
}
