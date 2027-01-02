using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Core.Data;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Fees;

namespace Zed.Consultancy.Api.Tests;

/// <summary>Signs test clients in through the real staff login of this host (SP_GET_USER_DETAILS faked).</summary>
internal static class ConsultancyLogin
{
    public static readonly Dictionary<string, int> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ADMIN1"] = 1, ["CO1"] = 2, ["CO2"] = 2, ["CONS1"] = 3, ["COORD1"] = 6, ["MASTER1"] = 7, ["MIN1"] = 8, ["SUPER1"] = 10, ["CF1"] = 11,
    };

    public static void Setup(TestHost host, int desktop = 1, int site = 1, int financial = 1)
    {
        host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
        {
            var id = FakeSql.Arg(args, "UserId") ?? "";
            return Users.TryGetValue(id, out var role)
                ? FakeSql.Sets([new { UserId = id.ToUpperInvariant(), UserName = id + " name", RoleId = role, Email = id.ToLowerInvariant() + "@zed.test", Password = "Right#Pass1" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        };
        host.Sql.Procs["SP_GET_SUB_ROLE"] = _ => FakeSql.Sets([new { DesktopVerification = desktop, SiteVerification = site, FinancialVerification = financial }]);
    }

    public static async Task<HttpClient> SignInAsync(TestHost host, string userId)
    {
        // One Admin: the Admin works here through the main portal's hand-over, which issues the same cookie as this test
        // sign-in; a password sign-in of the Admin is refused here (AdminSignIn test below).
        // The Dashboard Admin (role 10) likewise signs in on main and opens this portal from there (2026-11-08).
        if (Users.TryGetValue(userId, out var role) && role is 1 or 10)
            return await StaffTestSignIn.BrowserAsync(host.WithTestSignIn(), userId.ToUpperInvariant(), role);
        var client = await host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    public static bool Has(object? args, string name) => args?.GetType().GetProperty(name) is not null;
}

public sealed class ConsultancyStaffTests : IDisposable
{
    private readonly TestHost _host = new();
    private readonly Dictionary<string, Dictionary<string, object?>> _users = new(StringComparer.OrdinalIgnoreCase);

    public ConsultancyStaffTests()
    {
        ConsultancyLogin.Setup(_host);
        _users["ZEDCO0001"] = new()
        {
            ["UserId"] = "ZEDCO0001", ["UserName"] = "Acme Consultants", ["RoleId"] = 2, ["CreatedBy"] = "MASTER1", ["IsActive"] = true,
            ["Email"] = "co@acme.test", ["MobileNo"] = "9876543210", ["SpocName"] = "Spoc", ["Address"] = "Plot 1", ["Pincode"] = "110001",
            ["Password"] = "copw", ["SiteVerification"] = true, ["FinancialVerification"] = true, ["DesktopVerification"] = true, ["TuPreferredState"] = "28",
        };
        _users["ZEDCC0001"] = Person("ZEDCC0001", 3, "CO1");
        _users["ZEDCT0001"] = Person("ZEDCT0001", 33, "CO1");
        _users["ZEDCC0002"] = Person("ZEDCC0002", 3, "CO2");
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args =>
            _users.TryGetValue(FakeSql.Arg(args, "UserId") ?? "", out var u)
                ? FakeSql.Sets([u], [new { States = "DELHI" }], [new { States = "24" }], [new { States = "Quality" }])
                : FakeSql.Sets([], [], [], []);
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets([new { SectorCode = "24", SectorName = "Basic metals" }]);
        _host.Sql.Procs["SP_MASTER_GET_AREA_OF_KNOWLEDGE"] = _ => FakeSql.Sets([new { AreaOfknowledge = "Quality" }]);
        _host.Sql.Queries["SELECT DistrictCode, DistrictName FROM Districts"] = args =>
            FakeSql.Arg(args, "StateCode") == "28" ? [new { DistrictCode = "502", DistrictName = "Guntur" }, new { DistrictCode = "503", DistrictName = "Krishna" }] : [];
        _host.Sql.Queries["SELECT Districts FROM TuAgencyUserDistricts"] = _ => ["502"];
    }

    private static Dictionary<string, object?> Person(string id, int role, string createdBy) => new()
    {
        ["UserId"] = id, ["UserName"] = id + " name", ["RoleId"] = role, ["CreatedBy"] = createdBy, ["IsActive"] = true,
        ["Email"] = id.ToLowerInvariant() + "@zed.test", ["MobileNo"] = "9000000001", ["Address"] = "Street", ["Pincode"] = "560001",
        ["IdProofType"] = "PAN Card", ["IdProofNumber"] = "ABCDE1234F", ["Password"] = "pw", ["CertificateNo"] = "CO1234",
    };

    public void Dispose() => _host.Dispose();

    private (string Name, object? Args) Call(string proc) => _host.Sql.Calls.Last(c => c.Name == proc);

    // ---- hosting and sign-in -------------------------------------------------------------

    [Fact]
    public async Task Staff_sign_in_change_password_and_logout_are_served_here()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("MASTER1", me.GetProperty("userId").GetString());
        var r = await client.PostAsJsonAsync("/api/account/change-password", new { oldPassword = "", newPassword = "x", confirmPassword = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
    }

    [Fact]
    public async Task The_old_virtual_directory_works_as_path_base()
    {
        using var factory = _host.WithWebHostBuilder(b => b.UseSetting("Portal:PathBase", "/Consultancy"));
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Consultancy/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/consultancy/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Consultancy/api/nothing-here")).StatusCode);
    }

    // ---- Consultant Organisations ---------------------------------------------------------

    [Fact]
    public async Task Creating_a_consultant_organisation_uses_the_consultancy_parameters_and_wording()
    {
        _host.Sql.Procs["SP_INSERT_USER"] = _ => FakeSql.Sets([new Dictionary<string, object?> { [""] = "ZEDCO0099" }]);
        var client = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var r = await client.PostAsJsonAsync("/api/staff/users/agencies", new
        {
            userName = "New CO", spocName = "Spoc", emailId = "new@co.test", mobileNo = "9876501234", address = "Addr", pinCode = "110002",
            states = new[] { "DELHI" }, nicSectors = new[] { "24" }, desktopVerification = false, siteVerification = true, financialVerification = true,
            tuPreferredState = "28", tuPreferredDistricts = new[] { "502", "503" },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Call("SP_INSERT_USER").Args;
        Assert.False(ConsultancyLogin.Has(args, "AssessorType"));
        Assert.False(ConsultancyLogin.Has(args, "OrgPartnerId"));
        Assert.Equal("28", FakeSql.Arg(args, "TuPreferredState"));
        Assert.Equal("502,503", FakeSql.Arg(args, "TuPreferredDistricts"));
        var mail = Assert.Single(_host.Email.Sent);
        Assert.StartsWith("Consultant Organisation Login Details", mail.Subject);
        Assert.Contains("Consultant Organisation", mail.HtmlBody);
        Assert.DoesNotContain("Assessment Agency", mail.HtmlBody);
    }

    [Fact]
    public async Task Tu_districts_must_belong_to_the_state_and_partners_are_refused()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var bad = await client.PostAsJsonAsync("/api/staff/users/agencies", new
        {
            userName = "New CO", spocName = "Spoc", emailId = "new@co.test", mobileNo = "9876501234", address = "Addr", pinCode = "110002",
            states = new[] { "DELHI" }, nicSectors = new[] { "24" }, siteVerification = true, financialVerification = true,
            tuPreferredState = "28", tuPreferredDistricts = new[] { "999" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("Please select valid districts of the applicable state.", await bad.ProblemTitle());
        var partner = await client.PostAsJsonAsync("/api/staff/users/agencies", new
        {
            userName = "New CO", spocName = "Spoc", emailId = "new@co.test", mobileNo = "9876501234", address = "Addr", pinCode = "110002",
            states = new[] { "DELHI" }, nicSectors = new[] { "24" }, siteVerification = true, orgPartnerId = "OP1",
        });
        Assert.Equal(HttpStatusCode.BadRequest, partner.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");
    }

    [Fact]
    public async Task Updating_a_co_cannot_drop_both_handholding_and_tu_and_returns_its_districts()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var details = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/agencies/ZEDCO0001");
        Assert.Equal("28", details.GetProperty("tuPreferredState").GetString());
        Assert.Equal("502", details.GetProperty("tuPreferredDistricts")[0].GetString());
        Assert.DoesNotContain("copw", details.GetRawText());

        var r = await client.PutAsJsonAsync("/api/staff/users/agencies/ZEDCO0001", new
        {
            userName = "Acme", spocName = "Spoc", emailId = "co@acme.test", mobileNo = "9876543210", address = "Addr", pinCode = "110001",
            desktopVerification = true, siteVerification = false, financialVerification = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_UPDATE_USER");

        var ok = await client.PutAsJsonAsync("/api/staff/users/agencies/ZEDCO0001", new
        {
            userName = "Acme", spocName = "Spoc", emailId = "co@acme.test", mobileNo = "9876543210", address = "Addr", pinCode = "110001",
            desktopVerification = true, siteVerification = true, financialVerification = false, tuPreferredState = "28",
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var args = Call("SP_UPDATE_USER").Args;
        Assert.Equal("ZEDCO0001", FakeSql.Arg(args, "UserId"));
        Assert.Null(FakeSql.Arg(args, "TuPreferredState")); // no TU verification, no TU preference
        Assert.False(ConsultancyLogin.Has(args, "AssessorType"));
    }

    [Fact]
    public async Task Block_is_an_inline_update_of_that_role_with_a_blocked_mail_and_bronze_does_not_exist()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var r = await client.PostAsJsonAsync("/api/staff/users/agencies/ZEDCO0001/block", new { reason = "Inactive" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var update = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET IsActive", StringComparison.Ordinal));
        Assert.Contains("AND RoleId = @RoleId", update.Name);
        Assert.Equal("2", FakeSql.Arg(update.Args, "RoleId"));
        Assert.Equal("False", FakeSql.Arg(update.Args, "IsActive"));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_BLOCK_UNBLOCK_USER");
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Contains("Blocked", mail.HtmlBody);
        Assert.DoesNotContain("copw", mail.HtmlBody);

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/staff/users/agencies/ZEDCO0001/bronze-assessments", new { allow = true })).StatusCode);
    }

    // ---- Consultants -----------------------------------------------------------

    [Fact]
    public async Task The_co_sees_its_consultants_without_the_old_technical_experts()
    {
        // 2026-12-24 (the user: "Only team will constitute of lead consultant and co-consultant. No need of technical expert").
        _host.Sql.Procs["SP_GET_USERS_BY_ROLE"] = _ => FakeSql.Sets([
            new { UserId = "ZEDCC0001", UserName = "Lead", IsActive = true, IdStatus = "Active", RoleId = 3, UserType = "Consultant" },
            new { UserId = "ZEDCT0003", UserName = "Expert", IsActive = true, IdStatus = "Active", RoleId = 33, UserType = "Technical Expert" },
        ]);
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/mine");
        Assert.Equal([("ZEDCC0001", "Consultant")], list.EnumerateArray().Select(r => (r.GetProperty("UserId").GetString(), r.GetProperty("UserType").GetString())));
    }

    [Fact]
    public async Task A_co_creates_a_consultant_through_the_lookup_with_type_3()
    {
        // The training portal's check (Settings → Professional Verification); the default is off.
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new { SettingKey = "ProfessionalVerification.Mode", SettingValue = "TrainingPortal" }];
        _host.Sql.Procs["SP_GET_PROFESSIONAL_DETAILS_BY_CERT_NO_duplicatetest"] = args => FakeSql.Arg(args, "AssessorType") == "3"
            ? FakeSql.Sets([new { Email = "pro@zed.test", ContactNumber = "9111111111", Name = "Real Consultant", CertificateNo = "{}" }],
                [new { Status = 1, ErrorMessage = "ok" }])
            : FakeSql.Sets([], [new { Status = 0, ErrorMessage = "Unauthorised User." }]);
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_NAME"] = _ => FakeSql.Sets([new { UserId = "ZEDCC0099" }]);
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", new
        {
            assessorType = "Consultant", certificateNo = "CO1234", professionalEmail = "pro@zed.test", address = "Addr", pinCode = "560001",
            idProofType = "PAN Card", idProofNumber = "ABCDE1234F", states = new[] { "DELHI" },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ZEDCC0099", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetString());
        var args = Call("SP_INSERT_USER").Args;
        Assert.Equal("3", FakeSql.Arg(args, "RoleId"));
        Assert.Equal("Real Consultant", FakeSql.Arg(args, "UserName"));
        Assert.Equal("CO1", FakeSql.Arg(args, "CreatedBy"));
        Assert.False(ConsultancyLogin.Has(args, "AssessorType"));
        Assert.StartsWith("Consultant Login Details", Assert.Single(_host.Email.Sent).Subject);
    }

    [Fact]
    public async Task A_co_can_no_longer_add_a_technical_expert()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", new
        {
            assessorType = "TechnicalExpert", userName = "Tech Expert", emailId = "tech@zed.test", mobileNo = "9222222222", address = "Addr",
            pinCode = "560001", idProofType = "PAN Card", idProofNumber = "ABCDE1234F",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("no longer added", await r.Content.ReadAsStringAsync());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");
        Assert.Empty(_host.Email.Sent);
    }

    [Fact]
    public async Task With_verification_off_a_co_types_the_consultant_and_its_pan()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_NAME"] = _ => FakeSql.Sets([new { UserId = "ZEDCC0099" }]);
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var options = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/options");
        Assert.Equal("Off", options.GetProperty("verification").GetProperty("mode").GetString());
        var body = new Dictionary<string, object?>
        {
            ["assessorType"] = "Consultant", ["certificateNo"] = "CO1234", ["userName"] = "Typed Consultant", ["emailId"] = "typed@zed.test",
            ["mobileNo"] = "9222222222", ["address"] = "Addr", ["pinCode"] = "560001", ["idProofType"] = "PAN Card", ["idProofNumber"] = "ABCDE1234F",
            ["states"] = new[] { "DELHI" },
        };
        Assert.Equal("Please enter a valid PAN (e.g. ABCDE1234F).", await (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).ProblemTitle());

        _host.Sql.Queries["SELECT COUNT(*) FROM dbo.Users WHERE RoleId = 3 AND IsActive = 1"] = _ => [1];
        body["pan"] = "pqrst6789z";
        // 2026-11-21: with PAN Card as the ID proof, its number must be the PAN entered above (asked once).
        Assert.Equal("The PAN Card number must be the PAN entered above.", await (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).ProblemTitle());
        body["idProofNumber"] = "PQRST6789Z";
        Assert.Equal("This certificate number is already used by another active login.", await (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");

        _host.Sql.Queries["SELECT COUNT(*) FROM dbo.Users WHERE RoleId = 3 AND IsActive = 1"] = _ => [0];
        var r = await client.PostAsJsonAsync("/api/staff/users/assessors", body);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var args = Call("SP_INSERT_USER").Args;
        Assert.Equal(("3", "Typed Consultant", "CO1234"), (FakeSql.Arg(args, "RoleId"), FakeSql.Arg(args, "UserName"), FakeSql.Arg(args, "CertificateNo")));
        var pan = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE dbo.Users SET PanNo", StringComparison.Ordinal));
        Assert.Equal(("ZEDCC0099", "PQRST6789Z"), (FakeSql.Arg(pan.Args, "UserId"), FakeSql.Arg(pan.Args, "Pan")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_GET_PROFESSIONAL_DETAILS_BY_CERT_NO_duplicatetest");
    }

    /// <summary>2027-01-02 (rule 80): a consultant by the other portal's API (this portal's own setting), and an unknown one in both checks.</summary>
    [Fact]
    public async Task With_a_check_on_a_co_adds_only_the_consultant_the_register_answers()
    {
        void Use(string mode) => _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new { SettingKey = "ProfessionalVerification.Mode", SettingValue = mode }, new { SettingKey = "ProfessionalVerification.Api.Url", SettingValue = "https://pro.example.test/verify" }];
        _host.Sql.Procs["SP_GET_PROFESSIONAL_DETAILS_BY_CERT_NO_duplicatetest"] = _ => FakeSql.Sets([], [new { Status = 0, ErrorMessage = "Invalid details." }]);
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_NAME"] = _ => FakeSql.Sets([new { UserId = "ZEDCC0099" }]);
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var body = new Dictionary<string, object?>
        {
            ["assessorType"] = "Consultant", ["certificateNo"] = "CO1234", ["userName"] = "Typed", ["emailId"] = "typed@zed.test", ["mobileNo"] = "9222222222",
            ["professionalEmail"] = "pro@zed.test", ["pan"] = "PQRST6789Z", ["address"] = "Addr", ["pinCode"] = "560001", ["idProofType"] = "PAN Card",
            ["idProofNumber"] = "PQRST6789Z", ["states"] = new[] { "DELHI" },
        };
        Use("TrainingPortal");
        Assert.Equal("No certified professional was found in the training portal for this certificate number and e-mail.",
            await (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).ProblemTitle());
        Use("Api");
        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        Assert.Equal("No certified professional was found for this certificate number and PAN.",
            await (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_INSERT_USER");

        _host.ProfessionalApi.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { name = "Api Consultant", email = "api@zed.test", mobile = "9333333333" }) };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/users/assessors", body)).StatusCode);
        var args = Call("SP_INSERT_USER").Args;
        Assert.Equal(("Api Consultant", "api@zed.test", "9333333333"), (FakeSql.Arg(args, "UserName"), FakeSql.Arg(args, "Email"), FakeSql.Arg(args, "MobileNo")));
    }

    [Fact]
    public async Task The_admin_sets_this_portals_professional_verification()
    {
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var view = await admin.GetFromJsonAsync<JsonElement>("/api/staff/settings/professional-verification");
        Assert.Equal(("Off", "consultancy"), (view.GetProperty("mode").GetString(), view.GetProperty("portal").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/staff/settings/professional-verification", new { mode = "TrainingPortal" })).StatusCode);
        var merge = _host.Sql.Calls.Last(c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));
        Assert.Equal(("ProfessionalVerification.Mode", "TrainingPortal"), (FakeSql.Arg(merge.Args, "SettingKey"), FakeSql.Arg(merge.Args, "SettingValue")));
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        Assert.Equal(HttpStatusCode.Forbidden, (await co.GetAsync("/api/staff/settings/professional-verification")).StatusCode);
    }

    [Fact]
    public async Task A_co_manages_only_its_own_consultants_and_experts()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var expert = await client.GetFromJsonAsync<JsonElement>("/api/staff/users/assessors/ZEDCT0001");
        Assert.Equal("TechnicalExpert", expert.GetProperty("userType").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/users/assessors/ZEDCC0002")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/staff/users/assessors/ZEDCC0002/block", new { reason = "x" })).StatusCode);

        var r = await client.PostAsJsonAsync("/api/staff/users/assessors/ZEDCT0001/block", new { reason = "Left" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var update = _host.Sql.Calls.Last(c => c.Name.StartsWith("UPDATE Users SET IsActive", StringComparison.Ordinal));
        Assert.Equal("33", FakeSql.Arg(update.Args, "RoleId"));
    }

    // ---- masters, fees, dashboards, reports, NEFT ----------------------------------------

    [Fact]
    public async Task Categories_and_technologies_do_not_exist_here_but_sectors_do()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/masters/sectors")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/masters/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/masters/technologies")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("CATEGOR", StringComparison.Ordinal) || c.Name.Contains("TECHNOLOG", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_consultancy_questionnaire_is_served_here_from_its_own_tables_with_mains_levels()
    {
        // 2026-11-23 (migration 0113): ZED_CONSULTANT has its own questionnaire (a copy of main's, edited separately).
        _host.Sql.Procs["SP_MASTER_GET_SECTIONS"] = _ => FakeSql.Sets([new { Id = 7, SectionCode = "1", SectionName = "Leadership", SectionType = "Silver", IsDisabled = (bool?)null }]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/masters/parameters/Silver");
        Assert.Equal("Leadership", list[0].GetProperty("sectionName").GetString());
        Assert.False(list[0].TryGetProperty("inConsultancy", out _));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/staff/masters/parameters/Silver", new { sectionCode = "2", sectionName = "Safety", inSurveillance = true })).StatusCode);
        Assert.Contains(_host.Sql.Calls, c => c.Name == "SP_MASTER_INSERT_SECTION");
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("SurveMandatories", StringComparison.Ordinal) || c.Name.Contains("InConsultancy", StringComparison.Ordinal));
        var disabled = await client.PostAsync("/api/staff/masters/parameters/Silver/7/disable", null);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Contains("Handholding milestones", await disabled.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/masters/parameter-levels")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/questionnaire/Silver/1/requirements")).StatusCode);
        // The levels are main's (ZED_CONSULTANT.dbo.SectionTypes has no level columns).
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains("ZEDCS_V2_LIVE.dbo.SectionTypes", StringComparison.Ordinal));
        // Not the ESG checklist: Consultancy's apps have none.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/settings/esg-checklist")).StatusCode);
    }

    private static Dictionary<string, object?> FeeRow(int id, string cert, string milestone, decimal? coupon) => new()
    {
        ["Id"] = id, ["EnterpriseTypee"] = "Micro", ["Certification"] = cert, ["MileStone"] = milestone, ["SubsidyPercentage"] = 80m,
        ["AssessmentFee"] = 1000m, ["Coupon"] = coupon, ["IsActive"] = true,
    };

    /// <summary>2026-12-03: the Consultancy portal's own joining reward switch, saved in its own dbo.V4Settings.</summary>
    [Fact]
    public async Task The_joining_reward_switch_is_saved_in_this_portals_settings()
    {
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.True((await client.GetFromJsonAsync<JsonElement>("/api/staff/fees/joining-reward")).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/staff/fees/joining-reward", new { enabled = false })).StatusCode);
        var saved = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("MERGE dbo.V4Settings", StringComparison.Ordinal));
        Assert.Equal((Zed.Core.Payments.JoiningRewardSwitch.EnabledKey, "0"), (FakeSql.Arg(saved.Args, "SettingKey"), FakeSql.Arg(saved.Args, "SettingValue")));
    }

    [Fact]
    public async Task The_fee_master_sets_one_fee_per_milestone_and_keeps_the_coupon()
    {
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets(
            [FeeRow(1, "Silver", "MileStone1", null), FeeRow(2, "Silver", "MileStone2", null), FeeRow(3, "Gold", "MileStone1", 100m)]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var get = await client.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro");
        Assert.Equal("MileStone", get.GetProperty("groupBy").GetString());
        // One fee per level and milestone: Silver 1, Silver 2, Gold 1.
        Assert.Equal(3, get.GetProperty("levels").GetArrayLength());
        Assert.Equal("Gold", get.GetProperty("levels")[2].GetProperty("level").GetString());
        Assert.False(get.GetProperty("schedule").GetProperty("payAllAtMilestone1").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/staff/fees/Rejected")).StatusCode);

        var r = await client.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "MileStone1", assessmentFee = 2000m } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // One batch per row (the share and the amounts in one transaction).
        var updates = _host.Sql.Calls.Where(c => c.Name.Contains("SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "1", "3" }, updates.Select(u => FakeSql.Arg(u.Args, "Id") ?? "").ToArray());
        Assert.Equal(100m, decimal.Parse(FakeSql.Arg(updates[1].Args, "Coupon")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2000m, decimal.Parse(FakeSql.Arg(updates[0].Args, "AssessmentFee")!, System.Globalization.CultureInfo.InvariantCulture));

        var badCoupon = await client.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "MileStone1", assessmentFee = 50m } } });
        Assert.Equal(HttpStatusCode.BadRequest, badCoupon.StatusCode);
    }

    [Fact]
    public async Task The_subsidy_share_is_set_per_milestone_for_its_silver_and_gold_rows_or_for_every_milestone()
    {
        Dictionary<string, object?> Row(int id, string cert, string milestone, int category, decimal share)
        {
            var row = FeeRow(id, cert, milestone, null);
            row["SpecialCategory"] = category;
            row["SubsidyPercentage"] = share;
            return row;
        }
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets(
            [Row(1, "Silver", "MileStone1", 0, 80m), Row(2, "Silver", "MileStone1", 1, 85m), Row(3, "Gold", "MileStone1", 0, 80m), Row(4, "Silver", "MileStone2", 0, 80m)]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Dictionary<string, decimal> Shares() => _host.Sql.Calls.Where(c => c.Name.Contains("SET SubsidyPercentage", StringComparison.Ordinal))
            .ToDictionary(c => FakeSql.Arg(c.Args, "Id")!, c => decimal.Parse(FakeSql.Arg(c.Args, "SubsidyPercentage")!, System.Globalization.CultureInfo.InvariantCulture));

        // Milestone 1 only: both levels' general rows take the base, the SC / ST row keeps its 5% on top; milestone 2 is untouched.
        var one = await client.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "MileStone1", category = 0, baseShare = 90m, allLevels = false });
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Equal(new Dictionary<string, decimal> { ["1"] = 90m, ["2"] = 95m, ["3"] = 90m }, Shares());

        _host.Sql.Calls.Clear();
        var all = await client.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "MileStone1", category = 0, baseShare = 90m, allLevels = true });
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        Assert.Equal(90m, Shares()["4"]);

        var unknown = await client.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "Silver", category = 0, baseShare = 90m, allLevels = false });
        Assert.Equal("Please select a valid milestone.", await unknown.ProblemTitle());
    }

    [Fact]
    public async Task Fees_of_an_empty_milestone_are_added_for_silver_and_gold_in_every_category()
    {
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets([FeeRow(1, "Silver", "1", null)]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal("Micro Silver, Gold and ZED-X milestone 1 already has fees: change them on this page instead.",
            await (await client.PostAsJsonAsync("/api/staff/fees/Micro/add", new { certification = "1", assessmentFee = 1000m, generalShare = 80m })).ProblemTitle());
        Assert.Equal("Micro Silver milestone 1 already has fees: change them on this page instead.",
            await (await client.PostAsJsonAsync("/api/staff/fees/Micro/add", new { certification = "1", assessmentFee = 1000m, generalShare = 80m, levels = new[] { "silver" } })).ProblemTitle());

        var r = await client.PostAsJsonAsync("/api/staff/fees/Micro/add", new
        {
            certification = "2", assessmentFee = 100000m, reward = 0m, generalShare = 90m, additionalShares = new Dictionary<int, decimal> { [1] = 5m },
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var batch = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO AssessmentFee", StringComparison.Ordinal));
        // Nine categories x Silver, Gold and ZED-X x without and with the reward (migration 0041: the general row is 0 here too).
        Assert.Equal(54, System.Text.RegularExpressions.Regex.Matches(batch.Name, "INSERT INTO AssessmentFee").Count);
        Assert.Contains(", MileStone)", batch.Name);
        Assert.Equal("0", FakeSql.Arg(batch.Args, "SpecialCategory0"));
        Assert.Equal("Silver", FakeSql.Arg(batch.Args, "Certification0"));
        Assert.Equal("Gold", FakeSql.Arg(batch.Args, "Certification2"));
        Assert.Equal("ZEDX", FakeSql.Arg(batch.Args, "Certification4"));
        Assert.Equal("2", FakeSql.Arg(batch.Args, "MileStone0"));
        Assert.Equal("1", FakeSql.Arg(batch.Args, "SpecialCategory6"));
        Assert.Equal(95m, decimal.Parse(FakeSql.Arg(batch.Args, "SubsidyPercentage6")!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Silver_and_gold_have_their_own_fee_and_share_per_milestone()
    {
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets(
            [FeeRow(1, "Silver", "1", null), FeeRow(2, "Gold", "1", null), FeeRow(3, "Gold", "2", null)]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");

        var r = await client.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "1", assessmentFee = 3000m, level = "Gold" } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var updates = _host.Sql.Calls.Where(c => c.Name.Contains("SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "2" }, updates.Select(u => FakeSql.Arg(u.Args, "Id") ?? "").ToArray());

        _host.Sql.Calls.Clear();
        var share = await client.PutAsJsonAsync("/api/staff/fees/Micro/subsidy", new { certification = "1", category = 0, baseShare = 90m, allLevels = true, level = "Gold" });
        Assert.Equal(HttpStatusCode.OK, share.StatusCode);
        Assert.Equal(new[] { "2", "3" }, _host.Sql.Calls.Where(c => c.Name.Contains("SET SubsidyPercentage", StringComparison.Ordinal))
            .Select(c => FakeSql.Arg(c.Args, "Id") ?? "").OrderBy(x => x).ToArray());

        Assert.Equal("Please select Silver, Gold or ZED-X.", await (await client.PutAsJsonAsync("/api/staff/fees/Micro",
            new { levels = new[] { new { certification = "1", assessmentFee = 3000m, level = "Bronze" } } })).ProblemTitle());
        Assert.Equal("Silver has no fees for milestone 2: add them first.", await (await client.PutAsJsonAsync("/api/staff/fees/Micro",
            new { levels = new[] { new { certification = "2", assessmentFee = 3000m, level = "Silver" } } })).ProblemTitle());
    }

    private static Dictionary<string, object?> Priced(int id, string cert, string milestone, decimal fee, bool payAll = false, DateTime? from = null)
    {
        var row = FeeRow(id, cert, milestone, null);
        var (applicant, gst) = (fee * 0.2m, fee * 0.2m * 0.18m);
        row["SpecialCategory"] = 0;
        row["AssessmentFee"] = fee;
        row["Gst"] = fee * 0.18m;
        row["Total"] = fee * 1.18m;
        row["SubsidyPer"] = applicant;
        row["GstAfterSubsidy"] = gst;
        row["ApplicantContributionAfterSubsidy"] = applicant + gst;
        row["Tds15"] = applicant * 0.02m;
        row["Tds75"] = applicant * 0.1m;
        row["NetPaybleTds15"] = applicant + gst - applicant * 0.02m;
        row["NetPaybleTds75"] = applicant + gst - applicant * 0.1m;
        if (payAll)
        {
            row["PayAllAtMilestone1"] = true;
            row["PayAllFrom"] = from;
        }
        return row;
    }

    [Fact]
    public async Task The_payment_schedule_makes_the_rows_of_all_three_milestones_and_sets_the_date()
    {
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = args => FakeSql.Arg(args, "MsmeType") == "Micro"
            ? FakeSql.Sets([Priced(1, "Silver", "1", 10000m), Priced(2, "Silver", "2", 10000m), Priced(3, "Silver", "3", 20000m), Priced(4, "Gold", "1", 30000m)])
            : FakeSql.Sets([]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var today = DateOnly.FromDateTime(DateTime.Now);

        Assert.Equal("The date cannot be in the past.", await (await client.PutAsJsonAsync("/api/staff/fees/schedule",
            new { payAllAtMilestone1 = true, from = today.AddDays(-1).ToString("yyyy-MM-dd") })).ProblemTitle());
        Assert.Equal("Please enter the date from which units pay all three milestones at milestone 1.", await (await client.PutAsJsonAsync("/api/staff/fees/schedule",
            new { payAllAtMilestone1 = true })).ProblemTitle());

        var on = await client.PutAsJsonAsync("/api/staff/fees/schedule", new { payAllAtMilestone1 = true, from = today.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var message = (await on.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;
        Assert.Contains("units starting handholding pay all three milestones at milestone 1", message);
        // Gold has only milestone 1: its units keep paying milestone by milestone.
        Assert.Contains("Micro Gold: fees are not set for all three milestones", message);

        // Silver's three rows: milestone 1 the three added up (40000), 2 and 3 nothing to pay.
        var batch = Assert.Single(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO AssessmentFee", StringComparison.Ordinal));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(batch.Name, "PayAllAtMilestone1").Count);
        decimal D(string name) => decimal.Parse(FakeSql.Arg(batch.Args, name)!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("1", FakeSql.Arg(batch.Args, "MileStone0"));
        Assert.Equal(40000m, D("AssessmentFee0"));
        Assert.Equal(9440m, D("ApplicantContributionAfterSubsidy0"));
        Assert.Equal(0m, D("ApplicantContributionAfterSubsidy1"));
        Assert.Equal(80m, D("SubsidyPercentage2"));
        Assert.Null(FakeSql.Arg(batch.Args, "PayAllFrom1"));

        var dates = _host.Sql.Calls.Where(c => c.Name == AssessmentFeesController.ScheduleSql).ToList();
        Assert.Equal(new[] { "Micro", "Small", "Medium" }, dates.Select(c => FakeSql.Arg(c.Args, "EnterpriseTypee")).ToArray());
        Assert.All(dates, c => Assert.NotNull(FakeSql.Arg(c.Args, "From")));

        _host.Sql.Calls.Clear();
        var off = await client.PutAsJsonAsync("/api/staff/fees/schedule", new { payAllAtMilestone1 = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.All(_host.Sql.Calls.Where(c => c.Name == AssessmentFeesController.ScheduleSql), c => Assert.Null(FakeSql.Arg(c.Args, "From")));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("INSERT INTO AssessmentFee", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_milestone_fee_change_works_out_the_pay_all_rows_again()
    {
        var today = DateTime.Today;
        _host.Sql.Procs["SP_MASTER_GET_ASSESSMENT_FEE"] = _ => FakeSql.Sets(
        [
            Priced(1, "Silver", "1", 10000m), Priced(2, "Silver", "2", 10000m), Priced(3, "Silver", "3", 10000m),
            Priced(7, "Silver", "1", 30000m, payAll: true, from: today), Priced(8, "Silver", "2", 0m, payAll: true), Priced(9, "Silver", "3", 0m, payAll: true),
        ]);
        var client = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var get = await client.GetFromJsonAsync<JsonElement>("/api/staff/fees/Micro");
        Assert.True(get.GetProperty("schedule").GetProperty("payAllAtMilestone1").GetBoolean());
        // The pay-all rows are not milestone fees of their own.
        Assert.Equal(3, get.GetProperty("levels").GetArrayLength());

        var r = await client.PutAsJsonAsync("/api/staff/fees/Micro", new { levels = new[] { new { certification = "2", assessmentFee = 20000m, level = "Silver" } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var updates = _host.Sql.Calls.Where(c => c.Name.Contains("SP_MASTER_UPDATE_ASSESSMENT_FEE", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "2", "7" }, updates.Select(u => FakeSql.Arg(u.Args, "Id") ?? "").ToArray());
        var pay = updates[1].Args;
        Assert.Equal(40000m, decimal.Parse(FakeSql.Arg(pay, "AssessmentFee")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(9440m, decimal.Parse(FakeSql.Arg(pay, "ApplicantContributionAfterSubsidy")!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Pay_all_rows_add_up_the_three_milestones_and_leave_2_and_3_with_nothing_to_pay()
    {
        static FeeRow R(int id, string m, decimal fee, decimal pct) => new(id, "Micro", "Gold", 0, true, pct, fee, fee * 0.18m, fee * 1.18m, null, null, null, null,
            fee * 0.2m, fee * 0.2m * 0.18m, fee * 0.2m * 1.18m, fee * 0.004m, fee * 0.02m, fee * 0.2m * 1.18m - fee * 0.004m, fee * 0.2m * 1.18m - fee * 0.02m, m);
        var normal = new List<FeeRow> { R(1, "1", 10000m, 80m), R(2, "2", 20000m, 70m), R(3, "3", 30000m, 80m), R(4, "1", 999m, 80m) with { Coupon = 100m } };
        var from = new DateOnly(2027, 1, 1);
        var rows = PayAllRows.Missing(normal, [], from);
        Assert.Equal(new[] { "1", "2", "3" }, rows.Select(r => r.MileStone).ToArray());
        Assert.All(rows, r => Assert.True(r.PayAllAtMilestone1));
        Assert.Equal(60000m, rows[0].AssessmentFee);
        Assert.Equal(14160m, rows[0].ApplicantContributionAfterSubsidy);
        Assert.Equal(from, rows[0].PayAllFrom);
        Assert.Null(rows[1].PayAllFrom);
        Assert.Equal(0m, rows[1].ApplicantContributionAfterSubsidy);
        Assert.Equal(70m, rows[1].SubsidyPercentage);
        // Already there: nothing more to make; a level without all three milestones gets none.
        Assert.Empty(PayAllRows.Missing(normal, rows, from));
        Assert.Empty(PayAllRows.Missing(normal.Take(2).ToList(), [], from));
        Assert.Equal(new[] { "Gold" }, PayAllRows.IncompleteLevels(normal.Take(2).ToList()));
    }

    [Fact]
    public async Task Dashboard_cards_use_the_handholding_columns()
    {
        // 2026-11-21: the level cards come from the milestone rows (the procedure's payment-record counts said 0 for a live case).
        _host.Sql.Procs["SP_DASHBOARD_GET_DETAILS"] = _ => FakeSql.Sets([new { AssessmentAgencies = 4, SiteAssessors = 9, SilverM1PaymentDone = 0, SilverTotal = 0, BronzeTotal = 99 }]);
        _host.Sql.Queries["WITH HandholdingMilestones AS ("] = _ => [new { Level = "Silver", Total = 1, M1Paid = 1, M2Paid = 0, M3Paid = 0, M1Done = 0, M2Done = 0, M3Done = 0 }];
        // 2026-12-25: a Master Admin's own organisations' figures come from the dashboard's procedure; the Admin's are the whole portal's.
        var master = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        var m = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard");
        Assert.Equal(4, m.GetProperty("AssessmentAgencies").GetInt32());
        Assert.Equal(1, m.GetProperty("SilverTotal").GetInt32());
        Assert.Equal(1, m.GetProperty("SilverM1PaymentDone").GetInt32());
        // ZED-X (not in the legacy procedure) is 0, not empty.
        Assert.Equal(0, m.GetProperty("ZEDXTotal").GetInt32());
        Assert.Equal(0, m.GetProperty("SaZEDXCompleted").GetInt32());
        Assert.False(m.TryGetProperty("BronzeTotal", out _));
        var cards = _host.Sql.Calls.Last(c => c.Name.StartsWith("WITH HandholdingMilestones", StringComparison.Ordinal)).Args;
        Assert.Null(FakeSql.Arg(cards, "AgencyId"));
        Assert.Null(FakeSql.Arg(cards, "ConsultantId"));
        // A consultant organisation counts its own allotments.
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        await co.GetFromJsonAsync<JsonElement>("/api/staff/dashboard");
        Assert.Equal("CO1", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name.StartsWith("WITH HandholdingMilestones", StringComparison.Ordinal)).Args, "AgencyId"));
        var super = await ConsultancyLogin.SignInAsync(_host, "SUPER1");
        Assert.False((await super.GetFromJsonAsync<JsonElement>("/api/staff/dashboard")).TryGetProperty("AssessmentAgencies", out _));

        // The Admin gets MasterAdmin's dashboard: the procedure is asked as MasterAdmin (it has no Admin branch).
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(4, (await admin.GetFromJsonAsync<JsonElement>("/api/staff/dashboard")).GetProperty("AssessmentAgencies").GetInt32());
        Assert.Equal("7", FakeSql.Arg(Call("SP_DASHBOARD_GET_DETAILS").Args, "RoleId"));
    }

    [Fact]
    public async Task Dashboard_figures_are_the_handholding_ones_with_silver_and_gold_only()
    {
        _host.Sql.Procs["SP_V4_DASHBOARD_ANALYTICS"] = _ => FakeSql.Sets(
            [new { Registered = 30, Certified = 4, Bronze = 12, Silver = 9, Gold = 3 }], [], [], [], [], [], [], [], [],
            [new { SilverTotal = 9, SilverM1PaymentDone = 7, SaGoldCompleted = 1, FaTotal = 2, BronzeTotal = 99, AssessmentAgencies = 4 }], []);
        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var r = await co.GetFromJsonAsync<Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.AnalyticsResponse>(
            "/api/staff/dashboard/analytics?view=certified&certification=gold");
        Assert.Equal(4, r!.Totals.Certified);
        // The handholding cards (milestones, Technology Intervention): no Bronze, and the consultant tiles stay on the summary.
        Assert.Equal(Zed.Portal.Features.Staff.Dashboard.StaffDashboardController.ConsultancySummaryColumns, r.StatusCards.Keys);
        Assert.Equal("7", r.StatusCards["SilverM1PaymentDone"]!.ToString());
        var args = Call("SP_V4_DASHBOARD_ANALYTICS").Args;
        Assert.Equal(("Gold", "CO1", "2"), (FakeSql.Arg(args, "Certification"), FakeSql.Arg(args, "UserId"), FakeSql.Arg(args, "RoleId")));
        // Handholding has no Bronze.
        Assert.Equal(HttpStatusCode.BadRequest, (await co.GetAsync("/api/staff/dashboard/analytics?certification=Bronze")).StatusCode);
    }

    [Fact]
    public async Task Registered_msme_passes_NoOfRecords_and_has_the_consultancy_roles_without_resend()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME1", MileStoneNo = 2, Password = "x" }], [new { TotalCounts = 1 }]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var r = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?pageSize=20");
        Assert.Equal(2, r.GetProperty("rows")[0].GetProperty("MileStoneNo").GetInt32());
        Assert.DoesNotContain("Password", r.GetRawText());
        var args = Call("SP_DASHBOARD_REGISTERED_MSME").Args;
        Assert.Equal("20", FakeSql.Arg(args, "NoOfRecords"));
        Assert.False(ConsultancyLogin.Has(args, "PageSize"));

        var cf = await ConsultancyLogin.SignInAsync(_host, "CF1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cf.GetAsync("/api/staff/dashboard/registered-msme")).StatusCode);
        var super = await ConsultancyLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.NotFound, (await super.PostAsync("/api/staff/dashboard/registered-msme/ZEDMSME1/resend", null)).StatusCode);
    }

    /// <summary>2026-11-26 (zedv3, Ministry: "No records" under a listed unit): the procedure gives every row and no count.</summary>
    [Fact]
    public async Task Registered_msme_counts_and_pages_the_rows_when_the_procedure_gives_no_total()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets(
            Enumerable.Range(1, 12).Select(i => new { ZedId = $"ZEDMSME{i}", MileStoneNo = 1 }).ToArray());
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var first = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?pageNo=1&pageSize=10");
        Assert.Equal((12, 10), (first.GetProperty("totalCounts").GetInt32(), first.GetProperty("rows").GetArrayLength()));
        var second = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?pageNo=2&pageSize=10");
        Assert.Equal(("ZEDMSME11", 2), (second.GetProperty("rows")[0].GetProperty("ZedId").GetString(), second.GetProperty("rows").GetArrayLength()));
    }

    /// <summary>2026-12-09 (the user: "hope same filter also added for other modules"): Handholding's own stages; no Udyam duplicates.</summary>
    [Fact]
    public async Task Registered_msme_filters_by_handholding_stage()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([
            new { ZedId = "ZEDMSME1", MileStoneNo = 1, CertificationStatus = 9 },
            new { ZedId = "ZEDMSME2", MileStoneNo = 2, CertificationStatus = 16 },
            new { ZedId = "ZEDMSME3", MileStoneNo = 1, CertificationStatus = 9 },
        ]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var r = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?status=consultants");
        Assert.Equal(2, r.GetProperty("totalCounts").GetInt32());
        Assert.Equal(["ZEDMSME1", "ZEDMSME3"], r.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("ZedId").GetString()!).ToArray());
        Assert.True(ConsultancyLogin.Has(Call("SP_DASHBOARD_REGISTERED_MSME").Args, "NoOfRecords"));
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/registered-msme?status=certified")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/registered-msme?duplicates=udyam")).StatusCode);
        (await master.GetAsync("/api/staff/dashboard/registered-msme?duplicates=pan")).EnsureSuccessStatusCode();
    }

    /// <summary>2026-12-10 (the user: "milestone-wise filters"): Handholding's rows are milestones (MileStoneNo).</summary>
    [Fact]
    public async Task Registered_msme_filters_by_milestone()
    {
        _host.Sql.Procs["SP_DASHBOARD_REGISTERED_MSME"] = _ => FakeSql.Sets([
            new { ZedId = "ZEDMSME1", MileStoneNo = 1, CertificationStatus = 9 },
            new { ZedId = "ZEDMSME2", MileStoneNo = 2, CertificationStatus = 16 },
            new { ZedId = "ZEDMSME3", MileStoneNo = 1, CertificationStatus = 16 },
        ]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var one = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?milestone=1");
        Assert.Equal(["ZEDMSME1", "ZEDMSME3"], one.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("ZedId").GetString()!).ToArray());
        Assert.Equal(2, one.GetProperty("totalCounts").GetInt32());
        // With the status filter too.
        var done = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/registered-msme?milestone=1&status=completed");
        Assert.Equal("ZEDMSME3", Assert.Single(done.GetProperty("rows").EnumerateArray()).GetProperty("ZedId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/registered-msme?milestone=4")).StatusCode);
    }

    [Fact]
    public async Task Failed_transactions_filter_by_milestone()
    {
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => FakeSql.Sets([
            new { ZedId = "ZEDMSME1", TransactionId = "T1", Certification = "Silver", AllowManualUpdate = 1, IsCouponUsed = 0, MileStoneNumber = 1 },
            new { ZedId = "ZEDMSME2", TransactionId = "T2", Certification = "Gold", AllowManualUpdate = 1, IsCouponUsed = 0, MileStoneNumber = 3 },
        ]);
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        Assert.Equal(2, (await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/failed-transactions")).GetArrayLength());
        var three = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/failed-transactions?milestone=3");
        Assert.Equal("T2", Assert.Single(three.EnumerateArray()).GetProperty("TransactionId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await master.GetAsync("/api/staff/dashboard/failed-transactions?milestone=0")).StatusCode);
    }

    [Fact]
    public void Report_downloads_keep_the_rows_of_the_milestone_where_the_report_has_the_column()
    {
        IReadOnlyList<IDictionary<string, object?>> rows =
        [
            new Dictionary<string, object?> { ["ZedId"] = "ZEDMSME1", ["MileStoneNum"] = "MileStone 1" },
            new Dictionary<string, object?> { ["ZedId"] = "ZEDMSME2", ["MileStoneNum"] = "MileStone 2" },
        ];
        var filter = new Zed.Portal.Features.Staff.Reports.ReportFilter(null, null, null, null, null, null, null, "registration", Milestone: 2);
        Assert.True(filter.Any);
        var (kept, applied) = Zed.Portal.Features.Staff.Reports.ReportFilters.Apply(rows, filter);
        Assert.Equal("ZEDMSME2", Assert.Single(kept)["ZedId"]);
        Assert.Equal("MileStoneNum", Assert.Single(applied).Column);
        // A report without a milestone column keeps its rows and says the filter was not applied.
        var (all, notApplied) = Zed.Portal.Features.Staff.Reports.ReportFilters.Apply(
            [new Dictionary<string, object?> { ["ZedId"] = "ZEDMSME1" }], filter);
        Assert.Single(all);
        Assert.Null(Assert.Single(notApplied).Column);
    }

    /// <summary>2026-12-13 (code review): a recorded payment leaves the failed list (the update is checked by reading it again).</summary>
    private bool PaymentRecorded() => _host.Sql.Calls.Any(c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");

    [Fact]
    public async Task Master_admin_may_fix_a_failed_payment_and_nothing_is_posted_to_the_erp()
    {
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => PaymentRecorded() ? FakeSql.Sets(Array.Empty<object>()) : FakeSql.Sets([new
        {
            ZedId = "ZEDMSME1", TransactionId = "T1", Certification = "Silver", AllowManualUpdate = 1, IsCouponUsed = 0, MileStoneNumber = 2,
        }]);
        // The gateway callback's milestone check: T1 is for milestone 2, the one due, which has no payment yet.
        var milestone = new { OrderMilestone = (int?)2, DueMilestone = 2, Payments = 0 };
        _host.Sql.Queries[Zed.Portal.Features.Payments.Consultancy.ConsultancyGateway.MilestoneQuery] = args =>
            FakeSql.Arg(args, "TransactionId") == "T1" ? [milestone] : [];
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");
        var list = await master.GetFromJsonAsync<JsonElement>("/api/staff/dashboard/failed-transactions");
        Assert.Equal(2, list[0].GetProperty("MileStoneNumber").GetInt32());
        var update = new
        {
            zedId = "ZEDMSME1", transactionId = "T1", certification = "Silver", pgType = "Net Banking", trackingId = "123456789012",
            bankRefNumber = "B1", paymentReceivedDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), noGst = true, paymentRemarks = "Bank confirmed",
        };

        // Milestone 2 already paid by another order (or milestone 3 due): marking T1 paid would open the next milestone unpaid.
        milestone = new { OrderMilestone = (int?)2, DueMilestone = 2, Payments = 1 };
        var refused = await master.PostAsJsonAsync("/api/staff/dashboard/failed-transactions/update-payment", update);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.StartsWith("This transaction is not for the milestone due now", await refused.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");

        milestone = new { OrderMilestone = (int?)2, DueMilestone = 2, Payments = 0 };
        var r = await master.PostAsJsonAsync("/api/staff/dashboard/failed-transactions/update-payment", update);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var proc = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");
        // 2026-12-13 (Admin audit): the procedure records the payment only for RoleId 10; a Master Admin's update did nothing.
        Assert.Equal("10", FakeSql.Arg(proc.Args, "RoleId"));
        Assert.Contains(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.ConsultancyParameters.RemoveSql);
        await Task.Delay(200);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("SP_API_FINANCE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_milestone_1_payment_fixed_by_the_master_admin_is_allotted_to_the_organisation_the_unit_named()
    {
        // 2026-11-21 (the product owner's rule): the staff "update payment status" is a recorded payment like the gateway's.
        _host.Sql.Procs["SP_DASHBOARD_PAYMENT_FAILED_TRANSACTIONS"] = _ => PaymentRecorded() ? FakeSql.Sets(Array.Empty<object>()) : FakeSql.Sets([new
        {
            ZedId = "ZEDMSME1", TransactionId = "T1", Certification = "Silver", AllowManualUpdate = 1, IsCouponUsed = 0, MileStoneNumber = 1,
            TanNo = "DELA12345B",
        }]);
        _host.Sql.Queries[Zed.Portal.Features.Payments.Consultancy.ConsultancyGateway.MilestoneQuery] = _ => [new { OrderMilestone = (int?)1, DueMilestone = 1, Payments = 0 }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Consultancy.HandholdingAutoAllotment.MilestoneSql] = _ =>
            [new { NcCount = (int?)1, CertificationBodyUserId = (string?)null, CoAllotType = (string?)null }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Consultancy.HandholdingAutoAllotment.AnswerSql] = _ => [new { AssistedByCo = (bool?)true, AssistedCoId = "CO1" }];
        _host.Sql.Queries[Zed.Portal.Features.Payments.Consultancy.HandholdingCoChoice.ActiveSql] = _ => [new { UserId = "CO1", UserName = "Consult One" }];
        var master = await ConsultancyLogin.SignInAsync(_host, "MASTER1");

        var r = await master.PostAsJsonAsync("/api/staff/dashboard/failed-transactions/update-payment", new
        {
            zedId = "ZEDMSME1", transactionId = "T1", certification = "Silver", pgType = "Net Banking", trackingId = "123456789012",
            bankRefNumber = "B1", paymentReceivedDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), noGst = true, paymentRemarks = "Bank confirmed",
            tanNumber = "dela12345c",
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        // 2026-12-16 (migration 0187): the TAN of a transaction that has one is corrected here too.
        var update = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO");
        Assert.Equal("DELA12345C", FakeSql.Arg(update.Args, "TanNumber"));
        var allot = Assert.Single(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY");
        Assert.Equal("ZEDMSME1", FakeSql.Arg(allot.Args, "ZedId"));
        Assert.Equal("CO1", FakeSql.Arg(allot.Args, "CertificationBodyUserId"));
        var mark = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Payments.Consultancy.HandholdingAutoAllotment.MarkSql);
        Assert.Equal("Chosen", FakeSql.Arg(mark.Args, "Type"));
    }

    [Fact]
    public async Task Reports_are_the_consultancy_catalogue_and_depend_on_the_sub_role()
    {
        var super = await ConsultancyLogin.SignInAsync(_host, "SUPER1");
        var names = (await super.GetFromJsonAsync<JsonElement>("/api/staff/reports")).EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Contains("List Of Consultant Organisations", names);
        Assert.DoesNotContain("List Of KAWACH Registered Msme", names);
        Assert.Equal(16, names.Count);

        var co = await ConsultancyLogin.SignInAsync(_host, "CO1");
        var coNames = (await co.GetFromJsonAsync<JsonElement>("/api/staff/reports")).EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Equal(6, coNames.Count); // site verification: the milestone lists only
        Assert.Equal(HttpStatusCode.NotFound, (await co.GetAsync("/api/staff/reports/list-of-consultancy-payment-received/download")).StatusCode);

        // 2026-11-26 (the user: "yes add the consultancy reports for ministry"): the handholding lists, no milestone or technology list.
        var min = await ConsultancyLogin.SignInAsync(_host, "MIN1");
        var minList = (await min.GetFromJsonAsync<JsonElement>("/api/staff/reports")).EnumerateArray().ToList();
        var minNames = minList.Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Equal(["List Of Consultancy", "List Of Consultancy latest status only", "List of Consultancy Payment Received",
            "List Of Consultant Organisations", "List Of Consultants"], minNames);
        _host.Sql.Procs["SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME"] = _ => FakeSql.Sets([new { ZedId = "ZEDMSME1", UnitName = "Unit One" }]);
        var download = await min.GetAsync($"/api/staff/reports/{minList[0].GetProperty("id").GetString()}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("8", FakeSql.Arg(Call("SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME").Args, "RoleId"));
    }

    [Fact]
    public async Task Neft_rows_carry_the_technology_upgradation_columns()
    {
        var host = new TestHost();
        try
        {
            ConsultancyLogin.Setup(host);
            host.Sql.Procs["SP_GET_USER_DETAILS"] = _ => FakeSql.Sets([new { UserId = "COORD1", UserName = "Coord", RoleId = 6, StateCode = "28", Password = "Right#Pass1" }]);
            host.Sql.Procs["SP_NEFT_TRANSACTIONS_BY_STATUS"] = _ => FakeSql.Sets([new
            {
                TransactionId = 7, ZedId = "ZEDMSME1", StateId = "28", VerificationStatus = 4, TransactionStatus = 0, CertId = "C1",
                TechnologyName = "T01-Solar", TechUpgradeStatus = 5, AccountNo = "123",
            }]);
            var client = await ConsultancyLogin.SignInAsync(host, "COORD1");
            var r = await client.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new");
            var row = r.GetProperty("transactions")[0];
            Assert.Equal("T01-Solar", row.GetProperty("TechnologyName").GetString());
            Assert.Equal("C1", row.GetProperty("CertId").GetString());
        }
        finally { host.Dispose(); }
    }

    /// <summary>2027-01-02 (rule 90): a consultant's details follow the same setting, for the Consultant Organisation and the Master Admin.</summary>
    [Theory]
    [InlineData("CO1")]
    [InlineData("MASTER1")]
    public async Task A_consultants_details_are_edited_while_the_check_is_off_and_the_fetched_ones_stay_while_it_is_on(string user)
    {
        const string url = "/api/staff/users/assessors/ZEDCC0001";
        object Edit(string name, string certificate) => new
        {
            userName = name, emailId = "new@zed.test", certificateNo = certificate, pan = "FGHIJ5678K", mobileNo = "9888888888",
            address = "Street", pinCode = "560001", idProofType = "PAN Card", idProofNumber = "", states = new[] { "DELHI" }, nicSectors = new[] { "24" },
        };
        var client = await ConsultancyLogin.SignInAsync(_host, user);
        var r = await client.PutAsJsonAsync(url, Edit("New Name", "CO7777"));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var update = Call("SP_UPDATE_USER").Args;
        Assert.Equal(("ZEDCC0001", "New Name", "new@zed.test", "9888888888", "FGHIJ5678K"), (FakeSql.Arg(update, "UserId"), FakeSql.Arg(update, "UserName"),
            FakeSql.Arg(update, "Email"), FakeSql.Arg(update, "MobileNo"), FakeSql.Arg(update, "IdProofNumber")));
        Assert.Equal("CO7777", FakeSql.Arg(Call(Zed.Portal.Features.Staff.Users.StaffAssessorsController.SaveCertificateSql).Args, "CertificateNo"));

        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ =>
            [new { SettingKey = Zed.Portal.Features.Staff.Users.ProfessionalVerification.ModeKey, SettingValue = "TrainingPortal" }];
        _host.Sql.Queries[Zed.Portal.Features.Staff.Users.FetchedDetails.ReadSql] = _ => ["certificateNo,name,email,mobile"];
        Assert.Equal(["certificateNo", "name", "email", "mobile"], (await client.GetFromJsonAsync<JsonElement>(url)).GetProperty("locked").EnumerateArray().Select(x => x.GetString()));
        var updates = _host.Sql.Calls.Count(c => c.Name == "SP_UPDATE_USER");
        r = await client.PutAsJsonAsync(url, Edit("New Name", "CO1234"));
        Assert.Equal("The name comes from the training portal and cannot be changed or removed here.", await r.ProblemTitle());
        Assert.Equal(updates, _host.Sql.Calls.Count(c => c.Name == "SP_UPDATE_USER"));
    }

    // ---- staff MSME profile ---------------------------------------------------------------

    [Fact]
    public async Task A_co_consultant_of_the_allotment_sees_the_profile_and_others_do_not()
    {
        _host.Sql.Queries["SELECT ZedId, Certification, CertificationBodyUserId"] = _ => [new { ZedId = "ZEDMSME1", Certification = "Silver", CertificationBodyUserId = "CO1", SiteAssessorId = "LEAD1" }];
        _host.Sql.Queries["SELECT (SELECT COUNT(*) FROM AllotedCoAssessors"] = args => [FakeSql.Arg(args, "UserId") == "CONS1" ? 1 : 0];
        _host.Sql.Queries["SELECT ZedId, PUnitName"] = _ => [new { ZedId = "ZEDMSME1", PUnitName = "Unit One" }];
        _host.Sql.Queries["SELECT UdyogAadharNo"] = _ => [new { UdyogAadharNo = "UDYAM-1", PanNo = "ABCDE1234F" }];
        // 2026-12-03 (the owner): the contact person given at registration, read from the main database's unit table.
        _host.Sql.Queries[Zed.Portal.Features.Msme.RegistrationContactPerson.ReadSqlIn(Zed.Portal.Features.Msme.RegistrationContactPerson.MainMaster)] = _ =>
            [new Zed.Portal.Features.Msme.RegistrationContactPerson.Row("R Sharma", "Director", "9876543210", "r@acme.test")];
        var client = await ConsultancyLogin.SignInAsync(_host, "CONS1");
        var r = await client.GetFromJsonAsync<JsonElement>("/api/staff/msme-profile/ZEDMSME1");
        Assert.Equal("Unit One", r.GetProperty("unit").GetProperty("PUnitName").GetString());
        Assert.Equal("R Sharma", r.GetProperty("unit").GetProperty("ContactPersonName").GetString());
        Assert.Equal("9876543210", r.GetProperty("unit").GetProperty("ContactPersonMobile").GetString());
        // 2026-11-18 (the user): the PAN in full, never masked.
        Assert.Equal("ABCDE1234F", r.GetProperty("enterprise").GetProperty("PanNo").GetString());

        var other = await ConsultancyLogin.SignInAsync(_host, "CO2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/staff/msme-profile/ZEDMSME1")).StatusCode);
        var admin = await ConsultancyLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/staff/msme-profile/ZEDMSME1")).StatusCode);
    }
}
