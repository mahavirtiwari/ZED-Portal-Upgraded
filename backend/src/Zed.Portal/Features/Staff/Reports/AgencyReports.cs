using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Expenditure;
using Zed.Portal.Features.Staff.TatDashboard;

namespace Zed.Portal.Features.Staff.Reports;

/// <summary>
/// 2026-12-05 (agency audit, approved "go ahead excluding surveillance"): the assessment agency's own reports that no legacy
/// procedure gives, worked out here (their "procedure" in <see cref="ReportCatalog"/> is one of these names, not a stored procedure):
/// its assessors' workload and performance against the TAT, its cases past their TAT or with non-conformances, and its monthly
/// Expenditure invoices. The cases come from the TAT dashboard's kept set (<see cref="AgencyTat"/>), scoped to the signed-in agency.
/// </summary>
public static class AgencyReports
{
    public const string AssessorWorkload = "V4_AGENCY_ASSESSOR_WORKLOAD";
    public const string LateOrNcCases = "V4_AGENCY_LATE_OR_NC_CASES";
    public const string Invoices = "V4_AGENCY_INVOICES";

    public static bool IsBuiltIn(string procedure) => procedure.StartsWith("V4_", StringComparison.Ordinal);

    /// <summary>The report's rows (one sheet); the columns are the keys of the first row, in order.</summary>
    public static async Task<ResultSets> RunAsync(string report, string agencyId, IServiceProvider services, ILogger log, CancellationToken ct,
        Func<IReadOnlyList<TatDashboardCase>, Task<IReadOnlyList<TatDashboardCase>>>? own = null)
    {
        own ??= Task.FromResult;
        IReadOnlyList<IDictionary<string, object?>> rows = report switch
        {
            AssessorWorkload => Workload(await own(await CasesAsync(services, agencyId, ct))),
            LateOrNcCases => LateOrNc(await own(await CasesAsync(services, agencyId, ct))),
            Invoices => await InvoicesAsync(services.GetRequiredService<ISqlExecutor>(), agencyId, log, ct),
            _ => [],
        };
        return new ResultSets([rows]);
    }

    private static async Task<IReadOnlyList<TatDashboardCase>> CasesAsync(IServiceProvider services, string agencyId, CancellationToken ct) =>
        AgencyTat.Cases(await services.GetRequiredService<TatDashboardData>().GetAsync(false, ct), agencyId);

    public static IReadOnlyList<IDictionary<string, object?>> Workload(IReadOnlyList<TatDashboardCase> cases) =>
        AgencyTat.Assessors(cases).Select(a => (IDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Assessor ID"] = a.AssessorId,
            ["Assessor Name"] = a.AssessorName,
            ["Role"] = a.Role,
            ["Cases (open and certified in the last 13 months)"] = a.Cases,
            ["With the assessor now"] = a.OpenNow,
            ["Past TAT now"] = a.PastTatNow,
            ["Certified"] = a.Certified,
            ["Cases with NCs"] = a.CasesWithNcs,
            ["Stages completed"] = a.StagesDone,
            ["Stages with a TAT"] = a.StagesMeasured,
            ["Stages within TAT"] = a.StagesWithinTat,
            ["Within TAT %"] = a.WithinTatPercent,
            ["Average days per stage"] = a.AverageStageDays,
        }).ToList();

    public static IReadOnlyList<IDictionary<string, object?>> LateOrNc(IReadOnlyList<TatDashboardCase> cases) =>
        cases.Where(c => c.Open && (c.Delayed || c.People?.NcCount > 0))
            .OrderByDescending(c => c.LateDays ?? double.MinValue).ThenByDescending(c => c.Days)
            .Select(c => (IDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["ZedId"] = c.ZedId,
                ["Unit Name"] = c.Unit,
                ["State"] = c.StateName,
                ["Certification"] = c.LevelName,
                ["Status"] = c.StatusName,
                ["With"] = AgencyTat.OwnerLabel(c.OwnerType),
                ["With (name)"] = c.OwnerName,
                ["Days in status"] = Math.Round(c.Days, 1),
                ["TAT days"] = c.TatDays,
                ["Days past TAT"] = c.LateDays is > 0 and var late ? Math.Round(late, 1) : null,
                ["NC rounds"] = c.People?.NcCount ?? 0,
                ["Desktop Assessor"] = c.People?.DesktopAssessorName ?? c.People?.DesktopAssessorId,
                ["Site / Remote Assessor"] = c.People?.SiteAssessorName ?? c.People?.SiteAssessorId,
            }).ToList();

    private static async Task<IReadOnlyList<IDictionary<string, object?>>> InvoicesAsync(ISqlExecutor db, string agencyId, ILogger log, CancellationToken ct)
    {
        IReadOnlyList<ExpenditureInvoices.Row> rows;
        try
        {
            rows = await db.QuerySqlAsync<ExpenditureInvoices.Row>(ExpenditureInvoices.ListSql, new { PartyId = agencyId.Trim() }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Invoices of {AgencyId} not read for the report (is migration 0098 applied?)", agencyId);
            return [];
        }
        return Invoice(rows);
    }

    public static IReadOnlyList<IDictionary<string, object?>> Invoice(IEnumerable<ExpenditureInvoices.Row> rows) =>
        rows.Select(r => ExpenditureInvoices.ToView(r, "", false)).Select(v => (IDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Month"] = v.MonthLabel,
            ["Invoice No"] = v.InvoiceNo,
            ["Invoice Date"] = DateTime.TryParseExact(v.InvoiceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            ["Invoice Amount"] = v.InvoiceAmount,
            ["Completed"] = v.PortalCompleted,
            ["Rejected"] = v.PortalRejected,
            ["Milestones"] = v.PortalMilestones,
            ["Cases"] = v.PortalCases,
            ["Portal Amount"] = v.PortalAmount,
            ["GST %"] = v.GstPercent,
            ["Portal Total"] = v.PortalTotal,
            ["Difference"] = v.Difference,
            ["Status"] = v.Status,
            ["Remarks"] = v.Remarks,
            ["Submitted On"] = v.SubmittedOn,
            ["Reviewed On"] = v.ReviewedOn,
        }).ToList();
}
