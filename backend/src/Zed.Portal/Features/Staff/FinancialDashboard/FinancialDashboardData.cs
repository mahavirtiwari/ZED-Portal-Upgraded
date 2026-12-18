using System.Data.Common;
using Microsoft.Extensions.Caching.Memory;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Documents;
using Zed.Portal.Features.Incentives;
using Zed.Portal.Features.Staff.Neft;
using static Zed.Portal.Features.Staff.FinancialDashboard.FinancialDashboardSettings;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// One amount of the Financial dashboard: a fee payment (its subsidy), a reimbursement or incentive claim (sanctioned, paid, pending) or
/// an agency / consultant organisation payout (a counted case at its frozen rate).
/// </summary>
/// <param name="Module">The module key (<see cref="FinancialDashboardSettings"/>).</param>
/// <param name="Govt">A fee subsidy: the Government of India's share (fee − what the unit paid − the state's share), never below 0.</param>
/// <param name="StateShare">A fee subsidy: the state government's share.</param>
/// <param name="IsSanctioned">A claim: approved (or paid); a payout: counted; a fee: always.</param>
/// <param name="SanctionedAmount">A claim: the approved amount; a payout: the rate.</param>
/// <param name="StatusPaid">Marked paid / reimbursed (a payout: its month's invoice approved).</param>
/// <param name="HasReference">The payment's reference (NEFT / UTR) is recorded.</param>
/// <param name="PaidAmount">The amount paid (the NEFT amount, else the approved amount).</param>
/// <param name="PartyId">A payout: the agency or consultant organisation.</param>
/// <param name="Source">2026-12-11: the portal it was read from (an agency payout's tab: <see cref="FinancialDashboardTabs.Of"/>).</param>
public sealed record FinEntry(
    string Module, long Id, string ZedId, string? Unit, string? StateCode, string? District, string? Level, string? Size, string? Gender, string? Category,
    string? Scheme, decimal Govt, decimal StateShare, bool IsSanctioned, decimal SanctionedAmount, DateTime? SanctionedOn, bool StatusPaid, bool HasReference,
    decimal PaidAmount, DateTime? PaidOn, string? PartyId = null, string? PartyName = null, int? Milestone = null, PortalSystem Source = PortalSystem.Main);

/// <summary>The amounts of every module that could be read, and the sources that could not (their database not reachable).</summary>
/// <param name="Tabs">2026-12-11: the module tabs read (<see cref="FinancialDashboardTabs"/>).</param>
public sealed record FinSet(DateTime GeneratedAt, IReadOnlyList<FinEntry> Entries, IReadOnlyList<string> Unavailable, bool WithPayouts,
    IReadOnlyList<string>? Tabs = null);

/// <summary>
/// 2026-12-09 (approved Financial dashboard): reads the amounts, one set-based query per source (ZEDCS_V2_LIVE: the assessment fees, the
/// Financial Assistance and every incentive scheme application; ZED_CONSULTANT: the handholding fees and the technology upgradation
/// claims; ZED_SURVEILLANCE: the surveillance fees, through the read-only connections of <see cref="SystemDatabases"/>, as the TAT
/// dashboard), and keeps them for <see cref="Keep"/>. The payouts (Expenditure) are read only while a payout module is switched on.
/// 2026-12-11 (module tabs): only the tabs the login sees are read, so the Consultancy portal's Handholding Master Admin reads its own
/// database only, and the main database (its <c>ConnectionStrings:Main</c>, as the MIS dashboard) only for a tab that needs it.
/// Read only: nothing here writes.
/// </summary>
public sealed class FinancialDashboardData(IServiceProvider services, IMemoryCache cache, ILogger<FinancialDashboardData> log)
{
    public static readonly TimeSpan Keep = TimeSpan.FromMinutes(3);
    private const string CacheKey = "financial-dashboard:set:";

    /// <summary>One row per unit: its state (LGD code), plant district, size and name.</summary>
    internal const string Units =
        "(SELECT ZedId, MAX(CAST(StateId AS varchar(10))) AS StateCode, MAX(PDistrictName) AS District, MAX(EnterpriseTypee) AS Size, " +
        "MAX(COALESCE(NULLIF(PUnitName, ''), EnterpriseName)) AS UnitName FROM dbo.Msme WITH (NOLOCK) GROUP BY ZedId)";

    /// <summary>One row per unit: the owner's gender and social category.</summary>
    internal const string Basic =
        "(SELECT ZedId, MAX(Gender) AS Gender, MAX(SocialCategoryName) AS Category FROM dbo.MsmeBasicInformation WITH (NOLOCK) GROUP BY ZedId)";

    private const string UnitColumns = "U.StateCode, U.District, U.Size, U.UnitName, B.Gender, B.Category";

    private static string Joins(string alias) => $" LEFT JOIN {Units} U ON U.ZedId = {alias}.ZedId LEFT JOIN {Basic} B ON B.ZedId = {alias}.ZedId";

    /// <summary>
    /// The fee payments (dbo.MsmePaymentInfo: one row per payment received) of a portal: the fee (after the joining reward), what the
    /// unit paid and the state's share (ZED_SURVEILLANCE has no state share).
    /// </summary>
    public static string FeesSql(PortalSystem system) =>
        "SELECT CAST(P.Id AS bigint) AS Id, LTRIM(RTRIM(P.ZedId)) AS ZedId, LTRIM(RTRIM(P.Certification)) AS Level, P.CreatedDate AS PaidOn, " +
        "CAST(CASE WHEN P.UseCoupon = 'Yes' AND P.TotalAfterCoupon IS NOT NULL THEN P.TotalAfterCoupon ELSE ISNULL(P.Total, 0) END AS decimal(18, 2)) AS Fee, " +
        "CAST(ISNULL(P.ApplicantContributionAfterSubsidy, 0) AS decimal(18, 2)) AS UnitPaid, " +
        (system == PortalSystem.Surveillance ? "CAST(0 AS decimal(18, 2))" : "CAST(ISNULL(P.StateContributionAfterSubsidy, 0) AS decimal(18, 2))") + " AS StateShare, " +
        (system == PortalSystem.Consultancy ? "CAST(P.MileStoneNum AS int)" : "CAST(NULL AS int)") + " AS Milestone, " + UnitColumns + " " +
        "FROM dbo.MsmePaymentInfo P WITH (NOLOCK)" + Joins("P") + " WHERE ISNULL(P.ZedId, '') <> '';";

    /// <summary>
    /// Main's claims: the Financial Assistance of before the framework (no SchemeCode; Bronze / Silver / Gold) and every scheme application
    /// (SchemeCode, migration 0105), once approved (VerificationStatus 4, paid 6; SchemeStatus Approved / Paid), not rejected.
    /// </summary>
    public static readonly string ClaimsSql =
        "SELECT CAST(F.Id AS bigint) AS Id, LTRIM(RTRIM(F.ZedId)) AS ZedId, LTRIM(RTRIM(F.SchemeCode)) AS SchemeCode, " +
        "LTRIM(RTRIM(COALESCE(NULLIF(F.SchemeLevel, ''), F.CertificationType))) AS Level, F.SchemeStatus, CAST(F.VerificationStatus AS int) AS VerificationStatus, " +
        "CAST(COALESCE(F.ApprovedAmount, TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), 0) AS decimal(18, 2)) AS Approved, " +
        "CAST(F.ApproverAmount AS decimal(18, 2)) AS PaidAmount, F.ApproverReferenceNo AS Reference, CAST(F.ApproverDateOfReceiptOfPayment AS datetime) AS PaidDate, " +
        "COALESCE(F.DecidedOn, F.SubmittedOn, F.CreatedDate) AS SanctionedOn, " + UnitColumns + " " +
        "FROM dbo.FinancialAssistance F WITH (NOLOCK)" + Joins("F") + " " +
        "WHERE (F.SchemeCode IS NOT NULL OR F.CertificationType IN ('Bronze', 'Silver', 'Gold')) " +
        "AND (F.VerificationStatus IN (4, 6) OR F.SchemeStatus IN ('Approved', 'Paid')) AND ISNULL(F.SchemeStatus, '') <> 'Rejected';";

    /// <summary>ZED_CONSULTANT's technology upgradation claims once approved by the CO (VerificationStatus 4; reimbursed 6). Sanctioned
    /// is the eligible subsidy (EligibleAmount, capped), not the purchases (TotalPaidAfterQc: 5,00,000 of purchases showed as
    /// 5,00,000 sanctioned instead of 3,00,000; Admin review 2026-12-18); the purchases only for a row without it.</summary>
    public static readonly string TuSql =
        "SELECT CAST(F.Id AS bigint) AS Id, LTRIM(RTRIM(F.ZedId)) AS ZedId, CAST(NULL AS varchar(50)) AS SchemeCode, LTRIM(RTRIM(F.CertificationType)) AS Level, " +
        "CAST(NULL AS varchar(30)) AS SchemeStatus, CAST(F.VerificationStatus AS int) AS VerificationStatus, " +
        "CAST(COALESCE(TRY_CAST(REPLACE(F.EligibleAmount, ',', '') AS decimal(18, 2)), F.TotalPaidAfterQc, 0) AS decimal(18, 2)) AS Approved, " +
        "CAST(F.ApproverAmount AS decimal(18, 2)) AS PaidAmount, F.ApproverReferenceNo AS Reference, CAST(F.ApproverDateOfReceiptOfPayment AS datetime) AS PaidDate, " +
        "COALESCE(F.ApproveOrRejectDate, F.FinancialStatusDate, F.CreatedDate) AS SanctionedOn, " + UnitColumns + " " +
        "FROM dbo.FinancialAssistance F WITH (NOLOCK)" + Joins("F") + " WHERE F.VerificationStatus IN (4, 6);";

    /// <summary>Main's and ZED_SURVEILLANCE's counted cases (Expenditure, migration 0098): the agency and the frozen rate.</summary>
    public static readonly string AgencyCasesSql =
        "SELECT CAST(C.Id AS bigint) AS Id, LTRIM(RTRIM(C.ZedId)) AS ZedId, LTRIM(RTRIM(C.Certification)) AS Level, C.ExpCountedOn AS CountedOn, " +
        "CAST(ISNULL(C.ExpRate, 0) AS decimal(18, 2)) AS Rate, LTRIM(RTRIM(C.ExpAgencyId)) AS PartyId, CAST(NULL AS int) AS Milestone, " + UnitColumns + " " +
        "FROM dbo.MsmeCertifications C WITH (NOLOCK)" + Joins("C") + " WHERE C.ExpCountedOn IS NOT NULL AND ISNULL(C.ExpAgencyId, '') <> '';";

    /// <summary>ZED_CONSULTANT's counted milestones (one row per milestone, ExpM{n}*).</summary>
    public static readonly string ConsultantCasesSql = string.Join(" UNION ALL ", Enumerable.Range(1, 3).Select(n =>
        $"SELECT CAST(C.Id AS bigint) AS Id, LTRIM(RTRIM(C.ZedId)) AS ZedId, LTRIM(RTRIM(C.Certification)) AS Level, C.ExpM{n}CountedOn AS CountedOn, " +
        $"CAST(ISNULL(C.ExpM{n}Rate, 0) AS decimal(18, 2)) AS Rate, LTRIM(RTRIM(C.ExpM{n}OrgId)) AS PartyId, CAST({n} AS int) AS Milestone, " + UnitColumns + " " +
        $"FROM dbo.MsmeCertifications C WITH (NOLOCK)" + Joins("C") + $" WHERE C.ExpM{n}CountedOn IS NOT NULL AND ISNULL(C.ExpM{n}OrgId, '') <> ''")) + ";";

    /// <summary>The approved monthly invoices: a counted case is paid once its month's invoice is approved.</summary>
    public const string InvoicesSql =
        "SELECT LTRIM(RTRIM(PartyId)) AS PartyId, CAST(InvoiceMonth AS datetime) AS InvoiceMonth, CAST(ReviewedOn AS datetime) AS ReviewedOn " +
        "FROM dbo.ExpenditureInvoices WITH (NOLOCK) WHERE Status = 'Approved';";

    public const string PartiesSql = "SELECT LTRIM(RTRIM(UserId)) AS UserId, MAX(UserName) AS UserName FROM dbo.Users WITH (NOLOCK) WHERE RoleId = 2 GROUP BY LTRIM(RTRIM(UserId));";

    public sealed class FeeRow
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? Level { get; init; }
        public DateTime? PaidOn { get; init; }
        public decimal Fee { get; init; }
        public decimal UnitPaid { get; init; }
        public decimal StateShare { get; init; }
        public int? Milestone { get; init; }
        public string? StateCode { get; init; }
        public string? District { get; init; }
        public string? Size { get; init; }
        public string? UnitName { get; init; }
        public string? Gender { get; init; }
        public string? Category { get; init; }
    }

    public sealed class ClaimRow
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? SchemeCode { get; init; }
        public string? Level { get; init; }
        public string? SchemeStatus { get; init; }
        public int? VerificationStatus { get; init; }
        public decimal Approved { get; init; }
        public decimal? PaidAmount { get; init; }
        public string? Reference { get; init; }
        public DateTime? PaidDate { get; init; }
        public DateTime? SanctionedOn { get; init; }
        public string? StateCode { get; init; }
        public string? District { get; init; }
        public string? Size { get; init; }
        public string? UnitName { get; init; }
        public string? Gender { get; init; }
        public string? Category { get; init; }
    }

    public sealed class CaseRow
    {
        public long Id { get; init; }
        public string? ZedId { get; init; }
        public string? Level { get; init; }
        public DateTime? CountedOn { get; init; }
        public decimal Rate { get; init; }
        public string? PartyId { get; init; }
        public int? Milestone { get; init; }
        public string? StateCode { get; init; }
        public string? District { get; init; }
        public string? Size { get; init; }
        public string? UnitName { get; init; }
        public string? Gender { get; init; }
        public string? Category { get; init; }
    }

    public sealed class InvoiceRow
    {
        public string? PartyId { get; init; }
        public DateTime InvoiceMonth { get; init; }
        public DateTime? ReviewedOn { get; init; }
    }

    public sealed class PartyRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
    }

    /// <summary>
    /// The kept amounts of the tabs (read again after <see cref="Keep"/>, on <paramref name="fresh"/>, or when payouts are wanted and not
    /// read). Kept per set of tabs.
    /// </summary>
    public async Task<FinSet> GetAsync(bool fresh, bool withPayouts, IReadOnlyCollection<string> tabs, CancellationToken ct)
    {
        var read = FinancialDashboardTabs.Ordered(tabs);
        var key = CacheKey + string.Join(',', read);
        if (!fresh && cache.TryGetValue(key, out FinSet? kept) && kept is not null && (kept.WithPayouts || !withPayouts)) return kept;
        var set = await LoadAsync(withPayouts, read, ct);
        cache.Set(key, set, Keep);
        return set;
    }

    // Source names (the "not available now" note).
    public const string MainSource = "ZED Certification";
    public const string ConsultancySource = "Handholding";
    public const string SurveillanceSource = "Surveillance";

    private async Task<FinSet> LoadAsync(bool withPayouts, IReadOnlyList<string> tabs, CancellationToken ct)
    {
        // The main database: this portal's own on main, else the read-only connection to it (null when not configured).
        var main = SystemDatabases.Open(services, PortalSystem.Main);
        var consultancy = SystemDatabases.Open(services, PortalSystem.Consultancy);
        var surveillance = SystemDatabases.Open(services, PortalSystem.Surveillance);
        var tasks = new List<Task<(string Source, List<FinEntry>? Entries)>>();
        if (tabs.Contains(FinancialDashboardTabs.Certification))
        {
            tasks.Add(Read(MainSource, main, db => FeesAsync(db, PortalSystem.Main, ct)));
            if (withPayouts) tasks.Add(Read(MainSource, main, db => PayoutsAsync(db, db, AgencyCasesSql, PayoutAgency, PortalSystem.Main, ct)));
        }
        if (tabs.Contains(FinancialDashboardTabs.Handholding))
        {
            tasks.Add(Read(ConsultancySource, consultancy, db => FeesAsync(db, PortalSystem.Consultancy, ct)));
            if (withPayouts) tasks.Add(Read(ConsultancySource, consultancy, db => PayoutsAsync(db, db, ConsultantCasesSql, PayoutConsultant, PortalSystem.Consultancy, ct)));
        }
        if (tabs.Contains(FinancialDashboardTabs.Surveillance))
        {
            tasks.Add(Read(SurveillanceSource, surveillance, db => FeesAsync(db, PortalSystem.Surveillance, ct)));
            // The surveillance agencies' invoices are kept in the main database (Expenditure).
            if (withPayouts && main is not null)
                tasks.Add(Read(SurveillanceSource, surveillance, db => PayoutsAsync(db, main, AgencyCasesSql, PayoutAgency, PortalSystem.Surveillance, ct)));
        }
        if (tabs.Contains(FinancialDashboardTabs.Incentives))
        {
            tasks.Add(Read(MainSource, main, db => ClaimsAsync(db, ClaimsSql, null, ct)));
            tasks.Add(Read(ConsultancySource, consultancy, db => ClaimsAsync(db, TuSql, Tu, ct)));
        }
        var results = await Task.WhenAll(tasks);
        var entries = results.Where(r => r.Entries is not null).SelectMany(r => r.Entries!).ToList();
        var unavailable = results.Where(r => r.Entries is null).Select(r => r.Source).Distinct().ToList();
        log.LogInformation("Financial dashboard read ({Tabs}): {Entries} amounts ({Unavailable} unavailable)", string.Join(", ", tabs), entries.Count,
            unavailable.Count == 0 ? "none" : string.Join(", ", unavailable));
        return new FinSet(DateTime.Now, entries, unavailable, withPayouts, tabs);
    }

    private async Task<(string Source, List<FinEntry>? Entries)> Read(string source, ISqlExecutor? db, Func<ISqlExecutor, Task<List<FinEntry>>> read)
    {
        if (db is null) return (source, null);
        try
        {
            return (source, await read(db));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Financial dashboard: the {Source} amounts are not readable", source);
            return (source, null);
        }
    }

    private static string? Code(string? state) => NeftController.NormaliseState(state);

    private static async Task<List<FinEntry>> FeesAsync(ISqlExecutor db, PortalSystem system, CancellationToken ct)
    {
        var module = system switch { PortalSystem.Consultancy => FeeHandholding, PortalSystem.Surveillance => FeeSurveillance, _ => FeeAssessment };
        var rows = await db.QuerySqlAsync<FeeRow>(FeesSql(system), null, ct);
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.ZedId)).Select(r => FromFee(module, r, system)).ToList();
    }

    internal static FinEntry FromFee(string module, FeeRow r, PortalSystem source = PortalSystem.Main)
    {
        var state = Math.Max(0, r.StateShare);
        var govt = Math.Max(0, r.Fee - Math.Max(0, r.UnitPaid) - state);
        return new FinEntry(module, r.Id, r.ZedId!, r.UnitName, Code(r.StateCode), Blank(r.District), LevelOf(r.Level), Blank(r.Size), Blank(r.Gender),
            Blank(r.Category), null, govt, state, true, govt + state, r.PaidOn, true, true, govt + state, r.PaidOn, Milestone: r.Milestone, Source: source);
    }

    private static async Task<List<FinEntry>> ClaimsAsync(ISqlExecutor db, string sql, string? module, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<ClaimRow>(sql, null, ct);
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.ZedId)).Select(r => FromClaim(module, r)).ToList();
    }

    /// <summary>A claim: Financial Assistance (no scheme code), a scheme application, or (<paramref name="module"/> TU) a TU claim.</summary>
    internal static FinEntry FromClaim(string? module, ClaimRow r)
    {
        var scheme = Blank(r.SchemeCode);
        var key = module ?? (scheme is null ? Fa : ModuleOfScheme(scheme));
        var paid = r.VerificationStatus == 6 || string.Equals(r.SchemeStatus?.Trim(), SchemeApplications.Paid, StringComparison.OrdinalIgnoreCase);
        // 2026-11-27 (incentive workflow check): the amount the MSME DFO recorded, else the approved amount.
        var paidAmount = r.PaidAmount is > 0 ? r.PaidAmount.Value : r.Approved;
        return new FinEntry(key, r.Id, r.ZedId!, r.UnitName, Code(r.StateCode), Blank(r.District), Blank(r.Level), Blank(r.Size), Blank(r.Gender),
            Blank(r.Category), scheme?.ToUpperInvariant(), 0, 0, true, Math.Max(0, r.Approved), r.SanctionedOn, paid, !string.IsNullOrWhiteSpace(r.Reference),
            paid ? Math.Max(0, paidAmount) : 0, paid ? r.PaidDate ?? r.SanctionedOn : null);
    }

    private static async Task<List<FinEntry>> PayoutsAsync(ISqlExecutor db, ISqlExecutor invoicesDb, string sql, string module, PortalSystem source, CancellationToken ct)
    {
        var rows = await db.QuerySqlAsync<CaseRow>(sql, null, ct);
        var invoices = await invoicesDb.QuerySqlAsync<InvoiceRow>(InvoicesSql, null, ct);
        var names = (await invoicesDb.QuerySqlAsync<PartyRow>(PartiesSql, null, ct)).Where(p => p.UserId is not null)
            .GroupBy(p => p.UserId!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().UserName, StringComparer.OrdinalIgnoreCase);
        var approved = invoices.Where(i => i.PartyId is not null)
            .GroupBy(i => (Party: i.PartyId!.ToUpperInvariant(), i.InvoiceMonth.Year, i.InvoiceMonth.Month))
            .ToDictionary(g => g.Key, g => g.Max(i => i.ReviewedOn));
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.ZedId) && r.CountedOn is not null).Select(r =>
        {
            var party = r.PartyId?.Trim() ?? "";
            var on = r.CountedOn!.Value;
            var paid = approved.TryGetValue((party.ToUpperInvariant(), on.Year, on.Month), out var reviewed);
            return new FinEntry(module, r.Id, r.ZedId!, r.UnitName, Code(r.StateCode), Blank(r.District), LevelOf(r.Level), Blank(r.Size), Blank(r.Gender),
                Blank(r.Category), null, 0, 0, true, Math.Max(0, r.Rate), on, paid, paid, paid ? Math.Max(0, r.Rate) : 0, paid ? reviewed ?? on : null,
                party, names.GetValueOrDefault(party), r.Milestone, source);
        }).ToList();
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// <summary>2026-12-17 (handholding test): an earlier handholding round (GoldR1, HandholdingRounds) counts under its level.</summary>
    internal static string? LevelOf(string? v) => Blank(Zed.Core.Handholding.HandholdingRounds.LevelOf(v));
}
