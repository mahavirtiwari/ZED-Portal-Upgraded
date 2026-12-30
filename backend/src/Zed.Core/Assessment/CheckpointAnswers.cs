using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// Yes / Partial / No for each checkpoint of a requirement (V4, migration 0039). A unit's checkpoints are its rows of
/// dbo.MsmeOptions (copied from the questionnaire at payment); the Admin's actions needed (dbo.Options.ActionsNeeded) and the
/// evidence of each checkpoint (dbo.Evidences.OptionCode, migration 0034) are the unit's copies made when the level was paid
/// (MsmeOptions.PaidActionsNeeded, MsmeEvidences.PaidOptionCode; migration 0253), the questionnaire's only without a copy.
/// The desktop assessor, the site assessor (remote assessment page, and the SA app's SubmitParameter) and the handholding
/// consultant answer; the requirement's legacy conformance
/// is then Yes when every checkpoint is Yes, otherwise No (a Partial is not conforming). A requirement without checkpoint
/// rows, or a database before 0039, keeps the old Yes / No conformance.
/// </summary>
public static class CheckpointAnswers
{
    public const string Yes = "Yes";
    public const string Partial = "Partial";
    public const string No = "No";
    public const int MaxRemarks = 1000;
    public const int MaxRequirementRemarks = 2000;

    public enum Stage { Desktop, Site, Baseline, Review1, Review2 }

    /// <summary>An evidence of the checkpoint: <c>Uploaded</c> the unit sent its file, <c>Verified</c> the assessor's Yes / No.</summary>
    public sealed record Evidence(long Id, string Name, bool Mandatory, bool Uploaded, string? Verified)
    {
        /// <summary>
        /// 2026-12-30 (rule 58): the site assessor photographed it in the ZED SA app, so at the site it counts for Yes on the web too,
        /// as in the app (<see cref="Check"/>). Set by <see cref="SiteEvidenceChecks.MarkCapturedAsync"/> only.
        /// </summary>
        public bool Captured { get; init; }

        /// <summary>2026-12-30 (rule 59): the ids of those pictures (dbo.SaRequirementPhotos.PhotoId), for the website's card.</summary>
        public IReadOnlyList<string>? PhotoIds { get; init; }

        /// <summary>
        /// 2026-12-07 (migration 0132, the product owner: "apply this for only desktop"): the Admin does not ask it from the unit in
        /// the ZED MSME app (Ask in MSME app unticked), so it is never uploaded. Set only by the desktop assessor's pages
        /// (<see cref="LoadAsync"/> with the level's <see cref="EvidenceAsk.Hidden"/>); the desktop Yes does not wait for it.
        /// </summary>
        public bool NotAsked { get; init; }

        /// <summary>
        /// 2026-12-30 (rules 51 and 52, <see cref="SourceValidation"/>): a "Validation required" document the desktop assessor checks
        /// at its source before a Yes, sent by the unit or not, and whether that is done. Set by <see cref="SourceValidation.Mark"/> only.
        /// </summary>
        public bool NeedsSource { get; init; }
        public bool SourceGiven { get; init; }
    }

    public sealed record Answer(string Value, IReadOnlyList<string> Actions, string? Remarks);

    /// <param name="Id">MsmeOptions.Id.</param>
    /// <param name="RequirementId">MsmeRequirements.Id of the unit's requirement row.</param>
    public sealed record Checkpoint(
        long Id, long RequirementId, string OptionCode, string Text, IReadOnlyList<string> Actions, IReadOnlyList<Evidence> Evidences,
        Answer? Desktop, Answer? Site, Answer? Baseline, string? Review1, string? Review2)
    {
        /// <summary>
        /// 2026-12-04 (migration 0133): the site assessor's own answer in the ZED SA app, set by the onsite review on the web
        /// (<see cref="SiteAppAnswers"/>): an app Partial / No cannot be made Yes there. Null elsewhere and without an app answer.
        /// </summary>
        public string? SiteApp { get; init; }
        /// <summary>2026-12-04: the row's version (<see cref="AnswerVersions"/>): the web page sends it back with an answer.</summary>
        public string? Version { get; init; }
        /// <summary>
        /// 2026-12-15 (migration 0181): the actionable items (the baseline's actions) completed at progress review 1 / 2; the others
        /// were Pending. Set by the milestone page only (<see cref="HandholdingCheckpoints.LoadReviewDoneAsync"/>); null elsewhere.
        /// </summary>
        public IReadOnlyList<string>? Review1Done { get; init; }
        public IReadOnlyList<string>? Review2Done { get; init; }
        /// <summary>
        /// 2026-12-16 (ZEDM000041 Bronze: "NC 1 · 0 of 2 closed", requirement 2.2 Pending with its only NC checkpoint answered Yes):
        /// in a site NC round, a checkpoint the round did not raise (the answer before the round was Yes, or none) is not asked
        /// again and counts as Yes. Set by <see cref="MarkNcRaisedAsync"/> only; false elsewhere.
        /// </summary>
        public bool Settled { get; init; }
        /// <summary>
        /// 2026-12-30 (rule 59, migration 0315): what a Yes needs at the final stage of a case paid since (<see cref="YesEvidenceRule"/>);
        /// null for an earlier case and at a stage that is not the final one.
        /// </summary>
        public YesEvidenceRule.Needs? YesNeeds { get; init; }
    }

    /// <param name="Version">2026-12-04: the checkpoint's version the web page shows (<see cref="AnswerVersions"/>); null (the apps) = not checked.</param>
    public sealed record AnswerRequest(long Id, string? Answer, List<string>? Actions, string? Remarks, string? Version = null)
    {
        /// <summary>
        /// 2026-12-30 (rule 59): the photos the ZED SA or Consultant app took for this checkpoint; null when not told (the website,
        /// whose pictures are linked before the answer, and older apps).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<string>? PhotoIds { get; init; }
    }

    /// <param name="Remarks">The requirement's remarks for the unit; when empty and not conforming, the answers are summarised.</param>
    /// <param name="Version">2026-12-04: the requirement row's version the web page shows; null = not checked.</param>
    public sealed record SaveRequest(List<AnswerRequest>? Answers, string? Remarks, string? Version = null);

    /// <summary>What a valid save writes: each checkpoint's answer, the requirement's conformance and its remarks.</summary>
    public sealed record Decision(IReadOnlyList<(Checkpoint Checkpoint, Answer Answer)> Answers, string Conformance, string? Remarks);

    // ------------------------------------------------------------------ read

    /// <summary>The unit's requirement rows with their checkpoints: those of the same round (NcCount), else the first copy.</summary>
    internal static string Rows(string select, string table, string join) => $"""
        WITH R AS (
            SELECT CAST(r.Id AS bigint) AS RequirementRowId, LTRIM(RTRIM(r.SectionCode)) AS Sc, LTRIM(RTRIM(r.RequirementCode)) AS Rc, ISNULL(r.NcCount, 0) AS Nc
            FROM dbo.MsmeRequirements r
            WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND (@RequirementId IS NULL OR r.Id = @RequirementId)
        ), X AS (
            SELECT x.*, LTRIM(RTRIM(x.SectionCode)) AS Sc, LTRIM(RTRIM(x.RequirementCode)) AS Rc, ISNULL(x.NcCount, 0) AS Nc
            FROM dbo.{table} x WHERE x.ZedId = @ZedId AND x.SectionType = @Certification
        )
        SELECT R.RequirementRowId, {select}
        FROM R JOIN X ON X.Sc = R.Sc AND X.Rc = R.Rc
            AND X.Nc = CASE WHEN EXISTS (SELECT 1 FROM X y WHERE y.Sc = R.Sc AND y.Rc = R.Rc AND y.Nc = R.Nc) THEN R.Nc ELSE 0 END
        {join}
        """;

    /// <param name="master">The questionnaire's schema: "dbo" (main, surveillance) or "ZED_CONSULTANT.dbo" (handholding).</param>
    /// <remarks>
    /// The questionnaire's checkpoint is looked for within the unit's requirement only, by id and text first (2026-11-08):
    /// surveillance copies a unit's rows from main with main's ids, which are not the ids of surveillance's own questionnaire,
    /// and the Admin's edits renumber and re-create rows on both. An id that points into another requirement is never used.
    /// </remarks>
    public static string CheckpointSql(string master) => Rows(
        "CAST(X.Id AS bigint) AS Id, LTRIM(RTRIM(X.OptionCode)) AS OptionCode, X.OptionName, COALESCE(p.PaidActionsNeeded, m.ActionsNeeded) AS ActionsNeeded, " +
        "X.DaAnswer, X.DaActions, X.DaRemarks, X.SaAnswer, X.SaActions, X.SaRemarks, X.HhAnswer, X.HhActions, X.HhRemarks, X.HhReview1, X.HhReview2, " +
        AnswerVersions.Hash(AnswerVersions.Kind.Checkpoint, "X") + " AS Version",
        "MsmeOptions",
        $"""
        {PaidActionsApply("dbo")}
        OUTER APPLY (SELECT TOP 1 o.ActionsNeeded FROM {master}.Options o
            WHERE o.SectionType = X.SectionType AND LTRIM(RTRIM(o.SectionCode)) = X.Sc AND LTRIM(RTRIM(o.RequirementCode)) = X.Rc
              AND (o.Id = X.OptionId OR o.OptionName = X.OptionName OR LTRIM(RTRIM(o.OptionCode)) = LTRIM(RTRIM(X.OptionCode)))
            ORDER BY CASE WHEN o.Id = X.OptionId AND o.OptionName = X.OptionName THEN 0 WHEN o.OptionName = X.OptionName THEN 1
                          WHEN o.Id = X.OptionId THEN 2 ELSE 3 END) m
        ORDER BY R.RequirementRowId, TRY_CAST(X.OptionCode AS int), X.OptionCode;
        """);

    /// <summary>
    /// 2026-12-19 (migration 0253, the user: "Whatever I am adding in between will not be applicable for the application paid. It
    /// will be applicable to the new ones"): the checkpoint's actions needed as the Admin had them when the level was paid, the
    /// unit's own copy (MsmeOptions.PaidActionsNeeded, '' = none). A row an NC round copied later has none of its own: the same
    /// checkpoint's copy of the unit's earlier row is used. Alias <c>p</c>; X is the unit's row (X.Sc, X.Rc as in <see cref="Rows"/>).
    /// No copy (a row of a database before 0253): the questionnaire's now.
    /// </summary>
    /// <param name="schema">The schema of the unit's rows: "dbo", or e.g. "ZED_SURVEILLANCE.dbo".</param>
    public static string PaidActionsApply(string schema) => $"""
        OUTER APPLY (SELECT TOP 1 c.PaidActionsNeeded FROM {schema}.MsmeOptions c
            WHERE c.ZedId = X.ZedId AND c.SectionType = X.SectionType AND LTRIM(RTRIM(c.SectionCode)) = X.Sc AND LTRIM(RTRIM(c.RequirementCode)) = X.Rc
              AND LTRIM(RTRIM(c.OptionCode)) = LTRIM(RTRIM(X.OptionCode)) AND c.PaidActionsNeeded IS NOT NULL
            ORDER BY CASE WHEN c.Id = X.Id THEN 0 ELSE 1 END, ISNULL(c.NcCount, 0), c.Id) p
        """;

    /// <summary>
    /// 2026-12-19 (migration 0253): the checkpoint an evidence belongs to as the Admin had it when the level was paid, the unit's
    /// copy (MsmeEvidences.PaidOptionCode, '' = of the whole requirement), else the questionnaire's now (<c>m.OptionCode</c>).
    /// </summary>
    public const string EvidenceCheckpoint = "COALESCE(X.PaidOptionCode, m.OptionCode)";

    /// <summary>
    /// The unit's evidences that belong to a checkpoint. The Admin's edit renumbers the questionnaire's evidences, and
    /// surveillance's copies carry main's ids (the second surveillance id + 100), so an evidence is looked for within its
    /// requirement: id and name, then number and name, then id, then name.
    /// </summary>
    public static string EvidenceSql(string master) => Rows(
        $"CAST(X.Id AS bigint) AS Id, LTRIM(RTRIM({EvidenceCheckpoint})) AS OptionCode, X.Sc AS SectionCode, X.Rc AS RequirementCode, X.EvidenceName, CAST(ISNULL(X.EvidenceType, 0) AS bit) AS Mandatory, " +
        "CAST(CASE WHEN X.SyncedDate IS NULL THEN 0 ELSE 1 END AS bit) AS Uploaded, X.IsVerified",
        "MsmeEvidences",
        $"""
        OUTER APPLY (SELECT TOP 1 e.OptionCode FROM {master}.Evidences e
            WHERE X.PaidOptionCode IS NULL AND e.SectionType = X.SectionType AND LTRIM(RTRIM(e.SectionCode)) = X.Sc AND LTRIM(RTRIM(e.RequirementCode)) = X.Rc
              AND (e.Id = X.EvidenceId OR e.EvidenceName = X.EvidenceName)
            ORDER BY CASE WHEN e.Id = X.EvidenceId AND e.EvidenceName = X.EvidenceName THEN 0
                          WHEN e.EvidenceCode = X.EvidenceCode AND e.EvidenceName = X.EvidenceName THEN 1
                          WHEN e.Id = X.EvidenceId THEN 2 ELSE 3 END) m
        WHERE NULLIF(LTRIM(RTRIM({EvidenceCheckpoint})), '') IS NOT NULL
        ORDER BY R.RequirementRowId, TRY_CAST(X.EvidenceCode AS int);
        """);

    public sealed class CheckpointRow
    {
        public long RequirementRowId { get; init; }
        public long Id { get; init; }
        public string? OptionCode { get; init; }
        public string? OptionName { get; init; }
        public string? ActionsNeeded { get; init; }
        public string? DaAnswer { get; init; }
        public string? DaActions { get; init; }
        public string? DaRemarks { get; init; }
        public string? SaAnswer { get; init; }
        public string? SaActions { get; init; }
        public string? SaRemarks { get; init; }
        public string? HhAnswer { get; init; }
        public string? HhActions { get; init; }
        public string? HhRemarks { get; init; }
        public string? HhReview1 { get; init; }
        public string? HhReview2 { get; init; }
        public string? Version { get; init; }
    }

    /// <summary>
    /// 2026-12-14: the unit's evidences of a whole requirement (no checkpoint in the questionnaire), for the field apps, which
    /// show each on its best-matching checkpoint (<see cref="EvidenceCheckpointMatch"/>).
    /// </summary>
    public static string UntiedEvidenceSql(string master) => Rows(
        "CAST(X.Id AS bigint) AS Id, CAST(NULL AS varchar(10)) AS OptionCode, X.Sc AS SectionCode, X.Rc AS RequirementCode, X.EvidenceName, " +
        "CAST(ISNULL(X.EvidenceType, 0) AS bit) AS Mandatory, CAST(CASE WHEN X.SyncedDate IS NULL THEN 0 ELSE 1 END AS bit) AS Uploaded, X.IsVerified",
        "MsmeEvidences",
        $"""
        OUTER APPLY (SELECT TOP 1 e.OptionCode FROM {master}.Evidences e
            WHERE X.PaidOptionCode IS NULL AND e.SectionType = X.SectionType AND LTRIM(RTRIM(e.SectionCode)) = X.Sc AND LTRIM(RTRIM(e.RequirementCode)) = X.Rc
              AND (e.Id = X.EvidenceId OR e.EvidenceName = X.EvidenceName)
            ORDER BY CASE WHEN e.Id = X.EvidenceId AND e.EvidenceName = X.EvidenceName THEN 0
                          WHEN e.EvidenceCode = X.EvidenceCode AND e.EvidenceName = X.EvidenceName THEN 1
                          WHEN e.Id = X.EvidenceId THEN 2 ELSE 3 END) m
        WHERE NULLIF(LTRIM(RTRIM({EvidenceCheckpoint})), '') IS NULL AND NULLIF(LTRIM(RTRIM(X.EvidenceName)), '') IS NOT NULL
        ORDER BY R.RequirementRowId, TRY_CAST(X.EvidenceCode AS int), X.Id;
        """);

    /// <summary>The unit's evidences of a whole requirement (<see cref="UntiedEvidenceSql"/>); empty when not readable.</summary>
    public static async Task<IReadOnlyList<EvidenceRow>> LoadUntiedEvidencesAsync(ISqlExecutor db, string zedId, string level, string master, ILogger log, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<EvidenceRow>(UntiedEvidenceSql(master), new { ZedId = Ansi(zedId), Certification = Ansi(level), RequirementId = (long?)null }, ct);
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log.LogWarning(ex, "Untied evidences of {ZedId} {Level} not read", zedId, level);
            return [];
        }
    }

    public sealed class EvidenceRow
    {
        public long RequirementRowId { get; init; }
        public long Id { get; init; }
        public string? OptionCode { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? EvidenceName { get; init; }
        public bool Mandatory { get; init; }
        public bool Uploaded { get; init; }
        public string? IsVerified { get; init; }
    }

    /// <summary>
    /// The checkpoints of the unit's requirement rows (one row when <paramref name="requirementId"/> is given). Empty before
    /// migration 0039 (or 0034): the pages then keep the old Yes / No conformance.
    /// </summary>
    /// <param name="notAsked">2026-12-07: the desktop assessor's pages only: the level's evidences not asked in the ZED MSME app
    /// (marked <see cref="Evidence.NotAsked"/>).</param>
    public static async Task<IReadOnlyList<Checkpoint>> LoadAsync(ISqlExecutor db, string zedId, string level, long? requirementId, string master,
        ILogger log, CancellationToken ct, EvidenceAsk.Hidden? notAsked = null)
    {
        var args = new { ZedId = Ansi(zedId), Certification = Ansi(level), RequirementId = requirementId };
        try
        {
            var rows = await db.QuerySqlAsync<CheckpointRow>(CheckpointSql(master), args, ct);
            if (rows.Count == 0) return [];
            var evidences = await db.QuerySqlAsync<EvidenceRow>(EvidenceSql(master), args, ct);
            return rows.Select(r => ToCheckpoint(r, evidences, notAsked ?? EvidenceAsk.Hidden.None)).ToList();
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            // DataException / InvalidCast: a column Dapper could not map (2026-11-07: a mapping error no longer fails the page).
            log.LogWarning(ex, "Checkpoint answers of {ZedId} {Level} not read (are migrations 0034 and 0039 applied?); the requirement conformance is used",
                zedId, level);
            return [];
        }
    }

    private static Checkpoint ToCheckpoint(CheckpointRow r, IReadOnlyList<EvidenceRow> evidences, EvidenceAsk.Hidden notAsked)
    {
        var code = r.OptionCode?.Trim() ?? "";
        return new Checkpoint(
            r.Id, r.RequirementRowId, code, r.OptionName?.Trim() ?? "", Lines(r.ActionsNeeded),
            evidences.Where(e => e.RequirementRowId == r.RequirementRowId && e.OptionCode?.Trim() == code)
                .Select(e => new Evidence(e.Id, e.EvidenceName?.Trim() ?? "", e.Mandatory, e.Uploaded, Normalise(e.IsVerified))
                    { NotAsked = notAsked.Contains(e.SectionCode, e.RequirementCode, e.EvidenceName) }).ToList(),
            Stored(r.DaAnswer, r.DaActions, r.DaRemarks), Stored(r.SaAnswer, r.SaActions, r.SaRemarks), Stored(r.HhAnswer, r.HhActions, r.HhRemarks),
            Normalise(r.HhReview1), Normalise(r.HhReview2)) { Version = r.Version };
    }

    private static Answer? Stored(string? value, string? actions, string? remarks) =>
        Normalise(value) is { } v ? new Answer(v, Lines(actions), string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()) : null;

    private static List<string> Lines(string? stored) =>
        (stored ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>"Yes", "Partial" or "No" (any case), else null.</summary>
    public static string? Normalise(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "yes" => Yes,
        "partial" => Partial,
        "no" => No,
        _ => null,
    };

    // ------------------------------------------------------------------ rules

    /// <param name="hasPhoto">Handholding: the requirement has an evidence photo (handholding has no per-evidence uploads).</param>
    /// <param name="summarise">Write the summary of the answers as the remarks of a non-conforming requirement without remarks
    /// (the apps and the dialog); the web's checkpoint-wise answering asks the assessor's own remarks instead (2026-12-02).</param>
    public static (Decision? Decision, string? Problem) Decide(IReadOnlyList<Checkpoint> checkpoints, SaveRequest req, Stage stage, bool hasPhoto = false,
        bool summarise = true, IReadOnlySet<long>? captured = null)
    {
        if (checkpoints.Count == 0) return (null, "This requirement has no checkpoints.");
        var given = req.Answers ?? [];
        if (given.Any(a => checkpoints.All(c => c.Id != a.Id)) || given.GroupBy(a => a.Id).Any(g => g.Count() > 1)) return (null, "Invalid request.");
        var result = new List<(Checkpoint, Answer)>();
        foreach (var c in checkpoints)
        {
            // 2026-12-04: a checkpoint confirmed Yes earlier is not asked again (an answer sent for it is ignored); it counts as Yes.
            if (Carried(c, stage)) continue;
            var (answer, problem) = Check(c, given.FirstOrDefault(x => x.Id == c.Id), stage, hasPhoto, captured);
            if (answer is null) return (null, problem);
            result.Add((c, answer));
        }

        var conformance = result.All(x => x.Item2.Value == Yes) ? Yes : No;
        var own = string.IsNullOrWhiteSpace(req.Remarks) ? null : req.Remarks.Trim();
        if (own?.Length > MaxRequirementRemarks) return (null, $"The remarks can be up to {MaxRequirementRemarks} characters.");
        if (LegacyText.Problem(own, "remarks") is { } unsaved) return (null, unsaved);   // 2026-12-25: a varchar column
        return (new Decision(result, conformance, own ?? (conformance == No && summarise ? Summary(result) : null)), null);
    }

    /// <summary>
    /// 2026-12-30 (rule 57): a remark typed on the website in Hindi letters is refused (the requirement's summary, a varchar column,
    /// repeats it). The apps' remarks are turned into English letters by their server instead, so no captured answer is held back.
    /// </summary>
    public static string? TypedProblem(IEnumerable<AnswerRequest>? answers) =>
        (answers ?? []).Select(a => LegacyText.Problem(a.Remarks, "remarks")).FirstOrDefault(p => p is not null);

    /// <summary>
    /// 2026-12-04 (the user: "whatever is confirmed, means yes marked by the consultant during the baseline diagnostic study, it
    /// will not go to the next milestone"): a handholding checkpoint answered Yes at the baseline is not asked at progress review 1,
    /// and one answered Yes at the baseline or at review 1 is not asked at review 2. It stays done and counts as Yes.
    /// </summary>
    public static bool Carried(Checkpoint c, Stage stage) => c.Settled || stage switch
    {
        Stage.Review1 => c.Baseline?.Value == Yes,
        Stage.Review2 => c.Baseline?.Value == Yes || c.Review1 == Yes,
        _ => false,
    };

    /// <summary>
    /// One checkpoint's answer, checked with the rules of <see cref="Decide"/> (a Yes needs every mandatory evidence; a Partial or
    /// No needs the actions, or a remark when the Admin gave none). Decide checks every checkpoint with it.
    /// </summary>
    /// <param name="captured">2026-12-15 (the user: "I have captured all the evidences in Site Assessor app but not able to sync"): at
    /// the site, the evidences the assessor photographed in the ZED SA app (their ids); such an evidence counts for Yes whether or
    /// not the unit uploaded it, or the desktop assessor refused the unit's copy.</param>
    public static (Answer? Answer, string? Problem) Check(Checkpoint c, AnswerRequest? a, Stage stage, bool hasPhoto = false, IReadOnlySet<long>? captured = null)
    {
        var review = stage is Stage.Review1 or Stage.Review2;
        var name = $"Checkpoint {c.OptionCode}";
        if (Normalise(a?.Answer) is not { } value) return (null, $"{name}: please choose Yes, Partial or No.");
        var remarks = string.IsNullOrWhiteSpace(a!.Remarks) ? null : a.Remarks.Trim();
        if (remarks?.Length > MaxRemarks) return (null, $"{name}: the remark can be up to {MaxRemarks} characters.");
        if (remarks is not null && remarks.Any(ch => char.IsControl(ch) && ch is not '\n' and not '\r')) return (null, $"{name}: the remark contains invalid characters.");
        // 2026-12-30 (rule 59): one point per line, as the requirement's remarks; a bullet without text is no remark.
        if (c.YesNeeds is { Remark: true } && remarks is not null) remarks = string.Join("\n", RequirementRemarks.Points(remarks)) is { Length: > 0 } points ? points : null;

        if (review) return CheckReview(c, a, value, hasPhoto, name);
        var ticked = (a.Actions ?? []).Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => c.Actions.FirstOrDefault(y => string.Equals(y, x, StringComparison.OrdinalIgnoreCase))).ToList();
        if (ticked.Any(x => x is null)) return (null, $"{name}: please choose the actions from the list.");
        List<string> actions = value == Yes ? [] : ticked.Select(x => x!).ToList();

        if (value == Yes)
        {
            // 2026-12-07: at the desktop, a mandatory evidence the Admin does not ask from the unit (never uploaded) is not waited for.
            // 2026-12-30 (rules 51 and 52): a "Validation required" document needs its source and proof instead, sent or not.
            if (stage == Stage.Desktop && SourceValidation.Problem(c) is { } unchecked_) return (null, $"{name}: {unchecked_}");
            // 2026-12-30 (rule 59): the evidence and the remark a Yes needs at the final stage of a case paid since.
            if (YesEvidenceRule.Problem(c, stage, remarks, hasPhoto, captured, a.PhotoIds) is { } needed) return (null, $"{name}: {needed}");
            var mandatory = c.Evidences.Where(e => e.Mandatory && !(stage == Stage.Desktop && (e.NotAsked || e.NeedsSource)))
                .Where(e => !(stage == Stage.Site && (c.YesNeeds is { Picture: true, NcRound: false } || e.Captured || captured?.Contains(e.Id) == true))).ToList();
            if (stage is Stage.Desktop or Stage.Site)
            {
                // A document not sent that the desktop assessor found valid at its source is not missing at the site either.
                if (mandatory.FirstOrDefault(e => !e.Uploaded && e.Verified != Yes) is { } missing)
                    return (null, $"{name}: Yes needs every mandatory evidence; \"{missing.Name}\" is not uploaded.");
                if (mandatory.FirstOrDefault(e => e.Verified == No) is { } refused)
                    return (null, $"{name}: Yes needs every mandatory evidence; \"{refused.Name}\" was not verified.");
            }
            else if (mandatory.Count > 0 && !hasPhoto)
                return (null, $"{name}: Yes needs the mandatory evidence; please add a photo of it to this parameter first.");
        }
        // 2026-12-04 (approved BDS redesign of the consultant app): in the baseline, the gap identified (the remark) stands in for
        // ticked actions, which are planned in the Handholding Action Plan only.
        // 2026-12-30 (rule 52): a document marked not valid is the reason itself; its remarks stand in for the actions.
        else if (c.Actions.Count > 0 && actions.Count == 0 && !(stage == Stage.Baseline && remarks is not null)
            && !(stage == Stage.Desktop && remarks is not null && c.Evidences.Any(e => e.NeedsSource && e.Verified == No)))
            return (null, $"{name}: please tick the actions needed.");
        else if (c.Actions.Count == 0 && remarks is null)
            return (null, $"{name}: please write what is needed.");
        return (new Answer(value, actions, remarks), null);
    }

    /// <summary>
    /// 2026-12-15 (the user, approved design): a progress review answers each checkpoint again ("Is proposed activity completed",
    /// Yes / Partial / No) and marks the actionable items, the actions the baseline ticked for it (its Handholding Action Plan
    /// items), Completed or Pending. <paramref name="a"/>'s actions are the completed ones (an item not sent is Pending). A Yes
    /// needs every item completed and, as the baseline, the mandatory evidence photographed; Partial / No take the items as they are.
    /// 2026-12-21 (the user: "When actionable item is click as completed, in a particular checkpoint means all the actionable item
    /// is completed. The conformance automatically will be yes. In case of any pending, it should not be yes."): with every item
    /// completed the answer is Yes, a Partial / No is refused. Only an answer being saved carries its items: a stored review answer
    /// read again (<see cref="StoredAnswers"/>) has none, so this never refuses one. A checkpoint without items answers freely.
    /// </summary>
    private static (Answer? Answer, string? Problem) CheckReview(Checkpoint c, AnswerRequest a, string value, bool hasPhoto, string name)
    {
        var items = c.Baseline?.Actions ?? [];
        var done = (a.Actions ?? []).Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(x => items.FirstOrDefault(y => string.Equals(y.Trim(), x, StringComparison.OrdinalIgnoreCase))).ToList();
        if (done.Any(x => x is null)) return (null, $"{name}: please mark the actionable items of its action plan.");
        if (value == Yes && done.Count < items.Count) return (null, $"{name}: Yes needs every actionable item completed.");
        if (value != Yes && items.Count > 0 && items.All(i => done.Contains(i)))
            return (null, $"{name}: every actionable item is completed, so the answer is Yes.");
        if (value == Yes && YesEvidenceRule.Problem(c, Stage.Review1, null, hasPhoto, null, a.PhotoIds) is { } needed) return (null, $"{name}: {needed}");
        if (value == Yes && c.Evidences.Any(e => e.Mandatory) && !hasPhoto)
            return (null, $"{name}: Yes needs the mandatory evidence; please add a photo of it to this parameter first.");
        return (new Answer(value, done.Select(x => x!).ToList(), null), null);
    }

    /// <summary>
    /// 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): one checkpoint
    /// answered on the web page on its own row. The answer is checked as <see cref="Check"/>; with the stored answers of the other
    /// checkpoints of the same stage, a requirement whose every checkpoint is now answered gets the full <see cref="Decide"/>
    /// (the same conformance and remarks as the dialog's save, and as the apps' whole-requirement save). Until then only this
    /// checkpoint's answer is written (<see cref="SaveOneAsync"/>) and the requirement stays Pending.
    /// </summary>
    /// <returns>The full decision once every checkpoint is answered (else null), this checkpoint's answer, or the problem.</returns>
    public static (Decision? Decision, (Checkpoint Checkpoint, Answer Answer)? One, string? Problem) DecideOne(
        IReadOnlyList<Checkpoint> checkpoints, AnswerRequest req, Stage stage, string? requirementRemarks, bool hasPhoto = false)
    {
        if (TypedProblem([req]) is { } unsaved) return (null, null, unsaved);
        if (checkpoints.FirstOrDefault(c => c.Id == req.Id) is not { } checkpoint) return (null, null, "Invalid request.");
        if (Carried(checkpoint, stage)) return (null, null, $"Checkpoint {checkpoint.OptionCode} was confirmed Yes at an earlier stage; it is not answered again.");
        var (answer, problem) = Check(checkpoint, req, stage, hasPhoto);
        if (answer is null) return (null, null, problem);

        var answers = StoredAnswers(checkpoints, stage, hasPhoto, new AnswerRequest(checkpoint.Id, answer.Value, [.. answer.Actions], answer.Remarks));
        if (answers.Any(x => x is null)) return (null, (checkpoint, answer), null);

        var (decision, fullProblem) = Decide(checkpoints, new SaveRequest(answers!, requirementRemarks), stage, hasPhoto, summarise: false);
        return decision is null ? (null, null, fullProblem) : (decision, (checkpoint, answer), null);
    }

    /// <summary>
    /// 2026-12-16: the full decision from the answers already stored, once every checkpoint asked is answered (else null): a
    /// requirement whose last checkpoint was answered before <see cref="Checkpoint.Settled"/> existed is decided at the final submit.
    /// </summary>
    public static Decision? DecideStored(IReadOnlyList<Checkpoint> checkpoints, Stage stage, string? requirementRemarks, bool hasPhoto = false)
    {
        if (checkpoints.Count == 0 || checkpoints.All(c => Carried(c, stage))) return null;
        var answers = StoredAnswers(checkpoints, stage, hasPhoto, null);
        if (answers.Any(x => x is null)) return null;
        return Decide(checkpoints, new SaveRequest(answers!, requirementRemarks), stage, hasPhoto, summarise: false).Decision;
    }

    /// <summary>
    /// The answer of each checkpoint asked at <paramref name="stage"/>: <paramref name="given"/> for its checkpoint, else the stored
    /// one; null for a checkpoint not answered yet.
    /// </summary>
    private static List<AnswerRequest?> StoredAnswers(IReadOnlyList<Checkpoint> checkpoints, Stage stage, bool hasPhoto, AnswerRequest? given)
    {
        Answer? Stored(Checkpoint c) => stage switch
        {
            Stage.Desktop => c.Desktop, Stage.Site => c.Site, Stage.Baseline => c.Baseline,
            Stage.Review1 => c.Review1 is { } r1 ? new Answer(r1, [], null) : null,
            _ => c.Review2 is { } r2 ? new Answer(r2, [], null) : null,
        };
        // 2026-12-07 (ZEDM000037 Bronze: "Checkpoint 1: please choose the actions from the list" when answering checkpoint 2): the
        // actions a stored answer ticked before the Admin changed the checkpoint's list are dropped; an answer left without the
        // actions it needs counts as not answered (the requirement stays Pending until that checkpoint is ticked again).
        AnswerRequest? Again(Checkpoint c, Answer s)
        {
            var kept = s.Actions.Where(x => c.Actions.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
            var again = new AnswerRequest(c.Id, s.Value, kept, s.Remarks);
            // 2026-12-30 (rule 59): a stored Yes that misses its evidence or remark is not answered yet; it does not hold the others.
            var asked = kept.Count != s.Actions.Count || (c.YesNeeds is not null && s.Value == Yes);
            return !asked || Check(c, again, stage, hasPhoto).Answer is not null ? again : null;
        }
        return checkpoints.Where(c => !Carried(c, stage)).Select(c => given is not null && c.Id == given.Id ? given
            : Stored(c) is { } s ? Again(c, s) : null).ToList();
    }

    /// <summary>
    /// The requirement row the NC round of <c>@Id</c> was raised from: the same requirement in the round before (NcCount - 1);
    /// none for a first-round row.
    /// </summary>
    internal const string PreviousRoundRowSql = """
        SELECT TOP (1) CAST(p.Id AS bigint)
        FROM dbo.MsmeRequirements r
        JOIN dbo.MsmeRequirements p ON p.ZedId = r.ZedId AND p.SectionType = r.SectionType
            AND LTRIM(RTRIM(p.SectionCode)) = LTRIM(RTRIM(r.SectionCode)) AND LTRIM(RTRIM(p.RequirementCode)) = LTRIM(RTRIM(r.RequirementCode))
            AND ISNULL(p.NcCount, 0) = ISNULL(r.NcCount, 0) - 1
        WHERE r.Id = @Id AND r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) >= 1
        ORDER BY p.Id;
        """;

    /// <summary>
    /// 2026-12-16 (ZEDM000041 Bronze): an NC round copies every checkpoint of a non-conforming requirement, but the site NC page asks
    /// only those the round raised: the answer before the round (NC 1: the site's, else the desktop's; later: the previous round's
    /// review) was Partial or No. The others are marked <see cref="Checkpoint.Settled"/> (not asked, counted as Yes); where none was
    /// raised every checkpoint is asked, as on the page. A first-round row is returned as it is.
    /// </summary>
    public static async Task<IReadOnlyList<Checkpoint>> MarkNcRaisedAsync(ISqlExecutor db, string zedId, string level, long requirementId,
        IReadOnlyList<Checkpoint> checkpoints, ILogger log, CancellationToken ct)
    {
        if (checkpoints.Count == 0) return checkpoints;
        var previousId = (await db.QuerySqlAsync<long?>(PreviousRoundRowSql, new { Id = requirementId, ZedId = Ansi(zedId), Certification = Ansi(level) }, ct))
            .FirstOrDefault();
        if (previousId is not { } prev) return checkpoints;
        var round = await db.QuerySqlAsync<int>("SELECT ISNULL(NcCount, 0) FROM dbo.MsmeRequirements WHERE Id = @Id AND ZedId = @ZedId",
            new { Id = requirementId, ZedId = Ansi(zedId) }, ct);
        var first = round.FirstOrDefault() <= 1;
        var before = await LoadAsync(db, zedId, level, prev, "dbo", log, ct);
        string? Raising(Checkpoint c) => before.FirstOrDefault(b => b.OptionCode == c.OptionCode) is not { } b ? null
            : first ? (b.Site ?? b.Desktop)?.Value : b.Site?.Value;
        var raised = checkpoints.Select(c => Raising(c) is Partial or No).ToList();
        if (!raised.Any(x => x)) return checkpoints;
        return checkpoints.Select((c, i) => raised[i] ? c : c with { Settled = true }).ToList();
    }

    /// <summary>"2. Partial: Set measurable quality objectives. 3. No: Train all employees; Display the policy." for the unit's NC page.</summary>
    public static string Summary(IEnumerable<(Checkpoint Checkpoint, Answer Answer)> answers)
    {
        var text = string.Join(" ", answers.Where(x => x.Answer.Value != Yes).Select(x =>
        {
            var what = x.Answer.Actions.Count > 0 ? string.Join("; ", x.Answer.Actions) : x.Answer.Remarks ?? x.Checkpoint.Text;
            return $"{x.Checkpoint.OptionCode}. {x.Answer.Value}: {what.TrimEnd('.')}.";
        }));
        return text.Length <= MaxRequirementRemarks ? text : text[..(MaxRequirementRemarks - 1)] + "…";
    }

    // ------------------------------------------------------------------ write

    public static string UpdateSql(Stage stage, int i) => stage switch
    {
        Stage.Desktop => Update($"DaAnswer = @Answer{i}, DaActions = @Actions{i}, DaRemarks = @Remarks{i}", i),
        Stage.Site => Update($"SaAnswer = @Answer{i}, SaActions = @Actions{i}, SaRemarks = @Remarks{i}", i),
        Stage.Baseline => Update($"HhAnswer = @Answer{i}, HhActions = @Actions{i}, HhRemarks = @Remarks{i}", i),
        // 2026-12-15 (migration 0181, ZED_CONSULTANT only, as the progress reviews): the actionable items completed.
        Stage.Review1 => Update($"HhReview1 = @Answer{i}, HhReview1Done = @Actions{i}", i),
        _ => Update($"HhReview2 = @Answer{i}, HhReview2Done = @Actions{i}", i),
    };

    private static string Update(string set, int i) =>
        $"UPDATE dbo.MsmeOptions SET {set}, AnsweredBy = @AnsweredBy, AnsweredOn = GETDATE() WHERE Id = @Id{i} AND ZedId = @ZedId AND SectionType = @Certification;";

    /// <summary>The start of the one batch a save sends (the answers, then the requirement's conformance, in one transaction).</summary>
    public const string SaveBatchStart = "SET XACT_ABORT ON; BEGIN TRANSACTION;";

    /// <summary>
    /// The legacy procedure that sets the requirement's conformance after the answers; its parameters are given by name.
    /// Only the assessment pages' own procedures are passed here.
    /// </summary>
    public sealed record Conformance(string Procedure, IReadOnlyDictionary<string, object?> Args);

    /// <summary>
    /// Stores the answers and, with <paramref name="conformance"/>, the requirement's conformance, all or nothing: one batch in
    /// one transaction, so a failure leaves neither half of it.
    /// </summary>
    /// <param name="guards">2026-12-04: the rows that must still have the versions the page showed (<see cref="AnswerVersions"/>),
    /// checked first in the same transaction; a changed row throws <see cref="EditConflictException"/> and nothing is written.</param>
    public static async Task SaveAsync(ISqlExecutor db, string zedId, string level, Stage stage, Decision decision, string userId, CancellationToken ct,
        Conformance? conformance = null, IReadOnlyList<AnswerVersions.Guard>? guards = null)
    {
        var sql = new System.Text.StringBuilder(SaveBatchStart).Append('\n');
        var p = new Dapper.DynamicParameters();
        AnswerVersions.AppendGuards(sql, p, zedId, guards ?? []);
        p.Add("ZedId", Ansi(zedId));
        p.Add("Certification", Ansi(level));
        p.Add("AnsweredBy", Ansi(userId.Length <= 50 ? userId : userId[..50]));
        for (var i = 0; i < decision.Answers.Count; i++)
        {
            var (c, a) = decision.Answers[i];
            sql.Append(UpdateSql(stage, i)).Append('\n');
            p.Add("Id" + i, c.Id);
            p.Add("Answer" + i, Ansi(a.Value, 10));
            p.Add("Actions" + i, a.Actions.Count == 0 ? null : string.Join("\n", a.Actions));
            p.Add("Remarks" + i, a.Remarks);
        }
        if (conformance is not null)
        {
            if (!ConformanceProcedures.Contains(conformance.Procedure)) throw new ArgumentException("Unknown procedure.", nameof(conformance));
            sql.Append("EXEC dbo.").Append(conformance.Procedure).Append(' ')
                .Append(string.Join(", ", conformance.Args.Keys.Select(k => $"@{k} = @c{k}"))).Append(";\n");
            foreach (var (k, v) in conformance.Args) p.Add("c" + k, v);
        }
        sql.Append("COMMIT;");
        await AnswerVersions.Run(() => db.ExecuteSqlAsync(sql.ToString(), p, ct));
    }

    /// <summary>Stores one checkpoint's answer (the requirement is not complete yet: its conformance is left as it is).</summary>
    public static Task<int> SaveOneAsync(ISqlExecutor db, string zedId, string level, Stage stage, Checkpoint checkpoint, Answer answer, string userId,
        CancellationToken ct, IReadOnlyList<AnswerVersions.Guard>? guards = null)
    {
        var p = new Dapper.DynamicParameters();
        p.Add("ZedId", Ansi(zedId));
        p.Add("Certification", Ansi(level));
        p.Add("AnsweredBy", Ansi(userId.Length <= 50 ? userId : userId[..50]));
        p.Add("Id0", checkpoint.Id);
        p.Add("Answer0", Ansi(answer.Value, 10));
        p.Add("Actions0", answer.Actions.Count == 0 ? null : string.Join("\n", answer.Actions));
        p.Add("Remarks0", answer.Remarks);
        return AnswerVersions.ExecuteAsync(db, zedId, guards ?? [], UpdateSql(stage, 0), p, ct);
    }

    /// <summary>
    /// 2026-12-04: the guards of a requirement's save from the web page: every checkpoint the save writes (the version the page
    /// sent, else the one just read) and the requirement row (the page's version, else the one read now), as nothing may have
    /// changed since. None when the request carries no version (the apps' saves are not checked).
    /// </summary>
    /// <param name="requirementKind"><see cref="AnswerVersions.Kind.Requirement"/>, or Handholding for a milestone's plan row.</param>
    /// <param name="checkpoints">The checkpoints the save writes.</param>
    /// <param name="withRequirement">The save writes the requirement row too (its conformance or remarks).</param>
    public static async Task<List<AnswerVersions.Guard>> GuardsAsync(ISqlExecutor db, string zedId, AnswerVersions.Kind requirementKind, long requirementId,
        IEnumerable<Checkpoint> checkpoints, IEnumerable<AnswerRequest> given, string? requirementVersion, bool withRequirement, CancellationToken ct)
    {
        var sent = given.Where(a => !string.IsNullOrWhiteSpace(a.Version)).GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().Version);
        if (sent.Count == 0 && string.IsNullOrWhiteSpace(requirementVersion)) return [];
        var guards = checkpoints.Select(c => AnswerVersions.GuardOf(AnswerVersions.Kind.Checkpoint, c.Id, sent.GetValueOrDefault(c.Id) ?? c.Version))
            .OfType<AnswerVersions.Guard>().ToList();
        if (!withRequirement) return guards;
        var version = string.IsNullOrWhiteSpace(requirementVersion)
            ? (await AnswerVersions.ItemAsync(db, requirementKind, requirementId, zedId, ct)).GetValueOrDefault(AnswerVersions.Key(requirementKind, requirementId))
            : requirementVersion;
        if (AnswerVersions.GuardOf(requirementKind, requirementId, version) is { } r) guards.Add(r);
        return guards;
    }

    private static readonly HashSet<string> ConformanceProcedures = ["SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", "SP_ASSESSMENT_RA_UPDATE_REQUIREMENT"];

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
