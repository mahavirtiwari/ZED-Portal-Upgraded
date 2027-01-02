using Zed.Core.Security;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Staff.Monitoring;

/// <summary>
/// 2026-12-15 (the user): "if the NC file is not closed by the applicant during the stipulated timeline, it will be rejected and go to
/// the partial rejection. Still, if the applicant replied and case is not fulfilling the requirement, it will go to the partial
/// rejection after review. ... If agency or admin have not reviewed the case, it will be rejected after that stipulated time from
/// partial rejection, and report will be generated and shared with the MSME."
/// <list type="bullet">
/// <item>Partial rejection (status 7 desktop / 17 site): the unit's NC reply date passed without a reply (SP_ASSESSMENT_DA_AUTO_REJECT,
/// migration 0116), or the last NC round was reviewed with items still open (the final submits, migration 0086).</item>
/// <item>The agency confirms the rejection or sends the case back (<see cref="MonitoringReviewController"/>) within the level's days
/// (<see cref="DaysOf"/>, Admin; 15 when not set); the old portal's ZED_Auto_Reject_Expired_NC job (SP_AUTO_FINAL_REJECT_EXPIRED_NC: more than 15 days) rejected the rest.</item>
/// </list>
/// Both run here (<see cref="PartialRejectionSweepService"/>) rather than in Zed.Jobs: production's SQL Server Express has no Agent,
/// and the old procedure mailed a link to the old portal's report. The final rejection is the agency's own Reject (history line,
/// archived rows, the rejection mail with the live report page's link).
/// </summary>
public static class PartialRejection
{
    /// <summary>The days the agency has to review a partial rejection when the Admin has not set them (the old
    /// SP_AUTO_FINAL_REJECT_EXPIRED_NC: DATEDIFF(day) &gt; 15).</summary>
    public const int ReviewDays = 15;
    public const int MaxReviewDays = 365;

    /// <summary>2026-12-15 (the user: "Please make 15 days editable in admin"): a level's days (dbo.SectionTypes.PartialRejectDays,
    /// migration 0171; Administration → Certification Levels), else <see cref="ReviewDays"/>.</summary>
    public static int DaysOf(int? stored) => stored is >= 1 and <= MaxReviewDays ? stored.Value : ReviewDays;

    public static string? Problem(int? days) =>
        days is not null and not (>= 1 and <= MaxReviewDays) ? $"Days to review a partial rejection must be 1 to {MaxReviewDays}." : null;

    public sealed record LevelDaysRow(string? Code, int? PartialRejectDays);

    /// <summary>2026-12-18 (Admin review): on the Surveillance host, whose own SectionTypes has no PartialRejectDays, main's (where
    /// the Admin sets them): a surveillance partial rejection waited for the agency forever. Each read is dynamic, so the other
    /// database is compiled only where it is read.</summary>
    internal const string LevelDaysSql =
        "IF COL_LENGTH('dbo.SectionTypes', 'PartialRejectDays') IS NOT NULL " +
        "EXEC sp_executesql N'SELECT SectionType AS Code, PartialRejectDays FROM dbo.SectionTypes WHERE IsCertificationLevel = 1;' " +
        "ELSE EXEC sp_executesql N'SELECT SectionType AS Code, PartialRejectDays FROM ZEDCS_V2_LIVE.dbo.SectionTypes WHERE IsCertificationLevel = 1;';";
    internal const string SaveDaysSql = "UPDATE dbo.SectionTypes SET PartialRejectDays = @Days WHERE SectionType = @Code AND IsCertificationLevel = 1;";
    public const string NotSaved = " The days to review a partial rejection could not be saved: please ask the administrator to apply database migration 0171.";

    /// <summary>The stored days by level code; empty before migration 0171 (every level on <see cref="ReviewDays"/>).</summary>
    public static async Task<Dictionary<string, int?>> StoredDaysAsync(ISqlExecutor db, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<LevelDaysRow>(LevelDaysSql, null, ct)).Where(r => !string.IsNullOrWhiteSpace(r.Code))
                .GroupBy(r => r.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().PartialRejectDays, StringComparer.OrdinalIgnoreCase);
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Partial rejection days of the levels not readable (is migration 0171 applied?)");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static async Task<int> DaysForAsync(ISqlExecutor db, string? level, ILogger log, CancellationToken ct) =>
        DaysOf((await StoredDaysAsync(db, log, ct)).GetValueOrDefault(LevelRegistry.Canonical(level) ?? level?.Trim() ?? ""));

    /// <summary>Saves a level's days; false before migration 0171.</summary>
    public static async Task<bool> SaveDaysAsync(ISqlExecutor db, string code, int days, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveDaysSql, new { Code = code, Days = days }, ct);
            return true;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Partial rejection days of {Code} not saved (is migration 0171 applied?)", code);
            return false;
        }
    }

    /// <summary>The user the system's own rejection is recorded under.</summary>
    public const string SystemUser = "System";

    /// <param name="On">The day the case was partially rejected.</param>
    /// <param name="ReviewBy">The last day to confirm the rejection or send the case back.</param>
    /// <param name="RejectsOn">The day the system rejects the case on its own (the day after <paramref name="ReviewBy"/>).</param>
    public sealed record Window(DateTime On, DateTime ReviewBy, DateTime RejectsOn)
    {
        /// <summary>2026-12-17 (the user): the NC's own date (NcFinalClosureDt), for "Not answered by" on the NC rounds tab: the
        /// mails, the history line and the app name this day, not the day of the partial rejection.</summary>
        public DateTime? NcDue { get; init; }
    }

    private sealed record DateRow(DateTime? CertificationStatusDate, DateTime? NcFinalClosureDt);

    internal const string DateSql = "SELECT CertificationStatusDate, NcFinalClosureDt FROM dbo.MsmeCertifications WHERE Id = @Id;";

    public static bool IsPartiallyRejected(int? status) => status is ReviewRules.DesktopRejected or ReviewRules.SiteRejected;

    /// <summary>The window of a partially rejected case (null otherwise, or without its status date).</summary>
    public static async Task<Window?> ForAsync(ISqlExecutor db, CertificationRecord r, ILogger log, CancellationToken ct)
    {
        if (!IsPartiallyRejected(r.CertificationStatus)) return null;
        try
        {
            var row = (await db.QuerySqlAsync<DateRow>(DateSql, new { r.Id }, ct)).FirstOrDefault();
            return Of(row?.CertificationStatusDate, await DaysForAsync(db, r.Certification, log, ct)) is { } w ? w with { NcDue = row!.NcFinalClosureDt } : null;
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Partial rejection date of {ZedId} {Certification} not readable", r.ZedId, r.Certification);
            return null;
        }
    }

    public static Window? Of(DateTime? on, int days = ReviewDays) => on is { } d ? new Window(d, d.Date.AddDays(days), d.Date.AddDays(days + 1)) : null;

    /// <summary>
    /// The rejection itself, as the agency's Reject runs it (the caller holds <see cref="MonitoringReviewController.DecisionLock"/>):
    /// the level unpaid and status 99, the history line, then the rows archived under ZedId_D_{Id}. The caller sends the MSME's
    /// rejection mail with the returned details after the lock (<see cref="CertificationCompletion.SendRejectionAsync"/>).
    /// </summary>
    /// <returns>Archived: the rows were renamed; Details: the mail's details, read before the renaming.</returns>
    public static async Task<(bool Archived, IDictionary<string, object?>? Details)> RejectAsync(ISqlExecutor db, ILogger log, CertificationCompletion completion,
        string userId, string zedId, string level, string history, CancellationToken ct)
    {
        var since = await CaseHistory.MarkAsync(db, log, ct);
        await db.ExecuteProcAsync("SP_MONITORING_REJECT_FINAL_SUBMIT", new { UserId = userId, ZedId = zedId, CertificationType = level }, ct);
        await CaseHistory.RecordAsync(db, log, since, zedId, level, CaseHistory.Rejected, history, CaseHistory.RejectedLines, ct);

        // The mail details are read before the rows are renamed (as the old action did).
        var details = await completion.RejectionDetailsAsync(zedId, level, ct);
        var archived = true;
        try
        {
            await db.ExecuteProcAsync("SP_MONITORING_REJECT_CERTIFICATION", new { UserId = userId, ZedId = zedId, CertificationType = level }, ct);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            // The procedure forces an error when its renaming transaction fails; the rejection itself is saved.
            log.LogError(ex, "{ZedId} {Certification} rejected but its records could not be archived", zedId, level);
            archived = false;
        }
        return (archived, details);
    }

    public sealed record DueRow(long Id, string? ZedId, string? Certification, int? CertificationStatus, DateTime? CertificationStatusDate);

    /// <summary>The partial rejections (current rows only); the level's days decide which are due (<see cref="IsDue"/>).</summary>
    internal const string DueSql =
        "SELECT CAST(Id AS bigint) AS Id, ZedId, Certification, CertificationStatus, CertificationStatusDate FROM dbo.MsmeCertifications " +
        "WHERE CertificationStatus IN (7, 17) AND CertificationStatusDate IS NOT NULL AND CHARINDEX('_', ZedId) = 0 ORDER BY Id;";

    /// <summary>A partial rejection with what <see cref="ReviewRules"/> needs to say who may act on it, and its date.</summary>
    public sealed record ReviewRow(long Id, string? ZedId, string? Certification, int? CertificationStatus, DateTime? CertificationStatusDate,
        int? NcCount, bool? IsAutoReject, string? CertificationBodyUserId, string? AssessmentFlow);

    /// <summary>The partial rejections (current rows only), of one agency (@AgencyId) or of every agency (NULL); main only (AssessmentFlow, 0117).</summary>
    internal const string ReviewSql =
        "SELECT CAST(Id AS bigint) AS Id, ZedId, Certification, CertificationStatus, CertificationStatusDate, NcCount, IsAutoReject, " +
        "CertificationBodyUserId, AssessmentFlow FROM dbo.MsmeCertifications " +
        "WHERE CertificationStatus IN (7, 17) AND CHARINDEX('_', ZedId) = 0 AND (@AgencyId IS NULL OR CertificationBodyUserId = @AgencyId) ORDER BY Id;";

    /// <summary>
    /// 2026-12-17 (end-to-end test: a partial rejection sat unseen in the agency's list until the sweep rejected it): the partial
    /// rejections the user may still act on now (Send back or Reject, <see cref="ReviewRules.For"/>), each with its review window.
    /// An agency reads its own cases; the Master Admin every agency's (2027-01-02, rule 84: it may reject each of them).
    /// </summary>
    public static async Task<List<(ReviewRow Row, Window Window)>> ToReviewAsync(ISqlExecutor db, ZedUser user, ILogger log, CancellationToken ct)
    {
        // An ANSI parameter for the varchar column (an index seek); a plain NULL for every agency (Dapper refuses a null custom one).
        object args = user.RoleId == (int)UserRole.Agency ? new { AgencyId = AssessmentInput.Ansi(user.UserId) } : new { AgencyId = (string?)null };
        var rows = await db.QuerySqlAsync<ReviewRow>(ReviewSql, args, ct);
        var stored = await StoredDaysAsync(db, log, ct);
        var result = new List<(ReviewRow, Window)>();
        foreach (var r in rows)
        {
            var record = new CertificationRecord
            {
                Id = r.Id, ZedId = r.ZedId, Certification = r.Certification, CertificationStatus = r.CertificationStatus, NcCount = r.NcCount,
                IsAutoReject = r.IsAutoReject, CertificationBodyUserId = r.CertificationBodyUserId, AssessmentFlow = r.AssessmentFlow,
            };
            if (ReviewRules.StageOf(record) is not { } stage) continue;
            var actions = ReviewRules.For(user, record, stage);
            if (!actions.SendBack && !actions.Reject) continue;
            var days = DaysOf(stored.GetValueOrDefault(LevelRegistry.Canonical(r.Certification) ?? r.Certification?.Trim() ?? ""));
            if (Of(r.CertificationStatusDate, days) is { } window) result.Add((r, window));
        }
        return result;
    }

    /// <summary>The old procedure's test: more than <paramref name="days"/> calendar days (DATEDIFF(day)) since the partial rejection.</summary>
    public static bool IsDue(DateTime on, DateTime now, int days) => (now.Date - on.Date).Days > days;

    /// <summary>Partial rejection on an NC not answered by its date (migration 0116's procedure, every level).</summary>
    internal const string NcExpiryProc = "SP_ASSESSMENT_DA_AUTO_REJECT";

    /// <summary>
    /// One sweep: the NCs past their date go to partial rejection (main and Surveillance, as the old AutoReject job ran it on both),
    /// then the partial rejections not reviewed in the level's days are rejected (2026-12-18, Admin review: Surveillance too, with
    /// main's days; the mails of the moved cases stay main's).
    /// </summary>
    public static async Task RunAsync(IServiceProvider sp, DateTime now, ILogger log, CancellationToken ct)
    {
        var db = sp.GetRequiredService<ISqlExecutor>();
        var system = sp.GetRequiredService<PortalHost>().System;
        IReadOnlyList<PartialRejectionMails.ExpiringRow> expiring = [];
        await using (await db.LockAsync(MonitoringReviewController.DecisionLock, ct))
        {
            // 2026-12-17: the cases the job moves are mailed (agency and unit, main).
            if (system == PortalSystem.Main) expiring = await PartialRejectionMails.ExpiringAsync(db, log, ct);
            await db.ExecuteProcAsync(NcExpiryProc, new { }, ct);
        }
        if (system == PortalSystem.Main) await PartialRejectionMails.MailMovedAsync(sp, db, expiring, log, ct);
        else if (system != PortalSystem.Surveillance) return;

        var rows = (await db.QuerySqlAsync<DueRow>(DueSql, null, ct)).ToList();
        if (rows.Count == 0) return;
        var stored = await StoredDaysAsync(db, log, ct);
        int DaysOfLevel(string? level) => DaysOf(stored.GetValueOrDefault(LevelRegistry.Canonical(level) ?? level?.Trim() ?? ""));
        var due = rows.Where(r => r.CertificationStatusDate is { } on && IsDue(on, now, DaysOfLevel(r.Certification))).ToList();
        if (due.Count == 0) return;
        var completion = CertificationCompletion.Create(sp);
        foreach (var d in due)
        {
            var zedId = d.ZedId?.Trim() ?? "";
            var level = d.Certification?.Trim() ?? "";
            if (zedId.Length == 0 || level.Length == 0) continue;
            try
            {
                bool archived;
                IDictionary<string, object?>? details;
                await using (await db.LockAsync(MonitoringReviewController.DecisionLock, ct))
                {
                    // Claimed again inside the lock: the agency (or a second portal server) may have decided it meanwhile.
                    var r = await AssessmentRecords.CertificationAsync(db, zedId, level, ct);
                    if (r is null || r.Id != d.Id || !IsPartiallyRejected(r.CertificationStatus)) continue;
                    // 2026-12-22 (the user: "Till the clearance of the case, it could not be rejected"): an open major / critical
                    // observation of the ZED team (or one that could not be read) holds the case; it stays partially rejected and a
                    // later sweep rejects it once the observation is answered or closed (its date still makes it due).
                    if (await Quality.QualityObservations.BlockingAsync(db, zedId, level, log, ct) is not 0)
                    {
                        log.LogInformation("{ZedId} {Certification} not rejected by the sweep: a quality observation of the ZED team holds it", zedId, level);
                        continue;
                    }
                    var stage = r.CertificationStatus == ReviewRules.DesktopRejected ? "desktop" : "site";
                    (archived, details) = await RejectAsync(db, log, completion, SystemUser, zedId, level,
                        $"Rejected by the system at the {stage} assessment: the partial rejection was not reviewed within {DaysOfLevel(level)} days.", ct);
                }
                var mailed = await completion.SendRejectionAsync(zedId, level, details, ct, bySystem: true);
                log.LogInformation("{ZedId} {Certification} rejected: partial rejection not reviewed in {Days} days (archived {Archived}, mailed {Mailed})",
                    zedId, level, DaysOfLevel(level), archived, mailed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Partial rejection of {ZedId} {Certification} could not be completed", zedId, level);
            }
        }
    }
}

/// <summary>
/// 2026-12-15: <see cref="PartialRejection.RunAsync"/> five minutes after start, then every hour (PartialRejection:SweepMinutes; 0 = off),
/// on main and Surveillance. Two portal servers may both run it: each case is claimed again under the decision lock.
/// </summary>
public sealed class PartialRejectionSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<PartialRejectionSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("PartialRejection:SweepMinutes", 60);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 5)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Partial rejection sweep", stoppingToken))
                        await PartialRejection.RunAsync(scope.ServiceProvider, DateTime.Now, log, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Partial rejection sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
