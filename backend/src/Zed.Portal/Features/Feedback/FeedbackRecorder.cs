using System.Data.Common;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Core.Http;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// A step event that asks the unit for feedback: the source row (its system and Id), the level, milestone or scheme. 2026-12-22
/// (migration 0266): the stage it is asked at, the case's status code and that status's name then (<see cref="FeedbackStage"/>).
/// </summary>
public sealed record FeedbackEvent(string ZedId, string StepKey, string SourceSystem, int SourceId, string? Level, int? Milestone,
    string? SchemeCode, string? Topic, DateTime? EventOn, string? StageStatus = null, string? StageName = null);

/// <summary>Who the item is about (dbo.FeedbackSubjects), with the name at that time.</summary>
public sealed record FeedbackSubject(string Kind, string System, string? UserId, string? UserName);

/// <summary>
/// 2026-12-03 (Feedback module): writes the "feedback due" items, always in the main database (three-part names, so the
/// Consultancy portal's NEFT payment can record one too), once per step and source row (UX_FeedbackDue_Source). The request
/// mail is sent afterwards by the main portal's sweep (<see cref="FeedbackSweep"/>).
/// </summary>
public static class FeedbackRecorder
{
    public const string Main = "Main", Consultancy = "Consultancy", Surveillance = "Surveillance";

    public const string InsertDueSql =
        "INSERT INTO ZEDCS_V2_LIVE.dbo.FeedbackDue (ZedId, StepKey, SourceSystem, SourceId, Level, Milestone, SchemeCode, Topic, EventOn, StageStatus, StageName) OUTPUT INSERTED.Id " +
        "SELECT @ZedId, @StepKey, @SourceSystem, @SourceId, @Level, @Milestone, @SchemeCode, @Topic, @EventOn, @StageStatus, @StageName " +
        "WHERE NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.FeedbackDue WHERE StepKey = @StepKey AND SourceSystem = @SourceSystem AND SourceId = @SourceId);";

    public const string InsertSubjectSql =
        "INSERT INTO ZEDCS_V2_LIVE.dbo.FeedbackSubjects (DueId, SubjectKind, SubjectSystem, UserId, UserName) VALUES (@DueId, @Kind, @System, @UserId, @UserName);";

    public const string StepEnabledSql = "SELECT Enabled FROM ZEDCS_V2_LIVE.dbo.FeedbackSteps WHERE StepKey = @StepKey;";

    /// <summary>Records the item and its subjects; its Id, or null when it was recorded before (or could not be written).</summary>
    public static async Task<int?> RecordAsync(ISqlExecutor db, FeedbackEvent e, IEnumerable<FeedbackSubject> subjects, ILogger log, CancellationToken ct)
    {
        int? id;
        try
        {
            id = (await db.QuerySqlAsync<int>(InsertDueSql, new
            {
                e.ZedId,
                e.StepKey,
                e.SourceSystem,
                e.SourceId,
                e.Level,
                e.Milestone,
                e.SchemeCode,
                e.Topic,
                e.EventOn,
                StageStatus = FeedbackStage.Clip(e.StageStatus, FeedbackStage.MaxStatus),
                StageName = FeedbackStage.Clip(e.StageName, FeedbackStage.MaxName),
            }, ct)).Cast<int?>().FirstOrDefault();
        }
        catch (DbException ex)
        {
            // A second writer won the unique index, or 0128 is not applied yet.
            log.LogWarning(ex, "Feedback item not recorded: {Step} {System}/{Id} of {ZedId}", e.StepKey, e.SourceSystem, e.SourceId, e.ZedId);
            return null;
        }
        if (id is not { } dueId || dueId <= 0) return null;
        var rows = subjects
            .Where(s => !string.IsNullOrWhiteSpace(s.UserId))
            .GroupBy(s => (s.Kind, Id: s.UserId!.Trim().ToUpperInvariant())).Select(g => g.First())
            .Select(s => new { DueId = dueId, s.Kind, s.System, UserId = Cut(s.UserId!.Trim(), 50), UserName = s.UserName?.Trim() is { Length: > 0 } n ? Cut(n, 200) : null })
            .ToList();
        if (rows.Count > 0)
        {
            try
            {
                await db.ExecuteSqlAsync(InsertSubjectSql, rows, ct);
            }
            catch (DbException ex)
            {
                log.LogError(ex, "Feedback subjects not recorded for item {Id}", dueId);
            }
        }
        return dueId;
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>Whether the step is on (a missing table or row: off).</summary>
    public static async Task<bool> StepOnAsync(ISqlExecutor db, string stepKey, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<bool>(StepEnabledSql, new { StepKey = stepKey }, ct)).FirstOrDefault();
        }
        catch (DbException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ incentive paid (NEFT approval)

    public sealed record PaymentRow(int Id, string? ZedId, string? CertificationType, string? SchemeCode, string? SchemeLevel,
        string? AgencyId, string? AgencyName, string? OfficerId, string? OfficerName,
        string? OnsiteAgencyId, string? OnsiteAgencyName, string? OnsiteOfficerId, string? OnsiteOfficerName);

    /// <summary>The paid application on main (FA, the Admin's schemes): desktop agency and officer, onsite agency and officer.</summary>
    public const string MainPaymentSql =
        "SELECT TOP (1) f.Id, f.ZedId, f.CertificationType, f.SchemeCode, f.SchemeLevel, " +
        "f.CertificationBodyUserId AS AgencyId, a.UserName AS AgencyName, f.FinancialAssessorId AS OfficerId, o.UserName AS OfficerName, " +
        "f.OnsiteAgencyId, oa.UserName AS OnsiteAgencyName, f.OnsiteAssessorId AS OnsiteOfficerId, oo.UserName AS OnsiteOfficerName " +
        "FROM dbo.FinancialAssistance f " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.CertificationBodyUserId) a " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.FinancialAssessorId) o " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.OnsiteAgencyId) oa " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.OnsiteAssessorId) oo " +
        "WHERE f.Id = @Id;";

    /// <summary>The paid Technology Upgradation application on the Consultancy portal (its own database; no scheme or onsite columns).</summary>
    public const string ConsultancyPaymentSql =
        "SELECT TOP (1) f.Id, f.ZedId, f.CertificationType, CAST(NULL AS varchar(40)) AS SchemeCode, CAST(NULL AS varchar(50)) AS SchemeLevel, " +
        "f.CertificationBodyUserId AS AgencyId, a.UserName AS AgencyName, f.FinancialAssessorId AS OfficerId, o.UserName AS OfficerName, " +
        "CAST(NULL AS varchar(50)) AS OnsiteAgencyId, CAST(NULL AS varchar(100)) AS OnsiteAgencyName, CAST(NULL AS varchar(50)) AS OnsiteOfficerId, CAST(NULL AS varchar(100)) AS OnsiteOfficerName " +
        "FROM dbo.FinancialAssistance f " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.CertificationBodyUserId) a " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.FinancialAssessorId) o " +
        "WHERE f.Id = @Id;";

    /// <summary>
    /// The incentive of application <paramref name="applicationId"/> was paid (NeftController.Approve, main or Consultancy): a
    /// feedback item about the incentive agency and the verification officer. Never fails the payment.
    /// </summary>
    public static async Task IncentivePaidAsync(ISqlExecutor db, PortalSystem system, int applicationId, string? topic, ILogger log, CancellationToken ct)
    {
        try
        {
            if (!await StepOnAsync(db, FeedbackSteps.Incentive, ct)) return;
            var consultancy = system == PortalSystem.Consultancy;
            var row = (await db.QuerySqlAsync<PaymentRow>(consultancy ? ConsultancyPaymentSql : MainPaymentSql, new { Id = applicationId }, ct)).FirstOrDefault();
            if (row?.ZedId is not { Length: > 0 } zedId) return;
            var source = consultancy ? Consultancy : Main;
            var level = row.SchemeLevel is { Length: > 0 } l ? l : row.CertificationType;
            await RecordAsync(db,
                new FeedbackEvent(zedId.Trim(), FeedbackSteps.Incentive, source, row.Id, level?.Trim(), null, row.SchemeCode?.Trim() is { Length: > 0 } c ? c : null,
                    topic?.Trim() is { Length: > 0 } t ? (t.Length > 200 ? t[..200] : t) : null, DateTime.Now,
                    FeedbackStage.IncentivePaid, FeedbackStage.NameOf(FeedbackModules.Incentives, FeedbackStage.IncentivePaid, null, null)),
                [
                    new FeedbackSubject(FeedbackSubjectKinds.IncentiveAgency, source, row.AgencyId, row.AgencyName),
                    new FeedbackSubject(FeedbackSubjectKinds.VerificationOfficer, source, row.OfficerId, row.OfficerName),
                    new FeedbackSubject(FeedbackSubjectKinds.IncentiveAgency, source, row.OnsiteAgencyId, row.OnsiteAgencyName),
                    new FeedbackSubject(FeedbackSubjectKinds.VerificationOfficer, source, row.OnsiteOfficerId, row.OnsiteOfficerName),
                ], log, ct);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            log.LogError(ex, "Incentive feedback item not recorded for application {Id}", applicationId);
        }
    }
}
