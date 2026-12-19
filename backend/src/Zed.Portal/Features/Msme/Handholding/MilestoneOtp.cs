using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Email;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>
/// The OTP with which a unit accepts or rejects a handholding milestone (2026-12-16, the user: "For the acceptance and rejection,
/// click will route to the new screen where applicant have to enter OTP. OTP will be delivered to the registered contact person
/// email ID. After entering the OTP, only acceptance will be considered and rejection also."). Six digits to the unit's contact
/// e-mail (the current pledge e-mail, <see cref="RegistrationContactPerson"/>), as the e-mail change OTP: valid 10 minutes, at most
/// 5 mails in 30 minutes, 5 wrong tries, then a new one; only its hash is kept (distributed cache, one per unit), bound to the level,
/// the milestone and the action, and it is used once. The OTP is never logged and never returned.
/// </summary>
public sealed class MilestoneOtp(
    ISqlExecutor db,
    IDistributedCache cache,
    IEmailSender email,
    IHtmlTemplateRenderer templates,
    IOptions<PortalOptions> portal,
    ILogger<MilestoneOtp> log)
{
    public const string Accept = "accept", Reject = "reject";
    public const int MaxSends = 5, MaxFailures = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SendWindow = TimeSpan.FromMinutes(30);
    private static readonly DistributedCacheEntryOptions StateLifetime = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) };

    public static string? Canonical(string? action) => action?.Trim().ToLowerInvariant() switch
    {
        Accept => Accept,
        Reject => Reject,
        _ => null,
    };

    public sealed class State
    {
        public string? Purpose { get; set; }
        public string? OtpHash { get; set; }
        public DateTimeOffset? IssuedUtc { get; set; }
        public DateTimeOffset? WindowStartUtc { get; set; }
        public int Sends { get; set; }
        public int Failures { get; set; }
    }

    /// <param name="Error">Why no OTP was sent (null when sent).</param>
    /// <param name="SentTo">The address the OTP went to.</param>
    public sealed record SendResult(string? Error, string? SentTo);

    private static string Key(string zedId) => "v4:hh-milestone-otp:" + zedId.Trim().ToUpperInvariant();

    /// <summary>
    /// 2026-12-19 (security review L-01): the unit's OTP state is read, changed and written under one lock (every server), so
    /// parallel guesses cannot all read the same failure count and one right OTP cannot pass twice.
    /// </summary>
    private Task<IAsyncDisposable> LockAsync(string zedId, CancellationToken ct) => db.LockAsync(Key(zedId), ct);
    private static string Purpose(string zedId, string level, int milestone, string action) =>
        $"{zedId.Trim().ToUpperInvariant()}|{level}|{milestone}|{action}";
    private static string Hash(string purpose, string otp) => RegistrationSession.HashOtp("hh-milestone|" + purpose, otp);

    /// <summary>The address the unit's OTP goes to: the contact person's e-mail (the pledge e-mail), else the account's e-mail.</summary>
    public async Task<string?> AddressAsync(string zedId, CancellationToken ct)
    {
        var contact = (await RegistrationContactPerson.ReadAsync(db, zedId, log, ct))?.ContactPersonEmail?.Trim();
        if (contact is { Length: > 3 } && contact.Contains('@') && !contact.Any(char.IsWhiteSpace)) return contact;
        return (await PasswordResetTokens.FindMsmeAccountAsync(db, zedId, ct))?.MailAddress;
    }

    /// <summary>Mails a new OTP for the action on the milestone (which must wait for the unit's acceptance).</summary>
    public async Task<SendResult> SendAsync(string zedId, string level, int milestone, string action, CancellationToken ct)
    {
        var status = await HandholdingEligibility.StatusAsync(db, zedId, log, ct);
        if (HandholdingEligibility.Int(status, HandholdingEligibility.CompletionColumn(level, milestone)) != HandholdingEligibility.AwaitingAcceptance)
            return new(string.Format(System.Globalization.CultureInfo.InvariantCulture, HandholdingAcceptance.NotWaiting, milestone), null);
        var address = await AddressAsync(zedId, ct);
        if (address is null) return new("No contact e-mail is registered for your unit. Please contact zed.support@qcin.org.", null);

        var key = Key(zedId);
        await using var gate = await LockAsync(zedId, ct);
        var now = DateTimeOffset.UtcNow;
        var state = await ReadAsync(key, ct) ?? new State();
        if (state.WindowStartUtc is null || now - state.WindowStartUtc > SendWindow)
        {
            state.WindowStartUtc = now;
            state.Sends = 0;
        }
        if (state.Sends >= MaxSends) return new("Too many OTP requests. Please try again after 30 minutes.", null);

        var otp = SecureRandom.Otp();
        var purpose = Purpose(zedId, level, milestone, action);
        state.Purpose = purpose;
        state.OtpHash = Hash(purpose, otp);
        state.IssuedUtc = now;
        state.Sends++;
        state.Failures = 0;
        var name = HandholdingEligibility.Display(level);
        try
        {
            var html = await templates.RenderAsync<ConsultancyMilestoneOtpEmail>(new Dictionary<string, object?>
            {
                [nameof(ConsultancyMilestoneOtpEmail.Otp)] = otp,
                [nameof(ConsultancyMilestoneOtpEmail.ZedId)] = zedId,
                [nameof(ConsultancyMilestoneOtpEmail.Action)] = action,
                [nameof(ConsultancyMilestoneOtpEmail.Level)] = name,
                [nameof(ConsultancyMilestoneOtpEmail.Milestone)] = milestone.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [nameof(ConsultancyMilestoneOtpEmail.MilestoneName)] = HandholdingEligibility.MilestoneName(milestone),
                [nameof(ConsultancyMilestoneOtpEmail.PublicBaseUrl)] = portal.Value.PublicBaseUrl,
            });
            var verb = action == Accept ? "accept" : "reject";
            await email.SendAsync(new EmailMessage(address, $"OTP to {verb} {name} handholding milestone {milestone} - {zedId}", html, EmailProfiles.Otp), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Handholding milestone OTP for {ZedId} could not be sent", zedId);
            return new("We could not send the OTP right now. Please try again after some time.", null);
        }
        await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(state), StateLifetime, ct);
        log.LogInformation("Handholding milestone OTP sent for {ZedId}: {Level} milestone {Milestone}, {Action}", zedId, level, milestone, action);
        return new(null, address);
    }

    /// <summary>Checks the OTP for the action on the milestone and uses it up; null when right, else the message to show.</summary>
    public async Task<string?> VerifyAsync(string zedId, string level, int milestone, string action, string? otp, CancellationToken ct)
    {
        var key = Key(zedId);
        await using var gate = await LockAsync(zedId, ct);
        var state = await ReadAsync(key, ct);
        var purpose = Purpose(zedId, level, milestone, action);
        if (state?.OtpHash is null || state.IssuedUtc is null || state.Purpose != purpose) return "Please request an OTP first.";
        if (DateTimeOffset.UtcNow - state.IssuedUtc > Lifetime) return "The OTP has expired. Please request a new one.";
        if (state.Failures >= MaxFailures) return "Too many wrong attempts. Please request a new OTP.";
        var typed = (otp ?? "").Trim();
        if (typed.Length == 0 || !string.Equals(Hash(purpose, typed), state.OtpHash, StringComparison.Ordinal))
        {
            state.Failures++;
            await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(state), StateLifetime, ct);
            return state.Failures >= MaxFailures ? "Too many wrong attempts. Please request a new OTP." : "Invalid OTP.";
        }
        // Used once: the next action needs a new OTP (the send count stays for the 30-minute window).
        state.OtpHash = null;
        state.IssuedUtc = null;
        state.Purpose = null;
        await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(state), StateLifetime, ct);
        return null;
    }

    private async Task<State?> ReadAsync(string key, CancellationToken ct)
    {
        var bytes = await cache.GetAsync(key, ct);
        if (bytes is null) return null;
        try
        {
            return JsonSerializer.Deserialize<State>(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
