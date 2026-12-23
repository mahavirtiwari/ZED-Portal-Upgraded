using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Portal.Features.Payments;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-23 ("Ip is not whitelisted" at a payment): a refusal by the GSTIN service itself is told as that, not as a wrong GSTIN.</summary>
public sealed class GstinServiceFaultTests
{
    private readonly FakeSql _sql = new();
    private readonly ErrorLog _log = new();

    /// <summary>Answers as SP_MSME_VALIDATE_GSTIN_PROTEAN: Status S without a reason is valid; otherwise the reason is the message.</summary>
    private Task<GstinResult> Verify(Func<HttpResponseMessage> answer, CancellationToken ct = default)
    {
        _sql.Procs["SP_MSME_VALIDATE_GSTIN_PROTEAN"] = args =>
        {
            var reason = FakeSql.Arg(args, "Reason") as string ?? "";
            return FakeSql.Arg(args, "Status") as string == "S" && reason.Length == 0
                ? FakeSql.Sets([new { StatusCode = 1, StatusMessage = "Your Unit Details are Matched" }])
                : FakeSql.Sets([new { StatusCode = 0, StatusMessage = reason.Length > 0 ? reason : "GSTIN Validation Failed or Inactive" }]);
        };
        var protean = new FakeHttp { Respond = _ => answer() };
        return new ProteanGstinVerifier(new HttpClient(new FakeHttp.Handler(protean)), _sql, new PortalSettings(_sql, NullLogger<PortalSettings>.Instance),
            Options.Create(new ProteanGstinOptions { Url = "https://protean.example.test/gstin", UserId = "the-user", Password = "the-secret" }), _log)
            .VerifyAsync("ZEDM000001", "Silver", "09ABCDE1234F1Z5", ct);
    }

    private static HttpResponseMessage Json(string status, string reason, HttpStatusCode http = HttpStatusCode.OK) =>
        new(http) { Content = new StringContent(JsonSerializer.Serialize(new { Status = status, Reason = reason, Error_Cd = "E1" })) };

    [Theory]
    [InlineData("Ip is not whitelisted")]
    [InlineData("IP not white-listed")]
    [InlineData("Invalid UserID or Password")]
    [InlineData("Unauthorized access")]
    [InlineData("Service temporarily unavailable")]
    [InlineData("Request timed out")]
    public async Task A_refusal_of_the_service_is_not_shown_as_its_own_words_but_kept_and_logged(string reason)
    {
        var r = await Verify(() => Json("F", reason));

        Assert.False(r.Valid);
        Assert.Equal(ProteanGstinVerifier.Unavailable, r.Message);
        Assert.Equal(reason, FakeSql.Arg(Assert.Single(_sql.Calls, c => c.Name == "SP_MSME_VALIDATE_GSTIN_PROTEAN").Args, "Reason"));
        var line = Assert.Single(_log.Errors);
        Assert.Contains(reason, line);
        Assert.DoesNotContain("the-secret", line);
    }

    [Theory]
    [InlineData("Invalid GSTIN")]
    [InlineData("No records found for the GSTIN")]
    [InlineData("GSTIN is cancelled")]
    [InlineData("Recipient GSTIN is suspended")]
    [InlineData("")]
    public async Task An_answer_about_the_gstin_is_shown_as_before(string reason)
    {
        var r = await Verify(() => Json("F", reason));

        Assert.Equal(new GstinResult(false, reason.Length > 0 ? reason : "GSTIN Validation Failed or Inactive"), r);
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public async Task A_valid_gstin_passes()
    {
        Assert.Equal(new GstinResult(true, "Your Unit Details are Matched"), await Verify(() => Json("S", "")));
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public async Task An_outage_never_verifies_the_gstin()
    {
        Func<HttpResponseMessage>[] outages =
        [
            () => new(HttpStatusCode.OK) { Content = new StringContent("<html>Maintenance</html>") },
            () => new(HttpStatusCode.OK) { Content = new StringContent("{}") },
            () => new(HttpStatusCode.Forbidden) { Content = new StringContent("Forbidden") },
            () => Json("F", "Something else", HttpStatusCode.InternalServerError),
            () => throw new HttpRequestException("No connection"),
            () => throw new TaskCanceledException("Timeout"),
        ];
        foreach (var o in outages) Assert.Equal(new GstinResult(false, ProteanGstinVerifier.Unavailable), await Verify(o));
        Assert.Equal(outages.Length, _log.Errors.Count);
    }

    [Fact]
    public async Task A_page_the_unit_left_is_not_an_outage()
    {
        using var left = new CancellationTokenSource();
        await left.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Verify(() => throw new TaskCanceledException(), left.Token));
        Assert.Empty(_log.Errors);
    }

    private sealed class ErrorLog : ILogger<ProteanGstinVerifier>
    {
        public ConcurrentQueue<string> Errors { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> formatter)
        {
            if (level == LogLevel.Error) Errors.Enqueue(formatter(state, ex));
        }
    }
}
