using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Feedback;
using Zed.Portal.Features.CertLevels;

namespace Zed.Portal.Features.Feedback;

/// <summary>
/// 2026-12-03 (Feedback module): finds the step events of the three systems and records a "feedback due" item for each, then
/// sends the request mails. A scan of the current case rows (status and the date it was
/// set) instead of hooks in each final submit: one place reads all three databases (three-part names, as the MSME bell), and an
/// event is never missed when a case moves on twice between two sweeps.
/// <list type="bullet">
/// <item>Assessment completed (main): the assessor's final submission of the case's last assessment: a desktop-only case at
/// status 5 or 6, a case with a visit at 13 (submitted), 15 (agency QC) or 16. About the agency and the assessors.</item>
/// <item>Certificate issued (main): status 6 with DaCertificateNo (desktop-only flow) or 16 with SaCertificateNo. About the agency.</item>
/// <item>Handholding milestone completed (ZED_CONSULTANT): the milestone accepted by the unit (status 100). About the consultant
/// organisation and the lead consultant.</item>
/// <item>Surveillance done (ZED_SURVEILLANCE): 16 with SaCertificateNo, or 6 with DaCertificateNo for a round on the desktop steps.
/// About the surveillance agency and the assessors.</item>
/// <item>Incentive paid: recorded by the NEFT approval itself (<see cref="FeedbackRecorder.IncentivePaidAsync"/>).</item>
/// <item>2026-12-09 (migration 0153): each form the Admin added, on and not deleted: the module's cases at its status (for its
/// level) since the form was added (<see cref="AddedCasesSql"/>); an incentive status by its own date (<see cref="AddedIncentivesSql"/>).
/// About the same people as the module's standard form.</item>
/// </list>
/// Only events from Feedback.StartedOn (V4Settings, set by migration 0128) on, and only for steps the Admin has on.
/// </summary>
public sealed class FeedbackSweep(ISqlExecutor db, IPortalSettings settings, FeedbackMailer mailer, Zed.Core.Content.IContentBlockStore texts, ILogger<FeedbackSweep> log)
{
    public const string StartedSetting = "Feedback.StartedOn";

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): V4Settings "Feedback.AskFrom.{step}" — when the form was last switched on again or (an
    /// added form) its module, level or status changed (server time, as StartedOn). Only events from then on are asked, not every
    /// past event since the module's start or the form's creation (<see cref="FeedbackAdminController.SaveStep"/> sets it).
    /// </summary>
    public static string AskFromSetting(string stepKey) => "Feedback.AskFrom." + stepKey;

    /// <summary>The time a stored setting value is written in (StartedOn and AskFrom).</summary>
    public static string Stamp(DateTime when) => when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public sealed record CaseRow(int Id, string ZedId, string? Certification, int? CertificationStatus, string? DaCertificateNo, string? SaCertificateNo,
        string? AssessmentFlow, DateTime? CertificationStatusDate, int? NcCount, string? AgencyId, string? AgencyName,
        string? DesktopAssessorId, string? DesktopAssessorName, string? SiteAssessorId, string? SiteAssessorName, string? CoAssessorId, string? CoAssessorName);

    private const string Names =
        "c.CertificationBodyUserId AS AgencyId, a.UserName AS AgencyName, c.DesktopAssessorId, da.UserName AS DesktopAssessorName, " +
        "c.SiteAssessorId, sa.UserName AS SiteAssessorName, c.CoAssessorId, co.UserName AS CoAssessorName ";

    private static string Users(string database) =>
        $"OUTER APPLY (SELECT TOP (1) u.UserName FROM {database}.dbo.Users u WHERE u.UserId = c.CertificationBodyUserId) a " +
        $"OUTER APPLY (SELECT TOP (1) u.UserName FROM {database}.dbo.Users u WHERE u.UserId = c.DesktopAssessorId) da " +
        $"OUTER APPLY (SELECT TOP (1) u.UserName FROM {database}.dbo.Users u WHERE u.UserId = c.SiteAssessorId) sa " +
        $"OUTER APPLY (SELECT TOP (1) u.UserName FROM {database}.dbo.Users u WHERE u.UserId = c.CoAssessorId) co ";

    /// <summary>Main's cases that may have completed an assessment or been certified since the start (not yet recorded as certified).</summary>
    public const string MainCasesSql =
        "SELECT c.Id, c.ZedId, c.Certification, c.CertificationStatus, c.DaCertificateNo, c.SaCertificateNo, c.AssessmentFlow, c.CertificationStatusDate, c.NcCount, " +
        Names + "FROM ZEDCS_V2_LIVE.dbo.MsmeCertifications c " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZEDCS_V2_LIVE.dbo.Users u WHERE u.UserId = c.CertificationBodyUserId) a " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZEDCS_V2_LIVE.dbo.Users u WHERE u.UserId = c.DesktopAssessorId) da " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZEDCS_V2_LIVE.dbo.Users u WHERE u.UserId = c.SiteAssessorId) sa " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZEDCS_V2_LIVE.dbo.Users u WHERE u.UserId = c.CoAssessorId) co " +
        "WHERE c.CertificationStatus IN (5, 6, 13, 15, 16) AND c.CertificationStatusDate >= @Since AND c.ZedId NOT LIKE '%[_]%' " +
        "AND NOT EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = 'certificate' AND d.SourceSystem = 'Main' AND d.SourceId = c.Id) " +
        "AND NOT (c.CertificationStatus IN (5, 13, 15) AND EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = 'assessment' AND d.SourceSystem = 'Main' AND d.SourceId = c.Id));";

    /// <summary>Handholding milestones accepted by the unit since the start (status 100), not yet recorded.</summary>
    public const string MilestonesSql =
        "SELECT c.Id, c.ZedId, c.Certification, c.CertificationStatus, c.DaCertificateNo, c.SaCertificateNo, CAST(NULL AS varchar(20)) AS AssessmentFlow, c.CertificationStatusDate, c.NcCount, " +
        Names + "FROM ZED_CONSULTANT.dbo.MsmeCertifications c " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_CONSULTANT.dbo.Users u WHERE u.UserId = c.CertificationBodyUserId) a " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_CONSULTANT.dbo.Users u WHERE u.UserId = c.DesktopAssessorId) da " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_CONSULTANT.dbo.Users u WHERE u.UserId = c.SiteAssessorId) sa " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_CONSULTANT.dbo.Users u WHERE u.UserId = c.CoAssessorId) co " +
        "WHERE c.CertificationStatus = 100 AND c.CertificationStatusDate >= @Since AND c.ZedId NOT LIKE '%[_]%' " +
        "AND NOT EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = 'milestone' AND d.SourceSystem = 'Consultancy' AND d.SourceId = c.Id);";

    /// <summary>Surveillance rounds certified since the start, not yet recorded.</summary>
    public const string SurveillancesSql =
        "SELECT c.Id, c.ZedId, c.Certification, c.CertificationStatus, c.DaCertificateNo, c.SaCertificateNo, CAST(NULL AS varchar(20)) AS AssessmentFlow, c.CertificationStatusDate, c.NcCount, " +
        Names + "FROM ZED_SURVEILLANCE.dbo.MsmeCertifications c " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_SURVEILLANCE.dbo.Users u WHERE u.UserId = c.CertificationBodyUserId) a " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_SURVEILLANCE.dbo.Users u WHERE u.UserId = c.DesktopAssessorId) da " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_SURVEILLANCE.dbo.Users u WHERE u.UserId = c.SiteAssessorId) sa " +
        "OUTER APPLY (SELECT TOP (1) u.UserName FROM ZED_SURVEILLANCE.dbo.Users u WHERE u.UserId = c.CoAssessorId) co " +
        "WHERE ((c.CertificationStatus = 16 AND ISNULL(c.SaCertificateNo, '') <> '') OR (c.CertificationStatus = 6 AND ISNULL(c.DaCertificateNo, '') <> '')) " +
        "AND c.CertificationStatusDate >= @Since AND c.ZedId NOT LIKE '%[_]%' " +
        "AND NOT EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = 'surveillance' AND d.SourceSystem = 'Surveillance' AND d.SourceId = c.Id);";

    public sealed record SweepResult(int Recorded, int Requests);

    public async Task<SweepResult> RunAsync(CancellationToken ct)
    {
        var since = await StartAsync(ct);
        if (since is null) return new SweepResult(0, 0);
        IReadOnlyList<FeedbackStepRow> steps;
        try
        {
            steps = await new FeedbackStore(db).StepsAsync(ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Feedback sweep skipped: the feedback tables are not there (migration 0128)");
            return new SweepResult(0, 0);
        }
        var on = steps.Where(s => s.Enabled).Select(s => s.StepKey).ToHashSet(StringComparer.Ordinal);
        // 2026-12-13 (Admin audit follow-up): each form's own start (switched on again / trigger changed: AskFrom).
        var from = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var s in steps.Where(s => s.Enabled && !s.IsDeleted))
            from[s.StepKey] = AskedSince(s, since.Value, await settings.GetAsync(AskFromSetting(s.StepKey), ct));
        var recorded = 0;
        // 2026-12-22 (migration 0266): each item keeps the stage it is asked at, named as the Admin has the status now.
        var namer = await NamerAsync(ct);
        if (on.Contains(FeedbackSteps.Assessment) || on.Contains(FeedbackSteps.Certificate))
            recorded += await ScanAsync(MainCasesSql, Earliest(from, FeedbackSteps.Assessment, FeedbackSteps.Certificate), from, "main cases", (c, list) => MainEvents(c, on, list), FeedbackModules.Certification, namer, ct);
        if (on.Contains(FeedbackSteps.Milestone))
            recorded += await ScanAsync(MilestonesSql, Earliest(from, FeedbackSteps.Milestone), from, "handholding milestones", MilestoneEvents, FeedbackModules.Handholding, namer, ct);
        if (on.Contains(FeedbackSteps.Surveillance))
            recorded += await ScanAsync(SurveillancesSql, Earliest(from, FeedbackSteps.Surveillance), from, "surveillance rounds", SurveillanceEvents, FeedbackModules.Surveillance, namer, ct);
        foreach (var form in steps.Where(s => s.IsCustom && s.Enabled && !s.IsDeleted))
            recorded += await ScanAddedAsync(form, from[form.StepKey], namer, ct);

        var requests = 0;
        await mailer.SafelyAsync(async () => requests = await mailer.SendRequestsAsync(ct), "request mails");
        if (recorded + requests > 0)
            log.LogInformation("Feedback sweep: {Recorded} items recorded, {Requests} request mails", recorded, requests);
        return new SweepResult(recorded, requests);
    }

    /// <summary>The database and source system of a case module (an added form's).</summary>
    public static (string Database, string System)? CaseSource(string module) => module switch
    {
        FeedbackModules.Certification => ("ZEDCS_V2_LIVE", FeedbackRecorder.Main),
        FeedbackModules.Handholding => ("ZED_CONSULTANT", FeedbackRecorder.Consultancy),
        FeedbackModules.Surveillance => ("ZED_SURVEILLANCE", FeedbackRecorder.Surveillance),
        _ => null,
    };

    /// <summary>
    /// The module's cases at the added form's status (@Status) since it was added (@Since), of its level (@Level, null = every
    /// level), not yet recorded for the form (@StepKey, @System). As the standard forms: no copies (ZED IDs with "_").
    /// </summary>
    public static string AddedCasesSql(string module)
    {
        var (database, _) = CaseSource(module) ?? throw new ArgumentException("Not a case module.", nameof(module));
        var flow = module == FeedbackModules.Certification ? "c.AssessmentFlow" : "CAST(NULL AS varchar(20)) AS AssessmentFlow";
        return "SELECT c.Id, c.ZedId, c.Certification, c.CertificationStatus, c.DaCertificateNo, c.SaCertificateNo, " + flow + ", c.CertificationStatusDate, c.NcCount, " +
            Names + $"FROM {database}.dbo.MsmeCertifications c " + Users(database) +
            "WHERE c.CertificationStatus = @Status AND c.CertificationStatusDate >= @Since AND (@Level IS NULL OR c.Certification = @Level) AND c.ZedId NOT LIKE '%[_]%' " +
            "AND NOT EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = @StepKey AND d.SourceSystem = @System AND d.SourceId = c.Id);";
    }

    /// <summary>An incentive scheme application (an added form's): the scheme, its agencies and officers and the status's date.</summary>
    public sealed record IncentiveRow(int Id, string? ZedId, string? SchemeCode, string? SchemeLevel, string? AgencyId, string? AgencyName,
        string? OfficerId, string? OfficerName, string? OnsiteAgencyId, string? OnsiteAgencyName, string? OnsiteOfficerId, string? OnsiteOfficerName, DateTime? EventOn);

    /// <summary>The scheme applications that reached the added form's incentive status (its date column) since it was added.</summary>
    public static string AddedIncentivesSql(string status)
    {
        if (!FeedbackTriggers.IncentiveDates.TryGetValue(status, out var t)) throw new ArgumentException("Not an incentive status an added form asks at.", nameof(status));
        return "SELECT f.Id, f.ZedId, f.SchemeCode, f.SchemeLevel, f.CertificationBodyUserId AS AgencyId, a.UserName AS AgencyName, " +
            "f.FinancialAssessorId AS OfficerId, o.UserName AS OfficerName, f.OnsiteAgencyId, oa.UserName AS OnsiteAgencyName, " +
            $"f.OnsiteAssessorId AS OnsiteOfficerId, oo.UserName AS OnsiteOfficerName, CAST(f.{t.DateColumn} AS datetime) AS EventOn " +
            "FROM dbo.FinancialAssistance f " +
            "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.CertificationBodyUserId) a " +
            "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.FinancialAssessorId) o " +
            "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.OnsiteAgencyId) oa " +
            "OUTER APPLY (SELECT TOP (1) u.UserName FROM dbo.Users u WHERE u.UserId = f.OnsiteAssessorId) oo " +
            $"WHERE f.SchemeCode IS NOT NULL AND ISNULL(f.ZedId, '') <> '' AND f.{t.DateColumn} >= @Since " + (t.Condition is { } c ? $"AND {c} " : "") +
            "AND NOT EXISTS (SELECT 1 FROM dbo.FeedbackDue d WHERE d.StepKey = @StepKey AND d.SourceSystem = 'Main' AND d.SourceId = f.Id);";
    }

    /// <summary>When an added form starts asking: when it was added (never before the module's start).</summary>
    public static DateTime AddedSince(FeedbackStepRow form, DateTime started) => form.CreatedOn is { } c && c > started ? c : started;

    /// <summary>
    /// 2026-12-13 (Admin audit follow-up): when a form asks from: the module's start, an added form's creation, and the last time it
    /// was switched on again or its trigger changed (<paramref name="askFrom"/>, the stored AskFrom), whichever is latest.
    /// </summary>
    public static DateTime AskedSince(FeedbackStepRow form, DateTime started, string? askFrom)
    {
        var since = form.IsCustom ? AddedSince(form, started) : started;
        return DateTime.TryParse(askFrom, CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) && on > since ? on : since;
    }

    /// <summary>The earliest start of the steps read by one scan (each event is then kept only from its own step's start).</summary>
    private static DateTime Earliest(IReadOnlyDictionary<string, DateTime> from, params string[] steps) =>
        steps.Where(from.ContainsKey).Select(k => from[k]).DefaultIfEmpty(DateTime.MaxValue).Min();

    /// <summary>Records the items of one added form (its module's cases or incentive applications at its status) from <paramref name="since"/>.</summary>
    /// <summary>The status names with the Admin's wording (the standard names when the texts cannot be read).</summary>
    private async Task<Staff.Tat.CaseStatusNames.Namer> NamerAsync(CancellationToken ct)
    {
        try
        {
            return await Staff.Tat.CaseStatusNames.LoadAsync(texts, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Feedback sweep: the Admin's status names were not read; the standard names are kept with the items");
            return Staff.Tat.CaseStatusNames.Namer.Standards;
        }
    }

    private async Task<int> ScanAddedAsync(FeedbackStepRow form, DateTime since, Staff.Tat.CaseStatusNames.Namer namer, CancellationToken ct)
    {
        var module = form.ModuleName;
        var status = form.TriggerStatus?.Trim() ?? "";
        if (module == FeedbackModules.Incentives)
        {
            if (!FeedbackTriggers.IncentiveDates.ContainsKey(status)) return 0;
            IReadOnlyList<IncentiveRow> apps;
            try
            {
                apps = await db.QuerySqlAsync<IncentiveRow>(AddedIncentivesSql(status), new { Since = since, form.StepKey }, ct);
            }
            catch (DbException ex)
            {
                log.LogError(ex, "Feedback sweep could not read the incentive applications of form {Step}", form.StepKey);
                return 0;
            }
            var done = 0;
            foreach (var a in apps)
                if (await FeedbackRecorder.RecordAsync(db, IncentiveEvent(form.StepKey, a) with { StageStatus = status, StageName = FeedbackStage.NameOf(module, status, null, namer) },
                        IncentiveSubjects(a), log, ct) is not null) done++;
            return done;
        }
        if (CaseSource(module) is not { } source || !int.TryParse(status, NumberStyles.None, CultureInfo.InvariantCulture, out var code)) return 0;
        IReadOnlyList<CaseRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<CaseRow>(AddedCasesSql(module),
                new { Status = code, Since = since, Level = string.IsNullOrWhiteSpace(form.Level) ? null : form.Level.Trim(), form.StepKey, source.System }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Feedback sweep could not read the cases of form {Step}", form.StepKey);
            return 0;
        }
        var recorded = 0;
        foreach (var c in rows)
        {
            var (e, subjects) = AddedEvent(form.StepKey, module, c);
            e = FeedbackStage.WithStage(e, module, c.CertificationStatus, c.AssessmentFlow, namer);
            if (await FeedbackRecorder.RecordAsync(db, e, subjects, log, ct) is not null) recorded++;
        }
        return recorded;
    }

    /// <summary>An added form's item for a case: about the module's people (as its standard form), the milestone of a handholding case.</summary>
    public static (FeedbackEvent, FeedbackSubject[]) AddedEvent(string stepKey, string module, CaseRow c)
    {
        var level = c.Certification?.Trim();
        return module switch
        {
            FeedbackModules.Handholding => (new FeedbackEvent(c.ZedId.Trim(), stepKey, FeedbackRecorder.Consultancy, c.Id, level, c.NcCount, null, null, c.CertificationStatusDate),
                [
                    new(FeedbackSubjectKinds.ConsultantOrganisation, FeedbackRecorder.Consultancy, c.AgencyId, c.AgencyName),
                    new(FeedbackSubjectKinds.Consultant, FeedbackRecorder.Consultancy, c.SiteAssessorId, c.SiteAssessorName),
                ]),
            FeedbackModules.Surveillance => (new FeedbackEvent(c.ZedId.Trim(), stepKey, FeedbackRecorder.Surveillance, c.Id, level, null, null, null, c.CertificationStatusDate),
                [
                    new(FeedbackSubjectKinds.SurveillanceAgency, FeedbackRecorder.Surveillance, c.AgencyId, c.AgencyName),
                    new(FeedbackSubjectKinds.SurveillanceAssessor, FeedbackRecorder.Surveillance, c.DesktopAssessorId, c.DesktopAssessorName),
                    new(FeedbackSubjectKinds.SurveillanceAssessor, FeedbackRecorder.Surveillance, c.SiteAssessorId, c.SiteAssessorName),
                    new(FeedbackSubjectKinds.SurveillanceAssessor, FeedbackRecorder.Surveillance, c.CoAssessorId, c.CoAssessorName),
                ]),
            _ => (new FeedbackEvent(c.ZedId.Trim(), stepKey, FeedbackRecorder.Main, c.Id, level, null, null, null, c.CertificationStatusDate),
                [
                    new(FeedbackSubjectKinds.AssessmentAgency, FeedbackRecorder.Main, c.AgencyId, c.AgencyName),
                    new(FeedbackSubjectKinds.Assessor, FeedbackRecorder.Main, c.DesktopAssessorId, c.DesktopAssessorName),
                    new(FeedbackSubjectKinds.Assessor, FeedbackRecorder.Main, c.SiteAssessorId, c.SiteAssessorName),
                    new(FeedbackSubjectKinds.Assessor, FeedbackRecorder.Main, c.CoAssessorId, c.CoAssessorName),
                ]),
        };
    }

    public static FeedbackEvent IncentiveEvent(string stepKey, IncentiveRow a) =>
        new(a.ZedId!.Trim(), stepKey, FeedbackRecorder.Main, a.Id, a.SchemeLevel?.Trim() is { Length: > 0 } l ? l : null, null,
            a.SchemeCode?.Trim() is { Length: > 0 } c ? c : null, null, a.EventOn);

    public static FeedbackSubject[] IncentiveSubjects(IncentiveRow a) =>
    [
        new(FeedbackSubjectKinds.IncentiveAgency, FeedbackRecorder.Main, a.AgencyId, a.AgencyName),
        new(FeedbackSubjectKinds.VerificationOfficer, FeedbackRecorder.Main, a.OfficerId, a.OfficerName),
        new(FeedbackSubjectKinds.IncentiveAgency, FeedbackRecorder.Main, a.OnsiteAgencyId, a.OnsiteAgencyName),
        new(FeedbackSubjectKinds.VerificationOfficer, FeedbackRecorder.Main, a.OnsiteOfficerId, a.OnsiteOfficerName),
    ];

    /// <summary>The start of the module (events before it are never asked about); set to now when missing.</summary>
    private async Task<DateTime?> StartAsync(CancellationToken ct)
    {
        var value = await settings.GetAsync(StartedSetting, ct);
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var since)) return since;
        try
        {
            await settings.SetAsync(StartedSetting, Stamp(DateTime.Now), "feedback sweep", ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Feedback start date not saved");
        }
        return null;
    }

    private async Task<int> ScanAsync(string sql, DateTime since, IReadOnlyDictionary<string, DateTime> from, string what,
        Action<CaseRow, List<(FeedbackEvent, FeedbackSubject[])>> events, string module, Staff.Tat.CaseStatusNames.Namer namer, CancellationToken ct)
    {
        IReadOnlyList<CaseRow> rows;
        try
        {
            rows = await db.QuerySqlAsync<CaseRow>(sql, new { Since = since }, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "Feedback sweep could not read the {What}", what);
            return 0;
        }
        var list = new List<(FeedbackEvent, FeedbackSubject[])>();
        foreach (var r in rows)
        {
            var first = list.Count;
            events(r, list);
            for (var i = first; i < list.Count; i++)
                list[i] = (FeedbackStage.WithStage(list[i].Item1, module, r.CertificationStatus, r.AssessmentFlow, namer), list[i].Item2);
        }
        var recorded = 0;
        foreach (var (e, subjects) in list)
        {
            // 2026-12-13 (Admin audit follow-up): an event before its own step's start (switched on again later) is not asked.
            if (from.TryGetValue(e.StepKey, out var start) && e.EventOn is { } at && at < start) continue;
            if (await FeedbackRecorder.RecordAsync(db, e, subjects, log, ct) is not null) recorded++;
        }
        return recorded;
    }

    /// <summary>Main's case: assessment completed and / or certificate issued (the steps that are on).</summary>
    public static void MainEvents(CaseRow c, ISet<string> on, List<(FeedbackEvent, FeedbackSubject[])> list)
    {
        var status = c.CertificationStatus ?? 0;
        var desktopOnly = CaseFlows.IsDesktop(c.AssessmentFlow, c.Certification);
        var level = c.Certification?.Trim();
        var assessed = desktopOnly ? status is 5 or 6 : status is 13 or 15 or 16;
        var certified = (status == 6 && desktopOnly && !string.IsNullOrWhiteSpace(c.DaCertificateNo)) || (status == 16 && !string.IsNullOrWhiteSpace(c.SaCertificateNo));
        const string sys = FeedbackRecorder.Main;
        if (assessed && on.Contains(FeedbackSteps.Assessment))
            list.Add((new FeedbackEvent(c.ZedId.Trim(), FeedbackSteps.Assessment, sys, c.Id, level, null, null, null, c.CertificationStatusDate),
                [
                    new(FeedbackSubjectKinds.AssessmentAgency, sys, c.AgencyId, c.AgencyName),
                    new(FeedbackSubjectKinds.Assessor, sys, c.DesktopAssessorId, c.DesktopAssessorName),
                    new(FeedbackSubjectKinds.Assessor, sys, desktopOnly ? null : c.SiteAssessorId, c.SiteAssessorName),
                    new(FeedbackSubjectKinds.Assessor, sys, desktopOnly ? null : c.CoAssessorId, c.CoAssessorName),
                ]));
        if (certified && on.Contains(FeedbackSteps.Certificate))
            list.Add((new FeedbackEvent(c.ZedId.Trim(), FeedbackSteps.Certificate, sys, c.Id, level, null, null, null, c.CertificationStatusDate),
                [new(FeedbackSubjectKinds.AssessmentAgency, sys, c.AgencyId, c.AgencyName)]));
    }

    /// <summary>A milestone accepted by the unit: about the consultant organisation and the lead consultant.</summary>
    public static void MilestoneEvents(CaseRow c, List<(FeedbackEvent, FeedbackSubject[])> list)
    {
        const string sys = FeedbackRecorder.Consultancy;
        list.Add((new FeedbackEvent(c.ZedId.Trim(), FeedbackSteps.Milestone, sys, c.Id, c.Certification?.Trim(), c.NcCount, null, null, c.CertificationStatusDate),
            [
                new(FeedbackSubjectKinds.ConsultantOrganisation, sys, c.AgencyId, c.AgencyName),
                new(FeedbackSubjectKinds.Consultant, sys, c.SiteAssessorId, c.SiteAssessorName),
            ]));
    }

    /// <summary>
    /// A surveillance round certified: about the surveillance agency and the assessors. 2026-12-18 (Admin review): by the round's
    /// record, not the level's name: 6 with its desktop number (a round on the old desktop steps) or 16 after its visit.
    /// </summary>
    public static void SurveillanceEvents(CaseRow c, List<(FeedbackEvent, FeedbackSubject[])> list)
    {
        var status = c.CertificationStatus ?? 0;
        if (status == 6 && string.IsNullOrWhiteSpace(c.DaCertificateNo)) return;
        const string sys = FeedbackRecorder.Surveillance;
        list.Add((new FeedbackEvent(c.ZedId.Trim(), FeedbackSteps.Surveillance, sys, c.Id, c.Certification?.Trim(), null, null, null, c.CertificationStatusDate),
            [
                new(FeedbackSubjectKinds.SurveillanceAgency, sys, c.AgencyId, c.AgencyName),
                new(FeedbackSubjectKinds.SurveillanceAssessor, sys, c.DesktopAssessorId, c.DesktopAssessorName),
                new(FeedbackSubjectKinds.SurveillanceAssessor, sys, status == 16 ? c.SiteAssessorId : null, c.SiteAssessorName),
                new(FeedbackSubjectKinds.SurveillanceAssessor, sys, status == 16 ? c.CoAssessorId : null, c.CoAssessorName),
            ]));
    }
}

/// <summary>
/// On the main portal: runs <see cref="FeedbackSweep"/> two minutes after start, then every 10 minutes (Feedback:SweepMinutes;
/// 0 = off). Registered main-only in PortalSetup.
/// </summary>
public sealed class FeedbackSweepService(IServiceScopeFactory scopes, IConfiguration config, ILogger<FeedbackSweepService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = config.GetValue("Feedback:SweepMinutes", 10);
        if (minutes <= 0) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(minutes, 2)), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    if (!await Zed.Core.Maintenance.SweepMaintenance.PausedAsync(scope.ServiceProvider, log, "Feedback sweep", stoppingToken))
                        await scope.ServiceProvider.GetRequiredService<FeedbackSweep>().RunAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Feedback sweep failed");
                }
                await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
