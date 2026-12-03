using Zed.Portal.Features.Staff.MsmeProfile;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>The shared staff "View Profile" (api/staff/msme-profile) on the Main host.</summary>
public sealed class StaffMsmeProfileTests : IDisposable
{
    private readonly TestHost _host = new();

    public StaffMsmeProfileTests()
    {
        UsersMastersLogin.Setup(_host);
        _host.Sql.Queries["SELECT ZedId, Certification, CertificationBodyUserId"] = args => FakeSql.Arg(args, "ZedId") switch
        {
            "ZEDMSME000001" => [new { ZedId = "ZEDMSME000001", Certification = "Bronze", CertificationBodyUserId = "AGENCY1", DesktopAssessorId = "ASSESSOR1" },
                new { ZedId = "ZEDMSME000001", Certification = "Silver" }],
            // A unit whose Bronze was rejected: the copy keeps the assessor and agency, the unit's own row was reset.
            "ZEDMSME000003" => [new { ZedId = "ZEDMSME000003", Certification = "Bronze", CertificationBodyUserId = (string?)null, DesktopAssessorId = (string?)null },
                new { ZedId = "ZEDMSME000003_D_77", Certification = "Bronze", CertificationBodyUserId = (string?)"AGENCY2", DesktopAssessorId = (string?)"ASSESSOR1" }],
            _ => [],
        };
        _host.Sql.Queries["SELECT ZedId, PUnitName"] = args => [new { ZedId = FakeSql.Arg(args, "ZedId"), PUnitName = "Unit Three" }];
        _host.Sql.Queries["SELECT UdyogAadharNo"] = _ => [new { UdyogAadharNo = "UDYAM-UP-03", OwnerName = "Owner Three", PanNo = "abcde1234f" }];
        _host.Sql.Procs["SP_ASSESSMENT_VIEW_PROFILE"] = args => FakeSql.Sets(
            [new { ZedId = FakeSql.Arg(args, "ZedId"), PUnitName = "Unit One", PAddress = "Plot 1", MobileNo = "9999999999", PledgeEmailId = "x@y.z" }],
            [new { UdyogAadharNo = "UDYAM-UP-01", OwnerName = "Owner", PanNo = "ABCDE1234F", EmailId = "owner@unit.test" }]);
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Signed_out_users_get_401_and_roles_without_the_page_403()
    {
        var anon = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/staff/msme-profile/ZEDMSME000001")).StatusCode);
        var admin = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/staff/msme-profile/ZEDMSME000001")).StatusCode);
    }

    [Fact]
    public async Task Master_admin_sees_the_page_fields_only_with_the_full_pan()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = await client.GetFromJsonAsync<JsonElement>("/api/staff/msme-profile/ZEDMSME000001");
        Assert.Equal("Unit One", r.GetProperty("unit").GetProperty("PUnitName").GetString());
        Assert.False(r.GetProperty("unit").TryGetProperty("MobileNo", out _));
        Assert.False(r.GetProperty("unit").TryGetProperty("PledgeEmailId", out _));
        // 2026-11-18 (the user): the PAN in full, never masked.
        Assert.Equal("ABCDE1234F", r.GetProperty("enterprise").GetProperty("PanNo").GetString());
        Assert.Equal(2, r.GetProperty("certifications").GetArrayLength());
        var call = _host.Sql.Calls.Last(c => c.Name == "SP_ASSESSMENT_VIEW_PROFILE");
        Assert.Equal("MASTER1", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("7", FakeSql.Arg(call.Args, "RoleId"));
    }

    /// <summary>2026-12-03: the contact person given at registration (migration 0131), in full, read on its own query.</summary>
    [Fact]
    public async Task The_profile_shows_the_registration_contact_person()
    {
        _host.Sql.Queries[Zed.Portal.Features.Msme.RegistrationContactPerson.ReadSql] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001"
            ? [new Zed.Portal.Features.Msme.RegistrationContactPerson.Row("R Sharma", "Director", "9876543210", "contact@unit.test")]
            : [];
        var client = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var unit = (await client.GetFromJsonAsync<JsonElement>("/api/staff/msme-profile/ZEDMSME000001")).GetProperty("unit");
        Assert.Equal("R Sharma", unit.GetProperty("ContactPersonName").GetString());
        Assert.Equal("Director", unit.GetProperty("ContactPersonDesignation").GetString());
        Assert.Equal("9876543210", unit.GetProperty("ContactPersonMobile").GetString());
        Assert.Equal("contact@unit.test", unit.GetProperty("ContactPersonEmail").GetString());

        // A unit registered before it: the four fields are there, empty.
        var older = (await client.GetFromJsonAsync<JsonElement>("/api/staff/msme-profile/ZEDMSME000002")).GetProperty("unit");
        Assert.Equal(JsonValueKind.Null, older.GetProperty("ContactPersonName").ValueKind);
    }

    [Fact]
    public async Task Agencies_and_assessors_see_only_units_allotted_to_them()
    {
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync("/api/staff/msme-profile/ZEDMSME000001")).StatusCode);
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        Assert.Equal(HttpStatusCode.OK, (await assessor.GetAsync("/api/staff/msme-profile/ZEDMSME000001")).StatusCode);
        var other = await UsersMastersLogin.SignInAsync(_host, "AGENCY2");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/staff/msme-profile/ZEDMSME000001")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/msme-profile/ZEDMSME000002")).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_VIEW_PROFILE" && FakeSql.Arg(c.Args, "UserId") == "AGENCY2");
    }

    /// <summary>
    /// 2026-12-01 (zedv3, assessor: "View MSME profile option in assessor login is not working"): the assessor and agency of a
    /// rejected record (Rejected Certification list) open the unit's profile, read directly (the procedure checks only the
    /// unit's current row and would blank it); the copy's level is not offered as an assessment link.
    /// </summary>
    [Fact]
    public async Task The_assessor_and_agency_of_a_rejected_record_still_see_the_profile()
    {
        var assessor = await UsersMastersLogin.SignInAsync(_host, "ASSESSOR1");
        var r = await assessor.GetFromJsonAsync<JsonElement>("/api/staff/msme-profile/ZEDMSME000003");
        Assert.Equal("Unit Three", r.GetProperty("unit").GetProperty("PUnitName").GetString());
        Assert.Equal("ABCDE1234F", r.GetProperty("enterprise").GetProperty("PanNo").GetString());
        Assert.Equal(["Bronze"], r.GetProperty("certifications").EnumerateArray().Select(c => c.GetString()));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_ASSESSMENT_VIEW_PROFILE" && FakeSql.Arg(c.Args, "ZedId") == "ZEDMSME000003");
        var call = _host.Sql.Calls.Last(c => c.Name.StartsWith("SELECT ZedId, Certification", StringComparison.Ordinal));
        Assert.Equal("ZEDMSME000003[_]%", FakeSql.Arg(call.Args, "Copies"));

        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY2");
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync("/api/staff/msme-profile/ZEDMSME000003_D_77")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync("/api/staff/msme-profile/ZEDMSME000003/same-pan")).StatusCode);
        var other = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/staff/msme-profile/ZEDMSME000003")).StatusCode);
    }

    [Fact]
    public async Task A_rejected_copy_id_opens_the_units_profile_and_bad_ids_are_refused()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/staff/msme-profile/ZEDMSME000001_D_45")).StatusCode);
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == "SP_ASSESSMENT_VIEW_PROFILE").Args, "ZedId"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/msme-profile/ZED%27--")).StatusCode);
    }

    private static readonly object Edit = new
    {
        ownerName = " New Owner ", enterpriseName = "New Enterprise", emailId = "new@unit.test", pUnitName = "Unit One",
        twoDigitActivity = "24-Manufacture of basic metals", fourDigitActivity = "2431", fiveDigitActivity = "",
    };

    private void SetupEdit()
    {
        _host.Sql.Queries["SELECT b.OwnerName"] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001"
            ? [new { OwnerName = "Owner", EnterpriseName = "Old Enterprise", EmailId = "owner@unit.test", PUnitName = "Unit One", TwoDigitActivity = "10-Food", FourDigitActivity = "1010", FiveDigitActivity = "10101" }]
            : [];
        _host.Sql.Procs["SP_MASTER_GET_SECTORS"] = _ => FakeSql.Sets(
            [new { Id = 1, SectorCode = "10", SectorName = "Food" }, new { Id = 2, SectorCode = "24", SectorName = "Manufacture of basic metals" }]);
    }

    /// <summary>2026-11-17 (the user, approved): the other units of the same PAN, for tracing repeat registrations.</summary>
    [Fact]
    public async Task The_other_units_of_the_same_pan_are_listed_with_complete_addresses_and_zed_ids_only_for_the_master_admin()
    {
        _host.Sql.Queries[StaffMsmeProfileController.PanSql] = args => FakeSql.Arg(args, "ZedId") == "ZEDMSME000001" ? [new { PanNo = "ABCDE1234F" }] : [];
        _host.Sql.Queries[StaffMsmeProfileController.SamePanSql] = _ =>
        [
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000001", "Acme Unit 2", "Plot 4", null, "Industrial Area", "Panki", "Kanpur", "Kanpur Nagar", "UTTAR PRADESH", "208001", "Plot 4 Panki", "UDYAM-UP-29-0003915"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000002", "Acme Unit 1", "Plot-4", "", "Industrial Area", "Panki", "Kanpur", "Kanpur Nagar", "UTTAR PRADESH", "208001", " Plot 4  Panki ", "udyam-up-29-0003915"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000003", "Acme Services", null, null, null, null, null, "Lucknow", "UTTAR PRADESH", "226001", "12 MG Road, Lucknow", "UDYAM-UP-29-0003915"),
        ];
        _host.Sql.Queries[SamePanUnits.StatusSql] = _ =>
        [
            new { ZedId = "ZEDMSME000001", Certification = "Silver", CertificationStatus = 2, Id = 10L },
            new { ZedId = "ZEDMSME000002", Certification = "Bronze", CertificationStatus = 16, Id = 5L },
            new { ZedId = "ZEDMSME000002", Certification = "Silver", CertificationStatus = 8, Id = 9L },
        ];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var r = (await master.GetFromJsonAsync<StaffMsmeProfileController.SamePanResponse>("/api/staff/msme-profile/ZEDMSME000001/same-pan"))!;
        Assert.Equal("ABCDE1234F", r.Pan);
        Assert.Equal("Acme Unit 2", r.This!.UnitName);
        Assert.Equal(2, r.Others.Count);
        // 2026-11-18 (the user): the complete address (flat, road, village / town, city, district, state, PIN).
        Assert.Equal(("Acme Unit 1", "Plot-4, Industrial Area, Panki, Kanpur, Kanpur Nagar, UTTAR PRADESH 208001"), (r.Others[0].UnitName, r.Others[0].Address));
        Assert.Equal("12 MG Road, Lucknow, UTTAR PRADESH 226001", r.Others[1].Address);
        // 2026-11-22 (the product owner): the Master Admin also sees the ZED ID, the current status (the latest row) and the duplicate
        // (the same Udyam registration and plant address, any case and spacing).
        Assert.Equal(("ZEDMSME000001", "Silver · Desktop assessment scheduled, not started", false), (r.This.ZedId, r.This.Status, r.This.Duplicate));
        Assert.Equal(("ZEDMSME000002", "Silver · Site assessment scheduled, not started", true), (r.Others[0].ZedId, r.Others[0].Status, r.Others[0].Duplicate));
        Assert.Equal(("ZEDMSME000003", "Registered", false), (r.Others[1].ZedId, r.Others[1].Status, r.Others[1].Duplicate));

        // An agency sees it for its own units only, without the ZED IDs, statuses or duplicates.
        var agency = await UsersMastersLogin.SignInAsync(_host, "AGENCY1");
        var raw = await agency.GetStringAsync("/api/staff/msme-profile/ZEDMSME000001/same-pan");
        Assert.DoesNotContain("ZEDMSME", raw);
        Assert.DoesNotContain("Registered", raw);
        Assert.DoesNotContain("\"duplicate\":true", raw);
        Assert.Equal(HttpStatusCode.NotFound, (await (await UsersMastersLogin.SignInAsync(_host, "AGENCY2")).GetAsync("/api/staff/msme-profile/ZEDMSME000001/same-pan")).StatusCode);
    }

    /// <summary>2026-11-26 (zedv3, Monitoring: the "Same PAN" count opened nothing, the call answered 500).</summary>
    [Fact]
    public async Task A_unit_with_two_basic_information_rows_is_listed_once_and_the_list_still_loads()
    {
        _host.Sql.Queries[StaffMsmeProfileController.PanSql] = _ => [new { PanNo = "ABCDE1234F" }];
        _host.Sql.Queries[StaffMsmeProfileController.SamePanSql] = _ =>
        [
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000001", "Acme", null, null, null, null, null, "Kanpur Nagar", "UTTAR PRADESH", "208001", "Plot 4", "U-1"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000001", "Acme", null, null, null, null, null, "Kanpur Nagar", "UTTAR PRADESH", "208001", "Plot 4", "U-1"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000002", "Acme Two", null, null, null, null, null, "Lucknow", "UTTAR PRADESH", "226001", "12 MG Road", "U-2"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000002 ", "Acme Two", null, null, null, null, null, "Lucknow", "UTTAR PRADESH", "226001", "12 MG Road", "U-2"),
        ];
        _host.Sql.Queries[SamePanUnits.StatusSql] = _ => [new { ZedId = "ZEDMSME000002", Certification = "Bronze", CertificationStatus = 2, Id = 3L }];
        var master = await UsersMastersLogin.SignInAsync(_host, "MASTER1");
        var response = await master.GetAsync("/api/staff/msme-profile/ZEDMSME000001/same-pan");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var r = (await response.Content.ReadFromJsonAsync<StaffMsmeProfileController.SamePanResponse>())!;
        Assert.Equal("Acme", r.This!.UnitName);
        Assert.Equal("ZEDMSME000002", Assert.Single(r.Others).ZedId);
    }

    [Fact]
    public void Same_pan_counts_and_duplicates_follow_the_old_portal_rule()
    {
        Assert.True(SamePanUnits.IsDuplicate("UDYAM-1", "Plot 4  Panki", "udyam-1", " Plot 4 Panki"));
        Assert.False(SamePanUnits.IsDuplicate("UDYAM-1", "Plot 4", "UDYAM-2", "Plot 4"));
        Assert.False(SamePanUnits.IsDuplicate("UDYAM-1", "Plot 4", "UDYAM-1", "Plot 5"));
        Assert.False(SamePanUnits.IsDuplicate(null, "Plot 4", null, "Plot 4"));
    }

    [Fact]
    public async Task Only_the_super_admin_can_edit_the_profile()
    {
        SetupEdit();
        foreach (var user in new[] { "MASTER1", "AGENCY1", "ASSESSOR1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, user);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/staff/msme-profile/ZEDMSME000001", Edit)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/msme-profile/sectors")).StatusCode);
        }
        var anon = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PutAsJsonAsync("/api/staff/msme-profile/ZEDMSME000001", Edit)).StatusCode);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_UPDATE_PROFILE");

        var super = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        var sectors = await super.GetFromJsonAsync<string[]>("/api/staff/msme-profile/sectors");
        Assert.Equal(["10-Food", "24-Manufacture of basic metals"], sectors);
        (await super.PutAsJsonAsync("/api/staff/msme-profile/ZEDMSME000001", Edit)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task The_edit_passes_the_legacy_parameters_to_the_procedure()
    {
        SetupEdit();
        var super = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        (await super.PutAsJsonAsync("/api/staff/msme-profile/ZEDMSME000001", Edit)).EnsureSuccessStatusCode();
        var call = _host.Sql.Calls.Single(c => c.Name == "SP_MSME_UPDATE_PROFILE");
        Assert.Equal("SUPER1", FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal("10", FakeSql.Arg(call.Args, "RoleId"));
        Assert.Equal("ZEDMSME000001", FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("New Owner", FakeSql.Arg(call.Args, "OwnerName"));
        Assert.Equal("New Enterprise", FakeSql.Arg(call.Args, "EnterpriseName"));
        Assert.Equal("new@unit.test", FakeSql.Arg(call.Args, "EmailId"));
        Assert.Equal("Unit One", FakeSql.Arg(call.Args, "PUnitName"));
        Assert.Equal("24-Manufacture of basic metals", FakeSql.Arg(call.Args, "TwoDigitActivity"));
        Assert.Equal("2431", FakeSql.Arg(call.Args, "FourDigitActivity"));
        Assert.Null(FakeSql.Arg(call.Args, "FiveDigitActivity"));
    }

    [Fact]
    public async Task Bad_edits_are_refused_before_the_procedure()
    {
        SetupEdit();
        var super = await UsersMastersLogin.SignInAsync(_host, "SUPER1");
        async Task<HttpStatusCode> Put(string zedId, object body) => (await super.PutAsJsonAsync("/api/staff/msme-profile/" + zedId, body)).StatusCode;
        object With(string field, string? value)
        {
            var d = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(System.Text.Json.JsonSerializer.Serialize(Edit))!;
            d[field] = value;
            return d;
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("emailId", "not-an-email")));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("ownerName", " ")));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("ownerName", new string('a', 201))));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("enterpriseName", new string('a', 251))));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("pUnitName", null)));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("fourDigitActivity", new string('1', 251))));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001", With("twoDigitActivity", "99-Not a sector")));
        Assert.Equal(HttpStatusCode.BadRequest, await Put("ZEDMSME000001_D_45", Edit));
        Assert.Equal(HttpStatusCode.NotFound, await Put("ZEDMSME000002", Edit));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == "SP_MSME_UPDATE_PROFILE");

        // The unit's present NIC 2 digit value is accepted even when it is not in the master.
        _host.Sql.Queries["SELECT b.OwnerName"] = _ => [new { OwnerName = "Owner", TwoDigitActivity = "99-Old sector" }];
        Assert.Equal(HttpStatusCode.OK, await Put("ZEDMSME000001", With("twoDigitActivity", "99-Old sector")));
    }
}
