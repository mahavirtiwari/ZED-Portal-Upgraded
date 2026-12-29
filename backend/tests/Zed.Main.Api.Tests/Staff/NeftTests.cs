using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Zed.Main.Api.Tests.Staff;

public sealed class NeftTests : IDisposable
{
    private readonly TestHost _host = new();

    // FinancialAssistance rows joined with Msme, as SP_NEFT_TRANSACTIONS_BY_STATUS returns them.
    private readonly List<Dictionary<string, object?>> _rows =
    [
        Row(11, "ZEDMSME000011", state: 9, verification: 4, transaction: null),   // UP, new
        Row(12, "ZEDMSME000012", state: 27, verification: 4, transaction: null),  // Maharashtra, new
        Row(13, "ZEDMSME000013", state: 9, verification: 4, transaction: 2),      // UP, rejected
        Row(14, "ZEDMSME000014", state: 9, verification: 6, transaction: 1),      // UP, reimbursed
        Row(15, "ZEDMSME000015", state: 9, verification: 4, transaction: 1),      // UP, approved but status not moved
    ];

    private static Dictionary<string, object?> Row(int id, string zedId, int state, int verification, int? transaction) => new()
    {
        ["Id"] = 900 + id, // Msme.Id comes first in the procedure's SELECT M.*, F.*
        ["TransactionId"] = id, ["ZedId"] = zedId, ["StateId"] = state, ["PStateId"] = null, ["PUnitName"] = "Unit " + zedId,
        ["CertificationType"] = "Bronze", ["VerificationStatus"] = verification, ["TransactionStatus"] = transaction,
        ["AmountPaid"] = "50000", ["AccountNo"] = "123456789012", ["IfscCode"] = "SBIN0001234", ["Password"] = "msme-password",
        ["OTP"] = "1234", ["UdyogAadharNo"] = "UDYAM-UP-01-0000011", ["TotalEmp"] = 25, ["Gender"] = "Male",
        ["SocialCategoryName"] = "General", ["IsCouponUsed"] = true,
    };

    public NeftTests()
    {
        SchemesTestUsers.Register(_host);
        _host.Sql.Procs["SP_NEFT_TRANSACTIONS_BY_STATUS"] = args => FakeSql.Arg(args, "Status") == "1"
            ? FakeSql.Sets(_rows.Where(r => (int)r["VerificationStatus"]! == 6).Cast<object>())
            : FakeSql.Sets(_rows.Where(r => (int)r["VerificationStatus"]! == 4).Cast<object>());
        _host.Sql.Procs["SP_EMAIL_GET_DETAILS_FA"] = _ => FakeSql.Sets([new
        {
            EmailId = "msme@acme.test", EnterpriseName = "Acme & <i>Sons</i>", CategoryOfCertificate = "Product Certification", Password = "x",
        }]);
    }

    public void Dispose() => _host.Dispose();

    private Task<HttpClient> SignIn(string user) => SchemesTestUsers.SignInAsync(_host, user);

    private IEnumerable<object?> Updates => _host.Sql.Calls.Where(c => c.Name == "SP_NEFT_UPDATE_TRANSACTION_STATUS").Select(c => c.Args);

    private static object Approval(string zedId, string? date = null, string reference = "UTR123456", string amount = "40000") =>
        new { zedId, dateOfReceiptOfPayment = date ?? DateTime.Now.ToString("yyyy-MM-dd"), referenceNo = reference, amount, status = "1", userId = "SOMEONE" };

    private static List<string?> ZedIds(JsonElement json) =>
        json.GetProperty("transactions").EnumerateArray().Select(t => t.GetProperty("ZedId").GetString()).ToList();

    [Fact]
    public async Task Endpoints_require_sign_in()
    {
        var client = await _host.CreateBrowserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/staff/neft/transactions?list=new")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011"))).StatusCode);
        Assert.Empty(Updates);
    }

    [Theory]
    [InlineData("MADMIN")]
    [InlineData("SUPER1")]
    [InlineData("AGENCY1")]
    [InlineData("DA1")]
    public async Task Only_state_coordinators_can_use_neft(string user)
    {
        var client = await SignIn(user);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/staff/neft/transactions?list=new")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011"))).StatusCode);
        Assert.Empty(Updates);
    }

    [Fact]
    public async Task Lists_show_only_the_coordinators_state_and_no_sensitive_columns()
    {
        var up = await SignIn("SC_UP");
        Assert.Equal(["ZEDMSME000011"], ZedIds(await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new")));
        Assert.Equal(["ZEDMSME000013"], ZedIds(await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=rejected")));
        Assert.Equal(["ZEDMSME000014"], ZedIds(await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=approved")));

        var json = await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions");
        var t = json.GetProperty("transactions")[0];
        Assert.Equal(11, t.GetProperty("TransactionId").GetInt32());
        Assert.False(t.TryGetProperty("Password", out _));
        Assert.False(t.TryGetProperty("OTP", out _));
        Assert.False(t.TryGetProperty("Id", out _));

        var mh = await SignIn("SC_MH");
        Assert.Equal(["ZEDMSME000012"], ZedIds(await mh.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new")));

        // A coordinator without a state sees nothing (unless listed in Neft:AllStatesUserIds).
        var none = await SignIn("SC_NONE");
        Assert.Empty(ZedIds(await none.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new")));
        Assert.Equal(HttpStatusCode.BadRequest, (await none.GetAsync("/api/staff/neft/transactions?list=all")).StatusCode);
    }

    [Fact]
    public async Task A_scheme_application_shows_its_scheme_level_and_approved_amount()
    {
        // 2026-11-27 (incentive workflow check): a scheme's application shares FinancialAssistance; its row said "TU_DIRECT" where
        // the level goes and two schemes of one unit could not be told apart.
        _rows.Add(new Dictionary<string, object?>(Row(16, "ZEDMSME000016", state: 9, verification: 4, transaction: null))
        {
            ["SchemeCode"] = "TU_DIRECT", ["SchemeLevel"] = "Gold", ["ApprovedAmount"] = 31000m, ["FormAnswers"] = "{}",
        });
        var up = await SignIn("SC_UP");
        var rows = (await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new")).GetProperty("transactions").EnumerateArray().ToList();
        var scheme = rows.Single(r => r.GetProperty("TransactionId").GetInt32() == 16);
        Assert.Equal("TU_DIRECT", scheme.GetProperty("SchemeCode").GetString());
        Assert.False(string.IsNullOrEmpty(scheme.GetProperty("SchemeName").GetString()));
        Assert.Equal("Gold", scheme.GetProperty("CertificationType").GetString());
        Assert.Equal(31000m, scheme.GetProperty("ApprovedAmount").GetDecimal());
        var certification = rows.Single(r => r.GetProperty("TransactionId").GetInt32() == 11);
        Assert.False(certification.TryGetProperty("SchemeCode", out _));
        Assert.Equal("Bronze", certification.GetProperty("CertificationType").GetString());
    }

    /// <summary>2026-12-29 (the user, rule 12): the payer sees at the bill number which other claims of the unit used that bill.</summary>
    [Fact]
    public async Task A_bill_used_in_another_claim_is_shown_to_the_payer_with_one_read()
    {
        static string Answers(params (string Certificate, string Bill)[] items) => JsonSerializer.Serialize(new
        {
            sections = new
            {
                certificate = items.Select(i => new { saved = true, values = new { certificate_no = i.Certificate } }).Take(1),
                expenditure = items.Select(i => new { saved = true, values = new { invoice_no = i.Bill, invoice_date = "2026-11-05", amount_paid = "40000" } }).Take(1),
            },
        });
        _rows[0]["InvoiceNo"] = "OLD-1"; // transaction 11, made before the framework
        _rows.Add(new Dictionary<string, object?>(Row(16, "ZEDMSME000016", state: 9, verification: 4, transaction: null))
        {
            ["SchemeCode"] = "FA", ["SchemeLevel"] = "Gold", ["ApprovedAmount"] = 31000m, ["FormAnswers"] = Answers(("C-2", "INV-7")),
        });
        _host.Sql.Queries[Zed.Portal.Features.Incentives.SchemeStore.AllSql] = _ => [new { Id = 1L, SchemeCode = "FA", Active = true, OrderNo = (int?)1,
            SchemeJson = Zed.Portal.Features.Incentives.SchemeRules.Serialize(Zed.Portal.Features.Incentives.SchemeTemplates.FinancialAssistance("FA")) }];
        _host.Sql.Queries[Zed.Portal.Features.Staff.Neft.NeftController.RegistrationDaysSql] = _ =>
            [new { ZedId = "ZEDMSME000011", RegisteredOn = new DateTime(2025, 3, 4) }, new { ZedId = "ZEDMSME000016", RegisteredOn = new DateTime(2026, 1, 5, 18, 0, 0) }];
        _host.Sql.Queries[Zed.Portal.Features.Incentives.Staff.BillUses.ClaimsSql] = _ =>
        [
            new { Id = 5, ZedId = "ZEDMSME000011", CertificateNo = "C-0", InvoiceNo = "old-1", AmountPaid = "9000" },
            new { Id = 6, ZedId = "ZEDMSME000016", SchemeCode = "FA", FormAnswers = Answers(("C-1", "INV-7")) },
            new { Id = 16, ZedId = "ZEDMSME000016", SchemeCode = "FA", FormAnswers = Answers(("C-2", "INV-7")) },
            new { Id = 7, ZedId = "ZEDMSME000099", SchemeCode = "FA", FormAnswers = Answers(("C-1", "INV-7")) }, // another unit
        ];
        var up = await SignIn("SC_UP");
        var rows = (await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new")).GetProperty("transactions").EnumerateArray().ToList();

        var old = Assert.Single(rows.Single(r => r.GetProperty("TransactionId").GetInt32() == 11).GetProperty("BillUsedIn").EnumerateArray());
        Assert.Equal((5, 9000m), (old.GetProperty("applicationId").GetInt32(), old.GetProperty("amount").GetDecimal()));
        var scheme = rows.Single(r => r.GetProperty("TransactionId").GetInt32() == 16);
        // 2026-12-29 (rule 19): the unit's registration day beside the dates of the claim.
        Assert.Equal(("2025-03-04", "2026-01-05"), (rows.Single(r => r.GetProperty("TransactionId").GetInt32() == 11).GetProperty("RegisteredOn").GetString(), scheme.GetProperty("RegisteredOn").GetString()));
        Assert.Equal("2026-11-05", Assert.Single(scheme.GetProperty("ClaimDates").EnumerateArray()).GetProperty("date").GetString());
        var details = scheme.GetProperty("ClaimDetails").EnumerateArray().Select(d => d.GetString()!).ToList();
        var uses = scheme.GetProperty("ClaimDetailUses").EnumerateArray().ToList();
        Assert.Equal(details.Count, uses.Count);
        var use = Assert.Single(uses[details.FindIndex(d => d.EndsWith("INV-7"))].EnumerateArray());
        Assert.Equal((6, "C-1", "2026-11-05", 40000m), (use.GetProperty("applicationId").GetInt32(), use.GetProperty("certificateNo").GetString(),
            use.GetProperty("billDate").GetString(), use.GetProperty("amount").GetDecimal()));
        Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Incentives.Staff.BillUses.ClaimsSql);
    }

    [Fact]
    public async Task Lists_include_the_unit_columns_of_the_legacy_rejected_page()
    {
        var up = await SignIn("SC_UP");
        var t = (await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=rejected")).GetProperty("transactions")[0];
        Assert.Equal("UDYAM-UP-01-0000011", t.GetProperty("UdyogAadharNo").GetString());
        Assert.Equal(25, t.GetProperty("TotalEmp").GetInt32());
        Assert.Equal("Male", t.GetProperty("Gender").GetString());
        Assert.Equal("General", t.GetProperty("SocialCategoryName").GetString());
        Assert.True(t.GetProperty("IsCouponUsed").GetBoolean());
        // GSTIN / TAN / UTR are not returned by the procedure; without a MsmePaymentInfo record they are empty.
        Assert.Equal(JsonValueKind.Null, t.GetProperty("GstinNumber").ValueKind);
    }

    [Fact]
    public async Task Rejected_list_adds_gstin_tan_and_utr_from_the_units_payment_records()
    {
        _rows.Add(Row(16, "ZEDMSME000016", state: 9, verification: 4, transaction: 2)); // UP, rejected, Silver below
        _rows[^1]["CertificationType"] = "Silver";
        _host.Sql.Queries[Zed.Portal.Features.Staff.Neft.NeftController.PaymentInfoSql] = _ =>
        [
            new { Id = 1, ZedId = "ZEDMSME000013", Certification = "Bronze", GstinNumber = "09AAAAA0000A1Z5", TanNumber = "DELA00000A", UtrNumber = "UTR13" },
            new { Id = 2, ZedId = "ZEDMSME000016", Certification = "Silver", GstinNumber = "09BBBBB0000B1Z5", TanNumber = (string?)null, UtrNumber = "UTR16-SILVER" },
            new { Id = 3, ZedId = "ZEDMSME000016", Certification = "Gold", GstinNumber = "09CCCCC0000C1Z5", TanNumber = (string?)null, UtrNumber = "UTR16-GOLD" },
        ];
        var up = await SignIn("SC_UP");
        var list = (await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=rejected")).GetProperty("transactions");
        var byZed = list.EnumerateArray().ToDictionary(t => t.GetProperty("ZedId").GetString()!);
        Assert.Equal("09AAAAA0000A1Z5", byZed["ZEDMSME000013"].GetProperty("GstinNumber").GetString());
        Assert.Equal("DELA00000A", byZed["ZEDMSME000013"].GetProperty("TanNumber").GetString());
        Assert.Equal("UTR13", byZed["ZEDMSME000013"].GetProperty("UtrNumber").GetString());
        // The payment of the row's own level, although a later one exists for another level.
        Assert.Equal("UTR16-SILVER", byZed["ZEDMSME000016"].GetProperty("UtrNumber").GetString());

        // One lookup for the listed units only (the coordinator's state, rejected).
        var lookup = Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.Neft.NeftController.PaymentInfoSql);
        Assert.Equal("""["ZEDMSME000013","ZEDMSME000016"]""", FakeSql.Arg(lookup.Args, "ZedIds"));

        // The New and Approved lists do not need it.
        await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=new");
        Assert.False((await up.GetFromJsonAsync<JsonElement>("/api/staff/neft/transactions?list=approved")).GetProperty("transactions")[0].TryGetProperty("UtrNumber", out _));
        Assert.Single(_host.Sql.Calls, c => c.Name == Zed.Portal.Features.Staff.Neft.NeftController.PaymentInfoSql);
    }

    [Fact]
    public async Task Approve_records_the_payment_with_database_values_audits_and_mails_the_msme()
    {
        var up = await SignIn("SC_UP");
        var r = await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011", date: "2026-01-05", amount: "40000.5"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var call = Assert.Single(Updates);
        Assert.Equal("1", FakeSql.Arg(call, "Status"));
        Assert.Equal("11", FakeSql.Arg(call, "TransactionId"));
        Assert.Equal("ZEDMSME000011", FakeSql.Arg(call, "ZedId"));
        Assert.Equal("2026-01-05", FakeSql.Arg(call, "DateOfReceiptOfPayment"));
        Assert.Equal("UTR123456", FakeSql.Arg(call, "ApproverReferenceNo"));
        Assert.Equal("40000.50", FakeSql.Arg(call, "ApproverAmount"));

        var history = Assert.Single(_host.Sql.Calls, c => c.Name.StartsWith("INSERT INTO MsmeHistory"));
        Assert.Contains("SC_UP", FakeSql.Arg(history.Args, "Descrip"));
        Assert.Equal("ZEDMSME000011", FakeSql.Arg(history.Args, "ZedId"));

        var mail = Assert.Single(_host.Email.Sent);
        Assert.Equal("msme@acme.test", mail.To);
        Assert.Contains("ZEDMSME000011", mail.Subject);
        Assert.Contains("Acme &amp; &lt;i&gt;Sons&lt;/i&gt;", mail.HtmlBody);
        Assert.Contains("40000.50", mail.HtmlBody);
        Assert.Contains("05-Jan-2026", mail.HtmlBody);
    }

    [Fact]
    public async Task Approve_is_refused_for_another_state_or_a_mismatched_zed_id()
    {
        var mh = await SignIn("SC_MH");
        Assert.Equal(HttpStatusCode.NotFound, (await mh.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011"))).StatusCode);
        var up = await SignIn("SC_UP");
        Assert.Equal(HttpStatusCode.NotFound, (await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000012"))).StatusCode);
        Assert.Empty(Updates);
        Assert.Empty(_host.Email.Sent);
    }

    [Theory]
    [InlineData(13)] // rejected
    [InlineData(15)] // already approved
    public async Task A_transaction_is_approved_only_once(int id)
    {
        var up = await SignIn("SC_UP");
        var r = await up.PostAsJsonAsync($"/api/staff/neft/transactions/{id}/approve", Approval($"ZEDMSME0000{id}"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("This transaction has already been processed.", await r.ProblemTitle());
        // Reimbursed rows are not in the "new" list at all.
        Assert.Equal(HttpStatusCode.NotFound, (await up.PostAsJsonAsync("/api/staff/neft/transactions/14/approve", Approval("ZEDMSME000014"))).StatusCode);
        Assert.Empty(Updates);
    }

    [Fact]
    public async Task Second_approval_after_the_status_moved_is_refused()
    {
        var up = await SignIn("SC_UP");
        Assert.Equal(HttpStatusCode.OK, (await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011"))).StatusCode);
        // What the procedure does for Status=1.
        _rows[0]["TransactionStatus"] = 1;
        _rows[0]["VerificationStatus"] = 6;
        Assert.Equal(HttpStatusCode.NotFound, (await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011"))).StatusCode);
        Assert.Single(Updates);
    }

    [Theory]
    [InlineData("2999-01-01", "UTR1", "100")]       // future date
    [InlineData("05/01/2026", "UTR1", "100")]       // not ISO
    [InlineData(null, "", "100")]                   // no reference
    [InlineData(null, "<script>", "100")]           // bad reference
    [InlineData(null, "UTR1", "0")]
    [InlineData(null, "UTR1", "-5")]
    [InlineData(null, "UTR1", "12.345")]
    [InlineData(null, "UTR1", "1e5")]
    [InlineData(null, "UTR1", "50000.01")]          // more than the unit paid
    public async Task Invalid_payment_details_are_refused(string? date, string reference, string amount)
    {
        var up = await SignIn("SC_UP");
        var r = await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011", date, reference, amount));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(Updates);
    }

    [Fact]
    public async Task An_old_row_is_paid_at_most_its_eligible_amount()
    {
        // Admin review (2026-12-18): an invoice of 50,000 with 30,000 eligible could be paid 40,000.
        _rows.Single(r => (int)r["TransactionId"]! == 11)["EligibleAmount"] = "30000.00";
        var up = await SignIn("SC_UP");
        var r = await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011", amount: "40000"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("eligible amount", await r.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(Updates);
        Assert.Equal(HttpStatusCode.OK, (await up.PostAsJsonAsync("/api/staff/neft/transactions/11/approve", Approval("ZEDMSME000011", amount: "30000"))).StatusCode);
    }
}
