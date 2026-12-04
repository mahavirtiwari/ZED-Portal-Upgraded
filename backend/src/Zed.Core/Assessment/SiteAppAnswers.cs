using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-04 (the product owner: "In assessor web login he can amend the conformance. Please restrict it to Yes only. If yes
/// selected then only he can change in web to partial or no. In case if partial or no selected he can not make it yes."):
/// the site assessor's own answers in the ZED SA app (migration 0133: MsmeOptions.SaAppAnswer, MsmeRequirements.SaAppConformance),
/// written by SA/SubmitParameter only, are the reference the onsite review on the web is checked against:
/// <list type="bullet">
/// <item>an app Yes can be changed on the web to Partial or No, and back to Yes;</item>
/// <item>an app Partial or No can never be made Yes on the web; Partial and No can be swapped (both are not conforming);</item>
/// <item>a requirement without checkpoints: an app Yes can be lowered to No and back, an app No cannot be made Yes;</item>
/// <item>no app answer (remote assessment, an NC round answered on the web, a database before 0133): no restriction.</item>
/// </list>
/// The reference is always the app's answer, never the web's last change.
/// </summary>
public static class SiteAppAnswers
{
    /// <summary>The app's answers of the unit's checkpoints and requirements, by MsmeOptions.Id and MsmeRequirements.Id.</summary>
    public sealed record Snapshot(IReadOnlyDictionary<long, string> Checkpoints, IReadOnlyDictionary<long, string> Requirements)
    {
        public static readonly Snapshot Empty = new(new Dictionary<long, string>(), new Dictionary<long, string>());

        public string? Checkpoint(long id) => Checkpoints.GetValueOrDefault(id);
        public string? Requirement(long id) => Requirements.GetValueOrDefault(id);
    }

    public const string CheckpointsSql =
        "SELECT CAST(Id AS bigint) AS Id, SaAppAnswer AS Answer FROM dbo.MsmeOptions " +
        "WHERE ZedId = @ZedId AND SectionType = @Certification AND SaAppAnswer IS NOT NULL;";

    public const string RequirementsSql =
        "SELECT CAST(Id AS bigint) AS Id, SaAppConformance AS Answer FROM dbo.MsmeRequirements " +
        "WHERE ZedId = @ZedId AND SectionType = @Certification AND SaAppConformance IS NOT NULL;";

    public sealed class Row
    {
        public long Id { get; init; }
        public string? Answer { get; init; }
    }

    /// <summary>The app's answers of the unit; empty before migration 0133 (the web review is then not restricted).</summary>
    public static async Task<Snapshot> LoadAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        var args = new { ZedId = Ansi(zedId), Certification = Ansi(level) };
        try
        {
            var checkpoints = await db.QuerySqlAsync<Row>(CheckpointsSql, args, ct);
            var requirements = await db.QuerySqlAsync<Row>(RequirementsSql, args, ct);
            return new Snapshot(ToMap(checkpoints, CheckpointAnswers.Normalise), ToMap(requirements, YesNo));
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log.LogWarning(ex, "ZED SA app answers of {ZedId} {Level} not read (is migration 0133 applied?); the web review is not restricted", zedId, level);
            return Snapshot.Empty;
        }
    }

    private static Dictionary<long, string> ToMap(IEnumerable<Row> rows, Func<string?, string?> normalise)
    {
        var map = new Dictionary<long, string>();
        foreach (var r in rows)
            if (normalise(r.Answer) is { } v) map[r.Id] = v;
        return map;
    }

    /// <summary>"Yes" / "No" ("True" / "False" as some app builds send the requirement's conformance), else null.</summary>
    public static string? YesNo(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "yes" or "true" => CheckpointAnswers.Yes,
        "no" or "false" => CheckpointAnswers.No,
        _ => null,
    };

    // ------------------------------------------------------------------ rule

    /// <summary>True when the web may give <paramref name="answer"/> where the app answered <paramref name="app"/>.</summary>
    public static bool Allowed(string? app, string? answer) =>
        !(CheckpointAnswers.Normalise(answer) == CheckpointAnswers.Yes && CheckpointAnswers.Normalise(app) is CheckpointAnswers.Partial or CheckpointAnswers.No);

    /// <summary>The refusal of a checkpoint answer the web may not give, else null.</summary>
    public static string? CheckpointProblem(string optionCode, string? app, string? answer) =>
        Allowed(app, answer) ? null
            : $"Checkpoint {optionCode}: the site assessor answered {CheckpointAnswers.Normalise(app)} in the ZED SA app, so it cannot be changed to Yes on the web. It can be Partial or No.";

    /// <summary>The first refusal among a save's answers (the whole requirement's), else null.</summary>
    public static string? Problem(Snapshot app, IEnumerable<(CheckpointAnswers.Checkpoint Checkpoint, CheckpointAnswers.Answer Answer)> answers) =>
        answers.Select(x => CheckpointProblem(x.Checkpoint.OptionCode, app.Checkpoint(x.Checkpoint.Id), x.Answer.Value)).FirstOrDefault(p => p is not null);

    /// <summary>The refusal of a requirement conformance (no checkpoints) the web may not give, else null.</summary>
    public static string? RequirementProblem(string? app, string? conformance) =>
        Allowed(app, conformance) ? null
            : "The site assessor's conformance in the ZED SA app was No, so it cannot be changed to Yes on the web.";

    // ------------------------------------------------------------------ write (SA/SubmitParameter)

    public static string CheckpointUpdateSql(int i) =>
        $"UPDATE dbo.MsmeOptions SET SaAppAnswer = @Answer{i} WHERE Id = @Id{i} AND ZedId = @ZedId AND SectionType = @Certification;";

    public static string RequirementUpdateSql(int i) =>
        $"UPDATE dbo.MsmeRequirements SET SaAppConformance = @Conformance{i} WHERE Id = @Requirement{i} AND ZedId = @ZedId AND SectionType = @Certification;";

    /// <summary>
    /// Keeps what the app sent (each checkpoint's answer and each requirement's conformance), in one batch after the app's save.
    /// Before migration 0133 nothing is kept and the app's save is not affected.
    /// </summary>
    public static async Task SaveAsync(ISqlExecutor db, string zedId, string level, IEnumerable<CheckpointAnswers.Decision> decisions,
        IEnumerable<(long RequirementId, string? Conformance)> requirements, ILogger log, CancellationToken ct)
    {
        var sql = new System.Text.StringBuilder();
        var p = new DynamicParameters();
        p.Add("ZedId", Ansi(zedId));
        p.Add("Certification", Ansi(level));
        var i = 0;
        foreach (var (c, a) in decisions.SelectMany(d => d.Answers))
        {
            sql.Append(CheckpointUpdateSql(i)).Append('\n');
            p.Add("Id" + i, c.Id);
            p.Add("Answer" + i, Ansi(a.Value, 10));
            i++;
        }
        var j = 0;
        foreach (var (id, conformance) in requirements)
        {
            if (YesNo(conformance) is not { } value) continue;
            sql.Append(RequirementUpdateSql(j)).Append('\n');
            p.Add("Requirement" + j, id);
            p.Add("Conformance" + j, Ansi(value, 10));
            j++;
        }
        if (sql.Length == 0) return;
        try
        {
            await db.ExecuteSqlAsync(sql.ToString(), p, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "ZED SA app answers of {ZedId} {Level} not kept (is migration 0133 applied?)", zedId, level);
        }
    }

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
