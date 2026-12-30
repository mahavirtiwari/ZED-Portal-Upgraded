using System.Data.Common;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;
using Checkpoint = Zed.Core.Assessment.CheckpointAnswers.Checkpoint;
using Evidence = Zed.Core.Assessment.CheckpointAnswers.Evidence;
using Stage = Zed.Core.Assessment.CheckpointAnswers.Stage;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user on rule 59: "If anywhere in normal assessment or surveillance or handholding, if yes is selected, evidence
/// upload will be mandatory"): what a Yes needs at the final stage of a case.
/// <list type="bullet">
/// <item>Remote and onsite, certification and surveillance: a picture of every mandatory evidence of the checkpoint (mapped from the
/// site tour on the website, taken in the ZED SA app), or at least one picture when no evidence is listed for it; and at least one
/// remark. An optional evidence never holds a Yes back (rule 63), so a checkpoint with optional ones only needs no picture.</item>
/// <item>A desktop assessment that is the case's only step: at least one remark. The documents asked from the unit and those checked
/// at their source keep their own rules (<see cref="CheckpointAnswers.Check"/>, <see cref="SourceValidation"/>).</item>
/// <item>An NC round: the unit's reply is the evidence, and a remark.</item>
/// <item>Handholding: a photo of every mandatory evidence of the checkpoint, or one photo when no evidence is listed; an optional one
/// never holds a Yes back (rule 63). The remarks are as before.</item>
/// </list>
/// Only applications paid after the rule came in (migration 0315, V4Settings 'Evidence.YesRuleFrom'); the earlier ones, and the
/// desktop part of a case with a visit, have no <see cref="Checkpoint.YesNeeds"/> and go on as they were.
/// </summary>
public static class YesEvidenceRule
{
    public const string Key = "Evidence.YesRuleFrom";

    /// <summary>Additional pictures of one checkpoint, as the ZED SA app allows for a checkpoint without listed evidences.</summary>
    public const int MaxExtra = 5;

    /// <summary>What a Yes of one checkpoint needs.</summary>
    /// <param name="Remark">At least one remark.</param>
    /// <param name="Picture">A picture of every mandatory evidence, or at least one when no evidence is listed.</param>
    /// <param name="NcRound">The checkpoint is of an NC round: the unit's reply counts.</param>
    /// <param name="Pictures">The pictures linked to this checkpoint; in an NC round the unit's reply.</param>
    public sealed record Needs(bool Remark, bool Picture, bool NcRound = false, int Pictures = 0);

    /// <summary>1 when the unit's newest application of the level was paid after the rule came in (the unit's own database).</summary>
    public const string AppliesSql = """
        SELECT CASE WHEN (SELECT TRY_CONVERT(datetime, s.SettingValue, 126) FROM dbo.V4Settings s WHERE s.SettingKey = 'Evidence.YesRuleFrom')
            <= (SELECT TOP (1) c.CreatedDate FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification ORDER BY c.Id DESC)
            THEN 1 ELSE 0 END;
        """;

    /// <summary>
    /// The same for a handholding (ZED_CONSULTANT has a row per milestone): its first milestone decides, so a handholding begun
    /// before the rule stays as it was to its last milestone.
    /// </summary>
    public const string HandholdingAppliesSql = """
        SELECT CASE WHEN (SELECT TRY_CONVERT(datetime, s.SettingValue, 126) FROM dbo.V4Settings s WHERE s.SettingKey = 'Evidence.YesRuleFrom')
            <= (SELECT TOP (1) c.CreatedDate FROM dbo.MsmeCertifications c WHERE c.ZedId = @ZedId AND c.Certification = @Certification
                AND ISNULL(c.NcCount, 0) <= 1 ORDER BY c.Id DESC)
            THEN 1 ELSE 0 END;
        """;

    public static async Task<bool> AppliesAsync(ISqlExecutor db, string? zedId, string? level, ILogger log, CancellationToken ct, bool handholding = false)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(level)) return false;
        try
        {
            return (await db.QuerySqlAsync<int>(handholding ? HandholdingAppliesSql : AppliesSql, Args(zedId, level), ct)).FirstOrDefault() == 1;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Yes evidence rule of {ZedId} {Level} not read (is migration 0315 applied?): the earlier rules apply", zedId, level);
            return false;
        }
    }

    /// <summary>
    /// The pictures of each requirement row of the unit by checkpoint. First round: those linked to the requirement at the site
    /// (dbo.SaRequirementPhotos 'Evidence Photo', RequirementId = the row's Id). NC round: the unit's reply photos (RequirementId =
    /// the questionnaire's id, the round's NcCount). <c>Replied</c>: the unit's reply to the requirement is complete.
    /// </summary>
    public const string PicturesSql = """
        SELECT CAST(r.Id AS bigint) AS RequirementRowId, CAST(ISNULL(r.NcCount, 0) AS int) AS NcCount, p.OptionCode, CAST(COUNT(p.Id) AS int) AS Pictures,
            CAST(MAX(r.Replied) AS bit) AS Replied
        FROM (SELECT q.Id, q.RequirementId, q.NcCount,
                CASE WHEN q.NcCount > 0 AND EXISTS (SELECT 1 FROM dbo.MsmeEvidences e WHERE e.ZedId = q.ZedId AND e.SectionType = q.SectionType
                    AND e.RequirementId = q.RequirementId AND e.NcCount = q.NcCount AND e.SyncedDate IS NOT NULL) THEN 1 ELSE 0 END AS Replied
            FROM dbo.MsmeRequirements q WHERE q.ZedId = @ZedId AND q.SectionType = @Certification) r
        LEFT JOIN (
            SELECT Id, CAST(RequirementId AS bigint) AS RowId, CAST(NULL AS int) AS MasterId, 0 AS NcCount, NULLIF(LTRIM(RTRIM(OptionCode)), '') AS OptionCode
            FROM dbo.SaRequirementPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'Evidence Photo' AND ISNULL(NcCount, 0) = 0
            UNION ALL
            SELECT Id, NULL, RequirementId, NcCount, NULLIF(LTRIM(RTRIM(OptionCode)), '')
            FROM dbo.SaRequirementPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'EvidencePhotos' AND NcCount > 0
            UNION ALL
            SELECT Id, NULL, RequirementId, NcCount, NULLIF(LTRIM(RTRIM(OptionCode)), '')
            FROM dbo.MsmePhotos WHERE ZedId = @ZedId AND Certification = @Certification AND PhotoType = 'EvidencePhotos' AND NcCount > 0
        ) p ON (p.RowId = r.Id AND ISNULL(r.NcCount, 0) = 0) OR (p.MasterId = r.RequirementId AND p.NcCount = r.NcCount)
        GROUP BY r.Id, ISNULL(r.NcCount, 0), p.OptionCode;
        """;

    public sealed class PictureRow
    {
        public long RequirementRowId { get; init; }
        public int NcCount { get; init; }
        public string? OptionCode { get; init; }
        public int Pictures { get; init; }
        public bool Replied { get; init; }
    }

    /// <summary>
    /// The checkpoints of a site assessment (remote, onsite, their NC rounds) with what a Yes needs, for a case under the rule; the
    /// evidences of the whole requirement are put on their best-matching checkpoint, as the ZED SA app shows them
    /// (<see cref="EvidenceCheckpointMatch"/>). A case paid earlier is returned as it is. Call it before
    /// <see cref="SiteEvidenceChecks.MarkCapturedAsync"/>, which marks the evidences that have pictures.
    /// </summary>
    public static async Task<IReadOnlyList<Checkpoint>> MarkSiteAsync(ISqlExecutor db, string zedId, string level, IReadOnlyList<Checkpoint> checkpoints,
        ILogger log, CancellationToken ct)
    {
        if (checkpoints.Count == 0 || !await AppliesAsync(db, zedId, level, log, ct)) return checkpoints;
        var pictures = await db.QuerySqlAsync<PictureRow>(PicturesSql, Args(zedId, level), ct);
        var placed = Place(checkpoints, await CheckpointAnswers.LoadUntiedEvidencesAsync(db, zedId, level, "dbo", log, ct));
        return placed.Select(c => c with { YesNeeds = SiteNeeds(c, pictures) }).ToList();
    }

    private static Needs SiteNeeds(Checkpoint c, IReadOnlyList<PictureRow> pictures)
    {
        var mine = pictures.Where(p => p.RequirementRowId == c.RequirementId).ToList();
        var own = mine.Where(p => p.OptionCode == c.OptionCode).Sum(p => p.Pictures);
        if (mine.Count == 0 || mine[0].NcCount == 0) return new Needs(true, true, false, own);
        // A reply of an older app is of the whole requirement (photos without a checkpoint, or its document).
        var whole = mine.Where(p => p.OptionCode is null).Sum(p => p.Pictures);
        return new Needs(true, true, true, own > 0 ? own : whole > 0 ? whole : mine.Any(p => p.Replied) ? 1 : 0);
    }

    /// <summary>The desktop checkpoints of a case whose only step is the desktop assessment (<paramref name="only"/>): a Yes needs a remark.</summary>
    public static async Task<IReadOnlyList<Checkpoint>> MarkDesktopAsync(ISqlExecutor db, string zedId, string level, IReadOnlyList<Checkpoint> checkpoints,
        bool only, ILogger log, CancellationToken ct) =>
        checkpoints.Count == 0 || !only || !await AppliesAsync(db, zedId, level, log, ct) ? checkpoints
            : checkpoints.Select(c => c with { YesNeeds = new Needs(true, false) }).ToList();

    /// <summary>
    /// The checkpoints of a handholding milestone with what a Yes needs (rule 63: its mandatory evidences; its remarks stay as they
    /// were), the evidences of the whole requirement on their best-matching checkpoint, as the ZED Consultant app shows them.
    /// </summary>
    public static async Task<IReadOnlyList<Checkpoint>> MarkHandholdingAsync(ISqlExecutor db, string zedId, string level, IReadOnlyList<Checkpoint> checkpoints,
        ILogger log, CancellationToken ct)
    {
        if (checkpoints.Count == 0 || !await AppliesAsync(db, zedId, level, log, ct, handholding: true)) return checkpoints;
        var placed = Place(checkpoints, await CheckpointAnswers.LoadUntiedEvidencesAsync(db, zedId, level, HandholdingCheckpoints.Master, log, ct));
        return placed.Select(c => c with { YesNeeds = new Needs(false, true) }).ToList();
    }

    /// <summary>
    /// Rule 63: <c>OptionalMissing</c> on the first round's documents that are optional and were not sent, which the pages leave out
    /// once nothing can be added; an application paid before the rule stays as it was.
    /// </summary>
    /// <param name="rows">The page's rows, in the order of <paramref name="source"/> (SP_ASSESSMENT_DA_DETAILS' evidences).</param>
    public static async Task MarkOptionalMissingAsync(ISqlExecutor db, string zedId, string level, IReadOnlyList<IDictionary<string, object?>> source,
        IReadOnlyList<Dictionary<string, object?>> rows, ILogger log, CancellationToken ct)
    {
        static bool Mandatory(object? v) => v is not (null or DBNull) && Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)?.Trim() is "True" or "true" or "1";
        var missing = Enumerable.Range(0, Math.Min(source.Count, rows.Count))
            .Where(i => source[i].ContainsKey("EvidenceType") && !Mandatory(source[i]["EvidenceType"]) && source[i].Text("SyncedDate").Length == 0
                && source[i].Text("NcCount") is "" or "0").ToList();
        if (missing.Count == 0 || !await AppliesAsync(db, zedId, level, log, ct)) return;
        foreach (var i in missing) rows[i]["OptionalMissing"] = true;
    }

    /// <summary>Rule 63: evidences are listed and none of them is mandatory, so a Yes needs no picture.</summary>
    public static bool OptionalOnly(IReadOnlyCollection<Evidence> evidences) => evidences.Count > 0 && evidences.All(e => !e.Mandatory);

    /// <summary>
    /// Rule 63: a handholding requirement whose Yes needs no photo: only optional evidences are listed, for each checkpoint
    /// answered now (<paramref name="answered"/>), or for the requirement itself when it has no checkpoints.
    /// </summary>
    /// <param name="requirementRowId">The plan row (milestone 1's MsmeRequirements.Id).</param>
    public static async Task<bool> HandholdingPhotoFreeAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, IReadOnlyCollection<long> answered,
        ILogger log, CancellationToken ct)
    {
        if (!await AppliesAsync(db, zedId, level, log, ct, handholding: true)) return false;
        var untied = (await CheckpointAnswers.LoadUntiedEvidencesAsync(db, zedId, level, HandholdingCheckpoints.Master, log, ct))
            .Where(e => e.RequirementRowId == requirementRowId).ToList();
        var checkpoints = await CheckpointAnswers.LoadAsync(db, zedId, level, requirementRowId, HandholdingCheckpoints.Master, log, ct);
        if (checkpoints.Count == 0) return untied.Count > 0 && untied.All(e => !e.Mandatory);
        var asked = Place(checkpoints, untied).Where(c => answered.Contains(c.Id)).ToList();
        return asked.Count > 0 && asked.All(c => OptionalOnly(c.Evidences));
    }

    /// <summary>The evidences of the whole requirement on the checkpoint whose wording matches them best.</summary>
    public static IReadOnlyList<Checkpoint> Place(IReadOnlyList<Checkpoint> checkpoints, IReadOnlyList<CheckpointAnswers.EvidenceRow> untied)
    {
        if (untied.Count == 0) return checkpoints;
        var added = new Dictionary<long, List<Evidence>>();
        foreach (var group in checkpoints.GroupBy(c => c.RequirementId))
        {
            var mine = group.ToList();
            var loose = untied.Where(e => e.RequirementRowId == group.Key).ToList();
            var codes = EvidenceCheckpointMatch.Assign(mine.Select(c => (c.OptionCode, (string?)c.Text)).ToList(), loose.Select(e => e.EvidenceName).ToList());
            for (var i = 0; i < loose.Count; i++)
            {
                var c = mine.First(x => x.OptionCode == codes[i]);
                if (!added.TryGetValue(c.Id, out var list)) added[c.Id] = list = [];
                list.Add(new Evidence(loose[i].Id, loose[i].EvidenceName?.Trim() ?? "", loose[i].Mandatory, loose[i].Uploaded, CheckpointAnswers.Normalise(loose[i].IsVerified)));
            }
        }
        return checkpoints.Select(c => added.TryGetValue(c.Id, out var list) ? c with { Evidences = [.. c.Evidences, .. list] } : c).ToList();
    }

    /// <summary>
    /// Why a checkpoint cannot be Yes under the rule, after the older checks; null when nothing is missing (or the case is not under it).
    /// </summary>
    /// <param name="hasPhoto">Handholding: the requirement has a photo.</param>
    /// <param name="captured">The evidences photographed in the ZED SA app with this save.</param>
    /// <param name="photoIds">The photos an app sends for this checkpoint; null when it does not tell.</param>
    public static string? Problem(Checkpoint c, Stage stage, string? remarks, bool hasPhoto, IReadOnlySet<long>? captured,
        IReadOnlyList<string>? photoIds = null)
    {
        if (c.YesNeeds is not { } needs) return null;
        if (needs.Picture && stage == Stage.Site)
        {
            bool Has(Evidence e) => e.Captured || captured?.Contains(e.Id) == true;
            if (needs.NcRound)
            {
                if (needs.Pictures == 0) return "Yes needs the unit's evidence for this NC; it has not sent any.";
            }
            else if (c.Evidences.FirstOrDefault(e => e.Mandatory && !Has(e)) is { } missing)
                return $"Yes needs a picture of \"{missing.Name}\".";
            else if (c.Evidences.Count == 0 && needs.Pictures == 0 && photoIds is not { Count: > 0 })
                return "Yes needs at least one picture.";
        }
        else if (needs.Picture && stage != Stage.Desktop)
        {
            // Rule 63: handholding evidence by evidence (HandholdingPhotos.Mark); the optional ones never hold a Yes back.
            if (c.Evidences.FirstOrDefault(e => e.Mandatory && !e.Captured) is { } missing)
                return missing.Name.Length > 0 ? $"Yes needs a picture of \"{missing.Name}\"." : "Yes needs a picture of its mandatory evidence.";
            if (c.Evidences.Count == 0 && (!hasPhoto || photoIds is { Count: 0 }))
                return "Yes needs evidence; please add a photo of it to this requirement first.";
        }
        if (!needs.Remark) return null;
        var points = RequirementRemarks.Points(remarks);
        if (points.Count == 0) return "Yes needs at least one remark.";
        return points.Any(p => p.Length > RequirementRemarks.MaxPoint) ? $"one remark can be up to {RequirementRemarks.MaxPoint} characters." : null;
    }

    /// <summary>
    /// Before a final submit: the checkpoints of <paramref name="checkpoints"/> answered Yes that miss their evidence or remark
    /// (a picture changed after the answer). Null when none.
    /// </summary>
    /// <param name="label">"1.2" of a requirement row.</param>
    public static string? SubmitProblem(IEnumerable<Checkpoint> checkpoints, Stage stage, Func<long, string> label)
    {
        var open = checkpoints.Where(c => !c.Settled && c.YesNeeds is not null
                && (stage == Stage.Desktop ? c.Desktop : c.Site) is { Value: CheckpointAnswers.Yes } a && Problem(c, stage, a.Remarks, false, null) is not null)
            .Select(c => $"{label(c.RequirementId)}.{c.OptionCode}").ToList();
        return open.Count == 0 ? null
            : $"These checkpoints are Yes without their evidence or remark: {string.Join(", ", open.Take(10))}{(open.Count > 10 ? ", …" : "")}. Please complete them before the final submit.";
    }

    /// <summary>A Yes on a requirement without checkpoints: its remark and, at the site, a picture (or the unit's reply); null when it may be saved.</summary>
    public static string? RequirementProblem(string? conformance, string? remarks, bool needsPicture, int pictures) =>
        CheckpointAnswers.Normalise(conformance) != CheckpointAnswers.Yes ? null
        : needsPicture && pictures == 0 ? "Yes needs at least one picture as evidence."
        : RequirementRemarks.Points(remarks).Count == 0 ? "Yes needs at least one remark." : null;

    /// <summary>The pictures of a requirement without checkpoints: linked at the site, or the unit's reply in an NC round.</summary>
    public const string RequirementPicturesSql = """
        SELECT (SELECT COUNT(*) FROM dbo.SaRequirementPhotos p WHERE p.ZedId = r.ZedId AND p.Certification = r.SectionType
                AND ((p.PhotoType = 'Evidence Photo' AND ISNULL(r.NcCount, 0) = 0 AND p.RequirementId = r.Id)
                  OR (p.PhotoType = 'EvidencePhotos' AND r.NcCount > 0 AND p.NcCount = r.NcCount AND p.RequirementId = r.RequirementId)))
             + (SELECT COUNT(*) FROM dbo.SaPhotos p WHERE p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.PhotoType = 'Evidence Photo'
                AND ISNULL(r.NcCount, 0) = 0 AND ISNULL(p.NcCount, 0) = 0 AND p.RequirementId = r.RequirementId)
             + (SELECT COUNT(*) FROM dbo.MsmePhotos p WHERE p.ZedId = r.ZedId AND p.Certification = r.SectionType AND p.PhotoType = 'EvidencePhotos'
                AND r.NcCount > 0 AND p.NcCount = r.NcCount AND p.RequirementId = r.RequirementId)
             + (SELECT COUNT(*) FROM dbo.MsmeEvidences e WHERE e.ZedId = r.ZedId AND e.SectionType = r.SectionType AND e.RequirementId = r.RequirementId
                AND r.NcCount > 0 AND e.NcCount = r.NcCount AND e.SyncedDate IS NOT NULL)
        FROM dbo.MsmeRequirements r WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification;
        """;

    /// <summary>1 when evidences are listed for a requirement of the first round and none of them is mandatory.</summary>
    public const string OptionalOnlySql = """
        SELECT CASE WHEN COUNT(e.Id) > 0 AND MAX(CAST(ISNULL(e.EvidenceType, 0) AS int)) = 0 THEN 1 ELSE 0 END
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeEvidences e ON e.ZedId = r.ZedId AND e.SectionType = r.SectionType AND e.RequirementId = r.RequirementId
            AND ISNULL(e.NcCount, 0) = 0 AND NULLIF(LTRIM(RTRIM(e.EvidenceName)), '') IS NOT NULL
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = 0;
        """;

    public static async Task<int> RequirementPicturesAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, CancellationToken ct) =>
        (await db.QuerySqlAsync<int>(RequirementPicturesSql, new { Id = requirementRowId, ZedId = Ansi(zedId), Certification = Ansi(level) }, ct)).FirstOrDefault();

    /// <summary>What a Yes of a requirement without checkpoints still misses (<paramref name="sent"/>: the photos an app sends with it).</summary>
    public static async Task<string?> RequirementProblemAsync(ISqlExecutor db, string zedId, string level, long requirementRowId, string? conformance, string? remarks,
        int sent, CancellationToken ct)
    {
        if (CheckpointAnswers.Normalise(conformance) != CheckpointAnswers.Yes) return null;
        var pictures = sent > 0 ? sent : await RequirementPicturesAsync(db, zedId, level, requirementRowId, ct);
        var optionalOnly = pictures == 0
            && (await db.QuerySqlAsync<int>(OptionalOnlySql, new { Id = requirementRowId, ZedId = Ansi(zedId), Certification = Ansi(level) }, ct)).FirstOrDefault() == 1;
        return RequirementProblem(conformance, remarks, !optionalOnly, pictures);
    }

    internal static object Args(string zedId, string level) => new { ZedId = Ansi(zedId.Trim()), Certification = Ansi(level.Trim()) };

    internal static Dapper.DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
