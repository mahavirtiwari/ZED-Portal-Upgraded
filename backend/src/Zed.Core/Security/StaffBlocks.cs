using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Zed.Core.Http;

namespace Zed.Core.Security;

/// <summary>
/// 2026-12-10 (the user: "Please provide option for duration selection during the block of users ... with lifetime block also"):
/// how long a staff block lasts. <see cref="Until"/> is the start of the day the login works again (NULL = lifetime: only an
/// unblock by an authorised user brings it back). Kept in dbo.Users.BlockedUntil / dbo.V4SubUsers.BlockedUntil and, with the
/// choice (<see cref="Key"/>), in the 'Blocked' entry of dbo.UserBlockHistory (migration 0157).
/// </summary>
public sealed record BlockPeriod(string Key, DateTime? Until)
{
    public const string Lifetime = "lifetime";
    public const string Date = "date";

    /// <summary>The choices of the block pop-up, in its order.</summary>
    public static readonly IReadOnlyList<string> Keys = ["7d", "15d", "1m", "3m", "6m", "1y", Date, Lifetime];

    /// <summary>The furthest "until a date" may be.</summary>
    public const int MaxYears = 10;

    public static BlockPeriod Permanent { get; } = new(Lifetime, null);

    public bool IsLifetime => Until is null;

    /// <summary>
    /// The period of a block request: <paramref name="key"/> one of <see cref="Keys"/> (empty = lifetime, as every block was before
    /// 2026-12-10), <paramref name="until"/> the yyyy-MM-dd of "until a date" (a day after <paramref name="today"/>, at most
    /// <see cref="MaxYears"/> years ahead). Null, or the message that refuses it.
    /// </summary>
    public static string? TryParse(string? key, string? until, DateTime today, out BlockPeriod period)
    {
        period = Permanent;
        var day = today.Date;
        switch (key?.Trim().ToLowerInvariant())
        {
            case null or "" or Lifetime: return null;
            case "7d": period = new("7d", day.AddDays(7)); return null;
            case "15d": period = new("15d", day.AddDays(15)); return null;
            case "1m": period = new("1m", day.AddMonths(1)); return null;
            case "3m": period = new("3m", day.AddMonths(3)); return null;
            case "6m": period = new("6m", day.AddMonths(6)); return null;
            case "1y": period = new("1y", day.AddYears(1)); return null;
            case Date:
                if (!DateTime.TryParseExact(until?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return "Please choose the date until which the login is blocked.";
                if (d.Date <= day) return "Please choose a date after today.";
                if (d.Date > day.AddYears(MaxYears)) return $"Please choose a date within {MaxYears} years.";
                period = new(Date, d.Date);
                return null;
            default: return "Please choose how long the login is blocked.";
        }
    }

    /// <summary>The date as the pages and mails show it ("10 Mar 2027").</summary>
    public static string Day(DateTime value) => value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// The period in words for the mails and logs: "for 3 months, until 10 Mar 2027", "until 10 Mar 2027" (a date), "permanently".
    /// </summary>
    public string Describe() => Describe(Key, Until);

    public static string Describe(string? key, DateTime? until)
    {
        if (until is not { } u) return "permanently";
        var span = key switch
        {
            "7d" => "for 7 days, ",
            "15d" => "for 15 days, ",
            "1m" => "for 1 month, ",
            "3m" => "for 3 months, ",
            "6m" => "for 6 months, ",
            "1y" => "for 1 year, ",
            _ => "",
        };
        return span + "until " + Day(u);
    }
}

/// <summary>
/// 2026-12-10: the end of a timed block (<see cref="BlockPeriod"/>). A blocked login whose dbo.Users.BlockedUntil has come is made
/// active again, with an 'Unblocked' entry "Unblocked automatically (block period ended)" by <see cref="Actor"/> in
/// dbo.UserBlockHistory. That entry's BlockPeriod is <see cref="MailPeriod"/> until the portal's sweep has sent the unblock mail
/// (Features/Staff/Users/BlockExpirySweep.cs), then <see cref="AutoPeriod"/>: so an unblock at an app sign-in (the mobile host has
/// no mail templates) is mailed as well, once.
/// <para>
/// On main, SP_BLOCK_UNBLOCK_USER blocks the account's copy in ZED_SURVEILLANCE too, and the copy carries the same BlockedUntil:
/// main's unblock frees the copy as well (its own history entry, no mail). On Surveillance a login that main also has is unblocked
/// without a mail (main mails it when it unblocks its own row), so one mail is sent.
/// </para>
/// Before migration 0157 nothing happens (no column).
/// </summary>
public static class BlockExpiry
{
    public const string Actor = "System";
    public const string AutoReason = "Unblocked automatically (block period ended)";
    public const string AutoPeriod = "auto";
    public const string MailPeriod = "auto-mail";

    /// <summary>The other database that holds copies of this portal's logins.</summary>
    internal static string? Twin(PortalSystem system) => system == PortalSystem.Main ? "ZED_SURVEILLANCE" : null;

    /// <summary>
    /// 2027-01-02 (rule 81): an assessor whose person became active with another agency meanwhile stays blocked while either login is
    /// ticked for Bronze (a Bronze assessor works for one agency only); it comes back by itself once the other login is blocked.
    /// </summary>
    internal static readonly string BronzeElsewhereSql =
        $" AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Users A {Assessment.AssessorPerson.Identity("A")} CROSS JOIN ZEDCS_V2_LIVE.dbo.Users B {Assessment.AssessorPerson.Identity("B")} " +
        $"WHERE A.UserId = Users.UserId COLLATE DATABASE_DEFAULT AND A.RoleId = 3 AND B.RoleId = 3 AND B.IsActive = 1 AND B.UserId <> A.UserId " +
        $"AND ISNULL(B.CreatedBy, '') <> ISNULL(A.CreatedBy, '') AND (AP.Bronze = 1 OR BP.Bronze = 1) AND {Assessment.AssessorPerson.Same("A", "B")} " +
        // The incentive agencies' verification officers are not certified assessors.
        "AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Users I WHERE I.RoleId = 2 AND I.AgencyKind IN ('SchemeDesktop', 'SchemeOnsite') AND I.UserId IN (A.CreatedBy, B.CreatedBy)))";

    public static string LiftSql(PortalSystem system)
    {
        var mailKind = system == PortalSystem.Surveillance
            // A login of main too: main sends the mail when it unblocks its own row.
            ? "CASE WHEN EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Users m WHERE m.UserId = g.UserId COLLATE DATABASE_DEFAULT) THEN 'auto' ELSE 'auto-mail' END"
            : "'auto-mail'";
        var sql =
            "SET NOCOUNT ON; " +
            "CREATE TABLE #Lifted (UserId varchar(50) COLLATE DATABASE_DEFAULT NOT NULL, RoleId int NULL, WasUntil datetime NULL); " +
            "UPDATE dbo.Users SET IsActive = 1, BlockedUntil = NULL " +
            "OUTPUT inserted.UserId, inserted.RoleId, deleted.BlockedUntil INTO #Lifted (UserId, RoleId, WasUntil) " +
            "WHERE IsActive = 0 AND BlockedUntil IS NOT NULL AND BlockedUntil <= GETDATE() AND (@UserId IS NULL OR UserId = @UserId)" +
            (system == PortalSystem.Consultancy ? "" : BronzeElsewhereSql) + "; " +
            "INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, ActionBy, ActionByRole, ActionDate, BlockPeriod) " +
            $"SELECT g.UserId, g.RoleId, 'Unblocked', @Reason, @Actor, NULL, GETDATE(), {mailKind} FROM (SELECT UserId, MIN(RoleId) AS RoleId FROM #Lifted GROUP BY UserId) g; ";
        if (Twin(system) is { } twin)
            sql +=
                $"IF EXISTS (SELECT 1 FROM #Lifted) AND EXISTS (SELECT 1 FROM {twin}.sys.columns WHERE object_id = OBJECT_ID('{twin}.dbo.Users') AND name = 'BlockedUntil') " +
                "BEGIN " +
                "CREATE TABLE #Twin (UserId varchar(50) COLLATE DATABASE_DEFAULT NOT NULL, RoleId int NULL); " +
                $"EXEC sp_executesql N'UPDATE t SET IsActive = 1, BlockedUntil = NULL OUTPUT inserted.UserId, inserted.RoleId INTO #Twin (UserId, RoleId) FROM {twin}.dbo.Users t " +
                "JOIN #Lifted l ON l.UserId = t.UserId COLLATE DATABASE_DEFAULT AND l.WasUntil = t.BlockedUntil WHERE t.IsActive = 0;'; " +
                $"IF EXISTS (SELECT 1 FROM #Twin) AND EXISTS (SELECT 1 FROM {twin}.sys.columns WHERE object_id = OBJECT_ID('{twin}.dbo.UserBlockHistory') AND name = 'BlockPeriod') " +
                $"EXEC sp_executesql N'INSERT INTO {twin}.dbo.UserBlockHistory (UserId, RoleId, Action, Reason, ActionBy, ActionByRole, ActionDate, BlockPeriod) " +
                "SELECT UserId, MIN(RoleId), ''Unblocked'', @Reason, @Actor, NULL, GETDATE(), ''auto'' FROM #Twin GROUP BY UserId;', " +
                "N'@Reason nvarchar(2000), @Actor varchar(50)', @Reason = @Reason, @Actor = @Actor; " +
                "END ";
        return sql + "SELECT DISTINCT UserId FROM #Lifted;";
    }

    /// <summary>The sub-users whose block has ended (dbo.V4SubUsers has no history table: nothing else is recorded).</summary>
    public const string LiftSubUsersSql =
        "UPDATE dbo.V4SubUsers SET IsActive = 1, BlockedUntil = NULL, UpdatedBy = @Actor, UpdatedAt = SYSUTCDATETIME() OUTPUT inserted.UserId " +
        "WHERE IsActive = 0 AND BlockedUntil IS NOT NULL AND BlockedUntil <= GETDATE() AND (@UserId IS NULL OR UserId = @UserId);";

    /// <summary>
    /// Unblocks the logins (or the one <paramref name="userId"/>) whose block has ended, and their sub-users likewise; the user IDs
    /// unblocked. A failure is a warning (sign-in and lists go on as before).
    /// </summary>
    public static async Task<IReadOnlyList<string>> LiftAsync(ISqlExecutor db, PortalSystem system, string? userId, ILogger log, CancellationToken ct)
    {
        var lifted = new List<string>();
        var id = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        try
        {
            lifted.AddRange(await db.QuerySqlAsync<string>(LiftSql(system), new { UserId = id, Reason = AutoReason, Actor }, ct));
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            // Before migration 0157: no BlockedUntil, nothing to lift.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Ended blocks were not lifted ({UserId})", id ?? "all");
        }
        try
        {
            lifted.AddRange(await db.QuerySqlAsync<string>(LiftSubUsersSql, new { UserId = id, Actor }, ct));
        }
        catch (SqlException ex) when (ex.Number is 207 or 208) { }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Ended sub-user blocks were not lifted ({UserId})", id ?? "all");
        }
        foreach (var u in lifted) log.LogInformation("Block of {UserId} ended: unblocked automatically", u);
        return lifted;
    }

    /// <summary>
    /// For a refused sign-in: whether <paramref name="userId"/> with the password the login procedure checks
    /// (<paramref name="procedurePassword"/>, as the procedures compare it) is a blocked login, and until when (NULL = lifetime).
    /// Only with the right password, so a refusal never tells a stranger that an ID exists. Null when not blocked or unknown.
    /// </summary>
    public const string BlockedSql =
        "SELECT TOP (1) CAST(1 AS bit) AS Blocked, BlockedUntil FROM dbo.Users " +
        "WHERE UserId = @UserId AND Password = @Password AND ISNULL(IsActive, 0) = 0 ORDER BY BlockedUntil DESC;";

    private sealed class BlockedRow
    {
        public bool Blocked { get; init; }
        public DateTime? BlockedUntil { get; init; }
    }

    public sealed record BlockedLogin(DateTime? Until);

    public static async Task<BlockedLogin?> BlockedAsync(ISqlExecutor db, string userId, string? procedurePassword, ILogger log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrEmpty(procedurePassword)) return null;
        try
        {
            var row = (await db.QuerySqlAsync<BlockedRow>(BlockedSql, new { UserId = userId.Trim(), Password = procedurePassword }, ct)).FirstOrDefault();
            return row is { Blocked: true } ? new BlockedLogin(row.BlockedUntil) : null;
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Block of {UserId} not read for the sign-in message", userId);
            return null;
        }
    }

    /// <summary>The sign-in refusal of a blocked login: "Your login is blocked until 10 Mar 2027." / "... blocked permanently."</summary>
    public static string Message(DateTime? until) => until is { } u
        ? $"Your login is blocked until {BlockPeriod.Day(u)}. It works again from that day."
        : "Your login is blocked permanently. Only an unblock by an authorised user brings it back; please contact the ZED team.";
}
