using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-01 (the user, Assessor → Assessment completed: "introduce option of DA completed, SA completed, both"): the assessor's
/// Completed list on main is its records with a completed part (AssessmentResultsController.Assessor.cs), not the certified-only procedure.
/// </summary>
public sealed class AssessorCompletedTests : IDisposable
{
    private readonly TestHost _host = new();

    public AssessorCompletedTests() => DaTestUsers.Install(_host.Sql);

    public void Dispose() => _host.Dispose();

    private static object AssessorRecord(string zedId, string level, int status, string? desk = null, string? site = null, string? co = null,
        DateTime? daAt = null, DateTime? saAt = null, DateTime? ownSaAt = null, DateTime? statusDate = null, string? saNo = null, string? daNo = null) => new
    {
        ZedId = zedId, RejectedZedId = zedId, Certification = level, CertificationPhase = (string?)"PENDING", PUnitName = "Unit " + zedId,
        UnitAddress = (string?)null, PDistrictName = (string?)"Pune", PStateName = (string?)"Maharashtra", ModeOfAssessment = (string?)"Onsite Assessment",
        AgencyName = (string?)"Agency", CertificationBodyUserId = (string?)"AGENCY1", DesktopAssessorName = (string?)null, DesktopAssessorId = desk,
        SiteAssessorName = (string?)null, SiteAssessorId = site, CoAssessorName = (string?)null, CoAssessorId = co,
        DesktopAcceptOrRejectDate = (DateTime?)new DateTime(2026, 11, 2), AssessmentDate = (DateTime?)null, CertificationStatus = (int?)status,
        CertificationStatusDate = statusDate, FirstSurveDueDate = (DateTime?)null, SameUdyamAddress = (int?)0, ReasonForRejection = (string?)null,
        UnitCreatedDate = (DateTime?)new DateTime(2026, 10, 1), DaCertificateNo = daNo, SaCertificateNo = saNo,
        DaSubmittedAt = daAt, SaSubmittedAt = saAt, OwnSaSubmittedAt = ownSaAt,
    };

    private void AssessorRecords(params object[] rows) =>
        _host.Sql.Queries[AssessmentResultsController.AssessorCompletedSql] = _ => rows;

    [Fact]
    public async Task Assessor_completed_lists_the_parts_the_assessor_finished_even_before_the_certification()
    {
        var now = DateTime.UtcNow.AddMinutes(330);
        AssessorRecords(
            // Desktop done, the unit waiting for its visit (6, not certified): listed as DA (the old procedure left it out).
            AssessorRecord("ZEDMSME000023", "Silver", 6, desk: "ASSESSOR1", daAt: new DateTime(2026, 11, 20)),
            // Desktop done, the visit by someone else in progress: DA.
            AssessorRecord("ZEDMSME000020", "Silver", 9, desk: "ASSESSOR1", site: "SA9", daAt: new DateTime(2026, 11, 18)),
            // Both parts by the assessor, certified this month: Both.
            AssessorRecord("ZEDMSME000030", "Gold", 16, desk: "ASSESSOR1", site: "ASSESSOR1", daAt: new DateTime(2026, 10, 1), saAt: new DateTime(2026, 11, 25),
                statusDate: now, saNo: "SA-1"),
            // Co-assessor whose own SA app final submit is in, the lead not done yet: SA.
            AssessorRecord("ZEDMSME000040", "Silver", 9, site: "SA9", co: "ASSESSOR1", ownSaAt: new DateTime(2026, 11, 28)),
            // Lead of a visit still in progress, and a site NC open: not completed.
            AssessorRecord("ZEDMSME000050", "Silver", 9, site: "ASSESSOR1"),
            AssessorRecord("ZEDMSME000060", "Silver", 14, site: "ASSESSOR1", desk: "OTHER"),
            // Desktop review (5) by the agency after this assessor's final submit: DA.
            AssessorRecord("ZEDMSME000070", "Bronze", 5, desk: "ASSESSOR1", daAt: new DateTime(2026, 11, 29)));
        var client = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");

        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed");
        Assert.Equal(5, json.GetProperty("totalCount").GetInt32());
        var rows = json.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("ZedId").GetString()!);
        Assert.Equal(["ZEDMSME000023", "ZEDMSME000020", "ZEDMSME000030", "ZEDMSME000040", "ZEDMSME000070"], rows.Keys);
        Assert.Equal("DA", rows["ZEDMSME000023"].GetProperty("CompletedAs").GetString());
        Assert.Equal("D", rows["ZEDMSME000023"].GetProperty("DeskAssessment").GetString());
        Assert.Equal("", rows["ZEDMSME000023"].GetProperty("SiteAssessment").GetString());
        Assert.Equal("November 20, 2026", rows["ZEDMSME000023"].GetProperty("DesktopVerificationCompleted").GetString());
        Assert.Equal("Both", rows["ZEDMSME000030"].GetProperty("CompletedAs").GetString());
        Assert.Equal("November 25, 2026", rows["ZEDMSME000030"].GetProperty("CompletedOn").GetString());
        Assert.Equal("SA", rows["ZEDMSME000040"].GetProperty("CompletedAs").GetString());
        Assert.Equal("S", rows["ZEDMSME000040"].GetProperty("SiteAssessment").GetString());
        Assert.Equal("November 28, 2026", rows["ZEDMSME000040"].GetProperty("CompletedOn").GetString());
        Assert.Equal("Maharashtra", rows["ZEDMSME000040"].GetProperty("PStateName").GetString());
        Assert.Empty(DaTestUsers.CallsTo(_host.Sql, "SP_MONITORING_GET_LIST_PAGINATION"));
        var call = _host.Sql.Calls.Last(c => c.Name == AssessmentResultsController.AssessorCompletedSql);
        Assert.Equal("ASSESSOR1", FakeSql.Arg(call.Args, "UserId"));

        // The filter: DA only, SA only, both; paged after it.
        var da = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?completedAs=da&pageSize=10");
        Assert.Equal(3, da.GetProperty("totalCount").GetInt32());
        Assert.All(da.GetProperty("rows").EnumerateArray(), r => Assert.Equal("DA", r.GetProperty("CompletedAs").GetString()));
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?completedAs=SA")).GetProperty("totalCount").GetInt32());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?completedAs=Both")).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?completedAs=Site")).StatusCode);

        // The counts: per part (whatever completedAs), the certified-this-month card from certified rows only.
        var counts = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts?completedAs=DA");
        Assert.Equal(3, counts.GetProperty("total").GetInt32());
        Assert.Equal(3, counts.GetProperty("completedDa").GetInt32());
        Assert.Equal(1, counts.GetProperty("completedSa").GetInt32());
        Assert.Equal(1, counts.GetProperty("completedBoth").GetInt32());
        Assert.Equal(0, counts.GetProperty("certifiedThisMonth").GetInt32());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts")).GetProperty("certifiedThisMonth").GetInt32());
    }

    [Fact]
    public async Task Assessor_completed_date_range_uses_the_day_the_assessor_finished_its_part()
    {
        // 2026-12-15 (the user: date range "in all users"): the assessor's own rows by the day its part was submitted (the list's date).
        AssessorRecords(
            AssessorRecord("ZEDMSME000023", "Silver", 6, desk: "ASSESSOR1", daAt: new DateTime(2026, 11, 20)),
            AssessorRecord("ZEDMSME000030", "Gold", 16, desk: "ASSESSOR1", site: "ASSESSOR1", daAt: new DateTime(2026, 10, 1), saAt: new DateTime(2026, 12, 3),
                statusDate: new DateTime(2026, 12, 9), saNo: "SA-1"),
            AssessorRecord("ZEDMSME000070", "Bronze", 5, desk: "ASSESSOR1", daAt: new DateTime(2026, 11, 29)));
        var client = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");

        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?from=2026-11-25&to=2026-12-05");
        Assert.Equal(["ZEDMSME000030", "ZEDMSME000070"], json.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()).ToArray());
        var counts = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts?from=2026-11-25&to=2026-12-05");
        Assert.Equal(2, counts.GetProperty("total").GetInt32());
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed/counts?from=2026-12-05&to=2026-11-25")).StatusCode);
    }

    [Fact]
    public async Task Assessor_completed_passes_the_filters_and_search_to_the_query()
    {
        AssessorRecords();
        var client = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");
        await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?state=27&certification=silver&size=Small&searchBy=Unit%20Name&search=50%25_off");
        var call = _host.Sql.Calls.Last(c => c.Name == AssessmentResultsController.AssessorCompletedSql);
        Assert.Equal("27", FakeSql.Arg(call.Args, "State"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "Level"));
        Assert.Equal("Small", FakeSql.Arg(call.Args, "Size"));
        // LIKE's wildcards typed in the box are taken literally.
        Assert.Equal("50[%][_]off", FakeSql.Arg(call.Args, "UnitName"));
        Assert.Null(FakeSql.Arg(call.Args, "ZedId"));
        await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?search=ZEDM0000");
        call = _host.Sql.Calls.Last(c => c.Name == AssessmentResultsController.AssessorCompletedSql);
        Assert.Equal("ZEDM0000", FakeSql.Arg(call.Args, "ZedId"));

        // The agency's list and the assessor's Rejected list stay the procedure's.
        var agency = await DaTestUsers.SignInAsync(_host, "AGENCY1");
        await agency.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?completedAs=DA");
        await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/rejected");
        Assert.Equal(2, DaTestUsers.CallsTo(_host.Sql, "SP_MONITORING_GET_LIST_PAGINATION").Count());
    }

    [Fact]
    public async Task Assessor_completed_rows_take_the_allotment_date_from_the_history()
    {
        AssessorRecords(
            AssessorRecord("ZEDMSME000001", "Bronze", 6, desk: "ASSESSOR1", daNo: "D-1"),
            AssessorRecord("ZEDMSME000002", "Silver", 16, site: "ASSESSOR1", saAt: new DateTime(2026, 11, 21), saNo: "S-1"));
        _host.Sql.Queries[AssessmentResultsController.HistoryDatesSql] = _ =>
        [
            new { ZedId = "ZEDMSME000001", CertificationType = "Bronze", StatusType = "DocVerifiAllot", CreatedDate = (DateTime?)new DateTime(2026, 11, 10, 9, 0, 0) },
            new { ZedId = "ZEDMSME000001", CertificationType = "Bronze", StatusType = "DesktopVerification", CreatedDate = (DateTime?)new DateTime(2026, 11, 14, 9, 0, 0) },
            // Another level's history is not this record's; a site-only row keeps its own allotment date.
            new { ZedId = "ZEDMSME000001", CertificationType = "Silver", StatusType = "DocVerifiAllot", CreatedDate = (DateTime?)new DateTime(2026, 1, 1) },
            new { ZedId = "ZEDMSME000002", CertificationType = "Silver", StatusType = "DocVerifiAllot", CreatedDate = (DateTime?)new DateTime(2026, 10, 1) },
        ];
        var client = await DaTestUsers.SignInAsync(_host, "ASSESSOR1");
        var rows = (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed")).GetProperty("rows");
        Assert.Equal("November 10, 2026", rows[0].GetProperty("DocVerifiAllot").GetString());
        // No desktop final submit recorded (older data): the history's desktop verification.
        Assert.Equal("November 14, 2026", rows[0].GetProperty("DesktopVerificationCompleted").GetString());
        Assert.Equal("November 2, 2026", rows[1].GetProperty("DocVerifiAllot").GetString());
        Assert.Equal("November 21, 2026", rows[1].GetProperty("CompletedOn").GetString());

        // The counts do not read the history.
        await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts");
        Assert.Single(_host.Sql.Calls, c => c.Name == AssessmentResultsController.HistoryDatesSql);
    }
}
