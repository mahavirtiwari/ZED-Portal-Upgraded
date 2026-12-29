using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Consultancy.Milestones;

/// <summary>
/// 2026-11-21 (Consultancy UI audit, item 5): the consultants' punch-in / punch-out of a handholding case, read straight from
/// dbo.ConsultantDailyAttendance (the consultant app's attendance; the technology upgradation rows, with a
/// FinancialAssistanceId, are left out). The Attendance result set of SP_ASSESSMENT_DA_DETAILS paired the n-th punch-in of
/// a day with its n-th punch-out, so a punch-out was shown against a later punch-in ("17:14 in, 16:42 out: 0 Hours
/// (-32 Minutes)"). Here each punch-out is paired with the latest punch-in before it on the same day (same consultant
/// and milestone); a punch-in with no punch-out after it, or a punch-out with no punch-in before it, is a row of its own
/// with no duration. A duration is never negative. Dates are dates only, times hh:mm tt.
/// </summary>
public static class MilestoneAttendance
{
    internal const string Sql =
        "SELECT A.ConsultantId, A.MileStoneNo, A.AttendanceType, A.[Timestamp] AS Stamp, A.CreatedDate, A.PhotoId, " +
        // 2026-12-04: the punch selfie face check (migration 0134).
        "A.FaceStatus, A.FaceScore, A.FaceAttempts " +
        "FROM dbo.ConsultantDailyAttendance A " +
        "WHERE A.ZedId = @ZedId AND A.Certification = @Certification AND A.FinancialAssistanceId IS NULL ORDER BY A.CreatedDate, A.Id;";

    /// <summary>The consultants' names (the attendance headings show the name, not only the ID).</summary>
    internal const string NamesSql = "SELECT UserId, UserName FROM dbo.Users WHERE UserId IN @Ids;";

    public sealed class Punch
    {
        public string? ConsultantId { get; init; }
        public string? MileStoneNo { get; init; }
        public string? AttendanceType { get; init; }
        public string? Stamp { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? PhotoId { get; init; }
        /// <summary>2026-12-04 (migration 0134): Match, Mismatch, NoFace, MultipleFaces, NoReference, Error; null before the check existed.</summary>
        public string? FaceStatus { get; init; }
        public decimal? FaceScore { get; init; }
        public int? FaceAttempts { get; init; }
    }

    public sealed class ConsultantName
    {
        public string? UserId { get; init; }
        public string? UserName { get; init; }
    }

    /// <summary>The consultants of the attendance headings with their names (AssessorName); a name that cannot be read is left out.</summary>
    public static async Task<List<Dictionary<string, object?>>> WithNamesAsync(ISqlExecutor db, List<Dictionary<string, object?>> consultants,
        ILogger log, CancellationToken ct)
    {
        var ids = consultants.Select(c => c.GetValueOrDefault("ConsultantId")?.ToString()?.Trim()).Where(i => !string.IsNullOrEmpty(i)).Distinct().ToList();
        if (ids.Count == 0) return consultants;
        try
        {
            var names = (await db.QuerySqlAsync<ConsultantName>(NamesSql, new { Ids = ids }, ct))
                .Where(n => !string.IsNullOrWhiteSpace(n.UserId))
                .GroupBy(n => n.UserId!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().UserName?.Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var c in consultants)
                if (c.GetValueOrDefault("ConsultantId")?.ToString()?.Trim() is { Length: > 0 } id && names.TryGetValue(id, out var name) && !string.IsNullOrEmpty(name))
                    c["AssessorName"] = name;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Consultant names of the attendance not readable");
        }
        return consultants;
    }

    /// <summary>2026-12-04: a punch's face check as the page's {prefix}FaceStatus, {prefix}FaceScore, {prefix}FaceAttempts.</summary>
    internal static void FaceFields(Dictionary<string, object?> row, string prefix, Punch? p)
    {
        row[prefix + "FaceStatus"] = string.IsNullOrWhiteSpace(p?.FaceStatus) ? null : p!.FaceStatus!.Trim();
        row[prefix + "FaceScore"] = p?.FaceScore;
        row[prefix + "FaceAttempts"] = p?.FaceAttempts;
    }

    private static readonly string[] StampFormats =
        ["MMM dd, yyyy h:mm tt", "MMM d, yyyy h:mm tt", "MMM dd, yyyy hh:mm tt", "MMM d, yyyy hh:mm tt", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm"];

    /// <summary>The app's time stamp ("Nov 16, 2026 5:32 AM", taken on the phone), else when it arrived.</summary>
    internal static DateTime? When(Punch p) =>
        DateTime.TryParseExact(p.Stamp?.Trim(), StampFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : p.CreatedDate;

    public static async Task<IReadOnlyList<Punch>> ReadAsync(ISqlExecutor db, string zedId, string level, ILogger log, CancellationToken ct)
    {
        try
        {
            return await db.QuerySqlAsync<Punch>(Sql, new { ZedId = zedId, Certification = level }, ct);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "Attendance of {ZedId} {Level} not readable", zedId, level);
            return [];
        }
    }

    /// <summary>
    /// The page's rows (ConsultantId, MileStoneNo, RowNumber = the consultant's day 1, 2, ..., TimeStamps = the date, LoginTime,
    /// LogoutTime, NoOfHours / NoOfMinutes or null, LoginPhotoUrl, LogoutPhotoUrl), oldest first.
    /// </summary>
    /// <param name="photoUrl">The page's address of a selfie by its photo id (null when it cannot be served).</param>
    /// <param name="faces">2026-12-04: the face check of each selfie (LoginFace* / LogoutFace*: status, score, attempts), for the Admin's review.</param>
    /// <param name="closings">
    /// 2026-12-17 (the user: "Breaks stay allowed ... the visit ends only with a punch-out after the closing meeting is held"): when
    /// each milestone's closing meeting was held (by milestone number). On that day a punch-out before it is a break
    /// (LogoutKind "Break") and the first punch-out at or after it ends the visit ("VisitEnd"); other punch-outs have none.
    /// </param>
    public static List<Dictionary<string, object?>> Build(IReadOnlyList<Punch> punches, Func<string, string?> photoUrl, bool faces = false,
        IReadOnlyDictionary<string, DateTime>? closings = null)
    {
        static string Key(string? id) => (id ?? "").Trim().ToUpperInvariant();
        string? Photo(Punch? p) => string.IsNullOrWhiteSpace(p?.PhotoId) ? null : photoUrl(p!.PhotoId!.Trim());
        static bool Is(Punch p, string type) => string.Equals(p.AttendanceType?.Trim(), type, StringComparison.OrdinalIgnoreCase);

        var rows = new List<Dictionary<string, object?>>();
        foreach (var person in punches.Where(p => !string.IsNullOrWhiteSpace(p.ConsultantId)).GroupBy(p => Key(p.ConsultantId)))
        {
            var id = person.First().ConsultantId!.Trim();
            var dated = person.Select(p => (Punch: p, When: When(p))).Where(x => x.When is not null).ToList();
            var days = dated.Select(x => x.When!.Value.Date).Distinct().OrderBy(d => d).ToList();
            foreach (var group in dated.GroupBy(x => (Milestone: x.Punch.MileStoneNo?.Trim() ?? "", Date: x.When!.Value.Date))
                         .OrderBy(g => g.Key.Date).ThenBy(g => g.Key.Milestone, StringComparer.Ordinal))
            {
                var sessions = new List<((Punch Punch, DateTime? When)? In, (Punch Punch, DateTime? When)? Out)>();
                (Punch Punch, DateTime? When)? open = null;
                foreach (var x in group.OrderBy(x => x.When))
                {
                    if (Is(x.Punch, "LOGIN"))
                    {
                        // An earlier punch-in with no punch-out stays a row of its own: a punch-out pairs with the latest punch-in.
                        if (open is not null) sessions.Add((open, null));
                        open = x;
                    }
                    else if (Is(x.Punch, "LOGOUT"))
                    {
                        sessions.Add((open, x));
                        open = null;
                    }
                }
                if (open is not null) sessions.Add((open, null));

                DateTime? closedAt = closings is not null && closings.TryGetValue(group.Key.Milestone, out var c) && c.Date == group.Key.Date ? c : null;
                var visitEnded = false;
                string? LogoutKind(DateTime? punchOut)
                {
                    if (closedAt is not { } held || punchOut is not { } o) return null;
                    // The app's stamp has minutes only: a punch-out in the closing meeting's minute is after it.
                    if (o < held.AddTicks(-(held.Ticks % TimeSpan.TicksPerMinute))) return "Break";
                    if (visitEnded) return null;
                    visitEnded = true;
                    return "VisitEnd";
                }
                foreach (var (inPunch, outPunch) in sessions)
                {
                    var minutes = inPunch?.When is { } a && outPunch?.When is { } b && b >= a ? (int)(b - a).TotalMinutes : (int?)null;
                    var row = new Dictionary<string, object?>
                    {
                        ["ConsultantId"] = id,
                        ["MileStoneNo"] = group.Key.Milestone,
                        ["RowNumber"] = days.IndexOf(group.Key.Date) + 1,
                        ["TimeStamps"] = group.Key.Date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture),
                        ["LoginTime"] = inPunch?.When?.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        ["LogoutTime"] = outPunch?.When?.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        ["NoOfHours"] = minutes / 60,
                        ["NoOfMinutes"] = minutes % 60,
                        ["LoginPhotoUrl"] = Photo(inPunch?.Punch),
                        ["LogoutPhotoUrl"] = Photo(outPunch?.Punch),
                        ["LogoutKind"] = LogoutKind(outPunch?.When),
                    };
                    Staff.SiteReview.SiteAttendance.ReceivedFields(row, "Login", inPunch?.When, inPunch?.Punch?.CreatedDate);
                    Staff.SiteReview.SiteAttendance.ReceivedFields(row, "Logout", outPunch?.When, outPunch?.Punch?.CreatedDate);
                    if (faces)
                    {
                        FaceFields(row, "Login", inPunch?.Punch);
                        FaceFields(row, "Logout", outPunch?.Punch);
                    }
                    rows.Add(row);
                }
            }
        }
        return rows;
    }
}
