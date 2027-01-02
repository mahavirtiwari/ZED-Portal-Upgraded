using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Incentives.Onsite;
using Zed.Portal.Features.Incentives.Staff;
using Zed.Portal.Features.Staff.SubUsers;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-20 (the user, phase 2 of the incentive schemes): onsite verification of Desktop + Onsite schemes (part D, web).</summary>
public sealed class SchemeOnsiteTests : IDisposable
{
    // 2026-12-09: the standard items of the incentive submission checklists, all ticked.
    private static readonly string[] OfficerTicks = global::Zed.Core.Assessment.SubmissionChecklists.IncentiveOfficerSubmitKind.Defaults.Select(i => i.Id).ToArray();
    private static readonly string[] QcTicks = global::Zed.Core.Assessment.SubmissionChecklists.IncentiveAgencyQcKind.Defaults.Select(i => i.Id).ToArray();

    private const string Zed = "ZEDMSME000030";
    private const string Code = "ONSITESCH";
    private readonly TestHost _host = new();
    private readonly Dictionary<string, object?> _app;
    private string? _lastOnsite;

    // (role, agency kind, created by)
    private static readonly Dictionary<string, (int Role, string? Kind, string? CreatedBy)> Users = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MADMIN"] = (7, null, null),
        ["MAINADMIN"] = (7, null, null), // 2026-11-25: a certification Master Admin (MADMIN is the Incentives Master Admin)
        ["AGENCY1"] = (2, null, "MADMIN"),
        ["DA1"] = (3, null, "AGENCY1"),
        ["ONSITE1"] = (2, "SchemeOnsite", "MADMIN"),
        ["ONSITE2"] = (2, "SchemeOnsite", "MADMIN"),
        ["OSA1"] = (3, null, "ONSITE1"),
        ["OSA9"] = (3, null, "ONSITE1"),
        // 2026-11-20 (the product owner): a desktop verification agency and its assessor.
        ["DESK1"] = (2, "SchemeDesktop", "MADMIN"),
        ["DSA1"] = (3, null, "DESK1"),
    };

    private static SchemeDefinition Definition(string flow, bool autoAllot = true) => new()
    {
        Code = Code, Name = "Onsite Scheme", Active = true,
        Card = new() { Title = "Onsite Scheme" },
        Activation = new() { Mode = SchemeRules.Levels, Levels = ["Bronze"] },
        Grading = new() { Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 75, 50000)] },
        Form = new()
        {
            Sections =
            [
                new()
                {
                    Key = "items", Title = "Machines", Repeating = true, MinItems = 1, MaxItems = 5,
                    Fields =
                    [
                        new() { Key = "invoice_no", Label = "Invoice No", Type = "text", AssessorChecks = true },
                        new() { Key = "amount", Label = "Amount", Type = "amount", IsClaim = true, AssessorChecks = true, CheckStage = SchemeRules.StageBoth },
                        new() { Key = "installed", Label = "Machine installed", Type = "yesno", AssessorChecks = true, CheckStage = SchemeRules.StageOnsite },
                        new() { Key = "invoice", Label = "Invoice", Type = "document", MaxFiles = 2 },
                    ],
                },
            ],
        },
        Verification = new() { Flow = flow, CorrectionRounds = 2, CorrectionDays = 30, AutoAllot = autoAllot, OnsitePhotosMin = 1, OnsitePhotosMax = 3 },
    };

    private bool _autoAllot = true;

    private string _flow = SchemeRules.DesktopOnsite;

    private static string Answers() => new FormAnswers
    {
        Sections = new()
        {
            ["items"] =
            [
                new FormItem { Saved = true, Values = new() { ["invoice_no"] = "INV-1", ["amount"] = "40000", ["installed"] = "Yes", ["invoice"] = "[\"20261120101010000aabbccdd.pdf\"]" } },
                new FormItem { Saved = true, Values = new() { ["invoice_no"] = "INV-2", ["amount"] = "30000", ["installed"] = "Yes", ["invoice"] = "[\"20261120101010000aabbcc01.jpg\"]" } },
            ],
        },
    }.Serialize();

    // The bank block is on (the default): the account details are checked at the desktop too.
    private static readonly string[] DesktopPaths =
        ["items/0/invoice_no", "items/0/amount", "items/0/invoice", "items/1/invoice_no", "items/1/amount", "items/1/invoice", "_bank/0/account"];

    public SchemeOnsiteTests()
    {
        _host.Sql.Procs["SP_GET_USER_DETAILS"] = args =>
            FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var u)
                ? FakeSql.Sets([new { UserId = id, UserName = id + " name", RoleId = u.Role, Email = id + "@x.test" }], [new { ERRORMSG = "SUCCESS" }])
                : FakeSql.Sets([], [new { ERRORMSG = "INVALID CREDENTIAILS" }]);
        // Onsite agencies and their assessors have no verification sub-role (their flags are cleared).
        _host.Sql.Procs["SP_GET_SUB_ROLE"] = args =>
            FakeSql.Arg(args, "UserId") is { } id && (id.StartsWith("ONSITE") || id.StartsWith("OSA") || id.StartsWith("DESK") || id.StartsWith("DSA"))
                ? FakeSql.Sets([new { DesktopVerification = 0, SiteVerification = 0, FinancialVerification = 0 }])
                : FakeSql.Sets([new { DesktopVerification = 1, SiteVerification = 1, FinancialVerification = 1 }]);

        _app = new()
        {
            ["Id"] = 900, ["ZedId"] = Zed, ["SchemeCode"] = Code, ["SchemeLevel"] = "Bronze", ["SchemeCertNo"] = "B-1", ["SchemeStatus"] = "Verifying",
            ["VerificationStatus"] = 2, ["FormAnswers"] = Answers(), ["FormChecks"] = null, ["ClaimAmount"] = 70000m, ["SharePercent"] = 75m,
            ["MaxAmount"] = 50000m, ["EligibleAmount"] = null, ["ApprovedAmount"] = null, ["CorrectionRound"] = 0, ["SubmittedOn"] = new DateTime(2026, 11, 18),
            ["CertificationBodyUserId"] = "DESK1", ["FinancialAssessorId"] = "DSA1", ["AssessorAcceptedOn"] = new DateTime(2026, 11, 19),
            ["OnsiteAgencyId"] = null, ["OnsiteAssessorId"] = null, ["OnsiteAllotmentType"] = null, ["OnsiteRejectedAgencies"] = null,
            ["VisitStartedOn"] = null, ["OnsiteVerifiedClaim"] = null,
        };
        var q = _host.Sql.Queries;
        q[SchemeApplications.ByIdWithOnsiteSql] = args => FakeSql.Arg(args, "Id") == "900" ? [new Dictionary<string, object?>(_app)] : [];
        q[SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = Code, SchemeJson = SchemeRules.Serialize(Definition(_flow, _autoAllot)), Active = true, OrderNo = (int?)1 }];
        _host.Sql.Procs[SchemeCases.SaveNewVisitSql] = args =>
        {
            _newVisits++;
            _app["VisitStartedOn"] = null;
            return _host.Sql.Procs[SchemeCases.SaveSql](args);
        };
        _host.Sql.Procs[SchemeCases.SaveSql] = args =>
        {
            if (FakeSql.Arg(args, "Expected") != (_app["SchemeStatus"]?.ToString() ?? "Draft")) return FakeSql.Sets();
            foreach (var p in args!.GetType().GetProperties())
                if (p.Name is not ("Expected" or "Id")) _app[p.Name] = p.GetValue(args);
            return FakeSql.Sets();
        };
        q[SchemeCases.UnitSql] = _ => [new { EnterpriseName = "Acme Castings", EmailId = "msme@acme.test", PAddress = "Plot 4", PCity = "Kanpur", PStateName = "UTTAR PRADESH" }];
        q[SchemeCases.UserSql] = args => FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var u)
            ? [new { UserId = id, UserName = id + " name", Email = id.ToLowerInvariant() + "@x.test", RoleId = u.Role, IsActive = true, CreatedBy = u.CreatedBy,
                SchemeVerification = u.Kind is null or "SchemeDesktop" ? Code + ":D" : Code + ":O", AgencyKind = u.Kind }]
            : [];
        q[IncentiveAgencies.KindOfSql] = args => FakeSql.Arg(args, "UserId") is { } id && Users.TryGetValue(id, out var u)
            ? [new { RoleId = u.Role, AgencyKind = u.Kind, CreatorKind = u.CreatedBy is { } c && Users.TryGetValue(c, out var cu) ? cu.Kind : null }]
            : [];

        // Onsite agencies (the query itself keeps to AgencyKind = 'SchemeOnsite'): ONSITE1 serves two districts of UP, ONSITE2 the whole of UP,
        // ONSITE3 Maharashtra, ONSITE4 is ticked for the desktop only, ONSITE5 another district of UP.
        q[OnsiteAllotment.CandidatesSql] = _ =>
        [
            new { Id = 10L, UserId = "ONSITE1", UserName = "Onsite One", SchemeVerification = $"{Code}:O" },
            new { Id = 20L, UserId = "ONSITE2", UserName = "Onsite Two", SchemeVerification = $"OTHER:O,{Code.ToLowerInvariant()}:o" },
            new { Id = 30L, UserId = "ONSITE3", UserName = "Other state", SchemeVerification = $"{Code}:O" },
            new { Id = 40L, UserId = "ONSITE4", UserName = "Desktop tick", SchemeVerification = $"{Code}:D" },
            new { Id = 50L, UserId = "ONSITE5", UserName = "Other district", SchemeVerification = $"{Code}:O" },
        ];
        q[OnsiteAllotment.UnitPlaceSql] = _ => [new { PStateName = "Uttar Pradesh", PDistrictName = "KANPUR NAGAR", PLgDistrictCode = "164" }];
        q[OnsiteAllotment.StatesSql] = _ =>
        [
            new { UserId = "ONSITE1", States = "UTTAR PRADESH", Districts = (string?)"163,164" },
            new { UserId = "ONSITE2", States = "UTTAR PRADESH", Districts = (string?)null },
            new { UserId = "ONSITE3", States = "MAHARASHTRA", Districts = (string?)null },
            new { UserId = "ONSITE4", States = "UTTAR PRADESH", Districts = (string?)null },
            new { UserId = "ONSITE5", States = "UTTAR PRADESH", Districts = (string?)"999" },
        ];
        q[OnsiteAllotment.LastSql] = _ => _lastOnsite is { } a ? [new { AgencyId = a }] : [];
        q[OnsiteAgencyController.AssessorsSql] = args => FakeSql.Arg(args, "Agency") != "ONSITE1" ? [] :
        [
            new { Id = 1L, UserId = "OSA1", UserName = "Onsite Assessor", SchemeVerification = $"{Code}:O", CreatedBy = "ONSITE1" },
            new { Id = 2L, UserId = "OSA9", UserName = "Desktop only", SchemeVerification = $"{Code}:D", CreatedBy = "ONSITE1" },
        ];
    }

    /// <summary>How often a case was saved with the visit starting again.</summary>
    private int _newVisits;

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> SignIn(string user)
    {
        // 2026-11-25: the incentive screens are the Incentives Master Admin's (MADMIN).
        _host.Sql.Queries[IncentivesAdmins.ScreenAccessSql] = args =>
            [new IncentivesAdmins.ScreenRow(string.Equals(FakeSql.Arg(args, "UserId"), "MADMIN", StringComparison.OrdinalIgnoreCase) ? "incentives" : null)];
        var client = await _host.CreateBrowserAsync();
        (await client.PostAsJsonAsync("/api/staff/auth/login", new { userId = user, password = "Right#Pass1" })).EnsureSuccessStatusCode();
        return client;
    }

    private string Status => _app["SchemeStatus"]?.ToString() ?? "";

    private void At(string status, string? onsiteAgency = null, string? onsiteAssessor = null)
    {
        _app["SchemeStatus"] = status;
        _app["VerificationStatus"] = SchemeApplications.VerificationStatus(status);
        _app["OnsiteAgencyId"] = onsiteAgency;
        _app["OnsiteAssessorId"] = onsiteAssessor;
    }

    private async Task<string?> OnsiteAllotAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await SchemeServices.Get<OnsiteAllotment>(scope.ServiceProvider).AutoAllotAsync(900, CancellationToken.None);
    }

    private IEnumerable<string> History => _host.Sql.Calls.Where(c => c.Name.StartsWith("INSERT INTO MsmeHistory")).Select(c => FakeSql.Arg(c.Args, "Descrip") ?? "");

    // ----- the onsite round robin -----

    [Fact]
    public async Task Onsite_round_robin_takes_the_agencies_of_the_units_state_and_district_in_turn()
    {
        Assert.Contains("AgencyKind = 'SchemeOnsite'", OnsiteAllotment.CandidatesSql);
        At("OnsiteAllot");
        Assert.Equal("ONSITE1", await OnsiteAllotAsync());
        Assert.Equal(("OnsiteWithAgency", "ONSITE1", "RoundRobin", 2), (Status, _app["OnsiteAgencyId"], _app["OnsiteAllotmentType"], (int)_app["VerificationStatus"]!));
        Assert.Contains(_host.Email.Sent, m => m.To == "onsite1@x.test" && m.Subject.Contains("Onsite"));
        var history = _host.Sql.Calls.Last(c => c.Name == OnsiteAllotment.HistorySql);
        Assert.Equal(("ONSITE1", Code), (FakeSql.Arg(history.Args, "AgencyId"), FakeSql.Arg(history.Args, "SchemeCode")));

        // After ONSITE1 comes ONSITE2 (the whole state: no districts); ONSITE3 (another state), ONSITE4 (desktop tick) and
        // ONSITE5 (another district) never; after ONSITE2 it wraps to ONSITE1.
        At("OnsiteAllot");
        _lastOnsite = "ONSITE1";
        Assert.Equal("ONSITE2", await OnsiteAllotAsync());
        At("OnsiteAllot");
        _lastOnsite = "ONSITE2";
        Assert.Equal("ONSITE1", await OnsiteAllotAsync());

        // Only an application waiting for an onsite agency.
        At("OnsiteWithAgency", "ONSITE1");
        Assert.Null(await OnsiteAllotAsync());
    }

    // 2026-12-03 (Ratings): Admin -> Ratings -> Allotment use, incentive (the onsite agencies too). Off: unchanged.
    [Fact]
    public async Task With_the_ratings_off_the_onsite_round_robin_is_unchanged_and_with_skip_a_low_rated_agency_is_passed_over()
    {
        _host.Sql.Queries[global::Zed.Portal.Features.Ratings.RatingAllotment.LastSql] = _ => [new { EntityId = "ONSITE1", Overall = 1.0m }];
        At("OnsiteAllot");
        Assert.Equal("ONSITE1", await OnsiteAllotAsync());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == global::Zed.Portal.Features.Ratings.RatingAllotment.LastSql);
        Assert.Equal("Scheme application 900: onsite verification (RoundRobin)", FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == OnsiteAllotment.HistorySql).Args, "Descrip"));

        // Skip below 2: ONSITE1 (1.00) is passed over for ONSITE2; both history records carry the note.
        At("OnsiteAllot");
        _host.Sql.Calls.Clear();
        _host.Sql.Queries[global::Zed.Portal.Features.Ratings.RatingAllotment.ModeSql] = _ => ["skip:2.00"];
        Assert.Equal("ONSITE2", await OnsiteAllotAsync());
        const string Note = "Ratings: the turn of ONSITE1 (rating 1.00) was skipped (below 2.00); allotted to ONSITE2";
        Assert.Equal("Scheme application 900: onsite verification (RoundRobin). " + Note,
            FakeSql.Arg(_host.Sql.Calls.Last(c => c.Name == OnsiteAllotment.HistorySql).Args, "Descrip"));
        Assert.Contains("Scheme application allotted for onsite verification to agency ONSITE2 by round robin. " + Note, History);
    }

    [Fact]
    public async Task Onsite_round_robin_skips_agencies_that_rejected_it_and_waits_when_none_is_left()
    {
        At("OnsiteAllot");
        _app["OnsiteRejectedAgencies"] = "ONSITE1";
        Assert.Equal("ONSITE2", await OnsiteAllotAsync());
        At("OnsiteAllot");
        _app["OnsiteRejectedAgencies"] = "ONSITE1,ONSITE2";
        Assert.Null(await OnsiteAllotAsync());
        Assert.Equal("OnsiteAllot", Status);
        Assert.Null(_app["OnsiteAgencyId"]);
    }

    [Fact]
    public void Districts_none_means_the_whole_state_and_match_by_lgd_code_or_name()
    {
        Assert.True(IncentiveAgencies.CoversDistrict(null, "164", "KANPUR NAGAR"));
        Assert.True(IncentiveAgencies.CoversDistrict(" ", "164", null));
        Assert.True(IncentiveAgencies.CoversDistrict("163, 0164", "164", null));
        Assert.True(IncentiveAgencies.CoversDistrict("Kanpur Nagar,Lucknow", null, "KANPUR NAGAR"));
        Assert.False(IncentiveAgencies.CoversDistrict("163", "164", "KANPUR NAGAR"));
        Assert.False(IncentiveAgencies.CoversDistrict("163", null, null));
    }

    [Fact]
    public async Task Sweep_retries_the_onsite_allotment_but_not_one_left_to_the_master_admin()
    {
        _host.Sql.Queries[SchemeSweep.OnsiteWaitingSql] = _ => [new { Id = 900 }];
        At("OnsiteAllot");
        using (var scope = _host.Services.CreateScope())
            Assert.Equal(1, (await SchemeServices.Get<SchemeSweep>(scope.ServiceProvider).RunAsync(CancellationToken.None)).OnsiteAllotted);
        Assert.Equal(("OnsiteWithAgency", "ONSITE1"), (Status, _app["OnsiteAgencyId"]));
        Assert.Contains("'MasterAdmin'", SchemeSweep.OnsiteWaitingSql);
    }

    [Fact]
    public async Task Sweep_mails_the_assessor_apps_onsite_decisions_once()
    {
        // The mobile API has no scheme mail templates: the sweep tells the onsite agency of a recommendation, the unit of a rejection.
        var marked = new List<int>();
        _host.Sql.Queries[SchemeSweep.OnsiteDecidedSql] = _ => marked.Count == 0 ? [new { Id = 900 }] : [];
        _host.Sql.Procs[SchemeSweep.OnsiteNotifiedSql] = a => { marked.Add(900); return FakeSql.Sets(); };
        At("Qc", "ONSITE1", "OSA1");
        using (var scope = _host.Services.CreateScope())
            await SchemeServices.Get<SchemeSweep>(scope.ServiceProvider).RunAsync(CancellationToken.None);
        Assert.Equal([900], marked);
        Assert.Contains(_host.Email.Sent, m => m.To == "onsite1@x.test" && m.Subject.Contains("Onsite verification submitted"));
        var sent = _host.Email.Sent.Count;
        using (var scope = _host.Services.CreateScope())
            await SchemeServices.Get<SchemeSweep>(scope.ServiceProvider).RunAsync(CancellationToken.None);
        Assert.Equal(sent, _host.Email.Sent.Count);
        Assert.Contains("OnsiteNotifiedOn < VisitSubmittedOn", SchemeSweep.OnsiteDecidedSql);
    }

    // ----- the desktop side -----

    [Fact]
    public void Desktop_checks_leave_out_the_fields_checked_only_at_the_visit()
    {
        var def = Definition(SchemeRules.DesktopOnsite);
        var answers = FormAnswers.Parse(Answers());
        Assert.Equal(DesktopPaths, SchemeReview.CheckablesOf(def, answers).Select(c => c.Path).ToArray());
        Assert.Equal(["items/0/amount", "items/0/installed", "items/1/amount", "items/1/installed"], SchemeApplications.OnsitePlacesOf(def, answers).Select(p => p.Path).ToArray());
        // The Desktop flow checks every checked field at the desktop.
        Assert.Contains("items/0/installed", SchemeReview.CheckablesOf(Definition(SchemeRules.Desktop), answers).Select(c => c.Path));
    }

    private void AllDesktopChecksValid() =>
        _app["FormChecks"] = FieldCheck.Serialize(DesktopPaths.ToDictionary(p => p, _ => new FieldCheck("Yes", null, 0, "DSA1", DateTime.Now)));

    [Fact]
    public async Task Desktop_recommend_of_a_desktop_onsite_scheme_goes_to_the_onsite_round_robin_without_agency_qc()
    {
        AllDesktopChecksValid();
        var da = await SignIn("DSA1");
        // 2026-12-09: the officer's final submit checklist (Desktop) must be ticked; the ticks go to the case history.
        var r = await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend", checklist = OfficerTicks.Take(1) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Please tick all 4 checklist items", await r.ProblemTitle());
        Assert.Equal("Verifying", Status);
        r = await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend", checklist = OfficerTicks });
        r.EnsureSuccessStatusCode();
        Assert.Contains("onsite", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Contains(History, h => h.StartsWith("Incentive verification officer final submit checklist (Desktop) ticked by DSA1: 1. I have checked every document"));
        Assert.Equal(("OnsiteWithAgency", "ONSITE1", "50000.00"), (Status, _app["OnsiteAgencyId"], _app["EligibleAmount"]));
        Assert.Contains(History, h => h.Contains("onsite verification"));
    }

    [Fact]
    public async Task Desktop_recommend_of_a_desktop_scheme_still_goes_to_the_agency_qc()
    {
        _flow = SchemeRules.Desktop;
        _app["FormChecks"] = FieldCheck.Serialize(DesktopPaths.Concat(["items/0/installed", "items/1/installed"])
            .ToDictionary(p => p, _ => new FieldCheck("Yes", null, 0, "DSA1", DateTime.Now)));
        (await (await SignIn("DSA1")).PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend", checklist = OfficerTicks })).EnsureSuccessStatusCode();
        Assert.Equal("Qc", Status);
        Assert.Null(_app["OnsiteAgencyId"]);
        // The agency is told its QC is due (its own Incentive mail).
        Assert.Contains(_host.Email.Sent, m => m.To == "desk1@x.test" && m.Subject.StartsWith("Application recommended for QC"));
    }

    [Fact]
    public async Task Desktop_agency_cannot_do_the_qc_of_the_onsite_stage_and_its_list_leaves_it_out()
    {
        At("Qc", "ONSITE1", "OSA1");
        _app["OnsiteVerifiedClaim"] = 60000m;
        var agency = await SignIn("DESK1");
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 1000 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/back", new { remarks = "x" })).StatusCode);
        var d = await agency.GetFromJsonAsync<JsonElement>("/api/staff/scheme-verification/agency/900");
        Assert.False(d.GetProperty("actions").GetProperty("qc").GetBoolean());
        Assert.Contains("NOT (F.SchemeStatus = 'Qc' AND F.OnsiteAgencyId IS NOT NULL)", SchemeReview.ListAgencySql);
        Assert.Contains("'OnsiteWithAgency'", SchemeReview.ListAgencySql);
        Assert.Contains("F.OnsiteAgencyId = @UserId", SchemeReview.ListOnsiteAgencySql);
    }

    // ----- the onsite agency -----

    [Fact]
    public async Task Onsite_agency_names_one_of_its_onsite_assessors_without_a_date()
    {
        At("OnsiteWithAgency", "ONSITE1");
        var onsite = await SignIn("ONSITE1");
        var options = await onsite.GetFromJsonAsync<JsonElement>("/api/staff/scheme-onsite/agency/900/assessors");
        Assert.Equal("OSA1", Assert.Single(options.EnumerateArray()).GetProperty("userId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/accept", new { assessorUserId = "OSA9" })).StatusCode);
        (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/accept", new { assessorUserId = "OSA1" })).EnsureSuccessStatusCode();
        Assert.Equal(("OnsiteWithAssessor", "OSA1", 2), (Status, _app["OnsiteAssessorId"], (int)_app["VerificationStatus"]!));
        Assert.Contains(_host.Email.Sent, m => m.To == "osa1@x.test" && m.Subject.StartsWith("Allocation of Application for Onsite Verification"));
        // The unit is told a visit is due, with the assessor's name.
        Assert.Contains(_host.Email.Sent, m => m.To == "msme@acme.test" && m.Subject.StartsWith("Onsite verification of your application") && m.HtmlBody.Contains("OSA1 name"));
        // The desktop assessor and agency stay as they were.
        Assert.Equal(("DESK1", "DSA1"), (_app["CertificationBodyUserId"], _app["FinancialAssessorId"]));

        // The officer who has it is not named again.
        Assert.Equal(HttpStatusCode.BadRequest, (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/accept", new { assessorUserId = "OSA1" })).StatusCode);
    }

    /// <summary>2027-01-02 (rule 78, the user): "Agency can allocate to any verifier till the final submission from mobile app", the Master Admin too.</summary>
    [Fact]
    public async Task The_onsite_officer_is_changed_until_the_final_submission_from_the_app_and_the_visit_starts_again()
    {
        _host.Sql.Queries[OnsiteAgencyController.AssessorsSql] = _ => new[] { "OSA1", "OSA2" }.Select((id, i) => (object)new
            { Id = (long)i, UserId = id, UserName = id + " name", SchemeVerification = $"{Code}:O", CreatedBy = "ONSITE1" });
        const string Url = "/api/staff/scheme-onsite/agency/900", Admin = "/api/staff/scheme-applications/900";
        var (onsite, admin) = (await SignIn("ONSITE1"), await SignIn("MADMIN"));
        void Visit(string status, bool started)
        {
            At(status, "ONSITE1", "OSA1");
            _app["VisitStartedOn"] = started ? DateTime.Now : null;
            _app["FormChecks"] = FieldCheck.Serialize(new Dictionary<string, FieldCheck>
            {
                ["items/0/amount"] = new("Yes", null, 0, "DSA1", DateTime.Now),
                [SchemeApplications.OnsiteKey("items/0/amount")] = new("No", "not there", 0, "OSA1", DateTime.Now),
            });
        }
        // Not started, started, and sent back by the quality check after a visit.
        foreach (var (status, started) in new[] { ("OnsiteWithAssessor", false), ("OnsiteVisit", true), ("OnsiteWithAssessor", true) })
        {
            Visit(status, started);
            Assert.True((await onsite.GetFromJsonAsync<JsonElement>(Url)).GetProperty("actions").GetProperty("onsiteAssessor").GetBoolean());
            Assert.Equal("OSA2", Assert.Single((await onsite.GetFromJsonAsync<JsonElement>(Url + "/assessors")).EnumerateArray()).GetProperty("userId").GetString());
            (await onsite.PostAsJsonAsync(Url + "/accept", new { assessorUserId = "OSA2" })).EnsureSuccessStatusCode();
            Assert.Equal(("OnsiteWithAssessor", "OSA2", null), (Status, _app["OnsiteAssessorId"], _app["VisitStartedOn"]));
            // The desktop check stays; what the earlier officer marked at the unit does not.
            Assert.Equal(["items/0/amount"], FieldCheck.Parse(_app["FormChecks"] as string).Keys);

            Visit(status, started);
            Assert.True((await admin.GetFromJsonAsync<JsonElement>(Admin)).GetProperty("actions").GetProperty("onsiteAllot").GetBoolean());
            (await admin.PostAsJsonAsync(Admin + "/onsite-allot", new { agencyUserId = "ONSITE2" })).EnsureSuccessStatusCode();
            Assert.Equal(("OnsiteWithAgency", "ONSITE2", null, null), (Status, _app["OnsiteAgencyId"], _app["OnsiteAssessorId"], _app["VisitStartedOn"]));
            Assert.Equal(["items/0/amount"], FieldCheck.Parse(_app["FormChecks"] as string).Keys);
        }
        Assert.Equal(6, _newVisits);
        Assert.Contains(History, h => h == "Onsite assessor changed from OSA1 to OSA2 by agency ONSITE1; the visit starts again");
        Assert.Contains(History, h => h.Contains("re-allotted for onsite verification from agency ONSITE1 (assessor OSA1) to ONSITE2"));

        // Submitted from the app: with the agency's quality check, or decided.
        foreach (var closed in new[] { "Qc", "Approved", "Rejected" })
        {
            Visit(closed, true);
            Assert.Equal(HttpStatusCode.BadRequest, (await onsite.PostAsJsonAsync(Url + "/accept", new { assessorUserId = "OSA2" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Admin + "/onsite-allot", new { agencyUserId = "ONSITE2" })).StatusCode);
        }
        Assert.Equal(6, _newVisits);
    }

    /// <summary>The statement itself on the real table: the visit's columns are empty again, its photos kept as the earlier visit's.</summary>
    [Fact]
    public async Task The_visit_is_emptied_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        var db = new Zed.Core.Data.SqlExecutor(cs);
        const string Unit = "ZEDMSME992578", Clean = "DELETE FROM dbo.FinancialAssistancePhotos WHERE ZedId = @Unit; DELETE FROM dbo.FinancialAssistance WHERE ZedId = @Unit;";
        await db.ExecuteSqlAsync(Clean, new { Unit });
        try
        {
            var id = (await db.QuerySqlAsync<int>("INSERT INTO dbo.FinancialAssistance (ZedId, SchemeCode, SchemeStatus, VerificationStatus, OnsiteAgencyId, OnsiteAssessorId, VisitStartedOn, VisitItems, OnsiteRemarks) " +
                "VALUES (@Unit, 'TU', 'OnsiteVisit', 2, 'ONSITE1', 'OSA1', GETDATE(), '{}', 'x'); SELECT CAST(SCOPE_IDENTITY() AS int);", new { Unit })).Single();
            await db.ExecuteSqlAsync("INSERT INTO dbo.FinancialAssistancePhotos (ZedId, PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoType, CreatedDate, CertificationType, FinancialAssistanceId) " +
                "VALUES (@Unit, 'p1.jpg', 'onsite/selfie', 't', '1', '1', 'Onsite', GETDATE(), 'TU', @id);", new { Unit, id });
            var c = (await SchemeCases.LoadAsync(db, id, default))!;
            Assert.True(c.WithOnsiteOfficer);
            c.ForgetVisit();
            (c.OnsiteAssessor, c.Status) = ("OSA2", "OnsiteWithAssessor");
            Assert.True(await SchemeCases.SaveAsync(db, c, default, newVisit: true));
            const string Read = "SELECT CONCAT(SchemeStatus, '/', OnsiteAssessorId, '/', VisitStartedOn, VisitItems, OnsiteRemarks, '/', " +
                "(SELECT MAX(PhotoType) FROM dbo.FinancialAssistancePhotos WHERE FinancialAssistanceId = F.Id)) FROM dbo.FinancialAssistance F WHERE Id = @id;";
            Assert.Equal("OnsiteWithAssessor/OSA2//OnsiteEarlier", (await db.QuerySqlAsync<string>(Read, new { id })).Single());
            // Submitted from the app meanwhile: nothing is changed.
            Assert.False(await SchemeCases.SaveAsync(db, c, default, newVisit: true));
        }
        finally
        {
            await db.ExecuteSqlAsync(Clean, new { Unit });
        }
    }

    [Fact]
    public async Task Onsite_agency_rejection_with_an_auto_reason_reallots_to_another_onsite_agency()
    {
        At("OnsiteWithAgency", "ONSITE1");
        var onsite = await SignIn("ONSITE1");
        var r = await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/reject", new { reasonId = "conflict", remarks = "Related party" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("another agency", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(("OnsiteWithAgency", "ONSITE2", "ONSITE1"), (Status, _app["OnsiteAgencyId"], _app["OnsiteRejectedAgencies"]));
        Assert.Equal(HttpStatusCode.NotFound, (await onsite.GetAsync("/api/staff/scheme-onsite/agency/900")).StatusCode);
    }

    [Fact]
    public async Task Onsite_agency_rejection_with_a_master_admin_reason_waits_for_the_master_admin()
    {
        At("OnsiteWithAgency", "ONSITE1");
        var r = await (await SignIn("ONSITE1")).PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/reject", new { reasonId = "other" });
        r.EnsureSuccessStatusCode();
        Assert.Equal(("OnsiteAllot", (object?)null, (object?)"MasterAdmin", (object?)"ONSITE1"), (Status, _app["OnsiteAgencyId"], _app["OnsiteAllotmentType"], _app["OnsiteRejectedAgencies"]));

        // The Master Admin allots it by hand (an agency that rejected it is still offered, marked).
        var admin = await SignIn("MADMIN");
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900/onsite-agencies");
        Assert.Equal(["ONSITE1", "ONSITE2"], options.EnumerateArray().Select(o => o.GetProperty("userId").GetString()!).ToArray());
        Assert.True(options[0].GetProperty("rejectedBefore").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/onsite-allot", new { agencyUserId = "ONSITE3" })).StatusCode);
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/onsite-allot", new { agencyUserId = "ONSITE2" })).EnsureSuccessStatusCode();
        Assert.Equal(("OnsiteWithAgency", "ONSITE2", "Manual"), (Status, _app["OnsiteAgencyId"], _app["OnsiteAllotmentType"]));
        var d = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900");
        Assert.True(d.GetProperty("actions").GetProperty("onsiteAllot").GetBoolean());
        Assert.Equal("ONSITE2", d.GetProperty("onsite").GetProperty("agency").GetProperty("userId").GetString());
    }

    [Fact]
    public async Task Onsite_qc_approves_up_to_the_eligible_amount_of_the_onsite_verified_claim_or_sends_back()
    {
        At("Qc", "ONSITE1", "OSA1");
        _app["VisitStartedOn"] = new DateTime(2026, 11, 20, 10, 30, 0);
        _app["OnsiteVerifiedClaim"] = 60000m;
        _app["RepresentativeName"] = "R Sharma";
        _host.Sql.Queries[OnsiteReports.PhotosSql] = _ => [new { PhotoId = "20261120103000000aabbcc11.jpg", Name = "onsite/items/0", Latitude = "26.4", Longitude = "80.3" }];
        var onsite = await SignIn("ONSITE1");
        var d = await onsite.GetFromJsonAsync<JsonElement>("/api/staff/scheme-onsite/agency/900");
        Assert.True(d.GetProperty("actions").GetProperty("onsiteQc").GetBoolean());
        var report = d.GetProperty("onsite");
        Assert.Equal(45000m, report.GetProperty("eligible").GetDecimal());
        Assert.Equal("R Sharma", report.GetProperty("representativeName").GetString());
        Assert.Equal("Machines 1", report.GetProperty("photos")[0].GetProperty("title").GetString());
        Assert.Equal(4, report.GetProperty("checks").GetArrayLength());

        Assert.Equal(HttpStatusCode.BadRequest, (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/approve", new { amount = 45001 })).StatusCode);
        // 2027-01-02 (the user, rule 88): the remark is asked only for a lower amount.
        Assert.StartsWith("Please enter the remarks", await (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/approve", new { amount = 44000, checklist = QcTicks })).ProblemTitle());
        (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/approve", new { amount = 45000, checklist = QcTicks })).EnsureSuccessStatusCode();
        Assert.Equal(("Approved", 45000m, 4), (Status, (decimal)_app["ApprovedAmount"]!, (int)_app["VerificationStatus"]!));

        At("Qc", "ONSITE1", "OSA1");
        Assert.Equal(HttpStatusCode.BadRequest, (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/back", new { remarks = "" })).StatusCode);
        (await onsite.PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/back", new { remarks = "Photo of item 2 missing" })).EnsureSuccessStatusCode();
        Assert.Equal("OnsiteWithAssessor", Status);
        Assert.Contains(_host.Email.Sent, m => m.To == "osa1@x.test" && m.Subject.Contains("onsite QC"));
    }

    [Fact]
    public async Task The_onsite_agency_sees_who_was_present_the_punches_the_amounts_with_their_reason_and_the_checklist()
    {
        // 2026-12-30 (old-versus-new rule 64): the visit as the site assessment.
        At("Qc", "ONSITE1", "OSA1");
        _app["VisitVersion"] = SchemeVisit.Version;
        _app["VisitStartedOn"] = new DateTime(2026, 12, 30, 10, 12, 0);
        _app["VisitEndedOn"] = new DateTime(2026, 12, 30, 12, 40, 0);
        _app["VisitFaceIn"] = "Match";
        _app["VisitMeetingOn"] = new DateTime(2026, 12, 30, 10, 20, 0);
        _app["VisitParticipants"] = SchemeVisit.Json(new[] { new SchemeVisit.Participant("Suresh Kumar", "DFO Verifier", true), new SchemeVisit.Participant("Ramesh Mehta", "Owner") });
        _app["VisitItems"] = SchemeVisit.Json(new Dictionary<string, SchemeVisit.Entry> { ["items/0"] = new() { Amount = 35000, Reason = "Invoice shows 35,000" } });
        _app["VisitChecklist"] = SchemeVisit.Json(new[] { "The participants are correct." });
        _app["OnsiteVerifiedClaim"] = 65000m;
        _app["FormChecks"] = FieldCheck.Serialize(new() { ["onsite:items/1/installed"] = new FieldCheck("No", "In boxes", 1, "OSA1", null) });
        _host.Sql.Queries[OnsiteReports.PhotosSql] = _ =>
        [
            new { PhotoId = "a.jpg", Name = "onsite/items/0/plate" }, new { PhotoId = "b.jpg", Name = SchemeVisit.SiteSlot, NotConfirmedReal = true },
            new { PhotoId = "c.jpg", Name = SchemeVisit.MeetingSlot }, new { PhotoId = "d.jpg", Name = SchemeVisit.PunchOutSlot },
        ];
        var onsite = await SignIn("ONSITE1");
        var report = (await onsite.GetFromJsonAsync<JsonElement>("/api/staff/scheme-onsite/agency/900")).GetProperty("onsite");
        Assert.Equal(["item", "site", "meeting", "out"], report.GetProperty("photos").EnumerateArray().Select(p => p.GetProperty("kind").GetString()));
        Assert.Equal([false, true, false, false], report.GetProperty("photos").EnumerateArray().Select(p => p.GetProperty("notConfirmed").GetBoolean()));
        Assert.Equal(("items/0", "Name plate: make, model"), (report.GetProperty("photos")[0].GetProperty("item").GetString(), report.GetProperty("photos")[0].GetProperty("point").GetString()));
        var visit = report.GetProperty("visit");
        Assert.Equal(["Suresh Kumar", "Ramesh Mehta"], visit.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(("Match", "The participants are correct."), (visit.GetProperty("faceIn").GetString(), visit.GetProperty("checklist")[0].GetString()));
        var items = visit.GetProperty("items");
        Assert.Equal((40000m, 35000m, "Invoice shows 35,000"), (items[0].GetProperty("claimed").GetDecimal(), items[0].GetProperty("verified").GetDecimal(), items[0].GetProperty("reason").GetString()));
        // Something Not valid and no amount written: the item counts as nothing.
        Assert.Equal(0m, items[1].GetProperty("verified").GetDecimal());
        Assert.Equal(("No", "In boxes"), (items[1].GetProperty("answers")[0].GetProperty("status").GetString(), items[1].GetProperty("answers")[0].GetProperty("found").GetString()));

        // An application verified by the earlier visit has none of it.
        _app["VisitVersion"] = null;
        Assert.Equal(JsonValueKind.Null, (await onsite.GetFromJsonAsync<JsonElement>("/api/staff/scheme-onsite/agency/900")).GetProperty("onsite").GetProperty("visit").ValueKind);
    }

    [Fact]
    public async Task Only_an_onsite_agency_uses_the_onsite_pages_and_only_for_its_own_applications()
    {
        At("OnsiteWithAgency", "ONSITE1");
        _host.Sql.Queries[SchemeReview.ListOnsiteAgencySql] = _ => [new { Id = 900, ZedId = Zed, SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "OnsiteWithAgency", VerificationStatus = 2 }];
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("ONSITE1")).GetAsync("/api/staff/scheme-onsite/agency")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("ONSITE2")).GetAsync("/api/staff/scheme-onsite/agency/900")).StatusCode);
        var normal = await SignIn("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await normal.GetAsync("/api/staff/scheme-onsite/agency")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await normal.GetAsync("/api/staff/scheme-onsite/agency/900")).StatusCode);
    }

    // ----- sign-in, menu kind, sub-users -----

    [Fact]
    public async Task An_onsite_agency_and_its_assessors_sign_in_with_the_onsite_kind()
    {
        async Task<string[]> SubRoles(string user)
        {
            var me = await (await SignIn(user)).GetFromJsonAsync<JsonElement>("/api/auth/me");
            return me.GetProperty("subRoles").EnumerateArray().Select(s => s.GetString()!).ToArray();
        }
        Assert.Equal([IncentiveAgencies.OnsiteSubRole], await SubRoles("ONSITE1"));
        Assert.Equal([IncentiveAgencies.OnsiteSubRole], await SubRoles("OSA1"));
        Assert.DoesNotContain(IncentiveAgencies.OnsiteSubRole, await SubRoles("AGENCY1"));
        Assert.DoesNotContain(IncentiveAgencies.OnsiteSubRole, await SubRoles("DA1"));
        // 2026-11-20 (the product owner): a desktop verification agency and its assessors carry their own kind.
        Assert.Equal([IncentiveAgencies.DesktopSubRole], await SubRoles("DESK1"));
        Assert.Equal([IncentiveAgencies.DesktopSubRole], await SubRoles("DSA1"));
        Assert.DoesNotContain(IncentiveAgencies.DesktopSubRole, await SubRoles("AGENCY1"));
    }

    [Fact]
    public void An_onsite_agency_gives_its_sub_users_only_its_assessors_and_the_scheme_onsite_screens()
    {
        var onsite = SubUserPermissions.For((int)UserRole.Agency, [IncentiveAgencies.OnsiteSubRole], PortalSystem.Main).Select(p => p.Key).ToArray();
        Assert.Equal(["assessors", "scheme-onsite"], onsite);
        // A desktop verification agency: its assessors and the scheme allotment and QC only.
        var desktop = SubUserPermissions.For((int)UserRole.Agency, [IncentiveAgencies.DesktopSubRole], PortalSystem.Main).Select(p => p.Key).ToArray();
        Assert.Equal(["assessors", "scheme-verification"], desktop);
        // An assessment agency no longer verifies schemes.
        var normal = SubUserPermissions.For((int)UserRole.Agency, [SubRoles.DesktopVerification], PortalSystem.Main).Select(p => p.Key).ToList();
        Assert.DoesNotContain("scheme-onsite", normal);
        Assert.DoesNotContain("scheme-verification", normal);
        Assert.Contains("scheme-onsite-agencies", SubUserPermissions.For((int)UserRole.MasterAdmin, [IncentivesAdmins.SubRole], PortalSystem.Main).Select(p => p.Key));
        Assert.DoesNotContain("scheme-onsite-agencies", SubUserPermissions.For((int)UserRole.MasterAdmin, [], PortalSystem.Main).Select(p => p.Key));
    }

    /// <summary>2026-11-26 (the user: an incentive agency's "Dashboard is still same as main certification assessment agency dashboard").</summary>
    [Fact]
    public async Task An_incentive_agency_has_the_incentives_dashboard_with_its_own_applications()
    {
        _host.Sql.Queries[SchemeReview.ListAllSql] = _ =>
        [
            new { Id = 1, ZedId = "ZEDM1", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Verifying", VerificationStatus = 2, PStateName = "GOA", ClaimAmount = 1000m, SubmittedOn = DateTime.Today, CertificationBodyUserId = "DESK1" },
            new { Id = 2, ZedId = "ZEDM2", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "OnsiteWithAgency", VerificationStatus = 2, PStateName = "GOA", ClaimAmount = 2000m, SubmittedOn = DateTime.Today, CertificationBodyUserId = "DESK2", OnsiteAgencyId = "ONSITE1" },
            new { Id = 3, ZedId = "ZEDM3", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Verifying", VerificationStatus = 2, PStateName = "GOA", ClaimAmount = 3000m, SubmittedOn = DateTime.Today, CertificationBodyUserId = "DESK2" },
        ];
        var desk = await (await SignIn("DESK1")).GetFromJsonAsync<JsonElement>(IncentivesAdmins.DashboardApi);
        Assert.Equal(("Desktop", 1, 1000m), (desk.GetProperty("agency").GetString(), desk.GetProperty("headline").GetProperty("applications").GetInt32(),
            desk.GetProperty("headline").GetProperty("claimAmount").GetDecimal()));
        Assert.Equal(0, desk.GetProperty("fa").GetProperty("total").GetInt32());
        var onsite = await (await SignIn("ONSITE1")).GetFromJsonAsync<JsonElement>(IncentivesAdmins.DashboardApi);
        Assert.Equal(("Onsite", 1), (onsite.GetProperty("agency").GetString(), onsite.GetProperty("headline").GetProperty("applications").GetInt32()));
        // An assessment agency keeps the certification dashboard.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await SignIn("AGENCY1")).GetAsync(IncentivesAdmins.DashboardApi)).StatusCode);

        // Its bell: its own work only (applications to accept, its QC), no certification items.
        _host.Sql.Queries[SchemeReview.ListAgencySql] = _ =>
        [
            new { Id = 1, ZedId = "ZEDM1", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "WithAgency", VerificationStatus = 2, CertificationBodyUserId = "DESK1" },
            new { Id = 4, ZedId = "ZEDM4", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Qc", VerificationStatus = 5, CertificationBodyUserId = "DESK1" },
            new { Id = 5, ZedId = "ZEDM5", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Qc", VerificationStatus = 5, CertificationBodyUserId = "DESK1" },
        ];
        var bell = await (await SignIn("DESK1")).GetFromJsonAsync<JsonElement>("/api/staff/attention?fresh=true");
        var items = bell.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("key").GetString()!, i => i.GetProperty("count").GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["scheme-accept"] = 1, ["scheme-qc"] = 2 }, items);
    }

    // ----- the normal Assessment Agencies page -----

    [Fact]
    public async Task Normal_agency_list_leaves_out_onsite_agencies_and_refuses_to_edit_them()
    {
        _host.Sql.Procs["SP_GET_USERS_BY_ROLE"] = _ => FakeSql.Sets(
            [new { Id = 1, UserId = "AGENCY1", UserName = "Agency One", IsActive = true }, new { Id = 2, UserId = "ONSITE1", UserName = "Onsite One", IsActive = true },
             new { Id = 3, UserId = "DESK1", UserName = "Desktop One", IsActive = true }]);
        Assert.Contains("'SchemeDesktop'", IncentiveAgencies.IdsSql);
        _host.Sql.Queries[IncentiveAgencies.IdsSql] = _ => [new { UserId = "ONSITE1" }, new { UserId = "DESK1" }];
        _host.Sql.Procs["SP_GET_USER_DETAILS_BY_USER_ID"] = args => FakeSql.Sets(
            [new { UserId = FakeSql.Arg(args, "UserId"), UserName = "x", RoleId = 2, IsActive = true, CreatedBy = "MADMIN" }], [], [], []);
        var admin = await SignIn("MAINADMIN");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/users/agencies");
        Assert.Equal(["AGENCY1"], list.EnumerateArray().Select(a => a.GetProperty("UserId").GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/users/agencies/ONSITE1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/staff/users/agencies/ONSITE1", new { userName = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/users/agencies/DESK1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/staff/users/agencies/DESK1", new { userName = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/staff/users/agencies/AGENCY1")).StatusCode);
    }

    // ----- the Master Admin's Onsite Verification Agencies -----

    [Fact]
    public async Task Master_admin_creates_an_onsite_agency_with_states_districts_and_schemes()
    {
        _host.Sql.Queries[IncentiveAgenciesController.DistrictsSql] = args => [new { Code = "163", Name = "KANPUR DEHAT" }, new { Code = "164", Name = "KANPUR NAGAR" }];
        _host.Sql.Procs["SP_INSERT_USER"] = _ => FakeSql.Sets([new { Id = "ZEDAA0099" }]);
        var admin = await SignIn("MADMIN");
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-onsite/agencies/options");
        Assert.Equal(Code, Assert.Single(options.GetProperty("schemes").EnumerateArray()).GetProperty("code").GetString());

        object Body(string district, string scheme) => new
        {
            userName = "Onsite Partners", spocName = "S K", emailId = "spoc@onsite.test", mobileNo = "9876543210", address = "Kanpur", pinCode = "208001",
            states = new object[] { new { state = "Uttar Pradesh", districts = new[] { district } }, new { state = "GOA", districts = Array.Empty<string>() } },
            schemes = new[] { scheme },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-onsite/agencies", Body("999", Code))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-onsite/agencies", Body("164", "NOPE"))).StatusCode);
        (await admin.PostAsJsonAsync("/api/staff/scheme-onsite/agencies", Body("164", Code))).EnsureSuccessStatusCode();

        var insert = _host.Sql.Calls.Last(c => c.Name == "SP_INSERT_USER");
        Assert.Equal(("2", "False", "False", "False", "UTTAR PRADESH,GOA"), (FakeSql.Arg(insert.Args, "RoleId"), FakeSql.Arg(insert.Args, "DesktopVerification"),
            FakeSql.Arg(insert.Args, "SiteVerification"), FakeSql.Arg(insert.Args, "FinancialVerification"), FakeSql.Arg(insert.Args, "PreferredStates")));
        Assert.Null(FakeSql.Arg(insert.Args, "OrgPartnerId"));
        var mark = _host.Sql.Calls.Last(c => c.Name == IncentiveAgenciesController.MarkSql);
        // The old address without a type creates an onsite agency.
        Assert.Equal(("ZEDAA0099", $"{Code}:O", "SchemeOnsite"), (FakeSql.Arg(mark.Args, "UserId"), FakeSql.Arg(mark.Args, "Ticks"), FakeSql.Arg(mark.Args, "Kind")));
        var districts = _host.Sql.Calls.Where(c => c.Name == IncentiveAgenciesController.SetDistrictsSql).Select(c => (FakeSql.Arg(c.Args, "State"), FakeSql.Arg(c.Args, "Districts"))).ToList();
        Assert.Equal(new List<(string?, string?)> { ("UTTAR PRADESH", "164"), ("GOA", null) }, districts);
        Assert.Contains(_host.Email.Sent, m => m.To == "spoc@onsite.test");
    }

    [Fact]
    public async Task Master_admin_creates_a_desktop_verification_agency_with_states_districts_and_schemes()
    {
        _flow = SchemeRules.Desktop; // a desktop agency may serve every scheme (each is verified at the desktop)
        _host.Sql.Queries[IncentiveAgenciesController.DistrictsSql] = args => [new { Code = "163", Name = "KANPUR DEHAT" }, new { Code = "164", Name = "KANPUR NAGAR" }];
        _host.Sql.Procs["SP_INSERT_USER"] = _ => FakeSql.Sets([new { Id = "ZEDAA0100" }]);
        var admin = await SignIn("MADMIN");
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-agencies/options");
        Assert.Equal(Code, Assert.Single(options.GetProperty("desktopSchemes").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(0, options.GetProperty("schemes").GetArrayLength()); // not a Desktop + Onsite scheme: no onsite agency for it

        object Body(string? type) => new
        {
            type, userName = "Desk Partners", spocName = "D K", emailId = "spoc@desk.test", mobileNo = "9876543211", address = "Lucknow", pinCode = "226001",
            states = new object[] { new { state = "Uttar Pradesh", districts = new[] { "163", "164" } } },
            schemes = new[] { Code },
        };
        // The type is required on the new address.
        var r = await admin.PostAsJsonAsync("/api/staff/scheme-agencies", Body(null));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("type of agency", await r.ProblemTitle());
        // An onsite agency cannot serve a Desktop-only scheme.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-agencies", Body("Onsite"))).StatusCode);
        (await admin.PostAsJsonAsync("/api/staff/scheme-agencies", Body("Desktop"))).EnsureSuccessStatusCode();

        var insert = _host.Sql.Calls.Last(c => c.Name == "SP_INSERT_USER");
        Assert.Equal(("False", "False", "False"), (FakeSql.Arg(insert.Args, "DesktopVerification"), FakeSql.Arg(insert.Args, "SiteVerification"), FakeSql.Arg(insert.Args, "FinancialVerification")));
        var mark = _host.Sql.Calls.Last(c => c.Name == IncentiveAgenciesController.MarkSql);
        Assert.Equal(("ZEDAA0100", $"{Code}:D", "SchemeDesktop"), (FakeSql.Arg(mark.Args, "UserId"), FakeSql.Arg(mark.Args, "Ticks"), FakeSql.Arg(mark.Args, "Kind")));
        var districts = _host.Sql.Calls.Where(c => c.Name == IncentiveAgenciesController.SetDistrictsSql).Select(c => (FakeSql.Arg(c.Args, "State"), FakeSql.Arg(c.Args, "Districts"))).ToList();
        Assert.Equal(new List<(string?, string?)> { ("UTTAR PRADESH", "163,164") }, districts);
        Assert.Contains(_host.Email.Sent, m => m.To == "spoc@desk.test" && m.Subject.StartsWith("Desktop Verification Agency Login Details"));

        // The list shows both types; an agency's type never changes.
        _host.Sql.Queries[IncentiveAgenciesController.ListSql] = _ =>
        [
            new { Id = 1L, UserId = "DESK1", UserName = "Desk One", IsActive = true, SchemeVerification = $"{Code}:D", AgencyKind = "SchemeDesktop", Assessors = 1 },
            new { Id = 2L, UserId = "ONSITE1", UserName = "Onsite One", IsActive = true, SchemeVerification = $"{Code}:O", AgencyKind = "SchemeOnsite", Assessors = 2 },
        ];
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-agencies");
        Assert.Equal([("DESK1", "Desktop", Code), ("ONSITE1", "Onsite", Code)], list.EnumerateArray()
            .Select(a => (a.GetProperty("userId").GetString(), a.GetProperty("type").GetString(), a.GetProperty("schemes")[0].GetString())).ToArray());
        Assert.Contains("AgencyKind IN ('SchemeDesktop', 'SchemeOnsite')", IncentiveAgenciesController.ListSql);
        _host.Sql.Queries[IncentiveAgenciesController.OneSql] = _ =>
            [new { UserId = "DESK1", UserName = "Desk One", IsActive = true, SchemeVerification = $"{Code}:D", AgencyKind = "SchemeDesktop" }];
        var put = await admin.PutAsJsonAsync("/api/staff/scheme-agencies/DESK1", Body("Onsite"));
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        Assert.Contains("cannot be changed", await put.ProblemTitle());
        (await admin.PutAsJsonAsync("/api/staff/scheme-agencies/DESK1", Body(null))).EnsureSuccessStatusCode();
        var update = _host.Sql.Calls.Last(c => c.Name == IncentiveAgenciesController.UpdateSql);
        Assert.Equal(($"{Code}:D", "SchemeDesktop"), (FakeSql.Arg(update.Args, "Ticks"), FakeSql.Arg(update.Args, "Kind")));
        // The old address of the onsite page still answers.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/staff/scheme-onsite/agencies")).StatusCode);
    }

    [Fact]
    public async Task Onsite_agency_rejection_with_an_auto_reason_waits_for_the_master_admin_when_auto_allot_is_off()
    {
        _autoAllot = false;
        At("OnsiteWithAgency", "ONSITE1");
        var r = await (await SignIn("ONSITE1")).PostAsJsonAsync("/api/staff/scheme-onsite/agency/900/reject", new { reasonId = "conflict" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("ZED team", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(("OnsiteAllot", (object?)null, (object?)"MasterAdmin"), (Status, _app["OnsiteAgencyId"], _app["OnsiteAllotmentType"]));
        Assert.Contains(_host.Email.Sent, m => m.Subject.StartsWith("Application waiting for allotment (Onsite verification)") && m.HtmlBody.Contains("Automatic allotment is off"));
    }

    [Fact]
    public void Scheme_ticks_keep_desktop_for_desktop_agencies_and_onsite_for_onsite_agencies()
    {
        // The user's rule: desktop and onsite are always different agencies (SchemeTicksController.KindLimit).
        Assert.True(SchemeTicks.Has($"{Code}:O", Code, SchemeTicks.Onsite));
        Assert.Equal($"{Code}:O,OTHER:D", SchemeTicks.Replace("OTHER:D", [Code], [$"{Code}:O"]));
    }
}
