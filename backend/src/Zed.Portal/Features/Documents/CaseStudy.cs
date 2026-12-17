using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Portal.Features.Consultancy.Milestones;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Documents;

// ====================================================================== page model (JSON)

/// <summary>
/// The handholding case study of a unit (2026-12-17, approved design docs/designs/case-study.html): what improved through its
/// handholding, from Milestone 1 (baseline) to Milestone 3, built from the live data each time it is opened (as the reports; nothing
/// is stored) and drawn by the portal as A4 sheets with Print and Download PDF. What it shows follows Admin → Case Study Settings
/// (<see cref="CaseStudyOptions"/>); a section without data is left out. Every wording is the page's (Admin → Texts); figures are
/// named by their Basic Information column.
/// </summary>
public sealed record CaseStudyView(
    string ZedId, string Level, string LevelName, string FileName, bool Preview,
    CaseStudyUnit Unit, CaseStudyShow Show,
    IReadOnlyList<CaseStudyFigure> Headlines, IReadOnlyList<CaseStudyGroupView> Groups,
    IReadOnlyList<CaseStudyRequirement> Journey, IReadOnlyList<string> AlreadyInPlace,
    IReadOnlyList<CaseStudyPhotoRow> Photos, CaseStudyOwner? Owner,
    IReadOnlyList<ReportPageRow> Team, IReadOnlyList<CaseStudyMilestone> Milestones);

/// <param name="From">The handholding's first day (Milestone 1's baseline study), <paramref name="To"/> the day Milestone 3 was completed.</param>
public sealed record CaseStudyUnit(string Name, string Place, string Udyam, string EnterpriseType, string Sector, string Organisation,
    string From, string To);

/// <summary>The sections the page draws (Admin's switches; the page also leaves out a section without data).</summary>
public sealed record CaseStudyShow(bool Results, bool Journey, bool Photos, bool Technology, bool Owner, bool Team);

/// <summary>
/// A figure at Milestone 1 and Milestone 3: as entered (<c>Before</c>, <c>After</c>), as numbers where they read as one, and the change
/// (<c>ChangeKind</c> pct: per cent of the baseline; pts: percentage points), <c>Tone</c> good / bad / flat or "" (no better way).
/// <c>BeforeOf</c> / <c>AfterOf</c>: the whole the figure is part of (OTIF deliveries of all deliveries).
/// </summary>
public sealed record CaseStudyFigure(string Key, string Kind, string? Better, string Before, string After, decimal? BeforeValue, decimal? AfterValue,
    decimal? Change, string? ChangeKind, string Tone, decimal? BeforeOf = null, decimal? AfterOf = null);

/// <summary>An energy source's share of the total consumption (per cent).</summary>
public sealed record CaseStudyShare(string Source, decimal Share);

public sealed record CaseStudyMix(IReadOnlyList<CaseStudyShare> Before, IReadOnlyList<CaseStudyShare> After);

/// <summary>A group of figures: its chart (bars, gauge, share, table), its figures, the energy mix, the "measures taken" answers.</summary>
public sealed record CaseStudyGroupView(string Key, string Chart, IReadOnlyList<CaseStudyFigure> Figures, CaseStudyMix? Mix,
    string? MeasuresBefore, string? MeasuresAfter);

/// <summary>A progress review of a requirement: the consultant's completed (Yes / Partial / No), remark and date.</summary>
public sealed record CaseStudyReview(string Result, string Tone, string Remarks, string Date);

/// <summary>A requirement's journey: the baseline answer and gaps, the action plan, technology, and the two progress reviews.</summary>
public sealed record CaseStudyRequirement(string Code, string Name, string Section, string Baseline, string BaselineTone, string BaselineDate,
    IReadOnlyList<string> Gaps, IReadOnlyList<string> Plan, string Days, IReadOnlyList<string> Technology, string Rationale,
    CaseStudyReview? Review1, CaseStudyReview? Review2);

public sealed record CaseStudyPhoto(string Url, string Taken, string Latitude, string Longitude);

/// <summary>A column of a photo row: the milestone (1-3) and its photos (none: "no photo at this milestone").</summary>
public sealed record CaseStudyPhotoColumn(int Milestone, IReadOnlyList<CaseStudyPhoto> Photos);

/// <summary>
/// A row of the before-and-after section: <c>Kind</c> tour (a site tour section, <c>Title</c> its number and name) or evidence (the
/// baseline study's photos against the progress reviews').
/// </summary>
public sealed record CaseStudyPhotoRow(string Kind, string Title, IReadOnlyList<CaseStudyPhotoColumn> Columns);

/// <param name="Video">The video's address for the page (2 hours); <paramref name="VideoQr"/> a QR code of a longer-lived address for print.</param>
public sealed record CaseStudyOwner(string Name, string Designation, string? Photo, string? Video, string? VideoQr, string RecordedAt);

/// <summary>A milestone and where it stands: accepted (by the unit), completed (waiting for the unit), open.</summary>
public sealed record CaseStudyMilestone(int Number, string Status, string Date);

// ====================================================================== builder

public sealed partial class ReportPages
{
    /// <summary>The address in the QR code of the owner's video lasts this long (a printed case study is kept and shown).</summary>
    public static readonly TimeSpan VideoQrLifetime = TimeSpan.FromDays(180);

    /// <summary>ConsultancyBasicInformation: one row per milestone (NcCount), the figures as entered (varchar).</summary>
    internal const string BasicInfoSql =
        "SELECT * FROM dbo.ConsultancyBasicInformation WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount IN (1, 3) ORDER BY Id;";

    /// <summary>The case's milestone rows (MsmeCertifications: one per milestone, or one whose NcCount is the current milestone).</summary>
    internal const string MilestonesSql =
        "SELECT CAST(Id AS bigint) AS Id, NcCount, CertificationStatus, CertificationStatusDate, BdsFromDate, CertificationBodyUserId, SiteAssessorId, " +
        "CoAssessorId, TechExpert FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id;";

    /// <summary>The case's site tour, baseline study, progress review and owner photos and video (dbo.SaPhotos).</summary>
    internal const string PhotosSql =
        "SELECT CAST(Id AS bigint) AS Id, PhotoId, Name, NcCount, PhotoType, PhotoExtension, [TimeStamp], Latitude, Longitude, CreatedDate FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND PhotoType IN ('SiteTour', 'BaselineDiagnosticStudy', 'ProgressReview', 'OwnerPhoto', 'OwnerVideo') ORDER BY Id;";

    internal const string NamesSql = "SELECT UserId, UserName FROM dbo.Users WHERE UserId IN @Ids;";

    /// <summary>The columns of <see cref="BasicInfoSql"/> read (ZED_CONSULTANT: Id int, NcCount int, the figures varchar(50)).</summary>
    public sealed class BasicRow
    {
        public int Id { get; init; }
        public int? NcCount { get; init; }
        public string? NumOfAccedents { get; init; }
        public string? NumOfNearMisses { get; init; }
        public string? ManHoursLast { get; init; }
        public string? LosttimeInjuryfreqRate { get; init; }
        public string? NumOfDeliveries { get; init; }
        public string? NumOfDeliveriesOntimeFull { get; init; }
        public string? MeanTimeToRepair { get; init; }
        public string? MeanTimeBetweenFailure { get; init; }
        public string? ElectriTotConsumpPer { get; init; }
        public string? SolarTotConsumpPer { get; init; }
        public string? WindTotConsumpPer { get; init; }
        public string? FossilTotConsumpPer { get; init; }
        public string? GasTotConsumpPer { get; init; }
        public string? OthersTotConsumpPer { get; init; }
        public string? TotalCost { get; init; }
        public string? EnergyMgmtMeasuresTaken { get; init; }
        public string? Cox { get; init; }
        public string? Nox { get; init; }
        public string? Sox { get; init; }
        public string? SuspPertiMaterial { get; init; }
        public string? TotSuspenSolid { get; init; }
        public string? BioChemOxyDemand { get; init; }
        public string? SolidWaste { get; init; }
        public string? PlasticWaste { get; init; }
        public string? Ewaste { get; init; }
        public string? hazardWaste { get; init; }
        public string? NoiseLevel { get; init; }
        public string? EnviMgmtMeasuresTaken { get; init; }
        public string? EmpEngagedInActivities { get; init; }
        public string? NumOfSuggestions { get; init; }
        public string? HrmMeasuresTaken { get; init; }
        public string? Defects { get; init; }
        public string? ReWork { get; init; }
        public string? CustRejections { get; init; }
        public string? NumOfCustComplaints { get; init; }
        public string? NumOfComplaintsResolved { get; init; }
        public string? CustSatisLevel { get; init; }
        public string? CostOfPoorQuality { get; init; }
        public string? Water { get; init; }
        public string? Minarals { get; init; }
        public string? Wood { get; init; }
        public string? NrmOthers { get; init; }
        public string? WaterRecycling { get; init; }
        public string? Waterreuse { get; init; }
        public string? RainWaterHarvest { get; init; }
        public string? NumofTreesPlanted { get; init; }
        public string? NrmMeasuresTaken { get; init; }
        public string? TurnOver { get; init; }
        public string? GrossProfit { get; init; }

        private static readonly Dictionary<string, System.Reflection.PropertyInfo> Props =
            typeof(BasicRow).GetProperties().Where(p => p.PropertyType == typeof(string)).ToDictionary(p => p.Name, StringComparer.Ordinal);

        /// <summary>A figure's value as entered, trimmed ("" when absent).</summary>
        public string Get(string column) => Props.TryGetValue(column, out var p) ? (p.GetValue(this) as string)?.Trim() ?? "" : "";
    }

    /// <summary>The columns of <see cref="MilestonesSql"/> (ZED_CONSULTANT types).</summary>
    public sealed class MilestoneRow
    {
        public long Id { get; init; }
        public int? NcCount { get; init; }
        public int? CertificationStatus { get; init; }
        public DateTime? CertificationStatusDate { get; init; }
        public DateTime? BdsFromDate { get; init; }
        public string? CertificationBodyUserId { get; init; }
        public string? SiteAssessorId { get; init; }
        public string? CoAssessorId { get; init; }
        public string? TechExpert { get; init; }
    }

    /// <summary>The columns of <see cref="PhotosSql"/> (ZED_CONSULTANT types).</summary>
    public sealed class PhotoRow
    {
        public long Id { get; init; }
        public string? PhotoId { get; init; }
        public string? Name { get; init; }
        public int? NcCount { get; init; }
        public string? PhotoType { get; init; }
        public string? PhotoExtension { get; init; }
        public string? TimeStamp { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        public DateTime? CreatedDate { get; init; }
    }

    public sealed class NameRow
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
    }

    /// <summary>
    /// The case study of a handholding case (ZED_CONSULTANT <paramref name="db"/>; the level as the case record names it: the live
    /// round's level, or an earlier round's label such as GoldR1, <see cref="Zed.Core.Handholding.HandholdingRounds"/>).
    /// </summary>
    /// <param name="tourSettings">The Consultancy portal's settings (its Admin → Site Tour Sections).</param>
    /// <param name="fileRoots">Where the consultant app's files are (<see cref="MilestoneFiles.Roots"/>).</param>
    /// <param name="publicBaseUrl">This portal's address, for the QR code of the owner's video.</param>
    public async Task<CaseStudyView> CaseStudyAsync(ISqlExecutor db, string zedId, string level, CaseStudyOptions options, IPortalSettings tourSettings,
        IReadOnlyList<(string Root, bool AppLayout)> fileRoots, string publicBaseUrl, bool preview, CancellationToken ct)
    {
        var args = new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) };
        // The records are read under the stored value; the level's name, numbers and medal are the plain level's.
        var plain = Zed.Core.Handholding.HandholdingRounds.LevelOf(level);

        // ----- the unit and the requirements (milestone 1's report sets: the baseline, the plan and both progress reviews)
        var sets = await DocumentRenderer.MilestoneSetsAsync(db, zedId, level, 1, ct);
        var unitRow = sets[0].FirstOrDefault() ?? (await DocumentRenderer.MilestoneSetsAsync(db, zedId, level, null, ct))[0].FirstOrDefault()
            ?? throw new DocumentNotAvailableException("No case data.");
        var data = MilestoneReportData.Parse(sets, unitRow, "1", await ParameterNumbers.LoadAsync(db, "dbo", plain, log, ct));
        var unit = data.Unit;

        var milestones = (await db.QuerySqlAsync<MilestoneRow>(MilestonesSql, args, ct)).ToList();
        MilestoneRow? Row(int n) => milestones.LastOrDefault(m => m.NcCount == n);
        var last = milestones.LastOrDefault();

        // ----- figures
        var basic = options.Results ? (await db.QuerySqlAsync<BasicRow>(BasicInfoSql, args, ct)).ToList() : [];
        var before = basic.LastOrDefault(b => b.NcCount == 1);
        var after = basic.LastOrDefault(b => b.NcCount == 3);
        var groups = before is null || after is null ? [] : Groups(options, before, after);
        var headlines = options.Groups.Where(g => g.Headline is not null)
            .Select(g => groups.FirstOrDefault(v => v.Key == g.Key)?.Figures.FirstOrDefault(f => f.Key == g.Headline))
            .OfType<CaseStudyFigure>().Take(CaseStudySettings.MaxHeadlines).ToList();

        // ----- journey
        var journey = new List<CaseStudyRequirement>();
        var inPlace = new List<string>();
        if (options.Journey)
        {
            foreach (var m in data.Requirements)
            {
                var baseline = m.Text("SaConformance").Trim() is { Length: > 0 } sa ? sa : m.Text("Conformance").Trim();
                var gap = m.Gaps.Count > 0 || m.Plan.Count > 0 || !Is(baseline, "Yes");
                if (!gap && options.JourneyShows == CaseStudySettings.JourneyGaps)
                {
                    inPlace.Add($"{m.Requirement.Number} {RequirementText(m.Requirement)}");
                    continue;
                }
                journey.Add(new CaseStudyRequirement(m.Requirement.Number, RequirementText(m.Requirement), m.SectionName, baseline, ToneOf(baseline),
                    DateText(m.Requirement.Row, "BaselineDate"), m.Gaps, m.Plan, m.Text("EstimatedTimeInDays").Trim(),
                    options.Technology ? m.Technology : [], options.Technology ? m.Text("Intervention").Trim() : "",
                    Review(m.Requirement.Row, ""), Review(m.Requirement.Row, "2")));
            }
        }

        // ----- photos, owner
        var needPhotos = options.Photos || options.Owner;
        var photoRows = needPhotos ? (await db.QuerySqlAsync<PhotoRow>(PhotosSql, args, ct)).ToList() : [];
        CaseStudyPhoto? Photo(PhotoRow p)
        {
            if (Located(zedId, level, p, ".jpg", fileRoots) is not { } relative) return null;
            var taken = p.TimeStamp?.Trim() is { Length: > 0 } ts ? ts : p.CreatedDate?.ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture) ?? "";
            return new CaseStudyPhoto(links.File(zedId, relative), taken, p.Latitude?.Trim() ?? "", p.Longitude?.Trim() ?? "");
        }
        var photos = options.Photos ? await PhotoRowsAsync(db, zedId, level, options, tourSettings, photoRows, Photo, ct) : [];
        var owner = options.Owner ? await OwnerAsync(db, zedId, level, photoRows, fileRoots, publicBaseUrl, ct) : null;

        // ----- team and milestones
        var team = new List<ReportPageRow>();
        if (options.Team && (Row(3) ?? last) is { } r3)
        {
            var ids = new[] { r3.CertificationBodyUserId, r3.SiteAssessorId, r3.CoAssessorId, r3.TechExpert }
                .Select(i => i?.Trim()).Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var names = ids.Length == 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : (await db.QuerySqlAsync<NameRow>(NamesSql, new { Ids = ids }, ct))
                    .Where(n => !string.IsNullOrWhiteSpace(n.UserId))
                    .GroupBy(n => n.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().UserName?.Trim() is { Length: > 0 } un ? un : g.Key, StringComparer.OrdinalIgnoreCase);
            void Member(string role, string? id)
            {
                if (id?.Trim() is { Length: > 0 } i) team.Add(new ReportPageRow(role, names.GetValueOrDefault(i) ?? i));
            }
            Member("co", r3.CertificationBodyUserId);
            Member("lead", r3.SiteAssessorId);
            Member("coConsultant", r3.CoAssessorId);
            Member("expert", r3.TechExpert);
        }
        var steps = Enumerable.Range(1, DocumentLevels.Milestones).Select(n =>
        {
            // One row per milestone; old cases have one row whose NcCount is the current milestone (an earlier one is then accepted).
            var row = Row(n);
            if (row is null) return new CaseStudyMilestone(n, last?.NcCount > n ? "accepted" : "open", "");
            var status = row.CertificationStatus == 100 ? "accepted" : row.CertificationStatus == 16 ? "completed" : "open";
            return new CaseStudyMilestone(n, status, status == "open" ? "" : Day(row.CertificationStatusDate));
        }).ToList();

        var organisation = team.FirstOrDefault(t => t.Label == "co")?.Value ?? "";
        var sector = unit.Text("TwoDigitActivity").Trim();
        var caseUnit = new CaseStudyUnit(unit.Name, unit.Place.Trim(' ', ','), unit.Text("UdyogAadharNo").Trim(), unit.Text("EnterpriseTypee").Trim(),
            sector, organisation, Day(Row(1)?.BdsFromDate ?? milestones.FirstOrDefault()?.BdsFromDate), steps[^1].Date);

        return new CaseStudyView(AssessmentInput.BaseZedId(zedId), plain, LevelRegistry.NameOf(plain), FileName(zedId, level, "Handholding Case Study"), preview,
            caseUnit, new CaseStudyShow(options.Results, options.Journey, options.Photos, options.Technology, options.Owner, options.Team),
            headlines, groups, journey, inPlace, photos, owner, team, steps);
    }

    // ------------------------------------------------------------------ figures

    /// <summary>The groups of figures the Admin ticked, with the values of both milestones (a figure blank at both is left out).</summary>
    internal static IReadOnlyList<CaseStudyGroupView> Groups(CaseStudyOptions options, BasicRow before, BasicRow after)
    {
        var list = new List<CaseStudyGroupView>();
        foreach (var g in options.Groups)
        {
            if (CaseStudySettings.Catalogue.FirstOrDefault(d => d.Key == g.Key) is not { } def) continue;
            var figures = new List<CaseStudyFigure>();
            CaseStudyMix? mix = null;
            foreach (var key in g.Fields)
            {
                if (key == CaseStudySettings.EnergyMix)
                {
                    mix = Mix(before, after);
                    continue;
                }
                var field = def.Fields.First(f => f.Key == key);
                if (Figure(field, before, after) is { } figure) figures.Add(figure);
            }
            string? Measures(BasicRow r) => def.Measures is { } m && r.Get(m) is { Length: > 0 } v ? v : null;
            var measuresBefore = g.Fields.Count > 0 ? Measures(before) : null;
            var measuresAfter = g.Fields.Count > 0 ? Measures(after) : null;
            if (figures.Count == 0 && mix is null && measuresBefore is null && measuresAfter is null) continue;
            list.Add(new CaseStudyGroupView(g.Key, g.Chart, figures, mix, measuresBefore, measuresAfter));
        }
        return list;
    }

    internal static CaseStudyFigure? Figure(CaseStudyField field, BasicRow before, BasicRow after)
    {
        var a = before.Get(field.Key);
        var b = after.Get(field.Key);
        if (a.Length == 0 && b.Length == 0) return null;
        var x = Number(a);
        var y = Number(b);
        decimal? ofA = null, ofB = null;
        if (field.Key == "NumOfDeliveriesOntimeFull")
        {
            ofA = Number(before.Get("NumOfDeliveries"));
            ofB = Number(after.Get("NumOfDeliveries"));
        }
        var (change, kind) = Change(field, x, y, ofA, ofB);
        return new CaseStudyFigure(field.Key, field.Kind, field.Better, a, b, x, y, change, kind, Tone(field.Better, x, y), ofA, ofB);
    }

    /// <summary>
    /// The change from <paramref name="x"/> to <paramref name="y"/>: a percentage (pct figure) in points; a part of a whole (OTIF of all
    /// deliveries) in points of its share; else per cent of the baseline (none from a baseline of 0).
    /// </summary>
    internal static (decimal? Change, string? Kind) Change(CaseStudyField field, decimal? x, decimal? y, decimal? ofX = null, decimal? ofY = null)
    {
        if (x is null || y is null) return (null, null);
        if (ofX is > 0 && ofY is > 0) return (Math.Round(y.Value / ofY.Value * 100 - x.Value / ofX.Value * 100, 1, MidpointRounding.AwayFromZero), "pts");
        if (field.Kind == "pct") return (Math.Round(y.Value - x.Value, 1, MidpointRounding.AwayFromZero), "pts");
        if (x.Value == 0) return (null, null);
        return (Math.Round((y.Value - x.Value) / Math.Abs(x.Value) * 100, 1, MidpointRounding.AwayFromZero), "pct");
    }

    /// <summary>good when the figure moved the better way, bad the other way, flat unchanged; "" when either is not a number or no way is better.</summary>
    internal static string Tone(string? better, decimal? x, decimal? y)
    {
        if (x is null || y is null) return "";
        if (x == y) return "flat";
        return better switch
        {
            "lower" => y < x ? "good" : "bad",
            "higher" => y > x ? "good" : "bad",
            _ => "",
        };
    }

    private static readonly Regex LeadingNumber = new(@"^[-+]?\d+(?:\.\d+)?", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>"1,85,000" → 185000, "4.6 %" → 4.6, "10 Cr" → 10; null when the answer does not start with a number.</summary>
    internal static decimal? Number(string? value)
    {
        var v = (value ?? "").Replace(",", "", StringComparison.Ordinal).Replace("₹", "", StringComparison.Ordinal).Trim();
        var m = LeadingNumber.Match(v);
        return m.Success && decimal.TryParse(m.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>The energy sources' shares (only sources with a share at either milestone); null when none has one.</summary>
    internal static CaseStudyMix? Mix(BasicRow before, BasicRow after)
    {
        var used = CaseStudySettings.EnergySources
            .Where(s => Number(before.Get(s + "TotConsumpPer")) is > 0 || Number(after.Get(s + "TotConsumpPer")) is > 0).ToList();
        if (used.Count == 0) return null;
        IReadOnlyList<CaseStudyShare> Of(BasicRow r) => used
            .Select(s => new CaseStudyShare(s, Math.Max(0, Number(r.Get(s + "TotConsumpPer")) ?? 0))).ToList();
        return new CaseStudyMix(Of(before), Of(after));
    }

    // ------------------------------------------------------------------ journey

    private static CaseStudyReview? Review(IDictionary<string, object?> row, string suffix)
    {
        var done = row.Text("IsProposedActivityCompleted" + suffix).Trim();
        var remarks = row.Text("ProgressReviewRemarks" + suffix).Trim();
        if (done.Length == 0 && remarks.Length == 0) return null;
        return new CaseStudyReview(done, ToneOf(done), remarks, DateText(row, "ProgressReviewDate" + suffix));
    }

    /// <summary>A date column as "17 Dec 2026" (a DateTime as read, else text that parses), else "".</summary>
    private static string DateText(IDictionary<string, object?> row, string column)
    {
        if (!row.TryGetValue(column, out var raw) || raw is null) return "";
        if (raw is DateTime dt) return Day(dt);
        return DateTime.TryParse(raw.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Day(d) : "";
    }

    private static string Day(DateTime? d) => d?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "";

    // ------------------------------------------------------------------ photos

    /// <summary>The consultant app's file of a photo row: consultancymobileapi/SaPhotos/{ZedId}/{Level}/{PhotoType}/{PhotoId}{.ext}.</summary>
    /// <summary>
    /// The app file of a photo row that exists: an earlier round's (GoldR1) under its label's folder first, then under the plain
    /// level's while its files are not moved yet (<see cref="Zed.Core.Handholding.HandholdingRounds.EarlierPaths"/>).
    /// </summary>
    private static string? Located(string zedId, string stored, PhotoRow p, string ext, IReadOnlyList<(string Root, bool AppLayout)> fileRoots)
    {
        if (FileOf(zedId, Zed.Core.Handholding.HandholdingRounds.LevelOf(stored), p, ext) is not { } relative) return null;
        return Zed.Core.Handholding.HandholdingRounds.EarlierPaths([relative], AssessmentInput.BaseZedId(zedId), stored)
            .OfType<string>().Select(MilestoneFiles.Normalise).OfType<string>()
            .FirstOrDefault(c => MilestoneFiles.Find(fileRoots, c, zedId) is not null);
    }

    internal static string? FileOf(string zedId, string level, PhotoRow p, string defaultExtension)
    {
        var id = p.PhotoId?.Trim();
        if (string.IsNullOrEmpty(id) || id.IndexOfAny(['/', '\\']) >= 0 || id.Contains("..", StringComparison.Ordinal)) return null;
        var ext = p.PhotoExtension?.Trim() is { Length: > 1 } e && e.StartsWith('.') ? e : defaultExtension;
        var relative = MilestoneFiles.Normalise($"consultancymobileapi/SaPhotos/{AssessmentInput.BaseZedId(zedId)}/{level}/{p.PhotoType?.Trim()}/{id}{ext}");
        return relative is not null && MilestoneFiles.BelongsTo(relative, zedId) ? relative : null;
    }

    private async Task<IReadOnlyList<CaseStudyPhotoRow>> PhotoRowsAsync(ISqlExecutor db, string zedId, string level, CaseStudyOptions options,
        IPortalSettings tourSettings, IReadOnlyList<PhotoRow> rows, Func<PhotoRow, CaseStudyPhoto?> photo, CancellationToken ct)
    {
        var take = options.PhotosPerSection <= 0 ? int.MaxValue : options.PhotosPerSection;
        var tour = rows.Where(r => r.PhotoType == "SiteTour").ToList();
        IReadOnlyList<SiteTourSection> sections = [];
        try
        {
            sections = await SiteTourSections.UnitAsync(tourSettings, db, zedId, level, ct);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            log.LogInformation("Case study of {ZedId}: site tour sections not read ({Reason})", zedId, ex.GetType().Name);
        }

        // The sections in the Admin's order (else the photo names' own "n. Title"), with each milestone's photos.
        var titled = new List<(string Title, Dictionary<int, List<PhotoRow>> ByMilestone)>();
        if (sections.Count > 0)
        {
            foreach (var milestone in new[] { 1, 2, 3 })
            {
                var groups = SiteTourSections.Groups(sections, tour.Where(t => t.NcCount == milestone).Select(t => (t.Id, t.Name)));
                for (var i = 0; i < groups.Count; i++)
                {
                    if (titled.Count <= i) titled.Add(($"{groups[i].Number}. {groups[i].Title}", []));
                    titled[i].ByMilestone[milestone] = groups[i].PhotoIds.Select(id => tour.First(t => t.Id == id)).ToList();
                }
            }
        }
        else
        {
            foreach (var g in tour.GroupBy(t => SectionTitle(t.Name)).Where(g => g.Key.Length > 0))
                titled.Add((g.Key, g.GroupBy(t => t.NcCount ?? 0).ToDictionary(x => x.Key, x => x.ToList())));
        }

        List<CaseStudyPhoto> Pick(IEnumerable<PhotoRow>? list) => (list ?? []).Select(photo).OfType<CaseStudyPhoto>().Take(take).ToList();
        var middle = options.PhotoCompare == CaseStudySettings.CompareM1M2M3 && titled.Any(t => t.ByMilestone.GetValueOrDefault(2) is { Count: > 0 });
        var result = new List<CaseStudyPhotoRow>();
        foreach (var (title, by) in titled)
        {
            var columns = new List<CaseStudyPhotoColumn> { new(1, Pick(by.GetValueOrDefault(1))) };
            if (middle) columns.Add(new(2, Pick(by.GetValueOrDefault(2))));
            columns.Add(new(3, Pick(by.GetValueOrDefault(3))));
            if (columns.All(c => c.Photos.Count == 0)) continue;
            result.Add(new CaseStudyPhotoRow("tour", title, columns));
        }

        if (options.EvidencePhotos)
        {
            var baseline = Pick(rows.Where(r => r.PhotoType == "BaselineDiagnosticStudy"));
            var review1 = Pick(rows.Where(r => r.PhotoType == "ProgressReview" && r.NcCount == 2));
            var review2 = Pick(rows.Where(r => r.PhotoType == "ProgressReview" && r.NcCount == 3));
            var columns = options.PhotoCompare == CaseStudySettings.CompareM1M2M3
                ? new List<CaseStudyPhotoColumn> { new(1, baseline), new(2, review1), new(3, review2) }
                : [new(1, baseline), new(3, [.. review1, .. review2.Take(Math.Max(0, take == int.MaxValue ? int.MaxValue : take * 2 - review1.Count))])];
            if (columns.Any(c => c.Photos.Count > 0)) result.Add(new CaseStudyPhotoRow("evidence", "", columns));
        }
        return result;
    }

    /// <summary>"3. Production / Machine Shop - photo 2" → "3. Production / Machine Shop" (the app's names, when the Admin's sections are not read).</summary>
    private static string SectionTitle(string? name)
    {
        var n = (name ?? "").Trim();
        var cut = n.IndexOf(" - ", StringComparison.Ordinal);
        return cut > 0 ? n[..cut].Trim() : n;
    }

    // ------------------------------------------------------------------ owner

    private async Task<CaseStudyOwner?> OwnerAsync(ISqlExecutor db, string zedId, string level, IReadOnlyList<PhotoRow> rows,
        IReadOnlyList<(string Root, bool AppLayout)> fileRoots, string publicBaseUrl, CancellationToken ct)
    {
        MilestoneOwnerVideo.Row? row = null;
        try
        {
            row = (await db.QuerySqlAsync<MilestoneOwnerVideo.Row>(MilestoneOwnerVideo.Sql, new
            {
                ZedId = AssessmentInput.Ansi(zedId),
                Certification = AssessmentInput.Ansi(level),
                NcCount = MilestoneOwnerVideo.Milestone,
            }, ct)).FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Case study of {ZedId} {Level}: owner video byte not readable", zedId, level);
        }
        var videoRow = rows.LastOrDefault(r => r.PhotoType == "OwnerVideo" && r.NcCount == MilestoneOwnerVideo.Milestone);
        var photoRow = rows.LastOrDefault(r => r.PhotoType == "OwnerPhoto" && r.NcCount == MilestoneOwnerVideo.Milestone);
        string? Existing(PhotoRow? p, string ext) =>
            p is null ? null : Located(zedId, level, p, ext, fileRoots);
        var video = Existing(videoRow, ".mp4");
        var photo = Existing(photoRow, ".jpg");
        var name = row?.OwnerName?.Trim() ?? "";
        var designation = row?.OwnerDesignation?.Trim() ?? "";
        if (video is null && photo is null && name.Length == 0) return null;
        var recorded = videoRow?.TimeStamp?.Trim() is { Length: > 0 } ts ? ts : Day(videoRow?.CreatedDate);
        var qr = video is null ? null : QrDataUri(publicBaseUrl.TrimEnd('/') + links.Video(zedId, video, VideoQrLifetime));
        return new CaseStudyOwner(name, designation, photo is null ? null : links.File(zedId, photo),
            video is null ? null : links.Video(zedId, video, ReportLinks.PhotoLifetime), qr, recorded);
    }
}
