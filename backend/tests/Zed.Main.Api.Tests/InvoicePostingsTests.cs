using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Finance;
using Zed.Core.Http;
using Zed.Core.Payments;
using Zed.Portal.Features.Payments;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-29 (rule 8): what is sent to the finance system with the Admin's Invoices switch on, off, and on without an account.</summary>
public sealed class InvoicePostingsTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0);

    private readonly FakeSql _main = new(), _consultancy = new(), _surveillance = new();
    private readonly InvoicesOnSettings _settings = new();
    private readonly List<string> _posted = [];
    private readonly List<InvoicePostings.ResponseRow> _responses = [];
    private ErpOptions _account = new() { TenantId = "t", ClientId = "c", ClientSecret = "s", CompanyBaseUrl = "https://erp.example.test/company" };
    private HttpStatusCode _answer = HttpStatusCode.Created;

    public InvoicePostingsTests()
    {
        _settings.Values[InvoicePostings.OnSinceKey] = "2026-12-29T08:00:00";
        _settings.Values[InvoicePostings.FirstOnKey] = "2026-12-01T08:00:00";
        foreach (var name in new[] { "", "SURVEILLANCE_", "CONSULTANCY_" })
        {
            _main.Procs[$"SP_API_FINANCE_{name}GET_INVOICE_DETAILS"] = _ => FakeSql.Sets([new { TADA_Invoice_No = "ZEDM/2627/7", Quantity = 1 }]);
            _main.Procs[$"SP_API_FINANCE_{name}GET_RECEIPT_DETAILS"] = _ => FakeSql.Sets([new { Applied_to_invoice = "ZEDM/2627/7", Amount_Received = 1180m }]);
        }
        _main.Procs["SP_API_FINANCE_GET_UNIT_DETAILS"] = _ => FakeSql.Sets([new { Lab_ID = "ZEDM000001" }]);
        _main.Queries["SELECT TOP (1) TadaInvoiceNo"] = _ => [new { TadaInvoiceNo = "ZEDM/2627/7" }];
        // The answers the service records are read back, as from ApiFinanceUnitDetailsResponse.
        _main.Procs["SP_API_FINANCE_UNIT_DETAILS_RESPONSE"] = a =>
        {
            _responses.Add(new(FakeSql.Arg(a, "ZedId")!, FakeSql.Arg(a, "Certification")!, FakeSql.Arg(a, "ModuleName")!,
                int.TryParse(FakeSql.Arg(a, "LatestMileStoneNo"), out var m) ? m : 0, FakeSql.Arg(a, "ApiType"), FakeSql.Arg(a, "StatusCode"),
                FakeSql.Arg(a, "SuccessResponse"), FakeSql.Arg(a, "ErrorResponse"), Now));
            return FakeSql.Sets();
        };
        _main.Queries["SELECT ZedId, Certification, ModuleName, MileStoneNo"] = _ => _responses;
    }

    private void Paid(FakeSql db, int id, DateTime on, int? milestone = null, string invoiceNo = "ZEDM/2627/7", string udyam = "UDYAM-KA-03-0000001") =>
        db.Queries["SELECT x.Id"] = a => [new InvoicePostings.PaymentRow(id, "ZEDM000001", "Acme Unit 1", "Silver", milestone, invoiceNo, on, udyam)];

    private InvoicePostings Service()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new PortalHost(PortalSystem.Main));
        services.AddSingleton<ISqlExecutor>(_main);
        services.AddKeyedSingleton<ISqlExecutor>("Consultancy", _consultancy);
        services.AddKeyedSingleton<ISqlExecutor>("Surveillance", _surveillance);
        var finance = new ErpFinanceService(new HttpClient(new Erp(this)), _main, Options.Create(_account), _settings, NullLogger<ErpFinanceService>.Instance);
        return new InvoicePostings(services.BuildServiceProvider(), _main, _settings, Options.Create(_account), finance, NullLogger<InvoicePostings>.Instance);
    }

    [Fact]
    public async Task On_a_payment_that_never_reached_the_finance_system_is_sent_once_for_each_module()
    {
        Paid(_main, 1, Now.AddHours(-1));
        Paid(_consultancy, 2, Now.AddHours(-1), milestone: 2);
        Paid(_surveillance, 3, Now.AddHours(-1));
        Assert.Equal(3, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(["Import_Customer_Data_Excel", "Import_Invoice_Data_Excel", "Import_Invoice_Data_Excel", "Import_Invoice_Data_Excel",
            "Import_Receipt_Data_Excel", "Import_Receipt_Data_Excel", "Import_Receipt_Data_Excel"], _posted.Order());
        Assert.Contains(_responses, r => r is { ModuleName: "CONSULTANCY", MileStoneNo: 2, StatusCode: "Created" });

        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(7, _posted.Count);
        Assert.Empty(await Service().ListAsync(Now.AddDays(-1), default));
    }

    [Fact]
    public async Task Off_nothing_is_sent_or_even_looked_up()
    {
        _settings.Values.Remove(InvoiceSettings.EnabledKey);
        Paid(_main, 1, Now.AddHours(-1));
        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Empty(_posted);
        Assert.Empty(_main.Calls);
    }

    [Fact]
    public async Task On_without_an_account_payments_wait_and_go_once_it_is_entered()
    {
        Paid(_main, 1, Now.AddHours(-1));
        var complete = _account;
        _account = new ErpOptions { TenantId = "t" };
        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Empty(_responses);
        Assert.Null(Assert.Single(await Service().ListAsync(Now.AddDays(-1), default)).Problem);

        _account = complete;
        Assert.Equal(1, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(3, _posted.Count);
    }

    [Fact]
    public async Task A_refused_invoice_is_not_repeated_by_itself_but_shown_and_sent_again_by_the_Admin()
    {
        Paid(_main, 1, Now.AddHours(-1));
        _answer = HttpStatusCode.BadRequest;
        await Service().SendWaitingAsync(Now, default);
        var refused = _posted.Count;
        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(refused, _posted.Count);
        Assert.Equal("BadRequest: Customer is blocked", Assert.Single(await Service().ListAsync(Now.AddDays(-1), default)).Problem);

        _answer = HttpStatusCode.Created;
        var after = await Service().SendAgainAsync("ZED", 1, default);
        Assert.True(after!.InvoiceSent && after.ReceiptSent);
        Assert.Empty(await Service().ListAsync(Now.AddDays(-1), default));
        Assert.Null(await Service().SendAgainAsync("ZED", 1, default));   // no longer in the list
    }

    [Fact]
    public async Task The_answers_of_an_earlier_payment_of_the_level_do_not_count_for_the_next_one()
    {
        Paid(_surveillance, 9, Now.AddHours(-1));
        foreach (var type in new[] { "InvoiceData", "ReceiptData" })
            _responses.Add(new("ZEDM000001", "Silver", "SURVEILLANCE", 0, type, "Created", "{}", null, Now.AddDays(-300)));
        Assert.False(Assert.Single(await Service().ListAsync(Now.AddYears(-1), default)).InvoiceSent);
        Assert.Equal(1, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(2, _posted.Count);
    }

    [Fact]
    public async Task Test_units_and_payments_of_the_last_minutes_are_left_alone()
    {
        Paid(_main, 1, Now.AddHours(-1), udyam: InvoiceSetup.DefaultExcludedUdyam[0]);
        Paid(_surveillance, 3, Now.AddMinutes(-2));
        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Empty(_posted);
        Assert.Equal("SURVEILLANCE", Assert.Single(await Service().ListAsync(Now.AddDays(-1), default)).Module);
    }

    [Fact]
    public async Task Switched_on_before_this_was_recorded_counts_from_now()
    {
        _settings.Values.Remove(InvoicePostings.OnSinceKey);
        _settings.Values.Remove(InvoicePostings.FirstOnKey);
        Paid(_main, 1, Now.AddHours(-1));
        Assert.Equal(0, await Service().SendWaitingAsync(Now, default));
        Assert.Equal(("2026-12-29T12:00:00", "2026-12-29T12:00:00"), (_settings.Values[InvoicePostings.OnSinceKey], _settings.Values[InvoicePostings.FirstOnKey]));
        Assert.Empty(_posted);
    }

    [Theory]
    [InlineData(ErpDocument.Customer)]
    [InlineData(ErpDocument.Invoice)]
    [InlineData(ErpDocument.Receipt)]
    public async Task A_payment_made_while_invoices_were_off_is_never_sent(ErpDocument document)
    {
        _main.Queries["SELECT TOP (1) TadaInvoiceNo"] = _ => [new { TadaInvoiceNo = (string?)null }];
        _main.Procs["SP_API_FINANCE_GET_INVOICE_DETAILS"] = _ => FakeSql.Sets([new { TADA_Invoice_No = (string?)null, Quantity = 1 }]);
        _main.Procs["SP_API_FINANCE_GET_RECEIPT_DETAILS"] = _ => FakeSql.Sets([new { Applied_to_invoice = "", Amount_Received = 1180m }]);
        await new ErpFinanceService(new HttpClient(new Erp(this)), _main, Options.Create(_account), _settings, NullLogger<ErpFinanceService>.Instance)
            .PushAsync(new ErpPush("ZEDM000001", "Silver", document));
        Assert.Empty(_posted);
        Assert.Empty(_responses);
    }

    [Fact]
    public void The_receipt_shows_the_invoice_number_of_all_three_fees_and_no_line_without_one()
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Total"] = "1000", ["TaDaInvoiceNo"] = "ZEDS/2627/4" };
        var lines = new[] { PaymentSummary.Lines(row), SurveillancePaymentSummary.Lines(row), Zed.Portal.Features.Payments.Consultancy.ConsultancyPaymentSummary.Lines(row) };
        Assert.All(lines, l => Assert.Equal(("Invoice Number", "ZEDS/2627/4"), (l[0].Label, l[0].Value)));
        row["TaDaInvoiceNo"] = null;
        Assert.DoesNotContain(PaymentSummary.Lines(row), l => l.Label == "Invoice Number");
    }

    private sealed class Erp(InvoicePostingsTests test) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "login.microsoftonline.com")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = "token" }) });
            test._posted.Add(request.RequestUri.Segments[^1]);
            return Task.FromResult(new HttpResponseMessage(test._answer)
            {
                Content = new StringContent(test._answer == HttpStatusCode.Created ? "{}" : """{"error":{"code":"x","message":"Customer is blocked"}}"""),
            });
        }
    }
}
