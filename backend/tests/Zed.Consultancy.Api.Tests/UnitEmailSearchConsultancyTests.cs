using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Search;

namespace Zed.Consultancy.Api.Tests;

/// <summary>2026-12-10: "Search by: E-mail ID" on Consultancy Completed — the Master Admin has it; the CO and the consultant never.</summary>
public sealed class UnitEmailSearchConsultancyTests : IDisposable
{
    private readonly AssessmentStaff _s = new();

    public UnitEmailSearchConsultancyTests()
    {
        _s.Sql.Queries[UnitEmailSearch.Sql] = _ => [new { ZedId = "ZEDMSME000001" }];
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { RowNumber = 1, ZedId = "ZEDMSME000001", Certification = "Silver", NcCount = 1, CertificationStatus = 100, PUnitName = "Acme" },
            new { RowNumber = 2, ZedId = "ZEDMSME000002", Certification = "Silver", NcCount = 1, CertificationStatus = 100, PUnitName = "Other" },
        ]);
    }

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task The_master_admin_finds_a_milestone_by_the_units_email()
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?searchBy=Email&search=owner@acme");
        Assert.Equal(1, json.GetProperty("totalCount").GetInt32());
        Assert.Equal("ZEDMSME000001", json.GetProperty("rows")[0].GetProperty("ZedId").GetString());
        Assert.Equal(["ZEDMSME000001"], await client.GetFromJsonAsync<string[]>("/api/staff/unit-email-search?q=owner@acme"));
    }

    [Theory]
    [InlineData("CO1", 2, "SiteVerification")]
    [InlineData("CONS1", 3, "SiteVerification")]
    public async Task The_co_and_the_consultant_are_refused(string userId, int roleId, string subRole)
    {
        var client = await _s.SignInAsync(userId, roleId, subRole);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?searchBy=Email&search=owner@acme")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/unit-email-search?q=owner@acme")).StatusCode);
    }
}
