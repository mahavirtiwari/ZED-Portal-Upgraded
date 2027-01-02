using System.Data;
using System.Data.Common;
using System.Globalization;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models.Consultancy;
using LoginServiceRequest = Zed.Main.MobileApi.Models.LoginServiceRequest;
using SiteTourSectionInfo = Zed.Main.MobileApi.Models.Assessor.SiteTourSectionInfo;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

/// <summary>
/// The consultant app and the TU verifier (DFO) app of ZEDCS_CONSULTANCY (old SwachhSurvekshanServices SAController of
/// that code base, site /Consultancymobileapi), at the same addresses (/SA/{action}) with the same request and response
/// formats. Served by the Consultancy deployment of the mobile host only; on that deployment Main's
/// <see cref="Zed.Main.MobileApi.Controllers.SAController"/> is removed by the controller filter, so the routes do not clash.
/// <para>
/// Added over the old code: the user named in a call must be allotted to the unit and certification named in it, by
/// exact user id (the lead consultant MsmeCertifications.SiteAssessorId or a co-consultant in AllotedCoAssessors for the
/// current milestone, or the DFO FinancialAssistance.FinancialAssessorId where the DFO app calls), never the old <c>CoAssessorId LIKE '%id%'</c> (SECURITY-FINDINGS #93); upload paths go
/// through <see cref="MobileStorage"/> with fixed extensions (#91); request bodies are no longer written to App_Data/Json;
/// exception texts are no longer returned.
/// </para>
/// </summary>
[PortalSystems(PortalSystem.Consultancy)]
[Route("SA/[action]/{id?}")]
[PictureClock]
public sealed partial class ConsultancySAController(
    ISqlExecutor db,
    IConfiguration config,
    IDeviceBindings devices,
    Microsoft.Extensions.Options.IOptions<MobileOptions> mobile,
    AppTokens tokens,
    LoginThrottle throttle,
    MobileStorage storage,
    IPortalSettings settings,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
    ILogger<ConsultancySAController> log) : LegacyMobileController
{
    /// <summary>Device records use the site assessor app's key: the consultant app is its fork.</summary>
    public const string App = MobileApps.SiteAssessor;

    public const string UpdateAppMessage = "Download new app from store.";
    /// <summary>SP_APP_SA_CHECK_LOGIN_V2's own text for a wrong user id or password.</summary>
    public const string InvalidCredentials = "Invalid Credentials. Please check";
    public const string InvalidDetails = "Invalid details.";
    public const string TooManyAttempts = "Too many failed attempts. Please try again after 15 minutes.";
    /// <summary>SP_APP_SA_CHECK_LOGIN_V2's texts for a user who is not allotted to the unit.</summary>
    public const string NotAllocated = "Handholding Consultant not yet allocated for the ZEDID: ";
    /// <summary>2026-12-17 (handholding test): a co-consultant asking for the lead's work was told "not yet allocated".</summary>
    public const string LeadOnly = "Only the lead consultant can do this for the ZEDID: ";
    public const string DfoNotAllocated = "DFO not yet allocated for the ZEDID: ";
    // Stage texts of the consultancy code (the "MSME SA" prefix was dropped there, except for the two below).
    public const string Closed = "Closing Meeting Submitted for the ZEDID: ";
    public const string OpenNotSubmitted = "Open Meeting not Submitted for the ZEDID: ";
    public const string OpenSubmitted = "MSME SA Open Meeting Submitted for the ZEDID: ";
    public const string NotSynced = "All Parameters not synced yet for the ZEDID: ";
    /// <summary>2027-01-02 (row 130, as rule 72): a co-consultant opening a milestone after their own final submission.</summary>
    internal const string CoDone = "You have completed your final submission, so this case is closed for you. ZEDID: ";
    public const string FinalDone = "Final Submission done for the ZEDID: ";
    public const string FinalSubmitDone = "MSME SA Final Submit done for the ZEDID: ";
    public const string FinalNotSynced = "Final submissions not synced yet by Assessors for the ZEDID: ";
    /// <summary>Replaces the exception text the old actions returned.</summary>
    public const string ErrorText = "An error has occurred, please try again later.";

    /// <summary>SubmitSiteTour: the lead's app sent the site tour without the whole tour's photo list (an older app).</summary>
    public const string SiteTourNeedsUpdate = "Please update the ZED Consultant app to submit the site tour.";

    // 2026-12-04 (security review): refusals of SA/SubmitPhotos, SA/SubmitAllocation and the parameter screens.
    public const string PhotoSectionOwnCall = "Site tour photos and the Owner Video Byte are sent from their own screens.";
    public const string UnknownPhotoSection = "These photos cannot be uploaded. Please update the ZED Consultant app.";
    public const string PhotoOfAnotherRecord = "This photo is already on the server for another record. Please capture it again.";
    public const string AllocationClosed = "Parameters can no longer be allocated for this milestone.";
    public const string NotYourParameter = "This parameter is allotted to another consultant.";

    /// <summary>
    /// 2026-12-04 (security review): the folders (and photo types) SA/SubmitPhotos takes, as the ZED Consultant app sends them
    /// (flows/submissions.ts: the parameter screens' evidences, the progress review selfie, the photos and attendance sheets of
    /// the two trainings), and whether only the lead consultant sends it (Training on ZED). Any other name is refused: the site
    /// tour and the Owner Video Byte have calls of their own (<see cref="OwnSectionCalls"/>), with their own checks.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, bool> PhotoSections = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
    {
        ["BaselineDiagnosticStudy"] = false,
        ["HandholdingActionPlan"] = false,
        ["SuggestionForTechnologyIntervention"] = false,
        ["ProgressReview"] = false,
        ["Progress Review"] = false,
        ["Training on Handholding Implementation Plan"] = true,   // 2026-12-17 (the user): the lead's only, as Training on ZED
        ["Training on ZED"] = true,
    };

    /// <summary>The site tour's and the Owner Video Byte's folders and photo types: only SA/SubmitSiteTour and SA/SubmitOwnerVideo write them.</summary>
    public static readonly IReadOnlySet<string> OwnSectionCalls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "SiteTour", "SiteTourReplaced", "OwnerVideo", "OwnerPhoto", "OwnerVideoReplaced", "OwnerPhotoReplaced",
    };

    /// <summary>
    /// Everyone allotted to the unit's current milestone of a certification, one row per person and role. The current
    /// milestone is the MsmeCertifications row the procedures use (SiteAssessorId set, SaCertificateNo empty); a
    /// re-allotment renames the old AllotedCoAssessors / AllotedTechExperts rows (ZedId + '_del'), so they drop out.
    /// The DFO row matches SP_APP_TU_CHECK_LOGIN (VerificationStatus 2) and SP_APP_SA_CHECK_LOGIN_V2 (TechUpgradeStatus
    /// 4, 5 or 10) on the same FinancialAssistance row.
    /// </summary>
    public const string AllotmentSql = """
        SELECT 'Lead' AS Role, M.SiteAssessorId AS UserId FROM MsmeCertifications M
         WHERE M.ZedId = @ZedId AND M.Certification = @Certification AND M.SiteAssessorId IS NOT NULL AND M.SaCertificateNo IS NULL
        UNION ALL
        SELECT 'Co', A.CoAssessorId FROM AllotedCoAssessors A
         INNER JOIN MsmeCertifications M ON M.ZedId = A.ZedId AND M.Certification = A.Certification AND M.NcCount = A.NcCount
         WHERE M.ZedId = @ZedId AND M.Certification = @Certification AND M.SiteAssessorId IS NOT NULL AND M.SaCertificateNo IS NULL
        UNION ALL
        SELECT 'Expert', T.TechExpertId FROM AllotedTechExperts T
         INNER JOIN MsmeCertifications M ON M.ZedId = T.ZedId AND M.Certification = T.Certification AND M.NcCount = T.NcCount
         WHERE M.ZedId = @ZedId AND M.Certification = @Certification AND M.SiteAssessorId IS NOT NULL AND M.SaCertificateNo IS NULL
        UNION ALL
        SELECT 'Dfo', F.FinancialAssessorId FROM FinancialAssistance F
         WHERE F.ZedId = @ZedId AND F.CertificationType = @Certification AND F.FinancialAssessorId IS NOT NULL
           AND F.VerificationStatus = 2 AND F.TechUpgradeStatus IN (4, 5, 10)
        """;

    /// <summary>Certifications that handholding is done for; used in upload paths.</summary>
    internal static readonly IReadOnlySet<string> Certifications =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Bronze", "Silver", "Gold", "ZEDX" };

    /// <summary>Who may make a call.</summary>
    private enum Role
    {
        /// <summary>
        /// Lead consultant or co-consultant. Not the technical expert (AllotedTechExperts): Login lets only the lead and
        /// co-consultants in, so no device is ever bound to an expert and calls in an expert's name are refused.
        /// </summary>
        Team,
        /// <summary>The team or the allotted DFO (calls the TU verifier app makes: attendance, file uploads).</summary>
        TeamOrDfo,
        Lead,
        Co,
    }

    // ------------------------------------------------------------------ Login

    /// <summary>
    /// SP_APP_SA_CHECK_LOGIN_V2: set 0 is the Users row with StatusCode/ErrorMessage (or only those two on a failure);
    /// then, from SP_APP_SA_CONSULTANCY_CHECK_LOGIN (consultant, SiteVerification) or SP_APP_TU_CHECK_LOGIN (DFO,
    /// FinancialVerification): 1 unit (one row per co-consultant), 2 sections, 3 products, 4 raw materials,
    /// 5 requirements, 6 options, 7 sub-options, 8 flags, 9 requirement bullets.
    /// </summary>
    [HttpPost]
    [LoginAudit(LoginChannels.Mobile, "Consultant app")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public Task<IActionResult> Login(LoginServiceRequest request, CancellationToken ct) => Guarded(nameof(Login), async () =>
    {
        var signIn = await CheckSignInAsync(First(request.assessorId, request.userName), request.password, request.version, request.zedId, ct);
        if (signIn.Refusal is { } refusal)
            return LegacyJson(refusal.Status == "2"
                ? new ServiceResponse { status = refusal.Status, errorMessage = refusal.Message }
                : new AssessmentDetails { status = refusal.Status, errorMessage = refusal.Message });

        // SP_APP_SA_CHECK_LOGIN_V2 takes the consultant branch whenever SiteVerification is set.
        var first = signIn.User!;
        var dfo = !first.Bool("SiteVerification") && first.Bool("FinancialVerification");
        var userKey = signIn.UserKey!;
        var answer = await UnitAnswerAsync(nameof(Login), signIn.Sets!, request.zedId, dfo, userKey, ct);
        if (answer.Response is not { } response) return LoginFail(answer.Refusal!);

        // 2026-11-18: one phone per consultant / DFO (OnePhoneRule; the consultant app is enforced by default).
        if (await OnePhoneRule.SignInRefusalAsync(HttpContext, devices, mobile.Value, App, userKey, request.deviceInfo, log, ct) is { } phone)
            return LoginFail(phone);
        await OnePhoneRule.RegisterAsync(HttpContext, devices, mobile.Value, App, userKey, request.deviceInfo, request.version, ct);
        // Consultant and DFO alike; the DFO's technology upgradation calls to the consultancy portal check it against the
        // unit (TuAppController), the SA calls against the user named in them.
        response.appToken = await tokens.IssueAsync(App, userKey, request.zedId, ct);
        log.LogInformation("Consultancy app login ({Branch}) for {UserId} on {ZedId}", dfo ? "DFO" : "consultant", userKey, request.zedId);
        return LegacyJson(response);
    });

    /// <summary>A refused sign-in: <c>status</c> "2" (update the app) or "0", and the text the app shows.</summary>
    private sealed record SignInRefusal(string Status, string Message);

    /// <summary>The checks of a sign-in passed: the procedure's result sets (set 0 the Users row) and the user id.</summary>
    private sealed record SignInCheck(SignInRefusal? Refusal, IDictionary<string, object?>? User, ResultSets? Sets, string? UserKey);

    /// <summary>
    /// The account's Users row as SP_APP_SA_CHECK_LOGIN_V2 selects it (role 3, active, consultant or DFO, the password sent):
    /// read for a sign-in without a unit, where the procedure always ends in its "not yet allocated" branch.
    /// </summary>
    public const string SignInUserSql =
        "SELECT TOP (1) UserId, Password, RoleId, UserName, Email, MobileNo, CreatedBy, IsActive, SiteVerification, FinancialVerification " +
        "FROM dbo.Users WHERE RoleId = 3 AND UserId = @UserId AND Password = @Password AND IsActive = 1 " +
        "AND (SiteVerification = 1 OR FinancialVerification = 1);";

    private sealed class SignInUserRow
    {
        public string? UserId { get; init; }
        public string? Password { get; init; }
        public int? RoleId { get; init; }
        public string? UserName { get; init; }
        public string? Email { get; init; }
        public string? MobileNo { get; init; }
        public string? CreatedBy { get; init; }
        public bool? IsActive { get; init; }
        public bool? SiteVerification { get; init; }
        public bool? FinancialVerification { get; init; }

        public IDictionary<string, object?> ToRow() => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["UserId"] = UserId, ["Password"] = Password, ["RoleId"] = RoleId, ["UserName"] = UserName, ["Email"] = Email,
            ["MobileNo"] = MobileNo, ["CreatedBy"] = CreatedBy, ["IsActive"] = IsActive == true,
            ["SiteVerification"] = SiteVerification == true, ["FinancialVerification"] = FinancialVerification == true,
        };
    }

    /// <summary>
    /// The checks every sign-in of the app makes (<see cref="Login"/> for one unit, <see cref="SignIn"/> without one): the
    /// version gate, the per-user throttle, the password (PasswordStore; the procedure family has hard-coded master passwords,
    /// so the typed password must equal the row's own) and SP_APP_SA_CHECK_LOGIN_V2 with its texts, whose set 0 must be a
    /// Users row with RoleId 3. Without a <paramref name="zedId"/> the procedure ends, for a valid account, in its "not yet
    /// allocated" branch: the Users row is then read as it selects it (<see cref="SignInUserSql"/>).
    /// </summary>
    private async Task<SignInCheck> CheckSignInAsync(string? typedUserId, string? password, string? version, string? zedId, CancellationToken ct)
    {
        static SignInCheck Refuse(string status, string message) => new(new SignInRefusal(status, message), null, null, null);

        // The old mobile Web.config had no checkSAVersion, so the old code failed before its try; here the check is
        // off unless Mobile:CheckSaVersion is set for this deployment.
        // 2026-12-14: the deployment's Mobile:SaVersion is the least version (it was an exact match): the APKs are now named
        // 2.0.<build>, which is not below "2.0". Then the Admin's minimum (Admin → Face Check, AppVersions).
        if (config.GetValue<bool>("Mobile:CheckSaVersion") && AppVersions.IsBelow(version, config["Mobile:SaVersion"]))
            return Refuse("2", UpdateAppMessage);
        if (await AppVersionGate.IsOutdatedAsync(HttpContext, AppVersionGate.Consultant, version, ct))
            return Refuse("2", UpdateAppMessage);

        var userId = typedUserId?.Trim();
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(password)) return Refuse("0", InvalidCredentials);
        if (throttle.IsLocked(userId)) return Refuse("0", TooManyAttempts);

        // 2026-12-10: a timed block that has ended is lifted first (the portal mails the unblock).
        await BlockExpiry.LiftAsync(db, HttpContext.RequestServices.GetService<PortalHost>()?.System ?? PortalSystem.Consultancy, userId, log, ct);
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        var login = await passwords.BeginLoginAsync(userId, password, ct);
        var sets = await db.QueryProcMultipleAsync("SP_APP_SA_CHECK_LOGIN_V2",
            new { UserId = userId, Password = login.ProcedurePassword, ZedId = zedId }, ct);

        var first = sets.Count > 0 ? sets[0].FirstOrDefault() : null;
        if (first is null)
        {
            throttle.Failed(userId);
            if (await BlockExpiry.BlockedAsync(db, userId, login.ProcedurePassword, log, ct) is { } blockedLogin)
                return Refuse("0", BlockExpiry.Message(blockedLogin.Until));
            return Refuse("0", InvalidDetails);
        }
        if (first.Text("StatusCode") != "1")
        {
            // Only the procedure's last branch is about the password; the others are reached with a valid one.
            var message = first.Text("ErrorMessage");
            var credentials = !first.ContainsKey("UserId") && message.StartsWith("Invalid Credentials", StringComparison.OrdinalIgnoreCase);
            var allocation = message.StartsWith(NotAllocated, StringComparison.OrdinalIgnoreCase) || message.StartsWith(DfoNotAllocated, StringComparison.OrdinalIgnoreCase);
            if (zedId is not null || credentials || !allocation)
            {
                if (credentials) throttle.Failed(userId);
                // 2026-12-10: a blocked login with the right password is told until when.
                if (credentials && await BlockExpiry.BlockedAsync(db, userId, login.ProcedurePassword, log, ct) is { } blocked)
                    return Refuse("0", BlockExpiry.Message(blocked.Until));
                return Refuse("0", message);
            }
            var row = (await db.QuerySqlAsync<SignInUserRow>(SignInUserSql, new
            {
                UserId = new DbString { Value = userId.Replace(' ', '_'), IsAnsi = true, Length = 50 },
                Password = new DbString { Value = login.ProcedurePassword, IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault();
            if (row is null)
            {
                throttle.Failed(userId);
                return Refuse("0", InvalidCredentials);
            }
            first = row.ToRow();
        }

        // The Users row: the password must be the account's own (PasswordStore; the V2 procedure compares it too).
        if (first.Text("RoleId") != "3" || !await passwords.CompleteLoginAsync(login, first, ct))
        {
            log.LogWarning("Blocked consultant app sign-in for {UserId}: password or role does not match the Users row", userId);
            throttle.Failed(userId);
            return Refuse("0", InvalidCredentials);
        }
        throttle.Succeeded(userId);
        return new SignInCheck(null, first, sets, first.Text("UserId") is { Length: > 0 } id ? id : userId);
    }

    /// <summary>The unit's answer of <see cref="Login"/>, or the text it is refused with.</summary>
    private sealed record UnitAnswer(AssessmentDetails? Response, string? Refusal);

    /// <summary>
    /// The unit's part of SP_APP_SA_CHECK_LOGIN_V2 (sets 1 to 9) as the app reads it, shared by <see cref="Login"/> and
    /// <see cref="Assessment"/>: "not yet allocated" when set 1 has no allotted row or the user is not allotted to the unit
    /// by exact id; then the app sign-in is recorded for the technology upgradation calls.
    /// </summary>
    private async Task<UnitAnswer> UnitAnswerAsync(string action, ResultSets sets, string? requestedZedId, bool dfo, string userKey, CancellationToken ct)
    {
        var notAllotted = (dfo ? DfoNotAllocated : NotAllocated) + requestedZedId;

        // Set 1 is empty (or a placeholder without UserType) when the sub-procedure found no allotment; the old code
        // then failed on Convert.ToInt32 and returned the exception text.
        var unit = sets[1].FirstOrDefault();
        if (unit is null || unit.Text("UserType").Length == 0) return new UnitAnswer(null, notAllotted);

        // SP_APP_SA_CHECK_LOGIN_V2 lets a co-consultant through with CoAssessorId LIKE '%id%' (#93): check the
        // allotment by exact id before answering.
        var certification = unit.Text("CertificationType");
        var allotted = await AllotmentsAsync(requestedZedId, certification, ct);
        var ok = dfo
            ? allotted.Any(a => a.Role == "Dfo" && Same(a.UserId, userKey))
            : allotted.Any(a => a.Role is "Lead" or "Co" && Same(a.UserId, userKey));
        if (!ok)
        {
            log.LogWarning("Refused consultant app {Action}: {UserId} is not allotted to {ZedId} {Certification}", action, userKey, requestedZedId, certification);
            return new UnitAnswer(null, notAllotted);
        }
        if (!dfo && (await db.QuerySqlAsync<int>(ConsultancyAppData.CoDoneSql, new { UserId = Ansi(userKey.Trim()), ZedId = Ansi(requestedZedId!.Trim()), Level = Ansi(certification) }, ct))
            .FirstOrDefault() > 0)
            return new UnitAnswer(null, CoDone + requestedZedId);

        // The app's technology upgradation calls to the consultancy web site carry no identity; the portal accepts them for a
        // unit whose allotted DFO signed in here recently (dbo.V4AppSessions, migration 0010; TuAppController).
        await AppSessions.RecordAsync(db, log, AppSessions.Consultant, userKey, requestedZedId!.Trim(), certification, ClientIp, ct);

        var flags = sets.FirstRow(8);
        var response = new AssessmentDetails
        {
            status = "1",
            userType = unit.Int("UserType"),
            milestone = unit.Int("Milestone"),
            certificationType = certification,
            isSelfieSubmitted = flags.Bool("SelfieSubmitted"),
            isOpenMeetingSubmitted = flags.Bool("OpenMeetingSubmitted"),
            companyProfile = new MSMEProfile
            {
                bdsFromDate = unit.Text("BdsFromDate"),
                bdsToDate = unit.Text("BdsToDate"),
                hapFromDate = unit.Text("HapFromDate"),
                hapToDate = unit.Text("HapToDate"),
                saDate = unit.Text("AssessmentDate"),
                zedId = unit.Text("ZedId"),
                msmeName = await UnitNames.OfAsync(db, unit.Text("ZedId"), unit.Text("EnterpriseName"), ct),
                sectorName = unit.Text("Sector"),
                unitAddress = unit.Text("UnitAddress"),
                email = unit.Text("Email"),
                phone = unit.Text("PhoneNumber"),
                address = unit.Text("PAddress"),
                districtName = unit.Text("PDistrictName"),
                stateName = unit.Text("PStateName"),
                pincode = unit.Text("PPincode"),
            },
            basicInformation = new BasicInformation
            {
                auditsConducted = unit.Text("AuditsConducted"),
                domesticCustomers = unit.Text("DomesticCustomers"),
                internationalCustomers = unit.Text("InternationalCustomers"),
                rawMaterialImported = unit.Text("RawMaterialImported"),
                outsourcedProcesses = unit.Text("OutsourcedProcesses"),
                productDetailsList = sets[3].Select(r => new ProductDetails
                {
                    productId = r.Int("Id"),
                    productName = r.Text("ProductName"),
                    exported = r.Text("Exported"),
                }).ToList(),
                rawMaterialsList = sets[4].Select(r => new RawMaterialDetails
                {
                    rawMaterialId = r.Int("Id"),
                    rawMaterialName = r.Text("RawMaterialName"),
                    rawMaterialPercentage = r.Text("RawMaterialPercentage"),
                    countryName = r.Text("CountryName"),
                }).ToList(),
                energySources = unit.Text("EnergySources").Split(',').ToList(),
            },
            assessors = Assessors(sets[1]),
        };

        if (unit.Text("CertificationStatus") == "8")
        {
            // The lead consultant still has to allot the parameters.
            response.inputParameters = sets[2].Select(r => new ParametersDetails
            {
                parameterId = r.Text("SectionId"),
                parameterName = r.Text("SectionName"),
                parameterType = "Mandatory",
                parameterCode = r.Text("SectionCode"),
                isExcemptedFromSa = r.Text("IsAssessmentExcempted") == "Yes",
            }).ToList();
        }
        else
        {
            response.allottedParameters = sets[2].Select(r => new AllottedParameters
            {
                Id = r.Text("Id"),
                parameterId = r.Text("SectionId"),
                parameterName = r.Text("SectionName"),
                parameterType = "Mandatory",
                parameterCode = r.Text("SectionCode"),
            }).ToList();
            foreach (var element in response.allottedParameters)
                element.requirements = sets[5].Where(r => Same(r.Text("SectionCode"), element.parameterCode))
                    .Select(r => Requirement(r, element.parameterCode, sets)).ToList();
        }

        // 2026-12-04 (the user, as in ZED SA): allocated, the opening meeting not submitted: the lead may allocate again (also
        // after Clear data of the allocation), so the lead gets every parameter with its current consultant (the app preloads
        // them); co-consultants and later stages as before.
        if (!dfo && response.allottedParameters is not null && response.userType == 1 && !response.isOpenMeetingSubmitted
            && !string.IsNullOrWhiteSpace(requestedZedId) && certification.Length > 0)
        {
            var names = response.assessors?.Where(a => !string.IsNullOrEmpty(a.assessorId)).GroupBy(a => a.assessorId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().assessorName, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            response.inputParameters = (await db.QuerySqlAsync<AllocatedSectionRow>(AllocatedSectionsSql,
                    new { ZedId = Ansi(requestedZedId.Trim()), Level = Ansi(certification.Trim()) }, ct))
                .Select(r => new ParametersDetails
                {
                    parameterId = r.SectionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    parameterName = r.SectionName,
                    parameterType = "Mandatory",
                    parameterCode = r.SectionCode,
                    isExcemptedFromSa = string.Equals(r.IsAssessmentExcempted?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase),
                    assigneeId = string.IsNullOrWhiteSpace(r.AssessorId) ? null : r.AssessorId.Trim(),
                    assigneeName = string.IsNullOrWhiteSpace(r.AssessorId) ? null : names.GetValueOrDefault(r.AssessorId.Trim()) ?? r.AssessorId.Trim(),
                }).ToList();
        }

        // V4: the NIC sector's name with its code (the procedure answers the code only); the apps show "25. Name".
        if (response.companyProfile.sectorName is { Length: > 0 } sectorCode && sectorCode.Trim().All(char.IsAsciiDigit)
            && (await db.QuerySqlAsync<string?>(SectorNameSql, new { Code = new DbString { Value = sectorCode.Trim(), IsAnsi = true, Length = 50 } }, ct))
                .FirstOrDefault() is { Length: > 0 } sectorName)
        {
            response.companyProfile.sectorId = sectorCode.Trim();
            response.companyProfile.sectorName = sectorName.Trim();
        }

        // V4: the unit's site tour sections and the team's photos of each (redesigned app; older apps ignore them). Milestones
        // 1 and 3 have a site tour (2026-12-01), each counting its own photos; the technology upgradation (DFO) has none.
        var zedId = requestedZedId!.Trim();
        if (!dfo && IsSiteTourMilestone(response.milestone) && certification.Length > 0)
        {
            var sections = await UnitSiteTourSectionsAsync(zedId, certification, ct);
            var counts = SiteTourSections.Count(sections, (await SiteTourPhotosAsync(zedId, certification, response.milestone, ct)).Select(r => (r.PhotoId, r.Name)));
            // 2026-12-01: of those, the consultant's own (a site tour taken again after Clear data replaces them).
            var mine = SiteTourSections.Count(sections, (await OwnSiteTourPhotosAsync(zedId, certification, response.milestone, userKey, ct)).Select(r => (r.PhotoId, r.Name)));
            response.siteTourSections = sections.Select((t, i) => SiteTourSectionInfo.Of(t, i + 1, counts[t.Id], mine[t.Id])).ToList();
        }
        else response.siteTourSections = [];
        // 2027-01-02 (rule 77): the photos an evidence takes, as the Admin had set them when the handholding was paid.
        if (!dfo && certification.Length > 0) 
            response.evidencePhotoLimits = Models.Assessor.EvidencePhotoLimitInfo.Of(await EvidencePhotoLimits.CaseAsync(db, zedId, certification, log, ct, handholding: true));
        // V4 (2026-12-01): whether milestone 3's Owner Video Byte is on the server.
        if (!dfo && response.milestone == OwnerVideoMilestone && certification.Length > 0)
            response.isOwnerVideoSubmitted = await HasOwnerVideoAsync(zedId, certification, OwnerVideoMilestone, ct);
        // Handholding uses main's questionnaire, and so its videos.
        await AppRequirementVideos.FillAsync(db, HandholdingCheckpoints.Master, certification, response.allottedParameters, null, ct);
        // 2026-12-03 (migration 0126): the Consultancy questionnaire's shown-as numbers, the lists in their order.
        if (response.allottedParameters is { Count: > 0 } || response.inputParameters is { Count: > 0 })
        {
            var numbers = await AppParameterNumbers.LoadAsync(db, HandholdingCheckpoints.Master, certification, null, ct);
            AppParameterNumbers.Apply(numbers, response.allottedParameters);
            AppParameterNumbers.Apply(numbers, response.inputParameters);
        }
        if (!dfo) await AttachCheckpointsAsync(response.allottedParameters, zedId, certification, ct);
        if (!dfo && response.milestone == 3) await AttachProposedActivityAsync(response.allottedParameters, zedId, certification, ct);
        return new UnitAnswer(response, null);
    }

    /// <summary>Both progress reviews' answers of the unit's plan rows (milestone 1's MsmeRequirements, where the procedure keeps them).</summary>
    public const string ProposedActivitySql =
        "SELECT CAST(Id AS bigint) AS Id, IsProposedActivityCompleted AS Review1, IsProposedActivityCompleted2 AS Review2 " +
        "FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @Level AND NcCount = 1;";

    public sealed class ProposedActivityRow
    {
        public long Id { get; init; }
        public string? Review1 { get; init; }
        public string? Review2 { get; init; }
    }

    /// <summary>
    /// 2026-12-14 (the user: milestones 2 and 3 answer only "Is proposed activity completed"): at milestone 3 a requirement starts
    /// from its own review 2 answer (the procedure answers review 1's, IsProposedActivityCompleted, in every milestone), and carries
    /// review 1's (review1ProposedActivity): one completed (Yes) at review 1 is not asked again (HandholdingCheckpoints.RequirementCarried).
    /// </summary>
    private async Task AttachProposedActivityAsync(List<AllottedParameters>? parameters, string zedId, string level, CancellationToken ct)
    {
        if (parameters is null || level.Length == 0) return;
        IReadOnlyList<ProposedActivityRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<ProposedActivityRow>(ProposedActivitySql, new { ZedId = Ansi(zedId), Level = Ansi(level) }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Progress review answers of {ZedId} {Level} not readable", zedId, level);
            return;
        }
        var byId = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var r in parameters.SelectMany(p => p.requirements ?? []))
        {
            if (!byId.TryGetValue(r.planRequirementId ?? r.id, out var row)) continue;
            r.review1ProposedActivity = CheckpointAnswers.Normalise(row.Review1);
            r.isProposedActivityCompleted = CheckpointAnswers.Normalise(row.Review2);
        }
    }

    /// <summary>
    /// 2026-11-16 (approved): the checkpoints of the unit's requirements on their options (main's questionnaire, the answers on
    /// the plan rows), so the app answers Yes / Partial / No per checkpoint as the milestone page does. None before migration 0039.
    /// </summary>
    private async Task AttachCheckpointsAsync(List<AllottedParameters>? parameters, string zedId, string level, CancellationToken ct)
    {
        if (parameters is null || level.Length == 0) return;
        IReadOnlyList<CheckpointAnswers.Checkpoint> checkpoints;
        try { checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, null, HandholdingCheckpoints.Master, log, ct); }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Checkpoints of {ZedId} {Level} not readable", zedId, level);
            return;
        }
        var reviewDone = await HandholdingCheckpoints.LoadReviewDoneAsync(db, zedId, level, log, ct);
        // 2026-12-14 (approved, option A): the evidences of a whole requirement are shown on their best-matching checkpoint.
        var untied = await CheckpointAnswers.LoadUntiedEvidencesAsync(db, zedId, level, HandholdingCheckpoints.Master, log, ct);
        // 2026-12-30 (rule 63): an evidence that is not mandatory is optional, for a handholding begun since.
        var rule = await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct, handholding: true);
        HhCheckpointEvidenceInfo Info(string? name, bool mandatory) => new() { name = name, mandatory = mandatory, optional = rule && !mandatory ? true : null };
        foreach (var r in parameters.SelectMany(p => p.requirements ?? []))
        {
            var plan = r.planRequirementId ?? r.id;
            var mine = checkpoints.Where(c => c.RequirementId == plan).ToList();
            foreach (var o in r.options ?? [])
            {
                var c = mine.FirstOrDefault(x => Same(x.OptionCode, o.code));
                if (c is null) continue;
                o.checkpoint = new HhCheckpointInfo
                {
                    id = c.Id,
                    actions = [.. c.Actions],
                    evidences = c.Evidences.Select(e => Info(e.Name, e.Mandatory)).ToList(),
                    baselineAnswer = c.Baseline?.Value,
                    baselineActions = c.Baseline is { Actions.Count: > 0 } b ? [.. b.Actions] : null,
                    baselineRemarks = c.Baseline?.Remarks,
                    review1Answer = c.Review1,
                    review2Answer = c.Review2,
                    review1Done = reviewDone.TryGetValue(c.Id, out var done) && c.Review1 is not null ? [.. done.Review1] : null,
                    review2Done = c.Review2 is not null && reviewDone.TryGetValue(c.Id, out var done2) ? [.. done2.Review2] : null,
                };
            }
            var loose = untied.Where(e => e.RequirementRowId == plan).ToList();
            var shown = (r.options ?? []).Where(o => o.checkpoint is not null && !string.IsNullOrWhiteSpace(o.code)).ToList();
            // Sent (true or false) only for a handholding begun since the rule: the app asks a photo for Yes alone there, not for Partial.
            if (rule) r.evidenceOptional = shown.Count == 0 && loose.Count > 0 && loose.All(e => !e.Mandatory);
            if (loose.Count == 0 || shown.Count == 0) continue;
            var codes = EvidenceCheckpointMatch.Assign(shown.Select(o => (Code: o.code!.Trim(), Text: o.label)).ToList(), loose.Select(e => e.EvidenceName).ToList());
            for (var i = 0; i < loose.Count; i++)
                shown.First(o => o.code!.Trim() == codes[i]).checkpoint!.evidences.Add(Info(loose[i].EvidenceName?.Trim(), loose[i].Mandatory));
        }
    }

    /// <summary>The NIC 2-digit sector's name (dbo.Sectors, the sector master).</summary>
    public const string SectorNameSql = SAController.SectorNameSql;

    private static ContentResult LoginFail(string message) => LegacyJson(new AssessmentDetails { status = "0", errorMessage = message });

    /// <summary>Old SetAssessorDetails: the lead from the first row, then the co-consultant of every row.</summary>
    private static List<AssessorDetails> Assessors(IReadOnlyList<IDictionary<string, object?>> rows)
    {
        var lead = rows[0];
        var list = new List<AssessorDetails>
        {
            new() { assessorId = lead.Text("LeadAssessorId"), assessorName = lead.Text("LeadAssessorName"), userType = "1" },
        };
        foreach (var row in rows)
            if (row.TryGetValue("CoAssessorId", out var co) && co is not null and not DBNull)
                list.Add(new AssessorDetails { assessorId = row.Text("CoAssessorId"), assessorName = row.Text("CoAssessorName"), userType = "2" });
        return list;
    }

    private static RequirementDetails Requirement(IDictionary<string, object?> r, string? sectionCode, ResultSets sets)
    {
        var requirement = new RequirementDetails
        {
            id = r.Int("Id"),
            code = r.Text("RequirementCode"),
            questionDescription = r.Text("RequirementName").Trim() is { Length: > 0 } requirementName ? requirementName : null,
            assessorRemarks = r.Text("AssessorRemarks"),
            estimatedTimeInDays = r.Text("EstimatedTimeInDays"),
            technologyInterventionRationale = r.Text("Intervention"),
            conformance = r.Text("SaConformance"),
            isProposedActivityCompleted = r.Text("IsProposedActivityCompleted"),
            baselineRemarks = r.Text("BaselineRemarks"),
            handholdingActionPlanRemarks = r.Text("HActionPlanRemarks"),
            technologyInterventionRemarks = r.Text("InterventionRemarks"),
            progressReview1Remarks = r.Text("ProgressReviewRemarks"),
            evidences = [],
        };

        // Bullets were saved against the milestone-1 requirement row (PrevReqId).
        var previous = r.Int("PrevReqId");
        requirement.planRequirementId = previous > 0 ? previous : requirement.id;
        List<string> Bullets(string type) => sets[9]
            .Where(b => b.Int("RequirementId") == previous && string.Equals(b.Text("ReqType"), type, StringComparison.OrdinalIgnoreCase))
            .Select(b => b.Text("BulletPoints")).ToList();
        requirement.gapsIdentified = Bullets("BaselineDiagnostic");
        requirement.plannedActivities = Bullets("HandholdingActionPlan");
        requirement.suggestedTechnologyIntervention = Bullets("TechnologyIntervention");

        requirement.options = sets[6]
            .Where(o => Same(o.Text("SectionCode"), sectionCode) && Same(o.Text("RequirementCode"), requirement.code))
            .Select(o =>
            {
                var option = new OptionInfo { id = o.Int("Id"), code = o.Text("OptionCode"), label = o.Text("OptionName") };
                option.subOptions = sets[7]
                    .Where(s => Same(s.Text("SectionCode"), sectionCode) && Same(s.Text("RequirementCode"), requirement.code) &&
                                Same(s.Text("OptionCode"), option.code))
                    .Select(s => new SubOption { id = s.Int("Id"), code = s.Text("SubOptionCode"), label = s.Text("SubOptionName") })
                    .ToList();
                return option;
            }).ToList();
        return requirement;
    }

    // ------------------------------------------------------------------ Helpers

    /// <summary>The old actions caught every exception and answered {status:"0"} with HTTP 200.</summary>
    private async Task<IActionResult> Guarded(string action, Func<Task<IActionResult>> body)
    {
        try
        {
            return await body();
        }
        catch (Exception ex) when (ex is not UnsafePathException and not OperationCanceledException)
        {
            log.LogError(ex, "Consultancy SA/{Action} failed", action);
            return Fail(ErrorText);
        }
    }

    private static string RequireCertification(string? certification)
    {
        if (certification is null || !Certifications.Contains(certification.Trim()))
            throw new UnsafePathException($"'{certification}' is not a handholding certification.");
        return certification.Trim();
    }

    /// <summary>
    /// A section folder name from the request (SaPhotos/{zed}/{cert}/{section}); the portal's own names are words with
    /// spaces ("Training on ZED", "Baseline Diagnostic Selfie"), so letters, digits, spaces, '_' and '-' are allowed.
    /// </summary>
    private static string Section(string? sectionName)
    {
        var s = MobileStorage.Segment(sectionName);
        if (s.Length > 100 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-'))
            throw new UnsafePathException($"'{sectionName}' is not a section name.");
        return s;
    }

    private async Task<IReadOnlyList<ConsultancyAllotment>> AllotmentsAsync(string? zedId, string? certification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(certification)) return [];
        return await db.QuerySqlAsync<ConsultancyAllotment>(AllotmentSql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct);
    }

    /// <summary>The roles (Lead, Co, Expert, Dfo) <paramref name="userId"/> has on the unit's current milestone, by exact id.</summary>
    private async Task<IReadOnlySet<string>> RolesAsync(string? userId, string? zedId, string? certification, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(userId)
            ? new HashSet<string>()
            : (await AllotmentsAsync(zedId, certification, ct)).Where(a => Same(a.UserId, userId)).Select(a => a.Role).ToHashSet(StringComparer.Ordinal);

    private static bool Has(IReadOnlySet<string> roles, Role role) => role switch
    {
        Role.Lead => roles.Contains("Lead"),
        Role.Co => roles.Contains("Co"),
        Role.TeamOrDfo => roles.Contains("Lead") || roles.Contains("Co") || roles.Contains("Dfo"),
        _ => roles.Contains("Lead") || roles.Contains("Co"),
    };

    /// <summary>A co-consultant of the unit that is not also its lead (the roles of <see cref="RolesAsync"/>).</summary>
    private static bool CoOnly(IReadOnlySet<string> roles) => roles.Contains("Co") && !roles.Contains("Lead");

    private async Task<bool> IsAllottedAsync(string? userId, string? zedId, string? certification, Role role, CancellationToken ct) =>
        Has(await RolesAsync(userId, zedId, certification, ct), role);

    /// <summary>Null when <paramref name="userId"/> may act on the unit; otherwise the refusal (logged).</summary>
    private async Task<IActionResult?> RefuseAsync(string action, string? userId, string? zedId, string? certification, Role role, CancellationToken ct)
    {
        var roles = await RolesAsync(userId, zedId, certification, ct);
        return Has(roles, role) ? null : NotAllotted(action, userId, zedId, roles, role);
    }

    /// <summary>
    /// <see cref="RefuseAsync"/> for the team's milestone work, and 2026-12-04 (security review): a co-consultant's work ends with
    /// its own final submit (its Meetings row 'Final Submit' of the current milestone, <see cref="MeetingRecordedSql"/>), refused
    /// then with the consultancy text <see cref="FinalSubmitDone"/>. The lead's work ends with the closing meeting (stage checks).
    /// </summary>
    private async Task<IActionResult?> RefuseTeamWriteAsync(string action, string? userId, string? zedId, string? certification, Role role, CancellationToken ct)
    {
        var roles = await RolesAsync(userId, zedId, certification, ct);
        if (!Has(roles, role)) return NotAllotted(action, userId, zedId, roles, role);
        if (CoOnly(roles) && await OwnMeetingRecordedAsync(zedId!, certification!, userId!, "Final Submit", ct))
        {
            log.LogInformation("Refused consultancy SA/{Action}: co-consultant {UserId} has made its final submit for {ZedId}", action, userId, zedId);
            return Fail(FinalSubmitDone + zedId);
        }
        return null;
    }

    private IActionResult NotAllotted(string action, string? userId, string? zedId, IReadOnlySet<string>? roles = null, Role? asked = null)
    {
        // 2026-12-17: a co-consultant of the unit asking for the lead's work is told so, not "not yet allocated".
        if (asked == Role.Lead && roles is not null && roles.Contains("Co"))
        {
            log.LogInformation("Refused consultancy SA/{Action}: {UserId} is a co-consultant of {ZedId}; the lead's only", action, userId, zedId);
            return Fail(LeadOnly + zedId);
        }
        log.LogWarning("Refused consultancy SA/{Action}: {UserId} is not allotted to {ZedId}", action, userId, zedId);
        return Fail(NotAllocated + zedId);
    }

    private IActionResult EmptyList(string action)
    {
        // The old code passed an empty SqlDataRecord list here, which SqlClient rejects.
        log.LogInformation("Consultancy SA/{Action} sent an empty list; refused as the old service did", action);
        return Fail(ErrorText);
    }

    /// <summary>The consultant's meeting row of a type (Open Meeting, Close Meeting, Final Submit) of the unit's current milestone exists.</summary>
    private async Task<bool> OwnMeetingRecordedAsync(string zedId, string certification, string assessorId, string meetingType, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(MeetingRecordedSql, new
        {
            ZedId = Ansi(zedId.Trim()), Certification = Ansi(certification.Trim()), AssessorId = Ansi(assessorId.Trim()), MeetingType = Ansi(meetingType),
        }, ct)).FirstOrDefault() == 1;

    private sealed record SaStatus(bool OpenMeetingSubmitted, bool AllParametersSyncedByLead, bool AllParametersSyncedByCo,
        bool FinalSubmissionDone, bool ClosingMeetingSubmitted);

    private async Task<SaStatus> CheckSaStatusAsync(string? zedId, string? certification, string? assessorId, CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_SA_APP_CHECK_STATUS",
            new { ZedId = zedId, Certification = certification, AssessorId = assessorId }, ct);
        var r = sets.FirstRow(0);
        return new SaStatus(r.Bool("OpenMeetingSubmitted"), r.Bool("AllParametersSyncedByLead"), r.Bool("AllParametersSyncedByCo"),
            r.Bool("FinalSubmissionDone"), r.Bool("ClosingMeetingSubmitted"));
    }

    /// <summary>The closing / open meeting checks most writes start with; null when the call may go on.</summary>
    private async Task<IActionResult?> RequireOpenAsync(string? zedId, string? certification, string? assessorId, CancellationToken ct)
    {
        var st = await CheckSaStatusAsync(zedId, certification, assessorId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + zedId);
        return null;
    }

    /// <summary>
    /// Old DbHelper.ExecuteNonStoredProcedure: a database error becomes {status:"0"} (now without its text).
    /// <paramref name="whole"/>: in one transaction, for a procedure of several writes; <paramref name="also"/> is done in it, after the procedure.
    /// </summary>
    private async Task<ServiceResponse> ExecAsync(string procedure, object args, CancellationToken ct, bool whole = false, Func<ISqlExecutor, Task>? also = null)
    {
        try
        {
            if (whole)
                await db.InTransactionAsync(async tx =>
                {
                    var done = await tx.ExecuteProcAsync(procedure, args, ct);
                    if (also is not null) await also(tx);
                    return done;
                }, ct);
            else await db.ExecuteProcAsync(procedure, args, ct);
            return new ServiceResponse { status = "1" };
        }
        catch (DbException ex)
        {
            log.LogError(ex, "{Procedure} failed", procedure);
            return ServiceResponse.Fail(ErrorText);
        }
    }

    private async Task<ServiceResponse> SavePhotosAsync(string action, string? assessorId, string? zedId, string? certification, string photoType,
        DataTable photos, CancellationToken ct)
    {
        if (photos.Rows.Count == 0)
        {
            log.LogInformation("Consultancy SA/{Action} sent no photos; refused as the old service did", action);
            return ServiceResponse.Fail(ErrorText);
        }
        return await ExecAsync("SP_APP_SA_SAVE_PHOTOS", PhotoArgs(assessorId, zedId, certification, photoType, photos), ct);
    }

    /// <summary>The parameters of SP_APP_SA_SAVE_PHOTOS.</summary>
    private static DynamicParameters PhotoArgs(string? assessorId, string? zedId, string? certification, string photoType, DataTable photos)
    {
        var args = new DynamicParameters();
        args.Add("ZedId", zedId);
        args.Add("AssessorId", assessorId);
        args.Add("CertificationType", certification);
        args.Add("PhotoType", photoType);
        args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        return args;
    }

    private static DataTable Table(params string[] columns)
    {
        var table = new DataTable();
        foreach (var c in columns) table.Columns.Add(c, typeof(string));
        return table;
    }

    private static void AddRow(DataTable table, params string?[] values) =>
        table.Rows.Add(values.Select(v => (object?)v ?? DBNull.Value).ToArray());

    /// <summary>Columns of the DynamicPhotoList2 table type (old PhotoCollection).</summary>
    private static DataTable PhotoTable() => Table("PhotoId", "Name", "TimeStamp", "Latitude", "Longitude", "PhotoType");

    private static void AddPhoto(DataTable table, string? photoId, string? name, string? timeStamp, string? latitude, string? longitude, string? photoType = null) =>
        AddRow(table, photoId, name ?? "", timeStamp, latitude, longitude, photoType ?? "");

    /// <summary>Columns of DynamicParticipants (old ParticipantCollection), also used for the requirement bullets.</summary>
    private static DataTable ParticipantTable() => Table("Name", "Designation");

    private static string RefId() => DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
