using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Portal.Features.Ratings;

/// <summary>A stored month of an entity (dbo.RatingScores, migration 0130).</summary>
/// <param name="CaseCount">2026-12-15 (0178): the cases (applications) the month's score is based on; null = stored before 0178.</param>
public sealed record RatingScoreRow(
    int Id, DateTime RatingMonth, string EntityType, string EntitySystem, string EntityId, string? EntityName, string? SupervisorId,
    string? StateName, decimal? Overall, decimal? FeedbackScore, int FeedbackCount, decimal? PerformanceScore, decimal? SupervisorScore,
    string? Measures, bool Frozen, DateTime ComputedOn, DateTime? FrozenOn, int? CaseCount = null);

/// <summary>A supervisor's stars of a month (dbo.RatingSupervisorScores).</summary>
public sealed record RatingSupervisorRow(
    int Id, DateTime RatingMonth, string EntityType, string EntitySystem, string EntityId, byte Stars, string? Comment, string RatedBy,
    string? RatedByName, DateTime RatedOn);

/// <param name="MinimumCases">2026-12-15 (0178): the cases a month needs before its score counts; null = <see cref="RatingCatalog.DefaultMinimumCases"/>.</param>
public sealed record RatingWeightRow(string EntityType, int FeedbackWeight, int PerformanceWeight, int SupervisorWeight, string? UpdatedBy, DateTime? UpdatedOn,
    int? MinimumCases);

public sealed record RatingMeasureRow(string EntityType, string MeasureKey, bool Enabled, int Weight, string? UpdatedBy, DateTime? UpdatedOn);

/// <summary>The Admin's weights of every type: the sources and the measures within performance.</summary>
public sealed class RatingSettings
{
    public required IReadOnlyDictionary<string, SourceWeights> Sources { get; init; }

    /// <summary>(type, measure) → (enabled, weight).</summary>
    public required IReadOnlyDictionary<(string Type, string Measure), (bool Enabled, int Weight)> Measures { get; init; }

    public SourceWeights SourcesOf(string type) => Sources.GetValueOrDefault(type) ?? SourceWeights.Default;

    /// <summary>2026-12-15: per type, the cases a month needs before its score counts.</summary>
    public IReadOnlyDictionary<string, int> MinimumCases { get; init; } = new Dictionary<string, int>();

    /// <summary>2026-12-15: the days an assessor has to review a unit's NC reply.</summary>
    public int NcReviewDays { get; init; } = RatingCatalog.DefaultNcReviewDays;

    public int MinimumOf(string type) => MinimumCases.TryGetValue(type, out var m) ? m : RatingCatalog.DefaultMinimumCases;

    /// <summary>The overall a month shows: none while it has fewer cases than the type's minimum (a month stored before 0178 keeps its own).</summary>
    public decimal? Gate(string type, decimal? overall, int? cases) => cases is { } n && n < MinimumOf(type) ? null : overall;

    public (bool Enabled, int Weight) MeasureOf(string type, string measure) => Measures.TryGetValue((type, measure), out var m) ? m : (false, 0);
}

/// <summary>
/// The SQL of the module. Three-part names (ZEDCS_V2_LIVE.dbo.X): the tables are main's, and the Consultancy and Surveillance hosts
/// read and write them from their own connection (the card and "Rate my team" of their logins), as the allotment history already is.
/// </summary>
public static class RatingStore
{
    public const string ScoreColumns =
        "Id, RatingMonth, EntityType, EntitySystem, EntityId, EntityName, SupervisorId, StateName, Overall, FeedbackScore, FeedbackCount, " +
        "PerformanceScore, SupervisorScore, Measures, Frozen, ComputedOn, FrozenOn, CaseCount";

    public const string WeightsSql =
        "SELECT EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight, UpdatedBy, UpdatedOn, MinimumCases FROM ZEDCS_V2_LIVE.dbo.RatingWeights;";

    /// <summary>2026-12-15: a setting of the module on main (V4Settings; the NC review days).</summary>
    public const string SettingSql = "SELECT TOP (1) SettingValue FROM ZEDCS_V2_LIVE.dbo.V4Settings WHERE SettingKey = @Key;";

    public const string MeasuresSql =
        "SELECT EntityType, MeasureKey, Enabled, Weight, UpdatedBy, UpdatedOn FROM ZEDCS_V2_LIVE.dbo.RatingMeasures;";

    public const string SaveWeightSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingWeights SET FeedbackWeight = @Feedback, PerformanceWeight = @Performance, SupervisorWeight = @Supervisor,
            MinimumCases = @MinimumCases, UpdatedBy = @UserId, UpdatedOn = SYSDATETIME() WHERE EntityType = @Type;
        IF @@ROWCOUNT = 0
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingWeights (EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight, MinimumCases, UpdatedBy, UpdatedOn)
            VALUES (@Type, @Feedback, @Performance, @Supervisor, @MinimumCases, @UserId, SYSDATETIME());
        """;

    public const string SaveMeasureSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingMeasures SET Enabled = @Enabled, Weight = @Weight, UpdatedBy = @UserId, UpdatedOn = SYSDATETIME()
        WHERE EntityType = @Type AND MeasureKey = @Measure;
        IF @@ROWCOUNT = 0
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingMeasures (EntityType, MeasureKey, Enabled, Weight, UpdatedBy, UpdatedOn)
            VALUES (@Type, @Measure, @Enabled, @Weight, @UserId, SYSDATETIME());
        """;

    /// <summary>Every row of a month (all types).</summary>
    public const string MonthSql = "SELECT " + ScoreColumns + " FROM ZEDCS_V2_LIVE.dbo.RatingScores WHERE RatingMonth = @Month;";

    /// <summary>An entity's months from @From (its card and trend).</summary>
    public const string EntitySql = "SELECT " + ScoreColumns + " FROM ZEDCS_V2_LIVE.dbo.RatingScores " +
        "WHERE EntityType = @Type AND EntitySystem = @System AND EntityId = @EntityId AND RatingMonth >= @From ORDER BY RatingMonth;";

    /// <summary>2026-12-15: the rows of a range of months of a set of types (the leaderboard's "From – To").</summary>
    public const string RangeSql = "SELECT " + ScoreColumns + " FROM ZEDCS_V2_LIVE.dbo.RatingScores " +
        "WHERE RatingMonth >= @From AND RatingMonth <= @To AND EntityType IN @Types;";

    /// <summary>The current-month rows of a supervisor's team (by SupervisorId) or of a set of types (the Admin's).</summary>
    public const string TeamMonthSql = "SELECT " + ScoreColumns + " FROM ZEDCS_V2_LIVE.dbo.RatingScores " +
        "WHERE RatingMonth = @Month AND EntityType IN @Types;";

    /// <summary>
    /// The engine's write: an open (not frozen) month is replaced; a frozen one is never touched; a new one is added.
    /// </summary>
    public const string UpsertSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingScores SET EntityName = @EntityName, SupervisorId = @SupervisorId, StateName = @StateName, Overall = @Overall,
            FeedbackScore = @FeedbackScore, FeedbackCount = @FeedbackCount, PerformanceScore = @PerformanceScore, SupervisorScore = @SupervisorScore,
            Measures = @Measures, CaseCount = @CaseCount, ComputedOn = SYSDATETIME()
        WHERE EntityType = @EntityType AND EntitySystem = @EntitySystem AND EntityId = @EntityId AND RatingMonth = @RatingMonth AND Frozen = 0;
        IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.RatingScores
                                          WHERE EntityType = @EntityType AND EntitySystem = @EntitySystem AND EntityId = @EntityId AND RatingMonth = @RatingMonth)
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingScores (RatingMonth, EntityType, EntitySystem, EntityId, EntityName, SupervisorId, StateName, Overall,
                FeedbackScore, FeedbackCount, PerformanceScore, SupervisorScore, Measures, CaseCount)
            VALUES (@RatingMonth, @EntityType, @EntitySystem, @EntityId, @EntityName, @SupervisorId, @StateName, @Overall, @FeedbackScore, @FeedbackCount,
                @PerformanceScore, @SupervisorScore, @Measures, @CaseCount);
        """;

    /// <summary>A recombination (weights or a supervisor's stars changed): only the combined figures of an open month.</summary>
    public const string RecombineSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingScores SET Overall = @Overall, PerformanceScore = @PerformanceScore, SupervisorScore = @SupervisorScore,
            Measures = @Measures
        WHERE Id = @Id AND Frozen = 0;
        """;

    public const string SupervisorMonthSql =
        "SELECT Id, RatingMonth, EntityType, EntitySystem, EntityId, Stars, Comment, RatedBy, RatedByName, RatedOn " +
        "FROM ZEDCS_V2_LIVE.dbo.RatingSupervisorScores WHERE RatingMonth = @Month;";

    public const string SupervisorEntitySql =
        "SELECT Id, RatingMonth, EntityType, EntitySystem, EntityId, Stars, Comment, RatedBy, RatedByName, RatedOn " +
        "FROM ZEDCS_V2_LIVE.dbo.RatingSupervisorScores WHERE EntityType = @Type AND EntitySystem = @System AND EntityId = @EntityId AND RatingMonth >= @From " +
        "ORDER BY RatingMonth DESC;";

    /// <summary>A supervisor's stars of the month: one row per entity and month, the last save wins.</summary>
    public const string SaveSupervisorSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingSupervisorScores SET Stars = @Stars, Comment = @Comment, RatedBy = @RatedBy, RatedByName = @RatedByName,
            RatedOn = SYSDATETIME()
        WHERE EntityType = @EntityType AND EntitySystem = @EntitySystem AND EntityId = @EntityId AND RatingMonth = @RatingMonth;
        IF @@ROWCOUNT = 0
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingSupervisorScores (RatingMonth, EntityType, EntitySystem, EntityId, Stars, Comment, RatedBy, RatedByName)
            VALUES (@RatingMonth, @EntityType, @EntitySystem, @EntityId, @Stars, @Comment, @RatedBy, @RatedByName);
        """;

    // ------------------------------------------------------------------ feedback (anonymous: averages, counts; comment text for the Admin)

    /// <summary>The month's answers about each entity (AnsweredOn is UTC; the month is IST: @From / @To are its bounds in UTC).</summary>
    public const string FeedbackSql = """
        SELECT s.SubjectKind, s.SubjectSystem, LTRIM(RTRIM(s.UserId)) AS UserId, COUNT(*) AS Answers, CAST(AVG(CAST(r.Stars AS decimal(6, 2))) AS decimal(6, 2)) AS Average
        FROM ZEDCS_V2_LIVE.dbo.FeedbackResponses r
        JOIN ZEDCS_V2_LIVE.dbo.FeedbackSubjects s ON s.DueId = r.DueId
        WHERE r.AnsweredOn >= @From AND r.AnsweredOn < @To AND r.Stars IS NOT NULL
        GROUP BY s.SubjectKind, s.SubjectSystem, LTRIM(RTRIM(s.UserId));
        """;

    public sealed record FeedbackRow(string SubjectKind, string SubjectSystem, string UserId, int Answers, decimal Average);

    /// <summary>The Admin's view of the comments about an entity (no unit, no ZED ID: the feedback stays anonymous).</summary>
    public const string FeedbackCommentsSql = """
        SELECT TOP (100) r.Stars, r.Comment, r.AnsweredOn
        FROM ZEDCS_V2_LIVE.dbo.FeedbackResponses r
        JOIN ZEDCS_V2_LIVE.dbo.FeedbackSubjects s ON s.DueId = r.DueId
        WHERE s.SubjectKind = @Kind AND s.SubjectSystem = @System AND LTRIM(RTRIM(s.UserId)) = @UserId AND r.AnsweredOn >= @From
          AND NULLIF(LTRIM(r.Comment), N'') IS NOT NULL
        ORDER BY r.AnsweredOn DESC;
        """;

    /// <remarks>2026-12-09: Stars may be empty (a form without a star rating, migration 0152).</remarks>
    public sealed record FeedbackCommentRow(byte? Stars, string? Comment, DateTime AnsweredOn);

    // ------------------------------------------------------------------ helpers

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string MeasuresJson(IEnumerable<MeasureResult> measures) => JsonSerializer.Serialize(measures, Json);

    public static IReadOnlyList<MeasureResult> ParseMeasures(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<MeasureResult>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static async Task<RatingSettings> SettingsAsync(ISqlExecutor db, CancellationToken ct)
    {
        var weights = await db.QuerySqlAsync<RatingWeightRow>(WeightsSql, null, ct);
        var measures = await db.QuerySqlAsync<RatingMeasureRow>(MeasuresSql, null, ct);
        var sources = RatingCatalog.Types.ToDictionary(t => t, t => t == RatingCatalog.OperationAdmin ? new SourceWeights(0, 60, 40) : SourceWeights.Default);
        var minimum = new Dictionary<string, int>();
        foreach (var w in weights)
        {
            if (!RatingCatalog.IsType(w.EntityType)) continue;
            sources[w.EntityType] = new SourceWeights(w.FeedbackWeight, w.PerformanceWeight, w.SupervisorWeight);
            if (w.MinimumCases is { } n) minimum[w.EntityType] = n;
        }
        var map = new Dictionary<(string, string), (bool, int)>();
        foreach (var m in measures)
            if (RatingCatalog.IsType(m.EntityType) && RatingCatalog.MeasuresOf(m.EntityType).Contains(m.MeasureKey))
                map[(m.EntityType, m.MeasureKey)] = (m.Enabled, m.Weight);
        var days = (await db.QuerySqlAsync<string>(SettingSql, new { Key = RatingCatalog.NcReviewDaysKey }, ct)).FirstOrDefault();
        return new RatingSettings { Sources = sources, Measures = map, MinimumCases = minimum, NcReviewDays = ParseDays(days) };
    }

    /// <summary>The stored NC review days (1-60), else the default.</summary>
    public static int ParseDays(string? stored) =>
        int.TryParse(stored, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 60
            ? d : RatingCatalog.DefaultNcReviewDays;

    /// <summary>
    /// 2026-12-15: a range of months as one figure (the pages' "From – To"): the overall, sources and measure scores averaged over the
    /// months that have them, the counts added up; final only when every month is.
    /// </summary>
    public static RatingScoreRow? Combine(IReadOnlyList<RatingScoreRow> months)
    {
        if (months.Count == 0) return null;
        if (months.Count == 1) return months[0];
        static decimal? Avg(IEnumerable<decimal?> values)
        {
            var list = values.Where(v => v is not null).Select(v => v!.Value).ToList();
            return list.Count == 0 ? null : RatingMath.Clamp(list.Average());
        }
        var latest = months.OrderBy(m => m.RatingMonth).Last();
        var answers = months.Sum(m => m.FeedbackCount);
        decimal? feedback = answers == 0 ? Avg(months.Select(m => m.FeedbackScore))
            : months.Any(m => m.FeedbackScore is not null && m.FeedbackCount > 0)
                ? RatingMath.Clamp(months.Where(m => m.FeedbackScore is not null && m.FeedbackCount > 0).Sum(m => m.FeedbackScore!.Value * m.FeedbackCount)
                    / months.Where(m => m.FeedbackScore is not null && m.FeedbackCount > 0).Sum(m => m.FeedbackCount))
                : null;
        var measures = months.SelectMany(m => ParseMeasures(m.Measures)).GroupBy(m => m.Key)
            .Select(g =>
            {
                var last = g.Last();
                var avgDays = g.Where(x => x.Average is not null).Select(x => x.Average!.Value).ToList();
                return last with
                {
                    Score = Avg(g.Select(x => x.Score)), Count = g.Sum(x => x.Count), Of = g.Sum(x => x.Of),
                    Average = avgDays.Count == 0 ? null : Math.Round(avgDays.Average(), 1),
                };
            }).ToList();
        int? cases = months.Any(m => m.CaseCount is not null) ? months.Sum(m => m.CaseCount ?? 0) : null;
        return latest with
        {
            Id = 0, Overall = Avg(months.Select(m => m.Overall)), FeedbackScore = feedback, FeedbackCount = answers,
            PerformanceScore = Avg(months.Select(m => m.PerformanceScore)), SupervisorScore = Avg(months.Select(m => m.SupervisorScore)),
            Measures = MeasuresJson(measures), Frozen = months.All(m => m.Frozen), ComputedOn = months.Max(m => m.ComputedOn), CaseCount = cases,
        };
    }
}
