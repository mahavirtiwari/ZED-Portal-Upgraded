using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Core.Mobile;
using Zed.Core.Security;
using Zed.Main.MobileApi.Models.Assessor;
using BaseServiceRequest = Zed.Main.MobileApi.Models.BaseServiceRequest;
using LoginServiceRequest = Zed.Main.MobileApi.Models.LoginServiceRequest;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// The site assessment app's calls (old SwachhSurvekshanServices SAController), at the same
/// addresses (/SA/{action}) with the same request and response formats.
/// <para>
/// Added over the old code: the assessor named in a write (<c>saId</c>) must be the lead or co-assessor
/// of the unit and certification named in it (MsmeCertifications.SiteAssessorId / CoAssessorId),
/// the certification used in upload paths must be a known one, every upload path goes through
/// <see cref="MobileStorage"/>, and request bodies are no longer written to App_Data/Json.
/// </para>
/// <para>
/// Also served by the Surveillance deployment (old SurveillanceServices SAController, site assessment of
/// Silver/Gold surveillance against ZED_SURVEILLANCE). The procedures and parameters are the same there; the
/// login procedure answers IsSurveillance = 1 and the unit's MinimumParameters, and the only code difference is
/// the file name of open and closing meeting photos (see <see cref="MeetingPhotoName"/>). The old surveillance
/// SA/SaveCapturedPhoto was called by the web page Remote/Index only and is served by the portal instead.
/// </para>
/// </summary>
[PictureClock]
[PortalSystems(PortalSystem.Main, PortalSystem.Surveillance)]
public sealed partial class SAController(
    ISqlExecutor db,
    IConfiguration config,
    IDeviceBindings devices,
    Microsoft.Extensions.Options.IOptions<MobileOptions> mobile,
    AppTokens tokens,
    LoginThrottle throttle,
    MobileStorage storage,
    PortalHost portal,
    IPortalSettings settings,
    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
    ILogger<SAController> log) : LegacyMobileController
{
    internal const string UpdateAppMessage = "Download new app from store.";
    internal const string InvalidCredentials = "Invalid credetials."; // sic: the app shows the old text
    internal const string TooManyAttempts = "Too many failed attempts. Please try again after 15 minutes.";
    internal const string NotAllocated = "Site Assessment data not yet allocated for the ZEDID: ";
    internal const string RemoteOnWeb = "This assessment is held remotely: please fill it in on the ZED web portal (Remote Assessments). ZED ID: ";

    private sealed record ModeRow(string? ModeOfAssessment);

    private async Task<string?> ModeAsync(string zedId, string certification, CancellationToken ct) =>
        (await db.QuerySqlAsync<ModeRow>("SELECT TOP 1 ModeOfAssessment FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification;",
            new { ZedId = zedId, Certification = certification }, ct)).FirstOrDefault()?.ModeOfAssessment;
    internal const string LoginClosed = "SA Closing Meeting Submitted, hence SA is deemed completed for the ZEDID: ";
    /// <summary>2027-01-02 (rule 72): opening a case after the co-assessor's own final submission.</summary>
    internal const string CoDone = "You have completed your final submission, so this case is closed for you. ZEDID: ";
    internal const string Closed = "MSME SA Closing Meeting Submitted, hence SA is deemed completed for the ZEDID: ";
    internal const string OpenNotSubmitted = "MSME SA Open Meeting not Submitted for the ZEDID: ";
    internal const string OpenSubmitted = "MSME SA Open Meeting Submitted for the ZEDID: ";
    internal const string NotSynced = "All Parameters not synced yet for the ZEDID: ";
    /// <summary>Replaces the exception text the old actions returned.</summary>
    internal const string ErrorText = "An error has occurred, please try again later.";

    /// <summary>Allotment of a unit's certification; the staff side uses the same columns (AssessmentRecords).</summary>
    internal const string AllotmentSql =
        "SELECT SiteAssessorId, CoAssessorId, SaResetCount AS Resets FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification";

    /// <summary>
    /// 2026-12-29 (migration 0292): sent by the app with every call while a unit is open, "{ZedId}|{resets it knows}". What it still
    /// holds of a visit from before a Master Admin's reset (an opening meeting or a punch taken offline) is refused, never stored
    /// in the new visit. Older apps send none.
    /// </summary>
    public const string VisitHeader = "X-Zed-Visit";

    public const string WasReset = "This assessment was reset and starts again. Please open the unit again from your list.";

    private bool _wasReset;

    /// <summary>Certifications that site assessments are done for; used in upload paths.</summary>
    /// 2026-11-08: every level of Administration → Certification Levels (Zed.Core.Data.LevelRegistry).
    internal static IReadOnlySet<string> Certifications => new HashSet<string>(LevelRegistry.Codes, StringComparer.OrdinalIgnoreCase);

    private enum Role { LeadOrCo, Lead, Co }

    // ------------------------------------------------------------------ Login

    [HttpPost]
    [LoginAudit(LoginChannels.Mobile, "Site assessment app")]
    [EnableRateLimiting(RateLimitPolicies.Sensitive)]
    public Task<IActionResult> Login(LoginServiceRequest request, CancellationToken ct) => Guarded(nameof(Login), async () =>
    {
        var signIn = await CheckSignInAsync(request.assessorId, request.password, request.version, request.zedId, ct);
        if (signIn.Refusal is { } refusal)
            return LegacyJson(refusal.Status == "2"
                ? new ServiceResponse { status = refusal.Status, errorMessage = refusal.Message }
                : new AssessmentDetails { status = refusal.Status, errorMessage = refusal.Message });

        var answer = await UnitAnswerAsync(signIn.Sets!, request.zedId, signIn.UserKey, ct);
        if (answer.Response is not { } response)
            return LegacyJson(new AssessmentDetails { status = "0", errorMessage = answer.Refusal });

        var userKey = signIn.UserKey!;
        if (await OtherPhoneAsync(userKey, request.deviceInfo, ct) is { } phone)
            return LegacyJson(new AssessmentDetails { status = "0", errorMessage = phone });
        await RegisterPhoneAsync(userKey, request.deviceInfo, request.version, ct);
        // The calls are checked against the assessor (saId); the unit is recorded but each call checks the allotment itself.
        response.appToken = await tokens.IssueAsync(MobileApps.SiteAssessor, userKey, answer.ZedId, ct);
        log.LogInformation("SA app login for {UserId} on {ZedId}", userKey, request.zedId);
        return LegacyJson(response);
    });

    /// <summary>
    /// V4: an assessor signs in to the SA app on one phone only (<see cref="OnePhoneRule"/>; the app's mode is
    /// <see cref="DevicePolicy"/>'s, Enforce by default): a sign-in from another phone than the one registered (the phone
    /// signed in from last) is refused until the Admin or the Master Admin releases it (portal: assessor → Registered mobile →
    /// Release Mobile). The refusal is recorded as a device event and, by <see cref="LoginAuditAttribute"/>, in the sign-in
    /// log with the phone's make, model, OS, app version and IP. A sign-in without deviceInfo is refused under Enforce (the
    /// redesigned app always sends it).
    /// </summary>
    private Task<string?> OtherPhoneAsync(string userKey, DeviceInfo? device, CancellationToken ct) =>
        OnePhoneRule.SignInRefusalAsync(HttpContext, devices, mobile.Value, MobileApps.SiteAssessor, userKey, device, log, ct,
            refuseMissing: true, missingMessage: DeviceInfoMissing);

    /// <summary>Registers the phone (make, model, OS, app version, IP) and, with the one-phone rule, forgets the assessor's other phones.</summary>
    private Task RegisterPhoneAsync(string userKey, DeviceInfo? device, string? version, CancellationToken ct) =>
        OnePhoneRule.RegisterAsync(HttpContext, devices, mobile.Value, MobileApps.SiteAssessor, userKey, device, version, ct);

    public const string DeviceInfoMissing = "Device information missing. Please update the ZED SA app.";

    public static string OtherPhone(string? model) => OnePhoneRule.OtherPhone(model);

    /// <summary>A refused sign-in: <c>status</c> "2" (update the app) or "0", and the text the app shows.</summary>
    private sealed record SignInRefusal(string Status, string Message);

    /// <summary>The checks of a sign-in passed: the procedure's result sets (set 0 the Users row) and the assessor's user id.</summary>
    private sealed record SignInCheck(SignInRefusal? Refusal, IDictionary<string, object?>? User, ResultSets? Sets, string? UserKey);

    /// <summary>
    /// The checks every sign-in of the app makes (<see cref="Login"/> for one unit, <see cref="SignIn"/> without one): the
    /// version gate, the per-assessor throttle, the password (PasswordStore; the procedure family has hard-coded master
    /// passwords, so the typed password must equal the row's own) and the Users row SP_APP_SA_CHECK_LOGIN answers in set 0
    /// (RoleId 3, SiteVerification 1, active). <paramref name="zedId"/> is passed to the procedure as it was; without one its
    /// unit sets are empty.
    /// </summary>
    private async Task<SignInCheck> CheckSignInAsync(string? typedAssessorId, string? password, string? version, string? zedId, CancellationToken ct)
    {
        static SignInCheck Refuse(string status, string message) => new(new SignInRefusal(status, message), null, null, null);

        // 2026-12-14: the deployment's Mobile:SaVersion is the least version (it was an exact match): the APKs are now named
        // 2.0.<build>, which is not below "2.0". Then the Admin's minimum (Admin → Face Check, AppVersions).
        if (config.GetValue<bool>("Mobile:CheckSaVersion") && AppVersions.IsBelow(version, config["Mobile:SaVersion"]))
            return Refuse("2", UpdateAppMessage);
        if (await AppVersionGate.IsOutdatedAsync(HttpContext, AppVersionGate.Assessor, version, ct))
            return Refuse("2", UpdateAppMessage);

        var assessorId = typedAssessorId?.Trim();
        if (string.IsNullOrEmpty(assessorId) || string.IsNullOrEmpty(password)) return Refuse("0", InvalidCredentials);
        if (throttle.IsLocked(assessorId)) return Refuse("0", TooManyAttempts);

        // 2026-12-10: a timed block that has ended is lifted first (the portal mails the unblock).
        await BlockExpiry.LiftAsync(db, portal.System, assessorId, log, ct);
        var passwords = PasswordStore.For(db, HttpContext.RequestServices);
        var login = await passwords.BeginLoginAsync(assessorId, password, ct);
        var sets = await db.QueryProcMultipleAsync("SP_APP_SA_CHECK_LOGIN",
            new { ZedId = zedId, UserId = assessorId, Password = login.ProcedurePassword }, ct);

        // Set 0 is the Users row (RoleId 3, SiteVerification 1, active). The procedure family has
        // hard-coded master passwords, so the typed password must equal the row's own.
        var user = sets.Count > 0 ? sets[0].FirstOrDefault() : null;
        // 2026-11-21: on the Surveillance host, the sign-in without a unit (SA/SignIn) also lets in a Bronze surveillance desktop
        // assessor who is not a site assessor, by the ZED Surveillance app's user check (SAController.Bronze.cs).
        if (user is null && zedId is null) user = await BronzeSurveillanceUserAsync(assessorId, login.ProcedurePassword, ct);
        var masterPassword = user is not null && !await passwords.CompleteLoginAsync(login, user, ct);
        if (user is null || masterPassword || user.Text("RoleId") != "3")
        {
            if (masterPassword) log.LogWarning("Blocked SA app login with a procedure master password for {UserId}", assessorId);
            throttle.Failed(assessorId);
            // 2026-12-10: a blocked login with the right password is told until when.
            if (user is null && await BlockExpiry.BlockedAsync(db, assessorId, login.ProcedurePassword, log, ct) is { } blocked)
                return Refuse("0", BlockExpiry.Message(blocked.Until));
            return Refuse("0", InvalidCredentials);
        }
        throttle.Succeeded(assessorId);
        return new SignInCheck(null, user, sets, user.Text("UserId") is { Length: > 0 } id ? id : assessorId);
    }

    /// <summary>The unit's answer of <see cref="Login"/>, or the text it is refused with; <c>ZedId</c> is the unit the token names.</summary>
    private sealed record UnitAnswer(AssessmentDetails? Response, string? Refusal, string? ZedId);

    /// <summary>
    /// The unit's part of SP_APP_SA_CHECK_LOGIN (sets 1 to 8) as the app reads it, shared by <see cref="Login"/> and
    /// <see cref="Assessment"/>: "not allocated" when set 1 is empty (the procedure answers it only for the unit's lead or
    /// co-assessor), "closed" from the closing meeting on (status 13).
    /// </summary>
    private async Task<UnitAnswer> UnitAnswerAsync(ResultSets sets, string? requestedZedId, string? saId, CancellationToken ct)
    {
        // Set 1 only has a row when this assessor is the lead or co-assessor of the unit.
        if (sets[1].Count == 0) return new UnitAnswer(null, NotAllocated + requestedZedId, null);
        var unit = sets[1][0];
        if (unit.Int("CertificationStatus") >= 13) return new UnitAnswer(null, LoginClosed + requestedZedId, null);
        // 2027-01-02 (rule 72): the co-assessor's own final submission ends the case for them; the lead goes on.
        if ((await db.QuerySqlAsync<int>(SaAppData.CoDoneSql, new { UserId = Ansi(saId?.Trim()), ZedId = Ansi(unit.Text("ZedId")), Level = Ansi(unit.Text("CertificationType")) }, ct))
            .FirstOrDefault() > 0)
            return new UnitAnswer(null, CoDone + requestedZedId, null);
        // 2026-11-14: a main remote assessment (Desktop + Remote, Remote only) is held on the meeting link and filled in on the web.
        if (portal.System == PortalSystem.Main && await ModeAsync(unit.Text("ZedId"), unit.Text("CertificationType"), ct) is { } mode
            && string.Equals(mode.Trim(), "Remote Assessment", StringComparison.OrdinalIgnoreCase))
            return new UnitAnswer(null, RemoteOnWeb + requestedZedId, null);
        // 2026-12-18 (Admin review; the user: "When backend admin has set remote, it will be remote only"): a surveillance round on
        // the meeting link (the Admin's Remote) is filled in on the web too: no attendance or meetings here. Only an onsite visit
        // opens; a round begun in the app before keeps going (SurveillanceOnsiteVisitSql).
        if (portal.System == PortalSystem.Surveillance
            && (await db.QuerySqlAsync<int>(SaAppData.SurveillanceOnsiteVisitSql,
                new { ZedId = Ansi(unit.Text("ZedId")), Certification = Ansi(unit.Text("CertificationType")) }, ct)).FirstOrDefault() == 0)
            return new UnitAnswer(null, RemoteOnWeb + requestedZedId, null);

        var flags = sets.FirstRow(8);
        var response = new AssessmentDetails
        {
            status = "1",
            userType = unit.Int("UserType"),
            certificationType = unit.Text("CertificationType"),
            isSelfieSubmitted = flags.Bool("SelfieSubmitted"),
            isOpenMeetingSubmitted = flags.Bool("OpenMeetingSubmitted"),
            allowFinalSubmit = flags.Bool("AllowFinalSubmitManual"),
            isSurveillance = unit.Bool("IsSurveillance"),
            minimumParameters = unit.Int("MinimumParameters"),
            companyProfile = new MSMEProfile
            {
                saDate = unit.Text("AssessmentDate"),
                zedId = unit.Text("ZedId"),
                msmeName = await UnitNames.OfAsync(db, unit.Text("ZedId"), unit.Text("EnterpriseName"), ct),
                sectorName = unit.Text("Sector"),
                unitAddress = await UnitAddressAsync(unit.Text("ZedId"), unit.Text("UnitAddress"), ct),
                email = unit.Text("Email"),
                phone = unit.Text("PhoneNumber"),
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
            assessors = Assessors(unit),
        };

        if (unit.Text("CertificationStatus") == "8")
        {
            // Lead assessor still has to allot the parameters.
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
            {
                element.requirements = sets[5].Where(r => Same(r.Text("SectionCode"), element.parameterCode)).Select(r =>
                {
                    var requirement = new RequirementDetails
                    {
                        id = r.Int("Id"),
                        code = r.Text("RequirementCode"),
                        questionDescription = r.Text("RequirementName").Trim() is { Length: > 0 } requirementName ? requirementName : null,
                        assessorRemarks = r.Text("AssessorRemarks"),
                        evidences = [],
                    };
                    requirement.options = sets[6]
                        .Where(o => Same(o.Text("SectionCode"), element.parameterCode) && Same(o.Text("RequirementCode"), requirement.code))
                        .Select(o =>
                        {
                            var option = new OptionInfo { id = o.Int("Id"), code = o.Text("OptionCode"), label = o.Text("OptionName") };
                            option.subOptions = sets[7]
                                .Where(s => Same(s.Text("SectionCode"), element.parameterCode) &&
                                            Same(s.Text("RequirementCode"), requirement.code) && Same(s.Text("OptionCode"), option.code))
                                .Select(s => new SubOption { id = s.Int("Id"), code = s.Text("SubOptionCode"), label = s.Text("SubOptionName") })
                                .ToList();
                            return option;
                        }).ToList();
                    return requirement;
                }).ToList();
            }
        }

        // V4: the NIC sector's name with its code (the procedure answers the code only); the apps show "25. Name".
        if (response.companyProfile.sectorName is { Length: > 0 } sectorCode && sectorCode.Trim().All(char.IsAsciiDigit)
            && (await db.QuerySqlAsync<string?>(SectorNameSql, new { Code = new DbString { Value = sectorCode.Trim(), IsAnsi = true, Length = 50 } }, ct))
                .FirstOrDefault() is { Length: > 0 } sectorName)
        {
            response.companyProfile.sectorId = sectorCode.Trim();
            response.companyProfile.sectorName = sectorName.Trim();
        }

        var zedId = unit.Text("ZedId") is { Length: > 0 } z ? z : requestedZedId;
        // 2026-12-02: the opening meeting's participants (the closing meeting starts from them, also on a phone without them).
        if (response.isOpenMeetingSubmitted && !string.IsNullOrEmpty(zedId) && !string.IsNullOrEmpty(response.certificationType))
        {
            var people = await db.QuerySqlAsync<MeetingPersonRow>(OpenMeetingParticipantsSql, new { ZedId = Ansi(zedId), Level = Ansi(response.certificationType) }, ct);
            if (people.Count > 0) response.openMeetingParticipants = people.Select(r => new Participant { name = r.Name?.Trim(), designation = r.Designation?.Trim() }).ToList();
        }
        // 2026-12-02: allocated, the opening meeting not submitted: the lead may allocate again, so the lead gets every
        // parameter with its current assessor (the app preloads them); co-assessors and later stages as before.
        if (response.allottedParameters is not null && response.userType == 1 && !response.isOpenMeetingSubmitted
            && !string.IsNullOrEmpty(zedId) && !string.IsNullOrEmpty(response.certificationType))
        {
            var names = response.assessors?.Where(a => !string.IsNullOrEmpty(a.assessorId)).GroupBy(a => a.assessorId!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().assessorName, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            response.inputParameters = (await db.QuerySqlAsync<AllocatedSectionRow>(AllocatedSectionsSql, new { ZedId = Ansi(zedId), Level = Ansi(response.certificationType) }, ct))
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
        if (!string.IsNullOrEmpty(zedId) && !string.IsNullOrEmpty(response.certificationType))
        {
            var totals = (await db.QuerySqlAsync<CaseTotalsRow>(CaseTotalsSql, new
            {
                ZedId = new DbString { Value = zedId, IsAnsi = true, Length = 50 },
                Level = new DbString { Value = response.certificationType, IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault();
            response.caseParameters = totals?.Parameters;
            response.caseRequirements = totals?.Requirements;
            response.resetCount = totals?.Resets;
        }
        // 2026-12-03 (migration 0126): each parameter's shown-as number, the lists in the order of those numbers.
        if (response.allottedParameters is { Count: > 0 } || response.inputParameters is { Count: > 0 })
        {
            var numbers = await AppParameterNumbers.LoadAsync(db, "dbo", response.certificationType, log, ct);
            AppParameterNumbers.Apply(numbers, response.allottedParameters);
            AppParameterNumbers.Apply(numbers, response.inputParameters);
        }
        if (response.allottedParameters is not null)
        {
            await AttachCheckpointsAsync(response.allottedParameters, zedId, response.certificationType, ct);
            await AppRequirementVideos.FillAsync(db, "dbo", response.certificationType, response.allottedParameters, log, ct);
            await AttachListedEvidencesAsync(response.allottedParameters, zedId, response.certificationType, ct);
        }
        if (!string.IsNullOrEmpty(zedId) && !string.IsNullOrEmpty(response.certificationType))
        {
            // V4: the unit's site tour sections and the team's photos of each (redesigned app; older apps ignore them).
            var sections = await UnitSiteTourSectionsAsync(zedId, response.certificationType, ct);
            var counts = SiteTourSections.Count(sections, (await SiteTourSections.PhotosAsync(db, zedId, response.certificationType, ct)).Select(r => (r.PhotoId, r.Name)));
            response.siteTourSections = sections.Select((t, i) => SiteTourSectionInfo.Of(t, i + 1, counts[t.Id])).ToList();
            // 2027-01-02 (rule 77): the photos an evidence takes, as the Admin had set them when the case was paid.
            response.evidencePhotoLimits = EvidencePhotoLimitInfo.Of(await EvidencePhotoLimits.CaseAsync(db, zedId, response.certificationType, log, ct));
            // 2026-11-17 (approved): the Admin's assessor final submit checklist (Onsite), ticked before the closing / final submit.
            response.submitChecklist = WithoutTour(sections, await SubmissionChecklists.AskedAsync(settings, SubmissionChecklists.AssessorSubmitKind, SubmissionChecklists.Onsite, ct))
                .Select(i => new SubmitChecklistItem { id = i.Id, text = i.Text }).ToList();
        }
        return new UnitAnswer(response, null, zedId);
    }

    /// <summary>
    /// V4: the checkpoints of the unit's requirements (migration 0039) on their options, so the app answers Yes / Partial / No
    /// per checkpoint as the web does (CheckpointAnswers). A database before 0039 has none: the options stay plain.
    /// </summary>
    private async Task AttachCheckpointsAsync(List<AllottedParameters>? parameters, string? zedId, string? level, CancellationToken ct)
    {
        if (parameters is null || string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return;
        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct);
        if (checkpoints.Count == 0) return;
        foreach (var r in parameters.SelectMany(p => p.requirements ?? []))
        {
            var mine = checkpoints.Where(c => c.RequirementId == r.id).ToList();
            foreach (var o in r.options ?? [])
            {
                var c = mine.FirstOrDefault(x => x.Id == o.id) ?? mine.FirstOrDefault(x => Same(x.OptionCode, o.code));
                if (c is null) continue;
                o.checkpoint = new CheckpointInfo
                {
                    actions = [.. c.Actions],
                    evidences = c.Evidences.Select(e => new CheckpointEvidenceInfo { id = e.Id, name = e.Name, mandatory = e.Mandatory, uploaded = e.Uploaded, verified = e.Verified }).ToList(),
                    desktopAnswer = c.Desktop?.Value,
                    siteAnswer = c.Site?.Value,
                    siteActions = c.Site is { Actions.Count: > 0 } s ? [.. s.Actions] : null,
                    siteRemarks = c.Site?.Remarks,
                };
            }
        }
    }

    /// <summary>V4: the evidences the Admin lists for each requirement, with the site's earlier answers (<see cref="SiteEvidenceChecks"/>).</summary>
    private async Task AttachListedEvidencesAsync(List<AllottedParameters> parameters, string? zedId, string? level, CancellationToken ct)
    {
        // Rule 59: a requirement without checkpoints asks its remark for Yes on the phone already (each checkpoint always does).
        var rule = await YesEvidenceRule.AppliesAsync(db, zedId, level, log, ct);
        if (rule) foreach (var r in parameters.SelectMany(p => p.requirements ?? []).Where(r => r.options?.Any(o => o.checkpoint is not null) != true)) r.remarkForYes = true;
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return;
        var listed = await SiteEvidenceChecks.LoadAsync(db, zedId, level, "dbo", log, ct);
        if (listed.Count == 0) return;
        foreach (var r in parameters.SelectMany(p => p.requirements ?? []))
        {
            var mine = listed.Where(e => e.RequirementId == r.id).ToList();
            if (mine.Count == 0) continue;
            // 2026-12-14 (approved, option A): an evidence of the whole requirement goes to its best-matching checkpoint, not
            // to the last one (EvidenceCheckpointMatch); the saved rows and SubmitParameter's checks keep it untied.
            var checkpoints = (r.options ?? []).Where(o => o.checkpoint is not null && !string.IsNullOrWhiteSpace(o.code))
                .Select(o => (Code: o.code!.Trim(), Text: o.label)).ToList();
            var untied = mine.Where(e => string.IsNullOrWhiteSpace(e.Checkpoint)).ToList();
            var matched = EvidenceCheckpointMatch.Assign(checkpoints, untied.Select(e => (string?)e.Name).ToList());
            var codes = untied.Select((e, i) => (e.Id, Code: matched[i])).ToDictionary(x => x.Id, x => x.Code);
            r.listedEvidences = mine.Select(e => new ListedEvidenceInfo
            {
                id = e.Id, name = e.Name, mandatory = e.Mandatory, optional = rule && !e.Mandatory ? true : null, checkpoint = string.IsNullOrWhiteSpace(e.Checkpoint) ? codes.GetValueOrDefault(e.Id) : e.Checkpoint,
                uploaded = e.Uploaded, verified = e.Verified, available = e.Available, photoIds = [.. e.PhotoIds],
            }).ToList();
        }
    }

    private static List<AssessorDetails> Assessors(IDictionary<string, object?> unit)
    {
        var list = new List<AssessorDetails>
        {
            new() { assessorId = unit.Text("LeadAssessorId"), assessorName = unit.Text("LeadAssessorName"), userType = "1" },
        };
        if (unit.TryGetValue("CoAssessorId", out var co) && co is not null and not DBNull)
            list.Add(new AssessorDetails { assessorId = unit.Text("CoAssessorId"), assessorName = unit.Text("CoAssessorName"), userType = "2" });
        return list;
    }

    // ------------------------------------------------------------------ Writes from the app

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitAllocation(SubmitAllocationRequest request, CancellationToken ct) => Guarded(nameof(SubmitAllocation), async () =>
    {
        // Only the lead assessor allots parameters, and only to the unit's lead or co-assessor.
        var allotments = await AllotmentsAsync(request.zedId, request.certificationType, ct);
        if (!allotments.Any(a => Same(a.SiteAssessorId, request.saId)))
            return NotAllotted(nameof(SubmitAllocation), request.saId, request.zedId);

        var list = Table("Id", "SectionId", "SectionCode", "AssessorId");
        // 2026-12-17 (certification test): a parameter exempted from the site assessment is not assessed there, so it is left out
        // of the allocation (an app that still sends it is not refused for it).
        var exempted = await ExemptedParametersAsync(request.zedId, request.certificationType, ct);
        foreach (var p in request.allocatedParameters ?? [])
        {
            if (string.IsNullOrEmpty(p.assigneeId)) continue;
            if (!allotments.Any(a => Same(a.SiteAssessorId, p.assigneeId) || Same(a.CoAssessorId, p.assigneeId)))
                return NotAllotted(nameof(SubmitAllocation), p.assigneeId, request.zedId);
            if (IsExempted(exempted, p.parameterId, p.parameterCode)) continue;
            AddRow(list, "0", p.parameterId, p.parameterCode, p.assigneeId);
        }
        if (list.Rows.Count == 0) return EmptyList(nameof(SubmitAllocation));

        // 2026-12-02: allocated already (status 9): the lead may allocate again until the opening meeting is submitted.
        var status = (await db.QuerySqlAsync<int?>(CertificationStatusSql, new { ZedId = Ansi(request.zedId?.Trim()), Level = Ansi(request.certificationType?.Trim()) }, ct)).FirstOrDefault();
        if (status == 9) return LegacyJson(await ReallocateAsync(request, list, ct));

        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("CertificationType", request.certificationType);
        args.Add("AllotList", list.AsTableValuedParameter("DynamicSectionAllot"));
        return LegacyJson(await ExecAsync("SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR", args, ct));
    });

    /// <summary>The unit's plant address parts (dbo.Msme), joined as on the certificate by <see cref="JoinAddress"/>.</summary>
    public const string UnitAddressSql =
        "SELECT TOP (1) PAddress, PDistrictName, PStateName, PPin FROM dbo.Msme WHERE ZedId = @ZedId;";

    public sealed class AddressRow
    {
        public string? PAddress { get; init; }
        public string? PDistrictName { get; init; }
        public string? PStateName { get; init; }
        public string? PPin { get; init; }
    }

    /// <summary>
    /// 2026-12-17 (certification test: "KanpurKANPUR NAGARUTTAR PRADESH208001"): SP_APP_SA_CHECK_LOGIN joins the address parts
    /// without separators. "…, Kanpur, KANPUR NAGAR, UTTAR PRADESH-208001", as on the certificate; empty parts left out.
    /// </summary>
    public static string JoinAddress(string? address, string? district, string? state, string? pin)
    {
        var text = string.Join(", ", new[] { address, district, state }.Select(p => p?.Trim() ?? "").Where(p => p.Length > 0));
        var p = pin?.Trim() ?? "";
        return p.Length == 0 ? text : text.Length == 0 ? p : $"{text}-{p}";
    }

    /// <summary>The unit's address with its separators; the procedure's text when the parts cannot be read.</summary>
    private async Task<string> UnitAddressAsync(string zedId, string fallback, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return fallback;
        try
        {
            var r = (await db.QuerySqlAsync<AddressRow>(UnitAddressSql, new { ZedId = Ansi(zedId.Trim()) }, ct)).FirstOrDefault();
            return r is null ? fallback : JoinAddress(r.PAddress, r.PDistrictName, r.PStateName, r.PPin) is { Length: > 0 } joined ? joined : fallback;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Address of {ZedId} not readable; the procedure's text is sent", zedId);
            return fallback;
        }
    }

    /// <summary>SA/SubmitParameter: answers sent for a parameter exempted from the site assessment ({0}: its code).</summary>
    public const string ExemptedParameter = "Parameter {0} is exempted from the site assessment, so its answers are not needed. Please open the assessment again to refresh the parameters.";

    /// <summary>The unit's parameters of the level exempted from the site assessment (IsAssessmentExcempted 'Yes').</summary>
    public const string ExemptedParametersSql =
        "SELECT SectionId, SectionCode FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Level AND NcCount = 0 " +
        "AND LTRIM(RTRIM(ISNULL(IsAssessmentExcempted, ''))) = 'Yes';";

    public sealed class ExemptedRow
    {
        public int SectionId { get; init; }
        public string? SectionCode { get; init; }
    }

    private async Task<IReadOnlyList<ExemptedRow>> ExemptedParametersAsync(string? zedId, string? level, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return [];
        try
        {
            return (await db.QuerySqlAsync<ExemptedRow>(ExemptedParametersSql, new { ZedId = Ansi(zedId.Trim()), Level = Ansi(level.Trim()) }, ct)).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Exempted parameters of {ZedId} {Level} not readable; none assumed", zedId, level);
            return [];
        }
    }

    /// <summary>The parameter (by its id, else its code) is one of the exempted ones.</summary>
    public static bool IsExempted(IReadOnlyList<ExemptedRow> exempted, string? parameterId, string? parameterCode) =>
        exempted.Any(e => int.TryParse(parameterId?.Trim(), out var id) && id > 0
            ? e.SectionId == id && (string.IsNullOrWhiteSpace(parameterCode) || Same(e.SectionCode, parameterCode))
            : Same(e.SectionCode, parameterCode));

    public const string ReallocateAfterMeeting = "Parameters cannot be re-allocated after the opening meeting";
    public const string ReallocateAnswered = "Parameters cannot be re-allocated: answers are already synced for a parameter that would move";

    /// <summary>The unit's certification status for the level (8: to allocate, 9: allocated).</summary>
    public const string CertificationStatusSql =
        "SELECT TOP (1) CertificationStatus FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level " +
        "AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL;";

    /// <summary>
    /// The unit's parameters of the level with their assessor and the requirements answered (synced) in each: the site's answers
    /// (SaConformance; 2026-12-25: not the desktop's, which are always there on a Desktop + Onsite case).
    /// </summary>
    public const string AllocationStateSql =
        "SELECT S.SectionId, S.SectionCode, S.AssessorId, (SELECT COUNT(*) FROM dbo.MsmeRequirements R WHERE R.ZedId = S.ZedId AND R.SectionType = S.SectionType " +
        "AND R.SectionCode = S.SectionCode AND R.NcCount = 0 AND LTRIM(RTRIM(ISNULL(R.SaConformance, ''))) <> '') AS Answered " +
        "FROM dbo.MsmeSections S WHERE S.ZedId = @ZedId AND S.SectionType = @Level AND S.NcCount = 0;";

    /// <summary>
    /// The new allocation in one transaction, only while the unit is still allocated (status 9), recorded in MsmeHistory as
    /// the first allocation is (SP_APP_SA_ALLOT_SECTIONS_TO_COASSESSOR). Answers the parameters changed.
    /// </summary>
    public const string ReallocateSql =
        "SET XACT_ABORT ON;\nBEGIN TRAN;\n" +
        "UPDATE S SET S.AssessorId = J.AssessorId FROM dbo.MsmeSections S " +
        "INNER JOIN OPENJSON(@List) WITH (SectionId int '$.SectionId', SectionCode varchar(50) '$.SectionCode', AssessorId varchar(100) '$.AssessorId') J " +
        "ON S.SectionId = J.SectionId AND S.SectionCode = J.SectionCode " +
        "WHERE S.ZedId = @ZedId AND S.SectionType = @Level AND S.NcCount = 0 " +
        "AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId AND C.Certification = @Level AND C.CertificationStatus = 9);\n" +
        "DECLARE @Changed int = @@ROWCOUNT;\n" +
        "IF @Changed > 0 INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType) " +
        "VALUES (@ZedId, 'Sections re-allocated by Lead assessor before the opening meeting', GETDATE(), @Level, NULL);\n" +
        "COMMIT;\nSELECT @Changed;";

    /// <summary>
    /// The participants of the unit's opening meeting of the current round for the level (a finished round's rows carry its
    /// certificate's id). 2026-12-25: the app's meetings are stored without a RefId, which never matched, so none came back.
    /// </summary>
    public const string OpenMeetingParticipantsSql =
        "SELECT P.Name, P.Designation FROM dbo.MeetingParticipants P " +
        "CROSS APPLY (SELECT TOP (1) M.RefId FROM dbo.Meetings M WHERE M.ZedId = @ZedId AND M.CertificationType = @Level AND M.MeetingType = 'Open Meeting' " +
        "AND M.MeetCertId IS NULL ORDER BY M.Id DESC) M " +
        "WHERE P.ZedId = @ZedId AND P.CertificationType = @Level AND P.MeetingType = 'Open Meeting' AND P.MeetPartCertId IS NULL " +
        "AND (P.RefId = M.RefId OR (P.RefId IS NULL AND M.RefId IS NULL)) ORDER BY P.Id;";

    public sealed class MeetingPersonRow
    {
        public string? Name { get; init; }
        public string? Designation { get; init; }
    }

    /// <summary>Every parameter of the unit's level with its assessor (the lead's re-allocation before the opening meeting).</summary>
    public const string AllocatedSectionsSql =
        "SELECT SectionId, SectionName, SectionCode, IsAssessmentExcempted, AssessorId FROM dbo.MsmeSections " +
        "WHERE ZedId = @ZedId AND SectionType = @Level AND NcCount = 0 ORDER BY SectionId;";

    public sealed class AllocatedSectionRow
    {
        public int SectionId { get; init; }
        public string? SectionName { get; init; }
        public string? SectionCode { get; init; }
        public string? IsAssessmentExcempted { get; init; }
        public string? AssessorId { get; init; }
    }

    public sealed class AllocationStateRow
    {
        public int SectionId { get; init; }
        public string? SectionCode { get; init; }
        public string? AssessorId { get; init; }
        public int Answered { get; init; }
    }

    /// <summary>
    /// 2026-12-02: the lead's new allocation before the opening meeting (the legacy procedure allocates only once, at status
    /// 8). Refused once the opening meeting is submitted, and when a parameter that would move to another assessor already
    /// has answers synced (none should: the checklist opens after the opening meeting).
    /// </summary>
    private async Task<ServiceResponse> ReallocateAsync(SubmitAllocationRequest request, DataTable list, CancellationToken ct)
    {
        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.OpenMeetingSubmitted)
        {
            log.LogInformation("SA/SubmitAllocation: re-allocation of {ZedId} refused, the opening meeting is submitted", request.zedId);
            return ServiceResponse.Fail(ReallocateAfterMeeting);
        }
        var state = await db.QuerySqlAsync<AllocationStateRow>(AllocationStateSql, new { ZedId = Ansi(request.zedId?.Trim()), Level = Ansi(request.certificationType?.Trim()) }, ct);
        var wanted = list.Rows.Cast<DataRow>().Select(r => new
        {
            SectionId = int.TryParse(Convert.ToString(r["SectionId"], System.Globalization.CultureInfo.InvariantCulture), out var id) ? id : 0,
            SectionCode = Convert.ToString(r["SectionCode"], System.Globalization.CultureInfo.InvariantCulture)?.Trim(),
            AssessorId = Convert.ToString(r["AssessorId"], System.Globalization.CultureInfo.InvariantCulture)?.Trim(),
        }).ToList();
        var moving = state.Where(s => wanted.Any(w => w.SectionId == s.SectionId && Same(w.SectionCode, s.SectionCode) && !Same(w.AssessorId, s.AssessorId))).ToList();
        if (moving.Any(s => s.Answered > 0))
        {
            log.LogWarning("SA/SubmitAllocation: re-allocation of {ZedId} refused, answered parameters would move", request.zedId);
            return ServiceResponse.Fail(ReallocateAnswered);
        }
        try
        {
            await db.QuerySqlAsync<int>(ReallocateSql, new
            {
                ZedId = Ansi(request.zedId?.Trim()),
                Level = Ansi(request.certificationType?.Trim()),
                List = new DbString { Value = System.Text.Json.JsonSerializer.Serialize(wanted), IsAnsi = false, Length = -1 },
            }, ct);
            return new ServiceResponse { status = "1" };
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SA/SubmitAllocation: re-allocation of {ZedId} failed", request.zedId);
            return ServiceResponse.Fail(ErrorText);
        }
    }

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitSelfie(SubmitSelfieImageRequest request, CancellationToken ct) => Guarded(nameof(SubmitSelfie), async () =>
    {
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitSelfie), request.saId, request.zedId);

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (request.selfieImage is not { } selfie) return Fail(ErrorText);

        var photos = PhotoTable();
        if (!string.IsNullOrEmpty(selfie.photo))
        {
            var folder = storage.Folder("SaPhotos", request.zedId, request.certificationType);
            await storage.SaveBase64Async(selfie.photo, folder, MobileStorage.FileName(request.saId, ".jpg"), ct);
            AddPhoto(photos, selfie.photoId, selfie.name, selfie.timeStamp, selfie.latitude, selfie.longitude);
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSelfie), request.saId, request.zedId, request.certificationType, "Selfie", photos, ct));
    });

    /// <summary>
    /// Daily attendance of the site assessor app (punch in / punch out): the selfie is the multipart part <c>files</c>, its
    /// details the JSON text in <c>selfieMetadata</c>. SP_APP_SA_INSERT_DAILY_ATTENDANCE (ZEDCS_V2_LIVE) records it. The
    /// app calls SA/SubmitAttendance on the main services (app source, ZED_SA_Studio); the services source we were given
    /// has no such action although the procedure exists, so this follows the consultancy app's action: the lead or
    /// co-assessor allotted to the unit only, the photo stored as Attendance/{zed}/{cert}/{photoId}.jpg, the procedure's
    /// Status / Message answered as status / errorMessage.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitAttendance(SubmitAttendanceRequest request, IFormFile? files, IFormFile? turned, CancellationToken ct) => Guarded(nameof(SubmitAttendance), async () =>
    {
        // 2026-12-14: an app below the Admin's minimum version is asked to update (it keeps the punch and sends it once updated).
        if (await AppVersionGate.PunchRefusalAsync(HttpContext, AppVersionGate.Assessor, ct) is { } update)
            return LegacyJson(new ServiceResponse { status = "2", errorMessage = update });
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitAttendance), request.saId, request.zedId);
        if (files is null || files.Length <= 0) return Fail("Assessor selfie data not found.");
        if (request.attendanceType?.Length > 50 || request.comments?.Length > 4000) return Fail("Invalid Data.");
        // 2026-12-14: no punch-in before the visit's scheduled date (ScheduledStart).
        if (ScheduledStart.IsPunchIn(request.attendanceType)
            && await ScheduledStart.RefusalAsync(db, request.zedId, request.certificationType, ct) is { } early) return Fail(early);

        PhotoInformation? selfie = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(request.selfieMetadata))
                selfie = System.Text.Json.JsonSerializer.Deserialize<PhotoInformation>(request.selfieMetadata, Zed.Core.Mobile.LegacyJson.Read);
        }
        catch (System.Text.Json.JsonException)
        {
            selfie = null;
        }
        if (selfie is null || string.IsNullOrWhiteSpace(selfie.photoId)) return Fail(ErrorText);
        // 2026-12-13 (code review): a retry of a punch already stored (same selfie) is answered as saved; no second row.
        if (await PunchRecordedAsync(request, selfie.photoId, ct))
            return LegacyJson(new ServiceResponse { status = "1", errorMessage = request.attendanceType + " ATTENDANCE SUBMITTED SUCCESSFULLY" });
        if (PunchClock.Refusal(HttpContext.RequestServices.GetService<IConfiguration>(), selfie.timeStamp, PunchClock.IndiaNow, log) is { } clock)
            return Fail(clock);
        // 2026-11-21: one onsite assessment at a time (AssessorBusyDays), checked on the day the punch was taken (an offline
        // punch synced later is not judged by the day it arrived); a punch-out never starts an assessment.
        if (!IsPunchOut(request.attendanceType)
            && await BusyElsewhereAsync(request.saId, request.zedId, request.certificationType, ct, PunchDay(selfie.timeStamp)) is { } busyAttendance)
            return busyAttendance;

        var folder = storage.Folder("Attendance", request.zedId, request.certificationType);
        await storage.SaveAsync(files, folder, MobileStorage.FileName(selfie.photoId, ".jpg"), ct);

        ResultSets sets;
        try
        {
            sets = await db.QueryProcMultipleAsync("SP_APP_SA_INSERT_DAILY_ATTENDANCE", new
            {
                RefId = DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture),
                ZedId = request.zedId,
                AssessorId = request.saId,
                CertificationType = request.certificationType,
                AttendanceType = request.attendanceType,
                Comments = request.comments,
                PhotoId = selfie.photoId,
                Latitude = selfie.latitude,
                Longitude = selfie.longitude,
                TimeStamp = selfie.timeStamp,
            }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "SP_APP_SA_INSERT_DAILY_ATTENDANCE failed for {ZedId}", request.zedId);
            return Fail(ErrorText);
        }
        // One row: Status, Message.
        if (sets.Count == 0 || sets[0].Count == 0) return Fail(ErrorText);
        var values = sets[0][0].Values.ToList();
        var answer = new ServiceResponse
        {
            status = values.Count > 0 ? Convert.ToString(values[0], System.Globalization.CultureInfo.InvariantCulture) : null,
            errorMessage = values.Count > 1 ? Convert.ToString(values[1], System.Globalization.CultureInfo.InvariantCulture) : null,
        };
        // 2026-12-04: the selfie's face check stored on the punch (never refuses it; see FaceChecks). 2026-12-13 (code review): the
        // attempts are the higher of the app's number and the server's count of this assessor's CheckFace calls, counted afresh after.
        if (answer.status == "1")
        {
            var attempts = Math.Max(request.faceAttempts ?? 0, FaceChecksCounted(request.saId));
            await FaceChecks.RecordPunchAsync(HttpContext, db, Zed.Core.Faces.FacePunch.AssessorTable, files, turned, storage.MaxFileBytes, request.zedId,
                request.certificationType, request.saId?.Trim(), selfie.photoId, attempts > 0 ? attempts : request.faceAttempts, log, ct);
            ResetFaceChecks(request.saId);
        }
        return LegacyJson(answer);
    });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitSiteTour(SubmitSiteTourRequest request, CancellationToken ct) => Guarded(nameof(SubmitSiteTour), async () =>
    {
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitSiteTour), request.saId, request.zedId);
        // 2026-12-03 (the user: "Site tour will only be taken by lead now"): the co-assessor's photos are refused before
        // anything is stored; the app no longer offers the co-assessor the site tour.
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct))
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} co-assessor {SaId} sent site tour photos; refused (lead only)", request.zedId, request.saId);
            return Fail(SiteTourLeadOnly);
        }

        // 2026-12-03 (the owner): a site tour photo's remark (its name on the web) is at most 100 characters (EvidenceNames).
        if (EvidenceNames.Problem((request.siteTourPhotos ?? []).Select(p => p.comment)) is { } nameProblem)
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} {SaId} sent a site tour remark over {Max} characters; refused", request.zedId, request.saId, EvidenceNames.MaxLength);
            return Fail(nameProblem);
        }

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);

        // V4 (redesigned app): a photo may name its site tour section (Admin → Site Tour Sections, the unit's level and NIC
        // sector); the name stored (SaPhotos.Name, which the web's site review and remote assessment pages show) is then
        // "3. Production / Machine Shop - remark", cut to 200 characters. Without one, the comment as before. A section takes
        // at most its maximum of photos, the team's photos already stored included.
        // 2026-11-28: the lead assessor's site tour is the unit's: refused unless, with the team's photos already stored (an
        // earlier tour, or a co-assessor's photos sent before 2026-12-03), every section has its minimum. The app sends the
        // whole tour (siteTour) with every chunk, so the first chunk is refused before anything is stored.
        var sections = await UnitSiteTourSectionsAsync(request.zedId!, request.certificationType!, ct);
        var sent = (request.siteTourPhotos ?? []).Where(p => !string.IsNullOrEmpty(p.photo)).ToList();
        var tour = SiteTourOf(sent.Select(p => (p.photoId, p.section)), request.siteTour?.Select(p => (p.photoId, p.section)));
        // 2026-12-18 (the user): no section for the unit's level = no site tour (the apps then offer none).
        if (sections.Count == 0)
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} ({Level}) has no site tour sections; refused", request.zedId, request.certificationType);
            return Fail(SiteTourNotRequired);
        }
        foreach (var p in tour)
            if (!string.IsNullOrWhiteSpace(p.Section) && SiteTourSections.Find(sections, p.Section) is null)
                return Fail(UnknownSiteTourSection);
        if (request.siteTour is null)
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} lead {SaId} sent the site tour without its photo list (older app)", request.zedId, request.saId);
            return Fail(SiteTourNeedsUpdate);
        }
        var stored = await SiteTourSections.PhotosAsync(db, request.zedId!, request.certificationType!, ct);
        var counts = SiteTourSections.CountSubmitted(sections, stored, tour);
        if (sections.FirstOrDefault(t => counts[t.Id] > t.Max) is { } over)
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} section {Section} over its maximum of {Max}", request.zedId, over.Id, over.Max);
            return Fail(TooManySiteTourPhotos(over));
        }
        if (SiteTourSections.SubmitShortfall(sections, counts) is { } shortfall)
        {
            log.LogInformation("SA/SubmitSiteTour: {ZedId} refused, sections short of their photos: {Sections}", request.zedId,
                string.Join(", ", SiteTourSections.Missing(sections, counts).Select(s => s.Id)));
            return Fail(shortfall);
        }

        var photos = PhotoTable();
        foreach (var p in request.siteTourPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, request.certificationType, "SiteTour");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, ".jpg"), ct);
            var name = SiteTourSections.Find(sections, p.section) is { } section
                ? SiteTourSections.Name(SiteTourSections.Label(sections, section), p.comment) : p.comment;
            AddPhoto(photos, p.photoId, name, p.timeStamp, p.latitude, p.longitude);
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitSiteTour), request.saId, request.zedId, request.certificationType, "SiteTour", photos, ct));
    });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitParameter(SubmitParameterRequest request, CancellationToken ct) => Guarded(nameof(SubmitParameter), async () =>
    {
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitParameter), request.saId, request.zedId);

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (request.allottedParameterObj is not { requirements: { } requirements } parameter) return Fail(ErrorText);
        if (await RefuseCoParameterAsync(request, parameter.parameterCode, st.FinalSubmissionDone, ct) is { } others) return others;
        // 2026-12-17 (certification test): the web ignores answers to a parameter exempted from the site assessment; the app's are refused.
        if (IsExempted(await ExemptedParametersAsync(request.zedId, request.certificationType, ct), parameter.parameterId, parameter.parameterCode))
        {
            log.LogWarning("Refused SA/SubmitParameter: {SaId} answered parameter {Code} of {ZedId} {Level}, exempted from the site assessment",
                request.saId, parameter.parameterCode, request.zedId, request.certificationType);
            return Fail(string.Format(System.Globalization.CultureInfo.InvariantCulture, ExemptedParameter, parameter.parameterCode?.Trim()));
        }

        // 2026-12-25: answers of another assessment of the unit (an older level or application kept on the phone) are refused; the
        // procedure saves none of them, and the app took its "1" as saved.
        var unknown = await db.QuerySqlAsync<long>(OtherRequirementsSql, new
        {
            ZedId = Ansi(request.zedId), Level = Ansi(request.certificationType), Code = Ansi(parameter.parameterCode),
            Ids = System.Text.Json.JsonSerializer.Serialize(requirements.Select(r => r.id).Distinct()),
        }, ct);
        if (unknown.Count > 0)
        {
            log.LogWarning("Refused SA/SubmitParameter: requirements {Ids} sent by {SaId} are not of parameter {Code} of {ZedId} {Level}",
                string.Join(", ", unknown), request.saId, parameter.parameterCode, request.zedId, request.certificationType);
            return Fail(OtherAssessmentAnswers);
        }

        // V4: a requirement with checkpoints is answered checkpoint by checkpoint, with the web's rules (CheckpointAnswers);
        // its conformance and remarks follow from the answers, not from the app's Yes / No.
        // 2026-12-30 (rule 59): with what a Yes needs, for a case paid since.
        var checkpoints = await YesEvidenceRule.MarkSiteAsync(db, request.zedId ?? "", request.certificationType ?? "",
            await CheckpointAnswers.LoadAsync(db, request.zedId ?? "", request.certificationType ?? "", null, "dbo", log, ct), log, ct);
        var checkpointPhotos = new List<(int RequirementId, string OptionCode, List<string> PhotoIds)>();
        var decisions = new Dictionary<int, CheckpointAnswers.Decision>();
        var withoutPhotos = new List<int>();
        bool? yesRule = checkpoints.Any(c => c.YesNeeds is not null) ? true : null;
        foreach (var r in requirements)
        {
            var mine = checkpoints.Where(c => c.RequirementId == r.id).ToList();
            if (mine.Count == 0)
            {
                // Rule 59 on a requirement without checkpoints: its own photo and remark.
                if (CheckpointAnswers.Normalise(r.conformance) != CheckpointAnswers.Yes) continue;
                yesRule ??= await YesEvidenceRule.AppliesAsync(db, request.zedId, request.certificationType, log, ct);
                if (yesRule != true) continue;
                var sent = (r.addedEvidences ?? []).Count(p => !string.IsNullOrWhiteSpace(p.photoId));
                if (await YesEvidenceRule.RequirementProblemAsync(db, request.zedId!, request.certificationType!, r.id, r.conformance, r.comments, sent, ct) is { } yesProblem) return Fail($"{r.code}: {yesProblem}");
                continue;
            }
            if (r.checkpointAnswers is not { Count: > 0 } answers)
            {
                log.LogWarning("SA app {SaId} sent requirement {Id} of {ZedId} without its checkpoint answers (old app)", request.saId, r.id, request.zedId);
                return Fail(CheckpointsNeedUpdate);
            }
            // 2026-12-15: an evidence the assessor photographed here counts for Yes (CheckpointAnswers.Check).
            var captured = (r.evidenceChecks ?? []).Where(x => x.photoIds is { Count: > 0 } && !string.Equals(x.available, "No", StringComparison.OrdinalIgnoreCase))
                .Select(x => (long)x.id).ToHashSet();
            var sentPhotos = (r.addedEvidences ?? []).Select(p => p.photoId?.Trim() ?? "").Where(p => p.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string>? PhotosOf(CheckpointAnswerInfo a) => a.photoIds?.Select(p => p?.Trim() ?? "").Where(sentPhotos.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // An app that does not say which photo is of which checkpoint; the answers stay on the phone. The photos of a listed
            // evidence come with evidenceChecks only (the checkpoint then has no photoIds): Decide checks those.
            bool Untold(CheckpointAnswerInfo a) => a.photoIds is null && CheckpointAnswers.Normalise(a.answer) == CheckpointAnswers.Yes
                && mine.FirstOrDefault(c => c.Id == a.id) is { YesNeeds: not null } c && (r.evidenceChecks is null || c.Evidences.Count == 0);
            if (answers.Any(Untold))
            {
                log.LogWarning("SA app {SaId} sent requirement {Id} of {ZedId} without the photos of its checkpoints (old app)", request.saId, r.id, request.zedId);
                return Fail(CheckpointPhotosNeedUpdate);
            }
            // The photos sent replace the requirement's earlier ones, so those do not count; without any the server's stay (a reinstalled phone).
            if (sentPhotos.Count > 0) mine = mine.Select(c => c.YesNeeds is { } n ? c with { YesNeeds = n with { Pictures = 0 } } : c).ToList();
            checkpointPhotos.AddRange(mine.Where(c => c.YesNeeds is not null).Select(c => (r.id, c.OptionCode, answers.Where(a => a.id == c.Id).SelectMany(a => PhotosOf(a) ?? []).ToList()))
                .Where(x => x.Item3.Count > 0));
            var (decision, problem) = CheckpointAnswers.Decide(mine,
                new CheckpointAnswers.SaveRequest(answers.Select(a => new CheckpointAnswers.AnswerRequest(a.id, a.answer, a.actions, a.remarks) { PhotoIds = PhotosOf(a) }).ToList(), r.comments),
                CheckpointAnswers.Stage.Site, captured: captured);
            if (decision is null) return Fail($"{r.code}: {problem}");
            decisions[r.id] = decision;
            // 2026-12-25: changed on the phone to No at every checkpoint, where the app keeps no photo: the earlier answer's photos go
            // too. Any other answer without photos may have them on the server only (a reinstalled phone), so those stay.
            if (r.addedEvidences is { Count: 0 } && decision.Answers.All(a => a.Answer.Value == CheckpointAnswers.No)
                && mine.Any(c => c.Site is { } before && before.Value != CheckpointAnswers.No))
                withoutPhotos.Add(r.id);
        }

        // V4: each evidence the Admin lists for a requirement is answered at the site (Yes with its photo, or No); a No keeps
        // the requirement from conforming (SiteEvidenceChecks).
        var listed = await SiteEvidenceChecks.LoadAsync(db, request.zedId ?? "", request.certificationType ?? "", "dbo", log, ct);
        // Rule 63: an optional evidence holds nothing back in a case paid since.
        var optionalFree = listed.Any(e => !e.Mandatory) && (yesRule ?? await YesEvidenceRule.AppliesAsync(db, request.zedId, request.certificationType, log, ct));
        var limits = listed.Count == 0 ? EvidencePhotoLimits.Standard : await EvidencePhotoLimits.CaseAsync(db, request.zedId, request.certificationType, log, ct);
        var checked_ = new List<(IReadOnlyList<SiteEvidenceChecks.Listed> Listed, List<SiteEvidenceChecks.Check> Checks)>();
        foreach (var r in requirements)
        {
            var mine = listed.Where(e => e.RequirementId == r.id).ToList();
            if (mine.Count == 0) continue;
            if (r.evidenceChecks is null)
            {
                log.LogWarning("SA app {SaId} sent requirement {Id} of {ZedId} without its evidence checks (old app)", request.saId, r.id, request.zedId);
                return Fail(EvidenceNeedUpdate);
            }
            var checks = r.evidenceChecks.Select(x => new SiteEvidenceChecks.Check(x.id, x.available, x.photoIds)).ToList();
            var decided = decisions.GetValueOrDefault(r.id);
            var yes = decided is null ? [] : decided.Answers.Where(a => a.Answer.Value == CheckpointAnswers.Yes).Select(a => a.Checkpoint.OptionCode).ToList();
            var photoIds = (r.addedEvidences ?? []).Select(p => p.photoId?.Trim() ?? "").Where(p => p.Length > 0).ToList();
            if (SiteEvidenceChecks.Problem(mine, checks, photoIds, yes, decided?.Conformance ?? r.conformance, optionalFree, limits.Listed) is { } evidenceProblem)
                return Fail($"{r.code}: {evidenceProblem}");
            checked_.Add((mine, checks));
        }

        var reqs = Table("RequirementId", "RequirementCode", "Conformance", "AssessorRemarks");
        var photos = PhotoTable();
        foreach (var r in requirements)
        {
            var decided = decisions.GetValueOrDefault(r.id);
            AddRow(reqs, r.id.ToString(System.Globalization.CultureInfo.InvariantCulture), r.code ?? "",
                decided?.Conformance ?? r.conformance, decided is null ? r.comments ?? "" : decided.Remarks ?? "");
            foreach (var p in r.addedEvidences ?? [])
            {
                // Evidence photos were uploaded by SubmitEvidences; here only their ids are linked.
                if (!string.IsNullOrEmpty(p.photoId))
                    AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude,
                        r.id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        if (reqs.Rows.Count == 0) return EmptyList(nameof(SubmitParameter));

        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("AssessorId", request.saId);
        args.Add("CertificationType", request.certificationType);
        args.Add("ParameterId", parameter.parameterId);
        args.Add("ParameterCode", parameter.parameterCode);
        args.Add("PhotoType", "Parameters");
        args.Add("RequirementsList", reqs.AsTableValuedParameter("DynamicRequirementsList"));
        if (photos.Rows.Count > 0) args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        var result = await ExecAsync("SP_APP_SA_SAVE_PARAMETER", args, ct);
        if (result.status == "1")
        {
            // The procedure replaces only the photos of requirements sent with some.
            if (withoutPhotos.Count > 0)
                await db.ExecuteSqlAsync(RemoveRequirementPhotosSql, new
                {
                    ZedId = Ansi(request.zedId), Level = Ansi(request.certificationType), Ids = System.Text.Json.JsonSerializer.Serialize(withoutPhotos),
                }, ct);
            // 2026-12-30 (rule 59): each photo with its checkpoint, for the website's card.
            foreach (var (requirementId, optionCode, ids) in checkpointPhotos)
                await SitePictures.TieAsync(db, request.zedId!, request.certificationType!, requirementId, optionCode, ids, ct);
            foreach (var decision in decisions.Values)
                await CheckpointAnswers.SaveAsync(db, request.zedId!, request.certificationType!, CheckpointAnswers.Stage.Site, decision, request.saId ?? "", ct);
            foreach (var (mine, checks) in checked_)
                await SiteEvidenceChecks.SaveAsync(db, request.zedId!, mine, checks, request.saId ?? "", ct);
            // 2026-12-04 (migration 0133): the app's own answers, which the onsite review on the web cannot raise to Yes.
            await SiteAppAnswers.SaveAsync(db, request.zedId!, request.certificationType!, decisions.Values,
                requirements.Select(r => ((long)r.id, decisions.GetValueOrDefault(r.id)?.Conformance ?? r.conformance)), log, ct);
        }
        return LegacyJson(result);
    });

    /// <summary>
    /// The requirement ids of a save that are not rows of the parameter for this unit, level and round (the rows SA/Assessment
    /// sends: SP_APP_SA_CHECK_LOGIN reads the certification's NcCount).
    /// </summary>
    public const string OtherRequirementsSql =
        "SELECT CAST(J.value AS bigint) FROM OPENJSON(@Ids) J WHERE NOT EXISTS (SELECT 1 FROM dbo.MsmeRequirements R " +
        "WHERE R.Id = CAST(J.value AS bigint) AND R.ZedId = @ZedId AND R.SectionType = @Level AND R.SectionCode = @Code " +
        "AND ISNULL(R.NcCount, 0) = ISNULL((SELECT TOP (1) C.NcCount FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId AND C.Certification = @Level " +
        "AND C.SiteAssessorId IS NOT NULL AND C.SaCertificateNo IS NULL), 0));";

    /// <summary>The site photos linked to some requirements, as SP_APP_SA_SAVE_PARAMETER removes them before it links the new ones.</summary>
    public const string RemoveRequirementPhotosSql =
        "DELETE FROM dbo.SaRequirementPhotos WHERE ZedId = @ZedId AND Certification = @Level AND NcCount = 0 " +
        "AND RequirementId IN (SELECT CAST(J.value AS int) FROM OPENJSON(@Ids) J);";

    /// <summary>SA/SubmitParameter: the answers are of another assessment of the unit (an older level or application on the phone).</summary>
    public const string OtherAssessmentAnswers =
        "These answers belong to another assessment of this unit, so they are not saved. Please remove this assessment from the phone with Clear data, " +
        "open it again and answer the parameter again.";

    /// <summary>
    /// 2026-12-02: the case's own totals for its level and sector questionnaire (the parameters not exempted from the site
    /// assessment and their requirements of the current NC round), so the app's "Assessment progress" reads "0 of 56
    /// requirements · 14 parameters" before the lead allots the parameters (or for an assessor allotted none).
    /// </summary>
    public const string CaseTotalsSql =
        "DECLARE @Nc int = (SELECT TOP (1) ISNULL(NcCount, 0) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level " +
        "AND SiteAssessorId IS NOT NULL AND SaCertificateNo IS NULL);\n" +
        "SELECT (SELECT COUNT(*) FROM dbo.MsmeSections S WHERE S.ZedId = @ZedId AND S.SectionType = @Level AND ISNULL(S.IsAssessmentExcempted, '') <> 'Yes') AS Parameters, " +
        "(SELECT COUNT(*) FROM dbo.MsmeRequirements R INNER JOIN dbo.MsmeSections S ON S.ZedId = R.ZedId AND S.SectionType = R.SectionType AND S.SectionCode = R.SectionCode " +
        "WHERE R.ZedId = @ZedId AND R.SectionType = @Level AND R.NcCount = ISNULL(@Nc, 0) AND ISNULL(S.IsAssessmentExcempted, '') <> 'Yes') AS Requirements, " +
        "(SELECT TOP (1) NULLIF(SaResetCount, 0) FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Level) AS Resets;";

    public sealed class CaseTotalsRow
    {
        public int Parameters { get; init; }
        public int Requirements { get; init; }
        /// <summary>2026-12-29 (0292): resets by the Master Admin; null when never.</summary>
        public int? Resets { get; init; }
    }

    /// <summary>The NIC 2-digit sector's name (dbo.Sectors, the sector master).</summary>
    public const string SectorNameSql = "SELECT TOP (1) SectorName FROM dbo.Sectors WHERE LTRIM(RTRIM(SectorCode)) = @Code;";

    /// <summary>2026-12-30 (rule 59): SA/SubmitParameter: a Yes sent without saying which photo is its evidence (an older app).</summary>
    public const string CheckpointPhotosNeedUpdate =
        "Please update the ZED SA app: every Yes now needs its own photo and remark. Your answers and photos stay on this phone.";

    /// <summary>SA/SubmitParameter: a requirement with listed evidences sent without their checks (an older app).</summary>
    public const string EvidenceNeedUpdate = "Please update the ZED SA app to answer the evidences listed for this requirement.";

    /// <summary>
    /// 2026-12-18 (the user): SA/SubmitSiteTour for a unit whose level the Admin ticked no site tour section for (Admin → Site
    /// Tour Sections): it has no site tour, and its closing meeting goes ahead without one.
    /// </summary>
    public const string SiteTourNotRequired =
        "No site tour is needed for this unit's level. Please open the assessment again (sign in again if needed) and go on to the closing meeting.";

    /// <summary>SA/SubmitSiteTour: a photo's section is not one of the unit's (<see cref="SiteTourSections"/>).</summary>
    /// 2026-11-08: worded for the usual cause, a section the Admin changed after the app read the sections.
    public const string UnknownSiteTourSection =
        "This site tour section has been changed. Please open the assessment again (sign in again if needed), choose the section and send the photo again.";

    /// <summary>SA/SubmitSiteTour: the section would have more photos than its maximum.</summary>
    public static string TooManySiteTourPhotos(SiteTourSection s) =>
        $"Site Tour: \"{s.Title}\" takes at most {s.Max} photo{(s.Max == 1 ? "" : "s")}. Please remove the extra photos.";

    /// <summary>SA/SubmitSiteTour: the lead's app sent the site tour without the whole tour's photo list (an older app).</summary>
    public const string SiteTourNeedsUpdate = "Please update the ZED SA app to submit the site tour.";

    /// <summary>SA/SubmitSiteTour: a co-assessor sent site tour photos (2026-12-03: the lead assessor takes the site tour).</summary>
    public const string SiteTourLeadOnly = "The site tour is taken by the Lead Assessor only.";

    /// <summary>
    /// The whole site tour being submitted: the photo list the app sent (<c>siteTour</c>) and this chunk's photos, one entry
    /// per photo id (a chunk's photo not in the list is added).
    /// </summary>
    internal static IReadOnlyList<(string? PhotoId, string? Section)> SiteTourOf(IEnumerable<(string? PhotoId, string? Section)> chunk,
        IEnumerable<(string? PhotoId, string? Section)>? list)
    {
        var all = new List<(string? PhotoId, string? Section)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in (list ?? []).Concat(chunk))
            if (string.IsNullOrEmpty(p.PhotoId) || ids.Add(p.PhotoId)) all.Add(p);
        return all;
    }

    /// <summary>The site tour sections asked of the unit (Admin → Site Tour Sections; its level and NIC sector).</summary>
    private Task<IReadOnlyList<SiteTourSection>> UnitSiteTourSectionsAsync(string zedId, string certificationType, CancellationToken ct) =>
        // 2026-12-19 (migration 0253): the sections the Admin had when the case was paid.
        SiteTourSections.UnitAsync(settings, db, zedId.Trim(), certificationType, ct);

    /// <summary>An app without checkpoint answers (before V4) for a requirement that has checkpoints.</summary>
    internal const string CheckpointsNeedUpdate =
        "Please update the ZED SA app to answer this requirement checkpoint by checkpoint.";

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitOfiComments(SubmitOfiCommentsRequest request, CancellationToken ct) => Guarded(nameof(SubmitOfiComments), async () =>
    {
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitOfiComments), request.saId, request.zedId);

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);

        return LegacyJson(await ExecAsync("SP_APP_SA_SAVE_OFI_COMMENTS", new
        {
            ZedId = request.zedId,
            AssessorId = request.saId,
            CertificationType = request.certificationType,
            ParameterId = request.parameterId,
            ParameterCode = request.parameterCode,
            OfiComments = request.ofiComments,
        }, ct));
    });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitStartAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitStartAssessment), async () =>
    {
        RequireCertification(request.certificationType);
        // 2026-12-25: the lead's only, as in the app.
        if (await RefuseNotLeadAsync(nameof(SubmitStartAssessment), request.saId, request.zedId, request.certificationType, ct) is { } notLead) return notLead;
        // 2026-12-13 (code review): a retry (the app's queue sends the meeting again when the first answer was lost) succeeds when
        // this assessor's opening meeting of the current round is already recorded; nothing is saved twice.
        if (await MeetingRecordedAsync(nameof(SubmitStartAssessment), request, "Open Meeting", ct)) return LegacyJson(new ServiceResponse { status = "1" });
        // 2026-12-14: no opening meeting before the visit's scheduled date (ScheduledStart).
        if (await ScheduledStart.RefusalAsync(db, request.zedId, request.certificationType, ct) is { } early) return Fail(early);
        // 2026-11-21: one onsite assessment at a time (AssessorBusyDays), on the day the meeting photo was taken (2026-12-13).
        if (await BusyElsewhereAsync(request.saId, request.zedId, request.certificationType, ct,
                PunchDay(request.assessmentPhotos?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.timeStamp))?.timeStamp)) is { } busyStart)
            return busyStart;

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (st.OpenMeetingSubmitted) return Fail(OpenSubmitted + request.zedId);
        // 2026-11-30: photo, remarks and a participant from the unit; the assessors always among the participants (SAController.OpenMeeting.cs).
        var assessors = await MeetingAssessorsAsync(request.zedId!, request.certificationType!, ct);
        if (CheckOpenMeeting(request, assessors, out var attended) is { } incomplete) return Fail(incomplete);

        var participants = Participants(attended);
        var photos = await SaveMeetingPhotosAsync(request, ct);
        return LegacyJson(await SaveMeetingAsync(request, participants, photos, "Open Meeting", request.inputComment, ct));
    });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitEndAssessment(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEndAssessment), async () =>
    {
        RequireCertification(request.certificationType);
        // userType 2 (co-assessor) records its final submit; anything else is the lead's closing
        // meeting, which completes the SA (status 13), so the role sent must be the real one.
        var coAssessor = request.userType == 2;
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, coAssessor ? Role.Co : Role.Lead, ct))
            return NotAllotted(nameof(SubmitEndAssessment), request.saId, request.zedId);
        // 2026-12-13 (code review): a retried final submit (co-assessor) or closing meeting (lead) succeeds when it is already recorded.
        if (await MeetingRecordedAsync(nameof(SubmitEndAssessment), request, coAssessor ? "Final Submit" : "Close Meeting", ct))
            return LegacyJson(new ServiceResponse { status = "1" });

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        // 2026-11-17 (approved): every item of the Admin's assessor final submit checklist (Onsite) ticked; an older app (no list
        // sent) is let through as before.
        IReadOnlyList<ChecklistItem> asked = [];
        if (request.submitChecklist is not null)
        {
            asked = WithoutTour(await UnitSiteTourSectionsAsync(request.zedId!, request.certificationType!, ct),
                await SubmissionChecklists.AskedAsync(settings, SubmissionChecklists.AssessorSubmitKind, SubmissionChecklists.Onsite, ct));
            if (SubmissionChecklists.Unticked(asked, request.submitChecklist) is { } unticked) return Fail(unticked);
        }
        else
        {
            log.LogWarning("{SaId}: SubmitEndAssessment of {ZedId} without the submission checklist (older app)", request.saId, request.zedId);
        }
        if (coAssessor)
        {
            if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
            if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
            if (st.FinalSubmissionDone) return Fail("MSME SA Final Submission done for the ZEDID: " + request.zedId);
            if (!st.AllParametersSyncedByCo) return Fail(NotSynced + request.zedId);
            if (CheckEndComment(request.endComment, co: true) is { } noComment) return Fail(noComment);
            return LegacyJson(await RecordChecklistAsync(await SaveMeetingAsync(request, null, null, "Final Submit", request.endComment, ct), request, asked, "Co-assessor", ct));
        }

        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (!st.AllParametersSyncedByLead) return Fail(NotSynced + request.zedId);
        if (await CoNotSubmittedAsync(st, request.zedId!, request.certificationType!, ct) is { } waits) return Fail(waits);

        // V4: every site tour section of the unit has its minimum of photos (the team's, as stored).
        var sections = await UnitSiteTourSectionsAsync(request.zedId!, request.certificationType!, ct);
        var counts = SiteTourSections.Count(sections, (await SiteTourSections.PhotosAsync(db, request.zedId!, request.certificationType!, ct)).Select(r => (r.PhotoId, r.Name)));
        if (SiteTourSections.Shortfall(sections, counts) is { } shortfall) return Fail(shortfall);
        if (CheckEndComment(request.endComment, co: false) is { } missing) return Fail(missing);

        var participants = Participants(request.endParticipants);
        var photos = await SaveMeetingPhotosAsync(request, ct);
        return LegacyJson(await RecordChecklistAsync(await SaveMeetingAsync(request, participants, photos, "Close Meeting", request.endComment, ct), request, asked,
            "Lead assessor", ct));
    });

    /// <summary>
    /// 2026-12-29 (the user: "Lead can close the assessment through mobile app only after the submission of co-assessor. You check
    /// first."): asked by the lead's app before the closing meeting; <c>ready</c> false with the reason while the co-assessor's
    /// parameters or Final Submit are missing. SubmitEndAssessment checks the same again.
    /// </summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> CloseReadiness(BaseServiceRequest request, CancellationToken ct) => Guarded(nameof(CloseReadiness), async () =>
    {
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct))
            return NotAllotted(nameof(CloseReadiness), request.saId, request.zedId);
        var waits = await CoNotSubmittedAsync(await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct), request.zedId!, request.certificationType!, ct);
        return LegacyJson(new CloseReadinessResponse { status = "1", ready = waits is null, reason = waits });
    });

    public sealed class CloseReadinessResponse : ServiceResponse
    {
        public bool ready { get; set; }
        public string? reason { get; set; }
    }

    /// <summary>Why the lead cannot close yet: the co-assessor (named) has not sent everything; null when the closing can go ahead.</summary>
    private async Task<string?> CoNotSubmittedAsync(SaStatus st, string zedId, string certification, CancellationToken ct)
    {
        if (st.AllParametersSyncedByCo && st.FinalSubmissionDone) return null;
        var name = (await MeetingAssessorsAsync(zedId, certification, ct)).FirstOrDefault(a => a.designation == "Assessor")?.name;
        return CoNotSubmitted(name, st.AllParametersSyncedByCo);
    }

    internal static string CoNotSubmitted(string? name, bool synced) =>
        $"The co-assessor{(string.IsNullOrWhiteSpace(name) ? "" : " " + name.Trim())} has not {(synced ? "done the Final Submit" : "synced all the parameters")} in the app yet. " +
        "You can close the assessment after the co-assessor's Final Submit.";

    /// <summary>The ticks of a successful SubmitEndAssessment, recorded with it (stage Onsite).</summary>
    private async Task<ServiceResponse> RecordChecklistAsync(ServiceResponse saved, SubmitAssessmentRequest request, IReadOnlyList<ChecklistItem> asked, string role,
        CancellationToken ct)
    {
        if (saved.status == "1" && asked.Count > 0)
            await SubmissionChecklists.TryRecordAsync(db, log, request.zedId!.Trim(), request.certificationType!.Trim(), SubmissionChecklists.AssessorSubmitKind,
                SubmissionChecklists.Onsite, 0, asked, role, null, request.saId!.Trim(), null, ct);
        return saved;
    }

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", "userName", TokenRequired = true)]
    public Task<IActionResult> SubmitBasicInformation(BasicInformationRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInformation), async () =>
    {
        if (await RefuseNotLeadAsync(nameof(SubmitBasicInformation), First(request.saId, request.userName), request.zedId, request.certificationType, ct) is { } refused)
            return refused;
        if (request.basicInformation is not { } info) return Fail("No data found.");

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        // Admin → App Forms: the Admin's fields (customFields) and, for builds that name the formVersion, the required fields.
        var appForm = await AppFormSubmission.CheckAsync(HttpContext, AppFormCatalogue.AssessorBasicInfo, portal.System,
            request.customFields, request.formVersion, AppFormSubmission.Answers(info), ct, request.zedId, request.certificationType, request.productWise);
        if (appForm.Error is { } formError) return Fail(formError);
        // The old code joined the list without a null check and failed here; it may be left out once the Admin made it optional or hid it.
        if (info.energySources is null)
        {
            if (appForm.Form.IsRequired("energySources")) return Fail(ErrorText);
            info.energySources = [];
        }

        var productPhotos = PhotoTable();
        var descriptionPhotos = PhotoTable();
        var products = Table("ProductName", "Exported", "ProductPhoto", "ProductDescriptionPhoto");
        var details = new List<(IProductAnswers Product, string? Photo, string? DescriptionPhoto)>();
        var rawMaterials = Table("Name", "Percentage", "CountryName");
        foreach (var p in info.productDetailsList ?? [])
        {
            if (p.productPhoto is { } pp)
                AddPhoto(productPhotos, pp.photoId, "Product Photo", pp.timeStamp, pp.latitude, pp.longitude, pp.isPdf ? "pdf" : "jpg");
            if (p.productDescriptionPhoto is { } dp)
                AddPhoto(descriptionPhotos, dp.photoId, "Product Description Photo", dp.timeStamp, dp.latitude, dp.longitude, dp.isPdf ? "pdf" : "jpg");
            var photo = p.productPhoto ?? new PhotoInformation();
            var description = p.productDescriptionPhoto ?? new PhotoInformation();
            var photoFile = photo.photoId + (photo.isPdf ? ".pdf" : ".jpg");
            var descriptionFile = description.photoId + (description.isPdf ? ".pdf" : ".jpg");
            AddRow(products, p.productName, p.exported, photoFile, descriptionFile);
            details.Add((p, photoFile, descriptionFile));
        }
        foreach (var r in info.rawMaterialsList ?? [])
            AddRow(rawMaterials, r.rawMaterialName, r.rawMaterialPercentage, r.countryName);

        var args = new DynamicParameters();
        args.Add("RefId", DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture));
        args.Add("ZedId", request.zedId);
        args.Add("CertificationType", request.certificationType);
        args.Add("AuditsConducted", info.auditsConducted);
        // 2026-12-29: on a form with the details of each product these belong to the products (SaveProductsAsync), not to the unit.
        args.Add("DomesticCustomers", appForm.UnitDomesticCustomers(info.domesticCustomers));
        args.Add("InternationalCustomers", appForm.UnitAnswer(info.internationalCustomers));
        args.Add("RawMaterialImported", info.rawMaterialImported);
        args.Add("OutsourcedProcesses", info.outsourcedProcesses);
        args.Add("EnergySources", string.Join(",", info.energySources));
        args.Add("ManufacturingCapacityUnits", appForm.UnitAnswer(info.monthlyManufacturingCapacityUnits));
        args.Add("ManufacturingCapacityValue", appForm.UnitAnswer(info.monthlyManufacturingCapacityValue));
        args.Add("MonthlyUtilizationUnits", appForm.UnitAnswer(info.monthlyUtilizationUnits));
        args.Add("MonthlyUtilizationValue", appForm.UnitAnswer(info.monthlyUtilizationValue));
        // The old code sent each photo list only when the *other* list had rows, and an empty list
        // made SqlClient throw; so exactly one empty photo list failed the call. Kept as it was, unless the Admin made the
        // missing photo optional or hid it: then only the list with rows is sent (an omitted table parameter is empty).
        if ((productPhotos.Rows.Count > 0) != (descriptionPhotos.Rows.Count > 0) &&
            appForm.Form.IsRequired(productPhotos.Rows.Count == 0 ? "productDetailsList/productPhoto" : "productDetailsList/productDescriptionPhoto"))
            return EmptyList(nameof(SubmitBasicInformation));
        if (descriptionPhotos.Rows.Count > 0) args.Add("ProductDescriptionPhotos", descriptionPhotos.AsTableValuedParameter("DynamicPhotoList2"));
        if (productPhotos.Rows.Count > 0) args.Add("ProductPhotos", productPhotos.AsTableValuedParameter("DynamicPhotoList2"));
        if (products.Rows.Count > 0) args.Add("ProductList", products.AsTableValuedParameter("ProductDetails2"));
        if (rawMaterials.Rows.Count > 0) args.Add("RawMaterialList", rawMaterials.AsTableValuedParameter("RawMaterial"));
        var result = await ExecAsync("SP_APP_SA_INSERT_BASIC_INFO", args, ct);
        if (result.status == "1" && !await appForm.SaveProductsAsync(db, ProductAnswers.SiteTable, request.zedId ?? "", request.certificationType ?? "", details, log, ct))
            result = ServiceResponse.Fail(ErrorText);
        if (result.status == "1" && !await appForm.SaveAsync(request.zedId ?? "", request.certificationType ?? "", First(request.saId, request.userName) ?? "", log, ct))
            result = ServiceResponse.Fail(ErrorText);
        return LegacyJson(result);
    });

    /// <summary>The app names the assessor in saId (the old model read userName, so nothing was checked); either is taken.</summary>
    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", "userName", TokenRequired = true)]
    public Task<IActionResult> SubmitBasicInfoPhotos(SubmitPhotosRequest request, CancellationToken ct) => Guarded(nameof(SubmitBasicInfoPhotos), async () =>
    {
        RequireCertification(request.certificationType);
        if (await RefuseNotLeadAsync(nameof(SubmitBasicInfoPhotos), First(request.saId, request.userName), request.zedId, request.certificationType, ct) is { } refused)
            return refused;
        if (request.photos is null) return Fail("No photos found.");

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, null, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);

        foreach (var p in request.photos)
        {
            if (p?.photo is null) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, request.certificationType, "BasicInfo");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, p.isPdf ? ".pdf" : ".jpg"), ct);
        }
        return LegacyJson(new ServiceResponse { status = "1" });
    });

    [HttpPost]
    [DeviceBound(MobileApps.SiteAssessor, "saId", TokenRequired = true)]
    public Task<IActionResult> SubmitEvidences(SubmitAssessmentRequest request, CancellationToken ct) => Guarded(nameof(SubmitEvidences), async () =>
    {
        RequireCertification(request.certificationType);
        if (!await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.LeadOrCo, ct))
            return NotAllotted(nameof(SubmitEvidences), request.saId, request.zedId);
        // 2026-12-25: the role of the allotment, not the userType sent.
        var coAssessor = !await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct);

        var st = await CheckSaStatusAsync(request.zedId, request.certificationType, request.saId, ct);
        if (st.ClosingMeetingSubmitted) return Fail(Closed + request.zedId);
        if (!st.OpenMeetingSubmitted) return Fail(OpenNotSubmitted + request.zedId);
        if (coAssessor && st.FinalSubmissionDone) return Fail("MSME SA Final Submit done for the ZEDID: " + request.zedId);

        if (request.addedEvidences is not { Count: > 0 } evidences) return LegacyJson(new ServiceResponse { status = "1" });
        // 2026-12-03 (the owner): an evidence name is at most 100 characters (EvidenceNames); nothing is stored otherwise.
        if (EvidenceNames.Problem(evidences.Where(p => !string.IsNullOrEmpty(p.photo)).Select(p => p.name)) is { } nameProblem)
        {
            log.LogInformation("SA/SubmitEvidences: {ZedId} {SaId} sent an evidence name over {Max} characters; refused", request.zedId, request.saId, EvidenceNames.MaxLength);
            return Fail(nameProblem);
        }
        var photos = PhotoTable();
        foreach (var p in evidences)
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, request.certificationType, "SiteTour");
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(p.photoId, ".jpg"), ct);
            AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude);
        }
        return LegacyJson(await SavePhotosAsync(nameof(SubmitEvidences), request.saId, request.zedId, request.certificationType, "Evidences", photos, ct));
    });

    // The hotel self-assessment leftovers (GetSiteAssessmentDetails, UpdateSaDeclaration, SubmitSaReg, GetAmounts) were
    // removed before go-live: they acted on SelfAssessments / SaPaymentCases by registration number with no identity, and
    // no app calls them (SECURITY-FINDINGS #49).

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
            log.LogError(ex, "SA/{Action} failed", action);
            return Fail(ErrorText);
        }
    }

    private static void RequireCertification(string? certification)
    {
        if (certification is null || !Certifications.Contains(certification.Trim()))
            throw new UnsafePathException($"'{certification}' is not a site assessment certification.");
    }

    private async Task<IReadOnlyList<AssessorAllotment>> AllotmentsAsync(string? zedId, string? certification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(certification)) return [];
        var rows = await db.QuerySqlAsync<AssessorAllotment>(AllotmentSql, new
        {
            ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
            Certification = new DbString { Value = certification.Trim(), IsAnsi = true, Length = 50 },
        }, ct);
        _wasReset = IsOfEarlierVisit(Request.Headers[VisitHeader].ToString(), zedId, rows.Max(r => r.Resets) ?? 0);
        return _wasReset ? [] : rows;
    }

    /// <summary>Whether the app's <see cref="VisitHeader"/> names this unit with fewer resets than it has had.</summary>
    internal static bool IsOfEarlierVisit(string? header, string zedId, int resets)
    {
        var parts = header?.Split('|') ?? [];
        return parts.Length == 2 && Same(parts[0], zedId) && int.TryParse(parts[1], out var known) && known < resets;
    }

    private async Task<bool> IsAllottedAsync(string? assessorId, string? zedId, string? certification, Role role, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(assessorId)) return false;
        var rows = await AllotmentsAsync(zedId, certification, ct);
        var lead = rows.Any(a => Same(a.SiteAssessorId, assessorId));
        var co = rows.Any(a => Same(a.CoAssessorId, assessorId));
        return role switch { Role.Lead => lead, Role.Co => co, _ => lead || co };
    }

    /// <summary>
    /// For the form-correction calls (lead or co-assessor): the assessor named in the request must be allotted; a request that
    /// names none is refused like an unallotted one.
    /// </summary>
    private async Task<IActionResult?> CheckNamedAssessorAsync(string action, string? assessorId, string? zedId, string? certification, CancellationToken ct) =>
        await IsAllottedAsync(assessorId, zedId, certification, Role.LeadOrCo, ct) ? null : NotAllotted(action, assessorId, zedId);

    /// <summary>A step of the lead assessor (the opening meeting, the basic information and its photos) sent by a co-assessor.</summary>
    public const string LeadStepOnly = "This step is done by the Lead Assessor only.";

    /// <summary>
    /// For the lead's steps: the assessor named in the request must be the unit's lead (2026-12-25; a co-assessor was let through);
    /// a request that names none is refused like an unallotted one.
    /// </summary>
    private async Task<IActionResult?> RefuseNotLeadAsync(string action, string? assessorId, string? zedId, string? certification, CancellationToken ct)
    {
        if (await IsAllottedAsync(assessorId, zedId, certification, Role.Lead, ct)) return null;
        if (!await IsAllottedAsync(assessorId, zedId, certification, Role.Co, ct)) return NotAllotted(action, assessorId, zedId);
        log.LogWarning("Refused SA/{Action}: {AssessorId} is the co-assessor of {ZedId}; the lead's step", action, assessorId, zedId);
        return Fail(LeadStepOnly);
    }

    private IActionResult NotAllotted(string action, string? assessorId, string? zedId)
    {
        if (_wasReset)
        {
            log.LogWarning("Refused SA/{Action}: {AssessorId} sent work of {ZedId} from before its reset", action, assessorId, zedId);
            return Fail(WasReset);
        }
        log.LogWarning("Refused SA/{Action}: {AssessorId} is not allotted to {ZedId}", action, assessorId, zedId);
        return Fail(NotAllocated + zedId);
    }

    private IActionResult EmptyList(string action)
    {
        // The old code passed an empty SqlDataRecord list here, which SqlClient rejects.
        log.LogInformation("SA/{Action} sent an empty list; refused as the old service did", action);
        return Fail(ErrorText);
    }

    public const string NotYourParameter = "This parameter is allotted to the other assessor.";

    /// <summary>The assessor a parameter of the unit's level is allotted to (its newest row, the current round).</summary>
    public const string ParameterOwnerSql =
        "SELECT TOP (1) AssessorId FROM dbo.MsmeSections WHERE ZedId = @ZedId AND SectionType = @Level AND SectionCode = @Code " +
        "ORDER BY ISNULL(NcCount, 0) DESC, Id DESC;";

    /// <summary>
    /// 2026-12-13 (code review): a co-assessor (not also the lead) saves only the parameters allotted to it, and not after its own
    /// final submit (as SubmitEvidences; the consultancy SubmitParameter's RefuseOthersParameterAsync). The lead saves any parameter.
    /// </summary>
    private async Task<IActionResult?> RefuseCoParameterAsync(SubmitParameterRequest request, string? parameterCode, bool finalSubmitted, CancellationToken ct)
    {
        if (await IsAllottedAsync(request.saId, request.zedId, request.certificationType, Role.Lead, ct)) return null;
        if (finalSubmitted) return Fail("MSME SA Final Submit done for the ZEDID: " + request.zedId);
        var code = parameterCode?.Trim() ?? "";
        var owner = code.Length == 0 ? null : (await db.QuerySqlAsync<string?>(ParameterOwnerSql, new
        {
            ZedId = new DbString { Value = request.zedId?.Trim(), IsAnsi = true, Length = 50 },
            Level = new DbString { Value = request.certificationType?.Trim(), IsAnsi = true, Length = 50 },
            Code = new DbString { Value = code, IsAnsi = true, Length = 50 },
        }, ct)).FirstOrDefault();
        if (owner is not null && string.Equals(owner.Trim(), request.saId?.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        log.LogWarning("Refused SA/SubmitParameter: co-assessor {SaId} sent parameter {Code} of {ZedId} {Level}, allotted to {Owner}",
            request.saId, code, request.zedId, request.certificationType, owner);
        return Fail(NotYourParameter);
    }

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

    private async Task<ServiceResponse> SavePhotosAsync(string action, string? saId, string? zedId, string? certification, string photoType,
        DataTable photos, CancellationToken ct)
    {
        if (photos.Rows.Count == 0)
        {
            log.LogInformation("SA/{Action} sent no photos; refused as the old service did", action);
            return ServiceResponse.Fail(ErrorText);
        }
        var args = new DynamicParameters();
        args.Add("ZedId", zedId);
        args.Add("AssessorId", saId);
        args.Add("CertificationType", certification);
        args.Add("PhotoType", photoType);
        args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        return await ExecAsync("SP_APP_SA_SAVE_PHOTOS", args, ct);
    }

    private async Task<DataTable> SaveMeetingPhotosAsync(SubmitAssessmentRequest request, CancellationToken ct)
    {
        var photos = PhotoTable();
        foreach (var p in request.assessmentPhotos ?? [])
        {
            if (string.IsNullOrEmpty(p.photo)) continue;
            var folder = storage.Folder("SaPhotos", request.zedId, request.certificationType);
            await storage.SaveBase64Async(p.photo, folder, MobileStorage.FileName(MeetingPhotoName(p), ".jpg"), ct);
            AddPhoto(photos, p.photoId, p.name, p.timeStamp, p.latitude, p.longitude);
        }
        return photos;
    }

    /// <summary>
    /// Main: {name}_{photoId}.jpg (its SP_SA_APP_INSERT_OPEN_MEETING records PhotoFileName = Name_PhotoId).
    /// Surveillance: {name}.jpg, as the old SurveillanceServices saved them and its procedure has no PhotoFileName,
    /// so the review pages find the photo by its name.
    /// </summary>
    private string MeetingPhotoName(PhotoInformation p) =>
        portal.System == PortalSystem.Surveillance ? p.name ?? "" : p.name + "_" + p.photoId;

    /// <summary>
    /// 1 when the assessor's meeting row of a type (Open Meeting, Close Meeting, Final Submit) is already recorded for the unit's
    /// current round: SP_ADD_CERTIFICATION_ID sets MeetCertId on a round's rows when it ends (main and surveillance).
    /// </summary>
    public const string MeetingRecordedSql =
        "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Meetings WHERE ZedId = @ZedId AND CertificationType = @Certification " +
        "AND AssessorId = @AssessorId AND MeetingType = @MeetingType AND MeetCertId IS NULL) THEN 1 ELSE 0 END;";

    private async Task<bool> MeetingRecordedAsync(string action, SubmitAssessmentRequest request, string meetingType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.zedId) || string.IsNullOrWhiteSpace(request.saId) || string.IsNullOrWhiteSpace(request.certificationType))
            return false;
        static DbString Ansi(string v) => new() { Value = v, IsAnsi = true, Length = 50 };
        var recorded = (await db.QuerySqlAsync<int>(MeetingRecordedSql, new
        {
            ZedId = Ansi(request.zedId.Trim()), Certification = Ansi(request.certificationType.Trim()), AssessorId = Ansi(request.saId.Trim()),
            MeetingType = Ansi(meetingType),
        }, ct)).FirstOrDefault() == 1;
        if (recorded)
            log.LogInformation("SA/{Action}: {ZedId} {SaId} sent the {MeetingType} again; already recorded, answered as saved",
                action, request.zedId, request.saId, meetingType);
        return recorded;
    }

    private Task<ServiceResponse> SaveMeetingAsync(SubmitAssessmentRequest request, DataTable? participants, DataTable? photos,
        string photoType, string? comments, CancellationToken ct)
    {
        var args = new DynamicParameters();
        args.Add("ZedId", request.zedId);
        args.Add("AssessorId", request.saId);
        args.Add("CertificationType", request.certificationType);
        args.Add("PhotoType", photoType);
        args.Add("Latitude", request.latitude);
        args.Add("Longitude", request.longitude);
        args.Add("Comments", comments);
        if (participants is { Rows.Count: > 0 }) args.Add("ParticipantsList", participants.AsTableValuedParameter("DynamicParticipants"));
        if (photos is { Rows.Count: > 0 }) args.Add("PhotoList", photos.AsTableValuedParameter("DynamicPhotoList2"));
        // 2026-12-25: all of the meeting or nothing. The meeting's row is the procedure's first write; when a later one failed, the
        // app's retry was answered as saved (MeetingRecordedAsync) without the participants, the photos or the new status.
        // 2026-12-30: with it, the mark of an outside picture the app could not confirm as real (OutsidePictures).
        return ExecAsync("SP_SA_APP_INSERT_OPEN_MEETING", args, ct, whole: true, also: async tx =>
        {
            foreach (var p in request.assessmentPhotos ?? [])
                if (p.notConfirmedReal == true && photoType == "Open Meeting" && OutsidePictures.IsOutside(p.name) && !string.IsNullOrWhiteSpace(p.photoId))
                    await tx.ExecuteSqlAsync(OutsidePictures.MarkSql, new { ZedId = request.zedId, PhotoId = p.photoId }, ct);
        });
    }

    private static DataTable Participants(List<Participant>? participants)
    {
        var table = Table("Name", "Designation");
        foreach (var p in participants ?? []) AddRow(table, p.name, p.designation ?? "");
        return table;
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

    private static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
