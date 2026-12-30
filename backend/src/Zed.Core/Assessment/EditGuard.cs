using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-04 (the product owner: assessors and consultants open one case in several windows and submit with different
/// conformance; a case that should go to NC went to QC at the agency; "go ahead in all the modules"). Three guards on the web
/// pages of the desktop assessment, the remote / onsite assessment (main and surveillance) and the handholding milestone:
/// <list type="number">
/// <item><see cref="EditLease"/>: one editing window per case (migration 0137); a second window is read-only until it takes over.</item>
/// <item><see cref="AnswerVersions"/>: every answer save sends the version it loaded; a row changed since is refused (stale).</item>
/// <item><see cref="SubmitSummaries"/>: the final submit's confirm step shows a summary with a digest of the answers; the submit
/// is refused when the answers changed since.</item>
/// </list>
/// A refusal is an <see cref="EditConflictException"/>, answered 409 with a <c>code</c> (<see cref="EditConflicts"/>) by
/// <see cref="EditConflictsAttribute"/>. The mobile apps never send a lease or versions: their saves are unchanged.
/// </summary>
public static class EditConflicts
{
    public const string Stale = "stale";
    public const string Lease = "lease";
    public const string Digest = "digest";

    public const string StaleMessage = "This answer was changed in another window. Reload the page to see the latest.";
    public const string LeaseMessage = "This case is open for editing in another window. Choose \"Edit here instead\" to edit in this window.";
    public const string DigestMessage = "The answers changed after the summary was shown. Please check the new summary and submit again.";

    /// <summary>The error number the guarded batches THROW when a row's version no longer matches.</summary>
    public const int StaleErrorNumber = 51409;
}

/// <summary>A save's answer: the message and the new versions of the rows it changed (the page keeps them for its next save).</summary>
public sealed record SavedResponse(string Message, IReadOnlyDictionary<string, string> Versions);

/// <summary>A save or submit refused by one of the edit guards (<see cref="EditConflicts"/>).</summary>
public sealed class EditConflictException(string code, string message, SubmitSummary? summary = null) : Exception(message)
{
    public string Code { get; } = code;
    public SubmitSummary? Summary { get; } = summary;

    public static EditConflictException Stale() => new(EditConflicts.Stale, EditConflicts.StaleMessage);
    public static EditConflictException Lease() => new(EditConflicts.Lease, EditConflicts.LeaseMessage);
}

/// <summary>Answers an <see cref="EditConflictException"/> (and a guarded batch's THROW 51409) with 409 and its code.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class EditConflictsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var conflict = context.Exception switch
        {
            EditConflictException e => e,
            SqlException s when s.Number == EditConflicts.StaleErrorNumber => EditConflictException.Stale(),
            _ => null,
        };
        if (conflict is null) return;
        var problem = new ProblemDetails { Status = StatusCodes.Status409Conflict, Title = conflict.Message };
        problem.Extensions["code"] = conflict.Code;
        if (conflict.Summary is not null) problem.Extensions["summary"] = conflict.Summary;
        context.Result = new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
        context.ExceptionHandled = true;
    }
}

/// <summary>
/// One editing window per case (migration 0137): the lease columns on the case row (dbo.MsmeCertifications) or, for a
/// co-consultant of a handholding milestone, on its allotment row (ZED_CONSULTANT.dbo.AllotedCoAssessors). Every take and
/// renewal is one compare-and-set UPDATE, so two windows can never both hold it.
/// </summary>
public static class EditLease
{
    /// <summary>The window's token, sent with every save (the page's interceptor adds it).</summary>
    public const string Header = "X-Edit-Lease";
    public const int Seconds = 180;
    public const int HeartbeatSeconds = 60;

    /// <remarks>CoAssessor (2026-12-29, migration 0290): the co-assessor's own window on the same case row (the CoEditLease columns).</remarks>
    public enum Table { Case, CoConsultant, CoAssessor }

    /// <summary>The row holding the lease: MsmeCertifications.Id (<see cref="Table.Case"/>) or AllotedCoAssessors.Id.</summary>
    public sealed record Slot(Table Table, long Id);

    /// <param name="Token">The window's token (null: a new one is made).</param>
    /// <param name="Takeover">"Edit here instead": take the lease from the other window.</param>
    public sealed record LeaseRequest(string? Token, bool Takeover = false);

    /// <param name="Editing">This window holds the lease (else it is read-only, another window edits).</param>
    public sealed record LeaseResponse(bool Editing, string Token, int HeartbeatSeconds);

    private static string Name(Table table) => table == Table.CoConsultant ? "AllotedCoAssessors" : "MsmeCertifications";

    /// <summary>The prefix of the lease columns.</summary>
    private static string Own(Table table) => table == Table.CoAssessor ? "Co" : "";

    /// <summary>
    /// Takes or renews the lease: free, expired, already this window's, held by another user (one editor per case: an old
    /// holder after a re-allotment), or a takeover. Another window of the same user keeps it until it expires.
    /// </summary>
    public static string ClaimSql(Table table) => $"""
        UPDATE dbo.{Name(table)} SET {Own(table)}EditLeaseUserId = @UserId, {Own(table)}EditLeaseToken = @Token, {Own(table)}EditLeaseUntil = DATEADD(SECOND, @Seconds, GETDATE())
        WHERE Id = @Id AND (@Takeover = 1 OR {Own(table)}EditLeaseToken IS NULL OR {Own(table)}EditLeaseToken = @Token OR {Own(table)}EditLeaseUntil IS NULL
            OR {Own(table)}EditLeaseUntil < GETDATE() OR ISNULL({Own(table)}EditLeaseUserId, '') <> @UserId);
        """;

    public static string ReleaseSql(Table table) =>
        $"UPDATE dbo.{Name(table)} SET {Own(table)}EditLeaseUserId = NULL, {Own(table)}EditLeaseToken = NULL, {Own(table)}EditLeaseUntil = NULL WHERE Id = @Id AND {Own(table)}EditLeaseToken = @Token;";

    public static Guid? Parse(string? token) => Guid.TryParse(token?.Trim(), out var g) && g != Guid.Empty ? g : null;

    public static Guid? TokenOf(HttpRequest request) => Parse(request.Headers[Header].ToString());

    public static async Task<bool> ClaimAsync(ISqlExecutor db, Slot slot, string userId, Guid token, bool takeover, CancellationToken ct) =>
        await db.ExecuteSqlAsync(ClaimSql(slot.Table), new
        {
            slot.Id,
            UserId = new DbString { Value = userId, IsAnsi = true, Length = 100 },
            Token = token,
            Seconds,
            Takeover = takeover,
        }, ct) > 0;

    /// <summary>The lease endpoint: takes (or with <c>Takeover</c> takes over) or renews this window's lease.</summary>
    public static async Task<LeaseResponse> RequestAsync(ISqlExecutor db, Slot slot, string userId, LeaseRequest req, CancellationToken ct)
    {
        var token = Parse(req.Token) ?? Guid.NewGuid();
        var editing = await ClaimAsync(db, slot, userId, token, req.Takeover, ct);
        return new LeaseResponse(editing, token.ToString(), HeartbeatSeconds);
    }

    /// <summary>A save or submit: this window (its header token) must hold the lease, which is renewed; else 409 "lease".</summary>
    public static async Task RequireAsync(ISqlExecutor db, Slot slot, string userId, HttpRequest request, CancellationToken ct)
    {
        if (TokenOf(request) is not { } token || !await ClaimAsync(db, slot, userId, token, false, ct)) throw EditConflictException.Lease();
    }

    public static async Task ReleaseAsync(ISqlExecutor db, Slot slot, string? token, CancellationToken ct)
    {
        if (Parse(token) is { } t) await db.ExecuteSqlAsync(ReleaseSql(slot.Table), new { slot.Id, Token = t }, ct);
    }
}

/// <summary>
/// The version of an answer row: a SHA-256 of its answer columns, computed by SQL Server (never in C#). The page gets the
/// versions with the case (<see cref="ReadAsync"/>, keys "R{id}" requirement, "C{id}" checkpoint, "P{id}" product, "E{id}"
/// evidence) and sends the one it shows with a save; the save is a batch whose guards are compare-and-set UPDATEs that THROW
/// <see cref="EditConflicts.StaleErrorNumber"/> when a row changed since (<see cref="ExecuteAsync"/>), all in one transaction.
/// </summary>
public static class AnswerVersions
{
    public enum Kind { Checkpoint, Requirement, Handholding, Product, Evidence }

    /// <summary>The row must still have <paramref name="Version"/> when the save runs.</summary>
    public sealed record Guard(Kind Kind, long Id, string Version);

    public sealed class VersionRow
    {
        public string? Key { get; init; }
        public string? Version { get; init; }
        public string? Section { get; init; }
    }

    private static string Table(Kind kind) => kind switch
    {
        Kind.Checkpoint => "MsmeOptions",
        Kind.Requirement or Kind.Handholding => "MsmeRequirements",
        Kind.Product => "MsmeProducts",
        _ => "MsmeEvidences",
    };

    public static string Prefix(Kind kind) => kind switch
    {
        Kind.Checkpoint => "C",
        Kind.Requirement or Kind.Handholding => "R",
        Kind.Product => "P",
        _ => "E",
    };

    public static string Key(Kind kind, long id) => Prefix(kind) + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static readonly string[] CheckpointColumns =
        ["DaAnswer", "DaActions", "DaRemarks", "SaAnswer", "SaActions", "SaRemarks", "HhAnswer", "HhActions", "HhRemarks", "HhReview1", "HhReview2"];

    private static readonly string[] RequirementColumns = ["Conformance", "AssessorRemarks", "SaConformance", "SaAssessorRemarks"];

    private static readonly string[] HandholdingColumns =
        ["BaselineRemarks", "EstimatedTimeInDays", "HActionPlanRemarks", "Intervention", "InterventionRemarks", "ProgressReviewRemarks", "ProgressReviewRemarks2"];

    private static readonly string[] ProductColumns = ["IsVerified", "AssessorRemarks", "IsSaVerified", "SaAssessorRemarks"];

    private static readonly string[] EvidenceColumns = ["IsVerified", "SourceOfValidation", "AssessorRemarks"];

    private static string[] Columns(Kind kind) => kind switch
    {
        Kind.Checkpoint => CheckpointColumns,
        Kind.Requirement => RequirementColumns,
        Kind.Handholding => HandholdingColumns,
        Kind.Product => ProductColumns,
        _ => EvidenceColumns,
    };

    /// <summary>The version expression (64 hex characters); NULL and empty differ (NCHAR(30) stands for NULL).</summary>
    public static string Hash(Kind kind, string alias = "")
    {
        var prefix = alias.Length > 0 ? alias + "." : "";
        var parts = string.Join(", NCHAR(31), ", Columns(kind).Select(c => $"ISNULL(CONVERT(nvarchar(max), {prefix}{c}), NCHAR(30))"));
        return $"CONVERT(varchar(64), HASHBYTES('SHA2_256', CONCAT(N'', {parts})), 2)";
    }

    /// <summary>
    /// The versions of a case's rows (all rounds): requirements and checkpoints, and for an assessment its products and
    /// evidences; with <c>@RequirementId</c> only that requirement and its checkpoints (the answer to a save). Handholding:
    /// the plan rows (milestone 1's requirement rows, which every milestone edits) and the checkpoints.
    /// </summary>
    public static string VersionsSql(bool handholding) => handholding
        ? $"""
          {RequirementSelect(Kind.Handholding)}
          UNION ALL
          {CheckpointSelect}
          """
        : $"""
          {RequirementSelect(Kind.Requirement)}
          UNION ALL
          {CheckpointSelect}
          UNION ALL
          SELECT 'P' + CONVERT(varchar(20), p.Id) AS [Key], {Hash(Kind.Product, "p")} AS Version, CAST(NULL AS varchar(50)) AS Section
          FROM dbo.MsmeProducts p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND @RequirementId IS NULL
          UNION ALL
          SELECT 'E' + CONVERT(varchar(20), e.Id), {Hash(Kind.Evidence, "e")}, LTRIM(RTRIM(e.SectionCode))
          FROM dbo.MsmeEvidences e WHERE e.ZedId = @ZedId AND e.SectionType = @Certification AND @RequirementId IS NULL;
          """;

    private static string RequirementSelect(Kind kind) => $"""
        SELECT 'R' + CONVERT(varchar(20), r.Id) AS [Key], {Hash(kind, "r")} AS Version, LTRIM(RTRIM(r.SectionCode)) AS Section
        FROM dbo.MsmeRequirements r WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND (@RequirementId IS NULL OR r.Id = @RequirementId)
        {(kind == Kind.Handholding ? "AND ISNULL(r.NcCount, 0) = 1" : "")}
        """;

    private static readonly string CheckpointSelect = $"""
        SELECT 'C' + CONVERT(varchar(20), o.Id), {Hash(Kind.Checkpoint, "o")}, LTRIM(RTRIM(o.SectionCode))
        FROM dbo.MsmeOptions o WHERE o.ZedId = @ZedId AND o.SectionType = @Certification
          AND (@RequirementId IS NULL OR EXISTS (SELECT 1 FROM dbo.MsmeRequirements q WHERE q.Id = @RequirementId AND q.ZedId = o.ZedId
              AND q.SectionType = o.SectionType AND LTRIM(RTRIM(q.SectionCode)) = LTRIM(RTRIM(o.SectionCode))
              AND LTRIM(RTRIM(q.RequirementCode)) = LTRIM(RTRIM(o.RequirementCode))))
        """;

    /// <summary>One product's or evidence's version (the answer to its save).</summary>
    public static string ItemSql(Kind kind) =>
        $"SELECT '{Prefix(kind)}' + CONVERT(varchar(20), Id) AS [Key], {Hash(kind)} AS Version, CAST(NULL AS varchar(50)) AS Section FROM dbo.{Table(kind)} WHERE Id = @Id AND ZedId = @ZedId;";

    public static async Task<IReadOnlyList<VersionRow>> RowsAsync(ISqlExecutor db, string zedId, string level, bool handholding, long? requirementId,
        CancellationToken ct) =>
        await db.QuerySqlAsync<VersionRow>(VersionsSql(handholding), new { ZedId = Ansi(zedId), Certification = Ansi(level), RequirementId = requirementId }, ct);

    public static async Task<Dictionary<string, string>> ReadAsync(ISqlExecutor db, string zedId, string level, bool handholding, CancellationToken ct,
        long? requirementId = null) =>
        ToMap(await RowsAsync(db, zedId, level, handholding, requirementId, ct));

    public static async Task<Dictionary<string, string>> ItemAsync(ISqlExecutor db, Kind kind, long id, string zedId, CancellationToken ct) =>
        ToMap(await db.QuerySqlAsync<VersionRow>(ItemSql(kind), new { Id = id, ZedId = Ansi(zedId) }, ct));

    public static Dictionary<string, string> ToMap(IEnumerable<VersionRow> rows)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in rows)
            if (!string.IsNullOrEmpty(r.Key) && r.Version is not null) map[r.Key] = r.Version;
        return map;
    }

    /// <summary>A guard for each version given (null or empty: the caller sent none, nothing is checked).</summary>
    public static Guard? GuardOf(Kind kind, long id, string? version) =>
        string.IsNullOrWhiteSpace(version) ? null : new Guard(kind, id, version.Trim().ToUpperInvariant());

    /// <summary>The guards given (nulls, versions not sent, left out).</summary>
    public static IReadOnlyList<Guard> Of(params Guard?[] guards) => guards.OfType<Guard>().ToList();

    public static string GuardSql(Kind kind, int i) =>
        $"UPDATE dbo.{Table(kind)} SET ZedId = ZedId WHERE Id = @gId{i} AND ZedId = @gZedId AND {Hash(kind)} = @gV{i};\n" +
        $"IF @@ROWCOUNT = 0 THROW {EditConflicts.StaleErrorNumber}, N'stale', 1;";

    /// <summary>Appends the guards (compare-and-set: each row is locked by its no-op update until the transaction ends).</summary>
    public static void AppendGuards(StringBuilder sql, DynamicParameters p, string zedId, IReadOnlyList<Guard> guards)
    {
        if (guards.Count == 0) return;
        p.Add("gZedId", Ansi(zedId));
        for (var i = 0; i < guards.Count; i++)
        {
            sql.Append(GuardSql(guards[i].Kind, i)).Append('\n');
            p.Add("gId" + i, guards[i].Id);
            p.Add("gV" + i, new DbString { Value = guards[i].Version, IsAnsi = true, Length = 64 });
        }
    }

    public const string BatchStart = "SET XACT_ABORT ON; BEGIN TRANSACTION;";

    /// <summary>
    /// <paramref name="sql"/> after the guards in one transaction; without guards <paramref name="sql"/> as it is. A changed row
    /// throws <see cref="EditConflictException"/> "stale" and nothing is written.
    /// </summary>
    public static async Task<int> ExecuteAsync(ISqlExecutor db, string zedId, IReadOnlyList<Guard> guards, string sql, DynamicParameters p, CancellationToken ct)
    {
        if (guards.Count == 0) return await db.ExecuteSqlAsync(sql, p, ct);
        var batch = new StringBuilder(BatchStart).Append('\n');
        AppendGuards(batch, p, zedId, guards);
        batch.Append(sql.TrimEnd()).Append('\n').Append("COMMIT;");
        return await Run(() => db.ExecuteSqlAsync(batch.ToString(), p, ct));
    }

    /// <summary>
    /// A legacy update procedure after the guards, in one batch and transaction (its parameters by name); without guards the
    /// procedure is called as before.
    /// </summary>
    public static async Task ExecuteProcAsync(ISqlExecutor db, string zedId, IReadOnlyList<Guard> guards, string procedure,
        IReadOnlyDictionary<string, object?> args, CancellationToken ct)
    {
        if (!Procedures.Contains(procedure)) throw new ArgumentException("Unknown procedure.", nameof(procedure));
        var p = new DynamicParameters();
        if (guards.Count == 0)
        {
            foreach (var (k, v) in args) p.Add(k, v);
            await db.ExecuteProcAsync(procedure, p, ct);
            return;
        }
        var call = $"EXEC dbo.{procedure} {string.Join(", ", args.Keys.Select(k => $"@{k} = @c{k}"))};";
        foreach (var (k, v) in args) p.Add("c" + k, v);
        await ExecuteAsync(db, zedId, guards, call, p, ct);
    }

    /// <summary>Maps the guarded batch's THROW to <see cref="EditConflictException"/>.</summary>
    public static async Task<int> Run(Func<Task<int>> batch)
    {
        try
        {
            return await batch();
        }
        catch (SqlException ex) when (ex.Number == EditConflicts.StaleErrorNumber)
        {
            throw EditConflictException.Stale();
        }
    }

    /// <summary>The assessment pages' legacy update procedures that may run after guards.</summary>
    private static readonly HashSet<string> Procedures =
    [
        "SP_ASSESSMENT_DA_UPDATE_REQUIREMENT", "SP_ASSESSMENT_RA_UPDATE_REQUIREMENT", "SP_ASSESSMENT_DA_UPDATE_PRODUCT",
        "SP_ASSESSMENT_RA_UPDATE_PRODUCT", "SP_ASSESSMENT_DA_UPDATE_EVIDENCES",
    ];

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}

/// <summary>What a final submit would send: the counts the confirm step shows, the outcome and the digest of the answers.</summary>
/// <param name="Outcome">"NC" (non-conformities raised), "QC" (to the agency's quality check), "Partial" (2026-12-17: the last NC
/// round still has items not conforming: partial rejection, the agency reviews it), "Rejected", "CO" (handholding: to the CO's
/// review), "Approved" (the CO's final submit).</param>
/// <param name="NonConformities">Requirements not conforming plus products and evidences not verified.</param>
/// <param name="Round">The NC round (0 the first assessment; the milestone for handholding).</param>
/// <param name="Digest">SHA-256 of the versions of the case's answer rows (<see cref="AnswerVersions"/>).</param>
/// <param name="Carried">2026-12-17: handholding milestones 2 and 3: the requirements done at an earlier stage, not asked again (and
/// not in the other counts).</param>
public sealed record SubmitSummary(
    int Requirements, int Conforming, int NotConforming, int Pending,
    int CheckpointsYes, int CheckpointsPartial, int CheckpointsNo, int CheckpointsOpen,
    int ProductsNotVerified, int EvidencesNotVerified, int NonConformities,
    string Outcome, int Round, string Digest, int Carried = 0)
{
    /// <summary>2026-12-17: with the "Partial" outcome, the days the agency has to review the partial rejection (main; null elsewhere).</summary>
    public int? ReviewDays { get; init; }
}

public static class SubmitSummaries
{
    public sealed class CountRow
    {
        public int Requirements { get; init; }
        public int Conforming { get; init; }
        public int NotConforming { get; init; }
        public int ProductsNotVerified { get; init; }
        public int EvidencesNotVerified { get; init; }
    }

    public sealed class IdRow { public long Id { get; init; } }

    /// <summary>
    /// The counts of an assessment round: the requirements' conformance, products and evidences answered No. 2026-12-30 (rule 52): a
    /// document marked not valid makes its requirement non-conforming, so it is counted there, not a second time.
    /// </summary>
    public static string CountsSql(bool site) => $"""
        SELECT
            (SELECT COUNT(*) FROM dbo.MsmeRequirements r WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = @NcCount) AS Requirements,
            (SELECT COUNT(*) FROM dbo.MsmeRequirements r WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = @NcCount
                AND LTRIM(RTRIM(r.{(site ? "SaConformance" : "Conformance")})) = 'Yes') AS Conforming,
            (SELECT COUNT(*) FROM dbo.MsmeRequirements r WHERE r.ZedId = @ZedId AND r.SectionType = @Certification AND ISNULL(r.NcCount, 0) = @NcCount
                AND LTRIM(RTRIM(r.{(site ? "SaConformance" : "Conformance")})) = 'No') AS NotConforming,
            (SELECT COUNT(*) FROM dbo.MsmeProducts p WHERE p.ZedId = @ZedId AND p.Certification = @Certification AND ISNULL(p.NcCount, 0) = @NcCount
                AND LTRIM(RTRIM(p.{(site ? "IsSaVerified" : "IsVerified")})) = 'No') AS ProductsNotVerified,
            {(site ? "0" : """
            (SELECT COUNT(*) FROM dbo.MsmeEvidences e WHERE e.ZedId = @ZedId AND e.SectionType = @Certification AND ISNULL(e.NcCount, 0) = @NcCount
                AND LTRIM(RTRIM(e.IsVerified)) = 'No' AND NOT EXISTS (SELECT 1 FROM dbo.MsmeRequirements q WHERE q.ZedId = e.ZedId
                    AND q.SectionType = e.SectionType AND q.SectionCode = e.SectionCode AND q.RequirementCode = e.RequirementCode
                    AND ISNULL(q.NcCount, 0) = @NcCount AND LTRIM(RTRIM(q.Conformance)) = 'No'))
            """)} AS EvidencesNotVerified;
        """;

    public const string RoundRequirementsSql =
        "SELECT CAST(Id AS bigint) AS Id FROM dbo.MsmeRequirements WHERE ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = @NcCount;";

    /// <summary>SHA-256 (hex) of the sorted "key=version" lines.</summary>
    public static string Digest(IEnumerable<KeyValuePair<string, string>> versions)
    {
        var text = string.Join("\n", versions.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Key + "=" + v.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The summary of a desktop (<paramref name="site"/> false) or remote / onsite assessment round.</summary>
    /// <param name="outcome">What the submit does with the answers as they are (the caller's rule: the procedures' own answer).</param>
    public static async Task<SubmitSummary> AssessmentAsync(ISqlExecutor db, string zedId, string level, int ncCount, bool site, string outcome,
        Microsoft.Extensions.Logging.ILogger log, CancellationToken ct)
    {
        var args = new { ZedId = Ansi(zedId), Certification = Ansi(level), NcCount = ncCount };
        var counts = (await db.QuerySqlAsync<CountRow>(CountsSql(site), args, ct)).FirstOrDefault() ?? new CountRow();
        var round = (await db.QuerySqlAsync<IdRow>(RoundRequirementsSql, args, ct)).Select(r => r.Id).ToHashSet();
        var inRound = (await CheckpointAnswers.LoadAsync(db, zedId, level, null, "dbo", log, ct)).Where(c => round.Contains(c.RequirementId)).ToList();
        // 2026-12-16 (ZEDM000041): a site NC round counts only the checkpoints it raised (the others are not asked again).
        if (site && ncCount > 0)
        {
            var asked = new List<CheckpointAnswers.Checkpoint>();
            foreach (var group in inRound.GroupBy(c => c.RequirementId))
                asked.AddRange((await CheckpointAnswers.MarkNcRaisedAsync(db, zedId, level, group.Key, group.ToList(), log, ct)).Where(c => !c.Settled));
            inRound = asked;
        }
        var checkpoints = inRound.Select(c => (site ? c.Site : c.Desktop)?.Value).ToList();
        var versions = await AnswerVersions.ReadAsync(db, zedId, level, false, ct);
        return new SubmitSummary(
            counts.Requirements, counts.Conforming, counts.NotConforming, Math.Max(0, counts.Requirements - counts.Conforming - counts.NotConforming),
            checkpoints.Count(v => v == CheckpointAnswers.Yes), checkpoints.Count(v => v == CheckpointAnswers.Partial),
            checkpoints.Count(v => v == CheckpointAnswers.No), checkpoints.Count(v => v is null),
            counts.ProductsNotVerified, counts.EvidencesNotVerified, counts.NotConforming + counts.ProductsNotVerified + counts.EvidencesNotVerified,
            outcome, ncCount, Digest(versions));
    }

    /// <summary>The progress reviews' answers of the plan rows (whether the proposed activity is completed; review 1, review 2).</summary>
    public const string ReviewAnswersSql =
        "SELECT CAST(Id AS bigint) AS Id, IsProposedActivityCompleted AS Review1, IsProposedActivityCompleted2 AS Review2 FROM dbo.MsmeRequirements " +
        "WHERE ZedId = @ZedId AND SectionType = @Certification AND ISNULL(NcCount, 0) = 1;";

    public sealed class ReviewAnswerRow
    {
        public long Id { get; init; }
        public string? Review1 { get; init; }
        public string? Review2 { get; init; }
    }

    /// <summary>
    /// The summary of a handholding milestone's plan rows (milestone 1's requirement rows), limited to <paramref name="sections"/>
    /// for a co-consultant. A requirement conforms when every checkpoint of the milestone's stage is Yes.
    /// 2026-12-17 (handholding test: the CO's milestone 3 confirm said "pending 3, not answered 3" with milestone 1's checkpoint
    /// counts): at the progress reviews a requirement is answered once (its proposed activity completed: Yes, Partial or No, as
    /// MilestoneCompleteness asks), and one done at an earlier stage (<see cref="HandholdingCheckpoints.RequirementCarried"/>) is
    /// not asked again: it is counted as <see cref="SubmitSummary.Carried"/>, not pending; no checkpoint counts.
    /// </summary>
    public static async Task<SubmitSummary> HandholdingAsync(ISqlExecutor db, string zedId, string level, int milestone, ISet<string>? sections,
        string outcome, Microsoft.Extensions.Logging.ILogger log, CancellationToken ct)
    {
        var rows = await AnswerVersions.RowsAsync(db, zedId, level, true, null, ct);
        var mine = rows.Where(r => sections is null || sections.Contains(r.Section?.Trim() ?? "")).ToList();
        var stage = HandholdingCheckpoints.StageOf(milestone);
        var all = await CheckpointAnswers.LoadAsync(db, zedId, level, null, HandholdingCheckpoints.Master, log, ct);
        var planRows = mine.Where(r => r.Key?.StartsWith('R') == true).Select(r => long.TryParse(r.Key![1..], out var id) ? id : 0).ToHashSet();
        string? Value(CheckpointAnswers.Checkpoint c) => stage switch
        {
            CheckpointAnswers.Stage.Baseline => c.Baseline?.Value,
            CheckpointAnswers.Stage.Review1 => c.Review1,
            CheckpointAnswers.Stage.Review2 => c.Review2,
            _ => null,
        };
        var checkpoints = all.Where(c => planRows.Contains(c.RequirementId)).ToList();
        if (stage is { } review && review is CheckpointAnswers.Stage.Review1 or CheckpointAnswers.Stage.Review2)
        {
            var answers = (await db.QuerySqlAsync<ReviewAnswerRow>(ReviewAnswersSql, new { ZedId = Ansi(zedId), Certification = Ansi(level) }, ct))
                .Where(a => planRows.Contains(a.Id)).ToList();
            var ofRequirement = checkpoints.ToLookup(c => c.RequirementId);
            var carried = answers.Count(a => HandholdingCheckpoints.RequirementCarried(ofRequirement[a.Id].ToList(), review, a.Review1));
            var asked = answers.Where(a => !HandholdingCheckpoints.RequirementCarried(ofRequirement[a.Id].ToList(), review, a.Review1))
                .Select(a => CheckpointAnswers.Normalise(review == CheckpointAnswers.Stage.Review1 ? a.Review1 : a.Review2)).ToList();
            var done = asked.Count(v => v == CheckpointAnswers.Yes);
            var notDone = asked.Count(v => v is CheckpointAnswers.Partial or CheckpointAnswers.No);
            return new SubmitSummary(asked.Count, done, notDone, asked.Count - done - notDone, 0, 0, 0, 0, 0, 0, notDone, outcome, milestone,
                Digest(AnswerVersions.ToMap(mine)), carried);
        }
        var byRequirement = checkpoints.GroupBy(c => c.RequirementId).ToList();
        var conforming = byRequirement.Count(g => g.All(c => Value(c) == CheckpointAnswers.Yes));
        var notConforming = byRequirement.Count(g => g.All(c => Value(c) is not null) && g.Any(c => Value(c) != CheckpointAnswers.Yes));
        var values = checkpoints.Select(Value).ToList();
        return new SubmitSummary(
            byRequirement.Count, conforming, notConforming, byRequirement.Count - conforming - notConforming,
            values.Count(v => v == CheckpointAnswers.Yes), values.Count(v => v == CheckpointAnswers.Partial),
            values.Count(v => v == CheckpointAnswers.No), values.Count(v => v is null),
            0, 0, notConforming, outcome, milestone, Digest(AnswerVersions.ToMap(mine)));
    }

    /// <summary>The submit's digest check: a digest sent that no longer matches throws "digest" with the new summary.</summary>
    public static void Check(string? sent, SubmitSummary now)
    {
        if (string.IsNullOrWhiteSpace(sent)) return;
        if (!string.Equals(sent.Trim(), now.Digest, StringComparison.OrdinalIgnoreCase))
            throw new EditConflictException(EditConflicts.Digest, EditConflicts.DigestMessage, now);
    }

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
