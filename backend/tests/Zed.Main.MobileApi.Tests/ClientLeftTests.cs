using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>
/// 2026-12-10 (zedv3 server log, 8 Dec: "Mobile call /msme/SubmitEvidenceV2 failed" with ConnectionResetException "The client has
/// disconnected"): a phone that loses its connection while sending is a warning, not a server error.
/// </summary>
public sealed class ClientLeftTests
{
    [Fact]
    public void A_reset_connection_or_a_cut_off_body_of_an_aborted_request_is_the_app_leaving()
    {
        var aborted = new DefaultHttpContext();
        using var cts = new CancellationTokenSource();
        aborted.RequestAborted = cts.Token;
        cts.Cancel();
        var open = new DefaultHttpContext();

        Assert.True(LegacyErrorsAttribute.ClientLeft(new ConnectionResetException("The client has disconnected"), open));
        Assert.True(LegacyErrorsAttribute.ClientLeft(new IOException("read", new ConnectionResetException("reset")), open));
        Assert.True(LegacyErrorsAttribute.ClientLeft(new IOException("Unexpected end of request content."), aborted));
        Assert.False(LegacyErrorsAttribute.ClientLeft(new IOException("disk full"), open));
        Assert.False(LegacyErrorsAttribute.ClientLeft(new InvalidOperationException("bug"), aborted));
    }
}
