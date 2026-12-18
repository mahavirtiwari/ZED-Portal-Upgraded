using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Users;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// The Admin's settings for a certificate, applied right after the final submit certified it (status 16, or 6 for a case
/// certified at the desktop): the number in the level's format (Administration → Certification Levels, the unit's
/// Manufacturing / Services format when set) instead of the procedure's {DDMMYYYY}_{ZEDNO}, and the first surveillance
/// date from the level's settings. 2026-12-18 (Admin review, F1/F2): every level, Bronze / Silver / Gold too (they used to
/// keep the procedure's number), and the procedure's number of a new ZED ID (ddMMyyyy_M000123, migration 0051) is
/// recognised. The number stays unique: one already given to another certificate (a renewal under a format without a date)
/// gets "-2", "-3" … A number given earlier (a certification issued again keeps its number in the procedure too) is not
/// changed. Main only: the surveillance portal copies main's number (migration 0082).
/// </summary>
public static partial class LevelCertification
{
    internal const string RowSql =
        "SELECT SaCertificateNo, CertificationStatusDate FROM dbo.MsmeCertifications " +
        "WHERE ZedId = @ZedId AND Certification = @Level AND CertificationStatus = 16;";

    /// <remarks>
    /// 2026-11-14 (stored procedure audit): ZED_SURVEILLANCE.MsmeCertifications has no FirstSurveDueDate, so the date is set
    /// only where the column exists (dynamic SQL, compiled only then); the number is set everywhere.
    /// </remarks>
    internal const string UpdateSql =
        "UPDATE dbo.MsmeCertifications SET SaCertificateNo = @CertificateNo " +
        "WHERE ZedId = @ZedId AND Certification = @Level AND CertificationStatus = 16 AND SaCertificateNo = @ProcedureNo; " +
        "IF COL_LENGTH('dbo.MsmeCertifications', 'FirstSurveDueDate') IS NOT NULL " +
        "EXEC sp_executesql N'UPDATE dbo.MsmeCertifications SET FirstSurveDueDate = @Due " +
        "WHERE ZedId = @Z AND Certification = @L AND CertificationStatus = 16 AND SaCertificateNo = @N;', " +
        "N'@Due datetime, @Z varchar(50), @L varchar(50), @N varchar(50)', @FirstSurveDueDate, @ZedId, @Level, @CertificateNo;";

    /// <summary>2026-11-08: the same for a V4 level assessed at the desktop only (status 6, DaCertificateNo; fix main/14).</summary>
    internal static readonly string DesktopRowSql = RowSql.Replace("SELECT SaCertificateNo,", "SELECT DaCertificateNo AS SaCertificateNo,").Replace("CertificationStatus = 16", "CertificationStatus = 6");

    internal static readonly string DesktopUpdateSql = UpdateSql.Replace("SaCertificateNo", "DaCertificateNo").Replace("CertificationStatus = 16", "CertificationStatus = 6");

    public sealed record Row(string? SaCertificateNo, DateTime? CertificationStatusDate);

    /// <summary>
    /// The number the final submit procedures write: ddMMyyyy_{serial}, the serial of an old ZED ID (digits) or of a new one
    /// (M000123 / S000045, dbo.FN_V4_CERTIFICATE_SERIAL).
    /// </summary>
    [GeneratedRegex(@"^\d{8}_[MSms]?\d+$")]
    internal static partial Regex ProcedureNumber();

    /// <summary>Certificates already holding a number (another certificate of any unit or level, a renewal's old one included).</summary>
    internal const string TakenSql =
        "SELECT COUNT(*) FROM dbo.MsmeCertifications WHERE DaCertificateNo = @No OR SaCertificateNo = @No;";

    /// <summary>The certificate number now in force (null when the record is not certified).</summary>
    public static async Task<string?> ApplyAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        // 2026-11-27: the case's own flow (migration 0117), else its level's.
        var desktop = await CertLevels.CaseFlows.IsDesktopAsync(db, zedId, level, log, ct);
        var row = (await db.QuerySqlAsync<Row>(desktop ? DesktopRowSql : RowSql, new { ZedId = zedId, Level = level }, ct)).FirstOrDefault();
        if (row?.SaCertificateNo is not { Length: > 0 } current || !ProcedureNumber().IsMatch(current)) return row?.SaCertificateNo;
        var settings = await CertificationLevels.FindAsync(db, level, log, ct);
        if (settings is null) return current;

        var date = row.CertificationStatusDate ?? DateTime.Now;
        var category = await UserSectorActivity.UnitCategoryAsync(db, zedId, log, ct);
        var formatted = CertificateNumbers.Format(CertificateNumbers.FormatFor(settings, category), date, zedId, level, category);
        if (formatted.Length > CertificateNumbers.MaxLength - CertificateNumbers.RepeatSuffixLength)
            formatted = formatted[..(CertificateNumbers.MaxLength - CertificateNumbers.RepeatSuffixLength)];
        var number = await UniqueAsync(db, formatted, current, ct);
        DateTime? surveillance = settings.SurveillanceEnabled ? date.AddMonths(settings.Schedule.FirstDueMonths) : null;
        await db.ExecuteSqlAsync(desktop ? DesktopUpdateSql : UpdateSql, new
        {
            ZedId = zedId,
            Level = level,
            CertificateNo = number,
            FirstSurveDueDate = surveillance,
            ProcedureNo = current,
        }, ct);
        log.LogInformation("{Level} certificate of {ZedId} numbered {Number} (Admin format); first surveillance {Due}", level, zedId, number,
            surveillance?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "none");
        return number;
    }

    /// <summary>The number, or with "-2", "-3" … when another certificate has it already (the record's own procedure number excepted).</summary>
    internal static async Task<string> UniqueAsync(ISqlExecutor db, string number, string current, CancellationToken ct)
    {
        if (string.Equals(number, current, StringComparison.OrdinalIgnoreCase)) return number;
        for (var n = 1; n < 100; n++)
        {
            var candidate = n == 1 ? number : $"{number}-{n}";
            if ((await db.QuerySqlAsync<int>(TakenSql, new { No = candidate }, ct)).FirstOrDefault() == 0) return candidate;
        }
        return $"{number}-{Guid.NewGuid().ToString("N")[..2]}";
    }
}
