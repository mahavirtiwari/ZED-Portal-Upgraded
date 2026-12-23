using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Msme;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

// ====================================================================== page model (JSON)

/// <summary>
/// 2026-12-23 (approved design docs/designs/milestone-reports.html): what the handholding milestone report's pages show beside the
/// older fields of <see cref="ReportPageMilestone"/>. Everything is read from the live data each time; what was not recorded is empty.
/// Dates are ISO (yyyy-MM-dd); the page words them.
/// </summary>
public sealed record ReportMilestoneDetail(
    ReportMilestoneUnit Unit, string Organisation, IReadOnlyList<string> VisitDays, IReadOnlyList<ReportMilestonePerson> Team,
    IReadOnlyList<ReportMilestoneEvent> Events, IReadOnlyList<ReportMilestoneParameter> Parameters, IReadOnlyList<CaseStudyGroupView> Figures,
    CaseStudyOwner? Owner, string ClosingRemarks, ReportMilestoneSign Submitted, ReportMilestoneSign Checked, ReportMilestoneSign Accepted)
{
    /// <summary>2026-12-23: Milestone 3's savings (the fields the Admin shows as a saving), or null.</summary>
    public CaseStudySavingsView? Savings { get; init; }
}

public sealed record ReportMilestoneUnit(string Address, string Latitude, string Longitude, string Udyam, string EnterpriseType, IReadOnlyList<ReportPageNic> Nic,
    IReadOnlyList<string> Products, IReadOnlyList<string> RawMaterials, CaseStudyPhoto? Exterior, string ContactName, string ContactDesignation,
    string? ExistingBadge, string? Badge);

/// <param name="Role">lead, co or expert.</param>
/// <param name="Days">The days the consultant punched in at the unit for this milestone.</param>
public sealed record ReportMilestonePerson(string Role, string Name, IReadOnlyList<string> Days);

/// <param name="Kind">open, zed (Training on ZED), plan (training on the handholding plan) or close.</param>
/// <param name="Date">yyyy-MM-dd, or as recorded when it is not a date; <paramref name="Time"/> HH:mm, or as recorded.</param>
public sealed record ReportMilestoneEvent(string Kind, string Date, string Time, string Topic, string Text, string By, IReadOnlyList<ReportPageRow> People);

/// <param name="Results">Yes, Partial, No or "" (not recorded) at milestone 1, up to the report's milestone.</param>
/// <param name="Exempted">Exempted, with nothing recorded: named only.</param>
public sealed record ReportMilestoneParameter(string Number, string Name, bool Exempted, IReadOnlyList<string> Results, IReadOnlyList<ReportMilestoneRequirementView> Requirements);

/// <param name="Gaps">Gaps written for the requirement that belong to no one checkpoint; <paramref name="Actions"/>: the same, of the plan.</param>
/// <param name="Remarks">The consultant's remarks on the requirement at the report's milestone.</param>
public sealed record ReportMilestoneRequirementView(string Number, string Text, IReadOnlyList<string> Results, IReadOnlyList<ReportMilestoneCheckpoint> Checkpoints,
    IReadOnlyList<string> Gaps, IReadOnlyList<ReportMilestoneAction> Actions, string Days, IReadOnlyList<string> Technology, string Rationale, IReadOnlyList<string> Remarks);

public sealed record ReportMilestoneCheckpoint(string Number, string Text, IReadOnlyList<string> Points, IReadOnlyList<string> Results,
    IReadOnlyList<string> Gaps, IReadOnlyList<string> Remarks, IReadOnlyList<ReportMilestoneAction> Actions);

/// <param name="Done">Completed / pending at this progress review; null when not recorded (and always at milestone 1).</param>
public sealed record ReportMilestoneAction(string Text, bool? Done);

public sealed record ReportMilestoneSign(string Name, string Date);

/// <summary>What the milestone report reads beside ZED_CONSULTANT.</summary>
/// <param name="MainDb">ZEDCS_V2_LIVE, for the unit's products, raw materials and contact person (null: left out).</param>
/// <param name="FileRoots">Where the consultant app's files are (<see cref="MilestoneFiles.Roots"/>).</param>
/// <param name="PublicBaseUrl">This portal's address, for the QR code of the owner's video.</param>
public sealed record MilestoneSources(ISqlExecutor? MainDb, IReadOnlyList<(string Root, bool AppLayout)> FileRoots, string PublicBaseUrl);

// ====================================================================== builder

public sealed partial class ReportPages
{
    /// <summary>The milestone's own row (an old case has one row, whose NcCount is the current milestone).</summary>
    internal const string MilestoneRowSql =
        "SELECT CAST(C.Id AS bigint) AS Id, C.NcCount, C.CertificationStatus, C.CertificationStatusDate, C.BdsFromDate, C.SiteAssessorId, C.CoAssessorId, C.TechExpert, " +
        "C.CertificationBodyUserId, (SELECT TOP (1) M.OwnerName FROM dbo.Msme M WHERE M.ZedId = @UnitId) AS OwnerName " +
        "FROM dbo.MsmeCertifications C WHERE C.ZedId = @ZedId AND C.Certification = @Certification ORDER BY C.NcCount, C.Id;";

    /// <summary>The names of the consultants and the Consultant Organisation.</summary>
    internal const string MilestoneNamesSql = "SELECT UserId, UserName FROM dbo.Users WHERE UserId IN @Ids;";

    /// <summary>Milestone 1's gaps, plan and technology (they are written at milestone 1 only, and read at every milestone).</summary>
    internal const string MilestoneBulletsSql =
        "SELECT RequirementId, ReqType, BulletPoints FROM dbo.MsmeRequirementBullets " +
        "WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = 1 ORDER BY Id;";

    internal const string MilestoneTrainingsSql =
        "SELECT TrainingType, TrainingTopic, TrainingDate, TrainingTime, Remarks, AssessorId FROM dbo.TrainingInfo " +
        "WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone ORDER BY Id;";

    /// <summary>When the meetings were held: the photo taken there (the phone's clock), else when the meeting was saved.</summary>
    internal const string MilestoneMeetingsSql =
        "SELECT M.MeetingType, M.CreatedDate, " +
        "(SELECT TOP (1) P.[TimeStamp] FROM dbo.SaPhotos P WHERE P.ZedId = M.ZedId AND P.Certification = M.CertificationType AND P.NcCount = M.NcCount " +
        "AND P.PhotoType = M.MeetingType AND P.[TimeStamp] <> '' ORDER BY P.Id) AS Stamp " +
        "FROM dbo.Meetings M WHERE M.ZedId = @ZedId AND M.CertificationType = @Certification AND M.NcCount = @Milestone " +
        "AND M.MeetingType IN ('Open Meeting', 'Close Meeting') ORDER BY M.Id;";

    /// <summary>The lead's closing remarks: the milestone's last 'SA' comment, as the milestone page shows it.</summary>
    internal const string MilestoneClosingSql =
        "SELECT TOP (1) SaAssessorRemarks AS Value FROM dbo.AssessorComments " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @Milestone AND AssessmentType = 'SA' ORDER BY Id DESC;";

    internal const string MilestoneHistorySql =
        "SELECT StatusType, MAX(CreatedDate) AS CreatedDate FROM dbo.MsmeHistory WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount = @Milestone " +
        "AND StatusType IN ('SubmittedByConsultant', 'Completed', 'ApplicantAcceptedOn') GROUP BY StatusType;";

    /// <summary>The raw materials of the unit's latest certification (main's dbo.MsmeRawMaterials as first entered). @ZedId.</summary>
    internal const string MilestoneMaterialsSql =
        "SELECT RawMaterialName AS Value FROM dbo.MsmeRawMaterials R WHERE R.ZedId = @ZedId AND ISNULL(R.NcCount, 0) = 0 AND R.Certification = " +
        "(SELECT TOP (1) L.Certification FROM dbo.MsmeRawMaterials L WHERE L.ZedId = @ZedId AND ISNULL(L.NcCount, 0) = 0 ORDER BY L.Id DESC) ORDER BY R.Id;";

    /// <summary>The columns of <see cref="MilestoneRowSql"/>.</summary>
    public sealed class MilestoneCaseRow
    {
        public long Id { get; init; }
        public int? NcCount { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public DateTime? BdsFromDate { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public string? TechExpert { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? OwnerName { get; init; }
    }

    public sealed class MilestoneNameRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
    }

    public sealed class MilestoneBulletRow
    {
        public string? RequirementId { get; init; }
        public string? ReqType { get; init; }
        public string? BulletPoints { get; init; }
    }

    public sealed class MilestoneTrainingRow
    {
        public string? TrainingType { get; init; }
        public string? TrainingTopic { get; init; }
        public string? TrainingDate { get; init; }
        public string? TrainingTime { get; init; }
        public string? Remarks { get; init; }
        public string? AssessorId { get; init; }
    }

    public sealed class MilestoneMeetingRow
    {
        public string? MeetingType { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? Stamp { get; init; }
    }

    public sealed class MilestoneTextRow
    {
        public string? Value { get; init; }
    }

    public sealed class MilestoneHistoryRow
    {
        public string? StatusType { get; init; }
        public DateTime? CreatedDate { get; init; }
    }

    /// <param name="existing">The level the unit had when the round started ("" when none).</param>
    private async Task<ReportMilestoneDetail> MilestoneDetailAsync(ISqlExecutor db, MilestoneSources? sources, string zedId, string level, int milestone,
        ResultSets sets, MilestoneReportData data, string existing, CancellationToken ct)
    {
        var baseId = AssessmentInput.BaseZedId(zedId);
        var args = new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), UnitId = AssessmentInput.Ansi(baseId), Milestone = milestone };
        var unitArgs = new { ZedId = AssessmentInput.Ansi(baseId) };
        // One part that cannot be read (an older database) leaves that part out, never the report.
        async Task<IReadOnlyList<T>> Read<T>(ISqlExecutor from, string sql, object a, string what)
        {
            try
            {
                return await from.QuerySqlAsync<T>(sql, a, ct);
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Milestone {Milestone} report of {ZedId} {Level}: {What} could not be read", milestone, zedId, level, what);
                return [];
            }
        }
        var main = sources?.MainDb;
        var roots = sources?.FileRoots ?? [];

        // ----- who and when
        var caseRows = await Read<MilestoneCaseRow>(db, MilestoneRowSql, args, "the case");
        var own = caseRows.LastOrDefault(r => r.NcCount == milestone);
        var row = own ?? caseRows.LastOrDefault() ?? new MilestoneCaseRow();
        var punches = (await MilestoneAttendance.ReadAsync(db, zedId, level, log, ct))
            .Where(p => p.MileStoneNo?.Trim() == milestone.ToString(CultureInfo.InvariantCulture) && MilestoneAttendance.When(p) is not null).ToList();
        var trainings = await Read<MilestoneTrainingRow>(db, MilestoneTrainingsSql, args, "the trainings");
        var lead = Ids(row.SiteAssessorId).FirstOrDefault() ?? "";
        var co = Ids(row.CoAssessorId).Where(i => !Same(i, lead)).ToList();
        var experts = Ids(row.TechExpert).Where(i => !Same(i, lead) && !co.Any(c => Same(c, i))).ToList();
        var organisation = Ids(row.CertificationBodyUserId).FirstOrDefault() ?? "";
        var ids = new[] { lead, organisation }.Concat(co).Concat(experts).Concat(trainings.SelectMany(t => Ids(t.AssessorId)))
            .Where(i => i.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var names = ids.Count == 0 ? [] : await Read<MilestoneNameRow>(db, MilestoneNamesSql, new { Ids = ids }, "the names");
        string NameOf(string? id) => names.FirstOrDefault(n => Same(n.UserId, id))?.UserName?.Trim() ?? "";
        IReadOnlyList<string> DaysOf(string id) => Days(punches.Where(p => Same(p.ConsultantId, id)).Select(p => MilestoneAttendance.When(p)!.Value));
        var team = new[] { (Role: "lead", Id: lead) }.Concat(co.Select(i => (Role: "co", Id: i))).Concat(experts.Select(i => (Role: "expert", Id: i)))
            .Where(p => p.Id.Length > 0)
            .Select(p => new ReportMilestonePerson(p.Role, NameOf(p.Id) is { Length: > 0 } n ? n : p.Role == "lead" ? data.Unit.Text("DesktopAssessorName").Trim() : "", DaysOf(p.Id)))
            .Where(p => p.Name.Length > 0).ToList();

        // ----- meetings and trainings
        var meetings = await Read<MilestoneMeetingRow>(db, MilestoneMeetingsSql, args, "the meetings");
        ReportMilestoneEvent? Meeting(string kind, string type, ReportMeeting m)
        {
            if (m.Remark.Trim().Length == 0 && m.Participants.Count == 0 && !meetings.Any(x => Same(x.MeetingType, type))) return null;
            var held = meetings.LastOrDefault(x => Same(x.MeetingType, type));
            var when = held is null ? null : MilestoneAttendance.When(new MilestoneAttendance.Punch { Stamp = held.Stamp, CreatedDate = held.CreatedDate });
            return new ReportMilestoneEvent(kind, Iso(when), when?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "", "", m.Remark.Trim(), "",
                m.Participants.Select(p => new ReportPageRow(ListNumber().Replace(p.Name.Trim(), ""), p.Designation.Trim())).Where(p => p.Label.Length > 0).ToList());
        }
        var events = new[] { Meeting("open", "Open Meeting", data.Opening) }
            .Concat(trainings.Select(t => new ReportMilestoneEvent(Same(t.TrainingType, "ZedTraining") ? "zed" : "plan", IsoOf(t.TrainingDate), t.TrainingTime?.Trim() ?? "",
                t.TrainingTopic?.Trim() ?? "", t.Remarks?.Trim() ?? "", NameOf(Ids(t.AssessorId).FirstOrDefault()), [])))
            .Append(Meeting("close", "Close Meeting", data.Closing)).OfType<ReportMilestoneEvent>().ToList();

        var days = Days(punches.Select(p => MilestoneAttendance.When(p)!.Value));
        if (days.Count == 0) days = events.Where(e => e.Kind is "open" or "close" && e.Date.Length > 0).Select(e => e.Date).Distinct().Order(StringComparer.Ordinal).ToList();
        if (days.Count == 0 && own?.BdsFromDate is { } planned) days = [Iso(planned)];

        // ----- the unit
        var unitRow = (await Read<CaseUnitRow>(db, CaseUnitSql, unitArgs, "the unit's address and NIC codes")).FirstOrDefault() ?? new CaseUnitRow();
        var products = main is null ? [] : Distinct((await Read<CaseProductRow>(main, CaseProductsSql, unitArgs, "the products")).Select(p => p.ProductName));
        var materials = main is null ? [] : Distinct((await Read<MilestoneTextRow>(main, MilestoneMaterialsSql, unitArgs, "the raw materials")).Select(p => p.Value));
        var contact = main is null ? null : await RegistrationContactPerson.ReadAsync(main, baseId, log, ct);
        var contactName = contact?.ContactPersonName?.Trim() is { Length: > 0 } cn ? cn : row.OwnerName?.Trim() ?? "";
        var photoRows = await Read<PhotoRow>(db, PhotosSql, args, "the photos");
        CaseStudyPhoto? Photo(PhotoRow p) => Located(zedId, level, p, ".jpg", roots) is not { } relative ? null
            : new CaseStudyPhoto(links.File(zedId, relative), Iso(MilestoneAttendance.When(new MilestoneAttendance.Punch { Stamp = p.TimeStamp, CreatedDate = p.CreatedDate })),
                p.Latitude?.Trim() ?? "", p.Longitude?.Trim() ?? "");
        // The milestone's own exterior photo, else the nearest earlier one.
        var exterior = photoRows.Where(p => IsExterior(p) && (p.NcCount ?? 0) <= milestone).OrderByDescending(p => p.NcCount ?? 0).ThenBy(p => p.Id)
            .Select(Photo).FirstOrDefault(p => p is not null);
        var located = data.Latitude.Trim().Length > 0 && data.Longitude.Trim().Length > 0;
        string First(string? value, string column) => value?.Trim() is { Length: > 0 } v ? v : data.Unit.Text(column).Trim();
        var plain = Zed.Core.Handholding.HandholdingRounds.LevelOf(level);
        var unit = new ReportMilestoneUnit(Address(unitRow) is { Length: > 0 } address ? address : data.Unit.Text("PlantAddress").Trim(' ', ','),
            located ? data.Latitude.Trim() : exterior?.Latitude ?? "", located ? data.Longitude.Trim() : exterior?.Longitude ?? "",
            First(unitRow.UdyogAadharNo, "UdyogAadharNo"), First(unitRow.EnterpriseTypee, "EnterpriseTypee"),
            Nic(unitRow) is { Count: > 0 } nic ? nic : Nic(new CaseUnitRow { TwoDigitActivity = data.Unit.Text("TwoDigitActivity") }),
            products, materials, exterior, contactName, contact?.ContactPersonDesignation?.Trim() ?? "",
            DocumentLevels.Level(existing) is { } was ? await BadgeAsync(db, was, ct) : null, await BadgeAsync(db, plain, ct));

        // ----- the parameters
        var bullets = await Read<MilestoneBulletRow>(db, MilestoneBulletsSql, args, "the gaps and the plan");
        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, null, HandholdingCheckpoints.Master, log, ct);
        var reviews = await HandholdingCheckpoints.LoadReviewDoneAsync(db, zedId, level, log, ct);
        checkpoints = checkpoints.Select(c => reviews.TryGetValue(c.Id, out var d) ? c with { Review1Done = d.Review1, Review2Done = d.Review2 } : c).ToList();
        IReadOnlyList<string> Bullets(ReportMilestoneRequirement r, string type)
        {
            var list = bullets.Where(b => Same(b.ReqType, type) && Same(b.RequirementId, r.Text("Id"))).Select(b => b.BulletPoints ?? "").ToList();
            return Distinct(list.Count > 0 || bullets.Count > 0 ? list : type switch { "BaselineDiagnostic" => r.Gaps, "HandholdingActionPlan" => r.Plan, _ => r.Technology });
        }
        var parameters = data.Sections.Select(s =>
        {
            var requirements = data.Requirements.Where(r => r.Requirement.SectionCode == s.Code)
                .Select(r => RequirementOf(r, milestone, checkpoints.Where(c => c.RequirementId == r.Requirement.Id && r.Requirement.Id > 0).ToList(),
                    Bullets(r, "BaselineDiagnostic"), Bullets(r, "HandholdingActionPlan"), Bullets(r, "TechnologyIntervention"))).ToList();
            var exempted = sets[3].Any(x => x.Text("SectionCode") == s.Code && Is(x.Text("IsAssessmentExcempted"), "Yes")) &&
                requirements.All(r => r.Results.All(v => v.Length == 0) && r.Checkpoints.All(c => c.Results.All(v => v.Length == 0)));
            return new ReportMilestoneParameter(s.Number, s.Name.Trim(), exempted,
                Enumerable.Range(0, milestone).Select(i => Conformance(requirements.Select(r => r.Results[i]))).ToList(), exempted ? [] : requirements);
        }).Where(p => p.Exempted || p.Requirements.Count > 0).ToList();

        // ----- the figures: milestone 1 as recorded, the last milestone before and after
        IReadOnlyList<CaseStudyGroupView> figures = [];
        CaseStudySavingsView? savings = null;
        if (milestone is 1 or DocumentLevels.Milestones)
        {
            var basic = await Read<BasicRow>(db, BasicInfoSql, new { args.ZedId, args.Certification, Last = DocumentLevels.Milestones }, "the figures");
            var before = basic.LastOrDefault(b => b.NcCount == 1);
            var after = milestone == 1 ? new BasicRow() : basic.LastOrDefault(b => b.NcCount == milestone);
            // 2026-12-23: without the sections switched off for this case, with the Admin's own fields.
            var form = await HandholdingBasicForm.ReadAsync(db, zedId, level, log, ct);
            if (before is not null && after is not null) figures = Groups(AllFigures, before, after);
            figures = WithOwnFields(figures, form, milestone, f => f.CaseStudy != Zed.Core.Forms.AppFormCaseStudy.Saving);
            if (milestone == DocumentLevels.Milestones) savings = Savings(form, CaseStudySavings.Standard, before, after);
        }

        // ----- the end of the report
        var history = await Read<MilestoneHistoryRow>(db, MilestoneHistorySql, args, "the dates");
        string On(string type) => Iso(history.FirstOrDefault(h => Same(h.StatusType, type))?.CreatedDate);
        var closing = (await Read<MilestoneTextRow>(db, MilestoneClosingSql, args, "the closing remarks")).FirstOrDefault()?.Value?.Trim() ?? "";
        var accepted = On("ApplicantAcceptedOn") is { Length: > 0 } a ? a : own?.CertificationStatus == CaseStudyAccess.Accepted ? Iso(own.CertificationStatusDate) : "";
        var owner = milestone == DocumentLevels.Milestones
            ? await OwnerAsync(db, zedId, level, photoRows, roots, sources?.PublicBaseUrl ?? "", ct) : null;
        return new ReportMilestoneDetail(unit, NameOf(organisation), days, team, events, parameters, figures, owner, closing,
            new ReportMilestoneSign(team.FirstOrDefault(t => t.Role == "lead")?.Name ?? "", On("SubmittedByConsultant")),
            new ReportMilestoneSign(NameOf(organisation), On("Completed")), new ReportMilestoneSign(contactName, accepted)) { Savings = savings };
    }

    /// <summary>Every figure of the milestone page's Basic Information (the report is not the case study: the Admin's ticks do not apply).</summary>
    private static readonly CaseStudyOptions AllFigures = CaseStudySettings.Defaults with
    {
        Groups = CaseStudySettings.Catalogue.Select(g => new CaseStudyGroup(g.Key, g.Fields.Select(f => f.Key).ToList(), g.Charts[0], null)).ToList(),
    };

    // ------------------------------------------------------------------ a requirement

    /// <summary>
    /// A requirement at each milestone up to the report's, its checkpoints with their gap, remark and plan, and what is written once for
    /// the requirement. A checkpoint keeps one note: its gap when it is Partial / No, its remark when it is Yes. A gap or plan item that
    /// belongs to no checkpoint stays with the requirement (with its only checkpoint, when it has one). The older cases, answered per
    /// requirement, show the requirement's answer; a checkpoint's own is "" (not recorded) unless the requirement's says it.
    /// </summary>
    internal static ReportMilestoneRequirementView RequirementOf(ReportMilestoneRequirement r, int milestone, IReadOnlyList<CheckpointAnswers.Checkpoint> answers,
        IReadOnlyList<string> gaps, IReadOnlyList<string> plan, IReadOnlyList<string> technology)
    {
        var options = r.Requirement.Options;
        var items = answers.Count > 0
            ? answers.Select(c => (c.Text, Points: Clean(options.FirstOrDefault(o => o.Code.Trim() == c.OptionCode)?.SubOptions ?? []), Answer: (CheckpointAnswers.Checkpoint?)c)).ToList()
            : options.Select(o => (Text: o.Name.Trim(), Points: Clean(o.SubOptions), Answer: (CheckpointAnswers.Checkpoint?)null)).ToList();
        string?[] recorded = [Yes(r.Text("SaConformance")), Yes(r.Text("IsProposedActivityCompleted")), Yes(r.Text("IsProposedActivityCompleted2"))];

        var results = items.Select(i => new List<string>()).ToList();
        var requirement = new List<string>();
        for (var m = 1; m <= milestone; m++)
        {
            var whole = recorded[m - 1];
            var own = true;
            for (var i = 0; i < items.Count; i++)
            {
                var before = m == 1 ? "" : results[i][m - 2];
                var answer = m switch { 1 => items[i].Answer?.Baseline?.Value, 2 => items[i].Answer?.Review1, _ => items[i].Answer?.Review2 }
                    // Confirmed Yes earlier: not asked again (CheckpointAnswers.Carried).
                    ?? (before == CheckpointAnswers.Yes ? before : null);
                if (answer is null)
                {
                    own = false;
                    answer = whole == CheckpointAnswers.Yes || items.Count == 1 ? whole : whole == CheckpointAnswers.No ? before : null;
                }
                results[i].Add(answer ?? "");
            }
            var together = items.Count > 0 && results.All(x => x[m - 1].Length > 0) ? Conformance(results.Select(x => x[m - 1])) : null;
            requirement.Add(own && together is not null ? together
                : whole ?? together ?? (m > 1 && requirement[m - 2] == CheckpointAnswers.Yes ? CheckpointAnswers.Yes : ""));
        }

        // A plan item is done when its checkpoint is Yes now, or was ticked at the last progress review.
        ReportMilestoneAction Action(string text, CheckpointAnswers.Checkpoint? c, string now)
        {
            if (milestone == 1) return new(text, null);
            if (now == CheckpointAnswers.Yes) return new(text, true);
            var ticked = milestone == 3 && c?.Review2 is not null ? c.Review2Done : c?.Review1 is not null ? c.Review1Done : null;
            if (ticked is { Count: > 0 } && ticked.Any(d => Same(d, text))) return new(text, true);
            return new(text, now.Length == 0 || c?.Review1 is null && c?.Review2 is null && now != CheckpointAnswers.No ? null : false);
        }

        var single = items.Count == 1;
        var views = new List<ReportMilestoneCheckpoint>();
        var noted = new List<string>();
        var planned = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            var (text, points, c) = items[i];
            var note = Points(c?.Baseline?.Remarks);
            var open = results[i][0] is CheckpointAnswers.Partial or CheckpointAnswers.No;
            var actions = Distinct(c?.Baseline?.Actions ?? []);
            planned.AddRange(actions);
            IReadOnlyList<string> gap = open ? note : [], remark = open ? [] : note;
            if (single)
            {
                // The requirement's own gaps and plan are this checkpoint's; its note is then the remark.
                if (gaps.Count > 0) (gap, remark) = (gaps, note.Where(n => !gaps.Any(g => Same(g, n))).ToList());
                var rest = plan.Where(p => !actions.Any(x => Same(x, p))).ToList();
                actions = actions.Concat(rest).ToList();
                planned.AddRange(rest);
                noted.AddRange(gaps);
            }
            noted.AddRange(note);
            views.Add(new ReportMilestoneCheckpoint($"{r.Requirement.Number}.{i + 1}", text, points, results[i], gap, remark,
                actions.Select(x => Action(x, c, results[i][^1])).ToList()));
        }

        var last = requirement[^1];
        var remarks = milestone switch
        {
            1 => new[] { r.Text("BaselineRemarks"), r.Text("HActionPlanRemarks"), r.Text("InterventionRemarks") }.SelectMany(Points),
            2 => Points(r.Text("ProgressReviewRemarks")),
            _ => Points(r.Text("ProgressReviewRemarks2")),
        };
        return new ReportMilestoneRequirementView(r.Requirement.Number, RequirementText(r.Requirement).Trim(), requirement, views,
            gaps.Where(g => !noted.Any(n => Same(n, g))).ToList(),
            plan.Where(p => !planned.Any(x => Same(x, p)))
                .Select(p => new ReportMilestoneAction(p, milestone == 1 ? null : last == CheckpointAnswers.Yes ? true : last == CheckpointAnswers.No ? false : null)).ToList(),
            r.Text("EstimatedTimeInDays").Trim(), technology, r.Text("Intervention").Trim(), Distinct(remarks));

        static string? Yes(string value) => CheckpointAnswers.Normalise(value);
        static IReadOnlyList<string> Clean(IReadOnlyList<string> list) => Distinct(list);
    }

    /// <summary>All Yes is Yes, all No is No, else Partial; "" when nothing is recorded (as the milestone page's conformance).</summary>
    internal static string Conformance(IEnumerable<string> results)
    {
        var list = results.Where(r => r.Length > 0).Distinct().ToList();
        return list.Count == 0 ? "" : list.Count == 1 ? list[0] : CheckpointAnswers.Partial;
    }

    /// <summary>A remark's points, one a line (a typed "•", "-" or "*" in front is dropped).</summary>
    private static IReadOnlyList<string> Points(string? text) =>
        (text ?? "").Split(['\n', '\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimStart('•', '*', '-', ' ').Trim()).Where(l => l.Length > 0).ToList();

    private static IReadOnlyList<string> Distinct(IEnumerable<string?> list) =>
        list.Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Ids(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string Iso(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private static IReadOnlyList<string> Days(IEnumerable<DateTime> dates) => dates.Select(d => d.Date).Distinct().Order().Select(d => Iso(d)).ToList();

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d MMM yyyy", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];

    /// <summary>A training's date as the app sent it, as ISO; as recorded when it is no date.</summary>
    internal static string IsoOf(string? value)
    {
        var v = value?.Trim() ?? "";
        return DateTime.TryParseExact(v, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? Iso(d) : v;
    }

    /// <summary>The "1. " the report procedure puts before a participant's name.</summary>
    [GeneratedRegex(@"^\d{1,3}\.\s*")]
    private static partial Regex ListNumber();
}
