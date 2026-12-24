using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Zed.Core.Content;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Portal.Features.Msme;

/// <summary>My Documents. Port of MsmeController.MyDocuments / GetMyDocuments.</summary>
[Route("api/msme/documents")]
public sealed class MsmeDocumentsController(
    ISqlExecutor db, IDocumentAccessStore access, IWebHostEnvironment env, IOptions<PortalOptions> portal,
    PledgeCertificateService pledge, ILogger<MsmeDocumentsController> log) : MsmeApiController
{
    /// <summary>
    /// SP_MSME_GET_MY_DOCUMENTS for the signed-in ZED ID: <c>{ Guidelines, Certificates,
    /// PaymentReceipts, Invoices }</c> with the procedure's column names. File columns hold
    /// api/msme/files URLs instead of the old public URLs, or null when there is no servable file — also when the file is
    /// not in storage, so the page shows "not available" instead of a link that fails.
    /// </summary>
    /// <remarks>
    /// 2026-11-18 (the user's applicant designs: each card shows its issue date or validity): also <c>Unit</c> (the ZED ID and
    /// the pledge date, as the pledge certificate prints it) and <c>Certified</c> (per level, the date of certification and
    /// the date the certificate is valid till), both from existing data (<see cref="MsmeDocumentDates"/>).
    /// </remarks>
    [HttpGet]
    public async Task<Dictionary<string, IReadOnlyList<IDictionary<string, object?>>>> Get(CancellationToken ct)
    {
        var root = MsmeFilePaths.Root(env, portal.Value);
        ResultSets sets;
        try
        {
            sets = await MsmeMyDocuments.LoadAsync(db, ZedId, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            // 2026-11-20: the page failed for a unit with two records of a level (fixed by migration 0104). A procedure error
            // no longer fails the whole page: the pledge certificate (drawn, never read from disk) is still offered.
            log.LogError(ex, "My Documents: SP_MSME_GET_MY_DOCUMENTS failed for {ZedId}; only the pledge certificate is listed", ZedId);
            sets = MsmeMyDocuments.PledgeOnly(ZedId);
        }
        await MsmeMyDocuments.AddV4LevelsAsync(db, sets, ZedId, ct);
        await MsmeMyDocuments.AddRenewedLevelsAsync(db, sets, ZedId, ct);
        var result = MsmeMyDocuments.ToClient(MsmeGuidelines.ForMsme(sets, await access.AllAsync(ct)), ZedId,
            path => MsmeFilePaths.Find(root, path) is not null);

        var pledged = await pledge.LoadAsync(db, ZedId, ct);
        result["Unit"] = [new Dictionary<string, object?>
        {
            ["ZedId"] = ZedId,
            ["PledgeOn"] = MsmeDocumentDates.IsoDate(pledged?.DateOfPledge),
        }];
        result["Certified"] = await MsmeDocumentDates.CertifiedAsync(db, ZedId, log, ct);
        result["Rejected"] = await MsmeDocumentDates.RejectedAsync(db, ZedId, log, ct);
        result["Highest"] = await MsmeDocumentDates.HighestAsync(db, ZedId, log, ct);
        return result;
    }
}

/// <summary>
/// 2026-11-18 (the user's applicant designs): the dates My Documents shows under each certificate and report, from existing
/// data: the date of certification is MsmeCertifications.CertificationStatusDate of the certified record (the date the
/// certificate prints, SP_DA/RA_GET_CERTIFICATE_DETAILS' DateOfCertification), and the certificate is valid till that date
/// plus the level's validity (Administration → Certification Levels, the validity the certificate prints; 36 months when it
/// cannot be read).
/// </summary>
public static class MsmeDocumentDates
{
    /// <summary>
    /// 2026-12-17 (the user: once certified at a level, every lower level is disabled): { Level } of the unit's highest valid
    /// certificate, by the payment step's own rule (<see cref="Payments.Certifications.HighestCertificateAsync"/>: not EXPIRED or
    /// WITHDRAWN, ZED-X included), so the page offers no level below it; none when it holds none or the table cannot be read.
    /// </summary>
    public static async Task<IReadOnlyList<IDictionary<string, object?>>> HighestAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        try
        {
            return await Payments.Certifications.HighestCertificateAsync(db, zedId, ct) is { } level
                ? [new Dictionary<string, object?> { ["Level"] = level }]
                : [];
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "My Documents: the highest certificate of {ZedId} was not read", zedId);
            return [];
        }
    }

    /// <summary>
    /// The latest certified record of each level (the rule of <see cref="Documents.DocumentLevels.IsCertifiedRecord"/>: 16, or 6
    /// with its desktop number or a certification phase).
    /// </summary>
    /// <remarks>
    /// 2026-12-17 (renewal: the certificate is kept as "{ZedId}_R_{Id}" while the level is renewed, and still stands): that copy
    /// too, so the level keeps its certificate and report until the renewal certifies (a later date wins). RecordId: the row's ZED
    /// ID (the report page's ?record=); Phase: ACTIVE, UPGRADED (a higher level certified since), EXPIRED, ...
    /// </remarks>
    internal const string CertifiedSql = """
        SELECT c.Certification, c.CertificationStatusDate AS CertifiedOn, c.ZedId AS RecordId, c.CertificationPhase AS Phase,
               c.CertificationStatus AS RecordStatus
        FROM (SELECT C.Certification, C.CertificationStatusDate, C.ZedId, C.CertificationPhase, C.CertificationStatus,
                     ROW_NUMBER() OVER (PARTITION BY C.Certification ORDER BY C.CertificationStatusDate DESC, C.Id DESC) AS Rn
              FROM dbo.MsmeCertifications C
              WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @ZedId + '[_]R[_]%') AND C.CertificationStatusDate IS NOT NULL
                AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL
                     OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))) c
        WHERE c.Rn = 1;
        """;

    public sealed record CertifiedRow(string? Certification, DateTime? CertifiedOn, string? RecordId = null, string? Phase = null,
        int? RecordStatus = null);

    /// <summary>
    /// { Level, CertifiedOn, ValidTill, RecordId, Phase, Status, Desktop } (dates yyyy-MM-dd) per certified level; none when the
    /// table cannot be read. Desktop: certified at the desktop (its case was Desktop only: status 6), else at its visit (16).
    /// </summary>
    public static async Task<IReadOnlyList<IDictionary<string, object?>>> CertifiedAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        IReadOnlyList<CertifiedRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<CertifiedRow>(CertifiedSql, new { ZedId = zedId }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "My Documents: the certification dates of {ZedId} were not read", zedId);
            return [];
        }
        if (rows.Count == 0) return [];
        var levels = await CertLevels.CertificationLevels.AllAsync(db, log, ct);
        return rows.Where(r => r.CertifiedOn is not null && !string.IsNullOrWhiteSpace(r.Certification)).Select(r =>
        {
            var code = r.Certification!.Trim();
            var months = levels.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))?.ValidityMonths
                         ?? Documents.DocumentLevels.DefaultValidityMonths;
            if (months <= 0) months = Documents.DocumentLevels.DefaultValidityMonths;
            var on = r.CertifiedOn!.Value.Date;
            return (IDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["Level"] = code,
                ["CertifiedOn"] = Iso(on),
                ["ValidTill"] = Iso(on.AddMonths(months)),
                ["RecordId"] = string.IsNullOrWhiteSpace(r.RecordId) ? zedId : r.RecordId.Trim(),
                ["Phase"] = string.IsNullOrWhiteSpace(r.Phase) ? null : r.Phase.Trim().ToUpperInvariant(),
                // 2026-12-18 (Admin review V1): ACTIVE / EXPIRED / SUSPENDED / WITHDRAWN / UPGRADED by the one validity rule
                // (Documents.CertificateValidity: the ValidTill date, the phase for suspended and withdrawn).
                ["Status"] = Documents.CertificateValidity.Status(r.Phase, on.AddMonths(months), DateTime.Today),
                // 2026-12-18 (the user: "whatever admin login said"): the report card's wording by the case, not the level's mode.
                ["Desktop"] = r.RecordStatus == 6,
            };
        }).ToList();
    }

    /// <summary>
    /// 2026-12-17 (e2e: a Bronze case rejected after its NC rounds): the unit's rejected applications (status 99), the live record
    /// and the ones kept aside when the unit applied again (ZEDMSME…_D_n), newest first. Each has its report page
    /// (/msme/report/assessment/{level}?record=…), which the rejection mail links to; My Documents lists them.
    /// </summary>
    internal const string RejectedSql =
        "SELECT ZedId AS RecordId, Certification, CertificationStatusDate AS RejectedOn FROM dbo.MsmeCertifications " +
        "WHERE (ZedId = @ZedId OR ZedId LIKE @Kept) AND CertificationStatus = 99 ORDER BY CertificationStatusDate DESC, ZedId DESC;";

    public sealed record RejectedRow(string? RecordId, string? Certification, DateTime? RejectedOn);

    /// <summary>{ RecordId, Level, RejectedOn (yyyy-MM-dd or null) } per rejected application; none when the table cannot be read.</summary>
    public static async Task<IReadOnlyList<IDictionary<string, object?>>> RejectedAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        IReadOnlyList<RejectedRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<RejectedRow>(RejectedSql,
                new { ZedId = zedId, Kept = zedId + "[_]%" }, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "My Documents: the rejected applications of {ZedId} were not read", zedId);
            return [];
        }
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.RecordId) && !string.IsNullOrWhiteSpace(r.Certification)
                && string.Equals(Staff.Assessment.AssessmentInput.BaseZedId(r.RecordId!.Trim()), zedId, StringComparison.OrdinalIgnoreCase))
            .Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>
            {
                ["RecordId"] = r.RecordId!.Trim(),
                ["Level"] = r.Certification!.Trim(),
                ["RejectedOn"] = r.RejectedOn is { } on ? Iso(on.Date) : null,
            }).ToList();
    }

    /// <summary>"January 1, 2026" (the procedures' FORMAT 'MMMM d, yyyy') as 2026-01-01; null when it is not such a date.</summary>
    public static string? IsoDate(string? text) =>
        DateTime.TryParseExact((text ?? "").Trim(), ["MMMM d, yyyy", "MMM d, yyyy", "dd/MM/yyyy", "dd-MM-yyyy", "yyyy-MM-dd"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? Iso(d) : null;

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Reads SP_MSME_GET_MY_DOCUMENTS and knows which of its columns name files.</summary>
public static class MsmeMyDocuments
{
    public const string Procedure = "SP_MSME_GET_MY_DOCUMENTS";

    private static readonly string[] SetNames = ["Guidelines", "Certificates", "PaymentReceipts", "Invoices"];

    /// <summary>2026-11-08: the certificate of every V4 level (ZED-X and the levels the Admin added) as ZEDX's.</summary>
    private static (int Set, string Column, MsmeFileScope Scope)[] FileColumns =>
    [
        (0, "DocumentPath", MsmeFileScope.Public),
        (1, "Pledge", MsmeFileScope.Own),
        (1, "Bronze", MsmeFileScope.Own),
        (1, "Silver", MsmeFileScope.Own),
        (1, "Gold", MsmeFileScope.Own),
        .. Zed.Core.Data.LevelRegistry.V4Codes.Select(c => (1, c, MsmeFileScope.Own)),
        (2, "BronzeReceipt", MsmeFileScope.Own),
        (2, "SilverReceipt", MsmeFileScope.Own),
        (2, "GoldReceipt", MsmeFileScope.Own),
        (3, "InvoicePath", MsmeFileScope.Own),
    ];

    /// <summary>
    /// WASH and webinar certificates of MSME KAWACH (the procedure's Wash and Webinar columns, links to the KAWACH
    /// portal): not offered since MSME KAWACH was removed (2026-11-06), so they are taken out of the answer.
    /// </summary>
    internal static readonly string[] KawachColumns = ["Wash", "Webinar"];

    public static Task<ResultSets> LoadAsync(ISqlExecutor db, string zedId, CancellationToken ct) =>
        db.QueryProcMultipleAsync(Procedure, new { ZedId = zedId }, ct);

    /// <summary>The procedure's answer with only the pledge certificate (when the procedure cannot be read).</summary>
    public static ResultSets PledgeOnly(string zedId) => new(
    [
        [],
        [new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["ZedId"] = zedId, ["Pledge"] = $"Certificates/{zedId}/Pledge.pdf" }],
        [],
        [],
    ]);

    /// <summary>
    /// The certificates of V4 levels (ZED-X and, since 2026-11-08, the levels the Admin added; the procedure lists Bronze,
    /// Silver and Gold only): Certificates/SA/{ZedId}/{Level}.pdf once certified (a desktop level: status 6 with its desktop
    /// number, Certificates/DA/...).
    /// </summary>
    internal const string V4CertificatesSql =
        "SELECT Certification, CAST(CASE WHEN CertificationStatus = 6 THEN 1 ELSE 0 END AS bit) AS AtDesktop " +
        "FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification NOT IN ('Bronze', 'Silver', 'Gold') " +
        "AND ((CertificationStatus = 16 AND SaCertificateNo IS NOT NULL) OR (CertificationStatus = 6 AND DaCertificateNo IS NOT NULL));";

    /// <param name="AtDesktop">Certified at the desktop (status 6; 2026-11-15: by the record, whatever the level's flow is now).</param>
    public sealed record V4Certificate(string Certification, bool? AtDesktop = null);

    /// <summary>Adds a column per V4 level (ZEDX, ...) to the certificates row (null when not certified), as the procedure's Gold column.</summary>
    public static async Task AddV4LevelsAsync(ISqlExecutor db, ResultSets sets, string zedId, CancellationToken ct)
    {
        if (sets[1].FirstOrDefault() is not { } row) return;
        IReadOnlyList<V4Certificate> certified;
        try
        {
            certified = await db.QuerySqlAsync<V4Certificate>(V4CertificatesSql, new { ZedId = zedId }, ct);
        }
        catch (System.Data.Common.DbException)
        {
            certified = [];
        }
        foreach (var level in Zed.Core.Data.LevelRegistry.V4Codes)
            row[level] = certified.FirstOrDefault(c => string.Equals(c.Certification?.Trim(), level, StringComparison.OrdinalIgnoreCase)) is { } c
                ? Documents.DocumentLevels.CertificatePath(zedId, level, c.AtDesktop) : null;
        await Zed.Core.Assessment.SurveillanceCertificates.ApplyAsync(db, zedId, row, null, ct);
    }

    /// <summary>
    /// 2026-12-17 (renewal): the levels whose certificate is the copy kept while they are renewed ("{ZedId}_R_{Id}"; the unit has
    /// no certified row of the level of its own), at the level's own path (the file is not moved): the procedure lists the
    /// unit's own rows only.
    /// </summary>
    internal const string RenewedCertificatesSql = """
        SELECT C.Certification, CAST(CASE WHEN C.CertificationStatus = 6 THEN 1 ELSE 0 END AS bit) AS AtDesktop
        FROM dbo.MsmeCertifications C
        WHERE C.ZedId LIKE @ZedId + '[_]R[_]%'
          AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))
          AND NOT EXISTS (SELECT 1 FROM dbo.MsmeCertifications O WHERE O.ZedId = @ZedId AND O.Certification = C.Certification
                          AND (O.CertificationStatus = 16 OR (O.CertificationStatus = 6 AND (O.DaCertificateNo IS NOT NULL OR ISNULL(O.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED')))))
        ORDER BY C.Id;
        """;

    /// <summary>Fills the certificate column of each level held only by its renewal copy (<see cref="RenewedCertificatesSql"/>).</summary>
    public static async Task AddRenewedLevelsAsync(ISqlExecutor db, ResultSets sets, string zedId, CancellationToken ct)
    {
        if (sets[1].FirstOrDefault() is not { } row) return;
        IReadOnlyList<V4Certificate> renewed;
        try
        {
            renewed = await db.QuerySqlAsync<V4Certificate>(RenewedCertificatesSql, new { ZedId = zedId }, ct);
        }
        catch (System.Data.Common.DbException)
        {
            return;
        }
        foreach (var r in renewed)
            if (Zed.Core.Data.LevelRegistry.Canonical(r.Certification?.Trim()) is { } level && string.IsNullOrWhiteSpace(row.Text(level)))
                row[level] = Documents.DocumentLevels.CertificatePath(zedId, level, r.AtDesktop);
    }

    /// <summary>The files the procedure lists for this ZED ID that pass the path checks (pass sets already through <see cref="MsmeGuidelines.ForMsme"/>).</summary>
    public static IEnumerable<MsmeFileEntry> Files(ResultSets sets, string zedId)
    {
        foreach (var (set, column, scope) in FileColumns)
            foreach (var row in sets[set])
                if (Servable(row.Text(column), scope, zedId) is { } path)
                    yield return new MsmeFileEntry(path, scope);
    }

    /// <param name="stored">When given, a file it does not find is listed without a link (the pledge certificate is drawn, never read).</param>
    public static Dictionary<string, IReadOnlyList<IDictionary<string, object?>>> ToClient(ResultSets sets, string zedId, Func<string, bool>? stored = null)
    {
        var result = sets.ToClient(SetNames);
        foreach (var (set, column, scope) in FileColumns)
            foreach (var row in result[SetNames[set]])
                if (row.ContainsKey(column))
                    row[column] = Servable(row.Text(column), scope, zedId) is { } path &&
                                  (stored is null || MsmeFilePaths.IsPledge(path, zedId) || stored(path))
                        ? MsmeFilePaths.ToApiUrl(path)
                        : null;

        // The WASH and webinar certificates of MSME KAWACH are not offered (removed 2026-11-06).
        foreach (var row in result[SetNames[1]])
            foreach (var column in KawachColumns)
                row.Remove(column);
        return result;
    }

    private static string? Servable(string value, MsmeFileScope scope, string zedId)
    {
        var path = MsmeFilePaths.FromLegacy(value);
        if (path is null) return null;
        var ok = scope == MsmeFileScope.Public ? MsmeFilePaths.IsPublicFolder(path) : MsmeFilePaths.BelongsTo(path, zedId);
        return ok ? path : null;
    }

}
