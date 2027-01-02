using System.Data.Common;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Security;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Staff.Dashboard;

/// <summary>
/// 2027-01-02 (the user on rules 103 / 110, migration 0326): blocking an applicant. Deactivating a certified unit lowered the certified
/// numbers and its QR code was not found any more; a blocked unit cannot sign in, and everything else stays: certificates, payments,
/// reports and the dashboard numbers. A unit that has shifted names its new ZED ID; its old certificate reads "Unit shifted" on the QR
/// page. A unit that has paid or is certified can only be blocked, never deactivated. The block is main's (the unit signs in there).
/// </summary>
public sealed class UnitBlocks(ISqlExecutor db, ILogger<UnitBlocks> log)
{
    public static readonly string[] Reasons = [UnitLoginBlocks.Shifted, UnitLoginBlocks.Closed, UnitLoginBlocks.Complaint, UnitLoginBlocks.Other];

    /// <summary>The units of @Ids with a payment or a case on this portal (its own record or a copy kept of a renewal or rejection).</summary>
    public const string KeptSql =
        "SELECT LTRIM(RTRIM(M.ZedId)) FROM dbo.Msme M WHERE M.ZedId IN @Ids AND (EXISTS (SELECT 1 FROM dbo.MsmePaymentInfo P WHERE P.ZedId = M.ZedId) " +
        "OR EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = M.ZedId AND C.CertificationStatus >= 1) " +
        "OR EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId LIKE M.ZedId + '[_]%'));";

    private const string BlockColumns = "LTRIM(RTRIM(ZedId)) AS ZedId, BlockedOn, BlockedBy, BlockReason, BlockRemarks, ShiftedToZedId FROM ZEDCS_V2_LIVE.dbo.Msme ";
    public const string BlocksSql = "SELECT " + BlockColumns + "WHERE ZedId IN @Ids AND BlockedOn IS NOT NULL;";
    public const string AllBlockedSql = "SELECT LTRIM(RTRIM(ZedId)) FROM dbo.Msme WHERE BlockedOn IS NOT NULL;";

    public sealed record BlockRow(string? ZedId, DateTime? BlockedOn, string? BlockedBy, string? BlockReason, string? BlockRemarks, string? ShiftedToZedId);

    /// <summary>The unit at the new location: of the same enterprise (Udyam number or PAN).</summary>
    public const string NewUnitSql =
        "SELECT TOP (1) LTRIM(RTRIM(N.ZedId)) AS ZedId, N.PUnitName AS UnitName, N.PAddress AS Address, N.PStateName AS State, CAST(CASE WHEN N.BlockedOn IS NULL THEN 0 ELSE 1 END AS bit) AS Blocked, " +
        "CAST(CASE WHEN (NULLIF(LTRIM(RTRIM(NB.UdyogAadharNo)), '') = NULLIF(LTRIM(RTRIM(B.UdyogAadharNo)), '')) " +
        "OR (NULLIF(LTRIM(RTRIM(NB.PanNo)), '') = NULLIF(LTRIM(RTRIM(B.PanNo)), '')) THEN 1 ELSE 0 END AS bit) AS SameEnterprise " +
        "FROM dbo.Msme N JOIN dbo.MsmeBasicInformation NB ON NB.ZedId = N.ZedId LEFT JOIN dbo.MsmeBasicInformation B ON B.ZedId = @ZedId WHERE N.ZedId = @NewZedId;";

    public sealed record NewUnitRow(string? ZedId, string? UnitName, string? Address, string? State, bool Blocked, bool SameEnterprise);

    public sealed record NewUnit(string ZedId, string? UnitName, string? Address, string? State);

    public const string BlockSql = """
        SET XACT_ABORT ON;
        BEGIN TRAN;
        UPDATE M SET BlockedOn = GETDATE(), BlockedBy = @UserId, BlockReason = @Reason, BlockRemarks = @Remarks, ShiftedToZedId = @NewZedId,
            BlockLoginWasActive = CASE WHEN EXISTS (SELECT 1 FROM dbo.Users U WHERE U.UserId = M.ZedId AND U.RoleId = 5 AND U.IsActive = 1) THEN 1 ELSE 0 END
        FROM dbo.Msme M WHERE M.ZedId = @ZedId AND M.BlockedOn IS NULL;
        IF @@ROWCOUNT = 0 THROW 50330, 'This unit is blocked already, or it is not registered any more.', 1;
        UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @ZedId AND RoleId = 5;
        INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, ActionBy, ActionByRole, ActionDate) VALUES (@ZedId, 5, 'Blocked', @History, @UserId, @RoleId, GETDATE());
        INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, StatusType) VALUES (@ZedId, CONCAT('Login blocked by ', @UserId, '. ', @History), GETDATE(), 'StaffAction');
        IF @NewZedId IS NOT NULL
            INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, StatusType) VALUES (@NewZedId, CONCAT('This unit has shifted here from its old location, ZED ID ', @ZedId, '.'), GETDATE(), 'StaffAction');
        COMMIT TRAN;
        """;

    public const string UnblockSql = """
        SET XACT_ABORT ON;
        BEGIN TRAN;
        DECLARE @Active bit, @Old varchar(20);
        SELECT @Active = ISNULL(BlockLoginWasActive, 1), @Old = BlockReason FROM dbo.Msme WITH (UPDLOCK, HOLDLOCK) WHERE ZedId = @ZedId AND BlockedOn IS NOT NULL;
        IF @Old IS NULL THROW 50331, 'This unit is not blocked.', 1;
        UPDATE dbo.Msme SET BlockedOn = NULL, BlockedBy = NULL, BlockReason = NULL, BlockRemarks = NULL, ShiftedToZedId = NULL, BlockLoginWasActive = NULL WHERE ZedId = @ZedId;
        IF @Active = 1 UPDATE dbo.Users SET IsActive = 1 WHERE UserId = @ZedId AND RoleId = 5;
        INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, ActionBy, ActionByRole, ActionDate) VALUES (@ZedId, 5, 'Unblocked', @Remarks, @UserId, @RoleId, GETDATE());
        INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, StatusType) VALUES (@ZedId, CONCAT('Login unblocked by ', @UserId, '. Reason: ', @Remarks), GETDATE(), 'StaffAction');
        COMMIT TRAN;
        """;

    public static bool IsOwnMessage(SqlException ex) => ex.Number is 50330 or 50331;

    /// <summary>How a reason reads in the history.</summary>
    public static string ReasonText(string reason) => reason switch
    {
        UnitLoginBlocks.Shifted => "Shifted to a new location",
        UnitLoginBlocks.Closed => "Unit closed",
        UnitLoginBlocks.Complaint => "Complaint",
        _ => "Other reason",
    };

    private static object Ids(IEnumerable<string> ids) => new { Ids = ids.ToArray() };

    /// <summary>Whether the unit has paid or is certified on this portal: then it may be blocked only.</summary>
    public async Task<bool> IsKeptAsync(string zedId, CancellationToken ct) => (await db.QuerySqlAsync<string>(KeptSql, Ids([zedId]), ct)).Count > 0;

    public async Task<IReadOnlySet<string>> AllBlockedAsync(CancellationToken ct) =>
        (await db.QuerySqlAsync<string>(AllBlockedSql, null, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The new location's unit, or why it cannot be used.</summary>
    public async Task<(NewUnit? Unit, string? Error)> NewUnitAsync(string zedId, string newZedId, CancellationToken ct)
    {
        if (string.Equals(zedId, newZedId, StringComparison.OrdinalIgnoreCase)) return (null, "Please enter the new ZED ID of the unit, not the one you are blocking.");
        var row = (await db.QuerySqlAsync<NewUnitRow>(NewUnitSql, new { ZedId = AssessmentInput.Ansi(zedId), NewZedId = AssessmentInput.Ansi(newZedId) }, ct)).FirstOrDefault();
        if (row?.ZedId is null) return (null, "This ZED ID is not registered. The unit has to register at the new address first.");
        if (!row.SameEnterprise) return (null, "This ZED ID belongs to another enterprise: neither the Udyam number nor the PAN is the same.");
        return row.Blocked ? (null, "This ZED ID is blocked itself.") : (new NewUnit(row.ZedId, row.UnitName, row.Address, row.State), null);
    }

    public Task BlockAsync(string zedId, string reason, string remarks, string? newZedId, string userId, int roleId, CancellationToken ct) =>
        db.ExecuteSqlAsync(BlockSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Reason = AssessmentInput.Ansi(reason), Remarks = remarks, NewZedId = newZedId, UserId = userId, RoleId = roleId,
            History = $"{ReasonText(reason)}{(newZedId is null ? "" : $" (new ZED ID {newZedId})")}. Remarks: {remarks}",
        }, ct);

    public Task UnblockAsync(string zedId, string remarks, string userId, int roleId, CancellationToken ct) =>
        db.ExecuteSqlAsync(UnblockSql, new { ZedId = AssessmentInput.Ansi(zedId), Remarks = remarks, UserId = userId, RoleId = roleId }, ct);

    /// <summary>Adds Kept (paid or certified: no deactivation), BlockedOn, BlockReason and ShiftedToZedId, for an admin BlockedBy and BlockRemarks, to each row.</summary>
    public async Task MarkAsync(IReadOnlyList<Dictionary<string, object?>> rows, bool admin, CancellationToken ct)
    {
        static string Base(Dictionary<string, object?> r) => AssessmentInput.BaseZedId((r.TryGetValue("ZedId", out var v) ? v?.ToString() : null)?.Trim() ?? "");
        var ids = rows.Select(Base).Where(z => z.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var blocks = new Dictionary<string, BlockRow>(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? kept = new(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in ids.Chunk(500))
        {
            try
            {
                foreach (var b in await db.QuerySqlAsync<BlockRow>(BlocksSql, Ids(chunk), ct))
                    if (b.ZedId is { Length: > 0 } z) blocks[z] = b;
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Registered MSMEs: blocked units not read (migration 0326)");
            }
            try
            {
                if (admin && kept is not null) kept.UnionWith(await db.QuerySqlAsync<string>(KeptSql, Ids(chunk), ct));
            }
            catch (DbException ex)
            {
                // Not known: no deactivation is offered.
                log.LogWarning(ex, "Registered MSMEs: paid units not read");
                kept = null;
            }
        }
        foreach (var r in rows)
        {
            var id = Base(r);
            var b = blocks.GetValueOrDefault(id);
            r["Kept"] = kept is null || kept.Contains(id);
            r["BlockedOn"] = b?.BlockedOn;
            r["BlockReason"] = b?.BlockReason;
            r["ShiftedToZedId"] = b?.ShiftedToZedId;
            if (!admin) continue;
            r["BlockedBy"] = b?.BlockedBy;
            r["BlockRemarks"] = b?.BlockRemarks;
        }
    }
}
