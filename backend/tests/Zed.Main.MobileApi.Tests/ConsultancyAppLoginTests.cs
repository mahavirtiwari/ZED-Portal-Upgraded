using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zed.Core.Data;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers.Consultancy;
using Zed.Main.MobileApi.Models.Consultancy;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// The mobile host as the Consultancy deployment (Mobile:System = Consultancy), with the database faked and the
/// consultant allotment query answered from <see cref="ConsultancyAllotmentSql.Allot"/>.
/// </summary>
public sealed class ConsultancyAppHost : IDisposable
{
    public MobileTestHost Host { get; } = new();
    public ConsultancyAllotmentSql Sql { get; }
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public ConsultancyAppHost(bool consultancy = true)
    {
        Sql = new ConsultancyAllotmentSql(Host.Sql);
        if (consultancy) Host.Settings["Mobile:System"] = "Consultancy";
    }

    public FakeSql Fake => Host.Sql;
    public FakeDevices Devices => Host.Devices;
    public string StorageRoot => Host.StorageRoot;
    public Dictionary<string, string?> Settings => Host.Settings;

    public HttpClient Client => _client ??= (_factory = Host.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
    {
        s.RemoveAll<ISqlExecutor>();
        s.AddSingleton<ISqlExecutor>(Sql);
    }))).CreateClient();

    /// <summary>
    /// 2026-12-04 (security review): every consultancy write needs the app token of the consultant it names. Json and Form
    /// send one for the request's saId (else userName) unless this is false (the "no token" tests).
    /// </summary>
    public bool AutoToken { get; set; } = true;

    /// <summary>A ZED Consultant app token for <paramref name="user"/>, as SA/SignIn issues it.</summary>
    public async Task<string> TokenAsync(string user)
    {
        _ = Client;
        return await _factory!.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, user, null);
    }

    public async Task<JsonElement> Json(string path, object body)
    {
        var json = JsonSerializer.Serialize(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (AutoToken && UserOf(JsonDocument.Parse(json).RootElement) is { } user) request.Headers.Add(AppTokens.Header, await TokenAsync(user));
        var r = await Client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    public async Task<JsonElement> Form(string path, MultipartFormDataContent form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        if (AutoToken && await UserOfAsync(form) is { } user) request.Headers.Add(AppTokens.Header, await TokenAsync(user));
        var r = await Client.SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    }

    private static string? UserOf(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in new[] { "saId", "userName" })
            if (body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())) return v.GetString();
        return null;
    }

    private static async Task<string?> UserOfAsync(MultipartFormDataContent form)
    {
        foreach (var name in new[] { "saId", "userName" })
            foreach (var part in form)
                if (string.Equals(part.Headers.ContentDisposition?.Name?.Trim('"'), name, StringComparison.Ordinal) && part is StringContent
                    && await part.ReadAsStringAsync() is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value))
                    return value;
        return null;
    }

    public IEnumerable<(string Name, object? Args)> CallsTo(string name) =>
        Fake.Calls.Where(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public object? LastArgs(string name) => CallsTo(name).Last().Args;

    public static string? Arg(object? args, string name) => FakeSql.Arg(args, name);

    public string FileUnderRoot(params string[] parts) => Path.Combine([StorageRoot, .. parts]);

    public IEnumerable<string> AllFiles() =>
        Directory.Exists(StorageRoot) ? Directory.EnumerateFiles(StorageRoot, "*", SearchOption.AllDirectories) : [];

    public void Dispose()
    {
        _client?.Dispose();
        _factory?.Dispose();
        Host.Dispose();
    }
}

/// <summary>FakeSql plus answers for <see cref="ConsultancySAController.AllotmentSql"/> and procedures that throw.</summary>
public sealed class ConsultancyAllotmentSql(FakeSql inner) : ISqlExecutor
{
    public ConcurrentDictionary<(string ZedId, string Cert), List<ConsultancyAllotment>> Allotments { get; } = new();
    public ConcurrentDictionary<string, bool> Failing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Allot(string zedId, string cert, string role, string userId) =>
        Allotments.GetOrAdd((zedId.ToUpperInvariant(), cert.ToUpperInvariant()), _ => []).Add(new ConsultancyAllotment { Role = role, UserId = userId });

    private void ThrowIfFailing(string name)
    {
        if (Failing.ContainsKey(name)) throw new FakeDbException("Procedure " + name + " failed with internal detail.");
    }

    public Task<IReadOnlyList<T>> QueryProcAsync<T>(string procedure, object? parameters = null, CancellationToken ct = default) =>
        inner.QueryProcAsync<T>(procedure, parameters, ct);

    public Task<ResultSets> QueryProcMultipleAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        ThrowIfFailing(procedure);
        return inner.QueryProcMultipleAsync(procedure, parameters, ct);
    }

    public Task<int> ExecuteProcAsync(string procedure, object? parameters = null, CancellationToken ct = default)
    {
        ThrowIfFailing(procedure);
        return inner.ExecuteProcAsync(procedure, parameters, ct);
    }

    public Task<int> ExecuteSqlAsync(string sql, object? parameters = null, CancellationToken ct = default) => inner.ExecuteSqlAsync(sql, parameters, ct);

    public Task<T> InTransactionAsync<T>(Func<ISqlExecutor, Task<T>> work, CancellationToken ct = default) => inner.InTransactionAsync(_ => work(this), ct);

    public async Task<IReadOnlyList<T>> QuerySqlAsync<T>(string sql, object? parameters = null, CancellationToken ct = default)
    {
        var rowsOfInner = await inner.QuerySqlAsync<T>(sql, parameters, ct);
        if (typeof(T) != typeof(ConsultancyAllotment) || sql != ConsultancySAController.AllotmentSql) return rowsOfInner;
        var key = ((FakeSql.Arg(parameters, "ZedId") ?? "").ToUpperInvariant(), (FakeSql.Arg(parameters, "Certification") ?? "").ToUpperInvariant());
        return Allotments.TryGetValue(key, out var rows) ? (IReadOnlyList<T>)(object)rows.ToList() : [];
    }
}

public sealed class ConsultancyAppLoginTests : IDisposable
{
    private const string Zed = "ZEDMSME000001";
    private const string Lead = "ZEDCC0001";
    private const string Co = "ZEDCC101";
    private const string Co2 = "ZEDCC0003";
    private const string Dfo = "ZEDCC0756";
    private const string Password = "Consult#1";
    private readonly ConsultancyAppHost _t = new();
    private int _status = 9;
    private object? _userType = 1;
    private bool _siteVerification = true;
    private bool _openMeeting = true;
    private int _milestone = 2;
    private string? _failure;

    public ConsultancyAppLoginTests()
    {
        _t.Sql.Allot(Zed, "Silver", "Lead", Lead);
        _t.Sql.Allot(Zed, "Silver", "Co", Co);
        _t.Sql.Allot(Zed, "Silver", "Co", Co2);

        // SP_APP_SA_CHECK_LOGIN_V2 then the consultant (or TU) sub-procedure's nine sets.
        _t.Fake.Procs["SP_APP_SA_CHECK_LOGIN_V2"] = args =>
        {
            var user = FakeSql.Arg(args, "UserId")!;
            if (_failure is not null) return FakeSql.Sets([new Dictionary<string, object?> { ["StatusCode"] = "0", ["ErrorMessage"] = _failure }]);
            if (FakeSql.Arg(args, "Password") != Password)
                return FakeSql.Sets([new Dictionary<string, object?> { ["StatusCode"] = "0", ["ErrorMessage"] = "Invalid Credentials. Please check" }]);
            var users = new[]
            {
                new Dictionary<string, object?>
                {
                    ["UserId"] = user, ["Password"] = Password, ["RoleId"] = 3, ["SiteVerification"] = _siteVerification,
                    ["FinancialVerification"] = !_siteVerification, ["StatusCode"] = "1", ["ErrorMessage"] = "",
                },
            };
            Dictionary<string, object?> Unit(string? co, string? coName) => new()
            {
                ["AssessmentDate"] = "05/01/2024 10:00:00 AM", ["EnterpriseName"] = "Acme", ["Sector"] = "24", ["UnitAddress"] = "Plot 1AgraUP282001",
                ["Email"] = "u@x.in", ["PhoneNumber"] = "999", ["UserType"] = _userType, ["CertificationStatus"] = _status,
                ["LeadAssessorId"] = Lead, ["LeadAssessorName"] = "Lead", ["CoAssessorId"] = co, ["CoAssessorName"] = coName,
                ["ZedId"] = Zed, ["CertificationType"] = "Silver", ["AuditsConducted"] = "Yes", ["DomesticCustomers"] = "D",
                ["InternationalCustomers"] = "I", ["RawMaterialImported"] = "No", ["OutsourcedProcesses"] = "O", ["EnergySources"] = "Solar,Grid",
                ["Milestone"] = _milestone, ["BdsFromDate"] = "01-02-2024", ["BdsToDate"] = "02-02-2024", ["HapFromDate"] = "03-02-2024", ["HapToDate"] = "04-02-2024",
                ["PAddress"] = "Plot 1", ["PDistrictName"] = "Agra", ["PStateName"] = "UP", ["PPincode"] = "282001",
            };
            return FakeSql.Sets(
                users,
                [Unit(Co, "Co One"), Unit(Co2, "Co Two")],
                [new { Id = 7, SectionId = "1", SectionName = "Leadership", SectionCode = "1", IsAssessmentExcempted = "No" }],
                [new { Id = 11, ProductName = "Bolt", Exported = "No" }],
                [new { Id = 12, RawMaterialName = "Steel", RawMaterialPercentage = "80", CountryName = "India" }],
                [new Dictionary<string, object?>
                {
                    ["Id"] = 210, ["SectionCode"] = "1", ["RequirementCode"] = "R1", ["RequirementName"] = " Regulatory compliances are identified ", ["AssessorRemarks"] = "ok", ["PrevReqId"] = 21,
                    ["SaConformance"] = "Yes", ["BaselineRemarks"] = "base", ["EstimatedTimeInDays"] = "30", ["HActionPlanRemarks"] = "hap",
                    ["Intervention"] = "Use IoT", ["InterventionRemarks"] = "int", ["IsProposedActivityCompleted"] = "No", ["ProgressReviewRemarks"] = "pr1",
                }],
                [new { Id = 31, SectionCode = "1", RequirementCode = "R1", OptionCode = "O1", OptionName = "Yes" }],
                [new { Id = 41, SectionCode = "1", RequirementCode = "R1", OptionCode = "O1", SubOptionCode = "S1", SubOptionName = "Fully" }],
                [new Dictionary<string, object?> { ["OpenMeetingSubmitted"] = _openMeeting, ["SelfieSubmitted"] = false }],
                [
                    new { Id = 1, RequirementId = 21, BulletPoints = "Gap A", ReqType = "BaselineDiagnostic" },
                    new { Id = 2, RequirementId = 21, BulletPoints = "Gap B", ReqType = "BaselineDiagnostic" },
                    new { Id = 3, RequirementId = 21, BulletPoints = "Train staff", ReqType = "HandholdingActionPlan" },
                    new { Id = 4, RequirementId = 21, BulletPoints = "Sensors", ReqType = "TechnologyIntervention" },
                    new { Id = 5, RequirementId = 99, BulletPoints = "Other unit", ReqType = "BaselineDiagnostic" },
                ]);
        };
    }

    public void Dispose() => _t.Dispose();

    private Task<JsonElement> Login(string user = Lead, string password = Password, string zedId = Zed, string? version = "1.0") =>
        _t.Json("/SA/Login", new { zedId, assessorId = user, password, version, deviceInfo = new { deviceId = "cc-phone" } });

    private static void AssertFail(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Equal(message, e.GetProperty("errorMessage").GetString());
    }

    [Fact]
    public async Task Consultancy_deployment_serves_the_consultant_controller_at_SA()
    {
        await Login();
        Assert.Single(_t.CallsTo("SP_APP_SA_CHECK_LOGIN_V2"));
        Assert.Empty(_t.CallsTo("SP_APP_SA_CHECK_LOGIN"));

        // Main's MSME and RA controllers are not part of this deployment (Home is served by all three).
        foreach (var path in new[] { "/Msme/Login", "/RA/Login", "/ConsultancySA/Login" })
            Assert.Equal(HttpStatusCode.NotFound, (await _t.Client.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Fact]
    public async Task Main_deployment_keeps_its_own_SA_controller()
    {
        using var main = new ConsultancyAppHost(consultancy: false);
        await main.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password });
        Assert.Single(main.CallsTo("SP_APP_SA_CHECK_LOGIN"));
        Assert.Empty(main.CallsTo("SP_APP_SA_CHECK_LOGIN_V2"));
        // The consultancy-only actions do not exist on the Main deployment (SA/SubmitAttendance does: the site assessor
        // app calls it too, SubmitAttendanceTests).
        foreach (var path in new[] { "/SA/SubmitBaselineDiagnostic", "/SA/CheckParameterSyncStatus" })
            Assert.Equal(HttpStatusCode.NotFound,
                (await main.Client.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
    }

    [Fact]
    public async Task Successful_login_records_the_app_sign_in_for_the_technology_upgradation_calls()
    {
        Assert.Equal("1", (await Login()).GetProperty("status").GetString());
        var call = Assert.Single(_t.Fake.Calls, c => c.Name.Contains("INSERT INTO dbo.V4AppSessions", StringComparison.Ordinal));
        Assert.Equal(Lead, FakeSql.Arg(call.Args, "UserId"));
        Assert.Equal(Zed, FakeSql.Arg(call.Args, "ZedId"));
        Assert.Equal("Silver", FakeSql.Arg(call.Args, "Certification"));
        Assert.Equal("Consultant", FakeSql.Arg(call.Args, "AppKind"));

        // A refused login records nothing.
        _failure = "Invalid Credentials. Please check";
        await Login();
        Assert.Single(_t.Fake.Calls, c => c.Name.Contains("INSERT INTO dbo.V4AppSessions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_evidence_of_the_whole_requirement_is_listed_on_its_checkpoint()
    {
        // 2026-12-14 (approved, option A): the app lists each checkpoint's evidences; an untied one joins its best-matching checkpoint.
        const string master = global::Zed.Core.Assessment.HandholdingCheckpoints.Master;
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql(master)] = _ =>
            [new { RequirementRowId = 21L, Id = 31L, OptionCode = "O1", OptionName = "Yes" }];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.EvidenceSql(master)] = _ =>
            [new { RequirementRowId = 21L, Id = 91L, OptionCode = "O1", EvidenceName = "Policy", Mandatory = true, Uploaded = false, IsVerified = (string?)null }];
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.UntiedEvidenceSql(master)] = _ =>
            [new { RequirementRowId = 21L, Id = 92L, OptionCode = (string?)null, EvidenceName = "Training register", Mandatory = false, Uploaded = false, IsVerified = (string?)null },
             new { RequirementRowId = 77L, Id = 93L, OptionCode = (string?)null, EvidenceName = "Of another requirement", Mandatory = false, Uploaded = false, IsVerified = (string?)null }];
        var c = (await Login()).GetProperty("allottedParameters")[0].GetProperty("requirements")[0].GetProperty("options")[0].GetProperty("checkpoint");
        Assert.Equal(["Policy", "Training register"], c.GetProperty("evidences").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal([true, false], c.GetProperty("evidences").EnumerateArray().Select(x => x.GetProperty("mandatory").GetBoolean()));
        // 2026-12-30 (rule 63): marked optional only in a handholding begun since the rule.
        Assert.All(c.GetProperty("evidences").EnumerateArray(), x => Assert.False(x.TryGetProperty("optional", out var _)));
        async Task<System.Text.Json.JsonElement> Requirement() => (await Login()).GetProperty("allottedParameters")[0].GetProperty("requirements")[0];
        Assert.False((await Requirement()).TryGetProperty("evidenceOptional", out var _));
        _t.Fake.Queries[global::Zed.Core.Assessment.YesEvidenceRule.HandholdingAppliesSql] = _ => [1];
        var under = await Requirement();
        // The mark alone tells the app that only a Yes asks for a photo.
        Assert.False(under.GetProperty("evidenceOptional").GetBoolean());
        c = under.GetProperty("options")[0].GetProperty("checkpoint");
        Assert.Equal([false, true], c.GetProperty("evidences").EnumerateArray().Select(x => x.TryGetProperty("optional", out var o) && o.GetBoolean()));
        // Without checkpoints: true with optional evidences only, false with none listed.
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.CheckpointSql(master)] = _ => [];
        Assert.True((await Requirement()).GetProperty("evidenceOptional").GetBoolean());
        _t.Fake.Queries[global::Zed.Core.Assessment.CheckpointAnswers.UntiedEvidenceSql(master)] = _ => [];
        Assert.False((await Requirement()).GetProperty("evidenceOptional").GetBoolean());
    }

    [Fact]
    public async Task At_milestone_3_a_requirement_carries_review_1s_answer_and_starts_from_its_own_review_2_answer()
    {
        // 2026-12-14 (the user: milestones 2 and 3 answer only "Is proposed activity completed"). The plan row is PrevReqId 21.
        _t.Fake.Queries[ConsultancySAController.ProposedActivitySql] = _ =>
            [new { Id = 21L, Review1 = " partial ", Review2 = (string?)null }, new { Id = 99L, Review1 = "Yes", Review2 = "Yes" }];
        _milestone = 3;
        var r = (await Login()).GetProperty("allottedParameters")[0].GetProperty("requirements")[0];
        Assert.Equal("Partial", r.GetProperty("review1ProposedActivity").GetString());
        Assert.False(r.TryGetProperty("isProposedActivityCompleted", out var pa) && pa.ValueKind == JsonValueKind.String);

        _t.Fake.Queries[ConsultancySAController.ProposedActivitySql] = _ => [new { Id = 21L, Review1 = "Yes", Review2 = "no" }];
        r = (await Login()).GetProperty("allottedParameters")[0].GetProperty("requirements")[0];
        Assert.Equal("Yes", r.GetProperty("review1ProposedActivity").GetString());
        Assert.Equal("No", r.GetProperty("isProposedActivityCompleted").GetString());

        // Milestone 2 keeps the procedure's (review 1's) answer and reads nothing more.
        _milestone = 2;
        r = (await Login()).GetProperty("allottedParameters")[0].GetProperty("requirements")[0];
        Assert.Equal("No", r.GetProperty("isProposedActivityCompleted").GetString());
        Assert.False(r.TryGetProperty("review1ProposedActivity", out _));
    }

    [Fact]
    public async Task Successful_login_maps_the_consultancy_fields_and_remembers_the_device()
    {
        var e = await Login();
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(1, e.GetProperty("userType").GetInt32());
        Assert.Equal(2, e.GetProperty("milestone").GetInt32());
        Assert.Equal("Silver", e.GetProperty("certificationType").GetString());
        Assert.True(e.GetProperty("isOpenMeetingSubmitted").GetBoolean());
        Assert.False(e.GetProperty("isSelfieSubmitted").GetBoolean());
        // Fields of the main app the consultancy response does not have.
        Assert.False(e.TryGetProperty("allowFinalSubmit", out _));
        Assert.False(e.TryGetProperty("isSurveillance", out _));
        Assert.False(e.TryGetProperty("minimumParameters", out _));
        Assert.DoesNotContain(Password, e.GetRawText());
        Assert.False(string.IsNullOrEmpty(e.GetProperty("appToken").GetString()));

        var profile = e.GetProperty("companyProfile");
        Assert.Equal("01-02-2024", profile.GetProperty("bdsFromDate").GetString());
        Assert.Equal("02-02-2024", profile.GetProperty("bdsToDate").GetString());
        Assert.Equal("03-02-2024", profile.GetProperty("hapFromDate").GetString());
        Assert.Equal("04-02-2024", profile.GetProperty("hapToDate").GetString());
        Assert.Equal("Plot 1", profile.GetProperty("address").GetString());
        Assert.Equal("Agra", profile.GetProperty("districtName").GetString());
        Assert.Equal("UP", profile.GetProperty("stateName").GetString());
        Assert.Equal("282001", profile.GetProperty("pincode").GetString());
        Assert.Equal("Plot 1AgraUP282001", profile.GetProperty("unitAddress").GetString());

        var assessors = e.GetProperty("assessors");
        Assert.Equal([Lead, Co, Co2], assessors.EnumerateArray().Select(a => a.GetProperty("assessorId").GetString()));
        Assert.Equal(["1", "2", "2"], assessors.EnumerateArray().Select(a => a.GetProperty("userType").GetString()));

        var p = Assert.Single(e.GetProperty("allottedParameters").EnumerateArray());
        var r = Assert.Single(p.GetProperty("requirements").EnumerateArray());
        Assert.Equal(210, r.GetProperty("id").GetInt32());
        // 2026-12-07 (the user): the requirement's text, shown above its checkpoints.
        Assert.Equal("Regulatory compliances are identified", r.GetProperty("questionDescription").GetString());
        Assert.Equal("30", r.GetProperty("estimatedTimeInDays").GetString());
        Assert.Equal("Use IoT", r.GetProperty("technologyInterventionRationale").GetString());
        Assert.Equal("Yes", r.GetProperty("conformance").GetString());
        Assert.Equal("No", r.GetProperty("isProposedActivityCompleted").GetString());
        Assert.Equal("base", r.GetProperty("baselineRemarks").GetString());
        Assert.Equal("hap", r.GetProperty("handholdingActionPlanRemarks").GetString());
        Assert.Equal("int", r.GetProperty("technologyInterventionRemarks").GetString());
        Assert.Equal("pr1", r.GetProperty("progressReview1Remarks").GetString());
        Assert.Equal(["Gap A", "Gap B"], r.GetProperty("gapsIdentified").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["Train staff"], r.GetProperty("plannedActivities").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["Sensors"], r.GetProperty("suggestedTechnologyIntervention").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Fully", r.GetProperty("options")[0].GetProperty("subOptions")[0].GetProperty("label").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("capturedEvidences").ValueKind);

        Assert.Contains("cc-phone", _t.Devices.Known[(MobileApps.SiteAssessor, Lead)]);
        var args = _t.LastArgs("SP_APP_SA_CHECK_LOGIN_V2");
        Assert.Equal(Lead, ConsultancyAppHost.Arg(args, "UserId"));
        Assert.Equal(Zed, ConsultancyAppHost.Arg(args, "ZedId"));
    }

    [Fact]
    public async Task A_consultant_signs_in_on_one_phone_until_the_master_admin_releases_it()
    {
        Assert.Equal("1", (await Login()).GetProperty("status").GetString());
        Assert.Equal("1.0", _t.Devices.Remembered.Last().AppVersion);
        var other = await _t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } });
        AssertFail(other, "This account is registered on another phone (Test Phone). Ask your Master Admin to release it.");
        Assert.False(other.TryGetProperty("appToken", out _));
        Assert.Contains(_t.Devices.Events, e => e.App == MobileApps.SiteAssessor && e.Device == "new-phone" && e.Refused);

        // Released (the rows deleted): the next sign-in registers the new phone, which is then the only one.
        _t.Devices.Known.Clear();
        Assert.Equal("1", (await _t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0", deviceInfo = new { deviceId = "new-phone" } }))
            .GetProperty("status").GetString());
        Assert.Equal(["new-phone"], _t.Devices.Known[(MobileApps.SiteAssessor, Lead)]);
        Assert.Equal("0", (await Login()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Before_allotment_the_lead_gets_input_parameters()
    {
        _status = 8;
        var e = await Login();
        Assert.Equal(JsonValueKind.Null, e.GetProperty("allottedParameters").ValueKind);
        Assert.Equal("1", e.GetProperty("inputParameters")[0].GetProperty("parameterId").GetString());
    }

    // 2026-12-04 (the user, as in ZED SA): allocated, the opening meeting not submitted: the lead may allocate again.
    [Fact]
    public async Task Allocated_before_the_opening_meeting_the_lead_also_gets_every_parameter_with_its_consultant()
    {
        _openMeeting = false;
        _t.Fake.Queries[ConsultancySAController.AllocatedSectionsSql] = _ =>
        [
            new { SectionId = 1, SectionName = "Leadership", SectionCode = "1", IsAssessmentExcempted = "No", AssessorId = Co },
            new { SectionId = 2, SectionName = "Safety", SectionCode = "2", IsAssessmentExcempted = "Yes", AssessorId = (string?)null },
        ];
        var e = await Login();
        Assert.Single(e.GetProperty("allottedParameters").EnumerateArray());
        var input = e.GetProperty("inputParameters");
        Assert.Equal(2, input.GetArrayLength());
        Assert.Equal(Co, input[0].GetProperty("assigneeId").GetString());
        Assert.Equal("Co One", input[0].GetProperty("assigneeName").GetString());
        Assert.True(input[1].GetProperty("isExcemptedFromSa").GetBoolean());
        Assert.Equal(JsonValueKind.Null, input[1].GetProperty("assigneeId").ValueKind);
        var args = _t.LastArgs(ConsultancySAController.AllocatedSectionsSql);
        Assert.Equal(Zed, ConsultancyAppHost.Arg(args, "ZedId"));
        Assert.Equal("Silver", ConsultancyAppHost.Arg(args, "Level"));

        // After the opening meeting, or for a co-consultant: no list (no re-allocation).
        _openMeeting = true;
        Assert.Equal(JsonValueKind.Null, (await Login()).GetProperty("inputParameters").ValueKind);
        _openMeeting = false;
        _userType = 2;
        Assert.Equal(JsonValueKind.Null, (await Login(Co)).GetProperty("inputParameters").ValueKind);
    }

    [Fact]
    public async Task A_co_consultant_matched_only_by_the_procedures_LIKE_is_refused()
    {
        // ZEDCC10 is a prefix of the allotted ZEDCC101: SP_APP_SA_CHECK_LOGIN_V2's LIKE lets it through (#93).
        var e = await Login("ZEDCC10");
        AssertFail(e, ConsultancySAController.NotAllocated + Zed);
        Assert.Empty(_t.Devices.Known);
    }

    [Fact]
    public async Task An_allotted_co_consultant_logs_in()
    {
        _userType = 2;
        var e = await Login(Co);
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Equal(2, e.GetProperty("userType").GetInt32());
        Assert.Contains("cc-phone", _t.Devices.Known[(MobileApps.SiteAssessor, Co.ToUpperInvariant())]);
    }

    [Fact]
    public async Task The_procedures_own_failure_texts_are_returned()
    {
        _failure = "Handholding Closing Meeting Submitted for the ZEDID: " + Zed;
        var e = await Login();
        AssertFail(e, _failure);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("companyProfile").ValueKind);
    }

    [Fact]
    public async Task Wrong_password_gets_the_procedures_text_and_five_lock_the_user()
    {
        AssertFail(await Login(password: "nope"), "Invalid Credentials. Please check");
        for (var i = 0; i < 4; i++) await Login(password: "nope");
        AssertFail(await Login(), ConsultancySAController.TooManyAttempts);
    }

    [Fact]
    public async Task Allocation_failures_do_not_count_towards_the_lock()
    {
        _failure = "Handholding Consultant not yet allocated for the ZEDID: " + Zed;
        for (var i = 0; i < 6; i++) await Login();
        _failure = null;
        Assert.Equal("1", (await Login()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_password_that_differs_from_the_users_row_is_refused()
    {
        _t.Fake.Procs["SP_APP_SA_CHECK_LOGIN_V2"] = _ => FakeSql.Sets(
            [new Dictionary<string, object?> { ["UserId"] = Lead, ["Password"] = "Other", ["RoleId"] = 3, ["SiteVerification"] = true, ["StatusCode"] = "1" }]);
        AssertFail(await Login(), "Invalid Credentials. Please check");
        Assert.Empty(_t.Devices.Known);
    }

    [Fact]
    public async Task A_placeholder_unit_row_without_user_type_is_not_allotted()
    {
        _userType = null;
        AssertFail(await Login(), ConsultancySAController.NotAllocated + Zed);
    }

    [Fact]
    public async Task The_allotted_DFO_logs_in_through_the_TU_branch()
    {
        _siteVerification = false;
        _t.Sql.Allot(Zed, "Silver", "Dfo", Dfo);
        var e = await Login(Dfo);
        Assert.Equal("1", e.GetProperty("status").GetString());
        Assert.Contains("cc-phone", _t.Devices.Known[(MobileApps.SiteAssessor, Dfo)]);
    }

    [Fact]
    public async Task A_DFO_who_is_not_the_units_DFO_is_refused()
    {
        _siteVerification = false;
        _t.Sql.Allot(Zed, "Silver", "Dfo", Dfo);
        AssertFail(await Login("ZEDCC0757"), ConsultancySAController.DfoNotAllocated + Zed);
        // A consultant of the unit is not its DFO either.
        AssertFail(await Login(Lead), ConsultancySAController.DfoNotAllocated + Zed);
    }

    [Fact]
    public async Task Version_check_is_off_unless_configured()
    {
        Assert.Equal("1", (await Login(version: null)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Old_app_versions_are_told_to_update_when_the_check_is_on()
    {
        using var t = new ConsultancyAppHost();
        t.Settings["Mobile:CheckSaVersion"] = "true";
        t.Settings["Mobile:SaVersion"] = "2.0";
        var e = await t.Json("/SA/Login", new { zedId = Zed, assessorId = Lead, password = Password, version = "1.0" });
        Assert.Equal("2", e.GetProperty("status").GetString());
        Assert.Equal("Download new app from store.", e.GetProperty("errorMessage").GetString());
        Assert.Empty(t.CallsTo("SP_APP_SA_CHECK_LOGIN_V2"));
    }

    [Fact]
    public async Task A_database_failure_returns_the_fixed_text()
    {
        _t.Sql.Failing["SP_APP_SA_CHECK_LOGIN_V2"] = true;
        var e = await Login();
        AssertFail(e, ConsultancySAController.ErrorText);
        Assert.DoesNotContain("internal detail", e.GetRawText());
    }
    [Fact]
    public async Task Consultant_login_under_HashOnly_uses_the_consultancy_hash()
    {
        var passwords = new global::Zed.TestSupport.FakePasswords().Attach(_t.Fake.Procs);
        passwords.Add(Lead, "3", Password, hashOf: Password);
        _t.Settings[global::Zed.Core.Security.PasswordStore.Setting] = "HashOnly";
        AssertFail(await Login(password: "Other#Pass1"), "Invalid Credentials. Please check");
        Assert.Equal(global::Zed.Core.Security.PasswordStore.RefusedValue, FakeSql.Arg(_t.LastArgs("SP_APP_SA_CHECK_LOGIN_V2"), "Password"));
        Assert.Equal("1", (await Login()).GetProperty("status").GetString());
        Assert.True(global::Zed.Core.Security.PasswordStore.IsReplacement(passwords.Accounts[Lead].Stored));
    }
}
