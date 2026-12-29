using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Forms;
using Zed.Core.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// Read-only report of the signed-in MSME's site (onsite/remote) assessment, or of a handholding
/// milestone. Port of Views/Msme/SiteAssessmentInfo.cshtml, which called three actions:
/// <list type="bullet">
/// <item>Msme/GetDetails → SP_MSME_GET_DETAILS (unit summary on the left)</item>
/// <item>Assessment/GetDaDetails → SP_ASSESSMENT_DA_DETAILS (basic information, parameters, DA evidences)</item>
/// <item>Assessment/GetSaDetails → SP_ASSESSMENT_SA_DETAILS (site assessment photos, milestone data)</item>
/// </list>
/// The two Assessment actions had no authorisation and took the ZED ID from the request body, so
/// anyone could read any MSME's assessment. Here the ZED ID is always the signed-in MSME, passed as
/// UserId/ZedId with RoleId 5 (the procedures' own "ZedId=@ZedId AND RoleId=5" access rule).
/// The milestone types reach ZED_CONSULTANT inside the main procedures (SilverMilestone2 →
/// ZED_CONSULTANT.SP_ASSESSMENT_*_DETAILS ..., 'Silver', 2); surveillance photos come from
/// ZED_SURVEILLANCE inside the main SP_ASSESSMENT_SA_DETAILS for Silver/Gold.
/// </summary>
[Route("api/msme/site-assessment")]
public sealed class MsmeSiteAssessmentController(ISqlExecutor db, AppForms forms, PortalHost host) : MsmeApiController
{
    /// <summary>
    /// Types the page is opened with. The certification page links Silver/Gold and the milestones;
    /// its surveillance boxes linked the base level (<c>Certification.Replace("Surveillance", "")</c>),
    /// so the surveillance types are accepted and mapped the same way (SP_ASSESSMENT_SA_DETAILS has no
    /// surveillance branch of its own).
    /// </summary>
    /// 2026-11-08: every site level of Administration → Certification Levels (Silver, Gold, ZED-X and the site levels the Admin added).
    internal static IReadOnlyDictionary<string, string> CertificationTypes
    {
        get
        {
            var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SilverMilestone1"] = "SilverMilestone1", ["SilverMilestone2"] = "SilverMilestone2", ["SilverMilestone3"] = "SilverMilestone3",
                ["GoldMilestone1"] = "GoldMilestone1", ["GoldMilestone2"] = "GoldMilestone2", ["GoldMilestone3"] = "GoldMilestone3",
                ["ZEDXMilestone1"] = "ZEDXMilestone1", ["ZEDXMilestone2"] = "ZEDXMilestone2", ["ZEDXMilestone3"] = "ZEDXMilestone3",
            };
            foreach (var level in Zed.Core.Data.LevelRegistry.Codes.Where(c => !Zed.Core.Data.LevelRegistry.IsDesktop(c)))
            {
                types[level] = level;
                types[level + "Surveillance"] = level;
            }
            return types;
        }
    }

    // ----- columns the page shows (the legacy actions sent every result set with SELECT * rows:
    // assessor and agency names and IDs, meeting participants, attendance, latitude/longitude, ...) -----

    private static readonly string[] MsmeFields =
    [
        "ZedId", "EnterpriseName", "EnterpriseType", "EnterpriseTypee", "RegistrationType",
        "PUnitName", "PAddress", "PDistrictName", "PStateName", "PPin",
        "Activity", "TwoDigitActivity", "FourDigitActivity", "FiveDigitActivity", "PledgeOn",
    ];

    private static readonly string[] BasicInfoFields = ["UdyogAadharNo"];

    /// <summary>"Basic Info" tab (DA and site assessment answers) and the remarks under the parameters.</summary>
    private static readonly string[] AssessmentFields =
    [
        "AuditsConducted", "DomesticCustomers", "SaDomesticCustomers", "InternationalCustomers", "SaInternationalCustomers",
        "RawMaterialImported", "SaRawMaterialImported", "OutsourcedProcesses", "SaOutsourcedProcesses",
        "EnergySources", "SaEnergySources", "AssessorRemarks",
        // 2026-12-21 (the user: the applicant's site page "not as per instruction", the staff site page's Basic information): the
        // other answers of both apps' Basic Information forms, the unit's desktop answer beside the site assessor's.
        "SaAuditsConducted",
        "ManufacturingCapacityUnits", "SaManufacturingCapacityUnits", "ManufacturingCapacityValue", "SaManufacturingCapacityValue",
        "MonthlyUtilizationUnits", "SaMonthlyUtilizationUnits", "MonthlyUtilizationValue", "SaMonthlyUtilizationValue",
    ];

    /// <summary>2026-12-21: with whose list each raw material is (DA = the unit's desktop answer, SA = the site assessor's).</summary>
    private static readonly string[] RawMaterialFields = ["ModeOfAssessment", "RawMaterialName", "Percentage", "CountryName"];

    /// <summary>Milestone answers per requirement (MsmeRequirements in ZED_CONSULTANT).</summary>
    private static readonly string[] MilestoneRequirementFields =
    [
        "SaConformance", "BaselineRemarks", "EstimatedTimeInDays", "HActionPlanRemarks", "Intervention", "InterventionRemarks",
        "IsProposedActivityCompleted", "ProgressReviewRemarks", "IsProposedActivityCompleted2", "ProgressReviewRemarks2",
    ];

    /// <summary>ConsultancyBasicInformation, one row per milestone ("Basic Information" tab of a milestone).</summary>
    private static readonly string[] ConsultancyBasicInfoFields =
    [
        "NcCount",
        "NumOfAccedents", "NumOfNearMisses", "ManHoursLast", "LosttimeInjuryfreqRate",
        "NumOfDeliveries", "NumOfDeliveriesOntimeFull",
        "MeanTimeToRepair", "MeanTimeBetweenFailure",
        "ElectriUnit", "ElectriTotConsumpPer", "SolarUnit", "SolarTotConsumpPer", "WindUnit", "WindTotConsumpPer",
        "FossilUnit", "FossilTotConsumpPer", "GasUnit", "GasTotConsumpPer", "OthersUnit", "OthersTotConsumpPer",
        "TotalCost", "EnergyMgmtMeasuresTaken",
        "Cox", "Nox", "Sox", "SuspPertiMaterial", "TotSuspenSolid", "BioChemOxyDemand",
        "SolidWaste", "PlasticWaste", "Ewaste", "hazardWaste", "NoiseLevel", "EnviMgmtMeasuresTaken",
        "EmpEngagedInActivities", "NumOfSuggestions", "HrmMeasuresTaken",
        "Defects", "ReWork", "CustRejections", "NumOfCustComplaints", "NumOfComplaintsResolved", "CustSatisLevel", "CostOfPoorQuality",
        "Water", "Minarals", "Wood", "NrmOthers", "WaterRecycling", "Waterreuse", "RainWaterHarvest", "NumofTreesPlanted", "NrmMeasuresTaken",
        "TurnOver", "GrossProfit",
    ];

    // ----- response -----

    public sealed record Photo(string? Name, string? Src, string? CreatedDate, int? NcCount)
    {
        /// <summary>2026-12-18 (handholding milestones): the photo's id, so the site tour can file it under its Admin section.</summary>
        public long? Id { get; init; }

        /// <summary>2026-12-18 (handholding milestones): where and when the app took it.</summary>
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        public string? TakenAt { get; init; }

        /// <summary>2026-12-21: the file is a PDF (SaPhotos.PhotoExtension or the name), shown as a link instead of a picture.</summary>
        public bool Pdf { get; init; }
    }

    public sealed record Product(
        string? ProductName, string? Exported,
        string? ProductPhoto, string? ProductDescriptionPhoto,
        // "pdf", "image" or null (the old page showed the description file only for .pdf and .jpg).
        string? ProductDescriptionKind, bool ProductDescriptionOpened,
        IReadOnlyList<Photo> Photos)
    {
        /// <summary>2026-12-29: the product's row, by which its block of details finds its photos.</summary>
        public int Id { get; init; }

        /// <summary>2026-12-21: "da" a product the unit declared (MsmeProducts), "sa" one the site assessor added (SaProducts).</summary>
        public string Source { get; init; } = "da";

        /// <summary>
        /// 2026-12-21 (as the staff site page): the Product Label/Description files the ZED SA app took (SaPhotos.PhotoType
        /// 'ProductDescriptionPhotos'); <see cref="Photos"/> keeps the product photos only.
        /// </summary>
        public IReadOnlyList<Photo> DescriptionPhotos { get; init; } = [];
    }

    /// <summary>
    /// 2026-12-21 (the applicant's Parameters in the approved checkpoint rows design): a checkpoint of the requirement, its text
    /// and the names of the Admin's evidences for it (to file the unit's documents under it). No answers: the unit's page never
    /// showed the assessors' checkpoint answers.
    /// </summary>
    public sealed record CheckpointEvidence(long Id, string Name, bool Mandatory);

    public sealed record CheckpointItem(long Id, string OptionCode, string Text, IReadOnlyList<CheckpointEvidence> Evidences);

    public sealed record Option(string? OptionName, IReadOnlyList<string?> SubOptions);

    public sealed record Evidence(string? EvidenceName, string? Url);

    public sealed record Bullets(IReadOnlyList<string?> BaselineDiagnostic, IReadOnlyList<string?> HandholdingActionPlan, IReadOnlyList<string?> TechnologyIntervention);

    public sealed record Requirement(
        string? RequirementCode,
        Dictionary<string, object?> Milestone,
        IReadOnlyList<Option> Options,
        IReadOnlyList<Evidence> Evidences,
        IReadOnlyList<Photo> Photos,
        IReadOnlyList<Photo> SurveillancePhotos,
        Bullets? Bullets)
    {
        /// <summary>The Admin's video for the requirement (2026-11-08).</summary>
        public string? VideoUrl { get; init; }

        /// <summary>The requirement's text, the card's title (2026-11-12).</summary>
        public string? RequirementName { get; init; }

        /// <summary>2026-12-21: the requirement's checkpoints (Silver / Gold / site levels; empty before migration 0039).</summary>
        public IReadOnlyList<CheckpointItem> Checkpoints { get; init; } = [];

        /// <summary>MsmeRequirements.Id of the row (to find its checkpoints); not sent.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public long? RowId { get; init; }
    }

    public sealed record Section(
        string? SectionCode, string? SectionName, string? IButton, string? IsAssessmentExcempted, int? NcCount,
        IReadOnlyList<Requirement> Requirements)
    {
        /// <summary>2026-12-03 (migration 0126): the number the parameter is shown as; null = its code.</summary>
        public string? ShownAs { get; init; }
    }

    public sealed record MilestonePhotos(int? NcCount, IReadOnlyList<Photo> Photos);

    public sealed record SiteAssessmentResponse(
        string Certification, // type the procedures were called with, e.g. "Silver" or "GoldMilestone2"
        string Kind,          // "assessment" (Silver/Gold) or "milestone" (handholding support)
        Dictionary<string, object?> Msme,
        Dictionary<string, object?> BasicInfo,
        Dictionary<string, object?> Assessment,
        IReadOnlyList<Product> Products,
        IReadOnlyList<Dictionary<string, object?>> RawMaterials,
        IReadOnlyList<Photo> SiteTourPhotos,
        IReadOnlyList<Photo> SurveillancePhotos,
        IReadOnlyList<Section> Sections,
        IReadOnlyList<MilestonePhotos> SiteExteriorPhotos,
        IReadOnlyList<Dictionary<string, object?>> ConsultancyBasicInfo)
    {
        /// <summary>
        /// 2026-12-18 (the user: the milestone page should look like the staff logins'): handholding milestones only, the unit's
        /// site tour sections of the Consultancy portal's Admin (as the staff milestone page) with the ids of the photos filed
        /// under each; empty when none apply or they cannot be read (the photos then show without sections).
        /// </summary>
        public IReadOnlyList<Consultancy.Milestones.MilestoneReviewController.TourSection> SiteTourSections { get; init; } = [];

        /// <summary>
        /// 2026-12-23: handholding milestones only, the Basic Information form as this case was paid with it: the sections that are on,
        /// the names the Admin gave them and the Admin's own fields with their answers (as the staff milestone page shows them).
        /// </summary>
        public IReadOnlyList<Consultancy.Milestones.HandholdingBasicForm.Section> BasicForm { get; init; } = [];

        /// <summary>
        /// 2026-12-21 (the user: the applicant's site page "not as per instruction"; the staff site page's design): the site exterior
        /// photos of the desktop assessment (the unit's own, ZED MSME app) and of the site assessment (ZED SA app), kept apart.
        /// </summary>
        public IReadOnlyList<Photo> DaSiteExterior { get; init; } = [];
        public IReadOnlyList<Photo> SaSiteExterior { get; init; } = [];

        /// <summary>
        /// 2026-12-21: an onsite assessment's site tour under the Admin's sections (Admin → Site Tour Sections, the unit's), as the
        /// staff site page shows it; null for a remote assessment or when the sections cannot be read.
        /// </summary>
        public IReadOnlyList<SiteTourSections.Group>? SiteTourGroups { get; init; }
    }

    [HttpGet("{certification}")]
    public async Task<ActionResult<SiteAssessmentResponse>> Get(string certification, CancellationToken ct)
    {
        var zedId = ZedId;
        if (!CertificationTypes.TryGetValue(certification ?? "", out var type))
        {
            // 2026-11-27: a level now Desktop only whose case keeps the flow with a visit it started with (migration 0117).
            if (await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct) is not { } caseLevel)
                return this.Problem400("Invalid certification.");
            type = caseLevel;
        }
        var args = new { UserId = zedId, RoleId, ZedId = zedId, Certification = type };
        var msmeTask = db.QueryProcMultipleAsync("SP_MSME_GET_DETAILS", new { ZedId = zedId, CertificationType = type }, ct);
        var daTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_DA_DETAILS", args, ct);
        var saTask = db.QueryProcMultipleAsync("SP_ASSESSMENT_SA_DETAILS", args, ct);
        await Task.WhenAll(msmeTask, daTask, saTask);
        var (msme, da, sa) = (msmeTask.Result, daTask.Result, saTask.Result);

        // The procedures return nothing (ZED ID '000') until the MSME has this certification.
        if (da[0].FirstOrDefault() is not { } assessment)
            return Problem(title: "No site assessment details are available for this certification yet.", statusCode: StatusCodes.Status404NotFound);

        var milestone = type.Contains("Milestone", StringComparison.Ordinal);
        var response = milestone
            ? Milestone(type, zedId, msme, assessment, da, sa)
            : Assessment(type, zedId, msme, assessment, da, sa);
        if (milestone)
            response = response with
            {
                SiteTourSections = await TourSectionsAsync(zedId, type.Split("Milestone")[0], response.SiteTourPhotos, ct),
                BasicForm = Documents.SystemDatabases.Open(HttpContext.RequestServices, PortalSystem.Consultancy) is { } consultancyDb
                    ? await Consultancy.Milestones.HandholdingBasicForm.ReadAsync(consultancyDb, zedId, type.Split("Milestone")[0],
                        HttpContext.RequestServices.GetRequiredService<ILogger<MsmeSiteAssessmentController>>(), ct)
                    : Consultancy.Milestones.HandholdingBasicForm.Standard,
            };
        else
            response = await AssessmentExtrasAsync(response, type, zedId, assessment, ct);
        // The Admin's requirement videos (2026-11-08; handholding uses this questionnaire too).
        var level = type.Split("Milestone")[0].Replace("Surveillance", "", StringComparison.Ordinal);
        var videos = await RequirementVideos.LoadAsync(db, "dbo", level, null, ct);
        // 2026-12-03 (migration 0126): the number each parameter is shown as, and the parameters in that order; handholding
        // milestones from the handholding questionnaire's own copy (ZED_CONSULTANT, 0113).
        var numbers = await ParameterNumbers.LoadAsync(db, milestone ? HandholdingCheckpoints.Master : "dbo", level, null, ct);
        if (videos.Count == 0 && numbers.Count == 0) return response;
        return response with
        {
            Sections = numbers.Sort(response.Sections.Select(s => s with
            {
                ShownAs = numbers.For(s.SectionCode),
                Requirements = videos.Count == 0 ? s.Requirements
                    : s.Requirements.Select(q => q with { VideoUrl = videos.For(s.SectionCode, q.RequirementCode) }).ToList(),
            }), s => s.SectionCode),
        };
    }

    // ----- 2026-12-21: Basic information as the staff site page lays it out -----

    public sealed record BasicField(string Key, string Label, string Type, bool Custom, AppFieldCondition? When, IReadOnlyList<BasicField>? Columns);

    public sealed record BasicForm(string Form, string Name, string App, string Section, IReadOnlyList<BasicField> Fields);

    public sealed record BasicValue(string Value, IReadOnlyList<string>? PhotoUrls);

    public sealed record BasicInfoForms(IReadOnlyList<BasicForm> Forms, IReadOnlyDictionary<string, IReadOnlyDictionary<string, BasicValue>> Values)
    {
        /// <summary>2026-12-29 (migration 0303): the products with the details of each; null on a case paid before (asked once for the unit).</summary>
        public IReadOnlyList<ProductBlock>? Products { get; init; }
    }

    /// <summary>
    /// 2026-12-21 (the user: the applicant's site page "not as per instruction"; applicant pages follow the approved staff design):
    /// the ZED MSME app's and the ZED SA app's Basic Information forms as they stand for the signed-in unit's case (labels, order,
    /// conditions), as the staff site page builds its Basic information from them (Staff.Assessment.AppFormValuesController). The
    /// Admin's own fields of the site assessor's form are left out (their answers were never shown to the unit); the answers to
    /// the unit's own fields come with it (as the applicant's Basic Information page shows them).
    /// </summary>
    [HttpGet("{certification}/basic-info")]
    public async Task<ActionResult<BasicInfoForms>> BasicInfo(string certification, CancellationToken ct)
    {
        var zedId = ZedId;
        if (!CertificationTypes.TryGetValue(certification ?? "", out var type) || type.Contains("Milestone", StringComparison.Ordinal))
        {
            if (await Staff.SiteAssessment.AssessmentInputs.CaseSiteLevelAsync(db, zedId, certification,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, ct) is not { } caseLevel)
                return this.Problem400("Invalid certification.");
            type = caseLevel;
        }
        var unit = await AppFormUnit.ForAsync(db, zedId, type, ct);
        var rows = await forms.Store.ValuesAsync(zedId, type, ct);
        var result = new List<BasicForm>();
        var values = new Dictionary<string, IReadOnlyDictionary<string, BasicValue>>(StringComparer.OrdinalIgnoreCase);
        var both = new Dictionary<string, EffectiveAppForm>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { AppFormCatalogue.MsmeBasicInfo, AppFormCatalogue.AssessorBasicInfo })
        {
            if (await forms.GetAsync(host.System, key, ct, unit) is not { } form) continue;
            var own = key == AppFormCatalogue.MsmeBasicInfo;
            both[key] = form;
            static BasicField Field(AppField f) => new(f.Key, f.Label, f.Type, f.Custom, f.When, f.Columns?.Where(c => c.Active).Select(Field).ToList());
            result.Add(new BasicForm(form.Spec.Key, form.Spec.Name, form.Spec.App, form.Spec.Sections.FirstOrDefault()?.Label ?? form.Spec.Name,
                form.Fields.Where(f => f.Active && (own || !f.Custom)).Select(Field).ToList()));
            var answers = new Dictionary<string, BasicValue>(StringComparer.OrdinalIgnoreCase);
            if (own)
            {
                foreach (var r in rows.Where(r => string.Equals(r.FormKey, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(r.Value)
                                                  && !AppFormStandardAnswers.CanValidate(r.FormKey, r.FieldKey)))
                {
                    // The unit's own answers as its Basic Information page shows them (MsmeAppFormValuesController), no repeating entries.
                    if (form.Find(r.FieldKey) is not { Custom: true, Type: not AppFieldTypes.Rows } field) continue;
                    answers[field.Key] = new BasicValue(AppFormRules.Display(field.Type, r.Value),
                        field.Type == AppFieldTypes.Photo
                            ? AppFormRules.ParseOptions(r.Value).Where(id => AppFormRules.PhotoId().IsMatch(id))
                                .Select(id => $"/api/msme/assessment/{Uri.EscapeDataString(type)}/app-form-values/photos/{Uri.EscapeDataString(id)}").ToList()
                            : null);
                }
            }
            values[key] = answers;
        }
        return new BasicInfoForms(result, values)
        {
            Products = await ProductBlocks.ReadAsync(db, both.GetValueOrDefault(AppFormCatalogue.MsmeBasicInfo), both.GetValueOrDefault(AppFormCatalogue.AssessorBasicInfo), zedId, type, ct),
        };
    }

    /// <summary>Silver/Gold: tabs Basic Info, Site Tour, Parameters.</summary>
    private static SiteAssessmentResponse Assessment(string type, string zedId, ResultSets msme, IDictionary<string, object?> assessment, ResultSets da, ResultSets sa)
    {
        // DA uploads moved to CertifiedPhotos once MsmeCertifications.PhotosPath is set (as the old page chose).
        var daStore = assessment.Text("PhotosPath").Length > 0 ? "CertifiedPhotos" : "Photos";
        string? DaFile(string folder, string file) =>
            file.Length == 0 ? null : SitePhotoPaths.ToApiUrl($"mobileapi/{daStore}/{zedId}/{type}/{folder}/{file}", zedId);

        var productPhotos = sa[11];
        // Set 11 has both kinds of product file (SaPhotos.PhotoType ProductPhotos / ProductDescriptionPhotos); each in its own list.
        static bool IsDescription(IDictionary<string, object?> ph) =>
            string.Equals(ph.Text("PhotoType").Trim(), "ProductDescriptionPhotos", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<Photo> PhotosOfProduct(IDictionary<string, object?> p) =>
            Photos(productPhotos.Where(ph => Same(ph, "ProductId", p, "Id") && !IsDescription(ph)), zedId);
        IReadOnlyList<Photo> DescriptionsOfProduct(IDictionary<string, object?> p) =>
            Photos(productPhotos.Where(ph => Same(ph, "ProductId", p, "Id") && IsDescription(ph)), zedId);

        // DA products with their uploads, then the products added during the site assessment.
        var products = da[1].Select(p =>
            {
                var description = p.Text("ProductDescriptionPhoto");
                var kind = description.Contains(".pdf", StringComparison.Ordinal) ? "pdf"
                    : description.Contains(".jpg", StringComparison.Ordinal) ? "image" : null;
                return new Product(
                    Str(p, "ProductName"), Str(p, "Exported"),
                    DaFile("BasicInfo", p.Text("ProductPhoto")),
                    kind is null ? null : DaFile("BasicInfo", description),
                    kind, p.Text("ProductDescOpenedTime").Length > 0,
                    PhotosOfProduct(p)) { Id = int.TryParse(p.Text("Id"), out var id) ? id : 0, DescriptionPhotos = DescriptionsOfProduct(p) };
            })
            .Concat(sa[9].Select(p => new Product(Str(p, "ProductName"), Str(p, "Exported"), null, null, null, false, PhotosOfProduct(p))
                { Id = int.TryParse(p.Text("Id"), out var id) ? id : 0, Source = "sa", DescriptionPhotos = DescriptionsOfProduct(p) }))
            .ToList();

        // 2026-12-21: the unit's own site exterior photos (MsmePhotos, ZED MSME app) for the desktop side of Basic information.
        var daSiteExterior = da[8].Where(p => p.Text("PhotoType") == "SiteExteriorPhotos" && p.Text("PhotoId").Length > 0)
            .Select(p => new Photo(Str(p, "Name"), DaFile("SiteExteriorPhotos", p.Text("PhotoId") + ".jpg"), Str(p, "CreatedDate"), null))
            .Where(p => p.Src is not null).ToList();

        var sections = Sections(da, req => new Requirement(
            Str(req, "RequirementCode"),
            new(),
            Options(da, req),
            da[7].Where(e => Same(e, "SectionCode", req, "SectionCode") && Same(e, "RequirementCode", req, "RequirementCode"))
                .Select(e => new Evidence(Str(e, "EvidenceName"), DaFile("Evidences", e.Text("EvidenceId") is { Length: > 0 } id ? id + ".pdf" : "")))
                .ToList(),
            Photos(sa[7].Where(ph => Same(ph, "RequirementId", req, "RequirementId")), zedId),
            Photos(sa[14].Where(ph => Same(ph, "RequirementId", req, "RequirementId")), zedId),
            null)
            {
                RequirementName = Str(req, "RequirementName"),
                RowId = long.TryParse(req.Text("Id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowId) ? rowId : null,
            });

        return new SiteAssessmentResponse(
            type, "assessment",
            Pick(msme[0].FirstOrDefault(), MsmeFields),
            Pick(msme[1].FirstOrDefault(), BasicInfoFields),
            Pick(assessment, AssessmentFields),
            products,
            da[2].Select(r => Pick(r, RawMaterialFields)).ToList(),
            Photos(sa[6], zedId),
            Photos(sa[13], zedId),
            sections,
            [],
            [])
        {
            DaSiteExterior = daSiteExterior,
            SaSiteExterior = Photos(sa[0], zedId),
        };
    }

    /// <summary>
    /// 2026-12-21 (Silver / Gold / site levels): what the staff site page adds from its own reads: the ZED SA app's site exterior
    /// photos (SaPhotos "Site Exterior Photo 1/2"), the site tour under the Admin's sections (an onsite assessment) and each
    /// requirement's checkpoints (texts and evidence names only).
    /// </summary>
    private async Task<SiteAssessmentResponse> AssessmentExtrasAsync(SiteAssessmentResponse response, string type, string zedId,
        IDictionary<string, object?> assessment, CancellationToken ct)
    {
        var log = HttpContext.RequestServices.GetRequiredService<ILogger<MsmeSiteAssessmentController>>();
        var moved = assessment.Text("PhotosPath").Length > 0;
        var appExterior = await AppSiteExteriorAsync(zedId, type, moved, log, ct);

        IReadOnlyList<SiteTourSections.Group>? groups = null;
        if (string.Equals(assessment.Text("ModeOfAssessment").Trim(), Remote.RemoteAssessmentController.OnsiteMode, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var settings = HttpContext.RequestServices.GetRequiredService<IPortalSettings>();
                groups = SiteTourSections.Groups(await SiteTourSections.UnitAsync(settings, db, zedId, type, ct),
                    response.SiteTourPhotos.Where(p => p.Id is not null).Select(p => (p.Id!.Value, p.Name)));
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
            {
                log.LogInformation("Site tour sections of {ZedId} {Level} not read ({Reason})", zedId, type, ex.GetType().Name);
            }
        }

        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, type, null, "dbo", log, ct);
        var byRequirement = checkpoints.GroupBy(c => c.RequirementId).ToDictionary(g => g.Key, g => g.ToList());
        return response with
        {
            SaSiteExterior = [.. response.SaSiteExterior, .. appExterior],
            SiteTourGroups = groups,
            Sections = response.Sections.Select(s => s with
            {
                Requirements = s.Requirements.Select(r => r.RowId is { } id && byRequirement.TryGetValue(id, out var list)
                    ? r with
                    {
                        Checkpoints = list.Select(c => new CheckpointItem(c.Id, c.OptionCode, c.Text,
                            c.Evidences.Select(e => new CheckpointEvidence(e.Id, e.Name, e.Mandatory)).ToList())).ToList(),
                    }
                    : r).ToList(),
            }).ToList(),
        };
    }

    /// <summary>The ZED SA app's site exterior photos (as the staff site page reads them: Staff.SiteReview.SiteReviewController).</summary>
    private async Task<IReadOnlyList<Photo>> AppSiteExteriorAsync(string zedId, string type, bool moved, ILogger log, CancellationToken ct)
    {
        try
        {
            var rows = await db.QuerySqlAsync<Staff.SiteReview.SiteReviewController.AppSitePhotoRow>(
                Staff.SiteReview.SiteReviewController.AppSitePhotosSql, new { ZedId = zedId, Certification = type }, ct);
            return rows.Where(r => !string.IsNullOrWhiteSpace(r.PhotoFileName))
                .Select(r => new Photo(r.Name,
                    SitePhotoPaths.ToApiUrl($"mobileapi/{(moved ? "SaCertifiedPhotos" : "SaPhotos")}/{zedId}/{type}/{r.PhotoFileName!.Trim()}.jpg", zedId),
                    Display(r.CreatedDate), null))
                .Where(p => p.Src is not null).ToList();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Site exterior photos of {ZedId} {Level} not readable", zedId, type);
            return [];
        }
    }

    /// <summary>Handholding milestone: tabs Basic Information, Site Tour, Parameters.</summary>
    private static SiteAssessmentResponse Milestone(string type, string zedId, ResultSets msme, IDictionary<string, object?> assessment, ResultSets da, ResultSets sa)
    {
        var bullets = sa[18];
        IReadOnlyList<string?> BulletsOf(IDictionary<string, object?> req, string reqType) =>
            bullets.Where(b => b.Text("ReqType") == reqType && Same(b, "RequirementId", req, "Id"))
                .Select(b => Str(b, "BulletPoints")).ToList();

        var sections = Sections(da, req => new Requirement(
            Str(req, "RequirementCode"),
            Pick(req, MilestoneRequirementFields),
            Options(da, req),
            [],
            Photos(sa[7].Where(ph => Same(ph, "RequirementId", req, "RequirementId")), zedId),
            [],
            new Bullets(BulletsOf(req, "BaselineDiagnostic"), BulletsOf(req, "HandholdingActionPlan"), BulletsOf(req, "TechnologyIntervention")))
            { RequirementName = Str(req, "RequirementName") });

        // Site exterior photos are listed per open meeting (one per milestone).
        var siteExterior = sa[1]
            .Select(m => new MilestonePhotos(Int(m, "NcCount"), MilestonePhotoRows(sa[0].Where(ph => Same(ph, "NcCount", m, "NcCount")), zedId)))
            .ToList();

        return new SiteAssessmentResponse(
            type, "milestone",
            Pick(msme[0].FirstOrDefault(), MsmeFields),
            Pick(msme[1].FirstOrDefault(), BasicInfoFields),
            Pick(assessment, ["AssessorRemarks"]),
            [],
            [],
            MilestonePhotoRows(sa[6], zedId),
            [],
            sections,
            siteExterior,
            sa[17].Select(r => Pick(r, ConsultancyBasicInfoFields)).ToList());
    }

    // ----- helpers -----

    /// <summary>Sections (DA set 3) with their requirements (set 4) in procedure order.</summary>
    private static List<Section> Sections(ResultSets da, Func<IDictionary<string, object?>, Requirement> requirement) =>
        da[3].Select(s => new Section(
                Str(s, "SectionCode"), Str(s, "SectionName"), Str(s, "iButton"), Str(s, "IsAssessmentExcempted"), Int(s, "NcCount"),
                da[4].Where(r => Same(r, "SectionCode", s, "SectionCode")).Select(requirement).ToList()))
            .ToList();

    /// <summary>Options (DA set 5) and sub-options (set 6) of a requirement.</summary>
    private static List<Option> Options(ResultSets da, IDictionary<string, object?> req) =>
        da[5].Where(o => Same(o, "SectionCode", req, "SectionCode") && Same(o, "RequirementCode", req, "RequirementCode"))
            .Select(o => new Option(
                Str(o, "OptionName"),
                da[6].Where(so => Same(so, "SectionCode", o, "SectionCode") && Same(so, "RequirementCode", o, "RequirementCode") && Same(so, "OptionCode", o, "OptionCode"))
                    .Select(so => Str(so, "SubOptionName")).ToList()))
            .ToList();

    /// <summary>
    /// Photo rows (name, src, CreatedDate, NcCount) with src (else Photo, as the staff site page reads them) turned into an
    /// authorised address; the row's id (its site tour section) and whether it is a PDF.
    /// </summary>
    private static List<Photo> Photos(IEnumerable<IDictionary<string, object?>> rows, string zedId) =>
        rows.Select(r =>
        {
            var file = r.Text("src") is { Length: > 0 } src ? src : r.Text("Photo");
            return new Photo(Str(r, "name"), SitePhotoPaths.ToApiUrl(file, zedId), Str(r, "CreatedDate"), Int(r, "NcCount"))
            {
                Id = long.TryParse(r.Text("Id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null,
                Pdf = string.Equals(r.Text("PhotoExtension").Trim().TrimStart('.'), "pdf", StringComparison.OrdinalIgnoreCase)
                    || file.Trim().EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
            };
        }).ToList();

    /// <summary>
    /// 2026-12-18 (handholding milestones only, as the staff milestone page): the photo's id (its site tour section) and where and
    /// when the consultant's app took it. Certification assessments keep sending no locations to the unit.
    /// </summary>
    private static List<Photo> MilestonePhotoRows(IEnumerable<IDictionary<string, object?>> rows, string zedId) =>
        rows.Select(r => new Photo(Str(r, "name"), SitePhotoPaths.ToApiUrl(r.Text("src"), zedId), Str(r, "CreatedDate"), Int(r, "NcCount"))
        {
            Id = long.TryParse(r.Text("Id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null,
            Latitude = Blank(Str(r, "Latitude")),
            Longitude = Blank(Str(r, "Longitude")),
            TakenAt = Blank(Str(r, "TimeStamp")) ?? Str(r, "CreatedDate"),
        }).ToList();

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// 2026-12-18: the unit's site tour sections of the Consultancy portal (its Admin → Site Tour Sections, read through main's
    /// read-only ZED_CONSULTANT connection, as the case study does) with the photos filed under each.
    /// </summary>
    private async Task<IReadOnlyList<Consultancy.Milestones.MilestoneReviewController.TourSection>> TourSectionsAsync(
        string zedId, string level, IReadOnlyList<Photo> photos, CancellationToken ct)
    {
        var services = HttpContext.RequestServices;
        if (Documents.SystemDatabases.Open(services, PortalSystem.Consultancy) is not { } consultancyDb) return [];
        try
        {
            var settings = new PortalSettings(consultancyDb, services.GetRequiredService<ILogger<PortalSettings>>());
            var sections = await SiteTourSections.UnitAsync(settings, consultancyDb, zedId, level, ct);
            var groups = SiteTourSections.Groups(sections, photos.Where(p => p.Id is not null).Select(p => (p.Id!.Value, p.Name)));
            return sections.Zip(groups, (s, g) => new Consultancy.Milestones.MilestoneReviewController.TourSection(
                s.Id, g.Number, s.Title, s.Hint, s.Min, s.Max, s.Levels, s.NicSectors, g.PhotoIds)).ToList();
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
        {
            services.GetRequiredService<ILogger<MsmeSiteAssessmentController>>()
                .LogInformation("Site tour sections of {ZedId} not read ({Reason})", zedId, ex.GetType().Name);
            return [];
        }
    }

    /// <summary>Exact match of two join columns (the old page's AngularJS filters).</summary>
    private static bool Same(IDictionary<string, object?> a, string columnA, IDictionary<string, object?> b, string columnB)
    {
        var x = a.Text(columnA);
        return x.Length > 0 && string.Equals(x, b.Text(columnB), StringComparison.Ordinal);
    }

    private static string? Str(IDictionary<string, object?> row, string column) =>
        row.TryGetValue(column, out var v) ? Display(v) : null;

    private static int? Int(IDictionary<string, object?> row, string column) =>
        int.TryParse(row.Text(column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Copies the listed columns (null when the procedure did not return them).</summary>
    private static Dictionary<string, object?> Pick(IDictionary<string, object?>? row, string[] fields) =>
        fields.ToDictionary(f => f, f => row is not null && row.TryGetValue(f, out var v) && v is not DBNull ? (v is DateTime ? Display(v) : v) : null);

    /// <summary>Text of a value; dates in the procedures' own display format.</summary>
    private static string? Display(object? value) => value switch
    {
        null or DBNull => null,
        DateTime d => d.ToString("MMMM dd, yyyy hh:mm tt", CultureInfo.InvariantCulture),
        // 2026-11-22: a legacy "HH:mm tt" time text ("17:29 PM") on the 12-hour clock.
        string s => global::Zed.Core.Data.LegacyClock.Fix(s),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
