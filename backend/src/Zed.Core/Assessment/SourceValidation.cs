using Dapper;
using Zed.Core.Data;
using Checkpoint = Zed.Core.Assessment.CheckpointAnswers.Checkpoint;
using Evidence = Zed.Core.Assessment.CheckpointAnswers.Evidence;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-30 (the user on rules 51 and 52): a document the Admin marked "Validation required" is checked at its source by the
/// desktop assessor, as in the old portal. Valid needs the source and a proof file; Not valid needs remarks and makes the
/// requirement non-conforming. A mandatory document the unit did not upload may be checked the same way, and then no longer holds
/// the Yes. The proof of an exempted parameter counts for its documents, so nothing is entered twice.
/// Only the first round, and only applications paid after the rule came in (migration 0312, V4Settings
/// 'Evidence.SourceRuleFrom'): <see cref="RowsSql"/> answers nothing for the earlier ones, which go on as they were.
/// </summary>
public static class SourceValidation
{
    public const int MaxSource = 200;

    /// <summary>The "Validation required" documents of the first round of an application under the rule.</summary>
    public const string RowsSql = """
        SELECT CAST(e.Id AS bigint) AS Id, CAST(r.Id AS bigint) AS RequirementRowId, LTRIM(RTRIM(e.SectionCode)) AS SectionCode,
            LTRIM(RTRIM(e.RequirementCode)) AS RequirementCode, LTRIM(RTRIM(e.EvidenceCode)) AS EvidenceCode, e.EvidenceName, r.Conformance,
            CAST(ISNULL(e.EvidenceType, 0) AS bit) AS Mandatory, CAST(CASE WHEN e.SyncedDate IS NULL THEN 0 ELSE 1 END AS bit) AS Uploaded,
            CAST(CASE WHEN e.DocumentOpenedTime IS NULL THEN 0 ELSE 1 END AS bit) AS Opened, e.IsVerified, e.SourceOfValidation,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ScreenshotPhotos p WHERE p.ZedId = e.ZedId AND p.Certification = e.SectionType
                AND p.RefEvidenceId = e.Id AND ISNULL(p.NcCount, 0) = 0 AND p.FileName <> '') THEN 1 ELSE 0 END AS bit) AS HasProof,
            CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.MsmeSections s WHERE s.ZedId = e.ZedId AND s.SectionType = e.SectionType
                AND LTRIM(RTRIM(s.SectionCode)) = LTRIM(RTRIM(e.SectionCode)) AND ISNULL(s.NcCount, 0) = 0 AND s.IsAssessmentExcempted = 'Yes'
                AND s.ExemptedOn IS NOT NULL AND s.ExemptionWithdrawnOn IS NULL) THEN 1 ELSE 0 END AS bit) AS Exempted
        FROM dbo.MsmeEvidences e
        OUTER APPLY (SELECT TOP (1) q.Id, q.Conformance FROM dbo.MsmeRequirements q WHERE q.ZedId = e.ZedId AND q.SectionType = e.SectionType
            AND LTRIM(RTRIM(q.SectionCode)) = LTRIM(RTRIM(e.SectionCode)) AND LTRIM(RTRIM(q.RequirementCode)) = LTRIM(RTRIM(e.RequirementCode))
            AND ISNULL(q.NcCount, 0) = 0 ORDER BY q.Id DESC) r
        WHERE e.ZedId = @ZedId AND e.SectionType = @Certification AND ISNULL(e.NcCount, 0) = 0 AND e.ValidationRequired = 1
            AND (SELECT TRY_CONVERT(datetime, s.SettingValue, 126) FROM dbo.V4Settings s WHERE s.SettingKey = 'Evidence.SourceRuleFrom')
                <= (SELECT TOP (1) c.CreatedDate FROM dbo.MsmeCertifications c WHERE c.ZedId = e.ZedId AND c.Certification = e.SectionType ORDER BY c.Id DESC)
        ORDER BY e.Id;
        """;

    public sealed class Row
    {
        public long Id { get; init; }
        public long? RequirementRowId { get; init; }
        public string? SectionCode { get; init; }
        public string? RequirementCode { get; init; }
        public string? EvidenceCode { get; init; }
        public string? EvidenceName { get; init; }
        public string? Conformance { get; init; }
        public bool Mandatory { get; init; }
        public bool Uploaded { get; init; }
        public bool Opened { get; init; }
        public string? IsVerified { get; init; }
        public string? SourceOfValidation { get; init; }
        public bool HasProof { get; init; }
        public bool Exempted { get; init; }

        public string Name => EvidenceName?.Trim() ?? "";
        public string? Verdict => CheckpointAnswers.Normalise(IsVerified);
        /// <summary>Marked valid on its own, with the source and a proof file.</summary>
        public bool OwnProof => Verdict == CheckpointAnswers.Yes && HasProof && !string.IsNullOrWhiteSpace(SourceOfValidation);
        /// <summary>Checked: on its own, or by the proof of its parameter's exemption.</summary>
        public bool Given => OwnProof || (Exempted && Verdict != CheckpointAnswers.No);
        /// <summary>A Yes waits for it: a mandatory document (sent or not), or an optional one the unit sent.</summary>
        public bool Holds => Mandatory || Uploaded;
    }

    public static Task<IReadOnlyList<Row>> LoadAsync(ISqlExecutor db, string zedId, string level, CancellationToken ct) =>
        db.QuerySqlAsync<Row>(RowsSql, new { ZedId = Ansi(zedId), Certification = Ansi(level) }, ct);

    /// <summary>
    /// The checkpoints with their documents marked (<see cref="Evidence.NeedsSource"/>, <see cref="Evidence.SourceGiven"/>). A
    /// document of no checkpoint belongs to the checkpoints the page lists it on: those without documents of their own, else the
    /// requirement's first.
    /// </summary>
    public static IReadOnlyList<Checkpoint> Mark(IReadOnlyList<Checkpoint> checkpoints, IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0) return checkpoints;
        var byId = rows.ToDictionary(r => r.Id);
        var tied = checkpoints.SelectMany(c => c.Evidences).Select(e => e.Id).ToHashSet();
        return checkpoints.Select(c =>
        {
            var evidences = c.Evidences.Select(e => byId.TryGetValue(e.Id, out var r) ? Marked(e, r) : e).ToList();
            var siblings = checkpoints.Where(x => x.RequirementId == c.RequirementId).ToList();
            if (c.Evidences.Count == 0 || (siblings[0].Id == c.Id && siblings.All(x => x.Evidences.Count > 0)))
                evidences.AddRange(rows.Where(r => r.RequirementRowId == c.RequirementId && !tied.Contains(r.Id))
                    .Select(r => Marked(new Evidence(r.Id, r.Name, r.Mandatory, r.Uploaded, r.Verdict), r)));
            return c with { Evidences = evidences };
        }).ToList();
    }

    private static Evidence Marked(Evidence e, Row r) => e with { NeedsSource = r.Holds, SourceGiven = r.Given };

    /// <summary>Why a checkpoint cannot be Yes at the desktop because of a document to check at its source; null when nothing holds it.</summary>
    public static string? Problem(Checkpoint c)
    {
        if (c.Evidences.FirstOrDefault(e => e.NeedsSource && e.Verified == CheckpointAnswers.No) is { } refused)
            return $"\"{refused.Name}\" was marked not valid, so the answer cannot be Yes.";
        return c.Evidences.FirstOrDefault(e => e.NeedsSource && !e.SourceGiven) is { } open
            ? $"please check \"{open.Name}\" at its source first (source and proof file)." : null;
    }

    /// <summary>
    /// Before the final submit: a Yes given before the document's source was needed or removed (an exemption withdrawn, a document
    /// marked not valid later) is found here. Null when nothing is open.
    /// </summary>
    public static string? SubmitProblem(IReadOnlyList<Checkpoint> checkpoints, IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0) return null;
        var marked = Mark(checkpoints, rows);
        var names = marked.Where(c => c.Desktop?.Value == CheckpointAnswers.Yes && Problem(c) is not null)
            .SelectMany(c => c.Evidences.Where(e => e.NeedsSource && !e.SourceGiven).Select(e => e.Name)).ToList();
        // A requirement without checkpoints: its own conformance.
        var withCheckpoints = checkpoints.Select(c => c.RequirementId).ToHashSet();
        names.AddRange(rows.Where(r => r.Holds && !r.Given && r.RequirementRowId is { } q && !withCheckpoints.Contains(q)
            && CheckpointAnswers.Normalise(r.Conformance) == CheckpointAnswers.Yes).Select(r => r.Name));
        return names.Count == 0 ? null
            : $"Please check these documents at their source, or change the answer of their checkpoint: {string.Join(", ", names.Distinct(StringComparer.OrdinalIgnoreCase))}.";
    }

    /// <summary>The verdict on one document with its proof files (earlier ones replaced); the case is then in progress, as before.</summary>
    public const string SaveSql = """
        UPDATE dbo.MsmeEvidences SET IsVerified = @Value, SourceOfValidation = @Source, AssessorRemarks = @Remarks, UpdatedDate = GETDATE()
        WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = 0;
        DELETE dbo.ScreenshotPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND RefEvidenceId = @Id AND ISNULL(NcCount, 0) = 0;
        INSERT dbo.ScreenshotPhotos (RefEvidenceId, ZedId, Certification, FileName, NcCount)
        SELECT @Id, @ZedId, @Certification, f.Name, 0 FROM (VALUES (@File0), (@File1), (@File2), (@File3), (@File4)) f (Name) WHERE f.Name IS NOT NULL;
        UPDATE dbo.MsmeCertifications SET CertificationStatus = 3 WHERE ZedId = @ZedId AND Certification = @Certification AND CertificationStatus IN (1, 2);
        """;

    /// <summary>A document not valid, in a requirement without checkpoints: the requirement does not conform.</summary>
    public const string RefuseRequirementSql =
        "UPDATE dbo.MsmeRequirements SET Conformance = 'No', AssessorRemarks = @Remarks WHERE Id = @RequirementId AND ZedId = @ZedId AND SectionType = @Certification;";

    public static DynamicParameters SaveArgs(long id, string zedId, string level, string value, string? source, string? remarks, IReadOnlyList<string> files)
    {
        var p = new DynamicParameters();
        p.Add("Id", id);
        p.Add("ZedId", Ansi(zedId));
        p.Add("Certification", Ansi(level));
        p.Add("Value", Ansi(value, 10));
        p.Add("Source", Ansi(source, MaxSource));
        p.Add("Remarks", Ansi(remarks, 2000));
        for (var i = 0; i < 5; i++) p.Add("File" + i, Ansi(i < files.Count ? files[i] : null, 200));
        return p;
    }

    /// <summary>The proof files of a document, as stored.</summary>
    public const string FilesSql =
        "SELECT FileName FROM dbo.ScreenshotPhotos WHERE ZedId = @ZedId AND Certification = @Certification AND RefEvidenceId = @Id " +
        "AND ISNULL(NcCount, 0) = 0 AND FileName <> '' ORDER BY Id;";

    public static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
