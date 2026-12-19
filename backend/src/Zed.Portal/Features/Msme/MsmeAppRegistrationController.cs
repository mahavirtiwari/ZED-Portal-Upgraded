using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Distributed;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;

namespace Zed.Portal.Features.Msme;

/// <summary>Settings <c>MsmeAppRegistration:*</c> (docs/MOBILE-API.md, "MSME app registration").</summary>
public sealed class MsmeAppRegistrationOptions
{
    public const string Section = "MsmeAppRegistration";

    /// <summary>
    /// The plant check and the OTP mail are accepted only from an address whose captcha passed in the last 30 minutes.
    /// The app sends no session, so the address is the only link between its calls; switch off only if users behind
    /// changing carrier addresses cannot finish (the per-e-mail and per-address limits still apply).
    /// </summary>
    public bool RequireCaptchaFromSameIp { get; set; } = true;

    /// <summary>
    /// 2026-12-19 (security review L-06): the app's "Forgot password" search (Msme/FindAccounts) has no captcha, and its list
    /// tells which PANs and e-mail addresses are registered (with the unit names). True: the answer is the same for every
    /// search ("if registered, a reset link has been sent"), and the reset link goes to the registered e-mail of each unit
    /// found, in the background. The app (2.0) shows that answer as its message; its unit list is then not used. False
    /// (default, as before): the list, limited per address and per searched value per day.
    /// </summary>
    public bool FindAccountsNeutral { get; set; }
}

/// <summary>
/// The MSME app's registration (store app code base, docs/mobile/MSME-APP.md): <c>Msme/ValidateCaptcha</c>,
/// <c>Msme/ValidatePlantAndActivity</c>, <c>Msme/SendPledgeEmailOtp</c>, <c>Msme/VerifyPledgeEmailOtp</c> and
/// <c>Msme/FinalSubmit</c> on the main portal, JSON bodies, <c>{status, errorMessage}</c> answers, no cookies or session.
/// <para>
/// The legacy actions trusted the app: FinalSubmit stored whatever Udyam details, plant and activity it posted, without
/// checking that the pledge e-mail had been verified. Here FinalSubmit needs an OTP-verified pledge e-mail, fetches the
/// Udyam record itself (the number and mobile from the request; the app's own Udyam copy is ignored), finds the chosen
/// plant and activity in it, re-checks eligibility and registers through <see cref="MsmeRegistrationService"/>, the same
/// code as the web pages. The OTP is 4 characters (the app's field takes 4 capitals), valid 10 minutes, 5 wrong attempts,
/// 5 mails per address in 30 minutes; the state lives on the server, keyed by the e-mail address, as the app sends nothing else.
/// </para>
/// </summary>
public sealed class MsmeAppRegistrationController(
    IAppCaptchaVerifier captcha,
    IUdyamClient udyam,
    AppRegistrationStore store,
    MsmeRegistrationService registration,
    IConfiguration config,
    ILoggerFactory loggers) : LegacyMobileController
{
    public const string AuditCategory = "Zed.Audit.MsmeAppRegistration";
    public const string InvalidData = "Invalid Data, please select details again";
    public const string CaptchaFirst = "Please verify the captcha again.";
    public const string EmailNotVerified = "Please verify your Email ID.";
    public const string UamNotSupported = "Registration with Udyog Aadhaar (UAM) is no longer supported. Please register with your Udyam Registration Number.";

    private const int MaxOtpSends = 5, MaxOtpFailures = 5;
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SendWindow = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan VerifiedFor = TimeSpan.FromMinutes(30);

    private readonly ILogger audit = loggers.CreateLogger(AuditCategory);
    private readonly ILogger log = loggers.CreateLogger<MsmeAppRegistrationController>();

    private MsmeAppRegistrationOptions Options =>
        config.GetSection(MsmeAppRegistrationOptions.Section).Get<MsmeAppRegistrationOptions>() ?? new();

    private static ContentResult Success() => LegacyJson(ServiceResponse.Ok());

    /// <summary>MsmeController.ValidateCaptcha: the app's SafetyNet reCAPTCHA token (Recaptcha:AppSecretKey).</summary>
    [HttpPost("/Msme/ValidateCaptcha")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> ValidateCaptcha(string? token, CancellationToken ct)
    {
        if (!await captcha.VerifyAsync(token, ClientIp, ct))
        {
            Audit("captcha refused", null);
            return Fail("Invalid Captcha.");
        }
        await store.MarkCaptchaAsync(ClientIp, ct);
        return Success();
    }

    /// <summary>
    /// V4, for the ZED MSME app 2.0 (React Native): the Udyam record of the number and its registered mobile, fetched by the
    /// server. The old app read the Udyam service itself with the access key built in (SECURITY-FINDINGS #132). The new
    /// app has no captcha: the lookup is limited per address (Sensitive) and to <see cref="MaxLookupFailures"/> failed
    /// lookups per Udyam number in 30 minutes (guessing the mobile); a successful one counts as the address's captcha pass
    /// for the plant check and the OTP mail. Only what the app shows is returned; FinalSubmit looks the record up again.
    /// </summary>
    [HttpPost("/Msme/LookupUdyam")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> LookupUdyam(string? udyamNumber, string? mobileNo, CancellationToken ct)
    {
        var regNo = (udyamNumber ?? "").Trim().ToUpperInvariant();
        var mobile = (mobileNo ?? "").Trim();
        if (!MsmeRegistrationController.UdyamPattern().IsMatch(regNo)) return Fail("Please enter a valid Udyam Registration Number.");
        if (!MsmeRegistrationController.MobilePattern().IsMatch(mobile)) return Fail("Please enter a valid 10 digit mobile number.");

        using var gate = await store.LockAsync(LookupKey(regNo), ct);
        var failures = await store.LookupFailuresAsync(regNo, ct);
        if (failures >= MaxLookupFailures)
        {
            Audit("Udyam lookup refused (too many failures)", regNo);
            return Fail(TooManyLookups);
        }

        var (lookup, error) = await MsmeRegistrationController.LookupUdyamAsync(udyam, regNo, mobile, log, ct);
        if (lookup is null)
        {
            // The Udyam service being down is not the user's guess.
            if (error != MsmeRegistrationController.UdyamUnavailable) await store.SaveLookupFailuresAsync(regNo, failures + 1, ct);
            Audit($"Udyam lookup refused ({error})", regNo);
            return Fail(error!);
        }

        await store.MarkCaptchaAsync(ClientIp, ct);
        // 2026-11-17: the plants (with their addresses) for the plant step's same-address check.
        await store.SavePlantsAsync(regNo, lookup.Plants, ct);
        Audit("Udyam lookup", regNo);
        var basic = lookup.BasicDetails;
        // Registered plants and activities the scheme does not cover come marked, to be greyed out with the reason.
        var (plants, activities) = await registration.MarkChoicesAsync(regNo, lookup, ct);
        return LegacyJson(new
        {
            status = "1",
            BasicDetails = LookupShown.Where(basic.ContainsKey).ToDictionary(k => k, k => basic[k]),
            Plants = plants,
            Activities = activities,
        });
    }

    public const int MaxLookupFailures = 5;
    public const string TooManyLookups = "Too many attempts for this Udyam Registration Number. Please try again after 30 minutes.";

    /// <summary>The Udyam fields the app shows (enterprise box, summary); the rest of the record stays on the server.</summary>
    private static readonly string[] LookupShown =
    [
        "UdyogAadharNo", "EnterpriseName", "OwnerName", "EnterpriseType", "SocialCategory", "Gender",
        "Address", "state_name", "DISTRICT_NAME", "PINCode", "MajorActivity",
    ];

    private static string LookupKey(string regNo) => "udyam-lookup:" + regNo;

    /// <summary>MsmeController.ValidatePlantAndActivity: SP_MSME_VALIDATE_UDYAM_DETAILS for the chosen plant and activity.</summary>
    [HttpPost("/Msme/ValidatePlantAndActivity")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> ValidatePlantAndActivity(string? udyogAadharNo, string? plantIdNo, string? twoDigitActivity, CancellationToken ct)
    {
        if (!await CaptchaPassedAsync(ct)) return Fail(CaptchaFirst);
        var regNo = (udyogAadharNo ?? "").Trim().ToUpperInvariant();
        if (!MsmeRegistrationController.UdyamPattern().IsMatch(regNo) || Clean(plantIdNo, 50) is not { } plant || Clean(twoDigitActivity, 200) is not { } activity)
            return Fail(InvalidData);

        if (await registration.CheckEligibilityAsync(regNo, plant, activity, emailId: null, ClientIp, ct) is { } error)
        {
            Audit($"plant check refused: {error}", regNo);
            return Fail(error);
        }
        // 2026-11-17 (the user): a plant at the address of a registered plant of the same Udyam (another plant number) is
        // refused here too (the Udyam record of LookupUdyam; FinalSubmit checks it again with a fresh lookup).
        var chosen = (await store.GetPlantsAsync(regNo, ct))?.FirstOrDefault(p => Same(p.GetValueOrDefault("PlantIdNo"), plant));
        // 2026-11-19 (the user): a plant whose unit name is blank or a placeholder (N/A, NA, 1, 2, ...) is refused.
        if (chosen is not null && UnitNameRule.IsPlaceholder(chosen.GetValueOrDefault("UnitName")))
        {
            Audit("plant check refused: placeholder unit name", regNo);
            return Fail(UnitNameRule.Refused);
        }
        if (await registration.SameAddressAsync(regNo, chosen, ct) is { } sameAs)
        {
            Audit("plant check refused: same address as a registered plant", regNo);
            return Fail(MsmeRegistrationService.SameAddressRegistered(sameAs));
        }
        return Success();
    }

    /// <summary>
    /// MsmeController.SendPledgeEmailOtp: an OTP to the pledge e-mail. 2026-11-25 (the user: the web sends 6 digits, the app 4
    /// characters; "Please check and fix"): app builds from today send <paramref name="otpDigits"/> = 6 and get the web's 6-digit
    /// OTP; older builds (their OTP box takes 4 capitals) still get the 4-character one until they are updated.
    /// </summary>
    [HttpPost("/Msme/SendPledgeEmailOtp")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> SendPledgeEmailOtp(string? email, int? otpDigits, CancellationToken ct)
    {
        if (!await CaptchaPassedAsync(ct)) return Fail(CaptchaFirst);
        if (Email(email) is not { } address) return Fail("Invalid email.");
        // 2026-12-15: as the web's OTP step, an e-mail the registration would refuse gets no OTP (it was refused only at the pledge).
        if (await registration.CheckEmailAsync(address, ct) is { } refused) return Fail(refused);

        // Under the address's lock, as VerifyPledgeEmailOtp: the send count and the reset of the failures are not raced.
        using var gate = await store.LockAsync(address, ct);
        var now = DateTimeOffset.UtcNow;
        var state = await store.GetAsync(address, ct) ?? new AppRegistrationState();
        if (state.WindowStartUtc is null || now - state.WindowStartUtc > SendWindow)
        {
            state.WindowStartUtc = now;
            state.Sends = 0;
        }
        if (state.Sends >= MaxOtpSends)
        {
            Audit("OTP refused (too many requests)", address);
            return Fail("Too many OTP requests. Please try again after 30 minutes.");
        }

        var otp = otpDigits == 6 ? SecureRandom.Otp() : SecureRandom.UpperCode(4);
        state.OtpHash = AppRegistrationState.HashOtp(address, otp);
        state.OtpIssuedUtc = now;
        state.Sends++;
        state.Failures = 0;
        state.VerifiedUtc = null;
        if (!await registration.SendOtpMailAsync(address, otp, ct))
            return Fail("We could not send the OTP email right now. Please try again after some time.");
        await store.SaveAsync(address, state, ct);
        Audit("OTP sent", address);
        return Success();
    }

    /// <summary>
    /// 2026-12-15 (the user): the contact person's e-mail checked as it is typed (when the box is left), so the refusal shows at
    /// the box and the dialog does not go on. The same check as <see cref="SendPledgeEmailOtp"/> and the final registration.
    /// </summary>
    [HttpPost("/Msme/CheckPledgeEmail")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> CheckPledgeEmail(string? email, CancellationToken ct)
    {
        if (!await CaptchaPassedAsync(ct)) return Fail(CaptchaFirst);
        if (Email(email) is not { } address) return Fail("Invalid email.");
        return await registration.CheckEmailAsync(address, ct) is { } refused ? Fail(refused) : Success();
    }

    /// <summary>MsmeController.VerifyPledgeEmailOtp: the OTP of the last mail, once, within 10 minutes, 5 attempts.</summary>
    [HttpPost("/Msme/VerifyPledgeEmailOtp")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> VerifyPledgeEmailOtp(string? email, string? otp, CancellationToken ct)
    {
        const string expired = "The OTP has expired. Please request a new one.";
        if (Email(email) is not { } address) return Fail(expired);
        // Read, count and write under the address's lock: parallel wrong guesses cannot all read the same failure count.
        using var gate = await store.LockAsync(address, ct);
        if (await store.GetAsync(address, ct) is not { } state
            || state.OtpHash is null || state.OtpIssuedUtc is null || DateTimeOffset.UtcNow - state.OtpIssuedUtc > OtpLifetime)
            return Fail(expired);
        if (state.Failures >= MaxOtpFailures) return Fail("Too many wrong attempts. Please request a new OTP.");

        var given = AppRegistrationState.HashOtp(address, (otp ?? "").Trim());
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(state.OtpHash)))
        {
            state.Failures++;
            await store.SaveAsync(address, state, ct);
            Audit("OTP wrong", address);
            return Fail("Invalid OTP.");
        }

        state.OtpHash = null;
        state.VerifiedUtc = DateTimeOffset.UtcNow;
        await store.SaveAsync(address, state, ct);
        Audit("e-mail verified", address);
        return Success();
    }

    /// <summary>The app's registration request (RegistrationRequest): only the identifiers are used.</summary>
    public sealed class AppRegistrationRequest
    {
        public string? PledgeEmailId { get; set; }
        /// <summary>
        /// 2026-12-03 (the product owner): the contact person of the app's e-mail screen (the e-mail is <see cref="PledgeEmailId"/>).
        /// Builds from before it send none and still register; a build that sends any must send all three, valid.
        /// </summary>
        public string? ContactPersonName { get; set; }
        public string? ContactPersonDesignation { get; set; }
        public string? ContactPersonMobile { get; set; }
        public string? RegistrationType { get; set; }
        public string? RegistrationFrom { get; set; }
        public JsonObject? BasicDetails { get; set; }
        public JsonObject? PlantDetails { get; set; }
        public JsonObject? ActivityDetails { get; set; }
    }

    /// <summary>MsmeController.FinalSubmit (app): registers the MSME from the server's own Udyam lookup.</summary>
    [HttpPost("/Msme/FinalSubmit")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> FinalSubmit(AppRegistrationRequest req, CancellationToken ct)
    {
        if (req.RegistrationType is { Length: > 0 } type && !type.Equals("UDYAM", StringComparison.OrdinalIgnoreCase))
            return Fail(UamNotSupported);

        var regNo = (Field(req.BasicDetails, "UdyogAadharNo") ?? "").ToUpperInvariant();
        var mobile = Field(req.BasicDetails, "MobileNo") ?? "";
        var plantId = Clean(Field(req.PlantDetails, "PlantIdNo"), 50);
        if (!MsmeRegistrationController.UdyamPattern().IsMatch(regNo) || !MsmeRegistrationController.MobilePattern().IsMatch(mobile) || plantId is null)
            return Fail(InvalidData);
        if (Email(req.PledgeEmailId) is not { } address) return Fail("Invalid email.");
        // 2026-12-03: the contact person; none at all from an app build before it (the unit registers without one).
        RegistrationContactPerson? contact = null;
        if (!string.IsNullOrWhiteSpace(req.ContactPersonName) || !string.IsNullOrWhiteSpace(req.ContactPersonDesignation)
            || !string.IsNullOrWhiteSpace(req.ContactPersonMobile))
        {
            (contact, var contactError) = RegistrationContactPerson.Check(req.ContactPersonName, req.ContactPersonDesignation, req.ContactPersonMobile);
            if (contact is null)
            {
                Audit($"registration refused (contact person: {contactError})", regNo);
                return Fail(contactError!);
            }
        }

        if (await store.GetAsync(address, ct) is not { VerifiedUtc: { } verified } || DateTimeOffset.UtcNow - verified > VerifiedFor)
        {
            Audit("registration refused (e-mail not verified)", regNo);
            return Fail(EmailNotVerified);
        }

        var (lookup, error) = await MsmeRegistrationController.LookupUdyamAsync(udyam, regNo, mobile, log, ct);
        if (lookup is null)
        {
            Audit($"registration refused (Udyam: {error})", regNo);
            return Fail(error!);
        }

        // The plant and activity the user chose, found in the server's copy of the Udyam record.
        var plantIndex = lookup.Plants.FindIndex(p => Same(p.GetValueOrDefault("PlantIdNo"), plantId));
        var activityIndex = FindActivity(lookup, req.ActivityDetails);
        if (plantIndex < 0 || activityIndex < 0)
        {
            Audit("registration refused (plant or activity not in the Udyam record)", regNo);
            return Fail(InvalidData);
        }

        var session = new RegistrationSession
        {
            RegistrationNo = regNo, MobileNo = mobile, Lookup = lookup,
            PlantIndex = plantIndex, ActivityIndex = activityIndex, Email = address, EmailVerified = true,
            ContactPersonName = contact?.Name, ContactPersonDesignation = contact?.Designation, ContactPersonMobile = contact?.Mobile,
        };
        if (await registration.CheckEligibilityAsync(session, address, ClientIp, ct) is { } refused)
        {
            Audit($"registration refused: {refused}", regNo);
            return Fail(refused);
        }

        // The app sends RegistrationFrom "Android"; the legacy action stored it as given.
        if (await registration.CompleteAsync(session, "Android", ClientIp, ct) is not { } done)
            return Fail(MsmeRegistrationService.RegistrationFailed);

        await store.RemoveAsync(address, ct); // the verification is single use
        audit.LogInformation("MSME app registration: {ZedId} registered for {RegNo} plant {Plant} from {Ip} ({Contact})", done.ZedId, regNo, plantId, ClientIp,
            contact is null ? "no contact person: older app build" : "with contact person");
        return Success();
    }

    /// <summary>
    /// New (2026-11-07): the app's "Forgot password" by ZED ID, PAN or e-mail (<see cref="MsmeAccountFinder"/>):
    /// <c>{status, Units: [{Ref, UnitName, District, State, ZedId (partly hidden)}]}</c>. The reset rate limit (the app
    /// has no captcha); the list never carries an e-mail address or a full ZED ID.
    /// </summary>
    [HttpPost("/Msme/FindAccounts")]
    [EnableRateLimiting(RateLimitPolicies.PasswordReset)]
    public async Task<IActionResult> FindAccounts(string? by, string? value, [FromServices] MsmeAccountFinder finder,
        [FromServices] Microsoft.Extensions.Caching.Distributed.IDistributedCache cache, CancellationToken ct)
    {
        // 2026-11-27 (permissions review): the web search asks a captcha because the list shows which PANs and e-mails are registered;
        // the rebuilt app has none (no SafetyNet), so besides the per-address window (5 in 15 minutes) a day allows at most
        // FindDailyPerAddress searches from one address and FindDailyPerValue of one PAN / e-mail / ZED ID, whatever the address.
        if (await OverDailyFindLimitAsync(cache, ClientIp, by, value, ct))
        {
            Audit("forgot password: daily search limit", by);
            return Fail(FindLimitReached);
        }
        if (Options.FindAccountsNeutral)
        {
            if (MsmeAccountFinder.InputError(by, value) is { } invalid) return Fail(invalid);
            var ip = ClientIp;
            HttpContext.RequestServices.GetRequiredService<IBackgroundWork>().Enqueue("MSME app password reset search", async (sp, stop) =>
            {
                var found = sp.GetRequiredService<MsmeAccountFinder>();
                foreach (var unit in (await found.FindAsync(by, value, stop)).Units)
                    if (found.ZedIdOf(unit.Ref) is { } zedId)
                        await sp.GetRequiredService<MsmePasswordResets>().SendForChosenUnitAsync(zedId, ip, stop);
            });
            Audit($"forgot password: neutral answer for a search by {by}", by);
            return Fail(FindNeutralAnswer);
        }
        var (units, error) = await finder.FindAsync(by, value, ct);
        Audit(error is null ? $"forgot password: {units.Count} unit(s) found by {by}" : $"forgot password: {error}", by);
        return error is null ? LegacyJson(new { status = "1", Units = units }) : Fail(error);
    }

    /// <summary>The one answer of <see cref="MsmeAppRegistrationOptions.FindAccountsNeutral"/>.</summary>
    public const string FindNeutralAnswer =
        "If this is registered with ZED, a password reset link and the full ZED ID have been sent to the registered e-mail of each unit.";

    public const int FindDailyPerAddress = 20;
    public const int FindDailyPerValue = 5;
    public const string FindLimitReached = "Too many searches today. Please try again tomorrow, or use Forgot Password on the website.";

    /// <summary>Counts this search (per address and per searched value, for the day) and says whether a limit is passed.</summary>
    internal static async Task<bool> OverDailyFindLimitAsync(Microsoft.Extensions.Caching.Distributed.IDistributedCache cache, string? ip, string? by,
        string? value, CancellationToken ct)
    {
        var day = DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var normalized = $"{by?.Trim().ToLowerInvariant()}|{value?.Trim().ToUpperInvariant()}";
        var valueKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)))[..32];
        var options = new Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1) };
        async Task<int> CountAsync(string key)
        {
            var current = int.TryParse(await cache.GetStringAsync(key, ct), out var n) ? n : 0;
            await cache.SetStringAsync(key, (current + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), options, ct);
            return current + 1;
        }
        var byAddress = await CountAsync($"msme-find:ip:{ip}:{day}");
        var byValue = await CountAsync($"msme-find:value:{valueKey}:{day}");
        return byAddress > FindDailyPerAddress || byValue > FindDailyPerValue;
    }

    /// <summary>The reset link for the unit picked from <see cref="FindAccounts"/>: <c>{status, MaskedEmail}</c>.</summary>
    [HttpPost("/Msme/SendResetLink")]
    [EnableRateLimiting(RateLimitPolicies.PasswordReset)]
    public async Task<IActionResult> SendResetLink(string? reference, [FromServices] MsmeAccountFinder finder,
        [FromServices] MsmePasswordResets resets, CancellationToken ct)
    {
        if (finder.ZedIdOf(reference) is not { } zedId) return Fail("This list has expired. Please search again.");
        var (masked, error) = await resets.SendForChosenUnitAsync(zedId, ClientIp, ct);
        return masked is null ? Fail(error ?? MsmeAccountFinder.NotSent) : LegacyJson(new { status = "1", MaskedEmail = masked });
    }

    /// <summary>
    /// The chosen activity in the server's Udyam record: by its NIC codes (what the eligibility check and the ZED ID use),
    /// the ActivityDetail_Id only choosing between activities with the same codes. Udyam can give several activities the
    /// same ActivityDetail_Id; finding by the id alone took the first of them, another NIC code than the one the user
    /// chose (and checked at the activity step), and refused an eligible plant with "not applicable".
    /// </summary>
    internal static int FindActivity(UdyamLookup lookup, JsonObject? chosen)
    {
        var two = Field(chosen, "Two_DigitActivity");
        var four = Field(chosen, "Four_DigitActivity");
        var five = Field(chosen, "Five_DigitActivity");
        var id = Field(chosen, "ActivityDetail_Id");
        if (two is null) return -1;
        var matches = lookup.Activities
            .Select((a, i) => (a, i))
            .Where(x => Same(x.a.GetValueOrDefault("Two_DigitActivity"), two)
                && (four is null || Same(x.a.GetValueOrDefault("Four_DigitActivity"), four))
                && (five is null || Same(x.a.GetValueOrDefault("Five_DigitActivity"), five)))
            .Select(x => x.i)
            .ToList();
        if (matches.Count == 0) return -1;
        if (id is { Length: > 0 })
            foreach (var i in matches)
                if (Same(lookup.Activities[i].GetValueOrDefault("ActivityDetail_Id"), id)) return i;
        return matches[0];
    }

    private async Task<bool> CaptchaPassedAsync(CancellationToken ct)
    {
        if (!Options.RequireCaptchaFromSameIp) return true;
        if (await store.CaptchaPassedAsync(ClientIp, ct)) return true;
        Audit("refused (no captcha from this address)", null);
        return false;
    }

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? value, int max)
    {
        var v = (value ?? "").Trim();
        return v.Length is > 0 && v.Length <= max && !v.Any(char.IsControl) ? v : null;
    }

    private static string? Email(string? value)
    {
        var v = (value ?? "").Trim();
        return v.Length is > 0 and <= 100 && new EmailAddressAttribute().IsValid(v) ? v : null;
    }

    /// <summary>A field of the app's JSON object, case-insensitively, as text.</summary>
    private static string? Field(JsonObject? o, string name)
    {
        if (o is null) return null;
        foreach (var (key, value) in o)
        {
            if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase) || value is not JsonValue v) continue;
            var text = v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        return null;
    }

    private void Audit(string outcome, string? subject) =>
        audit.LogInformation("MSME app registration from {Ip}: {Outcome} ({Subject})", ClientIp, outcome, subject ?? "-");
}

/// <summary>The app's OTP and verification state for one pledge e-mail address.</summary>
public sealed class AppRegistrationState
{
    public string? OtpHash { get; set; }
    public DateTimeOffset? OtpIssuedUtc { get; set; }
    public DateTimeOffset? WindowStartUtc { get; set; }
    public int Sends { get; set; }
    public int Failures { get; set; }
    public DateTimeOffset? VerifiedUtc { get; set; }

    public static string HashOtp(string email, string otp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("msme-app:" + email.ToUpperInvariant() + ":" + otp.ToUpperInvariant())));
}

/// <summary>Server-side state of the app's registration (distributed cache): per e-mail address, and captcha passes per client address.</summary>
public sealed class AppRegistrationStore(IDistributedCache cache)
{
    private static readonly DistributedCacheEntryOptions StateLifetime = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1) };
    private static readonly DistributedCacheEntryOptions CaptchaLifetime = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30) };

    public async Task<AppRegistrationState?> GetAsync(string email, CancellationToken ct)
    {
        var bytes = await cache.GetAsync(StateKey(email), ct);
        return bytes is null ? null : JsonSerializer.Deserialize<AppRegistrationState>(bytes);
    }

    public Task SaveAsync(string email, AppRegistrationState state, CancellationToken ct) =>
        cache.SetAsync(StateKey(email), JsonSerializer.SerializeToUtf8Bytes(state), StateLifetime, ct);

    public Task RemoveAsync(string email, CancellationToken ct) => cache.RemoveAsync(StateKey(email), ct);

    /// <summary>
    /// Holds the address's state for one read-change-write (the OTP send and failure counts) on this server; dispose to
    /// release. Process-wide gates, striped by key (a few addresses share one), so nothing has to be cleaned up.
    /// </summary>
    public async Task<IDisposable> LockAsync(string email, CancellationToken ct)
    {
        var gate = Gates[(int)((uint)StringComparer.Ordinal.GetHashCode(StateKey(email)) % (uint)Gates.Length)];
        await gate.WaitAsync(ct);
        return new Held(gate);
    }

    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private sealed class Held(SemaphoreSlim gate) : IDisposable
    {
        private int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) gate.Release();
        }
    }

    public Task MarkCaptchaAsync(string? ip, CancellationToken ct) => cache.SetAsync(CaptchaKey(ip), [1], CaptchaLifetime, ct);

    /// <summary>Failed Udyam lookups of one number in the last 30 minutes (LookupUdyam).</summary>
    public async Task<int> LookupFailuresAsync(string regNo, CancellationToken ct) =>
        await cache.GetAsync(LookupFailuresKey(regNo), ct) is { Length: 4 } bytes ? BitConverter.ToInt32(bytes) : 0;

    public Task SaveLookupFailuresAsync(string regNo, int failures, CancellationToken ct) =>
        cache.SetAsync(LookupFailuresKey(regNo), BitConverter.GetBytes(failures), CaptchaLifetime, ct);

    private static string LookupFailuresKey(string regNo) => "msme-app-lookup:" + regNo.Trim().ToUpperInvariant();

    /// <summary>2026-11-17: the plants of the Udyam record LookupUdyam read (an hour), for ValidatePlantAndActivity's address check.</summary>
    public Task SavePlantsAsync(string regNo, IReadOnlyList<Dictionary<string, string>> plants, CancellationToken ct) =>
        cache.SetAsync(PlantsKey(regNo), JsonSerializer.SerializeToUtf8Bytes(plants), StateLifetime, ct);

    public async Task<List<Dictionary<string, string>>?> GetPlantsAsync(string regNo, CancellationToken ct) =>
        await cache.GetAsync(PlantsKey(regNo), ct) is { } bytes ? JsonSerializer.Deserialize<List<Dictionary<string, string>>>(bytes) : null;

    private static string PlantsKey(string regNo) => "msme-app-plants:" + regNo.Trim().ToUpperInvariant();

    public async Task<bool> CaptchaPassedAsync(string? ip, CancellationToken ct) => await cache.GetAsync(CaptchaKey(ip), ct) is not null;

    private static string StateKey(string email) =>
        "msme-app-reg:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToUpperInvariant())));

    private static string CaptchaKey(string? ip) => "msme-app-captcha:" + (ip ?? "unknown");
}
