using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Masters;
using Counting = Zed.Portal.Features.PublicWebsite.PublicCounterCounting;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>One incentive a unit got.</summary>
/// <param name="Source"><see cref="Fa"/>, <see cref="Tu"/>, <see cref="Scheme"/> or <see cref="Reported"/>.</param>
/// <param name="Name">Null for the first two (the page has their names, Admin → Texts) and when none was reported.</param>
/// <param name="Level">A level's code; null when it is not tied to a level.</param>
/// <param name="Amount">Rupees; null when it is not recorded.</param>
public sealed record PublicIncentive(string Source, string? Name, string? Service, string? Level, DateTime? Date, decimal? Amount,
    string? Application, string? Approval, string? Certificate)
{
    public const string Fa = "fa", Tu = "tu", Scheme = "oth", Reported = "dep";

    /// <summary>What the "Incentive" filter compares.</summary>
    public string Choice => Name ?? Source;
}

/// <param name="Id">dbo.MsmeBasicInformation.Id: never the ZED ID or another number of the unit.</param>
/// <param name="State">LGD code.</param>
/// <param name="Certificates">Every certificate number of the unit.</param>
public sealed record PublicIncentiveUnit(int Id, string Name, string? State, string? StateName, string? District, string? Size, string? Gender, string? Udyam,
    IReadOnlySet<string> Certificates, IReadOnlyList<PublicIncentive> Incentives);

/// <summary>
/// 2027-01-02 (rule 101): the incentives given to ZED certified units, for the public page: the claims paid under the ZED scheme (Financial
/// Assistance, Technology Upgradation and every other scheme: the same rule as the public counters, so that the two pages agree) and what
/// states, departments and banks reported (dbo.ApiIncentives). Read together and kept for some minutes: a visitor's search never reads the
/// database.
/// </summary>
public sealed class PublicIncentiveData(IServiceScopeFactory scopes, ILogger<PublicIncentiveData> log)
{
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan KeptAfterError = TimeSpan.FromMinutes(1);

    private sealed record Snapshot(IReadOnlyList<PublicIncentiveUnit> Units, DateTime Until);

    private readonly SemaphoreSlim _reading = new(1, 1);
    private volatile Snapshot? _last;

    public sealed class ClaimRow
    {
        public string? Unit { get; init; }
        public string? SchemeCode { get; init; }
        public string? Level { get; init; }
        public DateTime? PaidOn { get; init; }
        public decimal? Amount { get; init; }
    }

    public sealed class ReportedRow
    {
        public string? UdyamNo { get; init; }
        public string? CertificateNo { get; init; }
        public string? ApplicationId { get; init; }
        public string? ApprovalId { get; init; }
        public string? ServiceName { get; init; }
        public string? IncentiveName { get; init; }
        public DateTime? DisbursedDate { get; init; }
        public decimal? DisbursedAmount { get; init; }
    }

    public sealed class UnitRow
    {
        public string? Unit { get; init; }
        public string? ZedId { get; init; }
        public int Id { get; init; }
        public string? Name { get; init; }
        public string? PlantUnit { get; init; }
        public int? PlantCode { get; init; }
        public string? PlantState { get; init; }
        public int? OwnCode { get; init; }
        public string? OwnState { get; init; }
        public string? PlantDistrict { get; init; }
        public string? OwnDistrict { get; init; }
        public string? Size { get; init; }
        public string? Gender { get; init; }
        public string? Udyam { get; init; }
    }

    public sealed class CertificateRow
    {
        public string? Unit { get; init; }
        public string? Level { get; init; }
        public string? DaCertificateNo { get; init; }
        public string? SaCertificateNo { get; init; }
    }

    /// <summary>Every claim paid on the main portal: Financial Assistance, the direct Technology Upgradation and the Admin's schemes.</summary>
    internal static readonly string ClaimsSql =
        $"SELECT {Counting.UnitOf("F.ZedId")} AS Unit, LTRIM(RTRIM(F.SchemeCode)) AS SchemeCode, ISNULL(F.SchemeLevel, F.CertificationType) AS Level, " +
        $"F.ApproverDateOfReceiptOfPayment AS PaidOn, {Counting.ClaimAmount} AS Amount FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE {Counting.ClaimPaid};";

    /// <summary>The Technology Upgradation the consultant recommended (ZED_CONSULTANT).</summary>
    internal static readonly string RecommendedTuSql =
        $"SELECT {Counting.UnitOf("F.ZedId")} AS Unit, F.CertificationType AS Level, F.ApproverDateOfReceiptOfPayment AS PaidOn, {Counting.TuAmount} AS Amount " +
        $"FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE {Counting.TuPaid};";

    /// <summary>Reported as given: with a date or an amount. One that is only applied for or approved is not an incentive given.</summary>
    internal const string ReportedSql =
        "SELECT DISTINCT LTRIM(RTRIM(A.UdyamNo)) AS UdyamNo, LTRIM(RTRIM(A.Certificateno)) AS CertificateNo, LTRIM(RTRIM(A.ApplicationId)) AS ApplicationId, " +
        "LTRIM(RTRIM(A.ApprovalId)) AS ApprovalId, LTRIM(RTRIM(A.ServiceName)) AS ServiceName, LTRIM(RTRIM(A.IncentiveName)) AS IncentiveName, " +
        "CAST(A.DisbursedDate AS date) AS DisbursedDate, A.DisbursedAmount FROM dbo.ApiIncentives A WITH (NOLOCK) " +
        "WHERE ISNULL(A.UdyamNo, '') <> '' AND (A.DisbursedDate IS NOT NULL OR A.DisbursedAmount > 0);";

    /// <summary>#J: the units of the claims, and of the Udyam numbers reported.</summary>
    private static readonly string Wanted =
        "SET NOCOUNT ON; SELECT DISTINCT J.Unit INTO #J FROM (SELECT Unit FROM OPENJSON(@Units) WITH (Unit varchar(50) '$') UNION ALL " +
        $"SELECT {Counting.UnitOf("B.ZedId")} FROM OPENJSON(@Udyams) WITH (Udyam varchar(50) '$') N INNER JOIN dbo.MsmeBasicInformation B WITH (NOLOCK) ON B.UdyogAadharNo = N.Udyam) J " +
        "WHERE J.Unit <> ''; CREATE CLUSTERED INDEX IX_J ON #J (Unit); ";

    /// <summary>A record of the unit: its own, and those kept at a renewal ("{unit}_R_…") or a rejection ("{unit}_D_…").</summary>
    private static string OfUnit(string table, string columns) =>
        $"SELECT J.Unit, {columns} FROM #J J INNER JOIN {table} X WITH (NOLOCK) ON X.ZedId = J.Unit{{0}} UNION ALL " +
        $"SELECT J.Unit, {columns} FROM #J J INNER JOIN {table} X WITH (NOLOCK) ON X.ZedId LIKE J.Unit + '[_][DR][_]%'{{0}}";

    internal static readonly string UnitsSql = Wanted + string.Format(CultureInfo.InvariantCulture, OfUnit("dbo.Msme",
        "X.ZedId, B.Id, X.EnterpriseName AS Name, X.PUnitName AS PlantUnit, X.PStateId AS PlantCode, X.PStateName AS PlantState, X.StateId AS OwnCode, X.StateName AS OwnState, " +
        "X.PDistrictName AS PlantDistrict, X.DistrictName AS OwnDistrict, COALESCE(NULLIF(X.EnterpriseType, ''), X.EnterpriseTypee) AS Size, B.Gender, B.UdyogAadharNo AS Udyam"),
        " INNER JOIN dbo.MsmeBasicInformation B WITH (NOLOCK) ON B.ZedId = X.ZedId") + ";";

    internal static readonly string CertificatesSql = Wanted + string.Format(CultureInfo.InvariantCulture, OfUnit("dbo.MsmeCertifications",
        "X.Certification AS Level, X.DaCertificateNo, X.SaCertificateNo"), " AND (X.DaCertificateNo <> '' OR X.SaCertificateNo <> '')") + ";";

    /// <summary>The units with their incentives. While they are read again, the visitors get those read before.</summary>
    public async Task<IReadOnlyList<PublicIncentiveUnit>> UnitsAsync(CancellationToken ct)
    {
        if (_last is { } fresh && fresh.Until > DateTime.UtcNow) return fresh.Units;
        if (_last is { } before)
        {
            if (!await _reading.WaitAsync(0, ct)) return before.Units;
        }
        else await _reading.WaitAsync(ct);
        try
        {
            if (_last is { } now && now.Until > DateTime.UtcNow) return now.Units;
            // Not the visitor's own token: one who leaves does not stop what the others wait for.
            var (units, complete) = await ReadAsync(CancellationToken.None);
            if (!complete && _last is { } kept) units = kept.Units;
            _last = new Snapshot(units, DateTime.UtcNow + (complete ? Kept : KeptAfterError));
            return units;
        }
        catch (DbException ex) when (_last is not null)
        {
            log.LogWarning(ex, "Public incentives: not readable now; those read before stay");
            _last = _last with { Until = DateTime.UtcNow + KeptAfterError };
            return _last.Units;
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task<(IReadOnlyList<PublicIncentiveUnit> Units, bool Complete)> ReadAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlExecutor>();
        var claims = await db.QuerySqlAsync<ClaimRow>(ClaimsSql, null, ct);
        var reported = await db.QuerySqlAsync<ReportedRow>(ReportedSql, null, ct);
        var recommended = await RecommendedAsync(scope.ServiceProvider, ct);
        var all = claims.Concat(recommended ?? []).ToList();

        var args = new DynamicParameters();
        args.Add("Units", JsonSerializer.Serialize(all.Select(c => c.Unit).OfType<string>().Distinct()));
        args.Add("Udyams", JsonSerializer.Serialize(reported.Select(r => r.UdyamNo).OfType<string>().Distinct()));
        var units = await db.QuerySqlAsync<UnitRow>(UnitsSql, args, ct);
        var certificates = await db.QuerySqlAsync<CertificateRow>(CertificatesSql, args, ct);

        var schemes = (await scope.ServiceProvider.GetRequiredService<SchemeStore>().AllAsync(ct)).GroupBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Clean(g.First().Card.Title) ?? Clean(g.First().Name) ?? g.Key, StringComparer.OrdinalIgnoreCase);
        var result = Build(claims, recommended ?? [], reported, units, certificates, schemes);
        log.LogInformation("Public incentives read: {Units} units, {Incentives} incentives", result.Count, result.Sum(u => u.Incentives.Count));
        return (result, recommended is not null);
    }

    /// <summary>Null when the consultancy database could not be read: the others are shown without it.</summary>
    private async Task<IReadOnlyList<ClaimRow>?> RecommendedAsync(IServiceProvider services, CancellationToken ct)
    {
        if (SystemDatabases.Open(services, PortalSystem.Consultancy) is not { } db)
        {
            log.LogWarning("Public incentives: the consultancy database is not configured");
            return [];
        }
        try
        {
            return await db.QuerySqlAsync<ClaimRow>(RecommendedTuSql, null, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Public incentives: the consultancy database could not be read");
            return null;
        }
    }

    /// <param name="schemes">Scheme code → its name.</param>
    public static IReadOnlyList<PublicIncentiveUnit> Build(IReadOnlyList<ClaimRow> claims, IReadOnlyList<ClaimRow> recommended, IReadOnlyList<ReportedRow> reported,
        IReadOnlyList<UnitRow> units, IReadOnlyList<CertificateRow> certificates, IReadOnlyDictionary<string, string> schemes)
    {
        // The unit's own record, not one kept at a renewal or a rejection.
        var byUnit = units.Where(u => !string.IsNullOrWhiteSpace(u.Unit)).GroupBy(u => u.Unit!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(u => string.Equals(u.ZedId?.Trim(), g.Key, StringComparison.OrdinalIgnoreCase)).ThenByDescending(u => u.Id).First())
            .Where(u => !Counting.TestUdyam.Contains(Clean(u.Udyam), StringComparer.OrdinalIgnoreCase))
            .ToDictionary(u => u.Unit!, StringComparer.OrdinalIgnoreCase);
        var numbers = certificates.Where(c => c.Unit is not null).SelectMany(c => new[] { c.SaCertificateNo, c.DaCertificateNo }.Select(Clean).OfType<string>()
            .Select(no => (Unit: c.Unit!, Level: LevelRegistry.Canonical(c.Level), No: no))).ToLookup(c => c.Unit, StringComparer.OrdinalIgnoreCase);
        var byUdyam = byUnit.Values.Where(u => Clean(u.Udyam) is not null).ToLookup(u => Clean(u.Udyam)!, StringComparer.OrdinalIgnoreCase);

        string? NumberOf(string unit, string? level) => level is null ? null : numbers[unit].FirstOrDefault(n => n.Level == level).No;
        (string Unit, PublicIncentive Incentive) Claim(ClaimRow c, string source, string? name)
        {
            var level = LevelRegistry.Canonical(c.Level);
            return (c.Unit!, new PublicIncentive(source, name, null, level, c.PaidOn?.Date, Money(c.Amount), null, null, NumberOf(c.Unit!, level)));
        }
        IEnumerable<(string Unit, PublicIncentive Incentive)> Reported(ReportedRow r)
        {
            var certificate = Clean(r.CertificateNo);
            bool Has(UnitRow u) => numbers[u.Unit!].Any(n => Same(n.No, certificate));
            // Two units may have one Udyam number: the one with the certificate reported.
            if (byUdyam[r.UdyamNo ?? ""].OrderByDescending(Has).ThenByDescending(u => u.Id).FirstOrDefault() is not { } unit) yield break;
            var name = Spaces(r.IncentiveName);
            var service = Spaces(r.ServiceName);
            yield return (unit.Unit!, new PublicIncentive(PublicIncentive.Reported, name ?? service, name is null ? null : service,
                numbers[unit.Unit!].FirstOrDefault(n => Same(n.No, certificate)).Level, r.DisbursedDate?.Date, Money(r.DisbursedAmount), Clean(r.ApplicationId), Clean(r.ApprovalId), certificate));
        }

        var given = claims.Where(c => c.Unit is not null).Select(c => PublicCounterCatalogue.OfScheme(c.SchemeCode) switch
            {
                PublicCounterCatalogue.Fa => Claim(c, PublicIncentive.Fa, null),
                PublicCounterCatalogue.Tu => Claim(c, PublicIncentive.Tu, null),
                _ => Claim(c, PublicIncentive.Scheme, schemes.GetValueOrDefault(c.SchemeCode!) ?? c.SchemeCode),
            })
            .Concat(recommended.Where(c => c.Unit is not null).Select(c => Claim(c, PublicIncentive.Tu, null)))
            .Concat(reported.SelectMany(Reported));
        // Only units that were certified: a claim at a level, or a certificate of the unit.
        return [.. given.GroupBy(x => x.Unit, x => x.Incentive, StringComparer.OrdinalIgnoreCase)
            .Where(g => byUnit.ContainsKey(g.Key)).Select(g => (Row: byUnit[g.Key], Incentives: g.Where(i => i.Level is not null || numbers[g.Key].Any()).ToList()))
            .Where(x => x.Incentives.Count > 0).Select(x => UnitOf(x.Row, numbers[x.Row.Unit!].Select(n => n.No).ToHashSet(StringComparer.OrdinalIgnoreCase), x.Incentives))
            .Where(u => u.Name.Length > 0).OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Id)];
    }

    private static PublicIncentiveUnit UnitOf(UnitRow u, IReadOnlySet<string> certificates, List<PublicIncentive> incentives)
    {
        // The plant's state and district, else the unit's own; never the state of one with the district of the other.
        var plant = Counting.StateCode(u.PlantCode, u.PlantState);
        var state = plant ?? Counting.StateCode(u.OwnCode, u.OwnState);
        // A state switched off in the masters keeps its name here.
        var stateName = StateMaster.NameOf(state) ?? StateMaster.BuiltIn.FirstOrDefault(s => s.Code == state)?.Name;
        return new PublicIncentiveUnit(u.Id, Spaces(u.Name) ?? Spaces(u.PlantUnit) ?? "", state, stateName is { } name ? Proper(name) : null,
            Spaces(plant is not null ? u.PlantDistrict : u.OwnDistrict) is { } district ? Proper(district) : null,
            Clean(u.Size) is { } size ? Proper(size) : null, Clean(u.Gender) is { } gender ? Proper(gender) : null, Clean(u.Udyam), certificates, incentives);
    }

    private static decimal? Money(decimal? amount) => amount > 0 ? amount : null;
    private static string? Clean(string? v) => v?.Trim() is { Length: > 0 } s && s != "-" ? s : null;
    private static string? Spaces(string? v) => Clean(v) is { } s ? string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : null;
    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>"JAMMU AND KASHMIR" → "Jammu and Kashmir"; a text with small letters stays as it is.</summary>
    private static string Proper(string text)
    {
        if (text.Any(char.IsLower)) return text;
        var words = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()).Split(' ');
        for (var i = 1; i < words.Length; i++)
            if (words[i] is "And" or "Of" or "The") words[i] = words[i].ToLowerInvariant();
        return string.Join(' ', words);
    }
}
