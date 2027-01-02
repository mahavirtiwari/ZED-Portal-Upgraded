using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Incentives.Agencies;
using Zed.Portal.Features.Incentives.Staff;
using Zed.Portal.Features.Staff.Schemes;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-11-20 (approved design): the staff verification of incentive scheme applications (Part C).</summary>
public sealed class SchemeVerificationTests : IDisposable
{
    // 2026-12-09: the standard items of the incentive submission checklists, all ticked.
    private static readonly string[] OfficerTicks = global::Zed.Core.Assessment.SubmissionChecklists.IncentiveOfficerSubmitKind.Defaults.Select(i => i.Id).ToArray();
    private static readonly string[] QcTicks = global::Zed.Core.Assessment.SubmissionChecklists.IncentiveAgencyQcKind.Defaults.Select(i => i.Id).ToArray();

    private const string Zed = "ZEDMSME000020";
    private const string Code = "TESTSCH";
    private readonly TestHost _host = new();

    /// <summary>The application (dbo.FinancialAssistance row with SchemeCode); the save statement changes it.</summary>
    private readonly Dictionary<string, object?> _app;
    private long? _lastRoundRobinAgencyId;
    private readonly List<Dictionary<string, object?>> _overdue = [];
    private readonly List<Dictionary<string, object?>> _onHold = [];
    private bool _autoAllot = true;
    private SchemeGrading _grading = BaseDefinition.Grading;

    private static readonly SchemeDefinition BaseDefinition = new()
    {
        Code = Code, Name = "Test Scheme", Active = true,
        Card = new() { Title = "Test Scheme" },
        Activation = new() { Mode = SchemeRules.Levels, Levels = ["Bronze"] },
        Grading = new() { Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 75, 50000)] },
        Form = new()
        {
            Sections =
            [
                new()
                {
                    Key = "items", Title = "Items", Repeating = true, MinItems = 1, MaxItems = 5,
                    Fields =
                    [
                        new() { Key = "invoice_no", Label = "Invoice No", Type = "text", AssessorChecks = true },
                        new() { Key = "amount", Label = "Amount", Type = "amount", IsClaim = true, AssessorChecks = true },
                        new() { Key = "note", Label = "Note", Type = "text", Required = false },
                        new() { Key = "invoice", Label = "Invoice", Type = "document", MaxFiles = 2 },
                    ],
                },
            ],
        },
        Verification = new() { Flow = SchemeRules.Desktop, CorrectionRounds = 2, CorrectionDays = 30, AutoAllot = true },
    };

    private static string Answers(decimal a1, decimal a2) => new FormAnswers
    {
        Sections = new()
        {
            ["items"] =
            [
                new FormItem { Saved = true, Values = new() { ["invoice_no"] = "INV-1", ["amount"] = a1.ToString(System.Globalization.CultureInfo.InvariantCulture), ["invoice"] = "[\"20261120101010000aabbccdd.pdf\"]" } },
                new FormItem { Saved = true, Values = new() { ["invoice_no"] = "INV-2", ["amount"] = a2.ToString(System.Globalization.CultureInfo.InvariantCulture), ["invoice"] = "[\"20261120101010000aabbcc01.jpg\"]" } },
            ],
        },
    }.Serialize();

    private SchemeDefinition Definition => BaseDefinition with { Grading = _grading, Verification = BaseDefinition.Verification with { AutoAllot = _autoAllot } };

    private const string AccountPath = "_bank/0/account";

    // The bank block is on (the default): the account details are checked too (2026-11-20, the product owner).
    private static readonly string[] AllPaths =
        ["items/0/invoice_no", "items/0/amount", "items/0/invoice", "items/1/invoice_no", "items/1/amount", "items/1/invoice", AccountPath];

    public SchemeVerificationTests()
    {
        SchemesTestUsers.Register(_host);
        _app = new()
        {
            ["Id"] = 900, ["ZedId"] = Zed, ["SchemeCode"] = Code, ["SchemeLevel"] = "Bronze", ["SchemeCertNo"] = "B-1", ["SchemeStatus"] = "Submitted",
            ["VerificationStatus"] = 1, ["FormAnswers"] = Answers(40000, 30000), ["FormChecks"] = null, ["ClaimAmount"] = 70000m, ["SharePercent"] = 75m,
            ["MaxAmount"] = 50000m, ["EligibleAmount"] = null, ["ApprovedAmount"] = null, ["CorrectionRound"] = 0, ["CorrectionDueOn"] = null,
            ["SubmittedOn"] = new DateTime(2026, 11, 18), ["DecidedOn"] = null, ["HoldReason"] = null, ["CertificationBodyUserId"] = null,
            ["FinancialAssessorId"] = null, ["AssessorAcceptedOn"] = null, ["ReasonForRejection"] = null, ["ReasonForRejectionAgency"] = null,
            ["AccountNo"] = "123456789012", ["IfscCode"] = "SBIN0001234", ["BranchAddress"] = "Kanpur", ["BankName"] = "SBI",
            ["CreatedDate"] = new DateTime(2026, 11, 17), ["AllotmentType"] = null, ["AllotmentDate"] = null, ["RejectedAgencies"] = null,
        };
        var q = _host.Sql.Queries;
        q[SchemeApplications.ByIdWithOnsiteSql] = args => FakeSql.Arg(args, "Id") == "900" ? [new Dictionary<string, object?>(_app)] : [];
        q[SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = Code, SchemeJson = SchemeRules.Serialize(Definition), Active = true, OrderNo = (int?)1 },
            new { Id = 2L, SchemeCode = "FA", SchemeJson = SchemeRules.Serialize(SchemeTemplates.FinancialAssistance("FA")), Active = true, OrderNo = (int?)2 }];
        _host.Sql.Procs[SchemeCases.SaveSql] = args =>
        {
            if (FakeSql.Arg(args, "Expected") != (_app["SchemeStatus"]?.ToString() ?? "Draft")) return FakeSql.Sets();
            foreach (var p in args!.GetType().GetProperties())
            {
                var name = p.Name switch { "Expected" or "Id" => null, _ => p.Name };
                if (name is not null) _app[name] = p.GetValue(args);
            }
            return FakeSql.Sets();
        };
        q[SchemeCases.UnitSql] = _ => [new { EnterpriseName = "Acme Castings", EmailId = "msme@acme.test", RegisteredOn = new DateTime(2026, 1, 5, 23, 30, 0), PUnitName = "Acme", PAddress = "Plot 4", PCity = "Kanpur", PStateName = "UTTAR PRADESH" }];
        // AGENCY1 and AGENCY2 are desktop verification agencies (migration 0107); AGENCYNOFV is an assessment agency.
        q[SchemeCases.UserSql] = args => FakeSql.Arg(args, "UserId") is { } id
            ? [new { UserId = id, UserName = id + " name", Email = id.ToLowerInvariant() + "@x.test", RoleId = id.StartsWith("DA") ? 3 : 2, IsActive = true,
                CreatedBy = id.StartsWith("DA") ? "AGENCY1" : "MADMIN", SchemeVerification = id is "AGENCY1" or "AGENCYNOFV" ? Code + ":D" : null,
                AgencyKind = id is "AGENCY1" or "AGENCY2" ? IncentiveAgencies.DesktopKind : null }]
            : [];
        // 2026-11-27: the sign-in's kind (IncentiveKind on the agency and assessor controllers): AGENCY1, AGENCY2 and AGENCY6 are desktop
        // verification agencies, the DA* assessors are AGENCY1's; AGENCYNOFV is an assessment agency.
        q[IncentiveAgencies.KindOfSql] = args => FakeSql.Arg(args, "UserId") is { } who
            ? [new { RoleId = who.StartsWith("DA") ? 3 : 2, AgencyKind = who is "AGENCY1" or "AGENCY2" or "AGENCY6" ? IncentiveAgencies.DesktopKind : null,
                CreatorKind = who.StartsWith("DA") ? IncentiveAgencies.DesktopKind : null }]
            : [];

        // Desktop verification agencies (the query itself keeps to AgencyKind = 'SchemeDesktop'): AGENCY1 (the whole of UP), AGENCY2 (two
        // districts of UP, the unit's among them) and AGENCY6 (the whole of UP) are eligible; the others are not: AGENCYX (not ticked),
        // AGENCY3 (Maharashtra), AGENCY4 (another district of UP), AGENCY5 (ticked onsite only), AGENCY7 (no state chosen).
        q[SchemeAllotment.CandidatesSql] = _ =>
        [
            new { Id = 10L, UserId = "AGENCY1", UserName = "Agency One", SchemeVerification = $"{Code}:D" },
            new { Id = 15L, UserId = "AGENCYX", UserName = "Not ticked", SchemeVerification = "OTHER:D" },
            new { Id = 20L, UserId = "AGENCY2", UserName = "Agency Two", SchemeVerification = $"OTHER:O,{Code.ToLowerInvariant()}:d" },
            new { Id = 30L, UserId = "AGENCY3", UserName = "Other state", SchemeVerification = $"{Code}:D" },
            new { Id = 40L, UserId = "AGENCY4", UserName = "Other district", SchemeVerification = $"{Code}:D" },
            new { Id = 5L, UserId = "AGENCY5", UserName = "Onsite only", SchemeVerification = $"{Code}:O" },
            new { Id = 60L, UserId = "AGENCY6", UserName = "Agency Six", SchemeVerification = $"{Code}:D" },
            new { Id = 70L, UserId = "AGENCY7", UserName = "No state", SchemeVerification = $"{Code}:D" },
        ];
        q[IncentiveAgencies.UnitPlaceSql] = _ => [new { PStateName = "Uttar Pradesh", PDistrictName = "KANPUR NAGAR", PLgDistrictCode = "164" }];
        q[IncentiveAgencies.StatesSql] = _ =>
        [
            new { UserId = "AGENCY1", States = "UTTAR PRADESH", Districts = (string?)null },
            new { UserId = "AGENCY2", States = "UTTAR PRADESH", Districts = (string?)"163,164" },
            new { UserId = "AGENCY3", States = "MAHARASHTRA", Districts = (string?)null },
            new { UserId = "AGENCY4", States = "UTTAR PRADESH", Districts = (string?)"999" },
            new { UserId = "AGENCY5", States = "UTTAR PRADESH", Districts = (string?)null },
            new { UserId = "AGENCY6", States = "UTTAR PRADESH", Districts = (string?)null },
        ];
        q[SchemeAllotment.LastSql] = _ => _lastRoundRobinAgencyId is { } id ? [new { Id = id }] : [];

        q[SchemeAgencyController.AssessorsSql] = args => FakeSql.Arg(args, "Agency") != "AGENCY1" ? [] :
        [
            new { Id = 1L, UserId = "DA1", UserName = "Assessor One", SchemeVerification = $"{Code}:D", CreatedBy = "AGENCY1" },
            new { Id = 2L, UserId = "DA9", UserName = "Other scheme", SchemeVerification = "OTHER:D", CreatedBy = "AGENCY1" },
        ];
        q[SchemeSweep.OverdueSql] = _ => _overdue;
        q[SchemeSweep.OnHoldSql] = _ => _onHold;
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> SignIn(string user) => SchemesTestUsers.SignInAsync(_host, user);

    private void At(string status, string? agency = null, string? assessor = null, bool accepted = false)
    {
        _app["SchemeStatus"] = status;
        _app["VerificationStatus"] = SchemeApplications.VerificationStatus(status);
        _app["CertificationBodyUserId"] = agency;
        _app["FinancialAssessorId"] = assessor;
        _app["AssessorAcceptedOn"] = accepted ? DateTime.Now : null;
    }

    private string Status => _app["SchemeStatus"]?.ToString() ?? "";

    private int Saves => _host.Sql.Calls.Count(c => c.Name == SchemeCases.SaveSql);

    private IEnumerable<string> History => _host.Sql.Calls.Where(c => c.Name.StartsWith("INSERT INTO MsmeHistory")).Select(c => FakeSql.Arg(c.Args, "Descrip") ?? "");

    private async Task<string?> AllotAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await SchemeServices.Get<SchemeAllotment>(scope.ServiceProvider).AutoAllotAsync(900, CancellationToken.None);
    }

    private Dictionary<string, FieldCheck> Checks => FieldCheck.Parse(_app["FormChecks"] as string);

    private static object CheckAll(string status = "Yes", params string[] notValid) => new
    {
        checks = AllPaths.Select(p => new { path = p, status = notValid.Contains(p) ? "No" : status, remarks = notValid.Contains(p) ? "Invoice amount does not match" : null }).ToArray(),
    };

    // ----- round robin -----

    /// <summary>2026-12-29 (the user's rule 24: "It is as per admin setting. If I have copied or entered an email for BCC, it will go."):
    /// a claim mail is blind-copied to the Admin's "Copy of benefit claim mails"; the other mails' copy address is not used for it.</summary>
    [Theory]
    [InlineData("claims@zed.test; accounts@zed.test")]
    [InlineData(null)]
    public async Task A_claim_mail_is_copied_to_the_addresses_the_Admin_entered(string? copy)
    {
        _host.Sql.Queries["SELECT SettingKey, SettingValue FROM dbo.V4Settings"] = _ => new[] { (global::Zed.Core.Email.EmailAddresses.ClaimCopy, copy), (global::Zed.Core.Email.EmailAddresses.RegistrationCc, "office@zed.test") }
            .Where(s => s.Item2 is not null).Select(s => new global::Zed.Core.Data.PortalSettings.SettingRow(s.Item1, s.Item2!));
        await AllotAsync();
        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("agency1@x.test", mail.To);
        Assert.Null(mail.Cc);
        Assert.Equal(copy is null ? null : [copy], mail.Bcc);
    }

    [Fact]
    public async Task Round_robin_takes_the_desktop_agencies_of_the_units_state_and_district_in_turn()
    {
        // Only desktop verification agencies (never an assessment agency or an onsite agency), by state and district, no sector rule.
        Assert.Contains("AgencyKind = 'SchemeDesktop'", SchemeAllotment.CandidatesSql);
        Assert.DoesNotContain("UserNicSectors", SchemeAllotment.CandidatesSql);
        Assert.Equal("AGENCY1", await AllotAsync());
        Assert.Equal(("WithAgency", 1, "RoundRobin"), (Status, (int)_app["VerificationStatus"]!, _app["AllotmentType"]));
        Assert.Equal("agency1@x.test", Assert.Single(_host.Email.Sent).To);

        // After the last round-robin agency (AGENCY1, Id 10) comes AGENCY2 (Id 20, its districts list the unit's; AGENCYX is not ticked).
        At("Submitted");
        _lastRoundRobinAgencyId = 10;
        Assert.Equal("AGENCY2", await AllotAsync());

        // After AGENCY2 the next eligible one is AGENCY6: AGENCY3 is of another state, AGENCY4 of another district (AGENCY5 is onsite only).
        At("Submitted");
        _lastRoundRobinAgencyId = 20;
        Assert.Equal("AGENCY6", await AllotAsync());

        // After the last one it wraps to the first.
        At("Submitted");
        _lastRoundRobinAgencyId = 60;
        Assert.Equal("AGENCY1", await AllotAsync());
    }

    // 2026-12-03 (Ratings): Admin -> Ratings -> Allotment use, incentive. Off (the default): no rating read, the same history line.
    [Fact]
    public async Task With_the_ratings_off_the_round_robin_is_unchanged_and_with_skip_a_low_rated_agency_is_passed_over()
    {
        _host.Sql.Queries[global::Zed.Portal.Features.Ratings.RatingAllotment.LastSql] = _ => [new { EntityId = "AGENCY1", Overall = 1.0m }];
        Assert.Equal("AGENCY1", await AllotAsync());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == global::Zed.Portal.Features.Ratings.RatingAllotment.LastSql);
        Assert.Contains("Scheme application allotted to agency AGENCY1 by round robin", History);
        Assert.DoesNotContain(History, h => h.Contains("Ratings:"));

        // Skip below 3: AGENCY1's turn (rating 1.00) goes to AGENCY2, and the history line says so.
        At("Submitted");
        _host.Sql.Calls.Clear();
        _host.Sql.Queries[global::Zed.Portal.Features.Ratings.RatingAllotment.ModeSql] = _ => ["skip:3.00"];
        Assert.Equal("AGENCY2", await AllotAsync());
        Assert.Contains("Scheme application allotted to agency AGENCY2 by round robin. Ratings: the turn of AGENCY1 (rating 1.00) was skipped (below 3.00); allotted to AGENCY2", History);
    }

    [Fact]
    public async Task Round_robin_skips_agencies_that_returned_the_application_and_waits_when_none_is_left()
    {
        _app["RejectedAgencies"] = "AGENCY1";
        Assert.Equal("AGENCY2", await AllotAsync());

        At("Submitted");
        _app["RejectedAgencies"] = "AGENCY1,AGENCY2,AGENCY6";
        Assert.Null(await AllotAsync());
        Assert.Equal("Submitted", Status);
        Assert.Null(_app["CertificationBodyUserId"]);

        // Only a Submitted application without an agency is allotted.
        At("WithAgency", agency: "AGENCY1");
        Assert.Null(await AllotAsync());
    }

    [Fact]
    public async Task After_submit_the_unit_is_mailed_and_the_application_allotted()
    {
        using (var scope = _host.Services.CreateScope())
            await SchemeServices.Get<SchemeWorkflow>(scope.ServiceProvider).AfterSubmitAsync(900, CancellationToken.None);
        Assert.Equal("WithAgency", Status);
        Assert.Equal("AGENCY1", _app["CertificationBodyUserId"]);
        var mails = _host.Email.Sent.ToList();
        Assert.Contains(mails, m => m.To == "msme@acme.test" && m.Subject.Contains("Test Scheme"));
        Assert.Contains(mails, m => m.To == "agency1@x.test");
        Assert.Contains(History, h => h.Contains("submitted"));
    }

    // ----- Master Admin -----

    [Fact]
    public async Task Master_admin_lists_with_counts_and_allots_an_eligible_agency()
    {
        _host.Sql.Queries[SchemeReview.ListAllSql] = _ =>
        [
            new { Id = 900, ZedId = Zed, SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Submitted", VerificationStatus = 1, UnitName = "Acme", PStateName = "UTTAR PRADESH", SubmittedOn = new DateTime(2026, 11, 18) },
            new { Id = 901, ZedId = "ZEDMSME000021", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Approved", VerificationStatus = 6, UnitName = "Beta", PStateName = "GOA", SubmittedOn = new DateTime(2026, 10, 1) },
            new { Id = 902, ZedId = "ZEDMSME000022", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "Verifying", VerificationStatus = 2, UnitName = "Gamma", PStateName = "UTTAR PRADESH", SubmittedOn = new DateTime(2026, 11, 1) },
        ];
        var admin = await SignIn("MADMIN");
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications?state=UTTAR%20PRADESH");
        Assert.Equal(2, list.GetProperty("rows").GetArrayLength());
        Assert.Equal(1, list.GetProperty("counts").GetProperty("Submitted").GetInt32());
        Assert.Equal(0, list.GetProperty("counts").GetProperty("Paid").GetInt32());
        Assert.Equal("Test Scheme", list.GetProperty("rows")[0].GetProperty("schemeName").GetString());
        list = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications?status=Paid");
        Assert.Equal(901, list.GetProperty("rows")[0].GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/staff/scheme-applications?status=Nope")).StatusCode);

        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900/agencies");
        Assert.Equal(["AGENCY1", "AGENCY2", "AGENCY6"], options.EnumerateArray().Select(o => o.GetProperty("userId").GetString()!).ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/allot", new { agencyUserId = "AGENCY3" })).StatusCode);
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/allot", new { agencyUserId = "AGENCY6" })).EnsureSuccessStatusCode();
        Assert.Equal(("WithAgency", "AGENCY6", "Manual"), (Status, _app["CertificationBodyUserId"], _app["AllotmentType"]));

        // Re-allot while it is with the agency, and (2027-01-02, rule 78) with its officer until the final submission or a correction.
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/allot", new { agencyUserId = "AGENCY2" })).EnsureSuccessStatusCode();
        Assert.Equal("AGENCY2", _app["CertificationBodyUserId"]);
        foreach (var status in new[] { "WithAssessor", "Verifying" })
        {
            At(status, "AGENCY2", "DA1", accepted: status == "Verifying");
            Assert.True((await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900")).GetProperty("actions").GetProperty("allot").GetBoolean());
            (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/allot", new { agencyUserId = "AGENCY1" })).EnsureSuccessStatusCode();
            Assert.Equal(("WithAgency", "AGENCY1", null, null), (Status, _app["CertificationBodyUserId"], _app["FinancialAssessorId"], _app["AssessorAcceptedOn"]));
        }
        Assert.Contains(History, h => h.Contains("re-allotted from agency AGENCY2 (assessor DA1) to AGENCY1"));
    }

    [Fact]
    public async Task The_state_list_follows_the_scheme_and_the_agency_list_the_scheme_and_state()
    {
        // 2026-12-12 (the user: "Only the respective fields should be visible from the above one").
        _host.Sql.Queries[SchemeReview.ListAllSql] = _ =>
        [
            new { Id = 900, ZedId = Zed, SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "WithAgency", VerificationStatus = 2, PStateName = "UTTAR PRADESH", CertificationBodyUserId = "AGENCY1", AgencyName = "Agency One", SubmittedOn = new DateTime(2026, 11, 18) },
            new { Id = 901, ZedId = "ZEDMSME000021", SchemeCode = Code, SchemeLevel = "Bronze", SchemeStatus = "WithAgency", VerificationStatus = 2, PStateName = "GOA", CertificationBodyUserId = "AGENCY2", AgencyName = "Agency Two", SubmittedOn = new DateTime(2026, 10, 1) },
            new { Id = 902, ZedId = "ZEDMSME000022", SchemeCode = "OTHER", SchemeLevel = "Bronze", SchemeStatus = "WithAgency", VerificationStatus = 2, PStateName = "KERALA", CertificationBodyUserId = "AGENCY6", AgencyName = "Agency Six", SubmittedOn = new DateTime(2026, 11, 1) },
        ];
        var admin = await SignIn("MADMIN");
        static string[] Of(JsonElement list, string name, string? field = null) =>
            list.GetProperty(name).EnumerateArray().Select(e => (field is null ? e : e.GetProperty(field)).GetString()!).ToArray();
        var all = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications");
        Assert.Equal(["GOA", "KERALA", "UTTAR PRADESH"], Of(all, "states"));
        Assert.Equal(["AGENCY1", "AGENCY6", "AGENCY2"], Of(all, "agencies", "code"));
        var scheme = await admin.GetFromJsonAsync<JsonElement>($"/api/staff/scheme-applications?scheme={Code}");
        Assert.Equal(["GOA", "UTTAR PRADESH"], Of(scheme, "states"));
        Assert.Equal(["AGENCY1", "AGENCY2"], Of(scheme, "agencies", "code"));
        var goa = await admin.GetFromJsonAsync<JsonElement>($"/api/staff/scheme-applications?scheme={Code}&state=GOA");
        Assert.Equal(["GOA", "UTTAR PRADESH"], Of(goa, "states"));
        Assert.Equal(["AGENCY2"], Of(goa, "agencies", "code"));
        // A state the scheme does not have does not narrow the agencies (the page clears it).
        var kerala = await admin.GetFromJsonAsync<JsonElement>($"/api/staff/scheme-applications?scheme={Code}&state=KERALA");
        Assert.Equal(["AGENCY1", "AGENCY2"], Of(kerala, "agencies", "code"));
    }

    private static string FaAnswers(string certificate, string bill, string date, string amount) => new FormAnswers
    {
        Sections = new()
        {
            ["certificate"] = [new FormItem { Saved = true, Values = new() { ["certificate_no"] = certificate } }],
            ["expenditure"] = [new FormItem { Saved = true, Values = new() { ["invoice_no"] = bill, ["invoice_date"] = date, ["amount_paid"] = amount } }],
        },
    }.Serialize();

    /// <summary>2026-12-29 (the user, rule 12): everyone who checks the claim sees at the bill number where else that bill was used.</summary>
    [Fact]
    public async Task A_bill_used_in_another_claim_is_shown_at_the_bill_number_to_everyone_who_checks()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        _app["SchemeCode"] = "FA";
        _app["FormAnswers"] = FaAnswers("C-2", " inv-7 ", "2026-12-01", "40000");
        _host.Sql.Queries[BillUses.ClaimsSql] = _ =>
        [
            new { Id = 700, ZedId = Zed, CertificateNo = "C-OLD", InvoiceNo = "INV-7", InvoiceBillDate = "05/12/2025", AmountPaid = "25000" },
            new { Id = 701, ZedId = Zed, CertificateNo = "C-OLD", InvoiceNo = "INV-70", InvoiceBillDate = "05/12/2025", AmountPaid = "1" },
            new { Id = 800, ZedId = Zed, SchemeCode = "FA", FormAnswers = FaAnswers("C-1", "INV-7", "2026-11-05", "40000") },
            new { Id = 801, ZedId = Zed, SchemeCode = Code, FormAnswers = FaAnswers("C-1", "INV-7", "2026-11-05", "40000") }, // another scheme
            new { Id = 900, ZedId = Zed, SchemeCode = "FA", FormAnswers = _app["FormAnswers"] }, // itself
        ];

        foreach (var (user, url) in new[] { ("MADMIN", "scheme-applications"), ("AGENCY1", "scheme-verification/agency"), ("DA1", "scheme-verification/assessor") })
        {
            var d = await (await SignIn(user)).GetFromJsonAsync<JsonElement>($"/api/staff/{url}/900");
            var fields = d.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray())
                .SelectMany(i => i.GetProperty("fields").EnumerateArray()).ToList();
            var withUses = Assert.Single(fields, f => f.GetProperty("usedIn").ValueKind == JsonValueKind.Array);
            Assert.Equal("invoice_no", withUses.GetProperty("key").GetString());
            var uses = withUses.GetProperty("usedIn").EnumerateArray().Select(u => (u.GetProperty("applicationId").GetInt32(), u.GetProperty("certificateNo").GetString(),
                u.GetProperty("billDate").GetString(), u.GetProperty("amount").GetDecimal())).ToList();
            Assert.Equal([(700, "C-OLD", "05/12/2025", 25000m), (800, "C-1", "2026-11-05", 40000m)], uses);
        }
    }

    /// <summary>2026-12-29 (the user, rule 19): everyone who checks the claim sees the unit's registration day at the two dates.</summary>
    [Fact]
    public async Task The_registration_day_is_shown_at_the_certificate_and_invoice_dates_to_everyone_who_checks()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        _app["SchemeCode"] = "FA";
        _app["FormAnswers"] = FaAnswers("C-2", "INV-7", "2026-12-01", "40000");
        _app["DatesCheckedFrom"] = new DateTime(2026, 1, 5);
        foreach (var (user, url) in new[] { ("MADMIN", "scheme-applications"), ("AGENCY1", "scheme-verification/agency"), ("DA1", "scheme-verification/assessor") })
        {
            var d = await (await SignIn(user)).GetFromJsonAsync<JsonElement>($"/api/staff/{url}/900");
            var fields = d.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray())
                .SelectMany(i => i.GetProperty("fields").EnumerateArray()).ToList();
            Assert.Equal([("issued_on", "2026-01-05"), ("invoice_date", "2026-01-05")],
                fields.Where(f => f.GetProperty("registeredOn").ValueKind == JsonValueKind.String).Select(f => (f.GetProperty("key").GetString()!, f.GetProperty("registeredOn").GetString()!)));
            Assert.StartsWith("2026-01-05", d.GetProperty("application").GetProperty("datesCheckedFrom").GetString());
        }
    }

    [Fact]
    public async Task Without_another_claim_of_the_bill_there_is_no_notice_and_other_schemes_do_not_look()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var admin = await SignIn("MADMIN");
        await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900");
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == BillUses.ClaimsSql);

        _app["SchemeCode"] = "FA";
        _app["FormAnswers"] = FaAnswers("C-2", "INV-7", "2026-12-01", "40000");
        var d = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900");
        Assert.DoesNotContain("\"applicationId\"", d.GetRawText());
    }

    [Fact]
    public async Task Detail_shows_answers_documents_totals_and_serves_only_the_applications_files()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var path = Path.Combine(_host.StorageRoot, "mobileapi", "Photos", Zed, "Schemes", "20261120101010000aabbccdd.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, "%PDF-1.4\n"u8.ToArray());
        await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(path)!, "20261120101010000aabbcc99.pdf"), "%PDF-1.4\n"u8.ToArray());

        var admin = await SignIn("MADMIN");
        var d = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900");
        Assert.Equal("Test Scheme", d.GetProperty("application").GetProperty("schemeName").GetString());
        var items = d.GetProperty("sections")[0].GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var invoice = items[0].GetProperty("fields").EnumerateArray().First(f => f.GetProperty("key").GetString() == "invoice");
        Assert.Equal("items/0/invoice", invoice.GetProperty("path").GetString());
        var url = invoice.GetProperty("files")[0].GetProperty("url").GetString()!;
        Assert.Equal(70000m, d.GetProperty("totals").GetProperty("claimed").GetDecimal());
        Assert.Equal(50000m, d.GetProperty("totals").GetProperty("eligible").GetDecimal());
        // A field without checks has no path.
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("fields").EnumerateArray().First(f => f.GetProperty("key").GetString() == "note").GetProperty("path").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(url)).StatusCode);
        // A file of the unit's folder that the application does not list is not served.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/staff/scheme-applications/900/files/20261120101010000aabbcc99.pdf")).StatusCode);

        // The assessor of another application, and another agency, do not see it.
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("DA2")).GetAsync("/api/staff/scheme-verification/assessor/900")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("AGENCY2")).GetAsync("/api/staff/scheme-verification/agency/900")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("DA1")).GetAsync("/api/staff/scheme-verification/assessor/900/files/20261120101010000aabbccdd.pdf")).StatusCode);
    }

    // ----- agency -----

    [Fact]
    public async Task Agency_rejection_with_an_auto_reason_reallots_by_round_robin()
    {
        At("WithAgency", agency: "AGENCY1");
        var agency = await SignIn("AGENCY1");
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/reject", new { reasonId = "nope" })).StatusCode);
        var r = await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/reject", new { reasonId = "conflict", remarks = "Our consultant advised them" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("another agency", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(("WithAgency", "AGENCY2", "RoundRobin"), (Status, _app["CertificationBodyUserId"], _app["AllotmentType"]));
        Assert.Equal("AGENCY1", _app["RejectedAgencies"]);
        Assert.Contains("Conflict of interest", _app["ReasonForRejectionAgency"]?.ToString());
        // AGENCY1 no longer has it.
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync("/api/staff/scheme-verification/agency/900")).StatusCode);
    }

    [Fact]
    public async Task Agency_rejection_with_an_auto_reason_goes_to_the_master_admin_when_auto_allot_is_off()
    {
        _autoAllot = false;
        At("WithAgency", agency: "AGENCY1");
        var r = await (await SignIn("AGENCY1")).PostAsJsonAsync("/api/staff/scheme-verification/agency/900/reject", new { reasonId = "conflict" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("ZED team", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(("Submitted", (object?)null, (object?)"AGENCY1"), (Status, _app["CertificationBodyUserId"], _app["RejectedAgencies"]));
        Assert.Contains(_host.Email.Sent, m => m.Subject.StartsWith("Application waiting for allotment (Desktop verification)")
            && m.HtmlBody.Contains("Automatic allotment is off"));
    }

    [Fact]
    public async Task Agency_rejection_with_a_master_admin_reason_returns_it_to_the_master_admin()
    {
        At("WithAgency", agency: "AGENCY1");
        var agency = await SignIn("AGENCY1");
        var r = await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/reject", new { reasonId = "other" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("ZED team", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal("Submitted", Status);
        Assert.Null(_app["CertificationBodyUserId"]);
        Assert.Equal("AGENCY1", _app["RejectedAgencies"]);
        // The ZED team inbox is told it waits for the Master Admin's allotment (its own Incentive mail).
        Assert.Contains(_host.Email.Sent, m => m.Subject.StartsWith("Application waiting for allotment (Desktop verification)") && m.HtmlBody.Contains("Rejected by agency AGENCY1"));
    }

    [Fact]
    public async Task Agency_accepts_with_one_of_its_assessors_ticked_for_the_scheme()
    {
        At("WithAgency", agency: "AGENCY1");
        var agency = await SignIn("AGENCY1");
        var options = await agency.GetFromJsonAsync<JsonElement>("/api/staff/scheme-verification/agency/900/assessors");
        Assert.Equal("DA1", Assert.Single(options.EnumerateArray()).GetProperty("userId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/accept", new { assessorUserId = "DA9" })).StatusCode);
        (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/accept", new { assessorUserId = "DA1" })).EnsureSuccessStatusCode();
        Assert.Equal(("WithAssessor", "DA1", 2), (Status, _app["FinancialAssessorId"], (int)_app["VerificationStatus"]!));
        Assert.Contains(_host.Email.Sent, m => m.To == "da1@x.test");
        // Twice, or to the officer who has it: refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/accept", new { assessorUserId = "DA1" })).StatusCode);
    }

    /// <summary>2027-01-02 (rule 78, the user): "Agency can remove and allocate to any … till the final submission or clarification required."</summary>
    [Fact]
    public async Task Agency_gives_the_claim_to_another_officer_until_the_final_submission_or_a_correction()
    {
        _host.Sql.Queries[SchemeAgencyController.AssessorsSql] = _ => new[] { "DA1", "DA2" }.Select((id, i) => (object)new
            { Id = (long)i, UserId = id, UserName = id + " name", SchemeVerification = $"{Code}:D", CreatedBy = "AGENCY1" });
        const string Url = "/api/staff/scheme-verification/agency/900";
        var marked = FieldCheck.Serialize(new Dictionary<string, FieldCheck> { ["items/0/amount"] = new("Yes", null, 0, "DA1", DateTime.Now) });
        _app["FormChecks"] = marked;
        var agency = await SignIn("AGENCY1");
        foreach (var (status, accepted) in new[] { ("WithAssessor", false), ("Verifying", true) })
        {
            At(status, "AGENCY1", "DA1", accepted);
            Assert.True((await agency.GetFromJsonAsync<JsonElement>(Url)).GetProperty("actions").GetProperty("desktopAssessor").GetBoolean());
            Assert.Equal("DA2", Assert.Single((await agency.GetFromJsonAsync<JsonElement>(Url + "/assessors")).EnumerateArray()).GetProperty("userId").GetString());
            Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync(Url + "/accept", new { assessorUserId = "DA1" })).StatusCode);
            (await agency.PostAsJsonAsync(Url + "/accept", new { assessorUserId = "DA2" })).EnsureSuccessStatusCode();
            // The new officer accepts it first; what is checked stays.
            Assert.Equal(("WithAssessor", "DA2", null, "AGENCY1"), (Status, _app["FinancialAssessorId"], _app["AssessorAcceptedOn"], _app["CertificationBodyUserId"]));
            Assert.Equal("DA1", Checks["items/0/amount"].By);
        }
        Assert.Contains(_host.Email.Sent, m => m.To == "da2@x.test");
        Assert.Contains(History, h => h == "Scheme application re-allotted from assessor DA1 to DA2 by agency AGENCY1");
        // The officer before no longer opens it; the new one does.
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("DA1")).GetAsync("/api/staff/scheme-verification/assessor/900")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await SignIn("DA2")).GetAsync("/api/staff/scheme-verification/assessor/900")).StatusCode);

        var (admin, saves) = (await SignIn("MADMIN"), Saves);
        foreach (var closed in new[] { "Correction", "Qc", "Approved", "Paid", "Rejected", "OnHold" })
        {
            At(closed, "AGENCY1", "DA1", true);
            Assert.False((await agency.GetFromJsonAsync<JsonElement>(Url)).GetProperty("actions").GetProperty("desktopAssessor").GetBoolean());
            Assert.Equal(HttpStatusCode.BadRequest, (await agency.PostAsJsonAsync(Url + "/accept", new { assessorUserId = "DA2" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/allot", new { agencyUserId = "AGENCY2" })).StatusCode);
        }
        Assert.Equal(saves, Saves);
    }

    // ----- assessor -----

    [Fact]
    public async Task Assessor_checks_and_sends_for_correction_with_a_due_date_while_rounds_are_left()
    {
        At("WithAssessor", "AGENCY1", "DA1");
        var da = await SignIn("DA1");
        // Not before accepting.
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks", CheckAll())).StatusCode);
        (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/accept", new { })).EnsureSuccessStatusCode();
        Assert.Equal("Verifying", Status);
        Assert.NotNull(_app["AssessorAcceptedOn"]);

        Assert.Equal(HttpStatusCode.BadRequest, (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = "items/0/note", status = "Yes", remarks = (string?)null } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = "items/1/amount", status = "No", remarks = (string?)null } } })).StatusCode);
        // 2026-12-25 (assessor audit): a remark the reason column would keep as "?".
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = "items/1/amount", status = "No", remarks = "\u0930\u0935\u093f" } } })).StatusCode);

        (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks", CheckAll())).EnsureSuccessStatusCode();
        // Correction needs at least one Not valid.
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "correction" })).StatusCode);

        (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = "items/1/amount", status = "No", remarks = "Invoice amount does not match" } } })).EnsureSuccessStatusCode();
        Assert.Equal(("Yes", "No"), (Checks["items/0/amount"].Status, Checks["items/1/amount"].Status));
        var detail = await da.GetFromJsonAsync<JsonElement>("/api/staff/scheme-verification/assessor/900");
        Assert.Equal(40000m, detail.GetProperty("totals").GetProperty("verified").GetDecimal());
        Assert.True(detail.GetProperty("actions").GetProperty("correction").GetBoolean());
        Assert.False(detail.GetProperty("actions").GetProperty("recommend").GetBoolean());

        (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "correction" })).EnsureSuccessStatusCode();
        Assert.Equal(("Correction", 1, DateTime.Today.AddDays(30)), (Status, (int)_app["CorrectionRound"]!, (DateTime)_app["CorrectionDueOn"]!));
        var mail = Assert.Single(_host.Email.Sent, m => m.To == "msme@acme.test");
        Assert.Contains("Invoice amount does not match", mail.HtmlBody);
        Assert.Contains("round 1 of 2", mail.HtmlBody);

    }

    [Fact]
    public async Task Correction_with_no_round_left_rejects_the_application_automatically()
    {
        // The unit answered the last round (2 of 2) and an amount is still not valid.
        _app["CorrectionRound"] = 2;
        _app["FormChecks"] = FieldCheck.Serialize(AllPaths.ToDictionary(p => p,
            p => p == "items/1/amount" ? new FieldCheck("No", "Invoice amount does not match", 2, "DA1", DateTime.Now) : new FieldCheck("Yes", null, 2, "DA1", DateTime.Now)));
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var da = await SignIn("DA1");
        // The page is told before the click that Correction now rejects.
        var actions = (await da.GetFromJsonAsync<JsonElement>("/api/staff/scheme-verification/assessor/900")).GetProperty("actions");
        Assert.True(actions.GetProperty("correction").GetBoolean());
        Assert.True(actions.GetProperty("correctionRejects").GetBoolean());
        Assert.Equal(0, actions.GetProperty("roundsLeft").GetInt32());

        var r = await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "correction" });
        r.EnsureSuccessStatusCode();
        Assert.Contains("rejected", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(("Rejected", 5, 2), (Status, (int)_app["VerificationStatus"]!, (int)_app["CorrectionRound"]!));
        var reason = _app["ReasonForRejection"]?.ToString() ?? "";
        Assert.StartsWith(SchemeAssessorController.LastRoundReason, reason);
        Assert.Contains("Amount: Invoice amount does not match", reason);
        Assert.NotNull(_app["DecidedOn"]);
        // The unit gets the rejected mail (it may apply again).
        var mail = Assert.Single(_host.Email.Sent, m => m.To == "msme@acme.test");
        Assert.Contains(SchemeAssessorController.LastRoundReason, mail.HtmlBody);
        Assert.Contains(History, h => h.Contains("rejected automatically"));
    }

    [Fact]
    public async Task Bank_account_details_are_checkable_when_the_bank_block_is_on()
    {
        var answers = FormAnswers.Parse(Answers(1, 2));
        Assert.Contains(AccountPath, SchemeReview.CheckablesOf(Definition, answers).Select(c => c.Path));
        var noBank = Definition with { Form = Definition.Form with { Blocks = new SchemeBlocks { BankAccount = false } } };
        Assert.DoesNotContain(AccountPath, SchemeReview.CheckablesOf(noBank, answers).Select(c => c.Path));

        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var da = await SignIn("DA1");
        var d = await da.GetFromJsonAsync<JsonElement>("/api/staff/scheme-verification/assessor/900");
        var bank = d.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("key").GetString() == "_bank");
        var account = bank.GetProperty("items")[0].GetProperty("fields")[0];
        Assert.Equal((AccountPath, "123456789012, SBIN0001234, SBI, Kanpur"), (account.GetProperty("path").GetString(), account.GetProperty("value").GetString()));

        // Not valid with a remark: the unit corrects it in the next round.
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = AccountPath, status = "No", remarks = (string?)null } } })).StatusCode);
        (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks",
            new { checks = new[] { new { path = AccountPath, status = "No", remarks = (string?)"IFSC does not match the cheque" } } })).EnsureSuccessStatusCode();
        Assert.Equal(("No", "IFSC does not match the cheque"), (Checks[AccountPath].Status, Checks[AccountPath].Remarks));
        (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "correction" })).EnsureSuccessStatusCode();
        Assert.Equal("Correction", Status);
        Assert.Contains("IFSC does not match the cheque", Assert.Single(_host.Email.Sent, m => m.To == "msme@acme.test").HtmlBody);
    }

    [Fact]
    public async Task Assessor_rejects_with_a_reason_and_the_unit_is_told()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var da = await SignIn("DA1");
        Assert.Equal(HttpStatusCode.BadRequest, (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "reject" })).StatusCode);
        (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "reject", reason = "Invoices are not genuine", checklist = OfficerTicks })).EnsureSuccessStatusCode();
        Assert.Equal(("Rejected", 5, "Invoices are not genuine"), (Status, (int)_app["VerificationStatus"]!, _app["ReasonForRejection"]));
        Assert.NotNull(_app["DecidedOn"]);
        Assert.Contains("Invoices are not genuine", Assert.Single(_host.Email.Sent).HtmlBody);
    }

    [Theory]
    [InlineData(40000, 30000, "50000.00")] // 75% of 70,000 = 52,500, capped at 50,000
    [InlineData(20000, 10000.50, "22500.00")] // 75% of 30,000 (whole rupees)
    public async Task Recommend_needs_every_check_valid_and_computes_the_eligible_amount(decimal a1, decimal a2, string eligible)
    {
        _app["FormAnswers"] = Answers(a1, a2);
        // 2026-12-29: the Admin changed the share, the maximum and the special category extra after it was submitted: it keeps its own.
        _grading = new() { Mode = SchemeRules.ByLevel, Rows = [new("Bronze", 90, 900000)], CategoryAdditional = [new(1, 10), new(2, 10)] };
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var da = await SignIn("DA1");
        (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks", new { checks = new[] { new { path = "items/0/amount", status = "Yes", remarks = (string?)null } } })).EnsureSuccessStatusCode();
        var r = await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("6 left", await r.ProblemTitle());

        (await da.PutAsJsonAsync("/api/staff/scheme-verification/assessor/900/checks", CheckAll())).EnsureSuccessStatusCode();
        (await da.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend", checklist = OfficerTicks })).EnsureSuccessStatusCode();
        Assert.Equal(("Qc", 3, eligible), (Status, (int)_app["VerificationStatus"]!, _app["EligibleAmount"]));
    }

    [Fact]
    public async Task Agency_qc_approves_up_to_the_eligible_amount_or_sends_it_back()
    {
        _app["FormChecks"] = FieldCheck.Serialize(AllPaths.ToDictionary(p => p, _ => new FieldCheck("Yes", null, 0, "DA1", DateTime.Now)));
        At("Qc", "AGENCY1", "DA1", accepted: true);
        var agency = await SignIn("AGENCY1");
        var r = await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 50000.01m });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("50000.00", await r.ProblemTitle());

        (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/back", new { remarks = "Check the second invoice" })).EnsureSuccessStatusCode();
        Assert.Equal("Verifying", Status);
        Assert.Contains("Check the second invoice", _app["ReasonForRejectionAgency"]?.ToString());
        Assert.Contains(_host.Email.Sent, m => m.To == "da1@x.test" && m.Subject.StartsWith("Sent back from QC") && m.HtmlBody.Contains("Check the second invoice"));

        At("Qc", "AGENCY1", "DA1", accepted: true);
        // 2026-12-09: the agency's quality check checklist (Desktop: the onsite item is not asked).
        r = await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 45000m, checklist = QcTicks });
        // 2027-01-02 (the user, rule 88): a lower amount needs the agency's remark.
        Assert.StartsWith("Please enter the remarks: the approved amount is lower than the eligible amount of Rs. 50000.00", await r.ProblemTitle());
        Assert.Equal("Qc", Status);
        r = await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 45000m, remarks = "Transport is not covered" });
        Assert.Equal("Please tick all 2 checklist items before you submit (2 not ticked).", await r.ProblemTitle());
        Assert.Equal("Qc", Status);
        (await agency.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 45000m, checklist = QcTicks, remarks = " Transport is not covered " })).EnsureSuccessStatusCode();
        Assert.Equal("Approved Rs. 45000.00 against the eligible Rs. 50000.00: Transport is not covered", _app["ReasonForRejectionAgency"]);
        Assert.Contains(History, h => h.EndsWith("Rs. 45000.00 (eligible Rs. 50000.00): Transport is not covered"));
        Assert.Contains(History, h => h.StartsWith("Incentive agency quality check checklist (Desktop) ticked by AGENCY1: 1. I have reviewed") && !h.Contains("onsite visit's photos"));
        Assert.Equal(("Approved", 4, 45000m, "50000.00"), (Status, (int)_app["VerificationStatus"]!, (decimal)_app["ApprovedAmount"]!, _app["EligibleAmount"]));
        Assert.Contains(_host.Email.Sent, m => m.To == "msme@acme.test" && m.HtmlBody.Contains("45000.00"));
    }

    // ----- sweep -----

    private async Task<SchemeSweep.Result> SweepAsync()
    {
        using var scope = _host.Services.CreateScope();
        return await SchemeServices.Get<SchemeSweep>(scope.ServiceProvider).RunAsync(CancellationToken.None);
    }

    /// <summary>The application on hold, as the sweep of before 2026-12-29 stored it (or with another reason).</summary>
    private void Held(string reason)
    {
        _app["SchemeStatus"] = "OnHold";
        _app["VerificationStatus"] = SchemeApplications.VerificationStatus("OnHold");
        _app["HoldReason"] = reason;
        _onHold.Clear();
        _onHold.Add(new Dictionary<string, object?>(_app));
    }

    [Fact]
    public async Task Sweep_rejects_a_late_correction()
    {
        At("Correction", "AGENCY1", "DA1", accepted: true);
        _app["CorrectionDueOn"] = DateTime.Today.AddDays(-1);
        _overdue.Add(new Dictionary<string, object?>(_app));
        Assert.Equal(new SchemeSweep.Result(1, 0), await SweepAsync());
        Assert.Equal(("Rejected", 5, SchemeSweep.LateReason), (Status, (int)_app["VerificationStatus"]!, _app["ReasonForRejection"]));
        Assert.Contains(_host.Email.Sent, m => m.To == "msme@acme.test" && m.HtmlBody.Contains(SchemeSweep.LateReason));
    }

    /// <summary>2026-12-29 (the user: "after that the certificate is suspended or withdrawn, do not stop the process").</summary>
    [Fact]
    public async Task Sweep_reads_no_certificate_and_holds_nothing()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        Assert.Equal(new SchemeSweep.Result(0, 0), await SweepAsync());
        Assert.Equal(("Verifying", 0), (Status, Saves));
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("CertificationPhase"));
    }

    [Theory]
    [InlineData("SUSPENDED", "Verifying", "Verifying")]
    [InlineData("WITHDRAWN", "Qc", "Qc")]
    [InlineData("SUSPENDED", "Correction", "Correction")]
    [InlineData("WITHDRAWN", "WithAgency", "WithAgency")]
    [InlineData("WITHDRAWN", "Approved", "Approved")]
    public async Task Sweep_lets_an_application_held_for_its_certificate_go_on_where_it_was(string phase, string was, string now)
    {
        At(was, "AGENCY1", "DA1", accepted: true);
        _app["ApprovedAmount"] = 45000m;
        _app["CorrectionDueOn"] = was == "Correction" ? DateTime.Today.AddDays(-40) : null;
        Held($"Certificate B-1/26 {phase} (was {was})");
        Assert.Equal(new SchemeSweep.Result(0, 1), await SweepAsync());
        Assert.Equal((now, SchemeApplications.VerificationStatus(now)), (Status, (int)_app["VerificationStatus"]!));
        Assert.Equal(("AGENCY1", "DA1"), (_app["CertificationBodyUserId"], _app["FinancialAssessorId"]));
        Assert.Equal($"Resumed: Certificate B-1/26 {phase} (was {was})", _app["HoldReason"]);
        // The days on hold are not the unit's: a correction gets its full time again.
        if (was == "Correction") Assert.True((DateTime)_app["CorrectionDueOn"]! > DateTime.Today);
        Assert.Contains(History, h => h.StartsWith($"Scheme application resumed ({now}) by the system"));
        Assert.Contains(_host.Email.Sent, m => m.To == "msme@acme.test" && m.Subject.StartsWith("Application resumed"));
        // Once only.
        _onHold.Clear();
        Assert.Equal(new SchemeSweep.Result(0, 0), await SweepAsync());
        Assert.Equal(now, Status);
    }

    [Theory]
    [InlineData("Bank details under check (was Verifying)")]
    [InlineData("Certificate copy not readable")]
    [InlineData("Certificate B-1 under dispute (was Qc)")]
    public async Task Sweep_leaves_an_application_on_hold_for_another_reason(string reason)
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        Held(reason);
        Assert.Equal(new SchemeSweep.Result(0, 0), await SweepAsync());
        Assert.Equal(("OnHold", reason), (Status, _app["HoldReason"]));
        Assert.False(SchemeSweep.IsCertificateHold(reason));
    }

    [Fact]
    public async Task Master_admin_resumes_an_application_on_hold_where_it_was()
    {
        At("Approved", "AGENCY1", "DA1", accepted: true);
        _app["ApprovedAmount"] = 45000m;
        Held("Bank details under check (was Approved)");
        var admin = await SignIn("MADMIN");
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/resume", new { })).EnsureSuccessStatusCode();
        Assert.Equal(("Approved", 4, 45000m), (Status, (int)_app["VerificationStatus"]!, (decimal)_app["ApprovedAmount"]!));
        Assert.Contains(History, h => h.StartsWith("Scheme application resumed (Approved) by MADMIN"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/resume", new { })).StatusCode);
    }

    /// <summary>2027-01-02 (rule 92, the user): at any step until the agency approves it, with a reason; the unit is mailed once.</summary>
    [Theory]
    [InlineData("Submitted")]
    [InlineData("WithAgency")]
    [InlineData("WithAssessor")]
    [InlineData("Verifying")]
    [InlineData("Correction")]
    [InlineData("OnsiteAllot")]
    [InlineData("OnsiteWithAgency")]
    [InlineData("OnsiteWithAssessor")]
    [InlineData("OnsiteVisit")]
    [InlineData("Qc")]
    public async Task Master_admin_rejects_an_application_until_it_is_approved(string status)
    {
        At(status, "AGENCY1", "DA1", accepted: true);
        var admin = await SignIn("MADMIN");
        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900")).GetProperty("actions").GetProperty("adminReject").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = " " })).StatusCode);
        Assert.Equal(status, Status);
        var mails = _host.Email.Sent.Count;
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "The certificate is fake" })).EnsureSuccessStatusCode();
        Assert.Equal(("Rejected", 5, "The certificate is fake"), (Status, (int)_app["VerificationStatus"]!, _app["ReasonForRejection"]));
        Assert.Contains(History, h => h == $"Scheme application rejected by MADMIN (was {status}): The certificate is fake");
        Assert.Equal(mails + 1, _host.Email.Sent.Count);
        Assert.Contains(_host.Sql.Calls, c => c.Name == SchemeSweep.OnsiteNotifiedSql);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "Again" })).StatusCode);
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("Paid")]
    public async Task Master_admin_cannot_reject_an_approved_application(string status)
    {
        At(status, "AGENCY1", "DA1", accepted: true);
        var admin = await SignIn("MADMIN");
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900")).GetProperty("actions").GetProperty("adminReject").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "The certificate is fake" })).StatusCode);
        Assert.Equal(status, Status);
    }

    [Fact]
    public async Task An_agency_cannot_use_the_master_admins_reject()
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var agency = await SignIn("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "The certificate is fake" })).StatusCode);
        Assert.Equal("Verifying", Status);
    }

    [Fact]
    public async Task Master_admin_rejects_an_application_on_hold()
    {
        At("OnHold", "AGENCY1", "DA1", accepted: true);
        _app["HoldReason"] = "Certificate B-1 WITHDRAWN (was Qc)";
        var admin = await SignIn("MADMIN");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "" })).StatusCode);
        (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/reject", new { reason = "Certificate withdrawn" })).EnsureSuccessStatusCode();
        Assert.Equal(("Rejected", "Certificate withdrawn"), (Status, _app["ReasonForRejection"]));
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/staff/scheme-applications/900/resume", new { })).StatusCode);
    }

    // ----- users' scheme ticks -----

    [Fact]
    public async Task Normal_assessment_agencies_cannot_be_ticked_and_are_not_eligible()
    {
        // The round robin and the manual list read desktop verification agencies only (the SQL), whatever ticks an assessment agency has.
        Assert.DoesNotContain("AgencyKind IS NULL", SchemeAllotment.CandidatesSql);
        var admin = await SignIn("MADMIN");
        var t = await admin.GetFromJsonAsync<JsonElement>("/api/staff/users/agencies/AGENCYNOFV/schemes");
        Assert.False(t.GetProperty("schemes")[0].GetProperty("canDesktop").GetBoolean());
        Assert.False(t.GetProperty("schemes")[0].GetProperty("canOnsite").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/users/agencies/AGENCYNOFV/schemes",
            new { ticks = new[] { new { code = Code, desktop = true, onsite = false } } })).StatusCode);
        var options = await admin.GetFromJsonAsync<JsonElement>("/api/staff/scheme-applications/900/agencies");
        Assert.DoesNotContain("AGENCYNOFV", options.EnumerateArray().Select(o => o.GetProperty("userId").GetString()));
    }

    [Fact]
    public async Task Ticks_master_admin_sets_an_agencys_and_the_agency_its_assessors_within_its_own()
    {
        var admin = await SignIn("MADMIN");
        var t = await admin.GetFromJsonAsync<JsonElement>("/api/staff/users/agencies/AGENCY1/schemes");
        Assert.True(t.GetProperty("schemes")[0].GetProperty("desktop").GetBoolean());
        // A desktop verification agency verifies at the desktop only (onsite is for the onsite verification agencies).
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/staff/users/agencies/AGENCY2/schemes", new { ticks = new[] { new { code = Code, desktop = true, onsite = true } } })).StatusCode);
        (await admin.PutAsJsonAsync("/api/staff/users/agencies/AGENCY2/schemes", new { ticks = new[] { new { code = Code, desktop = true, onsite = false } } })).EnsureSuccessStatusCode();
        var save = _host.Sql.Calls.Last(c => c.Name == SchemeTicksController.SaveSql);
        Assert.Equal(($"{Code}:D", "2"), (FakeSql.Arg(save.Args, "Value"), FakeSql.Arg(save.Args, "RoleId")));

        var agency = await SignIn("AGENCY1");
        // AGENCY1 is ticked Desktop only: its assessor cannot be ticked Onsite.
        Assert.Equal(HttpStatusCode.BadRequest, (await agency.PutAsJsonAsync("/api/staff/users/assessors/DA1/schemes", new { ticks = new[] { new { code = Code, desktop = true, onsite = true } } })).StatusCode);
        (await agency.PutAsJsonAsync("/api/staff/users/assessors/DA1/schemes", new { ticks = new[] { new { code = Code, desktop = true, onsite = false } } })).EnsureSuccessStatusCode();
        save = _host.Sql.Calls.Last(c => c.Name == SchemeTicksController.SaveSql);
        Assert.Equal(($"{Code}:D", "3"), (FakeSql.Arg(save.Args, "Value"), FakeSql.Arg(save.Args, "RoleId")));
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.PutAsJsonAsync("/api/staff/users/agencies/AGENCY1/schemes", new { ticks = Array.Empty<object>() })).StatusCode);
        // Not another agency's assessor.
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("AGENCY2")).GetAsync("/api/staff/users/assessors/DA1/schemes")).StatusCode);
    }

    [Fact]
    public void Ticks_replace_only_the_schemes_sent()
    {
        Assert.Equal("A:D,B:O", SchemeTicks.Replace("A:D,B:D", ["B"], ["B:O"]));
        Assert.Null(SchemeTicks.Replace("A:D", ["A"], []));
        Assert.True(SchemeTicks.Has("x:d, TU_DIRECT:O", "TU_DIRECT", SchemeTicks.Onsite));
        Assert.False(SchemeTicks.Has("TU_DIRECTX:D", "TU_DIRECT", SchemeTicks.Desktop));
    }

    // ----- FA list, roles -----

    [Fact]
    public async Task Financial_assistance_lists_leave_scheme_rows_out()
    {
        _host.Sql.Procs["SP_FINANCIAL_ASSISTANCE_GET_LIST"] = _ => FakeSql.Sets(
            [new { Id = 1, ZedId = "ZEDMSME000001", CertificationType = "Bronze" }, new { Id = 900, ZedId = Zed, CertificationType = Code, SchemeCode = Code }],
            [new { New = 2, InProgress = 1, Qc = 0, Approved = 3, Rejected = 0 }]);
        _host.Sql.Queries[FinancialAssistanceController.SchemeCountsSql] = _ => [new { VerificationStatus = (int?)1, Cnt = 1 }, new { VerificationStatus = (int?)6, Cnt = 1 }];
        var admin = await SignIn("MADMIN");
        var json = await admin.GetFromJsonAsync<JsonElement>("/api/staff/schemes/fa/submissions?status=1");
        Assert.Equal("ZEDMSME000001", Assert.Single(json.GetProperty("rows").EnumerateArray()).GetProperty("ZedId").GetString());
        Assert.Equal(1, json.GetProperty("counts").GetProperty("New").GetInt32());
        Assert.Equal(2, json.GetProperty("counts").GetProperty("Approved").GetInt32());
    }

    [Fact]
    public async Task Each_role_reaches_only_its_own_endpoints()
    {
        var anonymous = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/staff/scheme-applications")).StatusCode);

        var agency = await SignIn("AGENCY1");
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/scheme-applications")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agency.GetAsync("/api/staff/scheme-verification/assessor")).StatusCode);
        var da = await SignIn("DA1");
        Assert.Equal(HttpStatusCode.Forbidden, (await da.PostAsJsonAsync("/api/staff/scheme-verification/agency/900/approve", new { amount = 1 })).StatusCode);
        var admin = await SignIn("MADMIN");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/staff/scheme-verification/assessor/900/decision", new { decision = "recommend" })).StatusCode);
        foreach (var other in new[] { "SC_UP", "ADMIN1" })
        {
            var c = await SignIn(other);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/staff/scheme-applications")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/staff/scheme-verification/agency")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/staff/scheme-verification/assessor")).StatusCode);
        }
        Assert.Equal(0, Saves);
    }

    // ----- 2026-12-30: old-versus-new rule 50, a document is marked only once its assessor opened it -----

    private const string Certificate = "certificate/0/certificate_copy";
    private const string Invoice = "expenditure/0/invoice_copy";
    private const string CertificateFile = "20261220101010000aabbcc10.pdf";
    private const string InvoiceFile = "20261220101010000aabbcc11.pdf";
    private const string AssessorUrl = "/api/staff/scheme-verification/assessor/900";

    /// <summary>A Financial Assistance claim being verified by DA1; sent after the rule unless <paramref name="earlier"/>.</summary>
    private void FaClaim(bool earlier = false, string certificateFile = CertificateFile)
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        _app["SchemeCode"] = "FA";
        _app["FormAnswers"] = FaDocuments(certificateFile);
        _app["DocumentRule"] = earlier ? null : ClaimDocumentRule.For(SchemeTemplates.FinancialAssistance("FA").Form);
        // The statement of the opening, as the database does it (OpenedSql; on a real database: SchemeDocumentRuleDbTests).
        _host.Sql.Procs[SchemeApplications.OpenedSql] = args =>
        {
            if (ClaimDocumentRule.Parse(_app["DocumentRule"] as string) is { } rule && _app["FinancialAssessorId"]?.ToString() == FakeSql.Arg(args, "UserId"))
                _app["DocumentRule"] = JsonSerializer.Serialize(rule with { Opened = [.. rule.Opened, JsonSerializer.Deserialize<DocumentOpened>(FakeSql.Arg(args, "Entry")!, SchemeRules.Json)!] }, SchemeRules.Json);
            return FakeSql.Sets();
        };
        var folder = Path.Combine(_host.StorageRoot, "mobileapi", "Photos", Zed, "Schemes");
        Directory.CreateDirectory(folder);
        foreach (var f in new[] { certificateFile, InvoiceFile }) File.WriteAllText(Path.Combine(folder, f), "%PDF-1.4 test");
    }

    private static string FaDocuments(string certificateFile) => new FormAnswers
    {
        Sections = new()
        {
            ["certificate"] = [new FormItem { Saved = true, Values = new() { ["certificate_no"] = "C-1", ["certificate_copy"] = $"[\"{certificateFile}\"]" } }],
            ["expenditure"] = [new FormItem { Saved = true, Values = new() { ["invoice_no"] = "INV-1", ["amount_paid"] = "40000", ["invoice_copy"] = $"[\"{InvoiceFile}\"]" } }],
        },
    }.Serialize();

    private static Task<HttpResponseMessage> Mark(HttpClient da, string path, string status = "Yes", string? remarks = null, string? source = null, params string[] screenshots) =>
        da.PutAsJsonAsync(AssessorUrl + "/checks", new { checks = new[] { new { path, status, remarks, source, screenshots } } });

    private static async Task<HttpResponseMessage> Shot(HttpClient da, string path, byte[] content, string name = "shot.png")
    {
        using var form = new MultipartFormDataContent { { new StringContent(path), "path" }, { new ByteArrayContent(content), "file", name } };
        return await da.PostAsync(AssessorUrl + "/screenshots", form);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static async Task Refused(HttpResponseMessage r, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(message, await r.ProblemTitle());
    }

    [Fact]
    public async Task A_document_is_marked_only_after_this_assessor_opened_it()
    {
        FaClaim();
        var da = await SignIn("DA1");
        foreach (var status in new[] { "Yes", "No" })
            await Refused(await Mark(da, Invoice, status, status == "No" ? "Not legible" : null), SchemeAssessorController.OpenFirst);
        // An answer that is not a document needs no opening.
        (await Mark(da, "expenditure/0/amount_paid")).EnsureSuccessStatusCode();

        // The agency opening it is not the assessor opening it.
        (await (await SignIn("AGENCY1")).GetAsync($"/api/staff/scheme-verification/agency/900/files/{InvoiceFile}")).EnsureSuccessStatusCode();
        await Refused(await Mark(da, Invoice), SchemeAssessorController.OpenFirst);

        (await da.GetAsync($"{AssessorUrl}/files/{InvoiceFile}")).EnsureSuccessStatusCode();
        (await da.GetAsync($"{AssessorUrl}/files/{InvoiceFile}")).EnsureSuccessStatusCode();
        Assert.Equal((InvoiceFile, "DA1"), Assert.Single(ClaimDocumentRule.Parse(_app["DocumentRule"] as string)!.Opened) is var o ? (o.File, o.By) : default);
        (await Mark(da, Invoice, remarks: "Checked with the seller")).EnsureSuccessStatusCode();
        Assert.Equal(("Yes", "Checked with the seller"), (Checks[Invoice].Status, Checks[Invoice].Remarks));
        await Refused(await Mark(da, Certificate, "No", "Not legible"), SchemeAssessorController.OpenFirst);

        // The claim given to another assessor: they open it themselves.
        _app["FinancialAssessorId"] = "DA2";
        var other = await SignIn("DA2");
        await Refused(await Mark(other, Invoice), SchemeAssessorController.OpenFirst);
        Assert.Equal(HttpStatusCode.NotFound, (await Mark(da, Invoice)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await da.GetAsync($"{AssessorUrl}/files/{InvoiceFile}")).StatusCode);
    }

    [Fact]
    public async Task The_certificate_marked_valid_needs_its_source_and_a_screenshot_which_everyone_who_checks_sees()
    {
        FaClaim();
        var da = await SignIn("DA1");
        await Refused(await Shot(da, Certificate, Png), SchemeAssessorController.OpenFirst);
        (await da.GetAsync($"{AssessorUrl}/files/{CertificateFile}")).EnsureSuccessStatusCode();
        (await da.GetAsync($"{AssessorUrl}/files/{InvoiceFile}")).EnsureSuccessStatusCode();

        await Refused(await Mark(da, Certificate), "enter the source of validation");
        await Refused(await Mark(da, Certificate, source: "https://www.bis.gov.in/check?no=C-1"), "upload a screenshot");
        await Refused(await Mark(da, Certificate, source: new string('x', 201), screenshots: "a"), "at most 200");
        // A name that no upload gave, and a document of the unit's.
        await Refused(await Mark(da, Certificate, source: "BIS site", screenshots: CertificateFile), "screenshot was not found");
        await Refused(await Mark(da, Certificate, source: "BIS site", screenshots: "../../x.pdf"), "screenshot was not found");
        // Only a certificate, a PDF / JPG / PNG, under 2 MB.
        await Refused(await Shot(da, Invoice, Png), "to the certificate only");
        await Refused(await Shot(da, Certificate, "MZ not a picture"u8.ToArray()), SchemeAssessorController.BadScreenshot);
        await Refused(await Shot(da, Certificate, [.. Png, .. new byte[2 * 1024 * 1024]]), SchemeAssessorController.BadScreenshot);

        // Not valid asks neither; nor does another document marked valid.
        (await Mark(da, Certificate, "No", "Not legible")).EnsureSuccessStatusCode();
        (await Mark(da, Invoice)).EnsureSuccessStatusCode();

        var name = (await (await Shot(da, Certificate, Png)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "Uploads", "SchemeValidation", "900", name)));
        // Not named by a saved check yet: not served.
        Assert.Equal(HttpStatusCode.NotFound, (await da.GetAsync($"{AssessorUrl}/screenshots/{name}")).StatusCode);
        (await Mark(da, Certificate, source: " https://www.bis.gov.in/check?no=C-1 ", screenshots: name)).EnsureSuccessStatusCode();
        Assert.Equal(("Yes", "https://www.bis.gov.in/check?no=C-1"), (Checks[Certificate].Status, Checks[Certificate].Source));

        foreach (var (user, url) in new[] { ("DA1", AssessorUrl), ("AGENCY1", "/api/staff/scheme-verification/agency/900"), ("MADMIN", "/api/staff/scheme-applications/900") })
        {
            var c = await SignIn(user);
            var d = await c.GetFromJsonAsync<JsonElement>(url);
            var f = d.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray()).SelectMany(i => i.GetProperty("fields").EnumerateArray())
                .Single(x => x.GetProperty("key").GetString() == "certificate_copy");
            Assert.True(f.GetProperty("openFirst").GetBoolean() && f.GetProperty("isCertificate").GetBoolean());
            Assert.Equal(JsonValueKind.String, f.GetProperty("files")[0].GetProperty("openedOn").ValueKind);
            var check = f.GetProperty("check");
            Assert.Equal("https://www.bis.gov.in/check?no=C-1", check.GetProperty("source").GetString());
            var shot = Assert.Single(check.GetProperty("screenshots").EnumerateArray()).GetProperty("url").GetString()!;
            Assert.Equal($"{url}/screenshots/{name}", shot);
            Assert.Equal("image/png", (await c.GetAsync(shot)).Content.Headers.ContentType?.MediaType);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("AGENCY2")).GetAsync($"/api/staff/scheme-verification/agency/900/screenshots/{name}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await SignIn("DA2")).GetAsync($"{AssessorUrl}/screenshots/{name}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await _host.CreateBrowserAsync()).GetAsync($"{AssessorUrl}/screenshots/{name}")).StatusCode);
    }

    [Fact]
    public async Task A_document_replaced_in_a_correction_round_is_opened_again()
    {
        FaClaim();
        var da = await SignIn("DA1");
        (await da.GetAsync($"{AssessorUrl}/files/{CertificateFile}")).EnsureSuccessStatusCode();
        (await Mark(da, Certificate, "No", "Not legible")).EnsureSuccessStatusCode();
        (await da.PostAsJsonAsync(AssessorUrl + "/decision", new { decision = "correction" })).EnsureSuccessStatusCode();
        Assert.Equal("Correction", Status);

        // The unit's answer (CorrectionSql): the new file, back to the assessor; the rule and what was opened stay.
        const string replaced = "20261225101010000aabbcc12.pdf";
        var rule = _app["DocumentRule"];
        FaClaim(certificateFile: replaced);
        _app["DocumentRule"] = rule;
        var d = await da.GetFromJsonAsync<JsonElement>(AssessorUrl);
        Assert.Contains("\"check\":{\"status\":\"No\"", d.GetRawText());
        await Refused(await Mark(da, Certificate, "No", "Still not legible"), SchemeAssessorController.OpenFirst);
        (await da.GetAsync($"{AssessorUrl}/files/{replaced}")).EnsureSuccessStatusCode();
        (await Mark(da, Certificate, "No", "Still not legible")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_claim_sent_before_the_rule_is_checked_as_before()
    {
        FaClaim(earlier: true);
        var da = await SignIn("DA1");
        (await Mark(da, Certificate)).EnsureSuccessStatusCode();
        (await Mark(da, Invoice, "No", "Not legible")).EnsureSuccessStatusCode();
        Assert.Null(Checks[Certificate].Source);
        await Refused(await Shot(da, Certificate, Png), "to the certificate only");
        (await da.GetAsync($"{AssessorUrl}/files/{InvoiceFile}")).EnsureSuccessStatusCode();
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == SchemeApplications.OpenedSql);
        var d = (await da.GetFromJsonAsync<JsonElement>(AssessorUrl)).GetRawText();
        Assert.DoesNotContain("\"openFirst\":true", d);
        Assert.DoesNotContain("\"isCertificate\":true", d);
    }

    // ----- 2026-12-30: old-versus-new rule 53, the technology is checked like an answer -----

    private static readonly SchemeDefinition Technologies = SchemeTemplates.TechnologyUpgradation() with { Code = "TECH" };

    private void TechnologyClaim(bool earlier = false)
    {
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        var q = _host.Sql.Queries;
        var before = q[SchemeStore.AllSql];
        q[SchemeStore.AllSql] = a => [.. before(a), new { Id = 3L, SchemeCode = "TECH", SchemeJson = SchemeRules.Serialize(Technologies), Active = true, OrderNo = (int?)3 }];
        _app["SchemeCode"] = "TECH";
        _app["DocumentRule"] = earlier ? "{\"certificates\":[],\"opened\":[]}" : ClaimDocumentRule.For(Technologies.Form);
        _app["FormAnswers"] = new FormAnswers
        {
            Sections = new() { ["technologies"] = [new FormItem { Saved = true, Pick = "T2", PickName = "LED lighting", ChangedFrom = "Solar rooftop", Values = new() { ["amount_paid"] = "40000" } }] },
        }.Serialize();
    }

    [Fact]
    public async Task The_technology_is_marked_with_a_remark_and_everyone_who_checks_sees_it()
    {
        TechnologyClaim();
        var da = await SignIn("DA1");
        await Refused(await Mark(da, "technologies/0/pick", "No"), "write what is not valid");
        (await Mark(da, "technologies/0/pick", "No", "The bill is for a solar pump")).EnsureSuccessStatusCode();
        foreach (var (user, url) in new[] { ("DA1", AssessorUrl), ("AGENCY1", "/api/staff/scheme-verification/agency/900"), ("MADMIN", "/api/staff/scheme-applications/900") })
        {
            var d = await (await SignIn(user)).GetFromJsonAsync<JsonElement>(url);
            var f = d.GetProperty("sections")[0].GetProperty("items")[0].GetProperty("fields")[0];
            Assert.Equal(("technologies/0/pick", "LED lighting", "Solar rooftop", "The bill is for a solar pump"), (f.GetProperty("path").GetString(), f.GetProperty("value").GetString(),
                f.GetProperty("changedFrom").GetString(), f.GetProperty("check").GetProperty("remarks").GetString()));
        }
        // It alone sends the claim for correction, and the last round rejects the whole claim.
        (await da.PostAsJsonAsync(AssessorUrl + "/decision", new { decision = "correction" })).EnsureSuccessStatusCode();
        Assert.Equal("Correction", Status);
        Assert.Contains("The bill is for a solar pump", Assert.Single(_host.Email.Sent, m => m.To == "msme@acme.test").HtmlBody);
        At("Verifying", "AGENCY1", "DA1", accepted: true);
        _app["CorrectionRound"] = Technologies.Verification.CorrectionRounds;
        (await da.PostAsJsonAsync(AssessorUrl + "/decision", new { decision = "correction" })).EnsureSuccessStatusCode();
        Assert.Equal("Rejected", Status);
    }

    [Fact]
    public async Task On_a_claim_sent_before_the_technology_is_not_checked()
    {
        TechnologyClaim(earlier: true);
        var da = await SignIn("DA1");
        Assert.Equal(HttpStatusCode.BadRequest, (await Mark(da, "technologies/0/pick")).StatusCode);
        Assert.DoesNotContain("technologies/0/pick", (await da.GetFromJsonAsync<JsonElement>(AssessorUrl)).GetRawText());
    }

    /// <summary>The user: a link only for "the certificates or licenses uploaded, and I can decide this in admin", never for a bill by itself.</summary>
    [Fact]
    public void Only_a_document_the_admin_ticked_needs_a_source()
    {
        foreach (var form in new[] { SchemeTemplates.FinancialAssistance("FA").Form, Technologies.Form })
        {
            var rule = ClaimDocumentRule.Parse(ClaimDocumentRule.For(form))!;
            foreach (var s in form.Sections) Assert.All(s.Fields, f => Assert.Equal(f.IsCertificate, rule.IsCertificate(s.Key, f.Key)));
            Assert.DoesNotContain(rule.Certificates, c => c.Contains("invoice"));
        }
        var section = Technologies.Form.Sections[0];
        var licence = new FormField { Key = "licence_copy", Label = "Copy of licence", Type = "document", IsCertificate = true };
        var ticked = Technologies.Form with { Sections = [section with { Fields = [.. section.Fields, licence] }] };
        Assert.Equal([$"{section.Key}/licence_copy"], ClaimDocumentRule.Parse(ClaimDocumentRule.For(ticked))!.Certificates);
    }

    /// <summary>The Admin marks another document as the certificate later: a claim already sent keeps the fields it was sent with.</summary>
    [Fact]
    public void The_certificate_fields_are_those_of_the_day_the_claim_was_sent()
    {
        var rule = ClaimDocumentRule.Parse(ClaimDocumentRule.For(SchemeTemplates.FinancialAssistance("FA").Form))!;
        Assert.Equal(["certificate/certificate_copy"], rule.Certificates);
        Assert.False(rule.IsCertificate("expenditure", "invoice_copy"));
        Assert.Empty(ClaimDocumentRule.Parse(ClaimDocumentRule.For(SchemeTemplates.TechnologyUpgradation().Form))!.Certificates);
        Assert.Null(ClaimDocumentRule.Parse(null));
    }
}
