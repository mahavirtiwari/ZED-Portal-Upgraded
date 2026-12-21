using System.Data;
using System.Data.Common;
using System.Globalization;
using Zed.Core.Assessment;
using Zed.Core.Data;
using Zed.Main.MobileApi.Models;

namespace Zed.Main.MobileApi.Controllers;

/// <summary>
/// 2026-12-21 (migration 0263, the approved NC design of the ZED MSME app): the unit's reply to one raised checkpoint of its open NC
/// round, one photo per request as the requirement's reply (<c>isFirst</c> / <c>isLast</c>); main's MsmeController and the surveillance
/// host's SurveillanceMsmeController both run it on their own database after their own checks (the token / device and the open NC).
/// <list type="number">
/// <item>The requirement must be in the open round (the unit's row of that round) with its evidence (the PDF's name), and the
/// checkpoint must be one the round raised (<see cref="NcRaisedCheckpoints"/>, the rule of the app's list).</item>
/// <item>The photo is stored as the requirement's reply photos were (Photos/{ZedId}/{level}/Evidences) with its row
/// (<see cref="NcCheckpointReplies.PhotoSql"/>); live camera photos only (no PDF).</item>
/// <item>With the last photo: the requirement's evidence PDF again from all its reply photos, the checkpoint's comment, then the
/// requirement's own reply (remarks; synced once every raised checkpoint has its reply).</item>
/// </list>
/// </summary>
internal static class NcCheckpointReplyFlow
{
    public const string NotRaised = "This checkpoint has no open non-conformance.";
    public const string NoComment = "Please write your comment on this non-conformance.";
    public const string NotAPhoto = "Please take the photos with the camera.";
    public static readonly string TooLong = $"The comment can have at most {NcCheckpointReplies.CommentMax} characters.";

    /// <summary>The outcome: null saved, else the message for the app; <c>Refused</c> when the request does not fit the open round.</summary>
    public sealed record Result(string? Error, bool Refused = false)
    {
        public static readonly Result Ok = new((string?)null);
    }

    /// <param name="storePhoto">Stores the photo's file and returns its row (PhotoId, Name, TimeStamp, Latitude, Longitude, PhotoType).</param>
    /// <param name="writePdf">Writes the evidence PDF (photo file names, PDF name) in the level's Evidences folder; false when it cannot.</param>
    public static async Task<Result> SaveAsync(ISqlExecutor db, ILogger log, string zedId, string certification, NcCheckpointSubmitRequest request,
        PhotoInformation photo, Func<PhotoInformation, Task<DataRow>> storePhoto, Func<IReadOnlyList<string>, string, Task<bool>> writePdf, CancellationToken ct)
    {
        if (photo.isPdf) return new Result(NotAPhoto);
        if (!int.TryParse(request.requirementId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var requirementId)
            || request.optionCode?.Trim() is not { Length: > 0 and <= 50 } optionCode)
            return new Result("Invalid Data.");
        var comment = request.msmeRemarks?.Trim();
        if (comment is { Length: > NcCheckpointReplies.CommentMax }) return new Result(TooLong);
        if (request.isLast && string.IsNullOrEmpty(comment)) return new Result(NoComment);

        var args = new { ZedId = NcCheckpointReplies.Ansi(zedId), Certification = NcCheckpointReplies.Ansi(certification), RequirementId = (int?)requirementId };
        var requirement = (await db.QuerySqlAsync<NcCheckpointReplies.RequirementRow>(NcCheckpointReplies.RequirementSql, args, ct)).FirstOrDefault();
        if (requirement is null) return new Result("This requirement has no open non-conformance.", Refused: true);
        var evidence = (await db.QueryProcMultipleAsync("SP_APP_MSME_GET_EVIDENCE_ID",
            new { CertificationType = certification, ZedId = zedId, RequirementId = requirementId }, ct)).FirstRow(0);
        if (evidence.Text("EvidenceId") is not { Length: > 0 } evidenceId) return new Result("This requirement has no open non-conformance.", Refused: true);

        var raised = await NcRaisedCheckpoints.LoadAsync(db, "dbo", zedId, certification, requirement.NcCount, log, ct);
        var rows = await db.QuerySqlAsync<NcCheckpointReplies.RoundRow>(NcCheckpointReplies.RoundSql, args, ct);
        var option = rows.FirstOrDefault(r => SameCode(r.OptionCode, optionCode))?.OptionCode?.Trim();
        if (option is null || !raised.IsRaised(requirement.SectionCode, requirement.RequirementCode, option)) return new Result(NotRaised, Refused: true);

        var stored = await storePhoto(photo);
        var codes = new
        {
            ZedId = zedId, Certification = certification, RequirementId = requirementId, requirement.NcCount,
            SectionCode = requirement.SectionCode ?? "", RequirementCode = requirement.RequirementCode ?? "", OptionCode = option,
        };
        try
        {
            await db.ExecuteSqlAsync(NcCheckpointReplies.PhotoSql, new
            {
                codes.ZedId, codes.Certification, codes.RequirementId, codes.NcCount, codes.SectionCode, codes.RequirementCode, codes.OptionCode,
                IsFirst = request.isFirst,
                PhotoId = Cell(stored, "PhotoId"), Name = Cell(stored, "Name"), TimeStamp = Cell(stored, "TimeStamp"),
                Latitude = Cell(stored, "Latitude"), Longitude = Cell(stored, "Longitude"), Extension = Cell(stored, "PhotoType"),
            }, ct);
            if (!request.isLast) return Result.Ok;

            // The requirement's evidence PDF: every reply photo of the requirement in this round (each checkpoint's, an older app's).
            var photos = await db.QueryProcMultipleAsync("SP_APP_MSME_GET_REQUIREMENT_PHOTOS",
                new { RequirementId = requirementId.ToString(CultureInfo.InvariantCulture), ZedId = zedId, CertificationType = certification }, ct);
            var names = (photos.Count > 0 ? photos[0] : [])
                .Select(r => r.Text("PhotoPath"))
                .Where(n => n.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (names.Count == 0 || !await writePdf(names, evidenceId.Trim() + ".pdf")) return new Result("Evidence Photos not synced.");

            await db.ExecuteSqlAsync(NcCheckpointReplies.CommentSql, new
            {
                codes.ZedId, codes.Certification, codes.NcCount, codes.SectionCode, codes.RequirementCode, codes.OptionCode, Comment = comment,
            }, ct);
            var after = await db.QuerySqlAsync<NcCheckpointReplies.RoundRow>(NcCheckpointReplies.RoundSql, args, ct);
            await db.ExecuteSqlAsync(NcCheckpointReplies.RequirementReplySql, new
            {
                codes.ZedId, codes.Certification, codes.RequirementId, codes.NcCount,
                Remarks = NcCheckpointReplies.RequirementRemarks(after),
                Complete = NcCheckpointReplies.Complete(after, raised),
            }, ct);
            return Result.Ok;
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "NC checkpoint reply of {ZedId} {Level} requirement {RequirementId} checkpoint {Option} not saved", zedId, certification, requirementId, option);
            return new Result("Something went wrong. Please try again.");
        }
    }

    /// <summary>
    /// The NC close's check: the raised checkpoints of the open round still without a reply (none for an old case whose raised
    /// checkpoints are not known, or a requirement an older app answered as a whole); null when the close may go on.
    /// </summary>
    public static async Task<string?> UnansweredAsync(ISqlExecutor db, ILogger log, string? zedId, string? certification, int ncCount, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zedId) || string.IsNullOrWhiteSpace(certification) || ncCount is < 1 or > 5) return null;
        try
        {
            var raised = await NcRaisedCheckpoints.LoadAsync(db, "dbo", zedId.Trim(), certification.Trim(), ncCount, log, ct);
            if (raised.Count == 0) return null;
            var rows = await db.QuerySqlAsync<NcCheckpointReplies.RoundRow>(NcCheckpointReplies.RoundSql,
                new { ZedId = NcCheckpointReplies.Ansi(zedId.Trim()), Certification = NcCheckpointReplies.Ansi(certification.Trim()), RequirementId = (int?)null }, ct);
            var missing = NcCheckpointReplies.Unanswered(rows, raised);
            return missing.Count == 0 ? null : NcCheckpointReplies.MissingMessage(missing);
        }
        catch (Exception ex) when (ex is DbException or InvalidCastException or FormatException)
        {
            // Never hold the close on a check that cannot run (a database before 0263): the legacy checks still apply.
            log.LogWarning(ex, "NC checkpoint replies of {ZedId} {Level} not checked before the close", zedId, certification);
            return null;
        }
    }

    private static string? Cell(DataRow row, string column) => row.Table.Columns.Contains(column) && row[column] is string s ? s : null;

    /// <summary>Checkpoint codes compared trimmed, case-blind, numbers without leading zeros.</summary>
    internal static bool SameCode(string? a, string? b)
    {
        static string N(string? c)
        {
            var t = c?.Trim() ?? "";
            return t.Length > 0 && t.All(char.IsAsciiDigit) ? (t.TrimStart('0') is { Length: > 0 } n ? n : "0") : t;
        }
        return string.Equals(N(a), N(b), StringComparison.OrdinalIgnoreCase);
    }
}
