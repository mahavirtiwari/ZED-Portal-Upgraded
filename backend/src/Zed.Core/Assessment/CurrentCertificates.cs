using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-29 (the user, difference report row 3: "whatever the current certificate, it will be available only. Old one will be
/// disappear"): the one certificate a unit has now, for My Documents (web and app), the certification page and the file addresses.
/// <list type="bullet">
/// <item>The highest level it was certified at: after an upgrade the lower level's certificate is not offered any more (its
/// assessment report stays).</item>
/// <item>Of that level the newest one: the certification, a passed surveillance or a renewal, by the day it was certified. So a
/// renewal's certificate comes after the surveillance of the certificate it renews, and a later surveillance after the renewal.</item>
/// <item>While a level is renewed or surveilled again its earlier record is kept aside ("{ZedId}_R_{Id}" on main, "{ZedId}_S_{Id}" on
/// Surveillance) and its certificate still stands, so those rows count too.</item>
/// </list>
/// SP_MSME_GET_MY_DOCUMENTS listed every level, and the surveillance certificate whenever one was passed, whatever came after.
/// </summary>
public static class CurrentCertificates
{
    /// <summary>The unit's certified records on main (the rule of DocumentLevels.IsCertifiedRecord).</summary>
    public const string Sql =
        "SELECT C.Certification, C.ZedId AS RecordId, C.CertificationStatusDate AS CertifiedOn, " +
        "CAST(CASE WHEN C.CertificationStatus = 6 THEN 1 ELSE 0 END AS bit) AS AtDesktop " +
        "FROM dbo.MsmeCertifications C WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @Kept) AND (C.CertificationStatus = 16 " +
        "OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))));";

    /// <summary>Its passed surveillances (16; the old Bronze steps ended at the desktop, 6 with the desktop number).</summary>
    public const string SurveillanceSql =
        "SELECT C.Certification, C.ZedId AS RecordId, C.CertificationStatusDate AS CertifiedOn, " +
        "CAST(CASE WHEN C.CertificationStatus = 6 THEN 1 ELSE 0 END AS bit) AS AtDesktop " +
        "FROM ZED_SURVEILLANCE.dbo.MsmeCertifications C WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @Kept) " +
        "AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND C.DaCertificateNo IS NOT NULL));";

    public sealed record Row(string? Certification, string? RecordId = null, DateTime? CertifiedOn = null, bool? AtDesktop = null);

    /// <param name="Level">The level's code as stored (Bronze, Silver, Gold, ZEDX, ...).</param>
    /// <param name="Surveillance">The certificate of a passed surveillance; false: of the certification or its renewal.</param>
    /// <param name="AtDesktop">Certified at the desktop (its file is under DA, else SA).</param>
    /// <param name="RecordId">The record it belongs to: the ZED ID, or the copy kept aside.</param>
    public sealed record Certificate(string Level, bool Surveillance, bool AtDesktop, string RecordId)
    {
        /// <summary>Its file: [Surveillance/]Certificates/{DA|SA}/{ZedId}/{Level}.pdf.</summary>
        public string Path(string zedId) =>
            $"{(Surveillance ? "Surveillance/" : "")}Certificates/{(AtDesktop ? "DA" : "SA")}/{zedId.Trim()}/{Level}.pdf";
    }

    /// <summary>The unit's current certificate; null when it was never certified (or the records cannot be read).</summary>
    public static async Task<Certificate?> FindAsync(ISqlExecutor db, string? zedId, ILogger? log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId)) return null;
        var unit = zedId.Trim();
        IReadOnlyList<Row> main;
        try
        {
            main = await db.QuerySqlAsync<Row>(Sql, Args(unit, "R"), ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "The certificates of {ZedId} could not be read", unit);
            return null;
        }
        if (main.Count == 0) return null;
        IReadOnlyList<Row> surveillance;
        try
        {
            surveillance = await db.QuerySqlAsync<Row>(SurveillanceSql, Args(unit, "S"), ct);
        }
        catch (DbException ex)
        {
            log?.LogWarning(ex, "The surveillance certificates of {ZedId} could not be read; the certification's own is used", unit);
            surveillance = [];
        }
        return Pick(unit, main, surveillance);
    }

    /// <summary>The newest certificate of the highest level certified on main (a surveillance alone is no certificate of the unit).</summary>
    public static Certificate? Pick(string zedId, IEnumerable<Row> main, IEnumerable<Row> surveillance)
    {
        var certified = main.Where(r => LevelRegistry.Find(r.Certification) is not null).ToList();
        var top = certified.Select(r => LevelRegistry.Find(r.Certification)!).OrderByDescending(l => l.OrderNo).FirstOrDefault();
        if (top is null) return null;
        return certified.Select(r => (Row: r, Surveillance: false)).Concat(surveillance.Select(r => (Row: r, Surveillance: true)))
            .Where(x => string.Equals(LevelRegistry.Canonical(x.Row.Certification), top.Code, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Row.CertifiedOn ?? DateTime.MinValue).ThenByDescending(x => x.Surveillance)
            .Select(x => new Certificate(top.Code, x.Surveillance, x.Row.AtDesktop == true,
                string.IsNullOrWhiteSpace(x.Row.RecordId) ? zedId : x.Row.RecordId.Trim()))
            .First();
    }

    /// <summary>
    /// The certificates row of My Documents (level → path): the current certificate only, every other level null. Unchanged for a
    /// unit without a certified record.
    /// </summary>
    public static async Task ApplyAsync(ISqlExecutor db, string? zedId, IDictionary<string, object?>? certificates, ILogger? log, CancellationToken ct)
    {
        if (certificates is null || await FindAsync(db, zedId, log, ct) is not { } current) return;
        foreach (var column in certificates.Keys.Where(k => LevelRegistry.Canonical(k) is not null).ToList())
            certificates[column] = null;
        var key = certificates.Keys.FirstOrDefault(k => string.Equals(k, current.Level, StringComparison.OrdinalIgnoreCase)) ?? current.Level;
        certificates[key] = current.Path(zedId!);
    }

    private static object Args(string unit, string kept) => new
    {
        ZedId = new DbString { Value = unit, IsAnsi = true, Length = 50 },
        Kept = new DbString { Value = $"{unit.Replace("[", "[[]").Replace("_", "[_]").Replace("%", "[%]")}[_]{kept}[_]%", IsAnsi = true, Length = 80 },
    };
}
