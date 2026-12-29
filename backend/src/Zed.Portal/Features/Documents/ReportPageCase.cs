using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Zed.Portal.Features.CertLevels;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

// ====================================================================== page model additions (2026-12-01, report v3)

/// <summary>
/// The assessment flow the report follows (2026-12-01: the case's own flow, migration 0117; surveillance: the level's surveillance
/// mode). <c>Steps</c> are the assessments the case had, in order: "Desktop", "Remote", "Onsite".
/// </summary>
public sealed record ReportPageFlow(string Code, string Label, IReadOnlyList<string> Steps);

/// <summary>One level of the unit's NIC code (2-digit division, 4-digit class, 5-digit sub-class), with its description when saved.</summary>
public sealed record ReportPageNic(string Digits, string Name, string Code, string Description);

/// <summary>The unit profile page: Manufacturing / Service and the NIC chain the unit chose from its Udyam registration.</summary>
public sealed record ReportPageProfile(string Activity, string EnterpriseType, IReadOnlyList<ReportPageNic> Nic);

/// <summary>A Basic Information answer: the unit's (ZED MSME app) and, when the case had a remote or onsite step, the assessor's.</summary>
public sealed record ReportPageBasic(string Label, string Unit, string? Assessor);

/// <summary>
/// 2026-12-29 (migration 0303): a product with all its details, the unit's beside the assessor's. <paramref name="InUnit"/> /
/// <paramref name="InVisit"/> false: that side has no such product.
/// </summary>
public sealed record ReportPageProductDetails(int No, string Name, IReadOnlyList<ReportPageBasic> Rows, bool InUnit, bool InVisit);

/// <summary>
/// A step of the assessment journey. <c>Kind</c>: submitted, Desktop, Remote, Onsite, nc (with its <c>Round</c>), certified, rejected,
/// surveillance (completed) or draft; the page words it (Admin → Texts).
/// </summary>
public sealed record ReportPageJourneyStep(string Kind, string Date, string Who, int Round = 0, string Tone = "");

/// <summary>An assessor's final-submit remarks of one step ("Desktop", "Remote", "Onsite").</summary>
public sealed record ReportPageRemark(string Step, string Text);

/// <summary>The certificate on the cover and the summary.</summary>
public sealed record ReportPageCertificate(string Number, string Date, string ValidTill, string SurveillanceDue);

/// <summary>The rows the report reads besides SP_REPORT_GET_DETAILS: the case row, the unit row and every requirement row.</summary>
internal sealed record ReportCase(
    IDictionary<string, object?>? Certification, IDictionary<string, object?>? Unit, IReadOnlyList<IDictionary<string, object?>> Requirements)
{
    public static readonly ReportCase Empty = new(null, null, []);

    public string Text(string column) => Certification?.Text(column).Trim() ?? "";

    /// <summary>
    /// 2026-12-17 (e2e, rejected Bronze): the assessors' final-submit remarks as dbo.AssessorComments keeps them (NcCount 0: DA the
    /// desktop's AssessorRemarks, SA the lead's SaAssessorRemarks), for a case row without them (a rejected copy has none).
    /// </summary>
    public (string Desktop, string Visit) Comments { get; init; } = ("", "");

    /// <summary>The requirement row of the first assessment (NcCount 0) with this MsmeRequirements.Id.</summary>
    public IDictionary<string, object?>? Requirement(long id) =>
        id <= 0 ? null : Requirements.FirstOrDefault(r => r.Text("Id") == id.ToString(CultureInfo.InvariantCulture));

    /// <summary>The row of a requirement in NC round <paramref name="round"/>.</summary>
    public IDictionary<string, object?>? Requirement(string section, string requirement, int round) =>
        Requirements.FirstOrDefault(r => r.Text("SectionCode").Trim() == section.Trim() && r.Text("RequirementCode").Trim() == requirement.Trim()
            && r.Text("NcCount").Trim() == round.ToString(CultureInfo.InvariantCulture));
}

public sealed partial class ReportPages
{
    internal const string StepDesktop = "Desktop", StepRemote = "Remote", StepOnsite = "Onsite";

    /// <summary>
    /// The case row with its assessors' names (c.*: the two databases differ in a few columns). CoAssessorId may name several
    /// co-assessors, comma separated (handholding, 2026-12-17): their names, comma separated.
    /// </summary>
    internal const string CaseSql =
        "SELECT TOP 1 C.*, DU.UserName AS V4DesktopName, SU.UserName AS V4SiteName, " +
        "(SELECT STRING_AGG(CU.UserName, ', ') FROM dbo.Users CU WHERE CHARINDEX(',' + LTRIM(RTRIM(CU.UserId)) + ',', ',' + REPLACE(C.CoAssessorId, ' ', '') + ',') > 0) AS V4CoName " +
        "FROM dbo.MsmeCertifications C " +
        "LEFT JOIN dbo.Users DU ON DU.UserId = C.DesktopAssessorId LEFT JOIN dbo.Users SU ON SU.UserId = C.SiteAssessorId " +
        "WHERE C.ZedId = @ZedId AND C.Certification = @Certification ORDER BY C.Id DESC;";

    /// <summary>The unit's activity and NIC codes (Msme) and its major activity (MsmeBasicInformation), with the 2-digit sector's name.</summary>
    internal const string UnitSql =
        "SELECT TOP 1 M.Activity, M.TwoDigitActivity, M.FourDigitActivity, M.FiveDigitActivity, M.EnterpriseTypee, B.MajorActivityName, " +
        "(SELECT TOP 1 S.SectorName FROM dbo.Sectors S WHERE S.SectorCode = LEFT(LTRIM(M.TwoDigitActivity), 2)) AS V4SectorName " +
        "FROM dbo.Msme M LEFT JOIN dbo.MsmeBasicInformation B ON B.ZedId = M.ZedId WHERE M.ZedId = @ZedId;";

    /// <summary>Every requirement row of the case: the desktop and site answers and remarks, and the unit's NC responses.</summary>
    internal const string RequirementsSql =
        "SELECT Id, SectionCode, RequirementCode, NcCount, Conformance, AssessorRemarks, SaConformance, SaAssessorRemarks, MsmeRemarks " +
        "FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @Certification;";

    /// <summary>The final-submit remarks of the first assessment (NcCount 0), newest first (<see cref="ReportCase.Comments"/>).</summary>
    internal const string CommentsSql =
        "SELECT AssessmentType, AssessorRemarks, SaAssessorRemarks FROM dbo.AssessorComments " +
        "WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = 0 AND AssessmentType IN ('DA', 'SA') ORDER BY Id DESC;";

    private async Task<ReportCase> CaseAsync(ISqlExecutor db, string recordId, string level, CancellationToken ct)
    {
        var args = new { ZedId = AssessmentInput.Ansi(recordId, 100), Certification = AssessmentInput.Ansi(level) };
        var unitArgs = new { ZedId = AssessmentInput.Ansi(AssessmentInput.BaseZedId(recordId), 100) };
        async Task<IReadOnlyList<IDictionary<string, object?>>> Rows(string sql, object a)
        {
            try
            {
                return (await db.QuerySqlAsync<object>(sql, a, ct)).Select(ToRow).OfType<IDictionary<string, object?>>().ToList();
            }
            catch (DbException ex)
            {
                _log.LogWarning(ex, "Report page of {ZedId} {Level}: case details not read", recordId, level);
                return [];
            }
        }
        var comments = await Rows(CommentsSql, args);
        string Comment(string type, string column) =>
            comments.Where(r => r.Text("AssessmentType").Trim() == type).Select(r => r.Text(column).Trim()).FirstOrDefault(t => t.Length > 0) ?? "";
        return new ReportCase((await Rows(CaseSql, args)).FirstOrDefault(), (await Rows(UnitSql, unitArgs)).FirstOrDefault(), await Rows(RequirementsSql, args))
            { Comments = (Comment("DA", "AssessorRemarks"), Comment("SA", "SaAssessorRemarks")) };
    }

    /// <summary>A Dapper row (or a test double's JSON object) as a dictionary.</summary>
    internal static IDictionary<string, object?>? ToRow(object? row) => row switch
    {
        IDictionary<string, object?> d => new Dictionary<string, object?>(d, StringComparer.OrdinalIgnoreCase),
        JsonElement { ValueKind: JsonValueKind.Object } e =>
            e.EnumerateObject().ToDictionary(p => p.Name, p => (object?)(p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.ToString()), StringComparer.OrdinalIgnoreCase),
        _ => null,
    };

    /// <summary>
    /// The flow the report follows. Main: the case's own flow (else its level's, <see cref="CaseFlows"/>). Surveillance: a desktop
    /// level (Bronze) is a desktop verification; another level's surveillance is its surveillance mode (remote / onsite), after a
    /// desktop verification when one was allotted.
    /// </summary>
    private async Task<ReportPageFlow> FlowAsync(ISqlExecutor db, string recordId, string level, bool surveillance, ReportCase c, CancellationToken ct)
    {
        string code;
        try
        {
            if (!surveillance) code = await CaseFlows.FlowAsync(db, recordId, level, log, ct);
            // 2026-12-18 (Admin review): the round's own steps (ZED_SURVEILLANCE 0215: the Admin's surveillance mode when it was
            // paid; 'Desktop' for a round begun on the old Bronze desktop steps), not the level's name.
            else if (await CaseFlows.StoredAsync(db, recordId, level, log, ct) is var own && SurveillanceRounds.IsDesktop(own)) code = LevelFlows.Desktop;
            else
            {
                var mode = SurveillanceRounds.VisitOf(own, (await LevelFlows.StoredAsync(db, log, ct)).GetValueOrDefault(LevelRegistry.Find(level)?.Code ?? level)?.SurveillanceMode);
                var desktop = c.Text("DesktopAssessorId").Length > 0;
                code = desktop ? (mode == LevelFlows.Onsite ? LevelFlows.DesktopOnsite : LevelFlows.DesktopRemote) : mode;
            }
        }
        catch (DbException ex)
        {
            _log.LogWarning(ex, "Report page of {ZedId} {Level}: flow not read", recordId, level);
            code = DocumentLevels.IsDesktop(level) ? LevelFlows.Desktop : LevelFlows.DesktopOnsite;
        }
        var steps = LevelFlows.ModesOf(code).Select(m => m switch { 'D' => StepDesktop, 'R' => StepRemote, _ => StepOnsite }).ToList();
        var noun = surveillance ? "surveillance" : "assessment";
        var label = steps.Count == 1 ? $"{steps[0]} {noun} only" : $"{string.Join(" + ", steps)} {noun}";
        return new ReportPageFlow(code, label, steps);
    }

    private static string? VisitOf(ReportPageFlow flow) => flow.Steps.FirstOrDefault(s => s != StepDesktop);

    // ------------------------------------------------------------------ unit profile

    private static readonly Regex CodeAndText = new(@"^\s*(\d{2,5})\s*(?:[-–:.]\s*(.*))?$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>The unit's NIC chain as saved from its Udyam registration (only the activity the unit chose is saved), and its activity.</summary>
    internal static ReportPageProfile? Profile(ReportCase c, string enterpriseType)
    {
        if (c.Unit is not { } u) return null;
        static (string Code, string Text) Split(string value)
        {
            var v = value.Trim();
            var m = CodeAndText.Match(v);
            return m.Success ? (m.Groups[1].Value, m.Groups[2].Value.Trim()) : ("", v);
        }
        var nic = new List<ReportPageNic>();
        void Add(string digits, string name, string value, string fallback = "")
        {
            if (value.Trim().Length == 0) return;
            var (code, text) = Split(value);
            nic.Add(new ReportPageNic(digits, name, code, text.Length > 0 ? text : fallback));
        }
        Add("2-digit", "Division", u.Text("TwoDigitActivity"), u.Text("V4SectorName").Trim());
        Add("4-digit", "Class", u.Text("FourDigitActivity"));
        Add("5-digit", "Sub-class", u.Text("FiveDigitActivity"));
        var activity = u.Text("MajorActivityName").Trim() is { Length: > 0 } major ? major : u.Text("Activity").Trim();
        var shown = activity.StartsWith("Serv", StringComparison.OrdinalIgnoreCase) ? "Service"
            : activity.StartsWith("Manuf", StringComparison.OrdinalIgnoreCase) ? "Manufacturing" : activity;
        return new ReportPageProfile(shown, u.Text("EnterpriseTypee").Trim() is { Length: > 0 } t ? t : enterpriseType, nic);
    }

    // ------------------------------------------------------------------ basic information

    private static readonly (string Key, string Label)[] DefaultBasicFields =
    [
        ("auditsConducted", "Whether 3rd Party Financial Audits are conducted?"),
        ("domesticCustomers", "Key Domestic Customers"),
        ("internationalCustomers", "Key International Customers"),
        ("rawMaterialImported", "Whether Raw Material is imported?"),
        ("monthlyManufacturingCapacityUnits", "Monthly manufacturing capacity (unit)"),
        ("monthlyManufacturingCapacityValue", "Monthly manufacturing capacity (value)"),
        ("monthlyUtilizationUnits", "Monthly utilization of the capacity (unit)"),
        ("monthlyUtilizationValue", "Monthly utilization of the capacity (value)"),
        ("outsourcedProcesses", "Processes Outsourced, if any?"),
        ("energySources", "Energy Source(s) Used"),
    ];

    /// <summary>
    /// The Basic Information answers, worded as Admin → App Forms words the unit's form: the unit's answer and, when the case had a
    /// remote or onsite step, the assessor's (the Sa columns). A question neither side answered is left out.
    /// </summary>
    private async Task<(IReadOnlyList<ReportPageBasic> Basic, IReadOnlyList<ReportPageProductDetails>? Products)> BasicInfoAsync(ISqlExecutor db, string recordId,
        string level, bool surveillance, ReportCase c, bool visit, CancellationToken ct)
    {
        if (c.Certification is null) return ([], null);
        var fields = DefaultBasicFields.ToList();
        IReadOnlyList<ReportPageProductDetails>? products = null;
        if (_forms is not null)
        {
            try
            {
                var unit = await AppFormUnit.ForAsync(db, recordId, level, ct);
                if (await _forms.GetAsync(surveillance ? PortalSystem.Surveillance : PortalSystem.Main, AppFormCatalogue.MsmeBasicInfo, ct, unit) is { } form)
                {
                    var own = form.Fields.Where(f => !f.Custom && AppFormStandardAnswers.Columns.ContainsKey(f.Key)).Select(f => (f.Key, f.Label)).ToList();
                    if (own.Count > 0) fields = own;
                    // 2026-12-29: a case whose form asks the details of each product; one paid before keeps the rows above.
                    if (form.ProductWise) products = await ProductDetailsAsync(db, _forms, recordId, level, surveillance, visit, ct);
                }
            }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
                _log.LogInformation("Report page of {ZedId}: App Forms wording not read ({Reason})", recordId, ex.GetType().Name);
            }
        }
        var rows = new List<ReportPageBasic>();
        foreach (var (key, label) in fields)
        {
            var column = AppFormStandardAnswers.Columns[key];
            var unitAnswer = Shown(c.Text(column));
            var assessor = visit ? Shown(c.Text("Sa" + column)) : null;
            if (unitAnswer.Length == 0 && string.IsNullOrEmpty(assessor)) continue;
            rows.Add(new ReportPageBasic(label, unitAnswer, assessor));
        }
        return (rows, products);
    }

    /// <summary>The products of a case whose form asks the details of each; null on one paid before migration 0303.</summary>
    internal static async Task<IReadOnlyList<ReportPageProductDetails>?> ProductDetailsAsync(ISqlExecutor db, AppForms forms, string recordId, string level,
        bool surveillance, bool visit, CancellationToken ct)
    {
        var system = surveillance ? PortalSystem.Surveillance : PortalSystem.Main;
        var unit = await AppFormUnit.ForAsync(db, recordId, level, ct);
        if (await forms.GetAsync(system, AppFormCatalogue.MsmeBasicInfo, ct, unit) is not { ProductWise: true } form) return null;
        var rows = await ProductBlocks.RowsAsync(db, recordId, level, ct);
        // The ZED SA app's own form at an onsite visit; a remote assessor answers the unit's questions.
        var assessor = rows.Any(r => r.Source == "sa") ? await forms.GetAsync(system, AppFormCatalogue.AssessorBasicInfo, ct, unit) : null;
        return ProductDetails(ProductBlocks.Build(rows, form, assessor ?? form), visit);
    }

    /// <summary>The products of the report: those of the desktop answers, and at a visit those of the assessor too.</summary>
    internal static List<ReportPageProductDetails> ProductDetails(IReadOnlyList<ProductBlock> blocks, bool visit) =>
        blocks.Where(b => visit || b.Da is not null).Select((b, i) => new ReportPageProductDetails(i + 1, b.Name,
            b.Lines.Where(l => (b.Da is not null && l.DaAsked) || (visit && b.Sa is not null && l.SaAsked))
                .Select(l => new ReportPageBasic(l.Label, l.Da ?? "", visit ? l.Sa : null)).ToList(),
            b.Da is not null, visit && b.Sa is not null)).ToList();

    /// <summary>"Electricity,Diesel" → "Electricity, Diesel".</summary>
    private static string Shown(string value) =>
        string.Join(", ", value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // ------------------------------------------------------------------ requirement answers per step

    /// <summary>A requirement's answer and remarks of the desktop and of the remote / onsite step, from its own row.</summary>
    internal static (string Desktop, string DesktopRemarks, string Visit, string VisitRemarks)? StepAnswers(ReportCase c, ReportRequirement r) =>
        c.Requirement(r.Id) is { } row
            ? (row.Text("Conformance").Trim(), row.Text("AssessorRemarks").Trim(), row.Text("SaConformance").Trim(), row.Text("SaAssessorRemarks").Trim())
            : null;

    /// <summary>The result of a requirement: the last step the case had (the procedure's value when the row is not read).</summary>
    internal static string FinalConformance(ReportCase c, ReportRequirement r, ReportPageFlow flow) =>
        StepAnswers(c, r) is { } a && (VisitOf(flow) is null ? a.Desktop : a.Visit) is { Length: > 0 } v ? v : r.Conformance;

    // ------------------------------------------------------------------ journey, team, remarks

    /// <summary>A date column as "November 26, 2026" (a DateTime as read; text in the ISO / invariant form; else as stored).</summary>
    internal static string Date(ReportCase c, string column)
    {
        var raw = c.Certification?.TryGetValue(column, out var value) == true ? value : null;
        if (raw is DateTime dt) return dt.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        if (raw is DateTimeOffset dto) return dto.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        var v = c.Text(column);
        if (v.Length == 0) return "";
        return DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture) : v;
    }

    internal static IReadOnlyList<ReportPageJourneyStep> Journey(ReportCase c, ReportPageFlow flow, int ncRounds, bool ncClosed, string resultKind,
        string resultDate, string resultWho, string resultTone, string desktopName, ReportPageRejection? rejection = null)
    {
        var steps = new List<ReportPageJourneyStep>();
        if (Date(c, "EvidenceSubmissionDate") is { Length: > 0 } submitted) steps.Add(new("submitted", submitted, ""));
        foreach (var s in flow.Steps)
        {
            steps.Add(s == StepDesktop
                ? new(s, Date(c, "DesktopVerificationDate") is { Length: > 0 } dd ? dd : Date(c, "DesktopAcceptOrRejectDate"),
                    c.Text("V4DesktopName") is { Length: > 0 } n ? n : desktopName)
                : new(s, Date(c, "AssessmentDate"), c.Text("V4SiteName")));
        }
        // 2026-12-17 (e2e): a rejected case's rounds with their raise dates (its history), the last one not closed, then the
        // partial rejection with its date before the rejection.
        for (var n = 1; n <= ncRounds; n++)
            steps.Add(new("nc", rejection?.RaisedOn.GetValueOrDefault(n) ?? "", "", n,
                n < ncRounds || ncClosed ? "y" : rejection is not null ? "n" : "p"));
        if (rejection is { PartialOn.Length: > 0 }) steps.Add(new("partial", rejection.PartialOn, "", 0, "n"));
        steps.Add(new(resultKind, resultDate, resultWho, 0, resultTone));
        return steps;
    }

    /// <summary>The assessment team; <c>Label</c> is the role (agency, Desktop, Remote, Onsite, co, surveillanceDue), worded by the page.</summary>
    internal static IReadOnlyList<ReportPageRow> Team(ReportCase c, ReportPageFlow flow, string agency, string desktopName, string surveillanceDue)
    {
        var rows = new List<ReportPageRow>();
        Add(rows, "agency", agency);
        if (flow.Steps.Contains(StepDesktop)) Add(rows, StepDesktop, c.Text("V4DesktopName") is { Length: > 0 } n ? n : desktopName);
        if (VisitOf(flow) is { } visit)
        {
            Add(rows, visit, c.Text("V4SiteName"));
            Add(rows, "co", c.Text("V4CoName"));
        }
        Add(rows, "surveillanceDue", surveillanceDue);
        return rows;
    }

    internal static IReadOnlyList<ReportPageRemark> FinalRemarks(ReportCase c, ReportPageFlow flow, string bronzeRemarks)
    {
        if (c.Certification is null && bronzeRemarks.Length == 0) return [];
        // The case row first, then the final submit's own comment (a rejected copy's row has no SaAssessorRemarks, 2026-12-17).
        static string First(params string[] texts) => texts.FirstOrDefault(t => t.Length > 0) ?? "";
        return flow.Steps.Select(s => new ReportPageRemark(s, s == StepDesktop
            ? First(c.Text("AssessorRemarks"), bronzeRemarks, c.Comments.Desktop)
            : First(c.Text("SaAssessorRemarks"), c.Comments.Visit))).ToList();
    }

    /// <summary>The checkpoint's note: the assessor's remark on it, else the actions they chose (the last step that answered it).</summary>
    internal static string? Note(CheckpointAnswers.Answer? visit, CheckpointAnswers.Answer? desktop)
    {
        foreach (var a in new[] { visit, desktop })
        {
            if (a is null) continue;
            if (!string.IsNullOrWhiteSpace(a.Remarks)) return a.Remarks.Trim();
            if (a.Actions.Count > 0) return string.Join("; ", a.Actions);
        }
        return null;
    }
}
