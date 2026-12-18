using System.Globalization;
using Zed.Core.Data;
using Zed.Core.Handholding;

namespace Zed.Portal.Features.Msme.Handholding;

/// <summary>
/// Handholding Support (consultancy) is bought per level (Silver, Gold or ZED-X) in three milestones, each paid
/// at its start. Rules of Views/Msme/HandholdingSupport.cshtml, read from SP_CONSULTANCY_APP_MSME_STATUS
/// (ZED_CONSULTANT through the main database):
/// <list type="bullet">
/// <item>the level's card is usable only while <c>Enable{Level}</c> = 1;</item>
/// <item>the next milestone is <c>{Level}StatusOfNc</c> (milestones started) + 1, at most 3;</item>
/// <item>milestone n &gt; 1 opens once milestone n-1 is accepted by the MSME
/// (<c>MilestoneCompletionStatus{n-1}</c> / <c>MilestoneCompletionStatusGold{n-1}</c> = 100);</item>
/// <item>"ACCEPT MILESTONE n" is offered while that milestone waits for the MSME (status 16).</item>
/// </list>
/// The old page only enforced these in the browser (greyed panels); here every payment call checks them.
/// <para>
/// 2026-11-16 (approved): which levels a unit may take follows its latest certified level on the main portal (the
/// certified-by-record rule of migration 0079): Bronze → Silver or Gold, Silver → Gold, Gold → ZED-X, ZED-X → none.
/// A level already started stays open until its three milestones are accepted, whatever the rule says, and while it is
/// unfinished no other level opens (2026-12-16).
/// 2026-12-17 (the user: "Handholding can be availed once"): one handholding per certified level. A Bronze unit takes
/// Silver or Gold, and once it has taken either (finished or not) nothing more opens until a new certificate: Silver
/// handholding done, still Bronze, Gold stays closed; Silver certified, Gold opens unless Gold was already taken. No
/// level is ever taken twice.
/// <see cref="Apply"/> sets <c>Enable{Level}</c> by it; ZED-X's own columns (the legacy procedure knows Silver and Gold
/// only) come from <see cref="ExtraSql"/>.
/// </para>
/// </summary>
public static class HandholdingEligibility
{
    public const string ZedX = "ZEDX";

    public static readonly string[] Levels = ["Silver", "Gold", ZedX];

    /// <summary>The name shown for a level (ZED-X for ZEDX).</summary>
    public static string Display(string level) => level == ZedX ? "ZED-X" : level;

    public const int Milestones = 3;

    /// <summary>2026-12-16: the milestones' one name for every level (as the applicant pages' handholdingMilestoneName).</summary>
    public static readonly IReadOnlyList<string> MilestoneNames =
        ["Baseline Diagnostic Study and Handholding Action Plan", "Implementation & Progress Review 1", "Implementation & Progress Review 2"];

    /// <summary>Milestone n's name ("" outside 1-3).</summary>
    public static string MilestoneName(int milestone) => milestone is >= 1 and <= Milestones ? MilestoneNames[milestone - 1] : "";

    /// <summary>CertificationStatus of a milestone in the Consultant Organisation's quality check (a unit's rejection sends it back there).</summary>
    public const int CoQualityCheck = 15;

    /// <summary>MsmeCertifications.CertificationStatus of a milestone waiting for the MSME's acceptance.</summary>
    public const int AwaitingAcceptance = 16;

    /// <summary>CertificationStatus of a milestone the MSME has accepted.</summary>
    public const int Accepted = 100;

    public static string? Canonical(string? level) =>
        Levels.FirstOrDefault(l => string.Equals(l, level?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>SP_CONSULTANCY_APP_MSME_STATUS column with the CertificationStatus of milestone n of a level.</summary>
    public static string CompletionColumn(string level, int milestone) =>
        level switch
        {
            "Gold" => $"MilestoneCompletionStatusGold{milestone}",
            ZedX => $"MilestoneCompletionStatusZEDX{milestone}",
            _ => $"MilestoneCompletionStatus{milestone}",
        };

    /// <summary>
    /// The unit's latest certified main level (Bronze / Silver / Gold / ZEDX, the highest certified by the 0079 rule; 2026-12-18
    /// (Admin review, F12): highest by the Admin's level order, an EXPIRED or WITHDRAWN certificate not counted) and
    /// ZED-X handholding's columns as the legacy procedure names Silver's and Gold's: milestones started, each milestone's
    /// CertificationStatus, the stepper values, the payment marks. Main database; ZED_CONSULTANT as the procedure reads it.
    /// </summary>
    public const string ExtraSql = """
        SELECT
          (SELECT TOP (1) C.Certification FROM dbo.MsmeCertifications C
            WHERE C.ZedId = @ZedId AND C.Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX')
              AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR C.CertificationPhase IS NOT NULL)))
              AND ISNULL(C.CertificationPhase, '') NOT IN ('EXPIRED', 'WITHDRAWN')
            ORDER BY ISNULL((SELECT TOP (1) S.OrderNo FROM dbo.SectionTypes S WHERE S.SectionType = C.Certification AND S.IsCertificationLevel = 1),
              CASE C.Certification WHEN 'ZEDX' THEN 40 WHEN 'Gold' THEN 30 WHEN 'Silver' THEN 20 ELSE 10 END) DESC, C.Id DESC) AS CertifiedLevel,
          ISNULL((SELECT MAX(H.NcCount) FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'ZEDX'), 0) AS ZEDXStatusOfNc,
          (SELECT TOP (1) H.CertificationStatus FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'ZEDX' AND H.NcCount = 1 ORDER BY H.Id DESC) AS ZEDX1,
          (SELECT TOP (1) H.CertificationStatus FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'ZEDX' AND H.NcCount = 2 ORDER BY H.Id DESC) AS ZEDX2,
          (SELECT TOP (1) H.CertificationStatus FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'ZEDX' AND H.NcCount = 3 ORDER BY H.Id DESC) AS ZEDX3,
          (SELECT COUNT(*) FROM ZED_CONSULTANT.dbo.MsmePaymentInfo P WHERE P.ZedId = @ZedId AND P.Certification = 'ZEDX') AS ZEDXPayments,
          (SELECT TOP (1) C.CertificationStatusDate FROM dbo.MsmeCertifications C
            WHERE C.ZedId = @ZedId AND C.Certification IN ('Bronze', 'Silver', 'Gold', 'ZEDX')
              AND (C.CertificationStatus = 16 OR (C.CertificationStatus = 6 AND (C.DaCertificateNo IS NOT NULL OR C.CertificationPhase IS NOT NULL)))
              AND ISNULL(C.CertificationPhase, '') NOT IN ('EXPIRED', 'WITHDRAWN')
            ORDER BY ISNULL((SELECT TOP (1) S.OrderNo FROM dbo.SectionTypes S WHERE S.SectionType = C.Certification AND S.IsCertificationLevel = 1),
              CASE C.Certification WHEN 'ZEDX' THEN 40 WHEN 'Gold' THEN 30 WHEN 'Silver' THEN 20 ELSE 10 END) DESC, C.Id DESC) AS CertifiedOn,
          (SELECT TOP (1) H.CertificationStatusDate FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'Silver' AND H.NcCount = 3 AND H.CertificationStatus = 100 ORDER BY H.Id DESC) AS SilverFinishedOn,
          (SELECT TOP (1) H.CertificationStatusDate FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'Gold' AND H.NcCount = 3 AND H.CertificationStatus = 100 ORDER BY H.Id DESC) AS GoldFinishedOn,
          (SELECT TOP (1) H.CertificationStatusDate FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification = 'ZEDX' AND H.NcCount = 3 AND H.CertificationStatus = 100 ORDER BY H.Id DESC) AS ZEDXFinishedOn,
          (SELECT COUNT(DISTINCT H.Certification) FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification LIKE 'Silver[R][0-9]%') AS SilverRounds,
          (SELECT COUNT(DISTINCT H.Certification) FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification LIKE 'Gold[R][0-9]%') AS GoldRounds,
          (SELECT COUNT(DISTINCT H.Certification) FROM ZED_CONSULTANT.dbo.MsmeCertifications H WHERE H.ZedId = @ZedId AND H.Certification LIKE 'ZEDX[R][0-9]%') AS ZEDXRounds;
        """;

    /// <summary>One row of <see cref="ExtraSql"/>. 2026-12-17: when the certificate and each level's handholding were finished
    /// (the M3 acceptance) and how many earlier rounds of each level are kept (<see cref="HandholdingRounds"/>).</summary>
    public sealed record Extra(string? CertifiedLevel, int ZEDXStatusOfNc, int? ZEDX1, int? ZEDX2, int? ZEDX3, int ZEDXPayments,
        DateTime? CertifiedOn = null, DateTime? SilverFinishedOn = null, DateTime? GoldFinishedOn = null, DateTime? ZEDXFinishedOn = null,
        int SilverRounds = 0, int GoldRounds = 0, int ZEDXRounds = 0)
    {
        public DateTime? FinishedOn(string level) => level switch { "Silver" => SilverFinishedOn, "Gold" => GoldFinishedOn, _ => ZEDXFinishedOn };

        public int Rounds(string level) => level switch { "Silver" => SilverRounds, "Gold" => GoldRounds, _ => ZEDXRounds };
    }

    /// <summary>Why a level's card is closed (2026-12-17), for the web page and the ZED MSME app to word:
    /// <list type="bullet">
    /// <item><c>bronze</c>: the unit is not certified yet;</item>
    /// <item><c>certified</c>: not needed, the unit already holds that level or a higher one;</item>
    /// <item><c>zedx</c>: ZED-X opens at Gold certification;</item>
    /// <item><c>taken</c>: one handholding per certified level, <c>With</c> is taken at this level; <c>OpensAt</c> the
    /// certificate at which this level opens again (none: never);</item>
    /// <item><c>busy</c>: <c>With</c> handholding is still running;</item>
    /// <item><c>closed</c>: 2026-12-18 (Admin review, F12), the Admin has disabled the level.</item>
    /// </list></summary>
    public static class LockCodes
    {
        public const string Bronze = "bronze", Certified = "certified", ZedX = "zedx", Taken = "taken", Busy = "busy", Closed = "closed";
    }

    /// <remarks>2026-12-18 (Admin review, F12): the Admin's level order (Administration → Certification Levels).</remarks>
    private static int Rank(string? level) => LevelRegistry.Find(level) is { } e && e.OrderNo > 0 ? e.OrderNo
        : level?.Trim() switch { "Bronze" => 10, "Silver" => 20, "Gold" => 30, ZedX => 40, _ => 0 };

    /// <summary>
    /// Adds ZED-X's columns to the procedure's row and sets <c>EnableSilver</c> / <c>EnableGold</c> / <c>EnableZEDX</c> by
    /// the rule (see the class). Without <paramref name="extra"/> (not readable) the procedure's Silver and Gold stay and
    /// ZED-X is closed. Returns a copy; null stays null.
    /// </summary>
    public static Dictionary<string, object?>? Apply(IDictionary<string, object?>? status, Extra? extra)
    {
        if (status is null) return null;
        var row = new Dictionary<string, object?>(status, StringComparer.OrdinalIgnoreCase);
        if (extra is null)
        {
            row["EnableZEDX"] = 0;
            return row;
        }
        int?[] zedx = [extra.ZEDX1, extra.ZEDX2, extra.ZEDX3];
        row["ZEDXStatusOfNc"] = extra.ZEDXStatusOfNc;
        row["IsZEDXPaymentDone"] = extra.ZEDXPayments > 0 ? 1 : 0;
        for (var n = 1; n <= Milestones; n++)
        {
            var s = zedx[n - 1];
            row[$"MilestoneCompletionStatusZEDX{n}"] = s ?? 0;
            // Paid = the milestone's record exists (the gateway creates it); the stepper values of the procedure's Silver and Gold
            // (one rule for both since 0191: >16 → 4, >8 → 3, >2 → 2).
            row[n == 1 ? "ZEDXStatus" : $"ZEDXStatus{n}"] = s is not { } v ? 0 : v > 16 ? 4 : v > 8 ? 3 : v > 2 ? 2 : 1;
            row[$"ZEDXStatusOfNc{n}"] = s is null ? 0 : 1;
        }

        var certified = extra.CertifiedLevel?.Trim();
        bool Started(string level) => Int(row, level + "StatusOfNc") > 0;
        bool Done(string level) => Int(row, level + "StatusOfNc") >= Milestones && Int(row, CompletionColumn(level, Milestones)) == Accepted;
        bool InProgress(string level) => Started(level) && !Done(level);
        // 2026-12-17 (the user: "at any certification level, only handholding will be taken once"): a handholding counts for
        // the current certificate unless it was finished before that certificate was issued (Gold handholding finished at
        // Bronze, then Silver certified: Gold may be taken again; one still running when the certificate came counts for it).
        bool TakenNow(string level) =>
            Started(level) && !(Done(level) && extra.CertifiedOn is { } on && extra.FinishedOn(level) is { } finished && finished < on);
        var options = OptionsAt(certified);
        // 2026-12-16 (the user): a new level never opens while another handholding is unfinished, even when a new
        // certificate makes it due.
        var busy = Levels.FirstOrDefault(InProgress);
        var taken = options.FirstOrDefault(TakenNow);
        foreach (var level in Levels)
        {
            var offered = options.Contains(level) && busy is null && taken is null;
            row["Enable" + level] = offered || InProgress(level) ? 1 : 0;
            // Offered again after a round finished before this certificate: that round is kept aside (HandholdingRounds) first.
            row[level + "NewRound"] = offered && Started(level) ? 1 : 0;
            row[level + "EarlierRounds"] = extra.Rounds(level);
            string? code = null, with = null, opensAt = null;
            if (!offered && !Started(level))
            {
                if (Rank(certified) == 0) code = LockCodes.Bronze;
                else if (Rank(certified) >= Rank(level)) code = LockCodes.Certified;
                else if (LevelRegistry.Find(level)?.IsEnabled == false) code = LockCodes.Closed;
                else if (!options.Contains(level)) code = LockCodes.ZedX;
                else if (taken is not null)
                {
                    code = LockCodes.Taken;
                    with = taken;
                    opensAt = new[] { "Silver", "Gold" }.FirstOrDefault(c => Rank(c) > Rank(certified) && OptionsAt(c).Contains(level));
                }
                else if (busy is not null) (code, with) = (LockCodes.Busy, busy);
                else code = LockCodes.Bronze;
            }
            row[level + "LockCode"] = code;
            row[level + "LockWith"] = with;
            row[level + "LockOpensAt"] = opensAt;
        }
        row["CertifiedLevel"] = certified;
        return row;
    }

    /// <summary>The handholding levels a certified level offers (one of them may be taken): Bronze → Silver or Gold, Silver →
    /// Gold, Gold → ZED-X; none otherwise.</summary>
    /// <remarks>2026-12-18 (Admin review, F12): a level the Admin has disabled is not offered (one already started stays open).</remarks>
    public static IReadOnlyList<string> OptionsAt(string? certified) => (certified?.Trim() switch
    {
        "Bronze" => new[] { "Silver", "Gold" },
        "Silver" => ["Gold"],
        "Gold" => [ZedX],
        _ => [],
    }).Where(l => LevelRegistry.Find(l)?.IsEnabled != false).ToList();

    /// <summary>The procedure's row with <see cref="Apply"/> (what every handholding call evaluates).</summary>
    public static async Task<Dictionary<string, object?>?> StatusAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        var row = await ReadAsync(db, zedId, log, ct);
        // 2026-12-17: a level open again after a round finished before the current certificate (Gold at Bronze, then Silver
        // certified): that round is kept aside under its label first, so that the level starts afresh (HandholdingRounds).
        var again = Levels.Where(l => Int(row, l + "NewRound") == 1).ToList();
        if (again.Count == 0) return row;
        foreach (var level in again)
        {
            try
            {
                var label = (await db.QuerySqlAsync<ArchivedRow>(HandholdingRounds.ArchiveSql("ZED_CONSULTANT.dbo."), new { ZedId = zedId, Level = level }, ct))
                    .FirstOrDefault()?.Label;
                log.LogInformation("Handholding {ZedId}/{Level}: the earlier round was kept aside as {Label} (open again at the new certificate)",
                    zedId, level, label ?? "(nothing)");
                if (HandholdingRounds.TryParse(label, out _, out var round)) HandholdingRoundFiles.Move(zedId, level, round, log);
            }
            catch (System.Data.Common.DbException ex)
            {
                log.LogError(ex, "Handholding {ZedId}/{Level}: the earlier round could not be kept aside", zedId, level);
            }
        }
        return await ReadAsync(db, zedId, log, ct);
    }

    /// <summary>The column of <see cref="HandholdingRounds.ArchiveSql"/>.</summary>
    public sealed class ArchivedRow
    {
        public string? Label { get; init; }
    }

    private static async Task<Dictionary<string, object?>?> ReadAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        var status = (await db.QueryProcMultipleAsync("SP_CONSULTANCY_APP_MSME_STATUS", new { ZedId = zedId, CertificationType = (string?)null }, ct))[0].FirstOrDefault();
        if (status is null) return null;
        Extra? extra = null;
        try
        {
            extra = (await db.QuerySqlAsync<Extra>(ExtraSql, new { ZedId = zedId }, ct)).FirstOrDefault();
        }
        catch (System.Data.Common.DbException ex)
        {
            log.LogWarning(ex, "Handholding levels could not be read for {ZedId}; ZED-X is closed", zedId);
        }
        // A round that could not be kept aside stays as it was: its three paid milestones refuse a new payment (Evaluate).
        return Apply(status, extra);
    }

    public static int Int(IDictionary<string, object?>? row, string column) =>
        row is not null && int.TryParse(row.Text(column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

    public static LevelState Evaluate(IDictionary<string, object?>? status, string level)
    {
        var enabled = Int(status, "Enable" + level) == 1;
        string? Text(string column) => status is not null && status.TryGetValue(level + column, out var v) && v is string t && t.Length > 0 ? t : null;
        var started = Int(status, level + "StatusOfNc");
        var next = started + 1;

        string? refusal = null;
        if (status is null || !enabled) refusal = "Handholding Support is not available for this level.";
        else if (next > Milestones) refusal = "All milestones of Handholding Support for this level have been paid.";
        else if (next > 1 && Int(status, CompletionColumn(level, next - 1)) != Accepted)
            refusal = $"Milestone {next - 1} must be completed and accepted before Milestone {next} can be paid.";

        var awaiting = Enumerable.Range(1, Milestones).FirstOrDefault(n => Int(status, CompletionColumn(level, n)) == AwaitingAcceptance);
        var done = started >= Milestones && Int(status, CompletionColumn(level, Milestones)) == Accepted;
        var phase = started == 0 ? (enabled ? "NotStarted" : "Locked") : done ? "Completed" : "InProgress";
        return new LevelState(level, enabled, started, Math.Min(next, Milestones), refusal is null, refusal, awaiting == 0 ? null : awaiting,
            phase, Text("LockCode"), Text("LockWith"), Text("LockOpensAt"), Int(status, level + "EarlierRounds"));
    }

    /// <param name="NextMilestone">Milestone the next payment is for (1–3).</param>
    /// <param name="CanPay">The next milestone can be paid now.</param>
    /// <param name="Refusal">Why not, when <paramref name="CanPay"/> is false.</param>
    /// <param name="AwaitingAcceptance">Milestone waiting for the MSME's acceptance, if any.</param>
    /// <param name="Phase">NotStarted, InProgress, Completed or Locked (2026-12-17: the cards of the web page and the app).</param>
    /// <param name="LockCode">Why a locked card is closed (<see cref="LockCodes"/>), with <paramref name="LockWith"/> (the level
    /// taken or running) and <paramref name="LockOpensAt"/> (the certificate at which it opens again).</param>
    /// <param name="EarlierRounds">Earlier finished rounds of the level kept with their reports (<see cref="HandholdingRounds"/>).</param>
    public sealed record LevelState(
        string Certification, bool Enabled, int MilestonesStarted, int NextMilestone, bool CanPay, string? Refusal, int? AwaitingAcceptance,
        string Phase = "Locked", string? LockCode = null, string? LockWith = null, string? LockOpensAt = null, int EarlierRounds = 0);
}
