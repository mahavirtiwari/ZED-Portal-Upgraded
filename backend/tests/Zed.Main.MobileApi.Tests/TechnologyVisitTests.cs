using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Assessment;
using Zed.Core.Mobile;
using Zed.Main.MobileApi.Controllers;
using Zed.Portal.Features.Incentives;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-30 (the user, old-versus-new rule 64): the onsite visit of a Technology Upgradation claim submitted since the rule works like the
/// site assessment: punch in and out, opening meeting with the unit's people, seven pictures and the label of each technology, the amount up or
/// down with a reason, a wrong technology as Rs. 0 beside the others, the bank account and cheque, and the Admin's checklist.
/// </summary>
public sealed class TechnologyVisitTests : IDisposable
{
    private const string Me = "ZEDAS0101";
    private const string Zed = "ZEDMSME000321";
    private const int Id = 601;
    private const string Jpeg = "/9j/4AAQSkZJRgABAQ==";

    private readonly MobileTestHost _host = new();
    private readonly SchemeDefinition _def = TechnologyScheme();
    private readonly List<object> _photos = [];
    private readonly Dictionary<string, FieldCheck> _checks = new();
    private readonly Dictionary<string, SchemeVisit.Entry> _entries = new();
    private readonly List<object> _others = [];
    private string _status = SchemeApplications.OnsiteVisit;
    private int? _version = SchemeVisit.Version;
    private DateTime? _meeting = new DateTime(2026, 12, 29, 10, 20, 0);
    private DateTime? _ended;

    public TechnologyVisitTests()
    {
        _host.Settings["Mobile:AppTokenKey"] = AppTokenTests.Key;
        var q = _host.Sql.Queries;
        q[SchemeVisitsController.AssessorSql] = _ => [new { UserId = Me, RoleId = 3, IsActive = true }];
        q[SchemeVisitsController.VerifierNameSql] = _ => ["Suresh Kumar"];
        q[SchemeApplications.ByIdWithOnsiteSql] = _ => [Row()];
        q[SchemeVisitsController.SchemesSql] = _ => [new { SchemeCode = _def.Code, SchemeJson = SchemeRules.Serialize(_def) }];
        q[SchemeVisitsController.UnitSql] = _ => [new { EnterpriseName = "Sunrise Precision Works", PAddress = "12, MG Road", PCity = "Pune" }];
        q[SchemeVisitsController.PhotosSql] = _ => _photos;
        q[SchemeVisitsController.SerialSql] = _ => _others;
        foreach (var sql in new[] { SchemeVisitsController.PunchInSql, SchemeVisitsController.PunchOutSql, SchemeVisitsController.MeetingSql, SchemeVisitsController.AddPhotoSql,
                     SchemeVisitsController.SaveVisitSql, SchemeVisitsController.RecommendSql, SchemeVisitsController.RejectSql })
            q[sql] = _ => [1];
        for (var i = 0; i < 2; i++)
            foreach (var p in SchemeVisit.Points) _photos.Add(new { PhotoId = $"{i}{p.Key}.jpg", Name = $"onsite/technologies/{i}/{p.Key}" });
        for (var i = 0; i < 2; i++) _photos.Add(new { PhotoId = $"site{i}.jpg", Name = SchemeVisit.SiteSlot });
        foreach (var p in new[] { "technologies/0/manufacturer", "technologies/0/invoice_copy", "technologies/1/manufacturer", "technologies/1/invoice_copy", "_bank/0/account", "_bank/0/cheque" })
            Mark(p, "Yes");
        _entries["technologies/0"] = new() { Make = "Alpha Tools", Model = "VX-45", Serial = "VX45-0917", SerialKey = "VX450917" };
        _entries["technologies/1"] = new() { Make = "Beta", Model = "AC-10", Serial = "AC10-55", SerialKey = "AC1055" };
    }

    public void Dispose() => _host.Dispose();

    private void Mark(string path, string status, string? remarks = null) => _checks[SchemeApplications.OnsiteKey(path)] = new FieldCheck(status, remarks, 1, Me, null);

    /// <summary>The form as the built-in scheme has it: a technology per item, checked at both, the bank account at the visit too.</summary>
    private static SchemeDefinition TechnologyScheme() => new()
    {
        Code = "TU_DIRECT", Name = "Technology Upgradation", Active = true,
        Grading = new SchemeGrading { Mode = SchemeRules.ByLevel, Rows = [new SchemeGrade("Silver", 50, 300000)] },
        Verification = new SchemeVerification { Flow = SchemeRules.DesktopOnsite, OnsitePhotosMin = 1, OnsitePhotosMax = 2 },
        Form = new SchemeForm
        {
            Blocks = new SchemeBlocks { BankAccount = true, BankAtVisit = true },
            Sections =
            [
                new FormSection
                {
                    Key = "technologies", Title = "Technology", Repeating = true, MinItems = 1, MaxItems = 5, Pick = new() { Kind = SchemeRules.PickTechnologies, Label = "Technology" },
                    Fields =
                    [
                        new FormField { Key = "manufacturer", Label = "Name of Manufacturer", Type = "text", AssessorChecks = true, CheckStage = SchemeRules.StageBoth },
                        new FormField { Key = "model", Label = "Make/Model", Type = "text" },
                        new FormField { Key = "amount_paid", Label = "Amount Paid", Type = "amount", IsClaim = true, AssessorChecks = true, CheckStage = SchemeRules.StageBoth },
                        new FormField { Key = "invoice_copy", Label = "Copy of Invoice", Type = "document", AssessorChecks = true, CheckStage = SchemeRules.StageBoth },
                    ],
                },
            ],
        },
    };

    private object Row() => new
    {
        Id, ZedId = Zed, SchemeCode = "TU_DIRECT", SchemeLevel = "Silver", SchemeStatus = _status, VerificationStatus = SchemeApplications.VerificationStatus(_status),
        FormAnswers = new FormAnswers
        {
            Sections = new()
            {
                ["technologies"] =
                [
                    new FormItem { Saved = true, PickName = "CNC Machine", Values = new() { ["manufacturer"] = "Alpha Tools", ["model"] = "VX-45", ["amount_paid"] = "420000", ["invoice_copy"] = "[\"20261101101010123abcdef01.pdf\"]" } },
                    new FormItem { Saved = true, PickName = "Air Compressor", Values = new() { ["manufacturer"] = "Beta", ["model"] = "AC-10", ["amount_paid"] = "220000", ["invoice_copy"] = "[\"20261101101010123abcdef02.pdf\"]" } },
                ],
                ["_bank"] = [new FormItem { Saved = true, Values = new() { ["cheque"] = "[\"20261101101010123abcdef03.pdf\"]" } }],
            },
        }.Serialize(),
        FormChecks = FieldCheck.Serialize(_checks), ClaimAmount = 640000m, SharePercent = 50m, MaxAmount = 300000m, OnsiteAgencyId = "ZEDAG0901", OnsiteAssessorId = Me,
        AccountNo = "001122334455", IfscCode = "ABCD0001234", BankName = "Sample Bank", VisitVersion = _version,
        VisitStartedOn = _status == SchemeApplications.OnsiteVisit ? new DateTime(2026, 12, 29, 10, 12, 0) : (DateTime?)null,
        VisitMeetingOn = _meeting, VisitEndedOn = _ended, VisitItems = SchemeVisit.Json(_entries),
        VisitParticipants = SchemeVisit.Json(new[] { new SchemeVisit.Participant("Suresh Kumar", "DFO Verifier", true), new SchemeVisit.Participant("Ramesh Mehta", "Owner") }),
    };

    private async Task<JsonElement> Call(string action, Dictionary<string, object?> body, int? version = SchemeVisit.Version)
    {
        body["saId"] = Me;
        body["applicationId"] = Id;
        if (version is not null) body["visitVersion"] = version;
        var token = await _host.Services.GetRequiredService<AppTokens>().IssueAsync(MobileApps.SiteAssessor, Me, null);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/SchemeVisits/" + action) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        request.Headers.Add(AppTokens.Header, token);
        var r = await _host.CreateClient().SendAsync(request);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private object Last(string sql) => _host.Sql.Calls.Last(c => c.Name == sql).Args!;
    private bool Ran(string sql) => _host.Sql.Calls.Any(c => c.Name == sql);

    private static void Fails(JsonElement e, string message)
    {
        Assert.Equal("0", e.GetProperty("status").GetString());
        Assert.Contains(message, e.GetProperty("errorMessage").GetString());
    }

    private static object Photo(string id, string time = "Dec 29, 2026 10:12 AM") => new { photoId = id, photo = Jpeg, timeStamp = time, latitude = "18.5204", longitude = "73.8567" };
    private static string[] Ticks => SubmissionChecklists.IncentiveOfficerSubmitKind.Defaults.Select(i => i.Id).ToArray();
    private Task<JsonElement> Submit(string decision = "recommend", object? ticks = null, string? remarks = "Both seen", string? reason = null) =>
        Call("Submit", new() { ["decision"] = decision, ["remarks"] = remarks, ["reason"] = reason, ["submitChecklist"] = ticks ?? Ticks });

    [Fact]
    public async Task An_older_app_is_asked_to_update_and_changes_nothing()
    {
        foreach (var action in new[] { "Detail", "Save", "Submit", "SavePhoto", "PunchIn" }) Fails(await Call(action, new(), version: null), SchemeVisitsController.UpdateApp);
        _status = SchemeApplications.OnsiteWithAssessor;
        Fails(await Call("Start", new() { ["selfie"] = Photo("S"), ["site"] = Photo("T") }), SchemeVisitsController.UpdateApp);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.Contains("UPDATE dbo.FinancialAssistance "));
    }

    [Fact]
    public async Task An_application_submitted_before_the_rule_keeps_its_visit_in_the_new_app()
    {
        _version = null;
        var v = (await Call("Detail", new())).GetProperty("visit");
        Assert.Equal(JsonValueKind.Null, v.GetProperty("visitVersion").ValueKind);
        // The amount is still marked Valid / Not valid there, the bank account is not, and the last point is about the representative.
        var paths = v.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("path").GetString()).ToList();
        Assert.Contains("technologies/0/amount_paid", paths);
        Assert.DoesNotContain("_bank/0/account", paths);
        Assert.Contains(v.GetProperty("submitChecklist").EnumerateArray(), i => i.GetProperty("text").GetString() == SubmissionChecklists.RepresentativePoint);
        Fails(await Call("PunchOut", new() { ["selfie"] = Photo("S") }), SchemeVisitsController.Changed);
    }

    [Fact]
    public async Task The_punch_in_starts_the_visit_with_the_time_of_the_selfie()
    {
        _status = SchemeApplications.OnsiteWithAssessor;
        Fails(await Call("PunchIn", new()), SchemeVisitsController.NeedSelfie);
        Fails(await Call("PunchIn", new() { ["selfie"] = new { photoId = "S", photo = Jpeg } }), SchemeVisitsController.GpsRequired);
        var e = await Call("PunchIn", new() { ["selfie"] = Photo("IN"), ["turned"] = Photo("IN2") });
        Assert.Equal(("1", "OnsiteVisit"), (e.GetProperty("status").GetString(), e.GetProperty("visitStatus").GetString()));
        var args = Last(SchemeVisitsController.PunchInSql);
        Assert.Contains("12", FakeSql.Arg(args, "On"));
        Assert.NotNull(FakeSql.Arg(args, "Face"));
        Assert.True(File.Exists(Path.Combine(_host.StorageRoot, "Photos", Zed, "Schemes", FakeSql.Arg(args, "PhotoId")!)));
    }

    [Fact]
    public async Task The_punch_out_is_once_and_not_before_the_punch_in()
    {
        Fails(await Call("PunchOut", new() { ["selfie"] = Photo("OUT", "Dec 29, 2026 9:00 AM") }), SchemeVisitsController.OutBeforeIn);
        Assert.Equal("1", (await Call("PunchOut", new() { ["selfie"] = Photo("OUT", "Dec 29, 2026 12:40 PM") })).GetProperty("status").GetString());
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        Fails(await Call("PunchOut", new() { ["selfie"] = Photo("OUT2", "Dec 29, 2026 12:50 PM") }), SchemeVisitsController.PunchedOut);
        // The answer to the first one was lost: the same selfie sent again is a success.
        _photos.Add(new { PhotoId = SchemeVisitRules.PhotoFileName(Id, "OUT", DateTime.Now), Name = SchemeVisit.PunchOutSlot });
        Assert.Equal("1", (await Call("PunchOut", new() { ["selfie"] = Photo("OUT", "Dec 29, 2026 12:40 PM") })).GetProperty("status").GetString());
        Assert.Single(_host.Sql.Calls, c => c.Name == SchemeVisitsController.PunchOutSql);
    }

    [Fact]
    public async Task The_opening_meeting_has_the_verifier_from_the_portal_and_needs_the_unit_the_photo_and_the_remarks()
    {
        _meeting = null;
        var person = new { name = "Ramesh Mehta", designation = "Owner" };
        Fails(await Call("Meeting", new() { ["participants"] = new[] { person }, ["remarks"] = "Met" }), SAController.OpenMeetingNoPhoto);
        Fails(await Call("Meeting", new() { ["participants"] = new[] { person }, ["photo"] = Photo("M") }), SAController.OpenMeetingNoRemarks);
        // Only the verifier's own name.
        Fails(await Call("Meeting", new() { ["participants"] = new[] { new { name = "suresh  kumar", designation = "Owner" } }, ["remarks"] = "Met", ["photo"] = Photo("M") }), "at least one participant from the unit");
        Fails(await Call("Meeting", new() { ["participants"] = new[] { new { name = "Ramesh Mehta", designation = "" } }, ["remarks"] = "Met", ["photo"] = Photo("M") }), "designation of Ramesh Mehta");
        Assert.False(Ran(SchemeVisitsController.MeetingSql));

        Assert.Equal("1", (await Call("Meeting", new() { ["participants"] = new[] { person }, ["remarks"] = "Met", ["photo"] = Photo("M") })).GetProperty("status").GetString());
        var people = SchemeVisit.ParseParticipants(FakeSql.Arg(Last(SchemeVisitsController.MeetingSql), "Participants"));
        Assert.Equal([new("Suresh Kumar", "DFO Verifier", true), new("Ramesh Mehta", "Owner")], people);
    }

    [Fact]
    public async Task Each_technology_has_its_own_seven_pictures_one_of_each()
    {
        _photos.Clear();
        async Task<JsonElement> Send(string section, int index, string? point) => await Call("SavePhoto", new() { ["section"] = section, ["index"] = index, ["point"] = point, ["photo"] = Photo("P" + point) });
        Fails(await Send("technologies", 0, null), "not found");
        Fails(await Send("technologies", 0, "gallery"), "not found");
        Fails(await Send("technologies", 5, "front"), "not found");
        Assert.Equal("1", (await Send("technologies", 1, "serial")).GetProperty("status").GetString());
        Assert.Equal("onsite/technologies/1/serial", FakeSql.Arg(Last(SchemeVisitsController.AddPhotoSql), "Name"));
        _photos.Add(new { PhotoId = "x.jpg", Name = "onsite/technologies/1/serial" });
        Fails(await Send("technologies", 1, "serial"), "at most 1");
        Assert.Equal("1", (await Send(SchemeVisit.SiteSection, 0, null)).GetProperty("status").GetString());
        Assert.Equal(SchemeVisit.SiteSlot, FakeSql.Arg(Last(SchemeVisitsController.AddPhotoSql), "Name"));
        // 2026-12-30: "not confirmed as real" is taken for the unit from outside only.
        Assert.Null(FakeSql.Arg(Last(SchemeVisitsController.AddPhotoSql), "NotConfirmedReal"));
        var unsure = new { photoId = "PX", photo = AssessorTestHost.JpegBase64, timeStamp = "t", latitude = "18.5", longitude = "73.8", notConfirmedReal = true };
        Assert.Equal("1", (await Call("SavePhoto", new() { ["section"] = SchemeVisit.SiteSection, ["index"] = 0, ["photo"] = unsure })).GetProperty("status").GetString());
        Assert.Equal("True", FakeSql.Arg(Last(SchemeVisitsController.AddPhotoSql), "NotConfirmedReal"));
        Assert.Equal("1", (await Call("SavePhoto", new() { ["section"] = "technologies", ["index"] = 1, ["point"] = "front", ["photo"] = unsure })).GetProperty("status").GetString());
        Assert.Null(FakeSql.Arg(Last(SchemeVisitsController.AddPhotoSql), "NotConfirmedReal"));
        Assert.Equal(7, SchemeVisit.Points.Count);
    }

    [Fact]
    public async Task The_detail_has_the_label_the_amounts_the_bank_and_the_participants_point()
    {
        _entries["technologies/0"] = _entries["technologies/0"] with { Amount = 400000, Reason = "Invoice shows 4,00,000" };
        _others.Add(new { ZedId = "ZEDM000012", VisitItems = SchemeVisit.Json(new Dictionary<string, SchemeVisit.Entry> { ["technologies/0"] = new() { SerialKey = "AC1055" } }) });
        var v = (await Call("Detail", new())).GetProperty("visit");
        Assert.Equal((2, "Suresh Kumar"), (v.GetProperty("visitVersion").GetInt32(), v.GetProperty("verifierName").GetString()));
        var items = v.GetProperty("items");
        Assert.Equal((420000m, 400000m), (items[0].GetProperty("claimed").GetDecimal(), items[0].GetProperty("entry").GetProperty("amount").GetDecimal()));
        Assert.Equal(7, items[0].GetProperty("photos").GetArrayLength());
        Assert.Equal((JsonValueKind.Null, "ZEDM000012"), (items[0].GetProperty("serialUsedBy").ValueKind, items[1].GetProperty("serialUsedBy").GetString()));
        Assert.Equal(("001122334455", true, 1), (v.GetProperty("bank").GetProperty("accountNo").GetString(), v.GetProperty("bank").GetProperty("checkOnsite").GetBoolean(), v.GetProperty("bank").GetProperty("cheque").GetArrayLength()));
        Assert.Equal(2, v.GetProperty("meeting").GetProperty("participants").GetArrayLength());
        var paths = v.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("path").GetString()).ToList();
        Assert.DoesNotContain("technologies/0/amount_paid", paths);
        Assert.Contains("_bank/0/cheque", paths);
        Assert.Contains(v.GetProperty("submitChecklist").EnumerateArray(), i => i.GetProperty("text").GetString() == SubmissionChecklists.ParticipantsPoint);
    }

    [Fact]
    public async Task The_amount_goes_up_or_down_and_the_label_is_kept()
    {
        Fails(await Call("Save", new() { ["entries"] = new[] { new { section = "technologies", index = 0, amount = -1 } } }), "amount in rupees");
        Fails(await Call("Save", new() { ["entries"] = new[] { new { section = "technologies", index = 7, amount = 1 } } }), "not found");
        var e = await Call("Save", new()
        {
            ["entries"] = new[] { new { section = "technologies", index = 0, amount = 450000, reason = "Freight added", make = "Alpha Tools", model = "VX-45", serial = "vx45 0917" } },
            ["checks"] = new[] { new { path = "_bank/0/cheque", status = "Yes" } },
        });
        Assert.Equal("1", e.GetProperty("status").GetString());
        var entries = SchemeVisit.ParseEntries(FakeSql.Arg(Last(SchemeVisitsController.SaveVisitSql), "VisitItems"));
        Assert.Equal((450000m, "VX450917"), (entries["technologies/0"].Amount, entries["technologies/0"].SerialKey));
        Assert.Equal("Beta", entries["technologies/1"].Make); // the other technology stays as it was
    }

    [Fact]
    public async Task Recommend_adds_the_technologies_and_the_eligible_amount_follows_the_admins_share_and_maximum()
    {
        Fails(await Submit(), "punch out");
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        Fails(await Submit(ticks: Ticks.Take(2)), "checklist items");
        Fails(await Submit(remarks: " "), "remarks");
        Assert.Equal("1", (await Submit()).GetProperty("status").GetString());
        var args = Last(SchemeVisitsController.RecommendSql);
        Assert.Equal(("640000", "300000.00"), (FakeSql.Arg(args, "Verified"), FakeSql.Arg(args, "Eligible")));
        Assert.Contains(SubmissionChecklists.ParticipantsPoint, SchemeVisit.ParseTexts(FakeSql.Arg(args, "Checklist")));

        // More than claimed is allowed with a reason.
        _entries["technologies/0"] = _entries["technologies/0"] with { Amount = 450000 };
        Fails(await Submit(), "reason for the verified amount");
        _entries["technologies/0"] = _entries["technologies/0"] with { Reason = "Freight added" };
        Assert.Equal("1", (await Submit()).GetProperty("status").GetString());
        Assert.StartsWith("670000", FakeSql.Arg(Last(SchemeVisitsController.RecommendSql), "Verified"));
    }

    [Fact]
    public async Task A_wrong_technology_counts_as_nothing_with_a_reason_and_the_other_goes_ahead()
    {
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        Mark("technologies/0/manufacturer", "No", "Another machine");
        _photos.RemoveAll(p => p.ToString()!.Contains("onsite/technologies/0/"));
        _entries["technologies/0"] = new();
        Fails(await Submit(), "reason for the verified amount of Rs. 0");
        _entries["technologies/0"] = new() { Reason = "Machine not found" };
        Assert.Equal("1", (await Submit()).GetProperty("status").GetString());
        Assert.StartsWith("220000", FakeSql.Arg(Last(SchemeVisitsController.RecommendSql), "Verified"));

        // The verifier may give it an amount all the same: then its pictures and label are needed.
        _entries["technologies/0"] = new() { Amount = 100000, Reason = "Older model" };
        Fails(await Submit(), "7 picture(s) left");

        // Nothing verified at all: the application is rejected instead.
        _entries["technologies/0"] = new() { Amount = 0, Reason = "Not found" };
        _entries["technologies/1"] = new() { Amount = 0, Reason = "Not found" };
        Fails(await Submit(), "reject the application instead");
    }

    [Fact]
    public async Task Recommend_needs_the_meeting_the_site_photos_the_pictures_the_label_and_a_valid_bank_account()
    {
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        _meeting = null;
        Fails(await Submit(), "opening meeting");
        _meeting = new DateTime(2026, 12, 29, 10, 20, 0);

        var site = _photos.Last(p => p.ToString()!.Contains(SchemeVisit.SiteSlot));
        _photos.Remove(site);
        Fails(await Submit(), "photos of the unit from outside");
        _photos.Add(site);

        var serial = _photos.Single(p => p.ToString()!.Contains("onsite/technologies/1/serial"));
        _photos.Remove(serial);
        Fails(await Submit(), "Serial number");
        _photos.Add(serial);

        var label = _entries["technologies/1"];
        _entries["technologies/1"] = label with { Serial = null };
        Fails(await Submit(), "make, model and serial number");
        _entries["technologies/1"] = label;

        Mark("_bank/0/account", "No", "Another holder");
        Fails(await Submit(), "Not valid: reject");
        _checks.Remove(SchemeApplications.OnsiteKey("_bank/0/account"));
        Fails(await Submit(), "check every answer");
        Assert.False(Ran(SchemeVisitsController.RecommendSql));
    }

    [Fact]
    public async Task A_serial_number_of_another_claim_is_refused_unless_that_technology_was_nothing_there()
    {
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        _others.Add(new { ZedId = "ZEDM000012", VisitItems = SchemeVisit.Json(new Dictionary<string, SchemeVisit.Entry> { ["technologies/0"] = new() { SerialKey = "VX450917" } }) });
        Fails(await Submit(), "already in the claim of ZEDM000012");
        _others.Clear();
        _others.Add(new { ZedId = "ZEDM000012", VisitItems = SchemeVisit.Json(new Dictionary<string, SchemeVisit.Entry> { ["technologies/0"] = new() { SerialKey = "VX450917", Amount = 0 } }) });
        Assert.Equal("1", (await Submit()).GetProperty("status").GetString());

        // The same machine twice in this claim.
        _entries["technologies/1"] = _entries["technologies/1"] with { SerialKey = "VX450917" };
        Fails(await Submit(), "already in the claim of " + Zed);
    }

    [Fact]
    public async Task Reject_needs_the_punch_out_and_the_reason_but_no_meeting_or_pictures()
    {
        _meeting = null;
        _photos.Clear();
        _checks.Clear();
        Fails(await Submit("reject", reason: "Unit closed"), "punch out");
        _ended = new DateTime(2026, 12, 29, 12, 40, 0);
        Fails(await Submit("reject"), "reason for rejection");
        Assert.Equal("1", (await Submit("reject", reason: "Unit closed")).GetProperty("status").GetString());
        Assert.True(Ran(SchemeVisitsController.RejectSql));
    }

    [Theory]
    [InlineData("VX45-0917", "VX450917")]
    [InlineData("vx45 0917", "VX450917")]
    [InlineData("NA", null)]
    [InlineData("Not available", null)]
    [InlineData("12", null)]
    [InlineData(null, null)]
    public void The_serial_number_is_compared_without_spaces_and_signs(string? serial, string? key) => Assert.Equal(key, SchemeVisit.SerialKey(serial));

    [Fact]
    public async Task The_queries_read_on_a_real_database()
    {
        if (Environment.GetEnvironmentVariable("ZED_TEST_SQL") is not { Length: > 0 } cs) return;
        await using var c = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await Dapper.SqlMapper.QueryAsync<SchemeApplications.Row>(c, SchemeApplications.ByIdWithOnsiteSql, new { Id = 0 });
        await Dapper.SqlMapper.QueryAsync<SchemeVisitsController.SerialRow>(c, SchemeVisitsController.SerialSql, new { Id = 0, Keys = "[\"VX450917\"]" });
        await Dapper.SqlMapper.QueryAsync<string?>(c, SchemeVisitsController.VerifierNameSql, new { UserId = "NOBODY" });
        // The writes, on no row: every column and parameter exists.
        var args = new
        {
            Id = -1, UserId = "NOBODY", ZedId = "NONE", SchemeCode = "X", PhotoId = "x.jpg", TimeStamp = " ", Latitude = "1", Longitude = "1", On = DateTime.Now, Face = "Match", Remarks = "x",
            Participants = "[]", FormChecks = "{}", OnsiteRemarks = "x", VisitItems = "{}", Checklist = "[]", Verified = 1m, Eligible = "1", Reason = "x", VerificationStatus = 5,
        };
        foreach (var sql in new[] { SchemeVisitsController.PunchInSql, SchemeVisitsController.PunchOutSql, SchemeVisitsController.MeetingSql, SchemeVisitsController.SaveVisitSql, SchemeVisitsController.RecommendSql, SchemeVisitsController.RejectSql })
            Assert.Equal(0, await Dapper.SqlMapper.QueryFirstAsync<int>(c, sql, args));
    }
}
