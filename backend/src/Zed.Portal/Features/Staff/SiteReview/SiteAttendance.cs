using System.Data.Common;
using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.SiteReview;

/// <summary>
/// 2026-11-16 (approved): the assessors' punch-in / punch-out of a remote or onsite assessment, read straight from
/// dbo.ZedDailyAttendance (the assessor app's SA/SubmitAttendance; main, and ZED_SURVEILLANCE since migration 0076). The
/// old Attendance result set of SP_ASSESSMENT_DA_DETAILS joined MsmeCertifications on NcCount = 0, so the tab went empty
/// as soon as an NC was raised, and surveillance had none. One row per punch-in and its punch-out (2026-12-03; several a day), the selfies (served by <see cref="SiteReviewController.File"/>) and where they were taken.
/// </summary>
public static class SiteAttendance
{
    /// <remarks>
    /// 2026-12-24 (full application run): only the punches made since the record began. The procedures that keep an earlier
    /// surveillance round, a rejected application or an earlier certificate under a ZED ID of its own never moved the punches, so
    /// the next round or application showed the old ones.
    /// </remarks>
    internal const string Sql =
        "SELECT A.ConsultantId, U.UserName AS AssessorName, A.AttendanceType, A.[Timestamp] AS Stamp, A.CreatedDate, A.Latitude, A.Longitude, A.PhotoId, " +
        // 2026-12-04: the punch selfie face check (migration 0134).
        "A.FaceStatus, A.FaceScore, A.FaceAttempts " +
        "FROM dbo.ZedDailyAttendance A LEFT JOIN dbo.Users U ON U.UserId = A.ConsultantId " +
        "WHERE A.ZedId = @ZedId AND A.Certification = @Certification AND A.FinancialAssistanceId IS NULL " +
        "AND A.CreatedDate >= ISNULL((SELECT MAX(C.CreatedDate) FROM dbo.MsmeCertifications C WHERE C.ZedId = A.ZedId AND C.Certification = A.Certification), '19000101') " +
        "ORDER BY A.CreatedDate, A.Id;";

    public sealed class Punch
    {
        public string? ConsultantId { get; init; }
        public string? AssessorName { get; init; }
        public string? AttendanceType { get; init; }
        public string? Stamp { get; init; }
        public DateTime? CreatedDate { get; init; }
        public string? Latitude { get; init; }
        public string? Longitude { get; init; }
        public string? PhotoId { get; init; }
        /// <summary>2026-12-04 (migration 0134): Match, Mismatch, NoFace, MultipleFaces, NoReference, Error; null before the check existed.</summary>
        public string? FaceStatus { get; init; }
        public decimal? FaceScore { get; init; }
        public int? FaceAttempts { get; init; }
    }

    /// <summary>2026-12-04: a punch's face check as the page's {prefix}FaceStatus, {prefix}FaceScore, {prefix}FaceAttempts.</summary>
    internal static void FaceFields(Dictionary<string, object?> row, string prefix, Punch? p)
    {
        row[prefix + "FaceStatus"] = string.IsNullOrWhiteSpace(p?.FaceStatus) ? null : p!.FaceStatus!.Trim();
        row[prefix + "FaceScore"] = p?.FaceScore;
        row[prefix + "FaceAttempts"] = p?.FaceAttempts;
    }

    /// <summary>
    /// 2026-12-30 (the user): when the punch was received, as the page's {prefix}Received, when that is more than ten minutes from the
    /// punch's own time; {prefix}Ahead: the punch shows a later time than it was received, so the phone's time was wrong.
    /// </summary>
    internal static void ReceivedFields(Dictionary<string, object?> row, string prefix, DateTime? taken, DateTime? received)
    {
        var minutes = taken is { } t && received is { } r ? (t - r).TotalMinutes : 0;
        row[prefix + "Received"] = Math.Abs(minutes) > 10 ? received!.Value.ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) : null;
        row[prefix + "Ahead"] = minutes > 10;
    }

    /// <summary>The app's time stamp ("Nov 15, 2026 9:42 AM", taken on the phone, also when sent later), else when it arrived.</summary>
    internal static DateTime? When(Punch p) =>
        DateTime.TryParseExact(p.Stamp?.Trim(), ["MMM dd, yyyy h:mm tt", "MMM d, yyyy h:mm tt", "MMM dd, yyyy hh:mm tt"], CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces, out var d) ? d : p.CreatedDate;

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
    /// The page's rows (the fields the old set had, plus AssessorName and the locations) and its assessors: the allotted
    /// ones (<paramref name="allotted"/>: ConsultantId, AssessorType) and anyone else who punched in (an assessor replaced later).
    /// </summary>
    /// <param name="app">The app's storage folder: mobileapi (main) or surveillancemobileapi.</param>
    /// <param name="faces">2026-12-04: the face check of each selfie (LoginFace* / LogoutFace*: status, score, attempts), for the Admin's review.</param>
    public static (List<Dictionary<string, object?>> Rows, List<Dictionary<string, object?>> Assessors) Build(
        IReadOnlyList<Punch> punches, IEnumerable<Dictionary<string, object?>> allotted, string zedId, string level, string app, bool faces = false)
    {
        static string Key(string? id) => (id ?? "").Trim().ToUpperInvariant();
        string? Photo(Punch? p) => string.IsNullOrWhiteSpace(p?.PhotoId) ? null
            : SiteReviewFiles.Url(zedId, level, $"{app}/Attendance/{zedId}/{level}/{p!.PhotoId!.Trim()}.jpg");
        static string? Place(Punch? p) =>
            p is not null && double.TryParse(p.Latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            double.TryParse(p.Longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng) && (lat != 0 || lng != 0)
                ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.######},{lng:0.######}") : null;

        var assessors = allotted.Select(a => new Dictionary<string, object?>(a)).ToList();
        var known = assessors.Select(a => Key(a.GetValueOrDefault("ConsultantId") as string)).ToHashSet();
        var rows = new List<Dictionary<string, object?>>();
        foreach (var person in punches.Where(p => !string.IsNullOrWhiteSpace(p.ConsultantId)).GroupBy(p => Key(p.ConsultantId)))
        {
            var id = person.First().ConsultantId!.Trim();
            var name = person.Select(p => p.AssessorName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();
            if (known.Add(person.Key)) assessors.Add(new() { ["ConsultantId"] = id, ["AssessorType"] = "Assessor", ["AssessorName"] = name });
            else foreach (var a in assessors.Where(a => Key(a.GetValueOrDefault("ConsultantId") as string) == person.Key))
                if (a.GetValueOrDefault("AssessorName") is null) a["AssessorName"] = name;

            var day = 0;
            foreach (var date in person.Select(p => (Punch: p, When: When(p))).Where(x => x.When is not null).GroupBy(x => x.When!.Value.Date).OrderBy(g => g.Key))
            {
                // 2026-12-03 (the user punched in and out twice in a day and saw one row): one row per punch-in and the
                // punch-out that follows it, in time order; a punch-out with no punch-in before it, or a punch-in never
                // closed, is a row of its own.
                ++day;
                var session = 0;
                (Punch Punch, DateTime? When) open = default;
                void Add((Punch Punch, DateTime? When) login, (Punch Punch, DateTime? When) logout)
                {
                    var minutes = login.Punch is not null && logout.Punch is not null && logout.When > login.When ? (int)(logout.When!.Value - login.When!.Value).TotalMinutes : (int?)null;
                    var row = new Dictionary<string, object?>
                    {
                        ["ConsultantId"] = id, ["AssessorName"] = name, ["RowNumber"] = day, ["Session"] = ++session,
                        ["TimeStamps"] = date.Key.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
                        ["LoginTime"] = login.When?.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        ["LogoutTime"] = logout.When?.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        ["NoOfHours"] = minutes / 60, ["NoOfMinutes"] = minutes % 60,
                        ["LoginPhotoUrl"] = Photo(login.Punch), ["LogoutPhotoUrl"] = Photo(logout.Punch),
                        ["LoginLocation"] = Place(login.Punch), ["LogoutLocation"] = Place(logout.Punch),
                    };
                    ReceivedFields(row, "Login", login.When, login.Punch?.CreatedDate);
                    ReceivedFields(row, "Logout", logout.When, logout.Punch?.CreatedDate);
                    if (faces)
                    {
                        FaceFields(row, "Login", login.Punch);
                        FaceFields(row, "Logout", logout.Punch);
                    }
                    rows.Add(row);
                }
                foreach (var x in date.OrderBy(x => x.When))
                {
                    if (string.Equals(x.Punch.AttendanceType, "LOGIN", StringComparison.OrdinalIgnoreCase))
                    {
                        if (open.Punch is not null) Add(open, default);
                        open = x;
                    }
                    else if (string.Equals(x.Punch.AttendanceType, "LOGOUT", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(open, x);
                        open = default;
                    }
                }
                if (open.Punch is not null) Add(open, default);
            }
        }
        return (rows, assessors);
    }
}
