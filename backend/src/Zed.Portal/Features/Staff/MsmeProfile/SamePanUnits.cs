using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;
using Zed.Portal.Features.Staff.Tat;

namespace Zed.Portal.Features.Staff.MsmeProfile;

/// <summary>
/// 2026-11-22 (the product owner: "show the number of units registered in the same PAN with a clickable ... in case of master
/// admin and operation admin in pop-up also show ZED ID, current status and which one is duplicate"): the count of the other
/// units of a unit's PAN for a list (Monitoring), and, for the Master Admin and its operation admins, each unit's ZED ID, its
/// current status and whether it is a duplicate. A duplicate is the old portal's rule (SP_MSME_DUPLICATE_UDYAM_PADDRESS_COUNTS_UPDATE,
/// Msme.SameUdyamAddress): the same Udyam registration and the same plant address as the unit. Read-only.
/// </summary>
public static class SamePanUnits
{
    /// <summary>Per unit of the list: how many other ZED units are registered with its PAN (units without a PAN are left out).</summary>
    public const string CountsSql =
        "SELECT LTRIM(RTRIM(b.ZedId)) AS ZedId, " +
        "(SELECT COUNT(DISTINCT o.ZedId) FROM dbo.MsmeBasicInformation o WHERE LTRIM(RTRIM(o.PanNo)) = LTRIM(RTRIM(b.PanNo)) AND o.ZedId <> b.ZedId) AS Others " +
        "FROM dbo.MsmeBasicInformation b WHERE b.ZedId IN @Ids AND NULLIF(LTRIM(RTRIM(b.PanNo)), '') IS NOT NULL;";

    /// <summary>The latest assessment row of each unit (not a rejected copy), for its current status.</summary>
    public const string StatusSql =
        "SELECT LTRIM(RTRIM(C.ZedId)) AS ZedId, C.Certification, C.CertificationStatus, C.Id FROM dbo.MsmeCertifications C " +
        "WHERE C.ZedId IN @Ids AND CHARINDEX('_', C.ZedId) = 0;";

    /// <summary>
    /// 2026-12-10 (the user: "In the consultancy login, duplicate cases like in assessment is not being shown ... Please keep. Provision
    /// for the same"): Handholding counts and lists the units of a PAN in the main database's registrations (<see cref="MainMaster"/>,
    /// same server, as the contact person is read), so a Consultant Organisation and the Master Admin see the number the main portal
    /// shows for the same unit. Handholding's own MsmeBasicInformation only holds the units moved there once certified.
    /// </summary>
    public const string MainMaster = Zed.Portal.Features.Msme.RegistrationContactPerson.MainMaster;

    /// <summary>"dbo" on main; the main database (<see cref="MainMaster"/>) on Handholding; Surveillance keeps its own tables.</summary>
    public static string MasterFor(PortalSystem system) => system == PortalSystem.Consultancy ? MainMaster : "dbo";

    /// <summary>An SQL of these tables read in <paramref name="master"/> ("dbo": as written).</summary>
    public static string In(string sql, string master) => master == "dbo" ? sql
        : sql.Replace("dbo.MsmeBasicInformation", master + ".MsmeBasicInformation", StringComparison.Ordinal)
             .Replace("dbo.MsmeCertifications", master + ".MsmeCertifications", StringComparison.Ordinal)
             .Replace("dbo.Msme ", master + ".Msme ", StringComparison.Ordinal);

    /// <summary>Handholding's paid milestone waiting for a Consultant Organisation (the Master Admin's Allot Consultancy rows), which
    /// the TAT catalogue does not time.</summary>
    public const int HandholdingPaid = 6;

    public const string HandholdingPaidName = "Milestone paid, waiting for a consultant organisation";

    public sealed record CountRow(string? ZedId, int Others);

    /// <remarks>2026-11-30 (zedv3: the profile's same-PAN panel answered 500): Id is MsmeCertifications.Id, an int; as a long
    /// Dapper found no matching constructor and threw (not a DbException). RowMappingDbTests reads it on a real database.</remarks>
    public sealed record StatusRow(string? ZedId, string? Certification, int? CertificationStatus, int Id);

    /// <summary>Other units of the same PAN by (base) ZED ID; empty when not readable (the list still loads).</summary>
    /// <param name="master">"dbo", or <see cref="MainMaster"/> from Handholding (<see cref="MasterFor"/>).</param>
    public static async Task<IReadOnlyDictionary<string, int>> CountsAsync(ISqlExecutor db, IEnumerable<string?> zedIds, ILogger log, CancellationToken ct,
        string master = "dbo")
    {
        var sql = In(CountsSql, master);
        var ids = zedIds.Where(z => !string.IsNullOrWhiteSpace(z)).Select(z => AssessmentInput.BaseZedId(z!.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // A few hundred ids per query (SQL Server allows 2100 parameters).
            foreach (var chunk in ids.Chunk(500))
                foreach (var r in await db.QuerySqlAsync<CountRow>(sql, new { Ids = chunk }, ct))
                    if (r.ZedId is { Length: > 0 } z) result[z] = Math.Max(result.GetValueOrDefault(z), r.Others);
            return result;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Same-PAN counts not read");
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>"Silver · Desktop assessment in progress" (the TAT page's status names); "Registered" without an assessment row.</summary>
    /// <param name="names">Main (2026-12-08, STATUS-NAMESv2): the status names by the case's flow; null: TatCatalog's (the other portals).</param>
    /// <param name="master">2026-12-10: the database whose MsmeCertifications are read ("dbo", or <see cref="MainMaster"/> for the
    /// certification of a Handholding unit, with <paramref name="system"/> Main).</param>
    /// <param name="unlisted">The name of a unit without a row; null: such a unit is left out of the answer.</param>
    public static async Task<IReadOnlyDictionary<string, string>> StatusesAsync(ISqlExecutor db, PortalSystem system, IReadOnlyCollection<string> zedIds,
        ILogger log, CancellationToken ct, CaseStatusNames.Namer? names = null, string master = "dbo", string? unlisted = "Registered")
    {
        // A ZED ID given twice is counted once (ToDictionary refused it, 2026-11-26).
        var ids = zedIds.Where(z => !string.IsNullOrWhiteSpace(z)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (unlisted is not null || names is not null)
            foreach (var z in ids) result[z] = names?.Name(0, null) ?? unlisted ?? "Registered";
        if (ids.Count == 0) return result;
        try
        {
            var flowOf = names is null ? null : await CaseFlowRows.LookupAsync(db, ids, log, ct);
            foreach (var g in (await db.QuerySqlAsync<StatusRow>(In(StatusSql, master), new { Ids = ids }, ct))
                         .Where(r => r.ZedId is { Length: > 0 }).GroupBy(r => r.ZedId!, StringComparer.OrdinalIgnoreCase))
            {
                var latest = g.OrderByDescending(r => r.Id).First();
                var code = latest.CertificationStatus?.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var name = code is null ? null
                    : names is not null && flowOf is not null ? names.Name(latest.CertificationStatus!.Value, flowOf(g.Key, latest.Certification))
                    : TatCatalog.Find(system, code)?.Name ?? (system == PortalSystem.Consultancy && latest.CertificationStatus == HandholdingPaid ? HandholdingPaidName : null);
                var level = LevelRegistry.NameOf(latest.Certification);
                result[g.Key] = string.Join(" · ", new[] { level, name ?? (code is null ? null : $"Status {code}") }.Where(s => !string.IsNullOrWhiteSpace(s)));
            }
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Current statuses of the same-PAN units not read");
        }
        return result;
    }

    /// <summary>The old portal's duplicate: the same Udyam registration and the same plant address (trimmed, any case).</summary>
    public static bool IsDuplicate(string? udyam, string? plantAddress, string? ofUdyam, string? ofPlantAddress) =>
        !string.IsNullOrWhiteSpace(udyam) && !string.IsNullOrWhiteSpace(plantAddress)
        && string.Equals(udyam.Trim(), ofUdyam?.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(Squash(plantAddress), Squash(ofPlantAddress), StringComparison.OrdinalIgnoreCase);

    private static string Squash(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
