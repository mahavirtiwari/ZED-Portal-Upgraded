using Zed.Core.Data;
using Zed.Core.Handholding;

namespace Zed.Main.MobileApi.Controllers.Consultancy;

public sealed partial class ConsultancySAController
{
    /// <summary>
    /// 2026-12-17: before the first photo of a new round of a level the unit took before (Gold at Bronze, then again at Silver),
    /// the earlier round's folders go to its label (<see cref="HandholdingRounds"/>), else the repeating photo names
    /// (<c>Opening Meeting Photo_om1.jpg</c>) would overwrite them. The portal moves them when it keeps the round aside; this is
    /// for a store it cannot see. Nothing to do (one count) for a unit without an earlier round.
    /// </summary>
    private async Task KeepEarlierRoundAsync(string? zedId, string? certification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || HandholdingRounds.Levels.FirstOrDefault(l => string.Equals(l, certification?.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } level)
            return;
        var rounds = (await db.QuerySqlAsync<HandholdingRounds.RoundsRow>(HandholdingRounds.RoundsSql("dbo."), new { ZedId = zedId, Pattern = HandholdingRounds.Pattern(level) }, ct))
            .FirstOrDefault()?.Rounds ?? 0;
        if (rounds <= 0) return;
        foreach (var store in new[] { "SaPhotos", "Attendance" })
        {
            var unit = Path.Combine(storage.Root, store, MobileStorageSegment(zedId));
            if (Directory.Exists(unit)) HandholdingRounds.MoveEarlierFolder(unit, level, rounds);
        }
    }

    private static string MobileStorageSegment(string zedId) => Zed.Core.Mobile.MobileStorage.Segment(zedId);
}
