using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Monitoring;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-04 (the product owner, approved): the agency acceptance window, on main and Surveillance. An assessment agency must accept a
/// unit allotted to it (allot its desktop assessor; at the site step its site assessor) or reject it within N calendar days of the
/// allotment (Admin → TAT → "Agency acceptance window": days per level, default <see cref="DefaultDays"/>, and the automatic
/// re-allotment switch, default on; <see cref="AgencyAcceptanceSettingsController"/>).
/// <list type="bullet">
/// <item>Waiting units: an agency set, not accepted or rejected (AcceptOrRejectDate, ReasonForRejection empty, as the legacy
/// procedures leave them after SP_ASSESSMENT_ALLOT_TO_AGENCY), at the desktop step without a desktop assessor or at the site step
/// without a site assessor (main: status 2 / 6; Surveillance: below 2 / 6, 8, its agency lists' statuses).</item>
/// <item>The window of each is stamped on its row (MsmeCertifications.AgencyWindow*, migration 0136): it starts at the agency's
/// allotment (its AgencyAllotmentHistory row when that is recent, else when it was first seen waiting) and is cleared once the unit
/// is accepted or rejected. Only units allotted after the feature started (V4Settings <see cref="StartKey"/>, written by the
/// migration, which stamped the units already waiting as older) are moved automatically; older overdue ones are listed for the
/// Master Admin's "Re-allot now" (<see cref="AgencyAcceptanceController"/>).</item>
/// <item>Reminders to the agency after day 1 and on the last day (Admin → Email Templates).</item>
/// <item>On expiry (<see cref="AgencyAcceptanceSweepService"/>, every 30 minutes) or the Master Admin's "Re-allot now": the unit is taken
/// back as an agency rejection with the system reason <see cref="ReasonText"/> (ReasonForRejection, LapsedAgencies, a MsmeHistory line,
/// the agency's Users.AcceptanceLapses), then <see cref="AgencyRejections.AfterRejectAsync"/> records it and re-allots it by round robin
/// (never to an agency that rejected or let it lapse; the allotment mail to the new agency). With no other agency it waits on the
/// Master Admin's Allot list as any rejection. The unit and the ZED team (the Master Admin's inbox) are told.</item>
/// </list>
/// <para>2026-12-15 (the user: "Same as agencies", migration 0179): on Consultancy too. A Consultant Organisation must accept a paid
/// handholding milestone allotted to it (allot its lead consultant, SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA) or reject it within the window;
/// each milestone row (NcCount) has its own window, started at its allotment line (MsmeHistory 'CoAlloted'). The lapse is taken back
/// as a rejection of that milestone and re-allotted by the round robin of 0122; the days per level are V4Settings
/// <see cref="DaysKeyPrefix"/>&lt;level&gt; (ZED_CONSULTANT's SectionTypes has no level flag). It counts in the organisation's rating
/// (measure acceptance).</para>
/// </summary>
public sealed class AgencyAcceptance(ISqlExecutor db, PortalHost host, IPortalSettings settings, AgencyRejections rejections, IServiceProvider services,
    ILogger<AgencyAcceptance> log)
{
    /// <summary>When the feature started (dbo.V4Settings, written once by migration 0136).</summary>
    public const string StartKey = "Allotment.AcceptanceWindowFrom";
    /// <summary>The Admin's automatic re-allotment switch: "false" = off; missing or anything else = on.</summary>
    public const string AutoKey = "Allotment.AcceptanceAutoReallot";
    public const int DefaultDays = 3;
    public const int MaxDays = 30;
    public const string HistoryType = "AgencyNotAccepted";
    public const string ReasonText = "Not accepted within the time limit";

    /// <summary>The system reason of a lapse (not in the Admin's list; agencies never pick it).</summary>
    public static readonly RejectionReason Reason = new("not-accepted", ReasonText, RejectionReasons.Auto);

    /// <summary>Consultancy: the window of each level (V4Settings key + level code; missing = <see cref="DefaultDays"/>).</summary>
    public const string DaysKeyPrefix = "Allotment.AcceptanceDays.";

    public static bool Supported(PortalSystem system) => system is PortalSystem.Main or PortalSystem.Surveillance or PortalSystem.Consultancy;

    // ------------------------------------------------------------------ SQL

    private const string WaitingCommon =
        "LTRIM(RTRIM(ISNULL(C.CertificationBodyUserId, ''))) <> '' AND C.AcceptOrRejectDate IS NULL AND ISNULL(C.ReasonForRejection, '') = '' AND ";

    /// <summary>Main: the agency's desktop allotment list (status 2) and site allotment list (status 6).</summary>
    internal const string MainWaiting = WaitingCommon +
        "((C.CertificationStatus = 2 AND ISNULL(C.DesktopAssessorId, '') = '') OR (C.CertificationStatus = 6 AND ISNULL(C.SiteAssessorId, '') = ''))";

    /// <summary>Surveillance: the agency's desktop list (status below 2, Bronze) and site list (6, 8), the round's row.</summary>
    internal const string SurveillanceWaiting = WaitingCommon +
        "C.IdDisabled IS NULL AND ((C.CertificationStatus < 2 AND ISNULL(C.DesktopAssessorId, '') = '') " +
        "OR (C.CertificationStatus IN (6, 8) AND ISNULL(C.SiteAssessorId, '') = ''))";

    /// <summary>
    /// Consultancy (0179): a paid milestone (status 6, as the Master Admin's Allot Consultancy list) allotted to a Consultant
    /// Organisation that has not allotted its lead consultant yet; the CO's list (SP_ASSESSMENT_ALLOT_LIST, RoleId 2) shows it.
    /// </summary>
    internal const string ConsultancyWaiting = WaitingCommon +
        "C.IdDisabled IS NULL AND C.Certification <> 'Bronze' AND C.CertificationStatus = 6 AND ISNULL(C.SiteAssessorId, '') = ''";

    private const string ClearHead =
        "UPDATE C SET AgencyWindowAgency = NULL, AgencyWindowFrom = NULL, AgencyWindowAuto = NULL, AgencyWindowReminders = NULL " +
        "FROM dbo.MsmeCertifications C WHERE C.AgencyWindowAgency IS NOT NULL AND CASE WHEN ";

    /// <summary>The windows of units accepted or rejected since (a later allotment starts a new one).</summary>
    internal const string MainClearSql = ClearHead + MainWaiting + " THEN 1 ELSE 0 END = 0;";
    internal const string SurveillanceClearSql = ClearHead + SurveillanceWaiting + " THEN 1 ELSE 0 END = 0;";
    internal const string ConsultancyClearSql = ClearHead + ConsultancyWaiting + " THEN 1 ELSE 0 END = 0;";

    private const string StampHead = """
        UPDATE C SET AgencyWindowAgency = LTRIM(RTRIM(C.CertificationBodyUserId)), AgencyWindowFrom = F.WindowFrom,
            AgencyWindowAuto = CASE WHEN F.WindowFrom >= @Start THEN 1 ELSE 0 END, AgencyWindowReminders = 0
        FROM dbo.MsmeCertifications C
        LEFT JOIN (SELECT ZedId, CertificationType, LTRIM(RTRIM(AgencyId)) AS AgencyId, MAX(CreatedDate) AS LastOn
                   FROM dbo.AgencyAllotmentHistory WHERE ISNULL(AllotType, '') NOT LIKE 'Handholding%'
                   GROUP BY ZedId, CertificationType, LTRIM(RTRIM(AgencyId))) H
            ON H.ZedId = C.ZedId AND H.CertificationType = C.Certification AND H.AgencyId = LTRIM(RTRIM(C.CertificationBodyUserId))
        CROSS APPLY (SELECT CASE WHEN H.LastOn >= DATEADD(DAY, -1, @Now) AND H.LastOn <= @Now THEN H.LastOn ELSE @Now END AS WindowFrom) F
        WHERE
        """;

    private const string StampTail =
        " AND (C.AgencyWindowFrom IS NULL OR ISNULL(C.AgencyWindowAgency, '') <> LTRIM(RTRIM(C.CertificationBodyUserId)) " +
        "OR (H.LastOn > DATEADD(MINUTE, 1, C.AgencyWindowFrom) AND H.LastOn <= @Now));";

    /// <summary>
    /// Starts the window of units newly waiting (or allotted again): at the agency's allotment row when it is from the last day
    /// (a sweep sees it within minutes), else now (an allotment without a row, e.g. Surveillance's manual one, or the portal was down).
    /// </summary>
    internal const string MainStampSql = StampHead + " " + MainWaiting + StampTail;
    internal const string SurveillanceStampSql = StampHead + " " + SurveillanceWaiting + StampTail;

    /// <summary>
    /// Consultancy: the milestone's allotment is its last 'CoAlloted' line (SP_ASSESSMENT_ALLOT_TO_AGENCY: the Master Admin, the
    /// milestone 1 allotment at payment and the round robin; ZED_CONSULTANT has no AgencyAllotmentHistory). Milestones 2 and 3 that
    /// follow the previous organisation have no line: their window starts when first seen.
    /// </summary>
    internal const string ConsultancyStampSql = """
        UPDATE C SET AgencyWindowAgency = LTRIM(RTRIM(C.CertificationBodyUserId)), AgencyWindowFrom = F.WindowFrom,
            AgencyWindowAuto = CASE WHEN F.WindowFrom >= @Start THEN 1 ELSE 0 END, AgencyWindowReminders = 0
        FROM dbo.MsmeCertifications C
        OUTER APPLY (SELECT MAX(h.CreatedDate) AS LastOn FROM dbo.MsmeHistory h
                     WHERE h.ZedId = C.ZedId AND h.CertificationType = C.Certification AND h.NcCount = C.NcCount AND h.StatusType = 'CoAlloted') H
        CROSS APPLY (SELECT CASE WHEN H.LastOn >= DATEADD(DAY, -1, @Now) AND H.LastOn <= @Now THEN H.LastOn ELSE @Now END AS WindowFrom) F
        WHERE
        """ + " " + ConsultancyWaiting + StampTail;

    private const string WaitingHead = """
        SELECT C.Id, C.ZedId, C.Certification, LTRIM(RTRIM(C.CertificationBodyUserId)) AS Agency, C.CertificationStatus, C.NcCount,
            C.AgencyWindowFrom, C.AgencyWindowAuto, C.AgencyWindowReminders, M.UnitName, M.PStateName, U.UserName AS AgencyName
        FROM dbo.MsmeCertifications C
        OUTER APPLY (SELECT TOP (1) COALESCE(NULLIF(LTRIM(RTRIM(PUnitName)), ''), EnterpriseName) AS UnitName, PStateName FROM dbo.Msme WHERE ZedId = C.ZedId) M
        OUTER APPLY (SELECT TOP (1) UserName FROM dbo.Users WHERE RoleId = 2 AND UserId = LTRIM(RTRIM(C.CertificationBodyUserId))) U
        WHERE C.AgencyWindowFrom IS NOT NULL AND C.AgencyWindowAgency = LTRIM(RTRIM(C.CertificationBodyUserId)) AND
        """;

    /// <summary>The units waiting for their agency, with their windows.</summary>
    internal const string MainWaitingSql = WaitingHead + " " + MainWaiting + " ORDER BY C.AgencyWindowFrom;";
    internal const string SurveillanceWaitingSql = WaitingHead + " " + SurveillanceWaiting + " ORDER BY C.AgencyWindowFrom;";
    internal const string ConsultancyWaitingSql = WaitingHead + " " + ConsultancyWaiting + " ORDER BY C.AgencyWindowFrom;";

    /// <summary>Claims a reminder (one per step even with two portal servers).</summary>
    internal const string ReminderSql =
        "UPDATE dbo.MsmeCertifications SET AgencyWindowReminders = @Reminders " +
        "WHERE Id = @Id AND AgencyWindowAgency = @Agency AND ISNULL(AgencyWindowReminders, 0) < @Reminders;";

    private const string LapseHead = """
        UPDATE C SET ReasonForRejection = @Reason, AcceptOrRejectDate = GETDATE(), AgencyLapsedOn = GETDATE(),
            LapsedAgencies = CASE WHEN ISNULL(C.LapsedAgencies, '') = '' THEN @Agency
                WHEN ',' + C.LapsedAgencies + ',' LIKE '%,' + @Agency + ',%' THEN C.LapsedAgencies
                ELSE LEFT(C.LapsedAgencies + ',' + @Agency, 2000) END,
            AgencyWindowAgency = NULL, AgencyWindowFrom = NULL, AgencyWindowAuto = NULL, AgencyWindowReminders = NULL
        FROM dbo.MsmeCertifications C
        WHERE C.Id = @Id AND LTRIM(RTRIM(C.CertificationBodyUserId)) = @Agency AND
        """;

    /// <summary>
    /// Takes the unit back from the agency as the legacy reject procedures leave a rejection (ReasonForRejection, AcceptOrRejectDate; its
    /// Allot list row), only while it is still waiting for that agency. SP_ASSESSMENT_REJECT_UNIT_FOR_DA / _SA are not called: their
    /// history line would say the agency rejected it.
    /// </summary>
    internal const string MainLapseSql = LapseHead + " " + MainWaiting + ";";
    internal const string SurveillanceLapseSql = LapseHead + " " + SurveillanceWaiting + ";";
    internal const string ConsultancyLapseSql = LapseHead + " " + ConsultancyWaiting + ";";

    /// <summary>Consultancy: the lapse's history line on the milestone (MsmeHistory.NcCount, as the legacy procedures write it).</summary>
    internal const string ConsultancyHistorySql =
        "INSERT INTO dbo.MsmeHistory (ZedId, Descrip, CreatedDate, CertificationType, StatusType, NcCount) " +
        "VALUES (@ZedId, @Descrip, GETDATE(), @Certification, @StatusType, @Milestone);";

    /// <summary>The agency's count of lapsed units (the staff dashboard; a later rating may use it).</summary>
    internal const string LapseCountSql =
        "UPDATE dbo.Users SET AcceptanceLapses = ISNULL(AcceptanceLapses, 0) + 1 WHERE RoleId = 2 AND UserId = @Agency;";

    internal const string LevelDaysSql = "SELECT SectionType AS Code, AgencyAcceptDays FROM dbo.SectionTypes WHERE IsCertificationLevel = 1;";

    internal const string SaveDaysSql = "UPDATE dbo.SectionTypes SET AgencyAcceptDays = @Days WHERE SectionType = @Code AND IsCertificationLevel = 1;";

    internal const string AgencyLapsesSql =
        "SELECT LTRIM(RTRIM(UserId)) AS UserId, UserName, AcceptanceLapses FROM dbo.Users WHERE RoleId = 2 AND ISNULL(AcceptanceLapses, 0) > 0 " +
        "AND ISNULL(IsTestRecord, 0) = 0;";   // 2026-12-05 (migration 0140): not a login ticked as a test record

    /// <summary>The agencies whose window lapsed on the unit's level (its latest row; a new surveillance round starts afresh).</summary>
    internal const string LapsedAgenciesSql =
        "SELECT TOP (1) LapsedAgencies FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    // ------------------------------------------------------------------ rows

    public sealed class WaitingRow
    {
        public int Id { get; init; }
        public string? ZedId { get; init; }
        public string? Certification { get; init; }
        public string? Agency { get; init; }
        public int? CertificationStatus { get; init; }
        /// <summary>Consultancy: the milestone (1-3).</summary>
        public int? NcCount { get; init; }
        public DateTime? AgencyWindowFrom { get; init; }
        public bool? AgencyWindowAuto { get; init; }
        public byte? AgencyWindowReminders { get; init; }
        public string? UnitName { get; init; }
        public string? PStateName { get; init; }
        public string? AgencyName { get; init; }
    }

    public sealed class LevelDaysRow
    {
        public string? Code { get; init; }
        public int? AgencyAcceptDays { get; init; }
    }

    public sealed class AgencyLapsesRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
        public int? AcceptanceLapses { get; init; }
    }

    public sealed class LapsedAgenciesRow
    {
        public string? LapsedAgencies { get; init; }
    }

    /// <summary>One unit's window: from the allotment, <paramref name="Days"/> calendar days to accept or reject.</summary>
    public sealed record Window(DateTime From, int Days, bool Auto, int Reminders)
    {
        public DateTime Due => From.AddDays(Days);

        public bool Overdue(DateTime now) => now >= Due;

        /// <summary>Whole days since the allotment.</summary>
        public int DaysPending(DateTime now) => now <= From ? 0 : (int)Math.Floor((now - From).TotalDays);

        /// <summary>
        /// The reminder due now (1: after day 1; 2: on the last day, at least 12 hours after the allotment), or null. Only units moved
        /// automatically are reminded (older ones are already overdue or with the Master Admin).
        /// </summary>
        public int? ReminderDue(DateTime now)
        {
            if (!Auto || Overdue(now)) return null;
            var lastDay = Due.AddDays(-1) > From.AddHours(12) ? Due.AddDays(-1) : From.AddHours(12);
            if (now >= lastDay && Reminders < 2) return 2;
            if (now >= From.AddDays(1) && Reminders < 1) return 1;
            return null;
        }
    }

    /// <summary>A waiting unit as the Master Admin's list shows it.</summary>
    public sealed record Item(string ZedId, string Certification, string LevelName, string? UnitName, string? State, string AgencyId, string? AgencyName,
        string Stage, DateTime AllottedOn, int Days, DateTime DueOn, int DaysPending, bool Overdue, bool Auto, int Reminders);

    /// <summary>The result of taking a unit back.</summary>
    /// <param name="Taken">False when it was no longer waiting for that agency (accepted or moved meanwhile).</param>
    public sealed record LapseResult(bool Taken, AgencyRejections.Outcome? Outcome);

    public sealed record RunSummary(int Waiting, int Reminded, int Lapsed, int Reallotted);

    private bool Surveillance => host.System == PortalSystem.Surveillance;
    private bool Consultancy => host.System == PortalSystem.Consultancy;
    private string WaitingSql => Consultancy ? ConsultancyWaitingSql : Surveillance ? SurveillanceWaitingSql : MainWaitingSql;

    // ------------------------------------------------------------------ settings

    /// <summary>When the feature started; null before migration 0136 (nothing runs then).</summary>
    public async Task<DateTime?> StartAsync(CancellationToken ct) =>
        DateTime.TryParse(await settings.GetAsync(StartKey, ct), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;

    public async Task<bool> AutoReallotAsync(CancellationToken ct) =>
        !string.Equals((await settings.GetAsync(AutoKey, ct))?.Trim(), "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>The window of each level as set (null = <see cref="DefaultDays"/>); empty before migration 0136.</summary>
    public async Task<Dictionary<string, int?>> StoredDaysAsync(CancellationToken ct)
    {
        if (Consultancy)
        {
            var map = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
            foreach (var level in LevelRegistry.Handholding)
                map[level] = int.TryParse(await settings.GetAsync(DaysKeyPrefix + level, ct), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)
                             && d is >= 1 and <= MaxDays ? d : null;
            return map;
        }
        try
        {
            return (await db.QuerySqlAsync<LevelDaysRow>(LevelDaysSql, null, ct)).Where(r => !string.IsNullOrWhiteSpace(r.Code))
                .GroupBy(r => r.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().AgencyAcceptDays is >= 1 and <= MaxDays ? g.First().AgencyAcceptDays : null, StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Agency acceptance days of the levels not readable (is migration 0136 applied?)");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static int DaysOf(int? stored) => stored is >= 1 and <= MaxDays ? stored.Value : DefaultDays;

    internal const string LevelWindowSql = "SELECT dbo.FN_V4_AGENCY_ACCEPT_DAYS(@Level) AS Days;";

    public sealed class LevelWindowRow
    {
        public int? Days { get; init; }
    }

    /// <summary>
    /// 2026-12-18 (settings review): the acceptance window of one level on the database of <paramref name="db"/> (main and Surveillance:
    /// SectionTypes.AgencyAcceptDays, Consultancy: V4Settings; migration 0250's FN_V4_AGENCY_ACCEPT_DAYS, which the Allot list's
    /// "Reallot" rows use too): the days the allotment mails give. <see cref="DefaultDays"/> when unreadable.
    /// </summary>
    public static async Task<int> WindowDaysAsync(ISqlExecutor db, string? certification, CancellationToken ct)
    {
        var level = LevelRegistry.Canonical(certification) ?? certification?.Trim() ?? "";
        try
        {
            return DaysOf((await db.QuerySqlAsync<LevelWindowRow>(LevelWindowSql, new { Level = AssessmentInput.Ansi(level, 50) }, ct)).FirstOrDefault()?.Days);
        }
        catch (DbException)
        {
            return DefaultDays;
        }
    }

    /// <summary>"1 day", "3 days".</summary>
    public static string DaysText(int days) => days == 1 ? "1 day" : $"{days.ToString(CultureInfo.InvariantCulture)} days";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): every level's window (null = the default) and the automatic switch (null = unchanged) in
    /// one transaction: all saved or none (it stopped at the first failure, earlier levels saved, the switch not). Returns the level
    /// not found on this portal's database (nothing saved; its UPDATE changed no row), else null; throws a DbException when the
    /// save failed (before migration 0136).
    /// </summary>
    public async Task<string?> SaveAllAsync(IReadOnlyList<(string Code, int? Days)> levels, bool? auto, string userId, CancellationToken ct)
    {
        try
        {
            await db.InTransactionAsync(async tx =>
            {
                foreach (var (code, days) in levels)
                    if (Consultancy)
                        await settings.SetAsync(tx, DaysKeyPrefix + code, days?.ToString(CultureInfo.InvariantCulture), userId, ct);
                    else if (await tx.ExecuteSqlAsync(SaveDaysSql, new { Code = AssessmentInput.Ansi(code, 100), Days = days }, ct) == 0)
                        throw new LevelNotFound(code);
                if (auto is { } on) await settings.SetAsync(tx, AutoKey, on ? "true" : "false", userId, ct);
            }, ct);
            return null;
        }
        catch (LevelNotFound missing)
        {
            log.LogWarning("Agency acceptance window not saved: level {Level} not found ({System})", missing.Code, host.System);
            return missing.Code;
        }
    }

    private sealed class LevelNotFound(string code) : Exception($"Level {code} not found.")
    {
        public string Code { get; } = code;
    }

    // ------------------------------------------------------------------ the waiting units

    /// <summary>Clears the windows of units accepted or rejected and starts those of units newly waiting.</summary>
    public async Task RefreshAsync(DateTime now, DateTime start, CancellationToken ct)
    {
        await db.ExecuteSqlAsync(Consultancy ? ConsultancyClearSql : Surveillance ? SurveillanceClearSql : MainClearSql, null, ct);
        await db.ExecuteSqlAsync(Consultancy ? ConsultancyStampSql : Surveillance ? SurveillanceStampSql : MainStampSql, new { Now = now, Start = start }, ct);
    }

    /// <summary>The units waiting for their agency with their windows (null before migration 0136).</summary>
    /// <param name="refresh">True: the windows are brought up to date first (the Master Admin's list); false: as the sweep left them.</param>
    public async Task<IReadOnlyList<(WaitingRow Row, Window Window)>?> WaitingAsync(DateTime now, bool refresh, CancellationToken ct)
    {
        if (await StartAsync(ct) is not { } start) return null;
        try
        {
            if (refresh) await RefreshAsync(now, start, ct);
            var days = await StoredDaysAsync(ct);
            return (await db.QuerySqlAsync<WaitingRow>(WaitingSql, null, ct))
                .Where(r => r.AgencyWindowFrom is not null && !string.IsNullOrWhiteSpace(r.ZedId) && !string.IsNullOrWhiteSpace(r.Agency))
                .Select(r => (r, WindowOf(r, days))).ToList();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Units waiting for their agency not readable (is migration 0136 applied?)");
            return null;
        }
    }

    private static Window WindowOf(WaitingRow r, IReadOnlyDictionary<string, int?> days)
    {
        var code = LevelRegistry.Canonical(r.Certification) ?? r.Certification?.Trim() ?? "";
        return new Window(r.AgencyWindowFrom!.Value, DaysOf(days.GetValueOrDefault(code)), r.AgencyWindowAuto == true, r.AgencyWindowReminders ?? 0);
    }

    public static Item ItemOf(WaitingRow r, Window w, DateTime now) => new(
        r.ZedId!.Trim(), r.Certification?.Trim() ?? "", LevelRegistry.NameOf(r.Certification?.Trim()), r.UnitName?.Trim(), r.PStateName?.Trim(),
        r.Agency!.Trim(), r.AgencyName?.Trim(), StageOf(r.CertificationStatus), w.From, w.Days, w.Due, w.DaysPending(now), w.Overdue(now), w.Auto, w.Reminders);

    /// <summary>"Desktop" before the site step (status 6), else "Site".</summary>
    public static string StageOf(int? status) => status is >= 6 ? "Site" : "Desktop";

    // ------------------------------------------------------------------ the sweep

    /// <summary>The sweep: reminders, and the units whose window lapsed taken back and re-allotted (when the Admin's switch is on).</summary>
    public async Task<RunSummary> RunAsync(DateTime now, CancellationToken ct)
    {
        if (!Supported(host.System)) return new RunSummary(0, 0, 0, 0);
        var waiting = await WaitingAsync(now, refresh: true, ct);
        if (waiting is null) return new RunSummary(0, 0, 0, 0);
        var auto = await AutoReallotAsync(ct);
        int reminded = 0, lapsed = 0, reallotted = 0;
        foreach (var (row, window) in waiting)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (window.Auto && auto && window.Overdue(now))
                {
                    var result = await LapseAsync(row, window, null, ct);
                    if (result.Taken) lapsed++;
                    if (result.Outcome?.Reallotted == true) reallotted++;
                }
                else if (window.ReminderDue(now) is { } step && await ClaimReminderAsync(row, step, ct))
                {
                    await RemindAsync(row, window, step, ct);
                    reminded++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Acceptance window of {ZedId} {Level} ({Agency}) not handled", row.ZedId, row.Certification, row.Agency);
            }
        }
        if (reminded + lapsed > 0)
            log.LogInformation("Acceptance window ({System}): {Waiting} waiting, {Reminded} reminded, {Lapsed} taken back, {Reallotted} re-allotted",
                host.System, waiting.Count, reminded, lapsed, reallotted);
        return new RunSummary(waiting.Count, reminded, lapsed, reallotted);
    }

    private async Task<bool> ClaimReminderAsync(WaitingRow row, int step, CancellationToken ct) =>
        await db.ExecuteSqlAsync(ReminderSql, new { Reminders = (byte)step, row.Id, Agency = AssessmentInput.Ansi(row.Agency!.Trim(), 50) }, ct) > 0;

    private Task RemindAsync(WaitingRow row, Window w, int step, CancellationToken ct) =>
        DesktopAssessmentEmails.Create(services).SendAcceptanceAsync(
            step == 2 ? DesktopAssessmentEmails.Kind.AcceptLastDay : DesktopAssessmentEmails.Kind.AcceptReminder,
            row.ZedId!.Trim(), row.Certification!.Trim(), Mail(row, w, null, null), ct);

    // ------------------------------------------------------------------ the Master Admin's "Re-allot now"

    public enum ReallotStatus { Done, NotWaiting, NotDue }

    /// <summary>The Master Admin takes back a unit whose window lapsed (older units too) and re-allots it by the same round robin.</summary>
    public async Task<(ReallotStatus Status, AgencyRejections.Outcome? Outcome)> ReallotNowAsync(string zedId, string level, string actorId, string? actorName,
        DateTime now, CancellationToken ct)
    {
        var waiting = await WaitingAsync(now, refresh: true, ct) ?? [];
        var match = waiting.FirstOrDefault(w => string.Equals(w.Row.ZedId?.Trim(), zedId.Trim(), StringComparison.OrdinalIgnoreCase)
                                                && string.Equals(w.Row.Certification?.Trim(), level.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match.Row is null) return (ReallotStatus.NotWaiting, null);
        if (!match.Window.Overdue(now)) return (ReallotStatus.NotDue, null);
        var result = await LapseAsync(match.Row, match.Window, (actorId, actorName), ct);
        return result.Taken ? (ReallotStatus.Done, result.Outcome) : (ReallotStatus.NotWaiting, null);
    }

    // ------------------------------------------------------------------ the lapse

    /// <param name="by">The Master Admin who pressed "Re-allot now"; null for the sweep.</param>
    private async Task<LapseResult> LapseAsync(WaitingRow row, Window w, (string Id, string? Name)? by, CancellationToken ct)
    {
        var zedId = row.ZedId!.Trim();
        var level = row.Certification!.Trim();
        var agency = row.Agency!.Trim();
        var taken = await db.ExecuteSqlAsync(Consultancy ? ConsultancyLapseSql : Surveillance ? SurveillanceLapseSql : MainLapseSql, new
        {
            Reason = AssessmentInput.Ansi(ReasonText, 5000), Agency = AssessmentInput.Ansi(agency, 100), row.Id,
        }, ct);
        if (taken == 0)
        {
            log.LogInformation("{ZedId} {Level}: no longer waiting for {Agency}; not taken back", zedId, level, agency);
            return new LapseResult(false, null);
        }

        var who = by is { } m ? "taken back by " + CaseHistory.Who("Master Admin", m.Name, m.Id) : "taken back automatically";
        var milestone = Consultancy && row.NcCount is >= 1 and <= 3 ? row.NcCount : null;
        var what = Consultancy
            ? $"Handholding milestone {row.NcCount} for {LevelRegistry.NameOf(level)} allotted to {CaseHistory.Who("Consultant Organisation", row.AgencyName, agency)}"
            : $"{StageOf(row.CertificationStatus)} assessment for {LevelRegistry.NameOf(level)} allotted to {CaseHistory.Who("Agency", row.AgencyName, agency)}";
        var descrip = $"{what} on {w.From.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} " +
                      $"was not accepted or rejected within {w.Days} day{(w.Days == 1 ? "" : "s")}: {who} ({ReasonText}).";
        if (Consultancy)
        {
            try
            {
                await db.ExecuteSqlAsync(ConsultancyHistorySql, new
                {
                    ZedId = AssessmentInput.Ansi(zedId, 50), Certification = AssessmentInput.Ansi(level, 50), StatusType = HistoryType,
                    Descrip = AssessmentInput.Ansi(descrip.Length > 2000 ? descrip[..2000] : descrip, 2000), Milestone = row.NcCount,
                }, ct);
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "{ZedId} {Level}: the lapse's history line not written", zedId, level);
            }
        }
        else
            await CaseHistory.RecordAsync(db, log, long.MaxValue, zedId, level, HistoryType, descrip, null, ct);
        try
        {
            await db.ExecuteSqlAsync(LapseCountSql, new { Agency = AssessmentInput.Ansi(agency, 50) }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Lapse of {ZedId} {Level} not counted for {Agency}", zedId, level, agency);
        }
        log.LogWarning("{ZedId} {Level}: not accepted by {Agency} within {Days} days; {Who}", zedId, level, agency, w.Days, who);

        var outcome = await rejections.AfterRejectAsync(zedId, level, agency, Reason, null, ct, milestone);
        var mails = DesktopAssessmentEmails.Create(services);
        var info = Mail(row, w, outcome, by is { } b ? CaseHistory.Who("Master Admin", b.Name, b.Id) : null);
        await mails.SendAcceptanceAsync(DesktopAssessmentEmails.Kind.NotAcceptedUnit, zedId, level, info, ct);
        await mails.SendAcceptanceAsync(DesktopAssessmentEmails.Kind.NotAcceptedTeam, zedId, level, info, ct);
        return new LapseResult(true, outcome);
    }

    private static DesktopAssessmentEmails.AcceptanceMail Mail(WaitingRow row, Window w, AgencyRejections.Outcome? outcome, string? takenBackBy) => new(
        row.Agency!.Trim(), row.AgencyName?.Trim(), w.From, w.Due, w.Days,
        outcome?.Reallotted == true ? outcome.Agency : null, outcome?.Reallotted == true ? outcome.AgencyName : null, takenBackBy, row.NcCount);

    /// <summary>The Master Admin's answer after "Re-allot now".</summary>
    public static string Message(AgencyRejections.Outcome? o) => o?.Reallotted == true
        ? $"Taken back from the agency and allotted to {(string.IsNullOrWhiteSpace(o.AgencyName) ? o.Agency : o.AgencyName.Trim())}."
        : "Taken back from the agency. No other agency could be allotted automatically: please allot it from the Allot list.";

    // ------------------------------------------------------------------ agencies

    /// <summary>The agencies whose window lapsed on this unit's level (left out of every allotment of it); empty before migration 0136.</summary>
    public static async Task<HashSet<string>> LapsedAgenciesAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var text = (await db.QuerySqlAsync<LapsedAgenciesRow>(LapsedAgenciesSql,
                new { ZedId = AssessmentInput.Ansi(zedId, 50), Certification = AssessmentInput.Ansi(level, 50) }, ct)).FirstOrDefault()?.LapsedAgencies;
            foreach (var a in (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) set.Add(a);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Lapsed agencies of {ZedId} {Level} not readable (is migration 0136 applied?)", zedId, level);
        }
        return set;
    }

    /// <summary>Per agency: the units it let lapse (all time), and those waiting for it now and overdue.</summary>
    public sealed record AgencyStats(string AgencyId, string? AgencyName, int Lapsed, int Waiting, int Overdue);

    public async Task<IReadOnlyList<AgencyStats>?> AgencyStatsAsync(DateTime now, CancellationToken ct)
    {
        var waiting = await WaitingAsync(now, refresh: false, ct);
        if (waiting is null) return null;
        IReadOnlyList<AgencyLapsesRow> lapses;
        try
        {
            lapses = await db.QuerySqlAsync<AgencyLapsesRow>(AgencyLapsesSql, null, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Agency lapse counts not readable (is migration 0136 applied?)");
            lapses = [];
        }
        var map = new Dictionary<string, (string? Name, int Lapsed, int Waiting, int Overdue)>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lapses.Where(l => !string.IsNullOrWhiteSpace(l.UserId)))
            map[l.UserId!.Trim()] = (l.UserName?.Trim(), l.AcceptanceLapses ?? 0, 0, 0);
        foreach (var (row, window) in waiting)
        {
            var id = row.Agency!.Trim();
            (string? Name, int Lapsed, int Waiting, int Overdue) cur = map.TryGetValue(id, out var c) ? c : (row.AgencyName?.Trim(), 0, 0, 0);
            map[id] = (cur.Name ?? row.AgencyName?.Trim(), cur.Lapsed, cur.Waiting + 1, cur.Overdue + (window.Overdue(now) ? 1 : 0));
        }
        return map.Select(p => new AgencyStats(p.Key, p.Value.Name, p.Value.Lapsed, p.Value.Waiting, p.Value.Overdue))
            .OrderByDescending(s => s.Lapsed).ThenByDescending(s => s.Overdue).ThenBy(s => s.AgencyName ?? s.AgencyId, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
