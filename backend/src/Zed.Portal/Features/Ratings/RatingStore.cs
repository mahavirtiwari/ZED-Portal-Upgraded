using System.Text.Json;
using Zed.Core.Data;

namespace Zed.Portal.Features.Ratings;

/// <summary>A stored month of an entity (dbo.RatingScores, migration 0130).</summary>
public sealed record RatingScoreRow(
    int Id, DateTime RatingMonth, string EntityType, string EntitySystem, string EntityId, string? EntityName, string? SupervisorId,
    string? StateName, decimal? Overall, decimal? FeedbackScore, int FeedbackCount, decimal? PerformanceScore, decimal? SupervisorScore,
    string? Measures, bool Frozen, DateTime ComputedOn, DateTime? FrozenOn);

/// <summary>A supervisor's stars of a month (dbo.RatingSupervisorScores).</summary>
public sealed record RatingSupervisorRow(
    int Id, DateTime RatingMonth, string EntityType, string EntitySystem, string EntityId, byte Stars, string? Comment, string RatedBy,
    string? RatedByName, DateTime RatedOn);

public sealed record RatingWeightRow(string EntityType, int FeedbackWeight, int PerformanceWeight, int SupervisorWeight, string? UpdatedBy, DateTime? UpdatedOn);

public sealed record RatingMeasureRow(string EntityType, string MeasureKey, bool Enabled, int Weight, string? UpdatedBy, DateTime? UpdatedOn);

/// <summary>The Admin's weights of every type: the sources and the measures within performance.</summary>
public sealed class RatingSettings
{
    public required IReadOnlyDictionary<string, SourceWeights> Sources { get; init; }

    /// <summary>(type, measure) → (enabled, weight).</summary>
    public required IReadOnlyDictionary<(string Type, string Measure), (bool Enabled, int Weight)> Measures { get; init; }

    public SourceWeights SourcesOf(string type) => Sources.GetValueOrDefault(type) ?? SourceWeights.Default;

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
        "PerformanceScore, SupervisorScore, Measures, Frozen, ComputedOn, FrozenOn";

    public const string WeightsSql =
        "SELECT EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight, UpdatedBy, UpdatedOn FROM ZEDCS_V2_LIVE.dbo.RatingWeights;";

    public const string MeasuresSql =
        "SELECT EntityType, MeasureKey, Enabled, Weight, UpdatedBy, UpdatedOn FROM ZEDCS_V2_LIVE.dbo.RatingMeasures;";

    public const string SaveWeightSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingWeights SET FeedbackWeight = @Feedback, PerformanceWeight = @Performance, SupervisorWeight = @Supervisor,
            UpdatedBy = @UserId, UpdatedOn = SYSDATETIME() WHERE EntityType = @Type;
        IF @@ROWCOUNT = 0
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingWeights (EntityType, FeedbackWeight, PerformanceWeight, SupervisorWeight, UpdatedBy, UpdatedOn)
            VALUES (@Type, @Feedback, @Performance, @Supervisor, @UserId, SYSDATETIME());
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

    /// <summary>The current-month rows of a supervisor's team (by SupervisorId) or of a set of types (the Admin's).</summary>
    public const string TeamMonthSql = "SELECT " + ScoreColumns + " FROM ZEDCS_V2_LIVE.dbo.RatingScores " +
        "WHERE RatingMonth = @Month AND EntityType IN @Types;";

    /// <summary>
    /// The engine's write: an open (not frozen) month is replaced; a frozen one is never touched; a new one is added.
    /// </summary>
    public const string UpsertSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.RatingScores SET EntityName = @EntityName, SupervisorId = @SupervisorId, StateName = @StateName, Overall = @Overall,
            FeedbackScore = @FeedbackScore, FeedbackCount = @FeedbackCount, PerformanceScore = @PerformanceScore, SupervisorScore = @SupervisorScore,
            Measures = @Measures, ComputedOn = SYSDATETIME()
        WHERE EntityType = @EntityType AND EntitySystem = @EntitySystem AND EntityId = @EntityId AND RatingMonth = @RatingMonth AND Frozen = 0;
        IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM ZEDCS_V2_LIVE.dbo.RatingScores
                                          WHERE EntityType = @EntityType AND EntitySystem = @EntitySystem AND EntityId = @EntityId AND RatingMonth = @RatingMonth)
            INSERT INTO ZEDCS_V2_LIVE.dbo.RatingScores (RatingMonth, EntityType, EntitySystem, EntityId, EntityName, SupervisorId, StateName, Overall,
                FeedbackScore, FeedbackCount, PerformanceScore, SupervisorScore, Measures)
            VALUES (@RatingMonth, @EntityType, @EntitySystem, @EntityId, @EntityName, @SupervisorId, @StateName, @Overall, @FeedbackScore, @FeedbackCount,
                @PerformanceScore, @SupervisorScore, @Measures);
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
        WHERE r.AnsweredOn >= @From AND r.AnsweredOn < @To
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

    public sealed record FeedbackCommentRow(byte Stars, string? Comment, DateTime AnsweredOn);

    // ------------------------------------------------------------------ complaints

    public const string ComplaintsSql = """
        SELECT AboutKind, AboutSystem, LTRIM(RTRIM(AboutUserId)) AS AboutUserId, COUNT(*) AS N
        FROM ZEDCS_V2_LIVE.dbo.FeedbackTickets
        WHERE Category = 'Complaint' AND AboutUserId IS NOT NULL AND AboutKind IS NOT NULL AND AboutSystem IS NOT NULL
          AND OpenedOn >= @From AND OpenedOn < @To
        GROUP BY AboutKind, AboutSystem, LTRIM(RTRIM(AboutUserId));
        """;

    public sealed record ComplaintRow(string AboutKind, string AboutSystem, string AboutUserId, int N);

    public const string TicketSql =
        "SELECT Id, ZedId, Category, AboutKind, AboutSystem, AboutUserId FROM ZEDCS_V2_LIVE.dbo.FeedbackTickets WHERE Id = @Id;";

    public sealed record TicketRow(int Id, string ZedId, string Category, string? AboutKind, string? AboutSystem, string? AboutUserId);

    /// <summary>The entities the unit's feedback was asked about (the complaint picker's first options).</summary>
    public const string TicketSubjectsSql = """
        SELECT DISTINCT s.SubjectKind, s.SubjectSystem, LTRIM(RTRIM(s.UserId)) AS UserId, s.UserName
        FROM ZEDCS_V2_LIVE.dbo.FeedbackSubjects s
        JOIN ZEDCS_V2_LIVE.dbo.FeedbackDue d ON d.Id = s.DueId
        WHERE d.ZedId = @ZedId;
        """;

    public sealed record TicketSubjectRow(string SubjectKind, string SubjectSystem, string UserId, string? UserName);

    public const string SetAboutSql = """
        UPDATE ZEDCS_V2_LIVE.dbo.FeedbackTickets SET AboutKind = @Kind, AboutSystem = @System, AboutUserId = @UserId, AboutSetBy = @SetBy,
            AboutSetOn = CASE WHEN @UserId IS NULL THEN NULL ELSE SYSDATETIME() END
        WHERE Id = @Id AND Category = 'Complaint';
        """;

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
        foreach (var w in weights)
            if (RatingCatalog.IsType(w.EntityType)) sources[w.EntityType] = new SourceWeights(w.FeedbackWeight, w.PerformanceWeight, w.SupervisorWeight);
        var map = new Dictionary<(string, string), (bool, int)>();
        foreach (var m in measures)
            if (RatingCatalog.IsType(m.EntityType) && RatingCatalog.MeasuresOf(m.EntityType).Contains(m.MeasureKey))
                map[(m.EntityType, m.MeasureKey)] = (m.Enabled, m.Weight);
        return new RatingSettings { Sources = sources, Measures = map };
    }
}
