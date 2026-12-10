using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.MsmeProfile;

namespace Zed.Consultancy.Api.Tests;

/// <summary>
/// 2026-12-10 (the user: "In the consultancy login, duplicate cases like in assessment is not being shown ... Please keep. Provision
/// for the same"): the units of the same PAN on Handholding, counted and listed in the main database's registrations as the main
/// portal counts them: the Consultant Organisation's Allot Consultancy, the Master Admin's Allot Consultancy and the side panel.
/// </summary>
public sealed class SamePanConsultancyTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private readonly TestHost _host = new();
    private readonly WebApplicationFactory<Program> _app;

    public SamePanConsultancyTests()
    {
        _app = _host.WithTestSignIn();
        _host.Sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args => FakeSql.Arg(args, "RoleId") switch
        {
            "7" => FakeSql.Sets([new { ZedId = Zed, Certification = "Silver", NcCount = 1, PUnitName = "Acme Unit", CertificationStatus = 6 },
                                 new { ZedId = "ZEDMSME000009", Certification = "Gold", NcCount = 2, PUnitName = "Other Unit", CertificationStatus = 6 }]),
            _ when FakeSql.Arg(args, "UserId") == "CO1" => FakeSql.Sets(
                [new { ZedId = Zed, Certification = "Silver", NcCount = 1, PUnitName = "Acme Unit", UnitAddress = "Plot 4" }],
                [new { UserId = "CC1", UserName = "Lead One" }], []),
            _ => FakeSql.Sets([], [], []),
        };
        // Main's count, read in the main database's registrations.
        _host.Sql.Queries[SamePanUnits.In(SamePanUnits.CountsSql, SamePanUnits.MainMaster)] = _ => [new { ZedId = Zed, Others = 2 }];
        _host.Sql.Queries["SELECT ZedId, Certification, CertificationBodyUserId"] = args => FakeSql.Arg(args, "ZedId") == Zed
            ? [new { ZedId = Zed, Certification = "Silver", CertificationBodyUserId = "CO1" }]
            : [];
        _host.Sql.Queries[SamePanUnits.In(StaffMsmeProfileController.PanSql, SamePanUnits.MainMaster)] = args =>
            FakeSql.Arg(args, "ZedId") == Zed ? [new { PanNo = "abcde1234f " }] : [];
        _host.Sql.Queries[SamePanUnits.In(StaffMsmeProfileController.SamePanSql, SamePanUnits.MainMaster)] = _ =>
        [
            new StaffMsmeProfileController.SamePanRow(Zed, "Acme Unit", null, null, null, null, null, "Kanpur Nagar", "UTTAR PRADESH", "208001", "Plot 4", "UDYAM-1"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000002", "Acme Two", null, null, null, null, null, "Kanpur Nagar", "UTTAR PRADESH", "208001", "Plot 4", "udyam-1"),
            new StaffMsmeProfileController.SamePanRow("ZEDMSME000003", "Acme Three", null, null, null, null, null, "Lucknow", "UTTAR PRADESH", "226001", "12 MG Road", "UDYAM-3"),
        ];
        // Handholding's own cases (this database): the unit and ZEDMSME000002; ZEDMSME000003 has none.
        _host.Sql.Queries[SamePanUnits.StatusSql] = _ =>
        [
            new { ZedId = Zed, Certification = "Silver", CertificationStatus = 6, Id = 4 },
            new { ZedId = "ZEDMSME000002", Certification = "Gold", CertificationStatus = 9, Id = 7 },
        ];
        // Their certifications on the main portal.
        _host.Sql.Queries[SamePanUnits.In(SamePanUnits.StatusSql, SamePanUnits.MainMaster)] = _ =>
        [
            new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 100, Id = 11 },
            new { ZedId = "ZEDMSME000003", Certification = "Silver", CertificationStatus = 100, Id = 12 },
        ];
    }

    public void Dispose()
    {
        _app.Dispose();
        _host.Dispose();
    }

    [Fact]
    public void The_handholding_reads_name_the_main_databases_tables()
    {
        var sql = SamePanUnits.In(StaffMsmeProfileController.SamePanSql, SamePanUnits.MainMaster);
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.MsmeBasicInformation b INNER JOIN ZEDCS_V2_LIVE.dbo.Msme m", sql);
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.MsmeBasicInformation x", sql);
        Assert.DoesNotContain(" dbo.", sql.Replace("ZEDCS_V2_LIVE.dbo.", "", StringComparison.Ordinal));
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.MsmeBasicInformation o", SamePanUnits.In(SamePanUnits.CountsSql, SamePanUnits.MainMaster));
        Assert.Contains("FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications C", SamePanUnits.In(SamePanUnits.StatusSql, SamePanUnits.MainMaster));
        Assert.Equal(SamePanUnits.CountsSql, SamePanUnits.In(SamePanUnits.CountsSql, "dbo"));
    }

    [Fact]
    public async Task The_COs_allot_list_counts_the_other_units_of_the_PAN_in_the_main_registrations()
    {
        var co = await StaffTestSignIn.BrowserAsync(_app, "CO1", 2, "SiteVerification");
        var unit = (await co.GetFromJsonAsync<JsonElement>("/api/staff/site-assessment/consultancy/allotments")).GetProperty("units")[0];
        Assert.Equal(2, unit.GetProperty("SamePanCount").GetInt32());
        Assert.Contains(_host.Sql.Calls, c => c.Name.Contains("ZEDCS_V2_LIVE.dbo.MsmeBasicInformation o", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_master_admins_allot_list_counts_them_too_and_a_unit_alone_on_its_PAN_has_none()
    {
        var admin = await StaffTestSignIn.BrowserAsync(_app, "MADMIN", 7);
        var rows = (await admin.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot")).GetProperty("rows");
        Assert.Equal(2, rows[0].GetProperty("SamePanCount").GetInt32());
        Assert.Equal(0, rows[1].GetProperty("SamePanCount").GetInt32());
    }

    [Fact]
    public async Task The_master_admin_sees_each_units_zed_id_handholding_status_and_certification()
    {
        var admin = await StaffTestSignIn.BrowserAsync(_app, "MADMIN", 7);
        var r = (await admin.GetFromJsonAsync<StaffMsmeProfileController.SamePanResponse>($"/api/staff/msme-profile/{Zed}/same-pan"))!;
        Assert.Equal("ABCDE1234F", r.Pan);
        Assert.Equal(Zed, r.This!.ZedId);
        Assert.True(r.This.Handholding);
        Assert.Equal("Silver · " + SamePanUnits.HandholdingPaidName, r.This.Status);
        Assert.StartsWith("Bronze", r.This.Certification);
        Assert.Equal(["ZEDMSME000002", "ZEDMSME000003"], r.Others.Select(u => u.ZedId));
        var two = r.Others[0];
        Assert.True(two.Handholding);
        Assert.StartsWith("Gold", two.Status);
        Assert.Null(two.Certification);
        Assert.True(two.Duplicate);
        var three = r.Others[1];
        Assert.False(three.Handholding);
        Assert.Null(three.Status);
        Assert.StartsWith("Silver", three.Certification);
        Assert.False(three.Duplicate);
        Assert.Equal("12 MG Road, Lucknow, UTTAR PRADESH 226001", three.Address);
    }

    [Fact]
    public async Task The_allotted_CO_sees_the_unit_names_and_addresses_only_and_another_CO_nothing()
    {
        var co = await StaffTestSignIn.BrowserAsync(_app, "CO1", 2, "SiteVerification");
        var r = (await co.GetFromJsonAsync<StaffMsmeProfileController.SamePanResponse>($"/api/staff/msme-profile/{Zed}/same-pan"))!;
        Assert.Equal(2, r.Others.Count);
        Assert.All(r.Others.Append(r.This!), u => Assert.True(u.ZedId is null && u.Status is null && u.Certification is null && u.Handholding is null));
        Assert.Equal("Acme Two", r.Others[0].UnitName);

        var other = await StaffTestSignIn.BrowserAsync(_app, "CO2", 2, "SiteVerification");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/staff/msme-profile/{Zed}/same-pan")).StatusCode);
    }
}
