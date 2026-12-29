using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Staff.Schemes;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// Data for the MSME dashboard. Port of MsmeController.GetDetails as used by Views/Msme/Dashboard.cshtml
/// (SP_MSME_GET_DETAILS without a certification type).
/// </summary>
[Route("api/msme/dashboard")]
public sealed class MsmeDashboardController(ISqlExecutor db, IPortalSettings settings, ILogger<MsmeDashboardController> log) : MsmeApiController
{
    // Only the columns the dashboard shows. The legacy action sent whole rows (SELECT * on Msme etc.).
    private static readonly string[] MsmeFields =
    [
        "ZedId", "EnterpriseName", "EnterpriseType", "EnterpriseTypee", "OldEnterpriseType", "RegistrationType", "StateId",
        "PUnitName", "PAddress", "PDistrictName", "PStateName", "PPin",
        "Activity", "TwoDigitActivity", "FourDigitActivity", "FiveDigitActivity", "PledgeOn",
        "IsBronzePaymentDone", "IsSilverPaymentDone", "IsGoldPaymentDone",
        "BronzeDashboardSurStatus", "SilverDashboardSurStatus", "GoldDashboardSurStatus",
        "IsSurBronzePaymentDone", "IsSurSilverPaymentDone", "IsSurGoldPaymentDone",
        "IsCouponUsed", "DateOfAvail", "JoiningRewardAmount", "LatestCertification",
    ];

    private static readonly string[] BasicInfoFields =
    [
        "UdyogAadharNo", "ReCertification", "ReCertificationLevel", "IsEligibleForFinancial", "IsEligibleForBenefits",
    ];

    private static readonly string[] StatusFields =
    [
        "BronzeStatus", "SilverStatus", "GoldStatus", "FinancialAssistanceStatus", "ConsultancyStatus", "TechnologyUpgradationStatus",
        "LevelOfCertificationForFa", "DateOfFaAvail", "FaAmount", "FaReferenceNo", "FaCertificationCategory",
        "LevelOfCertificationForTu", "DateOfTuAvail", "TuAmount", "TuReferenceNo", "TuCertificationCategory", "PledgePath",
    ];

    public sealed record DashboardResponse(
        Dictionary<string, object?> Msme,
        Dictionary<string, object?> BasicInfo,
        Dictionary<string, object?> CertStatus)
    {
        /// <summary>2026-11-08: every V4 level (ZED-X and the levels the Admin added), the same values as the keys above.</summary>
        public IReadOnlyList<LevelState> Levels { get; init; } = [];

        /// <summary>
        /// 2026-11-18 (the user's applicant designs): when the unit was certified at each level it is certified at (level code →
        /// yyyy-MM-dd), for "Certified 14 Nov 2026", the validity end and the next surveillance on the dashboard.
        /// </summary>
        public IReadOnlyDictionary<string, string> CertifiedOn { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// 2026-12-18 (Admin review V10): the last day of each certified level's certificate (level code → yyyy-MM-dd): its
        /// <see cref="CertifiedOn"/> plus the level's validity (Administration → Certification Levels), every level, a disabled one
        /// too (api/public/levels gives the enabled levels only, so a disabled level's "Valid till" and "Renew by" disappeared).
        /// </summary>
        public IReadOnlyDictionary<string, string> ValidTill { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// 2026-12-29 (the user's rule 31: "it will show upgraded ... You have to show the expired one ... Suspension also"): the
        /// status shown for each certified level's certificate (level code → ACTIVE, UPGRADED, EXPIRED, SUSPENDED, WITHDRAWN;
        /// <see cref="Documents.CertificateValidity.Status"/>), as My Documents and the QR page show it.
        /// </summary>
        public IReadOnlyDictionary<string, string> CertificateStatus { get; init; } = new Dictionary<string, string>();

        /// <summary>
        /// 2026-11-30 (zedv3: a Bronze certified after its onsite visit, status 16, showed "under assessment" and kept Handholding
        /// locked): per level code, true when the unit's case is on the desktop path (certified at 6), false when it has a visit
        /// (certified at 16). By the case's own record and flow (<see cref="DesktopPathSql"/>), else by the level's flow.
        /// </summary>
        public IReadOnlyDictionary<string, bool> DesktopPath { get; init; } = new Dictionary<string, bool>();

        /// <summary>
        /// 2026-12-03: the unit's category, "Manufacturing" or "Services" (its sector's type; null = not known), so the dashboard
        /// leaves out the levels the Admin opened to the other category only (api/public/levels OpenTo).
        /// </summary>
        public string? UnitCategory { get; init; }

        /// <summary>
        /// 2026-12-03: false while the Admin has switched the ZED Certification joining reward off (Master → Payments; 2026-12-29:
        /// or today is outside its dates), or the unit's 1 year from registration is over and it has not used the reward: the
        /// "My Incentives" card is then hidden (the payment step gets no reward row from the server).
        /// </summary>
        public bool JoiningRewardOn { get; init; } = true;

        /// <summary>
        /// 2026-12-17 (certification e2e: the level stepper had no NC marker): per level code, the NC round open to the unit (its
        /// latest record at 4 or 14), for "NC 1 open" on the stepper's current step. Levels without an open round are left out.
        /// </summary>
        public IReadOnlyDictionary<string, int> OpenNc { get; init; } = new Dictionary<string, int>();

        /// <summary>
        /// 2026-12-17 (certification e2e: the unit saw nothing while partially rejected): per level code, the agency's last day
        /// (yyyy-MM-dd) to review the unit's partially rejected application (latest record at 7 or 17), for the next step.
        /// </summary>
        public IReadOnlyDictionary<string, string?> PartialRejection { get; init; } = new Dictionary<string, string?>();

        /// <summary>
        /// 2026-12-17 (certification e2e: after the final rejection the dashboard only offered Apply): per level code, the unit's
        /// newest rejected application (status 99, the record kept as ZEDMSME…_D_n) and its day, for "rejected on … · View report".
        /// </summary>
        public IReadOnlyDictionary<string, RejectedLevel> LastRejected { get; init; } = new Dictionary<string, RejectedLevel>();

        /// <summary>
        /// 2026-12-17 (the user: no lower certification once a higher one is awarded): the unit's highest valid certificate
        /// (<see cref="Payments.Certifications.HighestCertificateAsync"/>); the levels below it are closed ("Not available: your
        /// unit is certified at Gold"). Null when it holds none.
        /// </summary>
        public string? CertifiedAt { get; init; }

        /// <summary>
        /// 2026-12-18 (the user: "if he already certified at higher level, he can never apply for lower level. However, if
        /// rejected, he can"): the highest level the unit was ever certified at, expired or withdrawn too
        /// (<see cref="Payments.Certifications.HighestHeldAsync"/>; not a rejected case). The levels below it stay closed.
        /// </summary>
        public string? HeldAt { get; init; }

        /// <summary>
        /// 2026-12-29 (the user: "If it is suspended or withdrawn, he cannot take any benefits of the scheme"): the unit's current
        /// certificate, the one that decides whether a benefit can be started (<see cref="Documents.CurrentCertificate"/>): its
        /// level and status (ACTIVE, SUSPENDED, WITHDRAWN, EXPIRED). Null when the unit was never certified or it cannot be read
        /// (the benefit's own page and submission still refuse).
        /// </summary>
        public Documents.CurrentCertificate.Row? Certificate { get; init; }
    }

    /// <param name="Record">The rejected record's ZED ID (the report page's ?record=).</param>
    /// <param name="On">The day it was rejected (yyyy-MM-dd), null when not recorded.</param>
    public sealed record RejectedLevel(string Record, string? On);

    /// <param name="Status">As {Code}Status: the certification row's status, else the payment flag (0 / 1).</param>
    /// <param name="SurveillanceStatus">As {Code}DashboardSurStatus: 1 once a surveillance round is open.</param>
    /// <param name="SurveillancePaid">As IsSur{Code}PaymentDone.</param>
    public sealed record LevelState(string Code, string Name, string AssessmentMode, bool IsEnabled, int PaymentDone, int Status,
        int SurveillanceStatus, int SurveillancePaid);

    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get(CancellationToken ct)
    {
        var sets = await db.QueryProcMultipleAsync("SP_MSME_GET_DETAILS", new { ZedId, CertificationType = (string?)null }, ct);
        if (sets[0].FirstOrDefault() is not { } msme)
            return NotFound();

        var response = new DashboardResponse(
            Pick(msme, MsmeFields),
            Pick(sets[1].FirstOrDefault(), BasicInfoFields),
            Pick(sets[2].FirstOrDefault(), StatusFields));
        // 2026-12-18 (Admin review N14): SP_MSME_GET_DETAILS answers a fixed JoiningRewardAmount of 10000; the pop-up shows
        // the reward the unit really got (the Coupon of the payment it used the reward on).
        if (await LevelTextValues.UsedRewardAsync(db, log, ZedId, ct) is { } reward)
            response.Msme["JoiningRewardAmount"] = reward;
        else if (response.Msme.ContainsKey("JoiningRewardAmount"))
            response.Msme["JoiningRewardAmount"] = null;
        // ZED-X (migrations 0028 / 0029) and, since 2026-11-08, every V4 level: SP_MSME_GET_DETAILS knows the three levels
        // only. Its status as the procedure gives the others: the certification row's status once there is one, else the
        // payment flag (0 / 1); keys named as the three's (Is{Code}PaymentDone, {Code}Status, ...), and the list Levels.
        var levels = new List<LevelState>();
        foreach (var level in LevelRegistry.All.Where(l => !LevelRegistry.IsLegacy(l.Code)))
        {
            var s = await V4LevelStatus.ReadAsync(db, ZedId, level.Code, log, ct);
            response.Msme[$"Is{level.Code}PaymentDone"] = s.PaymentDone;
            response.CertStatus[$"{level.Code}Status"] = s.Value;
            // Its surveillance (migration 0032): the SURVEILLANCE box once SP_V4_LEVEL_SURVEILLANCE_SCHEDULE opens a round.
            var sur = await LevelSurveillance.StatusAsync(db, ZedId, level.Code, log, ct);
            response.Msme[$"{level.Code}DashboardSurStatus"] = LevelSurveillance.DashboardStatus(sur);
            response.Msme[$"IsSur{level.Code}PaymentDone"] = sur is { Paid: true } ? 1 : 0;
            levels.Add(new LevelState(level.Code, level.Name, level.AssessmentMode, level.IsEnabled, s.PaymentDone, s.Value,
                LevelSurveillance.DashboardStatus(sur), sur is { Paid: true } ? 1 : 0));
        }
        var (certifiedOn, phases) = await CertifiedOnAsync(ct);
        var validTill = await ValidTillAsync(certifiedOn, ct);
        return response with
        {
            Levels = levels, CertifiedOn = certifiedOn, ValidTill = validTill, CertificateStatus = CertificateStatuses(phases, validTill), DesktopPath = await DesktopPathAsync(ct),
            UnitCategory = await Staff.Users.UserSectorActivity.UnitCategoryAsync(db, ZedId, log, ct),
            JoiningRewardOn = (await RewardAsync(ct)).CardShown,
            OpenNc = await OpenNcAsync(ct),
            CertifiedAt = await CertifiedAtAsync(ct),
            HeldAt = await HeldAtAsync(ct),
            Certificate = await CertificateAsync(ct),
            PartialRejection = await PartialRejectionAsync(ct),
            LastRejected = await LastRejectedAsync(ct),
        };
    }

    public sealed record PartialRow(string? Level, DateTime? On);

    /// <summary>The unit's partially rejected applications (latest record per level at 7 or 17) and the day they went there.</summary>
    internal const string PartialSql = """
        SELECT c.Certification AS Level, c.CertificationStatusDate AS [On]
        FROM (SELECT C.Certification, C.CertificationStatus, C.CertificationStatusDate, ROW_NUMBER() OVER (PARTITION BY C.Certification ORDER BY C.Id DESC) AS Rn
              FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId) c
        WHERE c.Rn = 1 AND c.CertificationStatus IN (7, 17);
        """;

    /// <summary>Per level, the last day of the agency's review (the level's days, Admin; none on an error).</summary>
    private async Task<IReadOnlyDictionary<string, string?>> PartialRejectionAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var rows = await db.QuerySqlAsync<PartialRow>(PartialSql, new { ZedId }, ct);
            if (rows.Count == 0) return result;
            var stored = await Staff.Monitoring.PartialRejection.StoredDaysAsync(db, log, ct);
            foreach (var r in rows)
            {
                if (r.Level?.Trim() is not { Length: > 0 } level) continue;
                var days = Staff.Monitoring.PartialRejection.DaysOf(stored.GetValueOrDefault(LevelRegistry.Canonical(level) ?? level));
                result[level] = Staff.Monitoring.PartialRejection.Of(r.On, days)?.ReviewBy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Partial rejections of {ZedId} not readable", ZedId);
        }
        return result;
    }

    /// <summary>Per level, the newest rejected application (My Documents' list), unless the unit applied for the level again.</summary>
    private async Task<IReadOnlyDictionary<string, RejectedLevel>> LastRejectedAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, RejectedLevel>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in await MsmeDocumentDates.RejectedAsync(db, ZedId, log, ct))
        {
            if (r["Level"] is not string level || r["RecordId"] is not string record || result.ContainsKey(level)) continue;
            result[level] = new RejectedLevel(record, r["RejectedOn"] as string);
        }
        return result;
    }

    /// <summary>The highest valid certificate; null on an error (the payment step still refuses a lower level).</summary>
    private async Task<string?> CertifiedAtAsync(CancellationToken ct)
    {
        try
        {
            return await Payments.Certifications.HighestCertificateAsync(db, ZedId, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Certificates of {ZedId} not readable", ZedId);
            return null;
        }
    }

    private async Task<Documents.CurrentCertificate.Row?> CertificateAsync(CancellationToken ct)
    {
        try
        {
            return await Documents.CurrentCertificate.ReadAsync(db, ZedId, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Current certificate of {ZedId} not readable", ZedId);
            return null;
        }
    }

    /// <summary>The highest level ever certified; null on an error (the payment step still refuses a lower level).</summary>
    private async Task<string?> HeldAtAsync(CancellationToken ct)
    {
        try
        {
            return await Payments.Certifications.HighestHeldAsync(db, ZedId, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Certificates of {ZedId} not readable", ZedId);
            return null;
        }
    }

    public sealed record OpenNcRow(string? Level, int Round);

    /// <summary>The NC round open to the unit per level: its latest record in NC (desktop 4, site 14) with a round raised.</summary>
    internal const string OpenNcSql = """
        SELECT c.Certification AS Level, CAST(c.NcCount AS int) AS Round
        FROM (SELECT C.Certification, C.CertificationStatus, C.NcCount, ROW_NUMBER() OVER (PARTITION BY C.Certification ORDER BY C.Id DESC) AS Rn
              FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId) c
        WHERE c.Rn = 1 AND c.CertificationStatus IN (4, 14) AND ISNULL(c.NcCount, 0) > 0;
        """;

    /// <summary>The open NC rounds (none on an error: the stepper then shows no marker).</summary>
    private async Task<IReadOnlyDictionary<string, int>> OpenNcAsync(CancellationToken ct)
    {
        var open = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.QuerySqlAsync<OpenNcRow>(OpenNcSql, new { ZedId }, ct))
                if (r.Level?.Trim() is { Length: > 0 } level) open[level] = r.Round;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Open NC rounds of {ZedId} not readable", ZedId);
        }
        return open;
    }

    public sealed record CertifiedRow(string? Level, int? Status, DateTime? At, string? DaCertificateNo = null, string? CertificationPhase = null);

    /// <summary>
    /// The certification rows at a certified status and the date of that status; a later row of the same level wins. Which
    /// of them are certified: <see cref="Documents.DocumentLevels.IsCertifiedRecord"/> (16, or 6 with its desktop certificate),
    /// whatever the level (2026-11-30: Bronze with a visit is certified at 16, a Desktop-only Silver at 6). 2026-12-17 (renewal):
    /// also the copy kept while the level is renewed ("{ZedId}_R_{Id}", an older Id: a newer certified row still wins).
    /// </summary>
    internal const string CertifiedOnSql =
        "SELECT Certification AS Level, CertificationStatus AS Status, CertificationStatusDate AS At, DaCertificateNo, CertificationPhase " +
        "FROM dbo.MsmeCertifications WHERE (ZedId = @ZedId OR ZedId LIKE @ZedId + '[_]R[_]%') AND CertificationStatus IN (6, 16) " +
        "AND CertificationStatusDate IS NOT NULL ORDER BY Id;";

    public sealed record DesktopPathRow(string? Level, bool DesktopPath);

    /// <summary>
    /// The latest record of each level and whether it is on the desktop path: certified at the desktop (its certificate number,
    /// or 6 with a certification phase), or a Desktop-only case (dbo.FN_V4_FLOW_DESKTOP of its own flow, migration 0117) before
    /// its desktop final submit or rejected there. The ZED MSME app's rule (Main.MobileApi BronzeVisitAppStatus), for every level.
    /// </summary>
    internal const string DesktopPathSql = """
        SELECT c.Certification AS Level,
               CAST(CASE WHEN c.DaCertificateNo IS NOT NULL OR (c.CertificationStatus = 6 AND ISNULL(c.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))
                          OR (dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, c.Certification) = 1 AND (ISNULL(c.CertificationStatus, 0) < 6 OR c.CertificationStatus IN (7, 99)))
                         THEN 1 ELSE 0 END AS bit) AS DesktopPath
        FROM (SELECT C.*, ROW_NUMBER() OVER (PARTITION BY C.Certification ORDER BY C.Id DESC) AS Rn
              FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId) c
        WHERE c.Rn = 1;
        """;

    /// <summary>Every level's path: its latest record's (<see cref="DesktopPathSql"/>), else its flow (<see cref="LevelRegistry.IsDesktop"/>).</summary>
    private async Task<IReadOnlyDictionary<string, bool>> DesktopPathAsync(CancellationToken ct)
    {
        var paths = LevelRegistry.All.ToDictionary(l => l.Code, l => LevelRegistry.IsDesktop(l.Code), StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.QuerySqlAsync<DesktopPathRow>(DesktopPathSql, new { ZedId }, ct))
                if (LevelRegistry.All.FirstOrDefault(l => string.Equals(l.Code, r.Level?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } level)
                    paths[level.Code] = r.DesktopPath;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Assessment paths of {ZedId} not readable (is migration 0117 applied?): the levels' flows apply", ZedId);
        }
        return paths;
    }

    /// <summary>2026-12-18 (Admin review V10): each certified level's last valid day, by every level's validity (enabled or not).</summary>
    private async Task<IReadOnlyDictionary<string, string>> ValidTillAsync(IReadOnlyDictionary<string, string> certifiedOn, CancellationToken ct)
    {
        var till = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (certifiedOn.Count == 0) return till;
        IReadOnlyList<CertLevels.CertificationLevel> all;
        try
        {
            all = await CertLevels.CertificationLevels.AllAsync(db, log, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Validity of the levels not readable: the dashboard of {ZedId} shows no valid-till dates", ZedId);
            return till;
        }
        foreach (var (level, on) in certifiedOn)
            if (all.FirstOrDefault(l => string.Equals(l.Code, level, StringComparison.OrdinalIgnoreCase)) is { ValidityMonths: > 0 } l
                && DateTime.TryParseExact(on, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                till[level] = Documents.CertificateValidity.ValidTill(day, l.ValidityMonths).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return till;
    }

    /// <summary>The status shown per certified level; a level whose last day is not known has none.</summary>
    private static IReadOnlyDictionary<string, string> CertificateStatuses(IReadOnlyDictionary<string, string?> phases, IReadOnlyDictionary<string, string> validTill) =>
        validTill.ToDictionary(v => v.Key, v => Documents.CertificateValidity.Status(phases.GetValueOrDefault(v.Key),
            DateTime.ParseExact(v.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTime.Today), StringComparer.OrdinalIgnoreCase);

    /// <summary>2026-11-18: the date each level was certified and that record's phase (none on an error: the dashboard then shows no dates).</summary>
    private async Task<(IReadOnlyDictionary<string, string> On, IReadOnlyDictionary<string, string?> Phases)> CertifiedOnAsync(CancellationToken ct)
    {
        var dates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var phases = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.QuerySqlAsync<CertifiedRow>(CertifiedOnSql, new { ZedId }, ct))
            {
                var level = r.Level?.Trim();
                if (string.IsNullOrEmpty(level) || r.At is not { } at) continue;
                if (!Documents.DocumentLevels.IsCertifiedRecord(r.Status, r.DaCertificateNo, r.CertificationPhase)) continue;
                dates[level] = at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                phases[level] = r.CertificationPhase;
            }
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Certification dates of {ZedId} not readable", ZedId);
        }
        return (dates, phases);
    }

    internal const string ZedXSql =
        "SELECT CAST(ISNULL(m.IsZEDXPaymentDone, 0) AS int) AS PaymentDone, " +
        "(SELECT TOP 1 c.CertificationStatus FROM dbo.MsmeCertifications c WHERE c.ZedId = m.ZedId AND c.Certification = 'ZEDX' ORDER BY c.Id DESC) AS Status " +
        "FROM dbo.Msme m WHERE m.ZedId = @ZedId;";


    /// <summary>A built-in card of "My Incentives" as the Admin set it (Admin → Incentives → Main Dashboard Cards).</summary>
    public sealed record BuiltInCard(string Card, string? Title, string? Highlight, string? Details, bool Active);

    /// <summary>An incentive the Admin put on the dashboard ("Where it appears": Main dashboard), active ones only.</summary>
    /// <remarks>
    /// 2026-11-19 (admin audit: GET api/public/incentive-cards answered 500 every time): Dapper builds a positional record only
    /// through a constructor with exactly the columns of <see cref="IncentiveCardsSql"/>, in their order and types, and checks
    /// it before reading any row. ApplicableForZEDX and ApplicableActivity (migration 0091) were init properties, so the 15
    /// columns had no 15-parameter constructor and every read threw (not a DbException, so not caught). They are parameters now.
    /// </remarks>
    /// <param name="ApplicableForZEDX">2026-11-16 (migration 0091): ZED-X (Export) certified units too.</param>
    /// <param name="ApplicableActivity">2026-11-16 (migration 0091): Manufacturing or Services; null = both.</param>
    public sealed record IncentiveCard(long Id, string? Title, string? Highlight, string? Details, string? Department,
        string? ContactPerson, string? Email, string? MobileNo, string? WebLink, string? VideoLink,
        bool ApplicableForBronze, bool ApplicableForSilver, bool ApplicableForGold, bool ApplicableForZEDX = false, string? ApplicableActivity = null);

    public sealed record IncentiveCardsResponse(IReadOnlyList<BuiltInCard> BuiltIn, IReadOnlyList<IncentiveCard> Incentives);

    internal const string BuiltInCardsSql =
        "SELECT DashboardCard AS Card, Incentive AS Title, CardHighlight AS Highlight, Details, CAST(ISNULL(ActiveStatus, 0) AS bit) AS Active " +
        // MSME KAWACH was removed (2026-11-06): its row (migration 0026) is not listed.
        "FROM dbo.Incentives WHERE DashboardCard IS NOT NULL AND DashboardCard NOT IN ('KAWACH', 'SCHEME') ORDER BY OrderNo, Id;";

    internal const string IncentiveCardsSql =
        "SELECT Id, Incentive AS Title, CardHighlight AS Highlight, Details, MinistryOrDepartment AS Department, ContactPerson, Email, MobileNo, " +
        "WebLink, VideoLink, CAST(ISNULL(ApplicableForBronze, 0) AS bit) AS ApplicableForBronze, " +
        "CAST(ISNULL(ApplicableForSilver, 0) AS bit) AS ApplicableForSilver, CAST(ISNULL(ApplicableForGold, 0) AS bit) AS ApplicableForGold, " +
        "CAST(ISNULL(ApplicableForZEDX, 0) AS bit) AS ApplicableForZEDX, ApplicableActivity " +
        "FROM dbo.Incentives WHERE DisplayOn = 'Dashboard' AND DashboardCard IS NULL AND ActiveStatus = 1 " +
        "ORDER BY CASE IncentiveType WHEN 'Common' THEN 0 WHEN 'Financial' THEN 2 WHEN 'Other' THEN 3 ELSE 1 END, OrderNo, Id;";

    /// <summary>
    /// GET api/msme/dashboard/level-fees (2026-11-08): what this unit would pay for each enabled level, from Master → Payments
    /// as the payment step reads it (SP_MSME_GET_PAYMENT_DETAILS without the joining reward: after subsidy, with GST). A level
    /// without a fee row, or a procedure error, gives no amount; the level box then shows no fee.
    /// </summary>
    [HttpGet("level-fees")]
    public async Task<IReadOnlyDictionary<string, decimal?>> LevelFees(CancellationToken ct) => (await LevelFeeDetails(ct)).Fees;

    /// <summary>The levels' fees, and the levels whose fee is the full fee without subsidy (a rejected unit applying again, a renewal).</summary>
    public sealed record LevelFeeDetailsResponse(IReadOnlyDictionary<string, decimal?> Fees, IReadOnlyList<string> FullFee);

    /// <summary>
    /// GET api/msme/dashboard/level-fee-details (2026-12-17, the user: a rejected unit's Silver card read "₹ 47,200 incl. GST, after
    /// subsidy"): the fees of <see cref="LevelFees"/>, plus the levels charged in full with no subsidy (the fee row's Subsidy is 0
    /// while there is something to pay: the Rejected or Recertification fee, or the full-fee fallback of migration 0195).
    /// </summary>
    [HttpGet("level-fee-details")]
    public async Task<LevelFeeDetailsResponse> LevelFeeDetails(CancellationToken ct)
    {
        var fees = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        var full = new List<string>();
        foreach (var level in (await CertLevels.CertificationLevels.AllAsync(db, log, ct)).Where(l => l.IsEnabled))
        {
            try
            {
                var sets = await db.QueryProcMultipleAsync("SP_MSME_GET_PAYMENT_DETAILS", new { ZedId, Certification = level.Code }, ct);
                var option = sets.Count > 1 && sets[1].FirstOrDefault() is { } row ? new FeeOption(row) : null;
                fees[level.Code] = option?.Due;
                if (option is not null && option.Due > 0 && option.Amount("Subsidy") == 0) full.Add(level.Code);
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Fee of {Level} for {ZedId} not readable", level.Code, ZedId);
                fees[level.Code] = null;
            }
        }
        return new LevelFeeDetailsResponse(fees, full);
    }

    /// <summary>
    /// GET api/msme/dashboard/text-values (2026-12-18): the values of the {{placeholders}} in the dashboard texts (the level
    /// information, the certification steps, the joining reward), from the Admin's settings and this unit (<see cref="LevelTextValues"/>).
    /// </summary>
    [HttpGet("text-values")]
    public Task<LevelTextValues.Values> TextValues(CancellationToken ct) => LevelTextValues.BuildAsync(db, settings, log, ZedId, ct);

    /// <summary>
    /// GET api/msme/dashboard/incentives — the cards of "My Incentives" the Admin manages. Before migration 0026 (or on an
    /// error) the lists are empty and the dashboard shows its built-in cards as they were.
    /// </summary>
    [HttpGet("incentives")]
    public async Task<IncentiveCardsResponse> Incentives(CancellationToken ct)
    {
        var all = WithJoiningRewardSwitch(await Zed.Portal.Features.Incentives.CardAmounts.ApplyAsync(await IncentiveCardsAsync(db, log, ct), db, settings, log, ct),
            (await RewardAsync(ct)).CardShown);
        // 2026-11-16 (the user): an incentive for Manufacturing or Services only is not shown to an MSME of the other activity.
        var activity = await ActivityAsync(db, ZedId, log, ct);
        return all with { Incentives = all.Incentives.Where(c => IncentiveMasterController.AppliesToActivity(c.ApplicableActivity, activity)).ToList() };
    }

    /// <summary>The certification's joining reward for this unit today (the Admin's switch and dates, 1 year from registration).</summary>
    private Task<Zed.Core.Payments.JoiningRewardState> RewardAsync(CancellationToken ct) =>
        Zed.Core.Payments.JoiningRewardSwitch.ForUnitAsync(Zed.Core.Http.PortalSystem.Main, db, settings, log, ZedId, ct);

    public sealed record ActivityRow(string? MajorActivityName);

    internal const string ActivitySql = "SELECT TOP 1 MajorActivityName FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId ORDER BY Id DESC;";

    /// <summary>The unit's Udyam major activity (Manufacturing / Services), or null when not known (it then sees every incentive).</summary>
    public static async Task<string?> ActivityAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<ActivityRow>(ActivitySql, new { ZedId = zedId }, ct)).FirstOrDefault()?.MajorActivityName;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Activity of {ZedId} not readable", zedId);
            return null;
        }
    }

    /// <summary>The cards of "My Incentives" (the dashboard, and since 2026-11-08 the ZED MSME app through api/public/incentive-cards).</summary>
    public static async Task<IncentiveCardsResponse> IncentiveCardsAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            var builtIn = await db.QuerySqlAsync<BuiltInCard>(BuiltInCardsSql, null, ct);
            // Links go into href: http(s) only.
            var cards = (await db.QuerySqlAsync<IncentiveCard>(IncentiveCardsSql, null, ct))
                .Select(c => c with
                {
                    WebLink = IncentiveMasterController.IsHttpUrl(c.WebLink) ? c.WebLink!.Trim() : null,
                    VideoLink = IncentiveMasterController.IsHttpUrl(c.VideoLink) ? c.VideoLink!.Trim() : null,
                })
                .ToList();
            return new IncentiveCardsResponse(builtIn, cards);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The dashboard incentive cards could not be read (is migration 0026 applied?)");
            return new IncentiveCardsResponse([], []);
        }
    }

    public const string JoiningRewardCard = "JOINING_REWARD";

    /// <summary>
    /// 2026-12-03: while the Admin has switched the ZED Certification joining reward off, its "My Incentives" card is hidden
    /// (Active false; added when the Admin's list has no row for it, as the dashboard and the app then show their own card).
    /// </summary>
    public static IncentiveCardsResponse WithJoiningRewardSwitch(IncentiveCardsResponse cards, bool rewardOn)
    {
        if (rewardOn) return cards;
        var builtIn = cards.BuiltIn
            .Select(c => string.Equals(c.Card, JoiningRewardCard, StringComparison.OrdinalIgnoreCase) ? c with { Active = false } : c).ToList();
        if (!builtIn.Any(c => string.Equals(c.Card, JoiningRewardCard, StringComparison.OrdinalIgnoreCase)))
            builtIn.Add(new BuiltInCard(JoiningRewardCard, null, null, null, false));
        return cards with { BuiltIn = builtIn };
    }

    /// <summary>Copies the listed columns (null when the procedure did not return them).</summary>
    private static Dictionary<string, object?> Pick(IDictionary<string, object?>? row, string[] fields) =>
        fields.ToDictionary(f => f, f => row is not null && row.TryGetValue(f, out var v) && v is not DBNull ? v : null);
}

/// <summary>
/// GET api/public/incentive-cards (2026-11-08): the same cards for the ZED MSME app's "My Incentives" (the Admin's titles,
/// highlights, show / hide and dashboard incentives). Public: the Admin publishes them for every MSME, and the app reads them
/// before and without a session, keeping the last answer offline.
/// </summary>
/// <summary>
/// GET api/public/text-values (2026-12-18): the values of the {{placeholders}} in the texts of the pages before sign-in
/// (registration, payment disclaimer, the app's dashboard before its unit values arrive): without a unit's own values.
/// </summary>
[ApiController]
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
[Route("api/public/text-values")]
[Zed.Core.Http.PortalSystems(Zed.Core.Http.PortalSystem.Main)]
public sealed class PublicTextValuesController(ISqlExecutor db, IPortalSettings settings, ILogger<PublicTextValuesController> log) : ControllerBase
{
    [HttpGet]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    public Task<LevelTextValues.Values> Get(CancellationToken ct) => LevelTextValues.BuildAsync(db, settings, log, null, ct);
}

[ApiController]
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
[Route("api/public/incentive-cards")]
[Zed.Core.Http.PortalSystems(Zed.Core.Http.PortalSystem.Main)]
public sealed class PublicIncentiveCardsController(ISqlExecutor db, IPortalSettings settings, ILogger<PublicIncentiveCardsController> log) : ControllerBase
{
    /// <summary>The Joining Reward card is hidden while the Admin has switched the reward off (an installed app obeys it).</summary>
    [HttpGet]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    public async Task<MsmeDashboardController.IncentiveCardsResponse> Get(CancellationToken ct) =>
        MsmeDashboardController.WithJoiningRewardSwitch(
            await Zed.Portal.Features.Incentives.CardAmounts.ApplyAsync(await MsmeDashboardController.IncentiveCardsAsync(db, log, ct), db, settings, log, ct),
            await Zed.Core.Payments.JoiningRewardSwitch.IsOnAsync(settings, ct));
}
