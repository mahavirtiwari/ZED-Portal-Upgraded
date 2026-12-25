using System.Data.Common;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Zed.Core.Data;
using Zed.Core.Http;
using Zed.Core.Security;
using Zed.Portal.Features.Payments;
using Zed.Portal.Features.Staff.Masters;

namespace Zed.Portal.Features.Staff.Fees;

/// <summary>
/// 2026-12-24 (the user: "add switch on switch off button for Andhra Pradesh subsidy ... similar type of provision for other states ...
/// only for bronze I can switch off, switch on, only for silver, only for gold, only for ZED-X, handholding, set everything"):
/// Fees &amp; Finance → State Subsidies. Per state and level, separately for certification and for handholding: whether the state pays
/// a share of the fee, and how much (percent of the full fee per enterprise type, on top of the central subsidy and at most what
/// that leaves: 2026-12-25, the user, migration 0286).
/// Stored as the setting rows (StateSubsidyOn not NULL) of dbo.StateAssessmentFee: ZEDCS_V2_LIVE for certification, ZED_CONSULTANT
/// for handholding (migrations 0282, 0283). The amounts come from the Admin's own fee when it is charged (dbo.V4_STATE_FEE_ROWS),
/// so a fee set on the Payments page applies here too. Payments already made do not change; a unit whose first handholding
/// milestone the state paid keeps it for the next ones. Surveillance has no state subsidy.
/// </summary>
[Route("api/staff/fees/state-subsidies")]
[StaffRoles(UserRole.Admin)]
[PortalSystems(PortalSystem.Main, PortalSystem.Consultancy, PortalSystem.Surveillance)]
public sealed class StateSubsidyController(ISqlExecutor db, ILogger<StateSubsidyController> log) : StaffApiController
{
    public const string Certification = "certification";
    public const string Handholding = "handholding";

    private static readonly string[] Types = ["Micro", "Small", "Medium"];

    internal static string? Database(string scheme) => scheme.ToLowerInvariant() switch
    {
        Certification => "ZEDCS_V2_LIVE",
        Handholding => "ZED_CONSULTANT",
        _ => null,
    };

    /// <summary>The levels a scheme has: every certification level, or the handholding levels.</summary>
    internal static IReadOnlyList<string> Levels(string scheme) => scheme == Handholding ? LevelRegistry.Handholding : LevelRegistry.Codes;

    /// <summary>One setting row: a state's share for a level and an enterprise type.</summary>
    public sealed class RuleRow
    {
        public string? StateCode { get; init; }
        public string? StateName { get; init; }
        public string? EnterpriseTypee { get; init; }
        public string? Certification { get; init; }
        public decimal? Share { get; init; }
        public bool SubsidyOn { get; init; }
        public string? UpdatedBy { get; init; }
        public DateTime? UpdatedOn { get; init; }
    }

    /// <param name="On">Whether the state's subsidy is on for the level.</param>
    /// <param name="UpdatedOn">When it was last changed here (UTC); null: as it was before this page.</param>
    public sealed record LevelRule(string Level, string Name, bool On, decimal Micro, decimal Small, decimal Medium, string? UpdatedBy, DateTime? UpdatedOn);

    public sealed record StateRules(string Code, string Name, IReadOnlyList<LevelRule> Certification, IReadOnlyList<LevelRule> Handholding);

    public sealed record StateOption(string Code, string Name);

    /// <param name="Ready">False before migrations 0282 and 0283 (the page then offers no switch).</param>
    /// <param name="Others">The states without a setting yet ("Add a state").</param>
    /// <param name="Levels">The levels a state can be set for (a state added on the page).</param>
    public sealed record StateSubsidiesResponse(bool Ready, IReadOnlyList<StateRules> States, IReadOnlyList<StateOption> Others, SchemeLevels Levels);

    public sealed record LevelOption(string Level, string Name);

    public sealed record SchemeLevels(IReadOnlyList<LevelOption> Certification, IReadOnlyList<LevelOption> Handholding);

    private static List<LevelOption> Options(string scheme) => [.. Levels(scheme).Select(l => new LevelOption(l, LevelRegistry.NameOf(l)))];

    internal static string RowsSql(string database) =>
        "SELECT LTRIM(RTRIM(StateCode)) AS StateCode, StateName, EnterpriseTypee, Certification, StateSubsidyPercentage AS Share, " +
        "StateSubsidyOn AS SubsidyOn, StateSubsidyUpdatedBy AS UpdatedBy, StateSubsidyUpdatedOn AS UpdatedOn " +
        $"FROM {database}.dbo.StateAssessmentFee WHERE StateSubsidyOn IS NOT NULL;";

    [HttpGet]
    public async Task<StateSubsidiesResponse> Get(CancellationToken ct)
    {
        List<RuleRow> certification, handholding;
        var levels = new SchemeLevels(Options(Certification), Options(Handholding));
        try
        {
            certification = [.. await db.QuerySqlAsync<RuleRow>(RowsSql(Database(Certification)!), null, ct)];
            handholding = [.. await db.QuerySqlAsync<RuleRow>(RowsSql(Database(Handholding)!), null, ct)];
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "State subsidies not readable (are migrations 0282 and 0283 applied?)");
            return new StateSubsidiesResponse(false, [], [], levels);
        }
        var known = StateMaster.All;
        var states = certification.Concat(handholding).GroupBy(r => r.StateCode ?? "")
            .Select(g => new StateRules(g.Key, PaymentSummary.StateName(StateMaster.NameOf(g.Key) ?? g.First().StateName ?? g.Key),
                Rules(certification, g.Key, Certification), Rules(handholding, g.Key, Handholding)))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new StateSubsidiesResponse(true, states,
            [.. known.Where(k => states.All(s => s.Code != k.Code)).Select(k => new StateOption(k.Code, PaymentSummary.StateName(k.Name))).OrderBy(k => k.Name)], levels);
    }

    /// <summary>Every level of the scheme for a state; one without a setting is off.</summary>
    internal static List<LevelRule> Rules(IReadOnlyList<RuleRow> rows, string state, string scheme) =>
    [
        .. Levels(scheme).Select(level =>
        {
            var own = rows.Where(r => r.StateCode == state && string.Equals(r.Certification, level, StringComparison.OrdinalIgnoreCase)).ToList();
            decimal Share(string type) => own.FirstOrDefault(r => string.Equals(r.EnterpriseTypee, type, StringComparison.OrdinalIgnoreCase))?.Share ?? 0m;
            var last = own.Where(r => r.UpdatedOn is not null).MaxBy(r => r.UpdatedOn);
            return new LevelRule(level, LevelRegistry.NameOf(level), own.Any(r => r.SubsidyOn), Share("Micro"), Share("Small"), Share("Medium"),
                last?.UpdatedBy, last?.UpdatedOn);
        }),
    ];

    /// <summary>One level as set on the page.</summary>
    /// <param name="Scheme"><see cref="Certification"/> or <see cref="Handholding"/>.</param>
    /// <param name="Micro">The state's share for a Micro unit: percent of the full fee, added to the central subsidy (0: none).</param>
    public sealed record LevelRequest(string? Scheme, string? Level, bool On, decimal? Micro, decimal? Small, decimal? Medium);

    public sealed record SaveRequest(IReadOnlyList<LevelRequest>? Levels);

    /// <summary>The levels' rows (Micro, Small, Medium each) in one transaction, all or nothing; a state's first save adds them.</summary>
    internal static string SaveSql(IReadOnlyList<LevelRequest> levels) =>
        "SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + string.Concat(levels.Select((l, i) =>
        {
            var table = $"{Database(l.Scheme!)}.dbo.StateAssessmentFee";
            return $"""
                DECLARE @T{i} TABLE (Type varchar(50), Share decimal(10, 2));
                INSERT @T{i} VALUES ('Micro', @Micro{i}), ('Small', @Small{i}), ('Medium', @Medium{i});
                UPDATE S SET StateSubsidyOn = @On{i}, StateSubsidyPercentage = T.Share, StateName = @StateName, StateSubsidyUpdatedBy = @Actor, StateSubsidyUpdatedOn = GETUTCDATE()
                FROM {table} S WITH (UPDLOCK, HOLDLOCK) JOIN @T{i} T ON T.Type = S.EnterpriseTypee
                WHERE S.StateSubsidyOn IS NOT NULL AND S.StateCode = @StateCode AND S.Certification = @Level{i};
                INSERT {table} (StateCode, StateName, EnterpriseTypee, Certification, StateSubsidyPercentage, StateSubsidyOn, StateSubsidyUpdatedBy, StateSubsidyUpdatedOn)
                SELECT @StateCode, @StateName, T.Type, @Level{i}, T.Share, @On{i}, @Actor, GETUTCDATE() FROM @T{i} T
                WHERE NOT EXISTS (SELECT 1 FROM {table} S WHERE S.StateSubsidyOn IS NOT NULL AND S.StateCode = @StateCode
                                  AND S.Certification = @Level{i} AND S.EnterpriseTypee = T.Type);

                """;
        })) + "COMMIT TRANSACTION;";

    internal static DynamicParameters SaveArgs(string state, string stateName, string? actor, IReadOnlyList<LevelRequest> levels)
    {
        var p = new DynamicParameters();
        p.Add("StateCode", state);
        p.Add("StateName", stateName);
        p.Add("Actor", actor);
        for (var i = 0; i < levels.Count; i++)
        {
            p.Add($"Level{i}", levels[i].Level);
            p.Add($"On{i}", levels[i].On);
            p.Add($"Micro{i}", levels[i].Micro);
            p.Add($"Small{i}", levels[i].Small);
            p.Add($"Medium{i}", levels[i].Medium);
        }
        return p;
    }

    /// <summary>2026-12-25 (approved page design): the changed levels of one state, saved together with one button.</summary>
    [HttpPut("{state}")]
    public async Task<ActionResult<MessageResponse>> Save(string state, SaveRequest req, CancellationToken ct)
    {
        state = StateMaster.Code(state);
        if (StateMaster.NameOf(state) is not { } name) return this.Problem400("Please select a valid state.");
        if (req.Levels is not { Count: > 0 }) return this.Problem400("There is no change to save.");
        var levels = new List<LevelRequest>();
        foreach (var l in req.Levels)
        {
            var scheme = l?.Scheme?.ToLowerInvariant() ?? "";
            var code = Database(scheme) is null ? null : Levels(scheme).FirstOrDefault(x => string.Equals(x, l!.Level, StringComparison.OrdinalIgnoreCase));
            if (code is null || levels.Any(x => x.Scheme == scheme && x.Level == code)) return this.Problem400("Please select a valid level.");
            var what = $"{LevelRegistry.NameOf(code)} {scheme}";
            decimal?[] shares = [l!.Micro, l.Small, l.Medium];
            for (var i = 0; i < Types.Length; i++)
                if (shares[i] is not { } s || s < 0 || s > 100 || decimal.Round(s, 2) != s)
                    return this.Problem400($"Please enter the state's share for {what}, {Types[i]} units: 0 to 100, up to two decimals.");
            if (l.On && shares.All(s => s == 0))
                return this.Problem400($"Please enter the state's share for {what}, or switch it off.");
            levels.Add(l with { Scheme = scheme, Level = code });
        }

        var shown = PaymentSummary.StateName(name);
        try
        {
            await db.ExecuteSqlAsync(SaveSql(levels), SaveArgs(state, name.ToUpperInvariant(), UserId, levels), ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "State subsidies of {State} not saved ({Levels} level(s))", state, levels.Count);
            return this.Problem400($"The subsidies of {shown} could not be saved (database error); nothing was changed. Please try again.");
        }
        foreach (var l in levels)
            log.LogInformation("State subsidy of {State} for {Scheme} {Level} saved by {Actor}: on {On}, Micro {Micro}%, Small {Small}%, Medium {Medium}%",
                state, l.Scheme, l.Level, UserId, l.On, l.Micro, l.Small, l.Medium);
        return new MessageResponse($"The subsidies of {shown} were saved.");
    }
}
