using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// The ZED MSME app's calls (old SwachhSurvekshanServices MsmeController), at the same addresses
/// (/Msme/{action}) with the same request and response formats.
/// </summary>
public sealed partial class MsmeController(
    ISqlExecutor db,
    IOptions<MobileOptions> options,
    IDeviceBindings devices,
    AppTokens tokens,
    LoginThrottle throttle,
    ILogger<MsmeController> log) : LegacyMobileController
{
    private const string UpdateAppMessage = "Download new app from store.";

    /// <summary>Legacy checkMsmeVersion: status "2" tells the app to update.</summary>
    private ContentResult? VersionCheck(string? version) =>
        options.Value.CheckMsmeVersion && !string.Equals(options.Value.MsmeVersion, version, StringComparison.Ordinal)
            ? LegacyJson(new ServiceResponse { status = "2", errorMessage = UpdateAppMessage })
            : null;

    [HttpPost]
    [LoginAudit(LoginChannels.Mobile, "MSME app")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> Login(LoginServiceRequest request, CancellationToken ct)
    {
        if (VersionCheck(request.version) is { } update) return update;

        var userName = request.userName?.Trim();
        if (string.IsNullOrEmpty(userName) || string.IsNullOrEmpty(request.password))
            return LegacyJson(new MsmeLoginResponse { status = "0", errorMessage = "Invalid Credentials." });
        if (throttle.IsLocked(userName))
            return LegacyJson(new MsmeLoginResponse { status = "0", errorMessage = "Too many failed attempts. Please try again after 15 minutes." });

        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        var login = await passwords.BeginLoginAsync(userName, request.password, ct);
        var sets = await db.QueryProcMultipleAsync("SP_APP_MSME_CHECK_LOGIN", new { UserId = userName, Password = login.ProcedurePassword }, ct);
        var user = sets.Count > 0 ? sets[0].FirstOrDefault() : null;
        var masterPassword = user is not null && !await passwords.CompleteLoginAsync(login, user, ct);
        if (user is null || masterPassword || sets.Count < 4 || sets[1].Count == 0)
        {
            if (masterPassword) log.LogWarning("Blocked app login with a procedure master password for {UserId}", userName);
            // 2027-01-02 (migration 0326): a blocked unit is told why, with its new ZED ID when it has shifted.
            if (user is null && await UnitLoginBlocks.MessageAsync(db, userName, login.ProcedurePassword, log, ct) is { } blocked)
                return LegacyJson(new MsmeLoginResponse { status = "0", errorMessage = blocked });
            throttle.Failed(userName);
            return LegacyJson(new MsmeLoginResponse { status = "0", errorMessage = "Invalid Credentials." });
        }
        throttle.Succeeded(userName);

        var msme = sets.FirstRow(1);
        var basic = sets.FirstRow(2);
        var zedId = msme.Text("ZedId");
        // ZED-X's columns are not in the login procedure (V4); the ZED MSME app 2.0 shows its card from them.
        var statusRow = sets.FirstRow(3);
        if (statusRow.Count > 0 && zedId.Length > 0) await ZedXAppStatus.MergeAsync(db, zedId, statusRow, log, ct);
        // 2026-12-17: a partial rejection on its NC round's line (as GetMsmeStatus).
        if (statusRow.Count > 0 && zedId.Length > 0) await PartialRejectionAppStatus.ApplyAsync(db, zedId, statusRow, log, ct);

        var response = new MsmeLoginResponse
        {
            status = "1",
            MsmeDetails = new MsmeViewModel
            {
                MsmeId = msme.Text("MsmeId"),
                ZedId = zedId,
                CertificateNo = msme.Text("PledgeCertificateNo"),
                DateOfPledge = msme.Text("DateOfPledge"),
                PledgeEmailId = msme.Text("PledgeEmailId"),
                BasicDetails = new BasicDetails
                {
                    ApplicationId = basic.Text("ApplicationId"),
                    UdyogAadharNo = basic.Text("UdyogAadharNo"),
                    OwnerName = basic.Text("OwnerName"),
                    EnterpriseName = basic.Text("EnterpriseName"),
                    OrganisationType = basic.Text("OrganisationType"),
                    OrganisationTypeName = basic.Text("OrganisationTypeName"),
                    SocialCategory = basic.Text("SocialCategory"),
                    SocialCategoryName = basic.Text("SocialCategoryName"),
                    Gender = basic.Text("Gender"),
                    PH = basic.Text("PH"),
                    PanNo = basic.Text("PanNo"),
                    Address = basic.Text("Address"),
                    State_Id = basic.Text("StateId"),
                    state_name = basic.Text("StateName"),
                    District_Id = basic.Text("DistrictId"),
                    DISTRICT_NAME = basic.Text("DistrictName"),
                    LG_DT_Code = basic.Text("LgDistrictCode"),
                    PINCode = basic.Text("PinCode"),
                    MobileNo = basic.Text("MobileNo"),
                    EmailId = basic.Text("EmailId"),
                    MajorActivity = basic.Text("MajorActivity"),
                    MajorActivityName = basic.Text("MajorActivityName"),
                    EnterpriseType = basic.Text("EnterpriseType"),
                    EnterpriseTypee = basic.Text("EnterpriseTypee"),
                    CommmenceDate = basic.Text("CommmenceDate"),
                    PreviousEMType = basic.Text("PreviousEMType"),
                    PreviousEMNumber = basic.Text("PreviousEMNumber"),
                    TotalEmp = basic.Text("TotalEmp"),
                    InvestmentCost = basic.Text("InvestmentCost"),
                    Dic_Name = basic.Text("DicName"),
                    AppliedDate = basic.Text("AppliedDate"),
                    IncorporationDate = msme.Text("IncorporationDate"),
                    WhetherProdCommenced = msme.Text("WhetherProdCommenced"),
                },
                PlantDetails = new PlantDetails
                {
                    ApplicationId = msme.Text("ApplicationId"),
                    UnitName = msme.Text("PUnitName"),
                    PFlat = msme.Text("PFlat"),
                    PBuilding = msme.Text("PBuilding"),
                    PRoad = msme.Text("PRoad"),
                    PArea = msme.Text("PArea"),
                    PCity = msme.Text("PCity"),
                    PPin = msme.Text("PPin"),
                    PAddress = msme.Text("PAddress"),
                    state_id = msme.Text("PStateId"),
                    state_name = msme.Text("PStateName"),
                    DISTRICT_NAME = msme.Text("PDistrictName"),
                    LG_DT_Code = msme.Text("PLgDistrictCode"),
                    PlantDetail_Id = msme.Text("PPlantDetailId"),
                },
                ActivityDetails = new ActivityDetails
                {
                    ApplicationId = msme.Text("ApplicationId"),
                    Activity = msme.Text("Activity"),
                    Two_DigitActivity = msme.Text("TwoDigitActivity"),
                    Four_DigitActivity = msme.Text("FourDigitActivity"),
                    Five_DigitActivity = msme.Text("FiveDigitActivity"),
                    ActivityDetail_Id = msme.Text("ActivityDetailId"),
                },
                msmeStatus = StatusFrom(statusRow),
            },
            TwilioToken = null, // video calls were removed; the field stays for the installed apps
        };
        // 2026-11-15: a Bronze with a visit shows the visit's steps (Silver's scale; Login has no remote fields).
        if (zedId.Length > 0 && response.MsmeDetails.msmeStatus is { } loginStatus)
        {
            await BronzeVisitAppStatus.ApplyAsync(db, zedId, loginStatus, withRemote: false, log, ct);
            await CaseFlowAppStatus.ApplyAsync(db, zedId, loginStatus, log, ct);   // 2026-12-18: each card lists its case's steps
            await ReportAppStatus.ApplyAsync(db, zedId, loginStatus, log, ct);     // 2026-12-30: View Report on every level with a report (rule 49)
            await ApplyRewardAsync(db, HttpContext.RequestServices.GetRequiredService<IPortalSettings>(), zedId, loginStatus, log, ct);
        }

        await devices.RememberAsync(MobileApps.Msme, zedId.Length > 0 ? zedId : userName, request.deviceInfo, ClientIp, request.version, ct);
        // The store app has no source and never sends it back: the MSME app stays in Monitor (docs/MOBILE-API.md).
        response.appToken = await tokens.IssueAsync(MobileApps.Msme, user.Text("UserId") is { Length: > 0 } uid ? uid : userName,
            zedId.Length > 0 ? zedId : userName, ct);
        return LegacyJson(response);
    }

    /// <summary>The answer of <see cref="RenewToken"/> to a token it does not renew (not the "sign-in has expired" text: no sign-out).</summary>
    public const string RenewRefusedMessage = "Your sign-in could not be renewed.";

    /// <summary>
    /// New 2026-12-01: a new sign-in token for the app's current one (header <see cref="AppTokens.Header"/>), when that one is
    /// still valid on this host. The portal refuses a token it cannot read (one issued before the deployment's tokens were
    /// signed with the database-held key, <see cref="AppTokens"/>); the rebuilt ZED MSME app then asks here once and opens
    /// its certificate or report with the new token instead of being signed out. <c>{ status: "1", appToken }</c>, else
    /// <c>{ status: "0", errorMessage }</c> with <see cref="RenewRefusedMessage"/>.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public async Task<IActionResult> RenewToken(CancellationToken ct)
    {
        var token = Request.Headers[AppTokens.Header].ToString();
        var check = await tokens.CheckAsync(token, MobileApps.Msme, null, null, ct);
        if (check != AppTokenCheck.Valid || tokens.Read(token) is not { } t)
        {
            log.LogInformation("MSME app token not renewed: {Check}", check);
            return Fail(RenewRefusedMessage);
        }
        // The new token expires when the old one does: renewing only re-signs it (with the database-held key), so a token
        // cannot be kept alive by renewing it again and again.
        return LegacyJson(new { status = "1", appToken = await tokens.IssueAsync(MobileApps.Msme, t.User, t.Unit, ct, notAfter: t.ExpiresAt) });
    }

    internal const string UsedRewardSql =
        "SELECT TOP 1 CAST(Coupon AS decimal(10, 2)) FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND UseCoupon = 'Yes' ORDER BY CreatedDate DESC;";

    /// <summary>
    /// 2026-12-18 (Admin review N14): the login and status procedures answer a fixed joiningRewardAmount of 10000; the app shows
    /// the reward the unit really got (the Coupon of the payment it used the reward on), none when it has not used it.
    /// 2026-12-29: and whether the reward's card is for the unit (JoiningRewardSwitch: the Admin's rule, 1 year from registration).
    /// </summary>
    internal static async Task ApplyRewardAsync(ISqlExecutor db, IPortalSettings settings, string? zedId, MsmeStatus status, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return;
        try
        {
            var used = (await db.QuerySqlAsync<decimal?>(UsedRewardSql, new { ZedId = zedId }, ct)).FirstOrDefault();
            status.joiningRewardAmount = used is > 0 ? used.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : null;
            status.joiningRewardOn = (await Zed.Core.Payments.JoiningRewardSwitch.ForUnitAsync(PortalSystem.Main, db, settings, log, zedId.Trim(), ct)).CardShown;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Joining reward of {ZedId} not readable", zedId);
        }
    }

    /// <summary>The button states the app shows (fourth result set of the login procedure, and GetMsmeStatus).</summary>
    internal static MsmeStatus StatusFrom(IDictionary<string, object?> st) => new()
    {
        BronzeStatus = st.Int("BronzeStatus"),
        SilverStatus = st.Int("SilverStatus"),
        GoldStatus = st.Int("GoldStatus"),
        BronzeStatusOfNc = st.Int("BronzeStatusOfNc"),
        SilverStatusOfNc = st.Int("SilverStatusOfNc"),
        GoldStatusOfNc = st.Int("GoldStatusOfNc"),
        bronze = Level(st, "Bronze"),
        silver = Level(st, "Silver"),
        gold = Level(st, "Gold"),
        // V4: ZED-X, once its columns are in the row (GetMsmeStatus adds them; left out for the apps that do not know it).
        ZEDXStatus = st.ContainsKey("ZEDXStatus") ? st.Int("ZEDXStatus") : null,
        ZEDXStatusOfNc = st.ContainsKey("ZEDXStatus") ? st.Int("ZEDXStatusOfNc") : null,
        // 2026-12-18 (Admin review, F3): with the case's mode, so a ZED-X Desktop case reads as desktop in the app.
        zedx = st.ContainsKey("ZEDXStatus") ? WithMode(Level(st, "ZEDX"), st.Text("ZEDXAssessmentMode")) : null,
        levels = LevelRegistry.All.Where(l => !LevelRegistry.IsLegacy(l.Code) && st.ContainsKey(l.Code + "Status"))
            .Select(l => AppLevel(st, l)).ToList() is { Count: > 0 } v4 ? v4 : null,
        financialAssistanceStatus = st.Int("FinancialAssistanceStatus"),
        latestCertification = st.Text("latestCertification"),
        dateOfAvail = st.Text("dateOfAvail"),
        joiningRewardAmount = st.Text("joiningRewardAmount"),
        isCouponUsed = st.Bool("isCouponUsed"),
    };

    private static AppLevelStatus AppLevel(IDictionary<string, object?> st, LevelRegistry.Entry level)
    {
        var d = Level(st, level.Code);
        return new AppLevelStatus
        {
            // 2026-12-18 (Admin review, F3): the case's own mode (ZedXAppStatus.LevelSql), else the level's.
            code = level.Code, name = level.Name, assessmentMode = st.Text(level.Code + "AssessmentMode") is { Length: > 0 } mode ? mode : level.AssessmentMode,
            status = d.status, ncStatus = d.ncStatus, nc1Status = d.nc1Status, nc2Status = d.nc2Status, nc3Status = d.nc3Status,
            nc4Status = d.nc4Status, nc5Status = d.nc5Status, nc1StatusText = d.nc1StatusText, nc2StatusText = d.nc2StatusText,
            nc3StatusText = d.nc3StatusText, nc4StatusText = d.nc4StatusText, nc5StatusText = d.nc5StatusText,
            certificate = d.certificate, report = d.report, incentives = d.incentives,
        };
    }

    private static CertificationDetails WithMode(CertificationDetails d, string? mode)
    {
        if (!string.IsNullOrEmpty(mode)) d.assessmentMode = mode;
        return d;
    }

    private static CertificationDetails Level(IDictionary<string, object?> st, string level) => new()
    {
        status = st.Int(level + "Status"),
        ncStatus = st.Int(level + "StatusOfNc"),
        nc1Status = st.Int(level + "StatusOfNc1"),
        nc2Status = st.Int(level + "StatusOfNc2"),
        nc3Status = st.Int(level + "StatusOfNc3"),
        nc4Status = st.Int(level + "StatusOfNc4"),
        nc5Status = st.Int(level + "StatusOfNc5"),
        nc1StatusText = st.Text("Nc1StatusText" + level),
        nc2StatusText = st.Text("Nc2StatusText" + level),
        nc3StatusText = st.Text("Nc3StatusText" + level),
        nc4StatusText = st.Text("Nc4StatusText" + level),
        nc5StatusText = st.Text("Nc5StatusText" + level),
        certificate = st.Text(level + "CertificatePath"),
        report = st.Text(level + "ReportPath"),
        incentives = st.Text(level + "Incentives"),
    };
}
