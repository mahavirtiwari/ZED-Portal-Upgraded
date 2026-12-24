using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// ZED-X (level code ZEDX, migrations 0028-0031) in the MSME app's status. SP_APP_MSME_STATUS and SP_APP_MSME_CHECK_LOGIN
/// return fixed columns for Bronze, Silver and Gold; these are ZED-X's under the same names (ZEDXStatus, ZEDXStatusOfNc,
/// ZEDXStatusOfNc1..5, Nc1StatusTextZEDX..Nc5, ZEDXSelfieStatus), computed as the procedure computes Gold's: 4 certified
/// (status &gt; 15), 3 site assessment (&gt; 8), 2 submitted (&gt;= 2), 1 paid (Msme.IsZEDXPaymentDone), 0 otherwise.
/// 2026-11-08 (generic levels): every other V4 level (Zed.Core.Data.LevelRegistry) the same way under its own code.
/// </summary>
internal static class ZedXAppStatus
{
    public const string Level = "ZEDX";

    public sealed record Row(int ZEDXStatus, int ZEDXStatusOfNc, int ZEDXStatusOfNc1, int ZEDXStatusOfNc2, int ZEDXStatusOfNc3,
        int ZEDXStatusOfNc4, int ZEDXStatusOfNc5, int ZEDXSelfieStatus, string? Nc1StatusTextZEDX, string? Nc2StatusTextZEDX,
        string? Nc3StatusTextZEDX, string? Nc4StatusTextZEDX, string? Nc5StatusTextZEDX, string? ZEDXCertificatePath = null, string? ZEDXAssessmentMode = null);

    private static string NcText(int n) =>
        $"(SELECT TOP 1 h.Descrip FROM dbo.MsmeHistory h WHERE h.ZedId = m.ZedId AND h.StatusType IN ('Nc{n}Raised', 'Nc{n}Submitted') " +
        $"AND h.CertificationType = 'ZEDX' ORDER BY h.Id DESC) AS Nc{n}StatusTextZEDX";

    /// <remarks>
    /// 2026-12-18 (Admin review, F3): by the case's own flow (migration 0117, else the level's; dbo.FN_V4_FLOW_DESKTOP). The
    /// desktop scale is the added levels' one (LevelSql: certified at the desktop, status 6 with its desktop number, is 3) and
    /// the app reads it by ZEDXAssessmentMode; its certificate is the desktop one. A case with a visit keeps Gold's scale.
    /// </remarks>
    internal static readonly string Sql =
        "SELECT CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX') = 1 THEN " +
        "CASE WHEN c.CertificationStatus = 6 AND NULLIF(LTRIM(RTRIM(c.DaCertificateNo)), '') IS NOT NULL THEN 3 WHEN c.CertificationStatus >= 2 THEN 2 " +
        "WHEN m.IsZEDXPaymentDone = 1 THEN 1 ELSE 0 END ELSE " +
        "CASE WHEN c.CertificationStatus > 15 THEN 4 WHEN c.CertificationStatus > 8 THEN 3 WHEN c.CertificationStatus >= 2 THEN 2 " +
        "WHEN m.IsZEDXPaymentDone = 1 THEN 1 ELSE 0 END END AS ZEDXStatus, ISNULL(c.NcCount, 0) AS ZEDXStatusOfNc, " +
        "ISNULL(c.Nc1Status, 0) AS ZEDXStatusOfNc1, ISNULL(c.Nc2Status, 0) AS ZEDXStatusOfNc2, ISNULL(c.Nc3Status, 0) AS ZEDXStatusOfNc3, " +
        "ISNULL(c.Nc4Status, 0) AS ZEDXStatusOfNc4, ISNULL(c.Nc5Status, 0) AS ZEDXStatusOfNc5, ISNULL(c.IsSaSelfieSubmitted, 0) AS ZEDXSelfieStatus, " +
        string.Join(", ", Enumerable.Range(1, 5).Select(NcText)) + ", " +
        // The certificate as My Documents lists it (MsmeMyDocuments.AddV4LevelsAsync): certified, certificate number given.
        "CASE WHEN c.CertificationStatus = 6 AND NULLIF(LTRIM(RTRIM(c.DaCertificateNo)), '') IS NOT NULL THEN 'Certificates/DA/' + m.ZedId + '/ZEDX.pdf' " +
        "WHEN c.CertificationStatus = 16 AND c.SaCertificateNo IS NOT NULL THEN 'Certificates/SA/' + m.ZedId + '/ZEDX.pdf' END AS ZEDXCertificatePath, " +
        "CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, 'ZEDX') = 1 THEN 'Desktop' ELSE 'Site' END AS ZEDXAssessmentMode " +
        "FROM dbo.Msme m LEFT JOIN dbo.MsmeCertifications c ON c.ZedId = m.ZedId AND c.Certification = 'ZEDX' WHERE m.ZedId = @ZedId;";

    /// <summary>
    /// 2026-12-24 (full application run): the same for a surveillance round, on ZED_SURVEILLANCE: remote or onsite, never desktop, and
    /// dbo.FN_V4_FLOW_DESKTOP is main's only. Without ZED-X's columns the app had no surveillance NC to open for it.
    /// </summary>
    internal static string Surveillance(string sql) => System.Text.RegularExpressions.Regex.Replace(sql, @"dbo\.FN_V4_FLOW_DESKTOP\([^)]*\) = 1", "1 = 0");

    /// <summary>ZED-X's row for the unit, or null (unknown unit, or migration 0029 not applied).</summary>
    public static async Task<Row?> ReadAsync(ISqlExecutor db, string? zedId, ILogger log, CancellationToken ct, bool surveillance = false)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return null;
        try
        {
            return (await db.QuerySqlAsync<Row>(surveillance ? Surveillance(Sql) : Sql, new { ZedId = zedId }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "ZED-X app status not read for {ZedId} (is migration 0029 applied?)", zedId);
            return null;
        }
    }

    /// <summary>
    /// Adds ZED-X's columns to a status row of SP_APP_MSME_STATUS (left as it is when they cannot be read), and since
    /// 2026-11-08 those of every other V4 level (the levels the Admin added) under the same names ({Code}Status, ...).
    /// </summary>
    public static async Task MergeAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?> row, ILogger log, CancellationToken ct, bool surveillance = false)
    {
        await MergeZedXAsync(db, zedId, row, log, ct, surveillance);
        foreach (var level in LevelRegistry.V4Codes.Where(c => c != Level))
            await MergeLevelAsync(db, zedId, level, row, log, ct, surveillance);
    }

    /// <summary>The columns of a V4 level other than ZED-X, under fixed names (the level's code is letters and digits).</summary>
    public sealed record LevelRow(string? Code, int Status, int StatusOfNc, int StatusOfNc1, int StatusOfNc2, int StatusOfNc3, int StatusOfNc4,
        int StatusOfNc5, int SelfieStatus, string? Nc1StatusText, string? Nc2StatusText, string? Nc3StatusText, string? Nc4StatusText,
        string? Nc5StatusText, string? CertificatePath, string? AssessmentMode = null);

    /// <summary>
    /// The same as <see cref="Sql"/> for another V4 level: a site level as Gold (4 certified, 3 site assessment, 2 submitted,
    /// 1 paid), a desktop level as Bronze (3 certified or rejected, 2 submitted, 1 paid); certificate as My Documents lists it.
    /// </summary>
    internal static string LevelSql(string level)
    {
        string NcTextOf(int n) =>
            $"(SELECT TOP 1 h.Descrip FROM dbo.MsmeHistory h WHERE h.ZedId = m.ZedId AND h.StatusType IN ('Nc{n}Raised', 'Nc{n}Submitted') " +
            $"AND h.CertificationType = @Level ORDER BY h.Id DESC) AS Nc{n}StatusText";
        return "SELECT @Level AS Code, " +
            // 2026-11-27: the case's own flow (migration 0117), else the level's (dbo.FN_V4_FLOW_DESKTOP).
            "CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, @Level) = 1 THEN " +
            "CASE WHEN c.CertificationStatus >= 6 THEN 3 WHEN c.CertificationStatus >= 2 THEN 2 " +
            $"WHEN m.[Is{level}PaymentDone] = 1 THEN 1 ELSE 0 END ELSE " +
            "CASE WHEN c.CertificationStatus > 15 THEN 4 WHEN c.CertificationStatus > 8 THEN 3 WHEN c.CertificationStatus >= 2 THEN 2 " +
            $"WHEN m.[Is{level}PaymentDone] = 1 THEN 1 ELSE 0 END END AS Status, ISNULL(c.NcCount, 0) AS StatusOfNc, " +
            "ISNULL(c.Nc1Status, 0) AS StatusOfNc1, ISNULL(c.Nc2Status, 0) AS StatusOfNc2, ISNULL(c.Nc3Status, 0) AS StatusOfNc3, " +
            "ISNULL(c.Nc4Status, 0) AS StatusOfNc4, ISNULL(c.Nc5Status, 0) AS StatusOfNc5, ISNULL(c.IsSaSelfieSubmitted, 0) AS SelfieStatus, " +
            string.Join(", ", Enumerable.Range(1, 5).Select(NcTextOf)) + ", " +
            // 2026-11-15: the certificate where the record was certified (desktop or after a visit), whatever the flow is now.
            $"CASE WHEN c.CertificationStatus = 6 AND c.DaCertificateNo IS NOT NULL THEN 'Certificates/DA/' + m.ZedId + '/{level}.pdf' " +
            $"WHEN c.CertificationStatus = 16 AND c.SaCertificateNo IS NOT NULL THEN 'Certificates/SA/' + m.ZedId + '/{level}.pdf' END AS CertificatePath, " +
            // 2026-12-18 (Admin review, F3): the scale above, for the app (it read the level's mode now, not the case's).
            "CASE WHEN dbo.FN_V4_FLOW_DESKTOP(c.AssessmentFlow, @Level) = 1 THEN 'Desktop' ELSE 'Site' END AS AssessmentMode " +
            "FROM dbo.Msme m LEFT JOIN dbo.MsmeCertifications c ON c.ZedId = m.ZedId AND c.Certification = @Level WHERE m.ZedId = @ZedId;";
    }

    /// <summary>Another V4 level's row for the unit, or null (unknown unit, or its column not added yet).</summary>
    public static async Task<LevelRow?> ReadLevelAsync(ISqlExecutor db, string? zedId, string level, ILogger log, CancellationToken ct, bool surveillance = false)
    {
        if (string.IsNullOrWhiteSpace(zedId) || !LevelRegistry.IsV4(level)) return null;
        var sql = LevelSql(LevelRegistry.Canonical(level)!);
        try
        {
            return (await db.QuerySqlAsync<LevelRow>(surveillance ? Surveillance(sql) : sql, new { ZedId = zedId, Level = LevelRegistry.Canonical(level) }, ct))
                .FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "{Level} app status not read for {ZedId} (is its column there yet?)", level, zedId);
            return null;
        }
    }

    private static async Task MergeLevelAsync(ISqlExecutor db, string? zedId, string level, IDictionary<string, object?> row, ILogger log, CancellationToken ct, bool surveillance)
    {
        if (await ReadLevelAsync(db, zedId, level, log, ct, surveillance) is not { } r) return;
        row[level + "Status"] = r.Status;
        row[level + "StatusOfNc"] = r.StatusOfNc;
        row[level + "StatusOfNc1"] = r.StatusOfNc1;
        row[level + "StatusOfNc2"] = r.StatusOfNc2;
        row[level + "StatusOfNc3"] = r.StatusOfNc3;
        row[level + "StatusOfNc4"] = r.StatusOfNc4;
        row[level + "StatusOfNc5"] = r.StatusOfNc5;
        row[level + "SelfieStatus"] = r.SelfieStatus;
        row["Nc1StatusText" + level] = r.Nc1StatusText;
        row["Nc2StatusText" + level] = r.Nc2StatusText;
        row["Nc3StatusText" + level] = r.Nc3StatusText;
        row["Nc4StatusText" + level] = r.Nc4StatusText;
        row["Nc5StatusText" + level] = r.Nc5StatusText;
        row[level + "CertificatePath"] = r.CertificatePath;
        row[level + "AssessmentMode"] = r.AssessmentMode;
    }

    private static async Task MergeZedXAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?> row, ILogger log, CancellationToken ct, bool surveillance)
    {
        if (await ReadAsync(db, zedId, log, ct, surveillance) is not { } r) return;
        row["ZEDXStatus"] = r.ZEDXStatus;
        row["ZEDXStatusOfNc"] = r.ZEDXStatusOfNc;
        row["ZEDXStatusOfNc1"] = r.ZEDXStatusOfNc1;
        row["ZEDXStatusOfNc2"] = r.ZEDXStatusOfNc2;
        row["ZEDXStatusOfNc3"] = r.ZEDXStatusOfNc3;
        row["ZEDXStatusOfNc4"] = r.ZEDXStatusOfNc4;
        row["ZEDXStatusOfNc5"] = r.ZEDXStatusOfNc5;
        row["ZEDXSelfieStatus"] = r.ZEDXSelfieStatus;
        row["Nc1StatusTextZEDX"] = r.Nc1StatusTextZEDX;
        row["Nc2StatusTextZEDX"] = r.Nc2StatusTextZEDX;
        row["Nc3StatusTextZEDX"] = r.Nc3StatusTextZEDX;
        row["Nc4StatusTextZEDX"] = r.Nc4StatusTextZEDX;
        row["Nc5StatusTextZEDX"] = r.Nc5StatusTextZEDX;
        row["ZEDXCertificatePath"] = r.ZEDXCertificatePath;
        row["ZEDXAssessmentMode"] = r.ZEDXAssessmentMode;
    }

    /// <summary>
    /// GetMyDocuments: adds the ZEDX column to the certificates row (SP_MSME_GET_MY_DOCUMENTS lists Bronze, Silver and Gold
    /// only), null until certified, as the portal's My Documents does.
    /// </summary>
    public static async Task AddCertificateAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?>? certificates, ILogger log, CancellationToken ct)
    {
        if (certificates is null) return;
        certificates["ZEDX"] = (await ReadAsync(db, zedId, log, ct))?.ZEDXCertificatePath;
        // 2026-11-08: every other V4 level's certificate too, under its code.
        foreach (var level in LevelRegistry.V4Codes.Where(c => c != Level))
            certificates[level] = (await ReadLevelAsync(db, zedId, level, log, ct))?.CertificatePath;
        await Zed.Core.Assessment.SurveillanceCertificates.ApplyAsync(db, zedId, certificates, log, ct);
    }
}
