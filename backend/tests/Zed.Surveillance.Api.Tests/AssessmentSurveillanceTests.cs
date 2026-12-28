using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Core.Http;
using Zed.Main.Api.Tests;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Surveillance.Api.Tests;

/// <summary>Bronze surveillance: allotment, desktop assessment, results and monitoring on the Surveillance host.</summary>
public sealed class AssessmentSurveillanceTests : IDisposable
{
    private static readonly string[] AssessorTicks = [.. global::Zed.Core.Assessment.SubmissionChecklists.AssessorSubmitKind.Defaults.Select(i => i.Id)];
    private const string Zed = "ZEDMSME000001";
    private readonly AssessmentStaff _s = new();
    private object _record = Record(3);

    private static object Record(int status) => new
    {
        ZedId = Zed, Certification = "Bronze", CertificationStatus = status, NcCount = 0, NcStatus = 0, Nc1Status = 0, Nc2Status = 0, Nc3Status = 0,
        Nc4Status = 0, Nc5Status = 0, DesktopAssessorId = "ASSESSOR1", DesktopAccepted = true, DesktopReasonForRejection = (string?)null,
        CertificationBodyUserId = "AGENCY1", SiteAssessorId = (string?)null, CoAssessorId = (string?)null,
    };

    public AssessmentSurveillanceTests()
    {
        var sql = _s.Sql;
        sql.Procs["SP_ASSESSMENT_ALLOT_LIST"] = args => (FakeSql.Arg(args, "RoleId"), FakeSql.Arg(args, "AllotmentType")) switch
        {
            ("7", _) => FakeSql.Sets([new
            {
                ZedId = Zed, Certification = "Bronze", PUnitName = "Unit 1", CertificationStatus = 1, SurveillanceNo = "2nd Surveillance",
                AutoAllocationDate = "May 1, 2026", MobileNo = "9999999999",
            }], [new { UserId = "AGENCY1", UserName = "Agency One" }]),
            // The surveillance procedure returns ONE assessor list: the agency's assessors allowed for Bronze surveillance.
            ("2", "DA") => FakeSql.Sets(
                [new { ZedId = Zed, Certification = "Bronze", CertificationStatus = 1, DesktopAssessorId = (string?)null, LeadInCertification = "LEAD1", CoInCertification = "CO1", DaAssessorEmail = "d@x.test" }],
                [new { UserId = "ASSESSOR1", UserName = "Bronze surveillance assessor" }]),
            _ => FakeSql.Sets([]),
        };
        sql.Procs["SP_ASSESSMENT_AGENCIES_TO_ALLOT"] = _ => FakeSql.Sets([
            new { UserId = "AGENCY1", UserName = "Agency One", DesktopVerification = false, SiteVerification = true, FinancialVerification = false, AllowBronzeSurveillance = true },
            new { UserId = "AGENCY2", UserName = "Agency Two", DesktopVerification = true, SiteVerification = false, FinancialVerification = false, AllowBronzeSurveillance = false },
        ]);
        sql.Procs["SP_EMAIL_GET_DETAILS"] = _ => FakeSql.Sets([new
        {
            EmailId = "unit@x.test", EnterpriseName = "Acme", Address = "Plot 4", AgencyEmailId = "agency@x.test", AgencyName = "Agency One",
            AgencyUserId = "AGENCY1", AssessorEmailId = "assessor@x.test", AssessorUserId = "ASSESSOR1", PUnitName = "Unit 1",
            Password = "Secret#1", MsmePassword = "Secret#2", NcCount = 1, NcFinalClosureDt = "May 01, 2026", MeetingLink = (string?)null,
        }]);
        sql.Queries[AssessmentRecords.CertificationSql] = args => FakeSql.Arg(args, "ZedId") == Zed ? [_record] : [];
    }

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Allot_list_adds_surveillance_columns()
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        var row = (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/allot")).GetProperty("rows")[0];
        Assert.Equal("2nd Surveillance", row.GetProperty("SurveillanceNo").GetString());
        Assert.Equal("May 1, 2026", row.GetProperty("AutoAllocationDate").GetString());
        Assert.False(row.TryGetProperty("MobileNo", out _));
    }

    /// <summary>2026-11-19 (the user): never the agency that did the unit's certification assessment.</summary>
    [Fact]
    public async Task The_agency_that_certified_the_unit_is_not_offered_and_cannot_be_allotted()
    {
        _s.Sql.Queries[AllotmentAgencies.CertifyingAgenciesSql] = args =>
            FakeSql.Arg(args, "ZedId") == Zed && FakeSql.Arg(args, "Certification") == "Bronze" ? [new { UserId = "agency1 " }] : [];
        var client = await _s.SignInAsync("MADMIN", 7);
        var agencies = await client.GetFromJsonAsync<JsonElement>($"/api/staff/assessment/allot/agencies?zedId={Zed}&certification=Bronze");
        Assert.Empty(agencies.EnumerateArray());

        var refused = await client.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = Zed, certification = "Bronze", agencyUserId = "AGENCY1" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.DoesNotContain(_s.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ALLOT_TO_AGENCY");
    }

    [Fact]
    public async Task Bronze_is_offered_only_to_agencies_allowed_for_bronze_surveillance()
    {
        var client = await _s.SignInAsync("MADMIN", 7);
        var agencies = await client.GetFromJsonAsync<JsonElement>($"/api/staff/assessment/allot/agencies?zedId={Zed}&certification=Bronze");
        Assert.Equal(["AGENCY1"], agencies.EnumerateArray().Select(a => a.GetProperty("userId").GetString()));

        var refused = await client.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = Zed, certification = "Bronze", agencyUserId = "AGENCY2" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var ok = await client.PostAsJsonAsync("/api/staff/assessment/allot", new { zedId = Zed, certification = "Bronze", agencyUserId = "AGENCY1" });
        ok.EnsureSuccessStatusCode();
        var mail = Assert.Single(_s.Email.Sent);
        Assert.StartsWith("Allocation of MSME for ZED Surveillance Assessment under", mail.Subject);
        Assert.DoesNotContain("Secret#", mail.HtmlBody);
    }

    [Fact]
    public async Task Agency_allots_from_the_single_bronze_surveillance_assessor_list()
    {
        var client = await _s.SignInAsync("AGENCY1", 2, "DesktopVerification");
        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/da-allotment");
        Assert.Equal("ASSESSOR1", json.GetProperty("bronzeAssessors")[0].GetProperty("userId").GetString());
        var row = json.GetProperty("rows")[0];
        Assert.Equal("LEAD1", row.GetProperty("LeadInCertification").GetString());
        Assert.False(row.TryGetProperty("DaAssessorEmail", out _));

        var res = await client.PostAsJsonAsync("/api/staff/assessment/da-allotment/allot", new { zedId = Zed, certification = "Bronze", desktopAssessorId = "ASSESSOR1" });
        res.EnsureSuccessStatusCode();
        Assert.Single(_s.Sql.Calls, c => c.Name == "SP_ASSESSMENT_ACCEPT_UNIT_FOR_DA");
        Assert.StartsWith("Allocation of Surveillance Assessment under", Assert.Single(_s.Email.Sent).Subject);
    }

    [Fact]
    public async Task Da_details_reads_the_surveillance_sets_and_files_without_FromSurveillance()
    {
        _s.Sql.Procs["SP_ASSESSMENT_DA_DETAILS"] = _ => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Bronze", PUnitName = "Unit 1", CertificationStatus = 3, NcCount = 0, PhotosPath = (string?)null }],
            [], [], [], [], [], [],
            [new { Id = 31, SectionCode = "1", RequirementCode = "2", EvidenceId = 5551, EvidenceCode = "3", ValidationRequired = true, SyncedDate = "May 01, 2024" }],
            [new { Id = 61, PhotoId = "777", PhotoType = "SiteExteriorPhotos" }],
            [new { Latitude = "28.6", Longitude = "77.2" }],
            [new { RefEvidenceId = 31, FileName = "Screenshot_1.pdf" }],
            [new { ZedLatitude = "28.5", ZedLongitude = "77.1" }],
            [new { Code = "E1", Question = "Q", Answer = "Yes", CheckListType = "ESG" }],
            [new { FinancialAssistanceAvailed = "Yes", AnyDocuments = "No", DocumentTypes = (string?)null }],
            [new { SuitableForSilverUpgrade = "Yes", HandholdingSupport = "No" }]);
        var client = await _s.SignInAsync("MADMIN", 7);
        var json = await client.GetFromJsonAsync<JsonElement>($"/api/staff/assessment/da/{Zed}/Bronze");

        var args = _s.Sql.Calls.First(c => c.Name == "SP_ASSESSMENT_DA_DETAILS").Args!;
        Assert.Null(args.GetType().GetProperty("FromSurveillance"));
        Assert.Equal("E1", json.GetProperty("esgCheckList")[0].GetProperty("Code").GetString());
        var extra = json.GetProperty("surveillance");
        Assert.Equal("28.5", extra.GetProperty("zedLocation").GetProperty("ZedLatitude").GetString());
        Assert.Equal("Yes", extra.GetProperty("additionalSupport").GetProperty("SuitableForSilverUpgrade").GetString());
        Assert.Contains("/files/surveillancemobileapi/Photos/ZEDMSME000001/Bronze/Evidences/5551.pdf", json.GetProperty("evidences")[0].GetProperty("FileUrl").GetString());
        Assert.Contains("/files/Surveillance/Uploads/DA/ZEDMSME000001/Bronze/1.2.3/Screenshot_1.pdf",
            json.GetProperty("evidences")[0].GetProperty("Screenshots")[0].GetString());
        Assert.Contains("surveillancemobileapi/Photos", json.GetProperty("photos")[0].GetProperty("Url").GetString());
    }

    [Fact]
    public async Task Surveillance_files_are_served_from_their_own_folders_only()
    {
        var file = Path.Combine(_s.Host.StorageRoot, "surveillancemobileapi", "Photos", Zed, "Bronze", "Evidences", "5551.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "%PDF-1.4");
        var client = await _s.SignInAsync("MADMIN", 7);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/staff/assessment/da/{Zed}/Bronze/files/surveillancemobileapi/Photos/{Zed}/Bronze/Evidences/5551.pdf")).StatusCode);
        // Main's app folder is not a store of this system.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/staff/assessment/da/{Zed}/Bronze/files/mobileapi/Photos/{Zed}/Bronze/Evidences/5551.pdf")).StatusCode);
    }

    [Fact]
    public void Archived_second_surveillance_records_find_the_msme_folder()
    {
        var candidates = DaFiles.StorageCandidates($"surveillancemobileapi/Photos/{Zed}_S_45/Bronze/Selfie/1.jpg", $"{Zed}_S_45", PortalSystem.Surveillance).ToList();
        Assert.Contains($"surveillancemobileapi/CertifiedPhotos/{Zed}/Bronze/Selfie/1.jpg", candidates);
        Assert.True(DaFiles.BelongsTo($"Surveillance/Uploads/DA/{Zed}/Bronze/1.2.3/a.pdf", $"{Zed}_S_45", "Bronze", PortalSystem.Surveillance));
        Assert.False(DaFiles.BelongsTo($"Uploads/DA/{Zed}/Bronze/1.2.3/a.pdf", Zed, "Bronze", PortalSystem.Surveillance));
    }

    [Fact]
    public async Task Completed_list_uses_the_monitoring_list_with_paging_and_search_here()
    {
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets(Enumerable.Range(1, 25).Select(i => (object)new
        {
            RowNumber = i, ZedId = $"ZEDMSME{i:000000}", Certification = "Bronze", SurveillanceNo = "1st Surveillance", UamNumber = $"UDYAM-{i}", PUnitName = "Unit " + i,
        }).ToList());
        var client = await _s.SignInAsync("MADMIN", 7);
        var page2 = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?pageNo=2&pageSize=10");
        Assert.Equal(25, page2.GetProperty("totalCount").GetInt32());
        Assert.Equal(10, page2.GetProperty("rows").GetArrayLength());
        Assert.Equal("ZEDMSME000011", page2.GetProperty("rows")[0].GetProperty("ZedId").GetString());
        Assert.Equal("1st Surveillance", page2.GetProperty("rows")[0].GetProperty("SurveillanceNo").GetString());

        var found = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/rejected?searchBy=Udyam%20Number&search=UDYAM-22");
        Assert.Equal(1, found.GetProperty("totalCount").GetInt32());

        var args = _s.Sql.Calls.Last(c => c.Name == "SP_MONITORING_GET_LIST").Args!;
        Assert.Equal("99", FakeSql.Arg(args, "Status"));
        Assert.Null(args.GetType().GetProperty("PageSize"));
        Assert.DoesNotContain(_s.Sql.Calls, c => c.Name == "SP_MONITORING_GET_LIST_PAGINATION");
    }

    [Fact]
    public async Task Completed_agency_filter_keeps_the_agencys_rows_and_the_counts_list_every_agency()
    {
        // 2026-12-11 (the user): the master admin's Agency filter on Completed.
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets(Enumerable.Range(1, 5).Select(i => (object)new
        {
            RowNumber = i, ZedId = $"ZEDMSME{i:000000}", Certification = "Bronze", PUnitName = "Unit " + i,
            CertificationBodyUserId = i % 2 == 0 ? "ZEDAA0002" : "ZEDAA0001", AgencyName = i % 2 == 0 ? "Bureau" : "QCI",
        }).ToList());
        var client = await _s.SignInAsync("MADMIN", 7);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?agency=zedaa0002&pageSize=10");
        Assert.Equal(["ZEDMSME000002", "ZEDMSME000004"], list.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()!).Order().ToArray());
        Assert.Equal(2, list.GetProperty("totalCount").GetInt32());
        var counts = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts?agency=ZEDAA0002");
        Assert.Equal(2, counts.GetProperty("total").GetInt32());
        Assert.Equal(["Bureau", "QCI"], counts.GetProperty("agencies").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?agency=bad%20id")).StatusCode);
        // An agency sees its own rows; the filter is ignored and no choices are offered.
        var agency = await _s.SignInAsync("AGENCY1", 2, "SiteVerification");
        Assert.Equal(JsonValueKind.Null, (await agency.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts")).GetProperty("agencies").ValueKind);
    }

    [Fact]
    public async Task An_assessors_completed_list_has_its_submitted_surveillances_also_before_the_agencys_review()
    {
        // 2026-12-01 (the user: "yes, same as main", 4be7baa4): completed (6 / 16), at the agency's quality check (5 / 15),
        // rejected after the last NC round (7 / 17), and the co-assessor's own app final submit before the lead's (13).
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = args => FakeSql.Sets(FakeSql.Arg(args, "Status") switch
        {
            "6" => [new { Id = 1, ZedId = "ZEDMSME000001", Certification = "Bronze", CertificationStatus = 6, CertificationStatusDate = "November 2, 2026", DeskAssessment = "D" }],
            "5" => [new { Id = 2, ZedId = "ZEDMSME000002", Certification = "Silver", CertificationStatus = 15, CertificationStatusDate = DateTime.UtcNow.AddMinutes(330).ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture), SiteAssessment = "S" }],
            "7" => [new { Id = 3, ZedId = "ZEDMSME000003", Certification = "Gold", CertificationStatus = 17, CertificationStatusDate = "October 5, 2026", SiteAssessment = "S" }],
            "3" => [new { Id = 4, ZedId = "ZEDMSME000004", Certification = "Silver", CertificationStatus = 13, CertificationStatusDate = "November 1, 2026", CoAssessorId = "ASSESSOR1" },
                    new { Id = 5, ZedId = "ZEDMSME000005", Certification = "Silver", CertificationStatus = 13, CertificationStatusDate = "November 1, 2026", CoAssessorId = "ASSESSOR1" },
                    new { Id = 6, ZedId = "ZEDMSME000006", Certification = "Bronze", CertificationStatus = 3, CertificationStatusDate = "November 1, 2026", DeskAssessment = "D" }],
            _ => [],
        });
        _s.Sql.Queries[AssessmentResultsController.OwnSurveillanceSubmitsSql] = _ => [new { ZedId = "ZEDMSME000004", Certification = "Silver" }];
        var client = await _s.SignInAsync("ASSESSOR1", 3);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?pageSize=10");
        Assert.Equal(["ZEDMSME000002", "ZEDMSME000001", "ZEDMSME000004", "ZEDMSME000003"],
            list.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()!).ToArray());   // newest first
        var counts = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed/counts");
        Assert.Equal(4, counts.GetProperty("total").GetInt32());
        Assert.Equal(0, counts.GetProperty("certifiedThisMonth").GetInt32());   // the one of this month is at the agency's review
        Assert.Equal(JsonValueKind.Null, counts.GetProperty("completedDa").ValueKind);

        // The agency keeps the procedure's completed list.
        _s.Sql.Calls.Clear();
        (await (await _s.SignInAsync("AGENCY1", 2, "SiteVerification")).GetAsync("/api/staff/assessment/completed")).EnsureSuccessStatusCode();
        Assert.Equal(["6"], _s.Sql.Calls.Where(c => c.Name == "SP_MONITORING_GET_LIST").Select(c => FakeSql.Arg(c.Args, "Status")).ToArray());
    }

    [Fact]
    public async Task Completed_search_matches_any_column_and_gender_goes_to_the_procedure()
    {
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = _ => FakeSql.Sets([
            new { RowNumber = 1, ZedId = "ZEDMSME000001", Certification = "Silver", PUnitName = "Acme Castings", UnitSpocEmailId = "spoc@acme.test", AgencyName = "Agency One",
                  ReasonForRejection = (string?)null },
            new { RowNumber = 2, ZedId = "ZEDMSME000002", Certification = "Gold", PUnitName = "Beta Works", UnitSpocEmailId = "owner@beta.test", AgencyName = "Agency Two",
                  ReasonForRejection = (string?)"Disabled" },
        ]);
        var client = await _s.SignInAsync("MADMIN", 7);

        // The page sends its default searchBy (Zed Id); the old SearchText looked in every column, whatever it was.
        async Task<string[]> Found(string query) =>
            (await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?searchBy=Zed%20Id&" + query))
                .GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("ZedId").GetString()!).ToArray();
        Assert.Equal(["ZEDMSME000002"], await Found("search=BETA"));
        Assert.Equal(["ZEDMSME000001"], await Found("search=spoc@acme"));
        Assert.Equal(["ZEDMSME000002"], await Found("search=Agency%20Two"));
        Assert.Equal(["ZEDMSME000001", "ZEDMSME000002"], await Found("search=ZEDMSME00000"));

        var json = await client.GetFromJsonAsync<JsonElement>("/api/staff/assessment/completed?gender=Female");
        Assert.Equal("Disabled", json.GetProperty("rows")[1].GetProperty("ReasonForRejection").GetString());
        Assert.False(json.GetProperty("rows")[0].TryGetProperty("UnitSpocEmailId", out _));
        // The legacy option values (male / female / Others), in their spelling.
        Assert.Equal("female", FakeSql.Arg(_s.Sql.Calls.Last(c => c.Name == "SP_MONITORING_GET_LIST").Args, "Gender"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/staff/assessment/completed?gender=x")).StatusCode);
    }

    [Fact]
    public async Task Monitoring_returns_surveillance_columns_and_resets_an_allotted_assessment()
    {
        var status = 8;
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = args => FakeSql.Sets(
            [new { ZedId = Zed, Certification = "Silver", CertificationStatus = status, SurveillanceNo = "1st Surveillance", SameUdyamAddress = 2,
                   DocVerifiAllot = "October 1, 2026" }],
            [new { NotStarted = 1, InProgress = 0, Qc = 0, Nc = 0, Rj = 0 }]);
        OwnAgencies.Are(_s.Sql, "MADMIN", ["ZEDAA0001"], Zed + "|Silver");
        var client = await _s.SignInAsync("MADMIN", 7);
        var row = (await client.GetFromJsonAsync<JsonElement>("/api/staff/monitoring?certification=Silver&status=2")).GetProperty("units")[0];
        Assert.Equal("1st Surveillance", row.GetProperty("SurveillanceNo").GetString());
        Assert.Equal("October 1, 2026", row.GetProperty("DocVerifiAllot").GetString());
        Assert.False(row.TryGetProperty("SameUdyamAddress", out _));

        var res = await client.PostAsJsonAsync("/api/staff/monitoring/send-back-to-agency", new { zedId = Zed, certification = "Silver" });
        // 8 on Surveillance: still waiting for the agency's allotment, nothing to reset.
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.DoesNotContain(_s.Sql.Calls, c => c.Name == "SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION");

        // 2026-12-29 (migration 0292): reset once allotted.
        status = 13;
        res = await client.PostAsJsonAsync("/api/staff/monitoring/send-back-to-agency", new { zedId = Zed, certification = "Silver" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Single(_s.Sql.Calls, c => c.Name == "SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION");
    }

    [Fact]
    public async Task Master_admin_extends_the_nc_closure_date_from_the_rejected_tab_too()
    {
        // Rejected tab (status 7) only; the page offered "Extend NC Final Closure Date" on the NC and rejected tabs.
        _s.Sql.Procs["SP_MONITORING_GET_LIST"] = args => FakeSql.Sets(
            FakeSql.Arg(args, "Status") == "7" && FakeSql.Arg(args, "CertificationType") == "Silver"
                ? [new { ZedId = Zed, Certification = "Silver", CertificationStatus = 17, NcCount = 2, NcFinalClosureDt = "October 30, 2026" }]
                : [],
            [new { NotStarted = 0, InProgress = 0, Qc = 0, Nc = 0, Rj = 1 }]);
        var client = await _s.SignInAsync("MADMIN", 7);
        var res = await client.PostAsJsonAsync("/api/staff/monitoring/extend-nc-closure", new { zedId = Zed, certification = "Silver", noOfDays = 5 });
        res.EnsureSuccessStatusCode();
        var call = Assert.Single(_s.Sql.Calls, c => c.Name == "SP_EXTEND_NC_CLOSURE_DATE").Args;
        Assert.Equal(Zed, FakeSql.Arg(call, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call, "CertificationType"));
        Assert.Equal("5", FakeSql.Arg(call, "NoOfDays"));

        // Step back stays on the NC tab.
        var stepBack = await client.PostAsJsonAsync("/api/staff/monitoring/step-back-nc", new { zedId = Zed, certification = "Silver" });
        Assert.Equal(HttpStatusCode.BadRequest, stepBack.StatusCode);
        Assert.DoesNotContain(_s.Sql.Calls, c => c.Name == "SP_MOVING_ONE_STEP_BACK_OF_NC");
    }

    [Fact]
    public async Task Nc_raised_mail_has_the_surveillance_subject_and_no_msme_sign_in()
    {
        _record = Record(3);
        _s.Sql.Procs["SP_ASSESSMENT_DA_CONFIRM_FINAL_SUBMIT"] = _ => FakeSql.Sets([new { AllowFinalSubmit = 1 }], [new { RaisedForNc = 1 }]);
        var client = await _s.SignInAsync("ASSESSOR1", 3, "DesktopVerification");
        var res = await client.PostAsJsonAsync($"/api/staff/assessment/da/{Zed}/Bronze/final-submit", new { checklist = AssessorTicks, remarks = "NCs", eligibleForHigherLevel = "No" });
        res.EnsureSuccessStatusCode();
        var mail = Assert.Single(_s.Email.Sent);
        Assert.StartsWith("First Non-conformance(s) raised for Surveillance Assessment under", mail.Subject);
        Assert.DoesNotContain("msme/login", mail.HtmlBody);
        Assert.DoesNotContain("Secret#", mail.HtmlBody);
    }
}
