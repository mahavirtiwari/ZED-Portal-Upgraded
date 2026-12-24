using System.Data.Common;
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
/// a share of the fee, and how much (percent of what is left after the central subsidy, per enterprise type).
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

    /// <param name="Micro">The state's share for a Micro unit: percent of what is left after the central subsidy (0: none).</param>
    public sealed record SaveRequest(bool On, decimal? Micro, decimal? Small, decimal? Medium);

    /// <summary>The level's three rows (Micro, Small, Medium) in one transaction; a state's first save adds them.</summary>
    internal static string SaveSql(string database) =>
        $"""
        SET XACT_ABORT ON; BEGIN TRANSACTION;
        DECLARE @T TABLE (Type varchar(50), Share decimal(10, 2));
        INSERT @T VALUES ('Micro', @Micro), ('Small', @Small), ('Medium', @Medium);
        UPDATE S SET StateSubsidyOn = @On, StateSubsidyPercentage = T.Share, StateName = @StateName, StateSubsidyUpdatedBy = @Actor, StateSubsidyUpdatedOn = GETUTCDATE()
        FROM {database}.dbo.StateAssessmentFee S WITH (UPDLOCK, HOLDLOCK) JOIN @T T ON T.Type = S.EnterpriseTypee
        WHERE S.StateSubsidyOn IS NOT NULL AND S.StateCode = @StateCode AND S.Certification = @Level;
        INSERT {database}.dbo.StateAssessmentFee (StateCode, StateName, EnterpriseTypee, Certification, StateSubsidyPercentage, StateSubsidyOn, StateSubsidyUpdatedBy, StateSubsidyUpdatedOn)
        SELECT @StateCode, @StateName, T.Type, @Level, T.Share, @On, @Actor, GETUTCDATE() FROM @T T
        WHERE NOT EXISTS (SELECT 1 FROM {database}.dbo.StateAssessmentFee S WHERE S.StateSubsidyOn IS NOT NULL AND S.StateCode = @StateCode
                          AND S.Certification = @Level AND S.EnterpriseTypee = T.Type);
        COMMIT TRANSACTION;
        """;

    [HttpPut("{state}/{scheme}/{level}")]
    public async Task<ActionResult<MessageResponse>> Save(string state, string scheme, string level, SaveRequest req, CancellationToken ct)
    {
        scheme = scheme.ToLowerInvariant();
        if (Database(scheme) is not { } database) return NotFound();
        state = StateMaster.Code(state);
        if (StateMaster.NameOf(state) is not { } stateName) return this.Problem400("Please select a valid state.");
        var code = Levels(scheme).FirstOrDefault(l => string.Equals(l, level, StringComparison.OrdinalIgnoreCase));
        if (code is null) return this.Problem400("Please select a valid level.");
        decimal?[] shares = [req.Micro, req.Small, req.Medium];
        for (var i = 0; i < Types.Length; i++)
            if (shares[i] is not { } s || s < 0 || s > 100 || decimal.Round(s, 2) != s)
                return this.Problem400($"Please enter the state's share for {Types[i]} units: 0 to 100, up to two decimals.");
        if (req.On && shares.All(s => s == 0))
            return this.Problem400("Please enter the state's share before switching the subsidy on.");

        var args = new
        {
            StateCode = state, StateName = stateName.ToUpperInvariant(), Level = code, req.On, req.Micro, req.Small, req.Medium, Actor = UserId,
        };
        var what = $"{PaymentSummary.StateName(stateName)}'s subsidy for {LevelRegistry.NameOf(code)} {scheme}";
        try
        {
            await db.ExecuteSqlAsync(SaveSql(database), args, ct);
        }
        catch (DbException ex)
        {
            log.LogError(ex, "State subsidy {State}/{Scheme}/{Level} not saved", state, scheme, code);
            return this.Problem400($"{what} could not be saved (database error); nothing was changed. Please try again.");
        }
        log.LogInformation("State subsidy of {State} for {Scheme} {Level} saved by {Actor}: on {On}, Micro {Micro}%, Small {Small}%, Medium {Medium}%",
            state, scheme, code, UserId, req.On, req.Micro, req.Small, req.Medium);
        return new MessageResponse($"{what} is {(req.On ? "on" : "off")}.");
    }
}
