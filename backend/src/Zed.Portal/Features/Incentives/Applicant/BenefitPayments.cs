using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Handholding;
using Zed.Portal.Features.Msme;

namespace Zed.Portal.Features.Incentives.Applicant;

/// <summary>
/// 2026-12-29 (old-versus-new rules, row 10; design 3 approved): every benefit the signed-in unit received, one entry per claim
/// (never only the latest): the level, the scheme, the category, the date, the payment reference and the amount really paid by
/// the DFO (NEFT step: ApproverDateOfReceiptOfPayment, ApproverReferenceNo, ApproverAmount), with the approved amount when it
/// differs. Read from dbo.FinancialAssistance (Financial Assistance, the direct Technology Upgradation, every Admin scheme and the
/// claims of the old portal, SchemeCode null) and ZED_CONSULTANT.dbo.FinancialAssistance (Technology Upgradation the consultant
/// recommended). Apart from them: the claims not paid yet, and the joining reward, which came off a fee and is no bank payment.
/// The claims stay under the unit's ZED ID at a renewal; the fee payments move to "{ZedId}_R_{Id}" (a rejected case: _D_).
/// </summary>
public sealed class BenefitPayments(ISqlExecutor db, SchemeStore store, ILogger<BenefitPayments> log)
{
    internal const string ClaimsSql =
        "SELECT Id, SchemeCode, ISNULL(SchemeLevel, CertificationType) AS Level, SchemeStatus, VerificationStatus, TransactionStatus, " +
        "CategoryOfCertificate AS Category, FormAnswers, EligibleAmount, ApprovedAmount, ApproverAmount, ApproverReferenceNo, " +
        "ApproverDateOfReceiptOfPayment, ISNULL(SubmittedOn, CreatedDate) AS AppliedOn FROM dbo.FinancialAssistance " +
        "WHERE (ZedId = @ZedId OR ZedId LIKE @Renewed) AND ISNULL(VerificationStatus, 1) <> 5 " +
        "AND (SchemeCode IS NULL OR VerificationStatus = 6 OR ISNULL(SchemeStatus, 'Draft') NOT IN ('Draft', 'Rejected'));";

    /// <summary>A draft has no VerificationStatus yet; TechUpgradeStatus 7 = rejected. The technologies are those found eligible.</summary>
    internal const string RecommendedTuSql =
        "SELECT F.Id, F.CertificationType AS Level, F.VerificationStatus, F.TransactionStatus, F.EligibleAmount, F.ApproverAmount, " +
        "F.ApproverReferenceNo, F.ApproverDateOfReceiptOfPayment, F.CreatedDate AS AppliedOn, " +
        "STUFF((SELECT ', ' + LTRIM(RTRIM(T.TechnologyName)) FROM ZED_CONSULTANT.dbo.TechnologyUpgradation T WHERE T.ZedId = F.ZedId " +
        "AND T.CertificationType = F.CertificationType AND T.FinancialAssistanceId = F.FinancialAssistanceId AND ISNULL(T.IsEligible, 1) = 1 " +
        "AND T.TechnologyName <> '' ORDER BY T.Id FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, '') AS Category " +
        "FROM ZED_CONSULTANT.dbo.FinancialAssistance F WHERE (F.ZedId = @ZedId OR F.ZedId LIKE @Renewed) " +
        "AND F.VerificationStatus IS NOT NULL AND F.VerificationStatus <> 5 AND (F.VerificationStatus = 6 OR ISNULL(F.TechUpgradeStatus, 0) <> 7);";

    internal const string RewardSql = "SELECT Certification AS Level, Coupon AS Amount, CreatedDate AS UsedOn FROM dbo.MsmePaymentInfo " + RewardWhere;

    internal const string HandholdingRewardSql =
        "SELECT Certification AS Level, Coupon AS Amount, CreatedDate AS UsedOn FROM ZED_CONSULTANT.dbo.MsmePaymentInfo " + RewardWhere;

    internal const string SurveillanceRewardSql =
        "SELECT Certification AS Level, Coupon AS Amount, CreatedDate AS UsedOn FROM ZED_SURVEILLANCE.dbo.MsmePaymentInfo " + RewardWhere;

    private const string RewardWhere =
        "WHERE (ZedId = @ZedId OR ZedId LIKE @Archived) AND UseCoupon = 'Yes' AND ISNULL(TransactionStatus, 0) <> 2;";

    public sealed class ClaimRow
    {
        public int Id { get; init; }
        public string? SchemeCode { get; init; }
        public string? Level { get; init; }
        public string? SchemeStatus { get; init; }
        public int? VerificationStatus { get; init; }
        public int? TransactionStatus { get; init; }
        public string? Category { get; init; }
        public string? FormAnswers { get; init; }
        public string? EligibleAmount { get; init; }
        public decimal? ApprovedAmount { get; init; }
        public decimal? ApproverAmount { get; init; }
        public string? ApproverReferenceNo { get; init; }
        public DateTime? ApproverDateOfReceiptOfPayment { get; init; }
        public DateTime? AppliedOn { get; init; }
    }

    public sealed class RewardRow
    {
        public string? Level { get; init; }
        public decimal? Amount { get; init; }
        public DateTime? UsedOn { get; init; }
    }

    /// <param name="Code">The scheme's code: its page shows the entries of its own scheme (an old claim: the scheme that replaced it).</param>
    /// <param name="Level">A certification level's code, "Registration" / "Handholding" (a claim not tied to a level), or null.</param>
    /// <param name="Amount">Really paid by the DFO; null when the old portal did not record it.</param>
    /// <param name="Approved">Only when it differs from the amount paid.</param>
    public sealed record PaymentDto(string Key, string Code, string Scheme, string? Level, string? Category, string? PaidOn, string? Reference,
        decimal? Amount, decimal? Approved);

    /// <param name="Status">submitted, verification, correction, qc, approved, onhold or paymentRejected.</param>
    /// <param name="Amount">The approved amount once approved, else the eligible amount.</param>
    public sealed record RunningDto(string Key, string Code, string Scheme, string? Level, string Status, string? AppliedOn, decimal? Amount);

    /// <param name="Fee">The fee it came off: certification, handholding or surveillance.</param>
    public sealed record RewardDto(string? Level, decimal? Amount, string? UsedOn, string Fee);

    public sealed record BenefitsDto(IReadOnlyList<PaymentDto> Payments, IReadOnlyList<RunningDto> Running, IReadOnlyList<RewardDto> Rewards);

    public async Task<BenefitsDto> OfUnitAsync(string zedId, CancellationToken ct)
    {
        var like = SchemeEligibility.ArchivedPattern(zedId);
        var args = new { ZedId = SchemeApplications.Ansi(zedId, 50), Renewed = SchemeApplications.Ansi(like, 60) };
        // The unit's own claims must be read: an error is an error, never "no benefit received".
        var claims = await db.QuerySqlAsync<ClaimRow>(ClaimsSql, args, ct);
        var recommended = await db.QuerySqlAsync<ClaimRow>(RecommendedTuSql, args, ct);

        var schemes = (await store.AllAsync(ct)).GroupBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var tuCode = SchemeStore.DirectCodeOf((await store.CardSettingsAsync(ct)).GetValueOrDefault(SchemeApplicantService.TuCard));
        string Name(string code, string fallback) => schemes.GetValueOrDefault(code)?.Card.Title is { Length: > 0 } title ? title : fallback;

        var all = claims.Select(c =>
        {
            var code = c.SchemeCode?.Trim();
            return string.IsNullOrEmpty(code)
                ? (Row: c, Source: "main", Code: SchemeTemplates.FaCode, Scheme: Name(SchemeTemplates.FaCode, "Financial Assistance"))
                : (Row: c, Source: "main", Code: code, Scheme: Name(code, code));
        }).Concat(recommended.Select(c => (Row: c, Source: "tu", Code: tuCode, Scheme: Name(tuCode, "Technology Upgradation")))).ToList();

        var payments = all.Where(x => x.Row.VerificationStatus == 6)
            .OrderBy(x => Order(x.Row.Level)).ThenBy(x => x.Row.ApproverDateOfReceiptOfPayment ?? x.Row.AppliedOn).ThenBy(x => x.Row.Id)
            .Select(x =>
            {
                decimal? paid = x.Row.ApproverAmount is > 0 ? x.Row.ApproverAmount : null;
                var approved = Approved(x.Row);
                return new PaymentDto($"{x.Source}-{x.Row.Id}", x.Code, x.Scheme, Level(x.Row.Level),
                    CategoryOf(x.Row, schemes.GetValueOrDefault(x.Code)), Date(x.Row.ApproverDateOfReceiptOfPayment), Clean(x.Row.ApproverReferenceNo),
                    paid, approved is > 0 && approved != paid ? approved : null);
            }).ToList();

        var running = all.Where(x => x.Row.VerificationStatus != 6)
            .OrderBy(x => Order(x.Row.Level)).ThenBy(x => x.Row.AppliedOn).ThenBy(x => x.Row.Id)
            .Select(x => new RunningDto($"{x.Source}-{x.Row.Id}", x.Code, x.Scheme, Level(x.Row.Level), StatusOf(x.Row), Date(x.Row.AppliedOn), Approved(x.Row)))
            .ToList();

        var rewardArgs = new { args.ZedId, Archived = SchemeApplications.Ansi(like.Replace("[_]R[_]", "[_][RD][_]"), 60) };
        var rewards = new List<RewardDto>();
        foreach (var (sql, fee) in new[] { (RewardSql, "certification"), (HandholdingRewardSql, "handholding"), (SurveillanceRewardSql, "surveillance") })
            rewards.AddRange(await RewardsAsync(sql, rewardArgs, fee, zedId, ct));
        return new(payments, running, rewards);
    }

    /// <summary>The joining reward used: an addition to the list, so a database that cannot be read leaves it out (logged).</summary>
    private async Task<IEnumerable<RewardDto>> RewardsAsync(string sql, object args, string fee, string zedId, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<RewardRow>(sql, args, ct)).OrderBy(r => r.UsedOn)
                .Select(r => new RewardDto(Level(HandholdingRounds.LevelOf(r.Level)), r.Amount is > 0 ? r.Amount : null, Date(r.UsedOn), fee)).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The joining reward of {ZedId} could not be read ({Fee} fee)", zedId, fee);
            return [];
        }
    }

    internal static string StatusOf(ClaimRow r)
    {
        if (r.VerificationStatus == 4) return r.TransactionStatus == 2 ? "paymentRejected" : "approved";
        return r.SchemeStatus switch
        {
            SchemeApplications.OnHold => "onhold",
            SchemeApplications.Correction => "correction",
            _ => r.VerificationStatus switch { 2 => "verification", 3 => "qc", _ => "submitted" },
        };
    }

    /// <summary>
    /// The category: the certificate's (Financial Assistance: Quality, Product or Testing), else the technologies or options picked;
    /// null for a scheme without either.
    /// </summary>
    internal static string? CategoryOf(ClaimRow r, SchemeDefinition? scheme)
    {
        if (Clean(r.Category) is { } stored) return stored;
        var sections = FormAnswers.Parse(r.FormAnswers).Sections;
        if (sections.Count == 0) return null;
        var category = sections.Values.SelectMany(items => items).Select(i => Clean(i.Values.GetValueOrDefault("category"))).FirstOrDefault(v => v is not null);
        if (category is not null) return category;
        // The form's order when the scheme is still there.
        var keys = scheme?.Form.Sections.Select(s => s.Key).Where(sections.ContainsKey).ToList() ?? sections.Keys.ToList();
        var picked = keys.SelectMany(k => sections[k]).Where(i => i.Saved).Select(i => Clean(i.PickName)).OfType<string>().Distinct().ToList();
        return picked.Count == 0 ? null : string.Join(", ", picked);
    }

    private static decimal? Approved(ClaimRow r) =>
        r.ApprovedAmount ?? (decimal.TryParse(r.EligibleAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var e) ? e : null);

    private static string? Level(string? stored) => LevelRegistry.Canonical(stored) ?? Clean(stored);

    /// <summary>The Admin's order of the levels; what is not a level comes last.</summary>
    private static int Order(string? level) => SchemeEligibility.Rank(LevelRegistry.Canonical(level)) is >= 0 and var rank ? rank : int.MaxValue;

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Date(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The dashboard's "Benefits received" pop-up and the scheme page's payments; the ZED ID comes from the sign-in cookie.</summary>
[Route("api/msme/benefits")]
public sealed class BenefitPaymentsController(BenefitPayments benefits) : MsmeApiController
{
    [HttpGet]
    public Task<BenefitPayments.BenefitsDto> Get(CancellationToken ct) => benefits.OfUnitAsync(ZedId, ct);
}
