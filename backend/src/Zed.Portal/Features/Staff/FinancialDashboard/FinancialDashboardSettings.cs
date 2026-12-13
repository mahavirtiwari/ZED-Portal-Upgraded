using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zed.Core.Data;
using Zed.Portal.Features.Incentives;

namespace Zed.Portal.Features.Staff.FinancialDashboard;

/// <summary>
/// 2026-12-09 (approved Financial dashboard; the user: "will be decided in admin login"): Admin → Settings → Financial dashboard. Kept in
/// the main database's dbo.V4Settings (the existing settings table; no new table), one value per key:
/// <list type="bullet">
/// <item><see cref="ModulesKey"/>: the modules (on / off, label, amounts, order) as a short JSON list (only what is stored; a module never
/// saved takes its defaults, so a scheme the Admin adds later shows up switched on).</item>
/// <item><see cref="PanelsKey"/>: the cards and charts shown (comma-separated).</item>
/// <item><see cref="UnitKey"/>, <see cref="PeriodKey"/>, <see cref="PaidWhenKey"/>: the amount unit, the default period and when an amount
/// counts as paid.</item>
/// </list>
/// </summary>
public static class FinancialDashboardSettings
{
    public const string ModulesKey = "FinancialDashboard.Modules";
    public const string PanelsKey = "FinancialDashboard.Panels";
    public const string UnitKey = "FinancialDashboard.Unit";
    public const string PeriodKey = "FinancialDashboard.Period";
    public const string PaidWhenKey = "FinancialDashboard.PaidWhen";

    /// <summary>dbo.V4Settings.SettingValue is nvarchar(2000).</summary>
    public const int MaxStored = 2000;
    public const int MaxLabel = 60;

    // ---- kinds (the colours of the charts) ----
    public const string Subsidy = "subsidy";
    public const string Reimbursement = "reimbursement";
    public const string Incentive = "incentive";
    public const string Payout = "payout";
    public static readonly IReadOnlyList<string> Kinds = [Subsidy, Reimbursement, Incentive, Payout];

    // ---- amounts a module counts ----
    /// <summary>A fee subsidy: the Government of India's share (fee − what the unit paid − the state's share).</summary>
    public const string Govt = "govt";
    /// <summary>A fee subsidy: the state government's share (Handholding; the state subsidy of the assessment fee).</summary>
    public const string StateShare = "state";
    public const string Sanctioned = "sanctioned";
    public const string Paid = "paid";
    public const string Pending = "pending";

    // ---- built-in modules ----
    public const string FeeAssessment = "fee-assessment";
    public const string FeeHandholding = "fee-handholding";
    public const string FeeSurveillance = "fee-surveillance";
    public const string Fa = "fa";
    public const string Tu = "tu";
    public const string PayoutAgency = "payout-agency";
    public const string PayoutConsultant = "payout-consultant";
    public const string SchemePrefix = "scheme:";

    /// <summary>One module the Admin can switch on or off.</summary>
    /// <param name="Choices">The amounts the module can count (<see cref="Govt"/> / <see cref="StateShare"/> for a fee subsidy; sanctioned,
    /// paid and pending for the others).</param>
    /// <param name="Scheme">The incentive scheme's code (a scheme module).</param>
    public sealed record ModuleDef(string Key, string Kind, string DefaultLabel, IReadOnlyList<string> Choices, IReadOnlyList<string> DefaultAmounts,
        bool DefaultOn, string? Scheme = null);

    private static readonly string[] Claims = [Sanctioned, Paid, Pending];

    /// <summary>The modules that are not schemes, in their default order (the schemes follow the reimbursements).</summary>
    public static readonly IReadOnlyList<ModuleDef> BuiltIn =
    [
        new(FeeAssessment, Subsidy, "ZED Certification fee subsidy", [Govt, StateShare], [Govt, StateShare], true),
        new(FeeHandholding, Subsidy, "Handholding fee subsidy", [Govt, StateShare], [Govt, StateShare], true),
        new(FeeSurveillance, Subsidy, "Surveillance fee subsidy", [Govt], [Govt], true),
        new(Fa, Reimbursement, "Financial Assistance reimbursements", Claims, Claims, true),
        new(Tu, Reimbursement, "Technology upgradation (TU) reimbursements", Claims, Claims, true),
        // Agency and consultant organisation payouts (Expenditure: the counted cases at their frozen rates, before GST): off at the start.
        new(PayoutAgency, Payout, "Agency payouts", Claims, Claims, false),
        new(PayoutConsultant, Payout, "Consultant organisation payouts", Claims, Claims, false),
    ];

    /// <summary>The scheme codes counted with a built-in module (the Financial Assistance and direct TU schemes of the framework).</summary>
    public static string? BuiltInOf(string? schemeCode) =>
        string.Equals(schemeCode, SchemeTemplates.FaCode, StringComparison.OrdinalIgnoreCase) ? Fa
        : string.Equals(schemeCode, SchemeTemplates.DirectTuCode, StringComparison.OrdinalIgnoreCase) ? Tu
        : null;

    /// <summary>The module of an incentive scheme application.</summary>
    public static string ModuleOfScheme(string schemeCode) => BuiltInOf(schemeCode) ?? SchemePrefix + schemeCode.Trim().ToUpperInvariant();

    /// <summary>Every module: the built-in ones and one per incentive scheme the Admin defined (not FA / direct TU).</summary>
    public static IReadOnlyList<ModuleDef> Catalogue(IEnumerable<(string Code, string Name)> schemes)
    {
        var list = BuiltIn.Take(5).ToList();
        foreach (var (code, name) in schemes.Where(s => !string.IsNullOrWhiteSpace(s.Code) && BuiltInOf(s.Code) is null)
                     .DistinctBy(s => s.Code.Trim(), StringComparer.OrdinalIgnoreCase))
            list.Add(new ModuleDef(ModuleOfScheme(code), Incentive, string.IsNullOrWhiteSpace(name) ? code.Trim() : name.Trim(), Claims, Claims, true, code.Trim()));
        list.AddRange(BuiltIn.Skip(5));
        return list;
    }

    // ---- cards and charts ----
    public const string CardTotal = "card-total";
    public const string CardSubsidies = "card-subsidies";
    public const string CardReimbursements = "card-reimbursements";
    public const string CardIncentives = "card-incentives";
    public const string CardPending = "card-pending";
    public const string ChartModules = "chart-modules";
    public const string ChartMonths = "chart-months";
    public const string ChartStates = "chart-states";
    public const string ChartAgeing = "chart-ageing";

    public static readonly IReadOnlyList<string> Panels =
        [CardTotal, CardSubsidies, CardReimbursements, CardIncentives, CardPending, ChartModules, ChartMonths, ChartStates, ChartAgeing];

    // ---- defaults ----
    public const string Rupees = "rupees";
    public const string Lakh = "lakh";
    public const string Crore = "crore";
    public static readonly IReadOnlyList<string> Units = [Lakh, Crore, Rupees];

    public const string CurrentFy = "current-fy";
    public const string PreviousFy = "previous-fy";
    public const string AllYears = "all";
    public static readonly IReadOnlyList<string> Periods = [CurrentFy, PreviousFy, AllYears];

    /// <summary>Paid when the case is marked paid / reimbursed.</summary>
    public const string WhenStatus = "status";
    /// <summary>Paid only when the payment's reference (NEFT / UTR) is recorded too.</summary>
    public const string WhenReference = "reference";
    public static readonly IReadOnlyList<string> PaidWhens = [WhenStatus, WhenReference];

    /// <summary>One module's setting.</summary>
    public sealed record ModuleSetting(string Key, bool On, string? Label, IReadOnlyList<string> Amounts, int Order);

    /// <summary>The Admin's settings, every module of the catalogue included (defaults for those never saved).</summary>
    public sealed record FinSettings(IReadOnlyList<ModuleSetting> Modules, IReadOnlyList<string> Panels, string Unit, string Period, string PaidWhen)
    {
        public ModuleSetting? Of(string key) => Modules.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

        public bool Shows(string panel) => Panels.Contains(panel, StringComparer.OrdinalIgnoreCase);

        public bool Counts(string module, string amount) => Of(module) is { On: true } m && m.Amounts.Contains(amount, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The stored form of a module (short names: the value must fit <see cref="MaxStored"/>).</summary>
    public sealed class StoredModule
    {
        [JsonPropertyName("k")] public string? Key { get; set; }
        [JsonPropertyName("on")] public bool On { get; set; }
        [JsonPropertyName("l")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Label { get; set; }
        [JsonPropertyName("a")] public string? Amounts { get; set; }
        [JsonPropertyName("o")] public int Order { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    /// <summary>The amounts stored as letters (g, s; S, P, N) to keep the value short.</summary>
    private static string Letters(IEnumerable<string> amounts) => string.Concat(amounts.Select(a => a switch
    {
        Govt => "g", StateShare => "s", Sanctioned => "S", Paid => "P", Pending => "N", _ => "",
    }));

    private static List<string> FromLetters(string? letters) => (letters ?? "").Select(c => c switch
    {
        'g' => Govt, 's' => StateShare, 'S' => Sanctioned, 'P' => Paid, 'N' => Pending, _ => "",
    }).Where(a => a.Length > 0).Distinct().ToList();

    /// <summary>The stored modules merged with the catalogue: a module never saved has its defaults, after the saved ones.</summary>
    public static IReadOnlyList<ModuleSetting> Merge(IReadOnlyList<ModuleDef> catalogue, string? stored)
    {
        var saved = new List<StoredModule>();
        if (!string.IsNullOrWhiteSpace(stored))
        {
            try
            {
                saved = JsonSerializer.Deserialize<List<StoredModule>>(stored, Json) ?? [];
            }
            catch (JsonException)
            {
                saved = [];
            }
        }
        var result = new List<ModuleSetting>();
        var index = 0;
        foreach (var def in catalogue)
        {
            index++;
            var s = saved.FirstOrDefault(x => string.Equals(x.Key, def.Key, StringComparison.OrdinalIgnoreCase));
            if (s is null)
            {
                result.Add(new ModuleSetting(def.Key, def.DefaultOn, null, def.DefaultAmounts, 1000 + index));
                continue;
            }
            var amounts = FromLetters(s.Amounts).Where(a => def.Choices.Contains(a)).ToList();
            var label = Label(s.Label);
            result.Add(new ModuleSetting(def.Key, s.On, label, amounts, s.Order));
        }
        return result.OrderBy(m => m.Order).ThenBy(m => catalogue.ToList().FindIndex(d => d.Key == m.Key))
            .Select((m, i) => m with { Order = i + 1 }).ToList();
    }

    /// <summary>A label as stored: trimmed, at most <see cref="MaxLabel"/> characters, no control characters; null when blank.</summary>
    public static string? Label(string? label)
    {
        var clean = new string((label ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean.Length > MaxLabel ? clean[..MaxLabel] : clean;
    }

    public static string Serialise(IEnumerable<ModuleSetting> modules) =>
        JsonSerializer.Serialize(modules.Select(m => new StoredModule { Key = m.Key, On = m.On, Label = m.Label, Amounts = Letters(m.Amounts), Order = m.Order }).ToList(), Json);

    public static IReadOnlyList<string> ParsePanels(string? stored) =>
        stored is null ? Panels : stored.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(p => Panels.Contains(p)).Distinct().ToList();

    private static string Pick(string? value, IReadOnlyList<string> allowed, string fallback) =>
        allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;

    /// <summary>The Admin's settings with every module of the catalogue (the defaults for anything never saved or not readable). Never fails.</summary>
    public static async Task<FinSettings> ReadAsync(IPortalSettings settings, IReadOnlyList<ModuleDef> catalogue, CancellationToken ct)
    {
        async Task<string?> Read(string key)
        {
            try
            {
                return await settings.GetAsync(key, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }
        return new FinSettings(Merge(catalogue, await Read(ModulesKey)), ParsePanels(await Read(PanelsKey)), Pick(await Read(UnitKey), Units, Lakh),
            Pick(await Read(PeriodKey), Periods, CurrentFy), Pick(await Read(PaidWhenKey), PaidWhens, WhenStatus));
    }

    /// <summary>The request of the settings screen.</summary>
    public sealed record ModuleRequest(string? Key, bool On, string? Label, List<string>? Amounts);

    public sealed record SaveRequest(List<ModuleRequest>? Modules, List<string>? Panels, string? Unit, string? Period, string? PaidWhen);

    /// <summary>The settings to store, or the problem (every module of the catalogue in the order sent; the rest keep their place after).</summary>
    public static (FinSettings? Settings, string? Problem) Validate(IReadOnlyList<ModuleDef> catalogue, SaveRequest req)
    {
        if (req.Modules is null || req.Panels is null) return (null, "Please send the modules and the cards and charts.");
        if (!Units.Contains(req.Unit ?? "")) return (null, "Please choose the amount unit from the list.");
        if (!Periods.Contains(req.Period ?? "")) return (null, "Please choose the default period from the list.");
        if (!PaidWhens.Contains(req.PaidWhen ?? "")) return (null, "Please choose when an amount counts as paid.");
        if (req.Panels.Any(p => !Panels.Contains(p ?? ""))) return (null, "Unknown card or chart.");
        var modules = new List<ModuleSetting>();
        foreach (var m in req.Modules)
        {
            var def = catalogue.FirstOrDefault(d => string.Equals(d.Key, m.Key?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (def is null) return (null, "Unknown module.");
            if (modules.Any(x => x.Key == def.Key)) return (null, "A module is listed twice.");
            if ((m.Label?.Trim().Length ?? 0) > MaxLabel) return (null, $"A label can have at most {MaxLabel} characters.");
            var amounts = (m.Amounts ?? []).Select(a => a?.Trim() ?? "").Distinct().ToList();
            if (amounts.Any(a => !def.Choices.Contains(a))) return (null, "Unknown amount for " + def.DefaultLabel + ".");
            if (m.On && amounts.Count == 0) return (null, "Tick at least one amount for each module switched on.");
            var label = Label(m.Label);
            modules.Add(new ModuleSetting(def.Key, m.On, string.Equals(label, def.DefaultLabel, StringComparison.Ordinal) ? null : label,
                def.Choices.Where(amounts.Contains).ToList(), modules.Count + 1));
        }
        foreach (var def in catalogue.Where(d => modules.All(x => x.Key != d.Key)))
            modules.Add(new ModuleSetting(def.Key, def.DefaultOn, null, def.DefaultAmounts, modules.Count + 1));
        if (Serialise(modules).Length > MaxStored) return (null, "The labels are too long to be saved together: please shorten some.");
        return (new FinSettings(modules, Panels.Where(req.Panels.Contains).ToList(), req.Unit!, req.Period!, req.PaidWhen!), null);
    }

    /// <summary>2026-12-13 (Admin audit follow-up): the five values in one transaction (all or none), no longer five separate writes.</summary>
    public static Task SaveAsync(IPortalSettings settings, FinSettings s, string userId, CancellationToken ct) =>
        settings.SetManyAsync(
        [
            new(ModulesKey, Serialise(s.Modules)),
            // Nothing ticked is stored as "none" (an empty value would remove the row: back to every panel).
            new(PanelsKey, s.Panels.Count == 0 ? "none" : string.Join(',', s.Panels)),
            new(UnitKey, s.Unit),
            new(PeriodKey, s.Period),
            new(PaidWhenKey, s.PaidWhen),
        ], userId, ct);

    /// <summary>The first year of the financial year a date falls in (April to March).</summary>
    public static int FyOf(DateTime d) => d.Month >= 4 ? d.Year : d.Year - 1;

    /// <summary>"2026-27".</summary>
    public static string FyName(int start) => start.ToString(CultureInfo.InvariantCulture) + "-" + ((start + 1) % 100).ToString("00", CultureInfo.InvariantCulture);
}
