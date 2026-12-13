using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Zed.Portal.Features.Staff.DataHealth;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-05 (after the Master Admin audit of 2026-12-04): Administration → Data health (the records that need attention) and the
/// Admin's "Is test record" tick of a login or a PO (migration 0140).
/// </summary>
public sealed class DataHealthTests : IDisposable
{
    private const string Url = "/api/staff/data-health";
    private readonly TestHost _host = new();

    public DataHealthTests() => UsersMastersLogin.Setup(_host);

    public void Dispose() => _host.Dispose();

    private static JsonElement CheckOf(JsonElement summary, string key) =>
        summary.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("key").GetString() == key);

    private static List<JsonElement> ItemsOf(JsonElement check) => [.. check.GetProperty("items").EnumerateArray()];

    private static object Login(string id, string name, int role, string? email, bool active = true, bool test = false, string? by = "MASTER1") =>
        new { UserId = id, UserName = name, RoleId = role, Email = email, CreatedBy = by, IsActive = active, IsTestRecord = test };

    [Fact]
    public async Task Only_the_admin_opens_the_page_and_the_tick()
    {
        foreach (var who in new[] { "MASTER1", "AGENCY1" })
        {
            var client = await UsersMastersLogin.SignInAsync(_host, who);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Url + "/test-record", new { kind = "user", id = "AGENCY9", isTest = true })).StatusCode);
        }
    }

    [Fact]
    public async Task The_checks_list_what_needs_attention_and_where_it_is_fixed()
    {
        _host.Sql.Queries[DataHealthController.AssessorsSql] = _ =>
        [
            new { UserId = "ASR1", UserName = "Ravi Kumar", AssessorType = (string?)null, SectorActivity = "Manufacturing", CreatedBy = "AGENCY1", IsTestRecord = false },
            new { UserId = "ASR2", UserName = "Old Tester", AssessorType = (string?)null, SectorActivity = (string?)null, CreatedBy = "AGENCY1", IsTestRecord = true },
        ];
        _host.Sql.Queries[DataHealthController.LoginsSql] = _ =>
        [
            Login("ADMIN1", "Admin", 1, "admin@qcin.org", by: null),
            Login("AGENCY1", "Mahavir Agency", 2, "agency@qcin.org"),
            Login("AGENCY7", "fsdvsdg", 2, "a7@qcin.org"),
            Login("ASR3", "MASTER ADMIN", 3, "kashvi.suri@qcin.org", by: "AGENCY1"),
            Login("OM1", "Kashvi Suri", 17, "kashvi.suir@qcin.org", by: null),
            Login("OM2", "Neha Rao", 17, "neha.rao@qcni.org", by: null),
            Login("OM3", "Amit Shah", 17, "amit.shah@qcin.org", by: null),
            Login("AGENCY8", "Ticked Agency", 2, "a8@qcin.org", test: true),
        ];
        _host.Sql.Queries[DataHealthController.SubUsersSql] = _ => [new { UserId = "SUB1", OwnerUserId = "AGENCY1", UserName = "Dummy User", Email = "sub1@qcin.org" }];
        _host.Sql.Queries[DataHealthController.PosSql] = _ =>
        [
            new { Id = "11", PartyId = "AGENCY1", Level = "Bronze", PoNumber = "PO/2026/01", Cases = 40, IsTestRecord = false },
            new { Id = "12", PartyId = "AGENCY1", Level = "Silver", PoNumber = "fsdvsdg", Cases = 2787, IsTestRecord = false },
            new { Id = "13", PartyId = "AGENCY1", Level = "Gold", PoNumber = "PO/2026/02", Cases = 5, IsTestRecord = true },
        ];
        _host.Sql.Queries[DataHealthController.DocumentsSql] = _ => [new { Id = "5", DocumentName = "SAMPLE VIDEO" }, new { Id = "6", DocumentName = "Lean manual" }];
        _host.Sql.Queries[DataHealthController.UnitsCountSql] = _ => [new { N = 3 }];
        _host.Sql.Queries[DataHealthController.UnitsSql] = _ =>
            [new { ZedId = "ZEDMSME000001", UnitName = "Unit 1", PStateName = "UTTAR PRADESH", PDistrictName = (string?)null }];
        _host.Sql.Queries[DataHealthController.TestCountsSql] = _ => [new { Logins = 1, Pos = 1 }];
        _host.Sql.Queries[PoLimits.TotalsSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 10, FirstPo = new DateTime(2026, 4, 2) }];
        _host.Sql.Queries[PoLimits.MainUsedSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 8 }];
        _host.Sql.Queries[PoLimits.MainInProgressSql] = _ => [new { PartyId = "AGENCY1", Level = "Bronze", Cases = 2 }];

        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var s = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.Equal(1, s.GetProperty("testLogins").GetInt32());
        Assert.Equal(1, s.GetProperty("testPos").GetInt32());

        // Assessors: the ticked one is listed but not counted; the agency fixes it.
        var assessors = CheckOf(s, DataHealthController.Assessors);
        Assert.Equal(1, assessors.GetProperty("count").GetInt32());
        var ravi = ItemsOf(assessors).Single(i => i.GetProperty("id").GetString() == "ASR1");
        Assert.Equal("noType", ravi.GetProperty("problem").GetString());
        Assert.Equal("AGENCY1", ravi.GetProperty("fixBy").GetString());

        // E-mails: a name typed with swapped letters, a mistyped domain (qcin.org is used three times), a duplicate address.
        var emails = ItemsOf(CheckOf(s, DataHealthController.Emails));
        var kashvi = emails.Single(i => i.GetProperty("id").GetString() == "OM1");
        Assert.Equal(DataHealthRules.EmailName, kashvi.GetProperty("problem").GetString());
        Assert.Equal("/staff/user-management", kashvi.GetProperty("fixRoute").GetString());
        Assert.Equal("kashvi.suir@qcin.org", kashvi.GetProperty("value").GetString());
        var neha = emails.Single(i => i.GetProperty("id").GetString() == "OM2");
        Assert.Equal(DataHealthRules.EmailDomain, neha.GetProperty("problem").GetString());
        Assert.Equal("qcin.org", neha.GetProperty("hint").GetString());
        Assert.DoesNotContain(emails, i => i.GetProperty("id").GetString() == "OM3");

        // Test data: keyboard strings, a role name as a name, test words; the Admin's own login never; ticked ones listed apart.
        var testData = CheckOf(s, DataHealthController.TestData);
        var items = ItemsOf(testData);
        Assert.Equal(DataHealthRules.NoVowels, items.Single(i => i.GetProperty("id").GetString() == "AGENCY7").GetProperty("problem").GetString());
        Assert.Equal(DataHealthRules.RoleName, items.Single(i => i.GetProperty("id").GetString() == "ASR3").GetProperty("problem").GetString());
        Assert.Equal("ticked", items.Single(i => i.GetProperty("id").GetString() == "AGENCY8").GetProperty("problem").GetString());
        Assert.Equal("subuser", items.Single(i => i.GetProperty("id").GetString() == "SUB1").GetProperty("kind").GetString());
        var po = items.Single(i => i.GetProperty("kind").GetString() == "po" && i.GetProperty("id").GetString() == "12");
        Assert.False(po.GetProperty("isTest").GetBoolean());
        Assert.Contains("Mahavir Agency", po.GetProperty("sub").GetString());
        Assert.Equal("ticked", items.Single(i => i.GetProperty("kind").GetString() == "po" && i.GetProperty("id").GetString() == "13").GetProperty("problem").GetString());
        Assert.Contains(items, i => i.GetProperty("kind").GetString() == "document" && i.GetProperty("id").GetString() == "5");
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetString() is "ADMIN1" or "11" or "6");
        Assert.Equal(items.Count(i => i.GetProperty("problem").GetString() != "ticked" && !(i.GetProperty("isTest").ValueKind == JsonValueKind.True)),
            testData.GetProperty("count").GetInt32());

        // Units: the whole count, the unit fixes its own details in the app.
        var units = CheckOf(s, DataHealthController.Units);
        Assert.Equal(3, units.GetProperty("count").GetInt32());
        Assert.True(units.GetProperty("more").GetBoolean());
        var unit = ItemsOf(units).Single();
        Assert.Equal("noDistrict", unit.GetProperty("problem").GetString());
        Assert.Equal(DataHealthController.MsmeApp, unit.GetProperty("fixBy").GetString());

        // POs used up (8 completed + 2 in progress of 10).
        var pos = ItemsOf(CheckOf(s, DataHealthController.Pos));
        var used = pos.Single();
        Assert.Equal("AGENCY1|Bronze", used.GetProperty("id").GetString());
        Assert.Equal("/staff/expenditure", used.GetProperty("fixRoute").GetString());

        // TAT: no days anywhere, so every enabled level is listed.
        var tat = CheckOf(s, DataHealthController.Tat);
        Assert.True(tat.GetProperty("count").GetInt32() > 0);
        Assert.All(ItemsOf(tat), i => Assert.Equal("/staff/settings/tat", i.GetProperty("fixRoute").GetString()));
    }

    [Fact]
    public async Task A_level_with_days_for_every_timed_status_is_not_listed()
    {
        var level = Zed.Core.Data.LevelRegistry.All.First(l => l.IsEnabled);
        _host.Sql.Queries[TatStore.StatusDaysSql] = _ =>
            TatCatalog.TimedStatuses(Zed.Core.Http.PortalSystem.Main).Select(p => (object)new { Certification = level.Code, StatusCode = p.Code, Days = 5 });
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var s = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.DoesNotContain(ItemsOf(CheckOf(s, DataHealthController.Tat)), i => i.GetProperty("id").GetString() == level.Code);
    }

    [Fact]
    public async Task A_check_that_cannot_be_read_says_so_and_the_others_still_show()
    {
        _host.Sql.Queries[DataHealthController.LoginsSql] = _ => throw new HealthDbException("Invalid column name 'IsTestRecord'.");
        _host.Sql.Queries[DataHealthController.UnitsCountSql] = _ => [new { N = 0 }];
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var s = await client.GetFromJsonAsync<JsonElement>(Url);
        Assert.True(CheckOf(s, DataHealthController.Emails).GetProperty("error").GetBoolean());
        Assert.True(CheckOf(s, DataHealthController.TestData).GetProperty("error").GetBoolean());
        Assert.False(CheckOf(s, DataHealthController.Units).GetProperty("error").GetBoolean());
    }

    [Fact]
    public async Task The_admin_ticks_a_login_on_main_and_its_surveillance_copy()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/test-record", new { kind = "user", id = " AGENCY9 ", isTest = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.StartsWith("Ticked as a test record", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        var main = _host.Sql.Calls.Single(c => c.Name == DataHealthController.SetUserTestSql);
        Assert.Equal("AGENCY9", FakeSql.Arg(main.Args, "UserId"));
        Assert.Equal("True", FakeSql.Arg(main.Args, "IsTest"));
        Assert.Contains(_host.Sql.Calls, c => c.Name == DataHealthController.SetSurveillanceUserTestSql);
        Assert.Contains("RoleId NOT IN (1, 5)", DataHealthController.SetUserTestSql);
        // 2026-12-13 (Admin audit): the read offers the tick for the same logins the save accepts.
        Assert.Contains("RoleId NOT IN (1, 5)", DataHealthController.UserTestSql);
    }

    [Fact]
    public async Task An_admin_login_or_an_unknown_one_is_not_ticked()
    {
        _host.Sql.Executes[DataHealthController.SetUserTestSql] = (_, _) => 0;
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/test-record", new { kind = "user", id = "ADMIN1", isTest = true });
        Assert.StartsWith("This login cannot be ticked", await r.ProblemTitle());
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == DataHealthController.SetSurveillanceUserTestSql);
    }

    [Fact]
    public async Task The_admin_unticks_a_po_and_its_history_says_so()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/test-record", new { kind = "po", id = "12", isTest = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var set = _host.Sql.Calls.Single(c => c.Name == DataHealthController.SetPoTestSql);
        Assert.Equal("12", FakeSql.Arg(set.Args, "Id"));
        Assert.Equal("ADMIN1", FakeSql.Arg(set.Args, "By"));
        var change = _host.Sql.Calls.Single(c => c.Name == DataHealthController.PoChangeSql);
        Assert.Equal("Test record tick removed (counted again)", FakeSql.Arg(change.Args, "Details"));
    }

    /// <summary>2026-12-13 (Admin audit follow-up): the tick and its history line are one transaction (a failed line undoes the tick).</summary>
    [Fact]
    public async Task A_po_tick_and_its_history_line_are_saved_together()
    {
        _host.Sql.Executes[DataHealthController.PoChangeSql] = (_, _) => throw (Microsoft.Data.SqlClient.SqlException)
            System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.Data.SqlClient.SqlException));
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/test-record", new { kind = "po", id = "12", isTest = true });
        Assert.StartsWith("The tick could not be saved.", await r.ProblemTitle());
        var tx = Assert.Single(_host.Sql.Transactions);
        Assert.False(tx.Committed);
        Assert.Equal([DataHealthController.SetPoTestSql, DataHealthController.PoChangeSql], tx.Calls.Where(c => c.Contains("PurchaseOrder")));

        // Not found: nothing more is written.
        _host.Sql.Executes[DataHealthController.SetPoTestSql] = (_, _) => 0;
        Assert.Equal("This purchase order was not found.", await (await client.PutAsJsonAsync(Url + "/test-record", new { kind = "po", id = "13", isTest = true })).ProblemTitle());
        Assert.Equal([DataHealthController.SetPoTestSql], _host.Sql.Transactions.Last().Calls.Where(c => c.Contains("PurchaseOrder")));
    }

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): the Consultancy portal's logins and POs (ZED_CONSULTANT, its PO counts and MIS leave them
    /// out) are ticked from main by three-part names; Admin logins and MSMEs stay excluded; no surveillance copy.
    /// </summary>
    [Fact]
    public async Task The_admin_ticks_a_consultancy_login_and_po()
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Url + "/test-record", new { kind = "user", id = "CONSORG1", isTest = true, portal = "consultancy" })).StatusCode);
        var user = _host.Sql.Calls.Single(c => c.Name == DataHealthController.SetConsultancyUserTestSql);
        Assert.Equal(("CONSORG1", "True"), (FakeSql.Arg(user.Args, "UserId"), FakeSql.Arg(user.Args, "IsTest")));
        Assert.StartsWith("UPDATE ZED_CONSULTANT.dbo.Users ", DataHealthController.SetConsultancyUserTestSql);
        Assert.Contains("RoleId NOT IN (1, 5)", DataHealthController.SetConsultancyUserTestSql);
        Assert.Contains("RoleId NOT IN (1, 5)", DataHealthController.ConsultancyUserTestSql);
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name == DataHealthController.SetUserTestSql || c.Name == DataHealthController.SetSurveillanceUserTestSql);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Url + "/test-record", new { kind = "po", id = "7", isTest = true, portal = "consultancy" })).StatusCode);
        var tx = Assert.Single(_host.Sql.Transactions);
        Assert.True(tx.Committed);
        Assert.Equal([DataHealthController.SetConsultancyPoTestSql, DataHealthController.ConsultancyPoChangeSql], tx.Calls.Where(c => c.Contains("PurchaseOrder")));
        Assert.Contains("ZED_CONSULTANT.dbo.PurchaseOrderChanges", DataHealthController.ConsultancyPoChangeSql);

        _host.Sql.Queries[DataHealthController.ConsultancyPoTestSql] = _ => [new { IsTestRecord = true }];
        var read = await client.GetFromJsonAsync<JsonElement>(Url + "/test-record?kind=po&id=7&portal=consultancy");
        Assert.True(read.GetProperty("isTest").GetBoolean());
        // Surveillance's logins follow main's: no tick of their own.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url + "/test-record", new { kind = "user", id = "AGENCY9", isTest = true, portal = "surveillance" })).StatusCode);
    }

    [Theory]
    [InlineData("po", "PO-12", true)]
    [InlineData("unit", "ZEDMSME000001", true)]
    [InlineData("user", "", true)]
    [InlineData("user", "AGENCY9", null)]
    public async Task Bad_ticks_are_refused(string kind, string id, bool? isTest)
    {
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var r = await client.PutAsJsonAsync(Url + "/test-record", new { kind, id, isTest });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // 2026-12-13: the tick's own tables (the block-expiry sweep also writes UPDATE dbo.V4SubUsers / UserBlockHistory meanwhile).
        Assert.DoesNotContain(_host.Sql.Calls, c => c.Name.StartsWith("UPDATE dbo.Users ", StringComparison.Ordinal)
            || c.Name.StartsWith("UPDATE dbo.PurchaseOrders ", StringComparison.Ordinal) || c.Name.StartsWith("UPDATE ZED_SURVEILLANCE.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_edit_screens_read_the_tick()
    {
        _host.Sql.Queries[DataHealthController.PoTestSql] = _ => [new { IsTestRecord = true }];
        var client = await UsersMastersLogin.SignInAsync(_host, "ADMIN1");
        var po = await client.GetFromJsonAsync<JsonElement>(Url + "/test-record?kind=po&id=12");
        Assert.True(po.GetProperty("found").GetBoolean());
        Assert.True(po.GetProperty("isTest").GetBoolean());
        var user = await client.GetFromJsonAsync<JsonElement>(Url + "/test-record?kind=user&id=NOBODY");
        Assert.False(user.GetProperty("found").GetBoolean());
    }

    [Fact]
    public void Test_records_are_left_out_of_the_po_capacity_and_the_round_robins()
    {
        Assert.Contains("ISNULL(IsTestRecord, 0) = 0", PoLimits.TotalsSql);
        Assert.Contains("IsTestRecord = 1", TestRecords.UserIdsSql);
        Assert.Equal("ISNULL(U.IsTestRecord, 0) = 0", TestRecords.RealUser("U."));
    }

    private sealed class HealthDbException(string message) : System.Data.Common.DbException(message);

    // ------------------------------------------------------------------ the rules

    [Theory]
    [InlineData("kashvi.suir@qcin.org", "Kashvi Suri", "suri")]
    [InlineData("kashvi.suri@qcin.org", "Kashvi Suri", null)]
    [InlineData("ksuri@qcin.org", "Kashvi Suri", null)]
    [InlineData("neha.rao@qcin.org", "Neha", null)]
    public void A_name_typed_with_swapped_letters_is_found(string email, string name, string? expected) =>
        Assert.Equal(expected, DataHealthRules.NameSlip(email, name));

    [Fact]
    public void A_mistyped_domain_is_matched_to_one_in_use()
    {
        var uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["qcin.org"] = 1, ["qcni.org"] = 1 };
        Assert.Equal("qcin.org", DataHealthRules.LikelyDomain("qcni.org", uses));
        Assert.Equal("gmail.com", DataHealthRules.LikelyDomain("gmial.com", uses));
        Assert.Null(DataHealthRules.LikelyDomain("qcin.org", uses));
        Assert.Null(DataHealthRules.LikelyDomain("tcs.com", uses));
    }

    [Theory]
    [InlineData("fsdvsdg", DataHealthRules.NoVowels)]
    [InlineData("asdfgh agency", DataHealthRules.KeyboardString)]
    [InlineData("Test Agency", DataHealthRules.TestWord)]
    [InlineData("SAMPLE VIDEO", DataHealthRules.TestWord)]
    [InlineData("Ghjkl Industries", DataHealthRules.KeyboardString)]
    [InlineData("Aaaaa", DataHealthRules.Repeated)]
    [InlineData("Testing Lab", null)]
    [InlineData("property", null)]
    [InlineData("Shri Krishna Rhythm", null)]
    [InlineData("Mahavir Agency", null)]
    public void Test_looking_names_are_found(string text, string? expected) => Assert.Equal(expected, DataHealthRules.TestReason(text));

    [Fact]
    public void A_role_name_is_test_data_only_on_another_role()
    {
        Assert.Equal(DataHealthRules.RoleName, DataHealthRules.TestReason("MASTER ADMIN", 3));
        Assert.Null(DataHealthRules.TestReason("Master Admin", 7));
    }

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("a.b@qci.org.in", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.com", false)]
    [InlineData("", false)]
    public void Badly_formed_addresses_are_found(string email, bool ok) => Assert.Equal(ok, DataHealthRules.IsWellFormed(email));
}
