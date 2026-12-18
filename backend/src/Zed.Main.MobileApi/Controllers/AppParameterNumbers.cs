using Microsoft.Extensions.Logging;
using Zed.Core.Assessment;
using Zed.Core.Data;
using AssessorModels = Zed.Main.MobileApi.Models.Assessor;
using ConsultancyModels = Zed.Main.MobileApi.Models.Consultancy;
using MsmeModels = Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-03 (the product owner, migration 0126): the number each parameter is shown as (Masters → Parameters → Shown as) on
/// the apps' parameter lists: <c>shownAs</c> on each parameter (absent = its code) and the list in the order of those numbers.
/// The code stays what the apps post back. Read from the level's own questionnaire as <see cref="AppRequirementVideos"/> does
/// ("BronzeSurveillance" → Bronze); apps that do not know the field ignore it.
/// </summary>
internal static class AppParameterNumbers
{
    public static Task<ParameterNumbers.Map> LoadAsync(ISqlExecutor db, string master, string? certification, ILogger? log, CancellationToken ct) =>
        ParameterNumbers.LoadAsync(db, master, AppRequirementVideos.Level(certification), log, ct);

    /// <summary>
    /// Sets each parameter's shown-as number and puts the list in the order of the numbers (the same list object). 2026-12-18
    /// (Admin review): also when no parameter has a "Shown as" (then by code, as the web), not the procedures' creation order.
    /// </summary>
    public static void Apply<T>(ParameterNumbers.Map numbers, List<T>? parameters, Func<T, string?> code, Action<T, string?> shownAs)
    {
        if (parameters is null) return;
        foreach (var p in parameters) shownAs(p, numbers.For(code(p)));
        var sorted = numbers.Sort(parameters, p => code(p));
        parameters.Clear();
        parameters.AddRange(sorted);
    }

    public static void Apply(ParameterNumbers.Map numbers, List<AssessorModels.AllottedParameters>? parameters) =>
        Apply(numbers, parameters, p => p.parameterCode, (p, n) => p.shownAs = n);

    public static void Apply(ParameterNumbers.Map numbers, List<AssessorModels.ParametersDetails>? parameters) =>
        Apply(numbers, parameters, p => p.parameterCode, (p, n) => p.shownAs = n);

    public static void Apply(ParameterNumbers.Map numbers, List<ConsultancyModels.AllottedParameters>? parameters) =>
        Apply(numbers, parameters, p => p.parameterCode, (p, n) => p.shownAs = n);

    public static void Apply(ParameterNumbers.Map numbers, List<ConsultancyModels.ParametersDetails>? parameters) =>
        Apply(numbers, parameters, p => p.parameterCode, (p, n) => p.shownAs = n);

    public static void Apply(ParameterNumbers.Map numbers, List<MsmeModels.ParameterDetails>? parameters) =>
        Apply(numbers, parameters, p => p.code, (p, n) => p.shownAs = n);

    /// <summary>The ZED MSME / surveillance MSME apps' parameter lists (GetParametersByType, GetNcDetailsByType).</summary>
    public static async Task FillAsync(ISqlExecutor db, string master, string? certification, List<MsmeModels.ParameterDetails>? parameters, ILogger? log, CancellationToken ct)
    {
        if (parameters is null || parameters.Count == 0) return;
        Apply(await LoadAsync(db, master, certification, log, ct), parameters);
    }
}
