using System.Data.Common;
using System.Text.RegularExpressions;
using Zed.Core.Data;
using static Zed.Portal.Features.Incentives.SchemeApplications;

namespace Zed.Portal.Features.Incentives.Staff;

/// <summary>
/// The scheme applications' timed rules (2026-11-20, approved), run by <see cref="SchemeSweepService"/>:
/// <list type="bullet">
/// <item>a correction round not answered by its CorrectionDueOn is rejected ("Correction not received in time"; mail to the unit);</item>
/// <item>2026-12-29 (the user: "if the applicant ... applied for any incentives, after that the certificate is suspended or
/// withdrawn, do not stop the process"): an application is no longer put on hold when the certificate is suspended or withdrawn.
/// The ones this sweep had put on hold for that reason (<see cref="IsCertificateHold"/>) go on from the stage they were at; an
/// application on hold for any other reason stays with the Master Admin (resume or reject).</item>
/// </list>
/// The other automatic rejection of the design — the last correction round answered and still not valid — happens when the assessor
/// chooses Correction with no round left (<see cref="SchemeAssessorController.LastRoundReason"/>).
/// </summary>
public sealed partial class SchemeSweep(ISqlExecutor db, IServiceProvider services, ILogger<SchemeSweep> log)
{
    public const string LateReason = "Correction not received in time";

    internal const string OverdueSql =
        "SELECT " + Columns + " FROM dbo.FinancialAssistance WHERE SchemeCode IS NOT NULL AND SchemeStatus = 'Correction' " +
        "AND CorrectionDueOn < @Today AND ISNULL(VerificationStatus, 0) <> 6;";

    /// <summary>Applications on hold; the ones held for the certificate are released (<see cref="IsCertificateHold"/>).</summary>
    internal const string OnHoldSql =
        "SELECT " + Columns + " FROM dbo.FinancialAssistance WHERE SchemeCode IS NOT NULL AND SchemeStatus = 'OnHold' " +
        "AND HoldReason LIKE 'Certificate %' AND ISNULL(VerificationStatus, 0) <> 6;";

    /// <summary>The statuses an application is held from (and resumes to).</summary>
    public static readonly IReadOnlySet<string> Holdable = new HashSet<string>
        { Submitted, WithAgency, WithAssessor, Verifying, Correction, Qc, OnsiteAllot, OnsiteWithAgency, OnsiteWithAssessor, OnsiteVisit, Approved };

    /// <summary>
    /// Phase 2: applications waiting for an onsite agency that the round robin may try again (not the ones an onsite agency sent
    /// back to the Master Admin with a "Master Admin" reason).
    /// </summary>
    internal const string OnsiteWaitingSql =
        "SELECT Id FROM dbo.FinancialAssistance WHERE SchemeCode IS NOT NULL AND SchemeStatus = 'OnsiteAllot' AND OnsiteAgencyId IS NULL " +
        "AND ISNULL(OnsiteAllotmentType, '') <> 'MasterAdmin' AND ISNULL(VerificationStatus, 0) <> 6;";

    /// <summary>
    /// Phase 2: onsite decisions made in the assessor app not mailed yet (the mobile API has no scheme mail templates): a
    /// recommendation tells the onsite agency (its QC), a rejection tells the unit. Marked before mailing (at most one mail).
    /// </summary>
    internal const string OnsiteDecidedSql =
        "SELECT Id FROM dbo.FinancialAssistance WHERE SchemeCode IS NOT NULL AND VisitSubmittedOn IS NOT NULL " +
        "AND (OnsiteNotifiedOn IS NULL OR OnsiteNotifiedOn < VisitSubmittedOn) AND SchemeStatus IN ('Qc', 'Rejected');";

    internal const string OnsiteNotifiedSql = "UPDATE dbo.FinancialAssistance SET OnsiteNotifiedOn = GETDATE() WHERE Id = @Id;";

    private sealed class IdRow
    {
        public int Id { get; init; }
    }

    /// <param name="Resumed">2026-12-29: applications held for a suspended or withdrawn certificate that go on again.</param>
    /// <param name="OnsiteAllotted">Phase 2: applications the onsite round robin allotted on this run.</param>
    public sealed record Result(int Rejected, int Resumed, int OnsiteAllotted = 0);

    public async Task<Result> RunAsync(CancellationToken ct)
    {
        var rejected = 0;
        var resumed = 0;
        try
        {
            var overdue = await db.QuerySqlAsync<Row>(OverdueSql, new { Today = DateTime.Today }, ct);
            foreach (var r in overdue)
            {
                await using (await SchemeCaseLock.EnterAsync(db, ct))
                {
                    var c = await SchemeCases.LoadAsync(db, r.Id, ct);
                    if (c is null || c.Status != Correction || c.CorrectionDueOn is not { } due || due >= DateTime.Today) continue;
                    c.Status = Rejected;
                    c.ReasonForRejection = LateReason;
                    c.DecidedOn = DateTime.Now;
                    if (!await SchemeCases.SaveAsync(db, c, ct)) continue;
                    rejected++;
                    await SchemeCases.HistoryAsync(db, log, c, $"Scheme application rejected automatically: {LateReason} (due {due:dd-MMM-yyyy})", ct);
                    await SchemeServices.Get<SchemeNotifier>(services).RejectedAsync(c, LateReason, ct);
                }
            }
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Scheme sweep: overdue corrections not processed");
        }

        try
        {
            foreach (var r in (await db.QuerySqlAsync<Row>(OnHoldSql, null, ct)).Where(r => IsCertificateHold(r.HoldReason)))
            {
                await using (await SchemeCaseLock.EnterAsync(db, ct))
                {
                    var c = await SchemeCases.LoadAsync(db, r.Id, ct);
                    if (c is null || c.Status != OnHold || !IsCertificateHold(c.HoldReason)) continue;
                    if (await ResumeLockedAsync(c, "the system (a suspended or withdrawn certificate no longer stops an application)", ct)) resumed++;
                }
            }
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Scheme sweep: applications on hold for their certificate not resumed");
        }

        // Phase 2: the onsite round robin tries again the applications still waiting for an onsite agency (as the agencies change).
        var onsiteAllotted = 0;
        try
        {
            var waiting = await db.QuerySqlAsync<IdRow>(OnsiteWaitingSql, null, ct);
            var onsite = SchemeServices.Get<Onsite.OnsiteAllotment>(services);
            foreach (var w in waiting)
                if (await onsite.AutoAllotAsync(w.Id, ct) is not null) onsiteAllotted++;
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Scheme sweep: the onsite allotments not retried");
        }

        try
        {
            var decided = await db.QuerySqlAsync<IdRow>(OnsiteDecidedSql, null, ct);
            var notifier = decided.Count > 0 ? SchemeServices.Get<SchemeNotifier>(services) : null;
            foreach (var d in decided)
            {
                var c = await SchemeCases.LoadAsync(db, d.Id, ct);
                await db.ExecuteSqlAsync(OnsiteNotifiedSql, new { d.Id }, ct);
                if (c is null) continue;
                if (c.Status == Qc)
                    await notifier!.OnsiteSubmittedAsync(c, ct);
                else if (c.Status == Rejected)
                    await notifier!.RejectedAsync(c, c.ReasonForRejection ?? "", ct);
            }
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Scheme sweep: the onsite decisions not mailed");
        }

        if (rejected > 0 || resumed > 0 || onsiteAllotted > 0)
            log.LogInformation("Scheme sweep: {Rejected} rejected (correction late), {Resumed} resumed (held for their certificate), {Onsite} allotted for onsite verification", rejected, resumed, onsiteAllotted);
        else log.LogDebug("Scheme sweep: nothing to do");
        return new Result(rejected, resumed, onsiteAllotted);
    }

    /// <summary>The hold reason's start once an application goes on again ("Resumed: Certificate B-1 SUSPENDED (was Verifying)").</summary>
    public const string ResumedPrefix = "Resumed: ";

    /// <summary>
    /// The text this sweep wrote until 2026-12-29 when it put an application on hold for its certificate: "Certificate B-1
    /// SUSPENDED (was Verifying)". Any other hold reason is not the certificate's.
    /// </summary>
    public static bool IsCertificateHold(string? holdReason) => CertificateHoldPattern().IsMatch(holdReason?.Trim() ?? "");

    /// <summary>
    /// An application on hold goes on where it was (<see cref="ResumeStatus"/>): the Master Admin's Resume and this sweep. The
    /// caller holds the case lock. False when the application changed meanwhile.
    /// </summary>
    /// <param name="by">Who resumed it, for the history ("Scheme application resumed (Verifying) by ...").</param>
    internal async Task<bool> ResumeLockedAsync(SchemeCase c, string by, CancellationToken ct)
    {
        var next = ResumeStatus(c.HoldReason);
        // Back to the agency stage it was at; a missing agency or assessor means an earlier stage.
        if (next is WithAgency && c.Agency is null) next = Submitted;
        if (next is WithAssessor or Verifying or Correction && c.Assessor is null) next = c.Agency is null ? Submitted : WithAgency;
        // Phase 2: the onsite stage resumes at its own steps (no onsite agency → OnsiteAllot, no onsite assessor → OnsiteWithAgency).
        if (next is OnsiteWithAgency && c.OnsiteAgency is null) next = OnsiteAllot;
        if (next is OnsiteWithAssessor or OnsiteVisit && c.OnsiteAssessor is null) next = c.OnsiteAgency is null ? OnsiteAllot : OnsiteWithAgency;
        // An approved (unpaid) application resumes as Approved, so NEFT lists it again; without its amount it goes back to the QC.
        if (next == Approved && c.ApprovedAmount is null) next = Qc;
        if (next == Qc && (c.OnsiteAgency is null ? c.Assessor is null : c.OnsiteAssessor is null))
            next = c.OnsiteAgency is not null ? OnsiteWithAgency : c.Agency is null ? Submitted : WithAgency;
        if (next == Correction)
        {
            var days = (await SchemeServices.Get<SchemeStore>(services).FindAsync(c.Code, ct))?.Verification.CorrectionDays ?? 30;
            c.CorrectionDueOn = DateTime.Today.AddDays(days);
        }
        var reason = c.HoldReason;
        c.Status = next;
        c.HoldReason = reason is { Length: > 0 } ? (ResumedPrefix + reason)[..Math.Min(500, ResumedPrefix.Length + reason.Length)] : null;
        if (!await SchemeCases.SaveAsync(db, c, ct)) return false;
        await SchemeCases.HistoryAsync(db, log, c, $"Scheme application resumed ({next}) by {by}; it was on hold: {reason}", ct);
        await SchemeServices.Get<SchemeNotifier>(services).ResumedAsync(c, SchemeNotifier.StageWords(next), ct);
        var allotment = SchemeServices.Get<SchemeAllotment>(services);
        if (next == Submitted && await allotment.AutoAllotOnAsync(c.Code, ct) && await SchemeCases.LoadAsync(db, c.Id, ct) is { } waiting)
            await allotment.AllotLockedAsync(waiting, ct);
        if (next == OnsiteAllot && await SchemeCases.LoadAsync(db, c.Id, ct) is { } back)
            await SchemeServices.Get<Onsite.OnsiteAllotment>(services).AllotLockedAsync(back, ct);
        return true;
    }

    /// <summary>The status an OnHold application resumes to (from <see cref="HoldText"/>), Submitted when not known.</summary>
    public static string ResumeStatus(string? holdReason) =>
        WasPattern().Match(holdReason ?? "") is { Success: true } m && Holdable.Contains(m.Groups[1].Value) ? m.Groups[1].Value : Submitted;

    [GeneratedRegex(@"^Certificate .+ (SUSPENDED|WITHDRAWN) \(was \w+\)$", RegexOptions.IgnoreCase)]
    private static partial Regex CertificateHoldPattern();

    [GeneratedRegex(@"\(was (\w+)\)\s*$")]
    private static partial Regex WasPattern();
}

/// <summary>
/// On the main portal: runs <see cref="SchemeSweep"/> three minutes after start, then every 15 minutes (Schemes:SweepMinutes;
/// 0 = off). Registered main-only in PortalSetup.
/// </summary>
public sealed class SchemeSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<SchemeSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("Schemes:SweepMinutes", 15);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 3)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Scheme sweep", stoppingToken))
                        await SchemeServices.Get<SchemeSweep>(scope.ServiceProvider).RunAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Scheme sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
