using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.CertLevels;

/// <summary>
/// 2026-12-18 (Admin review; the user: "Please follow the admin as set. When backend admin has set remote, it will be remote only."):
/// a surveillance round runs the Admin's surveillance Mode of assessment (Administration → Certification Levels), every level
/// Bronze included, and keeps the mode it was paid with (ZED_SURVEILLANCE MsmeCertifications.AssessmentFlow, migration 0215):
/// 'Remote' a remote visit only, 'Onsite' an onsite visit, 'Desktop' the old Bronze desktop steps of a round begun before. A round
/// without one (a legacy path) takes the Admin's mode as it is now.
/// </summary>
public static class SurveillanceRounds
{
    /// <summary>The visit of a round: its own Remote / Onsite, else the Admin's mode (<see cref="LevelFlows.SurveillanceModeOf"/>).</summary>
    public static string VisitOf(string? roundFlow, string? adminMode) =>
        CaseFlows.Stored(roundFlow) is LevelFlows.Remote or LevelFlows.Onsite ? CaseFlows.Stored(roundFlow)! : LevelFlows.SurveillanceModeOf(adminMode);

    /// <summary>The round is on the old desktop steps (begun before 0215 as a Bronze, or a level surveilled at the desktop then).</summary>
    public static bool IsDesktop(string? roundFlow) => CaseFlows.Stored(roundFlow) == LevelFlows.Desktop;

    internal const string FlowsSql = """
        SELECT C.ZedId, C.Certification, C.AssessmentFlow
        FROM OPENJSON(@Units) WITH (ZedId varchar(50) '$.z', Certification varchar(50) '$.c') J
        JOIN dbo.MsmeCertifications C ON C.ZedId = J.ZedId AND C.Certification = J.Certification
        ORDER BY C.Id
        """;

    public sealed record FlowRow(string? ZedId, string? Certification, string? AssessmentFlow);

    private static string Key(string? zedId, string? level) => $"{zedId?.Trim()}|{level?.Trim()}".ToUpperInvariant();

    /// <summary>
    /// The visit (Remote / Onsite) of each listed round on the surveillance database, keyed by ZedId and level; the Admin's mode
    /// for a round without its own (and for all of them before migration 0215).
    /// </summary>
    public static async Task<Func<string?, string?, string>> VisitsAsync(ISqlExecutor db, IEnumerable<(string ZedId, string Level)> units,
        ILogger log, CancellationToken ct)
    {
        var admin = await LevelFlows.StoredAsync(db, log, ct);
        var own = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var list = units.Where(u => !string.IsNullOrWhiteSpace(u.ZedId) && !string.IsNullOrWhiteSpace(u.Level)).ToList();
        if (list.Count > 0)
        {
            try
            {
                var json = System.Text.Json.JsonSerializer.Serialize(list.Select(u => new { z = u.ZedId.Trim(), c = u.Level.Trim() }));
                foreach (var r in await db.QuerySqlAsync<FlowRow>(FlowsSql, new { Units = new Dapper.DbString { Value = json, IsAnsi = false, Length = -1 } }, ct))
                    own[Key(r.ZedId, r.Certification)] = r.AssessmentFlow;   // the last row (live round) wins
            }
            catch (DbException ex)
            {
                log.LogWarning(ex, "Surveillance rounds' own mode not read (is ZED_SURVEILLANCE migration 0215 applied?): the Admin's mode applies");
            }
        }
        return (zedId, level) => VisitOf(own.GetValueOrDefault(Key(zedId, level)), admin.GetValueOrDefault(level?.Trim() ?? "")?.SurveillanceMode);
    }

    /// <summary>
    /// 2026-12-19 (checkpoint rows design): the steps of a round (its own AssessmentFlow given): 'Desktop' for a round on the old
    /// desktop steps, else its visit, its own Remote / Onsite or the Admin's mode.
    /// </summary>
    public static async Task<string> StepsAsync(ISqlExecutor db, string zedId, string level, string? roundFlow, ILogger log, CancellationToken ct) =>
        IsDesktop(roundFlow) ? LevelFlows.Desktop
            : CaseFlows.Stored(roundFlow) is LevelFlows.Remote or LevelFlows.Onsite ? CaseFlows.Stored(roundFlow)! : await VisitAsync(db, zedId, level, log, ct);

    /// <summary>The visit of one round (Remote / Onsite).</summary>
    public static async Task<string> VisitAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct) =>
        (await VisitsAsync(db, [(zedId, level)], log, ct))(zedId, level);
}
