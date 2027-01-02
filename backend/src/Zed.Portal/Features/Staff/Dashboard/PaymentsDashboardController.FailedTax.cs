using Zed.Core.Data;
using Zed.Portal.Features.Payments;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2027-01-02 (old-versus-new rule 93, the user: "During the update of the status, please also ask for the GST number. Please also show
/// the respective PAN number and TAN number also with TDS percentage deducted ... GST number should be matches with the PAN number"):
/// the tax details of a failed transaction.
/// </summary>
public sealed partial class PaymentsDashboardController
{
    /// <summary>The GST code of the unit's state, the first two digits of its GST number (empty: not known).</summary>
    public const string GstStateCode = "GstStateCode";

    /// <summary>
    /// What the unit chose at the checkout. The failed list reads the TDS, GSTIN and TAN of the recorded payment, which a failed
    /// transaction does not have, so its columns were always empty.
    /// </summary>
    internal const string FailedTaxSql =
        "SELECT LTRIM(RTRIM(ZedId)) AS ZedId, TransactionId, LTRIM(RTRIM(Gstin)) AS Gstin, TdsDeductible, LTRIM(RTRIM(Tds)) AS Tds, " +
        "LTRIM(RTRIM(TanNumber)) AS TanNumber FROM dbo.PaymentGatewayTransactions WHERE PaymentStatus IS NULL;";

    internal const string SaveGstSql =
        "UPDATE dbo.PaymentGatewayTransactions SET Gstin = @Gstin, UnitGstin = 'Yes' WHERE ZedId = @ZedId AND TransactionId = @TransactionId " +
        "AND Certification = @Certification AND PaymentStatus IS NULL;";

    public sealed record FailedTaxRow(string? ZedId, string? TransactionId, string? Gstin, string? TdsDeductible, string? Tds, string? TanNumber);

    /// <summary>The TDS percentage of the stored choice (the codes are older than the rates: 1.5 is 2%, 7.5 is 10%); null: none deducted.</summary>
    internal static string? TdsPercent(string? deductible, string? tds) =>
        !string.Equals(deductible?.Trim(), "Yes", StringComparison.OrdinalIgnoreCase) ? null : tds?.Trim() switch { "1.5" => "2%", "7.5" => "10%", _ => null };

    private async Task AddTaxAsync(List<IDictionary<string, object?>> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var tax = (await db.QuerySqlAsync<FailedTaxRow>(FailedTaxSql, null, ct)).ToLookup(t => (t.ZedId?.ToUpperInvariant(), t.TransactionId));
        foreach (var r in rows)
        {
            r[GstStateCode] = StateCodeOf(r) ?? "";
            if (tax[(r.Text("ZedId").Trim().ToUpperInvariant(), r.Text("TransactionId"))].FirstOrDefault() is not { } t) continue;
            r["Tds"] = TdsPercent(t.TdsDeductible, t.Tds);
            r["GstinNumber"] = t.Gstin;
            r["TanNumber"] = t.TanNumber;
        }
    }

    private static string? StateCodeOf(IDictionary<string, object?> row) =>
        GstState.CodeOf(row.Text("PStateId") is { Length: > 0 } p && p != "0" ? p : row.Text("StateId"));

    /// <summary>
    /// The GST number to record (null: the transaction's own stays, or the unit has none). One that the unit gave at the checkout and that
    /// has its PAN is kept. Otherwise the number is asked: it must have the unit's PAN (characters 3 to 12) and its state's code, or the
    /// Admin says that the unit has no GST number.
    /// </summary>
    internal static (string? Gst, string? Error) GstOf(IDictionary<string, object?> row, string? entered, bool none)
    {
        var pan = row.Text("PanNo").Trim().ToUpperInvariant();
        var own = row.Text("Gstin").Trim().ToUpperInvariant();
        bool HasPan(string gstin) => gstin.Length == 15 && Certifications.PanOf(gstin) == pan;
        if (own.Length > 0 && (pan.Length == 0 || HasPan(own))) return (null, null);

        var gst = (entered ?? "").Trim().ToUpperInvariant();
        if (gst.Length == 0)
            return own.Length > 0 ? (null, $"The GST number of this transaction ({own}) does not have the unit's PAN {pan}. Please enter the right GST number.")
                : none ? (null, null) : (null, "Please enter the GST number, or tick that the unit has no GST number.");
        if (pan.Length == 0) return (null, "The unit's PAN is not available, so the GST number cannot be matched with it.");
        if (!HasPan(gst)) return (null, $"The GST number does not match the unit's PAN. It must have the PAN {pan} after the first two digits.");
        if (StateCodeOf(row) is { } code && !gst.StartsWith(code, StringComparison.Ordinal))
            return (null, $"The GST number of this unit starts with {code} (the code of its state). Please check the first two digits.");
        return (gst, null);
    }
}
