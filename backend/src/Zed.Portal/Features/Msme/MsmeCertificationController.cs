using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// Status of one certification of the signed-in MSME. Port of MsmeController.GetDetails as used by
/// Views/Msme/CertificationDetails.cshtml and Views/Msme/ViewStatus.cshtml (SP_MSME_GET_DETAILS with a
/// certification type; the procedure itself sends milestone types to ZED_CONSULTANT and surveillance
/// types to ZED_SURVEILLANCE). The legacy action took the ZED ID from the request (and ViewStatus had no
/// sign-in at all); here it is always the signed-in MSME.
/// </summary>
[Route("api/msme/certifications")]
public sealed class MsmeCertificationController(ISqlExecutor db, ILogger<MsmeCertificationController> log) : MsmeApiController
{
    /// <summary>
    /// Certification types the certification pages are opened with (dashboard, handholding support,
    /// basic information and NC pages), in the spelling the procedures compare against.
    /// SP_MSME_GET_DETAILS also knows "Techupgrade", which only the technology upgradation module uses.
    /// </summary>
    /// 2026-11-08: every level of Administration → Certification Levels (Zed.Core.Data.LevelRegistry) and its surveillance.
    internal static IReadOnlyDictionary<string, string> CertificationTypes =>
        Zed.Core.Data.LevelRegistry.Codes.Concat(Zed.Core.Data.LevelRegistry.Codes.Select(c => c + "Surveillance"))
            .Concat(
            [
                "SilverMilestone1", "SilverMilestone2", "SilverMilestone3",
                "GoldMilestone1", "GoldMilestone2", "GoldMilestone3",
                "ZEDXMilestone1", "ZEDXMilestone2", "ZEDXMilestone3",
            ]).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(t => t, t => t, StringComparer.OrdinalIgnoreCase);

    // Only the columns the two pages show. The legacy action sent every result set with SELECT * rows
    // (payment details, agency e-mail addresses, ...).
    private static readonly string[] MsmeFields =
    [
        "ZedId", "EnterpriseName", "EnterpriseType", "EnterpriseTypee", "RegistrationType", "StateId",
        "PUnitName", "PAddress", "PDistrictName", "PStateName", "PPin",
        "Activity", "TwoDigitActivity", "FourDigitActivity", "FiveDigitActivity", "PledgeOn",
    ];

    private static readonly string[] BasicInfoFields = ["UdyogAadharNo"];

    /// <summary>CertPath: main database; SurveCertPath: ZED_SURVEILLANCE.</summary>
    private static readonly string[] CertStatusFields = ["BronzeStatus", "CertPath", "SurveCertPath"];

    /// <summary>The MsmeHistory pivot (StatusType → description). Milestone columns come from ZED_CONSULTANT.</summary>
    internal static readonly string[] StatusFields =
    [
        "ApplicationReceived", "BasicInfoStatus", "DesktopVerification", "BronzeDesktopVerification",
        "ScheduledOn", "CompletedOn",
        "Nc1Raised", "Nc1Submitted", "Nc2Raised", "Nc2Submitted", "Nc3Raised", "Nc3Submitted",
        "Nc4Raised", "Nc4Submitted", "Nc5Raised", "Nc5Submitted", "NcClosed", "NcFinalClosureDate",
        "GetCertified", "AvailIncentive",
        "AllocationCompleted", "BdsScheduledOn", "HapScheduledOn", "SubmittedByConsultant", "ApplicantAcceptedOn",
    ];

    /// <param name="Validity">2026-11-18 (the user's applicant designs, zed-msme-01): the level's validity and surveillance months
    /// (Administration → Certification Levels), for the header's "Valid till" and "Next surveillance"; null for a milestone.</param>
    /// <param name="Flow">2026-12-14 (the user: a Bronze Desktop + Onsite case showed no onsite step): the case's own assessment flow
    /// (<see cref="CaseFlows"/>, migration 0117), else its level's; null for a milestone or a surveillance.</param>
    public sealed record CertificationResponse(
        string Certification,
        Dictionary<string, object?> Msme,
        Dictionary<string, object?> BasicInfo,
        Dictionary<string, object?> CertStatus,
        Dictionary<string, object?> Status,
        LevelValidity? Validity = null,
        string? Flow = null,
        CertifiedDates? Certified = null,
        CurrentCertificate? Current = null);

    /// <summary>
    /// 2026-12-29 (the user: only the current certificate is available): the unit's current certificate
    /// (<see cref="Zed.Core.Assessment.CurrentCertificates"/>), so a page whose certificate was replaced does not offer it.
    /// </summary>
    public sealed record CurrentCertificate(string Level, bool Surveillance);

    /// <summary>
    /// 2026-12-18 (Admin review V6): the certified record's own dates, as the certificate, My Documents and QR verify give them
    /// (<see cref="MsmeDocumentDates.CertifiedAsync"/>: MsmeCertifications.CertificationStatusDate, valid till that day plus the
    /// level's validity) and its status by the one validity rule; the header used the status history's "GetCertified" line.
    /// </summary>
    public sealed record CertifiedDates(string? CertifiedOn, string? ValidTill, string? Status);

    /// <summary>
    /// How long a certificate of the level is valid and the months after certification its surveillance visits fall due
    /// (the schedule in force: <see cref="CertificationLevel.Schedule"/>); no months when the level has no surveillance.
    /// </summary>
    public sealed record LevelValidity(int ValidityMonths, IReadOnlyList<int> SurveillanceMonths);

    [HttpGet("{certification}")]
    public async Task<ActionResult<CertificationResponse>> Get(string certification, CancellationToken ct)
    {
        if (!CertificationTypes.TryGetValue(certification ?? "", out var type))
            return this.Problem400("Invalid certification.");

        var sets = await db.QueryProcMultipleAsync("SP_MSME_GET_DETAILS", new { ZedId, CertificationType = type }, ct);
        // Surveillance and milestone details exist only once the MSME has joined that programme.
        if (sets[0].FirstOrDefault() is not { } msme)
            return Problem(title: "No details are available for this certification yet.", statusCode: StatusCodes.Status404NotFound);

        var status = Pick(sets[3].FirstOrDefault(), StatusFields);
        await MilestoneProgress.AddAsync(db, status, ZedId, type, log, ct);
        return new CertificationResponse(
            type,
            Pick(msme, MsmeFields),
            Pick(sets[1].FirstOrDefault(), BasicInfoFields),
            Pick(sets[2].FirstOrDefault(), CertStatusFields),
            status,
            await ValidityAsync(type, ct),
            await FlowAsync(type, ct),
            await CertifiedAsync(type, ct),
            await CurrentAsync(type, ct));
    }

    private async Task<CurrentCertificate?> CurrentAsync(string type, CancellationToken ct)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(type, @"Milestone\d$")) return null;
        return await Zed.Core.Assessment.CurrentCertificates.FindAsync(db, ZedId, log, ct) is { } c ? new CurrentCertificate(c.Level, c.Surveillance) : null;
    }

    /// <summary>The level's certified dates (a level only; null when not certified, for a milestone or a surveillance).</summary>
    private async Task<CertifiedDates?> CertifiedAsync(string type, CancellationToken ct)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(type, @"(Milestone\d|Surveillance)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            || string.Equals(type, "Techupgrade", StringComparison.OrdinalIgnoreCase)) return null;
        var row = (await MsmeDocumentDates.CertifiedAsync(db, ZedId, log, ct))
            .FirstOrDefault(r => string.Equals(r["Level"] as string, type, StringComparison.OrdinalIgnoreCase));
        return row is null ? null : new CertifiedDates(row["CertifiedOn"] as string, row["ValidTill"] as string, row["Status"] as string);
    }

    /// <summary>The case's flow of a level (its stored one, else the level's); null for a milestone, a surveillance or when unreadable.</summary>
    private async Task<string?> FlowAsync(string type, CancellationToken ct)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(type, @"(Milestone\d|Surveillance)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            || string.Equals(type, "Techupgrade", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            return await CaseFlows.FlowAsync(db, ZedId, type, log, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Flow of {ZedId} {Level} not readable: the page uses the level's flow", ZedId, type);
            return null;
        }
    }

    /// <summary>The level's validity and surveillance months (a level or its surveillance; null for a milestone or an unknown level).</summary>
    private async Task<LevelValidity?> ValidityAsync(string type, CancellationToken ct)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(type, @"Milestone\d$")) return null;
        var code = type.EndsWith("Surveillance", StringComparison.OrdinalIgnoreCase) ? type[..^"Surveillance".Length] : type;
        if (await CertificationLevels.FindAsync(db, code, log, ct) is not { } level) return null;
        return new LevelValidity(level.ValidityMonths, SurveillanceMonths(level));
    }

    internal static IReadOnlyList<int> SurveillanceMonths(CertificationLevel level)
    {
        if (!level.SurveillanceEnabled) return [];
        var s = level.Schedule;
        var count = s.Count > 1 && s.IntervalMonths > 0 ? s.Count : 1;
        return Enumerable.Range(0, count).Select(i => s.FirstDueMonths + i * s.IntervalMonths).ToList();
    }

    /// <summary>Copies the listed columns (null when the procedure did not return them).</summary>
    internal static Dictionary<string, object?> Pick(IDictionary<string, object?>? row, string[] fields) =>
        fields.ToDictionary(f => f, f => row is not null && row.TryGetValue(f, out var v) && v is not DBNull ? v : null);
}
