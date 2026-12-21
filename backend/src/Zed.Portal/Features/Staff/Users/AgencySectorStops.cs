using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Templates;

namespace Zed.Portal.Features.Staff.Users;

/// <summary>
/// 2026-12-21 (the user chose option B: "a single-sector Master Admin shouldn't be able to stop the other sector's work"): a Master
/// Admin (or its sub-user) limited to one sector who blocks an agency (Consultant Organisation) that serves both sectors stops only
/// the new cases of its own sector for that agency: the agency still signs in and keeps all its work, that sector's allotted cases
/// included (2026-12-21: also an agency serving only that sector). Only a login covering both sectors blocks the agency's login (<see cref="LoginUserScope.StopSectorOf"/>).
/// <para>
/// Kept on the legacy dbo.Users row (migration 0261, all three databases): {Sector}StoppedOn (set = stopped), {Sector}StoppedUntil
/// (NULL = lifetime) and {Sector}StopReason, for Manufacturing and Services. dbo.FN_V4_OWNER_COVERS (an agency's: the round robins,
/// FN_V4_AGENCY_ELIGIBLE, the facilitator list and FinalSubmit check of the app, the Allot lists, Surveillance's round robin, the
/// handholding CO allotment) leaves a stopped agency out of every new case of that sector while the stop lasts. On main the
/// agency's copy in ZED_SURVEILLANCE is stopped and resumed too, as SP_BLOCK_UNBLOCK_USER blocks it there. The history
/// (dbo.UserBlockHistory 'SectorStopped' / 'SectorResumed', the sector in Details) and the SPOC's mail (<see cref="StaffSectorStopEmail"/>)
/// follow every stop and resume; a timed stop ends at its date (<see cref="LiftEndedAsync"/>, run by the block expiry sweep).
/// </para>
/// </summary>
public static class AgencySectorStops
{
    public const string Stopped = "SectorStopped";
    public const string Resumed = "SectorResumed";
    /// <summary>The history Details field of the sector (<see cref="AccountChange"/>).</summary>
    public const string Field = "stoppedSector";

    /// <param name="Since">When the stop began.</param>
    /// <param name="Until">The day new cases come again (null = until resumed by hand).</param>
    public sealed record Stop(string Sector, DateTime? Since, DateTime? Until, string? Reason);

    public sealed class StopRow
    {
        public string? UserId { get; init; }
        public DateTime? ManufacturingStoppedOn { get; init; }
        public DateTime? ManufacturingStoppedUntil { get; init; }
        public string? ManufacturingStopReason { get; init; }
        public DateTime? ServicesStoppedOn { get; init; }
        public DateTime? ServicesStoppedUntil { get; init; }
        public string? ServicesStopReason { get; init; }
    }

    internal const string ListSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, ManufacturingStoppedOn, ManufacturingStoppedUntil, ManufacturingStopReason, " +
        "ServicesStoppedOn, ServicesStoppedUntil, ServicesStopReason FROM dbo.Users " +
        "WHERE RoleId = 2 AND (ManufacturingStoppedOn IS NOT NULL OR ServicesStoppedOn IS NOT NULL);";

    // The statements of each sector (fixed text: the sector picks one, never builds one).
    internal const string StopManufacturingSql =
        "UPDATE dbo.Users SET ManufacturingStoppedOn = GETDATE(), ManufacturingStoppedUntil = @Until, ManufacturingStopReason = @Reason " +
        "WHERE UserId = @UserId AND RoleId = 2;";
    internal const string StopServicesSql =
        "UPDATE dbo.Users SET ServicesStoppedOn = GETDATE(), ServicesStoppedUntil = @Until, ServicesStopReason = @Reason " +
        "WHERE UserId = @UserId AND RoleId = 2;";
    internal const string ResumeManufacturingSql =
        "UPDATE dbo.Users SET ManufacturingStoppedOn = NULL, ManufacturingStoppedUntil = NULL, ManufacturingStopReason = NULL " +
        "WHERE UserId = @UserId AND RoleId = 2;";
    internal const string ResumeServicesSql =
        "UPDATE dbo.Users SET ServicesStoppedOn = NULL, ServicesStoppedUntil = NULL, ServicesStopReason = NULL " +
        "WHERE UserId = @UserId AND RoleId = 2;";

    /// <summary>On main: the same statement on the agency's copy in ZED_SURVEILLANCE (when migration 0261 is there).</summary>
    internal static string SurveillanceCopy(string statement, string column) =>
        "IF EXISTS (SELECT 1 FROM ZED_SURVEILLANCE.sys.columns WHERE object_id = OBJECT_ID('ZED_SURVEILLANCE.dbo.Users') AND name = '" + column + "') " +
        "EXEC ZED_SURVEILLANCE.sys.sp_executesql N'" + statement.Replace("'", "''", StringComparison.Ordinal) + "', " +
        "N'@UserId varchar(50), @Until datetime, @Reason nvarchar(2000)', @UserId = @UserId, @Until = @Until, @Reason = @Reason;";

    internal static string StopSql(string sector, bool surveillanceCopy) =>
        sector == LoginScope.Manufacturing
            ? StopManufacturingSql + (surveillanceCopy ? SurveillanceCopy(StopManufacturingSql, "ManufacturingStoppedOn") : "")
            : StopServicesSql + (surveillanceCopy ? SurveillanceCopy(StopServicesSql, "ServicesStoppedOn") : "");

    internal static string ResumeSql(string sector, bool surveillanceCopy) =>
        sector == LoginScope.Manufacturing
            ? ResumeManufacturingSql + (surveillanceCopy ? SurveillanceCopy(ResumeManufacturingSql, "ManufacturingStoppedOn") : "")
            : ResumeServicesSql + (surveillanceCopy ? SurveillanceCopy(ResumeServicesSql, "ServicesStoppedOn") : "");

    internal const string HistorySql =
        "INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, Details, ActionBy, ActionByRole, ActionDate, BlockedUntil, BlockPeriod) " +
        "VALUES (@UserId, @RoleId, @Action, @Reason, @Details, @ActionBy, @ActionByRole, GETDATE(), @BlockedUntil, @BlockPeriod);";

    /// <summary>Agency ID → its sectors stopped now (a stop whose end has come is over, even before the sweep clears it).</summary>
    public static async Task<Dictionary<string, List<Stop>>> ListAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return ToMap(await db.QuerySqlAsync<StopRow>(ListSql, null, ct), DateTime.Now);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Agencies' sector stops not read (is migration 0261 applied?)");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static Dictionary<string, List<Stop>> ToMap(IEnumerable<StopRow> rows, DateTime now)
    {
        var map = new Dictionary<string, List<Stop>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows.Where(r => !string.IsNullOrWhiteSpace(r.UserId)))
        {
            var list = new List<Stop>();
            if (r.ManufacturingStoppedOn is not null && (r.ManufacturingStoppedUntil is null || r.ManufacturingStoppedUntil > now))
                list.Add(new(LoginScope.Manufacturing, r.ManufacturingStoppedOn, r.ManufacturingStoppedUntil, r.ManufacturingStopReason));
            if (r.ServicesStoppedOn is not null && (r.ServicesStoppedUntil is null || r.ServicesStoppedUntil > now))
                list.Add(new(LoginScope.Services, r.ServicesStoppedOn, r.ServicesStoppedUntil, r.ServicesStopReason));
            if (list.Count > 0) map[r.UserId!.Trim()] = list;
        }
        return map;
    }

    public static IReadOnlyList<Stop> Of(Dictionary<string, List<Stop>> map, string? agencyId) =>
        agencyId is not null && map.TryGetValue(agencyId.Trim(), out var list) ? list : [];

    /// <summary>The stopped sectors a login may resume: its own sector's, or every one for a login covering both.</summary>
    public static IReadOnlyList<string> Resumable(IReadOnlyList<Stop>? stops, LoginUserScope scope) =>
        (stops ?? []).Select(s => s.Sector).Where(s => scope.Scope.OneSector is null || s == scope.Scope.OneSector).ToList();

    /// <summary>A list row's SectorStops, StopSector and ResumableSectors.</summary>
    public static void AddTo(IDictionary<string, object?> row, Dictionary<string, List<Stop>> map, LoginUserScope scope, string? agencyId)
    {
        var stops = Of(map, agencyId);
        row["SectorStops"] = stops;
        row["StopSector"] = scope.StopSectorOf(agencyId);
        row["ResumableSectors"] = Resumable(stops, scope);
    }

    /// <summary>
    /// The sector an Unblock of this login resumes: a single-sector login, its own sector when that is stopped (else, the agency's
    /// login blocked before 2026-12-21: an unblock of the login, as before); a login covering both, the sector it asks for
    /// (<paramref name="requested"/>; none = an unblock of the login). Error: a sector it does not cover.
    /// </summary>
    public static (string? Sector, string? Error) ResumeOf(LoginUserScope scope, string? agencyId, string? requested, IReadOnlyList<Stop>? stops = null)
    {
        var asked = string.IsNullOrWhiteSpace(requested) ? null : LoginScope.CanonicalSector(requested);
        if (!string.IsNullOrWhiteSpace(requested) && asked is null) return (null, "Please choose Manufacturing or Services.");
        if (scope.StopSectorOf(agencyId) is { } own)
        {
            if (asked is not null && asked != own) return (null, $"Your login covers {own} MSMEs only, so it can resume {own} cases only.");
            return asked is null && stops is not null && !stops.Any(s => s.Sector == own) ? (null, null) : (own, null);
        }
        return (asked, null);
    }

    public static async Task<ActionResult<MessageResponse>> StopAsync(ControllerBase c, ISqlExecutor db, PortalHost host, StaffUserMail mail, ManagedUser agency,
        string sector, string reason, BlockPeriod period, string actor, ILogger log, CancellationToken ct)
    {
        if (Of(await ListAsync(db, log, ct), agency.UserId).Any(s => s.Sector == sector))
            return c.Problem400($"New {sector} cases are already stopped for this agency.");
        try
        {
            await db.ExecuteSqlAsync(StopSql(sector, host.System == PortalSystem.Main), new { UserId = agency.UserId.Trim(), period.Until, Reason = reason }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "{Sector} cases not stopped for agency {UserId} (is migration 0261 applied?)", sector, agency.UserId);
            return c.Problem400($"New {sector} cases could not be stopped. Please try again.");
        }
        log.LogInformation("{Sector} cases stopped for agency {UserId} by {Actor} {Period}", sector, agency.UserId, actor, period.Describe());
        await HistoryAsync(c, db, agency.UserId, Stopped, reason, sector, period, actor, log, ct);
        await MailAsync(mail, host, agency.Row.Text("Email"), agency.Row.Text("UserName"), agency.UserId, sector, resumed: false, reason,
            UntilText(period), ct);
        return new MessageResponse($"New {sector} cases stopped for the agency. Its login and its allotted cases are not affected.");
    }

    public static async Task<ActionResult<MessageResponse>> ResumeAsync(ControllerBase c, ISqlExecutor db, PortalHost host, StaffUserMail mail, ManagedUser agency,
        string sector, string reason, string actor, ILogger log, CancellationToken ct)
    {
        if (!Of(await ListAsync(db, log, ct), agency.UserId).Any(s => s.Sector == sector))
            return c.Problem400($"New {sector} cases are not stopped for this agency.");
        try
        {
            await db.ExecuteSqlAsync(ResumeSql(sector, host.System == PortalSystem.Main), new { UserId = agency.UserId.Trim(), Until = (DateTime?)null, Reason = (string?)null }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "{Sector} cases not resumed for agency {UserId}", sector, agency.UserId);
            return c.Problem400($"New {sector} cases could not be resumed. Please try again.");
        }
        log.LogInformation("{Sector} cases resumed for agency {UserId} by {Actor}", sector, agency.UserId, actor);
        await HistoryAsync(c, db, agency.UserId, Resumed, reason, sector, null, actor, log, ct);
        await MailAsync(mail, host, agency.Row.Text("Email"), agency.Row.Text("UserName"), agency.UserId, sector, resumed: true, reason, null, ct);
        return new MessageResponse($"New {sector} cases resumed for the agency.");
    }

    /// <summary>The mail's "Stopped until" line: "10 Mar 2027 (for 3 months); ..." / "Until resumed by an authorised user".</summary>
    internal static string UntilText(BlockPeriod period) =>
        period.Until is { } u
            ? BlockPeriod.Day(u) + (BlockPeriod.Describe(period.Key, u) is var d && d.StartsWith("for ", StringComparison.Ordinal) ? $" ({d[..d.IndexOf(',')]})" : "") +
              "; new cases of this sector come again automatically on that day"
            : "Until resumed by an authorised user";

    private static async Task HistoryAsync(ControllerBase c, ISqlExecutor db, string userId, string action, string reason, string sector, BlockPeriod? period,
        string actor, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(HistorySql, new
            {
                UserId = userId.Trim(), RoleId = (int)UserRole.Agency, Action = action,
                Reason = reason.Length > UserBlockHistory.ReasonLength ? reason[..UserBlockHistory.ReasonLength] : reason,
                Details = AccountChanges.ToJson([new AccountChange(Field, New: sector)]),
                ActionBy = StaffUserActions.HistoryActor(c, actor), ActionByRole = ZedUser.FromPrincipal(c.User)?.RoleId,
                BlockedUntil = period?.Until, BlockPeriod = period?.Key,
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "{Action} of {UserId} not recorded in its history (is migration 0261 applied?)", action, userId);
        }
    }

    private static async Task MailAsync(StaffUserMail mail, PortalHost host, string? email, string? name, string userId, string sector, bool resumed,
        string? reason, string? until, CancellationToken ct)
    {
        if (!StaffUserRules.IsEmail(email)) return;
        await mail.SendAsync<StaffSectorStopEmail>(email!,
            $"“MSME Sustainable (ZED) Certification” - New {sector} Cases " + (resumed ? "Resumed" : "Stopped") + " - " + userId.Trim(), new()
            {
                [nameof(StaffSectorStopEmail.UserName)] = string.IsNullOrWhiteSpace(name) ? userId.Trim() : name,
                [nameof(StaffSectorStopEmail.UserId)] = userId.Trim(),
                [nameof(StaffSectorStopEmail.Sector)] = sector,
                [nameof(StaffSectorStopEmail.Resumed)] = resumed,
                [nameof(StaffSectorStopEmail.Consultancy)] = host.IsConsultancy(),
                [nameof(StaffSectorStopEmail.Reason)] = reason,
                [nameof(StaffSectorStopEmail.StoppedUntil)] = until,
            }, ct);
    }

    public const string AutoReason = "Resumed automatically (stop period ended)";

    /// <summary>
    /// The timed stops whose end has come (all, or <c>@UserId</c>'s): cleared, a 'SectorResumed' history entry each; the rows to mail
    /// (on Surveillance not an agency main also has: main mails it when it resumes its own row).
    /// </summary>
    internal static string LiftSql(PortalSystem system)
    {
        var mail = system == PortalSystem.Surveillance
            ? "CASE WHEN EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.Users m WHERE m.UserId = e.UserId COLLATE DATABASE_DEFAULT) THEN 0 ELSE 1 END"
            : "1";
        return
            "SET NOCOUNT ON; " +
            "CREATE TABLE #Ended (UserId varchar(50) COLLATE DATABASE_DEFAULT NOT NULL, RoleId int NULL, Sector varchar(20) NOT NULL, Email nvarchar(max) NULL, UserName nvarchar(max) NULL); " +
            "UPDATE dbo.Users SET ManufacturingStoppedOn = NULL, ManufacturingStoppedUntil = NULL, ManufacturingStopReason = NULL " +
            "OUTPUT inserted.UserId, inserted.RoleId, 'Manufacturing', inserted.Email, inserted.UserName INTO #Ended " +
            "WHERE ManufacturingStoppedOn IS NOT NULL AND ManufacturingStoppedUntil IS NOT NULL AND ManufacturingStoppedUntil <= GETDATE() AND (@UserId IS NULL OR UserId = @UserId); " +
            "UPDATE dbo.Users SET ServicesStoppedOn = NULL, ServicesStoppedUntil = NULL, ServicesStopReason = NULL " +
            "OUTPUT inserted.UserId, inserted.RoleId, 'Services', inserted.Email, inserted.UserName INTO #Ended " +
            "WHERE ServicesStoppedOn IS NOT NULL AND ServicesStoppedUntil IS NOT NULL AND ServicesStoppedUntil <= GETDATE() AND (@UserId IS NULL OR UserId = @UserId); " +
            "INSERT INTO dbo.UserBlockHistory (UserId, RoleId, Action, Reason, Details, ActionBy, ActionByRole, ActionDate, BlockPeriod) " +
            "SELECT UserId, RoleId, 'SectorResumed', @Reason, N'[{\"field\":\"stoppedSector\",\"new\":\"' + Sector + N'\"}]', @Actor, NULL, GETDATE(), 'auto' FROM #Ended; " +
            $"SELECT e.UserId, e.Sector, e.Email, e.UserName, CAST({mail} AS bit) AS Mail FROM #Ended e;";
    }

    public sealed class EndedRow
    {
        public string? UserId { get; init; }
        public string? Sector { get; init; }
        public string? Email { get; init; }
        public string? UserName { get; init; }
        public bool Mail { get; init; }
    }

    /// <summary>Ends the timed stops whose end has come and mails each agency; the number ended. A failure is a warning.</summary>
    public static async Task<int> LiftEndedAsync(ISqlExecutor db, PortalHost host, StaffUserMail mail, string? userId, ILogger log, CancellationToken ct)
    {
        IReadOnlyList<EndedRow> ended;
        try
        {
            ended = await db.QuerySqlAsync<EndedRow>(LiftSql(host.System),
                new { UserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim(), Reason = AutoReason, Actor = BlockExpiry.Actor }, ct);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)
        {
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Ended sector stops were not lifted");
            return 0;
        }
        foreach (var e in ended.Where(e => !string.IsNullOrWhiteSpace(e.UserId) && e.Sector is not null))
        {
            log.LogInformation("{Sector} stop of agency {UserId} ended: resumed automatically", e.Sector, e.UserId);
            if (!e.Mail) continue;
            try
            {
                await MailAsync(mail, host, e.Email, e.UserName, e.UserId!, e.Sector!, resumed: true, AutoReason, null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Resume mail of {UserId} not sent", e.UserId);
            }
        }
        return ended.Count;
    }
}
