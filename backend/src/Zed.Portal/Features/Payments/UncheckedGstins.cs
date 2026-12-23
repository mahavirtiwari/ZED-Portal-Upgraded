using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Payments;

/// <summary>
/// 2026-12-23: the GSTINs accepted while the Admin had the GSTIN check switched off (<see cref="Zed.Core.Payments.GstinCheckSwitch"/>),
/// from main's GstDetails_Protean (also for the handholding and surveillance payments, whose GSTIN is checked on main). Payments
/// Received marks their payments "Not verified" until Protean confirms the GSTIN for that unit.
/// </summary>
public static class UncheckedGstins
{
    /// <summary>GstDetails_Protean.ErrorCode of such a row.</summary>
    public const string Code = "NOT_CHECKED";
    public const string Reason = "GSTIN not verified: the check was switched off by the Admin";

    public const string Sql =
        "SELECT N.ZedId, N.GSTIN AS Gstin, MIN(N.CreatedDate) AS Since FROM dbo.GstDetails_Protean N WITH (NOLOCK) WHERE N.ErrorCode = 'NOT_CHECKED' " +
        "AND NOT EXISTS (SELECT 1 FROM dbo.GstDetails_Protean V WITH (NOLOCK) WHERE V.ZedId = N.ZedId AND V.GSTIN = N.GSTIN AND V.Status = 'S' " +
        "AND V.ValidationMessage = 'Your Unit Details are Matched') GROUP BY N.ZedId, N.GSTIN;";

    public sealed record Row(string? ZedId, string? Gstin, DateTime? Since);

    /// <summary>When each (ZED ID, GSTIN) was first accepted without the check.</summary>
    public static async Task<IReadOnlyDictionary<(string ZedId, string Gstin), DateTime>> LoadAsync(ISqlExecutor? main, ILogger log, CancellationToken ct)
    {
        var found = new Dictionary<(string, string), DateTime>();
        if (main is null) return found;
        try
        {
            foreach (var r in await main.QuerySqlAsync<Row>(Sql, null, ct))
                found[Key(r.ZedId, r.Gstin)] = r.Since ?? DateTime.MinValue;
        }
        catch (DbException ex)
        {
            log.LogError(ex, "The GSTINs accepted without a check were not read; their payments are not marked");
        }
        return found;
    }

    public static (string, string) Key(string? zedId, string? gstin) =>
        ((zedId ?? "").Trim().ToUpperInvariant(), (gstin ?? "").Trim().ToUpperInvariant());
}
