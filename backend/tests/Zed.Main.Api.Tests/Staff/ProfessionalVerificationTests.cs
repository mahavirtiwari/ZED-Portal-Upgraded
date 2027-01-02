using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Payments;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>Settings → Professional Verification and the Add Assessor form in each mode (2026-11-13).</summary>
public sealed class ProfessionalVerificationTests : IDisposable
{
    private const string SettingsQuery = "SELECT SettingKey, SettingValue FROM dbo.V4Settings";
    private const string Url = "/api/staff/settings/professional-verification";
    private readonly TestHost _host = new();

    public ProfessionalVerificationTests()
    {
        UsersMastersLogin.Setup(_host);
        new Zed.TestSupport.FakeStaffResets().Attach(_host.Sql.Procs);
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets([new { Id = 1, SectorCode = "24", SectorName = "Basic metals" }]);
        _host.Sql.Procs["SP_MASTER_GET_AREA_OF_KNOWLEDGE"] = _ => FakeSql.Sets([new { AreaOfknowledge = "Quality" }]);
        _host.Sql.Procs["SP_INSERT_USER"] = _ => FakeSql.Sets([new Dictionary<string, object?> { [""] = "ZEDBA0099" }]);
        _host.Sql.Procs[StaffUserRules.ProfessionalProcedure] = args =>
            FakeSql.Arg(args, "CertificationNo") == "BA1234" && FakeSql.Arg(args, "EmailId") == "pro@zed.test"
                ? FakeSql.Sets([new { Email = "pro@zed.test", ContactNumber = "9111111111", Name = "Training Pro", CertificateNo = "{}" }],
                    [new { Status = 1, ErrorMessage = "Details Fetched Successfully" }])
                : FakeSql.Sets([], [new { Status = 0, ErrorMessage = "Invalid details." }]);
    }

    public void Dispose() => _host.Dispose();

    /// <summary>dbo.V4Settings with the verification mode (and other rows, such as the API's).</summary>
    public static void UseMode(TestHost host, string mode, params (string Key, string Value)[] more) =>
        host.Sql.Queries[SettingsQuery] = _ =>
            new[] { (Key: ProfessionalVerification.ModeKey, Value: mode) }.Concat(more).Select(r => new { SettingKey = r.Key, SettingValue = r.Value }).ToList();

    private void UseApi(string method = "POST", string? successField = "status") => UseMode(_host, "Api",
        (ProfessionalVerification.UrlKey, "https://pro.example.test/verify"), (ProfessionalVerification.MethodKey, method),
        (ProfessionalVerification.KeyHeaderKey, "x-api-key"), (ProfessionalVerification.KeyKey, SettingSecret.Protect("the-secret-key")),
        (ProfessionalVerification.NameFieldKey, "data.fullName"), (ProfessionalVerification.EmailFieldKey, "data.email"),
        (ProfessionalVerification.MobileFieldKey, "data.phone"),
        (ProfessionalVerification.SuccessFieldKey, successField ?? ""));

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private static Dictionary<string, object?> Body(Dictionary<string, object?>? extra = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["assessorType"] = "BronzeAssessor", ["certificateNo"] = "BA1234", ["pan"] = "abcde1234f", ["userName"] = "Typed Pro",
            ["emailId"] = "typed@zed.test", ["mobileNo"] = "9222222222", ["address"] = "12 Main Rd", ["pinCode"] = "411001",
            ["idProofType"] = "Aadhaar Card", ["idProofNumber"] = "123412341234", ["states"] = new[] { "MAHARASHTRA" },
            ["nicSectors"] = new[] { "24" }, ["areasOfKnowledge"] = new[] { "Quality" }, ["sectorActivity"] = "Both",
        };
        foreach (var (k, v) in extra ?? []) body[k] = v;
        return body;
    }

    private (string Name, object? Args) Call(string name) => _host.Sql.Calls.Last(c => c.Name == name);

    private IEnumerable<(string Name, object? Args)> Merges() => _host.Sql.Calls.Where(c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal)
        // The sign-in stores the Dashboards panel's start once (DashboardTypeAccess), not this setting.
        && FakeSql.Arg(c.Args, "SettingKey") != Zed.Portal.Features.Staff.Users.DashboardTypeAccess.Setting);

    private string? Saved(string key) => FakeSql.Arg(Merges().LastOrDefault(c => FakeSql.Arg(c.Args, "SettingKey") == key).Args, "SettingValue");

    // ---- the Add form, verification off (the default) ---------------------------------------

    [Fact]
    public async Task The_agency_list_shows_the_pan()
    {
        _host.Sql.Procs["SP_GET_USERS_BY_ROLE"] = _ => FakeSql.Sets([
            new { Id = 1, UserId = "ZEDBA0099", UserName = "Typed Pro", IsActive = true, IdStatus = "Active", IsCertAttached = 0 },
            new { Id = 2, UserId = "ZEDBA0100", UserName = "Old Pro", IsActive = true, IdStatus = "Active", IsCertAttached = 0 }]);
        _host.Sql.Queries[ProfessionalVerification.PansSql] = _ => [new { UserId = "ZEDBA0099 ", PanNo = "ABCDE1234F" }];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");

        var rows = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/mine");
        Assert.Equal("ABCDE1234F", rows[0].GetProperty("PanNo").GetString());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("PanNo").ValueKind);
    }

    [Fact]
    public async Task By_default_verification_is_off_and_the_agency_creates_with_the_typed_details_and_pan()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var options = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/options");
        Assert.Equal("Off", options.GetProperty("verification").GetProperty("mode").GetString());
        Assert.True(options.GetProperty("verification").GetProperty("needsPan").GetBoolean());
        var lookup = await client.PostAsJsonAsync("/api/staff/users/assessors/lookup", new { assessorType = "BronzeAssessor", certificateNo = "BA1234", email = "pro@zed.test" });
        Assert.Equal(ProfessionalVerification.OffLookupMessage, await lookup.ProblemTitle());

        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var insert = Call("SP_INSERT_USER");
        Assert.Equal("Typed Pro", FakeSql.Arg(insert.Args, "UserName"));
        Assert.Equal("typed@zed.test", FakeSql.Arg(insert.Args, "Email"));
        Assert.Equal("9222222222", FakeSql.Arg(insert.Args, "MobileNo"));
        Assert.Equal("BA1234", FakeSql.Arg(insert.Args, "CertificateNo"));
        Assert.Equal("typed@zed.test", FakeSql.Arg(insert.Args, "ProfessionalEmail"));
        Assert.Equal("AGENCY1", FakeSql.Arg(insert.Args, "CreatedBy"));
        Assert.Equal("BA1234", FakeSql.Arg(Call(AssessorPeople.OthersSql).Args, "CertificateNo"));
        var pan = Call(ProfessionalVerification.SavePanSql);
        Assert.Equal(("ZEDBA0099", "ABCDE1234F"), (FakeSql.Arg(pan.Args, "UserId"), FakeSql.Arg(pan.Args, "Pan")));
        // Main: the same PAN on the assessor's copy in ZED_SURVEILLANCE (SP_INSERT_USER writes that row too).
        var copy = Call(ProfessionalVerification.SaveSurveillancePanSql);
        Assert.Equal(("ZEDBA0099", "ABCDE1234F"), (FakeSql.Arg(copy.Args, "UserId"), FakeSql.Arg(copy.Args, "Pan")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffUserRules.ProfessionalProcedure);
        Assert.Equal("typed@zed.test", Assert.Single(_host.Email.Sent).To);
    }

    /// <summary>2026-11-26 (the user: "There is no certificate issuance" for an incentive scheme officer).</summary>
    [Fact]
    public async Task An_incentive_agency_adds_a_verification_officer_without_certificate_or_pan()
    {
        _host.Sql.Queries[Zed.Portal.Features.Incentives.Agencies.IncentiveAgencies.KindOfSql] = args =>
            FakeSql.Arg(args, "UserId") == "AGENCY1" ? [new { RoleId = 2, AgencyKind = "SchemeDesktop", CreatorKind = (string?)null }] : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["certificateNo"] = null, ["pan"] = null, ["assessorType"] = null }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var insert = Call("SP_INSERT_USER");
        Assert.Equal(("Typed Pro", "typed@zed.test", "9222222222"), (FakeSql.Arg(insert.Args, "UserName"), FakeSql.Arg(insert.Args, "Email"), FakeSql.Arg(insert.Args, "MobileNo")));
        Assert.Null(FakeSql.Arg(insert.Args, "CertificateNo"));
        Assert.StartsWith("Verification Officer Login Details", Assert.Single(_host.Email.Sent).Subject);
        // The typed details are still required.
        var bad = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["certificateNo"] = null, ["pan"] = null, ["mobileNo"] = "12" }));
        Assert.Equal("Please enter a valid 10 digit mobile number.", await bad.ProblemTitle());
    }

    [Theory]
    [InlineData("pan", null, "Please enter a valid PAN (e.g. ABCDE1234F).")]
    [InlineData("pan", "ABCD1234F", "Please enter a valid PAN (e.g. ABCDE1234F).")]
    [InlineData("pan", "ABCDE12345", "Please enter a valid PAN (e.g. ABCDE1234F).")]
    [InlineData("userName", "", "Please enter the name (up to 100 characters).")]
    [InlineData("emailId", "not-a-mail", "Please enter a valid Email ID.")]
    [InlineData("mobileNo", "12345", "Please enter a valid 10 digit mobile number.")]
    [InlineData("certificateNo", "", "Please enter a valid Certificate Number.")]
    public async Task With_verification_off_the_pan_and_typed_details_are_required(string field, string? value, string message)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { [field] = value }));
        Assert.Equal(message, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");
    }

    [Fact]
    public async Task A_pan_card_as_id_proof_takes_the_pan_above_and_a_different_number_is_refused()
    {
        // 2026-11-21 (Assessment Agency UI audit, item 5): the PAN is not asked twice.
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var other = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["idProofType"] = "PAN Card", ["idProofNumber"] = "ZZZZZ9999Z" }));
        Assert.Equal("The PAN Card number must be the PAN entered above.", await other.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");

        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["idProofType"] = "PAN Card", ["idProofNumber"] = "" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var insert = Call("SP_INSERT_USER");
        Assert.Equal("PAN Card", FakeSql.Arg(insert.Args, "IdProofType"));
        Assert.Equal("ABCDE1234F", FakeSql.Arg(insert.Args, "IdProofNumber"));
    }

    [Fact]
    public async Task A_certificate_used_by_another_person_is_refused()
    {
        _host.Sql.Queries[AssessorPeople.OthersSql] = args => FakeSql.Arg(args, "CertificateNo") == "BA1234"
            ? [new { UserId = "ZEDAS0777", CreatedBy = "AGENCY2", Cert = "BA1234", Pan = "ZZZZZ9999Z", Bronze = false, SameCertificate = true }] : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal(ProfessionalVerification.AlreadyMapped, await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");
        Assert.Empty(_host.Email.Sent);
    }

    // ---- training portal: as before ---------------------------------------------------------

    [Fact]
    public async Task The_training_portal_mode_still_uses_the_procedure_and_keeps_a_given_pan()
    {
        UseMode(_host, "TrainingPortal");
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var options = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/options");
        Assert.Equal("TrainingPortal", options.GetProperty("verification").GetProperty("mode").GetString());
        Assert.False(options.GetProperty("verification").GetProperty("needsPan").GetBoolean());

        // No PAN on the training portal's form: none is written.
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["pan"] = null, ["professionalEmail"] = "pro@zed.test" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Training Pro", FakeSql.Arg(Call("SP_INSERT_USER").Args, "UserName"));
        Assert.Equal("BA1234", FakeSql.Arg(Call(StaffUserRules.ProfessionalProcedure).Args, "CertificationNo"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == ProfessionalVerification.SavePanSql);

        r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["professionalEmail"] = "pro@zed.test" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ABCDE1234F", FakeSql.Arg(Call(ProfessionalVerification.SavePanSql).Args, "Pan"));

        var bad = await client.PostAsJsonAsync("/api/staff/users/assessors", Body(new() { ["professionalEmail"] = "other@zed.test" }));
        Assert.Equal("No certified professional was found in the training portal for this certificate number and e-mail.", await bad.ProblemTitle());
    }

    // ---- 2027-01-02 (rule 80): the check cannot be got round -----------------------------------

    private const string Add = "/api/staff/users/assessors";
    private bool Inserted => _host.Sql.Calls.Any(c => c.Name == "SP_INSERT_USER");

    /// <summary>A direct request without the page's search: the server looks the person up itself and never takes the typed details.</summary>
    [Theory]
    [InlineData("BronzeAssessor", "AS7777", "When only Bronze is ticked, the certificate number must be a Bronze assessor's (it starts with BA).")]
    [InlineData("Assessor", "BA7777", "For the levels ticked, the certificate number must be an assessor's (it starts with AS).")]
    public async Task A_direct_save_of_an_unknown_certificate_is_refused_and_says_which_certificate_the_levels_need(string type, string cert, string hint)
    {
        UseMode(_host, "TrainingPortal");
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync(Add, Body(new() { ["assessorType"] = type, ["certificateNo"] = cert, ["professionalEmail"] = "pro@zed.test" }));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.EndsWith(hint, await r.ProblemTitle());
        // Without the registered e-mail (the typed details only).
        r = await client.PostAsJsonAsync(Add, Body());
        Assert.Equal("Please enter the registered Email Id.", await r.ProblemTitle());
        Assert.False(Inserted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    public async Task A_training_portal_record_without_a_mobile_number_is_refused(string? contact)
    {
        UseMode(_host, "TrainingPortal");
        _host.Sql.Procs[StaffUserRules.ProfessionalProcedure] = _ => FakeSql.Sets(
            [new { Email = "pro@zed.test", ContactNumber = contact, Name = "Training Pro", CertificateNo = "{}" }], [new { Status = 1, ErrorMessage = "ok" }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(ProfessionalVerification.TrainingNoMobile, await (await client.PostAsJsonAsync(Add, Body(new() { ["professionalEmail"] = "pro@zed.test" }))).ProblemTitle());
        Assert.False(Inserted);
    }

    [Fact]
    public async Task The_training_portal_or_the_api_out_of_reach_refuses_with_a_clear_message()
    {
        UseMode(_host, "TrainingPortal");
        _host.Sql.Procs[StaffUserRules.ProfessionalProcedure] = _ => throw new Unreachable();
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(ProfessionalVerification.TrainingUnreachable, await (await client.PostAsJsonAsync(Add, Body(new() { ["professionalEmail"] = "pro@zed.test" }))).ProblemTitle());

        UseApi();
        _host.ProfessionalApi.Respond = _ => throw new HttpRequestException("no route");
        Assert.Equal("The other portal could not be reached. Please try again later.", await (await client.PostAsJsonAsync(Add, Body())).ProblemTitle());
        _host.ProfessionalApi.Respond = _ => throw new TaskCanceledException();
        Assert.Equal("The other portal did not answer in time. Please try again later.", await (await client.PostAsJsonAsync(Add, Body())).ProblemTitle());
        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>sign in</html>") };
        Assert.Equal("The other portal's answer could not be read.", await (await client.PostAsJsonAsync(Add, Body())).ProblemTitle());
        Assert.False(Inserted);
    }

    private sealed class Unreachable : System.Data.Common.DbException;

    /// <summary>A setting that cannot be read was taken as Off for 30 seconds: an unchecked person could be added.</summary>
    [Fact]
    public async Task When_the_setting_cannot_be_read_nobody_is_added()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        _host.Sql.Queries[SettingsQuery] = _ => throw new Unreachable();
        try { Assert.False((await client.PostAsJsonAsync(Add, Body())).IsSuccessStatusCode); }
        catch (Unreachable) { /* the test server passes an unhandled error on */ }
        Assert.False(Inserted);
    }

    /// <summary>The Admin's switch counts from the next request (it was cached for 30 seconds), also for a form already open.</summary>
    [Fact]
    public async Task A_switch_of_the_mode_counts_at_once_and_an_open_form_is_told()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        async Task<string?> Mode() => (await client.GetFromJsonAsync<JsonElement>(Add + "/options")).GetProperty("verification").GetProperty("mode").GetString();
        Assert.Equal("Off", await Mode());
        UseMode(_host, "TrainingPortal");
        Assert.Equal("TrainingPortal", await Mode());
        var r = await client.PostAsJsonAsync(Add, Body(new() { ["verification"] = "Off" }));
        Assert.Equal((HttpStatusCode.Conflict, ProfessionalVerification.ChangedMessage), (r.StatusCode, await r.ProblemTitle()));
        UseApi();
        Assert.Equal("Api", await Mode());
        r = await client.PostAsJsonAsync(Add + "/lookup", new { assessorType = "BronzeAssessor", certificateNo = "BA1234", email = "pro@zed.test", verification = "TrainingPortal" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Empty(_host.ProfessionalApi.Requests);
        Assert.False(Inserted);
    }

    // ---- editing a person already added -----------------------------------------------------

    private Dictionary<string, object?> Person(Dictionary<string, object?>? extra = null)
    {
        var row = new Dictionary<string, object?>
        {
            ["UserId"] = "ZEDAS0001", ["UserName"] = "Saved Pro", ["RoleId"] = 3, ["IsActive"] = true, ["CreatedBy"] = "AGENCY1", ["MobileNo"] = "9000000001",
            ["Email"] = "saved@zed.test", ["ProfessionalEmailId"] = "pro@zed.test", ["Address"] = "Street", ["Pincode"] = "560001", ["IdProofType"] = "PAN Card",
            ["IdProofNumber"] = "ABCDE1234F", ["PanNo"] = "ABCDE1234F", ["AssessorType"] = "BronzeAssessor", ["CertificateNo"] = "BA1234", ["SectorActivity"] = "Both",
        };
        foreach (var (k, v) in extra ?? []) row[k] = v;
        var before = _host.Sql.Procs.GetValueOrDefault("SP_GET_USER_DETAILS_BY_USER_ID");
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Arg(args, "UserId") == "ZEDAS0001"
            ? FakeSql.Sets([row], [new { States = "KERALA" }], [], []) : before?.Invoke(args) ?? FakeSql.Sets([], [], [], []);
        return row;
    }

    private static object Edit(string? mobile = null, string idProofType = "PAN Card", string idProofNumber = "", object? assessments = null) => new
    {
        address = "New address", pinCode = "560002", idProofType, idProofNumber, states = new[] { "KERALA" }, sectorActivity = "Both", mobileNo = mobile, assessments,
    };

    private static readonly object[] Silver = [new { level = "Silver", modes = new[] { "Desktop" } }];
    private bool Updated => _host.Sql.Calls.Any(c => c.Name == "SP_UPDATE_USER");

    [Fact]
    public async Task With_the_training_portal_a_new_mobile_number_must_be_the_registers()
    {
        UseMode(_host, "TrainingPortal");
        Person();
        string? contact = "+91 91234 56780";
        _host.Sql.Queries[ProfessionalVerification.RegisterSql("BA1234", false)!] = args =>
            FakeSql.Arg(args, "RegisteredEmail") == "pro@zed.test" && FakeSql.Arg(args, "CertificateNo") == "BA1234"
                ? [new { Name = "Saved Pro", Email = "saved@zed.test", MobileNo = contact }] : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");

        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9888888888"));
        Assert.StartsWith("The mobile number comes from the training portal", await r.ProblemTitle());
        r = await client.PostAsJsonAsync(Add + "/ZEDAS0001/mobile", new { mobileNo = "9888888888" });
        Assert.StartsWith("The mobile number comes from the training portal", await r.ProblemTitle());
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(HttpStatusCode.BadRequest, (await master.PostAsJsonAsync(Add + "/ZEDAS0001/mobile", new { mobileNo = "9888888888" })).StatusCode);
        Assert.False(Updated);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("UPDATE Users SET MobileNo", StringComparison.Ordinal));

        // The number the training portal has now: read by the page, then saved.
        var now = await (await client.PostAsJsonAsync(Add + "/ZEDAS0001/registered-mobile", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("9123456780", now.GetProperty("mobileNo").GetString());
        r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9123456780"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var update = Call("SP_UPDATE_USER");
        Assert.Equal(("Saved Pro", "saved@zed.test", "9123456780"), (FakeSql.Arg(update.Args, "UserName"), FakeSql.Arg(update.Args, "Email"), FakeSql.Arg(update.Args, "MobileNo")));
        Assert.Null(FakeSql.Arg(update.Args, "CertificateNo"));

        _host.Sql.Queries[ProfessionalVerification.RegisterSql("BA1234", false)!] = _ => throw new Unreachable();
        r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9777777777"));
        Assert.EndsWith(ProfessionalVerification.TrainingUnreachable, await r.ProblemTitle());
    }

    [Fact]
    public async Task With_the_api_a_new_mobile_number_must_be_the_one_it_answers_for_the_saved_certificate_and_pan()
    {
        UseApi();
        Person();
        _host.ProfessionalApi.Respond = _ => Json(new { status = true, data = new { fullName = "Saved Pro", email = "saved@zed.test", phone = "9123456780" } });
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9888888888"));
        Assert.StartsWith("The mobile number comes from the other portal", await r.ProblemTitle());
        var sent = JsonDocument.Parse(_host.ProfessionalApi.Requests.Last().Body!).RootElement;
        Assert.Equal(("BA1234", "ABCDE1234F"), (sent.GetProperty("certificateNo").GetString(), sent.GetProperty("pan").GetString()));
        Assert.False(Updated);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9123456780"))).StatusCode);

        Person(new() { ["PanNo"] = null, ["IdProofType"] = "Aadhaar Card", ["IdProofNumber"] = "123412341234" });
        r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("9888888888", "Aadhaar Card"));
        Assert.Contains("No PAN is saved for this login", await r.ProblemTitle());
    }

    /// <summary>People already added stay as they are: an edit that changes none of the checked details asks nobody.</summary>
    [Theory]
    [InlineData("TrainingPortal")]
    [InlineData("Api")]
    public async Task Other_edits_of_a_person_already_added_ask_no_register(string mode)
    {
        if (mode == "Api") UseApi(); else UseMode(_host, mode);
        // An old number the typing rule would refuse stays too.
        Person(new() { ["CertificateNo"] = null, ["PanNo"] = null, ["MobileNo"] = "5000000001" });
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit("5000000001"))).StatusCode);
        Assert.Equal("5000000001", FakeSql.Arg(Call("SP_UPDATE_USER").Args, "MobileNo"));
        Assert.Empty(_host.ProfessionalApi.Requests);
    }

    /// <summary>Added with a Bronze certificate, then ticked for Silver: the edit got round the check of the Add form.</summary>
    [Fact]
    public async Task A_bronze_certificate_cannot_be_ticked_for_other_levels_later()
    {
        UseMode(_host, "TrainingPortal");
        Person();
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(assessments: Silver));
        Assert.StartsWith("This assessor's certificate is for Bronze only.", await r.ProblemTitle());
        Assert.False(Updated);

        // An assessor certificate of which only Bronze was ticked so far.
        Person(new() { ["CertificateNo"] = "AS1234" });
        r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(assessments: Silver));
        Assert.StartsWith("The new levels were not saved. The training portal has no record", await r.ProblemTitle());
        _host.Sql.Queries[ProfessionalVerification.RegisterSql("AS1234", false)!] = _ => [new { Name = "Saved Pro", Email = "saved@zed.test", MobileNo = (string?)null }];
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(assessments: Silver))).StatusCode);

        // Off: as before.
        UseMode(_host, "Off");
        Person();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(assessments: Silver))).StatusCode);
    }

    [Fact]
    public async Task With_a_check_on_the_pan_card_of_an_edit_must_be_the_saved_pan()
    {
        UseApi();
        Person(new() { ["IdProofType"] = "Aadhaar Card", ["IdProofNumber"] = "123412341234" });
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(idProofNumber: "ZZZZZ9999Z"));
        Assert.Equal("The PAN Card number must be the PAN saved for this login.", await r.ProblemTitle());
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Edit(idProofNumber: "abcde1234f"))).StatusCode);
    }

    // ---- rule 90: every detail may be edited while the check is off; what was fetched stays while it is on ----

    /// <summary>An edit of a saved person with some details sent.</summary>
    private static Dictionary<string, object?> Change(params (string Key, object? Value)[] fields)
    {
        var body = new Dictionary<string, object?>
        {
            ["address"] = "Street", ["pinCode"] = "560001", ["idProofType"] = "PAN Card", ["idProofNumber"] = "", ["states"] = new[] { "KERALA" }, ["sectorActivity"] = "Both",
        };
        foreach (var (k, v) in fields) body[k] = v;
        return body;
    }

    private void Fetched(string? stored) => _host.Sql.Queries[FetchedDetails.ReadSql] = _ => stored is null ? new string?[] { null } : [stored];
    private string? KeptFetched => FakeSql.Arg(_host.Sql.Calls.LastOrDefault(c => c.Name == FetchedDetails.SaveSql).Args, "Fetched");

    private string HistoryDetails => _host.Sql.Calls.Where(c => c.Name.Contains("UserBlockHistory", StringComparison.Ordinal))
        .Select(c => FakeSql.Arg(c.Args, "Details")).LastOrDefault(d => !string.IsNullOrEmpty(d)) ?? "";

    [Theory]
    [InlineData("Off", "")]
    [InlineData("TrainingPortal", "certificateNo,name,email,mobile")]
    [InlineData("Api", "certificateNo,pan,name,email,mobile")]
    public async Task Adding_a_person_keeps_which_details_were_fetched(string mode, string kept)
    {
        if (mode == "Api") UseApi(); else UseMode(_host, mode);
        _host.ProfessionalApi.Respond = _ => Json(new { status = true, data = new { fullName = "Api Pro", email = "api@zed.test", phone = "9123456780" } });
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync(Add, Body(new() { ["professionalEmail"] = "pro@zed.test" }));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.Equal(kept, KeptFetched);
    }

    [Theory]
    [InlineData("AGENCY1")]
    [InlineData("MASTER1")]
    public async Task With_the_check_off_every_detail_is_edited_and_kept_in_the_history(string user)
    {
        Person();
        Fetched("certificateNo,pan,name,email,mobile");
        var client = await UsersMastersLogin.SignInAsync(_host, user);
        var details = await client.GetFromJsonAsync<JsonElement>(Add + "/ZEDAS0001");
        Assert.True(details.GetProperty("canEdit").GetBoolean());
        Assert.Equal(0, details.GetProperty("locked").GetArrayLength());

        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("userName", "New Name"), ("emailId", "new@zed.test"), ("mobileNo", "9888888888"),
            ("certificateNo", "BA7777"), ("pan", "fghij5678k"), ("address", "Other Street")));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var update = Call("SP_UPDATE_USER").Args;
        Assert.Equal(("ZEDAS0001", "New Name", "new@zed.test", "9888888888"),
            (FakeSql.Arg(update, "UserId"), FakeSql.Arg(update, "UserName"), FakeSql.Arg(update, "Email"), FakeSql.Arg(update, "MobileNo")));
        // The PAN card's number is the PAN.
        Assert.Equal("FGHIJ5678K", FakeSql.Arg(update, "IdProofNumber"));
        Assert.Equal("BA7777", FakeSql.Arg(Call(StaffAssessorsController.SaveCertificateSql).Args, "CertificateNo"));
        Assert.Equal("FGHIJ5678K", FakeSql.Arg(Call(ProfessionalVerification.SavePanSql).Args, "Pan"));
        Assert.Equal("FGHIJ5678K", FakeSql.Arg(Call(ProfessionalVerification.SaveSurveillancePanSql).Args, "Pan"));
        foreach (var value in new[] { "Saved Pro", "New Name", "saved@zed.test", "new@zed.test", "9000000001", "9888888888", "BA1234", "BA7777", "ABCDE1234F", "FGHIJ5678K", "Other Street" })
            Assert.Contains(value, HistoryDetails);
        // Typed now: none of them is locked when the check comes back.
        Assert.Equal("", KeptFetched);
    }

    [Theory]
    [InlineData("userName", "", "Please enter the name (up to 100 characters).")]
    [InlineData("emailId", "", "Please enter a valid Email ID.")]
    [InlineData("emailId", "not-an-address", "Please enter a valid Email ID.")]
    [InlineData("mobileNo", "5888888888", "Please enter a valid 10 digit mobile number.")]
    [InlineData("certificateNo", "", "Please enter a valid Certificate Number.")]
    [InlineData("pan", "", "Please enter a valid PAN (e.g. ABCDE1234F).")]
    [InlineData("idProofNumber", "ZZZZZ9999Z", "The PAN Card number must be the PAN entered above.")]
    public async Task With_the_check_off_the_usual_checks_stay(string field, string value, string message)
    {
        Person();
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var body = Change((field, value));
        if (field == "idProofNumber") body["pan"] = "FGHIJ5678K";
        Assert.Equal(message, await (await client.PutAsJsonAsync(Add + "/ZEDAS0001", body)).ProblemTitle());
        Assert.False(Updated);
    }

    [Fact]
    public async Task A_changed_address_or_certificate_of_somebody_else_is_refused()
    {
        Person();
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        _host.Sql.Queries[StaffContacts.Sql] = args => FakeSql.Arg(args, "Email") is null && FakeSql.Arg(args, "MobileNo") is null ? []
            : [new { UserId = "ZEDAS0777", CreatedBy = "AGENCY2", SameEmail = true }];
        Assert.Equal(StaffContacts.EmailTaken, await (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("emailId", "taken@zed.test")))).ProblemTitle());
        _host.Sql.Queries[AssessorPeople.OthersSql] = _ =>
            [new { UserId = "ZEDAS0777", CreatedBy = "AGENCY2", Cert = "BA7777", Pan = "QQQQQ1111Q", Bronze = false, SameCertificate = true }];
        Assert.Equal(ProfessionalVerification.AlreadyMapped, await (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("certificateNo", "BA7777")))).ProblemTitle());
        Assert.False(Updated);
    }

    [Theory]
    [InlineData("TrainingPortal", "the training portal")]
    [InlineData("Api", "the other portal")]
    public async Task With_a_check_on_a_fetched_detail_is_neither_changed_nor_emptied(string mode, string portal)
    {
        if (mode == "Api") UseApi(); else UseMode(_host, mode);
        Person();
        var own = string.Join(',', FetchedDetails.Of(Enum.Parse<ProfessionalVerificationMode>(mode)));
        Fetched(own);
        foreach (var user in new[] { "AGENCY1", "MASTER1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            var details = await client.GetFromJsonAsync<JsonElement>(Add + "/ZEDAS0001");
            Assert.Equal(own, string.Join(',', details.GetProperty("locked").EnumerateArray().Select(x => x.GetString())));
            foreach (var (key, what) in new[] { ("userName", "name"), ("emailId", "e-mail ID"), ("certificateNo", "certificate number") })
                foreach (var value in new[] { "", "other@zed.test" })
                    Assert.Equal($"The {what} comes from {portal} and cannot be changed or removed here.",
                        await (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change((key, value)))).ProblemTitle());
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("mobileNo", "9888888888")))).StatusCode);
        }
        Assert.False(Updated);
        // What the agency typed itself stays open, and the values as they are saved are no change.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await agency.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("address", "Other Street"), ("userName", "Saved Pro"), ("emailId", "saved@zed.test"), ("certificateNo", "BA1234"), ("pan", "ABCDE1234F")));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.Contains("Other Street", HistoryDetails);
        // The training portal knows no PAN: it was typed.
        var pan = await agency.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("pan", "FGHIJ5678K")));
        Assert.Equal(mode == "Api" ? HttpStatusCode.BadRequest : HttpStatusCode.OK, pan.StatusCode);
    }

    /// <summary>Added while the check was off: nothing was fetched, so nothing is locked. Not known (added before): all stays locked, as it was.</summary>
    [Fact]
    public async Task With_a_check_on_a_typed_person_is_edited_and_a_person_of_unknown_source_stays_locked()
    {
        UseApi();
        Person();
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Fetched(null);
        Assert.Equal("The name cannot be changed or removed while certificates are checked with the other portal.",
            await (await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("userName", "New Name")))).ProblemTitle());
        Assert.False(Updated);
        Fetched("");
        var r = await client.PutAsJsonAsync(Add + "/ZEDAS0001", Change(("userName", "New Name"), ("mobileNo", "9888888888")));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Assert.Equal(("New Name", "9888888888"), (FakeSql.Arg(Call("SP_UPDATE_USER").Args, "UserName"), FakeSql.Arg(Call("SP_UPDATE_USER").Args, "MobileNo")));
        Assert.Empty(_host.ProfessionalApi.Requests);
    }

    /// <summary>Re-enabling brings back a person already added: no register is asked.</summary>
    [Fact]
    public async Task Unblocking_a_person_already_added_asks_no_register()
    {
        UseApi();
        Person(new() { ["IsActive"] = false });
        _host.Sql.Procs["SP_BLOCK_UNBLOCK_USER"] = _ => FakeSql.Sets([new { StatusCode = "200" }]);
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(Add + "/ZEDAS0001/unblock", new { reason = "Back" })).StatusCode);
        Assert.Empty(_host.ProfessionalApi.Requests);
    }

    // ---- another portal's API ---------------------------------------------------------------

    [Fact]
    public async Task The_api_mode_calls_the_other_portal_with_the_key_and_maps_its_answer()
    {
        UseApi();
        _host.ProfessionalApi.Respond = _ => Json(new { status = "success", data = new { fullName = "Api Pro", email = "api@zed.test", phone = "+91 93333 33333" } });
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var options = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/options");
        Assert.Equal("Api", options.GetProperty("verification").GetProperty("mode").GetString());

        var noPan = await client.PostAsJsonAsync("/api/staff/users/assessors/lookup", new { assessorType = "BronzeAssessor", certificateNo = "BA1234" });
        Assert.Equal("Please enter a valid PAN (e.g. ABCDE1234F).", await noPan.ProblemTitle());
        var lookup = await client.PostAsJsonAsync("/api/staff/users/assessors/lookup", new { assessorType = "BronzeAssessor", certificateNo = "BA1234", pan = "abcde1234f" });
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        var p = await lookup.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Api Pro", "api@zed.test", "9333333333"), (p.GetProperty("name").GetString(), p.GetProperty("email").GetString(), p.GetProperty("mobileNo").GetString()));
        var sent = Assert.Single(_host.ProfessionalApi.Requests);
        Assert.Equal(("POST", "https://pro.example.test/verify"), (sent.Method, sent.Uri.ToString()));
        Assert.Equal("the-secret-key", sent.Headers["x-api-key"]);
        var json = JsonDocument.Parse(sent.Body!).RootElement;
        Assert.Equal(("BA1234", "ABCDE1234F"), (json.GetProperty("certificateNo").GetString(), json.GetProperty("pan").GetString()));

        // Create: the API's details, not the typed ones.
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var insert = Call("SP_INSERT_USER");
        Assert.Equal(("Api Pro", "api@zed.test", "9333333333"), (FakeSql.Arg(insert.Args, "UserName"), FakeSql.Arg(insert.Args, "Email"), FakeSql.Arg(insert.Args, "MobileNo")));
        Assert.Equal("api@zed.test", FakeSql.Arg(insert.Args, "ProfessionalEmail"));
        Assert.Equal("ABCDE1234F", FakeSql.Arg(Call(ProfessionalVerification.SavePanSql).Args, "Pan"));
        Assert.Equal(2, _host.ProfessionalApi.Requests.Count);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == StaffUserRules.ProfessionalProcedure);
    }

    [Fact]
    public async Task The_api_mode_sends_a_query_with_get_and_explains_what_failed()
    {
        UseApi("GET");
        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        var client = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors/lookup", new { assessorType = "BronzeAssessor", certificateNo = "BA1234", pan = "ABCDE1234F" });
        Assert.Equal("No certified professional was found for this certificate number and PAN.", await r.ProblemTitle());
        var sent = Assert.Single(_host.ProfessionalApi.Requests);
        Assert.Equal("GET", sent.Method);
        Assert.Equal("?certificateNo=BA1234&pan=ABCDE1234F", sent.Uri.Query);

        _host.ProfessionalApi.Respond = _ => Json(new { status = false, data = new { fullName = "X", email = "x@zed.test", phone = "9333333333" } });
        r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal("The other portal did not confirm this certificate number and PAN.", await r.ProblemTitle());

        _host.ProfessionalApi.Respond = _ => Json(new { status = true, data = new { fullName = "X", email = "x@zed.test" } });
        r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal("The other portal's answer has no valid 10 digit mobile number for this professional.", await r.ProblemTitle());

        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.StartsWith("The other portal answered with an error (HTTP 500)", await r.ProblemTitle());

        _host.Sql.Queries[AssessorPeople.OthersSql] = _ =>
            [new { UserId = "ZEDAS0777", CreatedBy = "AGENCY2", Cert = "BA1234", Pan = "ZZZZZ9999Z", Bronze = false, SameCertificate = true }];
        var calls = _host.ProfessionalApi.Requests.Count;
        r = await client.PostAsJsonAsync("/api/staff/users/assessors", Body());
        Assert.Equal(ProfessionalVerification.AlreadyMapped, await r.ProblemTitle());
        Assert.Equal(calls, _host.ProfessionalApi.Requests.Count);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");
    }

    // ---- the Admin's setting ----------------------------------------------------------------

    [Theory]
    [InlineData("AGENCY1")]
    [InlineData("MASTER1")]
    [InlineData("SUPER1")]
    public async Task Only_the_admin_reaches_the_setting(string user)
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url)).StatusCode);
        var client = await UsersMastersLogin.SignInAsync(_host, user);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Url, new { mode = "Off" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Url + "/test", new { certificateNo = "BA1", pan = "ABCDE1234F" })).StatusCode);
        Assert.Empty(Merges());
    }

    [Fact]
    public async Task The_setting_is_off_by_default_and_never_returns_the_key()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var view = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal("Off", view.GetProperty("mode").GetString());
        Assert.Equal("main", view.GetProperty("portal").GetString());
        Assert.False(view.GetProperty("api").GetProperty("keySet").GetBoolean());
        Assert.Equal("certificateNo", view.GetProperty("api").GetProperty("certificateField").GetString());

        UseApi();
        await _host.Services.GetRequiredService<IPortalSettings>().SetAsync("Test.Unused", null, "TEST"); // clears the cache
        var text = await client.GetStringAsync(Url);
        Assert.DoesNotContain("the-secret-key", text);
        Assert.DoesNotContain("dpapi1:", text);
        view = JsonDocument.Parse(text).RootElement;
        Assert.Equal("Api", view.GetProperty("mode").GetString());
        Assert.True(view.GetProperty("api").GetProperty("keySet").GetBoolean());
        Assert.True(view.GetProperty("api").GetProperty("keyReadable").GetBoolean());
        Assert.Equal("x-api-key", view.GetProperty("api").GetProperty("keyHeader").GetString());
        Assert.Equal("data.fullName", view.GetProperty("api").GetProperty("nameField").GetString());
    }

    [Fact]
    public async Task Saving_the_api_encrypts_the_key_and_a_blank_key_keeps_it()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Please choose how professionals are verified.", await (await client.PutAsJsonAsync(Url, new { mode = "Sometimes" })).ProblemTitle());
        Assert.Equal("The API address must be a full https:// address (up to 500 characters).",
            await (await client.PutAsJsonAsync(Url, new { mode = "Api", url = "http://pro.example.test/verify" })).ProblemTitle());
        Assert.Equal("Please enter the key for the header x-api-key.",
            await (await client.PutAsJsonAsync(Url, new { mode = "Api", url = "https://pro.example.test/verify", keyHeader = "x-api-key" })).ProblemTitle());
        Assert.StartsWith("The name field name",
            await (await client.PutAsJsonAsync(Url, new { mode = "Api", url = "https://pro.example.test/verify", nameField = "full name" })).ProblemTitle());
        Assert.Empty(Merges());

        var r = await client.PutAsJsonAsync(Url, new
        {
            mode = "Api", url = "https://pro.example.test/verify", method = "get", keyHeader = "x-api-key", key = "k-123", nameField = "data.fullName",
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Api", Saved(ProfessionalVerification.ModeKey));
        Assert.Equal("GET", Saved(ProfessionalVerification.MethodKey));
        Assert.Equal("pan", Saved(ProfessionalVerification.PanFieldKey));
        Assert.Equal("data.fullName", Saved(ProfessionalVerification.NameFieldKey));
        var key = Saved(ProfessionalVerification.KeyKey)!;
        Assert.NotEqual("k-123", key);
        Assert.Equal("k-123", SettingSecret.Unprotect(key));

        // With a saved key, a blank key keeps it.
        UseApi();
        var keyWrites = Merges().Count(c => FakeSql.Arg(c.Args, "SettingKey") == ProfessionalVerification.KeyKey);
        r = await client.PutAsJsonAsync(Url, new { mode = "Api", url = "https://pro.example.test/verify", keyHeader = "x-api-key" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(keyWrites, Merges().Count(c => FakeSql.Arg(c.Args, "SettingKey") == ProfessionalVerification.KeyKey));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("DELETE FROM dbo.V4Settings", StringComparison.Ordinal)
            && FakeSql.Arg(c.Args, "SettingKey") == ProfessionalVerification.KeyKey);

        // Off: only the mode.
        r = await client.PutAsJsonAsync(Url, new { mode = "off" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Off", Saved(ProfessionalVerification.ModeKey));
    }

    [Fact]
    public async Task The_test_button_calls_the_api_as_on_the_form_with_the_saved_key()
    {
        UseApi();
        _host.ProfessionalApi.Respond = _ => Json(new { ok = 1, result = new[] { new { name = "Tested Pro", email = "t@zed.test", mobile = "9444444444" } } });
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Please enter a valid PAN (e.g. ABCDE1234F).",
            await (await client.PostAsJsonAsync(Url + "/test", new { certificateNo = "BA1234", pan = "123" })).ProblemTitle());
        var r = await client.PostAsJsonAsync(Url + "/test", new
        {
            certificateNo = "BA1234", pan = "abcde1234f", url = "https://other.example.test/check", method = "POST", keyHeader = "x-api-key",
            certificateField = "certNo", panField = "panNo", nameField = "result.name", emailField = "result.email", mobileField = "result.mobile",
            successField = "ok",
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var t = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(t.GetProperty("ok").GetBoolean());
        Assert.Equal(("Tested Pro", "t@zed.test", "9444444444"), (t.GetProperty("name").GetString(), t.GetProperty("email").GetString(), t.GetProperty("mobileNo").GetString()));
        var sent = Assert.Single(_host.ProfessionalApi.Requests);
        Assert.Equal("https://other.example.test/check", sent.Uri.ToString());
        Assert.Equal("the-secret-key", sent.Headers["x-api-key"]);
        Assert.Equal("ABCDE1234F", JsonDocument.Parse(sent.Body!).RootElement.GetProperty("panNo").GetString());
        Assert.Empty(Merges());

        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        t = await (await client.PostAsJsonAsync(Url + "/test", new { certificateNo = "BA1234", pan = "ABCDE1234F", url = "https://other.example.test/check" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(t.GetProperty("ok").GetBoolean());
        Assert.Equal("No certified professional was found for this certificate number and PAN.", t.GetProperty("error").GetString());
    }
}
