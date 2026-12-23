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
/// The handholding case study of a unit (2026-12-17; redesigned 2026-12-23, approved design docs/designs/case-study.html): what improved
/// through its handholding, before it (Milestone 1's baseline) and after it (the last milestone, <see cref="DocumentLevels.Milestones"/>),
/// built from the live data each time it is opened (as the reports; nothing is stored) and drawn by the portal as A4 sheets with Print
/// and Download PDF. What it shows follows Admin → Case Study Settings (<see cref="CaseStudyOptions"/>); what was not recorded is left
/// out. Every wording is the page's (Admin → Texts); figures are named by their Basic Information column.
/// </summary>
public sealed record CaseStudyView(
    string ZedId, string Level, string LevelName, string? Badge, string FileName, bool Preview,
    CaseStudyUnit Unit, CaseStudyShow Show,
    IReadOnlyList<CaseStudyFigure> Headlines, IReadOnlyList<CaseStudyGroupView> Groups,
    IReadOnlyList<CaseStudyPhotoRow> Photos, CaseStudyOwner? Owner)
{
    /// <summary>2026-12-23: the savings the consultant recorded at Milestone 3; null when none (the page is left out).</summary>
    public CaseStudySavingsView? Savings { get; init; }
}

/// <param name="Address">The selected plant's address (dbo.Msme's plant columns), as on the certificate.</param>
/// <param name="Latitude">Where the opening meeting was held ("" when not recorded).</param>
/// <param name="From">The handholding's first day (Milestone 1's baseline study), <paramref name="To"/> the day its last milestone was
/// completed, <paramref name="Days"/> the days from one to the other, both counted (null while one is missing).</param>
/// <param name="Products">The products of the unit's latest certification on the main portal (the handholding does not ask for them).</param>
public sealed record CaseStudyUnit(string Name, string Address, string Latitude, string Longitude, string Udyam, string EnterpriseType,
    IReadOnlyList<ReportPageNic> Nic, IReadOnlyList<string> Products, CaseStudyPhoto? Exterior, string From, string To, int? Days);

/// <summary>The sections the page draws (Admin's switches; the page also leaves out a section without data).</summary>
public sealed record CaseStudyShow(bool Results, bool Photos, bool Owner);

/// <summary>
/// A figure before and after the handholding: as entered (<c>Before</c>, <c>After</c>), as numbers where they read as one, and the change
/// (<c>ChangeKind</c> pct: per cent of the baseline; pts: percentage points), <c>Tone</c> good / bad / flat or "" (no better way).
/// <c>BeforeOf</c> / <c>AfterOf</c>: the whole the figure is part of (OTIF deliveries of all deliveries).
/// </summary>
public sealed record CaseStudyFigure(string Key, string Kind, string? Better, string Before, string After, decimal? BeforeValue, decimal? AfterValue,
    decimal? Change, string? ChangeKind, string Tone, decimal? BeforeOf = null, decimal? AfterOf = null)
{
    /// <summary>2026-12-23: the name of a field of the Admin's own (Admin → App Forms); null: a standard figure, named by the page.</summary>
    public string? Label { get; init; }
}

/// <summary>An energy source's share of the total consumption (per cent).</summary>
public sealed record CaseStudyShare(string Source, decimal Share);

public sealed record CaseStudyMix(IReadOnlyList<CaseStudyShare> Before, IReadOnlyList<CaseStudyShare> After);

/// <summary>A group of figures: its chart (bars, gauge, share, table), its figures, the energy mix, the "measures taken" answers.</summary>
public sealed record CaseStudyGroupView(string Key, string Chart, IReadOnlyList<CaseStudyFigure> Figures, CaseStudyMix? Mix,
    string? MeasuresBefore, string? MeasuresAfter)
{
    /// <summary>2026-12-23: the section's name when the Admin added or renamed it; null: the page's name of the group.</summary>
    public string? Label { get; init; }
}

public sealed record CaseStudyPhoto(string Url, string Taken, string Latitude, string Longitude);

/// <summary>
/// A row of the before-and-after section: <c>Kind</c> tour (a site tour section, <c>Title</c> its number and name) or evidence (the
/// baseline study's photos against the last progress review's). An empty side: no photo then.
/// </summary>
public sealed record CaseStudyPhotoRow(string Kind, string Title, IReadOnlyList<CaseStudyPhoto> Before, IReadOnlyList<CaseStudyPhoto> After);

/// <param name="Video">The video's address for the page (2 hours); <paramref name="VideoQr"/> a QR code of a longer-lived address for print.</param>
public sealed record CaseStudyOwner(string Name, string Designation, string? Photo, string? Video, string? VideoQr, string RecordedAt);

// ====================================================================== builder

public sealed partial class ReportPages
{
    /// <summary>The address in the QR code of the owner's video lasts this long (a printed case study is kept and shown).</summary>
    public static readonly TimeSpan VideoQrLifetime = TimeSpan.FromDays(180);

    /// <summary>ConsultancyBasicInformation: one row per milestone (NcCount), the figures as entered (varchar). @Last: the last milestone.</summary>
    internal const string BasicInfoSql =
        "SELECT * FROM dbo.ConsultancyBasicInformation WHERE ZedId = @ZedId AND CertificationType = @Certification AND NcCount IN (1, @Last) ORDER BY Id;";

    /// <summary>The case's milestone rows (MsmeCertifications: one per milestone, or one whose NcCount is the current milestone).</summary>
    internal const string MilestonesSql =
        "SELECT CAST(Id AS bigint) AS Id, NcCount, CertificationStatus, CertificationStatusDate, BdsFromDate " +
        "FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id;";

    /// <summary>The case's site exterior, site tour, baseline study, progress review and owner photos and video (dbo.SaPhotos).</summary>
    internal const string PhotosSql =
        "SELECT CAST(Id AS bigint) AS Id, PhotoId, Name, NcCount, PhotoType, PhotoExtension, [TimeStamp], Latitude, Longitude, CreatedDate FROM dbo.SaPhotos " +
        "WHERE ZedId = @ZedId AND Certification = @Certification " +
        "AND (PhotoType IN ('SiteTour', 'BaselineDiagnosticStudy', 'ProgressReview', 'OwnerPhoto', 'OwnerVideo', 'SiteExteriorPhotos') " +
        "OR Name = 'Site Exterior Photo') ORDER BY Id;";

    /// <summary>The unit's plant address, NIC codes and size (dbo.Msme; the 2-digit name of dbo.Sectors when only its code was saved) and its Udyam number (dbo.MsmeBasicInformation).</summary>
    internal const string CaseUnitSql =
        "SELECT TOP (1) M.PAddress, M.PDistrictName, M.PStateName, M.PPin, M.TwoDigitActivity, M.FourDigitActivity, M.FiveDigitActivity, " +
        "M.EnterpriseTypee, " +
        "(SELECT TOP (1) B.UdyogAadharNo FROM dbo.MsmeBasicInformation B WHERE B.ZedId = M.ZedId ORDER BY B.Id DESC) AS UdyogAadharNo, " +
        "(SELECT TOP (1) S.SectorName FROM dbo.Sectors S WHERE S.SectorCode = LEFT(LTRIM(M.TwoDigitActivity), 2)) AS SectorName " +
        "FROM dbo.Msme M WHERE M.ZedId = @ZedId;";

    /// <summary>
    /// The products of the unit's latest certification (main's dbo.MsmeProducts as first entered, and those the assessor added,
    /// dbo.SaProducts), in the order entered. @ZedId.
    /// </summary>
    internal const string CaseProductsSql =
        "WITH Latest AS (SELECT TOP (1) Certification FROM dbo.MsmeProducts WHERE ZedId = @ZedId AND ISNULL(NcCount, 0) = 0 ORDER BY Id DESC) " +
        "SELECT ProductName FROM (" +
        "SELECT 0 AS Added, P.Id, P.ProductName FROM dbo.MsmeProducts P JOIN Latest L ON L.Certification = P.Certification WHERE P.ZedId = @ZedId AND ISNULL(P.NcCount, 0) = 0 " +
        "UNION ALL " +
        "SELECT 1, S.Id, S.ProductName FROM dbo.SaProducts S JOIN Latest L ON L.Certification = S.Certification WHERE S.ZedId = @ZedId AND ISNULL(S.NcCount, 0) = 0" +
        ") X WHERE LTRIM(RTRIM(ISNULL(ProductName, ''))) <> '' ORDER BY Added, Id;";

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

    /// <summary>The columns of <see cref="CaseUnitSql"/> (ZED_CONSULTANT types).</summary>
    public sealed class CaseUnitRow
    {
        public string? PAddress { get; init; }
        public string? PDistrictName { get; init; }
        public string? PStateName { get; init; }
        public string? PPin { get; init; }
        public string? TwoDigitActivity { get; init; }
        public string? FourDigitActivity { get; init; }
        public string? FiveDigitActivity { get; init; }
        public string? EnterpriseTypee { get; init; }
        public string? UdyogAadharNo { get; init; }
        public string? SectorName { get; init; }
    }

    /// <summary>The column of <see cref="CaseProductsSql"/> (ZEDCS_V2_LIVE).</summary>
    public sealed class CaseProductRow
    {
        public string? ProductName { get; init; }
    }

    /// <summary>
    /// The case study of a handholding case (ZED_CONSULTANT <paramref name="db"/>; the level as the case record names it: the live
    /// round's level, or an earlier round's label such as GoldR1, <see cref="Zed.Core.Handholding.HandholdingRounds"/>).
    /// </summary>
    /// <param name="mainDb">ZEDCS_V2_LIVE, for the unit's products (null: not connected, the products are left out).</param>
    /// <param name="tourSettings">The Consultancy portal's settings (its Admin → Site Tour Sections).</param>
    /// <param name="fileRoots">Where the consultant app's files are (<see cref="MilestoneFiles.Roots"/>).</param>
    /// <param name="publicBaseUrl">This portal's address, for the QR code of the owner's video.</param>
    public async Task<CaseStudyView> CaseStudyAsync(ISqlExecutor db, ISqlExecutor? mainDb, string zedId, string level, CaseStudyOptions options, IPortalSettings tourSettings,
        IReadOnlyList<(string Root, bool AppLayout)> fileRoots, string publicBaseUrl, bool preview, CancellationToken ct)
    {
        var args = new { ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) };
        // The records are read under the stored value; the level's name, numbers and medal are the plain level's.
        var plain = Zed.Core.Handholding.HandholdingRounds.LevelOf(level);

        const int last = DocumentLevels.Milestones;

        // ----- the unit (milestone 1's report sets: its name and where the opening meeting was held)
        var sets = await DocumentRenderer.MilestoneSetsAsync(db, zedId, level, 1, ct);
        var unitRow = sets[0].FirstOrDefault() ?? (await DocumentRenderer.MilestoneSetsAsync(db, zedId, level, null, ct))[0].FirstOrDefault()
            ?? throw new DocumentNotAvailableException("No case data.");
        var data = MilestoneReportData.Parse(sets, unitRow, "1");
        var milestones = (await db.QuerySqlAsync<MilestoneRow>(MilestonesSql, args, ct)).ToList();

        // ----- figures
        var saving = options.Savings.Show;
        var basic = options.Results || saving
            ? (await db.QuerySqlAsync<BasicRow>(BasicInfoSql, new { args.ZedId, args.Certification, Last = last }, ct)).ToList() : [];
        var before = basic.LastOrDefault(b => b.NcCount == 1);
        var after = basic.LastOrDefault(b => b.NcCount == last);
        // 2026-12-23: the form's sections as this case was paid with them (a section switched off is left out) and the Admin's own fields.
        var form = options.Results || saving ? await HandholdingBasicForm.ReadAsync(db, zedId, level, log, ct) : [];
        var groups = !options.Results || before is null || after is null ? []
            : WithOwnFields(Groups(options, before, after), form, last, f => f.CaseStudy == Zed.Core.Forms.AppFormCaseStudy.Compare);
        var savings = saving ? Savings(form, options.Savings, before, after) : null;

        // ----- photos, owner
        var photoRows = (await db.QuerySqlAsync<PhotoRow>(PhotosSql, args, ct)).ToList();
        CaseStudyPhoto? Photo(PhotoRow p)
        {
            if (Located(zedId, level, p, ".jpg", fileRoots) is not { } relative) return null;
            var taken = p.TimeStamp?.Trim() is { Length: > 0 } ts ? ts : p.CreatedDate?.ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture) ?? "";
            return new CaseStudyPhoto(links.File(zedId, relative), taken, p.Latitude?.Trim() ?? "", p.Longitude?.Trim() ?? "");
        }
        var photos = options.Photos ? await PhotoRowsAsync(db, zedId, level, options, tourSettings, photoRows, Photo, ct) : [];
        var owner = options.Owner ? await OwnerAsync(db, zedId, level, photoRows, fileRoots, publicBaseUrl, ct) : null;

        var unit = await CaseUnitAsync(db, mainDb, zedId, data, milestones, photoRows.Where(IsExterior).OrderBy(p => p.NcCount ?? 0).ThenBy(p => p.Id)
            .Select(Photo).FirstOrDefault(p => p is not null), ct);
        return new CaseStudyView(AssessmentInput.BaseZedId(zedId), plain, LevelRegistry.NameOf(plain), await BadgeAsync(db, plain, ct),
            FileName(zedId, level, "Handholding Case Study"), preview, unit, new CaseStudyShow(options.Results, options.Photos, options.Owner),
            Headlines(options, groups).Take(CaseStudySettings.MaxHeadlines - (savings is { Headline: true } ? 1 : 0)).ToList(), groups, photos, owner) { Savings = savings };
    }

    /// <summary>The headline tiles the Admin chose, in the groups' order: only figures that improved.</summary>
    internal static IReadOnlyList<CaseStudyFigure> Headlines(CaseStudyOptions options, IReadOnlyList<CaseStudyGroupView> groups) =>
        options.Groups.Where(g => g.Headline is not null)
            .Select(g => groups.FirstOrDefault(v => v.Key == g.Key)?.Figures.FirstOrDefault(f => f.Key == g.Headline))
            .OfType<CaseStudyFigure>().Where(f => f.Tone == "good").Take(CaseStudySettings.MaxHeadlines).ToList();

    // ------------------------------------------------------------------ the unit

    private async Task<CaseStudyUnit> CaseUnitAsync(ISqlExecutor db, ISqlExecutor? mainDb, string zedId, MilestoneReportData data,
        IReadOnlyList<MilestoneRow> milestones, CaseStudyPhoto? exterior, CancellationToken ct)
    {
        var args = new { ZedId = AssessmentInput.Ansi(AssessmentInput.BaseZedId(zedId)) };
        async Task<IReadOnlyList<T>> Read<T>(ISqlExecutor from, string sql, string what)
        {
            try
            {
                return await from.QuerySqlAsync<T>(sql, args, ct);
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Case study of {ZedId}: the unit's {What} could not be read", zedId, what);
                return [];
            }
        }
        var row = (await Read<CaseUnitRow>(db, CaseUnitSql, "address and NIC codes")).FirstOrDefault() ?? new CaseUnitRow();
        var products = mainDb is null ? [] : (await Read<CaseProductRow>(mainDb, CaseProductsSql, "products"))
            .Select(p => p.ProductName?.Trim() ?? "").Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // One row per milestone; an old case has one row whose NcCount is the current milestone.
        var from = (milestones.LastOrDefault(m => m.NcCount == 1) ?? milestones.FirstOrDefault())?.BdsFromDate;
        var done = milestones.LastOrDefault(m => m.NcCount == DocumentLevels.Milestones);
        var to = done?.CertificationStatus is CaseStudyAccess.Completed or CaseStudyAccess.Accepted ? done.CertificationStatusDate : null;
        int? days = from is { } a && to is { } b && b.Date >= a.Date ? (b.Date - a.Date).Days + 1 : null;

        var unit = data.Unit;
        string First(string? own, string column) => own?.Trim() is { Length: > 0 } v ? v : unit.Text(column).Trim();
        var located = data.Latitude.Trim().Length > 0 && data.Longitude.Trim().Length > 0;
        return new CaseStudyUnit(unit.Name, Address(row) is { Length: > 0 } address ? address : unit.Place.Trim(' ', ','),
            located ? data.Latitude.Trim() : exterior?.Latitude ?? "", located ? data.Longitude.Trim() : exterior?.Longitude ?? "",
            First(row.UdyogAadharNo, "UdyogAadharNo"), First(row.EnterpriseTypee, "EnterpriseTypee"),
            Nic(row), products, exterior, Day(from), Day(to), days);
    }

    /// <summary>The plant address as on the certificate: "address, district, state-pin".</summary>
    internal static string Address(CaseUnitRow row)
    {
        var text = string.Join(", ", new[] { row.PAddress, row.PDistrictName, row.PStateName }.Select(p => p?.Trim(' ', ',') ?? "").Where(p => p.Length > 0));
        var pin = row.PPin?.Trim() ?? "";
        return pin.Length == 0 ? text : text.Length == 0 ? pin : $"{text}-{pin}";
    }

    /// <summary>The unit's 2, 4 and 5-digit NIC codes with their names (as saved from its Udyam registration; a code saved without a name shows alone).</summary>
    internal static IReadOnlyList<ReportPageNic> Nic(CaseUnitRow row)
    {
        var profile = Profile(new ReportCase(null, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["TwoDigitActivity"] = row.TwoDigitActivity, ["FourDigitActivity"] = row.FourDigitActivity, ["FiveDigitActivity"] = row.FiveDigitActivity,
            ["V4SectorName"] = row.SectorName,
        }, []), "");
        return profile?.Nic ?? [];
    }

    /// <summary>The site exterior photo of an opening meeting (its Name), or of the old app (its type).</summary>
    private static bool IsExterior(PhotoRow p) =>
        string.Equals(p.Name?.Trim(), ExteriorName, StringComparison.OrdinalIgnoreCase) || p.PhotoType == "SiteExteriorPhotos";

    private const string ExteriorName = "Site Exterior Photo";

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
        return new CaseStudyFigure(field.Key, field.Kind, field.Better, a, b, x, y, change, kind,
            ofA is > 0 && ofB is > 0 ? Tone(field.Better, x / ofA, y / ofB) : Tone(field.Better, x, y), ofA, ofB);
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
        // The opening meeting's two site photos are kept by their name (as SP_REPORT_GET_DETAILS gives them), every other one under its type.
        var file = string.Equals(p.Name?.Trim(), ExteriorName, StringComparison.OrdinalIgnoreCase) ? $"{ExteriorName}_{id}{ext}" : $"{p.PhotoType?.Trim()}/{id}{ext}";
        var relative = MilestoneFiles.Normalise($"consultancymobileapi/SaPhotos/{AssessmentInput.BaseZedId(zedId)}/{level}/{file}");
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
            foreach (var milestone in new[] { 1, DocumentLevels.Milestones })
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
        var result = new List<CaseStudyPhotoRow>();
        void Add(string kind, string title, IEnumerable<PhotoRow>? before, IEnumerable<PhotoRow>? after)
        {
            var row = new CaseStudyPhotoRow(kind, title, Pick(before), Pick(after));
            if (row.Before.Count > 0 || row.After.Count > 0) result.Add(row);
        }
        foreach (var (title, by) in titled) Add("tour", title, by.GetValueOrDefault(1), by.GetValueOrDefault(DocumentLevels.Milestones));
        if (options.EvidencePhotos)
            Add("evidence", "", rows.Where(r => r.PhotoType == "BaselineDiagnosticStudy"),
                rows.Where(r => r.PhotoType == "ProgressReview" && r.NcCount == DocumentLevels.Milestones));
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
