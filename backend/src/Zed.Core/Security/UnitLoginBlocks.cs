using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Security;

/// <summary>
/// 2027-01-02 (the user on rules 103 / 110: an applicant is blocked when the unit has shifted or closed; migration 0326): why a blocked
/// unit cannot sign in, on the web and in the ZED MSME app. Only with the right password, so a refusal never tells a stranger that a
/// ZED ID exists or is blocked.
/// </summary>
public static class UnitLoginBlocks
{
    public const string Shifted = "SHIFTED", Closed = "CLOSED", Complaint = "COMPLAINT", Other = "OTHER";

    public const string Sql =
        "SELECT TOP (1) M.BlockReason AS Reason, M.ShiftedToZedId FROM ZEDCS_V2_LIVE.dbo.Users U JOIN ZEDCS_V2_LIVE.dbo.Msme M ON M.ZedId = U.UserId " +
        "WHERE U.UserId = @UserId AND U.RoleId = 5 AND U.Password = @Password AND M.BlockedOn IS NOT NULL;";

    public sealed record Row(string? Reason, string? ShiftedToZedId);

    /// <param name="procedurePassword">The password as the login procedure compares it.</param>
    public static async Task<string?> MessageAsync(ISqlExecutor db, string userId, string? procedurePassword, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrEmpty(procedurePassword)) return null;
        try
        {
            var row = (await db.QuerySqlAsync<Row>(Sql, new { UserId = userId.Trim(), Password = procedurePassword }, ct)).FirstOrDefault();
            return row is null ? null : Message(row.Reason, row.ShiftedToZedId);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return null; // Before migration 0326.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Block of {UserId} not read for the sign-in message", userId);
            return null;
        }
    }

    public static string Message(string? reason, string? shiftedTo) => reason switch
    {
        Shifted when !string.IsNullOrWhiteSpace(shiftedTo) =>
            $"This login is blocked because the unit has shifted to a new location. Please sign in with the new ZED ID {shiftedTo.Trim()}.",
        Closed => "This login is blocked because the unit is closed. Please contact the ZED team.",
        _ => "This login is blocked. Please contact the ZED team.",
    };
}
