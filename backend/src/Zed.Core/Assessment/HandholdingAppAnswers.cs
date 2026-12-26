using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-04 (the user: "In consultant web login, also after submission of case to mobile app, he can change the conformant
/// only from yes to lower, means partial or no. He can't change from partial to yes or no to yes. Same logic as site
/// assessment."): the handholding consultant's own checkpoint answers in the ZED Consultant app (migration 0135:
/// MsmeOptions.HhAppAnswer, HhAppReview1, HhAppReview2), written by the app's save only (<see cref="HandholdingCheckpoints.SaveAsync"/>
/// without <c>fromWeb</c>), are the reference the milestone page's answers are checked against, with the rule of
/// <see cref="SiteAppAnswers"/>:
/// <list type="bullet">
/// <item>an app Yes can be changed on the page to Partial or No, and back to Yes;</item>
/// <item>an app Partial or No can never be made Yes on the page; Partial and No can be swapped (both are not conforming);</item>
/// <item>no app answer yet (or a database before 0135): no restriction.</item>
/// </list>
/// Each stage keeps its own copy: the baseline (milestone 1) and the progress reviews 1 and 2 (milestones 2 and 3). The
/// requirement's conformance at the reviews (IsProposedActivityCompleted / 2) is written by the app only; the baseline's (SaConformance)
/// follows the checkpoints also when they are answered on the page (2026-12-26, <see cref="HandholdingCheckpoints.ConformanceSql"/>).
/// </summary>
public static class HandholdingAppAnswers
{
    /// <summary>The MsmeOptions column that keeps the app's answer of a handholding stage, else null.</summary>
    public static string? Column(CheckpointAnswers.Stage stage) => stage switch
    {
        CheckpointAnswers.Stage.Baseline => "HhAppAnswer",
        CheckpointAnswers.Stage.Review1 => "HhAppReview1",
        CheckpointAnswers.Stage.Review2 => "HhAppReview2",
        _ => null,
    };

    /// <summary>The app's answers of a stage for the unit's checkpoints (MsmeOptions.Id); constant per stage.</summary>
    public static string LoadSql(CheckpointAnswers.Stage stage) => Column(stage) is { } column
        ? $"SELECT CAST(Id AS bigint) AS Id, {column} AS Answer FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = @Certification AND {column} IS NOT NULL;"
        : throw new ArgumentOutOfRangeException(nameof(stage));

    public static string UpdateSql(CheckpointAnswers.Stage stage, int i) => Column(stage) is { } column
        ? $"UPDATE dbo.MsmeOptions SET {column} = @Answer{i} WHERE Id = @Id{i} AND ZedId = @ZedId AND SectionType = @Certification;"
        : throw new ArgumentOutOfRangeException(nameof(stage));

    /// <summary>The app's answers of the stage by MsmeOptions.Id; empty for a stage without a copy and before migration 0135.</summary>
    public static async Task<IReadOnlyDictionary<long, string>> LoadAsync(ISqlExecutor db, string zedId, string level, CheckpointAnswers.Stage stage,
        ILogger log, CancellationToken ct)
    {
        if (Column(stage) is null) return new Dictionary<long, string>();
        try
        {
            var rows = await db.QuerySqlAsync<SiteAppAnswers.Row>(LoadSql(stage), new { ZedId = Ansi(zedId), Certification = Ansi(level) }, ct);
            var map = new Dictionary<long, string>();
            foreach (var r in rows)
                if (CheckpointAnswers.Normalise(r.Answer) is { } v) map[r.Id] = v;
            return map;
        }
        catch (Exception ex) when (ex is DbException or System.Data.DataException or InvalidCastException or FormatException)
        {
            log.LogWarning(ex, "Consultant app answers of {ZedId} {Level} ({Stage}) not read (is migration 0135 applied?); the milestone page is not restricted",
                zedId, level, stage);
            return new Dictionary<long, string>();
        }
    }

    /// <summary>The refusal of a checkpoint answer the page may not give, else null.</summary>
    public static string? CheckpointProblem(string optionCode, string? app, string? answer) =>
        SiteAppAnswers.Allowed(app, answer) ? null
            : $"Checkpoint {optionCode}: the consultant answered {CheckpointAnswers.Normalise(app)} in the ZED Consultant app, so it cannot be raised to Yes on the web. It can be Partial or No.";

    /// <summary>Every refusal among a save's answers (one line each), else null.</summary>
    public static string? Problem(IReadOnlyDictionary<long, string> app, IEnumerable<(CheckpointAnswers.Checkpoint Checkpoint, CheckpointAnswers.Answer Answer)> answers)
    {
        var problems = answers.Select(x => CheckpointProblem(x.Checkpoint.OptionCode, app.GetValueOrDefault(x.Checkpoint.Id), x.Answer.Value))
            .Where(p => p is not null).ToList();
        return problems.Count == 0 ? null : string.Join("\n", problems);
    }

    /// <summary>
    /// Keeps what the app sent for the stage (each checkpoint's answer), in one batch after the app's save. Before migration 0135
    /// nothing is kept and the app's save is not affected.
    /// </summary>
    public static async Task SaveAsync(ISqlExecutor db, string zedId, string level, CheckpointAnswers.Stage stage, CheckpointAnswers.Decision decision,
        ILogger log, CancellationToken ct)
    {
        if (Column(stage) is null || decision.Answers.Count == 0) return;
        var sql = new System.Text.StringBuilder();
        var p = new DynamicParameters();
        p.Add("ZedId", Ansi(zedId));
        p.Add("Certification", Ansi(level));
        for (var i = 0; i < decision.Answers.Count; i++)
        {
            var (c, a) = decision.Answers[i];
            sql.Append(UpdateSql(stage, i)).Append('\n');
            p.Add("Id" + i, c.Id);
            p.Add("Answer" + i, Ansi(a.Value, 10));
        }
        try
        {
            await db.ExecuteSqlAsync(sql.ToString(), p, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Consultant app answers of {ZedId} {Level} ({Stage}) not kept (is migration 0135 applied?)", zedId, level, stage);
        }
    }

    private static DbString Ansi(string? value, int length = 50) => new() { Value = value, IsAnsi = true, Length = length };
}
