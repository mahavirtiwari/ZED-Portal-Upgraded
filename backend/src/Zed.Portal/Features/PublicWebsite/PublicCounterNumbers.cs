using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Staff.Masters;
using static Zed.Portal.Features.PublicWebsite.PublicCounterCatalogue;

namespace Zed.Portal.Features.PublicWebsite;

/// <summary>One number: a counter or benefit in one state. Units for the counters, rupees for the benefits.</summary>
/// <param name="Source">The database it was counted in (<see cref="PublicCounterCounting.Main"/> ...).</param>
/// <param name="State">The state's LGD code; "" when the unit's state is not recorded.</param>
/// <param name="Other">Units that are neither manufacturing nor services on record: only in the total.</param>
public sealed record CounterCell(string Source, string Key, string State, decimal Manufacturing, decimal Services, decimal Other)
{
    public decimal Total => Manufacturing + Services + Other;
}

/// <summary>
/// The numbers as last counted, kept in dbo.V4Settings (<see cref="Key"/>): the public page answers from them, never by counting.
/// </summary>
/// <param name="Sources">When each database was last counted; one that could not be read keeps its earlier numbers and time.</param>
public sealed record PublicCounterNumbers(IReadOnlyDictionary<string, DateTime> Sources, IReadOnlyList<CounterCell> Cells)
{
    public const string Key = "PublicCounters.Numbers";

    /// <summary>The oldest of the counts, so the page never says its numbers are newer than they are.</summary>
    public DateTime At => Sources.Count == 0 ? default : Sources.Values.Min();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Compact: [source, key, state, manufacturing, services, other] per row.</summary>
    public string Serialize() => JsonSerializer.Serialize(new
    {
        sources = Sources,
        rows = Cells.Select(c => new object[] { c.Source, c.Key, c.State, c.Manufacturing, c.Services, c.Other }),
    }, Json);

    /// <summary>Null when nothing was counted yet (or the value is not readable).</summary>
    public static PublicCounterNumbers? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            using var doc = JsonDocument.Parse(value);
            var sources = doc.RootElement.GetProperty("sources").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDateTime());
            var cells = doc.RootElement.GetProperty("rows").EnumerateArray().Select(r => new CounterCell(
                r[0].GetString()!, r[1].GetString()!, r[2].GetString()!, r[3].GetDecimal(), r[4].GetDecimal(), r[5].GetDecimal())).ToList();
            return sources.Count == 0 ? null : new(sources, cells);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public static async Task<PublicCounterNumbers?> ReadAsync(IPortalSettings settings, CancellationToken ct) => Parse(await settings.GetAsync(Key, ct));
}

/// <summary>
/// 2027-01-02 (rule 108): counts the public numbers, one statement per database that groups there (about 11 lakh units are never
/// loaded here). The rules, as the user decided them:
/// <list type="bullet">
/// <item>Registered: every registered unit (each takes the pledge when it registers), without the old counters' three test units.</item>
/// <item>Certified: a unit counts once at every level it has a certificate of, so a Gold unit that first took Bronze is in both, and a
/// unit being renewed (its certificate kept as "{ZedId}_R_{Id}") stays counted. The certificate rule is the MIS one
/// (MisMeasures.Certified): status 16, or 6 with a certificate; rejected copies ("_D") never.</item>
/// <item>Fee subsidies: the real fee less what the unit paid (the state's share with it), as the Financial dashboard.</item>
/// <item>Joining reward: the reward used in a fee. Every other benefit: only when its money is paid.</item>
/// </list>
/// A unit's state is its plant's, else its own; its type is its NIC sector's (Master → Sectors), else its Udyam activity
/// (UserSectorActivity.UnitCategory).
/// </summary>
public sealed partial class PublicCounterCounting(IServiceProvider services, IPortalSettings settings, ILogger<PublicCounterCounting> log)
{
    public const string Main = "main";
    public const string Consultancy = "consultancy";
    public const string Surveillance = "surveillance";

    public sealed class Row
    {
        public string? Key { get; init; }
        public int? PlantCode { get; init; }
        public string? PlantName { get; init; }
        public int? OwnCode { get; init; }
        public string? OwnName { get; init; }
        public string? Kind { get; init; }
        public long Units { get; init; }
        public decimal Amount { get; init; }
    }

    /// <summary>The unit of a record: "ZED1", "ZED1_R_44" and "ZED1_D_75" are ZED1.</summary>
    internal static string UnitOf(string column) => $"LEFT(LTRIM(RTRIM({column})), CHARINDEX('_', LTRIM(RTRIM({column})) + '_') - 1)";

    /// <summary>The old counters' three test units.</summary>
    internal static readonly IReadOnlyList<string> TestUdyam = ["UDYAM-GJ-01-0013310", "UDYAM-MH-23-0006117", "UDYAM-UP-29-0003915"];

    /// <summary>A claim paid on the main portal (dbo.FinancialAssistance F) and its amount; also what the public page of the incentives lists (rule 101).</summary>
    internal const string ClaimPaid = "ISNULL(F.ZedId, '') <> '' AND (F.SchemeCode IS NOT NULL OR F.CertificationType IN ('Bronze', 'Silver', 'Gold')) " +
        "AND (F.VerificationStatus = 6 OR F.SchemeStatus = 'Paid') AND ISNULL(F.SchemeStatus, '') <> 'Rejected'";

    internal const string ClaimAmount =
        "CAST(CASE WHEN F.ApproverAmount > 0 THEN F.ApproverAmount ELSE COALESCE(F.ApprovedAmount, TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), 0) END AS decimal(18, 2))";

    /// <summary>A Technology Upgradation the consultant recommended, paid (ZED_CONSULTANT.dbo.FinancialAssistance F), and its amount.</summary>
    internal const string TuPaid = "ISNULL(F.ZedId, '') <> '' AND F.VerificationStatus = 6";

    internal const string TuAmount = "CAST(CASE WHEN F.ApproverAmount > 0 THEN F.ApproverAmount " +
        "ELSE COALESCE(TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), F.TotalPaidAfterQc, 0) END AS decimal(18, 2))";

    private const string Columns = "U.PlantCode, U.PlantName, U.OwnCode, U.OwnName, U.Kind";

    /// <summary>#Test: the test units the old counters left out; #U: one row per unit with its state and type.</summary>
    private static readonly string UnitsSql =
        "SET NOCOUNT ON; " +
        $"SELECT DISTINCT {UnitOf("B.ZedId")} AS Unit INTO #Test FROM dbo.MsmeBasicInformation B WITH (NOLOCK) WHERE B.ZedId IS NOT NULL " +
        $"AND B.UdyogAadharNo IN ('{string.Join("', '", TestUdyam)}'); " +
        "SELECT X.Unit, MAX(X.PlantCode) AS PlantCode, MAX(X.PlantName) AS PlantName, MAX(X.OwnCode) AS OwnCode, MAX(X.OwnName) AS OwnName, MAX(X.Kind) AS Kind INTO #U FROM (" +
        $"SELECT {UnitOf("M.ZedId")} AS Unit, NULLIF(M.PStateId, 0) AS PlantCode, NULLIF(UPPER(LTRIM(RTRIM(M.PStateName))), '') AS PlantName, " +
        "NULLIF(M.StateId, 0) AS OwnCode, NULLIF(UPPER(LTRIM(RTRIM(M.StateName))), '') AS OwnName, " +
        "CASE WHEN S.SectorType IS NOT NULL THEN S.SectorType WHEN NULLIF(LTRIM(RTRIM(M.Activity)), '') IS NULL THEN NULL " +
        "WHEN LTRIM(M.Activity) LIKE 'Manuf%' THEN 'Manufacturing' ELSE 'Services' END AS Kind " +
        "FROM dbo.Msme M WITH (NOLOCK) LEFT JOIN (SELECT LTRIM(RTRIM(SectorCode)) AS Code, MIN(SectorType) AS SectorType FROM dbo.Sectors " +
        "WHERE SectorType IN ('Manufacturing', 'Services') GROUP BY LTRIM(RTRIM(SectorCode))) S ON S.Code = LEFT(LTRIM(M.TwoDigitActivity), 2) " +
        "WHERE M.ZedId IS NOT NULL) X WHERE NOT EXISTS (SELECT 1 FROM #Test T WHERE T.Unit = X.Unit) GROUP BY X.Unit; " +
        "CREATE CLUSTERED INDEX IX_U ON #U (Unit); ";

    /// <summary>One row per state and type of <paramref name="rows"/> (columns Unit, [Key], Amount); a unit not in dbo.Msme has no state.</summary>
    private static string Grouped(string key, string rows) =>
        $"SELECT CAST({key} AS varchar(120)) AS [Key], {Columns}, COUNT_BIG(*) AS Units, CAST(SUM(R.Amount) AS decimal(18, 2)) AS Amount FROM ({rows}) R " +
        "LEFT JOIN #U U ON U.Unit = R.Unit WHERE NOT EXISTS (SELECT 1 FROM #Test T WHERE T.Unit = R.Unit) " +
        $"GROUP BY {(key.StartsWith('\'') ? "" : key + ", ")}{Columns}";

    /// <summary>A fee payment's subsidy: the fee (after the joining reward) less what the unit paid; never less than the state's share.</summary>
    private static string FeeRows(bool stateShare)
    {
        const string fee = "CASE WHEN P.UseCoupon = 'Yes' AND P.TotalAfterCoupon IS NOT NULL THEN P.TotalAfterCoupon ELSE ISNULL(P.Total, 0) END";
        const string paid = "CASE WHEN P.ApplicantContributionAfterSubsidy > 0 THEN P.ApplicantContributionAfterSubsidy ELSE 0 END";
        var state = stateShare ? "CASE WHEN P.StateContributionAfterSubsidy > 0 THEN P.StateContributionAfterSubsidy ELSE 0 END" : "0";
        return $"SELECT F.Unit, CASE WHEN F.Fee - F.Paid > F.StateShare THEN F.Fee - F.Paid ELSE F.StateShare END AS Amount FROM (SELECT {UnitOf("P.ZedId")} AS Unit, " +
            $"CAST({fee} AS decimal(18, 2)) AS Fee, CAST({paid} AS decimal(18, 2)) AS Paid, CAST({state} AS decimal(18, 2)) AS StateShare " +
            "FROM dbo.MsmePaymentInfo P WITH (NOLOCK) WHERE ISNULL(P.ZedId, '') <> '') F";
    }

    /// <summary>The joining reward used in a fee (the rule of Incentives/Applicant/BenefitPayments).</summary>
    private static readonly string RewardRows =
        $"SELECT {UnitOf("P.ZedId")} AS Unit, CAST(ISNULL(P.Coupon, 0) AS decimal(18, 2)) AS Amount FROM dbo.MsmePaymentInfo P WITH (NOLOCK) " +
        "WHERE ISNULL(P.ZedId, '') <> '' AND P.UseCoupon = 'Yes' AND ISNULL(P.TransactionStatus, 0) <> 2";

    /// <summary>The fee subsidies and the joining reward of a portal's own database.</summary>
    private static string FeesSql(string key, bool stateShare) =>
        Grouped($"'{key}'", FeeRows(stateShare)) + " UNION ALL " + Grouped($"'{JoiningReward}'", RewardRows);

    public static readonly string MainSql = UnitsSql +
        $"SELECT CAST('{Registered}' AS varchar(120)) AS [Key], {Columns}, COUNT_BIG(*) AS Units, CAST(0 AS decimal(18, 2)) AS Amount FROM #U U " +
        $"WHERE U.Unit IN (SELECT {UnitOf("B.ZedId")} FROM dbo.MsmeBasicInformation B WITH (NOLOCK) WHERE B.ZedId IS NOT NULL) GROUP BY {Columns} UNION ALL " +
        Grouped("R.Level", $"SELECT DISTINCT {UnitOf("C.ZedId")} AS Unit, 'level:' + REPLACE(LTRIM(RTRIM(C.Certification)), '-', '') AS Level, 0 AS Amount " +
            "FROM dbo.MsmeCertifications C WITH (NOLOCK) WHERE ISNULL(C.Certification, '') <> '' AND C.ZedId NOT LIKE '%[_]D%' AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND " +
            "(NULLIF(LTRIM(RTRIM(C.DaCertificateNo)), '') IS NOT NULL OR ISNULL(C.CertificationPhase, 'PENDING') NOT IN ('PENDING', 'REJECTED'))))") + " UNION ALL " +
        FeesSql(FeeCertification, true) + " UNION ALL " +
        Grouped("R.Scheme", $"SELECT {UnitOf("F.ZedId")} AS Unit, 'claim:' + UPPER(LTRIM(RTRIM(ISNULL(F.SchemeCode, '')))) AS Scheme, " +
            $"{ClaimAmount} AS Amount FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE {ClaimPaid}") + ";";

    public static readonly string ConsultancySql = UnitsSql + FeesSql(FeeHandholding, true) + " UNION ALL " +
        Grouped($"'{Tu}'", $"SELECT {UnitOf("F.ZedId")} AS Unit, {TuAmount} AS Amount FROM dbo.FinancialAssistance F WITH (NOLOCK) WHERE {TuPaid}") + ";";

    /// <summary>ZED_SURVEILLANCE has no state share.</summary>
    public static readonly string SurveillanceSql = UnitsSql + FeesSql(FeeSurveillance, false) + ";";

    /// <summary>
    /// Counts the three databases and keeps the numbers. One that cannot be read keeps what was counted before. Null (and nothing kept)
    /// when none could be read.
    /// </summary>
    public async Task<PublicCounterNumbers?> CountAsync(CancellationToken ct)
    {
        var before = await PublicCounterNumbers.ReadAsync(settings, ct);
        var sources = new Dictionary<string, DateTime>();
        var cells = new List<CounterCell>();
        var read = 0;
        foreach (var (source, system, sql) in new[] { (Main, PortalSystem.Main, MainSql), (Consultancy, PortalSystem.Consultancy, ConsultancySql), (Surveillance, PortalSystem.Surveillance, SurveillanceSql) })
        {
            if (await ReadAsync(source, system, sql, ct) is { } counted)
            {
                sources[source] = DateTime.Now;
                cells.AddRange(counted);
                read++;
            }
            else if (before?.Sources.TryGetValue(source, out var at) == true)
            {
                sources[source] = at;
                cells.AddRange(before.Cells.Where(c => c.Source == source));
            }
        }
        if (read == 0) return null;
        var numbers = new PublicCounterNumbers(sources, cells);
        await settings.SetAsync(PublicCounterNumbers.Key, numbers.Serialize(), "SYSTEM", ct);
        log.LogInformation("Public counters counted: {Read} of 3 databases, {Cells} numbers", read, cells.Count);
        return numbers;
    }

    private async Task<IReadOnlyList<CounterCell>?> ReadAsync(string source, PortalSystem system, string sql, CancellationToken ct)
    {
        if (SystemDatabases.Open(services, system) is not { } db)
        {
            log.LogWarning("Public counters: the {Source} database is not configured", source);
            return null;
        }
        try
        {
            return Cells(source, await db.QuerySqlAsync<Row>(sql, null, ct));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Public counters: the {Source} database could not be read; its earlier numbers stay", source);
            return null;
        }
    }

    /// <summary>The database's rows as one number per counter and state. A level or key the page does not have is left out.</summary>
    public static IReadOnlyList<CounterCell> Cells(string source, IEnumerable<Row> rows) =>
        [.. rows.Select(r => (Key: KeyOf(r.Key), State: StateOf(r), r.Kind, Value: IsUnits(r.Key) ? r.Units : Math.Max(0, r.Amount)))
            .Where(r => r.Key is not null && r.Value > 0)
            .GroupBy(r => (r.Key, r.State))
            .Select(g => new CounterCell(source, g.Key.Key!, g.Key.State, Of(g, "Manufacturing"), Of(g, "Services"),
                g.Where(r => r.Kind is not ("Manufacturing" or "Services")).Sum(r => r.Value)))
            .OrderBy(c => c.Key, StringComparer.Ordinal).ThenBy(c => c.State, StringComparer.Ordinal)];

    private static decimal Of(IEnumerable<(string? Key, string State, string? Kind, decimal Value)> rows, string kind) => rows.Where(r => r.Kind == kind).Sum(r => r.Value);

    private static bool IsUnits(string? key) => key == Registered || key?.StartsWith("level:", StringComparison.Ordinal) == true;

    private static string? KeyOf(string? key) => key is null ? null
        : key.StartsWith("level:", StringComparison.Ordinal) ? OfLevel(key[6..])
        : key.StartsWith("claim:", StringComparison.Ordinal) ? OfScheme(key[6..])
        : key;

    /// <summary>The LGD code of the plant's state, else of the unit's own; "" when none is recorded.</summary>
    internal static string StateOf(Row r) => StateCode(r.PlantCode, r.PlantName) ?? StateCode(r.OwnCode, r.OwnName) ?? "";

    private static readonly IReadOnlyDictionary<string, string> CodeByName = NamesToCodes();

    /// <summary>A state's LGD code from the code or the name on record: the two territories merged in 2020 are the merged one.</summary>
    internal static string? StateCode(int? code, string? name)
    {
        if (code is 25 or 26) return StateMaster.MergedTerritoryCode;
        if (code?.ToString(CultureInfo.InvariantCulture) is { } c && StateMaster.BuiltIn.Any(s => s.Code == c)) return c;
        return name is not null && CodeByName.TryGetValue(Plain(name), out var found) ? found : null;
    }

    /// <summary>"The Dadra &amp; Nagar Haveli" and "DADRA AND NAGAR HAVELI" are one name.</summary>
    private static string Plain(string name)
    {
        var s = Spaces().Replace(name.ToUpperInvariant().Replace("&", " AND "), " ").Trim();
        return s.StartsWith("THE ", StringComparison.Ordinal) ? s[4..] : s;
    }

    private static Dictionary<string, string> NamesToCodes()
    {
        var map = StateMaster.BuiltIn.ToDictionary(s => Plain(s.Name), s => s.Code);
        foreach (var former in StateMaster.FormerNames) map[Plain(former)] = StateMaster.MergedTerritoryCode;
        foreach (var (name, code) in new[] { ("ORISSA", "21"), ("PONDICHERRY", "34"), ("UTTARANCHAL", "5"), ("NEW DELHI", "7"), ("NCT OF DELHI", "7"), ("ANDAMAN AND NICOBAR", "35"), ("TAMILNADU", "33") })
            map[name] = code;
        return map;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
