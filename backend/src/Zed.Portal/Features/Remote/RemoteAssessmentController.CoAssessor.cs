using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Portal.Features.Staff.Assessment;

namespace Zed.Portal.Features.Remote;

/// <summary>
/// 2026-12-29 (the user: the co-assessor "can also edit his remark, everything, and he will do the final submit from web. Then lead
/// can only close the assessment through web"; "if NC raised for co-assessor, it will go to the co-assessor for review and closure.
/// Similarly for lead to lead only. However, final submission will be done by lead only after submission of co"), as the old
/// SaDetails page, which was open to both assessors with the final submit for the lead only.
/// <para>
/// A parameter belongs to the assessor it was allotted to (MsmeSections.AssessorId; SP_ASSESSMENT_RA_FINAL_SUBMIT copies it to
/// every NC round); one allotted to nobody is the lead's. Each assessor changes only the own parameters. Everything else (basic
/// information, products, site exterior, meetings, attendance) and the assessment's final submit stay the lead's. The
/// co-assessor's own final submit is kept per round on the case row (migration 0290).
/// </para>
/// </summary>
public sealed partial class RemoteAssessmentController
{
    /// <summary>The co-assessor's part of the current round, for both assessors' pages; null for a case with one assessor.</summary>
    /// <param name="Sections">The codes of the co-assessor's parameters in the round.</param>
    /// <param name="Required">The co-assessor has something to review in this round, so the lead's final submit waits for it.</param>
    public sealed record CoAssessorPart(string? Name, IReadOnlyList<string> Sections, bool Required, bool Submitted, string? SubmittedOn, string? Remarks);

    public sealed class CoRow
    {
        public string? SectionCode { get; init; }
        public long? RequirementId { get; init; }
        /// <summary>1 for a requirement without a site conformance.</summary>
        public int IsOpen { get; init; }
    }

    /// <summary>The co-assessor's parameters of a round (not the exempted ones) with their requirements.</summary>
    public const string CoPartSql =
        "SELECT LTRIM(RTRIM(S.SectionCode)) AS SectionCode, CAST(R.Id AS bigint) AS RequirementId, " +
        "CASE WHEN R.Id IS NOT NULL AND NULLIF(LTRIM(RTRIM(R.SaConformance)), '') IS NULL THEN 1 ELSE 0 END AS IsOpen " +
        "FROM dbo.MsmeSections S LEFT JOIN dbo.MsmeRequirements R ON R.ZedId = S.ZedId AND R.SectionType = S.SectionType " +
        "AND ISNULL(R.NcCount, 0) = ISNULL(S.NcCount, 0) AND R.SectionCode = S.SectionCode " +
        "WHERE S.ZedId = @ZedId AND S.SectionType = @Certification AND ISNULL(S.NcCount, 0) = @NcCount AND S.AssessorId = @CoAssessorId " +
        "AND ISNULL(S.IsAssessmentExcempted, '') <> 'Yes'";

    /// <summary>The assessor a requirement's parameter is allotted to, in the requirement's own round.</summary>
    public const string RequirementOwnerSql =
        "SELECT TOP 1 S.AssessorId FROM dbo.MsmeRequirements R JOIN dbo.MsmeSections S ON S.ZedId = R.ZedId AND S.SectionType = R.SectionType " +
        "AND ISNULL(S.NcCount, 0) = ISNULL(R.NcCount, 0) AND S.SectionCode = R.SectionCode " +
        "WHERE R.Id = @Id AND R.ZedId = @ZedId AND R.SectionType = @Certification";

    public const string SectionOwnerSql =
        "SELECT TOP 1 AssessorId FROM dbo.MsmeSections WHERE Id = @Id AND ZedId = @ZedId AND SectionType = @Certification";

    public const string AssessorNameSql = "SELECT TOP 1 UserName FROM dbo.Users WHERE UserId = @UserId";

    /// <summary>The co-assessor's final submit of a round, unless it is already recorded.</summary>
    public const string CoSubmitSql =
        "UPDATE dbo.MsmeCertifications SET CoSubmittedRound = @Round, CoSubmittedBy = @UserId, CoSubmittedOn = GETDATE(), CoSubmittedRemarks = @Remarks " +
        "WHERE Id = @Id AND CoAssessorId = @UserId";

    public const string CoReopenSql = "UPDATE dbo.MsmeCertifications SET CoSubmittedRound = NULL WHERE Id = @Id";

    internal const string LeadsPart = "The lead assessor does this part. You can change your own parameters only.";
    internal const string NotYours = "This parameter is allotted to the other assessor; only that assessor can change it.";
    internal const string CoDone = "You have already submitted your part of this assessment. Choose \"Edit my part again\" to change it.";
    internal const string NothingForCo = "No parameter is allotted to you here; you can view it.";

    /// <summary>The case has a second assessor.</summary>
    private static bool HasCo(RemoteRecord r) => !string.IsNullOrWhiteSpace(r.CoAssessorId) && !Is(r.CoAssessorId, r.SiteAssessorId?.Trim() ?? "");

    private bool IsCo(RemoteRecord r) => HasCo(r) && Is(r.CoAssessorId, UserId);

    /// <summary>The co-assessor of today has final-submitted the current round.</summary>
    internal static bool CoSubmitted(RemoteRecord r) =>
        r.CoSubmittedRound is { } round && round == (r.NcCount ?? 0) && Is(r.CoSubmittedBy, r.CoAssessorId?.Trim() ?? "");

    private async Task<IReadOnlyList<CoRow>> CoRowsAsync(string zedId, string level, RemoteRecord record, CancellationToken ct) =>
        !HasCo(record) ? [] : await db.QuerySqlAsync<CoRow>(CoPartSql, new
        {
            ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level), NcCount = record.NcCount ?? 0,
            CoAssessorId = AssessmentInput.Ansi(record.CoAssessorId!.Trim(), 100),
        }, ct);

    private async Task<bool> CoRequiredAsync(string zedId, string level, RemoteRecord record, CancellationToken ct) =>
        (await CoRowsAsync(zedId, level, record, ct)).Any(r => r.RequirementId is not null);

    private async Task<CoAssessorPart?> CoPartAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        if (!HasCo(record) || !IsOpen(record)) return null;
        var rows = await CoRowsAsync(zedId, level, record, ct);
        var submitted = CoSubmitted(record);
        return new CoAssessorPart(await AssessorNameAsync(record.CoAssessorId!, ct),
            rows.Select(r => r.SectionCode?.Trim() ?? "").Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            rows.Any(r => r.RequirementId is not null), submitted,
            submitted ? record.CoSubmittedOn?.ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) : null,
            submitted ? NullIfEmpty(record.CoSubmittedRemarks) : null);
    }

    private async Task<string> AssessorNameAsync(string userId, CancellationToken ct) =>
        NullIfEmpty((await db.QuerySqlAsync<string?>(AssessorNameSql, new { UserId = AssessmentInput.Ansi(userId.Trim(), 100) }, ct)).FirstOrDefault()?.Trim())
        ?? userId.Trim();

    /// <summary>403 when the requirement (or, with <paramref name="section"/>, the parameter) belongs to the case's other assessor.</summary>
    private async Task<ObjectResult?> NotOwnAsync(long id, string zedId, string level, RemoteRecord record, CancellationToken ct, bool section = false)
    {
        if (!HasCo(record)) return null;
        var owner = (await db.QuerySqlAsync<string?>(section ? SectionOwnerSql : RequirementOwnerSql,
            new { Id = id, ZedId = AssessmentInput.Ansi(zedId), Certification = AssessmentInput.Ansi(level) }, ct)).FirstOrDefault();
        return Is(owner, record.CoAssessorId!.Trim()) == IsCo(record) ? null : Forbidden(NotYours);
    }

    /// <summary>The lead's final submit waits for the co-assessor's of the round; null when it can go ahead.</summary>
    private async Task<FinalSubmitCheck?> WaitsForCoAsync(string zedId, string level, RemoteRecord record, CancellationToken ct) =>
        HasCo(record) && !CoSubmitted(record) && await CoRequiredAsync(zedId, level, record, ct)
            ? new FinalSubmitCheck(false, $"The co-assessor {await AssessorNameAsync(record.CoAssessorId!, ct)} has not final submitted their parameters on the portal yet. " +
                "You can final submit after that.", false)
            : null;

    /// <summary>The co-assessor's own check: every requirement of the own parameters answered, with its remarks.</summary>
    private async Task<FinalSubmitCheck> CoCheckAsync(string zedId, string level, RemoteRecord record, CancellationToken ct)
    {
        var rows = await CoRowsAsync(zedId, level, record, ct);
        if (NcRoundAnswered(record))
        {
            await SettleRoundRequirementsAsync(zedId, level, record.NcCount!.Value, ct, rows.Where(r => r.RequirementId is not null).Select(r => r.RequirementId!.Value).ToHashSet());
            rows = await CoRowsAsync(zedId, level, record, ct);
        }
        var open = rows.Count(r => r.IsOpen == 1);
        if (open > 0)
            return new FinalSubmitCheck(false, open == 1 ? "1 requirement of your parameters is not answered yet. Please review."
                : $"{open} requirements of your parameters are not answered yet. Please review.", false);
        if (!InNcRound(record))
        {
            var codes = rows.Select(r => (r.SectionCode?.Trim() ?? "") + ".").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var missing = (await RequirementRemarks.MissingAsync(db, zedId, level, record.NcCount ?? 0, site: true, ct))
                .Where(m => codes.Any(c => m.StartsWith(c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (RequirementRemarks.MissingMessage(missing) is { } message) return new FinalSubmitCheck(false, message, false);
        }
        // 2026-12-30 (rule 59): the own Yes answers with their evidence and remarks.
        return await WithYesEvidence(new FinalSubmitCheck(true, null, false), zedId, level, record, ct,
            rows.Where(r => r.RequirementId is not null).Select(r => r.RequirementId!.Value).ToHashSet());
    }

    /// <summary>The co-assessor's final submit: the own part of the round is closed, and the lead can final submit the assessment.</summary>
    private async Task<ActionResult<MessageResponse>> CoFinalSubmitAsync(string zedId, string level, RemoteRecord record, string comments, CancellationToken ct)
    {
        await using (await db.LockAsync(FinalSubmitLock, ct))
        {
            var now = await RecordAsync(zedId, level, ct);
            if (now is null || !IsCo(now) || !IsOpen(now) || CoSubmitted(now) || now.CertificationStatus != record.CertificationStatus || now.NcCount != record.NcCount)
                return this.Problem400("Your part has already been submitted. Please reload the page.");
            await EditLease.RequireAsync(db, Slot(now), UserId, Request, ct);
            var check = await CoCheckAsync(zedId, level, now, ct);
            if (!check.Allowed) return this.Problem400(check.Message!);
            await db.ExecuteSqlAsync(CoSubmitSql, new
            {
                now.Id, Round = now.NcCount ?? 0, UserId = AssessmentInput.Ansi(UserId, 100), Remarks = AssessmentInput.Ansi(comments, 2000),
            }, ct);
        }
        log.LogInformation("Co-assessor {UserId} final-submitted the own part of {ZedId} {Certification} (NC round {Round})", UserId, zedId, level, record.NcCount ?? 0);
        return new MessageResponse("Your part is submitted. The lead assessor can now final submit the assessment.");
    }

    /// <summary>The co-assessor changes the own part again, until the lead has final-submitted the assessment.</summary>
    [HttpPost("final-submit/reopen")]
    public async Task<ActionResult<MessageResponse>> ReopenOwnPart(string zedId, string certification, CancellationToken ct)
    {
        var (level, _, error) = await ForViewer(zedId, certification, ct);
        if (error is not null) return error;
        await using (await db.LockAsync(FinalSubmitLock, ct))
        {
            var now = await RecordAsync(zedId, level!, ct);
            if (now is null || !IsCo(now)) return Forbidden("Only the co-assessor can open this part again.");
            if (!IsOpen(now)) return this.Problem400("The lead assessor has already submitted this assessment. Please reload the page.");
            if (CoSubmitted(now)) await db.ExecuteSqlAsync(CoReopenSql, new { now.Id }, ct);
        }
        log.LogInformation("Co-assessor {UserId} opened the own part of {ZedId} {Certification} again", UserId, zedId, level);
        return new MessageResponse("You can change your part again. Please final submit it when done.");
    }
}
