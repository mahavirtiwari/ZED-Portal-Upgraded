using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

/// <summary>
/// Public certificate verification: the QR code on the pledge, Bronze, Silver, Gold and ZED-X certificates opens
/// <c>https://loginzed.msme.gov.in/Verify/{PC|BC|SC|GC}/{code}</c>. Port of VerifyController (Pc/Bc/Sc/Gc,
/// SP_VERIFY_QR_CODE); the Angular page <c>/verify/{type}/{code}</c> (also matched as <c>/Verify/BC/...</c>)
/// shows these fields. The procedure also returns the MSME's mobile number and e-mail address; they are not
/// sent (the old page did not show them either). Unknown codes answer 404 (the old page failed with an error).
/// <para>
/// 2026-12-18 (the user: "show the correct information ... if suspension is there, reason should be clear why it is suspended;
/// withdrawal also"): besides the procedure's row, the record's own facts as My Documents and the certificate give them: the
/// certification day and valid up to (+ the level's validity, Administration -> Certification Levels), the status (ACTIVE,
/// SUSPENDED, WITHDRAWN, EXPIRED once the last day is past, UPGRADED to a higher level), the reason and the day of a suspension
/// or withdrawal (CertificationPhaseChangeHistory.Reason, migration 0208; before it, the day of the mail sent), the level's
/// surveillance rounds (its schedule: due day, or the day it was completed), and the renewal of a certificate kept while its
/// level is renewed (ZedId_R_n). A QR code printed with another level's letters (old ZED-X certificates: /Verify/GC/) finds
/// its certificate by the code alone when only one level has it.
/// </para>
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/verify")]
[EnableRateLimiting(RateLimitPolicies.Sensitive)]
public sealed partial class VerifyController(ISqlExecutor db, ILogger<VerifyController> log) : ControllerBase
{
    private static readonly IReadOnlyDictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["pc"] = "Pledge", ["bc"] = "Bronze", ["sc"] = "Silver", ["gc"] = "Gold",
        // V4: ZED-X certificates (its QR is drawn by the portal, AssessmentDocuments).
        ["xc"] = "ZEDX",
    };

    /// <summary>
    /// The code of a level in the verification address (Gold: GC, ZEDX: XC). 2026-11-08: another V4 level is named by its own
    /// code (/Verify/PLATINUM/...), which <see cref="Get"/> resolves through the level registry; an unknown level stays GC.
    /// </summary>
    public static string CodeOf(string level) =>
        Types.FirstOrDefault(t => string.Equals(t.Value, level, StringComparison.OrdinalIgnoreCase)).Key?.ToUpperInvariant()
        ?? (LevelRegistry.IsV4(level) ? LevelRegistry.Canonical(level)!.ToUpperInvariant() : "GC");

    /// <summary>The certification of a verification address type: PC, BC, SC, GC, XC, or a V4 level's code.</summary>
    internal static string? TypeOf(string? type) =>
        Types.TryGetValue(type ?? "", out var known) ? known : LevelRegistry.IsV4(type) ? LevelRegistry.Canonical(type) : null;

    private static readonly string[] PledgeFields = ["EnterpriseName", "Address", "UdyogAadharNo", "DateOfPledge", "CertificateNo"];

    private static readonly string[] CertificationFields =
    [
        "EnterpriseName", "CertificateNo", "DateOfCertification", "DateOfExpiry", "Address", "UdyogAadharNo",
        "CertificationPhase", "FirstSurveDueDate", "SecondSurveDueDate", "SurveillanceCompletionDate", "OldSurveillanceDate",
    ];

    [GeneratedRegex("^[A-Za-z0-9]{1,50}$")]
    private static partial Regex CodePattern();

    /// <param name="CertifiedOn">The certification day (yyyy-MM-dd).</param>
    /// <param name="ValidUpto">The certificate's last day: certified on + the level's validity, as My Documents gives it.</param>
    /// <param name="Status">Null for the pledge.</param>
    /// <param name="Surveillance">The level's surveillance rounds, in order (none when its surveillance is off).</param>
    /// <param name="Renewal">The renewal of a certificate kept while its level is renewed; null otherwise.</param>
    public sealed record VerifyResponse(string Certification, Dictionary<string, string?> Details,
        string? CertifiedOn = null, string? ValidUpto = null, VerifyStatus? Status = null,
        IReadOnlyList<VerifySurveillance>? Surveillance = null, VerifyRenewal? Renewal = null);

    /// <param name="Code">ACTIVE, SUSPENDED, WITHDRAWN, EXPIRED, UPGRADED, or the record's own phase in capitals.</param>
    /// <param name="Since">The day it took effect (yyyy-MM-dd), when known.</param>
    /// <param name="Reason">The reason recorded with a suspension or withdrawal (migration 0208).</param>
    /// <param name="Round">The surveillance round of a suspension or withdrawal known only from its mail (no reason recorded).</param>
    /// <param name="UpgradedTo">The higher level that ended an upgraded certificate.</param>
    public sealed record VerifyStatus(string Code, string? Since = null, string? Reason = null, int? Round = null, string? UpgradedTo = null);

    /// <param name="Due">The due day (yyyy-MM-dd) from the level's schedule.</param>
    /// <param name="CompletedOn">The day the surveillance certified (yyyy-MM-dd); null while not done.</param>
    public sealed record VerifySurveillance(int Round, string Due, string? CompletedOn);

    /// <param name="CertifiedOn">The renewed certificate's day (yyyy-MM-dd); null while the renewal is in progress.</param>
    public sealed record VerifyRenewal(bool Certified, string? CertificateNo, string? CertifiedOn);

    /// <summary>The certificate's record by its QR code: its own ZED ID (ZedId_R_n when kept for a renewal), day and phase.</summary>
    internal const string RecordSql =
        "SELECT TOP (1) C.ZedId, C.CertificationStatusDate AS CertifiedOn, C.CertificationPhase AS Phase, C.RestrictMail " +
        "FROM dbo.MsmeCertifications C WHERE C.QrCodeSeqNo = @Code AND C.Certification = @Certification ORDER BY C.Id DESC;";

    internal sealed record RecordRow(string? ZedId, DateTime? CertifiedOn, string? Phase, string? RestrictMail);

    /// <summary>The levels that have a QR code (an old certificate printed with another level's letters).</summary>
    internal const string LevelsOfCodeSql =
        "SELECT DISTINCT C.Certification FROM dbo.MsmeCertifications C WHERE C.QrCodeSeqNo = @Code;";

    /// <summary>The newest reason recorded with the record's phase (migration 0208).</summary>
    internal const string ReasonSql =
        "SELECT TOP (1) H.Reason, H.ChangeDate FROM dbo.CertificationPhaseChangeHistory H " +
        "WHERE H.ZedId = @ZedId AND H.Certification = @Certification AND H.NewPhase = @Phase ORDER BY H.ChangeDate DESC, H.Id DESC;";

    internal sealed record ReasonRow(string? Reason, DateTime? ChangeDate);

    /// <summary>Before migration 0208, or a writer that keeps no reason: the day of the suspension / withdrawal mail and its round.</summary>
    internal const string MailSql =
        "SELECT TOP (1) H.CreatedDate, H.SurveillanceNo FROM dbo.SurveillanceAutoMailHistory H " +
        "WHERE H.ZedId = @ZedId AND H.Certification = @Certification AND H.MailType IN (@Type1, @Type2) ORDER BY H.CreatedDate DESC, H.Id DESC;";

    internal sealed record MailRow(DateTime? CreatedDate, int? SurveillanceNo);

    /// <summary>
    /// The unit's certified records of a level, newest first: the day an upgrading level certified, and the renewal of a kept
    /// certificate (the live record ZedId, certified or not).
    /// </summary>
    internal const string LevelRecordsSql =
        "SELECT C.ZedId, C.CertificationStatus, C.CertificationStatusDate, " +
        "CASE WHEN C.CertificationStatus = 16 THEN C.SaCertificateNo ELSE C.DaCertificateNo END AS CertificateNo " +
        "FROM dbo.MsmeCertifications C WHERE (C.ZedId = @Unit OR C.ZedId LIKE @Kept) AND C.Certification = @Certification " +
        "ORDER BY C.CertificationStatusDate DESC, C.Id DESC;";

    internal sealed record LevelRecordRow(string? ZedId, int? CertificationStatus, DateTime? CertificationStatusDate, string? CertificateNo);

    [HttpGet("{type}/{code}")]
    public async Task<ActionResult<VerifyResponse>> Get(string type, string code, CancellationToken ct)
    {
        if (TypeOf(type) is not { } certification || !CodePattern().IsMatch(code ?? ""))
            return this.Problem400("Invalid verification link.");

        var row = await RowAsync(code!, certification, ct);
        if (row is null && certification != "Pledge" && await OnlyLevelOfAsync(code!, ct) is { } other && other != certification)
            (row, certification) = (await RowAsync(code!, other, ct), other);
        if (row is null)
            return Problem(title: "No certificate was found for this code.", statusCode: StatusCodes.Status404NotFound);

        var fields = certification == "Pledge" ? PledgeFields : CertificationFields;
        var details = fields.ToDictionary(f => f, f => row.TryGetValue(f, out var v) && v is not null and not DBNull ? v.ToString() : null);
        if (certification == "Pledge") return new VerifyResponse(certification, details);
        try
        {
            return await CertificateAsync(certification, code!, details, row, ct);
        }
        catch (DbException ex)
        {
            // The procedure's row is shown as before.
            log.LogWarning(ex, "Verify: the facts of {Level} certificate {Code} were not read", certification, code);
            return new VerifyResponse(certification, details);
        }
    }

    private async Task<IDictionary<string, object?>?> RowAsync(string code, string certification, CancellationToken ct) =>
        (await db.QueryProcMultipleAsync("SP_VERIFY_QR_CODE",
            new { QrCodeNo = AssessmentInput.Ansi(code), CertificationType = AssessmentInput.Ansi(certification) }, ct))[0].FirstOrDefault();

    private async Task<string?> OnlyLevelOfAsync(string code, CancellationToken ct)
    {
        try
        {
            var levels = await db.QuerySqlAsync<string>(LevelsOfCodeSql, new { Code = AssessmentInput.Ansi(code) }, ct);
            return levels.Count == 1 ? AssessmentInput.Level(levels[0]) : null;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Verify: the levels of QR code {Code} were not read", code);
            return null;
        }
    }

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<VerifyResponse> CertificateAsync(string level, string code, Dictionary<string, string?> details,
        IDictionary<string, object?> procRow, CancellationToken ct)
    {
        var record = (await db.QuerySqlAsync<RecordRow>(RecordSql,
            new { Code = AssessmentInput.Ansi(code), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        if (record?.ZedId is not { } recordId || record.CertifiedOn is not { } certifiedAt)
            return new VerifyResponse(level, details);
        recordId = recordId.Trim();
        var unit = recordId.Split('_')[0];
        var on = certifiedAt.Date;
        var settings = (await CertLevels.CertificationLevels.AllAsync(db, log, ct))
            .FirstOrDefault(l => string.Equals(l.Code, level, StringComparison.OrdinalIgnoreCase));
        var months = settings?.ValidityMonths ?? 0;
        if (months <= 0) months = DocumentLevels.DefaultValidityMonths;
        var validUpto = on.AddMonths(months);

        // The surveillance rounds of the level's schedule, each done or due: the procedure's completion days in order
        // (OldSurveillanceDate is the first round's when the unit was surveilled again).
        var done = new[] { Text(procRow, "OldSurveillanceDate"), Text(procRow, "SurveillanceCompletionDate") }
            .Select(ParseDay).Where(d => d is not null).Select(d => d!.Value).ToList();
        var rounds = new List<VerifySurveillance>();
        if (settings is null || settings.SurveillanceEnabled)
        {
            var schedule = settings?.Schedule ?? (level == "Bronze" ? CertLevels.SurveillanceSchedule.Default with { Count = 1 } : CertLevels.SurveillanceSchedule.Default);
            for (var r = 1; r <= schedule.Count; r++)
                rounds.Add(new VerifySurveillance(r, Iso(schedule.Due(on, r)), r <= done.Count ? Iso(done[r - 1]) : null));
        }

        var levels = await LevelRecordsAsync(unit, level, ct);
        var status = await StatusAsync(recordId, unit, level, record, validUpto, ct);
        VerifyRenewal? renewal = null;
        if (!string.Equals(recordId, unit, StringComparison.OrdinalIgnoreCase)
            && levels.FirstOrDefault(r => string.Equals(r.ZedId?.Trim(), unit, StringComparison.OrdinalIgnoreCase)) is { } live)
        {
            var certified = Certified(live) && live.CertificationStatusDate > certifiedAt;
            renewal = new VerifyRenewal(certified, certified ? live.CertificateNo?.Trim() : null,
                certified ? Iso(live.CertificationStatusDate!.Value.Date) : null);
        }
        return new VerifyResponse(level, details, Iso(on), Iso(validUpto), status, rounds, renewal);
    }

    private static bool Certified(LevelRecordRow r) =>
        r.CertificationStatusDate is not null && !string.IsNullOrWhiteSpace(r.CertificateNo) && r.CertificationStatus is 6 or 16;

    private async Task<IReadOnlyList<LevelRecordRow>> LevelRecordsAsync(string unit, string level, CancellationToken ct) =>
        await db.QuerySqlAsync<LevelRecordRow>(LevelRecordsSql,
            new { Unit = AssessmentInput.Ansi(unit), Kept = AssessmentInput.Ansi(unit + "[_]R[_]%"), Certification = AssessmentInput.Ansi(level) }, ct);

    private async Task<VerifyStatus> StatusAsync(string recordId, string unit, string level, RecordRow record, DateTime validUpto, CancellationToken ct)
    {
        var phase = (record.Phase ?? "").Trim().ToUpperInvariant();
        // An upgrade: the legacy "Gold Certified" phase of a Silver certificate, or UPGRADED with RestrictMail "<level> Certified".
        // 2026-12-29 (the user's rule 31): also after its own last day (CertificateValidity.Status).
        if (CertificateValidity.IsUpgraded(phase))
        {
            var restrict = (record.RestrictMail ?? "").Trim();
            var named = phase != CertificateValidity.Upgraded ? phase[..^" CERTIFIED".Length]
                : restrict.EndsWith(" Certified", StringComparison.OrdinalIgnoreCase) ? restrict[..^" Certified".Length] : null;
            var higher = AssessmentInput.Level(named);
            DateTime? since = higher is null ? null
                : (await LevelRecordsAsync(unit, higher, ct)).Where(Certified).Select(x => x.CertificationStatusDate).Min();
            return new VerifyStatus(CertificateValidity.Upgraded, since is { } d ? Iso(d.Date) : null, UpgradedTo: higher);
        }
        // 2026-12-18 (Admin review V1 / N3): the one validity rule (CertificateValidity): WITHDRAWN, then EXPIRED by the date
        // (an EXPIRED flag left on a certificate still in its validity no longer counts: it gave "EXPIRED since" a future day),
        // then SUSPENDED.
        var status = CertificateValidity.Status(phase, validUpto, DateTime.Today);
        if (status == CertificateValidity.Expired)
            return new VerifyStatus(CertificateValidity.Expired, Iso(validUpto));
        // 2027-01-02 (the user on rules 103 / 110): the unit has shifted; a certificate belongs to the place that was assessed.
        if (status != CertificateValidity.Withdrawn && await ShiftedOnAsync(unit, ct) is { } shifted)
            return new VerifyStatus(CertificateValidity.Shifted, Iso(shifted.Date));
        if (status is CertificateValidity.Suspended or CertificateValidity.Withdrawn)
        {
            var args = new { ZedId = AssessmentInput.Ansi(recordId), Certification = AssessmentInput.Ansi(level), Phase = AssessmentInput.Ansi(phase) };
            ReasonRow? reason = null;
            try { reason = (await db.QuerySqlAsync<ReasonRow>(ReasonSql, args, ct)).FirstOrDefault(); }
            catch (DbException ex) { log.LogWarning(ex, "Verify: the reason of {Phase} {ZedId} {Level} was not read (migration 0208)", phase, recordId, level); }
            if (reason is { Reason: { Length: > 0 } text })
                return new VerifyStatus(phase, reason.ChangeDate is { } c ? Iso(c.Date) : null, text.Trim());
            var (first, second) = phase == "SUSPENDED" ? ("SUSPENSION", "SUSPENDED") : ("WITHDRAWAL", "WITHDRAWN");
            var mail = (await db.QuerySqlAsync<MailRow>(MailSql,
                new { args.ZedId, args.Certification, Type1 = AssessmentInput.Ansi(first), Type2 = AssessmentInput.Ansi(second) }, ct)).FirstOrDefault();
            return new VerifyStatus(phase, (mail?.CreatedDate ?? reason?.ChangeDate) is { } at ? Iso(at.Date) : null, null, mail?.SurveillanceNo);
        }
        // ACTIVE, CERTIFIED (older records), no phase or a stale EXPIRED flag: the certificate is in force.
        return new VerifyStatus(status is "ACTIVE" or "CERTIFIED" ? "ACTIVE" : status);
    }

    /// <summary>The day the unit was blocked as shifted to a new location (migration 0326).</summary>
    internal const string ShiftedSql = "SELECT BlockedOn FROM dbo.Msme WHERE ZedId = @Unit AND BlockReason = 'SHIFTED' AND BlockedOn IS NOT NULL;";

    private async Task<DateTime?> ShiftedOnAsync(string unit, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<DateTime?>(ShiftedSql, new { Unit = AssessmentInput.Ansi(unit) }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Verify: whether {ZedId} has shifted was not read (migration 0326)", unit);
            return null;
        }
    }

    private static string? Text(IDictionary<string, object?> row, string field) =>
        row.TryGetValue(field, out var v) && v is not null and not DBNull ? v.ToString() : null;

    /// <summary>The procedure's days ("December 16, 2026").</summary>
    private static DateTime? ParseDay(string? text) =>
        DateTime.TryParseExact(text?.Trim(), ["MMMM d, yyyy", "MMMM dd, yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
