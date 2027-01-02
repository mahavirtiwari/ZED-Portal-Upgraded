using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Msme;

/// <summary>MSME login and password reset (<see cref="MsmePasswordResets"/>). Port of MsmeController Login / ResetPassword / ChangePassword.</summary>
[ApiController]
[Route("api/msme/auth")]
public sealed class MsmeAuthController(
    ISqlExecutor db,
    ICaptchaVerifier captcha,
    ILogger<MsmeAuthController> log) : ControllerBase
{
    public sealed record LoginRequest(string UserId, string Password, string? CaptchaToken);

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    [LoginAudit(LoginChannels.Web, "MSME")]
    public async Task<ActionResult<CurrentUserResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.UserId) || string.IsNullOrEmpty(req.Password))
            return this.Problem400("Please enter your ZED ID and password.");
        if (!await captcha.VerifyAsync(req.CaptchaToken, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            return this.Problem400("Invalid Captcha.");
        var userId = req.UserId.Trim();
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        var login = await passwords.BeginLoginAsync(userId, req.Password, ct);
        var sets = await db.QueryProcMultipleAsync("SP_GET_USER_DETAILS", new { UserId = userId, Password = login.ProcedurePassword }, ct);
        var row = sets[0].FirstOrDefault();
        if (row is null)
        {
            // 2026-12-19 (security review M-07): a lock by wrong passwords no longer ends the account's open sessions: anyone
            // could lock a ZED ID and so sign its owner out everywhere, again and again.
            if (Staff.StaffAuthController.IsLocked(sets.Scalar(1)))
                log.LogWarning("MSME login for {UserId} from {Ip}: the account is locked by wrong passwords", userId, HttpContext.Connection.RemoteIpAddress?.ToString());
            // 2027-01-02 (migration 0326): a blocked unit is told why, with its new ZED ID when it has shifted.
            return this.Problem400(await UnitLoginBlocks.MessageAsync(db, userId, login.ProcedurePassword, log, ct) ?? sets.Scalar(1) ?? "Invalid credentials.");
        }
        if (!await passwords.CompleteLoginAsync(login, row, ct))
        {
            log.LogWarning("Blocked login for {UserId}: the password is not the account's own", userId);
            return this.Problem400("Invalid credentials.");
        }

        var roleId = int.TryParse(row.Text("RoleId"), out var r) ? r : 0;
        // This page is for MSME users only, as before; other roles sign in on the staff login.
        if (roleId != (int)UserRole.Msme)
            return this.Problem400("This login is for MSME users. Please use the staff login page.");

        await db.ExecuteProcAsync("SP_UPDATE_LOGIN",
            new { UserId = row.Text("UserId"), IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(), RoleId = roleId.ToString() }, ct);

        // 2026-12-12: the header names the unit (plant) chosen at registration, not the enterprise.
        var unitName = await UnitNames.OfAsync(db, row.Text("UserId"), null, ct);
        var user = new ZedUser(row.Text("UserId"), row.Text("UserName"), roleId, row.Text("Email"),
            row.Text("MobileNo"), row.Text("StateCode"), row.Text("DistrictCode"), unitName.Length > 0 ? unitName : null);
        await HttpContext.SignInZedUserAsync(user);
        return CurrentUserResponse.From(user);
    }

    public sealed record ForgotPasswordRequest(string UserId);

    public const string ForgotPasswordAnswer = "If the ZED ID is registered, a reset link has been sent to the registered Email ID.";

    /// <summary>
    /// Sends a reset link to the registered e-mail. The answer is the same for every ZED ID and is sent before the
    /// lookup: the lookup, the link and the mail run in the background (<see cref="MsmePasswordResets"/>), so neither
    /// the answer nor its timing tells whether a ZED ID exists.
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PasswordReset)]
    public ActionResult<MessageResponse> ForgotPassword(ForgotPasswordRequest req, [FromServices] IBackgroundWork background)
    {
        var zedId = req.UserId?.Trim();
        if (string.IsNullOrEmpty(zedId)) return this.Problem400("Please enter your ZED ID.");
        if (zedId.Length > 50) return new MessageResponse(ForgotPasswordAnswer);
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        background.Enqueue("MSME password reset request", (sp, stop) => sp.GetRequiredService<MsmePasswordResets>().RequestAsync(zedId, ip, stop));
        return new MessageResponse(ForgotPasswordAnswer);
    }

    public sealed record FindAccountsRequest(string? By, string? Value, string? CaptchaToken);
    public sealed record FindAccountsResponse(IReadOnlyList<MsmeAccountFinder.FoundUnit> Units);
    public sealed record SendResetLinkRequest(string? Ref);
    public sealed record SendResetLinkResponse(string Message, string MaskedEmail);

    /// <summary>
    /// New (2026-11-07): "Forgot password" by ZED ID, PAN or e-mail. The units found, each with an opaque reference, the
    /// unit name, district, state and a partly hidden ZED ID (<see cref="MsmeAccountFinder"/>). Captcha and the reset rate
    /// limit, as the list says which PANs and e-mail addresses are registered.
    /// </summary>
    [HttpPost("forgot-password/find")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PasswordReset)]
    public async Task<ActionResult<FindAccountsResponse>> FindAccounts(FindAccountsRequest req, [FromServices] MsmeAccountFinder finder, CancellationToken ct)
    {
        if (!await captcha.VerifyAsync(req.CaptchaToken, HttpContext.Connection.RemoteIpAddress?.ToString(), ct))
            return this.Problem400("Invalid Captcha.");
        var (units, error) = await finder.FindAsync(req.By, req.Value, ct);
        return error is null ? new FindAccountsResponse(units) : this.Problem400(error);
    }

    /// <summary>The reset link for the unit picked from the list, to its registered e-mail (shown partly hidden).</summary>
    [HttpPost("forgot-password/send")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PasswordReset)]
    public async Task<ActionResult<SendResetLinkResponse>> SendResetLink(SendResetLinkRequest req, [FromServices] MsmeAccountFinder finder,
        [FromServices] MsmePasswordResets resets, CancellationToken ct)
    {
        if (finder.ZedIdOf(req.Ref) is not { } zedId) return this.Problem400("This list has expired. Please search again.");
        var (masked, error) = await resets.SendForChosenUnitAsync(zedId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return masked is null
            ? this.Problem400(error ?? MsmeAccountFinder.NotSent)
            : new SendResetLinkResponse($"A reset link and your ZED ID have been sent to {masked}.", masked);
    }

    public sealed record TokenRequest(string? Token);

    /// <summary>Whether a link can still be used (the reset page asks before showing the form). The token travels in the body.</summary>
    [HttpPost("reset-password/check")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<MessageResponse>> CheckResetLink(TokenRequest req, [FromServices] MsmePasswordResets resets, CancellationToken ct) =>
        await resets.IsOpenAsync(req.Token, ct)
            ? new MessageResponse("Valid")
            : this.Problem400(PasswordResetTokens.InvalidLink);

    public sealed record ResetPasswordRequest(string? Token, string? NewPassword, string? ConfirmPassword);

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<ActionResult<MessageResponse>> ResetPassword(ResetPasswordRequest req, [FromServices] MsmePasswordResets resets, CancellationToken ct)
    {
        if (req.NewPassword != req.ConfirmPassword)
            return this.Problem400("The new password and the confirm password do not match.");
        if (PasswordPolicy.Validate(req.NewPassword) is { } policyError)
            return this.Problem400(policyError);

        var error = await resets.ResetAsync(req.Token, req.NewPassword!, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return error is null ? new MessageResponse("Password reset successful.") : this.Problem400(error);
    }
}
