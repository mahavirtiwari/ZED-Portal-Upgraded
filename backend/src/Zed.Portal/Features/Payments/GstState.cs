using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Payments;

/// <summary>
/// 2026-12-23 (the user: "keep validations for GST number 2 digit with states"): the first two digits of a GSTIN are the GST code of
/// the state it is registered in, so a unit's GSTIN starts with the code of the state its plant is in. The payment pages get it with
/// the fee (<c>gstState</c>) and check it while the number is typed; <see cref="ProteanGstinVerifier"/> checks it for every payment,
/// the apps' included.
/// </summary>
/// <param name="Code">Two digits, e.g. "09".</param>
/// <param name="Name">The state's name.</param>
public sealed record GstState(string Code, string Name)
{
    /// <summary>
    /// GST codes are the LGD state codes, except for the states formed or merged since: Andhra Pradesh (37), Ladakh (38) and Dadra and
    /// Nagar Haveli and Daman and Diu (26). Codes 25 and 28 (Daman and Diu, undivided Andhra Pradesh) are no longer in use.
    /// </summary>
    public static string? CodeOf(string? stateId) => StateMaster.Code(stateId ?? "") switch
    {
        "28" => "37",
        "37" => "38",
        "38" or "25" or "26" => "26",
        var lgd when int.TryParse(lgd, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 36 =>
            n.ToString("00", CultureInfo.InvariantCulture),
        _ => null,
    };

    internal const string Sql =
        "SELECT TOP (1) CAST(ISNULL(NULLIF(PStateId, 0), StateId) AS varchar(10)) AS StateId, " +
        "CASE WHEN NULLIF(PStateId, 0) IS NULL THEN StateName ELSE PStateName END AS StateName FROM dbo.Msme WHERE ZedId = @ZedId;";

    private sealed record Row(string? StateId, string? StateName);

    /// <summary>The state of the unit's plant; null when it is not known (the digits are then only checked to be a state's).</summary>
    public static async Task<GstState?> OfUnitAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        try
        {
            var row = (await db.QuerySqlAsync<Row>(Sql, new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct)).FirstOrDefault();
            if (row is null || CodeOf(row.StateId) is not { } code) return null;
            var name = StateMaster.NameOf(row.StateId) ?? row.StateName?.Trim() ?? "";
            return new GstState(code, CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant()).Replace(" And ", " and ", StringComparison.Ordinal));
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The state of {ZedId} was not read; its GSTIN's state digits are not checked", zedId);
            return null;
        }
    }

    /// <summary>The refusal for a GSTIN of another state; null when it fits.</summary>
    public string? Refusal(string gstin) => gstin.StartsWith(Code, StringComparison.Ordinal) ? null
        : Name.Length > 0 ? $"The GSTIN of a unit in {Name} starts with {Code}. Please check the first two digits."
        : $"The GSTIN of this unit starts with {Code}. Please check the first two digits.";
}
