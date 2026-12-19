using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zed.Core.Email;

namespace Zed.Main.Api.Tests;

/// <summary>
/// 2026-12-10 (zedv3 server log, 4 Dec: "Registration OTP mail … failed" with MailKit's SslHandshakeException "the SSL certificate
/// presented by the server is not trusted"): its inner exception was the request's cancellation (the visitor left during the TLS
/// handshake). The sender says it as a cancellation, so the callers' "not a cancellation" filters do not log it as a mail error.
/// </summary>
public sealed class SmtpCancelTests
{
    [Fact]
    public async Task A_request_cancelled_during_the_TLS_handshake_is_a_cancellation_not_a_mail_error()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        // A mail server that offers STARTTLS, agrees to it, then never answers the TLS handshake.
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(stop.Token);
            var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII);
            async Task Say(string line) => await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), stop.Token);
            await Say("220 test ESMTP");
            while (await reader.ReadLineAsync(stop.Token) is { } line)
            {
                if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)) await Say("250-test\r\n250 STARTTLS");
                else if (line.StartsWith("STARTTLS", StringComparison.OrdinalIgnoreCase)) { await Say("220 go ahead"); break; }
                else await Say("250 ok");
            }
            try { await Task.Delay(Timeout.Infinite, stop.Token); } catch (OperationCanceledException) { /* the test ends */ }
        });
        try
        {
            var sender = new SmtpEmailSender(Options.Create(new EmailOptions()), NullLogger<SmtpEmailSender>.Instance);
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var message = new EmailMessage("someone@example.com", "OTP", "<p>1</p>",
                Server: new SmtpProfile { Host = "127.0.0.1", Port = port, UseStartTls = true, From = "no-reply@example.com" });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(message, cancel.Token));
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            try { await server; } catch (Exception) { /* closed */ }
        }
    }

    /// <summary>2026-12-19 (security audit I-05): Email:RequireTls refuses a connection without TLS; off, as before (Auto).</summary>
    [Theory]
    [InlineData(true, 587, false, MailKit.Security.SecureSocketOptions.StartTls)]
    [InlineData(false, 25, false, MailKit.Security.SecureSocketOptions.Auto)]
    [InlineData(false, 465, false, MailKit.Security.SecureSocketOptions.Auto)]
    [InlineData(false, 587, true, MailKit.Security.SecureSocketOptions.StartTls)]
    [InlineData(false, 25, true, MailKit.Security.SecureSocketOptions.StartTls)]
    [InlineData(false, 465, true, MailKit.Security.SecureSocketOptions.SslOnConnect)]
    public void Tls_is_required_only_when_the_setting_says_so(bool startTls, int port, bool require, MailKit.Security.SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpEmailSender.TlsMode(startTls, port, require));
}
