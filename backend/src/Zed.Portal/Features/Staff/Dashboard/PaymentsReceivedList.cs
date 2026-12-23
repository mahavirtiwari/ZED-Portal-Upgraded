using System.Globalization;
using Zed.Core.Http;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2026-12-10 (approved redesign of Payments Received, the user: "Please redesign this page and show me design"): the payments of a
/// portal read from its own dbo.MsmePaymentInfo (one row per payment received: the gateway's, NEFT, zero amount), with the unit, its
/// owner and the gateway's order, in place of SP_DASHBOARD_PAYMENT_TRANSACTIONS. That procedure returned only the newest 5,000
/// payments, repeated a payment once per successful order of its level (every handholding milestone of a level matched every order
/// of it) and gave 0 as the amount of a NEFT payment (it printed the order's amount). Here each payment is one row, the period is
/// filtered in SQL, and the amount is what the unit paid. The page shows one page of rows with the totals of every matching payment.
/// <para>
/// Same filters as the procedure (office state code, level, size, gender), the login scope applied after (ScopeFilter).
/// ZED_SURVEILLANCE has no state share; ZED_CONSULTANT carries the milestone, and its orders are matched by milestone.
/// </para>
/// </summary>
public static class PaymentsReceivedList
{
    /// <summary>Rows of one page, at most.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Rows of one Excel export, at most (a longer list is refused: choose a shorter period).</summary>
    public const int MaxExport = 50_000;

    /// <summary>The "Payment mode" filter's values.</summary>
    public static readonly string[] Modes = ["online", "neft", "zero", "milestone1"];

    /// <summary>The list's rows (a payment, its unit and its order), newest first; @Id limits it to one payment (the side panel).</summary>
    public static string Sql(PortalSystem system)
    {
        var consultancy = system == PortalSystem.Consultancy;
        return "SELECT P.Id, LTRIM(RTRIM(P.ZedId)) AS ZedId, LTRIM(RTRIM(P.Certification)) AS Certification, " +
            (consultancy ? "P.MileStoneNum" : "CAST(NULL AS int)") + " AS Milestone, P.CreatedDate AS PaidOn, " +
            "LTRIM(RTRIM(P.PaymentType)) AS PaymentType, P.UseCoupon, P.TdsDeductible, LTRIM(RTRIM(P.Tds)) AS TdsRate, " +
            "P.AssessmentFee, P.Gst, P.Total, P.Coupon, P.TotalAfterCoupon, P.SubsidyPercentage, P.SubsidyAmount AS UnitFee, " +
            "P.GstAfterSubsidy AS UnitGst, P.ApplicantContributionAfterSubsidy AS UnitShare, " +
            (system == PortalSystem.Surveillance ? "CAST(NULL AS decimal(18, 2))" : "P.StateContributionAfterSubsidy") + " AS StateShare, " +
            "P.Tds15, P.Tds75, P.AmountPaid, LTRIM(RTRIM(P.GstinNumber)) AS GstinNumber, LTRIM(RTRIM(P.TanNumber)) AS TanNumber, " +
            "LTRIM(RTRIM(P.UtrNumber)) AS UtrNumber, LTRIM(RTRIM(P.ApproverReferenceNo)) AS ApproverReferenceNo, " +
            "CAST(P.ApproverDateOfReceiptOfPayment AS datetime) AS ApprovedOn, " +
            "LTRIM(RTRIM(T.TransactionId)) AS OrderId, LTRIM(RTRIM(T.BankRefNumber)) AS BankRefNumber, LTRIM(RTRIM(T.PgType)) AS PgType, " +
            "T.Amount AS GatewayAmount, COALESCE(NULLIF(LTRIM(RTRIM(M.PUnitName)), ''), M.EnterpriseName) AS UnitName, M.EnterpriseTypee AS Size, " +
            "M.StateId, M.PStateName AS StateName, M.PDistrictName AS District, M.IsCouponUsed, " +
            "LTRIM(RTRIM(M.PledgeEmailId)) AS PledgeEmailId, LTRIM(RTRIM(M.EmailId)) AS EmailId, LTRIM(RTRIM(M.MobileNo)) AS MobileNo, " +
            "B.Gender, B.SocialCategoryName AS Category " +
            "FROM dbo.MsmePaymentInfo P WITH (NOLOCK) " +
            "CROSS APPLY (SELECT TOP (1) X.PUnitName, X.EnterpriseName, X.EnterpriseTypee, X.StateId, X.PStateName, X.PDistrictName, X.IsCouponUsed, " +
            "X.PledgeEmailId, X.EmailId, X.MobileNo FROM dbo.Msme X WITH (NOLOCK) WHERE X.ZedId = P.ZedId ORDER BY X.MsmeId DESC) M " +
            "OUTER APPLY (SELECT TOP (1) X.Gender, X.SocialCategoryName FROM dbo.MsmeBasicInformation X WITH (NOLOCK) WHERE X.ZedId = P.ZedId ORDER BY X.Id DESC) B " +
            "OUTER APPLY (SELECT TOP (1) X.TransactionId, X.BankRefNumber, X.PgType, X.Amount FROM dbo.PaymentGatewayTransactions X WITH (NOLOCK) " +
            "WHERE X.ZedId = P.ZedId AND X.Certification = P.Certification AND X.PaymentStatus = 'Success'" +
            (consultancy ? " AND X.MileStoneNumber = P.MileStoneNum" : "") +
            " ORDER BY ABS(DATEDIFF(SECOND, X.TransactionDate, P.CreatedDate))) T " +
            "WHERE ISNULL(P.ZedId, '') <> '' AND (@Id IS NULL OR P.Id = @Id) AND (@From IS NULL OR P.CreatedDate >= @From) AND (@To IS NULL OR P.CreatedDate < @To) " +
            "AND (@State IS NULL OR M.StateId = @State) AND (@Level IS NULL OR P.Certification = @Level) AND (@Size IS NULL OR M.EnterpriseTypee = @Size) " +
            "AND (@Gender IS NULL OR B.Gender = @Gender) " +
            "ORDER BY P.CreatedDate DESC, P.Id DESC;";
    }

    /// <summary>One payment of <see cref="Sql"/> (column for column).</summary>
    public sealed record Row(
        int Id, string? ZedId, string? Certification, int? Milestone, DateTime? PaidOn, string? PaymentType, string? UseCoupon,
        string? TdsDeductible, string? TdsRate, decimal? AssessmentFee, decimal? Gst, decimal? Total, decimal? Coupon, decimal? TotalAfterCoupon,
        decimal? SubsidyPercentage, decimal? UnitFee, decimal? UnitGst, decimal? UnitShare, decimal? StateShare, decimal? Tds15, decimal? Tds75,
        decimal? AmountPaid, string? GstinNumber, string? TanNumber, string? UtrNumber, string? ApproverReferenceNo, DateTime? ApprovedOn,
        string? OrderId, string? BankRefNumber, string? PgType, decimal? GatewayAmount, string? UnitName, string? Size, int? StateId,
        string? StateName, string? District, bool? IsCouponUsed, string? PledgeEmailId, string? EmailId, string? MobileNo, string? Gender,
        string? Category)
    {
        /// <summary>2026-12-23: the GSTIN was accepted while the check was switched off and is not verified yet (<see cref="Payments.UncheckedGstins"/>).</summary>
        public bool GstinUnverified { get; init; }

        /// <summary>The joining reward was taken off this fee.</summary>
        public bool Reward => string.Equals(UseCoupon?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase);

        /// <summary>How it was paid: PaymentGateway, NEFT, ZeroAmount or PaidAtMilestone1 (an older record without a type: by its order).</summary>
        public string Mode => PaymentType is { Length: > 0 } t ? t : OrderId is { Length: > 0 } ? "PaymentGateway" : "";

        /// <summary>The TDS deducted: 1.5 (shown "2%", as on the receipt) or 7.5 (shown "10%"); 0 when none.</summary>
        public decimal TdsAmount =>
            !string.Equals(TdsDeductible?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase) ? 0m
            : TdsRate == "1.5" ? Tds15 ?? 0m : TdsRate == "7.5" ? Tds75 ?? 0m : 0m;

        /// <summary>The TDS rate as the receipt names it ("2%", "10%"), or null.</summary>
        public string? TdsLabel => TdsAmount <= 0 ? null : TdsRate == "1.5" ? "2%" : TdsRate == "7.5" ? "10%" : null;

        /// <summary>
        /// What the unit paid: the amount recorded with the payment (the NEFT approval records it; 0 for a zero-amount payment), else
        /// the order's amount, else the unit's share less the TDS (as the receipt's "Net Payable Amount").
        /// </summary>
        public decimal Paid => Mode == "ZeroAmount" ? AmountPaid ?? 0m
            : AmountPaid ?? GatewayAmount ?? Math.Max(0m, (UnitShare ?? 0m) - TdsAmount);

        /// <summary>The fee with GST before the joining reward.</summary>
        public decimal Fee => Total ?? 0m;

        /// <summary>The fee with GST after the joining reward.</summary>
        public decimal FeeAfterReward => Reward && TotalAfterCoupon is { } t ? t : Fee;

        /// <summary>The joining reward taken off (0 when none).</summary>
        public decimal RewardAmount => Reward ? Coupon ?? Math.Max(0m, Fee - FeeAfterReward) : 0m;

        /// <summary>The Government of India's subsidy: the fee after the reward less the unit's and the state's shares.</summary>
        public decimal Subsidy => Math.Max(0m, FeeAfterReward - (UnitShare ?? 0m) - (StateShare ?? 0m));

        /// <summary>The unit's registered e-mail (pledge e-mail first).</summary>
        public string? Email => PledgeEmailId is { Length: > 0 } p ? p : EmailId is { Length: > 0 } e ? e : null;

        /// <summary>The payment's reference: the order number, else the NEFT UTR or the approver's reference.</summary>
        public string? Reference => OrderId is { Length: > 0 } o ? o : UtrNumber is { Length: > 0 } u ? u : ApproverReferenceNo is { Length: > 0 } a ? a : null;
    }

    /// <summary>A row of the list as the page shows it (no contacts: those are in the side panel).</summary>
    public sealed record ListRow(
        int Id, string? ZedId, string? UnitName, string? Certification, int? Milestone, DateTime? PaidOn, string Mode, string? Reference,
        string? Size, string? Gender, string? Category, string? StateName, string? District, decimal Fee, decimal Subsidy,
        decimal? SubsidyPercentage, decimal StateShare, decimal Tds, string? TdsLabel, bool Reward, decimal RewardAmount, decimal Paid,
        string? GstinNumber, string? TanNumber, bool GstinUnverified = false);

    public static ListRow ToList(Row r) => new(
        r.Id, r.ZedId, r.UnitName, r.Certification, r.Milestone, r.PaidOn, r.Mode, r.Reference, r.Size, r.Gender, r.Category, r.StateName,
        r.District, r.Fee, r.Subsidy, r.SubsidyPercentage, r.StateShare ?? 0m, r.TdsAmount, r.TdsLabel, r.Reward, r.RewardAmount, r.Paid,
        r.GstinNumber, r.TanNumber, r.GstinUnverified);

    /// <summary>The payments made with a GSTIN accepted without the check, marked.</summary>
    public static List<Row> MarkUnverified(List<Row> rows, IReadOnlyDictionary<(string ZedId, string Gstin), DateTime> unchecked_) =>
        unchecked_.Count == 0 ? rows : rows.Select(r =>
            r.GstinNumber is { Length: > 0 } && unchecked_.TryGetValue(Payments.UncheckedGstins.Key(r.ZedId, r.GstinNumber), out var since) &&
            (r.PaidOn is null || r.PaidOn >= since) ? r with { GstinUnverified = true } : r).ToList();

    /// <summary>One group of the "By level" (or "By milestone") strip.</summary>
    public sealed record Group(string Key, decimal Amount, int Count);

    /// <param name="Online">Gateway payments.</param>
    /// <param name="Zero">Zero amount: nothing to pay after the subsidy or the reward.</param>
    /// <param name="Other">Paid at milestone 1, or a record without a type.</param>
    public sealed record Summary(
        decimal Amount, int Count, int Online, int Neft, int Zero, int Other, decimal Subsidy, decimal StateShare, decimal Tds, int TdsCount,
        int RewardCount, decimal RewardAmount, IReadOnlyList<Group> Groups);

    public sealed record Page(int Total, int PageNo, int PageSize, Summary Summary, IReadOnlyList<ListRow> Rows);

    /// <summary>The totals of every matching payment; the groups by level (Consultancy: by milestone).</summary>
    public static Summary Totals(IReadOnlyList<Row> rows, bool byMilestone)
    {
        var groups = rows
            .GroupBy(r => byMilestone ? (r.Milestone is { } m ? m.ToString(CultureInfo.InvariantCulture) : "") : r.Certification ?? "", StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0)
            .Select(g => new Group(g.Key, g.Sum(r => r.Paid), g.Count()))
            .OrderBy(g => byMilestone ? g.Key : LevelOrder(g.Key))
            .ToList();
        return new Summary(
            rows.Sum(r => r.Paid), rows.Count,
            rows.Count(r => r.Mode == "PaymentGateway"), rows.Count(r => r.Mode == "NEFT"), rows.Count(r => r.Mode == "ZeroAmount"),
            rows.Count(r => r.Mode is not ("PaymentGateway" or "NEFT" or "ZeroAmount")),
            rows.Sum(r => r.Subsidy), rows.Sum(r => r.StateShare ?? 0m), rows.Sum(r => r.TdsAmount), rows.Count(r => r.TdsAmount > 0),
            rows.Count(r => r.Reward), rows.Sum(r => r.RewardAmount), groups);
    }

    private static string LevelOrder(string level) => level.ToUpperInvariant() switch
    {
        "BRONZE" => "1",
        "SILVER" => "2",
        "GOLD" => "3",
        "ZEDX" or "ZED-X" => "4",
        var other => "5" + other,
    };

    /// <summary>The "Payment mode" filter: online (gateway), neft, zero (zero amount) or milestone1 (paid at milestone 1).</summary>
    public static bool InMode(Row r, string mode) => mode switch
    {
        "online" => r.Mode == "PaymentGateway",
        "neft" => r.Mode == "NEFT",
        "zero" => r.Mode == "ZeroAmount",
        "milestone1" => r.Mode == "PaidAtMilestone1",
        _ => true,
    };

    /// <summary>
    /// The search box: ZED ID, unit, GSTIN, TAN, order number, bank reference, UTR or the approver's reference (contains, any case);
    /// <paramref name="emailUnits"/>: the units whose registered e-mail contains the text (only the logins that may search by e-mail).
    /// </summary>
    public static bool Matches(Row r, string text, IReadOnlySet<string>? emailUnits)
    {
        bool Has(string? v) => v is { Length: > 0 } && v.Contains(text, StringComparison.OrdinalIgnoreCase);
        return Has(r.ZedId) || Has(r.UnitName) || Has(r.GstinNumber) || Has(r.TanNumber) || Has(r.OrderId) || Has(r.BankRefNumber) ||
            Has(r.UtrNumber) || Has(r.ApproverReferenceNo) || (emailUnits is not null && Search.UnitEmailSearch.Matches(emailUnits, r.ZedId));
    }

    /// <summary>One line of the side panel's breakdown (Amount negative when taken off).</summary>
    public sealed record Line(string Key, decimal Amount, string? Rate = null);

    /// <param name="Lines">fee, gst, total, reward, feeAfterReward, subsidy, stateShare, unitFee, unitGst, unitShare, tds, paid (those that apply).</param>
    /// <param name="ReceiptUrl">The receipt written when the payment was recorded, or null when it is not stored.</param>
    /// <param name="InvoiceUrl">The ERP's tax invoice, or null while it has not been sent (InvoiceNo may still be known).</param>
    public sealed record Details(
        ListRow Payment, IReadOnlyList<Line> Lines, string? OrderId, string? BankRefNumber, string? PgType, string? UtrNumber,
        string? ApproverReferenceNo, DateTime? ApprovedOn, string? Email, string? MobileNo, string? ReceiptUrl, string? InvoiceUrl, string? InvoiceNo);

    /// <summary>The breakdown, as the unit's receipt has it.</summary>
    public static List<Line> Breakdown(Row r)
    {
        var lines = new List<Line> { new("fee", r.AssessmentFee ?? 0m), new("gst", r.Gst ?? 0m), new("total", r.Fee) };
        if (r.Reward)
        {
            lines.Add(new("reward", -r.RewardAmount));
            lines.Add(new("feeAfterReward", r.FeeAfterReward));
        }
        lines.Add(new("subsidy", -r.Subsidy, r.SubsidyPercentage is { } p ? p.ToString("0.##", CultureInfo.InvariantCulture) + "%" : null));
        if ((r.StateShare ?? 0m) > 0) lines.Add(new("stateShare", -(r.StateShare ?? 0m)));
        if (r.UnitFee is { } fee && r.UnitGst is { } gst && fee + gst > 0)
        {
            lines.Add(new("unitFee", fee));
            lines.Add(new("unitGst", gst));
        }
        lines.Add(new("unitShare", r.UnitShare ?? 0m));
        if (r.TdsAmount > 0) lines.Add(new("tds", -r.TdsAmount, r.TdsLabel));
        lines.Add(new("paid", r.Paid));
        return lines;
    }
}
