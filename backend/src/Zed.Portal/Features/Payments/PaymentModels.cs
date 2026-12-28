using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using Zed.Core.Documents;

namespace Zed.Portal.Features.Payments;

/// <summary>Certification levels paid through the dashboard (Msme flags IsBronzePaymentDone etc.).</summary>
public static partial class Certifications
{
    public static readonly string[] Paid = ["Bronze", "Silver", "Gold"];

    public static string? Canonical(string? value) =>
        Paid.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The levels an MSME applies and pays for: the three, ZED-X (code ZEDX; migrations 0028 / 0029) and, since 2026-11-08,
    /// every level the Admin added (Zed.Core.Data.LevelRegistry); also their surveillance (<see cref="CanonicalSurveillance"/>).
    /// </summary>
    public static string[] Applicable => [.. LevelRegistry.Codes];

    public static string? CanonicalApplicable(string? value) =>
        value is not null && value.Trim().Length == value.Length ? LevelRegistry.Canonical(value) : null;

    /// <summary>A V4 level (not Bronze / Silver / Gold): ZED-X and the levels the Admin added.</summary>
    public static bool IsV4(string? level) => LevelRegistry.IsV4(level);

    /// <summary>
    /// The levels whose surveillance is paid on the dashboard: the three, and ZED-X (migrations 0032 / 0033; its schedule
    /// and flags are V4's, <see cref="LevelSurveillance"/>).
    /// </summary>
    public static string? CanonicalSurveillance(string? value) => CanonicalApplicable(value);

    /// <summary>A level the MSME may apply for now: known and enabled by the Admin (Administration → Certification Levels).
    /// 2026-12-03: with <paramref name="zedId"/>, also open to the unit's sector (<see cref="ClosedToUnitAsync"/>).</summary>
    public static async Task<string?> OpenForApplyingAsync(ISqlExecutor db, string? value, ILogger log, CancellationToken ct, string? zedId = null) =>
        CanonicalApplicable(value) is { } code && (await CertLevels.CertificationLevels.FindAsync(db, code, log, ct))?.IsEnabled == true
        && (zedId is null || await ClosedToUnitAsync(db, zedId, code, log, ct) is null) ? code : null;

    /// <summary>
    /// 2026-12-03: why the unit may not apply for the level, when the Admin opened it to the other category only (Manufacturing
    /// or Services: <see cref="CertLevels.LevelOpenTo"/>); null when it may (also when the unit's sector type is not known).
    /// </summary>
    public static async Task<string?> ClosedToUnitAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        if (await CertLevels.LevelOpenTo.OfAsync(db, level, log, ct) is not { } only) return null;
        var category = await Staff.Users.UserSectorActivity.UnitCategoryAsync(db, zedId, log, ct);
        return CertLevels.LevelOpenTo.Opens(only, category) ? null : CertLevels.LevelOpenTo.Refused;
    }

    /// <summary>A level started and not yet certified (the old dashboard's conditions: Bronze 1–5 or 7, the others 1–15 or 17).
    /// 2026-11-08: a V4 level assessed at the desktop only follows Bronze's numbers.</summary>
    /// 2026-11-15: with <paramref name="certified"/> (the unit's certified levels, by record) the answer does not depend on the
    /// level's flow: started (1 to 17, not 16) and not certified; a desktop-certified unit is at 6, a visit's at 16.
    public static bool InProgress(string level, int status, IReadOnlySet<string>? certified = null) =>
        certified is not null
            ? status > 0 && status <= 17 && status != 16 && !certified.Contains(level)
            : LevelRegistry.IsDesktop(level) ? status > 0 && (status < 6 || status == 7) : status > 0 && (status < 16 || status == 17);

    /// <summary>The unit's records at a certified status, with their certificate numbers (Documents.DocumentLevels.IsCertifiedRecord decides).</summary>
    internal const string CertifiedLevelsSql =
        "SELECT Certification, CertificationStatus, DaCertificateNo, CertificationPhase FROM dbo.MsmeCertifications " +
        "WHERE ZedId = @ZedId AND CertificationStatus IN (6, 16);";

    public sealed record CertifiedLevel(string? Certification, int? CertificationStatus = null, string? DaCertificateNo = null, string? CertificationPhase = null);

    /// <summary>Null when the records cannot be read (then the levels' flows decide, as before).</summary>
    public static async Task<IReadOnlySet<string>?> CertifiedLevelsAsync(ISqlExecutor db, string zedId, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<CertifiedLevel>(CertifiedLevelsSql, new { ZedId = zedId }, ct))
                .Where(r => r.Certification is { Length: > 0 } c
                            && Documents.DocumentLevels.IsCertifiedRecord(r.CertificationStatus, r.DaCertificateNo, r.CertificationPhase))
                .Select(r => r.Certification!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase) is { Count: > 0 } set
                    ? set
                    // None certified: the levels' flows give the same answers for units on the way.
                    : null;
        }
        catch (System.Data.Common.DbException)
        {
            return null;
        }
    }

    /// <summary>
    /// The level that keeps <paramref name="cert"/> from being applied for. Two certifications never run at once: ZED-X and
    /// Bronze/Silver/Gold exclude each other while one of them is in progress. ZED-X is the highest level, so once it is
    /// certified (16, or 17 as Gold's) the three are closed, as Gold certified closes Bronze and Silver. The dashboard greys the
    /// card out on the same conditions (dashboard.ts levelDisabled); Bronze/Silver/Gold among themselves keep the old page's
    /// rules, checked in the browser only as before.
    /// </summary>
    public static string? BlockedBy(string cert, IReadOnlyDictionary<string, int> statuses, IReadOnlySet<string>? certified = null)
    {
        int S(string l) => statuses.TryGetValue(l, out var s) ? s : 0;
        if (S(cert) >= 1) return null;   // already applied: the checkout refuses it (AlreadyPaidAsync, the payment procedures)
        // 2026-11-08: every V4 level as ZED-X. A V4 level waits for the three and for another V4 level in progress; the three
        // are closed by a V4 level in progress or certified.
        if (IsV4(cert))
            return Paid.FirstOrDefault(l => InProgress(l, S(l), certified))
                ?? statuses.Keys.Where(l => IsV4(l) && !string.Equals(l, cert, StringComparison.OrdinalIgnoreCase)).OrderBy(l => l == LevelRegistry.ZedX ? 0 : 1)
                    .FirstOrDefault(l => InProgress(l, S(l), certified));
        if (statuses.Keys.Where(IsV4).OrderBy(l => l == LevelRegistry.ZedX ? 0 : 1).FirstOrDefault(l => S(l) > 0) is { } v4) return v4;
        // 2026-11-27 (permissions review): Bronze/Silver/Gold among themselves, the dashboard's rules (levelDisabled), now also
        // on the server so a checkout or app payment cannot start a level the card keeps closed. Bronze: closed once Silver or
        // Gold has been applied for (1-17). Silver: while Bronze is in progress, or once Gold has been applied for. Gold: while
        // Bronze or Silver is in progress.
        bool Applied(string l) => S(l) is >= 1 and <= 17;
        return Canonical(cert) switch
        {
            "Bronze" => Applied("Silver") ? "Silver" : Applied("Gold") ? "Gold" : null,
            "Silver" => InProgress("Bronze", S("Bronze"), certified) ? "Bronze" : Applied("Gold") ? "Gold" : null,
            "Gold" => InProgress("Silver", S("Silver"), certified) ? "Silver" : InProgress("Bronze", S("Bronze"), certified) ? "Bronze" : null,
            _ => null,
        };
    }

    /// <summary>
    /// <see cref="BlockedBy"/> for the unit, as a message to show; null when the level may be applied for. The statuses are
    /// the dashboard's: SP_MSME_GET_DETAILS for the three, the certification row or payment flag for ZED-X.
    /// </summary>
    public static async Task<string?> OtherLevelInProgressAsync(ISqlExecutor db, string zedId, string cert, ILogger log, CancellationToken ct)
    {
        // 2026-12-17 (the user: "if higher level certification rewarded to any MSME or applicant, he cannot go to the lower
        // certification"): first, a level below the unit's highest valid certificate, or one it holds already (BlockedBy skips a
        // level with a record of its own, and the checkout refused it only at zero amount or for a V4 level).
        if (await ClosedByCertificateAsync(db, zedId, cert, ct) is { } closed) return closed;
        var sets = await db.QueryProcMultipleAsync("SP_MSME_GET_DETAILS", new { ZedId = zedId, CertificationType = (string?)null }, ct);
        var row = sets[2].FirstOrDefault();
        var statuses = Paid.ToDictionary(l => l, l => int.TryParse(row?.Text(l + "Status"), out var s) ? s : 0);
        // Every V4 level (ZED-X and the levels the Admin added): its certification row or payment flag.
        foreach (var level in LevelRegistry.V4Codes)
        {
            var s = await V4LevelStatus.ReadAsync(db, zedId, level, log, ct);
            statuses[level] = s.Status ?? s.PaymentDone;
        }
        var certified = await CertifiedLevelsAsync(db, zedId, ct);
        return BlockedBy(cert, statuses, certified) switch
        {
            null => null,
            var other when InProgress(other, statuses[other], certified) =>
                $"{LevelName(cert)} certification cannot be applied for while your {LevelName(other)} certification is in progress.",
            LevelRegistry.ZedX => $"{LevelName(cert)} certification cannot be applied for: your unit is certified at ZED-X, the highest level.",
            var other when statuses[other] == 16 || certified?.Contains(other) == true =>
                $"{LevelName(cert)} certification cannot be applied for: your unit is certified at {LevelName(other)}.",
            // 2026-11-27: Bronze once Silver or Gold has been applied for, Silver once Gold has (dashboard rules).
            var other => $"{LevelName(cert)} certification cannot be applied for once {LevelName(other)} certification has been applied for.",
        };
    }

    private static string LevelName(string level) => LevelRegistry.NameOf(level);

    /// <summary>
    /// 2026-12-17: the unit's certificates that still stand: certified records (<see cref="Documents.DocumentLevels.IsCertifiedRecord"/>:
    /// 16, or 6 with its desktop certificate or phase), ACTIVE or UPGRADED by a higher level (or SUSPENDED), not EXPIRED or
    /// WITHDRAWN. The unit's own records and the copies kept while a level is re-certified (ZedId_R_n: the certificate still
    /// stands until the new one is awarded); not a rejected copy (ZedId_D_n).
    /// </summary>
    /// <remarks>
    /// 2026-12-18 (Admin review V1): expired by the one validity rule (<see cref="Documents.CertificateValidity"/>, SQL
    /// dbo.FN_V4_CERTIFICATE_STATUS: certified on + the level's months, by date), not by the EXPIRED flag alone, which the old
    /// 3-year job left on certificates still valid.
    /// </remarks>
    public const string ValidCertificatesSql =
        "SELECT C.Certification, C.CertificationStatus, C.DaCertificateNo, C.CertificationPhase FROM dbo.MsmeCertifications C " +
        "WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @ZedId + '[_]R[_]%') AND C.CertificationStatus IN (6, 16) " +
        "AND " + Documents.CertificateValidity.StatusSql + " NOT IN ('EXPIRED', 'WITHDRAWN');";

    /// <summary>
    /// 2026-12-18 (the user: "if he already certified at higher level, he can never apply for lower level. However, if rejected,
    /// he can"): every certificate the unit was awarded, whatever its phase now (expired and withdrawn too): the unit's own
    /// certified records and the copies kept while a level is re-certified (ZedId_R_n); not a rejected case (ZedId_D_n, never
    /// certified).
    /// </summary>
    public const string HeldCertificatesSql =
        "SELECT C.Certification, C.CertificationStatus, C.DaCertificateNo, C.CertificationPhase FROM dbo.MsmeCertifications C " +
        "WHERE (C.ZedId = @ZedId OR C.ZedId LIKE @ZedId + '[_]R[_]%') AND C.CertificationStatus IN (6, 16);";

    /// <summary>The highest level the unit was ever certified at (<see cref="HeldCertificatesSql"/>); null when never certified.</summary>
    public static async Task<string?> HighestHeldAsync(ISqlExecutor db, string zedId, CancellationToken ct) =>
        Highest(await db.QuerySqlAsync<CertifiedLevel>(HeldCertificatesSql,
            new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct));

    /// <summary>A level's place in the order of levels (Administration → Certification Levels: Bronze, Silver, Gold, ZED-X, ...).</summary>
    public static int Rank(string? level) => LevelRegistry.Find(level)?.OrderNo ?? int.MinValue;

    /// <summary>The highest level among <paramref name="rows"/> that is a valid certificate; null when none.</summary>
    public static string? Highest(IEnumerable<CertifiedLevel> rows) =>
        rows.Where(r => Documents.DocumentLevels.IsCertifiedRecord(r.CertificationStatus, r.DaCertificateNo, r.CertificationPhase)
                        && LevelRegistry.Canonical(r.Certification?.Trim()) is not null)
            .Select(r => LevelRegistry.Canonical(r.Certification!.Trim())!)
            .OrderByDescending(Rank).FirstOrDefault();

    /// <summary>The unit's highest valid certificate (<see cref="ValidCertificatesSql"/>); null when it holds none.</summary>
    public static async Task<string?> HighestCertificateAsync(ISqlExecutor db, string zedId, CancellationToken ct) =>
        Highest(await db.QuerySqlAsync<CertifiedLevel>(ValidCertificatesSql,
            new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct));

    /// <summary>2026-12-17: the unit's renewal of the level is open (SP_JOB_ENABLE_FOR_RE_CERTIFICATION; 2 once it is paid).</summary>
    public const string RenewalOpenSql =
        "SELECT COUNT(*) FROM dbo.MsmeBasicInformation WHERE ZedId = @ZedId AND ReCertification = 1 AND LTRIM(RTRIM(ReCertificationLevel)) = @Level;";

    /// <summary>
    /// 2026-12-17 (the user: no lower level after a higher certificate; a level the unit holds is renewed, not applied for
    /// again): why the unit's certificates close <paramref name="cert"/>, or null. A level below the highest valid certificate
    /// (<see cref="ValidCertificatesSql"/>); the level itself while its certificate stands, unless its renewal is open. An expired,
    /// withdrawn or rejected level (only ZedId_D_n copies) stays open.
    /// 2026-12-18: a level below any level the unit was ever certified at (<see cref="HighestHeldAsync"/>: expired or withdrawn
    /// too) stays closed; only a rejected application of the higher level leaves the lower ones open.
    /// </summary>
    public static async Task<string?> ClosedByCertificateAsync(ISqlExecutor db, string zedId, string cert, CancellationToken ct)
    {
        if (await HighestHeldAsync(db, zedId, ct) is { } held && Rank(held) > Rank(cert)) return CertifiedHigherMessage(cert, held);
        var rows = await db.QuerySqlAsync<CertifiedLevel>(ValidCertificatesSql,
            new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct);
        if (Highest(rows) is not { } highest) return null;
        if (Rank(highest) > Rank(cert)) return CertifiedHigherMessage(cert, highest);
        if (!string.Equals(highest, LevelRegistry.Canonical(cert) ?? cert, StringComparison.OrdinalIgnoreCase)) return null;
        return await RenewalOpenAsync(db, zedId, cert, ct) ? null : AlreadyCertifiedMessage(cert);
    }

    /// <summary>
    /// 2026-12-17: the renewal of the level is open and not paid yet (<see cref="RenewalOpenSql"/>). Its gateway payment is a new
    /// one: the payment procedure keeps the earlier case aside (SP_RESET_FOR_RE_CERTIFICATION) and the level starts again.
    /// </summary>
    public static async Task<bool> RenewalOpenAsync(ISqlExecutor db, string zedId, string cert, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(RenewalOpenSql,
            new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 }, Level = new Dapper.DbString { Value = cert, IsAnsi = true, Length = 100 } }, ct))
        .FirstOrDefault() > 0;

    public static string AlreadyCertifiedMessage(string cert) =>
        $"{LevelName(cert)} certification cannot be applied for: your unit is already certified at {LevelName(cert)}. It can be renewed once its renewal opens.";

    public static string CertifiedHigherMessage(string cert, string higher) =>
        $"{LevelName(cert)} certification cannot be applied for: your unit is certified at {LevelName(higher)}.";

    /// <summary>
    /// The level is already paid or applied for: no new payment of it may be recorded. The legacy zero-amount procedure
    /// refuses only Bronze / Silver / Gold (Is{Level}PaymentDone) and records ZED-X again on every call (another
    /// MsmePaymentInfo row, the questionnaire copied again), so ZED-X is checked here: a recorded payment or a certification
    /// row of the unit. Not Msme.IsZEDXPaymentDone: SP_V4_CERTIFICATION_PAID sets it only after a recorded payment, and the
    /// legacy rejection (which renames the rows to ZedId_D) leaves it set, so it would refuse a rejected unit's new
    /// application. For the three this is the zero procedure's own condition.
    /// 2026-11-08: every V4 level as ZED-X (its code is letters and digits, from the registry).
    internal static string PaidSql(string level) => IsV4(level)
        ? $"SELECT 1 WHERE EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo WHERE ZedId = @ZedId AND Certification = '{level}') " +
          $"OR EXISTS (SELECT 1 FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = '{level}');"
        : $"SELECT 1 FROM dbo.Msme M WHERE M.ZedId = @ZedId AND ISNULL(M.Is{level}PaymentDone, 0) = 1;";

    /// <summary>
    /// <see cref="PaidSql"/> for the unit. The level comes from <see cref="Applicable"/> only (it names the flag column).
    /// Fails closed: when the check cannot be read the level counts as paid.
    /// </summary>
    public static async Task<bool> AlreadyPaidAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        if (CanonicalApplicable(level) is not { } code) return true;
        try
        {
            return (await db.QuerySqlAsync<int>(PaidSql(code), new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct)).Count > 0;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogError(ex, "Payment state of {ZedId}/{Level} not read; the payment is refused", zedId, code);
            return true;
        }
    }


    [GeneratedRegex(@"^([0][1-9]|[1-2][0-9]|[3][0-8])[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")]
    public static partial Regex Gstin();

    [GeneratedRegex(@"^[A-Z]{4}[0-9]{5}[A-Z]$")]
    public static partial Regex Tan();

    [GeneratedRegex(@"^[A-Z]{5}[0-9]{4}[A-Z]$")]
    public static partial Regex Pan();

    /// <summary>Characters 3–12 of a GSTIN are the holder's PAN.</summary>
    public static string PanOf(string gstin) => gstin.Substring(2, 10);
}

/// <summary>One AssessmentFee / StateAssessmentFee row returned by SP_MSME_GET_PAYMENT_DETAILS.</summary>
public sealed class FeeOption(IDictionary<string, object?> row)
{
    public IDictionary<string, object?> Row { get; } = row;

    public string Id => Row.Text("Id");

    /// <summary>
    /// The checkout's refusal when <see cref="Due"/> cannot be read: a missing amount is never taken as nothing to pay.
    /// </summary>
    public const string Unreadable = "The fee amount could not be confirmed. Please contact zed.support@qcin.org.";

    /// <summary>An amount of the row; null when the column is missing, empty or not a number (never read as 0).</summary>
    public decimal? Amount(string field) =>
        Row.TryGetValue(field, out var v) && v is not null and not DBNull && decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture),
            NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

    /// <summary>ApplicantContributionAfterSubsidy: what decides the zero-amount path. Null when unreadable (the checkout is refused).</summary>
    public decimal? Due => Amount("ApplicantContributionAfterSubsidy");

    /// <summary>What the MSME pays: after subsidy, less TDS when TDS is deducted (same fields the old page used); null when unreadable.</summary>
    public decimal? Payable(string? tds) => tds switch
    {
        "1.5" => Amount("NetPaybleTds15"),
        "7.5" => Amount("NetPaybleTds75"),
        _ => Amount("ApplicantContributionAfterSubsidy"),
    };
}

/// <summary>The payment summary lines, as on the old dashboard summary, receipt page and e-mail.</summary>
public static class PaymentSummary
{
    private static string V(IDictionary<string, object?> r, string c) =>
        r.TryGetValue(c, out var v) && v is not null and not DBNull ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

    /// <summary>
    /// 2026-12-17 (the handholding test found it on the handholding receipt; the same here): the Andhra Pradesh state subsidy is the
    /// amount the state pays on top of the central subsidy, as the payment page, the reports and the dashboards show it
    /// (MsmePaymentInfo.StateContributionAfterSubsidy), not SP_MSME_GET_DETAILS's state percentage of the whole fee (StateSubsidy, or
    /// StateSubsidyCoupon of the fee after the joining reward), which overstated it. The procedure's figure (<paramref name="fallback"/>)
    /// only for a record without the share. Null when there is none.
    /// </summary>
    internal static string? StateShare(IDictionary<string, object?> p, string fallback)
    {
        if (decimal.TryParse(V(p, "StateContributionAfterSubsidy"), NumberStyles.Number, CultureInfo.InvariantCulture, out var share) && share > 0)
            return share.ToString("0.##", CultureInfo.InvariantCulture);
        return V(p, fallback) is { Length: > 0 } old && old != "0" && V(p, "StateContributionAfterSubsidy").Length == 0 ? old : null;
    }

    /// <summary>
    /// 2026-12-17 (certification test: "₹ 47200.00", "- ₹ 37760"): every amount of the mail and the receipt in Indian digit
    /// grouping with two decimals (₹ 47,200.00), as the handholding receipt (<see cref="Consultancy.ConsultancyPaymentSummary.Inr"/>).
    /// </summary>
    internal static string Inr(string v) => Consultancy.ConsultancyPaymentSummary.Inr(v);

    /// <summary>
    /// 2026-12-24 (the user: other states may give a subsidy too): "Andhra Pradesh Govt. Subsidy", with the name of the state of the
    /// unit's plant (Msme.PStateName, written in capitals); "State Govt. Subsidy" when it is not known.
    /// </summary>
    internal static string StateLabel(string? state) =>
        (string.IsNullOrWhiteSpace(state) ? "State" : StateName(state)) + " Govt. Subsidy ";

    /// <summary>A state name of the masters (in capitals) as it is written: "ANDHRA PRADESH" → "Andhra Pradesh".</summary>
    internal static string StateName(string name) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Trim().ToLowerInvariant()).Replace(" And ", " and ", StringComparison.Ordinal);

    /// <summary>
    /// 2026-12-29 (the user, rule 8): the payment's invoice number, first on the receipt and in the mail of all three modules; no
    /// line for a payment made while invoices were off.
    /// </summary>
    internal static IEnumerable<SummaryLine> InvoiceNo(IDictionary<string, object?> p) =>
        (V(p, "TadaInvoiceNo") is { Length: > 0 } a ? a : V(p, "TaDaInvoiceNo")).Trim() is { Length: > 0 } number ? [new("Invoice Number", number)] : [];

    /// <param name="state">The state of the unit's plant, for the state subsidy's line.</param>
    public static List<SummaryLine> Lines(IDictionary<string, object?> p, string? state = null)
    {
        var lines = new List<SummaryLine>(InvoiceNo(p)) { new("Certification Fee", "₹ " + Inr(V(p, "Total"))) };
        if (V(p, "UseCoupon") == "Yes")
        {
            lines.Add(new("Joining Reward", "- ₹ " + Inr(V(p, "Coupon"))));
            lines.Add(new("Final Certification Fee", "₹ " + Inr(V(p, "TotalAfterCoupon")), "(After adjusting joining reward)"));
            lines.Add(new("Subsidy " + V(p, "SubsidyLabel"), "- ₹ " + Inr(V(p, "SubsidyCoupon")), "(On final certification fee)"));
            if (StateShare(p, "StateSubsidyCoupon") is { } sc)
                lines.Add(new(StateLabel(state) + V(p, "StateSubsidyLabel"), "- ₹ " + Inr(sc), "(On final certification fee)"));
        }
        else
        {
            lines.Add(new("Final Certification Fee", "₹ " + Inr(V(p, "Total"))));
            lines.Add(new("Subsidy " + V(p, "SubsidyLabel"), "- ₹ " + Inr(V(p, "Subsidy"))));
            if (StateShare(p, "StateSubsidy") is { } ss)
                lines.Add(new(StateLabel(state) + V(p, "StateSubsidyLabel"), "- ₹ " + Inr(ss)));
        }
        lines.Add(new("Amount Payable", "₹ " + Inr(V(p, "ApplicantContributionAfterSubsidy"))));
        lines.Add(new("Amount", "₹ " + Inr(V(p, "SubsidyAmount"))));
        lines.Add(new("GST(18%)", "₹ " + Inr(V(p, "GstAfterSubsidy"))));
        if (V(p, "TdsDeductible") == "Yes")
        {
            var tds = V(p, "Tds");
            if (tds == "1.5") lines.Add(new("TDS Deducted (2%)", "₹ " + Inr(V(p, "Tds15"))));
            else if (tds == "7.5") lines.Add(new("TDS Deducted (10%)", "₹ " + Inr(V(p, "Tds75"))));
            lines.Add(new("Net Payable Amount", "₹ " + Inr(tds == "7.5" ? V(p, "NetPaybleTds75") : V(p, "NetPaybleTds15")), Bold: true));
        }
        else
        {
            lines.Add(new("Net Payable Amount", "₹ " + Inr(V(p, "ApplicantContributionAfterSubsidy")), Bold: true));
        }
        return lines;
    }
}
