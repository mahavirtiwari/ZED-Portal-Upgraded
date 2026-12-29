using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Zed.Core.Data;

namespace Zed.Core.Forms;

/// <summary>
/// A question of the ESG checklist. <paramref name="Id"/> is the code the answers are stored under (null: a new
/// question, given the next free code on save). A top-level question is a single choice; its follow-ups are shown when
/// the answer is <see cref="EsgFollowUp.ShowOn"/> (Yes or No: the answers have one "if yes" and one "if no" column).
/// </summary>
/// <param name="Levels">2026-12-04: the certification levels it is asked for (level codes); null or empty = every level.</param>
/// <param name="Sectors">2026-12-04: the sectors of the units it is asked of (Manufacturing, Services); null or empty = both.</param>
/// <param name="NicSectors">2026-12-04: the NIC 2-digit sectors of the units it is asked of; null or empty = every NIC sector.</param>
/// <param name="Disabled">
/// 2026-12-04 (the owner: "keep option for disable in place of remove"): kept in the checklist at its place with its code,
/// but not served to the apps; the answers already given keep it. Enabled again by the Admin.
/// </param>
public sealed record EsgQuestion(int? Id, string Question, IReadOnlyList<string> Options, IReadOnlyList<EsgFollowUp> FollowUps,
    IReadOnlyList<string>? Levels = null, IReadOnlyList<string>? Sectors = null, IReadOnlyList<string>? NicSectors = null, bool Disabled = false)
{
    /// <summary>
    /// Asked of this unit: enabled, and its level, sector and NIC sector among the question's (an empty list = all). No unit
    /// (an app build that does not say who asks): every enabled question. A sector or NIC sector not known: that limit does
    /// not apply (as the App Forms' fields).
    /// </summary>
    public bool AppliesTo(EsgUnit? unit) =>
        !Disabled
        && (unit is null
            || ((Levels is not { Count: > 0 } || Levels.Contains(unit.Level, StringComparer.OrdinalIgnoreCase))
                && (Sectors is not { Count: > 0 } || unit.Sector is null || Sectors.Contains(unit.Sector, StringComparer.OrdinalIgnoreCase))
                && (NicSectors is not { Count: > 0 } || unit.NicSector is null || NicSectors.Contains(unit.NicSector, StringComparer.Ordinal))));
}

/// <summary>
/// The unit the checklist is served to (2026-12-04): the level of the certification it fills it for (BronzeSurveillance
/// counts as Bronze), its sector (Msme.Activity, Manufacturing or Services; else the type of its NIC sector in dbo.Sectors)
/// and its NIC 2-digit sector (LEFT(Msme.TwoDigitActivity, 2)), from its registration / basic information.
/// </summary>
public sealed record EsgUnit(string Level, string? Sector, string? NicSector)
{
    /// <summary>
    /// 2026-12-30 (migration 0307, the user on rule 47: changed questions are for units that pay after the change): the Admin's checklist
    /// as it was when the case was paid (MsmeCertifications.PaidEsgChecklist): empty = the standard checklist; null = no copy (not paid
    /// yet, or before 0307): the checklist now.
    /// </summary>
    public IReadOnlyList<EsgChecklistRow>? Paid { get; init; }

    /// <summary>The case's copy: the newest record of the unit's level.</summary>
    public const string PaidSql =
        "SELECT TOP 1 PaidEsgChecklist FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC;";

    private static readonly JsonSerializerOptions PaidJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The copy as dbo.FN_V4_PAID_ESG_CHECKLIST writes it; null when there is none or it cannot be read.</summary>
    public static IReadOnlyList<EsgChecklistRow>? ParsePaid(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<List<EsgChecklistRow>>(json, PaidJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public const string Sql =
        "SELECT TOP 1 M.Activity, M.TwoDigitActivity, " +
        "(SELECT TOP 1 S.SectorType FROM dbo.Sectors S WHERE LTRIM(RTRIM(S.SectorCode)) = LEFT(LTRIM(M.TwoDigitActivity), 2)) AS SectorType " +
        "FROM dbo.Msme M WHERE M.ZedId = @ZedId;";

    /// <summary>Manufacturing or Services as written in <see cref="EsgChecklistRules.Sectors"/>, or null.</summary>
    public static string? SectorOf(string? value)
    {
        var v = value?.Trim() ?? "";
        if (v.StartsWith("Manuf", StringComparison.OrdinalIgnoreCase)) return EsgChecklistRules.Sectors[0];
        if (v.StartsWith("Serv", StringComparison.OrdinalIgnoreCase)) return EsgChecklistRules.Sectors[1];
        return null;
    }

    /// <summary>The unit of a request; its sectors null when they cannot be read (then those limits do not apply).</summary>
    public static async Task<EsgUnit> ForAsync(ISqlExecutor db, string zedId, string certificationType, ILogger log, CancellationToken ct)
    {
        EsgUnitRow? row = null;
        try
        {
            row = (await db.QuerySqlAsync<EsgUnitRow>(Sql, new { ZedId = zedId }, ct)).FirstOrDefault();
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "The sector of {ZedId} could not be read; the ESG checklist is served without the sector limits.", zedId);
        }
        IReadOnlyList<EsgChecklistRow>? paid = null;
        try
        {
            paid = ParsePaid((await db.QuerySqlAsync<string?>(PaidSql, new
            {
                ZedId = new DbString { Value = zedId.Trim(), IsAnsi = true, Length = 50 },
                Certification = new DbString { Value = AppFormUnit.LevelOf(certificationType), IsAnsi = true, Length = 50 },
            }, ct)).FirstOrDefault());
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "The paid ESG checklist of {ZedId} could not be read (is migration 0307 applied?); the checklist now is served.", zedId);
        }
        // Admin review (2026-12-18): the type of the unit's NIC sector (Master → Sectors) first, then its Udyam activity, as the
        // allotment and the fees read it (UserSectorActivity.UnitCategory); it was the other way round.
        return new EsgUnit(AppFormUnit.LevelOf(certificationType), SectorOf(row?.SectorType) ?? SectorOf(row?.Activity), AppFormUnit.SectorOf(row?.TwoDigitActivity)) { Paid = paid };
    }

    /// <summary>The unit an app names (GetEsgChecklist?zedId=…&amp;certificationType=…), or null when it names none.</summary>
    public static async Task<EsgUnit?> OfRequestAsync(ISqlExecutor db, string? zedId, string? certificationType, ILogger log, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(certificationType) || zedId.Length > 50 || certificationType.Length > 50
            ? null
            : await ForAsync(db, zedId.Trim(), certificationType, log, ct);
}

/// <summary>A unit's registration as <see cref="EsgUnit.Sql"/> reads it.</summary>
public sealed record EsgUnitRow(string? Activity, string? TwoDigitActivity, string? SectorType);

/// <summary>A follow-up question: a single choice or a text box (<see cref="EsgChecklistRules.Types"/>).</summary>
public sealed record EsgFollowUp(int? Id, string ShowOn, string Question, string Type, IReadOnlyList<string> Options);

public sealed record EsgSection(string Title, IReadOnlyList<EsgQuestion> Questions);

/// <summary>The checklist: always two sections, the ESG one and the Social / OHS one (the apps send them as two lists).</summary>
public sealed record EsgChecklistDefinition(IReadOnlyList<EsgSection> Sections)
{
    /// <summary>The checklist as a unit gets it: both sections, with only the questions asked of it (<see cref="EsgQuestion.AppliesTo"/>).</summary>
    public EsgChecklistDefinition For(EsgUnit? unit) =>
        new(Sections.Select(s => s with { Questions = s.Questions.Where(q => q.AppliesTo(unit)).ToList() }).ToList());
}

/// <summary>The Admin's checklist as stored (dbo.V4EsgChecklist, migration 0022).</summary>
public sealed record EsgChecklistRow(int Revision, string ChecklistJson, string? UpdatedBy, DateTime? UpdatedOn);

/// <summary>The checklist the apps get: the Admin's, or the standard one.</summary>
public sealed record EffectiveEsgChecklist(EsgChecklistDefinition Definition, bool Customised, string Version, string? UpdatedBy, DateTime? UpdatedOn);

/// <summary>What the apps can fill in and send back (mobile/apps/msme/src/esg.ts): the checks of an Admin's checklist.</summary>
public static class EsgChecklistRules
{
    public const string SingleChoice = "single_choice";
    public const string TextBox = "text_box";
    public static readonly string[] Types = [SingleChoice, TextBox];
    public static readonly string[] ShowOnValues = ["Yes", "No"];

    public const int MaxQuestionsPerSection = 50;
    public const int MaxOptions = 6;
    /// <summary>
    /// 2026-12-30 (rule 47): the answers' table keeps a question in varchar(100) (dbo.EsgCheckList.Question). It was 500 here: a unit
    /// asked a longer question could not send its checklist at all, so it could not go on.
    /// </summary>
    public const int MaxQuestionLength = 100;
    /// <summary>A follow-up's column (IfYesQuestion, IfNoQuestion) is varchar(5000).</summary>
    public const int MaxFollowUpLength = 500;
    public const int MaxOptionLength = 50;
    public const int MaxTitleLength = 100;

    /// <summary>The sectors a question can be limited to (dbo.Sectors.SectorType, Msme.Activity).</summary>
    public static readonly string[] Sectors = ["Manufacturing", "Services"];

    /// <summary>
    /// Checks the Admin's checklist and gives the new questions their codes: the next after every code used so far
    /// (the saved and the standard checklist's too), so that a code never names two different questions.
    /// </summary>
    public static (EsgChecklistDefinition? Checklist, string? Error) Check(EsgChecklistDefinition? input, params EsgChecklistDefinition[] earlier) =>
        Check(input, (IReadOnlyList<string>?)null, earlier);

    /// <param name="levels">The certification level codes a question can be limited to (null: any code is taken as given).</param>
    public static (EsgChecklistDefinition? Checklist, string? Error) Check(EsgChecklistDefinition? input, IReadOnlyList<string>? levels,
        params EsgChecklistDefinition[] earlier)
    {
        if (input?.Sections is not { Count: 2 } sections) return (null, "The checklist has two sections: ESG and Social / OHS.");
        var used = new HashSet<int>();
        var next = earlier.SelectMany(Ids).Concat(sections.SelectMany(s => s.Questions ?? []).SelectMany(QuestionIds)).DefaultIfEmpty(0).Max() + 1;
        var result = new List<EsgSection>();
        for (var si = 0; si < sections.Count; si++)
        {
            var section = sections[si];
            var title = section?.Title?.Trim() ?? "";
            if (title.Length is 0 or > MaxTitleLength) return (null, $"Please enter the title of section {si + 1} (up to {MaxTitleLength} characters).");
            if (section!.Questions is not { Count: > 0 } questions) return (null, $"The section \"{title}\" needs at least one question.");
            if (questions.Count > MaxQuestionsPerSection) return (null, $"A section can have up to {MaxQuestionsPerSection} questions.");
            var checkedQuestions = new List<EsgQuestion>();
            for (var qi = 0; qi < questions.Count; qi++)
            {
                var q = questions[qi];
                var where = $"{title}, question {qi + 1}";
                var text = q?.Question?.Trim() ?? "";
                if (text.Length is 0 or > MaxQuestionLength) return (null, $"{where}: please enter the question (up to {MaxQuestionLength} characters).");
                var (options, optionError) = CheckOptions(q!.Options, where);
                if (optionError is not null) return (null, optionError);
                if (!TakeId(q.Id, used, ref next, out var id)) return (null, $"{where}: the code {q.Id} is used twice.");
                var followUps = new List<EsgFollowUp>();
                foreach (var f in q.FollowUps ?? [])
                {
                    var fWhere = $"{where}, follow-up";
                    if (f is null) continue;
                    var showOn = ShowOnValues.FirstOrDefault(v => string.Equals(v, f.ShowOn?.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (showOn is null) return (null, $"{fWhere}: it is shown on Yes or on No.");
                    if (!options!.Contains(showOn)) return (null, $"{fWhere}: the question has no \"{showOn}\" option to show it on.");
                    if (followUps.Any(x => x.ShowOn == showOn)) return (null, $"{where}: only one follow-up can be shown on {showOn}.");
                    var fText = f.Question?.Trim() ?? "";
                    if (fText.Length is 0 or > MaxFollowUpLength) return (null, $"{fWhere}: please enter the question (up to {MaxFollowUpLength} characters).");
                    var type = Types.FirstOrDefault(t => string.Equals(t, f.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (type is null) return (null, $"{fWhere}: please choose single choice or text box.");
                    IReadOnlyList<string> fOptions = [];
                    if (type == SingleChoice)
                    {
                        (var o, var e) = CheckOptions(f.Options, fWhere);
                        if (e is not null) return (null, e);
                        fOptions = o!;
                    }
                    if (!TakeId(f.Id, used, ref next, out var fId)) return (null, $"{fWhere}: the code {f.Id} is used twice.");
                    followUps.Add(new EsgFollowUp(fId, showOn, fText, type, fOptions));
                }
                var (scope, scopeError) = CheckScope(q, where, levels);
                if (scopeError is not null) return (null, scopeError);
                checkedQuestions.Add(new EsgQuestion(id, text, options!, followUps, scope!.Value.Levels, scope.Value.Sectors, scope.Value.NicSectors, q.Disabled));
            }
            result.Add(new EsgSection(title, checkedQuestions));
        }
        return (new EsgChecklistDefinition(result), null);
    }

    private static (IReadOnlyList<string>? Options, string? Error) CheckOptions(IReadOnlyList<string>? input, string where)
    {
        var options = (input ?? []).Select(o => o?.Trim() ?? "").ToList();
        if (options.Count is < 2 or > MaxOptions) return (null, $"{where}: give 2 to {MaxOptions} options.");
        if (options.Any(o => o.Length is 0 or > MaxOptionLength)) return (null, $"{where}: an option is empty or longer than {MaxOptionLength} characters.");
        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return (null, $"{where}: the options must differ.");
        // The apps compare the answer with "Yes" / "No" as written.
        return (options.Select(o => ShowOnValues.FirstOrDefault(v => string.Equals(v, o, StringComparison.OrdinalIgnoreCase)) ?? o).ToList(), null);
    }

    /// <summary>The levels, sectors and NIC sectors of a question, trimmed, in their own spelling, sorted; or what is wrong.</summary>
    private static ((IReadOnlyList<string> Levels, IReadOnlyList<string> Sectors, IReadOnlyList<string> NicSectors)? Scope, string? Error) CheckScope(
        EsgQuestion q, string where, IReadOnlyList<string>? knownLevels)
    {
        static List<string> Clean(IReadOnlyList<string>? values) =>
            (values ?? []).Select(v => v?.Trim() ?? "").Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var levels = Clean(q.Levels);
        if (knownLevels is not null)
        {
            if (levels.FirstOrDefault(l => !knownLevels.Contains(l, StringComparer.OrdinalIgnoreCase)) is { } unknown)
                return (null, $"{where}: unknown certification level {unknown}.");
            // In the levels' own spelling (ZEDX, Bronze), as the apps send them.
            levels = levels.Select(l => knownLevels.First(k => string.Equals(k, l, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        if (levels.Any(l => l.Length > 50)) return (null, $"{where}: a certification level is longer than 50 characters.");
        var sectors = Clean(q.Sectors);
        if (sectors.FirstOrDefault(s => !Sectors.Contains(s, StringComparer.OrdinalIgnoreCase)) is { } badSector)
            return (null, $"{where}: {badSector} is not a sector (Manufacturing or Services).");
        sectors = Sectors.Where(s => sectors.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
        var nic = Clean(q.NicSectors);
        if (nic.FirstOrDefault(c => c.Length != 2 || !c.All(char.IsAsciiDigit)) is { } badNic)
            return (null, $"{where}: {badNic} is not a NIC 2-digit sector.");
        return ((levels.Order(StringComparer.Ordinal).ToList(), sectors, nic.Order(StringComparer.Ordinal).ToList()), null);
    }

    private static bool TakeId(int? given, HashSet<int> used, ref int next, out int id)
    {
        id = given is > 0 ? given.Value : next++;
        return used.Add(id);
    }

    private static IEnumerable<int> QuestionIds(EsgQuestion? q) =>
        q is null ? [] : new[] { q.Id ?? 0 }.Concat((q.FollowUps ?? []).Select(f => f?.Id ?? 0));

    internal static IEnumerable<int> Ids(EsgChecklistDefinition d) => d.Sections.SelectMany(s => s.Questions).SelectMany(QuestionIds);
}

/// <summary>An answered question as an app sends it back, with the follow-up its answer showed.</summary>
public sealed record EsgAnswer(string? Answer, string? IfYesQuestion, string? IfYesAnswer, string? IfNoQuestion, string? IfNoAnswer)
{
    /// <summary>The question, or the follow-up shown on its answer, was left blank.</summary>
    public bool Unanswered =>
        string.IsNullOrWhiteSpace(Answer)
        || (Is("Yes") && !string.IsNullOrWhiteSpace(IfYesQuestion) && string.IsNullOrWhiteSpace(IfYesAnswer))
        || (Is("No") && !string.IsNullOrWhiteSpace(IfNoQuestion) && string.IsNullOrWhiteSpace(IfNoAnswer));

    private bool Is(string option) => string.Equals(Answer?.Trim(), option, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The checklist in the apps' JSON (the old EnvironmentalChecklist.json), and back.</summary>
public static class EsgChecklistFormat
{
    private static readonly JsonSerializerOptions StoreOptions = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<EsgChecklistDefinition> StandardChecklist = new(() => FromAppJson(EsgChecklistJson.Text));

    /// <summary>The standard checklist (EsgChecklistJson).</summary>
    public static EsgChecklistDefinition Standard => StandardChecklist.Value;

    public const string StandardVersion = "1.7";

    public static string ToStore(EsgChecklistDefinition d) => JsonSerializer.Serialize(d, StoreOptions);

    public static EsgChecklistDefinition? FromStore(string json) => JsonSerializer.Deserialize<EsgChecklistDefinition>(json, StoreOptions);

    /// <summary>Reads the apps' JSON (dependent fields of a dependent field are not used by the apps and are left out).</summary>
    public static EsgChecklistDefinition FromAppJson(string json)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        static IReadOnlyList<string> Options(JsonNode? n) => n?.AsArray().Select(o => o!.GetValue<string>()).ToList() ?? [];
        static int? Id(JsonNode? n) => int.TryParse(n?.ToString(), out var i) ? i : null;
        var sections = root["sections"]!.AsArray().Select(s => new EsgSection(
            s!["section_title"]?.GetValue<string>() ?? "",
            s["fields"]!.AsArray().Select(f => new EsgQuestion(
                Id(f!["id"]), f["question"]?.GetValue<string>() ?? "", Options(f["options"]),
                (f["dependent_fields"]?.AsArray() ?? []).Select(d => new EsgFollowUp(
                    Id(d!["id"]), d["selected_option"]?.GetValue<string>() ?? "", d["question"]?.GetValue<string>() ?? "",
                    d["type"]?.GetValue<string>() ?? EsgChecklistRules.SingleChoice, Options(d["options"]))).ToList())).ToList())).ToList();
        return new EsgChecklistDefinition(sections);
    }

    /// <summary>The apps' JSON, field for field as the old file (strings for ids and flags, its spellings included).</summary>
    public static string ToAppJson(EsgChecklistDefinition d, string version)
    {
        static JsonArray Options(IEnumerable<string> options) => new(options.Select(o => (JsonNode)JsonValue.Create(o)!).ToArray());
        var root = new JsonObject
        {
            ["version"] = version,
            ["user_name"] = "",
            ["certification_type"] = "",
            ["sections"] = new JsonArray(d.Sections.Select(s => (JsonNode)new JsonObject
            {
                ["section_title"] = s.Title,
                ["fields"] = new JsonArray(s.Questions.Select(q => (JsonNode)new JsonObject
                {
                    ["id"] = q.Id.ToString(),
                    ["type"] = EsgChecklistRules.SingleChoice,
                    ["selected_option"] = "",
                    ["question"] = q.Question,
                    ["options"] = Options(q.Options),
                    ["answer"] = "",
                    ["is_visable"] = "true",
                    ["dependent_fields"] = new JsonArray(q.FollowUps.Select(f => (JsonNode)new JsonObject
                    {
                        ["id"] = f.Id.ToString(),
                        ["type"] = f.Type,
                        ["selected_option"] = f.ShowOn,
                        ["question"] = f.Question,
                        ["options"] = Options(f.Options),
                        ["answer"] = "",
                        ["is_visable"] = "false",
                        ["dependent_fields"] = new JsonArray(),
                    }).ToArray()),
                }).ToArray()),
            }).ToArray()),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}

public interface IEsgChecklistStore
{
    /// <summary>The Admin's checklist, or null (the standard one; also when migration 0022 is not applied).</summary>
    Task<EsgChecklistRow?> GetAsync(CancellationToken ct = default);

    Task SaveAsync(string checklistJson, string userId, CancellationToken ct = default);

    /// <summary>Back to the standard checklist (the row is removed).</summary>
    Task ResetAsync(CancellationToken ct = default);
}

public sealed class SqlEsgChecklistStore(ISqlExecutor db, ILogger<SqlEsgChecklistStore> log) : IEsgChecklistStore
{
    public const string Key = "esg";
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private sealed record Cached(EsgChecklistRow? Row, DateTime Until);
    private volatile Cached? cached;

    public async Task<EsgChecklistRow?> GetAsync(CancellationToken ct = default)
    {
        if (cached is { } c && c.Until > DateTime.UtcNow) return c.Row;
        EsgChecklistRow? row;
        try
        {
            var rows = await db.QuerySqlAsync<EsgChecklistRow>(
                "SELECT Revision, ChecklistJson, UpdatedBy, UpdatedOn FROM dbo.V4EsgChecklist WHERE ChecklistKey = @Key;", new { Key }, ct);
            row = rows.Count > 0 ? rows[0] : null;
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Could not read dbo.V4EsgChecklist (is migration 0022 applied?); the standard ESG checklist is served.");
            row = null;
        }
        cached = new Cached(row, DateTime.UtcNow + Lifetime);
        return row;
    }

    public async Task SaveAsync(string checklistJson, string userId, CancellationToken ct = default)
    {
        await db.ExecuteSqlAsync(
            "MERGE dbo.V4EsgChecklist AS t USING (SELECT @Key AS ChecklistKey) AS s ON t.ChecklistKey = s.ChecklistKey " +
            "WHEN MATCHED THEN UPDATE SET Revision = t.Revision + 1, ChecklistJson = @Json, UpdatedBy = @UpdatedBy, UpdatedOn = SYSUTCDATETIME() " +
            "WHEN NOT MATCHED THEN INSERT (ChecklistKey, ChecklistJson, UpdatedBy) VALUES (@Key, @Json, @UpdatedBy);",
            new { Key, Json = checklistJson, UpdatedBy = userId.Length <= 50 ? userId : userId[..50] }, ct);
        cached = null;
    }

    public async Task ResetAsync(CancellationToken ct = default)
    {
        await db.ExecuteSqlAsync("DELETE FROM dbo.V4EsgChecklist WHERE ChecklistKey = @Key;", new { Key }, ct);
        cached = null;
    }
}

/// <summary>The ESG checklist of this system: the Admin's, or the standard one.</summary>
public sealed class EsgChecklists(IEsgChecklistStore store, ILogger<EsgChecklists> log)
{
    public IEsgChecklistStore Store => store;

    /// <summary>The Admin's checklist now (the Admin page), else the standard one.</summary>
    public async Task<EffectiveEsgChecklist> GetAsync(CancellationToken ct = default) => Effective(await store.GetAsync(ct));

    /// <summary>The checklist of one unit: as it was when it paid (<see cref="EsgUnit.Paid"/>); without a copy, the checklist now.</summary>
    public async Task<EffectiveEsgChecklist> GetAsync(EsgUnit? unit, CancellationToken ct = default) =>
        unit?.Paid is { } paid ? Effective(paid.FirstOrDefault()) : await GetAsync(ct);

    private EffectiveEsgChecklist Effective(EsgChecklistRow? saved)
    {
        if (saved is { } row)
        {
            try
            {
                if (EsgChecklistFormat.FromStore(row.ChecklistJson) is { Sections.Count: 2 } d)
                    return new EffectiveEsgChecklist(d, true, Version(row.Revision), row.UpdatedBy, row.UpdatedOn);
            }
            catch (JsonException ex)
            {
                log.LogError(ex, "dbo.V4EsgChecklist holds a checklist that cannot be read; the standard one is served.");
            }
        }
        return new EffectiveEsgChecklist(EsgChecklistFormat.Standard, false, EsgChecklistFormat.StandardVersion, null, null);
    }

    /// <summary>
    /// 2026-12-18 (settings review: "file fallback"): the checklist an app gets for one unit: the Admin's, else the standard one (the
    /// same the Admin page shows), never the old App_Data/EnvironmentalChecklist.json file. For one unit (2026-12-04) only the
    /// enabled questions of its level, sector and NIC sector (<see cref="EsgChecklistDefinition.For"/>); no unit: every enabled
    /// question. The disabled ones are never served.
    /// </summary>
    public async Task<string> AppJsonAsync(EsgUnit? unit, CancellationToken ct = default)
    {
        var c = await GetAsync(unit, ct);
        return EsgChecklistFormat.ToAppJson(c.Definition.For(unit), c.Version);
    }

    /// <summary>The apps' own message (EsgChecklistScreen).</summary>
    public const string AnswerAll = "Please answer to all the questions.";

    /// <summary>
    /// 2026-12-30 (rule 47: "All questions shown must still be answered"): why a unit's answers are refused, or null. Before, only the app
    /// checked it. Refused: a question sent without its answer or without the follow-up shown on it, and no answers at all while the unit
    /// has questions (none asked of it: it goes on). A question the Admin added while the unit was filling the form is not demanded: the
    /// unit was not shown it.
    /// </summary>
    public async Task<string?> RefusalAsync(ISqlExecutor db, string? zedId, string? certificationType, IReadOnlyCollection<EsgAnswer> answers, CancellationToken ct = default)
    {
        if (answers.Any(a => a.Unanswered)) return AnswerAll;
        if (answers.Count > 0) return null;
        var unit = await EsgUnit.OfRequestAsync(db, zedId, certificationType, log, ct);
        return (await GetAsync(unit, ct)).Definition.For(unit).Sections.Any(s => s.Questions.Count > 0) ? AnswerAll : null;
    }

    /// <summary>The version the apps see: changes with every save, so an app holding an older form can tell.</summary>
    internal static string Version(int revision) => $"{EsgChecklistFormat.StandardVersion}.{revision}";
}
